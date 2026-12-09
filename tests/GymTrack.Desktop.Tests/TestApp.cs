using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Logging;
using Avalonia.Threading;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.Tests;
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
    private static MainWindow? _window;
    private static IServiceProvider? _windowServices;
    private static string? _lastHash;

    public static T Get<T>() where T : notnull => App.Services.GetRequiredService<T>();

    public static NavigationService Navigation => Get<NavigationService>();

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

    /// <summary>Espera a tela atual terminar de carregar (e animações curtas acabarem).</summary>
    public static async Task SettleAsync(int extraMs = 120)
    {
        await WaitAsync(() => Navigation.Current is { } c && c.ViewModel.IsLoaded && !c.ViewModel.IsBusy);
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
