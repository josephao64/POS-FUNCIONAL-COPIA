using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Web.Models;

public sealed class AbrirCajaViewModel
{
    public DateOnly Fecha { get; set; }=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
    public string SucursalNombre { get; set; }="";
    public decimal? FondoAnterior { get; set; }
    [Required] public string SucursalId { get; set; }="";
    public bool EsSuperadmin { get; set; }
    public bool RegresarAlPos { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; }=[];
    [Required] public string TurnoId { get; set; }="dia";
    [Required] public string CajaId { get; set; }="";
    [Range(typeof(decimal),"0","999999999999.99")] public decimal EfectivoInicial { get; set; }
    public string DenominacionesJson { get; set; }="[]";
    public bool ConfirmoArqueo { get; set; }
    public IReadOnlyList<DenominacionEfectivo> Denominaciones { get; set; }=[];
    public IReadOnlyList<CajaFisicaOpcion> Cajas { get; set; }=[];
    public IReadOnlyList<TurnoCajaOpcion> Turnos { get; set; }=[];
}
public sealed class ConfiguracionArqueoCajaViewModel
{
    public List<DenominacionEfectivo> Denominaciones { get; set; }=[];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; }=[];
    public IReadOnlyList<CajaFisicaOpcion> Cajas { get; set; }=[];
    public string SucursalId { get; set; }="";
    public string NombreCaja { get; set; }="";
    public string? Terminal { get; set; }
}
public sealed class CajaEstadoViewModel
{
    public EstadoCaja Estado { get; set; }=new(null,null,null,null,0,0,0);
    public string SucursalNombre { get; set; }="";
    public bool PuedeAbrir { get; set; }
    public bool EsAdmin { get; set; }
    public IReadOnlyList<AperturaCajaItem> AperturasAbiertas { get; set; }=[];
    public IReadOnlyList<MovimientoTurnoItem> Movimientos { get; set; }=[];
    public IReadOnlyList<GastoTipoOpcion> TiposGasto { get; set; }=[];
    public IReadOnlyList<BeneficiarioOpcion> Beneficiarios { get; set; }=[];
    public IReadOnlyList<(string Id,string Nombre)> Proveedores { get; set; }=[];
}
public sealed record CajaEstadoSucursalItem(string SucursalId,string SucursalNombre,IReadOnlyList<AperturaCajaItem> Aperturas);
public sealed class CajaEstadoSuperadminViewModel
{
    public IReadOnlyList<CajaEstadoSucursalItem> Sucursales { get; set; }=[];
}
public sealed class TurnosAbiertosViewModel
{
    public IReadOnlyList<AperturaCajaItem> Aperturas { get; set; }=[];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; }=[];
    public string SucursalId { get; set; }="";
    public bool EsSuperadmin { get; set; }
}
public sealed class AnularTurnoViewModel
{
    [Required,StringLength(300,MinimumLength=1)] public string Motivo { get; set; }="";
}
public sealed class CerrarCajaViewModel
{
    [Required] public string AperturaId { get; set; }="";
    [Range(typeof(decimal),"0","999999999999.99")] public decimal DejaEnCaja { get; set; }
    [Range(typeof(decimal),"0","999999999999.99")] public decimal TotalFel { get; set; }
    public bool ConfirmoCompras { get; set; }
    public bool ConfirmoGastos { get; set; }
    public EstadoCaja Estado { get; set; }=new(null,null,null,null,0,0,0);
    public string SucursalNombre { get; set; }="";
}
public sealed class CierresCajaViewModel
{
    public IReadOnlyList<CierreCajaItem> Cierres { get; set; }=[];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; }=[];
    public string SucursalId { get; set; }="";
    public bool EsSuperadmin { get; set; }
    public DateOnly Hoy { get; set; }
    public DateOnly? Desde { get; set; }
    public DateOnly? Hasta { get; set; }
    public string EstadoCuadre { get; set; } = "todos";
    public string Cajero { get; set; } = "";
    public IReadOnlyList<string> Cajeros { get; set; } = [];
    public IReadOnlyDictionary<string,string> LiquidacionPorCierre { get; set; } = new Dictionary<string,string>();
}
public sealed class CierreDetalleViewModel
{
    public CierreDetalle Detalle { get; set; }=null!;
    public bool EsAdmin { get; set; }
    public bool TienePos { get; set; } = true;
    public bool TienePedidosYa { get; set; } = true;
    public decimal SistemaEfectivo { get; set; }
    public decimal SistemaTarjeta { get; set; }
    public decimal SistemaPedidosYa { get; set; }
    public decimal DejaEnCaja { get; set; }
    public decimal TotalFel { get; set; }
    public LiquidacionCierreDetalle? Liquidaciones { get; set; }
    public ConciliacionVentasCierre? Conciliacion { get; set; }
}

public sealed class LiquidacionFacturaViewModel
{
    public string CuentaId { get; set; } = "";
    public decimal? Monto { get; set; }
}

public sealed class NuevaLiquidacionViewModel
{
    public Guid? OperacionId { get; set; }
    [Required] public string Tipo { get; set; } = "deposito";
    [Range(typeof(decimal), "0.01", "999999999999.99")] public decimal? Monto { get; set; }
    public DateTime FechaAt { get; set; } = DateTime.UtcNow.AddHours(-6);
    [StringLength(80)] public string? Banco { get; set; }
    [StringLength(80)] public string? Referencia { get; set; }
    [StringLength(120)] public string? Recibio { get; set; }
    [StringLength(180)] public string? Beneficiario { get; set; }
    [StringLength(60)] public string? TipoPago { get; set; }
    [StringLength(300)] public string? Descripcion { get; set; }
    public string FormaPago { get; set; } = "Efectivo";
    public string? ProveedorId { get; set; }
    [StringLength(500)] public string? Observacion { get; set; }
    public string? CuentaBancariaId { get; set; }
    public List<LiquidacionFacturaViewModel> Aplicaciones { get; set; } = [];
}

