using System.Text;
using GymTrack.Application.Common;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Sync;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Domain.Sync;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.IntegrationTests;

/// <summary>
/// Sincronização, etapa S1 (docs/sincronizacao.md): dois TestApps fazem o papel de dois aparelhos da mesma conta.
/// Cada um lê os seus documentos e o outro os aplica, como a etapa S3 fará pela rede (aqui, o documento recebido
/// sempre vence; na S3 quem decide é o carimbo). Depois de uma troca completa, os dois aparelhos têm de gerar
/// exatamente os mesmos documentos (mesmos nomes e mesmos hashes).
/// </summary>
public class SyncDocumentTests
{
    // ---- Apoio ----

    private static async Task<List<SyncDocument>> ExportAsync(TestApp app)
    {
        var docs = new List<SyncDocument>();
        await foreach (var doc in app.Get<ISyncDocumentStore>().ExportAsync(app.ProfileId)) docs.Add(doc);
        return docs;
    }

    private static Task<SyncApplyReport> ApplyAsync(TestApp app, IEnumerable<SyncDocument> docs) =>
        app.Get<ISyncDocumentStore>().ApplyAsync(app.ProfileId, docs.Select(d => new SyncIncoming(d.Name.ToString(), d.Data)).ToList());

    private static Task<SyncApplyReport> ApplyAsync(TestApp app, params SyncIncoming[] docs) =>
        app.Get<ISyncDocumentStore>().ApplyAsync(app.ProfileId, docs);

    /// <summary>Envia tudo de <paramref name="from"/>; com <paramref name="before"/>, também as exclusões (o que existia e sumiu).</summary>
    private static async Task<SyncApplyReport> TransferAsync(TestApp from, TestApp to, IReadOnlyCollection<SyncDocument>? before = null)
    {
        var docs = await ExportAsync(from);
        var incoming = docs.Select(d => new SyncIncoming(d.Name.ToString(), d.Data)).ToList();
        if (before is not null)
            incoming.AddRange(before.Select(d => d.Name.ToString()).Except(docs.Select(d => d.Name.ToString()))
                .Select(name => new SyncIncoming(name, null)));
        return await to.Get<ISyncDocumentStore>().ApplyAsync(to.ProfileId, incoming);
    }

    private static Dictionary<string, string> Hashes(IEnumerable<SyncDocument> docs) =>
        docs.ToDictionary(d => d.Name.ToString(), d => d.Hash);

    private static void AssertClean(SyncApplyReport report)
    {
        Assert.Empty(report.Deferred);
        Assert.Empty(report.Rejected);
    }

    private static string Text(SyncDocument doc) => Encoding.UTF8.GetString(doc.Data);

    private static SyncIncoming Incoming(string name, string json) => new(name, Encoding.UTF8.GetBytes(json));

