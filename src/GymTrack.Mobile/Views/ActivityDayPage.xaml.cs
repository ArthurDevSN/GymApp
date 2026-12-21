using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ActivityDayPage : BasePage
{
    public ActivityDayPage(ActivityDayViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
