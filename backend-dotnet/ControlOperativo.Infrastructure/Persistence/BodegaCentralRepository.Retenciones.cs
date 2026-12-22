using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class BodegaCentralRepository
{
    private const string ConsultaRetenciones = """
        SELECT r.operacion AS "Operacion", r.producto_id AS "ProductoId", p.nombre AS "Nombre", b.unidad_base AS "Unidad",
            r.clase AS "Clase", r.cantidad AS "Cantidad", r.pendiente AS "Pendiente", r.costo AS "Costo",
            r.motivo AS "Motivo", r.lote_id AS "LoteId", r.usuario AS "Usuario", r.creado AS "Creado",
            r.sin_costo_pendiente AS "SinCostoPendiente"
        FROM inventario_bodega_retenciones r JOIN productos p ON p.id=r.producto_id
        JOIN inventario_bodega_productos b ON b.producto_id=r.producto_id
        """;

    public async Task<NoDisponibleCentral> RetencionesAsync(ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor,"consultar mercadería no disponible");
        var filas = await db.Database.SqlQueryRaw<RetencionCentral>(ConsultaRetenciones + " ORDER BY r.pendiente>0 DESC,r.creado DESC").ToListAsync(ct);
        var historial = await db.Database.SqlQueryRaw<ResolucionCentral>("""
            SELECT operacion AS "Operacion", destino AS "Destino", cantidad AS "Cantidad", motivo AS "Motivo",
                usuario AS "Usuario", creado AS "Creado" FROM inventario_bodega_resoluciones ORDER BY creado DESC
            """).ToListAsync(ct);
        return new(filas,historial);
    }

    public async Task ResolverRetencionAsync(Guid id, string operacion, decimal cantidad, string destino, string motivo, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirSuperadmin(actor,"resolver mercadería retenida");
        if (id == Guid.Empty || destino is not ("Reincorporar" or "Proveedor" or "Perdida" or "Descarte")
            || string.IsNullOrWhiteSpace(motivo) || motivo.Length > 300 || cantidad <= 0m || decimal.Round(cantidad,3) != cantidad)
            throw new InvalidOperationException("Revisa el destino, la cantidad y el motivo.");
        var clave = id.ToString("D");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = (await db.Database.SqlQueryRaw<RetencionCentral>(ConsultaRetenciones + " WHERE r.operacion={0} FOR UPDATE OF r",operacion)
            .ToListAsync(ct)).SingleOrDefault() ?? throw new InvalidOperationException("Retención desconocida.");
        if (await db.Database.SqlQuery<bool>($"SELECT EXISTS(SELECT 1 FROM inventario_bodega_resoluciones WHERE id={clave}) AS \"Value\"").SingleAsync(ct))
            throw new InvalidOperationException("Esta resolución ya fue registrada.");
        var cfg = await db.ProductosBodega.AsNoTracking().SingleAsync(x => x.ProductoId == r.ProductoId,ct);
        if (cantidad > r.Pendiente || (!cfg.Fraccionable && cantidad % 1 != 0))
            throw new InvalidOperationException("Revisa el saldo y la unidad de control.");
        // La parte que salió sin costo se resuelve primero; al reincorporarse vuelve como pendiente de valorización.
        var sinCosto = Math.Min(cantidad, r.SinCostoPendiente);
        var valorizada = cantidad - sinCosto;
        // La salida ya se registró al separar el producto. Solo una recuperación aumenta el saldo disponible.
        if (destino == "Reincorporar")
        {
            if (r.Clase != "Danado" || !cfg.Habilitado || (valorizada > 0m && r.Costo <= 0))
                throw new InvalidOperationException("Solo se recuperan productos aptos y habilitados.");
            var stock = await db.ExistenciasBodega.FromSqlInterpolated($"SELECT * FROM inventario_bodega_existencias WHERE producto_id={r.ProductoId} FOR UPDATE").SingleOrDefaultAsync(ct);
            // Una entrega directa dañada puede ser el primer movimiento físico en Central.
            if (stock == null)
                db.ExistenciasBodega.Add(stock = new InventarioBodegaExistencia { ProductoId = r.ProductoId });
            var ahora = DateTime.UtcNow;
            if (r.LoteId.HasValue)
            {
                var lote = await db.LotesBodega.FromSqlInterpolated($"SELECT * FROM inventario_bodega_lotes WHERE id={r.LoteId.Value} FOR UPDATE").SingleAsync(ct);
                ReglasBodegaCentral.ValidarLoteParaDespacho(lote.FechaVencimiento,FechaOperativa.Hoy,lote.CodigoLote);
                if (lote.ProductoId != r.ProductoId || lote.CantidadDisponible + cantidad > lote.CantidadInicial)
                    throw new InvalidOperationException("Revisa el saldo del lote.");
                lote.CantidadDisponible += cantidad;
                lote.UpdatedAt = ahora;
            }
            var antes = stock.Cantidad;
            if (valorizada > 0m) ReglasBodegaCentral.AplicarEntradaCentral(stock,antes,valorizada,r.Costo);
            if (sinCosto > 0m) ReglasBodegaCentral.AplicarEntradaCentral(stock,antes + valorizada,sinCosto,null,pendiente: true);
            stock.Cantidad = ReglasTrasladoInventario.Acreditar(antes,cantidad);
            stock.UpdatedAt = ahora;
            db.MovimientosBodega.Add(new InventarioBodegaMovimiento {
                ProductoId=r.ProductoId, Cantidad=cantidad, Tipo="Ajuste", Referencia=$"RECUPERACION:{operacion}",
                Observacion=motivo, ActorUid=actor.Uid, CreatedAt=ahora, ExistenciaAnterior=antes,
                ExistenciaPosterior=stock.Cantidad, CostoUnitario=valorizada > 0m ? r.Costo : 0m, CantidadSinCosto=sinCosto });
        }
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE inventario_bodega_retenciones SET pendiente=pendiente-{cantidad}, sin_costo_pendiente=sin_costo_pendiente-{sinCosto} WHERE operacion={operacion}",ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO inventario_bodega_resoluciones(id,operacion,destino,cantidad,motivo,usuario)
            VALUES({clave},{operacion},{destino},{cantidad},{motivo},{actor.Uid})
            """,ct);
        AddAudit("Resolver mercadería retenida","InventarioRetencionCentral",operacion,actor,
            $"{r.Nombre} · {cantidad} {r.Unidad} · {destino} · {motivo}", new { clave,r.ProductoId,r.Costo,cantidad,sinCosto,destino,motivo },"/inventario/traslados/retenidos");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
