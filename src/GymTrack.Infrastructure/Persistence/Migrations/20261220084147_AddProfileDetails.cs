using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GymTrack.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProfileDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DailyCalorieGoalKcal",
                table: "ProfileSettings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DailyCarbsGoalG",
                table: "ProfileSettings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DailyFatGoalG",
                table: "ProfileSettings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DailyFiberGoalG",
                table: "ProfileSettings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DailyProteinGoalG",
                table: "ProfileSettings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DailyStepGoal",
                table: "ProfileSettings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DailyWaterGoalMl",
                table: "ProfileSettings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExperienceLevel",
                table: "Profiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DailyCalorieGoalKcal",
                table: "ProfileSettings");

            migrationBuilder.DropColumn(
                name: "DailyCarbsGoalG",
                table: "ProfileSettings");

            migrationBuilder.DropColumn(
                name: "DailyFatGoalG",
                table: "ProfileSettings");

            migrationBuilder.DropColumn(
                name: "DailyFiberGoalG",
                table: "ProfileSettings");

            migrationBuilder.DropColumn(
                name: "DailyProteinGoalG",
                table: "ProfileSettings");

            migrationBuilder.DropColumn(
                name: "DailyStepGoal",
                table: "ProfileSettings");

            migrationBuilder.DropColumn(
                name: "DailyWaterGoalMl",
                table: "ProfileSettings");

            migrationBuilder.DropColumn(
                name: "ExperienceLevel",
                table: "Profiles");
        }
    }
}
