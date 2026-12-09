using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Application.Services;

/// <summary>Evolução de desempenho: por exercício e visão geral (volume, frequência, heatmap, sequência).</summary>
public sealed class ProgressService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    public static DateOnly? RangeStart(ProgressRange range, DateOnly today) => range switch
    {
        ProgressRange.Days7 => today.AddDays(-6),
        ProgressRange.Days30 => today.AddDays(-29),
        ProgressRange.Days90 => today.AddDays(-89),
        ProgressRange.Months6 => today.AddMonths(-6).AddDays(1),
        ProgressRange.Year1 => today.AddYears(-1).AddDays(1),
        _ => null
    };

    public async Task<IReadOnlyList<ExerciseUsage>> GetExercisesWithHistoryAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return (await uow.Sessions.GetExerciseUsageAsync(ct)).OrderByDescending(u => u.LastDate).ToList();
    }

    public async Task<ExerciseProgress> GetExerciseProgressAsync(Guid exerciseId, ProgressRange range, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var exercise = await uow.Exercises.GetAsync(exerciseId, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        var settings = await uow.Settings.GetAsync(ct);
        var today = clock.Today;
        var from = RangeStart(range, today);
        var records = await uow.Sessions.GetSetRecordsAsync(new SetRecordFilter([exerciseId], from, today), ct);
        var effectiveFrom = from ?? (records.Count > 0 ? records.Min(r => r.SessionDate) : today);
        var points = ProgressCalculator.PerSession(records);
        var prs = await uow.PersonalRecords.GetByExercisesAsync([exerciseId], ct);
        var type = records.Count > 0 ? records[^1].ExerciseType : exercise.Type;

        return new ExerciseProgress(
            exercise.Id,
            exercise.Name,
            type,
            exercise.IsUnilateral,
            effectiveFrom,
            today,
            points,
            ProgressCalculator.WeeklyVolume(records, effectiveFrom, today, settings.FirstDayOfWeek),
            ProgressCalculator.MonthlyVolume(records, effectiveFrom, today),
            FrequencyCalculator.SessionsPerWeek(points.Select(p => p.Date), effectiveFrom, today, settings.FirstDayOfWeek),
            prs.OrderBy(p => p.RecordType).ThenByDescending(p => p.WeightKg).ToList());
    }

    public async Task<OverviewProgress> GetOverviewAsync(ProgressRange range, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var settings = await uow.Settings.GetAsync(ct);
        var firstDay = settings.FirstDayOfWeek;
        var today = clock.Today;
        var allDays = await uow.Sessions.GetSessionDaysAsync(null, today, ct);
        var from = RangeStart(range, today) ?? (allDays.Count > 0 ? allDays.Min(d => d.Date) : today);
        var inRange = allDays.Where(d => d.Date >= from && d.Date <= today).ToList();
        var allDates = allDays.Select(d => d.Date).ToList();

        var weeklyVolume = FrequencyCalculator.Weeks(from, today, firstDay)
            .Select(w => new PeriodValue(w, inRange.Where(d => FrequencyCalculator.StartOfWeek(d.Date, firstDay) == w).Sum(d => d.Volume)))
            .ToList();
        var monthlyVolume = FrequencyCalculator.Months(from, today)
            .Select(m => new PeriodValue(m, inRange.Where(d => d.Date.Year == m.Year && d.Date.Month == m.Month).Sum(d => d.Volume)))
            .ToList();

        var heatmapFrom = FrequencyCalculator.StartOfWeek(from < today.AddDays(-364) ? today.AddDays(-364) : from, firstDay);
        if (heatmapFrom > FrequencyCalculator.StartOfWeek(today, firstDay).AddDays(-7 * 11))
            heatmapFrom = FrequencyCalculator.StartOfWeek(today, firstDay).AddDays(-7 * 11); // mínimo de 12 semanas visíveis
        var setsPerDay = allDays.GroupBy(d => d.Date).ToDictionary(g => g.Key, g => g.Sum(d => d.Sets));

        var setRecords = await uow.Sessions.GetSetRecordsAsync(new SetRecordFilter(null, from, today), ct);
        var muscleGroups = setRecords
            .Where(r => r.SetType != SetType.Warmup)
            .GroupBy(r => r.MuscleGroupId)
            .Select(g => new MuscleGroupShare(g.Key, MuscleGroup.NameOf(g.Key), g.Count()))
            .OrderByDescending(m => m.Sets)
            .ToList();

        var weeks = Math.Max(1, (today.DayNumber - from.DayNumber + 1) / 7d);
        return new OverviewProgress(
            from,
            today,
            inRange.Count,
            inRange.Sum(d => d.Volume),
            inRange.Sum(d => d.DurationSeconds),
            Math.Round(inRange.Count / weeks, 1),
            FrequencyCalculator.CurrentWeeklyStreak(allDates, today, firstDay),
            FrequencyCalculator.BestWeeklyStreak(allDates, firstDay),
            weeklyVolume,
            monthlyVolume,
            FrequencyCalculator.SessionsPerWeek(allDates, from, today, firstDay),
            FrequencyCalculator.SessionsPerMonth(allDates, from, today),
            FrequencyCalculator.BuildHeatmap(setsPerDay, heatmapFrom, today),
            muscleGroups);
    }
}
