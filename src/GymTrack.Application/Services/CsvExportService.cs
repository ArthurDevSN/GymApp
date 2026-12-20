using GymTrack.Application.Common;
using System.Globalization;
using System.Text;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>
/// Exporta em CSV o histórico de treinos (uma linha por série) e o de peso (uma linha por registro) do perfil
/// ativo. Usa ";" como separador e vírgula decimal, formato aberto diretamente pelo Excel/Planilhas em português.
/// </summary>
public sealed class CsvExportService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    private static readonly CultureInfo PtBr = Labels.Culture;

    public static readonly string[] Header =
    [
        "Data", "Início", "Fim", "Duração (min)", "Programa", "Ficha", "Versão da ficha", "Exercício", "Grupo muscular",
        "Equipamento", "Série", "Tipo de série", "Repetições", "Carga (kg)", "Duração (s)", "Distância (m)", "RPE", "RIR",
        "Concluída", "Volume (kg)", "Observações da série", "Observações do exercício", "Observações do treino"
    ];

    public static readonly string[] WeightHeader = ["Data", "Hora", "Peso (kg)", "Gordura corporal (%)", "Origem"];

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
            foreach (var e in s.OrderedExercises)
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
                        s.Notes ?? ""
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
                m.Origin ?? Labels.Source(m.Source)
            ];
            sb.AppendLine(string.Join(';', row.Select(Escape)));
        }
        return sb.ToString();
    }

    internal static string Escape(string value) =>
        value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
}
