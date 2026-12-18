using Avalonia.Headless.XUnit;
using GymTrack.Application.Services;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.ViewModels;
using GymTrack.Domain.Enums;

namespace GymTrack.Desktop.Tests;

/// <summary>Troca de perfil com o app aberto: o treino do perfil anterior é pausado e as telas dele são fechadas.</summary>
public sealed class ProfileFlowTests
{
    [AvaloniaFact]
    public async Task Switching_profiles_pauses_the_workout_and_opens_the_other_home()
    {
        var sample = await Ui.EnterSampleProfileAsync();
        var nav = Ui.Navigation;
        var sessions = Ui.Get<SessionService>();
        if (await sessions.GetActiveAsync() is { } leftover) await sessions.CancelAsync(leftover.Id);
        var program = (await Ui.Get<ProgramService>().ListAsync(null)).First(p => p.IsSample);
        var templateId = (await Ui.Get<ProgramService>().GetAsync(program.Id))!.Templates.First(t => !t.IsArchived).Id;
        await Ui.Get<WorkoutLauncher>().StartTemplateAsync(templateId);
        await Ui.SettleAsync();
        var workout = (SessionViewModel)nav.Current!.ViewModel;
        await workout.Exercises[0].Sets[0].ToggleCompleteCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        var timer = Ui.Get<RestTimerService>();
        Assert.True(timer.IsActive);

        var mainProfile = (await Ui.Get<ProfileService>().ListAsync()).First(p => p.Name == Ui.MainProfileName);
        var dialogs = Ui.Get<DialogService>();
        var switching = Ui.Flow.SwitchToAsync(mainProfile.Id);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Assert.Equal("Trocar de perfil?", dialogs.Current!.Title);
        Assert.Contains("pausado", dialogs.Current.Message);
        dialogs.Current.CancelCommand.Execute(null); // desistir: nada muda
        await switching;
        Assert.Equal(sample, Ui.Session.ProfileId);
        Assert.Equal("SessionPage", nav.Current!.Route);

        switching = Ui.Flow.SwitchToAsync(mainProfile.Id);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        dialogs.Current!.AcceptCommand.Execute(null);
        await switching;
        await Ui.SettleAsync();

        Assert.Equal(mainProfile.Id, Ui.Session.ProfileId);
        Assert.Equal(AppSection.Home, nav.Section);
        Assert.Equal("DashboardPage", nav.Current!.Route);
        Assert.Equal(1, nav.Depth);
        Assert.False(timer.IsActive); // o cronômetro era do perfil de exemplo
        Assert.Null(await sessions.GetActiveAsync());

        // De volta ao perfil de exemplo, o treino continua lá, pausado.
        await Ui.EnterAsync(sample);
        var paused = await sessions.GetActiveAsync();
        Assert.NotNull(paused);
        Assert.Equal(SessionStatus.Paused, paused!.Status);
        Assert.Equal(1, paused.Exercises.SelectMany(e => e.Sets).Count(s => s.CompletedAt.HasValue));
        await sessions.CancelAsync(paused.Id);
        await Ui.OpenAsync();
    }

    [AvaloniaFact]
    public async Task Profile_with_pin_asks_for_it_when_switching()
    {
        var pinProfile = await Ui.PinProfileAsync();
        var nav = Ui.Navigation;
        var main = Ui.Get<MainWindowViewModel>();
        await main.LoadProfileMenuAsync();
        var item = main.OtherProfiles.First(p => p.Id == pinProfile.Id);
        Assert.True(item.HasPin);

        await main.SwitchProfileCommand.ExecuteAsync(item);
        await Ui.SettleAsync();
        Assert.Equal("ProfileUnlockPage", nav.Current!.Route);
        var unlock = (ProfileUnlockViewModel)nav.Current.ViewModel;
        Assert.True(unlock.IsSwitching);
        unlock.Pin = "12ab34"; // só números entram no campo
        Assert.Equal("1234", unlock.Pin);
        await unlock.SubmitCommand.ExecuteAsync(null);
        Assert.True(unlock.IsError);
        Assert.Equal(Ui.MainProfileName, main.Profile?.Name);

        unlock.Pin = Ui.PinProfilePin;
        await unlock.SubmitCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal(pinProfile.Id, Ui.Session.ProfileId);
        Assert.Equal(Ui.PinProfileName, main.Profile?.Name);
        Assert.Equal("DashboardPage", nav.Current!.Route);
        Assert.Equal(1, nav.Depth);

        await Ui.OpenAsync();
        Assert.Equal(Ui.MainProfileName, main.Profile?.Name);
    }
}
