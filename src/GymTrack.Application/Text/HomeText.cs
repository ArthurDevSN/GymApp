using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Text;

/// <summary>
/// Textos da tela inicial configurável: nomes dos cartões e dos indicadores e as linhas dos cartões novos. Valores
/// calculados (energia ativa estimada, saldo, recuperação) são sempre apresentados como estimativa, e o que não foi
/// registrado aparece como "—", nunca como zero.
/// </summary>
public static class HomeText
{
    public const string CustomizeIntro =
        "Escolha os cartões do Início e a ordem deles. Os indicadores do Resumo são as informações que aparecem primeiro. " +
        "Os cartões escondidos não são calculados e podem voltar quando você quiser.";

    public const string IndicatorsIntro = "Escolha de 1 a 6 informações para o Resumo, na ordem em que devem aparecer.";

    public static string CardName(DashboardCard card) => card switch
    {
        DashboardCard.NextWorkout => "Próximo treino",
        DashboardCard.TodayWorkout => "Treino do dia",
        DashboardCard.Summary => "Resumo",
        DashboardCard.LastSession => "Último treino",
        DashboardCard.Frequency => "Frequência",
        DashboardCard.RecentRecords => "Recordes recentes",
        DashboardCard.LoadTrends => "Evolução de cargas",
        DashboardCard.Steps => "Passos",
        DashboardCard.CaloriesConsumed => "Calorias consumidas",
        DashboardCard.ActiveCalories => "Calorias ativas",
        DashboardCard.EnergyBalance => "Saldo energético",
        DashboardCard.Water => "Consumo de água",
        DashboardCard.CurrentWeight => "Peso atual",
        DashboardCard.BodyEvolution => "Evolução corporal",
        DashboardCard.MuscleRecovery => "Recuperação muscular",
        _ => card.ToString()
    };

    public static string CardDescription(DashboardCard card) => card switch
    {
        DashboardCard.NextWorkout => "Programa ativo, treino sugerido e as outras fichas",
        DashboardCard.TodayWorkout => "Fichas marcadas para hoje, treino concluído e fase do ciclo",
        DashboardCard.Summary => "Os indicadores que você escolher e a sequência de semanas",
        DashboardCard.LastSession => "O treino finalizado mais recente",
        DashboardCard.Frequency => "Calendário de treinos das últimas 16 semanas",
        DashboardCard.RecentRecords => "Recordes superados nos últimos 30 dias",
        DashboardCard.LoadTrends => "Melhor carga dos exercícios mais frequentes",
        DashboardCard.Steps => "Passos de hoje, meta e média de 7 dias",
        DashboardCard.CaloriesConsumed => "Calorias e proteínas do diário de hoje",
        DashboardCard.ActiveCalories => "Energia ativa de hoje, registrada ou estimada",
        DashboardCard.EnergyBalance => "Consumo menos o gasto estimado de hoje",
        DashboardCard.Water => "Água de hoje, meta e registro rápido",
        DashboardCard.CurrentWeight => "Último peso registrado e tendência da semana",
        DashboardCard.BodyEvolution => "Tendência do peso, gordura corporal e medidas",
        DashboardCard.MuscleRecovery => "Estimativa por grupo muscular e treino sugerido",
        _ => ""
    };

    public static string IndicatorName(DashboardIndicator indicator) => indicator switch
    {
        DashboardIndicator.SessionsThisWeek => "Treinos na semana",
        DashboardIndicator.SessionsThisMonth => "Treinos no mês",
        DashboardIndicator.DurationThisMonth => "Tempo no mês",
        DashboardIndicator.VolumeThisMonth => "Volume no mês",
        DashboardIndicator.WeeklyStreak => "Semanas seguidas",
        DashboardIndicator.DurationAllTime => "Tempo total treinado",
        DashboardIndicator.RecordsThisMonth => "Recordes no mês",
        DashboardIndicator.StepsToday => "Passos hoje",
        DashboardIndicator.CaloriesToday => "Calorias hoje",
        DashboardIndicator.ProteinToday => "Proteínas hoje",
        DashboardIndicator.ActiveEnergyToday => "Energia ativa hoje",
        DashboardIndicator.EnergyBalanceToday => "Saldo estimado hoje",
        DashboardIndicator.WaterToday => "Água hoje",
        DashboardIndicator.CurrentWeight => "Peso atual",
        _ => indicator.ToString()
    };

