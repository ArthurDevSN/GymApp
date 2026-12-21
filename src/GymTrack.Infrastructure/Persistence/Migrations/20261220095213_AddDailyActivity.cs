using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GymTrack.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDailyActivity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ActivitySessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    DistanceMeters = table.Column<double>(type: "REAL", nullable: true),
                    ActiveEnergyKcal = table.Column<double>(type: "REAL", nullable: true),
                    Steps = table.Column<int>(type: "INTEGER", nullable: true),
                    AverageHeartRate = table.Column<int>(type: "INTEGER", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Source = table.Column<int>(type: "INTEGER", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Origin = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    IsSample = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActivitySessions", x => x.Id);
                    table.CheckConstraint("CK_ActivitySessions_Distance", "\"DistanceMeters\" IS NULL OR \"DistanceMeters\" BETWEEN 0 AND 1000000");
                    table.CheckConstraint("CK_ActivitySessions_Energy", "\"ActiveEnergyKcal\" IS NULL OR \"ActiveEnergyKcal\" BETWEEN 0 AND 20000");
                    table.CheckConstraint("CK_ActivitySessions_HeartRate", "\"AverageHeartRate\" IS NULL OR \"AverageHeartRate\" BETWEEN 20 AND 250");
                    table.CheckConstraint("CK_ActivitySessions_Kind", "\"Kind\" BETWEEN 1 AND 16 OR \"Kind\" = 99");
                    table.CheckConstraint("CK_ActivitySessions_Period", "\"EndedAt\" >= \"StartedAt\"");
                    table.CheckConstraint("CK_ActivitySessions_Source", "\"Source\" IN (1, 2, 3, 4, 5)");
                    table.CheckConstraint("CK_ActivitySessions_Steps", "\"Steps\" IS NULL OR \"Steps\" BETWEEN 0 AND 200000");
                    table.ForeignKey(
                        name: "FK_ActivitySessions_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DailyHealthValues",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Metric = table.Column<int>(type: "INTEGER", nullable: false),
                    Source = table.Column<int>(type: "INTEGER", nullable: false),
                    Value = table.Column<double>(type: "REAL", nullable: false),
                    Origin = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    IsSample = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyHealthValues", x => x.Id);
                    table.CheckConstraint("CK_DailyHealthValues_Metric", "\"Metric\" BETWEEN 1 AND 5");
                    table.CheckConstraint("CK_DailyHealthValues_Source", "\"Source\" IN (1, 2, 3, 4, 5)");
                    table.CheckConstraint("CK_DailyHealthValues_Value", "\"Value\" >= 0 AND \"Value\" <= 500000");
                    table.ForeignKey(
                        name: "FK_DailyHealthValues_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "HealthConnections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Provider = table.Column<int>(type: "INTEGER", nullable: false),
                    DeviceInstallationId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Categories = table.Column<int>(type: "INTEGER", nullable: false),
                    ConnectedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastSyncAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastSuccessAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    HistoryFrom = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    HistoryImportedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HealthConnections", x => x.Id);
                    table.CheckConstraint("CK_HealthConnections_Provider", "\"Provider\" IN (3, 4)");
                    table.ForeignKey(
                        name: "FK_HealthConnections_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ImportBatches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Source = table.Column<int>(type: "INTEGER", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    FromDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    ToDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Added = table.Column<int>(type: "INTEGER", nullable: false),
                    Updated = table.Column<int>(type: "INTEGER", nullable: false),
                    Removed = table.Column<int>(type: "INTEGER", nullable: false),
                    Skipped = table.Column<int>(type: "INTEGER", nullable: false),
                    Origin = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Message = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportBatches", x => x.Id);
                    table.CheckConstraint("CK_ImportBatches_Kind", "\"Kind\" BETWEEN 1 AND 3");
                    table.CheckConstraint("CK_ImportBatches_Source", "\"Source\" IN (1, 2, 3, 4, 5)");
                    table.CheckConstraint("CK_ImportBatches_Status", "\"Status\" BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_ImportBatches_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ActivitySessions_IsSample",
                table: "ActivitySessions",
                column: "IsSample");

            migrationBuilder.CreateIndex(
                name: "IX_ActivitySessions_ProfileId_Date",
                table: "ActivitySessions",
                columns: new[] { "ProfileId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_ActivitySessions_ProfileId_Source_ExternalId",
                table: "ActivitySessions",
                columns: new[] { "ProfileId", "Source", "ExternalId" },
                unique: true,
                filter: "\"ExternalId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DailyHealthValues_IsSample",
                table: "DailyHealthValues",
                column: "IsSample");

            migrationBuilder.CreateIndex(
                name: "IX_DailyHealthValues_ProfileId_Date_Metric_Source",
                table: "DailyHealthValues",
                columns: new[] { "ProfileId", "Date", "Metric", "Source" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HealthConnections_ProfileId_Provider",
                table: "HealthConnections",
                columns: new[] { "ProfileId", "Provider" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HealthConnections_Provider_DeviceInstallationId",
                table: "HealthConnections",
                columns: new[] { "Provider", "DeviceInstallationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportBatches_ProfileId_StartedAt",
                table: "ImportBatches",
                columns: new[] { "ProfileId", "StartedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ActivitySessions");

            migrationBuilder.DropTable(
                name: "DailyHealthValues");

            migrationBuilder.DropTable(
                name: "HealthConnections");

            migrationBuilder.DropTable(
                name: "ImportBatches");
        }
    }
}
