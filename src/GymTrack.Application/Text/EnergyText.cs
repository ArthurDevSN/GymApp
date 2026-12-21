using GymTrack.Domain.Analytics;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Text;

/// <summary>
/// Textos do balanço energético (iguais no celular e no computador). Todo valor calculado é apresentado como estimativa,
/// com o que faltou para calcular e a origem da energia ativa.
/// </summary>
public static class EnergyText
{
    public const string BasalTitle = "Metabolismo basal";
    public const string ActiveTitle = "Energia ativa";
    public const string TotalTitle = "Gasto total estimado";
    public const string ConsumedTitle = "Consumido";
    public const string BalanceTitle = "Saldo do dia";

    public const string EstimateNote =
        "Estimativas: o gasto real varia de pessoa para pessoa. Use como referência, não como orientação médica ou nutricional.";

    /// <summary>O que falta para estimar o metabolismo basal (nulo quando nada falta).</summary>
    public static string? BasalGaps(EnergyDataGap gaps)
    {
        if (gaps == EnergyDataGap.None) return null;
        var profile = new List<string>();
        if (gaps.HasFlag(EnergyDataGap.Height)) profile.Add("a altura");
        if (gaps.HasFlag(EnergyDataGap.BirthDate)) profile.Add("a data de nascimento");
        if (gaps.HasFlag(EnergyDataGap.Sex)) profile.Add("o sexo biológico");
        var steps = new List<string>();
        if (gaps.HasFlag(EnergyDataGap.Weight)) steps.Add("registre o peso em Evolução › Corpo");
        if (profile.Count > 0) steps.Add($"informe no perfil {Labels.JoinWithAnd(profile)}");
        var text = steps.Count > 0 ? $"Para estimar o metabolismo basal, {string.Join(" e ", steps)}." : null;
        if (gaps.HasFlag(EnergyDataGap.Age))
            text = (text is null ? "" : text + " ")
                   + $"A equação de Mifflin–St Jeor foi feita para adultos: o metabolismo basal só é estimado a partir de {BasalMetabolicRateCalculator.MinAge} anos.";
        return text;
    }

    /// <summary>Basal do dia ("1.780 kcal (estimado)") ou o motivo de não haver.</summary>
    public static string Basal(BasalMetabolicRate basal) =>
        basal.Kcal is { } kcal ? $"{ActivityText.Kcal(kcal)} (estimado)" : "Não estimado";

    /// <summary>Como a energia ativa do dia foi obtida.</summary>
    public static string ActiveMethod(ActiveEnergy active) => active.Method switch
    {
        ActiveEnergyMethod.Recorded when active.RecordedSource == DataSource.Manual => "Digitada por você",
        ActiveEnergyMethod.Recorded when active.RecordedSource is { } source =>
            $"Registrada · {ActivityText.SourceLabel(source, active.RecordedOrigin)}",
        ActiveEnergyMethod.Recorded => "Registrada",
        ActiveEnergyMethod.Estimated => "Estimada pelo GymTrack",
        _ => "Nenhuma atividade registrada no dia"
    };

    /// <summary>Composição da estimativa e o que ficou de fora, uma linha por item.</summary>
    public static IReadOnlyList<string> ActiveDetails(ActiveEnergy active)
    {
        var lines = new List<string>();
        if (active.Method == ActiveEnergyMethod.Recorded)
        {
            lines.Add("A energia ativa registrada no dia já inclui caminhadas e treinos medidos: nada mais é somado a ela.");
            return lines;
        }
        if (active.Method != ActiveEnergyMethod.Estimated) return lines;
        if (active.ActivitiesKcal > 0) lines.Add($"Atividades físicas: {ActivityText.Kcal(active.ActivitiesKcal)}");
        if (active.WorkoutsKcal > 0) lines.Add($"Treinos de musculação: {ActivityText.Kcal(active.WorkoutsKcal)}");
        if (active.StepsCounted > 0)
            lines.Add($"Passos fora das atividades: {ActivityText.Steps(active.StepsCounted)} ({ActivityText.Kcal(active.StepsKcal)})");
        if (active.StepsExcluded > 0)
            lines.Add($"{ActivityText.Steps(active.StepsExcluded)} já contados nas atividades não entram de novo.");
        if (active.ItemsOverlapped > 0)
            lines.Add($"{Labels.Count(active.ItemsOverlapped, "registro sobreposto a outro não foi somado", "registros sobrepostos a outros não foram somados")} (o mesmo período conta uma vez).");
        if (active.ItemsWithoutEstimate > 0)
            lines.Add($"{Labels.Count(active.ItemsWithoutEstimate, "atividade sem energia registrada ficou", "atividades sem energia registrada ficaram")} de fora: não há valor de referência para esse tipo.");
        if (active.MissingWeight)
            lines.Add("Sem peso registrado: só entram as energias registradas pelas fontes (a estimativa usa o peso).");
        return lines;
    }

    /// <summary>Saldo com sinal ("+250 kcal", "−300 kcal").</summary>
    public static string Balance(decimal balance)
    {
        var rounded = (int)Math.Round(balance);
        return rounded switch
        {
            > 0 => $"+{ActivityText.Kcal(rounded)}",
            < 0 => $"−{ActivityText.Kcal(-rounded)}",
            _ => ActivityText.Kcal(0)
        };
    }

    public static string BalanceMeaning(decimal balance) => Math.Round(balance) switch
    {
        > 0 => "Consumo acima do gasto estimado",
        < 0 => "Consumo abaixo do gasto estimado",
        _ => "Consumo igual ao gasto estimado"
    };

