using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Infrastructure.Printing;

public sealed class TicketPrinterService : ITicketPrinterService
{
    private const int LineWidth = 42;
    public const string TipoPrecuenta = "PRECUENTA";
    private static readonly CultureInfo GtCulture = CultureInfo.GetCultureInfo("es-GT");
    private static readonly TimeZoneInfo GtZone = ResolveGuatemalaZone();
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> TcpPrintLocks = new(StringComparer.OrdinalIgnoreCase);

    static TicketPrinterService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public bool SoportaImpresionDirectaWindows => OperatingSystem.IsWindows();

    public IReadOnlyList<string> ListarImpresorasDisponibles()
    {
        if (OperatingSystem.IsWindows())
            return ListWindowsPrinters();

        return ListCupsPrinters();
    }

    public Task<ImpresionResultado> ImprimirComandaAsync(ImpresionTicketComanda comanda, string impresora, string modo, CancellationToken ct)
    {
        var lines = BuildComandaLines(comanda);
        return DispatchAsync($"Comanda #{comanda.Numero}", lines, impresora, modo, ct);
    }

    public Task<ImpresionResultado> ImprimirVentaAsync(ImpresionTicketVenta venta, string impresora, string modo, CancellationToken ct)
    {
        var lines = BuildVentaLines(venta);
        return DispatchAsync($"Ticket #{venta.Numero}", lines, impresora, modo, ct);
    }

    public Task<ImpresionResultado> ImprimirPruebaAsync(string tipo, string sucursal, string impresora, string modo, CancellationToken ct)
    {
        var isKitchen = string.Equals(tipo, "cocina", StringComparison.OrdinalIgnoreCase)
            || (tipo?.StartsWith("cocina:", StringComparison.OrdinalIgnoreCase) ?? false);
        var areaName = (tipo?.StartsWith("cocina:", StringComparison.OrdinalIgnoreCase) ?? false)
            ? tipo[7..].Trim()
            : "";
        var lines = isKitchen
            ? BuildComandaLines(new ImpresionTicketComanda(
                "prueba", 999, sucursal, "admin", "Prueba de impresión", "Sin cebolla · Prueba de timbre/ticket",
                DateTime.UtcNow,
                [new ImpresionComandaItem("Tacos al Pastor (Prueba)", 2m, "Bien dorados",
                    [new ImpresionComandaIngrediente("Cebolla", 1, "porción", true), new ImpresionComandaIngrediente("Cilantro", 1, "porción", false)],
                    "Servir con limón y salsa verde.")],
                AreaNombre: areaName))
            : BuildVentaLines(new ImpresionTicketVenta(
                "prueba", 999, sucursal, "caja", "Consumidor final", "CF", "Ticket", "Efectivo",
                50m, 100m, 50m, DateTime.UtcNow,
                [new ImpresionVentaItem("Producto de prueba 80mm", 2m, 25m, 50m)]));
        return DispatchAsync(isKitchen ? (string.IsNullOrWhiteSpace(areaName) ? "Prueba comanda cocina" : $"Prueba comanda {areaName}") : "Prueba ticket venta", lines, impresora, modo, ct);
    }

