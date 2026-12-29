using System.Text;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Infrastructure.Backup;
using GymTrack.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GymTrack.IntegrationTests;

/// <summary>Cenário com dois perfis: A tem um pouco de tudo; o teste termina dentro do perfil B, vazio.</summary>
internal static class Profiles
{
    public const string NameB = "Perfil B";

    public sealed record TwoProfiles(Guid A, Guid B, Guid CustomA, Guid Bench, Guid TemplateA);

    public static ExerciseInput Custom(string name, int group = MuscleGroupIds.Chest) =>
        new(name, null, group, [MuscleGroupIds.Triceps], EquipmentType.Barbell, ExerciseType.WeightReps, false, null, null, null, null);

    public static async Task<TwoProfiles> CreateAsync(TestApp app)
    {
        var a = app.ProfileId;
        var (_, templateA) = await app.CreateProgramAsync("Programa A", true, "Treino A", "supino-reto-barra");
        await app.RunSessionAsync(templateA, 40);
        var exercises = app.Get<ExerciseService>();
        var bench = await app.ExerciseIdAsync("supino-reto-barra");
        await exercises.ToggleFavoriteAsync(bench);
        await exercises.UpdateAsync(bench, await PersonalInputAsync(app, bench, "Nota de A", 150));
        await exercises.SetImageAsync(bench, new MemoryStream("foto-de-a"u8.ToArray()), ".jpg");
        var custom = await exercises.CreateCustomAsync(Custom("Supino do A"));
        await app.Get<BodyMeasurementService>().SaveEntryAsync(null, new BodyEntryInput(app.Clock.Today, new TimeOnly(7, 30), 80.5m, 17.5m));
        await app.Get<SettingsService>().UpdateAsync(s => s.WeightUnit = WeightUnit.Lb);

        var b = await app.CreateProfileAsync(NameB);
        await app.SwitchToAsync(b);
        return new TwoProfiles(a, b, custom, bench, templateA);
    }

    /// <summary>Entrada de edição de um exercício da biblioteca: só anotações e descanso valem (camada pessoal).</summary>
    public static async Task<ExerciseInput> PersonalInputAsync(TestApp app, Guid exerciseId, string? notes, int? rest)
    {
        var e = (await app.Get<ExerciseService>().GetAsync(exerciseId))!;
        return new ExerciseInput(e.Name, e.NameEn, e.PrimaryMuscleGroupId, e.SecondaryMuscleGroupIds.ToList(), e.Equipment, e.Type,
            e.IsUnilateral, e.Description, e.Instructions, notes, rest);
    }

    /// <summary>Todas as colunas que apontam para Profiles no modelo (tabela, coluna).</summary>
    public static IReadOnlyList<(string Table, string Column)> ProfileColumns(IModel model) =>
        model.GetEntityTypes()
            .SelectMany(t => t.GetForeignKeys().Where(fk => fk.PrincipalEntityType.ClrType == typeof(Profile))
                .Select(fk => (t.GetTableName()!, fk.Properties.Single().GetColumnName())))
            .Distinct()
            .ToList();

