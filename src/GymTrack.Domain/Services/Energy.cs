using GymTrack.Domain.Analytics;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Services;

/// <summary>Dados que faltam para estimar o metabolismo basal.</summary>
[Flags]
public enum EnergyDataGap
{
    None = 0,
    Weight = 1,
    Height = 2,
    BirthDate = 4,
    Sex = 8,

    /// <summary>Idade fora da faixa da fórmula (menos de <see cref="BasalMetabolicRateCalculator.MinAge"/> anos).</summary>
    Age = 16
}

/// <summary>Metabolismo basal estimado (kcal/dia) ou, sem ele, o que falta para estimá-lo.</summary>
public sealed record BasalMetabolicRate(decimal? Kcal, EnergyDataGap Gaps)
{
    public bool IsAvailable => Kcal is not null;
}

/// <summary>
/// Metabolismo basal pela equação de Mifflin-St Jeor: 10 × peso (kg) + 6,25 × altura (cm) − 5 × idade (anos),
/// + 5 para o sexo masculino e − 161 para o feminino. É uma estimativa do gasto em repouso, não uma medição.
/// Referência: Mifflin MD, St Jeor ST, Hill LA, Scott BJ, Daugherty SA, Koh YO. A new predictive equation for resting
/// energy expenditure in healthy individuals. Am J Clin Nutr. 1990;51(2):241-247.
/// </summary>
public static class BasalMetabolicRateCalculator
{
    /// <summary>A equação foi desenvolvida com adultos: abaixo desta idade o app não estima.</summary>
    public const int MinAge = 18;

    public static decimal MifflinStJeor(decimal weightKg, decimal heightCm, int ageYears, bool male) =>
        Math.Max(0, 10m * weightKg + 6.25m * heightCm - 5m * ageYears + (male ? 5m : -161m));

    public static BasalMetabolicRate Estimate(decimal? weightKg, decimal? heightCm, int? ageYears, BiologicalSex sex)
    {
        var gaps = EnergyDataGap.None;
        if (weightKg is not > 0) gaps |= EnergyDataGap.Weight;
        if (heightCm is not > 0) gaps |= EnergyDataGap.Height;
        if (ageYears is null) gaps |= EnergyDataGap.BirthDate;
        else if (ageYears < MinAge) gaps |= EnergyDataGap.Age;
        if (sex is not (BiologicalSex.Female or BiologicalSex.Male)) gaps |= EnergyDataGap.Sex;
        return gaps != EnergyDataGap.None
            ? new BasalMetabolicRate(null, gaps)
            : new BasalMetabolicRate(MifflinStJeor(weightKg!.Value, heightCm!.Value, ageYears!.Value, sex == BiologicalSex.Male), gaps);
    }
}

/// <summary>Item do Compendium usado numa estimativa: código e MET.</summary>
public sealed record MetReference(string Code, decimal Met);

/// <summary>
/// Gasto das atividades sem energia registrada, pelo MET (equivalente metabólico) do Compendium of Physical Activities 2024.
/// 1 MET ≈ 1 kcal por kg por hora; como o metabolismo basal já conta o repouso do dia inteiro, a atividade entra só
/// com o que passa do repouso: (MET − 1) × peso (kg) × horas.
/// Referência: Herrmann SD, Willis EA, Ainsworth BE, et al. 2024 Adult Compendium of Physical Activities: a third update
/// of the energy costs of human activities. J Sport Health Sci. 2024;13(1):6-12. doi:10.1016/j.jshs.2023.10.010.
/// Valores conferidos em pacompendium.com. Tipos sem item genérico no Compendium (dança, esportes, outras) ficam sem
/// estimativa em vez de receber um valor inventado.
/// </summary>
public static class ActivityMet
{
    /// <summary>02054 — "Resistance (weight) training, multiple exercises, 8-15 reps at varied resistance".</summary>
    public static readonly MetReference StrengthTraining = new("02054", 3.5m);

