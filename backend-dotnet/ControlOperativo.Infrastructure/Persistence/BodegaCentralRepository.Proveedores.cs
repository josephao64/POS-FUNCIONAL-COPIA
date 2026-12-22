using System.Data;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

/// <summary>
/// Etapa 5 · Compras de Bodega Central: asignación de compras por encargo a pedidos de sucursales
/// y devoluciones a proveedor con su efecto en la cuenta por pagar de la compra.
/// </summary>
public sealed partial class BodegaCentralRepository
{
    private const string RutaCompras = "/inventario/traslados?tab=cuentas-pagar&subtab=compras";
    private static readonly string[] EstadosPedidoCerrados = ["Cancelado", "Rechazado", "AtendidoTotal"];

    // Cantidad que falta cubrir de una línea de pedido: lo requerido menos lo ya despachado o asignado a compras.
    private const string ConsultaNecesidades = """
        WITH asig AS (
            SELECT a.pedido_item_id, SUM(a.cantidad) AS cant,
                   SUM(GREATEST(0,a.cantidad-COALESCE(c.cantidad_ingresada,0)+COALESCE(c.cantidad,0))) AS reservado
            FROM inventario_bodega_compra_pedidos a
            LEFT JOIN inventario_bodega_encargo_capas c ON c.asignacion_id=a.id
            WHERE a.anulado_at IS NULL GROUP BY a.pedido_item_id)
        SELECT i.id AS "PedidoItemId", p.id AS "PedidoId", p.folio AS "Folio", COALESCE(s.nombre, p.sucursal_id) AS "Sucursal",
               i.producto_id AS "ProductoId", pr.nombre AS "Producto", COALESCE(NULLIF(b.unidad_base,''), pr.unidad) AS "Unidad",
               b.abastecimiento AS "Abastecimiento", COALESCE(i.cantidad_aprobada, i.cantidad_solicitada) AS "Requerido",
               i.cantidad_despachada AS "Despachado", COALESCE(a.cant, 0) AS "Asignado",
               GREATEST(0, COALESCE(i.cantidad_aprobada, i.cantidad_solicitada) - i.cantidad_despachada - COALESCE(a.reservado, 0)) AS "Pendiente"
        FROM inventario_pedido_items i
        JOIN inventario_pedidos p ON p.id = i.pedido_id
        JOIN productos pr ON pr.id = i.producto_id
        JOIN inventario_bodega_productos b ON b.producto_id = i.producto_id
        LEFT JOIN sucursales s ON s.id = p.sucursal_id
        LEFT JOIN asig a ON a.pedido_item_id = i.id
        WHERE b.abastecimiento IN ('Encargo','Ambas') AND p.estado NOT IN ('Cancelado','Rechazado','AtendidoTotal')
        """;

