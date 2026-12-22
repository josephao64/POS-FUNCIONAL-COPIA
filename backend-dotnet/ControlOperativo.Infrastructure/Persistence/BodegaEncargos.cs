using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

/// <summary>
/// Decisión 12 · Costeo por origen. La mercadería comprada por encargo entra a capas con el costo específico de su
/// compra y no al promedio ordinario. Se comparte entre el registro de compras y la Bodega Central.
/// </summary>
internal static class BodegaEncargos
{
    internal sealed record AsignacionActiva(string Id, long PedidoItemId, decimal Cantidad);

    /// <summary>Asignaciones activas de una compra y producto a líneas de pedidos abiertos, en orden de registro.</summary>
    internal static Task<List<AsignacionActiva>> AsignacionesActivasAsync(ControlOperativoDbContext db, string compraId, string productoId, CancellationToken ct) =>
        db.Database.SqlQuery<AsignacionActiva>($"""
            SELECT a.id AS "Id", a.pedido_item_id AS "PedidoItemId", a.cantidad AS "Cantidad"
            FROM inventario_bodega_compra_pedidos a
            JOIN inventario_pedido_items i ON i.id = a.pedido_item_id
            JOIN inventario_pedidos p ON p.id = i.pedido_id
            WHERE a.compra_id = {compraId} AND a.producto_id = {productoId} AND a.anulado_at IS NULL
              AND p.estado NOT IN ('Cancelado','Rechazado','AtendidoTotal')
            ORDER BY a.creado, a.id
            """).ToListAsync(ct);

    /// <summary>
    /// Ingreso físico de una compra de Bodega Central. Productos «Encargo»: todo entra a capas (primero a las asignaciones
    /// pendientes de cubrir y el resto como sobrante sin asignar). Productos «Ambas»: solo lo asignado a pedidos entra a
    /// capas. Productos «Inventario»: nada. Devuelve la cantidad que entra al inventario ordinario (promedio).
    /// Una entrada sin costo no forma capas: queda en el inventario ordinario como pendiente de valorización (D05).
    /// </summary>
    internal static async Task<decimal> IngresarCompraAsync(ControlOperativoDbContext db, InventarioBodegaExistencia stock,
        string compraId, string productoId, decimal cantidad, decimal costoUnitario, string actorUid, string referencia, DateTime now, CancellationToken ct)
    {
        if (cantidad <= 0m || costoUnitario <= 0m) return cantidad;
        var modalidad = await db.ProductosBodega.AsNoTracking().Where(x => x.ProductoId == productoId)
            .Select(x => x.Abastecimiento).FirstOrDefaultAsync(ct) ?? "Inventario";
        var esEncargo = string.Equals(modalidad, "Encargo", StringComparison.OrdinalIgnoreCase);
        var esAmbas = string.Equals(modalidad, "Ambas", StringComparison.OrdinalIgnoreCase);
        if (!esEncargo && !esAmbas) return cantidad;

        var restante = cantidad;
        foreach (var a in await AsignacionesActivasAsync(db, compraId, productoId, ct))
        {
            if (restante <= 0m) break;
            var capa = await CapaAsignacionAsync(db, a, compraId, productoId, costoUnitario, now, ct);
            var porCubrir = Cantidad3(a.Cantidad - capa.CantidadIngresada);
            if (porCubrir <= 0m) continue;
            var toma = Math.Min(porCubrir, restante);
            Ingresar(db, capa, toma, costoUnitario, "Entrada", referencia, actorUid, now);
            restante = Cantidad3(restante - toma);
        }
        if (esEncargo && restante > 0m)
        {
            var libre = db.CapasEncargo.Local.FirstOrDefault(c => c.CompraId == compraId && c.ProductoId == productoId && c.AsignacionId == null && c.PedidoItemId == null && c.CapaOrigenId == null)
                ?? await db.CapasEncargo.FirstOrDefaultAsync(c => c.CompraId == compraId && c.ProductoId == productoId && c.AsignacionId == null && c.PedidoItemId == null && c.CapaOrigenId == null, ct);
            if (libre is null)
            {
                libre = new InventarioBodegaEncargoCapa { CompraId = compraId, ProductoId = productoId, CostoUnitario = Costo6(costoUnitario), CreadoAt = now, ActualizadoAt = now };
                db.CapasEncargo.Add(libre);
                await db.SaveChangesAsync(ct);
            }
            Ingresar(db, libre, restante, costoUnitario, "Entrada", referencia, actorUid, now);
            restante = 0m;
        }
        var aCapas = Cantidad3(cantidad - restante);
        stock.CantidadEncargo = Cantidad3(stock.CantidadEncargo + aCapas);
        return restante;
    }

