using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class HomeDashboardRepository(ControlOperativoDbContext db, IAgendaRepository agenda) : IHomeDashboardRepository
{
    private sealed record Faltante(string? Producto, string? Insumo, string? Unidad, decimal FaltanteCantidad,
        bool ProductoFaltante, bool RecetaIncompleta, bool PrecioExcepcional);

    public async Task<DashboardFinanzas> ObtenerAsync(string sucursalId, string usuarioUid, string estadoIncidencias,
        DateOnly periodoDesde, DateOnly periodoHasta, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var startOfDay = StartOfGuatemala(today);
        var startOfTomorrow = StartOfGuatemala(today.AddDays(1));
        var thirtyDaysAgo = DateTime.UtcNow.AddDays(-30);
        var branches = await db.Sucursales.AsNoTracking().Where(x => x.Activa && (sucursalId == "all" || x.Id == sucursalId))
            .Select(x => x.Id).ToListAsync(ct);
        var branchNames = await db.Sucursales.AsNoTracking().Where(x => branches.Contains(x.Id))
            .Select(x => new { x.Id, x.Nombre }).ToDictionaryAsync(x => x.Id, x => x.Nombre, ct);

        var debts = await db.CuentasPorPagarResumen.AsNoTracking().Where(x => branches.Contains(x.SucursalId) && x.Saldo > 0)
            .Select(x => new DashboardProveedor(x.Id, x.ProveedorId, x.Proveedor, x.Saldo, x.Estado, x.Vencimiento, x.DiasParaVencer))
            .ToListAsync(ct);
        var overdue = debts.Where(x => x.Estado == "Vencida").ToArray();
        var upcoming = debts.Where(x => x.Estado != "Vencida" && x.DiasParaVencer is >= 0 and <= 7).ToArray();

        var agendaData = await agenda.ListarAsync(sucursalId, usuarioUid, StartOfGuatemala(today), StartOfGuatemala(today.AddDays(8)), ct);
        var deposit = agendaData.Eventos.Where(x => x.Tipo == "Depósito").Sum(x => ParseMoney(x.Descripcion));

        var liquidations = await (from x in db.EstadosLiquidacionCierre.AsNoTracking()
                                  join s in db.Sucursales.AsNoTracking() on x.SucursalId equals s.Id
                                  where branches.Contains(x.SucursalId) && x.EstadoLiquidacion != "Liquidado"
                                  orderby x.Fecha, x.CierreAt
                                  select new DashboardLiquidacion(x.CierreId, x.Fecha, s.Nombre, x.TurnoId ?? "", x.Username,
                                      x.Efectivo, x.Aplicado, x.Pendiente, x.EstadoLiquidacion)).ToListAsync(ct);

        var productIds = await db.Productos.AsNoTracking().Where(p => p.Activo && p.Tipo != "Transformado"
                && !db.Recetas.Any(r => r.ProductoId == p.Id && r.Activa && r.ModoConsumo == "venta"))
            .Select(p => new { p.Id, p.Codigo, p.Nombre, p.Unidad, p.StockMinimo }).ToListAsync(ct);
        var quantities = await db.ExistenciasInventario.AsNoTracking().Where(x => branches.Contains(x.SucursalId))
            .Select(x => new { x.SucursalId, x.ProductoId, x.Cantidad }).ToListAsync(ct);
        var stock = quantities.ToDictionary(x => (x.SucursalId, x.ProductoId), x => x.Cantidad);
        var lowRows = new List<DashboardStockProducto>(); var emptyRows = new List<DashboardStockProducto>();
        foreach (var branch in branches)
        foreach (var product in productIds)
        {
            var quantity = stock.GetValueOrDefault((branch, product.Id));
            var row = new DashboardStockProducto(product.Codigo ?? "", product.Nombre, branchNames.GetValueOrDefault(branch) ?? branch,
                product.Unidad, quantity, product.StockMinimo);
            if (quantity <= 0) emptyRows.Add(row);
            else if (quantity <= product.StockMinimo) lowRows.Add(row);
        }
        var empty = emptyRows.Count; var low = lowRows.Count;

        var salesToday = db.PosVentas.AsNoTracking().Where(x => branches.Contains(x.SucursalId)
            && x.Estado == "Completada" && x.CreatedAt >= startOfDay && x.CreatedAt < startOfTomorrow);
        var salesSummary = await salesToday.GroupBy(_ => 1)
            .Select(group => new { Total = group.Sum(x => x.Total), Tickets = group.Count() })
            .FirstOrDefaultAsync(ct);
        var salesTotal = salesSummary?.Total ?? 0;
        var salesCount = salesSummary?.Tickets ?? 0;
        var soldItems = from item in db.PosVentaItems.AsNoTracking()
                        join sale in salesToday on item.VentaId equals sale.Id
                        select item;
        var grossProfit = await soldItems.Select(x => (decimal?)(x.Subtotal - x.Cantidad * x.CostoUnitario)).SumAsync(ct) ?? 0;
        var productsWithoutCost = await soldItems.Where(x => x.CostoUnitario <= 0)
            .Select(x => x.ProductoId).Distinct().CountAsync(ct);
        var topProductsQuery = from item in soldItems
                               join product in db.Productos.AsNoTracking() on item.ProductoId equals product.Id into productGroup
                               from product in productGroup.DefaultIfEmpty()
                               group item by new
                               {
                                   item.ProductoId,
                                   item.ProductoNombre,
                                   Unidad = product == null ? "Unidad" : product.Unidad
                               } into itemsGroup
                               orderby itemsGroup.Sum(x => x.Cantidad) descending, itemsGroup.Sum(x => x.Subtotal) descending,
                                   itemsGroup.Key.ProductoNombre
                               select new
                               {
                                   itemsGroup.Key.ProductoNombre,
                                   itemsGroup.Key.Unidad,
                                   Cantidad = itemsGroup.Sum(x => x.Cantidad),
                                   Total = itemsGroup.Sum(x => x.Subtotal)
                               };
        var topProducts = await topProductsQuery.Take(5).ToListAsync(ct);

        var purchasesToday = await db.Compras.AsNoTracking().Where(x => x.Estado != "Anulada" && branches.Contains(x.SucursalId) && x.Fecha == today)
            .Select(x => (decimal?)x.Total).SumAsync(ct) ?? 0;
        var administrativeExpenses = await db.PagosAdministrativos.AsNoTracking()
            .Where(x => branches.Contains(x.SucursalId) && x.Fecha == today && x.CuentaPorPagarId == null)
            .Select(x => (decimal?)x.Monto).SumAsync(ct) ?? 0;
        var closedTurnExpenses = await db.GastosCierre.AsNoTracking()
            .Where(x => branches.Contains(x.SucursalId) && x.Fecha == today)
            .Select(x => (decimal?)x.Monto).SumAsync(ct) ?? 0;
        var openTurnExpenseJson = await (from expense in db.GastosTurno.AsNoTracking()
                                         join opening in db.AperturasCaja.AsNoTracking() on expense.AperturaId equals opening.Id
                                         where branches.Contains(opening.SucursalId) && opening.Fecha == today && opening.Estado == "Abierto"
                                         select expense.GastoJson).ToListAsync(ct);
        var openTurnExpenses = openTurnExpenseJson.Sum(ReadExpenseAmount);

        var periodDays = periodoHasta.DayNumber - periodoDesde.DayNumber + 1;
        var previousHasta = periodoDesde.AddDays(-1);
        var previousDesde = previousHasta.AddDays(-periodDays + 1);
        var queryDesde = StartOfGuatemala(previousDesde);
        var queryHasta = StartOfGuatemala(periodoHasta.AddDays(1));
        var periodSalesRows = await db.PosVentas.AsNoTracking()
            .Where(x => branches.Contains(x.SucursalId) && x.Estado == "Completada" && x.CreatedAt >= queryDesde && x.CreatedAt < queryHasta)
            .GroupBy(x => DateOnly.FromDateTime(x.CreatedAt.AddHours(-6)))
            .Select(group => new { Fecha = group.Key, Total = group.Sum(x => x.Total), Tickets = group.Count() }).ToListAsync(ct);
        var periodSalesByDay = periodSalesRows.ToDictionary(x => x.Fecha, x => (Total: x.Total, Tickets: x.Tickets));
        var periodPurchases = await db.Compras.AsNoTracking()
            .Where(x => x.Estado != "Anulada" && branches.Contains(x.SucursalId) && x.Fecha >= previousDesde && x.Fecha <= periodoHasta)
            .GroupBy(x => x.Fecha).Select(group => new { Fecha = group.Key, Total = group.Sum(x => x.Total) }).ToListAsync(ct);
        var periodAdminExpenses = await db.PagosAdministrativos.AsNoTracking()
            .Where(x => branches.Contains(x.SucursalId) && x.Fecha >= previousDesde && x.Fecha <= periodoHasta && x.CuentaPorPagarId == null)
            .GroupBy(x => new { x.Fecha, x.Tipo }).Select(group => new { group.Key.Fecha, group.Key.Tipo, Total = group.Sum(x => x.Monto) }).ToListAsync(ct);
        var periodClosedExpenses = await db.GastosCierre.AsNoTracking()
            .Where(x => branches.Contains(x.SucursalId) && x.Fecha >= previousDesde && x.Fecha <= periodoHasta)
            .GroupBy(x => new { x.Fecha, x.Tipo }).Select(group => new { group.Key.Fecha, group.Key.Tipo, Total = group.Sum(x => x.Monto) }).ToListAsync(ct);
        var periodOpenExpenseRows = await (from expense in db.GastosTurno.AsNoTracking()
                                           join opening in db.AperturasCaja.AsNoTracking() on expense.AperturaId equals opening.Id
                                           where branches.Contains(opening.SucursalId) && opening.Fecha >= previousDesde
                                               && opening.Fecha <= periodoHasta && opening.Estado == "Abierto"
                                           select new { opening.Fecha, expense.GastoJson }).ToListAsync(ct);
        var currentPurchases = periodPurchases.Where(x => x.Fecha >= periodoDesde && x.Fecha <= periodoHasta).Sum(x => x.Total);
        var previousPurchases = periodPurchases.Where(x => x.Fecha >= previousDesde && x.Fecha <= previousHasta).Sum(x => x.Total);
        var currentAdminExpenses = periodAdminExpenses.Where(x => x.Fecha >= periodoDesde && x.Fecha <= periodoHasta);
        var previousAdminExpenses = periodAdminExpenses.Where(x => x.Fecha >= previousDesde && x.Fecha <= previousHasta);
        var currentClosedExpenses = periodClosedExpenses.Where(x => x.Fecha >= periodoDesde && x.Fecha <= periodoHasta);
        var previousClosedExpenses = periodClosedExpenses.Where(x => x.Fecha >= previousDesde && x.Fecha <= previousHasta);
        var currentOpenExpenses = periodOpenExpenseRows.Where(x => x.Fecha >= periodoDesde && x.Fecha <= periodoHasta).ToArray();
        var previousOpenExpenses = periodOpenExpenseRows.Where(x => x.Fecha >= previousDesde && x.Fecha <= previousHasta).ToArray();
        var currentExpenseTotal = currentAdminExpenses.Sum(x => x.Total) + currentClosedExpenses.Sum(x => x.Total)
            + currentOpenExpenses.Sum(x => ReadExpenseAmount(x.GastoJson));
        var previousExpenseTotal = previousAdminExpenses.Sum(x => x.Total) + previousClosedExpenses.Sum(x => x.Total)
            + previousOpenExpenses.Sum(x => ReadExpenseAmount(x.GastoJson));
        var providerPaymentsByPeriod = await db.PagosProveedor.AsNoTracking()
            .Where(x => branches.Contains(x.SucursalId) && x.Fecha >= previousDesde && x.Fecha <= periodoHasta)
            .GroupBy(x => x.Fecha).Select(group => new { Fecha = group.Key, Total = group.Sum(x => x.TotalUtilizado) }).ToListAsync(ct);
        var currentProviderPayments = providerPaymentsByPeriod.Where(x => x.Fecha >= periodoDesde && x.Fecha <= periodoHasta).Sum(x => x.Total);
        var previousProviderPayments = providerPaymentsByPeriod.Where(x => x.Fecha >= previousDesde && x.Fecha <= previousHasta).Sum(x => x.Total);
        var expenseCategories = currentAdminExpenses.Select(x => new { Nombre = x.Tipo, x.Total })
            .Concat(currentClosedExpenses.Select(x => new { Nombre = x.Tipo, x.Total }))
            .Concat(currentOpenExpenses.Select(x => new { Nombre = ReadExpenseCategory(x.GastoJson), Total = ReadExpenseAmount(x.GastoJson) }))
            .GroupBy(x => string.IsNullOrWhiteSpace(x.Nombre) ? "Otros" : x.Nombre.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => new DashboardGastoCategoria(group.Key, decimal.Round(group.Sum(x => x.Total), 2, MidpointRounding.AwayFromZero)))
            .OrderByDescending(x => x.Monto).Take(8).ToArray();
        var periodSalesAndExpenses = Enumerable.Range(0, periodDays).Select(offset => periodoDesde.AddDays(offset))
            .Select(date => new DashboardVentaEgresoDia(date,
                decimal.Round(periodSalesByDay.GetValueOrDefault(date).Total, 2, MidpointRounding.AwayFromZero),
                decimal.Round(currentAdminExpenses.Where(x => x.Fecha == date).Sum(x => x.Total)
                    + currentClosedExpenses.Where(x => x.Fecha == date).Sum(x => x.Total)
                    + currentOpenExpenses.Where(x => x.Fecha == date).Sum(x => ReadExpenseAmount(x.GastoJson)), 2, MidpointRounding.AwayFromZero),
                periodSalesByDay.GetValueOrDefault(date).Tickets))
            .ToArray();
        var currentSalesTotal = periodSalesByDay.Where(x => x.Key >= periodoDesde && x.Key <= periodoHasta).Sum(x => x.Value.Total);
        var previousSalesTotal = periodSalesByDay.Where(x => x.Key >= previousDesde && x.Key <= previousHasta).Sum(x => x.Value.Total);
        var currentSupplierBalances = debts.Where(x => x.Saldo > 0).OrderByDescending(x => x.Saldo).Take(8).ToArray();
        var periodSummary = new DashboardPeriodo(periodoDesde, periodoHasta,
            decimal.Round(currentSalesTotal, 2, MidpointRounding.AwayFromZero), decimal.Round(previousSalesTotal, 2, MidpointRounding.AwayFromZero),
            decimal.Round(currentPurchases, 2, MidpointRounding.AwayFromZero), decimal.Round(previousPurchases, 2, MidpointRounding.AwayFromZero),
            decimal.Round(currentExpenseTotal, 2, MidpointRounding.AwayFromZero), decimal.Round(previousExpenseTotal, 2, MidpointRounding.AwayFromZero),
            decimal.Round(currentProviderPayments, 2, MidpointRounding.AwayFromZero), decimal.Round(previousProviderPayments, 2, MidpointRounding.AwayFromZero),
            decimal.Round(debts.Sum(x => x.Saldo), 2, MidpointRounding.AwayFromZero),
            debts.Where(x => x.Saldo > 0).Select(x => x.ProveedorId ?? x.Nombre).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            low, empty, periodSalesAndExpenses, expenseCategories, currentSupplierBalances);

        var openCashRegisters = await (from opening in db.AperturasCaja.AsNoTracking()
                                       join branch in db.Sucursales.AsNoTracking() on opening.SucursalId equals branch.Id
                                       join shift in db.TurnosCaja.AsNoTracking() on opening.TurnoId equals shift.Id
                                       where branches.Contains(opening.SucursalId) && opening.Estado == "Abierto"
                                       orderby branch.Nombre, opening.InicioAt
                                       select new DashboardCajaAbierta(branch.Nombre, opening.Username, shift.Nombre, opening.InicioAt))
            .ToListAsync(ct);
        var dailySummary = new DashboardResumenDia(decimal.Round(salesTotal, 2, MidpointRounding.AwayFromZero), salesCount,
            decimal.Round(purchasesToday, 2, MidpointRounding.AwayFromZero),
            decimal.Round(administrativeExpenses + closedTurnExpenses + openTurnExpenses, 2, MidpointRounding.AwayFromZero),
            decimal.Round(grossProfit, 2, MidpointRounding.AwayFromZero), productsWithoutCost,
            topProducts.Select(x => new DashboardProductoMasVendido(x.ProductoNombre, x.Unidad, x.Cantidad, x.Total)).ToArray(),
            openCashRegisters,
            emptyRows.OrderBy(x => x.Actual).ThenBy(x => x.Nombre).Take(50).ToArray(),
            lowRows.OrderBy(x => x.Actual).ThenBy(x => x.Nombre).Take(50).ToArray());

        var incidenceBase = from i in db.PosIncidencias.AsNoTracking()
                            join v in db.PosVentas.AsNoTracking() on i.VentaId equals v.Id
                            join s in db.Sucursales.AsNoTracking() on i.SucursalId equals s.Id
                            join u in db.Usuarios.AsNoTracking() on i.CajeroUid equals u.Uid
                            join ru0 in db.Usuarios.AsNoTracking() on i.ResueltaPor equals ru0.Uid into resolverGroup
                            from resolver in resolverGroup.DefaultIfEmpty()
                            where branches.Contains(i.SucursalId)
                            select new { Inc = i, Sale = v, Branch = s.Nombre, Cashier = u.Username, Resolver = resolver != null ? resolver.Username : null };
        var rawIncidents = await incidenceBase.Where(x => estadoIncidencias == "Todas"
                || (estadoIncidencias == "Abiertas" && x.Inc.Estado != "Resuelta") || x.Inc.Estado == estadoIncidencias)
            .OrderBy(x => x.Inc.Estado == "Pendiente" ? 0 : x.Inc.Estado == "En revisión" ? 1 : 2)
            .ThenByDescending(x => x.Inc.CreatedAt).Take(200)
            .Select(x => new { x.Inc.Id, x.Inc.VentaId, x.Inc.SucursalId, x.Branch, x.Cashier, x.Sale.Numero, x.Sale.Total,
                x.Sale.AutorizacionMotivo, x.Inc.Tipo, x.Inc.Estado, x.Inc.CreatedAt, x.Resolver, x.Inc.Detalle }).ToListAsync(ct);
        var incidences = rawIncidents.Select(x => new DashboardIncidencia(x.Id, x.VentaId, x.SucursalId, x.Branch, x.Cashier,
            x.Numero, x.Total, x.AutorizacionMotivo, x.Tipo, x.Estado, x.CreatedAt, x.Resolver, ParseDetails(x.Detalle))).ToArray();
        var incidentTotals = await (from i in db.PosIncidencias.AsNoTracking()
                                    join v in db.PosVentas.AsNoTracking() on i.VentaId equals v.Id
                                    where branches.Contains(i.SucursalId) && i.CreatedAt >= thirtyDaysAgo
                                    select new { v.Id, v.Total }).ToListAsync(ct);

        var pendingClosures = await db.CierresCaja.AsNoTracking().Where(x => branches.Contains(x.SucursalId)
                && x.Estado == "Cerrado" && x.AperturaId != null && x.SistemaRegistradoAt == null)
            .Select(x => new { x.Id, x.Fecha, x.TurnoId, x.Username }).ToListAsync(ct);
        var pendingCorrections = await (from request in db.SolicitudesCorreccionCierre.AsNoTracking()
                                        join close in db.CierresCaja.AsNoTracking() on request.CierreId equals close.Id
                                        where request.Estado == "Pendiente" && branches.Contains(request.SucursalId)
                                        select new { request.Id, request.CierreId, request.Motivo, request.SolicitadoPorJson,
                                            Fecha = close.Fecha, close.TurnoId }).ToListAsync(ct);

        var followups = new List<DashboardSeguimiento>();
        followups.AddRange(debts.Where(x => x.Estado == "Vencida" || x.DiasParaVencer is >= 0 and <= 7).Select(x =>
            new DashboardSeguimiento("cxp-" + x.Id, "Proveedor", x.Nombre, x.Saldo, x.Vencimiento ?? today,
                x.DiasParaVencer, x.Estado, "ver", x.ProveedorId)));
        var paidRecently = await (from c in db.CuentasPorPagarResumen.AsNoTracking()
                                  join p in db.PagosProveedor.AsNoTracking() on c.Id equals p.CuentaPorPagarId
                                  where branches.Contains(c.SucursalId) && c.Estado == "Pagada" && p.CreatedAt >= DateTime.UtcNow.AddDays(-7)
                                  group new { c, p } by new { c.Id, c.Proveedor, c.ProveedorId, c.Referencia, c.Vencimiento, c.Total } into g
                                  select new { g.Key.Id, g.Key.Proveedor, g.Key.ProveedorId, g.Key.Referencia, g.Key.Vencimiento, g.Key.Total,
                                      PagadaAt = g.Max(x => x.p.CreatedAt) }).ToListAsync(ct);
        followups.AddRange(paidRecently.Select(x => new DashboardSeguimiento("cxp-" + x.Id, "Proveedor",
            x.Proveedor + (string.IsNullOrWhiteSpace(x.Referencia) ? "" : " · Doc. " + x.Referencia), x.Total,
            x.Vencimiento ?? DateOnly.FromDateTime(x.PagadaAt.AddHours(-6)), null, "Completado", "ver", x.ProveedorId)));
        if (deposit > 0) followups.Add(new DashboardSeguimiento("deposito", "Depósito", "Depósito pendiente de registrar", deposit, today, 0, "Hoy", "registrar"));
        followups.AddRange(liquidations.Select(x => new DashboardSeguimiento("liq-" + x.CierreId, "Liquidación",
            $"Liquidar cierre {TurnoName(x.TurnoId).ToLowerInvariant()} · {x.Cajero}", decimal.Round(x.Pendiente, 2), x.Fecha,
            x.Fecha.DayNumber - today.DayNumber, Classify(x.Fecha.DayNumber - today.DayNumber), "liquidar", null, x.CierreId)));
        foreach (var request in pendingCorrections)
            followups.Add(new DashboardSeguimiento("solcor-" + request.Id, "Cierre", $"Solicitud de corrección · {ActorName(request.SolicitadoPorJson)}: {request.Motivo}",
                null, request.Fecha, request.Fecha.DayNumber - today.DayNumber, "Hoy", "revisar", null, request.CierreId));
        foreach (var close in pendingClosures)
            followups.Add(new DashboardSeguimiento("cierre-" + close.Id, "Cierre", $"Revisar cuadre {TurnoName(close.TurnoId).ToLowerInvariant()} · {close.Username}",
                null, close.Fecha, close.Fecha.DayNumber - today.DayNumber, Classify(close.Fecha.DayNumber - today.DayNumber), "revisar", null, close.Id));
        followups.AddRange(agendaData.Eventos.Where(x => x.Tipo == "Tarea").Select(x =>
        {
            var date = DateOnly.FromDateTime(x.InicioAt.AddHours(-6)); var days = date.DayNumber - today.DayNumber;
            var state = x.Estado == "Completado" ? "Completado" : Classify(days);
            return new DashboardSeguimiento("tarea-" + x.Id, "Tarea", x.Titulo, null, date, days, state, "ver", null, null, x.Id);
        }));

        var ordered = followups.OrderBy(x => x.Estado switch { "Vencido" => 0, "Hoy" => 1, "Próximo" => 2, "Completado" => 3, _ => 2 })
            .ThenBy(x => x.DiasParaVencer ?? 9999).ThenBy(x => x.Descripcion, StringComparer.CurrentCulture).ToArray();
        var totalDebt = debts.Sum(x => x.Saldo);
        return new DashboardFinanzas(deposit, totalDebt, debts.Select(x => x.ProveedorId ?? x.Nombre).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            upcoming.Length, overdue.Select(x => x.ProveedorId ?? x.Nombre).Distinct(StringComparer.OrdinalIgnoreCase).Count(), overdue.Sum(x => x.Saldo), upcoming.Sum(x => x.Saldo), 7,
            low, empty, incidentTotals.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count(), incidentTotals.GroupBy(x => x.Id).Sum(x => x.First().Total), 30,
            decimal.Round(liquidations.Sum(x => Math.Max(0, x.Pendiente)), 2), liquidations.Count(x => x.Estado == "Pendiente"),
            liquidations.Count(x => x.Estado == "Parcial"), liquidations, ordered, incidences, dailySummary, periodSummary);
    }

    public async Task ActualizarIncidenciaAsync(string id, string sucursalAlcance, string estado, string actorUid, string actorNombre,
        string actorRol, string? ip, CancellationToken ct)
    {
        if (estado is not ("En revisión" or "Resuelta")) throw new ArgumentException("Estado de incidencia inválido.");
        var incidence = await db.PosIncidencias.FirstOrDefaultAsync(x => x.Id == id
            && (sucursalAlcance == "all" || x.SucursalId == sucursalAlcance), ct)
            ?? throw new KeyNotFoundException("Incidencia no encontrada.");
        var previous = incidence.Estado;
        incidence.Estado = estado; incidence.ResueltaPor = estado == "Resuelta" ? actorUid : null;
        incidence.ResueltaAt = estado == "Resuelta" ? DateTime.UtcNow : null; incidence.UpdatedAt = DateTime.UtcNow;
        db.Bitacora.Add(new BitacoraEvento { UsuarioUid = actorUid, UsuarioNombre = actorNombre, Rol = actorRol,
            SucursalId = incidence.SucursalId, Modulo = "POS", Accion = estado == "Resuelta" ? "Resolver incidencia" : "Revisar incidencia",
            Entidad = "Incidencia de venta", EntidadId = incidence.Id, Descripcion = $"Estado: {previous} → {estado}", Resultado = "Exitoso", Ruta = "/finanzas/dashboard", Ip = ip });
        await db.SaveChangesAsync(ct);
    }

    private static IReadOnlyList<DashboardIncidenciaDetalle> ParseDetails(string json)
    {
        try
        {
            var rows = JsonSerializer.Deserialize<List<Dictionary<string, JsonElement>>>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
            string? StringValue(Dictionary<string, JsonElement> row, string name) => row.FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Value.ValueKind == JsonValueKind.String
                ? row.FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Value.GetString() : null;
            decimal Number(Dictionary<string, JsonElement> row, string name) => row.FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Value.ValueKind == JsonValueKind.Number
                && row.FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Value.TryGetDecimal(out var value) ? value : 0;
            bool Bool(Dictionary<string, JsonElement> row, string name) => row.FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Value.ValueKind == JsonValueKind.True;
            return rows.Select(row => new DashboardIncidenciaDetalle(StringValue(row, "producto") ?? "", StringValue(row, "insumo") ?? "",
                StringValue(row, "unidad") ?? "", Number(row, "faltante"), Bool(row, "productoFaltante"), Bool(row, "recetaIncompleta"), Bool(row, "precioExcepcional"))).ToArray();
        }
        catch (JsonException) { return []; }
    }
    private static decimal ParseMoney(string value)
    {
        var match = System.Text.RegularExpressions.Regex.Match(value, @"Q\s*(-?[\d,.]+)");
        return match.Success && decimal.TryParse(match.Groups[1].Value.Replace(",", ""), out var amount) ? amount : 0;
    }
    private static string ActorName(string json)
    {
        try { using var doc = JsonDocument.Parse(json); return doc.RootElement.TryGetProperty("username", out var x) ? x.GetString() ?? "" : ""; }
        catch (JsonException) { return ""; }
    }
    private static DateTime StartOfGuatemala(DateOnly date) => new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(-6)).UtcDateTime;
    private static decimal ReadExpenseAmount(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("cantidad", out var amount) && amount.TryGetDecimal(out var value)
                ? value : 0;
        }
        catch (JsonException) { return 0; }
    }
    private static string ReadExpenseCategory(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("tipo", out var type) && type.ValueKind == JsonValueKind.String
                ? type.GetString() ?? "" : "";
        }
        catch (JsonException) { return ""; }
    }
    private static string TurnoName(string? id) => id switch { "dia" => "Día", "noche" => "Noche", "dia_completo" => "Día completo", _ => "turno" };
    private static string Classify(int days) => days < 0 ? "Vencido" : days == 0 ? "Hoy" : "Próximo";
}
