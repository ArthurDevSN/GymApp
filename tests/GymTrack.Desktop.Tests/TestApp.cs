using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Logging;
using Avalonia.Threading;
using GymTrack.Application.Services;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.Tests;
using GymTrack.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]
// Os testes compartilham a pasta de dados (banco SQLite): um de cada vez.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace GymTrack.Desktop.Tests;

/// <summary>Sobe o app de verdade (mesmo App.axaml, DI e banco SQLite) numa pasta de dados temporária.</summary>
public static class TestAppBuilder
{
    public static string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), $"gymtrack-ui-tests-{Guid.NewGuid():N}");

    public static BindingErrorSink Log { get; } = new();

    public static AppBuilder BuildAvaloniaApp()
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo("pt-BR"); // como em Program.Main
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
        System.Globalization.CultureInfo.CurrentCulture = culture;
        System.Globalization.CultureInfo.CurrentUICulture = culture;
        DesktopPaths.Override(DataDirectory);
        Logger.Sink = Log;
        return AppBuilder.Configure<App>()
            .UseSkia()
            .UseHarfBuzz()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont();
    }
}

/// <summary>
/// Guarda erros de binding e de propriedades registrados pelo Avalonia durante os testes. "Value is null" é ignorado:
/// acontece quando um objeto opcional (ex.: último treino) ainda não existe e o bloco dele está oculto.
/// </summary>
public sealed class BindingErrorSink : ILogSink
{
    public ConcurrentQueue<string> Errors { get; } = new();

    /// <summary>Erros de qualquer área (renderização, layout, plataforma...).</summary>
    public ConcurrentQueue<string> Failures { get; } = new();

    public bool IsEnabled(LogEventLevel level, string area) =>
        level >= LogEventLevel.Error || (level >= LogEventLevel.Warning && area is LogArea.Binding or LogArea.Property);

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
        Record(level, area, $"[{area}] {messageTemplate} ({source})");

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
    {
        var values = string.Join(" | ", propertyValues);
        if (values.EndsWith("Value is null.", StringComparison.Ordinal)) return;
        Record(level, area, $"[{area}] {messageTemplate} | {values} ({source})");
    }

    private void Record(LogEventLevel level, string area, string text)
    {
        if (area is LogArea.Binding or LogArea.Property) Errors.Enqueue(text);
        else if (level >= LogEventLevel.Error) Failures.Enqueue(text);
    }
}

/// <summary>Acesso à janela principal e utilidades para esperar telas carregarem e capturar imagens.</summary>
public static class Ui
{
    /// <summary>Perfil criado pela tela de abertura na primeira vez que um teste abre a janela (banco novo).</summary>
    public const string MainProfileName = "Ana Teste";

    private static MainWindow? _window;
    private static IServiceProvider? _windowServices;
    private static string? _lastHash;

    public static T Get<T>() where T : notnull => App.Services.GetRequiredService<T>();

    public static NavigationService Navigation => Get<NavigationService>();

    public static ProfileFlow Flow => Get<ProfileFlow>();

    public static ProfileSession Session => Get<ProfileSession>();

    /// <summary>Tela visível: a de abertura (sem perfil ativo) ou a atual da navegação.</summary>
    public static PageEntry? Current => Flow.Gate ?? Navigation.Current;

    /// <summary>
    /// Abre a janela e entra no perfil principal dos testes. No banco novo, a tela de abertura pede o primeiro perfil e
    /// ele é criado por ela, como faria a pessoa; se um teste anterior deixou outro perfil ativo, volta ao principal.
    /// </summary>
    public static async Task<Guid> OpenAsync()
    {
        _ = Window;
        await WaitForStartAsync();
        if (Flow.Gate?.ViewModel is ProfileEditViewModel { IsGate: true } first)
        {
            Capture("00-abertura-primeiro-perfil");
            first.Name = MainProfileName;
            await first.SaveCommand.ExecuteAsync(null);
            await WaitAsync(() => Flow.Gate is null && Session.ProfileId is not null);
        }
        var main = (await Get<ProfileService>().ListAsync()).First(p => p.Name == MainProfileName);
        await EnterAsync(main.Id);
        return main.Id;
    }

