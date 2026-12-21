using System.Text;
using Avalonia.Headless.XUnit;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.ViewModels;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Desktop.Tests;

/// <summary>
/// Atividade pelo computador: registrar e corrigir o dia e as atividades físicas em Evolução › Atividade, importar CSV
/// e os dados vindos do celular (Health Connect, pelo backup), que aqui só são consultados ou apagados.
/// </summary>
public sealed class ActivityTests
{
    [AvaloniaFact]
    public async Task Day_and_activities_are_registered_corrected_and_deleted_from_the_screens()
    {
        await Ui.OpenAsync();
        await ClearActivityAsync();
        var nav = Ui.Navigation;
        var dialogs = Ui.Get<DialogService>();
        var activity = Ui.Get<ActivityService>();
        var today = DateOnly.FromDateTime(DateTime.Today);

        await nav.SelectSectionAsync(AppSection.Progress);
        await Ui.SettleAsync();
        var progress = (ProgressViewModel)nav.Current!.ViewModel;
        await progress.SelectSegmentCommand.ExecuteAsync(progress.Segments.First(c => c.Label == "Atividade"));
        await Ui.SettleAsync();
        Assert.True(progress.IsActivity);
        Assert.False(progress.ShowRanges);
        Assert.True(progress.ShowNoActivity);
        Assert.False(progress.HasActivity);

        try
        {
            // Hoje: passos com separador de milhar (não vira 9,5), distância e energia ativa.
            await progress.RegisterActivityDayCommand.ExecuteAsync(null);
            await Ui.SettleAsync();
            Assert.Equal("ActivityDayPage", nav.Current!.Route);
            var day = (ActivityDayViewModel)nav.Current.ViewModel;
            day.StepsText = "9.500";
            day.DistanceText = "6,8";
            day.EnergyText = "1.250";
            await day.SaveCommand.ExecuteAsync(null);
            await Ui.SettleAsync();

            Assert.Equal("ProgressPage", nav.Current!.Route);
            Assert.Same(progress, nav.Current.ViewModel);
            Assert.True(progress.HasActivity);
            Assert.Equal("9.500", progress.TodaySteps);
            var saved = await activity.GetDayAsync(today);
            Assert.Equal(9500m, saved.Manual(DailyMetric.Steps));
            Assert.Equal(6800m, saved.Manual(DailyMetric.Distance));
            Assert.Equal(1250m, saved.Manual(DailyMetric.ActiveEnergy));
            var row = Assert.Single(progress.RecentDays);
            Assert.Equal(today, row.Date);

            // Corrigir pelo dia: a data apagada no campo é pedida; campo vazio apaga o valor digitado.
            await progress.OpenActivityDayCommand.ExecuteAsync(row);
            await Ui.SettleAsync();
            var edit = (ActivityDayViewModel)nav.Current!.ViewModel;
            Assert.Equal("9500", edit.StepsText);
            Assert.Equal("6,8", edit.DistanceText);
            edit.Date = null;
            var refused = edit.SaveCommand.ExecuteAsync(null);
            await Ui.WaitAsync(() => dialogs.Current is not null);
            Assert.Equal("Verifique os dados", dialogs.Current!.Title);
            Assert.Equal("Informe a data do dia.", dialogs.Current.Message);
            dialogs.Current.AcceptCommand.Execute(null);
            await refused;
            Assert.Equal("ActivityDayPage", nav.Current!.Route);
            edit.Date = DateTime.Today;
            await Ui.SettleAsync();
            Assert.Equal("9500", edit.StepsText); // o dia foi recarregado
            edit.StepsText = "10200";
            edit.EnergyText = "";
            await edit.SaveCommand.ExecuteAsync(null);
            await Ui.SettleAsync();
            var corrected = await activity.GetDayAsync(today);
            Assert.Equal(10200m, corrected.Manual(DailyMetric.Steps));
            Assert.Null(corrected.Manual(DailyMetric.ActiveEnergy));

            // Atividade física a partir do dia: registrar, corrigir e excluir.
            await progress.OpenActivityDayCommand.ExecuteAsync(progress.RecentDays.Single());
            await Ui.SettleAsync();
            var dayPage = (ActivityDayViewModel)nav.Current!.ViewModel;
            Assert.False(dayPage.HasSessions);
            await dayPage.NewSessionCommand.ExecuteAsync(null);
            await Ui.SettleAsync();
            Assert.Equal("ActivitySessionPage", nav.Current!.Route);
            var session = (ActivitySessionViewModel)nav.Current.ViewModel;
            Assert.Equal("Nova atividade", session.PageTitle);
            Assert.Equal(DateTime.Today, session.Date);
            Assert.True(session.CanEdit);
            Assert.False(session.CanDelete);
            session.KindIndex = session.KindNames.ToList().IndexOf("Corrida");
            session.Time = new TimeSpan(7, 30, 0);
            session.DurationText = "32";
            session.DistanceText = "5,4";
            session.EnergyText = "410";
            await session.SaveCommand.ExecuteAsync(null);
            await Ui.SettleAsync();
            Assert.Equal("ActivityDayPage", nav.Current!.Route);
            Assert.Same(dayPage, nav.Current.ViewModel);
            var sessionRow = Assert.Single(dayPage.Sessions);
            Assert.Equal("Corrida", sessionRow.Title);
            var stored = Assert.Single(await activity.ListSessionsAsync(today, today));
            Assert.Equal(ActivityKind.Running, stored.Kind);
            Assert.Equal(TimeSpan.FromMinutes(32), stored.Duration);
            Assert.Equal(5400m, stored.DistanceMeters);
            Assert.Equal(new TimeSpan(7, 30, 0), stored.StartedAt.ToLocalTime().TimeOfDay);

            await dayPage.OpenSessionCommand.ExecuteAsync(sessionRow);
            await Ui.SettleAsync();
            var editSession = (ActivitySessionViewModel)nav.Current!.ViewModel;
            Assert.Equal("Atividade física", editSession.PageTitle);
            Assert.True(editSession.CanDelete);
            Assert.Equal("32", editSession.DurationText);
            Assert.Equal("5,4", editSession.DistanceText);
            editSession.TitleText = "Corrida no parque";
            await editSession.SaveCommand.ExecuteAsync(null);
            await Ui.SettleAsync();
            Assert.Equal("Corrida no parque", Assert.Single(dayPage.Sessions).Title);

            await dayPage.OpenSessionCommand.ExecuteAsync(dayPage.Sessions.Single());
            await Ui.SettleAsync();
            var delete = ((ActivitySessionViewModel)nav.Current!.ViewModel).DeleteCommand.ExecuteAsync(null);
            await Ui.WaitAsync(() => dialogs.Current is not null);
            Assert.Equal("Excluir atividade?", dialogs.Current!.Title);
            dialogs.Current.AcceptCommand.Execute(null);
            await delete;
            await Ui.SettleAsync();
            Assert.Equal("ActivityDayPage", nav.Current!.Route);
            Assert.False(dayPage.HasSessions);
            Assert.Empty(await activity.ListSessionsAsync(today, today));
            await nav.GoBackAsync();
            await Ui.SettleAsync();
        }
        finally
        {
            await ClearActivityAsync();
            await ResetProgressAsync(progress);
        }
    }

