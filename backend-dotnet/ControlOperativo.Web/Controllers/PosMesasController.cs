using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "viewer,superadmin")]
[Route("pos/mesas")]
public sealed class PosMesasController(
    GestionarMesas mesas,
    ControlOperativoDbContext db,
    DespacharImpresionComandas despacharImpresion,
    ICocinaConfiguracionRepository cocinaConfig,
    ITicketPrinterService printerService,
    ColaEscrituras colaEscrituras,
    IWebHostEnvironment hostEnv) : Controller
{
    private string ActorUid => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private string ActorName => User.Identity?.Name ?? "";
    private string ActorRole => User.FindFirstValue(ClaimTypes.Role) ?? "";
    private bool PuedeConsultarHistorialMesas => User.IsInRole("superadmin") || User.IsInRole("admin") || ReglasMesas.PuedeConsultarHistorialPos(ActorRole);
    private string? RemoteIp => HttpContext.Connection.RemoteIpAddress?.ToString();

    private async Task<string?> SucursalActivaAsync(CancellationToken ct)
    {
        var branch = await db.AperturasCaja.AsNoTracking()
            .Where(a => a.UsuarioUid == ActorUid && a.Estado == "Abierto")
            .OrderByDescending(a => a.InicioAt)
            .Select(a => a.SucursalId)
            .FirstOrDefaultAsync(ct);

        if (branch is null) return null;
        if (!User.IsInRole("superadmin") && branch != User.FindFirstValue("sucursal_id"))
            return null;
        return branch;
    }

    [HttpGet("panel")]
    public async Task<IActionResult> Panel(CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null)
            return Conflict(new { ok = false, message = "Abre tu turno de caja para usar mesas." });

        return await EjecutarAsync(async () => Ok(new { ok = true, data = await mesas.ObtenerPanelPosAsync(branch, ct) }));
    }

    [HttpPost("cuentas/abrir"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AbrirCuenta([FromBody] AbrirCuentaMesaSolicitud solicitud, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja antes de abrir una mesa." });

        return await EjecutarAsync(async () => StatusCode(201, new
        {
            ok = true,
            data = await mesas.AbrirCuentaAsync(branch, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct)
        }));
    }

    [HttpGet("cuentas/{cuentaId}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> DetalleCuenta(string cuentaId, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para consultar cuentas de mesa." });

        var detail = await mesas.ObtenerCuentaDetalleAsync(branch, cuentaId, ct);
        if (detail is null)
            return NotFound(new { ok = false, message = "No se encontró la cuenta en esta sucursal." });

        if (!PuedeConsultarHistorialMesas && ReglasMesas.EsCuentaHistorica(detail.Estado, detail.MesaOcupada, detail.FinalizadaAt, esParaLlevar: detail.MesaId is null))
            return StatusCode(403, new { ok = false, code = "ACCESO_RESTRINGIDO", message = "No tienes permiso para consultar el historial de cuentas pagadas, canceladas o finalizadas." });

        return Ok(new { ok = true, data = detail });
    }

    [HttpPut("cuentas/{cuentaId}/pendientes"), ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarPendientes(string cuentaId, [FromBody] GuardarPendientesCuentaSolicitud solicitud, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para editar la cuenta." });

        return await EjecutarAsync(async () => Ok(new
        {
            ok = true,
            data = await mesas.GuardarPendientesAsync(branch, cuentaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct)
        }));
    }

    [HttpGet("cuentas/{cuentaId}/cobro-pendiente/{operacionId}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> RecuperarCobroPendiente(string cuentaId, string operacionId, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para recuperar el cobro." });
        var ownPayment = await db.CuentasMesaOperaciones.AsNoTracking().AnyAsync(o =>
            o.OperacionId == operacionId && o.CuentaId == cuentaId && o.SucursalId == branch && o.Tipo == "Cobrar" && o.ActorUid == ActorUid, ct);
        if (!ownPayment) return NotFound(new { ok = false, message = "El cobro aún no está registrado." });
        var detail = await mesas.ObtenerCuentaDetalleAsync(branch, cuentaId, ct);
        return detail is null ? NotFound() : Ok(new { ok = true, data = detail });
    }

    [HttpPut("cuentas/{cuentaId}/descuento"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AplicarDescuento(string cuentaId, [FromBody] DescuentoMesaSolicitud solicitud, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para modificar el descuento." });
        return await EjecutarAsync(async () => Ok(new { ok = true,
            data = await mesas.AplicarDescuentoMesaAsync(branch, cuentaId, solicitud, ActorUid, ActorRole, ct) }));
    }

    [HttpPost("cuentas/{cuentaId}/enviar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> EnviarPedido(string cuentaId, [FromBody] EnviarPedidoMesaSolicitud solicitud, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para enviar pedidos." });

        return await EjecutarAsync(async () =>
        {
            var result = await mesas.EnviarPedidoAsync(branch, cuentaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct);

            // Notificar / imprimir comandas por área e impresora DESPUÉS de confirmar la transacción,
            // con aislamiento de fallos para que un error de impresora nunca revierta el envío.
            object? comandaImpresion = null;
            if (!result.Repetida && !string.IsNullOrEmpty(result.ComandaId))
            {
                try
                {
                    var despacho = await despacharImpresion.ImprimirDeEnvioMesaAsync(result.Envio.Id, branch, soloSiAutoDesdePos: true, ct);
                    if (despacho is not null)
                    {
                        comandaImpresion = new
                        {
                            impresa = despacho.Impresa,
                            usarNavegador = despacho.UsarNavegador,
                            impresora = despacho.Impresora,
                            mensaje = despacho.Mensaje,
                            comanda = despacho.Comanda,
                            comandasNavegador = despacho.ComandasNavegador
                        };
                    }
                }
                catch (Exception ex)
                {
                    comandaImpresion = new { impresa = false, usarNavegador = false, impresora = "", mensaje = $"El envío se registró, pero falló la impresión automática: {ex.Message}" };
                }
            }

            return StatusCode(result.Repetida ? 200 : 201, new { ok = true, data = result, comandaImpresion });
        });
    }

    [HttpPost("comandas/{comandaId}/imprimir"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ReimprimirComanda(string comandaId, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para reimprimir comandas." });

        // Reimprimir es solo lectura de la comanda existente: nunca crea envíos ni consumos nuevos.
        var despacho = await despacharImpresion.ImprimirComandaAsync(comandaId, branch, null, null, soloMarcar: false, ct);
        if (despacho is null) return NotFound(new { ok = false, message = "Comanda no encontrada en esta sucursal." });

        var anyOk = despacho.Impresa || despacho.ComandasNavegador.Count > 0;
        if (!anyOk) return Conflict(new { ok = false, usarNavegador = false, message = despacho.Mensaje });

        return Ok(new
        {
            ok = true,
            usarNavegador = despacho.ComandasNavegador.Count > 0,
            comanda = despacho.Comanda,
            comandasNavegador = despacho.ComandasNavegador,
            message = despacho.Mensaje
        });
    }

    [HttpPost("cuentas/{cuentaId}/cambiar-mesa"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CambiarMesa(string cuentaId, [FromBody] CambiarMesaCuentaSolicitud solicitud, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para cambiar de mesa." });

        return await EjecutarAsync(async () => Ok(new
        {
            ok = true,
            data = await mesas.CambiarMesaAsync(branch, cuentaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct)
        }));
    }

    [HttpPost("cuentas/{cuentaId}/transferir-responsable"), ValidateAntiForgeryToken]
    public async Task<IActionResult> TransferirResponsable(string cuentaId, [FromBody] TransferirResponsableCuentaSolicitud solicitud, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para transferir cuentas." });

        return await EjecutarAsync(async () => Ok(new
        {
            ok = true,
            data = await mesas.TransferirResponsableAsync(branch, cuentaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct)
        }));
    }

    [HttpPost("cuentas/{cuentaId}/cancelar-item"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelarItem(string cuentaId, [FromBody] CancelarItemMesaSolicitud solicitud, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para cancelar artículos." });

        return await EjecutarAsync(async () => Ok(new
        {
            ok = true,
            data = await mesas.CancelarItemEnviadoAsync(branch, cuentaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct)
        }));
    }

    [HttpPost("cuentas/{cuentaId}/editar-precio"), ValidateAntiForgeryToken]
    public async Task<IActionResult> EditarPrecio(string cuentaId, [FromBody] EditarPrecioItemEnviadoSolicitud solicitud, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para editar precios." });

        return await EjecutarAsync(async () => Ok(new
        {
            ok = true,
            data = await mesas.EditarPrecioItemEnviadoAsync(branch, cuentaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct)
        }));
    }

    [HttpPost("cuentas/{cuentaId}/cancelar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelarCuenta(string cuentaId, [FromBody] CancelarCuentaMesaSolicitud solicitud, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para cancelar la cuenta." });

        return await EjecutarAsync(async () => Ok(new
        {
            ok = true,
            data = await mesas.CancelarCuentaAsync(branch, cuentaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct)
        }));
    }

    [HttpPost("cuentas/{cuentaId}/confirmar-directo"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmarDirecto(string cuentaId, [FromBody] ConfirmarEntregaDirectoSolicitud solicitud, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para confirmar entregas." });

        return await EjecutarAsync(async () => Ok(new
        {
            ok = true,
            data = await mesas.ConfirmarEntregaDirectoAsync(branch, cuentaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct)
        }));
    }

    [HttpPost("cuentas/{cuentaId}/cobrar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CobrarCuenta(string cuentaId, [FromBody] CobrarCuentaMesaSolicitud solicitud, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja antes de cobrar." });

        return await EjecutarAsync(async () =>
        {
            CobrarCuentaMesaResultado result;
            using (var lease = await colaEscrituras.EsperarVentaAsync(branch, ct))
            {
                if (!lease.IsAcquired)
                {
                    Response.Headers.RetryAfter = "1";
                    return StatusCode(429, new { ok = false, code = "REINTENTAR_VENTA", message = "Hay cobros en espera. Intenta cobrar de nuevo en un momento." });
                }
                result = await mesas.CobrarCuentaAsync(branch, cuentaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct);
            }

            var datosFel = result.Venta.TipoComprobante == "FEL"
                ? await db.InfileConfiguraciones.AsNoTracking().Where(x => x.SucursalId == branch)
                    .Select(x => new { x.Nit, x.RazonSocial, x.NombreComercial, x.Direccion, x.Establecimiento, x.Regimen }).FirstOrDefaultAsync(ct)
                : null;

            object? comandaImpresion = null;
            IReadOnlyList<ImpresionTicketComanda> comandasSimulacion = [];
            if (!result.Repetida && !string.IsNullOrEmpty(result.EnvioMesaGeneradoId))
            {
                try
                {
                    var despacho = await despacharImpresion.ImprimirDeEnvioMesaAsync(result.EnvioMesaGeneradoId, branch, soloSiAutoDesdePos: true, ct);
                    if (despacho is not null)
                    {
                        comandaImpresion = new
                        {
                            impresa = despacho.Impresa,
                            usarNavegador = despacho.UsarNavegador,
                            impresora = despacho.Impresora,
                            mensaje = despacho.Mensaje,
                            comanda = despacho.Comanda,
                            comandasNavegador = despacho.ComandasNavegador
                        };
                    }
                }
                catch (Exception ex)
                {
                    comandaImpresion = new { impresa = false, usarNavegador = false, impresora = "", mensaje = $"Cobro registrado, pero falló la impresión de comanda: {ex.Message}" };
                }

                if (hostEnv.IsDevelopment())
                {
                    try
                    {
                        comandasSimulacion = await cocinaConfig.ObtenerComandasParaImpresionAsync(
                            result.EnvioMesaGeneradoId, porVentaId: false, porEnvioMesaId: true, branch, ct);
                    }
                    catch { }
                }
            }

            return StatusCode(result.Repetida ? 200 : 201, new { ok = true, data = result, datosFel, comandaImpresion, comandasSimulacion });
        });
    }

    [HttpPost("cuentas/{cuentaId}/finalizar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> FinalizarAtencion(string cuentaId, [FromBody] FinalizarAtencionMesaSolicitud solicitud, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para finalizar la atención." });

        return await EjecutarAsync(async () => Ok(new
        {
            ok = true,
            data = await mesas.FinalizarAtencionAsync(branch, cuentaId, solicitud, ActorUid, ActorName, ActorRole, RemoteIp, ct)
        }));
    }

    [HttpGet("historial")]
    [Authorize(Roles = "admin,superadmin")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Historial([FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] string? estado, [FromQuery] string? buscar, CancellationToken ct)
    {
        if (!PuedeConsultarHistorialMesas)
            return StatusCode(403, new { ok = false, code = "ACCESO_RESTRINGIDO", message = "No tienes permiso para consultar el historial de mesas." });

        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para consultar el historial de mesas." });

        return await EjecutarAsync(async () => Ok(new
        {
            ok = true,
            data = await mesas.ConsultarHistorialAsync(new FiltroHistorialMesas(branch, desde, hasta, null, estado, buscar, 60), ct)
        }));
    }

    // Imprime el detalle de una cuenta abierta como «no pagada». No cobra, no cierra la cuenta ni toca inventario.
    [HttpPost("cuentas/{cuentaId}/precuenta/imprimir"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ImprimirPrecuenta(string cuentaId, [FromBody] ImprimirPrecuentaSolicitud? input, CancellationToken ct)
    {
        var branch = await SucursalActivaAsync(ct);
        if (branch is null) return Conflict(new { ok = false, message = "Abre tu turno de caja para imprimir cuentas." });

        var cuenta = await mesas.ObtenerCuentaDetalleAsync(branch, cuentaId, ct);
        if (cuenta is null) return NotFound(new { ok = false, message = "No se encontró la cuenta en esta sucursal." });
        if (cuenta.Estado != "Abierta" || cuenta.VentaId is not null)
            return Conflict(new { ok = false, message = "Solo se puede imprimir como no pagada una cuenta abierta." });

        var items = cuenta.Items.Where(i => i.Estado != "Cancelado" && (cuenta.MesaId is null || i.Cantidad > i.CantidadPagada)).ToList();
        if (items.Count == 0) return Conflict(new { ok = false, message = "La cuenta no tiene artículos para imprimir." });

        var ticketItems = items.Select(i => new ImpresionVentaItem(i.ProductoNombre,
            i.Cantidad - (cuenta.MesaId is null ? 0m : i.CantidadPagada), i.PrecioUnitario,
            cuenta.MesaId is null ? i.Subtotal : PagosMesa.Importe(i.PrecioUnitario, i.CantidadPagada, i.Cantidad - i.CantidadPagada), i.ComplementoNombre)).ToList();
        var subtotal = PagosMesa.Dinero(ticketItems.Sum(i => i.Subtotal));
        var descuento = cuenta.MesaId is not null ? subtotal - cuenta.SaldoPendiente
            : PagosMesa.Dinero(subtotal * Math.Clamp(input?.DescuentoPorcentaje ?? 0m, 0m, 100m) / 100m);
        var pct = subtotal > 0 ? PagosMesa.Dinero(descuento * 100m / subtotal) : 0m;
        var codigo = (cuenta.MesaId is not null ? cuenta.DescuentoAplicado?.Codigo ?? "" : input?.DescuentoCodigo ?? "").Trim();
        if (codigo.Length > 40) codigo = codigo[..40];
        var ticket = new ImpresionTicketVenta(
            cuenta.Id, cuenta.Numero, cuenta.SucursalId, ActorName, cuenta.Cliente, string.IsNullOrWhiteSpace(cuenta.Nit) ? "CF" : cuenta.Nit,
            Infrastructure.Printing.TicketPrinterService.TipoPrecuenta, "NO PAGADO", subtotal - descuento, 0m, 0m, DateTime.UtcNow,
            ticketItems,
            MesaCodigo: cuenta.MesaId is null ? "" : cuenta.MesaCodigo, MesaNombre: cuenta.MesaId is null ? "" : cuenta.MesaNombre,
            Subtotal: subtotal, DescuentoPorcentaje: pct, DescuentoMonto: descuento, DescuentoCodigo: codigo,
            ModalidadPedido: ControlOperativo.Domain.Entities.PedidoModalidad.Etiqueta(cuenta.MesaId is null ? "" : cuenta.MesaCodigo, cuenta.OrigenPedido));

        var cfg = await cocinaConfig.ObtenerAsync(branch, ct);
        var printer = string.IsNullOrWhiteSpace(input?.Impresora) ? cfg.ImpresoraVentas : input.Impresora.Trim();
        var mode = string.IsNullOrWhiteSpace(input?.Modo) ? cfg.ImpresoraVentasModo : input.Modo.Trim();
        using var printCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        printCts.CancelAfter(TimeSpan.FromSeconds(12));
        ImpresionResultado result;
        try { result = await printerService.ImprimirVentaAsync(ticket, printer, mode, printCts.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { return Conflict(new { ok = false, usarNavegador = false, message = "La impresora tardó demasiado en responder. Verifica la conexión e inténtalo nuevamente." }); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { return Conflict(new { ok = false, usarNavegador = false, message = $"Error al comunicarse con la impresora: {ex.Message}" }); }
        if (!result.Ok) return Conflict(new { ok = false, usarNavegador = false, message = result.Mensaje });
        return Ok(new { ok = true, usarNavegador = result.UsarNavegador, message = result.Mensaje });
    }

    public sealed record ImprimirPrecuentaSolicitud(string? Impresora = null, string? Modo = null, decimal? DescuentoPorcentaje = null, string? DescuentoCodigo = null);

    private async Task<IActionResult> EjecutarAsync(Func<Task<IActionResult>> work)
    {
        try { return await work(); }
        catch (MesasConfirmacionRequeridaException ex) { return Conflict(new { ok = false, code = "CONFIRMACION_FISICA_REQUERIDA", message = ex.Message, faltantes = ex.Faltantes }); }
        catch (MesasConflictoVersionException ex) { return Conflict(new { ok = false, code = "CONFLICTO_VERSION", versionActual = ex.VersionActual, message = ex.Message }); }
        catch (MesasIdempotenciaException ex) { return Conflict(new { ok = false, code = "IDEMPOTENCIA_CONFLICTO", message = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(403, new { ok = false, code = "AUTORIZACION_RECHAZADA", message = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { ok = false, message = ex.Message }); }
        catch (Exception ex) when (ex.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected })
        { return Conflict(new { ok = false, code = "REINTENTAR_VENTA", message = "La operación coincidió con otro movimiento simultáneo. Inténtalo de nuevo." }); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Conflict(new { ok = false, message = "La mesa u operación ya fue procesada por otra sesión." }); }
    }
}
