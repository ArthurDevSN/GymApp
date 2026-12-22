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
/// Peso, gordura e composição corporal do perfil ativo: registrar, corrigir, excluir, histórico e Evolução › Corpo
/// (tendência, janelas e comparação de períodos). Pesos e massas são gravados em kg; a unidade do perfil vale para a
/// exibição e para as mensagens de validação.
/// </summary>
public sealed class BodyMeasurementService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    /// <summary>Registros mostrados em "Últimos registros".</summary>
    public const int RecentCount = 5;

    public const decimal MinBodyFat = 2;
    public const decimal MaxBodyFat = 75;

    /// <summary>Folga para arredondamentos ao conferir que massa magra + massa de gordura não passam do peso.</summary>
    private const decimal CompositionToleranceKg = 0.5m;

    /// <summary>Margem para relógios levemente diferentes ao recusar horários no futuro.</summary>
    private static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    /// <summary>Limites do peso digitado, em números redondos na unidade do perfil.</summary>
    public static (decimal Min, decimal Max) WeightLimits(WeightUnit unit) =>
        unit == WeightUnit.Lb ? (45m, 880m) : (20m, 400m);

    /// <summary>Limites de massa magra, de gordura e muscular, na unidade do perfil.</summary>
    public static (decimal Min, decimal Max) MassLimits(WeightUnit unit) =>
        unit == WeightUnit.Lb ? (2m, 880m) : (1m, 400m);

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
                throw new DomainException(IsPlatform(entity.Source)
                    ? PlatformEntryMessage(entity.Source)
                    : "Este registro veio de outra fonte e não pode ser editado. Você pode excluí-lo.");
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
        entity.LeanMassKg = RoundWeight(input.LeanMassKg);
        entity.FatMassKg = RoundWeight(input.FatMassKg);
        entity.MuscleMassKg = RoundWeight(input.MuscleMassKg);
        entity.Notes = input.Notes.NullIfBlank();
        entity.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);
        return entity.Id;
    }

    public async Task DeleteEntryAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var entity = await uow.BodyMeasurements.GetAsync(id, ct) ?? throw new NotFoundException("Registro de peso não encontrado.");
        // Registro sincronizado com a plataforma de saúde: apagado aqui, voltaria na próxima atualização.
        if (IsPlatform(entity.Source)) throw new DomainException(PlatformEntryMessage(entity.Source));
        uow.BodyMeasurements.Remove(entity);
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Fonte sincronizada (o registro acompanha a plataforma de saúde do aparelho).</summary>
    public static bool IsPlatform(DataSource source) => source is DataSource.HealthConnect or DataSource.HealthKit;

    internal static string PlatformEntryMessage(DataSource source) =>
        $"Este registro veio do {Labels.Source(source)} e acompanha o que está lá. Para corrigi-lo ou apagá-lo, use o app de origem: " +
        "a próxima atualização traz a mudança. Para tirar do GymTrack tudo o que veio de lá, use Integrações.";

    /// <summary>
    /// Evolução › Corpo: último peso e gordura, séries diárias, variação, menor e maior peso no período, a análise de
    /// todo o histórico (tendência, média de 7 dias, janelas), a comparação com o período anterior e a composição.
    /// </summary>
    public async Task<BodyProgress> GetProgressAsync(ProgressRange range, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var today = clock.Today;
        var start = ProgressService.RangeStart(range, today);
        // Todo o histórico (poucos milhares de linhas em anos de pesagens diárias): a tendência e as janelas precisam dele.
        var all = await uow.BodyMeasurements.ListAsync(null, null, ct);
        var inRange = start is { } s ? all.Where(m => m.MeasuredOn >= s).ToList() : all;
        var latestWeight = all.LastOrDefault(m => m.WeightKg is not null);
        var latestFat = all.LastOrDefault(m => m.BodyFatPercent is not null);
        var latestComposition = all.LastOrDefault(m => m.BodyFatPercent is not null || m.LeanMassKg is not null
                                                       || m.FatMassKg is not null || m.MuscleMassKg is not null);

        var readings = inRange.Select(Reading).ToList();
        var weights = BodyMetrics.DailyLast(readings, r => r.WeightKg);
        var bodyFat = BodyMetrics.DailyLast(readings, r => r.BodyFatPercent);
        var allWeights = BodyMetrics.DailyLast(all.Select(Reading), r => r.WeightKg);
        var analysis = WeightTrend.Analyze(allWeights, today);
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
            all.Count,
            Enumerable.Reverse(all).Take(RecentCount).Select(ToEntry).ToList(),
            analysis,
            start is { } first ? analysis.Points.Where(p => p.Date >= first).ToList() : analysis.Points,
            start is { } periodStart ? WeightTrend.CompareWithPrevious(allWeights, periodStart, today) : null,
            latestComposition is null ? null : WithSameDayWeight(ToEntry(latestComposition), all));
    }

    internal static BodyReading Reading(BodyMeasurement m) => new(m.MeasuredOn, m.MeasuredAt, m.WeightKg, m.BodyFatPercent);

    /// <summary>Composição importada sem peso no mesmo registro: usa o último peso do mesmo dia para os cálculos.</summary>
    private static BodyEntry WithSameDayWeight(BodyEntry entry, IReadOnlyList<BodyMeasurement> all)
    {
        if (entry.WeightKg is not null) return entry;
        var sameDay = all.LastOrDefault(m => m.MeasuredOn == entry.Date && m.WeightKg is not null);
        return sameDay is null ? entry : entry with { WeightKg = sameDay.WeightKg };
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
            .MaxLength(input.Notes, "Observações", BodyMeasurement.NotesMaxLength);
        ValidateComposition(validator, input, unit);
        validator.ThrowIfInvalid();
        return measuredAt;
    }

    /// <summary>Massas dentro dos limites, nenhuma maior que o peso, massa muscular até a massa magra.</summary>
    private static void ValidateComposition(Validator validator, BodyEntryInput input, WeightUnit unit)
    {
        var (min, max) = MassLimits(unit);
        var symbol = UnitConverter.Symbol(unit);
        void Mass(decimal? kg, string name)
        {
            if (kg is not { } value) return;
            var shown = UnitConverter.ToDisplay(value, unit);
            validator.Must(shown >= min && shown <= max, $"A {name} deve ficar entre {Labels.Number(min)} e {Labels.Number(max)} {symbol}.");
            if (input.WeightKg is { } weight)
                validator.Must(value <= weight, $"A {name} não pode ser maior que o peso.");
        }

        Mass(input.LeanMassKg, "massa magra");
        Mass(input.FatMassKg, "massa de gordura");
        Mass(input.MuscleMassKg, "massa muscular");
        if (input is { WeightKg: { } w, LeanMassKg: { } lean, FatMassKg: { } fat })
            validator.Must(lean + fat <= w + CompositionToleranceKg, "A massa magra somada à massa de gordura não pode passar do peso.");
        if (input is { LeanMassKg: { } leanMass, MuscleMassKg: { } muscle })
            validator.Must(muscle <= leanMass, "A massa muscular não pode ser maior que a massa magra.");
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

    private BodyEntry ToEntry(BodyMeasurement m) => ToEntry(m, clock);

    internal static BodyEntry ToEntry(BodyMeasurement m, IClock clock) => new(
        m.Id,
        m.MeasuredOn,
        TimeOnly.FromDateTime(clock.ToLocal(m.MeasuredAt)),
        m.WeightKg,
        m.BodyFatPercent,
        m.Source,
        m.Origin,
        m.IsSample,
        m.Notes,
        m.LeanMassKg,
        m.FatMassKg,
        m.MuscleMassKg);
}
