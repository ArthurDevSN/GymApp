using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Domain.Analytics;

/// <summary>Faixa da recuperação estimada de um grupo muscular.</summary>
public enum RecoveryLevel
{
    Low = 1,
    Intermediate = 2,
    High = 3
}

/// <summary>Parte de uma série atribuída a um grupo muscular: o primário recebe a série inteira; cada secundário, metade.</summary>
public sealed record MuscleStimulus(
    Guid SessionId,
    DateTime At,
    Guid ExerciseId,
    int MuscleGroupId,
    bool IsPrimary,
    decimal Share,
    decimal Effort,
    decimal Magnitude,
    bool HasEffort)
{
    /// <summary>Séries-equivalentes que a série soma ao grupo: parcela × esforço × tamanho relativo.</summary>
    public decimal Value => Share * Effort * Magnitude;
}

/// <summary>Estimativa de um grupo muscular num instante. Não é medida fisiológica: é derivada só dos treinos registrados.</summary>
public sealed record MuscleRecovery(
    int MuscleGroupId,
    int Percent,
    RecoveryLevel Level,
    DateTime? LastTrainedAt,
    bool LastWasDirect,
    decimal Fatigue,
    decimal Capacity,
    bool IsPersonalCapacity,
    double? HoursToHigh,
    decimal WeeklySets,
    int WeeklyDirectSets,
    int WeeklyIndirectSets,
    decimal? BaselineWeeklySets);

public sealed record MuscleRecoveryReport(
    DateTime At,
    IReadOnlyList<MuscleRecovery> Muscles,
    bool HasRecentTraining,
    bool UsesEffort,
    int RecentSessions)
{
    public MuscleRecovery this[int muscleGroupId] => Muscles.First(m => m.MuscleGroupId == muscleGroupId);
}

/// <summary>Séries planejadas de uma ficha para um grupo muscular (primário conta a série inteira; secundário, metade).</summary>
public sealed record WorkoutTarget(int MuscleGroupId, decimal Sets);

/// <summary>Quão recuperados estão, pela estimativa, os grupos que uma ficha trabalha.</summary>
public sealed record WorkoutReadiness(int Percent, RecoveryLevel Level, IReadOnlyList<int> MainMuscles, IReadOnlyList<int> LowMuscles);

/// <summary>
/// Estimativa de recuperação muscular por grupo, a partir dos treinos registrados (inspirada em apps como o Fitbod).
/// Não mede a recuperação fisiológica: modela uma "fadiga residual" que cai com o tempo e a compara com o volume que a
/// própria pessoa costuma fazer para o grupo numa sessão.
///
/// 1. Cada série de trabalho concluída (não aquecimento, exercício que não é cardio) soma ao grupo primário 1 série e a
///    cada secundário 0,5 série. "Corpo inteiro" e "Cardio" não são músculos: um exercício de corpo inteiro soma só aos secundários.
/// 2. Esforço: RIR registrado (ou 10 − RPE; série até a falha = RIR 0). RIR 2, ou sem registro, vale 1; cada repetição a
///    menos em reserva soma 0,1 e cada uma a mais tira 0,1 (limites 0,6 e 1,2).
/// 3. Tamanho: volume da série (carga × repetições; sem carga, repetições; sem repetições, duração) dividido pela mediana
///    das séries do mesmo exercício nas últimas 8 semanas (limites 0,75 e 1,25). Sem 3 séries de referência, vale 1.
/// 4. Fadiga agora = Σ séries-equivalentes × e^(−horas desde a sessão ÷ τ), com τ = 36 h para grupos grandes (peito, costas,
///    quadríceps, posteriores, glúteos), 30 h para ombros e trapézio e 24 h para os pequenos. Só os últimos 10 dias contam.
/// 5. Capacidade = mediana das séries-equivalentes do grupo nas sessões em que ele foi o primário (8 semanas, mínimo de
///    3 sessões; senão 6), limitada entre 4 e 16.
/// 6. Recuperação = 100 × (1 − fadiga ÷ (1,25 × capacidade)), de 0 a 100: logo após uma sessão habitual, ~20%.
///    Baixa abaixo de 50, intermediária de 50 a 79, elevada a partir de 80.
/// </summary>
public static class MuscleRecoveryCalculator
{
    public const int FatigueWindowDays = 10;
    public const int HistoryDays = 56;
    public const decimal SecondaryShare = 0.5m;
    public const decimal DefaultCapacity = 6m;
    public const decimal MinCapacity = 4m;
    public const decimal MaxCapacity = 16m;
    public const int MinSessionsForPersonalCapacity = 3;
    public const int MinSetsForTypicalSize = 3;
    public const decimal FatigueCeiling = 1.25m;
    public const int LowBelow = 50;
    public const int HighFrom = 80;
    public const double RecentHours = 72;

