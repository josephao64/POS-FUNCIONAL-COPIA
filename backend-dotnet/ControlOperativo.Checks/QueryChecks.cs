using System.Data;
using System.Data.Common;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

// Ejecuta la traducción real del proveedor Npgsql. Los interceptores impiden abrir
// conexiones y devuelven lectores vacíos; esto no sustituye comparación de cifras.
static class QueryChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var commands = new EmptyCommands();
        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=checks;Username=checks;Pooling=false")
            .AddInterceptors(new NoConnection(), commands).Options;
        await using var db = new ControlOperativoDbContext(options);
        var trendSql = db.PosVentas.AsNoTracking()
            .Where(x => x.Estado == "Completada" && x.CreatedAt >= DateTime.UtcNow.AddDays(-7))
            .GroupBy(x => DateOnly.FromDateTime(x.CreatedAt.AddHours(-6)))
            .Select(group => new { Fecha = group.Key, Total = group.Sum(x => x.Total), Tickets = group.Count() })
            .ToQueryString();
        check(trendSql.Contains("GROUP BY") && trendSql.Contains("pos_ventas")
            && trendSql.Contains("INTERVAL '-6 hours'") && trendSql.Contains("AS date"),
            "EF traduce tendencia de ventas por fecha operativa de Guatemala");
        await new ProveedoresRepository(db).ListarAsync("s1", default);
        check(commands.Sql.Last().Contains("proveedores"), "EF traduce el catálogo de proveedores para admin");
        await new ProveedoresRepository(db).ListarAsync("all", default);
        check(commands.Sql.Last().Contains("proveedores"), "EF traduce el catálogo global para superadmin");
        commands.Sql.Clear();
        var repository = new ReportesRepository(db);
        var date = new DateOnly(2026, 11, 3);
        await repository.CuentasPorPagarAsync("s1", default);
        check(commands.Sql.Last().Contains("dias_para_vencer") && commands.Sql.Last().Contains("v_cuentas_por_pagar"),
            "EF traduce cuentas y días de vencimiento desde la vista PostgreSQL");
        await repository.ProveedoresAsync("s1", date, date, default);
        check(commands.Sql.Last().Contains("total_utilizado") && commands.Sql.Last().Contains("COALESCE"),
            "EF traduce agregados correlacionados de proveedores y ceros sin movimientos");
        await repository.ComprasProductosAsync(new(date, date, "s1", null, null), default);
        check(commands.Sql.Any(sql => sql.Contains("GROUP BY") && sql.Contains("count(DISTINCT")),
            "EF traduce compras agrupadas y conteo de compras distintas");
        check(commands.Sql.Count == 5, "Se tradujeron las cinco consultas sin abrir una conexión real");
        await repository.CuentasBancariasAsync("s1", default);
        check(commands.Sql.Last().Contains("cuenta_bancaria_sucursales"), "Opciones bancarias respetan asociación por sucursal");
        await repository.BancosAsync(new(date, date, "s1", "Banco ' --", "b1", "entrada", false), default);
        var sqlBancos = commands.Sql.Last();
        check(sqlBancos.Contains("PARTITION BY mv.cuenta_id ORDER BY mv.fecha, mv.created_at, mv.id")
            && sqlBancos.IndexOf("OVER", StringComparison.Ordinal) < sqlBancos.IndexOf("WHERE m.fecha", StringComparison.Ordinal),
            "Saldo bancario se calcula por cuenta antes de los filtros del periodo");
        check(!sqlBancos.Contains("Banco ' --") && sqlBancos.Contains("EXISTS") && sqlBancos.Contains("estado = 'Registrado'"),
            "SQL bancario parametrizado conserva alcance y excluye anulados del saldo");
        check(sqlBancos.Contains("categoria_credito") && sqlBancos.Contains("TotalCategoriaCredito")
            && sqlBancos.Contains("PARTITION BY m.categoria_credito"),
            "SQL clasifica y agrega créditos por origen dentro del periodo filtrado");
        await repository.BancosAsync(new(date, date, "all", null, null, null, true), default);
        check(commands.Sql.Last().Contains("WITH libro"), "EF prepara consulta bancaria global con filtros opcionales vacíos");

        var periodFrom = new DateOnly(2026, 11, 1);
        var periodTo = new DateOnly(2026, 11, 30);
        var periodSalesSql = db.PosVentas.AsNoTracking()
            .Where(x => x.SucursalId == "s1" && x.Estado == "Completada"
                && x.CreatedAt >= new DateTimeOffset(periodFrom.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(-6)).UtcDateTime
                && x.CreatedAt < new DateTimeOffset(periodTo.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(-6)).UtcDateTime)
            .GroupBy(x => DateOnly.FromDateTime(x.CreatedAt.AddHours(-6)))
            .Select(group => new { Fecha = group.Key, Total = group.Sum(x => x.Total), Tickets = group.Count() }).ToQueryString();
        check(periodSalesSql.Contains("GROUP BY") && periodSalesSql.Contains("INTERVAL '-6 hours'")
            && periodSalesSql.Contains("sucursal_id"), "EF traduce ventas diarias y sucursal para resultados del periodo");
        var periodExpenseSql = db.PagosAdministrativos.AsNoTracking()
            .Where(x => x.SucursalId == "s1" && x.Fecha >= periodFrom && x.Fecha <= periodTo && x.CuentaPorPagarId == null)
            .GroupBy(x => new { x.Fecha, x.Tipo })
            .Select(group => new { group.Key.Fecha, group.Key.Tipo, Total = group.Sum(x => x.Monto) }).ToQueryString();
        check(periodExpenseSql.Contains("GROUP BY") && periodExpenseSql.Contains("cuenta_por_pagar_id IS NULL")
            && periodExpenseSql.Contains("tipo"), "EF traduce gastos por día y categoría sin duplicar cuentas por pagar");
        var periodPaymentsSql = db.PagosProveedor.AsNoTracking()
            .Where(x => x.SucursalId == "s1" && x.Fecha >= periodFrom && x.Fecha <= periodTo)
            .GroupBy(x => x.Fecha).Select(group => new { Fecha = group.Key, Total = group.Sum(x => x.TotalUtilizado) }).ToQueryString();
        check(periodPaymentsSql.Contains("GROUP BY") && periodPaymentsSql.Contains("total_utilizado")
            && periodPaymentsSql.Contains("sucursal_id"), "EF traduce pagos a proveedores por periodo y sucursal");

        commands.Sql.Clear();
        await repository.ComprasGastosAsync(new(periodFrom, periodTo, "all", "todos", "Proveedor QA", "Efectivo"), default);
        check(commands.Sql.Count >= 6 && commands.Sql.Any(sql => sql.Contains("ILIKE")
                && sql.Contains("cuentas_por_pagar") && sql.Contains("pagos_administrativos"))
            && commands.Sql.Any(sql => sql.Contains("pagos") && sql.Contains("cuenta_por_pagar_id")),
            "EF traduce compras y gastos con búsqueda de proveedor, abonos a facturas y filtros por sucursal/periodo");
    }
}
sealed class NoConnection : DbConnectionInterceptor
{
    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
        ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(InterceptionResult.Suppress());
}
sealed class EmptyCommands : DbCommandInterceptor
{
    public List<string> Sql { get; } = [];
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Sql.Add(command.CommandText);
        var table = new DataTable();
        if (command.CommandText.Contains("WITH libro"))
            foreach (var column in new[] { "Id", "Fecha", "CuentaId", "Cuenta", "Sucursal", "Naturaleza", "Tipo", "Descripcion", "Referencia", "Origen", "Estado", "Monto", "Saldo", "CategoriaCredito", "CantidadCategoriaCredito", "TotalCategoriaCredito" }) table.Columns.Add(column);
        return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(table.CreateDataReader()));
    }
}