    public static async Task<long> CountRowsAsync(GymTrackDbContext db, string table, string column, Guid profileId)
    {
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"{table}\" WHERE \"{column}\" = $id";
        command.Parameters.AddWithValue("$id", profileId);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}

public class ProfileIsolationTests
{
    [Fact]
    public async Task Profile_b_sees_none_of_profile_a_personal_data()
    {
        await using var app = await TestApp.CreateAsync();
        var p = await Profiles.CreateAsync(app);

        await using (var db = app.CreateProfileDb())
        {
            Assert.Empty(await db.Programs.ToListAsync());
            Assert.Empty(await db.Templates.ToListAsync());
            Assert.Empty(await db.TemplateVersions.ToListAsync());
            Assert.Empty(await db.TemplateExercises.ToListAsync());
            Assert.Empty(await db.Sessions.ToListAsync());
            Assert.Empty(await db.SessionExercises.ToListAsync());
            Assert.Empty(await db.SessionSets.ToListAsync());
            Assert.Empty(await db.PersonalRecords.ToListAsync());
            Assert.Empty(await db.ProfileExerciseStates.ToListAsync());
            Assert.Empty(await db.BodyMeasurements.ToListAsync());
            Assert.Equal(p.B, Assert.Single(await db.ProfileSettings.ToListAsync()).ProfileId);
            Assert.False(await db.Exercises.AnyAsync(e => e.Id == p.CustomA));
            Assert.False(await db.ExerciseMedia.AnyAsync(m => m.OwnerProfileId != null));
        }

        // Os dados existem (em A): o filtro é que os esconde.
        await using (var all = app.CreateAllProfilesDb())
        {
            Assert.True(await all.Sessions.IgnoreQueryFilters().AnyAsync(s => s.ProfileId == p.A));
            Assert.True(await all.PersonalRecords.IgnoreQueryFilters().AnyAsync(r => r.ProfileId == p.A));
            Assert.True(await all.ProfileExerciseStates.IgnoreQueryFilters().AnyAsync(s => s.ProfileId == p.A));
            Assert.True(await all.BodyMeasurements.IgnoreQueryFilters().AnyAsync(m => m.ProfileId == p.A));
            Assert.Equal(p.A, (await all.Exercises.IgnoreQueryFilters().SingleAsync(e => e.Id == p.CustomA)).OwnerProfileId);
        }

        Assert.Empty(await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter()));
        Assert.Null(await app.Get<SessionService>().GetActiveAsync());
        Assert.Null(await app.Get<ProgramService>().GetActiveAsync());
        Assert.Empty(await app.Get<ProgramService>().ListAsync(null));
        Assert.Null(await app.Get<TemplateService>().GetAsync(p.TemplateA));
        Assert.Empty(await app.Get<PersonalRecordService>().GetForExerciseAsync(p.Bench));
        Assert.Equal(0, (await app.Get<ProgressService>().GetOverviewAsync(ProgressRange.All)).TotalSessions);
        Assert.Single((await app.Get<CsvExportService>().BuildCsvAsync()).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Single((await app.Get<CsvExportService>().BuildWeightCsvAsync()).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        var body = app.Get<BodyMeasurementService>();
        Assert.Empty(await body.ListEntriesAsync());
        Assert.Null(await body.GetLatestWeightAsync());
        Assert.False((await body.GetProgressAsync(ProgressRange.All)).HasAny);

        var exercises = app.Get<ExerciseService>();
        Assert.Null(await exercises.GetAsync(p.CustomA));
        Assert.Empty(await exercises.SearchAsync(new ExerciseFilter(FavoritesOnly: true)));
        Assert.DoesNotContain(await exercises.SearchAsync(new ExerciseFilter(CustomOnly: true)), e => e.Id == p.CustomA);
        var bench = (await exercises.GetAsync(p.Bench))!;
        Assert.False(bench.IsFavorite);
        Assert.Null(bench.Notes);
        Assert.Null(bench.DefaultRestSeconds);
        Assert.NotEqual(MediaSource.UserImported, bench.PrimaryMedia!.Source); // B vê a imagem padrão
    }

    [Fact]
    public async Task Writes_to_another_profile_to_the_library_or_without_a_profile_are_refused()
    {
        await using var app = await TestApp.CreateAsync();
        var p = await Profiles.CreateAsync(app);

        await using (var db = app.CreateProfileDb())
        {
            var program = await db.Programs.IgnoreQueryFilters().FirstAsync(x => x.ProfileId == p.A);
            program.Name = "Alterado por B";
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Contains("outro perfil", ex.Message);
        }
        await using (var db = app.CreateProfileDb())
        {
            db.SessionSets.Remove(await db.SessionSets.IgnoreQueryFilters().FirstAsync(x => x.ProfileId == p.A));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
        await using (var db = app.CreateProfileDb())
        {
            db.Programs.Add(new TrainingProgram { Name = "Intruso", ProfileId = p.A });
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
        await using (var db = app.CreateProfileDb())
        {
            var mine = new TrainingProgram { Name = "Meu" };
            db.Programs.Add(mine);
            await db.SaveChangesAsync();
            Assert.Equal(p.B, mine.ProfileId); // carimbo na inclusão
            db.Entry(mine).Property(x => x.ProfileId).CurrentValue = p.A;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync()); // não muda de dono
        }
        await using (var db = app.CreateProfileDb())
        {
            (await db.Exercises.SingleAsync(e => e.Id == p.Bench)).Name = "Supino de B";
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync()); // biblioteca: só o seeder
        }
        await using (var db = app.CreateProfileDb())
        {
            (await db.Exercises.IgnoreQueryFilters().SingleAsync(e => e.Id == p.CustomA)).Name = "Renomeado por B";
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
        await using (var db = app.CreateDb())
        {
            Assert.Empty(await db.Programs.ToListAsync()); // sem perfil, as consultas voltam vazias
            db.Programs.Add(new TrainingProgram { Name = "Sem dono" });
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Contains("Nenhum perfil ativo", ex.Message);
        }

        await using var check = app.CreateAllProfilesDb();
        Assert.Equal("Programa A", (await check.Programs.IgnoreQueryFilters().SingleAsync(x => x.ProfileId == p.A)).Name);
        Assert.Equal("Supino reto com barra", (await check.Exercises.SingleAsync(e => e.Id == p.Bench)).Name);
    }

    [Fact]
    public async Task Every_personal_entity_is_owned_filtered_and_covered_by_backup_and_deletion()
    {
        await using var app = await TestApp.CreateAsync();
        await using var db = app.CreateDb();
        var personal = typeof(IProfileOwned).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IProfileOwned).IsAssignableFrom(t))
            .ToList();
        // 8 tabelas do treino + preferências + camada pessoal dos exercícios + peso + medidas + fotos de evolução
        // + atividade diária, atividades físicas, registro de importações e ligações com plataformas de saúde
        // + camada pessoal dos alimentos, diário alimentar, refeições favoritas (e itens) e hidratação
        // + ciclos de treinamento e as fases deles + lembretes
        // + estado da sincronização deste aparelho (vínculo, documentos e pendências)
        Assert.Equal(28, personal.Count);
        // Exceção documentada à invariante 7: o estado da sincronização é do aparelho e fica fora do backup
        // (restaurar desliga a sincronização; a exclusão do perfil apaga as três tabelas).
        Type[] deviceSyncState = [typeof(SyncLink), typeof(SyncDocState), typeof(SyncPendingDocument)];

        foreach (var type in personal)
        {
            var entity = db.Model.FindEntityType(type);
            Assert.True(entity is not null, $"{type.Name} não está no modelo.");
            var filters = entity.GetDeclaredQueryFilters();
            Assert.True(filters.Any(f => f.Expression!.ToString().Contains(nameof(IProfileOwned.ProfileId))),
                $"{type.Name} não tem filtro global por perfil.");
            Assert.Contains(entity.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(Profile));
            var inBackup = typeof(Infrastructure.Backup.BackupData).GetProperties()
                .Any(prop => prop.PropertyType == typeof(List<>).MakeGenericType(type));
            if (deviceSyncState.Contains(type))
                Assert.False(inBackup, $"{type.Name} é estado do aparelho e não pode entrar no backup.");
            else
                Assert.True(inBackup, $"{type.Name} não está no backup.");
        }

        // Toda tabela que aponta para Profiles tem filtro (as do treino e as linhas com dono da biblioteca).
        foreach (var entity in db.Model.GetEntityTypes().Where(t => t.GetForeignKeys().Any(fk => fk.PrincipalEntityType.ClrType == typeof(Profile))))
            Assert.True(entity.GetDeclaredQueryFilters().Any(), $"{entity.ClrType.Name} aponta para Profiles sem filtro global.");
        Assert.Equal(31, Profiles.ProfileColumns(db.Model).Count); // 28 pessoais + dono de exercícios, de mídias e de alimentos
    }

