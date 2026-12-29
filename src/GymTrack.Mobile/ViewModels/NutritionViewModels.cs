using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.Services;
using GymTrack.Mobile.Views;
using LiveChartsCore;
using LiveChartsCore.Kernel.Sketches;

namespace GymTrack.Mobile.ViewModels;

// ---------- Navegação e linhas ----------

/// <summary>Parâmetros das telas de alimentação: a data vai como texto ISO e a refeição pelo número.</summary>
internal static class NutritionQuery
{
    private const string DateFormat = "yyyy-MM-dd";

    public static (string Key, object Value) Date(DateOnly date) => ("date", date.ToString(DateFormat, CultureInfo.InvariantCulture));

    public static (string Key, object Value) Meal(MealType meal) => ("meal", ((int)meal).ToString(CultureInfo.InvariantCulture));

    public static DateOnly? GetDate(IDictionary<string, object> query) =>
        query.TryGetValue("date", out var raw)
        && DateOnly.TryParseExact(raw?.ToString(), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    public static MealType? GetMeal(IDictionary<string, object> query) =>
        query.TryGetValue("meal", out var raw)
        && int.TryParse(raw?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
        && Enum.IsDefined((MealType)value)
            ? (MealType)value
            : null;
}

/// <summary>
/// Um nutriente no dia: consumo (e meta), o que falta e os itens sem valor. A barra da meta só aparece com meta e com
/// consumo conhecido (se nenhum item informou o nutriente, não há o que comparar).
/// </summary>
public sealed record NutrientRow(string Name, string Value, string Detail, bool ShowProgress, double Fraction)
{
    public bool HasDetail => Detail.Length > 0;

    public static NutrientRow From(FoodDay day, Nutrient nutrient)
    {
        var progress = day.Progress(nutrient);
        var known = !day.Totals.IsUnknown(nutrient);
        return new NutrientRow(NutritionText.NutrientName(nutrient), NutritionText.Progress(nutrient, progress, day.Totals),
            NutritionText.ProgressDetail(nutrient, progress, day.Totals), progress.Goal is > 0 && known, known ? FractionOf(progress) : 0);
    }

    /// <summary>Fração da meta para a barra (até 1).</summary>
    public static double FractionOf(GoalProgress progress) => progress.Fraction is { } f ? (double)Math.Min(1m, f) : 0;
}

public sealed record FoodEntryRow(Guid Id, string Name, string Summary, string Macros)
{
    public static FoodEntryRow From(FoodEntryItem e) =>
        new(e.Id, e.FoodName, NutritionText.EntrySummary(e), NutritionText.Macros(e.Nutrients));
}

public sealed record MealRow(MealType Meal, string Name, string Summary, bool HasEntries, IReadOnlyList<FoodEntryRow> Entries)
{
    public static MealRow From(MealGroup group) => new(group.Meal, NutritionText.MealName(group.Meal), NutritionText.MealSummary(group),
        !group.IsEmpty, group.Entries.Select(FoodEntryRow.From).ToList());
}

public sealed record MealDetailRow(string Name, string Energy, string Macros);

/// <summary>Alimento na lista (a estrela muda na hora).</summary>
public sealed partial class FoodRow(FoodItem food) : ObservableObject
{
    public Guid Id { get; } = food.Id;
    public string Name { get; } = food.Name;
    public string Summary { get; } = NutritionText.FoodSummary(food);
    public string Category { get; } = NutritionText.CategoryName(food.Category);
    public bool IsCustom { get; } = food.IsCustom;
    public bool IsArchived { get; } = food.IsArchived;
    [ObservableProperty] public partial bool IsFavorite { get; set; } = food.IsFavorite;
}

public sealed record FavoriteMealRow(Guid Id, string Name, MealType Meal, string MealName, string Details, string Warning)
{
    public bool HasWarning => Warning.Length > 0;

    public static FavoriteMealRow From(FavoriteMealView meal) => new(meal.Id, meal.Name, meal.Meal, NutritionText.MealName(meal.Meal),
        NutritionText.FavoriteMealDetails(meal),
        meal.Items.Any(i => i.FoodArchived) ? "Inclui alimento arquivado (continua podendo ser registrado)." : "");
}

public sealed record PastMealRow(DateOnly Date, MealType Meal, string Title, string Details)
{
    public static PastMealRow From(PastMeal meal) => new(meal.Date, meal.Meal, NutritionText.PastMealTitle(meal), NutritionText.PastMealDetails(meal));
}

/// <summary>Botão de registro rápido de água (a coluna posiciona os botões lado a lado).</summary>
public sealed record QuickWaterItem(int Ml, string Label, int Column);

public sealed record WaterEntryRow(Guid Id, int AmountMl, TimeOnly Time, string Amount, string TimeText, bool IsSample)
{
    public static WaterEntryRow From(WaterEntryItem e)
    {
        var local = TimeOnly.FromDateTime(e.LoggedAt.ToLocalTime());
        return new WaterEntryRow(e.Id, e.AmountMl, local, NutritionText.Ml(e.AmountMl), Labels.Time(e.LoggedAt), e.IsSample);
    }
}

/// <summary>Dia numa lista de histórico (água ou balanço).</summary>
public sealed record NutritionDayRow(DateOnly Date, string Day, string Month, string Main, string Details)
{
    public bool HasDetails => Details.Length > 0;

    public static NutritionDayRow Create(DateOnly date, string main, string details) =>
        new(date, date.Day.ToString(CultureInfo.InvariantCulture), date.ToString("MMM", Labels.Culture), main, details);
}

// ---------- Base das telas de um dia ----------

/// <summary>
/// Tela de um dia da alimentação (diário, detalhes, água e balanço): data escolhida, dia anterior e seguinte, sem dias futuros.
/// Trocar de dia recarrega a tela; uma carga que termina depois de outra troca de dia é descartada.
/// </summary>
public abstract partial class NutritionDayViewModel(AppServices services) : BaseViewModel(services), IQueryAttributable
{
    private bool _loaded;
    private int _version;

    public DateTime MinDate { get; } = new(1900, 1, 1);
    public DateTime MaxDate => DateTime.Today;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToday))]
    [NotifyCanExecuteChangedFor(nameof(NextDayCommand))]
    public partial DateTime? Date { get; set; } = DateTime.Today;

    [ObservableProperty] public partial string DayTitle { get; set; } = "";

    public bool IsToday => SelectedDay >= Today;

    protected static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    protected DateOnly SelectedDay => DateOnly.FromDateTime(Date ?? DateTime.Today);

    public virtual void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (NutritionQuery.GetDate(query) is { } date) Date = (date > Today ? Today : date).ToDateTime(TimeOnly.MinValue);
    }

    protected override Task LoadAsync()
    {
        _loaded = true;
        return ReloadAsync();
    }

    /// <summary>Carrega o dia; quando <paramref name="isCurrent"/> devolve falso, outro dia foi escolhido e o resultado é descartado.</summary>
    protected abstract Task LoadDayAsync(DateOnly day, Func<bool> isCurrent);

    protected Task ReloadAsync()
    {
        var version = ++_version;
        var day = SelectedDay;
        DayTitle = NutritionText.DayTitle(day, Today);
        return LoadDayAsync(day, () => version == _version);
    }

    partial void OnDateChanged(DateTime? value)
    {
        if (_loaded) _ = RunAsync(ReloadAsync, showBusy: false);
    }

    [RelayCommand]
    private void PreviousDay() => Date = SelectedDay.AddDays(-1).ToDateTime(TimeOnly.MinValue);

    [RelayCommand(CanExecute = nameof(CanGoToNextDay))]
    private void NextDay() => Date = SelectedDay.AddDays(1).ToDateTime(TimeOnly.MinValue);

    private bool CanGoToNextDay() => SelectedDay < Today;

    [RelayCommand]
    private void GoToToday() => Date = DateTime.Today;

    /// <summary>Parâmetros com o dia escolhido.</summary>
    protected Dictionary<string, object> DayParams(params (string Key, object Value)[] more) => Params([NutritionQuery.Date(SelectedDay), .. more]);
}

