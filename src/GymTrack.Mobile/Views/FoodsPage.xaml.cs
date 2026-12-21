using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class FoodsPage : BasePage
{
    public FoodsPage(FoodsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
