namespace ControlOperativo.Application.Abstractions;

public sealed record BitacoraFiltro(DateOnly? Desde, DateOnly? Hasta, string? SucursalId,
    string? UsuarioUid, string? Modulo, string? Accion, string? Resultado, string? Texto, int Pagina, int PorPagina);
public sealed record BitacoraRegistro(long Id, DateTime FechaHora, string? UsuarioUid, string UsuarioNombre,
    string? Rol, string? SucursalId, string? SucursalNombre, string Modulo, string Accion, string Entidad,
    string? EntidadId, string Descripcion, string Resultado, string? DatosAnteriores, string? DatosNuevos);
public sealed record BitacoraUsuario(string Uid, string Nombre, string Rol);
public sealed record BitacoraOpciones(IReadOnlyList<string> Modulos, IReadOnlyList<string> Acciones,
    IReadOnlyList<BitacoraUsuario> Usuarios, IReadOnlyList<SucursalOpcion> Sucursales, IReadOnlyList<string> Resultados);
public sealed record BitacoraPagina(IReadOnlyList<BitacoraRegistro> Items, int Total, int Pagina, int PorPagina, int Paginas);

public interface IBitacoraRepository
{
    Task<BitacoraPagina> ListarAsync(BitacoraFiltro filtro, CancellationToken cancellationToken);
    Task<BitacoraOpciones> ObtenerOpcionesAsync(CancellationToken cancellationToken);
}

public sealed class ConsultarBitacora(IBitacoraRepository bitacora)
{
    public Task<BitacoraPagina> ListarAsync(BitacoraFiltro filtro, CancellationToken cancellationToken) =>
        bitacora.ListarAsync(filtro, cancellationToken);
    public Task<BitacoraOpciones> ObtenerOpcionesAsync(CancellationToken cancellationToken) =>
        bitacora.ObtenerOpcionesAsync(cancellationToken);
}
