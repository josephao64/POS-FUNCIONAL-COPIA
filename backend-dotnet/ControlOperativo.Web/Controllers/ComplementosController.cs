using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin")]
[Route("productos/{id}/complementos")]
public sealed class ComplementosController(IComplementosRepository complementos) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string id, CancellationToken ct)
    {
        var model = await complementos.ObtenerAsync(id, ct);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Guardar(string id, [FromForm] string[]? opciones, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        try
        {
            if (!await complementos.GuardarAsync(id, opciones ?? [], User.FindFirstValue(ClaimTypes.NameIdentifier)!,
                User.Identity?.Name ?? "", HttpContext.Connection.RemoteIpAddress?.ToString(), ct)) return NotFound();
            TempData["Success"] = "Complementos guardados.";
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        catch (Exception e) when (EsConflicto(e))
        { TempData["Error"] = "Otra operación actualizó el catálogo. Revisa la configuración e inténtalo de nuevo."; }
        return RedirectToAction(nameof(Index), new { id });
    }

    private static bool EsConflicto(Exception e)
        => (e is DbUpdateException ? e.InnerException : e) is PostgresException
            { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.UniqueViolation };
}
