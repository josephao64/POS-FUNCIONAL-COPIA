using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin")]
[Route("sucursales")]
public sealed class SucursalesController(ListarSucursales listarSucursales, GestionarLiquidaciones liquidaciones) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var branches = await listarSucursales.EjecutarAsync(cancellationToken);
        if (!User.IsInRole("superadmin")) branches = branches.Where(x => x.Id == User.FindFirst("sucursal_id")?.Value).ToArray();
        return View(new SucursalesIndexViewModel { Sucursales = branches });
    }

    [HttpGet("nueva")]
    [Authorize(Roles = "superadmin")]
    public IActionResult Nueva() => View("Formulario", new SucursalFormViewModel());

    [HttpPost("nueva")]
    [Authorize(Roles = "superadmin")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Nueva(SucursalFormViewModel model, CancellationToken ct)
    {
        Validate(model);
        if (!ModelState.IsValid) return View("Formulario", model);
        try
        {
            model.LogoUrl = await SaveLogo(model.Logo, ct);
            await listarSucursales.CrearAsync(ToData(model, logoEnviado: true), ct);
            TempData["Success"] = "Sucursal registrada.";
            return RedirectToAction(nameof(Index));
        }
        catch (InvalidOperationException e) { ModelState.AddModelError(string.Empty, e.Message); return View("Formulario", model); }
    }

    [HttpGet("{id}/editar")]
    public async Task<IActionResult> Editar(string id, CancellationToken ct)
    {
        if (!CanAccess(id)) return Forbid();
        var item = (await listarSucursales.EjecutarAsync(ct)).FirstOrDefault(x => x.Id == id);
        if (item is null) return NotFound();
        var (pos, pedidosYa) = ReadServices(item.ExtrasJson);
        return View("Formulario", new SucursalFormViewModel { Id = item.Id, Nombre = item.Nombre, Empresa = item.Empresa,
            Ubicacion = item.Ubicacion, LogoUrl = item.LogoUrl, Activa = item.Activa, TienePos = pos,
            TienePedidosYa = pedidosYa, ComisionTarjeta = item.ComisionTarjeta, ComisionPedidosYa = item.ComisionPedidosYa,
            ModalidadCaja = item.ModalidadCaja });
    }

    [HttpPost("{id}/editar")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Editar(string id, SucursalFormViewModel model, CancellationToken ct)
    {
        if (!CanAccess(id)) return Forbid();
        model.Id = id; Validate(model);
        if (!ModelState.IsValid) return View("Formulario", model);
        try
        {
            var hasLogo = model.Logo is not null || model.QuitarLogo;
            if (model.Logo is not null) model.LogoUrl = await SaveLogo(model.Logo, ct);
            else if (model.QuitarLogo) model.LogoUrl = null;
            if (!await listarSucursales.ActualizarAsync(id, ToData(model, hasLogo), ct)) return NotFound();
            TempData["Success"] = "Sucursal actualizada.";
            return RedirectToAction(nameof(Index));
        }
        catch (InvalidOperationException e) { ModelState.AddModelError(string.Empty, e.Message); return View("Formulario", model); }
    }

    [HttpPost("{id}/eliminar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Eliminar(string id, CancellationToken ct)
    {
        if (!CanAccess(id)) return Forbid();
        try
        {
            if (!await listarSucursales.EliminarAsync(id, ct)) return NotFound();
            TempData["Success"] = "Sucursal eliminada.";
        }
        catch (DbUpdateException)
        {
            TempData["Error"] = "No se puede eliminar esta sucursal porque ya tiene operaciones relacionadas. Desactívala para conservar su historial.";
        }
        return RedirectToAction(nameof(Index));
    }

    private void Validate(SucursalFormViewModel model)
    {
        model.Nombre = model.Nombre.Trim(); model.Empresa = model.Empresa.Trim(); model.Ubicacion = model.Ubicacion.Trim();
        if (model.ModalidadCaja is not ("turnos" or "jornada_unica")) ModelState.AddModelError(nameof(model.ModalidadCaja), "Selecciona una modalidad válida.");
        if (!model.TienePos) model.ComisionTarjeta = 0;
        if (!model.TienePedidosYa) model.ComisionPedidosYa = 0;
    }

    private static SucursalDatos ToData(SucursalFormViewModel model, bool logoEnviado) => new(model.Nombre, model.Empresa, model.Ubicacion,
        model.LogoUrl, logoEnviado, model.Activa, model.TienePos ? model.ComisionTarjeta : 0, model.TienePedidosYa ? model.ComisionPedidosYa : 0,
        model.ModalidadCaja, JsonSerializer.Serialize(new { servicios = new { pos = model.TienePos, pedidosYa = model.TienePedidosYa } }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    private async Task<string?> SaveLogo(IFormFile? file, CancellationToken ct)
    {
        if (file is null) return null;
        if (file.Length == 0 || file.Length > 5 * 1024 * 1024) throw new InvalidOperationException("El logo debe pesar hasta 5 MB.");
        await using var stream = new MemoryStream(); await file.CopyToAsync(stream, ct); var bytes = stream.ToArray();
        var mime = DetectImage(bytes);
        if (mime is null) throw new InvalidOperationException("El logo debe ser una imagen JPG, PNG o WEBP válida.");
        return await liquidaciones.GuardarComprobanteAsync("logo-sucursal." + mime.Split('/')[1].Replace("jpeg", "jpg"), mime, bytes, ct, retener: false, sucursalId: ControlOperativo.Domain.Entities.ComprobanteReglas.Compartido);
    }
    private static string? DetectImage(byte[] b)
    {
        if (b.Length >= 3 && b[0] == 0xff && b[1] == 0xd8 && b[2] == 0xff) return "image/jpeg";
        if (b.Length >= 8 && b.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return "image/png";
        if (b.Length >= 12 && System.Text.Encoding.ASCII.GetString(b, 0, 4) == "RIFF" && System.Text.Encoding.ASCII.GetString(b, 8, 4) == "WEBP") return "image/webp";
        return null;
    }
    private bool CanAccess(string id) => User.IsInRole("superadmin") || User.FindFirst("sucursal_id")?.Value == id;
    private static (bool Pos, bool PedidosYa) ReadServices(string json)
    {
        try { using var doc = JsonDocument.Parse(json); var services = doc.RootElement.GetProperty("servicios");
            return (services.TryGetProperty("pos", out var pos) ? pos.GetBoolean() : true,
                services.TryGetProperty("pedidosYa", out var py) ? py.GetBoolean() : true); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException) { return (true, true); }
    }
}
