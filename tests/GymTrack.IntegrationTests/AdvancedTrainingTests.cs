using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Infrastructure.Backup;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.IntegrationTests;

/// <summary>Supersets e bi-sets na ficha e no treino.</summary>
public class ExerciseGroupTests
{
    private static async Task<(Guid ProgramId, Guid TemplateId, Guid[] Exercises)> GroupedTemplateAsync(TestApp app)
    {
        var (programId, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        Guid[] ids = [await app.ExerciseIdAsync("supino-reto-barra"), await app.ExerciseIdAsync("crucifixo-halteres"), await app.ExerciseIdAsync("triceps-pulley")];
        await app.Get<TemplateService>().SaveExercisesAsync(templateId,
        [
            new PlannedExerciseSpec(ids[0], 3, 0, 8, 12, null, 40, 60, null, 5),
            new PlannedExerciseSpec(ids[1], 3, 0, 10, 12, null, 14, 90, null, 5),
            new PlannedExerciseSpec(ids[2], 3, 0, 10, 15, null, 20, 120, null, 8) // número sozinho: fica solto
        ]);
        return (programId, templateId, ids);
    }

    [Fact]
    public async Task Template_groups_are_normalized_with_one_rest_per_round_and_changes_create_a_version()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId, ids) = await GroupedTemplateAsync(app);
        var templates = app.Get<TemplateService>();

        var version = (await templates.GetAsync(templateId))!.CurrentVersion!;
        var items = version.OrderedExercises.ToList();
        Assert.Equal(new int?[] { 1, 1, null }, items.Select(e => e.GroupNumber));
        Assert.Equal(new[] { 90, 90, 120 }, items.Select(e => e.RestSeconds)); // descanso da rodada = o do último do grupo
        var used = version.VersionNumber;

        await app.RunSessionAsync(templateId, 40);

        // Separar o grupo numa ficha já usada é mudança de estrutura: nova versão; a usada não muda.
        var result = await templates.SaveExercisesAsync(templateId, items.Select(e =>
            new PlannedExerciseSpec(e.ExerciseId, e.PlannedSets, e.WarmupSets, e.RepsMin, e.RepsMax, e.DurationSeconds,
                e.SuggestedWeightKg, e.RestSeconds, e.Notes)).ToList());
        Assert.Equal(VersioningDecision.CreateNewVersion, result.Decision);
        var template = (await templates.GetAsync(templateId))!;
        Assert.All(template.CurrentVersion!.Exercises, e => Assert.Null(e.GroupNumber));
        var old = template.Versions.Single(v => v.VersionNumber == used);
        Assert.Equal(2, old.Exercises.Count(e => e.GroupNumber == 1));
        Assert.Equal(ids, template.CurrentVersion.OrderedExercises.Select(e => e.ExerciseId));
    }

    [Fact]
    public async Task Session_copies_the_groups_and_can_join_separate_and_move_without_touching_the_template()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId, _) = await GroupedTemplateAsync(app);
        var sessions = app.Get<SessionService>();
        var sessionId = await sessions.StartFromTemplateAsync(templateId);

        async Task<List<WorkoutSessionExercise>> Ordered() => (await sessions.GetAsync(sessionId))!.OrderedExercises.ToList();
        var items = await Ordered();
        Assert.Equal(new int?[] { 1, 1, null }, items.Select(e => e.GroupNumber));
        var (bench, fly, triceps) = (items[0].Id, items[1].Id, items[2].Id);

        // Juntar o tríceps ao grupo: tri-set com o maior descanso entre os três.
        await sessions.JoinWithNextAsync(fly);
        items = await Ordered();
        Assert.Equal(new int?[] { 1, 1, 1 }, items.Select(e => e.GroupNumber));
        Assert.All(items, e => Assert.Equal(120, e.RestSeconds));
        await Assert.ThrowsAsync<DomainException>(() => sessions.JoinWithNextAsync(triceps)); // o último não tem próximo

        // Descanso da rodada vale para o grupo inteiro.
        await sessions.UpdateExerciseAsync(bench, null, 75);
        Assert.All(await Ordered(), e => Assert.Equal(75, e.RestSeconds));

        // Separar o do meio: vai para depois do grupo.
        await sessions.SeparateFromGroupAsync(fly);
        items = await Ordered();
        Assert.Equal(new[] { bench, triceps, fly }, items.Select(e => e.Id));
        Assert.Equal(new int?[] { 1, 1, null }, items.Select(e => e.GroupNumber));

        // O solto sobe passando pelo grupo inteiro; dentro do grupo, a troca é com o vizinho.
        await sessions.MoveExerciseAsync(fly, -1);
        Assert.Equal(new[] { fly, bench, triceps }, (await Ordered()).Select(e => e.Id));
        await sessions.MoveExerciseAsync(triceps, -1);
        items = await Ordered();
        Assert.Equal(new[] { fly, triceps, bench }, items.Select(e => e.Id));
        Assert.Equal(new int?[] { null, 1, 1 }, items.Select(e => e.GroupNumber));

        // Remover um do grupo de dois desfaz o grupo.
        await sessions.RemoveExerciseAsync(bench);
        Assert.All(await Ordered(), e => Assert.Null(e.GroupNumber));

        // A ficha continua como era.
        var template = (await app.Get<TemplateService>().GetAsync(templateId))!;
        Assert.Single(template.Versions);
        Assert.Equal(new int?[] { 1, 1, null }, template.CurrentVersion!.OrderedExercises.Select(e => e.GroupNumber));
    }

    [Fact]
    public async Task History_and_csv_show_the_groups_from_the_session_snapshot()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId, ids) = await GroupedTemplateAsync(app);
        await app.RunSessionAsync(templateId, 30);

        // Mudar a ficha depois não muda o histórico.
        await app.Get<TemplateService>().SaveExercisesAsync(templateId,
            ids.Select(id => new PlannedExerciseSpec(id, 3, 0, 8, 12, null, 40, 90, null)).ToList());

        var session = Assert.Single(await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter()));
        var stored = (await app.Get<HistoryService>().GetSessionAsync(session.Id))!;
        Assert.Equal(new int?[] { 1, 1, null }, stored.OrderedExercises.Select(e => e.GroupNumber));

        var csv = await app.Get<CsvExportService>().BuildCsvAsync();
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.EndsWith("Grupo;No lugar de", lines[0]);
        Assert.Equal(3, lines.Count(l => l.EndsWith(";A1 (Bi-set);"))); // supino e crucifixo: peito
        Assert.Equal(3, lines.Count(l => l.EndsWith(";A2 (Bi-set);")));
        Assert.Equal(3, lines.Count(l => l.EndsWith(";;")));
    }
}

