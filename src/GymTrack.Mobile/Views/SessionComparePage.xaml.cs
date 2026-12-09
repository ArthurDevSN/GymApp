using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class SessionComparePage : BasePage
{
    public SessionComparePage(SessionCompareViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
