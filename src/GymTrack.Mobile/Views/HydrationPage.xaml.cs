using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class HydrationPage : BasePage
{
    public HydrationPage(HydrationViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
