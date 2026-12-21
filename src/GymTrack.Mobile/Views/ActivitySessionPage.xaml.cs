using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ActivitySessionPage : BasePage
{
    public ActivitySessionPage(ActivitySessionViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
