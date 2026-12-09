using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.IntegrationTests;

public class SessionTests
{
    [Fact]
    public async Task Sets_are_registered_individually_and_template_is_untouched()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        var sessions = app.Get<SessionService>();
        var id = await sessions.StartFromTemplateAsync(templateId);
        var session = (await sessions.GetAsync(id))!;
        var exercise = session.Exercises.Single();
        Assert.Equal(3, exercise.Sets.Count);

        // Exemplo da especificação.
        var sets = exercise.OrderedSets.ToList();
        await sessions.UpdateSetAsync(new SetUpdate(sets[0].Id, 12, 30, null, null, null, null, SetType.Working, null));
        await sessions.SetCompletedAsync(sets[0].Id, true);
        await sessions.UpdateSetAsync(new SetUpdate(sets[1].Id, 10, 35, null, null, 8, 2, SetType.Working, null));
        await sessions.SetCompletedAsync(sets[1].Id, true);
        await sessions.UpdateSetAsync(new SetUpdate(sets[2].Id, 8, 40, null, null, 9.5m, 0, SetType.Failure, "Última com ajuda"));
        var completion = await sessions.SetCompletedAsync(sets[2].Id, true);
        Assert.Equal(90, completion.RestSeconds);

        var added = await sessions.AddSetAsync(exercise.Id);
        await sessions.UpdateSetAsync(new SetUpdate(added.Id, 8, 40, null, null, null, null, SetType.DropSet, null));

        var summary = await sessions.FinishAsync(id);

        Assert.Equal(3, summary.TotalSets);
        Assert.Equal(360m + 350m + 320m, summary.TotalVolumeKg);
        var stored = (await sessions.GetAsync(id))!;
        Assert.Equal(4, stored.Exercises.Single().Sets.Count);
        Assert.False(stored.Exercises.Single().OrderedSets.Last().IsCompleted);
        Assert.Equal(SetType.Failure, stored.Exercises.Single().OrderedSets.ElementAt(2).SetType);

