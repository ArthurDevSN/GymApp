using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;
using GymTrack.Infrastructure.Backup;

namespace GymTrack.IntegrationTests;

/// <summary>GymTrack 2.0, fase 1: experiência, objetivo, unidade escolhida na criação, metas diárias e resumo do perfil.</summary>
public sealed class ProfileDetailsTests
{
    private static ProfileInput Input(string name, BodyGoal goal = BodyGoal.NotInformed,
        ExperienceLevel experience = ExperienceLevel.NotInformed, WeightUnit? unit = null) =>
        new(name, new DateOnly(1994, 3, 10), BiologicalSex.Female, 168m, goal, experience, unit);

    [Fact]
    public async Task New_profile_keeps_experience_goal_and_the_unit_chosen_at_creation()
    {
        await using var app = await TestApp.CreateAsync();
        var profiles = app.Get<ProfileService>();

        // O perfil ativo usa kg; o novo escolhe lb, e o peso inicial (já em kg) é validado nos limites de lb.
        var id = await profiles.CreateAsync(Input("Bia", BodyGoal.GainWeight, ExperienceLevel.Intermediate, WeightUnit.Lb), 58.967m);
        await app.SwitchToAsync(id);

        var profile = await profiles.GetAsync(id);
        Assert.Equal(BodyGoal.GainWeight, profile!.Goal);
        Assert.Equal(ExperienceLevel.Intermediate, profile.ExperienceLevel);
        Assert.Equal(WeightUnit.Lb, (await app.Get<SettingsService>().GetAsync()).WeightUnit);
        Assert.Equal(58.967m, (await app.Get<BodyMeasurementService>().GetLatestWeightAsync())!.WeightKg);

        // Sem unidade informada, o perfil novo herda a do perfil que o criou (agora lb).
        var other = await profiles.CreateAsync(Input("Caio"));
        await app.SwitchToAsync(other);
        Assert.Equal(WeightUnit.Lb, (await app.Get<SettingsService>().GetAsync()).WeightUnit);
    }

    [Fact]
    public async Task Editing_the_profile_can_change_the_unit_in_the_profile_preferences()
    {
        await using var app = await TestApp.CreateAsync();
        var profiles = app.Get<ProfileService>();
        var settings = app.Get<SettingsService>();

        await profiles.UpdateAsync(app.ProfileId, Input(TestApp.DefaultProfileName, BodyGoal.LoseFat, ExperienceLevel.Advanced, WeightUnit.Lb));
        Assert.Equal(WeightUnit.Lb, (await settings.GetAsync()).WeightUnit);
        Assert.Equal(ExperienceLevel.Advanced, (await profiles.GetAsync(app.ProfileId))!.ExperienceLevel);

        // Sem unidade na entrada, a preferência atual não muda.
        await profiles.UpdateAsync(app.ProfileId, Input(TestApp.DefaultProfileName, BodyGoal.Maintain));
        Assert.Equal(WeightUnit.Lb, (await settings.GetAsync()).WeightUnit);
        Assert.Equal(BodyGoal.Maintain, (await profiles.GetAsync(app.ProfileId))!.Goal);
    }

    [Fact]
    public async Task Invalid_experience_or_unit_is_refused()
    {
        await using var app = await TestApp.CreateAsync();
        var profiles = app.Get<ProfileService>();

        var experience = await Assert.ThrowsAsync<ValidationException>(() =>
            profiles.CreateAsync(Input("X", experience: (ExperienceLevel)9)));
        Assert.Contains("Nível de experiência inválido.", experience.Errors);
        var unit = await Assert.ThrowsAsync<ValidationException>(() =>
            profiles.UpdateAsync(app.ProfileId, Input("Y", unit: (WeightUnit)7)));
        Assert.Contains("Unidade inválida.", unit.Errors);
    }

    [Fact]
    public async Task Daily_goals_are_personal_validated_and_not_copied_to_new_profiles()
    {
        await using var app = await TestApp.CreateAsync();
        var settings = app.Get<SettingsService>();
        Assert.True((await settings.GetGoalsAsync()).IsEmpty); // ninguém começa com metas automáticas

        var goals = new DailyGoals(Steps: 9000, CaloriesKcal: 2200, ProteinG: 130, CarbsG: 250, FatG: 70, FiberG: 30, WaterMl: 2500);
        await settings.UpdateGoalsAsync(goals);
        Assert.Equal(goals, await settings.GetGoalsAsync());

        var invalid = await Assert.ThrowsAsync<ValidationException>(() =>
            settings.UpdateGoalsAsync(goals with { Steps = 100, WaterMl = 20_000 }));
        Assert.Equal(2, invalid.Errors.Count);
        Assert.Contains("Passos: informe um valor entre 500 e 100.000 passos.", invalid.Errors);
        Assert.Contains("Água: informe um valor entre 250 e 10.000 ml.", invalid.Errors);
        Assert.Equal(goals, await settings.GetGoalsAsync()); // nada foi gravado

        // Limpar uma meta deixa o perfil sem ela.
        await settings.UpdateGoalsAsync(goals with { FiberG = null });
        Assert.Null((await settings.GetGoalsAsync()).FiberG);

        var other = await app.CreateProfileAsync("Outro perfil");
        await app.SwitchToAsync(other);
        Assert.True((await settings.GetGoalsAsync()).IsEmpty);
    }

