using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class MeasurementsPage : BasePage
{
    public MeasurementsPage(MeasurementsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
