using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>
/// Alimentos: busca, recentes, favoritos e alimentos personalizados do perfil. Os da biblioteca compartilhada não são
/// editados pelo app (vêm de uma tabela de composição com a fonte citada); hoje a biblioteca está vazia e cada perfil
/// cadastra os próprios alimentos. Nenhum valor nutricional é inventado: só entra o que a pessoa digitou.
/// </summary>
public sealed class FoodService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    /// <summary>Alimentos recentes mostrados ao escolher o que registrar.</summary>
    public const int RecentCount = 20;

    public async Task<IReadOnlyList<FoodItem>> SearchAsync(FoodFilter filter, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return (await uow.Foods.SearchAsync(filter, ct)).Select(FoodItem.From).ToList();
    }

    public async Task<FoodItem?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Foods.GetAsync(id, ct) is { } food ? FoodItem.From(food) : null;
    }

    /// <summary>Alimentos registrados por último no diário (sem os arquivados), do mais recente ao mais antigo.</summary>
    public async Task<IReadOnlyList<FoodItem>> GetRecentAsync(int take = RecentCount, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var ids = await uow.Foods.GetRecentIdsAsync(take, ct);
        if (ids.Count == 0) return [];
        var foods = (await uow.Foods.GetManyAsync(ids, ct)).ToDictionary(f => f.Id);
        return ids.Select(id => foods.GetValueOrDefault(id))
            .Where(f => f is { IsArchived: false })
            .Select(f => FoodItem.From(f!))
            .ToList();
    }

    public async Task<int> CountCustomAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Foods.CountCustomAsync(ct);
    }

    /// <summary>Registros do diário que usam o alimento (para oferecer a correção deles ao editar).</summary>
    public async Task<int> CountEntriesAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.FoodEntries.CountByFoodAsync(id, ct);
    }

    public async Task<Guid> CreateAsync(FoodInput input, CancellationToken ct = default)
    {
        Validate(input);
        await using var uow = await uowFactory.CreateAsync();
        var name = input.Name.Trim();
        if (await uow.Foods.CustomNameExistsAsync(name, null, ct))
            throw new ValidationException(["Já existe um alimento com este nome."]);

        var now = clock.UtcNow;
        var food = new Food { OwnerProfileId = uow.ProfileId, CreatedAt = now };
        Apply(food, input, now);
        uow.Foods.Add(food);
        await uow.SaveChangesAsync(ct);
        return food.Id;
    }

    /// <summary>
    /// Corrige um alimento personalizado. Os registros já feitos guardam os valores do momento em que foram feitos;
    /// com <paramref name="updateEntries"/>, recebem também os valores corrigidos (só se a unidade não mudou: a
    /// quantidade deles está na unidade antiga). Devolve quantos registros foram atualizados.
    /// </summary>
    public async Task<int> UpdateAsync(Guid id, FoodInput input, bool updateEntries = false, CancellationToken ct = default)
    {
        Validate(input);
        await using var uow = await uowFactory.CreateAsync();
        var food = await uow.Foods.GetAsync(id, ct) ?? throw new NotFoundException("Alimento não encontrado.");
        if (!food.IsCustom)
            throw new ValidationException(["Alimentos da biblioteca não podem ser alterados."]);
        if (await uow.Foods.CustomNameExistsAsync(input.Name.Trim(), id, ct))
            throw new ValidationException(["Já existe um alimento com este nome."]);
        if (input.Unit != food.Unit)
        {
            // As refeições favoritas guardam só a quantidade, na unidade do alimento: mudar a unidade mudaria o que elas registram.
            if (await uow.FavoriteMeals.UsesFoodAsync(id, ct))
                throw new ValidationException(["Este alimento está numa refeição favorita, que guarda a quantidade na unidade atual. "
                                               + "Para usar outra unidade, cadastre um novo alimento."]);
            if (updateEntries)
                throw new ValidationException(["Os registros já feitos estão na unidade atual: para corrigi-los junto, mantenha a unidade."]);
        }

        return await uow.InTransactionAsync(async token =>
        {
            var now = clock.UtcNow;
            Apply(food, input, now);
            var updated = 0;
            if (updateEntries)
            {
                foreach (var entry in await uow.FoodEntries.ListByFoodTrackedAsync(id, token))
                {
                    entry.CopyFrom(food);
                    entry.UpdatedAt = now;
                    updated++;
                }
            }
            await uow.SaveChangesAsync(token);
            return updated;
        }, ct);
    }

    public async Task<bool> ToggleFavoriteAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var food = await uow.Foods.GetAsync(id, ct) ?? throw new NotFoundException("Alimento não encontrado.");
        var state = PersonalState(uow, food, clock.UtcNow);
        state.IsFavorite = !state.IsFavorite;
        await uow.SaveChangesAsync(ct);
        return state.IsFavorite;
    }

    /// <summary>
    /// Exclui de vez um alimento personalizado nunca usado; usado no diário ou numa refeição favorita (de qualquer
    /// perfil), só arquiva: some das buscas e o histórico continua igual. Um alimento da biblioteca só é ocultado
    /// para o perfil ativo.
    /// </summary>
    public async Task<FoodRemoval> DeleteOrArchiveAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var food = await uow.Foods.GetAsync(id, ct) ?? throw new NotFoundException("Alimento não encontrado.");
        if (food.IsCustom && !await uow.Foods.IsReferencedAsync(id, ct))
        {
            if (food.PersonalState is { } state) uow.Foods.RemoveState(state);
            uow.Foods.Remove(food);
            await uow.SaveChangesAsync(ct);
            return FoodRemoval.Deleted;
        }
        PersonalState(uow, food, clock.UtcNow).IsArchived = true;
        await uow.SaveChangesAsync(ct);
        return FoodRemoval.Archived;
    }

    public async Task RestoreAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var food = await uow.Foods.GetAsync(id, ct) ?? throw new NotFoundException("Alimento não encontrado.");
        if (food.IsCustom && await uow.Foods.CustomNameExistsAsync(food.Name, id, ct))
            throw new ValidationException(["Já existe outro alimento com este nome. Renomeie um deles antes de restaurar."]);
        PersonalState(uow, food, clock.UtcNow).IsArchived = false;
        await uow.SaveChangesAsync(ct);
    }

    internal static void Validate(FoodInput input)
    {
        var validator = new Validator()
            .Required(input.Name, "Nome", Food.NameMaxLength)
            .MaxLength(input.Description, "Descrição", Food.DescriptionMaxLength)
            .Must(Enum.IsDefined(input.Category), "Escolha uma categoria.")
            .Must(Enum.IsDefined(input.Unit), "Escolha a unidade.")
            .Must(FoodRules.IsValidAmount(input.ReferenceAmount),
                $"A quantidade de referência deve ser maior que zero e no máximo {Labels.Integer((int)FoodRules.MaxAmount)}.")
            .Must(FoodRules.IsValidEnergy(input.EnergyKcal),
                $"Calorias: informe de 0 a {Labels.Integer((int)FoodRules.MaxEnergyKcal)} kcal.");
        foreach (var (name, value) in new[]
                 {
                     ("Proteínas", input.ProteinG), ("Carboidratos", input.CarbsG), ("Gorduras", input.FatG), ("Fibras", input.FiberG)
                 })
            validator.Must(FoodRules.IsValidNutrient(value), $"{name}: informe de 0 a {Labels.Integer((int)FoodRules.MaxNutrientG)} g.");
        validator.ThrowIfInvalid();

        if (!FoodRules.FitsMass(input.Unit, input.ReferenceAmount,
                new NutrientValues(input.EnergyKcal, input.ProteinG, input.CarbsG, input.FatG, input.FiberG)))
            throw new ValidationException([NutritionText.MassMismatch(input.Unit, input.ReferenceAmount)]);
    }

    private static void Apply(Food food, FoodInput input, DateTime now)
    {
        food.Name = input.Name.Trim();
        food.Category = input.Category;
        food.Description = input.Description.NullIfBlank();
        food.Unit = input.Unit;
        food.ReferenceAmount = input.ReferenceAmount;
        food.EnergyKcal = input.EnergyKcal;
        food.ProteinG = input.ProteinG;
        food.CarbsG = input.CarbsG;
        food.FatG = input.FatG;
        food.FiberG = input.FiberG;
        food.UpdatedAt = now;
    }

    /// <summary>Camada pessoal do alimento no perfil ativo (criada na primeira alteração).</summary>
    private static ProfileFoodState PersonalState(IUnitOfWork uow, Food food, DateTime now)
    {
        var state = food.GetOrCreatePersonalState(now, out var created);
        if (created) uow.Foods.AddState(state);
        state.UpdatedAt = now;
        return state;
    }
}