    [Fact]
    public async Task Overview_summarizes_the_active_profile()
    {
        await using var app = await TestApp.CreateAsync();
        var profiles = app.Get<ProfileService>();
        await profiles.UpdateAsync(app.ProfileId, Input(TestApp.DefaultProfileName, BodyGoal.GainMuscle, ExperienceLevel.Beginner));
        await app.Get<SettingsService>().UpdateGoalsAsync(new DailyGoals(Steps: 8000, WaterMl: 2000));

        var empty = await profiles.GetOverviewAsync();
        Assert.Equal(32, empty.AgeYears); // nascida em 10/03/1994; hoje é 05/12/2026
        Assert.Equal(0, empty.CompletedSessions);
        Assert.Null(empty.LatestWeight);
        Assert.Null(empty.WeightChangeKg);
        Assert.Equal(8000, empty.Goals.Steps);

        var body = app.Get<BodyMeasurementService>();
        await body.SaveEntryAsync(null, new BodyEntryInput(app.Clock.Today.AddDays(-20), new TimeOnly(7, 0), 70m, 24m));
        await body.SaveEntryAsync(null, new BodyEntryInput(app.Clock.Today, new TimeOnly(7, 0), 71.2m, null));
        var (_, template) = await app.CreateProgramAsync("Programa", true, "Treino A", "supino-reto-barra");
        var sessionDay = app.Clock.Today;
        await app.RunSessionAsync(template, 40); // o auxiliar avança o relógio dois dias depois do treino

        var overview = await profiles.GetOverviewAsync();
        Assert.True(overview.Profile.IsActive);
        Assert.Equal(BodyGoal.GainMuscle, overview.Goal);
        Assert.Equal(ExperienceLevel.Beginner, overview.ExperienceLevel);
        Assert.Equal(70m, overview.FirstWeight!.WeightKg);
        Assert.Equal(71.2m, overview.LatestWeight!.WeightKg);
        Assert.Equal(1.2m, overview.WeightChangeKg);
        Assert.Equal(24m, overview.LatestBodyFat!.BodyFatPercent);
        Assert.Equal(2, overview.BodyEntries);
        Assert.Equal(1, overview.CompletedSessions);
        Assert.Equal(sessionDay, overview.LastSessionDate);
        Assert.Equal(sessionDay, overview.FirstSessionDate);
        Assert.True(overview.TotalVolumeKg > 0);
        Assert.Equal("Programa", overview.ActiveProgramName);
        Assert.Equal(1, overview.Programs);
    }

    [Fact]
    public async Task Overview_requires_an_active_profile()
    {
        await using var app = await TestApp.CreateAsync();
        await app.Get<ProfileSession>().SignOutAsync();
        await Assert.ThrowsAsync<DomainException>(() => app.Get<ProfileService>().GetOverviewAsync());
    }

    [Fact]
    public async Task Backup_keeps_experience_and_goals_and_refuses_goals_out_of_range()
    {
        await using var app = await TestApp.CreateAsync();
        await app.Get<ProfileService>().UpdateAsync(app.ProfileId, Input(TestApp.DefaultProfileName, BodyGoal.Performance, ExperienceLevel.Advanced));
        var goals = new DailyGoals(Steps: 10_000, CaloriesKcal: 2500, ProteinG: 150);
        await app.Get<SettingsService>().UpdateGoalsAsync(goals);

        var backup = app.Get<IBackupService>();
        var path = await backup.CreateBackupAsync(Path.Combine(app.Root, "export"));
        Assert.Equal(BackupService.CurrentFormatVersion, (await backup.InspectAsync(path)).FormatVersion);

        // Depois do backup, tudo muda; a restauração traz de volta.
        await app.Get<ProfileService>().UpdateAsync(app.ProfileId, Input(TestApp.DefaultProfileName));
        await app.Get<SettingsService>().UpdateGoalsAsync(new DailyGoals());
        await backup.RestoreAsync(path);
        await app.EnterProfileAsync();

        var profile = await app.Get<ProfileService>().GetAsync(app.ProfileId);
        Assert.Equal(ExperienceLevel.Advanced, profile!.ExperienceLevel);
        Assert.Equal(BodyGoal.Performance, profile.Goal);
        Assert.Equal(goals, await app.Get<SettingsService>().GetGoalsAsync());

        // A validação recusa metas fora da faixa (um arquivo alterado à mão, por exemplo).
        var data = new BackupData
        {
            Profiles = [new() { Id = app.ProfileId, Name = "P" }],
            ProfileSettings = [new() { ProfileId = app.ProfileId, DailyWaterGoalMl = 50_000 }]
        };
        var error = Assert.Throws<BackupValidationException>(() => BackupService.ValidateIntegrity(data));
        Assert.Contains("meta diária", error.Message);
    }
}
