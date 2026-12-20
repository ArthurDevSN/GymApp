using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Desktop.Helpers;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.ViewModels;
using GymTrack.Domain.Enums;

namespace GymTrack.Desktop.Tests;

/// <summary>
/// Percorre todas as telas com dados de exemplo, nos temas escuro e claro, e falha se aparecer erro de binding,
/// exceção registrada ou alerta de erro. Com GYMTRACK_SCREENSHOTS definido, salva uma imagem de cada tela.
/// </summary>
public sealed class ScreenTourTests
{
    [AvaloniaFact]
    public async Task Every_screen_opens_without_errors_in_both_themes()
    {
        await Ui.OpenAsync();
        Ui.Capture("00-inicio-vazio");
        var pinProfile = await Ui.PinProfileAsync();

        await TourAsync(ThemePreference.Dark, "escuro", pinProfile);
        await TourAsync(ThemePreference.Light, "claro", pinProfile);
        ThemeHelper.Apply(ThemePreference.Dark);
        await Ui.OpenAsync();

        var failures = TestAppBuilder.Log.Failures.Distinct().ToList();
        Assert.True(failures.Count == 0, "Erros do Avalonia:\n" + string.Join("\n", failures));
        var errors = TestAppBuilder.Log.Errors.Distinct().ToList();
        Assert.True(errors.Count == 0, "Erros de binding:\n" + string.Join("\n", errors));
        Assert.False(File.Exists(Path.Combine(TestAppBuilder.DataDirectory, "logs", "erros.log")),
            "Exceções foram registradas no log de erros do app.");
    }

    private static async Task TourAsync(ThemePreference preference, string theme, ProfileSummary pinProfile)
    {
        // Ao entrar num perfil, o app aplica o tema dele: o tour reaplica o tema que está percorrendo.
        await Ui.EnterSampleProfileAsync();
        ThemeHelper.Apply(preference);
        await SampleScreensAsync(theme);
        await ProfileScreensAsync(preference, theme, pinProfile);
    }

