namespace ControlOperativo.Application.Abstractions;

public sealed record PagoAdministrativoItem(string Id, DateOnly Fecha, string SucursalId, string SucursalNombre,
    string Tipo, string Beneficiario, string Descripcion, decimal Monto, string FormaPago, string PagadoPor,
    string Referencia, string Observacion, string ArchivoUrl, string? CuentaPorPagarId, string? Proveedor,
    string? Factura, string? CuentaBancaria, string? PagoId, string? Usuario);
public sealed record NuevoPagoAdministrativo(DateOnly Fecha, string SucursalId, string Tipo, string Beneficiario,
    string Descripcion, decimal Monto, string FormaPago, string PagadoPor, string Referencia, string Observacion,
    string ArchivoUrl, string? CuentaPorPagarId, string? CuentaBancariaId);

public interface IPagosAdministrativosRepository
{
    Task<IReadOnlyList<PagoAdministrativoItem>> ListarAsync(string sucursalId, DateOnly desde, DateOnly hasta, CancellationToken ct);
    Task CrearAsync(NuevoPagoAdministrativo pago, string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct);
}

public sealed class GestionarPagosAdministrativos(IPagosAdministrativosRepository repository)
{
    public Task<IReadOnlyList<PagoAdministrativoItem>> ListarAsync(string sucursal, DateOnly desde, DateOnly hasta, CancellationToken ct) => repository.ListarAsync(sucursal, desde, hasta, ct);
    public Task CrearAsync(NuevoPagoAdministrativo pago, string uid, string nombre, string rol, string? ip, CancellationToken ct) => repository.CrearAsync(pago, uid, nombre, rol, ip, ct);
}
