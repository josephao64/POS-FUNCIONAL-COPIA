using System.Collections.Concurrent;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class HmacPosDescuentoTokenProtector : IPosDescuentoTokenProtector
{
    public static readonly HmacPosDescuentoTokenProtector SharedFallback = new();
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    public string Protect(string payload, TimeSpan lifetime)
    {
        var exp = DateTimeOffset.UtcNow.Add(lifetime).ToUnixTimeSeconds();
        var raw = $"{exp}.{Convert.ToBase64String(Encoding.UTF8.GetBytes(payload))}";
        var sig = ComputeSig(raw);
        return $"{raw}.{sig}";
    }

    public bool TryUnprotect(string token, out string payload)
    {
        payload = "";
        if (string.IsNullOrWhiteSpace(token)) return false;
        var parts = token.Split('.');
        if (parts.Length != 3) return false;
        var raw = $"{parts[0]}.{parts[1]}";
        var expectedSig = ComputeSig(raw);
        var actualBytes = Encoding.UTF8.GetBytes(parts[2]);
        var expectedBytes = Encoding.UTF8.GetBytes(expectedSig);
        if (actualBytes.Length != expectedBytes.Length || !CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes))
            return false;
        if (!long.TryParse(parts[0], out var exp) || DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp)
            return false;
        try
        {
            payload = Encoding.UTF8.GetString(Convert.FromBase64String(parts[1]));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private string ComputeSig(string data)
    {
        using var hmac = new HMACSHA256(_key);
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(data)));
    }
}

