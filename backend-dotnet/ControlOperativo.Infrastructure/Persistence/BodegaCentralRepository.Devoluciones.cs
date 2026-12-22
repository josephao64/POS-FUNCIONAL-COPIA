using System.Data;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class BodegaCentralRepository
{
    public async Task<Dictionary<string, string>> BancosBodegaAsync(ActorInventario actor, CancellationToken ct)
    {
        // Solo personal de Bodega Central (inventario) o superadmin; únicamente cuentas bancarias asignadas a Bodega Central.
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "pagar cuentas de Bodega Central");
        return await db.CuentasBancarias.AsNoTracking().Where(x => x.Activa && db.CuentasBancariasSucursales
            .Any(y => y.CuentaId == x.Id && y.SucursalId == UbicacionInventario.BodegaCentralId))
            .ToDictionaryAsync(x => x.Id, x => x.Banco + " · " + x.Numero, ct);
    }

    private const string RutaCentral = "/inventario/traslados";

    private static string MotivoObligatorio(string? motivo)
    {
        if (string.IsNullOrWhiteSpace(motivo) || motivo.Trim().Length > 300)
            throw new InvalidOperationException("Indica un motivo de hasta 300 caracteres.");
        return motivo.Trim();
    }

    public async Task RevaluarAsync(string producto, decimal costo, string motivo, ActorInventario actor, CancellationToken ct)
    {
        if (actor.Rol != "superadmin") throw new UnauthorizedAccessException();
        motivo = MotivoObligatorio(motivo);
        if (costo <= 0m || costo > ReglasBodegaCentral.MaximoMonto || decimal.Round(costo, 4) != costo)
            throw new InvalidOperationException("El costo debe ser positivo con hasta cuatro decimales.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var stock = await db.ExistenciasBodega.FromSqlInterpolated(
            $"SELECT * FROM inventario_bodega_existencias WHERE producto_id={producto} FOR UPDATE").SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Registra primero la existencia de Bodega Central.");
        var anterior = stock.CostoPromedio;
        // La revaluación corrige el costo de la existencia valorizada. La parte pendiente se valoriza por separado.
        var valorizada = ReglasBodegaCentral.ExistenciaValorizada(stock);
        if (valorizada <= 0m || anterior <= 0m)
            throw new InvalidOperationException("El producto no tiene existencia valorizada. Usa la valorización de pendientes.");
        if (anterior == costo) throw new InvalidOperationException("El costo indicado ya está vigente.");
        var now = DateTime.UtcNow;
        // La revaluación cambia solo el costo, nunca cantidades. También se corrige el costo de los lotes valorizados
        // con saldo. Despachos, cargos y movimientos ya registrados conservan su costo.
        var lotes = await db.LotesBodega.FromSqlInterpolated(
            $"SELECT * FROM inventario_bodega_lotes WHERE producto_id={producto} AND cantidad_disponible > 0 AND NOT costo_pendiente FOR UPDATE").ToListAsync(ct);
        var comprasReservadas = await db.CapasEncargo.AsNoTracking()
            .Where(c => c.ProductoId == producto && c.Cantidad > 0m).Select(c => c.CompraId).Distinct().ToListAsync(ct);
        foreach (var lote in lotes)
        {
            if (lote.CompraId != null && comprasReservadas.Contains(lote.CompraId)) continue;
            lote.CostoUnitario = costo;
            lote.UpdatedAt = now;
        }
        stock.CostoPromedio = costo;
        stock.UpdatedAt = now;
        var impacto = decimal.Round(valorizada * (costo - anterior), 2, MidpointRounding.AwayFromZero);
        var id = Guid.NewGuid().ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO inventario_bodega_revaluaciones(id,producto_id,existencia,costo_anterior,costo_nuevo,impacto,motivo,actor_uid)
            VALUES ({id},{producto},{valorizada},{anterior},{costo},{impacto},{motivo},{actor.Uid})
            """, ct);
        AddAudit("Revaluar costo promedio", "InventarioBodegaExistencia", producto, actor,
            $"Costo {anterior} → {costo}. Impacto Q {impacto:N2}. {motivo}",
            new { producto, anterior, costo, stock.Cantidad, valorizada, pendiente = stock.CantidadPendiente, impacto, lotes = lotes.Count, motivo }, RutaCentral);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Valoriza existencia que ingresó sin costo conocido. Es distinta de la revaluación: incorpora cantidad
    /// pendiente al promedio ponderado con el costo documentado, sin cambiar cantidades físicas.
    /// </summary>
    public async Task ValorizarPendienteAsync(Guid id, string producto, decimal cantidad, decimal? costo, decimal? importe, long? loteId,
        string documento, string motivo, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirSuperadmin(actor, "valorizar existencias pendientes");
        motivo = MotivoObligatorio(motivo);
        documento = (documento ?? "").Trim();
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(producto) || documento.Length > 120)
            throw new InvalidOperationException("Revisa el producto y el documento de respaldo.");
        if (cantidad <= 0m || cantidad > ReglasBodegaCentral.MaximoCantidad || decimal.Round(cantidad, 3) != cantidad)
            throw new InvalidOperationException("La cantidad debe ser positiva con hasta tres decimales.");
        if (costo.HasValue == importe.HasValue)
            throw new InvalidOperationException("Indica el costo por unidad de control o el importe total, no ambos.");
        if (costo is decimal c && (c <= 0m || c > ReglasBodegaCentral.MaximoMonto || decimal.Round(c, 4) != c))
            throw new InvalidOperationException("El costo debe ser positivo con hasta cuatro decimales.");
        if (importe is decimal i && (i <= 0m || i > ReglasBodegaCentral.MaximoMonto || decimal.Round(i, 2) != i))
            throw new InvalidOperationException("El importe debe ser positivo con hasta dos decimales.");
        var clave = id.ToString("N");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await db.Database.SqlQuery<bool>($"SELECT EXISTS(SELECT 1 FROM inventario_bodega_valorizaciones WHERE id={clave}) AS \"Value\"").SingleAsync(ct))
            throw new InvalidOperationException("Esta valorización ya fue registrada.");
        var stock = await db.ExistenciasBodega.FromSqlInterpolated(
            $"SELECT * FROM inventario_bodega_existencias WHERE producto_id={producto} FOR UPDATE").SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("El producto no tiene existencia en Bodega Central.");
        if (cantidad > stock.CantidadPendiente)
            throw new InvalidOperationException($"Solo hay {stock.CantidadPendiente:0.###} pendientes de valorización.");
        var costoUnitario = costo ?? decimal.Round(importe!.Value / cantidad, 6, MidpointRounding.AwayFromZero);
        if (costoUnitario <= 0m) throw new InvalidOperationException("El costo resultante es inferior a la precisión permitida.");
        var importeTotal = importe ?? decimal.Round(cantidad * costoUnitario, 2, MidpointRounding.AwayFromZero);
        if (importeTotal <= 0m) throw new InvalidOperationException("El importe resultante debe ser positivo.");
        var now = DateTime.UtcNow;
        var lotes = await db.LotesBodega.FromSqlInterpolated(
            $"SELECT * FROM inventario_bodega_lotes WHERE producto_id={producto} AND costo_pendiente AND cantidad_disponible > 0 ORDER BY id FOR UPDATE").ToListAsync(ct);
        if (loteId.HasValue)
        {
            var lote = lotes.SingleOrDefault(l => l.Id == loteId.Value)
                ?? throw new InvalidOperationException("El lote indicado no está pendiente de valorización.");
            if (cantidad > lote.CantidadDisponible) throw new InvalidOperationException("La cantidad supera el saldo pendiente del lote.");
            lote.CostoUnitario = costoUnitario;
            if (cantidad == lote.CantidadDisponible) lote.CostoPendiente = false;
            lote.UpdatedAt = now;
        }
        var valorizada = ReglasBodegaCentral.ExistenciaValorizada(stock);
        var anterior = stock.CostoPromedio;
        var pendienteAnterior = stock.CantidadPendiente;
        stock.CostoPromedio = ReglasBodegaCentral.CostoTrasValorizacion(valorizada, anterior, cantidad, costoUnitario);
        stock.UltimoCosto = costoUnitario;
        stock.CantidadPendiente = decimal.Round(pendienteAnterior - cantidad, 3, MidpointRounding.AwayFromZero);
        // Sin pendiente restante, ningún lote debe seguir excluido de despachos por costo pendiente.
        if (stock.CantidadPendiente == 0m)
            foreach (var lote in lotes.Where(l => l.CostoPendiente))
            {
                lote.CostoPendiente = false;
                if (lote.CostoUnitario <= 0m) lote.CostoUnitario = costoUnitario;
                lote.UpdatedAt = now;
            }
        stock.UpdatedAt = now;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO inventario_bodega_valorizaciones(id,producto_id,lote_id,cantidad,costo_unitario,importe,existencia,pendiente_anterior,
                costo_anterior,costo_nuevo,documento,motivo,actor_uid)
            VALUES ({clave},{producto},{loteId},{cantidad},{costoUnitario},{importeTotal},{stock.Cantidad},{pendienteAnterior},
                {anterior},{stock.CostoPromedio},{documento},{motivo},{actor.Uid})
            """, ct);
        AddAudit("Valorizar existencia pendiente", "InventarioBodegaExistencia", producto, actor,
            $"{cantidad:0.###} valorizadas a Q {costoUnitario:N6}. Costo {anterior} → {stock.CostoPromedio}. {motivo}",
            new { clave, producto, loteId, cantidad, costoUnitario, importeTotal, valorizada, pendienteAnterior,
                pendiente = stock.CantidadPendiente, anterior, nuevo = stock.CostoPromedio, documento, motivo }, RutaCentral);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<ValorizacionPendienteFila>> ValorizacionesPendientesAsync(ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "consultar valorizaciones");
        return await db.Database.SqlQueryRaw<ValorizacionPendienteFila>("""
            SELECT v.creado AS "Fecha", p.nombre AS "Producto", l.codigo_lote AS "Lote", v.cantidad AS "Cantidad",
                   v.costo_unitario AS "CostoUnitario", v.importe AS "Importe", v.costo_anterior AS "CostoAnterior",
                   v.costo_nuevo AS "CostoNuevo", v.documento AS "Documento", v.motivo AS "Motivo",
                   COALESCE(NULLIF(u.username,''), u.email, v.actor_uid) AS "Usuario"
            FROM inventario_bodega_valorizaciones v JOIN productos p ON p.id = v.producto_id
            LEFT JOIN inventario_bodega_lotes l ON l.id = v.lote_id
            LEFT JOIN usuarios u ON u.uid = v.actor_uid
            ORDER BY v.creado DESC LIMIT 500
            """).ToListAsync(ct);
    }

    /// <summary>Valorización de Bodega Central: existencia valorizada × costo promedio (sin margen); la parte pendiente se informa aparte.</summary>
    public async Task<IReadOnlyList<ValorizacionBodegaFila>> ValorizacionAsync(ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "consultar la valorización");
        return await db.Database.SqlQueryRaw<ValorizacionBodegaFila>("""
            SELECT e.producto_id AS "ProductoId", p.nombre AS "Producto", COALESCE(NULLIF(bp.unidad_base,''), p.unidad) AS "Unidad",
                   e.cantidad AS "Existencia", e.costo_promedio AS "CostoPromedio", e.ultimo_costo AS "UltimoCosto",
                   ROUND((e.cantidad - e.cantidad_pendiente) * e.costo_promedio, 2) AS "Valor",
                   e.cantidad_pendiente AS "Pendiente"
            FROM inventario_bodega_existencias e JOIN productos p ON p.id = e.producto_id
            LEFT JOIN inventario_bodega_productos bp ON bp.producto_id = e.producto_id
            WHERE e.cantidad <> 0 ORDER BY p.nombre
            """).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<RevaluacionBodegaFila>> RevaluacionesAsync(ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "consultar revaluaciones");
        return await db.Database.SqlQueryRaw<RevaluacionBodegaFila>("""
            SELECT r.creado AS "Fecha", p.nombre AS "Producto", r.existencia AS "Existencia", r.costo_anterior AS "CostoAnterior",
                   r.costo_nuevo AS "CostoNuevo", r.impacto AS "Impacto", r.motivo AS "Motivo",
                   COALESCE(NULLIF(u.username,''), u.email, r.actor_uid) AS "Usuario"
            FROM inventario_bodega_revaluaciones r JOIN productos p ON p.id = r.producto_id
            LEFT JOIN usuarios u ON u.uid = r.actor_uid
            ORDER BY r.creado DESC LIMIT 500
            """).ToListAsync(ct);
    }

    private const string SelectDevolucion = """
        SELECT d.id AS "Id", t.folio AS "Traslado", COALESCE(s.nombre, d.sucursal_id) AS "Sucursal", p.nombre AS "Producto",
               d.cantidad AS "Cantidad", d.costo AS "Costo", d.importe AS "Importe", d.disponible AS "Disponible",
               d.motivo AS "Motivo", d.creado AS "Fecha", d.estado AS "Estado", d.recibido_at AS "RecibidoAt"
        FROM inventario_devoluciones_bodega d JOIN inventario_traslados t ON t.id=d.traslado_id
            AND t.origen_tipo='Bodega' AND t.destino_tipo='Sucursal' AND t.destino_sucursal_id=d.sucursal_id
        JOIN productos p ON p.id=d.producto_id LEFT JOIN sucursales s ON s.id=d.sucursal_id
        """;

    public async Task<IReadOnlyList<DevolucionCentralFila>> DevolucionesAsync(ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "consultar devoluciones");
        return await db.Database.SqlQueryRaw<DevolucionCentralFila>(SelectDevolucion + " ORDER BY d.creado DESC").ToListAsync(ct);
    }

    /// <summary>Devoluciones de un despacho: visibles para Bodega Central y para la sucursal destino.</summary>
    public async Task<IReadOnlyList<DevolucionCentralFila>> DevolucionesTrasladoAsync(string trasladoId, ActorInventario actor, CancellationToken ct)
    {
        var envio = await db.TrasladosInventario.AsNoTracking().SingleOrDefaultAsync(x => x.Id == trasladoId, ct);
        if (envio is null) return [];
        var esCentral = actor.Rol is "superadmin" or "inventario" && !actor.PedidoDesdePos;
        var esDestino = !string.IsNullOrWhiteSpace(actor.SucursalId) && string.Equals(actor.SucursalId, envio.DestinoSucursalId, StringComparison.Ordinal);
        if (!esCentral && !esDestino) return [];
        return await db.Database.SqlQueryRaw<DevolucionCentralFila>(SelectDevolucion + " WHERE d.traslado_id={0} ORDER BY d.creado DESC", trasladoId)
            .ToListAsync(ct);
    }

    /// <summary>La sucursal inicia la devolución: superadmin o personal de la sucursal destino del despacho.</summary>
    private static void ExigirSucursalDestino(string? sucursalId, ActorInventario actor)
    {
        if (string.IsNullOrWhiteSpace(actor.Uid)) throw new UnauthorizedAccessException("Sesión no válida.");
        if (actor.Rol == "superadmin" && !actor.PedidoDesdePos) return;
        if ((actor.PedidoDesdePos || actor.Rol is "admin" or "encargado" or "abastecimiento")
            && !string.IsNullOrWhiteSpace(actor.SucursalId) && string.Equals(actor.SucursalId, sucursalId, StringComparison.Ordinal))
            return;
        throw new UnauthorizedAccessException("Solo la sucursal que recibió el despacho puede devolver su mercadería.");
    }

    /// <summary>
    /// Paso 1 (sucursal): despacha la devolución sin aprobación previa. La mercadería sale de la sucursal al costo
    /// original del despacho y queda En tránsito; todavía no hay nota de crédito.
    /// </summary>
    public async Task DevolverAsync(string operacion, string traslado, string producto, decimal cantidad,
        string motivo, ActorInventario actor, CancellationToken ct)
    {
        motivo = MotivoObligatorio(motivo);
        if (!Guid.TryParse(operacion, out var guid) || cantidad <= 0m || decimal.Round(cantidad, 3) != cantidad)
            throw new InvalidOperationException("Revisa la cantidad de devolución.");
        var id = guid.ToString("N");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var envio = await db.TrasladosInventario.FromSqlInterpolated(
            $"SELECT * FROM inventario_traslados WHERE id={traslado} FOR UPDATE").SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("No se encontró el despacho.");
        ExigirSucursalDestino(envio.DestinoSucursalId, actor);
        if (envio is not { OrigenTipo: "Bodega", DestinoTipo: "Sucursal", Estado: "Recibido" or "RecibidoConDiferencia" }
            || string.IsNullOrEmpty(envio.DestinoSucursalId))
            throw new InvalidOperationException("Solo se pueden devolver despachos de Bodega Central ya recibidos por la sucursal.");
        var sucursal = envio.DestinoSucursalId;
        if (await db.Database.SqlQuery<bool>($"SELECT EXISTS(SELECT 1 FROM inventario_devoluciones_bodega WHERE id={id}) AS \"Value\"").SingleAsync(ct))
            throw new InvalidOperationException("La devolución ya fue registrada.");
        var linea = await db.TrasladosInventarioItems.SingleOrDefaultAsync(x => x.TrasladoId == traslado && x.ProductoId == producto, ct)
            ?? throw new InvalidOperationException("Producto ajeno al despacho.");
        // Evita duplicados: lo devuelto (en tránsito o recibido) nunca supera lo recibido del despacho.
        var devuelto = await db.Database.SqlQuery<decimal>(
            $"SELECT COALESCE(SUM(cantidad),0) AS \"Value\" FROM inventario_devoluciones_bodega WHERE traslado_id={traslado} AND producto_id={producto} AND estado <> 'Anulada'").SingleAsync(ct);
        var costo = linea.CostoUnitario;
        var aceptados = await db.OrigenesTrasladoItem.AsNoTracking()
            .Where(o => o.TrasladoId == traslado && o.ProductoId == producto && o.CantidadAceptada > 0m).ToListAsync(ct);
        if (aceptados.Count > 0)
            costo = BodegaEncargos.Costo6(aceptados.Sum(o => o.CantidadAceptada * o.CostoUnitario) / aceptados.Sum(o => o.CantidadAceptada));
        if (costo <= 0m) throw new InvalidOperationException("El despacho no tiene costo registrado; no se puede valorizar la devolución.");
        if (devuelto + cantidad > (linea.CantidadRecibida ?? 0m))
            throw new InvalidOperationException($"Solo puedes devolver hasta {Math.Max(0m, (linea.CantidadRecibida ?? 0m) - devuelto):0.###} de este producto.");
        var equipo = await ValidarEquipoAsync(actor, sucursal, "Despacho", ct);
        // La devolución se captura en la unidad de Central; la sucursal descuenta su equivalente en la unidad del maestro.
        var (cantidadSucursal, costoSucursal) = ReglasBodegaCentral.ConvertirAUnidadRestaurante(cantidad, costo, await FactorMaestroAsync(producto, ct));
        var origen = await db.ExistenciasInventario.FromSqlInterpolated(
            $"SELECT * FROM inventario_existencias WHERE sucursal_id={sucursal} AND producto_id={producto} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (origen is null || origen.Cantidad < cantidadSucursal) throw new InvalidOperationException("Existencia insuficiente en la sucursal.");
        var lotes = await LotesProduccion.CargarAsync(db, sucursal, [producto], ct);
        var exceso = lotes.Sum(x => x.Disponible) - (origen.Cantidad - cantidadSucursal);
        if (exceso > 0m) throw new InvalidOperationException("La devolución afectaría lotes de compra o producción de la sucursal. Concilia la existencia.");
        var now = DateTime.UtcNow;
        var previo = origen.Cantidad;
        origen.CostoPromedio = ReglasBodegaCentral.CostoPromedioTrasReversaEntrada(previo, origen.CostoPromedio, cantidadSucursal, costoSucursal);
        origen.Cantidad -= cantidadSucursal;
        origen.UpdatedAt = now;
        db.MovimientosInventario.Add(new InventarioMovimiento {
            Id = id, SucursalId = sucursal, ProductoId = producto, Tipo = "TrasladoSalida", Cantidad = -cantidadSucursal,
            CostoUnitario = costoSucursal, ExistenciaAnterior = previo, ExistenciaPosterior = origen.Cantidad,
            Referencia = id, Observacion = $"Devolución en tránsito a Bodega Central ({envio.Folio}): {motivo}", ActorUid = actor.Uid, CreatedAt = now });
        var importe = decimal.Round((devuelto + cantidad) * costo, 2, MidpointRounding.AwayFromZero)
            - decimal.Round(devuelto * costo, 2, MidpointRounding.AwayFromZero);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO inventario_devoluciones_bodega(id,traslado_id,sucursal_id,producto_id,cantidad,costo,importe,disponible,motivo,actor_uid,estado,despachado_at,equipo_despacho_id)
            VALUES ({id},{traslado},{sucursal},{producto},{cantidad},{costo},{importe},0,{motivo},{actor.Uid},'EnTransito',{now},{equipo})
            """, ct);
        AddAudit("Despachar devolución a Bodega Central", "InventarioDevolucion", id, actor, motivo,
            new { traslado, sucursal, producto, cantidad, costo, importe, equipo, motivo }, "/inventario/abastecimiento");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Paso 2 (Bodega Central): confirma la recepción física. Acredita la existencia de Central al costo original del
    /// despacho y genera la nota de crédito (saldo a favor), que se compensa con los cargos pendientes de la sucursal.
    /// </summary>
    public async Task RecibirDevolucionAsync(string devolucionId, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "recibir devoluciones");
        if (actor.PedidoDesdePos) throw new UnauthorizedAccessException();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var dev = (await db.Database.SqlQuery<DevolucionPendiente>($"""
            SELECT id AS "Id", traslado_id AS "TrasladoId", sucursal_id AS "SucursalId", producto_id AS "ProductoId",
                   cantidad AS "Cantidad", costo AS "Costo", importe AS "Importe", motivo AS "Motivo", estado AS "Estado"
            FROM inventario_devoluciones_bodega WHERE id={devolucionId} FOR UPDATE
            """).ToListAsync(ct)).SingleOrDefault() ?? throw new KeyNotFoundException("No se encontró la devolución.");
        if (dev.Estado != "EnTransito") throw new InvalidOperationException("Esta devolución ya fue recibida.");
        var equipo = await ValidarEquipoAsync(actor, UbicacionInventario.BodegaCentralId, "Recepcion", ct);
        var envio = await db.TrasladosInventario.AsNoTracking().SingleAsync(x => x.Id == dev.TrasladoId, ct);
        if (envio.OrigenTipo != "Bodega" || envio.DestinoTipo != "Sucursal" || envio.DestinoSucursalId != dev.SucursalId)
            throw new InvalidOperationException("La devolución no corresponde a un despacho de Central a esta sucursal.");
        var linea = await db.TrasladosInventarioItems.AsNoTracking().SingleAsync(x => x.TrasladoId == dev.TrasladoId && x.ProductoId == dev.ProductoId, ct);
        var now = DateTime.UtcNow;
        var destino = await db.ExistenciasBodega.FromSqlInterpolated(
            $"SELECT * FROM inventario_bodega_existencias WHERE producto_id={dev.ProductoId} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (destino is null)
        {
            destino = new InventarioBodegaExistencia { ProductoId = dev.ProductoId, Cantidad = 0m, UpdatedAt = now };
            db.ExistenciasBodega.Add(destino);
        }
        var antes = destino.Cantidad;
        destino.Cantidad = ReglasTrasladoInventario.Acreditar(antes, dev.Cantidad);
        destino.UpdatedAt = now;
        var entradaDevolucion = RegistrarEntradaCostoBodega(destino, antes, dev.Cantidad, dev.Costo);
        db.MovimientosBodega.Add(new InventarioBodegaMovimiento {
            ProductoId = dev.ProductoId, Tipo = "Devolucion", Cantidad = dev.Cantidad, CostoUnitario = entradaDevolucion.CostoMovimiento, CantidadSinCosto = entradaDevolucion.SinCosto,
            ExistenciaAnterior = antes, ExistenciaPosterior = destino.Cantidad, Referencia = dev.Id,
            Observacion = $"Devolución de sucursal ({envio.Folio}): {dev.Motivo}", ActorUid = actor.Uid, CreatedAt = now });
        if (linea.LoteId.HasValue)
            db.LotesBodega.Add(new InventarioBodegaLote { ProductoId = dev.ProductoId, CodigoLote = $"DEV-{dev.Id}",
                FechaVencimiento = linea.FechaVencimiento, CantidadInicial = dev.Cantidad, CantidadDisponible = dev.Cantidad,
                CostoUnitario = entradaDevolucion.CostoMovimiento, CostoPendiente = entradaDevolucion.SinCosto > 0m, ActorUid = actor.Uid, CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync(ct);
        // Nota de crédito: el importe queda disponible como saldo a favor solo al confirmar la recepción.
        var filas = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE inventario_devoluciones_bodega SET estado='Recibida', disponible=importe, recibido_por={actor.Uid}, recibido_at={now}, equipo_id={equipo}
            WHERE id={dev.Id} AND estado='EnTransito'
            """, ct);
        if (filas != 1) throw new InvalidOperationException("Esta devolución ya fue recibida.");
        await CompensarAsync(dev.SucursalId, actor, ct, dev.TrasladoId);
        AddAudit("Recibir devolución y emitir nota de crédito", "InventarioDevolucion", dev.Id, actor, dev.Motivo,
            new { dev.TrasladoId, dev.SucursalId, dev.ProductoId, dev.Cantidad, dev.Costo, dev.Importe, equipo }, RutaCentral);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Anula una devolución mientras siga en tránsito. La existencia vuelve a la sucursal de origen al costo original
    /// del despacho (sin tocar lotes: la devolución solo pudo salir de existencia no asignada a lotes), la cantidad
    /// vuelve a estar disponible para futuras devoluciones y no se genera nota de crédito ni movimiento financiero.
    /// Autorizan: la sucursal de origen, Bodega Central (inventario) o superadmin, con motivo obligatorio.
    /// </summary>
    public async Task AnularDevolucionAsync(string devolucionId, string motivo, ActorInventario actor, CancellationToken ct)
    {
        motivo = MotivoObligatorio(motivo);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var dev = (await db.Database.SqlQuery<DevolucionPendiente>($"""
            SELECT id AS "Id", traslado_id AS "TrasladoId", sucursal_id AS "SucursalId", producto_id AS "ProductoId",
                   cantidad AS "Cantidad", costo AS "Costo", importe AS "Importe", motivo AS "Motivo", estado AS "Estado"
            FROM inventario_devoluciones_bodega WHERE id={devolucionId} FOR UPDATE
            """).ToListAsync(ct)).SingleOrDefault() ?? throw new KeyNotFoundException("No se encontró la devolución.");
        var esCentral = actor.Rol is "superadmin" or "inventario" && !actor.PedidoDesdePos;
        if (!esCentral) ExigirSucursalDestino(dev.SucursalId, actor);
        if (dev.Estado == "Anulada") throw new InvalidOperationException("Esta devolución ya fue anulada.");
        if (dev.Estado != "EnTransito") throw new InvalidOperationException("Bodega Central ya confirmó la recepción; la devolución no puede anularse.");
        // Personal de Central (o superadmin) anula desde Bodega Central; personal de la sucursal, desde un equipo de su sucursal.
        var equipo = await ValidarEquipoAsync(actor, esCentral ? UbicacionInventario.BodegaCentralId : dev.SucursalId, "Recepcion", ct);
        var now = DateTime.UtcNow;
        var envio = await db.TrasladosInventario.AsNoTracking().SingleAsync(x => x.Id == dev.TrasladoId, ct);
        if (envio.OrigenTipo != "Bodega" || envio.DestinoTipo != "Sucursal" || envio.DestinoSucursalId != dev.SucursalId)
            throw new InvalidOperationException("La devolución no corresponde a un despacho de Central a esta sucursal.");
        var stock = await db.ExistenciasInventario.FromSqlInterpolated(
            $"SELECT * FROM inventario_existencias WHERE sucursal_id={dev.SucursalId} AND producto_id={dev.ProductoId} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (stock is null)
        {
            stock = new InventarioExistencia { SucursalId = dev.SucursalId, ProductoId = dev.ProductoId, Cantidad = 0m, UpdatedAt = now };
            db.ExistenciasInventario.Add(stock);
        }
        var antes = stock.Cantidad;
        // Inversa exacta de la salida, en la unidad del restaurante: reintegra al costo original del despacho sin alterar el último costo de compra.
        var (cantidadSucursal, costoSucursal) = ReglasBodegaCentral.ConvertirAUnidadRestaurante(dev.Cantidad, dev.Costo, await FactorMaestroAsync(dev.ProductoId, ct));
        stock.CostoPromedio = ReglasBodegaCentral.CostoPromedioTrasEntrada(antes, stock.CostoPromedio, cantidadSucursal, costoSucursal);
        stock.Cantidad = ReglasTrasladoInventario.Acreditar(antes, cantidadSucursal);
        stock.UpdatedAt = now;
        db.MovimientosInventario.Add(new InventarioMovimiento {
            Id = Guid.NewGuid().ToString("N"), SucursalId = dev.SucursalId, ProductoId = dev.ProductoId, Tipo = "TrasladoEntrada",
            Cantidad = cantidadSucursal, CostoUnitario = costoSucursal, ExistenciaAnterior = antes, ExistenciaPosterior = stock.Cantidad,
            Referencia = dev.Id, Observacion = $"Anulación de devolución en tránsito ({envio.Folio}): {motivo}", ActorUid = actor.Uid, CreatedAt = now });
        await db.SaveChangesAsync(ct);
        var filas = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE inventario_devoluciones_bodega
               SET estado='Anulada', disponible=0, anulado_por={actor.Uid}, anulado_at={now}, motivo_anulacion={motivo}, equipo_anulacion_id={equipo}
             WHERE id={dev.Id} AND estado='EnTransito'
            """, ct);
        if (filas != 1) throw new InvalidOperationException("La devolución cambió de estado; recarga la página.");
        AddAudit("Anular devolución en tránsito", "InventarioDevolucion", dev.Id, actor, motivo,
            new { dev.TrasladoId, dev.SucursalId, dev.ProductoId, dev.Cantidad, dev.Costo, equipo, motivo }, RutaCentral);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private sealed record DevolucionPendiente(string Id, string TrasladoId, string SucursalId, string ProductoId,
        decimal Cantidad, decimal Costo, decimal Importe, string Motivo, string Estado);

    internal async Task CompensarAsync(string sucursal, ActorInventario actor, CancellationToken ct, string? preferido = null)
    {
        var saldos = await db.Database.SqlQuery<SaldoRetorno>($"""
            SELECT id AS "Id", disponible AS "Disponible" FROM inventario_devoluciones_bodega
            WHERE sucursal_id={sucursal} AND disponible>0
              AND EXISTS (SELECT 1 FROM inventario_traslados t WHERE t.id=inventario_devoluciones_bodega.traslado_id
                          AND t.origen_tipo='Bodega' AND t.destino_tipo='Sucursal' AND t.destino_sucursal_id={sucursal})
            ORDER BY creado,id FOR UPDATE
            """).ToListAsync(ct);
        var hayFavor = await db.CreditoSaldosIniciales.AnyAsync(x => x.SucursalId == sucursal && x.Tipo == "AFavor" && x.Estado == "Activo" && x.Disponible > 0m, ct);
        if (saldos.Count == 0 && !hayFavor) return;
        var centrales = CargosDeCentral();
        var cargos = await db.CreditoInternoCargos.FromSqlInterpolated($"""
            SELECT * FROM inventario_credito_cargos WHERE sucursal_id={sucursal}
            AND monto_original+monto_ajustado>monto_abonado ORDER BY fecha,id FOR UPDATE
            """).Where(c => centrales.Any(x => x.Id == c.Id)).AsTracking() // sin esto la compensación no actualiza el cargo
            .OrderBy(c => c.Fecha).ThenBy(c => c.Id).ToListAsync(ct);
        foreach (var saldo in saldos)
        {
            var restante = saldo.Disponible;
            foreach (var cargo in cargos.OrderByDescending(x => x.TrasladoId == preferido))
            {
                var aplicar = Math.Min(restante, cargo.SaldoPendiente);
                if (aplicar <= 0m) continue;
                restante -= aplicar;
                cargo.MontoAjustado -= aplicar;
                cargo.Estado = ReglasBodegaCentral.CalcularEstadoCargoCredito(cargo.MontoOriginal, cargo.MontoAjustado, cargo.MontoAbonado);
                cargo.UpdatedAt = DateTime.UtcNow;
                db.CreditoInternoAjustes.Add(new InventarioCreditoAjuste {
                    Id = Guid.NewGuid().ToString("N"), CargoId = cargo.Id, SucursalId = sucursal,
                    OperacionId = Guid.NewGuid().ToString("D"), Tipo = "Devolucion", Monto = -aplicar,
                    Motivo = $"Compensación de devolución {saldo.Id}", ActorUid = actor.Uid, CreatedAt = cargo.UpdatedAt });
                AddAudit("Compensar devolución", "InventarioCreditoCargo", cargo.Id, actor, $"Compensación Q {aplicar:N2}",
                    new { saldo.Id, sucursal, aplicar, restante }, RutaCentral);
                if (restante == 0m) break;
            }
            if (restante != saldo.Disponible)
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE inventario_devoluciones_bodega SET disponible={restante} WHERE id={saldo.Id}", ct);
        }
        // Saldo inicial a favor de la sucursal: se aplica después de los créditos por devolución.
        if (hayFavor) await CompensarSaldoInicialAFavorAsync(sucursal, cargos, actor, preferido, ct);
    }

    private sealed record SaldoRetorno(string Id, decimal Disponible);
    private sealed record SaldoSucursalFila(string SucursalId, decimal Monto);
}
