using GymTrack.Application.Text;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Services;
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Controls;

/// <summary>Página base: repassa o ciclo de vida para o ViewModel e aplica uma animação suave de entrada.</summary>
public class BasePage : ContentPage
{
    private bool _animated;
    private Window? _window;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        AttachWindow();
        if (!_animated && Content is { } content)
        {
            _animated = true;
            content.Opacity = 0;
            _ = content.FadeToAsync(1, 220, Easing.CubicOut);
        }
        if (BindingContext is BaseViewModel vm)
        {
            vm.IsOnScreen = true;
            await vm.OnAppearingAsync();
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        DetachWindow();
        if (BindingContext is BaseViewModel vm)
        {
            vm.IsOnScreen = false;
            vm.OnDisappearing();
        }
    }

    // App perdendo o foco ou indo para segundo plano: o ViewModel salva pendências (o iOS suspende o app logo depois).
    private void AttachWindow()
    {
        if (_window is not null || Window is not { } window) return;
        _window = window;
        _window.Deactivated += OnWindowDeactivated;
    }

    private void DetachWindow()
    {
        if (_window is null) return;
        _window.Deactivated -= OnWindowDeactivated;
        _window = null;
    }

    private void OnWindowDeactivated(object? sender, EventArgs e) => (BindingContext as BaseViewModel)?.OnAppDeactivated();

    protected override bool OnBackButtonPressed()
    {
        if (BindingContext is BaseViewModel { InterceptsBack: true } vm)
        {
            _ = vm.RequestBackAsync();
            return true;
        }
        return base.OnBackButtonPressed();
    }
}

/// <summary>Escolhe o modelo visual de cada cartão do Início pelo tipo do cartão.</summary>
public sealed class HomeCardTemplateSelector : DataTemplateSelector
{
    public DataTemplate? NextWorkout { get; set; }
    public DataTemplate? TodayWorkout { get; set; }
    public DataTemplate? Summary { get; set; }
    public DataTemplate? LastSession { get; set; }
    public DataTemplate? Frequency { get; set; }
    public DataTemplate? RecentRecords { get; set; }
    public DataTemplate? LoadTrends { get; set; }
    public DataTemplate? Water { get; set; }
    public DataTemplate? Lines { get; set; }
    public DataTemplate? Metric { get; set; }

    protected override DataTemplate OnSelectTemplate(object item, BindableObject container) =>
        (((HomeCardItem)item).Kind switch
        {
            DashboardCard.NextWorkout => NextWorkout,
            DashboardCard.TodayWorkout => TodayWorkout,
            DashboardCard.Summary => Summary,
            DashboardCard.LastSession => LastSession,
            DashboardCard.Frequency => Frequency,
            DashboardCard.RecentRecords => RecentRecords,
            DashboardCard.LoadTrends => LoadTrends,
            DashboardCard.Water => Water,
            DashboardCard.BodyEvolution or DashboardCard.MuscleRecovery => Lines,
            _ => Metric
        }) ?? throw new InvalidOperationException("Modelo de cartão do Início não definido.");
}

/// <summary>Mapa de frequência estilo "contribuições do GitHub". Dias de descanso aparecem neutros (nunca como falha).</summary>
public sealed class HeatmapView : GraphicsView
{
    public static readonly BindableProperty CellsProperty = BindableProperty.Create(
        nameof(Cells), typeof(IReadOnlyList<HeatmapCell>), typeof(HeatmapView), null,
        propertyChanged: (b, _, _) => ((HeatmapView)b).Refresh());

    public static readonly BindableProperty FirstDayOfWeekProperty = BindableProperty.Create(
        nameof(FirstDayOfWeek), typeof(DayOfWeek), typeof(HeatmapView), DayOfWeek.Monday,
        propertyChanged: (b, _, _) => ((HeatmapView)b).Refresh());

    public HeatmapView()
    {
        Drawable = new HeatmapDrawable(this);
        HeightRequest = 7 * (CellSize + Gap) + 22;
        BackgroundColor = Colors.Transparent;
    }

