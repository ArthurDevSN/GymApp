using GymTrack.Application.Models;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using Xunit;

namespace GymTrack.UnitTests;

public class ExerciseGroupingTests
{
    [Fact]
    public void Normalize_keeps_runs_of_two_or_more_and_renumbers_in_order()
    {
        var result = ExerciseGrouping.Normalize([5, 5, null, 2, 7, 7, 7]);

        Assert.Equal(new int?[] { 1, 1, null, null, 2, 2, 2 }, result);
    }

    [Fact]
    public void Same_number_split_by_another_exercise_forms_two_groups()
    {
        // O número só vale para vizinhos: 3, 3, solto, 3, 3 são dois grupos.
        Assert.Equal(new int?[] { 1, 1, null, 2, 2 }, ExerciseGrouping.Normalize([3, 3, null, 3, 3]));
    }

    [Fact]
    public void Blocks_give_letters_and_codes()
    {
        var blocks = ExerciseGrouping.Blocks([1, 1, null, 2, 2, 2]);

        Assert.Equal(3, blocks.Count);
        Assert.Equal("A", blocks[0].Letter);
        Assert.Null(blocks[1].Letter);
        Assert.Equal("B", blocks[2].Letter);
        Assert.Equal("A2", ExerciseGrouping.Code(blocks[0], 1));
        Assert.Equal("B3", ExerciseGrouping.Code(blocks[2], 5));
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(27, "AB")]
    [InlineData(701, "ZZ")]
    [InlineData(702, "AAA")]
    public void Letters_continue_after_Z(int index, string expected) =>
        Assert.Equal(expected, ExerciseGrouping.Letter(index));

    [Theory]
    [InlineData(new[] { 1, 1 }, ExerciseGroupKind.BiSet)]
    [InlineData(new[] { 1, 2 }, ExerciseGroupKind.Superset)]
    [InlineData(new[] { 1, 1, 1 }, ExerciseGroupKind.TriSet)]
    [InlineData(new[] { 1, 2, 3 }, ExerciseGroupKind.Circuit)]
    [InlineData(new[] { 4, 4, 4, 4 }, ExerciseGroupKind.GiantSet)]
    [InlineData(new[] { 1, 1, 2, 2 }, ExerciseGroupKind.Circuit)]
    public void Kind_depends_on_size_and_muscles(int[] muscles, ExerciseGroupKind expected) =>
        Assert.Equal(expected, ExerciseGrouping.Kind(muscles));

    [Fact]
    public void Join_with_next_creates_extends_and_merges_groups()
    {
        int?[] solo = [null, null, null, null];

        var pair = ExerciseGrouping.JoinWithNext(solo, 0);
        Assert.Equal(new int?[] { 1, 1, null, null }, pair);

        var triple = ExerciseGrouping.JoinWithNext(pair, 1);
        Assert.Equal(new int?[] { 1, 1, 1, null }, triple);

        var merged = ExerciseGrouping.JoinWithNext([1, 1, 2, 2], 1);
        Assert.Equal(new int?[] { 1, 1, 1, 1 }, merged);

        // O último não tem com quem juntar.
        Assert.Equal(new int?[] { null, null }, ExerciseGrouping.JoinWithNext([null, null], 1));
    }

    [Fact]
    public void Separate_keeps_the_ends_in_place_and_moves_a_middle_member_after_the_group()
    {
        var first = ExerciseGrouping.Separate([1, 1, 1], 0);
        Assert.Equal(new[] { 0, 1, 2 }, first.Order);
        Assert.Equal(new int?[] { null, 1, 1 }, first.Groups);

        var middle = ExerciseGrouping.Separate([1, 1, 1, null], 1);
        Assert.Equal(new[] { 0, 2, 1, 3 }, middle.Order);
        Assert.Equal(new int?[] { 1, 1, null, null }, middle.Groups);

        // Grupo de dois: os dois ficam soltos.
        var pair = ExerciseGrouping.Separate([1, 1], 1);
        Assert.Equal(new int?[] { null, null }, pair.Groups);
        Assert.False(ExerciseGrouping.Separate([null, null], 0).Changed([null, null]));
    }