    /// <summary>Os 12 grupos musculares avaliados (sem "Corpo inteiro" e "Cardio").</summary>
    public static IReadOnlyList<int> MuscleGroups { get; } =
    [
        MuscleGroupIds.Chest, MuscleGroupIds.Back, MuscleGroupIds.Biceps, MuscleGroupIds.Triceps,
        MuscleGroupIds.Shoulders, MuscleGroupIds.Traps, MuscleGroupIds.Quadriceps, MuscleGroupIds.Hamstrings,
        MuscleGroupIds.Glutes, MuscleGroupIds.Calves, MuscleGroupIds.Abs, MuscleGroupIds.Forearms
    ];

    public static bool IsMuscle(int muscleGroupId) => muscleGroupId is >= MuscleGroupIds.Chest and <= MuscleGroupIds.Forearms;

    /// <summary>Constante de tempo (horas) da queda da fadiga estimada: após 3τ restam ~5%.</summary>
    public static double TimeConstantHours(int muscleGroupId) => muscleGroupId switch
    {
        MuscleGroupIds.Chest or MuscleGroupIds.Back or MuscleGroupIds.Quadriceps or MuscleGroupIds.Hamstrings or MuscleGroupIds.Glutes => 36,
        MuscleGroupIds.Shoulders or MuscleGroupIds.Traps => 30,
        _ => 24
    };

    public static RecoveryLevel LevelOf(int percent) =>
        percent < LowBelow ? RecoveryLevel.Low : percent < HighFrom ? RecoveryLevel.Intermediate : RecoveryLevel.High;

    /// <summary>RIR 2 (ou desconhecido) = 1; ±0,1 por repetição em reserva, entre 0,6 e 1,2.</summary>
    public static decimal EffortFactor(decimal? repsInReserve) =>
        repsInReserve is { } rir ? Math.Clamp(1.2m - 0.1m * rir, 0.6m, 1.2m) : 1m;

    /// <summary>Tamanho da série na unidade do tipo do exercício: volume, repetições ou duração. Nulo sem dado.</summary>
    public static decimal? SetSize(SetRecord set)
    {
        decimal? size = ExerciseMetrics.HasVolume(set.ExerciseType) ? set.Volume
            : ExerciseMetrics.UsesReps(set.ExerciseType) ? set.Reps
            : set.DurationSeconds;
        return size is > 0 ? size : null;
    }

    public static decimal MagnitudeFactor(decimal? size, decimal? typical) =>
        size is { } s && typical is { } t && t > 0 ? Math.Clamp(s / t, 0.75m, 1.25m) : 1m;

    /// <summary>Séries que entram na estimativa: de trabalho, concluídas, de exercícios que não são cardio.</summary>
    public static bool Counts(SetRecord set) =>
        set.SetType != SetType.Warmup && set.ExerciseType != ExerciseType.Cardio && set.MuscleGroupId != MuscleGroupIds.Cardio;

    public static IReadOnlyList<MuscleStimulus> Stimuli(IEnumerable<SetRecord> records, IReadOnlyDictionary<Guid, IReadOnlyCollection<int>> secondaryMuscles)
    {
        var working = records.Where(Counts).ToList();
        var typical = working.GroupBy(r => r.ExerciseId).ToDictionary(g => g.Key, g =>
        {
            var sizes = g.Select(SetSize).Where(v => v is not null).Select(v => v!.Value).ToList();
            return sizes.Count >= MinSetsForTypicalSize ? Median(sizes) : (decimal?)null;
        });

        var result = new List<MuscleStimulus>();
        foreach (var set in working)
        {
            var rir = set.RepsInReserve;
            var effort = EffortFactor(rir);
            var magnitude = MagnitudeFactor(SetSize(set), typical.GetValueOrDefault(set.ExerciseId));
            if (IsMuscle(set.MuscleGroupId))
                result.Add(new MuscleStimulus(set.SessionId, set.StartedAt, set.ExerciseId, set.MuscleGroupId, true, 1m, effort, magnitude, rir is not null));
            if (!secondaryMuscles.TryGetValue(set.ExerciseId, out var secondary)) continue;
            foreach (var group in secondary.Where(g => IsMuscle(g) && g != set.MuscleGroupId).Distinct())
                result.Add(new MuscleStimulus(set.SessionId, set.StartedAt, set.ExerciseId, group, false, SecondaryShare, effort, magnitude, rir is not null));
        }
        return result;
    }

