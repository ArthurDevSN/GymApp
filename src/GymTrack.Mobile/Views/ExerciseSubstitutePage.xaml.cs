using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ExerciseSubstitutePage : BasePage
{
    public ExerciseSubstitutePage(ExerciseSubstituteViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