    internal const float CellSize = 13f;
    internal const float Gap = 3.5f;

    public IReadOnlyList<HeatmapCell>? Cells
    {
        get => (IReadOnlyList<HeatmapCell>?)GetValue(CellsProperty);
        set => SetValue(CellsProperty, value);
    }

    public DayOfWeek FirstDayOfWeek
    {
        get => (DayOfWeek)GetValue(FirstDayOfWeekProperty);
        set => SetValue(FirstDayOfWeekProperty, value);
    }

    private void Refresh()
    {
        // O desenho não é lido pelos leitores de tela: a descrição conta os dias com treino em texto.
        SemanticProperties.SetDescription(this, Cells is { } cells ? ChartText.Heatmap(cells) : null);
        Invalidate();
    }

    private sealed class HeatmapDrawable(HeatmapView view) : IDrawable
    {
        private static readonly string[] DayLetters = ["D", "S", "T", "Q", "Q", "S", "S"];
        private static readonly string[] Months = ["jan", "fev", "mar", "abr", "mai", "jun", "jul", "ago", "set", "out", "nov", "dez"];

        public void Draw(ICanvas canvas, RectF rect)
        {
            var cells = view.Cells;
            if (cells is null || cells.Count == 0) return;
            const float labelWidth = 16f;
            const float top = 18f;
            var first = FrequencyCalculator.StartOfWeek(cells[0].Date, view.FirstDayOfWeek);
            var weeks = (cells[^1].Date.DayNumber - first.DayNumber) / 7 + 1;
            var gap = Gap;
            var cell = Math.Clamp((rect.Width - labelWidth) / weeks - gap, 6f, CellSize);
            if (cell < 9) gap = 2;
            var visibleWeeks = Math.Min(weeks, (int)((rect.Width - labelWidth) / (cell + gap)));
            var firstVisibleWeek = weeks - visibleWeeks;
            var offsetX = labelWidth + Math.Max(0, (rect.Width - labelWidth - visibleWeeks * (cell + gap)) / 2);

            canvas.FontSize = 9;
            canvas.FontColor = Palette.TextTertiary;
            for (var row = 0; row < 7; row += 2)
            {
                var dow = (int)(view.FirstDayOfWeek + row) % 7;
                canvas.DrawString(DayLetters[dow], offsetX - labelWidth, top + row * (cell + gap), labelWidth - 4, cell, HorizontalAlignment.Left, VerticalAlignment.Center);
            }

            var lastMonth = -1;
            foreach (var c in cells)
            {
                var week = (c.Date.DayNumber - first.DayNumber) / 7 - firstVisibleWeek;
                if (week < 0) continue;
                var row = ((int)c.Date.DayOfWeek - (int)view.FirstDayOfWeek + 7) % 7;
                var x = offsetX + week * (cell + gap);
                var y = top + row * (cell + gap);
                if (row == 0 && c.Date.Month != lastMonth && c.Date.Day <= 7)
                {
                    lastMonth = c.Date.Month;
                    canvas.DrawString(Months[c.Date.Month - 1], x, 0, 40, 14, HorizontalAlignment.Left, VerticalAlignment.Top);
                }
                var heat = Palette.ChartAccent; // mesma cor e intensidades da legenda em ProgressPage.xaml
                canvas.FillColor = c.Level switch
                {
                    0 => Palette.Border,
                    1 => heat.WithAlpha(0.32f),
                    2 => heat.WithAlpha(0.55f),
                    3 => heat.WithAlpha(0.78f),
                    _ => heat
                };
                canvas.FillRoundedRectangle(x, y, cell, cell, 3);
            }
        }
    }
}

/// <summary>
/// Barra montada: as anilhas de cada lado (a mais pesada perto do centro), espelhadas, com a cor e a altura de cada peso.
/// Só ilustra: o texto ao lado traz os valores.
/// </summary>
public sealed class PlateBarView : GraphicsView
{
    public static readonly BindableProperty PlatesProperty = BindableProperty.Create(
        nameof(Plates), typeof(IReadOnlyList<PlateDrawItem>), typeof(PlateBarView), null,
        propertyChanged: (b, _, _) => ((PlateBarView)b).Invalidate());