    public static MetReference? For(ActivityKind kind) => kind switch
    {
        // 17190 — "Walking, 2.8 to 3.4 mph, level, moderate pace, firm surface"
        ActivityKind.Walking => new("17190", 3.8m),
        // 12150 — "Running (Taylor Code 200)"
        ActivityKind.Running => new("12150", 8.0m),
        // 01014 — "Bicycling, general"
        ActivityKind.Cycling => new("01014", 7.0m),
        // 18240 — "Swimming laps, freestyle, slow, recreational"
        ActivityKind.Swimming => new("18240", 5.8m),
        // 17080 — "Hiking, cross country (Taylor Code 040)"
        ActivityKind.Hiking => new("17080", 6.0m),
        ActivityKind.StrengthTraining => StrengthTraining,
        // 02175 — "Yoga, General"
        ActivityKind.Yoga => new("02175", 2.3m),
        // 02105 — "Pilates, general"
        ActivityKind.Pilates => new("02105", 2.8m),
        // 02048 — "Elliptical trainer, moderate effort"
        ActivityKind.Elliptical => new("02048", 5.0m),
        // 02071 — "Rowing, stationary ergometer, general, <100 watts, moderate effort"
        ActivityKind.Rowing => new("02071", 5.0m),
        // 17131 — "Stair climbing, general"
        ActivityKind.StairClimbing => new("17131", 6.8m),
        // 02210 — "High intensity interval exercise, moderate effort"
        ActivityKind.Hiit => new("02210", 7.0m),
        // 15425 — "Martial Arts, different types, slower pace, novice performers, practice"
        ActivityKind.MartialArts => new("15425", 5.3m),
        // 02101 — "Stretching, mild"
        ActivityKind.Stretching => new("02101", 2.3m),
        _ => null
    };

    /// <summary>Energia além do repouso: (MET − 1) × peso × horas.</summary>
    public static decimal NetKcal(decimal met, decimal weightKg, decimal hours) => Math.Max(0, met - 1) * weightKg * hours;

    /// <summary>Atividades em que os passos do dia são dados (a contagem de passos do aparelho inclui os delas).</summary>
    public static bool IsOnFoot(ActivityKind kind) =>
        kind is ActivityKind.Walking or ActivityKind.Running or ActivityKind.Hiking or ActivityKind.StairClimbing;
}

/// <summary>
/// Gasto dos passos dados fora das atividades registradas. Suposição: passos em ritmo de caminhada moderada,
/// 100 passos por minuto ≈ 3 MET (CADENCE-Adults). Cada passo vale (3 − 1) ÷ (100 × 60) kcal por kg de peso.
/// Referência: Tudor-Locke C, Aguiar EJ, Han H, et al. Walking cadence (steps/min) and intensity in 21-40 year olds:
/// CADENCE-adults. Int J Behav Nutr Phys Act. 2019;16:8. doi:10.1186/s12966-019-0769-6.
/// </summary>
public static class StepEnergy
{
    public const int CadencePerMinute = 100;
    public const decimal Met = 3.0m;

    public static decimal NetKcal(decimal steps, decimal weightKg) =>
        steps <= 0 ? 0 : steps * weightKg * (Met - 1) / (CadencePerMinute * 60m);
}

/// <summary>Atividade física do dia, para a estimativa local.</summary>
public sealed record EnergyActivity(
    Guid Id, DateTime StartedAt, DateTime EndedAt, ActivityKind Kind, decimal? ActiveEnergyKcal, int? Steps, DataSource Source);

/// <summary>Treino de musculação concluído no GymTrack, para a estimativa local.</summary>
public sealed record EnergyWorkout(Guid Id, DateTime StartedAt, DateTime EndedAt, int PausedSeconds);

public enum ActiveEnergyMethod
{
    /// <summary>Nenhum registro de atividade no dia.</summary>
    NoData = 0,

    /// <summary>Energia ativa do dia registrada (aparelho, arquivo ou digitada): usada sozinha.</summary>
    Recorded = 1,

    /// <summary>Estimada no aparelho a partir das atividades, dos treinos e dos passos.</summary>
    Estimated = 2
}