    [Fact]
    public async Task Custom_exercises_and_the_personal_catalog_layer_are_per_profile()
    {
        await using var app = await TestApp.CreateAsync();
        var p = await Profiles.CreateAsync(app);
        var exercises = app.Get<ExerciseService>();

        var customB = await exercises.CreateCustomAsync(Profiles.Custom("Supino do A")); // nome livre em outro perfil
        await Assert.ThrowsAsync<ValidationException>(() => exercises.CreateCustomAsync(Profiles.Custom("supino do a")));
        var squat = await app.ExerciseIdAsync("agachamento-livre");
        Assert.False(await exercises.DeleteOrArchiveAsync(squat)); // biblioteca: só oculta para o perfil
        Assert.DoesNotContain(await exercises.SearchAsync(new ExerciseFilter()), e => e.Id == squat);
        Assert.Contains(await exercises.SearchAsync(new ExerciseFilter(IncludeArchived: true)), e => e.Id == squat);
        Assert.True(await exercises.ToggleFavoriteAsync(squat));

        await app.SwitchToAsync(p.A);
        var list = await exercises.SearchAsync(new ExerciseFilter());
        Assert.Contains(list, e => e.Id == squat); // A continua vendo
        Assert.Contains(list, e => e.Id == p.CustomA);
        Assert.DoesNotContain(list, e => e.Id == customB);
        Assert.Equal([p.Bench], (await exercises.SearchAsync(new ExerciseFilter(FavoritesOnly: true))).Select(e => e.Id));
        var bench = (await exercises.GetAsync(p.Bench))!;
        Assert.True(bench.IsFavorite);
        Assert.Equal("Nota de A", bench.Notes);
        Assert.Equal(150, bench.DefaultRestSeconds);
        Assert.Equal(MediaSource.UserImported, bench.PrimaryMedia!.Source);

        await exercises.ResetImageAsync(p.Bench); // volta à imagem padrão só para A
        Assert.Equal(MediaSource.Bundled, (await exercises.GetAsync(p.Bench))!.PrimaryMedia!.Source);
    }

    [Fact]
    public async Task Workout_snapshot_uses_the_image_and_rest_of_the_active_profile()
    {
        await using var app = await TestApp.CreateAsync();
        var exercises = app.Get<ExerciseService>();
        var sessions = app.Get<SessionService>();
        var bench = await app.ExerciseIdAsync("supino-reto-barra");
        await exercises.SetImageAsync(bench, new MemoryStream("foto"u8.ToArray()), ".jpg");
        await exercises.UpdateAsync(bench, await Profiles.PersonalInputAsync(app, bench, null, 200));
        var (_, templateA) = await app.CreateProgramAsync("P", true, "A", "supino-reto-barra");

        var fromTemplate = (await sessions.GetAsync(await sessions.StartFromTemplateAsync(templateA)))!;
        var image = (await exercises.GetAsync(bench))!.PrimaryMedia!.Path;
        Assert.True(MediaPaths.IsUserMedia(image));
        Assert.Equal(image, fromTemplate.Exercises.Single().ImagePath); // ficha → exercício → camada pessoal
        await sessions.CancelAsync(fromTemplate.Id);
        var free = await sessions.StartEmptyAsync();
        await sessions.AddExerciseAsync(free, bench);
        var added = (await sessions.GetAsync(free))!.Exercises.Single();
        Assert.Equal(image, added.ImagePath);
        Assert.Equal(200, added.RestSeconds);

        await app.SwitchToAsync(await app.CreateProfileAsync("B"));
        var (_, templateB) = await app.CreateProgramAsync("P", true, "A", "supino-reto-barra");
        var inB = (await sessions.GetAsync(await sessions.StartFromTemplateAsync(templateB)))!.Exercises.Single();
        Assert.False(MediaPaths.IsUserMedia(inB.ImagePath!));
        Assert.NotEqual(image, inB.ImagePath);
    }

