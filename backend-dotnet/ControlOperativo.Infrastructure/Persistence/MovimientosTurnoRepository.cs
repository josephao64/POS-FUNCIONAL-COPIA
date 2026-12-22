using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class MovimientosTurnoRepository(ControlOperativoDbContext db):IMovimientosTurnoRepository
{
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<MovimientoTurnoItem>> ListarAsync(string aperturaId,string uid,CancellationToken ct)
    {
        var opening=await db.AperturasCaja.AsNoTracking().FirstOrDefaultAsync(a=>a.Id==aperturaId,ct);
        if(opening is null)throw new InvalidOperationException("Apertura no encontrada.");
        if(opening.UsuarioUid!=uid)throw new UnauthorizedAccessException("No puedes consultar movimientos de otro turno.");
        var result=new List<(DateTime At,MovimientoTurnoItem Item)>();
        // El pago que genera una compra de contado ya se muestra en la fila de la compra.
        var purchasePayments=db.Compras.Where(k=>k.AperturaId==aperturaId&&k.PagoId!=null).Select(k=>k.PagoId);
        var payments=await db.PagosProveedor.AsNoTracking().Where(p=>p.AperturaId==aperturaId&&!purchasePayments.Contains(p.Id)).OrderByDescending(p=>p.CreatedAt).ToListAsync(ct);
        foreach(var p in payments)
        {
            using var doc=JsonDocument.Parse(p.ItemsJson);
            var lines=doc.RootElement.ValueKind==JsonValueKind.Array?doc.RootElement.EnumerateArray().ToArray():[];
            var labels=lines.Select(x=>Text(x,"categoria")).Where(x=>x.Length>0).Distinct().ToArray();
            var title=labels.Length>0?string.Join(", ",labels):"Pago / salida";
            var desc=string.Join(" · ",lines.Select(x=>Text(x,"descripcion")).Where(x=>x.Length>0).Distinct());
            result.Add((p.CreatedAt,new MovimientoTurnoItem(p.Id,"Pago",p.CreatedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm"),title,desc,p.TotalUtilizado,p.FormaPago)));
        }
        var expenses=await db.GastosTurno.AsNoTracking().Where(g=>g.AperturaId==aperturaId).OrderByDescending(g=>g.CreatedAt).ToListAsync(ct);
        foreach(var g in expenses)
        {
            using var doc=JsonDocument.Parse(g.GastoJson);var root=doc.RootElement;
            var amount=Decimal(root,"cantidad");var type=Text(root,"tipo");var person=Text(root,"beneficiario");
            var detail=string.Join(" · ",new[]{person,Text(root,"descripcion"),Text(root,"referencia")}.Where(x=>x.Length>0));
            result.Add((g.CreatedAt,new MovimientoTurnoItem(g.Id,"Gasto",g.CreatedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm"),type,detail,amount,
                MedioPagoTurno.Etiqueta(Text(root,"formaPago"),Text(root,"formaPagoDetalle")),Text(root,"fileUrl"))));
        }
        var purchases=await db.Compras.AsNoTracking().Where(k=>k.AperturaId==aperturaId&&k.Estado!="Anulada").OrderByDescending(k=>k.CreatedAt).ToListAsync(ct);
        foreach(var k in purchases)
        {
            var detail=string.Join(" · ",new[]{k.Documento,k.Observaciones}.Where(x=>!string.IsNullOrWhiteSpace(x)));
            result.Add((k.CreatedAt,new MovimientoTurnoItem(k.Id,"Compra",k.CreatedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm"),k.ProveedorNombre,detail,k.Total,
                MedioPagoTurno.Etiqueta(k.FormaPago,k.FormaPagoDetalle),k.ArchivoUrl)));
        }
        foreach(var e in await db.EntradasCaja.AsNoTracking().Where(e=>e.AperturaId==aperturaId).ToListAsync(ct))
            result.Add((e.CreatedAt,new MovimientoTurnoItem(e.Id,"Entrada",e.CreatedAt.AddHours(-6).ToString("dd/MM/yyyy HH:mm"),e.Descripcion,e.Referencia,e.Monto,"Efectivo")));
        return result.OrderByDescending(x=>x.At).Select(x=>x.Item).ToArray();
    }

    public async Task RegistrarPagoAsync(string aperturaId,IReadOnlyList<MovimientoTurnoPago> items,string uid,string username,string role,string? ip,CancellationToken ct)
    {
        if(items.Count==0)throw new InvalidOperationException("Agrega al menos un concepto de salida.");
        foreach(var item in items)
        {
            if(string.IsNullOrWhiteSpace(item.Categoria)||item.Categoria.Trim().Length>100)throw new InvalidOperationException("Indica una categoría válida para cada pago.");
            if(item.Categoria.Contains("caja chica",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("La caja chica no se registra como salida de turno.");
            if(string.IsNullOrWhiteSpace(item.Descripcion)||item.Descripcion.Trim().Length>300)throw new InvalidOperationException("Describe cada pago.");
            if(item.Monto<=0||decimal.Round(item.Monto,2)!=item.Monto)throw new InvalidOperationException("Cada monto debe ser positivo y tener hasta dos decimales.");
        }
        var total=decimal.Round(items.Sum(i=>i.Monto),2);var created=DateTime.UtcNow;
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var opening=await OwnOpenAsync(aperturaId,uid,ct);
        var payload=items.Select(i=>new Dictionary<string,object?>{{"categoria",i.Categoria.Trim()},{"descripcion",i.Descripcion.Trim()},{"monto",i.Monto},{"ref",i.Referencia.Trim()},{"fileUrl",""}}).ToArray();
        db.PagosProveedor.Add(new PagoProveedor{Id=Guid.NewGuid().ToString(),Fecha=opening.Fecha,SucursalId=opening.SucursalId,AperturaId=opening.Id,
            TurnoId=opening.TurnoId,UsuarioUid=uid,ItemsJson=JsonSerializer.Serialize(payload,JsonOptions),TotalUtilizado=total,
            CreatedByJson=JsonSerializer.Serialize(new{uid,username},JsonOptions),CreatedAt=created,FormaPago="Efectivo"});
        opening.UpdatedAt=created;
        Audit(uid,username,role,opening.SucursalId,"Registrar salida",aperturaId,$"{items.Count} concepto(s) · Q {total:0.00}",new{items=payload,total},"/caja/pagos",ip);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }

    public async Task RegistrarGastoAsync(string aperturaId,MovimientoTurnoGasto data,string uid,string username,string role,string? ip,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(data.TipoId))throw new InvalidOperationException("Selecciona un tipo de gasto.");
        if(data.Monto<=0||decimal.Round(data.Monto,2)!=data.Monto)throw new InvalidOperationException("El monto debe ser positivo y tener hasta dos decimales.");
        var credit=data.FormaPago==MedioPagoTurno.Credito;
        if(!credit&&!MedioPagoTurno.Contado.Contains(data.FormaPago))throw new InvalidOperationException("Selecciona una forma de pago válida.");
        var paymentDetail=MedioPagoTurno.Detalle(data.FormaPago,data.FormaPagoDetalle);
        if(credit&&string.IsNullOrWhiteSpace(data.ProveedorId))throw new InvalidOperationException("Un gasto a crédito requiere el proveedor al que se le debe.");
        if(!credit&&(string.IsNullOrWhiteSpace(data.Beneficiario)||data.Beneficiario.Trim().Length>160))throw new InvalidOperationException("Indica el beneficiario.");
        var fileUrl=(data.ArchivoUrl??"").Trim();
        if(fileUrl.Length>0&&!System.Text.RegularExpressions.Regex.IsMatch(fileUrl,@"^/api/data/archivos/[\w-]+$"))throw new InvalidOperationException("El comprobante del gasto no es válido.");
        var descripcion=(data.Descripcion??"").Trim();var referencia=(data.Referencia??"").Trim();var observacion=(data.Observacion??"").Trim();
        if(descripcion.Length>300||referencia.Length>60||observacion.Length>500)throw new InvalidOperationException("Revisa la longitud del detalle, referencia u observación.");
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var opening=await OwnOpenAsync(aperturaId,uid,ct);
        var type=await db.TiposGasto.AsNoTracking().FirstOrDefaultAsync(t=>t.Id==data.TipoId&&t.Activo,ct);
        if(type is null)throw new InvalidOperationException("El tipo de gasto no existe o está deshabilitado.");
        if(type.Nombre=="Pago a proveedor")throw new InvalidOperationException("Los pagos a proveedor se registran aplicándolos a sus facturas desde Cuentas por pagar.");
        var beneficiary=(data.Beneficiario??"").Trim();
        if(!string.IsNullOrWhiteSpace(data.BeneficiarioId))
        {
            var payee=await db.BeneficiariosGasto.AsNoTracking().FirstOrDefaultAsync(b=>b.Id==data.BeneficiarioId&&b.Activo,ct);
            if(payee is null)throw new InvalidOperationException("El beneficiario no existe o está deshabilitado.");
            beneficiary=payee.Nombre;
        }
        Proveedor? vendor=null;
        if(credit)
        {
            vendor=await db.Proveedores.AsNoTracking().FirstOrDefaultAsync(p=>p.Id==data.ProveedorId&&p.Activo,ct);
            if(vendor is null)throw new InvalidOperationException("Proveedor no encontrado o deshabilitado.");
        }
        var now=DateTime.UtcNow;
        var existing=string.IsNullOrWhiteSpace(data.EditId)?null:await db.GastosTurno.SingleOrDefaultAsync(x=>x.Id==data.EditId&&x.AperturaId==opening.Id,ct);
        if(!string.IsNullOrWhiteSpace(data.EditId)&&existing is null)throw new InvalidOperationException("Gasto no encontrado en este turno.");
        if(existing is not null)
        {
            if(existing.PagoIds.Length>0)throw new InvalidOperationException("Este gasto tiene pagos vinculados; requiere revisión administrativa.");
            using var old=JsonDocument.Parse(existing.GastoJson);
            var oldAccountId=Text(old.RootElement,"cuentaPorPagarId");
            if(fileUrl.Length==0)fileUrl=Text(old.RootElement,"fileUrl");
            if(oldAccountId.Length>0&&await db.CuentasPorPagar.SingleOrDefaultAsync(x=>x.Id==oldAccountId,ct) is { } oldAccount)
            {
                if(oldAccount.Pagado>0)throw new InvalidOperationException("La factura del gasto ya tiene abonos. Requiere revisión administrativa.");
                db.CuentasPorPagar.Remove(oldAccount);
            }
        }
        // Un gasto a crédito queda como factura pendiente del proveedor; nunca mueve inventario ni la caja.
        string? accountId=null;
        if(vendor is not null)
        {
            accountId=Guid.NewGuid().ToString();
            db.CuentasPorPagar.Add(new CuentaPorPagar{Id=accountId,SucursalId=opening.SucursalId,Proveedor=vendor.Nombre,ProveedorId=vendor.Id,Tipo="factura_proveedor",
                Referencia=referencia,Fecha=opening.Fecha,Vencimiento=opening.Fecha.AddDays(vendor.DiasCredito),VencimientoManual=false,Total=data.Monto,Pagado=0,CreatedBy=uid,UpdatedAt=now});
        }
        var gasto=new{tipo=type.Nombre,tipoId=type.Id,beneficiarioId=data.BeneficiarioId,formaPago=data.FormaPago,formaPagoDetalle=paymentDetail,descripcion,
            referencia,observacion,registradoAt=now.ToString("O"),fileUrl,fileName="",fileMime="",beneficiario=vendor?.Nombre??beneficiary,cantidad=data.Monto,
            proveedorId=vendor?.Id,cuentaPorPagarId=accountId};
        if(existing is not null)existing.GastoJson=JsonSerializer.Serialize(gasto,JsonOptions);
        else db.GastosTurno.Add(new GastoTurnoRegistro{Id=Guid.NewGuid().ToString(),AperturaId=opening.Id,GastoJson=JsonSerializer.Serialize(gasto,JsonOptions),PagoIds=[],CreatedAt=now});
        opening.UpdatedAt=now;
        Audit(uid,username,role,opening.SucursalId,"Registrar gasto de turno",aperturaId,$"{type.Nombre} · Q {data.Monto:0.00}",gasto,"/caja/gastos",ip);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }

    private async Task<AperturaCaja> OwnOpenAsync(string id,string uid,CancellationToken ct)
    {
        var opening=await db.AperturasCaja.FirstOrDefaultAsync(a=>a.Id==id,ct);
        if(opening is null)throw new InvalidOperationException("Apertura no encontrada.");
        if(opening.UsuarioUid!=uid)throw new UnauthorizedAccessException("No puedes registrar movimientos en este turno.");
        if(opening.Estado!="Abierto")throw new InvalidOperationException("El turno ya está cerrado.");
        return opening;
    }
    private void Audit(string uid,string username,string role,string branch,string action,string id,string description,object data,string path,string? ip)=>
        db.Bitacora.Add(new BitacoraEvento{UsuarioUid=uid,UsuarioNombre=username,Rol=role,SucursalId=branch,Modulo="Caja",Accion=action,Entidad="Movimiento de turno",EntidadId=id,
            Descripcion=description,Resultado="Exitoso",DatosNuevos=JsonSerializer.Serialize(data,JsonOptions),Ruta=path,Ip=ip});
    private static string Text(JsonElement element,string property)=>element.TryGetProperty(property,out var x)&&x.ValueKind==JsonValueKind.String?x.GetString()??"":"";
    private static decimal Decimal(JsonElement element,string property)=>element.TryGetProperty(property,out var x)&&x.TryGetDecimal(out var n)?n:0;
}
