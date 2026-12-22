using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Application.Abstractions;

public sealed record PosDisponibilidadFaltante(
    string ProductoId,
    string Nombre,
    string Unidad,
    decimal Requerido,
    decimal Disponible,
    bool RequiereProduccion = false,
    string? OrigenSubreceta = null,
    decimal? DisponibleParaProducir = null,
    string Motivo = "");
public sealed record PosProductoItem(string Id,string Nombre,string Codigo,string CodigoBarras,string Categoria,string Unidad,string Tipo,string? ModoConsumo,
    bool RecetaPendiente,bool DatosPrueba,decimal PrecioVenta,decimal CostoUnitario,decimal StockMinimo,decimal Existencia,decimal ExistenciaVenta,IReadOnlyList<PosIngrediente>? Ingredientes=null,string Preparacion="",DateTime? FotoActualizadaAt=null,
    string? GrupoId=null,string? GrupoNombre=null,string PresentacionNombre="",int PresentacionOrden=0,string? GrupoFotoProductoId=null,DateTime? GrupoFotoActualizadaAt=null,
    IReadOnlyList<PosComplementoOpcion>? Complementos=null,int OrdenMenu=0,bool RequiereCocina=false,IReadOnlyList<PosDisponibilidadFaltante>? FaltantesDisponibilidad=null);
public sealed record PosComplementoOpcion(string Id, string Nombre, string Unidad, decimal Existencia, bool Disponible);
public sealed record PosIngrediente(string Id,string Nombre,string Unidad,decimal Cantidad,bool EsOpcional=false,
    decimal ExistenciaSucursal=0m,string ModalidadConsumo="insumo",bool TieneRecetaPropia=false,decimal? DisponibleParaProducir=null);
public sealed record PosCategoriaItem(string Id,string Nombre);
public sealed record PosProductoGrupoItem(string Id,string Nombre,string Categoria,string? GrupoPadreId,int Orden,string? FotoProductoId,DateTime? FotoActualizadaAt);
public sealed record PosVentaResumen(long Numero,decimal Total,string FormaPago,decimal Cambio,string Cliente,DateTime CreatedAt,
    IReadOnlyList<PosVentaLineaResumen> Items,string AutorizacionMotivo,bool IncidenciaGenerada,
    decimal Subtotal=0m,decimal DescuentoPorcentaje=0m,decimal DescuentoMonto=0m,bool EsCortesia=false,string DescuentoCodigo="");
public sealed record PosVentaLineaResumen(string Producto,decimal Cantidad,decimal PrecioUnitario,decimal Subtotal,string? ComplementoId=null,string? ComplementoNombre=null);
public sealed record PosContexto(string AperturaId,string Sucursal,string? LogoUrl,string SucursalId,string Username,DateOnly Fecha,string Turno,DateTime InicioAt,
    decimal EfectivoInicial,decimal VentasTotal,int CantidadVentas,decimal Efectivo,decimal Tarjeta,decimal PedidosYa,
    IReadOnlyList<PosProductoItem> Productos,IReadOnlyList<PosCategoriaItem> Categorias,IReadOnlyList<PosVentaResumen> Ventas)
{
    public IReadOnlyList<string> CategoriasOcultas { get; init; } = [];
    public string InventarioVersion { get; init; } = "";
    public bool PermitirVentaSinExistencias { get; init; }
    public IReadOnlyList<PosProductoGrupoItem> Grupos { get; init; } = [];
}
public sealed record PosVentaLineaSolicitud(string ProductoId,decimal Cantidad,decimal PrecioUnitario,bool GuardarPrecioEnCatalogo=false,IReadOnlyList<string>? InsumosExcluidos=null,string? ComplementoId=null);
public sealed record PosAutorizacionSolicitud(string Usuario,string Password,string Motivo,string? Pin=null);
public sealed record PosAutorizacionResultado(string Uid,string Motivo);
public sealed record NuevaPosVenta(string OperacionId,string FormaPago,decimal Recibido,string Cliente,IReadOnlyList<PosVentaLineaSolicitud> Items,
    bool ConfirmacionFisica=false,string MotivoIncidencia="",PosAutorizacionSolicitud? Autorizacion=null,string Nota="",string Nit="",string ComprobanteSolicitado="",string TipoTarjeta="",string? ModalidadConsumo=null,string? SalidaComanda=null,string? DescuentoToken=null,string? OrigenPedido=null);
