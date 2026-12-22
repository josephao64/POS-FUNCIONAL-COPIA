using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles="superadmin,admin,encargado")]
[Route("gastos")]
public sealed class GastosController(GestionarGastos gastos,GestionarProductos productos,GestionarLiquidaciones liquidaciones):Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? sucursalId,DateOnly? desde,DateOnly? hasta,string? q,CancellationToken ct)
    {
        var isSuper=User.IsInRole("superadmin");var branchList=await productos.SucursalesAsync(ct);
        var branch=isSuper?(string.IsNullOrWhiteSpace(sucursalId)?"all":sucursalId):User.FindFirst("sucursal_id")?.Value;
        if(string.IsNullOrWhiteSpace(branch))return Forbid();
        if(isSuper&&branch!="all"&&branchList.All(x=>x.Id!=branch))return NotFound();
        var today=DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)).DateTime);
        var from=desde??new DateOnly(today.Year,today.Month,1);var to=hasta??today;
        if(from>to){ModelState.AddModelError(string.Empty,"El rango de fechas es inválido.");from=to;}
        var term=(q??"").Trim();
        var rows=await gastos.ListarAsync(branch,from,to,ct);
        var filtered=string.IsNullOrWhiteSpace(term)?rows:rows.Where(x=>$"{x.Tipo} {x.Beneficiario} {x.Descripcion} {x.PagadoPor} {x.FormaPago} {x.Proveedor} {x.Referencia} {x.Usuario}".Contains(term,StringComparison.CurrentCultureIgnoreCase)).ToArray();
        return View(new GastosIndexViewModel{Gastos=filtered,Sucursales=branchList,SucursalId=branch,Desde=from,Hasta=to,Buscar=term,EsSuperadmin=isSuper});
    }

    [HttpGet("nuevo")]
    public async Task<IActionResult> Nuevo(string? sucursalId,CancellationToken ct)
    {
        if (!User.PuedeAcceder("compras-gastos", "crear")) return Forbid();
        return View(await Form(sucursalId,ct));
    }

    [HttpPost("nuevo")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> Nuevo(NuevoGastoViewModel model,CancellationToken ct)
    {
        var isSuper=User.IsInRole("superadmin");var branch=isSuper?model.SucursalId:User.FindFirst("sucursal_id")?.Value;
        var branches=await productos.SucursalesAsync(ct);
        if(branch is null||!branches.Any(x=>x.Id==branch))ModelState.AddModelError(nameof(model.SucursalId),"Selecciona una sucursal activa.");
        if(model.Fecha>ControlOperativo.Domain.Entities.FechaOperativa.Hoy)ModelState.AddModelError(nameof(model.Fecha),"La fecha del gasto no puede ser futura.");
        if(model.Comprobante is { Length: > 10 * 1024 * 1024 })ModelState.AddModelError(nameof(model.Comprobante),"El comprobante supera 10 MB.");
        if(decimal.Round(model.Monto,2)!=model.Monto)ModelState.AddModelError(nameof(model.Monto),"El monto admite hasta dos decimales.");
        var types=await gastos.TiposAsync(ct);var selectedType=types.FirstOrDefault(x=>x.Id==model.TipoId);
        if(selectedType is null)ModelState.AddModelError(nameof(model.TipoId),"Selecciona un tipo de gasto activo.");
        if(model.PagadoPor=="Sucursal"&&model.FormaPago!="Efectivo")ModelState.AddModelError(nameof(model.FormaPago),"Los pagos de sucursal salen de caja en efectivo.");
        if(model.PagadoPor=="Cuenta bancaria del negocio"&&model.FormaPago is not("Transferencia" or "Cheque"))ModelState.AddModelError(nameof(model.FormaPago),"El pago bancario debe ser transferencia o cheque.");
        if(!ModelState.IsValid)return View(await Form(branch,ct,model));
        try
        {
            var attachment="";
            if(model.Comprobante is { Length: > 0 })
            {
                await using var stream=new MemoryStream();await model.Comprobante.CopyToAsync(stream,ct);
                attachment=await liquidaciones.GuardarComprobanteAsync(model.Comprobante.FileName,model.Comprobante.ContentType,stream.ToArray(),ct,sucursalId:branch);
            }
            await gastos.CrearAsync(new NuevoGastoAdministrativo(model.Fecha,branch!,selectedType!.Nombre,model.Beneficiario.Trim(),(model.Descripcion??"").Trim(),model.Monto,
                model.FormaPago,model.PagadoPor,(model.Referencia??"").Trim(),(model.Observacion??"").Trim(),model.CuentaPorPagarId,model.CuentaBancariaId,attachment),
                ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);
            TempData["Success"]="Gasto guardado correctamente y aplicado a su origen de pago.";
            var desde=new DateOnly(model.Fecha.Year,model.Fecha.Month,1);
            var hasta=desde.AddMonths(1).AddDays(-1);
            return RedirectToAction(nameof(Index),new{sucursalId=branch,desde,hasta});
        }
        catch(InvalidOperationException e){ModelState.AddModelError(string.Empty,e.Message);return View(await Form(branch,ct,model));}
    }

    private async Task<NuevoGastoViewModel> Form(string? branch,CancellationToken ct,NuevoGastoViewModel? model=null)
    {
        model??=new NuevoGastoViewModel();model.EsSuperadmin=User.IsInRole("superadmin");model.Sucursales=await productos.SucursalesAsync(ct);
        model.Tipos=await gastos.TiposAsync(ct);model.Beneficiarios=await gastos.BeneficiariosAsync(ct);
        if(model.EsSuperadmin)model.SucursalId=branch is null or "all" ? "" : branch;else model.SucursalId=User.FindFirst("sucursal_id")?.Value??"";
        model.CuentasBancarias=string.IsNullOrWhiteSpace(model.SucursalId)?[]:await gastos.CuentasBancariasAsync(model.SucursalId,ct);
        model.Deudas=string.IsNullOrWhiteSpace(model.SucursalId)?[]:await gastos.DeudasAsync(model.SucursalId,ct);
        return model;
    }
    private string ActorUid()=>User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private string Role()=>User.FindFirstValue(ClaimTypes.Role)??"";
}