/// <summary>Energia ativa do dia (além do metabolismo basal), com a composição quando estimada.</summary>
public sealed record ActiveEnergy(
    ActiveEnergyMethod Method,
    decimal Kcal,
    DataSource? RecordedSource = null,
    string? RecordedOrigin = null,
    decimal ActivitiesKcal = 0,
    decimal WorkoutsKcal = 0,
    decimal StepsKcal = 0,
    int StepsCounted = 0,
    int StepsExcluded = 0,
    int ItemsCounted = 0,
    int ItemsOverlapped = 0,
    int ItemsWithoutEstimate = 0,
    bool MissingWeight = false)
{
    public static readonly ActiveEnergy NoData = new(ActiveEnergyMethod.NoData, 0);
}

/// <summary>
/// Energia ativa de um dia, sem contar nada duas vezes:
/// <list type="number">
/// <item>Energia ativa do dia registrada (uma fonte por dia, <see cref="ActivitySourcePolicy"/>): usada sozinha, porque já
/// inclui as caminhadas e os treinos medidos pelo aparelho.</item>
/// <item>Sem ela, estimativa local: cada minuto do dia conta uma vez. Onde atividades e treinos se sobrepõem (o mesmo
/// treino registrado no GymTrack e no relógio, a mesma caminhada vinda de dois apps), vale um só registro: o com energia
/// registrada, depois o treino do GymTrack, depois a fonte de maior prioridade. Os passos dados nos minutos que já
/// entraram por uma atividade saem da contagem de passos do dia; os demais passos entram por <see cref="StepEnergy"/>.</item>
/// </list>
/// </summary>
public static class ActiveEnergyCalculator
{
    public static ActiveEnergy Calculate(
        ResolvedDailyValue? recordedActiveEnergy,
        ResolvedDailyValue? steps,
        IReadOnlyList<EnergyActivity> activities,
        IReadOnlyList<EnergyWorkout> workouts,
        decimal? weightKg)
    {
        if (recordedActiveEnergy is { } recorded)
            return new ActiveEnergy(ActiveEnergyMethod.Recorded, recorded.Value, recorded.Source, recorded.Origin);
        if (activities.Count == 0 && workouts.Count == 0 && steps is null) return ActiveEnergy.NoData;

        var weight = weightKg is > 0 ? weightKg : null;
        var daySteps = steps?.Value ?? 0;
        var items = activities.Select(a => Item.From(a, weight)).Concat(workouts.Select(w => Item.From(w, weight))).ToList();

        // Varredura por trechos entre todos os inícios e fins: em cada trecho vale um único registro (registros sem
        // duração não têm horário para sobrepor e entram inteiros, se tiverem energia registrada).
        var timed = items.Where(i => i.Ticks > 0).ToList();
        var bounds = timed.SelectMany(i => new[] { i.Start, i.End }).Distinct().Order().ToList();
        for (var b = 0; b + 1 < bounds.Count; b++)
        {
            var (from, to) = (bounds[b], bounds[b + 1]);
            var covering = timed.Where(i => i.Start <= from && i.End >= to).ToList();
            if (covering.Count == 0) continue;
            var ticks = (to - from).Ticks;
            var best = covering.OrderBy(i => i.Rank).ThenBy(i => i.SourceRank).ThenByDescending(i => i.Ticks).ThenBy(i => i.Id).First();
            best.CountedTicks += ticks;
            if (!best.HasEnergy) continue;
            // Os passos deste trecho já estão no gasto do registro escolhido: saem da conta dos passos do dia
            // (pelo registro que tem mais passos no trecho, para a mesma caminhada vinda de duas fontes valer uma vez).
            var stepper = covering.Where(i => i.StepsPerHour > 0)
                .OrderByDescending(i => i.StepsPerHour).ThenBy(i => i.Rank).ThenBy(i => i.Id).FirstOrDefault();
            if (stepper is not null) stepper.StepTicks += ticks;
        }

        var excluded = Math.Round(items.Sum(i => i.ExcludedSteps()), 0, MidpointRounding.AwayFromZero);
        var stepsOutside = Math.Max(0, Math.Round(daySteps, 0, MidpointRounding.AwayFromZero) - excluded);
        var stepsKcal = weight is { } w ? StepEnergy.NetKcal(stepsOutside, w) : 0;
        var activitiesKcal = items.Where(i => !i.IsWorkout).Sum(i => i.Energy());
        var workoutsKcal = items.Where(i => i.IsWorkout).Sum(i => i.Energy());
        return new ActiveEnergy(
            ActiveEnergyMethod.Estimated,
            activitiesKcal + workoutsKcal + stepsKcal,
            ActivitiesKcal: activitiesKcal,
            WorkoutsKcal: workoutsKcal,
            StepsKcal: stepsKcal,
            StepsCounted: weight is null ? 0 : (int)stepsOutside,
            StepsExcluded: (int)Math.Min(daySteps, excluded),
            ItemsCounted: items.Count(i => i.HasEnergy && (i.CountedTicks > 0 || i.Ticks == 0)),
            ItemsOverlapped: items.Count(i => i.Ticks > 0 && i.CountedTicks == 0),
            ItemsWithoutEstimate: items.Count(i => !i.HasEnergy && (i.CountedTicks > 0 || i.Ticks == 0)),
            MissingWeight: weight is null && (items.Any(i => i.NeedsWeight) || daySteps > 0));
    }

