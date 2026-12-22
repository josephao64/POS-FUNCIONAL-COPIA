using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;
namespace ControlOperativo.Web.Models;

public sealed class GastosIndexViewModel
{
    public IReadOnlyList<GastoAdministrativoItem> Gastos { get; set; }=[];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; }=[];
    public string SucursalId { get; set; }="all";
    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    public string Buscar { get; set; } = "";
    public bool EsSuperadmin { get; set; }
}

public sealed class PagosAdministrativosIndexViewModel
{
    public IReadOnlyList<PagoAdministrativoItem> Pagos { get; set; } = [];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<CuentaBancariaResumen> CuentasBancarias { get; set; } = [];
    public IReadOnlyList<CuentaProveedorItem> Facturas { get; set; } = [];
    public string SucursalId { get; set; } = "all";
    public string FormSucursalId { get; set; } = "";
    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    public bool EsSuperadmin { get; set; }
}

public sealed class NuevoPagoAdministrativoViewModel
{
    public DateOnly Fecha { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
    [Required] public string SucursalId { get; set; } = "";
    [Required, StringLength(120)] public string Tipo { get; set; } = "";
    [Required, StringLength(160)] public string Beneficiario { get; set; } = "";
    [StringLength(1000)] public string? Descripcion { get; set; }
    [Range(typeof(decimal), "0.01", "999999999999.99")] public decimal Monto { get; set; }
    [Required] public string FormaPago { get; set; } = "Efectivo";
    [Required] public string PagadoPor { get; set; } = "Propietaria";
    [StringLength(160)] public string? Referencia { get; set; }
    [StringLength(1000)] public string? Observacion { get; set; }
    public string? CuentaPorPagarId { get; set; }
    public string? CuentaBancariaId { get; set; }
    public IFormFile? Comprobante { get; set; }
}
public sealed class NuevoGastoViewModel
{
    public DateOnly Fecha { get; set; }=DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)).DateTime);
    [Required] public string SucursalId { get; set; }="";
    [Required] public string TipoId { get; set; }="";
    [Required,StringLength(160)] public string Beneficiario { get; set; }="";
    [StringLength(1000)] public string? Descripcion { get; set; }
    [Range(typeof(decimal),"0.01","999999999999.99")] public decimal Monto { get; set; }
    [Required] public string FormaPago { get; set; }="Efectivo";
    [Required] public string PagadoPor { get; set; }="Sucursal";
    [StringLength(160)] public string? Referencia { get; set; }
    [StringLength(1000)] public string? Observacion { get; set; }
    public IFormFile? Comprobante { get; set; }
    public string? CuentaPorPagarId { get; set; }
    public string? CuentaBancariaId { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; }=[];
    public IReadOnlyList<GastoTipoOpcion> Tipos { get; set; }=[];
    public IReadOnlyList<BeneficiarioOpcion> Beneficiarios { get; set; }=[];
    public IReadOnlyList<CuentaBancariaOpcion> CuentasBancarias { get; set; }=[];
    public IReadOnlyList<DeudaProveedorOpcion> Deudas { get; set; }=[];
    public bool EsSuperadmin { get; set; }
}
