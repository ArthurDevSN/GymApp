using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using GymTrack.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace GymTrack.Desktop.Services;

/// <summary>Recebe parâmetros de navegação (mesmo contrato do Shell do MAUI).</summary>
public interface IQueryAttributable
{
    void ApplyQueryAttributes(IDictionary<string, object> query);
}

/// <summary>
/// Navegação por rotas, com a mesma semântica usada no celular: "Pagina" empilha, ".." volta,
/// "../Pagina" troca a tela atual e "//secao" abre a seção do menu lateral na tela inicial dela.
/// </summary>
public interface INavigationService
{
    Task GoToAsync(string route, IDictionary<string, object>? parameters = null);
    Task GoBackAsync(IDictionary<string, object>? parameters = null);

    /// <summary>Fecha todas as telas abertas e volta ao início (ex.: depois de restaurar um backup).</summary>
    Task ResetAsync();
}

public enum AppSection
{
    Home,
    Programs,
    Exercises,
    History,
    Progress,
    Settings
}

/// <summary>Uma tela aberta: rota, ViewModel e controle visual.</summary>
public sealed class PageEntry(string route, BaseViewModel viewModel, Control view)
{
    public string Route { get; } = route;
    public BaseViewModel ViewModel { get; } = viewModel;
    public Control View { get; } = view;

    /// <summary>Carrega a tela que acabou de aparecer (erros inesperados vão para o registro de erros).</summary>
    public async Task AppearAsync()
    {
        try
        {
            await ViewModel.OnAppearingAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
    }

    /// <summary>Libera uma tela que saiu de cena (a transição visível já foi feita).</summary>
    public void Close()
    {
        View.DataContext = null;
        (ViewModel as IDisposable)?.Dispose();
    }
}

/// <summary>Telas conhecidas: rota (nome da página) → ViewModel (resolvido pela injeção de dependência) e View.</summary>
public sealed class PageRegistry
{
    private readonly Dictionary<string, (Type ViewModel, Func<Control> View)> _pages = new(StringComparer.Ordinal);

    public PageRegistry Add<TView, TViewModel>()
        where TView : Control, new()
        where TViewModel : BaseViewModel
    {
        _pages[typeof(TView).Name] = (typeof(TViewModel), static () => new TView());
        return this;
    }

    public IEnumerable<string> Routes => _pages.Keys;

    public IEnumerable<Type> ViewModelTypes => _pages.Values.Select(p => p.ViewModel).Distinct();

    public (Type ViewModel, Func<Control> View) Get(string route) =>
        _pages.TryGetValue(route, out var page) ? page : throw new InvalidOperationException($"Tela desconhecida: {route}");
}

/// <summary>Cada seção do menu lateral tem sua própria pilha de telas, como as abas do app de celular.</summary>
public sealed partial class NavigationService(IServiceProvider services, PageRegistry registry) : ObservableObject, INavigationService
{
    private static readonly Dictionary<string, AppSection> SectionRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["home"] = AppSection.Home,
        ["programs"] = AppSection.Programs,
        ["exercises"] = AppSection.Exercises,
        ["history"] = AppSection.History,
        ["progress"] = AppSection.Progress,
        ["settings"] = AppSection.Settings
    };

    private static readonly Dictionary<AppSection, string> RootPages = new()
    {
        [AppSection.Home] = "DashboardPage",
        [AppSection.Programs] = "ProgramsPage",
        [AppSection.Exercises] = "ExercisesPage",
        [AppSection.History] = "HistoryPage",
        [AppSection.Progress] = "ProgressPage",
        [AppSection.Settings] = "SettingsPage"
    };

    private readonly Dictionary<AppSection, List<PageEntry>> _stacks = new();

