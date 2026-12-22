using GymTrack.Application.Services;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Models;

/// <summary>
/// Tela inicial: os dados de treino de sempre, o layout escolhido pelo perfil e os dados dos cartões e indicadores
/// visíveis (o que está escondido não é lido).
/// </summary>
public sealed record HomeData(DashboardData Training, DashboardLayout Layout, HomeCards Cards);

/// <summary>Dados dos cartões novos do Início; cada um é nulo quando nenhum cartão ou indicador visível o usa.</summary>
public sealed record HomeCards(
    TodayWorkout? Today = null,
    StepsToday? Steps = null,
    FoodDay? Nutrition = null,
    EnergyDay? Energy = null,
    HydrationDay? Water = null,
    WeightSnapshot? Weight = null,
    BodySnapshot? Body = null,
    MuscleRecoveryOverview? Recovery = null,
    int? RecordsThisMonth = null);

/// <summary>Treino do dia: o que já foi feito hoje, as fichas marcadas para hoje e a fase do ciclo em andamento.</summary>
/// <param name="ProgramHasSchedule">Alguma ficha do programa ativo tem dias da semana definidos.</param>
/// <param name="NextScheduled">Num dia sem ficha marcada: a próxima ficha marcada e o dia dela.</param>
public sealed record TodayWorkout(
    bool HasActiveProgram,
    IReadOnlyList<SessionListItem> CompletedToday,
    IReadOnlyList<TemplateOverview> ScheduledToday,
    bool ProgramHasSchedule,
    TemplateOverview? NextScheduled,
    DayOfWeek? NextScheduledDay,
    CycleSummary? Cycle);

/// <summary>Passos de hoje (uma fonte só, a de maior prioridade) e a média dos últimos 7 dias com dados.</summary>
public sealed record StepsToday(ResolvedDailyValue? Today, int? Goal, DailyMetricSummary Week);

/// <summary>Último peso, a variação semanal da tendência e a data do último registro.</summary>
public sealed record WeightSnapshot(BodyEntry? Latest, decimal? WeeklyTrendChange, decimal? MovingAverage7);

/// <summary>Evolução corporal: tendência do peso em 30 e 90 dias, gordura corporal e as medidas com variação.</summary>
public sealed record BodySnapshot(
    WeightAnalysis Weight,
    BodyEntry? LatestBodyFat,
    decimal? BodyFatChange30,
    IReadOnlyList<CircumferenceSiteSummary> Measurements);
