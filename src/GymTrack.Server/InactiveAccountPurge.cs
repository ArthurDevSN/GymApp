using Microsoft.Extensions.Options;

namespace GymTrack.Server;

/// <summary>
/// Exclui as contas sem nenhum acesso no prazo configurado (padrão: 1 ano), com os aparelhos e os documentos. Roda um
/// minuto depois de o servidor subir (a hospedagem gratuita desliga o servidor parado) e depois uma vez por dia.
/// </summary>
internal sealed class InactiveAccountPurge(
    IServiceScopeFactory scopes,
    IOptions<SyncServerOptions> options,
    TimeProvider time,
    ILogger<InactiveAccountPurge> log) : BackgroundService
{
    private static readonly TimeSpan FirstRun = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.PurgeEnabled || o.InactiveAccountDays <= 0) return;
        try
        {
            await Task.Delay(FirstRun, time, stoppingToken);
            using var timer = new PeriodicTimer(Interval, time);
            do
            {
                await RunOnceAsync(stoppingToken);
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // servidor desligando
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var removed = await scope.ServiceProvider.GetRequiredService<AccountService>().PurgeInactiveAsync(ct);
            if (removed > 0) log.LogInformation("Contas inativas excluídas: {Count}.", removed);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Falha ao excluir as contas inativas; nova tentativa no próximo dia.");
        }
    }
}
