using ControlOperativo.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class BitacoraRepository(ControlOperativoDbContext db) : IBitacoraRepository
{
    private static readonly string[] Resultados = ["Exitoso", "Fallido", "Rechazado", "Error"];
    private static readonly TimeZoneInfo Guatemala = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "Central America Standard Time" : "America/Guatemala");

    public async Task<BitacoraPagina> ListarAsync(BitacoraFiltro filtro, CancellationToken cancellationToken)
    {
        var query = db.Bitacora.AsNoTracking();
        if (filtro.Desde is { } desde)
            query = query.Where(x => x.FechaHora >= GuatemalaUtc(desde));
        if (filtro.Hasta is { } hasta)
            query = query.Where(x => x.FechaHora < GuatemalaUtc(hasta.AddDays(1)));
        if (filtro.SucursalId == "global") query = query.Where(x => x.SucursalId == null);
        else if (!string.IsNullOrWhiteSpace(filtro.SucursalId)) query = query.Where(x => x.SucursalId == filtro.SucursalId);
        if (!string.IsNullOrWhiteSpace(filtro.UsuarioUid)) query = query.Where(x => x.UsuarioUid == filtro.UsuarioUid);
        if (!string.IsNullOrWhiteSpace(filtro.Modulo)) query = query.Where(x => x.Modulo == filtro.Modulo);
        if (!string.IsNullOrWhiteSpace(filtro.Accion))
        {
            var accion = filtro.Accion.Trim();
            query = query.Where(x => x.Accion == accion || x.Accion.StartsWith(accion + " / ") ||
                x.Accion.EndsWith(" / " + accion) || x.Accion.Contains(" / " + accion + " / "));
        }
        if (!string.IsNullOrWhiteSpace(filtro.Resultado)) query = query.Where(x => x.Resultado == filtro.Resultado);
        if (!string.IsNullOrWhiteSpace(filtro.Texto)) query = query.Where(x => EF.Functions.ILike(x.Descripcion, $"%{EscapeLike(filtro.Texto.Trim())}%", "\\"));

        var total = await query.CountAsync(cancellationToken);
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)filtro.PorPagina));
        var pagina = Math.Clamp(filtro.Pagina, 1, pages);
        var rows = await query.OrderByDescending(x => x.FechaHora).ThenByDescending(x => x.Id)
            .Skip((pagina - 1) * filtro.PorPagina).Take(filtro.PorPagina)
            .GroupJoin(db.Sucursales.AsNoTracking(), e => e.SucursalId, s => s.Id,
                (e, sucursales) => new { Evento = e, Sucursal = sucursales.Select(s => s.Nombre).FirstOrDefault() })
            .Select(x => new BitacoraRegistro(x.Evento.Id, x.Evento.FechaHora, x.Evento.UsuarioUid,
                x.Evento.UsuarioNombre, x.Evento.Rol, x.Evento.SucursalId, x.Sucursal, x.Evento.Modulo,
                x.Evento.Accion, x.Evento.Entidad, x.Evento.EntidadId, x.Evento.Descripcion,
                x.Evento.Resultado, x.Evento.DatosAnteriores, x.Evento.DatosNuevos))
            .ToListAsync(cancellationToken);
        return new BitacoraPagina(rows, total, pagina, filtro.PorPagina, pages);
    }

    public async Task<BitacoraOpciones> ObtenerOpcionesAsync(CancellationToken cancellationToken)
    {
        var modulos = await db.Bitacora.AsNoTracking().Select(x => x.Modulo).Distinct().OrderBy(x => x).ToListAsync(cancellationToken);
        var acciones = await db.Bitacora.AsNoTracking().Select(x => x.Accion).Distinct().ToListAsync(cancellationToken);
        var usuariosActuales = await db.Usuarios.AsNoTracking().Select(x => new BitacoraUsuario(x.Uid, x.Username, x.Role)).ToListAsync(cancellationToken);
        var usuariosHistoricos = await db.Bitacora.AsNoTracking().Where(x => x.UsuarioUid != null)
            .Select(x => new BitacoraUsuario(x.UsuarioUid!, x.UsuarioNombre, x.Rol ?? ""))
            .Distinct().ToListAsync(cancellationToken);
        var usuarios = usuariosActuales.Concat(usuariosHistoricos).GroupBy(x => x.Uid)
            .Select(g => g.OrderByDescending(x => !string.IsNullOrWhiteSpace(x.Nombre)).First())
            .OrderBy(x => x.Nombre).ToList();
        var sucursales = await db.Sucursales.AsNoTracking().OrderBy(x => x.Nombre)
            .Select(x => new SucursalOpcion(x.Id, x.Nombre)).ToListAsync(cancellationToken);
        return new BitacoraOpciones(modulos, acciones.SelectMany(x => x.Split(" / ", StringSplitOptions.RemoveEmptyEntries))
            .Distinct().OrderBy(x => x).ToList(), usuarios, sucursales, Resultados);
    }

    private static DateTime GuatemalaUtc(DateOnly date)
    {
        var localMidnight = DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(localMidnight, Guatemala);
    }

    private static string EscapeLike(string value) => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