/// <summary>Troca de exercício só no treino.</summary>
public class SubstitutionTests
{
    [Fact]
    public async Task Swap_before_any_set_replaces_in_place_and_keeps_the_template()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra", "triceps-pulley");
        var bench = await app.ExerciseIdAsync("supino-reto-barra");
        var dumbbell = await app.ExerciseIdAsync("supino-reto-halteres");
        var sessions = app.Get<SessionService>();
        var sessionId = await sessions.StartFromTemplateAsync(templateId);
        var item = (await sessions.GetAsync(sessionId))!.OrderedExercises.First();

        var overview = await sessions.GetSubstitutesAsync(item.Id);
        Assert.Equal(item.ExerciseName, overview.OriginalName);
        Assert.False(overview.IsSubstitute);
        Assert.Null(overview.Planned);
        Assert.Equal((0, 3), (overview.CompletedSets, overview.PendingSets));
        Assert.NotEmpty(overview.Suggestions);
        Assert.All(overview.Suggestions, s => Assert.Equal(MuscleGroupIds.Chest, s.Exercise.PrimaryMuscleGroupId));
        Assert.DoesNotContain(overview.Suggestions, s => overview.InSession.Contains(s.Exercise.Id));
        Assert.True(overview.Suggestions.Count <= SubstitutionRanker.MaxSuggestions);

        var result = await sessions.SubstituteAsync(item.Id, dumbbell);

        Assert.Equal(item.Id, result);
        var swapped = (await sessions.GetAsync(sessionId))!.OrderedExercises.First();
        Assert.Equal(dumbbell, swapped.ExerciseId);
        Assert.Equal((bench, item.ExerciseName), (swapped.ReplacedExerciseId, swapped.ReplacedExerciseName));
        Assert.Equal(EquipmentType.Dumbbell, swapped.Equipment);
        Assert.Equal(3, swapped.Sets.Count);
        Assert.Null(swapped.PlannedWeightKg); // a carga planejada era do supino com barra
        Assert.Equal(item.TemplateExerciseId, swapped.TemplateExerciseId);

        // A ficha não muda.
        var template = (await app.Get<TemplateService>().GetAsync(templateId))!;
        Assert.Single(template.Versions);
        Assert.Equal(bench, template.CurrentVersion!.OrderedExercises.First().ExerciseId);

