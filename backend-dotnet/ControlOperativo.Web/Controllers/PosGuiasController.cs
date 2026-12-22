using System.Security.Claims;
using System.Text.Json;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin")]
[Route("pos/configuracion/guias")]
public sealed class PosGuiasController(ControlOperativoDbContext db) : Controller
{
    public sealed record Solicitud(string SucursalId, bool Mostrar);
    public sealed record SolicitudVentaSinExistencias(string SucursalId, bool Permitir);

    [HttpPost("formulario")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarFormulario(string sucursalId, bool mostrar, CancellationToken ct)
    {
        var result = await Guardar(new Solicitud(sucursalId, mostrar), ct);
        if (result is not OkObjectResult) return result;
        TempData["Success"] = "Mensajes de guía actualizados para la sucursal.";
        return RedirectToAction("MenuPos", "Productos", new { sucursalId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Guardar([FromBody] Solicitud datos, CancellationToken ct)
    {
        if (!User.IsInRole("superadmin") && User.FindFirst("sucursal_id")?.Value != datos.SucursalId)
            return Forbid();
        var sucursal = await db.Sucursales.SingleOrDefaultAsync(x => x.Id == datos.SucursalId && x.Activa, ct);
        if (sucursal is null) return NotFound();
        sucursal.ConfigurarGuiasPos(datos.Mostrar);
        await db.SaveChangesAsync(ct);
        return Ok(new { ok = true, mostrar = sucursal.MostrarGuiasPos });
    }

    [HttpPost("/pos/configuracion/ventas-sin-existencias")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarVentaSinExistencias([FromBody] SolicitudVentaSinExistencias datos, CancellationToken ct)
    {
        if (!User.IsInRole("superadmin") && User.FindFirst("sucursal_id")?.Value != datos.SucursalId)
            return Forbid();
        var sucursal = await db.Sucursales.SingleOrDefaultAsync(x => x.Id == datos.SucursalId && x.Activa, ct);
        if (sucursal is null) return NotFound();
        var anterior = sucursal.PermitirVentaSinExistenciasPos;
        sucursal.ConfigurarVentaSinExistenciasPos(datos.Permitir);
        if (anterior != datos.Permitir)
        {
            db.Bitacora.Add(new BitacoraEvento
            {
                UsuarioUid = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
                UsuarioNombre = User.Identity?.Name ?? "",
                Rol = User.FindFirstValue(ClaimTypes.Role) ?? "",
                SucursalId = sucursal.Id,
                Modulo = "POS",
                Accion = datos.Permitir ? "Activar ventas sin existencias" : "Restablecer control de existencias",
                Entidad = "Sucursal",
                EntidadId = sucursal.Id,
                Descripcion = datos.Permitir
                    ? $"Modo pruebas POS activado en {sucursal.Nombre}: permite vender sin existencias y oculta alertas de inventario."
                    : $"Control habitual de existencias restablecido en el POS de {sucursal.Nombre}.",
                Resultado = "Exitoso",
                DatosAnteriores = JsonSerializer.Serialize(new { permitirVentaSinExistenciasPos = anterior }),
                DatosNuevos = JsonSerializer.Serialize(new { permitirVentaSinExistenciasPos = datos.Permitir }),
                Ruta = HttpContext.Request.Path.Value ?? "/pos/configuracion/ventas-sin-existencias",
                Ip = HttpContext.Connection.RemoteIpAddress?.ToString()
            });
        }
        await db.SaveChangesAsync(ct);
        return Ok(new { ok = true, permitir = sucursal.PermitirVentaSinExistenciasPos });
    }

    [HttpPost("/pos/configuracion/sucursal/formulario")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarConfiguracionSucursal(
        string sucursalId, bool mostrarGuias, bool permitirVentaSinExistencias, CancellationToken ct)
    {
        if (!User.IsInRole("superadmin") && User.FindFirst("sucursal_id")?.Value != sucursalId)
            return Forbid();
        var sucursal = await db.Sucursales.SingleOrDefaultAsync(x => x.Id == sucursalId && x.Activa, ct);
        if (sucursal is null) return NotFound();
        var anteriorSinStock = sucursal.PermitirVentaSinExistenciasPos;
        sucursal.ConfigurarGuiasPos(mostrarGuias);
        sucursal.ConfigurarVentaSinExistenciasPos(permitirVentaSinExistencias);
        if (anteriorSinStock != permitirVentaSinExistencias)
        {
            db.Bitacora.Add(new BitacoraEvento
            {
                UsuarioUid = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
                UsuarioNombre = User.Identity?.Name ?? "",
                Rol = User.FindFirstValue(ClaimTypes.Role) ?? "",
                SucursalId = sucursal.Id,
                Modulo = "POS",
                Accion = permitirVentaSinExistencias ? "Activar ventas sin existencias" : "Restablecer control de existencias",
                Entidad = "Sucursal",
                EntidadId = sucursal.Id,
                Descripcion = permitirVentaSinExistencias
                    ? $"Modo pruebas POS activado en {sucursal.Nombre}: permite vender sin existencias y oculta alertas de inventario."
                    : $"Control habitual de existencias restablecido en el POS de {sucursal.Nombre}.",
                Resultado = "Exitoso",
                DatosAnteriores = JsonSerializer.Serialize(new { permitirVentaSinExistenciasPos = anteriorSinStock }),
                DatosNuevos = JsonSerializer.Serialize(new { permitirVentaSinExistenciasPos = permitirVentaSinExistencias }),
                Ruta = HttpContext.Request.Path.Value ?? "/pos/configuracion/sucursal/formulario",
                Ip = HttpContext.Connection.RemoteIpAddress?.ToString()
            });
        }
        await db.SaveChangesAsync(ct);
        TempData["Success"] = permitirVentaSinExistencias
            ? "Configuración del POS guardada: ventas sin existencias (modo pruebas) activadas y alertas de stock ocultas."
            : "Configuración del POS guardada: control normal de existencias activo.";
        return RedirectToAction("MenuPos", "Productos", new { sucursalId });
    }
}
