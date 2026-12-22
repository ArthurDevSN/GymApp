using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Models;

/// <summary>
/// Relatório semanal, mensal ou anual do perfil ativo. Tudo é calculado na hora a partir do histórico (nada é gravado).
/// <see cref="Previous"/> é o trecho do período anterior usado nas comparações (veja <see cref="ReportPeriods.Previous"/>).
/// </summary>
public sealed record PeriodReport(
    ReportRange Range,
    ReportRange Previous,
    ReportRange PreviousFull,
    IReadOnlyList<ReportBucket> Buckets,
    bool CanGoBack,
    bool CanGoForward,
    string ProfileName,
    WeightUnit Unit,
    DateTime GeneratedAt,
    TrainingReport Training,
    RecordsReport Records,
    IReadOnlyList<StrengthChange> Strength,
    ActivityReport Activity,
    NutritionReport Nutrition,
    WaterReport Water,
    BodyReport Body)
{
    /// <summary>Algum registro no período (treino, atividade, alimentação, água ou corpo).</summary>
    public bool HasData =>
        Training.Current.Sessions > 0 || Activity.HasData || Nutrition.Current.DaysWithEntries > 0 || Water.Current.Days > 0 || Body.HasData;
}

/// <summary>Totais de treino de um trecho: sessões finalizadas, dias com treino, séries concluídas, volume e tempo.</summary>
public sealed record TrainingTotals(int Sessions, int TrainingDays, int Sets, decimal VolumeKg, int DurationSeconds)
{
    public static readonly TrainingTotals Empty = new(0, 0, 0, 0, 0);

    public int? AverageDurationSeconds => Sessions == 0 ? null : DurationSeconds / Sessions;
}

/// <summary>Treinos de uma parte do período (nulo quando a parte ainda não chegou).</summary>
public sealed record BucketTraining(ReportBucket Bucket, int? Sessions, decimal? VolumeKg);

public sealed record MuscleGroupSets(int MuscleGroupId, int Sets);

/// <summary>
/// Treino do período. <see cref="WeeksWithTraining"/>, <see cref="Weeks"/> e <see cref="SessionsPerWeek"/> são nulos no
/// relatório semanal (lá a frequência é a quantidade de dias com treino).
/// </summary>
public sealed record TrainingReport(
    TrainingTotals Current,
    TrainingTotals Previous,
    int? WeeksWithTraining,
    int? Weeks,
    decimal? SessionsPerWeek,
    decimal? PreviousSessionsPerWeek,
    IReadOnlyList<BucketTraining> PerBucket,
    IReadOnlyList<MuscleGroupSets> MuscleGroups);

/// <summary>Recorde superado no período (a primeira marca de um exercício não conta como recorde).</summary>
public sealed record ReportRecord(
    Guid ExerciseId,
    string ExerciseName,
    ExerciseType ExerciseType,
    RecordType Type,
    decimal Value,
    decimal? WeightKg,
    int? Reps,
    decimal? PreviousValue,
    DateOnly Date);

/// <summary>Recordes superados no período: todos (<see cref="All"/>) e a quantidade no trecho anterior.</summary>
public sealed record RecordsReport(IReadOnlyList<ReportRecord> All, int PreviousCount)
{
    public const int ShownCount = 8;

    public int Count => All.Count;

    /// <summary>Os principais, para a tela e o PDF (a lista inteira vai para o CSV).</summary>
    public IReadOnlyList<ReportRecord> Highlights => All.Take(ShownCount).ToList();
}

/// <summary>
/// Melhor 1RM estimado (Epley) de um exercício no período e no período anterior inteiro. É estimativa, não medida:
/// séries de aquecimento e com mais de <see cref="OneRepMaxCalculator.MaxRepsForEstimate"/> repetições ficam de fora.
/// </summary>
public sealed record StrengthChange(Guid ExerciseId, string ExerciseName, int Sets, decimal Best, decimal? PreviousBest)
{
    public const int MaxExercises = 6;

    public decimal? Change => PreviousBest is { } previous ? Best - previous : null;

    public decimal? ChangePercent => PreviousBest is { } previous && previous > 0 ? Math.Round((Best - previous) / previous * 100, 1) : null;
}

