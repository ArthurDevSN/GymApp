using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Infrastructure.Backup;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.IntegrationTests;

/// <summary>
/// Alimentos, diário alimentar, refeições favoritas, hidratação e balanço energético com o SQLite real.
/// FakeClock: hoje é 05/12/2026, 12:00 no horário local (UTC−3). Os valores nutricionais são só de teste.
/// </summary>
public class NutritionTests
{
    private static FoodInput Food(string name, decimal kcal, decimal? protein = null, decimal? carbs = null, decimal? fat = null,
        decimal? fiber = null, FoodUnit unit = FoodUnit.Gram, decimal reference = 100, FoodCategory category = FoodCategory.Cereals) =>
        new(name, category, null, unit, reference, kcal, protein, carbs, fat, fiber);

    private static async Task<IReadOnlyList<string>> ErrorsAsync(Func<Task> action) =>
        (await Assert.ThrowsAsync<ValidationException>(action)).Errors;

    [Fact]
    public async Task Custom_foods_are_validated_searched_favorited_and_kept_per_profile()
    {
        await using var app = await TestApp.CreateAsync();
        var foods = app.Get<FoodService>();

        var errors = await ErrorsAsync(() => foods.CreateAsync(new FoodInput(" ", (FoodCategory)50, null, (FoodUnit)9, 0, -1, 5001, null, null, null)));
        Assert.Contains("Nome é obrigatório.", errors);
        Assert.Contains("Escolha uma categoria.", errors);
        Assert.Contains("Escolha a unidade.", errors);
        Assert.Contains("A quantidade de referência deve ser maior que zero e no máximo 5.000.", errors);
        Assert.Contains("Calorias: informe de 0 a 20.000 kcal.", errors);
        Assert.Contains("Proteínas: informe de 0 a 5.000 g.", errors);
        // 80 g de proteína + 30 g de carboidrato em 100 g: erro de digitação, não alimento real.
        var mass = await ErrorsAsync(() => foods.CreateAsync(Food("Pão", 250, protein: 80, carbs: 30)));
        Assert.StartsWith("Os valores passam do possível para 100 g", Assert.Single(mass));
        Assert.StartsWith("As calorias passam de 9,5 kcal por ml", Assert.Single(
            await ErrorsAsync(() => foods.CreateAsync(Food("Óleo", 1000, unit: FoodUnit.Milliliter)))));

        var rice = await foods.CreateAsync(Food("Arroz branco cozido", 128, 2.5m, 28.1m, 0.2m, 1.6m) with { Description = "  Tipo 1  " });
        var beans = await foods.CreateAsync(Food("Feijão carioca", 76, 4.8m, 13.6m, 0.5m, 8.5m, category: FoodCategory.Legumes));
        Assert.Equal(["Já existe um alimento com este nome."], await ErrorsAsync(() => foods.CreateAsync(Food("arroz BRANCO cozído", 1))));

        var item = (await foods.GetAsync(rice))!;
        Assert.Equal(("Arroz branco cozido", "Tipo 1", FoodUnit.Gram, 100m, true, false), (item.Name, item.Description, item.Unit, item.ReferenceAmount, item.IsCustom, item.IsFavorite));
        Assert.Equal(new NutrientValues(128, 2.5m, 28.1m, 0.2m, 1.6m), item.Nutrients);
        Assert.Equal("128 kcal por 100 g · P 2,5 g · C 28,1 g · G 0,2 g", NutritionText.FoodSummary(item));

        Assert.Equal([beans], (await foods.SearchAsync(new FoodFilter("feijao"))).Select(f => f.Id)); // sem acento
        Assert.Equal([beans], (await foods.SearchAsync(new FoodFilter(Category: FoodCategory.Legumes))).Select(f => f.Id));
        Assert.True(await foods.ToggleFavoriteAsync(beans));
        Assert.Equal([beans, rice], (await foods.SearchAsync(new FoodFilter())).Select(f => f.Id)); // favoritos primeiro
        Assert.Equal([beans], (await foods.SearchAsync(new FoodFilter(FavoritesOnly: true))).Select(f => f.Id));
        Assert.Equal(2, await foods.CountCustomAsync());

        // Outro perfil não vê nem altera os alimentos deste, e pode usar o mesmo nome.
        await app.SwitchToAsync(await app.CreateProfileAsync("B"));
        Assert.Empty(await foods.SearchAsync(new FoodFilter(IncludeArchived: true)));
        Assert.Null(await foods.GetAsync(rice));
        await Assert.ThrowsAsync<NotFoundException>(() => foods.ToggleFavoriteAsync(rice));
        await Assert.ThrowsAsync<NotFoundException>(() => app.Get<NutritionService>().AddEntryAsync(new(app.Clock.Today, MealType.Lunch, rice, 100)));
        await foods.CreateAsync(Food("Arroz branco cozido", 130));
        Assert.Equal(1, await foods.CountCustomAsync());
    }

