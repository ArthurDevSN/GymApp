using Avalonia.Headless.XUnit;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.ViewModels;
using GymTrack.Domain.Enums;
using SkiaSharp;

namespace GymTrack.Desktop.Tests;

/// <summary>Evolução corporal pelo computador: composição e observações do peso, medidas e fotos de evolução.</summary>
public sealed class BodyEvolutionTests
{
    [AvaloniaFact]
    public async Task Weight_form_saves_composition_and_notes_and_progress_shows_the_analysis()
    {
        await Ui.OpenAsync();
        var body = Ui.Get<BodyMeasurementService>();
        foreach (var old in await body.ListEntriesAsync()) await body.DeleteEntryAsync(old.Id);
        var nav = Ui.Navigation;
        var dialogs = Ui.Get<DialogService>();
        var progress = await OpenBodyAsync();

        await progress.RegisterWeightCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        var entry = (WeightEntryViewModel)nav.Current!.ViewModel;
        Assert.False(entry.ShowComposition);
        entry.ToggleCompositionCommand.Execute(null);
        Assert.True(entry.ShowComposition);
        Assert.Equal("kg", entry.MassUnitLabel);
        var yesterday = DateTime.Today.AddDays(-1);
        entry.WeightText = "80";
        entry.LeanMassText = "64";
        entry.MuscleMassText = "70"; // maior que a massa magra: recusado
        entry.NotesText = "Em jejum";
        entry.Date = yesterday;
        var refused = entry.SaveCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Assert.Equal("Verifique os dados", dialogs.Current!.Title);
        Assert.Equal("A massa muscular não pode ser maior que a massa magra.", dialogs.Current.Message);
        dialogs.Current.AcceptCommand.Execute(null);
        await refused;
        Assert.Equal("WeightEntryPage", nav.Current!.Route);

        entry.MuscleMassText = "36,5";
        await entry.SaveCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("ProgressPage", nav.Current!.Route);
        var saved = Assert.Single(await body.ListEntriesAsync());
        Assert.Equal(64m, saved.LeanMassKg);
        Assert.Equal(36.5m, saved.MuscleMassKg);
        Assert.Null(saved.FatMassKg); // calculada só na exibição
        Assert.Equal("Em jejum", saved.Notes);

        // Tendência e composição (valores calculados marcados como tal).
        Assert.Equal($"80 kg em {yesterday:dd/MM/yyyy}", progress.TrendLines.Single(l => l.Label == "Peso atual").Value);
        Assert.True(progress.HasComposition);
        Assert.Equal("20% · calculada", progress.CompositionLines.Single(l => l.Label == "Gordura corporal").Value);
        Assert.Equal("16 kg · calculada", progress.CompositionLines.Single(l => l.Label == "Massa de gordura").Value);
        Assert.Equal("64 kg", progress.CompositionLines.Single(l => l.Label == "Massa magra").Value);
        Assert.Equal("36,5 kg", progress.CompositionLines.Single(l => l.Label == "Massa muscular").Value);
        Assert.Contains("estimativas, não medições", progress.CompositionCaption);
        Assert.Equal(4, progress.WindowLines.Count);
        Assert.Contains("Em jejum", progress.RecentWeights.Single().Details);

        // Ao corrigir, a composição já aparece aberta com os valores gravados.
        await progress.OpenWeightEntryCommand.ExecuteAsync(progress.RecentWeights.Single());
        await Ui.SettleAsync();
        var edit = (WeightEntryViewModel)nav.Current!.ViewModel;
        Assert.True(edit.ShowComposition);
        Assert.Equal("64", edit.LeanMassText);
        Assert.Equal("36,5", edit.MuscleMassText);
        Assert.Equal("", edit.FatMassText);
        Assert.Equal("Em jejum", edit.NotesText);
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        foreach (var old in await body.ListEntriesAsync()) await body.DeleteEntryAsync(old.Id);
        await LeaveBodyAsync(progress);
    }

