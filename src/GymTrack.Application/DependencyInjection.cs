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
        services.AddSingleton<BodyMeasurementService>();
        services.AddSingleton<DashboardService>();
        services.AddSingleton<SampleDataService>();
        services.AddSingleton<CsvExportService>();
        return services;
    }
}
