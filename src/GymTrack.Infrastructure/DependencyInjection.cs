using GymTrack.Application.Abstractions;
using GymTrack.Application.Sync;
using GymTrack.Infrastructure.Backup;
using GymTrack.Infrastructure.Media;
using GymTrack.Infrastructure.Persistence;
using GymTrack.Infrastructure.Reports;
using GymTrack.Infrastructure.Seed;
using GymTrack.Infrastructure.Sync;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GymTrack.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddGymTrackInfrastructure(this IServiceCollection services, StorageOptions options)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = options.DatabasePath,
            ForeignKeys = true,
            Pooling = true
        }.ToString();

        services.AddSingleton(options);
        services.AddDbContextFactory<GymTrackDbContext>(o => o.UseSqlite(connectionString));
        services.AddSingleton<IUnitOfWorkFactory, UnitOfWorkFactory>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IMediaStorage, FileMediaStorage>();
        services.AddSingleton<IBackupService, BackupService>();
        services.AddSingleton<IReportPdfRenderer, ReportPdfRenderer>();
        services.AddSingleton<ISyncDocumentStore, SyncDocumentStore>();
        services.AddSingleton<ISyncApiClient>(sp => new SyncApiClient(sp.GetRequiredService<SyncOptions>()));
        services.AddSingleton<ExerciseLibrarySeeder>();
        services.AddSingleton<DatabaseInitializer>();
        return services;
    }
}
