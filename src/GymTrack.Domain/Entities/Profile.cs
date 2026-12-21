using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Entities;

/// <summary>
/// Dado pessoal: pertence a um único perfil. O banco filtra estas tabelas pelo perfil ativo, preenche o
/// <see cref="ProfileId"/> nas inclusões e recusa gravar em outro perfil (veja ARCHITECTURE.md).
/// </summary>
public interface IProfileOwned
{
    Guid ProfileId { get; set; }
}

/// <summary>Pessoa que usa o app no aparelho. Cada perfil tem os próprios treinos, recordes e configurações.</summary>
public sealed class Profile : Entity
{
    public const int NameMaxLength = 40;

    public string Name { get; set; } = "";

    /// <summary>Foto do perfil, relativa à pasta de mídia (ex.: "user/profile-abc.jpg").</summary>
    public string? PhotoPath { get; set; }

    public DateOnly? BirthDate { get; set; }
    public BiologicalSex BiologicalSex { get; set; } = BiologicalSex.NotInformed;
    public decimal? HeightCm { get; set; }
    public BodyGoal Goal { get; set; } = BodyGoal.NotInformed;
    public ExperienceLevel ExperienceLevel { get; set; } = ExperienceLevel.NotInformed;

    /// <summary>Hash do PIN com sal (nulo = sem PIN). Protege as telas do perfil, não o arquivo do banco.</summary>
    public string? PinHash { get; set; }

    /// <summary>Hash do código de recuperação do PIN, mostrado uma única vez ao definir o PIN.</summary>
    public string? RecoveryCodeHash { get; set; }

    /// <summary>Perfil criado pelos dados de exemplo: removível por inteiro.</summary>
    public bool IsSample { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }

    public bool HasPin => PinHash is not null;

    /// <summary>Idade completa na data (nula sem data de nascimento).</summary>
    public int? AgeOn(DateOnly date) => BirthDate is { } birth ? YearsBetween(birth, date) : null;

    public static int YearsBetween(DateOnly birth, DateOnly on)
    {
        var years = on.Year - birth.Year;
        if (on < birth.AddYears(years)) years--;
        return Math.Max(0, years);
    }

    /// <summary>Até duas iniciais do nome, para o avatar sem foto.</summary>
    public string Initials => InitialsOf(Name);

    public static string InitialsOf(string? name)
    {
        var parts = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => char.IsLetterOrDigit(p[0]))
            .ToList();
        return parts.Count switch
        {
            0 => "?",
            1 => parts[0][..1].ToUpperInvariant(),
            _ => string.Concat(parts[0][..1], parts[^1][..1]).ToUpperInvariant()
        };
    }
}

/// <summary>
/// Camada pessoal de um exercício da biblioteca compartilhada (ou de um exercício personalizado):
/// favorito, observações, descanso padrão, arquivamento e imagem escolhida pelo perfil.
/// </summary>
public sealed class ProfileExerciseState : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }
    public Guid ExerciseId { get; set; }
    public bool IsFavorite { get; set; }
    public string? Notes { get; set; }
    public int? DefaultRestSeconds { get; set; }

    /// <summary>Oculto da lista do perfil (exclusão lógica). Na biblioteca, vale só para este perfil.</summary>
    public bool IsArchived { get; set; }

    /// <summary>Imagem escolhida pelo perfil (normalmente importada por ele); nula = imagem padrão do exercício.</summary>
    public Guid? PreferredMediaId { get; set; }

    public DateTime UpdatedAt { get; set; }

    /// <summary>Sem nenhuma informação pessoal: pode ser removido sem perda.</summary>
    public bool IsEmpty => !IsFavorite && Notes is null && DefaultRestSeconds is null && !IsArchived && PreferredMediaId is null;
}
