using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.IntegrationTests;

/// <summary>Fase 7: lembretes locais, configurados por perfil e agendados para todos os perfis (hoje é sábado, 05/12/2026, 12:00).</summary>
public class ReminderTests
{
    private static readonly DateTime Now = new(2026, 12, 5, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2026, 12, 5);

    private static ReminderSetting Setting(ReminderOverview overview, ReminderKind kind, MealType? meal = null) =>
        overview.Items.Single(i => i.Kind == kind && i.Meal == meal);

    [Fact]
    public async Task Defaults_are_switched_off_and_saved_only_when_changed()
    {
        await using var app = await TestApp.CreateAsync();
        var reminders = app.Get<ReminderService>();
        var overview = await reminders.GetAsync();

        Assert.Equal(
            [(ReminderKind.Workout, (MealType?)null), (ReminderKind.Water, null), (ReminderKind.Weight, null),
             (ReminderKind.Meal, MealType.Breakfast), (ReminderKind.Meal, MealType.Lunch), (ReminderKind.Meal, MealType.Dinner),
             (ReminderKind.WeeklySummary, null)],
            overview.Items.Select(i => (i.Kind, i.Meal)).ToList());
        Assert.False(overview.AnyEnabled);
        Assert.False(overview.HasPin);
        Assert.False(overview.SeveralProfiles);
        Assert.Equal(WeekDays.None, overview.ProgramDays);
        await using (var db = app.CreateDb()) Assert.Empty(await db.Reminders.IgnoreQueryFilters().ToListAsync());

        var workout = Setting(overview, ReminderKind.Workout) with
        {
            IsEnabled = true, TimeMinutes = 18 * 60 + 30, Days = WeekDays.Monday | WeekDays.Friday
        };
        Assert.Equal(workout, await reminders.SaveAsync(workout));
        Assert.Equal(workout, Setting(await reminders.GetAsync(), ReminderKind.Workout));
        Assert.True((await reminders.GetAsync()).AnyEnabled);

        // Mexer de novo atualiza a mesma linha; o que é inválido ou não é oferecido não é gravado.
        await reminders.SaveAsync(workout with { IsEnabled = false });
        var water = Setting(overview, ReminderKind.Water) with { IsEnabled = true, IntervalMinutes = 60 };
        Assert.Equal(["Intervalo da água: de 2 a 4 horas."], (await Assert.ThrowsAsync<ValidationException>(() => reminders.SaveAsync(water))).Errors);
        var summary = Setting(overview, ReminderKind.WeeklySummary) with { Days = WeekDays.Monday | WeekDays.Sunday };
        Assert.Equal(["O resumo semanal é enviado em um único dia da semana."],
            (await Assert.ThrowsAsync<ValidationException>(() => reminders.SaveAsync(summary))).Errors);
        var supper = ReminderSetting.From(ReminderRules.CreateDefault(ReminderKind.Meal, MealType.Supper));
        Assert.Equal(["Lembrete não disponível."], (await Assert.ThrowsAsync<ValidationException>(() => reminders.SaveAsync(supper))).Errors);
        await using (var db = app.CreateDb())
        {
            var stored = Assert.Single(await db.Reminders.IgnoreQueryFilters().ToListAsync());
            Assert.Equal((ReminderKind.Workout, false, 18 * 60 + 30), (stored.Kind, stored.IsEnabled, stored.TimeMinutes));
        }

        // Dias das fichas do programa ativo, para o botão "usar os dias do programa".
        var (_, template) = await app.CreateProgramAsync("Programa novo", true, "Treino A", "supino-reto-barra");
        await using (var db = app.CreateProfileDb())
        {
            (await db.Templates.SingleAsync(t => t.Id == template)).ScheduledDays = WeekDays.Monday | WeekDays.Thursday;
            await db.SaveChangesAsync();
        }
        var withProgram = await reminders.GetAsync();
        Assert.Equal(WeekDays.Monday | WeekDays.Thursday, withProgram.ProgramDays);
        Assert.Equal("Programa novo", withProgram.ProgramName);
    }

