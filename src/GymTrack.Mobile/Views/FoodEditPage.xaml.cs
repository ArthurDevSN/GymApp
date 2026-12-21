using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class FoodEditPage : BasePage
{
    public FoodEditPage(FoodEditViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
