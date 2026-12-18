using GymTrack.Infrastructure.Media;
using GymTrack.Infrastructure.Seed;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.Infrastructure.Persistence;

/// <summary>
/// A atualização do banco falhou ou não passou na verificação (chaves estrangeiras, integridade ou contagem de linhas).
/// O app não abre o banco, nem nas aberturas seguintes, até a cópia feita antes da atualização ser restaurada.
/// </summary>
public sealed class DatabaseUpgradeException(string message, string? backupPath, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Cópia do banco feita antes de migrar (VACUUM INTO).</summary>
    public string? BackupPath { get; } = backupPath;
}

/// <summary>
/// Inicializa o banco: aplica migrações (com cópia de segurança prévia do banco existente e verificação
/// depois de migrar), configura o modo WAL e popula/atualiza a biblioteca de exercícios.
/// </summary>
public sealed class DatabaseInitializer(IDbContextFactory<GymTrackDbContext> factory, StorageOptions options, ExerciseLibrarySeeder seeder)
{
    private const int KeepMigrationBackups = 3;
    private const int KeepFailedDatabases = 2;

    /// <summary>
    /// Marca de atualização que falhou, ao lado do banco (mensagem e caminho da cópia). Enquanto existir, o banco não é
    /// aberto: tentar de novo sobre um banco atualizado pela metade faria novas cópias dele e descartaria a cópia boa.
    /// </summary>
    private string FailedUpgradeMarker => Path.GetFullPath(options.DatabasePath) + ".atualizacao-falhou";

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.DatabasePath))!);
        Directory.CreateDirectory(options.MediaRootPath);
        Directory.CreateDirectory(options.BackupsPath);
        ThrowIfPreviousUpgradeFailed();

        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);

            var applied = (await db.Database.GetAppliedMigrationsAsync(ct)).ToList();
            var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
            string? backup = null;
            Dictionary<string, long>? before = null;
            if (applied.Count > 0 && pending.Count > 0)
            {
                backup = await BackupBeforeMigrationAsync(db, applied[^1], ct);
                before = await CountRowsAsync(db, ct);
            }

            try
            {
                try
                {
                    await db.Database.MigrateAsync(ct);
                }
                catch (Exception ex) when (before is not null && ex is not OperationCanceledException)
                {
                    // Banco existente: a cópia feita acima permite voltar ao estado anterior.
                    throw new DatabaseUpgradeException("Não foi possível atualizar o banco de dados para esta versão do app.", backup, ex);
                }
                if (before is not null)
                    await VerifyUpgradeAsync(db, before, backup, ct);
            }
            catch (DatabaseUpgradeException ex)
            {
                WriteFailedUpgradeMarker(ex);
                throw;
            }
            await seeder.SeedAsync(db, ct);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// Substitui o banco pela cópia feita antes da atualização (depois de uma <see cref="DatabaseUpgradeException"/>).
    /// O banco atual é guardado ao lado, com o sufixo ".falhou", para análise (ficam os 2 mais recentes).
    /// A próxima inicialização tenta atualizar a cópia de novo.
    /// </summary>
    public async Task RestorePreMigrationBackupAsync(string backupPath, CancellationToken ct = default)
    {
        if (!File.Exists(backupPath)) throw new FileNotFoundException("Cópia do banco não encontrada.", backupPath);
        await Task.Run(() =>
        {
            SqliteConnection.ClearAllPools();
            var database = Path.GetFullPath(options.DatabasePath);
            var failed = UniquePath(database + ".", ".falhou");
            if (File.Exists(database)) File.Move(database, failed);
            foreach (var suffix in new[] { "-wal", "-shm" })
                if (File.Exists(database + suffix)) File.Delete(database + suffix);
            File.Copy(backupPath, database);
            if (File.Exists(FailedUpgradeMarker)) File.Delete(FailedUpgradeMarker);

            var folder = new DirectoryInfo(Path.GetDirectoryName(database)!);
            foreach (var old in folder.GetFiles(Path.GetFileName(database) + ".*.falhou")
                         .OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(KeepFailedDatabases))
                old.Delete();
        }, ct);
    }

    private void WriteFailedUpgradeMarker(DatabaseUpgradeException ex)
    {
        try
        {
            File.WriteAllLines(FailedUpgradeMarker, [ex.Message.ReplaceLineEndings(" "), ex.BackupPath ?? ""]);
        }
        catch (Exception markerError) when (markerError is IOException or UnauthorizedAccessException)
        {
            // Sem espaço ou sem permissão: o erro original continua sendo o que o usuário vê.
        }
    }

    /// <summary>Caminho com data e hora (UTC) que ainda não existe, mesmo com tentativas no mesmo segundo.</summary>
    private static string UniquePath(string prefix, string extension)
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", System.Globalization.CultureInfo.InvariantCulture);
        var path = prefix + stamp + extension;
        for (var i = 2; File.Exists(path); i++) path = $"{prefix}{stamp}-{i}{extension}";
        return path;
    }

    /// <summary>Atualização que falhou numa abertura anterior: o banco continua fechado até a cópia ser restaurada.</summary>
    private void ThrowIfPreviousUpgradeFailed()
    {
        if (!File.Exists(FailedUpgradeMarker)) return;
        var lines = File.ReadAllLines(FailedUpgradeMarker);
        var message = lines.Length > 0 && !string.IsNullOrWhiteSpace(lines[0])
            ? lines[0]
            : "Não foi possível atualizar o banco de dados para esta versão do app.";
        var backup = lines.Length > 1 && !string.IsNullOrWhiteSpace(lines[1]) ? lines[1] : null;
        throw new DatabaseUpgradeException(message, backup);
    }

    /// <summary>Linhas de cada tabela existente (antes de migrar), para conferir que nada se perdeu.</summary>
    private static async Task<Dictionary<string, long>> CountRowsAsync(GymTrackDbContext db, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        var tables = new List<string>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' AND name NOT LIKE '__EF%';";
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) tables.Add(reader.GetString(0));
        }
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM \"{table.Replace("\"", "\"\"")}\";";
            counts[table] = Convert.ToInt64(await command.ExecuteScalarAsync(ct));
        }
        return counts;
    }

    /// <summary>Depois de migrar: chaves estrangeiras, integridade e as mesmas linhas em cada tabela que já existia.</summary>
    private static async Task VerifyUpgradeAsync(GymTrackDbContext db, Dictionary<string, long> before, string? backup, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA foreign_key_check;";
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
                throw new DatabaseUpgradeException($"A atualização do banco deixou referências inválidas (tabela {reader.GetString(0)}).", backup);
        }
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA integrity_check;";
            var result = Convert.ToString(await command.ExecuteScalarAsync(ct));
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new DatabaseUpgradeException("A verificação de integridade do banco falhou depois da atualização.", backup);
        }
        var after = await CountRowsAsync(db, ct);
        foreach (var (table, count) in before)
        {
            if (!after.TryGetValue(table, out var now)) now = -1;
            // Única linha que uma migração acrescenta a uma tabela existente: o estado do aparelho, se faltava.
            var createdDeviceRow = table == "UserSettings" && count == 0 && now == 1;
            if (now != count && !createdDeviceRow)
                throw new DatabaseUpgradeException($"A atualização do banco alterou a quantidade de registros (tabela {table}).", backup);
        }
    }

    /// <summary>Cópia consistente do banco (VACUUM INTO) antes de alterar o schema.</summary>
    private async Task<string> BackupBeforeMigrationAsync(GymTrackDbContext db, string currentMigration, CancellationToken ct)
    {
        var folder = Path.Combine(options.BackupsPath, "pre-migration");
        Directory.CreateDirectory(folder);
        var target = UniquePath(Path.Combine(folder, $"gymtrack-{currentMigration}-"), ".db3");
        var literal = target.Replace("'", "''");
#pragma warning disable EF1002 // caminho controlado pelo app, com aspas escapadas
        await db.Database.ExecuteSqlRawAsync($"VACUUM INTO '{literal}';", ct);
#pragma warning restore EF1002

        foreach (var old in new DirectoryInfo(folder).GetFiles("*.db3").OrderByDescending(f => f.CreationTimeUtc).Skip(KeepMigrationBackups))
            old.Delete();
        return target;
    }
}
