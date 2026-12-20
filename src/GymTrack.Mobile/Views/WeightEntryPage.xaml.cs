using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class WeightEntryPage : BasePage
{
    public WeightEntryPage(WeightEntryViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
