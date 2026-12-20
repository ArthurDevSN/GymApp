using GymTrack.Application;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.ViewModels;
using GymTrack.Desktop.Views;
using GymTrack.Infrastructure;
using GymTrack.Infrastructure.Media;
using Microsoft.Extensions.DependencyInjection;

namespace GymTrack.Desktop;

/// <summary>Monta a injeção de dependência: regras e banco compartilhados com o celular + serviços e telas do computador.</summary>
public static class Composition
{
    public static PageRegistry Pages() => new PageRegistry()
        .Add<DashboardPage, DashboardViewModel>()
        .Add<ProgramsPage, ProgramsViewModel>()
        .Add<ProgramDetailPage, ProgramDetailViewModel>()
        .Add<ProgramEditPage, ProgramEditViewModel>()
        .Add<TemplateEditPage, TemplateEditViewModel>()
        .Add<TemplateVersionsPage, TemplateVersionsViewModel>()
        .Add<ExercisesPage, ExercisesViewModel>()
        .Add<ExerciseDetailPage, ExerciseDetailViewModel>()
        .Add<ExerciseEditPage, ExerciseEditViewModel>()
        .Add<ExercisePickerPage, ExercisePickerViewModel>()
        .Add<SessionPage, SessionViewModel>()
        .Add<SessionSummaryPage, SessionSummaryViewModel>()
        .Add<HistoryPage, HistoryViewModel>()
        .Add<SessionDetailPage, SessionDetailViewModel>()
        .Add<SessionComparePage, SessionCompareViewModel>()
        .Add<ProgressPage, ProgressViewModel>()
        .Add<ExerciseProgressPage, ExerciseProgressViewModel>()
        .Add<WeightEntryPage, WeightEntryViewModel>()
        .Add<WeightHistoryPage, WeightHistoryViewModel>()
        .Add<SettingsPage, SettingsViewModel>()
        .Add<ImageViewerPage, ImageViewerViewModel>()
        .Add<StartPage, StartViewModel>()
        .Add<ProfilesPage, ProfilesViewModel>()
        .Add<ProfileEditPage, ProfileEditViewModel>()
        .Add<ProfileUnlockPage, ProfileUnlockViewModel>();

    public static ServiceProvider Build()
    {
        var dataDirectory = DesktopPaths.DataDirectory;
        Directory.CreateDirectory(dataDirectory);
        var storage = new StorageOptions
        {
            DatabasePath = Path.Combine(dataDirectory, "gymtrack.db3"),
            MediaRootPath = Path.Combine(dataDirectory, "media"),
            BackupsPath = Path.Combine(dataDirectory, "backups"),
            AppVersion = AppStartup.AppVersion
        };

        var services = new ServiceCollection();
        services
            .AddGymTrackInfrastructure(storage)
            .AddGymTrackApplication();

        var pages = Pages();
        services.AddSingleton(pages);
        services.AddSingleton<NavigationService>();
        services.AddSingleton<INavigationService>(sp => sp.GetRequiredService<NavigationService>());
        services.AddSingleton<DialogService>();
        services.AddSingleton<IDialogService>(sp => sp.GetRequiredService<DialogService>());
        services.AddSingleton<HapticsService>();
        services.AddSingleton<AppStartup>();
        services.AddSingleton<AppServices>();
        services.AddSingleton<RestAlerts>();
        services.AddSingleton<RestTimerService>();
        services.AddSingleton<WorkoutLauncher>();
        services.AddSingleton<FileDialogService>();
        services.AddSingleton<ProfileFlow>();
        services.AddSingleton<BackupFlow>();

        services.AddSingleton<MainWindowViewModel>();
        services.AddTransient<MainWindow>();
        foreach (var viewModel in pages.ViewModelTypes) services.AddTransient(viewModel);

        return services.BuildServiceProvider();
    }
}
