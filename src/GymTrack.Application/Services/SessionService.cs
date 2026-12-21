using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Domain.Common;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>
/// Execução de treinos. Cada alteração é persistida imediatamente (salvamento automático), o que permite
/// recuperar a sessão após um fechamento inesperado do aplicativo.
/// </summary>
public sealed class SessionService(IUnitOfWorkFactory uowFactory, IClock clock, PersonalRecordService records)
{
    public async Task<WorkoutSession?> GetActiveAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Sessions.GetActiveAsync(ct);
    }

    public async Task<WorkoutSession?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Sessions.GetAsync(id, ct);
    }

    public async Task<Guid> StartFromTemplateAsync(Guid templateId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        if (await uow.Sessions.GetActiveAsync(ct) is { } active)
            throw new ActiveSessionExistsException(active.Id);

        var template = await uow.Templates.GetAsync(templateId, ct) ?? throw new NotFoundException("Ficha não encontrada.");
        var version = template.CurrentVersion;
        if (version is null || version.Exercises.Count == 0)
            throw new DomainException("Adicione exercícios à ficha antes de iniciar o treino.");
        var settings = await uow.Settings.GetAsync(ct);

        var now = clock.UtcNow;
        var session = new WorkoutSession
        {
            ProgramId = template.ProgramId,
            ProgramName = template.Program?.Name,
            TemplateId = template.Id,
            TemplateVersionId = version.Id,
            TemplateLineageId = template.LineageId,
            TemplateVersionNumber = version.VersionNumber,
            Name = template.Name,
            SessionDate = clock.Today,
            StartedAt = now,
            Status = SessionStatus.InProgress,
            CreatedAt = now,
            UpdatedAt = now
        };

        var order = 0;
        foreach (var planned in version.OrderedExercises)
        {
            var exercise = planned.Exercise ?? throw new DomainException("Exercício da ficha não encontrado.");
            var last = await uow.Sessions.GetLastPerformanceAsync(exercise.Id, null, ct);
            var item = CreateSessionExercise(session.Id, exercise, order++, settings.DefaultRestSeconds);
            item.TemplateExerciseId = planned.Id;
            item.PlannedSets = planned.PlannedSets;
            item.WarmupSets = planned.WarmupSets;
            item.RepsMin = planned.RepsMin;
            item.RepsMax = planned.RepsMax;
            item.PlannedDurationSeconds = planned.DurationSeconds;
            item.SuggestedWeightKg = planned.SuggestedWeightKg;
            item.RestSeconds = planned.RestSeconds;
            item.PlannedNotes = planned.Notes;
            item.Sets.AddRange(BuildSets(item, last));
            session.Exercises.Add(item);
        }

        uow.Sessions.Add(session);
        await uow.SaveChangesAsync(ct);
        return session.Id;
    }

    /// <summary>Treino livre (sem ficha): os exercícios são adicionados durante a sessão.</summary>
    public async Task<Guid> StartEmptyAsync(string? name = null, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        if (await uow.Sessions.GetActiveAsync(ct) is { } active)
            throw new ActiveSessionExistsException(active.Id);
        var now = clock.UtcNow;
        var session = new WorkoutSession
        {
            Name = string.IsNullOrWhiteSpace(name) ? "Treino livre" : name.Trim(),
            SessionDate = clock.Today,
            StartedAt = now,
            Status = SessionStatus.InProgress,
            CreatedAt = now,
            UpdatedAt = now
        };
        uow.Sessions.Add(session);
        await uow.SaveChangesAsync(ct);
        return session.Id;
    }

    public async Task<LastPerformance?> GetLastPerformanceAsync(Guid exerciseId, Guid? excludeSessionId = null, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Sessions.GetLastPerformanceAsync(exerciseId, excludeSessionId, ct);
    }

    /// <summary>Último desempenho, sugestão de carga e recordes atuais de cada exercício da sessão.</summary>
    public async Task<IReadOnlyDictionary<Guid, ExerciseContext>> GetExerciseContextsAsync(Guid sessionId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var session = await uow.Sessions.GetAsync(sessionId, ct) ?? throw new NotFoundException("Sessão não encontrada.");
        var settings = await uow.Settings.GetAsync(ct);
        var exerciseIds = session.Exercises.Select(e => e.ExerciseId).Distinct().ToList();
        var prs = await uow.PersonalRecords.GetByExercisesAsync(exerciseIds, ct);
        // Duas últimas sessões de cada exercício (dupla progressão) e a tendência das últimas 8 semanas (aviso de platô ou queda).
        var recentByExercise = new Dictionary<Guid, IReadOnlyList<LastPerformance>>();
        foreach (var id in exerciseIds)
            recentByExercise[id] = await uow.Sessions.GetRecentPerformancesAsync(id, session.Id, 2, ct);
        var today = clock.Today;
        var trendRecords = exerciseIds.Count == 0 ? [] : await uow.Sessions.GetSetRecordsAsync(
            new SetRecordFilter(exerciseIds, today.AddDays(-(PlateauDetectionCalculator.WindowDays - 1)), today), ct);
        var trends = trendRecords.GroupBy(r => r.ExerciseId)
            .ToDictionary(g => g.Key, g => PlateauDetectionCalculator.Analyze(g.Key, g, today).Status);

        var result = new Dictionary<Guid, ExerciseContext>();
        foreach (var item in session.Exercises)
        {
            var recent = recentByExercise[item.ExerciseId];
            var last = recent.Count > 0 ? recent[0] : null;
            var suggestion = LoadSuggestionCalculator.Suggest(new ProgressionInput(item.ExerciseType, item.RepsMin, item.RepsMax,
                item.SuggestedWeightKg, recent.Select(p => p.ToPerformedSets()).ToList(), settings.WeightIncrementKg,
                trends.GetValueOrDefault(item.ExerciseId)));
            result[item.Id] = new ExerciseContext(item.Id, item.ExerciseId, last, suggestion,
                PersonalRecordService.ToBests(prs.Where(p => p.ExerciseId == item.ExerciseId)));
        }
        return result;
    }

    public async Task UpdateSetAsync(SetUpdate update, CancellationToken ct = default)
    {
        ValidateSet(update);
        await using var uow = await uowFactory.CreateAsync();
        await uow.InTransactionAsync(async c =>
        {
            var session = await uow.Sessions.GetBySetIdAsync(update.SetId, c) ?? throw new NotFoundException("Série não encontrada.");
            var (item, set) = FindSet(session, update.SetId);
            set.Reps = update.Reps;
            set.WeightKg = update.WeightKg;
            set.DurationSeconds = update.DurationSeconds;
            set.DistanceMeters = update.DistanceMeters;
            set.Rpe = update.Rpe;
            set.Rir = update.Rir;
            set.SetType = update.SetType;
            set.Notes = update.Notes.NullIfBlank();
            await SaveAndRecalculateAsync(uow, session, [item.ExerciseId], c);
            return true;
        }, ct);
    }

    public async Task<SetCompletionResult> SetCompletedAsync(Guid setId, bool completed, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.InTransactionAsync(async c =>
        {
            var session = await uow.Sessions.GetBySetIdAsync(setId, c) ?? throw new NotFoundException("Série não encontrada.");
            var (item, set) = FindSet(session, setId);
            if (completed)
            {
                if (ExerciseMetrics.UsesReps(item.ExerciseType) && set.Reps is null)
                    set.Reps = set.TargetReps ?? throw new ValidationException(["Informe as repetições antes de concluir a série."]);
                if (ExerciseMetrics.UsesDuration(item.ExerciseType) && set.DurationSeconds is null)
                    set.DurationSeconds = item.PlannedDurationSeconds ?? throw new ValidationException(["Informe a duração antes de concluir a série."]);
            }
            set.IsCompleted = completed;
            set.CompletedAt = completed ? clock.UtcNow : null;
            await SaveAndRecalculateAsync(uow, session, [item.ExerciseId], c);
            return new SetCompletionResult(completed, item.RestSeconds);
        }, ct);
    }

    /// <summary>Adiciona uma série apenas nesta sessão (a ficha original não é alterada).</summary>
    public async Task<WorkoutSessionSet> AddSetAsync(Guid sessionExerciseId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var session = await uow.Sessions.GetBySessionExerciseIdAsync(sessionExerciseId, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        var item = session.Exercises.First(e => e.Id == sessionExerciseId);
        var last = item.OrderedSets.LastOrDefault();
        var set = new WorkoutSessionSet
        {
            SessionExerciseId = item.Id,
            SetNumber = (last?.SetNumber ?? 0) + 1,
            SetType = last is null || last.SetType == SetType.Warmup ? SetType.Working : last.SetType,
            TargetReps = last?.TargetReps ?? item.RepsMax ?? item.RepsMin,
            TargetWeightKg = last?.TargetWeightKg ?? item.SuggestedWeightKg,
            Reps = last?.Reps ?? item.RepsMax ?? item.RepsMin,
            WeightKg = last?.WeightKg ?? item.SuggestedWeightKg,
            DurationSeconds = last?.DurationSeconds ?? item.PlannedDurationSeconds,
            DistanceMeters = last?.DistanceMeters
        };
        uow.Sessions.AddSet(set);
        session.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        return set;
    }

    public async Task RemoveSetAsync(Guid setId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        await uow.InTransactionAsync(async c =>
        {
            var session = await uow.Sessions.GetBySetIdAsync(setId, c) ?? throw new NotFoundException("Série não encontrada.");
            var (item, set) = FindSet(session, setId);
            uow.Sessions.RemoveSet(set);
            item.Sets.Remove(set);
            var number = 1;
            foreach (var s in item.OrderedSets) s.SetNumber = number++;
            await SaveAndRecalculateAsync(uow, session, [item.ExerciseId], c);
            return true;
        }, ct);
    }

    public async Task<Guid> AddExerciseAsync(Guid sessionId, Guid exerciseId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var session = await uow.Sessions.GetAsync(sessionId, ct) ?? throw new NotFoundException("Sessão não encontrada.");
        var exercise = await uow.Exercises.GetAsync(exerciseId, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        var settings = await uow.Settings.GetAsync(ct);
        var last = await uow.Sessions.GetLastPerformanceAsync(exerciseId, session.Id, ct);
        var order = session.Exercises.Count == 0 ? 0 : session.Exercises.Max(e => e.SortOrder) + 1;
        var item = CreateSessionExercise(session.Id, exercise, order, settings.DefaultRestSeconds);
        item.PlannedSets = Math.Max(1, last?.Sets.Count(s => s.SetType != SetType.Warmup) ?? 3);
        item.Sets.AddRange(BuildSets(item, last));
        uow.Sessions.AddExercise(item);
        session.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        return item.Id;
    }

    public async Task RemoveExerciseAsync(Guid sessionExerciseId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        await uow.InTransactionAsync(async c =>
        {
            var session = await uow.Sessions.GetBySessionExerciseIdAsync(sessionExerciseId, c) ?? throw new NotFoundException("Exercício não encontrado.");
            var item = session.Exercises.First(e => e.Id == sessionExerciseId);
            uow.Sessions.RemoveExercise(item);
            session.Exercises.Remove(item);
            var order = 0;
            foreach (var e in session.OrderedExercises) e.SortOrder = order++;
            await SaveAndRecalculateAsync(uow, session, [item.ExerciseId], c);
            return true;
        }, ct);
    }

    public async Task MoveExerciseAsync(Guid sessionExerciseId, int delta, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var session = await uow.Sessions.GetBySessionExerciseIdAsync(sessionExerciseId, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        var ordered = session.OrderedExercises.ToList();
        var index = ordered.FindIndex(e => e.Id == sessionExerciseId);
        var target = Math.Clamp(index + delta, 0, ordered.Count - 1);
        if (target == index) return;
        var moved = ordered[index];
        ordered.RemoveAt(index);
        ordered.Insert(target, moved);
        for (var i = 0; i < ordered.Count; i++) ordered[i].SortOrder = i;
        session.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
    }

    public async Task UpdateExerciseAsync(Guid sessionExerciseId, string? notes, int restSeconds, CancellationToken ct = default)
    {
        new Validator().MaxLength(notes, "Observações", 1000).Range(restSeconds, "Descanso (s)", 0, 1800).ThrowIfInvalid();
        await using var uow = await uowFactory.CreateAsync();
        var session = await uow.Sessions.GetBySessionExerciseIdAsync(sessionExerciseId, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        var item = session.Exercises.First(e => e.Id == sessionExerciseId);
        item.Notes = notes.NullIfBlank();
        item.RestSeconds = restSeconds;
        session.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
    }

    public async Task UpdateNotesAsync(Guid sessionId, string? notes, CancellationToken ct = default)
    {
        new Validator().MaxLength(notes, "Observações", 2000).ThrowIfInvalid();
        await using var uow = await uowFactory.CreateAsync();
        var session = await uow.Sessions.GetAsync(sessionId, ct) ?? throw new NotFoundException("Sessão não encontrada.");
        session.Notes = notes.NullIfBlank();
        session.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
    }

    public async Task PauseAsync(Guid sessionId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var session = await uow.Sessions.GetAsync(sessionId, ct) ?? throw new NotFoundException("Sessão não encontrada.");
        session.Pause(clock.UtcNow);
        await uow.SaveChangesAsync(ct);
    }

    public async Task ResumeAsync(Guid sessionId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var session = await uow.Sessions.GetAsync(sessionId, ct) ?? throw new NotFoundException("Sessão não encontrada.");
        session.Resume(clock.UtcNow);
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Finaliza a sessão: calcula duração e totais, atualiza recordes pessoais e compara com o treino anterior da mesma ficha.
    /// </summary>
    /// <param name="endedAtUtc">Horário de término (padrão: agora). Útil ao recuperar uma sessão esquecida aberta.</param>
    public async Task<SessionSummaryResult> FinishAsync(Guid sessionId, DateTime? endedAtUtc = null, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.InTransactionAsync(async c =>
        {
            var session = await uow.Sessions.GetAsync(sessionId, c) ?? throw new NotFoundException("Sessão não encontrada.");
            if (!session.IsActive)
                throw new DomainException("Esta sessão já foi finalizada.");
            if (!session.Exercises.SelectMany(e => e.Sets).Any(s => s.IsCompleted))
                throw new DomainException("Conclua pelo menos uma série antes de finalizar, ou descarte o treino.");

            session.Complete(endedAtUtc ?? clock.UtcNow);
            await uow.SaveChangesAsync(c);

            var exerciseIds = session.Exercises.Select(e => e.ExerciseId).Distinct().ToList();
            var newRecords = await records.RebuildForExercisesAsync(uow, exerciseIds, session.Id, c);
            await uow.SaveChangesAsync(c);

            var previous = await uow.Sessions.GetPreviousSimilarAsync(session.TemplateLineageId, session.Name, session.StartedAt, session.Id, c);
            var names = session.Exercises.GroupBy(e => e.ExerciseId).ToDictionary(g => g.Key, g => (g.First().ExerciseName, g.First().ExerciseType));
            return new SessionSummaryResult(
                session.Id,
                session.Name,
                session.ProgramName,
                session.SessionDate,
                session.DurationSeconds ?? 0,
                session.TotalVolumeKg,
                session.TotalSets,
                session.TotalReps,
                session.Exercises.Count(e => e.Sets.Any(s => s.IsCompleted)),
                newRecords.Select(r => new RecordHighlight(r.ExerciseId, names[r.ExerciseId].ExerciseName, names[r.ExerciseId].ExerciseType,
                    r.Type, r.Value, r.WeightKg, r.Reps, r.PreviousValue, r.SessionDate)).ToList(),
                previous is null ? null : new ComparisonSnapshot(previous.Id, previous.SessionDate, previous.TotalVolumeKg,
                    previous.TotalSets, previous.TotalReps, previous.DurationSeconds));
        }, ct);
    }

    /// <summary>Descarta um treino em andamento (requer confirmação na interface).</summary>
    public async Task CancelAsync(Guid sessionId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var session = await uow.Sessions.GetAsync(sessionId, ct) ?? throw new NotFoundException("Sessão não encontrada.");
        if (!session.IsActive)
            throw new DomainException("Sessões finalizadas não podem ser descartadas; use a exclusão no histórico.");
        uow.Sessions.Remove(session);
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Exclusão definitiva de uma sessão do histórico (requer confirmação explícita). Recalcula os recordes.</summary>
    public async Task DeleteCompletedAsync(Guid sessionId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        await uow.InTransactionAsync(async c =>
        {
            var session = await uow.Sessions.GetAsync(sessionId, c) ?? throw new NotFoundException("Sessão não encontrada.");
            var exerciseIds = session.Exercises.Select(e => e.ExerciseId).Distinct().ToList();
            uow.Sessions.Remove(session);
            await uow.SaveChangesAsync(c);
            await records.RebuildForExercisesAsync(uow, exerciseIds, null, c);
            await uow.SaveChangesAsync(c);
            return true;
        }, ct);
    }

    private async Task SaveAndRecalculateAsync(IUnitOfWork uow, WorkoutSession session, IReadOnlyCollection<Guid> exerciseIds, CancellationToken ct)
    {
        session.UpdatedAt = clock.UtcNow;
        if (session.Status != SessionStatus.Completed)
        {
            await uow.SaveChangesAsync(ct);
            return;
        }
        // Correção de histórico: recalcula totais e recordes dos exercícios afetados.
        session.RecalculateTotals();
        await uow.SaveChangesAsync(ct);
        await records.RebuildForExercisesAsync(uow, exerciseIds, null, ct);
        await uow.SaveChangesAsync(ct);
    }

    private static (WorkoutSessionExercise Item, WorkoutSessionSet Set) FindSet(WorkoutSession session, Guid setId)
    {
        foreach (var item in session.Exercises)
            if (item.Sets.FirstOrDefault(s => s.Id == setId) is { } set)
                return (item, set);
        throw new NotFoundException("Série não encontrada.");
    }

    private static WorkoutSessionExercise CreateSessionExercise(Guid sessionId, Exercise exercise, int order, int defaultRest) => new()
    {
        SessionId = sessionId,
        ExerciseId = exercise.Id,
        SortOrder = order,
        ExerciseName = exercise.Name,
        ExerciseNameEn = exercise.NameEn,
        MuscleGroupId = exercise.PrimaryMuscleGroupId,
        Equipment = exercise.Equipment,
        ExerciseType = exercise.Type,
        IsUnilateral = exercise.IsUnilateral,
        ImagePath = exercise.PrimaryMedia?.Path,
        PlannedSets = 3,
        RestSeconds = exercise.DefaultRestSeconds ?? defaultRest
    };

    /// <summary>Gera as séries pré-preenchidas com o último desempenho (ou o planejado, se não houver histórico).</summary>
    internal static IEnumerable<WorkoutSessionSet> BuildSets(WorkoutSessionExercise item, LastPerformance? last)
    {
        var lastWarmups = last?.Sets.Where(s => s.SetType == SetType.Warmup).OrderBy(s => s.SetNumber).ToList() ?? [];
        var lastWorking = last?.Sets.Where(s => s.SetType != SetType.Warmup).OrderBy(s => s.SetNumber).ToList() ?? [];
        var number = 1;

        for (var i = 0; i < item.WarmupSets; i++)
        {
            var reference = i < lastWarmups.Count ? lastWarmups[i] : null;
            yield return NewSet(item, number++, SetType.Warmup, reference?.WeightKg, reference?.Reps, reference?.DurationSeconds, reference?.DistanceMeters);
        }

        var plannedReps = item.RepsMax ?? item.RepsMin;
        for (var i = 0; i < Math.Max(1, item.PlannedSets); i++)
        {
            var reference = i < lastWorking.Count ? lastWorking[i] : lastWorking.LastOrDefault();
            var weight = reference?.WeightKg ?? item.SuggestedWeightKg;
            var reps = (i < lastWorking.Count ? lastWorking[i].Reps : null) ?? plannedReps ?? reference?.Reps;
            var duration = reference?.DurationSeconds ?? item.PlannedDurationSeconds;
            yield return NewSet(item, number++, SetType.Working, weight, reps, duration, reference?.DistanceMeters);
        }
    }

    private static WorkoutSessionSet NewSet(WorkoutSessionExercise item, int number, SetType type, decimal? weight, int? reps, int? duration, decimal? distance)
    {
        var usesWeight = ExerciseMetrics.UsesWeight(item.ExerciseType);
        var usesReps = ExerciseMetrics.UsesReps(item.ExerciseType);
        var usesDuration = ExerciseMetrics.UsesDuration(item.ExerciseType);
        return new WorkoutSessionSet
        {
            SessionExerciseId = item.Id,
            SetNumber = number,
            SetType = type,
            TargetWeightKg = usesWeight ? weight : null,
            TargetReps = usesReps ? reps : null,
            WeightKg = usesWeight ? weight : null,
            Reps = usesReps ? reps : null,
            DurationSeconds = usesDuration ? duration : null,
            DistanceMeters = ExerciseMetrics.UsesDistance(item.ExerciseType) ? distance : null
        };
    }

    internal static void ValidateSet(SetUpdate u) =>
        new Validator()
            .Range(u.Reps, "Repetições", 0, 1000)
            .Range(u.WeightKg, "Carga", 0, 2000)
            .Range(u.DurationSeconds, "Duração (s)", 0, 86400)
            .Range(u.DistanceMeters, "Distância (m)", 0, 1_000_000)
            .Range(u.Rpe, "RPE", 1, 10)
            .Range(u.Rir, "RIR", 0, 10)
            .Must(u.Rpe is null || u.Rpe * 2 == Math.Round(u.Rpe.Value * 2), "RPE deve variar de 0,5 em 0,5.")
            .Must(Enum.IsDefined(u.SetType), "Tipo de série inválido.")
            .MaxLength(u.Notes, "Observações", 500)
            .ThrowIfInvalid();
}

public sealed record SetCompletionResult(bool IsCompleted, int RestSeconds);
