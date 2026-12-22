using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GymTrack.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAdvancedTraining : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GroupNumber",
                table: "WorkoutTemplateExercises",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GroupNumber",
                table: "WorkoutSessionExercises",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReplacedExerciseId",
                table: "WorkoutSessionExercises",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReplacedExerciseName",
                table: "WorkoutSessionExercises",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AvailablePlatesKg",
                table: "ProfileSettings",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "BarWeightKg",
                table: "ProfileSettings",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WarmupRestSeconds",
                table: "ProfileSettings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WarmupScheme",
                table: "ProfileSettings",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TrainingCycles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    EndedOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    IsSample = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrainingCycles", x => x.Id);
                    table.CheckConstraint("CK_TrainingCycles_EndedOn", "\"EndedOn\" IS NULL OR \"EndedOn\" >= \"StartDate\"");
                    table.ForeignKey(
                        name: "FK_TrainingCycles_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TrainingCyclePhases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CycleId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Weeks = table.Column<int>(type: "INTEGER", nullable: false),
                    ProgramId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrainingCyclePhases", x => x.Id);
                    table.CheckConstraint("CK_TrainingCyclePhases_Kind", "\"Kind\" BETWEEN 1 AND 6");
                    table.CheckConstraint("CK_TrainingCyclePhases_Weeks", "\"Weeks\" BETWEEN 1 AND 26");
                    table.ForeignKey(
                        name: "FK_TrainingCyclePhases_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingCyclePhases_TrainingCycles_CycleId",
                        column: x => x.CycleId,
                        principalTable: "TrainingCycles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TrainingCyclePhases_TrainingPrograms_ProgramId",
                        column: x => x.ProgramId,
                        principalTable: "TrainingPrograms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCyclePhases_CycleId_SortOrder",
                table: "TrainingCyclePhases",
                columns: new[] { "CycleId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCyclePhases_ProfileId",
                table: "TrainingCyclePhases",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCyclePhases_ProgramId",
                table: "TrainingCyclePhases",
                column: "ProgramId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCycles_IsSample",
                table: "TrainingCycles",
                column: "IsSample");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCycles_ProfileId_StartDate",
                table: "TrainingCycles",
                columns: new[] { "ProfileId", "StartDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TrainingCyclePhases");

            migrationBuilder.DropTable(
                name: "TrainingCycles");

            migrationBuilder.DropColumn(
                name: "GroupNumber",
                table: "WorkoutTemplateExercises");

            migrationBuilder.DropColumn(
                name: "GroupNumber",
                table: "WorkoutSessionExercises");

            migrationBuilder.DropColumn(
                name: "ReplacedExerciseId",
                table: "WorkoutSessionExercises");

            migrationBuilder.DropColumn(
                name: "ReplacedExerciseName",
                table: "WorkoutSessionExercises");

            migrationBuilder.DropColumn(
                name: "AvailablePlatesKg",
                table: "ProfileSettings");

            migrationBuilder.DropColumn(
                name: "BarWeightKg",
                table: "ProfileSettings");

            migrationBuilder.DropColumn(
                name: "WarmupRestSeconds",
                table: "ProfileSettings");

            migrationBuilder.DropColumn(
                name: "WarmupScheme",
                table: "ProfileSettings");
        }
    }
}
