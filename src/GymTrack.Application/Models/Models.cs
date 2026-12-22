using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Models;

// ---------- Entradas ----------

public sealed record ExerciseInput(
    string Name,
    string? NameEn,
    int PrimaryMuscleGroupId,
    IReadOnlyList<int> SecondaryMuscleGroupIds,
    EquipmentType Equipment,
    ExerciseType Type,
    bool IsUnilateral,
    string? Description,
    string? Instructions,
    string? Notes,
    int? DefaultRestSeconds);

public sealed record ProgramInput(
    string Name,
    string? Description,
    TrainingGoal Goal,
    DateOnly? StartDate,
    DateOnly? EndDate,
    string? Notes);

public sealed record TemplateInput(string Name, string? Notes, WeekDays ScheduledDays);

/// <summary>
/// Dados do perfil. <paramref name="WeightUnit"/> nulo mantém a unidade atual (na criação: a do perfil que criou).
/// </summary>
public sealed record ProfileInput(
    string Name,
    DateOnly? BirthDate,
    BiologicalSex BiologicalSex,
    decimal? HeightCm,
    BodyGoal Goal,
    ExperienceLevel ExperienceLevel = ExperienceLevel.NotInformed,
    WeightUnit? WeightUnit = null);

/// <summary>Metas diárias do perfil (nulas = sem meta).</summary>
public sealed record DailyGoals(
    int? Steps = null,
    int? CaloriesKcal = null,
    int? ProteinG = null,
    int? CarbsG = null,
    int? FatG = null,
    int? FiberG = null,
    int? WaterMl = null)
{
    public bool IsEmpty => this == new DailyGoals();

    /// <summary>
    /// Metas digitadas: números inteiros (aceita "8.000"); campo vazio = sem meta. Lança
    /// <see cref="Common.ValidationException"/> com todos os campos inválidos (as faixas são conferidas ao salvar).
    /// </summary>
    public static DailyGoals Parse(string? steps, string? calories, string? protein, string? carbs, string? fat, string? fiber, string? water)
    {
        var errors = new List<string>();
        var goals = new DailyGoals(
            ParseOne(steps, DailyGoalLimits.Steps, errors),
            ParseOne(calories, DailyGoalLimits.Calories, errors),
            ParseOne(protein, DailyGoalLimits.Protein, errors),
            ParseOne(carbs, DailyGoalLimits.Carbs, errors),
            ParseOne(fat, DailyGoalLimits.Fat, errors),
            ParseOne(fiber, DailyGoalLimits.Fiber, errors),
            ParseOne(water, DailyGoalLimits.Water, errors));
        if (errors.Count > 0) throw new Common.ValidationException(errors);
        return goals;
    }

    private static int? ParseOne(string? text, GoalRange range, List<string> errors)
    {
        var digits = (text ?? "").Trim().Replace(".", "").Replace(" ", "");
        if (digits.Length == 0) return null;
        if (int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value))
            return value;
        errors.Add($"{range.Name}: digite só números.");
        return null;
    }

    public static DailyGoals From(ProfileSettings s) =>
        new(s.DailyStepGoal, s.DailyCalorieGoalKcal, s.DailyProteinGoalG, s.DailyCarbsGoalG, s.DailyFatGoalG, s.DailyFiberGoalG, s.DailyWaterGoalMl);

    public void ApplyTo(ProfileSettings s)
    {
        s.DailyStepGoal = Steps;
        s.DailyCalorieGoalKcal = CaloriesKcal;
        s.DailyProteinGoalG = ProteinG;
        s.DailyCarbsGoalG = CarbsG;
        s.DailyFatGoalG = FatG;
        s.DailyFiberGoalG = FiberG;
        s.DailyWaterGoalMl = WaterMl;
    }
}

/// <summary>Registro de peso digitado: data e hora locais, peso em kg e gordura corporal opcional.</summary>
/// <summary>Registro corporal digitado: peso (obrigatório), gordura, composição em kg e observações (opcionais).</summary>
public sealed record BodyEntryInput(
    DateOnly Date,
    TimeOnly Time,
    decimal? WeightKg,
    decimal? BodyFatPercent,
    string? Notes = null,
    decimal? LeanMassKg = null,
    decimal? FatMassKg = null,
    decimal? MuscleMassKg = null);

