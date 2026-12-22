using System.Data.Common;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin,encargado")]
[Route("reportes/compras-gastos")]
public sealed class ReporteComprasGastosController(IReportesRepository reportes, ListarSucursales sucursales,
    ILogger<ReporteComprasGastosController>? logger = null) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(ComprasGastosReporteViewModel model, CancellationToken ct)
    {
        if (!await PrepararAsync(model, ct)) return Forbid();
        try
        {
            if (Validar(model))
                model.Reporte = await ConsultarAsync(model, ct);
        }
        catch (DbException e)
        {
            logger?.LogError(e, "No se pudo consultar el reporte de compras y gastos.");
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            model.ErrorConsulta = "No se pudo consultar el reporte. Conservamos los filtros; intenta de nuevo.";
        }
        return View("~/Views/Reportes/ComprasGastos.cshtml", model);
    }

    [HttpGet(".xlsx", Name = "ReporteComprasGastosExcel")]
    public async Task<IActionResult> Excel(ComprasGastosReporteViewModel model, CancellationToken ct)
    {
        if (!await PrepararAsync(model, ct)) return Forbid();
        if (!Validar(model)) return BadRequest(new { ok = false, message = "Indica filtros válidos para generar el reporte." });
        try
        {
            model.Reporte = await ConsultarAsync(model, ct);
            var bytes = ReporteComprasGastosExcelWriter.Create(model);
            return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"compras-gastos-{model.Desde:yyyy-MM-dd}-{model.Hasta:yyyy-MM-dd}.xlsx");
        }
        catch (DbException e)
        {
            logger?.LogError(e, "No se pudo exportar el reporte de compras y gastos.");
            return Problem("No se pudo consultar el reporte para exportarlo.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private async Task<bool> PrepararAsync(ComprasGastosReporteViewModel model, CancellationToken ct)
    {
        model.EsSuperadmin = User.IsInRole("superadmin");
        var branches = await sucursales.EjecutarAsync(ct);
        model.Sucursales = model.EsSuperadmin ? branches : branches.Where(x => x.Id == User.FindFirst("sucursal_id")?.Value).ToArray();
        if (model.EsSuperadmin)
        {
            model.SucursalId = string.IsNullOrWhiteSpace(model.SucursalId) ? "all" : model.SucursalId;
            return model.SucursalId == "all" || branches.Any(x => x.Id == model.SucursalId);
        }

        var branch = User.FindFirst("sucursal_id")?.Value;
        if (string.IsNullOrWhiteSpace(branch)) return false;
        if (!string.IsNullOrWhiteSpace(model.SucursalId) && model.SucursalId != branch) return false;
        model.SucursalId = branch;
        return branches.Any(x => x.Id == branch);
    }

    private bool Validar(ComprasGastosReporteViewModel model)
    {
        foreach (var field in new[] { (nameof(model.Desde), model.Desde, "inicial"), (nameof(model.Hasta), model.Hasta, "final") })
        {
            if (field.Item2 is null || ModelState[field.Item1]?.Errors.Count > 0)
            {
                ModelState[field.Item1]?.Errors.Clear();
                ModelState.AddModelError(field.Item1, $"Indica una fecha {field.Item3} válida.");
            }
        }
        if (model.Desde.HasValue && model.Hasta.HasValue && model.Desde > model.Hasta)
            ModelState.AddModelError(nameof(model.Hasta), "La fecha final debe ser igual o posterior a la inicial.");
        if (model.TipoMovimiento is not ("todos" or "compra" or "gasto"))
            ModelState.AddModelError(nameof(model.TipoMovimiento), "Selecciona compras, gastos o ambos.");
        if (model.FormaPago is not ("" or "Efectivo" or "Transferencia" or "Tarjeta" or "Cheque" or "Depósito" or "Crédito" or "No especificado"))
            ModelState.AddModelError(nameof(model.FormaPago), "Selecciona un método de pago válido.");
        return ModelState.IsValid;
    }

    private Task<ReporteComprasGastos> ConsultarAsync(ComprasGastosReporteViewModel model, CancellationToken ct) =>
        reportes.ComprasGastosAsync(new(model.Desde!.Value, model.Hasta!.Value, model.SucursalId!,
            model.TipoMovimiento, model.Buscar, model.FormaPago), ct);
}
