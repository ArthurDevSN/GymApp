using GymTrack.Domain.Common;

namespace GymTrack.Domain.Services;

/// <summary>
/// Cartões da tela inicial. A ordem e a visibilidade de cada perfil são gravadas pelas chaves de
/// <see cref="DashboardLayout"/> (texto), nunca pelo número: os números só ordenam o catálogo.
/// </summary>
public enum DashboardCard
{
    NextWorkout = 1,
    TodayWorkout = 2,
    Summary = 3,
    LastSession = 4,
    Frequency = 5,
    RecentRecords = 6,
    LoadTrends = 7,
    Steps = 8,
    CaloriesConsumed = 9,
    ActiveCalories = 10,
    EnergyBalance = 11,
    Water = 12,
    CurrentWeight = 13,
    BodyEvolution = 14,
    MuscleRecovery = 15
}

/// <summary>Indicadores que a pessoa escolhe para o cartão "Resumo" (as informações prioritárias).</summary>
public enum DashboardIndicator
{
    SessionsThisWeek = 1,
    SessionsThisMonth = 2,
    DurationThisMonth = 3,
    VolumeThisMonth = 4,
    WeeklyStreak = 5,
    DurationAllTime = 6,
    RecordsThisMonth = 7,
    StepsToday = 8,
    CaloriesToday = 9,
    ProteinToday = 10,
    ActiveEnergyToday = 11,
    EnergyBalanceToday = 12,
    WaterToday = 13,
    CurrentWeight = 14
}

/// <summary>Um cartão no layout, com a visibilidade escolhida.</summary>
public sealed record DashboardCardSetting(DashboardCard Card, bool IsVisible);

/// <summary>
/// Layout da tela inicial de um perfil: ordem e visibilidade de todos os cartões e os indicadores do resumo (de 1 a
/// <see cref="MaxIndicators"/>, em ordem). Gravado como texto em duas colunas de <c>ProfileSettings</c>; nulo = padrão,
/// que é a tela inicial de antes dos cartões configuráveis (os cartões novos começam escondidos, para não sobrecarregar).
/// <para>
/// Formato dos cartões: chaves separadas por ";", na ordem da tela, com "-" antes das escondidas
/// ("next-workout;summary;-steps"). Indicadores: chaves separadas por ";". Na leitura do banco a regra é tolerante
/// (chave desconhecida ou repetida é ignorada; cartão que faltar entra escondido no fim, na ordem do catálogo); na
/// restauração do backup ela é estrita (<see cref="IsValid"/>).
/// </para>
/// </summary>
public sealed class DashboardLayout
{
    public const int MaxIndicators = 6;
    public const int CardsMaxLength = 400;
    public const int IndicatorsMaxLength = 200;

    private static readonly IReadOnlyDictionary<DashboardCard, string> CardKeys = new Dictionary<DashboardCard, string>
    {
        [DashboardCard.NextWorkout] = "next-workout",
        [DashboardCard.TodayWorkout] = "today-workout",
        [DashboardCard.Summary] = "summary",
        [DashboardCard.LastSession] = "last-session",
        [DashboardCard.Frequency] = "frequency",
        [DashboardCard.RecentRecords] = "records",
        [DashboardCard.LoadTrends] = "load-trends",
        [DashboardCard.Steps] = "steps",
        [DashboardCard.CaloriesConsumed] = "calories",
        [DashboardCard.ActiveCalories] = "active-energy",
        [DashboardCard.EnergyBalance] = "energy-balance",
        [DashboardCard.Water] = "water",
        [DashboardCard.CurrentWeight] = "weight",
        [DashboardCard.BodyEvolution] = "body",
        [DashboardCard.MuscleRecovery] = "recovery"
    };

    private static readonly IReadOnlyDictionary<DashboardIndicator, string> IndicatorKeys = new Dictionary<DashboardIndicator, string>
    {
        [DashboardIndicator.SessionsThisWeek] = "week-sessions",
        [DashboardIndicator.SessionsThisMonth] = "month-sessions",
        [DashboardIndicator.DurationThisMonth] = "month-time",
        [DashboardIndicator.VolumeThisMonth] = "month-volume",
        [DashboardIndicator.WeeklyStreak] = "streak",
        [DashboardIndicator.DurationAllTime] = "total-time",
        [DashboardIndicator.RecordsThisMonth] = "month-records",
        [DashboardIndicator.StepsToday] = "steps",
        [DashboardIndicator.CaloriesToday] = "calories",
        [DashboardIndicator.ProteinToday] = "protein",
        [DashboardIndicator.ActiveEnergyToday] = "active-energy",
        [DashboardIndicator.EnergyBalanceToday] = "energy-balance",
        [DashboardIndicator.WaterToday] = "water",
        [DashboardIndicator.CurrentWeight] = "weight"
    };

