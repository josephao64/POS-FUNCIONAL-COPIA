using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin,inventario")]
[Route("dashboard/preferencias")]
public sealed class DashboardPreferencesController(SaveDashboardPreferenceHandler save) : Controller
{
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromBody] SaveDashboardPreference? request, CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Dashboard)) return BadRequest();
        var allowed = request.Dashboard switch
        {
            "operacion" => User.IsInRole("admin") || User.IsInRole("superadmin"),
            "bodega" => User.IsInRole("superadmin") || User.IsInRole("inventario"),
            _ => false
        };
        if (!allowed) return Forbid();

        var uid = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(uid)) return Forbid();
        try
        {
            var preference = await save.ExecuteAsync(uid, request, ct);
            return Ok(preference);
        }
        catch (ArgumentException)
        {
            return BadRequest(new { message = "La configuración del dashboard no es válida." });
        }
    }
}