    /// <summary>Alimento da biblioteca (como o seeder grava: sem perfil, com chave), com id diferente em cada instalação.</summary>
    private static async Task AddLibraryFoodAsync(TestApp app, string seedKey, string name)
    {
        await using var db = app.CreateDb();
        db.Foods.Add(new Food
        {
            Name = name, SeedKey = seedKey, Category = FoodCategory.Fruits, Unit = FoodUnit.Gram, ReferenceAmount = 100, EnergyKcal = 98,
            ProteinG = 1.3m, CarbsG = 26m, FatG = 0.1m, FiberG = 2m, CreatedAt = app.Clock.UtcNow, UpdatedAt = app.Clock.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private static async Task AddImportedWeightAsync(TestApp app, string externalId, decimal kg)
    {
        await using var db = app.CreateProfileDb();
        db.BodyMeasurements.Add(new BodyMeasurement
        {
            MeasuredAt = app.Clock.UtcNow.AddHours(-8), MeasuredOn = app.Clock.Today, WeightKg = kg, Source = DataSource.FileImport,
            ExternalId = externalId, Origin = "balanca.csv", CreatedAt = app.Clock.UtcNow, UpdatedAt = app.Clock.UtcNow
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Um pouco de cada coisa que sincroniza.</summary>
    private static async Task<(Guid Custom, Guid TemplateId, Guid FoodId)> FillAsync(TestApp app)
    {
        var today = app.Clock.Today;
        await app.Get<ProfileService>().UpdateAsync(app.ProfileId,
            new ProfileInput("Ana", new DateOnly(1994, 3, 12), BiologicalSex.Female, 168, BodyGoal.GainMuscle, ExperienceLevel.Intermediate));
        await app.Get<SettingsService>().UpdateAsync(s =>
        {
            s.ShowRpe = true;
            s.DefaultRestSeconds = 120;
            s.DailyWaterGoalMl = 2500;
            s.DailyProteinGoalG = 140;
            s.Theme = ThemePreference.Light; // do aparelho: não sobe
            s.SoundEnabled = false;          // idem
        });

        var exercises = app.Get<ExerciseService>();
        var custom = await exercises.CreateCustomAsync(new ExerciseInput("Supino articulado", null, MuscleGroupIds.Chest, [MuscleGroupIds.Triceps],
            EquipmentType.Machine, ExerciseType.WeightReps, false, "Pegada neutra", null, "Banco no 3", 120));
        await exercises.ToggleFavoriteAsync(await app.ExerciseIdAsync("agachamento-livre"));

        var programId = await app.Get<ProgramService>().CreateAsync(
            new ProgramInput("Hipertrofia", "Fase 1", TrainingGoal.Hypertrophy, today, null, null), activate: true);
        var templates = app.Get<TemplateService>();
        var templateId = await templates.CreateAsync(programId, new TemplateInput("Treino A", "Peito e tríceps", WeekDays.Monday | WeekDays.Thursday));
        await templates.SaveExercisesAsync(templateId,
        [
            new PlannedExerciseSpec(await app.ExerciseIdAsync("supino-reto-barra"), 3, 1, 8, 12, null, 60, 120, "Pausa no peito", 1),
            new PlannedExerciseSpec(custom, 3, 0, 10, 12, null, 40.5m, 90, null, 1),
            new PlannedExerciseSpec(await app.ExerciseIdAsync("triceps-pulley"), 3, 0, 12, 15, null, 25, 60, null)
        ]);
        await app.RunSessionAsync(templateId, 60);
        await app.RunSessionAsync(templateId, 62.5m);
        await app.Get<CycleService>().CreateAsync(new CycleInput("Bloco de inverno", app.Clock.Today, null,
        [
            new CyclePhaseInput(CyclePhaseKind.Hypertrophy, 4, programId, null),
            new CyclePhaseInput(CyclePhaseKind.Deload, 1, null, "Semana leve")
        ]));

        today = app.Clock.Today;
        var foods = app.Get<FoodService>();
        var foodId = await foods.CreateAsync(new FoodInput("Iogurte natural", FoodCategory.Dairy, null, FoodUnit.Gram, 100, 61, 3.5m, 4.7m, 3.3m, null));
        await foods.ToggleFavoriteAsync(foodId);
        var nutrition = app.Get<NutritionService>();
        await nutrition.AddEntryAsync(new FoodEntryInput(today, MealType.Breakfast, foodId, 170));
        await AddLibraryFoodAsync(app, "banana-prata", "Banana prata");
        await using (var db = app.CreateDb())
        {
            var bananaId = await db.Foods.Where(f => f.SeedKey == "banana-prata").Select(f => f.Id).SingleAsync();
            await nutrition.AddEntryAsync(new FoodEntryInput(today, MealType.Breakfast, bananaId, 86));
        }
        await nutrition.SaveFavoriteMealAsync(today, MealType.Breakfast, "Café da manhã");
        await app.Get<HydrationService>().AddAsync(today, 500, new TimeOnly(9, 30));

        await app.Get<BodyMeasurementService>().SaveEntryAsync(null, new BodyEntryInput(today, new TimeOnly(7, 0), 82.4m, 18.5m));
        await app.Get<BodyCircumferenceService>().SaveDayAsync(today,
            [new CircumferenceInput(CircumferenceSite.Waist, 84.5m), new CircumferenceInput(CircumferenceSite.Chest, 101m)]);
        await AddImportedWeightAsync(app, "balanca:2026-12-01T07:00", 82.9m);
        var activity = app.Get<ActivityService>();
        await activity.SaveDayAsync(new ActivityDayInput(today, 8500, 6.2m, null, null, null));
        await activity.SaveSessionAsync(null, new ActivitySessionInput(ActivityKind.Running, today, new TimeOnly(6, 30), 30, "Corrida leve", 5m, 320, null, 150, null));
        return (custom, templateId, foodId);
    }

    // ---- Ida e volta ----

    [Fact]
    public async Task Other_device_ends_with_exactly_the_same_documents()
    {
        await using var a = await TestApp.CreateAsync();
        await using var b = await TestApp.CreateAsync(clock: new FakeClock { UtcNow = new FakeClock().UtcNow.AddHours(1) });
        var (custom, _, _) = await FillAsync(a);
        await AddLibraryFoodAsync(b, "banana-prata", "Banana prata");
        var docsA = await ExportAsync(a);
        foreach (var kind in Enum.GetValues<SyncDocKind>())
            Assert.Contains(docsA, d => d.Name.Kind == kind); // o preenchimento cobre todos os tipos

        var report = await ApplyAsync(b, docsA);
        AssertClean(report);
        Assert.Equal(docsA.Count, report.Applied.Count);
        Assert.True(report.ProfileChanged);
        Assert.True(report.SettingsChanged);
        Assert.Equal(Hashes(docsA), Hashes(await ExportAsync(b)));

        // De novo, os mesmos documentos: nada muda.
        report = await ApplyAsync(b, docsA);
        AssertClean(report);
        Assert.False(report.ProfileChanged);
        Assert.False(report.SettingsChanged);
        Assert.Equal(Hashes(docsA), Hashes(await ExportAsync(b)));

        // A biblioteca tem ids diferentes em cada instalação: os treinos usam os ids deste aparelho.
        var benchA = await a.ExerciseIdAsync("supino-reto-barra");
        var benchB = await b.ExerciseIdAsync("supino-reto-barra");
        Assert.NotEqual(benchA, benchB);
        await using (var db = b.CreateProfileDb())
        {
            Assert.Equal(4, await db.SessionExercises.CountAsync(e => e.ExerciseId == benchB) + await db.SessionExercises.CountAsync(e => e.ExerciseId == custom));
            Assert.False(await db.SessionExercises.AnyAsync(e => e.ExerciseId == benchA));

            // O exercício personalizado chega com a imagem provisória do grupo, como na criação pelo app.
            var media = await db.ExerciseMedia.SingleAsync(m => m.ExerciseId == custom);
            Assert.Equal(MediaSource.Placeholder, media.Source);
            Assert.Equal(MediaPaths.PlaceholderFor(MuscleGroupIds.Chest), media.Path);

            // Preferências do aparelho ficam como estavam; as do perfil chegam.
            var settings = await db.ProfileSettings.SingleAsync();
            Assert.Equal(ThemePreference.Dark, settings.Theme);
            Assert.True(settings.SoundEnabled);
            Assert.True(settings.ShowRpe);
            Assert.Equal(2500, settings.DailyWaterGoalMl);
            Assert.Equal("Ana", (await db.Profiles.SingleAsync(p => p.Id == b.ProfileId)).Name);
        }

        // Recordes são derivados: recalculados aqui com os treinos recebidos.
        Assert.Equal(await RecordsAsync(a), await RecordsAsync(b));
        Assert.NotEmpty(await RecordsAsync(b));
    }

    [Fact]
    public async Task Documents_have_the_same_text_whatever_the_phone_language()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("pt-BR");
        try
        {
            await using var a = await TestApp.CreateAsync();
            await a.Get<BodyMeasurementService>().SaveEntryAsync(null, new BodyEntryInput(a.Clock.Today, new TimeOnly(7, 0), 82.50m, 18.40m));
            var doc = (await ExportAsync(a)).Single(d => d.Name.Kind == SyncDocKind.BodyMeasurement);
            var json = Text(doc);
            Assert.Matches("\"weightKg\":82\\.5[,}]", json);          // ponto decimal, sem zeros à direita
            Assert.Matches("\"bodyFatPercent\":18\\.4[,}]", json);
            Assert.Matches("\"measuredAt\":\"2026-12-05T10:00:00\\.0000000Z\"", json); // 7h em Brasília, gravado em UTC
            Assert.Matches("\"measuredOn\":\"2026-12-05\"", json);
            Assert.DoesNotContain("null", json);                           // campo vazio não é escrito
            Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(doc.Data)), doc.Hash);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    private static async Task<List<string>> RecordsAsync(TestApp app)
    {
        await using var db = app.CreateProfileDb();
        var names = await db.Exercises.IgnoreAutoIncludes().ToDictionaryAsync(e => e.Id, e => e.SeedKey ?? e.Name);
        return (await db.PersonalRecords.ToListAsync())
            .Select(r => $"{names[r.ExerciseId]}|{r.RecordType}|{r.Value:0.###}|{r.SessionId}").Order(StringComparer.Ordinal).ToList();
    }

    [Fact]
    public async Task Pin_photo_device_preferences_and_local_ids_never_leave_the_device()
    {
        await using var a = await TestApp.CreateAsync();
        Assert.NotEmpty((await a.Get<ProfileService>().SetPinAsync(a.ProfileId, "2468")).RecoveryCode);
        await a.Get<ProfileService>().SetPhotoAsync(a.ProfileId, new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]), ".jpg");
        await using (var db = a.CreateProfileDb())
        {
            var stored = await db.Profiles.SingleAsync(p => p.Id == a.ProfileId);
            Assert.NotNull(stored.PinHash);
            Assert.NotNull(stored.PhotoPath);
        }
        await a.Get<SettingsService>().UpdateAsync(s =>
        {
            s.Theme = ThemePreference.Light;
            s.SoundEnabled = false;
            s.KeepScreenOn = false;
        });
        var docs = await ExportAsync(a);
        var profile = Text(docs.Single(d => d.Name.Kind == SyncDocKind.Profile));
        var settings = Text(docs.Single(d => d.Name.Kind == SyncDocKind.Settings));
        foreach (var word in new[] { "pin", "photo", "recovery", "isSample", "lastUsed", "updatedAt", "profileId" })
            Assert.DoesNotContain(word, profile, StringComparison.OrdinalIgnoreCase);
        foreach (var word in new[] { "theme", "sound", "vibration", "notification", "haptic", "keepScreenOn", "profileId", "updatedAt" })
            Assert.DoesNotContain(word, settings, StringComparison.OrdinalIgnoreCase);
        Assert.All(docs, d => Assert.DoesNotContain(a.ProfileId.ToString(), Text(d)));
    }

    [Fact]
    public async Task Unfinished_workouts_samples_and_health_platform_records_stay_on_the_device()
    {
        await using var a = await TestApp.CreateAsync();
        var (_, templateId) = await a.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        await a.Get<SessionService>().StartFromTemplateAsync(templateId);
        var now = a.Clock.UtcNow;
        await using (var db = a.CreateProfileDb())
        {
            db.BodyMeasurements.Add(new BodyMeasurement
            {
                MeasuredAt = now, MeasuredOn = a.Clock.Today, WeightKg = 81, Source = DataSource.HealthConnect, ExternalId = "hc-1",
                CreatedAt = now, UpdatedAt = now
            });
            db.DailyHealthValues.Add(new DailyHealthValue
            {
                Date = a.Clock.Today, Metric = DailyMetric.Steps, Source = DataSource.HealthConnect, Value = 12000, CreatedAt = now, UpdatedAt = now
            });
            db.WaterEntries.Add(new WaterEntry { Date = a.Clock.Today, LoggedAt = now, AmountMl = 300, IsSample = true, CreatedAt = now, UpdatedAt = now });
            db.Programs.Add(new TrainingProgram { Name = "Exemplo", IsSample = true, CreatedAt = now, UpdatedAt = now });
            await db.SaveChangesAsync();
        }

        var docs = await ExportAsync(a);
        Assert.DoesNotContain(docs, d => d.Name.Kind is SyncDocKind.Session or SyncDocKind.BodyMeasurement or SyncDocKind.DailyValue or SyncDocKind.Water);
        Assert.Single(docs, d => d.Name.Kind == SyncDocKind.Program);

        // Recebido, um registro da plataforma de saúde é recusado.
        var report = await ApplyAsync(a, Incoming("body-measurement:ext:3:hc-9",
            "{\"measuredAt\":\"2026-12-05T10:00:00.0000000Z\",\"measuredOn\":\"2026-12-05\",\"weightKg\":80,\"source\":3,\"externalId\":\"hc-9\"," +
            "\"createdAt\":\"2026-12-05T10:00:00.0000000Z\",\"updatedAt\":\"2026-12-05T10:00:00.0000000Z\"}"));
        Assert.Equal(SyncIssue.InvalidData, Assert.Single(report.Rejected).Issue);

        // O perfil de exemplo não sincroniza.
        var sampleId = await a.Get<SampleDataService>().LoadAsync();
        var store = a.Get<ISyncDocumentStore>();
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var _ in store.ExportAsync(sampleId)) { }
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ApplyAsync(sampleId, []));
    }

    // ---- Exclusões ----

    [Fact]
    public async Task Deleting_on_one_device_archives_what_the_other_device_still_uses()
    {
        await using var a = await TestApp.CreateAsync();
        await using var b = await TestApp.CreateAsync();
        var custom = await a.Get<ExerciseService>().CreateCustomAsync(new ExerciseInput("Crucifixo no cabo baixo", null, MuscleGroupIds.Chest, [],
            EquipmentType.Cable, ExerciseType.WeightReps, false, null, null, null, null));
        var programId = await a.Get<ProgramService>().CreateAsync(new ProgramInput("P", null, TrainingGoal.Hypertrophy, a.Clock.Today, null, null), true);
        var templateId = await a.Get<TemplateService>().CreateAsync(programId, new TemplateInput("Treino A", null, WeekDays.None));
        await a.Get<TemplateService>().SaveExercisesAsync(templateId, [new PlannedExerciseSpec(custom, 3, 0, 10, 12, null, 20, 60, null)]);
        var before = await ExportAsync(a);
        var versionName = before.Single(d => d.Name.Kind == SyncDocKind.TemplateVersion).Name.ToString();
        AssertClean(await ApplyAsync(b, before));

        // B treina com a ficha (o treino ainda não subiu); A, onde ela nunca foi usada, exclui a ficha e o exercício.
        await b.RunSessionAsync(templateId, 20);
        Assert.True(await a.Get<TemplateService>().DeleteOrArchiveAsync(templateId));
        Assert.True(await a.Get<ExerciseService>().DeleteOrArchiveAsync(custom));

        var report = await TransferAsync(a, b, before);
        AssertClean(report);
        Assert.Contains($"template:{templateId}", report.KeptInUse);
        Assert.Contains(versionName, report.KeptInUse);
        Assert.Contains($"exercise:{custom}", report.KeptInUse);
        await using (var db = b.CreateProfileDb())
        {
            Assert.True((await db.Templates.SingleAsync(t => t.Id == templateId)).IsArchived);
            Assert.True((await db.ProfileExerciseStates.SingleAsync(s => s.ExerciseId == custom)).IsArchived);
            Assert.Equal(1, await db.Sessions.CountAsync());
        }

        // O que B manteve sobe de novo e A recria, arquivado: os dois aparelhos ficam iguais.
        AssertClean(await TransferAsync(b, a));
        Assert.Equal(Hashes(await ExportAsync(b)), Hashes(await ExportAsync(a)));
    }

    [Fact]
    public async Task Deleting_a_program_removes_its_templates_and_keeps_every_workout()
    {
        await using var a = await TestApp.CreateAsync();
        await using var b = await TestApp.CreateAsync();
        var (programId, templateId) = await a.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        await a.RunSessionAsync(templateId, 60);
        var before = await ExportAsync(a);
        AssertClean(await ApplyAsync(b, before));
        await b.RunSessionAsync(templateId, 62.5m);

        await a.Get<ProgramService>().DeleteAsync(programId);
        var report = await TransferAsync(a, b, before);
        AssertClean(report);
        Assert.Empty(report.KeptInUse); // exclusão definitiva, como no app

        await using var db = b.CreateProfileDb();
        Assert.False(await db.Programs.AnyAsync());
        Assert.False(await db.Templates.AnyAsync());
        Assert.False(await db.TemplateVersions.AnyAsync());
        var sessions = await db.Sessions.Include(s => s.Exercises).ThenInclude(e => e.Sets).ToListAsync();
        Assert.Equal(2, sessions.Count);
        Assert.All(sessions, s =>
        {
            Assert.Null(s.ProgramId);
            Assert.Null(s.TemplateId);
            Assert.Null(s.TemplateVersionId);
            Assert.Equal("Treino A", s.Name);
            Assert.Equal("P", s.ProgramName);
            Assert.NotEmpty(s.Exercises.SelectMany(e => e.Sets));
        });
    }

    [Fact]
    public async Task Personal_records_follow_workouts_received_and_deleted_elsewhere()
    {
        await using var a = await TestApp.CreateAsync();
        await using var b = await TestApp.CreateAsync();
        var (_, templateId) = await a.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        await a.RunSessionAsync(templateId, 60);
        var best = await a.RunSessionAsync(templateId, 70);
        var before = await ExportAsync(a);
        AssertClean(await ApplyAsync(b, before));
        var bench = await b.ExerciseIdAsync("supino-reto-barra");
        Assert.Equal(70m, await MaxWeightAsync(b, bench));

        await a.Get<SessionService>().DeleteCompletedAsync(best.SessionId);
        AssertClean(await TransferAsync(a, b, before));
        Assert.Equal(60m, await MaxWeightAsync(b, bench));
        Assert.Equal(await RecordsAsync(a), await RecordsAsync(b));
    }

    private static async Task<decimal> MaxWeightAsync(TestApp app, Guid exerciseId)
    {
        await using var db = app.CreateProfileDb();
        return await db.PersonalRecords.Where(r => r.ExerciseId == exerciseId && r.RecordType == RecordType.MaxWeight).Select(r => r.Value).SingleAsync();
    }

    [Fact]
    public async Task Clearing_a_personal_layer_keeps_the_image_chosen_on_this_device()
    {
        await using var a = await TestApp.CreateAsync();
        await using var b = await TestApp.CreateAsync();
        var squatA = await a.ExerciseIdAsync("agachamento-livre");
        await a.Get<ExerciseService>().ToggleFavoriteAsync(squatA);
        var before = await ExportAsync(a);
        AssertClean(await ApplyAsync(b, before));

        var squatB = await b.ExerciseIdAsync("agachamento-livre");
        await b.Get<ExerciseService>().SetImageAsync(squatB, new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]), ".jpg");
        await a.Get<ExerciseService>().ToggleFavoriteAsync(squatA); // deixa de ser favorito: a camada some em A
        Assert.DoesNotContain(await ExportAsync(a), d => d.Name.Kind == SyncDocKind.ExerciseState); // vai como exclusão

