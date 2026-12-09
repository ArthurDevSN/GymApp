using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace GymTrack.Desktop.Services;

/// <summary>
/// Aviso de fim do descanso no computador: som curto (gerado pelo próprio app), notificação do sistema quando a janela
/// não está em primeiro plano (macOS e Linux) e destaque na barra de tarefas (Windows).
/// </summary>
public sealed class RestAlerts
{
    public void Notify(string label, bool sound, bool notification)
    {
        try
        {
            if (sound) AlertSound.Play();
            var window = MainWindow;
            if (window is { IsActive: true }) return;
            if (notification) DesktopNotifier.Show("Descanso finalizado", string.IsNullOrWhiteSpace(label) ? "Hora da próxima série!" : $"Hora da próxima série: {label}");
            if (window is not null) WindowAttention.Request(window);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex); // aviso é só um extra: nunca derruba o app
        }
    }

    private static Window? MainWindow =>
        (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
}

/// <summary>Toca um bipe duplo curto sintetizado em memória (sem arquivos de áudio de terceiros).</summary>
public static class AlertSound
{
    private static readonly Lazy<byte[]> Wave = new(CreateWave);
    private static GCHandle _pinned;
    private static string? _tempFile;

    public static void Play()
    {
        if (OperatingSystem.IsWindows())
        {
            if (!_pinned.IsAllocated) _pinned = GCHandle.Alloc(Wave.Value, GCHandleType.Pinned);
            PlaySound(_pinned.AddrOfPinnedObject(), IntPtr.Zero, SndMemory | SndAsync | SndNoDefault);
            return;
        }

        var file = TempFile();
        if (OperatingSystem.IsMacOS())
        {
            ProcessRunner.TryStart("afplay", file);
            return;
        }
        foreach (var player in new[] { "paplay", "pw-play", "aplay" })
        {
            if (ProcessRunner.TryStart(player, player == "aplay" ? $"-q \"{file}\"" : $"\"{file}\"")) return;
        }
    }

    private static string TempFile()
    {
        if (_tempFile is not null && File.Exists(_tempFile)) return _tempFile;
        var path = Path.Combine(Path.GetTempPath(), "gymtrack-descanso.wav");
        File.WriteAllBytes(path, Wave.Value);
        return _tempFile = path;
    }

    /// <summary>WAV PCM 16 bits mono: dois tons (880 Hz e 1320 Hz) com entrada e saída suaves.</summary>
    private static byte[] CreateWave()
    {
        const int rate = 44100;
        var tones = new[] { (Freq: 880.0, Ms: 140), (Freq: 0.0, Ms: 70), (Freq: 1320.0, Ms: 180) };
        var samples = new List<short>();
        foreach (var (freq, ms) in tones)
        {
            var count = rate * ms / 1000;
            for (var i = 0; i < count; i++)
            {
                var envelope = Math.Min(1.0, Math.Min(i, count - i) / (rate * 0.012));
                var value = freq == 0 ? 0 : Math.Sin(2 * Math.PI * freq * i / rate) * envelope * 0.45;
                samples.Add((short)(value * short.MaxValue));
            }
        }
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var dataBytes = samples.Count * 2;
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + dataBytes);
        writer.Write("WAVEfmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1); // PCM
        writer.Write((short)1); // mono
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8.ToArray());
        writer.Write(dataBytes);
        foreach (var s in samples) writer.Write(s);
        writer.Flush();
        return stream.ToArray();
    }

    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndMemory = 0x0004;

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);
}

/// <summary>Notificação do sistema sem dependências: notify-send (Linux) e osascript (macOS).</summary>
public static class DesktopNotifier
{
    public static void Show(string title, string message)
    {
        if (OperatingSystem.IsLinux())
            ProcessRunner.TryStart("notify-send", $"-a GymTrack \"{Escape(title)}\" \"{Escape(message)}\"");
        else if (OperatingSystem.IsMacOS())
            ProcessRunner.TryStart("osascript", $"-e \"display notification \\\"{Escape(message)}\\\" with title \\\"GymTrack\\\" subtitle \\\"{Escape(title)}\\\"\"");
    }

    private static string Escape(string text) => text.Replace("\\", "").Replace("\"", "'");
}

/// <summary>Pisca o botão do app na barra de tarefas do Windows até a janela voltar ao primeiro plano.</summary>
public static class WindowAttention
{
    public static void Request(Window window)
    {
        if (!OperatingSystem.IsWindows()) return;
        var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero) return;
        var info = new FlashInfo
        {
            Size = (uint)Marshal.SizeOf<FlashInfo>(),
            Window = handle,
            Flags = FlashAll | FlashTimerNoForeground,
            Count = 5,
            Timeout = 0
        };
        FlashWindowEx(ref info);
    }

    private const uint FlashAll = 3;
    private const uint FlashTimerNoForeground = 12;

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FlashInfo info);
}

/// <summary>Executa um programa do sistema se ele existir no PATH (sem janela, sem esperar).</summary>
public static class ProcessRunner
{
    public static bool TryStart(string program, string arguments)
    {
        if (!ExistsInPath(program)) return false;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(program, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return process is not null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return false;
        }
    }

    private static bool ExistsInPath(string program)
    {
        if (Path.IsPathRooted(program)) return File.Exists(program);
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var dirs = path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        if (OperatingSystem.IsMacOS()) dirs = [.. dirs, "/usr/bin", "/usr/local/bin"];
        return dirs.Any(d => File.Exists(Path.Combine(d, program)));
    }
}
