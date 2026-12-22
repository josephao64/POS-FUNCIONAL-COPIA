using System.Data;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

/// <summary>
/// Saldo inicial de las cuentas de sucursales con Bodega Central.
/// Deuda: cargo sin traslado ni recepción ni vencimiento, que admite abonos, ajustes y compensaciones como cualquier cargo.
/// A favor: crédito disponible que la compensación automática aplica a los cargos de la sucursal.
/// No genera movimientos de inventario ni modifica costos. Solo el superadministrador registra, corrige o anula.
/// </summary>
public sealed partial class BodegaCentralRepository
{
    private static string ValidarTipoSaldoInicial(string? tipo) => tipo is "Deuda" or "AFavor"
        ? tipo : throw new InvalidOperationException("Indica si el saldo inicial es deuda de la sucursal o saldo a favor.");

    private static void ValidarMontoSaldoInicial(decimal monto)
    {
        if (monto <= 0m || monto > ReglasBodegaCentral.MaximoMonto || decimal.Round(monto, 2) != monto)
            throw new InvalidOperationException("El monto debe ser mayor a cero con hasta dos decimales.");
    }

    private static void ValidarFechaCorte(DateOnly fecha)
    {
        if (fecha > FechaOperativa.Hoy)
            throw new InvalidOperationException("La fecha de corte no puede ser futura.");
    }

    private static string ValidarObservaciones(string? observaciones)
    {
        var texto = (observaciones ?? "").Trim();
        return texto.Length <= 500 ? texto : throw new InvalidOperationException("Las observaciones admiten hasta 500 caracteres.");
    }

    private static string ValidarMotivoSaldoInicial(string? motivo)
    {
        var texto = (motivo ?? "").Trim();
        return texto.Length is >= 1 and <= 300 ? texto : throw new InvalidOperationException("Indica un motivo de hasta 300 caracteres.");
    }

