using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.UnitTests;

/// <summary>
/// GymTrack 2.0, fase 7: cartões configuráveis do Início. O padrão reproduz a tela inicial de antes; o que está gravado é
/// lido com tolerância (chaves desconhecidas ignoradas) e o backup só aceita valores válidos.
/// </summary>
public class DashboardLayoutTests
{
    [Fact]
    public void Default_layout_is_the_home_screen_from_before_configurable_cards()
    {
        var layout = DashboardLayout.Default;

        Assert.Equal(
            [DashboardCard.NextWorkout, DashboardCard.Summary, DashboardCard.LastSession, DashboardCard.Frequency,
             DashboardCard.RecentRecords, DashboardCard.LoadTrends],
            layout.VisibleCards);
        Assert.Equal(DashboardLayout.AllCards.Count, layout.Cards.Count); // os novos existem, escondidos
        Assert.False(layout.IsVisible(DashboardCard.Steps));
        Assert.Equal(
            [DashboardIndicator.SessionsThisWeek, DashboardIndicator.SessionsThisMonth, DashboardIndicator.DurationThisMonth,
             DashboardIndicator.VolumeThisMonth],
            layout.Indicators);
        Assert.True(layout.IsDefault);
        Assert.Null(layout.CardsValue); // o padrão é gravado como nulo
        Assert.Null(layout.IndicatorsValue);
        Assert.True(DashboardLayout.Parse(null, null).IsDefault);
        Assert.True(DashboardLayout.Parse("", " ").IsDefault);
    }

    [Fact]
    public void Changes_round_trip_through_the_stored_text()
    {
        var layout = DashboardLayout.Default
            .WithVisibility(DashboardCard.Steps, true)
            .WithVisibility(DashboardCard.LoadTrends, false)
            .Move(DashboardCard.Steps, -1)
            .WithIndicator(DashboardIndicator.WaterToday, true)
            .MoveIndicator(DashboardIndicator.WaterToday, -1);

        Assert.False(layout.IsDefault);
        var parsed = DashboardLayout.Parse(layout.CardsValue, layout.IndicatorsValue);
        Assert.True(parsed.SameAs(layout));
        Assert.Equal(DashboardCard.Steps, parsed.Cards[6].Card); // subiu uma posição, acima de Evolução de cargas
        Assert.False(parsed.IsVisible(DashboardCard.LoadTrends));
        Assert.Equal(
            [DashboardIndicator.SessionsThisWeek, DashboardIndicator.SessionsThisMonth, DashboardIndicator.DurationThisMonth,
             DashboardIndicator.WaterToday, DashboardIndicator.VolumeThisMonth],
            parsed.Indicators);
        Assert.True(DashboardLayout.IsValid(layout.CardsValue, layout.IndicatorsValue));

        // Desfazer tudo volta ao padrão (gravado como nulo).
        var back = parsed.WithVisibility(DashboardCard.Steps, false).Move(DashboardCard.Steps, 1)
            .WithVisibility(DashboardCard.LoadTrends, true).WithIndicator(DashboardIndicator.WaterToday, false);
        Assert.True(back.IsDefault);
        Assert.Null(back.CardsValue);
        Assert.Null(back.IndicatorsValue);
    }

    [Fact]
    public void Moving_past_the_ends_changes_nothing()
    {
        var layout = DashboardLayout.Default;
        Assert.Same(layout, layout.Move(DashboardCard.NextWorkout, -1));
        Assert.Same(layout, layout.Move(layout.Cards[^1].Card, 1));
        Assert.Same(layout, layout.MoveIndicator(DashboardIndicator.SessionsThisWeek, -1));
        Assert.Same(layout, layout.MoveIndicator(DashboardIndicator.StepsToday, 1)); // não escolhido
    }

    [Fact]
    public void Summary_keeps_from_one_to_six_indicators()
    {
        var layout = DashboardLayout.Default
            .WithIndicator(DashboardIndicator.StepsToday, true)
            .WithIndicator(DashboardIndicator.WaterToday, true);
        Assert.Equal(6, layout.Indicators.Count);
        var seventh = Assert.Throws<DomainException>(() => layout.WithIndicator(DashboardIndicator.CurrentWeight, true));
        Assert.Equal("Escolha até 6 indicadores para o resumo.", seventh.Message);
        Assert.Same(layout, layout.WithIndicator(DashboardIndicator.StepsToday, true)); // já escolhido

        var single = DashboardLayout.Default
            .WithIndicator(DashboardIndicator.SessionsThisWeek, false)
            .WithIndicator(DashboardIndicator.SessionsThisMonth, false)
            .WithIndicator(DashboardIndicator.DurationThisMonth, false);
        Assert.Equal([DashboardIndicator.VolumeThisMonth], single.Indicators);
        var last = Assert.Throws<DomainException>(() => single.WithIndicator(DashboardIndicator.VolumeThisMonth, false));
        Assert.Contains("pelo menos um indicador", last.Message);
    }

