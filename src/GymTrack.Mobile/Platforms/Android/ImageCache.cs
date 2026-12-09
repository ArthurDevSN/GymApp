namespace GymTrack.Mobile.Platforms.Android;

/// <summary>
/// Cache de imagens do Glide, usado pelo MAUI no Android. Ele guarda as imagens pelo caminho do arquivo: um arquivo trocado
/// no mesmo caminho (ex.: placeholders de uma nova versão) continuaria aparecendo com a imagem antiga.
/// </summary>
internal static class ImageCache
{
    /// <summary>Descarta o cache em disco. Precisa rodar fora da thread de interface.</summary>
    public static void ClearDisk()
    {
        try
        {
            Bumptech.Glide.Glide.Get(global::Android.App.Application.Context).ClearDiskCache();
        }
        catch (Exception ex)
        {
            // Sem o cache limpo, as imagens antigas só continuam aparecendo; o app segue normalmente.
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }
}
