using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Services;
using GymTrack.Desktop.Controls;
using GymTrack.Desktop.Helpers;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.ViewModels;

namespace GymTrack.Desktop.Tests;

/// <summary>Os GIFs da biblioteca animam no detalhe do exercício e na ampliação; o resto continua estático.</summary>
public sealed class AnimationTests
{
    [AvaloniaFact]
    public async Task Library_gif_plays_on_exercise_detail_and_zoom()
    {
        await Ui.OpenAsync();
        var nav = Ui.Navigation;
        await nav.ResetAsync();
        await Ui.SettleAsync();
        var all = await Ui.Get<ExerciseService>().SearchAsync(new ExerciseFilter());
        var bench = all.Single(e => e.SeedKey == "supino-reto-barra");
        var sidePlank = all.Single(e => e.SeedKey == "prancha-lateral");

        await nav.SelectSectionAsync(AppSection.Exercises);
        await Ui.SettleAsync();
        await Ui.GoAsync("ExerciseDetailPage", ("id", bench.Id));
        var detail = (ExerciseDetailViewModel)nav.Current!.ViewModel;
        Assert.NotNull(detail.Animation);
        Assert.Equal(2, detail.Animation.Frames.Count);
        Assert.All(detail.Animation.Durations, d => Assert.Equal(TimeSpan.FromSeconds(1), d));
        var image = Ui.Window.GetVisualDescendants().OfType<AnimatedImage>().Single();
        Assert.Same(detail.Animation, image.Animation);
        var first = Render(image);
        await Ui.WaitAsync(() => Render(image) != first, 5000); // troca de quadro depois de 1 s

        // A ampliação (também aberta pela miniatura do treino, com o caminho do snapshot) reaproveita os quadros.
        await Ui.GoAsync("ImageViewerPage", ("path", "bundled/exercises/supino-reto-barra.png"), ("group", bench.PrimaryMuscleGroupId),
            ("title", bench.Name), ("caption", ""));
        var viewer = (ImageViewerViewModel)nav.Current!.ViewModel;
        Assert.Same(detail.Animation, viewer.Animation);
        Assert.Same(viewer.Animation, Ui.Window.GetVisualDescendants().OfType<ZoomImage>().Single().Animation);
        await nav.GoBackAsync();
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Isometria: sem animação, a tela mostra a imagem estática.
        await Ui.GoAsync("ExerciseDetailPage", ("id", sidePlank.Id));
        var plankDetail = (ExerciseDetailViewModel)nav.Current!.ViewModel;
        Assert.Null(plankDetail.Animation);
        Assert.NotNull(plankDetail.Image);
        await nav.ResetAsync();
        await Ui.SettleAsync();
    }

    [AvaloniaFact]
    public async Task Partial_gif_frames_are_drawn_over_the_previous_frame()
    {
        await Ui.OpenAsync();
        await Ui.Navigation.ResetAsync();
        await Ui.SettleAsync();

        var animation = GifAnimation.Decode(MediaImage.FullPath("bundled/exercises/supino-reto-barra.gif")!);
        Assert.NotNull(animation);
        var start = Pixels(animation.Frames[0]);
        var end = Pixels(animation.Frames[1]);
        Assert.NotEqual(start, end);
        // O 2º quadro do arquivo só traz a área da figura que muda: o canto vem do 1º quadro (papel #F8F4EC, opaco).
        byte[] paper = [0xEC, 0xF4, 0xF8, 0xFF];
        Assert.Equal(paper, start[..4]);
        Assert.Equal(paper, end[..4]);

        // Imagem estática (um quadro só) não vira animação.
        Assert.Null(GifAnimation.Decode(MediaImage.FullPath("bundled/exercises/supino-reto-barra.png")!));
    }

    /// <summary>Hash da imagem desenhada pelo controle.</summary>
    private static string Render(Visual control)
    {
        Dispatcher.UIThread.RunJobs();
        var size = new PixelSize(Math.Max(1, (int)control.Bounds.Width), Math.Max(1, (int)control.Bounds.Height));
        using var bitmap = new RenderTargetBitmap(size);
        bitmap.Render(control);
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        return Convert.ToHexString(SHA256.HashData(stream.ToArray()));
    }

    /// <summary>Pixels BGRA (pré-multiplicados) do bitmap.</summary>
    private static byte[] Pixels(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var stride = size.Width * 4;
        var buffer = new byte[stride * size.Height];
        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), buffer.Length, stride);
        }
        finally
        {
            handle.Free();
        }
        return buffer;
    }
}