    [Fact]
    public async Task Each_profile_has_its_own_active_program()
    {
        await using var app = await TestApp.CreateAsync();
        var (programA, _) = await app.CreateProgramAsync("A", true, "Treino", "supino-reto-barra");
        await app.SwitchToAsync(await app.CreateProfileAsync("B"));
        var (programB, _) = await app.CreateProgramAsync("B", true, "Treino", "supino-reto-barra");

        Assert.Equal(programB, (await app.Get<ProgramService>().GetActiveAsync())!.Id);
        await using var db = app.CreateAllProfilesDb();
        var active = await db.Programs.IgnoreQueryFilters().Where(x => x.Status == ProgramStatus.Active).Select(x => x.Id).ToListAsync();
        Assert.Equal(new[] { programA, programB }.Order(), active.Order());
    }
}

public class ProfileSwitchTests
{
    [Fact]
    public async Task Switching_pauses_the_workout_and_each_profile_keeps_its_own()
    {
        await using var app = await TestApp.CreateAsync();
        var a = app.ProfileId;
        var sessions = app.Get<SessionService>();
        var (_, templateA) = await app.CreateProgramAsync("P", true, "A", "supino-reto-barra");
        var sessionA = await sessions.StartFromTemplateAsync(templateA);
        var b = await app.CreateProfileAsync("B");

        await app.SwitchToAsync(b);
        Assert.Null(await sessions.GetActiveAsync()); // o treino de A não aparece em B
        var sessionB = await sessions.StartEmptyAsync();
        await Assert.ThrowsAsync<ActiveSessionExistsException>(() => sessions.StartEmptyAsync()); // um por perfil

        await app.SwitchToAsync(a);
        var active = (await sessions.GetActiveAsync())!;
        Assert.Equal(sessionA, active.Id);
        Assert.Equal(SessionStatus.Paused, active.Status); // pausado ao sair de A
        await sessions.ResumeAsync(sessionA);

        await app.SwitchToAsync(b);
        var activeB = (await sessions.GetActiveAsync())!;
        Assert.Equal(sessionB, activeB.Id);
        Assert.Equal(SessionStatus.Paused, activeB.Status);
        await using var db = app.CreateAllProfilesDb();
        Assert.Equal(SessionStatus.Paused, (await db.Sessions.IgnoreQueryFilters().SingleAsync(s => s.Id == sessionA)).Status);
    }

