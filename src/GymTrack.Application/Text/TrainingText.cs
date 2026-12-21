using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Text;

/// <summary>Textos da recuperação muscular estimada (Fase 5). Sempre falam em estimativa, nunca em medida.</summary>
public static class RecoveryText
{
    public const string Disclaimer =
        "Estimativa calculada a partir dos treinos registrados. Não é uma medida da recuperação do seu corpo: " +
        "sono, alimentação, estresse e como você se sente também contam.";

    public const string NoHistory =
        "Finalize treinos para ver a estimativa de recuperação de cada grupo muscular. Sem treinos nas últimas 8 semanas, " +
        "todos os grupos aparecem como recuperados.";

    public const string NotBlocking = "As sugestões são só informativas: você pode iniciar qualquer treino, e nada é alterado nas suas fichas.";

    /// <summary>Como a estimativa é calculada (seção "Como calculamos").</summary>
    public static IReadOnlyList<string> Explanation { get; } =
    [
        "Cada série de trabalho concluída soma 1 série ao grupo muscular principal do exercício e meia série a cada grupo secundário " +
        "(os secundários vêm do cadastro atual do exercício). Aquecimentos e exercícios de cardio não entram.",
        "Esforço: com RPE ou RIR registrado, séries mais perto da falha pesam mais (RIR 0 vale 1,2 série; RIR 2, ou sem registro, 1; " +
        "RIR 6 ou mais, 0,6). Volume: séries maiores ou menores que o seu habitual no exercício pesam entre 0,75 e 1,25.",
        "Tempo: o peso de cada série cai pela metade em cerca de 25 horas nos grupos grandes (peito, costas, quadríceps, " +
        "posteriores e glúteos), 21 horas em ombros e trapézio e 17 horas nos grupos menores. Treinos de mais de 10 dias não contam.",
        "Referência pessoal: o resultado é comparado com o volume que você costuma fazer para o grupo numa sessão (mediana das " +
        "últimas 8 semanas, com pelo menos 3 sessões; até lá, 6 séries). Logo depois de uma sessão habitual, a estimativa fica perto de 20%.",
        "Faixas: abaixo de 50%, recuperação baixa; de 50% a 79%, intermediária; a partir de 80%, elevada."
    ];

    public static string Level(RecoveryLevel level) => level switch
    {
        RecoveryLevel.Low => "Recuperação baixa",
        RecoveryLevel.Intermediate => "Recuperação intermediária",
        _ => "Recuperação elevada"
    };

    public static string LevelShort(RecoveryLevel level) => level switch
    {
        RecoveryLevel.Low => "Baixa",
        RecoveryLevel.Intermediate => "Intermediária",
        _ => "Elevada"
    };

    public static string Percent(int percent) => $"{percent}%";

    /// <summary>"Treinado há 5 horas", "Treinado indiretamente há 2 dias", "Sem treino nas últimas 8 semanas".</summary>
    public static string LastTrained(MuscleRecovery muscle, DateTime nowUtc)
    {
        if (muscle.LastTrainedAt is not { } at) return "Sem treino nas últimas 8 semanas";
        var hours = Math.Max(0, (nowUtc - at).TotalHours);
        var when = hours < 1 ? "há menos de 1 hora"
            : hours < 24 ? $"há {Labels.Count((int)hours, "hora", "horas")}"
            : $"há {Labels.Count((int)(hours / 24), "dia", "dias")}";
        return muscle.LastWasDirect ? $"Treinado {when}" : $"Treinado indiretamente {when}";
    }

    /// <summary>Previsão sem novos treinos: "Elevada em cerca de 20 horas" ou "… de 2 dias". Vazio quando já está elevada.</summary>
    public static string TimeToHigh(MuscleRecovery muscle) => muscle.HoursToHigh switch
    {
        null => "",
        <= 1 => "Elevada em menos de 1 hora, sem novos treinos",
        < 36 and var h => $"Elevada em cerca de {Labels.Count((int)Math.Round(h), "hora", "horas")}, sem novos treinos",
        { } h => $"Elevada em cerca de {Labels.Count((int)Math.Round(h / 24, MidpointRounding.AwayFromZero), "dia", "dias")}, sem novos treinos"
    };

