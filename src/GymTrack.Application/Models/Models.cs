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

public sealed record ProfileInput(
    string Name,
    DateOnly? BirthDate,
    BiologicalSex BiologicalSex,
    decimal? HeightCm,
    BodyGoal Goal);

/// <summary>Registro de peso digitado: data e hora locais, peso em kg e gordura corporal opcional.</summary>
public sealed record BodyEntryInput(DateOnly Date, TimeOnly Time, decimal? WeightKg, decimal? BodyFatPercent);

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
    IReadOnlyList<string> ProfileNames);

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

/// <summary>Dados de um perfil que a exclusão apagaria (mostrados na confirmação).</summary>
public sealed record ProfileDataCounts(int Programs, int Sessions, int CustomExercises, int BodyMeasurements);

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
    bool IsCompleted);

public sealed record LastPerformance(Guid SessionId, DateOnly Date, string SessionName, IReadOnlyList<PerformedSetDto> Sets)
{
    public IReadOnlyList<PerformedSet> ToPerformedSets() =>
        Sets.Select(s => new PerformedSet(s.SetType, s.WeightKg, s.Reps, s.DurationSeconds, s.DistanceMeters, s.IsCompleted)).ToList();
}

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

/// <summary>Medição de peso/gordura com data e hora locais.</summary>
public sealed record BodyEntry(
    Guid Id,
    DateOnly Date,
    TimeOnly Time,
    decimal? WeightKg,
    decimal? BodyFatPercent,
    DataSource Source,
    string? Origin,
    bool IsSample);

/// <summary>Evolução › Corpo no período escolhido (as séries trazem o último valor de cada dia).</summary>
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
    IReadOnlyList<BodyEntry> Recent)
{
    public bool HasAny => TotalEntries > 0;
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