    [Fact]
    public void Stored_text_is_read_leniently_and_validated_strictly()
    {
        // Leitura: chave desconhecida (de uma versão futura) e repetida ficam de fora; cartões que faltam entram escondidos.
        var parsed = DashboardLayout.Parse("water;futuro;-summary;water", "steps;steps;futuro");
        Assert.Equal(DashboardCard.Water, parsed.Cards[0].Card);
        Assert.True(parsed.Cards[0].IsVisible);
        Assert.Equal(DashboardCard.Summary, parsed.Cards[1].Card);
        Assert.False(parsed.Cards[1].IsVisible);
        Assert.Equal(DashboardLayout.AllCards.Count, parsed.Cards.Count);
        Assert.Equal([DashboardCard.Water], parsed.VisibleCards);
        Assert.Equal([DashboardIndicator.StepsToday], parsed.Indicators);
        Assert.Equal(6, DashboardLayout.Parse(null, "steps;water;weight;calories;protein;streak;total-time").Indicators.Count);

        // Backup: só o que o app grava.
        Assert.True(DashboardLayout.IsValid(null, null));
        Assert.True(DashboardLayout.IsValid("water;-summary", "steps"));
        Assert.False(DashboardLayout.IsValid("water;futuro", null));
        Assert.False(DashboardLayout.IsValid("water;-water", null));
        Assert.False(DashboardLayout.IsValid(";", null));
        Assert.False(DashboardLayout.IsValid(new string('a', DashboardLayout.CardsMaxLength + 1), null));
        Assert.False(DashboardLayout.IsValid(null, ""));
        Assert.False(DashboardLayout.IsValid(null, "steps;steps"));
        Assert.False(DashboardLayout.IsValid(null, "steps;water;weight;calories;protein;streak;total-time"));
    }

    [Fact]
    public void Every_card_and_indicator_has_a_key_and_a_name()
    {
        foreach (var card in DashboardLayout.AllCards)
        {
            Assert.False(string.IsNullOrWhiteSpace(DashboardLayout.Key(card)));
            Assert.NotEqual(card.ToString(), HomeText.CardName(card));
            Assert.False(string.IsNullOrWhiteSpace(HomeText.CardDescription(card)));
        }
        foreach (var indicator in DashboardLayout.AllIndicators)
        {
            Assert.False(string.IsNullOrWhiteSpace(DashboardLayout.Key(indicator)));
            Assert.NotEqual(indicator.ToString(), HomeText.IndicatorName(indicator));
        }
        Assert.Equal(DashboardLayout.AllCards.Count, DashboardLayout.AllCards.Select(DashboardLayout.Key).Distinct().Count());
        Assert.Equal(DashboardLayout.AllIndicators.Count, DashboardLayout.AllIndicators.Select(DashboardLayout.Key).Distinct().Count());
    }
}

/// <summary>Textos dos cartões novos: estimativas identificadas e "—" no lugar do que não foi registrado.</summary>
public class HomeTextTests
{
    private static readonly DateOnly Today = new(2026, 12, 22);

    private static HomeData Home(HomeCards cards) =>
        new(new DashboardData(true, null, null, null, null, 2, 5, 3600 * 4, 3600 * 20, 12345m, 3, [], [], []),
            DashboardLayout.Default, cards);

