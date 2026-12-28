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