    /// <summary>"12 diretas e 4 indiretas nos últimos 7 dias" ou "Nenhuma série nos últimos 7 dias".</summary>
    public static string Weekly(MuscleRecovery muscle) => (muscle.WeeklyDirectSets, muscle.WeeklyIndirectSets) switch
    {
        (0, 0) => "Nenhuma série nos últimos 7 dias",
        (var d, 0) => $"{Labels.Count(d, "série direta", "séries diretas")} nos últimos 7 dias",
        (0, var i) => $"{Labels.Count(i, "série indireta", "séries indiretas")} nos últimos 7 dias",
        var (d, i) => $"{Labels.Count(d, "série direta", "séries diretas")} e {Labels.Count(i, "indireta", "indiretas")} nos últimos 7 dias"
    };

    /// <summary>Séries-equivalentes da semana: diretas + metade das indiretas ("14").</summary>
    public static string WeeklyValue(decimal sets) => Labels.Number(Math.Round(sets, 1));

    /// <summary>"Média semanal das 4 semanas anteriores: 10" (ou das semanas que o histórico cobre).</summary>
    public static string Baseline(MuscleRecovery muscle) => muscle.BaselineWeeklySets is { } b
        ? $"Sua média semanal antes: {WeeklyValue(b)}"
        : "Sem histórico das semanas anteriores para comparar";

    /// <summary>Comparação da semana com a média anterior: "acima", "abaixo" ou "perto" do habitual.</summary>
    public static string WeeklyComparison(MuscleRecovery muscle)
    {
        if (muscle.BaselineWeeklySets is not { } baseline) return "";
        if (baseline == 0) return muscle.WeeklySets > 0 ? "Acima do habitual" : "";
        var ratio = muscle.WeeklySets / baseline;
        return ratio >= 1.2m ? "Acima do habitual" : ratio <= 0.8m ? "Abaixo do habitual" : "Perto do habitual";
    }

    public static string Capacity(MuscleRecovery muscle) => muscle.IsPersonalCapacity
        ? $"Sessão habitual: {Labels.Number(Math.Round(muscle.Capacity, 1))} séries-equivalentes"
        : $"Referência padrão de {Labels.Number(MuscleRecoveryCalculator.DefaultCapacity)} séries até haver 3 sessões com o grupo";

    /// <summary>Uma linha com a situação do grupo: "72% · Treinado há 1 dia".</summary>
    public static string Summary(MuscleRecovery muscle, DateTime nowUtc) => $"{Percent(muscle.Percent)} · {LastTrained(muscle, nowUtc)}";

    public static string Groups(IEnumerable<int> muscleGroupIds) => Labels.JoinWithAnd(muscleGroupIds.Select(MuscleGroup.NameOf).ToList());

    /// <summary>"Média estimada dos grupos: 85% (elevada)".</summary>
    public static string Readiness(WorkoutReadiness readiness) =>
        $"Média estimada dos grupos: {Percent(readiness.Percent)} ({LevelShort(readiness.Level).ToLowerInvariant()})";

    /// <summary>"Principais: Peito e Tríceps · Ainda com recuperação baixa: Peito".</summary>
    public static string ReadinessDetail(WorkoutReadiness readiness)
    {
        var main = $"Principais: {Groups(readiness.MainMuscles)}";
        return readiness.LowMuscles.Count == 0 ? main : $"{main} · Ainda com recuperação baixa: {Groups(readiness.LowMuscles)}";
    }

    /// <summary>Resumo de uma linha para a entrada da tela: "4 grupos com recuperação elevada · 2 com baixa".</summary>
    public static string EntrySummary(MuscleRecoveryReport report)
    {
        if (!report.HasRecentTraining) return "Sem treinos nos últimos 10 dias: todos os grupos aparecem recuperados";
        var low = report.Muscles.Count(m => m.Level == RecoveryLevel.Low);
        var high = report.Muscles.Count(m => m.Level == RecoveryLevel.High);
        return low == 0
            ? $"{Labels.Count(high, "grupo", "grupos")} com recuperação elevada"
            : $"{Labels.Count(low, "grupo", "grupos")} com recuperação baixa · {high} com elevada";
    }