    [Fact]
    public void Indicators_without_records_show_a_dash_not_zero()
    {
        var empty = Home(new HomeCards(
            Steps: new StepsToday(null, 8000, new DailyMetricSummary(DailyMetric.Steps, 0, null, 0, null, 0)),
            Nutrition: new FoodDay(Today, [], NutritionTotals.Empty, new DailyGoals()),
            Water: new HydrationDay(Today, [], 0, 2000),
            Weight: new WeightSnapshot(null, null, null)));

        Assert.Equal("—", HomeText.IndicatorValue(DashboardIndicator.StepsToday, empty, WeightUnit.Kg));
        Assert.Equal("—", HomeText.IndicatorValue(DashboardIndicator.CaloriesToday, empty, WeightUnit.Kg));
        Assert.Equal("—", HomeText.IndicatorValue(DashboardIndicator.ProteinToday, empty, WeightUnit.Kg));
        Assert.Equal("—", HomeText.IndicatorValue(DashboardIndicator.WaterToday, empty, WeightUnit.Kg));
        Assert.Equal("—", HomeText.IndicatorValue(DashboardIndicator.CurrentWeight, empty, WeightUnit.Kg));
        Assert.Equal("—", HomeText.IndicatorValue(DashboardIndicator.EnergyBalanceToday, empty, WeightUnit.Kg)); // não calculado
        Assert.Equal("—", HomeText.WaterValue(empty.Cards.Water!));
        Assert.Equal("Nenhum registro hoje · meta de 2 L", HomeText.WaterDetail(empty.Cards.Water!));
        Assert.Equal("—", HomeText.StepsValue(empty.Cards.Steps!));
        Assert.Equal("Meta: 8.000 passos", HomeText.StepsGoal(empty.Cards.Steps!));
        Assert.Equal("Sem passos registrados nos últimos 7 dias", HomeText.StepsWeek(empty.Cards.Steps!));

        // Os de treino continuam numéricos, como antes.
        Assert.Equal("2", HomeText.IndicatorValue(DashboardIndicator.SessionsThisWeek, empty, WeightUnit.Kg));
        Assert.Equal("4h 00min", HomeText.IndicatorValue(DashboardIndicator.DurationThisMonth, empty, WeightUnit.Kg));
        Assert.Equal("3 semanas", HomeText.IndicatorValue(DashboardIndicator.WeeklyStreak, empty, WeightUnit.Kg));
    }

    [Fact]
    public void Steps_card_shows_the_goal_progress_and_the_source()
    {
        var today = new ResolvedDailyValue(Today, DailyMetric.Steps, 6000, DataSource.HealthConnect, "Samsung Health", 2);
        var steps = new StepsToday(today, 8000, new DailyMetricSummary(DailyMetric.Steps, 5, 7250, 36250, null, 2));

        Assert.Equal("6.000", HomeText.StepsValue(steps));
        Assert.Equal("75% da meta de 8.000 passos", HomeText.StepsGoal(steps));
        Assert.Equal(0.75, HomeText.StepsFraction(steps), 3);
        Assert.Equal("Média de 7 dias: 7.250 passos (5 dias com dados)", HomeText.StepsWeek(steps));
        Assert.Equal("Health Connect · Samsung Health", HomeText.StepsSource(steps));
        var reached = steps with { Today = today with { Value = 8000 } };
        Assert.Equal("Meta de 8.000 passos atingida", HomeText.StepsGoal(reached));
        Assert.Equal("Sem meta de passos definida", HomeText.StepsGoal(steps with { Goal = null }));
    }

    [Fact]
    public void Today_workout_headline_follows_the_program_schedule()
    {
        var a = new TemplateOverview(Guid.NewGuid(), "Treino A", 5, 50, [1], WeekDays.Monday);
        TodayWorkout Today(bool program = true, bool schedule = true, TemplateOverview[]? scheduled = null,
            TemplateOverview? next = null, DayOfWeek? nextDay = null) =>
            new(program, [], scheduled ?? [], schedule, next, nextDay, null);

        Assert.Equal("Marcado para hoje: Treino A", HomeText.TodayHeadline(Today(scheduled: [a])));
        Assert.Equal("Marcadas para hoje: 2 fichas", HomeText.TodayHeadline(Today(scheduled: [a, a with { Name = "Treino B" }])));
        Assert.Equal("Dia de descanso no programa. Próximo: Treino A (segunda-feira).",
            HomeText.TodayHeadline(Today(next: a, nextDay: DayOfWeek.Monday)));
        Assert.StartsWith("As fichas do programa ativo não têm dias", HomeText.TodayHeadline(Today(schedule: false)));
        Assert.StartsWith("Nenhum programa ativo", HomeText.TodayHeadline(Today(program: false, schedule: false)));
    }
}

/// <summary>GymTrack 2.0, fase 7: lembretes locais opcionais, moderados e que somem quando a tarefa do dia já foi feita.</summary>
public class ReminderRulesTests
{
    // Terça-feira, 22/12/2026, 10h.
    private static readonly DateTime Now = new(2026, 12, 22, 10, 0, 0);

