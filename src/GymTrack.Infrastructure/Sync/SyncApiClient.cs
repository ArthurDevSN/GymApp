using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Sync;

namespace GymTrack.Infrastructure.Sync;

/// <summary>
/// Cliente do servidor da sincronização (contrato em <see cref="SyncApi"/>). Usa o HttpClient do sistema (no Android,
/// a pilha de rede do Android; no iOS, a do iOS), só HTTPS, sem cabeçalhos de identificação além do token. Nada do que
/// sai é legível sem a chave da conta: identificadores derivados dela e envelopes cifrados.
/// </summary>
internal sealed class SyncApiClient : ISyncApiClient, IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);
    private readonly HttpClient? _http;
    private readonly bool _ownsClient;

    public SyncApiClient(SyncOptions options)
    {
        if (options.ServerUri is not { } server) return;
        _http = new HttpClient { BaseAddress = server, Timeout = Timeout };
        _ownsClient = true;
    }

    /// <summary>Para os testes, com um HttpClient já apontado para o servidor.</summary>
    internal SyncApiClient(HttpClient http) => _http = http;

    private static SyncApiJson Json => SyncApiJson.Default;

    public Task<SyncSessionResponse> CreateAccountAsync(SyncCredentialsRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, SyncApi.AccountPath, null, JsonContent.Create(request, Json.SyncCredentialsRequest),
            Json.SyncSessionResponse, ct);

    public Task<SyncSessionResponse> SignInAsync(SyncCredentialsRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, SyncApi.SessionPath, null, JsonContent.Create(request, Json.SyncCredentialsRequest),
            Json.SyncSessionResponse, ct);

    public Task DeleteAccountAsync(SyncCredentialsRequest request, CancellationToken ct = default) =>
        SendAsync<object>(HttpMethod.Post, SyncApi.DeleteAccountPath, null, JsonContent.Create(request, Json.SyncCredentialsRequest), null, ct);

    public Task<SyncAccountInfo> GetAccountAsync(string token, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, SyncApi.AccountPath, token, null, Json.SyncAccountInfo, ct);

    public Task DisconnectDeviceAsync(string token, Guid deviceId, CancellationToken ct = default) =>
        SendAsync<object>(HttpMethod.Delete, $"{SyncApi.DevicesPath}/{deviceId:D}", token, null, null, ct);

    public Task<SyncPullResponse> PullAsync(string token, long since, int limit, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get,
            string.Create(CultureInfo.InvariantCulture, $"{SyncApi.ChangesPath}?since={since}&limit={limit}"),
            token, null, Json.SyncPullResponse, ct);

    public Task<SyncPushResponse> PushAsync(string token, SyncPushRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, SyncApi.ChangesPath, token, JsonContent.Create(request, Json.SyncPushRequest),
            Json.SyncPushResponse, ct);

    /// <summary>Envia e lê a resposta; sem <paramref name="type"/>, só confere o sucesso (204).</summary>
    private async Task<T> SendAsync<T>(HttpMethod method, string path, string? token, HttpContent? content,
        JsonTypeInfo<T>? type, CancellationToken ct)
    {
        var http = _http ?? throw new InvalidOperationException("A sincronização não está disponível nesta versão do app.");
        using var request = new HttpRequestMessage(method, path) { Content = content };
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        // Diz que espera JSON: a hospedagem grátis (Render) mostra uma página de espera a navegadores enquanto o servidor
        // acorda, e este pedido não é de um navegador.
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            // Sem conexão, nome ou certificado que não confere, conexão caída ou tempo esgotado.
            throw new SyncApiException(SyncApiFailure.Network, inner: ex);
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
            {
                // Sucesso fora do contrato (sem JSON, ou outro código no lugar do 204) não veio do servidor: é uma página
                // da hospedagem no caminho, como a de espera enquanto o servidor acorda. Conta como servidor indisponível
                // (tenta de novo depois), nunca como sucesso (uma exclusão que não chegou) nem como versão incompatível.
                var json = response.Content.Headers.ContentType?.MediaType == "application/json";
                if (type is null)
                {
                    if (response.StatusCode == HttpStatusCode.NoContent) return default!;
                    throw new SyncApiException(json ? SyncApiFailure.Refused : SyncApiFailure.ServerError, "unexpected_response");
                }
                if (!json) throw new SyncApiException(SyncApiFailure.ServerError, "unexpected_response");
                try
                {
                    return await response.Content.ReadFromJsonAsync(type, ct)
                           ?? throw new SyncApiException(SyncApiFailure.Refused, "empty_response");
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is JsonException or NotSupportedException)
                {
                    throw new SyncApiException(SyncApiFailure.Refused, "invalid_response", inner: ex);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
                {
                    throw new SyncApiException(SyncApiFailure.Network, inner: ex);
                }
            }
            throw await FailureAsync(response, ct);
        }
    }

    private static async Task<SyncApiException> FailureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var code = await ReadErrorCodeAsync(response, ct);
        var retryAfter = RetryAfter(response);
        var status = (int)response.StatusCode;
        var failure = response.StatusCode switch
        {
            HttpStatusCode.TooManyRequests => SyncApiFailure.RateLimited,
            HttpStatusCode.Unauthorized => code == SyncApiErrors.InvalidCredentials
                ? SyncApiFailure.InvalidCredentials
                : SyncApiFailure.Unauthorized,
            HttpStatusCode.Conflict => SyncApiFailure.AccountExists,
            _ when status >= 500 => SyncApiFailure.ServerError,
            _ => SyncApiFailure.Refused
        };
        return new SyncApiException(failure, code ?? status.ToString(CultureInfo.InvariantCulture), retryAfter);
    }

    /// <summary>O código do corpo de erro, se ele for o JSON do contrato (um proxy pode responder outra coisa).</summary>
    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.Content.Headers.ContentType?.MediaType != "application/json") return null;
        try
        {
            var error = await response.Content.ReadFromJsonAsync(SyncApiJson.Default.SyncApiError, ct);
            return error?.Error;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or HttpRequestException or IOException)
        {
            return null;
        }
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter is not { } header) return null;
        if (header.Delta is { } delta) return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        if (header.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
        }
        return null;
    }

    public void Dispose()
    {
        if (_ownsClient) _http?.Dispose();
    }
}
