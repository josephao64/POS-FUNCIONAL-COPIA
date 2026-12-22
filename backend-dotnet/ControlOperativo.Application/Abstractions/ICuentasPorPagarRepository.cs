namespace ControlOperativo.Application.Abstractions;

public sealed record CuentaProveedorItem(string Id, string SucursalId, string ProveedorId, string Proveedor,
    string Tipo, string Referencia, DateOnly Fecha, DateOnly? Vencimiento, bool VencimientoManual,
    decimal Total, decimal Pagado, decimal Saldo, string Estado);
public sealed record NuevaCuentaProveedor(string SucursalId,string ProveedorId,string Tipo,string Referencia,
    DateOnly Fecha,DateOnly? Vencimiento,decimal Total);

public interface ICuentasPorPagarRepository
{
    Task<IReadOnlyList<CuentaProveedorItem>> ListarAsync(string branch, bool incluirPagadas, CancellationToken ct);
    Task<string> CrearAsync(NuevaCuentaProveedor data,string actorUid,string actorNombre,string actorRole,string? actorBranch,string? ip,CancellationToken ct);
    Task<bool> CambiarVencimientoAsync(string id,string branch,DateOnly due,string actorUid,string actorNombre,string actorRole,string? ip,CancellationToken ct);
    Task<string?> PagarAsync(string id,string branch,decimal amount,string? cuentaBancariaId,string archivoUrl,string actorUid,string actorNombre,string actorRole,string? ip,CancellationToken ct);
}

public sealed class GestionarCuentasPorPagar(ICuentasPorPagarRepository repository)
{
    public Task<IReadOnlyList<CuentaProveedorItem>> ListarAsync(string branch,bool paid,CancellationToken ct)=>repository.ListarAsync(branch,paid,ct);
    public Task<string> CrearAsync(NuevaCuentaProveedor data,string uid,string name,string role,string? actorBranch,string? ip,CancellationToken ct)=>repository.CrearAsync(data,uid,name,role,actorBranch,ip,ct);
    public Task<bool> CambiarVencimientoAsync(string id,string branch,DateOnly due,string uid,string name,string role,string? ip,CancellationToken ct)=>repository.CambiarVencimientoAsync(id,branch,due,uid,name,role,ip,ct);
    public Task<string?> PagarAsync(string id,string branch,decimal amount,string? bankId,string fileUrl,string uid,string name,string role,string? ip,CancellationToken ct)=>repository.PagarAsync(id,branch,amount,bankId,fileUrl,uid,name,role,ip,ct);
}