    /// <summary>Valor de um indicador do Resumo ("—" quando não há registro: vazio não é zero).</summary>
    public static string IndicatorValue(DashboardIndicator indicator, HomeData home, WeightUnit unit)
    {
        var t = home.Training;
        var c = home.Cards;
        return indicator switch
        {
            DashboardIndicator.SessionsThisWeek => Labels.Integer(t.SessionsThisWeek),
            DashboardIndicator.SessionsThisMonth => Labels.Integer(t.SessionsThisMonth),
            DashboardIndicator.DurationThisMonth => DurationOrZero(t.DurationThisMonthSeconds),
            DashboardIndicator.VolumeThisMonth => Labels.Volume(t.VolumeThisMonthKg, unit),
            DashboardIndicator.WeeklyStreak => Labels.Count(t.CurrentStreakWeeks, "semana", "semanas"),
            DashboardIndicator.DurationAllTime => DurationOrZero(t.DurationAllTimeSeconds),
            DashboardIndicator.RecordsThisMonth => c.RecordsThisMonth is { } records ? Labels.Integer(records) : "—",
            DashboardIndicator.StepsToday => c.Steps?.Today is { } steps ? Labels.Integer((int)steps.Value) : "—",
            DashboardIndicator.CaloriesToday => c.Nutrition is { HasEntries: true } food
                ? ActivityText.Kcal(food.Totals.Energy.Amount)
                : "—",
            DashboardIndicator.ProteinToday => c.Nutrition is { HasEntries: true } day && !day.Totals.IsUnknown(Nutrient.Protein)
                ? NutritionText.Grams(day.Totals.Protein.Amount)
                : "—",
            DashboardIndicator.ActiveEnergyToday => c.Energy is { } energy ? EnergyText.Active(energy.Active) : "—",
            DashboardIndicator.EnergyBalanceToday => c.Energy?.BalanceKcal is { } balance ? EnergyText.Balance(balance) : "—",
            DashboardIndicator.WaterToday => c.Water is { Entries.Count: > 0 } water ? NutritionText.Water(water.TotalMl) : "—",
            DashboardIndicator.CurrentWeight => c.Weight?.Latest?.WeightKg is { } kg ? Labels.Weight(kg, unit) : "—",
            _ => "—"
        };
    }

    private static string DurationOrZero(int seconds) => seconds > 0 ? Labels.LongDuration(seconds) : "0min";

    // ---------- Treino do dia ----------

    public static string DayName(DayOfWeek day) => Labels.Culture.DateTimeFormat.GetDayName(day);

    /// <summary>"Treino A concluído · 52min · 18 séries".</summary>
    public static string Completed(SessionListItem session) =>
        string.Join(" · ", new[]
        {
            $"{session.Name} concluído",
            session.DurationSeconds is { } seconds and > 0 ? Labels.Duration(seconds) : null,
            Labels.Count(session.TotalSets, "série", "séries")
        }.Where(p => p is not null));

    /// <summary>Linha principal do treino do dia.</summary>
    public static string TodayHeadline(TodayWorkout today) => (today.CompletedToday.Count, today.ScheduledToday.Count) switch
    {
        (> 0, 0) => "Treino de hoje concluído",
        (_, 1) => $"Marcado para hoje: {today.ScheduledToday[0].Name}",
        (_, > 1) => $"Marcadas para hoje: {Labels.Count(today.ScheduledToday.Count, "ficha", "fichas")}",
        _ => NothingScheduled(today)
    };

    /// <summary>Fase do ciclo de periodização em andamento ("Ciclo de verão · Semana 3 de 12 · Hipertrofia…").</summary>
    public static string? CycleLine(TodayWorkout today) =>
        today.Cycle is { Today: { } position } cycle ? $"{cycle.Name} · {CycleText.Position(position)}" : null;

