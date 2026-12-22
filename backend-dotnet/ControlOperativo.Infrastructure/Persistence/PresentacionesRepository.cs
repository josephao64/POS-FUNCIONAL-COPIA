using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class PresentacionesRepository(ControlOperativoDbContext db) : IPresentacionesRepository
{
    public async Task<IReadOnlyList<ProductoGrupoResumen>> ListarGruposAsync(string sucursalId, string consulta, CancellationToken ct)
    {
        var grupos = await db.ProductoGrupos.AsNoTracking()
            .OrderByDescending(g => g.Activo)
            .ThenBy(g => g.Orden)
            .ThenBy(g => g.Nombre)
            .ToListAsync(ct);
        if (grupos.Count == 0) return [];

        var groupIds = grupos.Select(g => g.Id).ToArray();
        var products = await db.Productos.AsNoTracking()
            .Where(p => p.GrupoId != null && groupIds.Contains(p.GrupoId))
            .OrderBy(p => p.PresentacionOrden)
            .ThenBy(p => p.Nombre)
            .ToListAsync(ct);

        var branch = string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId.Trim();
        var productIds = products.Select(p => p.Id).ToArray();
        var stocks = await LoadStocksAsync(productIds, branch, ct);
        var menuByProduct = branch == "all"
            ? new Dictionary<string, ProductoMenuSucursal>()
            : await db.ProductosMenuSucursal.AsNoTracking()
                .Where(m => m.SucursalId == branch && productIds.Contains(m.ProductoId))
                .ToDictionaryAsync(m => m.ProductoId, ct);
        var activeRecipes = productIds.Length == 0
            ? new HashSet<string>()
            : (await db.Recetas.AsNoTracking()
                .Where(r => r.ProductoId != null && productIds.Contains(r.ProductoId) && r.Activa
                    && db.RecetaIngredientes.Any(ri => ri.RecetaId == r.Id))
                .Select(r => r.ProductoId!)
                .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        var repPhotoIds = grupos
            .Where(g => !string.IsNullOrWhiteSpace(g.FotoProductoId))
            .Select(g => g.FotoProductoId!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var extraPhotos = repPhotoIds.Length == 0
            ? new Dictionary<string, DateTime?>()
            : await db.Productos.AsNoTracking()
                .Where(p => repPhotoIds.Contains(p.Id) && p.FotoActualizadaAt != null)
                .ToDictionaryAsync(p => p.Id, p => p.FotoActualizadaAt, ct);

        var byGroup = products.GroupBy(p => p.GrupoId!).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var directMapped = new Dictionary<string, PresentacionItemResumen[]>(grupos.Count, StringComparer.Ordinal);
        foreach (var g in grupos)
        {
            var members = byGroup.GetValueOrDefault(g.Id) ?? [];
            directMapped[g.Id] = members.Select(p =>
            {
                menuByProduct.TryGetValue(p.Id, out var menu);
                var price = menu?.PrecioVenta ?? p.PrecioVenta;
                var vendible = menu?.Vendible ?? p.Vendible;
                var presName = string.IsNullOrWhiteSpace(p.PresentacionNombre) ? p.Nombre : p.PresentacionNombre;
                return new PresentacionItemResumen(
                    p.Id,
                    p.Nombre,
                    presName,
                    p.PresentacionOrden,
                    p.Unidad,
                    p.Codigo ?? "",
                    p.CodigoBarras ?? "",
                    price,
                    p.CostoUnitario,
                    p.StockMinimo,
                    stocks.GetValueOrDefault(p.Id),
                    p.Activo,
                    vendible,
                    activeRecipes.Contains(p.Id),
                    p.FotoActualizadaAt);
            }).ToArray();
        }

        var groupById = grupos.ToDictionary(g => g.Id, StringComparer.Ordinal);
        var hierarchyMap = grupos.ToDictionary(g => g.Id, g => (g.Nombre, g.GrupoPadreId), StringComparer.Ordinal);
        var childrenByParent = grupos
            .Where(g => !string.IsNullOrWhiteSpace(g.GrupoPadreId) && groupById.ContainsKey(g.GrupoPadreId!))
            .GroupBy(g => g.GrupoPadreId!, StringComparer.Ordinal)
            .ToDictionary(
                grp => grp.Key,
                grp => grp.OrderBy(x => x.Orden).ThenBy(x => x.Nombre, StringComparer.OrdinalIgnoreCase).ToList(),
                StringComparer.Ordinal);

        List<PresentacionItemResumen> CollectRecursiveProducts(string gid, HashSet<string> visited)
        {
            if (!visited.Add(gid)) return [];
            var all = new List<PresentacionItemResumen>(directMapped.GetValueOrDefault(gid) ?? []);
            if (childrenByParent.TryGetValue(gid, out var kids))
            {
                foreach (var kid in kids)
                    all.AddRange(CollectRecursiveProducts(kid.Id, visited));
            }
            return all;
        }

        (string? FotoId, DateTime? FotoAt) ResolvePhoto(ProductoGrupo g, IReadOnlyList<PresentacionItemResumen> recursiveProducts)
        {
            if (!string.IsNullOrWhiteSpace(g.FotoProductoId) && extraPhotos.TryGetValue(g.FotoProductoId!, out var repAt) && repAt is not null)
                return (g.FotoProductoId, repAt);
            var directPhoto = (directMapped.GetValueOrDefault(g.Id) ?? []).FirstOrDefault(m => m.FotoActualizadaAt != null);
            if (directPhoto is not null) return (directPhoto.ProductoId, directPhoto.FotoActualizadaAt);
            var descPhoto = recursiveProducts.FirstOrDefault(m => m.FotoActualizadaAt != null);
            if (descPhoto is not null) return (descPhoto.ProductoId, descPhoto.FotoActualizadaAt);
            return (g.FotoProductoId, null);
        }

        var recursiveCache = new Dictionary<string, List<PresentacionItemResumen>>(grupos.Count, StringComparer.Ordinal);
        foreach (var g in grupos)
            recursiveCache[g.Id] = CollectRecursiveProducts(g.Id, new HashSet<string>(StringComparer.Ordinal));

        var queryNorm = NormalizarBusqueda(consulta);
        var summaries = new Dictionary<string, ProductoGrupoResumen>(grupos.Count, StringComparer.Ordinal);
        foreach (var g in grupos)
        {
            var direct = directMapped[g.Id];
            var allProds = recursiveCache[g.Id];
            var kids = childrenByParent.GetValueOrDefault(g.Id) ?? [];
            var (nivel, ruta, _) = ReglasPresentaciones.CalcularJerarquiaGrupo(g.Id, hierarchyMap);
            var parentName = !string.IsNullOrWhiteSpace(g.GrupoPadreId) && groupById.TryGetValue(g.GrupoPadreId!, out var parentGrp)
                ? parentGrp.Nombre
                : null;
            var (fotoId, fotoAt) = ResolvePhoto(g, allProds);
            var prices = allProds.Where(m => m.Activo).Select(m => m.PrecioVenta).DefaultIfEmpty(0m).ToArray();

            var subResumenes = kids.Select(k =>
            {
                var kDirect = directMapped[k.Id];
                var kAll = recursiveCache[k.Id];
                var kKids = childrenByParent.GetValueOrDefault(k.Id) ?? [];
                var (kFotoId, kFotoAt) = ResolvePhoto(k, kAll);
                var kPrices = kAll.Where(m => m.Activo).Select(m => m.PrecioVenta).DefaultIfEmpty(0m).ToArray();
                return new SubgrupoResumen(
                    k.Id,
                    k.Nombre,
                    k.Categoria,
                    k.Orden,
                    k.Activo,
                    kFotoId,
                    kFotoAt,
                    kKids.Count,
                    kDirect.Length,
                    kAll.Count,
                    kPrices.Min(),
                    kPrices.Max());
            }).ToArray();

            summaries[g.Id] = new ProductoGrupoResumen(
                g.Id,
                g.Nombre,
                g.Categoria,
                g.Tipo,
                g.RequiereCocina,
                g.TiempoEstimadoMinutos,
                g.Activo,
                fotoId,
                fotoAt,
                prices.Min(),
                prices.Max(),
                direct,
                !string.IsNullOrWhiteSpace(g.GrupoPadreId) && groupById.ContainsKey(g.GrupoPadreId!) ? g.GrupoPadreId : null,
                parentName,
                g.Orden,
                nivel,
                ruta,
                allProds.Count,
                subResumenes);
        }

        // Orden determinista en árbol (raíces seguidas inmediatamente por sus hijos/nietos)
        var ordered = new List<ProductoGrupoResumen>(grupos.Count);
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        void EmitSubtree(ProductoGrupo g)
        {
            if (!emitted.Add(g.Id)) return;
            ordered.Add(summaries[g.Id]);
            if (childrenByParent.TryGetValue(g.Id, out var kids))
            {
                foreach (var kid in kids) EmitSubtree(kid);
            }
        }
        var roots = grupos
            .Where(g => string.IsNullOrWhiteSpace(g.GrupoPadreId) || !groupById.ContainsKey(g.GrupoPadreId!))
            .OrderByDescending(g => g.Activo)
            .ThenBy(g => g.Orden)
            .ThenBy(g => g.Nombre, StringComparer.OrdinalIgnoreCase);
        foreach (var r in roots) EmitSubtree(r);
        foreach (var g in grupos) EmitSubtree(g);

        if (queryNorm.Length == 0) return ordered;

        return ordered.Where(s =>
        {
            var allProds = recursiveCache[s.Id];
            return NormalizarBusqueda(s.Nombre).Contains(queryNorm, StringComparison.Ordinal)
                || NormalizarBusqueda(s.Categoria).Contains(queryNorm, StringComparison.Ordinal)
                || NormalizarBusqueda(s.RutaJerarquia).Contains(queryNorm, StringComparison.Ordinal)
                || (s.Subgrupos ?? []).Any(sub => NormalizarBusqueda(sub.Nombre).Contains(queryNorm, StringComparison.Ordinal))
                || allProds.Any(m =>
                    NormalizarBusqueda(m.NombreCompleto).Contains(queryNorm, StringComparison.Ordinal) ||
                    NormalizarBusqueda(m.PresentacionNombre).Contains(queryNorm, StringComparison.Ordinal) ||
                    NormalizarBusqueda(m.Codigo).Contains(queryNorm, StringComparison.Ordinal));
        }).ToArray();
    }

    public async Task<ProductoGrupoResumen?> ObtenerGrupoAsync(string grupoId, string sucursalId, CancellationToken ct) =>
        (await ListarGruposAsync(sucursalId, "", ct)).FirstOrDefault(g => g.Id == grupoId);

    public async Task<IReadOnlyList<ProductoSinGrupoOpcion>> ListarCandidatosUnificacionAsync(string sucursalId, string consulta, CancellationToken ct)
    {
        var branch = string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId.Trim();
        var products = await db.Productos.AsNoTracking()
            .Where(p => p.GrupoId == null && p.Tipo != "Insumo")
            .OrderByDescending(p => p.Activo)
            .ThenBy(p => p.Nombre)
            .ToListAsync(ct);
        if (products.Count == 0) return [];

        var ids = products.Select(p => p.Id).ToArray();
        var stocks = await LoadStocksAsync(ids, branch, ct);
        var queryNorm = NormalizarBusqueda(consulta);

        return products
            .Where(p => queryNorm.Length == 0
                || NormalizarBusqueda(p.Nombre).Contains(queryNorm, StringComparison.Ordinal)
                || NormalizarBusqueda(p.Categoria).Contains(queryNorm, StringComparison.Ordinal)
                || NormalizarBusqueda(p.Codigo).Contains(queryNorm, StringComparison.Ordinal))
            .Select(p => new ProductoSinGrupoOpcion(
                p.Id,
                p.Nombre,
                p.Categoria,
                p.Tipo,
                p.Unidad,
                p.Codigo ?? "",
                p.PrecioVenta,
                stocks.GetValueOrDefault(p.Id),
                p.Activo,
                p.FotoActualizadaAt))
            .ToArray();
    }

    public async Task<IReadOnlyList<ProductoSinGrupoOpcion>> ListarProductosParaAsociarAsync(
        string sucursalId,
        string? excluirGrupoId,
        string consulta,
        CancellationToken ct)
    {
        var branch = string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId.Trim();
        var products = await db.Productos.AsNoTracking()
            .Where(p => p.Tipo != "Insumo" && (excluirGrupoId == null || p.GrupoId != excluirGrupoId))
            .OrderBy(p => p.GrupoId != null)
            .ThenByDescending(p => p.Activo)
            .ThenBy(p => p.Nombre)
            .ToListAsync(ct);
        if (products.Count == 0) return [];

        var ids = products.Select(p => p.Id).ToArray();
        var stocks = await LoadStocksAsync(ids, branch, ct);
        var gruposRaw = await db.ProductoGrupos.AsNoTracking()
            .Select(g => new { g.Id, g.Nombre, g.GrupoPadreId })
            .ToListAsync(ct);
        var groupMap = gruposRaw.ToDictionary(g => g.Id, g => (g.Nombre, g.GrupoPadreId), StringComparer.Ordinal);
        var queryNorm = NormalizarBusqueda(consulta);

        return products
            .Select(p =>
            {
                string? groupPath = null;
                if (!string.IsNullOrWhiteSpace(p.GrupoId) && groupMap.ContainsKey(p.GrupoId!))
                    groupPath = ReglasPresentaciones.CalcularJerarquiaGrupo(p.GrupoId!, groupMap).Ruta;
                return new ProductoSinGrupoOpcion(
                    p.Id,
                    p.Nombre,
                    p.Categoria,
                    p.Tipo,
                    p.Unidad,
                    p.Codigo ?? "",
                    p.PrecioVenta,
                    stocks.GetValueOrDefault(p.Id),
                    p.Activo,
                    p.FotoActualizadaAt,
                    p.GrupoId,
                    groupPath);
            })
            .Where(p => queryNorm.Length == 0
                || NormalizarBusqueda(p.Nombre).Contains(queryNorm, StringComparison.Ordinal)
                || NormalizarBusqueda(p.Categoria).Contains(queryNorm, StringComparison.Ordinal)
                || NormalizarBusqueda(p.Codigo).Contains(queryNorm, StringComparison.Ordinal)
                || NormalizarBusqueda(p.GrupoNombreActual).Contains(queryNorm, StringComparison.Ordinal))
            .ToArray();
    }

    public async Task<IReadOnlyList<SugerenciaUnificacion>> SugerirUnificacionesAsync(string sucursalId, CancellationToken ct)
    {
        var candidates = await ListarCandidatosUnificacionAsync(sucursalId, "", ct);
        var active = candidates.Where(c => c.Activo).ToArray();
        if (active.Length < 2) return [];

        var groups = new Dictionary<string, List<(ProductoSinGrupoOpcion Item, string BaseName, string PresName, decimal SortOrder)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in active)
        {
            if (!ReglasPresentaciones.IntentarExtraerPresentacion(item.Nombre, out var basePrefix, out var presName, out var sortOrder))
                continue;
            var key = $"{item.Tipo}|{item.Categoria.Trim().ToUpperInvariant()}|{basePrefix}";
            if (!groups.TryGetValue(key, out var list))
            {
                list = [];
                groups[key] = list;
            }
            list.Add((item, basePrefix, presName, sortOrder));
        }

        return groups.Values
            .Where(list => list.Count >= 2 && list.Select(x => x.PresName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == list.Count)
            .Select(list => new SugerenciaUnificacion(
                list[0].BaseName,
                list[0].Item.Categoria,
                list[0].Item.Tipo,
                list.OrderBy(x => x.SortOrder).ThenBy(x => x.Item.PrecioVenta).ThenBy(x => x.Item.Nombre).Select(x => x.Item).ToArray()))
            .OrderByDescending(s => s.Productos.Count)
            .ThenBy(s => s.NombreSugerido)
            .ToArray();
    }

    public async Task<string> CrearConPresentacionesAsync(
        CrearProductoConPresentacionesDatos datos,
        string uid,
        string username,
        string role,
        string? branch,
        string? ip,
        CancellationToken ct)
    {
        var nombrePrincipal = ReglasPresentaciones.ValidarNombrePrincipal(datos.Nombre);
        var tipo = ReglasPresentaciones.ValidarTipo(datos.Tipo);
        var categoria = ReglasPresentaciones.NormalizarMayusculas(datos.Categoria);
        if (datos.TiempoEstimadoMinutos is <= 0 or > 1440)
            throw new InvalidOperationException("El tiempo estimado en cocina debe estar entre 1 y 1440 minutos.");
        if (datos.Presentaciones is null || datos.Presentaciones.Count == 0)
            throw new InvalidOperationException("Agrega al menos una presentación.");

        ReglasPresentaciones.ValidarPresentacionesUnicas(datos.Presentaciones.Select(p => p.PresentacionNombre));
        if (await db.ProductoGrupos.AnyAsync(g => g.Nombre.Trim().ToLower() == nombrePrincipal.ToLower(), ct))
            throw new InvalidOperationException($"Ya existe un producto principal llamado «{nombrePrincipal}».");
        if (categoria.Length > 0 && !await db.CategoriasProducto.AnyAsync(c => c.Activa && c.Nombre.Trim().ToLower() == categoria.ToLower(), ct))
            throw new InvalidOperationException("Selecciona una categoría activa.");

        var normalizedPresentations = datos.Presentaciones.Select((p, idx) =>
        {
            var presName = ReglasPresentaciones.ValidarNombrePresentacion(p.PresentacionNombre);
            var unit = ReglasPresentaciones.ValidarUnidad(p.Unidad);
            ReglasPresentaciones.ValidarPreciosYCantidades(tipo, p.PrecioVenta, p.CostoUnitario, p.StockMinimo, p.Vendible);
            return new
            {
                Input = p,
                PresName = presName,
                FullName = ReglasPresentaciones.FormatearNombreCompleto(nombrePrincipal, presName),
                Unit = unit,
                Codigo = ReglasPresentaciones.NormalizarMayusculas(p.Codigo),
                CodigoBarras = (p.CodigoBarras ?? "").Trim(),
                Orden = p.Orden > 0 ? p.Orden : idx + 1
            };
        }).ToArray();

        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in normalizedPresentations)
        {
            if (item.Codigo.Length > 0 && !seenCodes.Add(item.Codigo))
                throw new InvalidOperationException($"El código «{item.Codigo}» está repetido entre las presentaciones.");
        }

        var requester = JsonSerializer.Serialize(new { uid, username });
        var now = DateTime.UtcNow;
        var requiereCocina = tipo != "Insumo" && (datos.RequiereCocina || datos.TiempoEstimadoMinutos is > 0);
        var tiempoMin = tipo == "Insumo" ? null : datos.TiempoEstimadoMinutos;

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var group = new ProductoGrupo
        {
            Id = Guid.NewGuid().ToString(),
            Nombre = nombrePrincipal,
            Categoria = categoria,
            Tipo = tipo,
            RequiereCocina = requiereCocina,
            TiempoEstimadoMinutos = tiempoMin,
            Activo = datos.Activo,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.ProductoGrupos.Add(group);
        await db.SaveChangesAsync(ct);

        var createdIds = new List<string>(normalizedPresentations.Length);
        foreach (var item in normalizedPresentations)
        {
            if (item.Input.ProveedorId is not null && !await db.Proveedores.AnyAsync(v => v.Id == item.Input.ProveedorId && v.Activo, ct))
                throw new InvalidOperationException("Selecciona un proveedor activo.");

            var product = new Producto
            {
                Id = Guid.NewGuid().ToString(),
                Nombre = item.FullName,
                Unidad = item.Unit,
                Categoria = categoria,
                Activo = datos.Activo && item.Input.Activo,
                Codigo = item.Codigo,
                CodigoBarras = item.CodigoBarras,
                PrecioVenta = tipo == "Insumo" ? 0m : item.Input.PrecioVenta,
                CostoUnitario = item.Input.CostoUnitario,
                StockMinimo = item.Input.StockMinimo,
                Vendible = tipo != "Insumo" && item.Input.Vendible,
                Tipo = tipo,
                ProveedorId = item.Input.ProveedorId,
                RequiereCocina = requiereCocina,
                TiempoEstimadoMinutos = tiempoMin,
                GrupoId = group.Id,
                PresentacionNombre = item.PresName,
                PresentacionOrden = item.Orden,
                CreatedByJson = requester,
                UpdatedAt = now
            };
            db.Productos.Add(product);
            await SaveProductOrThrowFriendlyAsync(ct);
            createdIds.Add(product.Id);

            if (tipo == "Transformado" && item.Input.Ingredientes is { Count: > 0 } ings)
            {
                await CreateRecipeForProductAsync(product.Id, product.Nombre, item.Input.Rendimiento, item.Input.ModoConsumo, item.Input.RecetaActiva, ings, now, ct);
            }
        }

        AddAudit(uid, username, role, branch, ip, "Crear producto con presentaciones", group.Id,
            $"Producto principal creado: {group.Nombre} ({createdIds.Count} presentaciones)",
            null,
            new { group.Nombre, group.Categoria, group.Tipo, Presentaciones = normalizedPresentations.Select(x => new { x.PresName, x.FullName, x.Input.PrecioVenta, x.Unit }) });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return group.Id;
    }

    public async Task<bool> ActualizarGrupoAsync(
        string grupoId,
        ActualizarGrupoDatos datos,
        string uid,
        string username,
        string role,
        string? branch,
        string? ip,
        CancellationToken ct)
    {
        var nombrePrincipal = ReglasPresentaciones.ValidarNombrePrincipal(datos.Nombre);
        var tipo = ReglasPresentaciones.ValidarTipo(datos.Tipo);
        var categoria = ReglasPresentaciones.NormalizarMayusculas(datos.Categoria);
        if (datos.TiempoEstimadoMinutos is <= 0 or > 1440)
            throw new InvalidOperationException("El tiempo estimado en cocina debe estar entre 1 y 1440 minutos.");
        if (categoria.Length > 0 && !await db.CategoriasProducto.AnyAsync(c => c.Activa && c.Nombre.Trim().ToLower() == categoria.ToLower(), ct))
            throw new InvalidOperationException("Selecciona una categoría activa.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var group = await db.ProductoGrupos
            .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE id={grupoId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (group is null) return false;

        if (await db.ProductoGrupos.AnyAsync(g => g.Id != grupoId && g.Nombre.Trim().ToLower() == nombrePrincipal.ToLower(), ct))
            throw new InvalidOperationException($"Ya existe otra agrupación llamada «{nombrePrincipal}».");

        string? nextParentId = group.GrupoPadreId;
        if (datos.ActualizarPadre)
        {
            nextParentId = string.IsNullOrWhiteSpace(datos.GrupoPadreId) ? null : datos.GrupoPadreId.Trim();
            var allParents = await db.ProductoGrupos.AsNoTracking()
                .Select(g => new { g.Id, g.GrupoPadreId })
                .ToDictionaryAsync(g => g.Id, g => g.GrupoPadreId, StringComparer.Ordinal, ct);
            if (nextParentId is not null && !allParents.ContainsKey(nextParentId))
                throw new InvalidOperationException("El agrupador padre seleccionado no existe.");
            ReglasPresentaciones.ValidarSinCiclosGrupo(grupoId, nextParentId, allParents);
        }

        string? resolvedPhotoId = null;
        if (!string.IsNullOrWhiteSpace(datos.FotoProductoId))
        {
            var candidatePhotoId = datos.FotoProductoId.Trim();
            if (await db.Productos.AsNoTracking().AnyAsync(p => p.Id == candidatePhotoId && p.FotoActualizadaAt != null, ct))
                resolvedPhotoId = candidatePhotoId;
        }

        var before = new { group.Nombre, group.Categoria, group.Tipo, group.Activo, group.FotoProductoId, group.GrupoPadreId, group.Orden };
        var now = DateTime.UtcNow;
        var requiereCocina = tipo != "Insumo" && (datos.RequiereCocina || datos.TiempoEstimadoMinutos is > 0);
        var tiempoMin = tipo == "Insumo" ? null : datos.TiempoEstimadoMinutos;

        // Principio de independencia: actualizar el agrupador NO altera ni concatena los nombres,
        // precios, recetas, costos, inventarios ni configuraciones individuales de sus productos.
        group.Nombre = nombrePrincipal;
        group.Categoria = categoria;
        group.Tipo = tipo;
        group.RequiereCocina = requiereCocina;
        group.TiempoEstimadoMinutos = tiempoMin;
        group.Activo = datos.Activo;
        group.FotoProductoId = resolvedPhotoId;
        if (datos.ActualizarPadre) group.GrupoPadreId = nextParentId;
        if (datos.Orden.HasValue && datos.Orden.Value >= 0) group.Orden = datos.Orden.Value;
        group.UpdatedAt = now;

        AddAudit(uid, username, role, branch, ip, "Actualizar agrupación", grupoId,
            $"Agrupación actualizada: {group.Nombre}", before,
            new { group.Nombre, group.Categoria, group.Tipo, group.Activo, group.FotoProductoId, group.GrupoPadreId, group.Orden });

        await SaveProductOrThrowFriendlyAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<string> AgregarPresentacionAsync(
        string grupoId,
        NuevaPresentacionEntrada entrada,
        string? copiarRecetaDeProductoId,
        string uid,
        string username,
        string role,
        string? branch,
        string? ip,
        CancellationToken ct)
    {
        var presName = ReglasPresentaciones.ValidarNombrePresentacion(entrada.PresentacionNombre);
        var unit = ReglasPresentaciones.ValidarUnidad(entrada.Unidad);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var group = await db.ProductoGrupos
            .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE id={grupoId} FOR UPDATE")
            .FirstOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Producto principal no encontrado.");

        ReglasPresentaciones.ValidarPreciosYCantidades(group.Tipo, entrada.PrecioVenta, entrada.CostoUnitario, entrada.StockMinimo, entrada.Vendible);
        var existingMembers = await db.Productos
            .FromSqlInterpolated($"SELECT * FROM productos WHERE grupo_id={grupoId} FOR UPDATE")
            .ToListAsync(ct);
        if (existingMembers.Any(m => string.Equals(m.PresentacionNombre.Trim(), presName, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Ya existe la presentación «{presName}» en este producto.");
        if (entrada.ProveedorId is not null && !await db.Proveedores.AnyAsync(v => v.Id == entrada.ProveedorId && v.Activo, ct))
            throw new InvalidOperationException("Selecciona un proveedor activo.");

        var maxOrden = existingMembers.Count == 0 ? 0 : existingMembers.Max(m => m.PresentacionOrden);
        var now = DateTime.UtcNow;
        var product = new Producto
        {
            Id = Guid.NewGuid().ToString(),
            Nombre = ReglasPresentaciones.FormatearNombreCompleto(group.Nombre, presName),
            Unidad = unit,
            Categoria = group.Categoria,
            Activo = group.Activo && entrada.Activo,
            Codigo = ReglasPresentaciones.NormalizarMayusculas(entrada.Codigo),
            CodigoBarras = (entrada.CodigoBarras ?? "").Trim(),
            PrecioVenta = group.Tipo == "Insumo" ? 0m : entrada.PrecioVenta,
            CostoUnitario = entrada.CostoUnitario,
            StockMinimo = entrada.StockMinimo,
            Vendible = group.Tipo != "Insumo" && entrada.Vendible,
            Tipo = group.Tipo,
            ProveedorId = entrada.ProveedorId,
            RequiereCocina = group.RequiereCocina,
            TiempoEstimadoMinutos = group.TiempoEstimadoMinutos,
            GrupoId = group.Id,
            PresentacionNombre = presName,
            PresentacionOrden = entrada.Orden > 0 ? entrada.Orden : maxOrden + 1,
            CreatedByJson = JsonSerializer.Serialize(new { uid, username }),
            UpdatedAt = now
        };
        db.Productos.Add(product);
        await SaveProductOrThrowFriendlyAsync(ct);

        if (group.Tipo == "Transformado")
        {
            if (entrada.Ingredientes is { Count: > 0 } ings)
            {
                await CreateRecipeForProductAsync(product.Id, product.Nombre, entrada.Rendimiento, entrada.ModoConsumo, entrada.RecetaActiva, ings, now, ct);
            }
            else if (!string.IsNullOrWhiteSpace(copiarRecetaDeProductoId) && existingMembers.Any(m => m.Id == copiarRecetaDeProductoId))
            {
                var sourceRecipe = await db.Recetas.AsNoTracking().FirstOrDefaultAsync(r => r.ProductoId == copiarRecetaDeProductoId, ct);
                if (sourceRecipe is not null)
                {
                    var sourceIngs = await db.RecetaIngredientes.AsNoTracking()
                        .Where(ri => ri.RecetaId == sourceRecipe.Id)
                        .Select(ri => new IngredienteRecetaEntrada(ri.ProductoId, ri.Cantidad, ri.EsOpcional, ri.ModalidadConsumo))
                        .ToListAsync(ct);
                    if (sourceIngs.Count > 0)
                    {
                        await CreateRecipeForProductAsync(product.Id, product.Nombre, sourceRecipe.Rendimiento, sourceRecipe.ModoConsumo, false, sourceIngs, now, ct);
                    }
                }
            }
        }

        group.UpdatedAt = now;
        AddAudit(uid, username, role, branch, ip, "Agregar presentación", group.Id,
            $"Presentación agregada: {product.Nombre} (Q {product.PrecioVenta:N2})",
            null, new { product.Id, product.PresentacionNombre, product.PrecioVenta, product.Unidad });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return product.Id;
    }

    public async Task<bool> ReordenarPresentacionesAsync(
        string grupoId,
        IReadOnlyList<string> productoIdsOrdenados,
        string uid,
        string username,
        string role,
        string? branch,
        string? ip,
        CancellationToken ct)
    {
        if (productoIdsOrdenados is null || productoIdsOrdenados.Count == 0)
            throw new InvalidOperationException("Indica el orden de las presentaciones.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var group = await db.ProductoGrupos
            .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE id={grupoId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (group is null) return false;

        var members = await db.Productos
            .FromSqlInterpolated($"SELECT * FROM productos WHERE grupo_id={grupoId} FOR UPDATE")
            .ToListAsync(ct);

        var orderMap = productoIdsOrdenados
            .Select((id, idx) => (id, order: idx + 1))
            .ToDictionary(x => x.id, x => x.order, StringComparer.Ordinal);
        var fallback = orderMap.Count + 1;
        foreach (var member in members)
        {
            member.PresentacionOrden = orderMap.TryGetValue(member.Id, out var pos) ? pos : fallback++;
        }
        group.UpdatedAt = DateTime.UtcNow;
        AddAudit(uid, username, role, branch, ip, "Reordenar presentaciones", grupoId,
            $"Orden de presentaciones actualizado: {group.Nombre}", null, new { Orden = productoIdsOrdenados });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<string> UnificarExistentesAsync(
        UnificarProductosDatos datos,
        string uid,
        string username,
        string role,
        string? branch,
        string? ip,
        CancellationToken ct)
    {
        var nombrePrincipal = ReglasPresentaciones.ValidarNombrePrincipal(datos.NombrePrincipal);
        var tipo = string.IsNullOrWhiteSpace(datos.Tipo) ? "NoTransformado" : ReglasPresentaciones.ValidarTipo(datos.Tipo);
        if (tipo == "Insumo")
            throw new InvalidOperationException("Solo se pueden agrupar productos directos, preparados o agrupaciones comerciales.");
        var categoria = ReglasPresentaciones.NormalizarMayusculas(datos.Categoria);
        if (datos.TiempoEstimadoMinutos is <= 0 or > 1440)
            throw new InvalidOperationException("El tiempo estimado en cocina debe estar entre 1 y 1440 minutos.");

        var prodEntries = datos.Presentaciones ?? [];
        var subEntries = datos.Subgrupos ?? [];
        if (subEntries.Count == 0 && prodEntries.Count < 2)
            throw new InvalidOperationException("Selecciona al menos 2 productos o 1 agrupación existente para crear el agrupador.");
        if (prodEntries.Select(p => p.ProductoId).Distinct(StringComparer.Ordinal).Count() != prodEntries.Count)
            throw new InvalidOperationException("Hay productos repetidos en la selección.");
        if (subEntries.Select(s => s.GrupoId).Distinct(StringComparer.Ordinal).Count() != subEntries.Count)
            throw new InvalidOperationException("Hay agrupaciones repetidas en la selección.");

        ReglasPresentaciones.ValidarPresentacionesUnicasOpcionales(prodEntries.Select(p => p.PresentacionNombre));
        if (await db.ProductoGrupos.AnyAsync(g => g.Nombre.Trim().ToLower() == nombrePrincipal.ToLower(), ct))
            throw new InvalidOperationException($"Ya existe una agrupación llamada «{nombrePrincipal}».");
        if (categoria.Length > 0 && !await db.CategoriasProducto.AnyAsync(c => c.Activa && c.Nombre.Trim().ToLower() == categoria.ToLower(), ct))
            throw new InvalidOperationException("Selecciona una categoría activa.");

        var prodIds = prodEntries.Select(p => p.ProductoId).ToArray();
        var subIds = subEntries.Select(s => s.GrupoId).ToArray();
        var parentId = string.IsNullOrWhiteSpace(datos.GrupoPadreId) ? null : datos.GrupoPadreId.Trim();

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var allParents = await db.ProductoGrupos.AsNoTracking()
            .Select(g => new { g.Id, g.GrupoPadreId })
            .ToDictionaryAsync(g => g.Id, g => g.GrupoPadreId, StringComparer.Ordinal, ct);

        if (parentId is not null && !allParents.ContainsKey(parentId))
            throw new InvalidOperationException("El agrupador padre seleccionado no existe.");

        var products = prodIds.Length == 0
            ? new List<Producto>()
            : await db.Productos
                .FromSqlInterpolated($"SELECT * FROM productos WHERE id = ANY({prodIds}) FOR UPDATE")
                .ToListAsync(ct);
        if (products.Count != prodIds.Length)
            throw new InvalidOperationException("Uno o más productos seleccionados ya no existen.");
        if (products.Any(p => p.Tipo == "Insumo"))
            throw new InvalidOperationException("Los insumos no se pueden agrupar como productos de venta.");

        var childGroups = subIds.Length == 0
            ? new List<ProductoGrupo>()
            : await db.ProductoGrupos
                .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE id = ANY({subIds}) FOR UPDATE")
                .ToListAsync(ct);
        if (childGroups.Count != subIds.Length)
            throw new InvalidOperationException("Una o más agrupaciones seleccionadas ya no existen.");

        var newGroupId = Guid.NewGuid().ToString();
        allParents[newGroupId] = parentId;
        foreach (var child in childGroups)
        {
            ReglasPresentaciones.ValidarSinCiclosGrupo(child.Id, newGroupId, allParents);
            allParents[child.Id] = newGroupId;
        }

        var now = DateTime.UtcNow;
        var requiereCocina = datos.RequiereCocina || datos.TiempoEstimadoMinutos is > 0;
        string? fotoProductoId = null;
        if (!string.IsNullOrWhiteSpace(datos.FotoProductoId))
        {
            var candidate = datos.FotoProductoId.Trim();
            if (await db.Productos.AsNoTracking().AnyAsync(p => p.Id == candidate && p.FotoActualizadaAt != null, ct))
                fotoProductoId = candidate;
        }
        fotoProductoId ??= products.FirstOrDefault(p => p.FotoActualizadaAt != null)?.Id
            ?? childGroups.FirstOrDefault(g => !string.IsNullOrWhiteSpace(g.FotoProductoId))?.FotoProductoId;

        var inferredTipo = products.Count > 0
            ? (products.All(p => p.Tipo == "Transformado") ? "Transformado" : "NoTransformado")
            : (childGroups.Count > 0 && childGroups.All(g => g.Tipo == "Transformado") ? "Transformado" : tipo);
        var isActive = products.Any(p => p.Activo) || childGroups.Any(g => g.Activo) || (products.Count == 0 && childGroups.Count == 0);

        var group = new ProductoGrupo
        {
            Id = newGroupId,
            Nombre = nombrePrincipal,
            Categoria = categoria,
            Tipo = inferredTipo,
            RequiereCocina = requiereCocina,
            TiempoEstimadoMinutos = datos.TiempoEstimadoMinutos,
            Activo = isActive,
            FotoProductoId = fotoProductoId,
            GrupoPadreId = parentId,
            Orden = datos.Orden >= 0 ? datos.Orden : 0,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.ProductoGrupos.Add(group);
        await db.SaveChangesAsync(ct);

        // Principio de independencia: NO se concatenan ni alteran nombres originales,
        // precios, recetas, inventarios, fotos ni costos de los productos o subagrupaciones.
        var byProdId = products.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var auditProducts = new List<object>(prodEntries.Count);
        for (var i = 0; i < prodEntries.Count; i++)
        {
            var entry = prodEntries[i];
            var product = byProdId[entry.ProductoId];
            var presName = ReglasPresentaciones.ValidarNombrePresentacionOpcional(entry.PresentacionNombre);
            var prevGroupId = product.GrupoId;
            product.GrupoId = group.Id;
            product.PresentacionNombre = presName;
            product.PresentacionOrden = entry.Orden > 0 ? entry.Orden : i + 1;
            product.UpdatedAt = now;
            auditProducts.Add(new { product.Id, product.Nombre, GrupoAnterior = prevGroupId, Presentacion = presName });
        }

        var bySubId = childGroups.ToDictionary(g => g.Id, StringComparer.Ordinal);
        var auditSubgroups = new List<object>(subEntries.Count);
        for (var i = 0; i < subEntries.Count; i++)
        {
            var entry = subEntries[i];
            var child = bySubId[entry.GrupoId];
            var prevParent = child.GrupoPadreId;
            child.GrupoPadreId = group.Id;
            child.Orden = entry.Orden > 0 ? entry.Orden : i + 1;
            child.UpdatedAt = now;
            auditSubgroups.Add(new { child.Id, child.Nombre, PadreAnterior = prevParent, child.Orden });
        }

        AddAudit(uid, username, role, branch, ip, "Crear agrupación jerárquica", group.Id,
            $"Agrupador creado: {group.Nombre} ({childGroups.Count} subagrupación(es), {products.Count} producto(s))",
            null, new { group.Nombre, group.Categoria, group.GrupoPadreId, Subgrupos = auditSubgroups, Productos = auditProducts });

        await SaveProductOrThrowFriendlyAsync(ct);
        await tx.CommitAsync(ct);
        return group.Id;
    }

    public async Task<bool> DesvincularPresentacionAsync(
        string grupoId,
        string productoId,
        string uid,
        string username,
        string role,
        string? branch,
        string? ip,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var group = await db.ProductoGrupos
            .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE id={grupoId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (group is null) return false;

        var members = await db.Productos
            .FromSqlInterpolated($"SELECT * FROM productos WHERE grupo_id={grupoId} FOR UPDATE")
            .ToListAsync(ct);
        var target = members.FirstOrDefault(m => m.Id == productoId);
        if (target is null) return false;

        var hasChildGroups = await db.ProductoGrupos.AnyAsync(g => g.GrupoPadreId == grupoId, ct);

        var before = new { target.Id, target.Nombre, target.PresentacionNombre, target.GrupoId };
        target.GrupoId = null;
        target.PresentacionNombre = "";
        target.PresentacionOrden = -1;
        target.UpdatedAt = DateTime.UtcNow;

        var remaining = members.Where(m => m.Id != productoId).ToList();
        var deleteEmptyGroup = remaining.Count == 0 && !hasChildGroups;
        if (deleteEmptyGroup)
        {
            group.FotoProductoId = null;
            await db.SaveChangesAsync(ct);
            db.ProductoGrupos.Remove(group);
        }
        else
        {
            if (group.FotoProductoId == productoId)
                group.FotoProductoId = remaining.FirstOrDefault(m => m.FotoActualizadaAt != null)?.Id;
            group.UpdatedAt = DateTime.UtcNow;
        }

        AddAudit(uid, username, role, branch, ip, "Desvincular presentación", grupoId,
            $"Producto desagrupado: {target.Nombre}", before, new { GrupoEliminado = deleteEmptyGroup });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> MoverGrupoAsync(
        string grupoId,
        string? nuevoGrupoPadreId,
        int? orden,
        string uid,
        string username,
        string role,
        string? branch,
        string? ip,
        CancellationToken ct)
    {
        var targetParentId = string.IsNullOrWhiteSpace(nuevoGrupoPadreId) ? null : nuevoGrupoPadreId.Trim();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var group = await db.ProductoGrupos
            .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE id={grupoId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (group is null) return false;

        var allParents = await db.ProductoGrupos.AsNoTracking()
            .Select(g => new { g.Id, g.GrupoPadreId })
            .ToDictionaryAsync(g => g.Id, g => g.GrupoPadreId, StringComparer.Ordinal, ct);

        if (targetParentId is not null && !allParents.ContainsKey(targetParentId))
            throw new InvalidOperationException("El agrupador destino no existe.");

        ReglasPresentaciones.ValidarSinCiclosGrupo(grupoId, targetParentId, allParents);

        var before = new { group.Id, group.Nombre, group.GrupoPadreId, group.Orden };
        group.GrupoPadreId = targetParentId;
        if (orden.HasValue && orden.Value >= 0)
        {
            group.Orden = orden.Value;
        }
        else if (targetParentId is not null)
        {
            var maxSibling = await db.ProductoGrupos.AsNoTracking()
                .Where(g => g.GrupoPadreId == targetParentId && g.Id != grupoId)
                .Select(g => (int?)g.Orden)
                .MaxAsync(ct) ?? 0;
            group.Orden = maxSibling + 1;
        }
        group.UpdatedAt = DateTime.UtcNow;

        AddAudit(uid, username, role, branch, ip,
            targetParentId is null ? "Desagrupar subagrupación" : "Mover agrupación",
            grupoId,
            targetParentId is null
                ? $"Agrupación movida al nivel principal: {group.Nombre}"
                : $"Agrupación movida: {group.Nombre}",
            before,
            new { group.GrupoPadreId, group.Orden });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> ReordenarSubgruposAsync(
        string grupoPadreId,
        IReadOnlyList<string> subgrupoIdsOrdenados,
        string uid,
        string username,
        string role,
        string? branch,
        string? ip,
        CancellationToken ct)
    {
        if (subgrupoIdsOrdenados is null || subgrupoIdsOrdenados.Count == 0)
            throw new InvalidOperationException("Indica el orden de las subagrupaciones.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var parent = await db.ProductoGrupos
            .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE id={grupoPadreId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (parent is null) return false;

        var children = await db.ProductoGrupos
            .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE grupo_padre_id={grupoPadreId} FOR UPDATE")
            .ToListAsync(ct);

        var orderMap = subgrupoIdsOrdenados
            .Select((id, idx) => (id, order: idx + 1))
            .ToDictionary(x => x.id, x => x.order, StringComparer.Ordinal);
        var fallback = orderMap.Count + 1;
        var now = DateTime.UtcNow;
        foreach (var child in children)
        {
            child.Orden = orderMap.TryGetValue(child.Id, out var pos) ? pos : fallback++;
            child.UpdatedAt = now;
        }
        parent.UpdatedAt = now;

        AddAudit(uid, username, role, branch, ip, "Reordenar subagrupaciones", grupoPadreId,
            $"Orden de subagrupaciones actualizado en {parent.Nombre}", null, new { Orden = subgrupoIdsOrdenados });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> AsociarSubgruposAsync(
        string grupoPadreId,
        IReadOnlyList<string> subgrupoIds,
        string uid,
        string username,
        string role,
        string? branch,
        string? ip,
        CancellationToken ct)
    {
        var ids = (subgrupoIds ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0)
            throw new InvalidOperationException("Selecciona al menos una agrupación existente para asociar.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var parent = await db.ProductoGrupos
            .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE id={grupoPadreId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (parent is null) return false;

        var allParents = await db.ProductoGrupos.AsNoTracking()
            .Select(g => new { g.Id, g.GrupoPadreId })
            .ToDictionaryAsync(g => g.Id, g => g.GrupoPadreId, StringComparer.Ordinal, ct);

        var targets = await db.ProductoGrupos
            .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE id = ANY({ids}) FOR UPDATE")
            .ToListAsync(ct);
        if (targets.Count != ids.Length)
            throw new InvalidOperationException("Una o más agrupaciones seleccionadas ya no existen.");

        foreach (var child in targets)
        {
            ReglasPresentaciones.ValidarSinCiclosGrupo(child.Id, grupoPadreId, allParents);
            allParents[child.Id] = grupoPadreId;
        }

        var maxOrder = await db.ProductoGrupos.AsNoTracking()
            .Where(g => g.GrupoPadreId == grupoPadreId)
            .Select(g => (int?)g.Orden)
            .MaxAsync(ct) ?? 0;

        var now = DateTime.UtcNow;
        foreach (var child in targets)
        {
            child.GrupoPadreId = grupoPadreId;
            child.Orden = ++maxOrder;
            child.UpdatedAt = now;
        }
        parent.UpdatedAt = now;

        AddAudit(uid, username, role, branch, ip, "Asociar subagrupaciones", grupoPadreId,
            $"Se asociaron {targets.Count} subagrupación(es) a {parent.Nombre}", null,
            new { Subgrupos = targets.Select(t => new { t.Id, t.Nombre }) });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> AsociarProductosExistentesAsync(
        string grupoId,
        IReadOnlyList<UnificarPresentacionEntrada> productos,
        string uid,
        string username,
        string role,
        string? branch,
        string? ip,
        CancellationToken ct)
    {
        var entries = (productos ?? []).Where(p => !string.IsNullOrWhiteSpace(p.ProductoId)).ToArray();
        if (entries.Length == 0)
            throw new InvalidOperationException("Selecciona al menos un producto para asociar.");
        if (entries.Select(p => p.ProductoId).Distinct(StringComparer.Ordinal).Count() != entries.Length)
            throw new InvalidOperationException("Hay productos repetidos en la selección.");

        ReglasPresentaciones.ValidarPresentacionesUnicasOpcionales(entries.Select(p => p.PresentacionNombre));

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var group = await db.ProductoGrupos
            .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE id={grupoId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (group is null) return false;

        var existingMembers = await db.Productos
            .FromSqlInterpolated($"SELECT * FROM productos WHERE grupo_id={grupoId} FOR UPDATE")
            .ToListAsync(ct);

        var ids = entries.Select(p => p.ProductoId).ToArray();
        var targets = await db.Productos
            .FromSqlInterpolated($"SELECT * FROM productos WHERE id = ANY({ids}) FOR UPDATE")
            .ToListAsync(ct);
        if (targets.Count != ids.Length)
            throw new InvalidOperationException("Uno o más productos seleccionados ya no existen.");
        if (targets.Any(p => p.Tipo == "Insumo"))
            throw new InvalidOperationException("Los insumos no se pueden asociar a una agrupación de venta.");

        var usedLabels = existingMembers
            .Where(m => !ids.Contains(m.Id) && !string.IsNullOrWhiteSpace(m.PresentacionNombre))
            .Select(m => m.PresentacionNombre.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var maxOrder = existingMembers.Count == 0 ? 0 : existingMembers.Max(m => m.PresentacionOrden);
        var byId = targets.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var now = DateTime.UtcNow;

        foreach (var entry in entries)
        {
            var prod = byId[entry.ProductoId];
            var presLabel = ReglasPresentaciones.ValidarNombrePresentacionOpcional(entry.PresentacionNombre);
            if (presLabel.Length > 0 && !usedLabels.Add(presLabel))
                throw new InvalidOperationException($"Ya existe un producto con la etiqueta «{presLabel}» en esta agrupación.");

            // Conserva intacto el nombre original, precio, receta, foto, stock y costo.
            prod.GrupoId = grupoId;
            prod.PresentacionNombre = presLabel;
            prod.PresentacionOrden = entry.Orden > 0 ? entry.Orden : ++maxOrder;
            prod.UpdatedAt = now;
        }
        group.UpdatedAt = now;

        AddAudit(uid, username, role, branch, ip, "Asociar productos a agrupación", grupoId,
            $"Se asociaron {targets.Count} producto(s) a {group.Nombre}", null,
            new { Productos = targets.Select(t => new { t.Id, t.Nombre, t.PresentacionNombre }) });

        await SaveProductOrThrowFriendlyAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> MoverProductoAGrupoAsync(
        string productoId,
        string? nuevoGrupoId,
        string? presentacionNombre,
        string uid,
        string username,
        string role,
        string? branch,
        string? ip,
        CancellationToken ct)
    {
        var targetGroupId = string.IsNullOrWhiteSpace(nuevoGrupoId) ? null : nuevoGrupoId.Trim();
        var presLabel = ReglasPresentaciones.ValidarNombrePresentacionOpcional(presentacionNombre);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var product = await db.Productos
            .FromSqlInterpolated($"SELECT * FROM productos WHERE id={productoId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (product is null) return false;
        if (product.Tipo == "Insumo" && targetGroupId is not null)
            throw new InvalidOperationException("Los insumos no se pueden asignar a una agrupación comercial.");

        var before = new { product.Id, product.Nombre, product.GrupoId, product.PresentacionNombre };
        var now = DateTime.UtcNow;

        if (targetGroupId is null)
        {
            product.GrupoId = null;
            product.PresentacionNombre = "";
            product.PresentacionOrden = -1;
            product.UpdatedAt = now;
        }
        else
        {
            var destGroup = await db.ProductoGrupos
                .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE id={targetGroupId} FOR UPDATE")
                .FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("El agrupador destino no existe.");

            var destMembers = await db.Productos
                .FromSqlInterpolated($"SELECT * FROM productos WHERE grupo_id={targetGroupId} FOR UPDATE")
                .ToListAsync(ct);

            var effectivePres = presLabel.Length > 0 ? presLabel : (product.GrupoId == targetGroupId ? product.PresentacionNombre : "");
            if (!string.IsNullOrWhiteSpace(effectivePres) &&
                destMembers.Any(m => m.Id != productoId && string.Equals(m.PresentacionNombre.Trim(), effectivePres, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Ya existe un producto con la etiqueta «{effectivePres}» en «{destGroup.Nombre}».");
            }

            var maxOrder = destMembers.Count == 0 ? 0 : destMembers.Max(m => m.PresentacionOrden);
            product.GrupoId = targetGroupId;
            product.PresentacionNombre = effectivePres;
            if (before.GrupoId != targetGroupId) product.PresentacionOrden = maxOrder + 1;
            product.UpdatedAt = now;
            destGroup.UpdatedAt = now;
        }

        AddAudit(uid, username, role, branch, ip,
            targetGroupId is null ? "Desagrupar producto" : "Mover producto de agrupación",
            targetGroupId ?? productoId,
            targetGroupId is null
                ? $"Producto desagrupado: {product.Nombre}"
                : $"Producto movido: {product.Nombre}",
            before,
            new { product.GrupoId, product.PresentacionNombre });

        await SaveProductOrThrowFriendlyAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> DesagruparGrupoCompletoAsync(
        string grupoId,
        string uid,
        string username,
        string role,
        string? branch,
        string? ip,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var group = await db.ProductoGrupos
            .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE id={grupoId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (group is null) return false;

        var childGroups = await db.ProductoGrupos
            .FromSqlInterpolated($"SELECT * FROM producto_grupos WHERE grupo_padre_id={grupoId} FOR UPDATE")
            .ToListAsync(ct);
        var members = await db.Productos
            .FromSqlInterpolated($"SELECT * FROM productos WHERE grupo_id={grupoId} FOR UPDATE")
            .ToListAsync(ct);

        var now = DateTime.UtcNow;
        foreach (var child in childGroups)
        {
            child.GrupoPadreId = group.GrupoPadreId;
            child.UpdatedAt = now;
        }
        foreach (var prod in members)
        {
            prod.GrupoId = null;
            prod.PresentacionNombre = "";
            prod.PresentacionOrden = -1;
            prod.UpdatedAt = now;
        }

        group.FotoProductoId = null;
        await db.SaveChangesAsync(ct);
        db.ProductoGrupos.Remove(group);

        AddAudit(uid, username, role, branch, ip, "Desagrupar agrupación completa", grupoId,
            $"Agrupador disuelto sin pérdida de datos: {group.Nombre} ({childGroups.Count} subagrupaciones promovidas, {members.Count} productos liberados)",
            new { group.Nombre, group.GrupoPadreId, Subgrupos = childGroups.Count, Productos = members.Count },
            new { Eliminado = true, SubgruposPromovidosA = group.GrupoPadreId });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private async Task<Dictionary<string, decimal>> LoadStocksAsync(string[] productIds, string branch, CancellationToken ct)
    {
        if (productIds.Length == 0) return [];
        var query = db.ExistenciasInventario.AsNoTracking().Where(e => productIds.Contains(e.ProductoId));
        if (branch != "all") query = query.Where(e => e.SucursalId == branch);
        return await query.GroupBy(e => e.ProductoId)
            .Select(g => new { ProductoId = g.Key, Cantidad = g.Sum(e => e.Cantidad) })
            .ToDictionaryAsync(x => x.ProductoId, x => x.Cantidad, ct);
    }

    private async Task CreateRecipeForProductAsync(
        string productId,
        string productName,
        decimal rendimiento,
        string modoConsumo,
        bool activa,
        IReadOnlyList<IngredienteRecetaEntrada> ingredientes,
        DateTime now,
        CancellationToken ct)
    {
        if (rendimiento <= 0 || decimal.Round(rendimiento, 3) != rendimiento)
            throw new InvalidOperationException("El rendimiento de la receta debe ser positivo con hasta tres decimales.");
        var modo = RecetaReglas.Modo(false, modoConsumo);
        if (ingredientes.Any(x => x.Cantidad <= 0 || decimal.Round(x.Cantidad, 3) != x.Cantidad))
            throw new InvalidOperationException("Cada ingrediente requiere cantidad positiva con hasta tres decimales.");

        var ingIds = ingredientes.Select(x => x.ProductoId).ToArray();
        if (ingIds.Distinct(StringComparer.Ordinal).Count() != ingIds.Length)
            throw new InvalidOperationException("No repitas ingredientes en la misma receta.");

        var loaded = await db.Productos.AsNoTracking()
            .Where(p => ingIds.Contains(p.Id) && p.Activo)
            .Select(p => new { p.Id, p.Tipo })
            .ToListAsync(ct);
        if (loaded.Count != ingIds.Length)
            throw new InvalidOperationException("Uno o más ingredientes no existen o están inactivos.");

        var modalidadPorIng = ingredientes.ToDictionary(
            x => x.ProductoId,
            x => RecetaReglas.NormalizarModalidadIngrediente(x.ModalidadConsumo),
            StringComparer.Ordinal);

        var ingRecipes = await db.Recetas.AsNoTracking()
            .Where(r => r.ProductoId != null && ingIds.Contains(r.ProductoId))
            .Select(r => new { ProductoId = r.ProductoId!, r.EsSubreceta, r.Activa })
            .ToDictionaryAsync(r => r.ProductoId, ct);

        RecetaReglas.ValidarIngredientes(false, loaded.Select(p =>
        {
            ingRecipes.TryGetValue(p.Id, out var r);
            return new RecetaReglas.Ingrediente(
                p.Tipo,
                r is not null,
                r?.EsSubreceta ?? false,
                r?.Activa ?? false,
                modalidadPorIng.GetValueOrDefault(p.Id, RecetaReglas.ModalidadInsumo));
        }));

        var grafoRows = await (from r in db.Recetas.AsNoTracking()
                               join ri in db.RecetaIngredientes.AsNoTracking() on r.Id equals ri.RecetaId
                               where r.ProductoId != null
                               select new { ProductoId = r.ProductoId!, IngProductoId = ri.ProductoId })
            .ToListAsync(ct);
        var grafo = grafoRows
            .GroupBy(x => x.ProductoId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.IngProductoId).ToArray(), StringComparer.Ordinal);
        RecetaReglas.ValidarSinCiclos(productId, ingIds, grafo);

        var recipe = new Receta
        {
            Id = Guid.NewGuid().ToString(),
            ProductoId = productId,
            Nombre = productName,
            Rendimiento = rendimiento,
            ModoConsumo = modo,
            Activa = activa,
            EsSubreceta = false,
            Version = 1,
            PendientesJson = "[]",
            UpdatedAt = now
        };
        db.Recetas.Add(recipe);
        await db.SaveChangesAsync(ct);

        foreach (var ing in ingredientes)
        {
            db.RecetaIngredientes.Add(new RecetaIngrediente
            {
                RecetaId = recipe.Id,
                ProductoId = ing.ProductoId,
                Cantidad = ing.Cantidad,
                EsOpcional = ing.EsOpcional,
                ModalidadConsumo = RecetaReglas.NormalizarModalidadIngrediente(ing.ModalidadConsumo)
            });
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task SaveProductOrThrowFriendlyAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new InvalidOperationException("Ya existe un producto, código o presentación con ese mismo valor.");
        }
    }

    private void AddAudit(string uid, string name, string role, string? branch, string? ip, string action, string entityId, string description, object? before, object after) =>
        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = uid,
            UsuarioNombre = name,
            Rol = role,
            SucursalId = branch,
            Modulo = "Productos",
            Accion = action,
            Entidad = "ProductoGrupo",
            EntidadId = entityId,
            Descripcion = description,
            Resultado = "Exitoso",
            DatosAnteriores = before is null ? null : JsonSerializer.Serialize(before),
            DatosNuevos = JsonSerializer.Serialize(after),
            Ruta = "/productos/presentaciones",
            Ip = ip
        });

    private static string NormalizarBusqueda(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return "";
        var decomposed = texto.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }
}
