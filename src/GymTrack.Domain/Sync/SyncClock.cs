using System.Globalization;
using System.Security.Cryptography;

namespace GymTrack.Domain.Sync;

/// <summary>
/// Carimbo de um relógio lógico híbrido (HLC): milissegundos do relógio, contador e o aparelho que gerou. Ordena as
/// versões de um documento entre aparelhos: vence a de maior carimbo (a edição mais recente). O contador separa
/// edições no mesmo milissegundo; o aparelho desempata, e por isso dois aparelhos nunca geram o mesmo carimbo.
/// Texto: "0193b3c5d6e7-0000-a1b2c3d4e5f60718" (ordenável, igual em todas as plataformas).
/// </summary>
public readonly record struct SyncClock(long Millis, int Counter, string Node) : IComparable<SyncClock>
{
    /// <summary>Tamanho do identificador do aparelho (hexadecimal minúsculo).</summary>
    public const int NodeLength = 16;
    public const int MaxCounter = 0xFFFF;
    public const long MaxMillis = 0xFFFF_FFFF_FFFF;

    public int CompareTo(SyncClock other)
    {
        var c = Millis.CompareTo(other.Millis);
        if (c != 0) return c;
        c = Counter.CompareTo(other.Counter);
        return c != 0 ? c : string.CompareOrdinal(Node, other.Node);
    }

    public static bool operator <(SyncClock a, SyncClock b) => a.CompareTo(b) < 0;
    public static bool operator >(SyncClock a, SyncClock b) => a.CompareTo(b) > 0;
    public static bool operator <=(SyncClock a, SyncClock b) => a.CompareTo(b) <= 0;
    public static bool operator >=(SyncClock a, SyncClock b) => a.CompareTo(b) >= 0;

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Millis:x12}-{Counter:x4}-{Node}");

    public static bool TryParse(string? text, out SyncClock clock)
    {
        clock = default;
        // 12 + 1 + 4 + 1 + 16
        if (text is not { Length: 34 } || text[12] != '-' || text[17] != '-') return false;
        if (!IsLowerHex(text.AsSpan(0, 12)) || !IsLowerHex(text.AsSpan(13, 4)) || !IsValidNode(text[18..])) return false;
        clock = new SyncClock(
            long.Parse(text.AsSpan(0, 12), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture),
            int.Parse(text.AsSpan(13, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture),
            text[18..]);
        return true;
    }

    public static SyncClock Parse(string text) =>
        TryParse(text, out var clock) ? clock : throw new FormatException("Carimbo de sincronização inválido.");

    /// <summary>Identificador novo para um aparelho (aleatório; não identifica a pessoa nem o aparelho físico).</summary>
    public static string NewNode() => RandomNumberGenerator.GetHexString(NodeLength, lowercase: true);

    public static bool IsValidNode(string? node) => node is { Length: NodeLength } && IsLowerHex(node);

    private static bool IsLowerHex(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
            if (c is not (>= '0' and <= '9' or >= 'a' and <= 'f')) return false;
        return true;
    }

    internal static long MillisOf(DateTime utcNow)
    {
        var ticks = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc).Ticks - DateTime.UnixEpoch.Ticks;
        return Math.Clamp(ticks / TimeSpan.TicksPerMillisecond, 0, MaxMillis);
    }
}

/// <summary>
/// Relógio lógico híbrido de um aparelho (Kulkarni et al., 2014): nunca anda para trás, mesmo se o relógio do sistema
/// voltar, e ao receber um carimbo de outro aparelho passa a ficar à frente dele. Assim, uma edição feita depois de
/// ver a de outro aparelho sempre tem carimbo maior que ela. O último carimbo é guardado com a ligação do perfil.
/// </summary>
public sealed class HybridLogicalClock
{
    private readonly Lock _lock = new();
    private long _millis;
    private int _counter;

    public HybridLogicalClock(string node, SyncClock? last = null)
    {
        if (!SyncClock.IsValidNode(node)) throw new ArgumentException("Identificador de aparelho inválido.", nameof(node));
        Node = node;
        if (last is { } l)
        {
            _millis = l.Millis;
            _counter = l.Counter;
        }
    }

    public string Node { get; }

    /// <summary>Último carimbo gerado ou observado (para guardar e recriar o relógio).</summary>
    public SyncClock Last
    {
        get { lock (_lock) return new SyncClock(_millis, _counter, Node); }
    }

    /// <summary>Carimbo para uma alteração feita neste aparelho.</summary>
    public SyncClock Next(DateTime utcNow)
    {
        lock (_lock)
        {
            var physical = SyncClock.MillisOf(utcNow);
            if (physical > _millis)
            {
                _millis = physical;
                _counter = 0;
            }
            else
            {
                Increment();
            }
            return new SyncClock(_millis, _counter, Node);
        }
    }

    /// <summary>Registra um carimbo recebido: as próximas alterações deste aparelho ficam depois dele.</summary>
    public void Observe(SyncClock remote, DateTime utcNow)
    {
        lock (_lock)
        {
            var physical = SyncClock.MillisOf(utcNow);
            var max = Math.Max(Math.Max(_millis, remote.Millis), physical);
            if (max == _millis && max == remote.Millis)
                _counter = Math.Max(_counter, remote.Counter);
            else if (max == remote.Millis)
                _counter = remote.Counter;
            else if (max != _millis)
                _counter = 0;
            _millis = max;
            // Observe só alcança o maior carimbo visto; a próxima alteração (Next) fica depois dele.
        }
    }

    private void Increment()
    {
        if (_counter < SyncClock.MaxCounter)
        {
            _counter++;
            return;
        }
        // Contador esgotado no mesmo milissegundo: avança o milissegundo lógico.
        _millis = Math.Min(_millis + 1, SyncClock.MaxMillis);
        _counter = 0;
    }
}
