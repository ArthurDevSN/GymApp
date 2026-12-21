using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class HealthIntegrationPage : BasePage
{
    public HealthIntegrationPage(HealthIntegrationViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
