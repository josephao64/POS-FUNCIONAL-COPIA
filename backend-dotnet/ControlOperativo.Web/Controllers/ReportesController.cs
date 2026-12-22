using System.Globalization;
using System.Text;
using System.Data.Common;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin,encargado")]
[Route("reportes")]
public sealed partial class ReportesController(IReportesRepository reportes, ListarSucursales sucursales,
    ILogger<ReportesController>? logger = null) : Controller
{
    [HttpGet("cuentas-por-pagar")]
    public Task<IActionResult> CuentasPorPagar(ReportesFinancierosViewModel model, CancellationToken ct)
        => Financiero(model, false, ct);

    [HttpGet("proveedores")]
    public Task<IActionResult> Proveedores(ReportesFinancierosViewModel model, CancellationToken ct)
        => Financiero(model, true, ct);

    private async Task<IActionResult> Financiero(ReportesFinancierosViewModel model, bool proveedores, CancellationToken ct)
    {
        model.EsProveedores = proveedores;
        try
        {
            var scope = await ResolverSucursal(model.SucursalId, ct);
            if (scope.Error is not null) return scope.Error;
            model.SucursalId = scope.Branch;
            model.Sucursales = scope.Sucursales;
            if (proveedores)
            {
                ValidarPeriodo(model.Desde, model.Hasta);
                if (ModelState.IsValid) model.Proveedores = await reportes.ProveedoresAsync(scope.Branch!, model.Desde!.Value, model.Hasta!.Value, ct);
            }
            else
            {
                // Este reporte muestra la situación actual; las fechas no son filtros.
                ModelState.Remove(nameof(model.Desde)); ModelState.Remove(nameof(model.Hasta));
                model.Cuentas = await reportes.CuentasPorPagarAsync(scope.Branch!, ct);
            }
        }
        catch (DbException e)
        {
            logger?.LogError(e, "No se pudo consultar el reporte {Reporte}.", model.Titulo);
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            model.ErrorConsulta = "No se pudo consultar el reporte. Conservamos los filtros; intenta consultar de nuevo.";
        }
        return View("Financieros", model);
    }

    [HttpGet("cuentas-por-pagar/datos")]
    [HttpGet("cuentas-por-pagar.csv", Name = "CuentasPorPagarCsv")]
    public async Task<IActionResult> CuentasPorPagarDatos(string? sucursalId, CancellationToken ct)
    {
        var scope = await ResolverSucursal(sucursalId, ct);
        if (scope.Error is not null) return scope.Error;
        var data = await reportes.CuentasPorPagarAsync(scope.Branch!, ct);
        if (!EsCsv()) return Json(new { ok = true, data });
        return DescargarCsv("cuentas-por-pagar.csv",
            ["Proveedor", "Documento", "Sucursal", "Fecha", "Vencimiento", "Total", "Pagado", "Saldo", "Estado", "Días para vencer"],
            data.Select(x => new[] { TextoCsv(x.Proveedor), TextoCsv(x.Documento), TextoCsv(x.Sucursal), FechaCsv(x.Fecha),
                FechaCsv(x.Vencimiento), Numero(x.Total), Numero(x.Pagado), Numero(x.Saldo), TextoCsv(x.Estado),
                x.DiasParaVencer?.ToString(CultureInfo.InvariantCulture) ?? "" }));
    }

    [HttpGet("proveedores/datos")]
    [HttpGet("proveedores.csv", Name = "ProveedoresCsv")]
    public async Task<IActionResult> ProveedoresDatos(DateOnly? desde, DateOnly? hasta, string? sucursalId, CancellationToken ct)
    {
        ValidarPeriodo(desde, hasta);
        if (!ModelState.IsValid) return BadRequest(new { ok = false, message = "Indica un periodo válido para consultar proveedores." });
        var scope = await ResolverSucursal(sucursalId, ct);
        if (scope.Error is not null) return scope.Error;
        var data = await reportes.ProveedoresAsync(scope.Branch!, desde!.Value, hasta!.Value, ct);
        if (!EsCsv()) return Json(new { ok = true, data });
        return DescargarCsv($"proveedores-{desde:yyyy-MM-dd}-{hasta:yyyy-MM-dd}.csv",
            ["Proveedor", "Estado", "Comprado en el periodo", "Pagado en el periodo", "Saldo actual", "Vencido actual"],
            data.Select(x => new[] { TextoCsv(x.Nombre), TextoCsv(x.Activo ? "Activo" : "Inactivo"),
                Numero(x.Comprado), Numero(x.Pagado), Numero(x.Saldo), Numero(x.Vencido) }));
    }

    private void ValidarPeriodo(DateOnly? desde, DateOnly? hasta)
    {
        foreach (var campo in new[] { ("Desde", desde, "inicial"), ("Hasta", hasta, "final") })
        {
            if (campo.Item2 is null || ModelState[campo.Item1]?.Errors.Count > 0)
            {
                ModelState[campo.Item1]?.Errors.Clear();
                ModelState.AddModelError(campo.Item1, $"Indica una fecha {campo.Item3} válida.");
            }
        }
        if (hasta < desde) ModelState.AddModelError("Hasta", "La fecha final debe ser igual o posterior a la inicial.");
    }

    private bool EsCsv() => Request.Path.Value?.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) == true;
    private static string FechaCsv(DateOnly? fecha) => fecha?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    private FileContentResult DescargarCsv(string nombre, string[] columnas, IEnumerable<string[]> filas)
    {
        var csv = new StringBuilder(string.Join(",", columnas.Select(TextoCsv)) + "\r\n");
        foreach (var fila in filas) csv.Append(string.Join(",", fila)).Append("\r\n");
        var encoding = new UTF8Encoding(true);
        return File(encoding.GetPreamble().Concat(encoding.GetBytes(csv.ToString())).ToArray(), "text/csv; charset=utf-8", nombre);
    }

    [HttpGet("compras")]
    public async Task<IActionResult> Compras(ComprasProductosViewModel model, CancellationToken ct)
    {
        try
        {
            var scope = await ResolverSucursal(model.SucursalId, ct);
            if (scope.Error is not null) return scope.Error;
            model.SucursalId = scope.Branch;
            model.Sucursales = scope.Sucursales;
            ValidarPeriodo(model.Desde, model.Hasta);
            if (!string.IsNullOrEmpty(model.Tipo) && model.Tipo is not ("Contado" or "Crédito"))
                ModelState.AddModelError(nameof(model.Tipo), "Selecciona Contado, Crédito o Todos.");
            if (ModelState.IsValid)
                model.Reporte = await reportes.ComprasProductosAsync(new(model.Desde!.Value, model.Hasta!.Value,
                    scope.Branch!, model.Proveedor, model.Tipo), ct);
        }
        catch (DbException e)
        {
            logger?.LogError(e, "No se pudo consultar el reporte de compras por producto.");
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            model.ErrorConsulta = "No se pudo consultar el reporte. Conservamos los filtros; intenta consultar de nuevo.";
        }
        return View(model);
    }

    [HttpGet("compras-productos")]
    [HttpGet("compras-productos.csv", Name = "ComprasProductosCsv")]
    public async Task<IActionResult> ComprasProductos(DateOnly? desde, DateOnly? hasta, string? sucursalId,
        string? proveedor, string? tipo, CancellationToken ct)
    {
        if (!ModelState.IsValid || desde is null || hasta is null || hasta < desde)
            return BadRequest(new { ok = false, message = "Indica fechas válidas y un periodo con inicio anterior o igual al final." });
        if (!string.IsNullOrEmpty(tipo) && tipo is not ("Contado" or "Crédito"))
            return BadRequest(new { ok = false, message = "El tipo debe ser Contado o Crédito." });
        var scope = await ResolverSucursal(sucursalId, ct);
        if (scope.Error is not null) return scope.Error;
        var data = await reportes.ComprasProductosAsync(new(desde.Value, hasta.Value, scope.Branch!, proveedor, tipo), ct);
        if (!EsCsv()) return Json(new { ok = true, data });
        return DescargarCsv($"compras-productos-{desde:yyyy-MM-dd}-{hasta:yyyy-MM-dd}.csv",
            ["Producto", "Cantidad", "Total", "Compras", "Precio promedio", "Precio mínimo", "Precio máximo", "Proveedores"],
            data.Filas.Select(row => new[] { TextoCsv(row.Producto), Numero(row.Cantidad), Numero(row.Total),
                row.Compras.ToString(CultureInfo.InvariantCulture), Numero(row.Promedio), Numero(row.PrecioMin),
                Numero(row.PrecioMax), TextoCsv(row.Proveedores) }));
    }

    private async Task<(string? Branch, IReadOnlyList<SucursalResumen> Sucursales, IActionResult? Error)>
        ResolverSucursal(string? requested, CancellationToken ct)
    {
        var isSuper = User.IsInRole("superadmin");
        var branch = isSuper ? (string.IsNullOrWhiteSpace(requested) ? "all" : requested)
            : User.FindFirst("sucursal_id")?.Value;
        if (string.IsNullOrWhiteSpace(branch) || (!isSuper && !string.IsNullOrEmpty(requested) && requested != branch))
            return (null, [], Forbid());
        var branches = await sucursales.EjecutarAsync(ct);
        if (branch != "all" && !branches.Any(s => s.Id == branch)) return (null, [], NotFound());
        return (branch, isSuper ? branches : branches.Where(s => s.Id == branch).ToArray(), null);
    }

    private static string Numero(decimal value) => value.ToString(CultureInfo.InvariantCulture);
    private static string TextoCsv(string value)
    {
        // Evita interpretar nombres de productos/proveedores como fórmulas al abrir en Excel.
        if (value.TrimStart().StartsWith('=') || value.TrimStart().StartsWith('+')
            || value.TrimStart().StartsWith('-') || value.TrimStart().StartsWith('@')
            || value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
