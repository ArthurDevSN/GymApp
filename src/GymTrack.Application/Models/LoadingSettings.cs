using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Models;

/// <summary>
/// Configuração das calculadoras de aquecimento e de anilhas na unidade de carga do perfil (kg ou lb). É gravada em kg
/// em <see cref="ProfileSettings"/>; sem configuração pessoal (nulo), valem os padrões da unidade.
/// </summary>
public sealed record LoadingSettings(
    WeightUnit Unit,
    decimal BarWeight,
    IReadOnlyList<decimal> Plates,
    IReadOnlyList<WarmupStep> WarmupSteps,
    int? WarmupRestSeconds,
    decimal Increment)
{
    public decimal DefaultBarWeight => Unit == WeightUnit.Lb ? PlateInventory.DefaultBarLb : PlateInventory.DefaultBarKg;
    public IReadOnlyList<decimal> DefaultPlates => DefaultPlatesFor(Unit);

    public static IReadOnlyList<decimal> DefaultPlatesFor(WeightUnit unit) => unit == WeightUnit.Lb ? PlateInventory.DefaultLb : PlateInventory.DefaultKg;

    public static LoadingSettings From(ProfileSettings s)
    {
        var unit = s.WeightUnit;
        var bar = s.BarWeightKg is { } kg ? Display(kg, unit) : unit == WeightUnit.Lb ? PlateInventory.DefaultBarLb : PlateInventory.DefaultBarKg;
        var plates = PlateInventory.Parse(s.AvailablePlatesKg) is { } parsed
            ? parsed.Select(p => Display(p, unit)).Distinct().ToList()
            : DefaultPlatesFor(unit);
        return new LoadingSettings(unit, bar, plates, WarmupScheme.ParseOrDefault(s.WarmupScheme), s.WarmupRestSeconds,
            Display(s.WeightIncrementKg, unit));
    }

    /// <summary>Grava em kg. Valores iguais aos padrões da unidade ficam nulos (seguem o padrão se a unidade mudar).</summary>
    public void ApplyTo(ProfileSettings s)
    {
        s.BarWeightKg = BarWeight == DefaultBarWeight ? null : Kg(BarWeight, Unit);
        var plates = Plates.Distinct().OrderByDescending(p => p).ToList();
        s.AvailablePlatesKg = plates.SequenceEqual(DefaultPlates) ? null : PlateInventory.Format(plates.Select(p => Kg(p, Unit)));
        var scheme = WarmupScheme.Format(WarmupSteps);
        s.WarmupScheme = scheme == WarmupScheme.Default ? null : scheme;
        s.WarmupRestSeconds = WarmupRestSeconds;
    }

    /// <summary>
    /// Aquecimento até a carga de trabalho (na unidade do perfil). Com barra, cada etapa vira uma carga que dá para
    /// montar com as anilhas (no mínimo a barra vazia); sem barra, o múltiplo mais próximo do incremento de carga.
    /// </summary>
    public IReadOnlyList<WarmupSetPlan> Warmup(decimal workingWeight, bool withBar) => withBar
        ? WarmupCalculator.Calculate(workingWeight, WarmupSteps, BarWeight, w => PlateCalculator.Nearest(Math.Min(w, PlateCalculator.MaxTarget), BarWeight, Plates))
        : WarmupCalculator.Calculate(workingWeight, WarmupSteps, 0, w => WarmupCalculator.RoundToIncrement(w, Increment));

    // Anilhas em lb gravadas em kg com 6 casas voltam exatas com 2 casas (45 lb ↔ 20,411657 kg).
    private static decimal Display(decimal kg, WeightUnit unit) =>
        unit == WeightUnit.Lb ? Math.Round(kg / UnitConverter.KgPerLb, 2, MidpointRounding.AwayFromZero) : kg;

    private static decimal Kg(decimal value, WeightUnit unit) =>
        unit == WeightUnit.Lb ? Math.Round(value * UnitConverter.KgPerLb, 6, MidpointRounding.AwayFromZero) : value;
}
