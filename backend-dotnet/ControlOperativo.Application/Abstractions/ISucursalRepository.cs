namespace ControlOperativo.Application.Abstractions;

public sealed record SucursalResumen(
    string Id,
    string Nombre,
    string Empresa,
    string Ubicacion,
    string? LogoUrl,
    bool Activa,
    decimal KpiDepositos,
    decimal ReservaApertura,
    decimal ComisionTarjeta,
    decimal ComisionPedidosYa,
    string ModalidadCaja,
    string ExtrasJson = "{}");

public sealed record SucursalDatos(string Nombre, string Empresa, string Ubicacion, string? LogoUrl, bool LogoEnviado, bool Activa,
    decimal ComisionTarjeta, decimal ComisionPedidosYa, string ModalidadCaja, string ExtrasJson);

public interface ISucursalRepository
{
    Task<IReadOnlyList<SucursalResumen>> ListarAsync(CancellationToken cancellationToken);
    Task<string> CrearAsync(SucursalDatos datos, CancellationToken cancellationToken);
    Task<bool> ActualizarAsync(string id, SucursalDatos datos, CancellationToken cancellationToken);
    Task<bool> EliminarAsync(string id, CancellationToken cancellationToken);
}

public sealed class ListarSucursales(ISucursalRepository sucursales)
{
    public Task<IReadOnlyList<SucursalResumen>> EjecutarAsync(CancellationToken cancellationToken) =>
        sucursales.ListarAsync(cancellationToken);
    public Task<string> CrearAsync(SucursalDatos datos, CancellationToken ct) => sucursales.CrearAsync(datos, ct);
    public Task<bool> ActualizarAsync(string id, SucursalDatos datos, CancellationToken ct) => sucursales.ActualizarAsync(id, datos, ct);
    public Task<bool> EliminarAsync(string id, CancellationToken ct) => sucursales.EliminarAsync(id, ct);
}