public sealed record SetUpdate(
    Guid SetId,
    int? Reps,
    decimal? WeightKg,
    int? DurationSeconds,
    decimal? DistanceMeters,
    decimal? Rpe,
    int? Rir,
    SetType SetType,
    string? Notes);

// ---------- Leituras ----------

public sealed record BackupInfo(
    int FormatVersion,
    string AppVersion,
    string SchemaVersion,
    DateTime CreatedAtUtc,
    int Programs,
    int Templates,
    int Sessions,
    int Sets,
    int Exercises,
    int MediaFiles,
    int BodyMeasurements,
    IReadOnlyList<string> ProfileNames,
    int MeasurementDays = 0,
    int ProgressPhotos = 0,
    int ActivityDays = 0,
    int ActivitySessions = 0,
    int FoodDays = 0,
    int CustomFoods = 0,
    int WaterDays = 0,
    int TrainingCycles = 0);

// ---------- Perfis ----------

public sealed record ProfileSummary(
    Guid Id,
    string Name,
    string Initials,
    string? PhotoPath,
    bool IsActive,
    bool IsSample,
    bool HasPin,
    DateTime? LastUsedAt);

/// <summary>Resumo individual do perfil ativo: dados pessoais, metas, corpo e treinos.</summary>
public sealed record ProfileOverview(
    ProfileSummary Profile,
    DateOnly? BirthDate,
    int? AgeYears,
    BiologicalSex BiologicalSex,
    decimal? HeightCm,
    BodyGoal Goal,
    ExperienceLevel ExperienceLevel,
    WeightUnit WeightUnit,
    DailyGoals Goals,
    DateTime CreatedAt,
    BodyEntry? FirstWeight,
    BodyEntry? LatestWeight,
    BodyEntry? LatestBodyFat,
    int BodyEntries,
    int MeasurementDays,
    int ProgressPhotos,
    int CompletedSessions,
    DateOnly? FirstSessionDate,
    DateOnly? LastSessionDate,
    int TotalDurationSeconds,
    decimal TotalVolumeKg,
    string? ActiveProgramName,
    int Programs,
    int CustomExercises)
{
    /// <summary>Variação do primeiro ao último peso (nula com menos de dois registros).</summary>
    public decimal? WeightChangeKg =>
        FirstWeight?.WeightKg is { } first && LatestWeight?.WeightKg is { } last && FirstWeight.Id != LatestWeight.Id ? last - first : null;
}

/// <summary>Dados de um perfil que a exclusão apagaria (mostrados na confirmação).</summary>
public sealed record ProfileDataCounts(int Programs, int Sessions, int CustomExercises, int BodyMeasurements, int MeasurementDays, int ProgressPhotos,
    int ActivityDays = 0, int ActivitySessions = 0, int FoodDays = 0, int CustomFoods = 0, int WaterDays = 0);

/// <summary>PIN definido: o código de recuperação aparece uma única vez e não fica guardado.</summary>
public sealed record PinSetupResult(string RecoveryCode);

/// <summary>Primeira tela ao abrir o app.</summary>
public enum ProfileStartStep
{
    /// <summary>Instalação nova: nenhum perfil ainda.</summary>
    CreateFirstProfile = 0,

    /// <summary>"Perguntar o perfil ao abrir" com mais de um perfil.</summary>
    ChooseProfile = 1,

    /// <summary>O último perfil usado tem PIN.</summary>
    Unlock = 2,

    /// <summary>Entra direto no último perfil usado.</summary>
    Ready = 3
}

public sealed record ProfileStart(ProfileStartStep Step, ProfileSummary? Profile);

/// <summary>Resultado de uma tentativa de PIN (ou de código de recuperação).</summary>
public sealed record PinAttemptResult(bool Success, TimeSpan? RetryAfter = null)
{
    public static readonly PinAttemptResult Ok = new(true);
}

public sealed record PerformedSetDto(
    int SetNumber,
    SetType SetType,
    decimal? WeightKg,
    int? Reps,
    int? DurationSeconds,
    decimal? DistanceMeters,
    bool IsCompleted,
    decimal? Rpe = null,
    int? Rir = null);

