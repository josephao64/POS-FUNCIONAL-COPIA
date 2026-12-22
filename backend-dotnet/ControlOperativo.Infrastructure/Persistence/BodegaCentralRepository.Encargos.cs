using System.Data;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

/// <summary>
/// Decisión 12 · Costeo por origen (complementa la Decisión 01, promedio ponderado móvil).
/// - Inventario: promedio ordinario. Encargo: costo específico de la compra asignada al pedido.
/// - Ambas: lo servido de existencia ordinaria sale al promedio y lo comprado para el encargo al costo de su compra.
/// - Las capas de encargo no alteran el promedio ordinario; los sobrantes conservan su costo de origen hasta que el
///   Super Administrador resuelva su destino.
/// - Diferencias de recepción: al origen identificable; si no, en proporción a lo despachado de cada origen.
/// </summary>
public sealed partial class BodegaCentralRepository
{
    private async Task DespacharDirectoAsync(string compra, string producto, decimal costo, RecepcionCompraLineaEntrada linea,
        ActorInventario actor, DateTime now, string recepcion, CancellationToken ct)
    {
        var cantidad = linea.CantidadRecibida;
        var cfg = await db.ProductosBodega.AsNoTracking().SingleAsync(x => x.ProductoId == producto, ct);
        if (!cfg.Habilitado || costo <= 0 || (!cfg.Fraccionable && cantidad % 1 != 0) || linea.FechaVencimiento < FechaOperativa.Hoy)
            throw new InvalidOperationException("Revisa la habilitación, el costo, la cantidad y el vencimiento del despacho directo.");
        var asignacion = (await BodegaEncargos.AsignacionesActivasAsync(db, compra, producto, ct))
            .SingleOrDefault(a => a.Id == linea.AsignacionDirecta)
            ?? throw new InvalidOperationException("La asignación del despacho directo ya no está activa.");
        var item = await db.PedidosInventarioItems.SingleAsync(x => x.Id == asignacion.PedidoItemId, ct);
        var pedido = await db.PedidosInventario.FromSqlInterpolated($"SELECT * FROM inventario_pedidos WHERE id={item.PedidoId} FOR UPDATE").SingleAsync(ct);
        if (EstadosPedidoCerrados.Contains(pedido.Estado) || item.ProductoId != producto ||
            cantidad > (item.CantidadAprobada ?? item.CantidadSolicitada) - item.CantidadDespachada)
            throw new InvalidOperationException("El pedido no admite esa cantidad de entrega directa.");
        actor.ValidarAmbitoTraslado("Bodega", "Sucursal");
        await ValidarSucursalActivaAsync(pedido.SucursalId, ct);
        ReglasBodegaCentral.ConvertirAUnidadRestaurante(cantidad, costo, cfg.FactorMaestro);
        var capa = await BodegaEncargos.CapaAsignacionAsync(db, asignacion, compra, producto, costo, now, ct);
        if (cantidad > asignacion.Cantidad - capa.CantidadIngresada)
            throw new InvalidOperationException("La entrega directa supera el saldo asignado. Revisa la cantidad y el destino.");
        var traslado = new InventarioTraslado
        {
            Id = Guid.NewGuid().ToString("N"), Folio = ReglasBodegaCentral.GenerarFolio("TR", FechaOperativa.Hoy),
            OperacionId = Guid.NewGuid().ToString("D"), SolicitudHash = HashObjeto(new { compra, recepcion, asignacion.Id, cantidad }),
            OrigenTipo = "Bodega", DestinoTipo = "Sucursal", DestinoSucursalId = pedido.SucursalId,
            Estado = "EnTransito", Motivo = $"Entrega directa del proveedor · compra {compra}", PedidoId = pedido.Id,
            ActorDespachoUid = actor.Uid, DespachadoAt = now
        };
        db.TrasladosInventario.Add(traslado);
        await db.SaveChangesAsync(ct);
        // Tránsito directo: solo se consume la asignación, sin crear saldo físico en Central.
        capa.CantidadIngresada += cantidad;
        capa.ActualizadoAt = now;
        db.MovimientosEncargo.Add(new InventarioBodegaEncargoMovimiento {
            CapaId = capa.Id, Tipo = "EntregaDirecta", Cantidad = cantidad, CostoUnitario = costo, Referencia = recepcion,
            TrasladoId = traslado.Id, ActorUid = actor.Uid, CreadoAt = now, Motivo = traslado.Motivo
        });
        db.OrigenesTrasladoItem.Add(new InventarioTrasladoItemOrigen {
            TrasladoId = traslado.Id, ProductoId = producto, Origen = "Encargo", CapaId = capa.Id,
            Cantidad = cantidad, CostoUnitario = costo, CreadoAt = now, ActualizadoAt = now
        });
        db.TrasladosInventarioItems.Add(new InventarioTrasladoItem {
            TrasladoId = traslado.Id, ProductoId = producto, Cantidad = cantidad, CostoUnitario = costo,
            ValorUnitarioInterno = costo, LoteCodigo = (linea.CodigoLote ?? "").Trim(), FechaVencimiento = linea.FechaVencimiento
        });
        await ActualizarProgresoPedidoAlDespacharAsync(pedido, [(producto, cantidad)], actor, ct);
        AddAudit("Despachar entrega directa", "InventarioTraslado", traslado.Id, actor, traslado.Motivo,
            new { compra, recepcion, asignacion.Id, producto, cantidad, costo, pedido.SucursalId }, RutaEncargos);
        await db.SaveChangesAsync(ct);
    }

