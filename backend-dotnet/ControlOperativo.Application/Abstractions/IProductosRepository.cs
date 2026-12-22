namespace ControlOperativo.Application.Abstractions;

public sealed record ProductoResumen(string Id, string Nombre, string Unidad, string Categoria, bool Activo,
    string Codigo, string CodigoBarras, decimal PrecioVenta, decimal CostoUnitario, decimal StockMinimo,
    bool Vendible, string Tipo, string? ProveedorId, string? ProveedorNombre, decimal Existencia,
    DateTime? FotoActualizadaAt = null, bool PrecioDeSucursal = false, bool RequiereCocina = false, int? TiempoEstimadoMinutos = null,
    string? GrupoId = null, string? GrupoNombre = null, string PresentacionNombre = "", int OrdenMenu = 0, bool DisponibleMenu = true, decimal? PrecioGlobalMenu = null,
    string? AreaPreparacionId = null, string? AreaPreparacionNombre = null, string ImpresoraComanda = "", string ImpresoraComandaModo = "",
    bool VisibleEnSucursal = true, bool CategoriaOcultaPos = false);
public sealed record ProductoDatos(string Nombre, string Unidad, string Categoria, string Codigo, string CodigoBarras,
    decimal PrecioVenta, decimal CostoUnitario, decimal StockMinimo, bool Vendible, bool Activo, string Tipo, string? ProveedorId,
    bool RequiereCocina = false, int? TiempoEstimadoMinutos = null,
    string? AreaPreparacionId = null, string ImpresoraComanda = "", string ImpresoraComandaModo = "");
public sealed record ProductoCompraOpcion(string Id, string Nombre, string Unidad, decimal CostoUnitario,
    string PresentacionNombre = "");
public sealed record CategoriaOpcion(string Id, string Nombre, int Orden = 0);
public sealed record CategoriaAdministracion(string Id, string Nombre, bool Activa, int ProductosAsociados, bool VisiblePos = true);
public sealed record MovimientoResumen(DateTime Fecha, string Tipo, decimal Cantidad, decimal CostoUnitario, string Referencia, string Observacion, string? ActorUid);
public sealed record ProductoRapidoDatos(string Nombre, decimal PrecioVenta, int Cantidad, string SucursalId, string AperturaId);
public sealed record MovimientoKardexResumen(string Id, string ProductoId, string Producto, string Tipo, decimal Cantidad,
    decimal CostoUnitario, string Referencia, string Observacion, DateTime CreatedAt);

public sealed record ProductoMenuSucursalInfo(
    string Categoria,
    bool Vendible,
    bool Disponible,
    decimal? PrecioVenta,
    int Orden);

public sealed record VisibilidadSucursalContexto(
    string SucursalId,
    IReadOnlySet<string> CategoriasOcultasPos,
    IReadOnlySet<string> ProductosHabilitados,
    IReadOnlySet<string> ProductosVentaHabilitados,
    IReadOnlySet<string> ProductosCategoriaOculta,
    IReadOnlySet<string> RecetasHabilitadas,
    IReadOnlySet<string> SubrecetasHabilitadas,
    IReadOnlyDictionary<string, ProductoMenuSucursalInfo> MenuPorProducto);

public sealed record FiltroCatalogoProductos(
    string SucursalId,
    string Consulta = "",
    string Tipo = "",
    string Categoria = "",
    string Estado = "",
    bool IncluirInactivos = true,
    int Pagina = 1,
    int TamanoPagina = ReglasCatalogoProductos.TamanoPaginaPorDefecto,
    string OrdenarPor = "nombre",
    string Direccion = "asc",
    string Visibilidad = "");

public sealed record ProductoCatalogoFila(
    ProductoResumen Producto,
    IReadOnlyList<string> Problemas,
    bool EsSolicitud);

public sealed record CatalogoProductosPaginado(
    IReadOnlyList<ProductoCatalogoFila> Filas,
    int TotalRegistros,
    int Pagina,
    int TamanoPagina,
    int PendientesConfiguracion,
    string OrdenarPor = "nombre",
    string Direccion = "asc",
    string Visibilidad = "");

public sealed record FiltroKardexSucursal(
    string SucursalId,
    string Consulta = "",
    string TipoMovimiento = "",
    int Pagina = 1,
    int TamanoPagina = ReglasCatalogoProductos.TamanoPaginaPorDefecto,
    string OrdenarPor = "fecha",
    string Direccion = "desc");

public sealed record KardexSucursalPaginado(
    IReadOnlyList<MovimientoKardexResumen> Filas,
    int TotalRegistros,
    int Pagina,
    int TamanoPagina,
    string OrdenarPor = "fecha",
    string Direccion = "desc");

