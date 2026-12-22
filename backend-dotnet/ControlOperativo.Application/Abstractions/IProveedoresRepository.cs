namespace ControlOperativo.Application.Abstractions;

public sealed record ProveedorResumen(string Id, string Nombre, string NombreComercial, string Nit, string Telefono,
    string Contacto, string Direccion, string Observaciones, int DiasCredito, bool Activo,
    decimal Saldo, decimal Vencido, DateOnly? ProximoVencimiento)
{
    public bool DatosPendientes => string.IsNullOrWhiteSpace(Nit) || string.IsNullOrWhiteSpace(Telefono) || string.IsNullOrWhiteSpace(Contacto);
}

public sealed record ProveedorDatos(string Nombre, string NombreComercial, string Nit, string Telefono,
    string Contacto, string Direccion, string Observaciones, int DiasCredito, bool Activo);
public sealed record ProveedorDocumentoItem(string Id, string SucursalId, string Tipo, string Referencia, DateOnly Fecha, DateOnly? Vencimiento,
    bool VencimientoManual, decimal Total, decimal Pagado, decimal Saldo, string Estado, int? DiasParaVencer,
    string? CompraId = null, bool PuedeEditarCompra = false, bool PuedeAnularCompra = false,
    DateTime? AnuladaAt = null, string AnuladaPor = "", string AnuladaMotivo = "");
public sealed record ProveedorPagoItem(string Id, DateOnly Fecha, DateTime RegistradoAt, decimal Monto, string Referencia,
    string Usuario, string ArchivoUrl);
public sealed record ProveedorTotales(decimal Comprado, decimal Pagado, decimal Saldo, decimal Vencido, DateOnly? ProximoVencimiento);
public sealed record ProveedorDetalle(ProveedorResumen Proveedor, ProveedorTotales Totales,
    IReadOnlyList<ProveedorDocumentoItem> Documentos, IReadOnlyList<ProveedorPagoItem> Pagos);

public interface IProveedoresRepository
{
    Task<IReadOnlyList<ProveedorResumen>> ListarAsync(string sucursalId, CancellationToken cancellationToken);
    Task<ProveedorResumen?> ObtenerAsync(string id, string sucursalId, CancellationToken cancellationToken);
    Task<ProveedorDetalle?> DetalleAsync(string id, string sucursalId, CancellationToken cancellationToken);
    Task<string> CrearAsync(ProveedorDatos datos, string actorUid, string actorNombre, string actorRol, string? sucursal, string? ip, CancellationToken cancellationToken);
    Task<bool> ActualizarAsync(string id, ProveedorDatos datos, string actorUid, string actorNombre, string actorRol, string? sucursal, string? ip, CancellationToken cancellationToken);
}

public sealed class GestionarProveedores(IProveedoresRepository proveedores)
{
    public Task<IReadOnlyList<ProveedorResumen>> ListarAsync(string sucursalId, CancellationToken ct) => proveedores.ListarAsync(sucursalId, ct);
    public Task<ProveedorResumen?> ObtenerAsync(string id, string sucursalId, CancellationToken ct) => proveedores.ObtenerAsync(id, sucursalId, ct);
    public Task<ProveedorDetalle?> DetalleAsync(string id, string sucursalId, CancellationToken ct) => proveedores.DetalleAsync(id, sucursalId, ct);
    public Task<string> CrearAsync(ProveedorDatos datos, string actorUid, string actorNombre, string actorRol, string? sucursal, string? ip, CancellationToken ct) => proveedores.CrearAsync(datos, actorUid, actorNombre, actorRol, sucursal, ip, ct);
    public Task<bool> ActualizarAsync(string id, ProveedorDatos datos, string actorUid, string actorNombre, string actorRol, string? sucursal, string? ip, CancellationToken ct) => proveedores.ActualizarAsync(id, datos, actorUid, actorNombre, actorRol, sucursal, ip, ct);
}
