using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Models;

public sealed class DepositosIndexViewModel
{
    public string SucursalId { get; set; } = "all";
    [DataType(DataType.Date)] public DateOnly? Desde { get; set; }
    [DataType(DataType.Date)] public DateOnly? Hasta { get; set; }
    public bool EsSuperadmin { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<CuentaBancariaResumen> Cuentas { get; set; } = [];
    public IReadOnlyList<DepositoResumen> Depositos { get; set; } = [];
}

public sealed class DepositoFormViewModel
{
    public string SucursalId { get; set; } = "";
    [Range(typeof(decimal), "0.01", "999999999999.99")] public decimal Monto { get; set; }
    [StringLength(120)] public string? Referencia { get; set; }
    [Required, StringLength(500)] public string Observacion { get; set; } = "";
    public string? CuentaBancariaId { get; set; }
}
