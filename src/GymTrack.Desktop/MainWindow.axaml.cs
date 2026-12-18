using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.ViewModels;

namespace GymTrack.Desktop;

public partial class MainWindow : Window
{
    private const string PrefBounds = "window.bounds";
    private readonly MainWindowViewModel _viewModel;
    private bool _closeConfirmed;
    private bool _closing;

    public MainWindow() : this(App.Services.GetService(typeof(MainWindowViewModel)) as MainWindowViewModel
                                ?? throw new InvalidOperationException("Serviços não inicializados."))
    {
    }

    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        RestoreBounds();
        // A tela inicial abre o banco e, em seguida, o perfil (criar, escolher ou desbloquear).
        Opened += async (_, _) => await viewModel.OpenAsync();
        Closing += OnClosing;
        // Menu do perfil no alto do menu lateral: lista os outros perfis ao abrir e fecha ao escolher uma opção.
        if (ProfileButton.Flyout is PopupFlyoutBase profileMenu) profileMenu.Opening += async (_, _) => await viewModel.LoadProfileMenuAsync();
        ProfileMenu.AddHandler(Button.ClickEvent, (_, _) => ProfileButton.Flyout?.Hide(), handledEventsToo: true);
        // Séries digitadas há menos de 1 s são gravadas na hora quando a janela perde o foco.
        Deactivated += (_, _) => viewModel.Navigation.Current?.ViewModel.OnAppDeactivated();
        AddHandler(KeyDownEvent, OnKeyDownTunnel, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnPointerPressedTunnel, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>
    /// Antes de fechar: grava alterações com salvamento adiado (treino em andamento) e confirma telas com
    /// alterações não salvas (fichas). O treino em andamento continua salvo e pode ser retomado depois.
    /// </summary>
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        SaveBounds();
        if (_closeConfirmed) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        try
        {
            if (await _viewModel.PrepareToCloseAsync())
            {
                _closeConfirmed = true;
                Close();
            }
        }
        finally
        {
            _closing = false;
        }
    }

    /// <summary>
    /// Atalhos: Esc fecha diálogos ou volta, Alt+← volta, Ctrl+1…5 trocam de seção, Ctrl+, abre as configurações,
    /// Ctrl+S salva e Ctrl+F vai para a busca (⌘ no lugar de Ctrl no macOS). Na tela de abertura (sem perfil ativo)
    /// não há seções: valem só Esc, Alt+← e Ctrl+S.
    /// </summary>
    private async void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        var dialogs = _viewModel.Dialogs;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (!dialogs.TryCancelCurrent()) await RequestBackAsync();
            return;
        }
        if (dialogs.Current is not null) return;

        if (e.Key == Key.Left && e.KeyModifiers == KeyModifiers.Alt)
        {
            e.Handled = true;
            await RequestBackAsync();
            return;
        }
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.KeyModifiers != command) return;
        var current = _viewModel.Flow.Gate ?? _viewModel.Navigation.Current;
        if (e.Key == Key.S && current?.ViewModel is ISaveable saveable)
        {
            e.Handled = true;
            if (saveable.SaveCommand.CanExecute(null)) await saveable.SaveCommand.ExecuteAsync(null);
            return;
        }
        if (_viewModel.HasGate) return;
        if (e.Key == Key.F && current?.View is { } view)
        {
            var search = view.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Classes.Contains("search") && t.IsEffectivelyVisible);
            if (search is not null)
            {
                e.Handled = true;
                search.Focus();
                search.SelectAll();
            }
            return;
        }
        AppSection? section = e.Key switch
        {
            Key.D1 or Key.NumPad1 => AppSection.Home,
            Key.D2 or Key.NumPad2 => AppSection.Programs,
            Key.D3 or Key.NumPad3 => AppSection.Exercises,
            Key.D4 or Key.NumPad4 => AppSection.History,
            Key.D5 or Key.NumPad5 => AppSection.Progress,
            Key.OemComma => AppSection.Settings,
            _ => null
        };
        if (section is { } target)
        {
            e.Handled = true;
            await _viewModel.SelectSectionAsync(target);
        }
    }

    /// <summary>Botão "voltar" lateral do mouse.</summary>
    private async void OnPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
    {
        if (_viewModel.Dialogs.Current is not null) return;
        if (e.GetCurrentPoint(this).Properties.IsXButton1Pressed)
        {
            e.Handled = true;
            await RequestBackAsync();
        }
    }

    /// <summary>
    /// Voltar pelo teclado ou mouse. Na tela de abertura, só onde há para onde voltar (novo perfil aberto a partir da
    /// lista de perfis); nas demais, como o botão voltar do cabeçalho.
    /// </summary>
    private Task RequestBackAsync() => _viewModel.Flow.Gate is { } gate
        ? gate.ViewModel.InterceptsBack ? gate.ViewModel.RequestBackAsync() : Task.CompletedTask
        : _viewModel.Navigation.RequestBackAsync();

    private void RestoreBounds()
    {
        var saved = Preferences.Default.Get<double[]?>(PrefBounds, null);
        if (saved is not { Length: 5 }) return;
        Width = Math.Max(MinWidth, saved[2]);
        Height = Math.Max(MinHeight, saved[3]);
        var position = new PixelPoint((int)saved[0], (int)saved[1]);
        // Só restaura a posição se ela ainda estiver dentro de alguma tela (monitor desconectado, por exemplo).
        if (Screens.All.Any(s => s.WorkingArea.Contains(position)))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = position;
        }
        if (saved[4] > 0) WindowState = WindowState.Maximized;
    }

    private void SaveBounds()
    {
        var maximized = WindowState == WindowState.Maximized;
        Preferences.Default.Set(PrefBounds, new[] { Position.X, Position.Y, Width, Height, maximized ? 1d : 0d });
    }
}
