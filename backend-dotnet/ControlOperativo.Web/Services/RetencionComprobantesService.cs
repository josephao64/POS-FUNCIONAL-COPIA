using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Services;

public sealed class RetencionComprobantesService(IServiceScopeFactory scopeFactory, ILogger<RetencionComprobantesService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var liquidaciones = scope.ServiceProvider.GetRequiredService<GestionarLiquidaciones>();
                var deleted = await liquidaciones.AplicarRetencionComprobantesAsync(stoppingToken);
                if (deleted > 0) logger.LogInformation("Retención: se eliminaron {Count} comprobantes vencidos.", deleted);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Falló la limpieza de comprobantes vencidos."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
