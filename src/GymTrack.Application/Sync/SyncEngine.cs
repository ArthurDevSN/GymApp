using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Sync;

namespace GymTrack.Application.Sync;

/// <summary>Etapa de uma sincronização em andamento (para a tela mostrar o progresso).</summary>
public enum SyncStage
{
    Checking = 1,
    Receiving = 2,
    Sending = 3
}

/// <param name="Total">Zero quando ainda não se sabe.</param>
public sealed record SyncProgress(SyncStage Stage, int Done, int Total);

/// <summary>Resultado de uma sincronização.</summary>
public sealed class SyncRunResult
{
    /// <summary>Terminou: tudo foi lido da conta e tudo o que podia ser enviado foi.</summary>
    public bool Completed { get; internal set; }

    /// <summary>Por que não terminou (nenhum, se terminou).</summary>
    public SyncProblem Problem { get; internal set; }

    /// <summary>Falha inesperada (<see cref="SyncProblem.LocalError"/>), para registro na depuração.</summary>
    public Exception? Error { get; internal set; }

    /// <summary>A conta não existe mais: a sincronização parou neste perfil.</summary>
    public bool AccountGone { get; internal set; }

    public int Sent { get; internal set; }
    public int Received { get; internal set; }

    /// <summary>Documentos recebidos que esperam outro dado ou uma versão mais nova do app.</summary>
    public int Waiting { get; internal set; }

    public int Rejected { get; internal set; }

    /// <summary>Envelopes que não abriram com a chave (corrompidos): nunca são aplicados.</summary>
    public int Unreadable { get; internal set; }

    /// <summary>Documentos deste aparelho grandes demais para sair (ficam só aqui).</summary>
    public int TooLarge { get; internal set; }

    /// <summary>A conta está cheia: alterações deste aparelho não subiram (as exclusões sobem mesmo assim).</summary>
    public bool QuotaFull { get; internal set; }

    /// <summary>Algo recebido foi gravado aqui: telas e lembretes precisam ser atualizados.</summary>
    public bool DataChanged { get; internal set; }

    public bool ProfileChanged { get; internal set; }
    public bool SettingsChanged { get; internal set; }
}

