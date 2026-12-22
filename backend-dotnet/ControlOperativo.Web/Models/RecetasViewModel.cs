using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Web.Models;

public sealed class IngredienteRecetaFormModel
{
    public string ProductoId { get; set; } = "";
    public decimal Cantidad { get; set; } = 1;
    public bool EsOpcional { get; set; }
    public string? DestinoCombo { get; set; } = "";
    public string ModalidadConsumo { get; set; } = RecetaReglas.ModalidadInsumo;
}

public sealed class ProductoRapidoRecetaFormModel
{
    [Required(ErrorMessage = "Escribe el nombre del producto o insumo.")]
    [StringLength(160)] public string Nombre { get; set; } = "";
    [Required]
    [StringLength(40)] public string Unidad { get; set; } = "Unidad";
    public string Tipo { get; set; } = "NoTransformado";
}

public sealed class AsignarRecetaProductoFormModel
{
    [Required] public string RecetaId { get; set; } = "";
    public string? ProductoId { get; set; }
    public bool DuplicarSiAsignada { get; set; }
    public string? RecetaAnteriorId { get; set; }
    public string? Seccion { get; set; }
    public string? Visibilidad { get; set; }
}

public sealed class GuardarRecetaViewModel
{
    public string? Id { get; set; }
    public string? ProductoId { get; set; }
    [StringLength(40)] public string? CodigoReceta { get; set; }
    [StringLength(160)] public string? NombreReceta { get; set; }
    [StringLength(160)] public string? NombreSubreceta { get; set; }
    [StringLength(40)] public string? UnidadSubreceta { get; set; }
    [Range(typeof(decimal), "0.001", "999999999")] public decimal Rendimiento { get; set; } = 1;
    public string ModoConsumo { get; set; } = "venta";
    public bool Activa { get; set; }
    public bool EsSubreceta { get; set; }
    [StringLength(4000)] public string? Preparacion { get; set; }
    public List<IngredienteRecetaFormModel> Ingredientes { get; set; } = [];
    public List<IngredienteRecetaFormModel> Subrecetas { get; set; } = [];
    public string? ProductoOpcionesId { get; set; }
    public string[] ComplementosIds { get; set; } = [];
}

public sealed class RecetasIndexViewModel
{
    public IReadOnlyList<RecetaItem> Recetas { get; init; } = [];
    public IReadOnlyList<RecetaItem> TodasRecetas { get; init; } = [];
    public IReadOnlyList<ProductoResumen> Productos { get; init; } = [];
    public Dictionary<string, string> AreasCombo { get; init; } = new();
    public IReadOnlyList<ProductoResumen> TodosProductos { get; init; } = [];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; init; } = [];
    public string SucursalId { get; init; } = "all";
    public string SucursalNombre { get; init; } = "Todas las sucursales";
    public string Visibilidad { get; init; } = "todos";
    public bool EsSuperadmin { get; init; }
    public IReadOnlySet<string> RecetasHabilitadasIds { get; init; } = new HashSet<string>(StringComparer.Ordinal);
    public IReadOnlySet<string> ProductosVentaHabilitadosIds { get; init; } = new HashSet<string>(StringComparer.Ordinal);
    public int TotalRecetasOcultas { get; init; }
    public int TotalProductosVentaOcultos { get; init; }
    public string Seccion { get; init; } = "recetas";
    public bool MostrarEditor { get; init; }
    public IReadOnlyList<ComplementoCatalogo> Complementos { get; init; } = [];
    public GuardarRecetaViewModel Form { get; init; } = new();
}

public sealed class NuevaOrdenFormModel
{
    public Guid OperacionId { get; set; }
    [Required] public string RecetaId { get; set; } = "";
    [Range(typeof(decimal), "0.001", "999999999")] public decimal Cantidad { get; set; }
    [StringLength(1000)] public string? Observacion { get; set; }
}

public sealed class CompletarOrdenFormModel
{
    [Range(typeof(decimal), "0.001", "999999999")] public decimal CantidadProducida { get; set; }
    [StringLength(1000)] public string? Observacion { get; set; }
    public List<ConsumoProduccionFormModel> Consumos { get; set; } = [];
    [Range(typeof(decimal), "0", "999999999")] public decimal Merma { get; set; }
    [StringLength(40)] public string? UnidadMerma { get; set; }
    [StringLength(300)] public string? MotivoMerma { get; set; }
    public DateOnly? FechaVencimiento { get; set; }
}

public sealed class ConsumoProduccionFormModel
{
    [Required] public string ProductoId { get; set; } = "";
    [Range(typeof(decimal), "0.001", "999999999")] public decimal Cantidad { get; set; }
}

public sealed record ProduccionViewModel(string SucursalId, IReadOnlyList<SucursalOpcion> Sucursales,
    IReadOnlyList<OrdenProduccionItem> Ordenes, IReadOnlyList<RecetaItem> Recetas,
    NuevaOrdenFormModel Nueva, CompletarOrdenFormModel Cierre, string? OrdenId, bool MostrarNueva,
    IReadOnlyDictionary<string, decimal> ExistenciasIngredientes);
