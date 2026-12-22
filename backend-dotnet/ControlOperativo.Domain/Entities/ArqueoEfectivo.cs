namespace ControlOperativo.Domain.Entities;

public sealed record DenominacionEfectivo(string Tipo, decimal Valor, int Cantidad);

public static class ArqueoEfectivo
{
    private static readonly decimal[] BilletesPermitidos = [200m, 100m, 50m, 20m, 10m, 5m];
    private static readonly decimal[] MonedasPermitidas = [1m, 0.50m, 0.25m, 0.10m, 0.05m];
    public static IReadOnlyList<DenominacionEfectivo> DenominacionesBase =>
    [.. BilletesPermitidos.Select(v => new DenominacionEfectivo("Billete", v, 0)),
     .. MonedasPermitidas.Select(v => new DenominacionEfectivo("Moneda", v, 0))];

    public static decimal Total(IReadOnlyList<DenominacionEfectivo>? detalle, IReadOnlyCollection<(string Tipo, decimal Valor)>? permitidas = null)
    {
        if (detalle is null || detalle.Count == 0 || detalle.Count > 12)
            throw new InvalidOperationException("Registra el arqueo de billetes y monedas.");
        var allowedDenominations = permitidas ?? DenominacionesBase.Select(x => (x.Tipo, x.Valor)).ToArray();
        var seen = new HashSet<(string, decimal)>();
        foreach (var item in detalle)
        {
            if (item is null) throw new InvalidOperationException("Revisa las denominaciones del arqueo.");
            if (!allowedDenominations.Contains((item.Tipo, item.Valor)) || item.Cantidad < 0 || item.Cantidad > 1000000 || !seen.Add((item.Tipo, item.Valor)))
                throw new InvalidOperationException("Revisa las denominaciones y cantidades del arqueo.");
        }
        return decimal.Round(detalle.Sum(x => x.Valor * x.Cantidad), 2, MidpointRounding.AwayFromZero);
    }
}
