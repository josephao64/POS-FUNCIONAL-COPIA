namespace ControlOperativo.Application.Abstractions;

public sealed record CuentaAcceso(string Uid, string Usuario, string Rol, string? SucursalId, bool Deshabilitado, bool DebeCambiarContrasena, int TokenVersion, string? AreaPreparacionId = null,
    string EmpresaId = ControlOperativo.Domain.Entities.EmpresaOrganizacion.PrincipalId);

public interface IAccesoService
{
    Task<CuentaAcceso?> AutenticarAsync(string usuario, string contrasena, CancellationToken cancellationToken);
    Task<CuentaAcceso?> ObtenerActivaAsync(string uid, CancellationToken cancellationToken);
    Task<bool> CambiarContrasenaAsync(string uid, string actual, string nueva, CancellationToken cancellationToken);
}