    /// <summary>Entra no perfil de exemplo (criado na primeira vez), com os programas e o histórico de demonstração.</summary>
    public static async Task<Guid> EnterSampleProfileAsync()
    {
        await OpenAsync();
        var sample = (await Get<ProfileService>().ListAsync()).FirstOrDefault(p => p.IsSample)?.Id
                     ?? await Get<SampleDataService>().LoadAsync();
        await EnterAsync(sample);
        return sample;
    }

    public const string PinProfileName = "Bia Teste";
    public const string PinProfilePin = "2468";

    /// <summary>Perfil protegido por PIN (criado na primeira vez). Volta ao perfil principal.</summary>
    public static async Task<GymTrack.Application.Models.ProfileSummary> PinProfileAsync()
    {
        var main = await OpenAsync();
        var profiles = Get<ProfileService>();
        var existing = (await profiles.ListAsync()).FirstOrDefault(p => p.Name == PinProfileName);
        if (existing is { HasPin: true }) return existing;
        var id = existing?.Id ?? await profiles.CreateAsync(new GymTrack.Application.Models.ProfileInput(
            PinProfileName, null, GymTrack.Domain.Enums.BiologicalSex.NotInformed, null, GymTrack.Domain.Enums.BodyGoal.NotInformed));
        await EnterAsync(id); // o PIN só é definido no perfil em uso
        await profiles.SetPinAsync(id, PinProfilePin);
        await EnterAsync(main);
        return (await profiles.ListAsync()).First(p => p.Id == id);
    }

    /// <summary>Entra no perfil (sem PIN) pelos serviços e espera o Início dele.</summary>
    public static async Task EnterAsync(Guid profileId)
    {
        if (Session.ProfileId != profileId || Flow.Gate is not null)
        {
            await Session.ActivateAsync(profileId);
            await Flow.EnterAsync();
        }
        await SettleAsync();
    }

    /// <summary>A tela inicial abre o banco e mostra a próxima tela de abertura ou o Início do perfil.</summary>
    private static Task WaitForStartAsync() => WaitAsync(() => Flow.Gate switch
    {
        null => Session.ProfileId is not null,
        { ViewModel: StartViewModel { HasError: true } start } => throw new InvalidOperationException(start.ErrorMessage),
        { ViewModel: StartViewModel } => false,
        { ViewModel: var viewModel } => viewModel.IsLoaded && !viewModel.IsBusy
    }, 30000);

    /// <summary>Janela principal da sessão atual (o executor pode criar uma sessão do Avalonia por classe de teste).</summary>
    public static MainWindow Window
    {
        get
        {
            if (_window is null || !ReferenceEquals(_windowServices, App.Services))
            {
                _windowServices = App.Services;
                _window = Open();
            }
            return _window;
        }
    }

    private static MainWindow Open()
    {
        var window = Get<MainWindow>();
        window.Width = 1360;
        window.Height = 860;
        window.Show();
        return window;
    }

    /// <summary>Processa a fila da interface até a condição ser verdadeira.</summary>
    public static async Task WaitAsync(Func<bool> condition, int timeoutMs = 15000)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > timeoutMs) throw new TimeoutException("A interface não chegou ao estado esperado.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(15);
        }
    }

    /// <summary>Espera a tela atual (ou a de abertura) terminar de carregar (e animações curtas acabarem).</summary>
    public static async Task SettleAsync(int extraMs = 120)
    {
        await WaitAsync(() => Current is { } c && c.ViewModel.IsLoaded && !c.ViewModel.IsBusy);
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < extraMs)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(15);
        }
    }

    public static async Task GoAsync(string route, params (string Key, object Value)[] parameters)
    {
        await Navigation.GoToAsync(route, parameters.Length == 0 ? null : parameters.ToDictionary(p => p.Key, p => p.Value));
        await SettleAsync();
    }

    /// <summary>Salva a imagem da janela quando GYMTRACK_SCREENSHOTS aponta para uma pasta.</summary>
    public static void Capture(string name)
    {
        var folder = Environment.GetEnvironmentVariable("GYMTRACK_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(folder)) return;
        Directory.CreateDirectory(folder);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = Window.CaptureRenderedFrame();
        var path = Path.Combine(folder, $"{name}.png");
        frame?.Save(path, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        // Imagem idêntica à anterior indica janela que parou de renderizar.
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
        if (hash == _lastHash) throw new InvalidOperationException($"A captura {name} é idêntica à anterior: a janela não foi redesenhada.");
        _lastHash = hash;
    }
}
