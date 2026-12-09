using GymTrack.Mobile.Controls;
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Views;

public partial class ImageViewerPage : BasePage
{
    public ImageViewerPage(ImageViewerViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    // Fundo sempre preto: no tema claro, as barras do sistema também ficam pretas enquanto a imagem está aberta.
    protected override void OnAppearing()
    {
        base.OnAppearing();
        ThemeHelper.ApplySystemBars(forceDark: true);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        ThemeHelper.ApplySystemBars();
    }
}
