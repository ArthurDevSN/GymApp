using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ProgressPhotoPage : BasePage
{
    public ProgressPhotoPage(ProgressPhotoViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
