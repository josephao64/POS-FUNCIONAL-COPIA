using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

/// <summary>
/// Decisión 06 · Situación de cada pedido según sus despachos y recepciones:
/// pendiente de despacho, en tránsito (pendiente de recepción), recibido y aceptado, y pendiente de conciliación.
/// Un pedido no queda «Atendido total» mientras tenga mercadería en tránsito o diferencias sin resolver.
/// </summary>
public sealed partial class BodegaCentralRepository
{
    /// <summary>Cantidades por producto (unidad de control de Bodega) de los traslados vigentes del pedido.</summary>
    internal sealed record SituacionProductoPedido(decimal Despachado, decimal EnTransito, decimal Recibido, decimal PorConciliar);

    internal async Task<Dictionary<string, Dictionary<string, SituacionProductoPedido>>> SituacionPedidosAsync(
        IReadOnlyCollection<string> pedidoIds, CancellationToken ct)
    {
        var resultado = new Dictionary<string, Dictionary<string, SituacionProductoPedido>>(StringComparer.Ordinal);
        if (pedidoIds.Count == 0) return resultado;
        var ids = pedidoIds.ToArray();
        var traslados = await db.TrasladosInventario.AsNoTracking()
            .Where(t => t.PedidoId != null && ids.Contains(t.PedidoId) && t.Estado != "Cancelado" && t.Estado != "Borrador")
            .Select(t => new { t.Id, PedidoId = t.PedidoId! })
            .ToListAsync(ct);
        if (traslados.Count == 0) return resultado;
        var trasladoIds = traslados.Select(t => t.Id).ToArray();
        var pedidoDe = traslados.ToDictionary(t => t.Id, t => t.PedidoId, StringComparer.Ordinal);

        var items = await db.TrasladosInventarioItems.AsNoTracking()
            .Where(i => trasladoIds.Contains(i.TrasladoId))
            .Select(i => new { i.TrasladoId, i.ProductoId, i.Cantidad })
            .ToListAsync(ct);
        var recepciones = await (from ri in db.RecepcionesTrasladoItems.AsNoTracking()
                                 join r in db.RecepcionesTraslado.AsNoTracking() on ri.RecepcionId equals r.Id
                                 where trasladoIds.Contains(r.TrasladoId)
                                 select new
                                 {
                                     r.TrasladoId, ri.ProductoId, ri.CantidadAceptada, ri.CantidadFaltante, ri.CantidadDanada,
                                     ri.CantidadSobrante, ri.FaltanteResolucion, ri.SobranteEstado
                                 }).ToListAsync(ct);

        foreach (var grupo in items.GroupBy(i => (i.TrasladoId, i.ProductoId)))
        {
            var despachado = grupo.Sum(x => x.Cantidad);
            var recs = recepciones.Where(r => r.TrasladoId == grupo.Key.TrasladoId && r.ProductoId == grupo.Key.ProductoId).ToList();
            var recibido = recs.Sum(r => r.CantidadAceptada);
            // Faltantes y dañados reportados ya no están en tránsito: son diferencias (resueltas o no).
            var reportado = recs.Sum(r => (r.FaltanteResolucion == "EntregaPosterior" ? 0m : r.CantidadFaltante) + r.CantidadDanada);
            var enTransito = Math.Max(0m, decimal.Round(despachado - recibido - reportado, 3, MidpointRounding.AwayFromZero));
            var porConciliar = recs.Where(r => r.FaltanteResolucion == "Pendiente").Sum(r => r.CantidadFaltante + r.CantidadDanada)
                + recs.Where(r => r.SobranteEstado == "Pendiente").Sum(r => r.CantidadSobrante);

            var pedidoId = pedidoDe[grupo.Key.TrasladoId];
            if (!resultado.TryGetValue(pedidoId, out var porProducto))
                resultado[pedidoId] = porProducto = new Dictionary<string, SituacionProductoPedido>(StringComparer.Ordinal);
            var previo = porProducto.GetValueOrDefault(grupo.Key.ProductoId) ?? new SituacionProductoPedido(0m, 0m, 0m, 0m);
            porProducto[grupo.Key.ProductoId] = new SituacionProductoPedido(
                previo.Despachado + despachado, previo.EnTransito + enTransito, previo.Recibido + recibido, previo.PorConciliar + porConciliar);
        }
        return resultado;
    }

    /// <summary>
    /// Recalcula el estado de un pedido considerando todos sus despachos, recepciones y diferencias.
    /// No altera pedidos rechazados, cancelados ni cerrados manualmente con motivo.
    /// </summary>
    internal async Task RecalcularEstadoPedidoAsync(string? pedidoId, ActorInventario actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(pedidoId)) return;
        await db.SaveChangesAsync(ct); // La situación se calcula sobre los cambios ya aplicados en esta transacción.
        var pedido = await db.PedidosInventario
            .FromSqlInterpolated($"SELECT * FROM inventario_pedidos WHERE id={pedidoId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (pedido is null || pedido.Estado is "Rechazado" or "Cancelado") return;
        if (pedido.Estado == "AtendidoTotal" && !string.IsNullOrWhiteSpace(pedido.MotivoCierre)) return;
        if (pedido.Estado is not ("Aprobado" or "Preparando" or "AtendidoParcial" or "PendienteConciliacion" or "AtendidoTotal")) return;

        var lineas = await db.PedidosInventarioItems.Where(i => i.PedidoId == pedido.Id).ToListAsync(ct);
        var despachoAlguno = lineas.Any(i => i.CantidadDespachada > 0m);
        var pendienteDespacho = lineas.Any(i => i.CantidadDespachada < (i.CantidadAprobada ?? i.CantidadSolicitada));
        var situacion = (await SituacionPedidosAsync([pedido.Id], ct)).GetValueOrDefault(pedido.Id);
        var enTransito = situacion?.Values.Sum(x => x.EnTransito) ?? 0m;
        var porConciliar = situacion?.Values.Sum(x => x.PorConciliar) ?? 0m;

        string nuevo;
        if (!despachoAlguno)
            nuevo = pedido.Estado is "Aprobado" or "Preparando" ? pedido.Estado : "Aprobado";
        else if (pendienteDespacho)
            nuevo = "AtendidoParcial";
        else if (enTransito > 0m || porConciliar > 0m)
            nuevo = "PendienteConciliacion";
        else
            nuevo = "AtendidoTotal";

        if (nuevo == pedido.Estado) return;
        var anterior = pedido.Estado;
        pedido.Estado = nuevo;
        pedido.ActualizadoAt = DateTime.UtcNow;
        AddAudit($"Actualizar pedido ({nuevo})", "InventarioPedido", pedido.Id, actor,
            $"Pedido {pedido.Folio}: {anterior} -> {nuevo} (recalculado por despachos y recepciones)",
            new { pedido.Id, pedido.Folio, anterior, nuevo, enTransito, porConciliar, pendienteDespacho }, "/inventario/traslados");
        await db.SaveChangesAsync(ct);
    }
}
