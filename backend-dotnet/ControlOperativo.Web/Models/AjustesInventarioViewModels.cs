using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Models;

public sealed class RegistrarAjusteForm
{
    [Required(ErrorMessage = "Selecciona una sucursal.")]
    public string SucursalId { get; set; } = "";

    [Required(ErrorMessage = "Busca y selecciona un producto.")]
    public string ProductoId { get; set; } = "";

    public string ProductoTexto { get; set; } = "";

    [Required(ErrorMessage = "Selecciona el tipo de movimiento.")]
    public string TipoMovimiento { get; set; } = "Entrada";

    [Required(ErrorMessage = "Ingresa la cantidad a ajustar.")]
    public string CantidadTexto { get; set; } = "";

    [Required(ErrorMessage = "Ingresa el motivo u observación del ajuste.")]
    [StringLength(300, ErrorMessage = "El motivo admite hasta 300 caracteres.")]
    public string Observacion { get; set; } = "";

    [Required]
    public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
}

public sealed class AjustesInventarioPageViewModel
{
    public bool EsSuperadmin { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public string SucursalRegistroId { get; set; } = "";
    public string SucursalFiltroId { get; set; } = "";
    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    public DateOnly Hoy { get; set; }
    public string TipoMovimientoFiltro { get; set; } = "";
    public string ConsultaHistorial { get; set; } = "";
    public int Pagina { get; set; } = 1;
    public int TamanoPagina { get; set; } = ReglasAjusteInventario.TamanoPaginaPorDefecto;
    public string OrdenarPor { get; set; } = "fecha";
    public string Direccion { get; set; } = "desc";
    public IReadOnlyList<int> TamanosPaginaPermitidos => ReglasAjusteInventario.TamanosPaginaPermitidos;
    public HistorialAjustesResultado? Historial { get; set; }
    public string? ErrorConsulta { get; set; }
    public RegistrarAjusteForm Formulario { get; set; } = new();
}
