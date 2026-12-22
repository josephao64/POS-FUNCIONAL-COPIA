using ControlOperativo.Application.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ControlOperativo.Web.Models;

public sealed class ComprasGastosReporteViewModel
{
    private static DateOnly Hoy => ControlOperativo.Domain.Entities.FechaOperativa.Hoy;
    public DateOnly? Desde { get; set; } = new(Hoy.Year, Hoy.Month, 1);
    public DateOnly? Hasta { get; set; } = Hoy;
    public string? SucursalId { get; set; }
    public string TipoMovimiento { get; set; } = "todos";
    public string Buscar { get; set; } = "";
    public string FormaPago { get; set; } = "";
    [BindNever] public IReadOnlyList<SucursalResumen> Sucursales { get; set; } = [];
    [BindNever] public ReporteComprasGastos? Reporte { get; set; }
    [BindNever] public string? ErrorConsulta { get; set; }
    [BindNever] public bool EsSuperadmin { get; set; }
}
