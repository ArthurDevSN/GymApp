using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class CalculatorsPage : BasePage
{
    public CalculatorsPage(CalculatorsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
