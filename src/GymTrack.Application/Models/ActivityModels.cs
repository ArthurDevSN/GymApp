using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Models;

// ---------- Atividade diária ----------

/// <summary>Valor escolhido de uma métrica num dia, com a fonte e quantas fontes tinham valor.</summary>
public sealed record ActivityValue(DailyMetric Metric, decimal Value, DataSource Source, string? Origin, int SourceCount);

/// <summary>Um dia de atividade: o valor usado de cada métrica (no máximo um por métrica).</summary>
public sealed record ActivityDay(DateOnly Date, IReadOnlyList<ActivityValue> Values, bool IsSample)
{
    public ActivityValue? Get(DailyMetric metric) => Values.FirstOrDefault(v => v.Metric == metric);
}

/// <summary>Ponto da série diária de uma métrica (dias sem valor ficam de fora).</summary>
public sealed record ActivityPoint(DateOnly Date, decimal Value);

/// <summary>Evolução › Atividade: hoje, médias, séries dos últimos dias, dias recentes e atividades físicas.</summary>
public sealed record ActivityOverview(
    DateOnly From,
    DateOnly Today,
    ActivityDay? TodayValues,
    int? StepGoal,
    IReadOnlyList<ActivityPoint> Steps,
    IReadOnlyList<ActivityPoint> ActiveEnergy,
    DailyMetricSummary Steps7,
    DailyMetricSummary Steps30,
    DailyMetricSummary Distance30,
    DailyMetricSummary ActiveEnergy30,
    DailyMetricSummary RestingHeartRate30,
    IReadOnlyList<ActivityDay> RecentDays,
    IReadOnlyList<ActivitySessionItem> RecentSessions,
    int TotalDays,
    int TotalSessions)
{
    public bool HasData => TotalDays > 0 || TotalSessions > 0;
}

/// <summary>Valor de uma fonte num dia (tela do dia: o que cada fonte trouxe e qual vale).</summary>
public sealed record ActivitySourceValue(DailyMetric Metric, DataSource Source, decimal Value, string? Origin, bool IsUsed, bool IsSample);

/// <summary>Tela de um dia: valores digitados (editáveis) e os das outras fontes.</summary>
public sealed record ActivityDayDetail(DateOnly Date, IReadOnlyList<ActivitySourceValue> Values, IReadOnlyList<ActivitySessionItem> Sessions)
{
    public decimal? Manual(DailyMetric metric) =>
        Values.FirstOrDefault(v => v.Metric == metric && v.Source == DataSource.Manual)?.Value;
}

/// <summary>Valores digitados de um dia; nulo apaga o valor digitado daquela métrica (volta a valer o das outras fontes).</summary>
public sealed record ActivityDayInput(
    DateOnly Date,
    int? Steps,
    decimal? DistanceKm,
    decimal? ActiveEnergyKcal,
    int? RestingHeartRate,
    int? AverageHeartRate);

/// <summary>Atividade física na lista (com a sinalização de horário coincidente com um treino do GymTrack).</summary>
public sealed record ActivitySessionItem(
    Guid Id,
    DateOnly Date,
    DateTime StartedAt,
    DateTime EndedAt,
    ActivityKind Kind,
    string? Title,
    decimal? DistanceMeters,
    decimal? ActiveEnergyKcal,
    int? Steps,
    int? AverageHeartRate,
    string? Notes,
    DataSource Source,
    string? Origin,
    bool IsSample,
    string? OverlappingWorkout)
{
    public TimeSpan Duration => EndedAt - StartedAt;
    public bool IsEditable => Source == DataSource.Manual;
}

/// <summary>Atividade física digitada.</summary>
public sealed record ActivitySessionInput(
    ActivityKind Kind,
    DateOnly Date,
    TimeOnly StartTime,
    int DurationMinutes,
    string? Title,
    decimal? DistanceKm,
    decimal? ActiveEnergyKcal,
    int? Steps,
    int? AverageHeartRate,
    string? Notes);

// ---------- Importação ----------

