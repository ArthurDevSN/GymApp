using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Entities;

/// <summary>
/// Medida corporal (perímetro) de um perfil num dia: uma linha por local, para que cada medida tenha histórico próprio
/// (a cintura pode ser medida toda semana e o braço só uma vez por mês).
/// </summary>
public sealed class BodyCircumference : Entity, IProfileOwned
{
    public const decimal MinCm = 10;
    public const decimal MaxCm = 300;

    public Guid ProfileId { get; set; }

    /// <summary>Dia da medida (horário local de quem registrou).</summary>
    public DateOnly MeasuredOn { get; set; }

    public CircumferenceSite Site { get; set; }

    /// <summary>Perímetro em cm (1 casa decimal).</summary>
    public decimal ValueCm { get; set; }

    public DataSource Source { get; set; } = DataSource.Manual;

    /// <summary>Identificador do registro na origem (importações): reimportar não duplica.</summary>
    public string? ExternalId { get; set; }

    /// <summary>Nome legível de onde o registro veio, quando importado.</summary>
    public string? Origin { get; set; }

    /// <summary>Criado pelos dados de exemplo: removível.</summary>
    public bool IsSample { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// Foto de evolução do perfil. O arquivo fica na mídia do usuário (<see cref="FilePath"/>, relativo à pasta de mídia),
/// entra no backup e é apagado com o perfil.
/// </summary>
public sealed class ProgressPhoto : Entity, IProfileOwned
{
    public const int NotesMaxLength = 500;
    public const int FilePathMaxLength = 400;

    public Guid ProfileId { get; set; }

    /// <summary>Dia em que a foto foi tirada (informado por quem importou).</summary>
    public DateOnly TakenOn { get; set; }

    public PhotoCategory Category { get; set; }

    /// <summary>Caminho relativo na mídia do usuário (<c>user/…</c>).</summary>
    public string FilePath { get; set; } = "";

    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
