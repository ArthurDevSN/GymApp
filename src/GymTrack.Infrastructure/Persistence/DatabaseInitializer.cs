using GymTrack.Infrastructure.Media;
using GymTrack.Infrastructure.Seed;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.Infrastructure.Persistence;

/// <summary>
/// Inicializa o banco: aplica migrações (com cópia de segurança prévia do banco existente),
/// configura o modo WAL e popula/atualiza a biblioteca de exercícios.
/// </summary>
public sealed class DatabaseInitializer(IDbContextFactory<GymTrackDbContext> factory, StorageOptions options, ExerciseLibrarySeeder seeder)
{
    private const int KeepMigrationBackups = 3;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.DatabasePath))!);
        Directory.CreateDirectory(options.MediaRootPath);
        Directory.CreateDirectory(options.BackupsPath);

        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);

            var applied = (await db.Database.GetAppliedMigrationsAsync(ct)).ToList();
            var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
            if (applied.Count > 0 && pending.Count > 0)
                await BackupBeforeMigrationAsync(db, applied[^1], ct);

            await db.Database.MigrateAsync(ct);
            await seeder.SeedAsync(db, ct);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>Cópia consistente do banco (VACUUM INTO) antes de alterar o schema.</summary>
    private async Task BackupBeforeMigrationAsync(GymTrackDbContext db, string currentMigration, CancellationToken ct)
    {
        var folder = Path.Combine(options.BackupsPath, "pre-migration");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, $"gymtrack-{currentMigration}-{DateTime.UtcNow:yyyyMMddHHmmss}.db3");
        var literal = target.Replace("'", "''");
#pragma warning disable EF1002 // caminho controlado pelo app, com aspas escapadas
        await db.Database.ExecuteSqlRawAsync($"VACUUM INTO '{literal}';", ct);
#pragma warning restore EF1002

        foreach (var old in new DirectoryInfo(folder).GetFiles("*.db3").OrderByDescending(f => f.CreationTimeUtc).Skip(KeepMigrationBackups))
            old.Delete();
    }
}
