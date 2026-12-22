using System.Security.Cryptography;
using System.Text;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

/// <summary>
/// Equipos autorizados para despachar y recibir mercadería de Bodega Central. El equipo se registra por
/// ubicación y uso, y se autoriza con un código de un solo uso (15 minutos). En la base solo se guardan
/// hashes SHA-256 del código y de la llave; la llave queda en el navegador del equipo.
/// </summary>
public sealed partial class BodegaCentralRepository
{
    private const string AlfabetoCodigo = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private static readonly TimeSpan VigenciaCodigo = TimeSpan.FromMinutes(15);

    private static string Hash(string valor) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(valor))).ToLowerInvariant();

    private static string NuevoCodigo() =>
        string.Concat(Enumerable.Range(0, 8).Select(_ => AlfabetoCodigo[RandomNumberGenerator.GetInt32(AlfabetoCodigo.Length)]));

    private static string NormalizarCodigo(string? codigo) =>
        new string((codigo ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    private static void ExigirAdministrador(ActorInventario actor)
    {
        if (actor.Rol != "superadmin")
            throw new UnauthorizedAccessException("Solo el administrador gestiona los equipos autorizados.");
    }

    public async Task<IReadOnlyList<EquipoAutorizadoFila>> ListarEquiposAsync(ActorInventario actor, CancellationToken ct)
    {
        ExigirAdministrador(actor);
        return await db.Database.SqlQueryRaw<EquipoAutorizadoFila>("""
            SELECT id AS "Id", nombre AS "Nombre", ubicacion_id AS "UbicacionId", uso AS "Uso",
                   (llave_hash IS NOT NULL) AS "Autorizado", activo AS "Activo",
                   CASE WHEN codigo_hash IS NOT NULL AND codigo_expira > now() THEN codigo_expira END AS "CodigoExpira",
                   ultimo_uso AS "UltimoUso", creado AS "Creado"
            FROM bodega_equipos_autorizados ORDER BY activo DESC, nombre
            """).ToListAsync(ct);
    }

    public async Task<EquipoCodigo> RegistrarEquipoAsync(string nombre, string ubicacionId, string uso, ActorInventario actor, CancellationToken ct)
    {
        ExigirAdministrador(actor);
        nombre = (nombre ?? "").Trim();
        if (nombre.Length is 0 or > 80) throw new InvalidOperationException("Indica un nombre de equipo de hasta 80 caracteres.");
        if (uso is not ("Despacho" or "Recepcion" or "Ambos")) throw new InvalidOperationException("Selecciona un uso válido.");
        if (!UbicacionInventario.EsBodega(ubicacionId)) await ValidarSucursalActivaAsync(ubicacionId, ct);
        var id = Guid.NewGuid().ToString("N");
        var codigo = NuevoCodigo();
        var expira = DateTime.UtcNow.Add(VigenciaCodigo);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO bodega_equipos_autorizados(id,nombre,ubicacion_id,uso,codigo_hash,codigo_expira,creado_por)
            VALUES ({id},{nombre},{ubicacionId},{uso},{Hash(codigo)},{expira},{actor.Uid})
            """, ct);
        AddAudit("Registrar equipo autorizado", "EquipoAutorizado", id, actor, $"{nombre} · {uso} · {ubicacionId}",
            new { id, nombre, ubicacionId, uso }, "/inventario/equipos");
        await db.SaveChangesAsync(ct);
        return new EquipoCodigo(id, codigo, expira);
    }

    public async Task<EquipoCodigo> GenerarCodigoEquipoAsync(string id, ActorInventario actor, CancellationToken ct)
    {
        ExigirAdministrador(actor);
        var codigo = NuevoCodigo();
        var expira = DateTime.UtcNow.Add(VigenciaCodigo);
        // Un código nuevo reemplaza la llave anterior: el equipo debe autorizarse de nuevo.
        var filas = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE bodega_equipos_autorizados SET codigo_hash={Hash(codigo)}, codigo_expira={expira}, llave_hash=NULL, autorizado=NULL
            WHERE id={id} AND activo
            """, ct);
        if (filas == 0) throw new InvalidOperationException("El equipo no existe o está desactivado.");
        AddAudit("Generar código de equipo", "EquipoAutorizado", id, actor, "Código de autorización generado", new { id }, "/inventario/equipos");
        await db.SaveChangesAsync(ct);
        return new EquipoCodigo(id, codigo, expira);
    }

    public async Task DesactivarEquipoAsync(string id, ActorInventario actor, CancellationToken ct)
    {
        ExigirAdministrador(actor);
        var filas = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE bodega_equipos_autorizados SET activo=false, llave_hash=NULL, codigo_hash=NULL, codigo_expira=NULL
            WHERE id={id} AND activo
            """, ct);
        if (filas == 0) throw new InvalidOperationException("El equipo no existe o ya está desactivado.");
        AddAudit("Desactivar equipo autorizado", "EquipoAutorizado", id, actor, "Equipo desactivado", new { id }, "/inventario/equipos");
        await db.SaveChangesAsync(ct);
    }

    public async Task HabilitarEquipoAsync(string id, ActorInventario actor, CancellationToken ct)
    {
        ExigirAdministrador(actor);
        // Al habilitar de nuevo, el equipo debe autorizarse con un código nuevo.
        var filas = await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE bodega_equipos_autorizados SET activo=true WHERE id={id} AND NOT activo", ct);
        if (filas == 0) throw new InvalidOperationException("El equipo no existe o ya está habilitado.");
        AddAudit("Habilitar equipo autorizado", "EquipoAutorizado", id, actor, "Equipo habilitado", new { id }, "/inventario/equipos");
        await db.SaveChangesAsync(ct);
    }

    public async Task<string> AutorizarEquipoAsync(string codigo, ActorInventario actor, CancellationToken ct)
    {
        var limpio = NormalizarCodigo(codigo);
        if (limpio.Length != 8) throw new InvalidOperationException("El código de autorización no es válido.");
        var llave = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var id = await db.Database.SqlQuery<string>($"""
            UPDATE bodega_equipos_autorizados SET llave_hash={Hash(llave)}, codigo_hash=NULL, codigo_expira=NULL, autorizado=now()
            WHERE codigo_hash={Hash(limpio)} AND codigo_expira > now() AND activo
            RETURNING id AS "Value"
            """).ToListAsync(ct);
        if (id.Count == 0) throw new InvalidOperationException("El código no existe, ya se usó o venció. Solicita uno nuevo al administrador.");
        AddAudit("Autorizar equipo", "EquipoAutorizado", id[0], actor, "Equipo autorizado en este navegador", new { id = id[0] }, "/inventario/equipos");
        await db.SaveChangesAsync(ct);
        return llave;
    }

    public async Task<EquipoAutorizadoFila?> ObtenerEquipoAsync(string? llave, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(llave)) return null;
        return (await db.Database.SqlQuery<EquipoAutorizadoFila>($"""
            SELECT id AS "Id", nombre AS "Nombre", ubicacion_id AS "UbicacionId", uso AS "Uso", true AS "Autorizado",
                   activo AS "Activo", NULL::timestamptz AS "CodigoExpira", ultimo_uso AS "UltimoUso", creado AS "Creado"
            FROM bodega_equipos_autorizados WHERE llave_hash={Hash(llave)} AND activo
            """).ToListAsync(ct)).FirstOrDefault();
    }

    /// <summary>
    /// Valida en backend que la operación se haga desde un equipo autorizado de la ubicación y para el uso indicado
    /// (Despacho o Recepcion). La exigencia es una configuración administrativa por ubicación, independiente de los
    /// equipos activos: deshabilitar equipos no la desactiva. Sin configuración, la ubicación opera como antes.
    /// Devuelve el equipo usado (si hay uno válido) para dejarlo registrado en la operación.
    /// </summary>
    internal async Task<string?> ValidarEquipoAsync(ActorInventario actor, string ubicacionId, string uso, CancellationToken ct)
    {
        var equipo = await ObtenerEquipoAsync(actor.EquipoLlave, ct);
        var valido = equipo is not null && equipo.UbicacionId == ubicacionId && (equipo.Uso == uso || equipo.Uso == "Ambos");
        if (!valido)
        {
            var exige = await ExigeEquipoAsync(ubicacionId, ct);
            if (!exige) return null;
            var lugar = UbicacionInventario.EsBodega(ubicacionId) ? UbicacionInventario.BodegaCentralNombre : "la sucursal";
            throw new InvalidOperationException(uso == "Despacho"
                ? $"Este equipo no está autorizado para despachar desde {lugar}."
                : $"Este equipo no está autorizado para recibir en {lugar}.");
        }
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE bodega_equipos_autorizados SET ultimo_uso=now() WHERE id={equipo!.Id}", ct);
        return equipo.Id;
    }

    private async Task<bool> ExigeEquipoAsync(string ubicacionId, CancellationToken ct) =>
        await db.Database.SqlQuery<bool>($"SELECT EXISTS(SELECT 1 FROM bodega_equipos_exigencia WHERE ubicacion_id={ubicacionId} AND exigir) AS \"Value\"").SingleAsync(ct);

    public async Task<IReadOnlyDictionary<string, bool>> ExigenciasEquipoAsync(ActorInventario actor, CancellationToken ct)
    {
        ExigirAdministrador(actor);
        return (await db.Database.SqlQueryRaw<ExigenciaFila>("SELECT ubicacion_id AS \"UbicacionId\", exigir AS \"Exigir\" FROM bodega_equipos_exigencia")
            .ToListAsync(ct)).ToDictionary(x => x.UbicacionId, x => x.Exigir, StringComparer.Ordinal);
    }

    /// <summary>Activa o desactiva por ubicación la exigencia de equipo autorizado (solo superadmin, auditado).</summary>
    public async Task ConfigurarExigenciaEquipoAsync(string ubicacionId, bool exigir, ActorInventario actor, CancellationToken ct)
    {
        ExigirAdministrador(actor);
        if (!UbicacionInventario.EsBodega(ubicacionId)) await ValidarSucursalActivaAsync(ubicacionId, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO bodega_equipos_exigencia(ubicacion_id, exigir, actualizado_por, actualizado) VALUES ({ubicacionId}, {exigir}, {actor.Uid}, now())
            ON CONFLICT (ubicacion_id) DO UPDATE SET exigir=EXCLUDED.exigir, actualizado_por=EXCLUDED.actualizado_por, actualizado=now()
            """, ct);
        AddAudit(exigir ? "Activar exigencia de equipo autorizado" : "Desactivar exigencia de equipo autorizado", "EquipoAutorizado", ubicacionId, actor,
            exigir ? "La ubicación exige equipo autorizado" : "La ubicación ya no exige equipo autorizado", new { ubicacionId, exigir }, "/inventario/equipos");
        await db.SaveChangesAsync(ct);
    }

    private sealed record ExigenciaFila(string UbicacionId, bool Exigir);

    private static string UbicacionDe(string tipo, string? sucursalId) =>
        tipo == "Bodega" ? UbicacionInventario.BodegaCentralId : sucursalId ?? "";
}
