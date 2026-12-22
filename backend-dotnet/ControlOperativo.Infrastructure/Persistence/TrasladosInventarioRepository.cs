using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class TrasladosInventarioRepository(ControlOperativoDbContext db) : ITrasladosInventarioRepository
{
    public async Task<TrasladosInventarioContexto> PrepararAsync(CancellationToken ct)
    {
        var branches = await SucursalesAsync(ct);
        var bpIds = await db.ProductosBodega.AsNoTracking()
            .ToDictionaryAsync(x => x.ProductoId, x => x, StringComparer.Ordinal, ct);
        var minBodegaMap = await db.MinimosUbicacion.AsNoTracking()
            .Where(x => x.UbicacionId == UbicacionInventario.BodegaCentralId)
            .ToDictionaryAsync(x => x.ProductoId, x => x.StockMinimo, StringComparer.Ordinal, ct);
        var allProds = await db.Productos.AsNoTracking().Where(p => p.Activo).ToListAsync(ct);
        var stocksBodegaMap = await db.ExistenciasBodega.AsNoTracking().ToDictionaryAsync(x => x.ProductoId, x => x.Cantidad - x.CantidadEncargo, StringComparer.Ordinal, ct);
        var lowStock = allProds
            .Where(p =>
            {
                bpIds.TryGetValue(p.Id, out var bp);
                if (!ReglasBodegaCentral.EstaHabilitadoEnBodega(p.Tipo, bp?.Habilitado)) return false;
                var min = minBodegaMap.TryGetValue(p.Id, out var m) ? m : p.StockMinimo;
                return min > 0m && stocksBodegaMap.GetValueOrDefault(p.Id, 0m) <= min;
            })
            .Select(p =>
            {
                bpIds.TryGetValue(p.Id, out var bp);
                var unit = !string.IsNullOrWhiteSpace(bp?.UnidadBase) ? bp!.UnidadBase : p.Unidad;
                var min = minBodegaMap.TryGetValue(p.Id, out var m) ? m : p.StockMinimo;
                return new AlertaStockBodega(p.Nombre, p.Codigo ?? "", unit, stocksBodegaMap.GetValueOrDefault(p.Id, 0m), min);
            })
            .OrderBy(x => x.Existencia).ThenBy(x => x.Producto)
            .Take(100).ToList();
        var warehouse = await db.ExistenciasBodega.AsNoTracking().Where(x => x.Cantidad > x.CantidadEncargo)
            .Join(db.Productos.AsNoTracking(), x => x.ProductoId, p => p.Id,
                (x, p) => new { Stock = x, Product = p })
            .OrderBy(x => x.Product.Nombre)
            .Select(x => new { x.Stock.ProductoId, Cantidad = x.Stock.Cantidad - x.Stock.CantidadEncargo, x.Product.Nombre, Codigo = x.Product.Codigo ?? "", x.Product.Unidad, CostoUnitario = x.Stock.CostoPromedio })
            .ToListAsync(ct);
        var history = await HistoryQuery(soloCentral: true).Take(100).ToListAsync(ct);
        var warehouseMoves = await (from m in db.MovimientosBodega.AsNoTracking()
            join p in db.Productos.AsNoTracking() on m.ProductoId equals p.Id
            join u0 in db.Usuarios.AsNoTracking() on m.ActorUid equals u0.Uid into ug
            from u in ug.DefaultIfEmpty()
            orderby m.CreatedAt descending
            select new MovimientoBodegaFila(p.Nombre, p.Codigo ?? "", db.ProductosBodega.Where(bp => bp.ProductoId == p.Id && bp.UnidadBase != "").Select(bp => bp.UnidadBase).FirstOrDefault() ?? p.Unidad, m.Tipo, m.Cantidad,
                m.ExistenciaAnterior, m.ExistenciaPosterior, m.Observacion, u != null ? u.Username : "Usuario", m.CreatedAt))
            .Take(100).ToListAsync(ct);
        return new TrasladosInventarioContexto(branches, history, warehouse.Select(x => new TrasladoProductoOpcion(
            x.ProductoId, x.Nombre, x.Codigo, bpIds.GetValueOrDefault(x.ProductoId)?.UnidadBase ?? x.Unidad, x.Cantidad, x.CostoUnitario)).ToArray(),
            warehouseMoves, lowStock);
    }

    public async Task<IReadOnlyList<TrasladoProductoOpcion>> BuscarProductosAsync(string origenTipo, string? origenSucursalId, string q, bool soloDisponibles, CancellationToken ct)
    {
        if (origenTipo is not ("Bodega" or "Sucursal")) throw new InvalidOperationException("Selecciona un origen válido.");
        if (origenTipo == "Sucursal") await ValidarSucursalAsync(origenSucursalId, ct);
        else if (origenSucursalId is not null) throw new InvalidOperationException("La bodega no usa identificador de sucursal.");
        var term = q.Trim();
        var query = db.Productos.AsNoTracking().Where(p => p.Activo);
        if (soloDisponibles)
        {
            query = origenTipo == "Bodega"
                ? query.Where(p => db.ExistenciasBodega.Any(stock => stock.ProductoId == p.Id && stock.Cantidad > stock.CantidadEncargo + stock.CantidadPendiente))
                : query.Where(p => db.ExistenciasInventario.Any(stock => stock.ProductoId == p.Id && stock.SucursalId == origenSucursalId && stock.Cantidad > 0));
        }
        if (term.Length > 0)
        {
            var pattern = $"%{term}%";
            query = query.Where(p => EF.Functions.ILike(p.Nombre, pattern) || EF.Functions.ILike(p.Codigo ?? "", pattern) || EF.Functions.ILike(p.CodigoBarras ?? "", pattern));
        }
        var rawProducts = await query.OrderBy(p => p.Nombre).Take(origenTipo == "Bodega" ? 120 : 50)
            .Select(p => new { p.Id, p.Nombre, Codigo = p.Codigo ?? "", p.Unidad, p.Tipo, p.CostoUnitario }).ToListAsync(ct);
        var rawIds = rawProducts.Select(p => p.Id).ToArray();
        var bpMap = origenTipo == "Bodega" && rawIds.Length > 0
            ? await db.ProductosBodega.AsNoTracking().Where(x => rawIds.Contains(x.ProductoId)).ToDictionaryAsync(x => x.ProductoId, StringComparer.Ordinal, ct)
            : new Dictionary<string, InventarioBodegaProducto>(StringComparer.Ordinal);
        var products = (origenTipo == "Bodega"
            ? rawProducts.Where(p => ReglasBodegaCentral.EstaHabilitadoEnBodega(p.Tipo, bpMap.TryGetValue(p.Id, out var bp) ? bp.Habilitado : null)).Take(50)
            : rawProducts).ToList();
        var ids = products.Select(p => p.Id).ToArray();
        var stocks = origenTipo == "Bodega"
            ? await db.ExistenciasBodega.AsNoTracking().Where(s => ids.Contains(s.ProductoId)).ToDictionaryAsync(s => s.ProductoId, s => new { Cantidad = s.Cantidad - s.CantidadEncargo - s.CantidadPendiente, s.CostoPromedio }, ct)
            : await db.ExistenciasInventario.AsNoTracking().Where(s => s.SucursalId == origenSucursalId && ids.Contains(s.ProductoId)).ToDictionaryAsync(s => s.ProductoId, s => new { s.Cantidad, s.CostoPromedio }, ct);
        var presList = ids.Length == 0
            ? []
            : await db.PresentacionesEmpaque.AsNoTracking()
                .Where(x => ids.Contains(x.ProductoId) && x.Activa && x.EsDespacho && (origenTipo != "Bodega" || !x.ContenidoVariable))
                .OrderByDescending(x => x.EsPredeterminadaDespacho)
                .ThenBy(x => x.FactorConversion)
                .ThenBy(x => x.Nombre)
                .ToListAsync(ct);
        var presByProd = presList.GroupBy(x => x.ProductoId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<PresentacionEmpaqueFila>)g.Select(x =>
                new PresentacionEmpaqueFila(x.Id, x.ProductoId, x.Nombre, x.UnidadEmpaque, x.FactorConversion,
                    x.CodigoBarras, x.CostoReferencia, x.EsCompra, x.EsDespacho, x.EsPredeterminadaCompra, x.EsPredeterminadaDespacho, x.Activa, x.ContenidoVariable)).ToArray(),
                StringComparer.Ordinal);
        return products.Select(p =>
        {
            bpMap.TryGetValue(p.Id, out var bp);
            var unit = origenTipo == "Bodega" && !string.IsNullOrWhiteSpace(bp?.UnidadBase) ? bp!.UnidadBase : p.Unidad;
            var saldo = stocks.GetValueOrDefault(p.Id);
            // Bodega Central muestra su costo por ubicación; las sucursales conservan el costo de producción (catálogo).
            var cost = origenTipo == "Bodega" ? saldo?.CostoPromedio ?? 0m : p.CostoUnitario;
            return new TrasladoProductoOpcion(p.Id, p.Nombre, p.Codigo, unit, saldo?.Cantidad ?? 0m, cost, presByProd.GetValueOrDefault(p.Id, []));
        }).ToArray();
    }

    public async Task<IReadOnlyList<ExistenciaSucursalFila>> ConsultarExistenciasSucursalAsync(string sucursalId, string q, CancellationToken ct)
    {
        await ValidarSucursalAsync(sucursalId, ct);
        var term = q.Trim();
        var query = from product in db.Productos.AsNoTracking()
                    where product.Activo
                    join stock in db.ExistenciasInventario.AsNoTracking().Where(x => x.SucursalId == sucursalId)
                        on product.Id equals stock.ProductoId into stockGroup
                    from stock in stockGroup.DefaultIfEmpty()
                    select new { product.Nombre, Codigo = product.Codigo ?? "", product.Unidad, Existencia = stock == null ? 0m : stock.Cantidad };
        if (term.Length > 0)
        {
            var pattern = $"%{term}%";
            query = query.Where(x => EF.Functions.ILike(x.Nombre, pattern) || EF.Functions.ILike(x.Codigo, pattern));
        }
        return await query.OrderBy(x => x.Nombre).Take(300)
            .Select(x => new ExistenciaSucursalFila(x.Nombre, x.Codigo, x.Unidad, x.Existencia)).ToListAsync(ct);
    }

    public Task<string> DespacharAsync(CrearTrasladoDatos datos, ActorInventario actor, CancellationToken ct) =>
        datos.OrigenTipo == "Bodega" || datos.DestinoTipo == "Bodega"
            ? new BodegaCentralRepository(db).GuardarODespacharTrasladoAsync(new GuardarTrasladoDatos(
                datos.OperacionId, datos.OrigenTipo, datos.OrigenSucursalId, datos.DestinoTipo, datos.DestinoSucursalId,
                datos.Motivo, datos.Items.Select(i => new TrasladoItemExtendidoEntrada(i.ProductoId, i.Cantidad)).ToArray()), actor, ct)
            : EjecutarConReintentoDeConcurrenciaAsync(() => DespacharTransaccionalAsync(datos, actor, ct), ct);

    private async Task<string> DespacharTransaccionalAsync(CrearTrasladoDatos datos, ActorInventario actor, CancellationToken ct)
    {
        AuthorizeDispatch(actor);
        ReglasTrasladoInventario.ValidarUbicaciones(datos.OrigenTipo, datos.OrigenSucursalId, datos.DestinoTipo, datos.DestinoSucursalId);
        actor.ValidarAmbitoTraslado(datos.OrigenTipo, datos.DestinoTipo);
        if (actor.Rol is "admin" or "abastecimiento" && (string.IsNullOrWhiteSpace(actor.SucursalId)
            || datos.OrigenTipo != "Sucursal" || datos.OrigenSucursalId != actor.SucursalId
            || datos.DestinoTipo != "Sucursal" || datos.DestinoSucursalId == actor.SucursalId))
            throw new UnauthorizedAccessException("Solo puedes enviar traslados desde tu sucursal hacia otra sucursal.");
        ReglasTrasladoInventario.ValidarItems(datos.Items);
        ReglasTrasladoInventario.ValidarTexto(datos.OperacionId, datos.Motivo);
        var operationId = Guid.Parse(datos.OperacionId).ToString("D");
        var requestHash = HashSolicitud(datos.Motivo, datos.Items, datos.OrigenTipo, datos.OrigenSucursalId, datos.DestinoTipo, datos.DestinoSucursalId);
        if (datos.OrigenTipo == "Sucursal") await ValidarSucursalAsync(datos.OrigenSucursalId, ct);
        if (datos.DestinoTipo == "Sucursal") await ValidarSucursalAsync(datos.DestinoSucursalId, ct);
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var previous = await db.TrasladosInventario.AsNoTracking().SingleOrDefaultAsync(x => x.OperacionId == operationId, ct);
            if (previous is not null)
            {
                actor.ValidarAmbitoTraslado(previous.OrigenTipo, previous.DestinoTipo);
                return DevolverSiCoincide(previous.SolicitudHash, requestHash, previous.Id);
            }
            var transfer = new InventarioTraslado
            {
                Id = Guid.NewGuid().ToString("N"), Folio = ReglasBodegaCentral.GenerarFolio("TR", FechaOperativa.Hoy),
                OperacionId = operationId, SolicitudHash = requestHash, OrigenTipo = datos.OrigenTipo,
                OrigenSucursalId = datos.OrigenSucursalId, DestinoTipo = datos.DestinoTipo, DestinoSucursalId = datos.DestinoSucursalId,
                Estado = "EnTransito", Motivo = datos.Motivo.Trim(), ActorDespachoUid = actor.Uid, DespachadoAt = DateTime.UtcNow
            };
            db.TrasladosInventario.Add(transfer);
            foreach (var line in datos.Items.OrderBy(x => x.ProductoId, StringComparer.Ordinal))
            {
                var product = await db.Productos.FromSqlInterpolated($"SELECT * FROM productos WHERE id={line.ProductoId} FOR UPDATE").SingleOrDefaultAsync(ct);
                if (product is null || !product.Activo) throw new InvalidOperationException("Un producto seleccionado ya no está activo. Actualiza el catálogo.");
                var source = await LockStockAsync(datos.OrigenTipo, datos.OrigenSucursalId, line.ProductoId, ct);
                var before = source.Cantidad;
                var after = ReglasTrasladoInventario.Descontar(before, line.Cantidad);
                // Desde Bodega Central solo sale existencia valorizada y al costo promedio, nunca al costo del catálogo.
                var unitCost = datos.OrigenTipo == "Bodega"
                    ? decimal.Round(source.Bodega?.CostoPromedio ?? 0m, 4, MidpointRounding.AwayFromZero)
                    : Math.Max(0, product.CostoUnitario);
                // Este flujo heredado no convierte unidades entre Bodega Central y el restaurante.
                if ((datos.OrigenTipo == "Bodega" || datos.DestinoTipo == "Bodega")
                    && await db.ProductosBodega.AnyAsync(x => x.ProductoId == product.Id && x.FactorMaestro != 1m, ct))
                    throw new InvalidOperationException($"«{product.Nombre}» requiere conversión de unidades; usa el despacho de Bodega Central.");
                if (datos.OrigenTipo == "Bodega")
                {
                    ReglasBodegaCentral.ExigirExistenciaValorizada(source.Bodega, line.Cantidad, product.Nombre);
                    ReglasBodegaCentral.ExigirCostoDespacho(unitCost, product.Nombre);
                }
                SetStock(datos.OrigenTipo, datos.OrigenSucursalId, line.ProductoId, source, after);
                db.TrasladosInventarioItems.Add(new InventarioTrasladoItem
                {
                    TrasladoId = transfer.Id, ProductoId = product.Id, Cantidad = line.Cantidad,
                    CostoUnitario = unitCost, ValorUnitarioInterno = unitCost, ExistenciaOrigenAnterior = before, ExistenciaOrigenPosterior = after
                });
                AddMovement(transfer, product, line.Cantidad, before, after, actor, false, costo: unitCost);
            }
            AddAudit(transfer.Id, "Despachar traslado", actor, datos.Motivo, datos.Items.Count);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return transfer.Id;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            var previous = await db.TrasladosInventario.AsNoTracking().SingleOrDefaultAsync(x => x.OperacionId == operationId, ct);
            if (previous is not null)
            {
                actor.ValidarAmbitoTraslado(previous.OrigenTipo, previous.DestinoTipo);
                return DevolverSiCoincide(previous.SolicitudHash, requestHash, previous.Id);
            }
            throw;
        }
    }

    public Task<string> RegistrarEntradaBodegaAsync(RegistrarEntradaBodegaDatos datos, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoDeConcurrenciaAsync(() => RegistrarEntradaBodegaTransaccionalAsync(datos, actor, ct), ct);

    private async Task<string> RegistrarEntradaBodegaTransaccionalAsync(RegistrarEntradaBodegaDatos datos, ActorInventario actor, CancellationToken ct)
    {
        Authorize(actor);
        ReglasTrasladoInventario.ValidarItems(datos.Items);
        ReglasTrasladoInventario.ValidarTexto(datos.OperacionId, datos.Motivo);
        var operationId = Guid.Parse(datos.OperacionId).ToString("D");
        var requestHash = HashSolicitud(datos.Motivo, datos.Items, "Bodega", null, "Entrada", null);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var priorHashes = await db.MovimientosBodega.AsNoTracking().Where(x => x.OperacionId == operationId)
            .Select(x => x.SolicitudHash).Distinct().ToListAsync(ct);
        if (priorHashes.Count > 0)
        {
            if (priorHashes.Count != 1 || priorHashes[0] != requestHash)
                throw new InvalidOperationException("Este identificador de operación ya se usó con otros productos o cantidades. Recarga el módulo antes de registrar la entrada.");
            return operationId;
        }
        foreach (var line in datos.Items.OrderBy(x => x.ProductoId, StringComparer.Ordinal))
        {
            var product = await db.Productos.FromSqlInterpolated($"SELECT * FROM productos WHERE id={line.ProductoId} FOR UPDATE").SingleOrDefaultAsync(ct);
            if (product is null || !product.Activo) throw new InvalidOperationException("Un producto seleccionado ya no está activo. Actualiza el catálogo.");
            var stock = await LockWarehouseStockAsync(product.Id, ct);
            var before = stock.Cantidad;
            var after = ReglasTrasladoInventario.Acreditar(before, line.Cantidad);
            // Sin costo: entra al promedio vigente si existe existencia valorizada; de lo contrario queda pendiente.
            var entrada = SetStock("Bodega", null, product.Id, stock, after);
            db.MovimientosBodega.Add(new InventarioBodegaMovimiento
            {
                ProductoId = product.Id, Tipo = "EntradaDirecta", Cantidad = line.Cantidad, ExistenciaAnterior = before,
                ExistenciaPosterior = after, CostoUnitario = entrada.CostoMovimiento, CantidadSinCosto = entrada.SinCosto, Referencia = operationId,
                Observacion = datos.Motivo.Trim(), ActorUid = actor.Uid, OperacionId = operationId, SolicitudHash = requestHash, CreatedAt = DateTime.UtcNow
            });
        }
        AddAudit(operationId, "Entrada directa a bodega", actor, datos.Motivo, datos.Items.Count);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return operationId;
    }

    public async Task RecibirAsync(string id, IReadOnlyList<TrasladoFilaRecepcion> cantidades, ActorInventario actor, CancellationToken ct) =>
        _ = await EjecutarConReintentoDeConcurrenciaAsync(async () =>
        {
            await RecibirTransaccionalAsync(id, cantidades, actor, ct);
            return true;
        }, ct);

    private async Task RecibirTransaccionalAsync(string id, IReadOnlyList<TrasladoFilaRecepcion> cantidades, ActorInventario actor, CancellationToken ct)
    {
        Authorize(actor);
        var central = await db.TrasladosInventario.AsNoTracking().SingleOrDefaultAsync(t =>
            t.Id == id && (t.OrigenTipo == "Bodega" || t.DestinoTipo == "Bodega"), ct);
        if (central != null)
        {
            actor.ValidarAmbitoTraslado(central.OrigenTipo, central.DestinoTipo);
            ReglasBodegaCentral.AutorizarRecepcionTraslado(central.DestinoTipo, central.DestinoSucursalId, actor);
            if (central.Estado is "Recibido" or "RecibidoConDiferencia") return;
            var enviadas = await db.TrasladosInventarioItems.AsNoTracking().Where(i => i.TrasladoId == id)
                .ToDictionaryAsync(i => i.ProductoId, i => i.Cantidad, ct);
            if (cantidades.Count != enviadas.Count || cantidades.Any(x => !enviadas.ContainsKey(x.ProductoId)))
                throw new InvalidOperationException("La recepción debe incluir cada producto enviado una vez.");
            ReglasTrasladoInventario.ValidarRecepcion(cantidades.Select(x =>
                (x.ProductoId, enviadas[x.ProductoId], x.CantidadRecibida)).ToArray());
            var lineas = cantidades.Select(x => new RecepcionParcialItemEntrada(x.ProductoId,
                x.CantidadRecibida, enviadas[x.ProductoId] - x.CantidadRecibida,
                MotivoDiferencia: enviadas[x.ProductoId] > x.CantidadRecibida ? "Faltante en recepción" : "")).ToArray();
            await new BodegaCentralRepository(db).RecibirCompletoCentralAsync(new RegistrarRecepcionTrasladoDatos(
                id, Guid.NewGuid().ToString("D"), central.Motivo, "", true, lineas), actor, ct);
            return;
        }
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var transfer = await db.TrasladosInventario.FromSqlInterpolated($"SELECT * FROM inventario_traslados WHERE id={id} FOR UPDATE").SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("No se encontró el traslado.");
        actor.ValidarAmbitoTraslado(transfer.OrigenTipo, transfer.DestinoTipo);
        if (transfer.Estado is "Recibido" or "RecibidoConDiferencia") return;
        // El formulario antiguo no conserva el origen, las conversiones ni las incidencias por recepción.
        if (transfer.OrigenTipo == "Bodega" || transfer.DestinoTipo == "Bodega")
            throw new InvalidOperationException("Confirma desde el detalle del traslado de Bodega Central para registrar la recepción por origen.");
        var items = await db.TrasladosInventarioItems.Where(x => x.TrasladoId == id).OrderBy(x => x.ProductoId).ToListAsync(ct);
        if (items.Count == 0) throw new InvalidOperationException("El traslado no contiene productos.");
        if (cantidades.Count != items.Count || cantidades.Select(x => x.ProductoId).Distinct(StringComparer.Ordinal).Count() != cantidades.Count)
            throw new InvalidOperationException("La recepción debe incluir una cantidad para cada producto del traslado.");
        var cantidadPorProducto = cantidades.ToDictionary(x => x.ProductoId, x => x.CantidadRecibida, StringComparer.Ordinal);
        if (items.Any(item => !cantidadPorProducto.ContainsKey(item.ProductoId)))
            throw new InvalidOperationException("La recepción contiene productos distintos a los del traslado.");
        ReglasTrasladoInventario.ValidarRecepcion(items.Select(item => (item.ProductoId, item.Cantidad, cantidadPorProducto[item.ProductoId])).ToArray());
        var totalFaltante = 0m;
        var nowUtc = DateTime.UtcNow;
        string? equipoRecepcion = null;
        if (transfer.OrigenTipo == "Bodega" || transfer.DestinoTipo == "Bodega")
            equipoRecepcion = await new BodegaCentralRepository(db).ValidarEquipoAsync(actor,
                transfer.DestinoTipo == "Bodega" ? UbicacionInventario.BodegaCentralId : transfer.DestinoSucursalId ?? "", "Recepcion", ct);
        var recepcionId = Guid.NewGuid().ToString("N");
        var recepcion = new InventarioTrasladoRecepcion
        {
            Id = recepcionId,
            EquipoId = equipoRecepcion,
            TrasladoId = transfer.Id,
            OperacionId = Guid.NewGuid().ToString("D"),
            SolicitudHash = $"legacy-rec:{transfer.Id}",
            ActorUid = actor.Uid,
            Observacion = transfer.Motivo,
            EvidenciaUrl = "",
            RecibidoAt = nowUtc
        };
        db.RecepcionesTraslado.Add(recepcion);
        var montoCargo = 0m;
        foreach (var item in items)
        {
            var product = await db.Productos.AsNoTracking().SingleAsync(x => x.Id == item.ProductoId, ct);
            var destination = await LockStockAsync(transfer.DestinoTipo, transfer.DestinoSucursalId, item.ProductoId, ct);
            var before = destination.Cantidad;
            var received = cantidadPorProducto[item.ProductoId];
            var after = received == 0 ? before : ReglasTrasladoInventario.Acreditar(before, received);
            var entradaDestino = received > 0
                ? SetStock(transfer.DestinoTipo, transfer.DestinoSucursalId, item.ProductoId, destination, after, transfer.OrigenTipo == "Bodega" || transfer.DestinoTipo == "Bodega" ? item.CostoUnitario : null)
                : (CostoMovimiento: 0m, SinCosto: 0m);
            item.CantidadRecibida = received;
            item.ExistenciaDestinoAnterior = before;
            item.ExistenciaDestinoPosterior = after;
            var valorUnit = transfer.OrigenTipo == "Bodega" || transfer.DestinoTipo == "Bodega"
                ? item.CostoUnitario : item.ValorUnitarioInterno ?? item.CostoUnitario;
            montoCargo += decimal.Round(received * valorUnit, 2, MidpointRounding.AwayFromZero);
            var shortage = item.Cantidad - received;
            db.RecepcionesTrasladoItems.Add(new InventarioTrasladoRecepcionItem
            {
                RecepcionId = recepcionId,
                ProductoId = item.ProductoId,
                CantidadAceptada = received,
                CantidadFaltante = shortage,
                CantidadDanada = 0m,
                CantidadSobrante = 0m,
                ValorUnitarioInterno = valorUnit,
                MotivoDiferencia = shortage > 0 ? "Faltante en recepción" : "",
                SobranteEstado = "Ninguno",
                FaltanteResolucion = shortage > 0 ? "Pendiente" : "Ninguno"
            });
            if (received > 0) AddMovement(transfer, product, received, before, after, actor, true, recepcionId,
                transfer.DestinoTipo == "Bodega" ? entradaDestino.CostoMovimiento
                    : transfer.OrigenTipo == "Bodega" ? item.CostoUnitario : null,
                entradaDestino.SinCosto);
            totalFaltante += shortage;
        }
        transfer.Estado = totalFaltante > 0 ? "RecibidoConDiferencia" : "Recibido";
        transfer.ActorRecepcionUid = actor.Uid; transfer.RecibidoAt = nowUtc;
        if (transfer.DestinoTipo == "Sucursal" && !string.IsNullOrWhiteSpace(transfer.DestinoSucursalId) && montoCargo > 0m)
        {
            var cfg = await db.CreditoInternoConfigs.AsNoTracking().SingleOrDefaultAsync(x => x.SucursalId == transfer.DestinoSucursalId, ct);
            var hoy = FechaOperativa.Hoy;
            var folioCargo = string.IsNullOrWhiteSpace(transfer.Folio) ? $"TR-{transfer.Id[..Math.Min(8, transfer.Id.Length)].ToUpperInvariant()}" : transfer.Folio;
            db.CreditoInternoCargos.Add(new InventarioCreditoCargo
            {
                Id = Guid.NewGuid().ToString("N"),
                SucursalId = transfer.DestinoSucursalId,
                TrasladoId = transfer.Id,
                RecepcionId = recepcionId,
                Folio = folioCargo,
                Fecha = hoy,
                FechaVencimiento = cfg?.DiasVencimiento is int d ? hoy.AddDays(d) : null,
                MontoOriginal = decimal.Round(montoCargo, 2, MidpointRounding.AwayFromZero),
                MontoAjustado = 0m,
                MontoAbonado = 0m,
                Estado = "Pendiente",
                ActorUid = actor.Uid,
                CreatedAt = nowUtc,
                UpdatedAt = nowUtc
            });
        }
        if (transfer.OrigenTipo == "Bodega" && transfer.DestinoSucursalId is not null && montoCargo > 0m)
        {
            await db.SaveChangesAsync(ct);
            await new BodegaCentralRepository(db).CompensarAsync(transfer.DestinoSucursalId, actor, ct);
        }
        AddAudit(transfer.Id, transfer.Estado == "Recibido" ? "Recibir traslado" : "Recibir traslado con faltante", actor, transfer.Motivo, items.Count,
            new { trasladoId = transfer.Id, recepcionId, enviado = items.Sum(x => x.Cantidad), recibido = items.Sum(x => x.CantidadRecibida ?? 0m), faltante = totalFaltante, cargoInterno = montoCargo,
                productos = items.Select(x => new { productoId = x.ProductoId, enviado = x.Cantidad, recibido = x.CantidadRecibida, faltante = x.Cantidad - (x.CantidadRecibida ?? 0m) }) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<TrasladoDetalle?> ObtenerAsync(string id, CancellationToken ct)
    {
        var history = await HistoryQuery(id).SingleOrDefaultAsync(ct);
        if (history is null) return null;
        var items = await db.TrasladosInventarioItems.AsNoTracking().Where(x => x.TrasladoId == id)
            .Join(db.Productos.AsNoTracking(), i => i.ProductoId, p => p.Id, (i, p) => new TrasladoDetalleItem(
                p.Id, p.Nombre, p.Codigo ?? "", p.Unidad, i.Cantidad, i.CantidadRecibida, i.ExistenciaOrigenAnterior, i.ExistenciaOrigenPosterior,
                i.ExistenciaDestinoAnterior, i.ExistenciaDestinoPosterior)).ToListAsync(ct);
        return new TrasladoDetalle(history, items);
    }

    private IQueryable<TrasladoHistorialFila> HistoryQuery(string? id = null, bool soloCentral = false) =>
        from t in db.TrasladosInventario.AsNoTracking()
        where (id == null || t.Id == id) && (!soloCentral || t.OrigenTipo == "Bodega" || t.DestinoTipo == "Bodega")
        join source in db.Sucursales.AsNoTracking() on t.OrigenSucursalId equals source.Id into sg
        from s in sg.DefaultIfEmpty()
        join destination in db.Sucursales.AsNoTracking() on t.DestinoSucursalId equals destination.Id into dg
        from d in dg.DefaultIfEmpty()
        join sender0 in db.Usuarios.AsNoTracking() on t.ActorDespachoUid equals sender0.Uid into ug
        from sender in ug.DefaultIfEmpty()
        join receiver0 in db.Usuarios.AsNoTracking() on t.ActorRecepcionUid equals receiver0.Uid into rg
        from receiver in rg.DefaultIfEmpty()
        orderby t.DespachadoAt descending
        select new TrasladoHistorialFila(t.Id,
            t.OrigenTipo == "Bodega" ? "Bodega central" : (s != null ? s.Nombre : "Sucursal"),
            t.DestinoTipo == "Bodega" ? "Bodega central" : (d != null ? d.Nombre : "Sucursal"),
            t.Estado, t.Motivo, sender != null ? sender.Username : "Usuario", receiver != null ? receiver.Username : "Pendiente",
            t.DespachadoAt, t.RecibidoAt, db.TrasladosInventarioItems.Count(i => i.TrasladoId == t.Id));

    private async Task<IReadOnlyList<SucursalOpcion>> SucursalesAsync(CancellationToken ct) =>
        await db.Sucursales.AsNoTracking().Where(x => x.Activa).OrderBy(x => x.Nombre).Select(x => new SucursalOpcion(x.Id, x.Nombre)).ToListAsync(ct);

    private async Task ValidarSucursalAsync(string? id, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id) || !await db.Sucursales.AsNoTracking().AnyAsync(x => x.Id == id && x.Activa, ct))
            throw new InvalidOperationException("La sucursal no existe o está inactiva.");
    }

    private async Task<InventarioExistencia?> LockBranchStockAsync(string branch, string product, CancellationToken ct) =>
        await db.ExistenciasInventario.FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id={branch} AND producto_id={product} FOR UPDATE").SingleOrDefaultAsync(ct);

    private async Task<LockedStock> LockWarehouseStockAsync(string product, CancellationToken ct) =>
        new(null, await db.ExistenciasBodega.FromSqlInterpolated($"SELECT * FROM inventario_bodega_existencias WHERE producto_id={product} FOR UPDATE").SingleOrDefaultAsync(ct));

    private async Task<LockedStock> LockStockAsync(string location, string? branch, string product, CancellationToken ct) => location == "Bodega"
        ? await LockWarehouseStockAsync(product, ct) : new(await LockBranchStockAsync(branch!, product, ct), null);

    /// <returns>En Bodega Central, costo del movimiento y cantidad pendiente de valorización de una entrada.</returns>
    private (decimal CostoMovimiento, decimal SinCosto) SetStock(string location, string? branch, string product, LockedStock current, decimal amount, decimal? costo = null)
    {
        var antes = current.Cantidad;
        var now = DateTime.UtcNow;
        if (location == "Bodega")
        {
            var stock = current.Bodega;
            if (stock is null) db.ExistenciasBodega.Add(stock = new InventarioBodegaExistencia { ProductoId = product, Cantidad = 0m, UpdatedAt = now });
            var resultado = (CostoMovimiento: stock.CostoPromedio, SinCosto: 0m);
            if (amount > antes)
                resultado = ReglasBodegaCentral.AplicarEntradaCentral(stock, antes, amount - antes, costo);
            else if (amount < antes)
            {
                ReglasBodegaCentral.ExigirExistenciaValorizada(stock, antes - amount, product);
                ReglasBodegaCentral.AplicarSalidaCentral(stock, antes, antes - amount, pendientePrimero: false);
            }
            stock.Cantidad = amount;
            stock.UpdatedAt = now;
            return resultado;
        }
        else
        {
            var stock = current.Branch;
            if (stock is null) db.ExistenciasInventario.Add(stock = new InventarioExistencia { SucursalId = branch!, ProductoId = product, Cantidad = amount, UpdatedAt = now });
            else { stock.Cantidad = amount; stock.UpdatedAt = now; }
            if (costo is > 0m)
            {
                stock.CostoPromedio = ReglasBodegaCentral.CostoPromedioTrasEntrada(antes, stock.CostoPromedio, amount - antes, costo.Value);
                stock.UltimoCosto = costo.Value;
            }
            return (costo ?? 0m, 0m);
        }
    }

    private void AddMovement(InventarioTraslado transfer, Producto product, decimal amount, decimal before, decimal after, ActorInventario actor, bool receive, string? recepcionId = null, decimal? costo = null, decimal sinCosto = 0m)
    {
        var central = receive ? transfer.DestinoTipo == "Bodega" : transfer.OrigenTipo == "Bodega";
        var movementType = receive ? "TrasladoEntrada" : "TrasladoSalida";
        var signed = receive ? amount : -amount;
        if (central)
        {
            // En Bodega Central el costo siempre proviene de la operación; nunca del catálogo.
            db.MovimientosBodega.Add(new InventarioBodegaMovimiento
            {
                ProductoId = product.Id, Tipo = movementType, Cantidad = signed, ExistenciaAnterior = before, ExistenciaPosterior = after,
                CostoUnitario = costo ?? 0m, CantidadSinCosto = sinCosto, Referencia = transfer.Id, Observacion = transfer.Motivo,
                ActorUid = actor.Uid, TrasladoId = transfer.Id, RecepcionId = recepcionId, CreatedAt = DateTime.UtcNow
            });
            return;
        }
        db.MovimientosInventario.Add(new InventarioMovimiento
        {
            Id = Guid.NewGuid().ToString("N"), SucursalId = receive ? transfer.DestinoSucursalId! : transfer.OrigenSucursalId!,
            ProductoId = product.Id, Tipo = movementType, Cantidad = signed, CostoUnitario = costo ?? Math.Max(0, product.CostoUnitario),
            Referencia = transfer.Id, Observacion = transfer.Motivo, ActorUid = actor.Uid, CreatedAt = DateTime.UtcNow,
            ExistenciaAnterior = before, ExistenciaPosterior = after, TrasladoId = transfer.Id, RecepcionId = recepcionId
        });
    }

    private void AddAudit(string id, string action, ActorInventario actor, string reason, int count, object? data = null) => db.Bitacora.Add(new BitacoraEvento
    {
        FechaHora = DateTime.UtcNow, UsuarioUid = actor.Uid, UsuarioNombre = actor.Nombre, Rol = actor.Rol,
        SucursalId = actor.SucursalId, Modulo = "Inventario", Accion = action, Entidad = "Traslado de inventario", EntidadId = id,
        Descripcion = $"{action}: {count} producto(s). Motivo: {reason.Trim()}", Resultado = "Exitoso",
        DatosNuevos = JsonSerializer.Serialize(data ?? new { trasladoId = id, cantidadProductos = count, motivo = reason.Trim() }),
        Ruta = actor.Rol is "admin" or "abastecimiento" ? "/inventario/abastecimiento?tab=envios" : "/inventario/traslados", Ip = actor.Ip
    });

    private static void Authorize(ActorInventario actor)
    {
        if (string.IsNullOrWhiteSpace(actor.Uid) || actor.Rol is not ("inventario" or "superadmin"))
            throw new UnauthorizedAccessException("No tienes permiso para operar los traslados de inventario.");
    }

    private static void AuthorizeDispatch(ActorInventario actor)
    {
        if (actor.Rol is "admin" or "abastecimiento" && !string.IsNullOrWhiteSpace(actor.Uid)) return;
        Authorize(actor);
    }

    private static string HashSolicitud(string motivo, IReadOnlyList<TrasladoFilaEntrada> items,
        string origenTipo, string? origenSucursalId, string destinoTipo, string? destinoSucursalId)
    {
        var canonical = JsonSerializer.Serialize(new
        {
            origenTipo,
            origenSucursalId,
            destinoTipo,
            destinoSucursalId,
            motivo = motivo.Trim(),
            items = items.OrderBy(x => x.ProductoId, StringComparer.Ordinal)
                .Select(x => new { productoId = x.ProductoId, cantidad = x.Cantidad.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) })
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    private static T DevolverSiCoincide<T>(string hashExistente, string hashRecibido, T resultado)
    {
        if (!string.Equals(hashExistente, hashRecibido, StringComparison.Ordinal))
            throw new InvalidOperationException("Este identificador de operación ya se usó con otros datos. Recarga el módulo antes de volver a intentar.");
        return resultado;
    }

    private async Task<T> EjecutarConReintentoDeConcurrenciaAsync<T>(Func<Task<T>> ejecutar, CancellationToken ct)
    {
        const int maxAttempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            try { return await ejecutar(); }
            catch (Exception ex) when (EsConflictoConcurrencia(ex))
            {
                db.ChangeTracker.Clear();
                if (attempt >= maxAttempts)
                    throw new InvalidOperationException("El inventario cambió mientras se guardaba la operación. No se aplicaron cambios parciales; actualiza las existencias e intenta de nuevo.", ex);
                await Task.Delay(TimeSpan.FromMilliseconds(40 * attempt + Random.Shared.Next(20, 80)), ct);
            }
        }
    }

    private static bool EsConflictoConcurrencia(Exception exception)
    {
        var postgres = exception.GetBaseException() as PostgresException;
        return postgres?.SqlState is PostgresErrorCodes.SerializationFailure
            or PostgresErrorCodes.DeadlockDetected
            or PostgresErrorCodes.UniqueViolation;
    }

    private sealed record LockedStock(InventarioExistencia? Branch, InventarioBodegaExistencia? Bodega)
    {
        public decimal Cantidad => Bodega?.Cantidad ?? Branch?.Cantidad ?? 0m;
    }
}
