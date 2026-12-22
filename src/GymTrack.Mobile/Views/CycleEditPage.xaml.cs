using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class CycleEditPage : BasePage
{
    public CycleEditPage(CycleEditViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