    /// <summary>Linha principal do treino do dia quando não há ficha marcada para hoje nem treino concluído.</summary>
    public static string NothingScheduled(TodayWorkout today) => (today.HasActiveProgram, today.ProgramHasSchedule) switch
    {
        (false, _) => "Nenhum programa ativo. Ative um programa em Meus treinos para ver as fichas de cada dia.",
        (true, false) => "As fichas do programa ativo não têm dias da semana definidos. Marque os dias em cada ficha para ver o treino do dia.",
        _ when today.NextScheduled is { } next && today.NextScheduledDay is { } day =>
            $"Dia de descanso no programa. Próximo: {next.Name} ({DayName(day)}).",
        _ => "Dia de descanso no programa."
    };

    // ---------- Passos ----------

    public static string StepsValue(StepsToday steps) => steps.Today is { } today ? Labels.Integer((int)today.Value) : "—";

    public static string StepsGoal(StepsToday steps)
    {
        if (steps.Goal is not { } goal) return "Sem meta de passos definida";
        if (steps.Today is not { } today) return $"Meta: {ActivityText.Steps(goal)}";
        return today.Value >= goal
            ? $"Meta de {ActivityText.Steps(goal)} atingida"
            : $"{Labels.Integer((int)Math.Floor(today.Value * 100 / goal))}% da meta de {ActivityText.Steps(goal)}";
    }

    public static string StepsWeek(StepsToday steps) =>
        steps.Week.Average is { } average
            ? $"Média de 7 dias: {ActivityText.Steps(average)} ({Labels.Count(steps.Week.DaysWithData, "dia com dados", "dias com dados")})"
            : "Sem passos registrados nos últimos 7 dias";

    public static string? StepsSource(StepsToday steps) =>
        steps.Today is { } today ? ActivityText.SourceLabel(today.Source, today.Origin) : null;

    /// <summary>Fração da meta (0 a 1) para a barra de progresso; sem meta ou sem passos, zero.</summary>
    public static double StepsFraction(StepsToday steps) =>
        steps.Goal is { } goal && goal > 0 && steps.Today is { } today ? Math.Min(1d, (double)today.Value / goal) : 0d;

    // ---------- Calorias, energia e água ----------

    public static string CaloriesValue(FoodDay day) =>
        day.HasEntries ? NutritionText.Progress(Nutrient.Energy, day.Progress(Nutrient.Energy), day.Totals) : "—";

    public static string CaloriesDetail(FoodDay day) =>
        !day.HasEntries
            ? "Nenhum alimento registrado hoje"
            : day.Goals.For(Nutrient.Energy) is null
                ? "Sem meta de calorias definida"
                : NutritionText.Remaining(Nutrient.Energy, day.Progress(Nutrient.Energy));

    public static string ProteinLine(FoodDay day) =>
        $"Proteínas: {(day.HasEntries ? NutritionText.Progress(Nutrient.Protein, day.Progress(Nutrient.Protein), day.Totals) : "—")}";

    public static string ActiveDetail(ActiveEnergy active) => active.Method == ActiveEnergyMethod.Estimated
        ? "Estimada pelo GymTrack (treinos, atividades e passos)"
        : EnergyText.ActiveMethod(active);

    public static string BalanceValue(EnergyDay day) => day.BalanceKcal is { } balance ? EnergyText.Balance(balance) : "—";

    public static string BalanceDetail(EnergyDay day) =>
        day.BalanceKcal is { } balance
            ? $"{EnergyText.BalanceMeaning(balance)} · consumo {ActivityText.Kcal(day.ConsumedKcal!.Value)}, gasto {ActivityText.Kcal(day.TotalKcal!.Value)}"
            : day.ConsumedKcal is null
                ? EnergyText.NoBalance(day)
                : EnergyText.BasalGaps(day.Basal.Gaps) ?? EnergyText.NoBalance(day);

    public const string EstimateNote = "Estimativa: o gasto real varia de pessoa para pessoa.";

    public static string WaterValue(HydrationDay day) => day.Entries.Count == 0 ? "—" : NutritionText.WaterProgress(day);

