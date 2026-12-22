namespace ControlOperativo.Application.Abstractions;

public sealed record CuentaBancariaResumen(string Id, string Banco, string Nombre, string Numero, string TipoCuenta,
    decimal SaldoInicial, bool Activa, IReadOnlyList<SucursalOpcion> Sucursales, decimal Entradas, decimal Salidas,
    decimal Saldo, DateOnly? UltimaFecha, string? UltimaDescripcion, decimal? UltimoMonto, string? UltimaNaturaleza);
public sealed record MovimientoBancarioResumen(string Id, DateOnly Fecha, string CuentaId, string Cuenta,
    string Naturaleza, string Tipo, string Descripcion, decimal Monto, string Referencia, string? Sucursal,
    string Origen, string Estado, string? AnuladoMotivo);
public sealed record CierreBancarioResumen(string Id, string CuentaId, string Cuenta, DateOnly Mes,
    decimal SaldoSistema, decimal SaldoBanco, decimal Diferencia, string Observacion, DateTime CerradoAt);
public sealed record CierreBancarioPreview(decimal SaldoSistema, int Movimientos, DateOnly? UltimoMesCerrado, bool YaCerrado);
public sealed record CuentaBancariaGuardar(string Banco, string Nombre, string Numero, string TipoCuenta,
    decimal SaldoInicial, bool Activa, IReadOnlyList<string> Sucursales);
public sealed record MovimientoBancarioGuardar(string CuentaId, DateOnly Fecha, string Tipo, decimal Monto,
    string Descripcion, string Referencia, string? SucursalId, string? CuentaDestinoId);

public interface IBancosRepository
{
    Task<IReadOnlyList<SucursalOpcion>> ListarSucursalesAsync(string? sucursalAlcance, CancellationToken ct);
    Task<IReadOnlyList<CuentaBancariaResumen>> ListarCuentasAsync(string? sucursalId, bool soloActivas, string? sucursalAlcance, CancellationToken ct);
    Task<IReadOnlyList<MovimientoBancarioResumen>> ListarMovimientosAsync(DateOnly desde, DateOnly hasta,
        string? cuentaId, string? sucursalId, string? naturaleza, bool incluirAnulados, string? sucursalAlcance, CancellationToken ct);
    Task CrearCuentaAsync(CuentaBancariaGuardar cuenta, string? sucursalAlcance, string actorJson, CancellationToken ct);
    Task ActualizarCuentaAsync(string cuentaId, CuentaBancariaGuardar cuenta, string? sucursalAlcance, string actorJson, CancellationToken ct);
    Task RegistrarMovimientoAsync(MovimientoBancarioGuardar movimiento, string? sucursalAlcance, string actorJson, CancellationToken ct);
    Task AnularMovimientoAsync(string movimientoId, string motivo, string? sucursalAlcance, string actorJson, CancellationToken ct);
    Task<CierreBancarioPreview> PrevisualizarCierreAsync(string cuentaId, DateOnly mes, string? sucursalAlcance, CancellationToken ct);
    Task CerrarMesAsync(string cuentaId, DateOnly mes, decimal saldoBanco, string observacion, string? sucursalAlcance, string actorJson, CancellationToken ct);
    Task<IReadOnlyList<CierreBancarioResumen>> ListarCierresAsync(string? cuentaId, string? sucursalAlcance, CancellationToken ct);
}

public sealed class GestionarBancos(IBancosRepository bancos)
{
    public Task<IReadOnlyList<SucursalOpcion>> SucursalesAsync(string? alcance, CancellationToken ct) => bancos.ListarSucursalesAsync(alcance, ct);
    public Task<IReadOnlyList<CuentaBancariaResumen>> CuentasAsync(string? sucursalId, bool activas, string? alcance, CancellationToken ct) =>
        bancos.ListarCuentasAsync(sucursalId, activas, alcance, ct);
    public Task<IReadOnlyList<MovimientoBancarioResumen>> MovimientosAsync(DateOnly desde, DateOnly hasta, string? cuentaId,
        string? sucursalId, string? naturaleza, bool anulados, string? alcance, CancellationToken ct) =>
        bancos.ListarMovimientosAsync(desde, hasta, cuentaId, sucursalId, naturaleza, anulados, alcance, ct);
    public Task CrearCuentaAsync(CuentaBancariaGuardar cuenta, string? alcance, string actorJson, CancellationToken ct) =>
        bancos.CrearCuentaAsync(cuenta, alcance, actorJson, ct);
    public Task ActualizarCuentaAsync(string cuentaId, CuentaBancariaGuardar cuenta, string? alcance, string actorJson, CancellationToken ct) =>
        bancos.ActualizarCuentaAsync(cuentaId, cuenta, alcance, actorJson, ct);
    public Task RegistrarMovimientoAsync(MovimientoBancarioGuardar movimiento, string? alcance, string actorJson, CancellationToken ct) =>
        bancos.RegistrarMovimientoAsync(movimiento, alcance, actorJson, ct);
    public Task AnularMovimientoAsync(string movimientoId, string motivo, string? alcance, string actorJson, CancellationToken ct) =>
        bancos.AnularMovimientoAsync(movimientoId, motivo, alcance, actorJson, ct);
    public Task<CierreBancarioPreview> PrevisualizarCierreAsync(string cuentaId, DateOnly mes, string? alcance, CancellationToken ct) =>
        bancos.PrevisualizarCierreAsync(cuentaId, mes, alcance, ct);
    public Task CerrarMesAsync(string cuentaId, DateOnly mes, decimal saldoBanco, string observacion, string? alcance, string actorJson, CancellationToken ct) =>
        bancos.CerrarMesAsync(cuentaId, mes, saldoBanco, observacion, alcance, actorJson, ct);
    public Task<IReadOnlyList<CierreBancarioResumen>> CierresAsync(string? cuentaId, string? alcance, CancellationToken ct) =>
        bancos.ListarCierresAsync(cuentaId, alcance, ct);
}
