using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Entities;

/// <summary>
/// Estado do aparelho (linha única, tabela UserSettings): versão da biblioteca, último backup e perfil ativo.
/// As preferências de cada pessoa ficam em <see cref="ProfileSettings"/>.
/// </summary>
public sealed class DeviceSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    /// <summary>Versão da biblioteca padrão de exercícios já aplicada.</summary>
    public int LibraryVersion { get; set; }

    public DateTime? LastBackupAt { get; set; }

    /// <summary>Último perfil usado: o app abre nele.</summary>
    public Guid? ActiveProfileId { get; set; }

    /// <summary>Mostra a lista de perfis ao abrir o app (aparelhos de família).</summary>
    public bool AskProfileOnStart { get; set; }

    /// <summary>Aviso único "Agora o GymTrack tem perfis", ligado pela migração de bancos existentes.</summary>
    public bool ShowProfilesIntro { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>Preferências de um perfil (uma linha por perfil).</summary>
public sealed class ProfileSettings : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }
    public ThemePreference Theme { get; set; } = ThemePreference.Dark;
    public WeightUnit WeightUnit { get; set; } = WeightUnit.Kg;
    public int DefaultRestSeconds { get; set; } = 90;
    public bool AutoStartRestTimer { get; set; } = true;
    public bool SoundEnabled { get; set; } = true;
    public bool VibrationEnabled { get; set; } = true;
    public bool NotificationsEnabled { get; set; } = true;
    public bool HapticsEnabled { get; set; } = true;
    public bool KeepScreenOn { get; set; } = true;
    public bool ShowRpe { get; set; }
    public bool ShowRir { get; set; }
    public decimal WeightIncrementKg { get; set; } = 2.5m;
    public DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Monday;

    // Metas diárias (nulas = sem meta). São escolhidas pela pessoa: o GymTrack não define metas sozinho.
    public int? DailyStepGoal { get; set; }
    public int? DailyCalorieGoalKcal { get; set; }
    public int? DailyProteinGoalG { get; set; }
    public int? DailyCarbsGoalG { get; set; }
    public int? DailyFatGoalG { get; set; }
    public int? DailyFiberGoalG { get; set; }
    public int? DailyWaterGoalMl { get; set; }

    public DateTime UpdatedAt { get; set; }

    /// <summary>Metas fora das faixas aceitas (vazio = todas válidas).</summary>
    public IEnumerable<string> InvalidGoals()
    {
        foreach (var (range, value) in DailyGoalLimits.Of(this))
            if (!range.Accepts(value))
                yield return range.Message;
    }

    /// <summary>
    /// Copia as preferências de outro perfil (um perfil novo começa com as do perfil que o criou).
    /// As metas diárias são pessoais e não são copiadas.
    /// </summary>
    public void CopyPreferencesFrom(ProfileSettings other)
    {
        Theme = other.Theme;
        WeightUnit = other.WeightUnit;
        DefaultRestSeconds = other.DefaultRestSeconds;
        AutoStartRestTimer = other.AutoStartRestTimer;
        SoundEnabled = other.SoundEnabled;
        VibrationEnabled = other.VibrationEnabled;
        NotificationsEnabled = other.NotificationsEnabled;
        HapticsEnabled = other.HapticsEnabled;
        KeepScreenOn = other.KeepScreenOn;
        ShowRpe = other.ShowRpe;
        ShowRir = other.ShowRir;
        WeightIncrementKg = other.WeightIncrementKg;
        FirstDayOfWeek = other.FirstDayOfWeek;
    }
}

/// <summary>Faixa aceita para uma meta diária.</summary>
public sealed record GoalRange(string Name, string Unit, int Min, int Max)
{
    public bool Accepts(int? value) => value is null || (value >= Min && value <= Max);

    public string Message => string.Create(PtBr, $"{Name}: informe um valor entre {Min:N0} e {Max:N0} {Unit}.");

    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
}

/// <summary>Faixas das metas diárias (usadas pela tela de metas e pela validação do backup).</summary>
public static class DailyGoalLimits
{
    public static readonly GoalRange Steps = new("Passos", "passos", 500, 100_000);
    public static readonly GoalRange Calories = new("Calorias", "kcal", 800, 8_000);
    public static readonly GoalRange Protein = new("Proteína", "g", 10, 500);
    public static readonly GoalRange Carbs = new("Carboidratos", "g", 10, 1_500);
    public static readonly GoalRange Fat = new("Gorduras", "g", 10, 500);
    public static readonly GoalRange Fiber = new("Fibras", "g", 5, 150);
    public static readonly GoalRange Water = new("Água", "ml", 250, 10_000);

    public static IEnumerable<(GoalRange Range, int? Value)> Of(ProfileSettings s) =>
    [
        (Steps, s.DailyStepGoal),
        (Calories, s.DailyCalorieGoalKcal),
        (Protein, s.DailyProteinGoalG),
        (Carbs, s.DailyCarbsGoalG),
        (Fat, s.DailyFatGoalG),
        (Fiber, s.DailyFiberGoalG),
        (Water, s.DailyWaterGoalMl)
    ];
}
