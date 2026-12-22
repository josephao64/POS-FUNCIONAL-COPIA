using System.Data;
using System.Globalization;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class BodegaCentralRepository
{
    public async Task<IReadOnlyList<ProductoBodegaFila>> ListarProductosBodegaAsync(FiltroProductosBodega filtro, CancellationToken ct)
    {
        var qNorm = (filtro.Buscar ?? "").Trim();
        var tipoNorm = (filtro.Tipo ?? "").Trim();
        var catNorm = (filtro.Categoria ?? "").Trim();
        var estNorm = (filtro.Estado ?? "activos").Trim().ToLowerInvariant();

        var allProducts = await db.Productos.AsNoTracking()
            .OrderBy(p => p.Nombre)
            .ToListAsync(ct);
        if (allProducts.Count == 0) return [];

        var bpMap = await db.ProductosBodega.AsNoTracking()
            .ToDictionaryAsync(x => x.ProductoId, StringComparer.Ordinal, ct);
        var stockMap = await db.ExistenciasBodega.AsNoTracking()
            .ToDictionaryAsync(x => x.ProductoId, x => x.Cantidad - x.CantidadEncargo, StringComparer.Ordinal, ct);
        var minMap = await db.MinimosUbicacion.AsNoTracking()
            .Where(x => x.UbicacionId == UbicacionInventario.BodegaCentralId)
            .ToDictionaryAsync(x => x.ProductoId, x => x.StockMinimo, StringComparer.Ordinal, ct);
        var provMap = await db.Proveedores.AsNoTracking()
            .ToDictionaryAsync(x => x.Id, x => x.Nombre, StringComparer.Ordinal, ct);
        var menuProdIds = (await db.ProductosMenuSucursal.AsNoTracking()
            .Where(m => m.Vendible)
            .Select(m => m.ProductoId)
            .Distinct()
            .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var presAll = await db.PresentacionesEmpaque.AsNoTracking()
            .Where(x => x.Activa)
            .OrderByDescending(x => x.EsPredeterminadaCompra)
            .ThenBy(x => x.FactorConversion)
            .ThenBy(x => x.Nombre)
            .ToListAsync(ct);
        var presByProd = presAll.GroupBy(x => x.ProductoId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<PresentacionEmpaqueFila>)g.Select(MapPresentacion).ToArray(), StringComparer.Ordinal);

        var result = new List<ProductoBodegaFila>(allProducts.Count);
        foreach (var p in allProducts)
        {
            bpMap.TryGetValue(p.Id, out var bp);
            var habilitado = ReglasBodegaCentral.EstaHabilitadoEnBodega(p.Tipo, bp?.Habilitado);

            var estadoOk = estNorm switch
            {
                "deshabilitados" => !habilitado && p.Activo,
                "inactivos" => habilitado && !p.Activo,
                "todos" => habilitado,
                _ => habilitado && p.Activo
            };
            if (!estadoOk) continue;

            if (tipoNorm.Length > 0 && !string.Equals(p.Tipo, tipoNorm, StringComparison.OrdinalIgnoreCase))
                continue;

            var catBodega = !string.IsNullOrWhiteSpace(bp?.CategoriaBodega) ? bp!.CategoriaBodega.Trim() : (p.Categoria ?? "").Trim();
            if (catNorm.Length > 0 && !string.Equals(catBodega, catNorm, StringComparison.OrdinalIgnoreCase))
                continue;

            var unitBase = !string.IsNullOrWhiteSpace(bp?.UnidadBase) ? bp!.UnidadBase.Trim() : (p.Unidad ?? "Unidad").Trim();
            var presList = presByProd.GetValueOrDefault(p.Id, []);

            if (qNorm.Length > 0)
            {
                var match = p.Nombre.Contains(qNorm, StringComparison.OrdinalIgnoreCase)
                    || (p.Codigo ?? "").Contains(qNorm, StringComparison.OrdinalIgnoreCase)
                    || (p.CodigoBarras ?? "").Contains(qNorm, StringComparison.OrdinalIgnoreCase)
                    || catBodega.Contains(qNorm, StringComparison.OrdinalIgnoreCase)
                    || presList.Any(pr => pr.Nombre.Contains(qNorm, StringComparison.OrdinalIgnoreCase)
                        || pr.CodigoBarras.Contains(qNorm, StringComparison.OrdinalIgnoreCase));
                if (!match) continue;
            }

            var provId = bp?.ProveedorId ?? p.ProveedorId;
            var provName = !string.IsNullOrWhiteSpace(provId) ? provMap.GetValueOrDefault(provId, "") : "";
            var costoBodega = bp?.CostoUnitarioBodega ?? 0m;
            var minBodega = minMap.TryGetValue(p.Id, out var mCustom) ? mCustom : p.StockMinimo;
            var compartido = p.Vendible || p.Tipo == "Transformado" || menuProdIds.Contains(p.Id);

            result.Add(new ProductoBodegaFila(
                p.Id,
                p.Nombre,
                p.Codigo ?? "",
                p.CodigoBarras ?? "",
                p.Tipo,
                catBodega,
                unitBase,
                costoBodega,
                bp?.CostoUnitarioBodega.HasValue == true,
                minBodega,
                stockMap.GetValueOrDefault(p.Id, 0m),
                provId,
                provName,
                bp?.Observaciones ?? "",
                p.Activo,
                habilitado,
                compartido,
                presList, bp?.Abastecimiento ?? "Inventario", bp?.Fraccionable ?? true, bp?.FactorMaestro ?? 1m, p.Unidad ?? ""));
        }

        return result;
    }

    public async Task<ProductoBodegaFila?> ObtenerProductoBodegaAsync(string productoId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(productoId)) return null;
        var p = await db.Productos.AsNoTracking().SingleOrDefaultAsync(x => x.Id == productoId, ct);
        if (p is null) return null;

        var bp = await db.ProductosBodega.AsNoTracking().SingleOrDefaultAsync(x => x.ProductoId == productoId, ct);
        var stock = await db.ExistenciasBodega.AsNoTracking().Where(x => x.ProductoId == productoId).Select(x => (decimal?)(x.Cantidad - x.CantidadEncargo)).SingleOrDefaultAsync(ct) ?? 0m;
        var min = await db.MinimosUbicacion.AsNoTracking()
            .Where(x => x.UbicacionId == UbicacionInventario.BodegaCentralId && x.ProductoId == productoId)
            .Select(x => (decimal?)x.StockMinimo)
            .SingleOrDefaultAsync(ct) ?? p.StockMinimo;
        var provId = bp?.ProveedorId ?? p.ProveedorId;
        var provName = string.IsNullOrWhiteSpace(provId)
            ? ""
            : await db.Proveedores.AsNoTracking().Where(x => x.Id == provId).Select(x => x.Nombre).SingleOrDefaultAsync(ct) ?? "";
        var compartido = p.Vendible || p.Tipo == "Transformado"
            || await db.ProductosMenuSucursal.AsNoTracking().AnyAsync(m => m.ProductoId == productoId && m.Vendible, ct);
        var pres = (await db.PresentacionesEmpaque.AsNoTracking()
            .Where(x => x.ProductoId == productoId && x.Activa)
            .OrderBy(x => x.FactorConversion)
            .ThenBy(x => x.Nombre)
            .ToListAsync(ct)).Select(MapPresentacion).ToArray();

        return new ProductoBodegaFila(
            p.Id,
            p.Nombre,
            p.Codigo ?? "",
            p.CodigoBarras ?? "",
            p.Tipo,
            !string.IsNullOrWhiteSpace(bp?.CategoriaBodega) ? bp!.CategoriaBodega.Trim() : (p.Categoria ?? "").Trim(),
            !string.IsNullOrWhiteSpace(bp?.UnidadBase) ? bp!.UnidadBase.Trim() : (p.Unidad ?? "Unidad").Trim(),
            bp?.CostoUnitarioBodega ?? 0m,
            bp?.CostoUnitarioBodega.HasValue == true,
            min,
            stock,
            provId,
            provName,
            bp?.Observaciones ?? "",
            p.Activo,
            ReglasBodegaCentral.EstaHabilitadoEnBodega(p.Tipo, bp?.Habilitado),
            compartido,
            pres, bp?.Abastecimiento ?? "Inventario", bp?.Fraccionable ?? true, bp?.FactorMaestro ?? 1m, p.Unidad ?? "");
    }

    public async Task<IReadOnlyList<ProductoMaestroDisponibleFila>> ListarProductosMaestroParaHabilitarAsync(string? buscar, CancellationToken ct)
    {
        var q = (buscar ?? "").Trim();
        var products = await db.Productos.AsNoTracking()
            .Where(p => p.Activo)
            .OrderBy(p => p.Nombre)
            .ToListAsync(ct);
        var bpMap = await db.ProductosBodega.AsNoTracking()
            .ToDictionaryAsync(x => x.ProductoId, x => x.Habilitado, StringComparer.Ordinal, ct);

        return products
            .Where(p => !ReglasBodegaCentral.EstaHabilitadoEnBodega(p.Tipo, bpMap.TryGetValue(p.Id, out var hab) ? hab : null))
            .Where(p => q.Length == 0
                || p.Nombre.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (p.Codigo ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                || (p.Categoria ?? "").Contains(q, StringComparison.OrdinalIgnoreCase))
            .Take(100)
            .Select(p => new ProductoMaestroDisponibleFila(
                p.Id, p.Nombre, p.Codigo ?? "", p.Tipo, p.Categoria ?? "", p.Unidad, p.CostoUnitario, p.Activo))
            .ToArray();
    }

    public Task<string> GuardarProductoBodegaAsync(GuardarProductoBodegaDatos datos, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(() => GuardarProductoBodegaTxAsync(datos, actor, ct), ct);

    private async Task<string> GuardarProductoBodegaTxAsync(GuardarProductoBodegaDatos datos, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "administrar productos de bodega central");

        var nombre = (datos.Nombre ?? "").Trim();
        if (nombre.Length is 0 or > 200)
            throw new InvalidOperationException("El nombre del producto es obligatorio (máximo 200 caracteres).");

        var tipo = (datos.Tipo ?? "Insumo").Trim();
        if (string.IsNullOrWhiteSpace(datos.ProductoId) && tipo is not ("Insumo" or "NoTransformado"))
            throw new InvalidOperationException("En Bodega Central solo se registran insumos o productos directos almacenables (sin platos preparados de restaurante).");

        var unidadBase = (datos.UnidadBase ?? "").Trim();
        if (unidadBase.Length is 0 or > 60)
            throw new InvalidOperationException("Selecciona una unidad de medida base válida.");

        var categoria = (datos.CategoriaBodega ?? "").Trim();
        if (categoria.Length > 80)
            throw new InvalidOperationException("La categoría de bodega no puede exceder 80 caracteres.");

        var codigo = (datos.Codigo ?? "").Trim().ToUpperInvariant();
        if (codigo.Length > 60)
            throw new InvalidOperationException("El código interno no puede exceder 60 caracteres.");

        var codigoBarras = (datos.CodigoBarras ?? "").Trim();
        if (codigoBarras.Length > 100)
            throw new InvalidOperationException("El código de barras no puede exceder 100 caracteres.");

        if (datos.CostoUnitarioBodega < 0m || datos.CostoUnitarioBodega > ReglasBodegaCentral.MaximoMonto)
            throw new InvalidOperationException("El costo unitario de bodega debe ser mayor o igual a cero.");
        var costoClean = decimal.Round(datos.CostoUnitarioBodega, 4, MidpointRounding.AwayFromZero);

        if (datos.StockMinimoBodega < 0m || datos.StockMinimoBodega > ReglasBodegaCentral.MaximoCantidad || decimal.Round(datos.StockMinimoBodega, 3) != datos.StockMinimoBodega)
            throw new InvalidOperationException("El stock mínimo debe ser mayor o igual a cero con hasta tres decimales.");

        var obs = (datos.Observaciones ?? "").Trim();
        if (obs.Length > 500)
            throw new InvalidOperationException("Las observaciones no pueden exceder 500 caracteres.");

        var provId = string.IsNullOrWhiteSpace(datos.ProveedorId) ? null : datos.ProveedorId.Trim();
        if (provId is not null && !await db.Proveedores.AsNoTracking().AnyAsync(p => p.Id == provId && p.Activo, ct))
            throw new InvalidOperationException("El proveedor seleccionado no existe o está inactivo.");

        var presInputs = (datos.Presentaciones ?? [])
            .Where(x => x.Activa)
            .Select(x =>
            {
                var pName = (x.Nombre ?? "").Trim();
                var pUnit = (x.UnidadEmpaque ?? "").Trim();
                if (pName.Length is 0 or > 100)
                    throw new InvalidOperationException("Cada presentación requiere un nombre válido (hasta 100 caracteres).");
                if (pUnit.Length is 0 or > 60)
                    throw new InvalidOperationException($"La presentación «{pName}» requiere una unidad de empaque.");
                if (x.FactorConversion <= 0m || x.FactorConversion > 1_000_000m || decimal.Round(x.FactorConversion, 4) != x.FactorConversion)
                    throw new InvalidOperationException($"La equivalencia de «{pName}» debe ser mayor a cero (hasta 4 decimales).");
                if (x.CostoReferencia.HasValue && (x.CostoReferencia.Value < 0m || x.CostoReferencia.Value > ReglasBodegaCentral.MaximoMonto))
                    throw new InvalidOperationException($"El costo de referencia de «{pName}» no puede ser negativo.");
                return x with
                {
                    Nombre = pName,
                    UnidadEmpaque = pUnit,
                    CodigoBarras = (x.CodigoBarras ?? "").Trim(),
                    CostoReferencia = x.CostoReferencia.HasValue ? decimal.Round(x.CostoReferencia.Value, 4, MidpointRounding.AwayFromZero) : null
                };
            }).ToArray();

        if (presInputs.Select(x => x.Nombre.ToLowerInvariant()).Distinct().Count() != presInputs.Length)
            throw new InvalidOperationException("No repitas nombres de presentación en el mismo producto.");
        if (presInputs.Count(x => x.EsPredeterminadaCompra) > 1)
            throw new InvalidOperationException("Solo una presentación puede ser predeterminada para compras.");
        if (presInputs.Count(x => x.EsPredeterminadaDespacho) > 1)
            throw new InvalidOperationException("Solo una presentación puede ser predeterminada para despachos.");

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var now = DateTime.UtcNow;

            if (categoria.Length > 0 && !await db.CategoriasBodega.AsNoTracking().AnyAsync(c => c.Nombre.Trim().ToLower() == categoria.ToLower(), ct))
            {
                db.CategoriasBodega.Add(new InventarioBodegaCategoria
                {
                    Id = $"bcat-{Guid.NewGuid():N}"[..17],
                    Nombre = categoria,
                    Activa = true,
                    Orden = 100,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }

            Producto product;
            var isNew = string.IsNullOrWhiteSpace(datos.ProductoId);
            if (isNew)
            {
                if (await db.Productos.AsNoTracking().AnyAsync(p => p.Nombre.Trim().ToLower() == nombre.ToLower(), ct))
                    throw new InvalidOperationException($"Ya existe un producto llamado «{nombre}» en el catálogo maestro. Puedes habilitarlo en Bodega sin duplicarlo.");
                if (codigo.Length > 0 && await db.Productos.AsNoTracking().AnyAsync(p => (p.Codigo ?? "").Trim().ToUpper() == codigo, ct))
                    throw new InvalidOperationException($"El código interno «{codigo}» ya está asignado a otro producto.");
                if (codigoBarras.Length > 0 && await db.Productos.AsNoTracking().AnyAsync(p => (p.CodigoBarras ?? "").Trim() == codigoBarras, ct))
                    throw new InvalidOperationException($"El código de barras «{codigoBarras}» ya está asignado a otro producto.");

                product = new Producto
                {
                    Id = Guid.NewGuid().ToString(),
                    Nombre = nombre,
                    Tipo = tipo,
                    Categoria = categoria,
                    Unidad = unidadBase,
                    Codigo = codigo,
                    CodigoBarras = codigoBarras,
                    PrecioVenta = 0m,
                    CostoUnitario = costoClean,
                    StockMinimo = datos.StockMinimoBodega,
                    ProveedorId = provId,
                    Vendible = false,
                    RequiereCocina = false,
                    ImpresoraComanda = "",
                    ImpresoraComandaModo = "",
                    Activo = datos.Activo,
                    UpdatedAt = now,
                    CreatedByJson = JsonSerializer.Serialize(new { uid = actor.Uid, username = actor.Nombre, origen = "bodega-central" })
                };
                db.Productos.Add(product);
                await db.SaveChangesAsync(ct);
            }
            else
            {
                product = await db.Productos
                    .FromSqlInterpolated($"SELECT * FROM productos WHERE id={datos.ProductoId!.Trim()} FOR UPDATE")
                    .SingleOrDefaultAsync(ct)
                    ?? throw new KeyNotFoundException("Producto no encontrado.");

                if (await db.Productos.AsNoTracking().AnyAsync(p => p.Id != product.Id && p.Nombre.Trim().ToLower() == nombre.ToLower(), ct))
                    throw new InvalidOperationException($"Ya existe otro producto llamado «{nombre}» en el catálogo maestro.");
                if (codigo.Length > 0 && await db.Productos.AsNoTracking().AnyAsync(p => p.Id != product.Id && (p.Codigo ?? "").Trim().ToUpper() == codigo, ct))
                    throw new InvalidOperationException($"El código interno «{codigo}» ya está asignado a otro producto.");
                if (codigoBarras.Length > 0 && await db.Productos.AsNoTracking().AnyAsync(p => p.Id != product.Id && (p.CodigoBarras ?? "").Trim() == codigoBarras, ct))
                    throw new InvalidOperationException($"El código de barras «{codigoBarras}» ya está asignado a otro producto.");

                if (product.Tipo == "Transformado")
                    throw new InvalidOperationException("Los platos preparados no se habilitan en bodega.");
            }

            var bp = await db.ProductosBodega.SingleOrDefaultAsync(x => x.ProductoId == product.Id, ct);
            if (datos.Abastecimiento is not ("Inventario" or "Encargo" or "Ambas")
                || datos.FactorMaestro is <= 0m or > 1000000m || decimal.Round(datos.FactorMaestro, 6) != datos.FactorMaestro
                || (string.Equals(product.Unidad.Trim(), unidadBase, StringComparison.OrdinalIgnoreCase) && datos.FactorMaestro != 1m))
                throw new InvalidOperationException("Revisa modalidad y equivalencia. Si la unidad coincide con el maestro, el factor debe ser 1.");
            if (!datos.Fraccionable && presInputs.Any(x => !x.ContenidoVariable && x.FactorConversion % 1m != 0m))
                throw new InvalidOperationException("Los empaques fijos deben contener unidades enteras.");
            var cambiaUnidad = !string.Equals(bp?.UnidadBase ?? product.Unidad, unidadBase, StringComparison.OrdinalIgnoreCase)
                || (bp?.FactorMaestro ?? 1m) != datos.FactorMaestro;
            if (cambiaUnidad && (await db.MovimientosBodega.AnyAsync(x => x.ProductoId == product.Id, ct)
                || await db.ExistenciasBodega.AnyAsync(x => x.ProductoId == product.Id && x.Cantidad != 0m, ct)
                || await db.TomasInventarioItems.AnyAsync(x => x.ProductoId == product.Id && x.SucursalId == UbicacionInventario.BodegaCentralId, ct)
                || await db.ItemsCompra.AnyAsync(x => x.ProductoId == product.Id && db.Compras.Any(c => c.Id == x.CompraId && c.SucursalId == UbicacionInventario.BodegaCentralId), ct)
                || await db.TrasladosInventarioItems.AnyAsync(x => x.ProductoId == product.Id && db.TrasladosInventario.Any(t => t.Id == x.TrasladoId && (t.OrigenTipo == "Bodega" || t.DestinoTipo == "Bodega")), ct)
                || await db.PedidosInventarioItems.AnyAsync(x => x.ProductoId == product.Id, ct)))
                throw new InvalidOperationException("El producto ya tiene operaciones en Central. Conserva la unidad y equivalencia históricas.");
            if (!datos.Fraccionable && await db.ExistenciasBodega.AnyAsync(x => x.ProductoId == product.Id && x.Cantidad % 1m != 0m, ct))
                throw new InvalidOperationException("La existencia actual tiene fracciones.");
            if (bp is null)
            {
                db.ProductosBodega.Add(new InventarioBodegaProducto
                {
                    ProductoId = product.Id,
                    Habilitado = datos.Activo,
                    CategoriaBodega = categoria,
                    UnidadBase = unidadBase,
                    FactorMaestro = datos.FactorMaestro, Fraccionable = datos.Fraccionable, Abastecimiento = datos.Abastecimiento,
                    CostoUnitarioBodega = costoClean,
                    ProveedorId = provId,
                    Observaciones = obs,
                    ActualizadoPor = actor.Uid,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }
            else
            {
                bp.Habilitado = datos.Activo;
                bp.CategoriaBodega = categoria;
                bp.UnidadBase = unidadBase;
                bp.FactorMaestro = datos.FactorMaestro;
                bp.Fraccionable = datos.Fraccionable;
                bp.Abastecimiento = datos.Abastecimiento;
                bp.CostoUnitarioBodega = costoClean;
                bp.ProveedorId = provId;
                bp.Observaciones = obs;
                bp.ActualizadoPor = actor.Uid;
                bp.UpdatedAt = now;
            }

            var minRow = await db.MinimosUbicacion.SingleOrDefaultAsync(
                x => x.UbicacionId == UbicacionInventario.BodegaCentralId && x.ProductoId == product.Id, ct);
            if (minRow is null)
            {
                db.MinimosUbicacion.Add(new InventarioMinimoUbicacion
                {
                    UbicacionId = UbicacionInventario.BodegaCentralId,
                    ProductoId = product.Id,
                    StockMinimo = datos.StockMinimoBodega,
                    ActorUid = actor.Uid,
                    UpdatedAt = now
                });
            }
            else
            {
                minRow.StockMinimo = datos.StockMinimoBodega;
                minRow.ActorUid = actor.Uid;
                minRow.UpdatedAt = now;
            }

            // Sincronizar presentaciones / empaques del producto sin borrado físico
            var existingPres = await db.PresentacionesEmpaque.Where(x => x.ProductoId == product.Id).ToListAsync(ct);
            var existingMap = existingPres.ToDictionary(x => x.Id);
            var keptIds = new HashSet<long>();
            foreach (var pi in presInputs)
            {
                if (pi.Id.HasValue && existingMap.TryGetValue(pi.Id.Value, out var row))
                {
                    keptIds.Add(row.Id);
                    row.Nombre = pi.Nombre;
                    row.UnidadEmpaque = pi.UnidadEmpaque;
                    row.FactorConversion = pi.FactorConversion;
                    row.ContenidoVariable = pi.ContenidoVariable;
                    row.CodigoBarras = pi.CodigoBarras ?? "";
                    row.CostoReferencia = pi.CostoReferencia;
                    row.EsCompra = pi.EsCompra;
                    row.EsDespacho = pi.EsDespacho;
                    row.EsPredeterminadaCompra = pi.EsPredeterminadaCompra && pi.EsCompra;
                    row.EsPredeterminadaDespacho = pi.EsPredeterminadaDespacho && pi.EsDespacho;
                    row.Activa = true;
                    row.UpdatedAt = now;
                }
                else
                {
                    db.PresentacionesEmpaque.Add(new InventarioProductoPresentacion
                    {
                        ProductoId = product.Id,
                        Nombre = pi.Nombre,
                        UnidadEmpaque = pi.UnidadEmpaque,
                        FactorConversion = pi.FactorConversion, ContenidoVariable = pi.ContenidoVariable,
                        CodigoBarras = pi.CodigoBarras ?? "",
                        CostoReferencia = pi.CostoReferencia,
                        EsCompra = pi.EsCompra,
                        EsDespacho = pi.EsDespacho,
                        EsPredeterminadaCompra = pi.EsPredeterminadaCompra && pi.EsCompra,
                        EsPredeterminadaDespacho = pi.EsPredeterminadaDespacho && pi.EsDespacho,
                        Activa = true,
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                }
            }
            foreach (var old in existingPres.Where(x => x.Activa && !keptIds.Contains(x.Id)))
            {
                old.Activa = false;
                old.EsPredeterminadaCompra = false;
                old.EsPredeterminadaDespacho = false;
                old.UpdatedAt = now;
            }

            AddAudit(isNew ? "Crear producto en Bodega Central" : "Editar producto en Bodega Central",
                "InventarioBodegaProducto", product.Id, actor,
                $"{(isNew ? "Producto creado" : "Producto actualizado")} en Bodega Central: {product.Nombre} (unidad base: {unidadBase}, costo: Q {costoClean:N2}, {presInputs.Length} presentación(es)).",
                new { product.Id, product.Nombre, categoria, unidadBase, datos.FactorMaestro, datos.Fraccionable, datos.Abastecimiento, costoClean, datos.StockMinimoBodega, presentaciones = presInputs.Length },
                "/inventario/traslados?tab=productos");

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return product.Id;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new InvalidOperationException("El nombre, código interno o código de barras ya pertenece a otro producto.", ex);
        }
    }

    public async Task CambiarHabilitacionProductoBodegaAsync(string productoId, bool habilitado, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "habilitar o deshabilitar productos en bodega central");
        var p = await db.Productos.AsNoTracking().SingleOrDefaultAsync(x => x.Id == productoId, ct)
            ?? throw new KeyNotFoundException("Producto no encontrado en el catálogo maestro.");

        if (habilitado && (!p.Activo || p.Tipo == "Transformado"))
            throw new InvalidOperationException("Selecciona un producto activo y adquirible.");
        var now = DateTime.UtcNow;
        var bp = await db.ProductosBodega.SingleOrDefaultAsync(x => x.ProductoId == productoId, ct);
        if (bp is null)
        {
            db.ProductosBodega.Add(new InventarioBodegaProducto
            {
                ProductoId = p.Id,
                Habilitado = habilitado,
                CategoriaBodega = (p.Categoria ?? "").Trim(),
                UnidadBase = string.IsNullOrWhiteSpace(p.Unidad) ? "Unidad" : p.Unidad.Trim(),
                CostoUnitarioBodega = null,
                ProveedorId = p.ProveedorId,
                Observaciones = "",
                ActualizadoPor = actor.Uid,
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        else
        {
            bp.Habilitado = habilitado;
            bp.ActualizadoPor = actor.Uid;
            bp.UpdatedAt = now;
        }

        AddAudit(habilitado ? "Habilitar producto en Bodega Central" : "Retirar producto de Bodega Central",
            "InventarioBodegaProducto", p.Id, actor,
            $"{(habilitado ? "Habilitado" : "Retirado del catálogo operativo")} en Bodega Central: {p.Nombre} (sin alterar configuración de restaurantes).",
            new { p.Id, p.Nombre, habilitado }, "/inventario/traslados?tab=productos");

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<UnidadBodegaFila>> ListarUnidadesBodegaAsync(bool soloActivas, CancellationToken ct)
    {
        var query = db.UnidadesBodega.AsNoTracking();
        if (soloActivas) query = query.Where(u => u.Activa);
        var list = await query.OrderBy(u => u.Orden).ThenBy(u => u.Nombre).ToListAsync(ct);
        if (list.Count == 0)
        {
            return
            [
                new("und-unidad", "Unidad", "und", false, true, 10),
                new("und-libra", "Libra", "lb", true, true, 20),
                new("und-onza", "Onza", "oz", true, true, 30),
                new("und-kilogramo", "Kilogramo", "kg", true, true, 40),
                new("und-gramo", "Gramo", "g", true, true, 50),
                new("und-litro", "Litro", "L", true, true, 60),
                new("und-mililitro", "Mililitro", "ml", true, true, 70),
                new("und-galon", "Galón", "gal", true, true, 80),
                new("und-caja", "Caja", "cja", true, true, 90),
                new("und-fardo", "Fardo", "fdo", true, true, 100),
                new("und-paquete", "Paquete", "paq", true, true, 110),
                new("und-bolsa", "Bolsa", "bls", true, true, 120),
                new("und-bote", "Bote", "bte", true, true, 130),
                new("und-botella", "Botella", "bot", false, true, 140),
                new("und-lata", "Lata", "lta", false, true, 150),
                new("und-docena", "Docena", "doc", true, true, 160),
                new("und-bandeja", "Bandeja", "bdj", true, true, 170),
                new("und-rollo", "Rollo", "rll", true, true, 180)
            ];
        }
        return list.Select(u => new UnidadBodegaFila(u.Id, u.Nombre, u.Abreviatura, u.PermiteDecimales, u.Activa, u.Orden)).ToArray();
    }

    public async Task<string> GuardarUnidadBodegaAsync(GuardarUnidadBodegaDatos datos, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "administrar unidades de medida de bodega");
        var nombre = (datos.Nombre ?? "").Trim();
        if (nombre.Length is 0 or > 60)
            throw new InvalidOperationException("Escribe un nombre de unidad válido (hasta 60 caracteres).");
        var abrev = (datos.Abreviatura ?? "").Trim();
        if (abrev.Length > 20)
            throw new InvalidOperationException("La abreviatura no puede exceder 20 caracteres.");

        var now = DateTime.UtcNow;
        var id = string.IsNullOrWhiteSpace(datos.Id) ? null : datos.Id.Trim();
        var dup = await db.UnidadesBodega.AsNoTracking()
            .AnyAsync(u => u.Nombre.Trim().ToLower() == nombre.ToLower() && (id == null || u.Id != id), ct);
        if (dup) throw new InvalidOperationException($"Ya existe la unidad «{nombre}».");

        if (id is null)
        {
            id = $"und-{Guid.NewGuid():N}"[..16];
            db.UnidadesBodega.Add(new InventarioBodegaUnidad
            {
                Id = id,
                Nombre = nombre,
                Abreviatura = abrev,
                PermiteDecimales = datos.PermiteDecimales,
                Activa = datos.Activa,
                Orden = Math.Clamp(datos.Orden, 0, 9999),
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        else
        {
            var row = await db.UnidadesBodega.SingleOrDefaultAsync(u => u.Id == id, ct)
                ?? throw new KeyNotFoundException("Unidad de medida no encontrada.");
            row.Nombre = nombre;
            row.Abreviatura = abrev;
            row.PermiteDecimales = datos.PermiteDecimales;
            row.Activa = datos.Activa;
            row.Orden = Math.Clamp(datos.Orden, 0, 9999);
            row.UpdatedAt = now;
        }

        AddAudit("Guardar unidad de medida en Bodega Central", "InventarioBodegaUnidad", id, actor,
            $"Unidad «{nombre}» ({(datos.Activa ? "activa" : "inactiva")}).",
            new { id, nombre, abrev, datos.PermiteDecimales, datos.Activa }, "/inventario/traslados?tab=productos");
        await db.SaveChangesAsync(ct);
        return id;
    }

    public async Task<IReadOnlyList<CategoriaBodegaFila>> ListarCategoriasBodegaAsync(bool soloActivas, CancellationToken ct)
    {
        var query = db.CategoriasBodega.AsNoTracking();
        if (soloActivas) query = query.Where(c => c.Activa);
        var cats = await query.OrderBy(c => c.Orden).ThenBy(c => c.Nombre).ToListAsync(ct);
        var counts = await db.ProductosBodega.AsNoTracking()
            .Where(bp => bp.Habilitado && bp.CategoriaBodega != "")
            .GroupBy(bp => bp.CategoriaBodega.Trim().ToLower())
            .Select(g => new { Key = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        return cats.Select(c => new CategoriaBodegaFila(
            c.Id, c.Nombre, c.Activa, c.Orden, counts.GetValueOrDefault(c.Nombre.Trim().ToLowerInvariant(), 0))).ToArray();
    }

    public async Task<string> GuardarCategoriaBodegaAsync(GuardarCategoriaBodegaDatos datos, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirBodegaOSuperadmin(actor, "administrar categorías de bodega");
        var nombre = (datos.Nombre ?? "").Trim();
        if (nombre.Length is 0 or > 80)
            throw new InvalidOperationException("Escribe un nombre de categoría válido (hasta 80 caracteres).");

        var now = DateTime.UtcNow;
        var id = string.IsNullOrWhiteSpace(datos.Id) ? null : datos.Id.Trim();
        var dup = await db.CategoriasBodega.AsNoTracking()
            .AnyAsync(c => c.Nombre.Trim().ToLower() == nombre.ToLower() && (id == null || c.Id != id), ct);
        if (dup) throw new InvalidOperationException($"Ya existe la categoría «{nombre}» en Bodega Central.");

        if (id is null)
        {
            id = $"bcat-{Guid.NewGuid():N}"[..17];
            db.CategoriasBodega.Add(new InventarioBodegaCategoria
            {
                Id = id,
                Nombre = nombre,
                Activa = datos.Activa,
                Orden = Math.Clamp(datos.Orden, 0, 9999),
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        else
        {
            var row = await db.CategoriasBodega.SingleOrDefaultAsync(c => c.Id == id, ct)
                ?? throw new KeyNotFoundException("Categoría de bodega no encontrada.");
            var oldName = row.Nombre;
            row.Nombre = nombre;
            row.Activa = datos.Activa;
            row.Orden = Math.Clamp(datos.Orden, 0, 9999);
            row.UpdatedAt = now;
            if (!string.Equals(oldName, nombre, StringComparison.Ordinal))
            {
                var linked = await db.ProductosBodega.Where(bp => bp.CategoriaBodega.ToLower() == oldName.Trim().ToLower()).ToListAsync(ct);
                foreach (var item in linked)
                {
                    item.CategoriaBodega = nombre;
                    item.UpdatedAt = now;
                }
            }
        }

        AddAudit("Guardar categoría de Bodega Central", "InventarioBodegaCategoria", id, actor,
            $"Categoría de bodega «{nombre}» ({(datos.Activa ? "activa" : "inactiva")}).",
            new { id, nombre, datos.Activa }, "/inventario/traslados?tab=productos");
        await db.SaveChangesAsync(ct);
        return id;
    }

    public async Task<IReadOnlyList<PresentacionEmpaqueFila>> ListarPresentacionesEmpaqueAsync(string? productoId, bool soloActivas, CancellationToken ct)
    {
        var q = db.PresentacionesEmpaque.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(productoId)) q = q.Where(x => x.ProductoId == productoId);
        if (soloActivas) q = q.Where(x => x.Activa);
        var list = await q.OrderBy(x => x.ProductoId).ThenBy(x => x.FactorConversion).ThenBy(x => x.Nombre).ToListAsync(ct);
        return list.Select(MapPresentacion).ToArray();
    }

    public Task<string> RegistrarSalidaJustificadaAsync(RegistrarSalidaJustificadaDatos datos, ActorInventario actor, CancellationToken ct)
    {
        var subtipo = ReglasBodegaCentral.NormalizarSubtipoSalida(datos.SubtipoSalida);
        if (datos.Cantidad <= 0m || datos.Cantidad > ReglasBodegaCentral.MaximoCantidad || decimal.Round(datos.Cantidad, 3) != datos.Cantidad)
            throw new InvalidOperationException("La cantidad de salida debe ser mayor a cero con hasta tres decimales.");
        return RegistrarAjusteBodegaAsync(new RegistrarAjusteBodegaDatos(
            datos.OperacionId,
            datos.ProductoId,
            -datos.Cantidad,
            datos.Motivo,
            CodigoLote: null,
            FechaVencimiento: null,
            LoteId: datos.LoteId,
            PresentacionId: datos.PresentacionId,
            SubtipoSalida: subtipo), actor, ct);
    }

    private static PresentacionEmpaqueFila MapPresentacion(InventarioProductoPresentacion x) =>
        new(x.Id, x.ProductoId, x.Nombre, x.UnidadEmpaque, x.FactorConversion, x.CodigoBarras, x.CostoReferencia,
            x.EsCompra, x.EsDespacho, x.EsPredeterminadaCompra, x.EsPredeterminadaDespacho, x.Activa, x.ContenidoVariable);

    private async Task<(decimal QtyBase, string PresNombre, decimal? QtyPres, decimal? Factor)> ResolverEmpaqueAsync(
        string productoId, decimal cantidadEntrada, long? presentacionId, bool paraDespacho, CancellationToken ct, string? contenidoReal = null)
    {
        var configuracion = await db.ProductosBodega.AsNoTracking().SingleOrDefaultAsync(x => x.ProductoId == productoId && x.Habilitado, ct);
        if (configuracion is null)
            throw new InvalidOperationException("El producto no está habilitado en Bodega Central.");
        if (!presentacionId.HasValue && !string.IsNullOrWhiteSpace(contenidoReal))
            throw new InvalidOperationException("Selecciona un empaque variable.");
        if (!presentacionId.HasValue && !configuracion.Fraccionable && cantidadEntrada % 1m != 0m)
            throw new InvalidOperationException("El producto solo admite cantidades enteras.");
        if (!presentacionId.HasValue)
            return (cantidadEntrada, "", null, null);
        var pres = await db.PresentacionesEmpaque.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == presentacionId.Value && x.ProductoId == productoId && x.Activa, ct)
            ?? throw new InvalidOperationException("La presentación de empaque seleccionada no existe o no está activa para este producto.");
        if (pres.ContenidoVariable && paraDespacho)
            throw new InvalidOperationException("Despacha el contenido real en unidades base.");
        if (!pres.ContenidoVariable && !string.IsNullOrWhiteSpace(contenidoReal))
            throw new InvalidOperationException("Solo los empaques variables admiten contenido real.");
        if (paraDespacho && !pres.EsDespacho)
            throw new InvalidOperationException($"La presentación «{pres.Nombre}» no está habilitada para despachos.");
        if (cantidadEntrada != decimal.Truncate(cantidadEntrada))
            throw new InvalidOperationException($"La presentación «{pres.Nombre}» solo admite cantidades enteras.");
        var baseQty = pres.ContenidoVariable
            ? ReglasBodegaCentral.ContenidoReal(contenidoReal ?? "", cantidadEntrada)
            : ReglasBodegaCentral.ConvertirAUnidadBase(cantidadEntrada, pres.FactorConversion);
        if (!configuracion.Fraccionable && baseQty % 1 != 0)
            throw new InvalidOperationException("El producto se controla en unidades enteras.");
        return (baseQty, pres.Nombre, cantidadEntrada, pres.FactorConversion);
    }
}