    [Fact]
    public void Move_swaps_inside_the_group_and_moves_whole_groups_past_solo_exercises()
    {
        // Dentro do grupo: troca com o vizinho.
        var inside = ExerciseGrouping.Move([1, 1, null], 0, 1);
        Assert.Equal(new[] { 1, 0, 2 }, inside.Order);
        Assert.Equal(new int?[] { 1, 1, null }, inside.Groups);

        // Solto pula o grupo inteiro.
        var solo = ExerciseGrouping.Move([null, 1, 1], 0, 1);
        Assert.Equal(new[] { 1, 2, 0 }, solo.Order);
        Assert.Equal(new int?[] { 1, 1, null }, solo.Groups);

        // Na ponta do grupo, o grupo inteiro anda.
        var edge = ExerciseGrouping.Move([1, 1, null], 1, 1);
        Assert.Equal(new[] { 2, 0, 1 }, edge.Order);
        Assert.Equal(new int?[] { null, 1, 1 }, edge.Groups);

        // Fora dos limites: nada muda.
        Assert.False(ExerciseGrouping.Move([null, null], 0, -1).Changed([null, null]));
    }

    [Fact]
    public void Members_and_round_rests_use_the_last_member()
    {
        int?[] groups = [1, 1, null];

        Assert.Equal(new[] { 0, 1 }, ExerciseGrouping.Members(groups, 1));
        Assert.Equal(new[] { 2 }, ExerciseGrouping.Members(groups, 2));
        Assert.Equal(new[] { 90, 90, 120 }, ExerciseGrouping.RoundRests(groups, [60, 90, 120]));
    }

    [Fact]
    public void Normalize_plan_unifies_group_rest_and_drops_lonely_numbers()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var plan = ExerciseGrouping.NormalizePlan(
        [
            new PlannedExerciseSpec(a, 3, 0, 8, 12, null, null, 30, null, 4),
            new PlannedExerciseSpec(b, 3, 0, 8, 12, null, null, 75, null, 4),
            new PlannedExerciseSpec(c, 3, 0, 8, 12, null, null, 90, null, 9)
        ]);

        Assert.Equal(new int?[] { 1, 1, null }, plan.Select(p => p.GroupNumber));
        Assert.Equal(new[] { 75, 75, 90 }, plan.Select(p => p.RestSeconds));
    }
}

public class GroupSequenceTests
{
    private static GroupSetState W(bool done = false) => new(false, done);
    private static GroupSetState Wu(bool done = false) => new(true, done);

    [Fact]
    public void Round_goes_through_every_member_without_rest_then_rests()
    {
        // A1 concluiu a 1ª série: segue para A2 sem descanso.
        var afterA1 = GroupSequence.After([[W(true), W(), W()], [W(), W(), W()]], 0, false);
        Assert.Equal(new GroupStep(false, 1, 0), afterA1);

        // A2 concluiu a 1ª série: fim da rodada, descanso e volta para A1 (2ª série).
        var afterA2 = GroupSequence.After([[W(true), W(), W()], [W(true), W(), W()]], 1, false);
        Assert.Equal(new GroupStep(true, 0, 1), afterA2);
    }

    [Fact]
    public void Finished_group_rests_with_no_next_set()
    {
        var step = GroupSequence.After([[W(true)], [W(true)]], 1, false);

        Assert.True(step.Rest);
        Assert.True(step.IsGroupFinished);
    }

    [Fact]
    public void Warmup_rounds_come_before_working_rounds()
    {
        // A1 tem aquecimento; A2 não. Depois do aquecimento de A1, descanso e a 1ª série de trabalho de A1.
        var step = GroupSequence.After([[Wu(true), W(), W()], [W(), W()]], 0, true);
        Assert.Equal(new GroupStep(true, 0, 1), step);

        // Aquecimento nos dois: depois do de A1, o de A2 (sem descanso).
        var both = GroupSequence.After([[Wu(true), W()], [Wu(), W()]], 0, true);
        Assert.Equal(new GroupStep(false, 1, 0), both);
    }

    [Fact]
    public void Members_that_finished_are_skipped()
    {
        // A1 tem 2 séries (feitas); A2 tem 3. Depois da 2ª de A2, a próxima rodada é só A2.
        var step = GroupSequence.After([[W(true), W(true)], [W(true), W(true), W()]], 1, false);

        Assert.Equal(new GroupStep(true, 1, 2), step);
    }