    [Fact]
    public async Task Diary_uses_the_consumed_quantity_without_rounding_and_keeps_each_entry_snapshot()
    {
        await using var app = await TestApp.CreateAsync();
        var foods = app.Get<FoodService>();
        var diary = app.Get<NutritionService>();
        var today = app.Clock.Today;
        var rice = await foods.CreateAsync(Food("Arroz", 128, 2.5m, 28.1m, 0.2m, 1.6m));
        var egg = await foods.CreateAsync(Food("Ovo", 70, 6.3m, 0.4m, 4.8m, unit: FoodUnit.Unit, reference: 1, category: FoodCategory.Eggs));

        var lunchRice = await diary.AddEntryAsync(new(today, MealType.Lunch, rice, 150));
        await diary.AddEntryAsync(new(today, MealType.Lunch, egg, 1.5m));
        var snack = await diary.AddEntryAsync(new(today, MealType.AfternoonSnack, rice, 37.5m));

        var day = await diary.GetDayAsync(today);
        Assert.Equal(NutritionText.Meals, day.Meals.Select(m => m.Meal));
        var lunch = day.Meal(MealType.Lunch);
        Assert.Equal(["Arroz", "Ovo"], lunch.Entries.Select(e => e.FoodName));
        Assert.Equal(new NutrientValues(192, 3.75m, 42.15m, 0.3m, 2.4m), lunch.Entries[0].Nutrients);
        Assert.Equal(new NutrientValues(105, 9.45m, 0.6m, 7.2m, null), lunch.Entries[1].Nutrients);
        Assert.Equal((297m, 2.4m, 1), (lunch.Totals.Energy.Amount, lunch.Totals.Fiber.Amount, lunch.Totals.Fiber.Missing));
        Assert.Equal("150 g · 192 kcal", NutritionText.EntrySummary(lunch.Entries[0]));
        Assert.Equal("2,4 g · 1 item sem valor", NutritionText.Total(Nutrient.Fiber, lunch.Totals));
        Assert.Equal(48m, day.Meal(MealType.AfternoonSnack).Totals.Energy.Amount); // 128 × 37,5 ÷ 100
        Assert.Equal((3, 345m), (day.Totals.Entries, day.Totals.Energy.Amount));
        Assert.True(day.Meal(MealType.Breakfast).IsEmpty);

        // Sem meta, só o consumo; com meta definida por quem usa o app, consumo versus meta.
        Assert.Null(day.Progress(Nutrient.Energy).Goal);
        await app.Get<SettingsService>().UpdateGoalsAsync(new DailyGoals(CaloriesKcal: 2000, ProteinG: 150));
        day = await diary.GetDayAsync(today);
        var energy = day.Progress(Nutrient.Energy);
        Assert.Equal((2000m, 1655m, false), (energy.Goal, energy.Remaining, energy.Reached));
        Assert.Equal("345 de 2.000 kcal", NutritionText.Progress(Nutrient.Energy, energy, day.Totals));
        Assert.Equal("Faltam 1.655 kcal", NutritionText.Remaining(Nutrient.Energy, energy));
        Assert.Equal("Sem meta definida", NutritionText.Remaining(Nutrient.Fiber, day.Progress(Nutrient.Fiber)));

        // Corrigir o alimento não muda os registros já feitos, a menos que a correção seja pedida para eles também.
        Assert.Equal(2, await foods.CountEntriesAsync(rice));
        Assert.Equal(0, await foods.UpdateAsync(rice, Food("Arroz", 130, 2.5m, 28.1m, 0.2m, 1.6m)));
        Assert.Equal(192m, (await diary.GetEntryAsync(lunchRice))!.Nutrients.EnergyKcal);
        Assert.Equal(["Os registros já feitos estão na unidade atual: para corrigi-los junto, mantenha a unidade."],
            await ErrorsAsync(() => foods.UpdateAsync(rice, Food("Arroz", 130, unit: FoodUnit.Unit, reference: 1), updateEntries: true)));
        Assert.Equal(2, await foods.UpdateAsync(rice, Food("Arroz", 130, 2.6m, 28.1m, 0.2m, 1.6m), updateEntries: true));
        Assert.Equal(new NutrientValues(195, 3.9m, 42.15m, 0.3m, 2.4m), (await diary.GetEntryAsync(lunchRice))!.Nutrients);

        // Alterar quantidade e refeição: vai para o fim da refeição de destino; o valor copiado continua.
        await diary.UpdateEntryAsync(snack, new FoodEntryUpdate(today, MealType.Lunch, 50));
        lunch = (await diary.GetDayAsync(today)).Meal(MealType.Lunch);
        Assert.Equal([lunchRice, lunch.Entries[1].Id, snack], lunch.Entries.Select(e => e.Id));
        Assert.Equal(65m, lunch.Entries[2].Nutrients.EnergyKcal);

        var entryErrors = await ErrorsAsync(() => diary.AddEntryAsync(new(today.AddDays(1), (MealType)0, rice, 0)));
        Assert.Contains("A data não pode estar no futuro.", entryErrors);
        Assert.Contains("Escolha a refeição.", entryErrors);
        Assert.Contains("A quantidade deve ser maior que zero e no máximo 5.000.", entryErrors);
        await Assert.ThrowsAsync<ValidationException>(() => diary.UpdateEntryAsync(snack, new FoodEntryUpdate(today, MealType.Lunch, 5001)));

        await diary.DeleteEntryAsync(snack);
        Assert.Null(await diary.GetEntryAsync(snack));
        await Assert.ThrowsAsync<NotFoundException>(() => diary.DeleteEntryAsync(snack));

        var history = await diary.GetHistoryAsync(today.AddDays(-6), today);
        var only = Assert.Single(history.Days);
        Assert.Equal((today, 300m), (only.Date, only.Totals.Energy.Amount)); // 195 + 105
        Assert.Equal(300m, history.Average(Nutrient.Energy));
        Assert.Equal(0, history.DaysNearGoal(Nutrient.Energy));
        Assert.Null(history.DaysNearGoal(Nutrient.Fat)); // sem meta

        var csv = await app.Get<CsvExportService>().BuildFoodCsvAsync();
        var lines = csv.TrimEnd().Split(Environment.NewLine);
        Assert.Equal(string.Join(';', CsvExportService.FoodHeader), lines[0]);
        Assert.Equal("05/12/2026;Almoço;Arroz;150;g;195;3,9;42,15;0,3;2,4", lines[1]);
        Assert.Equal("05/12/2026;Almoço;Ovo;1,5;un.;105;9,45;0,6;7,2;", lines[2]); // fibra não informada: vazio
    }

