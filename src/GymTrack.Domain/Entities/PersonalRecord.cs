using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Entities;

/// <summary>
/// Recorde pessoal atual (dado derivado do histórico — sempre pode ser recalculado).
/// <see cref="PreviousValue"/> é o melhor valor antes deste recorde (nulo = primeira marca registrada).
/// </summary>
public sealed class PersonalRecord : Entity
{
    public Guid ExerciseId { get; set; }
    public RecordType RecordType { get; set; }
    public decimal Value { get; set; }
    public decimal? WeightKg { get; set; }
    public int? Reps { get; set; }
    public decimal? PreviousValue { get; set; }
    public Guid SessionId { get; set; }
    public Guid? SetId { get; set; }
    public DateOnly SessionDate { get; set; }
    public DateTime AchievedAt { get; set; }

    public bool IsImprovement => PreviousValue.HasValue;
}

/// <summary>Configurações do usuário (linha única).</summary>
public sealed class UserSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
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

    /// <summary>Versão da biblioteca padrão de exercícios já aplicada.</summary>
    public int LibraryVersion { get; set; }

    public DateTime? LastBackupAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
