using System.IO.Compression;
using System.Reflection;
using System.Xml.Linq;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Controllers;
using ControlOperativo.Web.Presentation;

internal static class AuditoriaYExcelChecks
{
    public static IEnumerable<(bool Ok, string Message)> Run()
    {
        var changes = AuditoriaPresentacion.Comparar(
            "{\"monto\":12.5,\"sucursalId\":\"internal-branch-id\",\"estado\":\"Pendiente\"}",
            "{\"monto\":15,\"sucursalId\":\"internal-branch-id\",\"estado\":\"Liquidado\"}");
        yield return (changes.Count == 2 && changes.Any(x => x.Campo == "Monto" && x.Antes == "Q 12.50" && x.Despues == "Q 15.00")
            && changes.All(x => !x.Campo.Contains("Sucursal", StringComparison.OrdinalIgnoreCase)),
            "Auditoría presenta diferencias y moneda legibles sin identificadores de sucursal");

        var close = AuditoriaPresentacion.Detalle("sistema_registrado",
            "{\"anterior\":{\"efectivo\":20},\"nuevo\":{\"efectivo\":24,\"tarjeta\":3},\"solicitudId\":\"internal-id\"}");
        yield return (close.Count == 2 && close.Any(x => x.Campo == "Efectivo" && x.Antes == "Q 20.00" && x.Despues == "Q 24.00"),
            "Auditoría de cierre muestra valores anteriores y nuevos como quetzales");

        yield return (AuditoriaPresentacion.Detalle("cerrado", "no-json").Count == 0
            && AuditoriaPresentacion.Accion("correccion_solicitada") == "Corrección solicitada",
            "Auditoría tolera registros antiguos y humaniza las acciones");

        var summary = new ReporteLiquidacionResumen(2, 19788m, 0m, 0m, 20m, 5m, 2200m,
            100m, 200m, 50m, 10m, 0m, 1840m, 25m, 4m, 19788m);
        var report = new ReporteLiquidacion(new(2026, 12, 7), new(2026, 12, 11), summary, [], [], []);
        var writerType = typeof(ReportesController).Assembly.GetType("ControlOperativo.Web.Controllers.ReporteLiquidacionExcelWriter")!;
        var create = writerType.GetMethod("Create", BindingFlags.Public | BindingFlags.Static)!;
        var bytes = (byte[])create.Invoke(null, [report, "all", "all", "all", Array.Empty<SucursalOpcion>()])!;
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var xmlParts = archive.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal) || e.FullName.EndsWith(".rels", StringComparison.Ordinal));
        var wellFormed = xmlParts.All(e => { using var stream = e.Open(); XDocument.Load(stream); return true; });
        var workbook = XDocument.Load(archive.GetEntry("xl/workbook.xml")!.Open());
        var styles = XDocument.Load(archive.GetEntry("xl/styles.xml")!.Open());
        var overview = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var sheetCount = workbook.Descendants(ns + "sheet").Count();
        var hasUnit = overview.Descendants(ns + "t").Any(x => x.Value == "Unidad");
        var moneyCell = overview.Descendants(ns + "c").FirstOrDefault(x => (string?)x.Attribute("r") == "B8");
        var moneyStyle = (string?)moneyCell?.Attribute("s");
        var hasCurrencyFormat = styles.Descendants(ns + "numFmt").Any(x => ((string?)x.Attribute("formatCode"))?.Contains("Q", StringComparison.Ordinal) == true)
            && moneyStyle is not null && styles.Descendants(ns + "cellXfs").Elements(ns + "xf").ElementAt(int.Parse(moneyStyle)).Attribute("numFmtId")?.Value == "164";
        yield return (wellFormed && sheetCount == 4 && hasUnit && hasCurrencyFormat,
            "Excel de liquidaciones conserva XML válido, cuatro hojas y formato Q en importes");
    }
}
