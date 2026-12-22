using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Services;

/// <summary>
/// Trecho da lista de exercícios: um exercício solto ou um grupo (dois ou mais exercícios vizinhos feitos em sequência).
/// <paramref name="Start"/> e <paramref name="Count"/> são posições na lista; <paramref name="Letter"/> é a letra do grupo (A, B…).
/// </summary>
public sealed record GroupBlock(int Start, int Count, int? GroupNumber, string? Letter)
{
    public bool IsGroup => GroupNumber is not null;

    public bool Contains(int index) => index >= Start && index < Start + Count;
}

/// <summary>Nova ordem (posição nova → posição antiga) e os números de grupo nessa ordem.</summary>
public sealed record GroupingResult(int[] Order, int?[] Groups)
{
    public bool Changed(IReadOnlyList<int?> before) =>
        Order.Where((old, i) => old != i).Any() || Groups.Where((g, i) => g != before[i]).Any();
}

/// <summary>
/// Regras dos grupos de exercícios (superset, bi-set, tri-set, série gigante, circuito) de uma ficha ou de uma sessão.
/// O grupo é guardado como um número em cada exercício; vale a sequência: exercícios vizinhos com o mesmo número formam
/// o grupo, um grupo tem pelo menos dois exercícios e os números são 1, 2, 3… na ordem da lista. Toda operação
/// devolve números já normalizados.
/// </summary>
public static class ExerciseGrouping
{
    /// <summary>
    /// Normaliza os números de grupo de uma lista ordenada: cada sequência de vizinhos com o mesmo número é um grupo;
    /// uma sequência de um exercício só fica solta (inclusive o que foi arrastado para fora do grupo); os grupos são
    /// renumerados 1, 2, 3… na ordem em que aparecem.
    /// </summary>
    public static int?[] Normalize(IReadOnlyList<int?> groups)
    {
        var result = new int?[groups.Count];
        var next = 1;
        var i = 0;
        while (i < groups.Count)
        {
            var end = RunEnd(groups, i);
            if (groups[i] is not null && end - i >= 2)
            {
                for (var k = i; k < end; k++) result[k] = next;
                next++;
            }
            i = end;
        }
        return result;
    }

    /// <summary>Trechos da lista (depois de normalizar): exercícios soltos e grupos, com a letra de cada grupo.</summary>
    public static IReadOnlyList<GroupBlock> Blocks(IReadOnlyList<int?> groups)
    {
        var normalized = Normalize(groups);
        var blocks = new List<GroupBlock>();
        var letters = 0;
        var i = 0;
        while (i < normalized.Length)
        {
            var end = RunEnd(normalized, i);
            blocks.Add(normalized[i] is { } g ? new GroupBlock(i, end - i, g, Letter(letters++)) : new GroupBlock(i, 1, null, null));
            i = end;
        }
        return blocks;
    }

    /// <summary>Letra do grupo pela ordem: A…Z, depois AA, AB…</summary>
    public static string Letter(int index)
    {
        var letters = "";
        for (var n = index + 1; n > 0; n /= 26)
        {
            n--;
            letters = (char)('A' + n % 26) + letters;
        }
        return letters;
    }

    /// <summary>Código do exercício no grupo: letra do grupo + posição (A1, A2…).</summary>
    public static string Code(GroupBlock block, int index) => $"{block.Letter}{index - block.Start + 1}";

    /// <summary>
    /// Tipo do grupo pela quantidade de exercícios e pelos grupos musculares principais: dois do mesmo músculo, bi-set;
    /// de músculos diferentes, superset; três do mesmo, tri-set; quatro ou mais do mesmo, série gigante; três ou mais
    /// de músculos diferentes, circuito.
    /// </summary>
    public static ExerciseGroupKind Kind(IReadOnlyCollection<int> primaryMuscleGroupIds)
    {
        var same = primaryMuscleGroupIds.Distinct().Count() <= 1;
        return primaryMuscleGroupIds.Count switch
        {
            <= 2 => same ? ExerciseGroupKind.BiSet : ExerciseGroupKind.Superset,
            3 => same ? ExerciseGroupKind.TriSet : ExerciseGroupKind.Circuit,
            _ => same ? ExerciseGroupKind.GiantSet : ExerciseGroupKind.Circuit
        };
    }