    [Fact]
    public async Task Plan_covers_every_profile_hides_protected_texts_and_skips_what_was_done_today()
    {
        await using var app = await TestApp.CreateAsync();
        var a = app.ProfileId;
        var reminders = app.Get<ReminderService>();
        Assert.Empty(await reminders.BuildPlanAsync());

        // Hoje: treino concluído às 09:00 e a meta de água atingida.
        var (_, template) = await app.CreateProgramAsync("Programa", true, "Treino A", "supino-reto-barra");
        app.Clock.UtcNow = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
        await app.RunSessionAsync(template, 40);
        app.Clock.UtcNow = Now;
        await app.Get<SettingsService>().UpdateGoalsAsync(new DailyGoals(WaterMl: 2000));
        await app.Get<HydrationService>().AddAsync(Today, 2000);

        var overview = await reminders.GetAsync();
        await reminders.SaveAsync(Setting(overview, ReminderKind.Workout) with { IsEnabled = true, Days = ReminderRules.AllDays }); // 18:00
        await reminders.SaveAsync(Setting(overview, ReminderKind.Water) with { IsEnabled = true }); // das 9h às 21h, a cada 3 h
        await reminders.SaveAsync(Setting(overview, ReminderKind.WeeklySummary) with { IsEnabled = true }); // domingo, 19:00
        await reminders.SaveAsync(Setting(overview, ReminderKind.Meal, MealType.Dinner) with { IsEnabled = true }); // 20:00
        await reminders.SaveAsync(Setting(overview, ReminderKind.Weight)); // desligado: não entra

        var b = await app.CreateProfileAsync("Bia Souza");
        await app.SwitchToAsync(b);
        await app.Get<ProfileService>().SetPinAsync(b, "4321");
        var overviewB = await reminders.GetAsync();
        Assert.True(overviewB.HasPin);
        Assert.True(overviewB.SeveralProfiles);
        await reminders.SaveAsync(Setting(overviewB, ReminderKind.Weight) with { IsEnabled = true }); // segunda, 07:30
        await app.SwitchToAsync(a);

        var plan = await reminders.BuildPlanAsync();
        Assert.Equal(plan.OrderBy(p => p.At).Select(p => p.At), plan.Select(p => p.At));
        Assert.All(plan, p => Assert.Equal(p.At.AddHours(3), p.AtUtc));

        var workouts = plan.Where(p => p.Kind == ReminderKind.Workout).ToList();
        Assert.Equal(Enumerable.Range(6, 6).Select(d => new DateTime(2026, 12, d, 18, 0, 0)), workouts.Select(p => p.At)); // hoje já treinou
        Assert.All(workouts, p => Assert.Equal(("Perfil: Hora do treino", "O treino de hoje ainda não foi registrado. Bom treino!"), (p.Title, p.Body)));
        Assert.Equal($"{a:N}.1.0", workouts[0].Topic);

        var water = plan.Where(p => p.Kind == ReminderKind.Water).ToList();
        Assert.Equal(6 * 5 + 2, water.Count); // de domingo a sexta, e sábado que vem às 9h e às 12h; hoje a meta já foi atingida
        Assert.DoesNotContain(water, p => DateOnly.FromDateTime(p.At) == Today);
        Assert.Equal("Registre a água para acompanhar a meta de 2 L.", water[0].Body);

        var dinners = plan.Where(p => p.Meal == MealType.Dinner).ToList();
        Assert.Equal(new DateTime(2026, 12, 5, 20, 0, 0), dinners[0].At); // o jantar de hoje ainda não foi registrado
        Assert.Equal(7, dinners.Count);
        Assert.Equal(("Perfil: Jantar", "Registre o jantar no diário alimentar."), (dinners[0].Title, dinners[0].Body));

        var summary = Assert.Single(plan, p => p.Kind == ReminderKind.WeeklySummary);
        Assert.Equal((new DateTime(2026, 12, 6, 19, 0, 0), new DateOnly(2026, 12, 6)), (summary.At, summary.LinkDate));

        var weight = Assert.Single(plan, p => p.Kind == ReminderKind.Weight);
        Assert.Equal((b, new DateTime(2026, 12, 7, 7, 30, 0)), (weight.ProfileId, weight.At));
        Assert.Equal(("GymTrack", "Lembrete de um perfil protegido por PIN."), (weight.Title, weight.Body));
        Assert.Equal(6 + 32 + 7 + 1 + 1, plan.Count);

        // Semana começando no domingo: o resumo de domingo abre a semana que acabou de terminar.
        await app.Get<SettingsService>().UpdateAsync(s => s.FirstDayOfWeek = DayOfWeek.Sunday);
        Assert.Equal(Today, Assert.Single(await reminders.BuildPlanAsync(), p => p.Kind == ReminderKind.WeeklySummary).LinkDate);

        // Refeição registrada e treino em andamento também tiram o aviso de hoje.
        await app.Get<SessionService>().StartFromTemplateAsync(template);
        var rice = await app.Get<FoodService>().CreateAsync(new FoodInput("Arroz", FoodCategory.Cereals, null, FoodUnit.Gram, 100, 130, null, 28m, 0.2m, null));
        await app.Get<NutritionService>().AddEntryAsync(new FoodEntryInput(Today, MealType.Dinner, rice, 100));
        var later = await reminders.BuildPlanAsync();
        Assert.DoesNotContain(later, p => p.Meal == MealType.Dinner && DateOnly.FromDateTime(p.At) == Today);
        Assert.Equal(6, later.Count(p => p.Kind == ReminderKind.Workout));
    }

    [Fact]
    public async Task Plan_keeps_the_limit_and_lets_water_fill_the_remaining_places()
    {
        await using var app = await TestApp.CreateAsync();
        var reminders = app.Get<ReminderService>();
        var overview = await reminders.GetAsync();
        foreach (var item in overview.Items)
        {
            var change = item with { IsEnabled = true, Days = item.Kind == ReminderKind.WeeklySummary ? item.Days : ReminderRules.AllDays };
            if (item.Kind == ReminderKind.Water) change = change with { TimeMinutes = 6 * 60, EndTimeMinutes = 20 * 60, IntervalMinutes = 120 };
            await reminders.SaveAsync(change);
        }

        var plan = await reminders.BuildPlanAsync();
        Assert.Equal(ReminderPlanner.MaxScheduled, plan.Count);
        Assert.Equal(1 + 7 + 7 + 21, plan.Count(p => p.Kind != ReminderKind.Water)); // resumo, treino, peso e refeições entram todos
        var water = plan.Where(p => p.Kind == ReminderKind.Water).Select(p => p.At).ToList();
        Assert.Equal(24, water.Count);
        Assert.Equal(new DateTime(2026, 12, 5, 14, 0, 0), water[0]); // as mais próximas
        Assert.Equal(new DateTime(2026, 12, 8, 12, 0, 0), water[^1]); // 4 hoje, 8 no domingo, 8 na segunda e 4 na terça
        Assert.Equal(plan.OrderBy(p => p.At).Select(p => p.At), plan.Select(p => p.At));
    }
}
