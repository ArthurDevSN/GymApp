using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Text;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>
/// Peso e gordura corporal do perfil ativo: registrar, corrigir, excluir, histórico e Evolução › Corpo.
/// O peso é gravado em kg; a unidade do perfil vale para a exibição e para as mensagens de validação.
/// </summary>
public sealed class BodyMeasurementService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    /// <summary>Registros mostrados em "Últimos registros".</summary>
    public const int RecentCount = 5;

    public const decimal MinBodyFat = 2;
    public const decimal MaxBodyFat = 75;

    /// <summary>Margem para relógios levemente diferentes ao recusar horários no futuro.</summary>
    private static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    /// <summary>Limites do peso digitado, em números redondos na unidade do perfil.</summary>
    public static (decimal Min, decimal Max) WeightLimits(WeightUnit unit) =>
        unit == WeightUnit.Lb ? (45m, 880m) : (20m, 400m);

    public async Task<BodyEntry?> GetEntryAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.BodyMeasurements.GetAsync(id, ct) is { } m ? ToEntry(m) : null;
    }

    /// <summary>Todos os registros do perfil, do mais recente para o mais antigo.</summary>
    public async Task<IReadOnlyList<BodyEntry>> ListEntriesAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var all = await uow.BodyMeasurements.ListAsync(null, null, ct);
        return Enumerable.Reverse(all).Select(ToEntry).ToList();
    }

    /// <summary>Peso mais recente do perfil (nulo se nunca registrou).</summary>
    public async Task<BodyEntry?> GetLatestWeightAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.BodyMeasurements.GetLatestAsync(bodyFat: false, ct) is { } m ? ToEntry(m) : null;
    }

    /// <summary>Registra (sem <paramref name="id"/>) ou corrige um registro digitado. Devolve o id do registro.</summary>
    public async Task<Guid> SaveEntryAsync(Guid? id, BodyEntryInput input, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var unit = (await uow.Settings.GetAsync(ct)).WeightUnit;
        var measuredAt = Validate(input, unit, clock);
        var now = clock.UtcNow;

        BodyMeasurement entity;
        if (id is { } existing)
        {
            entity = await uow.BodyMeasurements.GetAsync(existing, ct) ?? throw new NotFoundException("Registro de peso não encontrado.");
            // Registros importados ficam como vieram da origem: corrigir uma cópia local esconderia a divergência.
            if (entity.Source != DataSource.Manual)
                throw new DomainException("Este registro veio de outra fonte e não pode ser editado. Você pode excluí-lo.");
        }
        else
        {
            entity = new BodyMeasurement { Source = DataSource.Manual, CreatedAt = now };
            uow.BodyMeasurements.Add(entity);
        }

        entity.MeasuredAt = measuredAt;
        entity.MeasuredOn = input.Date;
        entity.WeightKg = RoundWeight(input.WeightKg);
        entity.BodyFatPercent = RoundBodyFat(input.BodyFatPercent);
        entity.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);
        return entity.Id;
    }

    public async Task DeleteEntryAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var entity = await uow.BodyMeasurements.GetAsync(id, ct) ?? throw new NotFoundException("Registro de peso não encontrado.");
        uow.BodyMeasurements.Remove(entity);
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Evolução › Corpo: último peso e gordura, séries diárias, variação, menor e maior peso no período.</summary>
    public async Task<BodyProgress> GetProgressAsync(ProgressRange range, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var today = clock.Today;
        var start = ProgressService.RangeStart(range, today);
        var inRange = await uow.BodyMeasurements.ListAsync(start, null, ct);
        var latestWeight = await uow.BodyMeasurements.GetLatestAsync(bodyFat: false, ct);
        var latestFat = await uow.BodyMeasurements.GetLatestAsync(bodyFat: true, ct);
        var recent = await uow.BodyMeasurements.ListRecentAsync(RecentCount, ct);
        var total = await uow.BodyMeasurements.CountAsync(ct);

        var readings = inRange.Select(m => new BodyReading(m.MeasuredOn, m.MeasuredAt, m.WeightKg, m.BodyFatPercent)).ToList();
        var weights = BodyMetrics.DailyLast(readings, r => r.WeightKg);
        var bodyFat = BodyMetrics.DailyLast(readings, r => r.BodyFatPercent);
        var from = start ?? (inRange.Count > 0 ? inRange.Min(m => m.MeasuredOn) : today);

        return new BodyProgress(
            from,
            today,
            latestWeight is null ? null : ToEntry(latestWeight),
            latestFat is null ? null : ToEntry(latestFat),
            weights,
            bodyFat,
            BodyMetrics.Summarize(weights),
            inRange.Count,
            total,
            recent.Select(ToEntry).ToList());
    }

    /// <summary>Valida um registro digitado e devolve o instante da medição em UTC.</summary>
    internal static DateTime Validate(BodyEntryInput input, WeightUnit unit, IClock clock)
    {
        if (input.Date.Year < 1900)
            throw new ValidationException(["Informe uma data válida."]);
        var measuredAt = clock.ToUtc(input.Date.ToDateTime(input.Time));
        var validator = new Validator();
        ValidateWeight(validator, input.WeightKg, unit, required: true);
        validator
            .Must(input.BodyFatPercent is null || input.BodyFatPercent is >= MinBodyFat and <= MaxBodyFat,
                $"A gordura corporal deve ficar entre {Labels.Percent(MinBodyFat)} e {Labels.Percent(MaxBodyFat)}.")
            .Must(measuredAt <= clock.UtcNow + FutureTolerance, "A data e a hora não podem estar no futuro.")
            .ThrowIfInvalid();
        return measuredAt;
    }

    /// <summary>Peso digitado (em kg) dentro dos limites da unidade do perfil; mensagens na mesma unidade.</summary>
    internal static void ValidateWeight(Validator validator, decimal? weightKg, WeightUnit unit, bool required)
    {
        var (min, max) = WeightLimits(unit);
        var shown = weightKg is { } kg ? UnitConverter.ToDisplay(kg, unit) : (decimal?)null;
        validator
            .Must(!required || weightKg is not null, "Informe o peso.")
            .Must(shown is null || (shown >= min && shown <= max),
                $"O peso deve ficar entre {Labels.Number(min)} e {Labels.Number(max)} {UnitConverter.Symbol(unit)}.");
    }

    /// <summary>Novo registro digitado (usado também pelo peso inicial do perfil).</summary>
    internal static BodyMeasurement NewManual(decimal weightKg, DateTime measuredAtUtc, DateOnly measuredOn, DateTime now, bool isSample = false) => new()
    {
        MeasuredAt = measuredAtUtc,
        MeasuredOn = measuredOn,
        WeightKg = RoundWeight(weightKg),
        Source = DataSource.Manual,
        IsSample = isSample,
        CreatedAt = now,
        UpdatedAt = now
    };

    // 4 casas preservam o valor digitado em lb ao converter para kg e de volta.
    private static decimal? RoundWeight(decimal? kg) => kg is { } v ? Math.Round(v, 4) : null;

    private static decimal? RoundBodyFat(decimal? percent) => percent is { } v ? Math.Round(v, 1) : null;

    private BodyEntry ToEntry(BodyMeasurement m) => new(
        m.Id,
        m.MeasuredOn,
        TimeOnly.FromDateTime(clock.ToLocal(m.MeasuredAt)),
        m.WeightKg,
        m.BodyFatPercent,
        m.Source,
        m.Origin,
        m.IsSample);
}
