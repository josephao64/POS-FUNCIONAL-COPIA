using System.Data;
using System.Globalization;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class CargaInventarioRepository(ControlOperativoDbContext db) : ICargaInventarioRepository
{
    public async Task<CargaInventarioContexto> PrepararAsync(string? sucursalId, ActorInventario actor, CancellationToken ct)
    {
        var activeBranches = await db.Sucursales.AsNoTracking()
            .Where(s => s.Activa)
            .OrderBy(s => s.Nombre)
            .Select(s => new SucursalOpcion(s.Id, s.Nombre))
            .ToListAsync(ct);

        var resolvedBranch = ReglasCargaInventario.ResolverSucursal(sucursalId, actor, activeBranches);
        var isSuper = actor.Rol == "superadmin";
        var visibleBranches = isSuper
            ? activeBranches
            : activeBranches.Where(s => s.Id == resolvedBranch).ToList();

        var products = await db.Productos.AsNoTracking()
            .Where(p => p.Activo)
            .OrderBy(p => p.Nombre)
            .Select(p => new
            {
                p.Id,
                Nombre = p.Nombre ?? "",
                Codigo = p.Codigo ?? "",
                CodigoBarras = p.CodigoBarras ?? "",
                Unidad = p.Unidad ?? "Unidad",
                Tipo = p.Tipo ?? "NoTransformado",
                Categoria = p.Categoria ?? "",
                p.CostoUnitario
            })
            .ToListAsync(ct);

        var activeCategories = await db.CategoriasProducto.AsNoTracking()
            .Where(c => c.Activa)
            .OrderBy(c => c.Orden)
            .ThenBy(c => c.Nombre)
            .Select(c => c.Nombre)
            .ToListAsync(ct);

        var stocks = await db.ExistenciasInventario.AsNoTracking()
            .Where(e => e.SucursalId == resolvedBranch)
            .ToDictionaryAsync(e => e.ProductoId, e => e.Cantidad, ct);

        var catalog = products
            .Select(p => new CargaInventarioProductoOpcion(
                p.Id,
                p.Nombre.ToUpperInvariant(),
                p.Codigo.Trim(),
                p.CodigoBarras.Trim(),
                p.Unidad,
                p.Tipo,
                stocks.GetValueOrDefault(p.Id, 0m),
                p.CostoUnitario,
                p.Categoria.Trim()))
            .ToArray();

        var history = await (
            from c in db.CargasInventario.AsNoTracking()
            join s in db.Sucursales.AsNoTracking() on c.SucursalId equals s.Id
            join u in db.Usuarios.AsNoTracking() on c.ActorUid equals u.Uid
            where c.SucursalId == resolvedBranch
            orderby c.CreatedAt descending
            select new CargaInventarioHistorialItem(
                c.Id,
                c.SucursalId,
                s.Nombre,
                u.Username,
                c.Modalidad,
                c.CantidadProductos,
                c.CreatedAt))
            .Take(50)
            .ToListAsync(ct);

        return new CargaInventarioContexto(resolvedBranch, isSuper, visibleBranches, catalog, history, activeCategories);
    }

    public async Task<CargaInventarioProductoOpcion> CrearProductoRapidoAsync(
        CrearProductoRapidoCargaDatos datos,
        ActorInventario actor,
        CancellationToken ct)
    {
        var activeBranches = await db.Sucursales.AsNoTracking()
            .Where(s => s.Activa)
            .OrderBy(s => s.Nombre)
            .Select(s => new SucursalOpcion(s.Id, s.Nombre))
            .ToListAsync(ct);

        var branchId = ReglasCargaInventario.ResolverSucursalProductoRapido(datos.SucursalId, actor, activeBranches);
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
                throw new InvalidOperationException($"Ya existe un producto con el nombre «{clean.Nombre}». Búscalo en la lista para agregarlo.");

            if (clean.Codigo.Length > 0 && await db.Productos.AsNoTracking().AnyAsync(p => (p.Codigo ?? "").Trim().ToUpper() == clean.Codigo, ct))
                throw new InvalidOperationException($"El código interno «{clean.Codigo}» ya está asignado a otro producto.");

            if (clean.CodigoBarras.Length > 0 && await db.Productos.AsNoTracking().AnyAsync(p => (p.CodigoBarras ?? "").Trim() == clean.CodigoBarras, ct))
                throw new InvalidOperationException($"El código de barras/SKU «{clean.CodigoBarras}» ya está asignado a otro producto.");

            var now = DateTime.UtcNow;
            var product = new Producto
            {
                Id = Guid.NewGuid().ToString(),
                Nombre = clean.Nombre,
                Unidad = clean.Unidad,
                Categoria = clean.Categoria,
                Codigo = clean.Codigo,
                CodigoBarras = clean.CodigoBarras,
                PrecioVenta = clean.PrecioVenta,
                CostoUnitario = clean.CostoUnitario,
                StockMinimo = 0m,
                Vendible = clean.Vendible,
                Activo = true,
                Tipo = clean.Tipo,
                RequiereCocina = false,
                TiempoEstimadoMinutos = null,
                UpdatedAt = now,
                CreatedByJson = JsonSerializer.Serialize(new
                {
                    uid = actor.Uid,
                    username = actor.Nombre,
                    origen = "alta-rapida-carga-inventario",
                    sucursalId = branchId
                })
            };

            db.Productos.Add(product);
            db.Bitacora.Add(new BitacoraEvento
            {
                UsuarioUid = actor.Uid,
                UsuarioNombre = actor.Nombre,
                Rol = actor.Rol,
                SucursalId = branchId,
                Modulo = "Inventario",
                Accion = "Crear producto rápido",
                Entidad = "Producto",
                EntidadId = product.Id,
                Descripcion = actor.Rol == "abastecimiento"
                    ? $"Producto rápido agregado a pedido de sucursal: {clean.Nombre}"
                    : $"Producto rápido creado desde Carga manual: {clean.Nombre}",
                Resultado = "Exitoso",
                DatosNuevos = JsonSerializer.Serialize(new
                {
                    product.Id,
                    product.Nombre,
                    product.Tipo,
                    product.Unidad,
                    product.Categoria,
                    product.Codigo,
                    product.CodigoBarras,
                    product.PrecioVenta,
                    product.CostoUnitario,
                    product.Vendible
                }),
                Ruta = actor.Rol == "abastecimiento" ? "/inventario/abastecimiento?tab=pedidos" : "/inventario/cargas",
                Ip = actor.Ip
            });

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new CargaInventarioProductoOpcion(
                product.Id,
                product.Nombre,
                product.Codigo,
                product.CodigoBarras,
                product.Unidad,
                product.Tipo,
                0m,
                product.CostoUnitario,
                product.Categoria);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new InvalidOperationException("El nombre, código o SKU ya pertenece a otro producto existente.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new InvalidOperationException("El nombre, código o SKU ya pertenece a otro producto existente.", ex);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.SerializationFailure)
        {
            throw new InvalidOperationException("Conflicto concurrente al registrar el producto. Intenta nuevamente.", ex);
        }
    }

    public async Task<ConfirmarCargaInventarioResultado> ConfirmarAsync(
        ConfirmarCargaInventarioDatos datos,
        ActorInventario actor,
        CancellationToken ct)
    {
        var activeBranches = await db.Sucursales.AsNoTracking()
            .Where(s => s.Activa)
            .OrderBy(s => s.Nombre)
            .Select(s => new SucursalOpcion(s.Id, s.Nombre))
            .ToListAsync(ct);

        var branchId = ReglasCargaInventario.ResolverSucursal(datos.SucursalId, actor, activeBranches);
        var modalidad = ReglasCargaInventario.ValidarModalidad(datos.Modalidad);
        var cargaId = ReglasCargaInventario.ValidarOperacionId(datos.OperacionId);

        var products = await db.Productos.AsNoTracking()
            .Where(p => p.Activo)
            .OrderBy(p => p.Nombre)
            .Select(p => new
            {
                p.Id,
                Nombre = p.Nombre ?? "",
                Codigo = p.Codigo ?? "",
                CodigoBarras = p.CodigoBarras ?? "",
                Unidad = p.Unidad ?? "Unidad",
                Tipo = p.Tipo ?? "NoTransformado",
                p.CostoUnitario
            })
            .ToListAsync(ct);

        var stocksSnapshot = await db.ExistenciasInventario.AsNoTracking()
            .Where(e => e.SucursalId == branchId)
            .ToDictionaryAsync(e => e.ProductoId, e => e.Cantidad, ct);

        var catalog = products
            .Select(p => new CargaInventarioProductoOpcion(
                p.Id,
                p.Nombre.ToUpperInvariant(),
                p.Codigo.Trim(),
                p.CodigoBarras.Trim(),
                p.Unidad,
                p.Tipo,
                stocksSnapshot.GetValueOrDefault(p.Id, 0m),
                p.CostoUnitario))
            .ToArray();

        var validation = ReglasCargaInventario.ValidarFilas(
            modalidad,
            cargaId,
            datos.Filas,
            catalog,
            exigirExistenciaVistaPrevia: true);

        if (!validation.EsConfirmable)
            throw new InvalidOperationException(validation.Errores.FirstOrDefault() ?? "Corrige los errores antes de confirmar.");

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var existing = await db.CargasInventario.AsNoTracking()
                .SingleOrDefaultAsync(c => c.Id == cargaId, ct);
            if (existing is not null)
            {
                if (existing.SucursalId != branchId)
                    throw new InvalidOperationException("El identificador de carga ya fue utilizado en otra sucursal.");
                var existingMoves = await db.MovimientosInventario.AsNoTracking()
                    .CountAsync(m => m.CargaId == cargaId, ct);
                return new ConfirmarCargaInventarioResultado(existing.Id, existing.CantidadProductos, existingMoves, true);
            }

            var now = DateTime.UtcNow;
            var header = new InventarioCarga
            {
                Id = cargaId,
                SucursalId = branchId,
                ActorUid = actor.Uid,
                Modalidad = modalidad,
                CantidadProductos = validation.FilasValidas.Count,
                CreatedAt = now
            };
            db.CargasInventario.Add(header);
            await db.SaveChangesAsync(ct);

            var movimientosCreados = 0;
            var auditRows = new List<object>(validation.FilasValidas.Count);

            // Bloqueo en orden estable por ProductoId: evita deadlocks con POS, Compras, Ajustes y Tomas físicas.
            foreach (var row in validation.FilasValidas.OrderBy(x => x.ProductoId, StringComparer.Ordinal))
            {
                var product = await db.Productos
                    .FromSqlInterpolated($"SELECT * FROM productos WHERE id={row.ProductoId} FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
                if (product is null || !product.Activo)
                    throw new InvalidOperationException($"El producto «{row.Nombre}» ya no está activo. Genera una nueva vista previa.");

                var stock = await db.ExistenciasInventario
                    .FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id={branchId} AND producto_id={row.ProductoId} FOR UPDATE")
                    .FirstOrDefaultAsync(ct);

                var actualEnBd = stock?.Cantidad ?? 0m;
                if (actualEnBd != row.ExistenciaActual)
                {
                    throw new InvalidOperationException(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"La existencia de «{row.Nombre}» cambió de {row.ExistenciaActual:0.###} a {actualEnBd:0.###} desde la vista previa. Actualiza la vista previa y vuelve a confirmar."));
                }

                var after = modalidad == "Inicial"
                    ? decimal.Round(row.CantidadIngresada, 3, MidpointRounding.AwayFromZero)
                    : decimal.Round(actualEnBd + row.CantidadIngresada, 3, MidpointRounding.AwayFromZero);

                if (after < 0m)
                    throw new InvalidOperationException($"La existencia resultante de «{row.Nombre}» no puede ser negativa.");

                if (stock is null)
                {
                    db.ExistenciasInventario.Add(new InventarioExistencia
                    {
                        SucursalId = branchId,
                        ProductoId = row.ProductoId,
                        Cantidad = after,
                        UpdatedAt = now
                    });
                }
                else
                {
                    stock.Cantidad = after;
                    stock.UpdatedAt = now;
                }

                if (row.ActualizarCosto)
                {
                    product.CostoUnitario = row.CostoUnitario;
                    product.UpdatedAt = now;
                }

                var delta = decimal.Round(after - actualEnBd, 3, MidpointRounding.AwayFromZero);
                string? movimientoId = null;

                // inventario_movimientos tiene CHECK (cantidad <> 0); si en Carga inicial el conteo
                // coincide con el saldo actual (ej. 0 -> 0), se conserva el ítem en inventario_carga_items
                // sin insertar un renglón de cantidad cero en el Kardex.
                if (delta != 0m)
                {
                    movimientoId = Guid.NewGuid().ToString();
                    var tipoMov = modalidad == "Inicial" && delta > 0m ? "Apertura" : "Ajuste";
                    var refLabel = modalidad == "Inicial" ? "CARGA:INICIAL" : "CARGA:REPOSICION";
                    var obs = $"Carga masiva ({(modalidad == "Inicial" ? "Carga inicial" : "Reposición")}) · Lote {cargaId[..8]}";

                    db.MovimientosInventario.Add(new InventarioMovimiento
                    {
                        Id = movimientoId,
                        SucursalId = branchId,
                        ProductoId = row.ProductoId,
                        Tipo = tipoMov,
                        Cantidad = delta,
                        CostoUnitario = row.CostoUnitario,
                        Referencia = refLabel,
                        Observacion = obs,
                        ActorUid = actor.Uid,
                        CreatedAt = now,
                        ExistenciaAnterior = actualEnBd,
                        ExistenciaPosterior = after,
                        CargaId = cargaId
                    });
                    movimientosCreados++;
                }

                db.CargasInventarioItems.Add(new InventarioCargaItem
                {
                    CargaId = cargaId,
                    ProductoId = row.ProductoId,
                    ExistenciaAnterior = actualEnBd,
                    CantidadIngresada = row.CantidadIngresada,
                    ExistenciaPosterior = after,
                    CostoUnitario = row.CostoUnitario,
                    MovimientoId = movimientoId
                });

                auditRows.Add(new
                {
                    row.ProductoId,
                    row.Nombre,
                    Antes = actualEnBd,
                    Cantidad = row.CantidadIngresada,
                    Despues = after,
                    Delta = delta,
                    Costo = row.CostoUnitario
                });
            }

            var archivoAudit = string.IsNullOrWhiteSpace(datos.NombreArchivo)
                ? null
                : Path.GetFileName(datos.NombreArchivo.Trim());
            var sufijoArchivo = archivoAudit is null ? "" : $" · Archivo: {archivoAudit}";

            db.Bitacora.Add(new BitacoraEvento
            {
                UsuarioUid = actor.Uid,
                UsuarioNombre = actor.Nombre,
                Rol = actor.Rol,
                SucursalId = branchId,
                Modulo = "Inventario",
                Accion = modalidad == "Inicial" ? "Carga inicial masiva" : "Reposición masiva",
                Entidad = "InventarioCarga",
                EntidadId = cargaId,
                Descripcion = $"Carga de inventario ({modalidad}): {validation.FilasValidas.Count} producto(s), {movimientosCreados} movimiento(s) en Kardex{sufijoArchivo}",
                Resultado = "Exitoso",
                DatosNuevos = JsonSerializer.Serialize(new
                {
                    CargaId = cargaId,
                    SucursalId = branchId,
                    Modalidad = modalidad,
                    NombreArchivo = archivoAudit,
                    Responsable = actor.Nombre,
                    FechaHoraGuatemala = now.AddHours(-6).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    Productos = validation.FilasValidas.Count,
                    MovimientosKardex = movimientosCreados,
                    Detalle = auditRows.Take(50)
                }),
                Ruta = "/inventario/cargas",
                Ip = actor.Ip
            });

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new ConfirmarCargaInventarioResultado(cargaId, validation.FilasValidas.Count, movimientosCreados, false);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.SerializationFailure)
        {
            throw new InvalidOperationException("Otro usuario o venta modificó el inventario al mismo tiempo. Genera una nueva vista previa e intenta de nuevo.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure })
        {
            throw new InvalidOperationException("Otro usuario o venta modificó el inventario al mismo tiempo. Genera una nueva vista previa e intenta de nuevo.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            var already = await db.CargasInventario.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cargaId, ct);
            if (already is not null && already.SucursalId == branchId)
            {
                var countMoves = await db.MovimientosInventario.AsNoTracking().CountAsync(m => m.CargaId == cargaId, ct);
                return new ConfirmarCargaInventarioResultado(already.Id, already.CantidadProductos, countMoves, true);
            }
            throw new InvalidOperationException("La carga ya fue procesada anteriormente.", ex);
        }
    }

    public async Task<CargaInventarioDetalleResultado?> ObtenerDetalleAsync(string cargaId, ActorInventario actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cargaId)) return null;
        var isSuper = actor.Rol == "superadmin";
        if (!isSuper && (actor.Rol != "admin" || string.IsNullOrWhiteSpace(actor.SucursalId)))
            throw new UnauthorizedAccessException("No tienes permiso para consultar cargas de inventario.");

        var header = await (
            from c in db.CargasInventario.AsNoTracking()
            join s in db.Sucursales.AsNoTracking() on c.SucursalId equals s.Id
            join u in db.Usuarios.AsNoTracking() on c.ActorUid equals u.Uid
            where c.Id == cargaId
            select new
            {
                c.Id,
                c.SucursalId,
                Sucursal = s.Nombre,
                Responsable = u.Username,
                c.Modalidad,
                c.CantidadProductos,
                c.CreatedAt
            })
            .SingleOrDefaultAsync(ct);

        if (header is null) return null;
        if (!isSuper && header.SucursalId != actor.SucursalId)
            throw new UnauthorizedAccessException("Solo puedes consultar cargas de tu sucursal.");

        var rawItems = await (
            from i in db.CargasInventarioItems.AsNoTracking()
            join p in db.Productos.AsNoTracking() on i.ProductoId equals p.Id
            where i.CargaId == cargaId
            orderby p.Nombre
            select new
            {
                i.ProductoId,
                Nombre = p.Nombre ?? "",
                Codigo = p.Codigo ?? "",
                CodigoBarras = p.CodigoBarras ?? "",
                Unidad = p.Unidad ?? "Unidad",
                i.ExistenciaAnterior,
                i.CantidadIngresada,
                i.ExistenciaPosterior,
                i.CostoUnitario,
                i.MovimientoId
            })
            .ToListAsync(ct);

        List<CargaInventarioDetalleFila> items;
        if (rawItems.Count > 0)
        {
            items = rawItems.Select(i => new CargaInventarioDetalleFila(
                i.ProductoId,
                i.Nombre.ToUpperInvariant(),
                !string.IsNullOrWhiteSpace(i.Codigo) ? i.Codigo.Trim() : i.CodigoBarras.Trim(),
                i.Unidad,
                i.ExistenciaAnterior,
                i.CantidadIngresada,
                i.ExistenciaPosterior - i.ExistenciaAnterior,
                i.ExistenciaPosterior,
                i.CostoUnitario,
                i.MovimientoId)).ToList();
        }
        else
        {
            var rawMoves = await (
                from m in db.MovimientosInventario.AsNoTracking()
                join p in db.Productos.AsNoTracking() on m.ProductoId equals p.Id
                where m.CargaId == cargaId
                orderby p.Nombre
                select new
                {
                    m.ProductoId,
                    Nombre = p.Nombre ?? "",
                    Codigo = p.Codigo ?? "",
                    CodigoBarras = p.CodigoBarras ?? "",
                    Unidad = p.Unidad ?? "Unidad",
                    m.ExistenciaAnterior,
                    m.Cantidad,
                    m.ExistenciaPosterior,
                    m.CostoUnitario,
                    m.Id
                })
                .ToListAsync(ct);

            items = rawMoves.Select(m => new CargaInventarioDetalleFila(
                m.ProductoId,
                m.Nombre.ToUpperInvariant(),
                !string.IsNullOrWhiteSpace(m.Codigo) ? m.Codigo.Trim() : m.CodigoBarras.Trim(),
                m.Unidad,
                m.ExistenciaAnterior ?? 0m,
                Math.Abs(m.Cantidad),
                m.Cantidad,
                m.ExistenciaPosterior ?? 0m,
                m.CostoUnitario,
                m.Id)).ToList();
        }

        return new CargaInventarioDetalleResultado(
            header.Id,
            header.SucursalId,
            header.Sucursal,
            header.Responsable,
            header.Modalidad,
            header.CantidadProductos,
            header.CreatedAt,
            items);
    }
}
