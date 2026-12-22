using System.Security.Claims;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin")]
[Route("historial-comandas/configuracion")]
public sealed class HistorialComandasConfiguracionController(ControlOperativoDbContext db) : Controller
{
    [HttpPost("")]
    [Authorize(Roles = "admin,superadmin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditarConfiguracion(string sucursalId, string periodo, int horas, int? conservacionDias, CancellationToken ct)
    {
        var empresa = User.FindFirst("empresa_id")?.Value;
        if (string.IsNullOrWhiteSpace(empresa) || (!User.IsInRole("superadmin") && User.FindFirst("sucursal_id")?.Value != sucursalId))
            return Forbid();
        if (!await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM sucursales WHERE id={sucursalId} AND empresa_id={empresa}) AS "Value"
            """).SingleAsync(ct)) return Forbid();
        if (periodo is not ("Dia" or "Horas") || horas is < 1 or > 8760 || conservacionDias is < 1 or > 36500)
        {
            TempData["Error"] = "El periodo o la conservación no son válidos.";
            return RedirectToAction("Index", "HistorialComandas", new { sucursalId });
        }
        var actor = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO comanda_historial_config(sucursal_id,periodo,horas,conservacion_dias,actualizado_por)
            VALUES ({sucursalId},{periodo},{horas},{conservacionDias},{actor})
            ON CONFLICT(sucursal_id) DO UPDATE SET periodo=EXCLUDED.periodo, horas=EXCLUDED.horas,
                conservacion_dias=EXCLUDED.conservacion_dias, actualizado_por=EXCLUDED.actualizado_por, actualizado_at=now()
            """, ct);
        TempData["Success"] = "Configuración guardada.";
        return RedirectToAction("Index", "HistorialComandas", new { sucursalId });
    }
}

