using Avalonia.Headless.XUnit;
using GymTrack.Application.Services;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.ViewModels;

namespace GymTrack.Desktop.Tests;

/// <summary>Fechar a janela não pode perder dados.</summary>
public sealed class WindowTests
{
    /// <summary>Uma ficha do programa de exemplo (no perfil de exemplo, que fica ativo).</summary>
    private static async Task<Guid> SampleTemplateAsync()
    {
        await Ui.EnterSampleProfileAsync();
        var program = (await Ui.Get<ProgramService>().ListAsync(null)).First(p => p.IsSample);
        return (await Ui.Get<ProgramService>().GetAsync(program.Id))!.Templates.First(t => !t.IsArchived).Id;
    }

    [AvaloniaFact]
    public async Task Closing_asks_before_discarding_unsaved_template_changes()
    {
        var templateId = await SampleTemplateAsync();
        var nav = Ui.Navigation;

        await nav.SelectSectionAsync(AppSection.Programs);
        await Ui.SettleAsync();
        await Ui.GoAsync("TemplateEditPage", ("id", templateId));
        var edit = (TemplateEditViewModel)nav.Current!.ViewModel;
        edit.Name += " (editada)";
        Assert.True(edit.IsDirty);
        await nav.SelectSectionAsync(AppSection.History); // a ficha continua aberta na seção Meus treinos
        await Ui.SettleAsync();

        var main = Ui.Get<MainWindowViewModel>();
        var dialogs = Ui.Get<DialogService>();
        var closing = main.PrepareToCloseAsync();
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Assert.Contains("(editada)", dialogs.Current!.Message);
        dialogs.Current.CancelCommand.Execute(null); // continuar editando
        Assert.False(await closing);

        closing = main.PrepareToCloseAsync();
        await Ui.WaitAsync(() => dialogs.Current is not null);
        dialogs.Current!.AcceptCommand.Execute(null); // descartar
        Assert.True(await closing);
        await nav.ResetAsync();
    }

    [AvaloniaFact]
    public async Task Closing_saves_sets_typed_a_moment_ago()
    {
        var templateId = await SampleTemplateAsync();
        var nav = Ui.Navigation;
        var sessions = Ui.Get<SessionService>();
        if (await sessions.GetActiveAsync() is { } leftover) await sessions.CancelAsync(leftover.Id);

        await Ui.Get<WorkoutLauncher>().StartTemplateAsync(templateId);
        await Ui.SettleAsync();
        var workout = (SessionViewModel)nav.Current!.ViewModel;
        var set = workout.Exercises[0].Sets[^1];
        set.WeightText = "77,5"; // gravação adiada (0,7 s)
        Assert.True(await Ui.Get<MainWindowViewModel>().PrepareToCloseAsync());

        var active = await sessions.GetActiveAsync();
        Assert.NotNull(active);
        var saved = active!.Exercises.SelectMany(e => e.Sets).Single(s => s.Id == set.Id);
        Assert.Equal(77.5m, saved.WeightKg);

        await sessions.CancelAsync(active.Id);
        Ui.Get<RestTimerService>().Cancel();
        await nav.ResetAsync();
    }
}
