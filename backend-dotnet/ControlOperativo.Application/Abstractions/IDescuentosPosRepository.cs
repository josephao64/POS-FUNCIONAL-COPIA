namespace ControlOperativo.Application.Abstractions;

public sealed record PosDescuentoUsuarioResumen(
    string Uid,
    string Username,
    string Role,
    string? SucursalId);

public sealed record PosDescuentoAdminItem(
    string Id,
    string? SucursalId,
    string SucursalNombre,
    string Codigo,
    string Nombre,
    decimal Porcentaje,
    bool EsCortesia,
    bool Activo,
    bool AplicaTodosAdmins,
    IReadOnlyList<PosDescuentoUsuarioResumen> UsuariosAutorizados,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    bool PermiteCodigo = true);

public sealed record GuardarDescuentoPosSolicitud(
    string? Id,
    string? SucursalId,
    string Codigo,
    string Nombre,
    decimal Porcentaje,
    bool Activo,
    bool AplicaTodosAdmins,
    IReadOnlyList<string> UsuarioUids,
    bool PermiteCodigo = true);

public sealed record UsuarioDescuentoEstado(
    string UsuarioUid,
    bool TieneDescuento,
    bool PermiteCodigo,
    string? DescuentoId,
    string Codigo,
    string Nombre,
    decimal Porcentaje,
    bool EsCortesia,
    string? SucursalId,
    string SucursalNombre,
    int TotalAsignados);

public sealed record GuardarDescuentoUsuarioSolicitud(
    bool Habilitado,
    bool PermiteCodigo,
    string? Codigo,
    string? Nombre,
    decimal Porcentaje,
    string? SucursalId = null,
    string? DescuentoId = null);

public sealed record PosDescuentoUsuarioPos(
    string Uid,
    string Username,
    string Role);

public sealed record PosDescuentoOpcionPos(
    string Id,
    string Codigo,
    string Nombre,
    decimal Porcentaje,
    bool EsCortesia,
    bool AplicaTodosAdmins,
    IReadOnlyList<PosDescuentoUsuarioPos> UsuariosAutorizados);

public sealed record PosCatalogoDescuentos(
    IReadOnlyList<PosDescuentoOpcionPos> Descuentos,
    IReadOnlyList<PosDescuentoUsuarioPos> UsuariosConDescuento);

public sealed record PosDescuentoAutorizacionSolicitud(
    string? DescuentoId = null,
    string? Codigo = null,
    string? Usuario = null,
    string? Password = null,
    string? Motivo = null,
    string? Modo = null);

public sealed record PosDescuentoSeleccionOpcion(
    string Id,
    string Codigo,
    string Nombre,
    decimal Porcentaje,
    bool EsCortesia);

public sealed record PosDescuentoAutorizado(
    string DescuentoId,
    string Codigo,
    string Nombre,
    decimal Porcentaje,
    bool EsCortesia,
    string AutorizadoPorUid,
    string AutorizadoPorNombre,
    string Motivo,
    string Token,
    bool RequiereSeleccion = false,
    IReadOnlyList<PosDescuentoSeleccionOpcion>? Opciones = null);

public sealed record PosDescuentoVerificado(
    string DescuentoId,
    string Codigo,
    string Nombre,
    decimal Porcentaje,
    bool EsCortesia,
    string AutorizadoPorUid,
    string AutorizadoPorNombre,
    string Motivo);

public interface IPosDescuentoTokenProtector
{
    string Protect(string payload, TimeSpan lifetime);
    bool TryUnprotect(string token, out string payload);
}

