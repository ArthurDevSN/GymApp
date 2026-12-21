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
using GymTrack.Infrastructure.Seed;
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
    public static Color Warning => IsDark ? Color.Parse("#FF8A3D") : Color.Parse("#B85A0E");
    public static Color Success => IsDark ? Color.Parse("#4CC38A") : Color.Parse("#1E7F4F");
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

    /// <summary>Faixa da recuperação estimada: baixa (vermelho), intermediária (laranja), elevada (verde).</summary>
    public static Color Recovery(GymTrack.Domain.Analytics.RecoveryLevel level) => level switch
    {
        GymTrack.Domain.Analytics.RecoveryLevel.Low => Danger,
        GymTrack.Domain.Analytics.RecoveryLevel.Intermediate => Warning,
        _ => Success
    };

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

    /// <summary>Foto do usuário sem placeholder (ex.: foto do perfil): nula se não houver arquivo.</summary>
    public static Bitmap? Optional(string? relativePath, int width = 240)
    {
        if (_storage is null || string.IsNullOrWhiteSpace(relativePath)) return null;
        try
        {
            var full = _storage.GetFullPath(relativePath);
            return File.Exists(full) ? Decode(full, width) : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    public static string? FullPath(string? relativePath) =>
        _storage is null || string.IsNullOrWhiteSpace(relativePath) ? null : _storage.GetFullPath(relativePath);

    private sealed record CachedAnimation(string Key, GifAnimation Animation);

    /// <summary>Última animação lida: a ampliação reaproveita a do detalhe do exercício.</summary>
    private static CachedAnimation? _lastAnimation;

    /// <summary>
    /// Quadros do GIF da ilustração, para telas de destaque (detalhe do exercício e ampliação). Null se a imagem não tiver
    /// animação: fotos, placeholders e imagens escolhidas pelo usuário continuam estáticas, assim como listas e histórico.
    /// </summary>
    public static GifAnimation? Animation(string? relativePath)
    {
        if (_storage is null || ExerciseLibrarySeeder.AnimationFor(relativePath) is not { } gif) return null;
        try
        {
            var info = new FileInfo(_storage.GetFullPath(gif));
            if (!info.Exists) return null;
            var key = $"{info.FullName}|{info.LastWriteTimeUtc.Ticks}|{info.Length}";
            if (_lastAnimation is { } last && last.Key == key) return last.Animation;
            var animation = GifAnimation.Decode(info.FullName);
            if (animation is not null) _lastAnimation = new CachedAnimation(key, animation);
            return animation;
        }
        catch (Exception ex)
        {
            // Arquivo corrompido ou caminho inválido: a tela mostra a imagem estática.
            CrashLog.Write(ex);
            return null;
        }
    }

    /// <summary>Esquece as imagens em cache (ex.: após restaurar um backup ou trocar a imagem de um exercício).</summary>
    public static void ClearCache()
    {
        Cache.Clear();
        _lastAnimation = null;
    }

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

/// <summary>
/// Quadros já decodificados de um GIF animado, com a duração de cada um. O Avalonia mostra só o primeiro quadro de um
/// GIF; os controles <c>AnimatedImage</c> e <c>ZoomImage</c> trocam os quadros no ritmo do arquivo.
/// </summary>
public sealed class GifAnimation
{
    /// <summary>Limite de memória para todos os quadros juntos (GIFs maiores ficam estáticos).</summary>
    private const long MaxBytes = 96L * 1024 * 1024;

    private GifAnimation(IReadOnlyList<Bitmap> frames, IReadOnlyList<TimeSpan> durations)
    {
        Frames = frames;
        Durations = durations;
    }

    public IReadOnlyList<Bitmap> Frames { get; }
    public IReadOnlyList<TimeSpan> Durations { get; }

    /// <summary>Lê todos os quadros. Null se o arquivo tiver um quadro só, for grande demais ou não puder ser lido.</summary>
    public static GifAnimation? Decode(string fullPath)
    {
        using var codec = SKCodec.Create(fullPath);
        if (codec is null || codec.FrameCount < 2) return null;
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        if ((long)info.BytesSize * codec.FrameCount > MaxBytes) return null;

        var frameInfo = codec.FrameInfo;
        var decoded = new SKBitmap?[codec.FrameCount];
        try
        {
            var frames = new List<Bitmap>(codec.FrameCount);
            var durations = new List<TimeSpan>(codec.FrameCount);
            for (var i = 0; i < codec.FrameCount; i++)
            {
                // Um quadro parcial é desenhado sobre o quadro de que depende.
                var required = frameInfo[i].RequiredFrame;
                var prior = required >= 0 && required < i ? decoded[required]?.Copy() : null;
                var bitmap = prior ?? new SKBitmap(info);
                if (prior is null) bitmap.Erase(SKColors.Transparent);
                decoded[i] = bitmap;
                var result = codec.GetPixels(info, bitmap.GetPixels(), new SKCodecOptions(i, prior is null ? -1 : required));
                if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                {
                    foreach (var frame in frames) frame.Dispose();
                    return null;
                }

                frames.Add(new Bitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul, bitmap.GetPixels(),
                    new Avalonia.PixelSize(info.Width, info.Height), new Avalonia.Vector(96, 96), bitmap.RowBytes));
                // Como nos navegadores, durações muito curtas (ou ausentes) valem 100 ms.
                var milliseconds = frameInfo[i].Duration;
                durations.Add(TimeSpan.FromMilliseconds(milliseconds < 20 ? 100 : milliseconds));
            }
            return new GifAnimation(frames, durations);
        }
        finally
        {
            foreach (var bitmap in decoded) bitmap?.Dispose();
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

    /// <summary>
    /// Número inteiro. Grupos de milhar ("9.500" ou "12,000") valem o número inteiro, não 9,5: inteiros não têm casas
    /// decimais. Os demais formatos seguem <see cref="ParseDecimal"/> e são arredondados.
    /// </summary>
    public static int? ParseInt(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var compact = text.Trim().Replace(" ", "");
        if (IsGroupedInteger(compact))
            return int.TryParse(compact.Replace(".", "").Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var whole)
                ? whole
                : null;
        if (ParseDecimal(compact) is not { } value) return null;
        var rounded = Math.Round(value);
        return rounded >= int.MinValue && rounded <= int.MaxValue ? (int)rounded : null;
    }

    /// <summary>
    /// Quantidade ou valor com casas decimais (alimentos): "37,5" e "37.5" valem 37,5; o ponto seguido de grupos de 3 dígitos
    /// é separador de milhar, como se escreve em português ("1.250" vale 1250 e "1.250,5" vale 1250,5). Com zero à esquerda,
    /// o ponto volta a ser decimal ("0.125" vale 0,125).
    /// </summary>
    public static decimal? ParseAmount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var compact = text.Trim().Replace(" ", "");
        if (!IsDotGrouped(compact)) return ParseDecimal(compact);
        return decimal.TryParse(compact.Replace(".", "").Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    // "1.250", "12.000.000" ou "1.250,75": de 1 a 3 dígitos (sem zero à esquerda), grupos de 3 dígitos depois de cada ponto
    // e, opcionalmente, a parte decimal depois de uma vírgula.
    private static bool IsDotGrouped(string text)
    {
        var comma = text.IndexOf(',');
        if (comma >= 0 && (comma == text.Length - 1 || !text[(comma + 1)..].All(char.IsAsciiDigit))) return false;
        var groups = (comma < 0 ? text : text[..comma]).Split('.');
        return groups.Length >= 2 && groups[0].Length is >= 1 and <= 3 && groups[0][0] != '0'
               && groups.All(g => g.Length > 0 && g.All(char.IsAsciiDigit))
               && groups.Skip(1).All(g => g.Length == 3);
    }

    /// <summary>"9.500" ou "1,250,000": de 1 a 3 dígitos e depois só grupos de 3 dígitos, com um único tipo de separador.</summary>
    private static bool IsGroupedInteger(string text)
    {
        var groups = text.Split('.', ',');
        if (groups.Length < 2 || groups[0].Length is < 1 or > 3) return false;
        var separator = text[groups[0].Length];
        return text.Count(c => c == separator) == groups.Length - 1
               && groups.All(g => g.Length > 0 && g.All(char.IsAsciiDigit))
               && groups.Skip(1).All(g => g.Length == 3);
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

    /// <summary>Valor para editar sem perder casas decimais (o que foi digitado volta igual).</summary>
    public static string FormatExact(decimal? value) => value?.ToString("0.##########", CultureInfo.GetCultureInfo("pt-BR")) ?? "";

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
