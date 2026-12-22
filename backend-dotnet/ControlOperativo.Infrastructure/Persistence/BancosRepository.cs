using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class BancosRepository(ControlOperativoDbContext db) : IBancosRepository
{
    private static readonly IReadOnlyDictionary<string, (string Naturaleza, string Nombre)> Tipos = new Dictionary<string, (string, string)>
    {
        ["deposito_cierre"] = ("entrada", "Depósito de cierre"), ["deposito_manual"] = ("entrada", "Depósito manual"),
        ["otro_ingreso"] = ("entrada", "Otro ingreso"), ["pago_proveedor"] = ("salida", "Pago a proveedor"),
        ["pago_servicio"] = ("salida", "Pago de servicio"), ["transferencia"] = ("salida", "Transferencia"),
        ["otro_egreso"] = ("salida", "Otro egreso")
    };

    public async Task<IReadOnlyList<SucursalOpcion>> ListarSucursalesAsync(string? sucursalAlcance, CancellationToken ct) =>
        await db.Sucursales.AsNoTracking().Where(x => x.Activa && (sucursalAlcance == null || x.Id == sucursalAlcance))
            .OrderBy(x => x.Nombre).Select(x => new SucursalOpcion(x.Id, x.Nombre)).ToListAsync(ct);

    public async Task<IReadOnlyList<CuentaBancariaResumen>> ListarCuentasAsync(string? sucursalId, bool soloActivas,
        string? sucursalAlcance, CancellationToken ct)
    {
        if (sucursalAlcance != null) sucursalId = sucursalAlcance;
        var cuentas = db.CuentasBancarias.AsNoTracking().AsQueryable();
        if (soloActivas) cuentas = cuentas.Where(x => x.Activa);
        if (!string.IsNullOrWhiteSpace(sucursalId) && sucursalId != "all")
            cuentas = cuentas.Where(x => db.CuentasBancariasSucursales.Any(s => s.CuentaId == x.Id && s.SucursalId == sucursalId));
        var lista = await cuentas.OrderBy(x => !x.Activa).ThenBy(x => x.Banco).ThenBy(x => x.Numero).ToListAsync(ct);
        var ids = lista.Select(x => x.Id).ToArray();
        var asociaciones = await (from cs in db.CuentasBancariasSucursales.AsNoTracking()
            join s in db.Sucursales.AsNoTracking() on cs.SucursalId equals s.Id
            where ids.Contains(cs.CuentaId)
            select new { cs.CuentaId, Sucursal = new SucursalOpcion(s.Id, s.Nombre) }).ToListAsync(ct);
        var totales = await db.MovimientosBancarios.AsNoTracking().Where(x => ids.Contains(x.CuentaId) && x.Estado == "Registrado")
            .GroupBy(x => x.CuentaId).Select(g => new { CuentaId = g.Key,
                Entradas = g.Where(x => x.Naturaleza == "entrada").Sum(x => (decimal?)x.Monto) ?? 0,
                Salidas = g.Where(x => x.Naturaleza == "salida").Sum(x => (decimal?)x.Monto) ?? 0 }).ToListAsync(ct);
        var ultimo = await db.MovimientosBancarios.AsNoTracking().Where(x => ids.Contains(x.CuentaId) && x.Estado == "Registrado")
            .GroupBy(x => x.CuentaId).Select(g => g.OrderByDescending(x => x.Fecha).ThenByDescending(x => x.CreatedAt).Select(x => new
                { x.CuentaId, x.Fecha, x.Descripcion, x.Monto, x.Naturaleza }).First()).ToListAsync(ct);
        var totalesMap = totales.ToDictionary(x => x.CuentaId);
        var ultimoMap = ultimo.ToDictionary(x => x.CuentaId);
        return lista.Select(c => {
            totalesMap.TryGetValue(c.Id, out var t); ultimoMap.TryGetValue(c.Id, out var u);
            var entradas = t?.Entradas ?? 0m; var salidas = t?.Salidas ?? 0m;
            return new CuentaBancariaResumen(c.Id, c.Banco, string.IsNullOrWhiteSpace(c.Nombre) ? c.Titular : c.Nombre,
                c.Numero, c.TipoCuenta, c.SaldoInicial, c.Activa,
                asociaciones.Where(x => x.CuentaId == c.Id).Select(x => x.Sucursal).ToList(), entradas, salidas,
                c.SaldoInicial + entradas - salidas, u?.Fecha, u?.Descripcion, u?.Monto, u?.Naturaleza);
        }).ToList();
    }

    public async Task<IReadOnlyList<MovimientoBancarioResumen>> ListarMovimientosAsync(DateOnly desde, DateOnly hasta,
        string? cuentaId, string? sucursalId, string? naturaleza, bool incluirAnulados, string? sucursalAlcance, CancellationToken ct)
    {
        if (sucursalAlcance != null) sucursalId = sucursalAlcance;
        var query = from m in db.MovimientosBancarios.AsNoTracking()
            join c in db.CuentasBancarias.AsNoTracking() on m.CuentaId equals c.Id
            join s in db.Sucursales.AsNoTracking() on m.SucursalId equals s.Id into sucursales
            from suc in sucursales.DefaultIfEmpty()
            where m.Fecha >= desde && m.Fecha <= hasta
            select new { Movimiento = m, Cuenta = $"{c.Banco} · {c.Numero}{(string.IsNullOrWhiteSpace(c.Nombre) ? "" : " · " + c.Nombre)}", Sucursal = suc == null ? null : suc.Nombre };
        if (!string.IsNullOrWhiteSpace(cuentaId)) query = query.Where(x => x.Movimiento.CuentaId == cuentaId);
        if (!string.IsNullOrWhiteSpace(sucursalId) && sucursalId != "all") query = query.Where(x => x.Movimiento.SucursalId == sucursalId);
        if (!string.IsNullOrWhiteSpace(naturaleza)) query = query.Where(x => x.Movimiento.Naturaleza == naturaleza);
        if (!incluirAnulados) query = query.Where(x => x.Movimiento.Estado == "Registrado");
        return await query.OrderByDescending(x => x.Movimiento.Fecha).ThenByDescending(x => x.Movimiento.CreatedAt)
            .Select(x => new MovimientoBancarioResumen(x.Movimiento.Id, x.Movimiento.Fecha, x.Movimiento.CuentaId,
                x.Cuenta, x.Movimiento.Naturaleza, x.Movimiento.Tipo, x.Movimiento.Descripcion, x.Movimiento.Monto,
                x.Movimiento.Referencia, x.Sucursal, x.Movimiento.Origen, x.Movimiento.Estado, x.Movimiento.AnuladoMotivo))
            .ToListAsync(ct);
    }

    public async Task CrearCuentaAsync(CuentaBancariaGuardar c, string? sucursalAlcance, string actorJson, CancellationToken ct)
    {
        if (await db.CuentasBancarias.AnyAsync(x => x.Banco.ToLower() == c.Banco.ToLower() && x.Numero.Trim() == c.Numero.Trim(), ct))
            throw new InvalidOperationException("Esa cuenta ya está registrada; busca la existente para asociarla a más sucursales.");
        var sucursales = c.Sucursales.Distinct().ToArray();
        if (sucursales.Length == 0 || (sucursalAlcance != null && sucursales.Any(x => x != sucursalAlcance)))
            throw new InvalidOperationException("Asocia la cuenta a una sucursal autorizada.");
        var existentes = await db.Sucursales.Where(x => x.Activa && sucursales.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct);
        if (existentes.Count != sucursales.Length) throw new InvalidOperationException("Una de las sucursales seleccionadas no existe o está inactiva.");
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var cuenta = new CuentaBancaria { Id = Guid.NewGuid().ToString(), Banco = c.Banco.Trim(), Nombre = c.Nombre.Trim(), Titular = c.Nombre.Trim(),
            Numero = c.Numero.Trim(), TipoCuenta = c.TipoCuenta, SaldoInicial = c.SaldoInicial, Activa = c.Activa,
            CreatedByJson = actorJson, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
        db.CuentasBancarias.Add(cuenta);
        await db.SaveChangesAsync(ct);
        db.CuentasBancariasSucursales.AddRange(sucursales.Select(s => new CuentaBancariaSucursal { CuentaId = cuenta.Id, SucursalId = s }));
        await db.SaveChangesAsync(ct);
        await AuditAsync(actorJson, sucursales.Length == 1 ? sucursales[0] : null, "Crear cuenta", "Cuenta bancaria", cuenta.Id,
            $"Cuenta {cuenta.Banco} · {cuenta.Numero} creada y asociada a {sucursales.Length} sucursal(es).", null,
            new { cuenta.Banco, cuenta.Nombre, cuenta.Numero, cuenta.TipoCuenta, cuenta.SaldoInicial, cuenta.Activa, sucursales }, "/bancos/cuentas/nueva", ct);
        await tx.CommitAsync(ct);
    }

    public async Task ActualizarCuentaAsync(string cuentaId, CuentaBancariaGuardar c, string? sucursalAlcance, string actorJson, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        await VerificarAlcanceCuentaAsync(cuentaId, sucursalAlcance, exclusiva: sucursalAlcance != null, ct);
        var cuenta = await db.CuentasBancarias.FirstOrDefaultAsync(x => x.Id == cuentaId, ct)
            ?? throw new InvalidOperationException("Cuenta bancaria no encontrada.");
        var previous = new { cuenta.Banco, cuenta.Nombre, cuenta.Numero, cuenta.TipoCuenta, cuenta.SaldoInicial, cuenta.Activa,
            Sucursales = await db.CuentasBancariasSucursales.Where(x => x.CuentaId == cuentaId).Select(x => x.SucursalId).ToArrayAsync(ct) };
        if (await db.CuentasBancarias.AnyAsync(x => x.Id != cuentaId && x.Banco.ToLower() == c.Banco.ToLower() && x.Numero.Trim() == c.Numero.Trim(), ct))
            throw new InvalidOperationException("Ya existe otra cuenta con ese banco y número.");
        var sucursales = c.Sucursales.Distinct().ToArray();
        if (sucursales.Length == 0 || (sucursalAlcance != null && sucursales.Any(x => x != sucursalAlcance)))
            throw new InvalidOperationException("Asocia la cuenta al menos a una sucursal autorizada.");
        var existentes = await db.Sucursales.Where(x => x.Activa && sucursales.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct);
        if (existentes.Count != sucursales.Length) throw new InvalidOperationException("Una sucursal seleccionada no existe o está inactiva.");
        cuenta.Banco = c.Banco.Trim(); cuenta.Nombre = c.Nombre.Trim(); cuenta.Titular = c.Nombre.Trim(); cuenta.Numero = c.Numero.Trim();
        cuenta.TipoCuenta = c.TipoCuenta; cuenta.SaldoInicial = c.SaldoInicial; cuenta.Activa = c.Activa; cuenta.UpdatedAt = DateTime.UtcNow;
        var asociaciones = await db.CuentasBancariasSucursales.Where(x => x.CuentaId == cuentaId).ToListAsync(ct);
        db.CuentasBancariasSucursales.RemoveRange(asociaciones);
        db.CuentasBancariasSucursales.AddRange(sucursales.Select(s => new CuentaBancariaSucursal { CuentaId = cuentaId, SucursalId = s }));
        await db.SaveChangesAsync(ct);
        await AuditAsync(actorJson, sucursalAlcance, "Actualizar cuenta", "Cuenta bancaria", cuenta.Id,
            $"Cuenta {cuenta.Banco} · {cuenta.Numero} actualizada.", previous,
            new { cuenta.Banco, cuenta.Nombre, cuenta.Numero, cuenta.TipoCuenta, cuenta.SaldoInicial, cuenta.Activa, sucursales }, "/bancos/cuentas/editar", ct);
        await tx.CommitAsync(ct);
    }

    public async Task RegistrarMovimientoAsync(MovimientoBancarioGuardar m, string? sucursalAlcance, string actorJson, CancellationToken ct)
    {
        if (!Tipos.TryGetValue(m.Tipo, out var tipo)) throw new InvalidOperationException("Tipo de movimiento inválido.");
        if (m.Monto <= 0 || decimal.Round(m.Monto, 2) != m.Monto) throw new InvalidOperationException("El monto debe ser positivo y tener máximo dos decimales.");
        if (m.Fecha > DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6))) throw new InvalidOperationException("La fecha no puede ser futura.");
        var sucursalId = sucursalAlcance ?? m.SucursalId;
        if (sucursalAlcance != null && m.SucursalId != null && m.SucursalId != sucursalAlcance)
            throw new InvalidOperationException("Sucursal no autorizada.");
        var cuenta = await db.CuentasBancarias.FirstOrDefaultAsync(x => x.Id == m.CuentaId && x.Activa, ct)
            ?? throw new InvalidOperationException("La cuenta bancaria no está activa o no existe.");
        if (sucursalId != null && !await db.CuentasBancariasSucursales.AnyAsync(x => x.CuentaId == cuenta.Id && x.SucursalId == sucursalId, ct))
            throw new InvalidOperationException("La cuenta bancaria no está asociada a esa sucursal.");
        if (sucursalId != null && !await db.Sucursales.AnyAsync(x => x.Id == sucursalId, ct)) throw new InvalidOperationException("Selecciona una sucursal válida.");
        if (m.CuentaDestinoId != null && (m.Tipo != "transferencia" || m.CuentaDestinoId == m.CuentaId))
            throw new InvalidOperationException("La cuenta destino debe ser distinta y solo se usa para transferencias.");
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var ultimoCierre = await db.CierresBancarios.Where(x => x.CuentaId == cuenta.Id).MaxAsync(x => (DateOnly?)x.Mes, ct);
        if (ultimoCierre.HasValue && m.Fecha <= ultimoCierre.Value.AddMonths(1).AddDays(-1))
            throw new InvalidOperationException($"La cuenta tiene cerrado el mes {ultimoCierre.Value:MM/yyyy}; registra el movimiento con una fecha posterior.");
        var mov = new MovimientoBancario { Id = Guid.NewGuid().ToString(), CuentaId = cuenta.Id, Fecha = m.Fecha, Naturaleza = tipo.Naturaleza,
            Tipo = m.Tipo, Descripcion = m.Descripcion.Trim(), Monto = m.Monto, Referencia = m.Referencia.Trim(),
            SucursalId = sucursalId, Origen = "manual", Estado = "Registrado", CreatedByJson = actorJson, CreatedAt = DateTime.UtcNow };
        db.MovimientosBancarios.Add(mov);
        await db.SaveChangesAsync(ct);
        if (m.Tipo == "transferencia" && m.CuentaDestinoId is not null)
        {
            var destino = await db.CuentasBancarias.FirstOrDefaultAsync(x => x.Id == m.CuentaDestinoId && x.Activa, ct)
                ?? throw new InvalidOperationException("La cuenta destino no existe o está inactiva.");
            if (sucursalId != null && !await db.CuentasBancariasSucursales.AnyAsync(x => x.CuentaId == destino.Id && x.SucursalId == sucursalId, ct))
                throw new InvalidOperationException("La cuenta destino no está asociada a esa sucursal.");
            db.MovimientosBancarios.Add(new MovimientoBancario { Id = Guid.NewGuid().ToString(), CuentaId = destino.Id, Fecha = m.Fecha, Naturaleza = "entrada",
                Tipo = "otro_ingreso", Descripcion = $"Transferencia desde {cuenta.Banco} {cuenta.Numero} · {m.Descripcion.Trim()}",
                Monto = m.Monto, Referencia = m.Referencia.Trim(), SucursalId = sucursalId, Origen = "transferencia", OrigenId = mov.Id,
                Estado = "Registrado", CreatedByJson = actorJson, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync(ct);
        }
        await AuditAsync(actorJson, sucursalId, "Registrar movimiento", "Movimiento bancario", mov.Id,
            $"{tipo.Nombre} por Q {m.Monto:0.00} en {cuenta.Banco} · {cuenta.Numero}.", null,
            new { m.Tipo, tipo.Nombre, tipo.Naturaleza, m.Fecha, m.Monto, m.Descripcion, m.Referencia,
                m.CuentaId, m.CuentaDestinoId, SucursalId = sucursalId }, "/bancos/movimientos/nuevo", ct);
        await tx.CommitAsync(ct);
    }

    public async Task AnularMovimientoAsync(string movimientoId, string motivo, string? sucursalAlcance, string actorJson, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(motivo) || motivo.Trim().Length > 300) throw new InvalidOperationException("Indica un motivo de hasta 300 caracteres.");
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var movimiento = await db.MovimientosBancarios.FirstOrDefaultAsync(x => x.Id == movimientoId, ct)
            ?? throw new InvalidOperationException("Movimiento no encontrado.");
        await VerificarAlcanceCuentaAsync(movimiento.CuentaId, sucursalAlcance, false, ct);
        if (sucursalAlcance != null && movimiento.SucursalId != null && movimiento.SucursalId != sucursalAlcance)
            throw new InvalidOperationException("Ese movimiento está fuera de la sucursal actual.");
        if (movimiento.Estado != "Registrado") throw new InvalidOperationException("El movimiento ya está anulado.");
        if (movimiento.Origen != "manual") throw new InvalidOperationException("Este movimiento viene de otro módulo; anúlalo desde el registro que lo originó.");
        var ultimoCierre = await db.CierresBancarios.Where(x => x.CuentaId == movimiento.CuentaId).MaxAsync(x => (DateOnly?)x.Mes, ct);
        if (ultimoCierre.HasValue && movimiento.Fecha <= ultimoCierre.Value.AddMonths(1).AddDays(-1))
            throw new InvalidOperationException("El movimiento pertenece a un mes conciliado y no se puede anular.");
        var previous = new { movimiento.Estado, movimiento.Tipo, movimiento.Monto, movimiento.CuentaId, movimiento.SucursalId };
        movimiento.Estado = "Anulado"; movimiento.AnuladoPorJson = actorJson; movimiento.AnuladoAt = DateTime.UtcNow; movimiento.AnuladoMotivo = motivo.Trim();
        var counterpartCount = 0;
        if (movimiento.Tipo == "transferencia")
        {
            var contrapartidas = await db.MovimientosBancarios.Where(x => x.Origen == "transferencia" && x.OrigenId == movimiento.Id && x.Estado == "Registrado").ToListAsync(ct);
            counterpartCount = contrapartidas.Count;
            foreach (var contraparte in contrapartidas)
            {
                contraparte.Estado = "Anulado"; contraparte.AnuladoPorJson = actorJson; contraparte.AnuladoAt = DateTime.UtcNow;
                contraparte.AnuladoMotivo = motivo.Trim();
            }
        }
        await db.SaveChangesAsync(ct);
        await AuditAsync(actorJson, movimiento.SucursalId, "Anular movimiento", "Movimiento bancario", movimiento.Id,
            $"Movimiento anulado: {motivo.Trim()}", previous,
            new { estado = "Anulado", motivo = motivo.Trim(), contrapartidasAnuladas = counterpartCount }, "/bancos/movimientos/anular", ct);
        await tx.CommitAsync(ct);
    }

    public async Task<CierreBancarioPreview> PrevisualizarCierreAsync(string cuentaId, DateOnly mes, string? sucursalAlcance, CancellationToken ct)
    {
        await VerificarAlcanceCuentaAsync(cuentaId, sucursalAlcance, exclusiva: sucursalAlcance != null, ct);
        var fin = mes.AddMonths(1).AddDays(-1);
        var saldo = await SaldoEnFechaAsync(cuentaId, fin, ct);
        var movimientos = await db.MovimientosBancarios.CountAsync(x => x.CuentaId == cuentaId && x.Estado == "Registrado" && x.Fecha >= mes && x.Fecha <= fin, ct);
        var ultimo = await db.CierresBancarios.Where(x => x.CuentaId == cuentaId).MaxAsync(x => (DateOnly?)x.Mes, ct);
        var cerrado = await db.CierresBancarios.AnyAsync(x => x.CuentaId == cuentaId && x.Mes == mes, ct);
        return new CierreBancarioPreview(saldo, movimientos, ultimo, cerrado);
    }

    public async Task CerrarMesAsync(string cuentaId, DateOnly mes, decimal saldoBanco, string observacion,
        string? sucursalAlcance, string actorJson, CancellationToken ct)
    {
        if (mes.Day != 1) throw new InvalidOperationException("El mes de cierre no es válido.");
        var fin = mes.AddMonths(1).AddDays(-1);
        if (fin >= DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6))) throw new InvalidOperationException("Solo se pueden cerrar meses que ya terminaron.");
        if (saldoBanco is < -999999999999.99m or > 999999999999.99m || decimal.Round(saldoBanco, 2) != saldoBanco)
            throw new InvalidOperationException("El saldo según el banco debe tener máximo dos decimales.");
        if (observacion.Length > 500) throw new InvalidOperationException("La observación no puede superar 500 caracteres.");
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        await VerificarAlcanceCuentaAsync(cuentaId, sucursalAlcance, exclusiva: sucursalAlcance != null, ct);
        var ultimo = await db.CierresBancarios.Where(x => x.CuentaId == cuentaId).MaxAsync(x => (DateOnly?)x.Mes, ct);
        if (ultimo.HasValue && mes <= ultimo.Value) throw new InvalidOperationException($"El mes ya está cerrado o es anterior al último cierre ({ultimo:MM/yyyy}).");
        var saldoSistema = await SaldoEnFechaAsync(cuentaId, fin, ct);
        var diferencia = decimal.Round(saldoBanco - saldoSistema, 2);
        if (diferencia != 0 && string.IsNullOrWhiteSpace(observacion))
            throw new InvalidOperationException("Hay una diferencia. Explica el motivo en la observación para registrar el ajuste.");
        MovimientoBancario? ajuste = null;
        if (diferencia != 0)
        {
            ajuste = new MovimientoBancario { Id = Guid.NewGuid().ToString(), CuentaId = cuentaId, Fecha = fin, Naturaleza = diferencia > 0 ? "entrada" : "salida",
                Tipo = diferencia > 0 ? "otro_ingreso" : "otro_egreso", Descripcion = $"Ajuste de cierre bancario {mes:yyyy-MM} · {observacion.Trim()}",
                Monto = Math.Abs(diferencia), SucursalId = sucursalAlcance, Origen = "cierre_bancario", Estado = "Registrado",
                CreatedByJson = actorJson, CreatedAt = DateTime.UtcNow };
            db.MovimientosBancarios.Add(ajuste);
            await db.SaveChangesAsync(ct);
        }
        var cierre = new CierreBancarioMes { Id = Guid.NewGuid().ToString(), CuentaId = cuentaId, Mes = mes, SaldoSistema = saldoSistema,
            SaldoBanco = saldoBanco, Diferencia = diferencia, Observacion = observacion.Trim(),
            AjusteMovimientoId = ajuste?.Id, CreatedByJson = actorJson, CreatedAt = DateTime.UtcNow };
        db.CierresBancarios.Add(cierre);
        await db.SaveChangesAsync(ct);
        if (ajuste is not null) { ajuste.OrigenId = cierre.Id; await db.SaveChangesAsync(ct); }
        await AuditAsync(actorJson, sucursalAlcance, "Conciliar mes", "Cierre bancario", cierre.Id,
            $"Cierre {mes:MM/yyyy}: sistema Q {saldoSistema:0.00}, banco Q {saldoBanco:0.00}, diferencia Q {diferencia:0.00}.", null,
            new { cuentaId, mes, saldoSistema, saldoBanco, diferencia, observacion = observacion.Trim(), ajusteMovimientoId = ajuste?.Id }, "/bancos/cierres", ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<CierreBancarioResumen>> ListarCierresAsync(string? cuentaId, string? sucursalAlcance, CancellationToken ct)
    {
        var query = from cierre in db.CierresBancarios.AsNoTracking()
            join cuenta in db.CuentasBancarias.AsNoTracking() on cierre.CuentaId equals cuenta.Id
            select new { Cierre = cierre, Cuenta = cuenta };
        if (!string.IsNullOrWhiteSpace(cuentaId)) query = query.Where(x => x.Cierre.CuentaId == cuentaId);
        if (sucursalAlcance != null) query = query.Where(x => db.CuentasBancariasSucursales.Any(s => s.CuentaId == x.Cierre.CuentaId && s.SucursalId == sucursalAlcance));
        var rows = await query.OrderByDescending(x => x.Cierre.Mes).ThenBy(x => x.Cuenta.Banco).ThenBy(x => x.Cuenta.Numero)
            .Select(x => new { x.Cierre, CuentaBanco = x.Cuenta.Banco, x.Cuenta.Numero, x.Cuenta.Nombre, x.Cuenta.Titular })
            .ToListAsync(ct);
        return rows.Select(x => new CierreBancarioResumen(x.Cierre.Id, x.Cierre.CuentaId,
            $"{x.CuentaBanco} · {x.Numero}{(string.IsNullOrWhiteSpace(x.Nombre) ? "" : " · " + x.Nombre)}",
            x.Cierre.Mes, x.Cierre.SaldoSistema, x.Cierre.SaldoBanco, x.Cierre.Diferencia,
            x.Cierre.Observacion, x.Cierre.CreatedAt)).ToArray();
    }

    private async Task<decimal> SaldoEnFechaAsync(string cuentaId, DateOnly fecha, CancellationToken ct)
    {
        var saldoInicial = await db.CuentasBancarias.AsNoTracking().Where(x => x.Id == cuentaId)
            .Select(x => (decimal?)x.SaldoInicial).SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Cuenta bancaria no encontrada.");
        var entradas = await db.MovimientosBancarios.AsNoTracking().Where(x => x.CuentaId == cuentaId && x.Estado == "Registrado" && x.Fecha <= fecha && x.Naturaleza == "entrada").SumAsync(x => (decimal?)x.Monto, ct) ?? 0;
        var salidas = await db.MovimientosBancarios.AsNoTracking().Where(x => x.CuentaId == cuentaId && x.Estado == "Registrado" && x.Fecha <= fecha && x.Naturaleza == "salida").SumAsync(x => (decimal?)x.Monto, ct) ?? 0;
        return decimal.Round(saldoInicial + entradas - salidas, 2);
    }

    private async Task VerificarAlcanceCuentaAsync(string cuentaId, string? sucursalAlcance, bool exclusiva, CancellationToken ct)
    {
        if (!await db.CuentasBancarias.AnyAsync(x => x.Id == cuentaId, ct)) throw new InvalidOperationException("Cuenta bancaria no encontrada.");
        if (sucursalAlcance is null) return;
        var sucursales = await db.CuentasBancariasSucursales.AsNoTracking().Where(x => x.CuentaId == cuentaId).Select(x => x.SucursalId).ToListAsync(ct);
        if (!sucursales.Contains(sucursalAlcance)) throw new InvalidOperationException("La cuenta no está asociada a la sucursal actual.");
        if (exclusiva && sucursales.Any(x => x != sucursalAlcance))
            throw new InvalidOperationException("Esta cuenta es compartida con otras sucursales. Adminístrala desde Todas las sucursales.");
    }

    private async Task AuditAsync(string actorJson,string? sucursalId,string action,string entity,string entityId,string description,
        object? previous,object? current,string route,CancellationToken ct)
    {
        using var actor=JsonDocument.Parse(string.IsNullOrWhiteSpace(actorJson)?"{}":actorJson);
        var root=actor.RootElement;
        string? Value(string name)=>root.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid=Value("uid"),UsuarioNombre=Value("username")??"",Rol=Value("role"),SucursalId=sucursalId,
            Modulo="Bancos",Accion=action,Entidad=entity,EntidadId=entityId,Descripcion=description,Resultado="Exitoso",
            DatosAnteriores=previous is null?null:JsonSerializer.Serialize(previous),DatosNuevos=JsonSerializer.Serialize(current),
            Ruta=route,Ip=Value("ip")
        });
        await db.SaveChangesAsync(ct);
    }
}
