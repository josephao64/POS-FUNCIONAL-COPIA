using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin,encargado")]
[Route("finanzas/pagos-administrativos")]
public sealed class PagosAdministrativosController(GestionarPagosAdministrativos pagos, GestionarProductos productos,
    GestionarBancos bancos, GestionarCuentasPorPagar cuentasPorPagar, GestionarLiquidaciones liquidaciones) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? sucursalId, DateOnly? desde, DateOnly? hasta, string? formSucursalId, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var from = desde ?? new DateOnly(today.Year, today.Month, 1); var to = hasta ?? today;
        var isSuper = User.IsInRole("superadmin"); var scope = User.FindFirst("sucursal_id")?.Value;
        var branch = isSuper ? (string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId) : scope;
        if (string.IsNullOrWhiteSpace(branch)) return Forbid();
        var branches = await productos.SucursalesAsync(ct);
        if (isSuper && branch != "all" && branches.All(x => x.Id != branch)) return NotFound();
        if (to < from) { ModelState.AddModelError(string.Empty, "El rango de fechas no es válido."); from = to; }
        var formBranch = isSuper ? formSucursalId ?? (branch != "all" ? branch : "") : scope ?? "";
        if (isSuper && !string.IsNullOrWhiteSpace(formBranch) && branches.All(x => x.Id != formBranch)) return NotFound();
        var accounts = await bancos.CuentasAsync(isSuper ? null : scope, true, isSuper ? null : scope, ct);
        var debts = await cuentasPorPagar.ListarAsync(isSuper ? "all" : scope ?? "", false, ct);
        return View(new PagosAdministrativosIndexViewModel {
            Pagos = await pagos.ListarAsync(branch, from, to, ct), Sucursales = branches, CuentasBancarias = accounts,
            Facturas = debts.Where(x => x.Saldo > 0).ToArray(), SucursalId = branch, FormSucursalId = formBranch,
            Desde = from, Hasta = to, EsSuperadmin = isSuper });
    }

    [HttpPost("nuevo")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> Nuevo(NuevoPagoAdministrativoViewModel model, string? sucursalId, DateOnly? desde, DateOnly? hasta, CancellationToken ct)
    {
        var isSuper = User.IsInRole("superadmin"); var scope = User.FindFirst("sucursal_id")?.Value;
        var branch = isSuper ? model.SucursalId : scope;
        if (string.IsNullOrWhiteSpace(branch) || (scope is not null && branch != scope)) return Forbid();
        if (decimal.Round(model.Monto, 2) != model.Monto) ModelState.AddModelError(nameof(model.Monto), "El monto admite hasta dos decimales.");
        if (!ModelState.IsValid) { TempData["Error"] = "Revisa los datos del pago."; return RedirectToAction(nameof(Index), new { sucursalId, desde, hasta, formSucursalId = branch }); }
        try
        {
            var attachment = "";
            if (model.Comprobante is { Length: > 0 })
            {
                if (model.Comprobante.Length > 10 * 1024 * 1024) throw new InvalidOperationException("El comprobante supera 10 MB.");
                await using var stream = new MemoryStream(); await model.Comprobante.CopyToAsync(stream, ct);
                attachment = await liquidaciones.GuardarComprobanteAsync(model.Comprobante.FileName, model.Comprobante.ContentType, stream.ToArray(), ct, sucursalId: branch);
            }
            await pagos.CrearAsync(new NuevoPagoAdministrativo(model.Fecha, branch!, model.Tipo, model.Beneficiario, model.Descripcion??"",
                model.Monto, model.FormaPago, model.PagadoPor, model.Referencia??"", model.Observacion??"", attachment,
                model.CuentaPorPagarId, model.CuentaBancariaId), User.FindFirstValue(ClaimTypes.NameIdentifier)!, User.Identity?.Name ?? "",
                User.FindFirstValue(ClaimTypes.Role) ?? "", HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
            TempData["Success"] = "Pago administrativo guardado.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { sucursalId, desde, hasta, formSucursalId = branch });
    }
}
