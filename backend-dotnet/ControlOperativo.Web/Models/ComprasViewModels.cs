using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;
namespace ControlOperativo.Web.Models;

public sealed class CompraLineaFormViewModel
{
    [Required] public string ProductoId { get; set; } = "";
    public long? PresentacionId { get; set; }
    [Range(typeof(decimal),"0.001","999999999.999")] public decimal Cantidad { get; set; } = 1;
    [Range(typeof(decimal),"0","999999999999.99")] public decimal PrecioUnitario { get; set; }
    [StringLength(80)] public string? CodigoLote { get; set; }
    public DateOnly? FechaVencimiento { get; set; }
    // Decisión 03: contenido real total o por empaque (separado por ";") para presentaciones de contenido variable.
    [StringLength(4000)] public string? ContenidoReal { get; set; }
}
public sealed class NuevaCompraViewModel
{
    [Required] public string SucursalId { get; set; } = "";
    [Required] public string ProveedorId { get; set; } = "";
    [StringLength(120)] public string? EmpresaCompradora { get; set; }
    [StringLength(120)] public string? Documento { get; set; }
    public DateOnly Fecha { get; set; } = ControlOperativo.Domain.Entities.FechaOperativa.Hoy;
    [Required] public string Tipo { get; set; } = "Crédito";
    public DateOnly? VencimientoCreditoManual { get; set; }
    public bool RecepcionPendiente { get; set; }
    public string? FormaPago { get; set; }
    [StringLength(1000)] public string? Observaciones { get; set; }
    public IFormFile? Comprobante { get; set; }
    public List<CompraLineaFormViewModel> Items { get; set; } = [new()];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<(string Id,string Nombre,int DiasCredito)> Proveedores { get; set; } = [];
    public IReadOnlyList<ProductoCompraOpcion> Productos { get; set; } = [];
    public IReadOnlyDictionary<string, IReadOnlyList<PresentacionEmpaqueFila>> PresentacionesCompra { get; set; } =
        new Dictionary<string, IReadOnlyList<PresentacionEmpaqueFila>>();
    public bool EsSuperadmin { get; set; }
    public bool EsBodega { get; set; }
    [StringLength(100)] public string? OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    public bool ConfirmarDuplicado { get; set; }
    public IReadOnlyList<CompraDuplicadoResumen> PosiblesDuplicados { get; set; } = [];
}
public sealed class ComprasIndexViewModel
{
    public IReadOnlyList<MovimientoComprasGastosViewModel> Movimientos { get; set; } = [];
    public decimal TotalCompras { get; set; }
    public decimal TotalGastos { get; set; }
    public int ComprasCount { get; set; }
    public int GastosCount { get; set; }
    public int GastosIncompletos { get; set; }
    public string Buscar { get; set; } = "";
    public string TipoMovimiento { get; set; } = "todos";
    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public string SucursalId { get; set; } = "all";
    public bool EsSuperadmin { get; set; }
}

public sealed record MovimientoComprasGastosViewModel(DateOnly Fecha,string Sucursal,string Tipo,string Nombre,
    string Detalle,string Origen,decimal Monto,DateTime Creado,string ArchivoUrl="",
    string? CompraId=null,string Estado="Activa",DateTime? AnuladaAt=null,string AnuladaPor="",string AnuladaMotivo="",
    bool Editable=false,bool Anulable=false);