    [AvaloniaFact]
    public async Task Measurements_are_registered_compared_corrected_and_deleted()
    {
        await Ui.OpenAsync();
        var service = Ui.Get<BodyCircumferenceService>();
        await ClearMeasurementsAsync(service);
        var nav = Ui.Navigation;
        var dialogs = Ui.Get<DialogService>();
        var progress = await OpenBodyAsync();

        await progress.OpenMeasurementsCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("MeasurementsPage", nav.Current!.Route);
        var page = (MeasurementsViewModel)nav.Current.ViewModel;
        Assert.True(page.IsEmpty);
        Assert.False(page.CanCompare);

        // Primeiro dia (há 30 dias): cintura e braço direito.
        var first = DateTime.Today.AddDays(-30);
        await page.AddCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        var entry = (MeasurementEntryViewModel)nav.Current!.ViewModel;
        Assert.Equal("Registrar medidas", entry.PageTitle);
        Assert.Equal(12, entry.Fields.Count);
        entry.Date = first;
        Field(entry, CircumferenceSite.Waist).Text = "90";
        Field(entry, CircumferenceSite.RightArm).Text = "36";
        await entry.SaveCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("MeasurementsPage", nav.Current!.Route);
        Assert.True(page.HasData);
        Assert.Equal("90 cm", page.Sites.Single(s => s.Site == CircumferenceSite.Waist).Value);
        Assert.Equal("—", page.Sites.Single(s => s.Site == CircumferenceSite.Hips).Value);

        // Segundo dia (hoje): o campo mostra a última medida como dica; texto inválido e data apagada são recusados.
        await page.AddCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        var second = (MeasurementEntryViewModel)nav.Current!.ViewModel;
        Assert.Equal("Último: 90", Field(second, CircumferenceSite.Waist).Placeholder);
        Field(second, CircumferenceSite.Waist).Text = "abc";
        second.Date = null;
        var refused = second.SaveCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Assert.Equal("Informe a data das medidas.\nCintura: digite só números (ex.: 82,5).", dialogs.Current!.Message);
        dialogs.Current.AcceptCommand.Execute(null);
        await refused;
        Field(second, CircumferenceSite.Waist).Text = "88,5";
        second.Date = DateTime.Today;
        await second.SaveCommand.ExecuteAsync(null);
        await Ui.SettleAsync();

        // Comparação: primeiro dia contra o mais recente.
        Assert.True(page.CanCompare);
        Assert.Equal(2, page.Days.Count);
        Assert.Equal("90 cm → 88,5 cm (-1,5 cm)", page.ComparisonLines.Single(l => l.Label == "Cintura").Value);
        Assert.Equal("36 cm → não medido", page.ComparisonLines.Single(l => l.Label == "Braço direito").Value);
        Assert.Equal("Histórico: Cintura", page.SelectedSiteTitle);
        Assert.True(page.HasSiteChart);
        Assert.Equal("88,5 cm (-1,5 cm)", page.SiteHistory[0].Value);

        // Outro local: histórico próprio.
        await page.SelectSiteCommand.ExecuteAsync(page.Sites.Single(s => s.Site == CircumferenceSite.RightArm));
        Assert.Equal("Histórico: Braço direito", page.SelectedSiteTitle);
        Assert.Single(page.SiteHistory);
        Assert.False(page.HasSiteChart);
        Assert.True(page.Sites.Single(s => s.Site == CircumferenceSite.RightArm).IsSelected);

        // Corrigir o dia mais recente e depois excluí-lo.
        await page.OpenDayCommand.ExecuteAsync(page.Days[0]);
        await Ui.SettleAsync();
        var edit = (MeasurementEntryViewModel)nav.Current!.ViewModel;
        Assert.True(edit.IsEditing);
        Assert.Equal("Editar medidas", edit.PageTitle);
        Assert.Equal("88,5", Field(edit, CircumferenceSite.Waist).Text);
        Field(edit, CircumferenceSite.Waist).Text = "88";
        await edit.SaveCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("88 cm", page.Sites.Single(s => s.Site == CircumferenceSite.Waist).Value);

        await page.OpenDayCommand.ExecuteAsync(page.Days[0]);
        await Ui.SettleAsync();
        var delete = ((MeasurementEntryViewModel)nav.Current!.ViewModel).DeleteCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Assert.Equal("Excluir medidas?", dialogs.Current!.Title);
        dialogs.Current.AcceptCommand.Execute(null);
        await delete;
        await Ui.SettleAsync();
        Assert.Equal("MeasurementsPage", nav.Current!.Route);
        Assert.Single(page.Days);
        Assert.False(page.CanCompare);

        await ClearMeasurementsAsync(service);
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        await LeaveBodyAsync(progress);
    }

