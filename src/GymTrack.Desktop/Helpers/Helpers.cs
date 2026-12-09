using System.Collections.Concurrent;
using SkiaSharp;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Desktop.Services;
using AvaloniaApplication = Avalonia.Application;

namespace GymTrack.Desktop.Helpers;

/// <summary>Aplica a preferência de tema (escuro, claro ou seguir o sistema).</summary>
public static class ThemeHelper
{
    private const string PrefTheme = "theme.preference";

    /// <summary>
    /// Último tema aplicado, guardado fora do banco: a janela já abre com ele, sem passar pelo escuro enquanto as
    /// configurações carregam. As configurações do banco continuam sendo a referência e confirmam o tema logo depois.
    /// </summary>
    public static ThemePreference Saved
    {
        get
        {
            var value = (ThemePreference)Preferences.Default.Get(PrefTheme, (int)ThemePreference.Dark);
            return Enum.IsDefined(value) ? value : ThemePreference.Dark;
        }
    }

    public static void Apply(ThemePreference preference)
    {
        if (AvaloniaApplication.Current is not { } app) return;
        app.RequestedThemeVariant = preference switch
        {
            ThemePreference.Light => ThemeVariant.Light,
            ThemePreference.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
        Preferences.Default.Set(PrefTheme, (int)preference);
    }
}

/// <summary>Cores do design system para uso em código (gráficos e controles desenhados). Espelham Styles/Colors.axaml.</summary>
public static class Palette
{
    public static bool IsDark => AvaloniaApplication.Current?.ActualThemeVariant != ThemeVariant.Light;

    public static Color Accent { get; } = Color.Parse("#E0B23E");
    public static Color Danger => IsDark ? Color.Parse("#FF5A5F") : Color.Parse("#C9343A");
    public static Color AccentText => IsDark ? Accent : Color.Parse("#83650F");
    /// <summary>Linhas, colunas e mapa de calor: no tema claro, um dourado mais escuro para destacar no fundo branco.</summary>
    public static Color ChartAccent => IsDark ? Accent : Color.Parse("#B8860B");
    public static Color Background => IsDark ? Color.Parse("#0E0D0B") : Color.Parse("#F7F6F3");
    public static Color Surface => IsDark ? Color.Parse("#181613") : Colors.White;
    public static Color SurfaceAlt => IsDark ? Color.Parse("#221F1B") : Color.Parse("#F1EEE8");
    public static Color Border => IsDark ? Color.Parse("#2D2924") : Color.Parse("#E5E0D7");
    public static Color TextPrimary => IsDark ? Color.Parse("#F5F2EC") : Color.Parse("#17140F");
    public static Color TextSecondary => IsDark ? Color.Parse("#A8A096") : Color.Parse("#5F584E");
    public static Color TextTertiary => IsDark ? Color.Parse("#6F685F") : Color.Parse("#8C8478");

    /// <summary>Cor de tendência: alta (dourado), queda (vermelho), igual (neutro).</summary>
    public static Color Trend(int sign) => sign > 0 ? AccentText : sign < 0 ? Danger : TextTertiary;

    public static IBrush Brush(Color color) => new SolidColorBrush(color);
}

/// <summary>Carrega imagens de mídia (arquivos locais; funciona offline), reduzidas ao tamanho de exibição e em cache.</summary>
public static class MediaImage
{
    private const int MaxCached = 300;
    private static readonly ConcurrentDictionary<string, Bitmap> Cache = new();
    private static IMediaStorage? _storage;

    public static void Configure(IMediaStorage storage) => _storage = storage;

    /// <summary>Miniatura (listas e cartões).</summary>
    public static Bitmap? From(string? relativePath, int muscleGroupId = MuscleGroupIds.FullBody) =>
        Load(relativePath, muscleGroupId, 240);

    /// <summary>Imagem em tamanho de destaque (detalhe do exercício, sessão).</summary>
    public static Bitmap? Large(string? relativePath, int muscleGroupId = MuscleGroupIds.FullBody) =>
        Load(relativePath, muscleGroupId, 1200);

