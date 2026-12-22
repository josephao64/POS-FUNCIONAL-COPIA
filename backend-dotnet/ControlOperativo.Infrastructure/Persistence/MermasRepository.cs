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

public sealed class MermasRepository(ControlOperativoDbContext db) : IMermasRepository
{
    public async Task<IReadOnlyList<SucursalOpcion>> UbicacionesAsync(ActorInventario actor, CancellationToken ct)
    {
        var result = new List<SucursalOpcion>();
        if (actor.Rol is "superadmin" or "inventario")
            result.Add(new(UbicacionInventario.BodegaCentralId, UbicacionInventario.BodegaCentralNombre));
        if (actor.Rol is "superadmin" or "encargado" or "produccion")
            result.AddRange(await db.Sucursales.AsNoTracking().Where(s => s.Activa && (actor.Rol == "superadmin" || s.Id == actor.SucursalId))
                .OrderBy(s => s.Nombre).Select(s => new SucursalOpcion(s.Id, s.Nombre)).ToListAsync(ct));
        return result;
    }

    private async Task<string> ValidarUbicacionAsync(string ubicacion, ActorInventario actor, CancellationToken ct)
    {
        ReglasMerma.Autorizar(ubicacion, actor);
        if (UbicacionInventario.EsBodega(ubicacion)) return UbicacionInventario.BodegaCentralNombre;
        return await db.Sucursales.AsNoTracking().Where(s => s.Id == ubicacion && s.Activa).Select(s => s.Nombre).SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("La sucursal no existe o está inactiva.");
    }

    public async Task<IReadOnlyList<ProductoMermaOpcion>> BuscarAsync(string ubicacion, string consulta, ActorInventario actor, CancellationToken ct)
    {
        await ValidarUbicacionAsync(ubicacion, actor, ct);
        var pattern = $"%{(consulta ?? "").Trim()}%";
        var products = await db.Productos.AsNoTracking().Where(p => p.Activo &&
            (EF.Functions.ILike(p.Nombre, pattern) || EF.Functions.ILike(p.Codigo ?? "", pattern)))
            .OrderBy(p => p.Nombre).Take(40).Select(p => new { p.Id, p.Nombre, p.Unidad }).ToListAsync(ct);
        var ids = products.Select(p => p.Id).ToArray();
        var stocks = UbicacionInventario.EsBodega(ubicacion)
            ? await db.ExistenciasBodega.AsNoTracking().Where(s => ids.Contains(s.ProductoId)).ToDictionaryAsync(s => s.ProductoId, s => s.Cantidad, ct)
            : await db.ExistenciasInventario.AsNoTracking().Where(s => s.SucursalId == ubicacion && ids.Contains(s.ProductoId)).ToDictionaryAsync(s => s.ProductoId, s => s.Cantidad, ct);
        return products.Select(p => new ProductoMermaOpcion(p.Id, p.Nombre, p.Unidad, stocks.GetValueOrDefault(p.Id))).ToArray();
    }

    public async Task<DetalleProductoMerma> ProductoAsync(string ubicacion, string producto, ActorInventario actor, CancellationToken ct)
    {
        await ValidarUbicacionAsync(ubicacion, actor, ct);
        var product = await db.Productos.AsNoTracking().SingleOrDefaultAsync(p => p.Id == producto && p.Activo, ct)
            ?? throw new InvalidOperationException("El producto no existe o está inactivo.");
        decimal stock;
        IReadOnlyList<LoteMermaOpcion> lots;
        if (UbicacionInventario.EsBodega(ubicacion))
        {
            stock = await db.ExistenciasBodega.AsNoTracking().Where(s => s.ProductoId == producto).Select(s => s.Cantidad).SingleOrDefaultAsync(ct);
            var rows = await db.LotesBodega.AsNoTracking().Where(l => l.ProductoId == producto && l.CantidadDisponible > 0)
                .OrderBy(l => l.FechaVencimiento).ThenBy(l => l.Id).ToListAsync(ct);
            lots = rows.Select(l => new LoteMermaOpcion(l.Id.ToString(CultureInfo.InvariantCulture), l.CodigoLote, l.FechaVencimiento, l.CantidadDisponible)).ToArray();
        }
        else
        {
            stock = await db.ExistenciasInventario.AsNoTracking().Where(s => s.SucursalId == ubicacion && s.ProductoId == producto).Select(s => s.Cantidad).SingleOrDefaultAsync(ct);
            lots = await db.LotesSucursal.AsNoTracking().Where(l => l.SucursalId == ubicacion && l.ProductoId == producto && !l.Anulado && l.Disponible > 0)
                .OrderBy(l => l.FechaVencimiento).ThenBy(l => l.Id).Select(l => new LoteMermaOpcion(l.Id, l.Codigo, l.FechaVencimiento, l.Disponible)).ToListAsync(ct);
        }
        return new(new(product.Id, product.Nombre, product.Unidad, stock), lots, Math.Max(0, stock - lots.Sum(l => l.Disponible)));
    }

