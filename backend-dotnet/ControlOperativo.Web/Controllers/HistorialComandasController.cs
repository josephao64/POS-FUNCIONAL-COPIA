using System.Globalization;
using System.Security.Claims;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Web.Models;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin,encargado")]
[Route("historial-comandas")]
public sealed class HistorialComandasController(ControlOperativoDbContext db) : Controller
{
    private HistorialComandasService Servicio => new(db);

    [HttpGet("")]
    public async Task<IActionResult> Index(string? numero, string? sucursalId, string? mesa,
        string? desde, string? hasta, string? estado, string? usuario, int pagina = 1,
        string? id = null, string? area = null, CancellationToken ct = default)
    {
        var empresa = User.FindFirst("empresa_id")?.Value;
        var super = User.IsInRole("superadmin");
        var scope = super ? "" : User.FindFirst("sucursal_id")?.Value;
        if (string.IsNullOrWhiteSpace(empresa) || scope is null || (!super && string.IsNullOrWhiteSpace(scope)))
            return Forbid();
        sucursalId = super ? (sucursalId ?? "").Trim() : scope;
        var sucursales = await db.Database.SqlQuery<SucursalHistorialOpcion>($"""
            SELECT id AS "Id", nombre AS "Nombre" FROM sucursales
            WHERE empresa_id={empresa} AND ({scope}='' OR id={scope}) ORDER BY nombre
            """).ToListAsync(ct);
        if (sucursalId.Length > 0 && !sucursales.Any(s => s.Id == sucursalId)) return Forbid();
        numero = (numero ?? "").Trim().TrimStart('#');
        if (numero.Length > 0)
        {
            if (!long.TryParse(numero, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return BadRequest("Orden inválida.");
            numero = n.ToString(CultureInfo.InvariantCulture);
        }
        mesa = (mesa ?? "").Trim(); estado = (estado ?? "").Trim(); usuario = (usuario ?? "").Trim();
        area = (area ?? "").Trim(); desde = (desde ?? "").Trim(); hasta = (hasta ?? "").Trim();
        if ((estado.Length > 0 && !HistorialComandasModel.Estados.Contains(estado))
            || (desde.Length > 0 && !DateOnly.TryParseExact(desde, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            || (hasta.Length > 0 && !DateOnly.TryParseExact(hasta, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            || (desde.Length > 0 && hasta.Length > 0 && string.CompareOrdinal(desde, hasta) > 0))
            return BadRequest("Filtros inválidos.");
        var config = sucursalId.Length > 0 ? await Servicio.ConfigAsync(sucursalId, ct) : new HistorialConfig();
        var ventana = HistorialComandasService.Ventana(config, DateTime.UtcNow);
        string inicio = ventana.Desde, fin = ventana.Hasta;
        if (desde.Length > 0 || hasta.Length > 0)
        {
            inicio = desde.Length == 0 ? "" : DateOnly.ParseExact(desde, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToDateTime(new TimeOnly(6, 0), DateTimeKind.Utc).ToString("O");
            fin = hasta.Length == 0 ? "" : DateOnly.ParseExact(hasta, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddDays(1).ToDateTime(new TimeOnly(6, 0), DateTimeKind.Utc).ToString("O");
        }
        pagina = Math.Clamp(pagina, 1, 100000);
        var filas = await Servicio.ConsultarAsync(new(empresa, sucursalId, area, numero, mesa, estado, usuario, inicio, fin, (pagina - 1) * 100), ct);
        var visibles = filas.Take(100).ToList();
        var seleccionada = string.IsNullOrEmpty(id) ? null : visibles.FirstOrDefault(x => x.Id == id);
        var eventos = seleccionada is null ? [] : await Servicio.EventosAsync(seleccionada.Id, ct);
        return View(new HistorialComandasModel
        {
            Numero = numero, SucursalId = sucursalId, Mesa = mesa, Desde = desde, Hasta = hasta,
            Estado = estado, Usuario = usuario, Area = area, Pagina = pagina, HayMas = filas.Count > 100,
            PuedeElegirSucursal = super, Sucursales = sucursales, Comandas = visibles,
            Seleccionada = seleccionada, Eventos = eventos, Config = config,
            Areas = await Servicio.AreasAsync(ct), PuedeConfigurar = (super || User.IsInRole("admin"))
                && sucursalId.Length > 0 && User.PuedeAcceder("cocina-configuracion", "editar")
        });
    }

}
