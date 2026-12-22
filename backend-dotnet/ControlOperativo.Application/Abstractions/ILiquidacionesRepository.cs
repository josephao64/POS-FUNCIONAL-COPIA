namespace ControlOperativo.Application.Abstractions;

public sealed record AplicacionFacturaLiquidacion(string CuentaId, decimal Monto);
public sealed record LiquidacionNueva(string CierreId, string Tipo, decimal Monto, DateTime FechaAt,
    string Banco, string Referencia, string Recibio, string Beneficiario, string TipoPago, string Descripcion,
    string FormaPago, string? ProveedorId, string Observacion, string? CuentaBancariaId,
    IReadOnlyList<AplicacionFacturaLiquidacion> Aplicaciones, string ArchivoUrl = "", Guid? OperacionId = null);
public sealed record FacturaLiquidacionItem(string CuentaId, string ProveedorId, string Proveedor, string Referencia, decimal Saldo);
public sealed record CuentaLiquidacionItem(string Id, string Nombre, string Banco, string Numero);
public sealed record ProveedorLiquidacionItem(string Id, string Nombre);
public sealed record ProveedorCuentaLiquidacionItem(string Id, string ProveedorId, string Banco, string Numero, string Titular);
public sealed record InstruccionLiquidacionItem(string Id, int Orden, string Tipo, string TipoNombre, string Destino, decimal Monto,
    string Banco, string Cuenta, string Referencia, string Factura, string Estado, string? ProveedorId, string? CuentaBancariaId,
    string? CuentaPorPagarId, string? ProveedorCuentaId, string? ConfirmadoPor, DateTime? ConfirmadoAt, string ArchivoUrl, string NoRealizadoMotivo);
public sealed record InstruccionLiquidacionGuardar(string? Id, string Tipo, string Destino, decimal Monto,
    string Referencia, string Factura, string? CuentaBancariaId, string? ProveedorId,
    string? ProveedorCuentaId, string? CuentaPorPagarId, string Banco, string Cuenta);
public sealed record ArchivoComprobanteInfo(string Nombre, string Mime, DateTime CreadoAt, bool Eliminado, DateTime? EliminadoAt, string? SucursalId = null);
public sealed record LiquidacionItem(string Id, string Tipo, decimal Monto, DateTime FechaAt, string Destino,
    string FormaPago, string Estado, string RegistradoPor, string? MotivoAnulacion);
public sealed record LiquidacionCierreResumen(string CierreId, string SucursalId, DateOnly Fecha, string? TurnoId,
    string Cajero, decimal Efectivo, decimal Aplicado, decimal Pendiente, string Estado);
public sealed record LiquidacionCierreDetalle(LiquidacionCierreResumen Resumen,
    IReadOnlyList<LiquidacionItem> Movimientos, IReadOnlyList<FacturaLiquidacionItem> Facturas,
    IReadOnlyList<CuentaLiquidacionItem> CuentasBancarias, IReadOnlyList<ProveedorLiquidacionItem> Proveedores,
    IReadOnlyList<InstruccionLiquidacionItem> Instrucciones, IReadOnlyList<ProveedorCuentaLiquidacionItem> CuentasProveedor);
public sealed record ReporteMovimientoLiquidacion(DateTime FechaAt, string Tipo, string TipoNombre, string Detalle, decimal Monto, string RegistradoPor);
public sealed record ReporteCierreLiquidacion(string CierreId, DateOnly Fecha, string Sucursal, string SucursalId, string? TurnoId,
    string Cajero, DateTime? CierreAt, decimal VentasEfectivo, decimal VentasTarjeta, decimal VentasPedidosYa,
    decimal? TotalFel, string FuenteVentas, decimal Compras, decimal Gastos, decimal? EfectivoEsperado,
    decimal EfectivoReportado, decimal? Diferencia, decimal Efectivo, decimal Aplicado, decimal Pendiente, string Estado,
    IReadOnlyList<ReporteMovimientoLiquidacion> Movimientos);
public sealed record ReporteLiquidacionResumen(int Cierres, decimal VentasEfectivo, decimal VentasTarjeta, decimal VentasPedidosYa,
    decimal Compras, decimal Gastos, decimal EfectivoGenerado, decimal Depositado, decimal EntregadoDuena,
    decimal PagadoProveedores, decimal OtrosDestinos, decimal Reservado, decimal PendienteLiquidar,
    decimal Faltantes, decimal Sobrantes, decimal VentasTotales);
public sealed record ReporteLiquidacionSucursal(string SucursalId, string Sucursal, ReporteLiquidacionResumen Totales);
public sealed record ReporteLiquidacion(DateOnly Desde, DateOnly Hasta, ReporteLiquidacionResumen Resumen,
    IReadOnlyList<ReporteCierreLiquidacion> Cierres, IReadOnlyList<string> Cajeros,
    IReadOnlyList<ReporteLiquidacionSucursal> Sucursales);