public sealed class AnularLiquidacionViewModel
{
    [Required, StringLength(300, MinimumLength = 1)] public string Motivo { get; set; } = "";
}

public sealed class LiquidacionesIndexViewModel
{
    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    public string SucursalId { get; set; } = "all";
    public bool EsSuperadmin { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<LiquidacionCierreResumen> Cierres { get; set; } = [];
}

public sealed class ReporteLiquidacionViewModel
{
    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    public string SucursalId { get; set; } = "all";
    public string Estado { get; set; } = "";
    public string Cajero { get; set; } = "";
    public bool EsSuperadmin { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public ReporteLiquidacion Reporte { get; set; } = null!;
}

public sealed class InstruccionLiquidacionViewModel
{
    public string? Id { get; set; }
    public string Tipo { get; set; } = "depositar";
    public string Destino { get; set; } = "";
    public decimal Monto { get; set; }
    public string Referencia { get; set; } = "";
    public string Factura { get; set; } = "";
    public string? CuentaBancariaId { get; set; }
    public string? ProveedorId { get; set; }
    public string? ProveedorCuentaId { get; set; }
    public string? CuentaPorPagarId { get; set; }
    public string Banco { get; set; } = "";
    public string Cuenta { get; set; } = "";
}

public sealed class GuardarInstruccionesLiquidacionViewModel
{
    public List<InstruccionLiquidacionViewModel> Instrucciones { get; set; } = [];
}

public sealed class NoRealizadaViewModel
{
    [Required, StringLength(300, MinimumLength = 1)] public string Motivo { get; set; } = "";
    public string CierreId { get; set; } = "";
}

public sealed class ConfirmarInstruccionViewModel
{
    [StringLength(80)] public string? Referencia { get; set; }
    [StringLength(300)] public string? Observacion { get; set; }
    [StringLength(200)] public string? ArchivoUrl { get; set; }
    public IFormFile? Comprobante { get; set; }
}
public sealed class RegistrarSistemaCierreViewModel
{
    [Range(typeof(decimal),"0","999999999999.99")] public decimal Efectivo { get; set; }
    [Range(typeof(decimal),"0","999999999999.99")] public decimal Tarjeta { get; set; }
    [Range(typeof(decimal),"0","999999999999.99")] public decimal PedidosYa { get; set; }
    [StringLength(1000)] public string? Comentario { get; set; }
}
public sealed class ResolverCorreccionViewModel
{
    [StringLength(500)] public string? Comentario { get; set; }
}
public sealed class CorregirCierreViewModel
{
    [Range(typeof(decimal),"0","999999999999.99")] public decimal DejaEnCaja { get; set; }
    [Range(typeof(decimal),"0","999999999999.99")] public decimal TotalFel { get; set; }
}
public sealed class RegistrarPagoTurnoViewModel
{
    [Required,StringLength(100)] public string Categoria { get; set; }="";
    [Required,StringLength(300)] public string Descripcion { get; set; }="";
    [Range(typeof(decimal),"0.01","999999999999.99")] public decimal Monto { get; set; }
    [StringLength(60)] public string? Referencia { get; set; }
}
public sealed class RegistrarGastoTurnoViewModel
{
    public string? EditId { get; set; }
    [Required] public string TipoId { get; set; }="";
    public string? BeneficiarioId { get; set; }
    /// <summary>Obligatorio salvo a crédito, donde el beneficiario es el proveedor.</summary>
    [StringLength(160)] public string? Beneficiario { get; set; }
    [Required] public string FormaPago { get; set; }="Efectivo";
    [StringLength(120)] public string? FormaPagoDetalle { get; set; }
    public string? ProveedorId { get; set; }
    [StringLength(200)] public string? ArchivoUrl { get; set; }
    [Range(typeof(decimal),"0.01","999999999999.99")] public decimal Monto { get; set; }
    [StringLength(300)] public string? Descripcion { get; set; }
    [StringLength(60)] public string? Referencia { get; set; }
    [StringLength(500)] public string? Observacion { get; set; }
}
public sealed class CompraTurnoLineaViewModel
{
    public string ProductoId { get; set; }="";
    public decimal Cantidad { get; set; }
    public decimal PrecioUnitario { get; set; }
}
public sealed class CompraTurnoViewModel
{
    public string? DraftId { get; set; }
    public string? EditId { get; set; }
    public string? ProveedorId { get; set; }
    [StringLength(180)] public string? ProveedorNombre { get; set; }
    [StringLength(60)] public string? Documento { get; set; }
    public DateOnly Fecha { get; set; }=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
    /// <summary>Se deriva de <see cref="FormaPago"/>: Crédito → "Crédito"; cualquier otro medio → "Contado".</summary>
    public string Tipo { get; set; }="Contado";
    public string FormaPago { get; set; }="Efectivo";
    [StringLength(120)] public string? FormaPagoDetalle { get; set; }
    [StringLength(200)] public string? ArchivoUrl { get; set; }
    [StringLength(500)] public string? Observaciones { get; set; }
    public List<CompraTurnoLineaViewModel> Items { get; set; }=[new()];
    public IReadOnlyList<ProductoCompraOpcion> Productos { get; set; }=[];
    public IReadOnlyList<(string Id,string Nombre)> Proveedores { get; set; }=[];
    public string AperturaId { get; set; }="";
    [StringLength(100)] public string? OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    public bool ConfirmarDuplicado { get; set; }
    public IReadOnlyList<CompraDuplicadoResumen> PosiblesDuplicados { get; set; } = [];
}
