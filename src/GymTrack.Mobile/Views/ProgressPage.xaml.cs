using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ProgressPage : BasePage
{
    public ProgressPage(ProgressViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
