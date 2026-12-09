using GymTrack.Application.Common;
using GymTrack.Application.Abstractions;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Application.Services;

/// <summary>
/// Dados de demonstração (programa ABC e histórico de 8 semanas). Todos marcados com IsSample
/// e removíveis em Configurações sem afetar os dados reais.
/// </summary>
public sealed class SampleDataService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    private sealed record Plan(string Key, int Sets, int Warmups, int RepsMin, int RepsMax, int Rest, decimal BaseKg);

    private static readonly (string Name, Plan[] Exercises)[] Templates =
    [
        ("Treino A — Peito e tríceps",
        [
            new("supino-reto-barra", 4, 1, 8, 10, 120, 50),
            new("supino-inclinado-barra", 3, 0, 8, 10, 120, 40),
            new("crucifixo-halteres", 3, 0, 10, 12, 90, 14),
            new("triceps-pulley", 3, 0, 10, 12, 75, 30),
            new("triceps-frances", 3, 0, 10, 12, 75, 16),
        ]),
        ("Treino B — Costas e bíceps",
        [
            new("puxada-frontal", 4, 0, 8, 10, 120, 55),
            new("remada-curvada-barra", 4, 0, 8, 10, 120, 50),
            new("remada-baixa-polia", 3, 0, 10, 12, 90, 50),
            new("rosca-direta-barra", 3, 0, 8, 12, 75, 30),
            new("rosca-alternada", 3, 0, 10, 12, 75, 14),
        ]),
        ("Treino C — Pernas",
        [
            new("agachamento-livre", 4, 2, 6, 10, 150, 80),
            new("leg-press", 4, 0, 10, 12, 120, 180),
            new("cadeira-extensora", 3, 0, 10, 12, 90, 45),
            new("mesa-flexora", 3, 0, 10, 12, 90, 40),
            new("panturrilha-em-pe", 4, 0, 12, 15, 60, 70),
        ]),
    ];

    public async Task<bool> HasSampleDataAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return (await uow.Programs.GetSamplesAsync(ct)).Count > 0 || (await uow.Sessions.GetSamplesAsync(ct)).Count > 0;
    }

    public async Task LoadAsync(bool includeHistory = true, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        if ((await uow.Programs.GetSamplesAsync(ct)).Count > 0)
            throw new DomainException("Os dados de exemplo já estão carregados.");

        var keys = Templates.SelectMany(t => t.Exercises.Select(e => e.Key)).Distinct().ToList();
        var exercises = (await uow.Exercises.GetBySeedKeysAsync(keys, ct)).ToDictionary(e => e.SeedKey!);
        if (exercises.Count != keys.Count)
            throw new DomainException("A biblioteca de exercícios ainda não foi carregada.");

        var now = clock.UtcNow;
        var today = clock.Today;
        var program = new TrainingProgram
        {
            Name = "Exemplo — Treino ABC (Hipertrofia)",
            Description = "Programa de demonstração. Pode ser removido em Configurações › Dados de exemplo.",
            Goal = TrainingGoal.Hypertrophy,
            StartDate = today.AddDays(-56),
            Status = ProgramStatus.Inactive,
            IsSample = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        var versions = new List<(WorkoutTemplate Template, WorkoutTemplateVersion Version, Plan[] Plans)>();
        for (var i = 0; i < Templates.Length; i++)
        {
            var (name, plans) = Templates[i];
            var template = new WorkoutTemplate { ProgramId = program.Id, Name = name, SortOrder = i, CreatedAt = now, UpdatedAt = now };
            template.LineageId = template.Id;
            var version = new WorkoutTemplateVersion { TemplateId = template.Id, VersionNumber = 1, CreatedAt = now };
            for (var j = 0; j < plans.Length; j++)
            {
                var p = plans[j];
                version.Exercises.Add(new WorkoutTemplateExercise
                {
                    TemplateVersionId = version.Id,
                    ExerciseId = exercises[p.Key].Id,
                    SortOrder = j,
                    PlannedSets = p.Sets,
                    WarmupSets = p.Warmups,
                    RepsMin = p.RepsMin,
                    RepsMax = p.RepsMax,
                    SuggestedWeightKg = p.BaseKg,
                    RestSeconds = p.Rest
                });
            }
            template.Versions.Add(version);
            program.Templates.Add(template);
            versions.Add((template, version, plans));
        }
        uow.Programs.Add(program);

        await uow.InTransactionAsync(async c =>
        {
            await uow.SaveChangesAsync(c);
            if (await uow.Programs.GetActiveAsync(c) is null)
            {
                program.Activate(now);
                await uow.SaveChangesAsync(c);
            }
            if (includeHistory)
            {
                foreach (var session in BuildHistory(program, versions, exercises, today))
                    uow.Sessions.Add(session);
                await uow.SaveChangesAsync(c);
                await PersonalRecordService.RebuildAllAsync(uow, c);
            }
            return true;
        }, ct);
    }

    /// <summary>Remove somente os dados marcados como exemplo e recalcula os recordes.</summary>
    public async Task RemoveAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        await uow.InTransactionAsync(async c =>
        {
            foreach (var session in await uow.Sessions.GetSamplesAsync(c))
                uow.Sessions.Remove(session);
            await uow.SaveChangesAsync(c);
            foreach (var program in await uow.Programs.GetSamplesAsync(c))
                uow.Programs.Remove(program);
            await uow.SaveChangesAsync(c);
            await PersonalRecordService.RebuildAllAsync(uow, c);
            return true;
        }, ct);
    }

    private IEnumerable<WorkoutSession> BuildHistory(
        TrainingProgram program,
        List<(WorkoutTemplate Template, WorkoutTemplateVersion Version, Plan[] Plans)> templates,
        Dictionary<string, Exercise> exercises,
        DateOnly today)
    {
        var offset = clock.LocalNow - clock.UtcNow;
        var start = today.AddDays(-56);
        var rotation = 0;
        for (var date = start; date < today; date = date.AddDays(1))
        {
            if (date.DayOfWeek is not (DayOfWeek.Monday or DayOfWeek.Wednesday or DayOfWeek.Friday)) continue;
            var week = (date.DayNumber - start.DayNumber) / 7;
            var (template, version, plans) = templates[rotation++ % templates.Count];
            var startedAt = DateTime.SpecifyKind(date.ToDateTime(new TimeOnly(18, 30)) - offset, DateTimeKind.Utc);
            var session = new WorkoutSession
            {
                ProgramId = program.Id,
                ProgramName = program.Name,
                TemplateId = template.Id,
                TemplateVersionId = version.Id,
                TemplateLineageId = template.LineageId,
                TemplateVersionNumber = version.VersionNumber,
                Name = template.Name,
                SessionDate = date,
                StartedAt = startedAt,
                Status = SessionStatus.InProgress,
                IsSample = true,
                CreatedAt = startedAt,
                UpdatedAt = startedAt
            };

            var minute = 0;
            foreach (var (plan, index) in plans.Select((p, i) => (p, i)))
            {
                var exercise = exercises[plan.Key];
                var increment = plan.BaseKg >= 40 ? 2.5m : 1m;
                var weight = plan.BaseKg + increment * (week / 2);
                var item = new WorkoutSessionExercise
                {
                    SessionId = session.Id,
                    ExerciseId = exercise.Id,
                    TemplateExerciseId = version.Exercises[index].Id,
                    SortOrder = index,
                    ExerciseName = exercise.Name,
                    ExerciseNameEn = exercise.NameEn,
                    MuscleGroupId = exercise.PrimaryMuscleGroupId,
                    Equipment = exercise.Equipment,
                    ExerciseType = exercise.Type,
                    IsUnilateral = exercise.IsUnilateral,
                    ImagePath = exercise.PrimaryMedia?.Path,
                    PlannedSets = plan.Sets,
                    WarmupSets = plan.Warmups,
                    RepsMin = plan.RepsMin,
                    RepsMax = plan.RepsMax,
                    SuggestedWeightKg = plan.BaseKg,
                    RestSeconds = plan.Rest
                };
                var number = 1;
                for (var w = 0; w < plan.Warmups; w++)
                    item.Sets.Add(SampleSet(item.Id, number++, SetType.Warmup, Math.Round(weight * 0.5m / 2.5m) * 2.5m, 12, startedAt.AddMinutes(minute += 2)));
                for (var s = 0; s < plan.Sets; s++)
                {
                    var reps = Math.Clamp(plan.RepsMax - s + week % 2, plan.RepsMin, plan.RepsMax);
                    item.Sets.Add(SampleSet(item.Id, number++, SetType.Working, weight, reps, startedAt.AddMinutes(minute += 3)));
                }
                session.Exercises.Add(item);
            }
            session.Complete(startedAt.AddMinutes(minute + 4));
            yield return session;
        }
    }

    private static WorkoutSessionSet SampleSet(Guid itemId, int number, SetType type, decimal weight, int reps, DateTime completedAt) => new()
    {
        SessionExerciseId = itemId,
        SetNumber = number,
        SetType = type,
        TargetWeightKg = weight,
        TargetReps = reps,
        WeightKg = weight,
        Reps = reps,
        IsCompleted = true,
        CompletedAt = completedAt
    };
}