    [Fact]
    public async Task Meals_are_copied_saved_as_favorites_and_reused_with_the_current_food_values()
    {
        await using var app = await TestApp.CreateAsync();
        var foods = app.Get<FoodService>();
        var diary = app.Get<NutritionService>();
        var today = app.Clock.Today;
        var yesterday = today.AddDays(-1);
        var oats = await foods.CreateAsync(Food("Aveia", 394, 13.9m, 66.6m, 8.5m, 9.1m));
        var milk = await foods.CreateAsync(Food("Leite", 61, 3.2m, 4.7m, 3.3m, unit: FoodUnit.Milliliter, category: FoodCategory.Dairy));
        await diary.AddEntryAsync(new(yesterday, MealType.Breakfast, oats, 40));
        await diary.AddEntryAsync(new(yesterday, MealType.Breakfast, milk, 200));

        Assert.Equal(["Esta refeição não tem registros para copiar."],
            await ErrorsAsync(() => diary.CopyMealAsync(yesterday, MealType.Dinner, today, MealType.Dinner)));
        await Assert.ThrowsAsync<ValidationException>(() => diary.CopyMealAsync(yesterday, MealType.Breakfast, today.AddDays(1), MealType.Breakfast));

        // Valor corrigido depois do registro: a cópia de hoje usa o atual; o registro de ontem continua como foi feito.
        await foods.UpdateAsync(oats, Food("Aveia", 380, 13.9m, 66.6m, 8.5m, 9.1m));
        Assert.Equal(2, await diary.CopyMealAsync(yesterday, MealType.Breakfast, today, MealType.Breakfast));
        var breakfast = (await diary.GetDayAsync(today)).Meal(MealType.Breakfast);
        Assert.Equal([(oats, 40m, 152m), (milk, 200m, 122m)], breakfast.Entries.Select(e => (e.FoodId, e.Quantity, e.Nutrients.EnergyKcal)));
        Assert.Equal(279.6m, (await diary.GetDayAsync(yesterday)).Totals.Energy.Amount); // 157,6 + 122

        var past = await diary.ListPastMealsAsync(today);
        Assert.Equal([(today, MealType.Breakfast), (yesterday, MealType.Breakfast)], past.Select(p => (p.Date, p.Meal)));
        Assert.Equal((2, 274m, "Aveia, Leite"), (past[0].Entries, past[0].EnergyKcal, string.Join(", ", past[0].FoodNames)));

        var favorite = await diary.SaveFavoriteMealAsync(today, MealType.Breakfast, "  Café de sempre ");
        Assert.Equal(["Já existe uma refeição favorita com este nome."],
            await ErrorsAsync(() => diary.SaveFavoriteMealAsync(yesterday, MealType.Breakfast, "café DE sempre")));
        Assert.Equal(["Registre algum alimento na refeição antes de salvá-la."],
            await ErrorsAsync(() => diary.SaveFavoriteMealAsync(today, MealType.Supper, "Ceia")));
        var saved = Assert.Single(await diary.ListFavoriteMealsAsync());
        Assert.Equal(("Café de sempre", MealType.Breakfast, 274m), (saved.Name, saved.Meal, saved.Totals.Energy.Amount));
        Assert.Equal([("Aveia", 40m, FoodUnit.Gram), ("Leite", 200m, FoodUnit.Milliliter)], saved.Items.Select(i => (i.FoodName, i.Quantity, i.Unit)));

        // A unidade de um alimento usado numa refeição favorita não muda (a quantidade salva está nela).
        Assert.StartsWith("Este alimento está numa refeição favorita",
            Assert.Single(await ErrorsAsync(() => foods.UpdateAsync(milk, Food("Leite", 61, unit: FoodUnit.Unit, reference: 1)))));

        // Aplicar registra com os valores atuais.
        await foods.UpdateAsync(milk, Food("Leite", 42, 3.4m, 5m, 1m, unit: FoodUnit.Milliliter, category: FoodCategory.Dairy));
        Assert.Equal(2, await diary.ApplyFavoriteMealAsync(favorite, today, MealType.PostWorkout));
        var post = (await diary.GetDayAsync(today)).Meal(MealType.PostWorkout);
        Assert.Equal(236m, post.Totals.Energy.Amount); // 152 + 84
        Assert.Equal(236m, (await diary.ListFavoriteMealsAsync())[0].Totals.Energy.Amount);

        await diary.RenameFavoriteMealAsync(favorite, "Café reforçado");
        Assert.Equal("Café reforçado", (await diary.ListFavoriteMealsAsync())[0].Name);
        await diary.DeleteFavoriteMealAsync(favorite);
        Assert.Empty(await diary.ListFavoriteMealsAsync());
        Assert.Equal(2, (await diary.GetDayAsync(today)).Meal(MealType.PostWorkout).Entries.Count); // os registros ficam
        await Assert.ThrowsAsync<NotFoundException>(() => diary.ApplyFavoriteMealAsync(favorite, today, MealType.Lunch));

        // Limite por refeição, também ao copiar.
        for (var i = 0; i < FoodRules.MaxEntriesPerMeal; i++)
            await diary.AddEntryAsync(new(today, MealType.Dinner, oats, 10));
        Assert.Equal(["Cada refeição aceita até 50 registros: Jantar já tem 50 registros."],
            await ErrorsAsync(() => diary.AddEntryAsync(new(today, MealType.Dinner, oats, 10))));
        await Assert.ThrowsAsync<ValidationException>(() => diary.CopyMealAsync(today, MealType.Breakfast, today, MealType.Dinner));
    }

