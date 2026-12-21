using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ProgressPhotosPage : BasePage
{
    public ProgressPhotosPage(ProgressPhotosViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
