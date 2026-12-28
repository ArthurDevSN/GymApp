using System.Threading.RateLimiting;
using GymTrack.Application.Sync;
using GymTrack.Server.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace GymTrack.Server;

/// <summary>Monta o servidor: serviços, limites e a ordem dos middlewares.</summary>
internal static class SyncServer
{
    /// <summary>
    /// Política de conteúdo da página de exclusão (e de todas as respostas): só arquivos do próprio servidor, sem nada
    /// externo, sem formulários enviados a outro endereço e sem ser aberta dentro de outra página.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self'; " +
        "base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            // Rotas com corpo maior declaram BodyLimit (só o envio de documentos).
            k.Limits.MaxRequestBodySize = SyncEndpoints.DefaultBodyBytes;
        });

        var services = builder.Services;
        services.AddOptions<SyncServerOptions>()
            .Bind(builder.Configuration.GetSection(SyncServerOptions.Section))
            .Validate(o => o is { QuotaBytes: > 0, MaxDocuments: > 0, MaxDevices: > 0, InactiveAccountDays: >= 0 },
                "Configuração Sync inválida: cota, documentos e aparelhos precisam ser maiores que zero.")
            .ValidateOnStart();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<SyncDbContext>((sp, o) => o.UseNpgsql(ConnectionString(sp.GetRequiredService<IConfiguration>())));
        services.AddScoped<AccountService>();
        services.AddScoped<DocumentService>();
        services.AddSingleton<RateLimits>();
        services.AddHostedService<InactiveAccountPurge>();
        services.AddAuthentication(DeviceTokenHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, DeviceTokenHandler>(DeviceTokenHandler.SchemeName, null);
        services.AddAuthorization();
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>()
            .Configure<IOptions<SyncServerOptions>>((o, sync) => ConfigureRateLimits(o, sync.Value));
        services.AddHsts(o => o.MaxAge = TimeSpan.FromDays(365));

        var app = builder.Build();
        ConnectionString(app.Configuration); // falha já ao subir, e não no primeiro pedido
        var options = app.Services.GetRequiredService<IOptions<SyncServerOptions>>().Value;

        // Atrás do proxy da hospedagem, o IP e o esquema vêm dos cabeçalhos X-Forwarded-* (só o último salto, o do
        // proxy, conta: o que o cliente escrever antes é ignorado). Se a hospedagem já liga isso sozinha
        // (ASPNETCORE_FORWARDEDHEADERS_ENABLED), não repete, para não ler um salto a mais.
        if (options.BehindProxy && !app.Configuration.GetValue<bool>("FORWARDEDHEADERS_ENABLED"))
        {
            var forwarded = new ForwardedHeadersOptions
            {
                ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
                ForwardLimit = 1
            };
            forwarded.KnownIPNetworks.Clear();
            forwarded.KnownProxies.Clear();
            app.UseForwardedHeaders(forwarded);
        }

        app.Use(HandleErrorsAsync);
        app.Use(async (http, next) =>
        {
            // Recusa em vez de redirecionar: um pedido já enviado sem HTTPS teria exposto o token.
            if (options.RequireHttps && !http.Request.IsHttps && !http.Request.Path.StartsWithSegments("/health"))
            {
                await ApiResults.WriteAsync(http, StatusCodes.Status403Forbidden, SyncApiErrors.HttpsRequired,
                    "Use HTTPS.");
                return;
            }
            await next(http);
        });
        app.Use((http, next) =>
        {
            var headers = http.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers.ContentSecurityPolicy = ContentSecurityPolicy;
            headers.CacheControl = "no-store";
            return next(http);
        });
        if (options.RequireHttps) app.UseHsts();

        // Página de exclusão da conta (wwwroot/excluir-conta), servida pelo próprio servidor.
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".mjs"] = "text/javascript";
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = types });

        app.UseRouting();
        app.Use(async (http, next) =>
        {
            var limit = http.GetEndpoint()?.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize
                        ?? SyncEndpoints.DefaultBodyBytes;
            if (http.Request.ContentLength > limit)
            {
                await ApiResults.WriteAsync(http, StatusCodes.Status413PayloadTooLarge, SyncApiErrors.PayloadTooLarge,
                    "Corpo da requisição grande demais.");
                return;
            }
            await next(http);
        });
        // Limites por IP antes da autenticação (um token inventado não chega a consultar o banco sem passar por eles);
        // o limite por conta vem depois, nas rotas autenticadas (AccountRateLimitFilter).
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapSyncApi();
        return app;
    }

    public static string ConnectionString(IConfiguration configuration) =>
        configuration.GetConnectionString("Sync") is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException(
                "Defina a conexão do banco em ConnectionStrings:Sync (variável de ambiente ConnectionStrings__Sync).");

    private static void ConfigureRateLimits(RateLimiterOptions o, SyncServerOptions sync)
    {
        o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        o.OnRejected = async (context, _) =>
        {
            ApiResults.SetRetryAfter(context.HttpContext, context.Lease);
            await ApiResults.WriteAsync(context.HttpContext, StatusCodes.Status429TooManyRequests, SyncApiErrors.RateLimited,
                ApiResults.RateLimitedMessage);
        };
        o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
            RateLimitPartition.GetFixedWindowLimiter(ClientAddress.Key(http),
                _ => RateLimits.Window(sync.RequestsPerIpPerHour, TimeSpan.FromHours(1))));
        o.AddPolicy(SyncEndpoints.NewAccountPolicy, http =>
            RateLimitPartition.GetFixedWindowLimiter(ClientAddress.Key(http),
                _ => RateLimits.Window(sync.NewAccountsPerIpPerDay, TimeSpan.FromDays(1))));
        o.AddPolicy(SyncEndpoints.CredentialsPolicy, http =>
            RateLimitPartition.GetFixedWindowLimiter(ClientAddress.Key(http),
                _ => RateLimits.Window(sync.CredentialAttemptsPerIpPerHour, TimeSpan.FromHours(1))));
    }

    /// <summary>
    /// Erros sem detalhe para o cliente. O registro leva o tipo, a mensagem e a pilha do erro, nunca o corpo do pedido, tokens ou IP
    /// (o Npgsql já omite os valores das linhas nos erros do PostgreSQL).
    /// </summary>
    private static async Task HandleErrorsAsync(HttpContext http, RequestDelegate next)
    {
        try
        {
            await next(http);
        }
        catch (BadHttpRequestException e) when (!http.Response.HasStarted)
        {
            var tooLarge = e.StatusCode == StatusCodes.Status413PayloadTooLarge;
            await ApiResults.WriteAsync(http, e.StatusCode, tooLarge ? SyncApiErrors.PayloadTooLarge : SyncApiErrors.InvalidRequest,
                tooLarge ? "Corpo da requisição grande demais." : "Requisição inválida.");
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            // o cliente desistiu do pedido
        }
        catch (Exception e) when (!http.Response.HasStarted)
        {
            var log = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SyncServer));
            // O EF embrulha as falhas passageiras de conexão (InvalidOperationException com a NpgsqlException dentro).
            if (IsDatabaseFailure(e)) log.LogError(e, "Falha no banco ao atender {Endpoint}.", http.GetEndpoint()?.DisplayName);
            else log.LogError(e, "Erro inesperado ao atender {Endpoint}.", http.GetEndpoint()?.DisplayName);
            await ApiResults.WriteAsync(http, StatusCodes.Status500InternalServerError, SyncApiErrors.ServerError,
                "Erro no servidor: tente de novo mais tarde.");
        }
    }

    private static bool IsDatabaseFailure(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
            if (e is NpgsqlException) return true;
        return false;
    }
}