    public PlateBarView()
    {
        // Só ilustra: o texto ao lado, que os leitores de tela leem, traz as anilhas de cada lado.
        AutomationProperties.SetIsInAccessibleTree(this, false);
        Drawable = new PlateBarDrawable(this);
        HeightRequest = 96;
        BackgroundColor = Colors.Transparent;
    }

    public IReadOnlyList<PlateDrawItem>? Plates
    {
        get => (IReadOnlyList<PlateDrawItem>?)GetValue(PlatesProperty);
        set => SetValue(PlatesProperty, value);
    }

    private sealed class PlateBarDrawable(PlateBarView view) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF rect)
        {
            var plates = view.Plates ?? [];
            var midY = rect.Center.Y;
            var maxHeight = rect.Height - 8;
            const float gap = 2f;
            const float collar = 6f;
            var centerWidth = Math.Min(90f, rect.Width * 0.28f);
            var sleeve = (rect.Width - centerWidth) / 2 - collar;
            var plateWidth = plates.Count == 0 ? 14f : Math.Clamp((sleeve - 8) / plates.Count - gap, 4f, 16f);

            // Barra (pegada no centro, luvas nas pontas).
            canvas.FillColor = Palette.Border;
            canvas.FillRoundedRectangle(rect.Left, midY - 5, rect.Width, 10, 4);
            canvas.FillColor = Palette.TextTertiary;
            canvas.FillRoundedRectangle(rect.Center.X - centerWidth / 2 - collar, midY - 9, collar, 18, 2);
            canvas.FillRoundedRectangle(rect.Center.X + centerWidth / 2, midY - 9, collar, 18, 2);

            for (var i = 0; i < plates.Count; i++)
            {
                var plate = plates[i];
                var height = maxHeight * plate.Height;
                var offset = centerWidth / 2 + collar + gap + i * (plateWidth + gap);
                canvas.FillColor = plate.Color;
                canvas.FillRoundedRectangle(rect.Center.X - offset - plateWidth, midY - height / 2, plateWidth, height, 3);
                canvas.FillRoundedRectangle(rect.Center.X + offset, midY - height / 2, plateWidth, height, 3);
            }
        }
    }
}

/// <summary>Trecho da barra das fases: fração do ciclo e cor da fase.</summary>
public sealed record PhaseSegment(float Fraction, Color Color)
{
    public static IReadOnlyList<PhaseSegment> From(IReadOnlyList<GymTrack.Domain.Services.PhaseWindow> phases)
    {
        var total = phases.Sum(p => p.Weeks);
        return total <= 0 ? [] : phases.Select(p => new PhaseSegment((float)p.Weeks / total, Palette.Phase(p.Kind))).ToList();
    }
}

/// <summary>Barra das fases do ciclo, proporcional às semanas, com a marca de hoje quando o ciclo está em andamento.</summary>
public sealed class CyclePhaseBar : GraphicsView
{
    public static readonly BindableProperty SegmentsProperty = BindableProperty.Create(
        nameof(Segments), typeof(IReadOnlyList<PhaseSegment>), typeof(CyclePhaseBar), null,
        propertyChanged: (b, _, _) => ((CyclePhaseBar)b).Invalidate());

    public static readonly BindableProperty MarkerProperty = BindableProperty.Create(
        nameof(Marker), typeof(double?), typeof(CyclePhaseBar), null,
        propertyChanged: (b, _, _) => ((CyclePhaseBar)b).Invalidate());

    public CyclePhaseBar()
    {
        // Só ilustra: o resumo e a lista de fases ao lado trazem as mesmas informações em texto.
        AutomationProperties.SetIsInAccessibleTree(this, false);
        Drawable = new CyclePhaseBarDrawable(this);
        HeightRequest = 18;
        BackgroundColor = Colors.Transparent;
    }

