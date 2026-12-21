using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Domain.Analytics;

/// <summary>Classificação da tendência de desempenho de um exercício.</summary>
public enum TrendStatus
{
    /// <summary>Menos de 4 sessões, menos de 3 semanas entre a primeira e a última, ou nenhuma nas últimas 3 semanas.</summary>
    InsufficientData = 0,
    Progressing = 1,
    /// <summary>Possível estagnação: sem melhora relevante na metade mais recente das sessões.</summary>
    Plateau = 2,
    /// <summary>Queda persistente: todas as sessões recentes abaixo da melhor marca anterior.</summary>
    Declining = 3,
    /// <summary>Cardio: a análise de platô não se aplica.</summary>
    NotApplicable = 4
}

public enum TrendMetric
{
    EstimatedOneRepMax = 1,
    BestWeight = 2,
    RepsAtWeight = 3,
    BestReps = 4,
    BestDuration = 5,
    Volume = 6,
    RepsInReserve = 7
}

public enum TrendDirection
{
    Down = -1,
    Flat = 0,
    Up = 1
}

/// <summary>
/// Indicador comparado entre as sessões anteriores e as recentes. A direção é a do próprio valor (Up = aumentou), sem
/// juízo: em exercício assistido, menos carga é melhor; em repetições em reserva, menos é mais perto da falha.
/// </summary>
public sealed record TrendIndicator(
    TrendMetric Metric,
    decimal Earlier,
    decimal Recent,
    TrendDirection Direction,
    bool IsPrimary,
    decimal? AtWeightKg = null)
{
    public decimal? ChangePercent => Earlier == 0 ? null : Math.Round((Recent - Earlier) / Earlier * 100, 1);
}

public sealed record PlateauAnalysis(
    Guid ExerciseId,
    ExerciseType ExerciseType,
    TrendStatus Status,
    TrendMetric? PrimaryMetric,
    int Sessions,
    int SpanDays,
    int EarlierSessions,
    int RecentSessions,
    DateOnly? FirstDate,
    DateOnly? LastDate,
    decimal? SessionsPerWeek,
    IReadOnlyList<TrendIndicator> Indicators)
{
    /// <summary>Variação da métrica principal (positiva = melhora), quando há dados.</summary>
    public decimal? PrimaryImprovementPercent { get; init; }
}

/// <summary>
/// Detecção de platô por exercício. Usa as sessões das últimas 8 semanas: exige pelo menos 4 sessões, 3 semanas entre a
/// primeira e a última e uma sessão nas últimas 3 semanas — nunca classifica a partir de uma sessão só.
/// As sessões são divididas em duas metades (anteriores e recentes) e a melhor marca de cada metade é comparada na métrica
/// principal do tipo de exercício: 1RM estimado (carga × repetições), senão a melhor carga (assistência, no assistido:
/// menor é melhor), senão repetições ou duração.
/// Em progressão: melhora de 1,5% ou mais, ou mais repetições com a mesma carga (dupla progressão).
/// Queda: a melhor marca recente 3% ou mais abaixo da anterior (todas as sessões recentes abaixo dela).
/// Possível estagnação: entre os dois. Carga, repetições com a mesma carga, volume, repetições em reserva e frequência
/// são devolvidos como indicadores que explicam a classificação.
/// </summary>
public static class PlateauDetectionCalculator
{
    public const int WindowDays = 56;
    public const int MinSessions = 4;
    public const int MinSpanDays = 21;
    public const int MaxDaysSinceLast = 21;
    public const decimal ProgressPercent = 1.5m;
    public const decimal DeclinePercent = 3m;
    public const decimal FlatPercent = 1.5m;
    public const decimal FlatRepsInReserve = 0.5m;
    public const int MinEffortSessions = 2;

    private sealed record SessionAggregate(
        Guid SessionId,
        DateOnly Date,
        DateTime StartedAt,
        decimal? EstimatedOneRepMax,
        decimal? BestWeight,
        int? BestReps,
        int? BestDuration,
        decimal Volume,
        IReadOnlyDictionary<decimal, int> RepsAtWeight,
        decimal? MeanRepsInReserve);

