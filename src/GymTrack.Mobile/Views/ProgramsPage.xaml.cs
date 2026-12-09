using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ProgramsPage : BasePage
{
    public ProgramsPage(ProgramsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