    [AvaloniaFact]
    public async Task Csv_and_phone_data_are_shown_read_only_and_removed_on_the_integrations_screen()
    {
        await Ui.OpenAsync();
        await ClearActivityAsync();
        var nav = Ui.Navigation;
        var dialogs = Ui.Get<DialogService>();
        var yesterday = DateOnly.FromDateTime(DateTime.Today).AddDays(-1);
        await AddPhoneDataAsync(yesterday);

        await nav.SelectSectionAsync(AppSection.Progress);
        await Ui.SettleAsync();
        var progress = (ProgressViewModel)nav.Current!.ViewModel;
        try
        {
            await progress.SelectSegmentCommand.ExecuteAsync(progress.Segments.First(c => c.Label == "Atividade"));
            await Ui.SettleAsync();
            Assert.True(progress.HasActivity);
            Assert.Equal("11.200 passos", Assert.Single(progress.RecentDays).Main);

            // Atividade vinda do celular: só consulta.
            await progress.OpenActivitySessionCommand.ExecuteAsync(Assert.Single(progress.RecentSessions));
            await Ui.SettleAsync();
            var imported = (ActivitySessionViewModel)nav.Current!.ViewModel;
            Assert.True(imported.IsReadOnly);
            Assert.False(imported.CanEdit);
            Assert.False(imported.CanDelete);
            Assert.StartsWith("Importada (", imported.ReadOnlyNotice);
            await imported.SaveCommand.ExecuteAsync(null); // Ctrl+S numa atividade importada não faz nada
            Assert.Equal("ActivitySessionPage", nav.Current!.Route);
            await nav.GoBackAsync();
            await Ui.SettleAsync();

            // Peso vindo do celular: só consulta, sem excluir (voltaria na próxima atualização lá).
            await progress.SelectSegmentCommand.ExecuteAsync(progress.Segments.First(c => c.Label == "Corpo"));
            await Ui.SettleAsync();
            await progress.OpenWeightEntryCommand.ExecuteAsync(Assert.Single(progress.RecentWeights));
            await Ui.SettleAsync();
            var weight = (WeightEntryViewModel)nav.Current!.ViewModel;
            Assert.Equal("Registro importado", weight.PageTitle);
            Assert.True(weight.IsImported);
            Assert.True(weight.IsPlatform);
            Assert.False(weight.CanEdit);
            Assert.False(weight.CanDelete);
            Assert.Contains("use o app de origem", weight.ImportedNotice);
            await nav.GoBackAsync();
            await Ui.SettleAsync();

            // Integrações: o que veio do celular, CSV e o registro de importações.
            await progress.SelectSegmentCommand.ExecuteAsync(progress.Segments.First(c => c.Label == "Atividade"));
            await Ui.SettleAsync();
            await progress.OpenIntegrationsCommand.ExecuteAsync(null);
            await Ui.SettleAsync();
            Assert.Equal("HealthIntegrationPage", nav.Current!.Route);
            var integrations = (HealthIntegrationViewModel)nav.Current.ViewModel;
            Assert.Equal("Health Connect", integrations.ProviderName);
            Assert.StartsWith("As integrações com plataformas de saúde funcionam no app do celular.", integrations.PlatformText);
            Assert.True(integrations.HasPhoneLink);
            Assert.Contains("última atualização lá", integrations.PhoneLinkText);
            Assert.True(integrations.HasImported);
            Assert.Equal("Do Health Connect: 1 dia de atividade, 1 atividade física e 1 registro corporal", integrations.ImportedText);
            Assert.False(integrations.HasFileDays);

            // A janela de arquivos do sistema não abre nos testes: o CSV entra pelo serviço que a tela usa.
            var csv = $"Data;Passos;Distância (km)\n{yesterday.AddDays(-1):dd/MM/yyyy};7.200;5,1\n{yesterday.AddDays(-2):dd/MM/yyyy};6.400;4,6\n";
            await using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv)))
                await Ui.Get<ActivityImportService>().ImportCsvAsync(stream, "relogio.csv");
            await integrations.RefreshCommand.ExecuteAsync(null);
            Assert.True(integrations.HasFileDays);
            Assert.Equal("De arquivos: 2 dias de atividade.", integrations.FileDaysText);
            Assert.True(integrations.HasLogs);
            Assert.False(integrations.Logs[0].IsFailure);

            var deleteFiles = integrations.DeleteFileDataCommand.ExecuteAsync(null);
            await Ui.WaitAsync(() => dialogs.Current is not null);
            Assert.Equal("Apagar os dados de arquivos?", dialogs.Current!.Title);
            dialogs.Current.AcceptCommand.Execute(null);
            await deleteFiles;
            await Ui.SettleAsync();
            Assert.False(integrations.HasFileDays);
            Assert.True(integrations.HasImported);

            var deleteImported = integrations.DeleteImportedCommand.ExecuteAsync(null);
            await Ui.WaitAsync(() => dialogs.Current is not null);
            Assert.Equal("Apagar os dados importados?", dialogs.Current!.Title);
            dialogs.Current.AcceptCommand.Execute(null);
            await deleteImported;
            await Ui.SettleAsync();
            Assert.False(integrations.HasImported);
            Assert.Empty(await Ui.Get<BodyMeasurementService>().ListEntriesAsync());
            await nav.GoBackAsync();
            await Ui.SettleAsync();
            Assert.True(progress.ShowNoActivity);
        }
        finally
        {
            await ClearActivityAsync();
            await ResetProgressAsync(progress);
        }
    }

    /// <summary>Grava o que um backup do celular traria do Health Connect (o computador não sincroniza).</summary>
    private static async Task AddPhoneDataAsync(DateOnly day)
    {
        var now = DateTime.UtcNow;
        var start = day.ToDateTime(new TimeOnly(7, 0), DateTimeKind.Local).ToUniversalTime();
        await using var uow = await Ui.Get<IUnitOfWorkFactory>().CreateAsync();
        uow.DailyHealthValues.Add(new DailyHealthValue
        {
            Date = day, Metric = DailyMetric.Steps, Source = DataSource.HealthConnect, Value = 11200, Origin = "Samsung Health",
            CreatedAt = now, UpdatedAt = now
        });
        uow.ActivitySessions.Add(new ActivitySession
        {
            StartedAt = start, EndedAt = start.AddMinutes(35), Date = day, Kind = ActivityKind.Running, DistanceMeters = 5600,
            ActiveEnergyKcal = 380, Source = DataSource.HealthConnect, ExternalId = "teste-corrida-1", Origin = "Samsung Health",
            CreatedAt = now, UpdatedAt = now
        });
        uow.BodyMeasurements.Add(new BodyMeasurement
        {
            MeasuredAt = start.AddMinutes(-30), MeasuredOn = day, WeightKg = 78.4m, Source = DataSource.HealthConnect,
            ExternalId = "weight:teste-1", Origin = "Samsung Health", CreatedAt = now, UpdatedAt = now
        });
        uow.HealthConnections.Add(new HealthConnection
        {
            Provider = DataSource.HealthConnect, DeviceInstallationId = "celular-de-teste",
            Categories = HealthDataCategory.Steps | HealthDataCategory.Exercise | HealthDataCategory.Weight,
            ConnectedAt = now.AddDays(-10), LastSyncAt = now.AddHours(-2), LastSuccessAt = now.AddHours(-2), CreatedAt = now, UpdatedAt = now
        });
        await uow.SaveChangesAsync();
    }

    /// <summary>Deixa o perfil sem atividade, sem dados do celular e sem ligação com a plataforma.</summary>
    private static async Task ClearActivityAsync()
    {
        var activity = Ui.Get<ActivityService>();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = today.AddYears(-1);
        await Ui.Get<HealthSyncService>().DeleteImportedAsync();
        await Ui.Get<ActivityImportService>().DeleteFileImportsAsync();
        foreach (var s in await activity.ListSessionsAsync(from, today)) await activity.DeleteSessionAsync(s.Id);
        foreach (var d in await activity.ListDaysAsync(from, today))
            await activity.SaveDayAsync(new ActivityDayInput(d.Date, null, null, null, null, null));
        await using var uow = await Ui.Get<IUnitOfWorkFactory>().CreateAsync();
        if (await uow.HealthConnections.GetAsync(DataSource.HealthConnect) is { } connection)
        {
            uow.HealthConnections.Remove(connection);
            await uow.SaveChangesAsync();
        }
    }

    /// <summary>A Evolução volta ao segmento Treino, como os outros testes esperam.</summary>
    private static async Task ResetProgressAsync(ProgressViewModel progress)
    {
        await Ui.Navigation.SelectSectionAsync(AppSection.Progress);
        await progress.SelectSegmentCommand.ExecuteAsync(progress.Segments.First(c => c.Label == "Treino"));
        await Ui.SettleAsync();
    }
}
