namespace ControlOperativo.Domain.Entities;

public sealed class UsuarioCuenta
{
    public string Uid { get; set; } = "";
    public string EmpresaId { get; private set; } = EmpresaOrganizacion.PrincipalId;
    public string Username { get; set; } = "";
    public string? Email { get; set; }
    public string? EmailLower { get; set; }
    public string Role { get; set; } = "viewer";
    public string? SucursalId { get; set; }
    public string SucursalesAccesoJson { get; set; } = "[]";
    public bool PermisosPersonalizados { get; set; }
    public string PermisosJson { get; set; } = "[]";
    public string? AreaPreparacionId { get; set; }
    public bool Disabled { get; set; }
    public string? PasswordHash { get; set; }
    public bool MustChangePassword { get; set; }
    public DateTime? LockedUntil { get; set; }
    public int FailedAttempts { get; set; }
    /// <summary>Intentos fallidos de autorización en el POS. No bloquean el inicio de sesión normal.</summary>
    public int PosAuthFailedAttempts { get; set; }
    public DateTime? PosAuthLockedUntil { get; set; }
    /// <summary>Hash del PIN numérico de administrador (4 a 6 dígitos) con el que autoriza acciones en el POS.</summary>
    public string? PinHash { get; set; }
    public DateTime? PinActualizadoAt { get; set; }
    public int TokenVersion { get; set; }
    public DateTime? PasswordChangedAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
