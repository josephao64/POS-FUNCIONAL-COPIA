using System.Text.RegularExpressions;

namespace ControlOperativo.Domain.Entities;

public sealed class PosDescuento
{
    public string Id { get; set; } = "";
    public string? SucursalId { get; set; }
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public decimal Porcentaje { get; set; }
    public bool Activo { get; set; } = true;
    public bool AplicaTodosAdmins { get; set; }
    public bool PermiteCodigo { get; set; } = true;
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class PosDescuentoUsuario
{
    public string DescuentoId { get; set; } = "";
    public string UsuarioUid { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public readonly record struct CalculoDescuentoPos(
    decimal Subtotal,
    decimal Porcentaje,
    decimal MontoDescuento,
    decimal TotalNeto,
    bool EsCortesia);

public static partial class ReglasDescuentosPos
{
    public const string FormaPagoCortesia = "Cortesia";

    public static string NormalizarCodigo(string? codigo)
    {
        var limpio = (codigo ?? "").Trim().ToUpperInvariant();
        if (limpio.Length is < 2 or > 32)
            throw new InvalidOperationException("El código del descuento debe tener entre 2 y 32 caracteres.");
        if (!CodigoValidoRegex().IsMatch(limpio))
            throw new InvalidOperationException("El código del descuento solo admite letras, números, guion y guion bajo (sin espacios).");
        return limpio;
    }

    public static string NormalizarNombre(string? nombre)
    {
        var limpio = (nombre ?? "").Trim();
        if (limpio.Length is < 2 or > 100)
            throw new InvalidOperationException("El nombre del descuento debe tener entre 2 y 100 caracteres.");
        return limpio;
    }

    public static decimal ValidarPorcentaje(decimal porcentaje)
    {
        if (porcentaje <= 0m || porcentaje > 100m)
            throw new InvalidOperationException("El porcentaje de descuento debe ser mayor a 0% y como máximo 100%.");
        var redondeado = decimal.Round(porcentaje, 2, MidpointRounding.AwayFromZero);
        if (redondeado != porcentaje)
            throw new InvalidOperationException("El porcentaje de descuento admite hasta dos decimales.");
        return redondeado;
    }

    public static string NormalizarMotivo(string? motivo)
    {
        var limpio = (motivo ?? "").Trim();
        if (limpio.Length > 300)
            throw new InvalidOperationException("El motivo del descuento admite hasta 300 caracteres.");
        return limpio;
    }

    public static bool EsCortesia(decimal porcentaje)
        => decimal.Round(porcentaje, 2, MidpointRounding.AwayFromZero) >= 100m;

    public static CalculoDescuentoPos Calcular(decimal subtotal, decimal porcentaje)
    {
        var sub = decimal.Round(Math.Max(0m, subtotal), 2, MidpointRounding.AwayFromZero);
        if (sub <= 0m)
            throw new InvalidOperationException("El subtotal de la orden debe ser mayor que cero para aplicar un descuento.");

        var pct = ValidarPorcentaje(porcentaje);
        if (EsCortesia(pct))
            return new CalculoDescuentoPos(sub, 100m, sub, 0m, true);

        var monto = decimal.Round(sub * pct / 100m, 2, MidpointRounding.AwayFromZero);
        if (monto > sub) monto = sub;
        var neto = decimal.Round(sub - monto, 2, MidpointRounding.AwayFromZero);
        var cortesia = neto <= 0m;
        return new CalculoDescuentoPos(sub, pct, cortesia ? sub : monto, cortesia ? 0m : neto, cortesia);
    }

    [GeneratedRegex("^[A-Z0-9_-]{2,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodigoValidoRegex();
}