// ---------- Diário alimentar ----------

/// <summary>Diário alimentar do dia: consumo e metas, as oito refeições, água e atalhos.</summary>
public sealed partial class FoodDiaryViewModel(AppServices services, NutritionService nutrition, HydrationService hydration, FoodService foods)
    : NutritionDayViewModel(services)
{
    // Dados recebidos pela sincronização com a tela aberta: recarrega.
    protected override bool ReloadsAfterSync => true;

    [ObservableProperty] public partial string CaloriesText { get; set; } = "";
    [ObservableProperty] public partial string CaloriesGoalText { get; set; } = "";
    [ObservableProperty] public partial bool HasCalorieGoal { get; set; }
    [ObservableProperty] public partial double CaloriesFraction { get; set; }
    [ObservableProperty] public partial string WaterText { get; set; } = "";
    [ObservableProperty] public partial string WaterGoalText { get; set; } = "";
    [ObservableProperty] public partial bool ShowLibraryNote { get; set; }

    public string LibraryNote => NutritionText.LibraryNote;
    public ObservableCollection<NutrientRow> Nutrients { get; } = [];
    public ObservableCollection<MealRow> Meals { get; } = [];

    protected override async Task LoadDayAsync(DateOnly day, Func<bool> isCurrent)
    {
        var food = await nutrition.GetDayAsync(day);
        var water = await hydration.GetOverviewAsync(day);
        var customFoods = await foods.CountCustomAsync();
        if (!isCurrent()) return;

        var calories = food.Progress(Nutrient.Energy);
        CaloriesText = NutritionText.Kcal(calories.Consumed);
        CaloriesGoalText = NutritionText.GoalLine(Nutrient.Energy, calories);
        HasCalorieGoal = calories.Goal is > 0;
        CaloriesFraction = NutrientRow.FractionOf(calories);
        Nutrients.Clear();
        foreach (var nutrient in NutritionCalculator.Nutrients.Where(n => n != Nutrient.Energy))
            Nutrients.Add(NutrientRow.From(food, nutrient));
        Meals.Clear();
        foreach (var meal in food.Meals) Meals.Add(MealRow.From(meal));
        WaterText = NutritionText.WaterProgress(water.Day);
        WaterGoalText = NutritionText.WaterGoalLine(water.Day);
        ShowLibraryNote = customFoods == 0;
    }

    [RelayCommand]
    private Task AddFood(MealRow meal) => Navigation.GoToAsync(nameof(FoodsPage), DayParams(NutritionQuery.Meal(meal.Meal)));

    [RelayCommand]
    private Task OpenEntry(FoodEntryRow entry) => Navigation.GoToAsync(nameof(FoodEntryPage), Params(("id", entry.Id)));

    [RelayCommand]
    private async Task MealOptions(MealRow meal)
    {
        const string add = "Adicionar alimento", past = "Reutilizar refeição anterior", favorite = "Aplicar refeição favorita",
            save = "Salvar como refeição favorita", copy = "Copiar para outra refeição";
        var options = new List<string> { add, past, favorite };
        if (meal.HasEntries) options.AddRange([save, copy]);
        switch (await Dialogs.ChooseAsync(meal.Name, options))
        {
            case add: await AddFood(meal); break;
            case past: await Navigation.GoToAsync(nameof(MealsPage), DayParams(NutritionQuery.Meal(meal.Meal), ("show", "past"))); break;
            case favorite: await Navigation.GoToAsync(nameof(MealsPage), DayParams(NutritionQuery.Meal(meal.Meal), ("show", "favorites"))); break;
            case save: await SaveFavoriteAsync(meal); break;
            case copy: await CopyToMealAsync(meal); break;
        }
    }

    private async Task SaveFavoriteAsync(MealRow meal)
    {
        var name = await Dialogs.PromptAsync("Salvar refeição favorita", "Nome da refeição favorita:", meal.Name, "Salvar",
            maxLength: FavoriteMeal.NameMaxLength, placeholder: "Ex.: Café da manhã de sempre");
        if (name is null) return;
        await RunAsync(async () =>
        {
            await nutrition.SaveFavoriteMealAsync(SelectedDay, meal.Meal, name);
            Services.Haptics.Success();
            await Dialogs.ToastAsync($"Refeição favorita salva: {name.Trim()}");
        });
    }

    private async Task CopyToMealAsync(MealRow meal)
    {
        var targets = NutritionText.Meals.Where(m => m != meal.Meal).ToList();
        var choice = await Dialogs.ChooseAsync($"Copiar {meal.Name} para", targets.Select(NutritionText.MealName));
        if (choice is null) return;
        var target = targets.First(m => NutritionText.MealName(m) == choice);
        await RunAsync(async () =>
        {
            var count = await nutrition.CopyMealAsync(SelectedDay, meal.Meal, SelectedDay, target);
            Services.Haptics.Success();
            await Dialogs.ToastAsync($"{NutritionText.MealName(target)}: {Labels.Count(count, "alimento copiado", "alimentos copiados")}");
            await ReloadAsync();
        });
    }

    [RelayCommand]
    private Task OpenDetails() => Navigation.GoToAsync(nameof(NutritionDetailsPage), DayParams());

    [RelayCommand]
    private Task OpenWater() => Navigation.GoToAsync(nameof(HydrationPage), DayParams());

    [RelayCommand]
    private Task OpenEnergy() => Navigation.GoToAsync(nameof(EnergyBalancePage), DayParams());

    [RelayCommand]
    private Task OpenFoods() => Navigation.GoToAsync(nameof(FoodsPage));

    [RelayCommand]
    private Task CreateFood() => Navigation.GoToAsync(nameof(FoodEditPage));

    [RelayCommand]
    private Task OpenFavoriteMeals() => Navigation.GoToAsync(nameof(MealsPage));

    [RelayCommand]
    private Task OpenGoals() => Navigation.GoToAsync(nameof(DailyGoalsPage));
}

// ---------- Alimentos ----------

