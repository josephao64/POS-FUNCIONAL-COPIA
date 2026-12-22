using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Security;

public enum PinResultado { Guardado, PinInvalido, PinDuplicado, ContrasenaIncorrecta, Bloqueado, SinAcceso }

/// <summary>
/// PIN numérico único por usuario (4 a 6 dígitos) para autorizaciones rápidas en el POS sin digitar usuario y
/// contraseña (por ejemplo cancelar cuentas/artículos de mesa, editar precios o transferir cuentas).
/// Solo se almacena su hash y se valida unicidad global entre todos los usuarios.
/// </summary>
public sealed partial class PinAdministradorService(ControlOperativoDbContext db)
{
    private const int MaxIntentos = 5;

    public static bool EsPinValido(string? pin) =>
        pin is not null && FormatoPin().IsMatch(pin) && pin.Distinct().Count() > 1;

    public Task<bool> TienePinAsync(string uid, CancellationToken ct) =>
        db.Usuarios.AsNoTracking().AnyAsync(x => x.Uid == uid && x.PinHash != null, ct);

    public async Task<Dictionary<string, DateTime?>> ListarEstadoPinAsync(string[] uids, CancellationToken ct)
    {
        if (uids.Length == 0) return new(StringComparer.Ordinal);
        var rows = await db.Usuarios.AsNoTracking()
            .Where(x => uids.Contains(x.Uid) && x.PinHash != null)
            .Select(x => new { x.Uid, x.PinActualizadoAt })
            .ToListAsync(ct);
        return rows.ToDictionary(x => x.Uid, x => x.PinActualizadoAt, StringComparer.Ordinal);
    }

    public async Task<bool> PinEnUsoPorOtroAsync(string? excludeUid, string pin, CancellationToken ct)
    {
        var normalized = (pin ?? "").Trim();
        if (!EsPinValido(normalized)) return false;
        var candidates = await db.Usuarios.AsNoTracking()
            .Where(x => x.PinHash != null && (excludeUid == null || x.Uid != excludeUid))
            .Select(x => new UsuarioCuenta { Uid = x.Uid, PinHash = x.PinHash })
            .ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            if (PasswordHashService.Verify(candidate, normalized, candidate.PinHash).Valid)
                return true;
        }
        return false;
    }

    public async Task<string> SugerirPinUnicoAsync(CancellationToken ct)
    {
        var existing = await db.Usuarios.AsNoTracking()
            .Where(x => x.PinHash != null)
            .Select(x => new UsuarioCuenta { Uid = x.Uid, PinHash = x.PinHash })
            .ToListAsync(ct);

        for (var attempt = 0; attempt < 40; attempt++)
        {
            var candidate = RandomNumberGenerator.GetInt32(1000, 10000).ToString("D4");
            if (!EsPinValido(candidate)) continue;
            if (!existing.Any(u => PasswordHashService.Verify(u, candidate, u.PinHash).Valid))
                return candidate;
        }

        for (var attempt = 0; attempt < 40; attempt++)
        {
            var candidate = RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
            if (!EsPinValido(candidate)) continue;
            if (!existing.Any(u => PasswordHashService.Verify(u, candidate, u.PinHash).Valid))
                return candidate;
        }

        throw new InvalidOperationException("No se pudo sugerir un PIN único en este momento. Ingresa uno manualmente.");
    }

    public async Task<PinResultado> EstablecerAsync(string uid, string contrasenaActual, string nuevoPin, CancellationToken ct)
    {
        nuevoPin = (nuevoPin ?? "").Trim();
        if (!EsPinValido(nuevoPin)) return PinResultado.PinInvalido;
        var account = await db.Usuarios.FirstOrDefaultAsync(x => x.Uid == uid && !x.Disabled, ct);
        if (account is null) return PinResultado.SinAcceso;

        var now = DateTime.UtcNow;
        if (account.PosAuthLockedUntil is not null && account.PosAuthLockedUntil > now) return PinResultado.Bloqueado;
        if (!PasswordHashService.Verify(account, contrasenaActual, account.PasswordHash).Valid)
        {
            account.PosAuthFailedAttempts++;
            if (account.PosAuthFailedAttempts >= MaxIntentos)
            {
                account.PosAuthFailedAttempts = 0;
                account.PosAuthLockedUntil = now.AddMinutes(15);
            }
            await db.SaveChangesAsync(ct);
            return account.PosAuthLockedUntil is not null && account.PosAuthLockedUntil > now
                ? PinResultado.Bloqueado : PinResultado.ContrasenaIncorrecta;
        }

        if (await PinEnUsoPorOtroAsync(uid, nuevoPin, ct))
            return PinResultado.PinDuplicado;

        var teniaPin = account.PinHash is not null;
        account.PosAuthFailedAttempts = 0;
        account.PosAuthLockedUntil = null;
        account.PinHash = PasswordHashService.Hash(nuevoPin);
        account.PinActualizadoAt = now;
        account.UpdatedAt = now;
        db.AuditoriaUsuarios.Add(new UsuarioAuditoria
        {
            UsuarioUid = uid, ActorUid = uid, Accion = teniaPin ? "pin_admin_cambiado" : "pin_admin_creado",
            Detalle = JsonSerializer.Serialize(new { origen = "perfil" })
        });
        await db.SaveChangesAsync(ct);
        return PinResultado.Guardado;
    }

    public async Task<PinResultado> EstablecerDesdeAdministracionAsync(string targetUid, string nuevoPin, string actorUid, CancellationToken ct)
    {
        nuevoPin = (nuevoPin ?? "").Trim();
        if (!EsPinValido(nuevoPin)) return PinResultado.PinInvalido;
        var account = await db.Usuarios.FirstOrDefaultAsync(x => x.Uid == targetUid, ct);
        if (account is null) return PinResultado.SinAcceso;

        if (await PinEnUsoPorOtroAsync(targetUid, nuevoPin, ct))
            return PinResultado.PinDuplicado;

        var now = DateTime.UtcNow;
        var teniaPin = account.PinHash is not null;
        account.PosAuthFailedAttempts = 0;
        account.PosAuthLockedUntil = null;
        account.PinHash = PasswordHashService.Hash(nuevoPin);
        account.PinActualizadoAt = now;
        account.UpdatedAt = now;
        db.AuditoriaUsuarios.Add(new UsuarioAuditoria
        {
            UsuarioUid = targetUid,
            ActorUid = actorUid,
            Accion = teniaPin ? "pin_usuario_cambiado" : "pin_usuario_asignado",
            Detalle = JsonSerializer.Serialize(new { origen = "usuarios" })
        });
        await db.SaveChangesAsync(ct);
        return PinResultado.Guardado;
    }

    public async Task<bool> QuitarDesdeAdministracionAsync(string targetUid, string actorUid, CancellationToken ct)
    {
        var account = await db.Usuarios.FirstOrDefaultAsync(x => x.Uid == targetUid, ct);
        if (account is null) return false;
        if (account.PinHash is null) return true;

        var now = DateTime.UtcNow;
        account.PinHash = null;
        account.PinActualizadoAt = null;
        account.UpdatedAt = now;
        db.AuditoriaUsuarios.Add(new UsuarioAuditoria
        {
            UsuarioUid = targetUid,
            ActorUid = actorUid,
            Accion = "pin_usuario_eliminado",
            Detalle = JsonSerializer.Serialize(new { origen = "usuarios" })
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    [GeneratedRegex(@"^\d{4,6}$", RegexOptions.CultureInvariant)]
    private static partial Regex FormatoPin();
}
