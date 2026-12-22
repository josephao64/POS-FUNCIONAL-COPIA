using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,admin")]
[Route("productos/presentaciones")]
public sealed class PresentacionesController(
    GestionarPresentaciones presentaciones,
    GestionarProductos productos,
    GestionarProveedores proveedores) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? sucursalId, string? q, CancellationToken ct)
    {
        var (ok, err, branch, branches) = await ResolveBranchScopeAsync(sucursalId, ct);
        if (!ok) return err!;

        var query = (q ?? "").Trim();
        var todosGrupos = await presentaciones.ListarGruposAsync(branch, "", ct);
        var grupos = query.Length == 0 ? todosGrupos : await presentaciones.ListarGruposAsync(branch, query, ct);
        var candidatos = await presentaciones.ListarCandidatosUnificacionAsync(branch, "", ct);
        var productosParaAgrupar = await presentaciones.ListarProductosParaAsociarAsync(branch, null, "", ct);
        var sugerencias = await presentaciones.SugerirUnificacionesAsync(branch, ct);
        var categorias = await productos.CategoriasAsync(ct);
        var provList = (await proveedores.ListarAsync("all", ct)).Where(x => x.Activo).Select(x => (x.Id, x.Nombre)).ToArray();
        var ingredientes = (await productos.ListarAsync("all", "", false, ct)).Where(x => x.Tipo != "Transformado").ToArray();

        return View(new PresentacionesIndexViewModel
        {
            Grupos = grupos,
            TodosGrupos = todosGrupos,
            Candidatos = candidatos,
            ProductosParaAgrupar = productosParaAgrupar,
            Sugerencias = sugerencias,
            Categorias = categorias,
            Sucursales = branches,
            Proveedores = provList,
            IngredientesDisponibles = ingredientes,
            SucursalId = branch,
            Consulta = query,
            EsSuperadmin = User.IsInRole("superadmin")
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Detalle(string id, string? sucursalId, CancellationToken ct)
    {
        var (ok, err, branch, branches) = await ResolveBranchScopeAsync(sucursalId, ct);
        if (!ok) return err!;

        var todosGrupos = await presentaciones.ListarGruposAsync(branch, "", ct);
        var grupo = todosGrupos.FirstOrDefault(g => g.Id == id);
        if (grupo is null) return NotFound();

        var padresPorGrupo = todosGrupos.ToDictionary(g => g.Id, g => g.GrupoPadreId, StringComparer.Ordinal);
        var jerarquiaMap = todosGrupos.ToDictionary(g => g.Id, g => (g.Nombre, g.GrupoPadreId), StringComparer.Ordinal);
        var (_, _, ancestros) = ReglasPresentaciones.CalcularJerarquiaGrupo(id, jerarquiaMap);
        var descendientes = ReglasPresentaciones.ObtenerDescendientesGrupo(id, padresPorGrupo);
        var ancestroIds = ancestros.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var directChildIds = (grupo.Subgrupos ?? []).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);

        var padresDisponibles = todosGrupos
            .Where(g => g.Id != id && !descendientes.Contains(g.Id))
            .ToArray();
        var subgruposDisponibles = todosGrupos
            .Where(g => g.Id != id && !ancestroIds.Contains(g.Id) && !directChildIds.Contains(g.Id))
            .ToArray();
        var todosGruposDestino = todosGrupos
            .Where(g => g.Id != id)
            .ToArray();

        var subtreeIds = new HashSet<string>(descendientes, StringComparer.Ordinal) { id };
        var fotosDisponibles = todosGrupos
            .Where(g => subtreeIds.Contains(g.Id))
            .SelectMany(g => g.Presentaciones)
            .Where(p => p.FotoActualizadaAt is not null)
            .GroupBy(p => p.ProductoId, StringComparer.Ordinal)
            .Select(grp => grp.First())
            .ToArray();

        var productosDisponibles = await presentaciones.ListarProductosParaAsociarAsync(branch, id, "", ct);
        var categorias = await productos.CategoriasAsync(ct);
        var provList = (await proveedores.ListarAsync("all", ct)).Where(x => x.Activo).Select(x => (x.Id, x.Nombre)).ToArray();
        var ingredientes = (await productos.ListarAsync("all", "", false, ct)).Where(x => x.Tipo != "Transformado").ToArray();

        return View(new PresentacionDetalleViewModel
        {
            Grupo = grupo,
            Ancestros = ancestros,
            PadresDisponibles = padresDisponibles,
            SubgruposDisponibles = subgruposDisponibles,
            TodosGruposDestino = todosGruposDestino,
            ProductosDisponiblesParaAsociar = productosDisponibles,
            FotosDisponibles = fotosDisponibles,
            Categorias = categorias,
            Sucursales = branches,
            Proveedores = provList,
            IngredientesDisponibles = ingredientes,
            SucursalId = branch,
            EsSuperadmin = User.IsInRole("superadmin")
        });
    }

    [HttpPost("crear")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Crear(CrearProductoPresentacionesForm form, CancellationToken ct)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(form.SucursalId, ct);
        if (!ok) return err!;

        try
        {
            var items = (form.Presentaciones ?? [])
                .Where(p => !string.IsNullOrWhiteSpace(p.PresentacionNombre))
                .Select((p, idx) => new NuevaPresentacionEntrada(
                    p.PresentacionNombre,
                    p.PrecioVenta,
                    p.Unidad,
                    p.Codigo ?? "",
                    p.CodigoBarras ?? "",
                    p.CostoUnitario,
                    p.StockMinimo,
                    string.IsNullOrWhiteSpace(p.ProveedorId) ? null : p.ProveedorId,
                    p.Vendible,
                    p.Activo,
                    idx + 1,
                    p.Rendimiento,
                    p.ModoConsumo,
                    p.RecetaActiva,
                    (p.Ingredientes ?? [])
                        .Where(i => !string.IsNullOrWhiteSpace(i.ProductoId) && i.Cantidad > 0)
                        .Select(i => new IngredienteRecetaEntrada(i.ProductoId, i.Cantidad, i.EsOpcional, i.ModalidadConsumo))
                        .ToArray()))
                .ToArray();

            var groupId = await presentaciones.CrearConPresentacionesAsync(
                new CrearProductoConPresentacionesDatos(
                    form.Nombre,
                    form.Categoria ?? "",
                    form.Tipo,
                    form.RequiereCocina,
                    form.TiempoEstimadoMinutos,
                    form.Activo,
                    items),
                ActorUid(), User.Identity?.Name ?? "", Role(), branch == "all" ? Branch() : branch,
                HttpContext.Connection.RemoteIpAddress?.ToString(), ct);

            TempData["Success"] = $"Producto «{form.Nombre.Trim().ToUpperInvariant()}» creado con {items.Length} presentación(es).";
            if (WantsJson) return Json(new { ok = true, redirectUrl = Url.Action(nameof(Detalle), new { id = groupId, sucursalId = branch }) });
            return RedirectToAction(nameof(Detalle), new { id = groupId, sucursalId = branch });
        }
        catch (InvalidOperationException ex)
        {
            if (WantsJson) return BadRequest(new { ok = false, error = ex.Message });
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Index), new { sucursalId = branch });
        }
    }

    [HttpPost("unificar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unificar(UnificarProductosForm form, CancellationToken ct)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(form.SucursalId, ct);
        if (!ok) return err!;

        try
        {
            var selectedProducts = (form.Filas ?? [])
                .Where(f => f.Incluir && !string.IsNullOrWhiteSpace(f.ProductoId))
                .OrderBy(f => f.Orden)
                .Select((f, idx) => new UnificarPresentacionEntrada(f.ProductoId, f.PresentacionNombre ?? "", idx + 1))
                .ToArray();

            var selectedSubgroups = (form.Subgrupos ?? [])
                .Where(s => s.Incluir && !string.IsNullOrWhiteSpace(s.GrupoId))
                .OrderBy(s => s.Orden)
                .Select((s, idx) => new UnificarSubgrupoEntrada(s.GrupoId, idx + 1))
                .ToArray();

            var groupId = await presentaciones.UnificarExistentesAsync(
                new UnificarProductosDatos(
                    form.NombrePrincipal,
                    form.Categoria ?? "",
                    string.IsNullOrWhiteSpace(form.Tipo) ? "NoTransformado" : form.Tipo,
                    form.RequiereCocina,
                    form.TiempoEstimadoMinutos,
                    string.IsNullOrWhiteSpace(form.FotoProductoId) ? null : form.FotoProductoId,
                    selectedProducts,
                    selectedSubgroups,
                    string.IsNullOrWhiteSpace(form.GrupoPadreId) ? null : form.GrupoPadreId),
                ActorUid(), User.Identity?.Name ?? "", Role(), branch == "all" ? Branch() : branch,
                HttpContext.Connection.RemoteIpAddress?.ToString(), ct);

            var parts = new List<string>();
            if (selectedSubgroups.Length > 0) parts.Add($"{selectedSubgroups.Length} agrupación(es)");
            if (selectedProducts.Length > 0) parts.Add($"{selectedProducts.Length} producto(s)");
            TempData["Success"] = $"Agrupador «{form.NombrePrincipal.Trim().ToUpperInvariant()}» creado con {string.Join(" y ", parts)}, conservando los nombres originales, precios, recetas, inventario e historial.";
            if (WantsJson) return Json(new { ok = true, redirectUrl = Url.Action(nameof(Detalle), new { id = groupId, sucursalId = branch }) });
            return RedirectToAction(nameof(Detalle), new { id = groupId, sucursalId = branch });
        }
        catch (InvalidOperationException ex)
        {
            if (WantsJson) return BadRequest(new { ok = false, error = ex.Message });
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Index), new { sucursalId = branch });
        }
    }

    [HttpPost("{id}/actualizar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Actualizar(string id, ActualizarGrupoForm form, CancellationToken ct)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(form.SucursalId, ct);
        if (!ok) return err!;

        try
        {
            if (!await presentaciones.ActualizarGrupoAsync(
                id,
                new ActualizarGrupoDatos(
                    form.Nombre,
                    form.Categoria ?? "",
                    form.Tipo,
                    form.RequiereCocina,
                    form.TiempoEstimadoMinutos,
                    form.Activo,
                    string.IsNullOrWhiteSpace(form.FotoProductoId) ? null : form.FotoProductoId,
                    string.IsNullOrWhiteSpace(form.GrupoPadreId) ? null : form.GrupoPadreId,
                    form.Orden,
                    ActualizarPadre: true),
                ActorUid(), User.Identity?.Name ?? "", Role(), branch == "all" ? Branch() : branch,
                HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
            {
                return NotFound();
            }
            TempData["Success"] = "Agrupador actualizado conservando intactos los productos y subagrupaciones.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Detalle), new { id, sucursalId = branch });
    }

    [HttpPost("{id}/agregar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AgregarPresentacion(string id, AgregarPresentacionForm form, CancellationToken ct)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(form.SucursalId, ct);
        if (!ok) return err!;

        try
        {
            await presentaciones.AgregarPresentacionAsync(
                id,
                new NuevaPresentacionEntrada(
                    form.PresentacionNombre,
                    form.PrecioVenta,
                    form.Unidad,
                    form.Codigo ?? "",
                    form.CodigoBarras ?? "",
                    form.CostoUnitario,
                    form.StockMinimo,
                    string.IsNullOrWhiteSpace(form.ProveedorId) ? null : form.ProveedorId,
                    form.Vendible,
                    form.Activo,
                    0),
                string.IsNullOrWhiteSpace(form.CopiarRecetaDeProductoId) ? null : form.CopiarRecetaDeProductoId,
                ActorUid(), User.Identity?.Name ?? "", Role(), branch == "all" ? Branch() : branch,
                HttpContext.Connection.RemoteIpAddress?.ToString(), ct);

            TempData["Success"] = $"Presentación «{form.PresentacionNombre.Trim().ToUpperInvariant()}» agregada.";
            if (WantsJson) return Json(new { ok = true, redirectUrl = Url.Action(nameof(Detalle), new { id, sucursalId = branch }) });
        }
        catch (KeyNotFoundException)
        {
            if (WantsJson) return NotFound(new { ok = false, error = "Producto principal no encontrado." });
            return NotFound();
        }
        catch (InvalidOperationException ex)
        {
            if (WantsJson) return BadRequest(new { ok = false, error = ex.Message });
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Detalle), new { id, sucursalId = branch });
    }

    [HttpPost("{id}/reordenar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reordenar(string id, [FromForm] string[] productoIds, string? sucursalId, CancellationToken ct)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(sucursalId, ct);
        if (!ok) return err!;

        try
        {
            if (!await presentaciones.ReordenarPresentacionesAsync(
                id, productoIds ?? [], ActorUid(), User.Identity?.Name ?? "", Role(),
                branch == "all" ? Branch() : branch, HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
            {
                return NotFound();
            }
            TempData["Success"] = "Orden de presentaciones actualizado.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Detalle), new { id, sucursalId = branch });
    }

    [HttpPost("{id}/desvincular/{productoId}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Desvincular(string id, string productoId, string? sucursalId, CancellationToken ct)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(sucursalId, ct);
        if (!ok) return err!;

        if (!await presentaciones.DesvincularPresentacionAsync(
            id, productoId, ActorUid(), User.Identity?.Name ?? "", Role(),
            branch == "all" ? Branch() : branch, HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
        {
            return NotFound();
        }

        var remaining = await presentaciones.ObtenerGrupoAsync(id, branch, ct);
        TempData["Success"] = "Producto desagrupado conservando su nombre original, inventario, precio, receta e historial.";
        if (remaining is null) return RedirectToAction(nameof(Index), new { sucursalId = branch });
        return RedirectToAction(nameof(Detalle), new { id, sucursalId = branch });
    }

    [HttpPost("{id}/mover-grupo")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MoverGrupo(string id, MoverGrupoForm form, CancellationToken ct)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(form.SucursalId, ct);
        if (!ok) return err!;

        try
        {
            if (!await presentaciones.MoverGrupoAsync(
                id, form.NuevoGrupoPadreId, form.Orden,
                ActorUid(), User.Identity?.Name ?? "", Role(),
                branch == "all" ? Branch() : branch, HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
            {
                return NotFound();
            }
            TempData["Success"] = string.IsNullOrWhiteSpace(form.NuevoGrupoPadreId)
                ? "Subagrupación movida al nivel principal sin perder sus productos ni configuraciones."
                : "Agrupación movida correctamente conservando todos sus productos e historial.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }

        if (!string.IsNullOrWhiteSpace(form.ReturnGrupoId))
            return RedirectToAction(nameof(Detalle), new { id = form.ReturnGrupoId, sucursalId = branch });
        return RedirectToAction(nameof(Detalle), new { id, sucursalId = branch });
    }

    [HttpPost("{id}/reordenar-subgrupos")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReordenarSubgrupos(string id, [FromForm] string[] subgrupoIds, string? sucursalId, CancellationToken ct)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(sucursalId, ct);
        if (!ok) return err!;

        try
        {
            if (!await presentaciones.ReordenarSubgruposAsync(
                id, subgrupoIds ?? [], ActorUid(), User.Identity?.Name ?? "", Role(),
                branch == "all" ? Branch() : branch, HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
            {
                return NotFound();
            }
            TempData["Success"] = "Orden de subagrupaciones actualizado.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Detalle), new { id, sucursalId = branch });
    }

    [HttpPost("{id}/asociar-subgrupos")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AsociarSubgrupos(string id, AsociarSubgruposForm form, CancellationToken ct)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(form.SucursalId, ct);
        if (!ok) return err!;

        try
        {
            if (!await presentaciones.AsociarSubgruposAsync(
                id, form.SubgrupoIds ?? [], ActorUid(), User.Identity?.Name ?? "", Role(),
                branch == "all" ? Branch() : branch, HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
            {
                if (WantsJson) return NotFound(new { ok = false, error = "Agrupador no encontrado." });
                return NotFound();
            }
            TempData["Success"] = "Agrupaciones asociadas correctamente sin alterar sus productos ni configuraciones.";
            if (WantsJson) return Json(new { ok = true, redirectUrl = Url.Action(nameof(Detalle), new { id, sucursalId = branch }) });
        }
        catch (InvalidOperationException ex)
        {
            if (WantsJson) return BadRequest(new { ok = false, error = ex.Message });
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Detalle), new { id, sucursalId = branch });
    }

    [HttpPost("{id}/asociar-productos")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AsociarProductos(string id, AsociarProductosForm form, CancellationToken ct)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(form.SucursalId, ct);
        if (!ok) return err!;

        try
        {
            var selected = (form.Filas ?? [])
                .Where(f => f.Incluir && !string.IsNullOrWhiteSpace(f.ProductoId))
                .OrderBy(f => f.Orden)
                .Select((f, idx) => new UnificarPresentacionEntrada(f.ProductoId, f.PresentacionNombre ?? "", idx + 1))
                .ToArray();

            if (!await presentaciones.AsociarProductosExistentesAsync(
                id, selected, ActorUid(), User.Identity?.Name ?? "", Role(),
                branch == "all" ? Branch() : branch, HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
            {
                if (WantsJson) return NotFound(new { ok = false, error = "Agrupador no encontrado." });
                return NotFound();
            }
            TempData["Success"] = $"Se asociaron {selected.Length} producto(s) conservando sus nombres originales, precios, recetas e inventario.";
            if (WantsJson) return Json(new { ok = true, redirectUrl = Url.Action(nameof(Detalle), new { id, sucursalId = branch }) });
        }
        catch (InvalidOperationException ex)
        {
            if (WantsJson) return BadRequest(new { ok = false, error = ex.Message });
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Detalle), new { id, sucursalId = branch });
    }

    [HttpPost("{id}/mover-producto")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MoverProducto(string id, MoverProductoGrupoForm form, CancellationToken ct)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(form.SucursalId, ct);
        if (!ok) return err!;

        try
        {
            if (!await presentaciones.MoverProductoAGrupoAsync(
                form.ProductoId, form.NuevoGrupoId, form.PresentacionNombre,
                ActorUid(), User.Identity?.Name ?? "", Role(),
                branch == "all" ? Branch() : branch, HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
            {
                return NotFound();
            }
            TempData["Success"] = string.IsNullOrWhiteSpace(form.NuevoGrupoId)
                ? "Producto desagrupado sin perder datos."
                : "Producto movido a la nueva agrupación conservando su nombre, precio, receta e inventario.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Detalle), new { id, sucursalId = branch });
    }

    [HttpPost("{id}/desagrupar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DesagruparGrupo(string id, string? sucursalId, CancellationToken ct)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(sucursalId, ct);
        if (!ok) return err!;

        if (!await presentaciones.DesagruparGrupoCompletoAsync(
            id, ActorUid(), User.Identity?.Name ?? "", Role(),
            branch == "all" ? Branch() : branch, HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
        {
            return NotFound();
        }
        TempData["Success"] = "Agrupador desagrupado: todas sus subagrupaciones y productos se conservaron intactos.";
        return RedirectToAction(nameof(Index), new { sucursalId = branch });
    }

    private async Task<(bool ok, IActionResult? error, string branch, IReadOnlyList<SucursalOpcion> branches)> ResolveBranchScopeAsync(
        string? sucursalId, CancellationToken ct)
    {
        var isSuper = User.IsInRole("superadmin");
        var branches = await productos.SucursalesAsync(ct);
        if (!isSuper)
        {
            var ownBranch = User.FindFirst("sucursal_id")?.Value;
            if (string.IsNullOrWhiteSpace(ownBranch)) return (false, Forbid(), "", branches);
            if (!string.IsNullOrWhiteSpace(sucursalId) && sucursalId.Trim() != ownBranch && sucursalId.Trim() != "all")
                return (false, Forbid(), "", branches);
            return (true, null, ownBranch, branches.Where(x => x.Id == ownBranch).ToArray());
        }
        var requested = (sucursalId ?? "").Trim();
        if (!string.IsNullOrEmpty(requested) && requested != "all" && branches.All(x => x.Id != requested))
            return (false, NotFound(), "", branches);
        var branch = string.IsNullOrEmpty(requested) || requested == "all"
            ? "all"
            : requested;
        return (true, null, branch, branches);
    }

    private bool WantsJson => Request.Headers.Accept.Any(h => h?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true)
        || Request.Headers["X-Requested-With"] == "fetch";
    private string ActorUid() => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private string Role() => User.FindFirstValue(ClaimTypes.Role) ?? "";
    private string? Branch() => User.FindFirst("sucursal_id")?.Value;
}