    internal static async Task<InventarioBodegaEncargoCapa> CapaAsignacionAsync(ControlOperativoDbContext db, AsignacionActiva a,
        string compraId, string productoId, decimal costoUnitario, DateTime now, CancellationToken ct)
    {
        var capa = db.CapasEncargo.Local.FirstOrDefault(c => c.AsignacionId == a.Id)
            ?? await db.CapasEncargo.FirstOrDefaultAsync(c => c.AsignacionId == a.Id, ct);
        if (capa is not null) return capa;
        capa = new InventarioBodegaEncargoCapa
        {
            CompraId = compraId, ProductoId = productoId, PedidoItemId = a.PedidoItemId, AsignacionId = a.Id,
            CostoUnitario = Costo6(costoUnitario), CreadoAt = now, ActualizadoAt = now
        };
        db.CapasEncargo.Add(capa);
        await db.SaveChangesAsync(ct);
        return capa;
    }

    /// <summary>Suma cantidad a una capa; si ya tenía saldo, su costo queda ponderado (mismo origen de compra).</summary>
    internal static void Ingresar(ControlOperativoDbContext db, InventarioBodegaEncargoCapa capa, decimal cantidad, decimal costoUnitario,
        string tipo, string referencia, string actorUid, DateTime now, string? trasladoId = null, string motivo = "", long? pedidoItemDestino = null, string? operacionId = null)
    {
        if (cantidad <= 0m) return;
        capa.CostoUnitario = capa.Cantidad <= 0m ? Costo6(costoUnitario)
            : Costo6((capa.Cantidad * capa.CostoUnitario + cantidad * costoUnitario) / (capa.Cantidad + cantidad));
        capa.Cantidad = Cantidad3(capa.Cantidad + cantidad);
        if (tipo is "Entrada" or "Reclasificacion" or "Reasignacion") capa.CantidadIngresada = Cantidad3(capa.CantidadIngresada + cantidad);
        capa.ActualizadoAt = now;
        Registrar(db, capa, tipo, cantidad, costoUnitario, referencia, actorUid, now, trasladoId, motivo, pedidoItemDestino, operacionId);
    }

    internal static void Retirar(ControlOperativoDbContext db, InventarioBodegaEncargoCapa capa, decimal cantidad,
        string tipo, string referencia, string actorUid, DateTime now, string? trasladoId = null, string motivo = "", long? pedidoItemDestino = null, string? operacionId = null)
    {
        if (cantidad <= 0m) return;
        if (cantidad > capa.Cantidad) throw new InvalidOperationException($"La capa de encargo solo tiene {capa.Cantidad:0.###} disponibles.");
        capa.Cantidad = Cantidad3(capa.Cantidad - cantidad);
        capa.ActualizadoAt = now;
        Registrar(db, capa, tipo, -cantidad, capa.CostoUnitario, referencia, actorUid, now, trasladoId, motivo, pedidoItemDestino, operacionId);
    }

    private static void Registrar(ControlOperativoDbContext db, InventarioBodegaEncargoCapa capa, string tipo, decimal cantidad, decimal costo,
        string referencia, string actorUid, DateTime now, string? trasladoId, string motivo, long? pedidoItemDestino, string? operacionId) =>
        db.MovimientosEncargo.Add(new InventarioBodegaEncargoMovimiento
        {
            CapaId = capa.Id, Tipo = tipo, Cantidad = cantidad, CostoUnitario = Costo6(costo), Referencia = referencia,
            TrasladoId = trasladoId, PedidoItemDestinoId = pedidoItemDestino, OperacionId = operacionId,
            Motivo = motivo, ActorUid = actorUid, CreadoAt = now
        });

    /// <summary>
    /// Anulación de compra: retira de las capas exactamente lo que la compra les incorporó. Si alguna parte ya se
    /// despachó, reasignó o resolvió, la anulación se bloquea. Devuelve cantidad y valor retirados de capas.
    /// </summary>
    internal static async Task<(decimal Cantidad, decimal Valor)> RetirarPorAnulacionCompraAsync(ControlOperativoDbContext db,
        InventarioBodegaExistencia stock, string compraId, string productoId, string producto, string actorUid, string motivo, DateTime now, CancellationToken ct)
    {
        var capas = await db.CapasEncargo.Where(c => c.CompraId == compraId && c.ProductoId == productoId).ToListAsync(ct);
        if (capas.Count == 0) return (0m, 0m);
        if (capas.Any(c => c.Cantidad != c.CantidadIngresada || c.CapaOrigenId != null))
            throw new InvalidOperationException($"No se puede anular la compra: la mercadería de encargo de «{producto}» ya fue despachada, reasignada o resuelta.");
        var cantidad = capas.Sum(c => c.Cantidad);
        var valor = capas.Sum(c => c.Cantidad * c.CostoUnitario);
        foreach (var capa in capas) Retirar(db, capa, capa.Cantidad, "AnulacionCompra", compraId, actorUid, now, motivo: motivo);
        stock.CantidadEncargo = Cantidad3(Math.Max(0m, stock.CantidadEncargo - cantidad));
        return (Cantidad3(cantidad), valor);
    }

    internal static decimal Cantidad3(decimal v) => decimal.Round(v, 3, MidpointRounding.AwayFromZero);
    internal static decimal Costo6(decimal v) => decimal.Round(v, 6, MidpointRounding.AwayFromZero);
}
