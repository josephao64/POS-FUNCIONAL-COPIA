namespace ControlOperativo.Application.Abstractions;

public sealed record GastoAdministrativoItem(string Id,DateOnly Fecha,string SucursalId,string SucursalNombre,string Tipo,
    string Beneficiario,string Descripcion,decimal Monto,string FormaPago,string PagadoPor,string Referencia,
    string? CuentaPorPagarId,string? Proveedor,string? CuentaBancaria,string? Usuario,string ArchivoUrl="");
public sealed record GastoTipoOpcion(string Id,string Nombre);
public sealed record BeneficiarioOpcion(string Id,string Nombre);
public sealed record CuentaBancariaOpcion(string Id,string Banco,string Nombre,string Numero);
public sealed record DeudaProveedorOpcion(string Id,string Proveedor,string Referencia,decimal Saldo);
public sealed record NuevoGastoAdministrativo(DateOnly Fecha,string SucursalId,string Tipo,string Beneficiario,string Descripcion,
    decimal Monto,string FormaPago,string PagadoPor,string Referencia,string Observacion,string? CuentaPorPagarId,string? CuentaBancariaId,string ArchivoUrl="");

public interface IGastosRepository
{
    Task<IReadOnlyList<GastoAdministrativoItem>> ListarAsync(string branch,DateOnly desde,DateOnly hasta,CancellationToken ct);
    Task<IReadOnlyList<GastoTipoOpcion>> TiposAsync(CancellationToken ct);
    Task<IReadOnlyList<BeneficiarioOpcion>> BeneficiariosAsync(CancellationToken ct);
    Task<IReadOnlyList<CuentaBancariaOpcion>> CuentasBancariasAsync(string branch,CancellationToken ct);
    Task<IReadOnlyList<DeudaProveedorOpcion>> DeudasAsync(string branch,CancellationToken ct);
    Task<string> CrearAsync(NuevoGastoAdministrativo data,string uid,string username,string role,string? ip,CancellationToken ct);
}

public sealed class GestionarGastos(IGastosRepository repository)
{
    public Task<IReadOnlyList<GastoAdministrativoItem>> ListarAsync(string branch,DateOnly from,DateOnly to,CancellationToken ct)=>repository.ListarAsync(branch,from,to,ct);
    public Task<IReadOnlyList<GastoTipoOpcion>> TiposAsync(CancellationToken ct)=>repository.TiposAsync(ct);
    public Task<IReadOnlyList<BeneficiarioOpcion>> BeneficiariosAsync(CancellationToken ct)=>repository.BeneficiariosAsync(ct);
    public Task<IReadOnlyList<CuentaBancariaOpcion>> CuentasBancariasAsync(string branch,CancellationToken ct)=>repository.CuentasBancariasAsync(branch,ct);
    public Task<IReadOnlyList<DeudaProveedorOpcion>> DeudasAsync(string branch,CancellationToken ct)=>repository.DeudasAsync(branch,ct);
    public Task<string> CrearAsync(NuevoGastoAdministrativo data,string uid,string username,string role,string? ip,CancellationToken ct)=>repository.CrearAsync(data,uid,username,role,ip,ct);
}
