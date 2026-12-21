using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Entities;

/// <summary>
/// Medição corporal de um perfil num momento: peso, gordura corporal, composição corporal ou parte delas. Registros
/// digitados e importados (arquivo ou plataforma de saúde), sempre com a origem identificada.
/// </summary>
/// <remarks>
/// Uma linha por medição, com uma coluna por métrica: o registro manual guarda tudo junto; uma importação que traz cada
/// métrica num registro próprio gera uma linha por registro, cada uma com o seu <see cref="ExternalId"/>.
/// As colunas guardam só o que foi informado ou importado; valores derivados (massa de gordura a partir do peso e da
/// gordura, por exemplo) são calculados na exibição e marcados como calculados (<c>BodyComposition</c>).
/// </remarks>
public sealed class BodyMeasurement : Entity, IProfileOwned
{
    public const int ExternalIdMaxLength = 200;
    public const int OriginMaxLength = 120;
    public const int NotesMaxLength = 500;

    public Guid ProfileId { get; set; }

    /// <summary>Momento da medição (UTC).</summary>
    public DateTime MeasuredAt { get; set; }

    /// <summary>Dia da medição no horário local de quem registrou (como <see cref="WorkoutSession.SessionDate"/>).</summary>
    public DateOnly MeasuredOn { get; set; }

    /// <summary>Peso em kg (a conversão para lb é só na exibição).</summary>
    public decimal? WeightKg { get; set; }

    /// <summary>Gordura corporal em %.</summary>
    public decimal? BodyFatPercent { get; set; }

    /// <summary>Massa magra (livre de gordura) em kg, como informada ou importada.</summary>
    public decimal? LeanMassKg { get; set; }

    /// <summary>Massa de gordura em kg, como informada ou importada.</summary>
    public decimal? FatMassKg { get; set; }

    /// <summary>Massa muscular em kg, como informada ou importada (não é derivável das demais).</summary>
    public decimal? MuscleMassKg { get; set; }

    /// <summary>Observações do registro (ex.: "em jejum", "após o treino").</summary>
    public string? Notes { get; set; }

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
