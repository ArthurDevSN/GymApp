using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ExerciseEditPage : BasePage
{
    public ExerciseEditPage(ExerciseEditViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
