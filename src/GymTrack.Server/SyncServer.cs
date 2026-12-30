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
            .Validate(o => string.IsNullOrEmpty(o.ClientIpHeader) || o.BehindProxy,
                "Configuração Sync inválida: Sync:ClientIpHeader só vale atrás de um proxy (Sync:BehindProxy=true).")
            .Validate(o => string.IsNullOrEmpty(o.ClientIpHeader) || IsHeaderName(o.ClientIpHeader),
                "Configuração Sync inválida: Sync:ClientIpHeader precisa ser o nome de um cabeçalho HTTP.")
            .ValidateOnStart();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<SyncDbContext>((sp, o) => o.UseNpgsql(ConnectionString(sp.GetRequiredService<IConfiguration>())));
        services.AddScoped<AccountService>();
        services.AddScoped<DocumentService>();
        services.AddSingleton<RateLimits>();
        services.AddHostedService<InactiveAccountPurge>();
        services.AddAuthentication(DeviceTokenHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, DeviceTokenHandler>(DeviceTokenHandler.SchemeName, null);
        // O AddAuthentication registra a DataProtection, que cria uma chave a cada partida e, num contêiner, avisa que ela
        // some com ele. O servidor não a usa: não há cookies nem antiforgery, e os tokens dos aparelhos são hashes no banco.
        // Quem passar a usá-la precisa guardar as chaves fora do contêiner e tirar este filtro.
        builder.Logging.AddFilter("Microsoft.AspNetCore.DataProtection", LogLevel.Error);
        services.AddAuthorization();
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>()
            .Configure<IOptions<SyncServerOptions>>((o, sync) => ConfigureRateLimits(o, sync.Value));
        services.AddHsts(o => o.MaxAge = TimeSpan.FromDays(365));

        var app = builder.Build();
        ConnectionString(app.Configuration); // falha já ao subir, e não no primeiro pedido
        var options = app.Services.GetRequiredService<IOptions<SyncServerOptions>>().Value;

        // Atrás do proxy da hospedagem, o esquema vem de X-Forwarded-Proto e o IP, do último salto de X-Forwarded-For (o
        // que o proxy acrescentou; o que o cliente escrever antes é ignorado). Se a hospedagem já liga isso sozinha
        // (ASPNETCORE_FORWARDEDHEADERS_ENABLED), não repete, para não ler um salto a mais. Com Sync:ClientIpHeader (Render),
        // o X-Forwarded-For fica de fora e o IP vem desse cabeçalho (ClientIpHeader).
        if (options.BehindProxy)
        {
            var header = string.IsNullOrEmpty(options.ClientIpHeader) ? null : options.ClientIpHeader;
            if (!app.Configuration.GetValue<bool>("FORWARDEDHEADERS_ENABLED"))
            {
                var forwarded = new ForwardedHeadersOptions
                {
                    ForwardedHeaders = header is null
                        ? ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
                        : ForwardedHeaders.XForwardedProto,
                    ForwardLimit = 1
                };
                forwarded.KnownIPNetworks.Clear();
                forwarded.KnownProxies.Clear();
                app.UseForwardedHeaders(forwarded);
            }
            if (header is not null)
            {
                var clientIp = new ClientIpHeader(header, app.Services.GetRequiredService<TimeProvider>(),
                    app.Services.GetRequiredService<ILogger<ClientIpHeader>>());
                app.Use(clientIp.InvokeAsync);
            }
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

    /// <summary>Nome de cabeçalho HTTP: só os caracteres de "token" da RFC 9110.</summary>
    private static bool IsHeaderName(string name) =>
        name.All(c => char.IsAsciiLetterOrDigit(c) || "!#$%&'*+-.^_`|~".Contains(c));

    public static string ConnectionString(IConfiguration configuration) =>
        configuration.GetConnectionString("Sync") is { Length: > 0 } value
            ? DatabaseSetup.ForServer(value)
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
