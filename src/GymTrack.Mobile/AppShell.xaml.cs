using GymTrack.Mobile.Views;

namespace GymTrack.Mobile;

/// <summary>
/// Abas e rotas do app com um perfil ativo. Cada entrada num perfil cria um AppShell novo (pilhas vazias, Início
/// do perfil); as telas de abertura (perfil, escolha, PIN) ficam fora dele.
/// </summary>
public partial class AppShell : Shell
{
    private static bool _routesRegistered;

    public AppShell(Services.ReminderNavigator reminders)
    {
        InitializeComponent();
        RegisterRoutes();
        // Aberto pelo toque num lembrete: a tela do assunto entra depois do Início do perfil.
        Loaded += (_, _) => Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(250), () => _ = reminders.OpenPendingAsync());
    }

    /// <summary>As rotas são globais: os AppShell criados nas trocas de perfil não as registram de novo.</summary>
    private static void RegisterRoutes()
    {
        if (_routesRegistered) return;
        _routesRegistered = true;
        foreach (var page in new[]
                 {
                     typeof(SettingsPage), typeof(ProgramDetailPage), typeof(ProgramEditPage), typeof(TemplateEditPage),
                     typeof(TemplateVersionsPage), typeof(ExerciseDetailPage), typeof(ExerciseEditPage), typeof(ExercisePickerPage),
                     typeof(SessionPage), typeof(SessionSummaryPage), typeof(SessionDetailPage), typeof(SessionComparePage),
                     typeof(ExerciseProgressPage), typeof(ImageViewerPage), typeof(ProfilesPage), typeof(ProfileEditPage),
                     typeof(ProfileUnlockPage), typeof(WeightEntryPage), typeof(WeightHistoryPage),
                     typeof(DailyGoalsPage), typeof(ProfileSummaryPage),
                     typeof(MeasurementsPage), typeof(MeasurementEntryPage), typeof(ProgressPhotosPage), typeof(ProgressPhotoPage),
                     typeof(PhotoComparePage), typeof(ActivityDayPage), typeof(ActivitySessionPage), typeof(HealthIntegrationPage),
                     typeof(FoodDiaryPage), typeof(FoodsPage), typeof(FoodEditPage), typeof(FoodEntryPage), typeof(MealsPage),
                     typeof(NutritionDetailsPage), typeof(HydrationPage), typeof(EnergyBalancePage), typeof(RecoveryPage),
                     typeof(ExerciseSubstitutePage), typeof(CalculatorsPage), typeof(CyclesPage), typeof(CycleDetailPage), typeof(CycleEditPage),
                     typeof(HomeCustomizePage), typeof(ReportsPage), typeof(RemindersPage), typeof(SyncPage)
                 })
            Routing.RegisterRoute(page.Name, page);
    }
}
