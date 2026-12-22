using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles="superadmin,admin,encargado")]
[Route("finanzas/cuentas-por-pagar")]
public sealed class CuentasPorPagarController(GestionarCuentasPorPagar cuentas,GestionarProductos productos,GestionarProveedores proveedores,
    GestionarLiquidaciones liquidaciones):Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? sucursalId,bool pagadas=false,CancellationToken ct=default)
    {
        var isSuper=User.IsInRole("superadmin");var branches=await productos.SucursalesAsync(ct);
        var branch=isSuper?(string.IsNullOrWhiteSpace(sucursalId)?"all":sucursalId):User.FindFirst("sucursal_id")?.Value;
        if(string.IsNullOrWhiteSpace(branch))return Forbid();
        if(isSuper&&branch!="all"&&branches.All(x=>x.Id!=branch))return NotFound();
        return View(new CuentasPorPagarIndexViewModel{Cuentas=await cuentas.ListarAsync(branch,pagadas,ct),Sucursales=branches,SucursalId=branch,IncluirPagadas=pagadas,EsSuperadmin=isSuper});
    }

    [HttpGet("nueva")]
    public async Task<IActionResult> Nueva(string? sucursalId,CancellationToken ct)
    {
        var model=await Form(sucursalId,ct);return View(model);
    }

    [HttpPost("nueva")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Nueva(NuevaCuentaProveedorViewModel model,CancellationToken ct)
    {
        var isSuper=User.IsInRole("superadmin");var branch=isSuper?model.SucursalId:User.FindFirst("sucursal_id")?.Value;
        var branches=await productos.SucursalesAsync(ct);
        if(branch is null||!branches.Any(x=>x.Id==branch))ModelState.AddModelError(nameof(model.SucursalId),"Selecciona una sucursal activa.");
        if(!new[]{"credito_proveedor","factura_proveedor","compra_credito","otro"}.Contains(model.Tipo))ModelState.AddModelError(nameof(model.Tipo),"Tipo de cuenta inválido.");
        if(model.Total<=0||decimal.Round(model.Total,2)!=model.Total)ModelState.AddModelError(nameof(model.Total),"El total debe ser positivo y tener hasta dos decimales.");
        if(model.Vencimiento is not null&&model.Vencimiento<model.Fecha)ModelState.AddModelError(nameof(model.Vencimiento),"El vencimiento no puede ser anterior a la fecha de compra.");
        if(!ModelState.IsValid)return View(await Form(branch,ct,model));
        try
        {
            await cuentas.CrearAsync(new NuevaCuentaProveedor(branch!,model.ProveedorId,model.Tipo,(model.Referencia??"").Trim(),model.Fecha,model.Vencimiento,model.Total),ActorUid(),User.Identity?.Name??"",Role(),Branch(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);
            TempData["Success"]="Factura a crédito registrada.";return RedirectToAction(nameof(Index),new{sucursalId=branch});
        }
        catch(InvalidOperationException e){ModelState.AddModelError(string.Empty,e.Message);return View(await Form(branch,ct,model));}
    }

    [HttpPost("{id}/pagar")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> Pagar(string id,decimal monto,string? sucursalId,string? cuentaBancariaId,string? proveedorId,IFormFile? comprobante,CancellationToken ct)
    {
        var branch=ResolveBranch(sucursalId);if(branch is null)return Forbid();
        if(monto<=0||decimal.Round(monto,2)!=monto){TempData["Error"]="El pago debe ser positivo y tener hasta dos decimales.";return ProviderReturn(proveedorId,branch);}
        try
        {
            var fileUrl="";
            if(comprobante is { Length: > 0 })
            {
                if(comprobante.Length>10*1024*1024)throw new InvalidOperationException("El comprobante supera 10 MB.");
                await using var stream=new MemoryStream();await comprobante.CopyToAsync(stream,ct);
                fileUrl=await liquidaciones.GuardarComprobanteAsync(comprobante.FileName,comprobante.ContentType,stream.ToArray(),ct,sucursalId:branch);
            }
            var actualProvider=await cuentas.PagarAsync(id,branch,monto,cuentaBancariaId,fileUrl,ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);
            if(actualProvider is null)return NotFound();
            proveedorId=actualProvider;
            TempData["Success"]="Abono registrado y aplicado a la cuenta.";
        }
        catch(InvalidOperationException e){TempData["Error"]=e.Message;}
        return ProviderReturn(proveedorId,branch);
    }

    [HttpPost("{id}/vencimiento")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CambiarVencimiento(string id,DateOnly vencimiento,string? sucursalId,string? proveedorId,CancellationToken ct)
    {
        var branch=ResolveBranch(sucursalId);if(branch is null)return Forbid();
        try
        {
            if(!await cuentas.CambiarVencimientoAsync(id,branch,vencimiento,ActorUid(),User.Identity?.Name??"",Role(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct))return NotFound();
            TempData["Success"]="Vencimiento actualizado.";
        }
        catch(InvalidOperationException e){TempData["Error"]=e.Message;}
        return ProviderReturn(proveedorId,branch);
    }

    private async Task<NuevaCuentaProveedorViewModel> Form(string? branch,CancellationToken ct,NuevaCuentaProveedorViewModel? model=null)
    {
        model??=new NuevaCuentaProveedorViewModel();model.EsSuperadmin=User.IsInRole("superadmin");model.Sucursales=await productos.SucursalesAsync(ct);
        model.Proveedores=(await proveedores.ListarAsync("all",ct)).Where(p=>p.Activo).Select(p=>(p.Id,p.Nombre,p.DiasCredito)).ToArray();
        if(model.EsSuperadmin)model.SucursalId=branch is null or "all" ? "" : branch;else model.SucursalId=User.FindFirst("sucursal_id")?.Value??"";
        return model;
    }
    private string? ResolveBranch(string? branch)=>User.IsInRole("superadmin")?(string.IsNullOrWhiteSpace(branch)?"all":branch):User.FindFirst("sucursal_id")?.Value;
    private string ActorUid()=>User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private string Role()=>User.FindFirstValue(ClaimTypes.Role)??"";
    private string? Branch()=>User.FindFirst("sucursal_id")?.Value;
    private IActionResult ProviderReturn(string? id,string? sucursalId) => string.IsNullOrWhiteSpace(id)
        ? RedirectToAction(nameof(Index),new{sucursalId}) : Redirect($"/proveedores/{Uri.EscapeDataString(id)}?sucursalId={Uri.EscapeDataString(sucursalId??"all")}");
}
