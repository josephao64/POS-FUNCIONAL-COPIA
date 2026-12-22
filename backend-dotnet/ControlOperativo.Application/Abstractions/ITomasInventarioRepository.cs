using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Application.Abstractions;

public sealed record ActorInventario(string Uid, string Nombre, string Rol, string? SucursalId, string? Ip)
{
    // Contexto de la operación, independiente del rol y de los permisos del usuario.
    public bool DesdeBodegaCentral { get; init; }

    public void ValidarAmbitoTraslado(string origen, string destino)
    {
        if (DesdeBodegaCentral && origen != "Bodega" && destino != "Bodega")
            throw new InvalidOperationException("El traslado no corresponde a Bodega Central.");
    }

    public bool PedidoDesdePos { get; init; }
    /// <summary>Llave del equipo autorizado (cookie) desde el que se opera; se valida en backend.</summary>
    public string? EquipoLlave { get; init; }
}
public sealed record TomaInventarioDetalle(TomaInventario Toma, IReadOnlyList<TomaInventarioItem> Items);
/// <summary>
/// Línea de apertura. <c>Costo</c>: por presentación en empaques fijos y por unidad de control en la unidad base
/// o en empaques de contenido variable. <c>Importe</c>: alternativa con el valor total de la línea.
/// Sin ninguno de los dos, la línea queda pendiente de valorización.
/// </summary>
public sealed record CapturaInicial(string Producto, string Empaque, decimal Cantidad, string Contenido,
    decimal? Costo, string Lote, DateOnly? Vence, decimal? Importe = null);
public sealed record LineaInicial(string ProductoId, string Nombre, string Unidad, CapturaInicial Entrada,
    decimal FactorNominal, decimal Total, string Usuario);
public sealed record AperturaCentral(int Revision, IReadOnlyList<LineaInicial> Lineas)
{
    public const string Id = "INI-BODEGA-CENTRAL";
    public static bool EsInicial(TomaInventario t) => t.Id == Id && UbicacionInventario.EsBodega(t.SucursalId);
    /// <summary>Valor total conocido de la línea; null si está pendiente de valorización.</summary>
    public static decimal? Valor(LineaInicial x)
    {
        if (x.Entrada.Importe is decimal importe) return importe;
        if (x.Entrada.Costo is not decimal costo) return null;
        // Empaque variable (con contenido real): costo por unidad de control sobre el peso real.
        return string.IsNullOrWhiteSpace(x.Entrada.Contenido) ? costo * x.Entrada.Cantidad : costo * x.Total;
    }

    /// <summary>Costo por unidad de control de la línea, con la precisión interna de 6 decimales.</summary>
    public static decimal? CostoBase(LineaInicial x) =>
        Valor(x) is decimal valor && x.Total > 0m ? decimal.Round(valor / x.Total, 6, MidpointRounding.AwayFromZero) : null;

    /// <summary>Costo promedio de las líneas valorizadas; null si ninguna tiene costo.</summary>
    public static decimal? Promedio(IEnumerable<LineaInicial> filas)
    {
        var valorizadas = filas.Where(x => Valor(x).HasValue).ToArray();
        var cantidad = valorizadas.Sum(x => x.Total);
        return cantidad <= 0m ? null
            : decimal.Round(valorizadas.Sum(x => Valor(x)!.Value) / cantidad, 6, MidpointRounding.AwayFromZero);
    }

    public static decimal CantidadPendiente(IEnumerable<LineaInicial> filas) => filas.Where(x => !Valor(x).HasValue).Sum(x => x.Total);
}

public interface ITomasInventarioRepository
{
    Task AbrirInicialAsync(ActorInventario actor, CancellationToken ct);
    Task<AperturaCentral> LeerInicialAsync(ActorInventario actor, CancellationToken ct);
    Task GuardarInicialAsync(int revision, List<CapturaInicial> filas, int? quitar, ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyList<TomaInventario>> ListarAsync(string branch, ActorInventario actor, CancellationToken ct);
    Task<TomaInventarioDetalle> ObtenerAsync(string id, ActorInventario actor, CancellationToken ct);
    Task<string> CrearAsync(string branch, string nombre, string? categoria, ActorInventario actor, CancellationToken ct);
    Task IniciarAsync(string id, string itemId, ActorInventario actor, CancellationToken ct);
    Task<bool> ContarAsync(string id, string itemId, int revision, decimal contado, string? comentario, ActorInventario actor, CancellationToken ct);
    Task FinalizarAsync(string id, ActorInventario actor, CancellationToken ct, IReadOnlyDictionary<string, decimal?>? costos = null, int? revisionInicial = null);
}

public static class ReglasConteoInventario
{
    public static decimal Diferencia(decimal referencia, decimal contado)
    {
        if (contado < 0 || contado > 99999999999.999m || decimal.Round(contado, 3) != contado)
            throw new InvalidOperationException("Ingresa una cantidad no negativa con hasta tres decimales.");
        return contado - referencia;
    }
    public static decimal Aplicar(decimal actual, decimal diferencia)
    {
        var resultado = actual + diferencia;
        if (resultado < 0 || resultado > 99999999999.999m)
            throw new InvalidOperationException("La diferencia dejaría la existencia fuera del rango permitido. Recuenta el producto.");
        return resultado;
    }
    public static void Autorizar(string branch, ActorInventario actor)
    {
        var bodega = UbicacionInventario.EsBodega(branch);
        var autorizado = actor.Rol == "superadmin"
            || (bodega && actor.Rol == "inventario")
            || (!bodega && actor.Rol == "admin" && actor.SucursalId == branch);
        if (string.IsNullOrWhiteSpace(branch) || branch == "all" || string.IsNullOrWhiteSpace(actor.Uid) || !autorizado)
            throw new UnauthorizedAccessException("No tienes permiso para esta sucursal.");
    }
}
