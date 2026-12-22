using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Mobile.Views;

namespace GymTrack.Mobile.Services;

/// <summary>
/// Grava arquivos em uma pasta do aparelho acessível fora do app
/// (Android: Downloads/GymTrack; iOS: app Arquivos › No meu iPhone › GymTrack).
/// </summary>
public interface IFileExporter
{
    /// <summary>Texto da opção "salvar" mostrada ao usuário.</summary>
    string SaveOptionLabel { get; }

    /// <summary>Salva uma cópia do arquivo e devolve a localização legível para o usuário.</summary>
    Task<string> SaveAsync(string sourcePath, string fileName, string mimeType);
}

public sealed class ShareService
{
    public Task ShareFileAsync(string path, string title, string mimeType) =>
        Share.Default.RequestAsync(new ShareFileRequest { Title = title, File = new ShareFile(path, mimeType) });
}

/// <summary>Seleciona uma foto da galeria (seletor do sistema, sem permissão de armazenamento), já redimensionada.</summary>
public sealed class ImagePickerService
{
    /// <param name="title">Título do seletor (imagem do exercício, foto do perfil...).</param>
    /// <param name="maxSize">Maior lado da imagem, em pixels.</param>
    public async Task<(Stream Content, string Extension)?> PickAsync(string title = "Escolha a imagem do exercício", int maxSize = 1600)
    {
        var results = await MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions
        {
            Title = title,
            SelectionLimit = 1,
            MaximumWidth = maxSize,
            MaximumHeight = maxSize,
            CompressionQuality = 88,
            RotateImage = true
        });
        var file = results?.FirstOrDefault();
        if (file is null) return null;

        var memory = new MemoryStream();
        await using (var source = await file.OpenReadAsync())
            await source.CopyToAsync(memory);
        memory.Position = 0;
        var extension = Path.GetExtension(file.FileName);
        return (memory, string.IsNullOrWhiteSpace(extension) ? ".jpg" : extension);
    }
}

/// <summary>
/// Lembretes locais no sistema do aparelho (<see cref="ReminderScheduler"/>). Android: alarmes inexatos, sem a permissão de
/// alarme exato, que publicam a notificação na hora e são refeitos depois de religar o aparelho; iOS: notificações locais
/// agendadas pelo calendário. Implementações em Platforms/Android e Platforms/iOS.
/// </summary>
public interface IReminderPlatform
{
    /// <summary>As notificações do app estão permitidas (no Android, também o canal dos lembretes).</summary>
    Task<bool> AreAllowedAsync();

    /// <summary>Troca tudo o que está agendado por esta agenda; vazia, cancela todos os lembretes.</summary>
    Task ReplaceAsync(IReadOnlyList<PlannedReminder> plan);

    /// <summary>Abre as configurações de notificação do app no sistema.</summary>
    void OpenSettings();
}

public sealed class NotificationPermissionService
{
    public async Task<bool> EnsureAsync()
    {
#if IOS
        return await Platforms.iOS.IosNotifications.EnsureAuthorizedAsync();
#else
        if (!OperatingSystem.IsAndroidVersionAtLeast(33)) return true;
        var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
        if (status == PermissionStatus.Granted) return true;
        status = await Permissions.RequestAsync<Permissions.PostNotifications>();
        return status == PermissionStatus.Granted;
#endif
    }
}

/// <summary>Inicia/retoma treinos tratando o caso de já existir uma sessão em andamento.</summary>
public sealed class WorkoutLauncher(
    SessionService sessions,
    INavigationService navigation,
    IDialogService dialogs,
    NotificationPermissionService notifications,
    SettingsService settings)
{
    private const string Resume = "Retomar treino em andamento";
    private const string DiscardAndStart = "Descartar e iniciar novo";

    public Task StartTemplateAsync(Guid templateId) => StartAsync(() => sessions.StartFromTemplateAsync(templateId));

    public Task StartFreeAsync() => StartAsync(() => sessions.StartEmptyAsync());

    public Task OpenSessionAsync(Guid sessionId) =>
        navigation.GoToAsync(nameof(SessionPage), new Dictionary<string, object> { ["id"] = sessionId });

    private async Task StartAsync(Func<Task<Guid>> start)
    {
        if (settings.Current.NotificationsEnabled)
            await notifications.EnsureAsync();
        try
        {
            await OpenSessionAsync(await start());
        }
        catch (ActiveSessionExistsException ex)
        {
            var choice = await dialogs.ChooseAsync("Já existe um treino em andamento", [Resume, DiscardAndStart]);
            if (choice == Resume)
                await OpenSessionAsync(ex.SessionId);
            else if (choice == DiscardAndStart
                     && await dialogs.ConfirmAsync("Descartar treino?", "As séries registradas no treino em andamento serão perdidas.", "Descartar"))
            {
                await sessions.CancelAsync(ex.SessionId);
                await OpenSessionAsync(await start());
            }
        }
    }
}
