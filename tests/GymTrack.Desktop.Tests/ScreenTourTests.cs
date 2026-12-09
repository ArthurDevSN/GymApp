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
        _ = Ui.Window;
        await Ui.Navigation.ResetAsync();
        await Ui.SettleAsync();
        if (!await Ui.Get<SampleDataService>().HasSampleDataAsync())
        {
            Ui.Capture("00-inicio-vazio");
            await Ui.Get<SampleDataService>().LoadAsync();
        }

        ThemeHelper.Apply(ThemePreference.Dark);
        await TourAsync("escuro");
        ThemeHelper.Apply(ThemePreference.Light);
        await TourAsync("claro");
        ThemeHelper.Apply(ThemePreference.Dark);

        var failures = TestAppBuilder.Log.Failures.Distinct().ToList();
        Assert.True(failures.Count == 0, "Erros do Avalonia:\n" + string.Join("\n", failures));
        var errors = TestAppBuilder.Log.Errors.Distinct().ToList();
        Assert.True(errors.Count == 0, "Erros de binding:\n" + string.Join("\n", errors));
        Assert.False(File.Exists(Path.Combine(TestAppBuilder.DataDirectory, "logs", "erros.log")),
            "Exceções foram registradas no log de erros do app.");
    }

    private static async Task TourAsync(string theme)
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
}
