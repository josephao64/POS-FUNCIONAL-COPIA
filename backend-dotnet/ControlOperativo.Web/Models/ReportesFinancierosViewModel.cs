using ControlOperativo.Application.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ControlOperativo.Web.Models;

public sealed class ReportesFinancierosViewModel
{
    private static DateOnly Hoy => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
    public string? SucursalId { get; set; }
    public DateOnly? Desde { get; set; } = new(Hoy.Year, Hoy.Month, 1);
    public DateOnly? Hasta { get; set; } = Hoy;
    [BindNever] public bool EsProveedores { get; set; }
    [BindNever] public IReadOnlyList<SucursalResumen> Sucursales { get; set; } = [];
    [BindNever] public IReadOnlyList<CuentaPorPagarReporte>? Cuentas { get; set; }
    [BindNever] public IReadOnlyList<ProveedorReporte>? Proveedores { get; set; }
    [BindNever] public string? ErrorConsulta { get; set; }
    public string Titulo => EsProveedores ? "Resumen de proveedores" : "Cuentas por pagar";
    public string Accion => EsProveedores ? "Proveedores" : "CuentasPorPagar";
}
