using System.Diagnostics;
using CommunityToolkit.Mvvm.Messaging;
using GymTrack.Application.Services;
using GymTrack.Mobile.ViewModels;

namespace GymTrack.Mobile.Services;

/// <summary>
/// Atualização automática da integração de saúde: ao entrar num perfil e ao voltar ao app. Roda em segundo plano,
/// sem bloquear a interface; o resultado (inclusive falhas de leitura) fica no registro de importações.
/// O serviço só lê quando o perfil ativo está ligado neste aparelho e respeita o intervalo mínimo entre leituras.
/// </summary>
public sealed class HealthFlow(HealthSyncService health)
{
    private int _running;

    /// <summary>Os dados de atividade mudaram (disparado na thread da interface): telas abertas recarregam.</summary>
    public event EventHandler? DataChanged;

    public void RefreshInBackground()
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                if (await health.RefreshAsync(force: false) is { HasChanges: true })
                    NotifyChanged();
            }
            catch (Exception ex)
            {
                // Falha fora da leitura (banco, perfil trocado no meio): a próxima abertura tenta de novo.
                Debug.WriteLine(ex);
            }
            finally
            {
                Interlocked.Exchange(ref _running, 0);
            }
        });
    }

    public void NotifyChanged() => MainThread.BeginInvokeOnMainThread(() =>
    {
        DataChanged?.Invoke(this, EventArgs.Empty);
        WeakReferenceMessenger.Default.Send(new ActivityDataChangedMessage());
    });
}