    public IReadOnlyList<PhaseSegment>? Segments
    {
        get => (IReadOnlyList<PhaseSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public double? Marker
    {
        get => (double?)GetValue(MarkerProperty);
        set => SetValue(MarkerProperty, value);
    }

    private sealed class CyclePhaseBarDrawable(CyclePhaseBar view) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF rect)
        {
            var segments = view.Segments ?? [];
            const float barHeight = 8f;
            const float gap = 2f;
            var top = rect.Bottom - barHeight - 1;
            var width = rect.Width - gap * Math.Max(0, segments.Count - 1);
            var x = rect.Left;
            foreach (var segment in segments)
            {
                var w = Math.Max(2f, width * segment.Fraction);
                canvas.FillColor = segment.Color;
                canvas.FillRoundedRectangle(x, top, w, barHeight, 3);
                x += w + gap;
            }
            if (view.Marker is { } marker && segments.Count > 0)
            {
                var mx = rect.Left + (float)marker * rect.Width;
                canvas.FillColor = Palette.TextPrimary;
                var path = new PathF();
                path.MoveTo(mx - 5, rect.Top);
                path.LineTo(mx + 5, rect.Top);
                path.LineTo(mx, top - 1);
                path.Close();
                canvas.FillPath(path);
            }
        }
    }
}

/// <summary>
/// Mapa corporal (frente e costas) colorido pela faixa da recuperação estimada de cada grupo muscular.
/// Geometria própria em <see cref="BodyMapGeometry"/>. Só exibe: a lista ao lado traz os textos.
/// </summary>
public sealed class BodyMapView : GraphicsView
{
    public static readonly BindableProperty LevelsProperty = BindableProperty.Create(
        nameof(Levels), typeof(IReadOnlyDictionary<int, RecoveryLevel>), typeof(BodyMapView), null,
        propertyChanged: (b, _, _) => ((BodyMapView)b).Invalidate());

    private static readonly Lazy<IReadOnlyList<(BodyMapGeometry.Region Region, PathF Path)>> Paths = new(() =>
        BodyMapGeometry.Regions.Select(r => (r, PathBuilder.Build(r.Path))).ToList());

    public BodyMapView()
    {
        Drawable = new BodyMapDrawable(this);
        HeightRequest = 300;
        BackgroundColor = Colors.Transparent;
    }

    /// <summary>Faixa de cada grupo; grupos ausentes aparecem com a cor neutra.</summary>
    public IReadOnlyDictionary<int, RecoveryLevel>? Levels
    {
        get => (IReadOnlyDictionary<int, RecoveryLevel>?)GetValue(LevelsProperty);
        set => SetValue(LevelsProperty, value);
    }

    private sealed class BodyMapDrawable(BodyMapView view) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF rect)
        {
            const float labelHeight = 18f;
            const float gapRatio = 0.22f;
            var levels = view.Levels;
            var figureHeight = rect.Height - labelHeight;
            var scale = Math.Min(figureHeight / BodyMapGeometry.FigureHeight,
                rect.Width / (BodyMapGeometry.FigureWidth * (2 + gapRatio)));
            var figureWidth = BodyMapGeometry.FigureWidth * scale;
            var gap = figureWidth * gapRatio;
            var left = rect.X + (rect.Width - (2 * figureWidth + gap)) / 2;

            for (var i = 0; i < 2; i++)
            {
                var back = i == 1;
                var x = left + i * (figureWidth + gap);
                canvas.SaveState();
                canvas.Translate(x, rect.Y);
                canvas.Scale(scale, scale);
                foreach (var (region, path) in Paths.Value)
                {
                    if (region.IsBack != back) continue;
                    canvas.FillColor = region.MuscleGroupId == 0 || levels is null || !levels.TryGetValue(region.MuscleGroupId, out var level)
                        ? Palette.Border
                        : Palette.Recovery(level);
                    canvas.FillPath(path);
                }
                if (!back)
                {
                    canvas.StrokeColor = Palette.Surface;
                    canvas.StrokeSize = 1f;
                    foreach (var (x1, y1, x2, y2) in BodyMapGeometry.AbsLines)
                        canvas.DrawLine(x1, y1, x2, y2);
                }
                canvas.RestoreState();

                canvas.FontSize = 11;
                canvas.FontColor = Palette.TextTertiary;
                canvas.DrawString(back ? "Costas" : "Frente", x, rect.Y + figureHeight, figureWidth, labelHeight,
                    HorizontalAlignment.Center, VerticalAlignment.Bottom);
            }
        }
    }
}

