using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using GymTrack.Application.Sync;
using Microsoft.AspNetCore.Mvc;

namespace GymTrack.Server;

/// <summary>Rotas da API (contrato em <see cref="SyncApi"/>; tabela em docs/sincronizacao.md).</summary>
internal static class SyncEndpoints
{
    public const string NewAccountPolicy = "new-account";
    public const string CredentialsPolicy = "credentials";

    /// <summary>Corpo padrão (pedidos com o segredo de acesso e o nome cifrado do aparelho).</summary>
    public const long DefaultBodyBytes = 8 * 1024;

    /// <summary>Lote de envio: 4 MB de documentos em Base64 (4/3) mais a estrutura do JSON.</summary>
    public const long PushBodyBytes = 6 * 1024 * 1024;

    public static void MapSyncApi(this IEndpointRouteBuilder app)
    {
        // Não toca no banco: a verificação da hospedagem não pode manter o banco gratuito acordado.
        app.MapGet("/health", () => Results.Text("ok")).ShortCircuit();

        app.MapPost(SyncApi.AccountPath, CreateAccountAsync).RequireRateLimiting(NewAccountPolicy);
        app.MapPost(SyncApi.SessionPath, SignInAsync).RequireRateLimiting(CredentialsPolicy);
        app.MapPost(SyncApi.DeleteAccountPath, DeleteAccountAsync).RequireRateLimiting(CredentialsPolicy);

        var device = app.MapGroup("").RequireAuthorization().AddEndpointFilter<AccountRateLimitFilter>();
        device.MapGet(SyncApi.AccountPath, GetAccountAsync);
        device.MapDelete(SyncApi.DevicesPath + "/{id:guid}", RevokeDeviceAsync);
        device.MapGet(SyncApi.ChangesPath, PullAsync);
        device.MapPost(SyncApi.ChangesPath, PushAsync).WithMetadata(new BodyLimit(PushBodyBytes));

        // "{*path}" pega também os caminhos com ponto (o padrão do MapFallback deixa "/robots.txt" sem resposta em JSON).
        app.MapFallback("{*path}", () => ApiResults.Error(StatusCodes.Status404NotFound, SyncApiErrors.NotFound, "Endereço desconhecido."));
    }