        // Os recordes ficam com o exercício executado.
        foreach (var set in swapped.Sets)
        {
            await sessions.UpdateSetAsync(new SetUpdate(set.Id, 10, 26, null, null, null, null, set.SetType, null));
            await sessions.SetCompletedAsync(set.Id, true);
        }
        await sessions.FinishAsync(sessionId);
        var records = app.Get<PersonalRecordService>();
        Assert.Equal(26m, (await records.GetForExerciseAsync(dumbbell)).Single(r => r.RecordType == RecordType.MaxWeight).Value);
        Assert.Empty(await records.GetForExerciseAsync(bench));
    }

    [Fact]
    public async Task Swap_after_completed_sets_keeps_them_and_moves_the_rest_to_the_new_exercise()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra", "triceps-pulley");
        var dumbbell = await app.ExerciseIdAsync("supino-reto-halteres");
        var sessions = app.Get<SessionService>();
        var sessionId = await sessions.StartFromTemplateAsync(templateId);
        var start = (await sessions.GetAsync(sessionId))!.OrderedExercises.ToList();
        var (item, triceps) = (start[0], start[1]);
        var first = item.OrderedSets.First();
        await sessions.UpdateSetAsync(new SetUpdate(first.Id, 10, 40, null, null, null, null, first.SetType, null));
        await sessions.SetCompletedAsync(first.Id, true);

        var overview = await sessions.GetSubstitutesAsync(item.Id);
        Assert.Equal((1, 2), (overview.CompletedSets, overview.PendingSets));
        var newId = await sessions.SubstituteAsync(item.Id, dumbbell);

        Assert.NotEqual(item.Id, newId);
        var ordered = (await sessions.GetAsync(sessionId))!.OrderedExercises.ToList();
        Assert.Equal(new[] { item.Id, newId, triceps.Id }, ordered.Select(e => e.Id));
        Assert.Equal(new[] { 0, 1, 2 }, ordered.Select(e => e.SortOrder));
        var kept = ordered[0];
        Assert.Equal(first.Id, Assert.Single(kept.Sets).Id);
        Assert.Null(kept.ReplacedExerciseId);
        var added = ordered[1];
        Assert.Equal(dumbbell, added.ExerciseId);
        Assert.Equal(item.ExerciseName, added.ReplacedExerciseName);
        Assert.Equal(2, added.Sets.Count(s => s.SetType != SetType.Warmup));
        Assert.Equal(new[] { 1, 2 }, added.OrderedSets.Select(s => s.SetNumber));
        Assert.Equal(item.TemplateExerciseId, added.TemplateExerciseId);

        // O planejado continua no treino (com a série feita): não é oferecido para voltar.
        Assert.Null((await sessions.GetSubstitutesAsync(newId)).Planned);
        // O exercício que já tem todas as séries feitas não é trocado.
        var peckDeck = await app.ExerciseIdAsync("peck-deck");
        var all = await Assert.ThrowsAsync<DomainException>(() => sessions.SubstituteAsync(kept.Id, peckDeck));
        Assert.Contains("Todas as séries", all.Message);
    }

    [Fact]
    public async Task Going_back_to_the_planned_exercise_clears_the_mark_and_counts_feed_the_suggestions()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        var bench = await app.ExerciseIdAsync("supino-reto-barra");
        var dumbbell = await app.ExerciseIdAsync("supino-reto-halteres");
        var sessions = app.Get<SessionService>();
        var sessionId = await sessions.StartFromTemplateAsync(templateId);
        var item = (await sessions.GetAsync(sessionId))!.Exercises.Single();

        await sessions.SubstituteAsync(item.Id, dumbbell);
        var overview = await sessions.GetSubstitutesAsync(item.Id);
        Assert.True(overview.IsSubstitute);
        Assert.Equal(bench, overview.Planned!.Id); // voltar ao planejado
        Assert.Equal(item.ExerciseName, overview.OriginalName);

        await sessions.SubstituteAsync(item.Id, bench);
        var back = (await sessions.GetAsync(sessionId))!.Exercises.Single();
        Assert.Equal(bench, back.ExerciseId);
        Assert.Null(back.ReplacedExerciseId);
        Assert.Null(back.ReplacedExerciseName);
        Assert.Equal(40m, back.PlannedWeightKg);
        await sessions.CancelAsync(sessionId);

        // Um treino em que o halter substituiu a barra: na próxima vez, a sugestão mostra isso.
        var second = await sessions.StartFromTemplateAsync(templateId);
        var secondItem = (await sessions.GetAsync(second))!.Exercises.Single();
        await sessions.SubstituteAsync(secondItem.Id, dumbbell);
        foreach (var set in (await sessions.GetAsync(second))!.Exercises.Single().Sets)
        {
            await sessions.UpdateSetAsync(new SetUpdate(set.Id, 10, 24, null, null, null, null, set.SetType, null));
            await sessions.SetCompletedAsync(set.Id, true);
        }
        await sessions.FinishAsync(second);
        app.Clock.Advance(TimeSpan.FromDays(2));

        var third = await sessions.StartFromTemplateAsync(templateId);
        var suggestion = (await sessions.GetSubstitutesAsync((await sessions.GetAsync(third))!.Exercises.Single().Id)).Suggestions[0];
        Assert.Equal(dumbbell, suggestion.Exercise.Id);
        Assert.Equal(1, suggestion.TimesUsedForTarget);
        Assert.True(suggestion.Reasons.HasFlag(SubstituteReasons.UsedForTargetBefore));
    }

    [Fact]
    public async Task Swap_rules_are_enforced()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra", "triceps-pulley");
        var exercises = app.Get<ExerciseService>();
        var sessions = app.Get<SessionService>();
        var sessionId = await sessions.StartFromTemplateAsync(templateId);
        var ordered = (await sessions.GetAsync(sessionId))!.OrderedExercises.ToList();
        var item = ordered[0];
        var dumbbell = await app.ExerciseIdAsync("supino-reto-halteres");

        var inSession = await Assert.ThrowsAsync<DomainException>(() => sessions.SubstituteAsync(item.Id, ordered[1].ExerciseId));
        Assert.Contains("já está no treino", inSession.Message);

        var archived = await app.ExerciseIdAsync("peck-deck");
        await exercises.DeleteOrArchiveAsync(archived); // da biblioteca: arquiva
        var ex = await Assert.ThrowsAsync<DomainException>(() => sessions.SubstituteAsync(item.Id, archived));
        Assert.Contains("arquivados", ex.Message);
        Assert.DoesNotContain((await sessions.GetSubstitutesAsync(item.Id)).Suggestions, s => s.Exercise.Id == archived);

        Assert.Equal(item.Id, await sessions.SubstituteAsync(item.Id, item.ExerciseId)); // o mesmo: nada muda

        var set = item.OrderedSets.First();
        await sessions.UpdateSetAsync(new SetUpdate(set.Id, 10, 40, null, null, null, null, set.SetType, null));
        await sessions.SetCompletedAsync(set.Id, true);
        await sessions.FinishAsync(sessionId);
        var finished = await Assert.ThrowsAsync<DomainException>(() => sessions.SubstituteAsync(item.Id, dumbbell));
        Assert.Contains("durante o treino", finished.Message);
    }

    [Fact]
    public async Task An_exercise_known_only_as_the_planned_one_of_a_swap_is_archived_not_deleted()
    {
        await using var app = await TestApp.CreateAsync();
        var exercises = app.Get<ExerciseService>();
        var custom = await exercises.CreateCustomAsync(new ExerciseInput("Supino na máquina do clube", null, MuscleGroupIds.Chest, [],
            EquipmentType.Machine, ExerciseType.WeightReps, false, null, null, null, null));
        var sessions = app.Get<SessionService>();
        var sessionId = await sessions.StartEmptyAsync();
        var itemId = await sessions.AddExerciseAsync(sessionId, custom);
        await sessions.SubstituteAsync(itemId, await app.ExerciseIdAsync("supino-maquina"));
        var set = (await sessions.GetAsync(sessionId))!.Exercises.Single().Sets.First();
        await sessions.UpdateSetAsync(new SetUpdate(set.Id, 10, 50, null, null, null, null, set.SetType, null));
        await sessions.SetCompletedAsync(set.Id, true);
        await sessions.FinishAsync(sessionId);

        // O histórico ainda cita o exercício (no lugar de quem o treino foi feito): ele é arquivado.
        Assert.False(await exercises.DeleteOrArchiveAsync(custom));
        Assert.NotNull(await exercises.GetAsync(custom));
    }
}

