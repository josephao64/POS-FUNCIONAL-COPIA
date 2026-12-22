namespace ControlOperativo.Domain.Entities;

public sealed class InventarioBodegaExistencia
{
    public string ProductoId { get; set; } = "";
    public decimal Cantidad { get; set; }
    /// <summary>Parte de la existencia sin costo conocido; el costo promedio aplica solo al resto.</summary>
    public decimal CantidadPendiente { get; set; }
    /// <summary>
    /// Decisión 12: parte física de la existencia adquirida por encargo (capas con costo específico).
    /// No participa en el promedio ordinario ni en la disponibilidad ordinaria.
    /// </summary>
    public decimal CantidadEncargo { get; set; }
    public decimal CostoPromedio { get; set; }
    public decimal UltimoCosto { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class InventarioTraslado
{
    public string Id { get; set; } = "";
    public string? EquipoDespachoId { get; set; }
    public string Folio { get; set; } = "";
    public string OperacionId { get; set; } = "";
    public string SolicitudHash { get; set; } = "";
    public string OrigenTipo { get; set; } = "";
    public string? OrigenSucursalId { get; set; }
    public string DestinoTipo { get; set; } = "";
    public string? DestinoSucursalId { get; set; }
    public string Estado { get; set; } = "EnTransito";
    public string Motivo { get; set; } = "";
    public string? PedidoId { get; set; }
    public string ActorDespachoUid { get; set; } = "";
    public string? ActorRecepcionUid { get; set; }
    public DateTime DespachadoAt { get; set; }
    public DateTime? RecibidoAt { get; set; }
    public string? CanceladoPor { get; set; }
    public DateTime? CanceladoAt { get; set; }
    public string MotivoCancelacion { get; set; } = "";
}

public sealed class InventarioTrasladoItem
{
    public long Id { get; set; }
    public string TrasladoId { get; set; } = "";
    public string ProductoId { get; set; } = "";
    public decimal Cantidad { get; set; }
    public decimal? CantidadRecibida { get; set; }
    public decimal CostoUnitario { get; set; }
    public decimal? ValorUnitarioInterno { get; set; }
    public string? LotesDespachados { get; set; }
    public long? LoteId { get; set; }
    public string LoteCodigo { get; set; } = "";
    public DateOnly? FechaVencimiento { get; set; }
    public decimal ExistenciaOrigenAnterior { get; set; }
    public decimal ExistenciaOrigenPosterior { get; set; }
    public decimal? ExistenciaDestinoAnterior { get; set; }
    public decimal? ExistenciaDestinoPosterior { get; set; }
    public string PresentacionNombre { get; set; } = "";
    public decimal? CantidadPresentacion { get; set; }
    public decimal? FactorConversion { get; set; }
}

public sealed class InventarioBodegaMovimiento
{
    public long Id { get; set; }
    public string ProductoId { get; set; } = "";
    public string Tipo { get; set; } = "";
    public decimal Cantidad { get; set; }
    public decimal ExistenciaAnterior { get; set; }
    public decimal ExistenciaPosterior { get; set; }
    public decimal CostoUnitario { get; set; }
    public string Referencia { get; set; } = "";
    public string Observacion { get; set; } = "";
    public string ActorUid { get; set; } = "";
    public string? TrasladoId { get; set; }
    public string? RecepcionId { get; set; }
    public string? OperacionId { get; set; }
    public string? SolicitudHash { get; set; }
    public DateTime CreatedAt { get; set; }
    public string PresentacionNombre { get; set; } = "";
    public decimal? CantidadPresentacion { get; set; }
    public decimal? FactorConversion { get; set; }
    public string SubtipoSalida { get; set; } = "";
    /// <summary>Parte de |Cantidad| sin costo conocido; el costo unitario valoriza solo el resto.</summary>
    public decimal CantidadSinCosto { get; set; }
}
