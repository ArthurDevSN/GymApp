using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Text;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Sync;

namespace GymTrack.Application.Sync;

public enum SyncStatusKind
{
    /// <summary>Esta versão do app não tem servidor de sincronização (ou o aparelho não tem a cifra).</summary>
    Unavailable = 1,

    /// <summary>O perfil ativo não pode sincronizar (perfil de exemplo, ou nenhum perfil ativo).</summary>
    NotAllowed = 2,

    Off = 3,
    On = 4,

    /// <summary>A conta foi excluída (em outro aparelho ou pela página de exclusão): a sincronização parou aqui.</summary>
    AccountGone = 5
}

/// <summary>Estado da sincronização do perfil ativo.</summary>
/// <param name="Outgoing">Alterações deste aparelho que ainda não subiram.</param>
/// <param name="Waiting">Recebidos que esperam outro dado ou uma versão mais nova do app.</param>
/// <param name="Rejected">Recebidos que não puderam ser aplicados aqui.</param>
/// <param name="FirstPullPending">Ainda não leu a conta inteira desde que entrou nela.</param>
public sealed record SyncStatus(
    SyncStatusKind Kind,
    DateTime? LastSyncAt = null,
    DateTime? LastAttemptAt = null,
    SyncProblem Problem = SyncProblem.None,
    DateTime? RetryAt = null,
    int Outgoing = 0,
    int Waiting = 0,
    int Rejected = 0,
    long? BytesUsed = null,
    DateTime? QuotaFullAt = null,
    bool FirstPullPending = false);

/// <summary>Aparelho da conta. O nome vem cifrado do servidor e só é lido aqui, com a chave.</summary>
public sealed record SyncDeviceRow(Guid Id, string Label, DateTime CreatedAt, DateTime LastSeenAt, bool Current);

public sealed record SyncAccountSummary(long BytesUsed, long QuotaBytes, int DocumentCount, IReadOnlyList<SyncDeviceRow> Devices);

/// <summary>
/// Sessão do aparelho na conta: usa o token guardado e, se ele não vale mais (aparelho desconectado ou trocado no limite
/// de aparelhos), entra de novo com a chave uma vez. O aparelho novo fica no vínculo (gravado por quem chamou).
/// </summary>
internal sealed class SyncSession(ISyncApiClient api, SyncSecrets secrets, SyncOptions options, SyncLink link, SyncCredentials credentials)
{
    private SyncCredentials _credentials = credentials;

    public SyncKeys Keys { get; } = SyncKeys.Derive(credentials.Key);

    public async Task<T> CallAsync<T>(Func<string, Task<T>> call, CancellationToken ct)
    {
        if (_credentials.Token is null) await SignInAsync(ct);
        try
        {
            return await call(_credentials.Token!);
        }
        catch (SyncApiException ex) when (ex.Failure == SyncApiFailure.Unauthorized)
        {
            await SignInAsync(ct);
            return await call(_credentials.Token!);
        }
    }

    public Task CallAsync(Func<string, Task> call, CancellationToken ct) =>
        CallAsync(async token =>
        {
            await call(token);
            return true;
        }, ct);

    private async Task SignInAsync(CancellationToken ct)
    {
        var session = await api.SignInAsync(SyncService.Credentials(Keys, options), ct);
        link.DeviceId = session.DeviceId;
        _credentials = _credentials with { Token = session.Token };
        await secrets.SaveAsync(link.Id, _credentials);
    }
}

