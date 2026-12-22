using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Infrastructure.Backup;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.IntegrationTests;

/// <summary>
/// GymTrack 2.0, fase 7: Início configurável e os dados dos lembretes com o SQLite real.
/// FakeClock: hoje é sábado, 05/12/2026, 12:00 no horário local (UTC−3).
/// </summary>
public class HomeTests
{
    private static readonly DashboardCard[] NewCards =
    [
        DashboardCard.TodayWorkout, DashboardCard.Steps, DashboardCard.CaloriesConsumed, DashboardCard.ActiveCalories,
        DashboardCard.EnergyBalance, DashboardCard.Water, DashboardCard.CurrentWeight, DashboardCard.BodyEvolution,
        DashboardCard.MuscleRecovery
    ];

    private static async Task<Guid> ScheduledTemplateAsync(TestApp app, Guid programId, string name, WeekDays days)
    {
        var templates = app.Get<TemplateService>();
        var id = await templates.CreateAsync(programId, new TemplateInput(name, null, days));
        await templates.SaveExercisesAsync(id, [new PlannedExerciseSpec(await app.ExerciseIdAsync("supino-reto-barra"), 3, 0, 8, 12, null, 40, 90, null)]);
        return id;
    }

    /// <summary>Treino completo sem avançar o dia (o RunSessionAsync do TestApp pula dois dias).</summary>
    private static async Task FinishTodayAsync(TestApp app, Guid templateId)
    {
        var sessions = app.Get<SessionService>();
        var id = await sessions.StartFromTemplateAsync(templateId);
        foreach (var set in (await sessions.GetAsync(id))!.Exercises.SelectMany(e => e.Sets))
        {
            await sessions.UpdateSetAsync(new SetUpdate(set.Id, 10, 40, null, null, null, null, set.SetType, null));
            await sessions.SetCompletedAsync(set.Id, true);
        }
        app.Clock.Advance(TimeSpan.FromMinutes(50));
        await sessions.FinishAsync(id);
    }

    private static async Task AddReminderAsync(TestApp app, ReminderKind kind, MealType? meal = null, bool enabled = false)
    {
        await using var db = app.CreateProfileDb();
        var reminder = ReminderRules.CreateDefault(kind, meal);
        reminder.IsEnabled = enabled;
        db.Reminders.Add(reminder);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Default_home_keeps_the_training_cards_and_computes_nothing_for_hidden_cards()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, template) = await app.CreateProgramAsync("Programa", true, "A", "supino-reto-barra");
        await app.RunSessionAsync(template, 40);
        await app.Get<HydrationService>().AddAsync(app.Clock.Today, 300);
        var dashboard = app.Get<DashboardService>();

        var home = await dashboard.GetHomeAsync();

