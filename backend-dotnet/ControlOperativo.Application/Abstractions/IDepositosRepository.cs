namespace ControlOperativo.Application.Abstractions;

public sealed record DepositoResumen(string Id, string SucursalId, string Sucursal, DateTime FechaAt, decimal Monto,
    string Usuario, string Referencia, string Observacion, string Estado, DateTime? AnuladoAt,
    string? CuentaBancaria, bool DeLiquidacion);
public sealed record DepositoNuevo(string SucursalId, decimal Monto, string Referencia, string Observacion, string? CuentaBancariaId);

public interface IDepositosRepository
{
    Task<IReadOnlyList<DepositoResumen>> ListarAsync(string sucursalId, DateOnly? desde, DateOnly? hasta, CancellationToken ct);
    Task RegistrarAsync(DepositoNuevo deposito, string usuarioUid, string usuario, string rol, string actorJson, CancellationToken ct);
    Task AnularAsync(string depositoId, string sucursalAlcance, string actorUid, string actorNombre, string rol, string actorJson, CancellationToken ct);
}

public sealed class GestionarDepositos(IDepositosRepository depositos)
{
    public Task<IReadOnlyList<DepositoResumen>> ListarAsync(string sucursalId, DateOnly? desde, DateOnly? hasta, CancellationToken ct) =>
        depositos.ListarAsync(sucursalId, desde, hasta, ct);
    public Task RegistrarAsync(DepositoNuevo deposito, string uid, string username, string rol, string actorJson, CancellationToken ct) =>
        depositos.RegistrarAsync(deposito, uid, username, rol, actorJson, ct);
    public Task AnularAsync(string id, string branch, string uid, string username, string rol, string actorJson, CancellationToken ct) =>
        depositos.AnularAsync(id, branch, uid, username, rol, actorJson, ct);
}
