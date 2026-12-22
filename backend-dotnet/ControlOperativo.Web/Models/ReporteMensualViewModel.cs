using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Web.Models;

public sealed class ConsultaReporteMensual
{
    public string Mes { get; set; } = FechaOperativa.Hoy.ToString("yyyy-MM");
    public string? SucursalId { get; set; }
    public string Seccion { get; set; } = "control";
    public int Pagina { get; set; } = 1;
    public string Metodo { get; set; } = "";
    public string Modalidad { get; set; } = "";
    public string Cajero { get; set; } = "";
    public string Estado { get; set; } = "";
    public DateOnly? Desde { get; set; }
    public DateOnly? Hasta { get; set; }
    public string Proveedor { get; set; } = "";
    public string Categoria { get; set; } = "";
    public string Buscar { get; set; } = "";
}

public sealed class ReporteMensualViewModel
{
    public string Mes { get; init; } = "";
    public string SucursalId { get; init; } = "";
    public string EmpresaNombre { get; init; } = "";
    public string SucursalNombre { get; init; } = "";
    public IReadOnlyList<SucursalOpcion> Sucursales { get; init; } = [];
    public bool PuedeConsolidar { get; init; }
}
