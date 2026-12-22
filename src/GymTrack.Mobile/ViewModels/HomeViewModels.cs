using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Common;
using GymTrack.Domain.Services;
using GymTrack.Mobile.Services;

namespace GymTrack.Mobile.ViewModels;

/// <summary>
/// Um cartão da tela inicial. O modelo visual de cada tipo fica em DashboardPage (escolhido por
/// <see cref="Controls.HomeCardTemplateSelector"/>); os cartões de treino de antes leem os dados do próprio
/// <see cref="DashboardViewModel"/> (<see cref="Home"/>), e os novos usam os campos genéricos abaixo.
/// </summary>
public sealed partial class HomeCardItem(DashboardCard kind, DashboardViewModel home) : ObservableObject
{
    public DashboardCard Kind { get; } = kind;
    public DashboardViewModel Home { get; } = home;
    public string Title { get; } = HomeText.CardName(kind);

    /// <summary>Há o que mostrar (um cartão de treino sem dados fica fora da tela, como antes dos cartões configuráveis).</summary>
    [ObservableProperty] public partial bool HasContent { get; set; }

    [ObservableProperty] public partial string Icon { get; set; } = "";
    [ObservableProperty] public partial string Value { get; set; } = "";
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial string Secondary { get; set; } = "";
    [ObservableProperty] public partial string Note { get; set; } = "";
    [ObservableProperty] public partial double Fraction { get; set; }
    [ObservableProperty] public partial bool ShowProgress { get; set; }

    /// <summary>Texto do botão do cartão (vazio = sem botão; o toque no cartão abre a tela de detalhes).</summary>
    [ObservableProperty] public partial string ActionText { get; set; } = "";

    [ObservableProperty] public partial IReadOnlyList<string> Lines { get; set; } = [];

    /// <summary>Treino do dia: fichas marcadas para hoje que ainda podem ser iniciadas.</summary>
    [ObservableProperty] public partial IReadOnlyList<TemplateCardItem> Templates { get; set; } = [];

    public bool HasValue => !string.IsNullOrEmpty(Value);
    public bool HasDetail => !string.IsNullOrEmpty(Detail);
    public bool HasSecondary => !string.IsNullOrEmpty(Secondary);
    public bool HasNote => !string.IsNullOrEmpty(Note);
    public bool HasAction => !string.IsNullOrEmpty(ActionText);
    public bool HasLines => Lines.Count > 0;
    public bool HasTemplates => Templates.Count > 0;

    partial void OnValueChanged(string value) => OnPropertyChanged(nameof(HasValue));
    partial void OnDetailChanged(string value) => OnPropertyChanged(nameof(HasDetail));
    partial void OnSecondaryChanged(string value) => OnPropertyChanged(nameof(HasSecondary));
    partial void OnNoteChanged(string value) => OnPropertyChanged(nameof(HasNote));
    partial void OnActionTextChanged(string value) => OnPropertyChanged(nameof(HasAction));
    partial void OnLinesChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasLines));
    partial void OnTemplatesChanged(IReadOnlyList<TemplateCardItem> value) => OnPropertyChanged(nameof(HasTemplates));
}

/// <summary>Linha da tela "Personalizar o Início": um cartão, com a visibilidade e os botões de ordem.</summary>
public sealed partial class HomeCardSettingItem : ObservableObject
{
    private readonly Action<HomeCardSettingItem, bool> _toggled;
    private bool _ready;

    public HomeCardSettingItem(DashboardCard card, bool visible, Action<HomeCardSettingItem, bool> toggled)
    {
        Card = card;
        _toggled = toggled;
        IsVisible = visible;
        _ready = true;
    }

    public DashboardCard Card { get; }
    public string Name => HomeText.CardName(Card);
    public string Description => HomeText.CardDescription(Card);
    public string MoveUpDescription => $"Mover {Name} para cima";
    public string MoveDownDescription => $"Mover {Name} para baixo";

    [ObservableProperty] public partial bool IsVisible { get; set; }
    [ObservableProperty] public partial bool CanMoveUp { get; set; }
    [ObservableProperty] public partial bool CanMoveDown { get; set; }

    partial void OnIsVisibleChanged(bool value)
    {
        if (_ready) _toggled(this, value);
    }
}

/// <summary>Linha de indicador do Resumo: escolhido (com posição) ou não.</summary>
public sealed partial class HomeIndicatorItem : ObservableObject
{
    private readonly Action<HomeIndicatorItem, bool> _toggled;
    private bool _ready;

    public HomeIndicatorItem(DashboardIndicator indicator, int? position, bool canMoveUp, bool canMoveDown, Action<HomeIndicatorItem, bool> toggled)
    {
        Indicator = indicator;
        Position = position;
        CanMoveUp = canMoveUp;
        CanMoveDown = canMoveDown;
        _toggled = toggled;
        IsSelected = position is not null;
        _ready = true;
    }

    public DashboardIndicator Indicator { get; }
    public int? Position { get; }
    public string Name => HomeText.IndicatorName(Indicator);
    public string PositionText => Position is { } p ? $"{p}º" : "";
    public bool IsChosen => Position is not null;
    public bool CanMoveUp { get; }
    public bool CanMoveDown { get; }
    public string MoveUpDescription => $"Mover {Name} para a frente";
    public string MoveDownDescription => $"Mover {Name} para trás";

    [ObservableProperty] public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        if (_ready) _toggled(this, value);
    }
}

