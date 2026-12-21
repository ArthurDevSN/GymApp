using Avalonia.Headless.XUnit;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.ViewModels;
using GymTrack.Domain.Enums;

namespace GymTrack.Desktop.Tests;

/// <summary>GymTrack 2.0, fase 1 no computador: metas diárias, resumo do perfil, experiência e unidade.</summary>
public sealed class ProfileDetailsTests
{
    [AvaloniaFact]
    public async Task Goals_are_saved_from_the_screen_and_shown_in_the_profile_summary()
    {
        await Ui.OpenAsync();
        var settings = Ui.Get<SettingsService>();
        await settings.UpdateGoalsAsync(new DailyGoals());
        var nav = Ui.Navigation;
        var dialogs = Ui.Get<DialogService>();

        await nav.SelectSectionAsync(AppSection.Settings);
        await Ui.SettleAsync();
        var page = (SettingsViewModel)nav.Current!.ViewModel;
        await page.OpenDailyGoalsCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        var goals = (DailyGoalsViewModel)nav.Current!.ViewModel;
        Assert.Equal("", goals.StepsText); // sem metas automáticas

        // Valor fora da faixa e texto que não é número: a tela avisa e nada é gravado.
        goals.StepsText = "100";
        goals.WaterText = "dois litros";
        var refused = goals.SaveCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Assert.Equal("Água: digite só números.", dialogs.Current!.Message);
        dialogs.Current.AcceptCommand.Execute(null);
        await refused;
        goals.WaterText = "2.500";
        refused = goals.SaveCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Assert.Equal("Passos: informe um valor entre 500 e 100.000 passos.", dialogs.Current!.Message);
        dialogs.Current.AcceptCommand.Execute(null);
        await refused;
        Assert.True((await settings.GetGoalsAsync()).IsEmpty);

        goals.StepsText = "9000";
        goals.ProteinText = "140";
        await goals.SaveCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("SettingsPage", nav.Current!.Route);
        Assert.Equal(new DailyGoals(Steps: 9000, ProteinG: 140, WaterMl: 2500), await settings.GetGoalsAsync());

        await page.OpenProfileSummaryCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        var summary = (ProfileSummaryViewModel)nav.Current!.ViewModel;
        Assert.True(summary.HasGoals);
        Assert.Equal(["Passos", "Proteína", "Água"], summary.Goals.Select(g => g.Label));
        Assert.Equal("9.000 passos", summary.Goals[0].Value);
        Assert.Contains(summary.Training, l => l.Label == "Treinos concluídos");

        await settings.UpdateGoalsAsync(new DailyGoals());
        await nav.ResetAsync();
    }

    [AvaloniaFact]
    public async Task Editing_the_profile_saves_experience_goal_and_unit()
    {
        await Ui.OpenAsync();
        var profiles = Ui.Get<ProfileService>();
        var settings = Ui.Get<SettingsService>();
        var id = Ui.Session.ProfileId!.Value;
        var before = (await profiles.GetAsync(id))!;
        var unitBefore = (await settings.GetAsync()).WeightUnit;

        await Ui.GoAsync("ProfileEditPage", ("id", id));
        var edit = (ProfileEditViewModel)Ui.Navigation.Current!.ViewModel;
        Assert.Equal(["Não informado", "Iniciante", "Intermediário", "Avançado"], edit.ExperienceNames);
        Assert.Contains("Ganho de peso", edit.GoalNames);
        edit.ExperienceIndex = 3;
        edit.GoalIndex = edit.GoalNames.ToList().IndexOf("Ganho de peso");
        edit.UnitIndex = 1;
        await edit.SaveCommand.ExecuteAsync(null);
        await Ui.SettleAsync();

        var after = (await profiles.GetAsync(id))!;
        Assert.Equal(ExperienceLevel.Advanced, after.ExperienceLevel);
        Assert.Equal(BodyGoal.GainWeight, after.Goal);
        Assert.Equal(WeightUnit.Lb, (await settings.GetAsync()).WeightUnit);

        // Devolve o perfil como estava para os outros testes.
        await profiles.UpdateAsync(id, new ProfileInput(before.Name, before.BirthDate, before.BiologicalSex, before.HeightCm, before.Goal,
            before.ExperienceLevel, unitBefore));
        await Ui.Navigation.ResetAsync();
    }
}
