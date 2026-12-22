using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Security;

public sealed class AccesoLegacyPostgres(ControlOperativoDbContext db) : IAccesoService
{
    public async Task<CuentaAcceso?> AutenticarAsync(string usuario, string contrasena, CancellationToken ct)
    {
        var account = await db.Usuarios.FirstOrDefaultAsync(x => x.Username.ToLower() == usuario.Trim().ToLower()
            && db.Empresas.Any(e => e.Id == x.EmpresaId), ct);
        if (account is null || account.Disabled) return null;
        if (account.LockedUntil is not null && account.LockedUntil > DateTime.UtcNow) return null;
        var verification=PasswordHashService.Verify(account,contrasena,account.PasswordHash);
        if (!verification.Valid)
        {
            account.FailedAttempts++;
            if (account.FailedAttempts >= 5)
            {
                account.FailedAttempts = 0;
                account.LockedUntil = DateTime.UtcNow.AddMinutes(15);
            }
            await db.SaveChangesAsync(ct);
            return null;
        }
        account.LastLoginAt = DateTime.UtcNow;
        if(verification.NeedsRehash)account.PasswordHash=PasswordHashService.Hash(contrasena);
        account.FailedAttempts = 0;
        account.LockedUntil = null;
        await db.SaveChangesAsync(ct);
        return Map(account);
    }

    public async Task<CuentaAcceso?> ObtenerActivaAsync(string uid, CancellationToken ct)
    {
        var account = await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(x => x.Uid == uid && !x.Disabled
            && db.Empresas.Any(e => e.Id == x.EmpresaId), ct);
        return account is null ? null : Map(account);
    }

    public async Task<bool> CambiarContrasenaAsync(string uid, string actual, string nueva, CancellationToken ct)
    {
        var account = await db.Usuarios.FirstOrDefaultAsync(x => x.Uid == uid && !x.Disabled
            && db.Empresas.Any(e => e.Id == x.EmpresaId), ct);
        if(account is null)return false;
        if(!PasswordHashService.Verify(account,actual,account.PasswordHash).Valid
            ||PasswordHashService.Verify(account,nueva,account.PasswordHash).Valid)return false;
        var wasRequired = account.MustChangePassword;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        account.PasswordHash = PasswordHashService.Hash(nueva);
        account.MustChangePassword = false;
        account.TokenVersion++;
        account.PasswordChangedAt = DateTime.UtcNow;
        account.UpdatedAt = DateTime.UtcNow;
        db.AuditoriaUsuarios.Add(new UsuarioAuditoria
        {
            UsuarioUid = uid, ActorUid = uid, Accion = "contrasena_cambiada",
            Detalle = System.Text.Json.JsonSerializer.Serialize(new { obligatorio = wasRequired })
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    private static CuentaAcceso Map(UsuarioCuenta user) => new(user.Uid, user.Username, user.Role,
        user.SucursalId, user.Disabled, user.MustChangePassword, user.TokenVersion, user.AreaPreparacionId, user.EmpresaId);
}
