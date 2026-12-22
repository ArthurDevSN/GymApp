using GymTrack.Application.Common;
using GymTrack.Application.Abstractions;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>
/// Dados de demonstração (programa ABC e 8 semanas de treinos e de pesagens) num perfil próprio, o "Perfil de exemplo" (D11),
/// removível por inteiro em Configurações sem afetar os perfis reais. Exemplos carregados antes dos perfis
/// (marcados com IsSample) ficam no Perfil principal e saem pelo mesmo botão.
/// </summary>
public sealed class SampleDataService(
    IUnitOfWorkFactory uowFactory,
    IClock clock,
    ProfileService profiles,
    SettingsService settings)
{
    public const string SampleProfileName = "Perfil de exemplo";

    /// <summary><paramref name="Group"/>: exercícios vizinhos com o mesmo número formam um grupo (bi-set, superset…).</summary>
    private sealed record Plan(string Key, int Sets, int Warmups, int RepsMin, int RepsMax, int Rest, decimal BaseKg, int? Group = null);

    private static readonly (string Name, Plan[] Exercises)[] Templates =
    [
        ("Treino A — Peito e tríceps",
        [
            new("supino-reto-barra", 4, 1, 8, 10, 120, 50),
            new("supino-inclinado-barra", 3, 0, 8, 10, 120, 40),
            new("crucifixo-halteres", 3, 0, 10, 12, 90, 14),
            new("triceps-pulley", 3, 0, 10, 12, 75, 30, Group: 1), // bi-set de tríceps
            new("triceps-frances", 3, 0, 10, 12, 75, 16, Group: 1),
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
            new("cadeira-extensora", 3, 0, 10, 12, 90, 45, Group: 1), // superset quadríceps + posteriores
            new("mesa-flexora", 3, 0, 10, 12, 90, 40, Group: 1),
            new("panturrilha-em-pe", 4, 0, 12, 15, 60, 70),
        ]),
    ];

    public async Task<bool> HasSampleDataAsync(CancellationToken ct = default)
    {
        var list = await ListProfilesAsync(ct);
        if (list.Any(p => p.IsSample)) return true;
        foreach (var profile in list)
        {
            await using var uow = await uowFactory.CreateForProfileAsync(profile.Id);
            if ((await uow.Programs.GetSamplesAsync(ct)).Count > 0 || (await uow.Sessions.GetSamplesAsync(ct)).Count > 0
                || (await uow.BodyMeasurements.GetSamplesAsync(ct)).Count > 0
                || (await uow.BodyCircumferences.ListAsync(ct)).Any(c => c.IsSample)
                || (await uow.DailyHealthValues.GetSamplesAsync(ct)).Count > 0
                || (await uow.ActivitySessions.GetSamplesAsync(ct)).Count > 0
                || (await uow.WaterEntries.GetSamplesAsync(ct)).Count > 0
                || (await uow.TrainingCycles.GetSamplesAsync(ct)).Count > 0)
                return true;
        }
        return false;
    }

    /// <summary>Cria o perfil de exemplo com os dados de demonstração e devolve o id dele (não troca de perfil).</summary>
    public async Task<Guid> LoadAsync(bool includeHistory = true, CancellationToken ct = default)
    {
        var list = await ListProfilesAsync(ct);
        if (list.Any(p => p.IsSample))
            throw new DomainException("O perfil de exemplo já existe. Troque de perfil para vê-lo.");

        var name = SampleProfileName;
        for (var i = 2; list.Any(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)); i++)
            name = $"{SampleProfileName} {i}";
        var template = await settings.GetAsync(ct);
        var now = clock.UtcNow;
        var profile = ProfileService.NewProfile(name, isSample: true, now);

        await using var uow = await uowFactory.CreateForProfileAsync(profile.Id);
        var keys = Templates.SelectMany(t => t.Exercises.Select(e => e.Key)).Distinct().ToList();
        var exercises = (await uow.Exercises.GetBySeedKeysAsync(keys, ct)).ToDictionary(e => e.SeedKey!);
        if (exercises.Count != keys.Count)
            throw new DomainException("A biblioteca de exercícios ainda não foi carregada.");

        var today = clock.Today;
        var program = new TrainingProgram
        {
            Name = "Exemplo — Treino ABC (Hipertrofia)",
            Description = "Programa de demonstração. Pode ser removido em Configurações › Dados de exemplo.",
            Goal = TrainingGoal.Hypertrophy,
            StartDate = today.AddDays(-56),
            Status = ProgramStatus.Active,
            IsSample = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        var versions = new List<(WorkoutTemplate Template, WorkoutTemplateVersion Version, Plan[] Plans)>();
        for (var i = 0; i < Templates.Length; i++)
        {
            var (templateName, plans) = Templates[i];
            var template2 = new WorkoutTemplate { ProgramId = program.Id, Name = templateName, SortOrder = i, CreatedAt = now, UpdatedAt = now };
            template2.LineageId = template2.Id;
            var version = new WorkoutTemplateVersion { TemplateId = template2.Id, VersionNumber = 1, CreatedAt = now };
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
                    RestSeconds = p.Rest,
                    GroupNumber = p.Group
                });
            }
            template2.Versions.Add(version);
            program.Templates.Add(template2);
            versions.Add((template2, version, plans));
        }

        await uow.InTransactionAsync(async c =>
        {
            ProfileService.AddWithSettings(uow, profile, template);
            uow.Programs.Add(program);
            await uow.SaveChangesAsync(c);
            uow.TrainingCycles.Add(BuildCycle(program, today, now));
            await uow.SaveChangesAsync(c);
            if (includeHistory)
            {
                foreach (var session in BuildHistory(program, versions, exercises, today))
                    uow.Sessions.Add(session);
                foreach (var measurement in BuildBodyHistory(today, now))
                    uow.BodyMeasurements.Add(measurement);
                foreach (var circumference in BuildCircumferences(today, now))
                    uow.BodyCircumferences.Add(circumference);
                foreach (var value in BuildDailyActivity(today, now))
                    uow.DailyHealthValues.Add(value);
                foreach (var activity in BuildActivitySessions(today, now))
                    uow.ActivitySessions.Add(activity);
                foreach (var water in BuildWater(today, now))
                    uow.WaterEntries.Add(water);
                await uow.SaveChangesAsync(c);
                await PersonalRecordService.RebuildAllAsync(uow, c);
            }
            return true;
        }, ct);
        return profile.Id;
    }

    /// <summary>
    /// Remove o perfil de exemplo por inteiro e os exemplos antigos (IsSample) dos demais perfis, recalculando
    /// os recordes. Se o perfil de exemplo for o único, ele fica, vazio, como um perfil comum.
    /// </summary>
    public async Task RemoveAsync(CancellationToken ct = default)
    {
        var list = await ListProfilesAsync(ct);
        foreach (var profile in list.Where(p => !p.IsSample))
            await RemoveSampleRowsAsync(profile.Id, ct);

        foreach (var sample in list.Where(p => p.IsSample))
        {
            if ((await ListProfilesAsync(ct)).Count > 1)
            {
                await profiles.DeleteCoreAsync(sample.Id, ct);
                continue;
            }
            await RemoveSampleRowsAsync(sample.Id, ct);
            await using var uow = await uowFactory.CreateForProfileAsync(sample.Id);
            if (await uow.Profiles.GetAsync(sample.Id, ct) is { } kept)
            {
                kept.IsSample = false;
                kept.UpdatedAt = clock.UtcNow;
                await uow.SaveChangesAsync(ct);
            }
        }
    }

    private async Task RemoveSampleRowsAsync(Guid profileId, CancellationToken ct)
    {
        await using var uow = await uowFactory.CreateForProfileAsync(profileId);
        await uow.InTransactionAsync(async c =>
        {
            var sessions = await uow.Sessions.GetSamplesAsync(c);
            var programs = await uow.Programs.GetSamplesAsync(c);
            var measurements = await uow.BodyMeasurements.GetSamplesAsync(c);
            var circumferences = (await uow.BodyCircumferences.ListAsync(c)).Where(x => x.IsSample).ToList();
            var dailyValues = await uow.DailyHealthValues.GetSamplesAsync(c);
            var activities = await uow.ActivitySessions.GetSamplesAsync(c);
            var water = await uow.WaterEntries.GetSamplesAsync(c);
            var cycles = await uow.TrainingCycles.GetSamplesAsync(c);
            if (sessions.Count == 0 && programs.Count == 0 && measurements.Count == 0 && circumferences.Count == 0
                && dailyValues.Count == 0 && activities.Count == 0 && water.Count == 0 && cycles.Count == 0) return false;
            foreach (var cycle in cycles)
                uow.TrainingCycles.Remove(cycle);
            foreach (var value in dailyValues)
                uow.DailyHealthValues.Remove(value);
            foreach (var activity in activities)
                uow.ActivitySessions.Remove(activity);
            foreach (var entry in water)
                uow.WaterEntries.Remove(entry);
            foreach (var measurement in measurements)
                uow.BodyMeasurements.Remove(measurement);
            foreach (var circumference in circumferences)
                uow.BodyCircumferences.Remove(circumference);
            foreach (var session in sessions)
                uow.Sessions.Remove(session);
            await uow.SaveChangesAsync(c);
            foreach (var program in programs)
                uow.Programs.Remove(program);
            await uow.SaveChangesAsync(c);
            await PersonalRecordService.RebuildAllAsync(uow, c);
            return true;
        }, ct);
    }

    private async Task<IReadOnlyList<Profile>> ListProfilesAsync(CancellationToken ct)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Profiles.ListAsync(ct);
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
                    RestSeconds = plan.Rest,
                    GroupNumber = plan.Group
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

    /// <summary>
    /// Pesagens de exemplo: segundas e quintas de manhã nas 8 semanas, com leve queda e oscilação de um dia para
    /// o outro; gordura corporal a cada duas semanas.
    /// </summary>
    private IEnumerable<BodyMeasurement> BuildBodyHistory(DateOnly today, DateTime now)
    {
        decimal[] swing = [0.3m, -0.2m, 0.1m, -0.4m, 0.2m, 0m, -0.1m, 0.3m];
        var start = today.AddDays(-56);
        var index = 0;
        for (var date = start; date < today; date = date.AddDays(1))
        {
            if (date.DayOfWeek is not (DayOfWeek.Monday or DayOfWeek.Thursday)) continue;
            var days = date.DayNumber - start.DayNumber;
            var weight = Math.Round(84m - 0.04m * days + swing[index++ % swing.Length], 1);
            var measuredAt = clock.ToUtc(date.ToDateTime(new TimeOnly(7, 15)));
            var measurement = BodyMeasurementService.NewManual(weight, measuredAt, date, now, isSample: true);
            if (date.DayOfWeek == DayOfWeek.Monday && days / 7 % 2 == 0)
                measurement.BodyFatPercent = Math.Round(22m - 0.025m * days, 1);
            yield return measurement;
        }
    }

    /// <summary>Medidas de exemplo a cada 4 semanas: cintura e abdômen diminuem, braços e coxas variam pouco.</summary>
    /// <summary>Passos, distância e energia ativa digitados nos últimos 21 dias (valores de demonstração, sem relação com a pessoa).</summary>
    private static IEnumerable<DailyHealthValue> BuildDailyActivity(DateOnly today, DateTime now)
    {
        for (var day = 0; day < 21; day++)
        {
            var date = today.AddDays(-day);
            var steps = 5200 + (day * 2711 + 1300) % 6400;
            (DailyMetric Metric, decimal Value)[] values =
            [
                (DailyMetric.Steps, steps),
                (DailyMetric.Distance, Math.Round(steps * 0.74m)),
                (DailyMetric.ActiveEnergy, Math.Round(steps * 0.042m))
            ];
            foreach (var (metric, value) in values)
                yield return new DailyHealthValue
                {
                    Date = date, Metric = metric, Source = DataSource.Manual, Value = value, IsSample = true,
                    CreatedAt = now, UpdatedAt = now
                };
        }
    }

    /// <summary>Três atividades físicas de demonstração nas duas últimas semanas (de manhã, longe dos treinos de exemplo).</summary>
    private IEnumerable<ActivitySession> BuildActivitySessions(DateOnly today, DateTime now)
    {
        (int DaysAgo, ActivityKind Kind, int Minutes, decimal Meters, decimal Kcal)[] plan =
        [
            (2, ActivityKind.Walking, 40, 3800, 160),
            (6, ActivityKind.Running, 28, 4600, 290),
            (11, ActivityKind.Cycling, 55, 18500, 410)
        ];
        foreach (var (daysAgo, kind, minutes, meters, kcal) in plan)
        {
            var date = today.AddDays(-daysAgo);
            var start = clock.ToUtc(date.ToDateTime(new TimeOnly(7, 0)));
            yield return new ActivitySession
            {
                Date = date, StartedAt = start, EndedAt = start.AddMinutes(minutes), Kind = kind, DistanceMeters = meters,
                ActiveEnergyKcal = kcal, Source = DataSource.Manual, IsSample = true, CreatedAt = now, UpdatedAt = now
            };
        }
    }

    /// <summary>
    /// Água de demonstração nos últimos 14 dias: de 4 a 7 registros por dia com os atalhos de 200, 300 e 500 ml
    /// (hoje, só até a hora atual). Não há alimentos de exemplo: o app não inventa valores nutricionais.
    /// </summary>
    private IEnumerable<WaterEntry> BuildWater(DateOnly today, DateTime now)
    {
        int[] hours = [8, 10, 12, 14, 16, 18, 20];
        for (var day = 0; day < 14; day++)
        {
            var date = today.AddDays(-day);
            var count = 4 + (day * 3 + 1) % 4;
            for (var i = 0; i < count; i++)
            {
                var loggedAt = clock.ToUtc(date.ToDateTime(new TimeOnly(hours[i], 0)));
                if (loggedAt > now) continue;
                yield return new WaterEntry
                {
                    Date = date, LoggedAt = loggedAt, AmountMl = HydrationRules.QuickAmountsMl[(day + i) % HydrationRules.QuickAmountsMl.Count],
                    IsSample = true, CreatedAt = now, UpdatedAt = now
                };
            }
        }
    }

    private static IEnumerable<BodyCircumference> BuildCircumferences(DateOnly today, DateTime now)
    {
        (CircumferenceSite Site, decimal Start, decimal Step)[] plan =
        [
            (CircumferenceSite.Waist, 92m, -1.2m), (CircumferenceSite.Abdomen, 96m, -1.5m), (CircumferenceSite.Chest, 104m, -0.4m),
            (CircumferenceSite.Hips, 102m, -0.6m), (CircumferenceSite.LeftArm, 35.5m, 0.2m), (CircumferenceSite.RightArm, 36m, 0.2m),
            (CircumferenceSite.LeftThigh, 58m, -0.3m), (CircumferenceSite.RightThigh, 58.5m, -0.3m)
        ];
        for (var step = 0; step < 3; step++)
        {
            var date = today.AddDays(-56 + 28 * step);
            foreach (var (site, start, change) in plan)
                yield return new BodyCircumference
                {
                    MeasuredOn = date,
                    Site = site,
                    ValueCm = start + change * step,
                    Source = DataSource.Manual,
                    IsSample = true,
                    CreatedAt = now,
                    UpdatedAt = now
                };
        }
    }

    /// <summary>
    /// Ciclo de exemplo de 12 semanas a partir do início do programa de exemplo (adaptação, hipertrofia, força e deload),
    /// com o programa associado às fases de treino. Fica no meio do ciclo, para mostrar o calendário em andamento.
    /// </summary>
    private static TrainingCycle BuildCycle(TrainingProgram program, DateOnly today, DateTime now)
    {
        var cycle = new TrainingCycle
        {
            Name = "Exemplo — Ciclo de 12 semanas",
            StartDate = today.AddDays(-56),
            Notes = "Ciclo de demonstração. Pode ser removido em Configurações › Dados de exemplo.",
            IsSample = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        (CyclePhaseKind Kind, int Weeks, bool WithProgram, string? Notes)[] phases =
        [
            (CyclePhaseKind.Adaptation, 2, true, "Cargas moderadas para retomar a técnica."),
            (CyclePhaseKind.Hypertrophy, 6, true, null),
            (CyclePhaseKind.Strength, 3, true, "Menos repetições e descansos maiores nos exercícios principais."),
            (CyclePhaseKind.Deload, 1, false, "Metade das séries, mesma técnica.")
        ];
        foreach (var (phase, i) in phases.Select((p, i) => (p, i)))
            cycle.Phases.Add(new TrainingCyclePhase
            {
                CycleId = cycle.Id, SortOrder = i, Kind = phase.Kind, Weeks = phase.Weeks,
                ProgramId = phase.WithProgram ? program.Id : null, Notes = phase.Notes
            });
        return cycle;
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
