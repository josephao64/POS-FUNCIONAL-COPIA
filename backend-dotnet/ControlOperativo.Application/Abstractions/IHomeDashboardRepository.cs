namespace ControlOperativo.Application.Abstractions;

public sealed record DashboardProveedor(string Id, string? ProveedorId, string Nombre, decimal Saldo, string Estado, DateOnly? Vencimiento, int? DiasParaVencer);
public sealed record DashboardIncidenciaDetalle(string Producto, string Insumo, string Unidad, decimal Faltante,
    bool ProductoFaltante, bool RecetaIncompleta, bool PrecioExcepcional);
public sealed record DashboardIncidencia(string Id, string VentaId, string SucursalId, string Sucursal, string Cajero,
    long VentaNumero, decimal VentaTotal, string Motivo, string Tipo, string Estado, DateTime CreatedAt,
    string? ResueltaPor, IReadOnlyList<DashboardIncidenciaDetalle> Detalle);
public sealed record DashboardLiquidacion(string CierreId, DateOnly Fecha, string Sucursal, string TurnoId, string Cajero,
    decimal Efectivo, decimal Aplicado, decimal Pendiente, string Estado);
public sealed record DashboardSeguimiento(string Id, string Tipo, string Descripcion, decimal? Monto, DateOnly Vencimiento,
    int? DiasParaVencer, string Estado, string Accion, string? ProveedorId = null, string? CierreId = null, string? TareaId = null);
public sealed record DashboardProductoMasVendido(string Nombre, string Unidad, decimal Cantidad, decimal Total);
public sealed record DashboardStockProducto(string Codigo, string Nombre, string Sucursal, string Unidad, decimal Actual, decimal Minimo);
public sealed record DashboardVentaEgresoDia(DateOnly Fecha, decimal Ventas, decimal Egresos, int Tickets);
public sealed record DashboardGastoCategoria(string Nombre, decimal Monto);
public sealed record DashboardPeriodo(DateOnly Desde, DateOnly Hasta, decimal Ventas, decimal VentasAnterior,
    decimal Compras, decimal ComprasAnterior, decimal Gastos, decimal GastosAnterior,
    decimal PagosProveedores, decimal PagosProveedoresAnterior, decimal SaldoProveedores,
    int ProveedoresConSaldo, int StockBajo, int StockAgotado,
    IReadOnlyList<DashboardVentaEgresoDia> VentasYGastosDiarios,
    IReadOnlyList<DashboardGastoCategoria> GastosPorCategoria,
    IReadOnlyList<DashboardProveedor> SaldosProveedores);
public sealed record DashboardCajaAbierta(string Sucursal, string Cajero, string Turno, DateTime InicioAt);
public sealed record DashboardResumenDia(decimal Ventas, int Tickets, decimal Compras, decimal Gastos,
    decimal UtilidadBrutaEstimada, int ProductosSinCosto, IReadOnlyList<DashboardProductoMasVendido> ProductosMasVendidos,
    IReadOnlyList<DashboardCajaAbierta> CajasAbiertas,
    IReadOnlyList<DashboardStockProducto> ProductosAgotados, IReadOnlyList<DashboardStockProducto> ExistenciaBaja);
public sealed record DashboardFinanzas(decimal DepositoPendiente, decimal TotalProveedores, int ProveedoresConSaldo,
    int PagosProximos, int ProveedoresVencidos, decimal MontoVencido, decimal MontoProximo, int DiasProximos,
    int StockBajo, int StockAgotado, int VentasConFaltantes, decimal MontoVentasConFaltantes, int PeriodoVentasDias,
    decimal LiquidacionPendiente, int CierresPendientes, int CierresParciales,
    IReadOnlyList<DashboardLiquidacion> Liquidaciones, IReadOnlyList<DashboardSeguimiento> Seguimientos,
    IReadOnlyList<DashboardIncidencia> Incidencias, DashboardResumenDia ResumenDia, DashboardPeriodo Periodo);

public interface IHomeDashboardRepository
{
    Task<DashboardFinanzas> ObtenerAsync(string sucursalId, string usuarioUid, string estadoIncidencias,
        DateOnly periodoDesde, DateOnly periodoHasta, CancellationToken ct);
    Task ActualizarIncidenciaAsync(string id, string sucursalAlcance, string estado, string actorUid, string actorNombre,
        string actorRol, string? ip, CancellationToken ct);
}

public sealed class ConsultarHomeDashboard(IHomeDashboardRepository repository)
{
    public Task<DashboardFinanzas> ObtenerAsync(string sucursal, string uid, string estadoIncidencias,
        DateOnly periodoDesde, DateOnly periodoHasta, CancellationToken ct) =>
        repository.ObtenerAsync(sucursal, uid, estadoIncidencias, periodoDesde, periodoHasta, ct);
    public Task ActualizarIncidenciaAsync(string id, string sucursal, string estado, string uid, string nombre, string rol, string? ip, CancellationToken ct) =>
        repository.ActualizarIncidenciaAsync(id, sucursal, estado, uid, nombre, rol, ip, ct);
}