/// <summary>Aquecimento aplicado ao treino e configuração das calculadoras.</summary>
public class LoadingToolsTests
{
    [Fact]
    public async Task Warmup_is_applied_before_the_working_sets_only_before_the_first_completed_set()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        var sessions = app.Get<SessionService>();
        var sessionId = await sessions.StartFromTemplateAsync(templateId);
        var item = (await sessions.GetAsync(sessionId))!.Exercises.Single();

        await sessions.ApplyWarmupAsync(item.Id, [new WarmupSetInput(20, 8), new WarmupSetInput(30, 5), new WarmupSetInput(35, 3)]);

        var sets = (await sessions.GetAsync(sessionId))!.Exercises.Single().OrderedSets.ToList();
        Assert.Equal(6, sets.Count);
        Assert.Equal(Enumerable.Range(1, 6), sets.Select(s => s.SetNumber));
        Assert.Equal(new[] { SetType.Warmup, SetType.Warmup, SetType.Warmup }, sets.Take(3).Select(s => s.SetType));
        Assert.Equal(new decimal?[] { 20, 30, 35 }, sets.Take(3).Select(s => s.WeightKg));
        Assert.Equal(new int?[] { 8, 5, 3 }, sets.Take(3).Select(s => s.Reps));
        Assert.All(sets.Skip(3), s => Assert.NotEqual(SetType.Warmup, s.SetType));

        // Aplicar de novo troca o aquecimento (não soma).
        await sessions.ApplyWarmupAsync(item.Id, [new WarmupSetInput(20, 10)]);
        sets = (await sessions.GetAsync(sessionId))!.Exercises.Single().OrderedSets.ToList();
        Assert.Equal(4, sets.Count);
        Assert.Equal(SetType.Warmup, sets[0].SetType);

        await Assert.ThrowsAsync<ValidationException>(() => sessions.ApplyWarmupAsync(item.Id, Enumerable.Repeat(new WarmupSetInput(20, 5), 9).ToList()));
        await Assert.ThrowsAsync<ValidationException>(() => sessions.ApplyWarmupAsync(item.Id, [new WarmupSetInput(20, 0)]));

        await sessions.SetCompletedAsync(sets[0].Id, true);
        var ex = await Assert.ThrowsAsync<DomainException>(() => sessions.ApplyWarmupAsync(item.Id, [new WarmupSetInput(20, 8)]));
        Assert.Contains("antes da primeira série concluída", ex.Message);

