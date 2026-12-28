using System.Globalization;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Sync;

/// <summary>
/// Tipo de documento da sincronização (docs/sincronizacao.md). Um documento leva um registro ou um agregado
/// (o treino com exercícios e séries, a versão da ficha com os exercícios planejados). O nome do documento usa a
/// chave de texto de <see cref="SyncDocKinds"/>, que nunca muda; o número do enum não é gravado em lugar nenhum.
/// A ordem do enum é a ordem de aplicação: um documento só referencia tipos que vêm antes dele.
/// </summary>
public enum SyncDocKind
{
    Profile = 1,
    Settings,
    Exercise,
    Food,
    ExerciseState,
    FoodState,
    Program,
    Template,
    TemplateVersion,
    Cycle,
    Session,
    FoodEntry,
    FavoriteMeal,
    Water,
    BodyMeasurement,
    Circumference,
    DailyValue,
    Activity
}

public static class SyncDocKinds
{
    private static readonly Dictionary<SyncDocKind, string> Keys = new()
    {
        [SyncDocKind.Profile] = "profile",
        [SyncDocKind.Settings] = "settings",
        [SyncDocKind.Exercise] = "exercise",
        [SyncDocKind.Food] = "food",
        [SyncDocKind.ExerciseState] = "exercise-state",
        [SyncDocKind.FoodState] = "food-state",
        [SyncDocKind.Program] = "program",
        [SyncDocKind.Template] = "template",
        [SyncDocKind.TemplateVersion] = "template-version",
        [SyncDocKind.Cycle] = "cycle",
        [SyncDocKind.Session] = "session",
        [SyncDocKind.FoodEntry] = "food-entry",
        [SyncDocKind.FavoriteMeal] = "favorite-meal",
        [SyncDocKind.Water] = "water",
        [SyncDocKind.BodyMeasurement] = "body-measurement",
        [SyncDocKind.Circumference] = "circumference",
        [SyncDocKind.DailyValue] = "daily-value",
        [SyncDocKind.Activity] = "activity",
    };

    private static readonly Dictionary<string, SyncDocKind> ByKey = Keys.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);

    /// <summary>Todos os tipos, na ordem de aplicação (dependências primeiro).</summary>
    public static IReadOnlyList<SyncDocKind> All { get; } = Enum.GetValues<SyncDocKind>().OrderBy(k => (int)k).ToList();

    public static string Key(SyncDocKind kind) => Keys[kind];

    public static bool TryParse(string key, out SyncDocKind kind) => ByKey.TryGetValue(key, out kind);

    /// <summary>Tipos de um único documento por conta (sem chave no nome).</summary>
    public static bool IsSingleton(SyncDocKind kind) => kind is SyncDocKind.Profile or SyncDocKind.Settings;
}

/// <summary>
/// Nome de um documento: o tipo e a chave dentro do tipo ("session:0193…", "exercise-state:lib:supino-reto-barra").
/// O nome só existe dentro do conteúdo cifrado; o servidor vê um identificador derivado dele com a chave da conta.
/// Formas de chave: o id do registro (registros criados no app, iguais em todos os aparelhos);
/// "lib:" + chave da biblioteca ou "own:" + id do item personalizado (camadas pessoais de exercícios e alimentos);
/// "ext:" + origem + id externo (registros importados); a chave natural do dia (medidas digitadas, atividade diária).
/// </summary>
public readonly record struct SyncDocName(SyncDocKind Kind, string Key)
{
    public const string LibraryPrefix = "lib:";
    public const string OwnPrefix = "own:";
    public const string ExternalPrefix = "ext:";

    public static SyncDocName Profile { get; } = new(SyncDocKind.Profile, "");
    public static SyncDocName Settings { get; } = new(SyncDocKind.Settings, "");

    /// <summary>Documento de um registro identificado pelo próprio id.</summary>
    public static SyncDocName Of(SyncDocKind kind, Guid id) => new(kind, IdText(id));

    /// <summary>Camada pessoal de um item: <paramref name="itemRef"/> é uma referência de <see cref="SyncItemRef"/>.</summary>
    public static SyncDocName State(SyncDocKind kind, string itemRef) => new(kind, itemRef);

    /// <summary>Registro importado com identificador de origem: a mesma importação nos dois aparelhos vira um só documento.</summary>
    public static SyncDocName External(SyncDocKind kind, DataSource source, string externalId) =>
        new(kind, string.Create(CultureInfo.InvariantCulture, $"{ExternalPrefix}{(int)source}:{externalId}"));

    /// <summary>Medida digitada: uma por local e por dia.</summary>
    public static SyncDocName ManualCircumference(DateOnly day, CircumferenceSite site) =>
        new(SyncDocKind.Circumference, string.Create(CultureInfo.InvariantCulture, $"day:{DayText(day)}:{(int)site}"));

    /// <summary>Total diário: um por dia, métrica e fonte.</summary>
    public static SyncDocName DailyValue(DateOnly day, DailyMetric metric, DataSource source) =>
        new(SyncDocKind.DailyValue, string.Create(CultureInfo.InvariantCulture, $"{DayText(day)}:{(int)metric}:{(int)source}"));

    public static string IdText(Guid id) => id.ToString("D");

    public static string DayText(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public override string ToString() => Key.Length == 0 ? SyncDocKinds.Key(Kind) : $"{SyncDocKinds.Key(Kind)}:{Key}";

    public static bool TryParse(string? text, out SyncDocName name)
    {
        name = default;
        if (string.IsNullOrEmpty(text)) return false;
        var colon = text.IndexOf(':');
        var kindText = colon < 0 ? text : text[..colon];
        var key = colon < 0 ? "" : text[(colon + 1)..];
        if (!SyncDocKinds.TryParse(kindText, out var kind)) return false;
        if (SyncDocKinds.IsSingleton(kind) != (key.Length == 0)) return false;
        name = new SyncDocName(kind, key);
        return true;
    }

    /// <summary>Id do registro quando a chave é um id (falso para chaves naturais e referências).</summary>
    public bool TryGetId(out Guid id) => Guid.TryParseExact(Key, "D", out id);
}

/// <summary>
/// Referência a um exercício ou alimento dentro de um documento. A biblioteca tem ids diferentes em cada instalação,
/// então é referenciada pela chave estável ("lib:supino-reto-barra"); itens personalizados, pelo id ("own:0193…").
/// </summary>
public static class SyncItemRef
{
    public static string Library(string seedKey) => SyncDocName.LibraryPrefix + seedKey;

    public static string Own(Guid id) => SyncDocName.OwnPrefix + SyncDocName.IdText(id);

    public static bool IsLibrary(string itemRef, out string seedKey)
    {
        seedKey = "";
        if (!itemRef.StartsWith(SyncDocName.LibraryPrefix, StringComparison.Ordinal) || itemRef.Length == SyncDocName.LibraryPrefix.Length)
            return false;
        seedKey = itemRef[SyncDocName.LibraryPrefix.Length..];
        return true;
    }

    public static bool IsOwn(string itemRef, out Guid id)
    {
        id = Guid.Empty;
        return itemRef.StartsWith(SyncDocName.OwnPrefix, StringComparison.Ordinal)
               && Guid.TryParseExact(itemRef.AsSpan(SyncDocName.OwnPrefix.Length), "D", out id);
    }
}
