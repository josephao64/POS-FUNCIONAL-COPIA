using ControlOperativo.Application.Abstractions;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

static class PosDocumentChecks
{
 public static async Task RunAsync(string connection)
 {
  var options=new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
  var today=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
  string id;
  NuevaCompraDatos Purchase(decimal qty,decimal price,string? edit=null)=>new("que-taco-1",null,"QA-EDIT",today,"Contado","Efectivo","",[new("producto-compra",qty,price)],"turno-prueba","QA",edit);
  await using(var db=new ControlOperativoDbContext(options))id=await new ComprasRepository(db).CrearAsync(Purchase(4,5),"cajero-prueba","QA","viewer","que-taco-1",null,default);
  await using(var db=new ControlOperativoDbContext(options))await new ComprasRepository(db).CrearAsync(Purchase(2,6,id),"cajero-prueba","QA","viewer","que-taco-1",null,default);
  await using(var db=new ControlOperativoDbContext(options)){
   var stock=await db.ExistenciasInventario.SingleAsync(x=>x.SucursalId=="que-taco-1"&&x.ProductoId=="producto-compra");
   if(stock.Cantidad!=2||await db.Compras.CountAsync(x=>x.Id==id)!=1||await db.PagosProveedor.Where(x=>x.AperturaId=="turno-prueba").SumAsync(x=>x.TotalUtilizado)!=12)throw new Exception("Edición duplicó existencias o pagos.");
   stock.Cantidad=0;await db.SaveChangesAsync();
  }
  // Editing only the price after all units were consumed must not temporarily violate stock constraints.
  await using(var db=new ControlOperativoDbContext(options))await new ComprasRepository(db).CrearAsync(Purchase(2,7,id),"cajero-prueba","QA","viewer","que-taco-1",null,default);
  await using(var db=new ControlOperativoDbContext(options)){
   try{await new ComprasRepository(db).CrearAsync(Purchase(1,7,id),"cajero-prueba","QA","viewer","que-taco-1",null,default);throw new Exception("Permitió retirar inventario utilizado.");}catch(InvalidOperationException){}
  }
  Console.WriteLine("OK: editar compra conserva ID, inventario, pagos y bloquea reducir unidades utilizadas.");
  string type,expenseId;
  await using(var db=new ControlOperativoDbContext(options))type=await db.TiposGasto.Where(x=>x.Activo&&x.Nombre!="Pago a proveedor").Select(x=>x.Id).FirstAsync();
  await using(var db=new ControlOperativoDbContext(options)){await new MovimientosTurnoRepository(db).RegistrarGastoAsync("turno-prueba",new(type,null,"QA","Efectivo",3,"","",""),"cajero-prueba","QA","viewer",null,default);expenseId=await db.GastosTurno.Select(x=>x.Id).SingleAsync();}
  await using(var db=new ControlOperativoDbContext(options))await new MovimientosTurnoRepository(db).RegistrarGastoAsync("turno-prueba",new(type,null,"QA editado","Efectivo",6,"","","",expenseId),"cajero-prueba","QA","viewer",null,default);
  await using(var db=new ControlOperativoDbContext(options)){if(await db.GastosTurno.CountAsync()!=1)throw new Exception("Gasto duplicado.");using var json=JsonDocument.Parse((await db.GastosTurno.SingleAsync()).GastoJson);if(json.RootElement.GetProperty("cantidad").GetDecimal()!=6)throw new Exception("Importe de gasto incorrecto.");}
  Console.WriteLine("OK: editar gasto actualiza el registro sin duplicarlo.");
  var sale=new NuevaPosVenta(Guid.NewGuid().ToString(),"Efectivo",10,"",[new("producto-compra",1,10)]);
  await using(var db=new ControlOperativoDbContext(options)){try{await new PosRepository(db).RegistrarVentaAsync(sale,"cajero-prueba","QA","viewer","que-taco-1",null,default);throw new Exception("Permitió excepción sin motivo.");}catch(PosConfirmacionRequeridaException){}}
  await using(var db=new ControlOperativoDbContext(options)){var result=await new PosRepository(db).RegistrarVentaAsync(sale with{MotivoIncidencia="Existencias físicas pendientes de registrar"},"cajero-prueba","QA","viewer","que-taco-1",null,default);if(!result.IncidenciaGenerada||string.IsNullOrWhiteSpace(result.AutorizacionMotivo))throw new Exception("Falta trazabilidad del motivo.");}
  Console.WriteLine("OK: excepción exige motivo y permite continuar sin credenciales administrativas.");
  await using(var db=new ControlOperativoDbContext(options)){await db.Database.ExecuteSqlRawAsync("INSERT INTO borradores_turno(id,apertura_id,tipo,datos) VALUES('qa-draft','turno-prueba','compra','{{}}')");try{await new CajaRepository(db).CerrarAsync(new("turno-prueba",0,0,true,true,0,CajaArqueoFixture.Contar(0)),"cajero-prueba","QA","","viewer",null,default);throw new Exception("Cerró con borradores pendientes.");}catch(InvalidOperationException ex) when(ex.Message.Contains("borradores")){}await db.Database.ExecuteSqlRawAsync("DELETE FROM borradores_turno WHERE id='qa-draft'");await new CajaRepository(db).CerrarAsync(new("turno-prueba",0,0,true,true,0,CajaArqueoFixture.Contar(0)),"cajero-prueba","QA","","viewer",null,default);}
  await using(var db=new ControlOperativoDbContext(options)){try{await new ComprasRepository(db).CrearAsync(Purchase(2,8,id),"cajero-prueba","QA","viewer","que-taco-1",null,default);throw new Exception("Editó compra cerrada.");}catch(InvalidOperationException ex) when(ex.Message.Contains("cerrado")){}}
  Console.WriteLine("OK: cierre exige resolver borradores y bloquea la edición posterior.");
 }
}
