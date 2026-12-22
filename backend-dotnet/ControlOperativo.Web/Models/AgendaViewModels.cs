using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Web.Models;

public sealed class AgendaViewModel
{
    public DateOnly Fecha { get; set; }
    public string UsuarioUid { get; set; } = "";
    public string Vista { get; set; } = "mes";
    public string SucursalId { get; set; } = "all";
    public bool EsSuperadmin { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<AgendaItem> Eventos { get; set; } = [];
    public IReadOnlyList<AgendaDayViewModel> Dias { get; set; } = [];
    public IReadOnlyList<AgendaItem> SeguimientosPendientes { get; set; } = [];
    public IReadOnlyList<AgendaItem> SeguimientosCompletados { get; set; } = [];
}

public sealed record AgendaDayViewModel(DateOnly Fecha, bool DelMes, IReadOnlyList<AgendaItem> Eventos);

public sealed class TareaFormViewModel
{
    public string? Id { get; set; }
    [Required, StringLength(200)] public string Titulo { get; set; } = "";
    [StringLength(2000)] public string? Descripcion { get; set; }
    [Required] public DateOnly? Fecha { get; set; }
    public TimeOnly? HoraInicio { get; set; }
    public TimeOnly? HoraFin { get; set; }
    public string Prioridad { get; set; } = "Media";
    public string Estado { get; set; } = "Pendiente";
    [StringLength(80)] public string? Categoria { get; set; }
    public string Frecuencia { get; set; } = "Nunca";
    public bool AlertaActiva { get; set; }
    public string AlertaMomento { get; set; } = "Al momento";
    public string AlertaCanal { get; set; } = "Pestaña emergente";
    public string Visibilidad { get; set; } = "all";
    public string? SucursalId { get; set; }
    public string Seguimiento { get; set; } = "fecha";
    public string Vista { get; set; } = "mes";
    public bool EsSuperadmin { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
}

public sealed class ImportarTareasAgendaViewModel
{
    public IReadOnlyList<ImportarTareaAgendaItem>? Tareas { get; set; }
}

public sealed class ImportarTareaAgendaItem
{
    public string? Titulo { get; set; }
    public string? Descripcion { get; set; }
    public DateTime InicioAt { get; set; }
    public DateTime FinAt { get; set; }
    public string? Prioridad { get; set; }
    public string? Estado { get; set; }
    public string? Categoria { get; set; }
    public string? Frecuencia { get; set; }
    public System.Text.Json.JsonElement Alerta { get; set; }
    public string? Visibilidad { get; set; }
    public string? SucursalId { get; set; }
    public string? Seguimiento { get; set; }
    public string? OrigenLocal { get; set; }
}