public sealed class DescuentosPosRepository(
    ControlOperativoDbContext db,
    IPosDescuentoTokenProtector? tokenProtector = null) : IDescuentosPosRepository
{
    private static readonly ConcurrentDictionary<string, (DateTimeOffset Desde, int Intentos)> AuthFailures = new();
    private const int PosAuthMaxAttempts = 5;
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(30);
    private static readonly string DummyHash = BCrypt.Net.BCrypt.HashPassword("pos-discount-dummy", 10);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IPosDescuentoTokenProtector _protector = tokenProtector ?? HmacPosDescuentoTokenProtector.SharedFallback;

    private sealed record TokenPayload(
        string SucursalId,
        string AperturaId,
        string DescuentoId,
        string Codigo,
        string Nombre,
        decimal Porcentaje,
        bool EsCortesia,
        string AutorizadoPorUid,
        string AutorizadoPorNombre,
        string Motivo,
        string Modo = "usuario");

    public async Task<IReadOnlyList<PosDescuentoAdminItem>> ListarAdminAsync(string? sucursalId, bool esSuperadmin, CancellationToken ct)
    {
        var query = db.PosDescuentos.AsNoTracking();
        if (!esSuperadmin)
        {
            if (string.IsNullOrWhiteSpace(sucursalId)) return [];
            query = query.Where(d => d.SucursalId == sucursalId || d.SucursalId == null);
        }
        else if (!string.IsNullOrWhiteSpace(sucursalId) && sucursalId != "all")
        {
            query = query.Where(d => d.SucursalId == sucursalId || d.SucursalId == null);
        }

        var discounts = await query
            .OrderByDescending(d => d.Activo)
            .ThenByDescending(d => d.Porcentaje)
            .ThenBy(d => d.Codigo)
            .ToListAsync(ct);

        if (discounts.Count == 0) return [];

        var discountIds = discounts.Select(d => d.Id).ToArray();
        var branches = await db.Sucursales.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Nombre, ct);
        var assignments = await (
            from link in db.PosDescuentoUsuarios.AsNoTracking()
            join user in db.Usuarios.AsNoTracking() on link.UsuarioUid equals user.Uid
            where discountIds.Contains(link.DescuentoId)
            orderby user.Username
            select new { link.DescuentoId, user.Uid, user.Username, user.Role, user.SucursalId }
        ).ToListAsync(ct);

        var byDiscount = assignments
            .GroupBy(x => x.DescuentoId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<PosDescuentoUsuarioResumen>)g
                    .Select(u => new PosDescuentoUsuarioResumen(u.Uid, u.Username, u.Role, u.SucursalId))
                    .ToArray(),
                StringComparer.Ordinal);

        return discounts.Select(d => new PosDescuentoAdminItem(
            d.Id,
            d.SucursalId,
            d.SucursalId is null ? "Todas las sucursales" : branches.GetValueOrDefault(d.SucursalId, d.SucursalId),
            d.Codigo,
            d.Nombre,
            d.Porcentaje,
            ReglasDescuentosPos.EsCortesia(d.Porcentaje),
            d.Activo,
            d.AplicaTodosAdmins,
            byDiscount.GetValueOrDefault(d.Id) ?? [],
            d.CreatedAt,
            d.UpdatedAt,
            d.PermiteCodigo)).ToArray();
    }

    public async Task<IReadOnlyList<PosDescuentoUsuarioResumen>> ListarUsuariosAsignablesAsync(string? sucursalId, bool esSuperadmin, CancellationToken ct)
    {
        var query = db.Usuarios.AsNoTracking().Where(u => !u.Disabled);
        if (!esSuperadmin)
        {
            if (string.IsNullOrWhiteSpace(sucursalId)) return [];
            query = query.Where(u => u.SucursalId == sucursalId && u.Role != "superadmin");
        }
        else if (!string.IsNullOrWhiteSpace(sucursalId) && sucursalId != "all")
        {
            query = query.Where(u => u.SucursalId == sucursalId || u.SucursalId == null || u.Role == "superadmin");
        }

        return await query
            .OrderBy(u => u.Username)
            .Select(u => new PosDescuentoUsuarioResumen(u.Uid, u.Username, u.Role, u.SucursalId))
            .ToListAsync(ct);
    }

    public async Task<PosDescuentoAdminItem> GuardarAsync(
        GuardarDescuentoPosSolicitud datos,
        string? sucursalScope,
        bool esSuperadmin,
        string actorUid,
        string username,
        string role,
        string? ip,
        CancellationToken ct)
    {
        var codigo = ReglasDescuentosPos.NormalizarCodigo(datos.Codigo);
        var nombre = ReglasDescuentosPos.NormalizarNombre(datos.Nombre);
        var porcentaje = ReglasDescuentosPos.ValidarPorcentaje(datos.Porcentaje);
        var userIds = (datos.UsuarioUids ?? [])
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (!datos.AplicaTodosAdmins && userIds.Length == 0)
            throw new InvalidOperationException("Selecciona al menos un usuario autorizado o activa la opción para administradores.");

        string? targetBranch;
        if (esSuperadmin)
        {
            targetBranch = string.IsNullOrWhiteSpace(datos.SucursalId) || datos.SucursalId == "all"
                ? null
                : datos.SucursalId.Trim();
        }
        else
        {
            if (string.IsNullOrWhiteSpace(sucursalScope))
                throw new UnauthorizedAccessException("Tu cuenta no tiene una sucursal asignada.");
            targetBranch = sucursalScope.Trim();
        }

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var branchName = "Todas las sucursales";
        if (targetBranch is not null)
        {
            var branch = await db.Sucursales.AsNoTracking().FirstOrDefaultAsync(s => s.Id == targetBranch && s.Activa, ct)
                ?? throw new InvalidOperationException("La sucursal seleccionada no existe o está inactiva.");
            branchName = branch.Nombre;
        }

        var assignedUsers = userIds.Length == 0
            ? []
            : await db.Usuarios.AsNoTracking()
                .Where(u => userIds.Contains(u.Uid) && !u.Disabled)
                .OrderBy(u => u.Username)
                .ToListAsync(ct);

        if (assignedUsers.Count != userIds.Length)
            throw new InvalidOperationException("Uno o más usuarios seleccionados no existen o están deshabilitados.");

        if (targetBranch is not null)
        {
            var invalidBranchUser = assignedUsers.FirstOrDefault(u =>
                u.Role != "superadmin" && u.SucursalId is not null && u.SucursalId != targetBranch);
            if (invalidBranchUser is not null)
                throw new InvalidOperationException($"El usuario '{invalidBranchUser.Username}' pertenece a otra sucursal y no puede asignarse a este descuento.");
        }

        if (!esSuperadmin && assignedUsers.Any(u => u.Role == "superadmin"))
            throw new UnauthorizedAccessException("No puedes asignar cuentas superadmin desde una sucursal.");

        var isEdit = !string.IsNullOrWhiteSpace(datos.Id);
        PosDescuento entity;
        object? prevSnapshot = null;
        var now = DateTime.UtcNow;

        if (isEdit)
        {
            entity = await db.PosDescuentos.FirstOrDefaultAsync(d => d.Id == datos.Id!.Trim(), ct)
                ?? throw new InvalidOperationException("El descuento que intentas editar no existe.");
            if (!esSuperadmin && entity.SucursalId != targetBranch)
                throw new UnauthorizedAccessException("Solo un superadmin puede modificar descuentos globales o de otra sucursal.");

            prevSnapshot = new
            {
                entity.SucursalId,
                entity.Codigo,
                entity.Nombre,
                entity.Porcentaje,
                entity.Activo,
                entity.AplicaTodosAdmins
            };
        }
        else
        {
            entity = new PosDescuento
            {
                Id = Guid.NewGuid().ToString(),
                CreatedBy = actorUid,
                CreatedAt = now
            };
            db.PosDescuentos.Add(entity);
        }

        // Evitar códigos duplicados dentro del mismo alcance (o conflicto entre global y sucursal).
        var conflict = await db.PosDescuentos.AsNoTracking()
            .Where(d => d.Id != entity.Id && d.Codigo == codigo)
            .Where(d => targetBranch == null || d.SucursalId == null || d.SucursalId == targetBranch)
            .FirstOrDefaultAsync(ct);

        if (conflict is not null)
            throw new InvalidOperationException($"Ya existe un descuento con el código '{codigo}' en este alcance.");

        entity.SucursalId = targetBranch;
        entity.Codigo = codigo;
        entity.Nombre = nombre;
        entity.Porcentaje = porcentaje;
        entity.Activo = datos.Activo;
        entity.AplicaTodosAdmins = datos.AplicaTodosAdmins;
        entity.PermiteCodigo = datos.PermiteCodigo;
        entity.UpdatedAt = now;

        await db.SaveChangesAsync(ct);

        var currentLinks = await db.PosDescuentoUsuarios
            .Where(x => x.DescuentoId == entity.Id)
            .ToListAsync(ct);
        if (currentLinks.Count > 0)
            db.PosDescuentoUsuarios.RemoveRange(currentLinks);

        foreach (var u in assignedUsers)
        {
            db.PosDescuentoUsuarios.Add(new PosDescuentoUsuario
            {
                DescuentoId = entity.Id,
                UsuarioUid = u.Uid,
                CreatedAt = now
            });
        }

        var esCortesia = ReglasDescuentosPos.EsCortesia(porcentaje);
        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid,
            UsuarioNombre = username,
            Rol = role,
            SucursalId = targetBranch,
            Modulo = "Descuentos",
            Accion = isEdit ? "Actualizar descuento POS" : "Crear descuento POS",
            Entidad = "DescuentoPos",
            EntidadId = entity.Id,
            Descripcion = $"{codigo} · {nombre} · {porcentaje:0.##}%{(esCortesia ? " (Cortesía)" : "")}",
            Resultado = "Exitoso",
            DatosAnteriores = prevSnapshot is null ? null : JsonSerializer.Serialize(prevSnapshot, JsonOptions),
            DatosNuevos = JsonSerializer.Serialize(new
            {
                entity.Id,
                entity.SucursalId,
                entity.Codigo,
                entity.Nombre,
                entity.Porcentaje,
                esCortesia,
                entity.Activo,
                entity.AplicaTodosAdmins,
                usuarios = assignedUsers.Select(u => u.Username).ToArray()
            }, JsonOptions),
            Ruta = "/descuentos",
            Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new PosDescuentoAdminItem(
            entity.Id,
            entity.SucursalId,
            branchName,
            entity.Codigo,
            entity.Nombre,
            entity.Porcentaje,
            esCortesia,
            entity.Activo,
            entity.AplicaTodosAdmins,
            assignedUsers.Select(u => new PosDescuentoUsuarioResumen(u.Uid, u.Username, u.Role, u.SucursalId)).ToArray(),
            entity.CreatedAt,
            entity.UpdatedAt,
            entity.PermiteCodigo);
    }

    public async Task<IReadOnlyDictionary<string, UsuarioDescuentoEstado>> ListarEstadoPorUsuariosAsync(
        IReadOnlyList<string> usuarioUids,
        CancellationToken ct)
    {
        var result = new Dictionary<string, UsuarioDescuentoEstado>(StringComparer.Ordinal);
        if (usuarioUids is null || usuarioUids.Count == 0) return result;

        var uids = usuarioUids.Distinct(StringComparer.Ordinal).ToArray();
        var branches = await db.Sucursales.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Nombre, ct);

        var rows = await (
            from link in db.PosDescuentoUsuarios.AsNoTracking()
            join d in db.PosDescuentos.AsNoTracking() on link.DescuentoId equals d.Id
            where uids.Contains(link.UsuarioUid) && d.Activo
            orderby d.PermiteCodigo descending, d.Porcentaje descending, d.UpdatedAt descending
            select new
            {
                link.UsuarioUid,
                d.Id,
                d.Codigo,
                d.Nombre,
                d.Porcentaje,
                d.PermiteCodigo,
                d.SucursalId
            }
        ).ToListAsync(ct);

        foreach (var group in rows.GroupBy(x => x.UsuarioUid, StringComparer.Ordinal))
        {
            var items = group.ToList();
            var primary = items[0];
            var anyCode = items.Any(x => x.PermiteCodigo);
            var branchName = primary.SucursalId is null
                ? "Todas las sucursales"
                : branches.GetValueOrDefault(primary.SucursalId, primary.SucursalId);

            result[group.Key] = new UsuarioDescuentoEstado(
                UsuarioUid: group.Key,
                TieneDescuento: true,
                PermiteCodigo: anyCode,
                DescuentoId: primary.Id,
                Codigo: primary.PermiteCodigo ? primary.Codigo : "",
                Nombre: primary.Nombre,
                Porcentaje: primary.Porcentaje,
                EsCortesia: ReglasDescuentosPos.EsCortesia(primary.Porcentaje),
                SucursalId: primary.SucursalId,
                SucursalNombre: branchName,
                TotalAsignados: items.Count);
        }

        return result;
    }

    public async Task<UsuarioDescuentoEstado> GuardarDescuentoUsuarioAsync(
        string targetUid,
        GuardarDescuentoUsuarioSolicitud solicitud,
        string? sucursalScope,
        bool esSuperadmin,
        string actorUid,
        string username,
        string role,
        string? ip,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(targetUid))
            throw new InvalidOperationException("Usuario inválido.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var target = await db.Usuarios.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Uid == targetUid.Trim(), ct)
            ?? throw new InvalidOperationException("El usuario no existe.");

        if (target.Role is not ("superadmin" or "admin" or "viewer"))
            throw new InvalidOperationException("Este rol no opera descuentos ni códigos en el POS.");

        if (!esSuperadmin)
        {
            var scope = (sucursalScope ?? "").Trim();
            if (scope.Length == 0 || target.SucursalId != scope || (target.Role != "viewer" && target.Uid != actorUid))
                throw new UnauthorizedAccessException("No tienes permiso para gestionar descuentos POS de este usuario.");
        }

        var now = DateTime.UtcNow;
        var existingLinks = await db.PosDescuentoUsuarios
            .Where(x => x.UsuarioUid == target.Uid)
            .ToListAsync(ct);

        if (!solicitud.Habilitado)
        {
            var linkedIds = existingLinks.Select(x => x.DescuentoId).Distinct(StringComparer.Ordinal).ToArray();
            if (existingLinks.Count > 0)
            {
                db.PosDescuentoUsuarios.RemoveRange(existingLinks);
                await db.SaveChangesAsync(ct);
            }

            if (linkedIds.Length > 0)
            {
                var otherCounts = await db.PosDescuentoUsuarios.AsNoTracking()
                    .Where(x => linkedIds.Contains(x.DescuentoId))
                    .GroupBy(x => x.DescuentoId)
                    .Select(g => g.Key)
                    .ToListAsync(ct);
                var stillShared = otherCounts.ToHashSet(StringComparer.Ordinal);
                var soloDiscounts = await db.PosDescuentos
                    .Where(d => linkedIds.Contains(d.Id) && !d.AplicaTodosAdmins && !stillShared.Contains(d.Id))
                    .ToListAsync(ct);
                foreach (var d in soloDiscounts)
                {
                    d.Activo = false;
                    d.UpdatedAt = now;
                }
            }

            db.Bitacora.Add(new BitacoraEvento
            {
                UsuarioUid = actorUid,
                UsuarioNombre = username,
                Rol = role,
                SucursalId = target.SucursalId,
                Modulo = "Descuentos",
                Accion = "Deshabilitar descuento POS de usuario",
                Entidad = "Usuario",
                EntidadId = target.Uid,
                Descripcion = $"Descuentos/código POS deshabilitados para {target.Username}",
                Resultado = "Exitoso",
                Ruta = "/usuarios",
                Ip = ip
            });

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            var branchOff = target.SucursalId is null
                ? "Todas las sucursales"
                : await db.Sucursales.AsNoTracking().Where(s => s.Id == target.SucursalId).Select(s => s.Nombre).FirstOrDefaultAsync(ct) ?? target.SucursalId;
            return new UsuarioDescuentoEstado(target.Uid, false, false, null, "", "", 0m, false, target.SucursalId, branchOff, 0);
        }

        if (target.Disabled)
            throw new InvalidOperationException("No puedes habilitar descuentos POS a una cuenta deshabilitada.");

        var porcentaje = ReglasDescuentosPos.ValidarPorcentaje(solicitud.Porcentaje);
        var esCortesia = ReglasDescuentosPos.EsCortesia(porcentaje);

        string? targetBranch;
        if (esSuperadmin)
        {
            targetBranch = string.IsNullOrWhiteSpace(solicitud.SucursalId) || solicitud.SucursalId == "all"
                ? (target.Role == "superadmin" ? null : target.SucursalId)
                : solicitud.SucursalId.Trim();
            if (target.Role != "superadmin" && target.SucursalId is not null && targetBranch is not null && targetBranch != target.SucursalId)
                throw new InvalidOperationException($"El usuario '{target.Username}' pertenece a otra sucursal.");
        }
        else
        {
            targetBranch = sucursalScope!.Trim();
        }

        var branchName = "Todas las sucursales";
        if (targetBranch is not null)
        {
            var branch = await db.Sucursales.AsNoTracking().FirstOrDefaultAsync(s => s.Id == targetBranch && s.Activa, ct)
                ?? throw new InvalidOperationException("La sucursal seleccionada no existe o está inactiva.");
            branchName = branch.Nombre;
        }

        PosDescuento? editablePersonal = null;
        var preferredId = string.IsNullOrWhiteSpace(solicitud.DescuentoId) ? null : solicitud.DescuentoId.Trim();
        var candidateIds = existingLinks.Select(x => x.DescuentoId).Distinct(StringComparer.Ordinal).ToArray();
        if (candidateIds.Length > 0)
        {
            var otherUserIds = await db.PosDescuentoUsuarios.AsNoTracking()
                .Where(x => candidateIds.Contains(x.DescuentoId) && x.UsuarioUid != target.Uid)
                .Select(x => x.DescuentoId)
                .Distinct()
                .ToListAsync(ct);
            var sharedSet = otherUserIds.ToHashSet(StringComparer.Ordinal);
            var personalCandidates = await db.PosDescuentos
                .Where(d => candidateIds.Contains(d.Id) && !d.AplicaTodosAdmins && !sharedSet.Contains(d.Id))
                .OrderByDescending(d => d.Activo)
                .ThenByDescending(d => d.UpdatedAt)
                .ToListAsync(ct);
            editablePersonal = (preferredId is not null ? personalCandidates.FirstOrDefault(d => d.Id == preferredId) : null)
                ?? personalCandidates.FirstOrDefault();
        }

        string codigo;
        if (solicitud.PermiteCodigo)
        {
            if (string.IsNullOrWhiteSpace(solicitud.Codigo))
                throw new InvalidOperationException("Ingresa el código POS o desmarca la opción de código directo.");
            codigo = ReglasDescuentosPos.NormalizarCodigo(solicitud.Codigo);
        }
        else if (!string.IsNullOrWhiteSpace(solicitud.Codigo))
        {
            codigo = ReglasDescuentosPos.NormalizarCodigo(solicitud.Codigo);
        }
        else if (editablePersonal is not null)
        {
            codigo = editablePersonal.Codigo;
        }
        else
        {
            var cleanUser = new string(target.Username.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
            if (cleanUser.Length > 14) cleanUser = cleanUser[..14];
            if (cleanUser.Length < 2) cleanUser = "USR";
            var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            codigo = ReglasDescuentosPos.NormalizarCodigo($"USR_{cleanUser}_{suffix}");
        }

        var rawNombre = string.IsNullOrWhiteSpace(solicitud.Nombre)
            ? (esCortesia ? $"Cortesía {target.Username}" : $"Descuento {target.Username}")
            : solicitud.Nombre;
        var nombre = ReglasDescuentosPos.NormalizarNombre(rawNombre);

        var isNew = editablePersonal is null;
        var entity = editablePersonal ?? new PosDescuento
        {
            Id = Guid.NewGuid().ToString(),
            CreatedBy = actorUid,
            CreatedAt = now
        };
        if (isNew) db.PosDescuentos.Add(entity);

        var conflict = await db.PosDescuentos.AsNoTracking()
            .Where(d => d.Id != entity.Id && d.Codigo == codigo)
            .Where(d => targetBranch == null || d.SucursalId == null || d.SucursalId == targetBranch)
            .FirstOrDefaultAsync(ct);
        if (conflict is not null)
            throw new InvalidOperationException($"Ya existe un descuento con el código '{codigo}' en este alcance.");

        entity.SucursalId = targetBranch;
        entity.Codigo = codigo;
        entity.Nombre = nombre;
        entity.Porcentaje = porcentaje;
        entity.Activo = true;
        entity.AplicaTodosAdmins = false;
        entity.PermiteCodigo = solicitud.PermiteCodigo;
        entity.UpdatedAt = now;

        await db.SaveChangesAsync(ct);

        if (!existingLinks.Any(x => x.DescuentoId == entity.Id))
        {
            db.PosDescuentoUsuarios.Add(new PosDescuentoUsuario
            {
                DescuentoId = entity.Id,
                UsuarioUid = target.Uid,
                CreatedAt = now
            });
        }

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid,
            UsuarioNombre = username,
            Rol = role,
            SucursalId = targetBranch,
            Modulo = "Descuentos",
            Accion = "Configurar descuento POS de usuario",
            Entidad = "Usuario",
            EntidadId = target.Uid,
            Descripcion = $"{target.Username} · {porcentaje:0.##}%{(esCortesia ? " (Cortesía)" : "")} · {(solicitud.PermiteCodigo ? $"Código {codigo} habilitado" : "Solo por usuario")}",
            Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new
            {
                descuentoId = entity.Id,
                target.Uid,
                target.Username,
                porcentaje,
                esCortesia,
                permiteCodigo = solicitud.PermiteCodigo,
                codigo = solicitud.PermiteCodigo ? codigo : "",
                sucursalId = targetBranch
            }, JsonOptions),
            Ruta = "/usuarios",
            Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var activeCount = await (
            from link in db.PosDescuentoUsuarios.AsNoTracking()
            join d in db.PosDescuentos.AsNoTracking() on link.DescuentoId equals d.Id
            where link.UsuarioUid == target.Uid && d.Activo
            select d.Id
        ).CountAsync(ct);

        return new UsuarioDescuentoEstado(
            UsuarioUid: target.Uid,
            TieneDescuento: true,
            PermiteCodigo: entity.PermiteCodigo,
            DescuentoId: entity.Id,
            Codigo: entity.PermiteCodigo ? entity.Codigo : "",
            Nombre: entity.Nombre,
            Porcentaje: entity.Porcentaje,
            EsCortesia: esCortesia,
            SucursalId: entity.SucursalId,
            SucursalNombre: branchName,
            TotalAsignados: Math.Max(1, activeCount));
    }

    public async Task<bool> CambiarEstadoAsync(
        string id,
        bool activo,
        string? sucursalScope,
        bool esSuperadmin,
        string actorUid,
        string username,
        string role,
        string? ip,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var entity = await db.PosDescuentos.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (entity is null) return false;

        if (!esSuperadmin && (string.IsNullOrWhiteSpace(sucursalScope) || entity.SucursalId != sucursalScope.Trim()))
            throw new UnauthorizedAccessException("Solo un superadmin puede cambiar el estado de descuentos globales o de otra sucursal.");

        var prev = entity.Activo;
        entity.Activo = activo;
        entity.UpdatedAt = DateTime.UtcNow;

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid,
            UsuarioNombre = username,
            Rol = role,
            SucursalId = entity.SucursalId,
            Modulo = "Descuentos",
            Accion = activo ? "Activar descuento POS" : "Desactivar descuento POS",
            Entidad = "DescuentoPos",
            EntidadId = entity.Id,
            Descripcion = $"{entity.Codigo} · {entity.Nombre} ({(activo ? "Activo" : "Inactivo")})",
            Resultado = "Exitoso",
            DatosAnteriores = JsonSerializer.Serialize(new { activo = prev }, JsonOptions),
            DatosNuevos = JsonSerializer.Serialize(new { activo }, JsonOptions),
            Ruta = "/descuentos",
            Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<PosCatalogoDescuentos> ObtenerCatalogoPosAsync(string sucursalId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sucursalId))
            return new PosCatalogoDescuentos([], []);

        var discounts = await db.PosDescuentos.AsNoTracking()
            .Where(d => d.Activo && (d.SucursalId == null || d.SucursalId == sucursalId))
            .OrderByDescending(d => d.Porcentaje)
            .ThenBy(d => d.Codigo)
            .ToListAsync(ct);

        if (discounts.Count == 0)
            return new PosCatalogoDescuentos([], []);

        var discountIds = discounts.Select(d => d.Id).ToArray();
        var explicitRows = await (
            from link in db.PosDescuentoUsuarios.AsNoTracking()
            join user in db.Usuarios.AsNoTracking() on link.UsuarioUid equals user.Uid
            where discountIds.Contains(link.DescuentoId)
                && !user.Disabled
                && !user.MustChangePassword
                && (user.Role == "superadmin" || user.SucursalId == null || user.SucursalId == sucursalId)
            orderby user.Username
            select new { link.DescuentoId, user.Uid, user.Username, user.Role }
        ).ToListAsync(ct);

        var explicitByDiscount = explicitRows
            .GroupBy(x => x.DescuentoId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(u => new PosDescuentoUsuarioPos(u.Uid, u.Username, u.Role)).ToList(),
                StringComparer.Ordinal);

        List<PosDescuentoUsuarioPos> branchAdmins = [];
        if (discounts.Any(d => d.AplicaTodosAdmins))
        {
            branchAdmins = await db.Usuarios.AsNoTracking()
                .Where(u => !u.Disabled
                    && !u.MustChangePassword
                    && (u.Role == "superadmin" || (u.Role == "admin" && (u.SucursalId == null || u.SucursalId == sucursalId))))
                .OrderBy(u => u.Username)
                .Select(u => new PosDescuentoUsuarioPos(u.Uid, u.Username, u.Role))
                .ToListAsync(ct);
        }

        var allUsers = new Dictionary<string, PosDescuentoUsuarioPos>(StringComparer.Ordinal);
        var options = new List<PosDescuentoOpcionPos>(discounts.Count);

        foreach (var d in discounts)
        {
            var merged = new Dictionary<string, PosDescuentoUsuarioPos>(StringComparer.Ordinal);
            if (explicitByDiscount.TryGetValue(d.Id, out var assigned))
            {
                foreach (var u in assigned) merged[u.Uid] = u;
            }
            if (d.AplicaTodosAdmins)
            {
                foreach (var a in branchAdmins) merged[a.Uid] = a;
            }

            var orderedUsers = merged.Values
                .OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            foreach (var u in orderedUsers)
                allUsers[u.Uid] = u;

            options.Add(new PosDescuentoOpcionPos(
                d.Id,
                d.Codigo,
                d.Nombre,
                d.Porcentaje,
                ReglasDescuentosPos.EsCortesia(d.Porcentaje),
                d.AplicaTodosAdmins,
                orderedUsers));
        }

        var distinctUsers = allUsers.Values
            .OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new PosCatalogoDescuentos(options, distinctUsers);
    }

    public async Task<PosDescuentoAutorizado> AutorizarParaPosAsync(
        PosDescuentoAutorizacionSolicitud solicitud,
        string sucursalId,
        string aperturaId,
        string cashierUid,
        CancellationToken ct)
    {
        if (solicitud is null)
            throw new InvalidOperationException("Completa los datos para aplicar el descuento.");
        if (string.IsNullOrWhiteSpace(sucursalId) || string.IsNullOrWhiteSpace(aperturaId))
            throw new InvalidOperationException("Abre tu caja antes de aplicar un descuento.");

        var motivo = ReglasDescuentosPos.NormalizarMotivo(solicitud.Motivo);
        var mode = (solicitud.Modo ?? "").Trim().ToLowerInvariant();
        if (mode.Length == 0)
        {
            mode = !string.IsNullOrWhiteSpace(solicitud.Codigo) && string.IsNullOrWhiteSpace(solicitud.Usuario)
                ? "codigo"
                : "usuario";
        }

        if (mode == "codigo")
        {
            var now = DateTimeOffset.UtcNow;
            if (AuthFailures.TryGetValue(cashierUid, out var failed)
                && failed.Intentos >= PosAuthMaxAttempts
                && now - failed.Desde < TimeSpan.FromMinutes(15))
            {
                throw new UnauthorizedAccessException("Se alcanzó el límite de intentos de autorización. Contacta a administración.");
            }

            if (string.IsNullOrWhiteSpace(solicitud.Codigo))
                throw new InvalidOperationException("Ingresa el código de descuento.");

            string normalizedCode;
            try
            {
                normalizedCode = ReglasDescuentosPos.NormalizarCodigo(solicitud.Codigo);
            }
            catch (InvalidOperationException)
            {
                RememberCashierFailure(cashierUid, now);
                throw new UnauthorizedAccessException("El código de descuento no es válido o no está activo en esta sucursal.");
            }

            var codeCandidates = await db.PosDescuentos.AsNoTracking()
                .Where(d => d.Activo && d.PermiteCodigo && (d.SucursalId == null || d.SucursalId == sucursalId) && d.Codigo == normalizedCode)
                .ToListAsync(ct);

            var codeDiscount = codeCandidates.FirstOrDefault(d => d.SucursalId == sucursalId) ?? codeCandidates.FirstOrDefault();
            if (codeDiscount is null)
            {
                RememberCashierFailure(cashierUid, now);
                throw new UnauthorizedAccessException("El código de descuento no es válido o no está activo en esta sucursal.");
            }

            var cashier = await db.Usuarios.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Uid == cashierUid && !u.Disabled, ct)
                ?? throw new UnauthorizedAccessException("Tu sesión ya no está activa.");

            AuthFailures.TryRemove(cashierUid, out _);
            var codeIsCourtesy = ReglasDescuentosPos.EsCortesia(codeDiscount.Porcentaje);
            var codePayload = new TokenPayload(
                sucursalId,
                aperturaId,
                codeDiscount.Id,
                codeDiscount.Codigo,
                codeDiscount.Nombre,
                codeDiscount.Porcentaje,
                codeIsCourtesy,
                cashier.Uid,
                "",
                "",
                "codigo");

            var codeToken = _protector.Protect(JsonSerializer.Serialize(codePayload, JsonOptions), TokenLifetime);
            return new PosDescuentoAutorizado(
                codeDiscount.Id,
                codeDiscount.Codigo,
                codeDiscount.Nombre,
                codeDiscount.Porcentaje,
                codeIsCourtesy,
                cashier.Uid,
                "",
                "",
                codeToken);
        }

        var rawUser = (solicitud.Usuario ?? "").Trim();
        var rawPassword = solicitud.Password ?? "";
        if (rawUser.Length == 0 || rawPassword.Length == 0)
            throw new InvalidOperationException("Ingresa el usuario y la contraseña para aplicar el descuento.");

        var user = await ValidarCredencialesUsuarioAsync(rawUser, rawPassword, sucursalId, cashierUid, ct);

        var assignedIds = await db.PosDescuentoUsuarios.AsNoTracking()
            .Where(x => x.UsuarioUid == user.Uid)
            .Select(x => x.DescuentoId)
            .ToListAsync(ct);
        var assignedSet = assignedIds.ToHashSet(StringComparer.Ordinal);
        var isAdminRole = user.Role is "admin" or "superadmin";

        var branchDiscounts = await db.PosDescuentos.AsNoTracking()
            .Where(d => d.Activo && (d.SucursalId == null || d.SucursalId == sucursalId))
            .OrderByDescending(d => d.Porcentaje)
            .ThenBy(d => d.Codigo)
            .ToListAsync(ct);

        var eligible = branchDiscounts
            .Where(d => assignedSet.Contains(d.Id) || (d.AplicaTodosAdmins && isAdminRole))
            .ToList();

        if (eligible.Count == 0)
            throw new UnauthorizedAccessException($"El usuario '{user.Username}' no tiene descuentos asignados en esta sucursal.");

        PosDescuento? discount;
        if (!string.IsNullOrWhiteSpace(solicitud.DescuentoId))
        {
            var wantedId = solicitud.DescuentoId.Trim();
            discount = eligible.FirstOrDefault(d => d.Id == wantedId)
                ?? throw new UnauthorizedAccessException($"El usuario '{user.Username}' no está autorizado para aplicar ese descuento.");
        }
        else if (!string.IsNullOrWhiteSpace(solicitud.Codigo))
        {
            var wantedCode = ReglasDescuentosPos.NormalizarCodigo(solicitud.Codigo);
            discount = eligible.FirstOrDefault(d => d.SucursalId == sucursalId && d.Codigo == wantedCode)
                ?? eligible.FirstOrDefault(d => d.Codigo == wantedCode)
                ?? throw new UnauthorizedAccessException($"El usuario '{user.Username}' no está autorizado para aplicar el descuento {wantedCode}.");
        }
        else if (eligible.Count == 1)
        {
            discount = eligible[0];
        }
        else
        {
            var options = eligible
                .Select(d => new PosDescuentoSeleccionOpcion(
                    d.Id,
                    d.Codigo,
                    d.Nombre,
                    d.Porcentaje,
                    ReglasDescuentosPos.EsCortesia(d.Porcentaje)))
                .ToArray();
            return new PosDescuentoAutorizado(
                "",
                "",
                "",
                0m,
                false,
                user.Uid,
                user.Username,
                motivo,
                "",
                RequiereSeleccion: true,
                Opciones: options);
        }

        var esCortesia = ReglasDescuentosPos.EsCortesia(discount.Porcentaje);
        var payload = new TokenPayload(
            sucursalId,
            aperturaId,
            discount.Id,
            "",
            discount.Nombre,
            discount.Porcentaje,
            esCortesia,
            user.Uid,
            user.Username,
            "",
            "usuario");

        var token = _protector.Protect(JsonSerializer.Serialize(payload, JsonOptions), TokenLifetime);

        return new PosDescuentoAutorizado(
            discount.Id,
            "",
            discount.Nombre,
            discount.Porcentaje,
            esCortesia,
            user.Uid,
            user.Username,
            "",
            token);
    }

    public async Task<PosDescuentoVerificado> ValidarTokenEnCobroAsync(
        string token,
        string sucursalId,
        string aperturaId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || !_protector.TryUnprotect(token.Trim(), out var json))
            throw new InvalidOperationException("La autorización del descuento venció o no es válida. Vuelve a autorizarlo.");

        TokenPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<TokenPayload>(json, JsonOptions);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("La autorización del descuento no es válida. Vuelve a autorizarlo.");
        }

        if (payload is null
            || !string.Equals(payload.SucursalId, sucursalId, StringComparison.Ordinal)
            || !string.Equals(payload.AperturaId, aperturaId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("La autorización del descuento no corresponde a este turno o sucursal. Vuelve a autorizarlo.");
        }

        var discount = await db.PosDescuentos.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == payload.DescuentoId && d.Activo && (d.SucursalId == null || d.SucursalId == sucursalId), ct);
        if (discount is null)
            throw new InvalidOperationException("El descuento autorizado fue desactivado. Vuelve a seleccionar uno vigente.");

        if (discount.Porcentaje != payload.Porcentaje)
            throw new InvalidOperationException("El porcentaje del descuento cambió después de autorizarlo. Vuelve a autorizarlo.");

        var userActive = await db.Usuarios.AsNoTracking()
            .AnyAsync(u => u.Uid == payload.AutorizadoPorUid && !u.Disabled && !u.MustChangePassword, ct);
        if (!userActive)
            throw new InvalidOperationException("El usuario que autorizó el descuento ya no está activo.");

        var appliedByCode = string.Equals(payload.Modo, "codigo", StringComparison.OrdinalIgnoreCase);
        if (appliedByCode && !discount.PermiteCodigo)
            throw new InvalidOperationException("El uso por código directo fue deshabilitado para este descuento.");
        return new PosDescuentoVerificado(
            discount.Id,
            appliedByCode ? discount.Codigo : "",
            discount.Nombre,
            discount.Porcentaje,
            ReglasDescuentosPos.EsCortesia(discount.Porcentaje),
            payload.AutorizadoPorUid,
            appliedByCode ? "" : payload.AutorizadoPorNombre,
            "");
    }

    private async Task<UsuarioCuenta> ValidarCredencialesUsuarioAsync(
        string usernameInput,
        string password,
        string branch,
        string cashierUid,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (AuthFailures.TryGetValue(cashierUid, out var failed)
            && failed.Intentos >= PosAuthMaxAttempts
            && now - failed.Desde < TimeSpan.FromMinutes(15))
        {
            throw new UnauthorizedAccessException("Se alcanzó el límite de intentos de autorización. Contacta a administración.");
        }

        if (db.Database.CurrentTransaction is not null && db.Database.GetConnectionString() is { Length: > 0 } connStr)
        {
            var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connStr).Options;
            await using var cuentas = new ControlOperativoDbContext(options);
            return await ApplyAuthAsync(cuentas, usernameInput, password, branch, cashierUid, now, ct);
        }

        return await ApplyAuthAsync(db, usernameInput, password, branch, cashierUid, now, ct);
    }

    private static async Task<UsuarioCuenta> ApplyAuthAsync(
        ControlOperativoDbContext cuentas,
        string usernameInput,
        string password,
        string branch,
        string cashierUid,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var username = usernameInput.Trim().ToLowerInvariant();
        var user = await cuentas.Usuarios.FirstOrDefaultAsync(u => u.Username.ToLower() == username, ct);
        var verification = PasswordHashService.Verify(user ?? new UsuarioCuenta(), password, user?.PasswordHash ?? DummyHash);

        if (user is null)
        {
            RememberCashierFailure(cashierUid, now);
            throw new UnauthorizedAccessException("Usuario o contraseña inválidos para aplicar este descuento.");
        }

        var utcNow = DateTime.UtcNow;
        if ((user.LockedUntil is not null && user.LockedUntil > utcNow)
            || (user.PosAuthLockedUntil is not null && user.PosAuthLockedUntil > utcNow))
        {
            RememberCashierFailure(cashierUid, now);
            throw new UnauthorizedAccessException("Se alcanzó el límite de intentos de autorización. Contacta a administración.");
        }

        var branchAllowed = user.Role == "superadmin" || user.SucursalId is null || user.SucursalId == branch;
        var valid = verification.Valid && !user.Disabled && !user.MustChangePassword && branchAllowed;
        if (!valid)
        {
            user.PosAuthFailedAttempts++;
            if (user.PosAuthFailedAttempts >= PosAuthMaxAttempts)
            {
                user.PosAuthFailedAttempts = 0;
                user.PosAuthLockedUntil = utcNow.AddMinutes(15);
            }
            await cuentas.SaveChangesAsync(ct);
            RememberCashierFailure(cashierUid, now);
            throw new UnauthorizedAccessException(user.PosAuthLockedUntil is not null && user.PosAuthLockedUntil > utcNow
                ? "Se alcanzó el límite de intentos de autorización. Contacta a administración."
                : "Usuario o contraseña inválidos o sin acceso a esta sucursal.");
        }

        if (verification.NeedsRehash)
            user.PasswordHash = PasswordHashService.Hash(password);

        if (verification.NeedsRehash || user.PosAuthFailedAttempts != 0 || user.PosAuthLockedUntil is not null)
        {
            user.PosAuthFailedAttempts = 0;
            user.PosAuthLockedUntil = null;
            await cuentas.SaveChangesAsync(ct);
        }

        AuthFailures.TryRemove(cashierUid, out _);
        return user;
    }

    private static void RememberCashierFailure(string cashierUid, DateTimeOffset now)
        => AuthFailures.AddOrUpdate(
            cashierUid,
            (now, 1),
            (_, prev) => now - prev.Desde >= TimeSpan.FromMinutes(15) ? (now, 1) : (prev.Desde, prev.Intentos + 1));
}