    private const string RutaEncargos = "/inventario/traslados?tab=cuentas-pagar&subtab=encargos";

    // ------------------------------------------------------------------------
    // Despacho: consumo de capas reservadas para el pedido
    // ------------------------------------------------------------------------

    internal sealed record ConsumoCapa(InventarioBodegaEncargoCapa Capa, decimal Cantidad);

    /// <summary>
    /// Capas reservadas (asignación activa) para las líneas del pedido del traslado y el producto. No modifica nada:
    /// el despacho decide cuánto toma de cada capa antes de descontar la existencia ordinaria.
    /// </summary>
    private async Task<List<ConsumoCapa>> PlanConsumoEncargoAsync(InventarioTraslado transfer, string productoId, decimal cantidad, CancellationToken ct)
    {
        var plan = new List<ConsumoCapa>();
        if (cantidad <= 0m || string.IsNullOrWhiteSpace(transfer.PedidoId) || transfer.OrigenTipo != "Bodega" || transfer.DestinoTipo != "Sucursal")
            return plan;
        var lineas = await db.PedidosInventarioItems.AsNoTracking()
            .Where(i => i.PedidoId == transfer.PedidoId && i.ProductoId == productoId).Select(i => i.Id).ToListAsync(ct);
        if (lineas.Count == 0) return plan;
        var capas = await db.CapasEncargo
            .Where(c => c.ProductoId == productoId && c.PedidoItemId != null && lineas.Contains(c.PedidoItemId.Value) && c.AsignacionId != null && c.Cantidad > 0m)
            .OrderBy(c => c.Id).ToListAsync(ct);
        if (capas.Count == 0) return plan;
        var asignacionIds = capas.Select(c => c.AsignacionId!).ToArray();
        var activas = await db.Database.SqlQuery<string>($"""
            SELECT id AS "Value" FROM inventario_bodega_compra_pedidos WHERE anulado_at IS NULL AND id = ANY({asignacionIds})
            """).ToListAsync(ct);
        var restante = cantidad;
        foreach (var capa in capas.Where(c => activas.Contains(c.AsignacionId!)))
        {
            if (restante <= 0m) break;
            var toma = Math.Min(restante, capa.Cantidad);
            plan.Add(new ConsumoCapa(capa, toma));
            restante = BodegaEncargos.Cantidad3(restante - toma);
        }
        return plan;
    }

    /// <summary>Aplica el plan de consumo y registra el desglose por origen del producto despachado.</summary>
    private void AplicarConsumoEncargo(InventarioTraslado transfer, string productoId, List<ConsumoCapa> plan, decimal cantidadOrdinaria,
        decimal costoOrdinario, InventarioBodegaExistencia stock, ActorInventario actor, DateTime now)
    {
        if (plan.Count == 0) return;
        foreach (var c in plan)
        {
            BodegaEncargos.Retirar(db, c.Capa, c.Cantidad, "Despacho", transfer.Folio, actor.Uid, now, transfer.Id);
            db.OrigenesTrasladoItem.Add(new InventarioTrasladoItemOrigen
            {
                TrasladoId = transfer.Id, ProductoId = productoId, Origen = "Encargo", CapaId = c.Capa.Id,
                Cantidad = c.Cantidad, CostoUnitario = c.Capa.CostoUnitario, CreadoAt = now, ActualizadoAt = now
            });
        }
        if (cantidadOrdinaria > 0m)
            db.OrigenesTrasladoItem.Add(new InventarioTrasladoItemOrigen
            {
                TrasladoId = transfer.Id, ProductoId = productoId, Origen = "Inventario",
                Cantidad = cantidadOrdinaria, CostoUnitario = costoOrdinario, CreadoAt = now, ActualizadoAt = now
            });
        stock.CantidadEncargo = BodegaEncargos.Cantidad3(Math.Max(0m, stock.CantidadEncargo - plan.Sum(x => x.Cantidad)));
    }

    // ------------------------------------------------------------------------
    // Recepción: asignación de lo aceptado y de las diferencias a cada origen
    // ------------------------------------------------------------------------

