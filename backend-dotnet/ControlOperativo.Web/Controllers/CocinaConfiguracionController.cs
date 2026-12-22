using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin")]
[Route("cocina-configuracion")]
public sealed class CocinaConfiguracionController(
    ControlOperativoDbContext db,
    ICocinaConfiguracionRepository cocinaConfig,
    ITicketPrinterService printerService) : Controller
{
    private string ActorUid => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private string ActorName => User.Identity?.Name ?? "";
    private string ActorRole => User.FindFirstValue(ClaimTypes.Role) ?? "";
    private string? RemoteIp => HttpContext.Connection.RemoteIpAddress?.ToString();

    [HttpGet("")]
    public async Task<IActionResult> Index(string? sucursalId, CancellationToken ct)
    {
        var adminBranch = User.FindFirst("sucursal_id")?.Value;
        var global = User.IsInRole("superadmin");
        var branch = global ? sucursalId : adminBranch;
        var branches = await db.Sucursales.AsNoTracking()
            .Where(x => x.Activa && (global || x.Id == adminBranch))
            .OrderBy(x => x.Nombre)
            .Select(x => new { x.Id, x.Nombre })
            .ToListAsync(ct);
        if (global && branch is null or "all")
        {
            ViewData["Title"] = "Configuración de comandas por sucursal";
            ViewData["SucursalSelectionTitle"] = "Configura comandas por sucursal";
            ViewData["SucursalSelectionMessage"] = "Selecciona una sucursal para modificar su método de recepción general y las excepciones de cada área. Los cambios no afectan a las demás sucursales.";
            return View("SeleccionarSucursal", branches.Select(b => new SucursalOpcion(b.Id, b.Nombre)).ToArray());
        }
        if (branch is null || branches.All(x => x.Id != branch)) return Forbid();

        var config = await cocinaConfig.ObtenerAsync(branch, ct);
        var areas = await cocinaConfig.ListarAreasAsync(branch, soloActivas: false, ct);
        var products = await cocinaConfig.ListarEnrutamientoProductosAsync(branch, ct);

        var model = new CocinaConfiguracionViewModel
        {
            SucursalId = branch,
            SucursalNombre = branches.First(x => x.Id == branch).Nombre,
            Sucursales = branches.Select(x => new SelectListItem(x.Nombre, x.Id, x.Id == branch)).ToArray(),
            Config = config,
            Areas = areas,
            AreasActivas = areas.Where(a => a.Activa).ToArray(),
            ImpresorasDisponibles = printerService.ListarImpresorasDisponibles(),
            SoportaImpresionWindows = printerService.SoportaImpresionDirectaWindows,
            Productos = products
        };
        return View(model);
    }

    [HttpPost("preferencias")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarPreferencias(
        string sucursalId,
        bool sonidoNuevaOrden,
        string metodoEntrega,
        string? impresoraCocina,
        string impresoraCocinaModo,
        string origenImpresion,
        CancellationToken ct)
    {
        if (!User.IsInRole("superadmin") && User.FindFirst("sucursal_id")?.Value != sucursalId) return Forbid();
        if (!await db.Sucursales.AnyAsync(x => x.Id == sucursalId && x.Activa, ct)) return NotFound();

        if (metodoEntrega is not ("Pantalla" or "Impresion" or "Ambos"))
        {
            TempData["Error"] = "Selecciona un método de atención válido para comandas.";
            return RedirectToAction(nameof(Index), new { sucursalId });
        }

        if (impresoraCocinaModo is not ("Windows" or "EscPosRaw" or "Tcp9100" or "Navegador"))
        {
            TempData["Error"] = "Selecciona un modo de impresión válido.";
            return RedirectToAction(nameof(Index), new { sucursalId });
        }

        if (origenImpresion is not ("Pos" or "Cocina"))
        {
            TempData["Error"] = "Selecciona desde dónde se dispara la impresión automática.";
            return RedirectToAction(nameof(Index), new { sucursalId });
        }

        if (metodoEntrega == "Impresion" && origenImpresion != "Pos")
        {
            TempData["Error"] = "El modo Solo impresora debe enviar automáticamente desde el POS para no depender de una pantalla de cocina.";
            return RedirectToAction(nameof(Index), new { sucursalId });
        }

        var printer = (impresoraCocina ?? "").Trim();
        if (metodoEntrega is "Impresion" or "Ambos" && impresoraCocinaModo != "Navegador" && string.IsNullOrEmpty(printer))
        {
            TempData["Error"] = "Asigna una impresora general de comandas (o elige modo Navegador) para habilitar la impresión.";
            return RedirectToAction(nameof(Index), new { sucursalId });
        }

        await cocinaConfig.GuardarCocinaAsync(sucursalId, sonidoNuevaOrden, metodoEntrega, printer, impresoraCocinaModo, origenImpresion, ct);
        TempData["Success"] = "Configuración general de comandas e impresora guardada.";
        return RedirectToAction(nameof(Index), new { sucursalId });
    }

    [HttpPost("sonido")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CambiarSonido(string sucursalId, bool sonidoNuevaOrden, string? returnUrl, CancellationToken ct)
    {
        if (!User.IsInRole("superadmin") && User.FindFirst("sucursal_id")?.Value != sucursalId) return Forbid();
        if (!await db.Sucursales.AnyAsync(x => x.Id == sucursalId && x.Activa, ct)) return NotFound();

        var actual = await cocinaConfig.ObtenerAsync(sucursalId, ct);
        await cocinaConfig.GuardarCocinaAsync(
            sucursalId,
            sonidoNuevaOrden,
            actual.MetodoEntrega,
            actual.ImpresoraCocina,
            actual.ImpresoraCocinaModo,
            actual.OrigenImpresion,
            ct);
        TempData["Success"] = sonidoNuevaOrden
            ? "Sonido automático de comandas activado."
            : "Sonido automático de comandas silenciado.";
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);
        return RedirectToAction(nameof(Index), new { sucursalId });
    }

    [HttpPost("probar-impresion")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ProbarImpresion(string sucursalId, string? impresoraCocina, string impresoraCocinaModo, CancellationToken ct)
    {
        if (!User.IsInRole("superadmin") && User.FindFirst("sucursal_id")?.Value != sucursalId) return Forbid();
        var branchName = await db.Sucursales.AsNoTracking().Where(x => x.Id == sucursalId && x.Activa)
            .Select(x => x.Nombre).FirstOrDefaultAsync(ct);
        if (branchName is null) return NotFound();

        var result = await printerService.ImprimirPruebaAsync("cocina", branchName, impresoraCocina ?? "", impresoraCocinaModo, ct);
        TempData[result.Ok ? "Success" : "Error"] = result.Mensaje;
        return RedirectToAction(nameof(Index), new { sucursalId });
    }

    [HttpPost("areas/guardar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarArea(
        string sucursalId,
        string? id,
        string nombre,
        string? descripcion,
        int orden,
        bool activa,
        string? impresoraSucursal,
        string? impresoraModoSucursal,
        string? metodoEntregaSucursal,
        string? origenImpresionSucursal,
        string? sonidoSucursal,
        string? tonoAlerta, int? volumenAlerta, int? intervaloMs,
        CancellationToken ct)
    {
        if (!User.IsInRole("superadmin") && User.FindFirst("sucursal_id")?.Value != sucursalId) return Forbid();
        if (!await db.Sucursales.AnyAsync(x => x.Id == sucursalId && x.Activa, ct)) return NotFound();

        if (ModelState[nameof(volumenAlerta)]?.Errors.Count > 0 || ModelState[nameof(intervaloMs)]?.Errors.Count > 0) return BadRequest();
        bool? parsedSound = sonidoSucursal switch
        {
            "true" => true,
            "false" => false,
            _ => null
        };

        try
        {
            var generalConfig = await cocinaConfig.ObtenerAsync(sucursalId, ct);
            var effectiveMethod = string.IsNullOrWhiteSpace(metodoEntregaSucursal)
                ? generalConfig.MetodoEntrega
                : ReglasCocinaAreasImpresion.NormalizarMetodoEntrega(metodoEntregaSucursal, permitirVacio: false);
            var effectiveOrigin = string.IsNullOrWhiteSpace(origenImpresionSucursal)
                ? generalConfig.OrigenImpresion
                : ReglasCocinaAreasImpresion.NormalizarOrigenImpresion(origenImpresionSucursal, permitirVacio: false);
            if (effectiveMethod == "Impresion" && effectiveOrigin != "Pos")
                throw new InvalidOperationException("El modo Impresora de comandas debe usar el envío automático desde el POS para no depender de una pantalla de cocina.");

            var isNew = string.IsNullOrWhiteSpace(id);
            var saved = await cocinaConfig.GuardarAreaAsync(
                new GuardarAreaPreparacionDatos(
                    id,
                    nombre,
                    descripcion ?? "",
                    orden,
                    isNew || activa,
                    impresoraSucursal ?? "",
                    impresoraModoSucursal ?? "",
                    metodoEntregaSucursal ?? "",
                    origenImpresionSucursal ?? "",
                    parsedSound, tonoAlerta, volumenAlerta, intervaloMs),
                sucursalId,
                ActorUid,
                ActorName,
                ActorRole,
                RemoteIp,
                ct);
            TempData["Success"] = isNew
                ? $"Área '{saved.Nombre}' creada correctamente."
                : $"Área '{saved.Nombre}' actualizada correctamente.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Index), new { sucursalId });
    }

    [HttpPost("areas/{areaId}/estado")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CambiarEstadoArea(string areaId, bool? nuevoEstado, bool? activa, string sucursalId, CancellationToken ct)
    {
        if (!User.IsInRole("superadmin") && User.FindFirst("sucursal_id")?.Value != sucursalId) return Forbid();
        var targetState = nuevoEstado ?? activa ?? true;
        try
        {
            var ok = await cocinaConfig.CambiarEstadoAreaAsync(areaId, targetState, ActorUid, ActorName, ActorRole, RemoteIp, ct);
            if (!ok) return NotFound();
            TempData["Success"] = targetState ? "Área de preparación activada." : "Área de preparación desactivada.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Index), new { sucursalId });
    }

    [HttpPost("areas/{areaId}/probar-impresion")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ProbarImpresionArea(
        string areaId,
        string sucursalId,
        string? impresoraSucursal,
        string? impresoraModoSucursal,
        CancellationToken ct)
    {
        if (!User.IsInRole("superadmin") && User.FindFirst("sucursal_id")?.Value != sucursalId) return Forbid();
        var branchName = await db.Sucursales.AsNoTracking().Where(x => x.Id == sucursalId && x.Activa)
            .Select(x => x.Nombre).FirstOrDefaultAsync(ct);
        if (branchName is null) return NotFound();

        var area = await cocinaConfig.ObtenerAreaAsync(areaId, sucursalId, ct);
        if (area is null) return NotFound();

        var general = await cocinaConfig.ObtenerAsync(sucursalId, ct);
        var mode = string.IsNullOrWhiteSpace(impresoraModoSucursal) ? general.ImpresoraCocinaModo : impresoraModoSucursal.Trim();
        var printer = mode == "Navegador"
            ? ""
            : (!string.IsNullOrWhiteSpace(impresoraSucursal) ? impresoraSucursal.Trim() : general.ImpresoraCocina);

        var result = await printerService.ImprimirPruebaAsync($"cocina:{area.Nombre}", branchName, printer, mode, ct);
        TempData[result.Ok ? "Success" : "Error"] = $"[{area.Nombre}] {result.Mensaje}";
        return RedirectToAction(nameof(Index), new { sucursalId });
    }

    [HttpPost("productos/{productoId}/enrutamiento")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarEnrutamientoProducto(
        string productoId,
        string sucursalId,
        bool requiereCocina,
        string? areaPreparacionId,
        string? impresoraModo,
        string? impresora,
        CancellationToken ct)
    {
        if (!User.IsInRole("superadmin") && User.FindFirst("sucursal_id")?.Value != sucursalId) return Forbid();
        if (!await db.Sucursales.AnyAsync(x => x.Id == sucursalId && x.Activa, ct)) return NotFound();

        var wantsJson = Request.Headers["X-Requested-With"] == "fetch"
            || Request.Headers.Accept.Any(a => a?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true);

        var cleanMode = (impresoraModo ?? "").Trim();
        var cleanPrinter = (impresora ?? "").Trim();
        var useInherit = string.IsNullOrEmpty(cleanMode);

        try
        {
            await cocinaConfig.GuardarEnrutamientoProductoAsync(
                sucursalId,
                productoId,
                new GuardarEnrutamientoProductoDatos(
                    requiereCocina,
                    string.IsNullOrWhiteSpace(areaPreparacionId) ? AreaPreparacionConstantes.CocinaGeneralId : areaPreparacionId,
                    cleanPrinter,
                    cleanMode,
                    useInherit),
                ActorUid,
                ActorName,
                ActorRole,
                RemoteIp,
                ct);

            if (wantsJson)
            {
                var all = await cocinaConfig.ListarEnrutamientoProductosAsync(sucursalId, ct);
                var updated = all.FirstOrDefault(p => p.Id == productoId);
                return Ok(new { ok = true, message = "Configuración del producto guardada.", producto = updated });
            }

            TempData["Success"] = "Configuración de área e impresora del producto guardada.";
        }
        catch (InvalidOperationException ex)
        {
            if (wantsJson) return BadRequest(new { ok = false, message = ex.Message });
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Index), new { sucursalId });
    }

    [HttpPost("{id}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Cambiar(string id, bool requiereCocina, string? sucursalId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE productos SET requiere_cocina={requiereCocina} WHERE id={id}", ct);
        return RedirectToAction(nameof(Index), string.IsNullOrWhiteSpace(sucursalId) ? null : new { sucursalId });
    }

    public sealed class CocinaConfiguracionViewModel
    {
        public string SucursalId { get; set; } = "";
        public string SucursalNombre { get; set; } = "";
        public IReadOnlyList<SelectListItem> Sucursales { get; set; } = [];
        public CocinaImpresionConfig Config { get; set; } = new("");
        public IReadOnlyList<AreaPreparacionResumen> Areas { get; set; } = [];
        public IReadOnlyList<AreaPreparacionResumen> AreasActivas { get; set; } = [];
        public IReadOnlyList<string> ImpresorasDisponibles { get; set; } = [];
        public bool SoportaImpresionWindows { get; set; }
        public IReadOnlyList<ProductoEnrutamientoCocina> Productos { get; set; } = [];
    }
}
