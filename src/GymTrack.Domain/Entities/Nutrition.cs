using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Domain.Entities;

/// <summary>
/// Alimento da biblioteca compartilhada (sem dono, gravada só pelo app) ou personalizado (com dono, visível só a ele).
/// Os valores nutricionais são da quantidade de referência, na unidade do alimento (ex.: 100 g, 200 ml, 1 unidade).
/// Alimento usado no diário ou numa refeição favorita é arquivado, nunca apagado.
/// </summary>
public sealed class Food : Entity
{
    public const int NameMaxLength = 120;
    public const int DescriptionMaxLength = 500;
    public const int SeedKeyMaxLength = 80;

    public string Name { get; set; } = "";
    public FoodCategory Category { get; set; } = FoodCategory.Other;
    public string? Description { get; set; }

    /// <summary>Chave estável dos alimentos da biblioteca (nula nos personalizados).</summary>
    public string? SeedKey { get; set; }

    /// <summary>Dono de um alimento personalizado (nulo = biblioteca compartilhada por todos os perfis).</summary>
    public Guid? OwnerProfileId { get; set; }

    public FoodUnit Unit { get; set; } = FoodUnit.Gram;

    /// <summary>Quantidade a que os valores nutricionais se referem, na unidade do alimento.</summary>
    public decimal ReferenceAmount { get; set; } = 100;

    /// <summary>Energia na quantidade de referência, em kcal.</summary>
    public decimal EnergyKcal { get; set; }

    /// <summary>Proteínas na quantidade de referência, em g (nulo = não informado).</summary>
    public decimal? ProteinG { get; set; }

    /// <summary>Carboidratos na quantidade de referência, em g (nulo = não informado).</summary>
    public decimal? CarbsG { get; set; }

    /// <summary>Gorduras totais na quantidade de referência, em g (nulo = não informado).</summary>
    public decimal? FatG { get; set; }

    /// <summary>Fibras alimentares na quantidade de referência, em g (nulo = não informado).</summary>
    public decimal? FiberG { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>
    /// Camada pessoal carregada com o alimento. Numa consulta do perfil ativo há no máximo uma
    /// (o filtro do banco traz só a do perfil); sem ela, valem os padrões.
    /// </summary>
    public List<ProfileFoodState> ProfileStates { get; set; } = [];

    public ProfileFoodState? PersonalState => ProfileStates.Count > 0 ? ProfileStates[0] : null;

    public bool IsFavorite => PersonalState?.IsFavorite ?? false;

    /// <summary>Oculto para o perfil: some das buscas, mas o histórico continua mostrando o registro.</summary>
    public bool IsArchived => PersonalState?.IsArchived ?? false;

    public bool IsCustom => OwnerProfileId is not null;

    /// <summary>Valores nutricionais da quantidade de referência.</summary>
    public NutrientValues Nutrients => new(EnergyKcal, ProteinG, CarbsG, FatG, FiberG);

    /// <summary>
    /// Camada pessoal existente ou uma nova (ainda sem perfil: o banco preenche o perfil ativo ao salvar).
    /// <paramref name="created"/> indica que a camada é nova e precisa ser incluída na unidade de trabalho.
    /// </summary>
    public ProfileFoodState GetOrCreatePersonalState(DateTime now, out bool created)
    {
        if (PersonalState is { } state)
        {
            created = false;
            return state;
        }
        state = new ProfileFoodState { FoodId = Id, UpdatedAt = now };
        ProfileStates.Add(state);
        created = true;
        return state;
    }
}

/// <summary>Camada pessoal de um alimento (favorito e arquivado), uma por perfil e alimento.</summary>
public sealed class ProfileFoodState : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }
    public Guid FoodId { get; set; }
    public bool IsFavorite { get; set; }
    public bool IsArchived { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>Sem nada diferente do padrão: a linha pode sair.</summary>
    public bool IsEmpty => !IsFavorite && !IsArchived;
}

