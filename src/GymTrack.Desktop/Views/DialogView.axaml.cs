using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using GymTrack.Desktop.Services;

namespace GymTrack.Desktop.Views;

public partial class DialogView : UserControl
{
    public DialogView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Campo de texto já focado e selecionado; nos demais diálogos, o botão principal recebe o foco.
        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is DialogRequest { IsPrompt: true })
            {
                Input.Focus();
                Input.SelectAll();
            }
            else
            {
                Focus();
            }
        }, DispatcherPriority.Input);
    }
}