    /// <summary>Sugestão textual para o próximo treino a partir dos grupos (quando não há fichas no programa ativo).</summary>
    public static string NextWorkoutHint(MuscleRecoveryOverview overview)
    {
        var recovered = overview.MostRecovered.Take(4).Select(m => m.MuscleGroupId).ToList();
        var low = overview.Report.Muscles.Where(m => m.Level == RecoveryLevel.Low).Select(m => m.MuscleGroupId).ToList();
        if (recovered.Count == 0 && low.Count == 0) return "Nenhum grupo com recuperação baixa: escolha o treino que preferir.";
        var parts = new List<string>();
        if (recovered.Count > 0) parts.Add($"Grupos mais recuperados: {Groups(recovered)}.");
        if (low.Count > 0) parts.Add($"Ainda com recuperação baixa: {Groups(low)}.");
        return string.Join(" ", parts);
    }
}

/// <summary>Textos da análise de tendência (platô) por exercício.</summary>
public static class TrendText
{
    public const string Explanation =
        "A análise usa as sessões das últimas 8 semanas: são necessárias pelo menos 4, com 3 semanas entre a primeira e a última " +
        "e uma nas últimas 3 semanas. A melhor marca das sessões mais recentes é comparada com a das anteriores. Em progressão: " +
        "melhora de 1,5% ou mais, ou mais repetições com a mesma carga. Queda: todas as sessões recentes 3% ou mais abaixo. " +
        "Entre os dois, possível estagnação. É uma leitura dos seus registros, não um diagnóstico.";

    public static string Status(TrendStatus status) => status switch
    {
        TrendStatus.Progressing => "Em progressão",
        TrendStatus.Plateau => "Possível estagnação",
        TrendStatus.Declining => "Queda de desempenho",
        TrendStatus.NotApplicable => "Análise não se aplica",
        _ => "Dados insuficientes"
    };

    public static string Metric(TrendMetric metric, ExerciseType type) => metric switch
    {
        TrendMetric.EstimatedOneRepMax => "1RM estimado",
        TrendMetric.BestWeight => ExerciseMetrics.LowerWeightIsBetter(type) ? "Menor assistência"
            : type == ExerciseType.WeightedBodyweight ? "Maior carga adicional" : "Maior carga",
        TrendMetric.RepsAtWeight => "Repetições com a mesma carga",
        TrendMetric.BestReps => "Melhor série (repetições)",
        TrendMetric.BestDuration => "Maior duração",
        TrendMetric.Volume => "Volume médio por sessão",
        _ => "Repetições em reserva (média)"
    };

    /// <summary>Frase que explica a classificação.</summary>
    public static string Summary(PlateauAnalysis a)
    {
        var change = a.PrimaryImprovementPercent is { } p ? Labels.Percent(Math.Abs(p)) : "";
        return a.Status switch
        {
            TrendStatus.NotApplicable => "Exercícios de cardio não entram na análise de estagnação.",
            TrendStatus.InsufficientData when a.Sessions == 0 => "Nenhuma sessão deste exercício nas últimas 8 semanas.",
            TrendStatus.InsufficientData when a.LastDate is { } last && a.Sessions >= PlateauDetectionCalculator.MinSessions
                && a.SpanDays >= PlateauDetectionCalculator.MinSpanDays =>
                $"A sessão mais recente foi em {Labels.Date(last)}: a análise precisa de uma sessão nas últimas 3 semanas.",
            TrendStatus.InsufficientData =>
                $"São necessárias pelo menos 4 sessões em 3 semanas. Até agora: {Labels.Count(a.Sessions, "sessão", "sessões")}" +
                (a.Sessions > 1 ? $" em {Labels.Count(a.SpanDays, "dia", "dias")}." : "."),
            TrendStatus.Progressing when a.PrimaryImprovementPercent is { } p2 && p2 < PlateauDetectionCalculator.ProgressPercent =>
                "Mais repetições com a mesma carga nas sessões recentes.",
            TrendStatus.Progressing => $"A melhor marca recente superou a anterior em {change}.",
            TrendStatus.Plateau => a.PrimaryImprovementPercent switch
            {
                > 0 => $"A melhor marca recente ficou só {change} acima da anterior, sem mais repetições com a mesma carga.",
                < 0 => $"A melhor marca recente ficou {change} abaixo da anterior, sem queda persistente.",
                _ => "A melhor marca recente igualou a anterior, sem mais repetições com a mesma carga."
            },
            _ => $"Todas as sessões recentes ficaram abaixo da melhor marca anterior (−{change})."
        };
    }