    private static async Task<IResult> CreateAccountAsync(HttpRequest request, [FromServices] AccountService accounts,
        [FromServices] RateLimits limits, CancellationToken ct)
    {
        var (credentials, error) = await ReadCredentialsAsync(request, ct);
        if (credentials is null) return error!;
        using var lease = limits.NewAccounts.AttemptAcquire();
        if (!lease.IsAcquired)
        {
            ApiResults.SetRetryAfter(request.HttpContext, lease);
            return ApiResults.Error(StatusCodes.Status429TooManyRequests, SyncApiErrors.RateLimited,
                "Muitas contas novas hoje: tente de novo amanhã.");
        }
        var session = await accounts.CreateAsync(credentials.AccountId, credentials.Secret, credentials.Label, ct);
        return session is null
            ? ApiResults.Error(StatusCodes.Status409Conflict, SyncApiErrors.AccountExists, "Já existe uma conta com essa chave: entre nela.")
            : Results.Json(session, SyncApiJson.Default.SyncSessionResponse, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> SignInAsync(HttpRequest request, [FromServices] AccountService accounts, CancellationToken ct)
    {
        var (credentials, error) = await ReadCredentialsAsync(request, ct);
        if (credentials is null) return error!;
        var session = await accounts.SignInAsync(credentials.AccountId, credentials.Secret, credentials.Label, ct);
        return session is null ? InvalidCredentials() : Results.Json(session, SyncApiJson.Default.SyncSessionResponse);
    }

    private static async Task<IResult> DeleteAccountAsync(HttpRequest request, [FromServices] AccountService accounts,
        CancellationToken ct)
    {
        var (credentials, error) = await ReadCredentialsAsync(request, ct);
        if (credentials is null) return error!;
        return await accounts.DeleteAsync(credentials.AccountId, credentials.Secret, ct) ? Results.NoContent() : InvalidCredentials();
    }

    private static async Task<IResult> GetAccountAsync(HttpContext http, [FromServices] AccountService accounts, CancellationToken ct)
    {
        var info = await accounts.GetAsync(http.User.AccountId(), http.User.DeviceId(), ct);
        return info is null ? AccountGone() : Results.Json(info, SyncApiJson.Default.SyncAccountInfo);
    }

    private static async Task<IResult> RevokeDeviceAsync(Guid id, HttpContext http, [FromServices] AccountService accounts,
        CancellationToken ct) =>
        await accounts.RevokeDeviceAsync(http.User.AccountId(), id, ct)
            ? Results.NoContent()
            : ApiResults.Error(StatusCodes.Status404NotFound, SyncApiErrors.NotFound, "Aparelho não encontrado nesta conta.");

    private static async Task<IResult> PullAsync(HttpContext http, [FromServices] DocumentService documents, CancellationToken ct)
    {
        var query = http.Request.Query;
        long since = 0;
        var limit = SyncApi.MaxPullItems;
        if (query.TryGetValue("since", out var sinceText)
            && !long.TryParse(sinceText.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out since))
            return ApiResults.Invalid("since deve ser um número inteiro não negativo.");
        if (query.TryGetValue("limit", out var limitText)
            && !(int.TryParse(limitText.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out limit)
                 && limit is >= 1 and <= SyncApi.MaxPullItems))
            return ApiResults.Invalid($"limit deve ficar entre 1 e {SyncApi.MaxPullItems}.");
        var page = await documents.PullAsync(http.User.AccountId(), since, limit, ct);
        return Results.Json(page, SyncApiJson.Default.SyncPullResponse);
    }

    private static async Task<IResult> PushAsync(HttpContext http, [FromServices] DocumentService documents, CancellationToken ct)
    {
        var (request, error) = await ReadJsonAsync(http.Request, SyncApiJson.Default.SyncPushRequest, ct);
        if (request is null) return error!;
        var problem = ValidatePush(request);
        if (problem is not null) return problem;
        var response = await documents.PushAsync(http.User.AccountId(), request.Items, ct);
        return response is null ? AccountGone() : Results.Json(response, SyncApiJson.Default.SyncPushResponse);
    }

    /// <summary>Confere o lote inteiro antes de gravar qualquer documento.</summary>
    private static IResult? ValidatePush(SyncPushRequest request)
    {
        var items = request.Items;
        if (items is null) return ApiResults.Invalid("Falta a lista items.");
        if (items.Count > SyncApi.MaxPushItems)
            return ApiResults.Invalid($"Envie no máximo {SyncApi.MaxPushItems} documentos por vez.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var item in items)
        {
            if (item is null || !SyncApi.IsDocId(item.DocId)) return ApiResults.Invalid("Identificador de documento inválido.");
            if (!seen.Add(item.DocId)) return ApiResults.Invalid("Documento repetido no mesmo envio.");
            if (item.BaseVersion < 0) return ApiResults.Invalid("Versão esperada inválida.");
            if (item.Payload is not { Length: >= SyncApi.MinPayloadBytes and <= SyncApi.MaxPayloadBytes })
                return ApiResults.Invalid($"Cada documento cifrado deve ter de {SyncApi.MinPayloadBytes} bytes a 1 MB.");
            total += item.Payload.Length;
        }
        return total > SyncApi.MaxPushPayloadBytes
            ? ApiResults.Error(StatusCodes.Status413PayloadTooLarge, SyncApiErrors.PayloadTooLarge,
                "Envie no máximo 4 MB de documentos por vez.")
            : null;
    }

    private sealed record Credentials(string AccountId, byte[] Secret, byte[]? Label);

    private static async Task<(Credentials? Value, IResult? Error)> ReadCredentialsAsync(HttpRequest request, CancellationToken ct)
    {
        var (body, error) = await ReadJsonAsync(request, SyncApiJson.Default.SyncCredentialsRequest, ct);
        if (body is null) return (null, error);
        if (!SyncApi.IsAccountId(body.AccountId)) return (null, ApiResults.Invalid("Identificador da conta inválido."));
        var secret = SyncApi.DecodeSecret(body.AuthSecret);
        if (secret is null) return (null, ApiResults.Invalid("Segredo de acesso inválido."));
        if (body.DeviceLabel is { Length: > SyncApi.MaxDeviceLabelBytes })
            return (null, ApiResults.Invalid($"O nome do aparelho passa de {SyncApi.MaxDeviceLabelBytes} bytes."));
        return (new Credentials(body.AccountId, secret, body.DeviceLabel), null);
    }

    private static async Task<(T? Value, IResult? Error)> ReadJsonAsync<T>(HttpRequest request, JsonTypeInfo<T> type,
        CancellationToken ct) where T : class
    {
        if (!request.HasJsonContentType())
            return (null, ApiResults.Invalid("Envie o corpo em JSON (Content-Type: application/json)."));
        try
        {
            var value = await request.ReadFromJsonAsync(type, ct);
            return value is null ? (null, ApiResults.Invalid("Corpo vazio.")) : (value, null);
        }
        catch (JsonException)
        {
            return (null, ApiResults.Invalid("JSON inválido."));
        }
    }

    private static IResult InvalidCredentials() =>
        ApiResults.Error(StatusCodes.Status401Unauthorized, SyncApiErrors.InvalidCredentials, "A chave não confere com nenhuma conta.");

    private static IResult AccountGone() =>
        ApiResults.Error(StatusCodes.Status401Unauthorized, SyncApiErrors.Unauthorized, "A conta não existe mais.");
}
