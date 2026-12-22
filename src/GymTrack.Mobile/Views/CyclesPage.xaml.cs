using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class CyclesPage : BasePage
{
    public CyclesPage(CyclesViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
