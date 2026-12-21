using GymTrack.Application.Common;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>Dados da tela inicial.</summary>
public sealed class DashboardService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    public async Task<DashboardData> GetAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var settings = await uow.Settings.GetAsync(ct);
        var firstDay = settings.FirstDayOfWeek;
        var today = clock.Today;

        var hasAnyProgram = (await uow.Programs.ListAsync(null, ct)).Count > 0;
        var active = await uow.Programs.GetActiveAsync(ct);
        var activeSession = await uow.Sessions.GetActiveAsync(ct);
        var allDays = await uow.Sessions.GetSessionDaysAsync(null, today, ct);

        ProgramOverview? overview = null;
        Guid? suggested = null;
        if (active is not null)
        {
            var templates = active.Templates.Where(t => !t.IsArchived).OrderBy(t => t.SortOrder).ToList();
            overview = new ProgramOverview(active.Id, active.Name, active.Goal, active.StartDate, active.EndDate,
                templates.Select(ToOverview).ToList());

            suggested = await SuggestNextTemplateAsync(uow, active, today, ct);
        }

        var weekStart = FrequencyCalculator.StartOfWeek(today, firstDay);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var thisMonth = allDays.Where(d => d.Date >= monthStart && d.Date <= today).ToList();

        var heatmapFrom = weekStart.AddDays(-7 * 15);
        var setsPerDay = allDays.Where(d => d.Date >= heatmapFrom).GroupBy(d => d.Date).ToDictionary(g => g.Key, g => g.Sum(d => d.Sets));

        var last = await uow.Sessions.GetLastCompletedAsync(null, ct);
        var recentRecords = await PersonalRecordService.GetRecentAsync(uow, today.AddDays(-30), 5, ct);
        var trends = await GetLoadTrendsAsync(uow, today, ct);

        return new DashboardData(
            hasAnyProgram,
            overview,
            suggested,
            activeSession is null ? null : new ActiveSessionInfo(activeSession.Id, activeSession.Name, activeSession.StartedAt,
                activeSession.Status, activeSession.Exercises.Sum(e => e.Sets.Count(s => s.IsCompleted))),
            last is null ? null : HistoryService.ToListItem(last),
            allDays.Count(d => d.Date >= weekStart && d.Date <= today),
            thisMonth.Count,
            thisMonth.Sum(d => d.DurationSeconds),
            allDays.Sum(d => d.DurationSeconds),
            thisMonth.Sum(d => d.Volume),
            FrequencyCalculator.CurrentWeeklyStreak(allDays.Select(d => d.Date), today, firstDay),
            recentRecords,
            FrequencyCalculator.BuildHeatmap(setsPerDay, heatmapFrom, today),
            trends);
    }

    /// <summary>Próxima ficha do programa: a agendada para hoje ainda não feita; senão, a seguinte à última realizada.</summary>
    internal static async Task<Guid?> SuggestNextTemplateAsync(IUnitOfWork uow, TrainingProgram active, DateOnly today, CancellationToken ct)
    {
        var templates = active.Templates.Where(t => !t.IsArchived).OrderBy(t => t.SortOrder).ToList();
        var startable = templates.Where(t => t.CurrentVersion?.Exercises.Count > 0).Select(t => (t.Id, t.ScheduledDays)).ToList();
        var lastOfProgram = await uow.Sessions.GetLastCompletedAsync(active.Id, ct);
        var doneToday = (await uow.Sessions.ListCompletedAsync(new SessionFilter(today, today, active.Id), ct))
            .Where(s => s.TemplateId.HasValue).Select(s => s.TemplateId!.Value).ToHashSet();
        return NextTemplateSuggester.Suggest(startable, lastOfProgram?.TemplateId, doneToday, today.DayOfWeek);
    }

    internal static TemplateOverview ToOverview(WorkoutTemplate t)
    {
        var version = t.CurrentVersion;
        var exercises = version?.OrderedExercises.ToList() ?? [];
        return new TemplateOverview(
            t.Id,
            t.Name,
            exercises.Count,
            version?.EstimateDurationMinutes() ?? 0,
            exercises.Where(e => e.Exercise is not null).Select(e => e.Exercise!.PrimaryMuscleGroupId).Distinct().ToList(),
            t.ScheduledDays);
    }

    /// <summary>Resumo da evolução de cargas: exercícios mais frequentes nos últimos 60 dias (melhor carga 30d vs 30d anteriores).</summary>
    private static async Task<IReadOnlyList<LoadTrend>> GetLoadTrendsAsync(IUnitOfWork uow, DateOnly today, CancellationToken ct)
    {
        var records = await uow.Sessions.GetSetRecordsAsync(new SetRecordFilter(null, today.AddDays(-59), today), ct);
        var weighted = records.Where(r => r.SetType != SetType.Warmup && r.WeightKg > 0 && r.Reps > 0
                                          && ExerciseMetrics.UsesWeight(r.ExerciseType) && !ExerciseMetrics.LowerWeightIsBetter(r.ExerciseType)).ToList();
        var top = weighted.GroupBy(r => r.ExerciseId)
            .OrderByDescending(g => g.Select(r => r.SessionId).Distinct().Count())
            .Take(4)
            .ToList();
        if (top.Count == 0) return [];

        var names = (await uow.Exercises.GetManyAsync(top.Select(g => g.Key), ct)).ToDictionary(e => e.Id, e => e.Name);
        var split = today.AddDays(-29);
        var result = new List<LoadTrend>();
        foreach (var group in top)
        {
            var current = group.Where(r => r.SessionDate >= split).Select(r => r.WeightKg!.Value).DefaultIfEmpty().Max();
            var previousList = group.Where(r => r.SessionDate < split).Select(r => r.WeightKg!.Value).ToList();
            decimal? previous = previousList.Count > 0 ? previousList.Max() : null;
            if (current <= 0 && previous is { } p) current = p;
            decimal? change = previous is { } prev && prev > 0 && group.Any(r => r.SessionDate >= split)
                ? Math.Round((current - prev) / prev * 100, 1)
                : null;
            result.Add(new LoadTrend(group.Key, names.GetValueOrDefault(group.Key, "Exercício"), current, previous, change));
        }
        return result;
    }
}