/// <summary>
/// Registro do diário alimentar: um alimento consumido numa refeição de um dia. Guarda uma cópia (snapshot) do nome,
/// da unidade e dos valores do alimento no momento do registro: corrigir ou arquivar o alimento depois não muda o
/// histórico. Os nutrientes consumidos são calculados da quantidade, sem arredondar (veja <see cref="Nutrients"/>).
/// </summary>
public sealed class FoodEntry : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }

    /// <summary>Dia do consumo (horário local).</summary>
    public DateOnly Date { get; set; }

    public MealType Meal { get; set; }

    /// <summary>Ordem dentro da refeição.</summary>
    public int SortOrder { get; set; }

    public Guid FoodId { get; set; }

    /// <summary>Nome do alimento no momento do registro.</summary>
    public string FoodName { get; set; } = "";

    /// <summary>Unidade do alimento no momento do registro (a quantidade está nela).</summary>
    public FoodUnit Unit { get; set; }

    /// <summary>Quantidade de referência dos valores copiados abaixo.</summary>
    public decimal ReferenceAmount { get; set; }

    public decimal ReferenceEnergyKcal { get; set; }
    public decimal? ReferenceProteinG { get; set; }
    public decimal? ReferenceCarbsG { get; set; }
    public decimal? ReferenceFatG { get; set; }
    public decimal? ReferenceFiberG { get; set; }

    /// <summary>Quantidade consumida, na unidade do alimento.</summary>
    public decimal Quantity { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>Valores da quantidade de referência copiados do alimento.</summary>
    public NutrientValues ReferenceNutrients => new(ReferenceEnergyKcal, ReferenceProteinG, ReferenceCarbsG, ReferenceFatG, ReferenceFiberG);

    /// <summary>Nutrientes da quantidade consumida, sem arredondamento (arredonde só para exibir).</summary>
    public NutrientValues Nutrients => NutritionCalculator.ForQuantity(ReferenceNutrients, ReferenceAmount, Quantity);

    /// <summary>Copia o nome, a unidade e os valores atuais do alimento (todo registro novo usa os valores do momento).</summary>
    public void CopyFrom(Food food)
    {
        FoodId = food.Id;
        FoodName = food.Name;
        Unit = food.Unit;
        ReferenceAmount = food.ReferenceAmount;
        ReferenceEnergyKcal = food.EnergyKcal;
        ReferenceProteinG = food.ProteinG;
        ReferenceCarbsG = food.CarbsG;
        ReferenceFatG = food.FatG;
        ReferenceFiberG = food.FiberG;
    }
}

/// <summary>
/// Refeição favorita: alimentos e quantidades salvos com um nome para registrar de novo de uma vez. Ao aplicar, cada
/// item vira um registro com os valores atuais do alimento.
/// </summary>
public sealed class FavoriteMeal : Entity, IProfileOwned
{
    public const int NameMaxLength = 80;

    /// <summary>Itens por refeição favorita (o mesmo limite de uma refeição do diário).</summary>
    public const int MaxItems = 50;

    public Guid ProfileId { get; set; }
    public string Name { get; set; } = "";

    /// <summary>Refeição de onde foi salva, sugerida ao aplicar.</summary>
    public MealType Meal { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<FavoriteMealItem> Items { get; set; } = [];

    public IEnumerable<FavoriteMealItem> OrderedItems => Items.OrderBy(i => i.SortOrder);
}

public sealed class FavoriteMealItem : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }
    public Guid FavoriteMealId { get; set; }
    public Guid FoodId { get; set; }
    public Food? Food { get; set; }

    /// <summary>Quantidade, na unidade do alimento.</summary>
    public decimal Quantity { get; set; }

    public int SortOrder { get; set; }
}

/// <summary>Água consumida (um copo, uma garrafa…), em ml. A meta diária fica nas metas do perfil.</summary>
public sealed class WaterEntry : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }

    /// <summary>Dia do consumo (horário local).</summary>
    public DateOnly Date { get; set; }

    /// <summary>Horário do registro (UTC).</summary>
    public DateTime LoggedAt { get; set; }

    public int AmountMl { get; set; }

    /// <summary>Criado pelos dados de exemplo: removível.</summary>
    public bool IsSample { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
