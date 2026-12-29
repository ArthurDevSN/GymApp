using System.Reflection;
using CommunityToolkit.Maui;
using GymTrack.Application;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Sync;
using GymTrack.Domain.Enums;
using GymTrack.Infrastructure;
using GymTrack.Infrastructure.Media;
using GymTrack.Mobile.Services;
using GymTrack.Mobile.ViewModels;
using GymTrack.Mobile.Views;
using LiveChartsCore.SkiaSharpView.Maui;
using Microsoft.Extensions.Logging;
using SkiaSharp.Views.Maui.Controls.Hosting;

namespace GymTrack.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        // Inicialização explícita do SQLite nativo (seguro com trimming no build Release).
        SQLitePCL.Batteries_V2.Init();
#if ANDROID
        GymTrack.Mobile.Platforms.Android.EmulationQuirks.Apply();
        GymTrack.Mobile.Platforms.Android.HandlerCustomizations.Apply();
#elif IOS
        GymTrack.Mobile.Platforms.iOS.HandlerCustomizations.Apply();
#endif

        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseMauiCommunityToolkit()
            .UseSkiaSharp()
            .UseLiveCharts()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("Inter_400Regular.ttf", "InterRegular");
                fonts.AddFont("Inter_500Medium.ttf", "InterMedium");
                fonts.AddFont("Inter_600SemiBold.ttf", "InterSemiBold");
                fonts.AddFont("Inter_700Bold.ttf", "InterBold");
                fonts.AddFont("Inter_800ExtraBold.ttf", "InterExtraBold");
                fonts.AddFont("MaterialDesignIcons.ttf", "MDI");
            });

        var dataDirectory = FileSystem.AppDataDirectory;
#if IOS
        dataDirectory = Platforms.iOS.IosStorage.PrepareDataDirectory(dataDirectory);
#endif
        var storage = new StorageOptions
        {
            DatabasePath = Path.Combine(dataDirectory, "gymtrack.db3"),
            MediaRootPath = Path.Combine(dataDirectory, "media"),
            BackupsPath = Path.Combine(dataDirectory, "backups"),
            AppVersion = AppInfo.Current.VersionString
        };

        // Sincronização entre aparelhos: só existe no build que informa o servidor (-p:GymTrackSyncServer=https://…).
        // O nome do aparelho na lista da conta é o fabricante e o modelo, nunca o nome que a pessoa deu ao celular.
        builder.Services.AddSingleton(new SyncOptions
        {
            ServerUri = SyncServer(),
            AppVersion = AppInfo.Current.VersionString,
            DeviceLabel = $"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}".Trim()
        });

        builder.Services
            .AddGymTrackInfrastructure(storage)
            .AddGymTrackApplication();

        // Serviços do app
        builder.Services.AddSingleton<INavigationService, NavigationService>();
        builder.Services.AddSingleton<IDialogService, DialogService>();
        builder.Services.AddSingleton<HapticsService>();
        builder.Services.AddSingleton<AppStartup>();
        builder.Services.AddSingleton<AppServices>();
        builder.Services.AddSingleton<RestTimerService>();
        builder.Services.AddSingleton<WorkoutLauncher>();
        builder.Services.AddSingleton<ShareService>();
        builder.Services.AddSingleton<ImagePickerService>();
        builder.Services.AddSingleton<NotificationPermissionService>();
        builder.Services.AddSingleton<ProfileFlow>();
        builder.Services.AddSingleton<BackupFlow>();
        builder.Services.AddSingleton<HealthFlow>();
        builder.Services.AddSingleton<ReminderScheduler>();
        builder.Services.AddSingleton<ReminderNavigator>();
        builder.Services.AddSingleton<IAppInstallation, AppInstallation>();
        builder.Services.AddSingleton<ISecureStore, SecureStore>();
        builder.Services.AddSingleton<SyncFlow>();
#if ANDROID
        builder.Services.AddSingleton<IRestTimerPlatform, Platforms.Android.AndroidRestTimerPlatform>();
        builder.Services.AddSingleton<IFileExporter, Platforms.Android.AndroidFileExporter>();
        builder.Services.AddSingleton<IReminderPlatform, Platforms.Android.AndroidReminderPlatform>();
        builder.Services.AddSingleton(_ => Platforms.Android.HealthConnect.CreateProvider());
#elif IOS
        builder.Services.AddSingleton<IRestTimerPlatform, Platforms.iOS.IosRestTimerPlatform>();
        builder.Services.AddSingleton<IFileExporter, Platforms.iOS.IosFileExporter>();
        builder.Services.AddSingleton<IReminderPlatform, Platforms.iOS.IosReminderPlatform>();
        // HealthKit: depende de compilação e teste num Mac com Xcode (veja docs/integracoes-saude.md).
        builder.Services.AddSingleton<IHealthDataProvider>(new UnavailableHealthDataProvider(DataSource.HealthKit, "app Saúde",
            "A integração com o app Saúde ainda não está disponível nesta versão do GymTrack. Você pode importar a atividade por arquivo CSV."));
