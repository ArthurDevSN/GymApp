using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ProfilesPage : BasePage
{
    public ProfilesPage(ProfilesViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