/// <summary>
/// Alimentos cadastrados. Sem refeição de destino, a lista serve para cuidar dos alimentos (abrir, favoritar, arquivados);
/// com destino (dia e refeição), tocar num alimento abre o registro da quantidade nessa refeição.
/// </summary>
public sealed partial class FoodsViewModel(AppServices services, FoodService foods, NutritionService nutrition)
    : BaseViewModel(services), IQueryAttributable
{
    private const int AllFilter = 0, FavoritesFilter = 1, RecentFilter = 2, ArchivedFilter = 3;
    private readonly Debouncer _searchDebounce = new(TimeSpan.FromMilliseconds(250));
    private ObservableCollection<ChipItem>? _filters;
    private IReadOnlyList<FoodItem> _all = [];
    private IReadOnlyList<FoodItem> _recent = [];
    private DateOnly _date = DateOnly.FromDateTime(DateTime.Today);
    private MealType? _meal;
    private bool _filterChosen;

    public ObservableCollection<ChipItem> Filters => _filters ??= ChipItem.Create(SelectFilterCommand,
        ("Todos", AllFilter, true), ("Favoritos", FavoritesFilter, false), ("Recentes", RecentFilter, false), ("Arquivados", ArchivedFilter, false));

    public IReadOnlyList<string> CategoryNames { get; } =
        new[] { "Todas as categorias" }.Concat(NutritionText.Categories.Select(NutritionText.CategoryName)).ToList();

    public string LibraryNote => NutritionText.LibraryNote;
    public ObservableCollection<FoodRow> Items { get; } = [];

    [ObservableProperty] public partial string PageTitle { get; set; } = "Alimentos";
    [ObservableProperty] public partial bool IsPicking { get; set; }
    [ObservableProperty] public partial string TargetTitle { get; set; } = "";
    [ObservableProperty] public partial string TargetSummary { get; set; } = "";
    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial int CategoryIndex { get; set; }
    [ObservableProperty] public partial string CountText { get; set; } = "";
    [ObservableProperty] public partial string EmptyText { get; set; } = "";
    [ObservableProperty] public partial bool HasAnyFood { get; set; }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (NutritionQuery.GetMeal(query) is not { } meal) return;
        _meal = meal;
        _date = NutritionQuery.GetDate(query) ?? DateOnly.FromDateTime(DateTime.Today);
        IsPicking = true;
        PageTitle = "Adicionar alimento";
        TargetTitle = NutritionText.MealOnDay(meal, _date, DateOnly.FromDateTime(DateTime.Today));
        // Ao escolher o que registrar, os arquivados não aparecem.
        if (Filters.FirstOrDefault(c => c.Value == ArchivedFilter) is { } archived) Filters.Remove(archived);
    }

    protected override async Task LoadAsync()
    {
        _all = await foods.SearchAsync(new FoodFilter(IncludeArchived: true));
        _recent = await foods.GetRecentAsync();
        HasAnyFood = _all.Count > 0;
        if (_meal is { } meal)
        {
            var day = await nutrition.GetDayAsync(_date);
            TargetSummary = NutritionText.MealSummary(day.Meal(meal));
            // Para registrar, os recentes costumam ser o atalho mais útil.
            if (!_filterChosen && _recent.Count > 0) ChipItem.SelectOnly(Filters, Filters.First(c => c.Value == RecentFilter));
        }
        Apply();
    }

    partial void OnSearchTextChanged(string value) => _searchDebounce.Run(() =>
    {
        Apply();
        return Task.CompletedTask;
    });

    partial void OnCategoryIndexChanged(int value) => Apply();

    [RelayCommand]
    private void SelectFilter(ChipItem chip)
    {
        _filterChosen = true;
        ChipItem.SelectOnly(Filters, chip);
        Apply();
    }

    private void Apply()
    {
        var filter = Filters.FirstOrDefault(c => c.IsSelected)?.Value ?? AllFilter;
        FoodCategory? category = CategoryIndex > 0 ? NutritionText.Categories[CategoryIndex - 1] : null;
        var source = filter == RecentFilter ? _recent : _all;
        var filtered = source.Where(f =>
                (filter == ArchivedFilter ? f.IsArchived : !f.IsArchived)
                && (filter != FavoritesFilter || f.IsFavorite)
                && (category is null || f.Category == category)
                && SearchNormalizer.Matches($"{f.Name} {f.Description}", SearchText))
            .ToList();
        Items.Clear();
        foreach (var food in filtered) Items.Add(new FoodRow(food));
        CountText = Labels.Count(filtered.Count, "alimento", "alimentos");
        EmptyText = !HasAnyFood
            ? "Nenhum alimento cadastrado ainda."
            : filter switch
            {
                FavoritesFilter => "Nenhum alimento favorito com esses filtros. Toque na estrela de um alimento para favoritá-lo.",
                RecentFilter => "Nenhum alimento registrado recentemente com esses filtros.",
                ArchivedFilter => "Nenhum alimento arquivado.",
                _ => "Nenhum alimento encontrado com esses filtros."
            };
    }

    [RelayCommand]
    private Task Open(FoodRow food) => _meal is { } meal
        ? Navigation.GoToAsync(nameof(FoodEntryPage), Params(("foodId", food.Id), NutritionQuery.Date(_date), NutritionQuery.Meal(meal)))
        : Navigation.GoToAsync(nameof(FoodEditPage), Params(("id", food.Id)));

    /// <summary>Novo alimento; ao escolher o que registrar, o cadastro segue direto para a quantidade.</summary>
    [RelayCommand]
    private Task Create() => _meal is { } meal
        ? Navigation.GoToAsync(nameof(FoodEditPage), Params(NutritionQuery.Date(_date), NutritionQuery.Meal(meal)))
        : Navigation.GoToAsync(nameof(FoodEditPage));

    [RelayCommand]
    private Task ToggleFavorite(FoodRow food) => RunAsync(async () =>
    {
        food.IsFavorite = await foods.ToggleFavoriteAsync(food.Id);
        Services.Haptics.Tap();
        _all = await foods.SearchAsync(new FoodFilter(IncludeArchived: true));
        _recent = await foods.GetRecentAsync();
    }, showBusy: false);

    [RelayCommand]
    private Task OpenFavoriteMeals() => _meal is { } meal
        ? Navigation.GoToAsync(nameof(MealsPage), Params(NutritionQuery.Date(_date), NutritionQuery.Meal(meal), ("show", "favorites")))
        : Navigation.GoToAsync(nameof(MealsPage));

    [RelayCommand]
    private Task Done() => Navigation.GoBackAsync();
}

/// <summary>Cadastro e edição de alimento personalizado; alimento da biblioteca só para consulta.</summary>
public sealed partial class FoodEditViewModel(AppServices services, FoodService foods) : BaseViewModel(services), IQueryAttributable
{
    private Guid? _id;
    private DateOnly? _date;
    private MealType? _meal;
    private bool _loaded;

    public IReadOnlyList<string> CategoryNames { get; } = NutritionText.Categories.Select(NutritionText.CategoryName).ToList();
    public IReadOnlyList<string> UnitNames { get; } = NutritionText.Units.Select(NutritionText.UnitName).ToList();