    public async Task<HistorialMermas> HistorialAsync(string ubicacion, int pagina, ActorInventario actor, CancellationToken ct)
    {
        await ValidarUbicacionAsync(ubicacion, actor, ct);
        var query = db.Mermas.AsNoTracking().Where(m => m.UbicacionId == ubicacion);
        var total = await query.CountAsync(ct);
        var page = Math.Clamp(pagina, 1, Math.Max(1, (int)Math.Ceiling(total / (double)ReglasMerma.TamanoPagina)));
        return new(await query.OrderByDescending(m => m.CreatedAt).ThenBy(m => m.Id)
            .Skip((page - 1) * ReglasMerma.TamanoPagina).Take(ReglasMerma.TamanoPagina).ToListAsync(ct), total, page);
    }

    public async Task<MermaResultado> RegistrarAsync(RegistrarMermaDatos datos, ActorInventario actor, CancellationToken ct)
    {
        var locationName = await ValidarUbicacionAsync(datos.UbicacionId, actor, ct);
        var operation = ReglasAjusteInventario.ValidarOperacionId(datos.OperacionId);
        if (operation == Guid.Empty.ToString("D")) throw new InvalidOperationException("Identificador de operación inválido.");
        var reason = ReglasAjusteInventario.ValidarObservacion(datos.Motivo);
        ReglasAjusteInventario.CalcularDelta("Salida", datos.Cantidad);
        var lotId = string.IsNullOrWhiteSpace(datos.LoteId) ? null : datos.LoteId.Trim();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        { datos.UbicacionId, datos.ProductoId, cantidad = datos.Cantidad.ToString("0.000", CultureInfo.InvariantCulture), datos.Unidad, reason, lotId, actor.Uid }))));

        for (var intento = 0; ; intento++)
        {
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var prior = await db.Mermas.AsNoTracking().SingleOrDefaultAsync(m => m.Id == operation, ct);
                if (prior is not null)
                {
                    if (prior.SolicitudHash != hash) throw new InvalidOperationException("Esta operación ya fue registrada con datos diferentes. Abre un nuevo registro de merma.");
                    return new(prior, true);
                }
                var product = await db.Productos.FromSqlInterpolated($"SELECT * FROM productos WHERE id={datos.ProductoId} FOR UPDATE").SingleOrDefaultAsync(ct);
                if (product is null || !product.Activo) throw new InvalidOperationException("Selecciona un producto activo del catálogo.");
                if (datos.Unidad != product.Unidad) throw new InvalidOperationException("La unidad debe coincidir con la unidad base del producto. Vuelve a seleccionarlo.");
                ReglasMerma.ValidarCantidad(datos.Cantidad, product.Unidad);
                var warehouse = UbicacionInventario.EsBodega(datos.UbicacionId);
                var now = DateTime.UtcNow;
                decimal before;
                string lotCode = "";
                decimal costoCentral = 0m, sinCostoCentral = 0m;
                if (warehouse)
                {
                    var stock = await db.ExistenciasBodega.FromSqlInterpolated($"SELECT * FROM inventario_bodega_existencias WHERE producto_id={product.Id} FOR UPDATE").SingleOrDefaultAsync(ct);
                    before = stock?.Cantidad ?? 0;
                    ValidarSaldo(before, datos.Cantidad, product.Unidad);
                    var lots = await db.LotesBodega.FromSqlInterpolated($"SELECT * FROM inventario_bodega_lotes WHERE producto_id={product.Id} AND cantidad_disponible > 0 ORDER BY id FOR UPDATE").ToListAsync(ct);
                    ValidarSaldoSinLote(before, lots.Sum(l => l.CantidadDisponible), lotId, datos.Cantidad);
                    if (lotId is not null)
                    {
                        var lot = lots.SingleOrDefault(l => l.Id.ToString(CultureInfo.InvariantCulture) == lotId)
                            ?? throw new InvalidOperationException("El lote seleccionado ya no está disponible para este producto.");
                        ValidarSaldo(lot.CantidadDisponible, datos.Cantidad, product.Unidad);
                        lot.CantidadDisponible -= datos.Cantidad; lot.UpdatedAt = now; lotCode = lot.CodigoLote;
                    }
                    // Las mermas consumen primero la parte pendiente de valorización, salvo un lote valorizado indicado.
                    var pendientePrimero = lotId is null || lots.Single(l => l.Id.ToString(CultureInfo.InvariantCulture) == lotId).CostoPendiente;
                    sinCostoCentral = ReglasBodegaCentral.AplicarSalidaCentral(stock!, before, datos.Cantidad, pendientePrimero);
                    costoCentral = datos.Cantidad > sinCostoCentral ? stock!.CostoPromedio : 0m;
                    stock!.Cantidad -= datos.Cantidad; stock.UpdatedAt = now;
                }
                else
                {
                    var stock = await db.ExistenciasInventario.FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id={datos.UbicacionId} AND producto_id={product.Id} FOR UPDATE").SingleOrDefaultAsync(ct);
                    before = stock?.Cantidad ?? 0;
                    ValidarSaldo(before, datos.Cantidad, product.Unidad);
                    var lots = await LotesProduccion.CargarAsync(db, datos.UbicacionId, [product.Id], ct);
                    ValidarSaldoSinLote(before, lots.Sum(l => l.Disponible), lotId, datos.Cantidad);
                    if (lotId is not null)
                    {
                        var lot = lots.SingleOrDefault(l => l.Id == lotId)
                            ?? throw new InvalidOperationException("El lote seleccionado ya no está disponible para este producto.");
                        ValidarSaldo(lot.Disponible, datos.Cantidad, product.Unidad);
                        lot.Disponible -= datos.Cantidad; lotCode = lot.Codigo;
                    }
                    stock!.Cantidad -= datos.Cantidad; stock.UpdatedAt = now;
                }
                var merma = new InventarioMerma
                {
                    Id = operation, UbicacionId = datos.UbicacionId, UbicacionNombre = locationName,
                    ProductoId = product.Id, ProductoNombre = product.Nombre, Cantidad = datos.Cantidad,
                    Unidad = product.Unidad, Motivo = reason, LoteId = lotId, LoteCodigo = lotCode,
                    ExistenciaAnterior = before, ExistenciaPosterior = before - datos.Cantidad,
                    ActorUid = actor.Uid, ActorNombre = actor.Nombre, SolicitudHash = hash, CreatedAt = now
                };
                db.Mermas.Add(merma);
                var reference = $"MERMA:{operation}";
                var observation = $"Merma: {reason}" + (lotId is null ? " · Sin lote" : $" · Lote: {lotCode}");
                if (warehouse)
                    db.MovimientosBodega.Add(new InventarioBodegaMovimiento
                    {
                        ProductoId = product.Id, Tipo = "Ajuste", Cantidad = -datos.Cantidad,
                        ExistenciaAnterior = before, ExistenciaPosterior = merma.ExistenciaPosterior,
                        CostoUnitario = costoCentral, CantidadSinCosto = sinCostoCentral, Referencia = reference, Observacion = observation,
                        ActorUid = actor.Uid, OperacionId = reference, SolicitudHash = hash, CreatedAt = now
                    });
                else
                    db.MovimientosInventario.Add(new InventarioMovimiento
                    {
                        Id = Guid.NewGuid().ToString("D"), SucursalId = datos.UbicacionId, ProductoId = product.Id,
                        Tipo = "Ajuste", Cantidad = -datos.Cantidad, ExistenciaAnterior = before, ExistenciaPosterior = merma.ExistenciaPosterior,
                        CostoUnitario = Math.Max(0, product.CostoUnitario), Referencia = reference, Observacion = observation,
                        ActorUid = actor.Uid, OperacionId = reference, CreatedAt = now
                    });
                db.Bitacora.Add(new BitacoraEvento
                {
                    UsuarioUid = actor.Uid, UsuarioNombre = actor.Nombre, Rol = actor.Rol,
                    SucursalId = warehouse ? null : datos.UbicacionId, Modulo = "Inventario", Accion = "Registrar merma",
                    Entidad = "Merma", EntidadId = operation, Descripcion = $"{product.Nombre}: {datos.Cantidad:0.###} {product.Unidad}. {reason}",
                    Resultado = "Exitoso", DatosAnteriores = JsonSerializer.Serialize(new { existencia = before }),
                    DatosNuevos = JsonSerializer.Serialize(merma), Ruta = "/inventario/mermas", Ip = actor.Ip
                });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return new(merma, false);
            }
            catch (Exception ex) when (Reintentable(ex))
            {
                db.ChangeTracker.Clear();
                if (intento >= 2) throw new InvalidOperationException("El inventario cambió durante el registro. Reintenta con el mismo formulario; una merma confirmada no se descontará otra vez.", ex);
            }
        }
    }

    private static bool Reintentable(Exception ex) => (ex as PostgresException ?? ex.InnerException as PostgresException)?.SqlState
        is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.UniqueViolation;

    private static void ValidarSaldo(decimal disponible, decimal cantidad, string unidad)
    {
        if (cantidad > disponible)
            throw new InvalidOperationException($"La merma supera la existencia disponible: {disponible:0.###} {unidad}. Corrige la cantidad.");
    }

    private static void ValidarSaldoSinLote(decimal stock, decimal lotes, string? loteId, decimal cantidad)
    {
        if (lotes > stock) throw new InvalidOperationException("Los lotes no concilian con la existencia. Solicita revisar el inventario antes de registrar la merma.");
        if (loteId is null && cantidad > stock - lotes)
            throw new InvalidOperationException("Selecciona el lote del producto dañado. La cantidad sin lote no cubre esta merma.");
    }
}
