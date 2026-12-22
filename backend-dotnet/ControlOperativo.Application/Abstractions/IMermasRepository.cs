using System.Globalization;
using System.Text;
using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Application.Abstractions;

public sealed record ProductoMermaOpcion(string Id, string Nombre, string Unidad, decimal Existencia);
public sealed record LoteMermaOpcion(string Id, string Codigo, DateOnly? Vencimiento, decimal Disponible);
public sealed record DetalleProductoMerma(ProductoMermaOpcion Producto, IReadOnlyList<LoteMermaOpcion> Lotes, decimal SinLote);
public sealed record RegistrarMermaDatos(string UbicacionId, string ProductoId, decimal Cantidad, string Unidad,
    string Motivo, string OperacionId, string? LoteId = null);
public sealed record MermaResultado(InventarioMerma Merma, bool Duplicado);
public sealed record HistorialMermas(IReadOnlyList<InventarioMerma> Filas, int Total, int Pagina);

public interface IMermasRepository
{
    Task<IReadOnlyList<SucursalOpcion>> UbicacionesAsync(ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyList<ProductoMermaOpcion>> BuscarAsync(string ubicacion, string consulta, ActorInventario actor, CancellationToken ct);
    Task<DetalleProductoMerma> ProductoAsync(string ubicacion, string producto, ActorInventario actor, CancellationToken ct);
    Task<MermaResultado> RegistrarAsync(RegistrarMermaDatos datos, ActorInventario actor, CancellationToken ct);
    Task<HistorialMermas> HistorialAsync(string ubicacion, int pagina, ActorInventario actor, CancellationToken ct);
}

public static class ReglasMerma
{
    public const int TamanoPagina = 25;
    public static void Autorizar(string ubicacion, ActorInventario actor)
    {
        if (string.IsNullOrWhiteSpace(actor.Uid) || actor.Rol is not ("superadmin" or "encargado" or "produccion" or "inventario"))
            throw new UnauthorizedAccessException("No tienes permiso para registrar ni consultar mermas.");
        if (string.IsNullOrWhiteSpace(ubicacion) || ubicacion == "all")
            throw new InvalidOperationException("Selecciona una ubicación para registrar o consultar mermas.");
        if (actor.Rol == "inventario" && !UbicacionInventario.EsBodega(ubicacion)
            || actor.Rol is "encargado" or "produccion" && (ubicacion != actor.SucursalId || UbicacionInventario.EsBodega(ubicacion)))
            throw new UnauthorizedAccessException("Solo puedes registrar y consultar mermas en tu ubicación autorizada.");
    }

    public static bool AdmiteDecimales(string unidad)
    {
        var normal = string.Concat(unidad.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
            .Trim().ToUpperInvariant().Replace(".", "");
        return normal is "KG" or "KGS" or "KILOGRAMO" or "KILOGRAMOS" or "G" or "GR" or "GRS" or "GRAMO" or "GRAMOS"
            or "LB" or "LBS" or "LIBRA" or "LIBRAS" or "OZ" or "ONZA" or "ONZAS"
            or "L" or "LT" or "LTS" or "LITRO" or "LITROS" or "ML" or "MILILITRO" or "MILILITROS"
            or "GAL" or "GALON" or "GALONES";
    }

    public static void ValidarCantidad(decimal cantidad, string unidad)
    {
        ReglasAjusteInventario.CalcularDelta("Salida", cantidad);
        if (!AdmiteDecimales(unidad) && decimal.Truncate(cantidad) != cantidad)
            throw new InvalidOperationException($"La unidad «{unidad}» requiere una cantidad entera.");
    }
}
