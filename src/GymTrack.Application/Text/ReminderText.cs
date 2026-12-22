using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Text;

/// <summary>Textos dos lembretes locais: tela de configuração e avisos. Regras em docs/inicio-relatorios-lembretes.md.</summary>
public static class ReminderText
{
    public const string ScreenTitle = "Lembretes";

    public const string Intro =
        "Avisos opcionais, criados no próprio aparelho e sem internet. Todos começam desligados. Um aviso do dia não " +
        "aparece quando o assunto já foi registrado: treino feito ou em andamento, meta de água atingida, peso ou refeição registrados.";

    public const string Timing =
        "Para poupar bateria, o aviso pode chegar alguns minutos depois do horário escolhido. Os avisos são agendados " +
        "para os próximos dias e renovados sempre que você abre o GymTrack.";

    public const string Blocked =
        "As notificações do GymTrack estão desativadas neste aparelho: os lembretes ligados não vão aparecer.";

    public const string OpenSettings = "Permitir notificações";

    public const string PinNote = "Este perfil tem PIN: os avisos dele não mostram o nome do perfil nem o assunto.";

    public const string SeveralProfilesNote =
        "Há mais de um perfil neste aparelho: os avisos começam pelo primeiro nome do perfil. Tocar no aviso abre a tela do " +
        "assunto quando o perfil dele é o que está aberto.";

    /// <summary>Título e texto dos avisos de um perfil com PIN (nada do perfil aparece fora do app).</summary>
    public const string ProtectedTitle = "GymTrack";
    public const string ProtectedBody = "Lembrete de um perfil protegido por PIN.";

    public static string Name(ReminderKind kind, MealType? meal) => kind switch
    {
        ReminderKind.Workout => "Treino",
        ReminderKind.Water => "Água",
        ReminderKind.Weight => "Peso",
        ReminderKind.Meal => meal is { } m ? NutritionText.MealName(m) : "Refeição",
        ReminderKind.WeeklySummary => "Resumo semanal",
        _ => "Lembrete"
    };

    public static string Description(ReminderKind kind, MealType? meal) => kind switch
    {
        ReminderKind.Workout => "Nos dias escolhidos, se você ainda não treinou e não há treino em andamento.",
        ReminderKind.Water =>
            $"Do primeiro ao último horário, a cada intervalo (no máximo {ReminderRules.MaxWaterPerDay} por dia), até atingir a meta de água do dia.",
        ReminderKind.Weight => "Pesar-se nos mesmos dias e horário deixa a comparação mais justa.",
        ReminderKind.Meal => $"Para registrar {MealWithArticle(meal)} no diário, se ainda não foi registrado.",
        ReminderKind.WeeklySummary => "Um aviso por semana que abre o relatório da semana: treinos, atividade, alimentação e corpo.",
        _ => ""
    };

    /// <summary>Título e texto do aviso. A água cita a meta do dia quando ela existe (nunca o quanto falta).</summary>
    public static (string Title, string Body) Notification(ReminderKind kind, MealType? meal, int? waterGoalMl) => kind switch
    {
        ReminderKind.Workout => ("Hora do treino", "O treino de hoje ainda não foi registrado. Bom treino!"),
        ReminderKind.Water => ("Hora de beber água", waterGoalMl is { } goal
            ? $"Registre a água para acompanhar a meta de {NutritionText.Liters(goal)}."
            : "Beba água e registre para acompanhar o dia."),
        ReminderKind.Weight => ("Registro de peso", "Hora de se pesar e registrar o peso."),
        ReminderKind.Meal => (Name(kind, meal), $"Registre {MealWithArticle(meal)} no diário alimentar."),
        ReminderKind.WeeklySummary => ("Resumo da semana", "Veja como foi a sua semana: treinos, atividade e alimentação."),
        _ => ("GymTrack", "Lembrete.")
    };

    /// <summary>Com vários perfis no aparelho: "Ana: Hora do treino".</summary>
    public static string WithProfile(string title, string profileName) => $"{FirstName(profileName)}: {title}";

    public static string FirstName(string name)
    {
        var first = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrEmpty(first) ? name.Trim() : first;
    }

    /// <summary>"o café da manhã", "a ceia".</summary>
    public static string MealWithArticle(MealType? meal) => meal switch
    {
        MealType.Supper => "a ceia",
        { } m => "o " + NutritionText.MealName(m).ToLowerInvariant(),
        null => "a refeição"
    };

    public static string IntervalName(int minutes) => Labels.Count(minutes / 60, "hora", "horas");

    /// <summary>Horário em minutos desde a meia-noite: "07:30".</summary>
    public static string Time(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    /// <summary>Resumo do lembrete para leitores de tela e para a linha fechada do cartão.</summary>
    public static string Summary(ReminderKind kind, bool enabled, int timeMinutes, WeekDays days, int? interval, int? end)
    {
        if (!enabled) return "Desligado";
        var when = kind == ReminderKind.Water && interval is { } i && end is { } e
            ? $"das {Time(timeMinutes)} às {Time(e)}, a cada {IntervalName(i)}"
            : $"às {Time(timeMinutes)}";
        return $"Ligado: {DaysName(days)}, {when}";
    }

    /// <summary>"todos os dias", "de segunda a sexta", "seg, qua e sex".</summary>
    public static string DaysName(WeekDays days)
    {
        if (days == ReminderRules.AllDays) return "todos os dias";
        if (days == ReminderRules.Weekdays) return "de segunda a sexta";
        if (days == (WeekDays.Saturday | WeekDays.Sunday)) return "sábado e domingo";
        var names = Enumerable.Range(0, 7).Where(d => days.Includes((DayOfWeek)d)).Select(d => DayName((DayOfWeek)d)).ToList();
        return names.Count switch
        {
            0 => "nenhum dia",
            1 => names[0],
            _ => $"{string.Join(", ", names[..^1])} e {names[^1]}"
        };
    }

    public static string DayName(DayOfWeek day) => Labels.WeekDayName(day);
}
