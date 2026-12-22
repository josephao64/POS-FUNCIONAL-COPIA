using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Models;

public sealed class RegistrarMermaForm
{
    [Required] public string UbicacionId { get; set; } = "";
    [Required(ErrorMessage = "Selecciona un producto.")] public string ProductoId { get; set; } = "";
    [Range(typeof(decimal), "0.001", "99999999999.999", ErrorMessage = "Ingresa una cantidad mayor a cero.")] public decimal Cantidad { get; set; }
    [Required(ErrorMessage = "Selecciona el producto para cargar su unidad.")] public string Unidad { get; set; } = "";
    [Required(ErrorMessage = "Indica el motivo de la merma."), StringLength(300)] public string Motivo { get; set; } = "";
    [Required] public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    public string? LoteId { get; set; }
}

public sealed class MermasViewModel
{
    public RegistrarMermaForm Formulario { get; set; } = new();
    public IReadOnlyList<SucursalOpcion> Ubicaciones { get; set; } = [];
    public HistorialMermas Historial { get; set; } = new([], 0, 1);
    public DetalleProductoMerma? Producto { get; set; }
}
