using System.Globalization;
using System.Text;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

/// <summary>Consulta transaccional del reporte mensual. No escribe ni usa los totales enviados por el cliente.</summary>
public sealed class ReporteMensualRepository(ControlOperativoDbContext db) : IReporteMensualRepository
{
    private sealed record Venta(PosVenta Datos, string Sucursal, string Cajero, string Caja, string Turno, string Productos = "")
    {
        public string Modalidad => PedidoModalidad.Etiqueta(Datos.MesaCodigo, Datos.OrigenPedido);
    }
    private sealed record Operacion(string Id, DateOnly Fecha, string SucursalId, string Sucursal, string Categoria,
        string Beneficiario, string Documento, string Concepto, decimal Total, decimal? Pagado, decimal? Saldo,
        string Metodo, string Usuario, string Estado, string Detalle, string? CuentaId = null);
    private sealed record MesDatos(DateOnly Inicio, DateOnly Fin, IReadOnlyList<Venta> Ventas,
        IReadOnlyList<Operacion> Generales, IReadOnlyList<Operacion> Proveedores, IReadOnlyList<Operacion> Gastos,
        decimal? Pagos, decimal? ComisionTarjeta, decimal? ComisionPedidosYa, IReadOnlyList<string> Notas);

    public async Task<ReporteMensual> ConsultarAsync(FiltroReporteMensual filtro, CancellationToken ct)
    {
        if (filtro.Ano is < 1900 or > 9998 || filtro.Mes is < 1 or > 12)
            throw new ArgumentException("Selecciona un año y mes válidos.");
        if (string.IsNullOrWhiteSpace(filtro.EmpresaId) || filtro.SucursalIds.Count == 0)
            throw new UnauthorizedAccessException("Selecciona una empresa y sus sucursales autorizadas.");
        await using var lectura = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct) : null;
        if (lectura is not null) await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", ct);
        var ids = filtro.SucursalIds.Distinct(StringComparer.Ordinal).ToArray();
        var sucursales = await db.Sucursales.AsNoTracking()
            .Where(x => ids.Contains(x.Id) && x.EmpresaId == filtro.EmpresaId)
            .Select(x => new { x.Id, x.Nombre }).ToListAsync(ct);
        if (sucursales.Count != ids.Length)
            throw new UnauthorizedAccessException("La consulta incluye sucursales ajenas a la empresa seleccionada.");
        var nombres = sucursales.ToDictionary(x => x.Id, x => x.Nombre, StringComparer.Ordinal);
        var inicio = new DateOnly(filtro.Ano, filtro.Mes, 1);
        var fin = inicio.AddMonths(1).AddDays(-1);
        if (filtro.Desde is { } desde && (desde < inicio || desde > fin)
            || filtro.Hasta is { } hasta && (hasta < inicio || hasta > fin)
            || filtro.Desde.HasValue && filtro.Hasta.HasValue && filtro.Desde > filtro.Hasta)
            throw new ArgumentException("El rango de fechas debe pertenecer al mes seleccionado.");

