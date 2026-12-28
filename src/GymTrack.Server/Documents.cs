using GymTrack.Application.Sync;
using GymTrack.Server.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GymTrack.Server;

/// <summary>
/// Documentos de uma conta. Cada gravação recebe a versão seguinte da conta, e a leitura usa essa versão como cursor.
/// O servidor nunca decide qual edição vence: um envio com versão esperada diferente da atual volta como conflito, e o
/// app baixa a versão do servidor, decide pelo carimbo (que só ele lê) e envia de novo.
/// </summary>
internal sealed class DocumentService(SyncDbContext db, TimeProvider time, IOptions<SyncServerOptions> options)
{
    /// <summary>Mudanças depois de <paramref name="since"/>, em ordem, até o limite de itens e de bytes da página.</summary>
    public async Task<SyncPullResponse> PullAsync(Guid accountId, long since, int limit, CancellationToken ct)
    {
        // Primeiro só versões e tamanhos (sem carregar os envelopes), para cortar a página no limite de bytes.
        var heads = await db.Documents.AsNoTracking()
            .Where(d => d.AccountId == accountId && d.Version > since)
            .OrderBy(d => d.Version).Take(limit + 1)
            .Select(d => new { d.Version, d.Size })
            .ToListAsync(ct);
        var more = heads.Count > limit;
        long bytes = 0, upTo = since;
        var count = 0;
        foreach (var head in heads.Take(limit))
        {
            if (count > 0 && bytes + head.Size > SyncApi.MaxPullPayloadBytes)
            {
                more = true;
                break;
            }
            bytes += head.Size;
            upTo = head.Version;
            count++;
        }

        // Um documento alterado entre as duas consultas ganhou versão maior que upTo: vem na próxima página.
        var documents = count == 0
            ? []
            : await db.Documents.AsNoTracking()
                .Where(d => d.AccountId == accountId && d.Version > since && d.Version <= upTo)
                .OrderBy(d => d.Version)
                .Select(d => new SyncPulledDocument(d.DocId, d.Version, d.Payload))
                .ToListAsync(ct);
        return new SyncPullResponse(accountId, documents, upTo, more);
    }

    /// <summary>Grava um lote já validado. Nulo se a conta não existe mais.</summary>
    public async Task<SyncPushResponse?> PushAsync(Guid accountId, IReadOnlyList<SyncPushItem> items, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Um envio por vez em cada conta: a trava na linha da conta impede que dois aparelhos passem pela mesma versão
        // esperada ao mesmo tempo e garante que as versões novas fiquem em ordem de gravação.
        var account = (await db.Accounts.FromSql($"SELECT * FROM accounts WHERE id = {accountId} FOR UPDATE").ToListAsync(ct))
            .SingleOrDefault();
        if (account is null) return null;

        var ids = items.Select(i => i.DocId).ToList();
        var heads = await db.Documents.AsNoTracking()
            .Where(d => d.AccountId == accountId && ids.Contains(d.DocId))
            .Select(d => new { d.DocId, d.Version, d.Size })
            .ToDictionaryAsync(d => d.DocId, StringComparer.Ordinal, ct);

        var quota = options.Value.QuotaBytes;
        var results = new List<SyncPushResult>(items.Count);
        foreach (var item in items)
        {
            heads.TryGetValue(item.DocId, out var head);
            var current = head?.Version ?? 0;
            if (current != item.BaseVersion)
            {
                results.Add(new SyncPushResult(item.DocId, SyncPushStatus.Conflict, current));
                continue;
            }
            if (head is null && account.DocumentCount >= options.Value.MaxDocuments)
            {
                results.Add(new SyncPushResult(item.DocId, SyncPushStatus.QuotaExceeded, current));
                continue;
            }
            var oldSize = head?.Size ?? 0;
            var newSize = item.Payload.Length;
            // Acima da cota, ainda aceita o que não aumenta o uso (as exclusões são envelopes pequenos).
            if (newSize > oldSize && account.BytesUsed - oldSize + newSize > quota)
            {
                results.Add(new SyncPushResult(item.DocId, SyncPushStatus.QuotaExceeded, current));
                continue;
            }

            var version = ++account.LastVersion;
            if (head is null)
            {
                db.Documents.Add(new StoredDocument
                {
                    AccountId = accountId, DocId = item.DocId, Version = version, Payload = item.Payload, Size = newSize, UpdatedAt = now
                });
                account.DocumentCount++;
            }
            else
            {
                // Atualização sem carregar o envelope anterior.
                var stored = new StoredDocument { AccountId = accountId, DocId = item.DocId };
                db.Documents.Attach(stored);
                stored.Version = version;
                stored.Payload = item.Payload;
                stored.Size = newSize;
                stored.UpdatedAt = now;
            }
            account.BytesUsed += newSize - oldSize;
            results.Add(new SyncPushResult(item.DocId, SyncPushStatus.Stored, version));
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new SyncPushResponse(accountId, results, account.BytesUsed);
    }
}
