using GymTrack.Application.Abstractions;

namespace GymTrack.Mobile.Services;

/// <summary>
/// Identificador desta instalação do app, gerado no primeiro uso e guardado nas preferências do aparelho.
/// Não vai para o backup do GymTrack (allowBackup=false no Android): restaurar um backup em outro aparelho não
/// liga esse aparelho à plataforma de saúde do perfil; ali a integração precisa ser ligada de novo.
/// </summary>
public sealed class AppInstallation : IAppInstallation
{
    private const string Key = "installation_id";

    private readonly Lazy<string> _id = new(() =>
    {
        var id = Preferences.Default.Get(Key, "");
        if (string.IsNullOrWhiteSpace(id))
        {
            id = Guid.NewGuid().ToString("N");
            Preferences.Default.Set(Key, id);
        }
        return id;
    });

    public string InstallationId => _id.Value;
}