    /// <summary>Por que não há saldo no dia.</summary>
    public static string NoBalance(EnergyDay day) =>
        day.ConsumedKcal is null
            ? "Registre as refeições do dia para ver o saldo."
            : "Sem o metabolismo basal não há gasto total para comparar.";

    /// <summary>Peso usado no cálculo e o dia em que foi registrado.</summary>
    public static string? WeightUsed(DailyValue? weight, DateOnly day, WeightUnit unit) =>
        weight is null
            ? null
            : weight.Date == day
                ? $"Peso usado: {Labels.Weight(weight.Value, unit)} (registrado no dia)"
                : $"Peso usado: {Labels.Weight(weight.Value, unit)} (registrado em {Labels.Date(weight.Date)})";

    public static string Average(decimal? average, int days) =>
        average is { } avg
            ? $"Média de {Labels.Count(days, "dia", "dias")} com gasto estimado: {ActivityText.Kcal(avg)} por dia"
            : "Sem dias com gasto estimado no período.";

    public const string AverageNote =
        "A média é só uma referência: a meta de calorias é sempre definida por você em Metas diárias.";

    /// <summary>Sem nenhum registro de atividade no dia, o total é só o metabolismo basal (fica abaixo do gasto real).</summary>
    public const string NoActivityNote =
        "Sem atividade registrada no dia: o gasto total considera só o metabolismo basal e fica abaixo do gasto real.";

    public static string CalorieGoal(int? goal) =>
        goal is { } kcal ? $"Sua meta de calorias: {ActivityText.Kcal(kcal)} por dia" : "Sem meta de calorias definida.";

    /// <summary>Energia ativa do dia ("350 kcal"); sem nenhum registro de atividade, traço.</summary>
    public static string Active(ActiveEnergy active) =>
        active.Method == ActiveEnergyMethod.NoData ? "—" : ActivityText.Kcal(active.Kcal);

    /// <summary>Gasto total do dia ("2.150 kcal (estimado)") ou "Não estimado".</summary>
    public static string Total(EnergyDay day) =>
        day.TotalKcal is { } total ? $"{ActivityText.Kcal(total)} (estimado)" : "Não estimado";

    /// <summary>Título de um dia na lista: "Gasto estimado: 2.150 kcal" ou "Gasto não estimado".</summary>
    public static string DayTotal(EnergyDay day) =>
        day.TotalKcal is { } total ? $"Gasto estimado: {ActivityText.Kcal(total)}" : "Gasto não estimado";

    /// <summary>Linha de um dia da lista: consumo e saldo, quando há.</summary>
    public static string DaySummary(EnergyDay day)
    {
        var parts = new List<string>();
        parts.Add(day.ConsumedKcal is { } consumed ? $"Consumido {ActivityText.Kcal(consumed)}" : "Sem refeições registradas");
        if (day.BalanceKcal is { } balance) parts.Add($"saldo {Balance(balance)}");
        if (day.Active.Method == ActiveEnergyMethod.NoData) parts.Add("sem atividade registrada");
        return string.Join(" · ", parts);
    }

    /// <summary>Explicação do cálculo, com as referências.</summary>
    public static IReadOnlyList<string> HowItWorks { get; } =
    [
        "Metabolismo basal: equação de Mifflin–St Jeor — 10 × peso (kg) + 6,25 × altura (cm) − 5 × idade (anos), "
        + "mais 5 para o sexo masculino ou menos 161 para o feminino. Usa o último peso registrado até o dia e vale só para adultos.",
        "Energia ativa: quando uma fonte registra a energia ativa do dia (relógio, plataforma de saúde, arquivo ou digitada), "
        + "ela é usada sozinha, porque já inclui caminhadas e treinos medidos. Sem esse registro, o GymTrack estima: atividades "
        + "com energia registrada usam esse valor; as demais e os treinos de musculação usam o MET de referência do Compêndio de "
        + "Atividades Físicas de 2024 (energia acima do repouso = (MET − 1) × peso × horas, sem as pausas do treino). Cada minuto "
        + "conta uma vez: registros que se sobrepõem (o mesmo treino no GymTrack e no relógio) entram uma vez só.",
        "Passos fora das atividades: a cerca de 100 passos por minuto a caminhada equivale a 3 METs (estudo CADENCE-Adults), "
        + "o que dá passos × peso ÷ 3.000 kcal acima do repouso. Os passos dados durante uma atividade que já entrou na conta "
        + "saem da contagem. Passos dados durante um treino ou atividade sem contagem própria de passos não podem ser separados "
        + "(o total do dia não tem horário) e podem ser contados nos dois.",
        "Gasto total = metabolismo basal + energia ativa. Saldo = calorias consumidas − gasto total, só nos dias com alimentos "
        + "registrados (dia sem registro não é dia sem consumo).",
        "Atividades de dança, esportes e outras sem valor de referência genérico não recebem estimativa: registre a energia "
        + "delas, se o aparelho medir."
    ];

    public static IReadOnlyList<string> References { get; } =
    [
        "Mifflin MD, St Jeor ST, Hill LA, Scott BJ, Daugherty SA, Koh YO. A new predictive equation for resting energy expenditure "
        + "in healthy individuals. Am J Clin Nutr. 1990;51(2):241-247.",
        "Herrmann SD, Willis EA, Ainsworth BE, et al. 2024 Adult Compendium of Physical Activities. J Sport Health Sci. "
        + "2024;13(1):6-12. doi:10.1016/j.jshs.2023.10.010.",
        "Tudor-Locke C, Aguiar EJ, Han H, et al. Walking cadence (steps/min) and intensity in 21–40 year olds: CADENCE-adults. "
        + "Int J Behav Nutr Phys Act. 2019;16:8. doi:10.1186/s12966-019-0769-6."
    ];
}
