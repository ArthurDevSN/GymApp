using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ProgramDetailPage : BasePage
{
    public ProgramDetailPage(ProgramDetailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
