using System.Data;
using System.Globalization;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class PosRepository
{
    private sealed class ConsumoSnapshotDto
    {
        public string ProductoId { get; set; } = "";
        public decimal Cantidad { get; set; }
        public decimal Costo { get; set; }
        public string? OrigenSubreceta { get; set; }
        public List<LoteProduccionConsumido>? Lotes { get; set; }
    }

    private sealed class RecetaSnapshotLineaDto
    {
        public string Id { get; set; } = "";
        public bool Excluido { get; set; }
    }

    public async Task<PosAnulacionVentaResultado> AnularVentaAsync(
        string ventaId,
        AnularPosVentaSolicitud solicitud,
        string uid,
        string username,
        string role,
        string? actorBranch,
        string? ip,
        CancellationToken ct)
    {
        if (role is not ("admin" or "encargado" or "superadmin"))
            throw new UnauthorizedAccessException("No tienes permiso para anular ventas.");
        if (string.IsNullOrWhiteSpace(ventaId))
            throw new InvalidOperationException("Selecciona una venta válida.");
        if (solicitud is null)
            throw new InvalidOperationException("Completa los datos de anulación.");

        var reason = (solicitud.Motivo ?? "").Trim();
        if (reason.Length is < 3 or > 300)
            throw new InvalidOperationException("Indica un motivo de anulación obligatorio (entre 3 y 300 caracteres).");

        var decisionsById = new Dictionary<long, (string Destino, string Motivo)>();
        foreach (var entry in solicitud.Items ?? [])
        {
            var dest = (entry.Destino ?? "").Trim();
            if (dest is not ("Merma" or "Devolucion"))
                throw new InvalidOperationException("Cada producto debe indicar si se desecha como Merma o se devuelve a inventario.");
            var itemNote = (entry.Motivo ?? "").Trim();
            if (itemNote.Length > 200)
                throw new InvalidOperationException("El motivo por producto admite hasta 200 caracteres.");
            if (!decisionsById.TryAdd(entry.ItemId, (dest, itemNote)))
                throw new InvalidOperationException("Hay productos duplicados en la solicitud de anulación.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var sale = await db.PosVentas
            .FromSqlInterpolated($"SELECT * FROM pos_ventas WHERE id = {ventaId} FOR UPDATE")
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Venta no encontrada.");

        if (role != "superadmin" && (string.IsNullOrWhiteSpace(actorBranch) || sale.SucursalId != actorBranch))
            throw new UnauthorizedAccessException("Solo puedes anular ventas pertenecientes a tu sucursal.");
        if (sale.Estado == "Anulada")
            throw new InvalidOperationException("Esta venta ya fue anulada anteriormente.");
        if (sale.PagoDividido)
            throw new InvalidOperationException("Este comprobante pertenece a un cobro dividido. Su anulación requiere gestionar la cuenta y sus pagos conjuntamente.");
        if (sale.CierreId is not null)
            throw new InvalidOperationException("No se puede anular esta venta porque pertenece a un cierre de caja ya registrado.");

        var opening = await db.AperturasCaja
            .FromSqlInterpolated($"SELECT * FROM aperturas WHERE id = {sale.AperturaId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (opening is null || opening.Estado != "Abierto")
            throw new InvalidOperationException("No se puede anular esta venta porque el turno de caja asociado ya está cerrado.");
        if (await db.CierresCaja.AsNoTracking().AnyAsync(c => c.AperturaId == opening.Id, ct))
            throw new InvalidOperationException("No se puede anular esta venta porque el turno tiene un cierre de caja en curso o registrado.");

        var items = await db.PosVentaItems
            .Where(x => x.VentaId == sale.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(ct);
        if (items.Count == 0)
            throw new InvalidOperationException("La venta no contiene productos registrados para anular.");

        if (decisionsById.Count != items.Count || items.Any(i => !decisionsById.ContainsKey(i.Id)))
            throw new InvalidOperationException("Indica el destino (Merma o Devolución) para todos los productos de la venta.");

        var now = DateTime.UtcNow;
        var fechaGt = FechaOperativa.FormatearFechaHora(now);
        var avisos = new List<string>();

        // 1. Leer consumos ya registrados en cada ítem (tanto ventas directas POS como cuentas de mesa).
        var priorByItem = new Dictionary<long, List<ConsumoSnapshotDto>>(items.Count);
        foreach (var item in items)
        {
            priorByItem[item.Id] = ParseConsumoSnapshot(item.ConsumoSnapshot);
        }

        var reclassifyMermaItems = items.Where(i => decisionsById[i.Id].Destino == "Merma" && priorByItem[i.Id].Count > 0).ToList();
        var newMermaItems = items.Where(i => decisionsById[i.Id].Destino == "Merma" && priorByItem[i.Id].Count == 0).ToList();
        var returnStockItems = items.Where(i => decisionsById[i.Id].Destino == "Devolucion" && priorByItem[i.Id].Count > 0).ToList();

        // 2. Para ítems marcados como Merma que aún NO habían descontado inventario (p. ej. venta sin existencias),
        //    expandir su receta vigente UNA sola vez respetando subrecetas, elaborados y exclusiones.
        var newMermaNeedsByItem = new Dictionary<long, List<Necesidad>>();
        if (newMermaItems.Count > 0)
        {
            var newItemProductIds = newMermaItems.Select(x => x.ProductoId)
                .Concat(newMermaItems.Where(x => !string.IsNullOrWhiteSpace(x.ComplementoId)).Select(x => x.ComplementoId!))
                .Distinct(StringComparer.Ordinal).ToArray();
            var prodMeta = await db.Productos.AsNoTracking()
                .Where(p => newItemProductIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, StringComparer.Ordinal, ct);
            var recipes = await RecipeLines(newItemProductIds, ct);
            var expansionNodes = ToExpansionNodes(recipes);

            foreach (var item in newMermaItems)
            {
                var needs = new List<Necesidad>();
                if (!prodMeta.TryGetValue(item.ProductoId, out var product))
                {
                    avisos.Add($"No se encontró «{item.ProductoNombre}» en el catálogo para descontar merma; quedó registrado en auditoría.");
                    newMermaNeedsByItem[item.Id] = needs;
                    continue;
                }

                var recipe = recipes.GetValueOrDefault(product.Id);
                var excludedSet = ParseExcludedIngredients(item.RecetaSnapshot);
                if (recipe is { Activa: true, Modo: "venta" } && recipe.Lines.Count > 0)
                {
                    var expanded = RecetaReglas.ExpandirConsumos(
                        expansionNodes[product.Id], item.Cantidad, expansionNodes, excludedSet, redondear: true);
                    foreach (var need in expanded)
                        needs.Add(new Necesidad(need.ProductoId, need.Nombre, need.Unidad, need.Cantidad, need.CostoUnitario, true, false, need.OrigenSubreceta));
                }
                else if (product.Tipo != "Transformado" || recipe is { Activa: true, Modo: "produccion" })
                {
                    var unitCost = product.CostoUnitario > 0
                        ? product.CostoUnitario
                        : (expansionNodes.TryGetValue(product.Id, out var prodNode)
                            ? RecetaReglas.CalcularCostoReceta(prodNode, expansionNodes).CostoUnitario
                            : 0m);
                    needs.Add(new Necesidad(product.Id, product.Nombre, product.Unidad, item.Cantidad, unitCost, false));
                }
                else
                {
                    avisos.Add($"«{item.ProductoNombre}» no tiene receta activa configurada; la merma quedó documentada sin consumo de insumos.");
                }

                if (!string.IsNullOrWhiteSpace(item.ComplementoId) && prodMeta.TryGetValue(item.ComplementoId, out var comp))
                    needs.Add(new Necesidad(comp.Id, comp.Nombre, comp.Unidad, item.Cantidad, comp.CostoUnitario, false, true));

                newMermaNeedsByItem[item.Id] = needs;
            }
        }

        // 3. Bloquear en orden determinístico todos los productos, existencias y lotes que cambiarán físicamente.
        var stockTouchIds = returnStockItems.SelectMany(i => priorByItem[i.Id].Select(c => c.ProductoId))
            .Concat(newMermaNeedsByItem.Values.SelectMany(list => list.Select(n => n.Id)))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

        var stockEntities = new Dictionary<string, InventarioExistencia>(StringComparer.Ordinal);
        if (stockTouchIds.Length > 0)
        {
            await db.Database.SqlQuery<string>($"SELECT id AS \"Value\" FROM productos WHERE id = ANY({stockTouchIds}) ORDER BY id FOR UPDATE")
                .ToListAsync(ct);
            var existingStocks = await db.ExistenciasInventario
                .FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id = {sale.SucursalId} AND producto_id = ANY({stockTouchIds}) ORDER BY producto_id FOR UPDATE")
                .ToListAsync(ct);
            stockEntities = existingStocks.ToDictionary(e => e.ProductoId, StringComparer.Ordinal);
        }

        // 4A. RECLASIFICAR consumos existentes de ítems marcados como Merma (SIN volver a descontar existencias).
        var movimientosReclasificados = 0;
        if (reclassifyMermaItems.Count > 0)
        {
            var mesaItemIds = reclassifyMermaItems
                .Where(x => x.CuentaMesaItemId.HasValue)
                .Select(x => x.CuentaMesaItemId!.Value)
                .Distinct()
                .ToArray();
            var hasDirectReclassify = reclassifyMermaItems.Any(x => !x.CuentaMesaItemId.HasValue);

            var mesaMovements = mesaItemIds.Length > 0
                ? await db.MovimientosInventario
                    .Where(m => m.SucursalId == sale.SucursalId && m.Tipo == "Venta" && m.CuentaMesaItemId != null && mesaItemIds.Contains(m.CuentaMesaItemId.Value))
                    .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
                    .ToListAsync(ct)
                : [];
            var directMovements = hasDirectReclassify
                ? await db.MovimientosInventario
                    .Where(m => m.SucursalId == sale.SucursalId && m.Tipo == "Venta" && m.Referencia == sale.Id)
                    .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
                    .ToListAsync(ct)
                : [];
            var claimedMovementIds = new HashSet<string>(StringComparer.Ordinal);

            foreach (var item in reclassifyMermaItems)
            {
                var itemReason = CombineReason(reason, decisionsById[item.Id].Motivo);
                var pool = item.CuentaMesaItemId.HasValue
                    ? mesaMovements.Where(m => m.CuentaMesaItemId == item.CuentaMesaItemId.Value).ToList()
                    : directMovements;

                foreach (var consumed in priorByItem[item.Id])
                {
                    var target = pool.FirstOrDefault(m =>
                            !claimedMovementIds.Contains(m.Id)
                            && m.ProductoId == consumed.ProductoId
                            && Math.Abs(m.Cantidad) == RoundQty(consumed.Cantidad)
                            && (m.Observacion ?? "").Contains(item.ProductoNombre, StringComparison.OrdinalIgnoreCase))
                        ?? pool.FirstOrDefault(m =>
                            !claimedMovementIds.Contains(m.Id)
                            && m.ProductoId == consumed.ProductoId
                            && Math.Abs(m.Cantidad) == RoundQty(consumed.Cantidad))
                        ?? pool.FirstOrDefault(m =>
                            !claimedMovementIds.Contains(m.Id)
                            && m.ProductoId == consumed.ProductoId);

                    if (target is null) continue;
                    claimedMovementIds.Add(target.Id);
                    target.Tipo = "Merma";
                    target.Referencia = sale.Id;
                    target.Observacion = BuildReclassifiedWasteObservation(target.Observacion, sale.Numero, item.ProductoNombre, itemReason, username, fechaGt);
                    movimientosReclasificados++;
                }
            }
        }

        // 4B. DEVOLVER existencias y lotes de productos recuperables que sí se habían descontado.
        var movimientosDevolucion = 0;
        if (returnStockItems.Count > 0)
        {
            var returnLotIds = returnStockItems
                .SelectMany(i => priorByItem[i.Id])
                .SelectMany(c => c.Lotes ?? [])
                .Select(l => l.Id)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var lotesDevolucion = returnLotIds.Length > 0
                ? (await LotesProduccion.CargarParaDevolucionAsync(db, sale.SucursalId, returnLotIds, ct))
                    .ToDictionary(l => l.Id, StringComparer.Ordinal)
                : new Dictionary<string, InventarioSucursalLote>(StringComparer.Ordinal);

            foreach (var item in returnStockItems)
            {
                var itemReason = CombineReason(reason, decisionsById[item.Id].Motivo);
                foreach (var c in priorByItem[item.Id])
                {
                    var qty = RoundQty(c.Cantidad);
                    if (qty <= 0m) continue;

                    var lotes = c.Lotes ?? [];
                    if (lotes.Count > 0 && RoundQty(lotes.Sum(x => x.Cantidad)) != qty)
                        throw new InvalidOperationException($"El consumo guardado de «{item.ProductoNombre}» no coincide con sus lotes. Solicita una revisión de inventario.");

                    foreach (var asignacion in lotes)
                    {
                        if (!lotesDevolucion.TryGetValue(asignacion.Id, out var lote)
                            || lote.ProductoId != c.ProductoId
                            || asignacion.Cantidad <= 0
                            || RoundQty(lote.Disponible + asignacion.Cantidad) > lote.CantidadInicial)
                            throw new InvalidOperationException($"No se puede devolver al lote {asignacion.Codigo} de «{item.ProductoNombre}». Solicita una revisión de inventario.");
                        lote.Disponible = RoundQty(lote.Disponible + asignacion.Cantidad);
                    }

                    if (!stockEntities.TryGetValue(c.ProductoId, out var stock))
                    {
                        stock = new InventarioExistencia
                        {
                            SucursalId = sale.SucursalId,
                            ProductoId = c.ProductoId,
                            Cantidad = 0m,
                            UpdatedAt = now
                        };
                        db.ExistenciasInventario.Add(stock);
                        stockEntities[c.ProductoId] = stock;
                    }

                    var before = stock.Cantidad;
                    stock.Cantidad = RoundQty(stock.Cantidad + qty);
                    stock.UpdatedAt = now;

                    var baseObs = $"Devolución por anulación Venta #{sale.Numero} · {item.ProductoNombre} ({itemReason}) · Por: {username}";
                    db.MovimientosInventario.Add(new InventarioMovimiento
                    {
                        Id = Guid.NewGuid().ToString(),
                        SucursalId = sale.SucursalId,
                        ProductoId = c.ProductoId,
                        Tipo = "Devolucion",
                        Cantidad = qty,
                        CostoUnitario = c.Costo,
                        Referencia = sale.Id,
                        Observacion = LotesProduccion.AgregarDetalleKardex(baseObs, lotes),
                        ActorUid = uid,
                        ExistenciaAnterior = before,
                        ExistenciaPosterior = stock.Cantidad,
                        CuentaMesaItemId = item.CuentaMesaItemId,
                        CreatedAt = now
                    });
                    movimientosDevolucion++;
                }
            }
        }

        // 4C. REGISTRAR MERMA ÚNICA para ítems desechados cuyo inventario NO se había descontado al vender.
        var movimientosMermaNuevos = 0;
        if (newMermaItems.Count > 0)
        {
            var mermaProdIds = newMermaNeedsByItem.Values
                .SelectMany(list => list.Select(n => n.Id))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var lotesPorProducto = mermaProdIds.Length > 0
                ? (await LotesProduccion.CargarAsync(db, sale.SucursalId, mermaProdIds, ct))
                    .GroupBy(x => x.ProductoId).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal)
                : new Dictionary<string, InventarioSucursalLote[]>(StringComparer.Ordinal);

            foreach (var item in newMermaItems)
            {
                var itemReason = CombineReason(reason, decisionsById[item.Id].Motivo);
                var recordedConsumptions = new List<object>();
                decimal lineCost = 0m;

                foreach (var need in newMermaNeedsByItem.GetValueOrDefault(item.Id) ?? [])
                {
                    if (need.Cantidad <= 0m) continue;
                    stockEntities.TryGetValue(need.Id, out var stock);
                    var available = RoundQty(stock?.Cantidad ?? 0m);
                    var consumed = RoundQty(Math.Min(available, need.Cantidad));
                    var missing = RoundQty(need.Cantidad - consumed);

                    if (consumed > 0m && stock is not null)
                    {
                        var lotes = LotesProduccion.Consumir(
                            lotesPorProducto.GetValueOrDefault(need.Id) ?? [],
                            stock, consumed, need.Nombre, exigirConciliacion: false);
                        var totalConsumo = lotes.Count == 0
                            ? consumed * need.Costo
                            : lotes.Sum(x => x.Cantidad * x.CostoUnitario);
                        var costo = decimal.Round(totalConsumo / consumed, 4, MidpointRounding.AwayFromZero);
                        lineCost += totalConsumo;
                        recordedConsumptions.Add(new
                        {
                            productoId = need.Id,
                            cantidad = consumed,
                            costo,
                            origenSubreceta = need.OrigenSubreceta,
                            lotes
                        });

                        var before = stock.Cantidad;
                        stock.Cantidad = Math.Max(0m, RoundQty(stock.Cantidad - consumed));
                        stock.UpdatedAt = now;

                        var originTag = need.EsComplemento
                            ? $"Complemento de {item.ProductoNombre}"
                            : !string.IsNullOrWhiteSpace(need.OrigenSubreceta)
                                ? $"{item.ProductoNombre} (subreceta {need.OrigenSubreceta})"
                                : item.ProductoNombre;
                        var obs = $"Merma por anulación Venta #{sale.Numero} · {originTag} ({itemReason}) · Por: {username}";
                        db.MovimientosInventario.Add(new InventarioMovimiento
                        {
                            Id = Guid.NewGuid().ToString(),
                            SucursalId = sale.SucursalId,
                            ProductoId = need.Id,
                            Tipo = "Merma",
                            Cantidad = -consumed,
                            CostoUnitario = costo,
                            Referencia = sale.Id,
                            Observacion = LotesProduccion.AgregarDetalleKardex(obs, lotes),
                            ActorUid = uid,
                            ExistenciaAnterior = before,
                            ExistenciaPosterior = stock.Cantidad,
                            CuentaMesaItemId = item.CuentaMesaItemId,
                            CreatedAt = now
                        });
                        movimientosMermaNuevos++;
                    }

                    if (missing > 0m)
                    {
                        avisos.Add($"«{need.Nombre}» solo contaba con {available.ToString("0.###", CultureInfo.InvariantCulture)} {need.Unidad} disponibles (faltaron {missing.ToString("0.###", CultureInfo.InvariantCulture)} {need.Unidad}); la merma quedó documentada sin dejar existencias negativas.");
                    }
                }

                if (recordedConsumptions.Count > 0)
                {
                    item.ConsumoSnapshot = JsonSerializer.Serialize(recordedConsumptions, JsonOptions);
                    if (item.CostoUnitario <= 0m && item.Cantidad > 0m)
                        item.CostoUnitario = decimal.Round(lineCost / item.Cantidad, 4, MidpointRounding.AwayFromZero);
                }
            }
        }

        // 5. Marcar la venta y cada ítem como Anulada (sin eliminar registros históricos).
        sale.Estado = "Anulada";
        sale.AnuladaAt = now;
        sale.AnuladaPor = uid;
        sale.AnuladaPorNombre = username;
        sale.AnuladaMotivo = reason;

        var itemsMermaCount = 0;
        var itemsDevolucionCount = 0;
        foreach (var item in items)
        {
            var (dest, itemNote) = decisionsById[item.Id];
            if (dest == "Merma") itemsMermaCount++; else itemsDevolucionCount++;
            item.DestinoAnulacion = dest;
            item.MotivoAnulacion = CombineReason(reason, itemNote);
            item.AnuladoAt = now;
            item.AnuladoPor = uid;
        }

        // 6. Liberar mesa si la venta provenía de una cuenta de mesa que seguía ocupada esperando entrega.
        if (!string.IsNullOrWhiteSpace(sale.CuentaMesaId))
        {
            var cuenta = await db.CuentasMesa
                .FromSqlInterpolated($"SELECT * FROM cuentas_mesa WHERE id = {sale.CuentaMesaId} FOR UPDATE")
                .FirstOrDefaultAsync(ct);
            if (cuenta is not null)
            {
                if (cuenta.MesaOcupada)
                {
                    cuenta.MesaOcupada = false;
                    cuenta.FinalizadaAt ??= now;
                    cuenta.Version++;
                    cuenta.UpdatedAt = now;
                }
                db.CuentasMesaEventos.Add(new CuentaMesaEvento
                {
                    CuentaId = cuenta.Id,
                    SucursalId = sale.SucursalId,
                    Tipo = "AnulacionVenta",
                    ActorUid = uid,
                    AutorizadoPorUid = uid,
                    Motivo = reason,
                    OperacionId = $"anular-venta:{sale.Id}",
                    DetalleJson = JsonSerializer.Serialize(new
                    {
                        ventaId = sale.Id,
                        numero = sale.Numero,
                        total = sale.Total,
                        itemsMerma = itemsMermaCount,
                        itemsDevolucion = itemsDevolucionCount
                    }, JsonOptions),
                    CreatedAt = now
                });
            }
        }

        // 7. Cancelar comandas todavía activas en cocina (las ya Completadas conservan su historial real).
        var cancelComandaMotivo = $"Venta #{sale.Numero} anulada: {reason}";
        if (cancelComandaMotivo.Length > 300) cancelComandaMotivo = cancelComandaMotivo[..300];
        var comandaDetalleJson = JsonSerializer.Serialize(new { ventaId = sale.Id, numero = sale.Numero, motivo = reason }, JsonOptions);
        if (!string.IsNullOrWhiteSpace(sale.CuentaMesaId))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                WITH prev AS (
                    SELECT id, estado
                    FROM comandas
                    WHERE sucursal_id = {sale.SucursalId}
                      AND estado IN ('Pendiente', 'En proceso', 'Listo para entregar')
                      AND (venta_id = {sale.Id} OR cuenta_mesa_id = {sale.CuentaMesaId})
                ),
                canceladas AS (
                    UPDATE comandas c
                    SET estado = 'Cancelado',
                        cancelado_motivo = {cancelComandaMotivo},
                        updated_at = {now}
                    FROM prev p
                    WHERE c.id = p.id
                    RETURNING c.id, p.estado AS estado_anterior
                )
                INSERT INTO comanda_eventos (comanda_id, actor_uid, estado_anterior, estado_nuevo, detalle)
                SELECT id, {uid}, estado_anterior, 'Cancelado', {comandaDetalleJson}::jsonb FROM canceladas
                """, ct);
        }
        else
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                WITH prev AS (
                    SELECT id, estado
                    FROM comandas
                    WHERE sucursal_id = {sale.SucursalId}
                      AND estado IN ('Pendiente', 'En proceso', 'Listo para entregar')
                      AND venta_id = {sale.Id}
                ),
                canceladas AS (
                    UPDATE comandas c
                    SET estado = 'Cancelado',
                        cancelado_motivo = {cancelComandaMotivo},
                        updated_at = {now}
                    FROM prev p
                    WHERE c.id = p.id
                    RETURNING c.id, p.estado AS estado_anterior
                )
                INSERT INTO comanda_eventos (comanda_id, actor_uid, estado_anterior, estado_nuevo, detalle)
                SELECT id, {uid}, estado_anterior, 'Cancelado', {comandaDetalleJson}::jsonb FROM canceladas
                """, ct);
        }

        // 8. Resolver incidencias abiertas vinculadas a esta venta para no dejar pendientes obsoletos.
        var openIncidents = await db.PosIncidencias
            .Where(x => x.VentaId == sale.Id && x.Estado != "Resuelta")
            .ToListAsync(ct);
        foreach (var inc in openIncidents)
        {
            inc.Estado = "Resuelta";
            inc.ResueltaPor = uid;
            inc.ResueltaAt = now;
            inc.UpdatedAt = now;
        }

        // 9. Consultar comprobante y armar avisos de reverso de cobro/FEL.
        var tipoComprobante = await db.Database
            .SqlQuery<string>($"SELECT tipo AS \"Value\" FROM comprobante_ventas WHERE venta_id = {sale.Id}")
            .FirstOrDefaultAsync(ct) ?? "Ticket";

        var requiereGestionExterna = false;
        if (sale.EsCortesia || sale.FormaPago == ReglasDescuentosPos.FormaPagoCortesia)
        {
            avisos.Insert(0, "La cortesía quedó anulada en el historial del turno.");
        }
        else if (sale.FormaPago == "Efectivo")
        {
            avisos.Insert(0, $"El cobro en efectivo (Q {sale.Total:N2}) fue revertido automáticamente del efectivo esperado del turno abierto.");
        }
        else if (sale.FormaPago is "Tarjeta" or "Transferencia")
        {
            requiereGestionExterna = true;
            avisos.Insert(0, $"Venta anulada en sistema y caja del turno (Q {sale.Total:N2}). Gestiona aparte el reverso en POS bancario / tarjeta.");
        }
        else if (sale.FormaPago == "PedidosYa")
        {
            requiereGestionExterna = true;
            avisos.Insert(0, $"Venta anulada en sistema y caja del turno (Q {sale.Total:N2}). Gestiona aparte el ajuste o cancelación en PedidosYa.");
        }

        if (tipoComprobante == "FEL")
        {
            requiereGestionExterna = true;
            avisos.Add("Esta venta tiene comprobante FEL; recuerda gestionar la anulación o nota de crédito fiscal en INFILE.");
        }

        opening.UpdatedAt = now;

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = uid,
            UsuarioNombre = username,
            Rol = role,
            SucursalId = sale.SucursalId,
            Modulo = "Ventas",
            Accion = "Anular venta",
            Entidad = "Venta",
            EntidadId = sale.Id,
            Descripcion = $"Anulación Venta #{sale.Numero} · Q {sale.Total:0.00} · {sale.FormaPago} · Merma: {itemsMermaCount}, Devolución: {itemsDevolucionCount} · Motivo: {reason}",
            Resultado = "Exitoso",
            DatosAnteriores = JsonSerializer.Serialize(new { estado = "Completada", sale.Total, sale.FormaPago }, JsonOptions),
            DatosNuevos = JsonSerializer.Serialize(new
            {
                ventaId = sale.Id,
                sale.Numero,
                estado = "Anulada",
                motivo = reason,
                tipoComprobante,
                itemsMerma = itemsMermaCount,
                itemsDevolucion = itemsDevolucionCount,
                movimientosReclasificados,
                movimientosMermaNuevos,
                movimientosDevolucion,
                items = items.Select(i => new { i.Id, i.ProductoId, i.ProductoNombre, i.Cantidad, i.DestinoAnulacion, i.MotivoAnulacion })
            }, JsonOptions),
            Ruta = $"/ventas/{sale.Id}/anular",
            Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new PosAnulacionVentaResultado(
            sale.Id,
            sale.Numero,
            sale.FormaPago,
            sale.Total,
            tipoComprobante,
            itemsMermaCount,
            itemsDevolucionCount,
            movimientosReclasificados,
            movimientosMermaNuevos,
            movimientosDevolucion,
            requiereGestionExterna,
            avisos);
    }

    private static List<ConsumoSnapshotDto> ParseConsumoSnapshot(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            var raw = JsonSerializer.Deserialize<List<ConsumoSnapshotDto>>(json, JsonOptions) ?? [];
            return raw.Where(x => !string.IsNullOrWhiteSpace(x.ProductoId) && x.Cantidad > 0m).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static HashSet<string> ParseExcludedIngredients(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            var raw = JsonSerializer.Deserialize<List<RecetaSnapshotLineaDto>>(json, JsonOptions) ?? [];
            return raw.Where(x => x.Excluido && !string.IsNullOrWhiteSpace(x.Id))
                .Select(x => x.Id)
                .ToHashSet(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string CombineReason(string generalReason, string itemNote) =>
        string.IsNullOrWhiteSpace(itemNote) ? generalReason : $"{generalReason} · {itemNote}";

    private static string BuildReclassifiedWasteObservation(
        string? originalObs, long saleNumber, string productName, string reason, string username, string fechaGt)
    {
        var head = $"Merma por anulación Venta #{saleNumber} · {productName} ({reason}) · Por: {username} ({fechaGt})";
        var prev = (originalObs ?? "").Trim();
        return prev.Length == 0 ? head : $"{head} | Consumo original: {prev}";
    }
}