    [Fact]
    public void Sets_done_out_of_order_still_lead_to_the_first_pending_set()
    {
        // A pessoa concluiu a 2ª série de A1 antes da 1ª: segue para A2 e a rodada seguinte retoma a 1ª de A1.
        var step = GroupSequence.After([[W(), W(true)], [W(), W()]], 0, false);
        Assert.Equal(new GroupStep(false, 1, 0), step);

        var next = GroupSequence.After([[W(), W(true)], [W(true), W()]], 1, false);
        Assert.Equal(new GroupStep(true, 0, 0), next);
    }
}

public class SubstitutionRankerTests
{
    private static readonly Guid Target = Guid.NewGuid();

    private static readonly SubstituteTarget Bench = new(Target, MuscleGroupIds.Chest, [MuscleGroupIds.Triceps, MuscleGroupIds.Shoulders],
        EquipmentType.Barbell, ExerciseType.WeightReps, false);

    private static SubstituteCandidate Candidate(string name, int muscle = MuscleGroupIds.Chest, EquipmentType equipment = EquipmentType.Dumbbell,
        ExerciseType type = ExerciseType.WeightReps, bool unilateral = false, bool favorite = false, int sessions = 0, int used = 0,
        int[]? secondary = null, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), name, muscle, secondary ?? [], equipment, type, unilateral, favorite, sessions, used);

    [Fact]
    public void Only_the_same_primary_muscle_enters_and_the_target_and_excluded_stay_out()
    {
        var excluded = Candidate("Crucifixo");
        var result = SubstitutionRanker.Rank(Bench,
        [
            Candidate("Supino reto", id: Target),
            Candidate("Remada", muscle: MuscleGroupIds.Back),
            excluded,
            Candidate("Supino com halteres")
        ], [excluded.ExerciseId]);

        Assert.Equal(new[] { "Supino com halteres" }, result.Select(r => r.Name));
        Assert.True(result[0].Reasons.HasFlag(SubstituteReasons.SameMuscle));
    }

    [Fact]
    public void Equipment_history_and_previous_substitutions_raise_the_score()
    {
        var result = SubstitutionRanker.Rank(Bench,
        [
            Candidate("A sem nada"),
            Candidate("B mesma barra", equipment: EquipmentType.Barbell),
            Candidate("C já usado no lugar", used: 3),
            Candidate("D favorito e feito", favorite: true, sessions: 6)
        ], []);

        // C: 4 + 3 = 7 (+3 tipo +2 lado) = 12; B: 4 + 3 + 2 = 9; D: 2 + 2 + 3 + 2 = 9; A: 3 + 2 = 5.
        Assert.Equal("C já usado no lugar", result[0].Name);
        Assert.Equal(12, result[0].Score);
        Assert.True(result[0].Reasons.HasFlag(SubstituteReasons.UsedForTargetBefore));
        Assert.Equal(3, result[0].TimesUsedForTarget);
        // Empate entre B e D (9): desempata o que foi mais feito (D).
        Assert.Equal(new[] { "D favorito e feito", "B mesma barra", "A sem nada" }, result.Skip(1).Select(r => r.Name));
    }

    [Fact]
    public void Shared_secondary_muscles_count_up_to_three_and_duration_types_are_penalized()
    {
        var shared = SubstitutionRanker.Rank(Bench, [Candidate("Secundários", secondary: [MuscleGroupIds.Triceps, MuscleGroupIds.Shoulders])], []);
        Assert.Equal(3 + 2 + 4, shared[0].Score);
        Assert.True(shared[0].Reasons.HasFlag(SubstituteReasons.SharedSecondaryMuscles));

        var timed = SubstitutionRanker.Rank(Bench, [Candidate("Prancha", type: ExerciseType.Duration)], []);
        Assert.Equal(-5 + 2, timed[0].Score);

        var bodyweight = SubstitutionRanker.Rank(Bench, [Candidate("Flexão", type: ExerciseType.Bodyweight)], []);
        Assert.Equal(1 + 2, bodyweight[0].Score);
    }

    [Fact]
    public void Max_limits_the_number_of_suggestions()
    {
        var many = Enumerable.Range(1, 15).Select(i => Candidate($"Exercício {i:00}"));

        Assert.Equal(SubstitutionRanker.MaxSuggestions, SubstitutionRanker.Rank(Bench, many, []).Count);
        Assert.Equal(3, SubstitutionRanker.Rank(Bench, many, [], max: 3).Count);
    }

    [Fact]
    public void Reasons_text_lists_what_matched()
    {
        var text = SubstitutionText.Reasons(SubstituteReasons.SameMuscle | SubstituteReasons.SameEquipment | SubstituteReasons.UsedForTargetBefore, 2);

        Assert.Equal("Mesmo grupo muscular · mesmo equipamento · usado 2 vezes no lugar deste", text);
        Assert.Equal("Mesmo grupo muscular · já feito por você", SubstitutionText.Reasons(SubstituteReasons.SameMuscle | SubstituteReasons.PerformedBefore, 0));
    }

    [Fact]
    public void Partial_note_uses_singular_and_plural()
    {
        Assert.Equal("A série concluída fica no exercício atual; as 2 séries que faltam passam para o novo exercício.",
            SubstitutionText.PartialNote(1, 2));
        Assert.Equal("As 3 séries concluídas ficam no exercício atual; a série que falta passa para o novo exercício.",
            SubstitutionText.PartialNote(3, 1));
    }
}

