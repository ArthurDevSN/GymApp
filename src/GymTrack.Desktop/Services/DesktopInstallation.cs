using GymTrack.Application.Abstractions;

namespace GymTrack.Desktop.Services;

/// <summary>
/// Identificador desta instalação do app para computador, gerado no primeiro uso e guardado na pasta de dados, fora
/// do banco (não vai para o backup). O computador não lê plataformas de saúde: o identificador só o distingue dos
/// aparelhos em que um perfil foi ligado a uma delas (a ligação vem junto quando um backup do celular é restaurado).
/// </summary>
public sealed class DesktopInstallation : IAppInstallation
{
    private const string FileName = "installation-id";

    private readonly Lazy<string> _id = new(Load);

    public string InstallationId => _id.Value;

    private static string Load()
    {
        var path = Path.Combine(DesktopPaths.DataDirectory, FileName);
        try
        {
            if (File.Exists(path) && File.ReadAllText(path).Trim() is var saved && Guid.TryParseExact(saved, "N", out _))
                return saved;
        }
        catch (IOException) { /* ilegível: gera outro abaixo */ }
        catch (UnauthorizedAccessException) { }

        var id = Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(DesktopPaths.DataDirectory);
            File.WriteAllText(path, id);
        }
        catch (IOException) { /* sem gravar, o identificador vale só nesta execução */ }
        catch (UnauthorizedAccessException) { }
        return id;
    }
}
