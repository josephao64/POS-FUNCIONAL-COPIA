using System.Data;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class AjustesInventarioRepository(ControlOperativoDbContext db) : IAjustesInventarioRepository
{
    public async Task<IReadOnlyList<SucursalOpcion>> SucursalesActivasAsync(CancellationToken ct) =>
        await db.Sucursales.AsNoTracking()
            .Where(s => s.Activa)
            .OrderBy(s => s.Nombre)
            .Select(s => new SucursalOpcion(s.Id, s.Nombre))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<ProductoAjusteOpcion>> BuscarProductosAsync(
        string sucursalId, string consulta, ActorInventario actor, CancellationToken ct)
    {
        ReglasAjusteInventario.AutorizarRegistro(sucursalId, actor);
        if (!await db.Sucursales.AsNoTracking().AnyAsync(s => s.Id == sucursalId && s.Activa, ct))
            throw new InvalidOperationException("La sucursal seleccionada no existe o está inactiva.");

        var term = (consulta ?? "").Trim();
        var query = db.Productos.AsNoTracking().Where(p => p.Activo);
        if (term.Length > 0)
        {
            var pattern = $"%{term}%";
            query = query.Where(p =>
                EF.Functions.ILike(p.Nombre, pattern) ||
                EF.Functions.ILike(p.Codigo ?? "", pattern) ||
                EF.Functions.ILike(p.CodigoBarras ?? "", pattern));
        }

        var products = await query
            .OrderBy(p => p.Nombre)
            .Take(40)
            .Select(p => new
            {
                p.Id,
                Nombre = p.Nombre ?? "",
                Codigo = p.Codigo ?? "",
                CodigoBarras = p.CodigoBarras ?? "",
                Unidad = p.Unidad ?? "Unidad",
                Categoria = p.Categoria ?? "",
                Tipo = p.Tipo ?? "NoTransformado",
                StockMinimo = (decimal?)p.StockMinimo ?? 0m
            })
            .ToListAsync(ct);

        if (products.Count == 0) return [];

        var ids = products.Select(p => p.Id).ToArray();
        var stocks = await db.ExistenciasInventario.AsNoTracking()
            .Where(e => e.SucursalId == sucursalId && ids.Contains(e.ProductoId))
            .ToDictionaryAsync(e => e.ProductoId, e => e.Cantidad, ct);

        var openCounts = (await db.TomasInventarioItems.AsNoTracking()
            .Where(t => t.SucursalId == sucursalId && t.Activo && ids.Contains(t.ProductoId))
            .Select(t => t.ProductoId)
            .Distinct()
            .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        var saleRecipes = (await db.Recetas.AsNoTracking()
            .Where(r => r.Activa && r.ModoConsumo == "venta" && r.ProductoId != null && ids.Contains(r.ProductoId))
            .Select(r => r.ProductoId!)
            .Distinct()
            .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        return products
            .OrderByDescending(p => term.Length > 0 && (
                string.Equals(p.Codigo, term, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.CodigoBarras, term, StringComparison.OrdinalIgnoreCase)))
            .ThenByDescending(p => term.Length > 0 && p.Nombre.StartsWith(term, StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => p.Nombre, StringComparer.OrdinalIgnoreCase)
            .Select(p => new ProductoAjusteOpcion(
                p.Id,
                p.Nombre.ToUpperInvariant(),
                p.Codigo,
                p.CodigoBarras,
                p.Unidad,
                p.Categoria,
                p.Tipo,
                stocks.GetValueOrDefault(p.Id, 0m),
                p.StockMinimo,
                openCounts.Contains(p.Id),
                p.Tipo == "Transformado" && saleRecipes.Contains(p.Id)))
            .ToArray();
    }

    public async Task<ResultadoAjusteInventario> RegistrarAsync(
        RegistrarAjusteDatos datos, ActorInventario actor, CancellationToken ct)
    {
        ReglasAjusteInventario.AutorizarRegistro(datos.SucursalId, actor);
        if (string.IsNullOrWhiteSpace(datos.ProductoId))
            throw new InvalidOperationException("Selecciona un producto del catálogo.");

        var tipo = datos.TipoMovimiento.Trim();
        var delta = ReglasAjusteInventario.CalcularDelta(tipo, datos.Cantidad);
        var observacion = ReglasAjusteInventario.ValidarObservacion(datos.Observacion);
        var operacionId = ReglasAjusteInventario.ValidarOperacionId(datos.OperacionId);

        if (!await db.Sucursales.AsNoTracking().AnyAsync(s => s.Id == datos.SucursalId && s.Activa, ct))
            throw new InvalidOperationException("La sucursal seleccionada no existe o está inactiva.");

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var existing = await db.MovimientosInventario.AsNoTracking()
                .SingleOrDefaultAsync(m => m.OperacionId == operacionId, ct);
            if (existing is not null)
                return await BuildDuplicateResultAsync(existing, actor, ct);

            // Mismo orden de bloqueo que POS, Compras y Tomas físicas para evitar deadlocks.
            var product = await db.Productos
                .FromSqlInterpolated($"SELECT * FROM productos WHERE id={datos.ProductoId} FOR UPDATE")
                .SingleOrDefaultAsync(ct);
            if (product is null || !product.Activo)
                throw new InvalidOperationException("El producto seleccionado no existe o está inactivo.");

            var stock = await db.ExistenciasInventario
                .FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id={datos.SucursalId} AND producto_id={datos.ProductoId} FOR UPDATE")
                .SingleOrDefaultAsync(ct);

            var before = stock?.Cantidad ?? 0m;
            var after = ReglasAjusteInventario.CalcularExistenciaPosterior(before, delta);
            var now = DateTime.UtcNow;

            if (stock is null)
            {
                stock = new InventarioExistencia
                {
                    SucursalId = datos.SucursalId,
                    ProductoId = datos.ProductoId,
                    Cantidad = after,
                    UpdatedAt = now
                };
                db.ExistenciasInventario.Add(stock);
            }
            else
            {
                stock.Cantidad = after;
                stock.UpdatedAt = now;
            }

            var movimiento = new InventarioMovimiento
            {
                Id = Guid.NewGuid().ToString(),
                SucursalId = datos.SucursalId,
                ProductoId = datos.ProductoId,
                Tipo = "Ajuste",
                Cantidad = delta,
                CostoUnitario = Math.Max(0m, product.CostoUnitario),
                Referencia = tipo == "Entrada" ? "AJUSTE:ENTRADA" : "AJUSTE:SALIDA",
                Observacion = observacion,
                ActorUid = actor.Uid,
                CreatedAt = now,
                ExistenciaAnterior = before,
                ExistenciaPosterior = after,
                OperacionId = operacionId
            };
            db.MovimientosInventario.Add(movimiento);

            db.Bitacora.Add(new BitacoraEvento
            {
                UsuarioUid = actor.Uid,
                UsuarioNombre = actor.Nombre,
                Rol = actor.Rol,
                SucursalId = datos.SucursalId,
                Modulo = "Inventario",
                Accion = tipo == "Entrada" ? "Ajuste de entrada" : "Ajuste de salida",
                Entidad = "Producto",
                EntidadId = product.Id,
                Descripcion = $"Ajuste manual ({tipo}) de {datos.Cantidad:0.###} {product.Unidad} en {product.Nombre}: {observacion}",
                Resultado = "Exitoso",
                DatosAnteriores = JsonSerializer.Serialize(new { existencia = before }),
                DatosNuevos = JsonSerializer.Serialize(new
                {
                    existencia = after,
                    tipoMovimiento = tipo,
                    cantidad = datos.Cantidad,
                    cambio = delta,
                    observacion,
                    operacionId
                }),
                Ruta = "/inventario/movimientos",
                Ip = actor.Ip
            });

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new ResultadoAjusteInventario(
                movimiento.Id,
                false,
                product.Nombre.ToUpperInvariant(),
                product.Unidad,
                tipo,
                datos.Cantidad,
                before,
                after);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "inventario_movimientos_operacion_id_uq"
        })
        {
            var prior = await db.MovimientosInventario.AsNoTracking()
                .SingleOrDefaultAsync(m => m.OperacionId == operacionId, ct);
            if (prior is not null)
                return await BuildDuplicateResultAsync(prior, actor, ct);
            throw;
        }
    }

    public async Task<HistorialAjustesResultado> ConsultarHistorialAsync(
        FiltroHistorialAjustes filtro, ActorInventario actor, CancellationToken ct)
    {
        ReglasAjusteInventario.AutorizarConsulta(filtro.SucursalId, actor);
        ReglasAjusteInventario.ValidarRangoFechas(filtro.Desde, filtro.Hasta, FechaOperativa.Hoy);
        var tipoFiltro = ReglasAjusteInventario.NormalizarTipoFiltro(filtro.TipoMovimiento);

        var startUtc = DateTime.SpecifyKind(filtro.Desde.ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
        var endUtc = DateTime.SpecifyKind(filtro.Hasta.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
        var term = (filtro.Consulta ?? "").Trim();
        var pageSize = ReglasAjusteInventario.NormalizarTamanoPagina(filtro.TamanoPagina);
        var ordenarPor = ReglasAjusteInventario.NormalizarOrden(filtro.OrdenarPor);
        var direccion = ReglasAjusteInventario.NormalizarDireccion(filtro.Direccion);
        var asc = direccion == "asc";
        var page = Math.Max(1, filtro.Pagina);

        var baseQuery =
            from m in db.MovimientosInventario.AsNoTracking()
            join p in db.Productos.AsNoTracking() on m.ProductoId equals p.Id
            join s in db.Sucursales.AsNoTracking() on m.SucursalId equals s.Id
            join u0 in db.Usuarios.AsNoTracking() on m.ActorUid equals u0.Uid into ug
            from u in ug.DefaultIfEmpty()
            where m.Tipo == "Ajuste"
                  && m.CreatedAt >= startUtc
                  && m.CreatedAt < endUtc
                  && (filtro.SucursalId == "all" || m.SucursalId == filtro.SucursalId)
            select new
            {
                m.Id,
                m.CreatedAt,
                m.SucursalId,
                SucursalNombre = s.Nombre,
                m.ProductoId,
                ProductoNombre = p.Nombre,
                Codigo = p.Codigo ?? "",
                CodigoBarras = p.CodigoBarras ?? "",
                Unidad = p.Unidad ?? "Unidad",
                m.Cantidad,
                m.ExistenciaAnterior,
                m.ExistenciaPosterior,
                m.Referencia,
                m.Observacion,
                UsuarioResponsable = u != null ? u.Username : "Sistema"
            };

        if (tipoFiltro == "Entrada") baseQuery = baseQuery.Where(x => x.Cantidad > 0);
        else if (tipoFiltro == "Salida") baseQuery = baseQuery.Where(x => x.Cantidad < 0);

        if (term.Length > 0)
        {
            var pattern = $"%{term}%";
            baseQuery = baseQuery.Where(x =>
                EF.Functions.ILike(x.ProductoNombre, pattern) ||
                EF.Functions.ILike(x.Codigo, pattern) ||
                EF.Functions.ILike(x.CodigoBarras, pattern) ||
                EF.Functions.ILike(x.Observacion, pattern) ||
                EF.Functions.ILike(x.Referencia, pattern));
        }

        var stats = await baseQuery
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Total = g.Count(),
                Entradas = g.Sum(x => x.Cantidad > 0 ? 1 : 0)
            })
            .SingleOrDefaultAsync(ct);

        var total = stats?.Total ?? 0;
        var entradas = stats?.Entradas ?? 0;
        var salidas = total - entradas;

        if (total == 0)
            return new HistorialAjustesResultado([], 0, 1, pageSize, 0, 0, ordenarPor, direccion);

        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        if (page > totalPages) page = totalPages;

        var orderedQuery = ordenarPor switch
        {
            "producto" => (asc
                ? baseQuery.OrderBy(x => x.ProductoNombre)
                : baseQuery.OrderByDescending(x => x.ProductoNombre))
                .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            "sucursal" => (asc
                ? baseQuery.OrderBy(x => x.SucursalNombre)
                : baseQuery.OrderByDescending(x => x.SucursalNombre))
                .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            "tipo" => (asc
                ? baseQuery.OrderBy(x => x.Cantidad > 0 ? 1 : 0)
                : baseQuery.OrderByDescending(x => x.Cantidad > 0 ? 1 : 0))
                .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            "cantidad" => (asc
                ? baseQuery.OrderBy(x => x.Cantidad)
                : baseQuery.OrderByDescending(x => x.Cantidad))
                .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            "anterior" => (asc
                ? baseQuery.OrderBy(x => x.ExistenciaAnterior)
                : baseQuery.OrderByDescending(x => x.ExistenciaAnterior))
                .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            "posterior" => (asc
                ? baseQuery.OrderBy(x => x.ExistenciaPosterior)
                : baseQuery.OrderByDescending(x => x.ExistenciaPosterior))
                .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            "responsable" => (asc
                ? baseQuery.OrderBy(x => x.UsuarioResponsable)
                : baseQuery.OrderByDescending(x => x.UsuarioResponsable))
                .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            _ => asc
                ? baseQuery.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
                : baseQuery.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
        };

        var rows = await orderedQuery
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new AjusteHistorialFila(
                x.Id,
                x.CreatedAt,
                x.SucursalId,
                x.SucursalNombre,
                x.ProductoId,
                x.ProductoNombre.ToUpper(),
                x.Codigo,
                x.Unidad,
                x.Cantidad,
                x.ExistenciaAnterior,
                x.ExistenciaPosterior,
                x.Referencia,
                x.Observacion,
                x.UsuarioResponsable))
            .ToListAsync(ct);

        return new HistorialAjustesResultado(rows, total, page, pageSize, entradas, salidas, ordenarPor, direccion);
    }

    private async Task<ResultadoAjusteInventario> BuildDuplicateResultAsync(
        InventarioMovimiento prior, ActorInventario actor, CancellationToken ct)
    {
        if (actor.Rol != "superadmin" && prior.SucursalId != actor.SucursalId)
            throw new UnauthorizedAccessException("Operación no autorizada.");

        var prod = await db.Productos.AsNoTracking()
            .Where(p => p.Id == prior.ProductoId)
            .Select(p => new { p.Nombre, p.Unidad })
            .SingleOrDefaultAsync(ct);

        return new ResultadoAjusteInventario(
            prior.Id,
            true,
            (prod?.Nombre ?? "PRODUCTO").ToUpperInvariant(),
            prod?.Unidad ?? "Unidad",
            prior.Cantidad >= 0 ? "Entrada" : "Salida",
            Math.Abs(prior.Cantidad),
            prior.ExistenciaAnterior ?? 0m,
            prior.ExistenciaPosterior ?? 0m);
    }
}
