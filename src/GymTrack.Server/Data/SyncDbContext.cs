using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace GymTrack.Server.Data;

/// <summary>
/// Banco do servidor: três tabelas. Nada aqui é legível sem a chave da conta, que nunca sai dos aparelhos: o
/// identificador da conta e os dos documentos são derivados dela, o segredo de acesso e os tokens são guardados só como
/// hash e o conteúdo dos documentos (e o nome dos aparelhos) é cifrado pelo app. Também não há IP nem registro de acessos,
/// só a data do último acesso, usada para excluir contas abandonadas.
/// </summary>
public sealed class SyncDbContext(DbContextOptions<SyncDbContext> options) : DbContext(options)
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<StoredDocument> Documents => Set<StoredDocument>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Account>(e =>
        {
            e.ToTable("accounts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.PublicId).HasColumnName("public_id").HasMaxLength(32).IsRequired();
            e.Property(x => x.AuthHash).HasColumnName("auth_hash").IsRequired();
            e.Property(x => x.LastVersion).HasColumnName("last_version");
            e.Property(x => x.BytesUsed).HasColumnName("bytes_used");
            e.Property(x => x.DocumentCount).HasColumnName("document_count");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.LastSeenAt).HasColumnName("last_seen_at");
            e.HasIndex(x => x.PublicId).IsUnique().HasDatabaseName("ux_accounts_public_id");
            e.HasIndex(x => x.LastSeenAt).HasDatabaseName("ix_accounts_last_seen_at");
        });

        model.Entity<Device>(e =>
        {
            e.ToTable("devices");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.AccountId).HasColumnName("account_id");
            e.Property(x => x.TokenHash).HasColumnName("token_hash").IsRequired();
            e.Property(x => x.Label).HasColumnName("label");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.LastSeenAt).HasColumnName("last_seen_at");
            e.HasIndex(x => x.TokenHash).IsUnique().HasDatabaseName("ux_devices_token_hash");
            e.HasIndex(x => x.AccountId).HasDatabaseName("ix_devices_account_id");
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<StoredDocument>(e =>
        {
            e.ToTable("documents");
            e.HasKey(x => new { x.AccountId, x.DocId });
            e.Property(x => x.AccountId).HasColumnName("account_id");
            e.Property(x => x.DocId).HasColumnName("doc_id").HasMaxLength(22);
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.Payload).HasColumnName("payload").IsRequired();
            e.Property(x => x.Size).HasColumnName("size");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            // Cada gravação recebe a versão seguinte da conta: o índice serve à leitura por cursor e garante a ordem.
            e.HasIndex(x => new { x.AccountId, x.Version }).IsUnique().HasDatabaseName("ux_documents_account_version");
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>Conta de sincronização. O <see cref="Id"/> é também a "época" que o app guarda junto com o cursor.</summary>
public sealed class Account
{
    public Guid Id { get; set; }

    /// <summary>Identificador derivado da chave da conta (32 caracteres hexadecimais).</summary>
    public string PublicId { get; set; } = "";

    /// <summary>SHA-256 do segredo de acesso (32 bytes aleatórios: um hash rápido basta).</summary>
    public byte[] AuthHash { get; set; } = [];

    /// <summary>Última versão dada a um documento da conta.</summary>
    public long LastVersion { get; set; }

    public long BytesUsed { get; set; }
    public int DocumentCount { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Último acesso (atualizado no máximo uma vez por hora).</summary>
    public DateTime LastSeenAt { get; set; }
}

public sealed class Device
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Account Account { get; set; } = null!;

    /// <summary>SHA-256 do token do aparelho.</summary>
    public byte[] TokenHash { get; set; } = [];

    /// <summary>Nome do aparelho, cifrado pelo app (o servidor não sabe ler).</summary>
    public byte[]? Label { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
}

/// <summary>Última versão de um documento: um envelope cifrado (inclusive as exclusões, que também são envelopes).</summary>
public sealed class StoredDocument
{
    public Guid AccountId { get; set; }
    public string DocId { get; set; } = "";
    public long Version { get; set; }
    public byte[] Payload { get; set; } = [];
    public int Size { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Para "dotnet ef migrations add" (não conecta a nenhum banco).</summary>
public sealed class SyncDbContextDesignFactory : IDesignTimeDbContextFactory<SyncDbContext>
{
    public SyncDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SyncDbContext>().UseNpgsql("Host=localhost;Database=gymtrack_design").Options);
}
