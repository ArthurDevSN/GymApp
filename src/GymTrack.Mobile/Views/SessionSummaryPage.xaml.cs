using GymTrack.Mobile.Controls;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class SessionSummaryPage : BasePage
{
    public SessionSummaryPage(SessionSummaryViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        Badge.Scale = 0.3;
        await Badge.ScaleToAsync(1.1, 260, Easing.CubicOut);
        await Badge.ScaleToAsync(1.0, 140, Easing.CubicIn);
    }

    protected override bool OnBackButtonPressed()
    {
        Shell.Current.GoToAsync("//home");
        return true;
    }
}
