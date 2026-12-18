using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ProfileUnlockPage : BasePage
{
    public ProfileUnlockPage(ProfileUnlockViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