/// <summary>Atividade diária do período e do trecho anterior (uma fonte por dia e métrica, como no resto do app).</summary>
public sealed record ActivityReport(
    DailyMetricSummary Steps,
    DailyMetricSummary PreviousSteps,
    DailyMetricSummary Distance,
    DailyMetricSummary PreviousDistance,
    DailyMetricSummary ActiveEnergy,
    DailyMetricSummary PreviousActiveEnergy,
    int? StepGoal)
{
    public bool HasData => Steps.DaysWithData > 0 || Distance.DaysWithData > 0 || ActiveEnergy.DaysWithData > 0;
}

/// <summary>Diário alimentar do período e do trecho anterior (médias só dos dias registrados).</summary>
public sealed record NutritionReport(NutritionHistory Current, NutritionHistory Previous);

/// <summary>Água de um trecho: dias com registro, média desses dias e dias em que a meta foi atingida (sem meta, nulo).</summary>
public sealed record WaterTotals(int Days, decimal? AverageMl, int? DaysGoalReached)
{
    public static readonly WaterTotals Empty = new(0, null, null);
}

public sealed record WaterReport(WaterTotals Current, WaterTotals Previous, int? GoalMl);

public sealed record DatedValue(DateOnly Date, decimal Value);

/// <summary>Medida de um local: a última do período e a de referência (a última antes do período ou, sem ela, a primeira do período).</summary>
public sealed record MeasurementChange(CircumferenceSite Site, DatedValue Last, DatedValue? Reference)
{
    public decimal? Change => Reference is { } r ? Last.Value - r.Value : null;
}

/// <summary>
/// Corpo no período: pesagens (o último peso de cada dia), a tendência do peso no início e no fim (média móvel
/// exponencial, como em Evolução › Corpo), o percentual de gordura informado e as medidas.
/// </summary>
public sealed record BodyReport(
    int Weighings,
    DatedValue? FirstWeight,
    DatedValue? LastWeight,
    decimal? TrendAtStart,
    decimal? TrendAtEnd,
    DatedValue? FirstBodyFat,
    DatedValue? LastBodyFat,
    IReadOnlyList<MeasurementChange> Measurements)
{
    public bool HasData => Weighings > 0 || LastBodyFat is not null || Measurements.Count > 0;

    /// <summary>
    /// Variação da tendência do peso no período. <see cref="TrendAtStart"/> só existe com uma pesagem antes do período
    /// ou com duas no período: uma pesagem sozinha não mostra variação (vazio não é zero).
    /// </summary>
    public decimal? TrendChange => TrendAtStart is { } start && TrendAtEnd is { } end ? end - start : null;
}

// ---------- Documento (tela, PDF e CSV usam o mesmo conteúdo) ----------

public enum ReportSectionKind
{
    Training = 1,
    MuscleGroups,
    Records,
    Strength,
    Activity,
    Nutrition,
    Water,
    Body,
    Goals
}

/// <summary>
/// Linha de uma seção: o texto exibido (<see cref="Value"/> e a comparação) e os números para o CSV (nulo = vazio),
/// sempre em kg, km, ml, minutos etc., como diz <see cref="Unit"/>.
/// </summary>
public sealed record ReportLine(string Label, string Value, string? Comparison = null, decimal? Number = null, decimal? PreviousNumber = null, string Unit = "")
{
    /// <summary>Texto único para leitores de tela.</summary>
    public string Description => Comparison is null ? $"{Label}: {Value}" : $"{Label}: {Value}. {Comparison}";
}

/// <summary>Barra de um gráfico (nula quando a parte do período ainda não chegou).</summary>
public sealed record ReportBar(string Label, string LongLabel, decimal? Value, string ValueText);

public sealed record ReportChart(string Title, string Unit, IReadOnlyList<ReportBar> Bars)
{
    public decimal Max => Bars.Count == 0 ? 0 : Bars.Max(b => b.Value ?? 0);

    /// <summary>Os valores em texto, para leitores de tela e para quem não vê o gráfico.</summary>
    public string Description => $"{Title}: " + string.Join("; ", Bars.Select(b => $"{b.LongLabel}, {b.ValueText}"));
}

public sealed record ReportSection(ReportSectionKind Kind, string Title, string? Note, IReadOnlyList<ReportLine> Lines, string? Empty, ReportChart? Chart = null)
{
    public bool IsEmpty => Lines.Count == 0;
}

public sealed record ReportDocument(
    string Title,
    string Dates,
    string? Partial,
    string Comparison,
    string ProfileName,
    string Generated,
    IReadOnlyList<ReportSection> Sections);
