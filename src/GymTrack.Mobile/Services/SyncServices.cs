using System.Diagnostics;
using CommunityToolkit.Mvvm.Messaging;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Services;
using GymTrack.Application.Sync;
using GymTrack.Domain.Sync;

namespace GymTrack.Mobile.Services;

/// <summary>
/// Cofre do sistema para a chave e o token da sincronização: no Android, o armazenamento cifrado com o Keystore (fora do
/// backup do sistema, allowBackup=false); no iOS, o Keychain, só deste aparelho (não vai para backups nem para outro
/// iPhone). Nunca vai para o banco, o backup do GymTrack nem registros. Uma leitura que o sistema não consegue abrir (a
/// chave do Keystore se perdeu) conta como ausente: a tela pede para desligar e entrar de novo com a chave.
/// </summary>
public sealed class SecureStore : ISecureStore
{
    public async Task<string?> GetAsync(string key)
    {
        try
        {
            return await SecureStorage.Default.GetAsync(key);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Cofre do aparelho: {ex.GetType().Name}");
            return null;
        }
    }

    public Task SetAsync(string key, string value) =>
#if IOS
        SecureStorage.Default.SetAsync(key, value, Security.SecAccessible.AfterFirstUnlockThisDeviceOnly);
#else
        SecureStorage.Default.SetAsync(key, value);
#endif

    public Task RemoveAsync(string key)
    {
        SecureStorage.Default.Remove(key);
        return Task.CompletedTask;
    }
}

/// <summary>Dados recebidos pela sincronização foram gravados: telas de consulta abertas recarregam.</summary>
public sealed record SyncDataChangedMessage;

/// <summary>
/// Gatilhos da sincronização no celular (docs/sincronizacao.md, seção 12): ao entrar num perfil e ao voltar ao app (no
/// máximo a cada 30 minutos), ao terminar um treino e no botão "Sincronizar agora". Ao sair do app, só carimba as
/// alterações feitas, sem rede. Nada roda com o app fechado. Quando chegam dados, as preferências e o perfil são relidos,
/// as telas de consulta abertas recarregam e a agenda dos lembretes é refeita.
/// </summary>
public sealed class SyncFlow(SyncService sync, ProfileSession session, SettingsService settings, ReminderScheduler reminders)
{
    /// <summary>Uma sincronização terminou (em qualquer thread): a tela da sincronização relê o estado.</summary>
    public event EventHandler? Finished;

    public bool IsAvailable => sync.IsAvailable;

    /// <summary>Sincronização automática, em segundo plano (pula se não está na hora ou se outra está em andamento).</summary>
    public void SyncInBackground(SyncTrigger trigger)
    {
        if (!sync.IsAvailable) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await RunAsync(trigger, null, CancellationToken.None);
            }
            catch (Exception ex)
            {
                // Falha fora do motor (perfil trocado no meio, banco): a próxima abertura tenta de novo.
                Debug.WriteLine($"Sincronização: {ex.GetType().Name}");
            }
        });
    }

    /// <summary>Ao sair do app: carimba as alterações feitas desde a última vez (sem rede).</summary>
    public void DetectInBackground()
    {
        if (!sync.IsAvailable) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await sync.DetectLocalChangesAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Sincronização (saída do app): {ex.GetType().Name}");
            }
        });
    }

    /// <summary>Botão "Sincronizar agora" e a primeira sincronização depois de ligar: espera a que estiver em andamento.</summary>
    public Task<SyncRunResult?> SyncNowAsync(IProgress<SyncProgress>? progress, CancellationToken ct = default) =>
        RunAsync(SyncTrigger.Manual, progress, ct);

    private async Task<SyncRunResult?> RunAsync(SyncTrigger trigger, IProgress<SyncProgress>? progress, CancellationToken ct)
    {
        var profileId = session.ProfileId;
        var result = await sync.SyncNowAsync(trigger, progress, ct);
        if (result is null) return null;
        if (result.Error is { } error) Debug.WriteLine(error);
        if (result.DataChanged)
        {
            // A agenda vale para todos os perfis; o resto, só se o perfil sincronizado continua o ativo.
            reminders.RequestRefresh();
            if (session.ProfileId == profileId)
            {
                if (result.SettingsChanged) await settings.ReloadAsync(ct);
                if (result.ProfileChanged) await session.RefreshAsync(ct);
                MainThread.BeginInvokeOnMainThread(() => WeakReferenceMessenger.Default.Send(new SyncDataChangedMessage()));
            }
        }
        Finished?.Invoke(this, EventArgs.Empty);
        return result;
    }
}

/// <summary>
/// Copia a chave da conta. No Android, marca o conteúdo como sensível: o sistema não mostra a chave na prévia da área de
/// transferência (Android 13 ou mais novo).
/// </summary>
public static class KeyClipboard
{
    public static async Task CopyAsync(string text)
    {
#if ANDROID
        if (await MainThread.InvokeOnMainThreadAsync(() => TrySetAndroid(text))) return;
#endif
        await Clipboard.Default.SetTextAsync(text);
    }

#if ANDROID
    private static bool TrySetAndroid(string text)
    {
        if (Platform.AppContext.GetSystemService(Android.Content.Context.ClipboardService) is not Android.Content.ClipboardManager manager)
            return false;
        if (Android.Content.ClipData.NewPlainText("Chave da conta do GymTrack", text) is not { } clip) return false;
        if (clip.Description is { } description)
        {
            var extras = new Android.OS.PersistableBundle();
            // ClipDescription.EXTRA_IS_SENSITIVE (API 33); versões anteriores ignoram.
            extras.PutBoolean("android.content.extra.IS_SENSITIVE", true);
            description.Extras = extras;
        }
        manager.PrimaryClip = clip;
        return true;
    }
#endif
}
