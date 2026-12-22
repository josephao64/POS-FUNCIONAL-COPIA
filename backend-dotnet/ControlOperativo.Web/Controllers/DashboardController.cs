using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin")]
[Route("finanzas/dashboard")]
public sealed class DashboardController(ConsultarHomeDashboard dashboard, GestionarProductos productos, GetDashboardPreference preferences) : Controller
{
    private static readonly string[] Filters = ["Abiertas", "Pendiente", "En revisión", "Resuelta", "Todas"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? sucursalId, string? estadoIncidencias, bool completadas = false,
        DateOnly? desde = null, DateOnly? hasta = null, CancellationToken ct = default)
    {
        var branch = await ResolveBranch(sucursalId, ct);
        if (branch.Error is not null) return branch.Error;
        var filter = Filters.Contains(estadoIncidencias) ? estadoIncidencias! : "Abiertas";
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var periodUntil = hasta ?? today;
        var periodFrom = desde ?? new DateOnly(periodUntil.Year, periodUntil.Month, 1);
        if (periodFrom > periodUntil || periodUntil > today || periodUntil.DayNumber - periodFrom.DayNumber > 89
            || periodFrom.DayNumber < periodUntil.DayNumber - periodFrom.DayNumber + 1)
            return BadRequest("El periodo debe ser válido, no futuro y no superar 90 días.");
        var data = await dashboard.ObtenerAsync(branch.Id!, User.FindFirstValue(ClaimTypes.NameIdentifier)!, filter, periodFrom, periodUntil, ct);
        var uid = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return View(new HomeDashboardViewModel { Data = data, SucursalId = branch.Id!, Sucursales = await productos.SucursalesAsync(ct),
            EstadoIncidencias = filter, MostrarCompletados = completadas, Fecha = today, PeriodoDesde = periodFrom, PeriodoHasta = periodUntil,
            Preference = await preferences.ExecuteAsync(uid, "operacion", ct) });
    }

    [HttpPost("incidencias/{id}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ActualizarIncidencia(string id, string estado, string? sucursalId, string? estadoIncidencias, bool completadas,
        DateOnly? desde, DateOnly? hasta, CancellationToken ct)
    {
        var branch = await ResolveBranch(sucursalId, ct);
        if (branch.Error is not null) return branch.Error;
        try
        {
            await dashboard.ActualizarIncidenciaAsync(id, branch.Id!, estado, User.FindFirstValue(ClaimTypes.NameIdentifier)!,
                User.Identity?.Name ?? "", User.FindFirstValue(ClaimTypes.Role) ?? "admin", HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
            TempData["Success"] = estado == "Resuelta" ? "Incidencia resuelta." : "Incidencia marcada en revisión.";
        }
        catch (KeyNotFoundException) { return NotFound(); }
        return RedirectToAction(nameof(Index), new { sucursalId = branch.Id, estadoIncidencias, completadas, desde, hasta });
    }

    private async Task<(string? Id, IActionResult? Error)> ResolveBranch(string? requested, CancellationToken ct)
    {
        var branches = await productos.SucursalesAsync(ct);
        var id = User.IsInRole("superadmin") ? (string.IsNullOrWhiteSpace(requested) ? "all" : requested) : User.FindFirst("sucursal_id")?.Value;
        if (string.IsNullOrWhiteSpace(id)) return (null, Forbid());
        if (id != "all" && branches.All(x => x.Id != id)) return (null, NotFound());
        return (id, null);
    }
}