public interface ILiquidacionesRepository
{
    Task<IReadOnlyList<LiquidacionCierreResumen>> EstadosAsync(string sucursalId, DateOnly desde, DateOnly hasta, CancellationToken ct);
    Task<ReporteLiquidacion> ReporteAsync(string sucursalId, DateOnly desde, DateOnly hasta, string? estado, string? cajero, CancellationToken ct);
    Task<LiquidacionCierreDetalle?> CierreAsync(string cierreId, string sucursalAlcance, CancellationToken ct);
    Task GuardarInstruccionesAsync(string cierreId, IReadOnlyList<InstruccionLiquidacionGuardar> instrucciones,
        string sucursalAlcance, string actorUid, string actorNombre, string rol, string actorJson, string ruta, CancellationToken ct);
    Task MarcarNoRealizadaAsync(string instruccionId, string motivo, string sucursalAlcance, string actorUid, string actorNombre, string rol, string ruta, CancellationToken ct);
    Task<string> RegistrarAsync(LiquidacionNueva input, string sucursalAlcance, string actorUid, string actorNombre, string rol, string actorJson, string ruta, CancellationToken ct);
    Task AnularAsync(string liquidacionId, string sucursalAlcance, string motivo, string actorUid, string actorNombre, string rol, string actorJson, string ruta, CancellationToken ct);
    Task RealizarInstruccionAsync(string instruccionId, string referencia, string observacion, string archivoUrl, string sucursalAlcance,
        string actorUid, string actorNombre, string rol, string actorJson, string ruta, CancellationToken ct);
    Task<string> GuardarComprobanteAsync(string nombre, string mime, byte[] data, CancellationToken ct, bool retener = true, string? sucursalId = null);
    Task<(ArchivoComprobanteInfo Info, byte[]? Data)?> LeerComprobanteAsync(string id, CancellationToken ct);
    Task<int> AplicarRetencionComprobantesAsync(CancellationToken ct);
}

public sealed class GestionarLiquidaciones(ILiquidacionesRepository repository)
{
    public Task<IReadOnlyList<LiquidacionCierreResumen>> EstadosAsync(string sucursal, DateOnly desde, DateOnly hasta, CancellationToken ct) => repository.EstadosAsync(sucursal, desde, hasta, ct);
    public Task<ReporteLiquidacion> ReporteAsync(string sucursal, DateOnly desde, DateOnly hasta, string? estado, string? cajero, CancellationToken ct) => repository.ReporteAsync(sucursal, desde, hasta, estado, cajero, ct);
    public Task<LiquidacionCierreDetalle?> CierreAsync(string id, string alcance, CancellationToken ct) => repository.CierreAsync(id, alcance, ct);
    public Task GuardarInstruccionesAsync(string id, IReadOnlyList<InstruccionLiquidacionGuardar> instrucciones, string alcance,
        string uid, string name, string role, string actorJson, string ruta, CancellationToken ct) => repository.GuardarInstruccionesAsync(id, instrucciones, alcance, uid, name, role, actorJson, ruta, ct);
    public Task MarcarNoRealizadaAsync(string id, string motivo, string alcance, string uid, string name, string role, string ruta, CancellationToken ct) => repository.MarcarNoRealizadaAsync(id, motivo, alcance, uid, name, role, ruta, ct);
    public Task<string> RegistrarAsync(LiquidacionNueva input, string alcance, string uid, string name, string role, string actorJson, string ruta, CancellationToken ct) => repository.RegistrarAsync(input, alcance, uid, name, role, actorJson, ruta, ct);
    public Task AnularAsync(string id, string alcance, string motivo, string uid, string name, string role, string actorJson, string ruta, CancellationToken ct) => repository.AnularAsync(id, alcance, motivo, uid, name, role, actorJson, ruta, ct);
    public Task RealizarInstruccionAsync(string id, string referencia, string observacion, string archivoUrl, string alcance, string uid, string name, string role, string actorJson, string ruta, CancellationToken ct) => repository.RealizarInstruccionAsync(id, referencia, observacion, archivoUrl, alcance, uid, name, role, actorJson, ruta, ct);
    public Task<string> GuardarComprobanteAsync(string nombre, string mime, byte[] data, CancellationToken ct, bool retener = true, string? sucursalId = null) => repository.GuardarComprobanteAsync(nombre, mime, data, ct, retener, sucursalId);
    public Task<(ArchivoComprobanteInfo Info, byte[]? Data)?> LeerComprobanteAsync(string id, CancellationToken ct) => repository.LeerComprobanteAsync(id, ct);
    public Task<int> AplicarRetencionComprobantesAsync(CancellationToken ct) => repository.AplicarRetencionComprobantesAsync(ct);
}
