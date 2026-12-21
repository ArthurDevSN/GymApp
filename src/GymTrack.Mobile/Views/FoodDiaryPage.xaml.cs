using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class FoodDiaryPage : BasePage
{
    public FoodDiaryPage(FoodDiaryViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