    [ObservableProperty] public partial string PageTitle { get; set; } = "Novo alimento";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanRemove))] public partial bool IsEditing { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanRemove))] public partial bool IsReadOnly { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanRemove))] public partial bool IsArchived { get; set; }
    public bool CanEdit => !IsReadOnly;
    public bool CanRemove => IsEditing && !IsArchived;

    [ObservableProperty] public partial string NameText { get; set; } = "";
    [ObservableProperty] public partial int CategoryIndex { get; set; } = -1;
    [ObservableProperty] public partial string DescriptionText { get; set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ValuesCaption))] public partial int UnitIndex { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ValuesCaption))] public partial string ReferenceText { get; set; } = "100";
    [ObservableProperty] public partial string EnergyText { get; set; } = "";
    [ObservableProperty] public partial string ProteinText { get; set; } = "";
    [ObservableProperty] public partial string CarbsText { get; set; } = "";
    [ObservableProperty] public partial string FatText { get; set; } = "";
    [ObservableProperty] public partial string FiberText { get; set; } = "";
    [ObservableProperty] public partial bool HasEntries { get; set; }
    [ObservableProperty] public partial string UpdateEntriesText { get; set; } = "";
    [ObservableProperty] public partial bool UpdateEntries { get; set; }
    [ObservableProperty] public partial string ReadOnlySummary { get; set; } = "";
    [ObservableProperty] public partial string ReadOnlyDetails { get; set; } = "";
    [ObservableProperty] public partial string RemoveText { get; set; } = "Excluir alimento";

    public string LibraryNote => NutritionText.LibraryNote;

    private FoodUnit SelectedUnit => UnitIndex >= 0 && UnitIndex < NutritionText.Units.Count ? NutritionText.Units[UnitIndex] : FoodUnit.Gram;

    /// <summary>De que quantidade são os valores digitados.</summary>
    public string ValuesCaption => NumberParser.ParseAmount(ReferenceText) is { } amount && amount > 0
        ? $"Digite os valores de {NutritionText.Amount(amount, SelectedUnit)}, como no rótulo ou na tabela de composição. Só as calorias são obrigatórias; deixe vazio o que não souber (vazio não é zero)."
        : "Digite os valores da quantidade de referência. Só as calorias são obrigatórias; deixe vazio o que não souber (vazio não é zero).";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var id = GetGuid(query, "id");
        _id = id == Guid.Empty ? null : id;
        _meal = NutritionQuery.GetMeal(query);
        _date = NutritionQuery.GetDate(query);
    }

    protected override async Task LoadAsync()
    {
        if (_loaded) return; // o que foi digitado não se perde quando a tela reaparece
        _loaded = true;
        if (_id is not { } id) return;
        var food = await foods.GetAsync(id);
        if (food is null)
        {
            await Dialogs.AlertAsync("Não encontrado", "Este alimento não existe mais.");
            await Navigation.GoBackAsync();
            return;
        }
        IsEditing = true;
        IsReadOnly = !food.IsCustom;
        IsArchived = food.IsArchived;
        PageTitle = food.IsCustom ? "Editar alimento" : "Alimento da biblioteca";
        NameText = food.Name;
        CategoryIndex = IndexOf(NutritionText.Categories, food.Category);
        DescriptionText = food.Description ?? "";
        UnitIndex = IndexOf(NutritionText.Units, food.Unit);
        ReferenceText = NumberParser.FormatExact(food.ReferenceAmount);
        EnergyText = NumberParser.FormatExact(food.Nutrients.EnergyKcal);
        ProteinText = NumberParser.FormatExact(food.Nutrients.ProteinG);
        CarbsText = NumberParser.FormatExact(food.Nutrients.CarbsG);
        FatText = NumberParser.FormatExact(food.Nutrients.FatG);
        FiberText = NumberParser.FormatExact(food.Nutrients.FiberG);
        ReadOnlySummary = $"{NutritionText.CategoryName(food.Category)} · {NutritionText.PerReference(food.ReferenceAmount, food.Unit)}";
        ReadOnlyDetails = string.Join("\n", NutritionCalculator.Nutrients.Select(n =>
            $"{NutritionText.NutrientName(n)}: {NutritionText.Value(n, food.Nutrients[n])}"));
        RemoveText = food.IsCustom ? "Excluir alimento" : "Arquivar alimento";
        var entries = await foods.CountEntriesAsync(id);
        HasEntries = entries > 0 && food.IsCustom;
        UpdateEntriesText = $"Corrigir também {Labels.Count(entries, "registro já feito", "registros já feitos")} com este alimento";
    }

    private static int IndexOf<T>(IReadOnlyList<T> list, T value)
    {
        for (var i = 0; i < list.Count; i++)
            if (EqualityComparer<T>.Default.Equals(list[i], value)) return i;
        return -1;
    }

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        if (IsReadOnly) return; // alimento da biblioteca: só para consulta
        var errors = new List<string>();
        decimal? Amount(string text, string name, bool required)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                if (required) errors.Add($"{name}: informe o valor.");
                return null;
            }
            var value = NumberParser.ParseAmount(text);
            if (value is null) errors.Add($"{name}: digite um número.");
            return value;
        }
        var reference = Amount(ReferenceText, "Quantidade de referência", required: true);
        var energy = Amount(EnergyText, "Calorias", required: true);
        var protein = Amount(ProteinText, "Proteínas", required: false);
        var carbs = Amount(CarbsText, "Carboidratos", required: false);
        var fat = Amount(FatText, "Gorduras", required: false);
        var fiber = Amount(FiberText, "Fibras", required: false);
        if (errors.Count > 0) throw new ValidationException(errors);

        var category = CategoryIndex >= 0 && CategoryIndex < NutritionText.Categories.Count ? NutritionText.Categories[CategoryIndex] : default;
        var input = new FoodInput(NameText, category, DescriptionText, SelectedUnit, reference!.Value, energy!.Value, protein, carbs, fat, fiber);
        if (_id is { } id)
        {
            var updated = await foods.UpdateAsync(id, input, HasEntries && UpdateEntries);
            Services.Haptics.Success();
            await Dialogs.ToastAsync(updated > 0
                ? $"Alimento salvo · {Labels.Count(updated, "registro corrigido", "registros corrigidos")}"
                : "Alimento salvo");
            await Navigation.GoBackAsync();
            return;
        }

        var created = await foods.CreateAsync(input);
        Services.Haptics.Success();
        await Dialogs.ToastAsync("Alimento cadastrado");
        if (_meal is { } meal)
            // Veio da escolha do que registrar: segue para a quantidade no lugar deste cadastro.
            await Navigation.GoToAsync($"../{nameof(FoodEntryPage)}",
                Params(("foodId", created), NutritionQuery.Date(_date ?? DateOnly.FromDateTime(DateTime.Today)), NutritionQuery.Meal(meal)));
        else
            await Navigation.GoBackAsync();
    });

    [RelayCommand]
    private Task Remove() => RunAsync(async () =>
    {
        if (_id is not { } id) return;
        var message = IsReadOnly
            ? "O alimento sai das listas deste perfil. Os registros já feitos continuam no diário, e você pode restaurá-lo em Arquivados."
            : "Se o alimento já foi usado no diário ou numa refeição favorita, ele é arquivado: sai das listas e os registros continuam "
              + "como estão. Se nunca foi usado, é apagado.";
        if (!await Dialogs.ConfirmAsync(IsReadOnly ? "Arquivar alimento?" : "Excluir alimento?", message, IsReadOnly ? "Arquivar" : "Excluir"))
            return;
        var result = await foods.DeleteOrArchiveAsync(id);
        await Dialogs.ToastAsync(result == FoodRemoval.Deleted ? "Alimento apagado" : "Alimento arquivado: os registros continuam no diário");
        await Navigation.GoBackAsync();
    });

    [RelayCommand]
    private Task Restore() => RunAsync(async () =>
    {
        if (_id is not { } id) return;
        await foods.RestoreAsync(id);
        IsArchived = false;
        Services.Haptics.Success();
        await Dialogs.ToastAsync("Alimento restaurado");
    });
}