    [Fact]
    public async Task Foods_in_use_are_archived_unused_ones_deleted_and_the_history_stays_intact()
    {
        await using var app = await TestApp.CreateAsync();
        var foods = app.Get<FoodService>();
        var diary = app.Get<NutritionService>();
        var today = app.Clock.Today;
        var unused = await foods.CreateAsync(Food("Granola", 420));
        var used = await foods.CreateAsync(Food("Banana", 98, 1.3m, 26m, 0.1m, 2m, category: FoodCategory.Fruits));
        var inFavorite = await foods.CreateAsync(Food("Mel", 309, category: FoodCategory.Sugary));
        await foods.ToggleFavoriteAsync(unused);
        await diary.AddEntryAsync(new(today, MealType.MorningSnack, used, 120));
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        var honey = await diary.AddEntryAsync(new(today, MealType.Breakfast, inFavorite, 20));
        await diary.SaveFavoriteMealAsync(today, MealType.Breakfast, "Mel");
        await diary.DeleteEntryAsync(honey); // fica só na refeição favorita
        Assert.Equal([used], (await foods.GetRecentAsync()).Select(f => f.Id));

        Assert.Equal(FoodRemoval.Deleted, await foods.DeleteOrArchiveAsync(unused));
        Assert.Null(await foods.GetAsync(unused));
        Assert.Equal(FoodRemoval.Archived, await foods.DeleteOrArchiveAsync(used));
        Assert.Equal(FoodRemoval.Archived, await foods.DeleteOrArchiveAsync(inFavorite));
        Assert.Empty(await foods.SearchAsync(new FoodFilter()));
        Assert.Equal(2, (await foods.SearchAsync(new FoodFilter(IncludeArchived: true))).Count(f => f.IsArchived));
        Assert.Empty(await foods.GetRecentAsync());
        Assert.True((await diary.ListFavoriteMealsAsync())[0].Items[0].FoodArchived);

        // O diário continua mostrando o registro com os valores dele.
        var snack = (await diary.GetDayAsync(today)).Meal(MealType.MorningSnack);
        Assert.Equal(("Banana", 117.6m), (snack.Entries[0].FoodName, snack.Entries[0].Nutrients.EnergyKcal));

        // Um novo alimento com o nome do arquivado é aceito; restaurar o arquivado pede para renomear um deles.
        await foods.CreateAsync(Food("Banana", 90));
        Assert.Equal(["Já existe outro alimento com este nome. Renomeie um deles antes de restaurar."],
            await ErrorsAsync(() => foods.RestoreAsync(used)));
        await foods.RestoreAsync(inFavorite);
        Assert.False((await foods.GetAsync(inFavorite))!.IsArchived);
    }