    private sealed class Item
    {
        public Guid Id { get; private init; }
        public DateTime Start { get; private init; }
        public DateTime End { get; private init; }
        public long Ticks => (End - Start).Ticks;
        public bool IsWorkout { get; private init; }

        /// <summary>0 = energia registrada · 1 = treino do GymTrack · 2 = estimada pelo MET · 3 = sem estimativa.</summary>
        public int Rank { get; private init; }

        public int SourceRank { get; private init; }

        /// <summary>Energia registrada no próprio registro (medida pelo aparelho ou digitada).</summary>
        public decimal? RecordedKcal { get; private init; }

        /// <summary>Energia estimada por hora: (MET − 1) × peso (no treino, só a parte sem pausas).</summary>
        public decimal? NetKcalPerHour { get; private init; }

        public int? Steps { get; private init; }
        public bool IsOnFoot { get; private init; }
        public bool NeedsWeight { get; private init; }

        /// <summary>Tempo em que este registro foi o escolhido (o único que conta).</summary>
        public long CountedTicks { get; set; }

        /// <summary>Tempo em que os passos deste registro saíram da conta dos passos do dia.</summary>
        public long StepTicks { get; set; }

        public bool HasEnergy => RecordedKcal is not null || NetKcalPerHour is not null;

        /// <summary>Passos por hora: os registrados ou, numa atividade a pé sem contagem, o ritmo da estimativa dos passos.</summary>
        public decimal StepsPerHour =>
            Ticks == 0 ? 0
            : Steps is { } s ? s * (decimal)TimeSpan.TicksPerHour / Ticks
            : IsOnFoot ? StepEnergy.CadencePerMinute * 60m
            : 0;

        /// <summary>Energia na parte do tempo em que o registro contou (uma única divisão, sem acumular arredondamento).</summary>
        public decimal Energy() =>
            RecordedKcal is { } recorded ? (Ticks == 0 ? recorded : recorded * CountedTicks / Ticks)
            : NetKcalPerHour is { } perHour ? perHour * CountedTicks / TimeSpan.TicksPerHour
            : 0;

        public decimal ExcludedSteps() =>
            StepTicks == 0 ? 0
            : Steps is { } s ? s * (decimal)StepTicks / Ticks
            : IsOnFoot ? StepEnergy.CadencePerMinute * (decimal)StepTicks / TimeSpan.TicksPerMinute
            : 0;

        public static Item From(EnergyActivity a, decimal? weight)
        {
            var met = ActivityMet.For(a.Kind);
            return new Item
            {
                Id = a.Id,
                Start = a.StartedAt,
                End = a.EndedAt,
                Rank = a.ActiveEnergyKcal is not null ? 0 : met is not null ? 2 : 3,
                SourceRank = ActivitySourcePolicy.Rank(a.Source),
                RecordedKcal = a.ActiveEnergyKcal,
                NetKcalPerHour = a.ActiveEnergyKcal is null && met is not null && weight is { } kg ? ActivityMet.NetKcal(met.Met, kg, 1) : null,
                Steps = a.Steps,
                IsOnFoot = ActivityMet.IsOnFoot(a.Kind),
                NeedsWeight = a.ActiveEnergyKcal is null && met is not null
            };
        }