    public static IReadOnlyList<string> BuildComandaLines(ImpresionTicketComanda comanda)
    {
        var lines = new List<string>();
        var localTime = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(comanda.CreadoAt, DateTimeKind.Utc), GtZone);
        var areaClean = (comanda.AreaNombre ?? "").Trim();
        var heading = string.IsNullOrEmpty(areaClean) || string.Equals(areaClean, "Cocina", StringComparison.OrdinalIgnoreCase)
            ? "COMANDA DE COCINA"
            : $"COMANDA · {areaClean.ToUpperInvariant()}";
        lines.AddRange(Wrap(Center(heading)));
        if (!string.IsNullOrWhiteSpace(comanda.Sucursal))
            lines.AddRange(Wrap(Center(comanda.Sucursal)));
        lines.Add(Separator('='));
        lines.AddRange(Wrap(Center((string.IsNullOrWhiteSpace(comanda.ModalidadPedido)
            ? PedidoModalidad.Etiqueta(comanda.MesaCodigo, null) : comanda.ModalidadPedido).ToUpperInvariant())));
        if (!string.IsNullOrWhiteSpace(comanda.MesaCodigo))
        {
            var mesaLabel = string.IsNullOrWhiteSpace(comanda.MesaNombre) ? comanda.MesaCodigo : $"{comanda.MesaCodigo} · {comanda.MesaNombre}";
            lines.AddRange(Wrap($"MESA: {mesaLabel}"));
            var sendMeta = comanda.CuentaNumero.HasValue
                ? $"CUENTA #{comanda.CuentaNumero}" + (comanda.NumeroEnvio.HasValue ? $" · ENVIO #{comanda.NumeroEnvio}" : "")
                : $"PEDIDO #{comanda.Numero}";
            lines.Add(sendMeta);
        }
        else
        {
            lines.Add($"PEDIDO #{comanda.Numero}");
        }
        lines.Add($"Fecha: {localTime:dd/MM/yyyy HH:mm}");
        if (!string.IsNullOrWhiteSpace(comanda.Cajero))
            lines.Add($"Cajero: {comanda.Cajero}");
        if (!string.IsNullOrWhiteSpace(comanda.Cliente))
            lines.AddRange(Wrap($"Cliente: {comanda.Cliente}"));
        if (!string.IsNullOrWhiteSpace(comanda.AvisoMesa))
        {
            lines.Add(Separator('-'));
            lines.AddRange(Wrap($"AVISO: {comanda.AvisoMesa}"));
        }
        if (!string.IsNullOrWhiteSpace(comanda.Nota))
        {
            lines.Add(Separator('-'));
            lines.AddRange(Wrap($"NOTA: {comanda.Nota}"));
        }
        lines.Add(Separator('='));

