using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class HomeCustomizePage : BasePage
{
    public HomeCustomizePage(HomeCustomizeViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
