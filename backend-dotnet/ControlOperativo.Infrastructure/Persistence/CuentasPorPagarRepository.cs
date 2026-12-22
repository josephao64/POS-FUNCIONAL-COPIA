using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class CuentasPorPagarRepository(ControlOperativoDbContext db) : ICuentasPorPagarRepository
{
    public async Task<IReadOnlyList<CuentaProveedorItem>> ListarAsync(string branch,bool includePaid,CancellationToken ct)
    {
        var q=db.CuentasPorPagarResumen.AsNoTracking().Where(c=>c.Estado!="Anulada"&&(branch=="all"||c.SucursalId==branch));
        if(!includePaid) q=q.Where(c=>c.Saldo>0);
        return await q.OrderBy(c=>c.Vencimiento).ThenBy(c=>c.Proveedor).Select(c=>new CuentaProveedorItem(
            c.Id,c.SucursalId,c.ProveedorId??"",c.Proveedor,c.Tipo,c.Referencia,c.Fecha,c.Vencimiento,c.VencimientoManual,
            c.Total,c.Pagado,c.Saldo,c.Estado)).ToListAsync(ct);
    }

    public async Task<string> CrearAsync(NuevaCuentaProveedor data,string actorUid,string actorNombre,string actorRole,string? actorBranch,string? ip,CancellationToken ct)
    {
        var vendor=await db.Proveedores.AsNoTracking().FirstOrDefaultAsync(p=>p.Id==data.ProveedorId&&p.Activo,ct);
        if(vendor is null)throw new InvalidOperationException("Proveedor no encontrado o deshabilitado.");
        var due=data.Vencimiento??data.Fecha.AddDays(vendor.DiasCredito);
        if(due<data.Fecha)throw new InvalidOperationException("El vencimiento no puede ser anterior a la fecha de compra.");
        var entity=new CuentaPorPagar{Id=Guid.NewGuid().ToString(),SucursalId=data.SucursalId,Proveedor=vendor.Nombre,
            ProveedorId=vendor.Id,Tipo=data.Tipo,Referencia=data.Referencia.Trim(),Fecha=data.Fecha,Vencimiento=due,
            VencimientoManual=data.Vencimiento.HasValue,Total=data.Total,Pagado=0,CreatedBy=actorUid,UpdatedAt=DateTime.UtcNow};
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        db.CuentasPorPagar.Add(entity);
        Audit(actorUid,actorNombre,actorRole,actorBranch,ip,"Crear",entity.Id,$"Factura de {vendor.Nombre}",null,new{entity.ProveedorId,entity.SucursalId,entity.Referencia,entity.Fecha,entity.Vencimiento,entity.Total});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return entity.Id;
    }

    public async Task<bool> CambiarVencimientoAsync(string id,string branch,DateOnly due,string actorUid,string actorNombre,string actorRole,string? ip,CancellationToken ct)
    {
        var account=await db.CuentasPorPagar.FirstOrDefaultAsync(c=>c.Id==id&&(branch=="all"||c.SucursalId==branch),ct);
        if(account is null)return false;
        if(account.Estado=="Anulada")throw new InvalidOperationException("No puedes modificar el vencimiento de una cuenta por pagar anulada.");
        if(due<account.Fecha)throw new InvalidOperationException("El vencimiento no puede ser anterior a la fecha de compra.");
        var before=account.Vencimiento;await using var tx=await db.Database.BeginTransactionAsync(ct);
        account.Vencimiento=due;account.VencimientoManual=true;account.UpdatedAt=DateTime.UtcNow;
        Audit(actorUid,actorNombre,actorRole,account.SucursalId,ip,"Modificar vencimiento",id,$"Actualización de vencimiento: {account.Proveedor}",new{vencimiento=before},new{vencimiento=due});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
    }

    public async Task<string?> PagarAsync(string id,string branch,decimal amount,string? bankId,string fileUrl,string actorUid,string actorNombre,string actorRole,string? ip,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var account=await db.CuentasPorPagar.FirstOrDefaultAsync(c=>c.Id==id&&(branch=="all"||c.SucursalId==branch),ct);
        if(account is null)return null;
        if(account.Estado=="Anulada")throw new InvalidOperationException("No puedes registrar pagos sobre una cuenta por pagar anulada.");
        var balance=account.Total-account.Pagado;
        if(amount<=0||amount>balance)throw new InvalidOperationException("El pago debe ser positivo y no puede superar el saldo pendiente.");
        if(!string.IsNullOrWhiteSpace(fileUrl)&&!System.Text.RegularExpressions.Regex.IsMatch(fileUrl,@"^/api/data/archivos/[\w-]+$"))
            throw new InvalidOperationException("El enlace del comprobante no es válido.");
        CuentaBancaria? bank=null;
        if(!string.IsNullOrWhiteSpace(bankId))
        {
            bank=await db.CuentasBancarias.FirstOrDefaultAsync(x=>x.Id==bankId&&x.Activa,ct)
                ??throw new InvalidOperationException("La cuenta bancaria está inactiva o no existe.");
            if(!await db.CuentasBancariasSucursales.AnyAsync(x=>x.CuentaId==bank.Id&&x.SucursalId==account.SucursalId,ct))
                throw new InvalidOperationException("La cuenta bancaria no está asociada a esa sucursal.");
        }
        AperturaCaja? opening=null;
        if(bank is null)
        {
            var openings=await db.AperturasCaja.Where(x=>x.SucursalId==account.SucursalId&&x.Estado=="Abierto")
                .OrderBy(x=>x.InicioAt).ToListAsync(ct);
            opening=openings.FirstOrDefault(x=>x.UsuarioUid==actorUid);
            if(opening is null&&openings.Count==1)opening=openings[0];
            if(opening is null)
                throw new InvalidOperationException(openings.Count==0
                    ?"No hay un turno abierto para registrar el pago en efectivo. Abre la caja primero."
                    :"Hay varios turnos abiertos en esta sucursal. El pago debe registrarse desde el turno que entregará el efectivo.");
        }
        var date=opening?.Fecha??DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)).DateTime);
        var file=new string(fileUrl.Take(250).ToArray());
        var paymentId=Guid.NewGuid().ToString();
        var payment=new PagoProveedor{Id=Guid.NewGuid().ToString(),Fecha=date,SucursalId=account.SucursalId,
            ItemsJson=JsonSerializer.Serialize(new[]{new Dictionary<string,object?>{{"categoria","Pago a proveedor"},{"descripcion",account.Proveedor},{"monto",amount},{"ref",account.Referencia},{"fileUrl",file}}}),
            TotalUtilizado=amount,CreatedByJson=JsonSerializer.Serialize(new{uid=actorUid,username=actorNombre}),
            AperturaId=opening?.Id,TurnoId=opening?.TurnoId,UsuarioUid=actorUid,CuentaPorPagarId=account.Id,FormaPago=bank is null?"Efectivo":"Transferencia"};
        payment.Id=paymentId;
        account.Pagado+=amount;account.UpdatedAt=DateTime.UtcNow;
        db.PagosProveedor.Add(payment);
        if(bank is not null)
        {
            var lastClosed=await db.CierresBancarios.Where(x=>x.CuentaId==bank.Id).MaxAsync(x=>(DateOnly?)x.Mes,ct);
            if(lastClosed.HasValue&&date<=lastClosed.Value.AddMonths(1).AddDays(-1))throw new InvalidOperationException($"La cuenta tiene cerrado el mes {lastClosed.Value:MM/yyyy}; registra el movimiento con una fecha posterior.");
            db.MovimientosBancarios.Add(new MovimientoBancario{Id=Guid.NewGuid().ToString(),CuentaId=bank.Id,Fecha=date,Naturaleza="salida",Tipo="pago_proveedor",
                Descripcion=$"Pago a {account.Proveedor}{(string.IsNullOrWhiteSpace(account.Referencia)?"":$" · Fact. {account.Referencia}")}",Monto=amount,
                Referencia=account.Referencia,SucursalId=account.SucursalId,Origen="pago",OrigenId=paymentId,Estado="Registrado",
                CreatedByJson=JsonSerializer.Serialize(new{uid=actorUid,username=actorNombre}),CreatedAt=DateTime.UtcNow});
        }
        Audit(actorUid,actorNombre,actorRole,account.SucursalId,ip,"Pago a proveedor",id,$"Abono a {account.Proveedor}: Q {amount:0.00}",new{saldo=balance},new{abono=amount,saldo=balance-amount,pagoId=payment.Id});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return account.ProveedorId;
    }

    private void Audit(string uid,string name,string role,string? branch,string? ip,string action,string id,string description,object? before,object after)=>db.Bitacora.Add(new BitacoraEvento
    {
        UsuarioUid=uid,UsuarioNombre=name,Rol=role,SucursalId=branch,Modulo="Proveedores",Accion=action,Entidad="Cuenta por pagar",EntidadId=id,
        Descripcion=description,Resultado="Exitoso",DatosAnteriores=before is null?null:JsonSerializer.Serialize(before),
        DatosNuevos=JsonSerializer.Serialize(after),Ruta="/finanzas/cuentas-por-pagar",Ip=ip
    });
}
