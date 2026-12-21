using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class PhotoComparePage : BasePage
{
    public PhotoComparePage(PhotoCompareViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
