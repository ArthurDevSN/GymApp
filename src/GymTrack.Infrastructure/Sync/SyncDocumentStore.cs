using System.Runtime.CompilerServices;
using System.Text.Json.Serialization.Metadata;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Services;
using GymTrack.Application.Sync;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Sync;
using GymTrack.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.Infrastructure.Sync;

/// <summary>
/// Documentos da sincronização de um perfil (docs/sincronizacao.md). Leitura (este arquivo) e aplicação
/// (SyncDocumentStore.Apply.cs) usam sempre o contexto do perfil: o filtro global e a falha fechada do
/// <see cref="GymTrackDbContext"/> valem aqui como em qualquer serviço, e nada de outro perfil é lido ou gravado.
/// </summary>
internal sealed partial class SyncDocumentStore(
    IDbContextFactory<GymTrackDbContext> factory,
    IClock clock,
    PersonalRecordService personalRecords,
    SettingsService settings) : ISyncDocumentStore
{
    private static SyncJsonContext Json => SyncJsonContext.Default;

    public async IAsyncEnumerable<SyncDocument> ExportAsync(Guid profileId, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Background.Switch();
        await using var db = (await factory.CreateDbContextAsync(ct)).ForProfile(profileId);
        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(p => p.Id == profileId, ct)
                      ?? throw new NotFoundException("Perfil não encontrado.");
        if (!SyncScope.Includes(profile))
            throw new InvalidOperationException("O perfil de exemplo não é sincronizado.");
        var refs = await ItemRefs.LoadAsync(db, profileId, ct);

        yield return Doc(SyncDocName.Profile, ToDoc(profile), Json.ProfileDoc);
        if (await db.ProfileSettings.AsNoTracking().SingleOrDefaultAsync(ct) is { } profileSettings)
            yield return Doc(SyncDocName.Settings, ToDoc(profileSettings), Json.SettingsDoc);

        // Exercícios e alimentos personalizados.
        var exercises = await db.Exercises.AsNoTracking().IgnoreAutoIncludes()
            .Where(e => e.OwnerProfileId == profileId).OrderBy(e => e.Id).ToListAsync(ct);
        var exerciseIds = exercises.Select(e => e.Id).ToList();
        var secondary = (await db.ExerciseSecondaryMuscles.AsNoTracking().Where(m => exerciseIds.Contains(m.ExerciseId)).ToListAsync(ct))
            .ToLookup(m => m.ExerciseId, m => m.MuscleGroupId);
        foreach (var exercise in exercises)
            yield return Doc(SyncDocName.Of(SyncDocKind.Exercise, exercise.Id), ToDoc(exercise, secondary[exercise.Id]), Json.ExerciseDoc);

        var foods = await db.Foods.AsNoTracking().IgnoreAutoIncludes()
            .Where(f => f.OwnerProfileId == profileId).OrderBy(f => f.Id).ToListAsync(ct);
        foreach (var food in foods)
            yield return Doc(SyncDocName.Of(SyncDocKind.Food, food.Id), ToDoc(food), Json.FoodDoc);

        // Camadas pessoais: só as que têm algo além dos padrões, referenciadas pela biblioteca ou pelo item próprio.
        foreach (var state in await db.ProfileExerciseStates.AsNoTracking().OrderBy(s => s.ExerciseId).ToListAsync(ct))
            if (SyncScope.HasSyncedData(state) && refs.Exercise(state.ExerciseId) is { } exerciseRef)
                yield return Doc(SyncDocName.State(SyncDocKind.ExerciseState, exerciseRef), ToDoc(state), Json.ExerciseStateDoc);
        foreach (var state in await db.ProfileFoodStates.AsNoTracking().OrderBy(s => s.FoodId).ToListAsync(ct))
            if (SyncScope.HasSyncedData(state) && refs.Food(state.FoodId) is { } foodRef)
                yield return Doc(SyncDocName.State(SyncDocKind.FoodState, foodRef), ToDoc(state), Json.FoodStateDoc);

        // Programas, fichas e versões (os de exemplo ficam no aparelho, com tudo o que depende deles).
        var programs = (await db.Programs.AsNoTracking().OrderBy(p => p.Id).ToListAsync(ct)).Where(SyncScope.Includes).ToList();
        var programIds = programs.Select(p => p.Id).ToHashSet();
        foreach (var program in programs)
            yield return Doc(SyncDocName.Of(SyncDocKind.Program, program.Id), ToDoc(program), Json.ProgramDoc);

        var templates = (await db.Templates.AsNoTracking().OrderBy(t => t.Id).ToListAsync(ct))
            .Where(t => programIds.Contains(t.ProgramId)).ToList();
        var templateIds = templates.Select(t => t.Id).ToHashSet();
        foreach (var template in templates)
            yield return Doc(SyncDocName.Of(SyncDocKind.Template, template.Id), ToDoc(template), Json.TemplateDoc);

        var versions = (await db.TemplateVersions.AsNoTracking().OrderBy(v => v.Id).ToListAsync(ct))
            .Where(v => templateIds.Contains(v.TemplateId)).ToList();
        var plannedByVersion = (await db.TemplateExercises.AsNoTracking().ToListAsync(ct)).ToLookup(e => e.TemplateVersionId);
        var versionIds = new HashSet<Guid>();
        foreach (var version in versions)
        {
            if (ToDoc(version, plannedByVersion[version.Id], refs) is not { } versionDoc) continue;
            versionIds.Add(version.Id);
            yield return Doc(SyncDocName.Of(SyncDocKind.TemplateVersion, version.Id), versionDoc, Json.TemplateVersionDoc);
        }

        var cycles = (await db.TrainingCycles.AsNoTracking().OrderBy(c => c.Id).ToListAsync(ct)).Where(SyncScope.Includes).ToList();
        var phasesByCycle = (await db.TrainingCyclePhases.AsNoTracking().ToListAsync(ct)).ToLookup(p => p.CycleId);
        foreach (var cycle in cycles)
            yield return Doc(SyncDocName.Of(SyncDocKind.Cycle, cycle.Id), ToDoc(cycle, phasesByCycle[cycle.Id], programIds), Json.CycleDoc);

        // Treinos concluídos, com o snapshot inteiro.
        var sessions = (await db.Sessions.AsNoTracking().OrderBy(s => s.Id).ToListAsync(ct)).Where(SyncScope.Includes).ToList();
        var sessionIds = sessions.Select(s => s.Id).ToHashSet();
        var sessionExercises = (await db.SessionExercises.AsNoTracking().ToListAsync(ct))
            .Where(e => sessionIds.Contains(e.SessionId)).ToList();
        var exercisesBySession = sessionExercises.ToLookup(e => e.SessionId);
        var sessionExerciseIds = sessionExercises.Select(e => e.Id).ToHashSet();
        var setsByExercise = (await db.SessionSets.AsNoTracking().ToListAsync(ct))
            .Where(s => sessionExerciseIds.Contains(s.SessionExerciseId)).ToLookup(s => s.SessionExerciseId);
        var linked = new LinkedIds(programIds, templateIds, versionIds);
        foreach (var session in sessions)
            if (ToDoc(session, exercisesBySession[session.Id], setsByExercise, refs, linked) is { } sessionDoc)
                yield return Doc(SyncDocName.Of(SyncDocKind.Session, session.Id), sessionDoc, Json.SessionDoc);

        // Alimentação e água.
        foreach (var entry in await db.FoodEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync(ct))
            if (refs.Food(entry.FoodId) is { } foodRef)
                yield return Doc(SyncDocName.Of(SyncDocKind.FoodEntry, entry.Id), ToDoc(entry, foodRef), Json.FoodEntryDoc);

        var meals = await db.FavoriteMeals.AsNoTracking().OrderBy(m => m.Id).ToListAsync(ct);
        var itemsByMeal = (await db.FavoriteMealItems.AsNoTracking().ToListAsync(ct)).ToLookup(i => i.FavoriteMealId);
        foreach (var meal in meals)
            if (ToDoc(meal, itemsByMeal[meal.Id], refs) is { } mealDoc)
                yield return Doc(SyncDocName.Of(SyncDocKind.FavoriteMeal, meal.Id), mealDoc, Json.FavoriteMealDoc);

        foreach (var water in (await db.WaterEntries.AsNoTracking().OrderBy(w => w.Id).ToListAsync(ct)).Where(SyncScope.Includes))
            yield return Doc(SyncDocName.Of(SyncDocKind.Water, water.Id), ToDoc(water), Json.WaterDoc);

        // Corpo e atividade: digitados e importados de arquivo (a plataforma de saúde fica em cada aparelho).
        foreach (var m in (await db.BodyMeasurements.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct)).Where(SyncScope.Includes))
            yield return Doc(NameOf(m), ToDoc(m), Json.BodyMeasurementDoc);
        foreach (var c in (await db.BodyCircumferences.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct)).Where(SyncScope.Includes))
            yield return Doc(NameOf(c), ToDoc(c), Json.CircumferenceDoc);
        foreach (var v in (await db.DailyHealthValues.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct)).Where(SyncScope.Includes))
            yield return Doc(SyncDocName.DailyValue(v.Date, v.Metric, v.Source), ToDoc(v), Json.DailyValueDoc);
        foreach (var a in (await db.ActivitySessions.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct)).Where(SyncScope.Includes))
            yield return Doc(NameOf(a), ToDoc(a), Json.ActivityDoc);
    }

    private static SyncDocument Doc<T>(SyncDocName name, T doc, JsonTypeInfo<T> info) => new(name, SyncJson.Write(doc, info));

    // Nomes dos registros de corpo e atividade: importados pela origem; medida digitada pelo dia e local; os demais pelo id.
    internal static SyncDocName NameOf(BodyMeasurement m) =>
        m.ExternalId is { } ext ? SyncDocName.External(SyncDocKind.BodyMeasurement, m.Source, ext) : SyncDocName.Of(SyncDocKind.BodyMeasurement, m.Id);

    internal static SyncDocName NameOf(BodyCircumference c) =>
        c.ExternalId is { } ext ? SyncDocName.External(SyncDocKind.Circumference, c.Source, ext)
        : c.Source == Domain.Enums.DataSource.Manual ? SyncDocName.ManualCircumference(c.MeasuredOn, c.Site)
        : SyncDocName.Of(SyncDocKind.Circumference, c.Id);

    internal static SyncDocName NameOf(ActivitySession a) =>
        a.ExternalId is { } ext ? SyncDocName.External(SyncDocKind.Activity, a.Source, ext) : SyncDocName.Of(SyncDocKind.Activity, a.Id);

    /// <summary>Ids que podem ser referenciados por um treino (os demais viram nulos: o vínculo fica só neste aparelho).</summary>
    private sealed record LinkedIds(HashSet<Guid> Programs, HashSet<Guid> Templates, HashSet<Guid> Versions)
    {
        public Guid? Program(Guid? id) => id is { } v && Programs.Contains(v) ? v : null;
        public Guid? Template(Guid? id) => id is { } v && Templates.Contains(v) ? v : null;
        public Guid? Version(Guid? id) => id is { } v && Versions.Contains(v) ? v : null;
    }

    /// <summary>Referências de exercícios e alimentos visíveis ao perfil: a biblioteca pela chave e os próprios pelo id.</summary>
    private sealed class ItemRefs(Dictionary<Guid, string> exercises, Dictionary<Guid, string> foods)
    {
        public string? Exercise(Guid id) => exercises.GetValueOrDefault(id);
        public string? Food(Guid id) => foods.GetValueOrDefault(id);

        public static async Task<ItemRefs> LoadAsync(GymTrackDbContext db, Guid profileId, CancellationToken ct)
        {
            var exercises = await db.Exercises.AsNoTracking().IgnoreAutoIncludes()
                .Select(e => new { e.Id, e.SeedKey, e.OwnerProfileId }).ToListAsync(ct);
            var foods = await db.Foods.AsNoTracking().IgnoreAutoIncludes()
                .Select(f => new { f.Id, f.SeedKey, f.OwnerProfileId }).ToListAsync(ct);
            return new ItemRefs(
                exercises.Select(e => (e.Id, Ref: RefOf(e.Id, e.SeedKey, e.OwnerProfileId, profileId)))
                    .Where(x => x.Ref is not null).ToDictionary(x => x.Id, x => x.Ref!),
                foods.Select(f => (f.Id, Ref: RefOf(f.Id, f.SeedKey, f.OwnerProfileId, profileId)))
                    .Where(x => x.Ref is not null).ToDictionary(x => x.Id, x => x.Ref!));
        }

        private static string? RefOf(Guid id, string? seedKey, Guid? owner, Guid profileId) =>
            owner == profileId ? SyncItemRef.Own(id)
            : owner is null && seedKey is not null ? SyncItemRef.Library(seedKey)
            : null;
    }

    // ---- Entidade → documento ----

    private static ProfileDoc ToDoc(Profile p) => new()
    {
        Name = p.Name, BirthDate = p.BirthDate, BiologicalSex = p.BiologicalSex, HeightCm = p.HeightCm, Goal = p.Goal,
        ExperienceLevel = p.ExperienceLevel, CreatedAt = p.CreatedAt
    };

    private static SettingsDoc ToDoc(ProfileSettings s) => new()
    {
        WeightUnit = s.WeightUnit, DefaultRestSeconds = s.DefaultRestSeconds, AutoStartRestTimer = s.AutoStartRestTimer,
        ShowRpe = s.ShowRpe, ShowRir = s.ShowRir, WeightIncrementKg = s.WeightIncrementKg, FirstDayOfWeek = s.FirstDayOfWeek,
        DailyStepGoal = s.DailyStepGoal, DailyCalorieGoalKcal = s.DailyCalorieGoalKcal, DailyProteinGoalG = s.DailyProteinGoalG,
        DailyCarbsGoalG = s.DailyCarbsGoalG, DailyFatGoalG = s.DailyFatGoalG, DailyFiberGoalG = s.DailyFiberGoalG,
        DailyWaterGoalMl = s.DailyWaterGoalMl, BarWeightKg = s.BarWeightKg, AvailablePlatesKg = s.AvailablePlatesKg,
        WarmupScheme = s.WarmupScheme, WarmupRestSeconds = s.WarmupRestSeconds, DashboardCards = s.DashboardCards,
        DashboardIndicators = s.DashboardIndicators
    };

    private static ExerciseDoc ToDoc(Exercise e, IEnumerable<int> secondary) => new()
    {
        Name = e.Name, NameEn = e.NameEn, PrimaryMuscleGroupId = e.PrimaryMuscleGroupId,
        SecondaryMuscleGroupIds = secondary.Distinct().Order().ToList(), Equipment = e.Equipment, Type = e.Type,
        IsUnilateral = e.IsUnilateral, Description = e.Description, Instructions = e.Instructions,
        CreatedAt = e.CreatedAt, UpdatedAt = e.UpdatedAt
    };

    private static ExerciseStateDoc ToDoc(ProfileExerciseState s) => new()
    {
        IsFavorite = s.IsFavorite, Notes = s.Notes, DefaultRestSeconds = s.DefaultRestSeconds, IsArchived = s.IsArchived
    };

    private static FoodDoc ToDoc(Food f) => new()
    {
        Name = f.Name, Category = f.Category, Description = f.Description, Unit = f.Unit, ReferenceAmount = f.ReferenceAmount,
        EnergyKcal = f.EnergyKcal, ProteinG = f.ProteinG, CarbsG = f.CarbsG, FatG = f.FatG, FiberG = f.FiberG,
        CreatedAt = f.CreatedAt, UpdatedAt = f.UpdatedAt
    };

    private static FoodStateDoc ToDoc(ProfileFoodState s) => new() { IsFavorite = s.IsFavorite, IsArchived = s.IsArchived };

    private static ProgramDoc ToDoc(TrainingProgram p) => new()
    {
        Name = p.Name, Description = p.Description, Goal = p.Goal, StartDate = p.StartDate, EndDate = p.EndDate, Notes = p.Notes,
        Status = p.Status, CreatedAt = p.CreatedAt, UpdatedAt = p.UpdatedAt, ArchivedAt = p.ArchivedAt
    };

    private static TemplateDoc ToDoc(WorkoutTemplate t) => new()
    {
        ProgramId = t.ProgramId, Name = t.Name, Notes = t.Notes, SortOrder = t.SortOrder, ScheduledDays = t.ScheduledDays,
        LineageId = t.LineageId, IsArchived = t.IsArchived, CreatedAt = t.CreatedAt, UpdatedAt = t.UpdatedAt
    };

    /// <summary>Nulo se algum exercício planejado não puder ser referenciado (a versão fica só neste aparelho).</summary>
    private static TemplateVersionDoc? ToDoc(WorkoutTemplateVersion v, IEnumerable<WorkoutTemplateExercise> planned, ItemRefs refs)
    {
        var exercises = new List<TemplateExerciseDoc>();
        foreach (var e in planned.OrderBy(x => x.SortOrder).ThenBy(x => x.Id))
        {
            if (refs.Exercise(e.ExerciseId) is not { } exerciseRef) return null;
            exercises.Add(new TemplateExerciseDoc
            {
                Id = e.Id, Exercise = exerciseRef, SortOrder = e.SortOrder, PlannedSets = e.PlannedSets, WarmupSets = e.WarmupSets,
                RepsMin = e.RepsMin, RepsMax = e.RepsMax, DurationSeconds = e.DurationSeconds, SuggestedWeightKg = e.SuggestedWeightKg,
                RestSeconds = e.RestSeconds, Notes = e.Notes, GroupNumber = e.GroupNumber
            });
        }
        return new TemplateVersionDoc
        {
            TemplateId = v.TemplateId, VersionNumber = v.VersionNumber, ChangeNote = v.ChangeNote, CreatedAt = v.CreatedAt,
            Exercises = exercises
        };
    }

    private static CycleDoc ToDoc(TrainingCycle c, IEnumerable<TrainingCyclePhase> phases, HashSet<Guid> programIds) => new()
    {
        Name = c.Name, StartDate = c.StartDate, EndedOn = c.EndedOn, Notes = c.Notes, CreatedAt = c.CreatedAt, UpdatedAt = c.UpdatedAt,
        Phases = phases.OrderBy(p => p.SortOrder).ThenBy(p => p.Id).Select(p => new CyclePhaseDoc
        {
            Id = p.Id, SortOrder = p.SortOrder, Kind = p.Kind, Weeks = p.Weeks,
            ProgramId = p.ProgramId is { } id && programIds.Contains(id) ? id : null, Notes = p.Notes
        }).ToList()
    };

    /// <summary>Nulo se algum exercício não puder ser referenciado (o treino fica só neste aparelho).</summary>
    private static SessionDoc? ToDoc(WorkoutSession s, IEnumerable<WorkoutSessionExercise> exercises,
        ILookup<Guid, WorkoutSessionSet> setsByExercise, ItemRefs refs, LinkedIds linked)
    {
        var docs = new List<SessionExerciseDoc>();
        foreach (var e in exercises.OrderBy(x => x.SortOrder).ThenBy(x => x.Id))
        {
            if (refs.Exercise(e.ExerciseId) is not { } exerciseRef) return null;
            string? replacedRef = null;
            if (e.ReplacedExerciseId is { } replaced && (replacedRef = refs.Exercise(replaced)) is null) return null;
            docs.Add(new SessionExerciseDoc
            {
                Id = e.Id, Exercise = exerciseRef, TemplateExerciseId = e.TemplateExerciseId, SortOrder = e.SortOrder,
                ExerciseName = e.ExerciseName, ExerciseNameEn = e.ExerciseNameEn, MuscleGroupId = e.MuscleGroupId,
                Equipment = e.Equipment, ExerciseType = e.ExerciseType, IsUnilateral = e.IsUnilateral, ImagePath = e.ImagePath,
                PlannedSets = e.PlannedSets, WarmupSets = e.WarmupSets, RepsMin = e.RepsMin, RepsMax = e.RepsMax,
                PlannedDurationSeconds = e.PlannedDurationSeconds, SuggestedWeightKg = e.SuggestedWeightKg, RestSeconds = e.RestSeconds,
                PlannedNotes = e.PlannedNotes, Notes = e.Notes, GroupNumber = e.GroupNumber, ReplacedExercise = replacedRef,
                ReplacedExerciseName = e.ReplacedExerciseName,
                Sets = setsByExercise[e.Id].OrderBy(x => x.SetNumber).ThenBy(x => x.Id).Select(x => new SessionSetDoc
                {
                    Id = x.Id, SetNumber = x.SetNumber, SetType = x.SetType, TargetReps = x.TargetReps, TargetWeightKg = x.TargetWeightKg,
                    Reps = x.Reps, WeightKg = x.WeightKg, DurationSeconds = x.DurationSeconds, DistanceMeters = x.DistanceMeters,
                    Rpe = x.Rpe, Rir = x.Rir, IsCompleted = x.IsCompleted, CompletedAt = x.CompletedAt, Notes = x.Notes
                }).ToList()
            });
        }
        return new SessionDoc
        {
            ProgramId = linked.Program(s.ProgramId), TemplateId = linked.Template(s.TemplateId),
            TemplateVersionId = linked.Version(s.TemplateVersionId), TemplateLineageId = s.TemplateLineageId,
            ProgramName = s.ProgramName, Name = s.Name, TemplateVersionNumber = s.TemplateVersionNumber, SessionDate = s.SessionDate,
            StartedAt = s.StartedAt, EndedAt = s.EndedAt, PausedSeconds = s.PausedSeconds, DurationSeconds = s.DurationSeconds,
            Notes = s.Notes, TotalVolumeKg = s.TotalVolumeKg, TotalSets = s.TotalSets, TotalReps = s.TotalReps,
            CreatedAt = s.CreatedAt, UpdatedAt = s.UpdatedAt, Exercises = docs
        };
    }

    private static FoodEntryDoc ToDoc(FoodEntry e, string foodRef) => new()
    {
        Date = e.Date, Meal = e.Meal, SortOrder = e.SortOrder, Food = foodRef, FoodName = e.FoodName, Unit = e.Unit,
        ReferenceAmount = e.ReferenceAmount, ReferenceEnergyKcal = e.ReferenceEnergyKcal, ReferenceProteinG = e.ReferenceProteinG,
        ReferenceCarbsG = e.ReferenceCarbsG, ReferenceFatG = e.ReferenceFatG, ReferenceFiberG = e.ReferenceFiberG,
        Quantity = e.Quantity, CreatedAt = e.CreatedAt, UpdatedAt = e.UpdatedAt
    };

    private static FavoriteMealDoc? ToDoc(FavoriteMeal m, IEnumerable<FavoriteMealItem> items, ItemRefs refs)
    {
        var docs = new List<FavoriteMealItemDoc>();
        foreach (var i in items.OrderBy(x => x.SortOrder).ThenBy(x => x.Id))
        {
            if (refs.Food(i.FoodId) is not { } foodRef) return null;
            docs.Add(new FavoriteMealItemDoc { Id = i.Id, Food = foodRef, Quantity = i.Quantity, SortOrder = i.SortOrder });
        }
        return new FavoriteMealDoc { Name = m.Name, Meal = m.Meal, CreatedAt = m.CreatedAt, UpdatedAt = m.UpdatedAt, Items = docs };
    }

    private static WaterDoc ToDoc(WaterEntry w) => new()
    {
        Date = w.Date, LoggedAt = w.LoggedAt, AmountMl = w.AmountMl, CreatedAt = w.CreatedAt, UpdatedAt = w.UpdatedAt
    };

    private static BodyMeasurementDoc ToDoc(BodyMeasurement m) => new()
    {
        MeasuredAt = m.MeasuredAt, MeasuredOn = m.MeasuredOn, WeightKg = m.WeightKg, BodyFatPercent = m.BodyFatPercent,
        LeanMassKg = m.LeanMassKg, FatMassKg = m.FatMassKg, MuscleMassKg = m.MuscleMassKg, Notes = m.Notes, Source = m.Source,
        ExternalId = m.ExternalId, Origin = m.Origin, CreatedAt = m.CreatedAt, UpdatedAt = m.UpdatedAt
    };

    private static CircumferenceDoc ToDoc(BodyCircumference c) => new()
    {
        MeasuredOn = c.MeasuredOn, Site = c.Site, ValueCm = c.ValueCm, Source = c.Source, ExternalId = c.ExternalId,
        Origin = c.Origin, CreatedAt = c.CreatedAt, UpdatedAt = c.UpdatedAt
    };

    private static DailyValueDoc ToDoc(DailyHealthValue v) => new()
    {
        Date = v.Date, Metric = v.Metric, Source = v.Source, Value = v.Value, Origin = v.Origin, CreatedAt = v.CreatedAt,
        UpdatedAt = v.UpdatedAt
    };

    private static ActivityDoc ToDoc(ActivitySession a) => new()
    {
        StartedAt = a.StartedAt, EndedAt = a.EndedAt, Date = a.Date, Kind = a.Kind, Title = a.Title, DistanceMeters = a.DistanceMeters,
        ActiveEnergyKcal = a.ActiveEnergyKcal, Steps = a.Steps, AverageHeartRate = a.AverageHeartRate, Notes = a.Notes,
        Source = a.Source, ExternalId = a.ExternalId, Origin = a.Origin, CreatedAt = a.CreatedAt, UpdatedAt = a.UpdatedAt
    };
}