        // A ficha não muda.
        Assert.Equal(0, (await app.Get<TemplateService>().GetAsync(templateId))!.CurrentVersion!.Exercises.Single().WarmupSets);
    }

    [Fact]
    public async Task Warmup_rest_from_the_settings_is_used_after_warmup_sets()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        var settings = app.Get<SettingsService>();
        var sessions = app.Get<SessionService>();
        var sessionId = await sessions.StartFromTemplateAsync(templateId);
        var item = (await sessions.GetAsync(sessionId))!.Exercises.Single();
        await sessions.ApplyWarmupAsync(item.Id, [new WarmupSetInput(20, 8)]);
        var sets = (await sessions.GetAsync(sessionId))!.Exercises.Single().OrderedSets.ToList();

        Assert.Equal(90, (await sessions.SetCompletedAsync(sets[0].Id, true)).RestSeconds); // sem configuração: o do exercício
        await sessions.SetCompletedAsync(sets[0].Id, false);

        await settings.UpdateAsync(s => s.WarmupRestSeconds = 45);
        Assert.Equal(45, (await sessions.SetCompletedAsync(sets[0].Id, true)).RestSeconds);
        Assert.Equal(90, (await sessions.SetCompletedAsync(sets[1].Id, true)).RestSeconds);
    }

    [Fact]
    public async Task Loading_settings_are_personal_validated_and_kept_in_kilos()
    {
        await using var app = await TestApp.CreateAsync();
        var settings = app.Get<SettingsService>();

        await Assert.ThrowsAsync<ValidationException>(() => settings.UpdateAsync(s => s.BarWeightKg = 150));
        await Assert.ThrowsAsync<ValidationException>(() => settings.UpdateAsync(s => s.AvailablePlatesKg = "500"));
        await Assert.ThrowsAsync<ValidationException>(() => settings.UpdateAsync(s => s.WarmupScheme = "80:3;40:8"));
        await Assert.ThrowsAsync<ValidationException>(() => settings.UpdateAsync(s => s.WarmupRestSeconds = 4000));

        var custom = LoadingSettings.From(await settings.GetAsync()) with
        {
            BarWeight = 15m,
            Plates = [20m, 10m, 5m, 2.5m],
            WarmupSteps = [new WarmupStep(50, 5), new WarmupStep(70, 3), new WarmupStep(85, 1)],
            WarmupRestSeconds = 60
        };
        await settings.UpdateAsync(custom.ApplyTo);

        await using var restarted = await app.RestartAsync();
        var loaded = LoadingSettings.From(await restarted.Get<SettingsService>().GetAsync());
        Assert.Equal(15m, loaded.BarWeight);
        Assert.Equal(new[] { 20m, 10m, 5m, 2.5m }, loaded.Plates);
        Assert.Equal(custom.WarmupSteps, loaded.WarmupSteps);
        Assert.Equal(60, loaded.WarmupRestSeconds);

        // Um perfil novo começa com as preferências de quem o criou; depois, cada um tem a sua.
        var first = restarted.ProfileId;
        var other = await restarted.CreateProfileAsync("Outro");
        await restarted.SwitchToAsync(other);
        var settingsService = restarted.Get<SettingsService>();
        Assert.Equal(15m, LoadingSettings.From(await settingsService.GetAsync()).BarWeight);
        await settingsService.UpdateAsync((LoadingSettings.From(await settingsService.GetAsync()) with { BarWeight = 20m }).ApplyTo);
        Assert.Null((await settingsService.GetAsync()).BarWeightKg); // a barra padrão volta a ser nula
        await restarted.SwitchToAsync(first);
        Assert.Equal(15m, LoadingSettings.From(await settingsService.GetAsync()).BarWeight);
    }
}

/// <summary>Periodização: ciclos com fases, programas e calendário.</summary>
public class CycleTests
{
    private static CycleInput Input(string name, DateOnly start, params CyclePhaseInput[] phases) => new(name, start, "Observação", phases);

    [Fact]
    public async Task Cycle_is_created_with_phases_dates_position_and_calendar()
    {
        await using var app = await TestApp.CreateAsync();
        var (programId, templateId) = await app.CreateProgramAsync("Hipertrofia", false, "Treino A", "supino-reto-barra");
        var cycles = app.Get<CycleService>();
        var today = app.Clock.Today;
        var start = today.AddDays(-14);

        var id = await cycles.CreateAsync(Input("Ciclo de 7 semanas", start,
            new CyclePhaseInput(CyclePhaseKind.Adaptation, 2, programId, null),
            new CyclePhaseInput(CyclePhaseKind.Hypertrophy, 4, programId, "Foco em volume"),
            new CyclePhaseInput(CyclePhaseKind.Deload, 1, null, null)));

        var summary = Assert.Single(await cycles.ListAsync());
        Assert.Equal(id, summary.Id);
        Assert.Equal(CycleStatus.Active, summary.Status);
        Assert.Equal(7, summary.TotalWeeks);
        Assert.Equal(start.AddDays(48), summary.PlannedEnd);
        Assert.Equal(new CyclePosition(3, 7, 1, CyclePhaseKind.Hypertrophy, 1, 4), summary.Today);
        Assert.Equal(id, (await cycles.GetCurrentAsync())!.Id);

        // Associar o programa não o ativa.
        Assert.Equal(ProgramStatus.Inactive, (await app.Get<ProgramService>().GetAsync(programId))!.Status);

        await app.Get<ProgramService>().ActivateAsync(programId);
        await app.RunSessionAsync(templateId, 40); // hoje, na 3ª semana
        var detail = await cycles.GetDetailAsync(id);
        Assert.Equal(1, detail.Workouts);
        Assert.Equal(new[] { 0, 1, 0 }, detail.Phases.Select(p => p.Workouts));
        Assert.True(detail.Phases[1].IsCurrent);
        Assert.Equal(("Hipertrofia", ProgramStatus.Active, "Foco em volume"), (detail.Phases[1].ProgramName, detail.Phases[1].ProgramStatus, detail.Phases[1].Notes));
        Assert.Null(detail.Phases[2].ProgramId);
        Assert.Equal(7, detail.Weeks.Count);
        Assert.Equal(3, Assert.Single(detail.Weeks, w => w.IsCurrent).Week.Number);
        Assert.Equal(1, detail.Weeks[2].Workouts);
    }

