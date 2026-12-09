using System.Globalization;
using System.Text;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.Infrastructure.Persistence.Repositories;

internal static class TextSearch
{
    public static string Normalize(string value)
    {
        var decomposed = value.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}

internal sealed class ExerciseRepository(GymTrackDbContext db) : IExerciseRepository
{
    private static readonly StringComparer NameComparer = StringComparer.Create(CultureInfo.GetCultureInfo("pt-BR"), ignoreCase: true);

    public Task<Exercise?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.Exercises
            .Include(e => e.Media)
            .Include(e => e.SecondaryMuscles)
            .Include(e => e.PrimaryMuscleGroup)
            .AsSplitQuery()
            .FirstOrDefaultAsync(e => e.Id == id, ct);

    public async Task<IReadOnlyList<Exercise>> SearchAsync(ExerciseFilter filter, CancellationToken ct = default)
    {
        IQueryable<Exercise> query = db.Exercises.AsNoTracking().Include(e => e.Media).Include(e => e.SecondaryMuscles).AsSplitQuery();
        if (!filter.IncludeArchived) query = query.Where(e => !e.IsArchived);
        if (filter.MuscleGroupId is { } group) query = query.Where(e => e.PrimaryMuscleGroupId == group);
        if (filter.Equipment is { } equipment) query = query.Where(e => e.Equipment == equipment);
        if (filter.FavoritesOnly) query = query.Where(e => e.IsFavorite);
        if (filter.CustomOnly is { } custom) query = query.Where(e => e.IsCustom == custom);

        var list = await query.ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            // Busca sem acentos e sem diferenciar maiúsculas (ex.: "triceps" encontra "Tríceps").
            var terms = TextSearch.Normalize(filter.Search).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            list = list.Where(e =>
            {
                var haystack = TextSearch.Normalize($"{e.Name} {e.NameEn}");
                return terms.All(haystack.Contains);
            }).ToList();
        }
        return list.OrderByDescending(e => e.IsFavorite).ThenBy(e => e.Name, NameComparer).ToList();
    }

    public async Task<IReadOnlyList<Exercise>> GetManyAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        var set = ids.Distinct().ToList();
        if (set.Count == 0) return [];
        return await db.Exercises.AsNoTracking().Include(e => e.Media).Where(e => set.Contains(e.Id)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Exercise>> GetBySeedKeysAsync(IEnumerable<string> keys, CancellationToken ct = default)
    {
        var set = keys.Distinct().ToList();
        return await db.Exercises.AsNoTracking().Include(e => e.Media).Where(e => e.SeedKey != null && set.Contains(e.SeedKey)).ToListAsync(ct);
    }

    public async Task<bool> NameExistsAsync(string name, Guid? exceptId, CancellationToken ct = default)
    {
        var normalized = TextSearch.Normalize(name);
        var names = await db.Exercises.Where(e => !e.IsArchived && e.Id != (exceptId ?? Guid.Empty)).Select(e => e.Name).ToListAsync(ct);
        return names.Any(n => TextSearch.Normalize(n) == normalized);
    }

    public async Task<bool> IsReferencedAsync(Guid id, CancellationToken ct = default) =>
        await db.TemplateExercises.AnyAsync(t => t.ExerciseId == id, ct) || await db.SessionExercises.AnyAsync(s => s.ExerciseId == id, ct);

    public async Task<IReadOnlyList<MuscleGroup>> GetMuscleGroupsAsync(CancellationToken ct = default) =>
        await db.MuscleGroups.AsNoTracking().OrderBy(g => g.SortOrder).ToListAsync(ct);

    public void Add(Exercise exercise) => db.Exercises.Add(exercise);

    public void Remove(Exercise exercise) => db.Exercises.Remove(exercise);

    public void AddMedia(ExerciseMedia media) => db.ExerciseMedia.Add(media);
}

internal sealed class ProgramRepository(GymTrackDbContext db) : IProgramRepository
{
    private IQueryable<TrainingProgram> WithTemplates =>
        db.Programs
            .Include(p => p.Templates).ThenInclude(t => t.Versions).ThenInclude(v => v.Exercises)
            .ThenInclude(e => e.Exercise).ThenInclude(e => e!.Media)
            .AsSplitQuery();

