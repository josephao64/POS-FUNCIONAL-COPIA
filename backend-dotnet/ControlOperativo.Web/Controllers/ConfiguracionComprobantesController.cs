using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.DataProtection;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles="admin,superadmin")]
[Route("configuracion-comprobantes")]
public sealed class ConfiguracionComprobantesController(
    ControlOperativoDbContext db,
    IDataProtectionProvider protection,
    IConfiguration configuration,
    ICocinaConfiguracionRepository cocinaConfig,
    ITicketPrinterService printerService):Controller
{
    private static readonly string[] Methods=["General","Efectivo","Tarjeta","PedidosYa"];
    [HttpGet]
    public async Task<IActionResult> Index(string? sucursalId,CancellationToken ct)
    {
        var adminBranch=User.FindFirst("sucursal_id")?.Value;
        var global=User.IsInRole("superadmin");
        var branch=global?sucursalId:adminBranch;
        var branches=await db.Sucursales.AsNoTracking().Where(x=>x.Activa&&(global||x.Id==adminBranch)).OrderBy(x=>x.Nombre).Select(x=>new {x.Id,x.Nombre}).ToListAsync(ct);
        if (global && branch is null or "all")
            return View("SeleccionarSucursal", branches.Select(b => new SucursalOpcion(b.Id, b.Nombre)).ToArray());
        if(branch is null || branches.All(x=>x.Id!=branch))return Forbid();
        ViewBag.Branch=branch;ViewBag.Branches=branches.Select(x=>new SelectListItem(x.Nombre,x.Id,x.Id==branch)).ToArray();
        ViewBag.Methods=Methods;
        ViewBag.PrintConfig=await cocinaConfig.ObtenerAsync(branch,ct);
        ViewBag.Printers=printerService.ListarImpresorasDisponibles();
        ViewBag.SoportaImpresionWindows=printerService.SoportaImpresionDirectaWindows;
        ViewBag.Infile=await db.InfileConfiguraciones.AsNoTracking().FirstOrDefaultAsync(x=>x.SucursalId==branch,ct)??new InfileConfiguracion{SucursalId=branch};
        ViewBag.History=await db.Database.SqlQuery<ComprobanteHistorialItem>($"SELECT v.numero AS \"Numero\", v.created_at AS \"Fecha\", v.forma_pago AS \"FormaPago\", v.total AS \"Total\", c.tipo AS \"Tipo\", c.estado AS \"Estado\", c.regla AS \"Regla\" FROM comprobante_ventas c JOIN pos_ventas v ON v.id=c.venta_id WHERE c.sucursal_id={branch} ORDER BY v.created_at DESC LIMIT 30").ToListAsync(ct);
        return View("~/Views/Comprobantes/Index.cshtml",await db.ComprobanteReglas.AsNoTracking().Where(x=>x.SucursalId==branch).ToListAsync(ct));
    }

    [HttpPost("impresora/guardar")][ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarImpresora(string sucursalId,string? impresoraVentas,string impresoraVentasModo,CancellationToken ct)
    {
        if(!User.IsInRole("superadmin")&&User.FindFirst("sucursal_id")?.Value!=sucursalId)return Forbid();
        if(!await db.Sucursales.AnyAsync(x=>x.Id==sucursalId&&x.Activa,ct))return NotFound();
        if(impresoraVentasModo is not("Navegador" or "Windows" or "EscPosRaw" or "Tcp9100"))
        {
            TempData["Error"]="Selecciona un modo de impresión válido.";
            return RedirectToAction(nameof(Index),new{sucursalId,vista="general"});
        }
        var printer=(impresoraVentas??"").Trim();
        if(impresoraVentasModo!="Navegador"&&string.IsNullOrEmpty(printer))
        {
            TempData["Error"]="Selecciona o escribe una impresora para ventas (o elige modo Navegador).";
            return RedirectToAction(nameof(Index),new{sucursalId,vista="general"});
        }
        await cocinaConfig.GuardarImpresoraVentasAsync(sucursalId,printer,impresoraVentasModo,ct);
        TempData["Success"]="Impresora de ventas guardada.";
        return RedirectToAction(nameof(Index),new{sucursalId,vista="general"});
    }

    [HttpPost("impresora/probar")][ValidateAntiForgeryToken]
    public async Task<IActionResult> ProbarImpresora(string sucursalId,string? impresoraVentas,string impresoraVentasModo,CancellationToken ct)
    {
        if(!User.IsInRole("superadmin")&&User.FindFirst("sucursal_id")?.Value!=sucursalId)return Forbid();
        var branchName=await db.Sucursales.AsNoTracking().Where(x=>x.Id==sucursalId&&x.Activa).Select(x=>x.Nombre).FirstOrDefaultAsync(ct);
        if(branchName is null)return NotFound();
        var result=await printerService.ImprimirPruebaAsync("venta",branchName,impresoraVentas??"",impresoraVentasModo,ct);
        TempData[result.Ok?"Success":"Error"]=result.Mensaje;
        return RedirectToAction(nameof(Index),new{sucursalId,vista="general"});
    }
    [HttpPost("infile/guardar")][ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarInfile(string sucursalId,string nit,string razonSocial,string nombreComercial,string direccion,string establecimiento,string regimen,string usuarioInfile,string? llaveFirma,string? llaveCertificacion,string? credencialesAdicionales,string? urlPruebas,string? urlProduccion,string ambiente,CancellationToken ct)
    {
        if(!User.IsInRole("superadmin")&&User.FindFirst("sucursal_id")?.Value!=sucursalId)return Forbid();
        if(!await db.Sucursales.AnyAsync(x=>x.Id==sucursalId&&x.Activa,ct))return NotFound();
        if(ambiente is not("Pruebas" or "Produccion")||new[]{nit,razonSocial,nombreComercial,direccion,establecimiento,regimen,usuarioInfile}.Any(x=>x is null||x.Length>250))return BadRequest("Revisa los datos del emisor.");
        if(new[]{llaveFirma,llaveCertificacion,credencialesAdicionales}.Any(x=>x?.Length>4000))return BadRequest("Las credenciales superan el límite permitido.");
        foreach(var url in new[]{urlPruebas,urlProduccion}.Where(x=>!string.IsNullOrWhiteSpace(x)))
            if(url!.Length>500||!Uri.TryCreate(url,UriKind.Absolute,out var parsed)||parsed.Scheme!="https")return BadRequest("Las URLs de INFILE deben usar HTTPS.");
        var hasSecrets=!string.IsNullOrEmpty(llaveFirma)||!string.IsNullOrEmpty(llaveCertificacion)||!string.IsNullOrEmpty(credencialesAdicionales);
        if(hasSecrets&&string.IsNullOrWhiteSpace(configuration["DataProtection:KeysPath"]))return BadRequest("Configura un almacén persistente de llaves antes de guardar credenciales.");
        var record=await db.InfileConfiguraciones.FirstOrDefaultAsync(x=>x.SucursalId==sucursalId,ct);
        if(record is null){record=new InfileConfiguracion{SucursalId=sucursalId};db.InfileConfiguraciones.Add(record);}
        record.Nit=nit.Trim();record.RazonSocial=razonSocial.Trim();record.NombreComercial=nombreComercial.Trim();record.Direccion=direccion.Trim();
        record.Establecimiento=establecimiento.Trim();record.Regimen=regimen.Trim();record.UsuarioInfile=usuarioInfile.Trim();
        record.UrlPruebas=(urlPruebas??"").Trim();record.UrlProduccion=(urlProduccion??"").Trim();record.Ambiente=ambiente;
        if(hasSecrets)
        {
            var protector=protection.CreateProtector("ControlOperativo.Infile.Credentials.v1");
            if(!string.IsNullOrEmpty(llaveFirma))record.LlaveFirmaCifrada=protector.Protect(llaveFirma);
            if(!string.IsNullOrEmpty(llaveCertificacion))record.LlaveCertificacionCifrada=protector.Protect(llaveCertificacion);
            if(!string.IsNullOrEmpty(credencialesAdicionales))record.CredencialesAdicionalesCifradas=protector.Protect(credencialesAdicionales);
        }
        record.Activa=false;record.UpdatedAt=DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        TempData["Success"]="Datos de INFILE guardados. La conexión y certificación siguen pendientes del contrato técnico.";
        return RedirectToAction(nameof(Index),new{sucursalId, vista = "infile"});
    }
    [HttpPost("guardar")][ValidateAntiForgeryToken]
    public async Task<IActionResult> Guardar(string sucursalId,string metodo,bool activa,string modalidad,string patron,bool impresionAutomatica,bool reiniciar,string? diasSemana,TimeOnly? horaInicio,TimeOnly? horaFin,int prioridad,CancellationToken ct)
    {
        if(!User.IsInRole("superadmin")&&User.FindFirst("sucursal_id")?.Value!=sucursalId)return Forbid();
        if(!Methods.Contains(metodo)||modalidad is not("Ticket" or "FEL" or "Mixto" or "Manual"))return BadRequest();
        if(string.IsNullOrWhiteSpace(patron)||patron.Length>1000||(diasSemana?.Length??0)>30)return BadRequest("Revisa el patrón y los días configurados.");
        var steps=patron.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        if(steps.Length is <1 or >100||steps.Any(x=>x is not("Ticket" or "FEL")))return BadRequest("El patrón solo admite Ticket y FEL separados por comas (máximo 100 pasos).");
        var days=(diasSemana??"").Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        if(days.Any(x=>!int.TryParse(x,out var n)||n is <1 or >7)||days.Length>7||prioridad is <0 or >1000||horaInicio.HasValue!=horaFin.HasValue)return BadRequest("Revisa los días, el horario y la prioridad.");
        if(!await db.Sucursales.AnyAsync(x=>x.Id==sucursalId&&x.Activa,ct))return NotFound();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var rule=await db.ComprobanteReglas.FromSqlInterpolated($"SELECT * FROM comprobante_reglas WHERE sucursal_id={sucursalId} AND metodo={metodo} FOR UPDATE").FirstOrDefaultAsync(ct);
        if(rule is null){rule=new ComprobanteRegla{SucursalId=sucursalId,Metodo=metodo};db.ComprobanteReglas.Add(rule);}
        rule.Activa=activa;rule.Modalidad=modalidad;rule.Patron=string.Join(',',steps);rule.ImpresionAutomatica=impresionAutomatica;
        rule.DiasSemana=string.Join(',',days.Distinct());rule.HoraInicio=horaInicio;rule.HoraFin=horaFin;rule.Prioridad=prioridad;
        if(reiniciar)rule.Contador=0;
        rule.UpdatedAt=DateTime.UtcNow;
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        TempData["Success"]="Configuración guardada.";
        return RedirectToAction(nameof(Index),new{sucursalId, vista = metodo == "General" ? "general" : "metodos"});
    }
}

public sealed class ComprobanteHistorialItem
{
    public long Numero {get;set;}
    public DateTime Fecha {get;set;}
    public string FormaPago {get;set;}="";
    public decimal Total {get;set;}
    public string Tipo {get;set;}="";
    public string Estado {get;set;}="";
    public string Regla {get;set;}="";
}
