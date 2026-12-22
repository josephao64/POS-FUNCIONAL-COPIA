namespace ControlOperativo.Domain.Entities;

public static class PedidoModalidad
{
    public const string Restaurante = "Restaurante";
    public const string PedidosYa = "PedidosYa";

    public static string ValidarOrigen(string? origen, bool esMesa)
    {
        var value = string.IsNullOrWhiteSpace(origen) ? Restaurante : origen;
        if (value is not (Restaurante or PedidosYa) || (esMesa && value == PedidosYa))
            throw new InvalidOperationException("El origen del pedido no es válido para esta modalidad.");
        return value;
    }

    // Recibe la forma efectiva, después de validar cualquier descuento de cortesía.
    public static void ValidarFormaPago(string? origen, string formaPago)
    {
        if (origen == PedidosYa && formaPago != PedidosYa && formaPago != ReglasDescuentosPos.FormaPagoCortesia)
            throw new InvalidOperationException("Los pedidos de PedidosYa deben cobrarse con el método PedidosYa.");
    }

    public static string Etiqueta(string? mesaCodigo, string? origen) =>
        !string.IsNullOrWhiteSpace(mesaCodigo) ? $"Mesa {mesaCodigo}"
        : origen == PedidosYa ? PedidosYa : "Pedido para llevar";

    public static string Clase(string? mesaCodigo, string? origen) =>
        !string.IsNullOrWhiteSpace(mesaCodigo) ? "mesa" : origen == PedidosYa ? "pedidosya" : "llevar";
}