public sealed record LastPerformance(Guid SessionId, DateOnly Date, string SessionName, IReadOnlyList<PerformedSetDto> Sets)
{
    public IReadOnlyList<PerformedSet> ToPerformedSets() =>
        Sets.Select(s => new PerformedSet(s.SetType, s.WeightKg, s.Reps, s.DurationSeconds, s.DistanceMeters, s.IsCompleted, s.Rpe, s.Rir)).ToList();
}

// ---------- Substituição de exercício e aquecimento (Fase 6) ----------

/// <summary>Exercício que pode entrar no lugar de outro só neste treino, com os motivos da sugestão.</summary>
public sealed record SubstituteOption(Exercise Exercise, SubstituteReasons Reasons, int TimesUsedForTarget);

/// <summary>
/// Exercício a substituir, o planejado na ficha (quando o atual já é um substituto e o planejado não está em outro
/// ponto do treino) e as sugestões ordenadas. <see cref="InSession"/> são os exercícios que já estão no treino.
/// </summary>
public sealed record SubstituteOverview(
    Guid SessionExerciseId,
    string CurrentName,
    string OriginalName,
    bool IsSubstitute,
    int CompletedSets,
    int PendingSets,
    Exercise? Planned,
    IReadOnlyList<SubstituteOption> Suggestions,
    IReadOnlySet<Guid> InSession);

/// <summary>Série de aquecimento calculada, com a carga em kg.</summary>
public sealed record WarmupSetInput(decimal? WeightKg, int Reps);

public sealed record SessionDay(Guid SessionId, DateOnly Date, int Sets, decimal Volume, int DurationSeconds, IReadOnlyList<int> MuscleGroupIds);

public sealed record ExerciseUsage(Guid ExerciseId, string Name, ExerciseType Type, int MuscleGroupId, int SessionCount, DateOnly LastDate);

public sealed record ProgramSummary(
    Guid Id,
    string Name,
    string? Description,
    TrainingGoal Goal,
    ProgramStatus Status,
    DateOnly? StartDate,
    DateOnly? EndDate,
    int TemplateCount,
    int SessionCount,
    DateOnly? LastSessionDate,
    bool IsSample);

public sealed record SaveTemplateResult(VersioningDecision Decision, int VersionNumber);

public sealed record ExerciseBests(
    decimal? MaxWeight,
    decimal? MaxEstimatedOneRepMax,
    IReadOnlyDictionary<decimal, int> RepsAtWeight,
    int? MaxReps,
    int? MaxDuration)
{
    public static ExerciseBests Empty { get; } = new(null, null, new Dictionary<decimal, int>(), null, null);
}

public sealed record ExerciseContext(
    Guid SessionExerciseId,
    Guid ExerciseId,
    LastPerformance? Last,
    LoadSuggestion Suggestion,
    ExerciseBests Bests);

public sealed record RecordHighlight(
    Guid ExerciseId,
    string ExerciseName,
    ExerciseType ExerciseType,
    RecordType Type,
    decimal Value,
    decimal? WeightKg,
    int? Reps,
    decimal? PreviousValue,
    DateOnly Date);

public sealed record ComparisonSnapshot(Guid SessionId, DateOnly Date, decimal TotalVolumeKg, int TotalSets, int TotalReps, int? DurationSeconds);

public sealed record SessionSummaryResult(
    Guid SessionId,
    string Name,
    string? ProgramName,
    DateOnly Date,
    int DurationSeconds,
    decimal TotalVolumeKg,
    int TotalSets,
    int TotalReps,
    int ExerciseCount,
    IReadOnlyList<RecordHighlight> NewRecords,
    ComparisonSnapshot? Previous);

public sealed record SessionListItem(
    Guid Id,
    DateOnly Date,
    DateTime StartedAt,
    string Name,
    string? ProgramName,
    int? DurationSeconds,
    decimal TotalVolumeKg,
    int TotalSets,
    int ExerciseCount,
    IReadOnlyList<int> MuscleGroupIds,
    bool IsSample,
    Guid? TemplateId,
    Guid? LineageId,
    int? TemplateVersionNumber = null);

public enum Trend
{
    None = 0,
    Up = 1,
    Same = 2,
    Down = 3
}

public sealed record SetSnapshot(int SetNumber, SetType SetType, decimal? WeightKg, int? Reps, int? DurationSeconds, decimal? DistanceMeters);