    [Fact]
    public async Task Water_is_logged_corrected_deleted_and_compared_with_the_goal()
    {
        await using var app = await TestApp.CreateAsync();
        var water = app.Get<HydrationService>();
        var today = app.Clock.Today;
        foreach (var ml in HydrationRules.QuickAmountsMl)
        {
            await water.AddAsync(today, ml);
            app.Clock.Advance(TimeSpan.FromMinutes(5));
        }
        var past = await water.AddAsync(today.AddDays(-2), 750, new TimeOnly(9, 30));

        var overview = await water.GetOverviewAsync(today);
        Assert.Equal((1000, (int?)null), (overview.Day.TotalMl, overview.GoalMl));
        Assert.Equal([200, 300, 500], overview.Day.Entries.Select(e => e.AmountMl));
        Assert.Equal(app.Clock.ToUtc(today.ToDateTime(new TimeOnly(12, 0))), overview.Day.Entries[0].LoggedAt);
        Assert.Equal([(today.AddDays(-2), 750m), (today, 1000m)], overview.History.Select(d => (d.Date, d.Value))); // só dias com registro
        Assert.Equal(875m, overview.AverageMl);
        Assert.Equal("Sem meta definida", NutritionText.WaterRemaining(overview.Day));

        await app.Get<SettingsService>().UpdateGoalsAsync(new DailyGoals(WaterMl: 2000));
        overview = await water.GetOverviewAsync(today);
        Assert.Equal((0.5m, 1000m), (overview.Day.Progress.Fraction, overview.Day.Progress.Remaining));
        Assert.Equal("1 L de 2 L", NutritionText.WaterProgress(overview.Day));
        Assert.Equal("Faltam 1 L", NutritionText.WaterRemaining(overview.Day));
        Assert.Equal(0, overview.DaysGoalReached);

        var first = overview.Day.Entries[0].Id;
        await water.UpdateAsync(first, 1200, new TimeOnly(7, 15));
        overview = await water.GetOverviewAsync(today);
        Assert.Equal((2000, true), (overview.Day.TotalMl, overview.Day.Progress.Reached));
        Assert.Equal((first, app.Clock.ToUtc(today.ToDateTime(new TimeOnly(7, 15)))), (overview.Day.Entries[0].Id, overview.Day.Entries[0].LoggedAt));
        Assert.Equal("Meta atingida", NutritionText.WaterRemaining(overview.Day));

        Assert.Equal(["A quantidade deve ser de 10 a 5.000 ml."], await ErrorsAsync(() => water.AddAsync(today, 5)));
        await Assert.ThrowsAsync<ValidationException>(() => water.AddAsync(today, 5001));
        Assert.Equal(["O horário não pode estar no futuro."], await ErrorsAsync(() => water.UpdateAsync(first, 200, new TimeOnly(23, 0))));
        Assert.Contains("A data não pode estar no futuro.", await ErrorsAsync(() => water.AddAsync(today.AddDays(1), 200)));

        await water.DeleteAsync(past);
        Assert.Single((await water.GetOverviewAsync(today)).History);
        await Assert.ThrowsAsync<NotFoundException>(() => water.DeleteAsync(past));

        var csv = (await app.Get<CsvExportService>().BuildWaterCsvAsync()).TrimEnd().Split(Environment.NewLine);
        Assert.Equal(["Data;Hora;Água (ml)", "05/12/2026;07:15;1200", "05/12/2026;12:05;300", "05/12/2026;12:10;500"], csv);

        await app.SwitchToAsync(await app.CreateProfileAsync("B"));
        Assert.Empty((await water.GetOverviewAsync(today)).History);
        await Assert.ThrowsAsync<NotFoundException>(() => water.DeleteAsync(first));
    }