    /// <summary>Posições dos exercícios do grupo de <paramref name="index"/> (só ele, se estiver solto).</summary>
    public static IReadOnlyList<int> Members(IReadOnlyList<int?> groups, int index)
    {
        var block = Blocks(groups).FirstOrDefault(b => b.Contains(index));
        return block is null ? [] : Enumerable.Range(block.Start, block.Count).ToList();
    }

    /// <summary>
    /// Junta o exercício <paramref name="index"/> ao seguinte: cria um grupo com os dois, põe um deles no grupo do outro
    /// ou une dois grupos vizinhos.
    /// </summary>
    public static int?[] JoinWithNext(IReadOnlyList<int?> groups, int index)
    {
        var normalized = Normalize(groups);
        if (index < 0 || index >= normalized.Length - 1) return normalized;
        var a = normalized[index];
        var b = normalized[index + 1];
        var target = a ?? b ?? (normalized.Max() ?? 0) + 1;
        var result = normalized.ToArray();
        for (var k = 0; k < result.Length; k++)
            if ((a is not null && result[k] == a) || (b is not null && result[k] == b))
                result[k] = target;
        result[index] = target;
        result[index + 1] = target;
        return Normalize(result);
    }

    /// <summary>
    /// Tira o exercício do grupo. O primeiro e o último ficam onde estão; um do meio vai para logo depois do grupo, para
    /// os outros continuarem seguidos. Um grupo que fica com um exercício só se desfaz.
    /// </summary>
    public static GroupingResult Separate(IReadOnlyList<int?> groups, int index)
    {
        var normalized = Normalize(groups);
        var order = Enumerable.Range(0, normalized.Length).ToList();
        if (index < 0 || index >= normalized.Length || normalized[index] is null)
            return new GroupingResult([.. order], normalized);

        var block = Blocks(normalized).First(b => b.Contains(index));
        var end = block.Start + block.Count - 1;
        var result = normalized.ToList();
        result[index] = null;
        if (index != block.Start && index != end)
        {
            order.RemoveAt(index);
            order.Insert(end, index);
            result.RemoveAt(index);
            result.Insert(end, null);
        }
        return new GroupingResult([.. order], Normalize(result));
    }

    /// <summary>
    /// Move o exercício uma posição para cima (<paramref name="delta"/> negativo) ou para baixo. Dentro do grupo, troca de
    /// lugar com o vizinho do mesmo grupo; na ponta do grupo, o grupo inteiro anda; um exercício solto pula o grupo
    /// vizinho inteiro (para entrar num grupo, use <see cref="JoinWithNext"/>).
    /// </summary>
    public static GroupingResult Move(IReadOnlyList<int?> groups, int index, int delta)
    {
        var normalized = Normalize(groups);
        var identity = new GroupingResult(Enumerable.Range(0, normalized.Length).ToArray(), normalized);
        if (index < 0 || index >= normalized.Length || delta == 0) return identity;
        var step = Math.Sign(delta);
        var neighbor = index + step;
        if (normalized[index] is { } g && neighbor >= 0 && neighbor < normalized.Length && normalized[neighbor] == g)
        {
            var order = identity.Order.ToArray();
            (order[index], order[neighbor]) = (order[neighbor], order[index]);
            return new GroupingResult(order, normalized);
        }

        var blocks = Blocks(normalized).ToList();
        var current = blocks.FindIndex(b => b.Contains(index));
        var target = current + step;
        if (target < 0 || target >= blocks.Count) return identity;
        (blocks[current], blocks[target]) = (blocks[target], blocks[current]);
        var newOrder = blocks.SelectMany(b => Enumerable.Range(b.Start, b.Count)).ToArray();
        return new GroupingResult(newOrder, Normalize(newOrder.Select(i => normalized[i]).ToArray()));
    }

