using GymTrack.Application.Common;
using GymTrack.Application.Sync;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Domain.Sync;
using GymTrack.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.Infrastructure.Sync;

// Aplicação dos documentos recebidos (docs/sincronizacao.md, "Junção"). Quem decide se o documento recebido vence o
// local é o carimbo (SyncConflict, etapa S3); aqui o documento já venceu e só falta gravá-lo com as regras do app:
// - inclusões e alterações na ordem dos tipos (dependências primeiro); exclusões depois, na ordem inversa;
// - um documento por vez, num ponto de salvamento da transação: inteiro ou nada, sem impedir os outros;
// - referência que ainda não chegou fica para depois (Deferred), nunca vira nula (o aparelho a publicaria sem ela);
// - exclusão de algo usado aqui arquiva ou mantém (como os serviços fazem) e o item volta a subir;
// - nada do aparelho é sobrescrito (PIN, foto, tema, imagem escolhida, dados de exemplo);
// - recordes dos exercícios afetados são recalculados na mesma transação.
internal sealed partial class SyncDocumentStore
{
    private const string Savepoint = "sync_doc";

    // Erros do SQLite para chave primária repetida (o id já existe em outro perfil deste aparelho).
    private const int SqliteConstraint = 19;
    private const int SqliteConstraintPrimaryKey = 1555;

    public async Task<SyncApplyReport> ApplyAsync(Guid profileId, IReadOnlyList<SyncIncoming> documents, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(documents);
        await Background.Switch();
        var report = new SyncApplyReport();
        var batch = Prepare(documents, report);

        await using var db = (await factory.CreateDbContextAsync(ct)).ForProfile(profileId);
        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(p => p.Id == profileId, ct)
                      ?? throw new NotFoundException("Perfil não encontrado.");
        if (!SyncScope.Includes(profile))
            throw new InvalidOperationException("O perfil de exemplo não é sincronizado.");

        var run = new ApplyRun(db, profileId, clock.UtcNow, batch.Where(i => i.Incoming.Deleted).Select(i => i.Name).ToHashSet());
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var item in batch)
        {
            ct.ThrowIfCancellationRequested();
            await tx.CreateSavepointAsync(Savepoint, ct);
            try
            {
                var kept = item.Incoming.Data is { } data
                    ? await UpsertAsync(run, item.Name, data, ct)
                    : await DeleteAsync(run, item.Name, ct);
                await db.SaveChangesAsync(ct);
                await tx.ReleaseSavepointAsync(Savepoint, ct);
                run.Accept();
                (kept ? report.KeptInUse : report.Applied).Add(item.Incoming.Name);
            }
            catch (Exception ex) when (Problem(ex) is { } problem)
            {
                await tx.RollbackToSavepointAsync(Savepoint, ct);
                run.Discard();
                (IsRetryable(problem.Issue) ? report.Deferred : report.Rejected)
                    .Add(new SyncApplyProblem(item.Incoming.Name, problem.Issue, problem.Detail));
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        if (run.AffectedExercises.Count > 0)
            await personalRecords.RebuildForExercisesAsync(new UnitOfWork(db), run.AffectedExercises.ToList(), ct);
        await tx.CommitAsync(ct);

        report.ProfileChanged = run.ProfileChanged;
        report.SettingsChanged = run.SettingsChanged;
        if (run.SettingsChanged) settings.Invalidate();
        return report;
    }

    /// <summary>Ilegível, fora das faixas ou recusado pelo banco: só este documento deixa de ser aplicado.</summary>
    private static (SyncIssue Issue, string? Detail)? Problem(Exception ex) => ex switch
    {
        SyncDataException data => (data.Issue, data.Message),
        DbUpdateException { InnerException: SqliteException { SqliteErrorCode: SqliteConstraint, SqliteExtendedErrorCode: SqliteConstraintPrimaryKey } } =>
            (SyncIssue.IdConflict, "id já usado neste aparelho"),
        DbUpdateException db => (SyncIssue.DatabaseRefused, (db.InnerException ?? db).Message),
        // Falha fechada do contexto (dado de outro perfil ou da biblioteca): recusa o documento, não o lote.
        InvalidOperationException { Message: GymTrackDbContext.RefusedMessage } op => (SyncIssue.DatabaseRefused, op.Message),
        _ => null
    };

    /// <summary>Esperar outro documento ou uma versão nova do app resolve; dado inválido ou recusado, não.</summary>
    private static bool IsRetryable(SyncIssue issue) =>
        issue is SyncIssue.MissingReference or SyncIssue.UnknownLibraryItem or SyncIssue.UnsupportedDocument;

    private sealed record Item(SyncDocName Name, SyncIncoming Incoming);

    /// <summary>Nomes válidos, sem repetição, na ordem de aplicação.</summary>
    private static List<Item> Prepare(IReadOnlyList<SyncIncoming> documents, SyncApplyReport report)
    {
        var items = new List<Item>();
        foreach (var group in documents.GroupBy(d => d.Name, StringComparer.Ordinal))
        {
            var incoming = group.First();
            if (group.Count() > 1)
                report.Rejected.Add(new SyncApplyProblem(incoming.Name, SyncIssue.InvalidData, "documento repetido no lote"));
            else if (!SyncDocName.TryParse(incoming.Name, out var name))
                report.Deferred.Add(new SyncApplyProblem(incoming.Name, SyncIssue.UnsupportedDocument, "tipo desconhecido"));
            else
                items.Add(new Item(name, incoming));
        }
        var upserts = items.Where(i => !i.Incoming.Deleted).OrderBy(i => (int)i.Name.Kind).ThenBy(i => i.Incoming.Name, StringComparer.Ordinal);
        var deletes = items.Where(i => i.Incoming.Deleted).OrderByDescending(i => (int)i.Name.Kind).ThenBy(i => i.Incoming.Name, StringComparer.Ordinal);
        return upserts.Concat(deletes).ToList();
    }

    /// <summary>Grava o documento. Verdadeiro se a exclusão virou arquivamento (o item é usado aqui).</summary>
    private static Task<bool> UpsertAsync(ApplyRun run, SyncDocName name, byte[] data, CancellationToken ct) => name.Kind switch
    {
        SyncDocKind.Profile => UpsertProfileAsync(run, data, ct),
        SyncDocKind.Settings => UpsertSettingsAsync(run, data, ct),
        SyncDocKind.Exercise => UpsertExerciseAsync(run, IdOf(name), data, ct),
        SyncDocKind.Food => UpsertFoodAsync(run, IdOf(name), data, ct),
        SyncDocKind.ExerciseState => UpsertExerciseStateAsync(run, name.Key, data, ct),
        SyncDocKind.FoodState => UpsertFoodStateAsync(run, name.Key, data, ct),
        SyncDocKind.Program => UpsertProgramAsync(run, IdOf(name), data, ct),
        SyncDocKind.Template => UpsertTemplateAsync(run, IdOf(name), data, ct),
        SyncDocKind.TemplateVersion => UpsertTemplateVersionAsync(run, IdOf(name), data, ct),
        SyncDocKind.Cycle => UpsertCycleAsync(run, IdOf(name), data, ct),
        SyncDocKind.Session => UpsertSessionAsync(run, IdOf(name), data, ct),
        SyncDocKind.FoodEntry => UpsertFoodEntryAsync(run, IdOf(name), data, ct),
        SyncDocKind.FavoriteMeal => UpsertFavoriteMealAsync(run, IdOf(name), data, ct),
        SyncDocKind.Water => UpsertWaterAsync(run, IdOf(name), data, ct),
        SyncDocKind.BodyMeasurement => UpsertBodyMeasurementAsync(run, name, data, ct),
        SyncDocKind.Circumference => UpsertCircumferenceAsync(run, name, data, ct),
        SyncDocKind.DailyValue => UpsertDailyValueAsync(run, name, data, ct),
        SyncDocKind.Activity => UpsertActivityAsync(run, name, data, ct),
        _ => throw new SyncDataException(SyncIssue.UnsupportedDocument, "tipo desconhecido")
    };

    private static Task<bool> DeleteAsync(ApplyRun run, SyncDocName name, CancellationToken ct) => name.Kind switch
    {
        // O perfil e as preferências não são excluídos pela sincronização: continuam aqui e voltam a subir.
        SyncDocKind.Profile or SyncDocKind.Settings => Task.FromResult(true),
        SyncDocKind.Exercise => DeleteExerciseAsync(run, IdOf(name), ct),
        SyncDocKind.Food => DeleteFoodAsync(run, IdOf(name), ct),
        SyncDocKind.ExerciseState => DeleteExerciseStateAsync(run, name.Key, ct),
        SyncDocKind.FoodState => DeleteFoodStateAsync(run, name.Key, ct),
        SyncDocKind.Program => DeleteProgramAsync(run, IdOf(name), ct),
        SyncDocKind.Template => DeleteTemplateAsync(run, IdOf(name), ct),
        SyncDocKind.TemplateVersion => DeleteTemplateVersionAsync(run, IdOf(name), ct),
        SyncDocKind.Cycle => DeleteByIdAsync(run.Db.TrainingCycles, IdOf(name), ct),
        SyncDocKind.Session => DeleteSessionAsync(run, IdOf(name), ct),
        SyncDocKind.FoodEntry => DeleteByIdAsync(run.Db.FoodEntries, IdOf(name), ct),
        SyncDocKind.FavoriteMeal => DeleteByIdAsync(run.Db.FavoriteMeals, IdOf(name), ct),
        SyncDocKind.Water => DeleteWhereAsync(run.Db, WaterQuery(run, IdOf(name)), ct),
        SyncDocKind.BodyMeasurement => DeleteWhereAsync(run.Db, BodyMeasurementQuery(run, name), ct),
        SyncDocKind.Circumference => DeleteWhereAsync(run.Db, CircumferenceQuery(run, name), ct),
        SyncDocKind.DailyValue => DeleteWhereAsync(run.Db, DailyValueQuery(run, name), ct),
        SyncDocKind.Activity => DeleteWhereAsync(run.Db, ActivityQuery(run, name), ct),
        _ => throw new SyncDataException(SyncIssue.UnsupportedDocument, "tipo desconhecido")
    };

    private static Guid IdOf(SyncDocName name) =>
        name.TryGetId(out var id) && id != Guid.Empty ? id : throw new SyncDataException(SyncIssue.InvalidData, "nome sem id");

    private static async Task<bool> DeleteByIdAsync<T>(DbSet<T> set, Guid id, CancellationToken ct) where T : Entity
    {
        if (await set.SingleOrDefaultAsync(e => e.Id == id, ct) is { } entity) set.Remove(entity);
        return false;
    }

    private static async Task<bool> DeleteWhereAsync<T>(GymTrackDbContext db, IQueryable<T> query, CancellationToken ct) where T : class
    {
        foreach (var entity in await query.ToListAsync(ct)) db.Remove(entity);
        return false;
    }

    // Registros de exemplo não sincronizam: a exclusão recebida nunca os alcança.
    private static IQueryable<WaterEntry> WaterQuery(ApplyRun run, Guid id) => run.Db.WaterEntries.Where(w => w.Id == id && !w.IsSample);

    // ---- Perfil e preferências ----

    private static async Task<bool> UpsertProfileAsync(ApplyRun run, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.ProfileDoc);
        Check.Text(doc.Name, Profile.NameMaxLength, "nome");
        Check.That(doc.BirthDate is null || (doc.BirthDate >= new DateOnly(1900, 1, 1) && doc.BirthDate <= DateOnly.FromDateTime(run.Now).AddDays(1)), "nascimento");
        Check.Range(doc.HeightCm, 50, 260, "altura");
        Check.Defined(doc.BiologicalSex, "sexo");
        Check.Defined(doc.Goal, "objetivo");
        Check.Defined(doc.ExperienceLevel, "experiência");

        var profile = await run.Db.Profiles.SingleAsync(p => p.Id == run.ProfileId, ct);
        var changed = profile.Name != doc.Name || profile.BirthDate != doc.BirthDate || profile.BiologicalSex != doc.BiologicalSex
                      || profile.HeightCm != doc.HeightCm || profile.Goal != doc.Goal || profile.ExperienceLevel != doc.ExperienceLevel
                      || profile.CreatedAt != doc.CreatedAt;
        if (!changed) return false;
        profile.Name = doc.Name;
        profile.BirthDate = doc.BirthDate;
        profile.BiologicalSex = doc.BiologicalSex;
        profile.HeightCm = doc.HeightCm;
        profile.Goal = doc.Goal;
        profile.ExperienceLevel = doc.ExperienceLevel;
        profile.CreatedAt = doc.CreatedAt;
        profile.UpdatedAt = run.Now;
        run.ProfileTouched();
        return false;
    }