    /// <summary>"Comparação de 3 sessões anteriores com as 3 mais recentes · 1 sessão por semana".</summary>
    public static string Basis(PlateauAnalysis a)
    {
        if (a.Status is TrendStatus.InsufficientData or TrendStatus.NotApplicable || a.FirstDate is not { } first || a.LastDate is not { } last)
            return "";
        var perWeek = a.SessionsPerWeek is { } w ? $" · {Labels.Number(w)} por semana" : "";
        return $"{Labels.Count(a.EarlierSessions, "sessão anterior", "sessões anteriores")} comparadas com " +
               $"{Labels.Count(a.RecentSessions, "recente", "recentes")} ({Labels.DateShort(first)} a {Labels.DateShort(last)}){perWeek}";
    }

    /// <summary>Indicador com os dois valores: "1RM estimado: 126,7 kg → 120,3 kg (−5%)".</summary>
    public static string Indicator(TrendIndicator i, ExerciseType type, WeightUnit unit)
    {
        string Value(decimal v) => i.Metric switch
        {
            TrendMetric.EstimatedOneRepMax or TrendMetric.BestWeight => Labels.Weight(v, unit),
            TrendMetric.Volume => Labels.Volume(v, unit),
            TrendMetric.BestDuration => Labels.Duration((int)v),
            TrendMetric.RepsInReserve => Labels.Number(v),
            _ => Labels.Integer((int)v)
        };
        var name = i.Metric == TrendMetric.RepsAtWeight && i.AtWeightKg is { } w
            ? $"Repetições com {Labels.Weight(w, unit)}"
            : Metric(i.Metric, type);
        var change = i.Metric is TrendMetric.RepsAtWeight or TrendMetric.RepsInReserve || i.ChangePercent is not { } c || c == 0
            ? ""
            : $" ({c.ToString("+0.#;−0.#", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))}%)";
        var note = i.Metric == TrendMetric.RepsInReserve && i.Direction != TrendDirection.Flat
            ? i.Direction == TrendDirection.Down ? " — mais perto da falha" : " — mais longe da falha"
            : "";
        return $"{name}: {Value(i.Earlier)} → {Value(i.Recent)}{change}{note}";
    }

    /// <summary>Linha curta para listas: "Possível estagnação · 6 sessões".</summary>
    public static string ListDetail(PlateauAnalysis a) =>
        a.Status == TrendStatus.InsufficientData
            ? $"{Status(a.Status)} · {Labels.Count(a.Sessions, "sessão", "sessões")} em 8 semanas"
            : $"{Status(a.Status)} · {Labels.Count(a.Sessions, "sessão", "sessões")} em {Labels.DaysSpan(a.SpanDays)}";
}

/// <summary>Textos da sugestão de deload (semana mais leve): sempre opcional e informativa.</summary>
public static class DeloadText
{
    public const string Optional = "Sugestão opcional e informativa: nada é alterado nas suas fichas ou programas.";

    public const string Advice =
        "Uma semana mais leve (deload) costuma reduzir temporariamente o volume — menos séries — ou a intensidade — cargas " +
        "menores ou mais repetições em reserva — e depois retomar o treino normal. Você decide se e como fazer.";