    [Fact]
    public async Task Update_rewrites_the_phases_and_end_and_resume_follow_the_plan()
    {
        await using var app = await TestApp.CreateAsync();
        var cycles = app.Get<CycleService>();
        var today = app.Clock.Today;
        var id = await cycles.CreateAsync(Input("Ciclo", today.AddDays(-7),
            new CyclePhaseInput(CyclePhaseKind.Hypertrophy, 4, null, null)));

        await cycles.UpdateAsync(id, new CycleInput("Ciclo renomeado", today.AddDays(-7), null,
        [
            new CyclePhaseInput(CyclePhaseKind.Strength, 3, null, "Força"),
            new CyclePhaseInput(CyclePhaseKind.Intensification, 2, null, null),
            new CyclePhaseInput(CyclePhaseKind.Recovery, 1, null, null)
        ]));
        var cycle = (await cycles.GetAsync(id))!;
        Assert.Equal("Ciclo renomeado", cycle.Name);
        Assert.Null(cycle.Notes);
        Assert.Equal(new[] { CyclePhaseKind.Strength, CyclePhaseKind.Intensification, CyclePhaseKind.Recovery }, cycle.OrderedPhases.Select(p => p.Kind));
        Assert.Equal(new[] { 0, 1, 2 }, cycle.OrderedPhases.Select(p => p.SortOrder));
        Assert.Equal(6, cycle.TotalWeeks);
        await using (var db = app.CreateProfileDb())
            Assert.Equal(3, await db.TrainingCyclePhases.CountAsync()); // as fases antigas saíram

        await cycles.EndAsync(id);
        var ended = Assert.Single(await cycles.ListAsync());
        Assert.Equal((CycleStatus.EndedEarly, today), (ended.Status, ended.EffectiveEnd));
        Assert.Null(await cycles.GetCurrentAsync());
        await Assert.ThrowsAsync<DomainException>(() => cycles.EndAsync(id));
        await Assert.ThrowsAsync<DomainException>(() =>
            cycles.UpdateAsync(id, Input("Ciclo", today.AddDays(1), new CyclePhaseInput(CyclePhaseKind.Strength, 3, null, null))));

        await cycles.ResumeAsync(id);
        Assert.Equal(CycleStatus.Active, Assert.Single(await cycles.ListAsync()).Status);
    }

    [Fact]
    public async Task Cycles_cannot_overlap()
    {
        await using var app = await TestApp.CreateAsync();
        var cycles = app.Get<CycleService>();
        var today = app.Clock.Today;
        var first = await cycles.CreateAsync(Input("Primeiro", today, new CyclePhaseInput(CyclePhaseKind.Hypertrophy, 4, null, null)));

        var overlap = await Assert.ThrowsAsync<DomainException>(() =>
            cycles.CreateAsync(Input("Segundo", today.AddDays(27), new CyclePhaseInput(CyclePhaseKind.Strength, 2, null, null))));
        Assert.Contains("\"Primeiro\"", overlap.Message);
        var next = await cycles.CreateAsync(Input("Segundo", today.AddDays(28), new CyclePhaseInput(CyclePhaseKind.Strength, 2, null, null)));
        Assert.Equal(CycleStatus.Planned, (await cycles.ListAsync()).Single(c => c.Id == next).Status);

        // Aumentar o primeiro invadiria o segundo (a checagem usa as fases novas).
        await Assert.ThrowsAsync<DomainException>(() => cycles.UpdateAsync(first, Input("Primeiro", today,
            new CyclePhaseInput(CyclePhaseKind.Hypertrophy, 4, null, null), new CyclePhaseInput(CyclePhaseKind.Deload, 1, null, null))));
        Assert.Equal(4, (await cycles.GetAsync(first))!.TotalWeeks);

        // Encerrado cedo, o primeiro libera as semanas; retomar então colidiria com um terceiro ciclo.
        app.Clock.Advance(TimeSpan.FromDays(7));
        await cycles.EndAsync(first);
        var third = await cycles.CreateAsync(Input("Terceiro", app.Clock.Today.AddDays(1), new CyclePhaseInput(CyclePhaseKind.Adaptation, 1, null, null)));
        await Assert.ThrowsAsync<DomainException>(() => cycles.ResumeAsync(first));
        Assert.Equal(CycleStatus.EndedEarly, (await cycles.ListAsync()).Single(c => c.Id == first).Status);
        Assert.Equal(3, (await cycles.ListAsync()).Count);
        await cycles.DeleteAsync(third);
        await cycles.ResumeAsync(first);
        Assert.Equal(CycleStatus.Active, (await cycles.ListAsync()).Single(c => c.Id == first).Status);
    }