    [Fact]
    public async Task Energy_balance_uses_the_profile_the_last_weight_activity_workouts_and_food_counting_nothing_twice()
    {
        await using var app = await TestApp.CreateAsync();
        var energy = app.Get<EnergyService>();
        var d0 = app.Clock.Today;

        // Sem dados: nada é estimado e o app diz o que falta.
        var empty = await energy.GetDayAsync(d0);
        Assert.Equal(EnergyDataGap.Weight | EnergyDataGap.Height | EnergyDataGap.BirthDate | EnergyDataGap.Sex, empty.Basal.Gaps);
        Assert.Equal((ActiveEnergyMethod.NoData, (decimal?)null, (decimal?)null), (empty.Active.Method, empty.TotalKcal, empty.BalanceKcal));
        Assert.Equal("Para estimar o metabolismo basal, registre o peso em Evolução › Corpo e informe no perfil a altura, a data de nascimento e o sexo biológico.",
            EnergyText.BasalGaps(empty.Basal.Gaps));

        await app.Get<ProfileService>().UpdateAsync(app.ProfileId,
            new ProfileInput(TestApp.DefaultProfileName, new DateOnly(1996, 12, 5), BiologicalSex.Male, 180m, BodyGoal.NotInformed));
        await app.Get<BodyMeasurementService>().SaveEntryAsync(null, new BodyEntryInput(d0.AddDays(-3), new TimeOnly(7, 0), 80m, null));

        // d0: treino de musculação das 12:00 às 12:50 (3,5 METs) e nada mais.
        var (_, template) = await app.CreateProgramAsync("Programa", true, "Treino A", "supino-reto-barra");
        await app.RunSessionAsync(template, 40); // o relógio avança 2 dias
        var d1 = d0.AddDays(1);
        var d2 = app.Clock.Today;
        Assert.Equal(d0.AddDays(2), d2);

        // d1: caminhada de 30 min sem energia nem passos registrados, 6.000 passos no dia e 2.000 kcal consumidas.
        var activity = app.Get<ActivityService>();
        await activity.SaveSessionAsync(null, new ActivitySessionInput(ActivityKind.Walking, d1, new TimeOnly(8, 0), 30, null, null, null, null, null, null));
        await activity.SaveDayAsync(new ActivityDayInput(d1, 6000, null, null, null, null));
        var plate = await app.Get<FoodService>().CreateAsync(Food("Prato", 1000, unit: FoodUnit.Unit, reference: 1, category: FoodCategory.PreparedFoods));
        await app.Get<NutritionService>().AddEntryAsync(new(d1, MealType.Lunch, plate, 2));

        // d2: energia ativa registrada (vale sozinha, mesmo com passos no dia).
        await activity.SaveDayAsync(new ActivityDayInput(d2, 9000, null, 500, null, null));

        var overview = await energy.GetOverviewAsync(d2);
        Assert.Equal((d2.AddDays(-13), d2, 14), (overview.From, overview.To, overview.Days.Count));
        var day0 = overview.Days.Single(d => d.Date == d0);
        var day1 = overview.Days.Single(d => d.Date == d1);
        var day2 = overview.Day;

        Assert.Equal(1780m, day0.Basal.Kcal); // 10 × 80 + 6,25 × 180 − 5 × 30 + 5
        Assert.Equal((d0.AddDays(-3), 80m), (day0.Weight!.Date, day0.Weight.Value));
        Assert.Equal((ActiveEnergyMethod.Estimated, 166.67m), (day0.Active.Method, Math.Round(day0.Active.WorkoutsKcal, 2))); // 2,5 × 80 × 50/60
        Assert.Null(day0.BalanceKcal); // sem alimentos registrados: sem saldo
        Assert.Equal("Registre as refeições do dia para ver o saldo.", EnergyText.NoBalance(day0));

        // Caminhada pelo MET 3,8: (3,8 − 1) × 80 × 0,5 h = 112; os 3.000 passos dela saem dos 6.000 do dia: 3.000 × 80 ÷ 3.000 = 80.
        Assert.Equal((112m, 80m, 3000, 3000, 192m), (day1.Active.ActivitiesKcal, day1.Active.StepsKcal, day1.Active.StepsCounted, day1.Active.StepsExcluded, day1.Active.Kcal));
        Assert.Equal((2000m, 1972m, 28m), (day1.ConsumedKcal, day1.TotalKcal, day1.BalanceKcal));
        Assert.Equal("+28 kcal", EnergyText.Balance(day1.BalanceKcal!.Value));

        Assert.Equal((ActiveEnergyMethod.Recorded, 500m, DataSource.Manual, 2280m), (day2.Active.Method, day2.Active.Kcal, day2.Active.RecordedSource, day2.TotalKcal));
        Assert.Equal("Digitada por você", EnergyText.ActiveMethod(day2.Active));

        // Média só dos dias com gasto estimado (os sem nenhuma atividade ficam de fora); a meta continua vazia.
        Assert.Equal(3, overview.AverageDays);
        Assert.Equal(Math.Round((1780m + day0.Active.Kcal + 1972m + 2280m) / 3, 6), Math.Round(overview.AverageTotalKcal!.Value, 6));
        Assert.Null(overview.CalorieGoalKcal);
        Assert.Null((await app.Get<SettingsService>().GetGoalsAsync()).CaloriesKcal);

        // O mesmo treino registrado no relógio (com energia) conta uma vez: vale a energia registrada.
        await activity.SaveSessionAsync(null, new ActivitySessionInput(ActivityKind.StrengthTraining, d0, new TimeOnly(12, 0), 50, null, null, 210, null, null, null));
        var again = (await energy.GetOverviewAsync(d2)).Days.Single(d => d.Date == d0);
        Assert.Equal((210m, 0m, 1, 210m), (again.Active.ActivitiesKcal, again.Active.WorkoutsKcal, again.Active.ItemsOverlapped, again.Active.Kcal));

        // Dia futuro vira hoje; o painel de Evolução › Nutrição usa o mesmo cálculo.
        Assert.Equal(d2, (await energy.GetDayAsync(d2.AddDays(3))).Date);
        var nutrition = await app.Get<NutritionService>().GetOverviewAsync();
        Assert.Equal((d2, 2280m), (nutrition.TodayEnergy.Date, nutrition.TodayEnergy.TotalKcal));
        Assert.Equal(1972m, nutrition.EnergyDays.Single(d => d.Date == d1).TotalKcal);
        Assert.Equal((1, 1), (nutrition.TotalFoodDays, nutrition.CustomFoods));
    }

