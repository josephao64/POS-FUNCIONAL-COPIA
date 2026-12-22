using System.Data;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class PagosAdministrativosRepository(ControlOperativoDbContext db) : IPagosAdministrativosRepository
{
    public async Task<IReadOnlyList<PagoAdministrativoItem>> ListarAsync(string sucursalId, DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        if (hasta < desde) throw new InvalidOperationException("El periodo de fechas no es válido.");
        return await (from p in db.PagosAdministrativos.AsNoTracking()
            join s in db.Sucursales.AsNoTracking() on p.SucursalId equals s.Id
            join u in db.Usuarios.AsNoTracking() on p.CreatedBy equals u.Uid into users
            from user in users.DefaultIfEmpty()
            join debt in db.CuentasPorPagar.AsNoTracking() on p.CuentaPorPagarId equals debt.Id into debts
            from account in debts.DefaultIfEmpty()
            join bank in db.CuentasBancarias.AsNoTracking() on p.CuentaBancariaId equals bank.Id into banks
            from cuenta in banks.DefaultIfEmpty()
            where p.Fecha >= desde && p.Fecha <= hasta && (sucursalId == "all" || p.SucursalId == sucursalId)
            orderby p.Fecha descending, p.CreatedAt descending
            select new PagoAdministrativoItem(p.Id, p.Fecha, p.SucursalId, s.Nombre, p.Tipo, p.Beneficiario, p.Descripcion,
                p.Monto, p.FormaPago, p.PagadoPor, p.Referencia, p.Observacion, p.ArchivoUrl, p.CuentaPorPagarId,
                account == null ? null : account.Proveedor, account == null ? null : account.Referencia,
                cuenta == null ? null : cuenta.Banco + " · " + cuenta.Numero, p.PagoId, user == null ? null : user.Username))
            .Take(1000).ToListAsync(ct);
    }

    public async Task CrearAsync(NuevoPagoAdministrativo input, string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct)
    {
        var tipo = (input.Tipo??"").Trim(); var beneficiario = (input.Beneficiario??"").Trim();
        var descripcion=(input.Descripcion??"").Trim();var referencia=(input.Referencia??"").Trim();
        var archivoUrl=(input.ArchivoUrl??"").Trim();var observacion=(input.Observacion??"").Trim();
        if (string.IsNullOrWhiteSpace(tipo) || tipo.Length > 120 || string.IsNullOrWhiteSpace(beneficiario) || beneficiario.Length > 160)
            throw new InvalidOperationException("Indica un tipo de gasto y un beneficiario válidos.");
        if (input.Monto <= 0 || decimal.Round(input.Monto, 2) != input.Monto) throw new InvalidOperationException("El monto debe ser positivo y tener hasta dos decimales.");
        if (input.PagadoPor is not ("Sucursal" or "Propietaria" or "Cuenta bancaria del negocio")) throw new InvalidOperationException("Selecciona quién realizó el pago.");
        if (input.FormaPago is not ("Efectivo" or "Transferencia" or "Tarjeta" or "Cheque")) throw new InvalidOperationException("Selecciona una forma de pago válida.");
        if (input.PagadoPor == "Sucursal" && input.FormaPago != "Efectivo") throw new InvalidOperationException("Los pagos hechos por la sucursal salen de caja en efectivo.");
        if (input.PagadoPor == "Cuenta bancaria del negocio" && input.FormaPago is not ("Transferencia" or "Cheque")) throw new InvalidOperationException("Selecciona transferencia o cheque para la cuenta bancaria.");
        if (!string.IsNullOrWhiteSpace(input.ArchivoUrl) && !System.Text.RegularExpressions.Regex.IsMatch(input.ArchivoUrl, "^/api/data/archivos/[\\w-]+$"))
            throw new InvalidOperationException("El comprobante seleccionado no es válido.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Sucursales.AnyAsync(x => x.Id == input.SucursalId && x.Activa, ct)) throw new InvalidOperationException("Selecciona una sucursal activa.");
        CuentaPorPagar? debt = null;
        if (!string.IsNullOrWhiteSpace(input.CuentaPorPagarId))
        {
            debt = await db.CuentasPorPagar.SingleOrDefaultAsync(x => x.Id == input.CuentaPorPagarId && x.SucursalId == input.SucursalId, ct);
            if (debt is null || debt.Estado == "Anulada" || input.Monto > debt.Total - debt.Pagado) throw new InvalidOperationException("La factura no corresponde a la sucursal, está anulada o el monto supera su saldo.");
        }
        CuentaBancaria? bank = null;
        if (input.PagadoPor == "Cuenta bancaria del negocio")
        {
            bank = await (from b in db.CuentasBancarias
                join link in db.CuentasBancariasSucursales on b.Id equals link.CuentaId
                where b.Id == input.CuentaBancariaId && b.Activa && link.SucursalId == input.SucursalId
                select b).SingleOrDefaultAsync(ct);
            if (bank is null) throw new InvalidOperationException("La cuenta no está activa o no pertenece a esta sucursal.");
            var lastClosed = await db.CierresBancarios.Where(x => x.CuentaId == bank.Id).MaxAsync(x => (DateOnly?)x.Mes, ct);
            if (lastClosed.HasValue && new DateOnly(input.Fecha.Year, input.Fecha.Month, 1) <= lastClosed.Value)
                throw new InvalidOperationException($"El mes {lastClosed:MM/yyyy} está cerrado para esta cuenta bancaria.");
        }
        var opening = input.PagadoPor == "Sucursal"
            ? await db.AperturasCaja.Where(x => x.SucursalId == input.SucursalId && x.Fecha == input.Fecha && x.Estado == "Abierto").OrderBy(x => x.InicioAt).FirstOrDefaultAsync(ct)
            : null;
        var now = DateTime.UtcNow;
        var payment = new PagoAdministrativo { Id = Guid.NewGuid().ToString(), Fecha = input.Fecha, SucursalId = input.SucursalId, Tipo = tipo, Beneficiario = beneficiario,
            Descripcion = descripcion, Monto = input.Monto, FormaPago = input.FormaPago, PagadoPor = input.PagadoPor,
            Referencia = referencia, ArchivoUrl = archivoUrl, Observacion = observacion,
            CuentaPorPagarId = debt?.Id, AperturaId = opening?.Id, CuentaBancariaId = bank?.Id, CreatedBy = actorUid, CreatedAt = now };
        db.PagosAdministrativos.Add(payment);
        if (debt is not null) { debt.Pagado = decimal.Round(debt.Pagado + input.Monto, 2); debt.UpdatedAt = now; }
        await db.SaveChangesAsync(ct);
        if (opening is not null)
        {
            var items = JsonSerializer.Serialize(new[] { new { categoria = debt is null ? tipo : "Pago a proveedor",
                descripcion = string.IsNullOrWhiteSpace(descripcion) ? beneficiario : descripcion, monto = input.Monto,
                referencia, fileUrl = archivoUrl } });
            var cashPayment = new PagoProveedor { Id = Guid.NewGuid().ToString(), Fecha = input.Fecha, SucursalId = input.SucursalId, AperturaId = opening.Id,
                TurnoId = opening.TurnoId, UsuarioUid = actorUid, CuentaPorPagarId = debt?.Id, PagoAdministrativoId = payment.Id,
                ItemsJson = items, TotalUtilizado = input.Monto, CreatedByJson = JsonSerializer.Serialize(new { uid = actorUid, username = actorNombre }),
                CreatedAt = now, FormaPago = "Efectivo" };
            db.PagosProveedor.Add(cashPayment); await db.SaveChangesAsync(ct); payment.PagoId = cashPayment.Id;
        }
        if (bank is not null)
        {
            db.MovimientosBancarios.Add(new MovimientoBancario { Id = Guid.NewGuid().ToString(), CuentaId = bank.Id, Fecha = input.Fecha, Naturaleza = "salida",
                Tipo = debt is null ? "otro_egreso" : "pago_proveedor", Descripcion = string.IsNullOrWhiteSpace(descripcion) ? $"{tipo} · {beneficiario}" : descripcion,
                Monto = input.Monto, Referencia = referencia, SucursalId = input.SucursalId, Origen = "pago", OrigenId = payment.Id,
                Estado = "Registrado", CreatedByJson = JsonSerializer.Serialize(new { uid = actorUid, username = actorNombre }), CreatedAt = now });
        }
        db.Bitacora.Add(new BitacoraEvento { UsuarioUid = actorUid, UsuarioNombre = actorNombre, Rol = rol, SucursalId = input.SucursalId,
            Modulo = "Finanzas", Accion = "Registrar pago administrativo", Entidad = "Pago administrativo", EntidadId = payment.Id,
            Descripcion = $"{tipo}: Q {input.Monto:N2} · pagado por {input.PagadoPor}", Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { input.Fecha, input.SucursalId, tipo, beneficiario, input.Monto, input.FormaPago, input.PagadoPor,
                cuentaPorPagarId = debt?.Id, cuentaBancariaId = bank?.Id, archivo = !string.IsNullOrWhiteSpace(archivoUrl) }), Ruta = "/finanzas/pagos-administrativos", Ip = ip });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
