using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Web.Models;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles="superadmin,admin,encargado")]
[Route("compras")]
public sealed class ComprasController(GestionarCompras compras,GestionarProductos productos,GestionarProveedores proveedores,GestionarLiquidaciones liquidaciones):Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? sucursalId,string? buscar,string? tipoMovimiento,DateOnly? desde,DateOnly? hasta,CancellationToken ct)
    {
        var isSuper=User.IsInRole("superadmin");var branches=await productos.SucursalesAsync(ct);
        var branch=isSuper?(string.IsNullOrWhiteSpace(sucursalId)?"all":sucursalId):User.FindFirst("sucursal_id")?.Value;
        if(string.IsNullOrWhiteSpace(branch))return Forbid();
        if(isSuper&&branch!="all"&&branches.All(x=>x.Id!=branch))return NotFound();
        var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTime.UtcNow,TimeZoneInfo.FindSystemTimeZoneById("Central America Standard Time")));
        var start=desde??new DateOnly(today.Year,today.Month,1);var end=hasta??today;
        if(start>end)(start,end)=(end,start);
        var term=(buscar??"").Trim();
        var kind=tipoMovimiento is "compra" or "gasto" ? tipoMovimiento : "todos";
        var summary=await compras.ResumenComprasGastosAsync(branch,start,end,term,kind,ct);
        var branchNames=branches.ToDictionary(x=>x.Id,x=>x.Nombre,StringComparer.Ordinal);
        var movements=summary.Movimientos.Select(x=>new MovimientoComprasGastosViewModel(x.Fecha,
                branchNames.GetValueOrDefault(x.SucursalId,x.SucursalId),"compra",x.Proveedor,
                string.Join(" · ",new[]{string.IsNullOrWhiteSpace(x.Documento)?"Sin documento":$"Doc. {x.Documento}",$"{x.Lineas} productos"}),
                string.Join(" · ",new[]{x.Tipo,x.FormaPago}.Where(v=>!string.IsNullOrWhiteSpace(v))),x.Total,
                DateTime.SpecifyKind(x.Fecha.ToDateTime(TimeOnly.MinValue),DateTimeKind.Utc),x.ArchivoUrl,
                x.Id,x.Estado,x.AnuladaAt,x.AnuladaPor,x.AnuladaMotivo,x.Editable,x.Anulable))
            .Concat(summary.GastosRecientes.Select(x=>new MovimientoComprasGastosViewModel(x.Fecha,
                branchNames.GetValueOrDefault(x.SucursalId,x.SucursalId),"gasto",
                string.IsNullOrWhiteSpace(x.Beneficiario)?x.Tipo:x.Beneficiario,
                string.Join(" · ",new[]{x.Tipo,x.Descripcion}.Where(v=>!string.IsNullOrWhiteSpace(v))),x.Origen,x.Monto,x.Creado,x.ArchivoUrl)))
            .OrderByDescending(x=>x.Fecha).ThenByDescending(x=>x.Creado).Take(150).ToArray();
        return View(new ComprasIndexViewModel{Movimientos=movements,TotalCompras=summary.Compras,TotalGastos=summary.Gastos,
            ComprasCount=summary.ComprasCount,GastosCount=summary.GastosCount,GastosIncompletos=summary.GastosIncompletos,Buscar=term,TipoMovimiento=kind,
            Desde=start,Hasta=end,Sucursales=branches,SucursalId=branch,EsSuperadmin=isSuper});
    }

    [HttpGet("verificar-duplicado")]
    public async Task<IActionResult> VerificarDuplicado(string? sucursalId, string? proveedorId, string? proveedorNombre, DateOnly fecha, decimal total, CancellationToken ct)
    {
        var isSuper = User.IsInRole("superadmin");
        var branch = isSuper ? sucursalId : Branch();
        if (string.IsNullOrWhiteSpace(branch) || fecha == default || total <= 0m)
            return Json(new { ok = true, duplicados = Array.Empty<object>() });
        var dups = await compras.BuscarPosiblesDuplicadosAsync(branch, proveedorId, proveedorNombre, fecha, total, null, ct);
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
                url = Url.Action(nameof(Ver), "Compras", new { id = d.Id })
            })
        });
    }

    [HttpGet("nueva")]
    public async Task<IActionResult> Nueva(string? sucursalId,string? proveedorId,string? tipo,CancellationToken ct)
    {
        if (!User.PuedeAcceder("compras-gastos", "crear")) return Forbid();
        var model=await Form(sucursalId,ct);
        if(!string.IsNullOrWhiteSpace(proveedorId)&&model.Proveedores.Any(x=>x.Id==proveedorId))model.ProveedorId=proveedorId;
        if(tipo is "Crédito" or "Contado")model.Tipo=tipo;
        return View(model);
    }

    [HttpPost("nueva")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> Nueva(NuevaCompraViewModel model,CancellationToken ct)
    {
        var isSuper=User.IsInRole("superadmin");var branch=isSuper?model.SucursalId:User.FindFirst("sucursal_id")?.Value;
        var branches=await productos.SucursalesAsync(ct);
        if(branch is null||!branches.Any(x=>x.Id==branch))ModelState.AddModelError(nameof(model.SucursalId),"Selecciona una sucursal activa.");
        if(model.Fecha>ControlOperativo.Domain.Entities.FechaOperativa.Hoy)ModelState.AddModelError(nameof(model.Fecha),"La fecha de compra no puede ser futura.");
        if(model.Comprobante is { Length: > 10 * 1024 * 1024 })ModelState.AddModelError(nameof(model.Comprobante),"El comprobante supera 10 MB.");
        if(model.Tipo is not("Contado" or "Crédito"))ModelState.AddModelError(nameof(model.Tipo),"Tipo de compra inválido.");
        if(model.Tipo=="Contado"&&model.FormaPago is not("Efectivo" or "Depósito" or "Tarjeta" or "Transferencia" or "Cheque"))ModelState.AddModelError(nameof(model.FormaPago),"Selecciona la forma de pago.");
        if(model.Items.Count==0)ModelState.AddModelError(string.Empty,"Agrega al menos un producto.");
        foreach(var item in model.Items)
        {
            if(item.Cantidad<=0||decimal.Round(item.Cantidad,3)!=item.Cantidad)ModelState.AddModelError(string.Empty,"Las cantidades deben ser positivas y tener hasta tres decimales.");
            if(item.PrecioUnitario<0||decimal.Round(item.PrecioUnitario,2)!=item.PrecioUnitario)ModelState.AddModelError(string.Empty,"Los precios deben tener hasta dos decimales.");
        }
        if(!ModelState.IsValid)return View(await Form(branch,ct,model));
        var computedTotal=model.Items.Sum(x=>decimal.Round(x.Cantidad*x.PrecioUnitario,2,MidpointRounding.AwayFromZero));
        if(!model.ConfirmarDuplicado&&computedTotal>0m)
        {
            var duplicates=await compras.BuscarPosiblesDuplicadosAsync(branch!,model.ProveedorId,null,model.Fecha,computedTotal,null,ct);
            if(duplicates.Count>0)
            {
                model.PosiblesDuplicados=duplicates;
                return View(await Form(branch,ct,model));
            }
        }
        try
        {
            var attachment="";
            if(model.Comprobante is { Length: > 0 })
            {
                await using var stream=new MemoryStream();await model.Comprobante.CopyToAsync(stream,ct);
                attachment=await liquidaciones.GuardarComprobanteAsync(model.Comprobante.FileName,model.Comprobante.ContentType,stream.ToArray(),ct,sucursalId:branch);
            }
            var data=new NuevaCompraDatos(branch!,model.ProveedorId,(model.Documento??"").Trim(),model.Fecha,model.Tipo,
                model.Tipo=="Contado"?model.FormaPago:null,(model.Observaciones??"").Trim(),model.Items.Select(x=>new CompraLineaDatos(x.ProductoId,x.Cantidad,x.PrecioUnitario,x.CodigoLote,x.FechaVencimiento)).ToArray(),ArchivoUrl:attachment,OperacionId:model.OperacionId);
            await compras.CrearAsync(data,ActorUid(),User.Identity?.Name??"",Role(),Branch(),HttpContext.Connection.RemoteIpAddress?.ToString(),ct);
            TempData["Success"]="Compra registrada; existencias y kardex actualizados.";
            return RedirectToAction(nameof(Index),new{sucursalId=branch});
        }
        catch(InvalidOperationException e){ModelState.AddModelError(string.Empty,e.Message);return View(await Form(branch,ct,model));}
    }

    [HttpPost("{id}/anular"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Anular(string id, string motivo, string? returnUrl, CancellationToken ct)
    {
        try
        {
            await compras.AnularAsync(id, motivo, ActorUid(), User.Identity?.Name ?? "", Role(), Branch(),
                HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
            TempData["Success"] = "Compra anulada correctamente. Se revirtieron los movimientos y se actualizaron saldos y reportes.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        catch (Exception e) when (e is Npgsql.PostgresException { SqlState: "40001" or "40P01" }
            or Microsoft.EntityFrameworkCore.DbUpdateException { InnerException: Npgsql.PostgresException { SqlState: "40001" or "40P01" } })
        { TempData["Error"] = "La compra o sus existencias cambiaron durante la anulación. Intenta nuevamente."; }
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
        return RedirectToAction(nameof(Ver), new { id });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Ver(string id, CancellationToken ct)
    {
        var compra = await compras.DocumentoAsync(id, User.IsInRole("superadmin") ? "all" : Branch() ?? "", ct);
        return compra is null ? NotFound() : View(compra);
    }

    [HttpGet("{id}/editar")]
    public async Task<IActionResult> Editar(string id, CancellationToken ct)
    {
        var compra = await compras.DocumentoAsync(id, User.IsInRole("superadmin") ? "all" : Branch() ?? "", ct);
        if (compra is null) return NotFound();
        if (!compra.Editable) return Conflict("Esta compra se corrige desde su flujo de caja o bodega.");
        return await FormularioEdicion(compra, new NuevaCompraViewModel
        {
            Documento = compra.Documento, Fecha = compra.Fecha, Observaciones = compra.Observaciones,
            Items = compra.Items.Select(x => new CompraLineaFormViewModel
            { ProductoId = x.Datos.ProductoId, Cantidad = x.Datos.Cantidad, PrecioUnitario = x.Datos.PrecioUnitario }).ToList()
        }, ct);
    }

    [HttpPost("{id}/editar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Editar(string id, NuevaCompraViewModel model, CancellationToken ct)
    {
        var compra = await compras.DocumentoAsync(id, User.IsInRole("superadmin") ? "all" : Branch() ?? "", ct);
        if (compra is null) return NotFound();
        if (!compra.Editable) return Conflict("Esta compra se corrige desde su flujo de caja o bodega.");
        ModelState.Remove(nameof(model.SucursalId));
        ModelState.Remove(nameof(model.ProveedorId));
        if (ModelState.IsValid)
        {
            var data = new NuevaCompraDatos(compra.SucursalId, compra.ProveedorId, model.Documento ?? "", model.Fecha,
                compra.Tipo, compra.FormaPago, model.Observaciones ?? "",
                model.Items.Select(x => new CompraLineaDatos(x.ProductoId, x.Cantidad, x.PrecioUnitario)).ToArray());
            try
            {
                await compras.EditarDocumentoAsync(id, data, ActorUid(), User.Identity?.Name ?? "", Role(), Branch(),
                    HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
                TempData["Success"] = "Compra actualizada.";
                return RedirectToAction(nameof(Ver), new { id });
            }
            catch (UnauthorizedAccessException) { return Forbid(); }
            catch (InvalidOperationException e) { ModelState.AddModelError("", e.Message); }
            catch (Exception e) when (e is Npgsql.PostgresException { SqlState: "40001" or "40P01" }
                or Microsoft.EntityFrameworkCore.DbUpdateException { InnerException: Npgsql.PostgresException { SqlState: "40001" or "40P01" } })
            { ModelState.AddModelError("", "La compra, sus pagos o existencias cambiaron durante la edición. Intenta nuevamente."); }
        }
        return await FormularioEdicion(compra, model, ct);
    }

    private async Task<IActionResult> FormularioEdicion(CompraDocumento compra, NuevaCompraViewModel model, CancellationToken ct)
    {
        var catalogo = await productos.ListarComprablesAsync(ct);
        model.Productos = catalogo.Concat(compra.Items.Where(x => catalogo.All(p => p.Id != x.Datos.ProductoId))
            .DistinctBy(x => x.Datos.ProductoId).Select(x => new ProductoCompraOpcion(x.Datos.ProductoId, x.Nombre, "", x.Datos.PrecioUnitario))).ToArray();
        if (model.Items.Count == 0) model.Items = [new()];
        ViewData["CompraOriginal"] = compra;
        return View("Editar", model);
    }

    private async Task<NuevaCompraViewModel> Form(string? branch,CancellationToken ct,NuevaCompraViewModel? model=null)
    {
        model??=new NuevaCompraViewModel();model.EsSuperadmin=User.IsInRole("superadmin");model.Sucursales=await productos.SucursalesAsync(ct);
        model.Proveedores=(await proveedores.ListarAsync("all",ct)).Where(x=>x.Activo).Select(x=>(x.Id,x.Nombre,x.DiasCredito)).ToArray();
        model.Productos=await productos.ListarComprablesAsync(ct);
        if(model.EsSuperadmin)model.SucursalId=branch is null or "all" ? "" : branch;else model.SucursalId=User.FindFirst("sucursal_id")?.Value??"";
        if(string.IsNullOrWhiteSpace(model.OperacionId))model.OperacionId=Guid.NewGuid().ToString("D");
        if(model.Items.Count==0)model.Items=[new()];return model;
    }
    private string ActorUid()=>User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private string Role()=>User.FindFirstValue(ClaimTypes.Role)??"";
    private string? Branch()=>User.FindFirst("sucursal_id")?.Value;
}