        var actual = await LeerMesAsync(filtro, inicio, fin, nombres, ct);
        var anteriorInicio = inicio.AddMonths(-1);
        DateOnly? DiaAnterior(DateOnly? dia) => dia.HasValue ? new DateOnly(anteriorInicio.Year, anteriorInicio.Month,
            Math.Min(dia.Value.Day, DateTime.DaysInMonth(anteriorInicio.Year, anteriorInicio.Month))) : null;
        var anterior = await LeerMesAsync(filtro with { Desde = DiaAnterior(filtro.Desde), Hasta = DiaAnterior(filtro.Hasta) }, anteriorInicio,
            inicio.AddDays(-1), nombres, ct);
        var reporte = new ReporteMensual(inicio, fin, DateTime.UtcNow, CrearSecciones(actual, anterior));
        if (lectura is not null) await lectura.CommitAsync(ct);
        return reporte;
    }

    private async Task<MesDatos> LeerMesAsync(FiltroReporteMensual filtro, DateOnly inicio, DateOnly fin,
        Dictionary<string, string> nombres, CancellationToken ct)
    {
        var ids = nombres.Keys.ToArray();
        var desde = filtro.Desde ?? inicio;
        var hasta = filtro.Hasta ?? fin;
        var utcInicio = Utc(desde);
        var utcFin = Utc(hasta.AddDays(1));
        var corte = Utc(fin.AddDays(1));
        var notas = new List<string>
        {
            "Las fechas se consultan en horario de Guatemala. Los importes están expresados en quetzales (Q).",
            "Los saldos y pagos por documento corresponden al fin del mes seleccionado; los desembolsos corresponden a su fecha de pago.",
            "Las ventas y compras se atribuyen al mes de su fecha original con estado al corte. Las anulaciones posteriores al fin de mes no reescriben ese mes. No se presentan como devoluciones bancarias confirmadas.",
            "Los pagos mixtos y las devoluciones parciales no tienen registros independientes en el modelo actual. Se muestran los métodos y anulaciones efectivamente registrados."
        };

        var ventasQuery = db.PosVentas.AsNoTracking().Where(x => ids.Contains(x.SucursalId)
            && x.CreatedAt >= utcInicio && x.CreatedAt < utcFin);
        if (!string.IsNullOrWhiteSpace(filtro.Metodo)) ventasQuery = ventasQuery.Where(x => x.FormaPago == filtro.Metodo);
        var ventas = await (from v in ventasQuery
                            join a in db.AperturasCaja.AsNoTracking() on v.AperturaId equals a.Id into aperturas
                            from a in aperturas.DefaultIfEmpty()
                            join u in db.Usuarios.AsNoTracking() on v.CreatedBy equals u.Uid into usuarios
                            from u in usuarios.DefaultIfEmpty()
                            select new { Venta = v, Cajero = u == null ? "Usuario histórico" : u.Username,
                                CajaId = a == null ? null : a.CajaId, TurnoId = a == null ? "" : a.TurnoId }).ToListAsync(ct);
        var cajas = await db.CajasFisicas.AsNoTracking().Where(x => ids.Contains(x.SucursalId))
            .ToDictionaryAsync(x => x.Id, x => x.Nombre, ct);
        var turnoIds = ventas.Select(x => x.TurnoId).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        var turnos = await db.TurnosCaja.AsNoTracking().Where(x => turnoIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Nombre, ct);
        var termino = Normalizar(filtro.Buscar);
        var ventaIds = ventas.Select(x => x.Venta.Id).ToArray();
        var itemsVenta = await db.PosVentaItems.AsNoTracking().Where(x => ventaIds.Contains(x.VentaId))
            .Select(x => new { x.VentaId, x.ProductoNombre, x.Cantidad, x.PrecioUnitario, x.Subtotal, x.ComplementoNombre }).ToListAsync(ct);
        var productosVenta = itemsVenta.GroupBy(x => x.VentaId).ToDictionary(x => x.Key,
            x => string.Join(Environment.NewLine, x.Select(i => $"{i.ProductoNombre}{(string.IsNullOrWhiteSpace(i.ComplementoNombre) ? "" : " · " + i.ComplementoNombre)} · {i.Cantidad:0.###} × Q {i.PrecioUnitario:N2} = Q {i.Subtotal:N2}")));
        var ventasVisibles = ventas.Select(x => new Venta(x.Venta, nombres[x.Venta.SucursalId], x.Cajero,
                x.CajaId is null ? "Sin caja física registrada" : cajas.GetValueOrDefault(x.CajaId, "Caja histórica"),
                turnos.GetValueOrDefault(x.TurnoId, "Turno histórico"), productosVenta.GetValueOrDefault(x.Venta.Id, "Sin artículos históricos registrados")))
            .Where(x => string.IsNullOrWhiteSpace(filtro.Estado) ||
                (x.Datos.Estado == "Anulada" && (!x.Datos.AnuladaAt.HasValue || x.Datos.AnuladaAt < corte)
                    ? "Anulada" : "Completada") == filtro.Estado)
            .Where(x => string.IsNullOrWhiteSpace(filtro.Cajero) || x.Datos.CreatedBy == filtro.Cajero || Coincide(x.Cajero, filtro.Cajero))
            .Where(x => CoincideModalidad(x, filtro.Modalidad))
            .Where(x => termino.Length == 0 || Normalizar($"{x.Datos.Numero} {x.Cajero} {x.Datos.Cliente} {x.Datos.Nota}").Contains(termino))
            .OrderByDescending(x => x.Datos.CreatedAt).ThenByDescending(x => x.Datos.Numero).ToArray();

        var compras = await db.Compras.AsNoTracking().Where(x => ids.Contains(x.SucursalId)
            && x.Fecha >= desde && x.Fecha <= hasta).OrderByDescending(x => x.Fecha).ThenByDescending(x => x.CreatedAt).ToListAsync(ct);
        var compraIds = compras.Select(x => x.Id).ToArray();
        var articulos = await db.ItemsCompra.AsNoTracking().Where(x => compraIds.Contains(x.CompraId))
            .OrderBy(x => x.Id).ToListAsync(ct);
        var detalles = articulos.GroupBy(x => x.CompraId).ToDictionary(x => x.Key,
            x => string.Join(Environment.NewLine, x.Select(i => $"{i.Producto}{(string.IsNullOrWhiteSpace(i.PresentacionNombre) ? "" : " · " + i.PresentacionNombre)} · {i.Cantidad:0.###} × Q {i.PrecioUnitario:N2} = Q {i.Subtotal:N2}")));
        var cuentas = await db.CuentasPorPagar.AsNoTracking().Where(x => ids.Contains(x.SucursalId) && x.Fecha <= fin).ToListAsync(ct);
        var cuentasPorId = cuentas.ToDictionary(x => x.Id, StringComparer.Ordinal);
        var todosPagoCompraIds = (await db.Compras.AsNoTracking().Where(x => ids.Contains(x.SucursalId) && x.PagoId != null)
            .Select(x => x.PagoId!).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var pagos = await db.PagosProveedor.AsNoTracking().Where(x => ids.Contains(x.SucursalId)).ToListAsync(ct);
        var administrativos = await db.PagosAdministrativos.AsNoTracking().Where(x => ids.Contains(x.SucursalId)).ToListAsync(ct);
        var liquidacionesAnuladas = await db.Liquidaciones.AsNoTracking().Where(x => ids.Contains(x.SucursalId)
            && x.Estado == "Anulado" && x.FechaAt < corte && x.AnuladoAt >= corte).ToListAsync(ct);
        var pagosHistoricos = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var historiaIncompleta = false;
        foreach (var liquidacion in liquidacionesAnuladas.Where(x => x.Tipo == "proveedor"))
        {
            using var json = Parsear(liquidacion.DetalleJson);
            if (!json.RootElement.TryGetProperty("facturas", out var facturas) || facturas.ValueKind != JsonValueKind.Array)
            {
                historiaIncompleta = true;
                continue;
            }
            foreach (var factura in facturas.EnumerateArray())
            {
                var id = Texto(factura, "cuentaId");
                var monto = Numero(factura, "pagoAplicado");
                if (id.Length == 0 || monto <= 0) { historiaIncompleta = true; continue; }
                pagosHistoricos[id] = pagosHistoricos.GetValueOrDefault(id) + monto;
            }
        }
        var abonos = pagos.Where(x => x.CuentaPorPagarId != null && x.PagoAdministrativoId == null && x.Fecha <= fin)
            .Select(x => (Cuenta: x.CuentaPorPagarId!, Monto: x.TotalUtilizado))
            .Concat(administrativos.Where(x => x.CuentaPorPagarId != null && x.Fecha <= fin)
                .Select(x => (Cuenta: x.CuentaPorPagarId!, Monto: x.Monto)))
            .GroupBy(x => x.Cuenta).ToDictionary(x => x.Key, x => x.Sum(p => p.Monto), StringComparer.Ordinal);
        foreach (var (id, monto) in pagosHistoricos) abonos[id] = abonos.GetValueOrDefault(id) + monto;
        // Pagado contiene el acumulado vigente. Una discrepancia indica pagos históricos sin detalle suficiente.
        var abonosVigentes = pagos.Where(x => x.CuentaPorPagarId != null && x.PagoAdministrativoId == null)
            .Select(x => (Cuenta: x.CuentaPorPagarId!, Monto: x.TotalUtilizado))
            .Concat(administrativos.Where(x => x.CuentaPorPagarId != null).Select(x => (Cuenta: x.CuentaPorPagarId!, Monto: x.Monto)))
            .GroupBy(x => x.Cuenta).ToDictionary(x => x.Key, x => x.Sum(p => p.Monto), StringComparer.Ordinal);
        decimal? PagadoCuenta(string? id)
        {
            if (id is null || !cuentasPorId.TryGetValue(id, out var cuenta) || historiaIncompleta
                || Redondear(cuenta.Pagado) != Redondear(abonosVigentes.GetValueOrDefault(id))) return null;
            return Redondear(abonos.GetValueOrDefault(id));
        }
        decimal? SaldoCuenta(string? id, decimal total) => PagadoCuenta(id) is { } pagado ? Redondear(Math.Max(0, total - pagado)) : null;
        bool ActivaAlCorte(string estado, DateTime? anulada) => estado != "Anulada" || anulada >= corte;

        var proveedorFiltro = Normalizar(filtro.Proveedor);
        var generales = new List<Operacion>();
        var proveedores = new List<Operacion>();
        foreach (var compra in compras)
        {
            if (proveedorFiltro.Length > 0 && !Normalizar(compra.ProveedorNombre).Contains(proveedorFiltro)
                && compra.ProveedorId != filtro.Proveedor) continue;
            if (termino.Length > 0 && !Normalizar($"{compra.Documento} {compra.ProveedorNombre} {compra.Observaciones}").Contains(termino)) continue;
            var activa = ActivaAlCorte(compra.Estado, compra.AnuladaAt);
            var total = activa ? compra.Total : 0m;
            decimal? pagado = !activa ? 0m : compra.Tipo == "Contado" ? total : PagadoCuenta(compra.CuentaPorPagarId);
            decimal? saldo = !activa || compra.Tipo == "Contado" ? 0m : SaldoCuenta(compra.CuentaPorPagarId, total);
            var fila = new Operacion("compra:" + compra.Id, compra.Fecha, compra.SucursalId, nombres[compra.SucursalId],
                string.IsNullOrWhiteSpace(compra.ProveedorId) ? "Compra general" : "Compra a proveedor", compra.ProveedorNombre,
                compra.Documento, compra.Observaciones, total, pagado, saldo, compra.Tipo == "Crédito" ? "Crédito" : compra.FormaPago ?? "No registrado",
                compra.CreatedBy ?? "", activa ? EstadoPago(total, saldo) : "Anulada", detalles.GetValueOrDefault(compra.Id, "Sin artículos históricos registrados"), compra.CuentaPorPagarId);
            (string.IsNullOrWhiteSpace(compra.ProveedorId) ? generales : proveedores).Add(fila);
        }

        var gastos = new List<Operacion>();
        foreach (var gasto in administrativos.Where(x => x.CuentaPorPagarId == null && x.Fecha >= desde && x.Fecha <= hasta))
            gastos.Add(new("gasto-admin:" + gasto.Id, gasto.Fecha, gasto.SucursalId, nombres[gasto.SucursalId], gasto.Tipo,
                gasto.Beneficiario, gasto.Referencia, gasto.Descripcion, gasto.Monto, gasto.Monto, 0m, gasto.FormaPago,
                gasto.CreatedBy, "Pagado", gasto.Observacion));

        var turnoGastos = await (from gasto in db.GastosTurno.AsNoTracking()
                                 join apertura in db.AperturasCaja.AsNoTracking() on gasto.AperturaId equals apertura.Id
                                 where ids.Contains(apertura.SucursalId) && gasto.CreatedAt >= utcInicio && gasto.CreatedAt < utcFin
                                 select new { Gasto = gasto, apertura.SucursalId, apertura.Username }).ToListAsync(ct);
        var cuentasGasto = new HashSet<string>(StringComparer.Ordinal);
        foreach (var registro in turnoGastos)
        {
            using var json = Parsear(registro.Gasto.GastoJson);
            var dato = json.RootElement;
            var tipo = Texto(dato, "tipo");
            if (tipo.Equals("Pago a proveedor", StringComparison.OrdinalIgnoreCase)) continue;
            var monto = Numero(dato, "cantidad");
            var metodo = Texto(dato, "formaPago");
            var cuentaId = Texto(dato, "cuentaPorPagarId");
            if (cuentaId.Length > 0) cuentasGasto.Add(cuentaId);
            var credito = metodo == MedioPagoTurno.Credito;
            var pagado = credito ? PagadoCuenta(cuentaId) : monto;
            var saldo = credito ? SaldoCuenta(cuentaId, monto) : 0m;
            gastos.Add(new("gasto-turno:" + registro.Gasto.Id, DateOnly.FromDateTime(FechaOperativa.AHoraGuatemala(registro.Gasto.CreatedAt)), registro.SucursalId, nombres[registro.SucursalId], tipo,
                Texto(dato, "beneficiario"), Texto(dato, "referencia"), Texto(dato, "descripcion"), monto, pagado, saldo, metodo,
                registro.Username, EstadoPago(monto, saldo), Texto(dato, "observacion"), cuentaId));
        }

        // cierre_gastos proyecta turno_gastos. Solo se usa para cierres históricos sin esa fuente original.
        var gastosHistoricos = await (from gasto in db.GastosCierre.AsNoTracking()
                                      join cierre in db.CierresCaja.AsNoTracking() on gasto.CierreId equals cierre.Id
                                      where ids.Contains(gasto.SucursalId) && gasto.Fecha >= desde && gasto.Fecha <= hasta
                                        && !db.GastosTurno.Any(g => g.AperturaId == cierre.AperturaId)
                                      select new { Gasto = gasto, cierre.Username }).ToListAsync(ct);
        foreach (var registro in gastosHistoricos.Where(x => !x.Gasto.Tipo.Equals("Pago a proveedor", StringComparison.OrdinalIgnoreCase)))
        {
            var gasto = registro.Gasto;
            var credito = gasto.FormaPago == MedioPagoTurno.Credito;
            gastos.Add(new("gasto-cierre:" + gasto.Id, gasto.Fecha, gasto.SucursalId, nombres[gasto.SucursalId], gasto.Tipo,
                gasto.Beneficiario, "", gasto.Descripcion, gasto.Monto, credito ? null : gasto.Monto, credito ? null : 0m,
                gasto.FormaPago, registro.Username, credito ? "Saldo histórico no disponible" : "Pagado", "Gasto histórico del cierre."));
        }
        var pagosGastoIds = turnoGastos.SelectMany(x => x.Gasto.PagoIds).ToHashSet(StringComparer.Ordinal);
        foreach (var pago in pagos.Where(x => x.Fecha >= desde && x.Fecha <= hasta && x.TotalUtilizado > 0
                     && x.CuentaPorPagarId == null && x.PagoAdministrativoId == null
                     && !todosPagoCompraIds.Contains(x.Id) && !pagosGastoIds.Contains(x.Id)))
        {
            using var json = Parsear(pago.ItemsJson);
            var partidas = json.RootElement.ValueKind == JsonValueKind.Array ? json.RootElement.EnumerateArray().ToArray() : [];
            var montoPartidas = partidas.Sum(x => Numero(x, "monto"));
            if (partidas.Length == 0 || Redondear(montoPartidas) != Redondear(pago.TotalUtilizado))
            {
                gastos.Add(new("pago-operativo:" + pago.Id, pago.Fecha, pago.SucursalId, nombres[pago.SucursalId], "Salida operativa",
                    "", "", "Pago operativo registrado", pago.TotalUtilizado, pago.TotalUtilizado, 0m, pago.FormaPago,
                    pago.UsuarioUid ?? "", "Pagado", "El importe procede del total del pago. No existe desglose conciliable por categoría."));
                continue;
            }
            foreach (var (partida, indice) in partidas.Select((x, i) => (x, i)))
                gastos.Add(new("pago-operativo:" + pago.Id + ":" + indice, pago.Fecha, pago.SucursalId, nombres[pago.SucursalId], Texto(partida, "categoria"),
                    "", Texto(partida, "ref"), Texto(partida, "descripcion"), Numero(partida, "monto"), Numero(partida, "monto"), 0m,
                    pago.FormaPago, pago.UsuarioUid ?? "", "Pagado", "Salida operativa registrada sin documento de compra vinculado."));
        }
        gastos = gastos.Where(x => (string.IsNullOrWhiteSpace(filtro.Categoria) || Coincide(x.Categoria, filtro.Categoria))
            && (termino.Length == 0 || Coincide($"{x.Categoria} {x.Beneficiario} {x.Concepto} {x.Documento}", termino))).ToList();

        // Las facturas independientes del legado no están en compras. Excluir las generadas por gastos evita duplicaciones.
        var cuentasCompraIds = await db.Compras.AsNoTracking().Where(x => ids.Contains(x.SucursalId) && x.CuentaPorPagarId != null)
            .Select(x => x.CuentaPorPagarId!).ToListAsync(ct);
        foreach (var cuenta in cuentas.Where(x => x.Fecha >= desde && x.Fecha <= hasta
                     && !cuentasCompraIds.Contains(x.Id) && !cuentasGasto.Contains(x.Id)
                     && !Normalizar(x.Tipo).Contains("interno") && !Normalizar(x.Tipo).Contains("bodega")))
        {
            if (proveedorFiltro.Length > 0 && !Coincide(cuenta.Proveedor, proveedorFiltro) && cuenta.ProveedorId != filtro.Proveedor) continue;
            if (termino.Length > 0 && !Coincide($"{cuenta.Proveedor} {cuenta.Referencia}", termino)) continue;
            var activa = ActivaAlCorte(cuenta.Estado, cuenta.AnuladaAt);
            var monto = activa ? cuenta.Total : 0m;
            var saldo = activa ? SaldoCuenta(cuenta.Id, monto) : 0m;
            var fila = new Operacion("factura:" + cuenta.Id, cuenta.Fecha, cuenta.SucursalId, nombres[cuenta.SucursalId], "Factura histórica",
                cuenta.Proveedor, cuenta.Referencia, "Factura independiente registrada", monto, activa ? PagadoCuenta(cuenta.Id) : 0m, saldo,
                "Crédito", cuenta.CreatedBy ?? "", activa ? EstadoPago(monto, saldo) : "Anulada", "Factura histórica sin artículos registrados.", cuenta.Id);
            (string.IsNullOrWhiteSpace(cuenta.ProveedorId) ? generales : proveedores).Add(fila);
        }

        // Desembolsos: documentos de contado y gastos pagados una vez, más abonos de deuda por fecha.
        bool CoincideProveedorCuenta(string? cuentaId) => proveedorFiltro.Length == 0 || cuentaId != null
            && cuentasPorId.TryGetValue(cuentaId, out var cuenta)
            && (Coincide(cuenta.Proveedor, proveedorFiltro) || cuenta.ProveedorId == filtro.Proveedor);
        var desembolsos = generales.Concat(proveedores).Where(x => x.Metodo != "Crédito").Sum(x => x.Pagado ?? 0m)
            + administrativos.Where(x => x.CuentaPorPagarId != null && x.Fecha >= desde && x.Fecha <= hasta
                && CoincideProveedorCuenta(x.CuentaPorPagarId)).Sum(x => x.Monto)
            + pagos.Where(x => x.Fecha >= desde && x.Fecha <= hasta && x.PagoAdministrativoId == null
                && !todosPagoCompraIds.Contains(x.Id) && x.CuentaPorPagarId != null && CoincideProveedorCuenta(x.CuentaPorPagarId)).Sum(x => x.TotalUtilizado)
            + gastos.Where(x => x.Metodo != MedioPagoTurno.Credito).Sum(x => x.Total);
        // Liquidaciones anuladas después del corte conservan el detalle que permite reconstruir sus abonos.
        foreach (var liquidacion in liquidacionesAnuladas.Where(x => FechaOperativa.AHoraGuatemala(x.FechaAt) >= desde.ToDateTime(TimeOnly.MinValue)
                     && FechaOperativa.AHoraGuatemala(x.FechaAt) < hasta.AddDays(1).ToDateTime(TimeOnly.MinValue)))
            if (liquidacion.Tipo == "proveedor" && proveedorFiltro.Length == 0) desembolsos += liquidacion.Monto;

        var comisiones = await db.CierresCaja.AsNoTracking().Where(x => ids.Contains(x.SucursalId)
            && x.Fecha >= desde && x.Fecha <= hasta && x.ComisionAplicadaAt != null)
            .Select(x => new { x.ComisionTarjetaMonto, x.ComisionPedidosYaMonto }).ToListAsync(ct);
        if (generales.Concat(proveedores).Concat(gastos).Any(x => x.Saldo is null))
            notas.Add("Hay documentos cuyo saldo al corte no puede reconstruirse de forma verificable. Esos importes se muestran como no disponibles y no se sustituyen por cero.");
        notas.Add("Las comisiones proceden de los cierres con comisión aplicada y corresponden a la fecha del turno. SISTEMI no registra liquidaciones recibidas de PedidosYa por venta.");
        if (historiaIncompleta) notas.Add("Existen liquidaciones anuladas después del corte sin desglose suficiente para reconstruir los pagos históricos.");
        return new(inicio, fin, ventasVisibles, generales, proveedores, gastos,
            historiaIncompleta ? null : Redondear(desembolsos), comisiones.Count == 0 ? null : Redondear(comisiones.Sum(x => x.ComisionTarjetaMonto)),
            comisiones.Count == 0 ? null : Redondear(comisiones.Sum(x => x.ComisionPedidosYaMonto)), notas);
    }

    private static IReadOnlyList<SeccionMensual> CrearSecciones(MesDatos actual, MesDatos anterior)
    {
        var secciones = new List<SeccionMensual>();
        var corte = Utc(actual.Fin.AddDays(1));
        bool Anulada(Venta x) => x.Datos.Estado == "Anulada" && (!x.Datos.AnuladaAt.HasValue || x.Datos.AnuladaAt < corte);
        var bruto = Redondear(actual.Ventas.Sum(x => x.Datos.Subtotal));
        var descuento = Redondear(actual.Ventas.Sum(x => x.Datos.DescuentoMonto));
        var ajustes = Redondear(actual.Ventas.Where(Anulada).Sum(x => x.Datos.Total));
        var neto = Redondear(actual.Ventas.Where(x => !Anulada(x)).Sum(x => x.Datos.Total));
        decimal Metodo(string metodo) => Redondear(actual.Ventas.Where(x => !Anulada(x) && x.Datos.FormaPago == metodo).Sum(x => x.Datos.Total));
        var comprasGenerales = Redondear(actual.Generales.Sum(x => x.Total));
        var comprasProveedores = Redondear(actual.Proveedores.Sum(x => x.Total));
        var gastos = Redondear(actual.Gastos.Sum(x => x.Total));
        var resultado = Redondear(neto - comprasGenerales - comprasProveedores - gastos);
        var netoAnterior = Redondear(anterior.Ventas.Where(x => x.Datos.Estado != "Anulada" || x.Datos.AnuladaAt >= Utc(anterior.Fin.AddDays(1))).Sum(x => x.Datos.Total));
        var indicadores = new List<IndicadorMensual>
        {
            I("brutas", "Ventas brutas", bruto, "ventas"), I("descuentos", "Descuentos", descuento, "ventas"),
            I("ajustes", "Anulaciones de ventas", ajustes, "ventas"), I("netas", "Ventas netas", neto, "ventas"),
            I("efectivo", "Ventas en efectivo", Metodo("Efectivo"), "efectivo"), I("tarjetas", "Ventas con tarjeta", Metodo("Tarjeta"), "tarjetas"),
            I("pedidosya", "Ventas PedidosYa", Metodo("PedidosYa"), "pedidosya"), I("generales", "Compras generales", comprasGenerales, "compras-generales"),
            I("proveedores", "Compras a proveedores", comprasProveedores, "compras-proveedores"), I("gastos", "Gastos operativos", gastos, "gastos"),
            I("pagos", "Pagos efectivamente realizados", actual.Pagos, "control", "Desembolsos por fecha de pago, separados de las compras registradas."),
            I("saldo", "Saldo pendiente de compras", SumarDisponible(actual.Generales.Concat(actual.Proveedores).Select(x => x.Saldo)), "compras-proveedores", "Saldo de las compras del período al fin de mes."),
            I("resultado", "Resultado mensual simplificado", resultado, "control", "Ventas netas menos compras y gastos registrados. No representa utilidad neta contable."),
            new("variacion", "Variación de ventas frente al mes anterior", netoAnterior == 0 ? null : Redondear((neto - netoAnterior) / Math.Abs(netoAnterior) * 100), "%", "No calculable cuando el mes anterior no tiene base de ventas.", "comparativo")
        };
        var graficoMetodos = new GraficoMensual("Ventas netas por método de pago", actual.Ventas.Where(x => !Anulada(x))
            .GroupBy(x => x.Datos.FormaPago).Select(x => new DatoGraficoMensual(EtiquetaMetodo(x.Key), Redondear(x.Sum(v => v.Datos.Total))))
            .Where(x => x.Valor > 0).ToArray());
        var distribucion = new GraficoMensual("Compras y gastos registrados", new[] {
            new DatoGraficoMensual("Compras generales", comprasGenerales), new DatoGraficoMensual("Compras a proveedores", comprasProveedores), new DatoGraficoMensual("Gastos operativos", gastos) }.Where(x => x.Valor > 0).ToArray());
        secciones.Add(new("control", "Control general", indicadores, [C("indicador", "Indicador"), C("valor", "Importe", "moneda"), C("detalle", "Criterio")],
            indicadores.Where(x => x.Unidad == "Q").Select(x => F(x.Clave, ("indicador", x.Titulo), ("valor", x.Valor), ("detalle", x.Descripcion))).ToArray(),
            [graficoMetodos, distribucion, new("Ventas y egresos registrados", [new("Ventas netas", neto), new("Compras y gastos", comprasGenerales + comprasProveedores + gastos)])], actual.Notas));

        var ventasColumnas = new[] { C("numero", "Venta"), C("fecha", "Fecha y hora", "fechahora"), C("sucursal", "Sucursal"), C("cajero", "Cajero"), C("modalidad", "Modalidad"), C("metodo", "Método de pago"), C("bruto", "Importe bruto", "moneda"), C("descuento", "Descuento", "moneda"), C("ajuste", "Anulación", "moneda"), C("neto", "Importe neto", "moneda"), C("estado", "Estado al corte") };
        var filasVentas = actual.Ventas.Select(x => new FilaMensual("venta:" + x.Datos.Id, new Dictionary<string, object?> {
            ["numero"] = "#" + x.Datos.Numero, ["fecha"] = x.Datos.CreatedAt, ["sucursal"] = x.Sucursal, ["cajero"] = x.Cajero,
            ["modalidad"] = x.Modalidad, ["metodo"] = EtiquetaMetodo(x.Datos.FormaPago), ["bruto"] = x.Datos.Subtotal, ["descuento"] = x.Datos.DescuentoMonto,
            ["ajuste"] = Anulada(x) ? x.Datos.Total : 0m, ["neto"] = Anulada(x) ? 0m : x.Datos.Total, ["estado"] = Anulada(x) ? "Anulada" : "Completada" },
            $"Caja: {x.Caja} · Turno: {x.Turno}\n{x.Productos}\n{x.Datos.Nota}{(Anulada(x) ? "\nAnulación: " + x.Datos.AnuladaMotivo + " · " + x.Datos.AnuladaAt.HoraGuatemala()?.ToString("dd/MM/yyyy HH:mm") : "")}")).ToArray();
        secciones.Add(new("ventas", "Ventas", [I("brutas", "Ventas brutas", bruto, "ventas"), I("netas", "Ventas netas", neto, "ventas"),
            new("cantidad", "Cantidad de ventas", actual.Ventas.Count, "cantidad", "Incluye las anuladas para auditoría.", "ventas"),
            I("promedio", "Ticket promedio", actual.Ventas.Count(x => !Anulada(x)) is var cantidad && cantidad > 0 ? Redondear(neto / cantidad) : null, "ventas"),
            I("descuentos", "Descuentos", descuento, "ventas"), I("ajustes", "Anulaciones", ajustes, "ventas")], ventasColumnas, filasVentas, [graficoMetodos], actual.Notas));
        foreach (var (clave, titulo, metodo) in new[] { ("efectivo", "Efectivo", "Efectivo"), ("tarjetas", "Tarjetas", "Tarjeta"), ("pedidosya", "PedidosYa", "PedidosYa") })
        {
            var ventasMetodo = actual.Ventas.Where(x => x.Datos.FormaPago == metodo).ToArray();
            var anuladasMetodo = ventasMetodo.Where(Anulada).Sum(x => x.Datos.Total);
            var kpis = new List<IndicadorMensual> { I("cobrado", "Cobros registrados", ventasMetodo.Sum(x => x.Datos.Total), clave),
                new("cantidad", "Operaciones", ventasMetodo.Length, "cantidad", "Ventas con el método registrado.", clave),
                I("ajustes", "Anulaciones registradas", anuladasMetodo, clave), I("neto", "Cobros netos", Metodo(metodo), clave) };
            if (clave != "efectivo") kpis.Add(I("comisiones", "Comisiones registradas", clave == "tarjetas" ? actual.ComisionTarjeta : actual.ComisionPedidosYa, clave, "Cierres del período con comisión aplicada; sin asignación por venta."));
            if (clave == "pedidosya")
            {
                kpis.Add(I("liquidado", "Liquidaciones recibidas", null, clave, "SISTEMI no dispone de registros de conciliación de la plataforma."));
                kpis.Add(I("pendiente", "Saldo de plataforma pendiente", null, clave, "No disponible sin liquidaciones de plataforma registradas."));
            }
            var columnas = new[] { C("fecha", "Fecha y hora", "fechahora"), C("numero", "Venta"), C("sucursal", "Sucursal"), C("cajero", "Cajero"), C("modalidad", "Modalidad"), C("caja", "Caja"), C("turno", "Turno"), C("importe", "Importe cobrado", "moneda"), C("ajuste", "Anulación", "moneda"), C("neto", "Cobro neto", "moneda"), C("referencia", "Referencia"), C("estado", "Estado al corte") };
            var filas = ventasMetodo.Select(x => F("venta:" + x.Datos.Id, ("fecha", x.Datos.CreatedAt), ("numero", "#" + x.Datos.Numero), ("sucursal", x.Sucursal), ("cajero", x.Cajero), ("modalidad", x.Modalidad), ("caja", x.Caja), ("turno", x.Turno), ("importe", x.Datos.Total), ("ajuste", Anulada(x) ? x.Datos.Total : 0m), ("neto", Anulada(x) ? 0m : x.Datos.Total), ("referencia", "No registrada"), ("estado", Anulada(x) ? "Anulada" : "Completada"))).ToArray();
            secciones.Add(new(clave, titulo, kpis, columnas, filas, [], actual.Notas));
        }
        AgregarOperaciones(secciones, "compras-generales", "Compras generales", actual.Generales, actual.Notas);
        AgregarOperaciones(secciones, "compras-proveedores", "Compras a proveedores", actual.Proveedores, actual.Notas);
        AgregarOperaciones(secciones, "gastos", "Gastos operativos", actual.Gastos, actual.Notas);

        var comparativo = new List<FilaMensual>();
        var metricas = new[] { ("Ventas netas", neto, netoAnterior),
            ("Ventas en efectivo", Metodo("Efectivo"), NetoMetodo(anterior, "Efectivo")),
            ("Ventas con tarjeta", Metodo("Tarjeta"), NetoMetodo(anterior, "Tarjeta")),
            ("Ventas PedidosYa", Metodo("PedidosYa"), NetoMetodo(anterior, "PedidosYa")),
            ("Compras generales", comprasGenerales, anterior.Generales.Sum(x => x.Total)),
            ("Compras a proveedores", comprasProveedores, anterior.Proveedores.Sum(x => x.Total)),
            ("Gastos operativos", gastos, anterior.Gastos.Sum(x => x.Total)),
            ("Resultado mensual simplificado", resultado, netoAnterior - anterior.Generales.Sum(x => x.Total) - anterior.Proveedores.Sum(x => x.Total) - anterior.Gastos.Sum(x => x.Total)) };
        foreach (var (nombre, valor, previo) in metricas)
            comparativo.Add(F(nombre, ("indicador", nombre), ("anterior", Redondear(previo)), ("actual", Redondear(valor)), ("diferencia", Redondear(valor - previo)), ("variacion", previo == 0 ? null : Redondear((valor - previo) / Math.Abs(previo) * 100))));
        secciones.Add(new("comparativo", "Comparativo mensual", [], [C("indicador", "Indicador"), C("anterior", anterior.Inicio.ToString("MM/yyyy"), "moneda"), C("actual", actual.Inicio.ToString("MM/yyyy"), "moneda"), C("diferencia", "Diferencia", "moneda"), C("variacion", "Variación", "porcentaje")], comparativo,
            [new("Ventas netas por mes", [new(anterior.Inicio.ToString("MM/yyyy"), Math.Max(0, netoAnterior)), new(actual.Inicio.ToString("MM/yyyy"), Math.Max(0, neto))]),
             new("Compras y gastos por mes", [new(anterior.Inicio.ToString("MM/yyyy"), anterior.Generales.Sum(x => x.Total) + anterior.Proveedores.Sum(x => x.Total) + anterior.Gastos.Sum(x => x.Total)), new(actual.Inicio.ToString("MM/yyyy"), comprasGenerales + comprasProveedores + gastos)])],
            ["La variación no es calculable cuando el mes anterior tiene importe cero. Un rango parcial se compara con los mismos días del mes anterior, ajustados al último día disponible. El resultado simplificado no es utilidad neta contable."]));
        return secciones;
    }

    private static void AgregarOperaciones(List<SeccionMensual> secciones, string clave, string titulo, IReadOnlyList<Operacion> datos, IReadOnlyList<string> notas)
    {
        var indicadores = new List<IndicadorMensual> { I("total", "Total registrado", datos.Sum(x => x.Total), clave),
            new("cantidad", "Registros", datos.Count, "cantidad", "Operaciones del período, incluidas anulaciones identificadas.", clave),
            I("pagado", "Importe pagado al corte", SumarDisponible(datos.Select(x => x.Pagado)), clave),
            I("saldo", "Saldo pendiente al corte", SumarDisponible(datos.Select(x => x.Saldo)), clave) };
        if (clave == "compras-proveedores") indicadores.Add(new("proveedores", "Proveedores con movimiento", datos.Where(x => x.Total > 0).Select(x => x.Beneficiario).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "cantidad", "Proveedores de operaciones vigentes al corte.", clave));
        var columnas = new[] { C("fecha", "Fecha", "fecha"), C("sucursal", "Sucursal"), C("categoria", "Categoría"), C("beneficiario", clave == "gastos" ? "Beneficiario" : "Proveedor"), C("documento", "Documento"), C("concepto", "Concepto"), C("metodo", "Método / condición"), C("total", "Importe registrado", "moneda"), C("pagado", "Pagado al corte", "moneda"), C("saldo", "Saldo al corte", "moneda"), C("estado", "Estado al corte"), C("usuario", "Responsable") };
        var filas = datos.OrderByDescending(x => x.Fecha).ThenBy(x => x.Sucursal).Select(x => new FilaMensual(x.Id, new Dictionary<string, object?> {
            ["fecha"] = x.Fecha, ["sucursal"] = x.Sucursal, ["categoria"] = x.Categoria, ["beneficiario"] = x.Beneficiario, ["documento"] = x.Documento,
            ["concepto"] = x.Concepto, ["metodo"] = x.Metodo, ["total"] = x.Total, ["pagado"] = x.Pagado, ["saldo"] = x.Saldo, ["estado"] = x.Estado, ["usuario"] = x.Usuario }, x.Detalle)).ToArray();
        var grafico = new GraficoMensual(clave == "gastos" ? "Distribución por categoría" : "Compras por proveedor", datos.GroupBy(x => clave == "gastos" ? x.Categoria : x.Beneficiario)
            .Select(x => new DatoGraficoMensual(string.IsNullOrWhiteSpace(x.Key) ? "Sin descripción histórica" : x.Key, Redondear(x.Sum(d => d.Total))))
            .Where(x => x.Valor > 0).OrderByDescending(x => x.Valor).ToArray());
        secciones.Add(new(clave, titulo, indicadores, columnas, filas, [grafico], notas));
    }

    private static decimal NetoMetodo(MesDatos mes, string metodo) => Redondear(mes.Ventas.Where(x => x.Datos.FormaPago == metodo
        && (x.Datos.Estado != "Anulada" || x.Datos.AnuladaAt >= Utc(mes.Fin.AddDays(1)))).Sum(x => x.Datos.Total));
    private static bool CoincideModalidad(Venta venta, string filtro) => string.IsNullOrWhiteSpace(filtro)
        || filtro == "Mesa" && !string.IsNullOrWhiteSpace(venta.Datos.MesaCodigo)
        || filtro == "PedidosYa" && venta.Datos.OrigenPedido == PedidoModalidad.PedidosYa
        || filtro is "ParaLlevar" or "Para llevar" && string.IsNullOrWhiteSpace(venta.Datos.MesaCodigo) && venta.Datos.OrigenPedido != PedidoModalidad.PedidosYa
        || string.Equals(venta.Modalidad, filtro, StringComparison.OrdinalIgnoreCase);
    private static string Normalizar(string? texto) => new string((texto ?? "").Trim().Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).Normalize(NormalizationForm.FormC).ToLowerInvariant();
    private static bool Coincide(string valor, string filtro) => Normalizar(valor).Contains(Normalizar(filtro), StringComparison.Ordinal);
    private static DateTime Utc(DateOnly fecha) => fecha.ToDateTime(new TimeOnly(6, 0), DateTimeKind.Utc);
    private static decimal Redondear(decimal valor) => decimal.Round(valor, 2, MidpointRounding.AwayFromZero);
    private static decimal? SumarDisponible(IEnumerable<decimal?> valores) { var lista = valores.ToArray(); return lista.Any(x => !x.HasValue) ? null : Redondear(lista.Sum(x => x ?? 0m)); }
    private static string EstadoPago(decimal total, decimal? saldo) => saldo is null ? "Saldo no disponible" : saldo <= 0 ? "Pagado" : saldo < total ? "Pago parcial" : "Pendiente";
    private static string EtiquetaMetodo(string metodo) => metodo == ReglasDescuentosPos.FormaPagoCortesia ? "Cortesía" : metodo;
    private static IndicadorMensual I(string clave, string titulo, decimal? monto, string seccion, string descripcion = "") => new(clave, titulo, monto.HasValue ? Redondear(monto.Value) : null, "Q", descripcion, seccion);
    private static ColumnaMensual C(string clave, string titulo, string tipo = "texto") => new(clave, titulo, tipo);
    private static FilaMensual F(string id, params (string Clave, object? Valor)[] valores) => new(id, valores.ToDictionary(x => x.Clave, x => x.Valor, StringComparer.Ordinal));
    private static JsonDocument Parsear(string? json) { try { return JsonDocument.Parse(json ?? "{}"); } catch (JsonException) { return JsonDocument.Parse("{}"); } }
    private static string Texto(JsonElement elemento, string clave) => elemento.ValueKind == JsonValueKind.Object && elemento.TryGetProperty(clave, out var dato) && dato.ValueKind == JsonValueKind.String ? dato.GetString() ?? "" : "";
    private static decimal Numero(JsonElement elemento, string clave) => elemento.ValueKind == JsonValueKind.Object && elemento.TryGetProperty(clave, out var dato) && dato.ValueKind == JsonValueKind.Number && dato.TryGetDecimal(out var monto) ? monto : 0m;
}
