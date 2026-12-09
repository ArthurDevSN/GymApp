using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ProgramEditPage : BasePage
{
    public ProgramEditPage(ProgramEditViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