    private static async Task<bool> UpsertSettingsAsync(ApplyRun run, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.SettingsDoc);
        Check.Defined(doc.WeightUnit, "unidade");
        Check.Defined(doc.FirstDayOfWeek, "início da semana");
        Check.Range(doc.DefaultRestSeconds, 0, 1800, "descanso padrão");
        Check.Range(doc.WeightIncrementKg, 0.25m, 50m, "incremento de carga");
        Check.Length(doc.AvailablePlatesKg, PlateInventory.MaxTextLength, "anilhas");
        Check.Length(doc.WarmupScheme, WarmupScheme.MaxTextLength, "aquecimento");
        Check.Length(doc.DashboardCards, DashboardLayout.CardsMaxLength, "cartões do Início");
        Check.Length(doc.DashboardIndicators, DashboardLayout.IndicatorsMaxLength, "indicadores do Início");
        Check.That(DashboardLayout.IsValid(doc.DashboardCards, doc.DashboardIndicators), "Início");

        var s = await run.Db.ProfileSettings.SingleOrDefaultAsync(ct);
        if (s is null)
        {
            s = new ProfileSettings();
            run.Db.ProfileSettings.Add(s);
        }
        var before = SettingsKey(s);
        s.WeightUnit = doc.WeightUnit;
        s.DefaultRestSeconds = doc.DefaultRestSeconds;
        s.AutoStartRestTimer = doc.AutoStartRestTimer;
        s.ShowRpe = doc.ShowRpe;
        s.ShowRir = doc.ShowRir;
        s.WeightIncrementKg = doc.WeightIncrementKg;
        s.FirstDayOfWeek = doc.FirstDayOfWeek;
        s.DailyStepGoal = doc.DailyStepGoal;
        s.DailyCalorieGoalKcal = doc.DailyCalorieGoalKcal;
        s.DailyProteinGoalG = doc.DailyProteinGoalG;
        s.DailyCarbsGoalG = doc.DailyCarbsGoalG;
        s.DailyFatGoalG = doc.DailyFatGoalG;
        s.DailyFiberGoalG = doc.DailyFiberGoalG;
        s.DailyWaterGoalMl = doc.DailyWaterGoalMl;
        s.BarWeightKg = doc.BarWeightKg;
        s.AvailablePlatesKg = doc.AvailablePlatesKg;
        s.WarmupScheme = doc.WarmupScheme;
        s.WarmupRestSeconds = doc.WarmupRestSeconds;
        s.DashboardCards = doc.DashboardCards;
        s.DashboardIndicators = doc.DashboardIndicators;
        Check.That(!s.InvalidGoals().Any(), "metas");
        Check.That(!s.InvalidLoadingTools().Any(), "barra, anilhas e aquecimento");
        if (SettingsKey(s) != before)
        {
            s.UpdatedAt = run.Now;
            run.SettingsTouched();
        }
        return false;
    }

    // Comparação só dos campos que sincronizam (o tema e o som são do aparelho).
    private static string SettingsKey(ProfileSettings s) => SyncJson.Text(new SettingsDoc
    {
        WeightUnit = s.WeightUnit, DefaultRestSeconds = s.DefaultRestSeconds, AutoStartRestTimer = s.AutoStartRestTimer, ShowRpe = s.ShowRpe,
        ShowRir = s.ShowRir, WeightIncrementKg = s.WeightIncrementKg, FirstDayOfWeek = s.FirstDayOfWeek, DailyStepGoal = s.DailyStepGoal,
        DailyCalorieGoalKcal = s.DailyCalorieGoalKcal, DailyProteinGoalG = s.DailyProteinGoalG, DailyCarbsGoalG = s.DailyCarbsGoalG,
        DailyFatGoalG = s.DailyFatGoalG, DailyFiberGoalG = s.DailyFiberGoalG, DailyWaterGoalMl = s.DailyWaterGoalMl, BarWeightKg = s.BarWeightKg,
        AvailablePlatesKg = s.AvailablePlatesKg, WarmupScheme = s.WarmupScheme, WarmupRestSeconds = s.WarmupRestSeconds,
        DashboardCards = s.DashboardCards, DashboardIndicators = s.DashboardIndicators
    }, Json.SettingsDoc);

    // ---- Exercícios e alimentos personalizados, camadas pessoais ----

    private static async Task<bool> UpsertExerciseAsync(ApplyRun run, Guid id, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.ExerciseDoc);
        Check.Text(doc.Name, 100, "nome");
        Check.Length(doc.NameEn, 100, "nome em inglês");
        Check.Length(doc.Description, 2000, "descrição");
        Check.Length(doc.Instructions, 4000, "instruções");
        Check.MuscleGroup(doc.PrimaryMuscleGroupId);
        foreach (var g in doc.SecondaryMuscleGroupIds) Check.MuscleGroup(g);
        Check.That(doc.SecondaryMuscleGroupIds.Distinct().Count() == doc.SecondaryMuscleGroupIds.Count
                   && !doc.SecondaryMuscleGroupIds.Contains(doc.PrimaryMuscleGroupId), "músculos secundários");
        Check.Defined(doc.Equipment, "equipamento");
        Check.Defined(doc.Type, "tipo");

        var exercise = await run.Db.Exercises.Include(e => e.SecondaryMuscles).Include(e => e.Media)
            .SingleOrDefaultAsync(e => e.Id == id, ct);
        if (exercise is not null && exercise.OwnerProfileId != run.ProfileId)
            throw new SyncDataException(SyncIssue.IdConflict, "id de exercício da biblioteca");
        if (exercise is null)
        {
            exercise = new Exercise { Id = id, IsCustom = true, OwnerProfileId = run.ProfileId, PrimaryMuscleGroupId = doc.PrimaryMuscleGroupId };
            run.Db.Exercises.Add(exercise);
            // Como na criação pelo app: imagem provisória do grupo muscular (a mídia é de cada aparelho).
            run.Db.ExerciseMedia.Add(new ExerciseMedia
            {
                ExerciseId = id, Source = MediaSource.Placeholder, Path = MediaPaths.PlaceholderFor(doc.PrimaryMuscleGroupId),
                IsPrimary = true, CreatedAt = run.Now
            });
        }
        else if (exercise.PrimaryMuscleGroupId != doc.PrimaryMuscleGroupId)
        {
            foreach (var media in exercise.Media.Where(m => m.Source == MediaSource.Placeholder))
                media.Path = MediaPaths.PlaceholderFor(doc.PrimaryMuscleGroupId);
        }
        exercise.Name = doc.Name;
        exercise.NameEn = doc.NameEn;
        exercise.PrimaryMuscleGroupId = doc.PrimaryMuscleGroupId;
        exercise.Equipment = doc.Equipment;
        exercise.Type = doc.Type;
        exercise.IsUnilateral = doc.IsUnilateral;
        exercise.Description = doc.Description;
        exercise.Instructions = doc.Instructions;
        exercise.CreatedAt = doc.CreatedAt;
        exercise.UpdatedAt = doc.UpdatedAt;
        var wanted = doc.SecondaryMuscleGroupIds.ToHashSet();
        foreach (var muscle in exercise.SecondaryMuscles.Where(m => !wanted.Contains(m.MuscleGroupId)).ToList())
            run.Db.ExerciseSecondaryMuscles.Remove(muscle);
        foreach (var g in wanted.Where(g => exercise.SecondaryMuscles.All(m => m.MuscleGroupId != g)))
            run.Db.ExerciseSecondaryMuscles.Add(new ExerciseSecondaryMuscle { ExerciseId = id, MuscleGroupId = g });
        return false;
    }

    /// <summary>Como no app: exclui o personalizado nunca usado; o usado é arquivado para o perfil e volta a subir.</summary>
    private static async Task<bool> DeleteExerciseAsync(ApplyRun run, Guid id, CancellationToken ct)
    {
        var exercise = await run.Db.Exercises.Include(e => e.SecondaryMuscles).Include(e => e.Media)
            .SingleOrDefaultAsync(e => e.Id == id && e.OwnerProfileId == run.ProfileId, ct);
        if (exercise is null) return false;
        if (await run.Uow.Exercises.IsReferencedAsync(id, ct))
        {
            var state = await ExerciseStateAsync(run, id, ct);
            state.IsArchived = true;
            state.UpdatedAt = run.Now;
            return true;
        }
        run.Db.Exercises.Remove(exercise);
        return false;
    }

    private static async Task<ProfileExerciseState> ExerciseStateAsync(ApplyRun run, Guid exerciseId, CancellationToken ct)
    {
        var state = await run.Db.ProfileExerciseStates.SingleOrDefaultAsync(s => s.ExerciseId == exerciseId, ct);
        if (state is not null) return state;
        state = new ProfileExerciseState { ExerciseId = exerciseId, UpdatedAt = run.Now };
        run.Db.ProfileExerciseStates.Add(state);
        return state;
    }

    private static async Task<bool> UpsertExerciseStateAsync(ApplyRun run, string itemRef, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.ExerciseStateDoc);
        Check.Length(doc.Notes, 2000, "observações");
        Check.Range(doc.DefaultRestSeconds, 0, 1800, "descanso padrão");
        var exerciseId = await run.ExerciseAsync(itemRef, ct);
        var state = await ExerciseStateAsync(run, exerciseId, ct);
        state.IsFavorite = doc.IsFavorite;
        state.Notes = doc.Notes;
        state.DefaultRestSeconds = doc.DefaultRestSeconds;
        state.IsArchived = doc.IsArchived;
        state.UpdatedAt = run.Now;
        return false;
    }

    /// <summary>Volta aos padrões; a linha só sai se não guardar a imagem escolhida neste aparelho.</summary>
    private static async Task<bool> DeleteExerciseStateAsync(ApplyRun run, string itemRef, CancellationToken ct)
    {
        if (await run.TryExerciseAsync(itemRef, ct) is not { } exerciseId) return false;
        var state = await run.Db.ProfileExerciseStates.SingleOrDefaultAsync(s => s.ExerciseId == exerciseId, ct);
        if (state is null) return false;
        state.IsFavorite = false;
        state.Notes = null;
        state.DefaultRestSeconds = null;
        state.IsArchived = false;
        state.UpdatedAt = run.Now;
        if (state.IsEmpty) run.Db.ProfileExerciseStates.Remove(state);
        return false;
    }

    private static async Task<bool> UpsertFoodAsync(ApplyRun run, Guid id, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.FoodDoc);
        Check.Text(doc.Name, Food.NameMaxLength, "nome");
        Check.Length(doc.Description, Food.DescriptionMaxLength, "descrição");
        Check.Defined(doc.Category, "categoria");
        Check.Defined(doc.Unit, "unidade");
        Check.That(FoodRules.IsValidAmount(doc.ReferenceAmount), "quantidade de referência");
        Check.That(FoodRules.IsValidEnergy(doc.EnergyKcal), "energia");
        Check.That(FoodRules.IsValidNutrient(doc.ProteinG) && FoodRules.IsValidNutrient(doc.CarbsG)
                   && FoodRules.IsValidNutrient(doc.FatG) && FoodRules.IsValidNutrient(doc.FiberG), "nutrientes");

        var food = await run.Db.Foods.SingleOrDefaultAsync(f => f.Id == id, ct);
        if (food is not null && food.OwnerProfileId != run.ProfileId)
            throw new SyncDataException(SyncIssue.IdConflict, "id de alimento da biblioteca");
        if (food is null)
        {
            food = new Food { Id = id, OwnerProfileId = run.ProfileId };
            run.Db.Foods.Add(food);
        }
        // Os registros do diário guardam os valores do momento: corrigir o alimento não os altera (invariante 1).
        food.Name = doc.Name;
        food.Category = doc.Category;
        food.Description = doc.Description;
        food.Unit = doc.Unit;
        food.ReferenceAmount = doc.ReferenceAmount;
        food.EnergyKcal = doc.EnergyKcal;
        food.ProteinG = doc.ProteinG;
        food.CarbsG = doc.CarbsG;
        food.FatG = doc.FatG;
        food.FiberG = doc.FiberG;
        food.CreatedAt = doc.CreatedAt;
        food.UpdatedAt = doc.UpdatedAt;
        return false;
    }

    private static async Task<bool> DeleteFoodAsync(ApplyRun run, Guid id, CancellationToken ct)
    {
        var food = await run.Db.Foods.SingleOrDefaultAsync(f => f.Id == id && f.OwnerProfileId == run.ProfileId, ct);
        if (food is null) return false;
        if (await run.Uow.Foods.IsReferencedAsync(id, ct))
        {
            var state = await FoodStateAsync(run, id, ct);
            state.IsArchived = true;
            state.UpdatedAt = run.Now;
            return true;
        }
        run.Db.Foods.Remove(food);
        return false;
    }

    private static async Task<ProfileFoodState> FoodStateAsync(ApplyRun run, Guid foodId, CancellationToken ct)
    {
        var state = await run.Db.ProfileFoodStates.SingleOrDefaultAsync(s => s.FoodId == foodId, ct);
        if (state is not null) return state;
        state = new ProfileFoodState { FoodId = foodId, UpdatedAt = run.Now };
        run.Db.ProfileFoodStates.Add(state);
        return state;
    }

    private static async Task<bool> UpsertFoodStateAsync(ApplyRun run, string itemRef, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.FoodStateDoc);
        var foodId = await run.FoodAsync(itemRef, ct);
        var state = await FoodStateAsync(run, foodId, ct);
        state.IsFavorite = doc.IsFavorite;
        state.IsArchived = doc.IsArchived;
        state.UpdatedAt = run.Now;
        return false;
    }

    private static async Task<bool> DeleteFoodStateAsync(ApplyRun run, string itemRef, CancellationToken ct)
    {
        if (await run.TryFoodAsync(itemRef, ct) is not { } foodId) return false;
        if (await run.Db.ProfileFoodStates.SingleOrDefaultAsync(s => s.FoodId == foodId, ct) is { } state)
            run.Db.ProfileFoodStates.Remove(state);
        return false;
    }

    // ---- Programas, fichas, versões e ciclos ----

    private static async Task<bool> UpsertProgramAsync(ApplyRun run, Guid id, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.ProgramDoc);
        Check.Text(doc.Name, 100, "nome");
        Check.Length(doc.Description, 1000, "descrição");
        Check.Length(doc.Notes, 2000, "observações");
        Check.Defined(doc.Goal, "objetivo");
        Check.Defined(doc.Status, "situação");
        Check.That(doc.StartDate is null || doc.EndDate is null || doc.EndDate >= doc.StartDate, "datas");

        // Um programa ativo por perfil: fica o atualizado por último; o outro fica inativo (nunca ativa sozinho).
        var status = doc.Status;
        if (status == ProgramStatus.Active
            && await run.Db.Programs.SingleOrDefaultAsync(p => p.Id != id && p.Status == ProgramStatus.Active, ct) is { } active)
        {
            if (!active.IsSample && ActiveProgramRule.FirstStaysActive(active.Id, active.UpdatedAt, id, doc.UpdatedAt))
                status = ProgramStatus.Inactive;
            else
            {
                active.Status = ProgramStatus.Inactive; // sem mudar UpdatedAt: os dois aparelhos chegam ao mesmo documento
                await run.Db.SaveChangesAsync(ct);    // libera o índice único de programa ativo
            }
        }

        var program = await run.Db.Programs.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (program is null)
        {
            program = new TrainingProgram { Id = id };
            run.Db.Programs.Add(program);
        }
        program.Name = doc.Name;
        program.Description = doc.Description;
        program.Goal = doc.Goal;
        program.StartDate = doc.StartDate;
        program.EndDate = doc.EndDate;
        program.Notes = doc.Notes;
        program.Status = status;
        program.CreatedAt = doc.CreatedAt;
        program.UpdatedAt = doc.UpdatedAt;
        program.ArchivedAt = doc.ArchivedAt;
        return false;
    }

    /// <summary>Exclusão definitiva, como no app: fichas e versões saem; treinos e fases de ciclo perdem só o vínculo.</summary>
    private static Task<bool> DeleteProgramAsync(ApplyRun run, Guid id, CancellationToken ct) =>
        DeleteByIdAsync(run.Db.Programs, id, ct);

    private static async Task<bool> UpsertTemplateAsync(ApplyRun run, Guid id, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.TemplateDoc);
        Check.Text(doc.Name, 100, "nome");
        Check.Length(doc.Notes, 2000, "observações");
        Check.That((int)doc.ScheduledDays is >= 0 and <= 127, "dias");
        Check.That(doc.LineageId != Guid.Empty, "linhagem");
        await run.RequireAsync(run.Db.Programs, doc.ProgramId, ct);

        var template = await run.Db.Templates.SingleOrDefaultAsync(t => t.Id == id, ct);
        if (template is null)
        {
            template = new WorkoutTemplate { Id = id };
            run.Db.Templates.Add(template);
        }
        template.ProgramId = doc.ProgramId;
        template.Name = doc.Name;
        template.Notes = doc.Notes;
        template.SortOrder = doc.SortOrder;
        template.ScheduledDays = doc.ScheduledDays;
        template.LineageId = doc.LineageId;
        template.IsArchived = doc.IsArchived;
        template.CreatedAt = doc.CreatedAt;
        template.UpdatedAt = doc.UpdatedAt;
        return false;
    }

    /// <summary>Como no app: a ficha nunca usada sai; a usada é arquivada. Se o programa sai no mesmo lote, ela sai com ele.</summary>
    private static async Task<bool> DeleteTemplateAsync(ApplyRun run, Guid id, CancellationToken ct)
    {
        var template = await run.Db.Templates.SingleOrDefaultAsync(t => t.Id == id, ct);
        if (template is null || run.Deletes(SyncDocKind.Program, template.ProgramId)) return false;
        if (!await run.Uow.Templates.IsTemplateUsedAsync(id, ct))
        {
            run.Db.Templates.Remove(template);
            return false;
        }
        template.IsArchived = true;
        template.UpdatedAt = run.Now;
        return true;
    }

    private static async Task<bool> UpsertTemplateVersionAsync(ApplyRun run, Guid id, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.TemplateVersionDoc);
        Check.That(doc.VersionNumber >= 1, "número da versão");
        Check.Length(doc.ChangeNote, 300, "nota da versão");
        Check.DistinctIds(doc.Exercises.Select(e => e.Id));
        foreach (var e in doc.Exercises)
        {
            Check.Range(e.PlannedSets, 1, 20, "séries");
            Check.Range(e.WarmupSets, 0, 10, "séries de aquecimento");
            Check.Range(e.RepsMin, 1, 100, "repetições mínimas");
            Check.Range(e.RepsMax, 1, 100, "repetições máximas");
            Check.That(e.RepsMin is null || e.RepsMax is null || e.RepsMin <= e.RepsMax, "faixa de repetições");
            Check.Range(e.DurationSeconds, 1, 86400, "duração");
            Check.Range(e.SuggestedWeightKg, 0, 2000, "carga sugerida");
            Check.Range(e.RestSeconds, 0, 1800, "descanso");
            Check.Length(e.Notes, 500, "observações");
            Check.That(e.GroupNumber is null or >= 1, "grupo");
        }
        Check.Groups(doc.Exercises.Select(e => (e.SortOrder, e.Id, e.GroupNumber)));
        await run.RequireAsync(run.Db.Templates, doc.TemplateId, ct);
        var exerciseIds = new List<Guid>();
        foreach (var e in doc.Exercises) exerciseIds.Add(await run.ExerciseAsync(e.Exercise, ct));

        var version = await run.Db.TemplateVersions.Include(v => v.Exercises).SingleOrDefaultAsync(v => v.Id == id, ct);
        if (version is not null && version.TemplateId != doc.TemplateId)
            throw new SyncDataException(SyncIssue.InvalidData, "versão de outra ficha");

        // Número repetido (versões criadas offline nos dois aparelhos): fica com ele a criada antes.
        var slots = await run.Db.TemplateVersions.Where(v => v.TemplateId == doc.TemplateId)
            .Select(v => new TemplateVersionSlot(v.Id, v.VersionNumber, v.CreatedAt)).ToListAsync(ct);
        var numbers = TemplateVersionNumbering.Merge(slots, new TemplateVersionSlot(id, doc.VersionNumber, doc.CreatedAt));
        if (version is not null && version.VersionNumber != numbers[id])
        {
            version.VersionNumber = 0; // tira a versão do caminho antes de renumerar (índice único por ficha e número)
            await run.Db.SaveChangesAsync(ct);
        }
        foreach (var (otherId, number) in numbers.Where(n => n.Key != id))
        {
            var other = await run.Db.TemplateVersions.SingleAsync(v => v.Id == otherId, ct);
            other.VersionNumber = number;
            await run.Db.SaveChangesAsync(ct);
        }

        if (version is null)
        {
            version = new WorkoutTemplateVersion { Id = id, TemplateId = doc.TemplateId };
            run.Db.TemplateVersions.Add(version);
        }
        version.VersionNumber = numbers[id];
        version.ChangeNote = doc.ChangeNote;
        version.CreatedAt = doc.CreatedAt;
        SyncChildren(run.Db, version.Exercises, doc.Exercises.Zip(exerciseIds).ToList(), p => p.First.Id,
            p => new WorkoutTemplateExercise { Id = p.First.Id, TemplateVersionId = id },
            (entity, p) =>
            {
                var (e, exerciseId) = p;
                entity.ExerciseId = exerciseId;
                entity.SortOrder = e.SortOrder;
                entity.PlannedSets = e.PlannedSets;
                entity.WarmupSets = e.WarmupSets;
                entity.RepsMin = e.RepsMin;
                entity.RepsMax = e.RepsMax;
                entity.DurationSeconds = e.DurationSeconds;
                entity.SuggestedWeightKg = e.SuggestedWeightKg;
                entity.RestSeconds = e.RestSeconds;
                entity.Notes = e.Notes;
                entity.GroupNumber = e.GroupNumber;
            });
        return false;
    }

    /// <summary>
    /// Versão usada por um treino daqui fica (o histórico aponta para ela), e a ficha fica com pelo menos uma versão.
    /// Se a ficha ou o programa saem no mesmo lote, a versão sai com eles.
    /// </summary>
    private static async Task<bool> DeleteTemplateVersionAsync(ApplyRun run, Guid id, CancellationToken ct)
    {
        var version = await run.Db.TemplateVersions.SingleOrDefaultAsync(v => v.Id == id, ct);
        if (version is null) return false;
        var template = await run.Db.Templates.AsNoTracking().SingleAsync(t => t.Id == version.TemplateId, ct);
        if (run.Deletes(SyncDocKind.Program, template.ProgramId)) return false;
        if (await run.Uow.Templates.IsVersionUsedAsync(id, ct)) return true;
        if (run.Deletes(SyncDocKind.Template, template.Id) && !await run.Uow.Templates.IsTemplateUsedAsync(template.Id, ct)) return false;
        if (!await run.Db.TemplateVersions.AnyAsync(v => v.TemplateId == template.Id && v.Id != id, ct)) return true;
        run.Db.TemplateVersions.Remove(version);
        return false;
    }

    private static async Task<bool> UpsertCycleAsync(ApplyRun run, Guid id, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.CycleDoc);
        Check.Text(doc.Name, TrainingCycle.NameMaxLength, "nome");
        Check.Length(doc.Notes, TrainingCycle.NotesMaxLength, "observações");
        Check.That(doc.EndedOn is null || doc.EndedOn >= doc.StartDate, "encerramento");
        Check.That(doc.Phases.Count is >= 1 and <= CyclePlanner.MaxPhases, "fases");
        Check.That(doc.Phases.Sum(p => p.Weeks) <= CyclePlanner.MaxTotalWeeks, "semanas");
        Check.DistinctIds(doc.Phases.Select(p => p.Id));
        foreach (var p in doc.Phases)
        {
            Check.Defined(p.Kind, "tipo da fase");
            Check.Range(p.Weeks, 1, TrainingCyclePhase.MaxWeeks, "semanas da fase");
            Check.Length(p.Notes, TrainingCyclePhase.NotesMaxLength, "observações da fase");
            if (p.ProgramId is { } programId) await run.RequireAsync(run.Db.Programs, programId, ct);
        }

        var cycle = await run.Db.TrainingCycles.Include(c => c.Phases).SingleOrDefaultAsync(c => c.Id == id, ct);
        if (cycle is null)
        {
            cycle = new TrainingCycle { Id = id };
            run.Db.TrainingCycles.Add(cycle);
        }
        cycle.Name = doc.Name;
        cycle.StartDate = doc.StartDate;
        cycle.EndedOn = doc.EndedOn;
        cycle.Notes = doc.Notes;
        cycle.CreatedAt = doc.CreatedAt;
        cycle.UpdatedAt = doc.UpdatedAt;
        SyncChildren(run.Db, cycle.Phases, doc.Phases, p => p.Id, p => new TrainingCyclePhase { Id = p.Id, CycleId = id },
            (entity, p) =>
            {
                entity.SortOrder = p.SortOrder;
                entity.Kind = p.Kind;
                entity.Weeks = p.Weeks;
                entity.ProgramId = p.ProgramId;
                entity.Notes = p.Notes;
            });
        return false;
    }

    // ---- Treinos ----

    private static async Task<bool> UpsertSessionAsync(ApplyRun run, Guid id, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.SessionDoc);
        Check.Text(doc.Name, 100, "nome");
        Check.Length(doc.ProgramName, 100, "programa");
        Check.Length(doc.Notes, 2000, "observações");
        Check.That(doc.TotalVolumeKg >= 0 && doc.TotalSets >= 0 && doc.TotalReps >= 0 && doc.PausedSeconds >= 0, "totais");
        Check.That(doc.DurationSeconds is null or >= 0, "duração");
        Check.That(doc.EndedAt is null || doc.EndedAt >= doc.StartedAt, "horário");
        Check.DistinctIds(doc.Exercises.Select(e => e.Id).Concat(doc.Exercises.SelectMany(e => e.Sets).Select(s => s.Id)));
        foreach (var e in doc.Exercises)
        {
            Check.Text(e.ExerciseName, 100, "nome do exercício");
            Check.Length(e.ExerciseNameEn, 100, "nome em inglês");
            Check.MediaPath(e.ImagePath);
            Check.Length(e.PlannedNotes, 500, "observações planejadas");
            Check.Length(e.Notes, 1000, "observações");
            Check.Length(e.ReplacedExerciseName, 100, "exercício planejado");
            Check.That((e.ReplacedExercise is null) == (e.ReplacedExerciseName is null), "troca de exercício");
            Check.That(e.GroupNumber is null or >= 1, "grupo");
            Check.MuscleGroup(e.MuscleGroupId);
            Check.Defined(e.Equipment, "equipamento");
            Check.Defined(e.ExerciseType, "tipo");
            foreach (var s in e.Sets)
            {
                Check.Defined(s.SetType, "tipo de série");
                Check.That(s.Reps is null or >= 0 && s.TargetReps is null or >= 0 && s.DurationSeconds is null or >= 0, "valores da série");
                Check.That(s.WeightKg is null or >= 0 && s.TargetWeightKg is null or >= 0 && s.DistanceMeters is null or >= 0, "valores da série");
                Check.Range(s.Rpe, 1, 10, "RPE");
                Check.Range(s.Rir, 0, 10, "RIR");
                Check.Length(s.Notes, 500, "observações da série");
            }
        }
        Check.Groups(doc.Exercises.Select(e => (e.SortOrder, e.Id, e.GroupNumber)));
        if (doc.ProgramId is { } programId) await run.RequireAsync(run.Db.Programs, programId, ct);
        if (doc.TemplateId is { } templateId) await run.RequireAsync(run.Db.Templates, templateId, ct);
        if (doc.TemplateVersionId is { } versionId) await run.RequireAsync(run.Db.TemplateVersions, versionId, ct);
        var performed = new Dictionary<Guid, (Guid Exercise, Guid? Replaced)>();
        foreach (var e in doc.Exercises)
            performed[e.Id] = (await run.ExerciseAsync(e.Exercise, ct),
                e.ReplacedExercise is { } replaced ? await run.ExerciseAsync(replaced, ct) : null);

        var session = await run.Db.Sessions.Include(s => s.Exercises).ThenInclude(e => e.Sets).SingleOrDefaultAsync(s => s.Id == id, ct);
        if (session is { Status: not SessionStatus.Completed })
            throw new SyncDataException(SyncIssue.IdConflict, "treino em andamento neste aparelho");
        if (session is null)
        {
            session = new WorkoutSession { Id = id };
            run.Db.Sessions.Add(session);
        }
        run.Affect(session.Exercises.Select(e => e.ExerciseId));
        session.ProgramId = doc.ProgramId;
        session.TemplateId = doc.TemplateId;
        session.TemplateVersionId = doc.TemplateVersionId;
        session.TemplateLineageId = doc.TemplateLineageId;
        session.ProgramName = doc.ProgramName;
        session.Name = doc.Name;
        session.TemplateVersionNumber = doc.TemplateVersionNumber;
        session.SessionDate = doc.SessionDate;
        session.StartedAt = doc.StartedAt;
        session.EndedAt = doc.EndedAt;
        session.PausedAt = null;
        session.PausedSeconds = doc.PausedSeconds;
        session.DurationSeconds = doc.DurationSeconds;
        session.Status = SessionStatus.Completed;
        session.Notes = doc.Notes;
        session.TotalVolumeKg = doc.TotalVolumeKg;
        session.TotalSets = doc.TotalSets;
        session.TotalReps = doc.TotalReps;
        session.CreatedAt = doc.CreatedAt;
        session.UpdatedAt = doc.UpdatedAt;
        SyncChildren(run.Db, session.Exercises, doc.Exercises, e => e.Id, e => new WorkoutSessionExercise { Id = e.Id, SessionId = id },
            (entity, e) =>
            {
                (entity.ExerciseId, entity.ReplacedExerciseId) = performed[e.Id];
                entity.TemplateExerciseId = e.TemplateExerciseId;
                entity.SortOrder = e.SortOrder;
                entity.ExerciseName = e.ExerciseName;
                entity.ExerciseNameEn = e.ExerciseNameEn;
                entity.MuscleGroupId = e.MuscleGroupId;
                entity.Equipment = e.Equipment;
                entity.ExerciseType = e.ExerciseType;
                entity.IsUnilateral = e.IsUnilateral;
                entity.ImagePath = e.ImagePath;
                entity.PlannedSets = e.PlannedSets;
                entity.WarmupSets = e.WarmupSets;
                entity.RepsMin = e.RepsMin;
                entity.RepsMax = e.RepsMax;
                entity.PlannedDurationSeconds = e.PlannedDurationSeconds;
                entity.SuggestedWeightKg = e.SuggestedWeightKg;
                entity.RestSeconds = e.RestSeconds;
                entity.PlannedNotes = e.PlannedNotes;
                entity.Notes = e.Notes;
                entity.GroupNumber = e.GroupNumber;
                entity.ReplacedExerciseName = e.ReplacedExerciseName;
                SyncChildren(run.Db, entity.Sets, e.Sets, s => s.Id, s => new WorkoutSessionSet { Id = s.Id, SessionExerciseId = e.Id },
                    (set, s) =>
                    {
                        set.SetNumber = s.SetNumber;
                        set.SetType = s.SetType;
                        set.TargetReps = s.TargetReps;
                        set.TargetWeightKg = s.TargetWeightKg;
                        set.Reps = s.Reps;
                        set.WeightKg = s.WeightKg;
                        set.DurationSeconds = s.DurationSeconds;
                        set.DistanceMeters = s.DistanceMeters;
                        set.Rpe = s.Rpe;
                        set.Rir = s.Rir;
                        set.IsCompleted = s.IsCompleted;
                        set.CompletedAt = s.CompletedAt;
                        set.Notes = s.Notes;
                    });
            });
        run.Affect(performed.Values.Select(p => p.Exercise));
        return false;
    }

    private static async Task<bool> DeleteSessionAsync(ApplyRun run, Guid id, CancellationToken ct)
    {
        var session = await run.Db.Sessions.Include(s => s.Exercises).SingleOrDefaultAsync(s => s.Id == id, ct);
        if (session is null) return false;
        if (session.Status != SessionStatus.Completed) return true; // não apaga um treino em andamento
        run.Affect(session.Exercises.Select(e => e.ExerciseId));
        run.Db.Sessions.Remove(session);
        return false;
    }

    // ---- Alimentação e água ----

    private static async Task<bool> UpsertFoodEntryAsync(ApplyRun run, Guid id, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.FoodEntryDoc);
        Check.Defined(doc.Meal, "refeição");
        Check.Defined(doc.Unit, "unidade");
        Check.Text(doc.FoodName, Food.NameMaxLength, "alimento");
        Check.That(doc.SortOrder >= 0, "ordem");
        Check.That(FoodRules.IsValidAmount(doc.ReferenceAmount) && FoodRules.IsValidAmount(doc.Quantity), "quantidade");
        Check.That(FoodRules.IsValidEnergy(doc.ReferenceEnergyKcal), "energia");
        Check.That(FoodRules.IsValidNutrient(doc.ReferenceProteinG) && FoodRules.IsValidNutrient(doc.ReferenceCarbsG)
                   && FoodRules.IsValidNutrient(doc.ReferenceFatG) && FoodRules.IsValidNutrient(doc.ReferenceFiberG), "nutrientes");
        var foodId = await run.FoodAsync(doc.Food, ct);

        var entry = await run.Db.FoodEntries.SingleOrDefaultAsync(e => e.Id == id, ct);
        if (entry is null)
        {
            entry = new FoodEntry { Id = id };
            run.Db.FoodEntries.Add(entry);
        }
        entry.Date = doc.Date;
        entry.Meal = doc.Meal;
        entry.SortOrder = doc.SortOrder;
        entry.FoodId = foodId;
        entry.FoodName = doc.FoodName;
        entry.Unit = doc.Unit;
        entry.ReferenceAmount = doc.ReferenceAmount;
        entry.ReferenceEnergyKcal = doc.ReferenceEnergyKcal;
        entry.ReferenceProteinG = doc.ReferenceProteinG;
        entry.ReferenceCarbsG = doc.ReferenceCarbsG;
        entry.ReferenceFatG = doc.ReferenceFatG;
        entry.ReferenceFiberG = doc.ReferenceFiberG;
        entry.Quantity = doc.Quantity;
        entry.CreatedAt = doc.CreatedAt;
        entry.UpdatedAt = doc.UpdatedAt;
        return false;
    }

    private static async Task<bool> UpsertFavoriteMealAsync(ApplyRun run, Guid id, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.FavoriteMealDoc);
        Check.Text(doc.Name, FavoriteMeal.NameMaxLength, "nome");
        Check.Defined(doc.Meal, "refeição");
        Check.DistinctIds(doc.Items.Select(i => i.Id));
        foreach (var i in doc.Items) Check.That(FoodRules.IsValidAmount(i.Quantity), "quantidade");
        var foods = new List<Guid>();
        foreach (var i in doc.Items) foods.Add(await run.FoodAsync(i.Food, ct));

        var meal = await run.Db.FavoriteMeals.Include(m => m.Items).SingleOrDefaultAsync(m => m.Id == id, ct);
        if (meal is null)
        {
            meal = new FavoriteMeal { Id = id };
            run.Db.FavoriteMeals.Add(meal);
        }
        meal.Name = doc.Name;
        meal.Meal = doc.Meal;
        meal.CreatedAt = doc.CreatedAt;
        meal.UpdatedAt = doc.UpdatedAt;
        SyncChildren(run.Db, meal.Items, doc.Items.Zip(foods).ToList(), p => p.First.Id,
            p => new FavoriteMealItem { Id = p.First.Id, FavoriteMealId = id },
            (entity, p) =>
            {
                entity.FoodId = p.Second;
                entity.Quantity = p.First.Quantity;
                entity.SortOrder = p.First.SortOrder;
            });
        return false;
    }

    private static async Task<bool> UpsertWaterAsync(ApplyRun run, Guid id, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.WaterDoc);
        Check.That(HydrationRules.IsValidAmount(doc.AmountMl), "quantidade");
        var water = await run.Db.WaterEntries.SingleOrDefaultAsync(w => w.Id == id, ct);
        if (water is { IsSample: true }) throw new SyncDataException(SyncIssue.IdConflict, "registro de exemplo");
        if (water is null)
        {
            water = new WaterEntry { Id = id };
            run.Db.WaterEntries.Add(water);
        }
        water.Date = doc.Date;
        water.LoggedAt = doc.LoggedAt;
        water.AmountMl = doc.AmountMl;
        water.CreatedAt = doc.CreatedAt;
        water.UpdatedAt = doc.UpdatedAt;
        return false;
    }

    // ---- Corpo e atividade (digitados e importados de arquivo) ----
    // Importados são casados pela origem e pelo id externo; a medida digitada, pelo dia e local; o total diário, pelo
    // dia, métrica e fonte. A linha casada pode ter outro id neste aparelho: o id não sai no documento.

    private static IQueryable<BodyMeasurement> BodyMeasurementQuery(ApplyRun run, SyncDocName name)
    {
        if (ParseExternal(name) is (var source, var externalId))
            return run.Db.BodyMeasurements.Where(m => m.Source == source && m.ExternalId == externalId && !m.IsSample);
        var id = IdOf(name);
        return run.Db.BodyMeasurements.Where(m => m.Id == id && m.ExternalId == null && !m.IsSample);
    }

    private static async Task<bool> UpsertBodyMeasurementAsync(ApplyRun run, SyncDocName name, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.BodyMeasurementDoc);
        CheckSource(doc.Source, doc.ExternalId, doc.Origin);
        Check.Length(doc.Notes, BodyMeasurement.NotesMaxLength, "observações");
        Check.That(doc.WeightKg is not null || doc.BodyFatPercent is not null || doc.LeanMassKg is not null
                   || doc.FatMassKg is not null || doc.MuscleMassKg is not null, "medida vazia");
        Check.Positive(doc.WeightKg, 1000, "peso");
        Check.Range(doc.BodyFatPercent, 0, 100, "gordura corporal");
        Check.Positive(doc.LeanMassKg, 1000, "massa magra");
        Check.Positive(doc.FatMassKg, 1000, "massa gorda");
        Check.Positive(doc.MuscleMassKg, 1000, "massa muscular");
        var expected = doc.ExternalId is { } ext ? SyncDocName.External(SyncDocKind.BodyMeasurement, doc.Source, ext) : SyncDocName.Of(SyncDocKind.BodyMeasurement, IdOf(name));
        Check.That(expected == name, "nome");

        var m = await BodyMeasurementQuery(run, name).SingleOrDefaultAsync(ct)
                ?? await NewRowAsync(run, run.Db.BodyMeasurements, name, () => new BodyMeasurement(), ct);
        m.MeasuredAt = doc.MeasuredAt;
        m.MeasuredOn = doc.MeasuredOn;
        m.WeightKg = doc.WeightKg;
        m.BodyFatPercent = doc.BodyFatPercent;
        m.LeanMassKg = doc.LeanMassKg;
        m.FatMassKg = doc.FatMassKg;
        m.MuscleMassKg = doc.MuscleMassKg;
        m.Notes = doc.Notes;
        m.Source = doc.Source;
        m.ExternalId = doc.ExternalId;
        m.Origin = doc.Origin;
        m.CreatedAt = doc.CreatedAt;
        m.UpdatedAt = doc.UpdatedAt;
        return false;
    }

    private static IQueryable<BodyCircumference> CircumferenceQuery(ApplyRun run, SyncDocName name)
    {
        if (ParseExternal(name) is (var source, var externalId))
            return run.Db.BodyCircumferences.Where(c => c.Source == source && c.ExternalId == externalId && !c.IsSample);
        if (ParseManualCircumference(name) is (var day, var site))
            return run.Db.BodyCircumferences.Where(c => c.Source == DataSource.Manual && c.MeasuredOn == day && c.Site == site);
        var id = IdOf(name);
        return run.Db.BodyCircumferences.Where(c => c.Id == id && c.ExternalId == null && c.Source != DataSource.Manual && !c.IsSample);
    }

    private static async Task<bool> UpsertCircumferenceAsync(ApplyRun run, SyncDocName name, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.CircumferenceDoc);
        CheckSource(doc.Source, doc.ExternalId, doc.Origin);
        Check.Defined(doc.Site, "local");
        Check.Positive(doc.ValueCm, 400, "medida");
        var expected = doc.ExternalId is { } ext ? SyncDocName.External(SyncDocKind.Circumference, doc.Source, ext)
            : doc.Source == DataSource.Manual ? SyncDocName.ManualCircumference(doc.MeasuredOn, doc.Site)
            : SyncDocName.Of(SyncDocKind.Circumference, IdOf(name));
        Check.That(expected == name, "nome");

        var c = await CircumferenceQuery(run, name).SingleOrDefaultAsync(ct)
                ?? await NewRowAsync(run, run.Db.BodyCircumferences, name, () => new BodyCircumference(), ct);
        c.MeasuredOn = doc.MeasuredOn;
        c.Site = doc.Site;
        c.ValueCm = doc.ValueCm;
        c.Source = doc.Source;
        c.ExternalId = doc.ExternalId;
        c.Origin = doc.Origin;
        c.IsSample = false; // a medida digitada do dia substitui a de exemplo (uma por dia e local)
        c.CreatedAt = doc.CreatedAt;
        c.UpdatedAt = doc.UpdatedAt;
        return false;
    }

    private static IQueryable<DailyHealthValue> DailyValueQuery(ApplyRun run, SyncDocName name)
    {
        var (day, metric, source) = ParseDailyValue(name) ?? throw new SyncDataException(SyncIssue.InvalidData, "nome");
        return run.Db.DailyHealthValues.Where(v => v.Date == day && v.Metric == metric && v.Source == source);
    }

    private static async Task<bool> UpsertDailyValueAsync(ApplyRun run, SyncDocName name, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.DailyValueDoc);
        CheckSource(doc.Source, null, doc.Origin);
        Check.Defined(doc.Metric, "métrica");
        Check.Range(doc.Value, 0, 500_000, "valor");
        Check.That(SyncDocName.DailyValue(doc.Date, doc.Metric, doc.Source) == name, "nome");

        var v = await DailyValueQuery(run, name).SingleOrDefaultAsync(ct);
        if (v is null)
        {
            v = new DailyHealthValue();
            run.Db.DailyHealthValues.Add(v);
        }
        v.Date = doc.Date;
        v.Metric = doc.Metric;
        v.Source = doc.Source;
        v.Value = doc.Value;
        v.Origin = doc.Origin;
        v.IsSample = false; // um valor por dia, métrica e fonte: o recebido substitui o de exemplo
        v.CreatedAt = doc.CreatedAt;
        v.UpdatedAt = doc.UpdatedAt;
        return false;
    }

    private static IQueryable<ActivitySession> ActivityQuery(ApplyRun run, SyncDocName name)
    {
        if (ParseExternal(name) is (var source, var externalId))
            return run.Db.ActivitySessions.Where(a => a.Source == source && a.ExternalId == externalId && !a.IsSample);
        var id = IdOf(name);
        return run.Db.ActivitySessions.Where(a => a.Id == id && a.ExternalId == null && !a.IsSample);
    }

    private static async Task<bool> UpsertActivityAsync(ApplyRun run, SyncDocName name, byte[] data, CancellationToken ct)
    {
        var doc = SyncJson.Read(data, Json.ActivityDoc);
        CheckSource(doc.Source, doc.ExternalId, doc.Origin);
        Check.Defined(doc.Kind, "tipo");
        Check.That(doc.EndedAt >= doc.StartedAt, "horário");
        Check.Length(doc.Title, ActivitySession.TitleMaxLength, "título");
        Check.Length(doc.Notes, ActivitySession.NotesMaxLength, "observações");
        Check.Range(doc.DistanceMeters, 0, 1_000_000, "distância");
        Check.Range(doc.ActiveEnergyKcal, 0, 20_000, "energia");
        Check.Range(doc.Steps, 0, 200_000, "passos");
        Check.Range(doc.AverageHeartRate, 20, 250, "frequência cardíaca");
        var expected = doc.ExternalId is { } ext ? SyncDocName.External(SyncDocKind.Activity, doc.Source, ext) : SyncDocName.Of(SyncDocKind.Activity, IdOf(name));
        Check.That(expected == name, "nome");

        var a = await ActivityQuery(run, name).SingleOrDefaultAsync(ct)
                ?? await NewRowAsync(run, run.Db.ActivitySessions, name, () => new ActivitySession(), ct);
        a.StartedAt = doc.StartedAt;
        a.EndedAt = doc.EndedAt;
        a.Date = doc.Date;
        a.Kind = doc.Kind;
        a.Title = doc.Title;
        a.DistanceMeters = doc.DistanceMeters;
        a.ActiveEnergyKcal = doc.ActiveEnergyKcal;
        a.Steps = doc.Steps;
        a.AverageHeartRate = doc.AverageHeartRate;
        a.Notes = doc.Notes;
        a.Source = doc.Source;
        a.ExternalId = doc.ExternalId;
        a.Origin = doc.Origin;
        a.CreatedAt = doc.CreatedAt;
        a.UpdatedAt = doc.UpdatedAt;
        return false;
    }

    /// <summary>
    /// Linha nova: com o id do nome (registro criado no app) ou um id novo deste aparelho (chave natural). Um id que já
    /// existe aqui fora da consulta (exemplo ou outra origem) é conflito, não substituição.
    /// </summary>
    private static async Task<T> NewRowAsync<T>(ApplyRun run, DbSet<T> set, SyncDocName name, Func<T> create, CancellationToken ct) where T : Entity
    {
        var row = create();
        if (name.TryGetId(out var id))
        {
            if (await set.AnyAsync(e => e.Id == id, ct)) throw new SyncDataException(SyncIssue.IdConflict, "id já usado neste perfil");
            row.Id = id;
        }
        set.Add(row);
        return row;
    }

    private static void CheckSource(DataSource source, string? externalId, string? origin)
    {
        Check.Defined(source, "origem");
        Check.That(SyncScope.IncludesSource(source), "origem que não sincroniza");
        Check.That(externalId is null || (externalId.Length is > 0 and <= BodyMeasurement.ExternalIdMaxLength), "id externo");
        Check.Length(origin, BodyMeasurement.OriginMaxLength, "origem");
    }

    private static (DataSource Source, string Id)? ParseExternal(SyncDocName name)
    {
        if (!name.Key.StartsWith(SyncDocName.ExternalPrefix, StringComparison.Ordinal)) return null;
        var rest = name.Key[SyncDocName.ExternalPrefix.Length..];
        var colon = rest.IndexOf(':');
        if (colon <= 0 || !int.TryParse(rest.AsSpan(0, colon), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var source)
            || colon == rest.Length - 1)
            throw new SyncDataException(SyncIssue.InvalidData, "nome");
        return ((DataSource)source, rest[(colon + 1)..]);
    }

    private static (DateOnly Day, CircumferenceSite Site)? ParseManualCircumference(SyncDocName name)
    {
        const string prefix = "day:";
        if (!name.Key.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var parts = name.Key[prefix.Length..].Split(':');
        if (parts.Length != 2 || !TryParseDay(parts[0], out var day) || !TryParseInt(parts[1], out var site))
            throw new SyncDataException(SyncIssue.InvalidData, "nome");
        return (day, (CircumferenceSite)site);
    }

    private static (DateOnly Day, DailyMetric Metric, DataSource Source)? ParseDailyValue(SyncDocName name)
    {
        var parts = name.Key.Split(':');
        if (parts.Length != 3 || !TryParseDay(parts[0], out var day) || !TryParseInt(parts[1], out var metric) || !TryParseInt(parts[2], out var source))
            return null;
        return (day, (DailyMetric)metric, (DataSource)source);
    }

    private static bool TryParseDay(string text, out DateOnly day) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day);

    private static bool TryParseInt(string text, out int value) =>
        int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value);

    /// <summary>
    /// Itens filhos (exercícios e séries, fases, itens): os que sumiram saem, os novos entram com o id do documento e os
    /// demais são atualizados no lugar. Inclusões explícitas: a chave já vem preenchida e o EF a trataria como existente.
    /// </summary>
    private static void SyncChildren<TEntity, TDoc>(GymTrackDbContext db, List<TEntity> current, IReadOnlyList<TDoc> wanted,
        Func<TDoc, Guid> idOf, Func<TDoc, TEntity> create, Action<TEntity, TDoc> apply) where TEntity : Entity
    {
        var wantedIds = wanted.Select(idOf).ToHashSet();
        foreach (var gone in current.Where(e => !wantedIds.Contains(e.Id)).ToList()) db.Remove(gone);
        var existing = current.ToDictionary(e => e.Id);
        foreach (var item in wanted)
        {
            if (!existing.TryGetValue(idOf(item), out var entity))
            {
                entity = create(item);
                db.Add(entity);
            }
            apply(entity, item);
        }
    }

    /// <summary>Verificações dos dados recebidos (as mesmas faixas do banco e dos serviços).</summary>
    private static class Check
    {
        public static void That(bool condition, string what)
        {
            if (!condition) throw new SyncDataException(SyncIssue.InvalidData, what);
        }

        public static void Text(string? text, int max, string what) => That(!string.IsNullOrWhiteSpace(text) && text.Length <= max, what);

        public static void Length(string? text, int max, string what) => That(text is null || text.Length <= max, what);

        public static void Range(int? value, int min, int max, string what) => That(value is null || (value >= min && value <= max), what);

        public static void Range(decimal? value, decimal min, decimal max, string what) => That(value is null || (value >= min && value <= max), what);

        /// <summary>Maior que zero e até o limite.</summary>
        public static void Positive(decimal? value, decimal max, string what) => That(value is null || (value > 0 && value <= max), what);

        /// <summary>Valor que este app não conhece: documento de uma versão mais nova.</summary>
        public static void Defined<T>(T value, string what) where T : struct, Enum
        {
            if (!Enum.IsDefined(value)) throw new SyncDataException(SyncIssue.UnsupportedDocument, what);
        }

        public static void MuscleGroup(int id)
        {
            if (Domain.Entities.MuscleGroup.Defaults.All(g => g.Id != id))
                throw new SyncDataException(SyncIssue.UnsupportedDocument, "grupo muscular");
        }

        /// <summary>
        /// Grupos já normalizados na ordem da lista (invariante 11), como o app sempre grava: normalizar aqui faria o
        /// documento deste aparelho diferir do recebido.
        /// </summary>
        public static void Groups(IEnumerable<(int SortOrder, Guid Id, int? GroupNumber)> items)
        {
            var groups = items.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).Select(x => x.GroupNumber).ToList();
            That(ExerciseGrouping.Normalize(groups).SequenceEqual(groups), "grupos");
        }

        public static void DistinctIds(IEnumerable<Guid> ids)
        {
            var list = ids.ToList();
            That(list.All(id => id != Guid.Empty) && list.Distinct().Count() == list.Count, "ids");
        }

        /// <summary>Caminho relativo da imagem do snapshot (pode não existir aqui: a tela usa a imagem provisória).</summary>
        public static void MediaPath(string? path) =>
            That(path is null || (path.Length is > 0 and <= 400 && !Path.IsPathRooted(path) && !path.Contains("..", StringComparison.Ordinal)
                                  && !path.Contains('\\')), "imagem");
    }

    /// <summary>Estado de uma aplicação: contexto, referências da biblioteca e o que mudou (só o aceito conta).</summary>
    private sealed class ApplyRun(GymTrackDbContext db, Guid profileId, DateTime now, HashSet<SyncDocName> deletions)
    {
        private Dictionary<string, Guid>? _libraryExercises;
        private Dictionary<string, Guid>? _libraryFoods;
        private readonly HashSet<Guid> _affected = [];
        private readonly HashSet<Guid> _pendingAffected = [];
        private bool _pendingProfile, _pendingSettings;

        public GymTrackDbContext Db { get; } = db;
        public UnitOfWork Uow { get; } = new(db);
        public Guid ProfileId { get; } = profileId;
        public DateTime Now { get; } = now;
        public IReadOnlyCollection<Guid> AffectedExercises => _affected;
        public bool ProfileChanged { get; private set; }
        public bool SettingsChanged { get; private set; }

        /// <summary>O lote também exclui este documento (a exclusão do programa leva fichas e versões).</summary>
        public bool Deletes(SyncDocKind kind, Guid id) => deletions.Contains(SyncDocName.Of(kind, id));

        public void Affect(IEnumerable<Guid> exerciseIds) => _pendingAffected.UnionWith(exerciseIds);
        public void ProfileTouched() => _pendingProfile = true;
        public void SettingsTouched() => _pendingSettings = true;

        public void Accept()
        {
            _affected.UnionWith(_pendingAffected);
            ProfileChanged |= _pendingProfile;
            SettingsChanged |= _pendingSettings;
            Discard();
        }

        public void Discard()
        {
            _pendingAffected.Clear();
            _pendingProfile = _pendingSettings = false;
        }

        public async Task RequireAsync<T>(DbSet<T> set, Guid id, CancellationToken ct) where T : Entity
        {
            if (!await set.AnyAsync(e => e.Id == id, ct))
                throw new SyncDataException(SyncIssue.MissingReference, $"{typeof(T).Name} {id}");
        }

        public async Task<Guid> ExerciseAsync(string itemRef, CancellationToken ct) =>
            await TryResolveAsync(itemRef, isExercise: true, ct) ?? throw Unresolved(itemRef);

        public async Task<Guid> FoodAsync(string itemRef, CancellationToken ct) =>
            await TryResolveAsync(itemRef, isExercise: false, ct) ?? throw Unresolved(itemRef);

        public Task<Guid?> TryExerciseAsync(string itemRef, CancellationToken ct) => TryResolveAsync(itemRef, isExercise: true, ct);

        public Task<Guid?> TryFoodAsync(string itemRef, CancellationToken ct) => TryResolveAsync(itemRef, isExercise: false, ct);

        private static SyncDataException Unresolved(string itemRef) =>
            SyncItemRef.IsLibrary(itemRef, out _)
                ? new SyncDataException(SyncIssue.UnknownLibraryItem, itemRef)
                : new SyncDataException(SyncIssue.MissingReference, itemRef);

        private async Task<Guid?> TryResolveAsync(string itemRef, bool isExercise, CancellationToken ct)
        {
            if (SyncItemRef.IsLibrary(itemRef, out var seedKey))
            {
                var library = isExercise
                    ? _libraryExercises ??= await Db.Exercises.AsNoTracking().IgnoreAutoIncludes()
                        .Where(e => e.OwnerProfileId == null && e.SeedKey != null)
                        .ToDictionaryAsync(e => e.SeedKey!, e => e.Id, StringComparer.Ordinal, ct)
                    : _libraryFoods ??= await Db.Foods.AsNoTracking().IgnoreAutoIncludes()
                        .Where(f => f.OwnerProfileId == null && f.SeedKey != null)
                        .ToDictionaryAsync(f => f.SeedKey!, f => f.Id, StringComparer.Ordinal, ct);
                return library.TryGetValue(seedKey, out var libraryId) ? libraryId : null;
            }
            if (!SyncItemRef.IsOwn(itemRef, out var own)) throw new SyncDataException(SyncIssue.InvalidData, "referência");
            var exists = isExercise
                ? await Db.Exercises.IgnoreAutoIncludes().AnyAsync(e => e.Id == own && e.OwnerProfileId == ProfileId, ct)
                : await Db.Foods.IgnoreAutoIncludes().AnyAsync(f => f.Id == own && f.OwnerProfileId == ProfileId, ct);
            return exists ? own : null;
        }
    }
}