public sealed record SetPair(int Index, SetSnapshot? Older, SetSnapshot? Newer, Trend Trend);

public sealed record ExerciseComparison(
    Guid ExerciseId,
    string Name,
    ExerciseType ExerciseType,
    IReadOnlyList<SetPair> Sets,
    decimal OlderVolume,
    decimal NewerVolume,
    Trend VolumeTrend);

public sealed record SessionComparison(SessionListItem Older, SessionListItem Newer, IReadOnlyList<ExerciseComparison> Exercises);

public enum ProgressRange
{
    Days7,
    Days30,
    Days90,
    Months6,
    Year1,
    All
}

public sealed record ExerciseProgress(
    Guid ExerciseId,
    string Name,
    ExerciseType Type,
    bool IsUnilateral,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<SessionPoint> Sessions,
    IReadOnlyList<PeriodValue> WeeklyVolume,
    IReadOnlyList<PeriodValue> MonthlyVolume,
    IReadOnlyList<PeriodValue> SessionsPerWeek,
    IReadOnlyList<PersonalRecord> Records);

public sealed record MuscleGroupShare(int MuscleGroupId, string Name, int Sets);

public sealed record OverviewProgress(
    DateOnly From,
    DateOnly To,
    int TotalSessions,
    decimal TotalVolumeKg,
    int TotalDurationSeconds,
    double AverageSessionsPerWeek,
    int CurrentStreakWeeks,
    int BestStreakWeeks,
    IReadOnlyList<PeriodValue> WeeklyVolume,
    IReadOnlyList<PeriodValue> MonthlyVolume,
    IReadOnlyList<PeriodValue> SessionsPerWeek,
    IReadOnlyList<PeriodValue> SessionsPerMonth,
    IReadOnlyList<HeatmapCell> Heatmap,
    IReadOnlyList<MuscleGroupShare> MuscleGroups);

// ---------- Corpo ----------

/// <summary>Medição corporal com data e hora locais (as colunas de composição trazem só o que foi informado).</summary>
public sealed record BodyEntry(
    Guid Id,
    DateOnly Date,
    TimeOnly Time,
    decimal? WeightKg,
    decimal? BodyFatPercent,
    DataSource Source,
    string? Origin,
    bool IsSample,
    string? Notes = null,
    decimal? LeanMassKg = null,
    decimal? FatMassKg = null,
    decimal? MuscleMassKg = null)
{
    /// <summary>Composição informada e a calculada a partir dela (marcada como calculada).</summary>
    public BodyCompositionResult Composition => BodyComposition.Resolve(WeightKg, BodyFatPercent, FatMassKg, LeanMassKg, MuscleMassKg);

    public bool HasComposition => BodyFatPercent is not null || LeanMassKg is not null || FatMassKg is not null || MuscleMassKg is not null;
}

/// <summary>Evolução › Corpo no período escolhido (as séries trazem o último valor de cada dia).</summary>
/// <param name="Analysis">Todo o histórico de peso: atual, inicial, média de 7 dias, variação semanal, tendência e janelas.</param>
/// <param name="TrendInRange">Pesos do período com a média móvel e a tendência de cada dia.</param>
/// <param name="Comparison">O período comparado com o anterior de mesma duração (nulo em "Tudo").</param>
/// <param name="LatestComposition">Registro mais recente com gordura ou composição corporal.</param>
public sealed record BodyProgress(
    DateOnly? From,
    DateOnly To,
    BodyEntry? LatestWeight,
    BodyEntry? LatestBodyFat,
    IReadOnlyList<DailyValue> Weights,
    IReadOnlyList<DailyValue> BodyFat,
    MetricSummary WeightSummary,
    int EntriesInRange,
    int TotalEntries,
    IReadOnlyList<BodyEntry> Recent,
    WeightAnalysis Analysis,
    IReadOnlyList<WeightTrendPoint> TrendInRange,
    PeriodComparison? Comparison,
    BodyEntry? LatestComposition)
{
    public bool HasAny => TotalEntries > 0;
}

// ---------- Medidas corporais ----------

/// <summary>Medida digitada para um local (nula = não medido nesse dia).</summary>
public sealed record CircumferenceInput(CircumferenceSite Site, decimal? ValueCm);

