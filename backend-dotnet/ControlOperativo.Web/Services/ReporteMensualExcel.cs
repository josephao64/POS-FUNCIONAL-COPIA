using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Services;

public static class ReporteMensualExcel
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Package = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string Content = "http://schemas.openxmlformats.org/package/2006/content-types";
    private sealed record Cell(object? Value, string Type = "texto");

    public static byte[] Create(ReporteMensual reporte, string empresa, string sucursal, string filtros, string? seccion = null)
    {
        var sections = ReporteMensualFormato.Secciones(reporte, seccion);
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            Xml(zip, "[Content_Types].xml", w =>
            {
                w.WriteStartElement("Types", Content);
                Empty(w, "Default", Content, ("Extension", "rels"), ("ContentType", "application/vnd.openxmlformats-package.relationships+xml"));
                Empty(w, "Default", Content, ("Extension", "xml"), ("ContentType", "application/xml"));
                Empty(w, "Override", Content, ("PartName", "/xl/workbook.xml"), ("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"));
                Empty(w, "Override", Content, ("PartName", "/xl/styles.xml"), ("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"));
                for (var i = 1; i <= sections.Count; i++)
                    Empty(w, "Override", Content, ("PartName", $"/xl/worksheets/sheet{i}.xml"), ("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"));
                w.WriteEndElement();
            });
            Xml(zip, "_rels/.rels", w =>
            {
                w.WriteStartElement("Relationships", Package);
                Rel(w, "rId1", "officeDocument", "xl/workbook.xml");
                w.WriteEndElement();
            });
            Xml(zip, "xl/workbook.xml", w =>
            {
                w.WriteStartElement("workbook", Main);
                w.WriteAttributeString("xmlns", "r", null, Relationships);
                w.WriteStartElement("sheets", Main);
                for (var i = 0; i < sections.Count; i++)
                {
                    w.WriteStartElement("sheet", Main);
                    w.WriteAttributeString("name", SheetName(sections[i].Titulo));
                    w.WriteAttributeString("sheetId", (i + 1).ToString(CultureInfo.InvariantCulture));
                    w.WriteAttributeString("r", "id", Relationships, $"rId{i + 1}");
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                w.WriteStartElement("definedNames", Main);
                for (var i = 0; i < sections.Count; i++)
                {
                    w.WriteStartElement("definedName", Main);
                    w.WriteAttributeString("name", "_xlnm.Print_Titles");
                    w.WriteAttributeString("localSheetId", i.ToString(CultureInfo.InvariantCulture));
                    w.WriteString($"'{SheetName(sections[i].Titulo).Replace("'", "''")}'!$1:$7");
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                w.WriteEndElement();
            });
            Xml(zip, "xl/_rels/workbook.xml.rels", w =>
            {
                w.WriteStartElement("Relationships", Package);
                for (var i = 0; i < sections.Count; i++) Rel(w, $"rId{i + 1}", "worksheet", $"worksheets/sheet{i + 1}.xml");
                Rel(w, $"rId{sections.Count + 1}", "styles", "styles.xml");
                w.WriteEndElement();
            });
            Xml(zip, "xl/styles.xml", Styles);
            for (var i = 0; i < sections.Count; i++)
            {
                var section = sections[i];
                Xml(zip, $"xl/worksheets/sheet{i + 1}.xml", w => Sheet(w, section, reporte, empresa, sucursal, filtros));
            }
        }
        return output.ToArray();
    }

    private static void Sheet(XmlWriter w, SeccionMensual section, ReporteMensual report, string company, string branch, string filters)
    {
        var hasDetail = section.Filas.Any(row => !string.IsNullOrWhiteSpace(row.Detalle));
        var columns = section.Columnas.ToList();
        if (hasDetail) columns.Add(new("__detalle", "Detalle de la operación"));
        var data = section.Filas.Select(row => columns.Select(column => new Cell(column.Clave == "__detalle"
            ? row.Detalle : row.Valores.GetValueOrDefault(column.Clave), column.Tipo)).ToArray()).ToList();
        var indicatorsInTable = columns.Count == 0;
        if (indicatorsInTable)
        {
            columns.AddRange([new("indicador", "Indicador"), new("valor", "Valor"), new("unidad", "Unidad"), new("descripcion", "Criterio de cálculo")]);
            data.AddRange(section.Indicadores.Select(x => new Cell[] { new(x.Titulo), new(x.Valor, IndicatorType(x.Unidad)), new(x.Unidad), new(x.Descripcion) }));
        }
        if (data.Count > 1_048_000) throw new InvalidOperationException("El reporte excede el máximo de filas de Excel. Reduce el período o las sucursales.");
        var width = Math.Max(4, columns.Count);
        var widths = columns.Select((column, index) => Width(column, data.Select(row => row[index]))).ToList();
        while (widths.Count < width) widths.Add(22);
        var merges = new List<string>();
        var barRanges = new List<(int Start, int End)>();
        w.WriteStartElement("worksheet", Main);
        w.WriteStartElement("sheetPr", Main);
        Empty(w, "tabColor", Main, ("rgb", "FF28777A"));
        Empty(w, "pageSetUpPr", Main, ("fitToPage", "1"));
        w.WriteEndElement();
        w.WriteStartElement("sheetViews", Main);
        w.WriteStartElement("sheetView", Main); w.WriteAttributeString("workbookViewId", "0"); w.WriteAttributeString("showGridLines", "0");
        Empty(w, "pane", Main, ("ySplit", "7"), ("topLeftCell", "A8"), ("activePane", "bottomLeft"), ("state", "frozen"));
        w.WriteEndElement(); w.WriteEndElement();
        Empty(w, "sheetFormatPr", Main, ("defaultRowHeight", "22"));
        w.WriteStartElement("cols", Main);
        for (var i = 0; i < widths.Count; i++)
            Empty(w, "col", Main, ("min", (i + 1).ToString()), ("max", (i + 1).ToString()), ("width", widths[i].ToString(CultureInfo.InvariantCulture)), ("customWidth", "1"));
        w.WriteEndElement();
        w.WriteStartElement("sheetData", Main);
        void MergedRow(int index, string value, int style, int height)
        {
            Row(w, index, [new(value)], style, height);
            merges.Add($"A{index}:{Col(width)}{index}");
        }
        MergedRow(1, "Reporte mensual · " + section.Titulo, 9, 36);
        MergedRow(2, $"SISTEMI · Finanzas · {company} · {branch}", 10, 28);
        MergedRow(3, $"Período {report.Desde:dd/MM/yyyy} al {report.Hasta:dd/MM/yyyy} · Generado {ReporteMensualFormato.Guatemala(report.GeneradoAt):dd/MM/yyyy HH:mm} · Hora de Guatemala", 10, 28);
        MergedRow(4, "Filtros aplicados · " + (string.IsNullOrWhiteSpace(filters) ? "Sin filtros adicionales" : filters), 10, 40);
        MergedRow(5, "Importes expresados en quetzales (Q). «Sin datos» indica información no disponible.", 10, 24);
        Row(w, 6, [], 0, 8);
        Row(w, 7, columns.Select(x => new Cell(x.Titulo)).ToArray(), 8, 42);
        var rowIndex = 8;
        foreach (var values in data)
        {
            var lines = values.Select((cell, i) => cell.Type is "texto"
                ? Math.Max(1, (int)Math.Ceiling(ReporteMensualFormato.Text(cell.Value).Length / Math.Max(10d, widths[i] - 2))) : 1).DefaultIfEmpty(1).Max();
            Row(w, rowIndex++, values, -1, Math.Clamp(lines * 14 + 10, 25, 300));
        }
        if (data.Count == 0) MergedRow(rowIndex++, "No hay operaciones para el período y filtros seleccionados.", 10, 30);
        if (!indicatorsInTable && section.Indicadores.Count > 0)
        {
            rowIndex++;
            MergedRow(rowIndex++, "Resumen de la sección", 11, 28);
            Row(w, rowIndex++, [new("Indicador"), new("Valor"), new("Unidad"), new("Criterio de cálculo")], 8, 28);
            foreach (var indicator in section.Indicadores)
                Row(w, rowIndex++, [new(indicator.Titulo), new(indicator.Valor, IndicatorType(indicator.Unidad)), new(indicator.Unidad), new(indicator.Descripcion)], -1, 40);
        }
        foreach (var graph in section.Graficos)
        {
            rowIndex++;
            MergedRow(rowIndex++, graph.Titulo, 11, 28);
            Row(w, rowIndex++, [new("Concepto"), new("Importe (Q)")], 8, 28);
            var first = rowIndex;
            foreach (var datum in graph.Datos) Row(w, rowIndex++, [new(datum.Nombre), new(datum.Valor, "moneda")], -1, 28);
            if (rowIndex > first) barRanges.Add((first, rowIndex - 1));
        }
        if (section.Notas.Count > 0)
        {
            rowIndex++;
            MergedRow(rowIndex++, "Notas y procedencia", 11, 28);
            foreach (var note in section.Notas) MergedRow(rowIndex++, note, 10, 42);
        }
        w.WriteEndElement();
        if (data.Count > 0) Empty(w, "autoFilter", Main, ("ref", $"A7:{Col(columns.Count)}{7 + data.Count}"));
        w.WriteStartElement("mergeCells", Main); w.WriteAttributeString("count", merges.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var merge in merges) Empty(w, "mergeCell", Main, ("ref", merge));
        w.WriteEndElement();
        for (var i = 0; i < barRanges.Count; i++)
        {
            var range = barRanges[i];
            w.WriteStartElement("conditionalFormatting", Main); w.WriteAttributeString("sqref", $"B{range.Start}:B{range.End}");
            w.WriteStartElement("cfRule", Main); w.WriteAttributeString("type", "dataBar"); w.WriteAttributeString("priority", (i + 1).ToString());
            w.WriteStartElement("dataBar", Main); w.WriteAttributeString("showValue", "1");
            Empty(w, "cfvo", Main, ("type", "min")); Empty(w, "cfvo", Main, ("type", "max")); Empty(w, "color", Main, ("rgb", "FF28777A"));
            w.WriteEndElement(); w.WriteEndElement(); w.WriteEndElement();
        }
        Empty(w, "pageMargins", Main, ("left", "0.3"), ("right", "0.3"), ("top", "0.4"), ("bottom", "0.4"), ("header", "0.2"), ("footer", "0.2"));
        Empty(w, "pageSetup", Main, ("paperSize", "9"), ("orientation", "landscape"), ("fitToWidth", "1"), ("fitToHeight", "0"));
        w.WriteEndElement();
    }

    private static double Width(ColumnaMensual column, IEnumerable<Cell> values)
    {
        if (column.Tipo == "moneda") return Math.Clamp(Math.Max(column.Titulo.Length + 2, values.Select(x => ReporteMensualFormato.Format(x.Value, x.Type).Length + 3).DefaultIfEmpty(20).Max()), 21, 30);
        if (column.Tipo == "fecha") return 16;
        if (column.Tipo == "fechahora") return 23;
        var length = values.Select(x => ReporteMensualFormato.Text(x.Value).Length).DefaultIfEmpty(0).Max();
        return Math.Clamp(Math.Max(column.Titulo.Length + 3, Math.Min(length + 2, 55)), 18, column.Clave == "__detalle" ? 75 : 55);
    }

    private static string IndicatorType(string unit) => unit is "Q" or "GTQ" ? "moneda" : unit == "%" ? "porcentaje" : "numero";
    private static void Row(XmlWriter w, int index, IReadOnlyList<Cell> cells, int style, double height)
    {
        w.WriteStartElement("row", Main); w.WriteAttributeString("r", index.ToString(CultureInfo.InvariantCulture));
        w.WriteAttributeString("ht", height.ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("customHeight", "1");
        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            var effectiveStyle = style >= 0 ? style : cell.Value is null ? 10 : cell.Type switch
            {
                "moneda" => index % 2 == 0 ? 3 : 4, "fecha" => 5, "fechahora" => 6,
                "numero" => 7, "porcentaje" => 12, _ => index % 2 == 0 ? 1 : 2
            };
            WriteCell(w, $"{Col(i + 1)}{index}", cell, effectiveStyle);
        }
        w.WriteEndElement();
    }

    private static void WriteCell(XmlWriter w, string address, Cell cell, int style)
    {
        w.WriteStartElement("c", Main); w.WriteAttributeString("r", address); w.WriteAttributeString("s", style.ToString(CultureInfo.InvariantCulture));
        var value = cell.Value;
        if (value is DateTime dt) value = ReporteMensualFormato.Guatemala(dt).ToOADate();
        if (value is DateOnly date) value = (double)(date.DayNumber - new DateOnly(1899, 12, 30).DayNumber);
        if (value is decimal or double or float or int or long or short)
            w.WriteElementString("v", Main, Convert.ToString(value, CultureInfo.InvariantCulture));
        else
        {
            var text = ReporteMensualFormato.Text(value);
            if (text.Length > 32_767) throw new InvalidOperationException("Un detalle supera el tamaño admitido por una celda de Excel.");
            w.WriteAttributeString("t", "inlineStr"); w.WriteStartElement("is", Main); w.WriteStartElement("t", Main);
            w.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
            w.WriteString(Clean(text)); w.WriteEndElement(); w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    private static void Styles(XmlWriter w)
    {
        w.WriteStartElement("styleSheet", Main);
        w.WriteStartElement("numFmts", Main); w.WriteAttributeString("count", "4");
        foreach (var format in new[] { (164, "\"Q\" #,##0.00;[Red]-\"Q\" #,##0.00"), (165, "dd/mm/yyyy"), (166, "dd/mm/yyyy hh:mm"), (167, "0.00\"%\"") })
            Empty(w, "numFmt", Main, ("numFmtId", format.Item1.ToString()), ("formatCode", format.Item2));
        w.WriteEndElement();
        w.WriteStartElement("fonts", Main); w.WriteAttributeString("count", "4");
        Font(w, "243B4A", 10, false); Font(w, "FFFFFF", 18, true); Font(w, "FFFFFF", 10, true); Font(w, "176F72", 10, true); w.WriteEndElement();
        w.WriteStartElement("fills", Main); w.WriteAttributeString("count", "5");
        Fill(w, "none"); Fill(w, "gray125"); Fill(w, "solid", "172D3D"); Fill(w, "solid", "28777A"); Fill(w, "solid", "F1F7F7"); w.WriteEndElement();
        w.WriteStartElement("borders", Main); w.WriteAttributeString("count", "2");
        for (var border = 0; border < 2; border++)
        {
            w.WriteStartElement("border", Main);
            foreach (var side in new[] { "left", "right", "top", "bottom", "diagonal" })
            {
                w.WriteStartElement(side, Main);
                if (side == "bottom" && border == 1) { w.WriteAttributeString("style", "thin"); Empty(w, "color", Main, ("rgb", "FFD7E2E4")); }
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteStartElement("cellStyleXfs", Main); w.WriteAttributeString("count", "1"); Xf(w, 0, 0, 0, 0, false); w.WriteEndElement();
        w.WriteStartElement("cellXfs", Main); w.WriteAttributeString("count", "13");
        Xf(w, 0, 0, 0, 0, false); // 0
        Xf(w, 0, 0, 0, 1, true); Xf(w, 0, 0, 4, 1, true);
        Xf(w, 164, 0, 0, 1, false, "right"); Xf(w, 164, 0, 4, 1, false, "right");
        Xf(w, 165, 0, 0, 1, false); Xf(w, 166, 0, 0, 1, false);
        Xf(w, 4, 0, 0, 1, false, "right");
        Xf(w, 0, 2, 3, 1, true); Xf(w, 0, 1, 2, 0, true); Xf(w, 0, 0, 0, 0, true);
        Xf(w, 0, 3, 4, 0, true); Xf(w, 167, 0, 0, 1, false, "right");
        w.WriteEndElement();
        w.WriteStartElement("cellStyles", Main); w.WriteAttributeString("count", "1");
        Empty(w, "cellStyle", Main, ("name", "Normal"), ("xfId", "0"), ("builtinId", "0"));
        w.WriteEndElement(); w.WriteEndElement();
    }

    private static void Xf(XmlWriter w, int number, int font, int fill, int border, bool wrap, string horizontal = "left")
    {
        w.WriteStartElement("xf", Main); w.WriteAttributeString("numFmtId", number.ToString()); w.WriteAttributeString("fontId", font.ToString());
        w.WriteAttributeString("fillId", fill.ToString()); w.WriteAttributeString("borderId", border.ToString()); w.WriteAttributeString("xfId", "0");
        w.WriteAttributeString("applyAlignment", "1");
        if (number != 0) w.WriteAttributeString("applyNumberFormat", "1");
        if (fill != 0) w.WriteAttributeString("applyFill", "1");
        if (font != 0) w.WriteAttributeString("applyFont", "1");
        if (border != 0) w.WriteAttributeString("applyBorder", "1");
        w.WriteStartElement("alignment", Main); w.WriteAttributeString("horizontal", horizontal); w.WriteAttributeString("vertical", "center");
        if (wrap) w.WriteAttributeString("wrapText", "1");
        w.WriteEndElement(); w.WriteEndElement();
    }

    private static void Font(XmlWriter w, string color, int size, bool bold)
    {
        w.WriteStartElement("font", Main);
        if (bold) Empty(w, "b", Main);
        Empty(w, "sz", Main, ("val", size.ToString())); Empty(w, "color", Main, ("rgb", "FF" + color)); Empty(w, "name", Main, ("val", "Aptos"));
        w.WriteEndElement();
    }
    private static void Fill(XmlWriter w, string pattern, string? color = null)
    {
        w.WriteStartElement("fill", Main); w.WriteStartElement("patternFill", Main); w.WriteAttributeString("patternType", pattern);
        if (color is not null) { Empty(w, "fgColor", Main, ("rgb", "FF" + color)); Empty(w, "bgColor", Main, ("indexed", "64")); }
        w.WriteEndElement(); w.WriteEndElement();
    }
    private static void Rel(XmlWriter w, string id, string type, string target) =>
        Empty(w, "Relationship", Package, ("Id", id), ("Type", Relationships + "/" + type), ("Target", target));
    private static void Empty(XmlWriter w, string name, string ns, params (string Key, string Value)[] attributes)
    {
        w.WriteStartElement(name, ns); foreach (var pair in attributes) w.WriteAttributeString(pair.Key, pair.Value); w.WriteEndElement();
    }
    private static void Xml(ZipArchive zip, string path, Action<XmlWriter> write)
    {
        using var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false });
        writer.WriteStartDocument(); write(writer); writer.WriteEndDocument();
    }
    private static string Col(int index)
    {
        var name = ""; while (index > 0) { index--; name = (char)('A' + index % 26) + name; index /= 26; } return name;
    }
    private static string SheetName(string name) => new string(name.Where(c => !"[]:*?/\\".Contains(c)).ToArray())[..Math.Min(31, name.Count(c => !"[]:*?/\\".Contains(c)))];
    private static string Clean(string value) => new(value.Where(XmlConvert.IsXmlChar).ToArray());
}

internal static class ReporteMensualFormato
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("es-GT");
    public static IReadOnlyList<SeccionMensual> Secciones(ReporteMensual report, string? section)
    {
        if (string.IsNullOrWhiteSpace(section)) return report.Secciones;
        return [report.Secciones.SingleOrDefault(x => x.Clave == section)
            ?? throw new ArgumentException("La sección solicitada no existe.", nameof(section))];
    }
    public static DateTime Guatemala(DateTime value) => value.Kind == DateTimeKind.Local
        ? value.ToUniversalTime().AddHours(-6) : DateTime.SpecifyKind(value, DateTimeKind.Utc).AddHours(-6);
    public static string Text(object? value) => value is null ? "Sin datos" : Convert.ToString(value, Culture) ?? "";
    public static string Format(object? value, string type)
    {
        if (value is null) return "Sin datos";
        if (value is DateTime dt) return Guatemala(dt).ToString(type == "fecha" ? "dd/MM/yyyy" : "dd/MM/yyyy HH:mm", Culture);
        if (value is DateOnly date) return date.ToString("dd/MM/yyyy", Culture);
        if (value is decimal or double or float or int or long)
        {
            var number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            return type switch { "moneda" => $"Q {number.ToString("N2", Culture)}", "porcentaje" => number.ToString("N2", Culture) + " %", _ => number.ToString("#,##0.###", Culture) };
        }
        return Text(value);
    }
}
