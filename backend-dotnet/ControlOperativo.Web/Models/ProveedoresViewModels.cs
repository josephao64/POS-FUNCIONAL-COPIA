using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Models;

public sealed class ProveedorFormViewModel
{
    public string? Id { get; set; }
    [Required, StringLength(200)] public string Nombre { get; set; } = "";
    [StringLength(200)] public string? NombreComercial { get; set; } = "";
    [StringLength(30)] public string? Nit { get; set; } = "";
    [StringLength(40)] public string? Telefono { get; set; } = "";
    [StringLength(120)] public string? Contacto { get; set; } = "";
    [StringLength(300)] public string? Direccion { get; set; } = "";
    [StringLength(1000)] public string? Observaciones { get; set; } = "";
    [Range(0,365)] public int DiasCredito { get; set; }
    public bool Activo { get; set; } = true;
}

public sealed class ProveedorRapidoViewModel
{
    [Required, StringLength(200)] public string Nombre { get; set; } = "";
    public string? SucursalId { get; set; }
}

public sealed class ProveedoresIndexViewModel
{
    public IReadOnlyList<ProveedorResumen> Proveedores { get; set; } = [];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public string SucursalId { get; set; } = "all";
    public bool EsSuperadmin { get; set; }
    public string Consulta { get; set; } = "";
    public string Situacion { get; set; } = "";
    public bool IncluirInactivos { get; set; }
    public IReadOnlyList<ProveedorResumen> Visibles { get; set; } = [];
    public int TotalActivos { get; set; }
    public int ConSaldo { get; set; }
    public decimal SaldoTotal { get; set; }
    public decimal SaldoVencido { get; set; }
}

public sealed class ProveedorDetalleViewModel
{
    public ProveedorDetalle Data { get; set; } = null!;
    public string SucursalId { get; set; } = "all";
    public bool EsSuperadmin { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<CuentaBancariaResumen> CuentasBancarias { get; set; } = [];
}
