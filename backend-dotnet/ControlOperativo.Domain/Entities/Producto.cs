namespace ControlOperativo.Domain.Entities;

public sealed class Producto
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Unidad { get; set; } = "Unidad";
    public string Categoria { get; set; } = "";
    public bool Activo { get; set; }
    public string? Codigo { get; set; }
    public string? CodigoBarras { get; set; }
    public decimal PrecioVenta { get; set; }
    public decimal CostoUnitario { get; set; }
    public decimal StockMinimo { get; set; }
    public bool Vendible { get; set; }
    public string Tipo { get; set; } = "NoTransformado";
    public string? ProveedorId { get; set; }
    public bool RequiereCocina { get; set; }
    public int? TiempoEstimadoMinutos { get; set; }
    public string? AreaPreparacionId { get; set; }
    public string ImpresoraComanda { get; set; } = "";
    public string ImpresoraComandaModo { get; set; } = "";
    public string? CreatedByJson { get; set; }
    public DateTime? FotoActualizadaAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? GrupoId { get; set; }
    public string PresentacionNombre { get; set; } = "";
    public int PresentacionOrden { get; set; }
}

public sealed class ProductoGrupo
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Categoria { get; set; } = "";
    public string Tipo { get; set; } = "NoTransformado";
    public bool RequiereCocina { get; set; }
    public int? TiempoEstimadoMinutos { get; set; }
    public string? AreaPreparacionId { get; set; }
    public bool Activo { get; set; } = true;
    public string? FotoProductoId { get; set; }
    public string? GrupoPadreId { get; set; }
    public int Orden { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class InventarioExistencia
{
    public string SucursalId { get; set; } = "";
    public string ProductoId { get; set; } = "";
    public decimal Cantidad { get; set; }
    public decimal CostoPromedio { get; set; }
    public decimal UltimoCosto { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class CategoriaOcultaPos
{
    public string SucursalId { get; set; } = "";
    public string CategoriaId { get; set; } = "";
}

public sealed class CategoriaProducto
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public bool Activa { get; set; }
    public int Orden { get; set; }
}

public sealed class CategoriaMenuSucursal
{
    public string SucursalId { get; set; } = "";
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public int Orden { get; set; }
}

public sealed class ProductoMenuSucursal
{
    public int Orden { get; set; }
    public bool Disponible { get; set; } = true;
    public string SucursalId { get; set; } = "";
    public string ProductoId { get; set; } = "";
    public string Categoria { get; set; } = "";
    public bool Vendible { get; set; }
    public decimal? PrecioVenta { get; set; }
    public string? ActualizadoPor { get; set; }
    public DateTime ActualizadoAt { get; set; }
}

public sealed class InventarioMovimiento
{
    public string Id { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string ProductoId { get; set; } = "";
    public string Tipo { get; set; } = "";
    public decimal Cantidad { get; set; }
    public decimal CostoUnitario { get; set; }
    public string Referencia { get; set; } = "";
    public string Observacion { get; set; } = "";
    public string? ActorUid { get; set; }
    public DateTime CreatedAt { get; set; }
    public long? OrigenItemId { get; set; }
    public decimal? ExistenciaAnterior { get; set; }
    public decimal? ExistenciaPosterior { get; set; }
    public string? OperacionId { get; set; }
    public string? CargaId { get; set; }
    public string? TrasladoId { get; set; }
    public string? RecepcionId { get; set; }
    public long? CuentaMesaItemId { get; set; }
    public string? EnvioMesaId { get; set; }
}

public sealed class InventarioCarga
{
    public string Id { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string ActorUid { get; set; } = "";
    public string Modalidad { get; set; } = "Reposicion";
    public int CantidadProductos { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class InventarioCargaItem
{
    public long Id { get; set; }
    public string CargaId { get; set; } = "";
    public string ProductoId { get; set; } = "";
    public decimal ExistenciaAnterior { get; set; }
    public decimal CantidadIngresada { get; set; }
    public decimal ExistenciaPosterior { get; set; }
    public decimal CostoUnitario { get; set; }
    public string? MovimientoId { get; set; }
}
