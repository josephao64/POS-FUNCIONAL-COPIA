using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class BodegaCentralRepository(ControlOperativoDbContext db) : IBodegaCentralRepository
{
    // ========================================================================
    // 1. Compras de bodega y recepción física parcial / total
    // ========================================================================
    public async Task<IReadOnlyList<CompraBodegaResumen>> ListarComprasBodegaAsync(string? estadoRecepcion, string? buscar, CancellationToken ct)
    {
        var term = (buscar ?? "").Trim();
        var stateFilter = (estadoRecepcion ?? "").Trim();

        var purchases = await db.Compras.AsNoTracking()
            .Where(c => c.SucursalId == UbicacionInventario.BodegaCentralId && c.Estado != "Anulada")
            .OrderByDescending(c => c.Fecha)
            .ThenByDescending(c => c.CreatedAt)
            .Take(100)
            .ToListAsync(ct);

        if (purchases.Count == 0) return [];

        var ids = purchases.Select(c => c.Id).ToArray();
        var metas = await db.ComprasBodegaMeta.AsNoTracking()
            .Where(m => ids.Contains(m.CompraId))
            .ToDictionaryAsync(m => m.CompraId, ct);

        var items = await (from i in db.ItemsCompra.AsNoTracking()
                           where ids.Contains(i.CompraId)
                           join p0 in db.Productos.AsNoTracking() on i.ProductoId equals p0.Id into pg
                           from p in pg.DefaultIfEmpty()
                           orderby i.Id
                           select new
                           {
                               i.Id,
                               i.CompraId,
                               ProductoId = i.ProductoId ?? "",
                               Nombre = p != null ? p.Nombre : i.Producto,
                               Codigo = p != null ? (p.Codigo ?? "") : "",
                               Unidad = db.ProductosBodega.Where(bp => bp.ProductoId == i.ProductoId && bp.UnidadBase != "")
                                   .Select(bp => bp.UnidadBase).FirstOrDefault() ?? (p != null ? p.Unidad : ""),
                               i.Cantidad,
                               PrecioUnitario = i.CostoBaseBodega ?? i.PrecioUnitario,
                               i.Subtotal,
                               i.InventarioAplicado,
                               i.PresentacionNombre,
                               i.CantidadPresentacion,
                               i.FactorConversion,
                               i.ContenidoVariable,
                               i.ContenidoRealDetalle
                           }).ToListAsync(ct);

        var receptions = await (from r in db.RecepcionesCompraBodega.AsNoTracking()
                                where ids.Contains(r.CompraId)
                                join u0 in db.Usuarios.AsNoTracking() on r.ActorUid equals u0.Uid into ug
                                from u in ug.DefaultIfEmpty()
                                orderby r.RecibidoAt descending
                                select new { r.Id, r.CompraId, r.RecibidoAt, r.Observacion, Responsable = u != null ? u.Username : "Usuario" })
            .ToListAsync(ct);

        var recIds = receptions.Select(r => r.Id).ToArray();
        var recItems = recIds.Length == 0
            ? []
            : await db.RecepcionesCompraBodegaItems.AsNoTracking()
                .Where(ri => recIds.Contains(ri.RecepcionId))
                .ToListAsync(ct);

        var receivedByItem = recItems.GroupBy(x => x.CompraItemId).ToDictionary(g => g.Key, g => g.Sum(x => x.CantidadRecibida));
        var recSummaryByRecId = recItems.GroupBy(x => x.RecepcionId).ToDictionary(g => g.Key, g => (Count: g.Count(), Qty: g.Sum(x => x.CantidadRecibida)));
        var itemsByPurchase = items.GroupBy(x => x.CompraId).ToDictionary(g => g.Key, g => g.ToList());
        var recsByPurchase = receptions.GroupBy(x => x.CompraId).ToDictionary(g => g.Key, g => g.ToList());

        var result = new List<CompraBodegaResumen>(purchases.Count);
        foreach (var c in purchases)
        {
            metas.TryGetValue(c.Id, out var meta);
            var pItems = itemsByPurchase.GetValueOrDefault(c.Id, []);
            var pRecs = recsByPurchase.GetValueOrDefault(c.Id, []);

            var lineDtos = pItems.Select(item =>
            {
                var recQty = receivedByItem.TryGetValue(item.Id, out var sum)
                    ? sum
                    : (item.InventarioAplicado ? item.Cantidad : 0m);
                var pending = Math.Max(0m, decimal.Round(item.Cantidad - recQty, 3, MidpointRounding.AwayFromZero));
                return new CompraBodegaLineaEstado(item.Id, item.ProductoId, item.Nombre, item.Codigo, item.Unidad,
                    item.Cantidad, recQty, pending, item.PrecioUnitario, item.Subtotal,
                    item.PresentacionNombre ?? "", item.CantidadPresentacion, item.FactorConversion,
                    item.ContenidoVariable, item.ContenidoRealDetalle ?? "");
            }).ToArray();

            var uCompradas = lineDtos.Sum(x => x.CantidadComprada);
            var uRecibidas = lineDtos.Sum(x => x.CantidadRecibida);
            var uPendientes = lineDtos.Sum(x => x.CantidadPendiente);

            var estado = meta?.EstadoRecepcion ?? (uPendientes <= 0m ? "Completa" : uRecibidas > 0m ? "Parcial" : "Pendiente");
            var empresa = meta?.EmpresaCompradora ?? "";

            if (stateFilter.Length > 0 && !string.Equals(estado, stateFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            if (term.Length > 0
                && !c.ProveedorNombre.Contains(term, StringComparison.OrdinalIgnoreCase)
                && !c.Documento.Contains(term, StringComparison.OrdinalIgnoreCase)
                && !empresa.Contains(term, StringComparison.OrdinalIgnoreCase)
                && !lineDtos.Any(l => l.Producto.Contains(term, StringComparison.OrdinalIgnoreCase)))
                continue;

            var recDtos = pRecs.Select(r =>
            {
                var stats = recSummaryByRecId.GetValueOrDefault(r.Id);
                return new CompraBodegaRecepcionResumen(r.Id, r.RecibidoAt, r.Responsable, r.Observacion, stats.Count, stats.Qty);
            }).ToArray();

            result.Add(new CompraBodegaResumen(
                c.Id,
                c.ProveedorNombre,
                empresa,
                c.Documento,
                c.Fecha,
                c.Tipo,
                meta?.Moneda ?? "GTQ",
                meta?.VencimientoCredito,
                c.Total,
                estado,
                c.ArchivoUrl,
                uCompradas,
                uRecibidas,
                uPendientes,
                lineDtos,
                recDtos));
        }

        return result;
    }

    public Task<string> ConfirmarRecepcionCompraAsync(ConfirmarRecepcionCompraDatos datos, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(() => ConfirmarRecepcionCompraTxAsync(datos, actor, ct), ct);

    private async Task<string> ConfirmarRecepcionCompraTxAsync(ConfirmarRecepcionCompraDatos datos, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "confirmar recepciones de compra en bodega");
        if (!Guid.TryParse(datos.OperacionId, out var opGuid) || opGuid == Guid.Empty)
            throw new InvalidOperationException("Identificador de operación inválido. Recarga la pantalla e intenta nuevamente.");
        var operationId = opGuid.ToString("D");
        var obs = (datos.Observacion ?? "").Trim();
        if (obs.Length > 300) throw new InvalidOperationException("La observación no puede exceder 300 caracteres.");

        // Decisión 03: en líneas de empaque variable el contenido real (total o por empaque) define la cantidad recibida.
        var activeLines = (datos.Lineas ?? [])
            .Select(l => string.IsNullOrWhiteSpace(l.ContenidoReal)
                ? l with { ContenidoReal = "" }
                : l with
                {
                    ContenidoReal = string.Join(";", l.ContenidoReal.Split(';', StringSplitOptions.TrimEntries)),
                    CantidadRecibida = decimal.Round(ReglasBodegaCentral.ContenidoReal(l.ContenidoReal.Trim(), l.Empaques ?? 0m), 3, MidpointRounding.AwayFromZero)
                })
            .Where(l => l.CantidadRecibida > 0m)
            .ToArray();
        if (activeLines.Length == 0)
            throw new InvalidOperationException("Ingresa al menos una cantidad recibida mayor a cero.");
        if (activeLines.Select(x => x.CompraItemId).Distinct().Count() != activeLines.Length)
            throw new InvalidOperationException("No repitas la misma línea de compra en la recepción.");
        foreach (var l in activeLines)
        {
            if (l.CantidadRecibida <= 0m || l.CantidadRecibida > ReglasBodegaCentral.MaximoCantidad || decimal.Round(l.CantidadRecibida, 3) != l.CantidadRecibida)
                throw new InvalidOperationException("Cada cantidad recibida debe ser positiva con hasta tres decimales.");
            if ((l.CodigoLote ?? "").Trim().Length > 80)
                throw new InvalidOperationException("El código de lote no puede exceder 80 caracteres.");
        }

        var requestHash = HashObjeto(new
        {
            compraId = datos.CompraId,
            obs,
            lineas = activeLines.OrderBy(x => x.CompraItemId).Select(x => new
            {
                x.CompraItemId,
                qty = x.CantidadRecibida.ToString("0.000", CultureInfo.InvariantCulture),
                empaques = x.Empaques?.ToString("0.###", CultureInfo.InvariantCulture) ?? "",
                x.AsignacionDirecta, contenido = x.ContenidoReal ?? "",
                lote = (x.CodigoLote ?? "").Trim().ToUpperInvariant(),
                venc = x.FechaVencimiento?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? ""
            })
        });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var prev = await db.RecepcionesCompraBodega.AsNoTracking().SingleOrDefaultAsync(r => r.OperacionId == operationId, ct);
        if (prev is not null)
            return DevolverSiCoincide(prev.SolicitudHash, requestHash, prev.Id);

        var purchase = await db.Compras
            .FromSqlInterpolated($"SELECT * FROM compras WHERE id={datos.CompraId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("No se encontró la compra.");
        if (!UbicacionInventario.EsBodega(purchase.SucursalId))
            throw new InvalidOperationException("Esta compra no pertenece a la bodega central.");
        if (purchase.Estado == "Anulada")
            throw new InvalidOperationException("No puedes registrar recepción física para una compra anulada.");

        var meta = await db.ComprasBodegaMeta
            .FromSqlInterpolated($"SELECT * FROM inventario_bodega_compras_meta WHERE compra_id={purchase.Id} FOR UPDATE")
            .SingleOrDefaultAsync(ct);

        var purchaseItems = await db.ItemsCompra.Where(i => i.CompraId == purchase.Id).OrderBy(i => i.Id).ToListAsync(ct);
        var itemMap = purchaseItems.ToDictionary(i => i.Id);
        var priorRecIds = await db.RecepcionesCompraBodega.Where(r => r.CompraId == purchase.Id).Select(r => r.Id).ToListAsync(ct);
        var priorByItem = priorRecIds.Count == 0
            ? new Dictionary<long, decimal>()
            : await db.RecepcionesCompraBodegaItems
                .Where(ri => priorRecIds.Contains(ri.RecepcionId))
                .GroupBy(ri => ri.CompraItemId)
                .Select(g => new { g.Key, Qty = g.Sum(x => x.CantidadRecibida) })
                .ToDictionaryAsync(x => x.Key, x => x.Qty, ct);

        var now = DateTime.UtcNow;
        var recId = Guid.NewGuid().ToString("N");
        var recHeader = new InventarioCompraRecepcion
        {
            Id = recId,
            CompraId = purchase.Id,
            OperacionId = operationId,
            SolicitudHash = requestHash,
            ActorUid = actor.Uid,
            Observacion = obs.Length == 0 ? (activeLines.Any(l => l.AsignacionDirecta != null) ? "Incluye despacho directo a sucursal" : $"Recepción física Fact. {purchase.Documento}") : obs,
            RecibidoAt = now
        };
        db.RecepcionesCompraBodega.Add(recHeader);
        await db.SaveChangesAsync(ct);

        foreach (var line in activeLines.OrderBy(x => x.CompraItemId))
        {
            if (!itemMap.TryGetValue(line.CompraItemId, out var cItem) || string.IsNullOrWhiteSpace(cItem.ProductoId))
                throw new InvalidOperationException("Una línea de compra no corresponde a esta factura.");

            var prevReceived = priorByItem.TryGetValue(cItem.Id, out var prevSum)
                ? prevSum
                : (cItem.InventarioAplicado ? cItem.Cantidad : 0m);
            var pending = decimal.Round(cItem.Cantidad - prevReceived, 3, MidpointRounding.AwayFromZero);
            if (line.CantidadRecibida > pending)
                throw new InvalidOperationException($"En «{cItem.Producto}», la cantidad a recibir ({line.CantidadRecibida:0.###}) supera lo pendiente ({pending:0.###}).");
            if (!cItem.ContenidoVariable && (line.Empaques.HasValue || !string.IsNullOrEmpty(line.ContenidoReal)))
                throw new InvalidOperationException($"«{cItem.Producto}» no es de contenido variable; registra solo la cantidad recibida.");
            if (line.Empaques is { } empaquesRec && (empaquesRec <= 0m || empaquesRec % 1m != 0m))
                throw new InvalidOperationException($"En «{cItem.Producto}», indica una cantidad entera de empaques recibidos.");
            var detalleRecibido = !string.IsNullOrEmpty(line.ContenidoReal) && line.Empaques is { } emp
                && line.ContenidoReal.Split(';').Length == emp ? line.ContenidoReal : "";

            if (line.CantidadRecibida % 1m != 0m && await db.ProductosBodega.AnyAsync(p => p.ProductoId == cItem.ProductoId && !p.Fraccionable, ct))
                throw new InvalidOperationException($"«{cItem.Producto}» se recibe en unidades enteras.");
            var lotCode = (line.CodigoLote ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(line.AsignacionDirecta))
            {
                await DespacharDirectoAsync(purchase.Id, cItem.ProductoId, cItem.CostoBaseBodega ?? cItem.PrecioUnitario,
                    line, actor, now, recId, ct);
            }
            else
            {
            var stock = db.ExistenciasBodega.Local.FirstOrDefault(x => x.ProductoId == cItem.ProductoId)
                ?? await db.ExistenciasBodega
                    .FromSqlInterpolated($"SELECT * FROM inventario_bodega_existencias WHERE producto_id={cItem.ProductoId} FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
            var before = stock?.Cantidad ?? 0m;
            var after = ReglasTrasladoInventario.Acreditar(before, line.CantidadRecibida);
            if (stock is null)
            {
                stock = new InventarioBodegaExistencia { ProductoId = cItem.ProductoId, Cantidad = 0m, UpdatedAt = now };
                db.ExistenciasBodega.Add(stock);
            }
            // Decisión 12: lo asignado a pedidos por encargo (o todo, si el producto es solo de encargo) entra a capas
            // con el costo de esta compra; el resto actualiza el promedio ordinario.
            var costoLinea = cItem.CostoBaseBodega ?? cItem.PrecioUnitario;
            var cantidadOrdinaria = await BodegaEncargos.IngresarCompraAsync(db, stock, purchase.Id, cItem.ProductoId, line.CantidadRecibida, costoLinea,
                actor.Uid, purchase.Id, now, ct);
            var entradaCompra = cantidadOrdinaria > 0m
                ? ReglasBodegaCentral.AplicarEntradaCentral(stock, before + (line.CantidadRecibida - cantidadOrdinaria), cantidadOrdinaria, costoLinea, pendiente: costoLinea <= 0m)
                : (CostoMovimiento: costoLinea, SinCosto: 0m);
            stock.Cantidad = after;
            stock.UpdatedAt = now;

            if (lotCode.Length > 0 || line.FechaVencimiento.HasValue)
            {
                if (lotCode.Length == 0)
                    lotCode = $"L-{FechaOperativa.Hoy:yyyyMMdd}-{recId[..4].ToUpperInvariant()}";
                db.LotesBodega.Add(new InventarioBodegaLote
                {
                    ProductoId = cItem.ProductoId,
                    CodigoLote = lotCode,
                    FechaVencimiento = line.FechaVencimiento,
                    CantidadInicial = line.CantidadRecibida,
                    CantidadDisponible = line.CantidadRecibida,
                    CostoUnitario = entradaCompra.CostoMovimiento,
                    CostoPendiente = entradaCompra.SinCosto > 0m,
                    CompraId = purchase.Id,
                    ActorUid = actor.Uid,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }

            db.MovimientosBodega.Add(new InventarioBodegaMovimiento
            {
                ProductoId = cItem.ProductoId,
                Tipo = "Compra",
                Cantidad = line.CantidadRecibida,
                ExistenciaAnterior = before,
                ExistenciaPosterior = after,
                CostoUnitario = entradaCompra.CostoMovimiento,
                CantidadSinCosto = entradaCompra.SinCosto,
                Referencia = purchase.Id,
                Observacion = $"Recepción física compra {(string.IsNullOrWhiteSpace(purchase.Documento) ? purchase.Id[..8] : purchase.Documento)}",
                ActorUid = actor.Uid,
                OperacionId = operationId,
                SolicitudHash = requestHash,
                CreatedAt = now
            });

            }

            db.RecepcionesCompraBodegaItems.Add(new InventarioCompraRecepcionItem
            {
                RecepcionId = recId,
                CompraItemId = cItem.Id,
                ProductoId = cItem.ProductoId,
                CantidadRecibida = line.CantidadRecibida,
                LoteCodigo = lotCode,
                FechaVencimiento = line.FechaVencimiento,
                EmpaquesRecibidos = cItem.ContenidoVariable ? line.Empaques : null,
                ContenidoRealDetalle = detalleRecibido
            });

            priorByItem[cItem.Id] = prevReceived + line.CantidadRecibida;
            if (priorByItem[cItem.Id] >= cItem.Cantidad)
                cItem.InventarioAplicado = true;
        }

        var allComplete = purchaseItems.All(i =>
        {
            var r = priorByItem.TryGetValue(i.Id, out var sum) ? sum : (i.InventarioAplicado ? i.Cantidad : 0m);
            return r >= i.Cantidad;
        });
        var newState = allComplete ? "Completa" : "Parcial";
        if (meta is null)
        {
            db.ComprasBodegaMeta.Add(new InventarioBodegaCompraMeta
            {
                CompraId = purchase.Id,
                EmpresaCompradora = "",
                Moneda = "GTQ",
                EstadoRecepcion = newState,
                UpdatedAt = now
            });
        }
        else
        {
            meta.EstadoRecepcion = newState;
            meta.UpdatedAt = now;
        }

        AddAudit("Recepción de compra en bodega", "CompraBodegaRecepcion", recId, actor,
            $"Recepción {newState.ToLowerInvariant()} de compra {purchase.Documento}: {activeLines.Length} línea(s).",
            new { purchaseId = purchase.Id, recId, estadoRecepcion = newState, lineas = activeLines.Length }, "/inventario/traslados");

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return recId;
    }

    // ========================================================================
    // 2. Existencias con fecha de último movimiento, mínimos por ubicación, lotes FEFO y ajustes
    // ========================================================================
    public async Task<IReadOnlyList<ExistenciaUbicacionDetalle>> ConsultarExistenciasUbicacionAsync(string ubicacionId, string q, CancellationToken ct)
    {
        var isBodega = UbicacionInventario.EsBodega(ubicacionId);
        string ubicacionNombre;
        if (isBodega)
        {
            ubicacionNombre = "Bodega central";
        }
        else
        {
            var branch = await db.Sucursales.AsNoTracking().SingleOrDefaultAsync(s => s.Id == ubicacionId && s.Activa, ct)
                ?? throw new InvalidOperationException("La sucursal no existe o está inactiva.");
            ubicacionNombre = branch.Nombre;
        }

        var term = (q ?? "").Trim();
        var prodQuery = db.Productos.AsNoTracking().Where(p => p.Activo);
        if (term.Length > 0)
        {
            var pat = $"%{term}%";
            prodQuery = prodQuery.Where(p => EF.Functions.ILike(p.Nombre, pat) || EF.Functions.ILike(p.Codigo ?? "", pat) || EF.Functions.ILike(p.CodigoBarras ?? "", pat));
        }

        var ordenados = prodQuery.OrderBy(p => p.Nombre);
        var rawProducts = await (isBodega ? ordenados.AsQueryable() : ordenados.Take(300))
            .Select(p => new { p.Id, p.Nombre, Codigo = p.Codigo ?? "", p.Unidad, p.Tipo, p.StockMinimo, p.CostoUnitario })
            .ToListAsync(ct);
        if (rawProducts.Count == 0) return [];

        var bpMap = isBodega
            ? await db.ProductosBodega.AsNoTracking().ToDictionaryAsync(x => x.ProductoId, StringComparer.Ordinal, ct)
            : new Dictionary<string, InventarioBodegaProducto>(StringComparer.Ordinal);
        var products = (isBodega
            ? rawProducts.Where(p => ReglasBodegaCentral.EstaHabilitadoEnBodega(p.Tipo, bpMap.TryGetValue(p.Id, out var bp) ? bp.Habilitado : null))
            : rawProducts).ToList();
        if (products.Count == 0) return [];

        var ids = products.Select(p => p.Id).ToArray();
        var stocks = isBodega
            ? await db.ExistenciasBodega.AsNoTracking().Where(s => ids.Contains(s.ProductoId)).ToDictionaryAsync(s => s.ProductoId, s => new { Cantidad = s.Cantidad - s.CantidadEncargo, s.CostoPromedio, Pendiente = s.CantidadPendiente }, ct)
            : await db.ExistenciasInventario.AsNoTracking().Where(s => s.SucursalId == ubicacionId && ids.Contains(s.ProductoId)).ToDictionaryAsync(s => s.ProductoId, s => new { s.Cantidad, s.CostoPromedio, Pendiente = 0m }, ct);

        var customMins = await db.MinimosUbicacion.AsNoTracking()
            .Where(m => m.UbicacionId == ubicacionId && ids.Contains(m.ProductoId))
            .ToDictionaryAsync(m => m.ProductoId, m => m.StockMinimo, ct);

        var lastMoves = isBodega
            ? await MovimientosDeCentral().Where(m => ids.Contains(m.ProductoId))
                .GroupBy(m => m.ProductoId)
                .Select(g => new { g.Key, Last = g.Max(x => x.CreatedAt) })
                .ToDictionaryAsync(x => x.Key, x => (DateTime?)x.Last, ct)
            : await db.MovimientosInventario.AsNoTracking().Where(m => m.SucursalId == ubicacionId && ids.Contains(m.ProductoId))
                .GroupBy(m => m.ProductoId)
                .Select(g => new { g.Key, Last = g.Max(x => x.CreatedAt) })
                .ToDictionaryAsync(x => x.Key, x => (DateTime?)x.Last, ct);

        return products.Select(p =>
        {
            bpMap.TryGetValue(p.Id, out var bp);
            var unit = isBodega && !string.IsNullOrWhiteSpace(bp?.UnidadBase) ? bp!.UnidadBase : p.Unidad;
            var saldo = stocks.GetValueOrDefault(p.Id);
            var cost = saldo?.CostoPromedio ?? 0m;
            return new ExistenciaUbicacionDetalle(
                ubicacionId,
                ubicacionNombre,
                p.Id,
                p.Nombre,
                p.Codigo,
                unit,
                saldo?.Cantidad ?? 0m,
                p.Tipo == "Transformado" ? 0m : customMins.GetValueOrDefault(p.Id, p.StockMinimo),
                cost,
                lastMoves.GetValueOrDefault(p.Id),
                saldo?.Pendiente ?? 0m);
        }).ToArray();
    }

    public async Task GuardarMinimoUbicacionAsync(GuardarMinimoUbicacionDatos datos, ActorInventario actor, CancellationToken ct)
    {
        if (UbicacionInventario.EsBodega(datos.UbicacionId))
            ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "configurar mínimos de bodega central");
        else
            ReglasBodegaCentral.ExigirSuperadmin(actor, "configurar mínimos por sucursal");

        if (datos.StockMinimo < 0m || datos.StockMinimo > ReglasBodegaCentral.MaximoCantidad || decimal.Round(datos.StockMinimo, 3) != datos.StockMinimo)
            throw new InvalidOperationException("El stock mínimo debe ser mayor o igual a cero con hasta tres decimales.");

        var locExists = UbicacionInventario.EsBodega(datos.UbicacionId)
            ? await db.Sucursales.AsNoTracking().AnyAsync(s => s.Id == UbicacionInventario.BodegaCentralId, ct)
            : await db.Sucursales.AsNoTracking().AnyAsync(s => s.Id == datos.UbicacionId && s.Activa, ct);
        if (!locExists) throw new InvalidOperationException("La ubicación no está disponible.");

        var prod = await db.Productos.AsNoTracking().SingleOrDefaultAsync(p => p.Id == datos.ProductoId && p.Activo, ct)
            ?? throw new InvalidOperationException("El producto no existe o está inactivo.");

        var now = DateTime.UtcNow;
        var existing = await db.MinimosUbicacion.SingleOrDefaultAsync(m => m.UbicacionId == datos.UbicacionId && m.ProductoId == datos.ProductoId, ct);
        if (existing is null)
        {
            db.MinimosUbicacion.Add(new InventarioMinimoUbicacion
            {
                UbicacionId = datos.UbicacionId,
                ProductoId = datos.ProductoId,
                StockMinimo = datos.StockMinimo,
                ActorUid = actor.Uid,
                UpdatedAt = now
            });
        }
        else
        {
            existing.StockMinimo = datos.StockMinimo;
            existing.ActorUid = actor.Uid;
            existing.UpdatedAt = now;
        }

        AddAudit("Configurar stock mínimo por ubicación", "InventarioMinimoUbicacion", $"{datos.UbicacionId}:{datos.ProductoId}", actor,
            $"Mínimo de {prod.Nombre} en {datos.UbicacionId}: {datos.StockMinimo:0.###}",
            new { datos.UbicacionId, datos.ProductoId, datos.StockMinimo }, "/inventario/traslados");

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AlertaStockUbicacion>> ListarAlertasStockAsync(string? ubicacionId, CancellationToken ct)
    {
        var filterLoc = (ubicacionId ?? "").Trim();
        var locations = new List<(string Id, string Nombre, bool EsBodega)>();
        if (filterLoc.Length == 0 || UbicacionInventario.EsBodega(filterLoc))
            locations.Add((UbicacionInventario.BodegaCentralId, "Bodega central", true));

        if (filterLoc.Length == 0 || !UbicacionInventario.EsBodega(filterLoc))
        {
            var branches = await db.Sucursales.AsNoTracking()
                .Where(s => s.Activa && (filterLoc.Length == 0 || s.Id == filterLoc))
                .OrderBy(s => s.Nombre)
                .Select(s => new { s.Id, s.Nombre })
                .ToListAsync(ct);
            locations.AddRange(branches.Select(b => (b.Id, b.Nombre, false)));
        }

        if (locations.Count == 0) return [];

        var locIds = locations.Select(l => l.Id).ToArray();
        var customMins = await db.MinimosUbicacion.AsNoTracking()
            .Where(m => locIds.Contains(m.UbicacionId))
            .ToListAsync(ct);
        var customMap = customMins.ToDictionary(m => (m.UbicacionId, m.ProductoId), m => m.StockMinimo);

        var products = await db.Productos.AsNoTracking()
            .Where(p => p.Activo && p.Tipo != "Transformado")
            .Select(p => new { p.Id, p.Nombre, Codigo = p.Codigo ?? "", p.Unidad, p.Tipo, p.StockMinimo })
            .ToListAsync(ct);

        var controles = locations.Any(l => l.EsBodega)
            ? await db.ProductosBodega.AsNoTracking().ToDictionaryAsync(p => p.ProductoId, ct)
            : new Dictionary<string, InventarioBodegaProducto>();
        var bodegaStocks = locations.Any(l => l.EsBodega)
            ? await db.ExistenciasBodega.AsNoTracking().ToDictionaryAsync(x => x.ProductoId, x => x.Cantidad - x.CantidadEncargo, ct)
            : new Dictionary<string, decimal>();

        var branchIds = locations.Where(l => !l.EsBodega).Select(l => l.Id).ToArray();
        var branchStocks = branchIds.Length == 0
            ? new Dictionary<(string, string), decimal>()
            : await db.ExistenciasInventario.AsNoTracking()
                .Where(x => branchIds.Contains(x.SucursalId))
                .ToDictionaryAsync(x => (x.SucursalId, x.ProductoId), x => x.Cantidad, ct);

        var alerts = new List<AlertaStockUbicacion>();
        foreach (var loc in locations)
        {
            foreach (var p in products)
            {
                var control = loc.EsBodega ? controles.GetValueOrDefault(p.Id) : null;
                if (loc.EsBodega && !ReglasBodegaCentral.EstaHabilitadoEnBodega(p.Tipo, control?.Habilitado)) continue;
                var hasCustom = customMap.TryGetValue((loc.Id, p.Id), out var customMin);
                var min = hasCustom ? customMin : p.StockMinimo;
                if (min <= 0m) continue;

                var qty = loc.EsBodega
                    ? bodegaStocks.GetValueOrDefault(p.Id, 0m)
                    : branchStocks.GetValueOrDefault((loc.Id, p.Id), 0m);

                if (qty <= min)
                {
                    alerts.Add(new AlertaStockUbicacion(loc.Id, loc.Nombre, p.Id, p.Nombre, p.Codigo, string.IsNullOrWhiteSpace(control?.UnidadBase) ? p.Unidad : control!.UnidadBase, qty, min, hasCustom));
                }
            }
        }

        return alerts.OrderBy(a => a.Existencia - a.Minimo).ThenBy(a => a.Ubicacion).ThenBy(a => a.Producto).Take(200).ToArray();
    }

    public async Task<IReadOnlyList<LoteBodegaFila>> ListarLotesBodegaAsync(string? productoId, bool soloConSaldo, CancellationToken ct)
    {
        var query = from l in db.LotesBodega.AsNoTracking()
                    join p in db.Productos.AsNoTracking() on l.ProductoId equals p.Id
                    select new { l, p.Nombre, Codigo = p.Codigo ?? "",
                        Unidad = db.ProductosBodega.Where(bp => bp.ProductoId == p.Id && bp.UnidadBase != "")
                            .Select(bp => bp.UnidadBase).FirstOrDefault() ?? p.Unidad };

        if (!string.IsNullOrWhiteSpace(productoId))
            query = query.Where(x => x.l.ProductoId == productoId);
        if (soloConSaldo)
            query = query.Where(x => x.l.CantidadDisponible > 0m);

        var raw = await query
            .OrderBy(x => x.l.FechaVencimiento == null)
            .ThenBy(x => x.l.FechaVencimiento)
            .ThenBy(x => x.l.Id)
            .ToListAsync(ct);

        var hoy = FechaOperativa.Hoy;
        return raw.Select(x =>
        {
            var (estado, dias) = ReglasBodegaCentral.EvaluarVencimientoLote(x.l.FechaVencimiento, hoy);
            return new LoteBodegaFila(
                x.l.Id,
                x.l.ProductoId,
                x.Nombre,
                x.Codigo,
                x.Unidad,
                x.l.CodigoLote,
                x.l.FechaVencimiento,
                x.l.CantidadInicial,
                x.l.CantidadDisponible,
                x.l.CostoUnitario,
                x.l.CompraId,
                estado,
                dias);
        }).ToArray();
    }

    public Task<string> RegistrarAjusteBodegaAsync(RegistrarAjusteBodegaDatos datos, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(() => RegistrarAjusteBodegaTxAsync(datos, actor, ct), ct);

    private async Task<string> RegistrarAjusteBodegaTxAsync(RegistrarAjusteBodegaDatos datos, ActorInventario actor, CancellationToken ct)
    {
        var esSalidaJustificada = !string.IsNullOrWhiteSpace(datos.SubtipoSalida);
        var subtipoSalida = esSalidaJustificada ? ReglasBodegaCentral.NormalizarSubtipoSalida(datos.SubtipoSalida) : "";
        if (esSalidaJustificada)
        {
            ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "registrar salidas justificadas de bodega");
            if (datos.CantidadDelta >= 0m)
                throw new InvalidOperationException("Las salidas justificadas deben restar existencia.");
        }
        else if (datos.CantidadDelta < 0m)
            ReglasBodegaCentral.ExigirSuperadmin(actor, "registrar salidas o ajustes negativos de bodega");
        else
            ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "registrar entradas o ajustes de bodega");

        if (!Guid.TryParse(datos.OperacionId, out var opGuid) || opGuid == Guid.Empty)
            throw new InvalidOperationException("Identificador de operación inválido.");
        var operationId = opGuid.ToString("D");

        if (datos.CantidadDelta == 0m || Math.Abs(datos.CantidadDelta) > ReglasBodegaCentral.MaximoCantidad || decimal.Round(datos.CantidadDelta, 3) != datos.CantidadDelta)
            throw new InvalidOperationException("La cantidad del ajuste debe ser distinta de cero con hasta tres decimales.");

        var motivo = (datos.Motivo ?? "").Trim();
        if (motivo.Length is 0 or > 300)
            throw new InvalidOperationException("Indica un motivo obligatorio de hasta 300 caracteres.");

        var (qtyAbsBase, presNombre, qtyPres, factorConv) = await ResolverEmpaqueAsync(
            datos.ProductoId, Math.Abs(datos.CantidadDelta), datos.PresentacionId, paraDespacho: false, ct, datos.ContenidoReal);
        var deltaBase = datos.CantidadDelta < 0m ? -qtyAbsBase : qtyAbsBase;

        var requestHash = HashObjeto(new
        {
            datos.ProductoId,
            datos.CostoEntrada, datos.ContenidoReal, qtyPres,
            delta = deltaBase.ToString("0.000", CultureInfo.InvariantCulture),
            motivo,
            datos.LoteId,
            datos.PresentacionId,
            subtipoSalida,
            lote = (datos.CodigoLote ?? "").Trim().ToUpperInvariant(),
            venc = datos.FechaVencimiento?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? ""
        });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var prior = await db.MovimientosBodega.AsNoTracking()
            .Where(m => m.OperacionId == operationId)
            .Select(m => m.SolicitudHash)
            .FirstOrDefaultAsync(ct);
        if (prior is not null)
            return DevolverSiCoincide(prior, requestHash, operationId);

        var prod = await db.Productos.FromSqlInterpolated($"SELECT * FROM productos WHERE id={datos.ProductoId} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (prod is null || !prod.Activo)
            throw new InvalidOperationException("El producto no existe o está inactivo.");

        var stock = await db.ExistenciasBodega
            .FromSqlInterpolated($"SELECT * FROM inventario_bodega_existencias WHERE producto_id={prod.Id} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        // Nunca se usa el costo de referencia del catálogo: sin costo, la entrada va al promedio vigente o queda pendiente.
        decimal? costoEntradaBase = null;
        if (datos.CostoEntrada is decimal precio)
        {
            if (deltaBase <= 0m || precio <= 0m || decimal.Round(precio, 4) != precio)
                throw new InvalidOperationException("El costo de entrada debe ser positivo con hasta cuatro decimales.");
            // Empaque fijo: costo por presentación. Empaque variable: costo por unidad de control (peso real).
            costoEntradaBase = string.IsNullOrWhiteSpace(datos.ContenidoReal)
                    ? ReglasBodegaCentral.CalcularCostoUnitarioBase(precio, factorConv ?? 1m)
                    : precio;
            if (costoEntradaBase <= 0m) throw new InvalidOperationException("El costo base es inferior a la precisión permitida.");
        }
        var costoEfectivo = 0m;
        var sinCosto = 0m;
        var pendientePrimero = true;
        var before = stock?.Cantidad ?? 0m;
        var after = decimal.Round(before + deltaBase, 3, MidpointRounding.AwayFromZero);
        if (after < 0m)
            throw new InvalidOperationException($"El ajuste excede la existencia disponible en bodega ({before:0.###}).");
        if (after > ReglasBodegaCentral.MaximoCantidad)
            throw new InvalidOperationException("La existencia resultante supera el rango permitido.");

        var now = DateTime.UtcNow;
        if (stock is null)
        {
            stock = new InventarioBodegaExistencia { ProductoId = prod.Id, Cantidad = 0m, UpdatedAt = now };
            db.ExistenciasBodega.Add(stock);
        }
        if (deltaBase > 0m) (costoEfectivo, sinCosto) = ReglasBodegaCentral.AplicarEntradaCentral(stock, before, deltaBase, costoEntradaBase);
        stock.Cantidad = after;
        stock.UpdatedAt = now;

        if (deltaBase > 0m && (!string.IsNullOrWhiteSpace(datos.CodigoLote) || datos.FechaVencimiento.HasValue))
        {
            var code = string.IsNullOrWhiteSpace(datos.CodigoLote)
                ? $"AJ-{FechaOperativa.Hoy:yyyyMMdd}-{operationId[..4].ToUpperInvariant()}"
                : datos.CodigoLote.Trim();
            db.LotesBodega.Add(new InventarioBodegaLote
            {
                ProductoId = prod.Id,
                CodigoLote = code,
                FechaVencimiento = datos.FechaVencimiento,
                CantidadInicial = deltaBase,
                CantidadDisponible = deltaBase,
                CostoUnitario = costoEfectivo,
                CostoPendiente = sinCosto > 0m,
                ActorUid = actor.Uid,
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        else if (deltaBase < 0m && datos.LoteId.HasValue)
        {
            var lote = await db.LotesBodega
                .FromSqlInterpolated($"SELECT * FROM inventario_bodega_lotes WHERE id={datos.LoteId.Value} FOR UPDATE")
                .SingleOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("El lote indicado no existe.");
            if (lote.ProductoId != prod.Id)
                throw new InvalidOperationException("El lote seleccionado no corresponde al producto.");
            var salida = Math.Abs(deltaBase);
            if (lote.CompraId != null && stock.CantidadEncargo > 0m)
            {
                var protegido = await db.CapasEncargo.Where(x => x.CompraId == lote.CompraId && x.ProductoId == prod.Id)
                    .SumAsync(x => (decimal?)x.Cantidad, ct) ?? 0m;
                var saldoCompra = await db.LotesBodega.Where(x => x.CompraId == lote.CompraId && x.ProductoId == prod.Id)
                    .SumAsync(x => (decimal?)x.CantidadDisponible, ct) ?? 0m;
                if (protegido > 0m && salida > saldoCompra - protegido)
                    throw new InvalidOperationException("El lote tiene cantidades reservadas. Revisa la asignación en Encargos.");
            }
            if (salida > lote.CantidadDisponible)
                throw new InvalidOperationException($"El lote «{lote.CodigoLote}» solo tiene {lote.CantidadDisponible:0.###} disponibles.");
            lote.CantidadDisponible = decimal.Round(lote.CantidadDisponible - salida, 3, MidpointRounding.AwayFromZero);
            lote.UpdatedAt = now;
            // Con lote indicado, la salida sigue la naturaleza del lote: pendiente o valorizado.
            pendientePrimero = lote.CostoPendiente;
        }
        else if (deltaBase < 0m)
        {
            var activeLots = await db.LotesBodega
                .FromSqlInterpolated($"SELECT * FROM inventario_bodega_lotes WHERE producto_id={prod.Id} AND cantidad_disponible > 0 ORDER BY fecha_vencimiento ASC NULLS LAST, id ASC FOR UPDATE")
                .ToListAsync(ct);
            if (subtipoSalida is "Danado" or "Vencido" && activeLots.Sum(l => l.CantidadDisponible) > after)
                throw new InvalidOperationException("Selecciona el lote afectado para conservar su trazabilidad.");
            var lotMap = activeLots.ToDictionary(l => l.Id);
            var deductions = ReglasBodegaCentral.CalcularDescuentoExcedenteLotesFefo(
                after, activeLots.Select(l => (l.Id, l.CantidadDisponible)).ToArray());
            foreach (var (lotId, qtyOut) in deductions)
            {
                var l = lotMap[lotId];
                if (l.CompraId != null && stock.CantidadEncargo > 0m &&
                    await db.CapasEncargo.AnyAsync(c => c.ProductoId == prod.Id && c.CompraId == l.CompraId && c.Cantidad > 0, ct))
                    throw new InvalidOperationException("El ajuste afecta lotes reservados. Selecciona un lote con saldo libre.");
                l.CantidadDisponible = decimal.Round(l.CantidadDisponible - qtyOut, 3, MidpointRounding.AwayFromZero);
                l.UpdatedAt = now;
            }
        }

        if (deltaBase < 0m)
        {
            // Sin lote, ajustes, daños y vencimientos consumen primero la parte pendiente de valorización.
            sinCosto = ReglasBodegaCentral.AplicarSalidaCentral(stock, before, -deltaBase, pendientePrimero);
            costoEfectivo = -deltaBase > sinCosto ? stock.CostoPromedio : 0m;
        }

        if (subtipoSalida is "Danado" or "Vencido")
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO inventario_bodega_retenciones(operacion,producto_id,clase,cantidad,pendiente,costo,motivo,lote_id,usuario,cantidad_sin_costo,sin_costo_pendiente)
                VALUES ({operationId},{prod.Id},{subtipoSalida},{-deltaBase},{-deltaBase},{costoEfectivo},{motivo},{datos.LoteId},{actor.Uid},{sinCosto},{sinCosto})
                """,ct);
        }

        var tipoMov = esSalidaJustificada ? "SalidaJustificada" : "Ajuste";
        var refMov = esSalidaJustificada
            ? $"SALIDA:{subtipoSalida.ToUpperInvariant()}:{operationId[..6].ToUpperInvariant()}"
            : $"AJUSTE:{operationId[..8].ToUpperInvariant()}";

        db.MovimientosBodega.Add(new InventarioBodegaMovimiento
        {
            ProductoId = prod.Id,
            Tipo = tipoMov,
            Cantidad = deltaBase,
            ExistenciaAnterior = before,
            ExistenciaPosterior = after,
            CostoUnitario = costoEfectivo,
            CantidadSinCosto = sinCosto,
            Referencia = refMov,
            Observacion = motivo,
            PresentacionNombre = presNombre,
            CantidadPresentacion = qtyPres,
            FactorConversion = factorConv,
            SubtipoSalida = subtipoSalida,
            ActorUid = actor.Uid,
            OperacionId = operationId,
            SolicitudHash = requestHash,
            CreatedAt = now
        });

        var accionAudit = esSalidaJustificada
            ? $"Salida justificada ({ReglasBodegaCentral.EtiquetaSubtipoSalida(subtipoSalida)})"
            : "Ajuste autorizado de bodega";
        AddAudit(accionAudit, esSalidaJustificada ? "InventarioBodegaSalida" : "InventarioBodegaAjuste", operationId, actor,
            $"{(esSalidaJustificada ? ReglasBodegaCentral.EtiquetaSubtipoSalida(subtipoSalida) : "Ajuste")} de {prod.Nombre} ({deltaBase:+0.###;-0.###;0}): {before:0.###} -> {after:0.###}. Motivo: {motivo}",
            new { prod.Id, before, delta = deltaBase, after, costoEfectivo, sinCosto, pendienteResultante = stock.CantidadPendiente, costoPromedio = stock.CostoPromedio, datos.CostoEntrada, datos.ContenidoReal, motivo, datos.LoteId, subtipoSalida, presNombre, qtyPres, factorConv }, "/inventario/traslados");

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return operationId;
    }

    public async Task<TrasladoProductoOpcion> CrearProductoRapidoBodegaAsync(CrearProductoRapidoCargaDatos datos, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "crear productos rápidos en bodega");
        var clean = ReglasCargaInventario.ValidarProductoRapido(datos);

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            if (clean.Categoria.Length > 0)
            {
                var catExiste = await db.CategoriasProducto.AsNoTracking()
                    .AnyAsync(c => c.Activa && c.Nombre.Trim().ToLower() == clean.Categoria.ToLower(), ct);
                if (!catExiste)
                    throw new InvalidOperationException($"La categoría «{clean.Categoria}» no existe o no está activa.");
            }
            if (await db.Productos.AsNoTracking().AnyAsync(p => p.Nombre.Trim().ToLower() == clean.Nombre.ToLower(), ct))
                throw new InvalidOperationException($"Ya existe un producto con el nombre «{clean.Nombre}».");
            if (clean.Codigo.Length > 0 && await db.Productos.AsNoTracking().AnyAsync(p => (p.Codigo ?? "").Trim().ToUpper() == clean.Codigo, ct))
                throw new InvalidOperationException($"El código «{clean.Codigo}» ya está asignado a otro producto.");
            if (clean.CodigoBarras.Length > 0 && await db.Productos.AsNoTracking().AnyAsync(p => (p.CodigoBarras ?? "").Trim() == clean.CodigoBarras, ct))
                throw new InvalidOperationException($"El SKU/código de barras «{clean.CodigoBarras}» ya está asignado a otro producto.");

            var now = DateTime.UtcNow;
            var product = new Producto
            {
                Id = Guid.NewGuid().ToString(),
                Nombre = clean.Nombre,
                Unidad = clean.Unidad,
                Categoria = clean.Categoria,
                Codigo = clean.Codigo,
                CodigoBarras = clean.CodigoBarras,
                PrecioVenta = 0m,
                CostoUnitario = clean.CostoUnitario,
                StockMinimo = 0m,
                Vendible = false,
                Activo = true,
                Tipo = clean.Tipo,
                RequiereCocina = false,
                UpdatedAt = now,
                CreatedByJson = JsonSerializer.Serialize(new { uid = actor.Uid, username = actor.Nombre, origen = "alta-rapida-bodega-central" })
            };
            db.Productos.Add(product);
            await db.SaveChangesAsync(ct);
            db.ProductosBodega.Add(new InventarioBodegaProducto
            {
                ProductoId = product.Id,
                Habilitado = true,
                CategoriaBodega = clean.Categoria,
                UnidadBase = clean.Unidad,
                CostoUnitarioBodega = clean.CostoUnitario,
                ActualizadoPor = actor.Uid,
                CreatedAt = now,
                UpdatedAt = now
            });
            if (!string.IsNullOrWhiteSpace(datos.TomaBodegaId))
            {
                var toma = await db.TomasInventario.FromSqlInterpolated(
                    $"SELECT * FROM inventario_tomas WHERE id={datos.TomaBodegaId} FOR UPDATE").SingleOrDefaultAsync(ct);
                if (toma is null || !UbicacionInventario.EsBodega(toma.SucursalId) || toma.Estado != "En proceso")
                    throw new InvalidOperationException("La toma de Bodega Central ya no está disponible.");
                ReglasConteoInventario.Autorizar(toma.SucursalId, actor);
                if (!AperturaCentral.EsInicial(toma))
                    db.TomasInventarioItems.Add(new TomaInventarioItem {
                    TomaId = toma.Id, SucursalId = toma.SucursalId, ProductoId = product.Id,
                    Nombre = product.Nombre, Unidad = clean.Unidad, Categoria = clean.Categoria, Referencia = 0m, VersionStock = "0" });
                AddAudit("Agregar producto a toma", "InventarioToma", toma.Id, actor, product.Nombre,
                    new { toma.Id, producto = product.Id }, "/inventario/traslados");
            }
            AddAudit("Crear producto rápido desde bodega", "Producto", product.Id, actor,
                $"Producto rápido creado desde Bodega central: {product.Nombre}",
                new { product.Id, product.Nombre, product.Tipo, product.Unidad, product.CostoUnitario }, "/inventario/traslados");

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new TrasladoProductoOpcion(product.Id, product.Nombre, product.Codigo ?? "", product.Unidad, 0m, product.CostoUnitario);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new InvalidOperationException("El nombre, código o SKU ya pertenece a otro producto existente.", ex);
        }
    }

    // ========================================================================
    // 3. Pedidos de abastecimiento de sucursales
    // ========================================================================
    public async Task<string> CrearPedidoAsync(CrearPedidoDatos datos, ActorInventario actor, CancellationToken ct)
    {
        var branchId = ReglasBodegaCentral.ResolverSucursalParaPedido(datos.SucursalId, actor);
        if (!await db.Sucursales.AsNoTracking().AnyAsync(s => s.Id == branchId && s.Activa, ct))
            throw new InvalidOperationException("La sucursal seleccionada no existe o está inactiva.");

        var items = (datos.Items ?? []).ToArray();
        if (items.Length is < 1 or > 200)
            throw new InvalidOperationException("Agrega entre 1 y 200 productos al pedido.");
        if (items.Any(x => string.IsNullOrWhiteSpace(x.ProductoId) || x.Cantidad <= 0m || x.Cantidad > ReglasBodegaCentral.MaximoCantidad || decimal.Round(x.Cantidad, 3) != x.Cantidad))
            throw new InvalidOperationException("Cada producto requiere una cantidad positiva con hasta tres decimales.");
        if (items.Select(x => (x.ProductoId, x.PresentacionId)).Distinct().Count() != items.Length)
            throw new InvalidOperationException("No repitas el mismo producto con la misma presentación en el pedido.");

        var obs = (datos.Observacion ?? "").Trim();
        if (obs.Length > 300) throw new InvalidOperationException("La observación no puede exceder 300 caracteres.");

        var productIds = items.Select(x => x.ProductoId).Distinct(StringComparer.Ordinal).ToArray();
        var activeCount = await db.Productos.AsNoTracking().CountAsync(p => productIds.Contains(p.Id) && p.Activo, ct);
        if (activeCount != productIds.Length)
            throw new InvalidOperationException("Uno o más productos no existen o están inactivos.");

        var now = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var pedidoId = (actor.PedidoDesdePos ? datos.OperacionPos : null)?.ToString("N") ?? Guid.NewGuid().ToString("N");
        if (actor.PedidoDesdePos && await db.PedidosInventario.AsNoTracking().SingleOrDefaultAsync(p => p.Id == pedidoId, ct) is { } anterior)
        {
            if (anterior.SolicitadoPor != actor.Uid || anterior.SucursalId != branchId) throw new UnauthorizedAccessException();
            var lineas = await db.PedidosInventarioItems.AsNoTracking().Where(i => i.PedidoId == pedidoId)
                .Select(i => i.ProductoId).ToListAsync(ct);
            if (!string.Equals(anterior.Observacion, obs, StringComparison.OrdinalIgnoreCase) || lineas.Count != items.Length
                || !lineas.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(items.Select(i => i.ProductoId).OrderBy(x => x, StringComparer.Ordinal)))
                throw new InvalidOperationException("El pedido ya fue enviado con otros datos. Revisa el historial antes de continuar.");
            return pedidoId;
        }
        var folio = await GenerarSiguienteFolioPedidoAsync(ct);
        var pedido = new InventarioPedido
        {
            Id = pedidoId,
            Folio = folio,
            SucursalId = branchId,
            Estado = "Solicitado",
            Observacion = obs,
            MotivoCierre = "",
            SolicitadoPor = actor.Uid,
            CreadoAt = now,
            ActualizadoAt = now
        };

        db.PedidosInventario.Add(pedido);
        await db.SaveChangesAsync(ct);

        var resolvedItems = new List<(string ProductoId, decimal QtyBase, string PresNombre, decimal? QtyPres, decimal? Factor)>(items.Length);
        foreach (var item in items)
        {
            var (qtyBase, presNombre, qtyPres, factor) = await ResolverEmpaqueAsync(item.ProductoId, item.Cantidad, item.PresentacionId, paraDespacho: true, ct);
            resolvedItems.Add((item.ProductoId, qtyBase, presNombre, qtyPres, factor));
        }

        foreach (var item in resolvedItems)
        {
            db.PedidosInventarioItems.Add(new InventarioPedidoItem
            {
                PedidoId = pedido.Id,
                ProductoId = item.ProductoId,
                CantidadSolicitada = item.QtyBase,
                CantidadAprobada = null,
                CantidadDespachada = 0m,
                PresentacionNombre = item.PresNombre,
                CantidadPresentacion = item.QtyPres,
                FactorConversion = item.Factor
            });
        }

        AddAudit("Crear pedido de abastecimiento", "InventarioPedido", pedido.Id, actor,
            $"Pedido {pedido.Folio} creado para sucursal {branchId} con {items.Length} producto(s).",
            new { pedido.Id, pedido.Folio, branchId, productos = items.Length }, "/inventario/abastecimiento");

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return pedido.Id;
    }

    public async Task EditarPedidoAsync(EditarPedidoDatos datos, ActorInventario actor, CancellationToken ct)
    {
        var items = (datos.Items ?? []).ToArray();
        if (items.Length is < 1 or > 200)
            throw new InvalidOperationException("Agrega entre 1 y 200 productos al pedido.");
        if (items.Any(x => string.IsNullOrWhiteSpace(x.ProductoId) || x.Cantidad <= 0m || x.Cantidad > ReglasBodegaCentral.MaximoCantidad || decimal.Round(x.Cantidad, 3) != x.Cantidad))
            throw new InvalidOperationException("Cada producto requiere una cantidad positiva con hasta tres decimales.");
        if (items.Select(x => (x.ProductoId, x.PresentacionId)).Distinct().Count() != items.Length)
            throw new InvalidOperationException("No repitas el mismo producto con la misma presentación en el pedido.");

        var obs = (datos.Observacion ?? "").Trim();
        if (obs.Length > 300) throw new InvalidOperationException("La observación no puede exceder 300 caracteres.");

        var productIds = items.Select(x => x.ProductoId).Distinct(StringComparer.Ordinal).ToArray();
        var activeCount = await db.Productos.AsNoTracking().CountAsync(p => productIds.Contains(p.Id) && p.Activo, ct);
        if (activeCount != productIds.Length)
            throw new InvalidOperationException("Uno o más productos no existen o están inactivos.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var pedido = await db.PedidosInventario
            .FromSqlInterpolated($"SELECT * FROM inventario_pedidos WHERE id={datos.PedidoId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Pedido no encontrado.");

        ReglasBodegaCentral.ValidarEdicionPedido(pedido.Estado, pedido.SucursalId, actor);

        var hasTransfers = await db.TrasladosInventario.AsNoTracking()
            .AnyAsync(t => t.PedidoId == pedido.Id && t.Estado != "Cancelado", ct);
        if (hasTransfers)
            throw new InvalidOperationException("Este pedido ya tiene traslados vinculados y no puede editarse.");

        var existingItems = await db.PedidosInventarioItems
            .Where(i => i.PedidoId == pedido.Id)
            .ToListAsync(ct);
        if (existingItems.Any(i => i.CantidadDespachada > 0m))
            throw new InvalidOperationException("Este pedido ya tiene cantidades despachadas y no puede editarse.");

        var prevLines = existingItems.Count;
        var prevUnits = existingItems.Sum(i => i.CantidadSolicitada);
        // Sin cantidades despachadas ni traslados: las líneas se reemplazan completas. Un producto puede repetirse con
        // presentaciones distintas; cada línea conserva su presentación, factor y cantidad en unidad base.
        var nuevas = new List<InventarioPedidoItem>(items.Length);
        foreach (var item in items)
        {
            var resolved = await ResolverEmpaqueAsync(item.ProductoId, item.Cantidad, item.PresentacionId, paraDespacho: true, ct);
            nuevas.Add(new InventarioPedidoItem
            {
                PedidoId = pedido.Id,
                ProductoId = item.ProductoId,
                CantidadSolicitada = resolved.QtyBase,
                PresentacionNombre = resolved.PresNombre,
                CantidadPresentacion = resolved.QtyPres,
                FactorConversion = resolved.Factor,
                CantidadAprobada = null,
                CantidadDespachada = 0m
            });
        }
        if (nuevas.GroupBy(x => (x.ProductoId, x.PresentacionNombre)).Any(g => g.Count() > 1))
            throw new InvalidOperationException("No repitas el mismo producto con la misma presentación en el pedido.");
        db.PedidosInventarioItems.RemoveRange(existingItems);
        await db.SaveChangesAsync(ct);
        db.PedidosInventarioItems.AddRange(nuevas);

        var now = DateTime.UtcNow;
        pedido.Observacion = obs;
        pedido.EditadoPor = actor.Uid;
        pedido.EditadoAt = now;
        pedido.ActualizadoAt = now;

        AddAudit("Editar pedido de abastecimiento", "InventarioPedido", pedido.Id, actor,
            $"Pedido {pedido.Folio} editado antes de aprobación ({prevLines} -> {items.Length} líneas, {prevUnits:0.###} -> {items.Sum(x => x.Cantidad):0.###} uds).",
            new { pedido.Id, pedido.Folio, pedido.SucursalId, lineasAntes = prevLines, lineasDespues = items.Length }, "/inventario/abastecimiento");

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<string> ObtenerProximoFolioPedidoAsync(CancellationToken ct)
    {
        var hasSeq = (await db.Database.SqlQueryRaw<int>(
            "SELECT CASE WHEN to_regclass('inventario_pedidos_folio_seq') IS NOT NULL THEN 1 ELSE 0 END AS \"Value\"")
            .ToListAsync(ct)).FirstOrDefault() == 1;

        if (hasSeq)
        {
            var nextPreview = (await db.Database.SqlQueryRaw<long>(
                "SELECT CASE WHEN is_called THEN last_value + 1 ELSE last_value END AS \"Value\" FROM inventario_pedidos_folio_seq")
                .ToListAsync(ct)).FirstOrDefault();
            if (nextPreview > 0)
                return ReglasBodegaCentral.FormatearFolioIncrementalPedido(nextPreview);
        }

        var count = await db.PedidosInventario.AsNoTracking().LongCountAsync(ct);
        return ReglasBodegaCentral.FormatearFolioIncrementalPedido(count + 1);
    }

    private async Task<string> GenerarSiguienteFolioPedidoAsync(CancellationToken ct)
    {
        var hasSeq = (await db.Database.SqlQueryRaw<int>(
            "SELECT CASE WHEN to_regclass('inventario_pedidos_folio_seq') IS NOT NULL THEN 1 ELSE 0 END AS \"Value\"")
            .ToListAsync(ct)).FirstOrDefault() == 1;

        if (hasSeq)
        {
            for (var attempt = 0; attempt < 20; attempt++)
            {
                var nextNum = (await db.Database.SqlQueryRaw<long>(
                    "SELECT nextval('inventario_pedidos_folio_seq') AS \"Value\"")
                    .ToListAsync(ct)).Single();
                var candidate = ReglasBodegaCentral.FormatearFolioIncrementalPedido(nextNum);
                if (!await db.PedidosInventario.AsNoTracking().AnyAsync(p => p.Folio == candidate, ct))
                    return candidate;
            }
        }

        var folios = await db.PedidosInventario.AsNoTracking().Select(p => p.Folio).ToListAsync(ct);
        long maxNum = folios.Count;
        foreach (var f in folios)
        {
            if (f.StartsWith("PED-", StringComparison.OrdinalIgnoreCase)
                && long.TryParse(f.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                && parsed > maxNum)
            {
                maxNum = parsed;
            }
        }
        var fallback = maxNum + 1;
        while (folios.Contains(ReglasBodegaCentral.FormatearFolioIncrementalPedido(fallback), StringComparer.OrdinalIgnoreCase))
            fallback++;
        return ReglasBodegaCentral.FormatearFolioIncrementalPedido(fallback);
    }

    public async Task<IReadOnlyList<PedidoResumenFila>> ListarPedidosAsync(FiltroPedidos filtro, ActorInventario actor, CancellationToken ct)
    {
        var query = from p in db.PedidosInventario.AsNoTracking()
                    join s in db.Sucursales.AsNoTracking() on p.SucursalId equals s.Id
                    join u1 in db.Usuarios.AsNoTracking() on p.SolicitadoPor equals u1.Uid into u1g
                    from sol in u1g.DefaultIfEmpty()
                    join u2 in db.Usuarios.AsNoTracking() on p.RevisadoPor equals u2.Uid into u2g
                    from rev in u2g.DefaultIfEmpty()
                    join u3 in db.Usuarios.AsNoTracking() on p.EditadoPor equals u3.Uid into u3g
                    from ed in u3g.DefaultIfEmpty()
                    select new { p, Sucursal = s.Nombre, Sol = sol != null ? sol.Username : "Usuario", Rev = rev != null ? rev.Username : null, Ed = ed != null ? ed.Username : null };

        if (actor.PedidoDesdePos || actor.Rol is "admin" or "encargado" or "abastecimiento")
        {
            if (string.IsNullOrWhiteSpace(actor.SucursalId)) return [];
            query = query.Where(x => x.p.SucursalId == actor.SucursalId);
        }
        else if (actor.Rol is not ("superadmin" or "inventario"))
        {
            throw new UnauthorizedAccessException("No tienes permiso para consultar pedidos.");
        }
        else if (!string.IsNullOrWhiteSpace(filtro.SucursalId) && filtro.SucursalId != "all")
        {
            query = query.Where(x => x.p.SucursalId == filtro.SucursalId);
        }

        if (!string.IsNullOrWhiteSpace(filtro.Estado))
            query = query.Where(x => x.p.Estado == filtro.Estado.Trim());

        if (!string.IsNullOrWhiteSpace(filtro.Buscar))
        {
            var pat = $"%{filtro.Buscar.Trim()}%";
            query = query.Where(x => EF.Functions.ILike(x.p.Folio, pat) || EF.Functions.ILike(x.Sucursal, pat) || EF.Functions.ILike(x.p.Observacion, pat));
        }

        if (filtro.Desde.HasValue)
        {
            var fromUtc = DateTime.SpecifyKind(filtro.Desde.Value.ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            query = query.Where(x => x.p.CreadoAt >= fromUtc);
        }
        if (filtro.Hasta.HasValue)
        {
            var toUtc = DateTime.SpecifyKind(filtro.Hasta.Value.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            query = query.Where(x => x.p.CreadoAt < toUtc);
        }

        var rows = await query.OrderByDescending(x => x.p.CreadoAt).Take(120).ToListAsync(ct);
        if (rows.Count == 0) return [];

        var ids = rows.Select(x => x.p.Id).ToArray();
        var itemStats = await db.PedidosInventarioItems.AsNoTracking()
            .Where(i => ids.Contains(i.PedidoId))
            .GroupBy(i => i.PedidoId)
            .Select(g => new { g.Key, Count = g.Count(), Sol = g.Sum(x => x.CantidadSolicitada), Desp = g.Sum(x => x.CantidadDespachada),
                PorDespachar = g.Sum(x => (x.CantidadAprobada ?? x.CantidadSolicitada) > x.CantidadDespachada ? (x.CantidadAprobada ?? x.CantidadSolicitada) - x.CantidadDespachada : 0m) })
            .ToDictionaryAsync(x => x.Key, ct);
        // Decisión 06: tránsito, recibido y diferencias por conciliar de cada pedido.
        var situaciones = await SituacionPedidosAsync(ids, ct);

        return rows.Select(x =>
        {
            var st = itemStats.GetValueOrDefault(x.p.Id);
            var sit = situaciones.GetValueOrDefault(x.p.Id);
            return new PedidoResumenFila(
                x.p.Id, x.p.Folio, x.p.SucursalId, x.Sucursal, x.p.Estado, x.p.Observacion, x.p.MotivoCierre,
                x.Sol, x.Rev, x.p.CreadoAt, x.p.ActualizadoAt,
                st?.Count ?? 0, st?.Sol ?? 0m, st?.Desp ?? 0m,
                x.Ed, x.p.EditadoAt,
                sit?.Values.Sum(v => v.EnTransito) ?? 0m, sit?.Values.Sum(v => v.Recibido) ?? 0m, sit?.Values.Sum(v => v.PorConciliar) ?? 0m,
                st?.PorDespachar ?? 0m);
        }).ToArray();
    }

    public async Task<PedidoDetalle?> ObtenerPedidoAsync(string pedidoId, ActorInventario actor, CancellationToken ct)
    {
        var row = await (from p in db.PedidosInventario.AsNoTracking()
                         where p.Id == pedidoId
                         join s in db.Sucursales.AsNoTracking() on p.SucursalId equals s.Id
                         join u1 in db.Usuarios.AsNoTracking() on p.SolicitadoPor equals u1.Uid into u1g
                         from sol in u1g.DefaultIfEmpty()
                         join u2 in db.Usuarios.AsNoTracking() on p.RevisadoPor equals u2.Uid into u2g
                         from rev in u2g.DefaultIfEmpty()
                         join u3 in db.Usuarios.AsNoTracking() on p.EditadoPor equals u3.Uid into u3g
                         from ed in u3g.DefaultIfEmpty()
                         select new { p, Sucursal = s.Nombre, Sol = sol != null ? sol.Username : "Usuario", Rev = rev != null ? rev.Username : null, Ed = ed != null ? ed.Username : null })
            .SingleOrDefaultAsync(ct);

        if (row is null) return null;

        if ((actor.PedidoDesdePos || actor.Rol is "admin" or "encargado" or "abastecimiento") && row.p.SucursalId != actor.SucursalId)
            throw new UnauthorizedAccessException("Solo puedes consultar pedidos de tu sucursal.");
        if (!actor.PedidoDesdePos && actor.Rol is not ("superadmin" or "inventario" or "admin" or "encargado" or "abastecimiento"))
            throw new UnauthorizedAccessException("No tienes permiso para consultar pedidos.");

        var items = await (from i in db.PedidosInventarioItems.AsNoTracking()
                           where i.PedidoId == pedidoId
                           join prod in db.Productos.AsNoTracking() on i.ProductoId equals prod.Id
                           join bp0 in db.ProductosBodega.AsNoTracking() on i.ProductoId equals bp0.ProductoId into bpg
                           from bp in bpg.DefaultIfEmpty()
                           join st0 in db.ExistenciasBodega.AsNoTracking() on i.ProductoId equals st0.ProductoId into stg
                           from st in stg.DefaultIfEmpty()
                           orderby prod.Nombre
                           select new
                           {
                               i.Id,
                               i.ProductoId,
                               prod.Nombre,
                               Codigo = prod.Codigo ?? "",
                               Unidad = bp != null && bp.UnidadBase != "" ? bp.UnidadBase : prod.Unidad,
                               PresentacionNombre = i.PresentacionNombre != "" ? i.PresentacionNombre : (prod.PresentacionNombre ?? ""),
                               i.CantidadPresentacion,
                               i.FactorConversion,
                               i.CantidadSolicitada,
                               i.CantidadAprobada,
                               i.CantidadDespachada,
                               StockBodega = st == null ? 0m : st.Cantidad - st.CantidadEncargo +
                                   (db.CapasEncargo.Where(c => c.PedidoItemId == i.Id && c.Cantidad > 0m).Sum(c => (decimal?)c.Cantidad) ?? 0m),
                               CostoUnitario = st == null ? 0m : st.CostoPromedio
                           }).ToListAsync(ct);

        // Decisión 06: la situación se calcula por producto; se muestra en la primera línea de cada producto.
        var situacionPedido = (await SituacionPedidosAsync([pedidoId], ct)).GetValueOrDefault(pedidoId);
        var productosConSituacion = new HashSet<string>(StringComparer.Ordinal);
        var itemDtos = items.Select(i =>
        {
            var objetivo = i.CantidadAprobada ?? i.CantidadSolicitada;
            var pendiente = Math.Max(0m, decimal.Round(objetivo - i.CantidadDespachada, 3, MidpointRounding.AwayFromZero));
            var sit = situacionPedido is not null && productosConSituacion.Add(i.ProductoId)
                ? situacionPedido.GetValueOrDefault(i.ProductoId) : null;
            return new PedidoDetalleItem(i.Id, i.ProductoId, i.Nombre, i.Codigo, i.Unidad,
                i.CantidadSolicitada, i.CantidadAprobada, i.CantidadDespachada, pendiente, i.StockBodega, i.CostoUnitario,
                i.PresentacionNombre, i.CantidadPresentacion, i.FactorConversion,
                sit?.EnTransito ?? 0m, sit?.Recibido ?? 0m, sit?.PorConciliar ?? 0m);
        }).ToArray();

        var resumen = new PedidoResumenFila(
            row.p.Id, row.p.Folio, row.p.SucursalId, row.Sucursal, row.p.Estado, row.p.Observacion, row.p.MotivoCierre,
            row.Sol, row.Rev, row.p.CreadoAt, row.p.ActualizadoAt,
            itemDtos.Length, itemDtos.Sum(x => x.CantidadSolicitada), itemDtos.Sum(x => x.CantidadDespachada),
            row.Ed, row.p.EditadoAt,
            itemDtos.Sum(x => x.EnTransito), itemDtos.Sum(x => x.Recibido), itemDtos.Sum(x => x.PorConciliar),
            itemDtos.Sum(x => x.PendientePorSurtir));

        var transfers = await ConsultarTrasladosAsync(new FiltroTraslados(), actor, pedidoId, ct);
        var linked = transfers.Where(t => t.PedidoId == pedidoId).ToArray();

        // Responsables de cada paso, tomados de la bitácora existente y de las compras por encargo asignadas.
        var eventos = await db.Bitacora.AsNoTracking()
            .Where(b => b.Entidad == "InventarioPedido" && b.EntidadId == pedidoId)
            .OrderBy(b => b.FechaHora)
            .Select(b => new PedidoEventoFila(b.FechaHora, b.UsuarioNombre, b.Accion, b.Descripcion))
            .ToListAsync(ct);
        // Opcional: si el script 104 aún no se aplicó, el detalle del pedido (también usado por restaurantes) sigue funcionando.
        var hayEncargos = await db.Database.SqlQuery<bool>($"SELECT to_regclass('inventario_bodega_compra_pedidos') IS NOT NULL AS \"Value\"").SingleAsync(ct);
        var encargos = !hayEncargos ? new List<PedidoEventoFila>() : await db.Database.SqlQuery<PedidoEventoFila>($"""
            SELECT a.creado AS "Fecha", COALESCE(u.username,'Usuario') AS "Usuario",
                   CASE WHEN a.anulado_at IS NULL THEN 'Compra por encargo asignada' ELSE 'Asignación de compra anulada' END AS "Operacion",
                   concat(p.nombre, ': ', trim(to_char(a.cantidad,'FM999999990.###')), ' · compra ', COALESCE(NULLIF(c.documento,''), c.id)) AS "Detalle"
            FROM inventario_bodega_compra_pedidos a
            JOIN inventario_pedido_items i ON i.id=a.pedido_item_id
            JOIN productos p ON p.id=a.producto_id
            JOIN compras c ON c.id=a.compra_id
            LEFT JOIN usuarios u ON u.uid=a.actor_uid
            WHERE i.pedido_id={pedidoId}
            """).ToListAsync(ct);
        var historial = eventos.Concat(encargos).OrderBy(e => e.Fecha).ToArray();

        return new PedidoDetalle(resumen, itemDtos, linked, historial);
    }

    public async Task ActualizarEstadoPedidoAsync(ActualizarEstadoPedidoDatos datos, ActorInventario actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var pedido = await db.PedidosInventario
            .FromSqlInterpolated($"SELECT * FROM inventario_pedidos WHERE id={datos.PedidoId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Pedido no encontrado.");

        ReglasBodegaCentral.ValidarTransicionPedido(pedido.Estado, datos.NuevoEstado, datos.MotivoCierre, actor);

        if (datos.Aprobaciones is { Count: > 0 } && actor.Rol is "superadmin" or "inventario")
        {
            var pItems = await db.PedidosInventarioItems.Where(i => i.PedidoId == pedido.Id).ToListAsync(ct);
            foreach (var ap in datos.Aprobaciones)
            {
                var row = ap.ItemId is long itemId
                    ? pItems.SingleOrDefault(i => i.Id == itemId)
                    : pItems.Count(i => i.ProductoId == ap.ProductoId) == 1 ? pItems.Single(i => i.ProductoId == ap.ProductoId) : null;
                if (row is null || row.ProductoId != ap.ProductoId) continue;
                if (ap.CantidadAprobada < 0m || ap.CantidadAprobada > ReglasBodegaCentral.MaximoCantidad || decimal.Round(ap.CantidadAprobada, 3) != ap.CantidadAprobada)
                    throw new InvalidOperationException("Las cantidades aprobadas deben ser mayores o iguales a cero con hasta tres decimales.");
                if (ap.EnEmpaque && row.FactorConversion is not > 0m)
                    throw new InvalidOperationException("El pedido no tiene presentación registrada.");
                if (ap.EnEmpaque && ap.CantidadAprobada != decimal.Truncate(ap.CantidadAprobada))
                    throw new InvalidOperationException("Las cantidades en presentación deben ser enteras.");
                row.CantidadAprobada = ap.EnEmpaque && ap.CantidadAprobada > 0m
                    ? ReglasBodegaCentral.ConvertirAUnidadBase(ap.CantidadAprobada, row.FactorConversion!.Value)
                    : ap.CantidadAprobada;
                if (row.CantidadAprobada % 1m != 0m && await db.ProductosBodega.AnyAsync(p => p.ProductoId == row.ProductoId && !p.Fraccionable, ct))
                    throw new InvalidOperationException("La cantidad aprobada debe ser entera para productos indivisibles.");
            }
        }
        else if (datos.NuevoEstado == "Aprobado")
        {
            var pItems = await db.PedidosInventarioItems.Where(i => i.PedidoId == pedido.Id).ToListAsync(ct);
            foreach (var row in pItems.Where(x => x.CantidadAprobada is null))
                row.CantidadAprobada = row.CantidadSolicitada;
        }

        if (datos.NuevoEstado == "AtendidoTotal" && string.IsNullOrWhiteSpace(datos.MotivoCierre))
        {
            // Solo Bodega Central cierra lo pendiente, indicando un motivo.
            var pendientes = await db.PedidosInventarioItems.AsNoTracking().Where(i => i.PedidoId == pedido.Id)
                .AnyAsync(i => (i.CantidadAprobada ?? i.CantidadSolicitada) > i.CantidadDespachada, ct);
            if (pendientes) throw new InvalidOperationException("Indica el motivo para cerrar el pedido con cantidades pendientes.");
            // Decisión 06: tampoco se cierra sin motivo con mercadería en tránsito o diferencias sin conciliar.
            var situacion = (await SituacionPedidosAsync([pedido.Id], ct)).GetValueOrDefault(pedido.Id);
            if (situacion is not null && situacion.Values.Any(x => x.EnTransito > 0m || x.PorConciliar > 0m))
                throw new InvalidOperationException("El pedido tiene mercadería en tránsito o diferencias sin conciliar. Indica el motivo del cierre; las diferencias seguirán pendientes en sus traslados.");
        }
        var anterior = pedido.Estado;
        pedido.Estado = datos.NuevoEstado;
        pedido.RevisadoPor = actor.Uid;
        pedido.ActualizadoAt = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(datos.MotivoCierre))
            pedido.MotivoCierre = datos.MotivoCierre.Trim();

        AddAudit($"Actualizar pedido ({datos.NuevoEstado})", "InventarioPedido", pedido.Id, actor,
            $"Pedido {pedido.Folio}: {anterior} -> {datos.NuevoEstado}{(string.IsNullOrWhiteSpace(pedido.MotivoCierre) ? "" : $". Motivo: {pedido.MotivoCierre}")}",
            new { pedido.Id, pedido.Folio, anterior, nuevo = datos.NuevoEstado, motivo = pedido.MotivoCierre }, "/inventario/traslados");

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    // ========================================================================
    // 4. Traslados completos (Borrador, valor interno, FEFO, múltiples recepciones parciales)
    // ========================================================================
    public Task<string> GuardarODespacharTrasladoAsync(GuardarTrasladoDatos datos, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(() => GuardarODespacharTrasladoTxAsync(datos, actor, ct), ct);

    private async Task<string> GuardarODespacharTrasladoTxAsync(GuardarTrasladoDatos datos, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "preparar o despachar traslados");
        ReglasTrasladoInventario.ValidarUbicaciones(datos.OrigenTipo, datos.OrigenSucursalId, datos.DestinoTipo, datos.DestinoSucursalId);
        actor.ValidarAmbitoTraslado(datos.OrigenTipo, datos.DestinoTipo);
        ReglasTrasladoInventario.ValidarTexto(datos.OperacionId, datos.Motivo);
        ReglasTrasladoInventario.ValidarItems(datos.Items.Select(x => new TrasladoFilaEntrada(x.ProductoId, x.Cantidad)).ToArray());

        var operationId = Guid.Parse(datos.OperacionId).ToString("D");
        if (datos.OrigenTipo == "Sucursal") await ValidarSucursalActivaAsync(datos.OrigenSucursalId, ct);
        if (datos.DestinoTipo == "Sucursal") await ValidarSucursalActivaAsync(datos.DestinoSucursalId, ct);

        var requestHash = HashObjeto(new
        {
            datos.OrigenTipo,
            datos.OrigenSucursalId,
            datos.DestinoTipo,
            datos.DestinoSucursalId,
            motivo = datos.Motivo.Trim(),
            datos.GuardarComoBorrador,
            datos.PedidoId,
            datos.TrasladoIdEditar,
            items = datos.Items.OrderBy(x => x.ProductoId, StringComparer.Ordinal).Select(x => new
            {
                x.ProductoId,
                qty = x.Cantidad.ToString("0.000", CultureInfo.InvariantCulture),

                x.LoteId
            })
        });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        if (string.IsNullOrWhiteSpace(datos.TrasladoIdEditar))
        {
            var prev = await db.TrasladosInventario.AsNoTracking().SingleOrDefaultAsync(x => x.OperacionId == operationId, ct);
            if (prev is not null)
            {
                actor.ValidarAmbitoTraslado(prev.OrigenTipo, prev.DestinoTipo);
                return DevolverSiCoincide(prev.SolicitudHash, requestHash, prev.Id);
            }
        }

        InventarioPedido? pedido = null;
        if (!string.IsNullOrWhiteSpace(datos.PedidoId))
        {
            pedido = await db.PedidosInventario
                .FromSqlInterpolated($"SELECT * FROM inventario_pedidos WHERE id={datos.PedidoId} FOR UPDATE")
                .SingleOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("El pedido vinculado no existe.");
            if (pedido.Estado is "Rechazado" or "Cancelado" or "AtendidoTotal")
                throw new InvalidOperationException($"El pedido {pedido.Folio} ya está en estado {pedido.Estado} y no admite nuevos traslados.");
            if (datos.DestinoTipo != "Sucursal" || datos.DestinoSucursalId != pedido.SucursalId)
                throw new InvalidOperationException("El destino del traslado debe coincidir con la sucursal del pedido.");
        }

        var now = DateTime.UtcNow;
        InventarioTraslado transfer;
        if (!string.IsNullOrWhiteSpace(datos.TrasladoIdEditar))
        {
            transfer = await db.TrasladosInventario
                .FromSqlInterpolated($"SELECT * FROM inventario_traslados WHERE id={datos.TrasladoIdEditar} FOR UPDATE")
                .SingleOrDefaultAsync(ct)
                ?? throw new KeyNotFoundException("Borrador de traslado no encontrado.");
            actor.ValidarAmbitoTraslado(transfer.OrigenTipo, transfer.DestinoTipo);
            if (transfer.Estado != "Borrador")
                throw new InvalidOperationException("Solo se pueden editar traslados que permanecen en estado Borrador.");

            if (transfer.OrigenTipo == "Bodega" && transfer.PedidoId is { } vinculo)
            {
                if (pedido != null && pedido.Id != vinculo)
                    throw new InvalidOperationException("El borrador ya está vinculado a otro pedido.");
                pedido ??= await db.PedidosInventario.FromSqlInterpolated($"SELECT * FROM inventario_pedidos WHERE id={vinculo} FOR UPDATE")
                    .SingleOrDefaultAsync(ct) ?? throw new InvalidOperationException("El pedido vinculado ya no existe.");
                if (EstadosPedidoCerrados.Contains(pedido.Estado) || datos.OrigenTipo != "Bodega" ||
                    datos.DestinoTipo != "Sucursal" || datos.DestinoSucursalId != pedido.SucursalId)
                    throw new InvalidOperationException("El pedido está cerrado o el destino del borrador no coincide.");
            }
            var oldItems = await db.TrasladosInventarioItems.Where(i => i.TrasladoId == transfer.Id).ToListAsync(ct);
            db.TrasladosInventarioItems.RemoveRange(oldItems);
            transfer.OrigenTipo = datos.OrigenTipo;
            transfer.OrigenSucursalId = datos.OrigenSucursalId;
            transfer.DestinoTipo = datos.DestinoTipo;
            transfer.DestinoSucursalId = datos.DestinoSucursalId;
            transfer.Motivo = datos.Motivo.Trim();
            transfer.PedidoId = pedido?.Id ?? transfer.PedidoId;
            transfer.DespachadoAt = now;
            transfer.ActorDespachoUid = actor.Uid;
            await db.SaveChangesAsync(ct);
        }
        else
        {
            transfer = new InventarioTraslado
            {
                Id = Guid.NewGuid().ToString("N"),
                Folio = ReglasBodegaCentral.GenerarFolio("TR", FechaOperativa.Hoy),
                OperacionId = operationId,
                SolicitudHash = requestHash,
                OrigenTipo = datos.OrigenTipo,
                OrigenSucursalId = datos.OrigenSucursalId,
                DestinoTipo = datos.DestinoTipo,
                DestinoSucursalId = datos.DestinoSucursalId,
                Estado = datos.GuardarComoBorrador ? "Borrador" : "EnTransito",
                Motivo = datos.Motivo.Trim(),
                PedidoId = pedido?.Id,
                ActorDespachoUid = actor.Uid,
                DespachadoAt = now
            };
            db.TrasladosInventario.Add(transfer);
            await db.SaveChangesAsync(ct);
        }

        if (!datos.GuardarComoBorrador && (datos.OrigenTipo == "Bodega" || datos.DestinoTipo == "Bodega"))
            transfer.EquipoDespachoId = await ValidarEquipoAsync(actor, UbicacionDe(datos.OrigenTipo, datos.OrigenSucursalId), "Despacho", ct);

        var hoy = FechaOperativa.Hoy;
        var dispatchedBaseLines = new List<(string ProductoId, decimal QtyBase)>(datos.Items.Count);
        foreach (var line in datos.Items.OrderBy(x => x.ProductoId, StringComparer.Ordinal))
        {
            var prod = await db.Productos
                .FromSqlInterpolated($"SELECT * FROM productos WHERE id={line.ProductoId} FOR UPDATE")
                .SingleOrDefaultAsync(ct);
            if (prod is null || !prod.Activo)
                throw new InvalidOperationException("Un producto seleccionado ya no está activo.");

            if (datos.OrigenTipo != "Bodega" && line.PresentacionId.HasValue)
                throw new InvalidOperationException("Selecciona unidades base para envíos entre sucursales.");
            var (qtyBase, presNombre, qtyPres, factorConv) = datos.OrigenTipo == "Bodega"
                ? await ResolverEmpaqueAsync(prod.Id, line.Cantidad, line.PresentacionId, paraDespacho: true, ct)
                : (line.Cantidad, "", (decimal?)null, (decimal?)null);
            dispatchedBaseLines.Add((prod.Id, qtyBase));

            var ordinario = EsTrasladoOrdinario(transfer);
            var costoBase = ordinario
                ? Math.Max(0m, prod.CostoUnitario)
                : datos.OrigenTipo == "Bodega"
                ? await db.ExistenciasBodega.Where(x => x.ProductoId == prod.Id).Select(x => x.CostoPromedio).SingleOrDefaultAsync(ct)
                : await db.ExistenciasInventario.Where(x => x.ProductoId == prod.Id && x.SucursalId == transfer.OrigenSucursalId).Select(x => x.CostoPromedio).SingleOrDefaultAsync(ct);
            var valorInterno = costoBase;
            if (ordinario)
            {
                // Traslado ordinario entre sucursales: mismo cálculo que producción (costo de catálogo y valor interno editable).
                valorInterno = line.ValorUnitarioInterno ?? costoBase;
                ReglasBodegaCentral.ValidarValorUnitarioInterno(valorInterno);
            }

            long? chosenLoteId = line.LoteId;
            var chosenLoteCode = "";
            DateOnly? chosenLoteVenc = null;

            if (datos.OrigenTipo == "Bodega" && chosenLoteId.HasValue)
            {
                var lote = await db.LotesBodega
                    .FromSqlInterpolated($"SELECT * FROM inventario_bodega_lotes WHERE id={chosenLoteId.Value} FOR UPDATE")
                    .SingleOrDefaultAsync(ct)
                    ?? throw new InvalidOperationException("El lote seleccionado no existe.");
                if (lote.ProductoId != prod.Id)
                    throw new InvalidOperationException($"El lote «{lote.CodigoLote}» no corresponde a «{prod.Nombre}».");
                ReglasBodegaCentral.ValidarLoteParaDespacho(lote.FechaVencimiento, hoy, lote.CodigoLote);
                if (!datos.GuardarComoBorrador && lote.CantidadDisponible < qtyBase)
                    throw new InvalidOperationException($"El lote «{lote.CodigoLote}» solo tiene {lote.CantidadDisponible:0.###} disponibles.");
                chosenLoteCode = lote.CodigoLote;
                chosenLoteVenc = lote.FechaVencimiento;
            }

            if (datos.GuardarComoBorrador)
            {
                var currentOrigin = await GetCurrentStockAsync(datos.OrigenTipo, datos.OrigenSucursalId, prod.Id, ct);
                db.TrasladosInventarioItems.Add(new InventarioTrasladoItem
                {
                    TrasladoId = transfer.Id,
                    ProductoId = prod.Id,
                    Cantidad = qtyBase,
                    CostoUnitario = costoBase,
                    ValorUnitarioInterno = valorInterno,
                    LoteId = chosenLoteId,
                    LoteCodigo = chosenLoteCode,
                    FechaVencimiento = chosenLoteVenc,
                    ExistenciaOrigenAnterior = currentOrigin,
                    ExistenciaOrigenPosterior = currentOrigin,
                    PresentacionNombre = presNombre,
                    CantidadPresentacion = qtyPres,
                    FactorConversion = factorConv
                });
            }
            else
            {
                var (before, after, lotIdUsed, lotCodeUsed, lotVencUsed, costoSalida, lotesDespachados) =
                    await DescontarOrigenConFefoAsync(transfer, prod, qtyBase, chosenLoteId, hoy, now, actor, ct,
                        presNombre, qtyPres, factorConv, costoOrdinario: ordinario ? costoBase : null);
                if (!ordinario) costoBase = valorInterno = costoSalida;
                if (datos.OrigenTipo == "Bodega") { costoBase = costoSalida; valorInterno = costoSalida; }

                db.TrasladosInventarioItems.Add(new InventarioTrasladoItem
                {
                    TrasladoId = transfer.Id,
                    ProductoId = prod.Id,
                    Cantidad = qtyBase,
                    CostoUnitario = costoBase,
                    ValorUnitarioInterno = valorInterno,
                    LotesDespachados = lotesDespachados,
                    LoteId = lotIdUsed,
                    LoteCodigo = lotCodeUsed,
                    FechaVencimiento = lotVencUsed,
                    ExistenciaOrigenAnterior = before,
                    ExistenciaOrigenPosterior = after,
                    PresentacionNombre = presNombre,
                    CantidadPresentacion = qtyPres,
                    FactorConversion = factorConv
                });
            }
        }

        if (!datos.GuardarComoBorrador)
        {
            transfer.Estado = "EnTransito";
            if (pedido is not null)
                await ActualizarProgresoPedidoAlDespacharAsync(pedido, dispatchedBaseLines, actor, ct);
        }

        AddAudit(datos.GuardarComoBorrador ? "Guardar borrador de traslado" : "Despachar traslado", "InventarioTraslado", transfer.Id, actor,
            $"{(datos.GuardarComoBorrador ? "Borrador guardado" : "Traslado despachado")} {transfer.Folio}: {datos.Items.Count} producto(s). Motivo: {transfer.Motivo}",
            new { transfer.Id, transfer.Folio, transfer.Estado, transfer.PedidoId, productos = datos.Items.Count }, "/inventario/traslados");

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return transfer.Id;
    }

    public Task DespacharBorradorAsync(string trasladoId, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(async () => { await DespacharBorradorTxAsync(trasladoId, actor, ct); return true; }, ct);

    private async Task DespacharBorradorTxAsync(string trasladoId, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "despachar traslados");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var transfer = await db.TrasladosInventario
            .FromSqlInterpolated($"SELECT * FROM inventario_traslados WHERE id={trasladoId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Traslado no encontrado.");
        actor.ValidarAmbitoTraslado(transfer.OrigenTipo, transfer.DestinoTipo);
        if (transfer.Estado != "Borrador")
            throw new InvalidOperationException("Solo se puede despachar un traslado en estado Borrador.");

        var items = await db.TrasladosInventarioItems.Where(i => i.TrasladoId == transfer.Id).OrderBy(i => i.ProductoId).ToListAsync(ct);
        if (items.Count == 0)
            throw new InvalidOperationException("El borrador no tiene productos.");

        if (transfer.OrigenTipo == "Bodega" || transfer.DestinoTipo == "Bodega")
            transfer.EquipoDespachoId = await ValidarEquipoAsync(actor, UbicacionDe(transfer.OrigenTipo, transfer.OrigenSucursalId), "Despacho", ct);
        var now = DateTime.UtcNow;
        var hoy = FechaOperativa.Hoy;
        foreach (var item in items)
        {
            var prod = await db.Productos
                .FromSqlInterpolated($"SELECT * FROM productos WHERE id={item.ProductoId} FOR UPDATE")
                .SingleOrDefaultAsync(ct);
            if (prod is null || !prod.Activo)
                throw new InvalidOperationException("Un producto del borrador ya no está activo.");

            var (before, after, lotIdUsed, lotCodeUsed, lotVencUsed, costoSalida, lotesDespachados) =
                await DescontarOrigenConFefoAsync(transfer, prod, item.Cantidad, item.LoteId, hoy, now, actor, ct,
                    item.PresentacionNombre, item.CantidadPresentacion, item.FactorConversion,
                    costoOrdinario: EsTrasladoOrdinario(transfer) ? item.CostoUnitario : null);
            if (!EsTrasladoOrdinario(transfer)) item.ValorUnitarioInterno = item.CostoUnitario = costoSalida;

            item.ExistenciaOrigenAnterior = before;
            item.ExistenciaOrigenPosterior = after;
            item.LotesDespachados = lotesDespachados;
            item.LoteId = lotIdUsed;
            item.LoteCodigo = lotCodeUsed;
            item.FechaVencimiento = lotVencUsed;
        }

        transfer.Estado = "EnTransito";
        transfer.ActorDespachoUid = actor.Uid;
        transfer.DespachadoAt = now;

        if (!string.IsNullOrWhiteSpace(transfer.PedidoId))
        {
            var pedido = await db.PedidosInventario
                .FromSqlInterpolated($"SELECT * FROM inventario_pedidos WHERE id={transfer.PedidoId} FOR UPDATE")
                .SingleOrDefaultAsync(ct);
            if (transfer.OrigenTipo == "Bodega" && (pedido == null || EstadosPedidoCerrados.Contains(pedido.Estado) ||
                transfer.DestinoSucursalId != pedido.SucursalId))
                throw new InvalidOperationException("El pedido vinculado no admite este despacho.");
            if (pedido is not null)
                await ActualizarProgresoPedidoAlDespacharAsync(pedido, items.Select(x => (x.ProductoId, x.Cantidad)).ToArray(), actor, ct);
        }

        AddAudit("Despachar borrador de traslado", "InventarioTraslado", transfer.Id, actor,
            $"Borrador {transfer.Folio} despachado a tránsito ({items.Count} producto(s)).",
            new { transfer.Id, transfer.Folio, productos = items.Count }, "/inventario/traslados");

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task CancelarTrasladoBorradorAsync(string trasladoId, string motivo, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "cancelar borradores de traslado");
        var cleanReason = (motivo ?? "").Trim();
        if (cleanReason.Length is 0 or > 300)
            throw new InvalidOperationException("Indica un motivo obligatorio para cancelar el borrador.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var transfer = await db.TrasladosInventario
            .FromSqlInterpolated($"SELECT * FROM inventario_traslados WHERE id={trasladoId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Traslado no encontrado.");
        actor.ValidarAmbitoTraslado(transfer.OrigenTipo, transfer.DestinoTipo);

        if (transfer.Estado != "Borrador")
            throw new InvalidOperationException("Solo los traslados en Borrador pueden cancelarse antes del despacho. Para revertir uno despachado se requiere autorización de superadmin.");

        transfer.Estado = "Cancelado";
        transfer.CanceladoPor = actor.Uid;
        transfer.CanceladoAt = DateTime.UtcNow;
        transfer.MotivoCancelacion = cleanReason;

        AddAudit("Cancelar borrador de traslado", "InventarioTraslado", transfer.Id, actor,
            $"Borrador {transfer.Folio} cancelado. Motivo: {cleanReason}",
            new { transfer.Id, transfer.Folio, motivo = cleanReason }, "/inventario/traslados");

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public Task RevertirTrasladoEnTransitoAsync(string trasladoId, string motivo, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(async () => { await RevertirTrasladoTxAsync(trasladoId, motivo, actor, ct); return true; }, ct);

    private async Task RevertirTrasladoTxAsync(string trasladoId, string motivo, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirSuperadmin(actor, "anular o devolver un traslado ya despachado");
        var cleanReason = (motivo ?? "").Trim();
        if (cleanReason.Length is 0 or > 300)
            throw new InvalidOperationException("Indica el motivo obligatorio para revertir el traslado.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var transfer = await db.TrasladosInventario
            .FromSqlInterpolated($"SELECT * FROM inventario_traslados WHERE id={trasladoId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Traslado no encontrado.");
        actor.ValidarAmbitoTraslado(transfer.OrigenTipo, transfer.DestinoTipo);

        if (transfer.Estado != "EnTransito")
            throw new InvalidOperationException("Solo se puede revertir por completo un traslado en tránsito sin recepciones confirmadas. Para mercadería ya recibida usa ajustes de crédito/devolución.");

        if (await db.MovimientosEncargo.AnyAsync(m => m.TrasladoId == transfer.Id && m.Tipo == "EntregaDirecta", ct))
            throw new InvalidOperationException("Una entrega directa no ingresó en Central. Registra la recepción o concilia el rechazo con el proveedor.");
        var hasReceipts = await db.RecepcionesTraslado.AnyAsync(r => r.TrasladoId == transfer.Id, ct);
        if (hasReceipts)
            throw new InvalidOperationException("Este traslado ya tiene recepciones registradas y no puede revertirse por completo.");

        var items = await db.TrasladosInventarioItems.Where(i => i.TrasladoId == transfer.Id).OrderBy(i => i.ProductoId).ToListAsync(ct);
        var now = DateTime.UtcNow;

        foreach (var item in items)
        {
            var prod = await db.Productos.AsNoTracking().SingleAsync(p => p.Id == item.ProductoId, ct);
            if (transfer.OrigenTipo == "Bodega")
            {
                var stock = await db.ExistenciasBodega
                    .FromSqlInterpolated($"SELECT * FROM inventario_bodega_existencias WHERE producto_id={item.ProductoId} FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
                var before = stock?.Cantidad ?? 0m;
                var after = ReglasTrasladoInventario.Acreditar(before, item.Cantidad);
                if (stock is null) db.ExistenciasBodega.Add(stock = new InventarioBodegaExistencia { ProductoId = item.ProductoId, Cantidad = after, UpdatedAt = now });
                else { stock.Cantidad = after; stock.UpdatedAt = now; }
                // Decisión 12: la parte de encargo vuelve a su capa con su costo; la ordinaria vuelve al promedio a su costo de salida.
                var (ordinariaRev, costoOrdinarioRev) = await RetornarOrigenesAsync(transfer, item.ProductoId, item.Cantidad, null, stock, actor, now, cleanReason, ct);
                var entradaReversa = ordinariaRev > 0m
                    ? RegistrarEntradaCostoBodega(stock, before + (item.Cantidad - ordinariaRev), ordinariaRev, costoOrdinarioRev ?? item.CostoUnitario)
                    : (CostoMovimiento: item.CostoUnitario, SinCosto: 0m);

                if (item.LotesDespachados is not null)
                {
                    var consumos = JsonSerializer.Deserialize<Dictionary<long, decimal>>(item.LotesDespachados)
                        ?? throw new InvalidOperationException("Desglose de lotes inválido.");
                    foreach (var (idLote, cantidad) in consumos.OrderBy(x => x.Key))
                    {
                        var lote = await db.LotesBodega
                            .FromSqlInterpolated($"SELECT * FROM inventario_bodega_lotes WHERE id={idLote} AND producto_id={item.ProductoId} FOR UPDATE")
                            .SingleAsync(ct);
                        if (cantidad <= 0m || lote.CantidadDisponible + cantidad > lote.CantidadInicial)
                            throw new InvalidOperationException("La reversión superaría el saldo inicial del lote.");
                        lote.CantidadDisponible += cantidad;
                        lote.UpdatedAt = now;
                    }
                }
                else if (item.LoteId.HasValue)
                {
                    var lote = await db.LotesBodega
                        .FromSqlInterpolated($"SELECT * FROM inventario_bodega_lotes WHERE id={item.LoteId.Value} AND producto_id={item.ProductoId} FOR UPDATE")
                        .SingleAsync(ct);
                    if (lote.CantidadDisponible + item.Cantidad > lote.CantidadInicial)
                        throw new InvalidOperationException("El despacho histórico requiere conciliación de lotes antes de revertirse.");
                    lote.CantidadDisponible += item.Cantidad;
                    lote.UpdatedAt = now;
                }

                db.MovimientosBodega.Add(new InventarioBodegaMovimiento
                {
                    ProductoId = item.ProductoId,
                    Tipo = "Devolucion",
                    Cantidad = item.Cantidad,
                    ExistenciaAnterior = before,
                    ExistenciaPosterior = after,
                    CostoUnitario = ordinariaRev == item.Cantidad ? entradaReversa.CostoMovimiento : item.CostoUnitario,
                    CantidadSinCosto = entradaReversa.SinCosto,
                    Referencia = transfer.Folio,
                    Observacion = $"Devolución de traslado {transfer.Folio}: {cleanReason}",
                    ActorUid = actor.Uid,
                    TrasladoId = transfer.Id,
                    CreatedAt = now
                });
            }
            else
            {
                var stock = await db.ExistenciasInventario
                    .FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id={transfer.OrigenSucursalId!} AND producto_id={item.ProductoId} FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
                var before = stock?.Cantidad ?? 0m;
                var after = ReglasTrasladoInventario.Acreditar(before, item.Cantidad);
                if (stock is null) db.ExistenciasInventario.Add(stock = new InventarioExistencia { SucursalId = transfer.OrigenSucursalId!, ProductoId = item.ProductoId, Cantidad = after, UpdatedAt = now });
                else { stock.Cantidad = after; stock.UpdatedAt = now; }
                if (!EsTrasladoOrdinario(transfer)) RegistrarEntradaCostoSucursal(stock, before, item.Cantidad, item.CostoUnitario);

                db.MovimientosInventario.Add(new InventarioMovimiento
                {
                    Id = Guid.NewGuid().ToString("N"),
                    SucursalId = transfer.OrigenSucursalId!,
                    ProductoId = item.ProductoId,
                    Tipo = "Devolucion",
                    Cantidad = item.Cantidad,
                    CostoUnitario = item.CostoUnitario,
                    Referencia = transfer.Folio,
                    Observacion = $"Devolución de traslado {transfer.Folio}: {cleanReason}",
                    ActorUid = actor.Uid,
                    CreatedAt = now,
                    ExistenciaAnterior = before,
                    ExistenciaPosterior = after,
                    TrasladoId = transfer.Id
                });
            }
        }

        if (!string.IsNullOrWhiteSpace(transfer.PedidoId))
        {
            var pItems = await db.PedidosInventarioItems.Where(pi => pi.PedidoId == transfer.PedidoId).ToListAsync(ct);
            foreach (var item in items)
            {
                // Se revierte en orden inverso al reparto del despacho entre las líneas del mismo producto.
                var restante = item.Cantidad;
                foreach (var pi in pItems.Where(x => x.ProductoId == item.ProductoId).OrderByDescending(x => x.Id))
                {
                    if (restante <= 0m) break;
                    var quitar = Math.Min(restante, pi.CantidadDespachada);
                    pi.CantidadDespachada = decimal.Round(pi.CantidadDespachada - quitar, 3, MidpointRounding.AwayFromZero);
                    restante -= quitar;
                }
            }
            var pedido = await db.PedidosInventario.SingleOrDefaultAsync(p => p.Id == transfer.PedidoId, ct);
            if (pedido is not null && (pedido.Estado is "AtendidoParcial" or "PendienteConciliacion" ||
                (pedido.Estado == "AtendidoTotal" && string.IsNullOrWhiteSpace(pedido.MotivoCierre))))
            {
                pedido.Estado = pItems.Any(x => x.CantidadDespachada > 0m) ? "AtendidoParcial" : "Aprobado";
                pedido.ActualizadoAt = now;
            }
        }

        transfer.Estado = "Cancelado";
        transfer.CanceladoPor = actor.Uid;
        transfer.CanceladoAt = now;
        transfer.MotivoCancelacion = cleanReason;

        AddAudit("Revertir traslado en tránsito", "InventarioTraslado", transfer.Id, actor,
            $"Traslado {transfer.Folio} revertido al origen. Motivo: {cleanReason}",
            new { transfer.Id, transfer.Folio, motivo = cleanReason, productos = items.Count }, "/inventario/traslados");

        await db.SaveChangesAsync(ct);
        await RecalcularEstadoPedidoAsync(transfer.PedidoId, actor, ct); // Decisión 06
        await tx.CommitAsync(ct);
    }

    public Task<string> RegistrarRecepcionParcialAsync(RegistrarRecepcionTrasladoDatos datos, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(() => RegistrarRecepcionParcialTxAsync(datos, actor, ct), ct);

    internal Task<string> RecibirCompletoCentralAsync(RegistrarRecepcionTrasladoDatos datos, ActorInventario actor, CancellationToken ct) =>
        RegistrarRecepcionParcialTxAsync(datos, actor, ct, recepcionUnica: true);

    private async Task<string> RegistrarRecepcionParcialTxAsync(RegistrarRecepcionTrasladoDatos datos, ActorInventario actor, CancellationToken ct, bool recepcionUnica = false)
    {
        if (!Guid.TryParse(datos.OperacionId, out var opGuid) || opGuid == Guid.Empty)
            throw new InvalidOperationException("Identificador de operación inválido. Recarga la pantalla e intenta de nuevo.");
        var operationId = opGuid.ToString("D");

        ReglasBodegaCentral.ValidarComprobanteUrl(datos.EvidenciaUrl);
        var obs = (datos.Observacion ?? "").Trim();
        if (obs.Length > 300) throw new InvalidOperationException("La observación no puede exceder 300 caracteres.");

        var entradas = (datos.Items ?? []).ToArray();
        if (entradas.Length == 0)
            throw new InvalidOperationException("Ingresa las cantidades recibidas para al menos un producto.");
        if (entradas.Select(x => x.ProductoId).Distinct(StringComparer.Ordinal).Count() != entradas.Length)
            throw new InvalidOperationException("No repitas productos en la misma recepción.");

        var requestHash = HashObjeto(new
        {
            datos.TrasladoId,
            obs,
            evidencia = (datos.EvidenciaUrl ?? "").Trim(),
            datos.CerrarConDiferencia,
            items = entradas.OrderBy(x => x.ProductoId, StringComparer.Ordinal).Select(x => new
            {
                x.ProductoId,
                a = x.CantidadAceptada.ToString("0.000", CultureInfo.InvariantCulture),
                f = x.CantidadFaltante.ToString("0.000", CultureInfo.InvariantCulture),
                d = x.CantidadDanada.ToString("0.000", CultureInfo.InvariantCulture),
                s = x.CantidadSobrante.ToString("0.000", CultureInfo.InvariantCulture),
                x.OrigenDiferenciaId, m = (x.MotivoDiferencia ?? "").Trim()
            })
        });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var transfer = await db.TrasladosInventario
            .FromSqlInterpolated($"SELECT * FROM inventario_traslados WHERE id={datos.TrasladoId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("No se encontró el traslado.");
        actor.ValidarAmbitoTraslado(transfer.OrigenTipo, transfer.DestinoTipo);

        if (actor.PedidoDesdePos && transfer.OrigenTipo != "Bodega") throw new UnauthorizedAccessException();
        ReglasBodegaCentral.AutorizarRecepcionTraslado(transfer.DestinoTipo, transfer.DestinoSucursalId, actor);

        // Authorize the destination before returning an idempotent replay. Otherwise a
        // caller from another branch could replay a known operation id successfully.
        var prev = await db.RecepcionesTraslado.AsNoTracking().SingleOrDefaultAsync(r => r.OperacionId == operationId, ct);
        if (prev is not null)
            return DevolverSiCoincide(prev.SolicitudHash, requestHash, prev.Id);

        if (transfer.Estado is "Borrador" or "Cancelado")
            throw new InvalidOperationException($"No se pueden registrar recepciones en un traslado con estado «{transfer.Estado}».");
        if (actor.PedidoDesdePos && transfer.Estado == "RecibidoConDiferencia")
            throw new InvalidOperationException("El traslado ya se cerró con diferencia.");
        if (transfer.Estado == "Recibido")
            throw new InvalidOperationException("Este traslado ya fue recibido por completo.");

        var items = await db.TrasladosInventarioItems.Where(i => i.TrasladoId == transfer.Id).OrderBy(i => i.ProductoId).ToListAsync(ct);
        var itemMap = items.ToDictionary(i => i.ProductoId, StringComparer.Ordinal);
        var prodNames = await db.Productos.AsNoTracking()
            .Where(p => items.Select(x => x.ProductoId).Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        var prevRecIds = await db.RecepcionesTraslado.Where(r => r.TrasladoId == transfer.Id).Select(r => r.Id).ToListAsync(ct);
        if (recepcionUnica && (EsTrasladoOrdinario(transfer) || prevRecIds.Count != 0 || entradas.Length != items.Count ||
            entradas.Any(x => !itemMap.TryGetValue(x.ProductoId, out var item) || item.Cantidad != x.CantidadAceptada + x.CantidadFaltante)))
            throw new InvalidOperationException("El despacho cambió o ya tiene recepciones. Revisa el detalle del traslado.");
        var prevRecItems = prevRecIds.Count == 0
            ? []
            : await db.RecepcionesTrasladoItems.Where(ri => prevRecIds.Contains(ri.RecepcionId)).ToListAsync(ct);
        var danadoPrevioPorProd = prevRecItems.GroupBy(x => x.ProductoId).ToDictionary(g => g.Key, g => g.Sum(x => x.CantidadDanada), StringComparer.Ordinal);
        var faltanteResueltoPorProd = prevRecItems
            .Where(x => x.FaltanteResolucion is "Devolucion" or "Ajuste")
            .GroupBy(x => x.ProductoId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.CantidadFaltante), StringComparer.Ordinal);

        if (transfer.OrigenTipo == "Bodega")
        {
            var enteros = await db.ProductosBodega.AsNoTracking()
                .Where(p => !p.Fraccionable && items.Select(x => x.ProductoId).Contains(p.ProductoId))
                .Select(p => p.ProductoId).ToListAsync(ct);
            if (entradas.Any(x => enteros.Contains(x.ProductoId) && (x.CantidadAceptada % 1m != 0m ||
                x.CantidadFaltante % 1m != 0m || x.CantidadDanada % 1m != 0m || x.CantidadSobrante % 1m != 0m)))
                throw new InvalidOperationException("Las cantidades de productos indivisibles deben ser enteras.");
        }
        var hayMovimiento = false;
        foreach (var entry in entradas)
        {
            if (!itemMap.TryGetValue(entry.ProductoId, out var tItem))
                throw new InvalidOperationException("La recepción incluye un producto que no pertenece al traslado.");
            var yaRecibido = tItem.CantidadRecibida ?? 0m;
            var yaDanado = danadoPrevioPorProd.GetValueOrDefault(entry.ProductoId, 0m);
            var yaFaltanteResuelto = faltanteResueltoPorProd.GetValueOrDefault(entry.ProductoId, 0m);
            var pendienteAntes = ReglasBodegaCentral.CalcularPendienteItemTraslado(tItem.Cantidad, yaRecibido, yaDanado, yaFaltanteResuelto);

            ReglasBodegaCentral.ValidarItemRecepcionParcial(prodNames[entry.ProductoId].Nombre, pendienteAntes, entry);
            if (entry.CantidadAceptada > 0m || entry.CantidadFaltante > 0m || entry.CantidadDanada > 0m || entry.CantidadSobrante > 0m)
                hayMovimiento = true;
        }

        if (!hayMovimiento)
            throw new InvalidOperationException("Ingresa al menos una cantidad aceptada o incidencia para registrar la recepción.");

        // El formulario muestra el saldo completo, incluidos los faltantes que ya se notificaron.
        if (transfer.OrigenTipo == "Bodega")
        {
            entradas = entradas.Select(linea =>
            {
                var previos = prevRecItems.Where(r => r.ProductoId == linea.ProductoId && r.FaltanteResolucion == "Pendiente")
                    .Sum(r => r.CantidadFaltante);
                var repetido = Math.Max(0m, previos - linea.CantidadAceptada);
                return linea with { CantidadFaltante = Math.Max(0m, linea.CantidadFaltante - repetido) };
            }).ToArray();
            if (entradas.All(x => x.CantidadAceptada + x.CantidadFaltante + x.CantidadDanada + x.CantidadSobrante == 0m))
                throw new InvalidOperationException("El faltante ya fue reportado. Registra una entrega posterior o resuelve la incidencia.");
        }

        var now = DateTime.UtcNow;
        var equipoRecepcion = EsTrasladoOrdinario(transfer) ? null
            : await ValidarEquipoAsync(actor, UbicacionDe(transfer.DestinoTipo, transfer.DestinoSucursalId), "Recepcion", ct);
        var recId = Guid.NewGuid().ToString("N");
        var recepcion = new InventarioTrasladoRecepcion
        {
            Id = recId,
            EquipoId = equipoRecepcion,
            TrasladoId = transfer.Id,
            OperacionId = operationId,
            SolicitudHash = requestHash,
            ActorUid = actor.Uid,
            Observacion = obs,
            EvidenciaUrl = (datos.EvidenciaUrl ?? "").Trim(),
            RecibidoAt = now
        };
        db.RecepcionesTraslado.Add(recepcion);
        await db.SaveChangesAsync(ct);

        var cargoItems = new List<(decimal Qty, decimal Price)>();
        var hayDiferenciasEnEstaRecepcion = false;

        foreach (var entry in entradas.OrderBy(x => x.ProductoId, StringComparer.Ordinal))
        {
            if (entry.CantidadAceptada == 0m && entry.CantidadFaltante == 0m && entry.CantidadDanada == 0m && entry.CantidadSobrante == 0m)
                continue;

            var tItem = itemMap[entry.ProductoId];
            var prod = prodNames[entry.ProductoId];
            var valorUnit = EsTrasladoOrdinario(transfer) ? tItem.ValorUnitarioInterno ?? tItem.CostoUnitario : tItem.CostoUnitario;

            if (transfer.OrigenTipo == "Bodega")
                valorUnit = await ValorarRecepcionAsync(transfer, recId, entry, prevRecItems, valorUnit, actor, now, ct);

            if (entry.CantidadAceptada > 0m)
            {
                var (before, after) = await AcreditarDestinoAsync(transfer, prod, entry.CantidadAceptada, recId, valorUnit, now, actor, ct);
                tItem.CantidadRecibida = decimal.Round((tItem.CantidadRecibida ?? 0m) + entry.CantidadAceptada, 3, MidpointRounding.AwayFromZero);
                if (tItem.ExistenciaDestinoAnterior is null) tItem.ExistenciaDestinoAnterior = before;
                tItem.ExistenciaDestinoPosterior = after;
                cargoItems.Add((entry.CantidadAceptada, valorUnit));

                // Si existía un faltante pendiente de una recepción previa del mismo producto, marcarlo resuelto por entrega posterior
                foreach (var priorShort in prevRecItems.Where(x => transfer.OrigenTipo != "Bodega" && x.ProductoId == entry.ProductoId && x.FaltanteResolucion == "Pendiente"))
                {
                    priorShort.FaltanteResolucion = "EntregaPosterior";
                    priorShort.FaltanteResueltoPor = actor.Uid;
                    priorShort.FaltanteResueltoAt = now;
                }
            }

            if (entry.CantidadFaltante > 0m || entry.CantidadDanada > 0m || entry.CantidadSobrante > 0m)
                hayDiferenciasEnEstaRecepcion = true;

            db.RecepcionesTrasladoItems.Add(new InventarioTrasladoRecepcionItem
            {
                RecepcionId = recId,
                ProductoId = entry.ProductoId,
                CantidadAceptada = entry.CantidadAceptada,
                CantidadFaltante = entry.CantidadFaltante,
                CantidadDanada = entry.CantidadDanada,
                CantidadSobrante = entry.CantidadSobrante,
                ValorUnitarioInterno = valorUnit,
                MotivoDiferencia = (entry.MotivoDiferencia ?? "").Trim(),
                SobranteEstado = entry.CantidadSobrante > 0m ? "Pendiente" : "Ninguno",
                FaltanteResolucion = (entry.CantidadFaltante > 0m || entry.CantidadDanada > 0m) ? "Pendiente" : "Ninguno"
            });
        }

        // Recalcular saldo pendiente del traslado después de esta recepción
        var totalPendiente = 0m;
        var hayDanados = prevRecItems.Any(x => x.CantidadDanada > 0m) || entradas.Any(x => x.CantidadDanada > 0m);
        var hayFaltanteResuelto = faltanteResueltoPorProd.Values.Any(v => v > 0m);
        var haySobrantesPendientes = prevRecItems.Any(x => x.SobranteEstado == "Pendiente") || entradas.Any(x => x.CantidadSobrante > 0m);
        foreach (var tItem in items)
        {
            var recAcum = tItem.CantidadRecibida ?? 0m;
            var danAcum = danadoPrevioPorProd.GetValueOrDefault(tItem.ProductoId, 0m)
                          + (entradas.FirstOrDefault(x => x.ProductoId == tItem.ProductoId)?.CantidadDanada ?? 0m);
            var falResAcum = faltanteResueltoPorProd.GetValueOrDefault(tItem.ProductoId, 0m);
            totalPendiente += ReglasBodegaCentral.CalcularPendienteItemTraslado(tItem.Cantidad, recAcum, danAcum, falResAcum);
        }

        if (totalPendiente <= 0m && !hayDanados && !hayFaltanteResuelto && !haySobrantesPendientes)
            transfer.Estado = "Recibido";
        else if (datos.CerrarConDiferencia || totalPendiente <= 0m)
            transfer.Estado = "RecibidoConDiferencia";
        else
            transfer.Estado = "RecepcionParcial";

        transfer.ActorRecepcionUid = actor.Uid;
        transfer.RecibidoAt = now;

        // Generar cargo automático de crédito interno vinculado a ESTA recepción confirmada
        var montoCargo = ReglasBodegaCentral.CalcularCargoRecepcion(cargoItems);
        string? cargoId = null;
        if (transfer.DestinoTipo == "Sucursal" && !string.IsNullOrWhiteSpace(transfer.DestinoSucursalId) && montoCargo > 0m)
        {
            var cfg = await db.CreditoInternoConfigs.AsNoTracking()
                .SingleOrDefaultAsync(x => x.SucursalId == transfer.DestinoSucursalId, ct);
            var hoy = FechaOperativa.Hoy;
            var seq = prevRecIds.Count + 1;
            var folioBase = string.IsNullOrWhiteSpace(transfer.Folio) ? $"TR-{transfer.Id[..Math.Min(8, transfer.Id.Length)].ToUpperInvariant()}" : transfer.Folio;
            cargoId = Guid.NewGuid().ToString("N");
            db.CreditoInternoCargos.Add(new InventarioCreditoCargo
            {
                Id = cargoId,
                SucursalId = transfer.DestinoSucursalId,
                TrasladoId = transfer.Id,
                RecepcionId = recId,
                Folio = $"{folioBase}-R{seq}",
                Fecha = hoy,
                FechaVencimiento = cfg?.DiasVencimiento is int d ? hoy.AddDays(d) : null,
                MontoOriginal = montoCargo,
                MontoAjustado = 0m,
                MontoAbonado = 0m,
                Estado = "Pendiente",
                ActorUid = actor.Uid,
                CreatedAt = now,
                UpdatedAt = now
            });
        }

        if (cargoId != null && !EsTrasladoOrdinario(transfer))
        {
            await db.SaveChangesAsync(ct);
            await CompensarAsync(transfer.DestinoSucursalId!, actor, ct);
        }
        AddAudit("Recepción de traslado", "InventarioTrasladoRecepcion", recId, actor,
            $"Recepción en {transfer.Folio} ({transfer.Estado}): cargo interno Q {montoCargo:0.00}{(hayDiferenciasEnEstaRecepcion ? " con incidencias reportadas" : "")}",
            new { transfer.Id, transfer.Folio, recId, estado = transfer.Estado, cargoId, montoCargo, totalPendiente },
            actor.Rol is "admin" or "encargado" or "abastecimiento" ? "/inventario/abastecimiento" : "/inventario/traslados");

        await db.SaveChangesAsync(ct);
        await RecalcularEstadoPedidoAsync(transfer.PedidoId, actor, ct); // Decisión 06
        await tx.CommitAsync(ct);
        return recId;
    }

    public Task ResolverSobranteAsync(long recepcionItemId, bool aprobar, string motivo, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(async () => { await ResolverSobranteTxAsync(recepcionItemId, aprobar, motivo, actor, ct); return true; }, ct);

    private async Task ResolverSobranteTxAsync(long recepcionItemId, bool aprobar, string motivo, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirSuperadmin(actor, "aprobar o rechazar sobrantes de recepción");
        var cleanReason = (motivo ?? "").Trim();
        if (cleanReason.Length is 0 or > 300)
            throw new InvalidOperationException("Indica un motivo obligatorio para resolver el sobrante.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var recItem = await db.RecepcionesTrasladoItems
            .FromSqlInterpolated($"SELECT * FROM inventario_traslado_recepcion_items WHERE id={recepcionItemId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Registro de sobrante no encontrado.");

        if (recItem.CantidadSobrante <= 0m || recItem.SobranteEstado != "Pendiente")
            throw new InvalidOperationException("Este sobrante ya fue resuelto anteriormente.");

        var rec = await db.RecepcionesTraslado.SingleAsync(r => r.Id == recItem.RecepcionId, ct);
        var transfer = await db.TrasladosInventario
            .FromSqlInterpolated($"SELECT * FROM inventario_traslados WHERE id={rec.TrasladoId} FOR UPDATE")
            .SingleAsync(ct);
        actor.ValidarAmbitoTraslado(transfer.OrigenTipo, transfer.DestinoTipo);
        var prod = await db.Productos.AsNoTracking().SingleAsync(p => p.Id == recItem.ProductoId, ct);
        var now = DateTime.UtcNow;

        var costoSobrante = recItem.ValorUnitarioInterno;
        if (aprobar)
        {
            if (transfer.OrigenTipo == "Bodega")
            {
                var adicional = await DescontarOrigenConFefoAsync(transfer, prod, recItem.CantidadSobrante,
                    null, FechaOperativa.Hoy, now, actor, ct, incidencia: recItem.Id);
                costoSobrante = adicional.Cost;
            }
            await AcreditarDestinoAsync(transfer, prod, recItem.CantidadSobrante, $"SOB:{recItem.Id}", costoSobrante, now, actor, ct);
            recItem.SobranteEstado = "Aprobado";

            var montoExtra = decimal.Round(recItem.CantidadSobrante * costoSobrante, 2, MidpointRounding.AwayFromZero);
            if (transfer.DestinoTipo == "Sucursal" && !string.IsNullOrWhiteSpace(transfer.DestinoSucursalId) && montoExtra > 0m)
            {
                var cargo = await db.CreditoInternoCargos
                    .FromSqlInterpolated($"SELECT * FROM inventario_credito_cargos WHERE recepcion_id={rec.Id} FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
                if (cargo is not null)
                {
                    cargo.MontoAjustado = decimal.Round(cargo.MontoAjustado + montoExtra, 2, MidpointRounding.AwayFromZero);
                    cargo.Estado = ReglasBodegaCentral.CalcularEstadoCargoCredito(cargo.MontoOriginal, cargo.MontoAjustado, cargo.MontoAbonado);
                    cargo.UpdatedAt = now;
                    db.CreditoInternoAjustes.Add(new InventarioCreditoAjuste
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        CargoId = cargo.Id,
                        SucursalId = cargo.SucursalId,
                        OperacionId = Guid.NewGuid().ToString("D"),
                        Tipo = "Correccion",
                        Monto = montoExtra,
                        Motivo = $"Sobrante aprobado ({recItem.CantidadSobrante:0.###} {prod.Unidad} de {prod.Nombre}): {cleanReason}",
                        ActorUid = actor.Uid,
                        CreatedAt = now
                    });
                }
                else
                {
                    var cfg = await db.CreditoInternoConfigs.AsNoTracking()
                        .SingleOrDefaultAsync(x => x.SucursalId == transfer.DestinoSucursalId, ct);
                    var hoy = FechaOperativa.Hoy;
                    var folioBase = string.IsNullOrWhiteSpace(transfer.Folio)
                        ? $"TR-{transfer.Id[..Math.Min(8, transfer.Id.Length)].ToUpperInvariant()}"
                        : transfer.Folio;
                    db.CreditoInternoCargos.Add(new InventarioCreditoCargo
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        SucursalId = transfer.DestinoSucursalId,
                        TrasladoId = transfer.Id,
                        RecepcionId = rec.Id,
                        Folio = $"{folioBase}-SOB{recItem.Id}",
                        Fecha = hoy,
                        FechaVencimiento = cfg?.DiasVencimiento is int d ? hoy.AddDays(d) : null,
                        MontoOriginal = montoExtra,
                        MontoAjustado = 0m,
                        MontoAbonado = 0m,
                        Estado = "Pendiente",
                        ActorUid = actor.Uid,
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                }
            }
        }
        else
        {
            recItem.SobranteEstado = "Rechazado";
        }

        recItem.SobranteResueltoPor = actor.Uid;
        recItem.SobranteResueltoAt = now;

        if (aprobar && transfer.DestinoSucursalId is not null && !EsTrasladoOrdinario(transfer))
        {
            await db.SaveChangesAsync(ct);
            await CompensarAsync(transfer.DestinoSucursalId, actor, ct);
        }
        AddAudit(aprobar ? "Aprobar sobrante de recepción" : "Rechazar sobrante de recepción", "InventarioTrasladoRecepcionItem", recItem.Id.ToString(CultureInfo.InvariantCulture), actor,
            $"Sobrante de {prod.Nombre} ({recItem.CantidadSobrante:0.###}) {(aprobar ? "aprobado e ingresado a inventario" : "rechazado")}. Motivo: {cleanReason}",
            new { recItem.Id, transfer.Folio, aprobar, costoSobrante, cantidad = recItem.CantidadSobrante, motivo = cleanReason }, "/inventario/traslados");

        await db.SaveChangesAsync(ct);
        await RecalcularEstadoPedidoAsync(transfer.PedidoId, actor, ct); // Decisión 06
        await tx.CommitAsync(ct);
    }

    public Task ResolverFaltanteAsync(long recepcionItemId, string resolucion, string motivo, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(async () => { await ResolverFaltanteTxAsync(recepcionItemId, resolucion, motivo, actor, ct); return true; }, ct);

    private async Task ResolverFaltanteTxAsync(long recepcionItemId, string resolucion, string motivo, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirSuperadmin(actor, "resolver faltantes o daños de recepción");
        if (resolucion is not ("Devolucion" or "Ajuste"))
            throw new InvalidOperationException("Selecciona una resolución válida (Devolucion o Ajuste).");
        var cleanReason = (motivo ?? "").Trim();
        if (cleanReason.Length is 0 or > 300)
            throw new InvalidOperationException("Indica un motivo obligatorio para resolver el faltante.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var recItem = await db.RecepcionesTrasladoItems
            .FromSqlInterpolated($"SELECT * FROM inventario_traslado_recepcion_items WHERE id={recepcionItemId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Registro de incidencia no encontrado.");

        var qtyIncidencia = decimal.Round(recItem.CantidadFaltante + recItem.CantidadDanada, 3, MidpointRounding.AwayFromZero);
        if (qtyIncidencia <= 0m || recItem.FaltanteResolucion != "Pendiente")
            throw new InvalidOperationException("Esta diferencia ya fue resuelta anteriormente.");

        var rec = await db.RecepcionesTraslado.SingleAsync(r => r.Id == recItem.RecepcionId, ct);
        var transfer = await db.TrasladosInventario
            .FromSqlInterpolated($"SELECT * FROM inventario_traslados WHERE id={rec.TrasladoId} FOR UPDATE")
            .SingleAsync(ct);
        actor.ValidarAmbitoTraslado(transfer.OrigenTipo, transfer.DestinoTipo);
        var prod = await db.Productos.AsNoTracking().SingleAsync(p => p.Id == recItem.ProductoId, ct);
        var now = DateTime.UtcNow;

        if (resolucion == "Devolucion")
        {
            var despacho = EsTrasladoOrdinario(transfer) ? null : await db.TrasladosInventarioItems
                .Where(i => i.TrasladoId == transfer.Id && i.ProductoId == prod.Id)
                .SingleAsync(ct);
            var costoDespacho = despacho?.CostoUnitario ?? Math.Max(0m, prod.CostoUnitario);
            if (transfer.OrigenTipo == "Bodega")
            {
                var reparto = await SaldosOrigenAsync(recItem.RecepcionId, prod.Id, ct);
                var precios = await db.OrigenesTrasladoItem.Where(o => o.TrasladoId == transfer.Id && o.ProductoId == prod.Id)
                    .ToDictionaryAsync(o => o.Id, o => o.CostoUnitario, ct);
                if (recItem.CantidadDanada > 0m)
                {
                    var costoDano = reparto.Count == 0 ? costoDespacho :
                        BodegaEncargos.Costo6(reparto.Sum(x => x.Danado * precios[x.Id]) / recItem.CantidadDanada);
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO inventario_bodega_retenciones(operacion,producto_id,clase,cantidad,pendiente,costo,motivo,lote_id,usuario,cantidad_sin_costo,sin_costo_pendiente)
                        VALUES ({$"DEV-{recItem.Id}"},{prod.Id},'Danado',{recItem.CantidadDanada},{recItem.CantidadDanada},{costoDano},
                            {cleanReason},NULL,{actor.Uid},0,0)
                        """, ct);
                }
                if (recItem.CantidadFaltante > 0m)
                {
                    if (reparto.Count > 0)
                        costoDespacho = BodegaEncargos.Costo6(reparto.Sum(x => x.Faltante * precios[x.Id]) / recItem.CantidadFaltante);
                    var stock = await db.ExistenciasBodega
                        .FromSqlInterpolated($"SELECT * FROM inventario_bodega_existencias WHERE producto_id={prod.Id} FOR UPDATE")
                        .SingleOrDefaultAsync(ct);
                    var before = stock?.Cantidad ?? 0m;
                    var after = ReglasTrasladoInventario.Acreditar(before, recItem.CantidadFaltante);
                    if (stock is null) db.ExistenciasBodega.Add(stock = new InventarioBodegaExistencia { ProductoId = prod.Id, Cantidad = after, UpdatedAt = now });
                    else { stock.Cantidad = after; stock.UpdatedAt = now; }
                    var (parteOrdinaria, precioOrdinario) = await RetornarOrigenesAsync(transfer, prod.Id, recItem.CantidadFaltante, recItem.RecepcionId, stock, actor, now, cleanReason, ct);
                    var entradaIncidencia = parteOrdinaria > 0m
                        ? RegistrarEntradaCostoBodega(stock, after - parteOrdinaria, parteOrdinaria, precioOrdinario ?? costoDespacho)
                        : (CostoMovimiento: costoDespacho, SinCosto: 0m);
                    if (despacho!.LoteId.HasValue || despacho.FechaVencimiento.HasValue)
                    {
                        // El retorno se identifica por incidencia sin imputarlo a un lote arbitrario.
                        db.LotesBodega.Add(new InventarioBodegaLote
                        {
                            ProductoId = prod.Id,
                            CodigoLote = $"DEV-{recItem.Id}",
                            FechaVencimiento = despacho.FechaVencimiento,
                            CantidadInicial = recItem.CantidadFaltante,
                            CantidadDisponible = recItem.CantidadFaltante,
                            CostoUnitario = costoDespacho,
                            CostoPendiente = entradaIncidencia.SinCosto > 0m,
                            ActorUid = actor.Uid,
                            CreatedAt = now,
                            UpdatedAt = now
                        });
                    }

                    db.MovimientosBodega.Add(new InventarioBodegaMovimiento
                    {
                        ProductoId = prod.Id,
                        Tipo = "Devolucion",
                        Cantidad = recItem.CantidadFaltante,
                        ExistenciaAnterior = before,
                        ExistenciaPosterior = after,
                        CostoUnitario = costoDespacho,
                        CantidadSinCosto = entradaIncidencia.SinCosto,
                        Referencia = transfer.Folio,
                        Observacion = $"Devolución por faltante/daño {transfer.Folio}: {cleanReason}",
                        ActorUid = actor.Uid,
                        TrasladoId = transfer.Id,
                        RecepcionId = $"DEV:{recItem.Id}",
                        CreatedAt = now
                    });
                }
            }
            else
            {
                var stock = await db.ExistenciasInventario
                    .FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id={transfer.OrigenSucursalId!} AND producto_id={prod.Id} FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
                var before = stock?.Cantidad ?? 0m;
                var after = ReglasTrasladoInventario.Acreditar(before, qtyIncidencia);
                if (stock is null) db.ExistenciasInventario.Add(stock = new InventarioExistencia { SucursalId = transfer.OrigenSucursalId!, ProductoId = prod.Id, Cantidad = after, UpdatedAt = now });
                else { stock.Cantidad = after; stock.UpdatedAt = now; }
                if (!EsTrasladoOrdinario(transfer)) RegistrarEntradaCostoSucursal(stock, before, qtyIncidencia, costoDespacho);

                db.MovimientosInventario.Add(new InventarioMovimiento
                {
                    Id = Guid.NewGuid().ToString("N"),
                    SucursalId = transfer.OrigenSucursalId!,
                    ProductoId = prod.Id,
                    Tipo = "Devolucion",
                    Cantidad = qtyIncidencia,
                    CostoUnitario = costoDespacho,
                    Referencia = transfer.Folio,
                    Observacion = $"Devolución por faltante/daño {transfer.Folio}: {cleanReason}",
                    ActorUid = actor.Uid,
                    CreatedAt = now,
                    ExistenciaAnterior = before,
                    ExistenciaPosterior = after,
                    TrasladoId = transfer.Id,
                    RecepcionId = $"DEV:{recItem.Id}"
                });
            }
        }

        recItem.FaltanteResolucion = resolucion;
        recItem.FaltanteResueltoPor = actor.Uid;
        recItem.FaltanteResueltoAt = now;

        // Si ya no quedan unidades pendientes tras resolver el faltante, cerrar estado a RecibidoConDiferencia
        if (transfer.Estado is "EnTransito" or "RecepcionParcial")
        {
            var tItems = await db.TrasladosInventarioItems.AsNoTracking().Where(i => i.TrasladoId == transfer.Id).ToListAsync(ct);
            var tRecIds = await db.RecepcionesTraslado.AsNoTracking().Where(r => r.TrasladoId == transfer.Id).Select(r => r.Id).ToListAsync(ct);
            var tRecItems = tRecIds.Count == 0
                ? []
                : await db.RecepcionesTrasladoItems.AsNoTracking().Where(ri => tRecIds.Contains(ri.RecepcionId)).ToListAsync(ct);
            var danMap = tRecItems.GroupBy(x => x.ProductoId).ToDictionary(g => g.Key, g => g.Sum(x => x.CantidadDanada), StringComparer.Ordinal);
            var falMap = tRecItems
                .Where(x => x.Id == recItem.Id || x.FaltanteResolucion is "Devolucion" or "Ajuste")
                .GroupBy(x => x.ProductoId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.CantidadFaltante), StringComparer.Ordinal);
            var totalPend = tItems.Sum(i => ReglasBodegaCentral.CalcularPendienteItemTraslado(
                i.Cantidad, i.CantidadRecibida ?? 0m,
                danMap.GetValueOrDefault(i.ProductoId, 0m),
                falMap.GetValueOrDefault(i.ProductoId, 0m)));
            if (totalPend <= 0m)
                transfer.Estado = "RecibidoConDiferencia";
        }

        AddAudit($"Resolver diferencia ({resolucion})", "InventarioTrasladoRecepcionItem", recItem.Id.ToString(CultureInfo.InvariantCulture), actor,
            $"Diferencia en {transfer.Folio} ({prod.Nombre}: {qtyIncidencia:0.###}) resuelta por {resolucion}. Motivo: {cleanReason}",
            new { recItem.Id, transfer.Folio, resolucion, cantidad = qtyIncidencia, motivo = cleanReason }, "/inventario/traslados");

        await db.SaveChangesAsync(ct);
        await RecalcularEstadoPedidoAsync(transfer.PedidoId, actor, ct); // Decisión 06
        await tx.CommitAsync(ct);
    }

    public async Task<TrasladoCompletoDetalle?> ObtenerTrasladoCompletoAsync(string trasladoId, ActorInventario actor, CancellationToken ct)
    {
        var t = await db.TrasladosInventario.AsNoTracking().SingleOrDefaultAsync(x => x.Id == trasladoId, ct);
        if (t is null || (actor.DesdeBodegaCentral && EsTrasladoOrdinario(t))) return null;

        if (actor.PedidoDesdePos)
        {
            ReglasBodegaCentral.AutorizarRecepcionTraslado(t.DestinoTipo, t.DestinoSucursalId, actor);
            if (t.OrigenTipo != "Bodega" || t.Estado is "Borrador" or "Cancelado") return null;
        }
        else if (actor.Rol is "admin" or "encargado" or "abastecimiento")
        {
            var isOwnBranch = (t.DestinoTipo == "Sucursal" && t.DestinoSucursalId == actor.SucursalId)
                              || (t.OrigenTipo == "Sucursal" && t.OrigenSucursalId == actor.SucursalId);
            if (!isOwnBranch)
                throw new UnauthorizedAccessException("Solo puedes consultar traslados relacionados con tu sucursal.");
        }
        else if (actor.Rol is not ("superadmin" or "inventario"))
        {
            throw new UnauthorizedAccessException("No tienes permiso para consultar traslados.");
        }

        var branches = await db.Sucursales.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Nombre, ct);
        var users = await db.Usuarios.AsNoTracking().ToDictionaryAsync(u => u.Uid, u => u.Username, ct);
        string? pedidoFolio = null;
        if (!string.IsNullOrWhiteSpace(t.PedidoId))
            pedidoFolio = await db.PedidosInventario.AsNoTracking().Where(p => p.Id == t.PedidoId).Select(p => p.Folio).SingleOrDefaultAsync(ct);

        var itemsRaw = await (from i in db.TrasladosInventarioItems.AsNoTracking()
                              where i.TrasladoId == t.Id
                              join p in db.Productos.AsNoTracking() on i.ProductoId equals p.Id
                              orderby p.Nombre
                              select new { i, p.Nombre, Codigo = p.Codigo ?? "",
                          Unidad = t.OrigenTipo == "Bodega" ? (db.ProductosBodega.Where(bp => bp.ProductoId == p.Id && bp.UnidadBase != "")
                              .Select(bp => bp.UnidadBase).FirstOrDefault() ?? p.Unidad) : p.Unidad })
            .ToListAsync(ct);

        var recsRaw = await db.RecepcionesTraslado.AsNoTracking()
            .Where(r => r.TrasladoId == t.Id)
            .OrderByDescending(r => r.RecibidoAt)
            .ToListAsync(ct);
        var recIds = recsRaw.Select(r => r.Id).ToArray();
        var recItemsRaw = recIds.Length == 0
            ? []
            : await (from ri in db.RecepcionesTrasladoItems.AsNoTracking()
                     where recIds.Contains(ri.RecepcionId)
                     join p in db.Productos.AsNoTracking() on ri.ProductoId equals p.Id
                     orderby ri.Id
                     select new { ri, p.Nombre, Codigo = p.Codigo ?? "",
                          Unidad = t.OrigenTipo == "Bodega" ? (db.ProductosBodega.Where(bp => bp.ProductoId == p.Id && bp.UnidadBase != "")
                              .Select(bp => bp.UnidadBase).FirstOrDefault() ?? p.Unidad) : p.Unidad })
                .ToListAsync(ct);

        var danadoPorProd = recItemsRaw.GroupBy(x => x.ri.ProductoId).ToDictionary(g => g.Key, g => g.Sum(x => x.ri.CantidadDanada), StringComparer.Ordinal);
        var faltanteResueltoPorProd = recItemsRaw
            .Where(x => x.ri.FaltanteResolucion is "Devolucion" or "Ajuste")
            .GroupBy(x => x.ri.ProductoId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.ri.CantidadFaltante), StringComparer.Ordinal);
        var origenes = await db.OrigenesTrasladoItem.AsNoTracking().Where(o => o.TrasladoId == t.Id).ToListAsync(ct);
        var itemsDto = itemsRaw.Select(x =>
        {
            var valor = x.i.ValorUnitarioInterno ?? x.i.CostoUnitario;
            var recAcum = x.i.CantidadRecibida ?? 0m;
            var danAcum = danadoPorProd.GetValueOrDefault(x.i.ProductoId, 0m);
            var falResAcum = faltanteResueltoPorProd.GetValueOrDefault(x.i.ProductoId, 0m);
            var pendiente = t.Estado is "Recibido" or "Cancelado"
                ? 0m
                : ReglasBodegaCentral.CalcularPendienteItemTraslado(x.i.Cantidad, recAcum, danAcum, falResAcum);
            return new TrasladoItemCompleto(
                x.i.ProductoId, x.Nombre, x.Codigo, x.Unidad, x.i.Cantidad, recAcum, pendiente,
                x.i.CostoUnitario, valor, x.i.LoteId, x.i.LoteCodigo, x.i.FechaVencimiento,
                x.i.ExistenciaOrigenAnterior, x.i.ExistenciaOrigenPosterior, x.i.ExistenciaDestinoAnterior, x.i.ExistenciaDestinoPosterior,
                x.i.PresentacionNombre, x.i.CantidadPresentacion, x.i.FactorConversion,
                origenes.Where(o => o.ProductoId == x.i.ProductoId)
                    .Select(o => new OpcionOrigen(o.Id, o.Origen, o.CapaId, o.Cantidad, o.CostoUnitario, o.CantidadAceptada, o.CantidadDiferencia)).ToList());
        }).ToArray();

        var recDtos = recsRaw.Select(r =>
        {
            var rItems = recItemsRaw.Where(x => x.ri.RecepcionId == r.Id).Select(x => new TrasladoRecepcionItemDetalle(
                x.ri.Id, x.ri.ProductoId, x.Nombre, x.Codigo, x.Unidad,
                x.ri.CantidadAceptada, x.ri.CantidadFaltante, x.ri.CantidadDanada, x.ri.CantidadSobrante,
                x.ri.ValorUnitarioInterno, decimal.Round(x.ri.CantidadAceptada * x.ri.ValorUnitarioInterno, 2, MidpointRounding.AwayFromZero),
                x.ri.MotivoDiferencia, x.ri.SobranteEstado, x.ri.FaltanteResolucion)).ToArray();
            return new TrasladoRecepcionDetalle(
                r.Id, r.RecibidoAt, users.GetValueOrDefault(r.ActorUid, "Usuario"), r.Observacion, r.EvidenciaUrl,
                rItems.Sum(i => i.MontoAceptado), rItems);
        }).ToArray();

        var hoy = FechaOperativa.Hoy;
        var cargosTraslado = EsTrasladoOrdinario(t) ? db.CreditoInternoCargos.AsNoTracking() : CargosDeCentral();
        var cargosRaw = await cargosTraslado
            .Where(c => c.TrasladoId == t.Id)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);
        var cargosDto = cargosRaw.Select(c => new CreditoCargoFila(
            c.Id, c.SucursalId, branches.GetValueOrDefault(c.SucursalId, "Sucursal"),
            c.TrasladoId ?? "", c.RecepcionId ?? "", c.Folio, c.Fecha, c.FechaVencimiento,
            c.MontoOriginal, c.MontoAjustado, c.MontoAbonado, c.SaldoPendiente, c.Estado,
            c.SaldoPendiente > 0m && c.FechaVencimiento.HasValue && c.FechaVencimiento.Value < hoy)).ToArray();

        var header = new TrasladoHistorialExtendido(
            t.Id,
            string.IsNullOrWhiteSpace(t.Folio) ? $"TR-{t.Id[..Math.Min(8, t.Id.Length)].ToUpperInvariant()}" : t.Folio,
            t.OrigenTipo,
            t.OrigenSucursalId,
            t.OrigenTipo == "Bodega" ? "Bodega central" : branches.GetValueOrDefault(t.OrigenSucursalId ?? "", "Sucursal"),
            t.DestinoTipo,
            t.DestinoSucursalId,
            t.DestinoTipo == "Bodega" ? "Bodega central" : branches.GetValueOrDefault(t.DestinoSucursalId ?? "", "Sucursal"),
            t.Estado,
            t.Motivo,
            t.PedidoId,
            pedidoFolio,
            users.GetValueOrDefault(t.ActorDespachoUid, "Usuario"),
            t.ActorRecepcionUid is not null ? users.GetValueOrDefault(t.ActorRecepcionUid, "Usuario") : "Pendiente",
            t.DespachadoAt,
            t.RecibidoAt,
            itemsDto.Length,
            itemsDto.Sum(i => decimal.Round(i.CantidadEnviada * i.ValorUnitarioInterno, 2, MidpointRounding.AwayFromZero)),
            origenes.Count == 0 ? itemsDto.Sum(i => decimal.Round(i.CantidadRecibidaAcumulada * i.ValorUnitarioInterno, 2, MidpointRounding.AwayFromZero)) : recItemsRaw.Sum(x => decimal.Round(x.ri.CantidadAceptada * x.ri.ValorUnitarioInterno, 2, MidpointRounding.AwayFromZero)),
            t.Estado is "EnTransito" or "RecepcionParcial" or "RecibidoConDiferencia" && itemsDto.Any(i => i.CantidadPendiente > 0m),
            recItemsRaw.Any(x => x.ri.SobranteEstado == "Pendiente"));

        return new TrasladoCompletoDetalle(
            header, itemsDto, recDtos, cargosDto,
            t.CanceladoPor is not null ? users.GetValueOrDefault(t.CanceladoPor, "Usuario") : null,
            t.CanceladoAt,
            t.MotivoCancelacion);
    }

    public Task<IReadOnlyList<TrasladoHistorialExtendido>> ListarTrasladosFiltradosAsync(FiltroTraslados filtro, ActorInventario actor, CancellationToken ct)
        => ConsultarTrasladosAsync(filtro, actor, null, ct);

    private async Task<IReadOnlyList<TrasladoHistorialExtendido>> ConsultarTrasladosAsync(FiltroTraslados filtro, ActorInventario actor, string? pedidoId, CancellationToken ct)
    {
        var query = actor.DesdeBodegaCentral || pedidoId != null
            ? TrasladosDeCentral()
            : db.TrasladosInventario.AsNoTracking();
        if (pedidoId != null) query = query.Where(t => t.PedidoId == pedidoId);

        if (actor.PedidoDesdePos)
        {
            if (string.IsNullOrWhiteSpace(actor.SucursalId)) throw new UnauthorizedAccessException();
            query = query.Where(t => t.OrigenTipo == "Bodega" && t.DestinoTipo == "Sucursal"
                && t.DestinoSucursalId == actor.SucursalId && t.Estado != "Borrador" && t.Estado != "Cancelado");
        }
        else if (actor.Rol is "admin" or "encargado" or "abastecimiento")
        {
            if (string.IsNullOrWhiteSpace(actor.SucursalId)) return [];
            query = query.Where(t => t.DestinoSucursalId == actor.SucursalId || t.OrigenSucursalId == actor.SucursalId);
        }
        else if (actor.Rol is not ("superadmin" or "inventario"))
        {
            throw new UnauthorizedAccessException("No tienes permiso para consultar traslados.");
        }
        else if (!string.IsNullOrWhiteSpace(filtro.SucursalId) && filtro.SucursalId != "all")
        {
            var sid = filtro.SucursalId.Trim();
            query = query.Where(t => t.DestinoSucursalId == sid || t.OrigenSucursalId == sid);
        }

        if (!string.IsNullOrWhiteSpace(filtro.Estado))
            query = query.Where(t => t.Estado == filtro.Estado.Trim());

        if (!string.IsNullOrWhiteSpace(filtro.Folio))
        {
            var pat = $"%{filtro.Folio.Trim()}%";
            query = query.Where(t => EF.Functions.ILike(t.Folio, pat) || EF.Functions.ILike(t.Motivo, pat));
        }

        if (filtro.Desde.HasValue)
        {
            var fromUtc = DateTime.SpecifyKind(filtro.Desde.Value.ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            query = query.Where(t => t.DespachadoAt >= fromUtc);
        }
        if (filtro.Hasta.HasValue)
        {
            var toUtc = DateTime.SpecifyKind(filtro.Hasta.Value.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            query = query.Where(t => t.DespachadoAt < toUtc);
        }

        if (!string.IsNullOrWhiteSpace(filtro.Producto))
        {
            var pat = $"%{filtro.Producto.Trim()}%";
            query = query.Where(t => db.TrasladosInventarioItems.Any(i => i.TrasladoId == t.Id &&
                db.Productos.Any(p => p.Id == i.ProductoId && (EF.Functions.ILike(p.Nombre, pat) || EF.Functions.ILike(p.Codigo ?? "", pat)))));
        }

        var ordenados = query.OrderByDescending(t => t.DespachadoAt);
        var rows = await (actor.PedidoDesdePos ? ordenados : ordenados.Take(150)).ToListAsync(ct);
        if (rows.Count == 0) return [];

        var ids = rows.Select(t => t.Id).ToArray();
        var branches = await db.Sucursales.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Nombre, ct);
        var users = await db.Usuarios.AsNoTracking().ToDictionaryAsync(u => u.Uid, u => u.Username, ct);
        var pedidoIds = rows.Where(r => r.PedidoId is not null).Select(r => r.PedidoId!).Distinct().ToArray();
        var pedidoFolios = pedidoIds.Length == 0
            ? new Dictionary<string, string>()
            : await db.PedidosInventario.AsNoTracking().Where(p => pedidoIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Folio, ct);

        var items = await db.TrasladosInventarioItems.AsNoTracking().Where(i => ids.Contains(i.TrasladoId)).ToListAsync(ct);
        var itemsByT = items.GroupBy(i => i.TrasladoId).ToDictionary(g => g.Key, g => g.ToList());

        var recMetaRows = await (from r in db.RecepcionesTraslado.AsNoTracking()
                                 where ids.Contains(r.TrasladoId)
                                 join ri in db.RecepcionesTrasladoItems.AsNoTracking() on r.Id equals ri.RecepcionId
                                 select new { r.TrasladoId, ri.ProductoId, ri.CantidadAceptada, ri.ValorUnitarioInterno, ri.CantidadDanada, ri.CantidadFaltante, ri.FaltanteResolucion, ri.SobranteEstado })
            .ToListAsync(ct);
        var surplusSet = recMetaRows.Where(x => x.SobranteEstado == "Pendiente").Select(x => x.TrasladoId).ToHashSet(StringComparer.Ordinal);
        var danadoPorTrasladoProd = recMetaRows
            .GroupBy(x => (x.TrasladoId, x.ProductoId))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.CantidadDanada));
        var faltanteResueltoPorTrasladoProd = recMetaRows
            .Where(x => x.FaltanteResolucion is "Devolucion" or "Ajuste")
            .GroupBy(x => (x.TrasladoId, x.ProductoId))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.CantidadFaltante));

        return rows.Select(t =>
        {
            var tItems = itemsByT.GetValueOrDefault(t.Id, []);
            var valEnv = tItems.Sum(i => decimal.Round(i.Cantidad * (i.ValorUnitarioInterno ?? i.CostoUnitario), 2, MidpointRounding.AwayFromZero));
            var valRec = t.OrigenTipo == "Bodega" && recMetaRows.Any(r => r.TrasladoId == t.Id)
                ? recMetaRows.Where(r => r.TrasladoId == t.Id).Sum(r => decimal.Round(r.CantidadAceptada * r.ValorUnitarioInterno, 2, MidpointRounding.AwayFromZero))
                : tItems.Sum(i => decimal.Round((i.CantidadRecibida ?? 0m) * (i.ValorUnitarioInterno ?? i.CostoUnitario), 2, MidpointRounding.AwayFromZero));
            var hasPend = t.Estado is "EnTransito" or "RecepcionParcial" or "RecibidoConDiferencia"
                && tItems.Any(i => ReglasBodegaCentral.CalcularPendienteItemTraslado(
                    i.Cantidad,
                    i.CantidadRecibida ?? 0m,
                    danadoPorTrasladoProd.GetValueOrDefault((t.Id, i.ProductoId), 0m),
                    faltanteResueltoPorTrasladoProd.GetValueOrDefault((t.Id, i.ProductoId), 0m)) > 0m);
            return new TrasladoHistorialExtendido(
                t.Id,
                string.IsNullOrWhiteSpace(t.Folio) ? $"TR-{t.Id[..Math.Min(8, t.Id.Length)].ToUpperInvariant()}" : t.Folio,
                t.OrigenTipo,
                t.OrigenSucursalId,
                t.OrigenTipo == "Bodega" ? "Bodega central" : branches.GetValueOrDefault(t.OrigenSucursalId ?? "", "Sucursal"),
                t.DestinoTipo,
                t.DestinoSucursalId,
                t.DestinoTipo == "Bodega" ? "Bodega central" : branches.GetValueOrDefault(t.DestinoSucursalId ?? "", "Sucursal"),
                t.Estado,
                t.Motivo,
                t.PedidoId,
                t.PedidoId is not null ? pedidoFolios.GetValueOrDefault(t.PedidoId) : null,
                users.GetValueOrDefault(t.ActorDespachoUid, "Usuario"),
                t.ActorRecepcionUid is not null ? users.GetValueOrDefault(t.ActorRecepcionUid, "Usuario") : "Pendiente",
                t.DespachadoAt,
                t.RecibidoAt,
                tItems.Count,
                valEnv,
                valRec,
                hasPend,
                surplusSet.Contains(t.Id));
        }).ToArray();
    }

    // ========================================================================
    // 5. Crédito interno por sucursal (completamente separado de cuentas_por_pagar)
    // ========================================================================
    private IQueryable<InventarioTraslado> TrasladosDeCentral() =>
        db.TrasladosInventario.AsNoTracking().Where(t => t.OrigenTipo == "Bodega" || t.DestinoTipo == "Bodega");

    private IQueryable<InventarioBodegaMovimiento> MovimientosDeCentral()
    {
        var traslados = TrasladosDeCentral();
        return db.MovimientosBodega.AsNoTracking()
            .Where(m => m.TrasladoId == null || traslados.Any(t => t.Id == m.TrasladoId));
    }

    // Un cargo sin procedencia comprobable se conserva fuera de la cuenta de Central.
    private IQueryable<InventarioCreditoCargo> CargosDeCentral() =>
        (
        from c in db.CreditoInternoCargos.AsNoTracking()
        join t in TrasladosDeCentral() on c.TrasladoId equals t.Id
        join r in db.RecepcionesTraslado on c.RecepcionId equals r.Id
        where t.OrigenTipo == "Bodega" && t.DestinoTipo == "Sucursal"
            && t.DestinoSucursalId == c.SucursalId && r.TrasladoId == t.Id
        select c)
        // Cargo de deuda inicial: sin traslado ni recepción, siempre vinculado a un saldo inicial.
        .Concat(db.CreditoInternoCargos.AsNoTracking().Where(c => c.TrasladoId == null
            && db.CreditoSaldosIniciales.Any(s => s.CargoId == c.Id && s.SucursalId == c.SucursalId)));

    private IQueryable<InventarioCreditoAjuste> AjustesDeCentral() =>
        from j in db.CreditoInternoAjustes.AsNoTracking()
        join c in CargosDeCentral() on j.CargoId equals c.Id
        where j.SucursalId == c.SucursalId
        select j;

    private IQueryable<InventarioCreditoAbono> AbonosDeCentral()
    {
        // Un abono histórico puede haberse repartido entre varias procedencias.
        var importes = from a in db.CreditoInternoAplicaciones
                       join c in CargosDeCentral() on a.CargoId equals c.Id
                       group a by new { a.AbonoId, c.SucursalId } into g
                       select new { g.Key.AbonoId, g.Key.SucursalId, Monto = g.Sum(x => x.Monto) };
        return from a in db.CreditoInternoAbonos.AsNoTracking()
               join i in importes on new { AbonoId = a.Id, a.SucursalId } equals new { i.AbonoId, i.SucursalId }
               select new InventarioCreditoAbono
               {
                   Id = a.Id, SucursalId = a.SucursalId, Fecha = a.Fecha, Monto = i.Monto,
                   MetodoPago = a.MetodoPago, Referencia = a.Referencia, Observacion = a.Observacion,
                   ComprobanteUrl = a.ComprobanteUrl, ActorUid = a.ActorUid, CreatedAt = a.CreatedAt,
                   OperacionId = a.OperacionId
               };
    }

    public async Task<EstadoCuentaCreditoInterno> ObtenerEstadoCuentaCreditoAsync(string? sucursalId, DateOnly? desde, DateOnly? hasta, string? estado, ActorInventario actor, CancellationToken ct)
    {
        string scope;
        if (actor.Rol is "admin" or "encargado")
        {
            if (string.IsNullOrWhiteSpace(actor.SucursalId))
                throw new UnauthorizedAccessException("Tu usuario no tiene sucursal asignada.");
            if (!string.IsNullOrWhiteSpace(sucursalId) && sucursalId != "all" && !string.Equals(sucursalId, actor.SucursalId, StringComparison.Ordinal))
                throw new UnauthorizedAccessException("Solo puedes consultar el estado de cuenta de tu sucursal.");
            scope = actor.SucursalId;
        }
        else if (actor.Rol is "superadmin" or "inventario")
        {
            scope = string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId.Trim();
        }
        else
        {
            throw new UnauthorizedAccessException("No tienes permiso para consultar el crédito interno.");
        }

        var branches = await db.Sucursales.AsNoTracking().Where(s => s.Activa).OrderBy(s => s.Nombre).ToListAsync(ct);
        var branchMap = branches.ToDictionary(s => s.Id, s => s.Nombre);
        var users = await db.Usuarios.AsNoTracking().ToDictionaryAsync(u => u.Uid, u => u.Username, ct);
        var configs = await db.CreditoInternoConfigs.AsNoTracking().ToDictionaryAsync(x => x.SucursalId, x => x.DiasVencimiento, ct);

        var centrales = CargosDeCentral();
        var cargosQuery = centrales;
        var abonosQuery = AbonosDeCentral();
        var ajustesQuery = AjustesDeCentral();

        if (scope != "all")
        {
            cargosQuery = cargosQuery.Where(c => c.SucursalId == scope);
            abonosQuery = abonosQuery.Where(a => a.SucursalId == scope);
            ajustesQuery = ajustesQuery.Where(j => j.SucursalId == scope);
        }
        if (desde.HasValue)
        {
            cargosQuery = cargosQuery.Where(c => c.Fecha >= desde.Value);
            abonosQuery = abonosQuery.Where(a => a.Fecha >= desde.Value);
            var fromUtc = DateTime.SpecifyKind(desde.Value.ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            ajustesQuery = ajustesQuery.Where(j => j.CreatedAt >= fromUtc);
        }
        if (hasta.HasValue)
        {
            cargosQuery = cargosQuery.Where(c => c.Fecha <= hasta.Value);
            abonosQuery = abonosQuery.Where(a => a.Fecha <= hasta.Value);
            var toUtc = DateTime.SpecifyKind(hasta.Value.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            ajustesQuery = ajustesQuery.Where(j => j.CreatedAt < toUtc);
        }
        if (!string.IsNullOrWhiteSpace(estado))
            cargosQuery = cargosQuery.Where(c => c.Estado == estado.Trim());

        var cargosRaw = await cargosQuery.OrderByDescending(c => c.Fecha).ThenByDescending(c => c.CreatedAt).Take(300).ToListAsync(ct);
        var abonosRaw = await abonosQuery.OrderByDescending(a => a.Fecha).ThenByDescending(a => a.CreatedAt).Take(200).ToListAsync(ct);
        var ajustesRaw = await ajustesQuery.OrderByDescending(j => j.CreatedAt).Take(200).ToListAsync(ct);

        var cargoFolios = cargosRaw.ToDictionary(c => c.Id, c => c.Folio);
        var missingCargoIds = ajustesRaw.Select(j => j.CargoId).Where(id => !cargoFolios.ContainsKey(id)).Distinct().ToArray();
        if (missingCargoIds.Length > 0)
        {
            var extra = await centrales
                .Where(c => missingCargoIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Folio, ct);
            foreach (var kv in extra) cargoFolios[kv.Key] = kv.Value;
        }

        var hoy = FechaOperativa.Hoy;
        var cargosDto = cargosRaw.Select(c => new CreditoCargoFila(
            c.Id, c.SucursalId, branchMap.GetValueOrDefault(c.SucursalId, c.SucursalId),
            c.TrasladoId ?? "", c.RecepcionId ?? "", c.Folio, c.Fecha, c.FechaVencimiento,
            c.MontoOriginal, c.MontoAjustado, c.MontoAbonado, c.SaldoPendiente, c.Estado,
            c.SaldoPendiente > 0m && c.FechaVencimiento.HasValue && c.FechaVencimiento.Value < hoy)).ToArray();

        var idsAbono = abonosRaw.Select(a => a.Id).ToArray();
        // Opcional: sin el script 105 el estado de cuenta (también visible para sucursales) sigue funcionando.
        var hayAnulaciones = idsAbono.Length > 0 && await db.Database.SqlQuery<bool>($"SELECT to_regclass('inventario_credito_abono_anulaciones') IS NOT NULL AS \"Value\"").SingleAsync(ct);
        HashSet<string> abonosAnulados = !hayAnulaciones ? new(StringComparer.Ordinal) : (await db.Database.SqlQueryRaw<string>(
            "SELECT abono_id AS \"Value\" FROM inventario_credito_abono_anulaciones WHERE abono_id = ANY({0})", (object)idsAbono).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var abonosDto = abonosRaw.Select(a => new CreditoAbonoFila(
            a.Id, a.SucursalId, branchMap.GetValueOrDefault(a.SucursalId, a.SucursalId),
            a.Fecha, a.Monto, a.MetodoPago, a.Referencia, a.Observacion, a.ComprobanteUrl,
            users.GetValueOrDefault(a.ActorUid, "Usuario"), a.CreatedAt, abonosAnulados.Contains(a.Id))).ToArray();

        var ajustesDto = ajustesRaw.Select(j => new CreditoAjusteFila(
            j.Id, j.CargoId, cargoFolios.GetValueOrDefault(j.CargoId, "Cargo"),
            j.SucursalId, branchMap.GetValueOrDefault(j.SucursalId, j.SucursalId),
            j.Tipo, j.Monto, j.Motivo, users.GetValueOrDefault(j.ActorUid, "Usuario"), j.CreatedAt)).ToArray();

        // Resumen global por sucursal (siempre sobre todos los cargos sin paginar)
        var allCargosScope = await centrales
            .Where(c => scope == "all" || c.SucursalId == scope)
            .ToListAsync(ct);

        // Saldo a favor: crédito de devoluciones a Central que no encontró cargos pendientes que compensar.
        var saldosAFavor = (await db.Database.SqlQuery<SaldoSucursalFila>($"""
            SELECT d.sucursal_id AS "SucursalId", COALESCE(SUM(d.disponible),0) AS "Monto"
            FROM inventario_devoluciones_bodega d
            WHERE d.disponible > 0
              AND EXISTS (SELECT 1 FROM inventario_traslados t WHERE t.id=d.traslado_id
                          AND t.origen_tipo='Bodega' AND t.destino_tipo='Sucursal' AND t.destino_sucursal_id=d.sucursal_id)
            GROUP BY d.sucursal_id
            """).ToListAsync(ct)).ToDictionary(x => x.SucursalId, x => x.Monto);

        // Saldos iniciales: la deuda vive en su cargo; el saldo a favor disponible se suma al saldo a favor de la sucursal.
        var saldosIniciales = await db.CreditoSaldosIniciales.AsNoTracking()
            .Where(x => scope == "all" || x.SucursalId == scope)
            .OrderBy(x => x.Estado).ThenByDescending(x => x.Creado).ToListAsync(ct);
        var cargosIniciales = saldosIniciales.Where(x => x.CargoId != null).Select(x => x.CargoId!).ToArray();
        var saldoCargoInicial = cargosIniciales.Length == 0 ? new Dictionary<string, decimal>()
            : (await db.CreditoInternoCargos.AsNoTracking().Where(c => cargosIniciales.Contains(c.Id)).ToListAsync(ct))
                .ToDictionary(c => c.Id, c => c.SaldoPendiente);
        foreach (var favor in saldosIniciales.Where(x => x.Tipo == "AFavor" && x.Estado == "Activo" && x.Disponible > 0m))
            saldosAFavor[favor.SucursalId] = saldosAFavor.GetValueOrDefault(favor.SucursalId) + favor.Disponible;
        var saldosInicialesDto = saldosIniciales.Select(x => new SaldoInicialFila(
            x.Id, x.SucursalId, branchMap.GetValueOrDefault(x.SucursalId, x.SucursalId), x.Tipo, x.Monto, x.FechaCorte, x.Observaciones,
            x.Tipo == "Deuda" ? (x.Estado == "Activo" ? saldoCargoInicial.GetValueOrDefault(x.CargoId ?? "") : 0m) : x.Disponible,
            x.Estado, users.GetValueOrDefault(x.ActorUid, "Usuario"), x.Creado,
            x.CorregidoPorUid is null ? null : users.GetValueOrDefault(x.CorregidoPorUid, "Usuario"), x.CorregidoAt,
            x.AnuladoPor is null ? null : users.GetValueOrDefault(x.AnuladoPor, "Usuario"), x.AnuladoAt, x.MotivoAnulacion, x.CargoId)).ToArray();

        var visibleBranches = scope == "all" ? branches : branches.Where(b => b.Id == scope).ToList();
        var summary = visibleBranches.Select(b =>
        {
            var bCargos = allCargosScope.Where(c => c.SucursalId == b.Id).ToList();
            return new CreditoSucursalSaldo(
                b.Id,
                b.Nombre,
                configs.GetValueOrDefault(b.Id),
                bCargos.Sum(c => c.MontoOriginal),
                bCargos.Sum(c => c.MontoAjustado),
                bCargos.Sum(c => c.MontoAbonado),
                bCargos.Sum(c => c.SaldoPendiente),
                bCargos.Where(c => c.SaldoPendiente > 0m && c.FechaVencimiento.HasValue && c.FechaVencimiento.Value < hoy).Sum(c => c.SaldoPendiente),
                bCargos.Count(c => c.SaldoPendiente > 0m),
                decimal.Round(saldosAFavor.GetValueOrDefault(b.Id), 2, MidpointRounding.AwayFromZero));
        }).ToArray();

        return new EstadoCuentaCreditoInterno(
            scope,
            summary.Sum(x => x.TotalCargos),
            summary.Sum(x => x.TotalAjustes),
            summary.Sum(x => x.TotalAbonos),
            summary.Sum(x => x.SaldoPendiente),
            summary.Sum(x => x.SaldoVencido),
            summary,
            cargosDto,
            abonosDto,
            ajustesDto,
            saldosInicialesDto);
    }

    public Task<string> RegistrarAbonoCreditoAsync(RegistrarAbonoCreditoDatos datos, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(() => RegistrarAbonoCreditoTxAsync(datos, actor, ct), ct);

    private async Task<string> RegistrarAbonoCreditoTxAsync(RegistrarAbonoCreditoDatos datos, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirSuperadmin(actor, "registrar abonos de crédito interno");
        if (!Guid.TryParse(datos.OperacionId, out var opGuid) || opGuid == Guid.Empty)
            throw new InvalidOperationException("Identificador de operación inválido.");
        var operationId = opGuid.ToString("D");

        if (datos.Monto <= 0m || datos.Monto > ReglasBodegaCentral.MaximoMonto || decimal.Round(datos.Monto, 2) != datos.Monto)
            throw new InvalidOperationException("El monto del abono debe ser mayor a cero con hasta dos decimales.");
        if (!ReglasBodegaCentral.MetodosPagoInterno.Contains(datos.MetodoPago ?? ""))
            throw new InvalidOperationException("Selecciona un método de pago válido.");
        if (datos.Fecha > FechaOperativa.Hoy)
            throw new InvalidOperationException("La fecha del abono no puede ser futura.");
        ReglasBodegaCentral.ValidarComprobanteUrl(datos.ComprobanteUrl);

        await ValidarSucursalActivaAsync(datos.SucursalId, ct);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var prev = await db.CreditoInternoAbonos.AsNoTracking().SingleOrDefaultAsync(a => a.OperacionId == operationId, ct);
        if (prev is not null)
        {
            if (!await AbonosDeCentral().AnyAsync(a => a.Id == prev.Id, ct))
                throw new InvalidOperationException("El abono no corresponde a Central.");
            if (prev.SucursalId != datos.SucursalId || prev.Monto != datos.Monto)
                throw new InvalidOperationException("Este identificador de abono ya fue utilizado con otros datos.");
            return prev.Id;
        }

        var centrales = CargosDeCentral();
        List<InventarioCreditoCargo> openCargos;
        if (!string.IsNullOrWhiteSpace(datos.CargoIdEspecifico))
        {
            var single = await db.CreditoInternoCargos
                .FromSqlInterpolated($"SELECT * FROM inventario_credito_cargos WHERE id={datos.CargoIdEspecifico} AND sucursal_id={datos.SucursalId} FOR UPDATE")
                .Where(c => centrales.Any(x => x.Id == c.Id))
                // «centrales» es AsNoTracking y eso alcanza a toda la consulta: sin esto el saldo no se guardaría.
                .AsTracking()
                .SingleOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("El cargo seleccionado no existe para esta sucursal.");
            openCargos = [single];
        }
        else
        {
            openCargos = await db.CreditoInternoCargos
                .FromSqlInterpolated($"SELECT * FROM inventario_credito_cargos WHERE sucursal_id={datos.SucursalId} AND estado IN ('Pendiente','Parcial') ORDER BY fecha ASC, created_at ASC FOR UPDATE")
                .Where(c => centrales.Any(x => x.Id == c.Id))
                // «centrales» es AsNoTracking y eso alcanza a toda la consulta: sin esto el saldo no se guardaría.
                .AsTracking()
                .OrderBy(c => c.Fecha).ThenBy(c => c.CreatedAt).ThenBy(c => c.Id)
                .ToListAsync(ct);
        }

        var saldoTotal = openCargos.Sum(c => c.SaldoPendiente);
        if (saldoTotal <= 0m)
            throw new InvalidOperationException("No hay cargos pendientes de pago para aplicar este abono.");
        if (datos.Monto > saldoTotal)
            throw new InvalidOperationException($"El abono (Q {datos.Monto:0.00}) supera el saldo pendiente disponible (Q {saldoTotal:0.00}).");

        var now = DateTime.UtcNow;
        var abono = new InventarioCreditoAbono
        {
            Id = Guid.NewGuid().ToString("N"),
            SucursalId = datos.SucursalId,
            OperacionId = operationId,
            Fecha = datos.Fecha,
            Monto = datos.Monto,
            MetodoPago = datos.MetodoPago ?? "Transferencia",
            Referencia = (datos.Referencia ?? "").Trim(),
            Observacion = (datos.Observacion ?? "").Trim(),
            ComprobanteUrl = (datos.ComprobanteUrl ?? "").Trim(),
            ActorUid = actor.Uid,
            CreatedAt = now
        };
        db.CreditoInternoAbonos.Add(abono);
        await db.SaveChangesAsync(ct);

        var restante = datos.Monto;
        var aplicados = new List<object>();
        foreach (var cargo in openCargos)
        {
            if (restante <= 0m) break;
            var saldo = cargo.SaldoPendiente;
            if (saldo <= 0m) continue;
            var aplicar = Math.Min(restante, saldo);
            cargo.MontoAbonado = decimal.Round(cargo.MontoAbonado + aplicar, 2, MidpointRounding.AwayFromZero);
            cargo.Estado = ReglasBodegaCentral.CalcularEstadoCargoCredito(cargo.MontoOriginal, cargo.MontoAjustado, cargo.MontoAbonado);
            cargo.UpdatedAt = now;
            db.CreditoInternoAplicaciones.Add(new InventarioCreditoAbonoAplicacion
            {
                AbonoId = abono.Id,
                CargoId = cargo.Id,
                Monto = aplicar
            });
            aplicados.Add(new { cargo.Id, cargo.Folio, aplicar });
            restante = decimal.Round(restante - aplicar, 2, MidpointRounding.AwayFromZero);
        }

        AddAudit("Registrar abono de crédito interno", "InventarioCreditoAbono", abono.Id, actor,
            $"Abono interno Q {datos.Monto:0.00} en sucursal {datos.SucursalId} ({datos.MetodoPago})",
            new { abono.Id, datos.SucursalId, datos.Monto, datos.MetodoPago, datos.Referencia, aplicados }, "/inventario/traslados");

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return abono.Id;
    }

    /// <summary>
    /// Anula un abono de una sucursal conservando el abono y sus aplicaciones: revierte el monto abonado de cada cargo
    /// y registra la anulación aparte, con su motivo y responsable.
    /// </summary>
    public Task AnularAbonoCreditoAsync(string abonoId, string motivo, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(async () => { await AnularAbonoCreditoTxAsync(abonoId, motivo, actor, ct); return true; }, ct);

    private async Task AnularAbonoCreditoTxAsync(string abonoId, string motivo, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirSuperadmin(actor, "anular abonos de crédito interno");
        if (string.IsNullOrWhiteSpace(motivo) || motivo.Trim().Length > 300)
            throw new InvalidOperationException("Indica un motivo de hasta 300 caracteres.");
        motivo = motivo.Trim();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var abono = await db.CreditoInternoAbonos.FromSqlInterpolated($"SELECT * FROM inventario_credito_abonos WHERE id={abonoId} FOR UPDATE")
            .SingleOrDefaultAsync(ct) ?? throw new InvalidOperationException("El abono no existe.");
        if (!await AbonosDeCentral().AnyAsync(a => a.Id == abono.Id, ct))
            throw new InvalidOperationException("El abono no corresponde a Bodega Central.");
        if (await db.Database.SqlQuery<bool>($"SELECT EXISTS(SELECT 1 FROM inventario_credito_abono_anulaciones WHERE abono_id={abono.Id}) AS \"Value\"").SingleAsync(ct))
            throw new InvalidOperationException("El abono ya fue anulado.");
        var aplicaciones = await db.CreditoInternoAplicaciones.AsNoTracking().Where(x => x.AbonoId == abono.Id).ToListAsync(ct);
        var now = DateTime.UtcNow;
        var revertidos = new List<object>();
        foreach (var ap in aplicaciones.OrderBy(x => x.CargoId, StringComparer.Ordinal))
        {
            var cargo = await db.CreditoInternoCargos.FromSqlInterpolated($"SELECT * FROM inventario_credito_cargos WHERE id={ap.CargoId} FOR UPDATE").SingleAsync(ct);
            if (cargo.MontoAbonado < ap.Monto)
                throw new InvalidOperationException($"El cargo {cargo.Folio} no conserva el abono aplicado; revisa su historial.");
            cargo.MontoAbonado = decimal.Round(cargo.MontoAbonado - ap.Monto, 2, MidpointRounding.AwayFromZero);
            if (cargo.Estado != "Anulado")
                cargo.Estado = ReglasBodegaCentral.CalcularEstadoCargoCredito(cargo.MontoOriginal, cargo.MontoAjustado, cargo.MontoAbonado);
            cargo.UpdatedAt = now;
            revertidos.Add(new { cargo.Id, cargo.Folio, ap.Monto });
        }
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO inventario_credito_abono_anulaciones(abono_id,monto,motivo,actor_uid) VALUES ({abono.Id},{abono.Monto},{motivo},{actor.Uid})
            """, ct);
        AddAudit("Anular abono de crédito interno", "InventarioCreditoAbono", abono.Id, actor,
            $"Anulación de abono Q {abono.Monto:0.00} de la sucursal {abono.SucursalId}. {motivo}",
            new { abono.Id, abono.SucursalId, abono.Monto, abono.Fecha, abono.Referencia, revertidos, motivo }, "/inventario/traslados");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public Task<string> RegistrarAjusteCreditoAsync(RegistrarAjusteCreditoDatos datos, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(() => RegistrarAjusteCreditoTxAsync(datos, actor, ct), ct);

    private async Task<string> RegistrarAjusteCreditoTxAsync(RegistrarAjusteCreditoDatos datos, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirSuperadmin(actor, "registrar ajustes o anulaciones de crédito interno");
        if (!Guid.TryParse(datos.OperacionId, out var opGuid) || opGuid == Guid.Empty)
            throw new InvalidOperationException("Identificador de operación inválido.");
        var operationId = opGuid.ToString("D");

        if (datos.Tipo is not ("Devolucion" or "Correccion" or "Anulacion"))
            throw new InvalidOperationException("Tipo de ajuste de crédito inválido.");
        var motivo = (datos.Motivo ?? "").Trim();
        if (motivo.Length is 0 or > 300)
            throw new InvalidOperationException("Indica un motivo obligatorio de hasta 300 caracteres.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var prev = await db.CreditoInternoAjustes.AsNoTracking().SingleOrDefaultAsync(j => j.OperacionId == operationId, ct);
        if (prev is not null)
        {
            if (prev.CargoId != datos.CargoId || !await AjustesDeCentral().AnyAsync(j => j.Id == prev.Id, ct))
                throw new InvalidOperationException("El ajuste no corresponde al cargo de Central.");
            return prev.Id;
        }

        var centrales = CargosDeCentral();
        var cargo = await db.CreditoInternoCargos
            .FromSqlInterpolated($"SELECT * FROM inventario_credito_cargos WHERE id={datos.CargoId} FOR UPDATE")
            .Where(c => centrales.Any(x => x.Id == c.Id))
                // «centrales» es AsNoTracking y eso alcanza a toda la consulta: sin esto el saldo no se guardaría.
                .AsTracking()
            .SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Cargo interno no encontrado.");

        if (cargo.Estado == "Anulado")
            throw new InvalidOperationException("El cargo ya está anulado.");

        decimal delta;
        if (datos.Tipo == "Anulacion")
        {
            if (cargo.MontoAbonado > 0m)
                throw new InvalidOperationException("No se puede anular totalmente un cargo con abonos aplicados. Registra un ajuste por devolución sobre el saldo pendiente.");
            delta = -decimal.Round(cargo.MontoOriginal + cargo.MontoAjustado, 2, MidpointRounding.AwayFromZero);
            if (delta == 0m) throw new InvalidOperationException("El cargo ya tiene saldo cero.");
        }
        else if (datos.Tipo == "Devolucion")
        {
            var absMonto = Math.Abs(datos.Monto);
            if (absMonto <= 0m || decimal.Round(absMonto, 2) != absMonto)
                throw new InvalidOperationException("Indica un monto de devolución mayor a cero con hasta dos decimales.");
            delta = -absMonto;
        }
        else
        {
            if (datos.Monto == 0m || decimal.Round(datos.Monto, 2) != datos.Monto)
                throw new InvalidOperationException("Indica un monto de corrección distinto de cero con hasta dos decimales.");
            delta = datos.Monto;
        }

        var nuevoAjuste = decimal.Round(cargo.MontoAjustado + delta, 2, MidpointRounding.AwayFromZero);
        var nuevoSaldo = decimal.Round(cargo.MontoOriginal + nuevoAjuste - cargo.MontoAbonado, 2, MidpointRounding.AwayFromZero);
        if (nuevoSaldo < 0m)
            throw new InvalidOperationException($"El ajuste supera el saldo pendiente del cargo (Q {cargo.SaldoPendiente:0.00}).");

        var now = DateTime.UtcNow;
        cargo.MontoAjustado = nuevoAjuste;
        cargo.Estado = ReglasBodegaCentral.CalcularEstadoCargoCredito(cargo.MontoOriginal, cargo.MontoAjustado, cargo.MontoAbonado, datos.Tipo == "Anulacion");
        cargo.UpdatedAt = now;

        var ajuste = new InventarioCreditoAjuste
        {
            Id = Guid.NewGuid().ToString("N"),
            CargoId = cargo.Id,
            SucursalId = cargo.SucursalId,
            OperacionId = operationId,
            Tipo = datos.Tipo,
            Monto = delta,
            Motivo = motivo,
            ActorUid = actor.Uid,
            CreatedAt = now
        };
        db.CreditoInternoAjustes.Add(ajuste);

        AddAudit($"Ajuste de crédito interno ({datos.Tipo})", "InventarioCreditoAjuste", ajuste.Id, actor,
            $"{datos.Tipo} en cargo {cargo.Folio} por Q {delta:0.00}. Motivo: {motivo}",
            new { ajusteId = ajuste.Id, cargoId = cargo.Id, cargo.Folio, datos.Tipo, delta, nuevoSaldo, motivo }, "/inventario/traslados");

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ajuste.Id;
    }

    public async Task ConfigurarVencimientoSucursalAsync(string sucursalId, int? diasVencimiento, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirSuperadmin(actor, "configurar días de vencimiento de crédito interno");
        await ValidarSucursalActivaAsync(sucursalId, ct);
        if (diasVencimiento.HasValue && (diasVencimiento.Value < 0 || diasVencimiento.Value > 365))
            throw new InvalidOperationException("Los días de vencimiento deben estar entre 0 y 365 (o vacío para sin vencimiento).");

        var now = DateTime.UtcNow;
        var cfg = await db.CreditoInternoConfigs.SingleOrDefaultAsync(x => x.SucursalId == sucursalId, ct);
        if (cfg is null)
            db.CreditoInternoConfigs.Add(new InventarioCreditoConfigSucursal { SucursalId = sucursalId, DiasVencimiento = diasVencimiento, UpdatedAt = now });
        else
        {
            cfg.DiasVencimiento = diasVencimiento;
            cfg.UpdatedAt = now;
        }

        AddAudit("Configurar vencimiento crédito interno", "InventarioCreditoConfigSucursal", sucursalId, actor,
            $"Vencimiento crédito interno sucursal {sucursalId}: {(diasVencimiento.HasValue ? $"{diasVencimiento.Value} días" : "Sin vencimiento")}",
            new { sucursalId, diasVencimiento }, "/inventario/traslados");

        await db.SaveChangesAsync(ct);
    }

    // ========================================================================
    // 6. Reportes filtrables de Bodega Central
    // ========================================================================
    public async Task<ReportesBodegaResumen> ObtenerReportesBodegaAsync(FiltroReportesBodega filtro, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "consultar reportes de bodega central");

        var allTransfers = await ListarTrasladosFiltradosAsync(
            new FiltroTraslados(filtro.SucursalId, null, filtro.Producto, filtro.Folio, filtro.Desde, filtro.Hasta), actor with { DesdeBodegaCentral = true }, ct);
        var inTransit = allTransfers.Where(t => t.Estado is "EnTransito" or "RecepcionParcial").ToArray();

        // Diferencias de recepción
        var diffQuery = from ri in db.RecepcionesTrasladoItems.AsNoTracking()
                        where ri.CantidadFaltante > 0m || ri.CantidadDanada > 0m || ri.CantidadSobrante > 0m
                        join r in db.RecepcionesTraslado.AsNoTracking() on ri.RecepcionId equals r.Id
                        join t in TrasladosDeCentral() on r.TrasladoId equals t.Id
                        join p in db.Productos.AsNoTracking() on ri.ProductoId equals p.Id
                        join s0 in db.Sucursales.AsNoTracking() on t.DestinoSucursalId equals s0.Id into sg
                        from s in sg.DefaultIfEmpty()
                        select new { ri, r, t, p.Nombre,
                            Unidad = t.OrigenTipo == "Bodega" ? (db.ProductosBodega.Where(bp => bp.ProductoId == p.Id && bp.UnidadBase != "")
                                .Select(bp => bp.UnidadBase).FirstOrDefault() ?? p.Unidad) : p.Unidad, Sucursal = t.DestinoTipo == "Bodega" ? "Bodega central" : (s != null ? s.Nombre : "Sucursal") };

        if (!string.IsNullOrWhiteSpace(filtro.SucursalId) && filtro.SucursalId != "all")
            diffQuery = diffQuery.Where(x => x.t.DestinoSucursalId == filtro.SucursalId);
        if (!string.IsNullOrWhiteSpace(filtro.Folio))
        {
            var pat = $"%{filtro.Folio.Trim()}%";
            diffQuery = diffQuery.Where(x => EF.Functions.ILike(x.t.Folio, pat));
        }
        if (!string.IsNullOrWhiteSpace(filtro.Producto))
        {
            var pat = $"%{filtro.Producto.Trim()}%";
            diffQuery = diffQuery.Where(x => EF.Functions.ILike(x.Nombre, pat));
        }
        if (filtro.Desde.HasValue)
        {
            var fromUtc = DateTime.SpecifyKind(filtro.Desde.Value.ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            diffQuery = diffQuery.Where(x => x.r.RecibidoAt >= fromUtc);
        }
        if (filtro.Hasta.HasValue)
        {
            var toUtc = DateTime.SpecifyKind(filtro.Hasta.Value.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            diffQuery = diffQuery.Where(x => x.r.RecibidoAt < toUtc);
        }

        var diffs = await diffQuery.OrderByDescending(x => x.r.RecibidoAt).Take(150)
            .Select(x => new DiferenciaRecepcionReporteFila(
                x.ri.Id, x.t.Id, x.t.Folio, x.r.RecibidoAt, x.Sucursal, x.Nombre, x.Unidad,
                x.ri.CantidadAceptada, x.ri.CantidadFaltante, x.ri.CantidadDanada, x.ri.CantidadSobrante,
                x.ri.MotivoDiferencia, x.ri.SobranteEstado, x.ri.FaltanteResolucion, x.r.EvidenciaUrl))
            .ToListAsync(ct);

        var allLotes = await ListarLotesBodegaAsync(null, true, ct);
        var lotesAlerta = allLotes
            .Where(l => l.EstadoVencimiento is "Vencido" or "PorVencer")
            .Where(l => string.IsNullOrWhiteSpace(filtro.Producto) || l.Producto.Contains(filtro.Producto.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var pedidos = await ListarPedidosAsync(new FiltroPedidos(filtro.SucursalId, null, filtro.Folio, filtro.Desde, filtro.Hasta), actor, ct);
        var pedidosPend = pedidos.Where(p => p.Estado is "Solicitado" or "EnRevision" or "Aprobado" or "Preparando" or "AtendidoParcial" or "PendienteConciliacion").ToArray();

        var credito = await ObtenerEstadoCuentaCreditoAsync(filtro.SucursalId, filtro.Desde, filtro.Hasta, null, actor, ct);

        var adicionales = await ReportesAdicionalesAsync(filtro, ct);
        return new ReportesBodegaResumen(inTransit, diffs, lotesAlerta, pedidosPend, credito.ResumenSucursales, adicionales);
    }

    // ========================================================================
    // Helpers transaccionales internos
    // ========================================================================
    /// <returns>Cost: en Bodega Central, costo ponderado real de lo que sale (lotes consumidos y, para la parte sin lote,
    /// costo promedio de la ubicación). Sin margen y sin sustituir por el costo del catálogo.</returns>
    private async Task<(decimal Before, decimal After, long? LotId, string LotCode, DateOnly? LotVenc, decimal Cost, string? Lotes)> DescontarOrigenConFefoAsync(
        InventarioTraslado transfer, Producto prod, decimal qty, long? explicitLotId, DateOnly hoy, DateTime now, ActorInventario actor, CancellationToken ct,
        string? presentacionNombre = null, decimal? cantidadPresentacion = null, decimal? factorConversion = null, long? incidencia = null,
        decimal? costoOrdinario = null)
    {
        if (transfer.OrigenTipo == "Bodega" || transfer.DestinoTipo == "Bodega")
        {
            var control = await db.ProductosBodega.AsNoTracking().SingleOrDefaultAsync(x => x.ProductoId == prod.Id, ct);
            // La conversión de unidades se aplica al acreditar la sucursal en despachos de Central; los traslados
            // hacia Bodega Central de productos con equivalencia distinta de 1 siguen sin conversión disponible.
            if (control is { FactorMaestro: not 1m } && !(transfer.OrigenTipo == "Bodega" && transfer.DestinoTipo == "Sucursal"))
                throw new InvalidOperationException($"El traslado de {prod.Nombre} hacia Bodega Central requiere conversión de unidades no disponible.");
            if (transfer.OrigenTipo == "Bodega" && transfer.DestinoTipo == "Sucursal" && control != null)
            {
                if (!control.Habilitado)
                    throw new InvalidOperationException($"«{prod.Nombre}» está deshabilitado en Bodega Central.");
                ReglasBodegaCentral.ConvertirAUnidadRestaurante(qty, 0m, control.FactorMaestro);
            }
            if (control is { Fraccionable: false } && qty % 1m != 0m)
                throw new InvalidOperationException($"{prod.Nombre} requiere cantidades enteras.");
        }
        var consumo = new Dictionary<long, decimal>();
        long? lotIdUsed = explicitLotId;
        var lotCodeUsed = "";
        DateOnly? lotVencUsed = null;

        if (transfer.OrigenTipo == "Bodega")
        {
            var stock = await db.ExistenciasBodega
                .FromSqlInterpolated($"SELECT * FROM inventario_bodega_existencias WHERE producto_id={prod.Id} FOR UPDATE")
                .SingleOrDefaultAsync(ct);
            var before = stock?.Cantidad ?? 0m;
            var after = ReglasTrasladoInventario.Descontar(before, qty);
            // Decisión 12: primero se toma lo comprado por encargo para este pedido (costo específico de su compra);
            // el resto sale de la existencia ordinaria al promedio ponderado móvil. Los lotes controlan cantidades y FEFO.
            var planEncargo = incidencia.HasValue ? new List<ConsumoCapa>() : await PlanConsumoEncargoAsync(transfer, prod.Id, qty, ct);
            var cantidadEncargo = planEncargo.Sum(x => x.Cantidad);
            if (planEncargo.Any(x => x.Capa.CostoUnitario <= 0m))
                throw new InvalidOperationException("El encargo tiene un costo pendiente.");
            var valorEncargo = planEncargo.Sum(x => x.Cantidad * x.Capa.CostoUnitario);
            var cantidadOrdinaria = decimal.Round(qty - cantidadEncargo, 3, MidpointRounding.AwayFromZero);
            if (cantidadOrdinaria > 0m) ReglasBodegaCentral.ExigirExistenciaValorizada(stock, cantidadOrdinaria, prod.Nombre);
            if (stock is null) throw new InvalidOperationException($"«{prod.Nombre}» no tiene existencia en Bodega Central.");
            var costoPromedio = stock.CostoPromedio;
            var excluirPendientes = stock.CantidadPendiente > 0m;
            var valorSalida = 0m;

            var lotes = await db.LotesBodega
                .FromSqlInterpolated($"SELECT * FROM inventario_bodega_lotes WHERE producto_id={prod.Id} AND cantidad_disponible > 0 ORDER BY fecha_vencimiento ASC NULLS LAST, id ASC FOR UPDATE")
                .ToListAsync(ct);
            var sinLote = before - lotes.Sum(l => l.CantidadDisponible);
            if (sinLote < 0m) throw new InvalidOperationException("Los saldos de lotes superan la existencia física.");
            var reservas = await db.CapasEncargo.AsNoTracking()
                .Where(c => c.ProductoId == prod.Id && c.Cantidad > 0m)
                .GroupBy(c => c.CompraId).Select(g => new { Compra = g.Key, Cantidad = g.Sum(c => c.Cantidad) })
                .ToDictionaryAsync(g => g.Compra, g => g.Cantidad, ct);
            var porCompra = planEncargo.GroupBy(c => c.Capa.CompraId).ToDictionary(g => g.Key, g => g.Sum(c => c.Cantidad));
            var ordinarioPendiente = cantidadOrdinaria;
            foreach (var lote in lotes)
            {
                var compra = lote.CompraId ?? "";
                var reservado = Math.Min(lote.CantidadDisponible, reservas.GetValueOrDefault(compra));
                reservas[compra] = reservas.GetValueOrDefault(compra) - reservado;
                if ((explicitLotId.HasValue && lote.Id != explicitLotId.Value) || lote.FechaVencimiento < hoy ||
                    (excluirPendientes && lote.CostoPendiente)) continue;
                var deEncargo = Math.Min(reservado, porCompra.GetValueOrDefault(compra));
                var normal = Math.Min(ordinarioPendiente, lote.CantidadDisponible - reservado);
                var tomar = deEncargo + normal;
                if (tomar <= 0m) continue;
                porCompra[compra] = porCompra.GetValueOrDefault(compra) - deEncargo;
                ordinarioPendiente -= normal;
                lote.CantidadDisponible -= tomar;
                lote.UpdatedAt = now;
                consumo[lote.Id] = tomar;
                if (consumo.Count == 1)
                {
                    lotIdUsed = lote.Id;
                    lotCodeUsed = lote.CodigoLote;
                    lotVencUsed = lote.FechaVencimiento;
                }
            }
            if (explicitLotId.HasValue && consumo.GetValueOrDefault(explicitLotId.Value) != qty)
                throw new InvalidOperationException("El lote elegido no cubre el despacho respetando reservas y vencimientos. Revisa el lote o usa FEFO.");
            if (porCompra.Any(x => x.Value > reservas.GetValueOrDefault(x.Key)) ||
                ordinarioPendiente > sinLote - reservas.Values.Sum())
                throw new InvalidOperationException($"No hay suficiente saldo vigente de «{prod.Nombre}» del origen solicitado. Revisa lotes, costos y reservas.");
            valorSalida = qty * costoPromedio;

            // Decisión 12: valor del despacho = parte ordinaria al promedio + parte de encargo a su costo de compra.
            if (cantidadEncargo > 0m) valorSalida = cantidadOrdinaria * costoPromedio + valorEncargo;

            // El documento de despacho conserva 4 decimales; el Kardex de Central registra el promedio con 6.
            var costoSalida = qty > 0m ? decimal.Round(valorSalida / qty, 4, MidpointRounding.AwayFromZero) : 0m;
            ReglasBodegaCentral.ExigirCostoDespacho(costoSalida, prod.Nombre);
            if (transfer.DestinoTipo == "Sucursal")
                ReglasBodegaCentral.ConvertirAUnidadRestaurante(qty, valorSalida / qty, await FactorMaestroAsync(prod.Id, ct));

            ReglasBodegaCentral.AplicarSalidaCentral(stock, before, cantidadOrdinaria, pendientePrimero: false);
            AplicarConsumoEncargo(transfer, prod.Id, planEncargo, cantidadOrdinaria, costoPromedio, stock, actor, now);
            stock.Cantidad = after;
            stock.UpdatedAt = now;

            db.MovimientosBodega.Add(new InventarioBodegaMovimiento
            {
                ProductoId = prod.Id,
                Tipo = incidencia.HasValue ? "Ajuste" : "TrasladoSalida",
                Cantidad = -qty,
                ExistenciaAnterior = before,
                ExistenciaPosterior = after,
                CostoUnitario = cantidadEncargo > 0m ? costoSalida : costoPromedio,
                Referencia = transfer.Folio,
                Observacion = incidencia.HasValue ? $"Salida por sobrante aprobado {incidencia} · {lotCodeUsed}" : string.IsNullOrWhiteSpace(lotCodeUsed) ? transfer.Motivo : $"{transfer.Motivo} · Lote {lotCodeUsed}",
                PresentacionNombre = (presentacionNombre ?? "").Trim(),
                CantidadPresentacion = cantidadPresentacion,
                FactorConversion = factorConversion,
                ActorUid = actor.Uid,
                TrasladoId = transfer.Id,
                CreatedAt = now
            });
            return (before, after, lotIdUsed, lotCodeUsed, lotVencUsed, costoSalida, JsonSerializer.Serialize(consumo));
        }
        else
        {
            var stock = await db.ExistenciasInventario
                .FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id={transfer.OrigenSucursalId!} AND producto_id={prod.Id} FOR UPDATE")
                .SingleOrDefaultAsync(ct);
            var before = stock?.Cantidad ?? 0m;
            var after = ReglasTrasladoInventario.Descontar(before, qty);
            var costoSucursal = decimal.Round(stock?.CostoPromedio ?? 0m, 4, MidpointRounding.AwayFromZero);
            // Traslado ordinario o sucursal sin costo propio: se usa el mismo costo que producción (catálogo del producto).
            if (costoOrdinario.HasValue) costoSucursal = Math.Max(0m, costoOrdinario.Value);
            else if (costoSucursal <= 0m) costoSucursal = Math.Max(0m, prod.CostoUnitario);
            if (stock is null) db.ExistenciasInventario.Add(new InventarioExistencia { SucursalId = transfer.OrigenSucursalId!, ProductoId = prod.Id, Cantidad = after, UpdatedAt = now });
            else { stock.Cantidad = after; stock.UpdatedAt = now; }

            db.MovimientosInventario.Add(new InventarioMovimiento
            {
                Id = Guid.NewGuid().ToString("N"),
                SucursalId = transfer.OrigenSucursalId!,
                ProductoId = prod.Id,
                Tipo = "TrasladoSalida",
                Cantidad = -qty,
                CostoUnitario = costoSucursal,
                Referencia = transfer.Folio,
                Observacion = transfer.Motivo,
                ActorUid = actor.Uid,
                CreatedAt = now,
                ExistenciaAnterior = before,
                ExistenciaPosterior = after,
                TrasladoId = transfer.Id
            });
            return (before, after, null, "", null, costoSucursal, null);
        }
    }

    private async Task<(decimal Before, decimal After)> AcreditarDestinoAsync(
        InventarioTraslado transfer, Producto prod, decimal qty, string recepcionId, decimal valorUnitario, DateTime now, ActorInventario actor, CancellationToken ct)
    {
        if (transfer.DestinoTipo == "Bodega")
        {
            var stock = await db.ExistenciasBodega
                .FromSqlInterpolated($"SELECT * FROM inventario_bodega_existencias WHERE producto_id={prod.Id} FOR UPDATE")
                .SingleOrDefaultAsync(ct);
            var before = stock?.Cantidad ?? 0m;
            var after = ReglasTrasladoInventario.Acreditar(before, qty);
            if (stock is null) db.ExistenciasBodega.Add(stock = new InventarioBodegaExistencia { ProductoId = prod.Id, Cantidad = after, UpdatedAt = now });
            else { stock.Cantidad = after; stock.UpdatedAt = now; }
            var entrada = RegistrarEntradaCostoBodega(stock, before, qty, valorUnitario);

            db.MovimientosBodega.Add(new InventarioBodegaMovimiento
            {
                ProductoId = prod.Id,
                Tipo = "TrasladoEntrada",
                Cantidad = qty,
                ExistenciaAnterior = before,
                ExistenciaPosterior = after,
                CostoUnitario = entrada.CostoMovimiento,
                CantidadSinCosto = entrada.SinCosto,
                Referencia = transfer.Folio,
                Observacion = transfer.Motivo,
                ActorUid = actor.Uid,
                TrasladoId = transfer.Id,
                RecepcionId = recepcionId,
                CreatedAt = now
            });
            return (before, after);
        }
        else
        {
            // Desde Bodega Central la cantidad llega en la unidad de control de Central y se acredita en la unidad
            // del restaurante (catálogo maestro), conservando el valor total recibido.
            if (transfer.OrigenTipo == "Bodega")
                (qty, valorUnitario) = ReglasBodegaCentral.ConvertirAUnidadRestaurante(qty, valorUnitario, await FactorMaestroAsync(prod.Id, ct));
            var stock = await db.ExistenciasInventario
                .FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id={transfer.DestinoSucursalId!} AND producto_id={prod.Id} FOR UPDATE")
                .SingleOrDefaultAsync(ct);
            var before = stock?.Cantidad ?? 0m;
            var after = ReglasTrasladoInventario.Acreditar(before, qty);
            if (stock is null) db.ExistenciasInventario.Add(stock = new InventarioExistencia { SucursalId = transfer.DestinoSucursalId!, ProductoId = prod.Id, Cantidad = after, UpdatedAt = now });
            else { stock.Cantidad = after; stock.UpdatedAt = now; }
            if (!EsTrasladoOrdinario(transfer)) RegistrarEntradaCostoSucursal(stock, before, qty, valorUnitario);

            db.MovimientosInventario.Add(new InventarioMovimiento
            {
                Id = Guid.NewGuid().ToString("N"),
                SucursalId = transfer.DestinoSucursalId!,
                ProductoId = prod.Id,
                Tipo = "TrasladoEntrada",
                Cantidad = qty,
                CostoUnitario = valorUnitario,
                Referencia = transfer.Folio,
                Observacion = transfer.Motivo,
                ActorUid = actor.Uid,
                CreatedAt = now,
                ExistenciaAnterior = before,
                ExistenciaPosterior = after,
                TrasladoId = transfer.Id,
                RecepcionId = recepcionId
            });
            return (before, after);
        }
    }

    private async Task ActualizarProgresoPedidoAlDespacharAsync(
        InventarioPedido pedido, IReadOnlyList<(string ProductoId, decimal Cantidad)> despachados, ActorInventario actor, CancellationToken ct)
    {
        var pItems = await db.PedidosInventarioItems.Where(i => i.PedidoId == pedido.Id).ToListAsync(ct);
        foreach (var (prodId, qty) in despachados)
        {
            // Lo despachado (unidad base) se reparte entre las líneas del producto en el orden en que se pidieron;
            // un excedente queda en la última línea para conservar la trazabilidad.
            var lineas = pItems.Where(i => i.ProductoId == prodId).OrderBy(i => i.Id).ToList();
            if (lineas.Count == 0) continue;
            var restante = qty;
            foreach (var row in lineas)
            {
                row.CantidadAprobada ??= row.CantidadSolicitada;
                var asignar = row == lineas[^1] ? restante : Math.Min(restante, Math.Max(0m, row.CantidadAprobada.Value - row.CantidadDespachada));
                row.CantidadDespachada = decimal.Round(row.CantidadDespachada + asignar, 3, MidpointRounding.AwayFromZero);
                restante -= asignar;
                if (restante <= 0m) break;
            }
        }

        var completo = pItems.All(i => i.CantidadDespachada >= (i.CantidadAprobada ?? i.CantidadSolicitada));
        // Decisión 06: lo despachado queda en tránsito; el pedido solo se completa al recibir y conciliar.
        pedido.Estado = completo ? "PendienteConciliacion" : "AtendidoParcial";
        pedido.RevisadoPor = actor.Uid;
        pedido.ActualizadoAt = DateTime.UtcNow;
    }

    // =========================================================================
    // 7. Dashboard exclusivo, Movimientos unificados y Auditoría de Bodega Central
    // =========================================================================
    public async Task<DashboardBodegaResumen> ObtenerDashboardBodegaAsync(ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "consultar el dashboard de bodega central");

        var existencias = await ConsultarExistenciasUbicacionAsync(UbicacionInventario.BodegaCentralId, "", ct);
        var conStock = existencias.Count(x => x.Existencia > 0m);
        var bajosLista = existencias.Where(x => x.Existencia > 0m && x.StockMinimo > 0m && x.Existencia <= x.StockMinimo)
            .OrderBy(x => x.Existencia).ToArray();
        var agotados = existencias.Count(x => x.Existencia <= 0m);

        var hoyGt = FechaOperativa.Hoy;
        var desdeUtc = DateTime.SpecifyKind(hoyGt.ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
        var hastaUtc = desdeUtc.AddDays(1);
        var movHoy = await MovimientosDeCentral()
            .Where(m => m.CreatedAt >= desdeUtc && m.CreatedAt < hastaUtc)
            .Select(m => new { m.Tipo, m.Cantidad })
            .ToListAsync(ct);

        decimal entradasHoy = 0m, salidasHoy = 0m;
        foreach (var m in movHoy)
        {
            var esSalida = m.Tipo == "TrasladoSalida" || m.Cantidad < 0m;
            if (esSalida) salidasHoy += Math.Abs(m.Cantidad);
            else entradasHoy += Math.Abs(m.Cantidad);
        }

        var trasladosPendientes = await TrasladosDeCentral()
            .CountAsync(t => t.Estado == "EnTransito" || t.Estado == "RecepcionParcial" || t.Estado == "Borrador", ct);
        var pedidosPendientes = await db.PedidosInventario.AsNoTracking()
            .CountAsync(p => p.Estado == "Solicitado" || p.Estado == "EnRevision" || p.Estado == "Aprobado"
                || p.Estado == "Preparando" || p.Estado == "AtendidoParcial" || p.Estado == "PendienteConciliacion", ct);
        var comprasPendientes = await db.ComprasBodegaMeta.AsNoTracking()
            .Where(m => db.Compras.Any(c => c.Id == m.CompraId && c.SucursalId == UbicacionInventario.BodegaCentralId && c.Estado != "Anulada"))
            .CountAsync(c => c.EstadoRecepcion == "Pendiente" || c.EstadoRecepcion == "Parcial", ct);
        var lotes = await ListarLotesBodegaAsync(null, true, ct);
        var lotesAlerta = lotes.Count(l => l.EstadoVencimiento is "Vencido" or "PorVencer");

        var credito = await ObtenerEstadoCuentaCreditoAsync(null, null, null, null, actor, ct);
        var cxp = await db.CuentasPorPagarResumen.AsNoTracking()
            .Where(c => c.SucursalId == UbicacionInventario.BodegaCentralId && c.Saldo > 0m)
            .Select(c => new { c.Saldo, c.Estado })
            .ToListAsync(ct);
        var saldoCxp = decimal.Round(cxp.Sum(x => x.Saldo), 2, MidpointRounding.AwayFromZero);
        var vencidoCxp = decimal.Round(cxp.Where(x => x.Estado == "Vencida").Sum(x => x.Saldo), 2, MidpointRounding.AwayFromZero);

        var recientes = await ListarMovimientosBodegaAsync(new FiltroMovimientosBodega(Limite: 10), ct);

        // Indicadores de costeo, mercadería no disponible, tránsito, diferencias, encargos y proveedores.
        var valorInventario = decimal.Round((await db.ExistenciasBodega.AsNoTracking()
            .SumAsync(e => (decimal?)((e.Cantidad - e.CantidadPendiente - e.CantidadEncargo) * e.CostoPromedio), ct) ?? 0m) + await ValorEncargosAsync(ct), 2, MidpointRounding.AwayFromZero);
        var pendientesValorizacion = await db.ExistenciasBodega.AsNoTracking().CountAsync(e => e.CantidadPendiente > 0m, ct);
        var lotesVencidos = lotes.Count(l => l.EstadoVencimiento == "Vencido");
        var retenciones = await db.Database.SqlQuery<IndicadorMonto>($"""
            SELECT COUNT(*)::int AS "Cantidad", COALESCE(SUM((pendiente - sin_costo_pendiente) * costo),0) AS "Monto"
            FROM inventario_bodega_retenciones WHERE pendiente > 0
            """).SingleAsync(ct);
        var enPreparacion = await db.PedidosInventario.AsNoTracking().CountAsync(p => p.Estado == "Preparando", ct);
        var enTransito = await TrasladosDeCentral().CountAsync(t => t.Estado == "EnTransito" || t.Estado == "RecepcionParcial", ct);
        var trasladosCentral = TrasladosDeCentral().Select(t => t.Id);
        var diferencias = await (from ri in db.RecepcionesTrasladoItems
                                 join r in db.RecepcionesTraslado on ri.RecepcionId equals r.Id
                                 where trasladosCentral.Contains(r.TrasladoId)
                                       && (ri.FaltanteResolucion == "Pendiente" || ri.SobranteEstado == "Pendiente")
                                 select ri.Id).CountAsync(ct);
        var necesidades = (await db.Database.SqlQueryRaw<NecesidadEncargoFila>(ConsultaNecesidades).ToListAsync(ct)).Count(x => x.Pendiente > 0m);
        var saldoAFavor = await db.Database.SqlQuery<decimal>($"""
            SELECT COALESCE(SUM(importe - importe_aplicado_cxp),0) AS "Value" FROM inventario_bodega_devoluciones_proveedor
            """).SingleAsync(ct);

        return new DashboardBodegaResumen(
            TotalProductosConStock: conStock,
            TotalProductosBajos: bajosLista.Length,
            TotalProductosAgotados: agotados,
            TotalProductosCatalogo: existencias.Count,
            EntradasHoy: decimal.Round(entradasHoy, 3),
            SalidasHoy: decimal.Round(salidasHoy, 3),
            MovimientosHoyCantidad: movHoy.Count,
            TrasladosPendientes: trasladosPendientes,
            PedidosPendientes: pedidosPendientes,
            ComprasPendientesRecepcion: comprasPendientes,
            LotesEnAlerta: lotesAlerta,
            SaldoCreditoInterno: credito.SaldoPendiente,
            SaldoVencidoCreditoInterno: credito.SaldoVencido,
            SaldoCuentasPorPagar: saldoCxp,
            FacturasPorPagarPendientes: cxp.Count,
            SaldoVencidoCuentasPorPagar: vencidoCxp,
            ProductosStockBajoTop: bajosLista.Take(8).ToArray(),
            MovimientosRecientes: recientes,
            ValorInventario: valorInventario,
            ProductosPendientesValorizacion: pendientesValorizacion,
            LotesVencidos: lotesVencidos,
            RetencionesPendientes: retenciones.Cantidad,
            ValorNoDisponible: decimal.Round(retenciones.Monto, 2, MidpointRounding.AwayFromZero),
            PedidosEnPreparacion: enPreparacion,
            DespachosEnTransito: enTransito,
            DiferenciasPendientes: diferencias,
            NecesidadesEncargo: necesidades,
            SaldoAFavorProveedores: saldoAFavor);
    }

    private sealed record IndicadorMonto(int Cantidad, decimal Monto);

    public async Task<IReadOnlyList<MovimientoBodegaDetalleFila>> ListarMovimientosBodegaAsync(FiltroMovimientosBodega filtro, CancellationToken ct)
    {
        var query = from m in MovimientosDeCentral()
                    join p in db.Productos.AsNoTracking() on m.ProductoId equals p.Id
                    join bp0 in db.ProductosBodega.AsNoTracking() on m.ProductoId equals bp0.ProductoId into bpg
                    from bp in bpg.DefaultIfEmpty()
                    join u0 in db.Usuarios.AsNoTracking() on m.ActorUid equals u0.Uid into ug
                    from u in ug.DefaultIfEmpty()
                    join t0 in db.TrasladosInventario.AsNoTracking() on m.TrasladoId equals t0.Id into tg
                    from t in tg.DefaultIfEmpty()
                    select new
                    {
                        m,
                        p.Nombre,
                        Codigo = p.Codigo ?? "",
                        Unidad = bp != null && bp.UnidadBase != "" ? bp.UnidadBase : p.Unidad,
                        Usuario = u != null ? u.Username : "Usuario",
                        FolioTraslado = t != null ? t.Folio : null,
                        OrigenTipo = t != null ? t.OrigenTipo : null,
                        OrigenSucursalId = t != null ? t.OrigenSucursalId : null,
                        DestinoTipo = t != null ? t.DestinoTipo : null,
                        DestinoSucursalId = t != null ? t.DestinoSucursalId : null
                    };

        var desdeFiltro = filtro.Desde;
        var hastaFiltro = filtro.Hasta;
        if (desdeFiltro.HasValue && hastaFiltro.HasValue && desdeFiltro.Value > hastaFiltro.Value)
            (desdeFiltro, hastaFiltro) = (hastaFiltro, desdeFiltro);

        if (desdeFiltro is { } desde)
        {
            var desdeUtc = DateTime.SpecifyKind(desde.ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            query = query.Where(x => x.m.CreatedAt >= desdeUtc);
        }
        if (hastaFiltro is { } hasta)
        {
            var hastaUtc = DateTime.SpecifyKind(hasta.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            query = query.Where(x => x.m.CreatedAt < hastaUtc);
        }
        if (!string.IsNullOrWhiteSpace(filtro.Tipo))
        {
            var tipo = filtro.Tipo.Trim();
            query = query.Where(x => x.m.Tipo == tipo);
        }
        if (!string.IsNullOrWhiteSpace(filtro.Producto))
        {
            var pat = $"%{filtro.Producto.Trim()}%";
            query = query.Where(x =>
                EF.Functions.ILike(x.Nombre, pat)
                || EF.Functions.ILike(x.Codigo, pat)
                || EF.Functions.ILike(x.m.Referencia, pat)
                || EF.Functions.ILike(x.m.Observacion, pat)
                || (x.FolioTraslado != null && EF.Functions.ILike(x.FolioTraslado, pat))
                || EF.Functions.ILike(x.Usuario, pat));
        }

        if (!string.IsNullOrWhiteSpace(filtro.ProductoId)) query = query.Where(x => x.m.ProductoId == filtro.ProductoId);
        var limite = Math.Clamp(filtro.Limite, 1, 500);
        var rows = await query.OrderByDescending(x => x.m.CreatedAt).ThenByDescending(x => x.m.Id).Take(limite).ToListAsync(ct);
        var branches = await db.Sucursales.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Nombre, ct);

        var compraIds = rows
            .Where(x => x.m.Tipo == "Compra" && !string.IsNullOrWhiteSpace(x.m.Referencia))
            .Select(x => x.m.Referencia)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var proveedoresPorCompra = compraIds.Length == 0
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : await (from c in db.Compras.AsNoTracking()
                     join pr in db.Proveedores.AsNoTracking() on c.ProveedorId equals pr.Id
                     where compraIds.Contains(c.Id)
                     select new { c.Id, pr.Nombre })
                .ToDictionaryAsync(x => x.Id, x => x.Nombre, StringComparer.Ordinal, ct);

        string? NombreUbicacion(string? tipo, string? sucId) =>
            tipo == "Bodega" ? "Bodega central"
            : !string.IsNullOrWhiteSpace(sucId) ? branches.GetValueOrDefault(sucId, sucId)
            : null;

        return rows.Select(x =>
        {
            var trasladoOrigen = x.OrigenTipo is not null ? NombreUbicacion(x.OrigenTipo, x.OrigenSucursalId) : null;
            var trasladoDestino = x.DestinoTipo is not null ? NombreUbicacion(x.DestinoTipo, x.DestinoSucursalId) : null;
            var proveedorNombre = x.m.Tipo == "Compra"
                ? proveedoresPorCompra.GetValueOrDefault(x.m.Referencia)
                : null;
            var (origen, destino) = ReglasBodegaCentral.ResolverFlujoMovimiento(
                x.m.Tipo, x.m.Cantidad, x.m.Referencia, trasladoOrigen, trasladoDestino, proveedorNombre);
            if (x.m.Tipo == "SalidaJustificada" && !string.IsNullOrWhiteSpace(x.m.SubtipoSalida))
                destino = ReglasBodegaCentral.EtiquetaSubtipoSalida(x.m.SubtipoSalida);

            return new MovimientoBodegaDetalleFila(
                x.m.Id, x.m.CreatedAt, x.m.Tipo, x.m.ProductoId, x.Nombre, x.Codigo, x.Unidad,
                x.m.Cantidad, x.m.ExistenciaAnterior, x.m.ExistenciaPosterior, x.m.CostoUnitario,
                origen, destino, x.Usuario, x.m.Referencia, x.m.Observacion, x.m.TrasladoId, x.FolioTraslado,
                x.m.PresentacionNombre, x.m.CantidadPresentacion, x.m.FactorConversion, x.m.SubtipoSalida, x.m.CantidadSinCosto);
        }).ToArray();
    }

    public async Task<IReadOnlyList<AuditoriaBodegaFila>> ListarAuditoriaBodegaAsync(FiltroAuditoriaBodega filtro, CancellationToken ct)
    {
        // La ruta y la sucursal del actor no identifican el origen de un documento compartido.
        var traslados = TrasladosDeCentral();
        var recepciones = db.RecepcionesTraslado.Where(r => traslados.Any(t => t.Id == r.TrasladoId));
        var cargos = CargosDeCentral();
        var ajustes = AjustesDeCentral();
        var abonos = AbonosDeCentral();
        var prefijoCentral = UbicacionInventario.BodegaCentralId + ":";
        var query = db.Bitacora.AsNoTracking().Where(b =>
            ((b.Entidad == "Traslado de inventario" || b.Entidad == "InventarioTraslado")
                && (traslados.Any(t => t.Id == b.EntidadId)
                    || (b.Entidad == "Traslado de inventario" && b.Accion == "Entrada directa a bodega")))
            || (b.Entidad == "InventarioTrasladoRecepcion" && recepciones.Any(r => r.Id == b.EntidadId))
            || (b.Entidad == "InventarioTrasladoRecepcionItem" && db.RecepcionesTrasladoItems
                .Any(i => i.Id.ToString() == b.EntidadId && recepciones.Any(r => r.Id == i.RecepcionId)))
            || (b.Entidad == "InventarioCreditoAbono" && abonos.Any(a => a.Id == b.EntidadId))
            || (b.Entidad == "InventarioCreditoAjuste" && ajustes.Any(j => j.Id == b.EntidadId))
            || (b.Entidad == "InventarioCreditoCargo" && cargos.Any(c => c.Id == b.EntidadId))
            || (b.Entidad == "InventarioMinimoUbicacion" && b.EntidadId != null && b.EntidadId.StartsWith(prefijoCentral))
            || ((b.Entidad == "InventarioToma" || b.Entidad == "Toma física") && db.TomasInventario
                .Any(t => t.Id == b.EntidadId && t.SucursalId == UbicacionInventario.BodegaCentralId))
            || (b.Entidad == "Compra" && db.Compras.Any(c => c.Id == b.EntidadId && c.SucursalId == UbicacionInventario.BodegaCentralId))
            || (b.Entidad == "Cuenta por pagar" && b.SucursalId == UbicacionInventario.BodegaCentralId)
            || (b.Entidad == "Producto" && b.Accion == "Crear producto rápido desde bodega")
            || b.Entidad == "InventarioPedido" || b.Entidad == "InventarioDevolucion"
            || b.Entidad == "InventarioCreditoConfigSucursal"
            || b.Entidad == "InventarioRetencionCentral" || b.Entidad == "InventarioBodega" || b.Entidad == "InventarioBodegaExistencia"
            || b.Entidad == "InventarioBodegaProducto" || b.Entidad == "InventarioBodegaUnidad"
            || b.Entidad == "InventarioBodegaCategoria" || b.Entidad == "InventarioBodegaSalida"
            || b.Entidad == "InventarioBodegaAjuste" || b.Entidad == "InventarioBodegaLote"
            || b.Entidad == "CompraBodegaRecepcion" || b.Entidad == "CompraRecepcionBodega");

        var desdeFiltro = filtro.Desde;
        var hastaFiltro = filtro.Hasta;
        if (desdeFiltro.HasValue && hastaFiltro.HasValue && desdeFiltro.Value > hastaFiltro.Value)
            (desdeFiltro, hastaFiltro) = (hastaFiltro, desdeFiltro);

        if (desdeFiltro is { } desde)
        {
            var desdeUtc = DateTime.SpecifyKind(desde.ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            query = query.Where(x => x.FechaHora >= desdeUtc);
        }
        if (hastaFiltro is { } hasta)
        {
            var hastaUtc = DateTime.SpecifyKind(hasta.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            query = query.Where(x => x.FechaHora < hastaUtc);
        }
        if (!string.IsNullOrWhiteSpace(filtro.Resultado))
        {
            var res = filtro.Resultado.Trim();
            query = query.Where(x => x.Resultado == res);
        }
        if (!string.IsNullOrWhiteSpace(filtro.Texto))
        {
            var pat = $"%{filtro.Texto.Trim()}%";
            query = query.Where(x => EF.Functions.ILike(x.Descripcion, pat) || EF.Functions.ILike(x.Accion, pat) || EF.Functions.ILike(x.UsuarioNombre, pat) || EF.Functions.ILike(x.Entidad, pat));
        }

        var limite = Math.Clamp(filtro.Limite, 1, 500);
        return await query.OrderByDescending(x => x.FechaHora).ThenByDescending(x => x.Id).Take(limite)
            .Select(x => new AuditoriaBodegaFila(
                x.Id, x.FechaHora, x.UsuarioNombre, x.Rol ?? "", x.Modulo, x.Accion,
                x.Entidad, x.EntidadId ?? "", x.Descripcion, x.Resultado, x.Ruta))
            .ToListAsync(ct);
    }

    /// <summary>Actualiza costo promedio y último costo de Bodega Central por una entrada con costo.</summary>
    /// <remarks>Sin costo positivo, la entrada va al promedio vigente o queda pendiente de valorización.</remarks>
    private static (decimal CostoMovimiento, decimal SinCosto) RegistrarEntradaCostoBodega(InventarioBodegaExistencia stock, decimal existenciaAntes, decimal cantidad, decimal costoUnitario)
        => ReglasBodegaCentral.AplicarEntradaCentral(stock, existenciaAntes, cantidad, costoUnitario);

    /// <summary>Actualiza costo promedio y último costo de una sucursal por una entrada con costo.</summary>
    /// <summary>Traslado entre dos sucursales sin participación de Bodega Central: conserva el comportamiento de producción.</summary>
    private static bool EsTrasladoOrdinario(InventarioTraslado t) => t.OrigenTipo != "Bodega" && t.DestinoTipo != "Bodega";

    /// <summary>Unidades del catálogo maestro (restaurante) por unidad de control de Bodega Central.</summary>
    private async Task<decimal> FactorMaestroAsync(string productoId, CancellationToken ct) =>
        await db.ProductosBodega.Where(x => x.ProductoId == productoId).Select(x => (decimal?)x.FactorMaestro).SingleOrDefaultAsync(ct) ?? 1m;

    private static void RegistrarEntradaCostoSucursal(InventarioExistencia stock, decimal existenciaAntes, decimal cantidad, decimal costoUnitario)
    {
        stock.CostoPromedio = ReglasBodegaCentral.CostoPromedioTrasEntrada(existenciaAntes, stock.CostoPromedio, cantidad, costoUnitario);
        if (cantidad > 0m && costoUnitario > 0m) stock.UltimoCosto = decimal.Round(costoUnitario, 6, MidpointRounding.AwayFromZero);
    }

    private async Task<decimal> GetCurrentStockAsync(string tipo, string? sucursalId, string productoId, CancellationToken ct)
    {
        if (tipo == "Bodega")
            return await db.ExistenciasBodega.AsNoTracking().Where(x => x.ProductoId == productoId).Select(x => (decimal?)x.Cantidad).SingleOrDefaultAsync(ct) ?? 0m;
        return await db.ExistenciasInventario.AsNoTracking().Where(x => x.SucursalId == sucursalId && x.ProductoId == productoId).Select(x => (decimal?)x.Cantidad).SingleOrDefaultAsync(ct) ?? 0m;
    }

    private async Task ValidarSucursalActivaAsync(string? id, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id) || !await db.Sucursales.AsNoTracking().AnyAsync(s => s.Id == id && s.Activa, ct))
            throw new InvalidOperationException("La sucursal no existe o está inactiva.");
    }

    private void AddAudit(string accion, string entidad, string entidadId, ActorInventario actor, string descripcion, object datos, string ruta) =>
        db.Bitacora.Add(new BitacoraEvento
        {
            FechaHora = DateTime.UtcNow,
            UsuarioUid = actor.Uid,
            UsuarioNombre = actor.Nombre,
            Rol = actor.Rol,
            SucursalId = actor.SucursalId ?? UbicacionInventario.BodegaCentralId,
            Modulo = "Inventario",
            Accion = accion,
            Entidad = entidad,
            EntidadId = entidadId,
            Descripcion = descripcion,
            Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(datos),
            Ruta = ruta,
            Ip = actor.Ip
        });

    private static string HashObjeto(object payload) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)))).ToLowerInvariant();

    private static T DevolverSiCoincide<T>(string hashExistente, string hashRecibido, T resultado)
    {
        if (!string.Equals(hashExistente, hashRecibido, StringComparison.Ordinal))
            throw new InvalidOperationException("Este identificador de operación ya se utilizó con otros datos. Recarga la pantalla e intenta de nuevo.");
        return resultado;
    }

    private async Task<T> EjecutarConReintentoAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        const int maxAttempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            try { return await action(); }
            catch (Exception ex) when (EsConflictoConcurrencia(ex))
            {
                db.ChangeTracker.Clear();
                if (attempt >= maxAttempts)
                    throw new InvalidOperationException("El inventario o saldo cambió simultáneamente. No se aplicaron cambios parciales; actualiza e intenta de nuevo.", ex);
                await Task.Delay(TimeSpan.FromMilliseconds(40 * attempt), ct);
            }
        }
    }

    private static bool EsConflictoConcurrencia(Exception ex)
    {
        var pg = ex switch
        {
            PostgresException d => d,
            DbUpdateException { InnerException: PostgresException n } => n,
            _ => null
        };
        return pg?.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected;
    }
}