    /// <summary>Analisa as séries concluídas de um exercício (todas do mesmo exercício).</summary>
    public static PlateauAnalysis Analyze(Guid exerciseId, IEnumerable<SetRecord> records, DateOnly today)
    {
        var all = records.Where(r => r.SessionDate <= today && r.SessionDate > today.AddDays(-WindowDays)).ToList();
        if (all.Count == 0) return Empty(exerciseId, ExerciseType.WeightReps, TrendStatus.InsufficientData);

        var type = all.MaxBy(r => r.StartedAt)!.ExerciseType;
        if (type == ExerciseType.Cardio) return Empty(exerciseId, type, TrendStatus.NotApplicable);

        var lowerIsBetter = ExerciseMetrics.LowerWeightIsBetter(type);
        var sessions = all.Where(r => r.SetType != SetType.Warmup)
            .GroupBy(r => r.SessionId)
            .Select(g => Aggregate(g.ToList(), type, lowerIsBetter))
            .OrderBy(s => s.StartedAt)
            .ToList();
        if (sessions.Count == 0) return Empty(exerciseId, type, TrendStatus.InsufficientData);

        var first = sessions[0].Date;
        var last = sessions[^1].Date;
        var span = last.DayNumber - first.DayNumber;
        var perWeek = span >= MinSpanDays ? Math.Round(sessions.Count / ((span + 7) / 7m), 1) : (decimal?)null;
        var recentCount = sessions.Count / 2;
        var earlier = sessions.Take(sessions.Count - recentCount).ToList();
        var recent = sessions.Skip(sessions.Count - recentCount).ToList();

        PlateauAnalysis Result(TrendStatus status, TrendMetric? metric, IReadOnlyList<TrendIndicator> indicators, decimal? improvement) =>
            new(exerciseId, type, status, metric, sessions.Count, span, earlier.Count, recent.Count, first, last, perWeek, indicators)
            {
                PrimaryImprovementPercent = improvement
            };

        if (sessions.Count < MinSessions || span < MinSpanDays || today.DayNumber - last.DayNumber > MaxDaysSinceLast)
            return Result(TrendStatus.InsufficientData, null, [], null);

        var metric = PrimaryMetric(type, sessions);
        if (metric is null) return Result(TrendStatus.InsufficientData, null, [], null);

        var metricLowerIsBetter = metric == TrendMetric.BestWeight && lowerIsBetter;
        var earlierBest = Best(earlier, metric.Value, metricLowerIsBetter);
        var recentBest = Best(recent, metric.Value, metricLowerIsBetter);
        if (earlierBest is not { } e || recentBest is not { } r || e <= 0)
            return Result(TrendStatus.InsufficientData, metric, [], null);

        var improvement = Math.Round((metricLowerIsBetter ? e - r : r - e) / e * 100, 1);
        var indicators = new List<TrendIndicator> { new(metric.Value, e, r, DirectionOf(e, r, FlatPercent), true) };

        if (metric != TrendMetric.BestWeight && ExerciseMetrics.UsesWeight(type)
            && Best(earlier, TrendMetric.BestWeight, lowerIsBetter) is { } ew && Best(recent, TrendMetric.BestWeight, lowerIsBetter) is { } rw)
            indicators.Add(new TrendIndicator(TrendMetric.BestWeight, ew, rw, DirectionOf(ew, rw, FlatPercent), false));

        var sameWeight = RepsAtSameWeight(earlier, recent, lowerIsBetter);
        if (sameWeight is not null) indicators.Add(sameWeight);

        if (ExerciseMetrics.HasVolume(type))
        {
            var ev = Math.Round(earlier.Average(s => s.Volume), 1);
            var rv = Math.Round(recent.Average(s => s.Volume), 1);
            if (ev > 0 || rv > 0) indicators.Add(new TrendIndicator(TrendMetric.Volume, ev, rv, DirectionOf(ev, rv, FlatPercent), false));
        }

        var earlierEffort = earlier.Where(s => s.MeanRepsInReserve is not null).ToList();
        var recentEffort = recent.Where(s => s.MeanRepsInReserve is not null).ToList();
        if (earlierEffort.Count >= MinEffortSessions && recentEffort.Count >= MinEffortSessions)
        {
            var er = Math.Round(earlierEffort.Average(s => s.MeanRepsInReserve!.Value), 1);
            var rr = Math.Round(recentEffort.Average(s => s.MeanRepsInReserve!.Value), 1);
            var direction = rr - er >= FlatRepsInReserve ? TrendDirection.Up : er - rr >= FlatRepsInReserve ? TrendDirection.Down : TrendDirection.Flat;
            indicators.Add(new TrendIndicator(TrendMetric.RepsInReserve, er, rr, direction, false));
        }

        var status = improvement >= ProgressPercent || sameWeight is { Direction: TrendDirection.Up } && improvement > -DeclinePercent
            ? TrendStatus.Progressing
            : improvement <= -DeclinePercent ? TrendStatus.Declining
            : TrendStatus.Plateau;
        return Result(status, metric, indicators, improvement);
    }

