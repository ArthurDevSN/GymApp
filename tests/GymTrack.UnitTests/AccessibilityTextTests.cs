using GymTrack.Application.Text;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Enums;

namespace GymTrack.UnitTests;

/// <summary>
/// GymTrack 2.0, fase 7: descrições em texto dos gráficos e do calendário de treinos, lidas pelos leitores de tela no lugar
/// do desenho.
/// </summary>
public class AccessibilityTextTests
{
    private static string Kg(double v) => $"{v:0.#} kg".Replace('.', ',');

    [Fact]
    public void Chart_description_tells_period_highest_lowest_and_latest()
    {
        var points = new[]
        {
            new ChartPoint(new DateOnly(2026, 12, 10), 80.4),
            new ChartPoint(new DateOnly(2026, 11, 2), 82.5), // fora de ordem: a descrição ordena pela data
            new ChartPoint(new DateOnly(2026, 12, 20), 79.8),
            new ChartPoint(new DateOnly(2026, 11, 20), 82.5)  // empate no maior: vale o mais antigo
        };

        Assert.Equal(
            "Peso: 4 dias, de 2 de novembro a 20 de dezembro. Maior: 82,5 kg, 2 de novembro. " +
            "Menor: 79,8 kg, 20 de dezembro. Último: 79,8 kg, 20 de dezembro.",
            ChartText.Describe("Peso", points, ChartPeriod.Day, Kg));
    }

    [Fact]
    public void Weeks_months_years_single_values_and_empty_charts()
    {
        var weeks = new[]
        {
            new ChartPoint(new DateOnly(2025, 12, 29), 2),
            new ChartPoint(new DateOnly(2026, 1, 5), 0),
            new ChartPoint(new DateOnly(2026, 1, 12), 4)
        };
        Assert.Equal(
            "Treinos: 3 semanas, de semana de 29 de dezembro de 2025 a semana de 12 de janeiro de 2026. " +
            "Maior: 4 treinos, semana de 12 de janeiro de 2026. Menor: 0 treinos, semana de 5 de janeiro de 2026. " +
            "Último: 4 treinos, semana de 12 de janeiro de 2026.",
            ChartText.Describe("Treinos", weeks, ChartPeriod.Week, v => Labels.Count((int)v, "treino", "treinos")));

        Assert.Equal("Volume mensal: 12.000 kg, dezembro de 2026.",
            ChartText.Describe("Volume mensal", [new ChartPoint(new DateOnly(2026, 12, 1), 12000)], ChartPeriod.Month,
                v => v.ToString("#,0", Labels.Culture) + " kg"));
        Assert.StartsWith("Volume mensal: 2 meses, de novembro de 2026 a dezembro de 2026.",
            ChartText.Describe("Volume mensal", [new(new DateOnly(2026, 11, 1), 1), new(new DateOnly(2026, 12, 1), 2)], ChartPeriod.Month, v => $"{v}"));

        Assert.Equal("Passos por dia: sem dados no período.", ChartText.Describe("Passos por dia", [], ChartPeriod.Day, v => $"{v}"));
    }

    [Fact]
    public void Arrows_and_set_badges_have_spoken_names()
    {
        Assert.Equal("melhor desempenho", Labels.Performance(1));
        Assert.Equal("desempenho menor", Labels.Performance(-2));
        Assert.Equal("mesmo desempenho", Labels.Performance(0));

        Assert.Equal("série 2", Labels.SetName(SetType.Working, "2"));
        Assert.Equal("aquecimento", Labels.SetName(SetType.Warmup, "A"));
        Assert.Equal("drop set", Labels.SetName(SetType.DropSet, "D"));
        Assert.Equal("série até a falha", Labels.SetName(SetType.Failure, "F"));
    }

    [Fact]
    public void Heatmap_description_counts_trained_days_and_never_calls_rest_a_failure()
    {
        var from = new DateOnly(2026, 12, 1);
        var cells = Enumerable.Range(0, 14).Select(i => new HeatmapCell(from.AddDays(i), 0, 0)).ToArray();
        Assert.Equal("Calendário de treinos de 1 de dezembro a 14 de dezembro: nenhum dia com séries registradas.",
            ChartText.Heatmap(cells));

        cells[2] = cells[2] with { Value = 12, Level = 2 };
        cells[5] = cells[5] with { Value = 20, Level = 4 };
        cells[9] = cells[9] with { Value = 20, Level = 4 };
        cells[11] = cells[11] with { Value = 1, Level = 1 };
        Assert.Equal(
            "Calendário de treinos de 1 de dezembro a 14 de dezembro: treino em 4 de 14 dias. " +
            "Dia com mais séries: 6 de dezembro, 20 séries. Último treino: 12 de dezembro.",
            ChartText.Heatmap(cells));

        Assert.Equal("Calendário de treinos: sem dias no período.", ChartText.Heatmap([]));
    }
}
