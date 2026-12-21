using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class RecoveryPage : BasePage
{
    public RecoveryPage(RecoveryViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
