namespace ControlOperativo.Application.Abstractions;

public sealed record UsuarioResumen(string Uid, string Usuario, string Rol, string? SucursalId,
    bool Deshabilitado, bool DebeCambiarContrasena, DateTime? BloqueadoHasta, DateTime? UltimoAcceso,
    DateTime? CreadoAt = null, DateTime? ActualizadoAt = null, string? AreaPreparacionId = null, string? AreaPreparacionNombre = null,
    string SucursalesAccesoJson = "[]", bool PermisosPersonalizados = false, string? PermisosJson = null);
public sealed record UsuarioAuditoriaItem(string Accion, string Actor, string Detalle, DateTime CreatedAt);
public sealed record SucursalOpcion(string Id, string Nombre);
public sealed record UsuarioCrear(string Usuario, string Rol, string? SucursalId, bool Deshabilitado, string Password, bool DebeCambiarContrasena, string? AreaPreparacionId = null);
public sealed record UsuarioActualizar(string Uid, string? Usuario, string Rol, string? SucursalId, bool? Deshabilitado, string? Password, bool DebeCambiarContrasena, string? AreaPreparacionId = null);
public sealed record EstadoPermisosUsuario(bool Personalizados, IReadOnlySet<string> Permisos, IReadOnlyList<string> Sucursales);

public interface IUsuariosRepository
{
    Task<IReadOnlyList<UsuarioResumen>> ListarAsync(string rolSolicitante, string? sucursalSolicitante, CancellationToken cancellationToken);
    Task<IReadOnlyList<SucursalOpcion>> ListarSucursalesAsync(CancellationToken cancellationToken);
    Task<bool> SucursalActivaAsync(string id, CancellationToken cancellationToken);
    Task<UsuarioResumen?> ObtenerAsync(string uid, CancellationToken cancellationToken);
    Task<IReadOnlyList<UsuarioAuditoriaItem>> AuditoriaAsync(string uid, CancellationToken cancellationToken);
    Task<UsuarioResumen> CrearAsync(UsuarioCrear usuario, string actorUid, CancellationToken cancellationToken);
    Task<UsuarioResumen?> ActualizarAsync(UsuarioActualizar usuario, string actorUid, CancellationToken cancellationToken);
    Task<bool> DesbloquearAsync(string uid, string actorUid, CancellationToken cancellationToken);
    Task<EstadoPermisosUsuario?> PermisosAsync(string uid, CancellationToken cancellationToken);
    Task<bool> GuardarPermisosAsync(string uid, IReadOnlyCollection<string> permisos, IReadOnlyCollection<string> sucursales, string actorUid, CancellationToken cancellationToken);
    Task<bool> RestablecerPermisosAsync(string uid, string actorUid, CancellationToken cancellationToken);
}

public sealed class ListarUsuarios(IUsuariosRepository usuarios)
{
    public Task<IReadOnlyList<UsuarioResumen>> EjecutarAsync(string rolSolicitante, string? sucursalSolicitante, CancellationToken cancellationToken) =>
        usuarios.ListarAsync(rolSolicitante, sucursalSolicitante, cancellationToken);
    public Task<IReadOnlyList<SucursalOpcion>> SucursalesAsync(CancellationToken cancellationToken) => usuarios.ListarSucursalesAsync(cancellationToken);
    public Task<bool> SucursalActivaAsync(string id, CancellationToken cancellationToken) => usuarios.SucursalActivaAsync(id, cancellationToken);
    public Task<UsuarioResumen?> ObtenerAsync(string uid, CancellationToken cancellationToken) => usuarios.ObtenerAsync(uid, cancellationToken);
    public Task<IReadOnlyList<UsuarioAuditoriaItem>> AuditoriaAsync(string uid, CancellationToken cancellationToken) => usuarios.AuditoriaAsync(uid, cancellationToken);
    public Task<UsuarioResumen> CrearAsync(UsuarioCrear usuario, string actorUid, CancellationToken cancellationToken) => usuarios.CrearAsync(usuario, actorUid, cancellationToken);
    public Task<UsuarioResumen?> ActualizarAsync(UsuarioActualizar usuario, string actorUid, CancellationToken cancellationToken) => usuarios.ActualizarAsync(usuario, actorUid, cancellationToken);
    public Task<bool> DesbloquearAsync(string uid, string actorUid, CancellationToken cancellationToken) => usuarios.DesbloquearAsync(uid, actorUid, cancellationToken);
}
