using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin")]
[Route("descuentos")]
public sealed class DescuentosController(
    GestionarDescuentosPos descuentos,
    ControlOperativoDbContext db) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(
        [FromQuery] string? sucursalId,
        [FromQuery] string? q,
        [FromQuery] string? estado,
        [FromQuery] string? tipo,
        CancellationToken ct)
    {
        var isSuperadmin = User.IsInRole("superadmin");
        var userBranch = User.FindFirst("sucursal_id")?.Value;
        if (!isSuperadmin && string.IsNullOrWhiteSpace(userBranch)) return Forbid();

        var activeBranch = isSuperadmin
            ? (string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId.Trim())
            : userBranch!;

        var allItems = await descuentos.ListarAdminAsync(activeBranch, isSuperadmin, ct);
        var usuariosAsignables = await descuentos.ListarUsuariosAsignablesAsync(
            isSuperadmin ? "all" : activeBranch,
            isSuperadmin,
            ct);
        var sucursales = await db.Sucursales.AsNoTracking()
            .Where(s => s.Activa)
            .OrderBy(s => s.Nombre)
            .ToListAsync(ct);

        var filterEstado = string.IsNullOrWhiteSpace(estado) ? "active" : estado.Trim().ToLowerInvariant();
        var filterTipo = string.IsNullOrWhiteSpace(tipo) ? "all" : tipo.Trim().ToLowerInvariant();
        var search = (q ?? "").Trim();

        IEnumerable<PosDescuentoAdminItem> filtered = allItems;
        if (filterEstado == "active")
            filtered = filtered.Where(x => x.Activo);
        else if (filterEstado == "inactive")
            filtered = filtered.Where(x => !x.Activo);

        if (filterTipo == "cortesia")
            filtered = filtered.Where(x => x.EsCortesia);
        else if (filterTipo == "parcial")
            filtered = filtered.Where(x => !x.EsCortesia);

        if (search.Length > 0)
        {
            filtered = filtered.Where(x =>
                x.Codigo.Contains(search, StringComparison.OrdinalIgnoreCase)
                || x.Nombre.Contains(search, StringComparison.OrdinalIgnoreCase)
                || x.SucursalNombre.Contains(search, StringComparison.OrdinalIgnoreCase)
                || x.UsuariosAutorizados.Any(u => u.Username.Contains(search, StringComparison.OrdinalIgnoreCase)));
        }

        var visibleList = filtered.ToArray();
        var vm = new DescuentosIndexViewModel(
            EsSuperadmin: isSuperadmin,
            SucursalUsuario: userBranch ?? "",
            SucursalSeleccionada: activeBranch,
            Query: search,
            Estado: filterEstado,
            Tipo: filterTipo,
            TotalActivos: allItems.Count(x => x.Activo),
            TotalCortesias: allItems.Count(x => x.Activo && x.EsCortesia),
            TotalParciales: allItems.Count(x => x.Activo && !x.EsCortesia),
            Descuentos: visibleList,
            UsuariosAsignables: usuariosAsignables,
            Sucursales: sucursales.Select(s => new DescuentoSucursalOpcion(s.Id, s.Nombre)).ToArray());

        ViewData["Title"] = "Descuentos y cortesías";
        return View(vm);
    }

    [HttpPost("guardar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Guardar([FromBody] GuardarDescuentoPosSolicitud? input, CancellationToken ct)
    {
        if (input is null)
            return BadRequest(new { ok = false, message = "Completa los datos del descuento." });

        var isSuperadmin = User.IsInRole("superadmin");
        var userBranch = User.FindFirst("sucursal_id")?.Value;
        if (!isSuperadmin && string.IsNullOrWhiteSpace(userBranch))
            return StatusCode(403, new { ok = false, message = "Tu cuenta no tiene sucursal asignada." });

        var uid = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
        var username = User.Identity?.Name ?? "";
        var role = User.FindFirstValue(ClaimTypes.Role) ?? "";
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();

        try
        {
            var saved = await descuentos.GuardarAsync(input, userBranch, isSuperadmin, uid, username, role, ip, ct);
            return Ok(new { ok = true, item = saved, message = "Descuento guardado correctamente." });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { ok = false, message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
    }

    [HttpPost("{id}/estado")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CambiarEstado(string id, [FromBody] CambiarEstadoDescuentoRequest? input, CancellationToken ct)
    {
        if (input is null)
            return BadRequest(new { ok = false, message = "Solicitud inválida." });

        var isSuperadmin = User.IsInRole("superadmin");
        var userBranch = User.FindFirst("sucursal_id")?.Value;
        if (!isSuperadmin && string.IsNullOrWhiteSpace(userBranch))
            return StatusCode(403, new { ok = false, message = "Tu cuenta no tiene sucursal asignada." });

        var uid = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
        var username = User.Identity?.Name ?? "";
        var role = User.FindFirstValue(ClaimTypes.Role) ?? "";
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();

        try
        {
            var updated = await descuentos.CambiarEstadoAsync(id, input.Activo, userBranch, isSuperadmin, uid, username, role, ip, ct);
            if (!updated) return NotFound(new { ok = false, message = "Descuento no encontrado." });
            return Ok(new { ok = true, activo = input.Activo, message = input.Activo ? "Descuento activado." : "Descuento desactivado." });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { ok = false, message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
    }

    public sealed record CambiarEstadoDescuentoRequest(bool Activo);
}

public sealed record DescuentoSucursalOpcion(string Id, string Nombre);

public sealed record DescuentosIndexViewModel(
    bool EsSuperadmin,
    string SucursalUsuario,
    string SucursalSeleccionada,
    string Query,
    string Estado,
    string Tipo,
    int TotalActivos,
    int TotalCortesias,
    int TotalParciales,
    IReadOnlyList<PosDescuentoAdminItem> Descuentos,
    IReadOnlyList<PosDescuentoUsuarioResumen> UsuariosAsignables,
    IReadOnlyList<DescuentoSucursalOpcion> Sucursales);
