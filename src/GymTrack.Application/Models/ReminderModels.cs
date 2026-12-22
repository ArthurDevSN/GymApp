using System.Globalization;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Models;

/// <summary>Um lembrete na tela de configuração: o gravado ou, enquanto a pessoa não mexe nele, o padrão desligado.</summary>
public sealed record ReminderSetting(
    ReminderKind Kind,
    MealType? Meal,
    bool IsEnabled,
    int TimeMinutes,
    WeekDays Days,
    int? IntervalMinutes,
    int? EndTimeMinutes)
{
    public static ReminderSetting From(Reminder r) =>
        new(r.Kind, r.Meal, r.IsEnabled, r.TimeMinutes, r.Days, r.IntervalMinutes, r.EndTimeMinutes);

    public Reminder ToEntity() => new()
    {
        Kind = Kind,
        Meal = Meal,
        IsEnabled = IsEnabled,
        TimeMinutes = TimeMinutes,
        Days = Days,
        IntervalMinutes = IntervalMinutes,
        EndTimeMinutes = EndTimeMinutes
    };

    /// <summary>Problemas da configuração (vazio = pode ser gravada), pelas regras de <see cref="ReminderRules"/>.</summary>
    public IReadOnlyList<string> Validate() => ReminderRules.Validate(ToEntity()).ToList();
}

/// <summary>Lembretes do perfil em uso e o que a tela precisa para configurá-los.</summary>
/// <param name="ProgramDays">Dias das fichas do programa ativo (para o lembrete de treino); nenhum sem programa ou sem dias.</param>
/// <param name="HasPin">O perfil tem PIN: os avisos não mostram nome nem assunto.</param>
/// <param name="SeveralProfiles">Há mais de um perfil no aparelho: os avisos começam pelo primeiro nome do perfil.</param>
public sealed record ReminderOverview(
    IReadOnlyList<ReminderSetting> Items,
    DayOfWeek FirstDayOfWeek,
    WeekDays ProgramDays,
    string? ProgramName,
    bool HasPin,
    bool SeveralProfiles)
{
    public bool AnyEnabled => Items.Any(i => i.IsEnabled);
}

/// <summary>
/// Um aviso pronto para o sistema agendar: o texto final, o horário local (<see cref="ReminderOccurrence.At"/>) e o
/// mesmo instante em UTC. <see cref="LinkDate"/> é o dia que a tela aberta pelo toque mostra (no resumo semanal, um
/// dia da semana resumida).
/// </summary>
public sealed record PlannedReminder(
    Guid ProfileId,
    ReminderOccurrence Occurrence,
    DateTime AtUtc,
    string Title,
    string Body,
    DateOnly LinkDate)
{
    public ReminderKind Kind => Occurrence.Kind;
    public MealType? Meal => Occurrence.Meal;
    public DateTime At => Occurrence.At;

    /// <summary>Assunto do aviso: um aviso novo do mesmo perfil e assunto substitui o anterior ainda não lido.</summary>
    public string Topic => $"{ProfileId:N}.{(int)Kind}.{(int?)Meal ?? 0}";
}

/// <summary>O assunto de um aviso tocado, levado nos dados da notificação.</summary>
public sealed record ReminderLink(Guid ProfileId, ReminderKind Kind, MealType? Meal, DateOnly Date)
{
    public const string ProfileKey = "gymtrack.reminder.profile";
    public const string KindKey = "gymtrack.reminder.kind";
    public const string MealKey = "gymtrack.reminder.meal";
    public const string DateKey = "gymtrack.reminder.date";
    private const string DateFormat = "yyyy-MM-dd";

    public static ReminderLink From(PlannedReminder reminder) => new(reminder.ProfileId, reminder.Kind, reminder.Meal, reminder.LinkDate);

    public IReadOnlyList<(string Key, string Value)> ToValues() =>
    [
        (ProfileKey, ProfileId.ToString("N")),
        (KindKey, ((int)Kind).ToString(CultureInfo.InvariantCulture)),
        (MealKey, Meal is { } meal ? ((int)meal).ToString(CultureInfo.InvariantCulture) : ""),
        (DateKey, Date.ToString(DateFormat, CultureInfo.InvariantCulture))
    ];

    /// <summary>Lê os dados de um aviso; nulo se não for um lembrete do GymTrack (ou se os dados estiverem incompletos).</summary>
    public static ReminderLink? Parse(Func<string, string?> value)
    {
        if (!Guid.TryParseExact(value(ProfileKey), "N", out var profile)
            || !int.TryParse(value(KindKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out var kind)
            || !Enum.IsDefined((ReminderKind)kind)
            || !DateOnly.TryParseExact(value(DateKey), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return null;
        MealType? meal = int.TryParse(value(MealKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) && Enum.IsDefined((MealType)m)
            ? (MealType)m
            : null;
        return new ReminderLink(profile, (ReminderKind)kind, meal, date);
    }
}
