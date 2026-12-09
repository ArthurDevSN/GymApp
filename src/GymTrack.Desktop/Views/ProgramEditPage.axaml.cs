using Avalonia.Controls;
using Avalonia.Threading;

namespace GymTrack.Desktop.Views;

public partial class ProgramEditPage : UserControl
{
    public ProgramEditPage()
    {
        InitializeComponent();
        // Já abre com o cursor no nome.
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => NameBox.Focus(), DispatcherPriority.Input);
    }
}
