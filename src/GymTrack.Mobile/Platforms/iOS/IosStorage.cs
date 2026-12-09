using Foundation;

namespace GymTrack.Mobile.Platforms.iOS;

/// <summary>Pasta de dados do app no iOS.</summary>
public static class IosStorage
{
    /// <summary>
    /// Banco, imagens e backups internos ficam em Library/GymTrack (invisível no app Arquivos), marcada para não ir
    /// ao backup do iCloud — o mesmo comportamento do Android (allowBackup=false): os dados só saem do aparelho
    /// por uma exportação feita pelo usuário.
    /// </summary>
    public static string PrepareDataDirectory(string libraryDirectory)
    {
        var path = Path.Combine(libraryDirectory, "GymTrack");
        Directory.CreateDirectory(path);
        NSUrl.FromFilename(path).SetResource(NSUrl.IsExcludedFromBackupKey, NSNumber.FromBoolean(true), out _);
        return path;
    }
}