        AssertClean(await TransferAsync(a, b, before));
        await using var db = b.CreateProfileDb();
        var state = await db.ProfileExerciseStates.SingleAsync(s => s.ExerciseId == squatB);
        Assert.False(state.IsFavorite);
        Assert.NotNull(state.PreferredMediaId);
    }

    // ---- Junções ----

    [Fact]
    public async Task Versions_created_offline_on_both_devices_get_distinct_numbers_on_both()
    {
        await using var a = await TestApp.CreateAsync();
        await using var b = await TestApp.CreateAsync();
        var (_, templateId) = await a.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        AssertClean(await ApplyAsync(b, await ExportAsync(a)));

        // Cada aparelho treina (a versão 1 fica usada) e muda a ficha: cada um cria a sua versão 2, B depois de A.
        await a.RunSessionAsync(templateId, 60);
        await a.Get<TemplateService>().SaveExercisesAsync(templateId,
            [new PlannedExerciseSpec(await a.ExerciseIdAsync("supino-reto-barra"), 4, 0, 6, 8, null, 70, 150, null)]);
        b.Clock.Advance(TimeSpan.FromHours(1));
        await b.RunSessionAsync(templateId, 60);
        await b.Get<TemplateService>().SaveExercisesAsync(templateId,
            [new PlannedExerciseSpec(await b.ExerciseIdAsync("supino-reto-barra"), 5, 1, 5, 5, null, 75, 180, null)]);

        AssertClean(await TransferAsync(a, b));
        AssertClean(await TransferAsync(b, a));
        Assert.Equal(Hashes(await ExportAsync(a)), Hashes(await ExportAsync(b)));

        foreach (var app in new[] { a, b })
        {
            await using var db = app.CreateProfileDb();
            var versions = await db.TemplateVersions.Include(v => v.Exercises).Where(v => v.TemplateId == templateId)
                .OrderBy(v => v.VersionNumber).ToListAsync();
            Assert.Equal([1, 2, 3], versions.Select(v => v.VersionNumber));
            Assert.Equal(4, versions[1].Exercises.Single().PlannedSets); // a de A, criada antes, fica com o 2
            Assert.Equal(5, versions[2].Exercises.Single().PlannedSets); // a de B vira a 3 (a atual)
            Assert.Equal(2, await db.Sessions.CountAsync());
        }
    }

    [Fact]
    public async Task Programs_activated_offline_on_both_devices_end_with_one_active_program()
    {
        await using var a = await TestApp.CreateAsync();
        await using var b = await TestApp.CreateAsync();
        await a.CreateProgramAsync("Base", true, "Treino A", "supino-reto-barra");
        AssertClean(await ApplyAsync(b, await ExportAsync(a)));

        a.Clock.Advance(TimeSpan.FromHours(1));
        await a.CreateProgramAsync("Força", true, "Treino F", "agachamento-livre");
        b.Clock.Advance(TimeSpan.FromHours(2));
        var (latest, _) = await b.CreateProgramAsync("Volume", true, "Treino V", "agachamento-livre");

        AssertClean(await TransferAsync(a, b));
        AssertClean(await TransferAsync(b, a));
        Assert.Equal(Hashes(await ExportAsync(a)), Hashes(await ExportAsync(b)));
        foreach (var app in new[] { a, b })
        {
            await using var db = app.CreateProfileDb();
            Assert.Equal(latest, (await db.Programs.SingleAsync(p => p.Status == ProgramStatus.Active)).Id);
            Assert.Equal(3, await db.Programs.CountAsync());
        }
    }

    [Fact]
    public async Task Records_with_the_same_natural_key_on_both_devices_become_one()
    {
        await using var a = await TestApp.CreateAsync();
        await using var b = await TestApp.CreateAsync();
        var day = a.Clock.Today;
        await a.Get<BodyCircumferenceService>().SaveDayAsync(day, [new CircumferenceInput(CircumferenceSite.Waist, 84m)]);
        await b.Get<BodyCircumferenceService>().SaveDayAsync(day, [new CircumferenceInput(CircumferenceSite.Waist, 86m)]);
        await a.Get<ActivityService>().SaveDayAsync(new ActivityDayInput(day, 9000, null, null, null, null));
        await b.Get<ActivityService>().SaveDayAsync(new ActivityDayInput(day, 7000, null, null, null, null));
        await AddImportedWeightAsync(a, "balanca:2026-12-05T07:00", 82.4m);
        await AddImportedWeightAsync(b, "balanca:2026-12-05T07:00", 82.6m);

        AssertClean(await TransferAsync(a, b));
        await using (var db = b.CreateProfileDb())
        {
            Assert.Equal(84m, (await db.BodyCircumferences.SingleAsync()).ValueCm);
            Assert.Equal(9000m, (await db.DailyHealthValues.SingleAsync(v => v.Metric == DailyMetric.Steps)).Value);
            Assert.Equal(82.4m, (await db.BodyMeasurements.SingleAsync()).WeightKg);
        }
        Assert.Equal(Hashes(await ExportAsync(a)), Hashes(await ExportAsync(b)));
    }

    // ---- O que não pode ser aplicado ----

    [Fact]
    public async Task Document_whose_reference_has_not_arrived_waits_instead_of_losing_the_link()
    {
        await using var a = await TestApp.CreateAsync();
        await using var b = await TestApp.CreateAsync();
        var (_, templateId) = await a.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        await a.RunSessionAsync(templateId, 60);
        var docs = await ExportAsync(a);

        var report = await ApplyAsync(b, docs.Where(d => d.Name.Kind == SyncDocKind.Session));
        Assert.Equal(SyncIssue.MissingReference, Assert.Single(report.Deferred).Issue);
        await using (var db = b.CreateProfileDb()) Assert.False(await db.Sessions.AnyAsync());

        AssertClean(await ApplyAsync(b, docs));
        await using (var db = b.CreateProfileDb()) Assert.Equal(templateId, (await db.Sessions.SingleAsync()).TemplateId);
    }

    [Fact]
    public async Task Library_item_this_device_lacks_waits_for_an_app_update()
    {
        await using var a = await TestApp.CreateAsync();
        await using var b = await TestApp.CreateAsync();
        var (_, templateId) = await a.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        await a.RunSessionAsync(templateId, 60);
        await AddLibraryFoodAsync(a, "banana-prata", "Banana prata");
        await using (var db = a.CreateDb())
        {
            var banana = await db.Foods.Where(f => f.SeedKey == "banana-prata").Select(f => f.Id).SingleAsync();
            await a.Get<NutritionService>().AddEntryAsync(new FoodEntryInput(a.Clock.Today, MealType.Lunch, banana, 120));
        }
        var docs = (await ExportAsync(a)).Select(d => new SyncIncoming(d.Name.ToString(),
            d.Name.Kind == SyncDocKind.TemplateVersion ? Encoding.UTF8.GetBytes(Text(d).Replace("lib:supino-reto-barra", "lib:exercicio-novo")) : d.Data)).ToArray();

        var report = await ApplyAsync(b, docs);
        Assert.Empty(report.Rejected);
        Assert.Equal(
            new[] { (SyncDocKind.TemplateVersion, SyncIssue.UnknownLibraryItem), (SyncDocKind.Session, SyncIssue.MissingReference),
                    (SyncDocKind.FoodEntry, SyncIssue.UnknownLibraryItem) }.Order(),
            report.Deferred.Select(p => (Kind(p.Name), p.Issue)).Order());
        Assert.All(report.Deferred, p => Assert.NotEmpty(Application.Text.SyncText.Issue(p.Issue)));
    }

    private static SyncDocKind Kind(string name) => SyncDocName.TryParse(name, out var parsed) ? parsed.Kind : 0;

    [Fact]
    public async Task Invalid_documents_are_refused_one_by_one_without_blocking_the_rest()
    {
        await using var a = await TestApp.CreateAsync();
        await using var b = await TestApp.CreateAsync();
        await a.Get<HydrationService>().AddAsync(a.Clock.Today, 300, new TimeOnly(10, 0));
        var water = (await ExportAsync(a)).Single(d => d.Name.Kind == SyncDocKind.Water);
        var json = Text(water);
        string NewName() => SyncDocName.Of(SyncDocKind.Water, Guid.CreateVersion7()).ToString();
        var repeated = NewName();

        var report = await ApplyAsync(b,
            new SyncIncoming(water.Name.ToString(), water.Data),
            Incoming(NewName(), json.Replace("\"amountMl\":300", "\"amountMl\":5")), // fora da faixa
            Incoming(NewName(), "{ não é json"),
            Incoming(NewName(), json.Replace("{", "{\"campoNovo\":1,")),         // de uma versão mais nova
            Incoming("photo:" + Guid.CreateVersion7(), "{}"),                     // tipo que não sincroniza
            Incoming(repeated, json), Incoming(repeated, json));

        Assert.Equal([water.Name.ToString()], report.Applied);
        Assert.Equal(3, report.Rejected.Count);
        Assert.All(report.Rejected, p => Assert.Equal(SyncIssue.InvalidData, p.Issue));
        Assert.Equal(2, report.Deferred.Count);
        Assert.All(report.Deferred, p => Assert.Equal(SyncIssue.UnsupportedDocument, p.Issue));
        await using var db = b.CreateProfileDb();
        Assert.Equal(300, (await db.WaterEntries.SingleAsync()).AmountMl);
    }

    [Fact]
    public async Task Groups_arrive_already_normalized_or_are_refused()
    {
        await using var a = await TestApp.CreateAsync();
        await using var b = await TestApp.CreateAsync();
        var (_, templateId) = await a.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        await a.Get<TemplateService>().SaveExercisesAsync(templateId,
        [
            new PlannedExerciseSpec(await a.ExerciseIdAsync("supino-reto-barra"), 3, 0, 8, 12, null, 60, 90, null, 1),
            new PlannedExerciseSpec(await a.ExerciseIdAsync("triceps-pulley"), 3, 0, 12, 15, null, 25, 90, null, 1)
        ]);
        var docs = await ExportAsync(a);
        var version = docs.Single(d => d.Name.Kind == SyncDocKind.TemplateVersion);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(Text(version), "\"groupNumber\":1[,}]"));

        // O mesmo bi-set com o número 2 (o app grava 1): recusado, sem renumerar por conta própria.
        var incoming = docs.Select(d => d == version
            ? Incoming(d.Name.ToString(), Text(d).Replace("\"groupNumber\":1", "\"groupNumber\":2"))
            : new SyncIncoming(d.Name.ToString(), d.Data)).ToArray();
        var report = await ApplyAsync(b, incoming);
        var problem = Assert.Single(report.Rejected);
        Assert.Equal((version.Name.ToString(), SyncIssue.InvalidData), (problem.Name, problem.Issue));
        Assert.Empty(report.Deferred);

        AssertClean(await ApplyAsync(b, docs));
        Assert.Equal(Hashes(docs), Hashes(await ExportAsync(b)));
    }

    [Fact]
    public async Task Same_account_documents_on_a_second_profile_of_the_device_conflict_safely()
    {
        await using var a = await TestApp.CreateAsync();
        await using var b = await TestApp.CreateAsync();
        var (_, templateId) = await a.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        await a.RunSessionAsync(templateId, 60);
        var docs = await ExportAsync(a);
        AssertClean(await ApplyAsync(b, docs));
        var first = b.ProfileId;

        await b.SwitchToAsync(await b.CreateProfileAsync("Outro"));
        var report = await ApplyAsync(b, docs);
        Assert.Contains(report.Rejected, p => p.Issue == SyncIssue.IdConflict && Kind(p.Name) == SyncDocKind.Program);
        await using (var db = b.CreateProfileDb())
        {
            Assert.False(await db.Programs.AnyAsync());
            Assert.False(await db.Sessions.AnyAsync());
        }

        // Nada do primeiro perfil mudou.
        await b.SwitchToAsync(first);
        Assert.Equal(Hashes(docs), Hashes(await ExportAsync(b)));
    }
}
