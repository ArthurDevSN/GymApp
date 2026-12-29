using System.Globalization;
using System.Text;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Sync;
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
        // Arquivado e favorito vêm da camada pessoal (o filtro do banco limita a subconsulta ao perfil).
        if (!filter.IncludeArchived) query = query.Where(e => !e.ProfileStates.Any(s => s.IsArchived));
        if (filter.MuscleGroupId is { } group) query = query.Where(e => e.PrimaryMuscleGroupId == group);
        if (filter.Equipment is { } equipment) query = query.Where(e => e.Equipment == equipment);
        if (filter.FavoritesOnly) query = query.Where(e => e.ProfileStates.Any(s => s.IsFavorite));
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
        var names = await db.Exercises
            .Where(e => !e.ProfileStates.Any(s => s.IsArchived) && e.Id != (exceptId ?? Guid.Empty))
            .Select(e => e.Name)
            .ToListAsync(ct);
        return names.Any(n => TextSearch.Normalize(n) == normalized);
    }

    // Decisão sobre uma linha compartilhada: considera as fichas e sessões de todos os perfis (só devolve sim/não).
    // O exercício substituído num treino também conta: o histórico guarda o nome, mas arquivar preserva o vínculo.
    public async Task<bool> IsReferencedAsync(Guid id, CancellationToken ct = default) =>
        await db.TemplateExercises.IgnoreQueryFilters().AnyAsync(t => t.ExerciseId == id, ct)
        || await db.SessionExercises.IgnoreQueryFilters().AnyAsync(s => s.ExerciseId == id || s.ReplacedExerciseId == id, ct);

    public async Task<IReadOnlyList<MuscleGroup>> GetMuscleGroupsAsync(CancellationToken ct = default) =>
        await db.MuscleGroups.AsNoTracking().OrderBy(g => g.SortOrder).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyCollection<int>>> GetSecondaryMusclesAsync(IEnumerable<Guid> exerciseIds, CancellationToken ct = default)
    {
        var ids = exerciseIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, IReadOnlyCollection<int>>();
        var rows = await db.ExerciseSecondaryMuscles.AsNoTracking()
            .Where(m => ids.Contains(m.ExerciseId))
            .Select(m => new { m.ExerciseId, m.MuscleGroupId })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.ExerciseId)
            .ToDictionary(g => g.Key, g => (IReadOnlyCollection<int>)g.Select(r => r.MuscleGroupId).Distinct().ToList());
    }

    public void Add(Exercise exercise) => db.Exercises.Add(exercise);

    public void Remove(Exercise exercise) => db.Exercises.Remove(exercise);

    public void AddMedia(ExerciseMedia media) => db.ExerciseMedia.Add(media);

    public void AddState(ProfileExerciseState state) => db.ProfileExerciseStates.Add(state);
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

    public Task<bool> IsVersionSyncedAsync(Guid versionId, CancellationToken ct = default)
    {
        var name = SyncDocName.Of(SyncDocKind.TemplateVersion, versionId).ToString();
        return db.SyncDocStates.AnyAsync(s => s.Name == name && s.Version > 0, ct);
    }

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

    public async Task<LastPerformance?> GetLastPerformanceAsync(Guid exerciseId, Guid? excludeSessionId, CancellationToken ct = default) =>
        (await GetRecentPerformancesAsync(exerciseId, excludeSessionId, 1, ct)).FirstOrDefault();

    public async Task<IReadOnlyList<LastPerformance>> GetRecentPerformancesAsync(Guid exerciseId, Guid? excludeSessionId, int count, CancellationToken ct = default)
    {
        var exclude = excludeSessionId ?? Guid.Empty;
        // Agrupa por sessão: o mesmo exercício pode aparecer mais de uma vez num treino.
        var candidates = await (
                from e in db.SessionExercises
                join s in db.Sessions on e.SessionId equals s.Id
                where e.ExerciseId == exerciseId
                      && s.Status == SessionStatus.Completed
                      && s.Id != exclude
                      && db.SessionSets.Any(x => x.SessionExerciseId == e.Id && x.IsCompleted)
                group s by new { s.Id, s.SessionDate, s.Name, s.StartedAt } into g
                orderby g.Key.StartedAt descending
                select g.Key)
            .Take(count)
            .ToListAsync(ct);
        if (candidates.Count == 0) return [];
        var chosen = candidates.Select(c => c.Id).ToList();

        var sets = await (
                from x in db.SessionSets
                join e in db.SessionExercises on x.SessionExerciseId equals e.Id
                where chosen.Contains(e.SessionId) && e.ExerciseId == exerciseId && x.IsCompleted
                orderby e.SortOrder, x.SetNumber
                select new { e.SessionId, Set = new PerformedSetDto(x.SetNumber, x.SetType, x.WeightKg, x.Reps, x.DurationSeconds, x.DistanceMeters, x.IsCompleted, x.Rpe, x.Rir) })
            .ToListAsync(ct);
        return candidates
            .Select(c => new LastPerformance(c.Id, c.SessionDate, c.Name, sets.Where(x => x.SessionId == c.Id).Select(x => x.Set).ToList()))
            .ToList();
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
                r.x.DurationSeconds, r.x.DistanceMeters, r.x.Rpe, r.x.Rir))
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

    public async Task<IReadOnlyDictionary<Guid, int>> GetSubstitutionCountsAsync(Guid replacedExerciseId, CancellationToken ct = default) =>
        await db.SessionExercises.AsNoTracking()
            .Where(e => e.ReplacedExerciseId == replacedExerciseId)
            .GroupBy(e => e.ExerciseId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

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

internal sealed class BodyMeasurementRepository(GymTrackDbContext db) : IBodyMeasurementRepository
{
    public Task<BodyMeasurement?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.BodyMeasurements.FirstOrDefaultAsync(x => x.Id == id, ct);

    public async Task<IReadOnlyList<BodyMeasurement>> ListAsync(DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        var query = db.BodyMeasurements.AsNoTracking();
        if (from is { } f) query = query.Where(x => x.MeasuredOn >= f);
        if (to is { } t) query = query.Where(x => x.MeasuredOn <= t);
        return await query.OrderBy(x => x.MeasuredAt).ThenBy(x => x.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<BodyMeasurement>> ListRecentAsync(int take, CancellationToken ct = default) =>
        await db.BodyMeasurements.AsNoTracking()
            .OrderByDescending(x => x.MeasuredAt).ThenByDescending(x => x.Id)
            .Take(take).ToListAsync(ct);

    public Task<BodyMeasurement?> GetLatestAsync(bool bodyFat, CancellationToken ct = default) =>
        db.BodyMeasurements.AsNoTracking()
            .Where(x => bodyFat ? x.BodyFatPercent != null : x.WeightKg != null)
            .OrderByDescending(x => x.MeasuredAt).ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);

    public Task<BodyMeasurement?> GetEarliestAsync(bool bodyFat, CancellationToken ct = default) =>
        db.BodyMeasurements.AsNoTracking()
            .Where(x => bodyFat ? x.BodyFatPercent != null : x.WeightKg != null)
            .OrderBy(x => x.MeasuredAt).ThenBy(x => x.Id)
            .FirstOrDefaultAsync(ct);

    public Task<int> CountAsync(CancellationToken ct = default) => db.BodyMeasurements.CountAsync(ct);

    public async Task<IReadOnlyList<BodyMeasurement>> GetSamplesAsync(CancellationToken ct = default) =>
        await db.BodyMeasurements.Where(x => x.IsSample).ToListAsync(ct);

    public async Task<IReadOnlyList<BodyMeasurement>> ListTrackedAsync(DataSource source, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        await db.BodyMeasurements.Where(x => x.Source == source && x.MeasuredOn >= from && x.MeasuredOn <= to).ToListAsync(ct);

    public Task<int> CountSourceAsync(DataSource source, CancellationToken ct = default) =>
        db.BodyMeasurements.CountAsync(x => x.Source == source, ct);

    // O filtro global limita a exclusão ao perfil desta unidade de trabalho.
    public Task<int> DeleteSourceAsync(DataSource source, CancellationToken ct = default) =>
        db.BodyMeasurements.Where(x => x.Source == source).ExecuteDeleteAsync(ct);

    public void Add(BodyMeasurement measurement) => db.BodyMeasurements.Add(measurement);

    public void Remove(BodyMeasurement measurement) => db.BodyMeasurements.Remove(measurement);
}

internal sealed class BodyCircumferenceRepository(GymTrackDbContext db) : IBodyCircumferenceRepository
{
    public async Task<IReadOnlyList<BodyCircumference>> ListAsync(CancellationToken ct = default) =>
        await db.BodyCircumferences.AsNoTracking()
            .OrderBy(x => x.MeasuredOn).ThenBy(x => x.Site).ThenBy(x => x.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<BodyCircumference>> ListDayAsync(DateOnly day, CancellationToken ct = default) =>
        await db.BodyCircumferences.Where(x => x.MeasuredOn == day).OrderBy(x => x.Site).ToListAsync(ct);

    public Task<int> CountDaysAsync(CancellationToken ct = default) =>
        db.BodyCircumferences.Select(x => x.MeasuredOn).Distinct().CountAsync(ct);

    public void Add(BodyCircumference value) => db.BodyCircumferences.Add(value);

    public void Remove(BodyCircumference value) => db.BodyCircumferences.Remove(value);
}

internal sealed class DailyHealthValueRepository(GymTrackDbContext db) : IDailyHealthValueRepository
{
    public async Task<IReadOnlyList<DailyHealthValue>> ListAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        await db.DailyHealthValues.AsNoTracking()
            .Where(x => x.Date >= from && x.Date <= to)
            .OrderBy(x => x.Date).ThenBy(x => x.Metric).ThenBy(x => x.Source)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<DailyHealthValue>> ListTrackedAsync(DataSource source, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        await db.DailyHealthValues.Where(x => x.Source == source && x.Date >= from && x.Date <= to).ToListAsync(ct);

    public async Task<DateOnly?> GetFirstDateAsync(CancellationToken ct = default) =>
        await db.DailyHealthValues.OrderBy(x => x.Date).Select(x => (DateOnly?)x.Date).FirstOrDefaultAsync(ct);

    public Task<int> CountDaysAsync(CancellationToken ct = default) =>
        db.DailyHealthValues.Select(x => x.Date).Distinct().CountAsync(ct);

    public Task<int> CountSourceDaysAsync(DataSource source, CancellationToken ct = default) =>
        db.DailyHealthValues.Where(x => x.Source == source).Select(x => x.Date).Distinct().CountAsync(ct);

    public async Task<IReadOnlyList<DailyHealthValue>> GetSamplesAsync(CancellationToken ct = default) =>
        await db.DailyHealthValues.Where(x => x.IsSample).ToListAsync(ct);

    public void Add(DailyHealthValue value) => db.DailyHealthValues.Add(value);

    public void Remove(DailyHealthValue value) => db.DailyHealthValues.Remove(value);

    // O filtro global limita a exclusão ao perfil desta unidade de trabalho.
    public Task<int> DeleteSourceAsync(DataSource source, CancellationToken ct = default) =>
        db.DailyHealthValues.Where(x => x.Source == source).ExecuteDeleteAsync(ct);
}

internal sealed class ActivitySessionRepository(GymTrackDbContext db) : IActivitySessionRepository
{
    public Task<ActivitySession?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.ActivitySessions.FirstOrDefaultAsync(x => x.Id == id, ct);

    public async Task<IReadOnlyList<ActivitySession>> ListAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        await db.ActivitySessions.AsNoTracking()
            .Where(x => x.Date >= from && x.Date <= to)
            .OrderByDescending(x => x.StartedAt).ThenBy(x => x.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<ActivitySession>> ListRecentAsync(int take, CancellationToken ct = default) =>
        await db.ActivitySessions.AsNoTracking().OrderByDescending(x => x.StartedAt).ThenBy(x => x.Id).Take(take).ToListAsync(ct);

    public async Task<IReadOnlyList<ActivitySession>> ListTrackedAsync(DataSource source, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        await db.ActivitySessions.Where(x => x.Source == source && x.Date >= from && x.Date <= to).ToListAsync(ct);

    public Task<int> CountAsync(CancellationToken ct = default) => db.ActivitySessions.CountAsync(ct);

    public Task<int> CountSourceAsync(DataSource source, CancellationToken ct = default) =>
        db.ActivitySessions.CountAsync(x => x.Source == source, ct);

    public async Task<IReadOnlyList<ActivitySession>> GetSamplesAsync(CancellationToken ct = default) =>
        await db.ActivitySessions.Where(x => x.IsSample).ToListAsync(ct);

    public void Add(ActivitySession session) => db.ActivitySessions.Add(session);

    public void Remove(ActivitySession session) => db.ActivitySessions.Remove(session);

    public Task<int> DeleteSourceAsync(DataSource source, CancellationToken ct = default) =>
        db.ActivitySessions.Where(x => x.Source == source).ExecuteDeleteAsync(ct);
}

internal sealed class ImportBatchRepository(GymTrackDbContext db) : IImportBatchRepository
{
    public async Task<IReadOnlyList<ImportBatch>> ListRecentAsync(int take, DataSource? source = null, CancellationToken ct = default)
    {
        var query = db.ImportBatches.AsNoTracking();
        if (source is { } s) query = query.Where(x => x.Source == s);
        return await query.OrderByDescending(x => x.StartedAt).ThenByDescending(x => x.Id).Take(take).ToListAsync(ct);
    }

    public void Add(ImportBatch batch) => db.ImportBatches.Add(batch);

    public async Task PruneAsync(int keep, CancellationToken ct = default)
    {
        var cutoff = await db.ImportBatches.OrderByDescending(x => x.StartedAt).ThenByDescending(x => x.Id)
            .Skip(keep).Select(x => (DateTime?)x.StartedAt).FirstOrDefaultAsync(ct);
        if (cutoff is { } oldest)
            await db.ImportBatches.Where(x => x.StartedAt <= oldest).ExecuteDeleteAsync(ct);
    }
}

internal sealed class HealthConnectionRepository(GymTrackDbContext db) : IHealthConnectionRepository
{
    public Task<HealthConnection?> GetAsync(DataSource provider, CancellationToken ct = default) =>
        db.HealthConnections.FirstOrDefaultAsync(x => x.Provider == provider, ct);

    // Exceção ao filtro de perfil (como a verificação de mídia compartilhada): só o id do perfil ligado neste aparelho.
    public async Task<Guid?> FindProfileOnDeviceAsync(DataSource provider, string deviceInstallationId, CancellationToken ct = default) =>
        await db.HealthConnections.IgnoreQueryFilters()
            .Where(x => x.Provider == provider && x.DeviceInstallationId == deviceInstallationId)
            .Select(x => (Guid?)x.ProfileId).FirstOrDefaultAsync(ct);

    public void Add(HealthConnection connection) => db.HealthConnections.Add(connection);

    public void Remove(HealthConnection connection) => db.HealthConnections.Remove(connection);
}

internal sealed class FoodRepository(GymTrackDbContext db) : IFoodRepository
{
    private static readonly StringComparer NameComparer = StringComparer.Create(CultureInfo.GetCultureInfo("pt-BR"), ignoreCase: true);

    public Task<Food?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.Foods.FirstOrDefaultAsync(f => f.Id == id, ct);

    public async Task<IReadOnlyList<Food>> SearchAsync(FoodFilter filter, CancellationToken ct = default)
    {
        IQueryable<Food> query = db.Foods.AsNoTracking();
        // Arquivado e favorito vêm da camada pessoal (o filtro do banco limita a subconsulta ao perfil).
        if (!filter.IncludeArchived) query = query.Where(f => !f.ProfileStates.Any(s => s.IsArchived));
        if (filter.Category is { } category) query = query.Where(f => f.Category == category);
        if (filter.FavoritesOnly) query = query.Where(f => f.ProfileStates.Any(s => s.IsFavorite));
        if (filter.CustomOnly is { } custom) query = query.Where(f => (f.OwnerProfileId != null) == custom);

        var list = await query.ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            // Busca sem acentos e sem diferenciar maiúsculas (ex.: "feijao" encontra "Feijão carioca").
            var terms = TextSearch.Normalize(filter.Search).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            list = list.Where(f =>
            {
                var haystack = TextSearch.Normalize($"{f.Name} {f.Description}");
                return terms.All(haystack.Contains);
            }).ToList();
        }
        return list.OrderByDescending(f => f.IsFavorite).ThenBy(f => f.Name, NameComparer).ToList();
    }

    public async Task<IReadOnlyList<Food>> GetManyAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        var set = ids.Distinct().ToList();
        if (set.Count == 0) return [];
        return await db.Foods.AsNoTracking().Where(f => set.Contains(f.Id)).ToListAsync(ct);
    }

    public async Task<bool> CustomNameExistsAsync(string name, Guid? exceptId, CancellationToken ct = default)
    {
        var normalized = TextSearch.Normalize(name);
        var names = await db.Foods
            .Where(f => f.OwnerProfileId != null && !f.ProfileStates.Any(s => s.IsArchived) && f.Id != (exceptId ?? Guid.Empty))
            .Select(f => f.Name)
            .ToListAsync(ct);
        return names.Any(n => TextSearch.Normalize(n) == normalized);
    }

    // Decisão sobre uma linha que pode ser compartilhada: considera o diário e as refeições favoritas de todos os
    // perfis (só devolve sim/não).
    public async Task<bool> IsReferencedAsync(Guid id, CancellationToken ct = default) =>
        await db.FoodEntries.IgnoreQueryFilters().AnyAsync(e => e.FoodId == id, ct)
        || await db.FavoriteMealItems.IgnoreQueryFilters().AnyAsync(i => i.FoodId == id, ct);

    public async Task<IReadOnlyList<Guid>> GetRecentIdsAsync(int take, CancellationToken ct = default) =>
        await db.FoodEntries
            .GroupBy(e => e.FoodId)
            .Select(g => new { FoodId = g.Key, Last = g.Max(e => e.CreatedAt) })
            .OrderByDescending(x => x.Last)
            .Take(take)
            .Select(x => x.FoodId)
            .ToListAsync(ct);

    public Task<int> CountCustomAsync(CancellationToken ct = default) => db.Foods.CountAsync(f => f.OwnerProfileId != null, ct);

    public void Add(Food food) => db.Foods.Add(food);

    public void Remove(Food food) => db.Foods.Remove(food);

    public void AddState(ProfileFoodState state) => db.ProfileFoodStates.Add(state);

    public void RemoveState(ProfileFoodState state) => db.ProfileFoodStates.Remove(state);
}

internal sealed class FoodEntryRepository(GymTrackDbContext db) : IFoodEntryRepository
{
    public Task<FoodEntry?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.FoodEntries.FirstOrDefaultAsync(e => e.Id == id, ct);

    public async Task<IReadOnlyList<FoodEntry>> ListAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        await db.FoodEntries.AsNoTracking()
            .Where(e => e.Date >= from && e.Date <= to)
            .OrderBy(e => e.Date).ThenBy(e => e.Meal).ThenBy(e => e.SortOrder).ThenBy(e => e.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FoodEntry>> ListMealAsync(DateOnly date, MealType meal, CancellationToken ct = default) =>
        await db.FoodEntries
            .Where(e => e.Date == date && e.Meal == meal)
            .OrderBy(e => e.SortOrder).ThenBy(e => e.Id)
            .ToListAsync(ct);

    public async Task<int> GetLastSortOrderAsync(DateOnly date, MealType meal, CancellationToken ct = default) =>
        await db.FoodEntries.Where(e => e.Date == date && e.Meal == meal).MaxAsync(e => (int?)e.SortOrder, ct) ?? -1;

    public Task<int> CountMealAsync(DateOnly date, MealType meal, CancellationToken ct = default) =>
        db.FoodEntries.CountAsync(e => e.Date == date && e.Meal == meal, ct);

    public Task<int> CountByFoodAsync(Guid foodId, CancellationToken ct = default) =>
        db.FoodEntries.CountAsync(e => e.FoodId == foodId, ct);

    public async Task<IReadOnlyList<FoodEntry>> ListByFoodTrackedAsync(Guid foodId, CancellationToken ct = default) =>
        await db.FoodEntries.Where(e => e.FoodId == foodId).ToListAsync(ct);

    public async Task<DateOnly?> GetFirstDateAsync(CancellationToken ct = default) =>
        await db.FoodEntries.OrderBy(e => e.Date).Select(e => (DateOnly?)e.Date).FirstOrDefaultAsync(ct);

    public Task<int> CountDaysAsync(CancellationToken ct = default) =>
        db.FoodEntries.Select(e => e.Date).Distinct().CountAsync(ct);

    public void Add(FoodEntry entry) => db.FoodEntries.Add(entry);

    public void Remove(FoodEntry entry) => db.FoodEntries.Remove(entry);
}

internal sealed class FavoriteMealRepository(GymTrackDbContext db) : IFavoriteMealRepository
{
    private static readonly StringComparer NameComparer = StringComparer.Create(CultureInfo.GetCultureInfo("pt-BR"), ignoreCase: true);

    private IQueryable<FavoriteMeal> WithItems =>
        db.FavoriteMeals.Include(m => m.Items).ThenInclude(i => i.Food).AsSplitQuery();

    public async Task<IReadOnlyList<FavoriteMeal>> ListAsync(CancellationToken ct = default)
    {
        var list = await WithItems.AsNoTracking().ToListAsync(ct);
        return list.OrderBy(m => m.Name, NameComparer).ToList();
    }

    public Task<FavoriteMeal?> GetAsync(Guid id, CancellationToken ct = default) =>
        WithItems.FirstOrDefaultAsync(m => m.Id == id, ct);

    public async Task<bool> NameExistsAsync(string name, Guid? exceptId, CancellationToken ct = default)
    {
        var normalized = TextSearch.Normalize(name);
        var names = await db.FavoriteMeals.Where(m => m.Id != (exceptId ?? Guid.Empty)).Select(m => m.Name).ToListAsync(ct);
        return names.Any(n => TextSearch.Normalize(n) == normalized);
    }

    public Task<bool> UsesFoodAsync(Guid foodId, CancellationToken ct = default) =>
        db.FavoriteMealItems.AnyAsync(i => i.FoodId == foodId, ct);

    public void Add(FavoriteMeal meal) => db.FavoriteMeals.Add(meal);

    public void Remove(FavoriteMeal meal) => db.FavoriteMeals.Remove(meal);
}

internal sealed class TrainingCycleRepository(GymTrackDbContext db) : ITrainingCycleRepository
{
    public Task<TrainingCycle?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.TrainingCycles.Include(c => c.Phases).FirstOrDefaultAsync(c => c.Id == id, ct);

    public async Task<IReadOnlyList<TrainingCycle>> ListAsync(CancellationToken ct = default) =>
        await db.TrainingCycles.AsNoTracking().Include(c => c.Phases)
            .OrderByDescending(c => c.StartDate).ThenByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<TrainingCycle>> GetSamplesAsync(CancellationToken ct = default) =>
        await db.TrainingCycles.Include(c => c.Phases).Where(c => c.IsSample).ToListAsync(ct);

    public void Add(TrainingCycle cycle) => db.TrainingCycles.Add(cycle);

    public void Remove(TrainingCycle cycle) => db.TrainingCycles.Remove(cycle);

    public void AddPhase(TrainingCyclePhase phase) => db.TrainingCyclePhases.Add(phase);

    public void RemovePhase(TrainingCyclePhase phase) => db.TrainingCyclePhases.Remove(phase);
}

internal sealed class ReminderRepository(GymTrackDbContext db) : IReminderRepository
{
    public async Task<IReadOnlyList<Reminder>> ListAsync(CancellationToken ct = default) =>
        await db.Reminders.OrderBy(r => r.Kind).ThenBy(r => r.Meal).ToListAsync(ct);

    public void Add(Reminder reminder) => db.Reminders.Add(reminder);
}

internal sealed class WaterEntryRepository(GymTrackDbContext db) : IWaterEntryRepository
{
    public Task<WaterEntry?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.WaterEntries.FirstOrDefaultAsync(e => e.Id == id, ct);

    public async Task<IReadOnlyList<WaterEntry>> ListAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        await db.WaterEntries.AsNoTracking()
            .Where(e => e.Date >= from && e.Date <= to)
            .OrderBy(e => e.Date).ThenBy(e => e.LoggedAt).ThenBy(e => e.Id)
            .ToListAsync(ct);

    public Task<int> CountDaysAsync(CancellationToken ct = default) =>
        db.WaterEntries.Select(e => e.Date).Distinct().CountAsync(ct);

    public async Task<IReadOnlyList<WaterEntry>> GetSamplesAsync(CancellationToken ct = default) =>
        await db.WaterEntries.Where(e => e.IsSample).ToListAsync(ct);

    public void Add(WaterEntry entry) => db.WaterEntries.Add(entry);

    public void Remove(WaterEntry entry) => db.WaterEntries.Remove(entry);
}

internal sealed class ProgressPhotoRepository(GymTrackDbContext db) : IProgressPhotoRepository
{
    public Task<ProgressPhoto?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.ProgressPhotos.FirstOrDefaultAsync(x => x.Id == id, ct);

    public async Task<IReadOnlyList<ProgressPhoto>> ListAsync(PhotoCategory? category, CancellationToken ct = default)
    {
        var query = db.ProgressPhotos.AsNoTracking();
        if (category is { } c) query = query.Where(x => x.Category == c);
        return await query.OrderByDescending(x => x.TakenOn).ThenBy(x => x.Category).ThenByDescending(x => x.CreatedAt).ToListAsync(ct);
    }

    public Task<int> CountAsync(CancellationToken ct = default) => db.ProgressPhotos.CountAsync(ct);

    public void Add(ProgressPhoto photo) => db.ProgressPhotos.Add(photo);

    public void Remove(ProgressPhoto photo) => db.ProgressPhotos.Remove(photo);
}

internal sealed class SettingsRepository(GymTrackDbContext db) : ISettingsRepository
{
    public async Task<ProfileSettings> GetAsync(CancellationToken ct = default)
    {
        if (db.ProfileId is not { } profileId)
            throw new InvalidOperationException("Nenhum perfil ativo: as preferências pertencem a um perfil.");
        var settings = await db.ProfileSettings.FirstOrDefaultAsync(ct);
        if (settings is not null) return settings;
        settings = new ProfileSettings { ProfileId = profileId, UpdatedAt = DateTime.UtcNow };
        db.ProfileSettings.Add(settings);
        return settings;
    }

    public async Task<DeviceSettings> GetDeviceAsync(CancellationToken ct = default)
    {
        var settings = await db.Settings.FirstOrDefaultAsync(s => s.Id == DeviceSettings.SingletonId, ct);
        if (settings is not null) return settings;
        settings = new DeviceSettings { UpdatedAt = DateTime.UtcNow };
        db.Settings.Add(settings);
        return settings;
    }
}

internal sealed class ProfileRepository(GymTrackDbContext db) : IProfileRepository
{
    private static readonly StringComparer NameComparer = StringComparer.Create(CultureInfo.GetCultureInfo("pt-BR"), ignoreCase: true);

    public async Task<IReadOnlyList<Profile>> ListAsync(CancellationToken ct = default)
    {
        var list = await db.Profiles.AsNoTracking().ToListAsync(ct);
        // Perfis reais primeiro (pela ordem de criação), o de exemplo por último.
        return list.OrderBy(p => p.IsSample).ThenBy(p => p.CreatedAt).ThenBy(p => p.Name, NameComparer).ToList();
    }

    public Task<Profile?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.Profiles.FirstOrDefaultAsync(p => p.Id == id, ct);

    public async Task<bool> NameExistsAsync(string name, Guid? exceptId, CancellationToken ct = default)
    {
        var normalized = TextSearch.Normalize(name);
        var names = await db.Profiles.Where(p => p.Id != (exceptId ?? Guid.Empty)).Select(p => p.Name).ToListAsync(ct);
        return names.Any(n => TextSearch.Normalize(n) == normalized);
    }

    // Exceção explícita ao filtro: contagem de outro perfil para a confirmação de exclusão (só números).
    public async Task<ProfileDataCounts> CountDataAsync(Guid profileId, CancellationToken ct = default) => new(
        await db.Programs.IgnoreQueryFilters().CountAsync(p => p.ProfileId == profileId, ct),
        await db.Sessions.IgnoreQueryFilters().CountAsync(s => s.ProfileId == profileId && s.Status == SessionStatus.Completed, ct),
        await db.Exercises.IgnoreQueryFilters().CountAsync(e => e.OwnerProfileId == profileId, ct),
        await db.BodyMeasurements.IgnoreQueryFilters().CountAsync(m => m.ProfileId == profileId, ct),
        await db.BodyCircumferences.IgnoreQueryFilters().Where(m => m.ProfileId == profileId).Select(m => m.MeasuredOn).Distinct().CountAsync(ct),
        await db.ProgressPhotos.IgnoreQueryFilters().CountAsync(p => p.ProfileId == profileId, ct),
        await db.DailyHealthValues.IgnoreQueryFilters().Where(v => v.ProfileId == profileId).Select(v => v.Date).Distinct().CountAsync(ct),
        await db.ActivitySessions.IgnoreQueryFilters().CountAsync(a => a.ProfileId == profileId, ct),
        await db.FoodEntries.IgnoreQueryFilters().Where(e => e.ProfileId == profileId).Select(e => e.Date).Distinct().CountAsync(ct),
        await db.Foods.IgnoreQueryFilters().CountAsync(f => f.OwnerProfileId == profileId, ct),
        await db.WaterEntries.IgnoreQueryFilters().Where(e => e.ProfileId == profileId).Select(e => e.Date).Distinct().CountAsync(ct));

    public void Add(Profile profile) => db.Profiles.Add(profile);

    public void AddSettings(ProfileSettings settings) => db.ProfileSettings.Add(settings);

    // Exclusão definitiva (D4): exceção explícita ao filtro, com o perfil sempre no critério. A ordem respeita
    // as chaves estrangeiras (Restrict entre exercícios e sessões/fichas); chame dentro de uma transação.
    public async Task<IReadOnlyList<string>> DeleteWithAllDataAsync(Guid profileId, CancellationToken ct = default)
    {
        var photo = await db.Profiles.Where(p => p.Id == profileId).Select(p => p.PhotoPath).FirstOrDefaultAsync(ct);
        var mediaPaths = await db.ExerciseMedia.IgnoreQueryFilters()
            .Where(m => m.OwnerProfileId == profileId).Select(m => m.Path).ToListAsync(ct);
        var snapshotPaths = await db.SessionExercises.IgnoreQueryFilters()
            .Where(e => e.ProfileId == profileId && e.ImagePath != null).Select(e => e.ImagePath!).Distinct().ToListAsync(ct);
        var progressPhotoPaths = await db.ProgressPhotos.IgnoreQueryFilters()
            .Where(p => p.ProfileId == profileId).Select(p => p.FilePath).ToListAsync(ct);

        // Estado da sincronização deste aparelho (a cópia na conta não é apagada: outros aparelhos podem usá-la).
        await db.SyncPendingDocuments.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.SyncDocStates.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.SyncLinks.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.PersonalRecords.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.BodyMeasurements.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.BodyCircumferences.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.ProgressPhotos.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.DailyHealthValues.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.ActivitySessions.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.ImportBatches.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.HealthConnections.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.FoodEntries.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.FavoriteMealItems.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.FavoriteMeals.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.WaterEntries.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.ProfileFoodStates.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.SessionSets.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.SessionExercises.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.Sessions.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.Reminders.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.TrainingCyclePhases.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.TrainingCycles.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.TemplateExercises.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.TemplateVersions.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.Templates.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.Programs.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.ProfileExerciseStates.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.ProfileSettings.IgnoreQueryFilters().Where(x => x.ProfileId == profileId).ExecuteDeleteAsync(ct);
        // Outro perfil não enxerga estas mídias, mas a referência é anulada por segurança antes de apagá-las.
        await db.ProfileExerciseStates.IgnoreQueryFilters()
            .Where(x => x.PreferredMediaId != null && db.ExerciseMedia.IgnoreQueryFilters()
                .Any(m => m.Id == x.PreferredMediaId && m.OwnerProfileId == profileId))
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.PreferredMediaId, (Guid?)null), ct);
        await db.ExerciseMedia.IgnoreQueryFilters()
            .Where(m => m.OwnerProfileId == profileId || db.Exercises.IgnoreQueryFilters().Any(e => e.Id == m.ExerciseId && e.OwnerProfileId == profileId))
            .ExecuteDeleteAsync(ct);
        await db.ExerciseSecondaryMuscles
            .Where(x => db.Exercises.IgnoreQueryFilters().Any(e => e.Id == x.ExerciseId && e.OwnerProfileId == profileId))
            .ExecuteDeleteAsync(ct);
        await db.Exercises.IgnoreQueryFilters().Where(e => e.OwnerProfileId == profileId).ExecuteDeleteAsync(ct);
        // Alimentos personalizados: a camada pessoal de outro perfil (que nem os enxerga) sai junto, por segurança.
        await db.ProfileFoodStates.IgnoreQueryFilters()
            .Where(x => db.Foods.IgnoreQueryFilters().Any(f => f.Id == x.FoodId && f.OwnerProfileId == profileId))
            .ExecuteDeleteAsync(ct);
        await db.Foods.IgnoreQueryFilters().Where(f => f.OwnerProfileId == profileId).ExecuteDeleteAsync(ct);
        await db.Settings.Where(s => s.ActiveProfileId == profileId)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.ActiveProfileId, (Guid?)null), ct);
        await db.Profiles.Where(p => p.Id == profileId).ExecuteDeleteAsync(ct);

        return mediaPaths.Concat(snapshotPaths).Concat(progressPhotoPaths).Append(photo).OfType<string>().Distinct().ToList();
    }

    // Decisão sobre arquivo compartilhado: procura o caminho em todos os perfis (só devolve sim/não).
    public async Task<bool> IsMediaReferencedAsync(string relativePath, CancellationToken ct = default) =>
        await db.Profiles.AnyAsync(p => p.PhotoPath == relativePath, ct)
        || await db.ExerciseMedia.IgnoreQueryFilters().AnyAsync(m => m.Path == relativePath, ct)
        || await db.SessionExercises.IgnoreQueryFilters().AnyAsync(e => e.ImagePath == relativePath, ct)
        || await db.ProgressPhotos.IgnoreQueryFilters().AnyAsync(p => p.FilePath == relativePath, ct);
}