    private static Reminder On(Reminder reminder)
    {
        reminder.IsEnabled = true;
        return reminder;
    }

    [Fact]
    public void Defaults_are_valid_and_start_switched_off()
    {
        foreach (var kind in Enum.GetValues<ReminderKind>())
        {
            var reminder = ReminderRules.CreateDefault(kind, kind == ReminderKind.Meal ? MealType.Lunch : null);
            Assert.False(reminder.IsEnabled);
            Assert.True(ReminderRules.IsValid(reminder), $"{kind}: {string.Join(" ", ReminderRules.Validate(reminder))}");
        }
        Assert.All(ReminderRules.Meals, meal => Assert.True(ReminderRules.IsValid(ReminderRules.CreateDefault(ReminderKind.Meal, meal))));
        Assert.Equal([540, 720, 900, 1080, 1260], ReminderRules.TimesOfDay(ReminderRules.CreateDefault(ReminderKind.Water)));
    }

    [Fact]
    public void Invalid_reminders_are_explained()
    {
        static string Error(Reminder r) => Assert.Single(ReminderRules.Validate(r));

        var workout = ReminderRules.CreateDefault(ReminderKind.Workout);
        workout.TimeMinutes = 24 * 60;
        Assert.Equal("Escolha um horário válido.", Error(workout));
        workout.TimeMinutes = 60;
        workout.Days = WeekDays.None;
        Assert.Equal("Escolha pelo menos um dia da semana.", Error(workout));
        workout.Days = WeekDays.Monday;
        workout.IntervalMinutes = 120;
        Assert.Equal("Só o lembrete de água tem intervalo.", Error(workout));

        var summary = ReminderRules.CreateDefault(ReminderKind.WeeklySummary);
        summary.Days = WeekDays.Sunday | WeekDays.Monday;
        Assert.Equal("O resumo semanal é enviado em um único dia da semana.", Error(summary));

        var meal = ReminderRules.CreateDefault(ReminderKind.Meal);
        meal.Meal = null;
        Assert.Equal("Escolha a refeição do lembrete.", Error(meal));
        var weight = ReminderRules.CreateDefault(ReminderKind.Weight);
        weight.Meal = MealType.Lunch;
        Assert.Equal("Só o lembrete de alimentação tem refeição.", Error(weight));

        var water = ReminderRules.CreateDefault(ReminderKind.Water);
        water.IntervalMinutes = 60;
        Assert.Equal("Intervalo da água: de 2 a 4 horas.", Error(water));
        water.IntervalMinutes = 120;
        water.EndTimeMinutes = water.TimeMinutes - 1;
        Assert.Equal("O último lembrete de água precisa ser no mesmo horário ou depois do primeiro.", Error(water));
        water.TimeMinutes = 5 * 60;
        water.EndTimeMinutes = 21 * 60;
        Assert.Equal("Os lembretes de água ficam entre 6h e 22h.", Error(water));
        water.TimeMinutes = 6 * 60;
        water.EndTimeMinutes = 22 * 60; // 6h, 8h … 22h = 9 por dia
        Assert.StartsWith("No máximo 8 lembretes de água por dia", Error(water));
        water.EndTimeMinutes = 20 * 60; // 8 por dia
        Assert.True(ReminderRules.IsValid(water));
        Assert.Equal(8, ReminderRules.TimesOfDay(water).Count);
    }

    [Fact]
    public void Plan_covers_the_next_seven_days_on_the_chosen_days_only()
    {
        var workout = On(ReminderRules.CreateDefault(ReminderKind.Workout)); // 18h, segunda a sexta
        var off = ReminderRules.CreateDefault(ReminderKind.Weight); // desligado

        var plan = ReminderPlanner.Plan([workout, off], ReminderFacts.None, Now);

        Assert.All(plan, o => Assert.Equal(ReminderKind.Workout, o.Kind));
        Assert.Equal(
            [new DateTime(2026, 12, 22, 18, 0, 0), new DateTime(2026, 12, 23, 18, 0, 0), new DateTime(2026, 12, 24, 18, 0, 0),
             new DateTime(2026, 12, 25, 18, 0, 0), new DateTime(2026, 12, 28, 18, 0, 0)],
            plan.Select(o => o.At));
        // Horário de hoje que já passou não entra.
        Assert.DoesNotContain(ReminderPlanner.Plan([workout], ReminderFacts.None, Now.Date.AddHours(19)), o => o.At.Date == Now.Date);
    }