/// <summary>
/// Motor da sincronização de um perfil (docs/sincronizacao.md, seção 12). Uma sincronização:
/// <list type="number">
/// <item>detecta as mudanças deste aparelho comparando os hashes de uma leitura completa com o estado guardado (fonte da
/// verdade: há exclusões em massa que não passam pelo SaveChanges) e carimba cada mudança com o relógio híbrido;</item>
/// <item>lê as mudanças da conta em páginas, abre os envelopes e decide cada documento pelo carimbo
/// (<see cref="SyncExchangeRules.RemoteWins"/>); os que valem são aplicados por <see cref="ISyncDocumentStore"/>;</item>
/// <item>tenta de novo os que esperam outro dado (os outros, quando a versão do app muda);</item>
/// <item>detecta de novo, se algo foi aplicado (o que foi mantido em uso volta a subir), e envia as mudanças com a versão
/// esperada; num conflito, lê de novo e decide outra vez (até três rodadas).</item>
/// </list>
/// O estado guardado de cada documento diz a versão conhecida no servidor e o hash do conteúdo dela (o combinado com a
/// conta). A detecção também roda sozinha, sem rede, quando a pessoa sai do app: o carimbo fica perto da hora da edição.
/// </summary>
internal sealed class SyncEngine(
    ISyncDocumentStore documents,
    ISyncApiClient api,
    IUnitOfWorkFactory uowFactory,
    SyncSecrets secrets,
    SyncOptions options,
    IClock clock)
{
    internal const int MaxRounds = 3;

    private ISyncDocumentStore Documents { get; } = documents;
    private ISyncApiClient Api { get; } = api;
    private SyncSecrets Secrets { get; } = secrets;
    private SyncOptions Options { get; } = options;
    private IClock Clock { get; } = clock;

    /// <summary>Só a detecção local (sem rede e sem a chave): carimba as alterações deste aparelho.</summary>
    public async Task DetectAsync(Guid profileId, CancellationToken ct = default)
    {
        await Background.Switch();
        await using var uow = await uowFactory.CreateForProfileAsync(profileId);
        if (await uow.Sync.GetLinkAsync(ct) is not { Status: SyncLinkStatus.Active } link) return;
        var run = await Run.StartAsync(this, uow, link, profileId, null, null, new SyncRunResult(), ct);
        await run.DetectAsync(ct);
        await run.SaveAsync(ct);
    }

    public async Task<SyncRunResult> SyncAsync(Guid profileId, IProgress<SyncProgress>? progress, CancellationToken ct = default)
    {
        await Background.Switch();
        var result = new SyncRunResult();
        try
        {
            await using var uow = await uowFactory.CreateForProfileAsync(profileId);
            if (await uow.Sync.GetLinkAsync(ct) is not { Status: SyncLinkStatus.Active } link) return result;
            link.LastAttemptAt = Clock.UtcNow;
            if (!SyncEnvelope.IsSupported) return await StopAsync(uow, link, result, SyncProblem.Unsupported, ct);
            if (await Secrets.GetAsync(link.Id) is not { } credentials)
                return await StopAsync(uow, link, result, SyncProblem.KeyMissing, ct);

            var run = await Run.StartAsync(this, uow, link, profileId, credentials, progress, result, ct);
            try
            {
                await run.SyncAsync(ct);
                link.LastSyncAt = Clock.UtcNow;
                link.FailureCount = 0;
                link.RetryAt = null;
                link.LastProblem = SyncProblem.None;
                result.Completed = true;
            }
            catch (SyncApiException ex) when (ex.Failure == SyncApiFailure.InvalidCredentials)
            {
                // Nenhuma conta usa mais a chave (excluída em outro aparelho ou pela página): para aqui e avisa.
                await run.AccountGoneAsync(ct);
                result.AccountGone = true;
                return result;
            }
            catch (SyncApiException ex)
            {
                link.FailureCount++;
                link.LastProblem = ProblemOf(ex.Failure);
                link.RetryAt = SyncSchedule.RetryAt(link.FailureCount, Clock.UtcNow, ex.RetryAfter);
                result.Problem = link.LastProblem;
            }
            await run.SaveAsync(ct);
            await run.CountPendingAsync(ct);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Falha deste aparelho (banco, dados): o último ponto gravado continua coerente; tenta de novo mais tarde.
            result.Completed = false;
            result.Problem = SyncProblem.LocalError;
            result.Error = ex;
            await RecordLocalErrorAsync(profileId, ct);
            return result;
        }
    }

    private static async Task<SyncRunResult> StopAsync(IUnitOfWork uow, SyncLink link, SyncRunResult result, SyncProblem problem,
        CancellationToken ct)
    {
        link.LastProblem = problem;
        result.Problem = problem;
        await uow.SaveChangesAsync(ct);
        return result;
    }

    /// <summary>Numa unidade de trabalho nova: a da execução pode ter ficado com alterações que o banco recusou.</summary>
    private async Task RecordLocalErrorAsync(Guid profileId, CancellationToken ct)
    {
        await using var uow = await uowFactory.CreateForProfileAsync(profileId);
        if (await uow.Sync.GetLinkAsync(ct) is not { } link) return;
        var now = Clock.UtcNow;
        link.LastAttemptAt = now;
        link.FailureCount++;
        link.LastProblem = SyncProblem.LocalError;
        link.RetryAt = SyncSchedule.RetryAt(link.FailureCount, now, null);
        await uow.SaveChangesAsync(ct);
    }

    internal static SyncProblem ProblemOf(SyncApiFailure failure) => failure switch
    {
        SyncApiFailure.Network => SyncProblem.Offline,
        SyncApiFailure.ServerError => SyncProblem.ServerUnavailable,
        SyncApiFailure.RateLimited => SyncProblem.RateLimited,
        _ => SyncProblem.ServerRefused
    };

    /// <summary>Uma execução: o estado do perfil em memória, gravado nos pontos seguros (fim de cada página e de cada envio).</summary>
    private sealed class Run
    {
        private readonly SyncEngine _engine;
        private readonly IUnitOfWork _uow;
        private readonly SyncLink _link;
        private readonly Guid _profileId;
        private readonly SyncSession? _session;
        private readonly SyncKeys? _keys;
        private readonly IProgress<SyncProgress>? _progress;
        private readonly SyncRunResult _result;
        private readonly HybridLogicalClock _hlc;
        private readonly Dictionary<string, SyncDocState> _states;
        private readonly Dictionary<string, SyncPendingDocument> _pendingByDocId;
        private readonly Dictionary<string, SyncPendingDocument> _pendingByName = new(StringComparer.Ordinal);

        /// <summary>Conteúdo a enviar (nulo = exclusão), da última detecção.</summary>
        private readonly Dictionary<string, byte[]?> _outgoing = new(StringComparer.Ordinal);

        /// <summary>Hash atual de cada documento deste aparelho, da última detecção.</summary>
        private readonly Dictionary<string, string> _localHashes = new(StringComparer.Ordinal);

        /// <summary>Algo foi aplicado desde a última detecção (os dados deste aparelho mudaram).</summary>
        private bool _applied;

        private Run(SyncEngine engine, IUnitOfWork uow, SyncLink link, Guid profileId, SyncCredentials? credentials,
            IProgress<SyncProgress>? progress, SyncRunResult result, List<SyncDocState> states, List<SyncPendingDocument> pending)
        {
            _engine = engine;
            _uow = uow;
            _link = link;
            _profileId = profileId;
            _session = credentials is null ? null : new SyncSession(engine.Api, engine.Secrets, engine.Options, link, credentials);
            _keys = _session?.Keys;
            _progress = progress;
            _result = result;
            _hlc = new HybridLogicalClock(link.Node, SyncClock.TryParse(link.LastClock, out var last) ? last : null);
            _states = states.ToDictionary(s => s.Name, StringComparer.Ordinal);
            _pendingByDocId = pending.ToDictionary(p => p.DocId, StringComparer.Ordinal);
            foreach (var row in pending)
                if (row.Name is not null) _pendingByName[row.Name] = row;
        }

        public static async Task<Run> StartAsync(SyncEngine engine, IUnitOfWork uow, SyncLink link, Guid profileId,
            SyncCredentials? credentials, IProgress<SyncProgress>? progress, SyncRunResult result, CancellationToken ct)
        {
            var states = await uow.Sync.ListStatesAsync(ct);
            var pending = await uow.Sync.ListPendingAsync(ct);
            return new Run(engine, uow, link, profileId, credentials, progress, result, states, pending);
        }

        private DateTime Now => _engine.Clock.UtcNow;

        public async Task SyncAsync(CancellationToken ct)
        {
            Report(SyncStage.Checking, 0, 0);
            await DetectAsync(ct);
            await SaveAsync(ct);
            for (var round = 1; ; round++)
            {
                await PullAsync(ct);
                await RetryPendingAsync(ct);
                if (_applied)
                {
                    // Os dados mudaram aqui: o que foi mantido em uso volta a subir, e o envio parte do conteúdo atual.
                    await DetectAsync(ct);
                    await SaveAsync(ct);
                }
                var unresolved = await PushAsync(ct);
                if (unresolved == 0 || round >= MaxRounds) break;
            }
        }

        public async Task SaveAsync(CancellationToken ct)
        {
            _link.LastClock = _hlc.Last.ToString();
            await _uow.SaveChangesAsync(ct);
        }

        public async Task CountPendingAsync(CancellationToken ct)
        {
            var (_, waiting, rejected) = await _uow.Sync.CountAsync(ct);
            _result.Waiting = waiting;
            _result.Rejected = rejected;
        }

        public async Task AccountGoneAsync(CancellationToken ct)
        {
            Forget();
            _link.Status = SyncLinkStatus.AccountGone;
            _link.Cursor = 0;
            _link.FailureCount = 0;
            _link.RetryAt = null;
            _link.LastProblem = SyncProblem.None;
            _link.BytesUsed = null;
            _link.QuotaFullAt = null;
            await SaveAsync(ct);
            await _engine.Secrets.RemoveAsync(_link.Id);
        }

        // ---- Detecção ----

        public async Task DetectAsync(CancellationToken ct)
        {
            SyncChangeMarker.TryConsume(_profileId); // esta leitura cobre tudo o que foi gravado até aqui
            var now = Now;
            _outgoing.Clear();
            _localHashes.Clear();
            _applied = false;
            await foreach (var doc in _engine.Documents.ExportAsync(_profileId, ct))
            {
                var name = doc.Name.ToString();
                _localHashes[name] = doc.Hash;
                Decide(name, doc.Hash, doc.Data, now);
            }
            foreach (var state in _states.Values.ToList())
                if (!_localHashes.ContainsKey(state.Name))
                    Decide(state.Name, null, null, now);
            foreach (var row in _pendingByName.Values.ToList())
                if (!_localHashes.ContainsKey(row.Name!) && !_states.ContainsKey(row.Name!))
                    Decide(row.Name!, null, null, now);
        }

        private void Decide(string name, string? hash, byte[]? data, DateTime now)
        {
            _states.TryGetValue(name, out var state);
            if (_pendingByName.TryGetValue(name, out var row))
            {
                if (hash == row.LocalHash) return; // nada mudou aqui: espera o documento recebido ser aplicado
                // Edição feita aqui depois que o recebido ficou pendente: ela é mais nova e vale. O combinado passa a ser o
                // recebido (é o que está no servidor), e a edição sai sobre a versão dele.
                state ??= AddState(name);
                if (row.Version > state.Version)
                {
                    state.Version = row.Version;
                    state.Clock = row.Clock;
                    state.Hash = row.RemoteHash;
                }
                RemovePending(row);
            }
            if (state is null)
            {
                if (hash is null) return;
                state = AddState(name);
            }

            switch (SyncExchangeRules.Detect(state.Hash, state.PendingClock is not null, state.PendingHash, hash))
            {
                case SyncLocalChange.Cancel:
                    state.PendingClock = null;
                    state.PendingHash = null;
                    if (state is { Version: 0, Hash: null }) RemoveState(state);
                    break;
                case SyncLocalChange.Keep:
                    _outgoing[name] = data;
                    break;
                case SyncLocalChange.Stamp:
                    state.PendingClock = _hlc.Next(now).ToString();
                    state.PendingHash = hash;
                    _outgoing[name] = data;
                    break;
                case SyncLocalChange.None when state is { Version: 0, Hash: null, PendingClock: null }:
                    RemoveState(state);
                    break;
            }
        }

        // ---- Leitura e aplicação ----

        private sealed record Incoming(string DocId, long Version, byte[] Payload, SyncPendingDocument? FromPending);

        private sealed record Opened(Incoming Item, SyncEnvelopeContent Content, string? RemoteHash);

        private async Task PullAsync(CancellationToken ct)
        {
            var received = 0;
            while (true)
            {
                var since = _link.Cursor;
                var page = await _session!.CallAsync(token => _engine.Api.PullAsync(token, since, SyncApi.MaxPullItems, ct), ct);
                if (await CheckEpochAsync(page.Epoch, ct)) continue; // conta nova: lê tudo desde o começo
                if (page.More && page.Cursor <= since) throw new SyncApiException(SyncApiFailure.Refused, "cursor");
                // A pessoa editou algo enquanto a página vinha: carimba antes de aplicar, para não perder a edição.
                if (SyncChangeMarker.TryConsume(_profileId)) await DetectAsync(ct);
                await ProcessAsync(page.Documents.Select(d => new Incoming(d.DocId, d.Version, d.Payload, null)).ToList(), ct);
                _link.Cursor = Math.Max(_link.Cursor, page.Cursor);
                await SaveAsync(ct);
                received += page.Documents.Count;
                Report(SyncStage.Receiving, received, 0);
                if (!page.More) break;
            }
            // Leu a conta inteira: daqui em diante vale o carimbo mais novo.
            _link.Mode = SyncJoinMode.Merge;
        }

        /// <summary>
        /// Os que esperam outro dado, a cada sincronização; os outros (app mais antigo, recusados), quando a versão do app
        /// muda.
        /// </summary>
        private async Task RetryPendingAsync(CancellationToken ct)
        {
            var retry = _pendingByDocId.Values
                .Where(p => p.Issue == nameof(SyncIssue.MissingReference) || p.AppVersion != _engine.Options.AppVersion)
                .OrderBy(p => p.Version)
                .Select(p => new Incoming(p.DocId, p.Version, p.Payload, p))
                .ToList();
            if (retry.Count == 0) return;
            await ProcessAsync(retry, ct);
            await SaveAsync(ct);
        }

        private async Task ProcessAsync(IReadOnlyList<Incoming> items, CancellationToken ct)
        {
            var now = Now;
            var batch = new List<Opened>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var incoming in items)
            {
                var item = incoming;
                if (item.FromPending is null && _pendingByDocId.TryGetValue(item.DocId, out var waiting))
                {
                    if (waiting.Version >= item.Version) continue; // já está guardado (mesma versão ou mais nova)
                    item = item with { FromPending = waiting }; // a versão nova ocupa o lugar da que esperava
                }

                if (SyncEnvelope.IsNewerFormat(item.Payload))
                {
                    StorePending(item, null, SyncIssue.UnsupportedDocument, rejected: false);
                    continue;
                }
                SyncEnvelopeContent content;
                try
                {
                    content = SyncEnvelope.Open(_keys!, item.DocId, item.Payload);
                }
                catch (SyncEnvelopeException)
                {
                    _result.Unreadable++;
                    if (item.FromPending is { } unreadable) RemovePending(unreadable);
                    continue;
                }

                _hlc.Observe(content.Clock, now);
                var name = content.Name;
                _states.TryGetValue(name, out var state);
                if (state is not null && state.Version >= item.Version)
                {
                    // Já conhecido (o próprio envio que volta na leitura, ou uma versão que já passou).
                    if (item.FromPending is { } stale) RemovePending(stale);
                    continue;
                }

                var remoteHash = content.Data is null ? null : SyncDocument.HashOf(content.Data);
                if (state is null && remoteHash is null && !_localHashes.ContainsKey(name))
                {
                    // Exclusão de algo que este aparelho não tem: só anota a versão (nada a aplicar).
                    state = AddState(name);
                    state.Version = item.Version;
                    state.Clock = content.Clock.ToString();
                    if (item.FromPending is { } gone) RemovePending(gone);
                    continue;
                }
                SyncClock? localPending = SyncClock.TryParse(state?.PendingClock, out var pendingClock) ? pendingClock : null;
                if (localPending is not null && !SyncExchangeRules.RemoteWins(_link.Mode, localPending, content.Clock))
                {
                    // Vale a alteração deste aparelho: ela sai sobre esta versão, com carimbo depois dela.
                    state!.Version = item.Version;
                    state.Clock = content.Clock.ToString();
                    state.Hash = remoteHash;
                    if (localPending.Value <= content.Clock) state.PendingClock = _hlc.Next(now).ToString();
                    if (state.PendingHash == remoteHash) ClearPending(state); // os dois lados já têm o mesmo conteúdo
                    if (item.FromPending is { } lost) RemovePending(lost);
                    continue;
                }
                if (state is not null && state.Hash == remoteHash && (state.PendingClock is null || state.PendingHash == remoteHash))
                {
                    // Mesmo conteúdo dos dois lados: nada a aplicar.
                    state.Version = item.Version;
                    state.Clock = content.Clock.ToString();
                    ClearPending(state);
                    if (item.FromPending is { } same) RemovePending(same);
                    continue;
                }
                if (!names.Add(name)) continue; // o mesmo nome duas vezes no lote: a próxima leitura traz o atual
                batch.Add(new Opened(item, content, remoteHash));
            }
            if (batch.Count == 0) return;

            var report = await _engine.Documents.ApplyAsync(_profileId,
                batch.Select(b => new SyncIncoming(b.Content.Name, b.Content.Data)).ToList(), ct);
            SyncChangeMarker.TryConsume(_profileId); // o sinal agora é da própria aplicação (a detecção seguinte a cobre)
            var byName = batch.ToDictionary(b => b.Content.Name, StringComparer.Ordinal);
            foreach (var name in report.Applied.Concat(report.KeptInUse))
                if (byName.TryGetValue(name, out var opened)) Accept(opened);
            foreach (var problem in report.Deferred)
                if (byName.TryGetValue(problem.Name, out var opened)) Defer(opened, problem.Issue, rejected: false);
            foreach (var problem in report.Rejected)
                if (byName.TryGetValue(problem.Name, out var opened)) Defer(opened, problem.Issue, rejected: true);
            _result.Received += report.Applied.Count + report.KeptInUse.Count;
            _result.DataChanged |= report.AnyChange;
            _result.ProfileChanged |= report.ProfileChanged;
            _result.SettingsChanged |= report.SettingsChanged;
            _applied |= report.AnyChange;
        }

        /// <summary>Aplicado (ou mantido em uso): o combinado passa a ser o documento recebido.</summary>
        private void Accept(Opened opened)
        {
            var name = opened.Content.Name;
            var state = _states.GetValueOrDefault(name) ?? AddState(name);
            state.Version = opened.Item.Version;
            state.Clock = opened.Content.Clock.ToString();
            state.Hash = opened.RemoteHash;
            ClearPending(state);
            if (opened.Item.FromPending is { } row) RemovePending(row);
        }

        /// <summary>
        /// Venceu, mas não pôde ser aplicado agora: fica pendente. A alteração local que perdeu deixa de sair (o recebido a
        /// substitui quando for aplicado); uma edição feita aqui depois disso vale mais que ele.
        /// </summary>
        private void Defer(Opened opened, SyncIssue issue, bool rejected)
        {
            StorePending(opened.Item, opened, issue, rejected);
            if (_states.TryGetValue(opened.Content.Name, out var state)) ClearPending(state);
        }

        private void StorePending(Incoming item, Opened? opened, SyncIssue issue, bool rejected)
        {
            var row = item.FromPending;
            if (row is null)
            {
                row = new SyncPendingDocument { DocId = item.DocId, ReceivedAt = Now };
                _uow.Sync.AddPending(row);
                _pendingByDocId[item.DocId] = row;
            }
            if (row.Name is not null && _pendingByName.TryGetValue(row.Name, out var byName) && ReferenceEquals(byName, row))
                _pendingByName.Remove(row.Name);
            row.Version = item.Version;
            row.Payload = item.Payload;
            row.Name = opened?.Content.Name;
            row.Clock = opened?.Content.Clock.ToString();
            row.RemoteHash = opened?.RemoteHash;
            row.LocalHash = row.Name is null ? null : _localHashes.GetValueOrDefault(row.Name);
            row.Issue = issue.ToString();
            row.Rejected = rejected;
            row.AppVersion = _engine.Options.AppVersion;
            if (row.Name is not null) _pendingByName[row.Name] = row;
        }

        // ---- Envio ----

        /// <summary>Envia as alterações; devolve quantas voltaram em conflito (resolvidas na rodada seguinte).</summary>
        private async Task<int> PushAsync(CancellationToken ct)
        {
            // Inclusões e alterações na ordem de aplicação; exclusões no fim, na ordem inversa (filhos antes dos pais).
            var queue = _states.Values
                .Where(s => s.PendingClock is not null && _outgoing.ContainsKey(s.Name))
                .OrderBy(s => s.PendingHash is null ? 1 : 0)
                .ThenBy(s => s.PendingHash is null ? -KindOrder(s.Name) : KindOrder(s.Name))
                .ThenBy(s => s.Name, StringComparer.Ordinal)
                .ToList();
            if (queue.Count == 0)
            {
                _link.QuotaFullAt = null;
                return 0;
            }

            var totals = new PushTotals();
            var batch = new List<(SyncDocState State, SyncPushItem Item)>();
            var bytes = 0;
            Report(SyncStage.Sending, 0, queue.Count);
            foreach (var state in queue)
            {
                SyncSealedDocument sealedDoc;
                try
                {
                    sealedDoc = SyncEnvelope.Seal(_keys!,
                        new SyncEnvelopeContent(state.Name, SyncClock.Parse(state.PendingClock!), _outgoing[state.Name]));
                }
                catch (SyncEnvelopeException)
                {
                    _result.TooLarge++;
                    continue;
                }
                // Na conta há uma versão de um app mais novo, que este ainda não abre: ela não é sobrescrita.
                if (_pendingByDocId.TryGetValue(sealedDoc.DocId, out var newer) && newer.Name is null) continue;
                if (batch.Count == SyncApi.MaxPushItems || bytes + sealedDoc.Payload.Length > SyncApi.MaxPushPayloadBytes)
                {
                    if (!await FlushAsync(batch, totals, queue.Count, ct)) return 1; // conta nova: tudo recomeça
                    batch.Clear();
                    bytes = 0;
                }
                batch.Add((state, new SyncPushItem(sealedDoc.DocId, state.Version, sealedDoc.Payload)));
                bytes += sealedDoc.Payload.Length;
            }
            if (batch.Count > 0 && !await FlushAsync(batch, totals, queue.Count, ct)) return 1;
            _result.QuotaFull |= totals.Quota;
            _link.QuotaFullAt = totals.Quota ? _link.QuotaFullAt ?? Now : null;
            await SaveAsync(ct);
            return totals.Conflicts;
        }

        private sealed class PushTotals
        {
            public int Sent;
            public int Conflicts;
            public bool Quota;
        }

        /// <summary>Envia um lote. Falso se a conta foi recriada (época nova).</summary>
        private async Task<bool> FlushAsync(List<(SyncDocState State, SyncPushItem Item)> batch, PushTotals totals, int queued,
            CancellationToken ct)
        {
            var request = new SyncPushRequest(batch.Select(b => b.Item).ToList());
            var response = await _session!.CallAsync(token => _engine.Api.PushAsync(token, request, ct), ct);
            if (await CheckEpochAsync(response.Epoch, ct)) return false;
            _link.BytesUsed = response.BytesUsed;
            var byDocId = batch.ToDictionary(b => b.Item.DocId, b => b.State, StringComparer.Ordinal);
            foreach (var r in response.Results)
            {
                if (!byDocId.TryGetValue(r.DocId, out var state)) continue;
                switch (r.Status)
                {
                    case SyncPushStatus.Stored:
                        state.Version = r.Version;
                        state.Clock = state.PendingClock;
                        state.Hash = state.PendingHash;
                        ClearPending(state);
                        totals.Sent++;
                        _result.Sent++;
                        break;
                    case SyncPushStatus.Conflict:
                        totals.Conflicts++;
                        // Outra versão chegou antes. Mais nova que a leitura: a próxima leitura a traz e decide pelo
                        // carimbo. Já lida e não aplicável (envelope corrompido): a versão deste aparelho a substitui.
                        if (r.Version <= _link.Cursor && r.Version > state.Version) state.Version = r.Version;
                        break;
                    case SyncPushStatus.QuotaExceeded:
                        totals.Quota = true;
                        break;
                }
            }
            // As versões gravadas num envio são seguidas (o servidor trava a conta durante o envio). Se começam logo depois
            // do cursor, nada de outro aparelho ficou no meio: o cursor pula o que este aparelho acabou de enviar.
            var stored = response.Results.Where(r => r.Status == SyncPushStatus.Stored).Select(r => r.Version).ToList();
            if (stored.Count > 0 && stored.Min() == _link.Cursor + 1 && stored.Max() - stored.Min() + 1 == stored.Count)
                _link.Cursor = stored.Max();
            await SaveAsync(ct);
            Report(SyncStage.Sending, totals.Sent, queued);
            return true;
        }

        // ---- Conta ----

        /// <summary>
        /// Época nova: a conta foi excluída e criada de novo com a mesma chave. O aparelho esquece o cursor e as versões
        /// que conhecia, e tudo o que está no escopo volta a ser enviado.
        /// </summary>
        private async Task<bool> CheckEpochAsync(Guid epoch, CancellationToken ct)
        {
            if (epoch == _link.Epoch) return false;
            Forget();
            _link.Epoch = epoch;
            _link.Cursor = 0;
            _link.BytesUsed = null;
            _link.QuotaFullAt = null;
            await DetectAsync(ct);
            await SaveAsync(ct);
            return true;
        }

        private void Forget()
        {
            foreach (var state in _states.Values) _uow.Sync.RemoveState(state);
            foreach (var row in _pendingByDocId.Values) _uow.Sync.RemovePending(row);
            _states.Clear();
            _pendingByDocId.Clear();
            _pendingByName.Clear();
            _outgoing.Clear();
            _localHashes.Clear();
        }

        // ---- Apoio ----

        private void ClearPending(SyncDocState state)
        {
            state.PendingClock = null;
            state.PendingHash = null;
            _outgoing.Remove(state.Name);
        }

        private SyncDocState AddState(string name)
        {
            var state = new SyncDocState { Name = name };
            _uow.Sync.AddState(state);
            _states[name] = state;
            return state;
        }

        private void RemoveState(SyncDocState state)
        {
            _uow.Sync.RemoveState(state);
            _states.Remove(state.Name);
        }

        private void RemovePending(SyncPendingDocument row)
        {
            _uow.Sync.RemovePending(row);
            _pendingByDocId.Remove(row.DocId);
            if (row.Name is not null && _pendingByName.TryGetValue(row.Name, out var byName) && ReferenceEquals(byName, row))
                _pendingByName.Remove(row.Name);
        }

        private static int KindOrder(string name) => SyncDocName.TryParse(name, out var parsed) ? (int)parsed.Kind : int.MaxValue;

        private void Report(SyncStage stage, int done, int total) => _progress?.Report(new SyncProgress(stage, done, total));
    }
}
