using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>
/// Lembretes locais opcionais. A configuração é do perfil (enquanto a pessoa não mexe, vale o padrão desligado, que
/// não é gravado). A agenda reúne os lembretes ligados de todos os perfis do aparelho, porque o aviso chega com o app
/// fechado ou com outro perfil aberto; o app a entrega ao sistema e a refaz ao abrir, ao voltar e ao sair da tela
/// (<see cref="ReminderPlanner"/>). Nada sai do aparelho.
/// </summary>
public sealed class ReminderService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    /// <summary>Os lembretes oferecidos, na ordem da tela.</summary>
    public static IReadOnlyList<(ReminderKind Kind, MealType? Meal)> Offered { get; } =
    [
        (ReminderKind.Workout, null),
        (ReminderKind.Water, null),
        (ReminderKind.Weight, null),
        .. ReminderRules.Meals.Select(m => (ReminderKind.Meal, (MealType?)m)),
        (ReminderKind.WeeklySummary, null)
    ];

    public async Task<ReminderOverview> GetAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var stored = await uow.Reminders.ListAsync(ct);
        var settings = await uow.Settings.GetAsync(ct);
        var program = await uow.Programs.GetActiveAsync(ct);
        var profiles = await uow.Profiles.ListAsync(ct);
        var profile = profiles.FirstOrDefault(p => p.Id == uow.ProfileId);

        var items = Offered
            .Select(o => stored.FirstOrDefault(r => r.Kind == o.Kind && r.Meal == o.Meal) ?? ReminderRules.CreateDefault(o.Kind, o.Meal))
            .Select(ReminderSetting.From)
            .ToList();
        var programDays = program?.Templates.Where(t => !t.IsArchived).Aggregate(WeekDays.None, (days, t) => days | t.ScheduledDays) ?? WeekDays.None;
        return new ReminderOverview(items, settings.FirstDayOfWeek, programDays, program?.Name, profile?.HasPin == true, profiles.Count > 1);
    }

    /// <summary>Grava um lembrete do perfil em uso (cria na primeira alteração). Configuração inválida não é gravada.</summary>
    public async Task<ReminderSetting> SaveAsync(ReminderSetting setting, CancellationToken ct = default)
    {
        if (!Offered.Contains((setting.Kind, setting.Meal)))
            throw new ValidationException(["Lembrete não disponível."]);
        if (setting.Validate() is { Count: > 0 } errors)
            throw new ValidationException(errors);

        await using var uow = await uowFactory.CreateAsync();
        var stored = (await uow.Reminders.ListAsync(ct)).FirstOrDefault(r => r.Kind == setting.Kind && r.Meal == setting.Meal);
        var now = clock.UtcNow;
        if (stored is null)
        {
            stored = setting.ToEntity();
            stored.CreatedAt = now;
            uow.Reminders.Add(stored);
        }
        else
        {
            stored.IsEnabled = setting.IsEnabled;
            stored.TimeMinutes = setting.TimeMinutes;
            stored.Days = setting.Days;
            stored.IntervalMinutes = setting.IntervalMinutes;
            stored.EndTimeMinutes = setting.EndTimeMinutes;
        }
        stored.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);
        return ReminderSetting.From(stored);
    }

    /// <summary>
    /// Os avisos dos próximos dias de todos os perfis, já com o texto final, no limite de
    /// <see cref="ReminderPlanner.MaxScheduled"/>. Vazio quando nenhum perfil tem lembrete ligado.
    /// </summary>
    public async Task<IReadOnlyList<PlannedReminder>> BuildPlanAsync(CancellationToken ct = default)
    {
        IReadOnlyList<Profile> profiles;
        await using (var uow = await uowFactory.CreateAsync())
            profiles = await uow.Profiles.ListAsync(ct);

        var now = clock.LocalNow;
        var today = DateOnly.FromDateTime(now);
        var several = profiles.Count > 1;
        var plan = new List<PlannedReminder>();
        foreach (var profile in profiles)
        {
            await using var uow = await uowFactory.CreateForProfileAsync(profile.Id);
            var enabled = (await uow.Reminders.ListAsync(ct)).Where(r => r.IsEnabled).ToList();
            if (enabled.Count == 0) continue;
            var settings = await uow.Settings.GetAsync(ct);
            var facts = await FactsAsync(uow, enabled, settings, today, ct);
            foreach (var occurrence in ReminderPlanner.Plan(enabled, facts, now))
            {
                var (title, body) = Texts(profile, several, occurrence, settings);
                var day = DateOnly.FromDateTime(occurrence.At);
                plan.Add(new PlannedReminder(profile.Id, occurrence, clock.ToUtc(occurrence.At), title, body,
                    occurrence.Kind == ReminderKind.WeeklySummary ? SummaryDay(day, settings.FirstDayOfWeek) : day));
            }
        }
        return ReminderPlanner.Limit(plan, p => p.Occurrence);
    }

    /// <summary>O que o perfil já registrou hoje (só o que os lembretes ligados precisam).</summary>
    internal static async Task<ReminderFacts> FactsAsync(IUnitOfWork uow, IReadOnlyCollection<Reminder> enabled, ProfileSettings settings,
        DateOnly today, CancellationToken ct)
    {
        bool Has(ReminderKind kind) => enabled.Any(r => r.Kind == kind);
        var workoutDone = Has(ReminderKind.Workout) && (await uow.Sessions.GetSessionDaysAsync(today, today, ct)).Count > 0;
        var activeSession = Has(ReminderKind.Workout) && await uow.Sessions.GetActiveAsync(ct) is not null;
        var water = Has(ReminderKind.Water) ? (await uow.WaterEntries.ListAsync(today, today, ct)).Sum(e => e.AmountMl) : 0;
        var weight = Has(ReminderKind.Weight) && (await uow.BodyMeasurements.ListAsync(today, today, ct)).Any(m => m.WeightKg is not null);
        var meals = Has(ReminderKind.Meal)
            ? (await uow.FoodEntries.ListAsync(today, today, ct)).Select(e => e.Meal).ToHashSet()
            : [];
        return new ReminderFacts(workoutDone, activeSession, water, settings.DailyWaterGoalMl, weight, meals);
    }

    /// <summary>
    /// Texto do aviso: com PIN, nada do perfil (nem o assunto); com vários perfis, o primeiro nome antes do título.
    /// </summary>
    internal static (string Title, string Body) Texts(Profile profile, bool severalProfiles, ReminderOccurrence occurrence, ProfileSettings settings)
    {
        if (profile.HasPin) return (ReminderText.ProtectedTitle, ReminderText.ProtectedBody);
        var (title, body) = ReminderText.Notification(occurrence.Kind, occurrence.Meal, settings.DailyWaterGoalMl);
        return (severalProfiles ? ReminderText.WithProfile(title, profile.Name) : title, body);
    }

    /// <summary>
    /// Dia do relatório aberto pelo resumo semanal: a semana que termina no dia do aviso ou, se o aviso cai no primeiro
    /// dia da semana, a semana que acabou de terminar.
    /// </summary>
    internal static DateOnly SummaryDay(DateOnly day, DayOfWeek firstDayOfWeek) =>
        day.DayOfWeek == firstDayOfWeek ? day.AddDays(-1) : day;
}
