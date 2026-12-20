using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Entities;

/// <summary>
/// Medição corporal de um perfil num momento: peso, gordura corporal ou os dois. Registros digitados e, nas próximas
/// etapas, importados (arquivo ou plataforma de saúde), sempre com a origem identificada.
/// </summary>
/// <remarks>
/// Uma linha por medição, com uma coluna por métrica: o registro manual guarda peso e gordura juntos; uma importação
/// que traz cada métrica num registro próprio gera uma linha por registro, cada uma com o seu <see cref="ExternalId"/>.
/// </remarks>
public sealed class BodyMeasurement : Entity, IProfileOwned
{
    public const int ExternalIdMaxLength = 200;
    public const int OriginMaxLength = 120;

    public Guid ProfileId { get; set; }

    /// <summary>Momento da medição (UTC).</summary>
    public DateTime MeasuredAt { get; set; }

    /// <summary>Dia da medição no horário local de quem registrou (como <see cref="WorkoutSession.SessionDate"/>).</summary>
    public DateOnly MeasuredOn { get; set; }

    /// <summary>Peso em kg (a conversão para lb é só na exibição).</summary>
    public decimal? WeightKg { get; set; }

    /// <summary>Gordura corporal em %.</summary>
    public decimal? BodyFatPercent { get; set; }

    public DataSource Source { get; set; } = DataSource.Manual;

    /// <summary>Identificador do registro na origem (importações): reimportar não duplica.</summary>
    public string? ExternalId { get; set; }

    /// <summary>Nome legível de onde o registro veio (app de origem ou arquivo), quando importado.</summary>
    public string? Origin { get; set; }

    /// <summary>Criado pelos dados de exemplo: removível.</summary>
    public bool IsSample { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
