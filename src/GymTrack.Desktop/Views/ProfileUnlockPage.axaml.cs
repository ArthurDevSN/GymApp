using Avalonia.Controls;
using Avalonia.Threading;

namespace GymTrack.Desktop.Views;

public partial class ProfileUnlockPage : UserControl
{
    public ProfileUnlockPage()
    {
        InitializeComponent();
        // O cursor fica no campo do PIN: basta digitar e apertar Enter (também depois de um erro ou da espera).
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(FocusPin, DispatcherPriority.Loaded);
        SubmitButton.Click += (_, _) => FocusPin();
        PinBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsEnabledProperty && PinBox.IsEnabled) FocusPin();
        };
    }

    private void FocusPin()
    {
        if (PinBox.IsEffectivelyEnabled) PinBox.Focus();
    }
}