    // Redondeo acumulado para conservar el total incluso con varias compras de poca cantidad.
    private static decimal[] Distribuir(decimal cantidad, decimal[] saldos, bool enteros = false)
    {
        var total = saldos.Sum();
        if (saldos.Any(x => x < 0) || cantidad < 0 || cantidad > total)
            throw new InvalidOperationException("La cantidad supera el saldo del origen indicado. Revisa el desglose del despacho.");
        var partes = new decimal[saldos.Length];
        if (cantidad == 0m) return partes;
        decimal baseAcumulada = 0m, asignado = 0m;
        for (var i = 0; i < saldos.Length; i++)
        {
            baseAcumulada += saldos[i];
            var hasta = decimal.Round(cantidad * baseAcumulada / total, enteros ? 0 : 3, MidpointRounding.AwayFromZero);
            partes[i] = hasta - asignado;
            asignado = hasta;
        }
        return partes;
    }

    private sealed record SaldoOrigen(long Id, decimal Faltante, decimal Danado);

    private async Task<List<SaldoOrigen>> SaldosOrigenAsync(string recepcion, string producto, CancellationToken ct) =>
        await db.Database.SqlQuery<SaldoOrigen>($"""
            SELECT d.origen_id AS "Id", d.faltante - d.entregado_despues AS "Faltante", d.danado AS "Danado"
            FROM inventario_recepcion_origen d JOIN inventario_traslado_item_origenes o ON o.id=d.origen_id
            WHERE d.recepcion_id={recepcion} AND o.producto_id={producto}
            """).ToListAsync(ct);