public class WarmupTests
{
    [Fact]
    public void Scheme_parses_and_formats()
    {
        var steps = WarmupScheme.Parse(" 40:8 ; 60:5;80:3 ");

        Assert.NotNull(steps);
        Assert.Equal(new[] { new WarmupStep(40, 8), new WarmupStep(60, 5), new WarmupStep(80, 3) }, steps);
        Assert.Equal(WarmupScheme.Default, WarmupScheme.Format(steps));
        Assert.Equal(WarmupScheme.DefaultSteps, WarmupScheme.ParseOrDefault(null));
        Assert.Equal(WarmupScheme.DefaultSteps, WarmupScheme.ParseOrDefault("lixo"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("60:5;40:8")]
    [InlineData("40:8;40:5")]
    [InlineData("5:8")]
    [InlineData("96:1")]
    [InlineData("40:0")]
    [InlineData("40:31")]
    [InlineData("40-8")]
    [InlineData("a:b")]
    [InlineData("-40:8")]
    [InlineData("10:1;20:1;30:1;40:1;50:1;60:1;70:1;80:1;90:1")]
    public void Invalid_schemes_are_rejected(string text) => Assert.Null(WarmupScheme.Parse(text));

    [Fact]
    public void Warmup_with_bar_uses_loads_that_can_be_built()
    {
        var plan = WarmupCalculator.Calculate(100m, WarmupScheme.DefaultSteps, 20m,
            w => PlateCalculator.Nearest(w, 20m, PlateInventory.DefaultKg));

        Assert.Equal(new[] { new WarmupSetPlan(40, 40m, 8), new WarmupSetPlan(60, 60m, 5), new WarmupSetPlan(80, 80m, 3) }, plan);
    }

    [Fact]
    public void Light_working_load_starts_at_the_bar_and_skips_repeated_loads()
    {
        // 30 kg: 40% e 60% viram a barra vazia (20 kg; a segunda repetiria a carga), 80% vira 25 kg.
        var plan = WarmupCalculator.Calculate(30m, WarmupScheme.DefaultSteps, 20m,
            w => PlateCalculator.Nearest(w, 20m, PlateInventory.DefaultKg));

        Assert.Equal(new[] { new WarmupSetPlan(40, 20m, 8), new WarmupSetPlan(80, 25m, 3) }, plan);
    }

    [Fact]
    public void Nothing_reaches_or_passes_the_working_load()
    {
        Assert.Empty(WarmupCalculator.Calculate(20m, WarmupScheme.DefaultSteps, 20m, w => PlateCalculator.Nearest(w, 20m, PlateInventory.DefaultKg)));
        Assert.Empty(WarmupCalculator.Calculate(0m, WarmupScheme.DefaultSteps, 0m, w => w));
    }

    [Fact]
    public void Without_bar_the_load_follows_the_increment()
    {
        var plan = WarmupCalculator.Calculate(32m, WarmupScheme.DefaultSteps, 0m, w => WarmupCalculator.RoundToIncrement(w, 2m));

        // 12,8 → 12; 19,2 → 20; 25,6 → 26.
        Assert.Equal(new[] { 12m, 20m, 26m }, plan.Select(p => p.Weight));
        // Incremento padrão (2,5 kg), exemplo de docs/recursos-avancados.md: 12,5, 20 e 25 kg.
        Assert.Equal(new[] { 12.5m, 20m, 25m }, WarmupCalculator.Calculate(32m, WarmupScheme.DefaultSteps, 0m,
            w => WarmupCalculator.RoundToIncrement(w, 2.5m)).Select(p => p.Weight));
        Assert.Equal(42.5m, WarmupCalculator.RoundToIncrement(41.25m, 2.5m));
        Assert.Equal(7.3m, WarmupCalculator.RoundToIncrement(7.3m, 0m));
    }
}

public class PlateCalculatorTests
{
    [Fact]
    public void Hundred_kilos_on_a_twenty_kilo_bar_is_forty_per_side()
    {
        var result = PlateCalculator.Calculate(100m, 20m, PlateInventory.DefaultKg);

        Assert.NotNull(result.Exact);
        Assert.Equal(40m, result.Exact.PerSide);
        Assert.Equal(new[] { 25m, 15m }, result.Exact.PlatesPerSide);
        Assert.Equal(100m, result.Best!.Total);
        Assert.Equal("25 + 15 kg", LoadingText.Plates(result.Exact.PlatesPerSide, WeightUnit.Kg));
        Assert.Equal("40 kg de cada lado", LoadingText.PerSide(result.Exact.PerSide, WeightUnit.Kg));
    }

    [Fact]
    public void Uses_the_fewest_plates_and_repeats_sizes_when_needed()
    {
        var result = PlateCalculator.Calculate(140m, 20m, [20m, 10m, 5m]);

        Assert.Equal(new[] { 20m, 20m, 20m }, result.Exact!.PlatesPerSide);
        Assert.Equal("3 × 20 kg", LoadingText.Plates(result.Exact.PlatesPerSide, WeightUnit.Kg));

        var fine = PlateCalculator.Calculate(22.5m, 20m, PlateInventory.DefaultKg);
        Assert.Equal(new[] { 1.25m }, fine.Exact!.PlatesPerSide);
    }

    [Fact]
    public void Without_an_exact_load_gives_the_nearest_below_and_above()
    {
        var result = PlateCalculator.Calculate(101m, 20m, PlateInventory.DefaultKg);

        Assert.Null(result.Exact);
        Assert.Equal(100m, result.Below!.Total);
        Assert.Equal(102.5m, result.Above!.Total);
        Assert.Equal(new[] { 25m, 15m }, result.Below.PlatesPerSide);
        Assert.Equal(new[] { 25m, 15m, 1.25m }, result.Above.PlatesPerSide); // exemplo de docs/recursos-avancados.md
        Assert.Equal(100m, result.Best!.Total);
        Assert.Equal(60m, PlateCalculator.Nearest(63m, 20m, [10m]));
        Assert.Equal(80m, PlateCalculator.Nearest(72m, 20m, [10m]));
    }

    [Fact]
    public void Loads_at_or_below_the_bar()
    {
        var equal = PlateCalculator.Calculate(20m, 20m, PlateInventory.DefaultKg);
        Assert.True(equal.Exact!.IsBarOnly);

        var below = PlateCalculator.Calculate(15m, 20m, PlateInventory.DefaultKg);
        Assert.True(below.IsBelowBar);
        Assert.True(below.Best!.IsBarOnly);

        var noPlates = PlateCalculator.Calculate(50m, 20m, []);
        Assert.True(noPlates.Best!.IsBarOnly);
    }

    [Fact]
    public void Pounds_work_the_same_way()
    {
        var result = PlateCalculator.Calculate(225m, 45m, PlateInventory.DefaultLb);

        Assert.Equal(new[] { 45m, 45m }, result.Exact!.PlatesPerSide);
        Assert.Equal("2 × 45 lb", LoadingText.Plates(result.Exact.PlatesPerSide, WeightUnit.Lb));
    }

    [Fact]
    public void Out_of_range_values_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlateCalculator.Calculate(PlateCalculator.MaxTarget + 1, 20m, PlateInventory.DefaultKg));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlateCalculator.Calculate(100m, -1m, PlateInventory.DefaultKg));
    }

    [Fact]
    public void Inventory_parses_formats_and_validates()
    {
        Assert.Equal(new[] { 25m, 10m, 1.25m }, PlateInventory.Parse("10;25; 1.25;10"));
        Assert.Equal("25;10;1.25", PlateInventory.Format([10m, 25m, 1.25m]));
        Assert.Null(PlateInventory.Parse("0.05"));
        Assert.Null(PlateInventory.Parse("101"));
        Assert.Null(PlateInventory.Parse("10,5"));
        Assert.Null(PlateInventory.Parse(string.Join(';', Enumerable.Range(1, 16))));
        Assert.True(PlateInventory.IsValidBar(0m));
        Assert.False(PlateInventory.IsValidBar(100.5m));
    }
}

