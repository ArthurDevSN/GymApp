using System.Diagnostics;
using System.Globalization;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Enums;
using GymTrack.Mobile.Views;

namespace GymTrack.Mobile.Services;

/// <summary>
/// Entrega ao sistema a agenda dos lembretes de todos os perfis (<see cref="ReminderService.BuildPlanAsync"/>). Começa ao
/// entrar num perfil (o banco já está aberto) e é refeita ao voltar para o app, ao sair dele e ao mudar os lembretes;
/// pedidos seguidos viram uma execução só. Sem permissão de notificações, nada fica agendado.
/// </summary>
public sealed class ReminderScheduler(ReminderService reminders, IReminderPlatform platform)
{
    private volatile bool _started;
    private int _state; // 0: parado; 1: em execução; 2: em execução com outro pedido esperando

    /// <summary>Ao entrar num perfil: a partir daqui, voltar ao app e sair dele também refazem a agenda.</summary>
    public void Start()
    {
        _started = true;
        RequestRefresh();
    }

    public void RequestRefresh()
    {
        if (!_started) return;
        while (true)
        {
            var state = Volatile.Read(ref _state);
            if (state == 2) return;
            if (Interlocked.CompareExchange(ref _state, state + 1, state) != state) continue;
            if (state == 0) _ = Task.Run(RunAsync);
            return;
        }
    }

    private async Task RunAsync()
    {
        do
        {
            try
            {
                var plan = await reminders.BuildPlanAsync();
                if (plan.Count > 0 && !await platform.AreAllowedAsync()) plan = [];
                await platform.ReplaceAsync(plan);
            }
            catch (Exception ex)
            {
                // Banco em restauração ou perfil trocado no meio: o próximo pedido refaz a agenda.
                Debug.WriteLine(ex);
            }
        }
        while (Interlocked.Decrement(ref _state) > 0);
    }
}

/// <summary>
/// Toque num aviso: abre a tela do assunto (água, diário, peso ou relatório da semana) quando o perfil do aviso é o
/// perfil aberto. Com o app fechado ou outro perfil aberto, espera a entrada no perfil (PIN incluído) por alguns minutos.
/// O lembrete de treino só abre o app: o Início já mostra o treino do dia.
/// </summary>
public sealed class ReminderNavigator(ProfileSession session, INavigationService navigation)
{
    private static readonly TimeSpan Expiry = TimeSpan.FromMinutes(10);
    private static (ReminderLink Link, DateTime ReceivedAt)? _pending;

    /// <summary>Chamado pela plataforma, na thread principal, quando a pessoa toca no aviso.</summary>
    public static void Receive(ReminderLink link)
    {
        _pending = (link, DateTime.UtcNow);
        if (Shell.Current is AppShell && IPlatformApplication.Current?.Services.GetService<ReminderNavigator>() is { } navigator)
            _ = navigator.OpenPendingAsync();
    }

    /// <summary>Chamado quando o AppShell de um perfil termina de carregar e a cada toque com ele aberto.</summary>
    public async Task OpenPendingAsync()
    {
        if (_pending is not { } pending) return;
        if (DateTime.UtcNow - pending.ReceivedAt > Expiry)
        {
            _pending = null;
            return;
        }
        if (session.ProfileId != pending.Link.ProfileId) return;
        _pending = null;
        try
        {
            await MainThread.InvokeOnMainThreadAsync(() => OpenAsync(pending.Link));
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    private Task OpenAsync(ReminderLink link)
    {
        var date = link.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return link.Kind switch
        {
            ReminderKind.Water => navigation.GoToAsync(nameof(HydrationPage), new Dictionary<string, object> { ["date"] = date }),
            ReminderKind.Meal => navigation.GoToAsync(nameof(FoodDiaryPage), new Dictionary<string, object> { ["date"] = date }),
            ReminderKind.Weight => navigation.GoToAsync(nameof(WeightEntryPage)),
            ReminderKind.WeeklySummary => navigation.GoToAsync(nameof(ReportsPage), new Dictionary<string, object> { ["period"] = "week", ["date"] = date }),
            _ => Task.CompletedTask
        };
    }
}
