using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Models;

public sealed class ResultadosViewModel
{
    public required ReporteResultados Reporte { get; init; }
    public IReadOnlyList<(string Id,string Nombre)> Sucursales { get; init; } = [];
    public string SucursalId { get; init; } = "all";
    public string Modo { get; init; } = "mes";
    public string Mes { get; init; } = "";
    public string Semana { get; init; } = "";
    public string Dia { get; init; } = "";
}
