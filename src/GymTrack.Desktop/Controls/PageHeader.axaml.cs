using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace GymTrack.Desktop.Controls;

/// <summary>Cabeçalho das telas. Com <see cref="BackCommand"/> definido, mostra o botão voltar.</summary>
public partial class PageHeader : UserControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<PageHeader, string?>(nameof(Title));
    public static readonly StyledProperty<string?> SubtitleProperty = AvaloniaProperty.Register<PageHeader, string?>(nameof(Subtitle));
    public static readonly StyledProperty<string?> OverlineProperty = AvaloniaProperty.Register<PageHeader, string?>(nameof(Overline));
    public static readonly StyledProperty<ICommand?> BackCommandProperty = AvaloniaProperty.Register<PageHeader, ICommand?>(nameof(BackCommand));
    public static readonly StyledProperty<object?> ActionsProperty = AvaloniaProperty.Register<PageHeader, object?>(nameof(Actions));

    public PageHeader()
    {
        InitializeComponent();
    }

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Subtitle { get => GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public string? Overline { get => GetValue(OverlineProperty); set => SetValue(OverlineProperty, value); }
    public ICommand? BackCommand { get => GetValue(BackCommandProperty); set => SetValue(BackCommandProperty, value); }
    public object? Actions { get => GetValue(ActionsProperty); set => SetValue(ActionsProperty, value); }
}
