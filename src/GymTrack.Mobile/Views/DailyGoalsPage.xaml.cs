using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class DailyGoalsPage : BasePage
{
    public DailyGoalsPage(DailyGoalsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
