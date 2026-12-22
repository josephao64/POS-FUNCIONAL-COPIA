using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Models;

public sealed class PresentacionesIndexViewModel
{
    public IReadOnlyList<ProductoGrupoResumen> Grupos { get; set; } = [];
    public IReadOnlyList<ProductoGrupoResumen> TodosGrupos { get; set; } = [];
    public IReadOnlyList<ProductoSinGrupoOpcion> Candidatos { get; set; } = [];
    public IReadOnlyList<ProductoSinGrupoOpcion> ProductosParaAgrupar { get; set; } = [];
    public IReadOnlyList<SugerenciaUnificacion> Sugerencias { get; set; } = [];
    public IReadOnlyList<CategoriaOpcion> Categorias { get; set; } = [];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<(string Id, string Nombre)> Proveedores { get; set; } = [];
    public IReadOnlyList<ProductoResumen> IngredientesDisponibles { get; set; } = [];
    public string SucursalId { get; set; } = "all";
    public string Consulta { get; set; } = "";
    public bool EsSuperadmin { get; set; }
}

public sealed class PresentacionDetalleViewModel
{
    public ProductoGrupoResumen Grupo { get; set; } = null!;
    public IReadOnlyList<(string Id, string Nombre)> Ancestros { get; set; } = [];
    public IReadOnlyList<ProductoGrupoResumen> PadresDisponibles { get; set; } = [];
    public IReadOnlyList<ProductoGrupoResumen> SubgruposDisponibles { get; set; } = [];
    public IReadOnlyList<ProductoGrupoResumen> TodosGruposDestino { get; set; } = [];
    public IReadOnlyList<ProductoSinGrupoOpcion> ProductosDisponiblesParaAsociar { get; set; } = [];
    public IReadOnlyList<PresentacionItemResumen> FotosDisponibles { get; set; } = [];
    public IReadOnlyList<CategoriaOpcion> Categorias { get; set; } = [];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<(string Id, string Nombre)> Proveedores { get; set; } = [];
    public IReadOnlyList<ProductoResumen> IngredientesDisponibles { get; set; } = [];
    public string SucursalId { get; set; } = "all";
    public bool EsSuperadmin { get; set; }
}

public sealed class PresentacionFilaForm
{
    [Required, StringLength(60)]
    public string PresentacionNombre { get; set; } = "";
    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal PrecioVenta { get; set; }
    [Required]
    public string Unidad { get; set; } = "Unidad";
    [StringLength(60)]
    public string? Codigo { get; set; }
    [StringLength(100)]
    public string? CodigoBarras { get; set; }
    [Range(typeof(decimal), "0", "999999999999.9999")]
    public decimal CostoUnitario { get; set; }
    [Range(typeof(decimal), "0", "999999999999.999")]
    public decimal StockMinimo { get; set; }
    public string? ProveedorId { get; set; }
    public bool Vendible { get; set; } = true;
    public bool Activo { get; set; } = true;
    public decimal Rendimiento { get; set; } = 1m;
    public string ModoConsumo { get; set; } = "venta";
    public bool RecetaActiva { get; set; }
    public List<IngredienteRecetaFormModel> Ingredientes { get; set; } = [];
}

public sealed class CrearProductoPresentacionesForm
{
    [Required, StringLength(120)]
    public string Nombre { get; set; } = "";
    [StringLength(80)]
    public string? Categoria { get; set; }
    [Required]
    public string Tipo { get; set; } = "NoTransformado";
    public bool RequiereCocina { get; set; }
    [Range(1, 1440)]
    public int? TiempoEstimadoMinutos { get; set; }
    public bool Activo { get; set; } = true;
    public string SucursalId { get; set; } = "all";
    public List<PresentacionFilaForm> Presentaciones { get; set; } = [];
}

public sealed class ActualizarGrupoForm
{
    [Required, StringLength(120)]
    public string Nombre { get; set; } = "";
    [StringLength(80)]
    public string? Categoria { get; set; }
    [Required]
    public string Tipo { get; set; } = "NoTransformado";
    public bool RequiereCocina { get; set; }
    [Range(1, 1440)]
    public int? TiempoEstimadoMinutos { get; set; }
    public bool Activo { get; set; } = true;
    public string? FotoProductoId { get; set; }
    public string? GrupoPadreId { get; set; }
    [Range(0, 99999)]
    public int? Orden { get; set; }
    public string SucursalId { get; set; } = "all";
}

public sealed class AgregarPresentacionForm
{
    [Required, StringLength(60)]
    public string PresentacionNombre { get; set; } = "";
    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal PrecioVenta { get; set; }
    [Required]
    public string Unidad { get; set; } = "Unidad";
    [StringLength(60)]
    public string? Codigo { get; set; }
    [StringLength(100)]
    public string? CodigoBarras { get; set; }
    [Range(typeof(decimal), "0", "999999999999.9999")]
    public decimal CostoUnitario { get; set; }
    [Range(typeof(decimal), "0", "999999999999.999")]
    public decimal StockMinimo { get; set; }
    public string? ProveedorId { get; set; }
    public bool Vendible { get; set; } = true;
    public bool Activo { get; set; } = true;
    public string? CopiarRecetaDeProductoId { get; set; }
    public string SucursalId { get; set; } = "all";
}

public sealed class UnificarFilaForm
{
    public bool Incluir { get; set; }
    public string ProductoId { get; set; } = "";
    [StringLength(60)]
    public string PresentacionNombre { get; set; } = "";
    public int Orden { get; set; }
}

public sealed class UnificarSubgrupoFilaForm
{
    public bool Incluir { get; set; }
    public string GrupoId { get; set; } = "";
    public int Orden { get; set; }
}

public sealed class UnificarProductosForm
{
    [Required, StringLength(120)]
    public string NombrePrincipal { get; set; } = "";
    [StringLength(80)]
    public string? Categoria { get; set; }
    public string Tipo { get; set; } = "NoTransformado";
    public bool RequiereCocina { get; set; }
    [Range(1, 1440)]
    public int? TiempoEstimadoMinutos { get; set; }
    public string? FotoProductoId { get; set; }
    public string? GrupoPadreId { get; set; }
    public string SucursalId { get; set; } = "all";
    public List<UnificarFilaForm> Filas { get; set; } = [];
    public List<UnificarSubgrupoFilaForm> Subgrupos { get; set; } = [];
}

public sealed class AsociarProductosForm
{
    public string SucursalId { get; set; } = "all";
    public List<UnificarFilaForm> Filas { get; set; } = [];
}

public sealed class AsociarSubgruposForm
{
    public string SucursalId { get; set; } = "all";
    public List<string> SubgrupoIds { get; set; } = [];
}

public sealed class MoverGrupoForm
{
    public string? NuevoGrupoPadreId { get; set; }
    [Range(0, 99999)]
    public int? Orden { get; set; }
    public string? ReturnGrupoId { get; set; }
    public string SucursalId { get; set; } = "all";
}

public sealed class MoverProductoGrupoForm
{
    [Required]
    public string ProductoId { get; set; } = "";
    public string? NuevoGrupoId { get; set; }
    [StringLength(60)]
    public string? PresentacionNombre { get; set; }
    public string SucursalId { get; set; } = "all";
}