/// <summary>
/// "Personalizar o Início": mostrar ou esconder cada cartão, mudar a ordem e escolher os indicadores do Resumo.
/// Cada mudança é gravada na hora, no perfil ativo.
/// </summary>
public sealed partial class HomeCustomizeViewModel(AppServices services, DashboardService dashboard) : BaseViewModel(services)
{
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private DashboardLayout _layout = DashboardLayout.Default;

    public ObservableCollection<HomeCardSettingItem> Cards { get; } = [];
    public ObservableCollection<HomeIndicatorItem> Indicators { get; } = [];

    public string Intro => HomeText.CustomizeIntro;
    public string IndicatorsIntro => HomeText.IndicatorsIntro;

    [ObservableProperty] public partial bool IsDefault { get; set; }

    protected override async Task LoadAsync()
    {
        _layout = await dashboard.GetLayoutAsync();
        BuildCards();
        BuildIndicators();
    }

    private void BuildCards()
    {
        Cards.Clear();
        foreach (var setting in _layout.Cards)
            Cards.Add(new HomeCardSettingItem(setting.Card, setting.IsVisible, OnCardToggled));
        UpdateMoveFlags();
        IsDefault = _layout.IsDefault;
    }

    private void BuildIndicators()
    {
        Indicators.Clear();
        var chosen = _layout.Indicators;
        for (var i = 0; i < chosen.Count; i++)
            Indicators.Add(new HomeIndicatorItem(chosen[i], i + 1, i > 0, i < chosen.Count - 1, OnIndicatorToggled));
        foreach (var indicator in DashboardLayout.AllIndicators.Where(x => !chosen.Contains(x)))
            Indicators.Add(new HomeIndicatorItem(indicator, null, false, false, OnIndicatorToggled));
        IsDefault = _layout.IsDefault;
    }

    private void UpdateMoveFlags()
    {
        for (var i = 0; i < Cards.Count; i++)
        {
            Cards[i].CanMoveUp = i > 0;
            Cards[i].CanMoveDown = i < Cards.Count - 1;
        }
    }

    private void OnCardToggled(HomeCardSettingItem item, bool visible) => _ = SaveAsync(_layout.WithVisibility(item.Card, visible));

    private void OnIndicatorToggled(HomeIndicatorItem item, bool selected)
    {
        DashboardLayout next;
        try
        {
            next = _layout.WithIndicator(item.Indicator, selected);
        }
        catch (DomainException ex)
        {
            // Sétimo indicador ou o último: a lista volta ao que era.
            MainThread.BeginInvokeOnMainThread(BuildIndicators);
            _ = Dialogs.ToastAsync(ex.Message, longDuration: true);
            return;
        }
        _ = SaveAsync(next, rebuildIndicators: true);
    }

    [RelayCommand]
    private Task MoveUp(HomeCardSettingItem item) => MoveAsync(item, -1);

    [RelayCommand]
    private Task MoveDown(HomeCardSettingItem item) => MoveAsync(item, 1);

    private Task MoveAsync(HomeCardSettingItem item, int offset)
    {
        var index = Cards.IndexOf(item);
        var target = index + offset;
        if (index < 0 || target < 0 || target >= Cards.Count) return Task.CompletedTask;
        Cards.Move(index, target);
        UpdateMoveFlags();
        SemanticScreenReader.Announce($"{item.Name}: posição {target + 1} de {Cards.Count}");
        return SaveAsync(_layout.Move(item.Card, offset));
    }

    [RelayCommand]
    private Task MoveIndicatorUp(HomeIndicatorItem item) => SaveAsync(_layout.MoveIndicator(item.Indicator, -1), rebuildIndicators: true);

    [RelayCommand]
    private Task MoveIndicatorDown(HomeIndicatorItem item) => SaveAsync(_layout.MoveIndicator(item.Indicator, 1), rebuildIndicators: true);

    [RelayCommand]
    private Task RestoreDefault() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Restaurar o Início padrão?",
                "Os cartões voltam à ordem original, os novos ficam escondidos e o Resumo volta aos quatro indicadores de treino.",
                "Restaurar"))
            return;
        _layout = DashboardLayout.Default;
        await SaveCurrentAsync();
        BuildCards();
        BuildIndicators();
        await Dialogs.ToastAsync("Início restaurado");
    });

    /// <summary>
    /// Aplica o novo layout na tela e grava. As gravações são feitas uma de cada vez e sempre com o layout mais recente,
    /// para que toques rápidos não se percam; se a gravação falhar, a tela volta ao que está gravado.
    /// </summary>
    private Task SaveAsync(DashboardLayout next, bool rebuildIndicators = false)
    {
        _layout = next;
        IsDefault = next.IsDefault;
        // A lista de indicadores muda de ordem: é refeita depois do toque (não durante o evento do próprio botão).
        if (rebuildIndicators) MainThread.BeginInvokeOnMainThread(BuildIndicators);
        return RunAsync(SaveCurrentAsync, showBusy: false);
    }

    private async Task SaveCurrentAsync()
    {
        await _saveLock.WaitAsync();
        try
        {
            await dashboard.SaveLayoutAsync(_layout);
        }
        catch
        {
            _layout = await dashboard.GetLayoutAsync();
            MainThread.BeginInvokeOnMainThread(() =>
            {
                BuildCards();
                BuildIndicators();
            });
            throw;
        }
        finally
        {
            _saveLock.Release();
        }
    }
}
