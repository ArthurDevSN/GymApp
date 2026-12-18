using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GymTrack.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WorkoutSessions_SessionDate",
                table: "WorkoutSessions");

            migrationBuilder.DropIndex(
                name: "IX_WorkoutSessions_Status_StartedAt",
                table: "WorkoutSessions");

            migrationBuilder.DropIndex(
                name: "UX_TrainingPrograms_SingleActive",
                table: "TrainingPrograms");

            migrationBuilder.DropIndex(
                name: "IX_PersonalRecords_ExerciseId_RecordType",
                table: "PersonalRecords");

            migrationBuilder.DropIndex(
                name: "IX_PersonalRecords_SessionDate",
                table: "PersonalRecords");

            migrationBuilder.AddColumn<Guid>(
                name: "ProfileId",
                table: "WorkoutTemplateVersions",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "ProfileId",
                table: "WorkoutTemplates",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "ProfileId",
                table: "WorkoutTemplateExercises",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "ProfileId",
                table: "WorkoutSessionSets",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "ProfileId",
                table: "WorkoutSessions",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "ProfileId",
                table: "WorkoutSessionExercises",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "ActiveProfileId",
                table: "UserSettings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AskProfileOnStart",
                table: "UserSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ShowProfilesIntro",
                table: "UserSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "ProfileId",
                table: "TrainingPrograms",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "ProfileId",
                table: "PersonalRecords",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerProfileId",
                table: "Exercises",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerProfileId",
                table: "ExerciseMedia",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Profiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    PhotoPath = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                    BirthDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    BiologicalSex = table.Column<int>(type: "INTEGER", nullable: false),
                    HeightCm = table.Column<double>(type: "REAL", nullable: true),
                    Goal = table.Column<int>(type: "INTEGER", nullable: false),
                    PinHash = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    RecoveryCodeHash = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    IsSample = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastUsedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Profiles", x => x.Id);
                    table.CheckConstraint("CK_Profiles_Height", "\"HeightCm\" IS NULL OR \"HeightCm\" BETWEEN 50 AND 260");
                });

            migrationBuilder.CreateTable(
                name: "ProfileExerciseStates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ExerciseId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IsFavorite = table.Column<bool>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    DefaultRestSeconds = table.Column<int>(type: "INTEGER", nullable: true),
                    IsArchived = table.Column<bool>(type: "INTEGER", nullable: false),
                    PreferredMediaId = table.Column<Guid>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfileExerciseStates", x => x.Id);
                    table.CheckConstraint("CK_ProfileExerciseStates_DefaultRest", "\"DefaultRestSeconds\" IS NULL OR \"DefaultRestSeconds\" BETWEEN 0 AND 1800");
                    table.ForeignKey(
                        name: "FK_ProfileExerciseStates_ExerciseMedia_PreferredMediaId",
                        column: x => x.PreferredMediaId,
                        principalTable: "ExerciseMedia",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ProfileExerciseStates_Exercises_ExerciseId",
                        column: x => x.ExerciseId,
                        principalTable: "Exercises",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProfileExerciseStates_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProfileSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Theme = table.Column<int>(type: "INTEGER", nullable: false),
                    WeightUnit = table.Column<int>(type: "INTEGER", nullable: false),
                    DefaultRestSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                    AutoStartRestTimer = table.Column<bool>(type: "INTEGER", nullable: false),
                    SoundEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    VibrationEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    NotificationsEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    HapticsEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    KeepScreenOn = table.Column<bool>(type: "INTEGER", nullable: false),
                    ShowRpe = table.Column<bool>(type: "INTEGER", nullable: false),
                    ShowRir = table.Column<bool>(type: "INTEGER", nullable: false),
                    WeightIncrementKg = table.Column<double>(type: "REAL", nullable: false),
                    FirstDayOfWeek = table.Column<int>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfileSettings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProfileSettings_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkoutTemplateVersions_ProfileId",
                table: "WorkoutTemplateVersions",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkoutTemplates_ProfileId",
                table: "WorkoutTemplates",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkoutTemplateExercises_ProfileId",
                table: "WorkoutTemplateExercises",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkoutSessionSets_ProfileId",
                table: "WorkoutSessionSets",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkoutSessions_ProfileId_SessionDate",
                table: "WorkoutSessions",
                columns: new[] { "ProfileId", "SessionDate" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkoutSessions_ProfileId_Status_StartedAt",
                table: "WorkoutSessions",
                columns: new[] { "ProfileId", "Status", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkoutSessionExercises_ProfileId",
                table: "WorkoutSessionExercises",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingPrograms_ProfileId",
                table: "TrainingPrograms",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "UX_TrainingPrograms_SingleActive",
                table: "TrainingPrograms",
                columns: new[] { "ProfileId", "Status" },
                unique: true,
                filter: "\"Status\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_PersonalRecords_ExerciseId",
                table: "PersonalRecords",
                column: "ExerciseId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonalRecords_ProfileId_ExerciseId_RecordType",
                table: "PersonalRecords",
                columns: new[] { "ProfileId", "ExerciseId", "RecordType" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonalRecords_ProfileId_SessionDate",
                table: "PersonalRecords",
                columns: new[] { "ProfileId", "SessionDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Exercises_OwnerProfileId",
                table: "Exercises",
                column: "OwnerProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_ExerciseMedia_OwnerProfileId",
                table: "ExerciseMedia",
                column: "OwnerProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileExerciseStates_ExerciseId",
                table: "ProfileExerciseStates",
                column: "ExerciseId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileExerciseStates_PreferredMediaId",
                table: "ProfileExerciseStates",
                column: "PreferredMediaId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileExerciseStates_ProfileId_ExerciseId",
                table: "ProfileExerciseStates",
                columns: new[] { "ProfileId", "ExerciseId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProfileSettings_ProfileId",
                table: "ProfileSettings",
                column: "ProfileId",
                unique: true);

            // Os dados mudam antes das chaves estrangeiras: o SQLite copia as linhas para as tabelas reconstruídas com as
            // chaves já ativas, então cada ProfileId precisa apontar para um perfil existente nesse momento.
            // (Código dos passos em 20261218191126_AddProfiles.Data.cs.)
            MoveExistingDataToMainProfile(migrationBuilder, Guid.CreateVersion7(), Guid.CreateVersion7(), DateTime.UtcNow);

            migrationBuilder.AddForeignKey(
                name: "FK_ExerciseMedia_Profiles_OwnerProfileId",
                table: "ExerciseMedia",
                column: "OwnerProfileId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Exercises_Profiles_OwnerProfileId",
                table: "Exercises",
                column: "OwnerProfileId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonalRecords_Profiles_ProfileId",
                table: "PersonalRecords",
                column: "ProfileId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TrainingPrograms_Profiles_ProfileId",
                table: "TrainingPrograms",
                column: "ProfileId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkoutSessionExercises_Profiles_ProfileId",
                table: "WorkoutSessionExercises",
                column: "ProfileId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkoutSessions_Profiles_ProfileId",
                table: "WorkoutSessions",
                column: "ProfileId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkoutSessionSets_Profiles_ProfileId",
                table: "WorkoutSessionSets",
                column: "ProfileId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkoutTemplateExercises_Profiles_ProfileId",
                table: "WorkoutTemplateExercises",
                column: "ProfileId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkoutTemplates_Profiles_ProfileId",
                table: "WorkoutTemplates",
                column: "ProfileId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkoutTemplateVersions_Profiles_ProfileId",
                table: "WorkoutTemplateVersions",
                column: "ProfileId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            RestoreLegacyColumns(migrationBuilder);

            migrationBuilder.DropForeignKey(
                name: "FK_ExerciseMedia_Profiles_OwnerProfileId",
                table: "ExerciseMedia");

            migrationBuilder.DropForeignKey(
                name: "FK_Exercises_Profiles_OwnerProfileId",
                table: "Exercises");

            migrationBuilder.DropForeignKey(
                name: "FK_PersonalRecords_Profiles_ProfileId",
                table: "PersonalRecords");

            migrationBuilder.DropForeignKey(
                name: "FK_TrainingPrograms_Profiles_ProfileId",
                table: "TrainingPrograms");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkoutSessionExercises_Profiles_ProfileId",
                table: "WorkoutSessionExercises");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkoutSessions_Profiles_ProfileId",
                table: "WorkoutSessions");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkoutSessionSets_Profiles_ProfileId",
                table: "WorkoutSessionSets");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkoutTemplateExercises_Profiles_ProfileId",
                table: "WorkoutTemplateExercises");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkoutTemplates_Profiles_ProfileId",
                table: "WorkoutTemplates");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkoutTemplateVersions_Profiles_ProfileId",
                table: "WorkoutTemplateVersions");

            migrationBuilder.DropTable(
                name: "ProfileExerciseStates");

            migrationBuilder.DropTable(
                name: "ProfileSettings");

            // O SQLite só tira as chaves estrangeiras ao reconstruir as tabelas, no fim do Down; até lá as linhas ainda
            // apontam para Profiles e, com as chaves ativas, o DROP TABLE seria recusado. A reconstrução religa as chaves.
            migrationBuilder.Sql("PRAGMA foreign_keys = 0;", suppressTransaction: true);

            migrationBuilder.DropTable(
                name: "Profiles");

            migrationBuilder.DropIndex(
                name: "IX_WorkoutTemplateVersions_ProfileId",
                table: "WorkoutTemplateVersions");

            migrationBuilder.DropIndex(
                name: "IX_WorkoutTemplates_ProfileId",
                table: "WorkoutTemplates");

            migrationBuilder.DropIndex(
                name: "IX_WorkoutTemplateExercises_ProfileId",
                table: "WorkoutTemplateExercises");

            migrationBuilder.DropIndex(
                name: "IX_WorkoutSessionSets_ProfileId",
                table: "WorkoutSessionSets");

            migrationBuilder.DropIndex(
                name: "IX_WorkoutSessions_ProfileId_SessionDate",
                table: "WorkoutSessions");

            migrationBuilder.DropIndex(
                name: "IX_WorkoutSessions_ProfileId_Status_StartedAt",
                table: "WorkoutSessions");

            migrationBuilder.DropIndex(
                name: "IX_WorkoutSessionExercises_ProfileId",
                table: "WorkoutSessionExercises");

            migrationBuilder.DropIndex(
                name: "IX_TrainingPrograms_ProfileId",
                table: "TrainingPrograms");

            migrationBuilder.DropIndex(
                name: "UX_TrainingPrograms_SingleActive",
                table: "TrainingPrograms");

            migrationBuilder.DropIndex(
                name: "IX_PersonalRecords_ExerciseId",
                table: "PersonalRecords");

            migrationBuilder.DropIndex(
                name: "IX_PersonalRecords_ProfileId_ExerciseId_RecordType",
                table: "PersonalRecords");

            migrationBuilder.DropIndex(
                name: "IX_PersonalRecords_ProfileId_SessionDate",
                table: "PersonalRecords");

            migrationBuilder.DropIndex(
                name: "IX_Exercises_OwnerProfileId",
                table: "Exercises");

            migrationBuilder.DropIndex(
                name: "IX_ExerciseMedia_OwnerProfileId",
                table: "ExerciseMedia");

            migrationBuilder.DropColumn(
                name: "ProfileId",
                table: "WorkoutTemplateVersions");

            migrationBuilder.DropColumn(
                name: "ProfileId",
                table: "WorkoutTemplates");

            migrationBuilder.DropColumn(
                name: "ProfileId",
                table: "WorkoutTemplateExercises");

            migrationBuilder.DropColumn(
                name: "ProfileId",
                table: "WorkoutSessionSets");

            migrationBuilder.DropColumn(
                name: "ProfileId",
                table: "WorkoutSessions");

            migrationBuilder.DropColumn(
                name: "ProfileId",
                table: "WorkoutSessionExercises");

            migrationBuilder.DropColumn(
                name: "ActiveProfileId",
                table: "UserSettings");

            migrationBuilder.DropColumn(
                name: "AskProfileOnStart",
                table: "UserSettings");

            migrationBuilder.DropColumn(
                name: "ShowProfilesIntro",
                table: "UserSettings");

            migrationBuilder.DropColumn(
                name: "ProfileId",
                table: "TrainingPrograms");

            migrationBuilder.DropColumn(
                name: "ProfileId",
                table: "PersonalRecords");

            migrationBuilder.DropColumn(
                name: "OwnerProfileId",
                table: "Exercises");

            migrationBuilder.DropColumn(
                name: "OwnerProfileId",
                table: "ExerciseMedia");

            migrationBuilder.CreateIndex(
                name: "IX_WorkoutSessions_SessionDate",
                table: "WorkoutSessions",
                column: "SessionDate");

            migrationBuilder.CreateIndex(
                name: "IX_WorkoutSessions_Status_StartedAt",
                table: "WorkoutSessions",
                columns: new[] { "Status", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_TrainingPrograms_SingleActive",
                table: "TrainingPrograms",
                column: "Status",
                unique: true,
                filter: "\"Status\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_PersonalRecords_ExerciseId_RecordType",
                table: "PersonalRecords",
                columns: new[] { "ExerciseId", "RecordType" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonalRecords_SessionDate",
                table: "PersonalRecords",
                column: "SessionDate");
        }
    }
}