        Assert.True(home.Layout.IsDefault);
        Assert.Equal(new HomeCards(), home.Cards); // cartões escondidos não são calculados
        var before = await dashboard.GetAsync(); // a tela de antes continua com os mesmos dados
        Assert.Equal((before.HasAnyProgram, before.SessionsThisMonth, before.VolumeThisMonthKg, before.LastSession?.Id),
            (home.Training.HasAnyProgram, home.Training.SessionsThisMonth, home.Training.VolumeThisMonthKg, home.Training.LastSession?.Id));
        Assert.Equal(1, home.Training.SessionsThisMonth);
    }

    [Fact]
    public async Task Visible_cards_bring_today_data_and_leave_what_was_not_recorded_empty()
    {
        await using var app = await TestApp.CreateAsync();
        var today = app.Clock.Today;
        var dashboard = app.Get<DashboardService>();
        var layout = NewCards.Aggregate(DashboardLayout.Default, (l, card) => l.WithVisibility(card, true))
            .WithIndicator(DashboardIndicator.RecordsThisMonth, true);
        await dashboard.SaveLayoutAsync(layout);

        // Nada registrado: cada cartão sabe que não há dado (sem zeros inventados).
        var empty = await dashboard.GetHomeAsync();
        Assert.True(empty.Layout.SameAs(layout));
        var c = empty.Cards;
        Assert.False(c.Today!.HasActiveProgram);
        Assert.Null(c.Steps!.Today);
        Assert.Null(c.Steps.Goal);
        Assert.False(c.Nutrition!.HasEntries);
        Assert.Null(c.Energy!.ConsumedKcal);
        Assert.Null(c.Energy.BalanceKcal);
        Assert.Equal(ActiveEnergyMethod.NoData, c.Energy.Active.Method);
        Assert.Empty(c.Water!.Entries);
        Assert.Null(c.Weight!.Latest);
        Assert.Null(c.Body!.Weight.Current);
        Assert.Empty(c.Body.Measurements);
        Assert.False(c.Recovery!.HasHistory);
        Assert.Equal(0, c.RecordsThisMonth);

        // Registros de hoje.
        await app.Get<SettingsService>().UpdateGoalsAsync(new DailyGoals(Steps: 8000, CaloriesKcal: 2000, WaterMl: 2000));
        await app.Get<ActivityService>().SaveDayAsync(new ActivityDayInput(today, 6000, null, null, null, null));
        var rice = await app.Get<FoodService>().CreateAsync(new FoodInput("Arroz", FoodCategory.Cereals, null, FoodUnit.Gram, 100, 130, 2.5m, 28m, 0.2m, null));
        await app.Get<NutritionService>().AddEntryAsync(new FoodEntryInput(today, MealType.Lunch, rice, 200));
        await app.Get<HydrationService>().AddAsync(today, 500);
        await app.Get<BodyMeasurementService>().SaveEntryAsync(null, new BodyEntryInput(today, new TimeOnly(7, 0), 80m, null));
        var program = await app.Get<ProgramService>().CreateAsync(new ProgramInput("Programa", null, TrainingGoal.Hypertrophy, today, null, null), true);
        var saturday = await ScheduledTemplateAsync(app, program, "Treino A", WeekDays.Saturday);
        var monday = await ScheduledTemplateAsync(app, program, "Treino B", WeekDays.Monday);

        c = (await dashboard.GetHomeAsync()).Cards;
        Assert.Equal((6000m, DataSource.Manual, (int?)8000), (c.Steps!.Today!.Value, c.Steps.Today.Source, c.Steps.Goal));
        Assert.Equal(1, c.Steps.Week.DaysWithData);
        Assert.Equal(260m, c.Nutrition!.Totals.Energy.Amount);
        Assert.Equal(2000, c.Nutrition.Goals.CaloriesKcal);
        Assert.Equal(260m, c.Energy!.ConsumedKcal);
        Assert.Null(c.Energy.BalanceKcal); // sem altura, idade e sexo não há basal estimado: nada de saldo inventado
        Assert.Equal((500, (int?)2000), (c.Water!.TotalMl, c.Water.GoalMl));
        Assert.Equal(80m, c.Weight!.Latest!.WeightKg);
        Assert.Equal(80m, c.Body!.Weight.Current);
        Assert.True(c.Today!.HasActiveProgram);
        Assert.True(c.Today.ProgramHasSchedule);
        Assert.Equal([saturday], c.Today.ScheduledToday.Select(t => t.Id));
        Assert.Null(c.Today.NextScheduled);

        // Treino de hoje concluído: sai das fichas de hoje e aparece a próxima marcada.
        await FinishTodayAsync(app, saturday);
        c = (await dashboard.GetHomeAsync()).Cards;
        Assert.Equal(saturday, Assert.Single(c.Today!.CompletedToday).TemplateId);
        Assert.Empty(c.Today.ScheduledToday);
        Assert.Equal((monday, (DayOfWeek?)DayOfWeek.Monday), (c.Today.NextScheduled!.Id, c.Today.NextScheduledDay));
        Assert.True(c.Recovery!.HasHistory);
    }

    [Fact]
    public async Task Home_layout_belongs_to_the_profile_and_is_validated()
    {
        await using var app = await TestApp.CreateAsync();
        var a = app.ProfileId;
        var dashboard = app.Get<DashboardService>();
        var custom = DashboardLayout.Default.WithVisibility(DashboardCard.Water, true).Move(DashboardCard.Water, -1)
            .WithIndicator(DashboardIndicator.WaterToday, true);
        await dashboard.SaveLayoutAsync(custom);
        await Assert.ThrowsAsync<ValidationException>(() => app.Get<SettingsService>().UpdateAsync(s => s.DashboardCards = "futuro"));

        var b = await app.CreateProfileAsync("B"); // preferências copiadas, a tela inicial não
        await app.SwitchToAsync(b);
        Assert.True((await dashboard.GetLayoutAsync()).IsDefault);
        await dashboard.SaveLayoutAsync(DashboardLayout.Default.WithVisibility(DashboardCard.Summary, false));

        await app.SwitchToAsync(a);
        Assert.True((await dashboard.GetLayoutAsync()).SameAs(custom));
        Assert.True((await dashboard.GetHomeAsync()).Layout.IsVisible(DashboardCard.Summary));
    }

    [Fact]
    public async Task Layout_and_reminders_are_backed_up_restored_and_leave_with_the_profile()
    {
        await using var app = await TestApp.CreateAsync();
        var a = app.ProfileId;
        var dashboard = app.Get<DashboardService>();
        var layout = DashboardLayout.Default.WithVisibility(DashboardCard.Steps, true).WithIndicator(DashboardIndicator.StepsToday, true);
        await dashboard.SaveLayoutAsync(layout);
        await AddReminderAsync(app, ReminderKind.Workout, enabled: true);
        var b = await app.CreateProfileAsync("Convidado");
        await app.SwitchToAsync(b);
        await AddReminderAsync(app, ReminderKind.Meal, MealType.Lunch);
        await AddReminderAsync(app, ReminderKind.Water);

        var backup = app.Get<IBackupService>();
        var path = await backup.CreateBackupAsync(Path.Combine(app.Root, "export"));
        await dashboard.SaveLayoutAsync(DashboardLayout.Default.WithVisibility(DashboardCard.Water, true));
        await using (var db = app.CreateProfileDb())
        {
            db.Reminders.RemoveRange(await db.Reminders.ToListAsync());
            await db.SaveChangesAsync();
        }

        await backup.RestoreAsync(path);
        await using (var db = app.CreateAllProfilesDb())
        {
            var reminders = await db.Reminders.IgnoreQueryFilters().OrderBy(r => r.Kind).ToListAsync();
            Assert.Equal(
                [(a, ReminderKind.Workout, (MealType?)null, true), (b, ReminderKind.Water, null, false), (b, ReminderKind.Meal, MealType.Lunch, false)],
                reminders.Select(r => (r.ProfileId, r.Kind, r.Meal, r.IsEnabled)));
            var settingsA = await db.ProfileSettings.IgnoreQueryFilters().SingleAsync(s => s.ProfileId == a);
            Assert.True(DashboardLayout.Parse(settingsA.DashboardCards, settingsA.DashboardIndicators).SameAs(layout));
            var settingsB = await db.ProfileSettings.IgnoreQueryFilters().SingleAsync(s => s.ProfileId == b);
            Assert.Null(settingsB.DashboardCards); // o Convidado ainda não tinha personalizado
        }

        await app.EnterProfileAsync();
        await app.SwitchToAsync(a);
        var profiles = app.Get<ProfileService>();
        await profiles.DeleteAsync(b, "Convidado", null);
        await using var check = app.CreateAllProfilesDb();
        Assert.Equal([a], await check.Reminders.IgnoreQueryFilters().Select(r => r.ProfileId).ToListAsync());
    }

    [Fact]
    public void Backup_validation_rejects_invalid_home_layouts_and_reminders()
    {
        var profile = Guid.NewGuid();
        BackupData Data(Action<BackupData> change)
        {
            var data = new BackupData
            {
                Profiles = [new() { Id = profile, Name = "P" }],
                ProfileSettings = [new() { ProfileId = profile }]
            };
            change(data);
            return data;
        }
        string Error(BackupData data) => Assert.Throws<BackupValidationException>(() => BackupService.ValidateIntegrity(data)).Message;
        Reminder Reminder(ReminderKind kind, MealType? meal = null)
        {
            var r = ReminderRules.CreateDefault(kind, meal);
            r.ProfileId = profile;
            return r;
        }

        BackupService.ValidateIntegrity(Data(d =>
        {
            d.ProfileSettings[0].DashboardCards = "water;-summary";
            d.ProfileSettings[0].DashboardIndicators = "steps;water";
            d.Reminders = [Reminder(ReminderKind.Workout), Reminder(ReminderKind.Meal, MealType.Lunch), Reminder(ReminderKind.Meal, MealType.Dinner)];
        }));
        Assert.Contains("cartões da tela inicial inválidos", Error(Data(d => d.ProfileSettings[0].DashboardCards = "futuro")));
        Assert.Contains("cartões da tela inicial inválidos", Error(Data(d => d.ProfileSettings[0].DashboardIndicators = "steps;steps")));
        Assert.Contains("lembrete inválido", Error(Data(d => d.Reminders = [Reminder(ReminderKind.Workout).With(r => r.Days = WeekDays.None)])));
        Assert.Contains("lembrete inválido", Error(Data(d => d.Reminders = [Reminder(ReminderKind.Workout), Reminder(ReminderKind.Workout)])));
        Assert.Contains("lembrete inválido", Error(Data(d => d.Reminders = [Reminder(ReminderKind.Meal, MealType.Lunch), Reminder(ReminderKind.Meal, MealType.Lunch)])));
        Assert.Contains("registro sem perfil", Error(Data(d => d.Reminders = [Reminder(ReminderKind.Weight).With(r => r.ProfileId = Guid.NewGuid())])));
    }
}