    /// <summary>Imagem de um caminho absoluto (visualizador), limitada a 2400 px de largura.</summary>
    public static Bitmap? FromFile(string? fullPath) =>
        string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath) ? null : Decode(fullPath, 2400);

    public static string? FullPath(string? relativePath) =>
        _storage is null || string.IsNullOrWhiteSpace(relativePath) ? null : _storage.GetFullPath(relativePath);

    /// <summary>Esquece as imagens em cache (ex.: após restaurar um backup ou trocar a imagem de um exercício).</summary>
    public static void ClearCache() => Cache.Clear();

    private static Bitmap? Load(string? relativePath, int muscleGroupId, int width)
    {
        if (_storage is null) return null;
        foreach (var candidate in new[] { relativePath, MediaPaths.PlaceholderFor(muscleGroupId), MediaPaths.PlaceholderFor(MuscleGroupIds.FullBody) })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            try
            {
                var full = _storage.GetFullPath(candidate);
                if (File.Exists(full) && Decode(full, width) is { } bitmap) return bitmap;
            }
            catch (InvalidOperationException)
            {
                // caminho inválido: tenta o próximo
            }
        }
        return null;
    }

    private static Bitmap? Decode(string fullPath, int width)
    {
        try
        {
            var info = new FileInfo(fullPath);
            var key = $"{fullPath}|{width}|{info.LastWriteTimeUtc.Ticks}|{info.Length}";
            if (Cache.TryGetValue(key, out var cached)) return cached;
            // Nunca amplia: imagens menores que o tamanho pedido são lidas no tamanho original.
            using (var codec = SKCodec.Create(fullPath))
                if (codec is { Info.Width: > 0 }) width = Math.Min(width, codec.Info.Width);
            using var stream = File.OpenRead(fullPath);
            var bitmap = Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.HighQuality);
            if (Cache.Count >= MaxCached) Cache.Clear();
            Cache[key] = bitmap;
            return bitmap;
        }
        catch (Exception ex)
        {
            // Arquivo corrompido ou em formato não suportado: o chamador usa o placeholder.
            CrashLog.Write(ex);
            return null;
        }
    }
}

/// <summary>Conversão tolerante de números digitados (aceita vírgula ou ponto).</summary>
public static class NumberParser
{
    public static decimal? ParseDecimal(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var normalized = text.Trim().Replace(" ", "").Replace(',', '.');
        return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    public static int? ParseInt(string? text)
    {
        var value = ParseDecimal(text);
        return value is null ? null : (int)Math.Round(value.Value);
    }

    /// <summary>Aceita "90", "1:30" ou "1m30".</summary>
    public static int? ParseSeconds(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim().ToLowerInvariant().Replace("m", ":").Replace("s", "");
        if (t.Contains(':'))
        {
            var parts = t.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out var m) && int.TryParse(parts[1], out var s)) return m * 60 + s;
            if (parts.Length == 1 && int.TryParse(parts[0], out var onlyMinutes)) return onlyMinutes * 60;
            return null;
        }
        return ParseInt(t);
    }

    public static string Format(decimal? value) => value?.ToString("0.##", CultureInfo.GetCultureInfo("pt-BR")) ?? "";

    public static string FormatWeight(decimal? kg, WeightUnit unit) => kg is null ? "" : Format(UnitConverter.ToDisplay(kg.Value, unit));

    public static decimal? WeightToKg(string? text, WeightUnit unit) =>
        ParseDecimal(text) is { } v ? UnitConverter.ToKg(v, unit) : null;
}

/// <summary>Executa uma ação após um intervalo sem novas chamadas (salvamento automático de campos digitados).</summary>
public sealed class Debouncer(TimeSpan delay)
{
    private CancellationTokenSource? _cts;

    public void Run(Func<Task> action)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _ = Task.Delay(delay, cts.Token).ContinueWith(async t =>
        {
            if (t.IsCanceled) return;
            await MainThread.InvokeOnMainThreadAsync(action);
        }, TaskScheduler.Default);
    }

    public async Task FlushAsync(Func<Task> action)
    {
        if (_cts is null) return;
        _cts.Cancel();
        _cts = null;
        await action();
    }

    public void Cancel()
    {
        _cts?.Cancel();
        _cts = null;
    }
}
