using GymTrack.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace GymTrack.Application;

public static class DependencyInjection
{
    /// <summary>Serviços de aplicação (sem estado — cada operação abre sua própria unidade de trabalho).</summary>
    public static IServiceCollection AddGymTrackApplication(this IServiceCollection services)
    {
        services.AddSingleton<SettingsService>();
        services.AddSingleton<PersonalRecordService>();
        services.AddSingleton<ExerciseService>();
        services.AddSingleton<ProgramService>();
        services.AddSingleton<TemplateService>();
        services.AddSingleton<SessionService>();
        services.AddSingleton<HistoryService>();
        services.AddSingleton<ProgressService>();
        services.AddSingleton<DashboardService>();
        services.AddSingleton<SampleDataService>();
        services.AddSingleton<CsvExportService>();
        return services;
    }
}
