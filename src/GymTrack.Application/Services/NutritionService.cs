using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Text;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>
/// Diário alimentar do perfil: registros por dia e refeição, cópia de refeições, refeições favoritas, histórico e o
/// resumo de Evolução › Nutrição. Cada registro guarda os valores do alimento no momento em que foi feito; os
/// nutrientes consumidos são calculados da quantidade, sem arredondar (só a exibição arredonda).
/// </summary>
public sealed class NutritionService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    /// <summary>Dias do histórico e do resumo de Evolução › Nutrição.</summary>
    public const int HistoryDays = 30;

    /// <summary>Refeições anteriores oferecidas para reutilizar: as dos últimos 30 dias, até 30 refeições.</summary>
    public const int PastMealDays = 30;
    public const int PastMealCount = 30;

    public async Task<FoodDay> GetDayAsync(DateOnly date, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var entries = await uow.FoodEntries.ListAsync(date, date, ct);
        return ToDay(date, entries, DailyGoals.From(await uow.Settings.GetAsync(ct)));
    }

    public async Task<FoodEntryItem?> GetEntryAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.FoodEntries.GetAsync(id, ct) is { } entry ? FoodEntryItem.From(entry) : null;
    }

    /// <summary>Registra um alimento com os valores atuais dele (um alimento arquivado também pode ser registrado).</summary>
    public async Task<Guid> AddEntryAsync(FoodEntryInput input, CancellationToken ct = default)
    {
        ValidateEntry(input.Date, input.Meal, input.Quantity, clock.Today);
        await using var uow = await uowFactory.CreateAsync();
        var food = await uow.Foods.GetAsync(input.FoodId, ct) ?? throw new NotFoundException("Alimento não encontrado.");
        var order = await NextSortOrderAsync(uow, input.Date, input.Meal, 1, ct);
        var now = clock.UtcNow;
        var entry = new FoodEntry
        {
            Date = input.Date, Meal = input.Meal, SortOrder = order, Quantity = input.Quantity, CreatedAt = now, UpdatedAt = now
        };
        entry.CopyFrom(food);
        uow.FoodEntries.Add(entry);
        await uow.SaveChangesAsync(ct);
        return entry.Id;
    }

    /// <summary>Corrige dia, refeição e quantidade; os valores copiados do alimento no registro continuam os mesmos.</summary>
    public async Task UpdateEntryAsync(Guid id, FoodEntryUpdate update, CancellationToken ct = default)
    {
        ValidateEntry(update.Date, update.Meal, update.Quantity, clock.Today);
        await using var uow = await uowFactory.CreateAsync();
        var entry = await uow.FoodEntries.GetAsync(id, ct) ?? throw new NotFoundException("Registro não encontrado.");
        if (entry.Date != update.Date || entry.Meal != update.Meal)
        {
            entry.SortOrder = await NextSortOrderAsync(uow, update.Date, update.Meal, 1, ct);
            entry.Date = update.Date;
            entry.Meal = update.Meal;
        }
        entry.Quantity = update.Quantity;
        entry.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
    }

    public async Task DeleteEntryAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var entry = await uow.FoodEntries.GetAsync(id, ct) ?? throw new NotFoundException("Registro não encontrado.");
        uow.FoodEntries.Remove(entry);
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Copia uma refeição registrada para outro dia ou refeição (ou para a mesma, duplicando). Cada cópia é um registro
    /// novo com os valores atuais do alimento; se a unidade do alimento mudou desde então, a cópia mantém os valores do
    /// registro de origem (a quantidade está na unidade antiga). Devolve quantos registros foram criados.
    /// </summary>
    public async Task<int> CopyMealAsync(DateOnly fromDate, MealType fromMeal, DateOnly toDate, MealType toMeal, CancellationToken ct = default)
    {
        ValidateTarget(toDate, toMeal, clock.Today);
        await using var uow = await uowFactory.CreateAsync();
        var source = (await uow.FoodEntries.ListMealAsync(fromDate, fromMeal, ct)).OrderBy(e => e.SortOrder).ToList();
        if (source.Count == 0) throw new ValidationException(["Esta refeição não tem registros para copiar."]);
        var foods = (await uow.Foods.GetManyAsync(source.Select(e => e.FoodId).Distinct(), ct)).ToDictionary(f => f.Id);
        var order = await NextSortOrderAsync(uow, toDate, toMeal, source.Count, ct);
        var now = clock.UtcNow;
        foreach (var original in source)
        {
            var copy = new FoodEntry
            {
                Date = toDate, Meal = toMeal, SortOrder = order++, Quantity = original.Quantity, CreatedAt = now, UpdatedAt = now
            };
            if (foods.TryGetValue(original.FoodId, out var food) && food.Unit == original.Unit) copy.CopyFrom(food);
            else CopySnapshot(original, copy);
            uow.FoodEntries.Add(copy);
        }
        await uow.SaveChangesAsync(ct);
        return source.Count;
    }

    /// <summary>Refeições registradas até o dia (inclusive), da mais recente para a mais antiga, para reutilizar.</summary>
    public async Task<IReadOnlyList<PastMeal>> ListPastMealsAsync(DateOnly until, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var entries = await uow.FoodEntries.ListAsync(until.AddDays(-(PastMealDays - 1)), until, ct);
        return entries.GroupBy(e => (e.Date, e.Meal))
            .OrderByDescending(g => g.Key.Date).ThenByDescending(g => g.Key.Meal)
            .Take(PastMealCount)
            .Select(g =>
            {
                var items = g.OrderBy(e => e.SortOrder).ToList();
                return new PastMeal(g.Key.Date, g.Key.Meal, items.Count, NutritionCalculator.Sum(items).Energy.Amount,
                    items.Select(e => e.FoodName).ToList());
            })
            .ToList();
    }

    public async Task<NutritionHistory> GetHistoryAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var entries = await uow.FoodEntries.ListAsync(from, to, ct);
        return History(from, to, entries, DailyGoals.From(await uow.Settings.GetAsync(ct)));
    }

    // ---------- Refeições favoritas ----------

    public async Task<IReadOnlyList<FavoriteMealView>> ListFavoriteMealsAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return (await uow.FavoriteMeals.ListAsync(ct)).Select(ToView).ToList();
    }

    /// <summary>Salva os alimentos e as quantidades de uma refeição registrada como refeição favorita.</summary>
    public async Task<Guid> SaveFavoriteMealAsync(DateOnly date, MealType meal, string name, CancellationToken ct = default)
    {
        ValidateFavoriteName(name);
        await using var uow = await uowFactory.CreateAsync();
        var entries = (await uow.FoodEntries.ListMealAsync(date, meal, ct)).OrderBy(e => e.SortOrder).ToList();
        if (entries.Count == 0) throw new ValidationException(["Registre algum alimento na refeição antes de salvá-la."]);
        if (await uow.FavoriteMeals.NameExistsAsync(name.Trim(), null, ct))
            throw new ValidationException(["Já existe uma refeição favorita com este nome."]);
        var foods = (await uow.Foods.GetManyAsync(entries.Select(e => e.FoodId).Distinct(), ct)).ToDictionary(f => f.Id);
        if (entries.FirstOrDefault(e => !foods.TryGetValue(e.FoodId, out var food) || food.Unit != e.Unit) is { } changed)
            throw new ValidationException([$"{changed.FoodName} mudou de unidade depois deste registro: registre-o de novo antes de salvar a refeição."]);

        var now = clock.UtcNow;
        var favorite = new FavoriteMeal { Name = name.Trim(), Meal = meal, CreatedAt = now, UpdatedAt = now };
        favorite.Items = entries.Select((e, i) => new FavoriteMealItem
        {
            FavoriteMealId = favorite.Id, FoodId = e.FoodId, Quantity = e.Quantity, SortOrder = i
        }).ToList();
        uow.FavoriteMeals.Add(favorite);
        await uow.SaveChangesAsync(ct);
        return favorite.Id;
    }

    /// <summary>Registra os itens de uma refeição favorita no dia e na refeição escolhidos, com os valores atuais dos alimentos.</summary>
    public async Task<int> ApplyFavoriteMealAsync(Guid id, DateOnly date, MealType meal, CancellationToken ct = default)
    {
        ValidateTarget(date, meal, clock.Today);
        await using var uow = await uowFactory.CreateAsync();
        var favorite = await uow.FavoriteMeals.GetAsync(id, ct) ?? throw new NotFoundException("Refeição favorita não encontrada.");
        var items = favorite.OrderedItems.ToList();
        if (items.Count == 0) throw new ValidationException(["Esta refeição favorita não tem alimentos."]);
        var order = await NextSortOrderAsync(uow, date, meal, items.Count, ct);
        var now = clock.UtcNow;
        foreach (var item in items)
        {
            var food = item.Food ?? throw new NotFoundException("Alimento não encontrado.");
            var entry = new FoodEntry
            {
                Date = date, Meal = meal, SortOrder = order++, Quantity = item.Quantity, CreatedAt = now, UpdatedAt = now
            };
            entry.CopyFrom(food);
            uow.FoodEntries.Add(entry);
        }
        await uow.SaveChangesAsync(ct);
        return items.Count;
    }

    public async Task RenameFavoriteMealAsync(Guid id, string name, CancellationToken ct = default)
    {
        ValidateFavoriteName(name);
        await using var uow = await uowFactory.CreateAsync();
        var favorite = await uow.FavoriteMeals.GetAsync(id, ct) ?? throw new NotFoundException("Refeição favorita não encontrada.");
        if (await uow.FavoriteMeals.NameExistsAsync(name.Trim(), id, ct))
            throw new ValidationException(["Já existe uma refeição favorita com este nome."]);
        favorite.Name = name.Trim();
        favorite.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Apaga só a refeição favorita: os registros feitos com ela continuam no diário.</summary>
    public async Task DeleteFavoriteMealAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var favorite = await uow.FavoriteMeals.GetAsync(id, ct) ?? throw new NotFoundException("Refeição favorita não encontrada.");
        uow.FavoriteMeals.Remove(favorite);
        await uow.SaveChangesAsync(ct);
    }

    // ---------- Evolução › Nutrição ----------

    /// <summary>Hoje (consumo, água e balanço) e os últimos 30 dias.</summary>
    public async Task<NutritionOverview> GetOverviewAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var today = clock.Today;
        var from = today.AddDays(-(HistoryDays - 1));
        var goals = DailyGoals.From(await uow.Settings.GetAsync(ct));
        var entries = await uow.FoodEntries.ListAsync(from, today, ct);
        var water = await uow.WaterEntries.ListAsync(from, today, ct);
        var energy = await EnergyService.CalculateDaysAsync(uow, from, today, entries, ct);
        return new NutritionOverview(
            ToDay(today, entries, goals),
            HydrationService.ToDay(today, water, goals.WaterMl),
            energy[^1],
            History(from, today, entries, goals),
            HydrationRules.DailyTotals(water).Select(d => new DailyValue(d.Date, d.TotalMl)).ToList(),
            energy,
            await uow.FoodEntries.CountDaysAsync(ct),
            await uow.Foods.CountCustomAsync(ct));
    }

    // ---------- Regras ----------

    internal static FoodDay ToDay(DateOnly date, IEnumerable<FoodEntry> entries, DailyGoals goals)
    {
        var ofDay = entries.Where(e => e.Date == date).OrderBy(e => e.SortOrder).ThenBy(e => e.CreatedAt).ToList();
        var meals = Enum.GetValues<MealType>()
            .Select(meal =>
            {
                var items = ofDay.Where(e => e.Meal == meal).ToList();
                return new MealGroup(meal, items.Select(FoodEntryItem.From).ToList(), NutritionCalculator.Sum(items));
            })
            .ToList();
        return new FoodDay(date, meals, NutritionCalculator.Sum(ofDay), goals);
    }

    internal static NutritionHistory History(DateOnly from, DateOnly to, IEnumerable<FoodEntry> entries, DailyGoals goals) =>
        new(from, to,
            entries.Where(e => e.Date >= from && e.Date <= to)
                .GroupBy(e => e.Date).OrderBy(g => g.Key)
                .Select(g => new NutritionHistoryDay(g.Key, NutritionCalculator.Sum(g)))
                .ToList(),
            goals);

    internal static FavoriteMealView ToView(FavoriteMeal meal)
    {
        var items = meal.OrderedItems
            .Where(i => i.Food is not null)
            .Select(i => new FavoriteMealItemView(i.FoodId, i.Food!.Name, i.Quantity, i.Food.Unit,
                NutritionCalculator.ForQuantity(i.Food.Nutrients, i.Food.ReferenceAmount, i.Quantity), i.Food.IsArchived))
            .ToList();
        return new FavoriteMealView(meal.Id, meal.Name, meal.Meal, items, NutritionCalculator.Sum(items.Select(i => i.Nutrients)));
    }

    internal static void ValidateEntry(DateOnly date, MealType meal, decimal quantity, DateOnly today)
    {
        new Validator()
            .Must(date.Year >= 1900, "Informe uma data válida.")
            .Must(date <= today, "A data não pode estar no futuro.")
            .Must(Enum.IsDefined(meal), "Escolha a refeição.")
            .Must(FoodRules.IsValidAmount(quantity),
                $"A quantidade deve ser maior que zero e no máximo {Labels.Integer((int)FoodRules.MaxAmount)}.")
            .ThrowIfInvalid();
    }

    private static void ValidateTarget(DateOnly date, MealType meal, DateOnly today) =>
        new Validator()
            .Must(date.Year >= 1900, "Informe uma data válida.")
            .Must(date <= today, "A data não pode estar no futuro.")
            .Must(Enum.IsDefined(meal), "Escolha a refeição.")
            .ThrowIfInvalid();

    private static void ValidateFavoriteName(string? name) =>
        new Validator().Required(name, "Nome", FavoriteMeal.NameMaxLength).ThrowIfInvalid();

    /// <summary>Próxima posição na refeição, conferindo o limite de registros por refeição.</summary>
    private static async Task<int> NextSortOrderAsync(IUnitOfWork uow, DateOnly date, MealType meal, int adding, CancellationToken ct)
    {
        var existing = await uow.FoodEntries.CountMealAsync(date, meal, ct);
        if (existing + adding > FoodRules.MaxEntriesPerMeal)
            throw new ValidationException([$"Cada refeição aceita até {FoodRules.MaxEntriesPerMeal} registros: "
                                           + $"{NutritionText.MealName(meal)} já tem {Labels.Count(existing, "registro", "registros")}."]);
        return await uow.FoodEntries.GetLastSortOrderAsync(date, meal, ct) + 1;
    }

    private static void CopySnapshot(FoodEntry from, FoodEntry to)
    {
        to.FoodId = from.FoodId;
        to.FoodName = from.FoodName;
        to.Unit = from.Unit;
        to.ReferenceAmount = from.ReferenceAmount;
        to.ReferenceEnergyKcal = from.ReferenceEnergyKcal;
        to.ReferenceProteinG = from.ReferenceProteinG;
        to.ReferenceCarbsG = from.ReferenceCarbsG;
        to.ReferenceFatG = from.ReferenceFatG;
        to.ReferenceFiberG = from.ReferenceFiberG;
    }
}