/// <summary>
/// Sincronização do perfil ativo (docs/sincronizacao.md, seção 12): ligar (conta nova ou chave existente), sincronizar,
/// aparelhos, desligar e excluir a conta. Uma operação por vez. Cada operação guarda o perfil em que começou: uma troca de
/// perfil no meio não muda o perfil sincronizado.
/// </summary>
public sealed class SyncService(
    ISyncDocumentStore documents,
    ISyncApiClient api,
    IUnitOfWorkFactory uowFactory,
    SyncSecrets secrets,
    SyncOptions options,
    ICurrentProfile current,
    IClock clock)
{
    /// <summary>Espera máxima para avisar o servidor ao desligar (sem rede, o aparelho fica na lista da conta).</summary>
    private static readonly TimeSpan BestEffortTimeout = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SyncEngine _engine = new(documents, api, uowFactory, secrets, options, clock);
    private CancellationTokenSource? _running;

    /// <summary>A sincronização existe nesta versão do app e neste aparelho.</summary>
    public bool IsAvailable => options.IsConfigured && SyncEnvelope.IsSupported;

    /// <summary>Página do servidor para excluir a conta só com a chave (sem o app).</summary>
    public Uri? DeletePageUri => options.DeletePageUri;

    public async Task<SyncStatus> GetStatusAsync(CancellationToken ct = default)
    {
        if (!IsAvailable) return new SyncStatus(SyncStatusKind.Unavailable);
        if (current.ProfileId is not { } profileId) return new SyncStatus(SyncStatusKind.NotAllowed);
        await using var uow = await uowFactory.CreateForProfileAsync(profileId);
        if (await uow.Profiles.GetAsync(profileId, ct) is not { IsSample: false }) return new SyncStatus(SyncStatusKind.NotAllowed);
        var link = await uow.Sync.GetLinkAsync(ct);
        if (link is null) return new SyncStatus(SyncStatusKind.Off);
        if (link.Status == SyncLinkStatus.AccountGone) return new SyncStatus(SyncStatusKind.AccountGone, link.LastSyncAt);
        var (outgoing, waiting, rejected) = await uow.Sync.CountAsync(ct);
        var problem = await secrets.GetAsync(link.Id) is null ? SyncProblem.KeyMissing : link.LastProblem;
        return new SyncStatus(SyncStatusKind.On, link.LastSyncAt, link.LastAttemptAt, problem, link.RetryAt, outgoing, waiting,
            rejected, link.BytesUsed, link.QuotaFullAt, link.Mode != SyncJoinMode.Merge);
    }

    /// <summary>Cria uma conta nova para o perfil ativo e devolve a chave, que a pessoa precisa guardar.</summary>
    public async Task<AccountKey> CreateAccountAsync(CancellationToken ct = default)
    {
        await Background.Switch();
        var profileId = await RequireProfileAsync(ct);
        await _gate.WaitAsync(ct);
        try
        {
            await using var uow = await uowFactory.CreateForProfileAsync(profileId);
            if (await uow.Sync.GetLinkAsync(ct) is { Status: SyncLinkStatus.Active }) throw new DomainException(SyncText.AlreadyOn);
            var key = AccountKey.Generate();
            var keys = SyncKeys.Derive(key);
            var session = await InteractiveAsync(() => api.CreateAccountAsync(Credentials(keys, options), ct));
            await LinkAsync(uow, keys, key, session, SyncJoinMode.Merge, ct);
            return key;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Entra numa conta que já existe. O modo diz quem vence os empates até a primeira leitura completa da conta; nada é
    /// apagado em nenhum modo (os dois lados se juntam).
    /// </summary>
    public async Task JoinAsync(AccountKey key, SyncJoinMode mode, CancellationToken ct = default)
    {
        await Background.Switch();
        var profileId = await RequireProfileAsync(ct);
        await _gate.WaitAsync(ct);
        try
        {
            await using var uow = await uowFactory.CreateForProfileAsync(profileId);
            if (await uow.Sync.GetLinkAsync(ct) is { Status: SyncLinkStatus.Active }) throw new DomainException(SyncText.AlreadyOn);
            var keys = SyncKeys.Derive(key);
            if (await uow.Sync.FindProfileUsingAccountAsync(keys.AccountId, ct) is { } other && other != profileId)
                throw new DomainException(SyncText.KeyInUse);
            var session = await InteractiveAsync(() => api.SignInAsync(Credentials(keys, options), ct));
            await LinkAsync(uow, keys, key, session, mode, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Sincroniza o perfil ativo, se estiver na hora para o gatilho (o botão sempre está). Nulo quando não sincronizou:
    /// desligada, fora da hora ou outra sincronização em andamento (a automática não espera).
    /// </summary>
    public async Task<SyncRunResult?> SyncNowAsync(SyncTrigger trigger, IProgress<SyncProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!IsAvailable || current.ProfileId is not { } profileId) return null;
        await Background.Switch();
        if (trigger == SyncTrigger.Manual) await _gate.WaitAsync(ct);
        else if (!await _gate.WaitAsync(0, ct)) return null;
        try
        {
            await using (var uow = await uowFactory.CreateForProfileAsync(profileId))
            {
                if (await uow.Sync.GetLinkAsync(ct) is not { Status: SyncLinkStatus.Active } link) return null;
                if (!SyncSchedule.IsDue(trigger, link.LastAttemptAt, link.RetryAt, clock.UtcNow)) return null;
            }
            using var run = CancellationTokenSource.CreateLinkedTokenSource(ct);
            Volatile.Write(ref _running, run);
            try
            {
                return await _engine.SyncAsync(profileId, progress, run.Token);
            }
            finally
            {
                Volatile.Write(ref _running, null);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Ao sair do app: carimba as alterações feitas desde a última vez (sem rede). Só lê os dados se algo foi gravado.
    /// </summary>
    public async Task DetectLocalChangesAsync(CancellationToken ct = default)
    {
        if (!IsAvailable || current.ProfileId is not { } profileId) return;
        if (!SyncChangeMarker.TryConsume(profileId)) return;
        await Background.Switch();
        if (!await _gate.WaitAsync(0, ct))
        {
            SyncChangeMarker.Mark(profileId); // a sincronização em andamento detecta de novo; o sinal fica para a próxima saída
            return;
        }
        try
        {
            await _engine.DetectAsync(profileId, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Chave da conta do perfil ativo, para mostrar de novo (nula se desligada ou se a chave não está aqui).</summary>
    public async Task<AccountKey?> GetKeyAsync(CancellationToken ct = default)
    {
        if (current.ProfileId is not { } profileId) return null;
        await using var uow = await uowFactory.CreateForProfileAsync(profileId);
        return await uow.Sync.GetLinkAsync(ct) is { Status: SyncLinkStatus.Active } link
            ? (await secrets.GetAsync(link.Id))?.Key
            : null;
    }

    /// <summary>Espaço usado e aparelhos da conta (com os nomes abertos pela chave).</summary>
    public async Task<SyncAccountSummary> GetAccountAsync(CancellationToken ct = default)
    {
        await Background.Switch();
        var profileId = await RequireProfileAsync(ct);
        await _gate.WaitAsync(ct);
        try
        {
            await using var uow = await uowFactory.CreateForProfileAsync(profileId);
            var (link, session) = await OpenSessionAsync(uow, ct);
            var info = await AccountCallAsync(uow, link, () => session.CallAsync(token => api.GetAccountAsync(token, ct), ct), ct);
            link.BytesUsed = info.BytesUsed;
            await uow.SaveChangesAsync(ct);
            var devices = info.Devices
                .Select(d => new SyncDeviceRow(d.Id, SyncDeviceLabel.Open(session.Keys, d.Label) ?? SyncText.UnnamedDevice,
                    d.CreatedAt, d.LastSeenAt, d.Current))
                .ToList();
            return new SyncAccountSummary(info.BytesUsed, info.QuotaBytes, info.DocumentCount, devices);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Tira um aparelho da lista da conta. Não é um bloqueio: um aparelho que ainda tem a chave entra de novo na próxima
    /// sincronização. Para tirar de vez, exclua a conta e crie outra.
    /// </summary>
    public async Task RemoveDeviceAsync(Guid deviceId, CancellationToken ct = default)
    {
        await Background.Switch();
        var profileId = await RequireProfileAsync(ct);
        await _gate.WaitAsync(ct);
        try
        {
            await using var uow = await uowFactory.CreateForProfileAsync(profileId);
            var (link, session) = await OpenSessionAsync(uow, ct);
            if (deviceId == link.DeviceId) throw new DomainException(SyncText.RemoveThisDevice);
            await AccountCallAsync(uow, link, async () =>
            {
                try
                {
                    await session.CallAsync(token => api.DisconnectDeviceAsync(token, deviceId, ct), ct);
                }
                catch (SyncApiException ex) when (ex.Code == SyncApiErrors.NotFound)
                {
                    // já tinha saído da lista
                }
                return true;
            }, ct);
            await uow.SaveChangesAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Desliga a sincronização neste perfil. A conta e os outros aparelhos continuam como estão.</summary>
    public async Task TurnOffAsync(CancellationToken ct = default)
    {
        await Background.Switch();
        if (current.ProfileId is not { } profileId) return;
        CancelRun();
        await _gate.WaitAsync(ct);
        try
        {
            await using var uow = await uowFactory.CreateForProfileAsync(profileId);
            if (await uow.Sync.GetLinkAsync(ct) is not { } link) return;
            await LeaveAccountAsync(link);
            await uow.Sync.ClearAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Exclui a conta no servidor (com tudo o que ela guarda, de todos os aparelhos) e desliga a sincronização aqui. Os
    /// dados deste aparelho ficam.
    /// </summary>
    public async Task DeleteAccountAsync(CancellationToken ct = default)
    {
        await Background.Switch();
        var profileId = await RequireProfileAsync(ct);
        CancelRun();
        await _gate.WaitAsync(ct);
        try
        {
            await using var uow = await uowFactory.CreateForProfileAsync(profileId);
            var link = await uow.Sync.GetLinkAsync(ct) ?? throw new DomainException(SyncText.NotOn);
            if (link.Status == SyncLinkStatus.Active)
            {
                var credentials = await secrets.GetAsync(link.Id) ?? throw new DomainException(SyncText.KeyMissingForDelete);
                var keys = SyncKeys.Derive(credentials.Key);
                try
                {
                    await api.DeleteAccountAsync(new SyncCredentialsRequest(keys.AccountId, keys.AuthSecret), ct);
                }
                catch (SyncApiException ex) when (ex.Failure == SyncApiFailure.InvalidCredentials)
                {
                    // a conta já não existia
                }
                catch (SyncApiException ex)
                {
                    throw new DomainException(SyncText.Failure(ex));
                }
            }
            await secrets.RemoveAsync(link.Id);
            await uow.Sync.ClearAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Exclusão de um perfil (já confirmada): espera a sincronização dele parar, apaga os dados (as linhas do estado saem
    /// com o perfil) e então tira este aparelho da conta, se der, e apaga a chave do cofre do aparelho. A conta continua.
    /// </summary>
    internal async Task DeleteProfileAsync(Guid profileId, Func<Task> deleteData, CancellationToken ct)
    {
        await using (var uow = await uowFactory.CreateForProfileAsync(profileId))
            if (await uow.Sync.GetLinkAsync(ct) is null)
            {
                await deleteData();
                return;
            }
        if (current.ProfileId == profileId) CancelRun();
        await _gate.WaitAsync(ct);
        try
        {
            SyncLink? link;
            await using (var uow = await uowFactory.CreateForProfileAsync(profileId))
                link = await uow.Sync.GetLinkAsync(ct);
            await deleteData();
            if (link is not null) await LeaveAccountAsync(link);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Para a sincronização em andamento e não deixa outra começar até o fim do bloco (restauração do backup).
    /// </summary>
    public async Task<IAsyncDisposable> PauseAsync()
    {
        CancelRun();
        await _gate.WaitAsync();
        return new Pause(_gate);
    }

    private sealed class Pause(SemaphoreSlim gate) : IAsyncDisposable
    {
        private int _released;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) gate.Release();
            return ValueTask.CompletedTask;
        }
    }

    internal static SyncCredentialsRequest Credentials(SyncKeys keys, SyncOptions options) =>
        new(keys.AccountId, keys.AuthSecret,
            string.IsNullOrWhiteSpace(options.DeviceLabel) ? null : SyncDeviceLabel.Seal(keys, options.DeviceLabel));

    private async Task<Guid> RequireProfileAsync(CancellationToken ct)
    {
        if (!IsAvailable) throw new DomainException(SyncText.NotAvailable);
        var profileId = current.ProfileId ?? throw new DomainException(SyncText.NoProfile);
        await using var uow = await uowFactory.CreateForProfileAsync(profileId);
        var profile = await uow.Profiles.GetAsync(profileId, ct) ?? throw new NotFoundException("Perfil não encontrado.");
        if (profile.IsSample) throw new DomainException(SyncText.SampleProfile);
        return profileId;
    }

    /// <summary>Vínculo novo (o anterior e o estado dele saem antes) com a chave no cofre do aparelho.</summary>
    private async Task LinkAsync(IUnitOfWork uow, SyncKeys keys, AccountKey key, SyncSessionResponse session, SyncJoinMode mode,
        CancellationToken ct)
    {
        if (await uow.Sync.GetLinkAsync(ct) is { } previous) await secrets.RemoveAsync(previous.Id);
        await uow.Sync.ClearAsync(ct);
        var link = new SyncLink
        {
            AccountId = keys.AccountId,
            Status = SyncLinkStatus.Active,
            Mode = mode,
            Epoch = session.Epoch,
            DeviceId = session.DeviceId,
            Node = SyncClock.NewNode(),
            CreatedAt = clock.UtcNow
        };
        await secrets.SaveAsync(link.Id, new SyncCredentials(key, session.Token));
        uow.Sync.AddLink(link);
        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch
        {
            await secrets.RemoveAsync(link.Id);
            throw;
        }
    }

    private async Task<(SyncLink Link, SyncSession Session)> OpenSessionAsync(IUnitOfWork uow, CancellationToken ct)
    {
        var link = await uow.Sync.GetLinkAsync(ct);
        if (link is not { Status: SyncLinkStatus.Active }) throw new DomainException(SyncText.NotOn);
        var credentials = await secrets.GetAsync(link.Id) ?? throw new DomainException(SyncText.Problem(SyncProblem.KeyMissing));
        return (link, new SyncSession(api, secrets, options, link, credentials));
    }

    /// <summary>Chamada pedida pela pessoa: a conta excluída desliga a sincronização; as outras falhas viram aviso.</summary>
    private async Task<T> AccountCallAsync<T>(IUnitOfWork uow, SyncLink link, Func<Task<T>> call, CancellationToken ct)
    {
        try
        {
            return await call();
        }
        catch (SyncApiException ex) when (ex.Failure == SyncApiFailure.InvalidCredentials)
        {
            await uow.Sync.ForgetDocumentsAsync(ct);
            link.Status = SyncLinkStatus.AccountGone;
            link.Cursor = 0;
            link.BytesUsed = null;
            link.QuotaFullAt = null;
            link.LastProblem = SyncProblem.None;
            await uow.SaveChangesAsync(ct);
            await secrets.RemoveAsync(link.Id);
            throw new DomainException(SyncText.AccountGone);
        }
        catch (SyncApiException ex)
        {
            throw new DomainException(SyncText.Failure(ex));
        }
    }

    private static async Task<T> InteractiveAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (SyncApiException ex)
        {
            throw new DomainException(SyncText.Failure(ex));
        }
    }

    /// <summary>Sai da conta sem esperar muito: avisa o servidor (se der) e apaga a chave e o token do aparelho.</summary>
    private async Task LeaveAccountAsync(SyncLink link)
    {
        if (link.Status == SyncLinkStatus.Active && await secrets.GetAsync(link.Id) is { Token: { } token })
        {
            using var timeout = new CancellationTokenSource(BestEffortTimeout);
            try
            {
                await api.DisconnectDeviceAsync(token, link.DeviceId, timeout.Token);
            }
            catch (Exception ex) when (ex is SyncApiException or OperationCanceledException)
            {
                // Sem rede: o aparelho fica na lista da conta até ser tirado de outro aparelho.
            }
        }
        await secrets.RemoveAsync(link.Id);
    }

    private void CancelRun()
    {
        try
        {
            Volatile.Read(ref _running)?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // terminou agora
        }
    }
}
