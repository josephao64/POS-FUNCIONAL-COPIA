using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,encargado,produccion,inventario")]
[Route("inventario/mermas")]
public sealed class MermasController(IMermasRepository mermas) : Controller
{
    private ActorInventario Actor() => new(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "", User.Identity?.Name ?? "",
        User.FindFirstValue(ClaimTypes.Role) ?? "", User.FindFirstValue("sucursal_id"), HttpContext.Connection.RemoteIpAddress?.ToString());

    private bool PermiteUbicacion(string ubicacion) => UbicacionInventario.EsBodega(ubicacion)
        ? User.IsInRole("superadmin") || User.IsInRole("inventario")
        : SucursalTrabajo.PermiteOperacion(HttpContext, ubicacion);

    private async Task<IReadOnlyList<SucursalOpcion>> UbicacionesAsync(CancellationToken ct) =>
        (await mermas.UbicacionesAsync(Actor(), ct)).Where(l => PermiteUbicacion(l.Id)).ToArray();

    [HttpGet("")]
    public async Task<IActionResult> Index(string? ubicacionId, int pagina = 1, CancellationToken ct = default)
    {
        var actor = Actor();
        var locations = await UbicacionesAsync(ct);
        var location = ubicacionId ?? (User.IsInRole("inventario") ? UbicacionInventario.BodegaCentralId
            : User.FindFirstValue("sucursal_id") ?? SucursalTrabajo.Actual(HttpContext));
        if (location == "all" || string.IsNullOrWhiteSpace(location)) location = locations.FirstOrDefault()?.Id ?? "";
        if (!PermiteUbicacion(location) || locations.All(l => l.Id != location)) return Forbid();
        return View(await PageAsync(new() { UbicacionId = location }, locations, pagina, ct));
    }

    [HttpGet("productos")]
    public async Task<IActionResult> Buscar(string ubicacionId, string? q, CancellationToken ct)
    {
        if (!PermiteUbicacion(ubicacionId)) return Forbid();
        try { return Json(await mermas.BuscarAsync(ubicacionId, q ?? "", Actor(), ct)); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpGet("producto")]
    public async Task<IActionResult> Datos(string ubicacionId, string productoId, CancellationToken ct)
    {
        if (!PermiteUbicacion(ubicacionId)) return Forbid();
        try
        {
            var detail = await mermas.ProductoAsync(ubicacionId, productoId, Actor(), ct);
            return Json(new { detalle = detail, admiteDecimales = ReglasMerma.AdmiteDecimales(detail.Producto.Unidad) });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost("registrar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Registrar([Bind(Prefix = "Formulario")] RegistrarMermaForm form, CancellationToken ct)
    {
        if (!PermiteUbicacion(form.UbicacionId)) return Forbid();
        var actor = Actor();
        var locations = await UbicacionesAsync(ct);
        if (locations.All(l => l.Id != form.UbicacionId)) return BadRequest("La ubicación no existe o está inactiva.");
        try
        {
            ReglasMerma.Autorizar(form.UbicacionId, actor);
            if (ModelState.IsValid)
            {
                var result = await mermas.RegistrarAsync(new(form.UbicacionId, form.ProductoId, form.Cantidad, form.Unidad,
                    form.Motivo, form.OperacionId, form.LoteId), actor, ct);
                TempData["Success"] = result.Duplicado ? "Esta merma ya estaba registrada. No se descontó de nuevo."
                    : $"Merma registrada: {result.Merma.Cantidad:0.###} {result.Merma.Unidad} de {result.Merma.ProductoNombre}.";
                return RedirectToAction(nameof(Index), new { ubicacionId = form.UbicacionId });
            }
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex) { ModelState.AddModelError("", ex.Message); }
        return View("Index", await PageAsync(form, locations, 1, ct));
    }

    private async Task<MermasViewModel> PageAsync(RegistrarMermaForm form, IReadOnlyList<SucursalOpcion> ubicaciones, int pagina, CancellationToken ct)
    {
        var model = new MermasViewModel
        {
            Formulario = form, Ubicaciones = ubicaciones,
            Historial = await mermas.HistorialAsync(form.UbicacionId, pagina, Actor(), ct)
        };
        if (!string.IsNullOrWhiteSpace(form.ProductoId))
        {
            try { model.Producto = await mermas.ProductoAsync(form.UbicacionId, form.ProductoId, Actor(), ct); }
            catch (InvalidOperationException) { /* El usuario puede seleccionar otro producto sin perder el motivo. */ }
        }
        return model;
    }
}
