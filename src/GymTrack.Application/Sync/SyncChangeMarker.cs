using System.Collections.Concurrent;

namespace GymTrack.Application.Sync;

/// <summary>
/// Sinal de que um perfil gravou algo desde a última detecção da sincronização. É só um atalho para a detecção feita ao
/// sair do app (carimbo perto da hora da edição, mesmo sem rede): a sincronização completa sempre compara tudo, porque há
/// gravações que não passam pelo SaveChanges (exclusões em massa).
/// </summary>
public static class SyncChangeMarker
{
    private static readonly ConcurrentDictionary<Guid, byte> Changed = new();

    /// <summary>Chamado pelo banco ao salvar dados do perfil (exceto o próprio estado da sincronização).</summary>
    public static void Mark(Guid profileId) => Changed[profileId] = 0;

    /// <summary>Verdadeiro (e limpa o sinal) se o perfil gravou algo desde a última chamada.</summary>
    public static bool TryConsume(Guid profileId) => Changed.TryRemove(profileId, out _);
}
