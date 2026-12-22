using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class GastosRepository(ControlOperativoDbContext db):IGastosRepository
{
    public async Task<IReadOnlyList<GastoAdministrativoItem>> ListarAsync(string branch,DateOnly desde,DateOnly hasta,CancellationToken ct)=>
        await (from p in db.PagosAdministrativos.AsNoTracking()
               join s in db.Sucursales.AsNoTracking() on p.SucursalId equals s.Id
               join user in db.Usuarios.AsNoTracking() on p.CreatedBy equals user.Uid into users
               from user in users.DefaultIfEmpty()
               join debt in db.CuentasPorPagar.AsNoTracking() on p.CuentaPorPagarId equals debt.Id into debts
               from debt in debts.DefaultIfEmpty()
               join bank in db.CuentasBancarias.AsNoTracking() on p.CuentaBancariaId equals bank.Id into banks
               from bank in banks.DefaultIfEmpty()
               where p.Fecha>=desde&&p.Fecha<=hasta&&(branch=="all"||p.SucursalId==branch)
               orderby p.Fecha descending,p.CreatedAt descending
               select new GastoAdministrativoItem(p.Id,p.Fecha,p.SucursalId,s.Nombre,p.Tipo,p.Beneficiario,p.Descripcion,p.Monto,p.FormaPago,p.PagadoPor,p.Referencia,
                   p.CuentaPorPagarId,debt==null?null:debt.Proveedor,bank==null?null:bank.Banco+" · "+bank.Numero,user==null?null:user.Username,p.ArchivoUrl))
            .Take(250).ToListAsync(ct);

    public async Task<IReadOnlyList<GastoTipoOpcion>> TiposAsync(CancellationToken ct)=>
        await db.TiposGasto.AsNoTracking().Where(x=>x.Activo).OrderBy(x=>x.Nombre).Select(x=>new GastoTipoOpcion(x.Id,x.Nombre)).ToListAsync(ct);
    public async Task<IReadOnlyList<BeneficiarioOpcion>> BeneficiariosAsync(CancellationToken ct)=>
        await db.BeneficiariosGasto.AsNoTracking().Where(x=>x.Activo).OrderBy(x=>x.Nombre).Select(x=>new BeneficiarioOpcion(x.Id,x.Nombre)).ToListAsync(ct);
    public async Task<IReadOnlyList<CuentaBancariaOpcion>> CuentasBancariasAsync(string branch,CancellationToken ct)=>
        await (from bank in db.CuentasBancarias.AsNoTracking()
               join assoc in db.CuentasBancariasSucursales.AsNoTracking() on bank.Id equals assoc.CuentaId
               where bank.Activa&&(branch=="all"||assoc.SucursalId==branch)
               orderby bank.Banco,bank.Nombre
               select new CuentaBancariaOpcion(bank.Id,bank.Banco,bank.Nombre,bank.Numero)).Distinct().ToListAsync(ct);
    public async Task<IReadOnlyList<DeudaProveedorOpcion>> DeudasAsync(string branch,CancellationToken ct)=>
        await db.CuentasPorPagarResumen.AsNoTracking().Where(x=>x.Saldo>0&&(branch=="all"||x.SucursalId==branch))
            .OrderBy(x=>x.Proveedor).ThenBy(x=>x.Vencimiento)
            .Select(x=>new DeudaProveedorOpcion(x.Id,x.Proveedor,x.Referencia,x.Saldo)).ToListAsync(ct);

    public async Task<string> CrearAsync(NuevoGastoAdministrativo data,string uid,string username,string role,string? ip,CancellationToken ct)
    {
        if(data.Fecha>FechaOperativa.Hoy)throw new InvalidOperationException("La fecha del gasto no puede ser futura.");
        if(!string.IsNullOrWhiteSpace(data.ArchivoUrl)&&!System.Text.RegularExpressions.Regex.IsMatch(data.ArchivoUrl,"^/api/data/archivos/[\\w-]+$"))
            throw new InvalidOperationException("El comprobante del gasto no es válido.");
        var branchExists=await db.Sucursales.AnyAsync(s=>s.Id==data.SucursalId&&s.Activa,ct);
        if(!branchExists)throw new InvalidOperationException("Selecciona una sucursal activa.");
        if(data.Monto<=0||decimal.Round(data.Monto,2)!=data.Monto)throw new InvalidOperationException("El monto debe ser positivo y tener hasta dos decimales.");
        if(data.PagadoPor is not("Sucursal" or "Propietaria" or "Cuenta bancaria del negocio"))throw new InvalidOperationException("Indica quién realizó el pago.");
        if(data.FormaPago is not("Efectivo" or "Transferencia" or "Tarjeta" or "Cheque"))throw new InvalidOperationException("Selecciona una forma de pago válida.");
        if(data.PagadoPor=="Sucursal"&&data.FormaPago!="Efectivo")throw new InvalidOperationException("Los pagos de sucursal salen de caja en efectivo.");
        if(data.PagadoPor=="Cuenta bancaria del negocio"&&data.FormaPago is not("Transferencia" or "Cheque"))throw new InvalidOperationException("La cuenta bancaria solo admite transferencia o cheque.");
        if(!await db.TiposGasto.AnyAsync(t=>t.Nombre==data.Tipo&&t.Activo,ct))throw new InvalidOperationException("Selecciona un tipo de gasto activo.");
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        CuentaBancaria? bank=null;
        if(data.PagadoPor=="Cuenta bancaria del negocio")
        {
            bank=await (from b in db.CuentasBancarias
                        join link in db.CuentasBancariasSucursales on b.Id equals link.CuentaId
                        where b.Id==data.CuentaBancariaId&&b.Activa&&link.SucursalId==data.SucursalId
                        select b).FirstOrDefaultAsync(ct);
            if(bank is null)throw new InvalidOperationException("La cuenta bancaria no está activa o no está asociada a esta sucursal.");
            var lastClosed=await db.CierresBancarios.Where(c=>c.CuentaId==bank.Id).Select(c=>(DateOnly?)c.Mes).MaxAsync(ct);
            if(lastClosed is not null&&new DateOnly(data.Fecha.Year,data.Fecha.Month,1)<=lastClosed.Value)
                throw new InvalidOperationException($"La cuenta tiene cerrado el mes {lastClosed:MM/yyyy}; registra el movimiento después del cierre.");
        }
        CuentaPorPagar? debt=null;
        if(!string.IsNullOrWhiteSpace(data.CuentaPorPagarId))
        {
            debt=await db.CuentasPorPagar.FirstOrDefaultAsync(c=>c.Id==data.CuentaPorPagarId&&c.SucursalId==data.SucursalId,ct);
            if(debt is null||debt.Estado=="Anulada"||data.Monto>debt.Total-debt.Pagado)throw new InvalidOperationException("La factura no corresponde a la sucursal, está anulada o el monto supera su saldo.");
        }
        AperturaCaja? opening=null;
        if(data.PagadoPor=="Sucursal")
        {
            var openings=await db.AperturasCaja.Where(a=>a.SucursalId==data.SucursalId&&a.Fecha==data.Fecha&&a.Estado=="Abierto")
                .OrderBy(a=>a.CreatedAt).ToListAsync(ct);
            opening=openings.FirstOrDefault(a=>a.UsuarioUid==uid);
            if(opening is null&&openings.Count==1)opening=openings[0];
            if(opening is null&&openings.Count>1)
                throw new InvalidOperationException("Hay varios turnos abiertos en esta sucursal. Registra el gasto desde la caja que realizó el pago para asociarlo al turno correcto.");
        }

        var expense=new PagoAdministrativo{Id=Guid.NewGuid().ToString(),Fecha=data.Fecha,SucursalId=data.SucursalId,Tipo=data.Tipo,
            Beneficiario=data.Beneficiario.Trim(),Descripcion=(data.Descripcion??"").Trim(),Monto=data.Monto,FormaPago=data.FormaPago,
            PagadoPor=data.PagadoPor,Referencia=(data.Referencia??"").Trim(),ArchivoUrl=data.ArchivoUrl,Observacion=(data.Observacion??"").Trim(),
            CuentaPorPagarId=debt?.Id,AperturaId=opening?.Id,CuentaBancariaId=bank?.Id,CreatedBy=uid};
        db.PagosAdministrativos.Add(expense);
        if(debt is not null){debt.Pagado+=data.Monto;debt.UpdatedAt=DateTime.UtcNow;}
        await db.SaveChangesAsync(ct);

        if(opening is not null)
        {
            var payment=new PagoProveedor{Id=Guid.NewGuid().ToString(),Fecha=data.Fecha,SucursalId=data.SucursalId,AperturaId=opening.Id,TurnoId=opening.TurnoId,
                UsuarioUid=uid,CuentaPorPagarId=debt?.Id,PagoAdministrativoId=expense.Id,
                ItemsJson=JsonSerializer.Serialize(new[]{new Dictionary<string,object?>{{"categoria",debt is null?data.Tipo:"Pago a proveedor"},{"descripcion",string.IsNullOrWhiteSpace(data.Descripcion)?data.Beneficiario:data.Descripcion},{"monto",data.Monto},{"ref",data.Referencia},{"fileUrl",""}}}),
                TotalUtilizado=data.Monto,CreatedByJson=JsonSerializer.Serialize(new{uid,username}),FormaPago="Efectivo"};
            db.PagosProveedor.Add(payment);await db.SaveChangesAsync(ct);expense.PagoId=payment.Id;
        }
        if(bank is not null)
        {
            db.MovimientosBancarios.Add(new MovimientoBancario{Id=Guid.NewGuid().ToString(),CuentaId=bank.Id,Fecha=data.Fecha,Naturaleza="salida",
                Tipo=debt is null?"otro_egreso":"pago_proveedor",Descripcion=string.IsNullOrWhiteSpace(data.Descripcion)?$"{data.Tipo} · {data.Beneficiario}":data.Descripcion,
                Monto=data.Monto,Referencia=data.Referencia??"",SucursalId=data.SucursalId,Origen="pago",OrigenId=expense.Id,Estado="Registrado",
                CreatedByJson=JsonSerializer.Serialize(new{uid,username})});
        }
        db.Bitacora.Add(new BitacoraEvento{UsuarioUid=uid,UsuarioNombre=username,Rol=role,SucursalId=data.SucursalId,Modulo="Gastos",Accion="Registrar pago",Entidad="Pago administrativo",EntidadId=expense.Id,
            Descripcion=$"{data.Tipo}: Q {data.Monto:0.00} · pagado por {data.PagadoPor}",Resultado="Exitoso",
            DatosNuevos=JsonSerializer.Serialize(new{data.SucursalId,data.Tipo,data.Beneficiario,data.Monto,data.FormaPago,data.PagadoPor,debtId=debt?.Id,bankId=bank?.Id}),
            Ruta="/gastos/nuevo",Ip=ip});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return expense.Id;
    }
}
