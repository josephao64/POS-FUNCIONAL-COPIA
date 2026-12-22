namespace ControlOperativo.Domain.Entities;

public static class UbicacionInventario
{
    public const string BodegaCentralId = "BODEGA-CENTRAL";
    public const string BodegaCentralNombre = "Bodega central";

    public static bool EsBodega(string? ubicacionId) => string.Equals(ubicacionId, BodegaCentralId, StringComparison.Ordinal);
}