/// <summary>
/// Registro de um alimento no diário: quantidade (na unidade do alimento), refeição e dia, com os nutrientes calculados na hora.
/// Ao editar, os valores são os copiados do alimento quando ele foi registrado.
/// </summary>
public sealed partial class FoodEntryViewModel(AppServices services, FoodService foods, NutritionService nutrition)
    : BaseViewModel(services), IQueryAttributable
{
    private Guid? _id;
    private Guid _foodId;
    private bool _loaded;
    private NutrientValues _reference;
    private decimal _referenceAmount = 1;
    private FoodUnit _unit = FoodUnit.Gram;

    public DateTime MinDate { get; } = new(1900, 1, 1);
    public DateTime MaxDate => DateTime.Today;
    public IReadOnlyList<string> MealNames { get; } = NutritionText.Meals.Select(NutritionText.MealName).ToList();
    public ObservableCollection<SummaryLine> Preview { get; } = [];

    [ObservableProperty] public partial string PageTitle { get; set; } = "Registrar alimento";
    [ObservableProperty] public partial bool IsEditing { get; set; }
    [ObservableProperty] public partial string FoodName { get; set; } = "";
    [ObservableProperty] public partial string FoodDetails { get; set; } = "";
    [ObservableProperty] public partial string QuantityText { get; set; } = "";
    [ObservableProperty] public partial string QuantityLabel { get; set; } = "QUANTIDADE";
    [ObservableProperty] public partial int MealIndex { get; set; }
    [ObservableProperty] public partial DateTime? Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial string PreviewTitle { get; set; } = "";
    [ObservableProperty] public partial bool HasPreview { get; set; }
    [ObservableProperty] public partial string Note { get; set; } = "";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var id = GetGuid(query, "id");
        _id = id == Guid.Empty ? null : id;
        _foodId = GetGuid(query, "foodId");
        if (NutritionQuery.GetMeal(query) is { } meal) MealIndex = Math.Max(0, NutritionText.Meals.ToList().IndexOf(meal));
        else MealIndex = Math.Max(0, NutritionText.Meals.ToList().IndexOf(NutritionText.SuggestedMeal(TimeOnly.FromDateTime(DateTime.Now))));
        if (NutritionQuery.GetDate(query) is { } date) Date = date.ToDateTime(TimeOnly.MinValue);
    }

    protected override async Task LoadAsync()
    {
        if (_loaded) return; // a quantidade digitada não se perde quando a tela reaparece
        _loaded = true;
        if (_id is { } id)
        {
            var entry = await nutrition.GetEntryAsync(id);
            if (entry is null)
            {
                await NotFoundAsync("Este registro não existe mais.");
                return;
            }
            IsEditing = true;
            PageTitle = "Editar registro";
            _foodId = entry.FoodId;
            Show(entry.FoodName, entry.ReferenceNutrients, entry.ReferenceAmount, entry.Unit);
            QuantityText = NumberParser.FormatExact(entry.Quantity);
            MealIndex = Math.Max(0, NutritionText.Meals.ToList().IndexOf(entry.Meal));
            Date = entry.Date.ToDateTime(TimeOnly.MinValue);
            Note = "Os valores foram copiados do alimento quando você o registrou. Para corrigi-los, edite o alimento e marque "
                   + "a correção dos registros já feitos.";
            return;
        }

        var food = await foods.GetAsync(_foodId);
        if (food is null)
        {
            await NotFoundAsync("Este alimento não existe mais.");
            return;
        }
        Show(food.Name, food.Nutrients, food.ReferenceAmount, food.Unit);
        QuantityText = NumberParser.FormatExact(food.ReferenceAmount);
        Note = food.IsArchived ? "Este alimento está arquivado: o registro funciona normalmente." : "";
    }

    private async Task NotFoundAsync(string message)
    {
        await Dialogs.AlertAsync("Não encontrado", message);
        await Navigation.GoBackAsync();
    }

    private void Show(string name, NutrientValues reference, decimal referenceAmount, FoodUnit unit)
    {
        FoodName = name;
        _reference = reference;
        _referenceAmount = referenceAmount;
        _unit = unit;
        FoodDetails = $"{NutritionText.Kcal(reference.EnergyKcal)} {NutritionText.PerReference(referenceAmount, unit)} · {NutritionText.Macros(reference)}";
        QuantityLabel = $"QUANTIDADE ({NutritionText.UnitSymbol(unit).ToUpperInvariant()})"; // rótulo em caixa alta, como "PESO (KG)"
        UpdatePreview();
    }

    partial void OnQuantityTextChanged(string value) => UpdatePreview();

    private void UpdatePreview()
    {
        Preview.Clear();
        var quantity = NumberParser.ParseAmount(QuantityText);
        HasPreview = quantity is > 0 && _referenceAmount > 0;
        if (!HasPreview) return;
        var values = NutritionCalculator.ForQuantity(_reference, _referenceAmount, quantity!.Value);
        PreviewTitle = $"Em {NutritionText.Amount(quantity.Value, _unit)}";
        foreach (var nutrient in NutritionCalculator.Nutrients)
            Preview.Add(new SummaryLine(NutritionText.NutrientName(nutrient), NutritionText.Value(nutrient, values[nutrient])));
    }

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        var quantity = NumberParser.ParseAmount(QuantityText) ?? throw new ValidationException(["Quantidade: digite um número."]);
        var meal = NutritionText.Meals[Math.Clamp(MealIndex, 0, NutritionText.Meals.Count - 1)];
        var date = DateOnly.FromDateTime(Date ?? DateTime.Today);
        if (_id is { } id) await nutrition.UpdateEntryAsync(id, new FoodEntryUpdate(date, meal, quantity));
        else await nutrition.AddEntryAsync(new FoodEntryInput(date, meal, _foodId, quantity));
        Services.Haptics.Success();
        await Dialogs.ToastAsync(IsEditing ? "Registro salvo" : $"{NutritionText.MealName(meal)}: {FoodName} registrado");
        await Navigation.GoBackAsync();
    });

    [RelayCommand]
    private Task Delete() => RunAsync(async () =>
    {
        if (_id is not { } id) return;
        if (!await Dialogs.ConfirmAsync("Excluir registro?", $"{FoodName} sai do diário deste dia.", "Excluir")) return;
        await nutrition.DeleteEntryAsync(id);
        await Dialogs.ToastAsync("Registro excluído");
        await Navigation.GoBackAsync();
    });

    [RelayCommand]
    private Task OpenFood() => Navigation.GoToAsync(nameof(FoodEditPage), Params(("id", _foodId)));
}

// ---------- Refeições ----------

/// <summary>
/// Refeições favoritas e refeições anteriores. Com destino (dia e refeição), tocar numa delas registra os alimentos nesse
/// destino; sem destino, a tela cuida das favoritas (registrar hoje, renomear, excluir).
/// </summary>
public sealed partial class MealsViewModel(AppServices services, NutritionService nutrition) : BaseViewModel(services), IQueryAttributable
{
    private const int FavoritesSegment = 0, PastSegment = 1;
    private ObservableCollection<ChipItem>? _segments;
    private DateOnly _date = DateOnly.FromDateTime(DateTime.Today);
    private MealType? _meal;

