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
    public DateTime UpdatedAt { get; set; }

    /// <summary>Copia as preferências de outro perfil (um perfil novo começa com as do perfil que o criou).</summary>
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
