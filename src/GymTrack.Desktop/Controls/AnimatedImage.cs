using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GymTrack.Desktop.Helpers;

namespace GymTrack.Desktop.Controls;

/// <summary>
/// Imagem que reproduz um GIF (<see cref="Animation"/>) enquanto está na tela; sem animação, mostra <see cref="Source"/>.
/// Mesmo layout do <see cref="Image"/> (<see cref="Stretch"/> e <see cref="StretchDirection"/>), cujo desenho não pode
/// ser estendido.
/// </summary>
public sealed class AnimatedImage : Control
{
    public static readonly StyledProperty<IImage?> SourceProperty = Image.SourceProperty.AddOwner<AnimatedImage>();

    public static readonly StyledProperty<GifAnimation?> AnimationProperty =
        AvaloniaProperty.Register<AnimatedImage, GifAnimation?>(nameof(Animation));

    public static readonly StyledProperty<Stretch> StretchProperty = Image.StretchProperty.AddOwner<AnimatedImage>();

    public static readonly StyledProperty<StretchDirection> StretchDirectionProperty =
        Image.StretchDirectionProperty.AddOwner<AnimatedImage>();

    private readonly GifPlayer _player;

    static AnimatedImage()
    {
        AffectsRender<AnimatedImage>(SourceProperty, AnimationProperty, StretchProperty, StretchDirectionProperty);
        AffectsMeasure<AnimatedImage>(SourceProperty, AnimationProperty, StretchProperty, StretchDirectionProperty);
    }

    public AnimatedImage() => _player = new GifPlayer(InvalidateVisual);

    public IImage? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public GifAnimation? Animation
    {
        get => GetValue(AnimationProperty);
        set => SetValue(AnimationProperty, value);
    }

    public Stretch Stretch
    {
        get => GetValue(StretchProperty);
        set => SetValue(StretchProperty, value);
    }

    public StretchDirection StretchDirection
    {
        get => GetValue(StretchDirectionProperty);
        set => SetValue(StretchDirectionProperty, value);
    }

    private IImage? Current => _player.Frame ?? Source;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == AnimationProperty) _player.Play(Animation);
    }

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

    protected override Size MeasureOverride(Size availableSize) =>
        Current is { } image ? Stretch.CalculateSize(availableSize, image.Size, StretchDirection) : default;

    protected override Size ArrangeOverride(Size finalSize) =>
        Current is { } image ? Stretch.CalculateSize(finalSize, image.Size, StretchDirection.Both) : default;

    public override void Render(DrawingContext context)
    {
        if (Current is not { } image || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var viewPort = new Rect(Bounds.Size);
        var scale = Stretch.CalculateScaling(Bounds.Size, image.Size, StretchDirection);
        var destination = viewPort.CenterRect(new Rect(image.Size * scale)).Intersect(viewPort);
        var source = new Rect(image.Size).CenterRect(new Rect(destination.Size / scale));
        context.DrawImage(image, source, destination);
    }
}

/// <summary>Troca os quadros de um <see cref="GifAnimation"/> no ritmo do arquivo, só enquanto o controle está na tela.</summary>
internal sealed class GifPlayer
{
    private readonly DispatcherTimer _timer = new();
    private readonly Action _frameChanged;
    private GifAnimation? _animation;
    private int _index;
    private bool _visible;

    public GifPlayer(Action frameChanged)
    {
        _frameChanged = frameChanged;
        _timer.Tick += (_, _) => Next();
    }

    /// <summary>Quadro atual, ou null sem animação.</summary>
    public Bitmap? Frame => _animation?.Frames[_index];

    public void Play(GifAnimation? animation)
    {
        _animation = animation;
        _index = 0;
        Schedule();
        _frameChanged();
    }

    public void SetVisible(bool visible)
    {
        _visible = visible;
        Schedule();
    }

    private void Next()
    {
        if (_animation is null) return;
        _index = (_index + 1) % _animation.Frames.Count;
        Schedule();
        _frameChanged();
    }

    private void Schedule()
    {
        _timer.Stop();
        if (!_visible || _animation is null) return;
        _timer.Interval = _animation.Durations[_index];
        _timer.Start();
    }
}