    private static readonly IReadOnlyDictionary<string, DashboardCard> CardsByKey = CardKeys.ToDictionary(p => p.Value, p => p.Key);
    private static readonly IReadOnlyDictionary<string, DashboardIndicator> IndicatorsByKey = IndicatorKeys.ToDictionary(p => p.Value, p => p.Key);

    /// <summary>Todos os cartões, na ordem do catálogo.</summary>
    public static IReadOnlyList<DashboardCard> AllCards { get; } = Enum.GetValues<DashboardCard>().OrderBy(c => (int)c).ToList();

    /// <summary>Todos os indicadores, na ordem do catálogo.</summary>
    public static IReadOnlyList<DashboardIndicator> AllIndicators { get; } = Enum.GetValues<DashboardIndicator>().OrderBy(i => (int)i).ToList();

    /// <summary>Cartões visíveis no padrão, na ordem da tela inicial de antes dos cartões configuráveis.</summary>
    public static IReadOnlyList<DashboardCard> DefaultVisible { get; } =
    [
        DashboardCard.NextWorkout, DashboardCard.Summary, DashboardCard.LastSession,
        DashboardCard.Frequency, DashboardCard.RecentRecords, DashboardCard.LoadTrends
    ];

    /// <summary>Os quatro indicadores do resumo de antes dos cartões configuráveis.</summary>
    public static IReadOnlyList<DashboardIndicator> DefaultIndicators { get; } =
    [
        DashboardIndicator.SessionsThisWeek, DashboardIndicator.SessionsThisMonth,
        DashboardIndicator.DurationThisMonth, DashboardIndicator.VolumeThisMonth
    ];

    public static DashboardLayout Default { get; } = new(
        DefaultVisible.Select(c => new DashboardCardSetting(c, true))
            .Concat(AllCards.Except(DefaultVisible).Select(c => new DashboardCardSetting(c, false)))
            .ToList(),
        DefaultIndicators);

    private DashboardLayout(IReadOnlyList<DashboardCardSetting> cards, IReadOnlyList<DashboardIndicator> indicators)
    {
        Cards = cards;
        Indicators = indicators;
    }

    /// <summary>Todos os cartões, na ordem da tela, com a visibilidade de cada um.</summary>
    public IReadOnlyList<DashboardCardSetting> Cards { get; }

    /// <summary>Indicadores do resumo, na ordem da tela (de 1 a <see cref="MaxIndicators"/>).</summary>
    public IReadOnlyList<DashboardIndicator> Indicators { get; }

    public IEnumerable<DashboardCard> VisibleCards => Cards.Where(c => c.IsVisible).Select(c => c.Card);

    public bool IsVisible(DashboardCard card) => Cards.Any(c => c.Card == card && c.IsVisible);

    public bool IsDefault => SameAs(Default);

    public static string Key(DashboardCard card) => CardKeys[card];

    public static string Key(DashboardIndicator indicator) => IndicatorKeys[indicator];

    /// <summary>Leitura tolerante do que está gravado (nulo ou vazio = padrão).</summary>
    public static DashboardLayout Parse(string? cards, string? indicators)
    {
        var cardList = new List<DashboardCardSetting>();
        if (!string.IsNullOrWhiteSpace(cards))
        {
            foreach (var token in Tokens(cards))
            {
                var hidden = token.StartsWith('-');
                if (CardsByKey.TryGetValue(hidden ? token[1..] : token, out var card) && cardList.All(c => c.Card != card))
                    cardList.Add(new DashboardCardSetting(card, !hidden));
            }
        }
        var parsedCards = cardList.Count == 0
            ? Default.Cards
            : cardList.Concat(AllCards.Where(c => cardList.All(s => s.Card != c)).Select(c => new DashboardCardSetting(c, false))).ToList();

        var indicatorList = new List<DashboardIndicator>();
        if (!string.IsNullOrWhiteSpace(indicators))
        {
            foreach (var token in Tokens(indicators))
                if (IndicatorsByKey.TryGetValue(token, out var indicator) && !indicatorList.Contains(indicator) && indicatorList.Count < MaxIndicators)
                    indicatorList.Add(indicator);
        }

        return new DashboardLayout(parsedCards, indicatorList.Count == 0 ? DefaultIndicators : indicatorList);
    }

