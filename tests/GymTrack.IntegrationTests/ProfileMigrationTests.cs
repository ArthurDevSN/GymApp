using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Enums;
using GymTrack.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace GymTrack.IntegrationTests;

/// <summary>
/// Migração AddProfiles sobre um banco real da versão 1.0, gerado pelo próprio app antes dos perfis
/// (Fixtures/v1.zip; veja Fixtures/README.md), e sobre um banco grande sintético.
/// </summary>
public class ProfileMigrationTests(ITestOutputHelper output)
{
    private const string InitialCreate = "20261205124209_InitialCreate";

    private static readonly string[] TrainingTables =
    [
        "TrainingPrograms", "WorkoutTemplates", "WorkoutTemplateVersions", "WorkoutTemplateExercises",
        "WorkoutSessions", "WorkoutSessionExercises", "WorkoutSessionSets", "PersonalRecords"
    ];

    private static readonly string[] PersonalSettingsColumns =
    [
        "Theme", "WeightUnit", "DefaultRestSeconds", "AutoStartRestTimer", "SoundEnabled", "VibrationEnabled",
        "NotificationsEnabled", "HapticsEnabled", "KeepScreenOn", "ShowRpe", "ShowRir", "WeightIncrementKg", "FirstDayOfWeek"
    ];

    private const string LegacyExerciseQuery = """
        SELECT "Id", "IsFavorite", "Notes", "DefaultRestSeconds", "IsArchived" FROM "Exercises"
        WHERE "IsFavorite" = 1 OR "Notes" IS NOT NULL OR "DefaultRestSeconds" IS NOT NULL OR "IsArchived" = 1
        ORDER BY "Id"
        """;

    /// <summary>Pasta de teste com o banco, as imagens do usuário e o backup (formato 1) da versão 1.0.</summary>
    private static string ExtractV1()
    {
        var root = TestApp.NewRoot();
        ZipFile.ExtractToDirectory(Path.Combine(AppContext.BaseDirectory, "Fixtures", "v1.zip"), root);
        return root;
    }

    private static SqliteConnection Open(string root)
    {
        var connection = new SqliteConnection($"Data Source={Path.Combine(root, "data", "gymtrack.db3")};Pooling=False");
        connection.Open();
        return connection;
    }

