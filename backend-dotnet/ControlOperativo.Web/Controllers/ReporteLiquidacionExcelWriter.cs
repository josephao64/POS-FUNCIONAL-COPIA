using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Web.Controllers;

internal static class ReporteLiquidacionExcelWriter
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string Content = "http://schemas.openxmlformats.org/package/2006/content-types";
    private sealed record Sheet(string Name, string Title, string Subtitle, string[] Headers, IReadOnlyList<object?[]> Rows, bool Filter = true);

    public static byte[] Create(ReporteLiquidacion report, string branch, string state, string cashier, IReadOnlyList<SucursalOpcion> branches)
    {
        var branchName = branch == "all" ? "Todas las sucursales" : branches.FirstOrDefault(x => x.Id == branch)?.Nombre ?? branch;
        var generated = FechaOperativa.AHoraGuatemala(DateTime.UtcNow).ToString("dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("es-GT"));
        var summary = report.Resumen;
        var applied = summary.Depositado + summary.EntregadoDuena + summary.PagadoProveedores + summary.OtrosDestinos + summary.Reservado;
        var overview = new Sheet("Resumen general", "Reporte de cierres y liquidaciones",
            $"Período: {report.Desde:dd/MM/yyyy} al {report.Hasta:dd/MM/yyyy} · Sucursal: {branchName} · Estado: {Label(state)} · Cajero: {Label(cashier)} · Generado: {generated}",
            ["Indicador", "Valor", "Unidad", "Detalle"], new object?[][]
            {
                ["Cierres incluidos", summary.Cierres, "cierres", "Cantidad de cierres que cumplen los filtros"],
                ["Ventas totales", summary.VentasTotales, "Q", "Efectivo + tarjeta + PedidosYa"],
                ["Ventas en efectivo", summary.VentasEfectivo, "Q", ""], ["Ventas con tarjeta", summary.VentasTarjeta, "Q", ""],
                ["Ventas PedidosYa", summary.VentasPedidosYa, "Q", ""], ["Compras", summary.Compras, "Q", ""], ["Gastos", summary.Gastos, "Q", ""],
                ["Efectivo generado", summary.EfectivoGenerado, "Q", "Efectivo reportado según los cierres incluidos"],
                ["Efectivo aplicado", applied, "Q", "Depósitos + entregas + proveedores + otros destinos + reservado"],
                ["Pendiente de liquidar", summary.PendienteLiquidar, "Q", "Efectivo generado menos los destinos aplicados"],
                ["Faltantes de caja", summary.Faltantes, "Q", "Diferencias negativas del arqueo, mostradas en valor absoluto"],
                ["Sobrantes de caja", summary.Sobrantes, "Q", "Diferencias positivas del arqueo"]
            }, false);

        var branchRows = report.Sucursales.Select(x =>
        {
            var t = x.Totales;
            return new object?[] { x.Sucursal, t.Cierres, t.VentasTotales, t.Compras, t.Gastos, t.EfectivoGenerado,
                t.Depositado + t.EntregadoDuena + t.PagadoProveedores + t.OtrosDestinos + t.Reservado,
                t.PendienteLiquidar, t.Faltantes, t.Sobrantes };
        }).ToList();
        branchRows.Add(["TOTAL GENERAL", summary.Cierres, summary.VentasTotales, summary.Compras, summary.Gastos,
            summary.EfectivoGenerado, applied, summary.PendienteLiquidar, summary.Faltantes, summary.Sobrantes]);
        var byBranch = new Sheet("Resumen por sucursal", "Resumen consolidado por sucursal",
            $"Período: {report.Desde:dd/MM/yyyy} al {report.Hasta:dd/MM/yyyy} · Sucursal: {branchName} · Estado: {Label(state)} · Cajero: {Label(cashier)}",
            ["Sucursal", "Cierres", "Ventas totales (Q)", "Compras (Q)", "Gastos (Q)", "Efectivo generado (Q)", "Efectivo aplicado (Q)", "Pendiente (Q)", "Faltantes (Q)", "Sobrantes (Q)"], branchRows);

        var closeRows = report.Cierres.Select(x => new object?[]
        {
            x.Fecha, x.Sucursal, TurnName(x.TurnoId), x.Cajero, x.Estado,
            x.VentasEfectivo, x.VentasTarjeta, x.VentasPedidosYa, x.VentasEfectivo + x.VentasTarjeta + x.VentasPedidosYa,
            x.Compras, x.Gastos, x.EfectivoEsperado, x.EfectivoReportado, x.Diferencia,
            x.Diferencia is < 0 ? -x.Diferencia.Value : 0m, x.Diferencia is > 0 ? x.Diferencia.Value : 0m,
            x.Aplicado, x.Pendiente
        }).ToList();
        var closeSheet = new Sheet("Detalle de cierres", "Detalle de cierres de caja",
            $"Período: {report.Desde:dd/MM/yyyy} al {report.Hasta:dd/MM/yyyy} · Sucursal: {branchName} · Estado: {Label(state)} · Cajero: {Label(cashier)}",
            ["Fecha del turno", "Sucursal", "Turno", "Cajero", "Estado liquidación", "Ventas efectivo (Q)", "Ventas tarjeta (Q)", "Ventas PedidosYa (Q)", "Ventas totales (Q)", "Compras (Q)", "Gastos (Q)", "Efectivo esperado (Q)", "Efectivo reportado (Q)", "Diferencia de caja (Q)", "Faltante (Q)", "Sobrante (Q)", "Efectivo aplicado (Q)", "Pendiente de liquidar (Q)"], closeRows);

        var movementRows = report.Cierres.SelectMany(c => c.Movimientos.Select(m => new object?[]
        {
            FechaOperativa.AHoraGuatemala(m.FechaAt), c.Fecha, c.Sucursal, TurnName(c.TurnoId), c.Cajero,
            m.TipoNombre, m.Detalle, m.Monto, m.RegistradoPor
        })).ToList();
        var movementSheet = new Sheet("Movimientos", "Movimientos de liquidación",
            $"Período: {report.Desde:dd/MM/yyyy} al {report.Hasta:dd/MM/yyyy} · Sucursal: {branchName} · Estado: {Label(state)} · Cajero: {Label(cashier)}",
            ["Fecha y hora", "Fecha del turno", "Sucursal", "Turno", "Cajero", "Destino del efectivo", "Detalle", "Monto (Q)", "Registrado por"], movementRows);

        return Build([overview, byBranch, closeSheet, movementSheet]);
    }

    private static string Label(string value) => string.IsNullOrWhiteSpace(value) ? "Todos" : value;
    private static string TurnName(string? value) => value switch { "dia" => "Día", "noche" => "Noche", "dia_completo" => "Día completo", _ => "Turno" };

    private static byte[] Build(IReadOnlyList<Sheet> sheets)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            Xml(zip, "[Content_Types].xml", w =>
            {
                w.WriteStartElement("Types", Content); w.WriteAttributeString("xmlns", Content);
                w.WriteStartElement("Default", Content); w.WriteAttributeString("Extension", "rels"); w.WriteAttributeString("ContentType", "application/vnd.openxmlformats-package.relationships+xml"); w.WriteEndElement();
                w.WriteStartElement("Default", Content); w.WriteAttributeString("Extension", "xml"); w.WriteAttributeString("ContentType", "application/xml"); w.WriteEndElement();
                Override(w, "/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
                Override(w, "/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
                for (var i = 1; i <= sheets.Count; i++) Override(w, $"/xl/worksheets/sheet{i}.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
                w.WriteEndElement();
            });
            Xml(zip, "_rels/.rels", w => { w.WriteStartElement("Relationships", PackageRel); w.WriteAttributeString("xmlns", PackageRel); Relationship(w, "rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument", "xl/workbook.xml"); w.WriteEndElement(); });
            Xml(zip, "xl/workbook.xml", w =>
            {
                w.WriteStartElement("workbook", Main); w.WriteAttributeString("xmlns", Main); w.WriteAttributeString("xmlns", "r", null, Rel);
                w.WriteStartElement("sheets", Main);
                for (var i = 0; i < sheets.Count; i++) { w.WriteStartElement("sheet", Main); w.WriteAttributeString("name", sheets[i].Name); w.WriteAttributeString("sheetId", (i + 1).ToString()); w.WriteAttributeString("r", "id", Rel, $"rId{i + 1}"); w.WriteEndElement(); }
                w.WriteEndElement(); w.WriteEndElement();
            });
            Xml(zip, "xl/_rels/workbook.xml.rels", w =>
            {
                w.WriteStartElement("Relationships", PackageRel); w.WriteAttributeString("xmlns", PackageRel);
                for (var i = 0; i < sheets.Count; i++) Relationship(w, $"rId{i + 1}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet", $"worksheets/sheet{i + 1}.xml");
                Relationship(w, $"rId{sheets.Count + 1}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles", "styles.xml"); w.WriteEndElement();
            });
            Xml(zip, "xl/styles.xml", Styles);
            for (var i = 0; i < sheets.Count; i++) { var sheet = sheets[i]; Xml(zip, $"xl/worksheets/sheet{i + 1}.xml", w => WriteSheet(w, sheet)); }
        }
        return output.ToArray();
    }

    private static void WriteSheet(XmlWriter w, Sheet sheet)
    {
        w.WriteStartElement("worksheet", Main); w.WriteAttributeString("xmlns", Main);
        w.WriteStartElement("sheetViews", Main); w.WriteStartElement("sheetView", Main); w.WriteAttributeString("workbookViewId", "0");
        w.WriteStartElement("pane", Main); w.WriteAttributeString("ySplit", "5"); w.WriteAttributeString("topLeftCell", "A6"); w.WriteAttributeString("activePane", "bottomLeft"); w.WriteAttributeString("state", "frozen"); w.WriteEndElement(); w.WriteEndElement(); w.WriteEndElement();
        w.WriteStartElement("sheetFormatPr", Main); w.WriteAttributeString("defaultRowHeight", "19"); w.WriteEndElement();
        w.WriteStartElement("cols", Main);
        for (var i = 0; i < sheet.Headers.Length; i++)
        {
            var width = Math.Clamp(Math.Max(sheet.Headers[i].Length, sheet.Rows.Select(r => i < r.Length ? Display(r[i]).Length : 0).DefaultIfEmpty(0).Max()) + 2, 12, 42);
            w.WriteStartElement("col", Main); w.WriteAttributeString("min", (i + 1).ToString()); w.WriteAttributeString("max", (i + 1).ToString()); w.WriteAttributeString("width", width.ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("customWidth", "1"); w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteStartElement("sheetData", Main);
        WriteRow(w, 1, [sheet.Title], 4, height: 34);
        WriteRow(w, 2, ["SISTEMI POS · REPORTE ADMINISTRATIVO"], 5, height: 21);
        WriteRow(w, 3, [sheet.Subtitle], 5, height: 38);
        WriteRow(w, 4, ["Montos en quetzales (Q). Faltantes y sobrantes se presentan por separado."], 5, height: 23);
        WriteRow(w, 5, [], 0, height: 9);
        WriteRow(w, 6, sheet.Headers.Cast<object?>().ToArray(), 3, height: 34);
        for (var i = 0; i < sheet.Rows.Count; i++)
        {
            var isTotal = sheet.Name == "Resumen por sucursal" && i == sheet.Rows.Count - 1;
            int[]? overrides = null;
            if (sheet.Name == "Detalle de cierres" && sheet.Rows[i].Length > 15)
            {
                overrides = new int[sheet.Rows[i].Length];
                if (sheet.Rows[i][14] is decimal shortfall && shortfall > 0) overrides[14] = 8;
                if (sheet.Rows[i][15] is decimal surplus && surplus > 0) overrides[15] = 9;
            }
            else if (sheet.Name == "Resumen por sucursal" && sheet.Rows[i].Length > 9)
            {
                overrides = new int[sheet.Rows[i].Length];
                if (sheet.Rows[i][8] is decimal shortfall && shortfall > 0) overrides[8] = 8;
                if (sheet.Rows[i][9] is decimal surplus && surplus > 0) overrides[9] = 9;
            }
            var zebra = !isTotal && i % 2 == 1;
            WriteRow(w, i + 7, sheet.Rows[i], zebra ? 10 : 0, overrides, isTotal, 22);
        }
        w.WriteEndElement();
        if (sheet.Filter && sheet.Rows.Count > 0) { w.WriteStartElement("autoFilter", Main); w.WriteAttributeString("ref", $"A6:{Col(sheet.Headers.Length)}{sheet.Rows.Count + 6}"); w.WriteEndElement(); }
        w.WriteStartElement("mergeCells", Main); w.WriteAttributeString("count", "4");
        for (var row = 1; row <= 4; row++) { w.WriteStartElement("mergeCell", Main); w.WriteAttributeString("ref", $"A{row}:{Col(sheet.Headers.Length)}{row}"); w.WriteEndElement(); }
        w.WriteEndElement(); w.WriteEndElement();
    }

    private static void WriteRow(XmlWriter w, int row, IReadOnlyList<object?> values, int defaultStyle, int[]? styleOverrides = null, bool isTotal = false, double? height = null)
    {
        w.WriteStartElement("row", Main); w.WriteAttributeString("r", row.ToString(CultureInfo.InvariantCulture));
        if (height is not null) { w.WriteAttributeString("ht", height.Value.ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("customHeight", "1"); }
        for (var i = 0; i < values.Count; i++)
        {
            var v = values[i]; if (v is null) continue;
            var style = isTotal
                ? v is decimal ? 13 : v is DateOnly ? 12 : 6
                : defaultStyle == 10
                    ? v is DateOnly ? 12 : v is DateTime ? 14 : v is decimal ? 11 : 10
                    : v is DateOnly ? 2 : v is DateTime ? 7 : v is decimal ? 1 : defaultStyle;
            if (styleOverrides is not null && i < styleOverrides.Length && styleOverrides[i] > 0) style = styleOverrides[i];
            w.WriteStartElement("c", Main); w.WriteAttributeString("r", $"{Col(i + 1)}{row}"); if (style != 0) w.WriteAttributeString("s", style.ToString());
            if (v is DateOnly date) { w.WriteElementString("v", Main, (date.DayNumber - new DateOnly(1899, 12, 30).DayNumber).ToString(CultureInfo.InvariantCulture)); }
            else if (v is DateTime dt) { w.WriteElementString("v", Main, (dt.ToOADate()).ToString(CultureInfo.InvariantCulture)); }
            else if (v is decimal or int or long) { w.WriteElementString("v", Main, Convert.ToString(v, CultureInfo.InvariantCulture)!); }
            else { w.WriteAttributeString("t", "inlineStr"); w.WriteStartElement("is", Main); w.WriteStartElement("t", Main); w.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve"); w.WriteString(Display(v)); w.WriteEndElement(); w.WriteEndElement(); }
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    private static string Display(object? value) => value switch { null => "", DateOnly d => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), DateTime d => d.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), decimal d => d.ToString("N2", CultureInfo.GetCultureInfo("es-GT")), _ => Convert.ToString(value, CultureInfo.CurrentCulture) ?? "" };
    private static string Col(int index) { var name = ""; while (index > 0) { index--; name = (char)('A' + index % 26) + name; index /= 26; } return name; }

    private static void Styles(XmlWriter w)
    {
        w.WriteStartElement("styleSheet", Main); w.WriteAttributeString("xmlns", Main);
        w.WriteStartElement("numFmts", Main); w.WriteAttributeString("count", "3");
        w.WriteStartElement("numFmt", Main); w.WriteAttributeString("numFmtId", "164"); w.WriteAttributeString("formatCode", "\"Q\" #,##0.00;[Red]-\"Q\" #,##0.00"); w.WriteEndElement();
        w.WriteStartElement("numFmt", Main); w.WriteAttributeString("numFmtId", "165"); w.WriteAttributeString("formatCode", "dd/mm/yyyy hh:mm"); w.WriteEndElement();
        w.WriteStartElement("numFmt", Main); w.WriteAttributeString("numFmtId", "166"); w.WriteAttributeString("formatCode", "dd/mm/yyyy"); w.WriteEndElement();
        w.WriteEndElement();
        w.WriteStartElement("fonts", Main); w.WriteAttributeString("count", "7");
        Font(w, false, "172D34", 10); Font(w, true, "FFFFFF", 10); Font(w, true, "FFFFFF", 18); Font(w, true, "B42318", 10); Font(w, true, "18794E", 10); Font(w, true, "172D34", 10); Font(w, true, "28777A", 9); w.WriteEndElement();
        w.WriteStartElement("fills", Main); w.WriteAttributeString("count", "5"); Fill(w, "none"); Fill(w, "gray125"); Fill(w, "solid", "172D34"); Fill(w, "solid", "E7F1F1"); Fill(w, "solid", "F4F8F8"); w.WriteEndElement();
        w.WriteStartElement("borders", Main); w.WriteAttributeString("count", "2");
        w.WriteStartElement("border", Main); foreach (var e in new[] { "left", "right", "top", "bottom", "diagonal" }) w.WriteElementString(e, Main, ""); w.WriteEndElement();
        w.WriteStartElement("border", Main); w.WriteElementString("left", Main, ""); w.WriteElementString("right", Main, ""); w.WriteElementString("top", Main, "");
        w.WriteStartElement("bottom", Main); w.WriteAttributeString("style", "thin"); w.WriteStartElement("color", Main); w.WriteAttributeString("rgb", "FFD6E2E5"); w.WriteEndElement(); w.WriteEndElement();
        w.WriteElementString("diagonal", Main, ""); w.WriteEndElement(); w.WriteEndElement();
        w.WriteStartElement("cellStyleXfs", Main); w.WriteAttributeString("count", "1"); Xf(w, 0, 0, 0); w.WriteEndElement();
        w.WriteStartElement("cellXfs", Main); w.WriteAttributeString("count", "15");
        Xf(w, 0, 0, 0, 1, "left", true); Xf(w, 164, 0, 0, 1, "right"); Xf(w, 166, 0, 0, 1, "center");
        Xf(w, 0, 1, 2, 1, "center", true); Xf(w, 0, 2, 2, 1, "left", true); Xf(w, 0, 6, 0, 1, "left", true);
        Xf(w, 0, 5, 3, 1, "left", true); Xf(w, 165, 0, 0, 1, "center"); Xf(w, 164, 3, 0, 1, "right"); Xf(w, 164, 4, 0, 1, "right");
        Xf(w, 0, 0, 4, 1, "left", true); Xf(w, 164, 0, 4, 1, "right"); Xf(w, 166, 0, 4, 1, "center");
        Xf(w, 164, 5, 3, 1, "right"); Xf(w, 165, 0, 4, 1, "center");
        w.WriteEndElement();
        w.WriteStartElement("cellStyles", Main); w.WriteAttributeString("count", "1"); w.WriteStartElement("cellStyle", Main); w.WriteAttributeString("name", "Normal"); w.WriteAttributeString("xfId", "0"); w.WriteAttributeString("builtinId", "0"); w.WriteEndElement(); w.WriteEndElement(); w.WriteEndElement();
    }
    private static void Font(XmlWriter w, bool bold, string color, int size)
    {
        w.WriteStartElement("font", Main);
        if (bold) w.WriteElementString("b", Main, "");
        w.WriteStartElement("sz", Main); w.WriteAttributeString("val", size.ToString(CultureInfo.InvariantCulture)); w.WriteEndElement();
        w.WriteStartElement("color", Main); w.WriteAttributeString("rgb", "FF" + color); w.WriteEndElement();
        w.WriteStartElement("name", Main); w.WriteAttributeString("val", "Aptos"); w.WriteEndElement();
        w.WriteEndElement();
    }
    private static void Fill(XmlWriter w, string pattern, string? color = null) { w.WriteStartElement("fill", Main); w.WriteStartElement("patternFill", Main); w.WriteAttributeString("patternType", pattern); if (color is not null) { w.WriteStartElement("fgColor", Main); w.WriteAttributeString("rgb", "FF" + color); w.WriteEndElement(); w.WriteStartElement("bgColor", Main); w.WriteAttributeString("indexed", "64"); w.WriteEndElement(); } w.WriteEndElement(); w.WriteEndElement(); }
    private static void Xf(XmlWriter w, int format, int font, int fill, int border = 0, string? horizontal = null, bool wrap = false)
    {
        w.WriteStartElement("xf", Main); w.WriteAttributeString("numFmtId", format.ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("fontId", font.ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("fillId", fill.ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("borderId", border.ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("xfId", "0");
        if (format != 0) w.WriteAttributeString("applyNumberFormat", "1"); if (font != 0) w.WriteAttributeString("applyFont", "1"); if (fill != 0) w.WriteAttributeString("applyFill", "1"); if (border != 0) w.WriteAttributeString("applyBorder", "1");
        if (horizontal is not null || wrap) { w.WriteAttributeString("applyAlignment", "1"); w.WriteStartElement("alignment", Main); if (horizontal is not null) w.WriteAttributeString("horizontal", horizontal); w.WriteAttributeString("vertical", "center"); if (wrap) w.WriteAttributeString("wrapText", "1"); w.WriteEndElement(); }
        w.WriteEndElement();
    }
    private static void Override(XmlWriter w, string path, string type) { w.WriteStartElement("Override", Content); w.WriteAttributeString("PartName", path); w.WriteAttributeString("ContentType", type); w.WriteEndElement(); }
    private static void Relationship(XmlWriter w, string id, string type, string target) { w.WriteStartElement("Relationship", PackageRel); w.WriteAttributeString("Id", id); w.WriteAttributeString("Type", type); w.WriteAttributeString("Target", target); w.WriteEndElement(); }
    private static void Xml(ZipArchive zip, string path, Action<XmlWriter> write) { var entry = zip.CreateEntry(path, CompressionLevel.Optimal); using var stream = entry.Open(); using var w = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false }); w.WriteStartDocument(); write(w); w.WriteEndDocument(); }
}
