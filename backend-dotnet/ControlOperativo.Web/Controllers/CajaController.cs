using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles="viewer,admin,superadmin,encargado")]
[Route("caja")]
public sealed class CajaController(ControlOperativoDbContext db,GestionarCaja caja,GestionarProductos productos,GestionarMovimientosTurno movimientos,GestionarGastos gastos,
    GestionarCompras compras,GestionarProveedores proveedores,GestionarLiquidaciones liquidaciones,ListarSucursales listarSucursales):Controller
{
    [HttpGet("")]
    [Authorize(Roles="viewer,admin,superadmin,encargado")]
    public async Task<IActionResult> Index(string? sucursalId,bool posPanel,CancellationToken ct)
    {
        var isSuper=User.IsInRole("superadmin");
        if(User.IsInRole("viewer")&&!posPanel)return Redirect("/pos");
        ViewData["PosPanel"]=posPanel;
        var branches=await productos.SucursalesAsync(ct);
        if(isSuper&&(string.IsNullOrWhiteSpace(sucursalId)||sucursalId=="all"))
        {
            var abiertas=await caja.AbiertasAsync("all",ct);
            var states=new List<CajaEstadoSucursalItem>();
            foreach(var item in branches)
                states.Add(new(item.Id,item.Nombre,abiertas.Where(a=>a.SucursalId==item.Id).ToArray()));
            return View("EstadoSuperadmin",new CajaEstadoSuperadminViewModel{Sucursales=states});
        }
        var branch=isSuper?sucursalId:User.FindFirst("sucursal_id")?.Value;
        if(string.IsNullOrWhiteSpace(branch))return Forbid();
        if(isSuper&&branches.All(x=>x.Id!=branch))return NotFound();
        var current=await caja.EstadoAsync(branch,User.IsInRole("admin")||User.IsInRole("superadmin"),ct,User.IsInRole("viewer")?ActorUid():null);
        var model=new CajaEstadoViewModel{Estado=current,SucursalNombre=branches.FirstOrDefault(s=>s.Id==branch)?.Nombre??branch,
            PuedeAbrir=(User.IsInRole("viewer")||isSuper)&&current.AperturaId is null,EsAdmin=User.IsInRole("admin")||isSuper};
        if(model.EsAdmin)model.AperturasAbiertas=await caja.AbiertasAsync(branch,ct);
        if(User.IsInRole("viewer")&&current.AperturaId is not null)
        {
            model.Movimientos=await movimientos.ListarAsync(current.AperturaId,ActorUid(),ct);
            model.TiposGasto=(await gastos.TiposAsync(ct)).Where(t=>t.Nombre!="Pago a proveedor").ToArray();model.Beneficiarios=await gastos.BeneficiariosAsync(ct);
            model.Proveedores=(await proveedores.ListarAsync("all",ct)).Where(p=>p.Activo).Select(p=>(p.Id,p.Nombre)).ToArray();
        }
        return View(model);
    }

    [HttpGet("abrir")]
    [Authorize(Roles="viewer,superadmin")]
    public async Task<IActionResult> Abrir(string? sucursalId,bool regresarAlPos=false,CancellationToken ct=default)
    {
        var isSuper=User.IsInRole("superadmin");
        var branch=isSuper?sucursalId:User.FindFirst("sucursal_id")?.Value;
        if(!isSuper&&string.IsNullOrWhiteSpace(branch))return Forbid();
        if(await caja.AperturaActivaAsync(ActorUid(),ct) is not null)return isSuper||regresarAlPos?Redirect("/pos"):RedirectToAction(nameof(Index));
        var branches=await productos.SucursalesAsync(ct);
        if (branch == "all") branch = null;
        if(isSuper&&!string.IsNullOrWhiteSpace(branch)&&branches.All(x=>x.Id!=branch))return NotFound();
        var model=await Form(ct,new AbrirCajaViewModel{SucursalId=branch??"",RegresarAlPos=regresarAlPos});
        return View(model);
    }

    [HttpPost("abrir")]
    [Authorize(Roles="viewer,superadmin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Abrir(AbrirCajaViewModel model,CancellationToken ct)
    {
        model.Fecha=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        ModelState.Remove(nameof(model.Fecha));
        if(await caja.AperturaActivaAsync(ActorUid(),ct) is not null)return RedirectToAction("Index","Pos");
        var isSuper=User.IsInRole("superadmin");
        var branch=isSuper?model.SucursalId?.Trim():User.FindFirst("sucursal_id")?.Value;
        if(string.IsNullOrWhiteSpace(branch))return Forbid();
        var branches=await productos.SucursalesAsync(ct);var selected=branches.FirstOrDefault(s=>s.Id==branch);
        if(selected is null)return isSuper?NotFound():Forbid();
        if(decimal.Round(model.EfectivoInicial,2)!=model.EfectivoInicial)ModelState.AddModelError(nameof(model.EfectivoInicial),"El efectivo inicial admite hasta dos decimales.");
        var shifts=await caja.TurnosAsync(ct);if(!shifts.Any(t=>t.Id==model.TurnoId))ModelState.AddModelError(nameof(model.TurnoId),"Selecciona un turno válido.");
        if(!ModelState.IsValid){model=await Form(ct,model);return View(model);}
        try
        {
            List<DenominacionEfectivo> breakdown;
            try{breakdown=JsonSerializer.Deserialize<List<DenominacionEfectivo>>(model.DenominacionesJson,new JsonSerializerOptions(JsonSerializerDefaults.Web))??[];}
            catch(JsonException){ModelState.AddModelError(nameof(model.DenominacionesJson),"El detalle del arqueo no es válido.");model=await Form(ct,model);return View(model);}
            await caja.AbrirAsync(new AbrirCajaSolicitud(model.Fecha,branch,model.TurnoId,model.EfectivoInicial,model.CajaId,breakdown,model.ConfirmoArqueo),ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);
            TempData["Success"]="Caja abierta. Ya puedes registrar movimientos y ventas.";return RedirectToAction("Index","Pos");
        }
        catch(InvalidOperationException ex){ModelState.AddModelError(string.Empty,ex.Message);return View(await Form(ct,model));}
    }

    [HttpGet("turnos")]
    [Authorize(Roles="admin,superadmin,encargado")]
    public async Task<IActionResult> Turnos(string? sucursalId,CancellationToken ct)
    {
        var isSuper=User.IsInRole("superadmin");var branches=await productos.SucursalesAsync(ct);
        var branch=isSuper?(string.IsNullOrWhiteSpace(sucursalId)?"all":sucursalId):User.FindFirst("sucursal_id")?.Value;
        if(string.IsNullOrWhiteSpace(branch))return Forbid();
        if(isSuper&&branch!="all"&&branches.All(x=>x.Id!=branch))return NotFound();
        return View(new TurnosAbiertosViewModel{Aperturas=await caja.AbiertasAsync(branch,ct),Sucursales=branches,SucursalId=branch,EsSuperadmin=isSuper});
    }

    [HttpGet("configuracion-arqueo")]
    [Authorize(Roles="superadmin")]
    public async Task<IActionResult> ConfiguracionArqueo(CancellationToken ct)
    {
        var branches=await productos.SucursalesAsync(ct);
        return View(new ConfiguracionArqueoCajaViewModel{Sucursales=branches,Cajas=await caja.CajasAsync("all",ct),Denominaciones=(await caja.DenominacionesAsync(ct)).ToList(),SucursalId=branches.FirstOrDefault()?.Id??""});
    }

    [HttpGet("configuracion-arqueo/valores")]
    public async Task<IActionResult> DenominacionesCaja(CancellationToken ct)=>Json(await caja.DenominacionesAsync(ct));

    [HttpPost("configuracion-arqueo/denominaciones")]
    [Authorize(Roles="superadmin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarDenominaciones([FromForm(Name="activa")] string[]? selected,CancellationToken ct)
    {
        try
        {
            var denominaciones=ArqueoEfectivo.DenominacionesBase.Where(d=>selected?.Contains($"{d.Tipo}|{d.Valor.ToString(System.Globalization.CultureInfo.InvariantCulture)}")==true).ToArray();
            await caja.GuardarDenominacionesAsync(denominaciones,ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);TempData["Success"]="Denominaciones guardadas para todas las sucursales.";
        }
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(ConfiguracionArqueo));
    }

    [HttpPost("configuracion-arqueo/cajas")]
    [Authorize(Roles="superadmin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearCajaFisica(ConfiguracionArqueoCajaViewModel model,CancellationToken ct)
    {
        try{await caja.CrearCajaAsync(model.SucursalId,model.NombreCaja,model.Terminal,ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);TempData["Success"]="Caja física registrada.";}
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(ConfiguracionArqueo));
    }

    [HttpGet("cierres")]
    [Authorize(Roles="admin,superadmin,encargado")]
    public async Task<IActionResult> Cierres(string? sucursalId,DateOnly? desde,DateOnly? hasta,string estadoCuadre="todos",string? cajero=null,CancellationToken ct=default)
    {
        var today=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        desde??=today.AddDays(-(((int)today.DayOfWeek+6)%7));hasta??=today;
        if(desde>today)ModelState.AddModelError(string.Empty,"La fecha Desde no puede ser posterior a hoy.");
        if(hasta>today)ModelState.AddModelError(string.Empty,"La fecha Hasta no puede ser posterior a hoy.");
        if(desde>hasta)ModelState.AddModelError(string.Empty,"La fecha Desde no puede ser posterior a Hasta.");
        var isSuper=User.IsInRole("superadmin");var branches=await productos.SucursalesAsync(ct);
        var branch=isSuper?(string.IsNullOrWhiteSpace(sucursalId)?"all":sucursalId):User.FindFirst("sucursal_id")?.Value;
        if(string.IsNullOrWhiteSpace(branch))return Forbid();
        if(isSuper&&branch!="all"&&branches.All(x=>x.Id!=branch))return NotFound();
        var all=ModelState.IsValid?await caja.CierresAsync(branch,desde,hasta,ct):[];
        var liquidationRows=ModelState.IsValid?await liquidaciones.EstadosAsync(branch,desde.Value,hasta.Value,ct):[];
        var liquidationMap=liquidationRows.ToDictionary(x=>x.CierreId,x=>x.Estado,StringComparer.Ordinal);
        var filter=estadoCuadre is "revisar" or "diferencia" or "correccion"?estadoCuadre:"todos";
        var rows=all.Where(x=>(string.IsNullOrWhiteSpace(cajero)||x.Username==cajero)
            &&(filter=="todos"||(filter=="correccion"&&x.Estado=="Corrección")||(filter=="revisar"&&x.Estado!="Corrección"&&x.DiferenciaCaja is null)
                ||(filter=="diferencia"&&x.DiferenciaCaja is decimal diff&&Math.Abs(diff)>=0.005m))
        ).ToArray();
        var model=new CierresCajaViewModel{Cierres=rows,Sucursales=branches,SucursalId=branch,EsSuperadmin=isSuper,Hoy=today,Desde=desde,Hasta=hasta,
            EstadoCuadre=filter,Cajero=cajero??"",Cajeros=all.Select(x=>x.Username).Distinct(StringComparer.CurrentCultureIgnoreCase).Order().ToArray(),LiquidacionPorCierre=liquidationMap};
        return View(model);
    }

    [HttpGet("mis-cierres")]
    [Authorize(Roles="viewer,superadmin")]
    public async Task<IActionResult> MisCierres(CancellationToken ct)=>View(await caja.MisCierresAsync(ActorUid(),ct));

    [HttpGet("cierres/{id}")]
    [Authorize(Roles="viewer,admin,superadmin,encargado")]
    public async Task<IActionResult> Cierre(string id, CancellationToken ct, int paginaVentas = 1)
    {
        var detail=await caja.CierreDetalleAsync(id,ct);if(detail is null)return NotFound();
        if(!CanSeeBranch(detail.SucursalId))return Forbid();
        var admin=User.IsInRole("admin")||User.IsInRole("superadmin");
        if(!admin&&detail.CajeroUid!=ActorUid())return Forbid();
        using var system=System.Text.Json.JsonDocument.Parse(detail.CierreJson);var systemData=system.RootElement.ValueKind==System.Text.Json.JsonValueKind.Array&&system.RootElement.GetArrayLength()>0?system.RootElement[0]:default;
        using var report=System.Text.Json.JsonDocument.Parse(detail.ArqueoJson);var reportData=report.RootElement.ValueKind==System.Text.Json.JsonValueKind.Array&&report.RootElement.GetArrayLength()>0?report.RootElement[0]:default;
        var branch = (await listarSucursales.EjecutarAsync(ct)).FirstOrDefault(x => x.Id == detail.SucursalId);
        var services = ReadServices(branch?.ExtrasJson ?? "{}");
        var model=new CierreDetalleViewModel{Detalle=detail,EsAdmin=admin,TienePos=services.Pos,TienePedidosYa=services.PedidosYa,SistemaEfectivo=Decimal(systemData,"efectivo"),SistemaTarjeta=Decimal(systemData,"tarjeta"),SistemaPedidosYa=Decimal(systemData,"pedidosYa"),
            DejaEnCaja=Decimal(reportData,"dejaEnCaja"),TotalFel=Decimal(reportData,"totalFel")};
        if (admin)
        {
            model.Conciliacion = await caja.ConciliarVentasCierreAsync(id, detail.SucursalId, paginaVentas, ct);
            model.Liquidaciones = await liquidaciones.CierreAsync(id, User.IsInRole("superadmin") ? "all" : detail.SucursalId, ct);
        }
        else
        {
            model.Detalle = detail with { CierreJson = "[]", TotalesJson = "{}", Pagos = [], Eventos = [] };
        }
        return View(model);
    }

    [HttpPost("cierres/{id}/liquidaciones")]
    [Authorize(Roles="admin,superadmin,encargado")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegistrarLiquidacion(string id,NuevaLiquidacionViewModel model,CancellationToken ct)
    {
        var detail=await caja.CierreDetalleAsync(id,ct);if(detail is null)return NotFound();if((!CanSeeBranch(detail.SucursalId)||!SucursalTrabajo.PermiteOperacion(HttpContext,detail.SucursalId)))return Forbid();
        if(!ModelState.IsValid || model.OperacionId is null || model.OperacionId == Guid.Empty){TempData["Error"]="Revisa los datos de la liquidación.";return RedirectToAction(nameof(Cierre),new{id});}
        try
        {
            var fechaAt=DateTime.SpecifyKind(model.FechaAt.AddHours(6),DateTimeKind.Utc);
            var input=new LiquidacionNueva(id,model.Tipo,model.Monto??0m,fechaAt,model.Banco??"",model.Referencia??"",model.Recibio??"",model.Beneficiario??"",
                model.TipoPago??"",model.Descripcion??"",model.FormaPago,model.ProveedorId,model.Observacion??"",model.CuentaBancariaId,
                model.Aplicaciones.Where(x=>!string.IsNullOrWhiteSpace(x.CuentaId)&&x.Monto is > 0).Select(x=>new AplicacionFacturaLiquidacion(x.CuentaId,x.Monto!.Value)).ToArray(),
                OperacionId: model.OperacionId);
            var name=User.Identity?.Name??"";var actorJson=System.Text.Json.JsonSerializer.Serialize(new{uid=ActorUid(),username=name});
            await liquidaciones.RegistrarAsync(input,User.IsInRole("superadmin")?"all":detail.SucursalId,ActorUid(),name,Role(),actorJson,$"/caja/cierres/{id}",ct);
            TempData["Success"]="Liquidación registrada y asociada al cierre.";
        }
        catch(UnauthorizedAccessException){return Forbid();}
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(Cierre),new{id});
    }

    [HttpPost("cierres/{id}/instrucciones")]
    [Authorize(Roles="admin,superadmin,encargado")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarInstrucciones(string id,GuardarInstruccionesLiquidacionViewModel model,CancellationToken ct)
    {
        var detail=await caja.CierreDetalleAsync(id,ct);if(detail is null)return NotFound();if((!CanSeeBranch(detail.SucursalId)||!SucursalTrabajo.PermiteOperacion(HttpContext,detail.SucursalId)))return Forbid();
        try
        {
            var name=User.Identity?.Name??"";var actorJson=System.Text.Json.JsonSerializer.Serialize(new{uid=ActorUid(),username=name});
            var lines=model.Instrucciones.Where(x=>!string.IsNullOrWhiteSpace(x.Id)||x.Monto>0||!string.IsNullOrWhiteSpace(x.Destino)||!string.IsNullOrWhiteSpace(x.CuentaBancariaId)||!string.IsNullOrWhiteSpace(x.ProveedorId))
                .Select(x=>new InstruccionLiquidacionGuardar(x.Id,x.Tipo,x.Destino??"",x.Monto,x.Referencia??"",x.Factura??"",x.CuentaBancariaId,x.ProveedorId,x.ProveedorCuentaId,x.CuentaPorPagarId,x.Banco??"",x.Cuenta??"")).ToArray();
            await liquidaciones.GuardarInstruccionesAsync(id,lines,User.IsInRole("superadmin")?"all":detail.SucursalId,ActorUid(),name,Role(),actorJson,$"/caja/cierres/{id}",ct);
            TempData["Success"]="Instrucciones guardadas para el encargado.";
        }
        catch(UnauthorizedAccessException){return Forbid();}
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(Cierre),new{id});
    }

    [HttpPost("cierres/{id}/instrucciones/{instruccionId}/realizar")]
    [Authorize(Roles="admin,superadmin,encargado")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarcarRealizada(string id,string instruccionId,ConfirmarInstruccionViewModel model,CancellationToken ct)
    {
        var detail=await liquidaciones.CierreAsync(id,User.IsInRole("superadmin")?"all":User.FindFirst("sucursal_id")?.Value??"",ct);if(detail is null)return NotFound();
        if(!ModelState.IsValid){TempData["Error"]="Revisa la referencia y observación.";return RedirectToAction(nameof(Cierre),new{id});}
        if(!detail.Instrucciones.Any(x=>x.Id==instruccionId))return NotFound();
        try
        {
            var name=User.Identity?.Name??"";var actorJson=System.Text.Json.JsonSerializer.Serialize(new{uid=ActorUid(),username=name});
            var archivoUrl=model.ArchivoUrl;
            if(model.Comprobante is { Length: > 0 })
            {
                if(model.Comprobante.Length>10*1024*1024){TempData["Error"]="El comprobante supera 10 MB.";return RedirectToAction(nameof(Cierre),new{id});}
                await using var stream=new MemoryStream();await model.Comprobante.CopyToAsync(stream,ct);
                archivoUrl=await liquidaciones.GuardarComprobanteAsync(model.Comprobante.FileName,model.Comprobante.ContentType,stream.ToArray(),ct,sucursalId:detail.Resumen.SucursalId);
            }
            await liquidaciones.RealizarInstruccionAsync(instruccionId,model.Referencia??"",model.Observacion??"",archivoUrl??"",
                User.IsInRole("superadmin")?"all":detail.Resumen.SucursalId,ActorUid(),name,Role(),actorJson,$"/caja/cierres/{id}",ct);
            TempData["Success"]="Instrucción confirmada y registrada como movimiento real.";
        }
        catch(UnauthorizedAccessException){return Forbid();}
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(Cierre),new{id});
    }

    [HttpPost("cierres/{id}/instrucciones/{instruccionId}/no-realizada")]
    [Authorize(Roles="admin,superadmin,encargado")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarcarNoRealizada(string id,string instruccionId,NoRealizadaViewModel model,CancellationToken ct)
    {
        var detail=await liquidaciones.CierreAsync(id,User.IsInRole("superadmin")?"all":User.FindFirst("sucursal_id")?.Value??"",ct);if(detail is null)return NotFound();
        if(!ModelState.IsValid){TempData["Error"]="Indica por qué no se pudo realizar.";return RedirectToAction(nameof(Cierre),new{id});}
        var instruction=detail.Instrucciones.SingleOrDefault(x=>x.Id==instruccionId);
        if(instruction is null)return NotFound();
        try
        {
            await liquidaciones.MarcarNoRealizadaAsync(instruccionId,model.Motivo,User.IsInRole("superadmin")?"all":detail.Resumen.SucursalId,ActorUid(),User.Identity?.Name??"",Role(),$"/caja/cierres/{id}",ct);
            TempData["Success"]="Instrucción marcada como no realizada.";
        }
        catch(UnauthorizedAccessException){return Forbid();}
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(Cierre),new{id});
    }

    [HttpPost("liquidaciones/{id}/anular")]
    [Authorize(Roles="admin,superadmin,encargado")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AnularLiquidacion(string id,AnularLiquidacionViewModel model,string cierreId,CancellationToken ct)
    {
        var scope=User.IsInRole("superadmin")?SucursalTrabajo.Actual(HttpContext):User.FindFirst("sucursal_id")?.Value??"";
        if(scope=="all")return BadRequest("Selecciona la sucursal del cierre antes de anular la liquidación.");
        try
        {
            var name=User.Identity?.Name??"";var actorJson=System.Text.Json.JsonSerializer.Serialize(new{uid=ActorUid(),username=name});
            await liquidaciones.AnularAsync(id,scope,model.Motivo,ActorUid(),name,Role(),actorJson,$"/caja/cierres/{cierreId}",ct);
            TempData["Success"]="Liquidación anulada; los saldos relacionados fueron revertidos.";
        }
        catch(UnauthorizedAccessException){return Forbid();}
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(Cierre),new{id=cierreId});
    }

    [HttpGet("mis-cierres/{id}")]
    [Authorize(Roles="viewer,superadmin")]
    public IActionResult VerMiCierre(string id)=>RedirectToAction(nameof(Cierre),new{id});

    [HttpPost("cierres/{id}/sistema")]
    [Authorize(Roles="admin,superadmin,encargado")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegistrarSistema(string id,RegistrarSistemaCierreViewModel model,CancellationToken ct)
    {
        if(!ModelState.IsValid)return RedirectToAction(nameof(Cierre),new{id});
        var detail=await caja.CierreDetalleAsync(id,ct);if(detail is null)return NotFound();if((!CanSeeBranch(detail.SucursalId)||!SucursalTrabajo.PermiteOperacion(HttpContext,detail.SucursalId)))return Forbid();
        try{await caja.RegistrarSistemaAsync(new RegistrarSistemaCierreSolicitud(id,model.Efectivo,model.Tarjeta,model.PedidosYa,model.Comentario??""),ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);TempData["Success"]="Montos del sistema guardados.";}
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(Cierre),new{id});
    }

    [HttpPost("cierres/{id}/solicitar-correccion")]
    [Authorize(Roles="viewer,superadmin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SolicitarCorreccion(string id,string motivo,CancellationToken ct)
    {
        var detail=await caja.CierreDetalleAsync(id,ct);if(detail is null)return NotFound();if((!CanSeeBranch(detail.SucursalId)||!SucursalTrabajo.PermiteOperacion(HttpContext,detail.SucursalId))||detail.CajeroUid!=ActorUid())return Forbid();
        try{await caja.SolicitarCorreccionAsync(new SolicitarCorreccionCierre(id,motivo??""),ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);TempData["Success"]="Solicitud enviada a administración.";}
        catch(Exception ex) when(ex is InvalidOperationException or UnauthorizedAccessException){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(Cierre),new{id});
    }

    [HttpPost("cierres/{id}/solicitudes/{solicitudId}/{decision}")]
    [Authorize(Roles="admin,superadmin,encargado")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResolverCorreccion(string id,string solicitudId,string decision,ResolverCorreccionViewModel model,CancellationToken ct)
    {
        var detail=await caja.CierreDetalleAsync(id,ct);if(detail is null)return NotFound();if((!CanSeeBranch(detail.SucursalId)||!SucursalTrabajo.PermiteOperacion(HttpContext,detail.SucursalId)))return Forbid();
        if(decision is not("aprobar" or "rechazar"))return BadRequest();
        try{await caja.ResolverCorreccionAsync(new ResolverCorreccionCierre(id,solicitudId,decision=="aprobar",model.Comentario??""),ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);TempData["Success"]=decision=="aprobar"?"Corrección autorizada para el cajero.":"Solicitud rechazada.";}
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(Cierre),new{id});
    }

    [HttpPost("cierres/{id}/corregir")]
    [Authorize(Roles="viewer,superadmin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CorregirCierre(string id,CorregirCierreViewModel model,CancellationToken ct)
    {
        var detail=await caja.CierreDetalleAsync(id,ct);if(detail is null)return NotFound();if((!CanSeeBranch(detail.SucursalId)||!SucursalTrabajo.PermiteOperacion(HttpContext,detail.SucursalId))||detail.CajeroUid!=ActorUid())return Forbid();
        if(!ModelState.IsValid)return RedirectToAction(nameof(Cierre),new{id});
        try{await caja.CorregirCierreAsync(new CorregirDatosCierre(id,model.DejaEnCaja,model.TotalFel),ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);TempData["Success"]="Cuadre corregido y cerrado nuevamente.";}
        catch(Exception ex) when(ex is InvalidOperationException or UnauthorizedAccessException){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(Cierre),new{id});
    }

    [HttpGet("cerrar")]
    [Authorize(Roles="viewer,superadmin")]
    public IActionResult Cerrar() => Redirect("/pos?operation=cerrar");

    [HttpPost("cerrar")]
    [Authorize(Roles="viewer,superadmin")]
    [ValidateAntiForgeryToken]
    public IActionResult CerrarFormulario()
    {
        TempData["Error"] = "Completa el arqueo de billetes y monedas desde el cierre del punto de venta.";
        return Redirect("/pos?operation=cerrar");
    }

    [HttpPost("turnos/{id}/anular")]
    [Authorize(Roles="admin,superadmin,encargado")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Anular(string id,AnularTurnoViewModel model,string? sucursalId,CancellationToken ct)
    {
        var isSuper=User.IsInRole("superadmin");var branch=isSuper?(string.IsNullOrWhiteSpace(sucursalId)?"all":sucursalId):User.FindFirst("sucursal_id")?.Value;
        if(string.IsNullOrWhiteSpace(branch))return Forbid();
        var visible=await caja.AbiertasAsync(branch,ct);if(!visible.Any(a=>a.Id==id))return NotFound();
        if(!ModelState.IsValid){TempData["Error"]="Indica el motivo de la anulación.";return RedirectToAction(nameof(Turnos),new{sucursalId=branch});}
        try{await caja.AnularAsync(id,model.Motivo,ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);TempData["Success"]="Apertura anulada.";}
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(Turnos),new{sucursalId=branch});
    }

    [HttpPost("pagos")]
    [Authorize(Roles="viewer,superadmin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegistrarPago(RegistrarPagoTurnoViewModel model,CancellationToken ct)
    {
        var opening=await caja.AperturaActivaAsync(ActorUid(),ct);if(opening is null)return Conflict("Abre una caja antes de registrar una salida.");
        if(!ModelState.IsValid){TempData["Error"]="Completa categoría, descripción y un monto válido.";return Redirect("/caja?posPanel=true");}
        try
        {
            await movimientos.RegistrarPagoAsync(opening.Id,[new MovimientoTurnoPago(model.Categoria,model.Descripcion,model.Monto,model.Referencia??"")],ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);
            TempData["Success"]="Salida de efectivo registrada.";
        }
        catch(Exception ex) when(ex is InvalidOperationException or UnauthorizedAccessException){TempData["Error"]=ex.Message;}
        return Redirect("/caja?posPanel=true");
    }

    [HttpPost("gastos")]
    [Authorize(Roles="viewer,superadmin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegistrarGasto(RegistrarGastoTurnoViewModel model,CancellationToken ct)
    {
        var opening=await caja.AperturaActivaAsync(ActorUid(),ct);if(opening is null)return Conflict("Abre una caja antes de registrar un gasto.");
        if(!ModelState.IsValid){TempData["Error"]="Completa los campos requeridos del gasto.";return Redirect("/caja?posPanel=true");}
        try
        {
            await movimientos.RegistrarGastoAsync(opening.Id,new MovimientoTurnoGasto(model.TipoId,model.BeneficiarioId,model.Beneficiario??"",model.FormaPago,model.Monto,
                model.Descripcion??"",model.Referencia??"",model.Observacion??"",model.EditId,model.ProveedorId,model.FormaPagoDetalle,model.ArchivoUrl??""),ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);
            await RemoveDraft(opening.Id,ct);
            TempData["Success"]=model.FormaPago==MedioPagoTurno.Credito?"Gasto a crédito registrado como cuenta por pagar al proveedor."
                :MedioPagoTurno.SaleDeCaja(model.FormaPago)?"Gasto registrado: se descontó del efectivo de caja.":"Gasto registrado sin afectar la caja.";
        }
        catch(Exception ex) when(ex is InvalidOperationException or UnauthorizedAccessException){TempData["Error"]=ex.Message;}
        return Redirect("/caja?posPanel=true");
    }

    [HttpGet("compras/verificar-duplicado")]
    [Authorize(Roles="viewer,superadmin")]
    public async Task<IActionResult> VerificarDuplicadoCompra(string? proveedorId, string? proveedorNombre, DateOnly fecha, decimal total, string? editId, CancellationToken ct)
    {
        var opening = await caja.AperturaActivaAsync(ActorUid(), ct);
        if (opening is null || fecha == default || total <= 0m)
            return Json(new { ok = true, duplicados = Array.Empty<object>() });
        var dups = await compras.BuscarPosiblesDuplicadosAsync(opening.SucursalId, proveedorId, proveedorNombre, fecha, total, editId, ct);
        return Json(new
        {
            ok = true,
            duplicados = dups.Select(d => new
            {
                id = d.Id,
                proveedor = d.Proveedor,
                documento = string.IsNullOrWhiteSpace(d.Documento) ? "Sin referencia" : d.Documento,
                fecha = d.Fecha.ToString("dd/MM/yyyy"),
                tipo = string.Join(" · ", new[] { d.Tipo, d.FormaPago }.Where(v => !string.IsNullOrWhiteSpace(v))),
                total = d.Total,
                lineas = d.Lineas,
                hora = d.CreatedAt.HoraGuatemala().ToString("dd/MM/yyyy HH:mm"),
                url = ""
            })
        });
    }

    [HttpGet("compras/nueva")]
    [Authorize(Roles="viewer,superadmin")]
    public async Task<IActionResult> NuevaCompra(bool posPanel,CancellationToken ct)
    {
        if(!posPanel)return Redirect("/pos?operation=compras");
        ViewData["PosPanel"]=true;
        var opening=await caja.AperturaActivaAsync(ActorUid(),ct);if(opening is null)return RedirectToAction(nameof(Abrir));
        return View("Compra",await CompraForm(opening.Id,ct));
    }

    [HttpPost("compras/nueva")]
    [Authorize(Roles="viewer,superadmin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> NuevaCompra(CompraTurnoViewModel model,CancellationToken ct)
    {
        ViewData["PosPanel"]=true;
        var opening=await caja.AperturaActivaAsync(ActorUid(),ct);if(opening is null)return Conflict("Abre una caja antes de registrar una compra.");
        if(model.AperturaId!=opening.Id)return Conflict("La caja activa cambió. Actualiza el formulario antes de continuar.");
        var lines=model.Items.Where(x=>!string.IsNullOrWhiteSpace(x.ProductoId)).ToArray();
        if(lines.Length==0)ModelState.AddModelError(string.Empty,"Agrega al menos un producto.");
        foreach(var line in lines)
        {
            if(line.Cantidad<=0||decimal.Round(line.Cantidad,3)!=line.Cantidad)ModelState.AddModelError(string.Empty,"La cantidad debe ser positiva y tener hasta tres decimales.");
            if(line.PrecioUnitario<0||decimal.Round(line.PrecioUnitario,2)!=line.PrecioUnitario)ModelState.AddModelError(string.Empty,"El precio debe tener hasta dos decimales.");
        }
        // Un solo selector de medio de pago: Crédito genera cuenta por pagar; los demás son contado.
        if(model.FormaPago==MedioPagoTurno.Credito||model.Tipo=="Crédito"){model.Tipo="Crédito";model.FormaPago=MedioPagoTurno.Credito;}
        else model.Tipo="Contado";
        if(model.Tipo=="Contado"&&!MedioPagoTurno.Contado.Contains(model.FormaPago))ModelState.AddModelError(nameof(model.FormaPago),"Selecciona una forma de pago válida.");
        if(model.FormaPago==MedioPagoTurno.Otro&&string.IsNullOrWhiteSpace(model.FormaPagoDetalle))ModelState.AddModelError(nameof(model.FormaPagoDetalle),"Indica cómo se pagó cuando eliges Otro medio de pago.");
        if(model.Tipo=="Crédito"&&string.IsNullOrWhiteSpace(model.ProveedorId))ModelState.AddModelError(string.Empty,"Una compra a crédito requiere un proveedor del catálogo para su cuenta por pagar.");
        if(model.Fecha>DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6)))ModelState.AddModelError(nameof(model.Fecha),"La fecha no puede ser futura.");
        if(!ModelState.IsValid)return View("Compra",await CompraForm(opening.Id,ct,model));
        var computedTotal=lines.Sum(l=>decimal.Round(l.Cantidad*l.PrecioUnitario,2,MidpointRounding.AwayFromZero));
        if(string.IsNullOrWhiteSpace(model.EditId)&&!model.ConfirmarDuplicado&&computedTotal>0m)
        {
            var duplicates=await compras.BuscarPosiblesDuplicadosAsync(opening.SucursalId,model.ProveedorId,model.ProveedorNombre,model.Fecha,computedTotal,null,ct);
            if(duplicates.Count>0)
            {
                model.PosiblesDuplicados=duplicates;
                return View("Compra",await CompraForm(opening.Id,ct,model));
            }
        }
        try
        {
            var data=new NuevaCompraDatos(opening.SucursalId,model.ProveedorId,(model.Documento??"").Trim(),model.Fecha,model.Tipo,model.Tipo=="Contado"?model.FormaPago:null,
                (model.Observaciones??"").Trim(),lines.Select(l=>new CompraLineaDatos(l.ProductoId,l.Cantidad,l.PrecioUnitario)).ToArray(),opening.Id,(model.ProveedorNombre??"").Trim(),model.EditId,
                (model.ArchivoUrl??"").Trim(),model.FormaPagoDetalle,OperacionId:model.OperacionId);
            await compras.CrearAsync(data,ActorUid(),User.Identity?.Name??"",Role(),opening.SucursalId,HttpContext.Connection.RemoteIpAddress?.ToString(),ct);
            await RemoveDraft(opening.Id,ct);
            TempData["Success"]=model.Tipo=="Crédito"?"Compra a crédito registrada: cuenta por pagar creada e inventario actualizado."
                :MedioPagoTurno.SaleDeCaja(model.FormaPago)?"Compra registrada: se descontó del efectivo de caja e inventario actualizado."
                :"Compra registrada sin afectar la caja; inventario y kardex actualizados.";return Redirect("/caja?posPanel=true");
        }
        catch(Exception ex) when(ex is InvalidOperationException or UnauthorizedAccessException){ModelState.AddModelError(string.Empty,ex.Message);return View("Compra",await CompraForm(opening.Id,ct,model));}
    }

    private async Task<AbrirCajaViewModel> Form(CancellationToken ct,AbrirCajaViewModel? model=null)
    {
        model??=new AbrirCajaViewModel();var isSuper=User.IsInRole("superadmin");var branches=await productos.SucursalesAsync(ct);
        var branch=isSuper?model.SucursalId:User.FindFirst("sucursal_id")?.Value??"";

        model.EsSuperadmin=isSuper;model.Sucursales=branches;model.SucursalId=branch;
        model.SucursalNombre=branches.FirstOrDefault(s=>s.Id==branch)?.Nombre??branch;model.Turnos=await caja.TurnosAsync(ct);
        model.Denominaciones=await caja.DenominacionesAsync(ct);model.DenominacionesJson=JsonSerializer.Serialize(model.Denominaciones,new JsonSerializerOptions(JsonSerializerDefaults.Web));
        model.Cajas=string.IsNullOrWhiteSpace(branch)?[]:(await caja.CajasAsync(branch,ct)).Where(x=>x.Disponible).ToArray();
        if(model.Cajas.Count>0&&!model.Cajas.Any(x=>x.Id==model.CajaId))model.CajaId=model.Cajas[0].Id;
        model.FondoAnterior=string.IsNullOrWhiteSpace(branch)?null:await caja.FondoAnteriorAsync(branch,ActorUid(),ct);
        if(model.Turnos.Any()&&!model.Turnos.Any(t=>t.Id==model.TurnoId))model.TurnoId=model.Turnos[0].Id;
        return model;
    }
    private async Task<CompraTurnoViewModel> CompraForm(string aperturaId,CancellationToken ct,CompraTurnoViewModel? model=null)
    {
        model??=new CompraTurnoViewModel();model.AperturaId=aperturaId;
        model.Productos=await productos.ListarComprablesAsync(ct);
        model.Proveedores=(await proveedores.ListarAsync("all",ct)).Where(p=>p.Activo).Select(p=>(p.Id,p.Nombre)).ToArray();
        if(string.IsNullOrWhiteSpace(model.OperacionId))model.OperacionId=Guid.NewGuid().ToString("D");
        if(model.Items.Count==0)model.Items=[new()];return model;
    }
    private async Task RemoveDraft(string openingId,CancellationToken ct)
    {
        var id=Request.Form["DraftId"].ToString();
        if(!string.IsNullOrWhiteSpace(id))await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM borradores_turno WHERE id={id} AND apertura_id={openingId}",ct);
    }
    private string ActorUid()=>User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private string Role()=>User.FindFirstValue(ClaimTypes.Role)??"";
    private bool CanSeeBranch(string branch)=>User.IsInRole("superadmin")||User.FindFirst("sucursal_id")?.Value==branch;
    private static decimal Decimal(System.Text.Json.JsonElement item,string property)=>item.ValueKind==System.Text.Json.JsonValueKind.Object&&item.TryGetProperty(property,out var value)&&value.TryGetDecimal(out var number)?number:0;
    private static (bool Pos,bool PedidosYa) ReadServices(string json)
    {
        try
        {
            using var doc=JsonDocument.Parse(json);
            if(!doc.RootElement.TryGetProperty("servicios",out var services))return(true,true);
            return(services.TryGetProperty("pos",out var pos)?pos.GetBoolean():true,
                services.TryGetProperty("pedidosYa",out var py)?py.GetBoolean():true);
        }
        catch(JsonException){return(true,true);}
    }
}
