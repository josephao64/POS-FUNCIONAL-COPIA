namespace ControlOperativo.Domain.Entities;

public sealed class Compra
{
    public string Id { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string? AperturaId { get; set; }
    public string? CierreId { get; set; }
    public string? ProveedorId { get; set; }
    public string ProveedorNombre { get; set; } = "";
    public string Documento { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public string Tipo { get; set; } = "Crédito";
    public string? FormaPago { get; set; }
    public string FormaPagoDetalle { get; set; } = "";
    public string Observaciones { get; set; } = "";
    public decimal Total { get; set; }
    public string? PagoId { get; set; }
    public string? CuentaPorPagarId { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public string ArchivoUrl { get; set; } = "";
    public string Estado { get; set; } = "Activa";
    public DateTime? AnuladaAt { get; set; }
    public string? AnuladaPorUid { get; set; }
    public string AnuladaPorNombre { get; set; } = "";
    public string AnuladaMotivo { get; set; } = "";
    public string? OperacionId { get; set; }
}

public sealed class CompraItem
{
    public decimal? CostoBaseBodega { get; set; }
    public long Id { get; set; }
    public string CompraId { get; set; } = "";
    public string Producto { get; set; } = "";
    public decimal Cantidad { get; set; }
    public decimal PrecioUnitario { get; set; }
    public decimal Subtotal { get; set; }
    public string? ProductoId { get; set; }
    public bool InventarioAplicado { get; set; }
    public string PresentacionNombre { get; set; } = "";
    public decimal? CantidadPresentacion { get; set; }
    public decimal? FactorConversion { get; set; }
    // Decisión 03: empaque variable. Cantidad guarda el contenido real total y FactorConversion el contenido nominal de referencia.
    public bool ContenidoVariable { get; set; }
    public string ContenidoRealDetalle { get; set; } = "";
}
