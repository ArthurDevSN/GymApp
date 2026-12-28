using GymTrack.Application.Sync;

namespace GymTrack.Server;

/// <summary>
/// Configuração do servidor (seção "Sync"). As conexões ficam em ConnectionStrings: "Sync" (a da API; no Neon, a com
/// pooler) e "SyncMigrations" (a direta, só para aplicar migrações). Nenhum segredo fica no repositório: tudo chega por
/// variáveis de ambiente (por exemplo, ConnectionStrings__Sync).
/// </summary>
public sealed class SyncServerOptions
{
    public const string Section = "Sync";

    /// <summary>Recusa requisições sem HTTPS (menos /health, usado pela hospedagem).</summary>
    public bool RequireHttps { get; set; } = true;

    /// <summary>Atrás de um proxy que só ele alcança o app (Azure App Service): usa X-Forwarded-For e X-Forwarded-Proto.</summary>
    public bool BehindProxy { get; set; }

    public long QuotaBytes { get; set; } = SyncApi.QuotaBytes;

    /// <summary>Documentos por conta: limita o espaço gasto com linhas pequenas, que a cota em bytes quase não conta.</summary>
    public int MaxDocuments { get; set; } = 250_000;

    public int MaxDevices { get; set; } = SyncApi.MaxDevices;

    /// <summary>Conta sem nenhum acesso por esse tempo é excluída com tudo o que guarda (0 = nunca).</summary>
    public int InactiveAccountDays { get; set; } = 365;

    /// <summary>Faz a limpeza das contas inativas uma vez por dia enquanto o servidor está no ar.</summary>
    public bool PurgeEnabled { get; set; } = true;

    /// <summary>Contas novas por IP a cada 24 horas (decisão D22).</summary>
    public int NewAccountsPerIpPerDay { get; set; } = 5;

    /// <summary>Contas novas no total (todos os IPs) a cada 24 horas: protege o espaço do banco gratuito.</summary>
    public int NewAccountsPerDay { get; set; } = 200;

    /// <summary>Entradas e exclusões de conta (com o segredo de acesso) por IP a cada hora.</summary>
    public int CredentialAttemptsPerIpPerHour { get; set; } = 30;

    /// <summary>Requisições de sincronização por conta a cada hora.</summary>
    public int RequestsPerAccountPerHour { get; set; } = 600;

    /// <summary>Teto geral por IP a cada hora, para qualquer rota.</summary>
    public int RequestsPerIpPerHour { get; set; } = 1200;
}