    [Fact]
    public async Task Backup_round_trips_foods_diary_favorites_and_water_and_refuses_inconsistent_rows()
    {
        await using var app = await TestApp.CreateAsync();
        var foods = app.Get<FoodService>();
        var diary = app.Get<NutritionService>();
        var water = app.Get<HydrationService>();
        var today = app.Clock.Today;
        var bread = await foods.CreateAsync(Food("Pão francês", 300, 8m, 58.6m, 3.1m, 2.3m) with { Description = "Padaria" });
        await foods.ToggleFavoriteAsync(bread);
        var entry = await diary.AddEntryAsync(new(today, MealType.Breakfast, bread, 50));
        var favorite = await diary.SaveFavoriteMealAsync(today, MealType.Breakfast, "Pão da manhã");
        var glass = await water.AddAsync(today, 300);

        var backup = app.Get<IBackupService>();
        var path = await backup.CreateBackupAsync(Path.Combine(app.Root, "export"));
        var info = await backup.InspectAsync(path);
        Assert.Equal((BackupService.CurrentFormatVersion, 1, 1, 1), (info.FormatVersion, info.FoodDays, info.CustomFoods, info.WaterDays));

        await diary.DeleteFavoriteMealAsync(favorite);
        await diary.DeleteEntryAsync(entry);
        await water.DeleteAsync(glass);
        Assert.Equal(FoodRemoval.Deleted, await foods.DeleteOrArchiveAsync(bread));

        await backup.RestoreAsync(path);
        await app.EnterProfileAsync();
        var food = (await foods.GetAsync(bread))!;
        Assert.Equal(("Pão francês", "Padaria", true, new NutrientValues(300, 8m, 58.6m, 3.1m, 2.3m)), (food.Name, food.Description, food.IsFavorite, food.Nutrients));
        var restored = Assert.Single((await diary.GetDayAsync(today)).Meal(MealType.Breakfast).Entries);
        Assert.Equal((entry, 150m), (restored.Id, restored.Nutrients.EnergyKcal));
        Assert.Equal("Pão da manhã", Assert.Single(await diary.ListFavoriteMealsAsync()).Name);
        Assert.Equal(300, (await water.GetOverviewAsync(today)).Day.TotalMl);

        var profile = app.ProfileId;
        var other = Guid.NewGuid();
        BackupData Data(Action<BackupData> change)
        {
            var data = new BackupData { Profiles = [new() { Id = profile, Name = "P" }, new() { Id = other, Name = "Q" }] };
            change(data);
            return data;
        }
        string Error(BackupData data) => Assert.Throws<BackupValidationException>(() => BackupService.ValidateIntegrity(data)).Message;
        Food Custom(Guid owner) => new() { OwnerProfileId = owner, Name = "X", Unit = FoodUnit.Gram, Category = FoodCategory.Other, ReferenceAmount = 100, EnergyKcal = 100 };
        FoodEntry EntryOf(Food f, Guid owner) => new FoodEntry { ProfileId = owner, Date = today, Meal = MealType.Lunch, Quantity = 100 }.With(e => e.CopyFrom(f));

        var mine = Custom(profile);
        BackupService.ValidateIntegrity(Data(d => { d.Foods = [mine]; d.FoodEntries = [EntryOf(mine, profile)]; }));
        Assert.Contains("alimento inválido", Error(Data(d => d.Foods = [Custom(profile).With(f => f.SeedKey = "arroz")]))); // dono e chave
        Assert.Contains("alimento inválido", Error(Data(d => d.Foods = [Custom(profile).With(f => f.EnergyKcal = -1)])));
        Assert.Contains("registro do diário alimentar inválido", Error(Data(d => { d.Foods = [mine]; d.FoodEntries = [EntryOf(mine, profile).With(e => e.Quantity = 0)]; })));
        Assert.Contains("dados misturados entre perfis", Error(Data(d => { d.Foods = [mine]; d.FoodEntries = [EntryOf(mine, other)]; })));
        Assert.Contains("registro de hidratação inválido", Error(Data(d => d.WaterEntries = [new() { ProfileId = profile, Date = today, AmountMl = 5 }])));
        Assert.Contains("dados pessoais de alimento inconsistentes", Error(Data(d =>
        {
            d.Foods = [mine];
            d.ProfileFoodStates = [new() { ProfileId = profile, FoodId = mine.Id }, new() { ProfileId = profile, FoodId = mine.Id }];
        })));
        var meal = new FavoriteMeal { ProfileId = profile, Name = "M", Meal = MealType.Lunch };
        Assert.Contains("dados misturados entre perfis", Error(Data(d =>
        {
            d.Foods = [mine];
            d.FavoriteMeals = [meal];
            d.FavoriteMealItems = [new() { ProfileId = other, FavoriteMealId = meal.Id, FoodId = mine.Id, Quantity = 10 }];
        })));
        Assert.Contains("alimento de perfil inexistente", Error(Data(d => d.Foods = [Custom(Guid.NewGuid())])));
    }

