using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class UsuariosRepository(ControlOperativoDbContext db) : IUsuariosRepository
{
    public async Task<IReadOnlyList<UsuarioResumen>> ListarAsync(string rolSolicitante, string? sucursalSolicitante, CancellationToken ct)
    {
        var users = await (from u in db.Usuarios.AsNoTracking()
               join a0 in db.AreasPreparacion.AsNoTracking() on u.AreaPreparacionId equals a0.Id into areas
               from a in areas.DefaultIfEmpty()
               where rolSolicitante == "superadmin" || u.Role == "viewer" || u.Role == "cocina"
               orderby u.Username.ToLower(), u.Username
               select new UsuarioResumen(u.Uid, u.Username, u.Role, u.SucursalId, u.Disabled,
                   u.MustChangePassword, u.LockedUntil, u.LastLoginAt, u.CreatedAt, u.UpdatedAt,
                   u.AreaPreparacionId, a == null ? null : a.Nombre, u.SucursalesAccesoJson, u.PermisosPersonalizados, u.PermisosJson))
            .ToListAsync(ct);

        if (rolSolicitante == "superadmin") return users;
        return users.Where(u => (u.Rol is "viewer" or "cocina")
            && (ParseArray(u.SucursalesAccesoJson).Contains(sucursalSolicitante ?? "", StringComparer.Ordinal)
                || u.SucursalId == sucursalSolicitante)).ToArray();
    }

    public async Task<IReadOnlyList<SucursalOpcion>> ListarSucursalesAsync(CancellationToken ct) =>
        await db.Sucursales.AsNoTracking().Where(s => s.Activa).OrderBy(s => s.Nombre)
            .Select(s => new SucursalOpcion(s.Id, s.Nombre)).ToListAsync(ct);

    public Task<bool> SucursalActivaAsync(string id, CancellationToken ct) =>
        db.Sucursales.AsNoTracking().AnyAsync(s => s.Id == id.Trim() && s.Activa, ct);

    public async Task<UsuarioResumen?> ObtenerAsync(string uid, CancellationToken ct) =>
        await (from u in db.Usuarios.AsNoTracking()
               join a0 in db.AreasPreparacion.AsNoTracking() on u.AreaPreparacionId equals a0.Id into areas
               from a in areas.DefaultIfEmpty()
               where u.Uid == uid
               select new UsuarioResumen(u.Uid, u.Username, u.Role, u.SucursalId, u.Disabled,
                   u.MustChangePassword, u.LockedUntil, u.LastLoginAt, u.CreatedAt, u.UpdatedAt,
                   u.AreaPreparacionId, a == null ? null : a.Nombre, u.SucursalesAccesoJson, u.PermisosPersonalizados, u.PermisosJson))
            .FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<UsuarioAuditoriaItem>> AuditoriaAsync(string uid, CancellationToken ct) =>
        await (from audit in db.AuditoriaUsuarios.AsNoTracking()
               join actor0 in db.Usuarios.AsNoTracking() on audit.ActorUid equals actor0.Uid into actors
               from actor in actors.DefaultIfEmpty()
               where audit.UsuarioUid == uid
               orderby audit.CreatedAt descending
               select new UsuarioAuditoriaItem(audit.Accion, actor == null ? "Sistema" : actor.Username, audit.Detalle, audit.CreatedAt))
            .Take(50).ToListAsync(ct);

    public async Task<UsuarioResumen> CrearAsync(UsuarioCrear user, string actorUid, CancellationToken ct)
    {
        var areaId = user.Rol == "cocina" && !string.IsNullOrWhiteSpace(user.AreaPreparacionId) ? user.AreaPreparacionId.Trim() : null;
        var entity = new UsuarioCuenta
        {
            Uid = Guid.NewGuid().ToString(), Username = user.Usuario.Trim(), Email = null, EmailLower = null, Role = user.Rol,
            SucursalId = user.SucursalId, SucursalesAccesoJson = JsonSerializer.Serialize(user.SucursalId is null ? Array.Empty<string>() : new[] { user.SucursalId }),
            AreaPreparacionId = areaId, Disabled = user.Deshabilitado,
            PasswordHash = PasswordHashService.Hash(user.Password),
            MustChangePassword = user.DebeCambiarContrasena, PasswordChangedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Usuarios.Add(entity);
        // usuario_auditoria has a foreign key to usuarios. Persist the principal first
        // because the EF model intentionally has no navigation defining insert order.
        await db.SaveChangesAsync(ct);
        db.AuditoriaUsuarios.Add(new UsuarioAuditoria
        {
            UsuarioUid = entity.Uid, ActorUid = actorUid, Accion = "creado",
            Detalle = JsonSerializer.Serialize(new { role = user.Rol, sucursalId = user.SucursalId, areaPreparacionId = areaId, disabled = user.Deshabilitado, debeCambiarContrasena = user.DebeCambiarContrasena })
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var areaNombre = areaId is null ? null : await db.AreasPreparacion.AsNoTracking().Where(a => a.Id == areaId).Select(a => a.Nombre).FirstOrDefaultAsync(ct);
        return Map(entity, areaNombre);
    }

    public async Task<UsuarioResumen?> ActualizarAsync(UsuarioActualizar data, string actorUid, CancellationToken ct)
    {
        var entity = await db.Usuarios.FirstOrDefaultAsync(u => u.Uid == data.Uid, ct);
        if (entity is null) return null;
        var oldRole = entity.Role; var oldBranch = entity.SucursalId; var oldBranches = entity.SucursalesAccesoJson;
        var oldPermissionsJson = entity.PermisosJson ?? "[]"; var oldPermissionsCustomized = entity.PermisosPersonalizados;
        var oldArea = entity.AreaPreparacionId; var oldDisabled = entity.Disabled; var oldName = entity.Username;
        var newArea = data.Rol == "cocina" && !string.IsNullOrWhiteSpace(data.AreaPreparacionId) ? data.AreaPreparacionId.Trim() : null;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        entity.Username = data.Usuario?.Trim() ?? entity.Username;
        entity.Role = data.Rol; entity.SucursalId = data.SucursalId; entity.AreaPreparacionId = newArea;
        if (data.Rol is "superadmin" or "inventario") entity.SucursalesAccesoJson = "[]";
        else if (data.Rol != oldRole || data.SucursalId != oldBranch)
            entity.SucursalesAccesoJson = JsonSerializer.Serialize(data.SucursalId is null ? Array.Empty<string>() : new[] { data.SucursalId });
        if (data.Rol != oldRole)
        {
            entity.PermisosPersonalizados = false;
            entity.PermisosJson = "[]";
        }
        if (data.Deshabilitado is not null) entity.Disabled = data.Deshabilitado.Value;
        var changes = new List<string>();
        if (entity.Username != oldName) changes.Add("usuario_modificado");
        if (entity.Role != oldRole) changes.Add("rol_cambiado");
        if (entity.Role != oldRole && (oldPermissionsCustomized || oldPermissionsJson != "[]")) changes.Add("permisos_reiniciados_por_cambio_de_rol");
        if (entity.SucursalId != oldBranch) changes.Add("sucursal_cambiada");
        if (entity.SucursalesAccesoJson != oldBranches) changes.Add("sucursales_acceso_actualizadas");
        if (entity.AreaPreparacionId != oldArea) changes.Add("area_preparacion_cambiada");
        if (!string.IsNullOrWhiteSpace(data.Password))
        {
            entity.PasswordHash = PasswordHashService.Hash(data.Password);
            entity.MustChangePassword = data.DebeCambiarContrasena;
            entity.PasswordChangedAt = DateTime.UtcNow;
            entity.TokenVersion++;
            entity.FailedAttempts = 0;
            entity.LockedUntil = null;
            changes.Add("contrasena_restablecida");
        }
        if (entity.Disabled != oldDisabled) changes.Add(entity.Disabled ? "deshabilitado" : "habilitado");
        entity.UpdatedAt = DateTime.UtcNow;
        if (changes.Count == 0) changes.Add("usuario_modificado");
        foreach (var action in changes)
        {
            object detail = action == "contrasena_restablecida"
                ? new { sucursalId = entity.SucursalId, debeCambiarContrasena = data.DebeCambiarContrasena, sesionesCerradas = true }
                : new { role = entity.Role, sucursalId = entity.SucursalId, areaPreparacionId = entity.AreaPreparacionId, disabled = entity.Disabled };
            db.AuditoriaUsuarios.Add(new UsuarioAuditoria { UsuarioUid = entity.Uid, ActorUid = actorUid, Accion = action, Detalle = JsonSerializer.Serialize(detail) });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var areaNombre = entity.AreaPreparacionId is null ? null : await db.AreasPreparacion.AsNoTracking().Where(a => a.Id == entity.AreaPreparacionId).Select(a => a.Nombre).FirstOrDefaultAsync(ct);
        return Map(entity, areaNombre);
    }

    public async Task<bool> DesbloquearAsync(string uid, string actorUid, CancellationToken ct)
    {
        var user = await db.Usuarios.FirstOrDefaultAsync(u => u.Uid == uid, ct);
        if (user is null) return false;
        user.FailedAttempts = 0; user.LockedUntil = null; user.UpdatedAt = DateTime.UtcNow;
        db.AuditoriaUsuarios.Add(new UsuarioAuditoria
        {
            UsuarioUid = uid, ActorUid = actorUid, Accion = "desbloqueado",
            Detalle = JsonSerializer.Serialize(new { sucursalId = user.SucursalId })
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<EstadoPermisosUsuario?> PermisosAsync(string uid, CancellationToken ct)
    {
        var user = await db.Usuarios.AsNoTracking().Where(x => x.Uid == uid)
            .Select(x => new { x.Role, x.PermisosPersonalizados, x.PermisosJson, x.SucursalesAccesoJson, x.SucursalId })
            .FirstOrDefaultAsync(ct);
        if (user is null) return null;
        var permissions = ParseArray(user.PermisosJson);
        var branches = ParseArray(user.SucursalesAccesoJson);
        if (branches.Count == 0 && user.SucursalId is not null) branches = [user.SucursalId];
        if (user.Role is "superadmin" or "inventario") branches = [];
        return new EstadoPermisosUsuario(user.PermisosPersonalizados, permissions.ToHashSet(StringComparer.Ordinal), branches);
    }

    public async Task<bool> GuardarPermisosAsync(string uid, IReadOnlyCollection<string> permisos, IReadOnlyCollection<string> sucursales, string actorUid, CancellationToken ct)
    {
        var user = await db.Usuarios.FirstOrDefaultAsync(x => x.Uid == uid, ct);
        if (user is null) return false;
        if (user.Role == "superadmin") throw new InvalidOperationException("El superadministrador conserva acceso completo y no usa permisos personalizados.");

        var branchRoles = user.Role is "admin" or "viewer" or "cocina" or "abastecimiento" or "encargado" or "produccion";
        var normalizedBranches = sucursales.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        if (!branchRoles) normalizedBranches = [];
        if ((user.Role is "encargado" or "produccion") && (normalizedBranches.Length != 1 || normalizedBranches[0] != user.SucursalId))
            throw new InvalidOperationException("Este rol opera únicamente en su sucursal asignada.");
        if (branchRoles && normalizedBranches.Length == 0)
            throw new InvalidOperationException("Asigna por lo menos una sucursal a esta cuenta.");
        if (normalizedBranches.Length > 0)
        {
            var active = await db.Sucursales.AsNoTracking().Where(x => x.Activa && normalizedBranches.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct);
            if (active.Count != normalizedBranches.Length)
                throw new InvalidOperationException("Una de las sucursales seleccionadas ya no está activa. Actualiza la página y vuelve a intentarlo.");
        }

        var safePermissions = permisos.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var oldPermissions = user.PermisosJson ?? "[]";
        var oldBranches = user.SucursalesAccesoJson;
        var oldPrimary = user.SucursalId;
        user.PermisosPersonalizados = true;
        user.PermisosJson = JsonSerializer.Serialize(safePermissions);
        user.SucursalesAccesoJson = JsonSerializer.Serialize(normalizedBranches);
        user.SucursalId = normalizedBranches.FirstOrDefault();
        user.UpdatedAt = DateTime.UtcNow;
        var details = JsonSerializer.Serialize(new
        {
            accesosPersonalizados = true,
            permisos = safePermissions,
            sucursalesAntes = ParseArray(oldBranches),
            sucursales = normalizedBranches,
            sucursalPrincipalAnterior = oldPrimary,
            sucursalPrincipal = user.SucursalId,
            permisosAntes = ParseArray(oldPermissions)
        });
        db.AuditoriaUsuarios.Add(new UsuarioAuditoria
        {
            UsuarioUid = uid, ActorUid = actorUid, Accion = "permisos_actualizados", Detalle = details
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> RestablecerPermisosAsync(string uid, string actorUid, CancellationToken ct)
    {
        var user = await db.Usuarios.FirstOrDefaultAsync(x => x.Uid == uid, ct);
        if (user is null) return false;
        if (user.Role == "superadmin") throw new InvalidOperationException("El superadministrador conserva acceso completo y no usa permisos personalizados.");
        var previous = ParseArray(user.PermisosJson);
        var wasCustomized = user.PermisosPersonalizados;
        user.PermisosPersonalizados = false;
        user.PermisosJson = "[]";
        user.UpdatedAt = DateTime.UtcNow;
        db.AuditoriaUsuarios.Add(new UsuarioAuditoria
        {
            UsuarioUid = uid,
            ActorUid = actorUid,
            Accion = "permisos_restablecidos_al_rol",
            Detalle = JsonSerializer.Serialize(new { personalizadosAntes = wasCustomized, permisosAntes = previous, rol = user.Role })
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static UsuarioResumen Map(UsuarioCuenta u, string? areaNombre = null) => new(u.Uid, u.Username, u.Role, u.SucursalId,
        u.Disabled, u.MustChangePassword, u.LockedUntil, u.LastLoginAt, u.CreatedAt, u.UpdatedAt, u.AreaPreparacionId, areaNombre,
        u.SucursalesAccesoJson, u.PermisosPersonalizados, u.PermisosJson);

    private static List<string> ParseArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<string>>(json) ?? []; }
        catch (JsonException) { return []; }
    }
}