    /// <summary>Linhas lidas sem o modelo do EF (coluna → valor).</summary>
    private static List<Dictionary<string, object?>> Rows(SqliteConnection c, string sql)
    {
        using var command = c.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<Dictionary<string, object?>>();
        while (reader.Read())
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var i = 0; i < reader.FieldCount; i++)
                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    private static object? Scalar(SqliteConnection c, string sql)
    {
        using var command = c.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static long Count(SqliteConnection c, string sql) => Convert.ToInt64(Scalar(c, sql), CultureInfo.InvariantCulture);

    private static void Exec(SqliteConnection c, string sql)
    {
        using var command = c.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static List<string> Tables(SqliteConnection c) =>
        Rows(c, "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' AND name NOT LIKE '__EF%' ORDER BY name")
            .Select(r => (string)r["name"]!).ToList();

    private static string Text(Guid id) => id.ToString().ToUpperInvariant();

    [Fact]
    public async Task Real_version_1_database_moves_entirely_into_the_main_profile()
    {
        var root = ExtractV1();
        Dictionary<string, long> before;
        List<Dictionary<string, object?>> legacyExercises, importedPrimary;
        Dictionary<string, object?> legacySettings;
        using (var c = Open(root))
        {
            before = Tables(c).ToDictionary(t => t, t => Count(c, $"SELECT COUNT(*) FROM \"{t}\""));
            legacyExercises = Rows(c, LegacyExerciseQuery);
            legacySettings = Rows(c, """SELECT * FROM "UserSettings" """).Single();
            importedPrimary = Rows(c, """SELECT "Id", "ExerciseId" FROM "ExerciseMedia" WHERE "Source" = 3 AND "IsPrimary" = 1""");
        }
        // O banco de referência tem um pouco de tudo (veja o gerador).
        Assert.Equal((3, 2, 3, 1, 2), (legacyExercises.Count(e => (long)e["IsFavorite"]! == 1), legacyExercises.Count(e => e["Notes"] is not null),
            legacyExercises.Count(e => e["DefaultRestSeconds"] is not null), legacyExercises.Count(e => (long)e["IsArchived"]! == 1), importedPrimary.Count));
        Assert.All(TrainingTables, t => Assert.True(before[t] > 0, $"{t} vazio no banco de referência."));

        var app = await TestApp.CreateAsync(root, enterProfile: false);
        await using (app)
        {
            string main;
            using (var c = Open(root))
            {
                var history = Rows(c, """SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" """)
                    .Select(r => (string)r["MigrationId"]!).ToList();
                Assert.Contains(history, m => m.EndsWith("_AddProfiles"));
                // O banco antigo recebe todas as migrações, em ordem (inclusive as que vierem depois desta versão).
                await using (var db = app.CreateDb())
                    Assert.Equal(db.Database.GetMigrations().ToList(), history);
                Assert.Equal(0, Count(c, """SELECT COUNT(*) FROM "BodyMeasurements" """));
                var profile = Assert.Single(Rows(c, """SELECT * FROM "Profiles" """));
                Assert.Equal(0L, profile["ExperienceLevel"]); // colunas novas chegam com o valor "não informado"
                main = (string)profile["Id"]!;
                Assert.Equal(("Perfil principal", 0L, null), (profile["Name"], profile["IsSample"], profile["PinHash"]));
                Assert.Equal(7, Guid.Parse(main).Version); // GUID v7 gerado ao migrar
                Assert.Equal(main.ToUpperInvariant(), main); // texto maiúsculo, como o EF grava Guid

                foreach (var (table, count) in before)
                    Assert.True(count == Count(c, $"SELECT COUNT(*) FROM \"{table}\""), $"{table} perdeu ou ganhou linhas.");
                foreach (var table in TrainingTables)
                    Assert.Equal(before[table], Count(c, $"SELECT COUNT(*) FROM \"{table}\" WHERE \"ProfileId\" = '{main}'"));

                var settings = Assert.Single(Rows(c, """SELECT * FROM "ProfileSettings" """));
                Assert.Equal(main, settings["ProfileId"]);
                foreach (var column in PersonalSettingsColumns)
                    Assert.True(Equals(legacySettings[column], settings[column]), $"Preferência {column} não foi copiada.");

                var states = Rows(c, """SELECT * FROM "ProfileExerciseStates" ORDER BY "ExerciseId" """);
                var expected = legacyExercises.Select(e => (string)e["Id"]!).Union(importedPrimary.Select(m => (string)m["ExerciseId"]!))
                    .Order(StringComparer.Ordinal).ToList();
                Assert.Equal(expected, states.Select(s => (string)s["ExerciseId"]!).ToList());
                foreach (var state in states)
                {
                    var legacy = legacyExercises.SingleOrDefault(e => Equals(e["Id"], state["ExerciseId"]));
                    Assert.Equal(main, state["ProfileId"]);
                    Assert.Equal(legacy?["IsFavorite"] ?? 0L, state["IsFavorite"]);
                    Assert.Equal(legacy?["Notes"], state["Notes"]);
                    Assert.Equal(legacy?["DefaultRestSeconds"], state["DefaultRestSeconds"]);
                    Assert.Equal(legacy?["IsArchived"] ?? 0L, state["IsArchived"]);
                    Assert.Equal(importedPrimary.SingleOrDefault(m => Equals(m["ExerciseId"], state["ExerciseId"]))?["Id"], state["PreferredMediaId"]);
                    Assert.Equal(36, ((string)state["Id"]!).Length);
                }

                const string custom = """SELECT "Id" FROM "Exercises" WHERE "IsCustom" = 1""";
                Assert.Equal(2, Count(c, $"""SELECT COUNT(*) FROM "Exercises" WHERE "IsCustom" = 1 AND "OwnerProfileId" = '{main}'"""));
                Assert.Equal(0, Count(c, """SELECT COUNT(*) FROM "Exercises" WHERE "IsCustom" = 0 AND "OwnerProfileId" IS NOT NULL"""));
                Assert.Equal(0, Count(c, $"""SELECT COUNT(*) FROM "ExerciseMedia" WHERE ("Source" = 3 OR "ExerciseId" IN ({custom})) AND "OwnerProfileId" IS NULL"""));
                Assert.Equal(0, Count(c, $"""SELECT COUNT(*) FROM "ExerciseMedia" WHERE "Source" <> 3 AND "ExerciseId" NOT IN ({custom}) AND "OwnerProfileId" IS NOT NULL"""));
                Assert.Equal(0, Count(c, """SELECT COUNT(*) FROM "ExerciseMedia" WHERE "Source" = 3 AND "IsPrimary" = 1"""));
                Assert.Equal(0, Count(c, """
                    SELECT COUNT(*) FROM "Exercises" AS e
                    WHERE (SELECT COUNT(*) FROM "ExerciseMedia" AS m WHERE m."ExerciseId" = e."Id" AND m."IsPrimary" = 1) <> 1
                    """)); // toda imagem padrão é compartilhada e única

                var device = Assert.Single(Rows(c, """SELECT * FROM "UserSettings" """));
                Assert.Equal((main, 1L, 0L), (device["ActiveProfileId"], device["ShowProfilesIntro"], device["AskProfileOnStart"]));
                Assert.Equal((legacySettings["LibraryVersion"], legacySettings["LastBackupAt"]), (device["LibraryVersion"], device["LastBackupAt"]));

                // Sem alterações destrutivas: as colunas antigas continuam no banco, com os valores de antes.
                Assert.Equal(JsonSerializer.Serialize(legacyExercises), JsonSerializer.Serialize(Rows(c, LegacyExerciseQuery)));
                foreach (var column in PersonalSettingsColumns)
                    Assert.Equal(legacySettings[column], device[column]);

                var singleActive = (string)Scalar(c, """SELECT sql FROM sqlite_master WHERE name = 'UX_TrainingPrograms_SingleActive'""")!;
                Assert.Contains("\"ProfileId\", \"Status\"", singleActive);
                Assert.Empty(Rows(c, "PRAGMA foreign_key_check"));
                Assert.Equal("ok", Scalar(c, "PRAGMA integrity_check"));
            }
            Assert.Single(Directory.GetFiles(Path.Combine(root, "backups", "pre-migration"), "*.db3")); // cópia anterior à migração

            // O app abre direto no Perfil principal, com tudo como antes.
            var start = await app.Get<ProfileSession>().GetStartAsync();
            Assert.Equal((ProfileStartStep.Ready, Guid.Parse(main)), (start.Step, start.Profile!.Id));
            await app.SwitchToAsync(start.Profile.Id);
            Assert.True((await app.Get<SettingsService>().GetDeviceAsync()).ShowProfilesIntro);
            var s = await app.Get<SettingsService>().GetAsync();
            Assert.Equal((ThemePreference.Light, WeightUnit.Lb, 120, false, false, true, true, 1.25m, DayOfWeek.Sunday),
                (s.Theme, s.WeightUnit, s.DefaultRestSeconds, s.AutoStartRestTimer, s.SoundEnabled, s.ShowRpe, s.ShowRir, s.WeightIncrementKg, s.FirstDayOfWeek));
            Assert.Equal("Hipertrofia — Outubro", (await app.Get<ProgramService>().GetActiveAsync())!.Name);
            Assert.Equal(SessionStatus.InProgress, (await app.Get<SessionService>().GetActiveAsync())!.Status);

            var exercises = app.Get<ExerciseService>();
            var bench = (await exercises.GetAsync(await app.ExerciseIdAsync("supino-reto-barra")))!;
            Assert.Equal((true, "Pegada média, escápulas aduzidas", (int?)150), (bench.IsFavorite, bench.Notes, bench.DefaultRestSeconds));
            var squat = (await exercises.GetAsync(await app.ExerciseIdAsync("agachamento-livre")))!;
            Assert.Equal(MediaSource.UserImported, squat.PrimaryMedia!.Source);
            Assert.True(app.Get<IMediaStorage>().Exists(squat.PrimaryMedia.Path));
            var hack = await app.ExerciseIdAsync("agachamento-hack");
            Assert.DoesNotContain(await exercises.SearchAsync(new ExerciseFilter()), e => e.Id == hack);
            var paused = Assert.Single(await exercises.SearchAsync(new ExerciseFilter("Supino com pausa")));
            Assert.Equal((MediaSource.UserImported, "Usar 80% da carga do supino", (int?)180), (paused.PrimaryMedia!.Source, paused.Notes, paused.DefaultRestSeconds));
            Assert.Equal(32, (await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter())).Count); // 8 reais + 24 de exemplo

            // Os exemplos antigos ficam no Perfil principal e saem pelo botão de sempre.
            var samples = app.Get<SampleDataService>();
            Assert.True(await samples.HasSampleDataAsync());
            await samples.RemoveAsync();
            Assert.False(await samples.HasSampleDataAsync());
            Assert.Equal(8, (await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter())).Count);
            Assert.NotNull(await app.Get<SessionService>().GetActiveAsync());
            Assert.Equal(Guid.Parse(main), app.ProfileId);

            // Um perfil novo começa limpo: imagem padrão, nada oculto, sem os personalizados do principal.
            await app.SwitchToAsync(await app.CreateProfileAsync("Convidado"));
            Assert.Empty(await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter()));
            Assert.Equal(MediaSource.Bundled, (await exercises.GetAsync(squat.Id))!.PrimaryMedia!.Source);
            Assert.Contains(await exercises.SearchAsync(new ExerciseFilter()), e => e.Id == hack);
            Assert.Empty(await exercises.SearchAsync(new ExerciseFilter("Supino com pausa")));
        }
    }

    /// <summary>
    /// (tabela, colunas ignoradas) comparadas entre o banco migrado e o backup formato 1 convertido. Ficam de fora
    /// só os ids e carimbos gerados na conversão e as colunas antigas (legado, que a restauração não preenche).
    /// </summary>
    private static readonly (string Table, string[] Ignore)[] Comparisons =
    [
        ("Profiles", ["Id", "CreatedAt", "UpdatedAt", "LastUsedAt"]),
        ("ProfileSettings", ["Id", "UpdatedAt"]),
        ("ProfileExerciseStates", ["Id"]),
        ("Exercises", ["IsFavorite", "Notes", "DefaultRestSeconds", "IsArchived"]),
        ("ExerciseMedia", []),
        ("ExerciseSecondaryMuscles", []),
        ("MuscleGroups", []),
        ("TrainingPrograms", []),
        ("WorkoutTemplates", []),
        ("WorkoutTemplateVersions", []),
        ("WorkoutTemplateExercises", []),
        ("WorkoutSessions", []),
        ("WorkoutSessionExercises", []),
        ("WorkoutSessionSets", []),
        ("PersonalRecords", ["Id"]),
        ("UserSettings", ["LastBackupAt", "UpdatedAt", .. PersonalSettingsColumns])
    ];

    /// <summary>Conteúdo da tabela em JSON, com o id do perfil principal trocado por um marcador e linhas ordenadas.</summary>
    private static string Dump(SqliteConnection c, string table, string[] ignore)
    {
        var main = (string)Scalar(c, """SELECT "Id" FROM "Profiles" """)!;
        var rows = Rows(c, $"SELECT * FROM \"{table}\"")
            .Select(row => JsonSerializer.Serialize(row.Where(kv => !ignore.Contains(kv.Key))
                .ToDictionary(kv => kv.Key, kv => Equals(kv.Value, main) ? "<perfil principal>" : kv.Value)))
            .Order(StringComparer.Ordinal);
        return string.Join('\n', rows);
    }

    [Fact]
    public async Task Version_1_backup_is_converted_into_the_same_data_as_the_migrated_database()
    {
        var root = ExtractV1();
        var backupFile = Path.Combine(TestApp.NewRoot() + "-v1.zip");
        File.Copy(Path.Combine(root, "backup-v1.zip"), backupFile);
        try
        {
            await using var migrated = await TestApp.CreateAsync(root);
            await migrated.Get<PersonalRecordService>().RebuildAllProfilesAsync(); // a restauração recalcula; aqui também

            await using var restored = await TestApp.CreateAsync();
            var info = await restored.Get<IBackupService>().InspectAsync(backupFile);
            Assert.Equal(1, info.FormatVersion);
            Assert.Equal(["Perfil principal"], info.ProfileNames);
            await restored.Get<IBackupService>().RestoreAsync(backupFile);

            using (var a = Open(root))
            using (var b = Open(restored.Root))
            {
                foreach (var (table, ignore) in Comparisons)
                    Assert.True(Dump(a, table, ignore) == Dump(b, table, ignore), $"A tabela {table} difere entre o banco migrado e o backup convertido.");
                Assert.Empty(Rows(b, "PRAGMA foreign_key_check"));
            }
            var files = Directory.GetFiles(Path.Combine(root, "media", "user")).Select(Path.GetFileName).Order().ToList();
            Assert.Equal(files, Directory.GetFiles(Path.Combine(restored.Root, "media", "user")).Select(Path.GetFileName).Order().ToList());

            var session = restored.Get<ProfileSession>();
            await session.SignOutAsync(); // como o app faz depois de restaurar
            var start = await session.GetStartAsync();
            Assert.Equal(ProfileStartStep.Ready, start.Step);
            await restored.SwitchToAsync(start.Profile!.Id);
            Assert.True((await restored.Get<SettingsService>().GetDeviceAsync()).ShowProfilesIntro);
            Assert.Equal(WeightUnit.Lb, (await restored.Get<SettingsService>().GetAsync()).WeightUnit);
        }
        finally
        {
            File.Delete(backupFile);
        }
    }

    /// <summary>5 anos com 4 treinos por semana (5 exercícios × 5 séries): cerca de 26 mil séries.</summary>
    private static long AddSyntheticHistory(SqliteConnection c)
    {
        var exercises = Rows(c, """
            SELECT "ExerciseId", "Equipment", "ExerciseName", "ExerciseNameEn", "ExerciseType", "ImagePath", "IsUnilateral", "MuscleGroupId"
            FROM "WorkoutSessionExercises" GROUP BY "ExerciseId" ORDER BY "ExerciseId" LIMIT 5
            """);
        Assert.Equal(5, exercises.Count);
        using var transaction = c.BeginTransaction();
        using var session = c.CreateCommand();
        session.CommandText = """
            INSERT INTO "WorkoutSessions" ("Id", "CreatedAt", "DurationSeconds", "EndedAt", "IsSample", "Name", "PausedSeconds",
                "SessionDate", "StartedAt", "Status", "TotalReps", "TotalSets", "TotalVolumeKg", "UpdatedAt")
            VALUES ($id, $start, 3600, $end, 0, 'Treino sintético', 0, $date, $start, 3, 200, 25, 10000, $end)
            """;
        using var item = c.CreateCommand();
        item.CommandText = """
            INSERT INTO "WorkoutSessionExercises" ("Id", "Equipment", "ExerciseId", "ExerciseName", "ExerciseNameEn", "ExerciseType",
                "ImagePath", "IsUnilateral", "MuscleGroupId", "PlannedSets", "RestSeconds", "SessionId", "SortOrder", "WarmupSets")
            VALUES ($id, $equipment, $exercise, $name, $nameEn, $type, $image, $unilateral, $group, 5, 90, $session, $order, 0)
            """;
        using var set = c.CreateCommand();
        set.CommandText = """
            INSERT INTO "WorkoutSessionSets" ("Id", "CompletedAt", "IsCompleted", "Reps", "SessionExerciseId", "SetNumber", "SetType", "WeightKg")
            VALUES ($id, $at, 1, 8, $item, $number, 3, $weight)
            """;
        foreach (var command in new[] { session, item, set }) command.Transaction = transaction;

        var day = new DateOnly(2021, 12, 6);
        var count = 0L;
        for (var week = 0; week < 52 * 5; week++)
        foreach (var offset in new[] { 0, 1, 3, 4 })
        {
            var date = day.AddDays(week * 7 + offset);
            var start = date.ToDateTime(new TimeOnly(21, 0));
            var sessionId = Text(Guid.CreateVersion7());
            session.Parameters.Clear();
            session.Parameters.AddWithValue("$id", sessionId);
            session.Parameters.AddWithValue("$start", start.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            session.Parameters.AddWithValue("$end", start.AddHours(1).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            session.Parameters.AddWithValue("$date", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            session.ExecuteNonQuery();
            for (var order = 0; order < exercises.Count; order++)
            {
                var e = exercises[order];
                var itemId = Text(Guid.CreateVersion7());
                item.Parameters.Clear();
                item.Parameters.AddWithValue("$id", itemId);
                item.Parameters.AddWithValue("$equipment", e["Equipment"]);
                item.Parameters.AddWithValue("$exercise", e["ExerciseId"]);
                item.Parameters.AddWithValue("$name", e["ExerciseName"]);
                item.Parameters.AddWithValue("$nameEn", e["ExerciseNameEn"] ?? DBNull.Value);
                item.Parameters.AddWithValue("$type", e["ExerciseType"]);
                item.Parameters.AddWithValue("$image", e["ImagePath"] ?? DBNull.Value);
                item.Parameters.AddWithValue("$unilateral", e["IsUnilateral"]);
                item.Parameters.AddWithValue("$group", e["MuscleGroupId"]);
                item.Parameters.AddWithValue("$session", sessionId);
                item.Parameters.AddWithValue("$order", order);
                item.ExecuteNonQuery();
                for (var number = 1; number <= 5; number++)
                {
                    set.Parameters.Clear();
                    set.Parameters.AddWithValue("$id", Text(Guid.CreateVersion7()));
                    set.Parameters.AddWithValue("$at", start.AddMinutes(number * 3).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                    set.Parameters.AddWithValue("$item", itemId);
                    set.Parameters.AddWithValue("$number", number);
                    set.Parameters.AddWithValue("$weight", 40 + week % 40);
                    set.ExecuteNonQuery();
                    count++;
                }
            }
        }
        transaction.Commit();
        return count;
    }

    [Fact]
    public async Task Five_years_of_history_migrate_in_reasonable_time()
    {
        var root = ExtractV1();
        long sets;
        using (var c = Open(root))
        {
            var added = AddSyntheticHistory(c);
            Assert.Equal(26_000, added);
            sets = Count(c, """SELECT COUNT(*) FROM "WorkoutSessionSets" """);
        }

        var watch = Stopwatch.StartNew();
        await using var app = await TestApp.CreateAsync(root, enterProfile: false);
        watch.Stop();
        output.WriteLine($"AddProfiles em {sets} séries: {watch.Elapsed.TotalSeconds:0.00} s (cópia de segurança, migração e verificação).");

        using var check = Open(root);
        var main = (string)Scalar(check, """SELECT "Id" FROM "Profiles" """)!;
        Assert.Equal(sets, Count(check, $"""SELECT COUNT(*) FROM "WorkoutSessionSets" WHERE "ProfileId" = '{main}'"""));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), $"Migração lenta: {watch.Elapsed}.");
    }

    [Fact]
    public async Task Failed_upgrade_keeps_the_previous_copy_and_can_restore_it()
    {
        var root = ExtractV1();
        var orphan = Text(Guid.CreateVersion7());
        using (var c = Open(root))
        {
            // Série órfã (gravada sem chaves estrangeiras): o SQLite recusa copiá-la na reconstrução da tabela.
            Exec(c, "PRAGMA foreign_keys = OFF;");
            Exec(c, $"""
                INSERT INTO "WorkoutSessionSets" ("Id", "IsCompleted", "SessionExerciseId", "SetNumber", "SetType")
                VALUES ('{orphan}', 0, '{Text(Guid.NewGuid())}', 1, 3);
                """);
        }
        var clock = new FakeClock();
        await using var services = TestApp.BuildServices(root, clock);
        var initializer = services.GetRequiredService<DatabaseInitializer>();

        var ex = await Assert.ThrowsAsync<DatabaseUpgradeException>(() => initializer.InitializeAsync());
        Assert.NotNull(ex.InnerException);
        Assert.True(File.Exists(ex.BackupPath));
        var copies = Directory.GetFiles(Path.GetDirectoryName(ex.BackupPath!)!);

        // Abrir de novo não mexe no banco que falhou: mesma falha e nenhuma cópia nova (a cópia boa não é descartada).
        var again = await Assert.ThrowsAsync<DatabaseUpgradeException>(() => initializer.InitializeAsync());
        Assert.Equal(ex.BackupPath, again.BackupPath);
        Assert.Equal(ex.Message, again.Message);
        Assert.Equal(copies, Directory.GetFiles(Path.GetDirectoryName(ex.BackupPath!)!));

        await initializer.RestorePreMigrationBackupAsync(ex.BackupPath!);
        using (var c = Open(root))
        {
            Assert.Equal([InitialCreate], Rows(c, """SELECT "MigrationId" FROM "__EFMigrationsHistory" """).Select(r => (string)r["MigrationId"]!));
            Assert.Equal(0, Count(c, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'Profiles'"));
            Assert.Equal(1, Count(c, $"""SELECT COUNT(*) FROM "WorkoutSessionSets" WHERE "Id" = '{orphan}'"""));
        }
        Assert.Single(Directory.GetFiles(Path.Combine(root, "data"), "*.falhou")); // o banco que falhou fica para análise

        // Depois de restaurar, a abertura seguinte tenta atualizar a cópia de novo (aqui falha pela mesma série órfã).
        var retry = await Assert.ThrowsAsync<DatabaseUpgradeException>(() => initializer.InitializeAsync());
        Assert.NotNull(retry.InnerException);
        Assert.NotEqual(ex.BackupPath, retry.BackupPath);
        for (var i = 0; i < 3; i++)
        {
            await initializer.RestorePreMigrationBackupAsync(retry.BackupPath!);
            retry = await Assert.ThrowsAsync<DatabaseUpgradeException>(() => initializer.InitializeAsync());
        }
        Assert.Equal(2, Directory.GetFiles(Path.Combine(root, "data"), "*.falhou").Length); // só os 2 mais recentes
        SqliteConnection.ClearAllPools();
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task Version_1_database_without_the_settings_row_gets_the_defaults()
    {
        var root = ExtractV1();
        using (var c = Open(root))
            Exec(c, """DELETE FROM "UserSettings";""");

        await using (var app = await TestApp.CreateAsync(root)) // apaga a pasta ao terminar
        {
            Assert.Equal(GymTrack.Infrastructure.Backup.BackupService.MainProfileName, (await app.Get<ProfileService>().GetAsync(app.ProfileId))!.Name);
            var settings = await app.Get<SettingsService>().GetAsync();
            Assert.Equal(ThemePreference.Dark, settings.Theme);
            Assert.Equal(WeightUnit.Kg, settings.WeightUnit);
            Assert.Equal(90, settings.DefaultRestSeconds);
            var device = await app.Get<SettingsService>().GetDeviceAsync();
            Assert.Equal(app.ProfileId, device.ActiveProfileId);
            Assert.True(device.ShowProfilesIntro);
        }
    }

    [Fact]
    public async Task Down_migration_for_development_returns_the_active_profile_data_to_the_old_columns()
    {
        var root = ExtractV1();
        await using var app = await TestApp.CreateAsync(root);
        var main = app.ProfileId;
        var row = await app.ExerciseIdAsync("remada-curvada-barra");
        var squat = await app.ExerciseIdAsync("agachamento-livre");
        await app.Get<ExerciseService>().ToggleFavoriteAsync(row);
        await app.Get<SettingsService>().UpdateAsync(s => s.DefaultRestSeconds = 75);
        var guest = await app.CreateProfileAsync("Convidado");
        await app.SwitchToAsync(guest);
        await app.CreateProgramAsync("Do convidado", true, "A", "supino-reto-barra"); // outro programa ativo, em outro perfil
        await app.SwitchToAsync(main);

        await using (var db = app.CreateDb())
            await db.GetService<IMigrator>().MigrateAsync(InitialCreate);

        using (var c = Open(root))
        {
            Assert.Equal(0, Count(c, "SELECT COUNT(*) FROM sqlite_master WHERE name IN ('Profiles', 'ProfileSettings', 'ProfileExerciseStates')"));
            Assert.Equal(1L, Scalar(c, $"""SELECT "IsFavorite" FROM "Exercises" WHERE "Id" = '{Text(row)}'"""));
            Assert.Equal(75L, Scalar(c, """SELECT "DefaultRestSeconds" FROM "UserSettings" """));
            Assert.Equal(1, Count(c, """SELECT COUNT(*) FROM "TrainingPrograms" WHERE "Status" = 1""")); // índice global de novo
            Assert.Equal(3L, Scalar(c, $"""SELECT "Source" FROM "ExerciseMedia" WHERE "ExerciseId" = '{Text(squat)}' AND "IsPrimary" = 1"""));
            Assert.Empty(Rows(c, "PRAGMA foreign_key_check"));
        }

        await using (var db = app.CreateDb())
            await db.Database.MigrateAsync(); // e sobe de novo
        using (var c = Open(root))
            Assert.Equal(1, Count(c, """SELECT COUNT(*) FROM "Profiles" """));
    }
}
