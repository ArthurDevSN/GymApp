using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;

namespace GymTrack.Desktop.Services;

/// <summary>Pastas do app no computador. Os dados ficam só neste computador (nada vai para a internet).</summary>
public static class DesktopPaths
{
    private static string? _override;

    /// <summary>
    /// Windows: %LOCALAPPDATA%\GymTrack · macOS: ~/Library/Application Support/GymTrack · Linux: ~/.local/share/GymTrack.
    /// A variável de ambiente GYMTRACK_DATA_DIR troca a pasta (cópia portátil ou testes).
    /// </summary>
    public static string DataDirectory => _override ??= Resolve();

    public static string LogsDirectory => Path.Combine(DataDirectory, "logs");

    /// <summary>Usa outra pasta de dados (testes). Precisa ser chamado antes de iniciar o app.</summary>
    public static void Override(string directory) => _override = directory;

    private static string Resolve()
    {
        var custom = Environment.GetEnvironmentVariable("GYMTRACK_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(custom)) return Path.GetFullPath(custom);
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        if (string.IsNullOrWhiteSpace(root))
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(root, "GymTrack");
    }

    /// <summary>Abre uma pasta no gerenciador de arquivos do sistema.</summary>
    public static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        var (file, args) = OperatingSystem.IsWindows() ? ("explorer.exe", $"\"{path}\"")
            : OperatingSystem.IsMacOS() ? ("open", $"\"{path}\"")
            : ("xdg-open", $"\"{path}\"");
        try
        {
            Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }
}

/// <summary>Registro de erros inesperados em logs/erros.log (ajuda no suporte; nunca é enviado a lugar nenhum).</summary>
public static class CrashLog
{
    private static readonly object Gate = new();

    public static void Install()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Write(e.Exception);
            e.SetObserved();
        };
    }

    public static void Write(Exception? ex)
    {
        if (ex is null) return;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(DesktopPaths.LogsDirectory);
                var file = Path.Combine(DesktopPaths.LogsDirectory, "erros.log");
                if (File.Exists(file) && new FileInfo(file).Length > 512 * 1024)
                    File.WriteAllText(file, ""); // mantém o arquivo pequeno
                File.AppendAllText(file, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch
        {
            // sem onde registrar: segue sem log
        }
    }
}

/// <summary>Preferências simples do app (arquivo JSON na pasta de dados), no lugar de Preferences do MAUI.</summary>
public sealed class Preferences
{
    private readonly object _gate = new();
    private readonly string _file;
    private JsonObject? _values;

    public static Preferences Default { get; private set; } = new(Path.Combine(DesktopPaths.DataDirectory, "preferencias.json"));

    public Preferences(string file) => _file = file;

    /// <summary>Recria as preferências depois de trocar a pasta de dados (testes).</summary>
    public static void Reset() => Default = new Preferences(Path.Combine(DesktopPaths.DataDirectory, "preferencias.json"));

    public T Get<T>(string key, T defaultValue)
    {
        lock (_gate)
        {
            var node = Values[key];
            if (node is null) return defaultValue;
            try
            {
                return node.Deserialize<T>() ?? defaultValue;
            }
            catch (Exception)
            {
                return defaultValue;
            }
        }
    }

    public void Set<T>(string key, T value)
    {
        lock (_gate)
        {
            Values[key] = JsonSerializer.SerializeToNode(value);
            Save();
        }
    }

    public void Remove(string key)
    {
        lock (_gate)
        {
            if (Values.Remove(key)) Save();
        }
    }

    private JsonObject Values
    {
        get
        {
            if (_values is not null) return _values;
            try
            {
                _values = File.Exists(_file) ? JsonNode.Parse(File.ReadAllText(_file)) as JsonObject : null;
            }
            catch (Exception ex)
            {
                CrashLog.Write(ex); // arquivo corrompido: recomeça do zero
            }
            return _values ??= new JsonObject();
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, Values.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
    }
}

/// <summary>Acesso à thread de interface com a mesma forma do MainThread do MAUI (facilita compartilhar código).</summary>
public static class MainThread
{
    public static bool IsMainThread => Dispatcher.UIThread.CheckAccess();

    public static void BeginInvokeOnMainThread(Action action) => Dispatcher.UIThread.Post(action);

    public static Task InvokeOnMainThreadAsync(Action action) =>
        IsMainThread ? RunInline(action) : Dispatcher.UIThread.InvokeAsync(action).GetTask();

    public static Task<T> InvokeOnMainThreadAsync<T>(Func<T> func) =>
        IsMainThread ? Task.FromResult(func()) : Dispatcher.UIThread.InvokeAsync(func).GetTask();

    public static Task InvokeOnMainThreadAsync(Func<Task> func) =>
        IsMainThread ? func() : Dispatcher.UIThread.InvokeAsync(func);

    public static Task<T> InvokeOnMainThreadAsync<T>(Func<Task<T>> func) =>
        IsMainThread ? func() : Dispatcher.UIThread.InvokeAsync(func);

    private static Task RunInline(Action action)
    {
        action();
        return Task.CompletedTask;
    }
}

/// <summary>Área de transferência da janela principal, com a mesma forma do Clipboard do MAUI.</summary>
public sealed class Clipboard
{
    public static Clipboard Default { get; } = new();

    public async Task SetTextAsync(string? text)
    {
        var window = (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (window?.Clipboard is { } clipboard)
            await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, text ?? "");
    }
}

/// <summary>Tipo de teclado pedido por um campo de diálogo (no computador, define se o campo aceita só números).</summary>
public sealed class Keyboard
{
    private Keyboard(bool numeric) => IsNumeric = numeric;

    public bool IsNumeric { get; }

    public static Keyboard Default { get; } = new(false);
    public static Keyboard Text { get; } = new(false);
    public static Keyboard Numeric { get; } = new(true);
    public static Keyboard Telephone { get; } = new(true);
}