    /// <summary>Estimativa de todos os grupos no instante <paramref name="now"/> (UTC, como o início das sessões).</summary>
    public static MuscleRecoveryReport Estimate(
        IEnumerable<SetRecord> records,
        IReadOnlyDictionary<Guid, IReadOnlyCollection<int>> secondaryMuscles,
        DateTime now)
    {
        var history = records.Where(r => r.StartedAt <= now && r.StartedAt > now.AddDays(-HistoryDays)).ToList();
        var stimuli = Stimuli(history, secondaryMuscles);
        var capacities = Capacities(stimuli);
        var baselineBlocks = BaselineBlocks(history, now);
        var fatigueFrom = now.AddDays(-FatigueWindowDays);
        var weekFrom = now.AddDays(-7);

        var muscles = new List<MuscleRecovery>();
        foreach (var group in MuscleGroups)
        {
            var mine = stimuli.Where(s => s.MuscleGroupId == group).ToList();
            var (capacity, personal) = capacities.TryGetValue(group, out var c) ? (c, true) : (DefaultCapacity, false);
            var fatigue = FatigueAt(mine, group, now);
            var percent = PercentOf(fatigue, capacity);
            var last = mine.Count == 0 ? null : mine.MaxBy(s => s.At);
            var week = mine.Where(s => s.At > weekFrom).ToList();
            decimal? baseline = baselineBlocks.Count < 2
                ? null
                : Math.Round(baselineBlocks.Sum(b => mine.Where(s => s.At > b.From && s.At <= b.To).Sum(s => s.Share)) / baselineBlocks.Count, 1);

            muscles.Add(new MuscleRecovery(
                group,
                percent,
                LevelOf(percent),
                last?.At,
                last is not null && mine.Any(s => s.At == last.At && s.IsPrimary),
                Math.Round(fatigue, 2),
                capacity,
                personal,
                HoursToHigh(fatigue, capacity, group),
                week.Sum(s => s.Share),
                week.Count(s => s.IsPrimary),
                week.Count(s => !s.IsPrimary),
                baseline));
        }

        var recent = stimuli.Where(s => s.At > fatigueFrom).ToList();
        return new MuscleRecoveryReport(now, muscles, recent.Count > 0, recent.Any(s => s.HasEffort), recent.Select(s => s.SessionId).Distinct().Count());
    }

    /// <summary>Recuperação estimada de um grupo num instante, considerando só os estímulos anteriores a ele.</summary>
    public static int PercentAt(IReadOnlyList<MuscleStimulus> stimuli, int muscleGroupId, decimal capacity, DateTime at) =>
        PercentOf(FatigueAt(stimuli.Where(s => s.MuscleGroupId == muscleGroupId && s.At < at).ToList(), muscleGroupId, at), capacity);

    /// <summary>Capacidade pessoal por grupo (só os grupos com sessões suficientes como primário).</summary>
    public static IReadOnlyDictionary<int, decimal> Capacities(IReadOnlyList<MuscleStimulus> stimuli) =>
        stimuli.GroupBy(s => s.MuscleGroupId)
            .Select(g => (Group: g.Key, Sessions: g.GroupBy(s => s.SessionId).Where(s => s.Any(x => x.IsPrimary)).Select(s => s.Sum(x => x.Value)).ToList()))
            .Where(x => x.Sessions.Count >= MinSessionsForPersonalCapacity)
            .ToDictionary(x => x.Group, x => Math.Round(Math.Clamp(Median(x.Sessions), MinCapacity, MaxCapacity), 2));

