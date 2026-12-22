using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Application.Abstractions;

public sealed record IngredienteRecetaItem(string ProductoId,string Nombre,string Unidad,decimal Cantidad,bool EsOpcional=false,string ModalidadConsumo=RecetaReglas.ModalidadInsumo,string? DestinoCombo=null);
public sealed record RecetaItem(string Id,string ProductoId,string Producto,string Unidad,decimal Rendimiento,string ModoConsumo,bool Activa,int Version,
    IReadOnlyList<string> Pendientes,IReadOnlyList<IngredienteRecetaItem> Ingredientes,string Preparacion="",bool EsSubreceta=false,string Codigo="",string Nombre="");
public sealed record IngredienteRecetaEntrada(string ProductoId,decimal Cantidad,bool EsOpcional=false,string ModalidadConsumo=RecetaReglas.ModalidadInsumo,string? DestinoCombo=null);
public sealed record GuardarReceta(string ProductoId,decimal Rendimiento,string ModoConsumo,bool Activa,IReadOnlyList<string> Pendientes,
    IReadOnlyList<IngredienteRecetaEntrada> Ingredientes,string? Preparacion=null,bool EsSubreceta=false,string? NombreSubreceta=null,string? UnidadSubreceta=null,
    bool DesdeCatalogoRecetas=false,string? RecetaId=null,string? NombreReceta=null,string? CodigoReceta=null);
public sealed record OrdenProduccionItem(string Id,string SucursalId,string ProductoId,string Producto,decimal CantidadPlaneada,
    decimal? CantidadProducida,string Estado,string Observacion,DateTime CreatedAt,
    DetalleProduccion? Detalle = null);
public sealed record NuevaOrdenProduccion(string SucursalId,string RecetaId,decimal Cantidad,string Observacion,Guid? OperacionId = null);
public sealed record IngredienteProduccion(string ProductoId, string Nombre, string Unidad, decimal CantidadSugerida);
public sealed record ConsumoProduccion(string ProductoId, decimal Cantidad);
public sealed record CierreProduccion(decimal Cantidad, string Observacion, IReadOnlyList<ConsumoProduccion> Consumos,
    decimal Merma, string UnidadMerma, string MotivoMerma, DateOnly? FechaVencimiento = null);
public sealed record LoteProduccionConsumido(string Id, string Codigo, decimal Cantidad, decimal CostoUnitario);
public sealed record ConsumoProduccionValorizado(string ProductoId, string Nombre, decimal Cantidad, decimal CostoUnitario,
    IReadOnlyList<LoteProduccionConsumido>? Lotes = null);
public sealed record DetalleProduccion(int VersionReceta, string Unidad, IReadOnlyList<IngredienteProduccion> Ingredientes,
    IReadOnlyList<ConsumoProduccionValorizado> Consumos, decimal? CostoTotal, decimal? CostoUnitario,
    decimal Merma, string UnidadMerma, string MotivoMerma, string? LoteElaborado = null, DateOnly? FechaVencimiento = null);

public interface IRecetasRepository
{
    Task<IReadOnlyList<RecetaItem>> ListarAsync(CancellationToken ct);
    Task<RecetaItem?> ObtenerAsync(string id,CancellationToken ct);
    Task GuardarAsync(GuardarReceta receta,string actorUid,string actorNombre,string rol,string? ip,CancellationToken ct);
    Task<string> AsignarProductoAsync(string recetaId,string? productoId,bool duplicarSiAsignada,string actorUid,string actorNombre,string rol,string? ip,CancellationToken ct,string? recetaAnteriorId=null);
    Task<IReadOnlyList<OrdenProduccionItem>> ListarOrdenesAsync(string sucursalId,CancellationToken ct);
    Task CrearOrdenAsync(NuevaOrdenProduccion orden,string actorUid,string actorNombre,string rol,string? ip,CancellationToken ct);
    Task<OrdenProduccionItem> PrepararLoteAsync(NuevaOrdenProduccion orden,string actorUid,string actorNombre,string rol,string? ip,CancellationToken ct);
    Task CompletarOrdenAsync(string id,string sucursalId,decimal cantidad,string observacion,string actorUid,string actorNombre,string rol,string? ip,CancellationToken ct);
    Task CompletarOrdenAsync(string id, string sucursalId, CierreProduccion cierre, string uid, string nombre, string rol, string? ip, CancellationToken ct) =>
        throw new NotSupportedException();
}

public sealed class GestionarRecetas(IRecetasRepository repository)
{
    public Task<IReadOnlyList<RecetaItem>> ListarAsync(CancellationToken ct)=>repository.ListarAsync(ct);
    public Task<RecetaItem?> ObtenerAsync(string id,CancellationToken ct)=>repository.ObtenerAsync(id,ct);
    public Task GuardarAsync(GuardarReceta receta,string uid,string nombre,string rol,string? ip,CancellationToken ct)=>repository.GuardarAsync(receta,uid,nombre,rol,ip,ct);
    public Task<string> AsignarProductoAsync(string recetaId,string? productoId,bool duplicarSiAsignada,string uid,string nombre,string rol,string? ip,CancellationToken ct,string? recetaAnteriorId=null)=>repository.AsignarProductoAsync(recetaId,productoId,duplicarSiAsignada,uid,nombre,rol,ip,ct,recetaAnteriorId);
    public Task<IReadOnlyList<OrdenProduccionItem>> ListarOrdenesAsync(string sucursal,CancellationToken ct)=>repository.ListarOrdenesAsync(sucursal,ct);
    public Task CrearOrdenAsync(NuevaOrdenProduccion orden,string uid,string nombre,string rol,string? ip,CancellationToken ct)=>repository.CrearOrdenAsync(orden,uid,nombre,rol,ip,ct);
    public Task<OrdenProduccionItem> PrepararLoteAsync(NuevaOrdenProduccion orden,string uid,string nombre,string rol,string? ip,CancellationToken ct)=>repository.PrepararLoteAsync(orden,uid,nombre,rol,ip,ct);
    public Task CompletarOrdenAsync(string id,string sucursal,decimal cantidad,string observacion,string uid,string nombre,string rol,string? ip,CancellationToken ct)=>repository.CompletarOrdenAsync(id,sucursal,cantidad,observacion,uid,nombre,rol,ip,ct);
    public Task CompletarOrdenAsync(string id, string sucursal, CierreProduccion cierre, string uid, string nombre, string rol, string? ip, CancellationToken ct) =>
        repository.CompletarOrdenAsync(id, sucursal, cierre, uid, nombre, rol, ip, ct);
}