    [Fact]
    public async Task Choosing_another_profile_when_the_app_opens_pauses_the_workout_left_in_progress()
    {
        var app = await TestApp.CreateAsync();
        try
        {
            var a = app.ProfileId;
            var (_, templateA) = await app.CreateProgramAsync("P", true, "A", "supino-reto-barra");
            var sessionA = await app.Get<SessionService>().StartFromTemplateAsync(templateA);
            var b = await app.CreateProfileAsync("B");

            // App fechado com o treino de A em andamento; ao abrir, a pessoa escolhe B ("Perguntar o perfil ao abrir").
            app = await app.RestartAsync(enterProfile: false);
            Assert.Null(app.Get<ProfileSession>().ProfileId);
            await app.SwitchToAsync(b);
            await using (var db = app.CreateAllProfilesDb())
                Assert.Equal(SessionStatus.Paused, (await db.Sessions.IgnoreQueryFilters().SingleAsync(s => s.Id == sessionA)).Status);

            // Ao abrir de novo no mesmo perfil do treino, nada é pausado.
            await app.SwitchToAsync(a);
            await app.Get<SessionService>().ResumeAsync(sessionA);
            app = await app.RestartAsync(enterProfile: false);
            await app.SwitchToAsync(a);
            Assert.Equal(SessionStatus.InProgress, (await app.Get<SessionService>().GetActiveAsync())!.Status);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task Settings_are_per_profile_and_a_new_profile_copies_the_active_one()
    {
        var app = await TestApp.CreateAsync();
        var a = app.ProfileId;
        var settings = app.Get<SettingsService>();
        await settings.UpdateAsync(s => { s.WeightUnit = WeightUnit.Lb; s.Theme = ThemePreference.Light; s.DefaultRestSeconds = 120; });
        var b = await app.CreateProfileAsync("B");
        var changes = new List<Guid?>();
        settings.Changed += (_, _) => changes.Add(app.Get<ProfileSession>().ProfileId);

        await app.SwitchToAsync(b);
        Assert.Equal([b], changes); // a tela recebe as preferências do novo perfil
        var inB = await settings.GetAsync();
        Assert.Equal((WeightUnit.Lb, ThemePreference.Light, 120), (inB.WeightUnit, inB.Theme, inB.DefaultRestSeconds));
        await settings.UpdateAsync(s => { s.WeightUnit = WeightUnit.Kg; s.Theme = ThemePreference.Dark; });
        Assert.Equal(WeightUnit.Kg, settings.Current.WeightUnit);

        await app.SwitchToAsync(a);
        Assert.Equal(WeightUnit.Lb, settings.Current.WeightUnit); // o cache trocou junto com o perfil
        Assert.Equal(ThemePreference.Light, (await settings.GetAsync()).Theme);
        await app.SwitchToAsync(b);

        app = await app.RestartAsync();
        await using (app)
        {
            Assert.Equal(b, app.ProfileId); // abre no último perfil usado
            Assert.Equal(WeightUnit.Kg, (await app.Get<SettingsService>().GetAsync()).WeightUnit);
        }
    }

    [Fact]
    public async Task A_unit_of_work_finishes_on_the_profile_it_was_created_for()
    {
        await using var app = await TestApp.CreateAsync();
        var a = app.ProfileId;
        await app.CreateProgramAsync("De A", true, "Treino", "supino-reto-barra");
        var b = await app.CreateProfileAsync("B");
        var factory = app.Get<IUnitOfWorkFactory>();

        await using var before = await factory.CreateAsync();
        await app.SwitchToAsync(b);
        Assert.Equal(a, before.ProfileId);
        Assert.Equal("De A", (await before.Programs.GetActiveAsync())!.Name);

        await using var after = await factory.CreateAsync();
        Assert.Equal(b, after.ProfileId);
        Assert.Null(await after.Programs.GetActiveAsync());
    }

    [Fact]
    public async Task Start_flow_asks_for_the_first_profile_then_reopens_the_last_one()
    {
        var app = await TestApp.CreateAsync(enterProfile: false);
        var session = app.Get<ProfileSession>();
        Assert.Equal(ProfileStartStep.CreateFirstProfile, (await session.GetStartAsync()).Step);
        Assert.Null(session.ProfileId);
        await Assert.ThrowsAnyAsync<Exception>(() =>
            app.Get<ProgramService>().CreateAsync(new ProgramInput("Sem perfil", null, TrainingGoal.Strength, null, null, null), true));

        var ana = await app.CreateProfileAsync("Ana");
        Assert.Null(session.ProfileId); // criar não entra no perfil
        await app.SwitchToAsync(ana);
        await app.Get<ProfileService>().SetPinAsync(ana, "1234");
        var bruno = await app.CreateProfileAsync("Bruno");

        app = await app.RestartAsync(enterProfile: false);
        await using (app)
        {
            session = app.Get<ProfileSession>();
            var start = await session.GetStartAsync();
            Assert.Equal(ProfileStartStep.Unlock, start.Step); // último usado, com PIN
            Assert.Equal(ana, start.Profile!.Id);
            Assert.False((await session.ActivateAsync(ana)).Success);
            Assert.Null(session.ProfileId);

            await app.Get<SettingsService>().UpdateDeviceAsync(d => d.AskProfileOnStart = true);
            Assert.Equal(ProfileStartStep.ChooseProfile, (await session.GetStartAsync()).Step);
            await app.SwitchToAsync(bruno);
            Assert.Equal(bruno, session.Active!.Id);
            Assert.Equal("B", session.Active.Initials);
        }
    }
}

public class ProfilePinAndDeletionTests
{
    [Fact]
    public async Task Pin_is_hashed_has_lockout_and_can_be_recovered()
    {
        await using var app = await TestApp.CreateAsync();
        var a = app.ProfileId;
        var profiles = app.Get<ProfileService>();
        await Assert.ThrowsAsync<ValidationException>(() => profiles.SetPinAsync(a, "12"));
        await Assert.ThrowsAsync<ValidationException>(() => profiles.SetPinAsync(a, "12ab"));
        var first = await profiles.SetPinAsync(a, "2468");
        Assert.Matches("^[2-9A-HJKMNP-Z]{4}-[2-9A-HJKMNP-Z]{4}-[2-9A-HJKMNP-Z]{4}$", first.RecoveryCode);
        var stored = (await profiles.GetAsync(a))!;
        Assert.StartsWith("pbkdf2-sha256$", stored.PinHash);
        Assert.DoesNotContain("2468", stored.PinHash);
        Assert.DoesNotContain(first.RecoveryCode, stored.RecoveryCodeHash);
        await Assert.ThrowsAsync<ValidationException>(() => profiles.SetPinAsync(a, "1357", "0000")); // trocar exige o atual
        var second = await profiles.SetPinAsync(a, "1357", "2468");

        await app.SwitchToAsync(await app.CreateProfileAsync("B"));
        var session = app.Get<ProfileSession>();
        for (var i = 0; i < 4; i++)
            Assert.Equal(new PinAttemptResult(false), await session.ActivateAsync(a, "0000"));
        Assert.Equal(TimeSpan.FromSeconds(30), (await session.ActivateAsync(a, "0000")).RetryAfter); // 5ª tentativa errada
        Assert.False((await session.ActivateAsync(a, "1357")).Success); // em espera, nem o PIN certo entra
        app.Clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(TimeSpan.FromSeconds(60), (await session.ActivateAsync(a, "0000")).RetryAfter); // a espera dobra
        app.Clock.Advance(TimeSpan.FromSeconds(61));
        Assert.True((await session.ActivateAsync(a, "1357")).Success);
        Assert.Equal(a, app.ProfileId);

        await app.SwitchToAsync((await profiles.ListAsync()).Single(x => x.Id != a).Id);
        Assert.False((await session.UnlockWithRecoveryCodeAsync(a, first.RecoveryCode)).Success); // o código antigo caducou
        var typed = second.RecoveryCode.ToLowerInvariant().Replace("-", " ");
        Assert.True((await session.UnlockWithRecoveryCodeAsync(a, typed)).Success);
        Assert.Equal(a, app.ProfileId);
        Assert.False((await profiles.GetAsync(a))!.HasPin); // o código remove o PIN

        var sample = await app.Get<SampleDataService>().LoadAsync(includeHistory: false);
        await app.SwitchToAsync(sample);
        await Assert.ThrowsAsync<DomainException>(() => profiles.SetPinAsync(sample, "1234"));
    }

    [Fact]
    public async Task Deleting_a_profile_removes_every_row_and_file_of_it_and_keeps_the_others()
    {
        await using var app = await TestApp.CreateAsync();
        var p = await Profiles.CreateAsync(app);
        var storage = app.Get<IMediaStorage>();
        var exercises = app.Get<ExerciseService>();
        var profiles = app.Get<ProfileService>();
        var (programB, templateB) = await app.CreateProgramAsync("Programa B", true, "Treino B", "supino-reto-barra");
        await app.RunSessionAsync(templateB, 50);
        await app.Get<SessionService>().StartFromTemplateAsync(templateB); // treino em andamento também sai
        await app.Get<CycleService>().CreateAsync(new CycleInput("Ciclo do B", app.Clock.Today, null,
            [new CyclePhaseInput(CyclePhaseKind.Hypertrophy, 4, programB, null), new CyclePhaseInput(CyclePhaseKind.Deload, 1, null, null)]));
        var customB = await exercises.CreateCustomAsync(Profiles.Custom("Remada do B", MuscleGroupIds.Back));
        await exercises.SetImageAsync(customB, new MemoryStream("foto-b"u8.ToArray()), ".png");
        await exercises.SetImageAsync(p.Bench, new MemoryStream("supino-b"u8.ToArray()), ".png");
        await profiles.SetPhotoAsync(p.B, new MemoryStream("rosto-b"u8.ToArray()), ".jpg");
        await profiles.SetPinAsync(p.B, "8642");
        await app.Get<BodyMeasurementService>().SaveEntryAsync(null, new BodyEntryInput(app.Clock.Today, new TimeOnly(8, 0), 64m, null));
        var filesB = new[]
        {
            (await exercises.GetAsync(customB))!.PrimaryMedia!.Path,
            (await exercises.GetAsync(p.Bench))!.PrimaryMedia!.Path,
            (await profiles.GetAsync(p.B))!.PhotoPath!
        };
        Assert.All(filesB, f => Assert.True(storage.Exists(f)));
        Assert.Equal(new ProfileDataCounts(1, 1, 1, 1, 0, 0), await profiles.CountDataAsync(p.B)); // treinos concluídos

        await Assert.ThrowsAsync<ValidationException>(() => profiles.DeleteAsync(p.B, "Perfil", "8642")); // nome errado
        await Assert.ThrowsAsync<ValidationException>(() => profiles.DeleteAsync(p.B, Profiles.NameB, "0000")); // PIN errado
        await profiles.DeleteAsync(p.B, "  perfil b ", "8642");

        Assert.Equal(p.A, app.ProfileId); // saiu do perfil excluído e entrou no outro (sem PIN)
        await using (var db = app.CreateAllProfilesDb())
        {
            foreach (var (table, column) in Profiles.ProfileColumns(db.Model))
                Assert.True(await Profiles.CountRowsAsync(db, table, column, p.B) == 0, $"{table} ainda tem linhas do perfil excluído.");
            Assert.False(await db.Profiles.AnyAsync(x => x.Id == p.B));
            Assert.Equal(p.A, (await db.Settings.SingleAsync()).ActiveProfileId);
        }
        Assert.All(filesB, f => Assert.False(storage.Exists(f), $"{f} não foi apagado."));
        var benchA = (await exercises.GetAsync(p.Bench))!;
        Assert.True(storage.Exists(benchA.PrimaryMedia!.Path)); // a imagem de A continua
        Assert.Equal(MediaSource.UserImported, benchA.PrimaryMedia.Source);
        Assert.Single(await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter()));
        Assert.NotNull(await exercises.GetAsync(p.CustomA));
        Assert.Equal(80.5m, Assert.Single(await app.Get<BodyMeasurementService>().ListEntriesAsync()).WeightKg); // o peso de A continua
        Assert.Equal(40m, (await app.Get<PersonalRecordService>().GetForExerciseAsync(p.Bench)).Single(r => r.RecordType == RecordType.MaxWeight).Value);

        var last = await Assert.ThrowsAsync<DomainException>(() => profiles.DeleteAsync(p.A, TestApp.DefaultProfileName, null));
        Assert.Contains("último perfil", last.Message);
    }

    [Fact]
    public async Task Deleting_the_active_profile_signs_out_when_the_next_one_has_a_pin()
    {
        await using var app = await TestApp.CreateAsync();
        var a = app.ProfileId;
        await app.Get<ProfileService>().SetPinAsync(a, "1111");
        var b = await app.CreateProfileAsync("B");
        await app.SwitchToAsync(b);

        await app.Get<ProfileService>().DeleteAsync(b, "B", null);

        var session = app.Get<ProfileSession>();
        Assert.Null(session.ProfileId);
        var start = await session.GetStartAsync();
        Assert.Equal((ProfileStartStep.Unlock, a), (start.Step, start.Profile!.Id));
    }

    [Fact]
    public async Task Only_the_active_profile_can_be_edited()
    {
        await using var app = await TestApp.CreateAsync();
        var a = app.ProfileId;
        var profiles = app.Get<ProfileService>();
        var b = await app.CreateProfileAsync("B");
        var input = new ProfileInput("Bia", new DateOnly(1990, 5, 20), BiologicalSex.Female, 165.5m, BodyGoal.GainMuscle);

        await Assert.ThrowsAsync<DomainException>(() => profiles.UpdateAsync(b, input));
        await Assert.ThrowsAsync<DomainException>(() => profiles.SetPinAsync(b, "1234"));
        await Assert.ThrowsAsync<ValidationException>(() => profiles.UpdateAsync(a, input with { Name = "b" })); // nome em uso
        await Assert.ThrowsAsync<ValidationException>(() => profiles.UpdateAsync(a, input with { HeightCm = 20 }));
        await Assert.ThrowsAsync<ValidationException>(() => profiles.UpdateAsync(a, input with { BirthDate = app.Clock.Today.AddDays(1) }));

        await profiles.UpdateAsync(a, input);
        var saved = (await profiles.GetAsync(a))!;
        Assert.Equal(("Bia", BiologicalSex.Female, 165.5m, BodyGoal.GainMuscle), (saved.Name, saved.BiologicalSex, saved.HeightCm, saved.Goal));
        Assert.Equal("Bia", app.Get<ProfileSession>().Active!.Name);
    }
}

public class MultiProfileBackupTests
{
    private sealed record ProfileShape(string Name, bool HasPin, bool HasPhoto, int Programs, int Sessions, int Sets, int Records,
        int States, WeightUnit Unit, int CustomExercises, decimal? BenchMax, int Weights);