public class LoadingSettingsTests
{
    [Fact]
    public void Defaults_follow_the_weight_unit()
    {
        var kg = LoadingSettings.From(new ProfileSettings { WeightUnit = WeightUnit.Kg });
        Assert.Equal(20m, kg.BarWeight);
        Assert.Equal(PlateInventory.DefaultKg, kg.Plates);
        Assert.Equal(WarmupScheme.DefaultSteps, kg.WarmupSteps);
        Assert.Null(kg.WarmupRestSeconds);

        var lb = LoadingSettings.From(new ProfileSettings { WeightUnit = WeightUnit.Lb });
        Assert.Equal(45m, lb.BarWeight);
        Assert.Equal(PlateInventory.DefaultLb, lb.Plates);
    }

    [Fact]
    public void Defaults_are_stored_as_null_and_custom_values_in_kg()
    {
        var settings = new ProfileSettings { WeightUnit = WeightUnit.Kg };
        var custom = LoadingSettings.From(settings) with
        {
            BarWeight = 15m,
            WarmupSteps = [new WarmupStep(50, 5), new WarmupStep(75, 3)],
            WarmupRestSeconds = 60
        };

        custom.ApplyTo(settings);

        Assert.Equal(15m, settings.BarWeightKg);
        Assert.Null(settings.AvailablePlatesKg);
        Assert.Equal("50:5;75:3", settings.WarmupScheme);
        Assert.Equal(60, settings.WarmupRestSeconds);
        Assert.Empty(settings.InvalidLoadingTools());

        (LoadingSettings.From(settings) with { BarWeight = 20m, WarmupSteps = WarmupScheme.DefaultSteps, WarmupRestSeconds = null })
            .ApplyTo(settings);
        Assert.Null(settings.BarWeightKg);
        Assert.Null(settings.WarmupScheme);
        Assert.Null(settings.WarmupRestSeconds);
    }

