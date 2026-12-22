using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace ControlOperativo.Infrastructure.Security;

public enum SsoAdminEstado { Permitido, NoEncontrado, DebeCambiarContrasena }

public sealed record SsoAdminResultado(SsoAdminEstado Estado, string? Uid = null);

/// <summary>
/// Empareja a quien probó su identidad en el SSO con un administrador que ya existe en esta aplicación. Nunca crea usuarios ni da permisos:
/// busca por nombre de usuario y, solo si el correo viene verificado y es único, por correo; exige cuenta activa, sin bloqueo y con rol
/// administrativo (admin o superadmin).
/// </summary>
public sealed class SsoAdminService(ControlOperativoDbContext db)
{
    public static bool EsRolAdministrativo(string? rol) => rol is "admin" or "superadmin";

    public async Task<SsoAdminResultado> BuscarAdministradorAsync(string? usuarioSso, string? correo, bool correoVerificado, CancellationToken ct)
    {
        var username = (usuarioSso ?? "").Trim().ToLowerInvariant();
        UsuarioCuenta? user = null;
        if (username.Length > 0)
            user = await db.Usuarios.FirstOrDefaultAsync(x => x.Username.ToLower() == username
                && db.Empresas.Any(e => e.Id == x.EmpresaId), ct);
        if (user is null && correoVerificado && !string.IsNullOrWhiteSpace(correo))
        {
            var email = correo.Trim().ToLowerInvariant();
            var matches = await db.Usuarios.Where(x => x.EmailLower == email && db.Empresas.Any(e => e.Id == x.EmpresaId))
                .Take(2).ToListAsync(ct);
            if (matches.Count == 1) user = matches[0]; // correo repetido en varios usuarios: no se adivina cuál
        }

        var now = DateTime.UtcNow;
        if (user is null || user.Disabled || (user.LockedUntil is not null && user.LockedUntil > now) || !EsRolAdministrativo(user.Role))
            return new(SsoAdminEstado.NoEncontrado);
        // Con la contraseña vencida el cookie de la app se rechaza fuera de la pantalla de cambio: primero debe entrar con su contraseña.
        if (user.MustChangePassword) return new(SsoAdminEstado.DebeCambiarContrasena);

        user.LastLoginAt = now;
        db.AuditoriaUsuarios.Add(new UsuarioAuditoria
        {
            UsuarioUid = user.Uid, ActorUid = user.Uid, Accion = "login_sso",
            Detalle = JsonSerializer.Serialize(new { origen = "keycloak" })
        });
        await db.SaveChangesAsync(ct);
        return new(SsoAdminEstado.Permitido, user.Uid);
    }
}
