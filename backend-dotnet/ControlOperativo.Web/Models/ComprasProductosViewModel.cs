using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ControlOperativo.Web.Models;

public sealed class ComprasProductosViewModel
{
    private static DateOnly Hoy => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
    [Required(ErrorMessage = "Indica la fecha inicial.")]
    public DateOnly? Desde { get; set; } = new(Hoy.Year, Hoy.Month, 1);
    [Required(ErrorMessage = "Indica la fecha final.")]
    public DateOnly? Hasta { get; set; } = Hoy;
    public string? SucursalId { get; set; }
    public string? Proveedor { get; set; }
    public string? Tipo { get; set; }
    [BindNever] public IReadOnlyList<SucursalResumen> Sucursales { get; set; } = [];
    [BindNever] public ReporteComprasProductos? Reporte { get; set; }
    [BindNever] public string? ErrorConsulta { get; set; }
}