    private static PlateauAnalysis Empty(Guid exerciseId, ExerciseType type, TrendStatus status) =>
        new(exerciseId, type, status, null, 0, 0, 0, 0, null, null, null, []);

    private static SessionAggregate Aggregate(IReadOnlyList<SetRecord> sets, ExerciseType type, bool lowerIsBetter)
    {
        var first = sets[0];
        var weighted = sets.Where(s => s.WeightKg > 0 && s.Reps > 0).ToList();
        var e1rm = sets.Select(s => s.EstimatedOneRepMax).Where(v => v is not null).Select(v => v!.Value).ToList();
        var reps = sets.Where(s => s.Reps > 0).Select(s => s.Reps!.Value).ToList();
        var durations = sets.Where(s => s.DurationSeconds > 0).Select(s => s.DurationSeconds!.Value).ToList();
        var effort = sets.Select(s => s.RepsInReserve).Where(v => v is not null).Select(v => v!.Value).ToList();
        var repsAtWeight = weighted.GroupBy(s => Math.Round(s.WeightKg!.Value, 2)).ToDictionary(g => g.Key, g => g.Max(s => s.Reps!.Value));
        return new SessionAggregate(
            first.SessionId,
            first.SessionDate,
            first.StartedAt,
            e1rm.Count == 0 ? null : e1rm.Max(),
            weighted.Count == 0 ? null : lowerIsBetter ? weighted.Min(s => s.WeightKg!.Value) : weighted.Max(s => s.WeightKg!.Value),
            reps.Count == 0 ? null : reps.Max(),
            durations.Count == 0 ? null : durations.Max(),
            ExerciseMetrics.HasVolume(type) ? sets.Sum(s => s.Volume) : 0,
            repsAtWeight,
            effort.Count == 0 ? null : effort.Average());
    }

    /// <summary>Métrica principal do tipo: a primeira com valor em pelo menos 4 sessões.</summary>
    private static TrendMetric? PrimaryMetric(ExerciseType type, IReadOnlyList<SessionAggregate> sessions)
    {
        TrendMetric[] candidates = type switch
        {
            ExerciseType.WeightReps => [TrendMetric.EstimatedOneRepMax, TrendMetric.BestWeight, TrendMetric.BestReps],
            ExerciseType.WeightedBodyweight or ExerciseType.AssistedBodyweight => [TrendMetric.BestWeight, TrendMetric.BestReps],
            ExerciseType.Bodyweight => [TrendMetric.BestReps],
            ExerciseType.Duration => [TrendMetric.BestDuration],
            _ => []
        };
        foreach (var candidate in candidates)
            if (sessions.Count(s => ValueOf(s, candidate) is not null) >= MinSessions)
                return candidate;
        return null;
    }

    private static decimal? ValueOf(SessionAggregate s, TrendMetric metric) => metric switch
    {
        TrendMetric.EstimatedOneRepMax => s.EstimatedOneRepMax,
        TrendMetric.BestWeight => s.BestWeight,
        TrendMetric.BestReps => s.BestReps,
        TrendMetric.BestDuration => s.BestDuration,
        _ => null
    };

    private static decimal? Best(IReadOnlyList<SessionAggregate> sessions, TrendMetric metric, bool lowerIsBetter)
    {
        var values = sessions.Select(s => ValueOf(s, metric)).Where(v => v is not null).Select(v => v!.Value).ToList();
        if (values.Count == 0) return null;
        return lowerIsBetter ? values.Min() : values.Max();
    }

