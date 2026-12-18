using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ProfileEditPage : BasePage
{
    public ProfileEditPage(ProfileEditViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