    public async Task<IReadOnlyList<TrainingProgram>> ListAsync(ProgramStatus? status, CancellationToken ct = default)
    {
        var query = db.Programs.AsNoTracking().Include(p => p.Templates).AsQueryable();
        if (status is { } s) query = query.Where(p => p.Status == s);
        return await query.ToListAsync(ct);
    }

    public Task<TrainingProgram?> GetAsync(Guid id, CancellationToken ct = default) =>
        WithTemplates.FirstOrDefaultAsync(p => p.Id == id, ct);

    public Task<TrainingProgram?> GetActiveAsync(CancellationToken ct = default) =>
        WithTemplates.FirstOrDefaultAsync(p => p.Status == ProgramStatus.Active, ct);

    public async Task<IReadOnlyList<TrainingProgram>> GetSamplesAsync(CancellationToken ct = default) =>
        await db.Programs.Where(p => p.IsSample).ToListAsync(ct);

    public async Task<Dictionary<Guid, (int Count, DateOnly? Last)>> GetSessionStatsAsync(CancellationToken ct = default)
    {
        var rows = await db.Sessions.AsNoTracking()
            .Where(s => s.Status == SessionStatus.Completed && s.ProgramId != null)
            .Select(s => new { ProgramId = s.ProgramId!.Value, s.SessionDate })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.ProgramId)
            .ToDictionary(g => g.Key, g => (g.Count(), (DateOnly?)g.Max(r => r.SessionDate)));
    }

    public void Add(TrainingProgram program) => db.Programs.Add(program);

    public void Remove(TrainingProgram program) => db.Programs.Remove(program);
}

internal sealed class TemplateRepository(GymTrackDbContext db) : ITemplateRepository
{
    public Task<WorkoutTemplate?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.Templates
            .Include(t => t.Program)
            .Include(t => t.Versions).ThenInclude(v => v.Exercises).ThenInclude(e => e.Exercise).ThenInclude(e => e!.Media)
            .AsSplitQuery()
            .FirstOrDefaultAsync(t => t.Id == id, ct);

    public Task<WorkoutTemplateVersion?> GetVersionAsync(Guid versionId, CancellationToken ct = default) =>
        db.TemplateVersions
            .Include(v => v.Template)
            .Include(v => v.Exercises).ThenInclude(e => e.Exercise).ThenInclude(e => e!.Media)
            .AsSplitQuery()
            .FirstOrDefaultAsync(v => v.Id == versionId, ct);

    public Task<bool> IsVersionUsedAsync(Guid versionId, CancellationToken ct = default) =>
        db.Sessions.AnyAsync(s => s.TemplateVersionId == versionId, ct);

    public Task<bool> IsTemplateUsedAsync(Guid templateId, CancellationToken ct = default) =>
        db.Sessions.AnyAsync(s => s.TemplateId == templateId, ct);

    public void Add(WorkoutTemplate template) => db.Templates.Add(template);

    public void AddVersion(WorkoutTemplateVersion version) => db.TemplateVersions.Add(version);

    public void AddExercise(WorkoutTemplateExercise exercise) => db.TemplateExercises.Add(exercise);

    public void RemoveExercise(WorkoutTemplateExercise exercise) => db.TemplateExercises.Remove(exercise);

    public void Remove(WorkoutTemplate template) => db.Templates.Remove(template);
}

internal sealed class SessionRepository(GymTrackDbContext db) : ISessionRepository
{
    private IQueryable<WorkoutSession> WithDetails =>
        db.Sessions.Include(s => s.Exercises).ThenInclude(e => e.Sets).AsSplitQuery();

    public Task<WorkoutSession?> GetAsync(Guid id, CancellationToken ct = default) =>
        WithDetails.FirstOrDefaultAsync(s => s.Id == id, ct);

    public Task<WorkoutSession?> GetActiveAsync(CancellationToken ct = default) =>
        WithDetails
            .Where(s => s.Status == SessionStatus.InProgress || s.Status == SessionStatus.Paused)
            .OrderByDescending(s => s.StartedAt)
            .FirstOrDefaultAsync(ct);

