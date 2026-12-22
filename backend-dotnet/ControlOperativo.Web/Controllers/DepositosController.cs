using System.Security.Claims;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,admin,encargado")]
[Route("finanzas/depositos")]
public sealed class DepositosController(GestionarDepositos depositos, GestionarBancos bancos, GestionarProductos productos) : Controller
{
    private string Rol => User.FindFirstValue(ClaimTypes.Role) ?? "";
    private string ActorUid => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private string? Alcance => User.IsInRole("superadmin") ? null : User.FindFirst("sucursal_id")?.Value;

    [HttpGet("")]
    public async Task<IActionResult> Index(DepositosIndexViewModel model, CancellationToken ct)
    {
        if (model.Desde.HasValue && model.Hasta.HasValue && model.Desde > model.Hasta)
            ModelState.AddModelError(nameof(model.Hasta), "La fecha final debe ser igual o posterior a la inicial.");
        model.EsSuperadmin = Alcance is null;
        model.Sucursales = await productos.SucursalesAsync(ct);
        if (Alcance is not null) model.SucursalId = Alcance;
        else if (string.IsNullOrWhiteSpace(model.SucursalId)) model.SucursalId = "all";
        if (model.SucursalId != "all" && !model.Sucursales.Any(x => x.Id == model.SucursalId)) return NotFound();
        model.Cuentas = await bancos.CuentasAsync(model.SucursalId == "all" ? null : model.SucursalId, true, null, ct);
        if (ModelState.IsValid)
            model.Depositos = await depositos.ListarAsync(model.SucursalId, model.Desde, model.Hasta, ct);
        return View(model);
    }

    [HttpPost("nuevo")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Nuevo(DepositoFormViewModel model, CancellationToken ct)
    {
        var sucursal = Alcance ?? model.SucursalId;
        if (string.IsNullOrWhiteSpace(sucursal) || sucursal == "all")
            ModelState.AddModelError(nameof(model.SucursalId), "Selecciona una sucursal para registrar el depósito.");
        if (decimal.Round(model.Monto, 2) != model.Monto) ModelState.AddModelError(nameof(model.Monto), "El monto admite hasta dos decimales.");
        if (!ModelState.IsValid) { TempData["DepositError"] = "Completa la sucursal, el monto y el motivo del depósito."; return RedirectToAction(nameof(Index), new { sucursalId = sucursal ?? "all" }); }
        try
        {
            var nombre = User.Identity?.Name ?? "";
            var actorJson = JsonSerializer.Serialize(new { uid = ActorUid, username = nombre });
            await depositos.RegistrarAsync(new DepositoNuevo(sucursal!, model.Monto, model.Referencia ?? "", model.Observacion, model.CuentaBancariaId),
                ActorUid, nombre, Rol, actorJson, ct);
            TempData["DepositSuccess"] = "Depósito registrado.";
        }
        catch (InvalidOperationException ex) { TempData["DepositError"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { sucursalId = sucursal });
    }

    [HttpPost("{id}/anular")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Anular(string id, string? sucursalId, CancellationToken ct)
    {
        var branch = Alcance ?? sucursalId ?? "all";
        try
        {
            var nombre = User.Identity?.Name ?? "";
            await depositos.AnularAsync(id, branch, ActorUid, nombre, Rol,
                JsonSerializer.Serialize(new { uid = ActorUid, username = nombre }), ct);
            TempData["DepositSuccess"] = "El depósito y su movimiento bancario quedaron anulados.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex) { TempData["DepositError"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { sucursalId = branch });
    }
}
