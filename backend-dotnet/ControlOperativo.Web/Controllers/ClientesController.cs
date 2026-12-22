using ControlOperativo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin")]
[Route("clientes")]
public sealed class ClientesController(ControlOperativoDbContext db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? buscar, CancellationToken ct)
    {
        var term = (buscar ?? "").Trim();
        if (term.Length > 80) term = term[..80];
        var pattern = $"%{term}%";
        var clientes = await db.Database.SqlQuery<ClienteNitItem>($"""
            SELECT nit AS "Nit", nombre AS "Nombre"
            FROM clientes_nit
            WHERE nit ILIKE {pattern} OR nombre ILIKE {pattern}
            ORDER BY nombre, nit
            LIMIT 200
            """).ToListAsync(ct);
        ViewBag.Buscar = term;
        return View(clientes);
    }

    [HttpPost("guardar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Guardar(string nit, string nombre, CancellationToken ct)
    {
        nit = (nit ?? "").Trim().ToUpperInvariant();
        nombre = (nombre ?? "").Trim();
        if (nit.Length is < 2 or > 32 || nit == "CF" || nombre.Length is < 1 or > 160)
            return BadRequest("Ingresa un NIT válido y un nombre de hasta 160 caracteres.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO clientes_nit (nit,nombre) VALUES ({nit},{nombre})
            ON CONFLICT (nit) DO UPDATE SET nombre=EXCLUDED.nombre, actualizado_at=now()
            """, ct);
        TempData["Success"] = "Cliente guardado.";
        return RedirectToAction(nameof(Index), new { buscar = nit });
    }
}

public sealed class ClienteNitItem
{
    public string Nit { get; set; } = "";
    public string Nombre { get; set; } = "";
}
