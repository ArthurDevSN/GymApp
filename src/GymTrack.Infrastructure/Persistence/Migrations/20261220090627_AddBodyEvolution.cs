using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GymTrack.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBodyEvolution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_BodyMeasurements_HasValue",
                table: "BodyMeasurements");

            migrationBuilder.AddColumn<double>(
                name: "FatMassKg",
                table: "BodyMeasurements",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "LeanMassKg",
                table: "BodyMeasurements",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "MuscleMassKg",
                table: "BodyMeasurements",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "BodyMeasurements",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BodyCircumferences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MeasuredOn = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Site = table.Column<int>(type: "INTEGER", nullable: false),
                    ValueCm = table.Column<double>(type: "REAL", nullable: false),
                    Source = table.Column<int>(type: "INTEGER", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Origin = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    IsSample = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BodyCircumferences", x => x.Id);
                    table.CheckConstraint("CK_BodyCircumferences_Site", "\"Site\" BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_BodyCircumferences_Source", "\"Source\" IN (1, 2, 3, 4, 5)");
                    table.CheckConstraint("CK_BodyCircumferences_Value", "\"ValueCm\" > 0 AND \"ValueCm\" <= 400");
                    table.ForeignKey(
                        name: "FK_BodyCircumferences_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProgressPhotos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TakenOn = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Category = table.Column<int>(type: "INTEGER", nullable: false),
                    FilePath = table.Column<string>(type: "TEXT", maxLength: 400, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProgressPhotos", x => x.Id);
                    table.CheckConstraint("CK_ProgressPhotos_Category", "\"Category\" IN (1, 2, 3)");
                    table.ForeignKey(
                        name: "FK_ProgressPhotos_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_BodyMeasurements_FatMass",
                table: "BodyMeasurements",
                sql: "\"FatMassKg\" IS NULL OR (\"FatMassKg\" > 0 AND \"FatMassKg\" <= 1000)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BodyMeasurements_HasValue",
                table: "BodyMeasurements",
                sql: "\"WeightKg\" IS NOT NULL OR \"BodyFatPercent\" IS NOT NULL OR \"LeanMassKg\" IS NOT NULL OR \"FatMassKg\" IS NOT NULL OR \"MuscleMassKg\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BodyMeasurements_LeanMass",
                table: "BodyMeasurements",
                sql: "\"LeanMassKg\" IS NULL OR (\"LeanMassKg\" > 0 AND \"LeanMassKg\" <= 1000)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BodyMeasurements_MuscleMass",
                table: "BodyMeasurements",
                sql: "\"MuscleMassKg\" IS NULL OR (\"MuscleMassKg\" > 0 AND \"MuscleMassKg\" <= 1000)");

            migrationBuilder.CreateIndex(
                name: "IX_BodyCircumferences_IsSample",
                table: "BodyCircumferences",
                column: "IsSample");

            migrationBuilder.CreateIndex(
                name: "IX_BodyCircumferences_ProfileId_MeasuredOn_Site",
                table: "BodyCircumferences",
                columns: new[] { "ProfileId", "MeasuredOn", "Site" },
                unique: true,
                filter: "\"Source\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_BodyCircumferences_ProfileId_Source_ExternalId",
                table: "BodyCircumferences",
                columns: new[] { "ProfileId", "Source", "ExternalId" },
                unique: true,
                filter: "\"ExternalId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProgressPhotos_ProfileId_TakenOn",
                table: "ProgressPhotos",
                columns: new[] { "ProfileId", "TakenOn" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BodyCircumferences");

            migrationBuilder.DropTable(
                name: "ProgressPhotos");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BodyMeasurements_FatMass",
                table: "BodyMeasurements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BodyMeasurements_HasValue",
                table: "BodyMeasurements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BodyMeasurements_LeanMass",
                table: "BodyMeasurements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BodyMeasurements_MuscleMass",
                table: "BodyMeasurements");

            migrationBuilder.DropColumn(
                name: "FatMassKg",
                table: "BodyMeasurements");

            migrationBuilder.DropColumn(
                name: "LeanMassKg",
                table: "BodyMeasurements");

            migrationBuilder.DropColumn(
                name: "MuscleMassKg",
                table: "BodyMeasurements");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "BodyMeasurements");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BodyMeasurements_HasValue",
                table: "BodyMeasurements",
                sql: "\"WeightKg\" IS NOT NULL OR \"BodyFatPercent\" IS NOT NULL");
        }
    }
}
