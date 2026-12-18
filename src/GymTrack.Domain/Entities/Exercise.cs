using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Entities;

public sealed class MuscleGroup
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }

    /// <summary>Grupos musculares padrão (IDs estáveis, usados em snapshots do histórico).</summary>
    public static IReadOnlyList<MuscleGroup> Defaults { get; } =
    [
        new() { Id = MuscleGroupIds.Chest, Code = "chest", Name = "Peito", SortOrder = 1 },
        new() { Id = MuscleGroupIds.Back, Code = "back", Name = "Costas", SortOrder = 2 },
        new() { Id = MuscleGroupIds.Biceps, Code = "biceps", Name = "Bíceps", SortOrder = 3 },
        new() { Id = MuscleGroupIds.Triceps, Code = "triceps", Name = "Tríceps", SortOrder = 4 },
        new() { Id = MuscleGroupIds.Shoulders, Code = "shoulders", Name = "Ombros", SortOrder = 5 },
        new() { Id = MuscleGroupIds.Traps, Code = "traps", Name = "Trapézio", SortOrder = 6 },
        new() { Id = MuscleGroupIds.Quadriceps, Code = "quadriceps", Name = "Quadríceps", SortOrder = 7 },
        new() { Id = MuscleGroupIds.Hamstrings, Code = "hamstrings", Name = "Posteriores de coxa", SortOrder = 8 },
        new() { Id = MuscleGroupIds.Glutes, Code = "glutes", Name = "Glúteos", SortOrder = 9 },
        new() { Id = MuscleGroupIds.Calves, Code = "calves", Name = "Panturrilhas", SortOrder = 10 },
        new() { Id = MuscleGroupIds.Abs, Code = "abs", Name = "Abdômen", SortOrder = 11 },
        new() { Id = MuscleGroupIds.Forearms, Code = "forearms", Name = "Antebraços", SortOrder = 12 },
        new() { Id = MuscleGroupIds.FullBody, Code = "fullbody", Name = "Corpo inteiro", SortOrder = 13 },
        new() { Id = MuscleGroupIds.Cardio, Code = "cardio", Name = "Cardio", SortOrder = 14 },
    ];

    public static string NameOf(int id) => Defaults.FirstOrDefault(g => g.Id == id)?.Name ?? "—";

    public static string CodeOf(int id) => Defaults.FirstOrDefault(g => g.Id == id)?.Code ?? "other";

    public static int? IdOfCode(string code) =>
        Defaults.FirstOrDefault(g => string.Equals(g.Code, code, StringComparison.OrdinalIgnoreCase))?.Id;
}

public static class MuscleGroupIds
{
    public const int Chest = 1;
    public const int Back = 2;
    public const int Biceps = 3;
    public const int Triceps = 4;
    public const int Shoulders = 5;
    public const int Traps = 6;
    public const int Quadriceps = 7;
    public const int Hamstrings = 8;
    public const int Glutes = 9;
    public const int Calves = 10;
    public const int Abs = 11;
    public const int Forearms = 12;
    public const int FullBody = 13;
    public const int Cardio = 14;
}

public sealed class Exercise : Entity
{
    public string Name { get; set; } = "";
    public string? NameEn { get; set; }

    /// <summary>Chave estável dos exercícios da biblioteca padrão (nula para personalizados).</summary>
    public string? SeedKey { get; set; }

    public int PrimaryMuscleGroupId { get; set; }
    public MuscleGroup? PrimaryMuscleGroup { get; set; }
    public List<ExerciseSecondaryMuscle> SecondaryMuscles { get; set; } = [];
    public EquipmentType Equipment { get; set; }
    public ExerciseType Type { get; set; } = ExerciseType.WeightReps;
    public bool IsUnilateral { get; set; }
    public string? Description { get; set; }
    public string? Instructions { get; set; }
    public bool IsCustom { get; set; }

    /// <summary>Dono de um exercício personalizado (nulo = biblioteca compartilhada por todos os perfis).</summary>
    public Guid? OwnerProfileId { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<ExerciseMedia> Media { get; set; } = [];

    /// <summary>
    /// Camada pessoal carregada com o exercício. Numa consulta do perfil ativo há no máximo uma
    /// (o filtro do banco traz só a do perfil); sem ela, valem os padrões.
    /// </summary>
    public List<ProfileExerciseState> ProfileStates { get; set; } = [];

    public ProfileExerciseState? PersonalState => ProfileStates.Count > 0 ? ProfileStates[0] : null;

    public bool IsFavorite => PersonalState?.IsFavorite ?? false;
    public string? Notes => PersonalState?.Notes;
    public int? DefaultRestSeconds => PersonalState?.DefaultRestSeconds;

    /// <summary>Exclusão lógica para o perfil: exercícios referenciados pelo histórico nunca são apagados fisicamente.</summary>
    public bool IsArchived => PersonalState?.IsArchived ?? false;

    /// <summary>Imagem mostrada ao perfil: a escolhida por ele ou, sem escolha, a principal do exercício.</summary>
    public ExerciseMedia? PrimaryMedia =>
        (PersonalState?.PreferredMediaId is { } preferred ? Media.FirstOrDefault(m => m.Id == preferred) : null)
        ?? Media.Where(m => m.IsPrimary).OrderByDescending(m => m.CreatedAt).FirstOrDefault()
        ?? Media.OrderByDescending(m => m.CreatedAt).FirstOrDefault();

    /// <summary>
    /// Camada pessoal existente ou uma nova (ainda sem perfil: o banco preenche o perfil ativo ao salvar).
    /// <paramref name="created"/> indica que a camada é nova e precisa ser incluída na unidade de trabalho.
    /// </summary>
    public ProfileExerciseState GetOrCreatePersonalState(DateTime now, out bool created)
    {
        if (PersonalState is { } state)
        {
            created = false;
            return state;
        }
        state = new ProfileExerciseState { ExerciseId = Id, UpdatedAt = now };
        ProfileStates.Add(state);
        created = true;
        return state;
    }

    public IEnumerable<int> SecondaryMuscleGroupIds => SecondaryMuscles.Select(s => s.MuscleGroupId);
}

public sealed class ExerciseSecondaryMuscle
{
    public Guid ExerciseId { get; set; }
    public int MuscleGroupId { get; set; }
}

/// <summary>Mídia de um exercício. Preparada para imagens, GIFs e vídeos.</summary>
public sealed class ExerciseMedia : Entity
{
    public Guid ExerciseId { get; set; }
    public MediaType MediaType { get; set; } = MediaType.Image;
    public MediaSource Source { get; set; }

    /// <summary>Caminho relativo à pasta de mídia do app (ex.: "bundled/placeholder-chest.png" ou "user/abc.jpg").</summary>
    public string Path { get; set; } = "";

    /// <summary>Imagem padrão do exercício (da biblioteca ou do personalizado), igual para todos os perfis.</summary>
    public bool IsPrimary { get; set; }

    /// <summary>Perfil dono da mídia: imagens importadas e mídias de exercícios personalizados (nulo = biblioteca).</summary>
    public Guid? OwnerProfileId { get; set; }

    public string? License { get; set; }
    public string? Attribution { get; set; }
    public string? SourceUrl { get; set; }
    public DateTime CreatedAt { get; set; }
}
