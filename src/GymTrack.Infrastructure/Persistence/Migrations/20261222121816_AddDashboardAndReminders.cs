using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GymTrack.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDashboardAndReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DashboardCards",
                table: "ProfileSettings",
                type: "TEXT",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DashboardIndicators",
                table: "ProfileSettings",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Reminders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Meal = table.Column<int>(type: "INTEGER", nullable: true),
                    IsEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    TimeMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                    Days = table.Column<int>(type: "INTEGER", nullable: false),
                    IntervalMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                    EndTimeMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reminders", x => x.Id);
                    table.CheckConstraint("CK_Reminders_Days", "\"Days\" BETWEEN 1 AND 127");
                    table.CheckConstraint("CK_Reminders_Kind", "\"Kind\" BETWEEN 1 AND 5");
                    table.CheckConstraint("CK_Reminders_Meal", "(\"Kind\" = 4) = (\"Meal\" IS NOT NULL)");
                    table.CheckConstraint("CK_Reminders_Time", "\"TimeMinutes\" BETWEEN 0 AND 1439");
                    table.CheckConstraint("CK_Reminders_Water", "(\"Kind\" = 2 AND \"IntervalMinutes\" BETWEEN 120 AND 240 AND \"EndTimeMinutes\" BETWEEN \"TimeMinutes\" AND 1439) OR (\"Kind\" <> 2 AND \"IntervalMinutes\" IS NULL AND \"EndTimeMinutes\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_Reminders_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Reminders_ProfileId_Kind",
                table: "Reminders",
                columns: new[] { "ProfileId", "Kind" },
                unique: true,
                filter: "\"Meal\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Reminders_ProfileId_Meal",
                table: "Reminders",
                columns: new[] { "ProfileId", "Meal" },
                unique: true,
                filter: "\"Meal\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Reminders");

            migrationBuilder.DropColumn(
                name: "DashboardCards",
                table: "ProfileSettings");

            migrationBuilder.DropColumn(
                name: "DashboardIndicators",
                table: "ProfileSettings");
        }
    }
}