    public ObservableCollection<ChipItem> Segments => _segments ??= ChipItem.Create(SelectSegmentCommand,
        ("Favoritas", FavoritesSegment, true), ("Anteriores", PastSegment, false));

    public ObservableCollection<FavoriteMealRow> Favorites { get; } = [];
    public ObservableCollection<PastMealRow> PastMeals { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFavorites), nameof(IsPast))]
    public partial int Segment { get; set; }

    public bool IsFavorites => Segment == FavoritesSegment;
    public bool IsPast => Segment == PastSegment;

    [ObservableProperty] public partial string PageTitle { get; set; } = "Refeições favoritas";
    [ObservableProperty] public partial bool HasTarget { get; set; }
    [ObservableProperty] public partial string TargetTitle { get; set; } = "";
    [ObservableProperty] public partial bool HasFavorites { get; set; }
    [ObservableProperty] public partial bool HasPastMeals { get; set; }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (NutritionQuery.GetMeal(query) is not { } meal) return;
        _meal = meal;
        _date = NutritionQuery.GetDate(query) ?? DateOnly.FromDateTime(DateTime.Today);
        HasTarget = true;
        PageTitle = "Reutilizar refeição";
        TargetTitle = $"Registrar em: {NutritionText.MealOnDay(meal, _date, DateOnly.FromDateTime(DateTime.Today))}";
        if (query.TryGetValue("show", out var show) && show?.ToString() == "past")
        {
            ChipItem.SelectOnly(Segments, Segments.First(c => c.Value == PastSegment));
            Segment = PastSegment;
        }
    }

    protected override async Task LoadAsync()
    {
        Favorites.Clear();
        foreach (var favorite in await nutrition.ListFavoriteMealsAsync()) Favorites.Add(FavoriteMealRow.From(favorite));
        HasFavorites = Favorites.Count > 0;
        PastMeals.Clear();
        if (_meal is { } target)
            // A própria refeição de destino fica de fora (copiá-la sobre si mesma só duplicaria os registros).
            foreach (var past in await nutrition.ListPastMealsAsync(DateOnly.FromDateTime(DateTime.Today)))
                if (past.Date != _date || past.Meal != target) PastMeals.Add(PastMealRow.From(past));
        HasPastMeals = PastMeals.Count > 0;
    }

    [RelayCommand]
    private void SelectSegment(ChipItem chip)
    {
        ChipItem.SelectOnly(Segments, chip);
        Segment = chip.Value;
    }

    [RelayCommand]
    private Task UseFavorite(FavoriteMealRow favorite) => _meal is { } meal
        ? RunAsync(async () =>
        {
            var count = await nutrition.ApplyFavoriteMealAsync(favorite.Id, _date, meal);
            Services.Haptics.Success();
            await Dialogs.ToastAsync($"{NutritionText.MealName(meal)}: {Labels.Count(count, "alimento registrado", "alimentos registrados")}");
            await Navigation.GoBackAsync();
        })
        : FavoriteOptions(favorite);

    [RelayCommand]
    private async Task FavoriteOptions(FavoriteMealRow favorite)
    {
        const string registerToday = "Registrar hoje", rename = "Renomear", delete = "Excluir";
        var options = _meal is null ? new[] { registerToday, rename } : new[] { rename };
        switch (await Dialogs.ChooseAsync(favorite.Name, options, destructive: delete))
        {
            case registerToday: await RegisterTodayAsync(favorite); break;
            case rename: await RenameAsync(favorite); break;
            case delete: await DeleteAsync(favorite); break;
        }
    }

    private async Task RegisterTodayAsync(FavoriteMealRow favorite)
    {
        // A refeição salva vem primeiro; as demais seguem a ordem do dia.
        var meals = NutritionText.Meals.OrderBy(m => m != favorite.Meal).ToList();
        var choice = await Dialogs.ChooseAsync("Registrar hoje em", meals.Select(NutritionText.MealName));
        if (choice is null) return;
        var meal = meals.First(m => NutritionText.MealName(m) == choice);
        await RunAsync(async () =>
        {
            var count = await nutrition.ApplyFavoriteMealAsync(favorite.Id, DateOnly.FromDateTime(DateTime.Today), meal);
            Services.Haptics.Success();
            await Dialogs.ToastAsync($"{NutritionText.MealName(meal)}: {Labels.Count(count, "alimento registrado", "alimentos registrados")}");
        });
    }

    private async Task RenameAsync(FavoriteMealRow favorite)
    {
        var name = await Dialogs.PromptAsync("Renomear refeição favorita", "Novo nome:", favorite.Name, "Salvar", maxLength: FavoriteMeal.NameMaxLength);
        if (name is null) return;
        await RunAsync(async () =>
        {
            await nutrition.RenameFavoriteMealAsync(favorite.Id, name);
            await LoadAsync();
        });
    }

    private async Task DeleteAsync(FavoriteMealRow favorite)
    {
        if (!await Dialogs.ConfirmAsync("Excluir refeição favorita?",
                $"\"{favorite.Name}\" sai das refeições favoritas. Os registros já feitos com ela continuam no diário.", "Excluir"))
            return;
        await RunAsync(async () =>
        {
            await nutrition.DeleteFavoriteMealAsync(favorite.Id);
            await Dialogs.ToastAsync("Refeição favorita excluída");
            await LoadAsync();
        });
    }

    [RelayCommand]
    private Task UsePastMeal(PastMealRow past) => RunAsync(async () =>
    {
        if (_meal is not { } meal) return;
        var count = await nutrition.CopyMealAsync(past.Date, past.Meal, _date, meal);
        Services.Haptics.Success();
        await Dialogs.ToastAsync($"{NutritionText.MealName(meal)}: {Labels.Count(count, "alimento copiado", "alimentos copiados")}");
        await Navigation.GoBackAsync();
    });
}

// ---------- Detalhes nutricionais ----------

/// <summary>Detalhes nutricionais do dia (todos os nutrientes, distribuição e refeições) e os 30 dias até ele.</summary>
public sealed partial class NutritionDetailsViewModel(AppServices services, NutritionService nutrition) : NutritionDayViewModel(services)
{
    public ObservableCollection<NutrientRow> Nutrients { get; } = [];
    public ObservableCollection<MealDetailRow> Meals { get; } = [];
    public string CalculationNote => NutritionText.CalculationNote;
    public string MacroShareNote => NutritionText.MacroShareNote;

