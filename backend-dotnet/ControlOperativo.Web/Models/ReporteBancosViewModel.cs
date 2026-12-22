using ControlOperativo.Application.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ControlOperativo.Web.Models;

public sealed class ReporteBancosViewModel
{
    private static DateOnly Hoy => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
    public DateOnly? Desde { get; set; } = new(Hoy.Year, Hoy.Month, 1);
    public DateOnly? Hasta { get; set; } = Hoy;
    public string? SucursalId { get; set; }
    public string? Banco { get; set; }
    public string? CuentaId { get; set; }
    public string? Naturaleza { get; set; }
    public bool IncluirAnulados { get; set; }
    [BindNever] public bool SoloCreditos { get; set; }
    [BindNever] public IReadOnlyList<SucursalResumen> Sucursales { get; set; } = [];
    [BindNever] public IReadOnlyList<CuentaReporteOpcion> Cuentas { get; set; } = [];
    [BindNever] public ReporteBancos? Reporte { get; set; }
    [BindNever] public string? ErrorConsulta { get; set; }
    public string Titulo => SoloCreditos ? "Créditos y depósitos bancarios" : "Movimientos bancarios";
    public string Accion => SoloCreditos ? "CreditosBancarios" : "Bancos";
}
