using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class FoodEntryPage : BasePage
{
    public FoodEntryPage(FoodEntryViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
