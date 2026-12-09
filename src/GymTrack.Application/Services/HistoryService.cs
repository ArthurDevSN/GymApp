using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>Histórico de sessões (independente do status dos programas, inclusive arquivados) e comparações.</summary>
public sealed class HistoryService(IUnitOfWorkFactory uowFactory)
{
    public async Task<IReadOnlyList<SessionListItem>> GetSessionsAsync(SessionFilter filter, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var sessions = await uow.Sessions.ListCompletedAsync(filter, ct);
        return sessions.Select(ToListItem).ToList();
    }

    public async Task<WorkoutSession?> GetSessionAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Sessions.GetAsync(id, ct);
    }

    public async Task<IReadOnlyList<SessionDay>> GetDaysAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Sessions.GetSessionDaysAsync(from, to, ct);
    }

    /// <summary>Sessões que podem ser comparadas: primeiro as da mesma ficha (mesmo em outros programas), depois as que compartilham exercícios.</summary>
    public async Task<IReadOnlyList<SessionListItem>> GetComparisonCandidatesAsync(Guid sessionId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var session = await uow.Sessions.GetAsync(sessionId, ct) ?? throw new NotFoundException("Sessão não encontrada.");
        var exerciseIds = session.Exercises.Select(e => e.ExerciseId).ToHashSet();
        var all = await uow.Sessions.ListCompletedAsync(new SessionFilter(), ct);
        return all
            .Where(s => s.Id != sessionId)
            .Select(s => new
            {
                Session = s,
                SameWorkout = (session.TemplateLineageId is { } lineage && s.TemplateLineageId == lineage)
                              || string.Equals(s.Name, session.Name, StringComparison.OrdinalIgnoreCase),
                Shared = s.Exercises.Count(e => exerciseIds.Contains(e.ExerciseId))
            })
            .Where(x => x.SameWorkout || x.Shared > 0)
            .OrderByDescending(x => x.SameWorkout)
            .ThenByDescending(x => x.Session.StartedAt)
            .Select(x => ToListItem(x.Session))
            .ToList();
    }

    public async Task<SessionComparison> CompareAsync(Guid firstId, Guid secondId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var a = await uow.Sessions.GetAsync(firstId, ct) ?? throw new NotFoundException("Sessão não encontrada.");
        var b = await uow.Sessions.GetAsync(secondId, ct) ?? throw new NotFoundException("Sessão não encontrada.");
        var (older, newer) = a.StartedAt <= b.StartedAt ? (a, b) : (b, a);
        return Compare(older, newer);
    }

    internal static SessionComparison Compare(WorkoutSession older, WorkoutSession newer)
    {
        var order = newer.OrderedExercises.Select(e => e.ExerciseId)
            .Concat(older.OrderedExercises.Select(e => e.ExerciseId))
            .Distinct()
            .ToList();

        var comparisons = new List<ExerciseComparison>();
        foreach (var exerciseId in order)
        {
            var olderItems = older.Exercises.Where(e => e.ExerciseId == exerciseId).ToList();
            var newerItems = newer.Exercises.Where(e => e.ExerciseId == exerciseId).ToList();
            var reference = newerItems.FirstOrDefault() ?? olderItems.First();
            var type = reference.ExerciseType;

            static List<WorkoutSessionSet> WorkSets(List<WorkoutSessionExercise> items) =>
                items.SelectMany(i => i.OrderedSets).Where(s => s.IsCompleted && s.SetType != SetType.Warmup).ToList();

            var olderSets = WorkSets(olderItems);
            var newerSets = WorkSets(newerItems);
            var pairs = new List<SetPair>();
            for (var i = 0; i < Math.Max(olderSets.Count, newerSets.Count); i++)
            {
                var o = i < olderSets.Count ? olderSets[i] : null;
                var n = i < newerSets.Count ? newerSets[i] : null;
                var trend = o is null || n is null
                    ? Trend.None
                    : PerformanceComparer.Compare(type, ToPerformed(o), ToPerformed(n)) switch { > 0 => Trend.Up, < 0 => Trend.Down, _ => Trend.Same };
                pairs.Add(new SetPair(i + 1, Snapshot(o), Snapshot(n), trend));
            }

            var olderVolume = olderItems.Sum(i => i.Volume);
            var newerVolume = newerItems.Sum(i => i.Volume);
            var volumeTrend = olderItems.Count == 0 || newerItems.Count == 0 || !ExerciseMetrics.HasVolume(type)
                ? Trend.None
                : newerVolume > olderVolume ? Trend.Up : newerVolume < olderVolume ? Trend.Down : Trend.Same;
            comparisons.Add(new ExerciseComparison(exerciseId, reference.ExerciseName, type, pairs, olderVolume, newerVolume, volumeTrend));
        }
        return new SessionComparison(ToListItem(older), ToListItem(newer), comparisons);
    }

    public async Task<HistoryFilterOptions> GetFilterOptionsAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var programs = await uow.Programs.ListAsync(null, ct);
        var usage = await uow.Sessions.GetExerciseUsageAsync(ct);
        var groups = await uow.Exercises.GetMuscleGroupsAsync(ct);
        return new HistoryFilterOptions(
            programs.OrderBy(p => p.Status).ThenBy(p => p.Name)
                .Select(p => new NamedId(p.Id, p.Name, Text.Labels.Status(p.Status))).ToList(),
            programs.SelectMany(p => p.Templates.Select(t => new NamedId(t.Id, t.Name, p.Name)))
                .OrderBy(t => t.Detail).ThenBy(t => t.Name).ToList(),
            usage.OrderBy(u => u.Name).Select(u => new NamedId(u.ExerciseId, u.Name, MuscleGroup.NameOf(u.MuscleGroupId))).ToList(),
            groups);
    }

    internal static SessionListItem ToListItem(WorkoutSession s) => new(
        s.Id,
        s.SessionDate,
        s.StartedAt,
        s.Name,
        s.ProgramName,
        s.DurationSeconds,
        s.TotalVolumeKg,
        s.TotalSets,
        s.Exercises.Count,
        s.Exercises.Select(e => e.MuscleGroupId).Distinct().ToList(),
        s.IsSample,
        s.TemplateId,
        s.TemplateLineageId,
        s.TemplateVersionNumber);

    private static PerformedSet ToPerformed(WorkoutSessionSet s) =>
        new(s.SetType, s.WeightKg, s.Reps, s.DurationSeconds, s.DistanceMeters, s.IsCompleted);

    private static SetSnapshot? Snapshot(WorkoutSessionSet? s) =>
        s is null ? null : new SetSnapshot(s.SetNumber, s.SetType, s.WeightKg, s.Reps, s.DurationSeconds, s.DistanceMeters);
}
