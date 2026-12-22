using System.Security.Claims;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,admin")]
[Route("bancos")]
public sealed class BancosController(GestionarBancos bancos) : Controller
{
    private static readonly string[] TiposCuenta = ["Monetaria", "Ahorro", "Otra"];
    private static readonly string[] TiposMovimiento = ["deposito_cierre", "deposito_manual", "otro_ingreso", "pago_proveedor", "pago_servicio", "transferencia", "otro_egreso"];
    private string? Alcance => User.IsInRole("superadmin") ? null : User.FindFirst("sucursal_id")?.Value;

    [HttpGet]
    public async Task<IActionResult> Index(BancosViewModel model, CancellationToken ct)
    {
        if (model.Desde > model.Hasta) ModelState.AddModelError(nameof(model.Hasta), "La fecha final debe ser igual o posterior a la inicial.");
        model.Sucursales = await bancos.SucursalesAsync(Alcance, ct);
        model.EsSuperadmin = Alcance is null;
        if (Alcance is not null) model.SucursalId = Alcance;
        model.Cuentas = await bancos.CuentasAsync(model.SucursalId, false, Alcance, ct);
        if (ModelState.IsValid)
            model.Movimientos = await bancos.MovimientosAsync(model.Desde, model.Hasta, model.CuentaId,
                model.SucursalId, model.Naturaleza, model.IncluirAnulados, Alcance, ct);
        return View(model);
    }

