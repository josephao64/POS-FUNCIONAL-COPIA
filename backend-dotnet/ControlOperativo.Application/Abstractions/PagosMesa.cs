namespace ControlOperativo.Application.Abstractions;

public sealed record DescuentoMesaSnapshot(string Id, PosDescuentoVerificado Descuento,
    Dictionary<long, decimal> Cantidades, Dictionary<long, decimal> PagadasIniciales);

public static class PagosMesa
{
    public static decimal Dinero(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    public static decimal CantidadDescontable(DescuentoMesaSnapshot? snapshot, long id, decimal pagada, decimal disponible)
    {
        if (snapshot is null || !snapshot.Cantidades.TryGetValue(id, out var scope)) return 0m;
        var used = Math.Max(0m, pagada - snapshot.PagadasIniciales.GetValueOrDefault(id));
        return Math.Max(0m, Math.Min(disponible, scope - used));
    }

    // Redondear sobre las cantidades acumuladas conserva el total de una línea dividida.
    public static decimal Importe(decimal precio, decimal pagada, decimal cantidad) =>
        Dinero(precio * (pagada + cantidad)) - Dinero(precio * pagada);

    public static decimal Descuento(decimal acumulado, decimal nuevo, decimal porcentaje) =>
        Dinero((acumulado + nuevo) * porcentaje / 100m) - Dinero(acumulado * porcentaje / 100m);
}
