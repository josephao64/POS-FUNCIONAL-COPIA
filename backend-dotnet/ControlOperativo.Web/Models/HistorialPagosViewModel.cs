using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Models;

public sealed class HistorialPagosViewModel
{
    public IReadOnlyList<MovimientoPago> Movimientos { get; init; } = [];
    public IReadOnlyList<(string Id, string Nombre)> Sucursales { get; init; } = [];
    public string SucursalId { get; init; } = "";
    public DateOnly Desde { get; init; }
    public DateOnly Hasta { get; init; }
    public string Grupo { get; init; } = "";
    public string Tipo { get; init; } = "";
    public string Beneficiario { get; init; } = "";
    public string FormaPago { get; init; } = "";
    public string PagadoPor { get; init; } = "";
    public string Referencia { get; init; } = "";
    public IReadOnlyList<string> Tipos { get; init; } = [];
    public IReadOnlyList<string> FormasPago { get; init; } = [];
}
