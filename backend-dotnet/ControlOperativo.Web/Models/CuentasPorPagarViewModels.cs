using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;
namespace ControlOperativo.Web.Models;

public sealed class NuevaCuentaProveedorViewModel
{
    [Required] public string ProveedorId { get; set; } = "";
    [Required] public string SucursalId { get; set; } = "";
    [Required] public string Tipo { get; set; } = "credito_proveedor";
    [StringLength(120)] public string? Referencia { get; set; }
    [Required] public DateOnly Fecha { get; set; } = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)).DateTime);
    public DateOnly? Vencimiento { get; set; }
    [Range(typeof(decimal),"0.01","999999999999.99")] public decimal Total { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<(string Id,string Nombre,int DiasCredito)> Proveedores { get; set; } = [];
    public bool EsSuperadmin { get; set; }
}
public sealed class CuentasPorPagarIndexViewModel
{
    public IReadOnlyList<CuentaProveedorItem> Cuentas { get; set; } = [];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public string SucursalId { get; set; } = "all";
    public bool IncluirPagadas { get; set; }
    public bool EsSuperadmin { get; set; }
}