public sealed record FiltroMovimientosProducto(
    string ProductoId,
    string SucursalId,
    string Consulta = "",
    string TipoMovimiento = "",
    int Pagina = 1,
    int TamanoPagina = ReglasCatalogoProductos.TamanoPaginaPorDefecto,
    string OrdenarPor = "fecha",
    string Direccion = "desc");

public sealed record MovimientosProductoPaginado(
    IReadOnlyList<MovimientoResumen> Filas,
    int TotalRegistros,
    int Pagina,
    int TamanoPagina,
    string OrdenarPor = "fecha",
    string Direccion = "desc");

public sealed record FiltroCategoriasAdministracion(
    string Consulta = "",
    string Estado = "",
    int Pagina = 1,
    int TamanoPagina = ReglasCatalogoProductos.TamanoPaginaPorDefecto,
    string OrdenarPor = "nombre",
    string Direccion = "asc",
    string? SucursalId = null);

public sealed record CategoriasAdministracionPaginado(
    IReadOnlyList<CategoriaAdministracion> Filas,
    int TotalRegistros,
    int TotalActivas,
    int TotalInactivas,
    int Pagina,
    int TamanoPagina,
    string OrdenarPor = "nombre",
    string Direccion = "asc");

public static class ReglasCatalogoProductos
{
    public const int TamanoPaginaPorDefecto = 10;
    public static readonly int[] TamanosPaginaPermitidos = [10, 25, 50, 100];

    public static int NormalizarTamanoPagina(int tamano) =>
        TamanosPaginaPermitidos.Contains(tamano) ? tamano : TamanoPaginaPorDefecto;

    public static string NormalizarTipoProducto(string? tipo) => (tipo ?? "").Trim() switch
    {
        "NoTransformado" => "NoTransformado",
        "Transformado" => "Transformado",
        "Insumo" => "Insumo",
        _ => ""
    };

    public static string NormalizarEstado(string? estado) => (estado ?? "").Trim().ToLowerInvariant() switch
    {
        "pendiente" => "pendiente",
        "listo" => "listo",
        _ => ""
    };

    public static string NormalizarOrdenProductos(string? col) => (col ?? "").Trim().ToLowerInvariant() switch
    {
        "nombre" or "tipo" or "precio" or "proveedor" or "existencia" => col!.Trim().ToLowerInvariant(),
        _ => "nombre"
    };

    public static string NormalizarOrdenKardex(string? col) => (col ?? "").Trim().ToLowerInvariant() switch
    {
        "fecha" or "producto" or "tipo" or "cantidad" or "costo" => col!.Trim().ToLowerInvariant(),
        _ => "fecha"
    };

    public static string NormalizarOrdenMovimientosProducto(string? col) => (col ?? "").Trim().ToLowerInvariant() switch
    {
        "fecha" or "tipo" or "cantidad" => col!.Trim().ToLowerInvariant(),
        _ => "fecha"
    };

    public static string NormalizarDireccion(string? dir, string defecto = "asc")
    {
        var clean = (dir ?? "").Trim().ToLowerInvariant();
        if (clean is "asc" or "desc") return clean;
        return string.Equals(defecto, "desc", StringComparison.OrdinalIgnoreCase) ? "desc" : "asc";
    }

    public static string NormalizarTipoMovimiento(string? tipo) => (tipo ?? "").Trim().ToLowerInvariant() switch
    {
        "venta" => "Venta",
        "compra" => "Compra",
        "ajuste" => "Ajuste",
        "merma" => "Merma",
        "devolucion" or "devolución" => "Devolucion",
        "produccion" or "producción" => "Produccion",
        "traslado" or "traslados" => "Traslado",
        "apertura" => "Apertura",
        _ => ""
    };

    public static string NormalizarEstadoCategoria(string? estado) => (estado ?? "").Trim().ToLowerInvariant() switch
    {
        "activa" or "activas" or "true" => "activa",
        "inactiva" or "inactivas" or "false" => "inactiva",
        _ => ""
    };

    public static string NormalizarOrdenCategorias(string? col) => (col ?? "").Trim().ToLowerInvariant() switch
    {
        "nombre" or "productos" or "estado" => col!.Trim().ToLowerInvariant(),
        _ => "nombre"
    };
}

