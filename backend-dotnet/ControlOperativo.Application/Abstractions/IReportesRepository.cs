namespace ControlOperativo.Application.Abstractions;

public sealed record FiltroComprasProductos(DateOnly Desde, DateOnly Hasta, string SucursalId,
    string? Proveedor, string? Tipo);

public sealed record CompraProductoReporte(string Producto, decimal Cantidad, decimal Total, int Compras,
    decimal Promedio, decimal PrecioMin, decimal PrecioMax, string Proveedores);

public sealed record ReporteComprasProductos(IReadOnlyList<CompraProductoReporte> Filas,
    IReadOnlyList<string> Proveedores);

public sealed record FiltroReporteComprasGastos(DateOnly Desde, DateOnly Hasta, string SucursalId,
    string TipoMovimiento, string? ProveedorBeneficiario, string? FormaPago);
public sealed record CompraGastoProducto(string Producto, decimal Cantidad, string Unidad,
    decimal PrecioUnitario, decimal Subtotal);
public sealed record MovimientoCompraGastoReporte(string Id, DateOnly Fecha, string SucursalId,
    string Sucursal, string TipoMovimiento, string Categoria, string ProveedorBeneficiario,
    string Descripcion, string Referencia, string FormaPago, string PagadoPor, decimal Monto,
    decimal EgresoPagado, string Origen, DateTime RegistradoAt,
    IReadOnlyList<CompraGastoProducto> Productos);
public sealed record ReporteComprasGastos(IReadOnlyList<MovimientoCompraGastoReporte> Movimientos);

public sealed record CuentaPorPagarReporte(string Id, string Proveedor, string Documento, string Sucursal,
    DateOnly Fecha, DateOnly? Vencimiento, decimal Total, decimal Pagado, decimal Saldo, string Estado, int? DiasParaVencer);
public sealed record ProveedorReporte(string Id, string Nombre, bool Activo, decimal Comprado,
    decimal Pagado, decimal Saldo, decimal Vencido);

public sealed record CuentaReporteOpcion(string Id, string Banco, string Nombre, string Numero, bool Activa);
public sealed record FiltroReporteBancos(DateOnly Desde, DateOnly Hasta, string SucursalId,
    string? Banco, string? CuentaId, string? Naturaleza, bool IncluirAnulados);
public sealed record MovimientoBancoReporte(string Id, DateOnly Fecha, string CuentaId, string Cuenta,
    string? Sucursal, string Naturaleza, string Tipo, string Descripcion, string Referencia,
    string Origen, string Estado, decimal Monto, decimal? Saldo, string CategoriaCredito,
    int CantidadCategoriaCredito, decimal TotalCategoriaCredito);
public sealed record CategoriaCreditoBanco(string Nombre, int Movimientos, decimal Total);
public sealed record ReporteBancos(IReadOnlyList<MovimientoBancoReporte> Movimientos)
{
    public decimal Entradas => Movimientos.Where(x => x.Estado == "Registrado" && x.Naturaleza == "entrada").Sum(x => x.Monto);
    public decimal Salidas => Movimientos.Where(x => x.Estado == "Registrado" && x.Naturaleza == "salida").Sum(x => x.Monto);
    public decimal Neto => Entradas - Salidas;
    public IReadOnlyList<CategoriaCreditoBanco> CreditosPorCategoria => Movimientos
        .Where(x => x.Estado == "Registrado" && x.Naturaleza == "entrada" && x.CantidadCategoriaCredito > 0)
        .DistinctBy(x => x.CategoriaCredito)
        .OrderBy(x => x.CategoriaCredito)
        .Select(x => new CategoriaCreditoBanco(x.CategoriaCredito, x.CantidadCategoriaCredito, x.TotalCategoriaCredito))
        .ToArray();
}

public interface IReportesRepository
{
    Task<ReporteComprasProductos> ComprasProductosAsync(FiltroComprasProductos filtro, CancellationToken ct);
    Task<ReporteComprasGastos> ComprasGastosAsync(FiltroReporteComprasGastos filtro, CancellationToken ct);
    Task<IReadOnlyList<CuentaPorPagarReporte>> CuentasPorPagarAsync(string sucursalId, CancellationToken ct);
    Task<IReadOnlyList<ProveedorReporte>> ProveedoresAsync(string sucursalId, DateOnly desde, DateOnly hasta, CancellationToken ct);
    Task<IReadOnlyList<CuentaReporteOpcion>> CuentasBancariasAsync(string sucursalId, CancellationToken ct);
    Task<ReporteBancos> BancosAsync(FiltroReporteBancos filtro, CancellationToken ct);
}
