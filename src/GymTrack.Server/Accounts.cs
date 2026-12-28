using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using GymTrack.Application.Sync;
using GymTrack.Server.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace GymTrack.Server;

/// <summary>Segredos que chegam ao servidor: guardados só como SHA-256 (são 32 bytes aleatórios; um hash lento não ajudaria).</summary>
internal static class Secrets
{
    public static byte[] Hash(ReadOnlySpan<byte> secret) => SHA256.HashData(secret);

    /// <summary>Token novo de aparelho: o texto vai para o app; o servidor guarda só o hash.</summary>
    public static (string Token, byte[] Hash) NewToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return (Base64Url.EncodeToString(bytes), Hash(bytes));
    }
}

/// <summary>Contas e aparelhos: criar, entrar, listar, desconectar, excluir e limpar as abandonadas.</summary>
internal sealed class AccountService(SyncDbContext db, TimeProvider time, IOptions<SyncServerOptions> options)
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>Cria a conta com o primeiro aparelho. Nulo se já existe uma conta com esse identificador.</summary>
    public async Task<SyncSessionResponse?> CreateAsync(string publicId, byte[] authSecret, byte[]? label, CancellationToken ct)
    {
        if (await db.Accounts.AnyAsync(a => a.PublicId == publicId, ct)) return null;
        var now = Now;
        var account = new Account
        {
            Id = Guid.CreateVersion7(), PublicId = publicId, AuthHash = Secrets.Hash(authSecret), CreatedAt = now, LastSeenAt = now
        };
        db.Accounts.Add(account);
        var (token, device) = NewDevice(account.Id, label, now);
        db.Devices.Add(device);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return null; // criada ao mesmo tempo por outro aparelho
        }
        return new SyncSessionResponse(token, device.Id, account.Id);
    }

    /// <summary>
    /// Entra na conta e registra um aparelho novo. No limite de aparelhos, sai o usado há mais tempo: ele guarda a chave e
    /// entra de novo quando voltar. Nulo se o identificador ou o segredo não conferem.
    /// </summary>
    public async Task<SyncSessionResponse?> SignInAsync(string publicId, byte[] authSecret, byte[]? label, CancellationToken ct)
    {
        var account = await FindAsync(publicId, authSecret, ct);
        if (account is null) return null;
        var now = Now;
        var devices = await db.Devices.Where(d => d.AccountId == account.Id)
            .OrderBy(d => d.LastSeenAt).ThenBy(d => d.CreatedAt).ThenBy(d => d.Id).Select(d => d.Id).ToListAsync(ct);
        var excess = devices.Count - (Math.Max(1, options.Value.MaxDevices) - 1);
        if (excess > 0)
        {
            var evicted = devices.Take(excess).ToList();
            await db.Devices.Where(d => evicted.Contains(d.Id)).ExecuteDeleteAsync(ct);
        }
        var (token, device) = NewDevice(account.Id, label, now);
        db.Devices.Add(device);
        account.LastSeenAt = now;
        await db.SaveChangesAsync(ct);
        return new SyncSessionResponse(token, device.Id, account.Id);
    }

    /// <summary>Exclui a conta com os aparelhos e os documentos. Falso se o identificador ou o segredo não conferem.</summary>
    public async Task<bool> DeleteAsync(string publicId, byte[] authSecret, CancellationToken ct)
    {
        var account = await FindAsync(publicId, authSecret, ct);
        if (account is null) return false;
        await db.Accounts.Where(a => a.Id == account.Id).ExecuteDeleteAsync(ct); // aparelhos e documentos saem em cascata
        return true;
    }

    public async Task<SyncAccountInfo?> GetAsync(Guid accountId, Guid currentDevice, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId, ct);
        if (account is null) return null;
        var devices = await db.Devices.AsNoTracking().Where(d => d.AccountId == accountId)
            .OrderBy(d => d.CreatedAt).ThenBy(d => d.Id)
            .Select(d => new SyncDeviceInfo(d.Id, d.Label, d.CreatedAt, d.LastSeenAt, d.Id == currentDevice))
            .ToListAsync(ct);
        return new SyncAccountInfo(account.Id, account.BytesUsed, options.Value.QuotaBytes, account.DocumentCount,
            account.CreatedAt, devices);
    }

    public async Task<bool> RevokeDeviceAsync(Guid accountId, Guid deviceId, CancellationToken ct) =>
        await db.Devices.Where(d => d.AccountId == accountId && d.Id == deviceId).ExecuteDeleteAsync(ct) > 0;

    /// <summary>Exclui as contas sem nenhum acesso no prazo configurado, com tudo o que guardam.</summary>
    public async Task<int> PurgeInactiveAsync(CancellationToken ct)
    {
        var days = options.Value.InactiveAccountDays;
        if (days <= 0) return 0;
        var cutoff = Now.AddDays(-days);
        return await db.Accounts.Where(a => a.LastSeenAt < cutoff).ExecuteDeleteAsync(ct);
    }

    private async Task<Account?> FindAsync(string publicId, byte[] authSecret, CancellationToken ct)
    {
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.PublicId == publicId, ct);
        var hash = Secrets.Hash(authSecret);
        return account is not null && CryptographicOperations.FixedTimeEquals(account.AuthHash, hash) ? account : null;
    }

    private static (string Token, Device Device) NewDevice(Guid accountId, byte[]? label, DateTime now)
    {
        var (token, hash) = Secrets.NewToken();
        return (token, new Device
        {
            Id = Guid.CreateVersion7(), AccountId = accountId, TokenHash = hash, Label = label, CreatedAt = now, LastSeenAt = now
        });
    }
}

