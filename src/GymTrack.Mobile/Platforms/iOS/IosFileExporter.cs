using Foundation;
using GymTrack.Mobile.Services;

namespace GymTrack.Mobile.Platforms.iOS;

/// <summary>
/// Salva na pasta Documentos do app, exposta no app Arquivos (No meu iPhone › GymTrack) pelo Info.plist
/// (UIFileSharingEnabled + LSSupportsOpeningDocumentsInPlace). Não exige permissão.
/// </summary>
public sealed class IosFileExporter : IFileExporter
{
    public string SaveOptionLabel => "Salvar no app Arquivos (No meu iPhone › GymTrack)";

    public async Task<string> SaveAsync(string sourcePath, string fileName, string mimeType)
    {
        var documents = NSFileManager.DefaultManager.GetUrls(NSSearchPathDirectory.DocumentDirectory, NSSearchPathDomain.User)
                            .FirstOrDefault()?.Path
                        ?? throw new IOException("Pasta Documentos indisponível.");
        Directory.CreateDirectory(documents);

        var target = Path.Combine(documents, fileName);
        for (var copy = 2; File.Exists(target); copy++)
            target = Path.Combine(documents, $"{Path.GetFileNameWithoutExtension(fileName)} ({copy}){Path.GetExtension(fileName)}");

        await using (var input = File.OpenRead(sourcePath))
        await using (var output = File.Create(target))
            await input.CopyToAsync(output);

        return $"Arquivos › No meu iPhone › GymTrack › {Path.GetFileName(target)}";
    }
}
