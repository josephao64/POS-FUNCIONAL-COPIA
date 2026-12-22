using System.Data.Common;
using System.Globalization;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Web.Models;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin,encargado")]
[Route("finanzas/reporte-mensual")]
public sealed class ReporteMensualController(ControlOperativoDbContext db, IReporteMensualRepository reportes,
    ILogger<ReporteMensualController> logger) : Controller
{
    private static readonly string[] Secciones = ["control", "ventas", "efectivo", "tarjetas", "pedidosya",
        "compras-generales", "compras-proveedores", "gastos", "comparativo"];

    [HttpGet("")]
    public async Task<IActionResult> Index(ConsultaReporteMensual consulta, CancellationToken ct)
    {
        var scope = await PrepararAsync(consulta, ct);
        if (scope is null) return Forbid();
        if (!ModelState.IsValid) return BadRequest(ModelState);
        ViewData["PuedeExportar"] = User.PuedeAcceder("reporte-mensual", "exportar");
        return View(new ReporteMensualViewModel
        {
            Mes = consulta.Mes, SucursalId = consulta.SucursalId!, EmpresaNombre = scope.EmpresaNombre,
            SucursalNombre = scope.SucursalNombre, Sucursales = scope.Sucursales,
            PuedeConsolidar = User.IsInRole("superadmin")
        });
    }

    [HttpGet("datos")]
    public async Task<IActionResult> Datos(ConsultaReporteMensual consulta, CancellationToken ct)
    {
        var scope = await PrepararAsync(consulta, ct);
        if (scope is null) return Forbid();
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var report = await reportes.ConsultarAsync(scope.Filtro, ct);
            var section = report.Secciones.Single(x => x.Clave == consulta.Seccion);
            const int size = 25;
            var pages = Math.Max(1, (int)Math.Ceiling(section.Filas.Count / (decimal)size));
            var page = Math.Min(consulta.Pagina, pages);
            return Json(new { section.Clave, section.Titulo, section.Indicadores, section.Columnas,
                filas = section.Filas.Skip((page - 1) * size).Take(size), section.Graficos, section.Notas,
                total = section.Filas.Count, pagina = page, paginas = pages });
        }
        catch (DbException ex)
        {
            logger.LogError(ex, "No se pudo consultar el reporte mensual.");
            return Problem("No se pudo consultar el reporte mensual. Conserva los filtros y vuelve a intentarlo.", statusCode: 503);
        }
    }

    [HttpGet("excel")]
    public Task<IActionResult> Excel(ConsultaReporteMensual consulta, CancellationToken ct) => ExportarAsync(consulta, false, ct);

    [HttpGet("pdf")]
    public Task<IActionResult> Pdf(ConsultaReporteMensual consulta, CancellationToken ct) => ExportarAsync(consulta, true, ct);

    private async Task<IActionResult> ExportarAsync(ConsultaReporteMensual consulta, bool pdf, CancellationToken ct)
    {
        if (!User.PuedeAcceder("reporte-mensual", "ver") || !User.PuedeAcceder("reporte-mensual", "exportar")) return Forbid();
        var scope = await PrepararAsync(consulta, ct);
        if (scope is null) return Forbid();
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var report = await reportes.ConsultarAsync(scope.Filtro, ct);
            var section = Request.Query.ContainsKey("seccion") ? consulta.Seccion : null;
            var filters = string.Join(" · ", new[] {
                consulta.Metodo.Length > 0 ? $"Pago {consulta.Metodo}" : "",
                consulta.Modalidad.Length > 0 ? $"Modalidad {consulta.Modalidad}" : "",
                consulta.Cajero.Length > 0 ? $"Cajero {consulta.Cajero}" : "",
                consulta.Estado.Length > 0 ? $"Estado {consulta.Estado}" : "",
                consulta.Desde.HasValue ? $"Desde {consulta.Desde:dd/MM/yyyy}" : "",
                consulta.Hasta.HasValue ? $"Hasta {consulta.Hasta:dd/MM/yyyy}" : "",
                consulta.Proveedor.Length > 0 ? $"Proveedor {consulta.Proveedor}" : "",
                consulta.Categoria.Length > 0 ? $"Categoría {consulta.Categoria}" : "",
                consulta.Buscar.Length > 0 ? $"Búsqueda {consulta.Buscar}" : ""
            }.Where(x => x.Length > 0));
            var bytes = pdf
                ? ReporteMensualPdf.Create(report, scope.EmpresaNombre, scope.SucursalNombre, filters, section)
                : ReporteMensualExcel.Create(report, scope.EmpresaNombre, scope.SucursalNombre, filters, section);
            return File(bytes, pdf ? "application/pdf" : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"reporte-mensual-{consulta.Mes}-{section ?? "completo"}.{(pdf ? "pdf" : "xlsx")}");
        }
        catch (DbException ex)
        {
            logger.LogError(ex, "No se pudo exportar el reporte mensual.");
            return Problem("No se pudo consultar el reporte para exportarlo. Intenta nuevamente.", statusCode: 503);
        }
    }

    private sealed record Alcance(FiltroReporteMensual Filtro, string EmpresaNombre, string SucursalNombre,
        IReadOnlyList<SucursalOpcion> Sucursales);

    private async Task<Alcance?> PrepararAsync(ConsultaReporteMensual query, CancellationToken ct)
    {
        query.Metodo = (query.Metodo ?? "").Trim();
        query.Modalidad = (query.Modalidad ?? "").Trim();
        query.Estado = (query.Estado ?? "").Trim();
        query.Cajero = (query.Cajero ?? "").Trim();
        query.Proveedor = (query.Proveedor ?? "").Trim();
        query.Categoria = (query.Categoria ?? "").Trim();
        query.Buscar = (query.Buscar ?? "").Trim();
        if (!User.PuedeAcceder("reporte-mensual", "ver")) return null;
        var empresa = User.FindFirst("empresa_id")?.Value;
        if (string.IsNullOrWhiteSpace(empresa)) return null;
        if (!DateOnly.TryParseExact(query.Mes + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var month) || month.Year is < 1900 or > 9998)
            ModelState.AddModelError(nameof(query.Mes), "Selecciona un mes válido.");
        if (!Secciones.Contains(query.Seccion) || query.Pagina < 1)
            ModelState.AddModelError(nameof(query.Seccion), "Selecciona una sección y página válidas.");
        if (query.Metodo is not ("" or "Efectivo" or "Tarjeta" or "PedidosYa" or "Cortesia")
            || query.Modalidad is not ("" or "Mesa" or "ParaLlevar" or "PedidosYa")
            || query.Estado is not ("" or "Completada" or "Anulada"))
            ModelState.AddModelError("Filtros", "Los filtros seleccionados no son válidos.");
        if (month != default && (query.Desde.HasValue && (query.Desde < month || query.Desde >= month.AddMonths(1))
            || query.Hasta.HasValue && (query.Hasta < month || query.Hasta >= month.AddMonths(1))
            || query.Desde.HasValue && query.Hasta.HasValue && query.Desde > query.Hasta))
            ModelState.AddModelError("Fechas", "El rango debe estar dentro del mes y en orden cronológico.");
        if (new[] { query.Cajero, query.Proveedor, query.Categoria, query.Buscar }.Any(x => x.Length > 180))
            ModelState.AddModelError("Busqueda", "La búsqueda admite hasta 180 caracteres.");
        var all = await db.Sucursales.AsNoTracking().Where(x => x.EmpresaId == empresa
            && x.Id != UbicacionInventario.BodegaCentralId).OrderBy(x => x.Nombre).Select(x => new { x.Id, x.Nombre }).ToListAsync(ct);
        var isSuper = User.IsInRole("superadmin");
        var branch = User.FindFirst("sucursal_id")?.Value;
        var branches = isSuper ? all : all.Where(x => x.Id == branch).ToList();
        query.SucursalId = string.IsNullOrWhiteSpace(query.SucursalId) ? branch ?? (isSuper ? "all" : "") : query.SucursalId;
        if ((!isSuper && query.SucursalId != branch) || query.SucursalId != "all" && !branches.Any(x => x.Id == query.SucursalId)) return null;
        var ids = query.SucursalId == "all" ? branches.Select(x => x.Id).ToArray() : new[] { query.SucursalId! };
        var name = query.SucursalId == "all" ? "Todas las sucursales" : branches.Single(x => x.Id == query.SucursalId).Nombre;
        var companyName = await db.Empresas.AsNoTracking().Where(x => x.Id == empresa).Select(x => x.Nombre).SingleOrDefaultAsync(ct);
        if (companyName is null) return null;
        return new(new(empresa, ids, month.Year, month.Month, query.Metodo, query.Modalidad, query.Cajero,
            query.Estado, query.Desde, query.Hasta, query.Proveedor, query.Categoria, query.Buscar), companyName, name,
            branches.Select(x => new SucursalOpcion(x.Id, x.Nombre)).ToArray());
    }
}
