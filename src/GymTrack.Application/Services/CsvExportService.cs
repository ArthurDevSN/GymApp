using GymTrack.Application.Common;
using System.Globalization;
using System.Text;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>
/// Exporta em CSV o histórico de treinos (uma linha por série), o de peso, a atividade diária, o diário alimentar e a
/// água do perfil ativo. Usa ";" como separador e vírgula decimal, formato aberto diretamente pelo Excel/Planilhas em português.
/// </summary>
public sealed class CsvExportService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    private static readonly CultureInfo PtBr = Labels.Culture;

    public static readonly string[] Header =
    [
        "Data", "Início", "Fim", "Duração (min)", "Programa", "Ficha", "Versão da ficha", "Exercício", "Grupo muscular",
        "Equipamento", "Série", "Tipo de série", "Repetições", "Carga (kg)", "Duração (s)", "Distância (m)", "RPE", "RIR",
        "Concluída", "Volume (kg)", "Observações da série", "Observações do exercício", "Observações do treino",
        // Fase 6 (no fim, para não deslocar as colunas de quem já usa o arquivo).
        "Grupo", "No lugar de"
    ];

    public static readonly string[] WeightHeader =
        ["Data", "Hora", "Peso (kg)", "Gordura corporal (%)", "Origem", "Massa magra (kg)", "Massa de gordura (kg)", "Massa muscular (kg)", "Observações"];

    public async Task<string> BuildCsvAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var sessions = await uow.Sessions.ListCompletedWithSetsAsync(new SessionFilter(), ct);
        return Build(sessions.OrderBy(s => s.StartedAt));
    }

    internal static string Build(IEnumerable<WorkoutSession> sessions)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', Header.Select(Escape)));
        foreach (var s in sessions)
        {
            var exercises = s.OrderedExercises.ToList();
            var groups = GroupText.Describe(exercises.Select(e => e.GroupNumber).ToList(), exercises.Select(e => e.MuscleGroupId).ToList());
            foreach (var (e, index) in exercises.Select((e, i) => (e, i)))
            {
                foreach (var set in e.OrderedSets)
                {
                    string[] row =
                    [
                        s.SessionDate.ToString("dd/MM/yyyy", PtBr),
                        s.StartedAt.ToLocalTime().ToString("HH:mm", PtBr),
                        s.EndedAt?.ToLocalTime().ToString("HH:mm", PtBr) ?? "",
                        s.DurationSeconds is { } d ? Math.Round(d / 60m, 1).ToString(PtBr) : "",
                        s.ProgramName ?? "",
                        s.Name,
                        s.TemplateVersionNumber?.ToString(PtBr) ?? "",
                        e.ExerciseName,
                        MuscleGroup.NameOf(e.MuscleGroupId),
                        Labels.Equipment(e.Equipment),
                        set.SetNumber.ToString(PtBr),
                        Labels.SetKind(set.SetType),
                        set.Reps?.ToString(PtBr) ?? "",
                        set.WeightKg?.ToString("0.##", PtBr) ?? "",
                        set.DurationSeconds?.ToString(PtBr) ?? "",
                        set.DistanceMeters?.ToString("0.##", PtBr) ?? "",
                        set.Rpe?.ToString("0.#", PtBr) ?? "",
                        set.Rir?.ToString(PtBr) ?? "",
                        set.IsCompleted ? "Sim" : "Não",
                        VolumeCalculator.SetVolume(e.ExerciseType, e.IsUnilateral, set).ToString("0.##", PtBr),
                        set.Notes ?? "",
                        e.Notes ?? "",
                        s.Notes ?? "",
                        groups[index] is { } group ? GroupText.Full(group) : "",
                        e.ReplacedExerciseName ?? ""
                    ];
                    sb.AppendLine(string.Join(';', row.Select(Escape)));
                }
            }
        }
        return sb.ToString();
    }

    /// <summary>Peso e gordura corporal, do registro mais antigo para o mais recente.</summary>
    public async Task<string> BuildWeightCsvAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var measurements = await uow.BodyMeasurements.ListAsync(null, null, ct);
        return BuildWeight(measurements, clock);
    }

    internal static string BuildWeight(IEnumerable<BodyMeasurement> measurements, IClock clock)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', WeightHeader.Select(Escape)));
        foreach (var m in measurements)
        {
            string[] row =
            [
                m.MeasuredOn.ToString("dd/MM/yyyy", PtBr),
                clock.ToLocal(m.MeasuredAt).ToString("HH:mm", PtBr),
                m.WeightKg?.ToString("0.##", PtBr) ?? "",
                m.BodyFatPercent?.ToString("0.#", PtBr) ?? "",
                m.Origin ?? Labels.Source(m.Source),
                // Só o que foi informado ou importado: valores calculados não entram no arquivo.
                m.LeanMassKg?.ToString("0.##", PtBr) ?? "",
                m.FatMassKg?.ToString("0.##", PtBr) ?? "",
                m.MuscleMassKg?.ToString("0.##", PtBr) ?? "",
                m.Notes ?? ""
            ];
            sb.AppendLine(string.Join(';', row.Select(Escape)));
        }
        return sb.ToString();
    }

    /// <summary>Mesmas colunas aceitas pela importação de atividade (o arquivo exportado pode ser importado de novo).</summary>
    public static readonly string[] ActivityHeader =
        ["Data", "Passos", "Distância (km)", "Energia ativa (kcal)", "FC de repouso (bpm)", "FC média (bpm)", "Fontes"];

    /// <summary>Atividade diária (um valor por dia e métrica, como exibido), do dia mais antigo para o mais recente.</summary>
    public async Task<string> BuildActivityCsvAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var first = await uow.DailyHealthValues.GetFirstDateAsync(ct);
        var values = first is { } from ? await uow.DailyHealthValues.ListAsync(from, clock.Today, ct) : [];
        return BuildActivity(ActivitySourcePolicy.Resolve(values));
    }

    internal static string BuildActivity(IEnumerable<ResolvedDailyValue> resolved)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', ActivityHeader.Select(Escape)));
        foreach (var day in resolved.GroupBy(v => v.Date).OrderBy(g => g.Key))
        {
            string Value(DailyMetric metric, Func<decimal, string> format) =>
                day.FirstOrDefault(v => v.Metric == metric) is { } v ? format(v.Value) : "";
            string[] row =
            [
                day.Key.ToString("dd/MM/yyyy", PtBr),
                Value(DailyMetric.Steps, v => v.ToString("0", PtBr)),
                Value(DailyMetric.Distance, v => (v / 1000m).ToString("0.###", PtBr)),
                Value(DailyMetric.ActiveEnergy, v => v.ToString("0", PtBr)),
                Value(DailyMetric.RestingHeartRate, v => v.ToString("0", PtBr)),
                Value(DailyMetric.AverageHeartRate, v => v.ToString("0", PtBr)),
                string.Join(", ", day.Select(v => ActivityText.SourceLabel(v.Source, v.Origin)).Distinct())
            ];
            sb.AppendLine(string.Join(';', row.Select(Escape)));
        }
        return sb.ToString();
    }

    public static readonly string[] FoodHeader =
    [
        "Data", "Refeição", "Alimento", "Quantidade", "Unidade", "Calorias (kcal)", "Proteínas (g)", "Carboidratos (g)",
        "Gorduras (g)", "Fibras (g)"
    ];

    /// <summary>
    /// Diário alimentar (um registro por linha), do dia mais antigo para o mais recente. Os nutrientes são os da quantidade
    /// consumida, arredondados só no arquivo; nutriente não informado fica vazio (não é zero).
    /// </summary>
    public async Task<string> BuildFoodCsvAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var first = await uow.FoodEntries.GetFirstDateAsync(ct);
        var entries = first is { } from ? await uow.FoodEntries.ListAsync(from, clock.Today, ct) : [];
        return BuildFood(entries);
    }

    internal static string BuildFood(IEnumerable<FoodEntry> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', FoodHeader.Select(Escape)));
        foreach (var e in entries.OrderBy(e => e.Date).ThenBy(e => e.Meal).ThenBy(e => e.SortOrder))
        {
            var n = e.Nutrients;
            string[] row =
            [
                e.Date.ToString("dd/MM/yyyy", PtBr),
                NutritionText.MealName(e.Meal),
                e.FoodName,
                e.Quantity.ToString("0.##", PtBr),
                NutritionText.UnitSymbol(e.Unit),
                n.EnergyKcal.ToString("0.#", PtBr),
                n.ProteinG?.ToString("0.##", PtBr) ?? "",
                n.CarbsG?.ToString("0.##", PtBr) ?? "",
                n.FatG?.ToString("0.##", PtBr) ?? "",
                n.FiberG?.ToString("0.##", PtBr) ?? ""
            ];
            sb.AppendLine(string.Join(';', row.Select(Escape)));
        }
        return sb.ToString();
    }

    public static readonly string[] WaterHeader = ["Data", "Hora", "Água (ml)"];

    /// <summary>Água registrada (um registro por linha), do mais antigo para o mais recente.</summary>
    public async Task<string> BuildWaterCsvAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var entries = await uow.WaterEntries.ListAsync(new DateOnly(1900, 1, 1), clock.Today, ct);
        return BuildWater(entries, clock);
    }

    internal static string BuildWater(IEnumerable<WaterEntry> entries, IClock clock)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', WaterHeader.Select(Escape)));
        foreach (var e in entries.OrderBy(e => e.Date).ThenBy(e => e.LoggedAt))
        {
            string[] row =
            [
                e.Date.ToString("dd/MM/yyyy", PtBr),
                clock.ToLocal(e.LoggedAt).ToString("HH:mm", PtBr),
                e.AmountMl.ToString(PtBr)
            ];
            sb.AppendLine(string.Join(';', row.Select(Escape)));
        }
        return sb.ToString();
    }

    internal static string Escape(string value) =>
        value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
}
