using System.Security.Claims;
using System.Text.Json;
using System.Globalization;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles="viewer,superadmin"),Route("caja/documentos")]
public sealed class CajaDocumentosController(ControlOperativoDbContext db,GestionarCaja caja,GestionarMovimientosTurno movimientos):Controller
{
    private string Uid=>User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var a=await caja.AperturaActivaAsync(Uid,ct);if(a is null)return Conflict("El turno está cerrado.");
        ViewData["PosPanel"]=true;
        var rows=(await movimientos.ListarAsync(a.Id,Uid,ct)).Where(x=>x.Clase is "Compra" or "Gasto").Select(x=>new DocumentoTurno(x.Id,x.Clase.ToLowerInvariant(),x.Titulo,x.Detalle,false,x.Monto)).ToList();
        var drafts=await db.Database.SqlQuery<BorradorTurno>($"SELECT id AS \"Id\", tipo AS \"Tipo\", datos AS \"Datos\" FROM borradores_turno WHERE apertura_id={a.Id} ORDER BY actualizado DESC").ToListAsync(ct);
        rows.InsertRange(0,drafts.Select(x=>new DocumentoTurno(x.Id,x.Tipo,"Borrador de "+x.Tipo,"Pendiente de confirmar",true,null)));
        return View("~/Views/Caja/Documentos.cshtml",rows);
    }
    [HttpPost("borrador"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromBody] GuardarBorrador input,CancellationToken ct)
    {
        if(input.Tipo is not("compra" or "gasto")||input.Datos.Count>300)return BadRequest();
        var data=JsonSerializer.Serialize(input.Datos.Where(x=>x.Key!="__RequestVerificationToken").ToDictionary());
        if(data.Length>60000)return BadRequest("El borrador es demasiado grande.");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var a=await db.AperturasCaja.FromSqlInterpolated($"SELECT * FROM aperturas WHERE usuario_uid={Uid} AND estado='Abierto' FOR UPDATE").SingleOrDefaultAsync(ct);
        if(a is null)return Conflict("El turno está cerrado.");
        var id=string.IsNullOrWhiteSpace(input.Id)?Guid.NewGuid().ToString():input.Id;
        var count=await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO borradores_turno(id,apertura_id,tipo,datos) VALUES({id},{a.Id},{input.Tipo},{data}) ON CONFLICT(id) DO UPDATE SET datos=EXCLUDED.datos,actualizado=now() WHERE borradores_turno.apertura_id={a.Id} AND borradores_turno.tipo={input.Tipo}",ct);
        if(count==0)return Forbid();a.UpdatedAt=DateTime.UtcNow;await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Json(new{id});
    }
    [HttpPost("borrador/{id}/eliminar"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string id,CancellationToken ct)
    {
        var a=await caja.AperturaActivaAsync(Uid,ct);if(a is null)return Conflict();
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM borradores_turno WHERE id={id} AND apertura_id={a.Id}",ct);return Ok();
    }
    [HttpGet("borrador/{id}")]
    public async Task<IActionResult> Draft(string id,CancellationToken ct)
    {
        var a=await caja.AperturaActivaAsync(Uid,ct);if(a is null)return Conflict();
        var data=await db.Database.SqlQuery<string>($"SELECT datos AS \"Value\" FROM borradores_turno WHERE id={id} AND apertura_id={a.Id}").SingleOrDefaultAsync(ct);
        return data is null?NotFound():Content(data,"application/json");
    }
    [HttpGet("{tipo}/{id}")]
    public async Task<IActionResult> Read(string tipo,string id,CancellationToken ct)
    {
        var a=await caja.AperturaActivaAsync(Uid,ct);if(a is null)return Conflict();
        var fields=new Dictionary<string,string>{{"EditId",id}};
        if(tipo=="compra")
        {
            var p=await db.Compras.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id&&x.AperturaId==a.Id&&x.CierreId==null,ct);if(p is null)return NotFound();
            fields["ProveedorId"]=p.ProveedorId??"";fields["ProveedorNombre"]=p.ProveedorNombre;fields["Documento"]=p.Documento;fields["Fecha"]=p.Fecha.ToString("yyyy-MM-dd");fields["Tipo"]=p.Tipo;fields["FormaPago"]=p.Tipo=="Crédito"?"Crédito":p.FormaPago??"Efectivo";fields["FormaPagoDetalle"]=p.FormaPagoDetalle;fields["ArchivoUrl"]=p.ArchivoUrl;fields["Observaciones"]=p.Observaciones;
            var items=await db.ItemsCompra.Where(x=>x.CompraId==id).OrderBy(x=>x.Id).ToListAsync(ct);
            for(int i=0;i<items.Count;i++){fields[$"Items[{i}].ProductoId"]=items[i].ProductoId??"";fields[$"Items[{i}].Cantidad"]=items[i].Cantidad.ToString(CultureInfo.InvariantCulture);fields[$"Items[{i}].PrecioUnitario"]=items[i].PrecioUnitario.ToString(CultureInfo.InvariantCulture);}
        }
        else if(tipo=="gasto")
        {
            var g=await db.GastosTurno.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id&&x.AperturaId==a.Id,ct);if(g is null)return NotFound();
            using var json=JsonDocument.Parse(g.GastoJson);
            foreach(var key in new[]{"tipoId","beneficiarioId","beneficiario","formaPago","formaPagoDetalle","proveedorId","descripcion","referencia","observacion","cantidad","fileUrl"})
                if(json.RootElement.TryGetProperty(key,out var value)&&value.ValueKind!=JsonValueKind.Null)
                    fields[key switch{"cantidad"=>"Monto","fileUrl"=>"ArchivoUrl",_=>char.ToUpperInvariant(key[0])+key[1..]}]=value.ToString();
        }
        else return NotFound();
        return Json(fields);
    }
}
public sealed record DocumentoTurno(string Id,string Tipo,string Titulo,string Detalle,bool Borrador,decimal? Monto);
public sealed class BorradorTurno {public string Id{get;set;}="";public string Tipo{get;set;}="";public string Datos{get;set;}="";}
public sealed record GuardarBorrador(string? Id,string Tipo,Dictionary<string,string> Datos);
