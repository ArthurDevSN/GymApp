using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class SyncPage : BasePage
{
    public SyncPage(SyncViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
