using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class MealsPage : BasePage
{
    public MealsPage(MealsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