public interface IProductosRepository
{
    Task<IReadOnlyList<ProductoCompraOpcion>> ListarComprablesAsync(CancellationToken ct) => throw new NotSupportedException();
    Task<IReadOnlyList<ProductoResumen>> ListarAsync(string sucursalId, string consulta, bool incluirInactivos, CancellationToken ct);
    Task<CatalogoProductosPaginado> ConsultarCatalogoAsync(FiltroCatalogoProductos filtro, CancellationToken ct);
    Task<KardexSucursalPaginado> ConsultarKardexSucursalAsync(FiltroKardexSucursal filtro, CancellationToken ct);
    Task<MovimientosProductoPaginado> ConsultarMovimientosProductoAsync(FiltroMovimientosProducto filtro, CancellationToken ct);
    Task<IReadOnlyList<ProductoResumen>> ListarMenuSucursalAsync(string sucursalId, string consulta, CancellationToken ct);
    Task<IReadOnlyList<ProductoResumen>> LeerItemsMenuAsync(string sucursalId, string[] ids, CancellationToken ct) => throw new NotSupportedException();
    Task<IReadOnlyList<CategoriaOpcion>> CategoriasMenuAsync(string branch, CancellationToken ct) => throw new NotSupportedException();
    Task<bool> GuardarCategoriaMenuAsync(string branch, string? id, string? nombre, int orden, string uid, string username, string role, string? ip, CancellationToken ct) => throw new NotSupportedException();
    Task<bool> ConfigurarProductoMenuAsync(string branch, string id, int orden, bool disponible, string uid, string username, string role, string? ip, CancellationToken ct) => throw new NotSupportedException();
    Task<IReadOnlyList<CategoriaOpcion>> CategoriasAsync(CancellationToken ct);
    Task<IReadOnlyList<CategoriaAdministracion>> AdministrarCategoriasAsync(string consulta, CancellationToken ct);
    Task<CategoriasAdministracionPaginado> ConsultarCategoriasAsync(FiltroCategoriasAdministracion filtro, CancellationToken ct);
    Task<string> CrearCategoriaAsync(string nombre, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> RenombrarCategoriaAsync(string id, string nombre, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> DesactivarCategoriaAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> ActivarCategoriaAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> EliminarCategoriaAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> ActualizarMenuAsync(string id, string categoria, bool vendible, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<int> AplicarAccionMasivaMenuAsync(string branch, IReadOnlyCollection<string> productIds, string action, string? category, string uid, string username, string role, string? ip, CancellationToken ct) => throw new NotSupportedException();
    Task<bool> AsignarPrecioMenuAsync(string id, decimal precio, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> RestablecerPrecioMenuAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    /// <summary>Convierte el precio propio de la sucursal en el precio global del producto y retira el precio propio.</summary>
    Task<bool> FijarPrecioGlobalDesdeSucursalAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => throw new NotSupportedException();
    Task<IReadOnlyList<SucursalOpcion>> SucursalesAsync(CancellationToken ct);
    Task<ProductoResumen?> ObtenerAsync(string id, string sucursalId, CancellationToken ct);
    Task<string> CrearAsync(ProductoDatos datos, string actorUid, string actorNombre, string actorRol, string? sucursal, string? ip, CancellationToken ct);
    Task<bool> ActualizarAsync(string id, ProductoDatos datos, string actorUid, string actorNombre, string actorRol, string? sucursal, string? ip, CancellationToken ct);
    Task<IReadOnlyList<MovimientoResumen>> MovimientosAsync(string productoId, string sucursalId, CancellationToken ct);
    Task<IReadOnlyList<MovimientoKardexResumen>> MovimientosSucursalAsync(string sucursalId, string consulta, CancellationToken ct);
    Task<ProductoResumen> CrearRapidoAsync(ProductoRapidoDatos datos, string uid, string username, string role, CancellationToken ct);
    Task<VisibilidadSucursalContexto?> ObtenerVisibilidadSucursalAsync(string sucursalId, CancellationToken ct) => Task.FromResult<VisibilidadSucursalContexto?>(null);
}

public sealed class GestionarProductos(IProductosRepository productos)
{
    public Task<IReadOnlyList<ProductoCompraOpcion>> ListarComprablesAsync(CancellationToken ct) => productos.ListarComprablesAsync(ct);
    public Task<IReadOnlyList<ProductoResumen>> ListarAsync(string branch, string query, bool inactive, CancellationToken ct) => productos.ListarAsync(branch, query, inactive, ct);
    public Task<CatalogoProductosPaginado> ConsultarCatalogoAsync(FiltroCatalogoProductos filtro, CancellationToken ct) => productos.ConsultarCatalogoAsync(filtro, ct);
    public Task<KardexSucursalPaginado> ConsultarKardexSucursalAsync(FiltroKardexSucursal filtro, CancellationToken ct) => productos.ConsultarKardexSucursalAsync(filtro, ct);
    public Task<MovimientosProductoPaginado> ConsultarMovimientosProductoAsync(FiltroMovimientosProducto filtro, CancellationToken ct) => productos.ConsultarMovimientosProductoAsync(filtro, ct);
    public Task<IReadOnlyList<ProductoResumen>> LeerItemsMenuAsync(string branch, string[] ids, CancellationToken ct) => productos.LeerItemsMenuAsync(branch, ids, ct);
    public Task<IReadOnlyList<ProductoResumen>> ListarMenuSucursalAsync(string branch, string query, CancellationToken ct) => productos.ListarMenuSucursalAsync(branch, query, ct);
    public Task<IReadOnlyList<CategoriaOpcion>> CategoriasMenuAsync(string branch, CancellationToken ct) => productos.CategoriasMenuAsync(branch, ct);
    public Task<bool> GuardarCategoriaMenuAsync(string branch, string? id, string? nombre, int orden, string uid, string username, string role, string? ip, CancellationToken ct) =>
        productos.GuardarCategoriaMenuAsync(branch, id, nombre, orden, uid, username, role, ip, ct);
    public Task<bool> ConfigurarProductoMenuAsync(string branch, string id, int orden, bool disponible, string uid, string username, string role, string? ip, CancellationToken ct) =>
        productos.ConfigurarProductoMenuAsync(branch, id, orden, disponible, uid, username, role, ip, ct);
    public Task<IReadOnlyList<CategoriaOpcion>> CategoriasAsync(CancellationToken ct) => productos.CategoriasAsync(ct);
    public Task<IReadOnlyList<CategoriaAdministracion>> AdministrarCategoriasAsync(string query, CancellationToken ct) => productos.AdministrarCategoriasAsync(query, ct);
    public Task<CategoriasAdministracionPaginado> ConsultarCategoriasAsync(FiltroCategoriasAdministracion filtro, CancellationToken ct) => productos.ConsultarCategoriasAsync(filtro, ct);
    public Task<string> CrearCategoriaAsync(string nombre, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => productos.CrearCategoriaAsync(nombre, uid, username, role, branch, ip, ct);
    public Task<bool> RenombrarCategoriaAsync(string id, string nombre, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => productos.RenombrarCategoriaAsync(id, nombre, uid, username, role, branch, ip, ct);
    public Task<bool> DesactivarCategoriaAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => productos.DesactivarCategoriaAsync(id, uid, username, role, branch, ip, ct);
    public Task<bool> ActivarCategoriaAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => productos.ActivarCategoriaAsync(id, uid, username, role, branch, ip, ct);
    public Task<bool> EliminarCategoriaAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => productos.EliminarCategoriaAsync(id, uid, username, role, branch, ip, ct);
    public Task<bool> ActualizarMenuAsync(string id, string categoria, bool vendible, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => productos.ActualizarMenuAsync(id, categoria, vendible, uid, username, role, branch, ip, ct);
    public Task<int> AplicarAccionMasivaMenuAsync(string branch, IReadOnlyCollection<string> productIds, string action, string? category, string uid, string username, string role, string? ip, CancellationToken ct) => productos.AplicarAccionMasivaMenuAsync(branch, productIds, action, category, uid, username, role, ip, ct);
    public Task<bool> AsignarPrecioMenuAsync(string id, decimal precio, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => productos.AsignarPrecioMenuAsync(id, precio, uid, username, role, branch, ip, ct);
    public Task<bool> RestablecerPrecioMenuAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => productos.RestablecerPrecioMenuAsync(id, uid, username, role, branch, ip, ct);
    public Task<bool> FijarPrecioGlobalDesdeSucursalAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => productos.FijarPrecioGlobalDesdeSucursalAsync(id, uid, username, role, branch, ip, ct);
    public Task<IReadOnlyList<SucursalOpcion>> SucursalesAsync(CancellationToken ct) => productos.SucursalesAsync(ct);
    public Task<ProductoResumen?> ObtenerAsync(string id, string branch, CancellationToken ct) => productos.ObtenerAsync(id, branch, ct);
    public Task<string> CrearAsync(ProductoDatos data, string uid, string name, string role, string? branch, string? ip, CancellationToken ct) => productos.CrearAsync(data, uid, name, role, branch, ip, ct);
    public Task<bool> ActualizarAsync(string id, ProductoDatos data, string uid, string name, string role, string? branch, string? ip, CancellationToken ct) => productos.ActualizarAsync(id, data, uid, name, role, branch, ip, ct);
    public Task<IReadOnlyList<MovimientoResumen>> MovimientosAsync(string id, string branch, CancellationToken ct) => productos.MovimientosAsync(id, branch, ct);
    public Task<IReadOnlyList<MovimientoKardexResumen>> MovimientosSucursalAsync(string branch, string query, CancellationToken ct) => productos.MovimientosSucursalAsync(branch, query, ct);
    public Task<ProductoResumen> CrearRapidoAsync(ProductoRapidoDatos data, string uid, string username, string role, CancellationToken ct) => productos.CrearRapidoAsync(data, uid, username, role, ct);
    public Task<VisibilidadSucursalContexto?> ObtenerVisibilidadSucursalAsync(string sucursalId, CancellationToken ct) => productos.ObtenerVisibilidadSucursalAsync(sucursalId, ct);
}
