using System.Data.Common;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

public sealed partial class ReportesController
{
    [HttpGet("bancos")]
    public Task<IActionResult> Bancos(ReporteBancosViewModel model, CancellationToken ct) => Bancario(model, false, false, ct);
    [HttpGet("creditos-bancarios")]
    public Task<IActionResult> CreditosBancarios(ReporteBancosViewModel model, CancellationToken ct) => Bancario(model, true, false, ct);
    [HttpGet("bancos/datos")]
    [HttpGet("bancos.csv", Name = "BancosCsv")]
    public Task<IActionResult> BancosDatos(ReporteBancosViewModel model, CancellationToken ct) => Bancario(model, false, true, ct);
    [HttpGet("creditos-bancarios/datos")]
    [HttpGet("creditos-bancarios.csv", Name = "CreditosBancariosCsv")]
    public Task<IActionResult> CreditosBancariosDatos(ReporteBancosViewModel model, CancellationToken ct) => Bancario(model, true, true, ct);

    private async Task<IActionResult> Bancario(ReporteBancosViewModel model, bool creditos, bool datos, CancellationToken ct)
    {
        model.SoloCreditos = creditos;
        // La vista de créditos no permite convertir la consulta en un reporte de débitos.
        if (creditos) { model.Naturaleza = "entrada"; ModelState.Remove(nameof(model.Naturaleza)); }
        model.Banco = string.IsNullOrWhiteSpace(model.Banco) ? null : model.Banco;
        model.CuentaId = string.IsNullOrWhiteSpace(model.CuentaId) ? null : model.CuentaId;
        model.Naturaleza = string.IsNullOrEmpty(model.Naturaleza) ? null : model.Naturaleza;
        try
        {
            var scope = await ResolverSucursal(model.SucursalId, ct);
            if (scope.Error is not null) return scope.Error;
            model.SucursalId = scope.Branch;
            model.Sucursales = scope.Sucursales;
            ValidarPeriodo(model.Desde, model.Hasta);
            if (ModelState[nameof(model.IncluirAnulados)]?.Errors.Count > 0)
            {
                ModelState[nameof(model.IncluirAnulados)]!.Errors.Clear();
                ModelState.AddModelError(nameof(model.IncluirAnulados), "Selecciona si deseas incluir movimientos anulados.");
            }
            if (model.Naturaleza is not (null or "entrada" or "salida"))
                ModelState.AddModelError(nameof(model.Naturaleza), "Selecciona Créditos, Débitos o Todos.");
            model.Cuentas = await reportes.CuentasBancariasAsync(scope.Branch!, ct);
            if (model.CuentaId is not null && !model.Cuentas.Any(c => c.Id == model.CuentaId)) return NotFound();
            if (model.Banco is not null && !model.Cuentas.Any(c => string.Equals(c.Banco, model.Banco, StringComparison.OrdinalIgnoreCase)))
                ModelState.AddModelError(nameof(model.Banco), "Selecciona un banco disponible para esta sucursal.");
            if (model.CuentaId is not null && model.Banco is not null
                && !model.Cuentas.Any(c => c.Id == model.CuentaId && string.Equals(c.Banco, model.Banco, StringComparison.OrdinalIgnoreCase)))
                ModelState.AddModelError(nameof(model.CuentaId), "La cuenta no pertenece al banco seleccionado. Selecciona otra cuenta o Todos los bancos.");
            if (!ModelState.IsValid)
                return datos ? BadRequest(new { ok = false, message = "Revisa el periodo, banco, cuenta y tipo seleccionados." }) : View("Bancos", model);
            model.Reporte = await reportes.BancosAsync(new(model.Desde!.Value, model.Hasta!.Value, scope.Branch!,
                model.Banco, model.CuentaId, model.Naturaleza, model.IncluirAnulados), ct);
            if (datos)
            {
                if (!EsCsv()) return Json(new { ok = true, data = model.Reporte });
                return DescargarCsv($"{(creditos ? "creditos-bancarios" : "bancos")}-{model.Desde:yyyy-MM-dd}-{model.Hasta:yyyy-MM-dd}.csv",
                    ["Fecha", "Cuenta", "Sucursal", "Descripción", "Referencia", "Origen", "Estado", "Débito", "Crédito", "Saldo de cuenta"],
                    model.Reporte.Movimientos.Select(m => new[] { FechaCsv(m.Fecha), TextoCsv(m.Cuenta), TextoCsv(m.Sucursal ?? ""),
                        TextoCsv(m.Descripcion), TextoCsv(m.Referencia), TextoCsv(OrigenBanco(m.Origen)), TextoCsv(m.Estado),
                        m.Naturaleza == "salida" ? Numero(m.Monto) : "", m.Naturaleza == "entrada" ? Numero(m.Monto) : "",
                        m.Saldo.HasValue ? Numero(m.Saldo.Value) : "" }));
            }
        }
        catch (DbException e)
        {
            logger?.LogError(e, "No se pudo consultar el reporte bancario.");
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            const string mensaje = "No se pudo consultar el reporte. Conservamos los filtros; intenta consultar de nuevo.";
            if (datos) return StatusCode(503, new { ok = false, message = mensaje });
            model.ErrorConsulta = mensaje;
        }
        return View("Bancos", model);
    }

    [NonAction]
    public static string OrigenBanco(string origen) => origen switch
    {
        "manual" => "Registro manual", "liquidacion" => "Liquidación de cierre", "deposito" => "Módulo Depósitos",
        "pago" => "Pago a proveedor", "transferencia" => "Transferencia entre cuentas",
        "cierre_bancario" => "Ajuste de cierre bancario", _ => origen
    };
}
