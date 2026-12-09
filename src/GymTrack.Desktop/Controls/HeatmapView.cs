using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using GymTrack.Application.Text;
using GymTrack.Desktop.Helpers;
using GymTrack.Domain.Analytics;

namespace GymTrack.Desktop.Controls;

/// <summary>
/// Mapa de frequência estilo "contribuições do GitHub". Dias de descanso aparecem neutros (nunca como falha).
/// Passe o mouse sobre um dia para ver a data e as séries feitas.
/// </summary>
public sealed class HeatmapView : Control
{
    public static readonly StyledProperty<IReadOnlyList<HeatmapCell>?> CellsProperty =
        AvaloniaProperty.Register<HeatmapView, IReadOnlyList<HeatmapCell>?>(nameof(Cells));

    public static readonly StyledProperty<DayOfWeek> FirstDayOfWeekProperty =
        AvaloniaProperty.Register<HeatmapView, DayOfWeek>(nameof(FirstDayOfWeek), DayOfWeek.Monday);

    public static readonly StyledProperty<double> CellSizeProperty =
        AvaloniaProperty.Register<HeatmapView, double>(nameof(CellSize), 14);

    private const double Gap = 4;
    private const double LabelWidth = 20;
    private const double Top = 20;
    private static readonly string[] DayLetters = ["D", "S", "T", "Q", "Q", "S", "S"];
    private static readonly string[] Months = ["jan", "fev", "mar", "abr", "mai", "jun", "jul", "ago", "set", "out", "nov", "dez"];

    private readonly List<(Rect Rect, HeatmapCell Cell)> _hits = [];

    static HeatmapView()
    {
        AffectsRender<HeatmapView>(CellsProperty, FirstDayOfWeekProperty, CellSizeProperty);
        AffectsMeasure<HeatmapView>(CellSizeProperty);
    }

    public HeatmapView()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<HeatmapCell>? Cells
    {
        get => GetValue(CellsProperty);
        set => SetValue(CellsProperty, value);
    }

    public DayOfWeek FirstDayOfWeek
    {
        get => GetValue(FirstDayOfWeekProperty);
        set => SetValue(FirstDayOfWeekProperty, value);
    }

    public double CellSize
    {
        get => GetValue(CellSizeProperty);
        set => SetValue(CellSizeProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, Top + 7 * (CellSize + Gap));

    public override void Render(DrawingContext context)
    {
        _hits.Clear();
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // área inteira responde ao mouse (dicas)
        var cells = Cells;
        if (cells is null || cells.Count == 0) return;
        var width = Bounds.Width;
        var first = FrequencyCalculator.StartOfWeek(cells[0].Date, FirstDayOfWeek);
        var weeks = (cells[^1].Date.DayNumber - first.DayNumber) / 7 + 1;
        var cell = Math.Clamp((width - LabelWidth) / weeks - Gap, 8, CellSize);
        var visibleWeeks = Math.Min(weeks, (int)((width - LabelWidth) / (cell + Gap)));
        var firstVisibleWeek = weeks - visibleWeeks;
        var offsetX = LabelWidth + Math.Max(0, (width - LabelWidth - visibleWeeks * (cell + Gap)) / 2);

        var labelBrush = new SolidColorBrush(Palette.TextTertiary);
        var typeface = new Typeface(FontFamily.Default);
        for (var row = 0; row < 7; row += 2)
        {
            var dow = (int)(FirstDayOfWeek + row) % 7;
            DrawText(context, DayLetters[dow], new Point(offsetX - LabelWidth, Top + row * (cell + Gap) + (cell - 12) / 2), typeface, labelBrush);
        }

        var heat = Palette.ChartAccent; // mesma cor e intensidades da legenda na tela Evolução
        var empty = new SolidColorBrush(Palette.Border);
        var levels = new IBrush[]
        {
            empty,
            new SolidColorBrush(heat, 0.32),
            new SolidColorBrush(heat, 0.55),
            new SolidColorBrush(heat, 0.78),
            new SolidColorBrush(heat)
        };
        var lastMonth = -1;
        foreach (var c in cells)
        {
            var week = (c.Date.DayNumber - first.DayNumber) / 7 - firstVisibleWeek;
            if (week < 0) continue;
            var row = ((int)c.Date.DayOfWeek - (int)FirstDayOfWeek + 7) % 7;
            var x = offsetX + week * (cell + Gap);
            var y = Top + row * (cell + Gap);
            if (row == 0 && c.Date.Month != lastMonth && c.Date.Day <= 7)
            {
                lastMonth = c.Date.Month;
                DrawText(context, Months[c.Date.Month - 1], new Point(x, 0), typeface, labelBrush);
            }
            var rect = new Rect(x, y, cell, cell);
            context.DrawRectangle(levels[Math.Clamp(c.Level, 0, 4)], null, rect, 3, 3);
            _hits.Add((rect, c));
        }
    }

    private static void DrawText(DrawingContext context, string text, Point origin, Typeface typeface, IBrush brush)
    {
        var formatted = new FormattedText(text, Labels.Culture, FlowDirection.LeftToRight, typeface, 11, brush);
        context.DrawText(formatted, origin);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        var hit = _hits.FirstOrDefault(h => h.Rect.Inflate(Gap / 2).Contains(point));
        if (hit.Cell is null)
        {
            ToolTip.SetIsOpen(this, false);
            return;
        }
        var date = hit.Cell.Date.ToString("ddd, d 'de' MMM yyyy", Labels.Culture);
        var text = hit.Cell.Value > 0 ? $"{date} · {Labels.Count(hit.Cell.Value, "série", "séries")}" : $"{date} · sem treino";
        if (!Equals(ToolTip.GetTip(this), text))
        {
            ToolTip.SetTip(this, text);
            ToolTip.SetIsOpen(this, false);
        }
        ToolTip.SetIsOpen(this, true);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ToolTip.SetIsOpen(this, false);
    }
}