    /// <summary>Grupos treinados (direta ou indiretamente) nas últimas 72 horas, do mais recente ao mais antigo.</summary>
    public static IReadOnlyList<MuscleRecovery> RecentlyTrained(MuscleRecoveryReport report) =>
        report.Muscles.Where(m => m.LastTrainedAt is { } at && (report.At - at).TotalHours <= RecentHours)
            .OrderByDescending(m => m.LastTrainedAt).ThenBy(m => m.Percent).ToList();

    /// <summary>
    /// Grupos já treinados no período analisado com recuperação estimada elevada, fora os treinados nas últimas 72 horas
    /// (esses ficam em <see cref="RecentlyTrained"/>, e as duas listas nunca repetem um grupo): os mais descansados primeiro.
    /// </summary>
    public static IReadOnlyList<MuscleRecovery> MostRecovered(MuscleRecoveryReport report) =>
        report.Muscles.Where(m => m.LastTrainedAt is { } at && (report.At - at).TotalHours > RecentHours && m.Level == RecoveryLevel.High)
            .OrderByDescending(m => m.Percent).ThenBy(m => m.LastTrainedAt).ToList();

    /// <summary>Média da recuperação estimada dos grupos de uma ficha, ponderada pelas séries planejadas. Nulo sem grupo muscular.</summary>
    public static WorkoutReadiness? Readiness(MuscleRecoveryReport report, IEnumerable<WorkoutTarget> targets)
    {
        var groups = targets.Where(t => IsMuscle(t.MuscleGroupId) && t.Sets > 0)
            .GroupBy(t => t.MuscleGroupId)
            .Select(g => (Group: g.Key, Sets: g.Sum(t => t.Sets), Recovery: report[g.Key]))
            .OrderByDescending(g => g.Sets).ThenBy(g => g.Group)
            .ToList();
        if (groups.Count == 0) return null;
        var percent = (int)Math.Round(groups.Sum(g => g.Sets * g.Recovery.Percent) / groups.Sum(g => g.Sets), MidpointRounding.AwayFromZero);
        return new WorkoutReadiness(
            percent,
            LevelOf(percent),
            groups.Where(g => g.Sets >= 1).Take(3).Select(g => g.Group).ToList(),
            groups.Where(g => g.Recovery.Level == RecoveryLevel.Low).Select(g => g.Group).ToList());
    }

    private static decimal FatigueAt(IReadOnlyList<MuscleStimulus> stimuli, int muscleGroupId, DateTime at)
    {
        var tau = TimeConstantHours(muscleGroupId);
        var from = at.AddDays(-FatigueWindowDays);
        var total = 0d;
        foreach (var s in stimuli)
        {
            if (s.At > at || s.At <= from) continue;
            total += (double)s.Value * Math.Exp(-(at - s.At).TotalHours / tau);
        }
        return (decimal)total;
    }

    private static int PercentOf(decimal fatigue, decimal capacity)
    {
        var value = 100m * (1m - fatigue / (FatigueCeiling * capacity));
        return (int)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), 0, 100);
    }

    /// <summary>Horas até a estimativa chegar a "elevada", sem novos treinos. Nulo quando já está elevada.</summary>
    private static double? HoursToHigh(decimal fatigue, decimal capacity, int muscleGroupId)
    {
        var limit = (1m - HighFrom / 100m) * FatigueCeiling * capacity;
        if (fatigue <= limit) return null;
        return Math.Ceiling(TimeConstantHours(muscleGroupId) * Math.Log((double)(fatigue / limit)));
    }

    /// <summary>
    /// Blocos de 7 dias das 4 semanas anteriores à atual que o histórico cobre por inteiro (o primeiro treino registrado
    /// é de até 1 dia depois do início do bloco). Blocos parciais distorceriam a média semanal.
    /// </summary>
    private static IReadOnlyList<(DateTime From, DateTime To)> BaselineBlocks(IReadOnlyList<SetRecord> history, DateTime now)
    {
        if (history.Count == 0) return [];
        var first = history.Min(r => r.StartedAt);
        var blocks = new List<(DateTime, DateTime)>();
        for (var i = 1; i <= 4; i++)
        {
            var to = now.AddDays(-7 * i);
            var from = to.AddDays(-7);
            if (first <= from.AddDays(1)) blocks.Add((from, to));
        }
        return blocks;
    }

    internal static decimal Median(IReadOnlyList<decimal> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