    public static string WaterDetail(HydrationDay day) =>
        day.Entries.Count == 0
            ? day.GoalMl is { } goal ? $"Nenhum registro hoje · meta de {NutritionText.Water(goal)}" : "Nenhum registro hoje"
            : NutritionText.WaterRemaining(day);

    // ---------- Corpo ----------

    public static string WeightValue(WeightSnapshot weight, WeightUnit unit) =>
        weight.Latest?.WeightKg is { } kg ? Labels.Weight(kg, unit) : "Sem registro";

    public static string WeightDetail(WeightSnapshot weight, WeightUnit unit, DateOnly today)
    {
        if (weight.Latest is not { } latest) return "Registre o peso para acompanhar a tendência.";
        var when = latest.Date == today ? "Registrado hoje" : $"Registrado em {Labels.Date(latest.Date)}";
        return weight.WeeklyTrendChange is { } change
            ? $"{when} · tendência {Labels.SignedWeight(change, unit)} na semana"
            : when;
    }

    /// <summary>Linhas do cartão Evolução corporal (no máximo 5); vazio quando não há nada registrado.</summary>
    public static IReadOnlyList<string> BodyLines(BodySnapshot body, WeightUnit unit)
    {
        var lines = new List<string>();
        foreach (var days in new[] { 30, 90 })
            if (body.Weight.Windows.FirstOrDefault(w => w.Days == days)?.Change is { } change)
                lines.Add($"Tendência do peso em {days} dias: {Labels.SignedWeight(change, unit)}");
        if (lines.Count == 0 && body.Weight.Trend is { } trend)
            lines.Add($"Tendência atual do peso: {Labels.Weight(trend, unit)} (histórico ainda curto para comparar)");
        if (body.LatestBodyFat?.BodyFatPercent is { } fat)
            lines.Add(body.BodyFatChange30 is { } fatChange
                ? $"Gordura corporal: {Labels.Percent(fat)} ({Labels.SignedPoints(fatChange)} em 30 dias)"
                : $"Gordura corporal: {Labels.Percent(fat)} (em {Labels.Date(body.LatestBodyFat.Date)})");
        foreach (var site in body.Measurements.Take(5 - Math.Min(lines.Count, 5)).Take(3))
        {
            if (site.LatestCm is not { } cm) continue;
            lines.Add(site.ChangeFromPrevious is { } change
                ? $"{Labels.Site(site.Site)}: {Labels.Centimeters(cm)} ({Labels.SignedCentimeters(change)} desde a anterior)"
                : $"{Labels.Site(site.Site)}: {Labels.Centimeters(cm)}");
        }
        return lines;
    }

    public const string BodyEmpty = "Sem registros corporais";
    public const string BodyEmptyDetail = "Registre o peso, a gordura corporal ou as medidas em Evolução › Corpo.";
    public const string BodyNote = "Tendência calculada a partir dos seus registros.";

    // ---------- Recuperação ----------

    public const string RecoveryNote = "Estimativa a partir dos treinos registrados, não uma medida do corpo.";

    public static string RecoveryHeadline(MuscleRecoveryOverview overview) =>
        overview.HasHistory ? RecoveryText.EntrySummary(overview.Report) : RecoveryText.NoHistory;

    public static IReadOnlyList<string> RecoveryLines(MuscleRecoveryOverview overview)
    {
        if (!overview.HasHistory) return [];
        var lines = new List<string>();
        var recovered = overview.MostRecovered.Take(4).Select(m => m.MuscleGroupId).ToList();
        if (recovered.Count > 0) lines.Add($"Mais recuperados: {RecoveryText.Groups(recovered)}");
        var recent = overview.RecentlyTrained.Take(4).Select(m => m.MuscleGroupId).ToList();
        if (recent.Count > 0) lines.Add($"Treinados recentemente: {RecoveryText.Groups(recent)}");
        if (overview.Workouts.FirstOrDefault() is { } best)
            lines.Add($"Ficha com grupos mais recuperados: {best.Name} ({RecoveryText.Percent(best.Readiness.Percent)})");
        return lines;
    }
}
