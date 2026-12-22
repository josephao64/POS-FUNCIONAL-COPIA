using System.Globalization;
using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ControlOperativo.Infrastructure.Persistence;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,admin,inventario")]
[Route("productos")]
public sealed class ProductosController(GestionarProductos productos, GestionarProveedores proveedores, GestionarRecetas recetas, ControlOperativoDbContext db) : Controller
{
    [Authorize(Roles = "superadmin,admin")]
    [HttpGet]
    public async Task<IActionResult> Index(
        string? sucursalId,
        string? q,
        string? tipo,
        string? categoria,
        string? estado,
        bool inventario = false,
        int pagina = 1,
        int tamano = ReglasCatalogoProductos.TamanoPaginaPorDefecto,
        string? orden = "nombre",
        string? dir = "asc",
        int kPagina = 1,
        int kTamano = ReglasCatalogoProductos.TamanoPaginaPorDefecto,
        string? kTipo = null,
        string? kOrden = "fecha",
        string? kDir = "desc",
        string? visibilidad = null,
        CancellationToken ct = default)
    {
        var (ok, err, branch, branches) = await ResolveBranchScopeAsync(sucursalId, false, ct);
        if (!ok) return err!;

        var tipoNorm = ReglasCatalogoProductos.NormalizarTipoProducto(tipo);
        var categoriaNorm = (categoria ?? "").Trim();
        var estadoNorm = ReglasCatalogoProductos.NormalizarEstado(estado);
        var visibilidadNorm = VisibilidadSucursalReglas.ResolverFiltro(visibilidad, branch);
        var consultaNorm = (q ?? "").Trim();

        CatalogoProductosPaginado? catalogo = null;
        IReadOnlyList<CategoriaOpcion> categorias = [];
        KardexSucursalPaginado? kardex = null;

        if (inventario)
        {
            kardex = await productos.ConsultarKardexSucursalAsync(
                new FiltroKardexSucursal(
                    branch,
                    consultaNorm,
                    ReglasCatalogoProductos.NormalizarTipoMovimiento(kTipo),
                    Math.Max(1, kPagina),
                    ReglasCatalogoProductos.NormalizarTamanoPagina(kTamano),
                    ReglasCatalogoProductos.NormalizarOrdenKardex(kOrden),
                    ReglasCatalogoProductos.NormalizarDireccion(kDir, "desc")),
                ct);
        }
        else
        {
            catalogo = await productos.ConsultarCatalogoAsync(
                new FiltroCatalogoProductos(
                    branch,
                    consultaNorm,
                    tipoNorm,
                    categoriaNorm,
                    estadoNorm,
                    true,
                    Math.Max(1, pagina),
                    ReglasCatalogoProductos.NormalizarTamanoPagina(tamano),
                    ReglasCatalogoProductos.NormalizarOrdenProductos(orden),
                    ReglasCatalogoProductos.NormalizarDireccion(dir, "asc"),
                    visibilidadNorm),
                ct);
            categorias = await CategoriasParaFiltroCatalogoAsync(branch, visibilidadNorm, categoriaNorm, ct);
        }

        return View(new ProductosIndexViewModel
        {
            Productos = catalogo?.Filas.Select(f => f.Producto).ToArray() ?? [],
            Sucursales = branches,
            Categorias = categorias,
            SucursalId = branch,
            Consulta = consultaNorm,
            IncluirInactivos = true,
            EsSuperadmin = User.IsInRole("superadmin"),
            TipoProducto = tipoNorm,
            Categoria = categoriaNorm,
            Estado = estadoNorm,
            Visibilidad = visibilidadNorm,
            Inventario = inventario,
            PendientesConfiguracion = catalogo?.PendientesConfiguracion ?? 0,
            Pagina = catalogo?.Pagina ?? 1,
            TamanoPagina = catalogo?.TamanoPagina ?? ReglasCatalogoProductos.TamanoPaginaPorDefecto,
            TotalProductos = catalogo?.TotalRegistros ?? 0,
            OrdenarPor = catalogo?.OrdenarPor ?? "nombre",
            Direccion = catalogo?.Direccion ?? "asc",
            Problemas = catalogo?.Filas.ToDictionary(f => f.Producto.Id, f => f.Problemas, StringComparer.Ordinal)
                ?? new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal),
            Movimientos = kardex?.Filas ?? [],
            KardexPagina = kardex?.Pagina ?? 1,
            KardexTamanoPagina = kardex?.TamanoPagina ?? ReglasCatalogoProductos.TamanoPaginaPorDefecto,
            KardexTotal = kardex?.TotalRegistros ?? 0,
            KardexTipoMovimiento = ReglasCatalogoProductos.NormalizarTipoMovimiento(kTipo),
            KardexOrdenarPor = kardex?.OrdenarPor ?? "fecha",
            KardexDireccion = kardex?.Direccion ?? "desc"
        });
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpGet("catalogo")]
    public async Task<IActionResult> Catalogo(
        string? sucursalId,
        string? q,
        string? tipo,
        string? categoria,
        string? estado,
        bool inventario = false,
        int pagina = 1,
        int tamano = ReglasCatalogoProductos.TamanoPaginaPorDefecto,
        string? orden = "nombre",
        string? dir = "asc",
        string? visibilidad = null,
        CancellationToken ct = default)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(sucursalId, true, ct);
        if (!ok) return err!;

        try
        {
            var categoriaNorm = (categoria ?? "").Trim();
            var visibilidadNorm = VisibilidadSucursalReglas.ResolverFiltro(visibilidad, branch);
            var res = await productos.ConsultarCatalogoAsync(
                new FiltroCatalogoProductos(
                    branch,
                    (q ?? "").Trim(),
                    ReglasCatalogoProductos.NormalizarTipoProducto(tipo),
                    categoriaNorm,
                    ReglasCatalogoProductos.NormalizarEstado(estado),
                    true,
                    Math.Max(1, pagina),
                    ReglasCatalogoProductos.NormalizarTamanoPagina(tamano),
                    ReglasCatalogoProductos.NormalizarOrdenProductos(orden),
                    ReglasCatalogoProductos.NormalizarDireccion(dir, "asc"),
                    visibilidadNorm),
                ct);
            var categoriasDisponibles = await CategoriasParaFiltroCatalogoAsync(branch, visibilidadNorm, categoriaNorm, ct);

            var inv = CultureInfo.InvariantCulture;
            var totalPaginas = Math.Max(1, (int)Math.Ceiling(res.TotalRegistros / (double)res.TamanoPagina));
            var desdeRegistro = res.TotalRegistros == 0 ? 0 : ((res.Pagina - 1) * res.TamanoPagina) + 1;
            var hastaRegistro = res.TotalRegistros == 0 ? 0 : Math.Min(res.TotalRegistros, res.Pagina * res.TamanoPagina);

            return Json(new
            {
                ok = true,
                catalogo = new
                {
                    filas = res.Filas.Select(f =>
                    {
                        var p = f.Producto;
                        return new
                        {
                            id = p.Id,
                            nombre = p.Nombre,
                            categoria = p.Categoria,
                            codigo = p.Codigo,
                            grupoId = p.GrupoId,
                            grupoNombre = p.GrupoNombre,
                            presentacionNombre = p.PresentacionNombre,
                            tiempoEstimadoMinutos = p.TiempoEstimadoMinutos,
                            esSolicitud = f.EsSolicitud,
                            tipo = p.Tipo,
                            tipoTexto = p.Tipo switch { "NoTransformado" => "Directo", "Transformado" => "Preparado", _ => "Insumo" },
                            unidad = p.Unidad,
                            precioTexto = p.Tipo == "Insumo"
                                ? string.Format(inv, "Costo Q {0:N2}", p.CostoUnitario)
                                : string.Format(inv, "Q {0:N2}", p.PrecioVenta),
                            precioDeSucursal = p.PrecioDeSucursal,
                            activo = p.Activo,
                            visibleEnSucursal = p.VisibleEnSucursal,
                            categoriaOcultaPos = p.CategoriaOcultaPos,
                            proveedorTexto = p.Tipo == "Transformado" ? "—" : (p.ProveedorNombre ?? "Sin proveedor"),
                            problemas = f.Problemas,
                            existenciaTexto = p.Existencia.ToString("0.###", inv),
                            stockBajo = p.Tipo != "Transformado" && p.Existencia <= p.StockMinimo,
                            esInsumoStockBajo = p.Tipo == "Insumo" && p.Existencia <= p.StockMinimo,
                            editUrl = Url.Action(nameof(Editar), new { id = p.Id }),
                            editLabel = f.EsSolicitud ? "Configurar" : "Editar",
                            stockUrl = Url.Action(nameof(Inventario), new { id = p.Id, sucursalId = branch }),
                            stockLabel = inventario ? "Historial" : "Stock"
                        };
                    }),
                    totalRegistros = res.TotalRegistros,
                    pagina = res.Pagina,
                    tamanoPagina = res.TamanoPagina,
                    totalPaginas,
                    desdeRegistro,
                    hastaRegistro,
                    pendientesConfiguracion = res.PendientesConfiguracion,
                    ordenarPor = res.OrdenarPor,
                    direccion = res.Direccion,
                    inventario,
                    sucursalId = branch,
                    visibilidad = visibilidadNorm,
                    categoriasDisponibles = categoriasDisponibles.Select(c => c.Nombre).ToArray()
                }
            });
        }
        catch (Exception)
        {
            return StatusCode(503, new { ok = false, error = "No se pudo consultar el catálogo de productos en este momento. Intenta de nuevo." });
        }
    }

    private async Task<IReadOnlyList<CategoriaOpcion>> CategoriasParaFiltroCatalogoAsync(
        string branch, string visibilidad, string categoriaSeleccionada, CancellationToken ct)
    {
        var todas = await productos.CategoriasAsync(ct);
        if (!VisibilidadSucursalReglas.EsSucursalConcreta(branch) || visibilidad != VisibilidadSucursalReglas.Habilitados)
            return todas;
        var visCtx = await productos.ObtenerVisibilidadSucursalAsync(branch, ct);
        if (visCtx is null || visCtx.CategoriasOcultasPos.Count == 0) return todas;
        return todas
            .Where(c => !visCtx.CategoriasOcultasPos.Contains(c.Nombre.Trim())
                || string.Equals(c.Nombre.Trim(), categoriaSeleccionada, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpGet("kardex")]
    public async Task<IActionResult> Kardex(
        string? sucursalId,
        string? q,
        string? kTipo,
        int kPagina = 1,
        int kTamano = ReglasCatalogoProductos.TamanoPaginaPorDefecto,
        string? kOrden = "fecha",
        string? kDir = "desc",
        CancellationToken ct = default)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(sucursalId, true, ct);
        if (!ok) return err!;

        try
        {
            var res = await productos.ConsultarKardexSucursalAsync(
                new FiltroKardexSucursal(
                    branch,
                    (q ?? "").Trim(),
                    ReglasCatalogoProductos.NormalizarTipoMovimiento(kTipo),
                    Math.Max(1, kPagina),
                    ReglasCatalogoProductos.NormalizarTamanoPagina(kTamano),
                    ReglasCatalogoProductos.NormalizarOrdenKardex(kOrden),
                    ReglasCatalogoProductos.NormalizarDireccion(kDir, "desc")),
                ct);

            var inv = CultureInfo.InvariantCulture;
            var totalPaginas = Math.Max(1, (int)Math.Ceiling(res.TotalRegistros / (double)res.TamanoPagina));
            var desdeRegistro = res.TotalRegistros == 0 ? 0 : ((res.Pagina - 1) * res.TamanoPagina) + 1;
            var hastaRegistro = res.TotalRegistros == 0 ? 0 : Math.Min(res.TotalRegistros, res.Pagina * res.TamanoPagina);

            return Json(new
            {
                ok = true,
                kardex = new
                {
                    filas = res.Filas.Select(m => new
                    {
                        id = m.Id,
                        productoId = m.ProductoId,
                        fechaTexto = m.CreatedAt.AddHours(-6).ToString("dd/MM/yyyy HH:mm", inv),
                        producto = m.Producto,
                        tipo = m.Tipo,
                        cantidadTexto = m.Cantidad.ToString("+0.###;-0.###;0", inv),
                        esNegativo = m.Cantidad < 0,
                        costoTexto = string.Format(inv, "Q {0:N4}", m.CostoUnitario),
                        motivoTexto = string.IsNullOrWhiteSpace(m.Observacion) ? m.Referencia : m.Observacion,
                        abrirUrl = Url.Action(nameof(Inventario), new { id = m.ProductoId, sucursalId = branch })
                    }),
                    totalRegistros = res.TotalRegistros,
                    pagina = res.Pagina,
                    tamanoPagina = res.TamanoPagina,
                    totalPaginas,
                    desdeRegistro,
                    hastaRegistro,
                    ordenarPor = res.OrdenarPor,
                    direccion = res.Direccion
                }
            });
        }
        catch (Exception)
        {
            return StatusCode(503, new { ok = false, error = "No se pudieron consultar los movimientos del kardex en este momento. Intenta de nuevo." });
        }
    }

    private async Task<(bool ok, IActionResult? error, string branch, IReadOnlyList<SucursalOpcion> branches)> ResolveBranchScopeAsync(
        string? sucursalId, bool jsonError, CancellationToken ct)
    {
        var isSuper = User.IsInRole("superadmin");
        var branches = await productos.SucursalesAsync(ct);
        if (!isSuper)
        {
            var ownBranch = User.FindFirst("sucursal_id")?.Value;
            if (string.IsNullOrWhiteSpace(ownBranch)) return (false, Forbid(), "", branches);
            if (!string.IsNullOrWhiteSpace(sucursalId) && sucursalId.Trim() != ownBranch)
                return (false, Forbid(), "", branches);
            return (true, null, ownBranch, branches.Where(x => x.Id == ownBranch).ToArray());
        }

        var requested = (sucursalId ?? "").Trim();
        if (!string.IsNullOrEmpty(requested) && requested != "all" && branches.All(x => x.Id != requested))
        {
            IActionResult notFound = jsonError
                ? NotFound(new { ok = false, error = "Sucursal no encontrada." })
                : NotFound();
            return (false, notFound, "", branches);
        }

        var branch = string.IsNullOrEmpty(requested) || requested == "all"
            ? "all"
            : requested;
        if (string.IsNullOrWhiteSpace(branch)) return (false, Forbid(), "", branches);
        return (true, null, branch, branches);
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpGet("categorias")]
    public async Task<IActionResult> Categorias(
        string? q,
        string? estado = null,
        int pagina = 1,
        int tamano = ReglasCatalogoProductos.TamanoPaginaPorDefecto,
        string? orden = "nombre",
        string? dir = "asc",
        string? sucursalId = null,
        CancellationToken ct = default)
    {
        var (ok, err, branch, branches) = await ResolveBranchScopeAsync(sucursalId, false, ct);
        if (!ok) return err!;

        var consultaNorm = (q ?? "").Trim();
        var estadoNorm = ReglasCatalogoProductos.NormalizarEstadoCategoria(estado);
        var res = await productos.ConsultarCategoriasAsync(
            new FiltroCategoriasAdministracion(
                consultaNorm,
                estadoNorm,
                Math.Max(1, pagina),
                ReglasCatalogoProductos.NormalizarTamanoPagina(tamano),
                ReglasCatalogoProductos.NormalizarOrdenCategorias(orden),
                ReglasCatalogoProductos.NormalizarDireccion(dir, "asc"), branch),
            ct);

        return View(new CategoriaAdministracionViewModel
        {
            Sucursales = branches,
            Categorias = res.Filas,
            Consulta = consultaNorm,
            Estado = estadoNorm,
            Pagina = res.Pagina,
            TamanoPagina = res.TamanoPagina,
            TotalRegistros = res.TotalRegistros,
            TotalActivas = res.TotalActivas,
            TotalInactivas = res.TotalInactivas,
            OrdenarPor = res.OrdenarPor,
            Direccion = res.Direccion,
            SucursalId = branch
        });
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpGet("categorias/lista")]
    public async Task<IActionResult> ListaCategorias(
        string? q,
        string? estado = null,
        int pagina = 1,
        int tamano = ReglasCatalogoProductos.TamanoPaginaPorDefecto,
        string? orden = "nombre",
        string? dir = "asc",
        string? sucursalId = null,
        CancellationToken ct = default)
    {
        try
        {
            var (ok, err, branch, _) = await ResolveBranchScopeAsync(sucursalId, true, ct);
            if (!ok) return err!;
            var res = await productos.ConsultarCategoriasAsync(
                new FiltroCategoriasAdministracion(
                    (q ?? "").Trim(),
                    ReglasCatalogoProductos.NormalizarEstadoCategoria(estado),
                    Math.Max(1, pagina),
                    ReglasCatalogoProductos.NormalizarTamanoPagina(tamano),
                    ReglasCatalogoProductos.NormalizarOrdenCategorias(orden),
                    ReglasCatalogoProductos.NormalizarDireccion(dir, "asc"), branch),
                ct);

            var totalPaginas = Math.Max(1, (int)Math.Ceiling(res.TotalRegistros / (double)res.TamanoPagina));
            var desdeRegistro = res.TotalRegistros == 0 ? 0 : ((res.Pagina - 1) * res.TamanoPagina) + 1;
            var hastaRegistro = res.TotalRegistros == 0 ? 0 : Math.Min(res.TotalRegistros, res.Pagina * res.TamanoPagina);

            return Json(new
            {
                ok = true,
                categorias = new
                {
                    filas = res.Filas.Select(c => new
                    {
                        id = c.Id,
                        nombre = c.Nombre,
                        activa = c.Activa,
                        visiblePos = c.VisiblePos,
                        productosAsociados = c.ProductosAsociados
                    }),
                    totalRegistros = res.TotalRegistros,
                    totalActivas = res.TotalActivas,
                    totalInactivas = res.TotalInactivas,
                    pagina = res.Pagina,
                    tamanoPagina = res.TamanoPagina,
                    totalPaginas,
                    desdeRegistro,
                    hastaRegistro,
                    ordenarPor = res.OrdenarPor,
                    direccion = res.Direccion
                }
            });
        }
        catch (Exception)
        {
            return StatusCode(503, new { ok = false, error = "No se pudieron consultar las categorías en este momento. Intenta de nuevo." });
        }
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpPost("categorias/{id}/visibilidad-pos")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VisibilidadPos(string id, string sucursalId, bool? visible, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sucursalId) || sucursalId == "all" || visible is null) return BadRequest();
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(sucursalId, true, ct);
        if (!ok) return err!;
        if (!await db.CategoriasProducto.AnyAsync(c => c.Id == id, ct)) return NotFound();
        if (visible.Value)
            await db.CategoriasOcultasPos.Where(o => o.SucursalId == branch && o.CategoriaId == id).ExecuteDeleteAsync(ct);
        else
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO categorias_ocultas_pos (sucursal_id, categoria_id) VALUES ({branch}, {id}) ON CONFLICT DO NOTHING", ct);
        return Json(new { ok = true });
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpPost("categorias")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearCategoriaAdministracion(CategoriaMenuForm model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            const string msg = "Ingresa un nombre de categoría de hasta 80 caracteres.";
            if (WantsJson) return BadRequest(new { ok = false, error = msg });
            TempData["Error"] = msg;
        }
        else
        {
            try
            {
                await productos.CrearCategoriaAsync(model.Nombre, ActorUid(), User.Identity?.Name ?? "", Role(), Branch(), HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
                const string msg = "Categoría creada y disponible para productos y menú POS.";
                if (WantsJson) return Json(new { ok = true, message = msg });
                TempData["Success"] = msg;
            }
            catch (InvalidOperationException e)
            {
                if (WantsJson) return BadRequest(new { ok = false, error = e.Message });
                TempData["Error"] = e.Message;
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                const string msg = "Ya existe una categoría con ese nombre.";
                if (WantsJson) return BadRequest(new { ok = false, error = msg });
                TempData["Error"] = msg;
            }
        }
        return RedirectToAction(nameof(Categorias), new { q = model.Consulta, estado = model.Estado, sucursalId = model.SucursalId });
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpPost("categorias/{id}/editar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditarCategoriaAdministracion(string id, CategoriaMenuForm model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            const string msg = "Ingresa un nombre de categoría de hasta 80 caracteres.";
            if (WantsJson) return BadRequest(new { ok = false, error = msg });
            TempData["Error"] = msg;
        }
        else
        {
            try
            {
                if (!await productos.RenombrarCategoriaAsync(id, model.Nombre, ActorUid(), User.Identity?.Name ?? "", Role(), Branch(), HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
                {
                    if (WantsJson) return NotFound(new { ok = false, error = "Categoría no encontrada." });
                    return NotFound();
                }
                const string msg = "Categoría actualizada.";
                if (WantsJson) return Json(new { ok = true, message = msg });
                TempData["Success"] = msg;
            }
            catch (InvalidOperationException e)
            {
                if (WantsJson) return BadRequest(new { ok = false, error = e.Message });
                TempData["Error"] = e.Message;
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                const string msg = "Ya existe una categoría con ese nombre.";
                if (WantsJson) return BadRequest(new { ok = false, error = msg });
                TempData["Error"] = msg;
            }
        }
        return RedirectToAction(nameof(Categorias), new { q = model.Consulta, estado = model.Estado, sucursalId = model.SucursalId });
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpPost("categorias/{id}/estado")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CambiarEstadoCategoria(string id, bool activa, string? q, string? estado = null, string? sucursalId = null, CancellationToken ct = default)
    {
        try
        {
            var changed = activa
                ? await productos.ActivarCategoriaAsync(id, ActorUid(), User.Identity?.Name ?? "", Role(), Branch(), HttpContext.Connection.RemoteIpAddress?.ToString(), ct)
                : await productos.DesactivarCategoriaAsync(id, ActorUid(), User.Identity?.Name ?? "", Role(), Branch(), HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
            if (!changed)
            {
                if (WantsJson) return NotFound(new { ok = false, error = "Categoría no encontrada." });
                return NotFound();
            }
            var msg = activa ? "Categoría activada y disponible en productos y POS." : "Categoría desactivada.";
            if (WantsJson) return Json(new { ok = true, message = msg });
            TempData["Success"] = msg;
        }
        catch (InvalidOperationException e)
        {
            if (WantsJson) return BadRequest(new { ok = false, error = e.Message });
            TempData["Error"] = e.Message;
        }
        return RedirectToAction(nameof(Categorias), new { q, estado, sucursalId });
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpPost("categorias/{id}/eliminar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EliminarCategoriaAdministracion(string id, string? q, string? estado = null, string? sucursalId = null, CancellationToken ct = default)
    {
        try
        {
            if (!await productos.EliminarCategoriaAsync(id, ActorUid(), User.Identity?.Name ?? "", Role(), Branch(), HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
            {
                if (WantsJson) return NotFound(new { ok = false, error = "Categoría no encontrada." });
                return NotFound();
            }
            const string msg = "Categoría eliminada.";
            if (WantsJson) return Json(new { ok = true, message = msg });
            TempData["Success"] = msg;
        }
        catch (InvalidOperationException e)
        {
            if (WantsJson) return BadRequest(new { ok = false, error = e.Message });
            TempData["Error"] = e.Message;
        }
        return RedirectToAction(nameof(Categorias), new { q, estado, sucursalId });
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpGet("menu-pos")]
    public async Task<IActionResult> MenuPos(string? sucursalId, string? q, [FromServices] ICocinaConfiguracionRepository cocinaConfig, string? visibilidad = null, CancellationToken ct = default)
    {
        var branches = await productos.SucursalesAsync(ct);
        var branch = ResolveBranch(sucursalId);
        if (branch is null) return Forbid();
        if (branch == "all") return View("SeleccionarSucursal", branches);
        if (!branches.Any(s => s.Id == branch)) return NotFound();
        var kitchenCfg = await cocinaConfig.ObtenerAsync(branch, ct);
        var branchPosCfg = await db.Sucursales.AsNoTracking()
            .Where(x => x.Id == branch)
            .Select(x => new { x.MostrarGuiasPos, x.PermitirVentaSinExistenciasPos })
            .SingleAsync(ct);
        ViewData["MostrarGuiasPos"] = branchPosCfg.MostrarGuiasPos;
        ViewData["PermitirVentaSinExistenciasPos"] = branchPosCfg.PermitirVentaSinExistenciasPos;
        var hiddenCats = (await db.NombresCategoriasOcultasPosAsync(branch, ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var visibilidadNorm = VisibilidadSucursalReglas.ResolverFiltro(visibilidad, branch);
        return View(new MenuPosViewModel
        {
            SucursalId = branch,
            Consulta = q ?? "",
            Visibilidad = visibilidadNorm,
            CategoriasOcultasPos = hiddenCats,
            SonidoCocinaActivo = kitchenCfg.SonidoNuevaOrden,
            Productos = await productos.ListarMenuSucursalAsync(branch, "", ct),
            Categorias = await productos.CategoriasMenuAsync(branch, ct),
            Sucursales = branches
        });
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpGet("menu-pos/items")]
    public async Task<IActionResult> ItemsMenu(string sucursalId, string[] ids, string modo, CancellationToken ct)
    {
        var branch = ResolveBranch(sucursalId);
        if (branch is null || branch != sucursalId) return Forbid();
        if (ids.Length is < 1 or > 36 || modo is not ("grid" or "table")) return BadRequest();
        var branches = await productos.SucursalesAsync(ct);
        if (!branches.Any(s => s.Id == branch)) return NotFound();
        var items = (await productos.LeerItemsMenuAsync(branch, ids, ct)).ToDictionary(p => p.Id);
        var hiddenCats = (await db.NombresCategoriasOcultasPosAsync(branch, ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        ViewData["MenuMode"] = modo;
        return PartialView("_MenuPosItems", new MenuPosViewModel
        {
            SucursalId = branch,
            Sucursales = branches,
            Categorias = await productos.CategoriasMenuAsync(branch, ct),
            CategoriasOcultasPos = hiddenCats,
            Productos = ids.Distinct().Where(items.ContainsKey).Select(id => items[id]).ToArray()
        });
    }

    private async Task<IActionResult> ResultadoProductoMenu(string id, string branch, string? query, CancellationToken ct)
    {
        if (Request.Headers.Accept.ToString() != "application/json")
            return RedirectToAction(nameof(MenuPos), new { sucursalId = branch, q = query });

        if (TempData["Error"] is string error) return UnprocessableEntity(new { message = error });
        var message = TempData["Success"] as string;
        var hiddenNames = (await db.NombresCategoriasOcultasPosAsync(branch, ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var raw = await (from p in db.Productos.AsNoTracking().Where(p => p.Id == id)
                         join menu in db.ProductosMenuSucursal.AsNoTracking().Where(m => m.SucursalId == branch)
                             on p.Id equals menu.ProductoId into menus
                         from menu in menus.DefaultIfEmpty()
                         select new
                         {
                             p.Activo,
                             Tipo = p.Tipo ?? "NoTransformado",
                             CategoriaGlobal = p.Categoria ?? "",
                             CategoriaMenu = menu == null ? "" : (menu.Categoria ?? ""),
                             VendibleGlobal = p.Vendible,
                             TieneMenu = menu != null,
                             VendibleMenu = menu != null && menu.Vendible,
                             DisponibleMenu = menu == null || menu.Disponible,
                             OrdenMenu = menu == null ? 0 : menu.Orden,
                             PrecioVenta = (menu == null ? null : menu.PrecioVenta) ?? p.PrecioVenta,
                             PrecioDeSucursal = menu != null && menu.PrecioVenta.HasValue
                         }).SingleOrDefaultAsync(ct);
        if (raw is null) return NotFound();
        var vendible = raw.Activo && raw.Tipo != "Insumo" && (raw.TieneMenu ? raw.VendibleMenu : raw.VendibleGlobal);
        var categoriaOcultaPos = raw.Tipo != "Insumo" &&
            VisibilidadSucursalReglas.EsCategoriaOcultaEnSucursal(raw.CategoriaGlobal, raw.CategoriaMenu, hiddenNames);
        var visibleEnSucursal = raw.Tipo == "Insumo"
            ? raw.Activo
            : (vendible && raw.DisponibleMenu && !categoriaOcultaPos);
        return Json(new
        {
            Categoria = raw.CategoriaMenu,
            Vendible = vendible,
            raw.DisponibleMenu,
            CategoriaOcultaPos = categoriaOcultaPos,
            VisibleEnSucursal = visibleEnSucursal,
            raw.OrdenMenu,
            raw.PrecioVenta,
            raw.PrecioDeSucursal,
            message
        });
    }

    [HttpPost("menu-pos/categorias")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearCategoria(CategoriaMenuForm model, CancellationToken ct)
    {
        return await GuardarCategoriaDeSucursal(null, model.Nombre, model.Orden, model.SucursalId, model.Consulta, ct);
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpPost("menu-pos/categorias/{id}/editar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RenombrarCategoria(string id, CategoriaMenuForm model, CancellationToken ct)
    {
        return await GuardarCategoriaDeSucursal(id, model.Nombre, model.Orden, model.SucursalId, model.Consulta, ct);
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpPost("menu-pos/categorias/{id}/desactivar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DesactivarCategoria(string id, string sucursalId, string? q, CancellationToken ct)
    {
        return await GuardarCategoriaDeSucursal(id, null, 0, sucursalId, q, ct);
    }

    private async Task<IActionResult> GuardarCategoriaDeSucursal(string? id, string? nombre, int orden, string sucursalId, string? q, CancellationToken ct)
    {
        var branch = ResolveBranch(sucursalId);
        if (branch is null || !(await productos.SucursalesAsync(ct)).Any(s => s.Id == branch)) return NotFound();
        if (!ModelState.IsValid) TempData["Error"] = "Revisa el nombre y el orden de la categoría.";
        else try
        {
            if (!await productos.GuardarCategoriaMenuAsync(branch, id, nombre, orden, ActorUid(), User.Identity?.Name ?? "", Role(),
                    HttpContext.Connection.RemoteIpAddress?.ToString(), ct)) return NotFound();
            TempData["Success"] = nombre is null ? "Categoría retirada del menú." : "Categoría guardada en esta sucursal.";
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(MenuPos), new { sucursalId = branch, q });
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpPost("menu-pos/{id}/configuracion")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfigurarProductoMenu(string id, string sucursalId, string? consulta, int orden, bool disponible, CancellationToken ct)
    {
        var branch = ResolveBranch(sucursalId);
        if (branch is null || !(await productos.SucursalesAsync(ct)).Any(s => s.Id == branch)) return NotFound();
        if (!ModelState.IsValid) TempData["Error"] = "Revisa el orden y la disponibilidad del producto.";
        else try
        {
            if (!await productos.ConfigurarProductoMenuAsync(branch, id, orden, disponible, ActorUid(), User.Identity?.Name ?? "",
                    Role(), HttpContext.Connection.RemoteIpAddress?.ToString(), ct)) return NotFound();
            TempData["Success"] = "Configuración guardada en esta sucursal.";
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return await ResultadoProductoMenu(id, branch, consulta, ct);
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpPost("menu-pos/{id}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ActualizarMenu(string id, ProductoMenuForm model, CancellationToken ct)
    {
        var selectedBranch = ResolveBranch(model.SucursalId);
        if (selectedBranch != model.SucursalId) return Forbid();
        if (selectedBranch is null || selectedBranch == "all") return BadRequest("Selecciona una sucursal válida.");
        if (User.IsInRole("superadmin") && !(await productos.SucursalesAsync(ct)).Any(x => x.Id == selectedBranch)) return BadRequest("La sucursal seleccionada no existe o está inactiva.");
        model.SucursalId = selectedBranch;
        try { if (!await productos.ActualizarMenuAsync(id, model.Categoria ?? "", model.Vendible, ActorUid(), User.Identity?.Name ?? "", Role(), selectedBranch, HttpContext.Connection.RemoteIpAddress?.ToString(), ct)) return NotFound(); TempData["Success"] = "Producto actualizado en el menú de esta sucursal."; }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        catch (Exception ex) when (ex is DbUpdateException or System.Data.Common.DbException)
        {
            return StatusCode(503, new { message = "No se pudo confirmar el cambio. Recarga el menú de la sucursal antes de reintentar." });
        }
        return await ResultadoProductoMenu(id, selectedBranch, model.Consulta, ct);
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpPost("menu-pos/acciones-masivas")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AplicarAccionMasivaMenu([FromBody] AccionMasivaMenuForm model, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest(new { message = "La selección enviada no es válida." });
        var branch = ResolveBranch(model.SucursalId);
        if (branch != model.SucursalId) return Forbid();
        var branches = await productos.SucursalesAsync(ct);
        if (branch is null || branch == "all" || !branches.Any(s => s.Id == branch))
            return BadRequest(new { message = "Selecciona una sucursal válida antes de modificar su menú." });

        try
        {
            var updated = await productos.AplicarAccionMasivaMenuAsync(branch, model.ProductoIds, model.Accion,
                model.Categoria, ActorUid(), User.Identity?.Name ?? "", Role(),
                HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
            var saved = await productos.LeerItemsMenuAsync(branch, model.ProductoIds.ToArray(), ct);
            var items = saved.Select(p => new { p.Id, p.Categoria, p.Vendible, p.CategoriaOcultaPos, p.VisibleEnSucursal, p.DisponibleMenu });
            return Json(new { ok = true, updated, items, message = $"Se actualizaron {updated} productos en esta sucursal." });
        }
        catch (Exception ex) when (ex is DbUpdateException or System.Data.Common.DbException)
        {
            return StatusCode(503, new { message = "No se pudo confirmar el cambio. Recarga el menú de la sucursal antes de reintentar." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpPost("menu-pos/{id}/precio")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AsignarPrecioMenu(string id, PrecioMenuForm model, CancellationToken ct)
    {
        var selectedBranch = ResolveBranch(model.SucursalId);
        if (selectedBranch is null || selectedBranch == "all") return BadRequest("Selecciona una sucursal válida.");
        if (User.IsInRole("superadmin") && !(await productos.SucursalesAsync(ct)).Any(x => x.Id == selectedBranch)) return BadRequest("La sucursal seleccionada no existe o está inactiva.");
        if (!ModelState.IsValid) { TempData["Error"] = "Indica un precio válido para esta sucursal."; return await ResultadoProductoMenu(id, selectedBranch, model.Consulta, ct); }
        try
        {
            if (!await productos.AsignarPrecioMenuAsync(id, model.Precio, ActorUid(), User.Identity?.Name ?? "", Role(), selectedBranch, HttpContext.Connection.RemoteIpAddress?.ToString(), ct)) return NotFound();
            TempData["Success"] = "El precio quedó guardado solo para esta sucursal.";
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return await ResultadoProductoMenu(id, selectedBranch, model.Consulta, ct);
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpPost("menu-pos/{id}/precio/restablecer")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RestablecerPrecioMenu(string id, ProductoMenuForm model, CancellationToken ct)
    {
        var selectedBranch = ResolveBranch(model.SucursalId);
        if (selectedBranch is null || selectedBranch == "all") return BadRequest("Selecciona una sucursal válida.");
        if (User.IsInRole("superadmin") && !(await productos.SucursalesAsync(ct)).Any(x => x.Id == selectedBranch)) return BadRequest("La sucursal seleccionada no existe o está inactiva.");
        try
        {
            if (!await productos.RestablecerPrecioMenuAsync(id, ActorUid(), User.Identity?.Name ?? "", Role(), selectedBranch, HttpContext.Connection.RemoteIpAddress?.ToString(), ct)) return NotFound();
            TempData["Success"] = "El producto vuelve a usar el precio global en esta sucursal.";
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return await ResultadoProductoMenu(id, selectedBranch, model.Consulta, ct);
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpPost("menu-pos/{id}/precio/global")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> FijarPrecioGlobalMenu(string id, ProductoMenuForm model, CancellationToken ct)
    {
        var selectedBranch = ResolveBranch(model.SucursalId);
        if (selectedBranch is null || selectedBranch == "all") return BadRequest("Selecciona una sucursal válida.");
        if (User.IsInRole("superadmin") && !(await productos.SucursalesAsync(ct)).Any(x => x.Id == selectedBranch)) return BadRequest("La sucursal seleccionada no existe o está inactiva.");
        try
        {
            if (!await productos.FijarPrecioGlobalDesdeSucursalAsync(id, ActorUid(), User.Identity?.Name ?? "", Role(), selectedBranch, HttpContext.Connection.RemoteIpAddress?.ToString(), ct)) return NotFound();
            TempData["Success"] = "El precio de esta sucursal ahora es el precio global del producto.";
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return await ResultadoProductoMenu(id, selectedBranch, model.Consulta, ct);
    }

    [HttpGet("nuevo")]
    public async Task<IActionResult> Nuevo(string? tipoProducto, string? sucursalId, CancellationToken ct) =>
        ProductForm(await FormModel(null, ct, tipoProducto, sucursalId));

    [HttpPost("nuevo")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Nuevo(ProductoFormViewModel model, CancellationToken ct)
    {
        var foto = await ProcesarFoto(model, ct);
        await ValidateForm(model, ct);
        if (!ModelState.IsValid) return ProductForm(await FormModel(model, ct));
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var productId = await productos.CrearAsync(ToData(model), ActorUid(), User.Identity?.Name ?? "", Role(), Branch(), HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
            model.Id = productId;
            await GuardarVisibilidadSucursalesAsync(productId, model, esNuevo: true, ct);
            if (model.Tipo == "Transformado") await SaveRecipe(model, productId, ct);
            await GuardarFoto(model.Id!, foto, model.QuitarFoto, ct);
            await tx.CommitAsync(ct);
            TempData["Success"] = $"Producto {model.Nombre} guardado.";
            if (ProductModal) return Json(new { ok = true });
            return RedirectToAction(nameof(Index), new { tipo = model.Tipo });
        }
        catch (InvalidOperationException e) { ModelState.AddModelError(string.Empty,e.Message); return ProductForm(await FormModel(model,ct)); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { ModelState.AddModelError(nameof(model.Nombre),"El nombre o código ya pertenece a otro producto.");return ProductForm(await FormModel(model,ct)); }
    }

    [HttpGet("{id}/editar")]
    public async Task<IActionResult> Editar(string id, CancellationToken ct)
    {
        var product = await productos.ObtenerAsync(id,"all",ct);
        if (product is null) return NotFound();
        var model = new ProductoFormViewModel
        {
            Id=product.Id,Nombre=product.Nombre,Unidad=product.Unidad,Categoria=product.Categoria,Codigo=product.Codigo,
            CodigoBarras=product.CodigoBarras,PrecioVenta=product.PrecioVenta,CostoUnitario=product.CostoUnitario,
            StockMinimo=product.StockMinimo,Vendible=product.Vendible,Activo=product.Activo,Tipo=product.Tipo,ProveedorId=product.ProveedorId,
            RequiereCocina=product.RequiereCocina,TiempoEstimadoMinutos=product.TiempoEstimadoMinutos,
            AreaPreparacionId=product.AreaPreparacionId,ImpresoraComanda=product.ImpresoraComanda,ImpresoraComandaModo=product.ImpresoraComandaModo
        };
        if (product.Tipo == "Transformado")
        {
            var recipe = (await recetas.ListarAsync(ct)).FirstOrDefault(x => x.ProductoId == id);
            if (recipe is not null)
            {
                model.Rendimiento=recipe.Rendimiento;model.ModoConsumo=recipe.ModoConsumo;model.RecetaActiva=recipe.Activa;
                model.PendientesTexto=string.Join(Environment.NewLine,recipe.Pendientes);
                model.Ingredientes=recipe.Ingredientes.Select(x=>new IngredienteRecetaFormModel{ProductoId=x.ProductoId,Cantidad=x.Cantidad,EsOpcional=x.EsOpcional,ModalidadConsumo=x.ModalidadConsumo,DestinoCombo=x.DestinoCombo??""}).ToList();
            }
        }
        return ProductForm(await FormModel(model,ct));
    }

    [HttpPost("{id}/editar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Editar(string id, ProductoFormViewModel model, CancellationToken ct)
    {
        var foto = await ProcesarFoto(model, ct);
        await ValidateForm(model,ct);
        if (!ModelState.IsValid) { model.Id=id;return ProductForm(await FormModel(model,ct)); }
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            if (!await productos.ActualizarAsync(id,ToData(model),ActorUid(),User.Identity?.Name??"",Role(),Branch(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct)) return NotFound();
            model.Id=id;
            await GuardarVisibilidadSucursalesAsync(id, model, esNuevo: false, ct);
            if (model.Tipo == "Transformado") await SaveRecipe(model,id,ct);
            await GuardarFoto(model.Id!, foto, model.QuitarFoto, ct);
            await tx.CommitAsync(ct);
            TempData["Success"]=$"Producto {model.Nombre} actualizado.";
            if (ProductModal) return Json(new { ok = true });
            return RedirectToAction(nameof(Index));
        }
        catch (InvalidOperationException e) { ModelState.AddModelError(string.Empty,e.Message);model.Id=id;return ProductForm(await FormModel(model,ct)); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { ModelState.AddModelError(nameof(model.Nombre),"El nombre o código ya pertenece a otro producto.");model.Id=id;return ProductForm(await FormModel(model,ct)); }
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpGet("{id}/inventario")]
    public async Task<IActionResult> Inventario(
        string id,
        string? sucursalId,
        int pagina = 1,
        int tamano = ReglasCatalogoProductos.TamanoPaginaPorDefecto,
        string? tipo = null,
        string? q = null,
        string? orden = "fecha",
        string? dir = "desc",
        CancellationToken ct = default)
    {
        var (ok, err, branch, branches) = await ResolveBranchScopeAsync(sucursalId, false, ct);
        if (!ok) return err!;
        var product = await productos.ObtenerAsync(id, branch, ct);
        if (product is null) return NotFound();

        var tipoNorm = ReglasCatalogoProductos.NormalizarTipoMovimiento(tipo);
        var consultaNorm = (q ?? "").Trim();
        var hist = await productos.ConsultarMovimientosProductoAsync(
            new FiltroMovimientosProducto(
                id,
                branch,
                consultaNorm,
                tipoNorm,
                Math.Max(1, pagina),
                ReglasCatalogoProductos.NormalizarTamanoPagina(tamano),
                ReglasCatalogoProductos.NormalizarOrdenMovimientosProducto(orden),
                ReglasCatalogoProductos.NormalizarDireccion(dir, "desc")),
            ct);

        return View(new InventarioViewModel
        {
            Producto = product,
            SucursalId = branch,
            Sucursales = branches,
            Movimientos = hist.Filas,
            Pagina = hist.Pagina,
            TamanoPagina = hist.TamanoPagina,
            TotalMovimientos = hist.TotalRegistros,
            TipoMovimiento = tipoNorm,
            ConsultaMovimientos = consultaNorm,
            OrdenarPor = hist.OrdenarPor,
            Direccion = hist.Direccion
        });
    }

    [Authorize(Roles = "superadmin,admin")]
    [HttpGet("{id}/inventario/movimientos")]
    public async Task<IActionResult> MovimientosProducto(
        string id,
        string? sucursalId,
        int pagina = 1,
        int tamano = ReglasCatalogoProductos.TamanoPaginaPorDefecto,
        string? tipo = null,
        string? q = null,
        string? orden = "fecha",
        string? dir = "desc",
        CancellationToken ct = default)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(sucursalId, true, ct);
        if (!ok) return err!;
        var product = await productos.ObtenerAsync(id, branch, ct);
        if (product is null) return NotFound(new { ok = false, error = "Producto no encontrado." });

        try
        {
            var res = await productos.ConsultarMovimientosProductoAsync(
                new FiltroMovimientosProducto(
                    id,
                    branch,
                    (q ?? "").Trim(),
                    ReglasCatalogoProductos.NormalizarTipoMovimiento(tipo),
                    Math.Max(1, pagina),
                    ReglasCatalogoProductos.NormalizarTamanoPagina(tamano),
                    ReglasCatalogoProductos.NormalizarOrdenMovimientosProducto(orden),
                    ReglasCatalogoProductos.NormalizarDireccion(dir, "desc")),
                ct);

            var inv = CultureInfo.InvariantCulture;
            var totalPaginas = Math.Max(1, (int)Math.Ceiling(res.TotalRegistros / (double)res.TamanoPagina));
            var desdeRegistro = res.TotalRegistros == 0 ? 0 : ((res.Pagina - 1) * res.TamanoPagina) + 1;
            var hastaRegistro = res.TotalRegistros == 0 ? 0 : Math.Min(res.TotalRegistros, res.Pagina * res.TamanoPagina);

            return Json(new
            {
                ok = true,
                movimientos = new
                {
                    filas = res.Filas.Select(m => new
                    {
                        fechaTexto = m.Fecha.AddHours(-6).ToString("dd/MM/yyyy HH:mm", inv),
                        tipo = m.Tipo,
                        cantidadTexto = m.Cantidad.ToString("+0.###;-0.###;0", inv),
                        esNegativo = m.Cantidad < 0,
                        observacion = string.IsNullOrWhiteSpace(m.Observacion) ? (string.IsNullOrWhiteSpace(m.Referencia) ? "—" : m.Referencia) : m.Observacion
                    }),
                    totalRegistros = res.TotalRegistros,
                    pagina = res.Pagina,
                    tamanoPagina = res.TamanoPagina,
                    totalPaginas,
                    desdeRegistro,
                    hastaRegistro,
                    ordenarPor = res.OrdenarPor,
                    direccion = res.Direccion
                }
            });
        }
        catch (Exception)
        {
            return StatusCode(503, new { ok = false, error = "No se pudieron consultar los movimientos del producto. Intenta de nuevo." });
        }
    }

    private async Task<ProductoFormViewModel> FormModel(ProductoFormViewModel? model,CancellationToken ct,string? tipoProducto=null,string? sucursalInicial=null)
    {
        var isNewInitial = model is null;
        model??=new ProductoFormViewModel { Tipo = tipoProducto is "Transformado" or "Insumo" or "NoTransformado" ? tipoProducto : "NoTransformado" };
        if (model.Id is not null) model.FotoActualizadaAt = await db.Productos.AsNoTracking().Where(p => p.Id == model.Id).Select(p => p.FotoActualizadaAt).FirstOrDefaultAsync(ct);
        model.Categorias=await productos.CategoriasAsync(ct);
        model.Proveedores=(await proveedores.ListarAsync("all",ct)).Where(x=>x.Activo).Select(x=>(x.Id,x.Nombre)).ToArray();
        var activeRecipeProductIds = (await recetas.ListarAsync(ct))
            .Where(r => r.Activa && !string.IsNullOrWhiteSpace(r.ProductoId))
            .Select(r => r.ProductoId)
            .ToHashSet(StringComparer.Ordinal);
        model.IngredientesDisponibles=(await productos.ListarAsync("all","",false,ct))
            .Where(x => x.Id != model.Id).ToArray();
        model.PreparadosSinReceta = model.IngredientesDisponibles
            .Where(x => x.Tipo == "Transformado" && !activeRecipeProductIds.Contains(x.Id))
            .Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var cocinaRepo = HttpContext?.RequestServices?.GetService<ICocinaConfiguracionRepository>();
        model.AreasPreparacion = cocinaRepo is not null
            ? await cocinaRepo.ListarAreasAsync(null, soloActivas: true, ct)
            : [];
        var printerSvc = HttpContext?.RequestServices?.GetService<ITicketPrinterService>();
        model.ImpresorasDisponibles = printerSvc?.ListarImpresorasDisponibles() ?? [];

        var allBranches = await productos.SucursalesAsync(ct);
        var isSuper = User?.IsInRole("superadmin") == true;
        var ownBranch = Branch();
        model.PuedeElegirTodasSucursales = isSuper;
        model.SucursalesDisponibles = isSuper
            ? allBranches
            : allBranches.Where(b => b.Id == ownBranch).ToArray();

        if (!model.ConfigurarSucursales)
        {
            if (model.Id is not null)
            {
                var menuRows = await db.ProductosMenuSucursal.AsNoTracking()
                    .Where(m => m.ProductoId == model.Id)
                    .ToDictionaryAsync(m => m.SucursalId, StringComparer.Ordinal, ct);
                model.SucursalesHabilitadas = model.SucursalesDisponibles
                    .Where(b => menuRows.TryGetValue(b.Id, out var row) ? (row.Vendible && row.Disponible) : model.Vendible)
                    .Select(b => b.Id)
                    .ToArray();
            }
            else if (isNewInitial)
            {
                var reqBranch = !string.IsNullOrWhiteSpace(sucursalInicial) && sucursalInicial != "all"
                    ? sucursalInicial.Trim()
                    : (!isSuper ? ownBranch : null);
                model.SucursalesHabilitadas = !string.IsNullOrWhiteSpace(reqBranch) && model.SucursalesDisponibles.Any(b => b.Id == reqBranch)
                    ? [reqBranch]
                    : model.SucursalesDisponibles.Select(b => b.Id).ToArray();
            }
            else
            {
                model.SucursalesHabilitadas ??= [];
            }
        }
        else
        {
            model.SucursalesHabilitadas ??= [];
        }

        if(model.Ingredientes.Count==0)model.Ingredientes=[new()];
        return model;
    }

    private async Task GuardarVisibilidadSucursalesAsync(string productId, ProductoFormViewModel model, bool esNuevo, CancellationToken ct)
    {
        if (!model.ConfigurarSucursales || model.Tipo == "Insumo") return;

        var allBranches = await productos.SucursalesAsync(ct);
        if (allBranches.Count == 0) return;

        var isSuper = User?.IsInRole("superadmin") == true;
        var ownBranch = Branch();
        var allowedIds = isSuper
            ? allBranches.Select(b => b.Id).ToHashSet(StringComparer.Ordinal)
            : (!string.IsNullOrWhiteSpace(ownBranch)
                ? new HashSet<string>(StringComparer.Ordinal) { ownBranch }
                : new HashSet<string>(StringComparer.Ordinal));

        var selectedIds = (model.SucursalesHabilitadas ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id) && allowedIds.Contains(id.Trim()))
            .Select(id => id.Trim())
            .ToHashSet(StringComparer.Ordinal);

        // Si un admin de sucursal crea un producto nuevo, las demás sucursales quedan deshabilitadas explícitamente.
        var targetBranchIds = isSuper || esNuevo
            ? allBranches.Select(b => b.Id).ToArray()
            : allowedIds.ToArray();

        if (targetBranchIds.Length == 0) return;

        var existing = await db.ProductosMenuSucursal
            .Where(m => m.ProductoId == productId && targetBranchIds.Contains(m.SucursalId))
            .ToDictionaryAsync(m => m.SucursalId, StringComparer.Ordinal, ct);

        var now = DateTime.UtcNow;
        var actor = ActorUid();
        var cat = model.Categoria ?? "";

        foreach (var branchId in targetBranchIds)
        {
            var enabled = model.Vendible && selectedIds.Contains(branchId);
            if (existing.TryGetValue(branchId, out var row))
            {
                row.Vendible = enabled;
                if (enabled) row.Disponible = true;
                if (string.IsNullOrWhiteSpace(row.Categoria) && !string.IsNullOrWhiteSpace(cat))
                    row.Categoria = cat;
                row.ActualizadoPor = actor;
                row.ActualizadoAt = now;
            }
            else
            {
                db.ProductosMenuSucursal.Add(new ProductoMenuSucursal
                {
                    SucursalId = branchId,
                    ProductoId = productId,
                    Categoria = cat,
                    Vendible = enabled,
                    Disponible = true,
                    PrecioVenta = null,
                    Orden = 0,
                    ActualizadoPor = actor,
                    ActualizadoAt = now
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }
    private async Task<byte[]?> ProcesarFoto(ProductoFormViewModel model, CancellationToken ct)
    {
        if (model.Foto is null) return null;
        try { return await ProductoFotoProcesador.ProcesarAsync(model.Foto, ct); }
        catch (InvalidOperationException e) { ModelState.AddModelError(nameof(model.Foto), e.Message); return null; }
    }
    private async Task GuardarFoto(string id, byte[]? foto, bool quitar, CancellationToken ct)
    {
        if (foto is null && !quitar) return;
        if (foto is not null)
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO producto_fotos (producto_id, contenido, actualizado_at) VALUES ({id}, {foto}, now()) ON CONFLICT (producto_id) DO UPDATE SET contenido = EXCLUDED.contenido, actualizado_at = EXCLUDED.actualizado_at", ct);
        else
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM producto_fotos WHERE producto_id = {id}", ct);
        var product = await db.Productos.FirstAsync(p => p.Id == id, ct);
        product.FotoActualizadaAt = foto is null ? null : DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }
    private bool ProductModal => Request.Headers["X-Product-Modal"] == "true";
    private bool WantsJson => Request.Headers.Accept.Any(h => h?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true)
        || Request.Headers["X-Requested-With"] == "fetch";
    private IActionResult ProductForm(ProductoFormViewModel model)
    {
        if (!ProductModal) return View("Formulario", model);
        if (!ModelState.IsValid)
            return UnprocessableEntity(new { errors = ModelState.Where(x => x.Value!.Errors.Count > 0)
                .ToDictionary(x => x.Key, x => x.Value!.Errors.Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Revisa el valor de este campo." : e.ErrorMessage).ToArray()) });
        ViewData["ProductModal"] = true;
        return PartialView("_Formulario", model);
    }
    private void QuitarIngredientesVacios(ProductoFormViewModel m)
    {
        m.Ingredientes ??= [];
        var vacios = m.Tipo == "Transformado"
            ? m.Ingredientes.Select((item, index) => (item, index)).Where(x => string.IsNullOrWhiteSpace(x.item.ProductoId)).Select(x => x.index).ToArray()
            : m.Ingredientes.Select((_, index) => index).ToArray();
        foreach (var index in vacios)
        {
            ModelState.Remove($"Ingredientes[{index}].ProductoId");
            ModelState.Remove($"Ingredientes[{index}].Cantidad");
        }
        m.Ingredientes = m.Tipo == "Transformado"
            ? m.Ingredientes.Where(x => !string.IsNullOrWhiteSpace(x.ProductoId)).ToList()
            : [];
    }
    private async Task ValidateForm(ProductoFormViewModel m,CancellationToken ct)
    {
        QuitarIngredientesVacios(m);
        m.Nombre=(m.Nombre??"").Trim();m.Codigo=(m.Codigo??"").Trim();m.CodigoBarras=(m.CodigoBarras??"").Trim();m.Categoria=(m.Categoria??"").Trim();m.PendientesTexto??="";m.Ingredientes??=[];
        if(m.Nombre.Length==0 && (!ModelState.TryGetValue(nameof(m.Nombre), out var nameState) || nameState.Errors.Count==0))ModelState.AddModelError(nameof(m.Nombre),"Ingresa el nombre del producto.");
        var units=new[]{"Unidad","Libra","Kilogramo","Litro","Galón","Caja","Paquete","Docena","Otro","Por confirmar","oz","ml","g","cucharada","bolsa","bolsa 15 g","bolsas 15 g","porción","pizca"};
        var types=new[]{"Transformado","NoTransformado","Insumo"};
        var normalizedUnit = units.FirstOrDefault(unit => string.Equals(unit, m.Unidad, StringComparison.OrdinalIgnoreCase));
        if (normalizedUnit is null) ModelState.AddModelError(nameof(m.Unidad),"Selecciona una unidad válida.");
        else m.Unidad = normalizedUnit;
        if(!types.Contains(m.Tipo))ModelState.AddModelError(nameof(m.Tipo),"Selecciona un tipo válido.");
        if (m.Tipo == "Transformado")
        {
            ModelState.Remove(nameof(m.StockMinimo));
            m.StockMinimo = 0m;
        }
        if(m.CostoUnitario<0||m.PrecioVenta<0||m.StockMinimo<0)ModelState.AddModelError(string.Empty,"Precio, costo y mínimo deben ser positivos o cero.");
        if(m.TiempoEstimadoMinutos is <= 0 or > 1440)ModelState.AddModelError(nameof(m.TiempoEstimadoMinutos),"El tiempo estimado debe estar entre 1 y 1440 minutos.");
        if(m.ConfigurarSucursales && m.Tipo != "Insumo")
        {
            var selectedBranches = (m.SucursalesHabilitadas ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToArray();
            m.SucursalesHabilitadas = selectedBranches;
            if (!m.Vendible) m.SucursalesHabilitadas = [];
            else if (selectedBranches.Length == 0) m.Vendible = false;
        }
        if(m.Tipo!="Insumo"&&m.Vendible&&m.PrecioVenta<=0)ModelState.AddModelError(nameof(m.PrecioVenta),"Asigna un precio mayor a cero para vender este producto.");
        if(m.Tipo=="Transformado")
        {
            var ingredients=m.Ingredientes.Where(x=>!string.IsNullOrWhiteSpace(x.ProductoId)).ToArray();
            if(m.Rendimiento<=0||decimal.Round(m.Rendimiento,3)!=m.Rendimiento)ModelState.AddModelError(nameof(m.Rendimiento),"El rendimiento debe ser positivo y tener hasta tres decimales.");
            if(m.ModoConsumo is not ("venta" or "produccion"))ModelState.AddModelError(nameof(m.ModoConsumo),"Selecciona cuándo se consumen los ingredientes.");
            if(m.RecetaActiva&&ingredients.Length==0)ModelState.AddModelError(nameof(m.Ingredientes),"Agrega ingredientes antes de activar la receta.");
            if(m.RecetaActiva&&(m.PendientesTexto??"").Split('\n').Any(x=>!string.IsNullOrWhiteSpace(x)))ModelState.AddModelError(nameof(m.PendientesTexto),"Retira los datos pendientes antes de activar la receta.");
            if(ingredients.Any(x=>x.Cantidad<=0||decimal.Round(x.Cantidad,3)!=x.Cantidad))ModelState.AddModelError(nameof(m.Ingredientes),"Cada ingrediente debe tener cantidad positiva con hasta tres decimales.");
        }
        if(m.Tipo=="Insumo"){m.Vendible=false;m.RequiereCocina=false;m.TiempoEstimadoMinutos=null;m.AreaPreparacionId=null;m.ImpresoraComanda="";m.ImpresoraComandaModo="";}
        else
        {
            if(m.Ingredientes.Any(i=>!string.IsNullOrEmpty(i.DestinoCombo))) m.RequiereCocina=true;
            if(m.TiempoEstimadoMinutos is > 0)m.RequiereCocina=true;
            m.AreaPreparacionId = string.IsNullOrWhiteSpace(m.AreaPreparacionId) ? null : m.AreaPreparacionId.Trim();
            if (m.AreaPreparacionId == ControlOperativo.Domain.Entities.AreaPreparacionConstantes.CocinaGeneralId)
                m.AreaPreparacionId = null;
            m.ImpresoraComandaModo = (m.ImpresoraComandaModo ?? "").Trim();
            m.ImpresoraComanda = (m.ImpresoraComanda ?? "").Trim();
            if (!string.IsNullOrEmpty(m.ImpresoraComandaModo) && !ReglasCocinaAreasImpresion.ModosImpresoraValidos.Contains(m.ImpresoraComandaModo, StringComparer.Ordinal))
                ModelState.AddModelError(nameof(m.ImpresoraComandaModo), "Selecciona un modo de impresora válido.");
            if (m.ImpresoraComandaModo == "" && !string.IsNullOrEmpty(m.ImpresoraComanda))
                m.ImpresoraComandaModo = "Windows";
            if (m.ImpresoraComandaModo == "Navegador" || m.ImpresoraComandaModo == "")
                m.ImpresoraComanda = "";
            else if (string.IsNullOrEmpty(m.ImpresoraComanda))
                ModelState.AddModelError(nameof(m.ImpresoraComanda), "Indica el nombre o dirección IP:9100 de la impresora para este producto (o elige Heredar / Navegador).");
        }
        await Task.CompletedTask;
    }
    private Task SaveRecipe(ProductoFormViewModel model,string productId,CancellationToken ct)
    {
        var ingredients=model.Ingredientes.Where(x=>!string.IsNullOrWhiteSpace(x.ProductoId)).Select(x=>new IngredienteRecetaEntrada(x.ProductoId,x.Cantidad,x.EsOpcional,x.ModalidadConsumo,x.DestinoCombo??"")).ToArray();
        return recetas.GuardarAsync(new GuardarReceta(productId,model.Rendimiento,model.ModoConsumo,model.RecetaActiva&&ingredients.Length>0,
            (model.PendientesTexto??"").Split('\n').Select(x=>x.Trim()).Where(x=>x.Length>0).ToArray(),ingredients),ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);
    }
    private static ProductoDatos ToData(ProductoFormViewModel m)=>new(m.Nombre,m.Unidad,m.Categoria??"",m.Codigo??"",m.CodigoBarras??"",m.PrecioVenta,m.CostoUnitario,m.StockMinimo,m.Vendible,m.Activo,m.Tipo,m.ProveedorId,m.RequiereCocina,m.TiempoEstimadoMinutos,m.AreaPreparacionId,m.ImpresoraComanda??"",m.ImpresoraComandaModo??"");
    private string? ResolveBranch(string? selected){if(!User.IsInRole("superadmin"))return User.FindFirst("sucursal_id")?.Value;return string.IsNullOrWhiteSpace(selected)?"all":selected;}
    private string ActorUid()=>User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private string Role()=>User.FindFirstValue(ClaimTypes.Role)??"";
    private string? Branch()=>User.FindFirst("sucursal_id")?.Value;
}
