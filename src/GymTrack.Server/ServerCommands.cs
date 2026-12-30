using Npgsql;

namespace GymTrack.Server;

/// <summary>Comandos de manutenção, rodados por quem publica o servidor (nunca pela API).</summary>
internal static class ServerCommands
{
    /// <summary>
    /// dotnet GymTrack.Server.dll migrate [--Sync:ApiRole=papel]. Usa ConnectionStrings:SyncMigrations, a conexão
    /// direta com o dono das tabelas (no Neon, o endereço sem "-pooler": o pooler não segura a trava das migrações).
    /// </summary>
    public static async Task<int> MigrateAsync(string[] args)
    {
        var configuration = Host.CreateApplicationBuilder(args).Configuration;
        var connection = configuration.GetConnectionString("SyncMigrations");
        if (string.IsNullOrWhiteSpace(connection))
        {
            connection = configuration.GetConnectionString("Sync");
            if (string.IsNullOrWhiteSpace(connection))
            {
                Console.Error.WriteLine("Defina ConnectionStrings:SyncMigrations (a conexão direta com o dono das tabelas).");
                return 1;
            }
            Console.WriteLine("Aviso: usando ConnectionStrings:Sync. No Neon, use a conexão direta (sem -pooler) em " +
                              "ConnectionStrings:SyncMigrations.");
        }

        try
        {
            connection = DatabaseSetup.ForServer(connection);
            var applied = await DatabaseSetup.MigrateAsync(connection);
            Console.WriteLine(applied.Count == 0
                ? "O banco já está na versão mais recente."
                : "Migrações aplicadas: " + string.Join(", ", applied) + ".");

            var role = configuration["Sync:ApiRole"];
            if (!string.IsNullOrWhiteSpace(role))
            {
                await DatabaseSetup.GrantApiRoleAsync(connection, role);
                Console.WriteLine($"Permissões mínimas dadas ao papel {role} (ler e gravar as tabelas {string.Join(", ", DatabaseSetup.Tables)}).");
            }
            else
            {
                Console.WriteLine("Sem Sync:ApiRole: as permissões do papel da API não foram alteradas.");
            }
            return 0;
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or ArgumentException)
        {
            // O EF embrulha as falhas de conexão numa mensagem genérica: mostra também a do Npgsql, que diz o motivo.
            Console.Error.WriteLine("Falha: " + e.Message);
            for (var inner = e.InnerException; inner is not null; inner = inner.InnerException)
                if (inner is NpgsqlException)
                {
                    Console.Error.WriteLine("Motivo: " + inner.Message);
                    break;
                }
            return 1;
        }
    }
}