public sealed record PosFaltante(string Producto,string Insumo,string Unidad,decimal Requerido,decimal Disponible,decimal Faltante,bool PrecioExcepcional,bool RecetaIncompleta,bool Excluido=false);
public sealed record PosVentaResultado(string Id,long Numero,decimal Total,string FormaPago,decimal Recibido,decimal Cambio,string Cliente,DateTime CreatedAt,
    IReadOnlyList<PosVentaLineaResumen> Items,IReadOnlyList<PosFaltante> Faltantes,bool IncidenciaGenerada,string AutorizacionMotivo,bool Repetida=false,string Nota="",string TipoComprobante="Ticket",string EstadoComprobante="Interno",string ReglaComprobante="Predeterminado",bool ImpresionAutomatica=false,string Nit="CF",
    decimal Subtotal=0m,decimal DescuentoPorcentaje=0m,decimal DescuentoMonto=0m,bool EsCortesia=false,string DescuentoCodigo="",string DescuentoNombre="",string DescuentoAutorizadoPor="",string DescuentoMotivo="",string ModalidadPedido="")
{
    public string FechaComprobante => FechaOperativa.FormatearFechaHora(CreatedAt);
}

public sealed class PosConfirmacionRequeridaException(IReadOnlyList<PosFaltante> faltantes,string message):Exception(message)
{
    public IReadOnlyList<PosFaltante> Faltantes { get; }=faltantes;
}

public sealed record PosAnulacionItemSolicitud(long ItemId, string Destino, string? Motivo = null);
public sealed record AnularPosVentaSolicitud(string Motivo, IReadOnlyList<PosAnulacionItemSolicitud> Items);
public sealed record PosAnulacionVentaResultado(
    string VentaId,
    long Numero,
    string FormaPago,
    decimal Total,
    string TipoComprobante,
    int ItemsMerma,
    int ItemsDevolucion,
    int MovimientosReclasificados,
    int MovimientosMermaNuevos,
    int MovimientosDevolucion,
    bool RequiereGestionExterna,
    IReadOnlyList<string> Avisos);

public interface IPosRepository
{
    Task<PosContexto?> CatalogoCerradoAsync(string uid,CancellationToken ct);
    Task<PosContexto?> ContextoAsync(string uid,CancellationToken ct);
    Task<PosVentaResultado> RegistrarVentaAsync(NuevaPosVenta data,string uid,string username,string role,string? branch,string? ip,CancellationToken ct);
    Task<PosAnulacionVentaResultado> AnularVentaAsync(string ventaId,AnularPosVentaSolicitud solicitud,string uid,string username,string role,string? actorBranch,string? ip,CancellationToken ct)
        => throw new NotSupportedException();
    Task<PosAutorizacionResultado> AutorizarExcepcionAsync(PosAutorizacionSolicitud? auth,string branch,string cashierUid,CancellationToken ct,string permisoRequerido);
    Task<string> NombrePorNitAsync(string branch,string nit,CancellationToken ct);
}

public sealed class GestionarPos(IPosRepository repository)
{
    public Task<PosContexto?> CatalogoCerradoAsync(string uid,CancellationToken ct)=>repository.CatalogoCerradoAsync(uid,ct);
    public Task<PosContexto?> ContextoAsync(string uid,CancellationToken ct)=>repository.ContextoAsync(uid,ct);
    public Task<PosVentaResultado> RegistrarVentaAsync(NuevaPosVenta data,string uid,string username,string role,string? branch,string? ip,CancellationToken ct)=>repository.RegistrarVentaAsync(data,uid,username,role,branch,ip,ct);
    public Task<PosAnulacionVentaResultado> AnularVentaAsync(string ventaId,AnularPosVentaSolicitud solicitud,string uid,string username,string role,string? actorBranch,string? ip,CancellationToken ct)=>repository.AnularVentaAsync(ventaId,solicitud,uid,username,role,actorBranch,ip,ct);
    public Task<PosAutorizacionResultado> AutorizarExcepcionAsync(PosAutorizacionSolicitud? auth,string branch,string cashierUid,CancellationToken ct,string permisoRequerido)=>repository.AutorizarExcepcionAsync(auth,branch,cashierUid,ct,permisoRequerido);
    public Task<string> NombrePorNitAsync(string branch,string nit,CancellationToken ct)=>repository.NombrePorNitAsync(branch,nit,ct);
}
