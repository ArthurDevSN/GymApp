using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Services;

/// <summary>
/// Limites e padrões dos lembretes locais. Todos são opcionais (desligados até a pessoa ligar) e moderados: um horário
/// por dia escolhido, exceto a água, que tem de 2 a 4 horas de intervalo, entre 6h e 22h e no máximo
/// <see cref="MaxWaterPerDay"/> por dia.
/// </summary>
public static class ReminderRules
{
    public const int MinutesPerDay = 24 * 60;
    public const int MinWaterIntervalMinutes = 120;
    public const int MaxWaterIntervalMinutes = 240;
    public const int MaxWaterPerDay = 8;
    public const int WaterEarliestMinutes = 6 * 60;
    public const int WaterLatestMinutes = 22 * 60;

    public const WeekDays AllDays = WeekDays.Sunday | WeekDays.Monday | WeekDays.Tuesday | WeekDays.Wednesday
                                    | WeekDays.Thursday | WeekDays.Friday | WeekDays.Saturday;

    public const WeekDays Weekdays = WeekDays.Monday | WeekDays.Tuesday | WeekDays.Wednesday | WeekDays.Thursday | WeekDays.Friday;

    /// <summary>Intervalos oferecidos para a água, em minutos.</summary>
    public static IReadOnlyList<int> WaterIntervals { get; } = [120, 180, 240];

    /// <summary>Refeições com lembrete (as principais do dia).</summary>
    public static IReadOnlyList<MealType> Meals { get; } = [MealType.Breakfast, MealType.Lunch, MealType.Dinner];

    /// <summary>Lembrete desligado com os horários sugeridos para cada tipo (nada é gravado até a pessoa ligar).</summary>
    public static Reminder CreateDefault(ReminderKind kind, MealType? meal = null) => kind switch
    {
        ReminderKind.Workout => new Reminder { Kind = kind, TimeMinutes = 18 * 60, Days = Weekdays },
        ReminderKind.Water => new Reminder
        {
            Kind = kind, TimeMinutes = 9 * 60, EndTimeMinutes = 21 * 60, IntervalMinutes = 180, Days = AllDays
        },
        ReminderKind.Weight => new Reminder { Kind = kind, TimeMinutes = 7 * 60 + 30, Days = WeekDays.Monday },
        ReminderKind.Meal => new Reminder
        {
            Kind = kind,
            Meal = meal ?? MealType.Breakfast,
            TimeMinutes = (meal ?? MealType.Breakfast) switch
            {
                MealType.Breakfast => 8 * 60,
                MealType.MorningSnack => 10 * 60,
                MealType.Lunch => 12 * 60 + 30,
                MealType.AfternoonSnack => 16 * 60,
                MealType.Dinner => 20 * 60,
                MealType.Supper => 22 * 60,
                _ => 12 * 60
            },
            Days = AllDays
        },
        ReminderKind.WeeklySummary => new Reminder { Kind = kind, TimeMinutes = 19 * 60, Days = WeekDays.Sunday },
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>Problemas do lembrete (vazio = válido). As mesmas regras valem na restauração do backup.</summary>
    public static IEnumerable<string> Validate(Reminder r)
    {
        if (!Enum.IsDefined(r.Kind))
        {
            yield return "Tipo de lembrete inválido.";
            yield break;
        }
        if (r.TimeMinutes is < 0 or >= MinutesPerDay)
            yield return "Escolha um horário válido.";
        if ((int)r.Days is < 1 or > (int)AllDays)
            yield return "Escolha pelo menos um dia da semana.";
        else if (r.Kind == ReminderKind.WeeklySummary && !IsSingleDay(r.Days))
            yield return "O resumo semanal é enviado em um único dia da semana.";

        if (r.Kind == ReminderKind.Meal)
        {
            if (r.Meal is not { } meal || !Enum.IsDefined(meal))
                yield return "Escolha a refeição do lembrete.";
        }
        else if (r.Meal is not null)
        {
            yield return "Só o lembrete de alimentação tem refeição.";
        }

        if (r.Kind != ReminderKind.Water)
        {
            if (r.IntervalMinutes is not null || r.EndTimeMinutes is not null)
                yield return "Só o lembrete de água tem intervalo.";
            yield break;
        }

        if (r.IntervalMinutes is not { } interval || interval is < MinWaterIntervalMinutes or > MaxWaterIntervalMinutes)
        {
            yield return "Intervalo da água: de 2 a 4 horas.";
            yield break;
        }
        if (r.EndTimeMinutes is not { } end || end < r.TimeMinutes)
        {
            yield return "O último lembrete de água precisa ser no mesmo horário ou depois do primeiro.";
            yield break;
        }
        if (r.TimeMinutes < WaterEarliestMinutes || end > WaterLatestMinutes)
            yield return "Os lembretes de água ficam entre 6h e 22h.";
        else if ((end - r.TimeMinutes) / interval + 1 > MaxWaterPerDay)
            yield return $"No máximo {MaxWaterPerDay} lembretes de água por dia: aumente o intervalo ou encurte o horário.";
    }

    public static bool IsValid(Reminder r) => !Validate(r).Any();

    /// <summary>Horários de um dia, em minutos: um só; na água, do primeiro ao último a cada intervalo.</summary>
    public static IReadOnlyList<int> TimesOfDay(Reminder r)
    {
        if (r.Kind != ReminderKind.Water || r.IntervalMinutes is not { } interval || interval <= 0 || r.EndTimeMinutes is not { } end)
            return [r.TimeMinutes];
        var times = new List<int>();
        for (var t = r.TimeMinutes; t <= end && times.Count < MaxWaterPerDay; t += interval)
            times.Add(t);
        return times;
    }

    public static bool IsSingleDay(WeekDays days) => days != WeekDays.None && ((int)days & ((int)days - 1)) == 0;
}

/// <summary>O que o perfil já registrou hoje, no momento do agendamento.</summary>
public sealed record ReminderFacts(
    bool WorkoutDoneToday,
    bool HasActiveSession,
    int WaterTodayMl,
    int? WaterGoalMl,
    bool WeightLoggedToday,
    IReadOnlySet<MealType> MealsLoggedToday)
{
    public static readonly ReminderFacts None = new(false, false, 0, null, false, new HashSet<MealType>());
}

/// <summary>Um disparo planejado (horário local do aparelho).</summary>
public sealed record ReminderOccurrence(ReminderKind Kind, MealType? Meal, DateTime At);

/// <summary>
/// Agenda dos lembretes: os disparos dos próximos <see cref="HorizonDays"/> dias, refeita sempre que o app abre, volta a
/// ficar visível ou sai da tela. Como tudo o que a pessoa registra passa pelo app aberto, o que já foi feito hoje tira o
/// lembrete de hoje: treino concluído ou em andamento, meta de água atingida, peso registrado, refeição registrada. Nos
/// dias seguintes, nada foi registrado ainda; se a pessoa registrar, a agenda é refeita.
/// </summary>
public static class ReminderPlanner
{
    public const int HorizonDays = 7;