    [Fact]
    public void What_was_already_done_today_removes_only_today()
    {
        var workout = On(ReminderRules.CreateDefault(ReminderKind.Workout));
        var water = On(ReminderRules.CreateDefault(ReminderKind.Water));
        var weight = On(ReminderRules.CreateDefault(ReminderKind.Weight));
        weight.Days = ReminderRules.AllDays;
        var lunch = On(ReminderRules.CreateDefault(ReminderKind.Meal, MealType.Lunch));
        var summary = On(ReminderRules.CreateDefault(ReminderKind.WeeklySummary));
        summary.Days = WeekDays.Tuesday;
        summary.TimeMinutes = 20 * 60;
        Reminder[] all = [workout, water, weight, lunch, summary];

        var done = new ReminderFacts(WorkoutDoneToday: true, HasActiveSession: false, WaterTodayMl: 2000, WaterGoalMl: 2000,
            WeightLoggedToday: true, MealsLoggedToday: new HashSet<MealType> { MealType.Lunch });
        var today = ReminderPlanner.Plan(all, done, Now).Where(o => o.At.Date == Now.Date).ToList();
        Assert.Equal([ReminderKind.WeeklySummary], today.Select(o => o.Kind)); // o resumo semanal não depende de registro

        var tomorrow = ReminderPlanner.Plan(all, done, Now).Where(o => o.At.Date == Now.Date.AddDays(1)).Select(o => o.Kind).Distinct();
        Assert.Equal([ReminderKind.Workout, ReminderKind.Water, ReminderKind.Weight, ReminderKind.Meal], tomorrow.Order());

        // Treino em andamento também conta; água abaixo da meta (ou sem meta) mantém os lembretes.
        var active = ReminderFacts.None with { HasActiveSession = true, WaterTodayMl = 1500, WaterGoalMl = 2000 };
        var plan = ReminderPlanner.Plan([workout, water], active, Now).Where(o => o.At.Date == Now.Date).ToList();
        Assert.DoesNotContain(plan, o => o.Kind == ReminderKind.Workout);
        Assert.Equal(4, plan.Count(o => o.Kind == ReminderKind.Water)); // 12h, 15h, 18h e 21h
        Assert.False(ReminderPlanner.IsDoneToday(water, ReminderFacts.None with { WaterTodayMl = 5000 }));
    }

    [Fact]
    public void Limit_keeps_the_most_important_reminders()
    {
        var water = On(ReminderRules.CreateDefault(ReminderKind.Water));
        water.TimeMinutes = 6 * 60;
        water.EndTimeMinutes = 20 * 60;
        water.IntervalMinutes = 120; // 8 por dia
        var summary = On(ReminderRules.CreateDefault(ReminderKind.WeeklySummary));
        var workout = On(ReminderRules.CreateDefault(ReminderKind.Workout));
        var plan = ReminderPlanner.Plan([water, summary, workout], ReminderFacts.None, Now);
        Assert.True(plan.Count > ReminderPlanner.MaxScheduled);

        var limited = ReminderPlanner.Limit(plan, o => o, ReminderPlanner.MaxScheduled);

        Assert.Equal(ReminderPlanner.MaxScheduled, limited.Count);
        Assert.Contains(limited, o => o.Kind == ReminderKind.WeeklySummary);
        Assert.Equal(plan.Count(o => o.Kind == ReminderKind.Workout), limited.Count(o => o.Kind == ReminderKind.Workout));
        Assert.Equal(limited.OrderBy(o => o.At), limited); // em ordem de horário
        // A água que sobra é a mais próxima.
        var keptWater = limited.Where(o => o.Kind == ReminderKind.Water).Max(o => o.At);
        Assert.All(plan.Where(o => o.Kind == ReminderKind.Water && o.At < keptWater), o => Assert.Contains(o, limited));
    }
}

