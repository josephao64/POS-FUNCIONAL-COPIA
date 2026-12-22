using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using System.Text;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin,encargado")]
[Route("finanzas/historial-pagos")]
public sealed class HistorialPagosController(GestionarHistorialPagos historial, GestionarProductos productos) : Controller
{
    [HttpGet("")]
    [HttpGet("/reportes/pagos")]
    [HttpGet("/reportes/pagos/datos")]
    [HttpGet("/reportes/pagos.csv", Name = "ReportePagosCsv")]
    public async Task<IActionResult> Index(string? sucursalId, DateOnly? desde, DateOnly? hasta, string? grupo, string? tipo,
        string? beneficiario, string? formaPago, string? pagadoPor, string? referencia, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var from = desde ?? today; var to = hasta ?? today;
        var path = Request.Path.Value ?? "";
        var dataRequest = path.EndsWith("/datos", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
        var invalidDate = ModelState[nameof(desde)]?.Errors.Count > 0 || ModelState[nameof(hasta)]?.Errors.Count > 0
            || (dataRequest && (!Request.Query.ContainsKey(nameof(desde)) || !Request.Query.ContainsKey(nameof(hasta))));
        if (invalidDate && dataRequest) return BadRequest(new { ok = false, message = "Indica un periodo válido." });
        if (invalidDate)
        {
            ModelState.AddModelError(nameof(desde), "Indica fechas válidas para consultar.");
        }
        var isSuper = User.IsInRole("superadmin"); var scope = User.FindFirst("sucursal_id")?.Value;
        var branch = isSuper ? (string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId) : scope;
        if (string.IsNullOrWhiteSpace(branch)) return Forbid();
        var branches = await productos.SucursalesAsync(ct);
        if (isSuper && branch != "all" && branches.All(x => x.Id != branch)) return NotFound();
        if (dataRequest && to < from) return BadRequest(new { ok = false, message = "La fecha final debe ser igual o posterior a la inicial." });
        if (to < from || invalidDate)
        {
            if (to < from) ModelState.AddModelError(nameof(hasta), "La fecha final debe ser igual o posterior a la inicial.");
            return View(new HistorialPagosViewModel { Movimientos = [], Sucursales = branches.Select(x => (x.Id, x.Nombre)).ToArray(),
                SucursalId = branch, Desde = from, Hasta = to, Grupo = grupo ?? "", Tipo = tipo ?? "", Beneficiario = beneficiario ?? "",
                FormaPago = formaPago ?? "", PagadoPor = pagadoPor ?? "", Referencia = referencia ?? "", Tipos = [], FormasPago = [] });
        }
        var all = await historial.ListarAsync(branch, from, to, ct);
        var filtered = all.Where(x => (string.IsNullOrEmpty(grupo) || x.Grupo == grupo)
            && (string.IsNullOrEmpty(tipo) || x.Tipo == tipo)
            && (string.IsNullOrWhiteSpace(beneficiario) || x.Beneficiario.Contains(beneficiario.Trim(), StringComparison.CurrentCultureIgnoreCase))
            && (string.IsNullOrEmpty(formaPago) || x.FormaPago == formaPago)
            && (string.IsNullOrEmpty(pagadoPor) || (x.PagadoPor.Length == 0 ? "Sucursal" : x.PagadoPor) == pagadoPor)
            && (string.IsNullOrWhiteSpace(referencia) || ($"{x.Referencia} {x.Descripcion}").Contains(referencia.Trim(), StringComparison.CurrentCultureIgnoreCase)))
            .ToArray();
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            var rows = filtered.Select(x => new[] { Csv(x.FechaAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                Csv(x.Sucursal), Csv(x.Grupo), Csv(x.Tipo), Csv(x.Beneficiario), Csv(x.Descripcion), Csv(x.FormaPago), Csv(x.PagadoPor),
                x.Monto.ToString(CultureInfo.InvariantCulture), Csv(x.Referencia), Csv(x.Origen), Csv(x.Turno), Csv(x.RegistradoPor), Csv(x.Observacion), Csv(x.ArchivoUrl) });
            var csv = new StringBuilder("Fecha y hora,Sucursal,Grupo,Tipo,Beneficiario,Descripción,Forma de pago,Pagado por,Monto,Referencia,Origen,Turno,Registró,Observación,Comprobante\r\n");
            foreach (var row in rows) csv.AppendJoin(',', row).Append("\r\n");
            var encoding = new UTF8Encoding(true);
            return File(encoding.GetPreamble().Concat(encoding.GetBytes(csv.ToString())).ToArray(), "text/csv; charset=utf-8", $"pagos-{from:yyyy-MM-dd}-{to:yyyy-MM-dd}.csv");
        }
        if (path.EndsWith("/datos", StringComparison.OrdinalIgnoreCase))
            return Json(new { ok = true, data = new { desde = from, hasta = to, movimientos = filtered } });
        return View(new HistorialPagosViewModel { Movimientos = filtered, Sucursales = branches.Select(x => (x.Id, x.Nombre)).ToArray(),
            SucursalId = branch, Desde = from, Hasta = to, Grupo = grupo ?? "", Tipo = tipo ?? "", Beneficiario = beneficiario ?? "",
            FormaPago = formaPago ?? "", PagadoPor = pagadoPor ?? "", Referencia = referencia ?? "",
            Tipos = all.Select(x => x.Tipo).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().OrderBy(x => x).ToArray(),
            FormasPago = all.Select(x => x.FormaPago).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().OrderBy(x => x).ToArray() });
    }

    private static string Csv(string? value)
    {
        value ??= "";
        if (value.Length > 0 && (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
