using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,admin,viewer,inventario")]
[Route("api/data/archivos")]
public sealed class ComprobantesController(GestionarLiquidaciones liquidaciones) : Controller
{
    [HttpPost("")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> Subir(IFormFile? archivo, CancellationToken ct)
    {
        if (archivo is null || archivo.Length == 0) return BadRequest(new { ok = false, message = "Selecciona un comprobante." });
        if (archivo.Length > 10 * 1024 * 1024) return StatusCode(413, new { ok = false, message = "El archivo supera 10 MB." });
        await using var stream = new MemoryStream();
        await archivo.CopyToAsync(stream, ct);
        try
        {
            var url = await liquidaciones.GuardarComprobanteAsync(archivo.FileName, archivo.ContentType, stream.ToArray(), ct,
                sucursalId: User.IsInRole("inventario") ? ControlOperativo.Domain.Entities.UbicacionInventario.BodegaCentralId : User.SucursalDeArchivo());
            return StatusCode(201, new { ok = true, data = new { url } });
        }
        catch (InvalidOperationException ex) { return BadRequest(new { ok = false, message = ex.Message }); }
    }

    [HttpGet("{id}/info")]
    public async Task<IActionResult> Info(string id, CancellationToken ct)
    {
        var file = await liquidaciones.LeerComprobanteAsync(id, ct);
        if (file is null || !User.PuedeLeerArchivo(file.Value.Info.SucursalId)) return NotFound(new { ok = false, message = "Archivo no encontrado." });
        DateTime? expires = file.Value.Info.Eliminado || file.Value.Info.CreadoAt == default ? null : file.Value.Info.CreadoAt.AddDays(30);
        return Ok(new { ok = true, data = new { nombre = file.Value.Info.Nombre, mime = file.Value.Info.Mime,
            creadoAt = file.Value.Info.CreadoAt, eliminado = file.Value.Info.Eliminado, eliminadoAt = file.Value.Info.EliminadoAt,
            venceAt = expires, diasRetencion = 30 } });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Descargar(string id, CancellationToken ct)
    {
        var file = await liquidaciones.LeerComprobanteAsync(id, ct);
        if (file is null || !User.PuedeLeerArchivo(file.Value.Info.SucursalId)) return NotFound("Comprobante no encontrado.");
        if (file.Value.Info.Eliminado || file.Value.Data is null)
            return new ContentResult { StatusCode = StatusCodes.Status410Gone, ContentType = "text/html; charset=utf-8", Content = "<!doctype html><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><title>Comprobante eliminado</title><body style='font-family:system-ui,sans-serif;padding:24px;color:#16202E'><h2>Comprobante eliminado</h2><p>Este comprobante se eliminó por la política de retención de 30 días. Los datos del movimiento se mantienen.</p></body>" };
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, max-age=86400";
        return File(file.Value.Data, file.Value.Info.Mime, file.Value.Info.Nombre, enableRangeProcessing: false);
    }
}