public interface IDescuentosPosRepository
{
    Task<IReadOnlyList<PosDescuentoAdminItem>> ListarAdminAsync(string? sucursalId, bool esSuperadmin, CancellationToken ct);
    Task<IReadOnlyList<PosDescuentoUsuarioResumen>> ListarUsuariosAsignablesAsync(string? sucursalId, bool esSuperadmin, CancellationToken ct);
    Task<PosDescuentoAdminItem> GuardarAsync(GuardarDescuentoPosSolicitud datos, string? sucursalScope, bool esSuperadmin, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<bool> CambiarEstadoAsync(string id, bool activo, string? sucursalScope, bool esSuperadmin, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<IReadOnlyDictionary<string, UsuarioDescuentoEstado>> ListarEstadoPorUsuariosAsync(IReadOnlyList<string> usuarioUids, CancellationToken ct);
    Task<UsuarioDescuentoEstado> GuardarDescuentoUsuarioAsync(string targetUid, GuardarDescuentoUsuarioSolicitud solicitud, string? sucursalScope, bool esSuperadmin, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<PosCatalogoDescuentos> ObtenerCatalogoPosAsync(string sucursalId, CancellationToken ct);
    Task<PosDescuentoAutorizado> AutorizarParaPosAsync(PosDescuentoAutorizacionSolicitud solicitud, string sucursalId, string aperturaId, string cashierUid, CancellationToken ct);
    Task<PosDescuentoVerificado> ValidarTokenEnCobroAsync(string token, string sucursalId, string aperturaId, CancellationToken ct);
}

public sealed class GestionarDescuentosPos(IDescuentosPosRepository repository)
{
    public Task<IReadOnlyList<PosDescuentoAdminItem>> ListarAdminAsync(string? sucursalId, bool esSuperadmin, CancellationToken ct)
        => repository.ListarAdminAsync(sucursalId, esSuperadmin, ct);

    public Task<IReadOnlyList<PosDescuentoUsuarioResumen>> ListarUsuariosAsignablesAsync(string? sucursalId, bool esSuperadmin, CancellationToken ct)
        => repository.ListarUsuariosAsignablesAsync(sucursalId, esSuperadmin, ct);

    public Task<PosDescuentoAdminItem> GuardarAsync(GuardarDescuentoPosSolicitud datos, string? sucursalScope, bool esSuperadmin, string actorUid, string username, string role, string? ip, CancellationToken ct)
        => repository.GuardarAsync(datos, sucursalScope, esSuperadmin, actorUid, username, role, ip, ct);

    public Task<bool> CambiarEstadoAsync(string id, bool activo, string? sucursalScope, bool esSuperadmin, string actorUid, string username, string role, string? ip, CancellationToken ct)
        => repository.CambiarEstadoAsync(id, activo, sucursalScope, esSuperadmin, actorUid, username, role, ip, ct);

    public Task<IReadOnlyDictionary<string, UsuarioDescuentoEstado>> ListarEstadoPorUsuariosAsync(IReadOnlyList<string> usuarioUids, CancellationToken ct)
        => repository.ListarEstadoPorUsuariosAsync(usuarioUids, ct);

    public Task<UsuarioDescuentoEstado> GuardarDescuentoUsuarioAsync(string targetUid, GuardarDescuentoUsuarioSolicitud solicitud, string? sucursalScope, bool esSuperadmin, string actorUid, string username, string role, string? ip, CancellationToken ct)
        => repository.GuardarDescuentoUsuarioAsync(targetUid, solicitud, sucursalScope, esSuperadmin, actorUid, username, role, ip, ct);

    public Task<PosCatalogoDescuentos> ObtenerCatalogoPosAsync(string sucursalId, CancellationToken ct)
        => repository.ObtenerCatalogoPosAsync(sucursalId, ct);

    public Task<PosDescuentoAutorizado> AutorizarParaPosAsync(PosDescuentoAutorizacionSolicitud solicitud, string sucursalId, string aperturaId, string cashierUid, CancellationToken ct)
        => repository.AutorizarParaPosAsync(solicitud, sucursalId, aperturaId, cashierUid, ct);

    public Task<PosDescuentoVerificado> ValidarTokenEnCobroAsync(string token, string sucursalId, string aperturaId, CancellationToken ct)
        => repository.ValidarTokenEnCobroAsync(token, sucursalId, aperturaId, ct);
}
