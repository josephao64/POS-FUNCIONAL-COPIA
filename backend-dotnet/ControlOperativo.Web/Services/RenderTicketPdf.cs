using System.Globalization;
using ControlOperativo.Application.Abstractions;
using SkiaSharp;

namespace ControlOperativo.Web.Services;

internal static class RenderTicketPdf
{
    internal static byte[] Crear(ImpresionTicketVenta ticket)
    {
        var culture = CultureInfo.GetCultureInfo("es-GT");
        string Q(decimal amount) => "Q " + amount.ToString("N2", culture);
        var modalidad = string.IsNullOrWhiteSpace(ticket.ModalidadPedido)
            ? ControlOperativo.Domain.Entities.PedidoModalidad.Etiqueta(ticket.MesaCodigo, null)
            : ticket.ModalidadPedido;
        var modalidadColor = SKColor.Parse(modalidad == "PedidosYa" ? "#6b21a8"
            : !string.IsNullOrWhiteSpace(ticket.MesaCodigo) ? "#1e40af" : "#17605b");
        var lines = new List<string>
        {
            ticket.Sucursal,
            $"Ticket #{ticket.Numero}",
            modalidad,
            ticket.FechaComprobante,
            $"Cajero: {ticket.Cajero}",
            ticket.TipoComprobante == "FEL" ? "Registro de venta · FEL" : "Comprobante de venta",
            ""
        };

        foreach (var item in ticket.Items)
        {
            lines.Add(item.Producto);
            if (!string.IsNullOrWhiteSpace(item.ComplementoNombre))
                lines.Add($"  {item.ComplementoNombre}");
            lines.Add($"{item.Cantidad.ToString("0.###", culture)} × {Q(item.PrecioUnitario)}   {Q(item.Subtotal)}");
        }
        lines.Add("");
        if (ticket.DescuentoPorcentaje > 0m)
        {
            var subtotal = ticket.Subtotal > 0m ? ticket.Subtotal : ticket.Total + ticket.DescuentoMonto;
            lines.Add($"Subtotal: {Q(subtotal)}");
            lines.Add(ticket.EsCortesia
                ? $"Cortesía (100%): -{Q(ticket.DescuentoMonto)}"
                : $"Descuento ({ticket.DescuentoPorcentaje:0.##}%): -{Q(ticket.DescuentoMonto)}");
            if (!string.IsNullOrWhiteSpace(ticket.DescuentoCodigo))
                lines.Add($"Código: {ticket.DescuentoCodigo}");
            if (!string.IsNullOrWhiteSpace(ticket.DescuentoAutorizadoPor))
                lines.Add($"Autorizó: {ticket.DescuentoAutorizadoPor}");
        }
        var formaPagoLabel = string.Equals(ticket.FormaPago, "Cortesia", StringComparison.OrdinalIgnoreCase) ? "Cortesía" : ticket.FormaPago;
        lines.AddRange([$"Total: {Q(ticket.Total)}", $"Forma de pago: {formaPagoLabel}"]);
        if (ticket.FormaPago == "Efectivo")
            lines.AddRange([$"Recibido: {Q(ticket.Recibido)}", $"Vuelto: {Q(ticket.Cambio)}"]);

        using var stream = new MemoryStream();
        using var document = SKDocument.CreatePdf(stream);
        using var typeface = SKTypeface.FromFamilyName("DejaVu Sans");
        using var font = new SKFont(typeface, 9);
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        const int width = 227; // Rollo térmico de 80 mm en puntos PDF.
        const int margin = 10;
        const int lineHeight = 13;
        var wrapped = new List<(string Texto, bool EsModalidad)>();
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            var esModalidad = lineIndex == 2;
            var remaining = line.Replace('\r', ' ').Replace('\n', ' ');
            while (font.MeasureText(remaining) > width - 2 * margin)
            {
                var fit = remaining.Length - 1;
                while (fit > 1 && font.MeasureText(remaining[..fit]) > width - 2 * margin)
                    fit--;
                var space = remaining.LastIndexOf(' ', fit - 1);
                if (space > 0) fit = space;
                wrapped.Add((remaining[..fit], esModalidad));
                remaining = remaining[fit..].TrimStart();
            }
            wrapped.Add((remaining, esModalidad));
        }
        foreach (var page in wrapped.Chunk(55))
        {
            var canvas = document.BeginPage(width, margin * 2 + lineHeight * page.Length);
            for (var row = 0; row < page.Length; row++)
            {
                paint.Color = page[row].EsModalidad ? modalidadColor : SKColors.Black;
                canvas.DrawText(page[row].Texto, margin, margin + lineHeight * (row + 1) - 3, SKTextAlign.Left, font, paint);
            }
            document.EndPage();
        }
        document.Close();
        return stream.ToArray();
    }
}
