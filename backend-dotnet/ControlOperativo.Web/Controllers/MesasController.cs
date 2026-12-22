using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin,encargado")]
[Route("mesas")]
public sealed class MesasController(
    GestionarMesas mesas,
    ControlOperativoDbContext db) : Controller
{
    private static readonly JsonSerializerOptions ClientJson = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.Default };

    private string ActorUid => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private string ActorName => User.Identity?.Name ?? "";
    private string ActorRole => User.FindFirstValue(ClaimTypes.Role) ?? "";
    private string? RemoteIp => HttpContext.Connection.RemoteIpAddress?.ToString();

    private async Task<(string? BranchId, IReadOnlyList<SucursalOption> Branches)> ResolverSucursalAsync(string? requested, CancellationToken ct)
    {
        var global = User.IsInRole("superadmin");
        var adminBranch = User.FindFirst("sucursal_id")?.Value;
        var branches = await db.Sucursales.AsNoTracking()
            .Where(x => x.Activa && (global || x.Id == adminBranch))
            .OrderBy(x => x.Nombre)
            .Select(x => new SucursalOption(x.Id, x.Nombre))
            .ToListAsync(ct);

        if (!global)
        {
            if (string.IsNullOrWhiteSpace(adminBranch) || (!string.IsNullOrWhiteSpace(requested) && requested != adminBranch))
                return (null, branches);
            return (branches.Any(b => b.Id == adminBranch) ? adminBranch : null, branches);
        }

        var chosen = string.IsNullOrWhiteSpace(requested) || requested == "all"
            ? null
            : requested;
        if (chosen is null || branches.All(b => b.Id != chosen))
            return (null, branches);
        return (chosen, branches);
    }

    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] string? sucursalId, CancellationToken ct)
    {
        var (branchId, branches) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null && User.IsInRole("superadmin") && sucursalId is null or "all")
            return View("SeleccionarSucursal", branches.Select(b => new ControlOperativo.Application.Abstractions.SucursalOpcion(b.Id, b.Nombre)).ToArray());
        if (branchId is null) return Forbid();

        var panel = await mesas.ObtenerPanelAdminAsync(branchId, ct);
        ViewData["Title"] = "Mesas";
        ViewData["MesasInitial"] = JsonSerializer.Serialize(new
        {
            sucursalId = branchId,
            esSuperadmin = User.IsInRole("superadmin"),
            sucursales = branches,
            panel
        }, ClientJson);
        return View();
    }

    [HttpGet("api/panel")]
    public async Task<IActionResult> Panel([FromQuery] string? sucursalId, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () => Ok(new { ok = true, data = await mesas.ObtenerPanelAdminAsync(branchId, ct) }));
    }

    [HttpPost("api/configuracion"), ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarConfiguracion([FromQuery] string? sucursalId, [FromBody] GuardarMesaConfiguracionSolicitud solicitud, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () => Ok(new { ok = true, data = await mesas.GuardarConfiguracionAsync(branchId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct) }));
    }

    [HttpPost("api/zonas"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearZona([FromQuery] string? sucursalId, [FromBody] GuardarZonaMesaSolicitud solicitud, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () => StatusCode(201, new { ok = true, data = await mesas.CrearZonaAsync(branchId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct) }));
    }

    [HttpPut("api/zonas/{zonaId}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ActualizarZona(string zonaId, [FromQuery] string? sucursalId, [FromBody] GuardarZonaMesaSolicitud solicitud, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () => Ok(new { ok = true, data = await mesas.ActualizarZonaAsync(branchId, zonaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct) }));
    }

    [HttpPost("api/mesas"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearMesa([FromQuery] string? sucursalId, [FromBody] CrearMesaSolicitud solicitud, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () => StatusCode(201, new { ok = true, data = await mesas.CrearMesaAsync(branchId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct) }));
    }

    [HttpPost("api/mesas/lote"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearMesasLote([FromQuery] string? sucursalId, [FromBody] CrearMesasLoteSolicitud solicitud, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () =>
        {
            var res = await mesas.CrearMesasLoteAsync(branchId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct);
            return StatusCode(res.Repetida ? 200 : 201, new { ok = true, data = res });
        });
    }

    [HttpPut("api/mesas/{mesaId}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ActualizarMesa(string mesaId, [FromQuery] string? sucursalId, [FromBody] ActualizarMesaSolicitud solicitud, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () => Ok(new { ok = true, data = await mesas.ActualizarMesaAsync(branchId, mesaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct) }));
    }

    [HttpPost("api/mesas/estado"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CambiarEstadoMesas([FromQuery] string? sucursalId, [FromBody] DesactivarMesasSolicitud solicitud, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () => Ok(new { ok = true, actualizadas = await mesas.CambiarEstadoMesasAsync(branchId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct) }));
    }

    [HttpPost("api/distribucion/borrador"), ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarBorrador([FromQuery] string? sucursalId, [FromBody] GuardarDistribucionSolicitud solicitud, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () => Ok(new { ok = true, data = await mesas.GuardarBorradorDistribucionAsync(branchId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct) }));
    }

    [HttpPost("api/distribucion/publicar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Publicar([FromQuery] string? sucursalId, [FromBody] GuardarDistribucionSolicitud solicitud, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () => Ok(new { ok = true, data = await mesas.PublicarDistribucionAsync(branchId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct) }));
    }

    [HttpPost("api/distribucion/descartar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DescartarBorrador([FromQuery] string? sucursalId, [FromQuery] string zonaId, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () =>
        {
            await mesas.DescartarBorradorDistribucionAsync(branchId, zonaId, ActorUid, ct);
            return Ok(new { ok = true });
        });
    }

    [HttpGet("api/historial")]
    public async Task<IActionResult> Historial(
        [FromQuery] string? sucursalId,
        [FromQuery] DateOnly? desde,
        [FromQuery] DateOnly? hasta,
        [FromQuery] string? mesaId,
        [FromQuery] string? estado,
        [FromQuery] string? buscar,
        CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        if (desde.HasValue && hasta.HasValue && desde.Value > hasta.Value)
            return BadRequest(new { ok = false, message = "La fecha inicial no puede ser mayor que la fecha final." });
        return await EjecutarAsync(async () => Ok(new
        {
            ok = true,
            data = await mesas.ConsultarHistorialAsync(new FiltroHistorialMesas(branchId, desde, hasta, mesaId, estado, buscar), ct)
        }));
    }

    [HttpGet("api/cuentas/{cuentaId}")]
    public async Task<IActionResult> DetalleCuenta(string cuentaId, [FromQuery] string? sucursalId, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        var detail = await mesas.ObtenerCuentaDetalleAsync(branchId, cuentaId, ct);
        return detail is null ? NotFound(new { ok = false, message = "Cuenta no encontrada en esta sucursal." }) : Ok(new { ok = true, data = detail });
    }

    [HttpPost("api/cuentas/{cuentaId}/transferir-responsable"), ValidateAntiForgeryToken]
    public async Task<IActionResult> TransferirResponsable(string cuentaId, [FromQuery] string? sucursalId, [FromBody] TransferirResponsableCuentaSolicitud solicitud, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () => Ok(new { ok = true, data = await mesas.TransferirResponsableAsync(branchId, cuentaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct) }));
    }

    [HttpPost("api/cuentas/{cuentaId}/cancelar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelarCuenta(string cuentaId, [FromQuery] string? sucursalId, [FromBody] CancelarCuentaMesaSolicitud solicitud, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () => Ok(new { ok = true, data = await mesas.CancelarCuentaAsync(branchId, cuentaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct) }));
    }

    [HttpPost("api/cuentas/{cuentaId}/finalizar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> FinalizarAtencion(string cuentaId, [FromQuery] string? sucursalId, [FromBody] FinalizarAtencionMesaSolicitud solicitud, CancellationToken ct)
    {
        var (branchId, _) = await ResolverSucursalAsync(sucursalId, ct);
        if (branchId is null) return Forbid();
        return await EjecutarAsync(async () => Ok(new { ok = true, data = await mesas.FinalizarAtencionAsync(branchId, cuentaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct) }));
    }

    private async Task<IActionResult> EjecutarAsync(Func<Task<IActionResult>> work)
    {
        try { return await work(); }
        catch (MesasConflictoVersionException ex) { return Conflict(new { ok = false, code = "CONFLICTO_VERSION", versionActual = ex.VersionActual, message = ex.Message }); }
        catch (MesasIdempotenciaException ex) { return Conflict(new { ok = false, code = "IDEMPOTENCIA_CONFLICTO", message = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(403, new { ok = false, message = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { ok = false, message = ex.Message }); }
        catch (Exception ex) when (ex.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected })
        { return Conflict(new { ok = false, code = "REINTENTAR", message = "La operación coincidió con otro cambio simultáneo. Recarga e inténtalo de nuevo." }); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Conflict(new { ok = false, message = "Ya existe un registro con ese identificador o código." }); }
    }

    private sealed record SucursalOption(string Id, string Nombre);
}
