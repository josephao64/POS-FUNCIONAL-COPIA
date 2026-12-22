using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Infrastructure.Printing;

static class DescuentosPosChecks
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception($"FALLO DescuentosPosChecks: {message}");
        Console.WriteLine($"OK: {message}");
    }

    private static void AssertThrows<TException>(Action action, string message) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            Console.WriteLine($"OK: {message}");
            return;
        }
        throw new Exception($"FALLO DescuentosPosChecks (no lanzó {typeof(TException).Name}): {message}");
    }

    public static void Run()
    {
        // 1. Normalización y validación de dominio
        Assert(ReglasDescuentosPos.NormalizarCodigo("  cortesia-100 ") == "CORTESIA-100", "Código se normaliza a mayúsculas sin espacios extremos");
        AssertThrows<InvalidOperationException>(() => ReglasDescuentosPos.NormalizarCodigo("A"), "Código de 1 carácter es rechazado");
        AssertThrows<InvalidOperationException>(() => ReglasDescuentosPos.NormalizarCodigo("CON ESPACIO"), "Código con espacios es rechazado");
        AssertThrows<InvalidOperationException>(() => ReglasDescuentosPos.NormalizarNombre(" "), "Nombre vacío es rechazado");
        AssertThrows<InvalidOperationException>(() => ReglasDescuentosPos.ValidarPorcentaje(0m), "Porcentaje 0% es rechazado");
        AssertThrows<InvalidOperationException>(() => ReglasDescuentosPos.ValidarPorcentaje(-10m), "Porcentaje negativo es rechazado");
        AssertThrows<InvalidOperationException>(() => ReglasDescuentosPos.ValidarPorcentaje(100.01m), "Porcentaje mayor a 100% es rechazado");
        AssertThrows<InvalidOperationException>(() => ReglasDescuentosPos.ValidarPorcentaje(12.345m), "Porcentaje con más de 2 decimales es rechazado");

        // 2. Cálculo decimal y clasificación automática de Cortesía (100%)
        var parcial = ReglasDescuentosPos.Calcular(100.00m, 15m);
        Assert(parcial.Subtotal == 100.00m && parcial.MontoDescuento == 15.00m && parcial.TotalNeto == 85.00m && !parcial.EsCortesia,
            "Descuento parcial de 15% sobre Q 100.00 calcula Q 15.00 y total Q 85.00");

        var redondeo = ReglasDescuentosPos.Calcular(33.33m, 15m);
        Assert(redondeo.MontoDescuento == 5.00m && redondeo.TotalNeto == 28.33m && !redondeo.EsCortesia,
            "Redondeo decimal AwayFromZero en descuento parcial es exacto");

        var cortesia = ReglasDescuentosPos.Calcular(145.50m, 100m);
        Assert(cortesia.Subtotal == 145.50m && cortesia.MontoDescuento == 145.50m && cortesia.TotalNeto == 0.00m && cortesia.EsCortesia,
            "Descuento del 100% se clasifica automáticamente como Cortesía con total Q 0.00");

        AssertThrows<InvalidOperationException>(() => ReglasDescuentosPos.Calcular(0m, 10m), "Subtotal 0 es rechazado para descuento");

        // 3. Token firmado con expiración
        var protector = new HmacPosDescuentoTokenProtector();
        var token = protector.Protect("{\"codigo\":\"CORTESIA100\"}", TimeSpan.FromMinutes(5));
        Assert(protector.TryUnprotect(token, out var payload) && payload == "{\"codigo\":\"CORTESIA100\"}",
            "Token firmado de autorización de descuento se verifica correctamente");
        Assert(!protector.TryUnprotect(token + "X", out _), "Token alterado es rechazado");
        var expired = protector.Protect("{\"codigo\":\"OLD\"}", TimeSpan.FromSeconds(-5));
        Assert(!protector.TryUnprotect(expired, out _), "Token vencido es rechazado");

        // 4. Impresión térmica de ticket con descuento por código y cortesía por usuario
        var partialTicket = new ImpresionTicketVenta(
            "v-1", 101, "Sucursal Centro", "cajero1", "Cliente VIP", "CF",
            "Ticket", "Efectivo", 80.00m, 100.00m, 20.00m, DateTime.UtcNow,
            [new ImpresionVentaItem("Tacos al pastor", 2m, 50.00m, 100.00m)],
            Subtotal: 100.00m, DescuentoPorcentaje: 20m, DescuentoMonto: 20.00m, EsCortesia: false,
            DescuentoCodigo: "VIP20", DescuentoNombre: "Cliente frecuente", DescuentoAutorizadoPor: "");
        var partialLines = string.Join("\n", TicketPrinterService.BuildVentaLines(partialTicket));
        Assert(partialLines.Contains("Subtotal") && partialLines.Contains("Descuento (20%)") && partialLines.Contains("-Q 20.00")
            && partialLines.Contains("Codigo") && partialLines.Contains("VIP20") && !partialLines.Contains("Autorizo"),
            "Ticket térmico de descuento por código muestra código sin duplicar autorizador");

        var courtesyTicket = new ImpresionTicketVenta(
            "v-2", 102, "Sucursal Centro", "cajero1", "Invitado", "CF",
            "Ticket", "Cortesia", 0.00m, 0.00m, 0.00m, DateTime.UtcNow,
            [new ImpresionVentaItem("Quesadilla", 1m, 45.00m, 45.00m)],
            Subtotal: 45.00m, DescuentoPorcentaje: 100m, DescuentoMonto: 45.00m, EsCortesia: true,
            DescuentoCodigo: "", DescuentoNombre: "Cortesía gerencia", DescuentoAutorizadoPor: "jose");
        var courtesyLines = string.Join("\n", TicketPrinterService.BuildVentaLines(courtesyTicket));
        Assert(courtesyLines.Contains("Cortesia (100%)") && !courtesyLines.Contains("Codigo")
            && courtesyLines.Contains("Q 0.00") && courtesyLines.Contains("Autorizo") && courtesyLines.Contains("jose")
            && courtesyLines.Contains("Forma de pago") && courtesyLines.Contains("Cortesia"),
            "Ticket térmico de cortesía por usuario muestra solo el nombre de quien autorizó sin exponer código");
    }
}