    [HttpPost("cuentas/nueva")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> NuevaCuenta(CuentaBancariaFormViewModel model, CancellationToken ct)
    {
        if (!TiposCuenta.Contains(model.TipoCuenta)) ModelState.AddModelError(nameof(model.TipoCuenta), "Selecciona un tipo de cuenta válido.");
        var sucursales = Alcance is null ? model.Sucursales : [Alcance];
        if (sucursales.Length == 0) ModelState.AddModelError(nameof(model.Sucursales), "Asocia la cuenta al menos a una sucursal.");
        if (!ModelState.IsValid) { TempData["BankError"] = "Revisa los datos: el banco, número, tipo, saldo y sucursal son obligatorios."; return RedirectToAction(nameof(Index)); }
        try
        {
            await bancos.CrearCuentaAsync(new CuentaBancariaGuardar(model.Banco, model.Nombre??"", model.Numero,
                model.TipoCuenta, model.SaldoInicial, model.Activa, sucursales), Alcance, ActorJson(), ct);
            TempData["BankSuccess"] = "Cuenta bancaria registrada.";
        }
        catch (InvalidOperationException ex) { TempData["BankError"] = ex.Message; }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { TempData["BankError"] = "Ya existe una cuenta con ese banco y número."; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("cuentas/{id}/editar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditarCuenta(string id, CuentaBancariaFormViewModel model, CancellationToken ct)
    {
        if (!TiposCuenta.Contains(model.TipoCuenta)) ModelState.AddModelError(nameof(model.TipoCuenta), "Selecciona un tipo de cuenta válido.");
        var sucursales = Alcance is null ? model.Sucursales : [Alcance];
        if (sucursales.Length == 0) ModelState.AddModelError(nameof(model.Sucursales), "Asocia la cuenta al menos a una sucursal.");
        if (!ModelState.IsValid) { TempData["BankError"] = "Revisa los datos de la cuenta."; return RedirectToAction(nameof(Index)); }
        try
        {
            await bancos.ActualizarCuentaAsync(id, new CuentaBancariaGuardar(model.Banco, model.Nombre??"", model.Numero,
                model.TipoCuenta, model.SaldoInicial, model.Activa, sucursales), Alcance, ActorJson(), ct);
            TempData["BankSuccess"] = "La cuenta bancaria fue actualizada.";
        }
        catch (InvalidOperationException ex) { TempData["BankError"] = ex.Message; }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { TempData["BankError"] = "Ya existe otra cuenta con ese banco y número."; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("movimientos/nuevo")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> NuevoMovimiento(MovimientoBancarioFormViewModel model, CancellationToken ct)
    {
        if (!TiposMovimiento.Contains(model.Tipo)) ModelState.AddModelError(nameof(model.Tipo), "Selecciona un tipo de movimiento válido.");
        if (model.Tipo != "transferencia") model.CuentaDestinoId = null;
        if (!ModelState.IsValid || model.Fecha is null)
        { TempData["BankError"] = "Completa la cuenta, fecha, tipo, monto y descripción del movimiento."; return RedirectToAction(nameof(Index)); }
        try
        {
            await bancos.RegistrarMovimientoAsync(new MovimientoBancarioGuardar(model.CuentaId, model.Fecha.Value,
                model.Tipo, model.Monto, model.Descripcion, model.Referencia??"", model.SucursalId, model.CuentaDestinoId),
                Alcance, ActorJson(), ct);
            TempData["BankSuccess"] = "Movimiento registrado y saldo actualizado.";
        }
        catch (InvalidOperationException ex) { TempData["BankError"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("movimientos/{id}/anular")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AnularMovimiento(string id, string motivo, CancellationToken ct)
    {
        try
        {
            await bancos.AnularMovimientoAsync(id, motivo ?? "", Alcance, ActorJson(), ct);
            TempData["BankSuccess"] = "El movimiento y sus contrapartidas vigentes fueron anulados.";
        }
        catch (InvalidOperationException ex) { TempData["BankError"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("cierres")]
    public async Task<IActionResult> Cierres(CierresBancariosViewModel model, CancellationToken ct)
    {
        model.Mes = new DateOnly(model.Mes.Year, model.Mes.Month, 1);
        model.Cuentas = await bancos.CuentasAsync(null, false, Alcance, ct);
        model.Cierres = await bancos.CierresAsync(model.CuentaId, Alcance, ct);
        if (!string.IsNullOrWhiteSpace(model.CuentaId))
        {
            if (!model.Cuentas.Any(x => x.Id == model.CuentaId)) return Forbid();
            try { model.Preview = await bancos.PrevisualizarCierreAsync(model.CuentaId, model.Mes, Alcance, ct); }
            catch (InvalidOperationException ex) { TempData["BankError"] = ex.Message; }
        }
        return View("Cierres", model);
    }

    [HttpPost("cierres")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CerrarMes(CierresBancariosViewModel model, CancellationToken ct)
    {
        if (model.Mes.Day != 1) ModelState.AddModelError(nameof(model.Mes), "Selecciona el primer día del mes que deseas conciliar.");
        if (model.SaldoBanco is null || decimal.Round(model.SaldoBanco.Value, 2) != model.SaldoBanco.Value)
            ModelState.AddModelError(nameof(model.SaldoBanco), "Indica el saldo del banco con máximo dos decimales.");
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(model.CuentaId))
        { TempData["BankError"] = "Completa la cuenta, el mes y el saldo real del banco."; return RedirectToAction(nameof(Cierres)); }
        try
        {
            await bancos.CerrarMesAsync(model.CuentaId, model.Mes, model.SaldoBanco!.Value, model.Observacion ?? "", Alcance, ActorJson(), ct);
            TempData["BankSuccess"] = "El mes quedó conciliado. Si hubo diferencia, el ajuste se registró en el libro bancario.";
        }
        catch (InvalidOperationException ex) { TempData["BankError"] = ex.Message; }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { TempData["BankError"] = "Ese mes ya fue conciliado en esta cuenta."; }
        return RedirectToAction(nameof(Cierres), new { CuentaId = model.CuentaId, Mes = model.Mes.ToString("yyyy-MM-dd") });
    }

    private string ActorJson() => JsonSerializer.Serialize(new { uid = User.FindFirstValue(ClaimTypes.NameIdentifier), username = User.Identity?.Name ?? "",
        role = User.FindFirstValue(ClaimTypes.Role) ?? "", sucursalId = User.FindFirst("sucursal_id")?.Value,
        ip = HttpContext.Connection.RemoteIpAddress?.ToString() });
}