/// <summary>Contêiner com zoom por pinça, arraste e toque duplo para restaurar (visualização ampliada das imagens).</summary>
public sealed class PinchToZoomContainer : ContentView
{
    private double _currentScale = 1;
    private double _startScale = 1;
    private double _xOffset;
    private double _yOffset;

    public PinchToZoomContainer()
    {
        var pinch = new PinchGestureRecognizer();
        pinch.PinchUpdated += OnPinchUpdated;
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += OnPanUpdated;
        var doubleTap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
        doubleTap.Tapped += async (_, _) => await ToggleZoomAsync();
        GestureRecognizers.Add(pinch);
        GestureRecognizers.Add(pan);
        GestureRecognizers.Add(doubleTap);
    }

    private async Task ToggleZoomAsync()
    {
        if (Content is null) return;
        var target = _currentScale > 1.05 ? 1 : 2.5;
        _currentScale = target;
        await Task.WhenAll(Content.ScaleToAsync(target, 200, Easing.CubicOut),
            Content.TranslateToAsync(0, 0, 200, Easing.CubicOut));
        _xOffset = _yOffset = 0;
    }

    private void OnPinchUpdated(object? sender, PinchGestureUpdatedEventArgs e)
    {
        if (Content is null) return;
        switch (e.Status)
        {
            case GestureStatus.Started:
                _startScale = Content.Scale;
                Content.AnchorX = 0;
                Content.AnchorY = 0;
                break;
            case GestureStatus.Running:
                _currentScale = Math.Clamp(_currentScale + (e.Scale - 1) * _startScale, 1, 5);
                var renderedX = Content.X + _xOffset;
                var deltaX = renderedX / Width;
                var deltaWidth = Width / (Content.Width * _startScale);
                var originX = (e.ScaleOrigin.X - deltaX) * deltaWidth;
                var renderedY = Content.Y + _yOffset;
                var deltaY = renderedY / Height;
                var deltaHeight = Height / (Content.Height * _startScale);
                var originY = (e.ScaleOrigin.Y - deltaY) * deltaHeight;
                var targetX = _xOffset - originX * Content.Width * (_currentScale - _startScale);
                var targetY = _yOffset - originY * Content.Height * (_currentScale - _startScale);
                Content.TranslationX = Math.Clamp(targetX, -Content.Width * (_currentScale - 1), 0);
                Content.TranslationY = Math.Clamp(targetY, -Content.Height * (_currentScale - 1), 0);
                Content.Scale = _currentScale;
                break;
            case GestureStatus.Completed:
                _xOffset = Content.TranslationX;
                _yOffset = Content.TranslationY;
                break;
        }
    }

    private void OnPanUpdated(object? sender, PanUpdatedEventArgs e)
    {
        if (Content is null || _currentScale <= 1) return;
        switch (e.StatusType)
        {
            case GestureStatus.Running:
                Content.TranslationX = Math.Clamp(_xOffset + e.TotalX, -Content.Width * (_currentScale - 1), 0);
                Content.TranslationY = Math.Clamp(_yOffset + e.TotalY, -Content.Height * (_currentScale - 1), 0);
                break;
            case GestureStatus.Completed:
                _xOffset = Content.TranslationX;
                _yOffset = Content.TranslationY;
                break;
        }
    }
}
