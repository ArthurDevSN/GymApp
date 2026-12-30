using System.Text.RegularExpressions;
using GymTrack.Server.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace GymTrack.Server;

/// <summary>
/// Preparação do banco, fora da API (comando "migrate"): aplica as migrações com o dono das tabelas, pela conexão direta,
/// e dá ao papel da API só o que ela usa: ler e gravar as três tabelas. Com esse papel, a API não consegue criar, alterar
/// nem apagar tabelas, nem ler outras.
/// </summary>
internal static partial class DatabaseSetup
{
    public static readonly string[] Tables = ["accounts", "devices", "documents"];

    /// <summary>
    /// A conexão como o servidor a usa (na API e no migrate): sem a cifra GSS do Kerberos, que o Neon não oferece. No
    /// padrão do Npgsql (Prefer), ele tentaria carregar a libgssapi_krb5, que a imagem mínima não tem, e escreveria um erro
    /// no registro a cada partida. Quem pedir Require na conexão continua com Require.
    /// </summary>
    public static string ForServer(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (builder.GssEncryptionMode == GssEncryptionMode.Prefer) builder.GssEncryptionMode = GssEncryptionMode.Disable;
        return builder.ConnectionString;
    }

    /// <summary>Aplica as migrações pendentes e devolve os nomes delas.</summary>
    public static async Task<IReadOnlyList<string>> MigrateAsync(string connectionString, CancellationToken ct = default)
    {
        await using var db = new SyncDbContext(new DbContextOptionsBuilder<SyncDbContext>().UseNpgsql(connectionString).Options);
        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
        await db.Database.MigrateAsync(ct);
        return pending;
    }

    /// <summary>
    /// Permissões mínimas do papel da API (repetir depois de cada migração; refazer não muda nada). O papel precisa já
    /// existir, sem atributos de administração e sem pertencer a outros papéis: no Neon, crie-o por SQL, porque os
    /// papéis criados pelo console entram no neon_superuser.
    /// </summary>
    public static async Task GrantApiRoleAsync(string connectionString, string role, CancellationToken ct = default)
    {
        if (!RoleName().IsMatch(role))
            throw new InvalidOperationException("Nome de papel inválido: use só letras minúsculas, números e _.");

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using (var check = new NpgsqlCommand("""
            SELECT r.rolsuper OR r.rolcreaterole OR r.rolcreatedb OR r.rolbypassrls OR r.rolreplication,
                   r.rolname = current_user,
                   EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.member = r.oid)
            FROM pg_roles r WHERE r.rolname = $1
            """, connection))
        {
            check.Parameters.Add(new NpgsqlParameter { Value = role });
            await using var reader = await check.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                throw new InvalidOperationException($"O papel {role} não existe: crie-o antes (veja docs/sincronizacao.md).");
            if (reader.GetBoolean(1))
                throw new InvalidOperationException($"O papel da API ({role}) precisa ser outro, diferente do dono das tabelas.");
            if (reader.GetBoolean(0) || reader.GetBoolean(2))
                throw new InvalidOperationException(
                    $"O papel {role} tem permissões demais (atributos de administração ou participação em outros papéis): " +
                    "crie um papel só com LOGIN.");
        }

        var quoted = '"' + role + '"';
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using (var grant = new NpgsqlCommand($"""
            REVOKE ALL ON ALL TABLES IN SCHEMA public FROM {quoted};
            REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM {quoted};
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE {string.Join(", ", Tables)} TO {quoted};
            """, connection, tx))
        {
            await grant.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    [GeneratedRegex("^[a-z_][a-z0-9_]{0,62}$")]
    private static partial Regex RoleName();
}