    [Fact]
    public async Task Cycle_input_is_validated()
    {
        await using var app = await TestApp.CreateAsync();
        var cycles = app.Get<CycleService>();
        var today = app.Clock.Today;
        var phase = new CyclePhaseInput(CyclePhaseKind.Hypertrophy, 4, null, null);

        await Assert.ThrowsAsync<ValidationException>(() => cycles.CreateAsync(Input(" ", today, phase)));
        await Assert.ThrowsAsync<ValidationException>(() => cycles.CreateAsync(Input("Ciclo", today)));
        await Assert.ThrowsAsync<ValidationException>(() => cycles.CreateAsync(Input("Ciclo", today, phase with { Weeks = 0 })));
        await Assert.ThrowsAsync<ValidationException>(() => cycles.CreateAsync(Input("Ciclo", today, phase with { Weeks = 27 })));
        await Assert.ThrowsAsync<ValidationException>(() => cycles.CreateAsync(Input("Ciclo", today, phase with { Kind = (CyclePhaseKind)9 })));
        await Assert.ThrowsAsync<ValidationException>(() => cycles.CreateAsync(Input("Ciclo", today, Enumerable.Repeat(phase with { Weeks = 26 }, 5).ToArray())));
        await Assert.ThrowsAsync<ValidationException>(() => cycles.CreateAsync(Input("Ciclo", today, Enumerable.Repeat(phase with { Weeks = 1 }, 13).ToArray())));
        await Assert.ThrowsAsync<ValidationException>(() => cycles.CreateAsync(Input("Ciclo", new DateOnly(1999, 12, 31), phase)));
        await Assert.ThrowsAsync<NotFoundException>(() => cycles.CreateAsync(Input("Ciclo", today, phase with { ProgramId = Guid.NewGuid() })));
        Assert.Empty(await cycles.ListAsync());
    }

    [Fact]
    public async Task Deleting_a_program_keeps_the_phase_without_it_and_cycles_are_per_profile()
    {
        await using var app = await TestApp.CreateAsync();
        var programs = app.Get<ProgramService>();
        var programId = await programs.CreateAsync(new ProgramInput("Força", null, TrainingGoal.Strength, null, null, null), false);
        var cycles = app.Get<CycleService>();
        var id = await cycles.CreateAsync(Input("Ciclo", app.Clock.Today, new CyclePhaseInput(CyclePhaseKind.Strength, 3, programId, null)));

        await programs.DeleteAsync(programId);

        var phase = Assert.Single((await cycles.GetAsync(id))!.Phases);
        Assert.Null(phase.ProgramId);
        Assert.Null((await cycles.GetDetailAsync(id)).Phases.Single().ProgramName);

        var other = await app.CreateProfileAsync("Outro");
        await app.SwitchToAsync(other);
        Assert.Empty(await cycles.ListAsync());
        await Assert.ThrowsAsync<NotFoundException>(() => cycles.GetDetailAsync(id));
        // Os ciclos de outro perfil não contam para a sobreposição.
        await cycles.CreateAsync(Input("Ciclo do outro", app.Clock.Today, new CyclePhaseInput(CyclePhaseKind.Hypertrophy, 4, null, null)));
        Assert.Single(await cycles.ListAsync());
    }
}

