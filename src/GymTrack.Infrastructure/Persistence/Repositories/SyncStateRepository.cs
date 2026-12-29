using GymTrack.Application.Abstractions;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.Infrastructure.Persistence.Repositories;

/// <summary>
/// Estado da sincronização do perfil do contexto. Tudo passa pelo filtro global do perfil: nada de outro perfil é lido
/// ou apagado aqui (a exclusão de perfil e a restauração do backup apagam estas tabelas pelo código de manutenção). A
/// única exceção, documentada, é <see cref="FindProfileUsingAccountAsync"/>.
/// </summary>
internal sealed class SyncStateRepository(GymTrackDbContext db) : ISyncStateRepository
{
    public Task<SyncLink?> GetLinkAsync(CancellationToken ct = default) => db.SyncLinks.SingleOrDefaultAsync(ct);

    public void AddLink(SyncLink link) => db.SyncLinks.Add(link);

    public async Task ClearAsync(CancellationToken ct = default)
    {
        await ForgetDocumentsAsync(ct);
        await db.SyncLinks.ExecuteDeleteAsync(ct);
    }

    public async Task ForgetDocumentsAsync(CancellationToken ct = default)
    {
        await db.SyncPendingDocuments.ExecuteDeleteAsync(ct);
        await db.SyncDocStates.ExecuteDeleteAsync(ct);
    }

    // Exceção documentada (invariante 6 do CLAUDE.md): só diz qual perfil já usa a conta, sem ler mais nada dele.
    public Task<Guid?> FindProfileUsingAccountAsync(string accountId, CancellationToken ct = default) =>
        db.SyncLinks.IgnoreQueryFilters()
            .Where(l => l.AccountId == accountId && l.Status == SyncLinkStatus.Active)
            .Select(l => (Guid?)l.ProfileId)
            .FirstOrDefaultAsync(ct);

    public Task<List<SyncDocState>> ListStatesAsync(CancellationToken ct = default) => db.SyncDocStates.ToListAsync(ct);

    public void AddState(SyncDocState state) => db.SyncDocStates.Add(state);

    public void RemoveState(SyncDocState state) => db.SyncDocStates.Remove(state);

    public Task<List<SyncPendingDocument>> ListPendingAsync(CancellationToken ct = default) =>
        db.SyncPendingDocuments.OrderBy(p => p.Version).ToListAsync(ct);

    public void AddPending(SyncPendingDocument document) => db.SyncPendingDocuments.Add(document);

    public void RemovePending(SyncPendingDocument document) => db.SyncPendingDocuments.Remove(document);

    public async Task<(int Outgoing, int Waiting, int Rejected)> CountAsync(CancellationToken ct = default)
    {
        var outgoing = await db.SyncDocStates.CountAsync(s => s.PendingClock != null, ct);
        var waiting = await db.SyncPendingDocuments.CountAsync(p => !p.Rejected, ct);
        var rejected = await db.SyncPendingDocuments.CountAsync(p => p.Rejected, ct);
        return (outgoing, waiting, rejected);
    }
}
