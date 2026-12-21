using GymTrack.Application.Text;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using Xunit;

namespace GymTrack.UnitTests;

public class TrainingTextTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 18, 0, 0, DateTimeKind.Utc);

    private static MuscleRecovery Muscle(DateTime? last, bool direct = true, double? hoursToHigh = null, int direct7 = 0, int indirect7 = 0,
        decimal? baseline = null, decimal weekly = 0) =>
        new(MuscleGroupIds.Chest, 40, RecoveryLevel.Low, last, direct, 5, 6, false, hoursToHigh, weekly, direct7, indirect7, baseline);

    [Fact]
    public void Recovery_texts_speak_of_time_and_estimates()
    {
        Assert.Equal("Sem treino nas últimas 8 semanas", RecoveryText.LastTrained(Muscle(null), Now));
        Assert.Equal("Treinado há menos de 1 hora", RecoveryText.LastTrained(Muscle(Now.AddMinutes(-20)), Now));
        Assert.Equal("Treinado há 5 horas", RecoveryText.LastTrained(Muscle(Now.AddHours(-5)), Now));
        Assert.Equal("Treinado há 1 dia", RecoveryText.LastTrained(Muscle(Now.AddHours(-30)), Now));
        Assert.Equal("Treinado indiretamente há 3 dias", RecoveryText.LastTrained(Muscle(Now.AddDays(-3), direct: false), Now));

        Assert.Equal("", RecoveryText.TimeToHigh(Muscle(Now, hoursToHigh: null)));
        Assert.Equal("Elevada em cerca de 17 horas, sem novos treinos", RecoveryText.TimeToHigh(Muscle(Now, hoursToHigh: 17)));
        Assert.Equal("Elevada em cerca de 2 dias, sem novos treinos", RecoveryText.TimeToHigh(Muscle(Now, hoursToHigh: 50)));

        Assert.Equal("Nenhuma série nos últimos 7 dias", RecoveryText.Weekly(Muscle(Now)));
        Assert.Equal("6 séries diretas e 3 indiretas nos últimos 7 dias", RecoveryText.Weekly(Muscle(Now, direct7: 6, indirect7: 3)));
        Assert.Equal("1 série indireta nos últimos 7 dias", RecoveryText.Weekly(Muscle(Now, indirect7: 1)));
        Assert.Equal("Acima do habitual", RecoveryText.WeeklyComparison(Muscle(Now, baseline: 10, weekly: 14)));
        Assert.Equal("Perto do habitual", RecoveryText.WeeklyComparison(Muscle(Now, baseline: 10, weekly: 10.5m)));
        Assert.Equal("", RecoveryText.WeeklyComparison(Muscle(Now, weekly: 3)));
        Assert.Contains("Não é uma medida", RecoveryText.Disclaimer);
        Assert.Equal("Recuperação intermediária", RecoveryText.Level(RecoveryLevel.Intermediate));

        var readiness = new WorkoutReadiness(64, RecoveryLevel.Intermediate, [MuscleGroupIds.Chest, MuscleGroupIds.Triceps], [MuscleGroupIds.Chest]);
        Assert.Equal("Média estimada dos grupos: 64% (intermediária)", RecoveryText.Readiness(readiness));
        Assert.Equal("Principais: Peito e Tríceps · Ainda com recuperação baixa: Peito", RecoveryText.ReadinessDetail(readiness));
    }

    [Fact]
    public void Trend_texts_explain_the_classification()
    {
        var plateau = new PlateauAnalysis(Guid.NewGuid(), ExerciseType.WeightReps, TrendStatus.Plateau, TrendMetric.EstimatedOneRepMax,
            6, 35, 3, 3, new DateOnly(2026, 2, 3), new DateOnly(2026, 3, 10), 1m,
            [
                new TrendIndicator(TrendMetric.EstimatedOneRepMax, 126.67m, 126.67m, TrendDirection.Flat, true),
                new TrendIndicator(TrendMetric.RepsAtWeight, 8, 8, TrendDirection.Flat, false, 100),
                new TrendIndicator(TrendMetric.RepsInReserve, 3, 1, TrendDirection.Down, false),
                new TrendIndicator(TrendMetric.Volume, 2400, 2280, TrendDirection.Down, false)
            ]) { PrimaryImprovementPercent = 0 };

        Assert.Equal("Possível estagnação", TrendText.Status(plateau.Status));
        Assert.Equal("A melhor marca recente igualou a anterior, sem mais repetições com a mesma carga.", TrendText.Summary(plateau));
        Assert.Equal("3 sessões anteriores comparadas com 3 recentes (03 fev. a 10 mar.) · 1 por semana", TrendText.Basis(plateau));
        Assert.Equal("1RM estimado: 126,67 kg → 126,67 kg", TrendText.Indicator(plateau.Indicators[0], ExerciseType.WeightReps, WeightUnit.Kg));
        Assert.Equal("Repetições com 100 kg: 8 → 8", TrendText.Indicator(plateau.Indicators[1], ExerciseType.WeightReps, WeightUnit.Kg));
        Assert.Equal("Repetições em reserva (média): 3 → 1 — mais perto da falha", TrendText.Indicator(plateau.Indicators[2], ExerciseType.WeightReps, WeightUnit.Kg));
        Assert.Equal("Volume médio por sessão: 2.400 kg → 2.280 kg (−5%)", TrendText.Indicator(plateau.Indicators[3], ExerciseType.WeightReps, WeightUnit.Kg));

        var few = plateau with { Status = TrendStatus.InsufficientData, Sessions = 2, SpanDays = 7, Indicators = [] };
        Assert.Equal("São necessárias pelo menos 4 sessões em 3 semanas. Até agora: 2 sessões em 7 dias.", TrendText.Summary(few));
        Assert.Equal("", TrendText.Basis(few));
        Assert.Equal("Menor assistência", TrendText.Metric(TrendMetric.BestWeight, ExerciseType.AssistedBodyweight));
    }

    [Fact]
    public void Deload_texts_are_optional_and_explain_each_signal()
    {
        var assessment = new DeloadAssessment(DeloadLevel.Consider, true,
        [
            new DeloadSignal(DeloadSignalKind.LongStreak, true, true, 9, 8),
            new DeloadSignal(DeloadSignalKind.PerformanceDrop, true, false, 0, 4),
            new DeloadSignal(DeloadSignalKind.RisingEffort, false, false, null, null),
            new DeloadSignal(DeloadSignalKind.HighVolume, true, true, 39, 30),
            new DeloadSignal(DeloadSignalKind.LowRecovery, true, false, 25, 50)
        ]);
        Assert.Equal("Considere uma semana mais leve", DeloadText.Title(assessment));
        Assert.Equal("2 sinais de acúmulo de fadiga nas últimas semanas.", DeloadText.Summary(assessment));
        Assert.Equal("9 semanas seguidas de treino sem uma semana mais leve (sinal a partir de 8).", DeloadText.SignalDetail(assessment.Signals[0]));
        Assert.Equal("0 exercícios em queda entre 4 analisados.", DeloadText.SignalDetail(assessment.Signals[1]));
        Assert.Contains("Configurações", DeloadText.SignalDetail(assessment.Signals[2]));
        Assert.Equal("Não avaliado", DeloadText.SignalState(assessment.Signals[2]));
        Assert.Equal("Sinal presente", DeloadText.SignalState(assessment.Signals[3]));
        Assert.Contains("nada é alterado", DeloadText.Optional);
        Assert.Equal("Histórico curto para avaliar", DeloadText.Title(assessment with { HasEnoughHistory = false }));
    }
}
