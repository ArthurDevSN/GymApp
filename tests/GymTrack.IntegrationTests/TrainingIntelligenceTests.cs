using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using Xunit;

namespace GymTrack.IntegrationTests;

/// <summary>Fase 5: recuperação muscular estimada, tendência por exercício, deload e dupla progressão com o banco real.</summary>
public class TrainingIntelligenceTests
{
    /// <summary>Treino completo com a carga, as repetições e o RIR informados; o relógio fica no fim do treino.</summary>
    private static async Task<Guid> TrainAsync(TestApp app, Guid templateId, decimal weightKg, int reps, int? rir = null)
    {
        var sessions = app.Get<SessionService>();
        var id = await sessions.StartFromTemplateAsync(templateId);
        var session = (await sessions.GetAsync(id))!;
        foreach (var set in session.Exercises.SelectMany(e => e.Sets))
        {
            await sessions.UpdateSetAsync(new SetUpdate(set.Id, reps, weightKg, null, null, null, rir, set.SetType, null));
            await sessions.SetCompletedAsync(set.Id, true);
        }
        app.Clock.Advance(TimeSpan.FromMinutes(50));
        await sessions.FinishAsync(id);
        return id;
    }

    [Fact]
    public async Task Recovery_reflects_finished_sessions_and_ranks_the_program_workouts()
    {
        await using var app = await TestApp.CreateAsync();
        var (programId, push) = await app.CreateProgramAsync("Programa", true, "Peito", "supino-reto-barra", "crucifixo-halteres");
        var pull = await app.Get<TemplateService>().CreateAsync(programId, new TemplateInput("Costas", null, WeekDays.None));
        await app.Get<TemplateService>().SaveExercisesAsync(pull,
            [new Domain.Services.PlannedExerciseSpec(await app.ExerciseIdAsync("puxada-frontal"), 3, 0, 8, 12, null, 40, 90, null)]);

        var recovery = app.Get<MuscleRecoveryService>();
        var empty = await recovery.GetOverviewAsync();
        Assert.False(empty.HasHistory);
        Assert.False(empty.Report.HasRecentTraining);
        Assert.All(empty.Report.Muscles, m => Assert.Equal(100, m.Percent));

        await TrainAsync(app, push, 60, 10, rir: 1);
        var overview = await recovery.GetOverviewAsync();

        Assert.True(overview.HasHistory);
        Assert.True(overview.Report.UsesEffort);
        var chest = overview.Report[MuscleGroupIds.Chest];
        Assert.Equal(RecoveryLevel.Low, chest.Level);
        Assert.Equal(6, chest.WeeklyDirectSets);                    // 2 exercícios × 3 séries
        Assert.True(overview.Report[MuscleGroupIds.Shoulders].WeeklyIndirectSets > 0);
        Assert.Equal(100, overview.Report[MuscleGroupIds.Back].Percent);
        Assert.Contains(overview.RecentlyTrained, m => m.MuscleGroupId == MuscleGroupIds.Chest);
        Assert.Equal("Programa", overview.ProgramName);

        Assert.Equal(["Costas", "Peito"], overview.Workouts.Select(w => w.Name).ToList());
        var costas = overview.Workouts[0];
        Assert.Equal(RecoveryLevel.High, costas.Readiness.Level);
        Assert.Contains(MuscleGroupIds.Back, costas.Readiness.MainMuscles);
        Assert.True(costas.IsNextInRotation);                        // rodízio: depois de "Peito" vem "Costas"
        Assert.Contains(MuscleGroupIds.Chest, overview.Workouts[1].Readiness.LowMuscles);

        app.Clock.Advance(TimeSpan.FromDays(3));
        var later = await recovery.GetOverviewAsync();
        Assert.Equal(RecoveryLevel.High, later.Report[MuscleGroupIds.Chest].Level);
        Assert.DoesNotContain(later.RecentlyTrained, m => m.MuscleGroupId == MuscleGroupIds.Chest);
    }