    public async Task<WorkoutSession?> GetBySetIdAsync(Guid setId, CancellationToken ct = default)
    {
        var sessionId = await db.SessionSets
            .Where(s => s.Id == setId)
            .Join(db.SessionExercises, s => s.SessionExerciseId, e => e.Id, (s, e) => (Guid?)e.SessionId)
            .FirstOrDefaultAsync(ct);
        return sessionId is { } id ? await GetAsync(id, ct) : null;
    }

    public async Task<WorkoutSession?> GetBySessionExerciseIdAsync(Guid sessionExerciseId, CancellationToken ct = default)
    {
        var sessionId = await db.SessionExercises.Where(e => e.Id == sessionExerciseId).Select(e => (Guid?)e.SessionId).FirstOrDefaultAsync(ct);
        return sessionId is { } id ? await GetAsync(id, ct) : null;
    }

    public async Task<IReadOnlyList<WorkoutSession>> ListCompletedAsync(SessionFilter filter, CancellationToken ct = default) =>
        await Filter(db.Sessions.AsNoTracking().Include(s => s.Exercises), filter)
            .OrderByDescending(s => s.StartedAt)
            .AsSplitQuery()
            .ToListAsync(ct);

    public async Task<IReadOnlyList<WorkoutSession>> ListCompletedWithSetsAsync(SessionFilter filter, CancellationToken ct = default) =>
        await Filter(db.Sessions.AsNoTracking().Include(s => s.Exercises).ThenInclude(e => e.Sets), filter)
            .OrderByDescending(s => s.StartedAt)
            .AsSplitQuery()
            .ToListAsync(ct);

    public async Task<IReadOnlyList<WorkoutSession>> GetSamplesAsync(CancellationToken ct = default) =>
        await db.Sessions.Where(s => s.IsSample).ToListAsync(ct);

    public Task<WorkoutSession?> GetLastCompletedAsync(Guid? programId, CancellationToken ct = default) =>
        db.Sessions.AsNoTracking().Include(s => s.Exercises)
            .Where(s => s.Status == SessionStatus.Completed && (programId == null || s.ProgramId == programId))
            .OrderByDescending(s => s.StartedAt)
            .FirstOrDefaultAsync(ct);

    public Task<WorkoutSession?> GetPreviousSimilarAsync(Guid? lineageId, string name, DateTime before, Guid excludeSessionId, CancellationToken ct = default) =>
        db.Sessions.AsNoTracking()
            .Where(s => s.Status == SessionStatus.Completed && s.Id != excludeSessionId && s.StartedAt < before)
            .Where(s => lineageId != null ? s.TemplateLineageId == lineageId : s.Name == name)
            .OrderByDescending(s => s.StartedAt)
            .FirstOrDefaultAsync(ct);

    public async Task<LastPerformance?> GetLastPerformanceAsync(Guid exerciseId, Guid? excludeSessionId, CancellationToken ct = default)
    {
        var exclude = excludeSessionId ?? Guid.Empty;
        var candidate = await (
                from e in db.SessionExercises
                join s in db.Sessions on e.SessionId equals s.Id
                where e.ExerciseId == exerciseId
                      && s.Status == SessionStatus.Completed
                      && s.Id != exclude
                      && db.SessionSets.Any(x => x.SessionExerciseId == e.Id && x.IsCompleted)
                orderby s.StartedAt descending
                select new { s.Id, s.SessionDate, s.Name })
            .FirstOrDefaultAsync(ct);
        if (candidate is null) return null;

        var sets = await (
                from x in db.SessionSets
                join e in db.SessionExercises on x.SessionExerciseId equals e.Id
                where e.SessionId == candidate.Id && e.ExerciseId == exerciseId && x.IsCompleted
                orderby e.SortOrder, x.SetNumber
                select new PerformedSetDto(x.SetNumber, x.SetType, x.WeightKg, x.Reps, x.DurationSeconds, x.DistanceMeters, x.IsCompleted))
            .ToListAsync(ct);
        return new LastPerformance(candidate.Id, candidate.SessionDate, candidate.Name, sets);
    }