        // A ficha original continua com 3 séries planejadas.
        var template = await app.Get<TemplateService>().GetAsync(templateId);
        Assert.Equal(3, template!.CurrentVersion!.Exercises.Single().PlannedSets);
        Assert.Single(template.Versions);
    }

    [Fact]
    public async Task Removing_a_set_renumbers_the_rest()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        var sessions = app.Get<SessionService>();
        var id = await sessions.StartFromTemplateAsync(templateId);
        var first = (await sessions.GetAsync(id))!.Exercises.Single().OrderedSets.First();

        await sessions.RemoveSetAsync(first.Id);

        var sets = (await sessions.GetAsync(id))!.Exercises.Single().OrderedSets.ToList();
        Assert.Equal([1, 2], sets.Select(s => s.SetNumber));
    }

    [Fact]
    public async Task Interrupted_session_is_recovered_after_restart()
    {
        var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra", "crucifixo-halteres");
        var sessions = app.Get<SessionService>();
        var id = await sessions.StartFromTemplateAsync(templateId);
        var set = (await sessions.GetAsync(id))!.Exercises.OrderBy(e => e.SortOrder).First().OrderedSets.First();
        await sessions.UpdateSetAsync(new SetUpdate(set.Id, 11, 42.5m, null, null, null, null, SetType.Working, "boa"));
        await sessions.SetCompletedAsync(set.Id, true);

        // "Fechamento inesperado": descarta o container e reabre o app.
        app = await app.RestartAsync();
        await using (app)
        {
            var recovered = await app.Get<SessionService>().GetActiveAsync();
            Assert.NotNull(recovered);
            Assert.Equal(id, recovered.Id);
            var recoveredSet = recovered.Exercises.SelectMany(e => e.Sets).Single(s => s.Id == set.Id);
            Assert.True(recoveredSet.IsCompleted);
            Assert.Equal(42.5m, recoveredSet.WeightKg);
            Assert.Equal(11, recoveredSet.Reps);
            Assert.Equal("boa", recoveredSet.Notes);

            var summary = await app.Get<SessionService>().FinishAsync(id);
            Assert.Equal(1, summary.TotalSets);
        }
    }

    [Fact]
    public async Task Pause_and_resume_are_excluded_from_duration()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        var sessions = app.Get<SessionService>();
        var id = await sessions.StartFromTemplateAsync(templateId);
        var set = (await sessions.GetAsync(id))!.Exercises.Single().OrderedSets.First();
        app.Clock.Advance(TimeSpan.FromMinutes(10));
        await sessions.SetCompletedAsync(set.Id, true);
        await sessions.PauseAsync(id);
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await sessions.ResumeAsync(id);
        app.Clock.Advance(TimeSpan.FromMinutes(20));

        var summary = await sessions.FinishAsync(id);

        Assert.Equal(30 * 60, summary.DurationSeconds);
    }

    [Fact]
    public async Task Only_one_active_session_and_cancel_requires_active()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        var sessions = app.Get<SessionService>();
        var id = await sessions.StartFromTemplateAsync(templateId);

        var ex = await Assert.ThrowsAsync<ActiveSessionExistsException>(() => sessions.StartFromTemplateAsync(templateId));
        Assert.Equal(id, ex.SessionId);

        await sessions.CancelAsync(id);
        Assert.Null(await sessions.GetActiveAsync());
        Assert.Empty(await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter()));
    }

    [Fact]
    public async Task Cannot_finish_without_completed_sets()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        var sessions = app.Get<SessionService>();
        var id = await sessions.StartFromTemplateAsync(templateId);
        await Assert.ThrowsAsync<DomainException>(() => sessions.FinishAsync(id));
    }

    [Fact]
    public async Task New_session_is_prefilled_with_last_performance_even_from_archived_programs()
    {
        await using var app = await TestApp.CreateAsync();
        var (oldProgram, oldTemplate) = await app.CreateProgramAsync("ABCDE", true, "Treino A", "supino-reto-barra");
        await app.RunSessionAsync(oldTemplate, 52.5m, 9);
        await app.Get<ProgramService>().ArchiveAsync(oldProgram);

        var (_, newTemplate) = await app.CreateProgramAsync("Push/Pull/Legs", true, "Push", "supino-reto-barra");
        var sessions = app.Get<SessionService>();
        var id = await sessions.StartFromTemplateAsync(newTemplate);

        var sets = (await sessions.GetAsync(id))!.Exercises.Single().Sets;
        Assert.All(sets, s => Assert.Equal(52.5m, s.WeightKg));
        var context = (await sessions.GetExerciseContextsAsync(id)).Values.Single();
        Assert.NotNull(context.Last);
        Assert.Equal(52.5m, context.Last.Sets.First().WeightKg);
        Assert.Equal(52.5m, context.Bests.MaxWeight);
    }

    [Fact]
    public async Task Free_workout_supports_adding_and_removing_exercises()
    {
        await using var app = await TestApp.CreateAsync();
        var sessions = app.Get<SessionService>();
        var id = await sessions.StartEmptyAsync();
        var squat = await sessions.AddExerciseAsync(id, await app.ExerciseIdAsync("agachamento-livre"));
        var plank = await sessions.AddExerciseAsync(id, await app.ExerciseIdAsync("prancha"));
        await sessions.MoveExerciseAsync(plank, -1);

        var session = (await sessions.GetAsync(id))!;
        Assert.Equal("Prancha", session.OrderedExercises.First().ExerciseName);
        var plankSet = session.Exercises.Single(e => e.Id == plank).OrderedSets.First();
        await sessions.UpdateSetAsync(new SetUpdate(plankSet.Id, null, null, 60, null, null, null, SetType.Working, null));
        await sessions.SetCompletedAsync(plankSet.Id, true);
        await sessions.RemoveExerciseAsync(squat);

        var summary = await sessions.FinishAsync(id);
        Assert.Equal(1, summary.TotalSets);
        Assert.Equal(0m, summary.TotalVolumeKg);
    }
}