public class ReminderTextTests
{
    [Fact]
    public void Days_and_summaries_read_naturally()
    {
        Assert.Equal("todos os dias", ReminderText.DaysName(ReminderRules.AllDays));
        Assert.Equal("de segunda a sexta", ReminderText.DaysName(ReminderRules.Weekdays));
        Assert.Equal("sábado e domingo", ReminderText.DaysName(WeekDays.Saturday | WeekDays.Sunday));
        Assert.Equal("segunda, quarta e sexta", ReminderText.DaysName(WeekDays.Monday | WeekDays.Wednesday | WeekDays.Friday));
        Assert.Equal("domingo", ReminderText.DaysName(WeekDays.Sunday));
        Assert.Equal("Desligado", ReminderText.Summary(ReminderKind.Workout, false, 18 * 60, WeekDays.Monday, null, null));
        Assert.Equal("Ligado: segunda, às 07:30", ReminderText.Summary(ReminderKind.Weight, true, 7 * 60 + 30, WeekDays.Monday, null, null));
        Assert.Equal("Ligado: todos os dias, das 09:00 às 21:00, a cada 3 horas",
            ReminderText.Summary(ReminderKind.Water, true, 9 * 60, ReminderRules.AllDays, 180, 21 * 60));
    }

    [Fact]
    public void Notifications_name_the_meal_and_cite_the_water_goal_only_when_there_is_one()
    {
        Assert.Equal(("Almoço", "Registre o almoço no diário alimentar."), ReminderText.Notification(ReminderKind.Meal, MealType.Lunch, null));
        Assert.Equal("Registre a ceia no diário alimentar.", ReminderText.Notification(ReminderKind.Meal, MealType.Supper, null).Body);
        Assert.Equal("Registre a água para acompanhar a meta de 2,5 L.", ReminderText.Notification(ReminderKind.Water, null, 2500).Body);
        Assert.Equal("Beba água e registre para acompanhar o dia.", ReminderText.Notification(ReminderKind.Water, null, null).Body);
        Assert.Equal("Ana: Hora do treino", ReminderText.WithProfile("Hora do treino", "  Ana Maria Silva "));
        Assert.All(ReminderService.Offered, o => Assert.False(string.IsNullOrWhiteSpace(ReminderText.Description(o.Kind, o.Meal))));
    }

    [Fact]
    public void Protected_profiles_get_a_generic_text_and_several_profiles_a_first_name()
    {
        var occurrence = new ReminderOccurrence(ReminderKind.Weight, null, new DateTime(2026, 12, 7, 7, 30, 0));
        var settings = new ProfileSettings();
        var ana = new Profile { Name = "Ana Lima" };
        Assert.Equal(("Registro de peso", "Hora de se pesar e registrar o peso."), ReminderService.Texts(ana, false, occurrence, settings));
        Assert.Equal("Ana: Registro de peso", ReminderService.Texts(ana, true, occurrence, settings).Title);
        var locked = new Profile { Name = "Bia", PinHash = "hash" };
        Assert.Equal((ReminderText.ProtectedTitle, ReminderText.ProtectedBody), ReminderService.Texts(locked, true, occurrence, settings));
        Assert.Equal((ReminderText.ProtectedTitle, ReminderText.ProtectedBody), ReminderService.Texts(locked, false, occurrence, settings));
    }

    [Fact]
    public void Tap_data_round_trips_and_other_notifications_are_ignored()
    {
        var link = new ReminderLink(Guid.NewGuid(), ReminderKind.Meal, MealType.Dinner, new DateOnly(2026, 12, 6));
        var values = link.ToValues().ToDictionary(v => v.Key, v => v.Value);
        Assert.Equal(link, ReminderLink.Parse(k => values.GetValueOrDefault(k)));
        var summary = link with { Kind = ReminderKind.WeeklySummary, Meal = null };
        var summaryValues = summary.ToValues().ToDictionary(v => v.Key, v => v.Value);
        Assert.Equal(summary, ReminderLink.Parse(k => summaryValues.GetValueOrDefault(k)));

        Assert.Null(ReminderLink.Parse(_ => null)); // abertura normal ou aviso do cronômetro
        values[ReminderLink.KindKey] = "99";
        Assert.Null(ReminderLink.Parse(k => values.GetValueOrDefault(k)));
    }

    [Fact]
    public void Weekly_summary_opens_the_week_that_ends_on_its_day_or_the_one_that_just_ended()
    {
        var sunday = new DateOnly(2026, 12, 6);
        Assert.Equal(sunday, ReminderService.SummaryDay(sunday, DayOfWeek.Monday));
        Assert.Equal(sunday.AddDays(-1), ReminderService.SummaryDay(sunday, DayOfWeek.Sunday));
        Assert.Equal(sunday, ReminderService.SummaryDay(sunday.AddDays(1), DayOfWeek.Monday));
    }
}