    [Fact]
    public async Task Deleting_a_profile_removes_its_foods_diary_and_water_and_nothing_from_the_others()
    {
        await using var app = await TestApp.CreateAsync();
        var a = app.ProfileId;
        var foods = app.Get<FoodService>();
        var diary = app.Get<NutritionService>();
        var water = app.Get<HydrationService>();
        var today = app.Clock.Today;
        var kept = await foods.CreateAsync(Food("Iogurte", 63, category: FoodCategory.Dairy));
        await diary.AddEntryAsync(new(today, MealType.AfternoonSnack, kept, 170));
        await water.AddAsync(today, 500);

        var guest = await app.CreateProfileAsync("Convidado");
        await app.SwitchToAsync(guest);
        var mine = await foods.CreateAsync(Food("Tapioca", 240));
        await foods.ToggleFavoriteAsync(mine);
        await diary.AddEntryAsync(new(today, MealType.Breakfast, mine, 80));
        await diary.AddEntryAsync(new(today.AddDays(-1), MealType.Breakfast, mine, 60));
        await diary.SaveFavoriteMealAsync(today, MealType.Breakfast, "Tapioca");
        await water.AddAsync(today, 300);

        var profiles = app.Get<ProfileService>();
        var counts = await profiles.CountDataAsync(guest);
        Assert.Equal((2, 1, 1), (counts.FoodDays, counts.CustomFoods, counts.WaterDays));
        var summary = OverviewText.DeleteSummary(counts, "aparelho");
        Assert.Contains("2 dias de alimentação", summary);
        Assert.Contains("1 alimento personalizado", summary);
        Assert.Contains("1 dia de hidratação", summary);

        await app.SwitchToAsync(a);
        await profiles.DeleteAsync(guest, "Convidado", null);
        await using var db = app.CreateAllProfilesDb();
        Assert.False(await db.Foods.IgnoreQueryFilters().AnyAsync(f => f.OwnerProfileId == guest));
        Assert.False(await db.ProfileFoodStates.IgnoreQueryFilters().AnyAsync(s => s.ProfileId == guest));
        Assert.False(await db.FoodEntries.IgnoreQueryFilters().AnyAsync(e => e.ProfileId == guest));
        Assert.False(await db.FavoriteMeals.IgnoreQueryFilters().AnyAsync(m => m.ProfileId == guest));
        Assert.False(await db.FavoriteMealItems.IgnoreQueryFilters().AnyAsync(i => i.ProfileId == guest));
        Assert.False(await db.WaterEntries.IgnoreQueryFilters().AnyAsync(w => w.ProfileId == guest));
        Assert.Equal(kept, (await db.Foods.IgnoreQueryFilters().SingleAsync()).Id);
        var entry = await db.FoodEntries.IgnoreQueryFilters().SingleAsync();
        Assert.Equal((a, 170m), (entry.ProfileId, entry.Quantity));
        Assert.Equal(500, (await db.WaterEntries.IgnoreQueryFilters().SingleAsync()).AmountMl);
    }

    [Fact]
    public async Task Sample_profile_brings_removable_water_and_no_invented_foods()
    {
        await using var app = await TestApp.CreateAsync();
        var samples = app.Get<SampleDataService>();
        var main = app.ProfileId;
        await app.Get<HydrationService>().AddAsync(app.Clock.Today, 250);

        var sample = await samples.LoadAsync();
        await app.SwitchToAsync(sample);
        var overview = await app.Get<HydrationService>().GetOverviewAsync(app.Clock.Today);
        Assert.Equal(14, overview.History.Count);
        Assert.All(overview.Day.Entries, e => Assert.True(e.IsSample));
        Assert.All(overview.Day.Entries, e => Assert.True(e.LoggedAt <= app.Clock.UtcNow)); // hoje, só até agora
        Assert.Empty(await app.Get<FoodService>().SearchAsync(new FoodFilter(IncludeArchived: true)));
        Assert.False((await app.Get<NutritionService>().GetDayAsync(app.Clock.Today)).HasEntries);

        await app.SwitchToAsync(main);
        await samples.RemoveAsync();
        Assert.False(await samples.HasSampleDataAsync());
        await using var db = app.CreateAllProfilesDb();
        Assert.False(await db.WaterEntries.IgnoreQueryFilters().AnyAsync(w => w.IsSample));
        Assert.Equal(250, (await db.WaterEntries.IgnoreQueryFilters().SingleAsync()).AmountMl);
    }
}
