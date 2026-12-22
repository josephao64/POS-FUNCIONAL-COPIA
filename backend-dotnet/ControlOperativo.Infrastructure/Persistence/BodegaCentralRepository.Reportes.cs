using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

/// <summary>
/// Reportes de Bodega Central sobre las operaciones reales: compras, distribución a sucursales,
/// devoluciones y pérdidas. Respeta los filtros de sucursal, producto y fechas del módulo de reportes.
/// </summary>
public sealed partial class BodegaCentralRepository
{
    private async Task<ReportesBodegaAdicionales> ReportesAdicionalesAsync(FiltroReportesBodega filtro, CancellationToken ct)
    {
        var bodega = UbicacionInventario.BodegaCentralId;
        DateTime? desde = filtro.Desde.HasValue
            ? DateTime.SpecifyKind(filtro.Desde.Value.ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc) : null;
        DateTime? hasta = filtro.Hasta.HasValue
            ? DateTime.SpecifyKind(filtro.Hasta.Value.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc) : null;
        var producto = string.IsNullOrWhiteSpace(filtro.Producto) ? null : $"%{filtro.Producto.Trim()}%";
        var sucursal = string.IsNullOrWhiteSpace(filtro.SucursalId) || filtro.SucursalId == "all" ? null : filtro.SucursalId.Trim();

        var porProveedor = await db.Database.SqlQuery<CompraAgrupadaFila>($"""
            SELECT COALESCE(NULLIF(c.proveedor_nombre,''),'Sin proveedor') AS "Nombre", COUNT(DISTINCT c.id)::int AS "Compras",
                   COALESCE(SUM(i.cantidad),0) AS "Cantidad", COALESCE(SUM(i.subtotal),0) AS "Total"
            FROM compras c JOIN compra_items i ON i.compra_id=c.id
            LEFT JOIN productos p ON p.id=i.producto_id
            WHERE c.sucursal_id={bodega} AND c.estado='Activa'
              AND ({filtro.Desde}::date IS NULL OR c.fecha >= {filtro.Desde}::date)
              AND ({filtro.Hasta}::date IS NULL OR c.fecha <= {filtro.Hasta}::date)
              AND ({producto}::text IS NULL OR p.nombre ILIKE {producto}::text OR i.producto ILIKE {producto}::text)
            GROUP BY 1 ORDER BY "Total" DESC LIMIT 100
            """).ToListAsync(ct);

        var porProducto = await db.Database.SqlQuery<CompraAgrupadaFila>($"""
            SELECT COALESCE(p.nombre, i.producto) AS "Nombre", COUNT(DISTINCT c.id)::int AS "Compras",
                   COALESCE(SUM(i.cantidad),0) AS "Cantidad", COALESCE(SUM(i.subtotal),0) AS "Total"
            FROM compras c JOIN compra_items i ON i.compra_id=c.id
            LEFT JOIN productos p ON p.id=i.producto_id
            WHERE c.sucursal_id={bodega} AND c.estado='Activa'
              AND ({filtro.Desde}::date IS NULL OR c.fecha >= {filtro.Desde}::date)
              AND ({filtro.Hasta}::date IS NULL OR c.fecha <= {filtro.Hasta}::date)
              AND ({producto}::text IS NULL OR p.nombre ILIKE {producto}::text OR i.producto ILIKE {producto}::text)
            GROUP BY 1 ORDER BY "Total" DESC LIMIT 150
            """).ToListAsync(ct);

        // Distribución: lo despachado por Bodega Central a cada sucursal, en la unidad de control de Bodega.
        var distribucion = await db.Database.SqlQuery<DistribucionSucursalFila>($"""
            SELECT COALESCE(s.nombre, t.destino_sucursal_id) AS "Sucursal", p.nombre AS "Producto",
                   COALESCE(NULLIF(bp.unidad_base,''), p.unidad) AS "Unidad", COUNT(DISTINCT t.id)::int AS "Despachos",
                   COALESCE(SUM(i.cantidad),0) AS "Cantidad", COALESCE(SUM(i.cantidad * i.costo_unitario),0) AS "Valor"
            FROM inventario_traslados t
            JOIN inventario_traslado_items i ON i.traslado_id=t.id
            JOIN productos p ON p.id=i.producto_id
            LEFT JOIN inventario_bodega_productos bp ON bp.producto_id=i.producto_id
            LEFT JOIN sucursales s ON s.id=t.destino_sucursal_id
            WHERE t.origen_tipo='Bodega' AND t.destino_tipo='Sucursal' AND t.estado NOT IN ('Cancelado','Borrador')
              AND ({sucursal}::text IS NULL OR t.destino_sucursal_id={sucursal}::text)
              AND ({desde}::timestamptz IS NULL OR t.despachado_at >= {desde}::timestamptz)
              AND ({hasta}::timestamptz IS NULL OR t.despachado_at < {hasta}::timestamptz)
              AND ({producto}::text IS NULL OR p.nombre ILIKE {producto}::text)
            GROUP BY 1,2,3 ORDER BY 1, "Valor" DESC LIMIT 300
            """).ToListAsync(ct);

        var devoluciones = await db.Database.SqlQuery<DevolucionReporteFila>($"""
            SELECT * FROM (
                SELECT d.creado AS "Fecha", 'Sucursal a Central' AS "Tipo", COALESCE(s.nombre, d.sucursal_id) AS "Contraparte",
                       p.nombre AS "Producto", d.cantidad AS "Cantidad", d.importe AS "Importe",
                       concat(d.motivo, CASE WHEN d.estado <> 'Recibida' THEN concat(' (', d.estado, ')') ELSE '' END) AS "Motivo"
                FROM inventario_devoluciones_bodega d
                JOIN productos p ON p.id=d.producto_id
                LEFT JOIN sucursales s ON s.id=d.sucursal_id
                WHERE ({sucursal}::text IS NULL OR d.sucursal_id={sucursal}::text)
                  AND ({desde}::timestamptz IS NULL OR d.creado >= {desde}::timestamptz)
                  AND ({hasta}::timestamptz IS NULL OR d.creado < {hasta}::timestamptz)
                  AND ({producto}::text IS NULL OR p.nombre ILIKE {producto}::text)
                UNION ALL
                SELECT d.creado, 'Central a proveedor', COALESCE(NULLIF(c.proveedor_nombre,''),'Proveedor'),
                       p.nombre, d.cantidad, d.importe, d.motivo
                FROM inventario_bodega_devoluciones_proveedor d
                JOIN compras c ON c.id=d.compra_id
                JOIN productos p ON p.id=d.producto_id
                WHERE {sucursal}::text IS NULL
                  AND ({desde}::timestamptz IS NULL OR d.creado >= {desde}::timestamptz)
                  AND ({hasta}::timestamptz IS NULL OR d.creado < {hasta}::timestamptz)
                  AND ({producto}::text IS NULL OR p.nombre ILIKE {producto}::text)
            ) x ORDER BY "Fecha" DESC LIMIT 300
            """).ToListAsync(ct);

        // Pérdidas: salidas justificadas (dañado, vencido, otras) y ajustes negativos de Bodega, valorizados al costo del movimiento.
        var perdidas = await db.Database.SqlQuery<PerdidaReporteFila>($"""
            SELECT m.created_at AS "Fecha", p.nombre AS "Producto",
                   CASE WHEN m.subtipo_salida='Danado' THEN 'Dañado'
                        WHEN m.subtipo_salida='Vencido' THEN 'Vencido'
                        WHEN m.subtipo_salida='OtraSalida' THEN 'Otra salida'
                        ELSE 'Ajuste o merma' END AS "Clase",
                   abs(m.cantidad) AS "Cantidad",
                   round(GREATEST(abs(m.cantidad) - m.cantidad_sin_costo, 0) * m.costo_unitario, 2) AS "Valor",
                   m.observacion AS "Motivo", COALESCE(NULLIF(u.username,''), m.actor_uid) AS "Usuario"
            FROM inventario_bodega_movimientos m
            JOIN productos p ON p.id=m.producto_id
            LEFT JOIN usuarios u ON u.uid=m.actor_uid
            WHERE m.cantidad < 0 AND m.subtipo_salida <> 'DevolucionProveedor'
              AND (m.tipo='SalidaJustificada' OR m.tipo='Ajuste')
              AND {sucursal}::text IS NULL
              AND ({desde}::timestamptz IS NULL OR m.created_at >= {desde}::timestamptz)
              AND ({hasta}::timestamptz IS NULL OR m.created_at < {hasta}::timestamptz)
              AND ({producto}::text IS NULL OR p.nombre ILIKE {producto}::text)
            ORDER BY m.created_at DESC LIMIT 300
            """).ToListAsync(ct);

        return new ReportesBodegaAdicionales(porProveedor, porProducto, distribucion, devoluciones, perdidas);
    }
}
