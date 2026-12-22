using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "viewer,admin,superadmin,encargado")]
public sealed class TicketsPdfController(ControlOperativoDbContext db, OpcionesTicketPdf options) : Controller
{
    [HttpGet("/ventas/{id}/ticket.pdf")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Descargar(string id, CancellationToken ct)
    {
        if (!options.Habilitado) return NotFound();
        var branch = User.FindFirstValue("sucursal_id");
        var uid = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = User.IsInRole("admin");
        var ventas = db.PosVentas.AsNoTracking().Where(x => x.Id == id);
        if (!User.IsInRole("superadmin"))
            ventas = ventas.Where(x => x.SucursalId == branch && (isAdmin || x.CreatedBy == uid));
        var number = await ventas.Select(x => (long?)x.Numero).SingleOrDefaultAsync(ct);
        if (!number.HasValue) return NotFound();

        var job = await db.Set<TicketPdf>().AsNoTracking().SingleOrDefaultAsync(x => x.VentaId == id, ct);
        if (job is null) return NotFound(new { message = "Esta venta no tiene un PDF disponible." });
        if (job.Pdf is null)
        {
            Response.Headers.RetryAfter = "2";
            return Accepted(new { message = "El PDF se está preparando. Intenta descargarlo en un momento." });
        }
        return File(job.Pdf, "application/pdf", $"ticket-{number.Value}.pdf");
    }
}
