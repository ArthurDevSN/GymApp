using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;

namespace GymTrack.Application.Services;

/// <summary>
/// Inteligência de treino: tendência (platô) por exercício e sugestão de deload. Tudo derivado das sessões finalizadas
/// do perfil ativo, só informativo: nada é gravado e fichas e programas nunca são alterados.
/// </summary>
public sealed class TrainingIntelligenceService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    public async Task<PlateauAnalysis> GetExerciseTrendAsync(Guid exerciseId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var today = clock.Today;
        var records = await uow.Sessions.GetSetRecordsAsync(
            new SetRecordFilter([exerciseId], today.AddDays(-(PlateauDetectionCalculator.WindowDays - 1)), today), ct);
        return PlateauDetectionCalculator.Analyze(exerciseId, records, today);
    }

    public async Task<TrainingAnalysis> GetAnalysisAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var settings = await uow.Settings.GetAsync(ct);
        var today = clock.Today;
        var records = await uow.Sessions.GetSetRecordsAsync(
            new SetRecordFilter(null, today.AddDays(-(DeloadRecommendationCalculator.HistoryDays - 1)), today), ct);
        var secondary = await uow.Exercises.GetSecondaryMusclesAsync(records.Select(r => r.ExerciseId), ct);

        var windowFrom = today.AddDays(-(PlateauDetectionCalculator.WindowDays - 1));
        var plateaus = records.Where(r => r.SessionDate >= windowFrom)
            .GroupBy(r => r.ExerciseId)
            .Select(g => PlateauDetectionCalculator.Analyze(g.Key, g, today))
            .Where(p => p.Status != TrendStatus.NotApplicable)
            .ToList();
        var deload = DeloadRecommendationCalculator.Evaluate(records, plateaus, secondary, clock.UtcNow, today, settings.FirstDayOfWeek);

        var names = (await uow.Exercises.GetManyAsync(plateaus.Select(p => p.ExerciseId), ct)).ToDictionary(e => e.Id, e => e.Name);
        var trends = plateaus
            .Select(p => new ExerciseTrend(p.ExerciseId, names.GetValueOrDefault(p.ExerciseId, "Exercício"), p))
            .OrderBy(t => Rank(t.Analysis.Status))
            .ThenBy(t => t.Name, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), true))
            .ToList();
        return new TrainingAnalysis(deload, trends);
    }

    /// <summary>Quedas primeiro, depois platôs, progressões e, por último, os sem dados suficientes.</summary>
    private static int Rank(TrendStatus status) => status switch
    {
        TrendStatus.Declining => 0,
        TrendStatus.Plateau => 1,
        TrendStatus.Progressing => 2,
        _ => 3
    };
}
