using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

/// <summary>
/// Equipos autorizados para despachos, recepciones y devoluciones de Bodega Central. El administrador registra,
/// habilita y deshabilita equipos; los usuarios de Bodega y Abastecimiento pueden autorizar su navegador con el código de un
/// solo uso que el administrador le entrega.
/// </summary>
[Authorize(Roles = "superadmin,admin,inventario,abastecimiento,encargado")]
[Route("inventario/equipos")]
public sealed class EquiposBodegaController(GestionarBodegaCentral bodega, GestionarTrasladosInventario traslados) : Controller
{
    private ActorInventario Actor() => new(
        User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
        User.Identity?.Name ?? "",
        User.FindFirstValue(ClaimTypes.Role) ?? "",
        User.FindFirst("sucursal_id")?.Value,
        HttpContext.Connection.RemoteIpAddress?.ToString()) { EquipoLlave = EquipoBodegaCookie.Leer(Request) };

    [HttpGet(""), Authorize(Roles = "superadmin")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var contexto = await traslados.PrepararAsync(ct);
        ViewData["Sucursales"] = contexto.Sucursales;
        ViewData["EquipoActual"] = await bodega.ObtenerEquipoAsync(EquipoBodegaCookie.Leer(Request), ct);
        ViewData["Exigencias"] = await bodega.ExigenciasEquipoAsync(Actor(), ct);
        return View(await bodega.ListarEquiposAsync(Actor(), ct));
    }

    [HttpPost(""), ValidateAntiForgeryToken, Authorize(Roles = "superadmin")]
    public async Task<IActionResult> Registrar(string nombre, string ubicacionId, string uso, CancellationToken ct)
    {
        try
        {
            var codigo = await bodega.RegistrarEquipoAsync(nombre, ubicacionId, uso, Actor(), ct);
            TempData["Success"] = $"Equipo registrado. Código de autorización: {codigo.Codigo} (vence en 15 minutos, un solo uso).";
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("exigencia"), ValidateAntiForgeryToken, Authorize(Roles = "superadmin")]
    public async Task<IActionResult> Exigencia(string ubicacionId, bool exigir, CancellationToken ct)
    {
        try
        {
            await bodega.ConfigurarExigenciaEquipoAsync(ubicacionId, exigir, Actor(), ct);
            TempData["Success"] = exigir ? "La ubicación ahora exige equipo autorizado." : "La ubicación ya no exige equipo autorizado.";
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("{id}/codigo"), ValidateAntiForgeryToken, Authorize(Roles = "superadmin")]
    public async Task<IActionResult> Codigo(string id, CancellationToken ct)
    {
        try
        {
            var codigo = await bodega.GenerarCodigoEquipoAsync(id, Actor(), ct);
            TempData["Success"] = $"Código de autorización: {codigo.Codigo} (vence en 15 minutos, un solo uso). La autorización anterior quedó sin efecto.";
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("{id}/deshabilitar"), ValidateAntiForgeryToken, Authorize(Roles = "superadmin")]
    public async Task<IActionResult> Deshabilitar(string id, CancellationToken ct)
    {
        try { await bodega.DesactivarEquipoAsync(id, Actor(), ct); TempData["Success"] = "Equipo deshabilitado."; }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("{id}/habilitar"), ValidateAntiForgeryToken, Authorize(Roles = "superadmin")]
    public async Task<IActionResult> Habilitar(string id, CancellationToken ct)
    {
        try { await bodega.HabilitarEquipoAsync(id, Actor(), ct); TempData["Success"] = "Equipo habilitado. Genera un código para autorizarlo de nuevo."; }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("autorizar")]
    public async Task<IActionResult> Autorizar(CancellationToken ct)
    {
        ViewData["EquipoActual"] = await bodega.ObtenerEquipoAsync(EquipoBodegaCookie.Leer(Request), ct);
        return View();
    }

    [HttpPost("autorizar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AutorizarEquipo(string codigo, CancellationToken ct)
    {
        try
        {
            var llave = await bodega.AutorizarEquipoAsync(codigo, Actor(), ct);
            EquipoBodegaCookie.Guardar(Response, llave, Request.IsHttps);
            TempData["Success"] = "Este equipo quedó autorizado.";
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Autorizar));
    }

    public static string NombreUbicacion(string ubicacionId, IEnumerable<SucursalOpcion> sucursales) =>
        UbicacionInventario.EsBodega(ubicacionId) ? UbicacionInventario.BodegaCentralNombre
            : sucursales.FirstOrDefault(s => s.Id == ubicacionId)?.Nombre ?? ubicacionId;
}