public class HistoryPreservationTests
{
    [Fact]
    public async Task Switching_programs_keeps_previous_program_and_sessions_available()
    {
        await using var app = await TestApp.CreateAsync();
        var (abcde, templateA) = await app.CreateProgramAsync("Treino ABCDE", true, "Treino A", "supino-reto-barra", "crucifixo-halteres");
        for (var i = 0; i < 3; i++) await app.RunSessionAsync(templateA, 40 + i * 2.5m);

        await app.Get<ProgramService>().ArchiveAsync(abcde);
        var (ppl, push) = await app.CreateProgramAsync("Push/Pull/Legs", true, "Push", "supino-reto-barra");
        await app.RunSessionAsync(push, 50);

        var programs = app.Get<ProgramService>();
        var archived = await programs.GetAsync(abcde);
        Assert.Equal(ProgramStatus.Archived, archived!.Status);
        Assert.Equal(2, archived.Templates.Single().CurrentVersion!.Exercises.Count);

        var history = app.Get<HistoryService>();
        Assert.Equal(4, (await history.GetSessionsAsync(new SessionFilter())).Count);
        var oldSessions = await history.GetSessionsAsync(new SessionFilter(ProgramId: abcde));
        Assert.Equal(3, oldSessions.Count);
        Assert.All(oldSessions, s => Assert.Equal("Treino ABCDE", s.ProgramName));
        Assert.Single(await history.GetSessionsAsync(new SessionFilter(ProgramId: ppl)));
    }

    [Fact]
    public async Task Renaming_an_exercise_does_not_change_past_sessions()
    {
        await using var app = await TestApp.CreateAsync();
        var service = app.Get<ExerciseService>();
        var customId = await service.CreateCustomAsync(new ExerciseInput("Supino maluco", null, 1, [], EquipmentType.Barbell, ExerciseType.WeightReps, false, null, null, null, null));
        var programId = await app.Get<ProgramService>().CreateAsync(new ProgramInput("P", null, TrainingGoal.Strength, null, null, null), true);
        var templateId = await app.Get<TemplateService>().CreateAsync(programId, new TemplateInput("A", null, WeekDays.None));
        await app.Get<TemplateService>().SaveExercisesAsync(templateId, [new GymTrack.Domain.Services.PlannedExerciseSpec(customId, 2, 0, 5, 5, null, 50, 120, null)]);
        var summary = await app.RunSessionAsync(templateId, 50);

        await service.UpdateAsync(customId, new ExerciseInput("Supino com pausa", null, 1, [], EquipmentType.Barbell, ExerciseType.WeightReps, false, null, null, null, null));

        var session = await app.Get<HistoryService>().GetSessionAsync(summary.SessionId);
        Assert.Equal("Supino maluco", session!.Exercises.Single().ExerciseName);
    }

    [Fact]
    public async Task Deleting_a_program_permanently_keeps_its_sessions_in_history()
    {
        await using var app = await TestApp.CreateAsync();
        var (programId, templateId) = await app.CreateProgramAsync("Bulking — Março de 2027", true, "Treino A", "supino-reto-barra");
        var summary = await app.RunSessionAsync(templateId, 40);

        await app.Get<ProgramService>().DeleteAsync(programId);

        var session = await app.Get<HistoryService>().GetSessionAsync(summary.SessionId);
        Assert.NotNull(session);
        Assert.Null(session.ProgramId);
        Assert.Null(session.TemplateVersionId);
        Assert.Equal("Bulking — Março de 2027", session.ProgramName);
        Assert.Equal(3, session.Exercises.Single().Sets.Count);
    }

    [Fact]
    public async Task Sessions_from_different_programs_can_be_compared()
    {
        await using var app = await TestApp.CreateAsync();
        var (oldProgram, oldTemplate) = await app.CreateProgramAsync("ABC", true, "Treino A", "supino-reto-barra");
        var first = await app.RunSessionAsync(oldTemplate, 40);
        var copyId = await app.Get<ProgramService>().DuplicateAsync(oldProgram);
        await app.Get<ProgramService>().ActivateAsync(copyId);
        var copiedTemplate = (await app.Get<ProgramService>().GetAsync(copyId))!.Templates.Single().Id;
        var second = await app.RunSessionAsync(copiedTemplate, 45);

        var history = app.Get<HistoryService>();
        var candidates = await history.GetComparisonCandidatesAsync(second.SessionId);
        Assert.Equal(first.SessionId, candidates.First().Id);

        var comparison = await history.CompareAsync(second.SessionId, first.SessionId);
        Assert.Equal(first.SessionId, comparison.Older.Id);
        Assert.All(comparison.Exercises.Single().Sets, p => Assert.Equal(Trend.Up, p.Trend));

        Assert.NotNull(second.Previous);
        Assert.Equal(first.SessionId, second.Previous.SessionId);
    }

