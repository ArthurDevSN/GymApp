using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Entities;

/// <summary>
/// Total de uma métrica de atividade num dia, vindo de uma fonte (digitado, arquivo ou plataforma de saúde).
/// Uma linha por dia, métrica e fonte: fontes diferentes nunca são somadas; a exibição usa a de maior prioridade
/// (<see cref="Services.ActivitySourcePolicy"/>), e as demais continuam guardadas, com a origem.
/// </summary>
public sealed class DailyHealthValue : Entity, IProfileOwned
{
    public const int OriginMaxLength = 120;

    public Guid ProfileId { get; set; }

    /// <summary>Dia (horário local de quem registrou ou do aparelho que mediu).</summary>
    public DateOnly Date { get; set; }

    public DailyMetric Metric { get; set; }

    public DataSource Source { get; set; } = DataSource.Manual;

    /// <summary>Valor na unidade da métrica (passos, metros, kcal ou bpm; veja <see cref="DailyMetric"/>).</summary>
    public decimal Value { get; set; }

    /// <summary>Nome legível de onde o valor veio (apps de origem ou arquivo), quando importado.</summary>
    public string? Origin { get; set; }

    /// <summary>Criado pelos dados de exemplo: removível.</summary>
    public bool IsSample { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// Atividade física com início e fim (caminhada, corrida, bicicleta…), digitada ou importada. O treino de musculação
/// do GymTrack fica em <see cref="WorkoutSession"/>; uma atividade importada que coincide com ele é só sinalizada.
/// </summary>
public sealed class ActivitySession : Entity, IProfileOwned
{
    public const int TitleMaxLength = 120;
    public const int NotesMaxLength = 500;
    public const int ExternalIdMaxLength = 200;
    public const int OriginMaxLength = 120;

    public Guid ProfileId { get; set; }

    /// <summary>Início (UTC).</summary>
    public DateTime StartedAt { get; set; }

    /// <summary>Fim (UTC).</summary>
    public DateTime EndedAt { get; set; }

    /// <summary>Dia do início no horário local.</summary>
    public DateOnly Date { get; set; }

    public ActivityKind Kind { get; set; }

    public string? Title { get; set; }

    /// <summary>Distância em metros, quando medida ou informada.</summary>
    public decimal? DistanceMeters { get; set; }

    /// <summary>Energia ativa em kcal, quando medida ou informada.</summary>
    public decimal? ActiveEnergyKcal { get; set; }

    public int? Steps { get; set; }

    /// <summary>Frequência cardíaca média em bpm, quando medida.</summary>
    public int? AverageHeartRate { get; set; }

    public string? Notes { get; set; }

    public DataSource Source { get; set; } = DataSource.Manual;

    /// <summary>Identificador do registro na origem (importações): reimportar não duplica.</summary>
    public string? ExternalId { get; set; }

    /// <summary>Nome legível de onde o registro veio, quando importado.</summary>
    public string? Origin { get; set; }

    /// <summary>Criado pelos dados de exemplo: removível.</summary>
    public bool IsSample { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public TimeSpan Duration => EndedAt - StartedAt;
}

/// <summary>Registro de uma importação (arquivo ou plataforma de saúde): o que entrou, o que mudou e o que falhou.</summary>
public sealed class ImportBatch : Entity, IProfileOwned
{
    public const int OriginMaxLength = 120;
    public const int MessageMaxLength = 500;

    /// <summary>Registros mantidos por perfil; os mais antigos saem a cada nova importação.</summary>
    public const int KeepPerProfile = 100;

    public Guid ProfileId { get; set; }
    public DataSource Source { get; set; }
    public ImportKind Kind { get; set; }
    public ImportStatus Status { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime FinishedAt { get; set; }

    /// <summary>Período coberto (dias locais, inclusivos), quando se aplica.</summary>
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }

    public int Added { get; set; }
    public int Updated { get; set; }
    public int Removed { get; set; }

    /// <summary>Linhas ou registros ignorados (inválidos, fora das faixas aceitas ou repetidos).</summary>
    public int Skipped { get; set; }

    /// <summary>Arquivo ou plataforma de origem.</summary>
    public string? Origin { get; set; }

    public string? Message { get; set; }
}

/// <summary>
/// Ligação de um perfil com uma plataforma de saúde deste aparelho. As permissões são do sistema; aqui ficam as
/// categorias escolhidas e o estado da sincronização. A ligação vale só no aparelho que a criou
/// (<see cref="DeviceInstallationId"/>): restaurada em outro aparelho, fica inativa até ser refeita.
/// </summary>
public sealed class HealthConnection : Entity, IProfileOwned
{
    public const int DeviceIdMaxLength = 64;

    public Guid ProfileId { get; set; }

    /// <summary>Plataforma (<see cref="DataSource.HealthConnect"/> ou <see cref="DataSource.HealthKit"/>).</summary>
    public DataSource Provider { get; set; }

    /// <summary>Identificador desta instalação do app (gerado no aparelho; não identifica a pessoa).</summary>
    public string DeviceInstallationId { get; set; } = "";

    /// <summary>Categorias escolhidas para importar.</summary>
    public HealthDataCategory Categories { get; set; }

    public DateTime ConnectedAt { get; set; }

    /// <summary>Última tentativa de sincronização (com ou sem sucesso): respeita o intervalo mínimo entre leituras.</summary>
    public DateTime? LastSyncAt { get; set; }

    /// <summary>Última sincronização que leu a plataforma: a próxima recupera os dias desde ela.</summary>
    public DateTime? LastSuccessAt { get; set; }

    /// <summary>Início do histórico já importado (dia mais antigo pedido em "Importar histórico").</summary>
    public DateOnly? HistoryFrom { get; set; }

    public DateTime? HistoryImportedAt { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
