namespace ControlOperativo.Domain.Entities;

/// <summary>
/// Medios de pago con que el cajero registra compras, facturas y gastos durante su turno.
/// Solo <see cref="Efectivo"/> sale de la caja y reduce el efectivo esperado del cierre;
/// <see cref="Credito"/> genera una cuenta por pagar; Transferencia y Otro registran el pago sin tocar la caja.
/// </summary>
public static class MedioPagoTurno
{
    public const string Credito = "Crédito";
    public const string Transferencia = "Transferencia";
    public const string Efectivo = "Efectivo";
    public const string Otro = "Otro";
    public const int DetalleMaximo = 120;

    /// <summary>Opciones que ofrece la pantalla del turno, en orden.</summary>
    public static readonly IReadOnlyList<string> Turno = [Efectivo, Transferencia, Credito, Otro];

    /// <summary>Formas de pago de contado aceptadas (incluye las heredadas de las pantallas administrativas).</summary>
    public static readonly IReadOnlyList<string> Contado = [Efectivo, "Depósito", "Tarjeta", Transferencia, "Cheque", Otro];

    public static bool SaleDeCaja(string? formaPago) => formaPago == Efectivo;

    public static string Etiqueta(string? formaPago, string? detalle = null) => formaPago switch
    {
        Efectivo => "Efectivo desde caja",
        Transferencia => "Transferencia bancaria",
        Otro => string.IsNullOrWhiteSpace(detalle) ? "Otro medio" : $"Otro: {detalle.Trim()}",
        null or "" => Credito,
        _ => formaPago
    };

    /// <summary>Devuelve el detalle normalizado: obligatorio con "Otro" y vacío para los demás medios.</summary>
    public static string Detalle(string? formaPago, string? detalle)
    {
        if (formaPago != Otro) return "";
        var value = (detalle ?? "").Trim();
        if (value.Length == 0 || value.Length > DetalleMaximo)
            throw new InvalidOperationException($"Indica cómo se pagó (hasta {DetalleMaximo} caracteres) cuando eliges Otro medio de pago.");
        return value;
    }
}
