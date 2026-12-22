using System.Globalization;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Infrastructure.Seed;

namespace GymTrack.Mobile.Helpers;

public static class ThemeHelper
{
    private const string PrefTheme = "theme.preference";

    /// <summary>
    /// Último tema aplicado, guardado fora do banco: a primeira tela já abre com ele, sem passar pelo escuro enquanto as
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
        if (Microsoft.Maui.Controls.Application.Current is not { } app) return;
        app.UserAppTheme = preference switch
        {
            ThemePreference.Light => AppTheme.Light,
            ThemePreference.Dark => AppTheme.Dark,
            _ => AppTheme.Unspecified
        };
        Preferences.Default.Set(PrefTheme, (int)preference);
        ApplySystemBars();
    }

    /// <summary>
    /// Ajusta as barras do sistema ao tema em uso (no Android, fundo e cor dos ícones da barra de status e de navegação).
    /// O iOS acompanha o tema sozinho.
    /// </summary>
    /// <param name="forceDark">Barras pretas com ícones claros em qualquer tema (telas de fundo preto, como o visualizador de imagens).</param>
    public static void ApplySystemBars(bool forceDark = false)
    {
#if ANDROID
        if (forceDark)
            GymTrack.Mobile.Platforms.Android.SystemBars.Apply(true, Colors.Black, Colors.Black);
        else
            GymTrack.Mobile.Platforms.Android.SystemBars.Apply(Palette.IsDark, Palette.Background, Palette.Surface);
#endif
    }
}

/// <summary>Cores do design system para uso em código (gráficos e controles desenhados). Espelham Resources/Styles/Colors.xaml.</summary>
public static class Palette
{
    public static bool IsDark => Microsoft.Maui.Controls.Application.Current?.RequestedTheme != AppTheme.Light;

    public static Color Accent { get; } = Color.FromArgb("#E0B23E");
    public static Color Danger => IsDark ? Color.FromArgb("#FF5A5F") : Color.FromArgb("#C9343A");
    public static Color Warning => IsDark ? Color.FromArgb("#FF8A3D") : Color.FromArgb("#B85A0E");
    public static Color Success => IsDark ? Color.FromArgb("#4CC38A") : Color.FromArgb("#1E7F4F");
    public static Color Info { get; } = Color.FromArgb("#4DB6FF"); // mesmo valor nos dois temas (Colors.xaml); não usar em texto no claro
    public static Color AccentText => IsDark ? Accent : Color.FromArgb("#83650F");
    /// <summary>Linhas, colunas e mapa de calor: no tema claro, um dourado mais escuro para destacar no fundo branco.</summary>
    public static Color ChartAccent => IsDark ? Accent : Color.FromArgb("#B8860B");
    public static Color Background => IsDark ? Color.FromArgb("#0E0D0B") : Color.FromArgb("#F7F6F3");
    public static Color Surface => IsDark ? Color.FromArgb("#181613") : Colors.White;
    public static Color SurfaceAlt => IsDark ? Color.FromArgb("#221F1B") : Color.FromArgb("#F1EEE8");
    public static Color Border => IsDark ? Color.FromArgb("#2D2924") : Color.FromArgb("#E5E0D7");
    public static Color TextPrimary => IsDark ? Color.FromArgb("#F5F2EC") : Color.FromArgb("#17140F");
    public static Color TextSecondary => IsDark ? Color.FromArgb("#A8A096") : Color.FromArgb("#5F584E");
    public static Color TextTertiary => IsDark ? Color.FromArgb("#6F685F") : Color.FromArgb("#8C8478");

    /// <summary>Cor de tendência: alta (dourado), queda (vermelho), igual (neutro).</summary>
    /// <summary>Cor de cada fase do ciclo (barra das fases, calendário e listas).</summary>
    public static Color Phase(GymTrack.Domain.Enums.CyclePhaseKind kind) => kind switch
    {
        GymTrack.Domain.Enums.CyclePhaseKind.Adaptation => Info,
        GymTrack.Domain.Enums.CyclePhaseKind.Hypertrophy => ChartAccent,
        GymTrack.Domain.Enums.CyclePhaseKind.Strength => Danger,
        GymTrack.Domain.Enums.CyclePhaseKind.Intensification => Warning,
        GymTrack.Domain.Enums.CyclePhaseKind.Recovery => Success,
        _ => TextTertiary
    };

    public static Color Trend(int sign) => sign > 0 ? AccentText : sign < 0 ? Danger : TextTertiary;

    /// <summary>Faixa da recuperação estimada: baixa (vermelho), intermediária (laranja), elevada (verde).</summary>
    public static Color Recovery(GymTrack.Domain.Analytics.RecoveryLevel level) => level switch
    {
        GymTrack.Domain.Analytics.RecoveryLevel.Low => Danger,
        GymTrack.Domain.Analytics.RecoveryLevel.Intermediate => Warning,
        _ => Success
    };
}

/// <summary>Converte caminhos relativos de mídia em ImageSource (arquivos locais; funciona offline).</summary>
public static class MediaImage
{
    private static IMediaStorage? _storage;

    public static void Configure(IMediaStorage storage) => _storage = storage;

    public static ImageSource From(string? relativePath, int muscleGroupId = MuscleGroupIds.FullBody)
    {
        if (_storage is null) return ImageSource.FromFile("dotnet_bot.png");
        foreach (var candidate in new[] { relativePath, MediaPaths.PlaceholderFor(muscleGroupId) })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            try
            {
                var full = _storage.GetFullPath(candidate);
                if (File.Exists(full)) return ImageSource.FromFile(full);
            }
            catch (InvalidOperationException)
            {
                // caminho inválido: tenta o próximo
            }
        }
        return ImageSource.FromFile(_storage.GetFullPath(MediaPaths.PlaceholderFor(MuscleGroupIds.FullBody)));
    }

    /// <summary>
    /// Para telas de destaque (detalhe do exercício e ampliação): o GIF da ilustração, se houver; senão, a imagem estática.
    /// Exiba com <c>IsAnimationPlaying="True"</c>. Listas e histórico continuam com <see cref="From"/> (miniaturas leves).
    /// </summary>
    public static ImageSource Animated(string? relativePath, int muscleGroupId = MuscleGroupIds.FullBody)
    {
        if (_storage is not null && ExerciseLibrarySeeder.AnimationFor(relativePath) is { } animation)
        {
            try
            {
                var full = _storage.GetFullPath(animation);
                if (File.Exists(full)) return ImageSource.FromFile(full);
            }
            catch (InvalidOperationException)
            {
                // caminho inválido: usa a imagem estática
            }
        }
        return From(relativePath, muscleGroupId);
    }

    /// <summary>Foto do usuário sem placeholder (ex.: foto do perfil): nulo se não houver arquivo.</summary>
    public static ImageSource? Optional(string? relativePath)
    {
        if (_storage is null || string.IsNullOrWhiteSpace(relativePath)) return null;
        try
        {
            var full = _storage.GetFullPath(relativePath);
            return File.Exists(full) ? ImageSource.FromFile(full) : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    public static string? FullPath(string? relativePath) =>
        _storage is null || string.IsNullOrWhiteSpace(relativePath) ? null : _storage.GetFullPath(relativePath);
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
