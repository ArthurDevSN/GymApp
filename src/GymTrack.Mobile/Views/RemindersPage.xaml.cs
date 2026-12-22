using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class RemindersPage : BasePage
{
    public RemindersPage(RemindersViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
