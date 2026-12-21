using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class MeasurementEntryPage : BasePage
{
    public MeasurementEntryPage(MeasurementEntryViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