    [ObservableProperty] public partial bool HasEntries { get; set; }
    [ObservableProperty] public partial string MacroShare { get; set; } = "";
    [ObservableProperty] public partial bool HasMacroShare { get; set; }
    [ObservableProperty] public partial string HistoryTitle { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<StatItem> HistoryStats { get; set; } = [];
    [ObservableProperty] public partial bool HasHistoryChart { get; set; }
    [ObservableProperty] public partial ISeries[] CaloriesSeries { get; set; } = [];
    [ObservableProperty] public partial string CaloriesDescription { get; set; } = "";
    [ObservableProperty] public partial ICartesianAxis[] CaloriesX { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] CaloriesY { get; set; } = [];

    protected override async Task LoadDayAsync(DateOnly day, Func<bool> isCurrent)
    {
        var food = await nutrition.GetDayAsync(day);
        var history = await nutrition.GetHistoryAsync(day.AddDays(-(NutritionService.HistoryDays - 1)), day);
        if (!isCurrent()) return;

        HasEntries = food.HasEntries;
        Nutrients.Clear();
        foreach (var nutrient in NutritionCalculator.Nutrients) Nutrients.Add(NutrientRow.From(food, nutrient));
        MacroShare = NutritionText.MacroShare(food.Totals) ?? "";
        HasMacroShare = MacroShare.Length > 0;
        Meals.Clear();
        foreach (var meal in food.Meals.Where(m => !m.IsEmpty))
            Meals.Add(new MealDetailRow(NutritionText.MealName(meal.Meal), NutritionText.Kcal(meal.Totals.Energy.Amount),
                NutritionText.MacroTotals(meal.Totals)));

        HistoryTitle = $"{Labels.DateShort(history.From)} a {Labels.DateShort(history.To)}";
        string Average(Nutrient nutrient) => history.Average(nutrient) is { } avg ? NutritionText.Value(nutrient, avg) : "—";
        var stats = new List<StatItem>
        {
            new("Dias com registro", $"{history.DaysWithEntries} de {NutritionService.HistoryDays}", Icons.CalendarCheck),
            new("Média de calorias", Average(Nutrient.Energy), Icons.Fire),
            new("Média de proteínas", Average(Nutrient.Protein), Icons.ArmFlex),
            new("Média de fibras", Average(Nutrient.Fiber), Icons.Food)
        };
        if (history.DaysNearGoal(Nutrient.Energy) is { } near)
            stats.Add(new StatItem("Dias a até 10% da meta de calorias", $"{near} de {history.DaysWithEntries}", Icons.Target));
        HistoryStats = stats;
        HasHistoryChart = history.Days.Count > 0;
        CaloriesSeries = ChartFactory.Columns(history.Days.Select(d => (double)d.Totals.Energy.Amount), "Calorias", v => NutritionText.Kcal((decimal)v));
        CaloriesDescription = ChartText.Describe("Calorias por dia registrado", history.Days.Select(d => new ChartPoint(d.Date, (double)d.Totals.Energy.Amount)),
            ChartPeriod.Day, v => NutritionText.Kcal((decimal)v));
        CaloriesX = ChartFactory.LabelAxis(history.Days.Select(d => d.Date.ToString("dd/MM", Labels.Culture)).ToList());
        CaloriesY = ChartFactory.ValueAxis(v => $"{v:0}");
    }

    [RelayCommand]
    private Task OpenGoals() => Navigation.GoToAsync(nameof(DailyGoalsPage));
}

// ---------- Hidratação ----------

/// <summary>Água do dia: total e meta, registro rápido, correção dos registros e os 30 dias até o dia escolhido.</summary>
public sealed partial class HydrationViewModel(AppServices services, HydrationService hydration) : NutritionDayViewModel(services)
{
    // Dados recebidos pela sincronização com a tela aberta: recarrega.
    protected override bool ReloadsAfterSync => true;

    private WaterEntryRow? _editing;

    public IReadOnlyList<QuickWaterItem> QuickAmounts { get; } =
        HydrationRules.QuickAmountsMl.Select((ml, i) => new QuickWaterItem(ml, $"+{NutritionText.Ml(ml)}", i)).ToList();

    public ObservableCollection<WaterEntryRow> Entries { get; } = [];
    public ObservableCollection<NutritionDayRow> History { get; } = [];

