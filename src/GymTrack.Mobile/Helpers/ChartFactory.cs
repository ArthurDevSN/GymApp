using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace GymTrack.Mobile.Helpers;

/// <summary>Séries e eixos do LiveCharts2 com a identidade visual do app (dourado sobre preto ou branco).</summary>
public static class ChartFactory
{
    private static SKColor Sk(Color c) => new((byte)(c.Red * 255), (byte)(c.Green * 255), (byte)(c.Blue * 255), (byte)(c.Alpha * 255));

    private static SKColor Accent => Sk(Palette.ChartAccent);

    public static ISeries[] Line(IEnumerable<(DateTime X, double Y)> points, string name, Func<double, string> format) =>
    [
        new LineSeries<DateTimePoint>
        {
            Name = name,
            Values = points.Select(p => new DateTimePoint(p.X, p.Y)).ToArray(),
            Stroke = new SolidColorPaint(Accent) { StrokeThickness = 3 },
            Fill = new LiveChartsCore.SkiaSharpView.Painting.LinearGradientPaint([Accent.WithAlpha(90), Accent.WithAlpha(0)], new SKPoint(0.5f, 0), new SKPoint(0.5f, 1)),
            GeometrySize = 9,
            GeometryStroke = new SolidColorPaint(Accent) { StrokeThickness = 3 },
            GeometryFill = new SolidColorPaint(Sk(Palette.Surface)),
            LineSmoothness = 0.3,
            YToolTipLabelFormatter = point => format(point.Coordinate.PrimaryValue)
        }
    ];

    /// <summary>Linha principal (com pontos) e a linha de tendência suavizada, mais fina e tracejada.</summary>
    public static ISeries[] LineWithTrend(IEnumerable<(DateTime X, double Y)> points, IEnumerable<(DateTime X, double Y)> trend,
        string name, string trendName, Func<double, string> format) =>
    [
        .. Line(points, name, format),
        new LineSeries<DateTimePoint>
        {
            Name = trendName,
            Values = trend.Select(p => new DateTimePoint(p.X, p.Y)).ToArray(),
            Stroke = new SolidColorPaint(Sk(Palette.TextSecondary)) { StrokeThickness = 2, PathEffect = new LiveChartsCore.SkiaSharpView.Painting.Effects.DashEffect([6, 4]) },
            Fill = null,
            GeometrySize = 0,
            GeometryStroke = null,
            GeometryFill = null,
            LineSmoothness = 0.6,
            YToolTipLabelFormatter = point => format(point.Coordinate.PrimaryValue)
        }
    ];

    public static ISeries[] Columns(IEnumerable<double> values, string name, Func<double, string> format) =>
    [
        new ColumnSeries<double>
        {
            Name = name,
            Values = values.ToArray(),
            Fill = new SolidColorPaint(Accent),
            Rx = 6,
            Ry = 6,
            MaxBarWidth = 26,
            Padding = 3,
            YToolTipLabelFormatter = point => format(point.Coordinate.PrimaryValue)
        }
    ];

    public static ICartesianAxis[] DateAxis(TimeSpan unit, Func<DateTime, string> labeler) =>
    [
        new DateTimeAxis(unit, labeler)
        {
            LabelsPaint = new SolidColorPaint(Sk(Palette.TextSecondary)),
            TextSize = 11,
            ShowSeparatorLines = false,
            MinStep = unit.Ticks
        }
    ];

    public static ICartesianAxis[] LabelAxis(IReadOnlyList<string> labels) =>
    [
        new Axis
        {
            Labels = labels.ToArray(),
            LabelsPaint = new SolidColorPaint(Sk(Palette.TextSecondary)),
            TextSize = 11,
            ShowSeparatorLines = false,
            MinStep = 1,
            ForceStepToMin = labels.Count <= 8
        }
    ];

    public static ICartesianAxis[] ValueAxis(Func<double, string> labeler, double? min = 0) =>
    [
        new Axis
        {
            Labeler = labeler,
            MinLimit = min,
            LabelsPaint = new SolidColorPaint(Sk(Palette.TextSecondary)),
            TextSize = 11,
            SeparatorsPaint = new SolidColorPaint(Sk(Palette.Border)) { StrokeThickness = 1 }
        }
    ];
}
