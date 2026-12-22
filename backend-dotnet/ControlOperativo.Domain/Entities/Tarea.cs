namespace ControlOperativo.Domain.Entities;

public sealed class Tarea
{
    public string Id { get; set; } = "";
    public string Titulo { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public DateTime InicioAt { get; set; }
    public DateTime FinAt { get; set; }
    public string Prioridad { get; set; } = "Media";
    public string Estado { get; set; } = "Pendiente";
    public string Categoria { get; set; } = "";
    public string Frecuencia { get; set; } = "Nunca";
    public string AlertaJson { get; set; } = "{}";
    public string Visibilidad { get; set; } = "all";
    public string? SucursalId { get; set; }
    public string OwnerUid { get; set; } = "";
    public DateTime? CompletadoAt { get; set; }
    public string? OrigenLocal { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string Seguimiento { get; set; } = "fecha";
    public string? CompletadoPorJson { get; set; }
}