    public async Task<IReadOnlyList<SetRecord>> GetSetRecordsAsync(SetRecordFilter filter, CancellationToken ct = default)
    {
        var query =
            from x in db.SessionSets
            join e in db.SessionExercises on x.SessionExerciseId equals e.Id
            join s in db.Sessions on e.SessionId equals s.Id
            where x.IsCompleted && s.Status == SessionStatus.Completed
            select new { x, e, s };

        if (filter.ExerciseIds is { Count: > 0 } ids)
        {
            var list = ids.ToList();
            query = query.Where(r => list.Contains(r.e.ExerciseId));
        }
        if (filter.From is { } from) query = query.Where(r => r.s.SessionDate >= from);
        if (filter.To is { } to) query = query.Where(r => r.s.SessionDate <= to);

        var rows = await query
            .Select(r => new SetRecord(r.s.Id, r.s.SessionDate, r.s.StartedAt, r.e.Id, r.e.ExerciseId, r.e.ExerciseType,
                r.e.IsUnilateral, r.e.MuscleGroupId, r.x.Id, r.x.SetNumber, r.x.SetType, r.x.WeightKg, r.x.Reps,
                r.x.DurationSeconds, r.x.DistanceMeters))
            .ToListAsync(ct);
        return rows.OrderBy(r => r.StartedAt).ThenBy(r => r.SessionExerciseId).ThenBy(r => r.SetNumber).ToList();
    }

    public async Task<IReadOnlyList<SessionDay>> GetSessionDaysAsync(DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        var query = db.Sessions.AsNoTracking().Where(s => s.Status == SessionStatus.Completed);
        if (from is { } f) query = query.Where(s => s.SessionDate >= f);
        if (to is { } t) query = query.Where(s => s.SessionDate <= t);
        var sessions = await query
            .Select(s => new { s.Id, s.SessionDate, s.TotalSets, s.TotalVolumeKg, s.DurationSeconds })
            .ToListAsync(ct);
        var ids = sessions.Select(s => s.Id).ToList();
        var groups = await db.SessionExercises.AsNoTracking()
            .Where(e => ids.Contains(e.SessionId))
            .Select(e => new { e.SessionId, e.MuscleGroupId })
            .ToListAsync(ct);
        var bySession = groups.GroupBy(g => g.SessionId).ToDictionary(g => g.Key, g => g.Select(x => x.MuscleGroupId).Distinct().ToList());
        return sessions
            .OrderBy(s => s.SessionDate)
            .Select(s => new SessionDay(s.Id, s.SessionDate, s.TotalSets, s.TotalVolumeKg, s.DurationSeconds ?? 0,
                bySession.GetValueOrDefault(s.Id) ?? []))
            .ToList();
    }