    [Fact]
    public async Task Each_profile_sees_only_its_own_training()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, push) = await app.CreateProgramAsync("Programa", true, "Peito", "supino-reto-barra");
        await TrainAsync(app, push, 60, 10);
        Assert.True((await app.Get<MuscleRecoveryService>().GetOverviewAsync()).Report.HasRecentTraining);

        var other = await app.CreateProfileAsync("Outra pessoa");
        await app.SwitchToAsync(other);
        var overview = await app.Get<MuscleRecoveryService>().GetOverviewAsync();
        Assert.False(overview.HasHistory);
        Assert.Empty(overview.Workouts);
        Assert.Null(overview.ProgramName);
        var analysis = await app.Get<TrainingIntelligenceService>().GetAnalysisAsync();
        Assert.Empty(analysis.Exercises);
        Assert.False(analysis.Deload.HasEnoughHistory);
    }

    [Fact]
    public async Task Weeks_at_the_same_load_are_reported_as_a_possible_plateau()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, template) = await app.CreateProgramAsync("Programa", true, "Peito", "supino-reto-barra");
        var bench = await app.ExerciseIdAsync("supino-reto-barra");
        for (var week = 0; week < 6; week++)
        {
            await TrainAsync(app, template, 80, 8, rir: 2);
            app.Clock.Advance(TimeSpan.FromDays(7));
        }
        app.Clock.Advance(TimeSpan.FromDays(-6));

        var trend = await app.Get<TrainingIntelligenceService>().GetExerciseTrendAsync(bench);
        Assert.Equal(TrendStatus.Plateau, trend.Status);
        Assert.Equal(6, trend.Sessions);
        Assert.Contains(trend.Indicators, i => i.Metric == TrendMetric.RepsAtWeight && i.AtWeightKg == 80);
        Assert.Contains(trend.Indicators, i => i.Metric == TrendMetric.RepsInReserve);

        var analysis = await app.Get<TrainingIntelligenceService>().GetAnalysisAsync();
        var item = Assert.Single(analysis.Exercises);
        Assert.Equal("Supino reto com barra", item.Name);
        Assert.Equal(TrendStatus.Plateau, item.Analysis.Status);
        Assert.True(analysis.Deload.HasEnoughHistory);
        Assert.True(analysis.Deload[DeloadSignalKind.PerformanceDrop].Evaluated);

        // A sessão seguinte mostra o aviso, sem mudar a carga sugerida.
        var sessions = app.Get<SessionService>();
        var next = await sessions.StartFromTemplateAsync(template);
        var context = (await sessions.GetExerciseContextsAsync(next)).Values.Single();
        Assert.Equal(80m, context.Suggestion.WeightKg);
        Assert.NotNull(context.Suggestion.Note);
    }

    [Fact]
    public async Task Two_sessions_below_the_range_suggest_a_lighter_load_and_rpe_rir_reach_the_suggestion()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, template) = await app.CreateProgramAsync("Programa", true, "Peito", "supino-reto-barra"); // faixa 8–12
        var sessions = app.Get<SessionService>();

        await TrainAsync(app, template, 100, 6);
        app.Clock.Advance(TimeSpan.FromDays(3));
        var second = await sessions.StartFromTemplateAsync(template);
        var once = (await sessions.GetExerciseContextsAsync(second)).Values.Single();
        Assert.Equal(100m, once.Suggestion.WeightKg);               // uma sessão abaixo da faixa: mantém
        await sessions.CancelAsync(second);

        await TrainAsync(app, template, 100, 6);
        app.Clock.Advance(TimeSpan.FromDays(3));
        var third = await sessions.StartFromTemplateAsync(template);
        var twice = (await sessions.GetExerciseContextsAsync(third)).Values.Single();
        Assert.Equal(97.5m, twice.Suggestion.WeightKg);
        Assert.True(twice.Suggestion.IsDecrease);
        Assert.Equal(8, twice.Suggestion.TargetReps);
        await sessions.CancelAsync(third);

        await TrainAsync(app, template, 97.5m, 12, rir: 3);
        app.Clock.Advance(TimeSpan.FromDays(3));
        var fourth = await sessions.StartFromTemplateAsync(template);
        var easy = (await sessions.GetExerciseContextsAsync(fourth)).Values.Single();
        Assert.Equal(100m, easy.Suggestion.WeightKg);
        Assert.Contains("com folga (RIR 3)", easy.Suggestion.Reason);
        Assert.All(easy.Last!.Sets, s => Assert.Equal(3, s.Rir));
    }
}
