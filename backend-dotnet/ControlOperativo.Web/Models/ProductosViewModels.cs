using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;
namespace ControlOperativo.Web.Models;

public sealed class ProductoFormViewModel
{
    public string? Id { get; set; }
    public IFormFile? Foto { get; set; }
    public bool QuitarFoto { get; set; }
    public DateTime? FotoActualizadaAt { get; set; }
    [Required(ErrorMessage = "Ingresa el nombre del producto."), StringLength(200, ErrorMessage = "El nombre admite hasta 200 caracteres.")] public string Nombre { get; set; } = "";
    [Required(ErrorMessage = "Selecciona una unidad de medida.")] public string Unidad { get; set; } = "Unidad";
    [StringLength(80)] public string? Categoria { get; set; }
    [StringLength(60)] public string? Codigo { get; set; }
    [StringLength(100)] public string? CodigoBarras { get; set; }
    [Range(typeof(decimal), "0", "999999999999.99")] public decimal PrecioVenta { get; set; }
    [Range(typeof(decimal), "0", "999999999999.9999")] public decimal CostoUnitario { get; set; }
    [Range(typeof(decimal), "0", "999999999999.999")] public decimal StockMinimo { get; set; }
    public bool Vendible { get; set; } = true;
    public bool Activo { get; set; } = true;
    [Required(ErrorMessage = "Selecciona un tipo de producto.")] public string Tipo { get; set; } = "NoTransformado";
    public string? ProveedorId { get; set; }
    public bool RequiereCocina { get; set; }
    [Range(1, 1440, ErrorMessage = "Ingresa un tiempo estimado entre 1 y 1440 minutos.")]
    public int? TiempoEstimadoMinutos { get; set; }
    [StringLength(80)] public string? AreaPreparacionId { get; set; }
    [StringLength(200)] public string? ImpresoraComanda { get; set; }
    [StringLength(30)] public string? ImpresoraComandaModo { get; set; }
    public IReadOnlyList<AreaPreparacionResumen> AreasPreparacion { get; set; } = [];
    public IReadOnlyList<string> ImpresorasDisponibles { get; set; } = [];
    public IReadOnlyList<CategoriaOpcion> Categorias { get; set; } = [];
    public IReadOnlyList<(string Id, string Nombre)> Proveedores { get; set; } = [];
    public decimal Rendimiento { get; set; } = 1;
    public string ModoConsumo { get; set; } = "venta";
    public bool RecetaActiva { get; set; }
    public string? PendientesTexto { get; set; }
    public List<IngredienteRecetaFormModel> Ingredientes { get; set; } = [new()];
    public HashSet<string> PreparadosSinReceta { get; set; } = new();
    public IReadOnlyList<ProductoResumen> IngredientesDisponibles { get; set; } = [];
    public bool ConfigurarSucursales { get; set; }
    public string[] SucursalesHabilitadas { get; set; } = [];
    public IReadOnlyList<SucursalOpcion> SucursalesDisponibles { get; set; } = [];
    public bool PuedeElegirTodasSucursales { get; set; }
}
public sealed class ProductosIndexViewModel
{
    public IReadOnlyList<ProductoResumen> Productos { get; set; } = [];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<CategoriaOpcion> Categorias { get; set; } = [];
    public string SucursalId { get; set; } = "all";
    public string Consulta { get; set; } = "";
    public bool IncluirInactivos { get; set; }
    public bool EsSuperadmin { get; set; }
    public string TipoProducto { get; set; } = "";
    public string Categoria { get; set; } = "";
    public string Estado { get; set; } = "";
    public string Visibilidad { get; set; } = "todos";
    public bool Inventario { get; set; }
    public int PendientesConfiguracion { get; set; }
    public int Pagina { get; set; } = 1;
    public int TamanoPagina { get; set; } = ReglasCatalogoProductos.TamanoPaginaPorDefecto;
    public int TotalProductos { get; set; }
    public string OrdenarPor { get; set; } = "nombre";
    public string Direccion { get; set; } = "asc";
    public IReadOnlyList<int> TamanosPaginaPermitidos => ReglasCatalogoProductos.TamanosPaginaPermitidos;
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Problemas { get; set; } = new Dictionary<string, IReadOnlyList<string>>();
    public IReadOnlyList<MovimientoKardexResumen> Movimientos { get; set; } = [];
    public int KardexPagina { get; set; } = 1;
    public int KardexTamanoPagina { get; set; } = ReglasCatalogoProductos.TamanoPaginaPorDefecto;
    public int KardexTotal { get; set; }
    public string KardexTipoMovimiento { get; set; } = "";
    public string KardexOrdenarPor { get; set; } = "fecha";
    public string KardexDireccion { get; set; } = "desc";
}
public sealed class InventarioViewModel
{
    [Microsoft.AspNetCore.Mvc.ModelBinding.Validation.ValidateNever]
    public ProductoResumen Producto { get; set; } = null!;
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<MovimientoResumen> Movimientos { get; set; } = [];
    public string SucursalId { get; set; } = "";
    public int Pagina { get; set; } = 1;
    public int TamanoPagina { get; set; } = ReglasCatalogoProductos.TamanoPaginaPorDefecto;
    public int TotalMovimientos { get; set; }
    public string TipoMovimiento { get; set; } = "";
    public string ConsultaMovimientos { get; set; } = "";
    public string OrdenarPor { get; set; } = "fecha";
    public string Direccion { get; set; } = "desc";
    public IReadOnlyList<int> TamanosPaginaPermitidos => ReglasCatalogoProductos.TamanosPaginaPermitidos;
}
public sealed class MenuPosViewModel
{
    public IReadOnlyList<ProductoResumen> Productos { get; set; } = [];
    public IReadOnlyList<CategoriaOpcion> Categorias { get; set; } = [];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public string SucursalId { get; set; } = "";
    public string Consulta { get; set; } = "";
    public string Visibilidad { get; set; } = "habilitados";
    public IReadOnlySet<string> CategoriasOcultasPos { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public bool SonidoCocinaActivo { get; set; } = true;
    public string? Error { get; set; }
}
public sealed class CategoriaMenuForm
{
    [Range(0, int.MaxValue)] public int Orden { get; set; }
    [Required, StringLength(80)] public string Nombre { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string? Consulta { get; set; }
    public string? Estado { get; set; }
    public string? ReturnTo { get; set; }
}
public sealed class CategoriaAdministracionForm
{
    [Required, StringLength(80)] public string Nombre { get; set; } = "";
    public string? Consulta { get; set; }
}
public sealed class CategoriaAdministracionViewModel
{
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<CategoriaAdministracion> Categorias { get; set; } = [];
    public string Consulta { get; set; } = "";
    public string Estado { get; set; } = "";
    public int Pagina { get; set; } = 1;
    public int TamanoPagina { get; set; } = ReglasCatalogoProductos.TamanoPaginaPorDefecto;
    public int TotalRegistros { get; set; }
    public int TotalActivas { get; set; }
    public int TotalInactivas { get; set; }
    public string OrdenarPor { get; set; } = "nombre";
    public string Direccion { get; set; } = "asc";
    public string SucursalId { get; set; } = "all";
    public IReadOnlyList<int> TamanosPaginaPermitidos => ReglasCatalogoProductos.TamanosPaginaPermitidos;
}
public sealed class ProductoMenuForm
{
    public string SucursalId { get; set; } = "";
    public string? Consulta { get; set; }
    public string Categoria { get; set; } = "";
    public bool Vendible { get; set; }
}
public sealed class AccionMasivaMenuForm
{
    [Required, StringLength(40)] public string Accion { get; set; } = "";
    [Required, StringLength(80)] public string SucursalId { get; set; } = "";
    [Required, MinLength(1), MaxLength(5000)] public List<string> ProductoIds { get; set; } = [];
    [StringLength(80)] public string? Categoria { get; set; }
}
public sealed class PrecioMenuForm
{
    public string SucursalId { get; set; } = "";
    public string? Consulta { get; set; }
    [Range(typeof(decimal), "0.01", "999999999999.99")] public decimal Precio { get; set; }
}
public sealed class SucursalesIndexViewModel
{
    public IReadOnlyList<SucursalResumen> Sucursales { get; set; } = [];
}
public sealed class SucursalFormViewModel
{
    public string? Id { get; set; }
    [Required, StringLength(200)] public string Nombre { get; set; } = "";
    [Required, StringLength(200)] public string Empresa { get; set; } = "";
    [Required, StringLength(240)] public string Ubicacion { get; set; } = "";
    public string? LogoUrl { get; set; }
    public IFormFile? Logo { get; set; }
    public bool QuitarLogo { get; set; }
    public bool Activa { get; set; } = true;
    public bool TienePos { get; set; } = true;
    public bool TienePedidosYa { get; set; } = true;
    [Range(typeof(decimal), "0", "100")] public decimal ComisionTarjeta { get; set; }
    [Range(typeof(decimal), "0", "100")] public decimal ComisionPedidosYa { get; set; }
    [Required] public string ModalidadCaja { get; set; } = "turnos";
}