    /// <summary>Repetições máximas na carga mais exigente usada nas duas metades (a maior; no assistido, a menor).</summary>
    private static TrendIndicator? RepsAtSameWeight(IReadOnlyList<SessionAggregate> earlier, IReadOnlyList<SessionAggregate> recent, bool lowerIsBetter)
    {
        var earlierWeights = earlier.SelectMany(s => s.RepsAtWeight.Keys).ToHashSet();
        var common = recent.SelectMany(s => s.RepsAtWeight.Keys).Where(earlierWeights.Contains).Distinct().ToList();
        if (common.Count == 0) return null;
        var weight = lowerIsBetter ? common.Min() : common.Max();
        int RepsAt(IEnumerable<SessionAggregate> block) => block.Where(s => s.RepsAtWeight.ContainsKey(weight)).Max(s => s.RepsAtWeight[weight]);
        var before = RepsAt(earlier);
        var after = RepsAt(recent);
        var direction = after > before ? TrendDirection.Up : after < before ? TrendDirection.Down : TrendDirection.Flat;
        return new TrendIndicator(TrendMetric.RepsAtWeight, before, after, direction, false, weight);
    }

    private static TrendDirection DirectionOf(decimal earlier, decimal recent, decimal flatPercent)
    {
        if (earlier == 0) return recent > 0 ? TrendDirection.Up : TrendDirection.Flat;
        var change = (recent - earlier) / earlier * 100;
        return change >= flatPercent ? TrendDirection.Up : change <= -flatPercent ? TrendDirection.Down : TrendDirection.Flat;
    }
}

public enum DeloadLevel
{
    NotIndicated = 0,
    /// <summary>Considere uma semana mais leve.</summary>
    Consider = 1,
    /// <summary>Semana mais leve sugerida.</summary>
    Suggested = 2
}

public enum DeloadSignalKind
{
    /// <summary>Histórico recente: semanas seguidas de treino sem uma semana mais leve.</summary>
    LongStreak = 1,
    /// <summary>Queda persistente de desempenho (platôs e quedas por exercício).</summary>
    PerformanceDrop = 2,
    /// <summary>Esforço percebido maior: repetições em reserva caindo.</summary>
    RisingEffort = 3,
    /// <summary>Volume acumulado: séries semanais acima do habitual.</summary>
    HighVolume = 4,
    /// <summary>Recuperação estimada: grupos treinados de novo ainda com recuperação baixa.</summary>
    LowRecovery = 5
}

/// <summary>Um sinal avaliado. <see cref="Evaluated"/> falso = sem dados suficientes para avaliá-lo.</summary>
public sealed record DeloadSignal(DeloadSignalKind Kind, bool Evaluated, bool Triggered, decimal? Value, decimal? Reference);

public sealed record DeloadAssessment(DeloadLevel Level, bool HasEnoughHistory, IReadOnlyList<DeloadSignal> Signals)
{
    public int TriggeredCount => Signals.Count(s => s.Triggered);

    public DeloadSignal this[DeloadSignalKind kind] => Signals.First(s => s.Kind == kind);
}

/// <summary>
/// Sugestão de deload (semana mais leve): só informativa e opcional, nunca altera fichas nem programas.
/// Avalia cinco sinais nas últimas 12 semanas e exige 4 semanas de histórico e 6 sessões:
/// 1. Histórico recente: 8 ou mais semanas completas seguidas sem uma semana mais leve (menos de 60% da mediana das 4 anteriores).
/// 2. Queda de desempenho: 2 ou mais exercícios em queda, ou metade dos analisados (mínimo 3) sem progresso com ao menos 1 em queda.
/// 3. Esforço percebido: repetições em reserva médias das últimas 2 semanas 1 ou mais abaixo das 4 anteriores e no máximo 1,5
///    (mínimo de 6 séries com RPE ou RIR em cada período).
/// 4. Volume acumulado: séries de trabalho por semana nas últimas 3 semanas 20% ou mais acima da média das semanas anteriores
///    (mínimo de 4 semanas de referência).
/// 5. Recuperação estimada: em metade ou mais dos grupos treinados como primário nas últimas 2 semanas (mínimo 4), a sessão
///    começou com a recuperação estimada baixa.
/// Sugerida: 3 sinais, ou 2 incluindo a queda de desempenho. Considere: 2 sinais, ou só a queda de desempenho.
/// </summary>
public static class DeloadRecommendationCalculator
{
    public const int HistoryDays = 84;
    public const int MinHistoryDays = 28;
    public const int MinSessions = 6;
    public const int LongStreakWeeks = 8;
    public const decimal LightWeekRatio = 0.6m;
    public const decimal HighVolumeRatio = 1.2m;
    public const int RecentVolumeDays = 21;
    public const int MinBaselineWeeks = 4;
    public const decimal EffortDrop = 1m;
    public const decimal HighEffortRepsInReserve = 1.5m;
    public const int MinEffortSets = 6;
    public const int RecentDays = 14;
    public const int EffortBaselineDays = 28;
    public const int MinRecoveryChecks = 4;
    public const decimal LowRecoveryShare = 0.5m;