    private static async Task<List<ProfileShape>> ShapeAsync(TestApp app)
    {
        await using var db = app.CreateAllProfilesDb();
        var bench = await app.ExerciseIdAsync("supino-reto-barra");
        var result = new List<ProfileShape>();
        foreach (var profile in await db.Profiles.OrderBy(x => x.Name).ToListAsync())
        {
            var id = profile.Id;
            result.Add(new ProfileShape(profile.Name, profile.HasPin, profile.PhotoPath is not null,
                await db.Programs.IgnoreQueryFilters().CountAsync(x => x.ProfileId == id),
                await db.Sessions.IgnoreQueryFilters().CountAsync(x => x.ProfileId == id),
                await db.SessionSets.IgnoreQueryFilters().CountAsync(x => x.ProfileId == id),
                await db.PersonalRecords.IgnoreQueryFilters().CountAsync(x => x.ProfileId == id),
                await db.ProfileExerciseStates.IgnoreQueryFilters().CountAsync(x => x.ProfileId == id),
                (await db.ProfileSettings.IgnoreQueryFilters().SingleAsync(x => x.ProfileId == id)).WeightUnit,
                await db.Exercises.IgnoreQueryFilters().CountAsync(x => x.OwnerProfileId == id),
                (await db.PersonalRecords.IgnoreQueryFilters()
                    .Where(x => x.ProfileId == id && x.ExerciseId == bench && x.RecordType == RecordType.MaxWeight)
                    .Select(x => (decimal?)x.Value).ToListAsync()).Max(),
                await db.BodyMeasurements.IgnoreQueryFilters().CountAsync(x => x.ProfileId == id)));
        }
        return result;
    }