    [ObservableProperty] public partial AppSection Section { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBack))]
    public partial PageEntry? Current { get; private set; }

    public bool CanGoBack => Current is not null && _stacks.TryGetValue(Section, out var stack) && stack.Count > 1;

    /// <summary>Quantas telas estão empilhadas na seção atual (para testes e diagnósticos).</summary>
    public int Depth => _stacks.TryGetValue(Section, out var stack) ? stack.Count : 0;

    public Task GoToAsync(string route, IDictionary<string, object>? parameters = null) =>
        MainThread.InvokeOnMainThreadAsync(() => NavigateAsync(route, parameters));

    public Task GoBackAsync(IDictionary<string, object>? parameters = null) =>
        MainThread.InvokeOnMainThreadAsync(() => PopAsync(parameters));

    /// <summary>Clique no menu lateral: abre a seção onde ela parou; clicar na seção atual volta para a tela inicial dela.</summary>
    public Task SelectSectionAsync(AppSection section) =>
        MainThread.InvokeOnMainThreadAsync(() => SwitchSectionAsync(section, popToRoot: section == Section && Current is not null, null));

    /// <summary>Botão voltar (barra da tela, Esc, Alt+←, botão "voltar" do mouse): respeita telas com alterações não salvas.</summary>
    public Task RequestBackAsync() =>
        Current is { } current && CanGoBack ? current.ViewModel.RequestBackAsync() : Task.CompletedTask;

    private Task NavigateAsync(string route, IDictionary<string, object>? parameters)
    {
        if (route.StartsWith("//", StringComparison.Ordinal))
        {
            // "//secao" abre a seção na tela inicial; "//secao/Pagina" abre a seção já com a página por cima.
            var parts = route[2..].Split('/', 2);
            if (!SectionRoutes.TryGetValue(parts[0], out var section))
                throw new InvalidOperationException($"Seção desconhecida: {route}");
            return parts.Length == 1
                ? SwitchSectionAsync(section, popToRoot: true, parameters)
                : SwitchAndPushAsync(section, parts[1], parameters);
        }
        if (route == "..") return PopAsync(parameters);
        if (route.StartsWith("../", StringComparison.Ordinal)) return ReplaceAsync(route[3..], parameters);
        if (route == RootPages[AppSection.Settings]) return SwitchSectionAsync(AppSection.Settings, popToRoot: true, parameters);
        return PushAsync(route, parameters);
    }

    private Task PushAsync(string route, IDictionary<string, object>? parameters)
    {
        var entry = Create(route, parameters);
        StackOf(Section).Add(entry);
        Show(entry);
        return Task.CompletedTask;
    }

    private Task ReplaceAsync(string route, IDictionary<string, object>? parameters)
    {
        var stack = StackOf(Section);
        PageEntry? removed = null;
        if (stack.Count > 1)
        {
            removed = stack[^1];
            stack.RemoveAt(stack.Count - 1);
        }
        var entry = Create(route, parameters);
        stack.Add(entry);
        Show(entry);
        if (removed is not null) Close(removed);
        return Task.CompletedTask;
    }

    private Task PopAsync(IDictionary<string, object>? parameters)
    {
        var stack = StackOf(Section);
        if (stack.Count <= 1) return Task.CompletedTask;
        var top = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        var target = stack[^1];
        if (parameters is not null && target.ViewModel is IQueryAttributable attributable)
            attributable.ApplyQueryAttributes(parameters);
        Show(target);
        Close(top);
        return Task.CompletedTask;
    }

    private async Task SwitchSectionAsync(AppSection section, bool popToRoot, IDictionary<string, object>? parameters)
    {
        var stack = StackOf(section);
        var removed = new List<PageEntry>();
        if (popToRoot && stack.Count > 1)
        {
            // Telas que vão sair da pilha podem ter alterações não salvas.
            for (var i = stack.Count - 1; i >= 1; i--)
            {
                if (!await stack[i].ViewModel.ConfirmLeaveAsync()) return;
            }
            removed.AddRange(stack.Skip(1));
            stack.RemoveRange(1, stack.Count - 1);
        }
        var target = stack[^1];
        if (parameters is not null && target.ViewModel is IQueryAttributable attributable)
            attributable.ApplyQueryAttributes(parameters);
        Section = section;
        Show(target, force: true);
        foreach (var entry in removed) Close(entry);
    }

    private async Task SwitchAndPushAsync(AppSection section, string route, IDictionary<string, object>? parameters)
    {
        var stack = StackOf(section);
        for (var i = stack.Count - 1; i >= 1; i--)
        {
            if (!await stack[i].ViewModel.ConfirmLeaveAsync()) return;
        }
        var removed = stack.Skip(1).ToList();
        stack.RemoveRange(1, stack.Count - 1);
        var entry = Create(route, parameters);
        stack.Add(entry);
        Section = section;
        Show(entry, force: true);
        foreach (var old in removed) Close(old);
    }

    private List<PageEntry> StackOf(AppSection section)
    {
        if (!_stacks.TryGetValue(section, out var stack))
        {
            stack = [Create(RootPages[section], null)];
            _stacks[section] = stack;
        }
        return stack;
    }

    /// <summary>Cria uma tela da lista de telas conhecidas (também usada pelas telas de abertura, fora das pilhas).</summary>
    public PageEntry CreatePage(string route, IDictionary<string, object>? parameters = null) => Create(route, parameters);

    private PageEntry Create(string route, IDictionary<string, object>? parameters)
    {
        var (viewModelType, viewFactory) = registry.Get(route);
        var viewModel = (BaseViewModel)services.GetRequiredService(viewModelType);
        if (parameters is not null && viewModel is IQueryAttributable attributable)
            attributable.ApplyQueryAttributes(parameters);
        var view = viewFactory();
        view.DataContext = viewModel;
        return new PageEntry(route, viewModel, view);
    }

    private void Show(PageEntry entry, bool force = false)
    {
        var previous = Current;
        if (ReferenceEquals(previous, entry) && !force) return;
        if (previous is not null && !ReferenceEquals(previous, entry)) previous.ViewModel.OnDisappearing();
        Current = entry;
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(Depth));
        _ = entry.AppearAsync();
    }

    private static void Close(PageEntry entry) => entry.Close();

    /// <summary>Todas as telas abertas, de todas as seções (ex.: confirmar alterações não salvas ao fechar a janela).</summary>
    public IReadOnlyList<PageEntry> OpenPages => _stacks.Values.SelectMany(s => s).ToList();

    /// <summary>Fecha as telas de todas as seções e volta ao início (ex.: depois de restaurar um backup ou trocar de perfil).</summary>
    public async Task ResetAsync()
    {
        var old = OpenPages;
        _stacks.Clear();
        await SwitchSectionAsync(AppSection.Home, popToRoot: false, null);
        foreach (var entry in old) Close(entry);
    }

    /// <summary>Fecha as telas de todas as seções sem abrir outra: a tela de abertura de perfil assume a janela.</summary>
    public void CloseAll()
    {
        var old = OpenPages;
        if (old.Count == 0) return;
        _stacks.Clear();
        Current?.ViewModel.OnDisappearing();
        Current = null;
        Section = AppSection.Home;
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(Depth));
        foreach (var entry in old) Close(entry);
    }
}
