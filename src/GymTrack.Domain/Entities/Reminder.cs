using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Entities;

/// <summary>
/// Lembrete local de um perfil (treino, água, peso, refeição ou resumo semanal). Opcional: só existe ligado quando a
/// pessoa liga. Horários em minutos desde a meia-noite, no horário do aparelho. Regras e limites em
/// <see cref="Services.ReminderRules"/>; o agendamento é calculado por <see cref="Services.ReminderPlanner"/>.
/// </summary>
public sealed class Reminder : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }
    public ReminderKind Kind { get; set; }

    /// <summary>Refeição do lembrete de alimentação (nula nos outros tipos).</summary>
    public MealType? Meal { get; set; }

    public bool IsEnabled { get; set; }

    /// <summary>Horário do lembrete (na água, o primeiro do dia), em minutos desde a meia-noite.</summary>
    public int TimeMinutes { get; set; }

    /// <summary>Dias da semana (no resumo semanal, exatamente um).</summary>
    public WeekDays Days { get; set; }

    /// <summary>Água: intervalo entre os lembretes, em minutos (nulo nos outros tipos).</summary>
    public int? IntervalMinutes { get; set; }

    /// <summary>Água: último horário possível do dia, em minutos desde a meia-noite (nulo nos outros tipos).</summary>
    public int? EndTimeMinutes { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