    public async Task<IReadOnlyList<ExerciseUsage>> GetExerciseUsageAsync(CancellationToken ct = default)
    {
        var rows = await (
                from e in db.SessionExercises
                join s in db.Sessions on e.SessionId equals s.Id
                where s.Status == SessionStatus.Completed
                select new { e.ExerciseId, SessionId = s.Id, s.SessionDate, s.StartedAt, e.ExerciseName, e.ExerciseType, e.MuscleGroupId })
            .AsNoTracking()
            .ToListAsync(ct);
        var ids = rows.Select(r => r.ExerciseId).Distinct().ToList();
        var current = await db.Exercises.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.Name, x.Type, x.PrimaryMuscleGroupId }).ToDictionaryAsync(x => x.Id, ct);
        return rows.GroupBy(r => r.ExerciseId)
            .Select(g =>
            {
                var latest = g.OrderByDescending(r => r.StartedAt).First();
                var info = current.GetValueOrDefault(g.Key);
                return new ExerciseUsage(g.Key, info?.Name ?? latest.ExerciseName, info?.Type ?? latest.ExerciseType,
                    info?.PrimaryMuscleGroupId ?? latest.MuscleGroupId, g.Select(r => r.SessionId).Distinct().Count(), latest.SessionDate);
            })
            .ToList();
    }

    public void Add(WorkoutSession session) => db.Sessions.Add(session);

    public void Remove(WorkoutSession session) => db.Sessions.Remove(session);

    public void AddExercise(WorkoutSessionExercise exercise) => db.SessionExercises.Add(exercise);

    public void RemoveExercise(WorkoutSessionExercise exercise) => db.SessionExercises.Remove(exercise);

    public void AddSet(WorkoutSessionSet set) => db.SessionSets.Add(set);

    public void RemoveSet(WorkoutSessionSet set) => db.SessionSets.Remove(set);

    private static IQueryable<WorkoutSession> Filter(IQueryable<WorkoutSession> query, SessionFilter f)
    {
        query = query.Where(s => s.Status == SessionStatus.Completed);
        if (f.From is { } from) query = query.Where(s => s.SessionDate >= from);
        if (f.To is { } to) query = query.Where(s => s.SessionDate <= to);
        if (f.ProgramId is { } program) query = query.Where(s => s.ProgramId == program);
        if (f.TemplateId is { } template) query = query.Where(s => s.TemplateId == template);
        if (f.ExerciseId is { } exercise) query = query.Where(s => s.Exercises.Any(e => e.ExerciseId == exercise));
        if (f.MuscleGroupId is { } group) query = query.Where(s => s.Exercises.Any(e => e.MuscleGroupId == group));
        return query;
    }
}

internal sealed class PersonalRecordRepository(GymTrackDbContext db) : IPersonalRecordRepository
{
    public async Task<IReadOnlyList<PersonalRecord>> GetByExercisesAsync(IReadOnlyCollection<Guid> exerciseIds, CancellationToken ct = default)
    {
        var ids = exerciseIds.ToList();
        return await db.PersonalRecords.AsNoTracking().Where(p => ids.Contains(p.ExerciseId)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PersonalRecord>> GetRecentImprovementsAsync(DateOnly since, int take, CancellationToken ct = default)
    {
        var recent = await db.PersonalRecords.AsNoTracking()
            .Where(p => p.PreviousValue != null && p.SessionDate >= since)
            .ToListAsync(ct);
        static int Priority(RecordType t) => t switch
        {
            RecordType.MaxWeight => 0,
            RecordType.MaxEstimatedOneRepMax => 1,
            RecordType.MaxReps or RecordType.MaxDuration or RecordType.MaxDistance => 2,
            RecordType.MaxSessionVolume => 3,
            _ => 4
        };
        return recent.OrderByDescending(p => p.SessionDate).ThenBy(p => Priority(p.RecordType)).Take(take).ToList();
    }

    public async Task<IReadOnlyList<PersonalRecord>> GetBySessionAsync(Guid sessionId, CancellationToken ct = default) =>
        await db.PersonalRecords.AsNoTracking().Where(p => p.SessionId == sessionId).ToListAsync(ct);

    public async Task ReplaceForExercisesAsync(IReadOnlyCollection<Guid> exerciseIds, IEnumerable<PersonalRecord> records, CancellationToken ct = default)
    {
        var ids = exerciseIds.ToList();
        await db.PersonalRecords.Where(p => ids.Contains(p.ExerciseId)).ExecuteDeleteAsync(ct);
        db.PersonalRecords.AddRange(records);
    }

    public async Task ReplaceAllAsync(IEnumerable<PersonalRecord> records, CancellationToken ct = default)
    {
        await db.PersonalRecords.ExecuteDeleteAsync(ct);
        db.PersonalRecords.AddRange(records);
    }
}

internal sealed class SettingsRepository(GymTrackDbContext db) : ISettingsRepository
{
    public async Task<UserSettings> GetAsync(CancellationToken ct = default)
    {
        var settings = await db.Settings.FirstOrDefaultAsync(s => s.Id == UserSettings.SingletonId, ct);
        if (settings is not null) return settings;
        settings = new UserSettings { UpdatedAt = DateTime.UtcNow };
        db.Settings.Add(settings);
        return settings;
    }
}