/// <summary>
/// Autenticação pelo token do aparelho ("Authorization: Bearer"). Atualiza o último acesso do aparelho e da conta no
/// máximo uma vez por hora, para não gravar a cada requisição.
/// </summary>
internal sealed class DeviceTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    TimeProvider time)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "DeviceToken";
    public const string AccountClaim = "gymtrack:account";
    public const string DeviceClaim = "gymtrack:device";
    private const string Prefix = "Bearer ";
    private static readonly TimeSpan TouchInterval = TimeSpan.FromHours(1);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return AuthenticateResult.NoResult();
        var token = SyncApi.DecodeSecret(header[Prefix.Length..].Trim());
        if (token is null) return AuthenticateResult.Fail("Token em formato inválido.");

        // O banco só é aberto quando há token (pedidos sem ele, como a página de exclusão, não o acordam).
        var db = Context.RequestServices.GetRequiredService<SyncDbContext>();
        var hash = Secrets.Hash(token);
        var ct = Context.RequestAborted;
        var device = await db.Devices.AsNoTracking().Where(d => d.TokenHash == hash)
            .Select(d => new { d.Id, d.AccountId, d.LastSeenAt }).SingleOrDefaultAsync(ct);
        if (device is null) return AuthenticateResult.Fail("Token desconhecido.");

        var now = time.GetUtcNow().UtcDateTime;
        if (now - device.LastSeenAt >= TouchInterval)
        {
            await db.Devices.Where(d => d.Id == device.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.LastSeenAt, now), ct);
            await db.Accounts.Where(a => a.Id == device.AccountId).ExecuteUpdateAsync(s => s.SetProperty(a => a.LastSeenAt, now), ct);
        }

        var identity = new ClaimsIdentity(
            [new Claim(AccountClaim, device.AccountId.ToString()), new Claim(DeviceClaim, device.Id.ToString())], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        ApiResults.WriteAsync(Context, StatusCodes.Status401Unauthorized, SyncApiErrors.Unauthorized,
            "Token do aparelho ausente ou inválido: entre de novo com a chave da conta.");

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        ApiResults.WriteAsync(Context, StatusCodes.Status403Forbidden, SyncApiErrors.Unauthorized, "Acesso negado.");
}

internal static class ClaimsExtensions
{
    public static Guid AccountId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(DeviceTokenHandler.AccountClaim)!);

    public static Guid DeviceId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(DeviceTokenHandler.DeviceClaim)!);
}
