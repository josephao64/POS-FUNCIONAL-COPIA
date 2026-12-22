using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
namespace ControlOperativo.Infrastructure.Persistence;

// One calculation is shared by the preview and the transactional close.
internal static class PosCajaTotales
{
 public static async Task<ResumenPosCaja> CalcularAsync(ControlOperativoDbContext db,string id,string uid,CancellationToken ct)
 {
  var a=await db.AperturasCaja.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id&&x.UsuarioUid==uid,ct)
    ??throw new UnauthorizedAccessException("No puedes consultar otro turno.");
  var sales=await db.PosVentas.AsNoTracking().Where(x=>x.AperturaId==id&&x.Estado=="Completada").ToListAsync(ct);
  var payments=await db.PagosProveedor.AsNoTracking().Where(x=>x.AperturaId==id&&x.FormaPago=="Efectivo").ToListAsync(ct);
  var expenses=await db.GastosTurno.AsNoTracking().Where(x=>x.AperturaId==id).ToListAsync(ct);
  decimal expenseCash=0;
  foreach(var g in expenses){using var doc=JsonDocument.Parse(g.GastoJson);var e=doc.RootElement;
   if(!e.TryGetProperty("formaPago",out var method)||method.GetString()!="Efectivo")continue;
   if(e.TryGetProperty("tipo",out var type)&&type.GetString()=="Pago a proveedor")continue;
   var amount=e.TryGetProperty("cantidad",out var value)&&value.TryGetDecimal(out var n)?n:0;
   // Some legacy expenses link to cash payment rows. Count that cash only once.
   var linked=payments.Where(p=>g.PagoIds.Contains(p.Id)).Sum(p=>p.TotalUtilizado);
   expenseCash+=Math.Max(0,amount-linked);
  }
  var entries=await db.EntradasCaja.Where(x=>x.AperturaId==id).SumAsync(x=>(decimal?)x.Monto,ct)??0;
  var purchases=await db.Compras.Where(x=>x.AperturaId==id&&x.Estado!="Anulada").SumAsync(x=>(decimal?)x.Total,ct)??0;
  var cash=sales.Where(x=>x.FormaPago=="Efectivo").Sum(x=>x.Total);var outs=payments.Sum(x=>x.TotalUtilizado);
  return new(id,a.InicioAt,a.EfectivoInicial,cash,sales.Where(x=>x.FormaPago!="Efectivo").Sum(x=>x.Total),entries,outs,expenseCash,purchases,
   decimal.Round(a.EfectivoInicial+cash+entries-outs-expenseCash,2,MidpointRounding.AwayFromZero));
 }
}
public sealed class PosOperacionRepository(ControlOperativoDbContext db):IPosOperacionRepository
{
 public Task<ResumenPosCaja> ResumenAsync(string id,string uid,CancellationToken ct)=>PosCajaTotales.CalcularAsync(db,id,uid,ct);
 public async Task EntradaAsync(string id,NuevaEntradaCaja data,string uid,string username,string role,string autorizadoPor,string motivo,CancellationToken ct)
 {
  var reason=(motivo??"").Trim();
  if(string.IsNullOrWhiteSpace(autorizadoPor)||reason.Length==0||reason.Length>300)
   throw new InvalidOperationException("La entrada requiere la autorización de un administrador de la sucursal.");
  if(!Guid.TryParse(data.OperacionId,out _)||data.Monto<=0||data.Monto>999999999999.99m||decimal.Round(data.Monto,2)!=data.Monto)
   throw new InvalidOperationException("Indica un monto positivo con hasta dos decimales.");
  if(string.IsNullOrWhiteSpace(data.Descripcion)||data.Descripcion.Length>300||(data.Referencia??"").Length>60)
   throw new InvalidOperationException("Indica una descripción válida y una referencia de hasta 60 caracteres.");
  await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
  var opening=await db.AperturasCaja.FromSqlInterpolated($"SELECT * FROM aperturas WHERE id={id} FOR UPDATE").SingleOrDefaultAsync(ct);
  if(opening is null||opening.UsuarioUid!=uid)throw new UnauthorizedAccessException("Turno no autorizado.");
  if(opening.Estado!="Abierto")throw new InvalidOperationException("El turno está cerrado.");
  var prior=await db.EntradasCaja.SingleOrDefaultAsync(x=>x.Id==data.OperacionId,ct);
  if(prior is not null){if(prior.AperturaId!=id||prior.UsuarioUid!=uid)throw new UnauthorizedAccessException();return;}
  db.EntradasCaja.Add(new(){Id=data.OperacionId,AperturaId=id,UsuarioUid=uid,Monto=data.Monto,Descripcion=data.Descripcion.Trim(),Referencia=(data.Referencia??"").Trim(),CreatedAt=DateTime.UtcNow});
  db.Bitacora.Add(new(){UsuarioUid=uid,UsuarioNombre=username,Rol=role,SucursalId=opening.SucursalId,Modulo="Caja",Accion="Registrar entrada",Entidad="Entrada de caja",EntidadId=data.OperacionId,Descripcion=data.Descripcion.Trim(),Resultado="Exitoso",DatosNuevos=JsonSerializer.Serialize(new{monto=data.Monto,aperturaId=id,autorizadoPor,motivo=reason}),Ruta="/pos/caja/entrada"});
  await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
 }
}