    /// <summary>
    /// Descanso de cada exercício: num grupo, todos ficam com o descanso do último exercício do grupo, que é o descanso
    /// entre as rodadas (entre os exercícios da rodada não há descanso).
    /// </summary>
    public static int[] RoundRests(IReadOnlyList<int?> groups, IReadOnlyList<int> rests)
    {
        var result = rests.ToArray();
        foreach (var block in Blocks(groups).Where(b => b.IsGroup))
        {
            var rest = rests[block.Start + block.Count - 1];
            for (var k = block.Start; k < block.Start + block.Count; k++) result[k] = rest;
        }
        return result;
    }

    /// <summary>Plano de uma ficha com os grupos normalizados e o descanso de cada grupo unificado (<see cref="RoundRests"/>).</summary>
    public static IReadOnlyList<PlannedExerciseSpec> NormalizePlan(IReadOnlyList<PlannedExerciseSpec> items)
    {
        var groups = Normalize(items.Select(i => i.GroupNumber).ToList());
        var rests = RoundRests(groups, items.Select(i => i.RestSeconds).ToList());
        return items.Select((item, i) => item with { GroupNumber = groups[i], RestSeconds = rests[i] }).ToList();
    }

    private static int RunEnd(IReadOnlyList<int?> groups, int start)
    {
        var end = start + 1;
        if (groups[start] is { } g)
            while (end < groups.Count && groups[end] == g) end++;
        return end;
    }
}

/// <summary>Série de um exercício do grupo, na ordem das séries.</summary>
public readonly record struct GroupSetState(bool IsWarmup, bool IsCompleted);

/// <summary>
/// O que vem depois de concluir uma série num grupo. <paramref name="Rest"/>: hora do descanso (a rodada terminou ou o
/// grupo acabou). <paramref name="NextMember"/> e <paramref name="NextSet"/>: posição, no grupo e nas séries do exercício,
/// da próxima série pendente (nulos quando o grupo acabou).
/// </summary>
public sealed record GroupStep(bool Rest, int? NextMember, int? NextSet)
{
    public bool IsGroupFinished => NextMember is null;
}

/// <summary>
/// Ordem das séries num grupo: uma série de cada exercício por rodada, na ordem do grupo, sem descanso entre eles, e o
/// descanso no fim da rodada. Primeiro as rodadas de aquecimento, depois as de trabalho. Exercícios que já terminaram
/// ficam de fora, e a sequência continua mesmo quando a pessoa conclui séries fora da ordem.
/// </summary>
public static class GroupSequence
{
    /// <param name="members">Séries de cada exercício do grupo, na ordem do grupo, já com a série recém-concluída.</param>
    /// <param name="member">Exercício (posição no grupo) da série recém-concluída.</param>
    /// <param name="completedWasWarmup">Se a série concluída era de aquecimento.</param>
    public static GroupStep After(IReadOnlyList<IReadOnlyList<GroupSetState>> members, int member, bool completedWasWarmup)
    {
        // A rodada continua no próximo exercício do grupo com série pendente da mesma fase.
        for (var m = member + 1; m < members.Count; m++)
            if (FirstPending(members[m], completedWasWarmup) is { } set)
                return new GroupStep(false, m, set);

        // Fim da rodada: descanso; a próxima começa pelo primeiro exercício com série pendente (aquecimento antes).
        var warmupsLeft = members.Any(sets => FirstPending(sets, warmup: true) is not null);
        for (var m = 0; m < members.Count; m++)
            if (FirstPending(members[m], warmupsLeft) is { } set)
                return new GroupStep(true, m, set);
        return new GroupStep(true, null, null);
    }

    private static int? FirstPending(IReadOnlyList<GroupSetState> sets, bool warmup)
    {
        for (var i = 0; i < sets.Count; i++)
            if (!sets[i].IsCompleted && sets[i].IsWarmup == warmup)
                return i;
        return null;
    }
}