#else
#error O GymTrack só tem implementações de plataforma para Android e iOS.
#endif

        // Shell (um novo a cada entrada num perfil), páginas e ViewModels
        builder.Services.AddTransient<AppShell>();
        AddPage<StartPage, StartViewModel>(builder.Services);
        AddPage<ProfilesPage, ProfilesViewModel>(builder.Services);
        AddPage<ProfileEditPage, ProfileEditViewModel>(builder.Services);
        AddPage<ProfileUnlockPage, ProfileUnlockViewModel>(builder.Services);
        AddPage<DashboardPage, DashboardViewModel>(builder.Services);
        AddPage<ProgramsPage, ProgramsViewModel>(builder.Services);
        AddPage<ProgramDetailPage, ProgramDetailViewModel>(builder.Services);
        AddPage<ProgramEditPage, ProgramEditViewModel>(builder.Services);
        AddPage<TemplateEditPage, TemplateEditViewModel>(builder.Services);
        AddPage<TemplateVersionsPage, TemplateVersionsViewModel>(builder.Services);
        AddPage<ExercisesPage, ExercisesViewModel>(builder.Services);
        AddPage<ExerciseDetailPage, ExerciseDetailViewModel>(builder.Services);
        AddPage<ExerciseEditPage, ExerciseEditViewModel>(builder.Services);
        AddPage<ExercisePickerPage, ExercisePickerViewModel>(builder.Services);
        AddPage<SessionPage, SessionViewModel>(builder.Services);
        AddPage<SessionSummaryPage, SessionSummaryViewModel>(builder.Services);
        AddPage<HistoryPage, HistoryViewModel>(builder.Services);
        AddPage<SessionDetailPage, SessionDetailViewModel>(builder.Services);
        AddPage<SessionComparePage, SessionCompareViewModel>(builder.Services);
        AddPage<ProgressPage, ProgressViewModel>(builder.Services);
        AddPage<ExerciseProgressPage, ExerciseProgressViewModel>(builder.Services);
        AddPage<WeightEntryPage, WeightEntryViewModel>(builder.Services);
        AddPage<WeightHistoryPage, WeightHistoryViewModel>(builder.Services);
        AddPage<DailyGoalsPage, DailyGoalsViewModel>(builder.Services);
        AddPage<HomeCustomizePage, HomeCustomizeViewModel>(builder.Services);
        AddPage<ReportsPage, ReportsViewModel>(builder.Services);
        AddPage<RemindersPage, RemindersViewModel>(builder.Services);
        AddPage<MeasurementsPage, MeasurementsViewModel>(builder.Services);
        AddPage<MeasurementEntryPage, MeasurementEntryViewModel>(builder.Services);
        AddPage<ProgressPhotosPage, ProgressPhotosViewModel>(builder.Services);
        AddPage<ProgressPhotoPage, ProgressPhotoViewModel>(builder.Services);
        AddPage<PhotoComparePage, PhotoCompareViewModel>(builder.Services);
        AddPage<ActivityDayPage, ActivityDayViewModel>(builder.Services);
        AddPage<ActivitySessionPage, ActivitySessionViewModel>(builder.Services);
        AddPage<HealthIntegrationPage, HealthIntegrationViewModel>(builder.Services);
        AddPage<FoodDiaryPage, FoodDiaryViewModel>(builder.Services);
        AddPage<FoodsPage, FoodsViewModel>(builder.Services);
        AddPage<FoodEditPage, FoodEditViewModel>(builder.Services);
        AddPage<FoodEntryPage, FoodEntryViewModel>(builder.Services);
        AddPage<MealsPage, MealsViewModel>(builder.Services);
        AddPage<NutritionDetailsPage, NutritionDetailsViewModel>(builder.Services);
        AddPage<HydrationPage, HydrationViewModel>(builder.Services);
        AddPage<EnergyBalancePage, EnergyBalanceViewModel>(builder.Services);
        AddPage<RecoveryPage, RecoveryViewModel>(builder.Services);
        AddPage<ExerciseSubstitutePage, ExerciseSubstituteViewModel>(builder.Services);
        AddPage<CalculatorsPage, CalculatorsViewModel>(builder.Services);
        AddPage<CyclesPage, CyclesViewModel>(builder.Services);
        AddPage<CycleDetailPage, CycleDetailViewModel>(builder.Services);
        AddPage<CycleEditPage, CycleEditViewModel>(builder.Services);
        AddPage<ProfileSummaryPage, ProfileSummaryViewModel>(builder.Services);
        AddPage<SyncPage, SyncViewModel>(builder.Services);
        AddPage<SettingsPage, SettingsViewModel>(builder.Services);
        AddPage<ImageViewerPage, ImageViewerViewModel>(builder.Services);

#if DEBUG
        builder.Logging.AddDebug();
#endif
        return builder.Build();
    }

    /// <summary>Endereço do servidor gravado pelo build (GymTrackSyncServer no csproj), ou nulo sem sincronização.</summary>
    private static Uri? SyncServer()
    {
#if GYMTRACK_SYNC
        return SyncOptions.ParseServer(typeof(MauiProgram).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "GymTrackSyncServer")?.Value);
#else
        return null;
#endif
    }

    private static void AddPage<TPage, TViewModel>(IServiceCollection services)
        where TPage : Page
        where TViewModel : class
    {
        services.AddTransient<TPage>();
        services.AddTransient<TViewModel>();
    }
}