    [ObservableProperty] public partial string TotalText { get; set; } = "";
    [ObservableProperty] public partial string GoalText { get; set; } = "";
    [ObservableProperty] public partial bool HasGoal { get; set; }
    [ObservableProperty] public partial double GoalFraction { get; set; }
    [ObservableProperty] public partial string CustomAmountText { get; set; } = "";
    [ObservableProperty] public partial bool HasEntries { get; set; }
    [ObservableProperty] public partial bool HasSamples { get; set; }
    [ObservableProperty] public partial bool IsEditingEntry { get; set; }
    [ObservableProperty] public partial string EditTitle { get; set; } = "";
    [ObservableProperty] public partial string EditAmountText { get; set; } = "";
    [ObservableProperty] public partial TimeSpan? EditTime { get; set; }
    [ObservableProperty] public partial string HistoryTitle { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<StatItem> Stats { get; set; } = [];
    [ObservableProperty] public partial bool HasHistory { get; set; }

    protected override async Task LoadDayAsync(DateOnly day, Func<bool> isCurrent)
    {
        var o = await hydration.GetOverviewAsync(day);
        if (!isCurrent()) return;
        CloseEditor();
        TotalText = NutritionText.Water(o.Day.TotalMl);
        GoalText = NutritionText.WaterGoalLine(o.Day);
        HasGoal = o.GoalMl is > 0;
        GoalFraction = NutrientRow.FractionOf(o.Day.Progress);
        Entries.Clear();
        foreach (var entry in o.Day.Entries) Entries.Add(WaterEntryRow.From(entry));
        HasEntries = Entries.Count > 0;
        HasSamples = o.Day.Entries.Any(e => e.IsSample);

        HistoryTitle = $"{Labels.DateShort(o.From)} a {Labels.DateShort(o.To)}";
        var stats = new List<StatItem>
        {
            new("Dias com registro", $"{o.History.Count} de {HydrationService.HistoryDays}", Icons.CalendarCheck),
            new("Média por dia registrado", o.AverageMl is { } avg ? NutritionText.Water(avg) : "—", Icons.Water)
        };
        if (o.DaysGoalReached is { } reached) stats.Add(new StatItem("Dias na meta", $"{reached} de {o.History.Count}", Icons.Target));
        Stats = stats;
        History.Clear();
        foreach (var d in o.History.OrderByDescending(d => d.Date))
            History.Add(NutritionDayRow.Create(d.Date, NutritionText.Water(d.Value),
                o.GoalMl is { } goal ? d.Value >= goal ? "Meta atingida" : $"Faltaram {NutritionText.Water(goal - d.Value)}" : ""));
        HasHistory = History.Count > 0;
    }

    [RelayCommand]
    private Task AddQuick(QuickWaterItem item) => RunAsync(async () =>
    {
        await hydration.AddAsync(SelectedDay, item.Ml);
        Services.Haptics.Success();
        await ReloadAsync();
    }, showBusy: false);

    [RelayCommand]
    private Task AddCustom() => RunAsync(async () =>
    {
        var ml = NumberParser.ParseInt(CustomAmountText) ?? throw new ValidationException(["Quantidade: digite um número inteiro de ml."]);
        await hydration.AddAsync(SelectedDay, ml);
        CustomAmountText = "";
        Services.Haptics.Success();
        await ReloadAsync();
    });

    [RelayCommand]
    private void EditEntry(WaterEntryRow entry)
    {
        _editing = entry;
        EditTitle = $"Registro das {entry.TimeText}";
        EditAmountText = entry.AmountMl.ToString(CultureInfo.InvariantCulture);
        EditTime = entry.Time.ToTimeSpan();
        IsEditingEntry = true;
    }

    [RelayCommand]
    private Task SaveEdit() => RunAsync(async () =>
    {
        if (_editing is not { } entry) return;
        var ml = NumberParser.ParseInt(EditAmountText) ?? throw new ValidationException(["Quantidade: digite um número inteiro de ml."]);
        await hydration.UpdateAsync(entry.Id, ml, TimeOnly.FromTimeSpan(EditTime ?? entry.Time.ToTimeSpan()));
        Services.Haptics.Success();
        await Dialogs.ToastAsync("Registro de água salvo");
        await ReloadAsync();
    });

    [RelayCommand]
    private Task DeleteEdit() => RunAsync(async () =>
    {
        if (_editing is not { } entry) return;
        if (!await Dialogs.ConfirmAsync("Excluir registro de água?", $"{entry.Amount} às {entry.TimeText} sai do dia.", "Excluir")) return;
        await hydration.DeleteAsync(entry.Id);
        await Dialogs.ToastAsync("Registro de água excluído");
        await ReloadAsync();
    });

    [RelayCommand]
    private void CancelEdit() => CloseEditor();

    private void CloseEditor()
    {
        _editing = null;
        IsEditingEntry = false;
    }

    [RelayCommand]
    private void OpenHistoryDay(NutritionDayRow row) => Date = row.Date.ToDateTime(TimeOnly.MinValue);

    [RelayCommand]
    private Task OpenGoals() => Navigation.GoToAsync(nameof(DailyGoalsPage));
}

// ---------- Balanço energético ----------

/// <summary>
/// Balanço energético estimado do dia: metabolismo basal, energia ativa (com a origem), gasto total, consumo e saldo, mais os
/// 14 dias até ele. Tudo o que é calculado aparece como estimativa, com o que faltou para calcular.
/// </summary>
public sealed partial class EnergyBalanceViewModel(AppServices services, EnergyService energy, ProfileSession profileSession)
    : NutritionDayViewModel(services)
{
    public ObservableCollection<string> ActiveDetails { get; } = [];
    public ObservableCollection<NutritionDayRow> Days { get; } = [];
    public IReadOnlyList<string> HowItWorks => EnergyText.HowItWorks;
    public IReadOnlyList<string> References => EnergyText.References;
    public string EstimateNote => EnergyText.EstimateNote;
    public string AverageNote => EnergyText.AverageNote;
    public string NoActivityNote => EnergyText.NoActivityNote;

    [ObservableProperty] public partial string BasalValue { get; set; } = "";
    [ObservableProperty] public partial string BasalGaps { get; set; } = "";
    [ObservableProperty] public partial bool HasBasalGaps { get; set; }
    [ObservableProperty] public partial bool ShowWeightLink { get; set; }
    [ObservableProperty] public partial bool ShowProfileLink { get; set; }
    [ObservableProperty] public partial string WeightUsed { get; set; } = "";
    [ObservableProperty] public partial bool HasWeightUsed { get; set; }
    [ObservableProperty] public partial string ActiveValue { get; set; } = "";
    [ObservableProperty] public partial string ActiveMethod { get; set; } = "";
    [ObservableProperty] public partial bool HasActiveDetails { get; set; }
    [ObservableProperty] public partial bool HasNoActivity { get; set; }
    [ObservableProperty] public partial string TotalValue { get; set; } = "";
    [ObservableProperty] public partial string ConsumedValue { get; set; } = "";
    [ObservableProperty] public partial bool HasConsumed { get; set; }
    [ObservableProperty] public partial bool HasBalance { get; set; }
    [ObservableProperty] public partial string BalanceValue { get; set; } = "";
    [ObservableProperty] public partial string BalanceMeaning { get; set; } = "";
    [ObservableProperty] public partial string NoBalanceText { get; set; } = "";
    [ObservableProperty] public partial string AverageText { get; set; } = "";
    [ObservableProperty] public partial string GoalText { get; set; } = "";
    [ObservableProperty] public partial bool HasCalorieGoal { get; set; }
    [ObservableProperty] public partial string PeriodTitle { get; set; } = "";
    [ObservableProperty] public partial bool ShowHowItWorks { get; set; }

    protected override async Task LoadDayAsync(DateOnly day, Func<bool> isCurrent)
    {
        var o = await energy.GetOverviewAsync(day);
        if (!isCurrent()) return;
        var d = o.Day;
        BasalValue = EnergyText.Basal(d.Basal);
        BasalGaps = EnergyText.BasalGaps(d.Basal.Gaps) ?? "";
        HasBasalGaps = BasalGaps.Length > 0;
        ShowWeightLink = d.Basal.Gaps.HasFlag(EnergyDataGap.Weight);
        ShowProfileLink = (d.Basal.Gaps & (EnergyDataGap.Height | EnergyDataGap.BirthDate | EnergyDataGap.Sex)) != 0;
        WeightUsed = EnergyText.WeightUsed(d.Weight, d.Date, Unit) ?? "";
        HasWeightUsed = WeightUsed.Length > 0;

        ActiveValue = EnergyText.Active(d.Active);
        ActiveMethod = EnergyText.ActiveMethod(d.Active);
        ActiveDetails.Clear();
        foreach (var line in EnergyText.ActiveDetails(d.Active)) ActiveDetails.Add(line);
        HasActiveDetails = ActiveDetails.Count > 0;
        HasNoActivity = d.Active.Method == ActiveEnergyMethod.NoData && d.TotalKcal is not null;
        TotalValue = EnergyText.Total(d);

        HasConsumed = d.ConsumedKcal is not null;
        ConsumedValue = d.ConsumedKcal is { } consumed ? NutritionText.Kcal(consumed) : "Nenhuma refeição registrada";
        HasBalance = d.BalanceKcal is not null;
        BalanceValue = d.BalanceKcal is { } balance ? EnergyText.Balance(balance) : "—";
        BalanceMeaning = d.BalanceKcal is { } b ? EnergyText.BalanceMeaning(b) : "";
        NoBalanceText = HasBalance ? "" : EnergyText.NoBalance(d);

        PeriodTitle = $"{Labels.DateShort(o.From)} a {Labels.DateShort(o.To)}";
        AverageText = EnergyText.Average(o.AverageTotalKcal, o.AverageDays);
        GoalText = EnergyText.CalorieGoal(o.CalorieGoalKcal);
        HasCalorieGoal = o.CalorieGoalKcal is not null;
        Days.Clear();
        foreach (var item in o.Days.OrderByDescending(x => x.Date))
            Days.Add(NutritionDayRow.Create(item.Date, EnergyText.DayTotal(item), EnergyText.DaySummary(item)));
    }

    [RelayCommand]
    private void ToggleHowItWorks() => ShowHowItWorks = !ShowHowItWorks;

    [RelayCommand]
    private Task RegisterWeight() => Navigation.GoToAsync(nameof(WeightEntryPage));

    [RelayCommand]
    private Task EditProfile() => profileSession.ProfileId is { } id
        ? Navigation.GoToAsync(nameof(ProfileEditPage), Params(("id", id)))
        : Task.CompletedTask;

    [RelayCommand]
    private Task OpenDiary() => Navigation.GoToAsync(nameof(FoodDiaryPage), DayParams());

    [RelayCommand]
    private Task OpenActivityDay() => Navigation.GoToAsync(nameof(ActivityDayPage), DayParams());

    [RelayCommand]
    private Task OpenGoals() => Navigation.GoToAsync(nameof(DailyGoalsPage));

    [RelayCommand]
    private void OpenDay(NutritionDayRow row) => Date = row.Date.ToDateTime(TimeOnly.MinValue);
}
