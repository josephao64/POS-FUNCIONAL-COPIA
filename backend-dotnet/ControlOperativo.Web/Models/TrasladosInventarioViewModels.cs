using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Models;

public sealed class TrasladosInventarioViewModel
{
    public string ActiveTab { get; set; } = "dashboard";
    public string SubTab { get; set; } = "existencias";
    public DashboardBodegaResumen? Dashboard { get; set; }
    public DashboardPreference? DashboardPreference { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<TrasladoHistorialFila> Historial { get; set; } = [];
    public IReadOnlyList<TrasladoHistorialExtendido> TrasladosExtendidos { get; set; } = [];
    public IReadOnlyList<TrasladoProductoOpcion> ProductosBodega { get; set; } = [];
    public IReadOnlyList<ExistenciaUbicacionDetalle> ExistenciasBodegaDetalle { get; set; } = [];
    public IReadOnlyList<MovimientoBodegaFila> MovimientosBodega { get; set; } = [];
    public IReadOnlyList<MovimientoBodegaDetalleFila> MovimientosDetalle { get; set; } = [];
    public IReadOnlyList<ProductoResumen> CatalogoProductos { get; set; } = [];
    public IReadOnlyList<ProductoBodegaFila> CatalogoBodega { get; set; } = [];
    public IReadOnlyList<UnidadBodegaFila> UnidadesBodega { get; set; } = [];
    public IReadOnlyList<CategoriaBodegaFila> CategoriasBodega { get; set; } = [];
    public IReadOnlyList<(string Id, string Nombre)> ProveedoresActivos { get; set; } = [];
    public IReadOnlyDictionary<string, IReadOnlyList<PresentacionEmpaqueFila>> PresentacionesPorProducto { get; set; } =
        new Dictionary<string, IReadOnlyList<PresentacionEmpaqueFila>>();
    public IReadOnlyList<AuditoriaBodegaFila> AuditoriaBodega { get; set; } = [];
    public IReadOnlyList<CuentaProveedorItem> CuentasPorPagarBodega { get; set; } = [];
    public IReadOnlyList<AlertaStockBodega> AlertasStockBodega { get; set; } = [];
    public IReadOnlyList<AlertaStockUbicacion> AlertasUbicacion { get; set; } = [];
    public IReadOnlyList<LoteBodegaFila> LotesBodega { get; set; } = [];
    public IReadOnlyList<CompraResumen> ComprasBodega { get; set; } = [];
    public IReadOnlyList<CompraBodegaResumen> ComprasBodegaDetalle { get; set; } = [];
    public IReadOnlyList<PedidoResumenFila> Pedidos { get; set; } = [];
    public EstadoCuentaCreditoInterno? EstadoCuenta { get; set; }
    public ReportesBodegaResumen? Reportes { get; set; }
    public IReadOnlyList<string> CategoriasActivas { get; set; } = [];
    public PedidoDetalle? PedidoParaTraslado { get; set; }
    public TrasladoCompletoDetalle? BorradorAEditar { get; set; }
    public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    public bool EsSuperadmin { get; set; }
    public bool EsEncargado { get; set; }
    public string Usuario { get; set; } = "";

    // Filtros
    public string? FiltroSucursal { get; set; }
    public string? FiltroEstado { get; set; }
    public string? FiltroTipo { get; set; }
    public string? FiltroCategoria { get; set; }
    public string? FiltroBuscar { get; set; }
    public string? FiltroFolio { get; set; }
    public string? FiltroProducto { get; set; }
    public DateOnly? FiltroDesde { get; set; }
    public DateOnly? FiltroHasta { get; set; }
    public bool IncluirPagadas { get; set; }
}

public sealed class AbastecimientoSucursalViewModel
{
    public string ActiveTab { get; set; } = "pedidos";
    public string SucursalId { get; set; } = "";
    public string SucursalNombre { get; set; } = "";
    public bool EsSuperadmin { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<SucursalOpcion> SucursalesDestino { get; set; } = [];
    public IReadOnlyList<PedidoResumenFila> Pedidos { get; set; } = [];
    public IReadOnlyList<TrasladoHistorialExtendido> TrasladosEntrantes { get; set; } = [];
    public IReadOnlyList<TrasladoHistorialExtendido> TrasladosSalientes { get; set; } = [];
    public EstadoCuentaCreditoInterno? EstadoCuenta { get; set; }
    public IReadOnlyList<ProductoResumen> CatalogoProductos { get; set; } = [];
    public IReadOnlyDictionary<string, IReadOnlyList<PresentacionEmpaqueFila>> PresentacionesDespacho { get; set; } =
        new Dictionary<string, IReadOnlyList<PresentacionEmpaqueFila>>();
    public IReadOnlyList<string> CategoriasActivas { get; set; } = [];
    public IReadOnlyList<AlertaStockUbicacion> AlertasStock { get; set; } = [];
    public PedidoDetalle? PedidoARepetir { get; set; }
    public PedidoDetalle? PedidoAEditar { get; set; }
    public string ProximoFolioPedido { get; set; } = "PED-0001";
    public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
}

// ============================================================================
// Formularios existentes (100% retrocompatibles con TrasladosInventarioChecks)
// ============================================================================
public sealed class RegistrarTrasladoForm
{
    [Required] public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    [Required] public string OrigenTipo { get; set; } = "Bodega";
    public string? OrigenSucursalId { get; set; }
    [Required] public string DestinoTipo { get; set; } = "Sucursal";
    public string? DestinoSucursalId { get; set; }
    [Required, StringLength(300, MinimumLength = 1)] public string Motivo { get; set; } = "";
    public List<TrasladoItemForm> Items { get; set; } = [];
}

public sealed class RegistrarEntradaBodegaForm
{
    [Required] public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    [Required, StringLength(300, MinimumLength = 1)] public string Motivo { get; set; } = "";
    public List<TrasladoItemForm> Items { get; set; } = [];
}

public sealed class ConfirmarRecepcionForm
{
    public List<TrasladoRecepcionItemForm> Items { get; set; } = [];
}

public sealed class TrasladoRecepcionItemForm
{
    [Required] public string ProductoId { get; set; } = "";
    [Range(typeof(decimal), "0", "99999999999.999")] public decimal CantidadRecibida { get; set; }
}

public sealed class TrasladoItemForm
{
    [Required] public string ProductoId { get; set; } = "";
    [Range(typeof(decimal), "0.001", "99999999999.999")] public decimal Cantidad { get; set; }
}

// ============================================================================
// Nuevos formularios de Bodega Central Integral
// ============================================================================
public sealed class GuardarTrasladoExtendidoForm
{
    [Required] public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    [Required] public string OrigenTipo { get; set; } = "Bodega";
    public string? OrigenSucursalId { get; set; }
    [Required] public string DestinoTipo { get; set; } = "Sucursal";
    public string? DestinoSucursalId { get; set; }
    [Required, StringLength(300, MinimumLength = 1)] public string Motivo { get; set; } = "";
    public bool GuardarComoBorrador { get; set; }
    public string? PedidoId { get; set; }
    public string? TrasladoIdEditar { get; set; }
    public List<TrasladoItemExtendidoForm> Items { get; set; } = [];
}

public sealed class TrasladoItemExtendidoForm
{
    [Required] public string ProductoId { get; set; } = "";
    [Range(typeof(decimal), "0.001", "99999999999.999")] public decimal Cantidad { get; set; }
    [Range(typeof(decimal), "0", "999999999999.9999")] public decimal? ValorUnitarioInterno { get; set; }
    public long? LoteId { get; set; }
    public long? PresentacionId { get; set; }
}

public sealed class RecepcionCompraForm
{
    [Required] public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    [StringLength(300)] public string? Observacion { get; set; }
    public List<RecepcionCompraLineaForm> Lineas { get; set; } = [];
}

public sealed class RecepcionCompraLineaForm
{
    public long CompraItemId { get; set; }
    [Range(typeof(decimal), "0", "99999999999.999")] public decimal CantidadRecibida { get; set; }
    [StringLength(80)] public string? CodigoLote { get; set; }
    public DateOnly? FechaVencimiento { get; set; }
    // Decisión 03: empaques recibidos y contenido real (total o por empaque) en líneas de contenido variable.
    [Range(typeof(decimal), "0", "99999999999")] public decimal? Empaques { get; set; }
    [StringLength(120)] public string? AsignacionDirecta { get; set; }
    [StringLength(4000)] public string? ContenidoReal { get; set; }
}

public sealed class MinimoUbicacionForm
{
    [Required] public string UbicacionId { get; set; } = "";
    [Required] public string ProductoId { get; set; } = "";
    [Range(typeof(decimal), "0", "99999999999.999")] public decimal StockMinimo { get; set; }
}

public sealed class AjusteBodegaForm
{
    public decimal? CostoEntrada { get; set; }
    public string? ContenidoReal { get; set; }
    [Required] public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    [Required] public string ProductoId { get; set; } = "";
    [Required] public string Sentido { get; set; } = "Entrada";
    [Range(typeof(decimal), "0.001", "99999999999.999")] public decimal Cantidad { get; set; }
    [Required, StringLength(300, MinimumLength = 1)] public string Motivo { get; set; } = "";
    [StringLength(80)] public string? CodigoLote { get; set; }
    public DateOnly? FechaVencimiento { get; set; }
    public long? LoteId { get; set; }
    public long? PresentacionId { get; set; }
    public string? SubtipoSalida { get; set; }
}

public sealed class CrearPedidoForm
{
    public string? SucursalId { get; set; }
    [StringLength(300)] public string? Observacion { get; set; }
    public List<PedidoItemForm> Items { get; set; } = [];
}

public sealed class PedidoItemForm
{
    [Required] public string ProductoId { get; set; } = "";
    [Range(typeof(decimal), "0.001", "99999999999.999")] public decimal Cantidad { get; set; }
    public long? PresentacionId { get; set; }
}

public sealed class ActualizarPedidoForm
{
    [Required] public string NuevoEstado { get; set; } = "";
    [StringLength(300)] public string? MotivoCierre { get; set; }
    public List<PedidoAprobacionItemForm> Aprobaciones { get; set; } = [];
}

public sealed class PedidoAprobacionItemForm
{
    public long? ItemId { get; set; }
    public bool EnEmpaque { get; set; }
    [Required] public string ProductoId { get; set; } = "";
    [Range(typeof(decimal), "0", "99999999999.999")] public decimal CantidadAprobada { get; set; }
}

public sealed class RecepcionParcialForm
{
    [Required] public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    [StringLength(300)] public string? Observacion { get; set; }
    public bool CerrarConDiferencia { get; set; }
    public IFormFile? Evidencia { get; set; }
    public List<RecepcionParcialItemForm> Items { get; set; } = [];
}

public sealed class RecepcionParcialItemForm
{
    [Required] public string ProductoId { get; set; } = "";
    [Range(typeof(decimal), "0", "99999999999.999")] public decimal CantidadAceptada { get; set; }
    [Range(typeof(decimal), "0", "99999999999.999")] public decimal CantidadFaltante { get; set; }
    [Range(typeof(decimal), "0", "99999999999.999")] public decimal CantidadDanada { get; set; }
    [Range(typeof(decimal), "0", "99999999999.999")] public decimal CantidadSobrante { get; set; }
    public long? OrigenDiferenciaId { get; set; }
    [StringLength(300)] public string? MotivoDiferencia { get; set; }
}

public sealed class AbonoCreditoForm
{
    [Required] public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    [Required] public string SucursalId { get; set; } = "";
    public DateOnly Fecha { get; set; } = ControlOperativo.Domain.Entities.FechaOperativa.Hoy;
    [Range(typeof(decimal), "0.01", "999999999999.99")] public decimal Monto { get; set; }
    [Required] public string MetodoPago { get; set; } = "Transferencia";
    [StringLength(120)] public string? Referencia { get; set; }
    [StringLength(300)] public string? Observacion { get; set; }
    public string? CargoIdEspecifico { get; set; }
    public IFormFile? Comprobante { get; set; }
}

public sealed class AjusteCreditoForm
{
    [Required] public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    [Required] public string CargoId { get; set; } = "";
    [Required] public string Tipo { get; set; } = "Devolucion";
    public decimal Monto { get; set; }
    [Required, StringLength(300, MinimumLength = 1)] public string Motivo { get; set; } = "";
}

public sealed class VencimientoSucursalForm
{
    [Required] public string SucursalId { get; set; } = "";
    [Range(0, 365)] public int? DiasVencimiento { get; set; }
}

public sealed class ProductoRapidoBodegaForm
{
    public string Nombre { get; set; } = "";
    public string Tipo { get; set; } = "Insumo";
    public string Unidad { get; set; } = "Unidad";
    public string Categoria { get; set; } = "";
    public string Codigo { get; set; } = "";
    public string CodigoBarras { get; set; } = "";
    public decimal PrecioVenta { get; set; }
    public decimal CostoUnitario { get; set; }
    public bool Vendible { get; set; }
}

public sealed class PresentacionEmpaqueForm
{
    public bool ContenidoVariable { get; set; }
    public long? Id { get; set; }
    public string Nombre { get; set; } = "";
    public string UnidadEmpaque { get; set; } = "";
    public decimal FactorConversion { get; set; } = 1m;
    public string? CodigoBarras { get; set; }
    public decimal? CostoReferencia { get; set; }
    public bool EsCompra { get; set; } = true;
    public bool EsDespacho { get; set; } = true;
    public bool EsPredeterminadaCompra { get; set; }
    public bool EsPredeterminadaDespacho { get; set; }
    public bool Activa { get; set; } = true;
}

public sealed class GuardarProductoBodegaForm
{
    public string Abastecimiento { get; set; } = "Inventario";
    public bool Fraccionable { get; set; } = true;
    public decimal FactorMaestro { get; set; } = 1m;
    public string? ProductoId { get; set; }
    public string Nombre { get; set; } = "";
    public string Tipo { get; set; } = "Insumo";
    public string CategoriaBodega { get; set; } = "";
    public string UnidadBase { get; set; } = "Unidad";
    public string? Codigo { get; set; }
    public string? CodigoBarras { get; set; }
    public decimal CostoUnitarioBodega { get; set; }
    public decimal StockMinimoBodega { get; set; }
    public string? ProveedorId { get; set; }
    public string? Observaciones { get; set; }
    public bool Activo { get; set; } = true;
    public List<PresentacionEmpaqueForm> Presentaciones { get; set; } = [];
}

public sealed class GuardarUnidadBodegaForm
{
    public string? Id { get; set; }
    [Required, StringLength(60, MinimumLength = 1)] public string Nombre { get; set; } = "";
    [StringLength(20)] public string? Abreviatura { get; set; }
    public bool PermiteDecimales { get; set; } = true;
    public bool Activa { get; set; } = true;
    public int Orden { get; set; } = 100;
}

public sealed class GuardarCategoriaBodegaForm
{
    public string? Id { get; set; }
    [Required, StringLength(80, MinimumLength = 1)] public string Nombre { get; set; } = "";
    public bool Activa { get; set; } = true;
    public int Orden { get; set; } = 100;
}

public sealed class SalidaJustificadaBodegaForm
{
    [Required] public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    [Required] public string ProductoId { get; set; } = "";
    [Required] public string SubtipoSalida { get; set; } = "Danado";
    [Range(typeof(decimal), "0.001", "99999999999.999")] public decimal Cantidad { get; set; }
    [Required, StringLength(300, MinimumLength = 1)] public string Motivo { get; set; } = "";
    public long? PresentacionId { get; set; }
    public long? LoteId { get; set; }
}
