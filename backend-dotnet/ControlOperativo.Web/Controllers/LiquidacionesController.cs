using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin")]
[Route("finanzas/liquidaciones")]
public sealed class LiquidacionesController(GestionarLiquidaciones liquidaciones, GestionarProductos productos) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(DateOnly? desde, DateOnly? hasta, string? sucursalId, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var start = desde ?? new DateOnly(today.Year, today.Month, 1);
        var end = hasta ?? today;
        var superadmin = User.IsInRole("superadmin");
        var scope = User.FindFirst("sucursal_id")?.Value;
        var branch = superadmin ? (string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId) : scope;
        if (string.IsNullOrWhiteSpace(branch)) return Forbid();
        var branches = await productos.SucursalesAsync(ct);
        if (superadmin && branch != "all" && branches.All(x => x.Id != branch)) return NotFound();
        var model = new LiquidacionesIndexViewModel { Desde = start, Hasta = end, SucursalId = branch, EsSuperadmin = superadmin, Sucursales = branches };
        if (end >= start) model.Cierres = await liquidaciones.EstadosAsync(branch, start, end, ct);
        else ModelState.AddModelError(nameof(hasta), "La fecha final debe ser igual o posterior a la inicial.");
        return View(model);
    }

    [HttpGet("reporte")]
    [HttpGet("/reportes/liquidaciones")]
    [HttpGet("/reportes/liquidaciones/datos", Name = "ReporteLiquidacionesDatos")]
    [HttpGet("/reportes/liquidaciones.xlsx", Name = "ReporteLiquidacionesExcel")]
    public async Task<IActionResult> Reporte(DateOnly? desde, DateOnly? hasta, string? sucursalId, string? estado, string? cajero, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var start = desde ?? today; var end = hasta ?? today;
        var path = Request.Path.Value ?? "";
        var dataRequest = path.EndsWith("/datos", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);
        var invalidDate = ModelState[nameof(desde)]?.Errors.Count > 0 || ModelState[nameof(hasta)]?.Errors.Count > 0
            || (dataRequest && (!Request.Query.ContainsKey(nameof(desde)) || !Request.Query.ContainsKey(nameof(hasta))));
        if (invalidDate && dataRequest) return BadRequest(new { ok = false, message = "Indica un periodo válido." });
        var superadmin = User.IsInRole("superadmin"); var scope = User.FindFirst("sucursal_id")?.Value;
        var branch = superadmin ? (string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId) : scope;
        if (string.IsNullOrWhiteSpace(branch)) return Forbid();
        var branches = await productos.SucursalesAsync(ct);
        if (superadmin && branch != "all" && branches.All(x => x.Id != branch)) return NotFound();
        if (estado is not (null or "" or "Pendiente" or "Parcial" or "Liquidado")) return BadRequest("Estado de liquidación inválido.");
        if (dataRequest && end < start) return BadRequest(new { ok = false, message = "La fecha final debe ser igual o posterior a la inicial." });
        if (invalidDate) ModelState.AddModelError(nameof(desde), "Indica fechas válidas para consultar.");
        var report = end >= start && !invalidDate ? await liquidaciones.ReporteAsync(branch, start, end, estado, cajero, ct)
            : new ReporteLiquidacion(start, end, new ReporteLiquidacionResumen(0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0), [], [], []);
        var model = new ReporteLiquidacionViewModel { Desde=start, Hasta=end, SucursalId=branch, Estado=estado??"", Cajero=cajero??"",
            EsSuperadmin=superadmin, Sucursales=branches, Reporte=report };
        if (end < start) ModelState.AddModelError(nameof(hasta), "La fecha final debe ser igual o posterior a la inicial.");
        if (path.EndsWith("/datos", StringComparison.OrdinalIgnoreCase)) return Json(new { ok = true, data = report });
        if (path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) return ReporteExcel(report, branch, estado ?? "", cajero ?? "", branches);
        return View(model);
    }

    private FileContentResult ReporteExcel(ReporteLiquidacion reporte, string branch, string estado, string cajero, IReadOnlyList<SucursalOpcion> branches)
    {
        var content = ReporteLiquidacionExcelWriter.Create(reporte, branch, estado, cajero, branches);
        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"liquidaciones-{reporte.Desde:yyyy-MM-dd}-{reporte.Hasta:yyyy-MM-dd}.xlsx");
    }
}
