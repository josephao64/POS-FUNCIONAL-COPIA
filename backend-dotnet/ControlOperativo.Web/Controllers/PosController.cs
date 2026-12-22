using System.Security.Claims;
using System.Text.Json;
using System.Text.Encodings.Web;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles="viewer,superadmin")]
[Route("pos")]
public sealed class PosController(
    GestionarPos pos,
    GestionarProductos productos,
    GestionarCaja caja,
    IPosOperacionRepository operaciones,
    ControlOperativoDbContext db,
    ICocinaConfiguracionRepository cocinaConfig,
    DespacharImpresionComandas despacharImpresion,
    ITicketPrinterService printerService,
    ColaEscrituras colaEscrituras,
    GestionarDescuentosPos descuentos,
    IWebHostEnvironment hostEnv):Controller
{
    private static readonly JsonSerializerOptions ClientJson=new(JsonSerializerDefaults.Web){Encoder=JavaScriptEncoder.Default};

    [HttpGet("comprobantes/regla")]
    public async Task<IActionResult> ReglaComprobante([FromQuery] string metodo,CancellationToken ct)
    {
        if(metodo==ReglasDescuentosPos.FormaPagoCortesia)
            return Json(new { modalidad="Ticket", impresionAutomatica=false, regla="Cortesía" });
        if(metodo is not("Efectivo" or "Tarjeta" or "PedidosYa"))return BadRequest();
        var context=await pos.ContextoAsync(ActorUid(),ct);
        if(context is null)return Forbid();
        var rules=await db.ComprobanteReglas.AsNoTracking().Where(x=>x.SucursalId==context.SucursalId && (x.Metodo==metodo || x.Metodo=="General") && x.Activa).ToListAsync(ct);
        var localNow=TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,TimeZoneInfo.FindSystemTimeZoneById("America/Guatemala"));
        var rule=ComprobanteResolver.Elegir(rules,metodo,metodo,localNow);
        return Json(new { modalidad=rule?.Modalidad??"Ticket", impresionAutomatica=true, regla=rule?.Metodo??"Predeterminado" });
    }

    [HttpGet("")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var context=await pos.ContextoAsync(ActorUid(),ct);
        context??=await pos.CatalogoCerradoAsync(ActorUid(),ct);
        if(context is null && User.IsInRole("superadmin"))return Redirect("/caja/abrir?regresarAlPos=true");
        if(context is null)return Forbid();
        if(User.IsInRole("viewer") && string.IsNullOrEmpty(context.AperturaId)) return RedirectToAction("Abrir","Caja");
        if(User.IsInRole("superadmin") && string.IsNullOrEmpty(context.AperturaId)) return Redirect("/caja/abrir?regresarAlPos=true");
        var printCfg=await cocinaConfig.ObtenerAsync(context.SucursalId,ct);
        var mesasHabilitado=await db.MesasConfiguraciones.AsNoTracking()
            .Where(c=>c.SucursalId==context.SucursalId)
            .Select(c=>c.Habilitado)
            .FirstOrDefaultAsync(ct);
        var branchPosCfg = await db.Sucursales.AsNoTracking()
            .Where(x => x.Id == context.SucursalId)
            .Select(x => new { x.MostrarGuiasPos, x.PermitirVentaSinExistenciasPos })
            .SingleAsync(ct);
        ViewData["PosSettings"]=JsonSerializer.Serialize(new{
            turnos=await caja.TurnosAsync(ct),
            puedeOperar=User.IsInRole("viewer") || User.IsInRole("superadmin"),
            esAdministrador=User.IsInRole("superadmin") || User.IsInRole("admin") || User.IsInRole("encargado"),
            impresoraVentas=printCfg.ImpresoraVentas,
            impresoraVentasModo=printCfg.ImpresoraVentasModo,
            mesasHabilitado,
            mostrarGuias = branchPosCfg.MostrarGuiasPos,
            permitirVentaSinExistencias = branchPosCfg.PermitirVentaSinExistenciasPos,
            puedeConfigurarGuias = User.IsInRole("superadmin") || User.IsInRole("admin"),
            puedeVerHistorialMesas = false,
            sucursalId = context.SucursalId,
            esDesarrollo = hostEnv.IsDevelopment()
        },ClientJson);
        ViewData["PosContext"] = JsonSerializer.Serialize(context,ClientJson);
        ViewData["Title"]="Punto de venta";
        return View(context);
    }

    [HttpGet("abrir")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> AbrirCaja(CancellationToken ct)
    {
        var active=await pos.ContextoAsync(ActorUid(),ct);
        if(active is not null)return RedirectToAction(nameof(Index));
        var closed=await pos.CatalogoCerradoAsync(ActorUid(),ct);
        if(closed is null)return Forbid();
        var printCfg=await cocinaConfig.ObtenerAsync(closed.SucursalId,ct);
        ViewData["PosSettings"]=JsonSerializer.Serialize(new{
            turnos=await caja.TurnosAsync(ct),
            puedeOperar=true,
            impresoraVentas=printCfg.ImpresoraVentas,
            impresoraVentasModo=printCfg.ImpresoraVentasModo,
            impresorasDisponibles=printerService.ListarImpresorasDisponibles(),
            soportaImpresionDirecta=printerService.SoportaImpresionDirectaWindows,
            permitirVentaSinExistencias = closed.PermitirVentaSinExistencias,
            puedeVerHistorialMesas = false
        },ClientJson);
        ViewData["PosContext"]=JsonSerializer.Serialize(closed,ClientJson);
        ViewData["Title"]="Abrir caja";
        ViewData["ForzarApertura"]=true;
        return View("Index",closed);
    }

    [HttpGet("impresoras")]
    public async Task<IActionResult> Impresoras(CancellationToken ct)
    {
        var context=await pos.ContextoAsync(ActorUid(),ct)??await pos.CatalogoCerradoAsync(ActorUid(),ct);
        if(context is null)return Forbid();
        var cfg=await cocinaConfig.ObtenerAsync(context.SucursalId,ct);
        return Json(new{
            ok=true,
            impresoraVentas=cfg.ImpresoraVentas,
            impresoraVentasModo=cfg.ImpresoraVentasModo,
            impresoras=printerService.ListarImpresorasDisponibles(),
            soportaImpresionDirecta=printerService.SoportaImpresionDirectaWindows
        });
    }

    [HttpGet("contexto")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Contexto(CancellationToken ct)
    {
        var context=await pos.ContextoAsync(ActorUid(),ct);
        context??=await pos.CatalogoCerradoAsync(ActorUid(),ct);
        return context is null?Forbid():Json(new{ok=true,data=context});
    }

    [HttpGet("descuentos")]
    public async Task<IActionResult> Descuentos(CancellationToken ct)
    {
        var context = await pos.ContextoAsync(ActorUid(), ct);
        if (context is null || string.IsNullOrEmpty(context.AperturaId))
            return Conflict(new { ok = false, message = "Abre tu caja antes de aplicar un descuento." });

        var catalog = await descuentos.ObtenerCatalogoPosAsync(context.SucursalId, ct);
        return Json(new { ok = true, data = catalog });
    }

    [HttpPost("descuentos/autorizar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AutorizarDescuento([FromBody] PosDescuentoAutorizacionSolicitud? input, CancellationToken ct)
    {
        var context = await pos.ContextoAsync(ActorUid(), ct);
        if (context is null || string.IsNullOrEmpty(context.AperturaId))
            return Conflict(new { ok = false, message = "Abre tu caja antes de autorizar un descuento." });

        if (input is null)
            return BadRequest(new { ok = false, message = "Completa los datos para autorizar el descuento." });

        try
        {
            var authorized = await descuentos.AutorizarParaPosAsync(input, context.SucursalId, context.AperturaId, ActorUid(), ct);
            return Ok(new { ok = true, data = authorized });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { ok = false, message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
    }

    [HttpPost("productos/rapidos")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearProductoRapido([FromBody] ProductoRapidoRequest data, CancellationToken ct)
    {
        var context = await pos.ContextoAsync(ActorUid(), ct);
        if (context is null || string.IsNullOrEmpty(context.AperturaId)) return Conflict(new { ok = false, message = "Abre tu turno antes de agregar un producto rápido." });
        try
        {
            var result = await productos.CrearRapidoAsync(new ProductoRapidoDatos(data.Nombre ?? "", data.PrecioVenta,
                data.Cantidad, context.SucursalId, context.AperturaId), ActorUid(), User.Identity?.Name ?? "",
                User.FindFirstValue(ClaimTypes.Role) ?? "", ct);
            return StatusCode(201, new { ok = true, data = result });
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(403, new { ok = false, message = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { ok = false, message = ex.Message }); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Conflict(new { ok = false, message = "Ese producto ya existe. Búscalo en el catálogo; no se modificó su precio ni su inventario." }); }
    }

    [HttpPost("ventas")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Registrar([FromBody] NuevaPosVenta data,CancellationToken ct)
    {
        try
        {
            if ((data.Nit?.Trim().Length ?? 0) > 32)
                return BadRequest(new { ok=false, message="El NIT admite hasta 32 caracteres." });
            data=data with { Nit=string.IsNullOrWhiteSpace(data.Nit) ? "CF" : data.Nit.Trim().ToUpperInvariant() };
            var branch = User.FindFirst("sucursal_id")?.Value;
            var queueBranch = User.IsInRole("superadmin")
                ? await db.AperturasCaja.AsNoTracking().Where(x => x.UsuarioUid == ActorUid() && x.Estado == "Abierto")
                    .Select(x => x.SucursalId).FirstOrDefaultAsync(ct)
                : branch;
            if (string.IsNullOrWhiteSpace(queueBranch))
                return BadRequest(new { ok = false, message = "Abre tu caja antes de registrar ventas." });

            PosVentaResultado result;
            using (var lease = await colaEscrituras.EsperarVentaAsync(queueBranch, ct))
            {
                if (!lease.IsAcquired)
                {
                    Response.Headers.RetryAfter = "1";
                    return StatusCode(429, new { ok = false, code = "REINTENTAR_VENTA", message = "Hay ventas en espera. Intenta cobrar de nuevo en un momento." });
                }
                result = await pos.RegistrarVentaAsync(data, ActorUid(), User.Identity?.Name ?? "",
                    User.FindFirstValue(ClaimTypes.Role) ?? "", branch, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
            }
            var saleBranch=await db.PosVentas.AsNoTracking().Where(x=>x.Id==result.Id).Select(x=>x.SucursalId).FirstAsync(ct);
            var datosFel=result.TipoComprobante=="FEL"
                ? await db.InfileConfiguraciones.AsNoTracking().Where(x=>x.SucursalId==saleBranch)
                    .Select(x=>new { x.Nit,x.RazonSocial,x.NombreComercial,x.Direccion,x.Establecimiento,x.Regimen }).FirstOrDefaultAsync(ct)
                : null;
            object? comandaImpresion=null;
            IReadOnlyList<ImpresionTicketComanda> comandasSimulacion=[];
            if(!result.Repetida)
            {
                try
                {
                    var despacho = await despacharImpresion.ImprimirDeVentaAsync(result.Id, saleBranch, soloSiAutoDesdePos: true, ct);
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
                    comandaImpresion = new { impresa = false, usarNavegador = false, impresora = "", mensaje = $"Venta registrada, pero falló la impresión de comanda: {ex.Message}" };
                }

                if (hostEnv.IsDevelopment())
                {
                    try
                    {
                        comandasSimulacion = await cocinaConfig.ObtenerComandasParaImpresionAsync(
                            result.Id, porVentaId: true, porEnvioMesaId: false, saleBranch, ct);
                    }
                    catch { }
                }
            }
            // La venta y sus comandas ya quedaron confirmadas en la misma transacción.
            // Devolver las comandas persistidas permite una reimpresión manual segura si
            // se perdió la respuesta o falló la impresora. Nunca se vuelven a despachar
            // automáticamente durante un reintento de la misma operación.
            IReadOnlyList<ImpresionTicketComanda> comandasReimpresion=[];
            try
            {
                comandasReimpresion=await cocinaConfig.ObtenerComandasParaImpresionAsync(
                    result.Id, porVentaId:true, porEnvioMesaId:false, saleBranch, ct);
            }
            catch { /* Una consulta de impresión posterior no debe invalidar una venta confirmada. */ }
            return StatusCode(result.Repetida?200:201,new{ok=true,data=result,datosFel,comandaImpresion,comandasSimulacion,comandasReimpresion});
        }
        catch(PosConfirmacionRequeridaException ex)
        {return Conflict(new{ok=false,code="CONFIRMACION_FISICA_REQUERIDA",message=ex.Message,faltantes=ex.Faltantes});}
        catch(UnauthorizedAccessException ex)
        {return StatusCode(403,new{ok=false,code="AUTORIZACION_RECHAZADA",message=ex.Message});}
        catch(Exception ex) when (ex.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected })
        {return Conflict(new{ok=false,code="REINTENTAR_VENTA",message="La venta coincidió con otra operación. Revisa el pedido e inténtalo de nuevo."});}
        catch(InvalidOperationException ex)
        {return BadRequest(new{ok=false,message=ex.Message});}
    }

    [HttpPost("ventas/{id}/imprimir"),ValidateAntiForgeryToken]
    public async Task<IActionResult> ImprimirVenta(string id,[FromBody] ImprimirVentaRequest? input,CancellationToken ct)
    {
        var branchScope=User.IsInRole("superadmin")?null:User.FindFirst("sucursal_id")?.Value;
        if(!User.IsInRole("superadmin")&&string.IsNullOrWhiteSpace(branchScope))return Forbid();
        var venta=await cocinaConfig.ObtenerVentaParaImpresionAsync(id,branchScope,ct);
        if(venta is null)return NotFound(new{ok=false,message="No se encontró la venta."});
        var saleBranch=await db.PosVentas.AsNoTracking().Where(x=>x.Id==id && x.Estado=="Completada").Select(x=>x.SucursalId).FirstOrDefaultAsync(ct);
        if (saleBranch is null) return Conflict(new { ok=false, message="Solo se imprimen ventas completadas." });
        var cfg=await cocinaConfig.ObtenerAsync(saleBranch,ct);
        var printer=string.IsNullOrWhiteSpace(input?.Impresora)?cfg.ImpresoraVentas:input.Impresora.Trim();
        var mode=string.IsNullOrWhiteSpace(input?.Modo)?cfg.ImpresoraVentasModo:input.Modo.Trim();
        using var printCts=CancellationTokenSource.CreateLinkedTokenSource(ct);
        printCts.CancelAfter(TimeSpan.FromSeconds(12));
        ImpresionResultado result;
        try
        {
            result=await printerService.ImprimirVentaAsync(venta,printer,mode,printCts.Token);
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested)
        {
            return Conflict(new{ok=false,usarNavegador=false,message="La impresora tardó demasiado en responder. Verifica la conexión e inténtalo nuevamente."});
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            return Conflict(new{ok=false,usarNavegador=false,message=$"Error al comunicarse con la impresora: {ex.Message}"});
        }
        if(!result.Ok)return Conflict(new{ok=false,usarNavegador=false,message=result.Mensaje});
        return Ok(new{ok=true,usarNavegador=result.UsarNavegador,message=result.Mensaje});
    }

    public sealed record ImprimirVentaRequest(string? Impresora=null,string? Modo=null);

    [HttpGet("clientes/por-nit")]
    public async Task<IActionResult> ClientePorNit([FromQuery] string nit,CancellationToken ct)
    {
        var normalized=(nit??"").Trim().ToUpperInvariant();
        if (normalized.Length is < 2 or > 32 || normalized=="CF") return Json(new { nombre="" });
        // La sucursal es la de la caja abierta de este usuario, igual que al vender. Sin caja, la respuesta vacía no indica si el NIT existe en otra sucursal.
        var branch=await db.AperturasCaja.AsNoTracking().Where(a=>a.UsuarioUid==ActorUid()&&a.Estado=="Abierto").OrderByDescending(a=>a.InicioAt).Select(a=>a.SucursalId).FirstOrDefaultAsync(ct);
        if(string.IsNullOrEmpty(branch)||(!User.IsInRole("superadmin")&&branch!=User.FindFirst("sucursal_id")?.Value))return Json(new { nombre="" });
        var nombre=await pos.NombrePorNitAsync(branch,normalized,ct);
        return Json(new { nombre=nombre??"" });
    }

    [HttpGet("caja/resumen"),Authorize(Roles="admin,superadmin")]
    public async Task<IActionResult> Resumen(CancellationToken ct)=>await Operacion(async()=>{
        var opening=await caja.AperturaActivaAsync(ActorUid(),ct)??throw new InvalidOperationException("No tienes una caja abierta.");
        var r=await operaciones.ResumenAsync(opening.Id,ActorUid(),ct);
        return new { r.AperturaId,r.EfectivoInicial,r.VentasEfectivo,r.OtrosPagos,r.Entradas,r.Salidas,r.GastosEfectivo,r.Compras,r.EfectivoEsperado };
    });

    [HttpGet("caja/apertura/{id}/denominaciones"),Authorize(Roles="viewer,superadmin")]
    public async Task<IActionResult> DenominacionesApertura(string id,CancellationToken ct)=>await Operacion(async()=>{
        var opening=await caja.AperturaActivaAsync(ActorUid(),ct);
        if(opening is null||opening.Id!=id)throw new UnauthorizedAccessException("No tienes acceso al arqueo de esta caja.");
        var entity=await db.AperturasCaja.AsNoTracking().Where(x=>x.Id==id&&x.UsuarioUid==ActorUid()).Select(x=>x.ArqueoAperturaJson).SingleOrDefaultAsync(ct);
        if(string.IsNullOrWhiteSpace(entity))throw new InvalidOperationException("No se encontró el arqueo de apertura.");
        var denominations=JsonSerializer.Deserialize<List<DenominacionEfectivo>>(entity,new JsonSerializerOptions(JsonSerializerDefaults.Web))??[];
        return (object)(denominations.Count>0?denominations:await caja.DenominacionesAsync(ct));
    });

    [HttpPost("caja/abrir"),Authorize(Roles="viewer,superadmin"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Abrir([FromBody] PosAbrirRequest input,CancellationToken ct)=>await Operacion(async()=>{
        if(!ModelState.IsValid)throw new InvalidOperationException("Revisa los datos de apertura.");
        var branch=User.FindFirst("sucursal_id")?.Value??throw new UnauthorizedAccessException();
        // A repeated click cannot create another shift; reuse only this cashier's opening.
        var current=await caja.AperturaActivaAsync(ActorUid(),ct);
        if(current is null)await caja.AbrirAsync(new(DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6)),branch,input.TurnoId,input.EfectivoInicial,input.CajaId,input.Denominaciones,input.ConfirmoArqueo),ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);
        return (object)(await pos.ContextoAsync(ActorUid(),ct))!;
    });

    [HttpPost("caja/cerrar"),Authorize(Roles="viewer,superadmin"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Cerrar([FromBody] PosCerrarRequest input,CancellationToken ct)=>await Operacion(async()=>{
        if(!ModelState.IsValid)throw new InvalidOperationException("Revisa el efectivo contado y el fondo del siguiente turno.");
        var opening=await caja.AperturaActivaAsync(ActorUid(),ct)??throw new InvalidOperationException("El turno ya está cerrado.");
        if(opening.Id!=input.AperturaId)throw new InvalidOperationException("El turno cambió. Reabre el resumen antes de confirmar.");
        if(!input.ConfirmoArqueo)throw new InvalidOperationException("Confirma que contaste físicamente los billetes y monedas.");
        var contado=ControlOperativo.Domain.Entities.ArqueoEfectivo.Total(input.Denominaciones);
        if(contado!=input.EfectivoContado)throw new InvalidOperationException("El total no coincide con el desglose del arqueo.");
        var closure=await caja.CerrarAsync(new(opening.Id,input.DejaEnCaja,input.TotalFel,input.ConfirmoCompras,input.ConfirmoGastos,contado,input.Denominaciones),ActorUid(),User.Identity?.Name??"","",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);
        var cuadro=closure.DiferenciaCaja is decimal diff && Math.Abs(diff)<0.005m;
        return new
        {
            id=closure.Id,
            estado=closure.Estado,
            reporte=new {
                fecha=closure.Fecha.ToString("dd/MM/yyyy"),sucursal=closure.SucursalNombre,cajero=closure.Username,turno=closure.TurnoNombre,
                ventasEfectivo=closure.EfectivoVentas,ventasTarjeta=closure.TarjetaVentas,ventasPedidosYa=closure.PedidosYaVentas,
                ventasTotales=closure.EfectivoVentas+closure.TarjetaVentas+closure.PedidosYaVentas,
                efectivoInicial=opening.EfectivoInicial,efectivoEsperado=closure.EfectivoEsperado,efectivoContado=contado,
                diferencia=closure.DiferenciaCaja,fondoSiguiente=input.DejaEnCaja,efectivoLiquidar=closure.EfectivoLiquidar,totalFel=input.TotalFel,
                denominaciones=input.Denominaciones
            },
            cuadro,
            mensaje=cuadro
                ? "Tu caja cuadró correctamente."
                : "Tu caja no cuadró. El cierre quedó registrado para revisión administrativa."
        };
    });

    [HttpPost("caja/entrada"),Authorize(Roles="viewer,superadmin"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Entrada([FromBody] NuevaEntradaCaja input,CancellationToken ct)
    {
        if(input is null||!ModelState.IsValid)return BadRequest(new{ok=false,message="Revisa la entrada de caja."});
        var opening=await caja.AperturaActivaAsync(ActorUid(),ct);
        if(opening is null)return BadRequest(new{ok=false,message="Abre la caja antes de registrar una entrada."});
        PosAutorizacionResultado autorizacion;
        try{autorizacion=await pos.AutorizarExcepcionAsync(input.Autorizacion,opening.SucursalId,ActorUid(),ct,"caja:crear");}
        catch(UnauthorizedAccessException ex){return StatusCode(403,new{ok=false,code="AUTORIZACION_RECHAZADA",message=ex.Message});}
        catch(InvalidOperationException ex){return BadRequest(new{ok=false,message=ex.Message});}
        return await Operacion(async()=>{
            await operaciones.EntradaAsync(opening.Id,input with{Autorizacion=null},ActorUid(),User.Identity?.Name??"",Role(),autorizacion.Uid,autorizacion.Motivo,ct);
            return new{registrada=true};
        });
    }

    private async Task<IActionResult> Operacion(Func<Task<object>> action)
    {
        try{return Json(new{ok=true,data=await action()});}
        catch(UnauthorizedAccessException){return StatusCode(403,new{ok=false,message="No tienes permiso para esta operación."});}
        catch(InvalidOperationException ex){return BadRequest(new{ok=false,message=ex.Message});}
        catch(PostgresException ex) when(ex.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
        {return Conflict(new{ok=false,message="Otra operación actualizó la caja. Actualiza el estado antes de reintentar."});}
        catch(DbUpdateException ex) when(ex.InnerException is PostgresException {SqlState:PostgresErrorCodes.UniqueViolation})
        {return Conflict(new{ok=false,message="La operación ya fue registrada. Actualiza el estado."});}
    }

    private string ActorUid()=>User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private string Role()=>User.IsInRole("superadmin")?"superadmin":"viewer";
}

public sealed record ProductoRapidoRequest(string? Nombre, decimal PrecioVenta, int Cantidad);

public sealed record PosAbrirRequest(string TurnoId,string CajaId,decimal EfectivoInicial,List<DenominacionEfectivo> Denominaciones,bool ConfirmoArqueo);
public sealed record PosCerrarRequest(string AperturaId,decimal EfectivoContado,decimal DejaEnCaja,decimal TotalFel,bool ConfirmoCompras,bool ConfirmoGastos,IReadOnlyList<ControlOperativo.Domain.Entities.DenominacionEfectivo>? Denominaciones=null,bool ConfirmoArqueo=false);
