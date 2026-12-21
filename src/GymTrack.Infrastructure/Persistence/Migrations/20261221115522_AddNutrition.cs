using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GymTrack.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNutrition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FavoriteMeals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Meal = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FavoriteMeals", x => x.Id);
                    table.CheckConstraint("CK_FavoriteMeals_Meal", "\"Meal\" BETWEEN 1 AND 8");
                    table.ForeignKey(
                        name: "FK_FavoriteMeals_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Foods",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Category = table.Column<int>(type: "INTEGER", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    SeedKey = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                    OwnerProfileId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Unit = table.Column<int>(type: "INTEGER", nullable: false),
                    ReferenceAmount = table.Column<double>(type: "REAL", nullable: false),
                    EnergyKcal = table.Column<double>(type: "REAL", nullable: false),
                    ProteinG = table.Column<double>(type: "REAL", nullable: true),
                    CarbsG = table.Column<double>(type: "REAL", nullable: true),
                    FatG = table.Column<double>(type: "REAL", nullable: true),
                    FiberG = table.Column<double>(type: "REAL", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Foods", x => x.Id);
                    table.CheckConstraint("CK_Foods_Category", "\"Category\" BETWEEN 1 AND 16 OR \"Category\" = 99");
                    table.CheckConstraint("CK_Foods_Energy", "\"EnergyKcal\" BETWEEN 0 AND 20000");
                    table.CheckConstraint("CK_Foods_Nutrients", "(\"ProteinG\" IS NULL OR \"ProteinG\" BETWEEN 0 AND 5000) AND (\"CarbsG\" IS NULL OR \"CarbsG\" BETWEEN 0 AND 5000) AND (\"FatG\" IS NULL OR \"FatG\" BETWEEN 0 AND 5000) AND (\"FiberG\" IS NULL OR \"FiberG\" BETWEEN 0 AND 5000)");
                    table.CheckConstraint("CK_Foods_Origin", "(\"OwnerProfileId\" IS NULL) <> (\"SeedKey\" IS NULL)");
                    table.CheckConstraint("CK_Foods_Reference", "\"ReferenceAmount\" > 0 AND \"ReferenceAmount\" <= 5000");
                    table.CheckConstraint("CK_Foods_Unit", "\"Unit\" BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_Foods_Profiles_OwnerProfileId",
                        column: x => x.OwnerProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WaterEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    LoggedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    AmountMl = table.Column<int>(type: "INTEGER", nullable: false),
                    IsSample = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WaterEntries", x => x.Id);
                    table.CheckConstraint("CK_WaterEntries_Amount", "\"AmountMl\" BETWEEN 10 AND 5000");
                    table.ForeignKey(
                        name: "FK_WaterEntries_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FavoriteMealItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    FavoriteMealId = table.Column<Guid>(type: "TEXT", nullable: false),
                    FoodId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Quantity = table.Column<double>(type: "REAL", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FavoriteMealItems", x => x.Id);
                    table.CheckConstraint("CK_FavoriteMealItems_Quantity", "\"Quantity\" > 0 AND \"Quantity\" <= 5000");
                    table.ForeignKey(
                        name: "FK_FavoriteMealItems_FavoriteMeals_FavoriteMealId",
                        column: x => x.FavoriteMealId,
                        principalTable: "FavoriteMeals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FavoriteMealItems_Foods_FoodId",
                        column: x => x.FoodId,
                        principalTable: "Foods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FavoriteMealItems_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FoodEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Meal = table.Column<int>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    FoodId = table.Column<Guid>(type: "TEXT", nullable: false),
                    FoodName = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Unit = table.Column<int>(type: "INTEGER", nullable: false),
                    ReferenceAmount = table.Column<double>(type: "REAL", nullable: false),
                    ReferenceEnergyKcal = table.Column<double>(type: "REAL", nullable: false),
                    ReferenceProteinG = table.Column<double>(type: "REAL", nullable: true),
                    ReferenceCarbsG = table.Column<double>(type: "REAL", nullable: true),
                    ReferenceFatG = table.Column<double>(type: "REAL", nullable: true),
                    ReferenceFiberG = table.Column<double>(type: "REAL", nullable: true),
                    Quantity = table.Column<double>(type: "REAL", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodEntries", x => x.Id);
                    table.CheckConstraint("CK_FoodEntries_Energy", "\"ReferenceEnergyKcal\" BETWEEN 0 AND 20000");
                    table.CheckConstraint("CK_FoodEntries_Meal", "\"Meal\" BETWEEN 1 AND 8");
                    table.CheckConstraint("CK_FoodEntries_Nutrients", "(\"ReferenceProteinG\" IS NULL OR \"ReferenceProteinG\" BETWEEN 0 AND 5000) AND (\"ReferenceCarbsG\" IS NULL OR \"ReferenceCarbsG\" BETWEEN 0 AND 5000) AND (\"ReferenceFatG\" IS NULL OR \"ReferenceFatG\" BETWEEN 0 AND 5000) AND (\"ReferenceFiberG\" IS NULL OR \"ReferenceFiberG\" BETWEEN 0 AND 5000)");
                    table.CheckConstraint("CK_FoodEntries_Quantity", "\"Quantity\" > 0 AND \"Quantity\" <= 5000");
                    table.CheckConstraint("CK_FoodEntries_Reference", "\"ReferenceAmount\" > 0 AND \"ReferenceAmount\" <= 5000");
                    table.CheckConstraint("CK_FoodEntries_Unit", "\"Unit\" BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_FoodEntries_Foods_FoodId",
                        column: x => x.FoodId,
                        principalTable: "Foods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FoodEntries_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProfileFoodStates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    FoodId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IsFavorite = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsArchived = table.Column<bool>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfileFoodStates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProfileFoodStates_Foods_FoodId",
                        column: x => x.FoodId,
                        principalTable: "Foods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProfileFoodStates_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FavoriteMealItems_FavoriteMealId_SortOrder",
                table: "FavoriteMealItems",
                columns: new[] { "FavoriteMealId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_FavoriteMealItems_FoodId",
                table: "FavoriteMealItems",
                column: "FoodId");

            migrationBuilder.CreateIndex(
                name: "IX_FavoriteMealItems_ProfileId",
                table: "FavoriteMealItems",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_FavoriteMeals_ProfileId",
                table: "FavoriteMeals",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_FoodEntries_FoodId",
                table: "FoodEntries",
                column: "FoodId");

            migrationBuilder.CreateIndex(
                name: "IX_FoodEntries_ProfileId_Date_Meal_SortOrder",
                table: "FoodEntries",
                columns: new[] { "ProfileId", "Date", "Meal", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_Foods_Name",
                table: "Foods",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_Foods_OwnerProfileId",
                table: "Foods",
                column: "OwnerProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_Foods_SeedKey",
                table: "Foods",
                column: "SeedKey",
                unique: true,
                filter: "\"SeedKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileFoodStates_FoodId",
                table: "ProfileFoodStates",
                column: "FoodId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileFoodStates_ProfileId_FoodId",
                table: "ProfileFoodStates",
                columns: new[] { "ProfileId", "FoodId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WaterEntries_IsSample",
                table: "WaterEntries",
                column: "IsSample");

            migrationBuilder.CreateIndex(
                name: "IX_WaterEntries_ProfileId_Date",
                table: "WaterEntries",
                columns: new[] { "ProfileId", "Date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FavoriteMealItems");

            migrationBuilder.DropTable(
                name: "FoodEntries");

            migrationBuilder.DropTable(
                name: "ProfileFoodStates");

            migrationBuilder.DropTable(
                name: "WaterEntries");

            migrationBuilder.DropTable(
                name: "FavoriteMeals");

            migrationBuilder.DropTable(
                name: "Foods");
        }
    }
}
