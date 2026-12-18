using Avalonia.Headless.XUnit;
using GymTrack.Desktop.Services;

namespace GymTrack.Desktop.Tests;

/// <summary>A navegação do computador segue as mesmas rotas do Shell do celular.</summary>
public sealed class NavigationTests
{
    [AvaloniaFact]
    public async Task Routes_follow_the_mobile_shell_semantics()
    {
        await Ui.OpenAsync();
        var nav = Ui.Navigation;
        await nav.ResetAsync();
        await Ui.SettleAsync();
        Assert.Equal(AppSection.Home, nav.Section);
        Assert.False(nav.CanGoBack);

        await nav.SelectSectionAsync(AppSection.Exercises);
        await Ui.SettleAsync();
        Assert.Equal("ExercisesPage", nav.Current!.Route);

        await Ui.GoAsync("ExerciseEditPage");
        Assert.Equal(2, nav.Depth);
        Assert.True(nav.CanGoBack);

        await Ui.GoAsync("../ExerciseEditPage");            // troca a tela atual
        Assert.Equal(2, nav.Depth);

        await Ui.GoAsync("//history");                       // outra seção, na tela inicial dela
        Assert.Equal(AppSection.History, nav.Section);
        Assert.Equal("HistoryPage", nav.Current!.Route);

        await nav.SelectSectionAsync(AppSection.Exercises);  // a pilha da seção é preservada
        await Ui.SettleAsync();
        Assert.Equal("ExerciseEditPage", nav.Current!.Route);

        await nav.SelectSectionAsync(AppSection.Exercises);  // clicar de novo volta ao início da seção
        await Ui.SettleAsync();
        Assert.Equal("ExercisesPage", nav.Current!.Route);
        Assert.Equal(1, nav.Depth);

        await Ui.GoAsync("SettingsPage");                    // configurações abrem a própria seção
        Assert.Equal(AppSection.Settings, nav.Section);

        await nav.GoBackAsync();                             // voltar na raiz não faz nada
        Assert.Equal(AppSection.Settings, nav.Section);
    }
}