    private static async Task SampleScreensAsync(string theme)
    {
        var nav = Ui.Navigation;
        await nav.ResetAsync();
        await Ui.SettleAsync();
        Ui.Capture($"01-inicio-{theme}");

        var program = (await Ui.Get<ProgramService>().ListAsync(null)).First(p => p.IsSample);
        var template = (await Ui.Get<ProgramService>().GetAsync(program.Id))!.Templates.First(t => !t.IsArchived);
        var sessions = await Ui.Get<HistoryService>().GetSessionsAsync(new SessionFilter());
        var lastSession = sessions.First();
        var session = (await Ui.Get<HistoryService>().GetSessionAsync(lastSession.Id))!;
        var exercise = session.OrderedExercises.First();

        await nav.SelectSectionAsync(AppSection.Programs);
        await Ui.SettleAsync();
        Ui.Capture($"02-treinos-{theme}");
        await Ui.GoAsync("ProgramDetailPage", ("id", program.Id));
        Ui.Capture($"03-programa-{theme}");
        var dialogs = Ui.Get<DialogService>();
        var detail = (ProgramDetailViewModel)nav.Current!.ViewModel;
        var menu = detail.MoreCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Ui.Capture($"03b-menu-{theme}");
        dialogs.Current!.CancelCommand.Execute(null);
        await menu;
        var prompt = detail.AddTemplateCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Ui.Capture($"03c-pergunta-{theme}");
        dialogs.Current!.CancelCommand.Execute(null);
        await prompt;
        await Ui.SettleAsync();
        await Ui.GoAsync("ProgramEditPage", ("id", program.Id));
        Ui.Capture($"04-programa-editar-{theme}");
        await nav.GoBackAsync();
        await Ui.GoAsync("TemplateEditPage", ("id", template.Id));
        Ui.Capture($"05-ficha-{theme}");
        await Ui.GoAsync("TemplateVersionsPage", ("id", template.Id));
        Ui.Capture($"06-ficha-versoes-{theme}");
        await nav.GoBackAsync();
        await Ui.GoAsync("ExercisePickerPage", ("title", "Adicionar à ficha"), ("onSelected", new Action<IReadOnlyList<Guid>>(_ => { })));
        Ui.Capture($"07-escolher-exercicios-{theme}");
        await nav.GoBackAsync();

        await nav.SelectSectionAsync(AppSection.Exercises);
        await Ui.SettleAsync();
        Ui.Capture($"08-exercicios-{theme}");
        await Ui.GoAsync("ExerciseDetailPage", ("id", exercise.ExerciseId));
        Ui.Capture($"09-exercicio-{theme}");
        await Ui.GoAsync("ExerciseEditPage", ("id", exercise.ExerciseId));
        Ui.Capture($"10-exercicio-editar-{theme}");
        await nav.GoBackAsync();
        await Ui.GoAsync("ImageViewerPage", ("path", exercise.ImagePath ?? ""), ("group", exercise.MuscleGroupId),
            ("title", exercise.ExerciseName), ("caption", "Legenda de exemplo (licença · autor)"));
        Ui.Capture($"11-imagem-{theme}");
        await nav.GoBackAsync();
        await Ui.GoAsync("ExerciseProgressPage", ("id", exercise.ExerciseId));
        Ui.Capture($"12-exercicio-evolucao-{theme}");

        await nav.SelectSectionAsync(AppSection.History);
        await Ui.SettleAsync();
        Ui.Capture($"13-historico-{theme}");
        var history = (HistoryViewModel)nav.Current!.ViewModel;
        history.ShowCalendarCommand.Execute(null);
        await Ui.SettleAsync();
        Ui.Capture($"14-historico-calendario-{theme}");
        history.ShowListCommand.Execute(null);
        await Ui.GoAsync("SessionDetailPage", ("id", lastSession.Id));
        Ui.Capture($"15-treino-detalhe-{theme}");
        await Ui.GoAsync("SessionComparePage", ("id", lastSession.Id));
        Ui.Capture($"16-comparar-escolha-{theme}");
        var compare = (SessionCompareViewModel)nav.Current!.ViewModel;
        if (compare.Candidates.Count > 0)
        {
            await compare.ChooseCommand.ExecuteAsync(compare.Candidates[0]);
            await Ui.SettleAsync();
            Ui.Capture($"17-comparar-{theme}");
        }

        await nav.SelectSectionAsync(AppSection.Progress);
        await Ui.SettleAsync(400);
        Ui.Capture($"18-evolucao-{theme}");

        // Evolução › Corpo (pesagens do exemplo), histórico de peso, correção e novo registro.
        var progressView = (ProgressViewModel)nav.Current!.ViewModel;
        await progressView.SelectSegmentCommand.ExecuteAsync(progressView.Segments.First(c => c.Label == "Corpo"));
        await Ui.SettleAsync(1500); // os gráficos de linha terminam a animação de entrada
        Assert.True(progressView.HasBodyData);
        Assert.True(progressView.HasWeightChart);
        Assert.NotEmpty(progressView.RecentWeights);
        Ui.Capture($"18b-evolucao-corpo-{theme}");
        await progressView.OpenWeightHistoryCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("WeightHistoryPage", nav.Current!.Route);
        var weights = (WeightHistoryViewModel)nav.Current.ViewModel;
        Assert.True(weights.HasEntries);
        Ui.Capture($"18c-peso-historico-{theme}");
        await weights.OpenCommand.ExecuteAsync(weights.Groups[0][0]);
        await Ui.SettleAsync();
        var weightEdit = (WeightEntryViewModel)nav.Current!.ViewModel;
        Assert.True(weightEdit.IsEditing);
        Assert.True(weightEdit.IsSample);
        Ui.Capture($"18d-peso-editar-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        await weights.AddCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.False(((WeightEntryViewModel)nav.Current!.ViewModel).IsEditing);
        Ui.Capture($"18e-peso-registrar-{theme}");
        await nav.GoBackAsync();
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        // A Evolução volta ao segmento Treino para o tour do outro tema.
        await progressView.SelectSegmentCommand.ExecuteAsync(progressView.Segments.First(c => c.Label == "Treino"));
        await Ui.SettleAsync();

        await nav.SelectSectionAsync(AppSection.Settings);
        await Ui.SettleAsync();
        Ui.Capture($"19-configuracoes-{theme}");

        // Treino completo: iniciar, concluir uma série (cronômetro de descanso), finalizar e ver o resumo.
        await nav.SelectSectionAsync(AppSection.Home);
        await Ui.Get<WorkoutLauncher>().StartTemplateAsync(template.Id);
        await Ui.SettleAsync();
        Assert.Equal("SessionPage", nav.Current!.Route);
        var workout = (SessionViewModel)nav.Current.ViewModel;
        Ui.Capture($"20-treino-{theme}");
        await workout.Exercises[0].Sets[0].ToggleCompleteCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Ui.Capture($"21-treino-descanso-{theme}");

        var finishing = workout.FinishCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Ui.Capture($"22-dialogo-{theme}");
        dialogs.Current!.AcceptCommand.Execute(null);
        await finishing;
        await Ui.SettleAsync();
        Assert.Equal("SessionSummaryPage", nav.Current!.Route);
        Ui.Capture($"23-resumo-{theme}");
        Ui.Get<RestTimerService>().Cancel();
    }

    /// <summary>
    /// Perfis: menu do perfil no menu lateral, troca, aviso de perfis no Início, lista, edição (PIN e exclusão),
    /// desbloqueio ao trocar e as telas de abertura (escolher, criar e digitar o PIN).
    /// </summary>
    private static async Task ProfileScreensAsync(ThemePreference preference, string theme, ProfileSummary pinProfile)
    {
        var nav = Ui.Navigation;
        var dialogs = Ui.Get<DialogService>();
        var main = Ui.Get<MainWindowViewModel>();
        var mainProfile = (await Ui.Get<ProfileService>().ListAsync()).First(p => p.Name == Ui.MainProfileName);
        await nav.ResetAsync();
        await Ui.SettleAsync();

        // Menu do perfil (perfil de exemplo em uso): os outros perfis, editar e gerenciar.
        var button = Ui.Window.FindControl<Button>("ProfileButton")!;
        Assert.True(button.IsVisible);
        button.Flyout!.ShowAt(button);
        await Ui.WaitAsync(() => main.OtherProfiles.Any(p => p.Id == mainProfile.Id) && main.OtherProfiles.Any(p => p.Id == pinProfile.Id));
        await Ui.SettleAsync();
        Ui.Capture($"24-menu-perfil-{theme}");
        button.Flyout.Hide();

        // Troca pelo menu para o perfil principal (sem PIN), com o aviso de perfis de quem atualizou o app.
        await Ui.Get<SettingsService>().UpdateDeviceAsync(d => d.ShowProfilesIntro = true);
        await main.SwitchProfileCommand.ExecuteAsync(main.OtherProfiles.First(p => p.Id == mainProfile.Id));
        ThemeHelper.Apply(preference);
        await Ui.SettleAsync();
        Assert.Equal(mainProfile.Id, Ui.Session.ProfileId);
        Assert.Equal(Ui.MainProfileName, main.Profile?.Name);
        var home = (DashboardViewModel)nav.Current!.ViewModel;
        Assert.True(home.ShowProfilesIntro);
        Ui.Capture($"25-inicio-perfil-{theme}");
        await home.DismissProfilesIntroCommand.ExecuteAsync(null);
        Assert.False((await Ui.Get<SettingsService>().GetDeviceAsync()).ShowProfilesIntro);

        await Ui.GoAsync("//settings/ProfilesPage");
        Ui.Capture($"26-perfis-{theme}");
        await Ui.GoAsync("ProfileEditPage", ("id", mainProfile.Id));
        Ui.Capture($"27-perfil-editar-{theme}");
        var edit = (ProfileEditViewModel)nav.Current!.ViewModel;
        edit.StartSetPinCommand.Execute(null);
        await Ui.SettleAsync();
        Ui.Capture($"28-perfil-pin-{theme}");
        edit.CancelPinCommand.Execute(null);
        var deleting = edit.StartDeleteCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        var skipBackup = dialogs.Current!.Options.First(o => o.Text == "Continuar sem backup");
        skipBackup.Command.Execute(skipBackup);
        await deleting;
        await Ui.SettleAsync();
        Assert.True(edit.IsDeleteFormVisible);
        Ui.Capture($"29-perfil-excluir-{theme}");
        edit.CancelDeleteCommand.Execute(null);
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Troca para um perfil com PIN: o desbloqueio abre por cima da tela atual (Cancelar volta).
        await Ui.Flow.SwitchToAsync(pinProfile.Id);
        await Ui.SettleAsync();
        Assert.Equal("ProfileUnlockPage", nav.Current!.Route);
        var unlock = (ProfileUnlockViewModel)nav.Current.ViewModel;
        Ui.Capture($"30-desbloquear-{theme}");
        unlock.Pin = "1357";
        await unlock.SubmitCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.True(unlock.IsError);
        Assert.Equal(mainProfile.Id, Ui.Session.ProfileId);
        Ui.Capture($"31-desbloquear-erro-{theme}");
        var forgot = unlock.ForgotPinCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Ui.Capture($"31b-codigo-recuperacao-{theme}");
        dialogs.Current!.CancelCommand.Execute(null);
        await forgot;
        await unlock.ChooseOtherCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("ProfilesPage", nav.Current!.Route);

        // Abertura do app: escolher o perfil, criar um novo a partir da lista e digitar o PIN.
        await Ui.Session.SignOutAsync();
        await Ui.Flow.ShowChooserAsync();
        await Ui.SettleAsync();
        Assert.Null(main.Profile);
        var chooser = (ProfilesViewModel)Ui.Flow.Gate!.ViewModel;
        Assert.True(chooser.IsChooser);
        Ui.Capture($"32-abertura-escolher-{theme}");
        await chooser.AddCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        var create = (ProfileEditViewModel)Ui.Flow.Gate!.ViewModel;
        Assert.True(create.CanGoBackToChooser);
        Ui.Capture($"33-abertura-novo-perfil-{theme}");
        await create.RequestBackAsync(); // Esc ou "Voltar à lista de perfis"
        await Ui.SettleAsync();
        chooser = (ProfilesViewModel)Ui.Flow.Gate!.ViewModel;
        await chooser.OpenCommand.ExecuteAsync(chooser.Profiles.First(p => p.Id == pinProfile.Id));
        await Ui.SettleAsync();
        var startUnlock = (ProfileUnlockViewModel)Ui.Flow.Gate!.ViewModel;
        Assert.False(startUnlock.IsSwitching);
        Ui.Capture($"34-abertura-pin-{theme}");
        startUnlock.Pin = Ui.PinProfilePin;
        await startUnlock.SubmitCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => Ui.Flow.Gate is null);
        ThemeHelper.Apply(preference);
        await Ui.SettleAsync();
        Assert.Equal(pinProfile.Id, Ui.Session.ProfileId);
        Assert.Equal(Ui.PinProfileName, main.Profile?.Name);
        Assert.Equal("DashboardPage", nav.Current!.Route);
        Ui.Capture($"35-inicio-outro-perfil-{theme}");

        await Ui.EnterAsync(mainProfile.Id);
    }
}
