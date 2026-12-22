using System.Security.Claims;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin,encargado")]
[Route("ventas")]
public sealed class VentasController(
    ControlOperativoDbContext db,
    GestionarPos pos,
    ICocinaConfiguracionRepository cocinaConfig,
    ITicketPrinterService printerService,
    ILogger<VentasController> logger) : Controller
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] string? sucursalId, [FromQuery] string? q, [FromQuery] bool posPanel, CancellationToken ct)
    {
        ViewData["PosPanel"] = posPanel;
        ViewData["Title"] = "Ventas recientes";

        var isSuperadmin = User.IsInRole("superadmin");
        var userBranch = User.FindFirst("sucursal_id")?.Value;

        // Superadmin may choose a branch or all branches. Every other account is
        // strictly scoped to its authenticated branch; query parameters never widen it.
        if (!isSuperadmin && string.IsNullOrWhiteSpace(userBranch)) return Forbid();
        var activeBranch = isSuperadmin ? (string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId.Trim()) : userBranch;

        var query = db.PosVentas.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(activeBranch) && activeBranch != "all")
        {
            query = query.Where(v => v.SucursalId == activeBranch);
        }

        var search = (q ?? "").Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(search))
        {
            var isCourtesySearch = search.Contains("cortes");
            var isVoidedSearch = search.Contains("anulad");
            query = query.Where(v => v.Cliente.ToLower().Contains(search)
                || v.Numero.ToString().Contains(search)
                || v.DescuentoCodigo.ToLower().Contains(search)
                || v.AnuladaMotivo.ToLower().Contains(search)
                || (isCourtesySearch && v.EsCortesia)
                || (isVoidedSearch && v.Estado == "Anulada"));
        }

        var ventasList = await query
            .OrderByDescending(v => v.CreatedAt)
            .Take(100)
            .ToListAsync(ct);

        var ventaIds = ventasList.Select(v => v.Id).ToList();

        var itemsList = ventaIds.Count == 0
            ? []
            : await db.PosVentaItems.AsNoTracking()
                .Where(i => ventaIds.Contains(i.VentaId))
                .OrderBy(i => i.Id)
                .ToListAsync(ct);

        var itemsByVenta = itemsList
            .GroupBy(i => i.VentaId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var sucursales = await db.Sucursales.AsNoTracking().Where(s => s.Activa).OrderBy(s => s.Nombre).ToListAsync(ct);
        var sucursalesMap = sucursales.ToDictionary(s => s.Id, s => s.Nombre);

        var uids = ventasList.Select(v => v.CreatedBy)
            .Concat(ventasList.Where(v => !string.IsNullOrWhiteSpace(v.AnuladaPor)).Select(v => v.AnuladaPor!))
            .Distinct()
            .ToList();
        var usuariosMap = uids.Count == 0
            ? new Dictionary<string, string>()
            : await db.Usuarios.AsNoTracking()
                .Where(u => uids.Contains(u.Uid))
                .ToDictionaryAsync(u => u.Uid, u => u.Username, ct);

        var aperturaIds = ventasList.Select(v => v.AperturaId).Distinct().ToArray();
        var openAperturas = aperturaIds.Length == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : (await db.AperturasCaja.AsNoTracking()
                .Where(a => aperturaIds.Contains(a.Id) && a.Estado == "Abierto")
                .Select(a => a.Id)
                .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var closedOrDraftAperturas = aperturaIds.Length == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : (await db.CierresCaja.AsNoTracking()
                .Where(c => c.AperturaId != null && aperturaIds.Contains(c.AperturaId))
                .Select(c => c.AperturaId!)
                .Distinct()
                .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        var prodIds = itemsList.Select(i => i.ProductoId).Distinct().ToArray();
        var prodMeta = prodIds.Length == 0
            ? new Dictionary<string, (string Tipo, bool RequiereCocina)>(StringComparer.Ordinal)
            : (await db.Productos.AsNoTracking()
                .Where(p => prodIds.Contains(p.Id))
                .Select(p => new { p.Id, p.Tipo, p.RequiereCocina })
                .ToListAsync(ct)).ToDictionary(p => p.Id, p => (p.Tipo, p.RequiereCocina), StringComparer.Ordinal);

        var comprobanteTipos = ventaIds.Count == 0
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : (await db.Database.SqlQuery<VentaComprobanteRow>($"""
                SELECT venta_id AS "VentaId", tipo AS "Tipo"
                FROM comprobante_ventas
                WHERE venta_id = ANY({ventaIds.ToArray()})
                """).ToListAsync(ct)).ToDictionary(x => x.VentaId, x => x.Tipo, StringComparer.Ordinal);

        var anulablesSet = new HashSet<string>(StringComparer.Ordinal);
        var voidPayloads = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var v in ventasList)
        {
            var canVoid = v.Estado == "Completada"
                && v.CierreId is null
                && openAperturas.Contains(v.AperturaId)
                && !closedOrDraftAperturas.Contains(v.AperturaId);
            if (!canVoid) continue;
            anulablesSet.Add(v.Id);
            var vItems = itemsByVenta.GetValueOrDefault(v.Id) ?? [];
            voidPayloads[v.Id] = new
            {
                id = v.Id,
                numero = v.Numero,
                cliente = string.IsNullOrWhiteSpace(v.Cliente) ? "Consumidor final" : v.Cliente,
                formaPago = v.EsCortesia ? "Cortesía" : v.FormaPago,
                total = v.Total,
                tipoComprobante = comprobanteTipos.GetValueOrDefault(v.Id, "Ticket"),
                items = vItems.Select(i =>
                {
                    var (tipoProd, requiereCocina) = prodMeta.TryGetValue(i.ProductoId, out var pm) ? pm : ("NoTransformado", false);
                    var preparado = tipoProd == "Transformado" || requiereCocina;
                    return new
                    {
                        id = i.Id,
                        nombre = i.ProductoNombre,
                        cantidad = i.Cantidad,
                        subtotal = i.Subtotal,
                        complemento = i.ComplementoNombre,
                        preparado,
                        descontoInventario = HasRecordedConsumption(i.ConsumoSnapshot)
                    };
                }).ToArray()
            };
        }

        var targetBranch = !string.IsNullOrWhiteSpace(activeBranch) && activeBranch != "all"
            ? activeBranch
            : sucursales.FirstOrDefault()?.Id ?? "";
        var printCfg = await cocinaConfig.ObtenerAsync(targetBranch, ct);

        var completedSales = ventasList.Where(v => v.Estado == "Completada").ToList();
        var voidedSalesCount = ventasList.Count - completedSales.Count;

        ViewBag.Sucursales = sucursales;
        ViewBag.SucursalesMap = sucursalesMap;
        ViewBag.UsuariosMap = usuariosMap;
        ViewBag.ItemsByVenta = itemsByVenta;
        ViewBag.SucursalSeleccionada = activeBranch ?? "";
        ViewBag.Busqueda = q ?? "";
        ViewBag.TotalMonto = completedSales.Sum(v => v.Total);
        ViewBag.TotalCantidad = completedSales.Count;
        ViewBag.TotalAnuladas = voidedSalesCount;
        ViewBag.PuedeAnularModulo = isSuperadmin || User.PuedeAcceder("ventas", PermisoAccion.Eliminar);
        ViewBag.VentasAnulables = anulablesSet;
        ViewBag.ComprobanteTipos = comprobanteTipos;
        ViewBag.VoidPayloadsJson = JsonSerializer.Serialize(voidPayloads, JsonOpts);
        ViewBag.PrintConfig = printCfg;
        ViewBag.Printers = printerService.ListarImpresorasDisponibles();
        ViewBag.SoportaImpresionWindows = printerService.SoportaImpresionDirectaWindows;

        return View(ventasList);
    }

    [HttpPost("{id}/anular")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Anular(string id, [FromBody] AnularPosVentaSolicitud? input, CancellationToken ct)
    {
        if (input is null)
            return BadRequest(new { ok = false, message = "Completa los datos para anular la venta." });
        try
        {
            var result = await pos.AnularVentaAsync(
                id,
                input,
                User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
                User.Identity?.Name ?? "",
                User.FindFirstValue(ClaimTypes.Role) ?? "",
                User.FindFirst("sucursal_id")?.Value,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                ct);
            return Ok(new { ok = true, data = result });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { ok = false, message = ex.Message });
        }
        catch (Exception ex) when (ex.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected })
        {
            return Conflict(new { ok = false, message = "La anulación coincidió con otra operación. Recarga e inténtalo de nuevo." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
        catch (Exception ex)
        {
            var traceId = HttpContext.TraceIdentifier;
            logger.LogError(ex, "Error inesperado al anular la venta {SaleId}. Actor {ActorUid}. Referencia {TraceId}",
                id, User.FindFirstValue(ClaimTypes.NameIdentifier), traceId);
            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                ok = false,
                message = $"No se pudo completar la anulación. Referencia de soporte: {traceId}.",
                traceId
            });
        }
    }

    [HttpPost("{id}/imprimir")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Imprimir(string id, [FromBody] ImprimirTicketRequest? input, CancellationToken ct)
    {
        var isSuperadmin = User.IsInRole("superadmin");
        var userBranch = User.FindFirst("sucursal_id")?.Value;
        if (!isSuperadmin && string.IsNullOrWhiteSpace(userBranch)) return Forbid();

        var venta = await cocinaConfig.ObtenerVentaParaImpresionAsync(id, isSuperadmin ? null : userBranch, ct);
        if (venta is null) return NotFound(new { ok = false, message = "Venta no encontrada." });

        var saleBranch = await db.PosVentas.AsNoTracking().Where(x => x.Id == id).Select(x => x.SucursalId).FirstAsync(ct);
        var cfg = await cocinaConfig.ObtenerAsync(saleBranch, ct);
        var printer = string.IsNullOrWhiteSpace(input?.Impresora) ? cfg.ImpresoraVentas : input.Impresora.Trim();
        var mode = string.IsNullOrWhiteSpace(input?.Modo) ? cfg.ImpresoraVentasModo : input.Modo.Trim();

        var result = await printerService.ImprimirVentaAsync(venta, printer, mode, ct);
        if (!result.Ok) return Conflict(new { ok = false, usarNavegador = false, message = result.Mensaje });
        return Ok(new { ok = true, usarNavegador = result.UsarNavegador, message = result.Mensaje, venta });
    }

    private static bool HasRecordedConsumption(string? consumoJson)
    {
        if (string.IsNullOrWhiteSpace(consumoJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(consumoJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return false;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.TryGetProperty("productoId", out var pid)
                    && !string.IsNullOrWhiteSpace(pid.GetString())
                    && el.TryGetProperty("cantidad", out var qty)
                    && qty.TryGetDecimal(out var dec) && dec > 0m)
                    return true;
            }
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private sealed class VentaComprobanteRow
    {
        public string VentaId { get; set; } = "";
        public string Tipo { get; set; } = "Ticket";
    }

    public sealed record ImprimirTicketRequest(string? Impresora = null, string? Modo = null);
}

