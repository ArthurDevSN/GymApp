using GymTrack.Application.Common;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>
/// Dados da tela inicial: o treino de sempre e os cartões configuráveis do perfil (<see cref="DashboardLayout"/>).
/// Só é lido o que algum cartão ou indicador visível usa.
/// </summary>
public sealed class DashboardService(IUnitOfWorkFactory uowFactory, IClock clock, SettingsService settingsService)
{
    public async Task<DashboardData> GetAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await BuildTrainingAsync(uow, await uow.Settings.GetAsync(ct), ct);
    }

    /// <summary>Tudo o que a tela inicial mostra, numa só leitura.</summary>
    public async Task<HomeData> GetHomeAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var settings = await uow.Settings.GetAsync(ct);
        var layout = DashboardLayout.Parse(settings.DashboardCards, settings.DashboardIndicators);
        var training = await BuildTrainingAsync(uow, settings, ct);
        return new HomeData(training, layout, await BuildCardsAsync(uow, settings, layout, ct));
    }

    public async Task<DashboardLayout> GetLayoutAsync(CancellationToken ct = default)
    {
        var settings = await settingsService.GetAsync(ct);
        return DashboardLayout.Parse(settings.DashboardCards, settings.DashboardIndicators);
    }

    /// <summary>Grava a ordem, a visibilidade dos cartões e os indicadores do resumo (o padrão é gravado como nulo).</summary>
    public async Task SaveLayoutAsync(DashboardLayout layout, CancellationToken ct = default) =>
        await settingsService.UpdateAsync(s =>
        {
            s.DashboardCards = layout.CardsValue;
            s.DashboardIndicators = layout.IndicatorsValue;
        }, ct);

    private async Task<DashboardData> BuildTrainingAsync(IUnitOfWork uow, ProfileSettings settings, CancellationToken ct)
    {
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

    private async Task<HomeCards> BuildCardsAsync(IUnitOfWork uow, ProfileSettings settings, DashboardLayout layout, CancellationToken ct)
    {
        var today = clock.Today;
        bool Card(params DashboardCard[] cards) => cards.Any(layout.IsVisible);
        bool Indicator(params DashboardIndicator[] indicators) =>
            layout.IsVisible(DashboardCard.Summary) && indicators.Any(i => layout.Indicators.Contains(i));

        var todayWorkout = Card(DashboardCard.TodayWorkout) ? await BuildTodayAsync(uow, today, ct) : null;

        StepsToday? steps = null;
        if (Card(DashboardCard.Steps) || Indicator(DashboardIndicator.StepsToday))
        {
            var weekStart = today.AddDays(-6);
            var resolved = ActivitySourcePolicy.Resolve(await uow.DailyHealthValues.ListAsync(weekStart, today, ct));
            steps = new StepsToday(
                resolved.FirstOrDefault(v => v.Date == today && v.Metric == DailyMetric.Steps),
                settings.DailyStepGoal,
                ActivityStatistics.Summarize(resolved, DailyMetric.Steps, weekStart, today, settings.DailyStepGoal));
        }

        IReadOnlyList<FoodEntry>? foodEntries = null;
        FoodDay? nutrition = null;
        if (Card(DashboardCard.CaloriesConsumed, DashboardCard.EnergyBalance)
            || Indicator(DashboardIndicator.CaloriesToday, DashboardIndicator.ProteinToday, DashboardIndicator.EnergyBalanceToday))
        {
            foodEntries = await uow.FoodEntries.ListAsync(today, today, ct);
            nutrition = NutritionService.ToDay(today, foodEntries, DailyGoals.From(settings));
        }

        // Energia ativa e saldo: estimativas calculadas na hora (nada é gravado).
        EnergyDay? energy = null;
        if (Card(DashboardCard.ActiveCalories, DashboardCard.EnergyBalance)
            || Indicator(DashboardIndicator.ActiveEnergyToday, DashboardIndicator.EnergyBalanceToday))
            energy = (await EnergyService.CalculateDaysAsync(uow, today, today, foodEntries, ct))[0];

        HydrationDay? water = null;
        if (Card(DashboardCard.Water) || Indicator(DashboardIndicator.WaterToday))
            water = HydrationService.ToDay(today, await uow.WaterEntries.ListAsync(today, today, ct), settings.DailyWaterGoalMl);

        WeightSnapshot? weight = null;
        BodySnapshot? body = null;
        if (Card(DashboardCard.CurrentWeight, DashboardCard.BodyEvolution) || Indicator(DashboardIndicator.CurrentWeight))
        {
            var all = await uow.BodyMeasurements.ListAsync(null, null, ct);
            var readings = all.Select(BodyMeasurementService.Reading).ToList();
            var analysis = WeightTrend.Analyze(BodyMetrics.DailyLast(readings, r => r.WeightKg), today);
            var latest = all.LastOrDefault(m => m.WeightKg is not null);
            weight = new WeightSnapshot(latest is null ? null : BodyMeasurementService.ToEntry(latest, clock), analysis.WeeklyChange, analysis.MovingAverage7);

            if (Card(DashboardCard.BodyEvolution))
            {
                var latestFat = all.LastOrDefault(m => m.BodyFatPercent is not null);
                var fats = BodyMetrics.DailyLast(readings, r => r.BodyFatPercent);
                // Variação da gordura em 30 dias: último registro contra o último de 30 dias atrás ou antes.
                var reference = fats.LastOrDefault(f => f.Date <= today.AddDays(-30));
                decimal? fatChange = fats.Count > 0 && reference is not null && fats[^1].Date > reference.Date
                    ? fats[^1].Value - reference.Value
                    : null;
                var sites = BodyCircumferenceService.SiteSummaries(BodyCircumferenceService.Preferred(await uow.BodyCircumferences.ListAsync(ct)));
                body = new BodySnapshot(
                    analysis,
                    latestFat is null ? null : BodyMeasurementService.ToEntry(latestFat, clock),
                    fatChange,
                    sites.Where(x => x.Count > 0).OrderByDescending(x => x.LatestDate).ThenBy(x => x.Site).ToList());
            }
        }

        var recovery = Card(DashboardCard.MuscleRecovery) ? await MuscleRecoveryService.BuildAsync(uow, clock, ct) : null;

        int? recordsThisMonth = Indicator(DashboardIndicator.RecordsThisMonth)
            ? (await uow.PersonalRecords.GetRecentImprovementsAsync(new DateOnly(today.Year, today.Month, 1), int.MaxValue, ct)).Count
            : null;

        return new HomeCards(todayWorkout, steps, nutrition, energy, water, weight, body, recovery, recordsThisMonth);
    }

    /// <summary>
    /// Treino do dia: treinos concluídos hoje, fichas do programa ativo marcadas para hoje (ainda não feitas), a próxima
    /// ficha marcada num dia de descanso e a fase do ciclo em andamento.
    /// </summary>
    private static async Task<TodayWorkout> BuildTodayAsync(IUnitOfWork uow, DateOnly today, CancellationToken ct)
    {
        var completed = (await uow.Sessions.ListCompletedAsync(new SessionFilter(today, today), ct)).Select(HistoryService.ToListItem).ToList();
        var active = await uow.Programs.GetActiveAsync(ct);
        var templates = active?.Templates.Where(t => !t.IsArchived && t.CurrentVersion?.Exercises.Count > 0).OrderBy(t => t.SortOrder).ToList() ?? [];
        var done = completed.Where(c => c.TemplateId.HasValue).Select(c => c.TemplateId!.Value).ToHashSet();
        var scheduled = templates.Where(t => t.ScheduledDays.Includes(today.DayOfWeek) && !done.Contains(t.Id)).Select(ToOverview).ToList();
        var hasSchedule = templates.Any(t => t.ScheduledDays != WeekDays.None);

        TemplateOverview? next = null;
        DayOfWeek? nextDay = null;
        if (hasSchedule && scheduled.Count == 0)
        {
            for (var offset = 1; offset <= 7 && next is null; offset++)
            {
                var day = today.AddDays(offset).DayOfWeek;
                if (templates.FirstOrDefault(t => t.ScheduledDays.Includes(day)) is { } template)
                {
                    next = ToOverview(template);
                    nextDay = day;
                }
            }
        }

        var cycle = (await uow.TrainingCycles.ListAsync(ct))
            .Select(c => CycleService.Summarize(c, today))
            .FirstOrDefault(c => c.Status == CycleStatus.Active);
        return new TodayWorkout(active is not null, completed, scheduled, hasSchedule, next, nextDay, cycle);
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
