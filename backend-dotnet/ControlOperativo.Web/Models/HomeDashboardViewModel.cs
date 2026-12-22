using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Models;

public sealed class HomeDashboardViewModel
{
    public required DashboardFinanzas Data { get; init; }
    public required string SucursalId { get; init; }
    public required IReadOnlyList<SucursalOpcion> Sucursales { get; init; }
    public required string EstadoIncidencias { get; init; }
    public required bool MostrarCompletados { get; init; }
    public required DateOnly Fecha { get; init; }
    public required DateOnly PeriodoDesde { get; init; }
    public required DateOnly PeriodoHasta { get; init; }
    public required DashboardPreference Preference { get; init; }
}