    [Fact]
    public async Task History_filters_work()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, a) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        var b = await app.Get<TemplateService>().CreateAsync((await app.Get<ProgramService>().GetActiveAsync())!.Id, new TemplateInput("Treino C", null, WeekDays.None));
        await app.Get<TemplateService>().SaveExercisesAsync(b, [new GymTrack.Domain.Services.PlannedExerciseSpec(await app.ExerciseIdAsync("agachamento-livre"), 3, 0, 8, 8, null, 80, 120, null)]);
        await app.RunSessionAsync(a, 40);
        await app.RunSessionAsync(b, 80);

        var history = app.Get<HistoryService>();
        Assert.Single(await history.GetSessionsAsync(new SessionFilter(TemplateId: b)));
        Assert.Single(await history.GetSessionsAsync(new SessionFilter(MuscleGroupId: GymTrack.Domain.Entities.MuscleGroupIds.Quadriceps)));
        Assert.Single(await history.GetSessionsAsync(new SessionFilter(ExerciseId: await app.ExerciseIdAsync("supino-reto-barra"))));
        Assert.Empty(await history.GetSessionsAsync(new SessionFilter(From: app.Clock.Today.AddDays(1))));
        var options = await history.GetFilterOptionsAsync();
        Assert.Equal(2, options.Exercises.Count);
    }
}

public class PersonalRecordTests
{
    [Fact]
    public async Task Records_are_detected_on_finish_and_recalculated_after_corrections()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        var first = await app.RunSessionAsync(templateId, 40);
        Assert.Empty(first.NewRecords);

        var second = await app.RunSessionAsync(templateId, 45);
        Assert.Contains(second.NewRecords, r => r.Type == RecordType.MaxWeight && r.Value == 45 && r.PreviousValue == 40);

        var records = app.Get<PersonalRecordService>();
        var exerciseId = await app.ExerciseIdAsync("supino-reto-barra");
        Assert.Equal(45m, (await records.GetForExerciseAsync(exerciseId)).Single(r => r.RecordType == RecordType.MaxWeight).Value);

        // Correção do histórico: a sessão de 45 kg na verdade foi 42 kg.
        var session = await app.Get<HistoryService>().GetSessionAsync(second.SessionId);
        foreach (var set in session!.Exercises.Single().Sets)
            await app.Get<SessionService>().UpdateSetAsync(new SetUpdate(set.Id, 10, 42, null, null, null, null, set.SetType, null));
        Assert.Equal(42m, (await records.GetForExerciseAsync(exerciseId)).Single(r => r.RecordType == RecordType.MaxWeight).Value);
        Assert.Equal(1260m, (await app.Get<HistoryService>().GetSessionAsync(second.SessionId))!.TotalVolumeKg);

        // Exclusão definitiva da sessão: o recorde volta a ser o da primeira sessão.
        await app.Get<SessionService>().DeleteCompletedAsync(second.SessionId);
        Assert.Equal(40m, (await records.GetForExerciseAsync(exerciseId)).Single(r => r.RecordType == RecordType.MaxWeight).Value);
    }

    [Fact]
    public async Task Recent_records_appear_on_dashboard()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        await app.RunSessionAsync(templateId, 40);
        await app.RunSessionAsync(templateId, 50);

        var dashboard = await app.Get<DashboardService>().GetAsync();
        Assert.Contains(dashboard.RecentRecords, r => r.Type == RecordType.MaxWeight && r.Value == 50);
        Assert.Equal(2, dashboard.SessionsThisMonth);
        Assert.Equal(templateId, dashboard.SuggestedTemplateId);
        Assert.NotNull(dashboard.LastSession);
        Assert.NotEmpty(dashboard.LoadTrends);
    }
}
