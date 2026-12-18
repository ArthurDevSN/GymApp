using System;
using System.Globalization;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GymTrack.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Perfis locais (etapa 1): tabelas Profiles, ProfileSettings e ProfileExerciseStates; ProfileId nas 8 tabelas do
    /// treino; dono nos exercícios personalizados e nas imagens importadas. Tudo o que já existe vai para o
    /// "Perfil principal". Nada é apagado: as colunas pessoais antigas de Exercises e UserSettings continuam no banco
    /// (legado no modelo) até uma migração de limpeza aprovada à parte.
    /// </summary>
    public partial class AddProfiles
    {
        private const string MainProfileName = "Perfil principal";
        private const string EmptyGuid = "'00000000-0000-0000-0000-000000000000'";

        /// <summary>As 8 tabelas do treino que ganham ProfileId (pais antes dos filhos).</summary>
        private static readonly string[] TrainingTables =
        [
            "TrainingPrograms", "WorkoutTemplates", "WorkoutTemplateVersions", "WorkoutTemplateExercises",
            "WorkoutSessions", "WorkoutSessionExercises", "WorkoutSessionSets", "PersonalRecords"
        ];

        /// <summary>
        /// Passa os dados existentes para o Perfil principal (GUID v7 gerado ao aplicar a migração). Em instalação nova
        /// o banco ainda está vazio: nenhum perfil é criado e o app pede o primeiro.
        /// </summary>
        private static void MoveExistingDataToMainProfile(MigrationBuilder mb, Guid profileId, Guid settingsId, DateTime nowUtc)
        {
            var p = Literal(profileId);
            var now = Literal(nowUtc);
            var hasProfile = $"""EXISTS (SELECT 1 FROM "Profiles" WHERE "Id" = {p})""";

            // 1. Perfil principal, só em banco já usado (o seeder cria UserSettings e a biblioteca na primeira abertura).
            mb.Sql($"""
                INSERT INTO "Profiles" ("Id", "Name", "BiologicalSex", "Goal", "IsSample", "CreatedAt", "UpdatedAt", "LastUsedAt")
                SELECT {p}, '{MainProfileName}', 0, 0, 0, {now}, {now}, {now}
                WHERE EXISTS (SELECT 1 FROM "UserSettings") OR EXISTS (SELECT 1 FROM "Exercises")
                   OR EXISTS (SELECT 1 FROM "TrainingPrograms") OR EXISTS (SELECT 1 FROM "WorkoutSessions")
                   OR EXISTS (SELECT 1 FROM "PersonalRecords");
                """);

            // 2. Preferências pessoais copiadas de UserSettings (padrões do app, se a linha não existir).
            mb.Sql($"""
                INSERT INTO "ProfileSettings" ("Id", "ProfileId", "Theme", "WeightUnit", "DefaultRestSeconds", "AutoStartRestTimer",
                    "SoundEnabled", "VibrationEnabled", "NotificationsEnabled", "HapticsEnabled", "KeepScreenOn", "ShowRpe", "ShowRir",
                    "WeightIncrementKg", "FirstDayOfWeek", "UpdatedAt")
                SELECT {Literal(settingsId)}, p."Id", COALESCE(u."Theme", 1), COALESCE(u."WeightUnit", 1), COALESCE(u."DefaultRestSeconds", 90),
                    COALESCE(u."AutoStartRestTimer", 1), COALESCE(u."SoundEnabled", 1), COALESCE(u."VibrationEnabled", 1),
                    COALESCE(u."NotificationsEnabled", 1), COALESCE(u."HapticsEnabled", 1), COALESCE(u."KeepScreenOn", 1),
                    COALESCE(u."ShowRpe", 0), COALESCE(u."ShowRir", 0), COALESCE(u."WeightIncrementKg", 2.5),
                    COALESCE(u."FirstDayOfWeek", 1), COALESCE(u."UpdatedAt", {now})
                FROM "Profiles" AS p
                LEFT JOIN "UserSettings" AS u ON u."Id" = 1
                WHERE p."Id" = {p};
                """);

            // 3. Camada pessoal do catálogo: favorito, anotações, descanso, arquivado e a imagem importada escolhida
            //    (vira a preferida do Perfil principal; os outros perfis veem a imagem padrão).
            const string importedPrimary = """
                SELECT m."Id" FROM "ExerciseMedia" AS m
                WHERE m."ExerciseId" = e."Id" AND m."IsPrimary" = 1 AND m."Source" = 3
                ORDER BY m."CreatedAt" DESC, m."Id" DESC LIMIT 1
                """;
            mb.Sql($"""
                INSERT INTO "ProfileExerciseStates" ("Id", "ProfileId", "ExerciseId", "IsFavorite", "Notes", "DefaultRestSeconds",
                    "IsArchived", "PreferredMediaId", "UpdatedAt")
                SELECT {NewGuidSql}, {p}, e."Id", e."IsFavorite", e."Notes", e."DefaultRestSeconds", e."IsArchived",
                    ({importedPrimary}), e."UpdatedAt"
                FROM "Exercises" AS e
                WHERE {hasProfile}
                  AND (e."IsFavorite" = 1 OR e."Notes" IS NOT NULL OR e."DefaultRestSeconds" IS NOT NULL OR e."IsArchived" = 1
                       OR EXISTS ({importedPrimary}));
                """);

            // 4. ProfileId nas 8 tabelas do treino.
            foreach (var table in TrainingTables)
                mb.Sql($"""UPDATE "{table}" SET "ProfileId" = {p} WHERE "ProfileId" = {EmptyGuid} AND {hasProfile};""");

            // 5. Donos: exercícios personalizados, as mídias deles e as imagens importadas pelo usuário.
            mb.Sql($"""UPDATE "Exercises" SET "OwnerProfileId" = {p} WHERE "IsCustom" = 1 AND {hasProfile};""");
            mb.Sql($"""
                UPDATE "ExerciseMedia" SET "OwnerProfileId" = {p}
                WHERE ("Source" = 3 OR "ExerciseId" IN (SELECT "Id" FROM "Exercises" WHERE "IsCustom" = 1)) AND {hasProfile};
                """);

            // 6. Imagem padrão (compartilhada): a importada deixa de ser a principal e a da biblioteca volta a sê-lo
            //    (empacotada antes do placeholder; a mais recente).
            mb.Sql("""UPDATE "ExerciseMedia" SET "IsPrimary" = 0 WHERE "IsPrimary" = 1 AND "Source" = 3;""");
            mb.Sql("""
                UPDATE "ExerciseMedia" SET "IsPrimary" = 1
                WHERE "Id" IN (
                    SELECT (SELECT m."Id" FROM "ExerciseMedia" AS m
                            WHERE m."ExerciseId" = e."Id" AND m."Source" <> 3
                            ORDER BY CASE m."Source" WHEN 2 THEN 0 ELSE 1 END, m."CreatedAt" DESC, m."Id" DESC LIMIT 1)
                    FROM "Exercises" AS e
                    WHERE NOT EXISTS (SELECT 1 FROM "ExerciseMedia" AS x WHERE x."ExerciseId" = e."Id" AND x."IsPrimary" = 1));
                """);

            // 7. Dispositivo: abre direto no Perfil principal e mostra uma vez o aviso "Agora o GymTrack tem perfis".
            mb.Sql($"""
                INSERT INTO "UserSettings" ("Id", "Theme", "WeightUnit", "DefaultRestSeconds", "AutoStartRestTimer", "SoundEnabled",
                    "VibrationEnabled", "NotificationsEnabled", "HapticsEnabled", "KeepScreenOn", "ShowRpe", "ShowRir",
                    "WeightIncrementKg", "FirstDayOfWeek", "LibraryVersion", "LastBackupAt", "UpdatedAt",
                    "ActiveProfileId", "AskProfileOnStart", "ShowProfilesIntro")
                SELECT 1, 1, 1, 90, 1, 1, 1, 1, 1, 1, 0, 0, 2.5, 1, 0, NULL, {now}, NULL, 0, 0
                WHERE NOT EXISTS (SELECT 1 FROM "UserSettings") AND {hasProfile};
                """);
            mb.Sql($"""UPDATE "UserSettings" SET "ActiveProfileId" = {p}, "ShowProfilesIntro" = 1 WHERE {hasProfile};""");
        }

        /// <summary>
        /// Só para desenvolvimento: devolve às colunas antigas os dados do perfil ativo (ou do mais antigo) e deixa um
        /// único programa ativo no banco, como exigia o índice global. Dados dos outros perfis ficam misturados.
        /// </summary>
        private static void RestoreLegacyColumns(MigrationBuilder mb)
        {
            const string target = """
                COALESCE((SELECT u."ActiveProfileId" FROM "UserSettings" AS u
                          WHERE u."Id" = 1 AND u."ActiveProfileId" IN (SELECT "Id" FROM "Profiles")),
                         (SELECT "Id" FROM "Profiles" ORDER BY "IsSample", "CreatedAt" LIMIT 1))
                """;
            mb.Sql($"""
                UPDATE "UserSettings" SET
                    "Theme" = COALESCE((SELECT s."Theme" FROM "ProfileSettings" AS s WHERE s."ProfileId" = {target}), "Theme"),
                    "WeightUnit" = COALESCE((SELECT s."WeightUnit" FROM "ProfileSettings" AS s WHERE s."ProfileId" = {target}), "WeightUnit"),
                    "DefaultRestSeconds" = COALESCE((SELECT s."DefaultRestSeconds" FROM "ProfileSettings" AS s WHERE s."ProfileId" = {target}), "DefaultRestSeconds"),
                    "AutoStartRestTimer" = COALESCE((SELECT s."AutoStartRestTimer" FROM "ProfileSettings" AS s WHERE s."ProfileId" = {target}), "AutoStartRestTimer"),
                    "SoundEnabled" = COALESCE((SELECT s."SoundEnabled" FROM "ProfileSettings" AS s WHERE s."ProfileId" = {target}), "SoundEnabled"),
                    "VibrationEnabled" = COALESCE((SELECT s."VibrationEnabled" FROM "ProfileSettings" AS s WHERE s."ProfileId" = {target}), "VibrationEnabled"),
                    "NotificationsEnabled" = COALESCE((SELECT s."NotificationsEnabled" FROM "ProfileSettings" AS s WHERE s."ProfileId" = {target}), "NotificationsEnabled"),
                    "HapticsEnabled" = COALESCE((SELECT s."HapticsEnabled" FROM "ProfileSettings" AS s WHERE s."ProfileId" = {target}), "HapticsEnabled"),
                    "KeepScreenOn" = COALESCE((SELECT s."KeepScreenOn" FROM "ProfileSettings" AS s WHERE s."ProfileId" = {target}), "KeepScreenOn"),
                    "ShowRpe" = COALESCE((SELECT s."ShowRpe" FROM "ProfileSettings" AS s WHERE s."ProfileId" = {target}), "ShowRpe"),
                    "ShowRir" = COALESCE((SELECT s."ShowRir" FROM "ProfileSettings" AS s WHERE s."ProfileId" = {target}), "ShowRir"),
                    "WeightIncrementKg" = COALESCE((SELECT s."WeightIncrementKg" FROM "ProfileSettings" AS s WHERE s."ProfileId" = {target}), "WeightIncrementKg"),
                    "FirstDayOfWeek" = COALESCE((SELECT s."FirstDayOfWeek" FROM "ProfileSettings" AS s WHERE s."ProfileId" = {target}), "FirstDayOfWeek");
                """);
            mb.Sql($"""
                UPDATE "Exercises" SET
                    "IsFavorite" = COALESCE((SELECT s."IsFavorite" FROM "ProfileExerciseStates" AS s WHERE s."ExerciseId" = "Exercises"."Id" AND s."ProfileId" = {target}), 0),
                    "Notes" = (SELECT s."Notes" FROM "ProfileExerciseStates" AS s WHERE s."ExerciseId" = "Exercises"."Id" AND s."ProfileId" = {target}),
                    "DefaultRestSeconds" = (SELECT s."DefaultRestSeconds" FROM "ProfileExerciseStates" AS s WHERE s."ExerciseId" = "Exercises"."Id" AND s."ProfileId" = {target}),
                    "IsArchived" = COALESCE((SELECT s."IsArchived" FROM "ProfileExerciseStates" AS s WHERE s."ExerciseId" = "Exercises"."Id" AND s."ProfileId" = {target}), 0);
                """);
            mb.Sql($"""
                UPDATE "ExerciseMedia" SET "IsPrimary" = CASE WHEN "Id" IN (SELECT s."PreferredMediaId" FROM "ProfileExerciseStates" AS s
                                                                         WHERE s."ProfileId" = {target}) THEN 1 ELSE 0 END
                WHERE "ExerciseId" IN (SELECT s."ExerciseId" FROM "ProfileExerciseStates" AS s
                                       WHERE s."ProfileId" = {target} AND s."PreferredMediaId" IS NOT NULL);
                """);
            mb.Sql($"""
                UPDATE "TrainingPrograms" SET "Status" = 2
                WHERE "Status" = 1 AND "Id" <> (SELECT t."Id" FROM "TrainingPrograms" AS t WHERE t."Status" = 1
                                                ORDER BY t."ProfileId" = {target} DESC, t."UpdatedAt" DESC LIMIT 1);
                """);
        }

        /// <summary>GUID v4 aleatório em texto maiúsculo, o formato em que o EF Core grava Guid no SQLite.</summary>
        private const string NewGuidSql = """
            (hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)), 2) || '-'
             || substr('89AB', 1 + (random() & 3), 1) || substr(hex(randomblob(2)), 2) || '-' || hex(randomblob(6)))
            """;

        private static string Literal(Guid value) => "'" + value.ToString().ToUpperInvariant() + "'";

        private static string Literal(DateTime value) =>
            "'" + value.ToString(@"yyyy\-MM\-dd HH\:mm\:ss.FFFFFFF", CultureInfo.InvariantCulture) + "'";
    }
}
