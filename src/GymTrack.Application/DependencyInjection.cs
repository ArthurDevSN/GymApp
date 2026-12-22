using GymTrack.Application.Abstractions;
using GymTrack.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace GymTrack.Application;

public static class DependencyInjection
{
    /// <summary>Serviços de aplicação (sem estado — cada operação abre sua própria unidade de trabalho).</summary>
    public static IServiceCollection AddGymTrackApplication(this IServiceCollection services)
    {
        services.AddSingleton<CurrentProfile>();
        services.AddSingleton<ICurrentProfile>(sp => sp.GetRequiredService<CurrentProfile>());
        services.AddSingleton<SettingsService>();
        services.AddSingleton<ProfileSession>();
        services.AddSingleton<ProfileService>();
        services.AddSingleton<PersonalRecordService>();
        services.AddSingleton<ExerciseService>();
        services.AddSingleton<ProgramService>();
        services.AddSingleton<TemplateService>();
        services.AddSingleton<SessionService>();
        services.AddSingleton<HistoryService>();
        services.AddSingleton<ProgressService>();
        services.AddSingleton<MuscleRecoveryService>();
        services.AddSingleton<TrainingIntelligenceService>();
        services.AddSingleton<CycleService>();
        services.AddSingleton<BodyMeasurementService>();
        services.AddSingleton<BodyCircumferenceService>();
        services.AddSingleton<ProgressPhotoService>();
        services.AddSingleton<DashboardService>();
        services.AddSingleton<SampleDataService>();
        services.AddSingleton<CsvExportService>();
        services.AddSingleton<ReportService>();
        services.AddSingleton<ReminderService>();
        services.AddSingleton<ActivityService>();
        services.AddSingleton<ActivityImportService>();
        services.AddSingleton<FoodService>();
        services.AddSingleton<NutritionService>();
        services.AddSingleton<HydrationService>();
        services.AddSingleton<EnergyService>();
        // Depende da plataforma de saúde (IHealthDataProvider) e da instalação (IAppInstallation), registradas por cada app.
        services.AddSingleton<HealthSyncService>();
        return services;
    }
}
