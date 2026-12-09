using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class TemplateEditPage : BasePage
{
    public TemplateEditPage(TemplateEditViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    private void OnReorderCompleted(object? sender, EventArgs e) => ((TemplateEditViewModel)BindingContext).OnReordered();
}