    public async Task<ComprasCentralSeguimiento> SeguimientoComprasAsync(ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "consultar compras de Bodega Central");
        var necesidades = (await db.Database.SqlQueryRaw<NecesidadEncargoFila>(ConsultaNecesidades + " ORDER BY pr.nombre, p.folio")
            .ToListAsync(ct)).Where(x => x.Pendiente > 0m || x.Asignado > x.Despachado).ToList();
        var compras = await db.Database.SqlQueryRaw<CompraCentralOpcion>("""
            WITH it AS (SELECT compra_id, producto_id, SUM(cantidad) AS cant FROM compra_items WHERE producto_id IS NOT NULL GROUP BY compra_id, producto_id),
                 asig AS (SELECT compra_id, producto_id, SUM(cantidad) AS cant FROM inventario_bodega_compra_pedidos WHERE anulado_at IS NULL GROUP BY compra_id, producto_id),
                 dev AS (SELECT compra_id, producto_id, SUM(cantidad) AS cant FROM inventario_bodega_devoluciones_proveedor GROUP BY compra_id, producto_id)
            SELECT c.id AS "Id", c.documento AS "Documento", c.proveedor_nombre AS "Proveedor", c.fecha AS "Fecha",
                   it.producto_id AS "ProductoId", pr.nombre AS "Producto", it.cant AS "Cantidad",
                   COALESCE(a.cant, 0) AS "Asignado", COALESCE(d.cant, 0) AS "Devuelto"
            FROM compras c JOIN it ON it.compra_id = c.id JOIN productos pr ON pr.id = it.producto_id
            LEFT JOIN asig a ON a.compra_id = c.id AND a.producto_id = it.producto_id
            LEFT JOIN dev d ON d.compra_id = c.id AND d.producto_id = it.producto_id
            WHERE c.sucursal_id = {0} AND c.estado = 'Activa' AND c.fecha >= CURRENT_DATE - 120
            ORDER BY c.fecha DESC, c.id, pr.nombre LIMIT 500
            """, UbicacionInventario.BodegaCentralId).ToListAsync(ct);
        var asignaciones = await db.Database.SqlQueryRaw<AsignacionCompraFila>("""
            SELECT a.id AS "Id", a.compra_id AS "CompraId", c.documento AS "Documento", c.proveedor_nombre AS "Proveedor",
                   p.folio AS "Folio", COALESCE(s.nombre, p.sucursal_id) AS "Sucursal", pr.nombre AS "Producto",
                   a.producto_id AS "ProductoId", a.cantidad AS "Cantidad", a.creado AS "Creado", COALESCE(NULLIF(u.username,''), u.email, a.actor_uid) AS "Usuario"
            FROM inventario_bodega_compra_pedidos a
            JOIN compras c ON c.id = a.compra_id
            JOIN inventario_pedido_items i ON i.id = a.pedido_item_id JOIN inventario_pedidos p ON p.id = i.pedido_id
            JOIN productos pr ON pr.id = a.producto_id
            LEFT JOIN sucursales s ON s.id = p.sucursal_id LEFT JOIN usuarios u ON u.uid = a.actor_uid
            WHERE a.anulado_at IS NULL
            ORDER BY a.creado DESC LIMIT 500
            """).ToListAsync(ct);
        var devoluciones = await db.Database.SqlQueryRaw<DevolucionProveedorFila>("""
            SELECT d.creado AS "Fecha", d.compra_id AS "CompraId", c.documento AS "Documento", c.proveedor_nombre AS "Proveedor",
                   pr.nombre AS "Producto", d.origen AS "Origen", d.cantidad AS "Cantidad", d.costo_unitario AS "CostoUnitario",
                   d.importe AS "Importe", d.importe_aplicado_cxp AS "AplicadoCxp", d.documento AS "Referencia", d.motivo AS "Motivo",
                   COALESCE(NULLIF(u.username,''), u.email, d.actor_uid) AS "Usuario"
            FROM inventario_bodega_devoluciones_proveedor d
            JOIN compras c ON c.id = d.compra_id JOIN productos pr ON pr.id = d.producto_id
            LEFT JOIN usuarios u ON u.uid = d.actor_uid
            ORDER BY d.creado DESC LIMIT 500
            """).ToListAsync(ct);
        return new(necesidades, compras, asignaciones, devoluciones);
    }

    /// <summary>
    /// Asigna cantidades de una compra de Bodega Central a líneas de pedidos por encargo. Solo registra la relación:
    /// no crea existencias, movimientos ni cuentas. Las existencias provienen de la recepción de la compra.
    /// </summary>
    public async Task AsignarCompraAPedidosAsync(Guid id, string compraId, string productoId, IReadOnlyList<AsignacionCompraPedido> asignaciones,
        ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "asignar compras a pedidos");
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(compraId) || string.IsNullOrWhiteSpace(productoId) || asignaciones.Count == 0
            || asignaciones.Count > 200 || asignaciones.Select(x => x.PedidoItemId).Distinct().Count() != asignaciones.Count
            || asignaciones.Any(x => x.Cantidad <= 0m || x.Cantidad > ReglasBodegaCentral.MaximoCantidad || decimal.Round(x.Cantidad, 3) != x.Cantidad))
            throw new InvalidOperationException("Revisa las líneas de pedido y las cantidades asignadas.");
        var clave = id.ToString("N");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await db.Database.SqlQuery<bool>($"SELECT EXISTS(SELECT 1 FROM inventario_bodega_compra_pedidos WHERE id={clave + "-1"}) AS \"Value\"").SingleAsync(ct))
            throw new InvalidOperationException("Esta asignación ya fue registrada.");
        var compra = await CompraCentralBloqueadaAsync(compraId, ct);
        var cfg = await db.ProductosBodega.AsNoTracking().SingleOrDefaultAsync(x => x.ProductoId == productoId, ct)
            ?? throw new InvalidOperationException("El producto no está habilitado en Bodega Central.");
        if (!cfg.Habilitado || (!cfg.Fraccionable && asignaciones.Any(a => a.Cantidad % 1m != 0m)))
            throw new InvalidOperationException("El producto está deshabilitado o la asignación contiene fracciones no permitidas.");
        if (cfg.Abastecimiento is not ("Encargo" or "Ambas"))
            throw new InvalidOperationException("Solo los productos por encargo o de ambas modalidades se asignan a pedidos.");
        var comprado = await db.ItemsCompra.Where(x => x.CompraId == compra.Id && x.ProductoId == productoId).SumAsync(x => (decimal?)x.Cantidad, ct) ?? 0m;
        if (comprado <= 0m) throw new InvalidOperationException("La compra no incluye este producto.");
        var asignado = await db.Database.SqlQuery<decimal>($"""
            SELECT COALESCE(SUM(cantidad),0) AS "Value" FROM inventario_bodega_compra_pedidos
            WHERE compra_id={compra.Id} AND producto_id={productoId} AND anulado_at IS NULL
            """).SingleAsync(ct);
        var devuelto = await DevueltoProveedorAsync(compra.Id, productoId, ct);
        var nuevo = asignaciones.Sum(x => x.Cantidad);
        if (asignado + nuevo > comprado - devuelto)
            throw new InvalidOperationException($"Solo quedan {Math.Max(0m, comprado - devuelto - asignado):0.###} de esta compra por asignar.");
        var n = 0;
        foreach (var a in asignaciones.OrderBy(x => x.PedidoItemId))
        {
            var item = await db.PedidosInventarioItems.FromSqlInterpolated(
                $"SELECT * FROM inventario_pedido_items WHERE id={a.PedidoItemId} FOR UPDATE").SingleOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("Una línea de pedido ya no existe.");
            var pedido = await db.PedidosInventario.AsNoTracking().SingleAsync(x => x.Id == item.PedidoId, ct);
            if (item.ProductoId != productoId || EstadosPedidoCerrados.Contains(pedido.Estado))
                throw new InvalidOperationException($"El pedido {pedido.Folio} está cerrado o no solicita este producto.");
            var fila = (await db.Database.SqlQueryRaw<NecesidadEncargoFila>(ConsultaNecesidades + " AND i.id = {0}", a.PedidoItemId).ToListAsync(ct)).SingleOrDefault();
            if (fila is null || a.Cantidad > fila.Pendiente)
                throw new InvalidOperationException($"El pedido {pedido.Folio} solo tiene {(fila?.Pendiente ?? 0m):0.###} pendientes de cubrir.");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO inventario_bodega_compra_pedidos(id,compra_id,pedido_item_id,producto_id,cantidad,actor_uid)
                VALUES ({$"{clave}-{++n}"},{compra.Id},{a.PedidoItemId},{productoId},{a.Cantidad},{actor.Uid})
                """, ct);
            await ReservarAlAsignarAsync($"{clave}-{n}", compra.Id, productoId, a.PedidoItemId, a.Cantidad, actor, ct);
            await db.SaveChangesAsync(ct);
        }
        AddAudit("Asignar compra a pedidos", "Compra", compra.Id, actor,
            $"{nuevo:0.###} asignadas a {asignaciones.Count} línea(s) de pedido por encargo.",
            new { clave, compra.Id, productoId, asignaciones }, RutaCompras);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task AnularAsignacionCompraAsync(string asignacionId, string motivo, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "anular asignaciones de compras");
        motivo = MotivoObligatorio(motivo);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await db.CapasEncargo.AnyAsync(c => c.AsignacionId == asignacionId && c.CantidadIngresada > c.Cantidad, ct))
            throw new InvalidOperationException("La asignación ya tiene salidas. Resuelve primero los movimientos relacionados.");
        var filas = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE inventario_bodega_compra_pedidos SET anulado_at=now(), anulado_por={actor.Uid}, motivo_anulacion={motivo}
            WHERE id={asignacionId} AND anulado_at IS NULL
            """, ct);
        if (filas != 1) throw new InvalidOperationException("La asignación no existe o ya fue anulada.");
        AddAudit("Anular asignación de compra", "Compra", asignacionId, actor, motivo, new { asignacionId, motivo }, RutaCompras);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Devolución a proveedor de mercadería de una compra de Bodega Central. Desde la existencia, la mercadería sale
    /// al costo de la compra (reversa de la entrada); desde una retención ya estaba fuera del saldo y no se descuenta otra vez.
    /// El importe rebaja el saldo pendiente de la cuenta por pagar de la compra; el excedente (compra de contado o cuenta
    /// ya pagada) queda registrado como saldo a favor con el proveedor, sin documento financiero.
    /// </summary>
    public async Task DevolverAProveedorAsync(DevolverProveedorDatos datos, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "registrar devoluciones a proveedor");
        var motivo = MotivoObligatorio(datos.Motivo);
        var documento = (datos.Documento ?? "").Trim();
        var desdeRetencion = !string.IsNullOrWhiteSpace(datos.RetencionOperacion);
        if (datos.Id == Guid.Empty || string.IsNullOrWhiteSpace(datos.CompraId) || string.IsNullOrWhiteSpace(datos.ProductoId) || documento.Length > 120
            || datos.Cantidad <= 0m || datos.Cantidad > ReglasBodegaCentral.MaximoCantidad || decimal.Round(datos.Cantidad, 3) != datos.Cantidad
            || (desdeRetencion && datos.LoteId.HasValue))
            throw new InvalidOperationException("Revisa la compra, el producto, la cantidad y el documento.");
        var clave = datos.Id.ToString("N");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await db.Database.SqlQuery<bool>($"SELECT EXISTS(SELECT 1 FROM inventario_bodega_devoluciones_proveedor WHERE id={clave}) AS \"Value\"").SingleAsync(ct))
            throw new InvalidOperationException("Esta devolución ya fue registrada.");
        var compra = await CompraCentralBloqueadaAsync(datos.CompraId, ct);
        var prod = await db.Productos.AsNoTracking().SingleAsync(x => x.Id == datos.ProductoId, ct);
        var cfg = await db.ProductosBodega.AsNoTracking().SingleAsync(x => x.ProductoId == datos.ProductoId, ct);
        if (!cfg.Fraccionable && datos.Cantidad % 1 != 0) throw new InvalidOperationException("Este producto se controla en unidades enteras.");

        // Cantidad recibida de la compra: por recepciones físicas o, si se aplicó al registrar, por sus líneas.
        var lineas = await db.ItemsCompra.AsNoTracking().Where(x => x.CompraId == compra.Id && x.ProductoId == datos.ProductoId).ToListAsync(ct);
        if (lineas.Count == 0) throw new InvalidOperationException("La compra no incluye este producto.");
        var idsLinea = lineas.Select(x => x.Id).ToArray();
        var recepciones = await db.RecepcionesCompraBodega.AnyAsync(r => r.CompraId == compra.Id, ct);
        var recibido = recepciones
            ? await db.RecepcionesCompraBodegaItems.Where(x => idsLinea.Contains(x.CompraItemId)).SumAsync(x => (decimal?)x.CantidadRecibida, ct) ?? 0m
            : lineas.Where(x => x.InventarioAplicado).Sum(x => x.Cantidad);
        var devuelto = await DevueltoProveedorAsync(compra.Id, datos.ProductoId, ct);
        if (!desdeRetencion && !datos.CapaEncargoId.HasValue)
        {
            // Las entregas directas no son saldos físicos de esta compra en Central.
            var directas = await (from m in db.MovimientosEncargo
                                  join capa in db.CapasEncargo on m.CapaId equals capa.Id
                                  where capa.CompraId == compra.Id && capa.ProductoId == datos.ProductoId && m.Tipo == "EntregaDirecta"
                                  select (decimal?)m.Cantidad).SumAsync(ct) ?? 0m;
            var reservado = await db.CapasEncargo.Where(c => c.CompraId == compra.Id && c.ProductoId == datos.ProductoId)
                .SumAsync(c => (decimal?)c.Cantidad, ct) ?? 0m;
            recibido -= directas + reservado;
        }
        if (datos.Cantidad > recibido - devuelto)
            throw new InvalidOperationException($"Solo puedes devolver {Math.Max(0m, recibido - devuelto):0.###} recibidas de esta compra.");

        // Costo de la compra según su Kardex; la parte que entró sin costo se devuelve primero y no genera importe.
        var entradas = await db.MovimientosBodega.AsNoTracking()
            .Where(m => m.Referencia == compra.Id && m.ProductoId == datos.ProductoId && m.Tipo == "Compra")
            .Select(m => new { m.Cantidad, m.CantidadSinCosto, m.CostoUnitario }).ToListAsync(ct);
        var cantidadValorizadaCompra = entradas.Sum(m => m.Cantidad - m.CantidadSinCosto);
        var costoCompra = cantidadValorizadaCompra > 0m
            ? decimal.Round(entradas.Sum(m => (m.Cantidad - m.CantidadSinCosto) * m.CostoUnitario) / cantidadValorizadaCompra, 6, MidpointRounding.AwayFromZero)
            : entradas.Count > 0 ? 0m
            : decimal.Round(lineas.Sum(x => x.Cantidad * (x.CostoBaseBodega ?? x.PrecioUnitario)) / Math.Max(lineas.Sum(x => x.Cantidad), 0.001m), 6, MidpointRounding.AwayFromZero);
        var sinCostoCompra = entradas.Sum(m => m.CantidadSinCosto);
        var sinCostoDevuelto = await db.Database.SqlQuery<decimal>($"""
            SELECT COALESCE(SUM(cantidad_sin_costo),0) AS "Value" FROM inventario_bodega_devoluciones_proveedor
            WHERE compra_id={compra.Id} AND producto_id={datos.ProductoId}
            """).SingleAsync(ct);
        InventarioBodegaEncargoCapa? reserva = null;
        if (datos.CapaEncargoId is long capaId)
        {
            ReglasBodegaCentral.ExigirSuperadmin(actor, "devolver sobrantes de encargo");
            var fila = (await db.Database.SqlQueryRaw<CapaEncargoFila>(ConsultaCapasEncargo + " AND c.id = {0}", capaId).ToListAsync(ct)).SingleOrDefault();
            if (desdeRetencion || datos.LoteId.HasValue || fila is null || !fila.EsSobrante || fila.CompraId != compra.Id ||
                fila.ProductoId != datos.ProductoId || fila.Cantidad < datos.Cantidad)
                throw new InvalidOperationException("El sobrante no está disponible para esta devolución.");
            reserva = await db.CapasEncargo.FromSqlInterpolated($"SELECT * FROM inventario_bodega_encargo_capas WHERE id={capaId} FOR UPDATE").SingleAsync(ct);
            costoCompra = reserva.CostoUnitario;
        }
        var sinCosto = reserva != null ? 0m : Math.Min(datos.Cantidad, Math.Max(0m, sinCostoCompra - sinCostoDevuelto));
        var valorizada = datos.Cantidad - sinCosto;
        var importe = decimal.Round(valorizada * costoCompra, 2, MidpointRounding.AwayFromZero);
        var now = DateTime.UtcNow;

        if (desdeRetencion)
        {
            // La mercadería separada ya salió del saldo disponible: solo se resuelve la retención.
            var r = (await db.Database.SqlQueryRaw<RetencionCentral>(ConsultaRetenciones + " WHERE r.operacion={0} FOR UPDATE OF r", datos.RetencionOperacion!)
                .ToListAsync(ct)).SingleOrDefault() ?? throw new InvalidOperationException("Retención desconocida.");
            if (r.ProductoId != datos.ProductoId || datos.Cantidad > r.Pendiente)
                throw new InvalidOperationException("La cantidad supera el saldo retenido de este producto.");
            if (r.LoteId is long loteRetenido && await db.LotesBodega.AnyAsync(l => l.Id == loteRetenido && l.CompraId != null && l.CompraId != compra.Id, ct))
                throw new InvalidOperationException("El lote retenido corresponde a otra compra.");
            if (r.Operacion.StartsWith("ENC-", StringComparison.Ordinal))
            {
                ReglasBodegaCentral.ExigirSuperadmin(actor, "devolver al proveedor una retención de encargo");
                var operacionRetenida = r.Operacion[4..];
                if (!await (from m in db.MovimientosEncargo join capaOrigen in db.CapasEncargo on m.CapaId equals capaOrigen.Id
                             where m.OperacionId == operacionRetenida && m.Tipo == "NoDisponible" && capaOrigen.CompraId == compra.Id
                             select m.Id).AnyAsync(ct))
                    throw new InvalidOperationException("La retención corresponde a otra compra por encargo.");
            }
            var sinCostoRetencion = Math.Min(datos.Cantidad, r.SinCostoPendiente);
            sinCosto = sinCostoRetencion;
            valorizada = datos.Cantidad - sinCosto;
            if (r.Operacion.StartsWith("ENC-", StringComparison.Ordinal)) costoCompra = r.Costo;
            importe = decimal.Round(valorizada * costoCompra, 2, MidpointRounding.AwayFromZero);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE inventario_bodega_retenciones SET pendiente=pendiente-{datos.Cantidad}, sin_costo_pendiente=sin_costo_pendiente-{sinCostoRetencion}
                WHERE operacion={r.Operacion}
                """, ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO inventario_bodega_resoluciones(id,operacion,destino,cantidad,motivo,usuario)
                VALUES({datos.Id.ToString("D")},{r.Operacion},'Proveedor',{datos.Cantidad},{motivo},{actor.Uid})
                """, ct);
        }
        else
        {
            var stock = await db.ExistenciasBodega.FromSqlInterpolated(
                $"SELECT * FROM inventario_bodega_existencias WHERE producto_id={datos.ProductoId} FOR UPDATE").SingleOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("El producto no tiene existencia en Bodega Central.");
            var antes = stock.Cantidad;
            var valorizadaActual = ReglasBodegaCentral.ExistenciaValorizada(stock, antes);
            if (antes < datos.Cantidad || (reserva == null ? valorizada > valorizadaActual : stock.CantidadEncargo < datos.Cantidad) || sinCosto > stock.CantidadPendiente)
                throw new InvalidOperationException($"La existencia disponible de «{prod.Nombre}» no alcanza para la devolución.");
            // Lotes: el indicado o, si la compra creó lotes, los de la compra por vencimiento.
            var lotes = await db.LotesBodega.FromSqlInterpolated($"""
                SELECT * FROM inventario_bodega_lotes WHERE producto_id={datos.ProductoId} AND cantidad_disponible > 0
                ORDER BY fecha_vencimiento ASC NULLS LAST, id ASC FOR UPDATE
                """).ToListAsync(ct);
            var lotesCompra = datos.LoteId.HasValue
                ? lotes.Where(l => l.Id == datos.LoteId.Value && (l.CompraId == null || l.CompraId == compra.Id)).ToList()
                : lotes.Where(l => l.CompraId == compra.Id).ToList();
            if (datos.LoteId.HasValue && lotesCompra.Count == 0) throw new InvalidOperationException("El lote indicado no tiene saldo.");
            if (lotesCompra.Count > 0)
            {
                if (lotesCompra.Sum(l => l.CantidadDisponible) < datos.Cantidad)
                    throw new InvalidOperationException("Los lotes de esta compra no tienen saldo suficiente para la devolución.");
                var restante = datos.Cantidad;
                foreach (var lote in lotesCompra)
                {
                    var sale = Math.Min(restante, lote.CantidadDisponible);
                    lote.CantidadDisponible = decimal.Round(lote.CantidadDisponible - sale, 3, MidpointRounding.AwayFromZero);
                    lote.UpdatedAt = now;
                    restante -= sale;
                    if (restante <= 0m) break;
                }
            }
            if (reserva != null)
            {
                BodegaEncargos.Retirar(db, reserva, datos.Cantidad, "DevolucionProveedor", compra.Id, actor.Uid, now, motivo: motivo, operacionId: clave);
                stock.CantidadEncargo -= datos.Cantidad;
            }
            else stock.CostoPromedio = ReglasBodegaCentral.CostoPromedioTrasReversaEntrada(valorizadaActual, stock.CostoPromedio, valorizada, costoCompra);
            stock.CantidadPendiente = decimal.Round(stock.CantidadPendiente - sinCosto, 3, MidpointRounding.AwayFromZero);
            stock.Cantidad = decimal.Round(antes - datos.Cantidad, 3, MidpointRounding.AwayFromZero);
            stock.UpdatedAt = now;
            db.MovimientosBodega.Add(new InventarioBodegaMovimiento
            {
                ProductoId = datos.ProductoId, Tipo = "Ajuste", SubtipoSalida = "DevolucionProveedor", Cantidad = -datos.Cantidad,
                ExistenciaAnterior = antes, ExistenciaPosterior = stock.Cantidad, CostoUnitario = valorizada > 0m ? costoCompra : 0m,
                CantidadSinCosto = sinCosto, Referencia = compra.Id,
                Observacion = $"Devolución a proveedor {compra.ProveedorNombre} · compra {(string.IsNullOrWhiteSpace(compra.Documento) ? compra.Id[..8] : compra.Documento)}: {motivo}",
                ActorUid = actor.Uid, OperacionId = $"DEVPROV:{clave}", CreatedAt = now
            });
        }

        // Efecto en la cuenta por pagar de la compra.
        decimal? saldoAnterior = null;
        var aplicado = 0m;
        if (!string.IsNullOrWhiteSpace(compra.CuentaPorPagarId) && importe > 0m)
        {
            var cuenta = await db.CuentasPorPagar.FromSqlInterpolated(
                $"SELECT * FROM cuentas_por_pagar WHERE id={compra.CuentaPorPagarId} FOR UPDATE").SingleOrDefaultAsync(ct);
            if (cuenta is not null && cuenta.Estado == "Activa")
            {
                saldoAnterior = cuenta.Total - cuenta.Pagado;
                aplicado = Math.Min(importe, Math.Max(0m, saldoAnterior.Value));
                // El esquema exige total > 0. Si la devolución agota la cuenta sin abonos,
                // conservar el importe histórico y anular solo la obligación, nunca la compra.
                if (aplicado == cuenta.Total && cuenta.Pagado == 0m)
                {
                    cuenta.Estado = "Anulada";
                    cuenta.AnuladaAt = now;
                    cuenta.AnuladaPorUid = actor.Uid;
                    cuenta.AnuladaMotivo = $"Devolución a proveedor {clave}: {motivo}";
                }
                else cuenta.Total = decimal.Round(cuenta.Total - aplicado, 2, MidpointRounding.AwayFromZero);
                cuenta.UpdatedAt = now;
            }
        }
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO inventario_bodega_devoluciones_proveedor(id,compra_id,producto_id,lote_id,origen,retencion_operacion,cantidad,
                cantidad_sin_costo,costo_unitario,importe,cuenta_por_pagar_id,saldo_cxp_anterior,importe_aplicado_cxp,documento,motivo,actor_uid)
            VALUES ({clave},{compra.Id},{datos.ProductoId},{datos.LoteId},{(desdeRetencion ? "Retencion" : "Existencia")},{(desdeRetencion ? datos.RetencionOperacion : null)},
                {datos.Cantidad},{sinCosto},{costoCompra},{importe},{compra.CuentaPorPagarId},{saldoAnterior},{aplicado},{documento},{motivo},{actor.Uid})
            """, ct);
        AddAudit("Devolver a proveedor", "Compra", compra.Id, actor,
            $"{prod.Nombre}: {datos.Cantidad:0.###} devueltas a {compra.ProveedorNombre}. Importe Q {importe:N2}; aplicado a la cuenta por pagar Q {aplicado:N2}. {motivo}",
            new { clave, compra.Id, datos.ProductoId, datos.Cantidad, sinCosto, costoCompra, importe, aplicado, saldoAnterior,
                saldoAFavor = importe - aplicado, datos.LoteId, datos.RetencionOperacion, documento, motivo }, RutaCompras);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<Compra> CompraCentralBloqueadaAsync(string compraId, CancellationToken ct)
    {
        var compra = await db.Compras.FromSqlInterpolated($"SELECT * FROM compras WHERE id={compraId} FOR UPDATE").SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Compra desconocida.");
        if (compra.SucursalId != UbicacionInventario.BodegaCentralId || compra.Estado != "Activa")
            throw new InvalidOperationException("Solo se gestionan compras activas de Bodega Central.");
        return compra;
    }

    private Task<decimal> DevueltoProveedorAsync(string compraId, string productoId, CancellationToken ct) =>
        db.Database.SqlQuery<decimal>($"""
            SELECT COALESCE(SUM(cantidad),0) AS "Value" FROM inventario_bodega_devoluciones_proveedor
            WHERE compra_id={compraId} AND producto_id={productoId}
            """).SingleAsync(ct);
}