    public static DeloadAssessment Evaluate(
        IEnumerable<SetRecord> records,
        IReadOnlyList<PlateauAnalysis> plateaus,
        IReadOnlyDictionary<Guid, IReadOnlyCollection<int>> secondaryMuscles,
        DateTime now,
        DateOnly today,
        DayOfWeek firstDayOfWeek)
    {
        var history = records.Where(r => r.SessionDate <= today && r.SessionDate > today.AddDays(-HistoryDays)).ToList();
        var working = history.Where(r => r.SetType != SetType.Warmup).ToList();
        var firstDate = history.Count == 0 ? (DateOnly?)null : history.Min(r => r.SessionDate);
        var sessions = history.Select(r => r.SessionId).Distinct().Count();
        var enough = firstDate is { } f && today.DayNumber - f.DayNumber >= MinHistoryDays && sessions >= MinSessions;

        var signals = new List<DeloadSignal>
        {
            LongStreak(working, firstDate, today, firstDayOfWeek),
            PerformanceDrop(plateaus),
            RisingEffort(working, today),
            HighVolume(working, firstDate, today),
            LowRecovery(history, secondaryMuscles, now)
        };
        if (!enough) return new DeloadAssessment(DeloadLevel.NotIndicated, false, signals);

        var triggered = signals.Count(s => s.Triggered);
        var drop = signals.First(s => s.Kind == DeloadSignalKind.PerformanceDrop).Triggered;
        var level = triggered >= 3 || drop && triggered >= 2 ? DeloadLevel.Suggested
            : triggered >= 2 || drop ? DeloadLevel.Consider
            : DeloadLevel.NotIndicated;
        return new DeloadAssessment(level, true, signals);
    }

    /// <summary>Semanas completas seguidas (até a anterior à atual) sem semana mais leve.</summary>
    private static DeloadSignal LongStreak(IReadOnlyList<SetRecord> working, DateOnly? firstDate, DateOnly today, DayOfWeek firstDay)
    {
        var currentWeek = FrequencyCalculator.StartOfWeek(today, firstDay);
        if (firstDate is not { } first) return new DeloadSignal(DeloadSignalKind.LongStreak, false, false, null, LongStreakWeeks);
        var weeks = FrequencyCalculator.Weeks(first, currentWeek.AddDays(-1), firstDay).ToList();
        if (weeks.Count < MinBaselineWeeks) return new DeloadSignal(DeloadSignalKind.LongStreak, false, false, null, LongStreakWeeks);

        var perWeek = working.GroupBy(r => FrequencyCalculator.StartOfWeek(r.SessionDate, firstDay)).ToDictionary(g => g.Key, g => g.Count());
        var counts = weeks.Select(w => perWeek.GetValueOrDefault(w)).ToList();
        var streak = 0;
        for (var i = 0; i < counts.Count; i++)
        {
            var previous = counts.Skip(Math.Max(0, i - 4)).Take(Math.Min(4, i)).Where(c => c > 0).Select(c => (decimal)c).ToList();
            var light = counts[i] == 0 || previous.Count > 0 && counts[i] < LightWeekRatio * MuscleRecoveryCalculator.Median(previous);
            streak = light ? 0 : streak + 1;
        }
        return new DeloadSignal(DeloadSignalKind.LongStreak, true, streak >= LongStreakWeeks, streak, LongStreakWeeks);
    }

    private static DeloadSignal PerformanceDrop(IReadOnlyList<PlateauAnalysis> plateaus)
    {
        var analyzed = plateaus.Where(p => p.Status is TrendStatus.Progressing or TrendStatus.Plateau or TrendStatus.Declining).ToList();
        if (analyzed.Count == 0) return new DeloadSignal(DeloadSignalKind.PerformanceDrop, false, false, null, null);
        var declining = analyzed.Count(p => p.Status == TrendStatus.Declining);
        var stalled = analyzed.Count(p => p.Status == TrendStatus.Plateau);
        var triggered = declining >= 2 || analyzed.Count >= 3 && declining >= 1 && (declining + stalled) * 2 >= analyzed.Count;
        return new DeloadSignal(DeloadSignalKind.PerformanceDrop, true, triggered, declining, analyzed.Count);
    }

