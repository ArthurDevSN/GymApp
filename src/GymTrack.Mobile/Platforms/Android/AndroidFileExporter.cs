using Android.Content;
using Android.Provider;
using GymTrack.Mobile.Services;
using AApplication = Android.App.Application;
using AEnvironment = Android.OS.Environment;

namespace GymTrack.Mobile.Platforms.Android;

/// <summary>Salva em Downloads/GymTrack via MediaStore (Android 10+, sem permissão de armazenamento).</summary>
public sealed class AndroidFileExporter : IFileExporter
{
    public string SaveOptionLabel => "Salvar em Downloads/GymTrack";

    public async Task<string> SaveAsync(string sourcePath, string fileName, string mimeType)
    {
        var resolver = AApplication.Context.ContentResolver ?? throw new IOException("ContentResolver indisponível.");
        var values = new ContentValues();
        values.Put(MediaStore.IMediaColumns.DisplayName, fileName);
        values.Put(MediaStore.IMediaColumns.MimeType, mimeType);
        values.Put(MediaStore.IMediaColumns.RelativePath, $"{AEnvironment.DirectoryDownloads}/GymTrack");
        values.Put(MediaStore.IMediaColumns.IsPending, 1);

        var uri = resolver.Insert(MediaStore.Downloads.ExternalContentUri, values)
                  ?? throw new IOException("Não foi possível criar o arquivo em Downloads.");
        try
        {
            await using (var output = resolver.OpenOutputStream(uri) ?? throw new IOException("Não foi possível gravar o arquivo."))
            await using (var input = File.OpenRead(sourcePath))
                await input.CopyToAsync(output);

            values.Clear();
            values.Put(MediaStore.IMediaColumns.IsPending, 0);
            resolver.Update(uri, values, null, null);
        }
        catch
        {
            resolver.Delete(uri, null, null);
            throw;
        }
        return $"Downloads/GymTrack/{fileName}";
    }
}