    [Fact]
    public void Pound_plates_survive_the_round_trip_through_kilos()
    {
        var settings = new ProfileSettings { WeightUnit = WeightUnit.Lb };
        (LoadingSettings.From(settings) with { BarWeight = 35m, Plates = [45m, 25m, 10m, 5m, 2.5m] }).ApplyTo(settings);

        Assert.NotNull(settings.BarWeightKg);
        Assert.NotNull(settings.AvailablePlatesKg);
        var back = LoadingSettings.From(settings);
        Assert.Equal(35m, back.BarWeight);
        Assert.Equal(new[] { 45m, 25m, 10m, 5m, 2.5m }, back.Plates);
        Assert.Empty(settings.InvalidLoadingTools());
    }

    [Fact]
    public void Warmup_uses_the_bar_or_the_increment()
    {
        var settings = LoadingSettings.From(new ProfileSettings { WeightUnit = WeightUnit.Kg, WeightIncrementKg = 2.5m });

        Assert.Equal(new[] { 40m, 60m, 80m }, settings.Warmup(100m, withBar: true).Select(w => w.Weight));
        // Halteres de 24 kg: 9,6 → 10; 14,4 → 15; 19,2 → 20.
        Assert.Equal(new[] { 10m, 15m, 20m }, settings.Warmup(24m, withBar: false).Select(w => w.Weight));
    }

    [Fact]
    public void Invalid_tools_configuration_is_reported()
    {
        var settings = new ProfileSettings
        {
            BarWeightKg = 150m,
            AvailablePlatesKg = "0.01",
            WarmupScheme = "80:3;40:8",
            WarmupRestSeconds = 2000
        };

        Assert.Equal(4, settings.InvalidLoadingTools().Count());
    }
}

