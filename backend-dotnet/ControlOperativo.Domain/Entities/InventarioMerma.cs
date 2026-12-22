namespace ControlOperativo.Domain.Entities;

public sealed class InventarioMerma
{
    public string Id { get; set; } = "";
    public string UbicacionId { get; set; } = "";
    public string UbicacionNombre { get; set; } = "";
    public string ProductoId { get; set; } = "";
    public string ProductoNombre { get; set; } = "";
    public decimal Cantidad { get; set; }
    public string Unidad { get; set; } = "";
    public string Motivo { get; set; } = "";
    public string? LoteId { get; set; }
    public string LoteCodigo { get; set; } = "";
    public decimal ExistenciaAnterior { get; set; }
    public decimal ExistenciaPosterior { get; set; }
    public string ActorUid { get; set; } = "";
    public string ActorNombre { get; set; } = "";
    public string SolicitudHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