    /// <summary>
    /// Regra estrita do backup: nulo é o padrão; senão, só chaves conhecidas, sem repetir, dentro do tamanho máximo,
    /// e de 1 a <see cref="MaxIndicators"/> indicadores.
    /// </summary>
    public static bool IsValid(string? cards, string? indicators)
    {
        if (cards is not null)
        {
            if (cards.Length > CardsMaxLength) return false;
            var keys = Tokens(cards).ToList();
            if (keys.Count == 0 || keys.Count != keys.Select(k => k.TrimStart('-')).Distinct().Count()) return false;
            if (keys.Any(k => !CardsByKey.ContainsKey(k.StartsWith('-') ? k[1..] : k))) return false;
        }
        if (indicators is not null)
        {
            if (indicators.Length > IndicatorsMaxLength) return false;
            var keys = Tokens(indicators).ToList();
            if (keys.Count is 0 or > MaxIndicators || keys.Count != keys.Distinct().Count()) return false;
            if (keys.Any(k => !IndicatorsByKey.ContainsKey(k))) return false;
        }
        return true;
    }

    /// <summary>Texto da coluna dos cartões (nulo quando igual ao padrão: mudanças futuras do padrão valem para quem não personalizou).</summary>
    public string? CardsValue => Cards.SequenceEqual(Default.Cards)
        ? null
        : string.Join(';', Cards.Select(c => (c.IsVisible ? "" : "-") + CardKeys[c.Card]));

    /// <summary>Texto da coluna dos indicadores (nulo quando igual ao padrão).</summary>
    public string? IndicatorsValue => Indicators.SequenceEqual(DefaultIndicators)
        ? null
        : string.Join(';', Indicators.Select(i => IndicatorKeys[i]));

    public DashboardLayout WithVisibility(DashboardCard card, bool visible) =>
        new(Cards.Select(c => c.Card == card ? c with { IsVisible = visible } : c).ToList(), Indicators);

    /// <summary>Move um cartão uma posição (negativo = para cima). Nas pontas, não muda nada.</summary>
    public DashboardLayout Move(DashboardCard card, int offset)
    {
        var list = Cards.ToList();
        var index = list.FindIndex(c => c.Card == card);
        var target = index + Math.Sign(offset);
        if (index < 0 || offset == 0 || target < 0 || target >= list.Count) return this;
        (list[index], list[target]) = (list[target], list[index]);
        return new DashboardLayout(list, Indicators);
    }

    /// <summary>Liga ou desliga um indicador (ligado entra no fim). Recusa o sétimo e o último.</summary>
    public DashboardLayout WithIndicator(DashboardIndicator indicator, bool selected)
    {
        if (selected)
        {
            if (Indicators.Contains(indicator)) return this;
            if (Indicators.Count >= MaxIndicators)
                throw new DomainException($"Escolha até {MaxIndicators} indicadores para o resumo.");
            return new DashboardLayout(Cards, [.. Indicators, indicator]);
        }
        if (!Indicators.Contains(indicator)) return this;
        if (Indicators.Count == 1)
            throw new DomainException("O resumo precisa de pelo menos um indicador. Para tirá-lo da tela, esconda o cartão Resumo.");
        return new DashboardLayout(Cards, Indicators.Where(i => i != indicator).ToList());
    }

    /// <summary>Move um indicador escolhido uma posição (negativo = para a frente).</summary>
    public DashboardLayout MoveIndicator(DashboardIndicator indicator, int offset)
    {
        var list = Indicators.ToList();
        var index = list.IndexOf(indicator);
        var target = index + Math.Sign(offset);
        if (index < 0 || offset == 0 || target < 0 || target >= list.Count) return this;
        (list[index], list[target]) = (list[target], list[index]);
        return new DashboardLayout(Cards, list);
    }

    public bool SameAs(DashboardLayout other) => Cards.SequenceEqual(other.Cards) && Indicators.SequenceEqual(other.Indicators);

    private static IEnumerable<string> Tokens(string value) =>
        value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
