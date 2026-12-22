using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;

namespace GymTrack.Application.Services;

/// <summary>
/// Recuperação muscular estimada (<see cref="MuscleRecoveryCalculator"/>): só leitura e derivada das sessões finalizadas
/// do perfil ativo. Não grava nada e nunca altera fichas ou programas; as sugestões não bloqueiam nenhum treino.
/// </summary>
public sealed class MuscleRecoveryService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    public async Task<MuscleRecoveryOverview> GetOverviewAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await BuildAsync(uow, clock, ct);
    }

    /// <summary>A mesma visão, numa unidade de trabalho já aberta (a tela inicial lê tudo numa só).</summary>
    internal static async Task<MuscleRecoveryOverview> BuildAsync(IUnitOfWork uow, IClock clock, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var today = clock.Today;
        var records = await uow.Sessions.GetSetRecordsAsync(new SetRecordFilter(null, today.AddDays(-MuscleRecoveryCalculator.HistoryDays), today), ct);

        var active = await uow.Programs.GetActiveAsync(ct);
        var templates = active?.Templates.Where(t => !t.IsArchived && t.CurrentVersion?.Exercises.Count > 0).OrderBy(t => t.SortOrder).ToList() ?? [];
        var planned = templates.SelectMany(t => t.CurrentVersion!.Exercises).ToList();

        var secondary = await uow.Exercises.GetSecondaryMusclesAsync(records.Select(r => r.ExerciseId).Concat(planned.Select(e => e.ExerciseId)), ct);
        var report = MuscleRecoveryCalculator.Estimate(records, secondary, now);

        var next = active is null ? null : await DashboardService.SuggestNextTemplateAsync(uow, active, today, ct);
        var workouts = new List<WorkoutSuggestion>();
        foreach (var template in templates)
        {
            var readiness = MuscleRecoveryCalculator.Readiness(report, Targets(template.CurrentVersion!, secondary));
            if (readiness is not null) workouts.Add(new WorkoutSuggestion(template.Id, template.Name, readiness, template.Id == next));
        }

        return new MuscleRecoveryOverview(
            report,
            MuscleRecoveryCalculator.RecentlyTrained(report),
            MuscleRecoveryCalculator.MostRecovered(report),
            workouts.OrderByDescending(w => w.Readiness.Percent).ThenByDescending(w => w.IsNextInRotation).ToList(),
            active?.Name,
            records.Any(MuscleRecoveryCalculator.Counts));
    }

    /// <summary>Séries planejadas por grupo: o primário de cada exercício conta as séries de trabalho; cada secundário, metade.</summary>
    internal static IReadOnlyList<WorkoutTarget> Targets(WorkoutTemplateVersion version, IReadOnlyDictionary<Guid, IReadOnlyCollection<int>> secondary)
    {
        var targets = new List<WorkoutTarget>();
        foreach (var item in version.OrderedExercises)
        {
            if (item.Exercise is not { } exercise || exercise.Type == Domain.Enums.ExerciseType.Cardio) continue;
            var sets = Math.Max(0, item.PlannedSets);
            targets.Add(new WorkoutTarget(exercise.PrimaryMuscleGroupId, sets));
            if (secondary.TryGetValue(exercise.Id, out var others))
                targets.AddRange(others.Where(g => g != exercise.PrimaryMuscleGroupId).Select(g => new WorkoutTarget(g, sets * MuscleRecoveryCalculator.SecondaryShare)));
        }
        return targets;
    }
}