    [AvaloniaFact]
    public async Task Progress_photos_are_listed_edited_compared_and_deleted()
    {
        await Ui.OpenAsync();
        var photos = Ui.Get<ProgressPhotoService>();
        foreach (var old in await photos.ListAsync()) await photos.DeleteAsync(old.Id);
        var nav = Ui.Navigation;
        var dialogs = Ui.Get<DialogService>();
        var today = DateOnly.FromDateTime(DateTime.Today);
        // O seletor de arquivos não abre sem janela: as fotos entram pelo mesmo serviço que o botão usa.
        await using (var image = Png(SKColors.SteelBlue))
            await photos.AddAsync(image, ".png", new ProgressPhotoInput(today.AddDays(-60), PhotoCategory.Front, null));
        await using (var image = Png(SKColors.IndianRed))
            await photos.AddAsync(image, ".png", new ProgressPhotoInput(today, PhotoCategory.Front, "Depois do ciclo"));
        var progress = await OpenBodyAsync();

        await progress.OpenPhotosCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("ProgressPhotosPage", nav.Current!.Route);
        var gallery = (ProgressPhotosViewModel)nav.Current.ViewModel;
        Assert.True(gallery.HasPhotos);
        Assert.True(gallery.CanCompare);
        Assert.Equal("2 fotos · clique em uma foto para ver, corrigir ou excluir.", gallery.Summary);
        Assert.All(gallery.Groups.SelectMany(g => g), tile => Assert.True(tile.HasImage));
        var newest = gallery.Groups[0][0];
        Assert.Equal(today.ToString("dd/MM"), newest.Date);

        // Filtro por ângulo.
        await gallery.SelectFilterCommand.ExecuteAsync(gallery.Filters.Single(f => f.Label == "Costas"));
        await Ui.SettleAsync();
        Assert.False(gallery.HasPhotos);
        Assert.Equal("Nenhuma foto com este ângulo.", gallery.Summary);
        await gallery.SelectFilterCommand.ExecuteAsync(gallery.Filters.Single(f => f.Label == "Todas"));
        await Ui.SettleAsync();

        // Corrigir o ângulo e as observações da foto mais recente.
        await gallery.OpenCommand.ExecuteAsync(gallery.Groups[0][0]);
        await Ui.SettleAsync();
        Assert.Equal("ProgressPhotoPage", nav.Current!.Route);
        var photo = (ProgressPhotoViewModel)nav.Current.ViewModel;
        Assert.True(photo.HasImage);
        Assert.Equal("Depois do ciclo", photo.NotesText);
        Assert.Equal("Peso: sem pesagem até 7 dias antes", photo.WeightInfo);
        photo.CategoryIndex = 1; // Lado
        photo.NotesText = "Luz da manhã";
        await photo.SaveCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("ProgressPhotosPage", nav.Current!.Route);
        var updated = (await photos.ListAsync())[0];
        Assert.Equal(PhotoCategory.Side, updated.Category);
        Assert.Equal("Luz da manhã", updated.Notes);

        // Comparar: intervalo de dois meses e aviso de ângulos diferentes.
        await gallery.CompareCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("PhotoComparePage", nav.Current!.Route);
        var compare = (PhotoCompareViewModel)nav.Current.ViewModel;
        Assert.False(compare.NotEnough);
        Assert.True(compare.HasComparison);
        Assert.NotNull(compare.FirstImage);
        Assert.NotNull(compare.SecondImage);
        Assert.Equal("2 meses", compare.Lines.Single(l => l.Label == "Intervalo").Value);
        Assert.Equal("ângulos diferentes", compare.Lines.Single(l => l.Label == "Atenção").Value);
        compare.SecondIndex = compare.FirstIndex; // a mesma foto dos dois lados não compara
        await Ui.SettleAsync();
        Assert.False(compare.HasComparison);
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Excluir: a linha e o arquivo saem.
        var storage = Ui.Get<IMediaStorage>();
        var path = storage.GetFullPath((await photos.GetAsync(updated.Id))!.FilePath);
        Assert.True(File.Exists(path));
        await gallery.OpenCommand.ExecuteAsync(gallery.Groups[0][0]);
        await Ui.SettleAsync();
        var delete = ((ProgressPhotoViewModel)nav.Current!.ViewModel).DeleteCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Assert.Equal("Excluir foto?", dialogs.Current!.Title);
        Assert.Equal("A foto será apagada deste perfil e do computador.", dialogs.Current.Message);
        dialogs.Current.AcceptCommand.Execute(null);
        await delete;
        await Ui.SettleAsync();
        Assert.Equal("ProgressPhotosPage", nav.Current!.Route);
        Assert.False(File.Exists(path));
        Assert.False(gallery.CanCompare);
        Assert.Single(await photos.ListAsync());

        foreach (var old in await photos.ListAsync()) await photos.DeleteAsync(old.Id);
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        await LeaveBodyAsync(progress);
    }

    private static SiteField Field(MeasurementEntryViewModel vm, CircumferenceSite site) => vm.Fields.Single(f => f.Site == site);

    private static async Task ClearMeasurementsAsync(BodyCircumferenceService service)
    {
        foreach (var day in (await service.GetOverviewAsync()).Days) await service.DeleteDayAsync(day.Date);
    }

    private static async Task<ProgressViewModel> OpenBodyAsync()
    {
        await Ui.Navigation.SelectSectionAsync(AppSection.Progress);
        await Ui.SettleAsync();
        var progress = (ProgressViewModel)Ui.Navigation.Current!.ViewModel;
        await progress.SelectSegmentCommand.ExecuteAsync(progress.Segments.First(c => c.Label == "Corpo"));
        await Ui.SettleAsync();
        return progress;
    }

    private static async Task LeaveBodyAsync(ProgressViewModel progress)
    {
        await progress.SelectSegmentCommand.ExecuteAsync(progress.Segments.First(c => c.Label == "Treino"));
        await Ui.SettleAsync();
    }

    /// <summary>Imagem PNG simples (retrato 300×400) gerada no teste.</summary>
    internal static MemoryStream Png(SKColor color)
    {
        using var bitmap = new SKBitmap(300, 400);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(color);
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
            canvas.DrawCircle(150, 110, 50, paint);
            canvas.DrawRect(95, 170, 110, 190, paint);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return new MemoryStream(data.ToArray());
    }
}
