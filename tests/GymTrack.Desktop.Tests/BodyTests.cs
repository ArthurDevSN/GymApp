using Avalonia.Headless.XUnit;
using GymTrack.Application.Services;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.ViewModels;
using GymTrack.Domain.Enums;

namespace GymTrack.Desktop.Tests;

/// <summary>Peso pelo computador: registrar em Evolução › Corpo, corrigir e excluir pelo histórico, peso inicial do perfil.</summary>
public sealed class BodyTests
{
    [AvaloniaFact]
    public async Task Weight_is_registered_corrected_and_deleted_from_the_screens()
    {
        await Ui.OpenAsync();
        var body = Ui.Get<BodyMeasurementService>();
        foreach (var old in await body.ListEntriesAsync()) await body.DeleteEntryAsync(old.Id);
        var nav = Ui.Navigation;
        var dialogs = Ui.Get<DialogService>();

        await nav.SelectSectionAsync(AppSection.Progress);
        await Ui.SettleAsync();
        var progress = (ProgressViewModel)nav.Current!.ViewModel;
        await progress.SelectSegmentCommand.ExecuteAsync(progress.Segments.First(c => c.Label == "Corpo"));
        await Ui.SettleAsync();
        Assert.True(progress.IsBody);
        Assert.True(progress.ShowNoBodyData);
        Assert.False(progress.HasBodyData);

        // Registrar: peso, gordura e data de ontem às 07:10.
        await progress.RegisterWeightCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("WeightEntryPage", nav.Current!.Route);
        var entry = (WeightEntryViewModel)nav.Current.ViewModel;
        Assert.Equal("Registrar peso", entry.PageTitle);
        Assert.Equal("PESO (KG)", entry.WeightLabel);
        var yesterday = DateTime.Today.AddDays(-1);
        entry.WeightText = "81,4";
        entry.BodyFatText = "19,5";
        entry.Date = yesterday;
        entry.Time = new TimeSpan(7, 10, 0);
        await entry.SaveCommand.ExecuteAsync(null);
        await Ui.SettleAsync();

        Assert.Equal("ProgressPage", nav.Current!.Route);
        Assert.Same(progress, nav.Current.ViewModel);
        Assert.True(progress.HasBodyData);
        Assert.Equal("81,4 kg", progress.BodyStats[0].Value);
        Assert.Equal("19,5%", progress.BodyStats[4].Value);
        var saved = Assert.Single(await body.ListEntriesAsync());
        Assert.Equal(DateOnly.FromDateTime(yesterday), saved.Date);
        Assert.Equal(new TimeOnly(7, 10), saved.Time);
        Assert.Equal(81.4m, saved.WeightKg);
        Assert.Equal(19.5m, saved.BodyFatPercent);

        // Data apagada no campo: o computador pede a data em vez de supor hoje.
        await progress.RegisterWeightCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        var second = (WeightEntryViewModel)nav.Current!.ViewModel;
        Assert.Equal("Último: 81,4", second.WeightPlaceholder);
        second.WeightText = "81";
        second.Date = null;
        var refused = second.SaveCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Assert.Equal("Verifique os dados", dialogs.Current!.Title);
        Assert.Equal("Informe a data da pesagem.", dialogs.Current.Message);
        dialogs.Current.AcceptCommand.Execute(null);
        await refused;
        Assert.Equal("WeightEntryPage", nav.Current!.Route);
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Corrigir pelo histórico completo.
        await progress.OpenWeightHistoryCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        var history = (WeightHistoryViewModel)nav.Current!.ViewModel;
        Assert.Equal("1 registro · clique em um registro para corrigir ou excluir.", history.Summary);
        await history.OpenCommand.ExecuteAsync(history.Groups.Single().Single());
        await Ui.SettleAsync();
        var edit = (WeightEntryViewModel)nav.Current!.ViewModel;
        Assert.Equal("Editar registro", edit.PageTitle);
        Assert.Equal("81,4", edit.WeightText);
        Assert.Equal("19,5", edit.BodyFatText);
        Assert.Equal(yesterday, edit.Date);
        Assert.Equal(new TimeSpan(7, 10, 0), edit.Time);
        edit.WeightText = "81,2";
        edit.BodyFatText = "";
        await edit.SaveCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("WeightHistoryPage", nav.Current!.Route);
        var corrected = Assert.Single(await body.ListEntriesAsync());
        Assert.Equal(81.2m, corrected.WeightKg);
        Assert.Null(corrected.BodyFatPercent);
        Assert.Equal("81,2 kg", history.Groups.Single().Single().Weight);

        // Excluir (com confirmação).
        await history.OpenCommand.ExecuteAsync(history.Groups.Single().Single());
        await Ui.SettleAsync();
        var delete = ((WeightEntryViewModel)nav.Current!.ViewModel).DeleteCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Assert.Equal("Excluir registro?", dialogs.Current!.Title);
        dialogs.Current.AcceptCommand.Execute(null);
        await delete;
        await Ui.SettleAsync();
        Assert.Equal("WeightHistoryPage", nav.Current!.Route);
        Assert.Empty(await body.ListEntriesAsync());
        Assert.True(history.IsEmpty);

        await nav.GoBackAsync();
        await Ui.SettleAsync();
        await progress.SelectSegmentCommand.ExecuteAsync(progress.Segments.First(c => c.Label == "Treino"));
        await Ui.SettleAsync();
    }

    [AvaloniaFact]
    public async Task New_profile_starts_with_the_initial_weight_in_the_preferred_unit()
    {
        var main = await Ui.OpenAsync();
        var nav = Ui.Navigation;
        await Ui.GoAsync("//settings/ProfilesPage");
        await Ui.GoAsync("ProfileEditPage", ("mode", "create"));
        var create = (ProfileEditViewModel)nav.Current!.ViewModel;
        Assert.False(create.IsEditing);
        var name = $"Peso {Guid.NewGuid():N}"[..12];
        create.Name = name;
        create.WeightText = "72,5";
        var dialogs = Ui.Get<DialogService>();
        var saving = create.SaveCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Assert.Equal("Perfil criado", dialogs.Current!.Title);
        dialogs.Current.AcceptCommand.Execute(null); // entrar no perfil novo
        await saving;
        await Ui.SettleAsync();

        var profiles = Ui.Get<ProfileService>();
        var created = (await profiles.ListAsync()).Single(p => p.Name == name);
        Assert.Equal(created.Id, Ui.Session.ProfileId);
        var first = Assert.Single(await Ui.Get<BodyMeasurementService>().ListEntriesAsync());
        Assert.Equal(72.5m, first.WeightKg);
        Assert.Equal(DataSource.Manual, first.Source);

        // Na edição do perfil em uso, o peso aparece como histórico (último registro), não como campo.
        await Ui.GoAsync("//settings/ProfilesPage");
        await Ui.GoAsync("ProfileEditPage", ("id", created.Id));
        var edit = (ProfileEditViewModel)nav.Current!.ViewModel;
        Assert.True(edit.IsEditing);
        Assert.StartsWith("Último peso: 72,5 kg em ", edit.LatestWeightText);
        await edit.RegisterWeightCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("WeightEntryPage", nav.Current!.Route);
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Limpeza: volta ao perfil principal e exclui o perfil de teste com os dados dele.
        await Ui.EnterAsync(main);
        await profiles.DeleteAsync(created.Id, name, null);
        Assert.DoesNotContain(await profiles.ListAsync(), p => p.Id == created.Id);
    }
}
