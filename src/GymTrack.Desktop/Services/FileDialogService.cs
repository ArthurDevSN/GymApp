using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using SkiaSharp;

namespace GymTrack.Desktop.Services;

/// <summary>Janelas do sistema para abrir e salvar arquivos (backup, CSV, imagens dos exercícios e fotos dos perfis).</summary>
public sealed class FileDialogService
{
    private const int MaxImageSide = 1600;

    private static IStorageProvider StorageProvider =>
        ((Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as TopLevel)?.StorageProvider
        ?? throw new InvalidOperationException("A janela do app ainda não está pronta.");

    /// <summary>Pergunta onde salvar e copia o arquivo para lá. Retorna o caminho escolhido ou nulo se cancelado.</summary>
    public async Task<string?> SaveCopyAsync(string sourcePath, string title, string typeName, string extension)
    {
        var file = await PickSaveFileAsync(Path.GetFileName(sourcePath), title, typeName, extension);
        return file is null ? null : await WriteAsync(file, sourcePath);
    }

    /// <summary>
    /// Pergunta primeiro onde salvar e só então gera o arquivo (ex.: backup) numa pasta temporária, grava no local escolhido
    /// e apaga o temporário. Retorna o caminho escolhido ou nulo se cancelado.
    /// </summary>
    public async Task<string?> SaveGeneratedAsync(string suggestedName, string title, string typeName, string extension,
        Func<string, Task<string>> generate)
    {
        var file = await PickSaveFileAsync(suggestedName, title, typeName, extension);
        if (file is null) return null;
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gymtrack-exports", Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var generated = await generate(folder);
            return await WriteAsync(file, generated);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { /* temporário: o sistema limpa depois */ }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<IStorageFile?> PickSaveFileAsync(string suggestedName, string title, string typeName, string extension)
    {
        var provider = StorageProvider;
        return await provider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension.TrimStart('.'),
            ShowOverwritePrompt = true,
            SuggestedStartLocation = await provider.TryGetWellKnownFolderAsync(WellKnownFolder.Documents),
            FileTypeChoices = [new FilePickerFileType(typeName) { Patterns = [$"*{extension}"] }]
        });
    }

    private static async Task<string> WriteAsync(IStorageFile file, string sourcePath)
    {
        await using (var target = await file.OpenWriteAsync())
        await using (var source = File.OpenRead(sourcePath))
        {
            await source.CopyToAsync(target);
            if (target.CanSeek) target.SetLength(target.Position); // ao sobrescrever um arquivo maior, não deixa sobras
        }
        return file.TryGetLocalPath() ?? file.Name;
    }

    /// <summary>Escolhe um arquivo e devolve uma cópia temporária local (apague depois de usar).</summary>
    public async Task<string?> OpenCopyAsync(string title, string typeName, params string[] extensions)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(typeName) { Patterns = extensions.Select(e => $"*{e}").ToArray() }]
        });
        if (files.Count == 0) return null;
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gymtrack-imports")).FullName;
        var local = Path.Combine(folder, $"{Guid.NewGuid():N}{Path.GetExtension(files[0].Name)}");
        await using (var source = await files[0].OpenReadAsync())
        await using (var target = File.Create(local))
            await source.CopyToAsync(target);
        return local;
    }

    /// <summary>
    /// Escolhe um arquivo e o entrega aberto para leitura, com o nome original (que aparece no registro de importações).
    /// Retorna nulo se a pessoa desistiu.
    /// </summary>
    public async Task<T?> ReadPickedAsync<T>(string title, string typeName, string[] extensions, Func<Stream, string, Task<T>> read)
        where T : class
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(typeName) { Patterns = extensions.Select(e => $"*{e}").ToArray() }]
        });
        if (files.Count == 0) return null;
        using var file = files[0];
        await using var stream = await file.OpenReadAsync();
        return await read(stream, file.Name);
    }

    /// <summary>Escolhe uma imagem do computador, já girada conforme a câmera e reduzida (1600 px no maior lado, por padrão).</summary>
    /// <param name="title">Título da janela (imagem do exercício, foto do perfil...).</param>
    /// <param name="maxSide">Maior lado da imagem, em pixels.</param>
    public async Task<(Stream Content, string Extension)?> PickImageAsync(string title = "Escolha a imagem do exercício", int maxSide = MaxImageSide)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Imagens") { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.webp", "*.bmp"] }]
        });
        if (files.Count == 0) return null;

        var original = new MemoryStream();
        await using (var source = await files[0].OpenReadAsync())
            await source.CopyToAsync(original);
        var extension = Path.GetExtension(files[0].Name).ToLowerInvariant();
        return await Task.Run(() => Normalize(original, extension, maxSide));
    }

    private static (Stream Content, string Extension) Normalize(MemoryStream original, string extension, int maxSide)
    {
        original.Position = 0;
        using var codec = SKCodec.Create(original)
                          ?? throw new InvalidOperationException("Não foi possível ler essa imagem. Escolha um arquivo JPG, PNG ou WebP.");
        using var decoded = SKBitmap.Decode(codec)
                            ?? throw new InvalidOperationException("Não foi possível ler essa imagem. Escolha um arquivo JPG, PNG ou WebP.");
        using var oriented = Orient(decoded, codec.EncodedOrigin);
        var scale = Math.Min(1.0, (double)maxSide / Math.Max(oriented.Width, oriented.Height));
        var keepAlpha = extension == ".png";
        if (scale >= 1.0 && codec.EncodedOrigin == SKEncodedOrigin.TopLeft && extension is ".jpg" or ".jpeg" or ".png")
        {
            original.Position = 0;
            return (original, extension == ".jpeg" ? ".jpg" : extension);
        }

        using var resized = scale < 1.0
            ? oriented.Resize(new SKImageInfo((int)Math.Round(oriented.Width * scale), (int)Math.Round(oriented.Height * scale)),
                new SKSamplingOptions(SKCubicResampler.Mitchell))
            : oriented.Copy();
        using var image = SKImage.FromBitmap(resized);
        using var data = image.Encode(keepAlpha ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, 88);
        original.Dispose();
        var output = new MemoryStream();
        data.SaveTo(output);
        output.Position = 0;
        return (output, keepAlpha ? ".png" : ".jpg");
    }

    /// <summary>Aplica a orientação gravada pela câmera (EXIF).</summary>
    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        var degrees = origin switch
        {
            SKEncodedOrigin.BottomRight or SKEncodedOrigin.BottomLeft => 180,
            SKEncodedOrigin.RightTop or SKEncodedOrigin.LeftTop => 90,
            SKEncodedOrigin.LeftBottom or SKEncodedOrigin.RightBottom => 270,
            _ => 0
        };
        if (degrees == 0) return source.Copy();
        var swap = degrees != 180;
        var result = new SKBitmap(swap ? source.Height : source.Width, swap ? source.Width : source.Height);
        using var canvas = new SKCanvas(result);
        canvas.Translate(result.Width / 2f, result.Height / 2f);
        canvas.RotateDegrees(degrees);
        canvas.Translate(-source.Width / 2f, -source.Height / 2f);
        canvas.DrawBitmap(source, 0, 0);
        return result;
    }
}
