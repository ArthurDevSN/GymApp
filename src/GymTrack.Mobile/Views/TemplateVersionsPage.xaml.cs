using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class TemplateVersionsPage : BasePage
{
    public TemplateVersionsPage(TemplateVersionsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
