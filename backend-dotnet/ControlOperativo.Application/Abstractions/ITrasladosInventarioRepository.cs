using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Application.Abstractions;

public sealed record TrasladoFilaEntrada(string ProductoId, decimal Cantidad);
public sealed record TrasladoFilaRecepcion(string ProductoId, decimal CantidadRecibida);
public sealed record CrearTrasladoDatos(string OperacionId, string OrigenTipo, string? OrigenSucursalId,
    string DestinoTipo, string? DestinoSucursalId, string Motivo, IReadOnlyList<TrasladoFilaEntrada> Items);
public sealed record RegistrarEntradaBodegaDatos(string OperacionId, string Motivo, IReadOnlyList<TrasladoFilaEntrada> Items);
public sealed record TrasladoProductoOpcion(
    string Id,
    string Nombre,
    string Codigo,
    string Unidad,
    decimal Existencia,
    decimal CostoUnitario,
    IReadOnlyList<PresentacionEmpaqueFila>? Presentaciones = null);
public sealed record TrasladoHistorialFila(string Id, string Origen, string Destino, string Estado, string Motivo,
    string ResponsableDespacho, string ResponsableRecepcion, DateTime DespachadoAt, DateTime? RecibidoAt, int Productos);
public sealed record TrasladoDetalleItem(string ProductoId, string Producto, string Codigo, string Unidad, decimal Cantidad, decimal? CantidadRecibida,
    decimal OrigenAnterior, decimal OrigenPosterior, decimal? DestinoAnterior, decimal? DestinoPosterior);
public sealed record ExistenciaSucursalFila(string Producto, string Codigo, string Unidad, decimal Existencia);
public sealed record AlertaStockBodega(string Producto, string Codigo, string Unidad, decimal Existencia, decimal Minimo);
public sealed record MovimientoBodegaFila(string Producto, string Codigo, string Unidad, string Tipo, decimal Cantidad,
    decimal Anterior, decimal Posterior, string Motivo, string Responsable, DateTime FechaUtc);
public sealed record TrasladoDetalle(TrasladoHistorialFila Traslado, IReadOnlyList<TrasladoDetalleItem> Items);
public sealed record TrasladosInventarioContexto(IReadOnlyList<SucursalOpcion> Sucursales,
    IReadOnlyList<TrasladoHistorialFila> Historial, IReadOnlyList<TrasladoProductoOpcion> ProductosBodega,
    IReadOnlyList<MovimientoBodegaFila> MovimientosBodega, IReadOnlyList<AlertaStockBodega> AlertasStockBodega);

public interface ITrasladosInventarioRepository
{
    Task<TrasladosInventarioContexto> PrepararAsync(CancellationToken ct);
    Task<IReadOnlyList<TrasladoProductoOpcion>> BuscarProductosAsync(string origenTipo, string? origenSucursalId, string q, bool soloDisponibles, CancellationToken ct);
    Task<IReadOnlyList<ExistenciaSucursalFila>> ConsultarExistenciasSucursalAsync(string sucursalId, string q, CancellationToken ct);
    Task<string> DespacharAsync(CrearTrasladoDatos datos, ActorInventario actor, CancellationToken ct);
    Task<string> RegistrarEntradaBodegaAsync(RegistrarEntradaBodegaDatos datos, ActorInventario actor, CancellationToken ct);
    Task RecibirAsync(string id, IReadOnlyList<TrasladoFilaRecepcion> cantidades, ActorInventario actor, CancellationToken ct);
    Task<TrasladoDetalle?> ObtenerAsync(string id, CancellationToken ct);
}

