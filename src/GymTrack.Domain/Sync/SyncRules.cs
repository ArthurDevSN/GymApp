using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Sync;

/// <summary>
/// O que sai do aparelho na sincronização (decisão D19, docs/sincronizacao.md). Ficam só no aparelho: dados de exemplo,
/// treinos em andamento, dados da plataforma de saúde (cada aparelho importa os seus), fotos e mídias, lembretes,
/// recordes (derivados) e as preferências do aparelho (tema, som, vibração, tela ligada), além de PIN e foto do perfil.
/// </summary>
public static class SyncScope
{
    /// <summary>Digitado no GymTrack ou importado de arquivo. Plataformas de saúde são espelho do aparelho e não sobem.</summary>
    public static bool IncludesSource(DataSource source) => source is DataSource.Manual or DataSource.FileImport;

    public static bool Includes(Profile profile) => !profile.IsSample;

    /// <summary>Só treinos concluídos: o treino em andamento sobe quando termina.</summary>
    public static bool Includes(WorkoutSession session) => session.Status == SessionStatus.Completed && !session.IsSample;

    public static bool Includes(TrainingProgram program) => !program.IsSample;

    public static bool Includes(TrainingCycle cycle) => !cycle.IsSample;

    public static bool Includes(WaterEntry entry) => !entry.IsSample;

    public static bool Includes(BodyMeasurement measurement) => !measurement.IsSample && IncludesSource(measurement.Source);

    public static bool Includes(BodyCircumference circumference) => !circumference.IsSample && IncludesSource(circumference.Source);

    public static bool Includes(DailyHealthValue value) => !value.IsSample && IncludesSource(value.Source);

    public static bool Includes(ActivitySession activity) => !activity.IsSample && IncludesSource(activity.Source);

    /// <summary>Camada pessoal com algo além dos padrões (a imagem escolhida é do aparelho e não conta).</summary>
    public static bool HasSyncedData(ProfileExerciseState state) =>
        state.IsFavorite || state.Notes is not null || state.DefaultRestSeconds is not null || state.IsArchived;

    public static bool HasSyncedData(ProfileFoodState state) => state.IsFavorite || state.IsArchived;
}

/// <summary>Conflito entre a versão local e a recebida de um documento: vence a do maior carimbo (exclusões incluídas).</summary>
public static class SyncConflict
{
    public static bool RemoteWins(SyncClock? local, SyncClock remote) => local is not { } l || remote > l;
}

/// <summary>Versão de ficha numa junção: id, número e criação.</summary>
public sealed record TemplateVersionSlot(Guid Id, int Number, DateTime CreatedAt);

/// <summary>
/// Duas versões da mesma ficha criadas offline em aparelhos diferentes podem ter o mesmo número. Fica com o número
/// a criada antes (no empate, a de menor id); a outra passa para o número seguinte ao maior da ficha. A regra é a
/// mesma nos dois aparelhos, então os dois chegam à mesma numeração. O snapshot das sessões não muda (invariante 1).
/// </summary>
public static class TemplateVersionNumbering
{
    public static bool Precedes(TemplateVersionSlot a, TemplateVersionSlot b) =>
        a.CreatedAt != b.CreatedAt ? a.CreatedAt < b.CreatedAt : a.Id.CompareTo(b.Id) < 0;

    /// <summary>
    /// Números depois de receber <paramref name="incoming"/>, dadas as versões locais da ficha: o número da recebida e,
    /// se houver colisão, o novo número da local que cede. Versões sem mudança não aparecem, exceto a recebida.
    /// </summary>
    public static IReadOnlyDictionary<Guid, int> Merge(IReadOnlyCollection<TemplateVersionSlot> local, TemplateVersionSlot incoming)
    {
        var others = local.Where(v => v.Id != incoming.Id).ToList();
        var result = new Dictionary<Guid, int> { [incoming.Id] = incoming.Number };
        var clash = others.FirstOrDefault(v => v.Number == incoming.Number);
        if (clash is null) return result;
        var next = Math.Max(others.Max(v => v.Number), incoming.Number) + 1;
        if (Precedes(clash, incoming)) result[incoming.Id] = next;
        else result[clash.Id] = next;
        return result;
    }
}

/// <summary>
/// Um programa ativo por perfil. Se cada aparelho ativou um programa offline, fica ativo o atualizado por último
/// (no empate, o de maior id) e o outro fica inativo, nos dois aparelhos. Nunca ativa um programa sozinho.
/// </summary>
public static class ActiveProgramRule
{
    public static bool FirstStaysActive(Guid firstId, DateTime firstUpdatedAt, Guid secondId, DateTime secondUpdatedAt) =>
        firstUpdatedAt != secondUpdatedAt ? firstUpdatedAt > secondUpdatedAt : firstId.CompareTo(secondId) > 0;
}