        foreach (var item in comanda.Items)
        {
            var qty = item.Cantidad % 1m == 0 ? ((long)item.Cantidad).ToString(GtCulture) : item.Cantidad.ToString("0.###", GtCulture);
            lines.AddRange(Wrap(item.Cancelado ? $"[CANCELADO] {qty}x {item.Nombre}" : $"{qty}x {item.Nombre}"));
            if (!string.IsNullOrWhiteSpace(item.Observaciones))
                lines.AddRange(Wrap($"   Obs: {item.Observaciones}"));
            foreach (var ing in item.Ingredientes.Where(x => x.Excluido))
                lines.AddRange(Wrap($"   ** SIN {ing.Nombre.ToUpperInvariant()} **"));
            foreach (var ing in item.Ingredientes.Where(x => !x.Excluido))
            {
                var iq = ing.Cantidad % 1m == 0 ? ((long)ing.Cantidad).ToString(GtCulture) : ing.Cantidad.ToString("0.###", GtCulture);
                lines.AddRange(Wrap($"   - {iq} {ing.Unidad} {ing.Nombre}"));
            }
            if (!string.IsNullOrWhiteSpace(item.Preparacion))
                lines.AddRange(Wrap($"   Prep: {item.Preparacion}"));
            lines.Add(Separator('-'));
        }
        return lines;
    }

    public static IReadOnlyList<string> BuildVentaLines(ImpresionTicketVenta venta)
    {
        var lines = new List<string>();
        var isFel = string.Equals(venta.TipoComprobante, "FEL", StringComparison.OrdinalIgnoreCase);
        // Precuenta: detalle de una cuenta abierta que todavía no se cobra. No es un comprobante de pago.
        var isUnpaid = string.Equals(venta.TipoComprobante, TipoPrecuenta, StringComparison.OrdinalIgnoreCase);
        var title = isFel
            ? (venta.DatosFel?.RazonSocial is { Length: > 0 } rs ? rs : venta.DatosFel?.NombreComercial is { Length: > 0 } nc ? nc : venta.Sucursal)
            : venta.Sucursal;

        lines.AddRange(Wrap(Center(title)));
        lines.Add(Center(isFel ? "FEL PENDIENTE · INFILE" : isUnpaid ? "CUENTA NO PAGADA" : "COMPROBANTE DE VENTA"));
        if (isUnpaid) lines.Add(Center("*** NO PAGADO ***"));
        lines.Add(Separator('-'));
        lines.Add(Columns(isFel ? "Venta interna" : isUnpaid ? "Cuenta" : "Ticket", $"#{venta.Numero}"));
        lines.Add(Columns("Fecha", venta.FechaComprobante));
        lines.AddRange(Wrap(Center((string.IsNullOrWhiteSpace(venta.ModalidadPedido)
            ? PedidoModalidad.Etiqueta(venta.MesaCodigo, venta.FormaPago) : venta.ModalidadPedido).ToUpperInvariant())));
        if (!string.IsNullOrWhiteSpace(venta.MesaCodigo))
        {
            var mesaLabel = string.IsNullOrWhiteSpace(venta.MesaNombre) ? venta.MesaCodigo : $"{venta.MesaCodigo} · {venta.MesaNombre}";
            lines.Add(Columns("Mesa", mesaLabel));
        }
        if (!string.IsNullOrWhiteSpace(venta.Cajero))
            lines.Add(Columns("Cajero", venta.Cajero));

        if (isFel)
        {
            lines.Add(Columns("Emisor NIT", venta.DatosFel?.Nit is { Length: > 0 } n ? n : "Pendiente"));
            lines.Add(Columns("NIT receptor", string.IsNullOrWhiteSpace(venta.Nit) ? "CF" : venta.Nit));
            lines.AddRange(Wrap($"Cliente: {(string.IsNullOrWhiteSpace(venta.Cliente) ? "Consumidor final" : venta.Cliente)}"));
        }
        else if (!string.IsNullOrWhiteSpace(venta.Cliente))
        {
            lines.AddRange(Wrap($"Cliente: {venta.Cliente}"));
        }

        lines.Add(Separator('-'));
        foreach (var item in venta.Items)
        {
            var qty = item.Cantidad % 1m == 0 ? ((long)item.Cantidad).ToString(GtCulture) : item.Cantidad.ToString("0.###", GtCulture);
            lines.AddRange(Wrap(item.Producto));
            if (!string.IsNullOrWhiteSpace(item.ComplementoNombre))
                lines.AddRange(Wrap($"Complemento: {qty} x {item.ComplementoNombre}"));
            lines.Add(Columns($"  {qty} x Q {item.PrecioUnitario:0.00}", $"Q {item.Subtotal:0.00}"));
        }
        lines.Add(Separator('='));
        if (venta.DescuentoPorcentaje > 0m)
        {
            var subtotal = venta.Subtotal > 0m ? venta.Subtotal : venta.Total + venta.DescuentoMonto;
            lines.Add(Columns("Subtotal", $"Q {subtotal:0.00}"));
            var descLabel = venta.EsCortesia
                ? "Cortesia (100%)"
                : $"Descuento ({venta.DescuentoPorcentaje:0.##}%)";
            lines.Add(Columns(descLabel, $"-Q {venta.DescuentoMonto:0.00}"));
            if (!string.IsNullOrWhiteSpace(venta.DescuentoCodigo))
                lines.Add(Columns("Codigo", venta.DescuentoCodigo));
            if (!string.IsNullOrWhiteSpace(venta.DescuentoAutorizadoPor))
                lines.Add(Columns("Autorizo", venta.DescuentoAutorizadoPor));
        }
        lines.Add(Columns("TOTAL", $"Q {venta.Total:0.00}"));
        if (isUnpaid)
        {
            lines.Add(Separator('-'));
            lines.Add(Center("*** NO PAGADO ***"));
            lines.Add(Center("Este documento no es comprobante de pago"));
            return lines;
        }
        var paymentLabel = string.Equals(venta.FormaPago, "Cortesia", StringComparison.OrdinalIgnoreCase) ? "Cortesia" : venta.FormaPago;
        lines.Add(Columns("Forma de pago", paymentLabel));
        if (string.Equals(venta.FormaPago, "Efectivo", StringComparison.OrdinalIgnoreCase))
        {
            lines.Add(Columns("Recibido", $"Q {venta.Recibido:0.00}"));
            lines.Add(Columns("Vuelto", $"Q {venta.Cambio:0.00}"));
        }
        lines.Add(Separator('-'));
        lines.Add(Center("Gracias por tu compra"));
        lines.Add(Center("Vuelve pronto!"));
        return lines;
    }

    private async Task<ImpresionResultado> DispatchAsync(string docTitle, IReadOnlyList<string> lines, string impresora, string modo, CancellationToken ct)
    {
        var normalizedMode = string.IsNullOrWhiteSpace(modo) ? "Navegador" : modo.Trim();
        var target = (impresora ?? "").Trim();

        if (normalizedMode == "Navegador" || string.IsNullOrEmpty(target))
            return new ImpresionResultado(true, true, "Se usará el diálogo de impresión del navegador.");

        if (normalizedMode == "Tcp9100")
            return await SendTcp9100Async(target, BuildEscPosPayload(lines), ct);

        if (!OperatingSystem.IsWindows())
            return new ImpresionResultado(false, false, "La impresión directa por nombre solo está disponible ejecutando en Windows; usa modo Red TCP 9100 o Navegador.");

        try
        {
            return normalizedMode == "EscPosRaw"
                ? SendWindowsRaw(target, docTitle, BuildEscPosPayload(lines))
                : SendWindowsGdi(target, docTitle, lines);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ImpresionResultado(false, false, $"Error de comunicación con la impresora '{target}': {ex.Message}");
        }
    }

    private static async Task<ImpresionResultado> SendTcp9100Async(string target, byte[] payload, CancellationToken ct)
    {
        var (host, port) = ParseHostPort(target);
        if (string.IsNullOrWhiteSpace(host))
            return new ImpresionResultado(false, false, "Indica una dirección IP o host válido (ejemplo 192.168.1.50:9100).");

        var lockKey = $"{host}:{port}";
        var gate = TcpPrintLocks.GetOrAdd(lockKey, _ => new SemaphoreSlim(1, 1));
        using var lockCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lockCts.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            await gate.WaitAsync(lockCts.Token);
        }
        catch (OperationCanceledException)
        {
            return new ImpresionResultado(false, false, $"La impresora {host}:{port} está ocupada atendiendo otro trabajo. Inténtalo de nuevo.");
        }

        try
        {
            using var client = new TcpClient { NoDelay = true };
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));
            await client.ConnectAsync(host, port, timeoutCts.Token);
            await using var stream = client.GetStream();
            await stream.WriteAsync(payload, timeoutCts.Token);
            await stream.FlushAsync(timeoutCts.Token);
            try { client.Client?.Shutdown(SocketShutdown.Send); } catch { }
            return new ImpresionResultado(true, false, $"Ticket enviado a impresora de red {host}:{port}.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ImpresionResultado(false, false, $"Tiempo de espera agotado al conectar con la impresora {host}:{port}. Verifica que esté encendida y conectada a la red.");
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or IOException)
        {
            return new ImpresionResultado(false, false, $"No se pudo conectar con la impresora {host}:{port}: {ex.Message}");
        }
        finally
        {
            gate.Release();
        }
    }

    public static (string Host, int Port) ParseHostPort(string target)
    {
        var clean = target.Trim();
        if (clean.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
            clean = clean[6..];
        var parts = clean.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length == 1) return (parts[0], 9100);
        if (parts.Length == 2 && int.TryParse(parts[1], out var p) && p is > 0 and <= 65535)
            return (parts[0], p);
        return ("", 0);
    }

    private static byte[] BuildEscPosPayload(IReadOnlyList<string> lines)
    {
        var cp850 = Encoding.GetEncoding(850);
        using var ms = new MemoryStream();
        ms.Write([0x1B, 0x40]); // ESC @ (Initialize printer)
        ms.Write([0x1B, 0x74, 0x02]); // ESC t 2 (PC850 Multilingual)
        foreach (var line in lines)
        {
            var bytes = cp850.GetBytes(line + "\n");
            ms.Write(bytes);
        }
        ms.Write(Encoding.ASCII.GetBytes("\n\n\n\n"));
        ms.Write([0x1D, 0x56, 0x42, 0x00]); // GS V 66 0 (Partial cut)
        return ms.ToArray();
    }

    private static ImpresionResultado SendWindowsRaw(string printerName, string docTitle, byte[] bytes)
    {
        if (!OpenPrinterW(printerName, out var hPrinter, IntPtr.Zero) || hPrinter == IntPtr.Zero)
            return new ImpresionResultado(false, false, $"No se pudo abrir la impresora '{printerName}' (código {Marshal.GetLastWin32Error()}).");

        try
        {
            var docInfo = new DOC_INFO_1 { pDocName = docTitle, pDataType = "RAW" };
            if (!StartDocPrinterW(hPrinter, 1, ref docInfo))
                return new ImpresionResultado(false, false, $"No se pudo iniciar el documento en '{printerName}'.");

            try
            {
                if (!StartPagePrinter(hPrinter))
                    return new ImpresionResultado(false, false, $"No se pudo iniciar la página en '{printerName}'.");

                var unmanaged = Marshal.AllocHGlobal(bytes.Length);
                try
                {
                    Marshal.Copy(bytes, 0, unmanaged, bytes.Length);
                    if (!WritePrinter(hPrinter, unmanaged, bytes.Length, out var written) || written != bytes.Length)
                        return new ImpresionResultado(false, false, $"Error al enviar datos a '{printerName}'.");
                }
                finally
                {
                    Marshal.FreeHGlobal(unmanaged);
                    EndPagePrinter(hPrinter);
                }
            }
            finally
            {
                EndDocPrinter(hPrinter);
            }
            return new ImpresionResultado(true, false, $"Ticket enviado a '{printerName}'.");
        }
        finally
        {
            ClosePrinter(hPrinter);
        }
    }

    private static ImpresionResultado SendWindowsGdi(string printerName, string docTitle, IReadOnlyList<string> lines)
    {
        var hdc = CreateDCW("WINSPOOL", printerName, null, IntPtr.Zero);
        if (hdc == IntPtr.Zero)
            return new ImpresionResultado(false, false, $"No se encontró la impresora '{printerName}'.");

        var font = IntPtr.Zero;
        var prevFont = IntPtr.Zero;
        try
        {
            var dpiX = Math.Max(96, GetDeviceCaps(hdc, 88)); // LOGPIXELSX
            var dpiY = Math.Max(96, GetDeviceCaps(hdc, 90)); // LOGPIXELSY
            var horzRes = Math.Max(200, GetDeviceCaps(hdc, 8)); // HORZRES
            var marginX = Math.Max(8, (int)(dpiX * 0.08)); // ~2mm margin
            var printableWidth = Math.Max(120, horzRes - marginX * 2);
            // Size monospace font so 42 columns comfortably fit even on 58mm/80mm or A4/PDF
            var charWidth = Math.Max(6, printableWidth / (LineWidth + 1));
            var maxFontHeight = (int)(dpiY * 0.14); // ~3.5mm cap so A4/PDF isn't giant
            var fontHeight = Math.Clamp((int)(charWidth * 1.9), 12, Math.Max(18, maxFontHeight));
            var lineStep = (int)(fontHeight * 1.22);

            font = CreateFontW(-fontHeight, 0, 0, 0, 400, 0, 0, 0, 0, 0, 0, 0, 0x31, "Consolas");
            if (font != IntPtr.Zero) prevFont = SelectObject(hdc, font);

            var doc = new DOCINFOW { cbSize = Marshal.SizeOf<DOCINFOW>(), lpszDocName = docTitle };
            if (StartDocW(hdc, ref doc) <= 0)
                return new ImpresionResultado(false, false, $"No se pudo iniciar la impresión en '{printerName}'.");

            var docStarted = true;
            try
            {
                if (StartPage(hdc) <= 0)
                    return new ImpresionResultado(false, false, $"No se pudo iniciar página en '{printerName}'.");

                var y = Math.Max(8, (int)(dpiY * 0.1));
                foreach (var line in lines)
                {
                    TextOutW(hdc, marginX, y, line, line.Length);
                    y += lineStep;
                }
                EndPage(hdc);
            }
            finally
            {
                if (docStarted) EndDoc(hdc);
            }
            return new ImpresionResultado(true, false, $"Ticket enviado a '{printerName}'.");
        }
        finally
        {
            if (prevFont != IntPtr.Zero) SelectObject(hdc, prevFont);
            if (font != IntPtr.Zero) DeleteObject(font);
            DeleteDC(hdc);
        }
    }

    private static IReadOnlyList<string> ListWindowsPrinters()
    {
        const uint flags = 0x00000002 | 0x00000004; // PRINTER_ENUM_LOCAL | PRINTER_ENUM_CONNECTIONS
        EnumPrintersW(flags, null, 4, IntPtr.Zero, 0, out var needed, out _);
        if (needed <= 0) return [];
        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!EnumPrintersW(flags, null, 4, buffer, needed, out _, out var returned))
                return [];
            var result = new List<string>();
            var structSize = Marshal.SizeOf<PRINTER_INFO_4>();
            for (var i = 0; i < returned; i++)
            {
                var info = Marshal.PtrToStructure<PRINTER_INFO_4>(IntPtr.Add(buffer, i * structSize));
                if (!string.IsNullOrWhiteSpace(info.pPrinterName))
                    result.Add(info.pPrinterName.Trim());
            }
            return result.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static IReadOnlyList<string> ListCupsPrinters()
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo("lpstat", "-a")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            });
            if (proc is null) return [];
            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(1500);
            if (proc.ExitCode != 0) return [];
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "")
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch
        {
            return [];
        }
    }

    private static string Center(string text)
    {
        var clean = (text ?? "").Trim();
        if (clean.Length >= LineWidth) return clean[..LineWidth];
        var pad = (LineWidth - clean.Length) / 2;
        return new string(' ', pad) + clean;
    }

    private static string Columns(string left, string right)
    {
        var l = left ?? "";
        var r = right ?? "";
        var space = LineWidth - l.Length - r.Length;
        if (space >= 1) return l + new string(' ', space) + r;
        var maxLeft = Math.Max(8, LineWidth - r.Length - 1);
        return (l.Length > maxLeft ? l[..maxLeft] : l) + " " + r;
    }

    private static string Separator(char ch) => new(ch, LineWidth);

    private static IEnumerable<string> Wrap(string text)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        for (var i = 0; i < text.Length; i += LineWidth)
            yield return text.Substring(i, Math.Min(LineWidth, text.Length - i));
    }

    private static TimeZoneInfo ResolveGuatemalaZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("America/Guatemala"); }
        catch { return TimeZoneInfo.CreateCustomTimeZone("GT", TimeSpan.FromHours(-6), "Guatemala", "Guatemala"); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PRINTER_INFO_4
    {
        public string pPrinterName;
        public string pServerName;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DOC_INFO_1
    {
        public string pDocName;
        public string? pOutputFile;
        public string pDataType;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DOCINFOW
    {
        public int cbSize;
        public string lpszDocName;
        public string? lpszOutput;
        public string? lpszDatatype;
        public uint fwType;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumPrintersW(uint Flags, string? Name, uint Level, IntPtr pPrinterEnum, uint cbBuf, out uint pcbNeeded, out uint pcReturned);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinterW(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool StartDocPrinterW(IntPtr hPrinter, uint Level, [In] ref DOC_INFO_1 pDocInfo);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr hPrinter, IntPtr pBytes, int dwCount, out int dwWritten);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDCW(string lpszDriver, string lpszDevice, string? lpszOutput, IntPtr lpInitData);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr hdc, int index);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFontW(int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight,
        uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet, uint iOutPrecision, uint iClipPrecision,
        uint iQuality, uint iPitchAndFamily, string pszFaceName);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr ho);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern int StartDocW(IntPtr hdc, [In] ref DOCINFOW lpdi);

    [DllImport("gdi32.dll")]
    private static extern int StartPage(IntPtr hdc);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern bool TextOutW(IntPtr hdc, int x, int y, string lpString, int c);

    [DllImport("gdi32.dll")]
    private static extern int EndPage(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int EndDoc(IntPtr hdc);
}
