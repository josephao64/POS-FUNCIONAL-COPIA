namespace ControlOperativo.Application.Abstractions;

public sealed record ResultadoTotales(decimal VentasEfectivo, decimal VentasTarjeta, decimal VentasPedidosYa, decimal OtrosIngresos,
    decimal Compras, decimal Gastos, decimal PagosOperativos, decimal ComisionTarjeta, decimal ComisionPedidosYa, decimal OtrosEgresos,
    decimal TotalIngresos, decimal TotalEgresos, decimal Resultado, decimal? Margen);
public sealed record ResultadoPeriodo(DateOnly Fecha, string SucursalId, string Sucursal, ResultadoTotales Totales);
public sealed record ResultadoSucursal(string SucursalId, string Sucursal, ResultadoTotales Totales);
public sealed record ResultadoTipo(string Clave, string Tipo, decimal Monto);
public sealed record ResultadoFelSucursal(string SucursalId, string Sucursal, decimal Ventas, decimal Fel, decimal Diferencia, int Cierres);
public sealed record ResultadoFel(decimal Ventas, decimal Fel, decimal Diferencia, int Cierres, IReadOnlyList<ResultadoFelSucursal> Sucursales);
public sealed record ReporteResultados(DateOnly Desde, DateOnly Hasta, ResultadoTotales Totales, IReadOnlyList<ResultadoPeriodo> Dias,
    IReadOnlyList<ResultadoSucursal> Sucursales, IReadOnlyList<ResultadoTipo> Tipos, int VentasEstimadas,int GastosIncompletos, ResultadoFel? ControlFel);

public interface IResultadosRepository
{
    Task<ReporteResultados> ConsultarAsync(string sucursalId, DateOnly desde, DateOnly hasta, CancellationToken ct);
}

public sealed class ConsultarResultados(IResultadosRepository repository)
{
    public Task<ReporteResultados> EjecutarAsync(string sucursal, DateOnly desde, DateOnly hasta, CancellationToken ct) => repository.ConsultarAsync(sucursal, desde, hasta, ct);
}
