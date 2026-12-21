using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class EnergyBalancePage : BasePage
{
    public EnergyBalancePage(EnergyBalanceViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