    /// <summary>Limite de disparos agendados de todos os perfis (o iOS guarda no máximo 64 notificações pendentes por app).</summary>
    public const int MaxScheduled = 60;

    public static IReadOnlyList<ReminderOccurrence> Plan(IEnumerable<Reminder> reminders, ReminderFacts facts, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var end = now.AddDays(HorizonDays);
        var list = new List<ReminderOccurrence>();
        foreach (var reminder in reminders.Where(r => r.IsEnabled && ReminderRules.IsValid(r)))
        {
            for (var day = today; day.ToDateTime(TimeOnly.MinValue) <= end; day = day.AddDays(1))
            {
                if (!reminder.Days.Includes(day.DayOfWeek)) continue;
                if (day == today && IsDoneToday(reminder, facts)) continue;
                foreach (var minutes in ReminderRules.TimesOfDay(reminder))
                {
                    var at = day.ToDateTime(TimeOnly.MinValue).AddMinutes(minutes);
                    if (at > now && at <= end) list.Add(new ReminderOccurrence(reminder.Kind, reminder.Meal, at));
                }
            }
        }
        return list.OrderBy(o => o.At).ThenBy(o => o.Kind).ThenBy(o => o.Meal).ToList();
    }

    /// <summary>O lembrete de hoje já não faz sentido (o resumo semanal nunca é tirado por isso).</summary>
    public static bool IsDoneToday(Reminder reminder, ReminderFacts facts) => reminder.Kind switch
    {
        ReminderKind.Workout => facts.WorkoutDoneToday || facts.HasActiveSession,
        ReminderKind.Water => facts.WaterGoalMl is { } goal && facts.WaterTodayMl >= goal,
        ReminderKind.Weight => facts.WeightLoggedToday,
        ReminderKind.Meal => reminder.Meal is { } meal && facts.MealsLoggedToday.Contains(meal),
        _ => false
    };

    /// <summary>
    /// Aplica o limite total: entram primeiro o resumo semanal, o treino, o peso e as refeições; a água preenche as vagas
    /// que sobrarem, das mais próximas para as mais distantes. O resultado volta em ordem de horário.
    /// </summary>
    public static IReadOnlyList<T> Limit<T>(IEnumerable<T> items, Func<T, ReminderOccurrence> occurrence, int max = MaxScheduled) =>
        items.OrderBy(i => Priority(occurrence(i).Kind))
            .ThenBy(i => occurrence(i).At)
            .Take(Math.Max(0, max))
            .OrderBy(i => occurrence(i).At)
            .ToList();

    private static int Priority(ReminderKind kind) => kind switch
    {
        ReminderKind.WeeklySummary => 0,
        ReminderKind.Workout => 1,
        ReminderKind.Weight => 2,
        ReminderKind.Meal => 3,
        _ => 4
    };
}
