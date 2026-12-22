namespace ControlOperativo.Domain.Entities;

public sealed class Receta
{
    public bool EsSubreceta { get; set; }
    public string Preparacion { get; set; }="";
    public string Id { get; set; }="";
    public string? ProductoId { get; set; }
    public string Codigo { get; set; }="";
    public string Nombre { get; set; }="";
    public decimal Rendimiento { get; set; }=1;
    public string ModoConsumo { get; set; }="produccion";
    public bool Activa { get; set; }
    public int Version { get; set; }=1;
    public string PendientesJson { get; set; }="[]";
    public DateTime UpdatedAt { get; set; }
}

public sealed class RecetaIngrediente
{
    public long Id { get; set; }
    public string RecetaId { get; set; }="";
    public string ProductoId { get; set; }="";
    public decimal Cantidad { get; set; }
    public bool EsOpcional { get; set; }
    public string DestinoCombo { get; set; } = "";
    public string ModalidadConsumo { get; set; } = RecetaReglas.ModalidadInsumo;
}

public sealed class OrdenProduccion
{
    public string Id { get; set; }="";
    public string SucursalId { get; set; }="";
    public string RecetaId { get; set; }="";
    public string ProductoId { get; set; }="";
    public decimal CantidadPlaneada { get; set; }
    public decimal? CantidadProducida { get; set; }
    public string Estado { get; set; }="Pendiente";
    public string RecetaSnapshot { get; set; }="{}";
    public string? CierreSnapshot { get; set; }
    public string Observacion { get; set; }="";
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletadaAt { get; set; }
    public string? OperacionId { get; set; }
    public decimal? CostoTotal { get; set; }
    public decimal? CostoUnitario { get; set; }
    public string ConsumoSnapshot { get; set; }="[]";
}

public sealed class InventarioSucursalLote
{
    public string Id { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string ProductoId { get; set; } = "";
    public string Codigo { get; set; } = "";
    public DateTime FechaIngreso { get; set; }
    public DateOnly? FechaVencimiento { get; set; }
    public decimal CantidadInicial { get; set; }
    public decimal Disponible { get; set; }
    public decimal CostoUnitario { get; set; }
    public string? CompraId { get; set; }
    public string? OrdenId { get; set; }
    public bool Anulado { get; set; }
}

public sealed class PosVenta
{
    public bool PagoDividido { get; set; }
    public string OrigenPedido { get; set; } = PedidoModalidad.Restaurante;
    public string Nota { get; set; }="";
    public string Id { get; set; }="";
    public string SucursalId { get; set; }="";
    public string AperturaId { get; set; }="";
    public string? CierreId { get; set; }
    public long Numero { get; set; }
    public string Estado { get; set; }="Completada";
    public decimal Subtotal { get; set; }
    public decimal Total { get; set; }
    public string FormaPago { get; set; }="Efectivo";
    public string TipoTarjeta { get; set; }="";
    public decimal Recibido { get; set; }
    public decimal Cambio { get; set; }
    public string Cliente { get; set; }="";
    public string Nit { get; set; }="";
    public string OperacionId { get; set; }="";
    public string CreatedBy { get; set; }="";
    public DateTime CreatedAt { get; set; }
    public string? AutorizadoPor { get; set; }
    public string AutorizacionMotivo { get; set; }="";
    public string? CuentaMesaId { get; set; }
    public string? MesaId { get; set; }
    public string MesaCodigo { get; set; }="";
    public string MesaNombre { get; set; }="";
    public string? ResponsableAtencionUid { get; set; }
    public string? DescuentoId { get; set; }
    public string DescuentoCodigo { get; set; }="";
    public string DescuentoNombre { get; set; }="";
    public decimal DescuentoPorcentaje { get; set; }
    public decimal DescuentoMonto { get; set; }
    public bool EsCortesia { get; set; }
    public string? DescuentoAutorizadoPor { get; set; }
    public string DescuentoAutorizadoNombre { get; set; }="";
    public string DescuentoMotivo { get; set; }="";
    public DateTime? AnuladaAt { get; set; }
    public string? AnuladaPor { get; set; }
    public string AnuladaPorNombre { get; set; }="";
    public string AnuladaMotivo { get; set; }="";
}

public sealed class PosVentaItem
{
    public string? ComplementoId { get; set; }
    public string? ComplementoNombre { get; set; }
    public string PreparacionSnapshot { get; set; }="";
    public string RecetaSnapshot { get; set; }="[]";
    public long Id { get; set; }
    public string VentaId { get; set; }="";
    public string ProductoId { get; set; }="";
    public string ProductoNombre { get; set; }="";
    public decimal Cantidad { get; set; }
    public decimal PrecioUnitario { get; set; }
    public decimal CostoUnitario { get; set; }
    public decimal Subtotal { get; set; }
    public string ConsumoSnapshot { get; set; }="[]";
    public string FaltantesSnapshot { get; set; }="[]";
    public string? AutorizadoPor { get; set; }
    public string AutorizacionMotivo { get; set; }="";
    public long? CuentaMesaItemId { get; set; }
    public string? DestinoAnulacion { get; set; }
    public string MotivoAnulacion { get; set; }="";
    public DateTime? AnuladoAt { get; set; }
    public string? AnuladoPor { get; set; }
}

public sealed class ProductoComplemento
{
    public string ProductoId { get; set; } = "";
    public string ComplementoId { get; set; } = "";
}

public sealed class PosIncidencia
{
    public string Id { get; set; }="";
    public string VentaId { get; set; }="";
    public string SucursalId { get; set; }="";
    public string CajeroUid { get; set; }="";
    public string Tipo { get; set; }="";
    public string Detalle { get; set; }="[]";
    public string Estado { get; set; }="Pendiente";
    public string? ResueltaPor { get; set; }
    public DateTime? ResueltaAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
