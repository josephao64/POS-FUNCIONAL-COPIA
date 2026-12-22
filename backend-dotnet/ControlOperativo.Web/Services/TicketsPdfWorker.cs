using System.Text;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;

namespace ControlOperativo.Web.Services;

public sealed class TicketsPdfWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<TicketsPdfWorker> logger)
    : BackgroundService
{
    private const string Queue = "sistemi.pos.ticket-pdf.v1";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var factory = new ConnectionFactory
        {
            HostName = config["TicketsPdf:RabbitHost"]!,
            UserName = config["TicketsPdf:RabbitUser"] ?? "sistemi",
            Password = config["TicketsPdf:RabbitPassword"] ?? "",
            AutomaticRecoveryEnabled = false
        };

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var connection = await factory.CreateConnectionAsync(ct);
                await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true), ct);
                await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false,
                    cancellationToken: ct);

                while (!ct.IsCancellationRequested)
                {
                    await PublicarPendientesAsync(channel, ct);
                    var message = await channel.BasicGetAsync(Queue, autoAck: false, ct);
                    if (message is null)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(750), ct);
                        continue;
                    }
                    try
                    {
                        await GenerarAsync(Encoding.UTF8.GetString(message.Body.Span), ct);
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        logger.LogWarning(ex, "Falló un ticket PDF. PostgreSQL conserva el trabajo para reintentar.");
                        await channel.BasicNackAsync(message.DeliveryTag, multiple: false, requeue: false, ct);
                        continue;
                    }
                    await channel.BasicAckAsync(message.DeliveryTag, multiple: false, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "El consumidor de tickets PDF se reconectará.");
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }

    private async Task PublicarPendientesAsync(IChannel channel, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ControlOperativoDbContext>();
        var jobs = db.Set<TicketPdf>();
        var now = DateTime.UtcNow;
        var ids = await jobs.AsNoTracking().Where(x => x.Pdf == null && x.SiguienteIntento <= now)
            .OrderBy(x => x.SiguienteIntento).ThenBy(x => x.VentaId).Select(x => x.VentaId).Take(12).ToListAsync(ct);
        foreach (var id in ids)
        {
            await channel.BasicPublishAsync("", Queue, mandatory: true, new BasicProperties
            {
                Persistent = true,
                ContentType = "text/plain",
                MessageId = id
            }, Encoding.UTF8.GetBytes(id), ct);
            var next = DateTime.UtcNow.AddMinutes(1);
            await jobs.Where(x => x.VentaId == id && x.Pdf == null)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.SiguienteIntento, next), ct);
        }
    }

    private async Task GenerarAsync(string id, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ControlOperativoDbContext>();
        var pending = db.Set<TicketPdf>().Where(x => x.VentaId == id && x.Pdf == null);
        if (!await pending.AnyAsync(ct)) return;
        var ventas = scope.ServiceProvider.GetRequiredService<ICocinaConfiguracionRepository>();
        var ticket = await ventas.ObtenerVentaParaImpresionAsync(id, null, ct)
            ?? throw new InvalidOperationException("La venta del ticket no está disponible.");
        var pdf = RenderTicketPdf.Crear(ticket);
        await pending.ExecuteUpdateAsync(update => update.SetProperty(x => x.Pdf, pdf), ct);
    }
}