        public static Item From(EnergyWorkout w, decimal? weight)
        {
            var elapsed = (w.EndedAt - w.StartedAt).Ticks;
            // Pausas não contam: o gasto do treino vale só o tempo ativo, espalhado pelo horário do treino.
            var activeShare = elapsed > 0
                ? Math.Clamp((elapsed - w.PausedSeconds * TimeSpan.TicksPerSecond) / (decimal)elapsed, 0, 1)
                : 0;
            return new Item
            {
                Id = w.Id,
                Start = w.StartedAt,
                End = w.EndedAt,
                IsWorkout = true,
                Rank = 1,
                SourceRank = ActivitySourcePolicy.Rank(DataSource.Manual),
                NetKcalPerHour = weight is { } kg ? ActivityMet.NetKcal(ActivityMet.StrengthTraining.Met, kg, 1) * activeShare : null,
                NeedsWeight = true
            };
        }
    }
}

/// <summary>Entradas de um dia para o balanço energético.</summary>
public sealed record EnergyDayInput(
    DateOnly Date,
    DailyValue? Weight,
    decimal? HeightCm,
    int? AgeYears,
    BiologicalSex Sex,
    ResolvedDailyValue? RecordedActiveEnergy,
    ResolvedDailyValue? Steps,
    IReadOnlyList<EnergyActivity> Activities,
    IReadOnlyList<EnergyWorkout> Workouts,
    decimal? ConsumedKcal);

/// <summary>
/// Balanço de um dia: gasto total = metabolismo basal + energia ativa; saldo = consumido − gasto total.
/// Tudo é estimativa, exceto o que foi registrado. O GymTrack não importa "calorias totais" de plataformas de saúde,
/// só a energia ativa: assim o metabolismo basal nunca entra duas vezes.
/// </summary>
public sealed record EnergyDay(DateOnly Date, DailyValue? Weight, BasalMetabolicRate Basal, ActiveEnergy Active, decimal? ConsumedKcal)
{
    /// <summary>Gasto total estimado (sem o metabolismo basal não há total).</summary>
    public decimal? TotalKcal => Basal.Kcal is { } basal ? basal + Active.Kcal : null;

    /// <summary>Saldo: positivo = consumiu mais do que gastou. Só existe com consumo registrado e gasto total.</summary>
    public decimal? BalanceKcal => ConsumedKcal is { } consumed && TotalKcal is { } total ? consumed - total : null;
}

public static class EnergyBalanceCalculator
{
    public static EnergyDay Calculate(EnergyDayInput input)
    {
        var weight = input.Weight?.Value;
        var basal = BasalMetabolicRateCalculator.Estimate(weight, input.HeightCm, input.AgeYears, input.Sex);
        var active = ActiveEnergyCalculator.Calculate(input.RecordedActiveEnergy, input.Steps, input.Activities, input.Workouts, weight);
        return new EnergyDay(input.Date, input.Weight, basal, active, input.ConsumedKcal);
    }

    /// <summary>
    /// Peso usado num dia: o último registrado até o dia; sem nenhum antes, o primeiro depois (o mais próximo disponível).
    /// </summary>
    public static DailyValue? WeightOn(IReadOnlyList<DailyValue> dailyWeights, DateOnly date)
    {
        DailyValue? before = null;
        foreach (var value in dailyWeights)
        {
            if (value.Date > date) return before ?? value;
            before = value;
        }
        return before;
    }

    /// <summary>Média do gasto total nos dias em que ele pôde ser estimado (referência, nunca meta automática).</summary>
    public static (decimal? AverageKcal, int Days) AverageTotal(IEnumerable<EnergyDay> days)
    {
        var totals = days.Where(d => d.TotalKcal is not null && d.Active.Method != ActiveEnergyMethod.NoData)
            .Select(d => d.TotalKcal!.Value).ToList();
        return totals.Count == 0 ? (null, 0) : (totals.Sum() / totals.Count, totals.Count);
    }
}
