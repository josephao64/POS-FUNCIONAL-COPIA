using System.Data;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class ComprasRepository
{
    private static bool EsCompraAdministrativa(Compra compra) =>
        compra.Estado != "Anulada" && compra.Tipo == "Crédito" && compra.CuentaPorPagarId is not null &&
        compra.AperturaId is null && compra.CierreId is null && compra.PagoId is null &&
        compra.SucursalId != UbicacionInventario.BodegaCentralId;

    public async Task<IReadOnlyList<CompraDuplicadoResumen>> BuscarPosiblesDuplicadosAsync(
        string sucursalId, string? proveedorId, string? proveedorNombre, DateOnly fecha, decimal total, string? excludeId, CancellationToken ct)
    {
        var roundedTotal = decimal.Round(total, 2, MidpointRounding.AwayFromZero);
        if (string.IsNullOrWhiteSpace(sucursalId) || fecha == default || roundedTotal <= 0m) return [];
        var provId = (proveedorId ?? "").Trim();
        var provName = (proveedorNombre ?? "").Trim().ToLowerInvariant();
        if (provId.Length == 0 && provName.Length == 0) return [];

        var query = db.Compras.AsNoTracking()
            .Where(c => c.Estado != "Anulada" && c.SucursalId == sucursalId && c.Fecha == fecha && c.Total == roundedTotal);
        if (!string.IsNullOrWhiteSpace(excludeId)) query = query.Where(c => c.Id != excludeId);
        if (provId.Length > 0)
            query = query.Where(c => c.ProveedorId == provId);
        else
            query = query.Where(c => c.ProveedorNombre.ToLower() == provName);

        var matches = await query.OrderByDescending(c => c.CreatedAt).Take(10)
            .Select(c => new { c.Id, c.SucursalId, c.ProveedorNombre, c.Documento, c.Fecha, c.Tipo, c.FormaPago, c.Total, c.CreatedAt })
            .ToListAsync(ct);
        if (matches.Count == 0) return [];
        var ids = matches.Select(x => x.Id).ToArray();
        var counts = await db.ItemsCompra.AsNoTracking().Where(i => ids.Contains(i.CompraId))
            .GroupBy(i => i.CompraId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return matches.Select(x => new CompraDuplicadoResumen(x.Id, x.SucursalId, x.ProveedorNombre, x.Documento, x.Fecha,
            x.Tipo, x.FormaPago, x.Total, x.CreatedAt, counts.GetValueOrDefault(x.Id))).ToArray();
    }

    public async Task<CompraDocumento?> DocumentoAsync(string id, string sucursal, CancellationToken ct)
    {
        var compra = await db.Compras.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id &&
            (sucursal == "all" || x.SucursalId == sucursal), ct);
        if (compra is null) return null;
        var cuenta = await db.CuentasPorPagar.AsNoTracking().FirstOrDefaultAsync(x => x.Id == compra.CuentaPorPagarId, ct);
        var items = await db.ItemsCompra.AsNoTracking().Where(x => x.CompraId == id).OrderBy(x => x.Id).ToListAsync(ct);
        var lotes = await db.LotesSucursal.AsNoTracking().Where(x => x.CompraId == id && !x.Anulado).OrderBy(x => x.Id).ToListAsync(ct);
        var lineas = items.Select(x =>
        {
            var lote = lotes.FirstOrDefault(l => l.ProductoId == x.ProductoId && l.CantidadInicial == x.Cantidad && l.CostoUnitario == x.PrecioUnitario);
            if (lote is not null) lotes.Remove(lote);
            return new CompraDocumentoLinea(x.Producto, new CompraLineaDatos(x.ProductoId ?? "", x.Cantidad,
                x.PrecioUnitario, lote?.Codigo, lote?.FechaVencimiento));
        }).ToArray();
        var shiftClosed = compra.CierreId is not null || (compra.AperturaId is not null
            && !await db.AperturasCaja.AsNoTracking().AnyAsync(a => a.Id == compra.AperturaId && a.Estado == "Abierto", ct));
        var anulable = compra.Estado != "Anulada" && !shiftClosed && (cuenta is null || cuenta.Pagado == 0m);
        return new CompraDocumento(id, compra.SucursalId, compra.ProveedorId ?? "", compra.ProveedorNombre, compra.Documento,
            compra.Fecha, compra.Tipo, compra.FormaPago, compra.Observaciones, compra.ArchivoUrl, compra.Total,
            cuenta?.Pagado ?? 0m, cuenta?.Vencimiento, EsCompraAdministrativa(compra) && cuenta is not null && !string.IsNullOrWhiteSpace(compra.ProveedorId), lineas,
            compra.Estado, compra.AnuladaAt, compra.AnuladaPorNombre, compra.AnuladaMotivo, anulable);
    }

    public async Task EditarDocumentoAsync(string id, NuevaCompraDatos data, string uid, string name, string role,
        string? actorBranch, string? ip, CancellationToken ct)
    {
        if (role is not ("admin" or "encargado" or "superadmin")) throw new UnauthorizedAccessException();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var compra = await db.Compras.FromSqlInterpolated($"SELECT * FROM compras WHERE id={id} FOR UPDATE").FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Compra no encontrada.");
        if (role == "admin" && compra.SucursalId != actorBranch) throw new UnauthorizedAccessException();
        if (compra.Estado == "Anulada") throw new InvalidOperationException("No puedes editar una compra anulada.");
        if (!EsCompraAdministrativa(compra)) throw new InvalidOperationException("Esta compra se corrige desde su flujo de caja o bodega.");
        if (data.Fecha > FechaOperativa.Hoy || data.Fecha == default)
            throw new InvalidOperationException("Escribe una fecha de compra válida.");
        var cuenta = await db.CuentasPorPagar.FromSqlInterpolated($"SELECT * FROM cuentas_por_pagar WHERE id={compra.CuentaPorPagarId} FOR UPDATE").FirstOrDefaultAsync(ct);
        if (cuenta is null || cuenta.SucursalId != compra.SucursalId || cuenta.ProveedorId != compra.ProveedorId ||
            cuenta.Tipo != "compra_credito" || await db.Compras.AnyAsync(x => x.Id != id && x.CuentaPorPagarId == cuenta.Id, ct))
            throw new InvalidOperationException("La cuenta por pagar requiere conciliación antes de editar la compra.");

        if (data.Items.Count == 0 || data.Items.Any(x => x.Cantidad <= 0 || decimal.Round(x.Cantidad, 3) != x.Cantidad ||
            x.PrecioUnitario < 0 || decimal.Round(x.PrecioUnitario, 2) != x.PrecioUnitario))
            throw new InvalidOperationException("Agrega productos con cantidades y precios válidos.");
        decimal Subtotal(CompraLineaDatos x) => decimal.Round(x.Cantidad * x.PrecioUnitario, 2, MidpointRounding.AwayFromZero);
        var total = data.Items.Sum(Subtotal);
        if (total <= 0 || total < cuenta.Pagado)
            throw new InvalidOperationException("El total debe ser positivo y cubrir los pagos ya registrados.");
        if (cuenta.Pagado > 0 && data.Fecha != compra.Fecha)
            throw new InvalidOperationException("La fecha de una compra con pagos registrados se conserva.");
        var vencimiento = cuenta.Vencimiento;
        if (data.Fecha != compra.Fecha && !cuenta.VencimientoManual)
            vencimiento = data.Fecha.AddDays(await db.Proveedores.Where(x => x.Id == compra.ProveedorId).Select(x => x.DiasCredito).SingleAsync(ct));
        if (vencimiento < data.Fecha)
            throw new InvalidOperationException("La fecha supera el vencimiento registrado. Corrige primero el vencimiento.");

        var anteriores = await db.ItemsCompra.Where(x => x.CompraId == id).OrderBy(x => x.Id).ToListAsync(ct);
        if (anteriores.Any(x => x.ProductoId is null || !x.InventarioAplicado))
            throw new InvalidOperationException("Esta compra contiene renglones históricos sin inventario conciliado.");
        var lotes = await db.LotesSucursal.Where(x => x.CompraId == id && !x.Anulado).OrderBy(x => x.Id).ToListAsync(ct);
        var oldGroups = anteriores.ToLookup(x => x.ProductoId!);
        var newGroups = data.Items.ToLookup(x => x.ProductoId);
        var changed = oldGroups.Select(x => x.Key).Union(newGroups.Select(x => x.Key)).Where(product =>
            !oldGroups[product].Select(x => (x.Cantidad, x.PrecioUnitario)).SequenceEqual(newGroups[product].Select(x => (x.Cantidad, x.PrecioUnitario))))
            .Order(StringComparer.Ordinal).ToArray();
        var nuevos = changed.Where(x => newGroups.Contains(x)).ToArray();
        var catalog = await db.ProductosAdquiribles().Where(x => nuevos.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        if (catalog.Count != nuevos.Length) throw new InvalidOperationException("Los renglones modificados requieren productos activos habilitados para compra.");

        var before = new { compra.Documento, compra.Fecha, compra.Observaciones, compra.Total, cuenta.Pagado, cuenta.Vencimiento,
            Items = anteriores.Select(x => new { x.ProductoId, x.Producto, x.Cantidad, x.PrecioUnitario }).ToArray() };
        var now = DateTime.UtcNow;
        foreach (var product in changed)
        {
            var lotesProducto = lotes.Where(x => x.ProductoId == product).ToArray();
            var stock = await db.ExistenciasInventario.FromSqlInterpolated($"""
                SELECT * FROM inventario_existencias WHERE sucursal_id={compra.SucursalId} AND producto_id={product} FOR UPDATE
                """).FirstOrDefaultAsync(ct);
            var oldQty = oldGroups[product].Sum(x => x.Cantidad);
            var newQty = newGroups[product].Sum(x => x.Cantidad);
            if (lotesProducto.Any(x => x.Disponible != x.CantidadInicial) ||
                (oldQty > 0 && lotesProducto.Length == 0 && await db.MovimientosInventario.AnyAsync(x =>
                    x.SucursalId == compra.SucursalId && x.ProductoId == product && x.Cantidad < 0 && x.CreatedAt >= compra.CreatedAt, ct)))
                throw new InvalidOperationException("Hay existencias de la compra que ya fueron utilizadas o no se pueden identificar con seguridad.");
            var previo = stock?.Cantidad ?? 0m;
            if (previo < oldQty) throw new InvalidOperationException("El inventario disponible no permite revertir los renglones de esta compra.");
            if (stock is null)
            {
                stock = new InventarioExistencia { SucursalId = compra.SucursalId, ProductoId = product };
                db.ExistenciasInventario.Add(stock);
            }
            stock.Cantidad = previo - oldQty + newQty;
            stock.UpdatedAt = now;
            if (newQty != oldQty)
                db.MovimientosInventario.Add(new InventarioMovimiento
                {
                    Id = Guid.NewGuid().ToString(), SucursalId = compra.SucursalId, ProductoId = product, Tipo = "Ajuste",
                    Cantidad = newQty - oldQty, ExistenciaAnterior = previo, ExistenciaPosterior = stock.Cantidad,
                    CostoUnitario = newQty > 0 ? decimal.Round(newGroups[product].Sum(Subtotal) / newQty, 4) : oldGroups[product].First().PrecioUnitario,
                    Referencia = id, Observacion = "Corrección de compra", ActorUid = uid, CreatedAt = now
                });
            foreach (var lote in lotesProducto) { lote.Anulado = true; lote.Disponible = 0; }
            db.ItemsCompra.RemoveRange(oldGroups[product]);
            var indexes = 0;
            foreach (var item in newGroups[product])
            {
                var previoLote = lotesProducto.ElementAtOrDefault(indexes++);
                var loteId = Guid.NewGuid().ToString("N");
                db.ItemsCompra.Add(new CompraItem { CompraId = id, ProductoId = product, Producto = catalog[product].Nombre,
                    Cantidad = item.Cantidad, PrecioUnitario = item.PrecioUnitario, Subtotal = Subtotal(item), InventarioAplicado = true });
                db.LotesSucursal.Add(new InventarioSucursalLote { Id = loteId, CompraId = id, SucursalId = compra.SucursalId, ProductoId = product,
                    Codigo = item.CodigoLote?.Trim() is { Length: > 0 } codigo ? codigo : previoLote?.Codigo ?? $"C-{data.Fecha:yyyyMMdd}-{loteId[..8]}",
                    FechaIngreso = previoLote?.FechaIngreso ?? now, FechaVencimiento = item.FechaVencimiento ?? previoLote?.FechaVencimiento,
                    CantidadInicial = item.Cantidad, Disponible = item.Cantidad, CostoUnitario = item.PrecioUnitario });
            }
        }
        compra.Documento = data.Documento.Trim();
        compra.Fecha = data.Fecha;
        compra.Observaciones = data.Observaciones.Trim();
        compra.Total = total;
        cuenta.Referencia = compra.Documento;
        cuenta.Fecha = compra.Fecha;
        cuenta.Vencimiento = vencimiento;
        cuenta.Total = total;
        cuenta.UpdatedAt = now;
        if (changed.Length != 0 || before.Documento != compra.Documento || before.Fecha != compra.Fecha || before.Observaciones != compra.Observaciones)
            db.Bitacora.Add(new BitacoraEvento { UsuarioUid = uid, UsuarioNombre = name, Rol = role, SucursalId = compra.SucursalId,
                Modulo = "Compras", Accion = "Editar", Entidad = "Compra", EntidadId = id, Resultado = "Exitoso",
                Descripcion = "Corrección de la compra y de su cuenta por pagar original.",
                DatosAnteriores = JsonSerializer.Serialize(before),
                DatosNuevos = JsonSerializer.Serialize(new { compra.Documento, compra.Fecha, compra.Observaciones, compra.Total, cuenta.Pagado, cuenta.Vencimiento, data.Items }),
                Ruta = $"/compras/{id}/editar", Ip = ip });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task AnularAsync(string id, string motivo, string uid, string name, string role,
        string? actorBranch, string? ip, CancellationToken ct)
    {
        if (role is not ("admin" or "encargado" or "superadmin"))
            throw new UnauthorizedAccessException("No tienes permiso para anular compras.");
        var reason = (motivo ?? "").Trim();
        if (reason.Length is < 3 or > 300)
            throw new InvalidOperationException("Indica un motivo de anulación obligatorio (entre 3 y 300 caracteres).");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var compra = await db.Compras.FromSqlInterpolated($"SELECT * FROM compras WHERE id={id} FOR UPDATE").FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Compra no encontrada.");
        if (role == "admin" && compra.SucursalId != actorBranch)
            throw new UnauthorizedAccessException("Solo puedes anular compras pertenecientes a tu sucursal.");
        if (compra.Estado == "Anulada")
            throw new InvalidOperationException("Esta compra ya fue anulada anteriormente.");
        if (compra.CierreId is not null)
            throw new InvalidOperationException("No se puede anular esta compra porque pertenece a un cierre de caja ya registrado.");

        AperturaCaja? opening = null;
        if (compra.AperturaId is not null)
        {
            opening = await db.AperturasCaja.FromSqlInterpolated($"SELECT * FROM aperturas WHERE id={compra.AperturaId} FOR UPDATE").FirstOrDefaultAsync(ct);
            if (opening is null || opening.Estado != "Abierto")
                throw new InvalidOperationException("No se puede anular esta compra porque el turno de caja asociado ya está cerrado.");
        }

        CuentaPorPagar? cuenta = null;
        if (compra.CuentaPorPagarId is not null)
        {
            cuenta = await db.CuentasPorPagar.FromSqlInterpolated($"SELECT * FROM cuentas_por_pagar WHERE id={compra.CuentaPorPagarId} FOR UPDATE").FirstOrDefaultAsync(ct);
            if (cuenta is not null)
            {
                if (cuenta.Estado == "Anulada")
                    throw new InvalidOperationException("La cuenta por pagar asociada ya fue anulada.");
                var hasAppliedPayments = cuenta.Pagado > 0m
                    || await db.PagosProveedor.AnyAsync(p => p.CuentaPorPagarId == cuenta.Id && p.TotalUtilizado > 0m, ct)
                    || await db.PagosAdministrativos.AnyAsync(p => p.CuentaPorPagarId == cuenta.Id && p.Monto > 0m, ct);
                if (hasAppliedPayments)
                    throw new InvalidOperationException("No se puede anular esta compra porque ya tiene pagos o abonos registrados en cuentas por pagar.");
                if (await db.Compras.AnyAsync(x => x.Id != id && x.CuentaPorPagarId == cuenta.Id && x.Estado != "Anulada", ct))
                    throw new InvalidOperationException("La cuenta por pagar está asociada a otra compra activa y requiere revisión administrativa.");
            }
        }

        PagoProveedor? pago = null;
        if (compra.PagoId is not null)
        {
            pago = await db.PagosProveedor.FromSqlInterpolated($"SELECT * FROM pagos WHERE id={compra.PagoId} FOR UPDATE").FirstOrDefaultAsync(ct);
            if (pago is not null)
            {
                if (pago.OrigenCierreId is not null || pago.LiquidacionId is not null)
                    throw new InvalidOperationException("No se puede anular esta compra porque su pago ya fue incluido en un cierre o liquidación.");
                if (await db.MovimientosBancarios.AnyAsync(m => m.OrigenId == pago.Id && m.Estado == "Registrado", ct))
                    throw new InvalidOperationException("No se puede anular esta compra porque tiene un movimiento bancario registrado asociado.");
            }
        }

        var now = DateTime.UtcNow;
        var items = await db.ItemsCompra.Where(x => x.CompraId == id).OrderBy(x => x.Id).ToListAsync(ct);
        var esBodega = UbicacionInventario.EsBodega(compra.SucursalId);
        var revertedLines = new List<object>();

        if (!esBodega)
        {
            var lotes = await db.LotesSucursal.Where(x => x.CompraId == id && !x.Anulado).OrderBy(x => x.Id).ToListAsync(ct);
            var appliedGroups = items.Where(x => !string.IsNullOrWhiteSpace(x.ProductoId) && x.InventarioAplicado)
                .GroupBy(x => x.ProductoId!, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .ToArray();

            foreach (var group in appliedGroups)
            {
                var productId = group.Key;
                var productName = group.First().Producto;
                var qty = decimal.Round(group.Sum(x => x.Cantidad), 3, MidpointRounding.AwayFromZero);
                if (qty <= 0m) continue;

                var lotesProd = lotes.Where(l => l.ProductoId == productId).ToArray();
                if (lotesProd.Any(l => l.Disponible < l.CantidadInicial))
                    throw new InvalidOperationException($"No se puede anular la compra porque el inventario de «{productName}» de esta compra ya fue consumido o utilizado.");

                var stock = await db.ExistenciasInventario.FromSqlInterpolated($"""
                    SELECT * FROM inventario_existencias WHERE sucursal_id={compra.SucursalId} AND producto_id={productId} FOR UPDATE
                    """).FirstOrDefaultAsync(ct);
                var previo = stock?.Cantidad ?? 0m;
                if (stock is null || previo < qty)
                    throw new InvalidOperationException($"No se puede anular la compra porque las existencias actuales de «{productName}» ({previo:0.###}) son menores a la cantidad comprada ({qty:0.###}).");

                stock.Cantidad = decimal.Round(previo - qty, 3, MidpointRounding.AwayFromZero);
                stock.UpdatedAt = now;
                foreach (var lote in lotesProd)
                {
                    lote.Anulado = true;
                    lote.Disponible = 0m;
                }
                var avgCost = decimal.Round(group.Sum(x => x.Subtotal) / qty, 4, MidpointRounding.AwayFromZero);
                db.MovimientosInventario.Add(new InventarioMovimiento
                {
                    Id = Guid.NewGuid().ToString(),
                    SucursalId = compra.SucursalId,
                    ProductoId = productId,
                    Tipo = "Ajuste",
                    Cantidad = -qty,
                    ExistenciaAnterior = previo,
                    ExistenciaPosterior = stock.Cantidad,
                    CostoUnitario = avgCost,
                    Referencia = id,
                    Observacion = $"Anulación de compra: {reason}",
                    ActorUid = uid,
                    CreatedAt = now
                });
                revertedLines.Add(new { productoId = productId, producto = productName, cantidad = qty, existenciaAnterior = previo, existenciaPosterior = stock.Cantidad });
            }
        }
        else
        {
            var recIds = await db.RecepcionesCompraBodega.Where(r => r.CompraId == id).Select(r => r.Id).ToListAsync(ct);
            var recItems = recIds.Count == 0
                ? []
                : await db.RecepcionesCompraBodegaItems.Where(ri => recIds.Contains(ri.RecepcionId)).ToListAsync(ct);
            // Una compra con devoluciones a proveedor o asignaciones activas a pedidos ya tiene efectos posteriores registrados.
            if (await db.Database.SqlQuery<bool>($"""
                    SELECT (EXISTS(SELECT 1 FROM inventario_bodega_devoluciones_proveedor WHERE compra_id={id})
                         OR EXISTS(SELECT 1 FROM inventario_bodega_compra_pedidos WHERE compra_id={id} AND anulado_at IS NULL)) AS "Value"
                    """).SingleAsync(ct))
                throw new InvalidOperationException("No se puede anular la compra porque tiene devoluciones a proveedor o asignaciones a pedidos. Anula primero las asignaciones.");
            var lotesBodega = await db.LotesBodega.Where(l => l.CompraId == id).OrderBy(l => l.Id).ToListAsync(ct);
            if (lotesBodega.Any(l => l.CantidadDisponible < l.CantidadInicial))
                throw new InvalidOperationException("No se puede anular la compra de bodega porque existen lotes que ya fueron consumidos o trasladados.");

            var qtyByProduct = recItems.Count > 0
                ? recItems.GroupBy(x => x.ProductoId, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => decimal.Round(g.Sum(x => x.CantidadRecibida), 3, MidpointRounding.AwayFromZero), StringComparer.Ordinal)
                : items.Where(x => !string.IsNullOrWhiteSpace(x.ProductoId) && x.InventarioAplicado)
                    .GroupBy(x => x.ProductoId!, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => decimal.Round(g.Sum(x => x.Cantidad), 3, MidpointRounding.AwayFromZero), StringComparer.Ordinal);

            foreach (var entry in qtyByProduct.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                var productId = entry.Key;
                var qty = entry.Value;
                if (qty <= 0m) continue;
                var productLines = items.Where(x => x.ProductoId == productId).ToArray();
                var productName = productLines.FirstOrDefault()?.Producto ?? productId;

                var stock = await db.ExistenciasBodega.FromSqlInterpolated($"""
                    SELECT * FROM inventario_bodega_existencias WHERE producto_id={productId} FOR UPDATE
                    """).FirstOrDefaultAsync(ct);
                var previo = stock?.Cantidad ?? 0m;
                if (stock is null || previo < qty)
                    throw new InvalidOperationException($"No se puede anular la compra porque las existencias en bodega de «{productName}» ({previo:0.###}) son menores a la cantidad recibida ({qty:0.###}).");

                // La anulación retira exactamente lo que la compra incorporó: su parte valorizada (al valor registrado
                // en el Kardex) y, por separado, la parte que entró pendiente de valorización.
                var entradasCompra = await db.MovimientosBodega.AsNoTracking()
                    .Where(m => m.Referencia == id && m.ProductoId == productId && m.Tipo == "Compra")
                    .Select(m => new { m.Cantidad, m.CantidadSinCosto, m.CostoUnitario })
                    .ToListAsync(ct);
                var kardexCompleto = entradasCompra.Count > 0 && entradasCompra.Sum(m => m.Cantidad) == qty;
                var sinCostoCompra = kardexCompleto ? entradasCompra.Sum(m => m.CantidadSinCosto) : 0m;
                var valorRecibido = kardexCompleto
                    ? entradasCompra.Sum(m => (m.Cantidad - m.CantidadSinCosto) * m.CostoUnitario)
                    : productLines.Sum(x => (x.CostoBaseBodega ?? x.PrecioUnitario) *
                        (recItems.Count == 0 ? (x.InventarioAplicado ? x.Cantidad : 0m)
                            : recItems.Where(r => r.CompraItemId == x.Id).Sum(r => r.CantidadRecibida)));
                var valorizadaActual = ReglasBodegaCentral.ExistenciaValorizada(stock, previo);
                var reserva = await BodegaEncargos.RetirarPorAnulacionCompraAsync(db, stock, id, productId, productName, uid, reason, now, ct);
                var valorizadaRetirar = qty - sinCostoCompra - reserva.Cantidad;
                valorRecibido -= reserva.Valor;
                if (valorizadaRetirar < 0m || valorRecibido < 0m || sinCostoCompra > stock.CantidadPendiente || valorizadaRetirar > valorizadaActual)
                    throw new InvalidOperationException($"No se puede anular la compra porque la existencia valorizada o pendiente de «{productName}» ya fue consumida.");
                var avgCost = valorizadaRetirar > 0m ? decimal.Round(valorRecibido / valorizadaRetirar, 6, MidpointRounding.AwayFromZero) : 0m;
                if (valorizadaRetirar > 0m) stock.CostoPromedio = ReglasBodegaCentral.CostoPromedioTrasReversaEntrada(valorizadaActual, stock.CostoPromedio, valorizadaRetirar, avgCost);
                stock.CantidadPendiente = decimal.Round(stock.CantidadPendiente - sinCostoCompra, 3, MidpointRounding.AwayFromZero);
                stock.Cantidad = decimal.Round(previo - qty, 3, MidpointRounding.AwayFromZero);
                stock.UpdatedAt = now;
                foreach (var lb in lotesBodega.Where(l => l.ProductoId == productId))
                {
                    lb.CantidadDisponible = 0m;
                    lb.UpdatedAt = now;
                }
                db.MovimientosBodega.Add(new InventarioBodegaMovimiento
                {
                    ProductoId = productId,
                    Tipo = "Ajuste",
                    Cantidad = -qty,
                    ExistenciaAnterior = previo,
                    ExistenciaPosterior = stock.Cantidad,
                    CostoUnitario = qty > sinCostoCompra ? BodegaEncargos.Costo6((valorRecibido + reserva.Valor) / (qty - sinCostoCompra)) : 0m,
                    CantidadSinCosto = sinCostoCompra,
                    Referencia = id,
                    Observacion = $"Anulación de compra: {reason}",
                    ActorUid = uid,
                    CreatedAt = now
                });
                revertedLines.Add(new { productoId = productId, producto = productName, cantidad = qty, existenciaAnterior = previo, existenciaPosterior = stock.Cantidad });
            }
        }

        var before = new
        {
            compra.Estado,
            compra.SucursalId,
            compra.ProveedorId,
            compra.ProveedorNombre,
            compra.Documento,
            compra.Fecha,
            compra.Tipo,
            compra.FormaPago,
            compra.Total,
            compra.CuentaPorPagarId,
            compra.PagoId,
            compra.AperturaId,
            pagoUtilizado = pago?.TotalUtilizado
        };

        if (cuenta is not null)
        {
            cuenta.Estado = "Anulada";
            cuenta.AnuladaAt = now;
            cuenta.AnuladaPorUid = uid;
            cuenta.AnuladaMotivo = reason;
            cuenta.UpdatedAt = now;
        }
        if (pago is not null)
        {
            pago.TotalUtilizado = 0m;
            pago.ItemsJson = "[]";
        }
        if (opening is not null)
            opening.UpdatedAt = now;

        compra.Estado = "Anulada";
        compra.AnuladaAt = now;
        compra.AnuladaPorUid = uid;
        compra.AnuladaPorNombre = name;
        compra.AnuladaMotivo = reason;

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = uid,
            UsuarioNombre = name,
            Rol = role,
            SucursalId = compra.SucursalId,
            Modulo = compra.AperturaId is null ? "Compras" : "Caja",
            Accion = "Anular",
            Entidad = "Compra",
            EntidadId = id,
            Resultado = "Exitoso",
            Descripcion = $"Anulación de compra a {compra.ProveedorNombre} (Q {compra.Total:0.00}): {reason}",
            DatosAnteriores = JsonSerializer.Serialize(before),
            DatosNuevos = JsonSerializer.Serialize(new
            {
                estado = "Anulada",
                motivo = reason,
                anuladaPorUid = uid,
                anuladaPorNombre = name,
                anuladaAt = now,
                cuentaPorPagarAnulada = cuenta?.Id,
                pagoRevertido = pago?.Id,
                inventarioRevertido = revertedLines
            }),
            Ruta = $"/compras/{id}/anular",
            Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