    private static DeloadSignal RisingEffort(IReadOnlyList<SetRecord> working, DateOnly today)
    {
        var recentFrom = today.AddDays(-(RecentDays - 1));
        var baselineFrom = recentFrom.AddDays(-EffortBaselineDays);
        var recent = working.Where(r => r.SessionDate >= recentFrom).Select(r => r.RepsInReserve).Where(v => v is not null).Select(v => v!.Value).ToList();
        var baseline = working.Where(r => r.SessionDate >= baselineFrom && r.SessionDate < recentFrom)
            .Select(r => r.RepsInReserve).Where(v => v is not null).Select(v => v!.Value).ToList();
        if (recent.Count < MinEffortSets || baseline.Count < MinEffortSets)
            return new DeloadSignal(DeloadSignalKind.RisingEffort, false, false, null, null);
        var recentMean = Math.Round(recent.Average(), 1);
        var baselineMean = Math.Round(baseline.Average(), 1);
        var triggered = baselineMean - recentMean >= EffortDrop && recentMean <= HighEffortRepsInReserve;
        return new DeloadSignal(DeloadSignalKind.RisingEffort, true, triggered, recentMean, baselineMean);
    }

    private static DeloadSignal HighVolume(IReadOnlyList<SetRecord> working, DateOnly? firstDate, DateOnly today)
    {
        var recentFrom = today.AddDays(-(RecentVolumeDays - 1));
        if (firstDate is not { } first) return new DeloadSignal(DeloadSignalKind.HighVolume, false, false, null, null);
        var baselineDays = recentFrom.DayNumber - first.DayNumber;
        if (baselineDays < MinBaselineWeeks * 7) return new DeloadSignal(DeloadSignalKind.HighVolume, false, false, null, null);
        var recentWeekly = Math.Round(working.Count(r => r.SessionDate >= recentFrom) / (RecentVolumeDays / 7m), 1);
        var baselineWeekly = Math.Round(working.Count(r => r.SessionDate < recentFrom) / (baselineDays / 7m), 1);
        var triggered = baselineWeekly > 0 && recentWeekly >= HighVolumeRatio * baselineWeekly;
        return new DeloadSignal(DeloadSignalKind.HighVolume, true, triggered, recentWeekly, baselineWeekly);
    }

    /// <summary>Recuperação estimada, no início de cada sessão das últimas 2 semanas, dos grupos que ela treinou como primário.</summary>
    private static DeloadSignal LowRecovery(IReadOnlyList<SetRecord> history, IReadOnlyDictionary<Guid, IReadOnlyCollection<int>> secondaryMuscles, DateTime now)
    {
        var recentFrom = now.AddDays(-RecentDays);
        var window = history.Where(r => r.StartedAt > now.AddDays(-MuscleRecoveryCalculator.HistoryDays) && r.StartedAt <= now).ToList();
        var stimuli = MuscleRecoveryCalculator.Stimuli(window, secondaryMuscles);
        var capacities = MuscleRecoveryCalculator.Capacities(stimuli);
        var checks = stimuli.Where(s => s.IsPrimary && s.At > recentFrom)
            .Select(s => (s.SessionId, s.At, s.MuscleGroupId))
            .Distinct()
            .Select(x => MuscleRecoveryCalculator.PercentAt(stimuli, x.MuscleGroupId,
                capacities.TryGetValue(x.MuscleGroupId, out var c) ? c : MuscleRecoveryCalculator.DefaultCapacity, x.At))
            .ToList();
        if (checks.Count < MinRecoveryChecks) return new DeloadSignal(DeloadSignalKind.LowRecovery, false, false, null, LowRecoveryShare * 100);
        var share = Math.Round(checks.Count(p => p < MuscleRecoveryCalculator.LowBelow) * 100m / checks.Count, 0);
        return new DeloadSignal(DeloadSignalKind.LowRecovery, true, share >= LowRecoveryShare * 100, share, LowRecoveryShare * 100);
    }
}
