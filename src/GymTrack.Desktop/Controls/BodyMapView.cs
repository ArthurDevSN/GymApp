using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GymTrack.Application.Text;
using GymTrack.Desktop.Helpers;
using GymTrack.Domain.Analytics;

namespace GymTrack.Desktop.Controls;

/// <summary>
/// Mapa corporal (frente e costas) colorido pela faixa da recuperação estimada de cada grupo muscular.
/// Geometria própria em <see cref="BodyMapGeometry"/>, a mesma do celular. Só exibe: a lista ao lado traz os textos.
/// </summary>
public sealed class BodyMapView : Control
{
    public static readonly StyledProperty<IReadOnlyDictionary<int, RecoveryLevel>?> LevelsProperty =
        AvaloniaProperty.Register<BodyMapView, IReadOnlyDictionary<int, RecoveryLevel>?>(nameof(Levels));

    private const double LabelHeight = 20;
    private const double GapRatio = 0.22;

    private static readonly Lazy<IReadOnlyList<(BodyMapGeometry.Region Region, Geometry Geometry)>> Geometries = new(() =>
        BodyMapGeometry.Regions.Select(r => (r, (Geometry)StreamGeometry.Parse(r.Path))).ToList());

    static BodyMapView()
    {
        AffectsRender<BodyMapView>(LevelsProperty);
    }

    public BodyMapView()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>Faixa de cada grupo; grupos ausentes aparecem com a cor neutra.</summary>
    public IReadOnlyDictionary<int, RecoveryLevel>? Levels
    {
        get => GetValue(LevelsProperty);
        set => SetValue(LevelsProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = double.IsInfinity(availableSize.Height) ? 360 : availableSize.Height;
        var width = double.IsInfinity(availableSize.Width)
            ? (height - LabelHeight) / BodyMapGeometry.FigureHeight * BodyMapGeometry.FigureWidth * (2 + GapRatio)
            : availableSize.Width;
        return new Size(width, height);
    }

    public override void Render(DrawingContext context)
    {
        var levels = Levels;
        var figureHeight = Bounds.Height - LabelHeight;
        if (figureHeight <= 0 || Bounds.Width <= 0) return;
        var scale = Math.Min(figureHeight / BodyMapGeometry.FigureHeight,
            Bounds.Width / (BodyMapGeometry.FigureWidth * (2 + GapRatio)));
        var figureWidth = BodyMapGeometry.FigureWidth * scale;
        var gap = figureWidth * GapRatio;
        var left = (Bounds.Width - (2 * figureWidth + gap)) / 2;

        var neutral = new SolidColorBrush(Palette.Border);
        var brushes = new Dictionary<RecoveryLevel, IBrush>
        {
            [RecoveryLevel.Low] = new SolidColorBrush(Palette.Recovery(RecoveryLevel.Low)),
            [RecoveryLevel.Intermediate] = new SolidColorBrush(Palette.Recovery(RecoveryLevel.Intermediate)),
            [RecoveryLevel.High] = new SolidColorBrush(Palette.Recovery(RecoveryLevel.High))
        };
        var divider = new Pen(new SolidColorBrush(Palette.Surface), 1 / scale);
        var labelBrush = new SolidColorBrush(Palette.TextTertiary);
        var typeface = new Typeface(FontFamily.Default);

        for (var i = 0; i < 2; i++)
        {
            var back = i == 1;
            var x = left + i * (figureWidth + gap);
            using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(x, 0)))
            {
                foreach (var (region, geometry) in Geometries.Value)
                {
                    if (region.IsBack != back) continue;
                    var brush = region.MuscleGroupId == 0 || levels is null || !levels.TryGetValue(region.MuscleGroupId, out var level)
                        ? neutral
                        : brushes[level];
                    context.DrawGeometry(brush, null, geometry);
                }
                if (!back)
                    foreach (var (x1, y1, x2, y2) in BodyMapGeometry.AbsLines)
                        context.DrawLine(divider, new Point(x1, y1), new Point(x2, y2));
            }

            var text = new FormattedText(back ? "Costas" : "Frente", Labels.Culture, FlowDirection.LeftToRight, typeface, 12, labelBrush);
            context.DrawText(text, new Point(x + (figureWidth - text.Width) / 2, figureHeight + LabelHeight - text.Height));
        }
    }
}
