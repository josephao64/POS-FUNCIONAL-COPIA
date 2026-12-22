using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Application.Abstractions;

public sealed record TareaDatos(string Titulo, string Descripcion, DateTime InicioAt, DateTime FinAt, string Prioridad,
    string Estado, string Categoria, string Frecuencia, string AlertaJson, string Visibilidad, string? SucursalId,
    string Seguimiento, string? OrigenLocal = null);

public sealed record AgendaItem(string Tipo, string Id, DateTime InicioAt, DateTime? FinAt, string Titulo,
    string Descripcion, string Estado, string? Sucursal, string? Enlace, string? Prioridad = null, string? Visibilidad = null,
    string? Seguimiento = null, DateTime? CompletadoAt = null, string? CompletadoPor = null, string? AlertaJson = null);

public sealed record AgendaDatos(IReadOnlyList<AgendaItem> Eventos, IReadOnlyList<AgendaItem> SeguimientosPendientes,
    IReadOnlyList<AgendaItem> SeguimientosCompletados);

public interface IAgendaRepository
{
    Task<AgendaDatos> ListarAsync(string sucursalId, string usuarioUid, DateTime desdeUtc, DateTime hastaUtc, CancellationToken ct);
    Task<Tarea?> ObtenerTareaAsync(string id, string usuarioUid, CancellationToken ct);
    Task<Tarea> CrearAsync(TareaDatos datos, string sucursalActiva, string usuarioUid, string usuarioNombre, CancellationToken ct);
    Task<bool> ActualizarAsync(string id, TareaDatos datos, string usuarioUid, string usuarioNombre, CancellationToken ct);
    Task<Tarea?> CambiarEstadoAsync(string id, bool completar, string usuarioUid, string usuarioNombre, CancellationToken ct);
    Task<int> ImportarAsync(IReadOnlyList<TareaDatos> tareas, string usuarioUid, CancellationToken ct);
}

public sealed class GestionarAgenda(IAgendaRepository repository)
{
    public Task<AgendaDatos> ListarAsync(string sucursal, string usuarioUid, DateTime desdeUtc, DateTime hastaUtc, CancellationToken ct) => repository.ListarAsync(sucursal, usuarioUid, desdeUtc, hastaUtc, ct);
    public Task<Tarea?> ObtenerTareaAsync(string id, string uid, CancellationToken ct) => repository.ObtenerTareaAsync(id, uid, ct);
    public Task<Tarea> CrearAsync(TareaDatos datos, string sucursal, string uid, string nombre, CancellationToken ct) => repository.CrearAsync(datos, sucursal, uid, nombre, ct);
    public Task<bool> ActualizarAsync(string id, TareaDatos datos, string uid, string nombre, CancellationToken ct) => repository.ActualizarAsync(id, datos, uid, nombre, ct);
    public Task<Tarea?> CambiarEstadoAsync(string id, bool completar, string uid, string nombre, CancellationToken ct) => repository.CambiarEstadoAsync(id, completar, uid, nombre, ct);
    public Task<int> ImportarAsync(IReadOnlyList<TareaDatos> tareas, string uid, CancellationToken ct) => repository.ImportarAsync(tareas, uid, ct);
}