/// <summary>Valor de um local num dia, com a variação em relação à medida anterior do mesmo local.</summary>
public sealed record CircumferencePoint(DateOnly Date, decimal ValueCm, decimal? ChangeFromPrevious, DataSource Source, bool IsSample);

/// <summary>Situação de um local: última medida e variações em relação à anterior e à primeira.</summary>
public sealed record CircumferenceSiteSummary(
    CircumferenceSite Site,
    decimal? LatestCm,
    DateOnly? LatestDate,
    decimal? ChangeFromPrevious,
    decimal? ChangeFromFirst,
    DateOnly? FirstDate,
    int Count);

/// <summary>Um dia com medidas (um valor por local).</summary>
public sealed record CircumferenceDay(DateOnly Date, IReadOnlyDictionary<CircumferenceSite, decimal> Values, bool IsSample, bool HasImported);

/// <summary>Medidas do perfil: a situação de cada local e os dias com medidas (do mais recente ao mais antigo).</summary>
public sealed record CircumferenceOverview(IReadOnlyList<CircumferenceSiteSummary> Sites, IReadOnlyList<CircumferenceDay> Days)
{
    public bool HasAny => Days.Count > 0;
}

/// <summary>Um local nas duas datas comparadas.</summary>
public sealed record CircumferenceComparisonLine(CircumferenceSite Site, decimal? FirstCm, decimal? SecondCm)
{
    public decimal? Difference => FirstCm is { } first && SecondCm is { } second ? second - first : null;
}

public sealed record CircumferenceComparison(DateOnly First, DateOnly Second, IReadOnlyList<CircumferenceComparisonLine> Lines);

// ---------- Fotos de evolução ----------

public sealed record ProgressPhotoInput(DateOnly TakenOn, PhotoCategory Category, string? Notes);

/// <summary>Foto de evolução com o peso registrado no dia (ou até 7 dias antes), quando houver.</summary>
public sealed record ProgressPhotoItem(Guid Id, DateOnly TakenOn, PhotoCategory Category, string FilePath, string? Notes, decimal? WeightKg, DateOnly? WeightDate);

/// <summary>Duas fotos lado a lado: a mais antiga primeiro.</summary>
public sealed record PhotoComparison(ProgressPhotoItem Before, ProgressPhotoItem After)
{
    public int DaysBetween => After.TakenOn.DayNumber - Before.TakenOn.DayNumber;

    public decimal? WeightChangeKg => Before.WeightKg is { } before && After.WeightKg is { } after ? after - before : null;
}

public sealed record TemplateOverview(Guid Id, string Name, int ExerciseCount, int EstimatedMinutes, IReadOnlyList<int> MuscleGroupIds, WeekDays ScheduledDays);

public sealed record ProgramOverview(Guid Id, string Name, TrainingGoal Goal, DateOnly? StartDate, DateOnly? EndDate, IReadOnlyList<TemplateOverview> Templates);

public sealed record ActiveSessionInfo(Guid Id, string Name, DateTime StartedAt, SessionStatus Status, int CompletedSets);

public sealed record LoadTrend(Guid ExerciseId, string Name, decimal CurrentBestKg, decimal? PreviousBestKg, decimal? ChangePercent);

public sealed record DashboardData(
    bool HasAnyProgram,
    ProgramOverview? ActiveProgram,
    Guid? SuggestedTemplateId,
    ActiveSessionInfo? ActiveSession,
    SessionListItem? LastSession,
    int SessionsThisWeek,
    int SessionsThisMonth,
    int DurationThisMonthSeconds,
    int DurationAllTimeSeconds,
    decimal VolumeThisMonthKg,
    int CurrentStreakWeeks,
    IReadOnlyList<RecordHighlight> RecentRecords,
    IReadOnlyList<HeatmapCell> Heatmap,
    IReadOnlyList<LoadTrend> LoadTrends);

public sealed record NamedId(Guid Id, string Name, string? Detail = null);

public sealed record HistoryFilterOptions(
    IReadOnlyList<NamedId> Programs,
    IReadOnlyList<NamedId> Templates,
    IReadOnlyList<NamedId> Exercises,
    IReadOnlyList<MuscleGroup> MuscleGroups);
