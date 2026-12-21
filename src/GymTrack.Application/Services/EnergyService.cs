using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>
/// Balanço energético do perfil: metabolismo basal (Mifflin–St Jeor), energia ativa (registrada ou estimada sem contar
/// nada duas vezes), gasto total e saldo contra o consumo do diário. Tudo é derivado na hora, nada é gravado: são
/// estimativas, identificadas como tal nas telas (veja <see cref="EnergyBalanceCalculator"/>).
/// </summary>
public sealed class EnergyService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    /// <summary>Dias da média do gasto total (referência para a meta de calorias, nunca meta automática).</summary>
    public const int AverageDays = 14;

    /// <summary>O dia escolhido (sem dia, ou num dia futuro: hoje) e os 14 dias até ele.</summary>
    public async Task<EnergyOverview> GetOverviewAsync(DateOnly? day = null, CancellationToken ct = default)
    {
        var date = NotAfterToday(day);
        await using var uow = await uowFactory.CreateAsync();
        var from = date.AddDays(-(AverageDays - 1));
        var days = await CalculateDaysAsync(uow, from, date, null, ct);
        var (average, count) = EnergyBalanceCalculator.AverageTotal(days);
        var goal = (await uow.Settings.GetAsync(ct)).DailyCalorieGoalKcal;
        return new EnergyOverview(days[^1], days, average, count, goal, from, date);
    }

    public async Task<EnergyDay> GetDayAsync(DateOnly? day = null, CancellationToken ct = default)
    {
        var date = NotAfterToday(day);
        await using var uow = await uowFactory.CreateAsync();
        return (await CalculateDaysAsync(uow, date, date, null, ct))[0];
    }

    private DateOnly NotAfterToday(DateOnly? day) => day is { } d && d < clock.Today ? d : clock.Today;

    /// <summary>
    /// Um <see cref="EnergyDay"/> por dia do período, do mais antigo ao mais recente.
    /// <paramref name="foodEntries"/>: registros do diário já lidos no período (nulo = ler aqui).
    /// </summary>
    internal static async Task<IReadOnlyList<EnergyDay>> CalculateDaysAsync(
        IUnitOfWork uow, DateOnly from, DateOnly to, IReadOnlyList<FoodEntry>? foodEntries, CancellationToken ct)
    {
        if (to < from) throw new ArgumentOutOfRangeException(nameof(to));
        var profile = uow.ProfileId is { } id ? await uow.Profiles.GetAsync(id, ct) : null;

        // Todo o histórico de peso (poucos milhares de linhas): o dia usa o último peso até ele.
        var measurements = await uow.BodyMeasurements.ListAsync(null, null, ct);
        var weights = BodyMetrics.DailyLast(
            measurements.Select(m => new BodyReading(m.MeasuredOn, m.MeasuredAt, m.WeightKg, m.BodyFatPercent)), r => r.WeightKg);

        var resolved = ActivitySourcePolicy.Resolve(await uow.DailyHealthValues.ListAsync(from, to, ct))
            .ToDictionary(v => (v.Date, v.Metric));
        var activities = (await uow.ActivitySessions.ListAsync(from, to, ct)).ToLookup(a => a.Date);
        var workouts = (await uow.Sessions.ListCompletedAsync(new SessionFilter(from, to), ct)).ToLookup(w => w.SessionDate);
        var food = (foodEntries ?? await uow.FoodEntries.ListAsync(from, to, ct)).ToLookup(e => e.Date);

        var days = new List<EnergyDay>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            var entries = food[date].ToList();
            days.Add(EnergyBalanceCalculator.Calculate(new EnergyDayInput(
                date,
                EnergyBalanceCalculator.WeightOn(weights, date),
                profile?.HeightCm,
                profile?.AgeOn(date),
                profile?.BiologicalSex ?? BiologicalSex.NotInformed,
                resolved.GetValueOrDefault((date, DailyMetric.ActiveEnergy)),
                resolved.GetValueOrDefault((date, DailyMetric.Steps)),
                activities[date]
                    .Select(a => new EnergyActivity(a.Id, a.StartedAt, a.EndedAt, a.Kind, a.ActiveEnergyKcal, a.Steps, a.Source))
                    .ToList(),
                workouts[date]
                    .Where(w => w.EndedAt is not null)
                    .Select(w => new EnergyWorkout(w.Id, w.StartedAt, w.EndedAt!.Value, w.PausedSeconds))
                    .ToList(),
                // Sem registro no diário o consumo é desconhecido, não zero: o saldo do dia não é calculado.
                entries.Count > 0 ? NutritionCalculator.Sum(entries).Energy.Amount : null)));
        }
        return days;
    }
}