/// <summary>Resultado de uma importação (arquivo ou plataforma de saúde).</summary>
public sealed record ImportResult(
    ImportStatus Status,
    int Added,
    int Updated,
    int Removed,
    int Skipped,
    DateOnly? From,
    DateOnly? To,
    IReadOnlyList<string> Issues)
{
    public bool HasChanges => Added + Updated + Removed > 0;
}

/// <summary>Linha do registro de importações.</summary>
public sealed record ImportLogItem(
    Guid Id,
    DataSource Source,
    ImportKind Kind,
    ImportStatus Status,
    DateTime StartedAt,
    DateOnly? From,
    DateOnly? To,
    int Added,
    int Updated,
    int Removed,
    int Skipped,
    string? Origin,
    string? Message);

// ---------- Plataformas de saúde ----------

/// <summary>Situação da plataforma de saúde neste aparelho.</summary>
public sealed record HealthPlatformStatus(bool IsAvailable, string? UnavailableReason);

/// <summary>Situação da ligação do perfil ativo com a plataforma deste aparelho.</summary>
public enum HealthLinkState
{
    /// <summary>A plataforma não existe ou não pode ser usada neste aparelho.</summary>
    Unavailable = 0,

    /// <summary>Disponível e sem ligação com este perfil.</summary>
    NotConnected = 1,

    /// <summary>Ligada a este perfil neste aparelho.</summary>
    Connected = 2,

    /// <summary>O perfil foi ligado em outro aparelho (backup restaurado): aqui, ainda não.</summary>
    ConnectedElsewhere = 3,

    /// <summary>Outro perfil está ligado à plataforma neste aparelho.</summary>
    OtherProfile = 4
}

/// <summary>Tela de integrações: plataforma, ligação, permissões, histórico e importações recentes.</summary>
public sealed record HealthIntegrationStatus(
    DataSource Provider,
    string ProviderName,
    HealthLinkState State,
    string? UnavailableReason,
    string? OtherProfileName,
    HealthDataCategory SupportedCategories,
    HealthDataCategory EnabledCategories,
    HealthDataCategory GrantedCategories,
    bool SupportsHistoryAccess,
    bool HasHistoryAccess,
    DateTime? ConnectedAt,
    DateTime? LastSyncAt,
    DateTime? LastSuccessAt,
    DateOnly? HistoryFrom,
    IReadOnlyList<ImportLogItem> RecentImports,
    ImportedDataCounts Imported)
{
    /// <summary>Categorias escolhidas cuja permissão foi retirada no sistema.</summary>
    public HealthDataCategory RevokedCategories => EnabledCategories & ~GrantedCategories;
}

/// <summary>Quantos dados do perfil vieram de cada origem importada (para "apagar dados importados").</summary>
public sealed record ImportedDataCounts(int PlatformDays, int PlatformSessions, int PlatformBodyRecords, int FileDays);

// ---------- Leituras da plataforma (contrato com IHealthDataProvider) ----------

/// <summary>Total de um dia já deduplicado pela plataforma entre os apps de origem.</summary>
public sealed record HealthDailyTotal(DateOnly Date, DailyMetric Metric, decimal Value, string? Origin);

/// <summary>Sessão de exercício registrada na plataforma.</summary>
public sealed record HealthExerciseRecord(
    string ExternalId,
    DateTime StartUtc,
    DateTime EndUtc,
    DateOnly Date,
    ActivityKind Kind,
    string? Title,
    string? Notes,
    decimal? DistanceMeters,
    decimal? ActiveEnergyKcal,
    string? Origin);

public enum HealthBodyMetric
{
    Weight = 1,
    BodyFat = 2,
    LeanMass = 3
}

/// <summary>Medição corporal registrada na plataforma (um registro por métrica).</summary>
public sealed record HealthBodyRecord(string ExternalId, DateTime MeasuredAtUtc, DateOnly Date, HealthBodyMetric Metric, decimal Value, string? Origin);

/// <summary>Andamento de uma importação longa (histórico).</summary>
public sealed record HealthImportProgress(DateOnly From, DateOnly To, int Done, int Total);
