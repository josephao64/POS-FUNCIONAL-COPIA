using System.IO.Compression;
using System.Reflection;
using System.Xml.Linq;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Controllers;
using ControlOperativo.Web.Models;

internal static class ComprasGastosReporteChecks
{
    public static IEnumerable<(bool Ok, string Message)> Run()
    {
        var day = new DateOnly(2026, 12, 14);
        var rows = new MovimientoCompraGastoReporte[]
        {
            new("c1", day, "b1", "Que Taco 1", "compra", "Compra a crédito", "Proveedor A",
                "Carne: 10 lb × Q 10.00", "F-1", "Crédito", "Pendiente de pago", 100m, 0m, "Compras",
                new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc),
                [new("Carne molida", 10m, "lb", 10m, 100m)]),
            new("c2", day, "b1", "Que Taco 1", "compra", "Compra de contado", "Proveedor B",
                "Lechuga: 2 unidad × Q 15.00", "F-2", "Efectivo", "Sucursal", 30m, 30m, "Compras",
                new DateTime(2026, 12, 14, 11, 0, 0, DateTimeKind.Utc),
                [new("Lechuga", 2m, "unidad", 15m, 30m)]),
            new("g1", day, "b1", "Que Taco 1", "gasto", "Servicios", "Proveedor de luz",
                "Pago mensual", "", "Transferencia", "Cuenta bancaria del negocio", 20m, 20m, "Gasto administrativo",
                new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc), [])
        };
        var model = new ComprasGastosReporteViewModel
        {
            Desde = day, Hasta = day, SucursalId = "all", TipoMovimiento = "todos",
            Reporte = new(rows), Sucursales = [new("b1", "Que Taco 1", "", "", null, true, 0, 0, 0, 0, "")]
        };
        var writer = typeof(ReportesController).Assembly.GetType("ControlOperativo.Web.Controllers.ReporteComprasGastosExcelWriter")!;
        var create = writer.GetMethod("Create", BindingFlags.Public | BindingFlags.Static)!;
        var bytes = (byte[])create.Invoke(null, [model])!;
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var xml = archive.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal)
            || e.FullName.EndsWith(".rels", StringComparison.Ordinal));
        var wellFormed = xml.All(e => { using var stream = e.Open(); XDocument.Load(stream); return true; });
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var workbook = XDocument.Load(archive.GetEntry("xl/workbook.xml")!.Open());
        var styles = XDocument.Load(archive.GetEntry("xl/styles.xml")!.Open());
        var overview = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var daily = XDocument.Load(archive.GetEntry("xl/worksheets/sheet3.xml")!.Open());
        var summaryValue = overview.Descendants(ns + "c").FirstOrDefault(x => (string?)x.Attribute("r") == "B14");
        var currencyStyle = (string?)summaryValue?.Attribute("s");
        var xfs = styles.Descendants(ns + "cellXfs").Elements(ns + "xf").ToArray();
        var moneyFormat = styles.Descendants(ns + "numFmt").Any(x => ((string?)x.Attribute("formatCode"))?.Contains("\"Q\"", StringComparison.Ordinal) == true);
        var properPaidTotal = summaryValue?.Element(ns + "v")?.Value == "50";
        var dailySubtotal = Cell("D7") == "130" && Cell("G7") == "20" && Cell("I7") == "50" && Cell("J7") == "150";
        var dailyDate = daily.Descendants(ns + "c").FirstOrDefault(x => (string?)x.Attribute("r") == "A7");
        var sheetNames = workbook.Descendants(ns + "sheet").Select(x => (string?)x.Attribute("name")).ToArray();
        yield return (wellFormed && sheetNames.SequenceEqual(["Resumen general", "Resumen por sucursal", "Resumen diario", "Detalle"])
            && moneyFormat && currencyStyle is not null && xfs[int.Parse(currencyStyle)].Attribute("numFmtId")?.Value == "164"
            && properPaidTotal && dailySubtotal && dailyDate?.Attribute("s")?.Value == "2"
            && dailyDate.Element(ns + "v")?.Value == "46370",
            "Excel de compras y gastos conserva cuatro hojas, fecha y moneda válidas, subtotales diarios y tratamiento de crédito");

        string? Cell(string address) => daily.Descendants(ns + "c")
            .FirstOrDefault(x => (string?)x.Attribute("r") == address)?.Element(ns + "v")?.Value;
    }
}