/// <summary>Backup, exemplo e exclusão com os dados da Fase 6.</summary>
public class AdvancedTrainingDataTests
{
    [Fact]
    public async Task Backup_round_trip_keeps_groups_swaps_tool_settings_and_cycles()
    {
        await using var app = await TestApp.CreateAsync();
        var (programId, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra", "crucifixo-halteres");
        var templates = app.Get<TemplateService>();
        var version = (await templates.GetAsync(templateId))!.CurrentVersion!;
        await templates.SaveExercisesAsync(templateId, version.OrderedExercises.Select(e => new PlannedExerciseSpec(e.ExerciseId, 3, 0, 8, 12,
            null, 40, 90, null, 1)).ToList());
        var sessions = app.Get<SessionService>();
        var sessionId = await sessions.StartFromTemplateAsync(templateId);
        var bench = (await sessions.GetAsync(sessionId))!.OrderedExercises.First();
        await sessions.SubstituteAsync(bench.Id, await app.ExerciseIdAsync("supino-reto-halteres"));
        foreach (var set in (await sessions.GetAsync(sessionId))!.Exercises.SelectMany(e => e.Sets))
        {
            await sessions.UpdateSetAsync(new SetUpdate(set.Id, 10, 20, null, null, null, null, set.SetType, null));
            await sessions.SetCompletedAsync(set.Id, true);
        }
        await sessions.FinishAsync(sessionId);
        await app.Get<SettingsService>().UpdateAsync(s =>
        {
            s.BarWeightKg = 15;
            s.AvailablePlatesKg = "20;10;5";
            s.WarmupScheme = "50:5;75:3";
            s.WarmupRestSeconds = 60;
        });
        var cycleId = await app.Get<CycleService>().CreateAsync(new CycleInput("Ciclo", app.Clock.Today, "Notas",
            [new CyclePhaseInput(CyclePhaseKind.Hypertrophy, 4, programId, "Volume"), new CyclePhaseInput(CyclePhaseKind.Deload, 1, null, null)]));

        var backup = app.Get<IBackupService>();
        var path = await backup.CreateBackupAsync(Path.Combine(app.Root, "export"));
        Assert.Equal(1, (await backup.InspectAsync(path)).TrainingCycles);
        await app.Get<CycleService>().DeleteAsync(cycleId);
        await app.Get<SettingsService>().UpdateAsync(s => s.BarWeightKg = null);

        await backup.RestoreAsync(path);

        await using var restarted = await app.RestartAsync();
        var cycle = (await restarted.Get<CycleService>().GetAsync(cycleId))!;
        Assert.Equal(("Ciclo", "Notas", 5), (cycle.Name, cycle.Notes, cycle.TotalWeeks));
        Assert.Equal(programId, cycle.OrderedPhases.First().ProgramId);
        Assert.Equal("Volume", cycle.OrderedPhases.First().Notes);
        var settings = await restarted.Get<SettingsService>().GetAsync();
        Assert.Equal((15m, "20;10;5", "50:5;75:3", 60), (settings.BarWeightKg!.Value, settings.AvailablePlatesKg, settings.WarmupScheme, settings.WarmupRestSeconds!.Value));
        var stored = (await restarted.Get<HistoryService>().GetSessionAsync(sessionId))!;
        Assert.Equal(new int?[] { 1, 1 }, stored.OrderedExercises.Select(e => e.GroupNumber));
        var swapped = stored.OrderedExercises.First();
        Assert.Equal((bench.ExerciseId, bench.ExerciseName), (swapped.ReplacedExerciseId!.Value, swapped.ReplacedExerciseName));
        Assert.Equal(new int?[] { 1, 1 }, (await restarted.Get<TemplateService>().GetAsync(templateId))!.CurrentVersion!.OrderedExercises.Select(e => e.GroupNumber));
    }

    [Theory]
    [InlineData("trainingCyclePhases", "weeks", "27")]
    [InlineData("trainingCyclePhases", "kind", "9")]
    [InlineData("trainingCyclePhases", "cycleId", "\"00000000-0000-0000-0000-000000000001\"")]
    [InlineData("trainingCycles", "name", "\"\"")]
    [InlineData("sessionExercises", "groupNumber", "0")]
    [InlineData("sessionExercises", "replacedExerciseName", "\"Só o nome\"")]
    [InlineData("profileSettings", "warmupScheme", "\"80:3;40:8\"")]
    [InlineData("profileSettings", "barWeightKg", "500")]
    public async Task Backup_with_invalid_phase_six_data_is_rejected(string list, string property, string json)
    {
        await using var app = await TestApp.CreateAsync();
        var (programId, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        await app.RunSessionAsync(templateId, 40);
        await app.Get<CycleService>().CreateAsync(new CycleInput("Ciclo", app.Clock.Today, null,
            [new CyclePhaseInput(CyclePhaseKind.Hypertrophy, 4, programId, null)]));
        var backup = app.Get<IBackupService>();
        var path = await backup.CreateBackupAsync(Path.Combine(app.Root, "export"));

        await RewriteAsync(path, data => data[list]!.AsArray()[0]!.AsObject()[property] = JsonNode.Parse(json));

        var ex = await Assert.ThrowsAsync<BackupValidationException>(() => backup.RestoreAsync(path));
        Assert.StartsWith("Backup inválido", ex.Message);
        Assert.Single(await app.Get<CycleService>().ListAsync()); // nada mudou
    }

    [Fact]
    public async Task Sample_data_has_groups_and_a_cycle_and_removing_it_takes_them_away()
    {
        await using var app = await TestApp.CreateAsync();
        var samples = app.Get<SampleDataService>();
        var sampleProfile = await samples.LoadAsync();
        await app.SwitchToAsync(sampleProfile);

        var cycle = Assert.Single(await app.Get<CycleService>().ListAsync());
        Assert.True(cycle.IsSample);
        Assert.Equal(CycleStatus.Active, cycle.Status);
        Assert.Equal(12, cycle.TotalWeeks);
        await using (var db = app.CreateProfileDb())
        {
            Assert.Equal(4, await db.TemplateExercises.CountAsync(e => e.GroupNumber != null));
            Assert.True(await db.SessionExercises.AnyAsync(e => e.GroupNumber != null));
        }

        await samples.RemoveAsync();
        await using var all = app.CreateAllProfilesDb();
        Assert.False(await all.TrainingCycles.IgnoreQueryFilters().AnyAsync());
        Assert.False(await all.TrainingCyclePhases.IgnoreQueryFilters().AnyAsync());
    }

    private static async Task RewriteAsync(string path, Action<JsonObject> change)
    {
        JsonObject data, manifest;
        using (var zip = ZipFile.OpenRead(path))
        {
            data = JsonNode.Parse(await new StreamReader(zip.GetEntry("data.json")!.Open()).ReadToEndAsync())!.AsObject();
            manifest = JsonNode.Parse(await new StreamReader(zip.GetEntry("manifest.json")!.Open()).ReadToEndAsync())!.AsObject();
        }
        change(data);
        var bytes = Encoding.UTF8.GetBytes(data.ToJsonString());
        manifest["dataSha256"] = Convert.ToHexString(SHA256.HashData(bytes));
        File.Delete(path);
        using var rewritten = ZipFile.Open(path, ZipArchiveMode.Create);
        await using (var s = rewritten.CreateEntry("manifest.json").Open()) await s.WriteAsync(Encoding.UTF8.GetBytes(manifest.ToJsonString()));
        await using (var s = rewritten.CreateEntry("data.json").Open()) await s.WriteAsync(bytes);
    }
}
