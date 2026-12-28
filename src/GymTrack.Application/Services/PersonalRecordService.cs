using GymTrack.Application.Common;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Application.Services;

/// <summary>
/// Recordes pessoais. São dados derivados: recalculados a partir do histórico sempre que uma sessão
/// é finalizada, corrigida ou excluída (e após restaurar um backup).
/// </summary>
public sealed class PersonalRecordService(IUnitOfWorkFactory uowFactory)
{
    /// <summary>Recalcula os recordes dos exercícios informados dentro da unidade de trabalho atual.</summary>
    /// <returns>Recordes superados na sessão de interesse (se informada).</returns>
    internal async Task<IReadOnlyList<RecordEvent>> RebuildForExercisesAsync(
        IUnitOfWork uow, IReadOnlyCollection<Guid> exerciseIds, Guid? sessionOfInterest, CancellationToken ct)
    {
        if (exerciseIds.Count == 0) return [];
        var setRecords = await uow.Sessions.GetSetRecordsAsync(new SetRecordFilter(exerciseIds), ct);
        var timeline = PersonalRecordCalculator.Timeline(setRecords);
        await uow.PersonalRecords.ReplaceForExercisesAsync(exerciseIds, Current(timeline).Select(ToEntity), ct);
        return sessionOfInterest is { } id ? timeline.Where(e => e.SessionId == id && e.IsImprovement).ToList() : [];
    }

    /// <summary>
    /// Recalcula e grava, na unidade de trabalho informada (e na transação dela), os recordes dos exercícios
    /// informados. Usado pela sincronização depois de receber treinos de outro aparelho.
    /// </summary>
    public async Task RebuildForExercisesAsync(IUnitOfWork uow, IReadOnlyCollection<Guid> exerciseIds, CancellationToken ct = default)
    {
        await RebuildForExercisesAsync(uow, exerciseIds, null, ct);
        await uow.SaveChangesAsync(ct);
    }

    public async Task RebuildAllAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        await uow.InTransactionAsync(async c =>
        {
            await RebuildAllAsync(uow, c);
            return true;
        }, ct);
    }

    /// <summary>Recalcula os recordes de cada perfil (depois de restaurar um backup com todos os perfis).</summary>
    public async Task RebuildAllProfilesAsync(CancellationToken ct = default)
    {
        IReadOnlyList<Profile> profiles;
        await using (var uow = await uowFactory.CreateAsync())
            profiles = await uow.Profiles.ListAsync(ct);
        foreach (var profile in profiles)
        {
            await using var uow = await uowFactory.CreateForProfileAsync(profile.Id);
            await uow.InTransactionAsync(async c =>
            {
                await RebuildAllAsync(uow, c);
                return true;
            }, ct);
        }
    }

    internal static async Task RebuildAllAsync(IUnitOfWork uow, CancellationToken ct)
    {
        var setRecords = await uow.Sessions.GetSetRecordsAsync(new SetRecordFilter(), ct);
        var timeline = PersonalRecordCalculator.Timeline(setRecords);
        await uow.PersonalRecords.ReplaceAllAsync(Current(timeline).Select(ToEntity), ct);
        await uow.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<PersonalRecord>> GetForExerciseAsync(Guid exerciseId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.PersonalRecords.GetByExercisesAsync([exerciseId], ct);
    }

    /// <summary>Recordes superados (não primeiras marcas) desde <paramref name="since"/>.</summary>
    public async Task<IReadOnlyList<RecordHighlight>> GetRecentAsync(DateOnly since, int take, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await GetRecentAsync(uow, since, take, ct);
    }

    internal static async Task<IReadOnlyList<RecordHighlight>> GetRecentAsync(IUnitOfWork uow, DateOnly since, int take, CancellationToken ct)
    {
        var recent = await uow.PersonalRecords.GetRecentImprovementsAsync(since, take, ct);
        if (recent.Count == 0) return [];
        var exercises = (await uow.Exercises.GetManyAsync(recent.Select(r => r.ExerciseId).Distinct(), ct)).ToDictionary(e => e.Id);
        return recent
            .Where(r => exercises.ContainsKey(r.ExerciseId))
            .Select(r => new RecordHighlight(r.ExerciseId, exercises[r.ExerciseId].Name, exercises[r.ExerciseId].Type,
                r.RecordType, r.Value, r.WeightKg, r.Reps, r.PreviousValue, r.SessionDate))
            .ToList();
    }

    /// <summary>Recordes superados em uma sessão específica, como eram na data do treino.</summary>
    public async Task<IReadOnlyList<RecordEvent>> GetRecordsAchievedInSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var session = await uow.Sessions.GetAsync(sessionId, ct);
        if (session is null) return [];
        var ids = session.Exercises.Select(e => e.ExerciseId).Distinct().ToList();
        var setRecords = await uow.Sessions.GetSetRecordsAsync(new SetRecordFilter(ids), ct);
        return PersonalRecordCalculator.NewRecordsInSession(setRecords, sessionId);
    }

    public static ExerciseBests ToBests(IEnumerable<PersonalRecord> records)
    {
        var list = records.ToList();
        decimal? Get(RecordType t) => list.FirstOrDefault(r => r.RecordType == t)?.Value;
        return new ExerciseBests(
            Get(RecordType.MaxWeight),
            Get(RecordType.MaxEstimatedOneRepMax),
            list.Where(r => r.RecordType == RecordType.MaxRepsAtWeight && r.WeightKg.HasValue)
                .GroupBy(r => Math.Round(r.WeightKg!.Value, 2))
                .ToDictionary(g => g.Key, g => (int)g.Max(r => r.Value)),
            Get(RecordType.MaxReps) is { } reps ? (int)reps : null,
            Get(RecordType.MaxDuration) is { } d ? (int)d : null);
    }

    private static IEnumerable<RecordEvent> Current(IReadOnlyList<RecordEvent> timeline) =>
        timeline
            .GroupBy(e => (e.ExerciseId, e.Type, Key: e.Type == RecordType.MaxRepsAtWeight ? e.WeightKg : null))
            .Select(g => g.Last());

    private static PersonalRecord ToEntity(RecordEvent e) => new()
    {
        ExerciseId = e.ExerciseId,
        RecordType = e.Type,
        Value = e.Value,
        WeightKg = e.WeightKg,
        Reps = e.Reps,
        PreviousValue = e.PreviousValue,
        SessionId = e.SessionId,
        SetId = e.SetId,
        SessionDate = e.SessionDate,
        AchievedAt = e.AchievedAt
    };
}