    [Fact]
    public async Task Backup_round_trip_restores_every_profile_with_photos_pins_and_records()
    {
        await using var app = await TestApp.CreateAsync();
        var p = await Profiles.CreateAsync(app);
        var (_, templateB) = await app.CreateProgramAsync("Programa B", true, "Treino B", "supino-reto-barra");
        await app.RunSessionAsync(templateB, 55);
        await app.Get<ProfileService>().SetPhotoAsync(p.B, new MemoryStream("rosto-b"u8.ToArray()), ".jpg");
        await app.Get<BodyMeasurementService>().SaveEntryAsync(null, new BodyEntryInput(app.Clock.Today.AddDays(-1), new TimeOnly(9, 0), 61.2m, 24m));
        await app.Get<BodyMeasurementService>().SaveEntryAsync(null, new BodyEntryInput(app.Clock.Today, new TimeOnly(9, 0), 60.8m, null));
        var c = await app.CreateProfileAsync("C");
        await app.SwitchToAsync(c);
        await app.Get<ProfileService>().SetPinAsync(c, "9753");
        var before = await ShapeAsync(app);
        Assert.Equal(3, before.Count);

        var backup = app.Get<IBackupService>();
        var path = await backup.CreateBackupAsync(Path.Combine(app.Root, "export"));
        var info = await backup.InspectAsync(path);
        Assert.Equal(BackupService.CurrentFormatVersion, info.FormatVersion);
        Assert.Equal(3, info.BodyMeasurements); // 1 de A + 2 de B
        Assert.Equal(new[] { TestApp.DefaultProfileName, Profiles.NameB, "C" }.Order(), info.ProfileNames.Order());

        // Depois do backup: um perfil a menos, outro a mais e um treino novo.
        await app.Get<ProfileService>().DeleteAsync(p.B, Profiles.NameB, null);
        await app.SwitchToAsync(p.A);
        await app.RunSessionAsync(p.TemplateA, 70);
        await app.Get<BodyMeasurementService>().SaveEntryAsync(null, new BodyEntryInput(app.Clock.Today, new TimeOnly(10, 0), 80m, null));
        await app.CreateProfileAsync("D");
        foreach (var file in app.Get<IMediaStorage>().ListUserFiles())
            File.Delete(app.Get<IMediaStorage>().GetFullPath(file));

        await backup.RestoreAsync(path);

        Assert.Equal(before, await ShapeAsync(app));
        await using (var db = app.CreateAllProfilesDb())
        {
            var photo = (await db.Profiles.SingleAsync(x => x.Id == p.B)).PhotoPath!;
            Assert.True(app.Get<IMediaStorage>().Exists(photo));
            Assert.Equal(c, (await db.Settings.SingleAsync()).ActiveProfileId); // o perfil ativo no momento do backup
        }

        var session = app.Get<ProfileSession>();
        await session.SignOutAsync(); // como o app faz depois de restaurar
        var start = await session.GetStartAsync();
        Assert.Equal((ProfileStartStep.Unlock, c), (start.Step, start.Profile!.Id)); // o PIN veio junto
        Assert.True((await session.ActivateAsync(c, "9753")).Success);
        await app.SwitchToAsync(p.A);
        Assert.Equal(WeightUnit.Lb, (await app.Get<SettingsService>().GetAsync()).WeightUnit);
        Assert.Equal(MediaSource.UserImported, (await app.Get<ExerciseService>().GetAsync(p.Bench))!.PrimaryMedia!.Source);
        var weightA = Assert.Single(await app.Get<BodyMeasurementService>().ListEntriesAsync()); // o peso registrado depois sumiu
        Assert.Equal((80.5m, 17.5m, new TimeOnly(7, 30)), (weightA.WeightKg, weightA.BodyFatPercent, weightA.Time));
    }

