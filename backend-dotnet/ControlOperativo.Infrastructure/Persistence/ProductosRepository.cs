using System.Globalization;
using System.Text;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class ProductosRepository(ControlOperativoDbContext db) : IProductosRepository
{
    public async Task<IReadOnlyList<ProductoCompraOpcion>> ListarComprablesAsync(CancellationToken ct) =>
        await db.ProductosAdquiribles().AsNoTracking().OrderBy(p => p.Nombre.ToLower())
            .Select(p => new ProductoCompraOpcion(p.Id, p.Nombre ?? "", p.Unidad ?? "Unidad",
                (decimal?)p.CostoUnitario ?? 0m, p.PresentacionNombre ?? "")).ToListAsync(ct);

    public Task<IReadOnlyList<ProductoResumen>> ListarAsync(string branch, string query, bool includeInactive, CancellationToken ct) =>
        ListarProductosAsync(branch, query, includeInactive, null, ct);

    private async Task<IReadOnlyList<ProductoResumen>> ListarProductosAsync(string branch, string query, bool includeInactive, string[]? ids, CancellationToken ct)
    {
        var search = query.Trim().ToLower();
        var productos = await db.Productos.AsNoTracking()
            .Where(p => (ids == null || ids.Contains(p.Id)) && (includeInactive || p.Activo) && (search == "" || p.Nombre.ToLower().Contains(search) ||
                (p.CodigoBarras ?? "").ToLower().Contains(search) || (p.Codigo ?? "").ToLower().Contains(search)))
            .OrderBy(p => p.Nombre.ToLower())
            .Select(p => new
            {
                p.Id,
                Nombre = p.Nombre ?? "",
                Unidad = p.Unidad ?? "Unidad",
                Categoria = p.Categoria ?? "",
                Activo = (bool?)p.Activo ?? false,
                Codigo = p.Codigo ?? "",
                CodigoBarras = p.CodigoBarras ?? "",
                PrecioVenta = (decimal?)p.PrecioVenta ?? 0m,
                CostoUnitario = (decimal?)p.CostoUnitario ?? 0m,
                StockMinimo = (decimal?)p.StockMinimo ?? 0m,
                Vendible = (bool?)p.Vendible ?? false,
                Tipo = p.Tipo ?? "NoTransformado",
                p.ProveedorId, p.FotoActualizadaAt,
                RequiereCocina = (bool?)p.RequiereCocina ?? false,
                p.TiempoEstimadoMinutos,
                p.AreaPreparacionId,
                ImpresoraComanda = p.ImpresoraComanda ?? "",
                ImpresoraComandaModo = p.ImpresoraComandaModo ?? "",
                p.GrupoId,
                PresentacionNombre = p.PresentacionNombre ?? ""
            })
            .ToListAsync(ct);
        if (productos.Count == 0) return [];

        var productIds = productos.Select(p => p.Id).ToArray();
        var groupIds = productos.Where(p => p.GrupoId != null).Select(p => p.GrupoId!).Distinct().ToArray();
        var groupNames = new Dictionary<string, string>(StringComparer.Ordinal);
        if (groupIds.Length > 0)
        {
            var allGroups = await db.ProductoGrupos.AsNoTracking()
                .Select(g => new { g.Id, g.Nombre, g.GrupoPadreId })
                .ToListAsync(ct);
            var groupMap = allGroups.ToDictionary(g => g.Id, g => (g.Nombre, g.GrupoPadreId), StringComparer.Ordinal);
            foreach (var gid in groupIds)
            {
                if (groupMap.ContainsKey(gid))
                    groupNames[gid] = ReglasPresentaciones.CalcularJerarquiaGrupo(gid, groupMap).Ruta;
            }
        }
        var areaIds = productos.Where(p => p.AreaPreparacionId != null).Select(p => p.AreaPreparacionId!).Distinct().ToArray();
        var areaNames = areaIds.Length == 0
            ? new Dictionary<string, string>()
            : await db.AreasPreparacion.AsNoTracking().Where(a => areaIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Nombre, ct);
        var vendorIds = productos.Where(p => p.ProveedorId != null).Select(p => p.ProveedorId!).Distinct().ToArray();
        var vendorNames = await db.Proveedores.AsNoTracking().Where(v => vendorIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.Nombre, ct);
        var stockQuery = db.ExistenciasInventario.AsNoTracking().Where(e => productIds.Contains(e.ProductoId));
        if (branch != "all") stockQuery = stockQuery.Where(e => e.SucursalId == branch);
        var stocks = await stockQuery.GroupBy(e => e.ProductoId)
            .Select(g => new { ProductoId = g.Key, Cantidad = g.Sum(e => e.Cantidad) }).ToDictionaryAsync(x => x.ProductoId, x => x.Cantidad, ct);

        return productos.Select(p => new ProductoResumen(p.Id, p.Nombre.ToUpperInvariant(), p.Unidad, p.Categoria, p.Activo,
            p.Codigo ?? "", p.CodigoBarras ?? "", p.PrecioVenta, p.CostoUnitario, p.StockMinimo, p.Vendible,
            p.Tipo, p.ProveedorId, p.ProveedorId is not null && vendorNames.TryGetValue(p.ProveedorId, out var vendorName) ? vendorName : null,
            stocks.GetValueOrDefault(p.Id), p.FotoActualizadaAt, false, p.RequiereCocina, p.TiempoEstimadoMinutos,
            p.GrupoId, p.GrupoId is not null && groupNames.TryGetValue(p.GrupoId, out var gn) ? gn : null, p.PresentacionNombre,
            AreaPreparacionId: p.AreaPreparacionId,
            AreaPreparacionNombre: p.AreaPreparacionId is not null && areaNames.TryGetValue(p.AreaPreparacionId, out var an) ? an : null,
            ImpresoraComanda: p.ImpresoraComanda,
            ImpresoraComandaModo: p.ImpresoraComandaModo)).ToList();
    }

    public async Task<VisibilidadSucursalContexto?> ObtenerVisibilidadSucursalAsync(string sucursalId, CancellationToken ct)
    {
        var branch = (sucursalId ?? "").Trim();
        if (!VisibilidadSucursalReglas.EsSucursalConcreta(branch)) return null;

        var hiddenNames = (await db.NombresCategoriasOcultasPosAsync(branch, ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var menuMap = await db.ProductosMenuSucursal.AsNoTracking()
            .Where(m => m.SucursalId == branch)
            .ToDictionaryAsync(
                m => m.ProductoId,
                m => new ProductoMenuSucursalInfo(m.Categoria ?? "", m.Vendible, m.Disponible, m.PrecioVenta, m.Orden),
                StringComparer.Ordinal,
                ct);

        var stocks = await db.ExistenciasInventario.AsNoTracking()
            .Where(e => e.SucursalId == branch)
            .GroupBy(e => e.ProductoId)
            .Select(g => new { ProductoId = g.Key, Cantidad = g.Sum(e => e.Cantidad) })
            .ToDictionaryAsync(x => x.ProductoId, x => x.Cantidad, StringComparer.Ordinal, ct);

        var rawProducts = await db.Productos.AsNoTracking()
            .Select(p => new
            {
                p.Id,
                Tipo = p.Tipo ?? "NoTransformado",
                Activo = (bool?)p.Activo ?? false,
                Vendible = (bool?)p.Vendible ?? false,
                Categoria = p.Categoria ?? ""
            })
            .ToListAsync(ct);

        var rawRecipes = await db.Recetas.AsNoTracking()
            .Select(r => new { r.Id, r.ProductoId, r.EsSubreceta, r.Activa })
            .ToListAsync(ct);

        var rawIngredients = rawRecipes.Count == 0
            ? []
            : await db.RecetaIngredientes.AsNoTracking()
                .Select(i => new { i.RecetaId, i.ProductoId })
                .ToListAsync(ct);

        var ingredientsByRecipe = rawIngredients
            .GroupBy(i => i.RecetaId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyCollection<string>)g.Select(x => x.ProductoId).ToArray(),
                StringComparer.Ordinal);

        var prodInputs = rawProducts.Select(p =>
        {
            var hasMenu = menuMap.TryGetValue(p.Id, out var m);
            return new VisibilidadSucursalReglas.ProductoVisibilidadEntrada(
                p.Id,
                p.Tipo,
                p.Activo,
                p.Vendible,
                p.Categoria,
                hasMenu,
                hasMenu && m!.Vendible,
                !hasMenu || m!.Disponible,
                hasMenu ? m!.Categoria : "",
                stocks.GetValueOrDefault(p.Id));
        }).ToArray();

        var recipeInputs = rawRecipes.Select(r => new VisibilidadSucursalReglas.RecetaVisibilidadEntrada(
            r.Id,
            r.ProductoId,
            r.EsSubreceta,
            r.Activa,
            ingredientsByRecipe.GetValueOrDefault(r.Id) ?? Array.Empty<string>())).ToArray();

        var result = VisibilidadSucursalReglas.CalcularDisponibilidadSucursal(prodInputs, recipeInputs, hiddenNames);

        return new VisibilidadSucursalContexto(
            branch,
            hiddenNames,
            result.ProductosHabilitados,
            result.ProductosVentaHabilitados,
            result.ProductosCategoriaOculta,
            result.RecetasHabilitadas,
            result.SubrecetasHabilitadas,
            menuMap);
    }

    public async Task<CatalogoProductosPaginado> ConsultarCatalogoAsync(FiltroCatalogoProductos filtro, CancellationToken ct)
    {
        var search = (filtro.Consulta ?? "").Trim();
        var tipo = ReglasCatalogoProductos.NormalizarTipoProducto(filtro.Tipo);
        var categoria = (filtro.Categoria ?? "").Trim();
        var estado = ReglasCatalogoProductos.NormalizarEstado(filtro.Estado);
        var visibilidad = VisibilidadSucursalReglas.NormalizarFiltro(filtro.Visibilidad);
        var pageSize = ReglasCatalogoProductos.NormalizarTamanoPagina(filtro.TamanoPagina);
        var ordenarPor = ReglasCatalogoProductos.NormalizarOrdenProductos(filtro.OrdenarPor);
        var direccion = ReglasCatalogoProductos.NormalizarDireccion(filtro.Direccion, "asc");
        var asc = direccion == "asc";
        var page = Math.Max(1, filtro.Pagina);
        var branch = string.IsNullOrWhiteSpace(filtro.SucursalId) ? "all" : filtro.SucursalId.Trim();
        var esSucursalConcreta = VisibilidadSucursalReglas.EsSucursalConcreta(branch);

        VisibilidadSucursalContexto? visCtx = esSucursalConcreta && visibilidad.Length > 0
            ? await ObtenerVisibilidadSucursalAsync(branch, ct)
            : null;
        var enabledIds = visCtx?.ProductosHabilitados.ToArray() ?? [];
        var hiddenCatIds = visCtx?.ProductosCategoriaOculta.ToArray() ?? [];

        var query =
            from p in db.Productos.AsNoTracking()
            join v0 in db.Proveedores.AsNoTracking() on p.ProveedorId equals v0.Id into vg
            from v in vg.DefaultIfEmpty()
            join g0 in db.ProductoGrupos.AsNoTracking() on p.GrupoId equals g0.Id into gg
            from g in gg.DefaultIfEmpty()
            join m0 in db.ProductosMenuSucursal.AsNoTracking().Where(x => esSucursalConcreta && x.SucursalId == branch)
                on p.Id equals m0.ProductoId into mg
            from m in mg.DefaultIfEmpty()
            where visibilidad.Length > 0 || filtro.IncluirInactivos || p.Activo
            select new
            {
                p.Id,
                Nombre = p.Nombre ?? "",
                Unidad = p.Unidad ?? "Unidad",
                Categoria = esSucursalConcreta && visibilidad.Length > 0 && m != null && m.Categoria != ""
                    ? m.Categoria
                    : (p.Categoria ?? ""),
                Activo = (bool?)p.Activo ?? false,
                Codigo = p.Codigo ?? "",
                CodigoBarras = p.CodigoBarras ?? "",
                PrecioVenta = esSucursalConcreta && visibilidad.Length > 0 && m != null && m.PrecioVenta != null
                    ? m.PrecioVenta.Value
                    : ((decimal?)p.PrecioVenta ?? 0m),
                PrecioDeSucursal = esSucursalConcreta && visibilidad.Length > 0 && m != null && m.PrecioVenta != null,
                CostoUnitario = (decimal?)p.CostoUnitario ?? 0m,
                StockMinimo = (decimal?)p.StockMinimo ?? 0m,
                Vendible = esSucursalConcreta && visibilidad.Length > 0
                    ? (((bool?)p.Activo ?? false) && (p.Tipo ?? "NoTransformado") != "Insumo" && (m != null ? m.Vendible : ((bool?)p.Vendible ?? false)))
                    : ((bool?)p.Vendible ?? false),
                DisponibleMenu = !esSucursalConcreta || visibilidad.Length == 0 || m == null || m.Disponible,
                CategoriaOcultaPos = esSucursalConcreta && visibilidad.Length > 0 && hiddenCatIds.Contains(p.Id),
                Tipo = p.Tipo ?? "NoTransformado",
                p.ProveedorId,
                ProveedorNombre = v != null ? v.Nombre : null,
                p.FotoActualizadaAt,
                RequiereCocina = (bool?)p.RequiereCocina ?? false,
                p.TiempoEstimadoMinutos,
                p.GrupoId,
                GrupoNombre = g != null ? g.Nombre : null,
                PresentacionNombre = p.PresentacionNombre ?? "",
                Existencia = branch == "all"
                    ? (db.ExistenciasInventario.Where(e => e.ProductoId == p.Id).Sum(e => (decimal?)e.Cantidad) ?? 0m)
                    : (db.ExistenciasInventario.Where(e => e.ProductoId == p.Id && e.SucursalId == branch).Select(e => (decimal?)e.Cantidad).FirstOrDefault() ?? 0m),
                TieneRecetaActiva = db.Recetas.Any(r => r.ProductoId == p.Id && r.Activa && db.RecetaIngredientes.Any(ri => ri.RecetaId == r.Id)),
                EsRecetaProduccion = db.Recetas.Any(r => r.ProductoId == p.Id && r.ModoConsumo == "produccion")
            };

        if (visCtx is not null)
        {
            if (visibilidad == VisibilidadSucursalReglas.Habilitados)
                query = query.Where(x => enabledIds.Contains(x.Id));
            else if (visibilidad == VisibilidadSucursalReglas.Ocultos)
                query = query.Where(x => !enabledIds.Contains(x.Id));
        }
        else if (visibilidad == VisibilidadSucursalReglas.Habilitados)
        {
            query = query.Where(x => x.Activo && (x.Tipo == "Insumo" || x.Vendible));
        }
        else if (visibilidad == VisibilidadSucursalReglas.Ocultos)
        {
            query = query.Where(x => !x.Activo || (x.Tipo != "Insumo" && !x.Vendible));
        }

        if (search.Length > 0)
        {
            var pattern = $"%{search}%";
            query = query.Where(x =>
                EF.Functions.ILike(x.Nombre, pattern) ||
                EF.Functions.ILike(x.Codigo, pattern) ||
                EF.Functions.ILike(x.CodigoBarras, pattern) ||
                EF.Functions.ILike(x.Categoria, pattern) ||
                EF.Functions.ILike(x.PresentacionNombre, pattern));
        }

        if (tipo.Length > 0)
            query = query.Where(x => x.Tipo == tipo);

        if (categoria.Length > 0)
        {
            var catLower = categoria.ToLower();
            query = query.Where(x => x.Categoria.Trim().ToLower() == catLower);
        }

        var projected = query.Select(x => new
        {
            x.Id,
            x.Nombre,
            x.Unidad,
            x.Categoria,
            x.Activo,
            x.Codigo,
            x.CodigoBarras,
            x.PrecioVenta,
            x.PrecioDeSucursal,
            x.CostoUnitario,
            x.StockMinimo,
            x.Vendible,
            x.DisponibleMenu,
            x.CategoriaOcultaPos,
            x.Tipo,
            x.ProveedorId,
            x.ProveedorNombre,
            x.FotoActualizadaAt,
            x.RequiereCocina,
            x.TiempoEstimadoMinutos,
            x.GrupoId,
            x.GrupoNombre,
            x.PresentacionNombre,
            x.Existencia,
            x.TieneRecetaActiva,
            x.EsRecetaProduccion,
            PrecioOrden = x.Tipo == "Insumo" ? x.CostoUnitario : x.PrecioVenta,
            EsSolicitud = EF.Functions.ILike(x.Codigo, "PEND-%"),
            EsPendiente =
                EF.Functions.ILike(x.Codigo, "PEND-%") ||
                (x.Tipo != "Insumo" && x.PrecioVenta <= 0m) ||
                (x.Tipo == "Transformado" && !x.TieneRecetaActiva) ||
                (x.Tipo == "NoTransformado" && x.Existencia <= 0m) ||
                (x.Tipo == "Transformado" && x.EsRecetaProduccion && x.Existencia <= 0m) ||
                (x.Tipo != "Insumo" && (!x.Vendible || !x.DisponibleMenu || x.CategoriaOcultaPos)) ||
                !x.Activo
        });

        var stats = await projected
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Total = g.Count(),
                Pendientes = g.Sum(x => x.EsPendiente ? 1 : 0)
            })
            .SingleOrDefaultAsync(ct);

        var totalSinEstado = stats?.Total ?? 0;
        var pendientes = stats?.Pendientes ?? 0;
        var totalFiltrado = estado switch
        {
            "pendiente" => pendientes,
            "listo" => totalSinEstado - pendientes,
            _ => totalSinEstado
        };

        if (totalFiltrado == 0)
            return new CatalogoProductosPaginado([], 0, 1, pageSize, pendientes, ordenarPor, direccion, visibilidad);

        var filtered = estado switch
        {
            "pendiente" => projected.Where(x => x.EsPendiente),
            "listo" => projected.Where(x => !x.EsPendiente),
            _ => projected
        };

        var totalPages = Math.Max(1, (int)Math.Ceiling(totalFiltrado / (double)pageSize));
        if (page > totalPages) page = totalPages;

        var ordered = ordenarPor switch
        {
            "tipo" => (asc
                ? filtered.OrderBy(x => x.Tipo)
                : filtered.OrderByDescending(x => x.Tipo))
                .ThenBy(x => x.Nombre.ToLower()).ThenBy(x => x.Id),
            "precio" => (asc
                ? filtered.OrderBy(x => x.PrecioOrden)
                : filtered.OrderByDescending(x => x.PrecioOrden))
                .ThenBy(x => x.Nombre.ToLower()).ThenBy(x => x.Id),
            "proveedor" => (asc
                ? filtered.OrderBy(x => x.ProveedorNombre ?? "")
                : filtered.OrderByDescending(x => x.ProveedorNombre ?? ""))
                .ThenBy(x => x.Nombre.ToLower()).ThenBy(x => x.Id),
            "existencia" => (asc
                ? filtered.OrderBy(x => x.Existencia)
                : filtered.OrderByDescending(x => x.Existencia))
                .ThenBy(x => x.Nombre.ToLower()).ThenBy(x => x.Id),
            _ => asc
                ? filtered.OrderBy(x => x.Nombre.ToLower()).ThenBy(x => x.Id)
                : filtered.OrderByDescending(x => x.Nombre.ToLower()).ThenByDescending(x => x.Id)
        };

        var pageRows = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var pageGroupPaths = new Dictionary<string, string>(StringComparer.Ordinal);
        if (pageRows.Any(x => x.GrupoId != null))
        {
            var allGroups = await db.ProductoGrupos.AsNoTracking()
                .Select(g => new { g.Id, g.Nombre, g.GrupoPadreId })
                .ToListAsync(ct);
            var groupMap = allGroups.ToDictionary(g => g.Id, g => (g.Nombre, g.GrupoPadreId), StringComparer.Ordinal);
            foreach (var gid in pageRows.Where(x => x.GrupoId != null).Select(x => x.GrupoId!).Distinct(StringComparer.Ordinal))
            {
                if (groupMap.ContainsKey(gid))
                    pageGroupPaths[gid] = ReglasPresentaciones.CalcularJerarquiaGrupo(gid, groupMap).Ruta;
            }
        }

        var filas = pageRows.Select(x =>
        {
            var visibleEnSucursal = visCtx is not null
                ? visCtx.ProductosHabilitados.Contains(x.Id)
                : (x.Activo && (x.Tipo == "Insumo" || (x.Vendible && x.DisponibleMenu && !x.CategoriaOcultaPos)));
            var prod = new ProductoResumen(
                x.Id,
                x.Nombre.ToUpperInvariant(),
                x.Unidad,
                x.Categoria,
                x.Activo,
                x.Codigo,
                x.CodigoBarras,
                x.PrecioVenta,
                x.CostoUnitario,
                x.StockMinimo,
                x.Vendible,
                x.Tipo,
                x.ProveedorId,
                x.ProveedorNombre,
                x.Existencia,
                x.FotoActualizadaAt,
                x.PrecioDeSucursal,
                x.RequiereCocina,
                x.TiempoEstimadoMinutos,
                x.GrupoId,
                x.GrupoId is not null && pageGroupPaths.TryGetValue(x.GrupoId, out var gPath) ? gPath : x.GrupoNombre,
                x.PresentacionNombre,
                DisponibleMenu: x.DisponibleMenu,
                VisibleEnSucursal: visibleEnSucursal,
                CategoriaOcultaPos: x.CategoriaOcultaPos);
            var issues = BuildProductIssues(prod, x.TieneRecetaActiva, x.EsRecetaProduccion, x.EsSolicitud);
            return new ProductoCatalogoFila(prod, issues, x.EsSolicitud);
        }).ToArray();

        return new CatalogoProductosPaginado(filas, totalFiltrado, page, pageSize, pendientes, ordenarPor, direccion, visibilidad);
    }

    private static List<string> BuildProductIssues(ProductoResumen p, bool tieneRecetaActiva, bool esRecetaProduccion, bool esSolicitud)
    {
        var issues = new List<string>();
        if (esSolicitud) issues.Add("Solicitud pendiente de configurar");
        if (p.Tipo != "Insumo" && p.PrecioVenta <= 0m) issues.Add("Sin precio");
        if (p.Tipo == "Transformado" && !tieneRecetaActiva) issues.Add("Sin receta activa");
        if (p.Tipo == "NoTransformado" && p.Existencia <= 0m) issues.Add("Sin existencias");
        if (p.Tipo == "Transformado" && esRecetaProduccion && p.Existencia <= 0m) issues.Add("Sin existencia preparada");
        if (!p.Activo) issues.Add("Inactivo");
        if (p.Tipo != "Insumo")
        {
            if (p.CategoriaOcultaPos) issues.Add("Categoría oculta en POS");
            else if (!p.DisponibleMenu) issues.Add("No disponible en sucursal");
            else if (!p.Vendible && p.Activo) issues.Add("Oculto en caja");
        }
        return issues;
    }

    public Task<IReadOnlyList<ProductoResumen>> ListarMenuSucursalAsync(string branch, string query, CancellationToken ct) =>
        LeerMenuAsync(branch, query, null, ct);

    public Task<IReadOnlyList<ProductoResumen>> LeerItemsMenuAsync(string branch, string[] ids, CancellationToken ct) =>
        LeerMenuAsync(branch, "", ids, ct);

    private async Task<IReadOnlyList<ProductoResumen>> LeerMenuAsync(string branch, string query, string[]? selectedIds, CancellationToken ct)
    {
        var productos = await db.Productos.AsNoTracking()
            .Where(p => selectedIds == null || selectedIds.Contains(p.Id))
            .OrderBy(p => p.Nombre.ToLower())
            .Select(p => new
            {
                p.Id,
                Nombre = p.Nombre ?? "",
                Unidad = p.Unidad ?? "Unidad",
                Categoria = p.Categoria ?? "",
                Activo = (bool?)p.Activo ?? false,
                Codigo = p.Codigo ?? "",
                CodigoBarras = p.CodigoBarras ?? "",
                PrecioVenta = (decimal?)p.PrecioVenta ?? 0m,
                CostoUnitario = (decimal?)p.CostoUnitario ?? 0m,
                StockMinimo = (decimal?)p.StockMinimo ?? 0m,
                Vendible = (bool?)p.Vendible ?? false,
                Tipo = p.Tipo ?? "NoTransformado",
                p.FotoActualizadaAt,
                RequiereCocina = (bool?)p.RequiereCocina ?? false,
                p.TiempoEstimadoMinutos,
                PresentacionNombre = p.PresentacionNombre ?? ""
            })
            .ToListAsync(ct);
        if (productos.Count == 0) return [];

        var ids = productos.Select(p => p.Id).ToArray();
        var stocks = await db.ExistenciasInventario.AsNoTracking()
            .Where(e => e.SucursalId == branch && ids.Contains(e.ProductoId))
            .GroupBy(e => e.ProductoId)
            .Select(g => new { ProductoId = g.Key, Cantidad = g.Sum(e => e.Cantidad) })
            .ToDictionaryAsync(x => x.ProductoId, x => x.Cantidad, ct);
        var menu = await db.ProductosMenuSucursal.AsNoTracking()
            .Where(x => x.SucursalId == branch && ids.Contains(x.ProductoId))
            .ToDictionaryAsync(x => x.ProductoId, ct);
        var hiddenNames = (await db.NombresCategoriasOcultasPosAsync(branch, ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return productos.Select(p =>
            {
                var hasMenu = menu.TryGetValue(p.Id, out var item);
                var menuCategory = hasMenu ? (item!.Categoria ?? "") : "";
                var vendible = p.Activo && p.Tipo != "Insumo" && (hasMenu ? item!.Vendible : p.Vendible);
                var disponible = !hasMenu || item!.Disponible;
                var catOculta = p.Tipo != "Insumo" && VisibilidadSucursalReglas.EsCategoriaOcultaEnSucursal(p.Categoria, menuCategory, hiddenNames);
                var visibleEnSucursal = p.Tipo == "Insumo" ? p.Activo : (vendible && disponible && !catOculta);
                return hasMenu
                    ? new ProductoResumen(p.Id, p.Nombre.ToUpperInvariant(), p.Unidad, menuCategory, p.Activo,
                        p.Codigo, p.CodigoBarras, item!.PrecioVenta ?? p.PrecioVenta, p.CostoUnitario, p.StockMinimo,
                        vendible, p.Tipo, null, null, stocks.GetValueOrDefault(p.Id),
                        p.FotoActualizadaAt, item.PrecioVenta.HasValue, p.RequiereCocina, p.TiempoEstimadoMinutos,
                        PresentacionNombre: p.PresentacionNombre, OrdenMenu: item.Orden, DisponibleMenu: disponible, PrecioGlobalMenu: p.PrecioVenta,
                        VisibleEnSucursal: visibleEnSucursal, CategoriaOcultaPos: catOculta)
                    : new ProductoResumen(p.Id, p.Nombre.ToUpperInvariant(), p.Unidad, "", p.Activo,
                        p.Codigo, p.CodigoBarras, p.PrecioVenta, p.CostoUnitario, p.StockMinimo,
                        vendible, p.Tipo, null, null, stocks.GetValueOrDefault(p.Id),
                        p.FotoActualizadaAt, false, p.RequiereCocina, p.TiempoEstimadoMinutos,
                        PresentacionNombre: p.PresentacionNombre,
                        VisibleEnSucursal: visibleEnSucursal, CategoriaOcultaPos: catOculta);
            })
            .Where(p => string.IsNullOrWhiteSpace(query) || new[] { p.Nombre, p.Codigo, p.CodigoBarras, p.Categoria }
                .Any(value => NormalizarBusqueda(value).Contains(NormalizarBusqueda(query))))
            .OrderBy(p => p.OrdenMenu).ThenBy(p => p.Nombre).ToArray();
    }

    public async Task<IReadOnlyList<CategoriaOpcion>> CategoriasMenuAsync(string branch, CancellationToken ct) =>
        await db.CategoriasMenuSucursal.AsNoTracking().Where(c => c.SucursalId == branch)
            .OrderBy(c => c.Orden).ThenBy(c => c.Nombre)
            .Select(c => new CategoriaOpcion(c.Id, c.Nombre, c.Orden)).ToListAsync(ct);

    public async Task<bool> GuardarCategoriaMenuAsync(string branch, string? id, string? nombre, int orden,
        string uid, string username, string role, string? ip, CancellationToken ct)
    {
        var clean = nombre?.Trim().ToUpperInvariant();
        if (nombre is not null && (clean!.Length is < 1 or > 80 || orden < 0))
            throw new InvalidOperationException("Indica un nombre de categoría y un orden válido.");

        var category = id is null ? null : await db.CategoriasMenuSucursal.FindAsync([branch, id], ct);
        if (id is not null && category is null) return false;
        if (clean is not null && await db.CategoriasMenuSucursal.AnyAsync(c =>
                c.SucursalId == branch && c.Id != id && c.Nombre.ToLower() == clean.ToLower(), ct))
            throw new InvalidOperationException("Ya existe una categoría con ese nombre en esta sucursal.");

        var before = category is null ? null : new { category.Nombre, category.Orden };
        if (category is null)
        {
            category = new CategoriaMenuSucursal { SucursalId = branch, Id = Guid.NewGuid().ToString(), Nombre = clean!, Orden = orden };
            db.CategoriasMenuSucursal.Add(category);
        }
        else
        {
            var oldName = category.Nombre.ToLower();
            if (clean != category.Nombre)
            {
                var entries = await db.ProductosMenuSucursal.Where(p => p.SucursalId == branch &&
                    p.Categoria.Trim().ToLower() == oldName).ToListAsync(ct);
                foreach (var entry in entries)
                {
                    entry.Categoria = clean ?? "";
                    entry.ActualizadoAt = DateTime.UtcNow;
                    entry.ActualizadoPor = uid;
                }
            }
            if (clean is null) db.CategoriasMenuSucursal.Remove(category);
            else { category.Nombre = clean; category.Orden = orden; }
        }

        AddEvent(uid, username, role, branch, ip, "Productos", "Configurar categoría POS", "CategoriaMenu",
            category.Id, "Configuración de categoría del menú por sucursal.", before,
            new { category.Nombre, category.Orden, Activa = clean is not null }, "/productos/menu-pos");
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { ConstraintName: "categorias_menu_sucursal_nombre" })
        { throw new InvalidOperationException("Ya existe una categoría con ese nombre en esta sucursal.", ex); }
        return true;
    }

    public async Task<bool> ConfigurarProductoMenuAsync(string branch, string id, int orden, bool disponible,
        string uid, string username, string role, string? ip, CancellationToken ct)
    {
        if (orden < 0) throw new InvalidOperationException("El orden debe ser mayor o igual a cero.");
        var product = await db.Productos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null) return false;
        var entry = await db.ProductosMenuSucursal.FindAsync([branch, id], ct);
        var before = entry is null ? null : new { entry.Orden, entry.Disponible };
        if (entry is null)
        {
            entry = new ProductoMenuSucursal { SucursalId = branch, ProductoId = id, Vendible = product.Vendible && product.Tipo != "Insumo" };
            db.ProductosMenuSucursal.Add(entry);
        }
        entry.Orden = orden;
        entry.Disponible = disponible;
        entry.ActualizadoPor = uid;
        entry.ActualizadoAt = DateTime.UtcNow;
        AddEvent(uid, username, role, branch, ip, "Productos", "Configurar disponibilidad y orden POS", "Producto",
            id, product.Nombre, before, new { orden, disponible }, "/productos/menu-pos");
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<CategoriaOpcion>> CategoriasAsync(CancellationToken ct) =>
        await db.CategoriasProducto.AsNoTracking().Where(c => c.Activa).OrderBy(c => c.Orden).ThenBy(c => c.Nombre)
            .Select(c => new CategoriaOpcion(c.Id,c.Nombre)).ToListAsync(ct);
    public async Task<IReadOnlyList<CategoriaAdministracion>> AdministrarCategoriasAsync(string consulta, CancellationToken ct)
    {
        var queryNorm = NormalizarBusqueda(consulta);
        var rows = await db.CategoriasProducto.AsNoTracking()
            .Select(c => new
            {
                c.Id,
                c.Nombre,
                c.Activa,
                c.Orden,
                ProductosAsociados = db.Productos
                    .Where(p => p.Categoria.Trim().ToLower() == c.Nombre.Trim().ToLower())
                    .Select(p => p.Id)
                    .Union(db.ProductosMenuSucursal
                        .Where(m => m.Categoria.Trim().ToLower() == c.Nombre.Trim().ToLower())
                        .Select(m => m.ProductoId))
                    .Count()
            })
            .ToListAsync(ct);

        return rows
            .Where(c => queryNorm == "" || NormalizarBusqueda(c.Nombre).Contains(queryNorm, StringComparison.Ordinal))
            .OrderByDescending(c => c.Activa)
            .ThenBy(c => c.Orden)
            .ThenBy(c => c.Nombre, StringComparer.OrdinalIgnoreCase)
            .Select(c => new CategoriaAdministracion(c.Id, c.Nombre, c.Activa, c.ProductosAsociados))
            .ToArray();
    }

    public async Task<CategoriasAdministracionPaginado> ConsultarCategoriasAsync(FiltroCategoriasAdministracion filtro, CancellationToken ct)
    {
        var queryNorm = NormalizarBusqueda(filtro.Consulta);
        var estadoNorm = ReglasCatalogoProductos.NormalizarEstadoCategoria(filtro.Estado);
        var pageSize = ReglasCatalogoProductos.NormalizarTamanoPagina(filtro.TamanoPagina);
        var page = Math.Max(1, filtro.Pagina);
        var ordenarPor = ReglasCatalogoProductos.NormalizarOrdenCategorias(filtro.OrdenarPor);
        var direccion = ReglasCatalogoProductos.NormalizarDireccion(filtro.Direccion, "asc");
        var asc = direccion == "asc";

        var rows = await db.CategoriasProducto.AsNoTracking()
            .Select(c => new
            {
                c.Id,
                c.Nombre,
                c.Activa,
                c.Orden,
                VisiblePos = !db.CategoriasOcultasPos.Any(o => o.SucursalId == filtro.SucursalId && o.CategoriaId == c.Id),
                ProductosAsociados = db.Productos
                    .Where(p => p.Categoria.Trim().ToLower() == c.Nombre.Trim().ToLower())
                    .Select(p => p.Id)
                    .Union(db.ProductosMenuSucursal
                        .Where(m => m.Categoria.Trim().ToLower() == c.Nombre.Trim().ToLower())
                        .Select(m => m.ProductoId))
                    .Count()
            })
            .ToListAsync(ct);

        var matched = rows
            .Where(c => queryNorm == "" || NormalizarBusqueda(c.Nombre).Contains(queryNorm, StringComparison.Ordinal))
            .ToList();

        var totalActivas = matched.Count(c => c.Activa);
        var totalInactivas = matched.Count - totalActivas;

        var filtered = estadoNorm switch
        {
            "activa" => matched.Where(c => c.Activa),
            "inactiva" => matched.Where(c => !c.Activa),
            _ => matched.AsEnumerable()
        };

        var ordered = (ordenarPor switch
        {
            "productos" => asc
                ? filtered.OrderBy(c => c.ProductosAsociados)
                : filtered.OrderByDescending(c => c.ProductosAsociados),
            "estado" => asc
                ? filtered.OrderByDescending(c => c.Activa)
                : filtered.OrderBy(c => c.Activa),
            _ => asc
                ? filtered.OrderBy(c => c.Nombre, StringComparer.OrdinalIgnoreCase)
                : filtered.OrderByDescending(c => c.Nombre, StringComparer.OrdinalIgnoreCase)
        })
        .ThenBy(c => c.Orden)
        .ThenBy(c => c.Nombre, StringComparer.OrdinalIgnoreCase)
        .ToList();

        var totalRegistros = ordered.Count;
        var totalPaginas = Math.Max(1, (int)Math.Ceiling(totalRegistros / (double)pageSize));
        if (page > totalPaginas) page = totalPaginas;

        var pageRows = ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new CategoriaAdministracion(c.Id, c.Nombre, c.Activa, c.ProductosAsociados, c.VisiblePos))
            .ToArray();

        return new CategoriasAdministracionPaginado(
            pageRows,
            totalRegistros,
            totalActivas,
            totalInactivas,
            page,
            pageSize,
            ordenarPor,
            direccion);
    }

    public async Task<string> CrearCategoriaAsync(string nombre, string uid, string username, string role, string? branch, string? ip, CancellationToken ct)
    {
        nombre = NormalizarCategoria(nombre);
        if (nombre.Length == 0 || nombre.Length > 80) throw new InvalidOperationException("El nombre debe tener entre 1 y 80 caracteres.");
        if (await db.CategoriasProducto.AnyAsync(c => c.Nombre.Trim().ToLower() == nombre.ToLower(), ct))
            throw new InvalidOperationException("Ya existe una categoría con ese nombre.");
        var entity = new CategoriaProducto
        {
            Id = Guid.NewGuid().ToString(),
            Nombre = nombre,
            Activa = true,
            Orden = (await db.CategoriasProducto.Select(c => (int?)c.Orden).MaxAsync(ct) ?? -1) + 1
        };
        db.CategoriasProducto.Add(entity);
        AddEvent(uid, username, role, branch, ip, "Productos", "Crear categoría", "Categoría producto", entity.Id,
            $"Categoría creada: {nombre}", null, new { entity.Nombre, entity.Orden }, "/productos/categorias");
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new InvalidOperationException("Ya existe una categoría con ese nombre.");
        }
        return entity.Id;
    }

    public async Task<bool> RenombrarCategoriaAsync(string id, string nombre, string uid, string username, string role, string? branch, string? ip, CancellationToken ct)
    {
        nombre = NormalizarCategoria(nombre);
        if (nombre.Length == 0 || nombre.Length > 80) throw new InvalidOperationException("El nombre debe tener entre 1 y 80 caracteres.");
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var category = await db.CategoriasProducto
            .FromSqlInterpolated($"SELECT * FROM categorias_productos WHERE id={id} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (category is null) return false;
        if (await db.CategoriasProducto.AnyAsync(c => c.Id != id && c.Nombre.Trim().ToLower() == nombre.ToLower(), ct))
            throw new InvalidOperationException("Ya existe una categoría con ese nombre.");
        if (string.Equals(category.Nombre, nombre, StringComparison.Ordinal)) return true;
        var previous = category.Nombre;
        var before = new { category.Nombre, category.Activa, category.Orden };
        category.Nombre = nombre;
        var products = await db.Productos.Where(p => p.Categoria.Trim().ToLower() == previous.Trim().ToLower()).ToListAsync(ct);
        foreach (var product in products) { product.Categoria = nombre; product.UpdatedAt = DateTime.UtcNow; }
        AddEvent(uid, username, role, branch, ip, "Productos", "Editar categoría", "Categoría producto", id,
            $"Categoría renombrada: {previous} → {nombre}", before,
            new { category.Nombre, category.Activa, category.Orden, productosActualizados = products.Count },
            "/productos/categorias");
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new InvalidOperationException("Ya existe una categoría con ese nombre.");
        }
        return true;
    }

    public async Task<bool> DesactivarCategoriaAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var category = await db.CategoriasProducto
            .FromSqlInterpolated($"SELECT * FROM categorias_productos WHERE id={id} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (category is null || !category.Activa) return false;
        var count = await ContarProductosAsociadosAsync(category.Nombre, ct);
        if (count > 0) throw new InvalidOperationException($"No se puede desactivar esta categoría porque tiene {count} producto(s) asociado(s). Reasigna los productos primero.");
        var before = new { category.Nombre, category.Activa, category.Orden };
        category.Activa = false;
        AddEvent(uid, username, role, branch, ip, "Productos", "Desactivar categoría", "Categoría producto", id,
            $"Categoría desactivada: {category.Nombre}", before, new { category.Nombre, category.Activa, category.Orden }, "/productos/categorias");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> ActivarCategoriaAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct)
    {
        var category = await db.CategoriasProducto.FirstOrDefaultAsync(c => c.Id == id && !c.Activa, ct);
        if (category is null) return false;
        if (await db.CategoriasProducto.AnyAsync(c => c.Id != id && c.Nombre.Trim().ToLower() == category.Nombre.Trim().ToLower(), ct))
            throw new InvalidOperationException("Ya existe otra categoría con ese nombre. Renombra la categoría inactiva antes de activarla.");
        var before = new { category.Nombre, category.Activa, category.Orden };
        category.Activa = true;
        AddEvent(uid, username, role, branch, ip, "Productos", "Activar categoría", "Categoría producto", id,
            $"Categoría activada: {category.Nombre}", before, new { category.Nombre, category.Activa, category.Orden }, "/productos/categorias");
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarCategoriaAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var category = await db.CategoriasProducto
            .FromSqlInterpolated($"SELECT * FROM categorias_productos WHERE id={id} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (category is null) return false;
        var count = await ContarProductosAsociadosAsync(category.Nombre, ct);
        if (count > 0)
            throw new InvalidOperationException($"No se puede eliminar esta categoría porque tiene {count} producto(s) asociado(s). Reasigna los productos primero.");
        var before = new { category.Nombre, category.Activa, category.Orden };
        db.CategoriasProducto.Remove(category);
        AddEvent(uid, username, role, branch, ip, "Productos", "Eliminar categoría", "Categoría producto", id,
            $"Categoría eliminada: {category.Nombre}", before, new { Eliminada = true }, "/productos/categorias");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private Task<int> ContarProductosAsociadosAsync(string nombreCategoria, CancellationToken ct)
    {
        var normalizedName = nombreCategoria.Trim().ToLower();
        return db.Productos.Where(p => p.Categoria.Trim().ToLower() == normalizedName).Select(p => p.Id)
            .Union(db.ProductosMenuSucursal.Where(m => m.Categoria.Trim().ToLower() == normalizedName).Select(m => m.ProductoId))
            .CountAsync(ct);
    }

    private static string NormalizarCategoria(string nombre) => string.Join(' ', (nombre ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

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
    public async Task<bool> AsignarPrecioMenuAsync(string id, decimal precio, string uid, string username, string role, string? branch, string? ip, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(branch) || branch == "all") throw new InvalidOperationException("Selecciona una sucursal válida para actualizar su menú.");
        if (precio <= 0 || decimal.Round(precio, 2) != precio) throw new InvalidOperationException("El precio debe ser mayor a cero y tener hasta dos decimales.");
        var product = await db.Productos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null) return false;
        if (product.Tipo == "Insumo") throw new InvalidOperationException("Un insumo no tiene precio de venta en el punto de venta.");
        var entry = await db.ProductosMenuSucursal.FirstOrDefaultAsync(x => x.SucursalId == branch && x.ProductoId == id, ct);
        var before = entry?.PrecioVenta;
        if (entry is null)
        {
            entry = new ProductoMenuSucursal { SucursalId = branch, ProductoId = id, Vendible = product.Vendible && product.Activo };
            db.ProductosMenuSucursal.Add(entry);
        }
        entry.PrecioVenta = precio;
        entry.ActualizadoPor = uid;
        entry.ActualizadoAt = DateTime.UtcNow;
        AddEvent(uid, username, role, branch, ip, "Productos", "Asignar precio de sucursal", "Producto", id,
            $"{product.Nombre} usa Q {precio:N2} en la sucursal.", new { PrecioVenta = before }, new { PrecioVenta = precio, PrecioGlobal = product.PrecioVenta }, "/productos/menu-pos");
        await db.SaveChangesAsync(ct); return true;
    }

    public async Task<bool> RestablecerPrecioMenuAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(branch) || branch == "all") throw new InvalidOperationException("Selecciona una sucursal válida para actualizar su menú.");
        var product = await db.Productos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null) return false;
        var entry = await db.ProductosMenuSucursal.FirstOrDefaultAsync(x => x.SucursalId == branch && x.ProductoId == id, ct);
        if (entry?.PrecioVenta is null) return true;
        var before = new { entry.PrecioVenta };
        entry.PrecioVenta = null;
        entry.ActualizadoPor = uid;
        entry.ActualizadoAt = DateTime.UtcNow;
        AddEvent(uid, username, role, branch, ip, "Productos", "Restablecer precio de sucursal", "Producto", id,
            $"{product.Nombre} vuelve a usar el precio global en la sucursal.", before, new { PrecioVenta = product.PrecioVenta }, "/productos/menu-pos");
        await db.SaveChangesAsync(ct); return true;
    }

    public async Task<bool> FijarPrecioGlobalDesdeSucursalAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(branch) || branch == "all") throw new InvalidOperationException("Selecciona una sucursal válida para actualizar su menú.");
        var product = await db.Productos.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null) return false;
        if (product.Tipo == "Insumo") throw new InvalidOperationException("Un insumo no tiene precio de venta en el punto de venta.");
        var entry = await db.ProductosMenuSucursal.FirstOrDefaultAsync(x => x.SucursalId == branch && x.ProductoId == id, ct);
        if (entry?.PrecioVenta is not { } nuevo) throw new InvalidOperationException("Este producto ya usa el precio global en la sucursal.");
        var anterior = product.PrecioVenta;
        product.PrecioVenta = nuevo;
        product.UpdatedAt = DateTime.UtcNow;
        entry.PrecioVenta = null;
        entry.ActualizadoPor = uid;
        entry.ActualizadoAt = DateTime.UtcNow;
        AddEvent(uid, username, role, branch, ip, "Productos", "Fijar precio global desde sucursal", "Producto", id,
            $"{product.Nombre}: el precio global pasa de Q {anterior:N2} a Q {nuevo:N2}.", new { PrecioGlobal = anterior, PrecioSucursal = nuevo }, new { PrecioGlobal = nuevo }, "/productos/menu-pos");
        await db.SaveChangesAsync(ct); return true;
    }

    private async Task<string> CategoriaDelMenuAsync(string branch, string nombre, CancellationToken ct)
    {
        var key = nombre.Trim();
        var names = await db.CategoriasMenuSucursal.AsNoTracking()
            .Where(c => c.SucursalId == branch).Select(c => c.Nombre).ToListAsync(ct);
        return names.FirstOrDefault(n => string.Equals(n.Trim(), key, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("La categoría ya no existe en esta sucursal. Actualiza el menú e intenta nuevamente.");
    }

    public async Task<bool> ActualizarMenuAsync(string id, string categoria, bool vendible, string uid, string username, string role, string? branch, string? ip, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(branch) || branch == "all") throw new InvalidOperationException("Selecciona una sucursal válida para actualizar su menú.");
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        categoria = string.IsNullOrWhiteSpace(categoria) ? "" : await CategoriaDelMenuAsync(branch, categoria, ct);
        var product = await db.Productos.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null) return false;
        var entry = await db.ProductosMenuSucursal.FirstOrDefaultAsync(x => x.SucursalId == branch && x.ProductoId == id, ct);
        var before = entry is null ? new { product.Categoria, product.Vendible } : new { entry.Categoria, entry.Vendible };
        if (entry is null)
        {
            entry = new ProductoMenuSucursal { SucursalId = branch, ProductoId = id };
            db.ProductosMenuSucursal.Add(entry);
        }
        entry.Categoria = categoria;
        entry.Vendible = vendible && product.Activo && product.Tipo != "Insumo";
        entry.ActualizadoPor = uid;
        entry.ActualizadoAt = DateTime.UtcNow;
        AddEvent(uid,username,role,branch,ip,"Productos","Actualizar menú POS","Producto",id,$"Configuración del menú POS de la sucursal actualizada: {product.Nombre}",before,new { entry.Categoria,entry.Vendible },"/productos/menu-pos");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<int> AplicarAccionMasivaMenuAsync(string branch, IReadOnlyCollection<string> productIds, string action,
        string? category, string uid, string username, string role, string? ip, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(branch) || branch == "all")
            throw new InvalidOperationException("Selecciona una sucursal concreta para modificar el menú.");
        var ids = productIds.Select(id => id.Trim()).Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0 || ids.Length > 5000 || ids.Length != productIds.Count)
            throw new InvalidOperationException("La selección no es válida. Actualiza la página e inténtalo de nuevo.");
        if (action is not ("assign-category" or "remove-category" or "activate" or "deactivate"))
            throw new InvalidOperationException("La acción masiva no es válida.");

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var normalizedCategory = action == "assign-category"
            ? await CategoriaDelMenuAsync(branch, category ?? "", ct) : "";
        var products = await db.Productos.Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        if (products.Count != ids.Length || products.Any(p => p.Tipo == "Insumo"))
            throw new InvalidOperationException("La selección contiene productos inexistentes o que no pertenecen al menú de venta.");

        var entries = await db.ProductosMenuSucursal.Where(m => m.SucursalId == branch && ids.Contains(m.ProductoId)).ToListAsync(ct);
        var entriesById = entries.ToDictionary(m => m.ProductoId, StringComparer.Ordinal);
        var before = new List<object>(products.Count);
        var after = new List<object>(products.Count);
        foreach (var product in products)
        {
            if (!entriesById.TryGetValue(product.Id, out var entry))
            {
                entry = new ProductoMenuSucursal
                {
                    SucursalId = branch,
                    ProductoId = product.Id,
                    Vendible = product.Vendible && product.Activo,
                    Categoria = ""
                };
                db.ProductosMenuSucursal.Add(entry);
                entriesById.Add(product.Id, entry);
            }

            before.Add(new { product.Id, product.Nombre, entry.Categoria, entry.Vendible });
            switch (action)
            {
                case "assign-category": entry.Categoria = normalizedCategory; break;
                case "remove-category": entry.Categoria = ""; break;
                case "activate": entry.Vendible = product.Activo; break;
                case "deactivate": entry.Vendible = false; break;
            }
            entry.ActualizadoPor = uid;
            entry.ActualizadoAt = DateTime.UtcNow;
            after.Add(new { product.Id, product.Nombre, entry.Categoria, entry.Vendible });
        }

        var actionLabel = action switch
        {
            "assign-category" => $"Asignar categoría {normalizedCategory} en POS",
            "remove-category" => "Quitar categoría del POS",
            "activate" => "Activar productos en POS",
            _ => "Desactivar productos del POS"
        };
        AddEvent(uid, username, role, branch, ip, "Productos", actionLabel, "Producto", "Masivo",
            $"{actionLabel}: {products.Count} productos en la sucursal.", before, after, "/productos/menu-pos");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return products.Count;
    }

    public async Task<IReadOnlyList<SucursalOpcion>> SucursalesAsync(CancellationToken ct) =>
        await db.Sucursales.AsNoTracking().Where(s => s.Activa).OrderBy(s => s.Nombre).Select(s => new SucursalOpcion(s.Id,s.Nombre)).ToListAsync(ct);
    public async Task<ProductoResumen?> ObtenerAsync(string id, string branch, CancellationToken ct) =>
        (await ListarAsync(branch, "", true, ct)).FirstOrDefault(p => p.Id == id);

    public async Task<string> CrearAsync(ProductoDatos data, string uid, string name, string role, string? branch, string? ip, CancellationToken ct)
    {
        await ValidateRelations(data, ct);
        var ownsTransaction = db.Database.CurrentTransaction is null;
        await using var tx = ownsTransaction ? await db.Database.BeginTransactionAsync(ct) : null;
        var entity = new Producto { Id = Guid.NewGuid().ToString(), UpdatedAt = DateTime.UtcNow,
            CreatedByJson = JsonSerializer.Serialize(new { uid, username = name }) };
        Apply(entity, data); db.Productos.Add(entity);
        AddAudit(uid,name,role,branch,ip,"Crear",entity.Id,null,data);
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return entity.Id;
    }

    public async Task<bool> ActualizarAsync(string id, ProductoDatos data, string uid, string name, string role, string? branch, string? ip, CancellationToken ct)
    {
        await ValidateRelations(data, ct);
        var entity = await db.Productos.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (entity is null) return false;
        var before = Snapshot(entity);
        var ownsTransaction = db.Database.CurrentTransaction is null;
        await using var tx = ownsTransaction ? await db.Database.BeginTransactionAsync(ct) : null;
        var globalPrinterChanged = !string.Equals(entity.ImpresoraComanda ?? "", data.ImpresoraComanda ?? "", StringComparison.Ordinal)
            || !string.Equals(entity.ImpresoraComandaModo ?? "", data.ImpresoraComandaModo ?? "", StringComparison.Ordinal);
        Apply(entity,data); entity.UpdatedAt = DateTime.UtcNow; AddAudit(uid,name,role,branch,ip,"Modificar",id,before,data);
        if (globalPrinterChanged && !string.IsNullOrWhiteSpace(branch) && branch != "all")
        {
            var localOverride = await db.ProductosImpresoraComanda.FindAsync([branch, id], ct);
            if (localOverride is not null) db.ProductosImpresoraComanda.Remove(localOverride);
        }
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<MovimientoResumen>> MovimientosAsync(string productId, string branch, CancellationToken ct) =>
        await db.MovimientosInventario.AsNoTracking().Where(x => x.ProductoId == productId && x.SucursalId == branch)
            .OrderByDescending(x => x.CreatedAt).Take(50)
            .Select(x => new MovimientoResumen(x.CreatedAt,x.Tipo,x.Cantidad,x.CostoUnitario,x.Referencia,x.Observacion,x.ActorUid)).ToListAsync(ct);

    public async Task<IReadOnlyList<MovimientoKardexResumen>> MovimientosSucursalAsync(string branch, string consulta, CancellationToken ct)
    {
        var query = consulta.Trim().ToLower();
        var rows = from movement in db.MovimientosInventario.AsNoTracking()
                   join product in db.Productos.AsNoTracking() on movement.ProductoId equals product.Id
                   where movement.SucursalId == branch && (query == "" || product.Nombre.ToLower().Contains(query) ||
                       movement.Tipo.ToLower().Contains(query) || movement.Observacion.ToLower().Contains(query) || movement.Referencia.ToLower().Contains(query))
                   orderby movement.CreatedAt descending
                   select new MovimientoKardexResumen(movement.Id,movement.ProductoId,product.Nombre,movement.Tipo,movement.Cantidad,
                       movement.CostoUnitario,movement.Referencia,movement.Observacion,movement.CreatedAt);
        return await rows.Take(250).ToListAsync(ct);
    }

    public async Task<KardexSucursalPaginado> ConsultarKardexSucursalAsync(FiltroKardexSucursal filtro, CancellationToken ct)
    {
        var search = (filtro.Consulta ?? "").Trim();
        var tipoMovimiento = ReglasCatalogoProductos.NormalizarTipoMovimiento(filtro.TipoMovimiento);
        var pageSize = ReglasCatalogoProductos.NormalizarTamanoPagina(filtro.TamanoPagina);
        var ordenarPor = ReglasCatalogoProductos.NormalizarOrdenKardex(filtro.OrdenarPor);
        var direccion = ReglasCatalogoProductos.NormalizarDireccion(filtro.Direccion, "desc");
        var asc = direccion == "asc";
        var page = Math.Max(1, filtro.Pagina);

        var baseQuery =
            from x in MovimientosConMerma(db.MovimientosInventario.AsNoTracking().Where(m => m.SucursalId == filtro.SucursalId))
            let movement = x.Movimiento
            join product in db.Productos.AsNoTracking() on movement.ProductoId equals product.Id
            select new
            {
                movement.Id,
                movement.ProductoId,
                Producto = product.Nombre ?? "",
                Codigo = product.Codigo ?? "",
                movement.Tipo,
                movement.Cantidad,
                movement.CostoUnitario,
                Referencia = movement.Referencia ?? "",
                x.Observacion,
                movement.CreatedAt
            };

        if (tipoMovimiento == "Traslado")
            baseQuery = baseQuery.Where(x => x.Tipo == "TrasladoEntrada" || x.Tipo == "TrasladoSalida");
        else if (tipoMovimiento == "Produccion")
            baseQuery = baseQuery.Where(x => x.Tipo == "ProduccionEntrada" || x.Tipo == "ProduccionSalida");
        else if (tipoMovimiento.Length > 0)
            baseQuery = baseQuery.Where(x => EF.Functions.ILike(x.Tipo, tipoMovimiento));

        if (search.Length > 0)
        {
            var pattern = $"%{search}%";
            baseQuery = baseQuery.Where(x =>
                EF.Functions.ILike(x.Producto, pattern) ||
                EF.Functions.ILike(x.Codigo, pattern) ||
                EF.Functions.ILike(x.Tipo, pattern) ||
                EF.Functions.ILike(x.Observacion, pattern) ||
                EF.Functions.ILike(x.Referencia, pattern));
        }

        var total = await baseQuery.CountAsync(ct);
        if (total == 0)
            return new KardexSucursalPaginado([], 0, 1, pageSize, ordenarPor, direccion);

        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        if (page > totalPages) page = totalPages;

        var ordered = ordenarPor switch
        {
            "producto" => (asc
                ? baseQuery.OrderBy(x => x.Producto.ToLower())
                : baseQuery.OrderByDescending(x => x.Producto.ToLower()))
                .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            "tipo" => (asc
                ? baseQuery.OrderBy(x => x.Tipo)
                : baseQuery.OrderByDescending(x => x.Tipo))
                .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            "cantidad" => (asc
                ? baseQuery.OrderBy(x => x.Cantidad)
                : baseQuery.OrderByDescending(x => x.Cantidad))
                .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            "costo" => (asc
                ? baseQuery.OrderBy(x => x.CostoUnitario)
                : baseQuery.OrderByDescending(x => x.CostoUnitario))
                .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            _ => asc
                ? baseQuery.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
                : baseQuery.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
        };

        var rows = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new MovimientoKardexResumen(
                x.Id,
                x.ProductoId,
                x.Producto,
                x.Tipo,
                x.Cantidad,
                x.CostoUnitario,
                x.Referencia,
                x.Observacion,
                x.CreatedAt))
            .ToListAsync(ct);

        return new KardexSucursalPaginado(rows, total, page, pageSize, ordenarPor, direccion);
    }

    public async Task<MovimientosProductoPaginado> ConsultarMovimientosProductoAsync(FiltroMovimientosProducto filtro, CancellationToken ct)
    {
        var search = (filtro.Consulta ?? "").Trim();
        var tipoMovimiento = ReglasCatalogoProductos.NormalizarTipoMovimiento(filtro.TipoMovimiento);
        var pageSize = ReglasCatalogoProductos.NormalizarTamanoPagina(filtro.TamanoPagina);
        var ordenarPor = ReglasCatalogoProductos.NormalizarOrdenMovimientosProducto(filtro.OrdenarPor);
        var direccion = ReglasCatalogoProductos.NormalizarDireccion(filtro.Direccion, "desc");
        var asc = direccion == "asc";
        var page = Math.Max(1, filtro.Pagina);

        var baseQuery = MovimientosConMerma(db.MovimientosInventario.AsNoTracking()
            .Where(x => x.ProductoId == filtro.ProductoId && x.SucursalId == filtro.SucursalId))
            .Select(x => new { x.Movimiento.Id, x.Movimiento.Tipo, x.Movimiento.Cantidad, x.Movimiento.CostoUnitario,
                x.Movimiento.Referencia, x.Observacion, x.Movimiento.CreatedAt, x.Movimiento.ActorUid });

        if (tipoMovimiento == "Traslado")
            baseQuery = baseQuery.Where(x => x.Tipo == "TrasladoEntrada" || x.Tipo == "TrasladoSalida");
        else if (tipoMovimiento == "Produccion")
            baseQuery = baseQuery.Where(x => x.Tipo == "ProduccionEntrada" || x.Tipo == "ProduccionSalida");
        else if (tipoMovimiento.Length > 0)
            baseQuery = baseQuery.Where(x => EF.Functions.ILike(x.Tipo, tipoMovimiento));

        if (search.Length > 0)
        {
            var pattern = $"%{search}%";
            baseQuery = baseQuery.Where(x =>
                EF.Functions.ILike(x.Tipo, pattern) ||
                EF.Functions.ILike(x.Observacion ?? "", pattern) ||
                EF.Functions.ILike(x.Referencia ?? "", pattern));
        }

        var total = await baseQuery.CountAsync(ct);
        if (total == 0)
            return new MovimientosProductoPaginado([], 0, 1, pageSize, ordenarPor, direccion);

        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        if (page > totalPages) page = totalPages;

        var ordered = ordenarPor switch
        {
            "tipo" => (asc
                ? baseQuery.OrderBy(x => x.Tipo)
                : baseQuery.OrderByDescending(x => x.Tipo))
                .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            "cantidad" => (asc
                ? baseQuery.OrderBy(x => x.Cantidad)
                : baseQuery.OrderByDescending(x => x.Cantidad))
                .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
            _ => asc
                ? baseQuery.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
                : baseQuery.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
        };

        var rows = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new MovimientoResumen(
                x.CreatedAt,
                x.Tipo,
                x.Cantidad,
                x.CostoUnitario,
                x.Referencia,
                x.Observacion,
                x.ActorUid))
            .ToListAsync(ct);

        return new MovimientosProductoPaginado(rows, total, page, pageSize, ordenarPor, direccion);
    }

    private sealed class MovimientoConMotivo
    {
        public required InventarioMovimiento Movimiento { get; init; }
        public required string Observacion { get; init; }
    }

    private IQueryable<MovimientoConMotivo> MovimientosConMerma(IQueryable<InventarioMovimiento> movimientos) =>
        from movimiento in movimientos
        join item in db.CuentaMesaItems.AsNoTracking().Where(x => x.AccionConsumoCancelacion == "Merma")
            on movimiento.CuentaMesaItemId equals (long?)item.Id into cancelados
        from item in cancelados.DefaultIfEmpty()
        select new MovimientoConMotivo
        {
            Movimiento = movimiento,
            Observacion = movimiento.Tipo == "Venta" && item != null
                ? (movimiento.Observacion ?? "") + " · Merma por cancelación: " + item.CanceladoMotivo
                : movimiento.Observacion ?? ""
        };

    public async Task<ProductoResumen> CrearRapidoAsync(ProductoRapidoDatos data, string uid, string username, string role, CancellationToken ct)
    {
        var name = data.Nombre.Trim().ToUpperInvariant();
        if (name.Length is < 1 or > 200 || data.PrecioVenta <= 0 || data.PrecioVenta > 999999999999.99m ||
            decimal.Round(data.PrecioVenta, 2) != data.PrecioVenta || data.Cantidad is < 1 or > 1000000)
            throw new InvalidOperationException("Indica nombre, precio mayor a cero (máximo dos decimales) y unidades disponibles enteras.");

        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var opening = await db.AperturasCaja.FirstOrDefaultAsync(a => a.Id == data.AperturaId && a.SucursalId == data.SucursalId &&
            a.UsuarioUid == uid && a.Estado == "Abierto", ct);
        if (opening is null) throw new UnauthorizedAccessException("No hay un turno abierto autorizado para agregar un producto.");
        if (await db.Productos.AnyAsync(p => p.Nombre.Trim().ToLower() == name.ToLower(), ct))
            throw new InvalidOperationException("Ese producto ya existe. Búscalo en el catálogo; no se modificó su precio ni su inventario.");

        var now = DateTime.UtcNow;
        var quickCode = $"RAP-{Guid.NewGuid():N}".ToUpperInvariant();
        var product = new Producto
        {
            Id = Guid.NewGuid().ToString(), Nombre = name, Unidad = "Unidad", Categoria = "", Activo = true,
            Codigo = quickCode, CodigoBarras = quickCode, PrecioVenta = data.PrecioVenta, CostoUnitario = 0,
            StockMinimo = 0, Vendible = false, Tipo = "NoTransformado", UpdatedAt = now,
            CreatedByJson = JsonSerializer.Serialize(new { uid, username, origen = "alta-rapida-pos", sucursalId = data.SucursalId })
        };
        db.Productos.Add(product);
        // PostgreSQL requires the parent product row to exist before inventory rows
        // referencing it can be written. Keep both saves inside this transaction.
        await db.SaveChangesAsync(ct);
        var branchIds = await db.Sucursales.Select(s => s.Id).ToListAsync(ct);
        db.ProductosMenuSucursal.AddRange(branchIds.Select(branchId => new ProductoMenuSucursal
        {
            SucursalId = branchId,
            ProductoId = product.Id,
            Categoria = "",
            Vendible = branchId == data.SucursalId,
            ActualizadoPor = uid,
            ActualizadoAt = now
        }));
        db.ExistenciasInventario.Add(new InventarioExistencia { SucursalId = data.SucursalId, ProductoId = product.Id, Cantidad = data.Cantidad, UpdatedAt = now });
        db.MovimientosInventario.Add(new InventarioMovimiento { Id = Guid.NewGuid().ToString(), SucursalId = data.SucursalId,
            ProductoId = product.Id, Tipo = "Apertura", Cantidad = data.Cantidad, Referencia = opening.Id,
            Observacion = "Existencia física registrada al agregar producto rápido en caja", ActorUid = uid, CreatedAt = now });
        db.Bitacora.Add(new BitacoraEvento { UsuarioUid = uid, UsuarioNombre = username, Rol = role, SucursalId = data.SucursalId,
            Modulo = "POS", Accion = "Alta rápida", Entidad = "Producto", EntidadId = product.Id,
            Descripcion = $"Producto rápido agregado en caja: {name}", Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { product.Nombre, product.PrecioVenta, cantidad = data.Cantidad }), Ruta = "/pos", });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new ProductoResumen(product.Id, product.Nombre, product.Unidad, product.Categoria, product.Activo,
            product.Codigo!, product.CodigoBarras!, product.PrecioVenta, product.CostoUnitario, product.StockMinimo, true,
            product.Tipo, null, null, data.Cantidad);
    }

    private async Task ValidateRelations(ProductoDatos d, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(d.Categoria) && !await db.CategoriasProducto.AnyAsync(c => c.Activa && c.Nombre.Trim().ToLower() == d.Categoria.Trim().ToLower(), ct))
            throw new InvalidOperationException("Selecciona una categoría activa.");
        if (d.ProveedorId is not null && !await db.Proveedores.AnyAsync(p => p.Id == d.ProveedorId && p.Activo, ct))
            throw new InvalidOperationException("Selecciona un proveedor activo.");
        if (!string.IsNullOrWhiteSpace(d.AreaPreparacionId) && !await db.AreasPreparacion.AnyAsync(a => a.Id == d.AreaPreparacionId.Trim() && a.Activa, ct))
            throw new InvalidOperationException("Selecciona un área de preparación activa.");
        var mode = ReglasCocinaAreasImpresion.NormalizarModoImpresora(d.ImpresoraComandaModo, permitirVacio: true);
        var printer = ReglasCocinaAreasImpresion.NormalizarImpresora(d.ImpresoraComanda);
        ReglasCocinaAreasImpresion.ValidarConfiguracionImpresora(mode, printer, esObligatoriaCuandoNoEsNavegador: true);
    }
    private void AddAudit(string uid,string name,string role,string? branch,string? ip,string action,string id,object? before,object after) => db.Bitacora.Add(new BitacoraEvento
    {
        UsuarioUid=uid,UsuarioNombre=name,Rol=role,SucursalId=branch,Modulo="Inventario",Accion=action,Entidad="Producto",EntidadId=id,
        Descripcion=$"{action} producto: {((ProductoDatos)after).Nombre}",Resultado="Exitoso",
        DatosAnteriores=before is null?null:JsonSerializer.Serialize(before),DatosNuevos=JsonSerializer.Serialize(after),Ruta="/productos",Ip=ip
    });
    private void AddEvent(string uid,string name,string role,string? branch,string? ip,string module,string action,string entity,string id,string description,object? before,object after,string route) => db.Bitacora.Add(new BitacoraEvento
    {
        UsuarioUid=uid,UsuarioNombre=name,Rol=role,SucursalId=branch,Modulo=module,Accion=action,Entidad=entity,EntidadId=id,
        Descripcion=description,Resultado="Exitoso",DatosAnteriores=before is null?null:JsonSerializer.Serialize(before),
        DatosNuevos=JsonSerializer.Serialize(after),Ruta=route,Ip=ip
    });
    private static void Apply(Producto p, ProductoDatos d)
    {
        p.Nombre=d.Nombre.Trim().ToUpperInvariant();p.Unidad=d.Unidad.ToUpperInvariant();p.Categoria=d.Categoria.Trim().ToUpperInvariant();p.Codigo=d.Codigo.Trim().ToUpperInvariant();p.CodigoBarras=d.CodigoBarras;
        p.PrecioVenta=d.PrecioVenta;p.CostoUnitario=d.CostoUnitario;p.StockMinimo=d.StockMinimo;p.Vendible=d.Vendible;
        p.Activo=d.Activo;p.Tipo=d.Tipo;p.ProveedorId=d.ProveedorId;
        p.TiempoEstimadoMinutos = d.Tipo == "Insumo" ? null : d.TiempoEstimadoMinutos;
        p.RequiereCocina = d.Tipo != "Insumo" && (d.RequiereCocina || d.TiempoEstimadoMinutos is > 0);
        p.AreaPreparacionId = d.Tipo == "Insumo" || string.IsNullOrWhiteSpace(d.AreaPreparacionId) ? null : d.AreaPreparacionId.Trim();
        var mode = d.Tipo == "Insumo" ? "" : ReglasCocinaAreasImpresion.NormalizarModoImpresora(d.ImpresoraComandaModo, permitirVacio: true);
        p.ImpresoraComandaModo = mode;
        p.ImpresoraComanda = d.Tipo == "Insumo" || mode == "Navegador" || mode == "" ? "" : ReglasCocinaAreasImpresion.NormalizarImpresora(d.ImpresoraComanda);
    }
    private static ProductoDatos Snapshot(Producto p) => new(p.Nombre,p.Unidad,p.Categoria,p.Codigo??"",p.CodigoBarras??"",p.PrecioVenta,p.CostoUnitario,p.StockMinimo,p.Vendible,p.Activo,p.Tipo,p.ProveedorId,p.RequiereCocina,p.TiempoEstimadoMinutos,p.AreaPreparacionId,p.ImpresoraComanda??"",p.ImpresoraComandaModo??"");
}