    private async Task<decimal> ValorarRecepcionAsync(InventarioTraslado traslado, string recId, RecepcionParcialItemEntrada linea,
        IEnumerable<InventarioTrasladoRecepcionItem> anteriores, decimal precio, ActorInventario actor, DateTime now, CancellationToken ct)
    {
        var lista = await db.OrigenesTrasladoItem.Where(o => o.TrasladoId == traslado.Id && o.ProductoId == linea.ProductoId)
            .OrderBy(o => o.Id).ToListAsync(ct);
        var enteros = lista.Count > 1 && await db.ProductosBodega.AsNoTracking()
            .AnyAsync(p => p.ProductoId == linea.ProductoId && !p.Fraccionable, ct);
        var aceptadas = new decimal[lista.Count];
        var recibir = linea.CantidadAceptada;
        foreach (var previo in anteriores.Where(x => x.ProductoId == linea.ProductoId && x.FaltanteResolucion == "Pendiente" && x.CantidadFaltante > 0).OrderBy(x => x.Id))
        {
            if (recibir <= 0) break;
            var recibido = Math.Min(recibir, previo.CantidadFaltante);
            if (lista.Count > 0)
            {
                var devoluciones = await SaldosOrigenAsync(previo.RecepcionId, linea.ProductoId, ct);
                var repuesto = Distribuir(recibido, lista.Select(o => devoluciones.FirstOrDefault(d => d.Id == o.Id)?.Faltante ?? 0m).ToArray(), enteros);
                for (var i = 0; i < lista.Count; i++)
                {
                    if (repuesto[i] <= 0) continue;
                    aceptadas[i] += repuesto[i];
                    lista[i].CantidadDiferencia -= repuesto[i];
                    await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE inventario_recepcion_origen SET entregado_despues=entregado_despues+{repuesto[i]} WHERE recepcion_id={previo.RecepcionId} AND origen_id={lista[i].Id}", ct);
                }
            }
            recibir -= recibido;
            var pendiente = previo.CantidadFaltante - recibido;
            AddAudit("Entrega posterior", "InventarioTraslado", traslado.Id, actor, $"Recibidas {recibido:0.###} de un faltante previo.",
                new { previo.Id, previo.CantidadFaltante, recibido, pendiente, recId }, RutaCentral);
            if (pendiente == 0 && previo.CantidadDanada == 0)
            {
                previo.FaltanteResolucion = "EntregaPosterior";
                previo.FaltanteResueltoPor = actor.Uid;
                previo.FaltanteResueltoAt = now;
            }
            else previo.CantidadFaltante = pendiente;
        }
        if (lista.Count == 0) return precio;
        var disponibles = lista.Select((o,i) => o.Cantidad - o.CantidadAceptada - o.CantidadDiferencia - aceptadas[i]).ToArray();
        var criterio = lista.Count == 1 ? "Directo" : linea.OrigenDiferenciaId.HasValue ? "Identificado" : "Proporcional";
        var diferencia = linea.CantidadFaltante + linea.CantidadDanada;
        var partes = Distribuir(diferencia, disponibles.Select((x,i) =>
            !linea.OrigenDiferenciaId.HasValue || lista[i].Id == linea.OrigenDiferenciaId ? x : 0m).ToArray(), enteros);
        var faltantes = Distribuir(linea.CantidadFaltante, partes, enteros);
        var actuales = Distribuir(recibir, disponibles.Select((x,i) => x - partes[i]).ToArray(), enteros);
        var importe = 0m;
        for (int i = 0; i < lista.Count; i++)
        {
            var o = lista[i];
            var aceptado = aceptadas[i] + actuales[i];
            importe += aceptado * o.CostoUnitario;
            o.CantidadAceptada += aceptado;
            o.CantidadDiferencia += partes[i];
            o.Criterio = criterio;
            o.ActualizadoAt = now;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO inventario_recepcion_origen(recepcion_id,origen_id,aceptado,faltante,danado,criterio)
                VALUES({recId},{o.Id},{aceptado},{faltantes[i]},{partes[i]-faltantes[i]},{criterio})
                """, ct);
        }
        AddAudit("Desglose por origen de recepción", "InventarioTraslado", traslado.Id, actor, $"Recepción {traslado.Folio} · {criterio}",
            new { recId, linea, criterio, importe, origenes = lista.Select(o => o.Id), partes, faltantes }, RutaCentral);
        return linea.CantidadAceptada > 0 ? importe / linea.CantidadAceptada : precio;
    }

    /// <summary>
    /// Retorno a Bodega Central de mercadería despachada (devolución de faltantes o reversión del traslado). La parte de
    /// encargo vuelve a su capa con su costo de origen; devuelve la cantidad y el costo de la parte ordinaria, que el
    /// llamador acredita al promedio. Sin desglose por origen, todo es ordinario.
    /// <paramref name="recepcionOrigen"/>: reparte sobre las diferencias pendientes de devolver; si no, sobre lo despachado.
    /// </summary>
    private async Task<(decimal CantidadOrdinaria, decimal? CostoOrdinario)> RetornarOrigenesAsync(InventarioTraslado transfer, string productoId,
        decimal cantidad, string? recepcionOrigen, InventarioBodegaExistencia stock, ActorInventario actor, DateTime now, string motivo, CancellationToken ct)
    {
        var lista = await db.OrigenesTrasladoItem.Where(o => o.TrasladoId == transfer.Id && o.ProductoId == productoId)
            .OrderBy(o => o.Origen == "Encargo" ? 0 : 1).ThenBy(o => o.Id).ToListAsync(ct);
        if (lista.Count == 0) return (cantidad, null);
        var bases = lista.Select(o => o.Cantidad - o.CantidadDevuelta).ToArray();
        if (recepcionOrigen != null)
        {
            var saldos = await SaldosOrigenAsync(recepcionOrigen, productoId, ct);
            bases = lista.Select(o => saldos.FirstOrDefault(d => d.Id == o.Id)?.Faltante ?? 0m).ToArray();
        }
        var partes = Distribuir(cantidad, bases);
        var ordinaria = 0m;
        decimal? costoOrdinario = null;
        for (var i = 0; i < lista.Count; i++)
        {
            if (partes[i] <= 0m) continue;
            lista[i].CantidadDevuelta = BodegaEncargos.Cantidad3(lista[i].CantidadDevuelta + partes[i]);
            lista[i].ActualizadoAt = now;
            if (lista[i].Origen == "Encargo" && lista[i].CapaId is { } capaId)
            {
                var capa = await db.CapasEncargo.SingleAsync(c => c.Id == capaId, ct);
                BodegaEncargos.Ingresar(db, capa, partes[i], lista[i].CostoUnitario, "Retorno", transfer.Folio, actor.Uid, now, transfer.Id, motivo);
                stock.CantidadEncargo = BodegaEncargos.Cantidad3(stock.CantidadEncargo + partes[i]);
            }
            else
            {
                ordinaria += partes[i];
                costoOrdinario = lista[i].CostoUnitario;
            }
        }
        return (BodegaEncargos.Cantidad3(ordinaria), costoOrdinario);
    }

    // ------------------------------------------------------------------------
    // Asignación de compras a pedidos: reserva de lo ya recibido
    // ------------------------------------------------------------------------

    /// <summary>
    /// Al asignar una compra ya recibida a un pedido, reserva su mercadería en una capa con el costo de la compra.
    /// Encargo: se toma del sobrante sin asignar de esa compra. Ambas: se reclasifica desde el inventario ordinario lo
    /// que esa compra incorporó al promedio, retirando su costo del promedio. Lo no recibido se reserva al recibir.
    /// </summary>
    private async Task ReservarAlAsignarAsync(string asignacionId, string compraId, string productoId, long pedidoItemId, decimal cantidad,
        ActorInventario actor, CancellationToken ct)
    {
        var modalidad = await db.ProductosBodega.AsNoTracking().Where(x => x.ProductoId == productoId).Select(x => x.Abastecimiento).SingleAsync(ct);
        var lineas = await db.ItemsCompra.AsNoTracking().Where(x => x.CompraId == compraId && x.ProductoId == productoId).ToListAsync(ct);
        var comprado = lineas.Sum(x => x.Cantidad);
        if (comprado <= 0m) return;
        var costo = BodegaEncargos.Costo6(lineas.Sum(x => x.Cantidad * (x.CostoBaseBodega ?? x.PrecioUnitario)) / comprado);
        if (costo <= 0m) return;
        var now = DateTime.UtcNow;
        var capa = await BodegaEncargos.CapaAsignacionAsync(db, new BodegaEncargos.AsignacionActiva(asignacionId, pedidoItemId, cantidad), compraId, productoId, costo, now, ct);

        if (string.Equals(modalidad, "Encargo", StringComparison.OrdinalIgnoreCase))
        {
            var libre = await db.CapasEncargo.FirstOrDefaultAsync(c => c.CompraId == compraId && c.ProductoId == productoId
                && c.AsignacionId == null && c.PedidoItemId == null && c.CapaOrigenId == null && c.Cantidad > 0m, ct);
            if (libre is null) return;
            var toma = Math.Min(cantidad, libre.Cantidad);
            BodegaEncargos.Retirar(db, libre, toma, "Asignacion", compraId, actor.Uid, now, pedidoItemDestino: pedidoItemId);
            BodegaEncargos.Ingresar(db, capa, toma, libre.CostoUnitario, "Reclasificacion", compraId, actor.Uid, now, pedidoItemDestino: pedidoItemId);
            return;
        }
        if (!string.Equals(modalidad, "Ambas", StringComparison.OrdinalIgnoreCase)) return;

        var idsLinea = lineas.Select(x => x.Id).ToArray();
        var recepciones = await db.RecepcionesCompraBodega.AnyAsync(r => r.CompraId == compraId, ct);
        var recibido = recepciones
            ? await db.RecepcionesCompraBodegaItems.Where(x => idsLinea.Contains(x.CompraItemId)).SumAsync(x => (decimal?)x.CantidadRecibida, ct) ?? 0m
            : lineas.Where(x => x.InventarioAplicado).Sum(x => x.Cantidad);
        var devuelto = await DevueltoProveedorAsync(compraId, productoId, ct);
        var enCapas = await db.CapasEncargo.Where(c => c.CompraId == compraId && c.ProductoId == productoId && c.CapaOrigenId == null)
            .SumAsync(c => (decimal?)c.CantidadIngresada, ct) ?? 0m;
        var stock = await db.ExistenciasBodega.FromSqlInterpolated($"SELECT * FROM inventario_bodega_existencias WHERE producto_id={productoId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (stock is null) return;
        var valorizada = ReglasBodegaCentral.ExistenciaValorizada(stock);
        var reclasificar = BodegaEncargos.Cantidad3(Math.Min(Math.Min(cantidad, recibido - devuelto - enCapas), valorizada));
        if (reclasificar <= 0m) return;
        stock.CostoPromedio = ReglasBodegaCentral.CostoPromedioTrasReversaEntrada(valorizada, stock.CostoPromedio, reclasificar, costo);
        stock.CantidadEncargo = BodegaEncargos.Cantidad3(stock.CantidadEncargo + reclasificar);
        stock.UpdatedAt = now;
        BodegaEncargos.Ingresar(db, capa, reclasificar, costo, "Reclasificacion", compraId, actor.Uid, now, pedidoItemDestino: pedidoItemId,
            motivo: "Reserva desde inventario ordinario de la compra asignada");
    }

    // ------------------------------------------------------------------------
    // Sobrantes de encargo: consulta y resolución caso por caso (Super Administrador)
    // ------------------------------------------------------------------------

    private const string ConsultaCapasEncargo = """
        SELECT c.id AS "CapaId", c.compra_id AS "CompraId", COALESCE(NULLIF(co.documento,''), LEFT(c.compra_id, 8)) AS "Documento",
               co.proveedor_nombre AS "Proveedor", c.producto_id AS "ProductoId", pr.nombre AS "Producto",
               COALESCE(NULLIF(b.unidad_base,''), pr.unidad) AS "Unidad", c.cantidad AS "Cantidad", c.costo_unitario AS "CostoUnitario",
               p.folio AS "Folio", COALESCE(s.nombre, p.sucursal_id) AS "Sucursal", p.estado AS "EstadoPedido",
               (c.asignacion_id IS NULL OR a.anulado_at IS NOT NULL OR p.estado IN ('Cancelado','Rechazado','AtendidoTotal')) AS "EsSobrante",
               c.actualizado_at AS "Actualizado"
        FROM inventario_bodega_encargo_capas c
        JOIN productos pr ON pr.id = c.producto_id
        JOIN inventario_bodega_productos b ON b.producto_id = c.producto_id
        LEFT JOIN compras co ON co.id = c.compra_id
        LEFT JOIN inventario_bodega_compra_pedidos a ON a.id = c.asignacion_id
        LEFT JOIN inventario_pedido_items i ON i.id = c.pedido_item_id
        LEFT JOIN inventario_pedidos p ON p.id = i.pedido_id
        LEFT JOIN sucursales s ON s.id = p.sucursal_id
        WHERE c.cantidad > 0
        """;

    public async Task<EncargosCentral> EncargosAsync(ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "consultar mercadería por encargo");
        if (!await TablaExisteAsync("inventario_bodega_encargo_capas", ct)) return new([], []);
        var capas = await db.Database.SqlQueryRaw<CapaEncargoFila>(ConsultaCapasEncargo + " ORDER BY pr.nombre, c.id").ToListAsync(ct);
        var historial = await db.Database.SqlQueryRaw<MovimientoEncargoFila>("""
            SELECT m.creado_at AS "Fecha", m.capa_id AS "CapaId", pr.nombre AS "Producto", m.tipo AS "Tipo", m.cantidad AS "Cantidad",
                   m.costo_unitario AS "CostoUnitario", m.referencia AS "Referencia", m.motivo AS "Motivo",
                   COALESCE(NULLIF(u.username,''), u.email, m.actor_uid) AS "Usuario"
            FROM inventario_bodega_encargo_movimientos m
            JOIN inventario_bodega_encargo_capas c ON c.id = m.capa_id
            JOIN productos pr ON pr.id = c.producto_id
            LEFT JOIN usuarios u ON u.uid = m.actor_uid
            WHERE m.tipo IN ('Incorporacion','ReasignacionSalida','Perdida','NoDisponible','DevolucionProveedor','AnulacionCompra')
            ORDER BY m.creado_at DESC LIMIT 300
            """).ToListAsync(ct);
        return new(capas, historial);
    }

    private async Task<bool> TablaExisteAsync(string tabla, CancellationToken ct) =>
        await db.Database.SqlQuery<bool>($"SELECT to_regclass({tabla}) IS NOT NULL AS \"Value\"").SingleAsync(ct);

    /// <summary>
    /// Resuelve una parte de un sobrante de encargo. Destinos: Incorporar (al inventario ordinario; único caso que
    /// actualiza el promedio), Reasignar (a la línea de pedido de otra sucursal, conservando el costo de origen),
    /// Perdida (pérdida de Bodega Central) o NoDisponible (dañado/vencido al control de mercadería no disponible).
    /// La devolución al proveedor usa la devolución a proveedor existente indicando la capa.
    /// No genera cargos a la sucursal que originó el pedido.
    /// </summary>
    public async Task ResolverSobranteEncargoAsync(ResolverSobranteEncargoDatos datos, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirSuperadmin(actor, "resolver sobrantes de encargo");
        var motivo = MotivoObligatorio(datos.Motivo);
        if (datos.Id == Guid.Empty || datos.Cantidad <= 0m || datos.Cantidad > ReglasBodegaCentral.MaximoCantidad || decimal.Round(datos.Cantidad, 3) != datos.Cantidad
            || datos.Destino is not ("Incorporar" or "Reasignar" or "Perdida" or "NoDisponible")
            || (datos.Destino == "Reasignar" && datos.PedidoItemDestinoId is null)
            || (datos.Destino == "NoDisponible" && datos.Clase is not ("Danado" or "Vencido")))
            throw new InvalidOperationException("Revisa el destino, la cantidad y los datos de la resolución.");
        var clave = datos.Id.ToString("N");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await db.MovimientosEncargo.AnyAsync(m => m.OperacionId == clave, ct))
            throw new InvalidOperationException("Esta resolución ya fue registrada.");
        var fila = (await db.Database.SqlQueryRaw<CapaEncargoFila>(ConsultaCapasEncargo + " AND c.id = {0}", datos.CapaId).ToListAsync(ct)).SingleOrDefault()
            ?? throw new InvalidOperationException("El sobrante no existe o ya no tiene saldo.");
        if (!fila.EsSobrante) throw new InvalidOperationException("La mercadería sigue reservada para un pedido abierto; no es un sobrante.");
        var capa = await db.CapasEncargo.FromSqlInterpolated($"SELECT * FROM inventario_bodega_encargo_capas WHERE id={datos.CapaId} FOR UPDATE").SingleAsync(ct);
        if (datos.Cantidad > capa.Cantidad) throw new InvalidOperationException($"El sobrante solo tiene {capa.Cantidad:0.###} disponibles.");
        var cfg = await db.ProductosBodega.AsNoTracking().SingleAsync(x => x.ProductoId == capa.ProductoId, ct);
        if (!cfg.Fraccionable && datos.Cantidad % 1m != 0m) throw new InvalidOperationException("Este producto se controla en unidades enteras.");
        var stock = await db.ExistenciasBodega.FromSqlInterpolated($"SELECT * FROM inventario_bodega_existencias WHERE producto_id={capa.ProductoId} FOR UPDATE")
            .SingleAsync(ct);
        if (stock.CantidadEncargo < datos.Cantidad || stock.Cantidad < datos.Cantidad)
            throw new InvalidOperationException("La existencia de encargo no coincide con el sobrante. Revisa la existencia antes de resolver.");
        var now = DateTime.UtcNow;
        var hoy = FechaOperativa.Hoy;
        string descripcion;

        switch (datos.Destino)
        {
            case "Incorporar":
            {
                await ExigirAptoAsync(capa, datos.Cantidad, hoy, ct);
                BodegaEncargos.Retirar(db, capa, datos.Cantidad, "Incorporacion", capa.CompraId, actor.Uid, now, motivo: motivo, operacionId: clave);
                stock.CantidadEncargo = BodegaEncargos.Cantidad3(stock.CantidadEncargo - datos.Cantidad);
                // Autorizada la incorporación, la cantidad entra al promedio ordinario con su costo de origen.
                ReglasBodegaCentral.AplicarEntradaCentral(stock, stock.Cantidad - datos.Cantidad, datos.Cantidad, capa.CostoUnitario);
                stock.UpdatedAt = now;
                descripcion = $"{fila.Producto}: {datos.Cantidad:0.###} incorporadas al inventario ordinario a Q {capa.CostoUnitario:N4}.";
                break;
            }
            case "Reasignar":
            {
                await ExigirAptoAsync(capa, datos.Cantidad, hoy, ct);
                var destino = await db.PedidosInventarioItems.FromSqlInterpolated(
                    $"SELECT * FROM inventario_pedido_items WHERE id={datos.PedidoItemDestinoId!.Value} FOR UPDATE").SingleOrDefaultAsync(ct)
                    ?? throw new InvalidOperationException("La línea de pedido destino no existe.");
                var pedidoDestino = await db.PedidosInventario.AsNoTracking().SingleAsync(p => p.Id == destino.PedidoId, ct);
                if (destino.ProductoId != capa.ProductoId || EstadosPedidoCerrados.Contains(pedidoDestino.Estado))
                    throw new InvalidOperationException($"El pedido {pedidoDestino.Folio} está cerrado o no solicita este producto.");
                if (capa.PedidoItemId is { } origenItem)
                {
                    var pedidoOrigen = await db.PedidosInventarioItems.AsNoTracking().Where(i => i.Id == origenItem)
                        .Join(db.PedidosInventario.AsNoTracking(), i => i.PedidoId, p => p.Id, (i, p) => p.SucursalId).FirstOrDefaultAsync(ct);
                    if (pedidoOrigen == pedidoDestino.SucursalId)
                        throw new InvalidOperationException("La reasignación debe hacerse a un pedido de otra sucursal.");
                }
                var necesidad = (await db.Database.SqlQueryRaw<NecesidadEncargoFila>(ConsultaNecesidades + " AND i.id = {0}", destino.Id).ToListAsync(ct)).SingleOrDefault();
                if (necesidad is null || datos.Cantidad > necesidad.Pendiente)
                    throw new InvalidOperationException($"El pedido {pedidoDestino.Folio} solo tiene {(necesidad?.Pendiente ?? 0m):0.###} pendientes de cubrir.");
                var asignacionId = $"{clave}-R";
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO inventario_bodega_compra_pedidos(id,compra_id,pedido_item_id,producto_id,cantidad,actor_uid)
                    VALUES ({asignacionId},{capa.CompraId},{destino.Id},{capa.ProductoId},{datos.Cantidad},{actor.Uid})
                    """, ct);
                var nueva = new InventarioBodegaEncargoCapa
                {
                    CompraId = capa.CompraId, ProductoId = capa.ProductoId, PedidoItemId = destino.Id, AsignacionId = asignacionId,
                    CapaOrigenId = capa.Id, CostoUnitario = capa.CostoUnitario, CreadoAt = now, ActualizadoAt = now
                };
                db.CapasEncargo.Add(nueva);
                await db.SaveChangesAsync(ct);
                BodegaEncargos.Retirar(db, capa, datos.Cantidad, "ReasignacionSalida", pedidoDestino.Folio, actor.Uid, now, motivo: motivo,
                    pedidoItemDestino: destino.Id, operacionId: clave);
                BodegaEncargos.Ingresar(db, nueva, datos.Cantidad, capa.CostoUnitario, "Reasignacion", fila.Folio ?? capa.CompraId, actor.Uid, now,
                    motivo: motivo, pedidoItemDestino: destino.Id);
                descripcion = $"{fila.Producto}: {datos.Cantidad:0.###} reasignadas al pedido {pedidoDestino.Folio} a Q {capa.CostoUnitario:N4} (costo de origen).";
                break;
            }
            default:
            {
                // Pérdida o mercadería no disponible: la cantidad sale de la existencia física y de su capa.
                var antes = stock.Cantidad;
                await ConsumirLotesSalidaAsync(capa.ProductoId, capa.CompraId, datos.Cantidad, antes - datos.Cantidad, now, ct);
                BodegaEncargos.Retirar(db, capa, datos.Cantidad, datos.Destino, capa.CompraId, actor.Uid, now, motivo: motivo, operacionId: clave);
                stock.CantidadEncargo = BodegaEncargos.Cantidad3(stock.CantidadEncargo - datos.Cantidad);
                stock.Cantidad = BodegaEncargos.Cantidad3(antes - datos.Cantidad);
                stock.UpdatedAt = now;
                if (datos.Destino == "NoDisponible")
                {
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO inventario_bodega_retenciones(operacion,producto_id,clase,cantidad,pendiente,costo,motivo,lote_id,usuario,cantidad_sin_costo,sin_costo_pendiente)
                        VALUES ({$"ENC-{clave}"},{capa.ProductoId},{datos.Clase},{datos.Cantidad},{datos.Cantidad},{capa.CostoUnitario},{$"Sobrante de encargo (capa {capa.Id}): {motivo}"},NULL,{actor.Uid},0,0)
                        """, ct);
                }
                db.MovimientosBodega.Add(new InventarioBodegaMovimiento
                {
                    ProductoId = capa.ProductoId,
                    Tipo = "SalidaJustificada",
                    SubtipoSalida = datos.Destino == "NoDisponible" ? datos.Clase! : "OtraSalida",
                    Cantidad = -datos.Cantidad,
                    ExistenciaAnterior = antes,
                    ExistenciaPosterior = stock.Cantidad,
                    CostoUnitario = capa.CostoUnitario,
                    Referencia = $"ENCARGO:{capa.Id}",
                    Observacion = datos.Destino == "NoDisponible"
                        ? $"Sobrante de encargo enviado a mercadería no disponible ({datos.Clase}): {motivo}"
                        : $"Pérdida de Bodega Central por sobrante de encargo: {motivo}",
                    ActorUid = actor.Uid,
                    OperacionId = $"ENC:{clave}",
                    CreatedAt = now
                });
                descripcion = datos.Destino == "NoDisponible"
                    ? $"{fila.Producto}: {datos.Cantidad:0.###} enviadas a mercadería no disponible ({datos.Clase}) a Q {capa.CostoUnitario:N4}."
                    : $"{fila.Producto}: {datos.Cantidad:0.###} registradas como pérdida de Bodega Central a Q {capa.CostoUnitario:N4}.";
                break;
            }
        }

        AddAudit("Resolver sobrante de encargo", "InventarioEncargoCapa", capa.Id.ToString(), actor, $"{descripcion} {motivo}",
            new { clave, capa.Id, capa.CompraId, capa.ProductoId, fila.Folio, datos.Destino, datos.Cantidad, capa.CostoUnitario,
                datos.PedidoItemDestinoId, datos.Clase, motivo }, RutaEncargos);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Condición 3: no se incorpora ni reasigna mercadería vencida. Se verifica con los lotes de la compra de origen.</summary>
    private async Task ExigirAptoAsync(InventarioBodegaEncargoCapa capa, decimal cantidad, DateOnly hoy, CancellationToken ct)
    {
        var lotes = await db.LotesBodega.AsNoTracking()
            .Where(l => l.CompraId == capa.CompraId && l.ProductoId == capa.ProductoId && l.CantidadDisponible > 0m).ToListAsync(ct);
        if (lotes.Count == 0) return;
        var vigente = lotes.Where(l => !l.FechaVencimiento.HasValue || l.FechaVencimiento.Value >= hoy).Sum(l => l.CantidadDisponible);
        if (vigente < cantidad)
            throw new InvalidOperationException("La mercadería de esta compra está vencida y no puede incorporarse ni reasignarse. Envíala a mercadería no disponible.");
    }

    /// <summary>Descuenta lotes por una salida física: solo los de la compra de origen, por FEFO.</summary>
    private async Task ConsumirLotesSalidaAsync(string productoId, string compraId, decimal cantidad, decimal existenciaFinal, DateTime now, CancellationToken ct)
    {
        var lotes = await db.LotesBodega.FromSqlInterpolated($"""
            SELECT * FROM inventario_bodega_lotes WHERE producto_id={productoId} AND cantidad_disponible > 0
            ORDER BY fecha_vencimiento ASC NULLS LAST, id ASC FOR UPDATE
            """).ToListAsync(ct);
        var restante = cantidad;
        foreach (var l in lotes.Where(l => l.CompraId == compraId))
        {
            if (restante <= 0m) break;
            var sale = Math.Min(restante, l.CantidadDisponible);
            l.CantidadDisponible = BodegaEncargos.Cantidad3(l.CantidadDisponible - sale);
            l.UpdatedAt = now;
            restante -= sale;
        }
        var exceso = lotes.Sum(l => l.CantidadDisponible) - Math.Max(0m, existenciaFinal);
        if (exceso > 0m)
            throw new InvalidOperationException("La salida afectaría lotes de otra compra. Revisa el saldo de origen.");
    }

    /// <summary>Valor de la mercadería de encargo (reservada y sobrante) al costo específico de cada capa.</summary>
    private async Task<decimal> ValorEncargosAsync(CancellationToken ct) =>
        await TablaExisteAsync("inventario_bodega_encargo_capas", ct)
            ? await db.CapasEncargo.AsNoTracking().Where(c => c.Cantidad > 0m).SumAsync(c => (decimal?)(c.Cantidad * c.CostoUnitario), ct) ?? 0m
            : 0m;
}