    [Fact]
    public async Task Backup_with_data_mixed_between_profiles_is_refused()
    {
        await using var app = await TestApp.CreateAsync();
        var p = await Profiles.CreateAsync(app);
        var backup = new Infrastructure.Backup.BackupData();
        await using (var db = app.CreateAllProfilesDb())
        {
            backup.Profiles = await db.Profiles.ToListAsync();
            backup.ProfileSettings = await db.ProfileSettings.IgnoreQueryFilters().ToListAsync();
            backup.Exercises = await db.Exercises.IgnoreQueryFilters().IgnoreAutoIncludes().ToListAsync();
            backup.ExerciseMedia = await db.ExerciseMedia.IgnoreQueryFilters().ToListAsync();
            backup.Programs = await db.Programs.IgnoreQueryFilters().ToListAsync();
            backup.Templates = await db.Templates.IgnoreQueryFilters().ToListAsync();
            backup.TemplateVersions = await db.TemplateVersions.IgnoreQueryFilters().ToListAsync();
            backup.TemplateExercises = await db.TemplateExercises.IgnoreQueryFilters().ToListAsync();
            backup.Sessions = await db.Sessions.IgnoreQueryFilters().ToListAsync();
            backup.SessionExercises = await db.SessionExercises.IgnoreQueryFilters().ToListAsync();
            backup.SessionSets = await db.SessionSets.IgnoreQueryFilters().ToListAsync();
            backup.PersonalRecords = await db.PersonalRecords.IgnoreQueryFilters().ToListAsync();
            backup.ProfileExerciseStates = await db.ProfileExerciseStates.IgnoreQueryFilters().ToListAsync();
            backup.BodyMeasurements = await db.BodyMeasurements.IgnoreQueryFilters().ToListAsync();
        }
        Assert.Single(backup.BodyMeasurements);
        Infrastructure.Backup.BackupService.ValidateIntegrity(backup); // íntegro

        var weight = backup.BodyMeasurements[0];
        weight.ProfileId = Guid.CreateVersion7(); // peso de um perfil que não está no backup
        Assert.Contains("sem perfil", Assert.Throws<BackupValidationException>(() => Infrastructure.Backup.BackupService.ValidateIntegrity(backup)).Message);
        weight.ProfileId = p.A;
        (weight.WeightKg, weight.BodyFatPercent) = (null, null); // medição sem nenhum valor
        Assert.Contains("medição corporal", Assert.Throws<BackupValidationException>(() => Infrastructure.Backup.BackupService.ValidateIntegrity(backup)).Message);
        (weight.WeightKg, weight.Source) = (80m, (DataSource)9); // origem desconhecida
        Assert.Throws<BackupValidationException>(() => Infrastructure.Backup.BackupService.ValidateIntegrity(backup));
        weight.Source = DataSource.Manual;
        backup.BodyMeasurements.Add(new BodyMeasurement { ProfileId = p.A, WeightKg = 80m, Source = DataSource.FileImport, ExternalId = "x" });
        backup.BodyMeasurements.Add(new BodyMeasurement { ProfileId = p.A, WeightKg = 81m, Source = DataSource.FileImport, ExternalId = "x" });
        Assert.Contains("duplicidade", Assert.Throws<BackupValidationException>(() => Infrastructure.Backup.BackupService.ValidateIntegrity(backup)).Message);
        backup.BodyMeasurements[^1].ProfileId = p.B; // o mesmo registro de origem em outro perfil é permitido
        Infrastructure.Backup.BackupService.ValidateIntegrity(backup);
        backup.BodyMeasurements.RemoveRange(1, 2);

        backup.SessionSets[0].ProfileId = p.B; // série de A marcada como de B
        var ex = Assert.Throws<BackupValidationException>(() => Infrastructure.Backup.BackupService.ValidateIntegrity(backup));
        Assert.Contains("misturados entre perfis", ex.Message);
        backup.SessionSets[0].ProfileId = p.A;

        backup.ProfileExerciseStates.Add(new ProfileExerciseState { ProfileId = p.B, ExerciseId = p.CustomA }); // personalizado de A em B
        Assert.Throws<BackupValidationException>(() => Infrastructure.Backup.BackupService.ValidateIntegrity(backup));
        backup.ProfileExerciseStates.RemoveAt(backup.ProfileExerciseStates.Count - 1);

        backup.Programs.Add(new TrainingProgram { ProfileId = p.A, Name = "Outro ativo", Status = ProgramStatus.Active });
        Assert.Throws<BackupValidationException>(() => Infrastructure.Backup.BackupService.ValidateIntegrity(backup));
        backup.Programs[^1].ProfileId = p.B; // um ativo por perfil é permitido
        Infrastructure.Backup.BackupService.ValidateIntegrity(backup);

        backup.Profiles.Clear();
        Assert.Throws<BackupValidationException>(() => Infrastructure.Backup.BackupService.ValidateIntegrity(backup));
    }
}