public sealed class GestionarTrasladosInventario(ITrasladosInventarioRepository repo)
{
    public Task<TrasladosInventarioContexto> PrepararAsync(CancellationToken ct) => repo.PrepararAsync(ct);
    public Task<IReadOnlyList<TrasladoProductoOpcion>> BuscarProductosAsync(string origenTipo, string? origenSucursalId, string q, bool soloDisponibles, CancellationToken ct) => repo.BuscarProductosAsync(origenTipo, origenSucursalId, q, soloDisponibles, ct);
    public Task<IReadOnlyList<ExistenciaSucursalFila>> ConsultarExistenciasSucursalAsync(string sucursalId, string q, CancellationToken ct) => repo.ConsultarExistenciasSucursalAsync(sucursalId, q, ct);
    public Task<string> DespacharAsync(CrearTrasladoDatos datos, ActorInventario actor, CancellationToken ct) => repo.DespacharAsync(datos, actor, ct);
    public Task<string> RegistrarEntradaBodegaAsync(RegistrarEntradaBodegaDatos datos, ActorInventario actor, CancellationToken ct) => repo.RegistrarEntradaBodegaAsync(datos, actor, ct);
    public Task RecibirAsync(string id, IReadOnlyList<TrasladoFilaRecepcion> cantidades, ActorInventario actor, CancellationToken ct) => repo.RecibirAsync(id, cantidades, actor, ct);
    public Task<TrasladoDetalle?> ObtenerAsync(string id, CancellationToken ct) => repo.ObtenerAsync(id, ct);
}

public static class ReglasTrasladoInventario
{
    public const decimal Maximo = 99999999999.999m;
    public static void ValidarUbicaciones(string origenTipo, string? origen, string destinoTipo, string? destino)
    {
        if (origenTipo is not ("Bodega" or "Sucursal") || destinoTipo is not ("Bodega" or "Sucursal"))
            throw new InvalidOperationException("Selecciona ubicaciones válidas para el traslado.");
        if (origenTipo == destinoTipo && (origenTipo == "Bodega" || origen == destino))
            throw new InvalidOperationException("El origen y el destino deben ser diferentes.");
        if ((origenTipo == "Sucursal" && string.IsNullOrWhiteSpace(origen)) || (destinoTipo == "Sucursal" && string.IsNullOrWhiteSpace(destino)))
            throw new InvalidOperationException("Selecciona la sucursal de origen y destino.");
        if ((origenTipo == "Bodega" && origen is not null) || (destinoTipo == "Bodega" && destino is not null))
            throw new InvalidOperationException("La bodega central no puede llevar identificador de sucursal.");
    }
    public static void ValidarItems(IReadOnlyList<TrasladoFilaEntrada> items)
    {
        if (items.Count is < 1 or > 200) throw new InvalidOperationException("Agrega entre 1 y 200 productos al movimiento.");
        if (items.Any(x => string.IsNullOrWhiteSpace(x.ProductoId) || x.Cantidad <= 0 || x.Cantidad > Maximo || decimal.Round(x.Cantidad, 3) != x.Cantidad))
            throw new InvalidOperationException("Cada producto requiere una cantidad positiva con hasta tres decimales.");
        if (items.Select(x => x.ProductoId).Distinct(StringComparer.Ordinal).Count() != items.Count)
            throw new InvalidOperationException("No repitas productos en el mismo movimiento.");
    }
    public static void ValidarTexto(string operacionId, string motivo)
    {
        if (!Guid.TryParse(operacionId, out _)) throw new InvalidOperationException("La operación no es válida. Recarga el módulo e intenta de nuevo.");
        if (string.IsNullOrWhiteSpace(motivo) || motivo.Trim().Length > 300) throw new InvalidOperationException("Indica un motivo de hasta 300 caracteres.");
    }
    public static decimal Descontar(decimal existencia, decimal cantidad)
    {
        if (cantidad <= 0 || cantidad > existencia) throw new InvalidOperationException("La cantidad solicitada supera las existencias disponibles.");
        return existencia - cantidad;
    }
    public static decimal Acreditar(decimal existencia, decimal cantidad)
    {
        var result = existencia + cantidad;
        if (cantidad <= 0 || result > Maximo) throw new InvalidOperationException("La existencia resultante excede el rango permitido.");
        return result;
    }

    public static void ValidarRecepcion(IReadOnlyList<(string ProductoId, decimal Enviado, decimal Recibido)> items)
    {
        if (items.Count is < 1 or > 200 || items.Select(x => x.ProductoId).Distinct(StringComparer.Ordinal).Count() != items.Count)
            throw new InvalidOperationException("La recepción debe incluir una cantidad para cada producto del traslado.");
        if (items.Any(x => string.IsNullOrWhiteSpace(x.ProductoId) || x.Enviado <= 0 || x.Recibido < 0 || x.Recibido > x.Enviado || decimal.Round(x.Recibido, 3) != x.Recibido))
            throw new InvalidOperationException("La cantidad recibida debe estar entre cero y lo enviado, con hasta tres decimales.");
    }
}
