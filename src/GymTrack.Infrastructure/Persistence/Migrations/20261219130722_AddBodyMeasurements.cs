using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GymTrack.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBodyMeasurements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BodyMeasurements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MeasuredAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    MeasuredOn = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    WeightKg = table.Column<double>(type: "REAL", nullable: true),
                    BodyFatPercent = table.Column<double>(type: "REAL", nullable: true),
                    Source = table.Column<int>(type: "INTEGER", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Origin = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    IsSample = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BodyMeasurements", x => x.Id);
                    table.CheckConstraint("CK_BodyMeasurements_BodyFat", "\"BodyFatPercent\" IS NULL OR \"BodyFatPercent\" BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_BodyMeasurements_HasValue", "\"WeightKg\" IS NOT NULL OR \"BodyFatPercent\" IS NOT NULL");
                    table.CheckConstraint("CK_BodyMeasurements_Source", "\"Source\" IN (1, 2, 3, 4, 5)");
                    table.CheckConstraint("CK_BodyMeasurements_Weight", "\"WeightKg\" IS NULL OR (\"WeightKg\" > 0 AND \"WeightKg\" <= 1000)");
                    table.ForeignKey(
                        name: "FK_BodyMeasurements_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BodyMeasurements_IsSample",
                table: "BodyMeasurements",
                column: "IsSample");

            migrationBuilder.CreateIndex(
                name: "IX_BodyMeasurements_ProfileId_MeasuredOn",
                table: "BodyMeasurements",
                columns: new[] { "ProfileId", "MeasuredOn" });

            migrationBuilder.CreateIndex(
                name: "IX_BodyMeasurements_ProfileId_Source_ExternalId",
                table: "BodyMeasurements",
                columns: new[] { "ProfileId", "Source", "ExternalId" },
                unique: true,
                filter: "\"ExternalId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BodyMeasurements");
        }
    }
}
