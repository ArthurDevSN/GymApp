using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GymTrack.Desktop.Helpers;

namespace GymTrack.Desktop.Controls;

/// <summary>
/// Imagem com zoom pela roda do mouse (em torno do ponteiro), arrastar para mover e duplo clique para alternar
/// entre "caber na tela" e 2×. Com <see cref="Animation"/>, mostra o GIF animado (a troca de quadros mantém o zoom).
/// </summary>
public sealed class ZoomImage : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<ZoomImage, Bitmap?>(nameof(Source));

    public static readonly StyledProperty<GifAnimation?> AnimationProperty =
        AvaloniaProperty.Register<ZoomImage, GifAnimation?>(nameof(Animation));

    private const double MaxZoom = 8;
    private double _zoom = 1;
    private Vector _offset;
    private Point? _dragStart;
    private Vector _dragOffset;
    private readonly GifPlayer _player;

    static ZoomImage()
    {
        AffectsRender<ZoomImage>(SourceProperty);
        SourceProperty.Changed.AddClassHandler<ZoomImage>((z, _) => z.Reset());
        AnimationProperty.Changed.AddClassHandler<ZoomImage>((z, _) => z._player.Play(z.Animation));
        FocusableProperty.OverrideDefaultValue<ZoomImage>(true);
    }

    public ZoomImage()
    {
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        _player = new GifPlayer(InvalidateVisual);
    }

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public GifAnimation? Animation
    {
        get => GetValue(AnimationProperty);
        set => SetValue(AnimationProperty, value);
    }

    /// <summary>Quadro atual do GIF ou, sem animação, a imagem estática.</summary>
    private Bitmap? Current => _player.Frame ?? Source;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _player.SetVisible(true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _player.SetVisible(false);
    }

    public void Reset()
    {
        _zoom = 1;
        _offset = default;
        InvalidateVisual();
    }

    /// <summary>Retângulo da imagem ajustada à área (zoom 1).</summary>
    private Rect FitRect()
    {
        if (Current is not { } source || Bounds.Width <= 0 || Bounds.Height <= 0) return default;
        var size = source.Size;
        var scale = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
        var w = size.Width * scale;
        var h = size.Height * scale;
        return new Rect((Bounds.Width - w) / 2, (Bounds.Height - h) / 2, w, h);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // recebe eventos do mouse em toda a área
        if (Current is not { } source) return;
        // Tela = ponto (na escala "caber na tela") × zoom + deslocamento.
        var fit = FitRect();
        var dest = new Rect(fit.X * _zoom + _offset.X, fit.Y * _zoom + _offset.Y, fit.Width * _zoom, fit.Height * _zoom);
        context.DrawImage(source, new Rect(source.Size), dest);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        ZoomAround(e.GetPosition(this), e.Delta.Y > 0 ? 1.2 : 1 / 1.2);
        e.Handled = true;
    }

    private void ZoomAround(Point pointer, double factor)
    {
        var newZoom = Math.Clamp(_zoom * factor, 1, MaxZoom);
        if (Math.Abs(newZoom - _zoom) < 0.0001) return;
        // Mantém fixo o ponto da imagem que está sob o ponteiro.
        var ratio = newZoom / _zoom;
        _offset = new Vector(pointer.X - (pointer.X - _offset.X) * ratio, pointer.Y - (pointer.Y - _offset.Y) * ratio);
        _zoom = newZoom;
        Clamp();
        InvalidateVisual();
    }

    /// <summary>Não deixa a imagem sair totalmente da área.</summary>
    private void Clamp()
    {
        if (_zoom <= 1)
        {
            _offset = default;
            return;
        }
        var fit = FitRect();
        var w = fit.Width * _zoom;
        var h = fit.Height * _zoom;
        var minX = Math.Min(0, Bounds.Width - w) - fit.X * _zoom;
        var maxX = Math.Max(0, Bounds.Width - w) - fit.X * _zoom;
        var minY = Math.Min(0, Bounds.Height - h) - fit.Y * _zoom;
        var maxY = Math.Max(0, Bounds.Height - h) - fit.Y * _zoom;
        if (w <= Bounds.Width) minX = maxX = (Bounds.Width - w) / 2 - fit.X * _zoom;
        if (h <= Bounds.Height) minY = maxY = (Bounds.Height - h) / 2 - fit.Y * _zoom;
        _offset = new Vector(Math.Clamp(_offset.X, minX, maxX), Math.Clamp(_offset.Y, minY, maxY));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.ClickCount == 2)
        {
            if (_zoom > 1) Reset();
            else ZoomAround(e.GetPosition(this), 2);
            e.Handled = true;
            return;
        }
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragStart = e.GetPosition(this);
        _dragOffset = _offset;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragStart is not { } start || _zoom <= 1) return;
        _offset = _dragOffset + (e.GetPosition(this) - start);
        Clamp();
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragStart = null;
        e.Pointer.Capture(null);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Clamp();
    }
}
