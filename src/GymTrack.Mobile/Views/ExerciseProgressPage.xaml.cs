using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ExerciseProgressPage : BasePage
{
    public ExerciseProgressPage(ExerciseProgressViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
