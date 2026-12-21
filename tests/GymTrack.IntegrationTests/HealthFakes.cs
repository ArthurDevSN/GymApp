using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.IntegrationTests;

/// <summary>Instalação do app nos testes: trocar o id simula outro aparelho.</summary>
public sealed class FakeInstallation : IAppInstallation
{
    public string InstallationId { get; set; } = "aparelho-a";
}

/// <summary>
/// Plataforma de saúde só dos testes: guarda registros em memória, aplica as permissões por categoria e simula o
/// limite de 30 dias antes da primeira permissão, falhas e limite de leituras. Não existe no app.
/// </summary>
public sealed class FakeHealthDataProvider : IHealthDataProvider
{
    public const HealthDataCategory All =
        HealthDataCategory.Steps | HealthDataCategory.Distance | HealthDataCategory.ActiveEnergy | HealthDataCategory.Exercise
        | HealthDataCategory.Weight | HealthDataCategory.BodyComposition | HealthDataCategory.HeartRate;

    public DataSource Source => DataSource.HealthConnect;
    public string Name => "Health Connect";
    public HealthDataCategory SupportedCategories { get; set; } = All;
    public bool SupportsHistoryAccess { get; set; } = true;
    public bool Available { get; set; } = true;
    public HealthDataCategory Granted { get; set; }
    public bool HistoryGranted { get; set; }

    /// <summary>Sem a permissão de histórico, nada antes deste dia é lido (30 dias antes da primeira permissão).</summary>
    public DateOnly? ReadableFrom { get; set; }

    public List<HealthDailyTotal> Daily { get; } = [];
    public List<HealthExerciseRecord> Exercises { get; } = [];
    public List<HealthBodyRecord> Body { get; } = [];

    /// <summary>Falha a próxima leitura de cada tipo com o erro dado.</summary>
    public HealthReadError? FailDaily { get; set; }
    public HealthReadError? FailExercises { get; set; }

    /// <summary>Depois de N leituras, responde com limite de leituras atingido.</summary>
    public int? RateLimitAfter { get; set; }

    /// <summary>Executado uma vez durante a próxima leitura de totais diários (por exemplo, trocar de perfil no meio).</summary>
    public Func<Task>? DuringRead { get; set; }

    public int Reads { get; private set; }
    public List<(DateOnly From, DateOnly To)> DailyReads { get; } = [];

    public HealthPlatformStatus GetStatus() => new(Available, Available ? null : "Plataforma indisponível no teste.");

    public Task<HealthDataCategory> GetGrantedAsync(CancellationToken ct = default) => Task.FromResult(Granted & SupportedCategories);

    public Task<bool> HasHistoryAccessAsync(CancellationToken ct = default) => Task.FromResult(HistoryGranted);

    public Task<HealthDataCategory> RequestAccessAsync(HealthDataCategory categories, bool history)
    {
        Granted |= categories & SupportedCategories;
        if (history && SupportsHistoryAccess) HistoryGranted = true;
        return Task.FromResult(Granted & categories);
    }

    public async Task<IReadOnlyList<HealthDailyTotal>> ReadDailyTotalsAsync(DateOnly from, DateOnly to, HealthDataCategory categories, CancellationToken ct = default)
    {
        Count(categories);
        DailyReads.Add((from, to));
        if (DuringRead is { } action)
        {
            DuringRead = null;
            await action();
        }
        if (FailDaily is { } error) { FailDaily = null; throw new HealthDataException(error, "Falha simulada nos totais diários."); }
        return Daily
            .Where(d => d.Date >= from && d.Date <= to && Readable(d.Date) && (categories & DailyMetricRules.Category(d.Metric)) != 0)
            .ToList();
    }

    public Task<IReadOnlyList<HealthExerciseRecord>> ReadExercisesAsync(DateOnly from, DateOnly to, HealthDataCategory metrics, CancellationToken ct = default)
    {
        Count(HealthDataCategory.Exercise);
        if (FailExercises is { } error) { FailExercises = null; throw new HealthDataException(error, "Falha simulada nos exercícios."); }
        IReadOnlyList<HealthExerciseRecord> result = Exercises
            .Where(e => e.Date >= from && e.Date <= to && Readable(e.Date))
            .Select(e => e with
            {
                DistanceMeters = (metrics & HealthDataCategory.Distance) != 0 ? e.DistanceMeters : null,
                ActiveEnergyKcal = (metrics & HealthDataCategory.ActiveEnergy) != 0 ? e.ActiveEnergyKcal : null
            })
            .ToList();
        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<HealthBodyRecord>> ReadBodyAsync(DateOnly from, DateOnly to, HealthDataCategory categories, CancellationToken ct = default)
    {
        Count(categories);
        IReadOnlyList<HealthBodyRecord> result = Body
            .Where(b => b.Date >= from && b.Date <= to && Readable(b.Date)
                        && (categories & (b.Metric == HealthBodyMetric.Weight ? HealthDataCategory.Weight : HealthDataCategory.BodyComposition)) != 0)
            .ToList();
        return Task.FromResult(result);
    }

    public Task<bool> OpenPermissionSettingsAsync() => Task.FromResult(true);

    private bool Readable(DateOnly date) => HistoryGranted || ReadableFrom is not { } first || date >= first;

    private void Count(HealthDataCategory categories)
    {
        if ((categories & ~Granted) != 0)
            throw new HealthDataException(HealthReadError.PermissionDenied, "Permissão negada no teste.");
        Reads++;
        if (RateLimitAfter is { } limit && Reads > limit)
            throw new HealthDataException(HealthReadError.RateLimited, "Limite simulado.");
    }
}
