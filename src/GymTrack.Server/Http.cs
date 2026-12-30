using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using GymTrack.Application.Sync;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.Options;

namespace GymTrack.Server;

/// <summary>Respostas de erro no formato do contrato: {"error": código, "message": texto}.</summary>
internal static class ApiResults
{
    public const string RateLimitedMessage = "Muitas requisições: tente de novo mais tarde.";

    public static IResult Error(int status, string code, string message) =>
        Results.Json(new SyncApiError(code, message), SyncApiJson.Default.SyncApiError, statusCode: status);

    public static IResult Invalid(string message) => Error(StatusCodes.Status400BadRequest, SyncApiErrors.InvalidRequest, message);

    public static Task WriteAsync(HttpContext http, int status, string code, string message)
    {
        http.Response.StatusCode = status;
        return http.Response.WriteAsJsonAsync(new SyncApiError(code, message), SyncApiJson.Default.SyncApiError);
    }

    public static void SetRetryAfter(HttpContext http, RateLimitLease lease)
    {
        if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
            http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>Tamanho máximo do corpo numa rota (o roteamento repassa ao Kestrel; o Content-Length é conferido antes da leitura).</summary>
internal sealed record BodyLimit(long? MaxRequestBodySize) : IRequestSizeLimitMetadata;

internal static class ClientAddress
{
    /// <summary>
    /// Chave dos limites por IP: o endereço, com o IPv6 agrupado pela rede /64 (que uma pessoa costuma receber inteira).
    /// Fica só na memória do servidor, para os limites: nunca vai para o banco nem para os registros.
    /// </summary>
    public static string Key(HttpContext http) => Key(http.Connection.RemoteIpAddress);

    public static string Key(IPAddress? ip)
    {
        if (ip is null) return "-";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != AddressFamily.InterNetworkV6) return ip.ToString();
        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }

    /// <summary>
    /// Lê o valor de um cabeçalho de um IP só (o de <see cref="SyncServerOptions.ClientIpHeader"/>). Aceita um IPv4 com os
    /// quatro números ou um IPv6; recusa listas, nomes e as formas curtas que o .NET também entenderia ("10.1", "167772161").
    /// </summary>
    public static bool TryParseSingle(string? value, [NotNullWhen(true)] out IPAddress? ip)
    {
        ip = null;
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Contains(',')) return false;
        var complete = text.Contains(':') || text.Count(c => c == '.') == 3;
        return complete && IPAddress.TryParse(text, out ip);
    }
}

/// <summary>
/// Põe como IP de origem o do cabeçalho da borda (<see cref="SyncServerOptions.ClientIpHeader"/>). No Render, o
/// X-Forwarded-For junta o que o cliente escreveu, o IP dele e os saltos da Cloudflare e do próprio Render, e o último é
/// sempre o do proxy interno: os limites por IP valeriam para todos juntos. Sem um IP válido no cabeçalho, fica o endereço
/// da conexão, e esses pedidos contam juntos nos limites (nunca escapam deles). O aviso no registro sai no máximo uma vez
/// por hora e não leva o valor do cabeçalho nem IP nenhum.
/// </summary>
internal sealed class ClientIpHeader(string header, TimeProvider time, ILogger<ClientIpHeader> log)
{
    private static readonly long WarningInterval = TimeSpan.FromHours(1).Ticks;
    private long _lastWarning = long.MinValue;

    public Task InvokeAsync(HttpContext http, RequestDelegate next)
    {
        var values = http.Request.Headers[header];
        if (values.Count == 1 && ClientAddress.TryParseSingle(values[0], out var ip))
            http.Connection.RemoteIpAddress = ip;
        else if (!http.Request.Path.StartsWithSegments("/health")) // a verificação da hospedagem não passa pela borda
            Warn();
        return next(http);
    }

    private void Warn()
    {
        var now = time.GetUtcNow().UtcTicks;
        var last = Interlocked.Read(ref _lastWarning);
        if (last != long.MinValue && now - last < WarningInterval) return;
        if (Interlocked.CompareExchange(ref _lastWarning, now, last) != last) return;
        log.LogWarning("Pedido sem um IP válido no cabeçalho {Header}: os limites por IP usam o endereço da conexão. Confira " +
                       "Sync:ClientIpHeader (este aviso se repete no máximo uma vez por hora).", header);
    }
}

/// <summary>
/// Limites que não dependem do IP: requisições por conta (contadas depois da autenticação) e contas novas no total.
/// Ficam na memória (uma instância do servidor); reiniciar o servidor zera as contagens.
/// </summary>
internal sealed class RateLimits : IDisposable
{
    public RateLimits(IOptions<SyncServerOptions> options)
    {
        var o = options.Value;
        PerAccount = PartitionedRateLimiter.Create<string, string>(account =>
            RateLimitPartition.GetFixedWindowLimiter(account, _ => Window(o.RequestsPerAccountPerHour, TimeSpan.FromHours(1))));
        NewAccounts = new FixedWindowRateLimiter(Window(o.NewAccountsPerDay, TimeSpan.FromDays(1)));
    }

    public PartitionedRateLimiter<string> PerAccount { get; }

    public RateLimiter NewAccounts { get; }

    public static FixedWindowRateLimiterOptions Window(int permits, TimeSpan window) => new()
    {
        PermitLimit = Math.Max(1, permits), Window = window, QueueLimit = 0, AutoReplenishment = true
    };

    public void Dispose()
    {
        PerAccount.Dispose();
        NewAccounts.Dispose();
    }
}

/// <summary>Limite por conta nas rotas autenticadas.</summary>
internal sealed class AccountRateLimitFilter(RateLimits limits) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        using var lease = limits.PerAccount.AttemptAcquire(http.User.AccountId().ToString("N"));
        if (!lease.IsAcquired)
        {
            ApiResults.SetRetryAfter(http, lease);
            return ApiResults.Error(StatusCodes.Status429TooManyRequests, SyncApiErrors.RateLimited, ApiResults.RateLimitedMessage);
        }
        return await next(context);
    }
}