    private Task RegistrarEventoSaldoInicialAsync(string saldoId, string tipo, decimal anterior, decimal nuevo, string? cargoId, string detalle, string actorUid, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO inventario_credito_saldo_inicial_eventos(saldo_inicial_id,tipo,monto_anterior,monto_nuevo,cargo_id,detalle,actor_uid)
            VALUES ({saldoId},{tipo},{anterior},{nuevo},{cargoId},{detalle},{actorUid})
            """, ct);

    public Task<string> RegistrarSaldoInicialAsync(RegistrarSaldoInicialDatos datos, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(() => RegistrarSaldoInicialTxAsync(datos, actor, ct), ct);

    private async Task<string> RegistrarSaldoInicialTxAsync(RegistrarSaldoInicialDatos datos, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirSuperadmin(actor, "registrar saldos iniciales de cuentas de sucursales");
        if (datos.OperacionId == Guid.Empty) throw new InvalidOperationException("Identificador de operación inválido.");
        var operacion = datos.OperacionId.ToString("D");
        var tipo = ValidarTipoSaldoInicial(datos.Tipo);
        ValidarMontoSaldoInicial(datos.Monto);
        ValidarFechaCorte(datos.FechaCorte);
        var observaciones = ValidarObservaciones(datos.Observaciones);
        await ValidarSucursalActivaAsync(datos.SucursalId, ct);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var previo = await db.CreditoSaldosIniciales.AsNoTracking().SingleOrDefaultAsync(x => x.OperacionId == operacion, ct);
        if (previo is not null)
        {
            if (previo.SucursalId != datos.SucursalId || previo.Tipo != tipo || previo.Monto != datos.Monto)
                throw new InvalidOperationException("Este identificador de operación ya se usó con otros datos.");
            return previo.Id;
        }
        if (await db.CreditoSaldosIniciales.AnyAsync(x => x.SucursalId == datos.SucursalId && x.Estado == "Activo", ct))
            throw new InvalidOperationException("La sucursal ya tiene un saldo inicial activo. Corrígelo o anúlalo antes de registrar otro.");

        var now = DateTime.UtcNow;
        InventarioCreditoCargo? cargo = null;
        if (tipo == "Deuda")
        {
            cargo = new InventarioCreditoCargo
            {
                Id = Guid.NewGuid().ToString("N"), SucursalId = datos.SucursalId, TrasladoId = null, RecepcionId = null,
                Folio = $"SALDO-INICIAL-{datos.FechaCorte:yyyyMMdd}", Fecha = datos.FechaCorte, FechaVencimiento = null,
                MontoOriginal = datos.Monto, MontoAjustado = 0m, MontoAbonado = 0m, Estado = "Pendiente",
                ActorUid = actor.Uid, CreatedAt = now, UpdatedAt = now
            };
            db.CreditoInternoCargos.Add(cargo);
            await db.SaveChangesAsync(ct); // El saldo inicial referencia al cargo.
        }
        var saldo = new InventarioCreditoSaldoInicial
        {
            Id = Guid.NewGuid().ToString("N"), SucursalId = datos.SucursalId, OperacionId = operacion, Tipo = tipo,
            Monto = datos.Monto, FechaCorte = datos.FechaCorte, Observaciones = observaciones, CargoId = cargo?.Id,
            Disponible = tipo == "AFavor" ? datos.Monto : 0m, Estado = "Activo", ActorUid = actor.Uid, Creado = now
        };
        db.CreditoSaldosIniciales.Add(saldo);
        await db.SaveChangesAsync(ct);
        await RegistrarEventoSaldoInicialAsync(saldo.Id, "Registro", 0m, saldo.Monto, cargo?.Id, observaciones, actor.Uid, ct);
        AddAudit("Registrar saldo inicial de sucursal", "InventarioCreditoSaldoInicial", saldo.Id, actor,
            $"Saldo inicial {(tipo == "Deuda" ? "deudor" : "a favor")} Q {datos.Monto:0.00} de la sucursal {datos.SucursalId} al {datos.FechaCorte:dd/MM/yyyy}",
            new { saldo.Id, datos.SucursalId, tipo, datos.Monto, datos.FechaCorte, observaciones, CargoId = cargo?.Id }, RutaCentral);
        await db.SaveChangesAsync(ct);

        // Aplica de inmediato los créditos disponibles (devoluciones o este saldo a favor) a los cargos pendientes.
        await CompensarAsync(datos.SucursalId, actor, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return saldo.Id;
    }

    public Task CorregirSaldoInicialAsync(CorregirSaldoInicialDatos datos, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(async () => { await CorregirSaldoInicialTxAsync(datos, actor, ct); return true; }, ct);

    private async Task CorregirSaldoInicialTxAsync(CorregirSaldoInicialDatos datos, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirSuperadmin(actor, "corregir saldos iniciales de cuentas de sucursales");
        ValidarMontoSaldoInicial(datos.Monto);
        ValidarFechaCorte(datos.FechaCorte);
        var observaciones = ValidarObservaciones(datos.Observaciones);
        var motivo = ValidarMotivoSaldoInicial(datos.Motivo);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var saldo = await db.CreditoSaldosIniciales
            .FromSqlInterpolated($"SELECT * FROM inventario_credito_saldos_iniciales WHERE id={datos.Id} FOR UPDATE")
            .SingleOrDefaultAsync(ct) ?? throw new InvalidOperationException("El saldo inicial no existe.");
        if (saldo.Estado != "Activo") throw new InvalidOperationException("El saldo inicial está anulado.");

        var anterior = new { saldo.Monto, saldo.FechaCorte, saldo.Observaciones, saldo.Disponible };
        var delta = decimal.Round(datos.Monto - saldo.Monto, 2, MidpointRounding.AwayFromZero);
        var now = DateTime.UtcNow;
        if (saldo.Tipo == "Deuda")
        {
            var cargo = await db.CreditoInternoCargos
                .FromSqlInterpolated($"SELECT * FROM inventario_credito_cargos WHERE id={saldo.CargoId} FOR UPDATE").SingleAsync(ct);
            if (delta != 0m)
            {
                var saldoCargo = decimal.Round(cargo.MontoOriginal + cargo.MontoAjustado + delta - cargo.MontoAbonado, 2, MidpointRounding.AwayFromZero);
                if (saldoCargo < 0m)
                    throw new InvalidOperationException($"El nuevo monto es menor que lo ya abonado o compensado. Monto mínimo: Q {datos.Monto - saldoCargo:0.00}.");
                cargo.MontoAjustado = decimal.Round(cargo.MontoAjustado + delta, 2, MidpointRounding.AwayFromZero);
                cargo.Estado = ReglasBodegaCentral.CalcularEstadoCargoCredito(cargo.MontoOriginal, cargo.MontoAjustado, cargo.MontoAbonado);
                db.CreditoInternoAjustes.Add(new InventarioCreditoAjuste
                {
                    Id = Guid.NewGuid().ToString("N"), CargoId = cargo.Id, SucursalId = cargo.SucursalId,
                    OperacionId = Guid.NewGuid().ToString("D"), Tipo = "Correccion", Monto = delta,
                    Motivo = $"Corrección de saldo inicial: {motivo}", ActorUid = actor.Uid, CreatedAt = now
                });
            }
            cargo.Fecha = datos.FechaCorte;
            cargo.UpdatedAt = now;
        }
        else
        {
            var aplicado = decimal.Round(saldo.Monto - saldo.Disponible, 2, MidpointRounding.AwayFromZero);
            if (datos.Monto < aplicado)
                throw new InvalidOperationException($"Ya se aplicaron Q {aplicado:0.00} de este saldo a favor; el monto no puede ser menor.");
            saldo.Disponible = decimal.Round(datos.Monto - aplicado, 2, MidpointRounding.AwayFromZero);
        }
        saldo.Monto = datos.Monto;
        saldo.FechaCorte = datos.FechaCorte;
        saldo.Observaciones = observaciones;
        saldo.CorregidoPorUid = actor.Uid;
        saldo.CorregidoAt = now;

        await db.SaveChangesAsync(ct);
        await RegistrarEventoSaldoInicialAsync(saldo.Id, "Correccion", anterior.Monto, saldo.Monto, saldo.CargoId,
            $"{motivo} (fecha de corte {anterior.FechaCorte:dd/MM/yyyy} → {saldo.FechaCorte:dd/MM/yyyy})", actor.Uid, ct);
        AddAudit("Corregir saldo inicial de sucursal", "InventarioCreditoSaldoInicial", saldo.Id, actor,
            $"Saldo inicial Q {anterior.Monto:0.00} → Q {saldo.Monto:0.00}. {motivo}",
            new { saldo.Id, saldo.SucursalId, saldo.Tipo, anterior, nuevo = new { saldo.Monto, saldo.FechaCorte, saldo.Observaciones, saldo.Disponible }, motivo }, RutaCentral);
        await db.SaveChangesAsync(ct);
        if (delta > 0m)
        {
            await CompensarAsync(saldo.SucursalId, actor, ct);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public Task AnularSaldoInicialAsync(string id, string motivo, ActorInventario actor, CancellationToken ct) =>
        EjecutarConReintentoAsync(async () => { await AnularSaldoInicialTxAsync(id, motivo, actor, ct); return true; }, ct);

    private async Task AnularSaldoInicialTxAsync(string id, string motivoEntrada, ActorInventario actor, CancellationToken ct)
    {
        ReglasBodegaCentral.ExigirSuperadmin(actor, "anular saldos iniciales de cuentas de sucursales");
        var motivo = ValidarMotivoSaldoInicial(motivoEntrada);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var saldo = await db.CreditoSaldosIniciales
            .FromSqlInterpolated($"SELECT * FROM inventario_credito_saldos_iniciales WHERE id={id} FOR UPDATE")
            .SingleOrDefaultAsync(ct) ?? throw new InvalidOperationException("El saldo inicial no existe.");
        if (saldo.Estado != "Activo") throw new InvalidOperationException("El saldo inicial ya está anulado.");

        var now = DateTime.UtcNow;
        if (saldo.Tipo == "Deuda")
        {
            var cargo = await db.CreditoInternoCargos
                .FromSqlInterpolated($"SELECT * FROM inventario_credito_cargos WHERE id={saldo.CargoId} FOR UPDATE").SingleAsync(ct);
            if (cargo.MontoAbonado > 0m)
                throw new InvalidOperationException("El saldo inicial tiene abonos aplicados. Anula primero esos abonos.");
            if (await db.CreditoInternoAjustes.AnyAsync(j => j.CargoId == cargo.Id && (j.Tipo == "Devolucion" || j.Tipo == "SaldoInicial"), ct))
                throw new InvalidOperationException("El saldo inicial ya recibió compensaciones por devoluciones. Corrige el monto en lugar de anularlo.");
            var neto = decimal.Round(cargo.MontoOriginal + cargo.MontoAjustado, 2, MidpointRounding.AwayFromZero);
            if (neto > 0m)
            {
                cargo.MontoAjustado = decimal.Round(cargo.MontoAjustado - neto, 2, MidpointRounding.AwayFromZero);
                db.CreditoInternoAjustes.Add(new InventarioCreditoAjuste
                {
                    Id = Guid.NewGuid().ToString("N"), CargoId = cargo.Id, SucursalId = cargo.SucursalId,
                    OperacionId = Guid.NewGuid().ToString("D"), Tipo = "Anulacion", Monto = -neto,
                    Motivo = $"Anulación de saldo inicial: {motivo}", ActorUid = actor.Uid, CreatedAt = now
                });
            }
            cargo.Estado = ReglasBodegaCentral.CalcularEstadoCargoCredito(cargo.MontoOriginal, cargo.MontoAjustado, cargo.MontoAbonado, anulado: true);
            cargo.UpdatedAt = now;
        }
        else
        {
            if (saldo.Disponible < saldo.Monto)
                throw new InvalidOperationException($"Ya se aplicaron Q {saldo.Monto - saldo.Disponible:0.00} de este saldo a favor. Corrige el monto al importe aplicado en lugar de anularlo.");
            saldo.Disponible = 0m;
        }
        saldo.Estado = "Anulado";
        saldo.AnuladoPor = actor.Uid;
        saldo.AnuladoAt = now;
        saldo.MotivoAnulacion = motivo;

        await db.SaveChangesAsync(ct);
        await RegistrarEventoSaldoInicialAsync(saldo.Id, "Anulacion", saldo.Monto, 0m, saldo.CargoId, motivo, actor.Uid, ct);
        AddAudit("Anular saldo inicial de sucursal", "InventarioCreditoSaldoInicial", saldo.Id, actor,
            $"Anulación de saldo inicial Q {saldo.Monto:0.00} de la sucursal {saldo.SucursalId}. {motivo}",
            new { saldo.Id, saldo.SucursalId, saldo.Tipo, saldo.Monto, saldo.FechaCorte, saldo.CargoId, motivo }, RutaCentral);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Aplica el saldo inicial a favor disponible a los cargos pendientes ya bloqueados por la compensación.</summary>
    private async Task CompensarSaldoInicialAFavorAsync(string sucursal, List<InventarioCreditoCargo> cargos, ActorInventario actor, string? preferido, CancellationToken ct)
    {
        var favores = await db.CreditoSaldosIniciales.FromSqlInterpolated($"""
            SELECT * FROM inventario_credito_saldos_iniciales
            WHERE sucursal_id={sucursal} AND tipo='AFavor' AND estado='Activo' AND disponible>0 FOR UPDATE
            """).ToListAsync(ct);
        foreach (var favor in favores)
        {
            foreach (var cargo in cargos.OrderByDescending(x => x.TrasladoId == preferido))
            {
                var aplicar = Math.Min(favor.Disponible, cargo.SaldoPendiente);
                if (aplicar <= 0m) continue;
                var antes = favor.Disponible;
                favor.Disponible = decimal.Round(favor.Disponible - aplicar, 2, MidpointRounding.AwayFromZero);
                cargo.MontoAjustado = decimal.Round(cargo.MontoAjustado - aplicar, 2, MidpointRounding.AwayFromZero);
                cargo.Estado = ReglasBodegaCentral.CalcularEstadoCargoCredito(cargo.MontoOriginal, cargo.MontoAjustado, cargo.MontoAbonado);
                cargo.UpdatedAt = DateTime.UtcNow;
                db.CreditoInternoAjustes.Add(new InventarioCreditoAjuste
                {
                    Id = Guid.NewGuid().ToString("N"), CargoId = cargo.Id, SucursalId = sucursal,
                    OperacionId = Guid.NewGuid().ToString("D"), Tipo = "SaldoInicial", Monto = -aplicar,
                    Motivo = $"Compensación con saldo inicial a favor al {favor.FechaCorte:dd/MM/yyyy}", ActorUid = actor.Uid, CreatedAt = cargo.UpdatedAt
                });
                await RegistrarEventoSaldoInicialAsync(favor.Id, "Compensacion", antes, favor.Disponible, cargo.Id,
                    $"Aplicado Q {aplicar:0.00} al cargo {cargo.Folio}", actor.Uid, ct);
                AddAudit("Compensar saldo inicial a favor", "InventarioCreditoCargo", cargo.Id, actor, $"Compensación Q {aplicar:N2} con saldo inicial a favor",
                    new { favor.Id, sucursal, aplicar, disponible = favor.Disponible }, RutaCentral);
                if (favor.Disponible == 0m) break;
            }
        }
    }
}