public class CyclePlannerTests
{
    private static readonly DateOnly Start = new(2026, 1, 5);

    private static TrainingCycle Cycle(DateOnly? endedOn = null, params (CyclePhaseKind Kind, int Weeks)[] phases)
    {
        var cycle = new TrainingCycle { Name = "Ciclo", StartDate = Start, EndedOn = endedOn };
        cycle.Phases.AddRange(phases.Select((p, i) => new TrainingCyclePhase { CycleId = cycle.Id, SortOrder = i, Kind = p.Kind, Weeks = p.Weeks }));
        return cycle;
    }

    private static TrainingCycle Twelve(DateOnly? endedOn = null) => Cycle(endedOn,
        (CyclePhaseKind.Adaptation, 2), (CyclePhaseKind.Hypertrophy, 6), (CyclePhaseKind.Strength, 3), (CyclePhaseKind.Deload, 1));

    [Fact]
    public void Phases_follow_each_other_in_whole_weeks()
    {
        var cycle = Twelve();
        var windows = CyclePlanner.Schedule(cycle.StartDate, cycle.Phases);

        Assert.Equal(12, cycle.TotalWeeks);
        Assert.Equal(new DateOnly(2026, 3, 29), cycle.PlannedEnd);
        Assert.Equal(new DateOnly(2026, 1, 18), windows[0].End);
        Assert.Equal(new DateOnly(2026, 1, 19), windows[1].Start);
        Assert.Equal(3, windows[1].FirstWeek);
        Assert.Equal(new DateOnly(2026, 3, 23), windows[3].Start);
        Assert.Equal(cycle.PlannedEnd, windows[3].End);
    }

    [Fact]
    public void Schedule_uses_the_sort_order()
    {
        var cycle = Cycle(null, (CyclePhaseKind.Strength, 2), (CyclePhaseKind.Adaptation, 1));
        cycle.Phases[0].SortOrder = 1;
        cycle.Phases[1].SortOrder = 0;

        var windows = CyclePlanner.Schedule(cycle.StartDate, cycle.Phases);

        Assert.Equal(CyclePhaseKind.Adaptation, windows[0].Kind);
        Assert.Equal(Start, windows[0].Start);
        Assert.Equal(CyclePhaseKind.Strength, windows[1].Kind);
    }

    [Fact]
    public void Position_tells_the_week_and_the_phase()
    {
        var cycle = Twelve();

        var position = CyclePlanner.PositionOn(cycle, new DateOnly(2026, 1, 20));
        Assert.Equal(new CyclePosition(3, 12, 1, CyclePhaseKind.Hypertrophy, 1, 6), position);
        Assert.Equal("Semana 3 de 12 · Hipertrofia (semana 1 de 6)", CycleText.Position(position!));

        Assert.Equal(12, CyclePlanner.PositionOn(cycle, cycle.PlannedEnd)!.Week);
        Assert.Null(CyclePlanner.PositionOn(cycle, Start.AddDays(-1)));
        Assert.Null(CyclePlanner.PositionOn(cycle, cycle.PlannedEnd.AddDays(1)));
    }

    [Fact]
    public void Status_follows_the_dates_and_the_early_end()
    {
        var cycle = Twelve();
        Assert.Equal(CycleStatus.Planned, CyclePlanner.StatusOn(cycle, Start.AddDays(-1)));
        Assert.Equal(CycleStatus.Active, CyclePlanner.StatusOn(cycle, Start));
        Assert.Equal(CycleStatus.Active, CyclePlanner.StatusOn(cycle, cycle.PlannedEnd));
        Assert.Equal(CycleStatus.Completed, CyclePlanner.StatusOn(cycle, cycle.PlannedEnd.AddDays(1)));

        var ended = Twelve(new DateOnly(2026, 2, 1));
        Assert.Equal(CycleStatus.Active, CyclePlanner.StatusOn(ended, new DateOnly(2026, 1, 31)));
        Assert.Equal(CycleStatus.EndedEarly, CyclePlanner.StatusOn(ended, new DateOnly(2026, 2, 1)));
        Assert.Equal(new DateOnly(2026, 2, 1), ended.EffectiveEnd);
        Assert.Null(CyclePlanner.PositionOn(ended, new DateOnly(2026, 2, 2)));

        // Encerrado no último dia ou depois: conta como concluído.
        var late = Twelve(new DateOnly(2026, 4, 10));
        Assert.Equal(CycleStatus.Completed, CyclePlanner.StatusOn(late, new DateOnly(2026, 4, 10)));
        Assert.Equal(late.PlannedEnd, late.EffectiveEnd);
    }