    public const string Explanation =
        "São avaliados cinco sinais das últimas 12 semanas, com pelo menos 4 semanas e 6 treinos registrados: semanas seguidas " +
        "sem uma semana mais leve (8 ou mais), queda de desempenho nos exercícios, repetições em reserva caindo (com RPE ou RIR " +
        "registrados), séries por semana 20% acima do habitual e treinos que começaram com a recuperação estimada baixa. " +
        "Sugerida com 3 sinais, ou 2 incluindo a queda de desempenho; considere com 2 sinais ou só a queda de desempenho.";

    public static string Title(DeloadAssessment a) => !a.HasEnoughHistory
        ? "Histórico curto para avaliar"
        : a.Level switch
        {
            DeloadLevel.Suggested => "Semana mais leve sugerida",
            DeloadLevel.Consider => "Considere uma semana mais leve",
            _ => "Semana mais leve não indicada"
        };

    public static string Summary(DeloadAssessment a)
    {
        if (!a.HasEnoughHistory) return "São necessárias pelo menos 4 semanas e 6 treinos registrados nas últimas 12 semanas.";
        var count = a.TriggeredCount;
        return count switch
        {
            0 => "Nenhum sinal de acúmulo de fadiga nas últimas semanas.",
            1 when a.Level == DeloadLevel.NotIndicated => "Só um sinal de acúmulo de fadiga, sem queda de desempenho.",
            _ => $"{Labels.Count(count, "sinal", "sinais")} de acúmulo de fadiga nas últimas semanas."
        };
    }

    public static string SignalName(DeloadSignalKind kind) => kind switch
    {
        DeloadSignalKind.LongStreak => "Semanas sem semana mais leve",
        DeloadSignalKind.PerformanceDrop => "Queda de desempenho",
        DeloadSignalKind.RisingEffort => "Esforço percebido",
        DeloadSignalKind.HighVolume => "Volume acumulado",
        _ => "Recuperação estimada"
    };

    public static string SignalDetail(DeloadSignal s) => s.Kind switch
    {
        DeloadSignalKind.LongStreak when !s.Evaluated => "Histórico curto para avaliar (são necessárias 4 semanas completas).",
        DeloadSignalKind.LongStreak =>
            $"{Labels.Count((int)(s.Value ?? 0), "semana seguida", "semanas seguidas")} de treino sem uma semana mais leve " +
            $"(sinal a partir de {s.Reference:0}).",
        DeloadSignalKind.PerformanceDrop when !s.Evaluated => "Nenhum exercício com sessões suficientes para analisar a tendência.",
        DeloadSignalKind.PerformanceDrop =>
            $"{Labels.Count((int)(s.Value ?? 0), "exercício", "exercícios")} em queda entre {Labels.Count((int)(s.Reference ?? 0), "analisado", "analisados")}.",
        DeloadSignalKind.RisingEffort when !s.Evaluated =>
            "Registre RPE ou RIR nas séries para avaliar (ative os campos em Configurações).",
        DeloadSignalKind.RisingEffort =>
            $"Repetições em reserva: média {Labels.Number(s.Value ?? 0)} nas últimas 2 semanas e {Labels.Number(s.Reference ?? 0)} nas 4 anteriores.",
        DeloadSignalKind.HighVolume when !s.Evaluated => "São necessárias 4 semanas de referência antes das 3 últimas.",
        DeloadSignalKind.HighVolume =>
            $"{Labels.Number(s.Value ?? 0)} séries de trabalho por semana nas últimas 3 semanas e {Labels.Number(s.Reference ?? 0)} antes.",
        _ when !s.Evaluated => "Poucos grupos treinados nas últimas 2 semanas para avaliar.",
        _ => $"{Labels.Number(s.Value ?? 0)}% dos grupos treinados nas últimas 2 semanas começaram a sessão com recuperação estimada baixa " +
             $"(sinal a partir de {s.Reference:0}%)."
    };

    public static string SignalState(DeloadSignal s) => !s.Evaluated ? "Não avaliado" : s.Triggered ? "Sinal presente" : "Sem sinal";
}
