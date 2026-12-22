using System.Data;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class LiquidacionesRepository(ControlOperativoDbContext db) : ILiquidacionesRepository
{
    private static readonly HashSet<string> Tipos = ["deposito", "duena", "proveedor", "otro", "reserva", "caja_fuerte"];
    private static readonly HashSet<string> Formas = ["Efectivo", "Transferencia", "Cheque", "Tarjeta"];

    public async Task<IReadOnlyList<LiquidacionCierreResumen>> EstadosAsync(string sucursalId, DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        if (hasta < desde) throw new InvalidOperationException("El periodo de fechas no es válido.");
        var query = db.EstadosLiquidacionCierre.AsNoTracking().Where(x => x.Fecha >= desde && x.Fecha <= hasta);
        if (sucursalId != "all") query = query.Where(x => x.SucursalId == sucursalId);
        return await query.OrderByDescending(x => x.Fecha).ThenBy(x => x.Username)
            .Select(x => new LiquidacionCierreResumen(x.CierreId, x.SucursalId, x.Fecha, x.TurnoId, x.Username,
                x.Efectivo, x.Aplicado, x.Pendiente, x.EstadoLiquidacion)).ToListAsync(ct);
    }

    public async Task<ReporteLiquidacion> ReporteAsync(string sucursalId, DateOnly desde, DateOnly hasta, string? estado, string? cajero, CancellationToken ct)
    {
        if (hasta < desde) throw new InvalidOperationException("El periodo de fechas no es válido.");
        var baseQuery = from c in db.CierresCaja.AsNoTracking()
            join s in db.Sucursales.AsNoTracking() on c.SucursalId equals s.Id
            join v in db.EstadosLiquidacionCierre.AsNoTracking() on c.Id equals v.CierreId
            where c.Fecha >= desde && c.Fecha <= hasta
            select new { Cierre = c, Sucursal = s.Nombre, Estado = v };
        if (sucursalId != "all") baseQuery = baseQuery.Where(x => x.Cierre.SucursalId == sucursalId);
        var cajeros = await baseQuery.Select(x => x.Cierre.Username).Distinct().OrderBy(x => x).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(cajero)) baseQuery = baseQuery.Where(x => x.Cierre.Username == cajero);
        if (!string.IsNullOrWhiteSpace(estado)) baseQuery = baseQuery.Where(x => x.Estado.EstadoLiquidacion == estado);
        var closes = await baseQuery.OrderBy(x => x.Cierre.Fecha).ThenBy(x => x.Sucursal).ThenBy(x => x.Cierre.TurnoId).ToListAsync(ct);
        var ids = closes.Select(x => x.Cierre.Id).ToArray();
        var payments = ids.Length == 0 ? new List<LiquidacionReporteData>() : await db.Liquidaciones.AsNoTracking().Where(x => ids.Contains(x.CierreId) && x.Estado == "Registrado")
            .OrderBy(x => x.FechaAt).Select(x => new LiquidacionReporteData(x.Id, x.CierreId, x.Tipo, x.Monto, x.FechaAt, x.Banco, x.Referencia, x.Recibio,
                x.Beneficiario, x.TipoPago, x.Descripcion, x.DetalleJson, x.CreatedByJson)).ToListAsync(ct);
        var grouped = payments.GroupBy(x => x.CierreId).ToDictionary(x => x.Key, x => x.ToArray());
        var details = new List<ReporteCierreLiquidacion>();
        foreach (var row in closes)
        {
            var close = row.Cierre; var status = row.Estado;
            using var totalsDoc = ParseJson(close.TotalesJson);
            using var reportDoc = ParseJson(close.ArqueoJson);
            using var systemDoc = ParseJson(close.CierreJson);
            using var expensesDoc = ParseJson(close.GastosJson);
            var totals = totalsDoc.RootElement; var report = FirstElement(reportDoc.RootElement); var system = FirstElement(systemDoc.RootElement);
            var systemCash = Number(system, "efectivo"); var systemCard = Number(system, "tarjeta"); var systemDelivery = Number(system, "pedidosYa");
            var salesSource = systemCash.HasValue ? "sistema" : "reportado";
            var salesCash = systemCash ?? Number(totals, "ventasEfectivoReportadas") ?? Number(totals, "efectivoContado") ?? Number(report, "efectivoManual") ?? 0;
            var salesCard = systemCard ?? Number(totals, "tarjetaReportada") ?? Number(report, "tarjeta") ?? 0;
            var salesDelivery = systemDelivery ?? Number(totals, "pedidosYaReportado") ?? Number(report, "pedidosYa") ?? 0;
            var purchases = (Number(totals, "comprasContado") ?? 0) + (Number(totals, "comprasCredito") ?? 0);
            var expenseTotal = Number(totals, "totalGastos") ?? ArraySum(expensesDoc.RootElement, "cantidad");
            var expectedCash = Number(totals, "efectivoEsperado");
            var difference = Number(totals, "diferenciaCaja");
            var fel = Number(report, "totalFel");
            var movements = (grouped.GetValueOrDefault(close.Id) ?? []).Select(x => new ReporteMovimientoLiquidacion(x.FechaAt,
                x.Tipo, NombreTipo(x.Tipo), DetalleLiquidacion(x.Tipo, x.Banco, x.Referencia, x.Recibio, x.Beneficiario, x.TipoPago, x.Descripcion, x.DetalleJson),
                x.Monto, JsonString(x.CreatedByJson, "username"))).ToArray();
            details.Add(new ReporteCierreLiquidacion(close.Id, close.Fecha, row.Sucursal, close.SucursalId, close.TurnoId,
                close.Username, close.CierreAt, salesCash, salesCard, salesDelivery, fel, salesSource, purchases, expenseTotal,
                expectedCash, Number(totals, "efectivoContado") ?? status.Efectivo, difference, status.Efectivo, status.Aplicado, status.Pendiente, status.EstadoLiquidacion, movements));
        }
        var summary = BuildSummary(details, payments);
        var byBranch = details.GroupBy(x => new { x.SucursalId, x.Sucursal }).OrderBy(x => x.Key.Sucursal, StringComparer.CurrentCultureIgnoreCase)
            .Select(group =>
            {
                var branchDetails = group.ToArray();
                var closeIds = branchDetails.Select(x => x.CierreId).ToHashSet(StringComparer.Ordinal);
                return new ReporteLiquidacionSucursal(group.Key.SucursalId, group.Key.Sucursal,
                    BuildSummary(branchDetails, payments.Where(p => closeIds.Contains(p.CierreId))));
            }).ToArray();
        return new ReporteLiquidacion(desde, hasta, summary, details, cajeros, byBranch);
    }

    private static ReporteLiquidacionResumen BuildSummary(IReadOnlyCollection<ReporteCierreLiquidacion> details,
        IEnumerable<LiquidacionReporteData> payments)
    {
        decimal Sum(Func<ReporteCierreLiquidacion, decimal> selector) => decimal.Round(details.Sum(selector), 2);
        var movements = payments.GroupBy(x => x.Tipo).ToDictionary(x => x.Key, x => x.Sum(p => p.Monto));
        var summary = new ReporteLiquidacionResumen(details.Count, Sum(x => x.VentasEfectivo), Sum(x => x.VentasTarjeta), Sum(x => x.VentasPedidosYa),
            Sum(x => x.Compras), Sum(x => x.Gastos), Sum(x => x.EfectivoReportado),
            decimal.Round(movements.GetValueOrDefault("deposito"), 2), decimal.Round(movements.GetValueOrDefault("duena"), 2),
            decimal.Round(movements.GetValueOrDefault("proveedor"), 2),
            decimal.Round(movements.GetValueOrDefault("otro") + movements.GetValueOrDefault("caja_fuerte"), 2),
            decimal.Round(movements.GetValueOrDefault("reserva"), 2), Sum(x => Math.Max(0, x.Pendiente)),
            decimal.Round(details.Sum(x => x.Diferencia is < 0 ? -x.Diferencia.Value : 0), 2),
            decimal.Round(details.Sum(x => x.Diferencia is > 0 ? x.Diferencia.Value : 0), 2), 0);
        return summary with { VentasTotales = decimal.Round(summary.VentasEfectivo + summary.VentasTarjeta + summary.VentasPedidosYa, 2) };
    }

    public async Task<LiquidacionCierreDetalle?> CierreAsync(string cierreId, string sucursalAlcance, CancellationToken ct)
    {
        var status = await db.EstadosLiquidacionCierre.AsNoTracking().SingleOrDefaultAsync(x => x.CierreId == cierreId, ct);
        if (status is null) return null;
        EnsureScope(status.SucursalId, sucursalAlcance);
        var items = await db.Liquidaciones.AsNoTracking().Where(x => x.CierreId == cierreId).OrderBy(x => x.FechaAt).ThenBy(x => x.CreatedAt)
            .Select(x => new LiquidacionItem(x.Id, x.Tipo, x.Monto, x.FechaAt,
                x.Tipo == "deposito" ? (x.Banco + " " + x.Referencia).Trim() : x.Tipo == "duena" ? x.Recibio :
                x.Tipo == "proveedor" ? x.Beneficiario : x.Tipo == "otro" ? (x.Beneficiario + " · " + x.TipoPago + " · " + x.Descripcion).Trim(' ', '·') :
                x.Tipo == "caja_fuerte" ? "Caja fuerte" : "Próxima apertura",
                x.FormaPago ?? "", x.Estado, x.CreatedByJson, x.AnuladoMotivo)).ToListAsync(ct);
        var facturas = await db.CuentasPorPagarResumen.AsNoTracking().Where(x => x.SucursalId == status.SucursalId && x.Saldo > 0)
            .OrderBy(x => x.Fecha).Select(x => new FacturaLiquidacionItem(x.Id, x.ProveedorId ?? "", x.Proveedor, x.Referencia, x.Saldo)).ToListAsync(ct);
        var cuentas = await (from a in db.CuentasBancarias.AsNoTracking()
            join rel in db.CuentasBancariasSucursales.AsNoTracking() on a.Id equals rel.CuentaId
            where rel.SucursalId == status.SucursalId && a.Activa
            orderby a.Banco, a.Numero
            select new CuentaLiquidacionItem(a.Id, a.Nombre, a.Banco, a.Numero)).ToListAsync(ct);
        var proveedores = await db.Proveedores.AsNoTracking().Where(x => x.Activo).OrderBy(x => x.Nombre)
            .Select(x => new ProveedorLiquidacionItem(x.Id, x.Nombre)).ToListAsync(ct);
        var instructions = await db.InstruccionesLiquidacion.AsNoTracking().Where(x => x.CierreId == cierreId).OrderBy(x => x.Orden).ThenBy(x => x.CreatedAt)
            .Select(x => new InstruccionLiquidacionItem(x.Id, x.Orden, x.Tipo,
                x.Tipo == "depositar" ? "Depositar" : x.Tipo == "proveedor" ? "Pagar proveedor" : x.Tipo == "servicio" ? "Pagar servicio" : x.Tipo == "propietario" ? "Entregar a persona" : "Otro",
                x.Destino, x.Monto, x.Banco, x.Cuenta, x.Referencia, x.Factura, x.Estado, x.ProveedorId, x.CuentaBancariaId,
                x.CuentaPorPagarId, x.ProveedorCuentaId, x.ConfirmadoPorJson, x.ConfirmadoAt, x.ArchivoUrl, x.NoRealizadoMotivo)).ToListAsync(ct);
        var vendorAccounts = await db.ProveedoresCuentas.AsNoTracking().Where(x => x.Activa).OrderBy(x => x.Banco).ThenBy(x => x.Numero)
            .Select(x => new ProveedorCuentaLiquidacionItem(x.Id, x.ProveedorId, x.Banco, x.Numero, x.Titular)).ToListAsync(ct);
        return new LiquidacionCierreDetalle(new LiquidacionCierreResumen(status.CierreId, status.SucursalId, status.Fecha,
            status.TurnoId, status.Username, status.Efectivo, status.Aplicado, status.Pendiente, status.EstadoLiquidacion), items, facturas, cuentas, proveedores, instructions, vendorAccounts);
    }

    public async Task GuardarInstruccionesAsync(string cierreId, IReadOnlyList<InstruccionLiquidacionGuardar> instrucciones,
        string sucursalAlcance, string actorUid, string actorNombre, string rol, string actorJson, string ruta, CancellationToken ct)
    {
        if (instrucciones.Count > 50) throw new InvalidOperationException("Puedes guardar hasta 50 instrucciones por cierre.");
        var tipos = new HashSet<string>(["depositar", "proveedor", "servicio", "propietario", "otro"]);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var cierre = await db.CierresCaja.SingleOrDefaultAsync(x => x.Id == cierreId, ct) ?? throw new InvalidOperationException("No se encontró el cierre.");
        EnsureScope(cierre.SucursalId, sucursalAlcance);
        var existentes = await db.InstruccionesLiquidacion.Where(x => x.CierreId == cierre.Id).ToListAsync(ct);
        var realizadas = existentes.Where(x => x.Estado == "Realizada").ToList();
        var recibidas = instrucciones.Where(x => string.IsNullOrWhiteSpace(x.Id) || existentes.Any(e => e.Id == x.Id && e.Estado != "Realizada")).ToList();
        if (instrucciones.Any(x => !string.IsNullOrWhiteSpace(x.Id) && !existentes.Any(e => e.Id == x.Id)))
            throw new InvalidOperationException("Una instrucción recibida no corresponde a este cierre.");
        if (recibidas.Any(x => !tipos.Contains(x.Tipo) || x.Monto <= 0 || decimal.Round(x.Monto, 2) != x.Monto))
            throw new InvalidOperationException("Cada instrucción debe tener un tipo válido y un monto mayor a cero con hasta dos decimales.");
        var estado = await db.EstadosLiquidacionCierre.AsNoTracking().SingleAsync(x => x.CierreId == cierre.Id, ct);
        var total = decimal.Round(realizadas.Sum(x => x.Monto) + recibidas.Sum(x => x.Monto), 2);
        if (total > estado.Efectivo + 0.001m) throw new InvalidOperationException($"El total asignado (Q {total:N2}) supera el efectivo del cierre (Q {estado.Efectivo:N2}).");
        var cuentasActivas = await (from a in db.CuentasBancarias where a.Activa
            join rel in db.CuentasBancariasSucursales on a.Id equals rel.CuentaId where rel.SucursalId == cierre.SucursalId
            select a).ToListAsync(ct);
        var providers = await db.Proveedores.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        var now = DateTime.UtcNow;
        var retainedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in recibidas.Select((line, index) => (line, index)))
        {
            var x = input.line;
            var item = string.IsNullOrWhiteSpace(x.Id) ? new InstruccionLiquidacion() : existentes.Single(e => e.Id == x.Id);
            var destination = x.Destino.Trim(); var bank = ""; var accountNo = ""; string? accountId = null; string? providerId = null; string? vendorAccountId = null; string? payableId = null; var invoice = x.Factura.Trim();
            if (x.Tipo == "depositar")
            {
                if (string.IsNullOrWhiteSpace(x.CuentaBancariaId)) throw new InvalidOperationException($"Línea {input.index + 1}: elige una cuenta bancaria.");
                var account = cuentasActivas.SingleOrDefault(a => a.Id == x.CuentaBancariaId) ?? throw new InvalidOperationException($"Línea {input.index + 1}: cuenta no asociada a la sucursal.");
                bank = account.Banco; accountNo = account.Numero; accountId = account.Id; destination = string.IsNullOrWhiteSpace(account.Nombre) ? $"Cuenta {account.Numero}" : account.Nombre;
            }
            else if (x.Tipo == "proveedor")
            {
                if (string.IsNullOrWhiteSpace(x.ProveedorId) || !providers.TryGetValue(x.ProveedorId, out var provider)) throw new InvalidOperationException($"Línea {input.index + 1}: selecciona un proveedor válido.");
                providerId = provider.Id; destination = provider.Nombre;
                if (!string.IsNullOrWhiteSpace(x.CuentaPorPagarId))
                {
                    var payable = await db.CuentasPorPagar.SingleOrDefaultAsync(c => c.Id == x.CuentaPorPagarId && c.SucursalId == cierre.SucursalId && c.ProveedorId == provider.Id && c.Estado != "Anulada", ct)
                        ?? throw new InvalidOperationException($"Línea {input.index + 1}: factura no corresponde a este proveedor y sucursal o está anulada.");
                    payableId = payable.Id; invoice = payable.Referencia;
                }
                if (!string.IsNullOrWhiteSpace(x.ProveedorCuentaId))
                {
                    var providerAccount = await db.ProveedoresCuentas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == x.ProveedorCuentaId && c.ProveedorId == provider.Id && c.Activa, ct)
                        ?? throw new InvalidOperationException($"Línea {input.index + 1}: cuenta bancaria no corresponde al proveedor.");
                    vendorAccountId = providerAccount.Id; bank = providerAccount.Banco; accountNo = providerAccount.Numero;
                }
            }
            else if (x.Tipo is "servicio" or "propietario" or "otro")
            {
                if (string.IsNullOrWhiteSpace(destination)) throw new InvalidOperationException($"Línea {input.index + 1}: indica el destino.");
                bank = x.Tipo == "servicio" ? x.Banco.Trim() : ""; accountNo = x.Tipo == "servicio" ? x.Cuenta.Trim() : "";
            }
            if (string.IsNullOrWhiteSpace(x.Id)) { item.CierreId = cierre.Id; item.CreatedByJson = actorJson; item.CreatedAt = now; }
            var changed = item.Tipo != x.Tipo || item.Destino != destination || item.Monto != x.Monto || item.Banco != bank || item.Cuenta != accountNo || item.Referencia != x.Referencia.Trim() || item.Factura != invoice || item.CuentaBancariaId != accountId || item.ProveedorId != providerId || item.ProveedorCuentaId != vendorAccountId || item.CuentaPorPagarId != payableId;
            item.Orden = input.index; item.Tipo = x.Tipo; item.Destino = destination; item.Monto = x.Monto; item.Banco = bank; item.Cuenta = accountNo;
            item.Referencia = x.Referencia.Trim(); item.Factura = invoice; item.CuentaBancariaId = accountId; item.ProveedorId = providerId;
            item.ProveedorCuentaId = vendorAccountId; item.CuentaPorPagarId = payableId;
            if (changed && !string.IsNullOrWhiteSpace(x.Id)) { item.UpdatedByJson = actorJson; item.UpdatedAt = now; if (item.Estado == "No realizada") { item.Estado = "Pendiente"; item.NoRealizadoMotivo = ""; item.NoRealizadoPorJson = null; item.NoRealizadoAt = null; } }
            if (string.IsNullOrWhiteSpace(x.Id)) db.InstruccionesLiquidacion.Add(item);
            retainedIds.Add(item.Id);
        }
        db.InstruccionesLiquidacion.RemoveRange(existentes.Where(x => x.Estado != "Realizada" && !retainedIds.Contains(x.Id)));
        db.Bitacora.Add(new BitacoraEvento { UsuarioUid = actorUid, UsuarioNombre = actorNombre, Rol = rol, SucursalId = cierre.SucursalId,
            Modulo = "Liquidaciones", Accion = "Editar instrucciones", Entidad = "Cierre", EntidadId = cierre.Id,
            Descripcion = $"Se guardaron {recibidas.Count} instrucciones por Q {total:N2}", Resultado = "Exitoso", Ruta = ruta });
        db.EventosCierre.Add(new CierreEvento { CierreId = cierre.Id, Accion = "instrucciones_actualizadas", ActorUid = actorUid,
            ActorNombre = actorNombre, DetalleJson = JsonSerializer.Serialize(new { cantidad = recibidas.Count, total }), CreatedAt = now });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task MarcarNoRealizadaAsync(string instruccionId, string motivo, string sucursalAlcance, string actorUid, string actorNombre, string rol, string ruta, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(motivo)) throw new InvalidOperationException("Indica por qué no se pudo realizar.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var instruction = await db.InstruccionesLiquidacion.SingleOrDefaultAsync(x => x.Id == instruccionId, ct)
            ?? throw new InvalidOperationException("Instrucción no encontrada.");
        var closure = await db.CierresCaja.AsNoTracking().SingleAsync(x => x.Id == instruction.CierreId, ct);
        EnsureScope(closure.SucursalId, sucursalAlcance);
        if (instruction.Estado == "Realizada") throw new InvalidOperationException("La instrucción ya fue confirmada.");
        instruction.Estado = "No realizada"; instruction.NoRealizadoMotivo = motivo.Trim()[..Math.Min(motivo.Trim().Length, 300)];
        instruction.NoRealizadoPorJson = JsonSerializer.Serialize(new { uid = actorUid, username = actorNombre }); instruction.NoRealizadoAt = DateTime.UtcNow;
        db.Bitacora.Add(new BitacoraEvento { UsuarioUid = actorUid, UsuarioNombre = actorNombre, Rol = rol, SucursalId = closure.SucursalId,
            Modulo = "Liquidaciones", Accion = "Instrucción no realizada", Entidad = "Instrucción de liquidación", EntidadId = instruction.Id,
            Descripcion = instruction.NoRealizadoMotivo, Resultado = "Exitoso", Ruta = ruta });
        db.EventosCierre.Add(new CierreEvento { CierreId = closure.Id, Accion = "instruccion_no_realizada", ActorUid = actorUid,
            ActorNombre = actorNombre, DetalleJson = JsonSerializer.Serialize(new { instruction.Id, motivo = instruction.NoRealizadoMotivo }), CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<string> GuardarComprobanteAsync(string nombre, string mime, byte[] data, CancellationToken ct, bool retener = true, string? sucursalId = null)
    {
        if (data.Length == 0) throw new InvalidOperationException("El archivo está vacío.");
        if (data.Length > 10 * 1024 * 1024) throw new InvalidOperationException("El comprobante supera el límite de 10 MB.");
        // El tipo sale del contenido, no del que declara el navegador: solo PDF, JPG, PNG o WEBP.
        var tipo = ComprobanteReglas.DetectarMime(data)
            ?? throw new InvalidOperationException("El comprobante debe ser un PDF o una imagen JPG, PNG o WEBP válida.");
        var baseName = Path.GetFileNameWithoutExtension(Path.GetFileName((nombre ?? "").Trim()));
        if (baseName.Length == 0) baseName = "comprobante";
        var archivo = new ArchivoComprobante { Id = Guid.NewGuid().ToString(), Nombre = baseName[..Math.Min(baseName.Length, 190)] + ComprobanteReglas.Extension(tipo),
            Mime = tipo, SizeBytes = data.Length, Data = data, CreatedAt = DateTime.UtcNow, Retener = retener, SucursalId = sucursalId };
        db.ArchivosComprobante.Add(archivo);
        await db.SaveChangesAsync(ct);
        return $"/api/data/archivos/{archivo.Id}";
    }

    public async Task<(ArchivoComprobanteInfo Info, byte[]? Data)?> LeerComprobanteAsync(string id, CancellationToken ct)
    {
        var file = await db.ArchivosComprobante.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (file is null) return null;
        if (file.Retener && file.EliminadoAt is null && file.CreatedAt < DateTime.UtcNow.AddDays(-30))
        {
            file.Data = []; file.SizeBytes = 0; file.EliminadoAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        var info = new ArchivoComprobanteInfo(file.Nombre, file.Mime, file.CreatedAt, file.EliminadoAt is not null, file.EliminadoAt, file.SucursalId);
        return (info, file.EliminadoAt is null ? file.Data : null);
    }

    public Task<int> AplicarRetencionComprobantesAsync(CancellationToken ct)
    {
        var cutoff = DateTime.UtcNow.AddDays(-30);
        return db.ArchivosComprobante.Where(x => x.Retener && x.EliminadoAt == null && x.CreatedAt < cutoff)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.Data, Array.Empty<byte>())
                .SetProperty(x => x.SizeBytes, 0).SetProperty(x => x.EliminadoAt, DateTime.UtcNow), ct);
    }

    public async Task RealizarInstruccionAsync(string instruccionId, string referencia, string observacion, string archivoUrl,
        string sucursalAlcance, string actorUid, string actorNombre, string rol, string actorJson, string ruta, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var instruction = await db.InstruccionesLiquidacion.SingleOrDefaultAsync(x => x.Id == instruccionId, ct)
            ?? throw new InvalidOperationException("Instrucción no encontrada.");
        if (instruction.Estado == "Realizada") throw new InvalidOperationException("La instrucción ya fue confirmada.");
        var extraObservacion = string.Join(" — ", new[] { $"Instrucción: {NombreTipoInstruccion(instruction.Tipo)} · {instruction.Destino}", observacion.Trim() }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var refFinal = string.IsNullOrWhiteSpace(referencia) ? instruction.Referencia : referencia.Trim();
        LiquidacionNueva input = instruction.Tipo switch
        {
            "depositar" => new(instruction.CierreId, "deposito", instruction.Monto, DateTime.UtcNow, instruction.Banco, refFinal, "", "", "", "", "Efectivo", null, extraObservacion, instruction.CuentaBancariaId, [], archivoUrl),
            "propietario" => new(instruction.CierreId, "duena", instruction.Monto, DateTime.UtcNow, "", refFinal, instruction.Destino, "", "", "", "Efectivo", null, extraObservacion, null, [], archivoUrl),
            "proveedor" when instruction.CuentaPorPagarId is not null => new(instruction.CierreId, "proveedor", instruction.Monto, DateTime.UtcNow, "", refFinal, "", instruction.Destino, "", "", "Efectivo", instruction.ProveedorId, extraObservacion, null, [new(instruction.CuentaPorPagarId, instruction.Monto)], archivoUrl),
            "proveedor" => new(instruction.CierreId, "otro", instruction.Monto, DateTime.UtcNow, "", refFinal, "", instruction.Destino, "Pago a proveedor", string.IsNullOrWhiteSpace(instruction.Factura) ? "" : $"Factura {instruction.Factura}", "Efectivo", null, extraObservacion, null, [], archivoUrl),
            "servicio" => new(instruction.CierreId, "otro", instruction.Monto, DateTime.UtcNow, "", refFinal, "", instruction.Destino, "Servicios", "", "Efectivo", null, extraObservacion, null, [], archivoUrl),
            _ => new(instruction.CierreId, "otro", instruction.Monto, DateTime.UtcNow, "", refFinal, "", instruction.Destino, "Otro", "", "Efectivo", null, extraObservacion, null, [], archivoUrl)
        };
        var liquidationId = await RegistrarAsync(input, sucursalAlcance, actorUid, actorNombre, rol, actorJson, ruta, ct);
        instruction.Estado = "Realizada"; instruction.LiquidacionId = liquidationId; instruction.ConfirmadoPorJson = actorJson;
        instruction.ConfirmadoAt = DateTime.UtcNow; instruction.ArchivoUrl = ValidarArchivoUrl(archivoUrl);
        instruction.NoRealizadoMotivo = ""; instruction.NoRealizadoPorJson = null; instruction.NoRealizadoAt = null;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static string NombreTipoInstruccion(string tipo) => tipo switch
    {
        "depositar" => "Depositar", "proveedor" => "Pagar proveedor", "servicio" => "Pagar servicio",
        "propietario" => "Entregar a persona", _ => "Otro"
    };

    private static string ValidarArchivoUrl(string? url) => url is not null && System.Text.RegularExpressions.Regex.IsMatch(url, "^/api/data/archivos/[\\w-]+$") ? url : "";

    public async Task<string> RegistrarAsync(LiquidacionNueva input, string sucursalAlcance, string actorUid, string actorNombre, string rol, string actorJson, string ruta, CancellationToken ct)
    {
        try
        {
            return await RegistrarMovimientoAsync(input, sucursalAlcance, actorUid, actorNombre, rol, actorJson, ruta, ct);
        }
        catch (Exception ex) when (input.OperacionId.HasValue && db.Database.CurrentTransaction is null
            && ex.GetBaseException() is PostgresException
                { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.UniqueViolation })
        {
            var operationId = input.OperacionId.Value.ToString("D");
            var previous = await db.Liquidaciones.AsNoTracking().SingleOrDefaultAsync(x => x.Id == operationId, ct);
            if (previous is not null && previous.CierreId == input.CierreId)
            {
                EnsureScope(previous.SucursalId, sucursalAlcance);
                return previous.Id;
            }
            if (ex.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure })
                throw new InvalidOperationException("El cierre cambió mientras se registraba la liquidación. Revisa el saldo e inténtalo de nuevo.", ex);
            throw;
        }
    }

    private async Task<string> RegistrarMovimientoAsync(LiquidacionNueva input, string sucursalAlcance, string actorUid, string actorNombre, string rol, string actorJson, string ruta, CancellationToken ct)
    {
        if (!Tipos.Contains(input.Tipo)) throw new InvalidOperationException("Selecciona un destino válido.");
        if (input.FechaAt > DateTime.UtcNow.AddMinutes(5)) throw new InvalidOperationException("La fecha del movimiento no puede ser futura.");
        if (string.IsNullOrWhiteSpace(input.Observacion) && input.Tipo is "otro") throw new InvalidOperationException("Escribe el motivo del pago.");
        var ownsTransaction = db.Database.CurrentTransaction is null;
        await using var tx = ownsTransaction ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        var cierre = await db.CierresCaja.SingleOrDefaultAsync(x => x.Id == input.CierreId, ct)
            ?? throw new InvalidOperationException("No se encontró el cierre.");
        EnsureScope(cierre.SucursalId, sucursalAlcance);
        var operationId = input.OperacionId?.ToString("D") ?? Guid.NewGuid().ToString("D");
        if (input.OperacionId.HasValue)
        {
            var previous = await db.Liquidaciones.AsNoTracking().SingleOrDefaultAsync(x => x.Id == operationId, ct);
            if (previous is not null)
            {
                if (previous.CierreId != cierre.Id)
                    throw new InvalidOperationException("El identificador de operación ya pertenece a otro cierre.");
                return previous.Id;
            }
        }
        if (cierre.CierreAt is not null && input.FechaAt < cierre.CierreAt.Value.AddMinutes(-1))
            throw new InvalidOperationException("El movimiento no puede ser anterior al cierre.");
        var estado = await db.EstadosLiquidacionCierre.SingleAsync(x => x.CierreId == cierre.Id, ct);
        var pendiente = decimal.Round(estado.Pendiente, 2);
        var forma = input.FormaPago;
        string beneficiario = input.Beneficiario.Trim();
        string banco = input.Banco.Trim();
        string? proveedorId = null;
        var aplicaciones = input.Aplicaciones.Where(x => x.Monto > 0).ToArray();
        decimal monto;
        if (input.Tipo == "proveedor")
        {
            if (string.IsNullOrWhiteSpace(input.ProveedorId)) throw new InvalidOperationException("Selecciona el proveedor.");
            if (!Formas.Contains(forma)) throw new InvalidOperationException("Selecciona una forma de pago válida.");
            if (aplicaciones.Length == 0 || aplicaciones.Any(x => decimal.Round(x.Monto, 2) != x.Monto))
                throw new InvalidOperationException("Indica el monto de al menos una factura.");
            var proveedor = await db.Proveedores.AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.ProveedorId, ct)
                ?? throw new InvalidOperationException("Proveedor no encontrado.");
            proveedorId = proveedor.Id; beneficiario = proveedor.Nombre;
            monto = decimal.Round(aplicaciones.Sum(x => x.Monto), 2);
        }
        else
        {
            monto = input.Monto;
            if (monto <= 0 || decimal.Round(monto, 2) != monto) throw new InvalidOperationException("El monto debe ser mayor a cero y tener hasta dos decimales.");
            if (input.Tipo == "duena" && string.IsNullOrWhiteSpace(input.Recibio)) throw new InvalidOperationException("Indica quién recibió el efectivo.");
            if (input.Tipo == "otro" && (string.IsNullOrWhiteSpace(beneficiario) || !Formas.Contains(forma))) throw new InvalidOperationException("Indica el beneficiario y la forma de pago.");
        }
        if (monto > pendiente + 0.001m) throw new InvalidOperationException("El monto supera el efectivo pendiente de liquidar.");

        CuentaBancaria? cuenta = null;
        if (input.Tipo == "deposito")
        {
            if (string.IsNullOrWhiteSpace(input.CuentaBancariaId)) throw new InvalidOperationException("Selecciona la cuenta bancaria de Bancos.");
            cuenta = await db.CuentasBancarias.SingleOrDefaultAsync(x => x.Id == input.CuentaBancariaId && x.Activa, ct)
                ?? throw new InvalidOperationException("La cuenta bancaria no existe o está inactiva.");
            if (!await db.CuentasBancariasSucursales.AnyAsync(x => x.CuentaId == cuenta.Id && x.SucursalId == cierre.SucursalId, ct))
                throw new InvalidOperationException("La cuenta no está asociada a la sucursal del cierre.");
            var fechaLocal = DateOnly.FromDateTime(input.FechaAt.AddHours(-6));
            var mesCerrado = await db.CierresBancarios.Where(x => x.CuentaId == cuenta.Id).MaxAsync(x => (DateOnly?)x.Mes, ct);
            if (mesCerrado.HasValue && fechaLocal <= mesCerrado.Value.AddMonths(1).AddDays(-1))
                throw new InvalidOperationException("El mes de esta cuenta ya está cerrado en Bancos.");
            banco = $"{cuenta.Banco} {cuenta.Numero}";
        }

        var liquidacion = new Liquidacion { Id = operationId, CierreId = cierre.Id, SucursalId = cierre.SucursalId, TurnoId = cierre.TurnoId,
            FechaCierre = cierre.Fecha, Tipo = input.Tipo, Monto = monto, FechaAt = DateTime.SpecifyKind(input.FechaAt, DateTimeKind.Utc),
            Banco = banco, Referencia = input.Referencia.Trim(), Recibio = input.Recibio.Trim(), Beneficiario = beneficiario,
            TipoPago = input.TipoPago.Trim(), Descripcion = input.Descripcion.Trim(), FormaPago = input.Tipo is "proveedor" or "otro" ? forma : null,
            ProveedorId = proveedorId, Observacion = input.Observacion.Trim(), CreatedByJson = actorJson,
            CreatedAt = DateTime.UtcNow, CuentaBancariaId = cuenta?.Id, ArchivoUrl = ValidarArchivoUrl(input.ArchivoUrl) };
        db.Liquidaciones.Add(liquidacion);
        await db.SaveChangesAsync(ct);
        var fechaMovimiento = DateOnly.FromDateTime(liquidacion.FechaAt.AddHours(-6));
        if (input.Tipo == "deposito" && cuenta is not null)
        {
            db.Depositos.Add(new Deposito { Id = Guid.NewGuid().ToString(), SucursalId = cierre.SucursalId, FechaAt = liquidacion.FechaAt, Monto = monto,
                UsuarioUid = actorUid, Username = actorNombre, Referencia = string.Join(" · ", new[] { banco, liquidacion.Referencia }.Where(x => x.Length > 0)),
                Observacion = liquidacion.Observacion.Length > 0 ? liquidacion.Observacion : "Liquidación de cierre", Estado = "Registrado",
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, LiquidacionId = liquidacion.Id, CuentaBancariaId = cuenta.Id });
            db.MovimientosBancarios.Add(new MovimientoBancario { Id = Guid.NewGuid().ToString(), CuentaId = cuenta.Id, Fecha = fechaMovimiento, Naturaleza = "entrada",
                Tipo = "deposito_cierre", Descripcion = $"Depósito del cierre {cierre.Fecha:dd/MM/yyyy}" + (liquidacion.Observacion.Length > 0 ? " · " + liquidacion.Observacion : ""),
                Monto = monto, Referencia = liquidacion.Referencia, SucursalId = cierre.SucursalId, Origen = "liquidacion", OrigenId = liquidacion.Id,
                Estado = "Registrado", CreatedByJson = actorJson, CreatedAt = DateTime.UtcNow });
        }
        else if (input.Tipo == "proveedor")
        {
            var facts = new List<object>();
            foreach (var application in aplicaciones)
            {
                var account = await db.CuentasPorPagar.SingleOrDefaultAsync(x => x.Id == application.CuentaId, ct)
                    ?? throw new InvalidOperationException("No se encontró una factura seleccionada.");
                if (account.SucursalId != cierre.SucursalId || account.ProveedorId != proveedorId)
                    throw new InvalidOperationException("La factura seleccionada no pertenece a este proveedor y sucursal.");
                if (account.Estado == "Anulada")
                    throw new InvalidOperationException("No puedes aplicar un pago a una factura anulada.");
                var balance = decimal.Round(account.Total - account.Pagado, 2);
                if (application.Monto > balance + 0.001m) throw new InvalidOperationException($"El pago supera el saldo de {account.Referencia} (Q {balance:N2}).");
                account.Pagado = decimal.Round(account.Pagado + application.Monto, 2); account.UpdatedAt = DateTime.UtcNow;
                db.PagosProveedor.Add(new PagoProveedor { Id = Guid.NewGuid().ToString(), Fecha = fechaMovimiento, SucursalId = cierre.SucursalId, CuentaPorPagarId = account.Id,
                    ItemsJson = JsonSerializer.Serialize(new[] { new { categoria = "Pago a proveedor", descripcion = beneficiario, monto = application.Monto, referencia = account.Referencia } }),
                    TotalUtilizado = application.Monto, CreatedByJson = actorJson, CreatedAt = DateTime.UtcNow, FormaPago = forma,
                    LiquidacionId = liquidacion.Id, UsuarioUid = actorUid });
                facts.Add(new { cuentaId = account.Id, documento = account.Referencia, saldoAnterior = balance, pagoAplicado = application.Monto,
                    saldoNuevo = decimal.Round(balance - application.Monto, 2) });
            }
            liquidacion.DetalleJson = JsonSerializer.Serialize(new { facturas = facts });
        }
        else if (input.Tipo == "otro")
        {
            db.PagosProveedor.Add(new PagoProveedor { Id = Guid.NewGuid().ToString(), Fecha = fechaMovimiento, SucursalId = cierre.SucursalId,
                ItemsJson = JsonSerializer.Serialize(new[] { new { categoria = string.IsNullOrWhiteSpace(liquidacion.TipoPago) ? "Otro pago autorizado" : liquidacion.TipoPago,
                    descripcion = string.Join(" · ", new[] { beneficiario, liquidacion.Descripcion }.Where(x => x.Length > 0)), monto, referencia = liquidacion.Referencia } }),
                TotalUtilizado = monto, CreatedByJson = actorJson, CreatedAt = DateTime.UtcNow, FormaPago = forma,
                LiquidacionId = liquidacion.Id, UsuarioUid = actorUid });
        }

        db.Bitacora.Add(new BitacoraEvento { UsuarioUid = actorUid, UsuarioNombre = actorNombre, Rol = rol, SucursalId = cierre.SucursalId,
            Modulo = "Liquidaciones", Accion = "Registrar", Entidad = "Liquidación", EntidadId = liquidacion.Id,
            Descripcion = $"{input.Tipo}: Q {monto:N2}", Resultado = "Exitoso", DatosNuevos = JsonSerializer.Serialize(new { input.Tipo, monto, liquidacion.Beneficiario, liquidacion.Referencia }), Ruta = ruta });
        db.EventosCierre.Add(new CierreEvento { CierreId = cierre.Id, Accion = "liquidacion_registrada", ActorUid = actorUid,
            ActorNombre = actorNombre, DetalleJson = JsonSerializer.Serialize(new { liquidacion.Id, input.Tipo, monto }), CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        await SincronizarComisionAsync(cierre.Id, ct);
        if (ownsTransaction) await tx!.CommitAsync(ct);
        return liquidacion.Id;
    }

    public async Task AnularAsync(string liquidacionId, string sucursalAlcance, string motivo, string actorUid, string actorNombre, string rol, string actorJson, string ruta, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(motivo)) throw new InvalidOperationException("Indica el motivo de la anulación.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var liquidation = await db.Liquidaciones.SingleOrDefaultAsync(x => x.Id == liquidacionId, ct)
            ?? throw new InvalidOperationException("Liquidación no encontrada.");
        EnsureScope(liquidation.SucursalId, sucursalAlcance);
        if (liquidation.Estado == "Anulado") throw new InvalidOperationException("La liquidación ya fue anulada.");
        var payments = await db.PagosProveedor.Where(x => x.LiquidacionId == liquidation.Id).ToListAsync(ct);
        foreach (var payment in payments)
        {
            if (payment.CuentaPorPagarId is not null)
            {
                var account = await db.CuentasPorPagar.SingleOrDefaultAsync(x => x.Id == payment.CuentaPorPagarId, ct);
                if (account is not null) { account.Pagado = Math.Max(0, decimal.Round(account.Pagado - payment.TotalUtilizado, 2)); account.UpdatedAt = DateTime.UtcNow; }
            }
            db.PagosProveedor.Remove(payment);
        }
        var deposits = await db.Depositos.Where(x => x.LiquidacionId == liquidation.Id && x.Estado == "Registrado").ToListAsync(ct);
        foreach (var deposit in deposits) { deposit.Estado = "Anulado"; deposit.AnuladoPor = actorUid; deposit.AnuladoAt = DateTime.UtcNow; deposit.UpdatedAt = DateTime.UtcNow; }
        var movements = await db.MovimientosBancarios.Where(x => x.Origen == "liquidacion" && x.OrigenId == liquidation.Id && x.Estado == "Registrado").ToListAsync(ct);
        foreach (var movement in movements) { movement.Estado = "Anulado"; movement.AnuladoPorJson = actorJson; movement.AnuladoAt = DateTime.UtcNow; movement.AnuladoMotivo = motivo.Trim(); }
        await db.InstruccionesLiquidacion.Where(x => x.LiquidacionId == liquidation.Id).ExecuteUpdateAsync(update => update
            .SetProperty(x => x.Estado, "Pendiente").SetProperty(x => x.LiquidacionId, (string?)null)
            .SetProperty(x => x.ConfirmadoPorJson, (string?)null).SetProperty(x => x.ConfirmadoAt, (DateTime?)null)
            .SetProperty(x => x.ArchivoUrl, ""), ct);
        liquidation.Estado = "Anulado"; liquidation.AnuladoPorJson = actorJson; liquidation.AnuladoAt = DateTime.UtcNow; liquidation.AnuladoMotivo = motivo.Trim();
        db.Bitacora.Add(new BitacoraEvento { UsuarioUid = actorUid, UsuarioNombre = actorNombre, Rol = rol, SucursalId = liquidation.SucursalId,
            Modulo = "Liquidaciones", Accion = "Anular", Entidad = "Liquidación", EntidadId = liquidation.Id,
            Descripcion = $"Liquidación Q {liquidation.Monto:N2} anulada: {motivo.Trim()}", Resultado = "Exitoso", Ruta = ruta });
        db.EventosCierre.Add(new CierreEvento { CierreId = liquidation.CierreId, Accion = "liquidacion_anulada", ActorUid = actorUid,
            ActorNombre = actorNombre, DetalleJson = JsonSerializer.Serialize(new { liquidation.Id, liquidation.Monto, motivo }), CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        await SincronizarComisionAsync(liquidation.CierreId, ct);
        await tx.CommitAsync(ct);
    }

    private async Task SincronizarComisionAsync(string cierreId, CancellationToken ct)
    {
        var closure = await db.CierresCaja.SingleAsync(x => x.Id == cierreId, ct);
        var status = await db.EstadosLiquidacionCierre.AsNoTracking().SingleAsync(x => x.CierreId == cierreId, ct);
        if (status.EstadoLiquidacion == "Liquidado")
        {
            if (closure.ComisionTarjetaPctAplicada is null || closure.ComisionPedidosYaPctAplicada is null)
            {
                var branch = await db.Sucursales.AsNoTracking().SingleAsync(x => x.Id == closure.SucursalId, ct);
                closure.ComisionTarjetaPctAplicada = branch.ComisionTarjeta;
                closure.ComisionPedidosYaPctAplicada = branch.ComisionPedidosYa;
                closure.ComisionAplicadaAt = DateTime.UtcNow;
            }
        }
        else
        {
            closure.ComisionTarjetaPctAplicada = null;
            closure.ComisionPedidosYaPctAplicada = null;
            closure.ComisionAplicadaAt = null;
        }
        await db.SaveChangesAsync(ct);
    }

    private static void EnsureScope(string sucursalId, string alcance)
    {
        if (alcance != "all" && sucursalId != alcance) throw new UnauthorizedAccessException("El cierre está fuera de la sucursal autorizada.");
    }

    private sealed record LiquidacionReporteData(string Id, string CierreId, string Tipo, decimal Monto, DateTime FechaAt,
        string Banco, string Referencia, string Recibio, string Beneficiario, string TipoPago, string Descripcion,
        string DetalleJson, string CreatedByJson);

    private static JsonDocument ParseJson(string? json)
    {
        try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json); }
        catch (JsonException) { return JsonDocument.Parse("{}"); }
    }

    private static JsonElement FirstElement(JsonElement root) => root.ValueKind == JsonValueKind.Array
        ? root.GetArrayLength() > 0 ? root[0] : default : root;

    private static decimal? Number(JsonElement element, string key)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number)) return number;
        return value.ValueKind == JsonValueKind.String && decimal.TryParse(value.GetString(), System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out number) ? number : null;
    }

    private static decimal ArraySum(JsonElement element, string key)
    {
        if (element.ValueKind != JsonValueKind.Array) return 0;
        return element.EnumerateArray().Sum(x => Number(x, key) ?? 0);
    }

    private static string JsonString(string json, string key)
    {
        using var document = ParseJson(json);
        return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty(key, out var property)
            ? property.GetString() ?? "" : "";
    }

    private static string NombreTipo(string tipo) => tipo switch
    {
        "deposito" => "Depósito bancario", "duena" => "Entrega de efectivo", "proveedor" => "Pago a proveedor",
        "otro" => "Otro pago autorizado", "caja_fuerte" => "Caja fuerte", _ => "Reserva para próxima apertura"
    };

    private static string DetalleLiquidacion(string tipo, string banco, string referencia, string recibio, string beneficiario,
        string tipoPago, string descripcion, string detalleJson)
    {
        if (tipo == "deposito") return string.Join(" · ", new[] { banco, string.IsNullOrWhiteSpace(referencia) ? "" : $"Boleta {referencia}" }.Where(x => x.Length > 0));
        if (tipo == "duena") return $"Recibió: {(string.IsNullOrWhiteSpace(recibio) ? "persona autorizada" : recibio)}";
        if (tipo == "proveedor")
        {
            using var document = ParseJson(detalleJson);
            var invoices = document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("facturas", out var array) && array.ValueKind == JsonValueKind.Array
                ? array.EnumerateArray().Select(x => x.TryGetProperty("documento", out var doc) && !string.IsNullOrWhiteSpace(doc.GetString()) ? $"Fact. {doc.GetString()}" : "Fact. s/ref") : Enumerable.Empty<string>();
            return string.Join(" · ", new[] { beneficiario }.Concat(invoices).Where(x => x.Length > 0));
        }
        if (tipo == "otro") return string.Join(" · ", new[] { beneficiario, tipoPago, descripcion }.Where(x => x.Length > 0));
        return "Próxima apertura";
    }
}