    [Fact]
    public void Weeks_list_the_calendar_with_the_phase_of_each_week()
    {
        var weeks = CyclePlanner.Weeks(Twelve());

        Assert.Equal(12, weeks.Count);
        Assert.Equal(Enumerable.Range(1, 12), weeks.Select(w => w.Number));
        Assert.Equal(new CycleWeek(3, new DateOnly(2026, 1, 19), new DateOnly(2026, 1, 25), 1, CyclePhaseKind.Hypertrophy, 1), weeks[2]);
        Assert.Equal(CyclePhaseKind.Deload, weeks[^1].Kind);
        Assert.All(weeks.Zip(weeks.Skip(1)), p => Assert.Equal(p.First.End.AddDays(1), p.Second.Start));
    }

    [Fact]
    public void Overlap_includes_the_boundary_days()
    {
        Assert.True(CyclePlanner.Overlaps(Start, Start.AddDays(6), Start.AddDays(6), Start.AddDays(10)));
        Assert.False(CyclePlanner.Overlaps(Start, Start.AddDays(6), Start.AddDays(7), Start.AddDays(10)));
    }
}

public class GroupedTemplateTests
{
    private static WorkoutTemplateExercise Item(int order, int? group, int rest = 90, int sets = 3) => new()
    {
        ExerciseId = Guid.NewGuid(),
        SortOrder = order,
        PlannedSets = sets,
        RepsMin = 8,
        RepsMax = 12,
        RestSeconds = rest,
        GroupNumber = group
    };

    [Fact]
    public void Duration_counts_rest_once_per_round_in_a_group()
    {
        var solo = new WorkoutTemplateVersion { Exercises = [Item(0, null), Item(1, null)] };
        var grouped = new WorkoutTemplateVersion { Exercises = [Item(0, 1), Item(1, 1)] };

        // Soltos: 2 × (3 × 45 + 60 + 3 × 90) = 930 s; em grupo: 2 × (3 × 45 + 60) + 3 × 90 = 660 s.
        Assert.Equal(16, solo.EstimateDurationMinutes());
        Assert.Equal(11, grouped.EstimateDurationMinutes());
    }

    [Fact]
    public void Grouping_change_is_a_structural_change()
    {
        var current = new List<WorkoutTemplateExercise> { Item(0, null), Item(1, null) };
        var same = current.Select(e => new PlannedExerciseSpec(e.ExerciseId, e.PlannedSets, e.WarmupSets, e.RepsMin, e.RepsMax,
            e.DurationSeconds, e.SuggestedWeightKg, e.RestSeconds, e.Notes)).ToList();

        Assert.False(TemplateVersioningPolicy.HasStructuralChanges(current, same));
        Assert.True(TemplateVersioningPolicy.HasStructuralChanges(current, same.Select(s => s with { GroupNumber = 1 }).ToList()));
        // Número diferente que normaliza igual não é mudança.
        current.ForEach(e => e.GroupNumber = 7);
        Assert.False(TemplateVersioningPolicy.HasStructuralChanges(current, same.Select(s => s with { GroupNumber = 1 }).ToList()));
    }

    [Fact]
    public void Group_labels_describe_codes_kinds_and_positions()
    {
        var labels = GroupText.Describe([1, 1, null, 2, 2, 2], [MuscleGroupIds.Triceps, MuscleGroupIds.Triceps, MuscleGroupIds.Chest,
            MuscleGroupIds.Quadriceps, MuscleGroupIds.Hamstrings, MuscleGroupIds.Glutes]);

        Assert.Equal("A1", labels[0]!.Code);
        Assert.Equal("Bi-set A", labels[0]!.Title);
        Assert.True(labels[1]!.IsLast);
        Assert.Null(labels[2]);
        Assert.Equal("B3", labels[5]!.Code);
        Assert.Equal(ExerciseGroupKind.Circuit, labels[5]!.Kind);
        Assert.Equal("Sem descanso: siga para A2", GroupText.NoRest(labels[1]!.Code));
    }
}
