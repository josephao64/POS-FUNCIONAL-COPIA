using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class DepositosRepository(ControlOperativoDbContext db) : IDepositosRepository
{
    public async Task<IReadOnlyList<DepositoResumen>> ListarAsync(string sucursalId, DateOnly? desde, DateOnly? hasta, CancellationToken ct)
    {
        var query = from d in db.Depositos.AsNoTracking()
            join s in db.Sucursales.AsNoTracking() on d.SucursalId equals s.Id
            join c in db.CuentasBancarias.AsNoTracking() on d.CuentaBancariaId equals c.Id into cuentas
            from cuenta in cuentas.DefaultIfEmpty()
            select new { Deposito = d, Sucursal = s.Nombre, Banco = cuenta == null ? null : cuenta.Banco,
                Numero = cuenta == null ? null : cuenta.Numero };
        if (sucursalId != "all") query = query.Where(x => x.Deposito.SucursalId == sucursalId);
        if (desde.HasValue)
        {
            var inicioUtc = DateTime.SpecifyKind(desde.Value.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc).AddHours(6);
            query = query.Where(x => x.Deposito.FechaAt >= inicioUtc);
        }
        if (hasta.HasValue)
        {
            var finExclusivoUtc = DateTime.SpecifyKind(hasta.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc).AddHours(6);
            query = query.Where(x => x.Deposito.FechaAt < finExclusivoUtc);
        }
        return await query.OrderByDescending(x => x.Deposito.FechaAt)
            .Select(x => new DepositoResumen(x.Deposito.Id, x.Deposito.SucursalId, x.Sucursal, x.Deposito.FechaAt,
                x.Deposito.Monto, x.Deposito.Username, x.Deposito.Referencia, x.Deposito.Observacion,
                x.Deposito.Estado, x.Deposito.AnuladoAt,
                x.Banco == null ? null : $"{x.Banco} · {x.Numero}", x.Deposito.LiquidacionId != null))
            .ToListAsync(ct);
    }

    public async Task RegistrarAsync(DepositoNuevo input, string usuarioUid, string usuario, string rol, string actorJson, CancellationToken ct)
    {
        if (input.Monto <= 0 || decimal.Round(input.Monto, 2) != input.Monto)
            throw new InvalidOperationException("El monto del depósito debe ser mayor a cero y tener hasta dos decimales.");
        if (string.IsNullOrWhiteSpace(input.Observacion))
            throw new InvalidOperationException("Indica el motivo del depósito.");
        var sucursal = await db.Sucursales.FirstOrDefaultAsync(x => x.Id == input.SucursalId && x.Activa, ct)
            ?? throw new InvalidOperationException("Selecciona una sucursal activa válida.");
        CuentaBancaria? cuenta = null;
        if (!string.IsNullOrWhiteSpace(input.CuentaBancariaId))
        {
            cuenta = await db.CuentasBancarias.FirstOrDefaultAsync(x => x.Id == input.CuentaBancariaId && x.Activa, ct)
                ?? throw new InvalidOperationException("La cuenta bancaria no existe o está inactiva.");
            if (!await db.CuentasBancariasSucursales.AnyAsync(x => x.CuentaId == cuenta.Id && x.SucursalId == sucursal.Id, ct))
                throw new InvalidOperationException("La cuenta bancaria no está asociada a esta sucursal.");
            var ultimoCierre = await db.CierresBancarios.Where(x => x.CuentaId == cuenta.Id).MaxAsync(x => (DateOnly?)x.Mes, ct);
            var fechaDeposito = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
            if (ultimoCierre.HasValue && fechaDeposito <= ultimoCierre.Value.AddMonths(1).AddDays(-1))
                throw new InvalidOperationException("La cuenta tiene cerrado el mes actual; registra el depósito en otra cuenta o después del cierre.");
        }
        var ahora = DateTime.UtcNow;
        var referencia=(input.Referencia??"").Trim();
        var observacion=(input.Observacion??"").Trim();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var deposito = new Deposito { Id = Guid.NewGuid().ToString(), SucursalId = sucursal.Id, FechaAt = ahora, Monto = input.Monto,
            UsuarioUid = usuarioUid, Username = usuario, Referencia = referencia, Observacion = observacion,
            Estado = "Registrado", CreatedAt = ahora, UpdatedAt = ahora, CuentaBancariaId = cuenta?.Id };
        db.Depositos.Add(deposito);
        await db.SaveChangesAsync(ct);
        if (cuenta is not null)
        {
            db.MovimientosBancarios.Add(new MovimientoBancario { Id = Guid.NewGuid().ToString(), CuentaId = cuenta.Id,
                Fecha = DateOnly.FromDateTime(ahora.AddHours(-6)), Naturaleza = "entrada", Tipo = "deposito_manual",
                Descripcion = deposito.Observacion, Monto = deposito.Monto, Referencia = deposito.Referencia,
                SucursalId = sucursal.Id, Origen = "deposito", OrigenId = deposito.Id, Estado = "Registrado",
                CreatedByJson = actorJson, CreatedAt = ahora });
        }
        db.Bitacora.Add(new BitacoraEvento { UsuarioUid = usuarioUid, UsuarioNombre = usuario, Rol = rol, SucursalId = sucursal.Id,
            Modulo = "Depósitos", Accion = "Crear", Entidad = "Depósito", EntidadId = deposito.Id,
            Descripcion = $"Depósito Q {deposito.Monto:N2} · {deposito.Referencia}", Resultado = "Exitoso",
            DatosNuevos = System.Text.Json.JsonSerializer.Serialize(new { deposito.Monto, deposito.Referencia, deposito.Observacion, cuenta?.Banco }), Ruta = "/finanzas/depositos" });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task AnularAsync(string depositoId, string sucursalAlcance, string actorUid, string actorNombre, string rol, string actorJson, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var deposito = await db.Depositos.FirstOrDefaultAsync(x => x.Id == depositoId, ct)
            ?? throw new InvalidOperationException("Depósito no encontrado.");
        if (sucursalAlcance != "all" && deposito.SucursalId != sucursalAlcance)
            throw new UnauthorizedAccessException("El depósito está fuera de la sucursal autorizada.");
        if (deposito.Estado == "Anulado") throw new InvalidOperationException("El depósito ya está anulado.");
        if (deposito.LiquidacionId is not null)
            throw new InvalidOperationException("Este depósito pertenece a una liquidación; anúlalo desde el detalle del cierre.");
        var now = DateTime.UtcNow;
        deposito.Estado = "Anulado"; deposito.AnuladoPor = actorUid; deposito.AnuladoAt = now; deposito.UpdatedAt = now;
        var relacionados = await db.MovimientosBancarios.Where(x => x.Origen == "deposito" && x.OrigenId == deposito.Id && x.Estado == "Registrado").ToListAsync(ct);
        foreach (var movimiento in relacionados)
        {
            movimiento.Estado = "Anulado"; movimiento.AnuladoPorJson = actorJson; movimiento.AnuladoAt = now; movimiento.AnuladoMotivo = "Depósito anulado";
        }
        db.Bitacora.Add(new BitacoraEvento { UsuarioUid = actorUid, UsuarioNombre = actorNombre, Rol = rol, SucursalId = deposito.SucursalId,
            Modulo = "Depósitos", Accion = "Anular", Entidad = "Depósito", EntidadId = deposito.Id,
            Descripcion = $"Depósito Q {deposito.Monto:N2} anulado", Resultado = "Exitoso",
            DatosAnteriores = System.Text.Json.JsonSerializer.Serialize(new { deposito.Monto, deposito.Referencia, Estado = "Registrado" }),
            DatosNuevos = System.Text.Json.JsonSerializer.Serialize(new { deposito.Monto, deposito.Referencia, Estado = "Anulado" }), Ruta = "/finanzas/depositos" });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
