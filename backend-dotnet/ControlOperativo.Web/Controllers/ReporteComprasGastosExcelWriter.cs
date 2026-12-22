using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;

namespace ControlOperativo.Web.Controllers;

internal static class ReporteComprasGastosExcelWriter
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string Content = "http://schemas.openxmlformats.org/package/2006/content-types";
    private sealed record Sheet(string Name, string Title, string Subtitle, string[] Headers,
        IReadOnlyList<object?[]> Rows, double[] Widths, int[] CurrencyColumns, bool Filter = false,
        bool Summary = false, int TotalRow = -1);

    public static byte[] Create(ComprasGastosReporteViewModel model)
    {
        var report = model.Reporte ?? new ReporteComprasGastos([]);
        var rows = report.Movimientos;
        var branchName = model.SucursalId == "all" ? "Todas las sucursales"
            : model.Sucursales.FirstOrDefault(x => x.Id == model.SucursalId)?.Nombre ?? model.SucursalId ?? "Sucursal";
        var period = $"Período: {model.Desde:dd/MM/yyyy} al {model.Hasta:dd/MM/yyyy} · Sucursal: {branchName} · Tipo: {MovementLabel(model.TipoMovimiento)} · Método de pago: {Label(model.FormaPago)} · Búsqueda: {Label(model.Buscar)}";
        var compras = rows.Where(x => x.TipoMovimiento == "compra").ToArray();
        var gastos = rows.Where(x => x.TipoMovimiento == "gasto").ToArray();
        var totalCompras = compras.Sum(x => x.Monto);
        var contado = compras.Where(x => x.Categoria == "Compra de contado").Sum(x => x.Monto);
        var credito = compras.Where(x => x.Categoria == "Compra a crédito").Sum(x => x.Monto);
        var totalGastos = gastos.Sum(x => x.Monto);
        var pagosProveedor = rows.Where(x => x.TipoMovimiento == "pago").Sum(x => x.Monto);
        var egresoPagado = rows.Sum(x => x.EgresoPagado);

        var summaryRows = new object?[][]
        {
            ["Movimientos incluidos", rows.Count, "movimientos", "Solo documentos activos; las operaciones anuladas no se incluyen."],
            ["Compras registradas", totalCompras, "Q", "Incluye compras de contado y a crédito, una sola vez por documento."],
            ["Compras de contado", contado, "Q", "Compras pagadas al momento del registro."],
            ["Compras a crédito", credito, "Q", "Se presentan como compras; no se suman al egreso pagado."],
            ["Gastos registrados", totalGastos, "Q", "Gastos administrativos y de cierres de caja."],
            ["Abonos a proveedores", pagosProveedor, "Q", "Salidas reales para pagar facturas; no se vuelven a sumar como compras o gastos."],
            ["Total de operaciones", totalCompras + totalGastos, "Q", "Compras registradas más gastos del periodo."],
            ["Egresos pagados", egresoPagado, "Q", "Compras de contado, gastos y abonos a proveedores."],
        };
        var overview = new Sheet("Resumen general", "Reporte de compras y gastos", period,
            ["Indicador", "Valor", "Unidad", "Detalle"], summaryRows,
            [32, 20, 15, 78], [1], Summary: true);

        var branchNames = model.SucursalId == "all"
            ? model.Sucursales.Select(x => (Id: x.Id, Nombre: x.Nombre)).ToArray()
            : rows.GroupBy(x => new { x.SucursalId, x.Sucursal })
                .Select(x => (Id: x.Key.SucursalId, Nombre: x.Key.Sucursal)).ToArray();
        var branchRows = branchNames.OrderBy(x => x.Nombre, StringComparer.CurrentCultureIgnoreCase)
            .Select(branch =>
            {
                var branchMovements = rows.Where(x => x.SucursalId == branch.Id).ToArray();
                var branchPurchases = branchMovements.Where(x => x.TipoMovimiento == "compra").Sum(x => x.Monto);
                var branchExpenses = branchMovements.Where(x => x.TipoMovimiento == "gasto").Sum(x => x.Monto);
                var branchSupplierPayments = branchMovements.Where(x => x.TipoMovimiento == "pago").Sum(x => x.Monto);
                return new object?[]
                {
                    branch.Nombre, branchMovements.Length, branchPurchases,
                    branchMovements.Where(x => x.Categoria == "Compra de contado").Sum(x => x.Monto),
                    branchMovements.Where(x => x.Categoria == "Compra a crédito").Sum(x => x.Monto),
                    branchExpenses, branchSupplierPayments, branchMovements.Sum(x => x.EgresoPagado), branchPurchases + branchExpenses
                };
            }).ToList();
        branchRows.Add(["TOTAL GENERAL", rows.Count, totalCompras, contado, credito, totalGastos, pagosProveedor, egresoPagado, totalCompras + totalGastos]);
        var byBranch = new Sheet("Resumen por sucursal", "Compras y gastos por sucursal", period,
            ["Sucursal", "Movimientos", "Compras (Q)", "Contado (Q)", "Crédito (Q)", "Gastos (Q)", "Abonos proveedor (Q)", "Egreso pagado (Q)", "Total operaciones (Q)"],
            branchRows, [34, 16, 21, 21, 21, 21, 23, 23, 25], [2, 3, 4, 5, 6, 7, 8], TotalRow: branchRows.Count);

        var dailyRows = rows.GroupBy(x => new { x.Fecha, x.SucursalId, x.Sucursal })
            .OrderBy(x => x.Key.Fecha).ThenBy(x => x.Key.Sucursal, StringComparer.CurrentCultureIgnoreCase)
            .Select(group =>
            {
                var dailyPurchases = group.Where(x => x.TipoMovimiento == "compra").ToArray();
                var dailyExpenses = group.Where(x => x.TipoMovimiento == "gasto").Sum(x => x.Monto);
                var dailySupplierPayments = group.Where(x => x.TipoMovimiento == "pago").Sum(x => x.Monto);
                return new object?[]
                {
                    group.Key.Fecha, group.Key.Sucursal, group.Count(), dailyPurchases.Sum(x => x.Monto),
                    dailyPurchases.Where(x => x.Categoria == "Compra de contado").Sum(x => x.Monto),
                    dailyPurchases.Where(x => x.Categoria == "Compra a crédito").Sum(x => x.Monto),
                    dailyExpenses, dailySupplierPayments, group.Sum(x => x.EgresoPagado),
                    dailyPurchases.Sum(x => x.Monto) + dailyExpenses
                };
            }).ToList();
        dailyRows.Add([null, "TOTAL GENERAL", rows.Count, totalCompras, contado, credito, totalGastos,
            pagosProveedor, egresoPagado, totalCompras + totalGastos]);
        var byDay = new Sheet("Resumen diario", "Compras y gastos por día y sucursal", period,
            ["Fecha", "Sucursal", "Movimientos", "Compras (Q)", "Contado (Q)", "Crédito (Q)", "Gastos (Q)", "Abonos proveedor (Q)", "Egreso pagado (Q)", "Total operaciones (Q)"],
            dailyRows, [15, 31, 16, 21, 21, 21, 21, 23, 23, 25], [3, 4, 5, 6, 7, 8, 9],
            Filter: true, TotalRow: dailyRows.Count);

        var detailRows = new List<object?[]>();
        foreach (var movement in rows)
        {
            var products = movement.Productos.Count == 0
                ? new[] { (Producto: "", Cantidad: (decimal?)null, Unidad: "", Precio: (decimal?)null, Subtotal: (decimal?)null) }
                : movement.Productos.Select(p => (Producto: p.Producto, Cantidad: (decimal?)p.Cantidad,
                    Unidad: p.Unidad, Precio: (decimal?)p.PrecioUnitario, Subtotal: (decimal?)p.Subtotal)).ToArray();
            for (var i = 0; i < products.Length; i++)
            {
                var product = products[i];
                var operationHeader = i == 0;
                detailRows.Add([
                    movement.Fecha, movement.Sucursal,
                    movement.TipoMovimiento switch { "compra" => movement.Categoria, "gasto" => "Gasto", _ => "Abono a proveedor" },
                    movement.ProveedorBeneficiario, movement.Descripcion, movement.Referencia,
                    movement.FormaPago, movement.PagadoPor,
                    product.Producto, product.Cantidad, product.Unidad, product.Precio,
                    product.Subtotal, operationHeader ? movement.Monto : null,
                    operationHeader ? movement.EgresoPagado : null
                ]);
            }
        }
        var detail = new Sheet("Detalle", "Detalle de compras y gastos", period,
            ["Fecha", "Sucursal", "Tipo de movimiento", "Proveedor o beneficiario", "Descripción / productos", "Documento / referencia",
             "Método de pago", "Pagado por", "Producto", "Cantidad", "Unidad", "Precio unitario (Q)", "Importe del producto (Q)",
             "Monto de la operación (Q)", "Egreso pagado (Q)"], detailRows,
            [14, 25, 22, 30, 55, 25, 22, 26, 32, 14, 14, 22, 24, 25, 22], [11, 12, 13, 14], Filter: true);

        return Build([overview, byBranch, byDay, detail]);
    }

    private static string MovementLabel(string value) => value switch { "compra" => "Compras", "gasto" => "Gastos", _ => "Compras y gastos" };
    private static string Label(string? value) => string.IsNullOrWhiteSpace(value) ? "Todos" : value;

    private static byte[] Build(IReadOnlyList<Sheet> sheets)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            WriteXml(zip, "[Content_Types].xml", w =>
            {
                w.WriteStartElement("Types", Content);
                w.WriteStartElement("Default", Content); w.WriteAttributeString("Extension", "rels"); w.WriteAttributeString("ContentType", "application/vnd.openxmlformats-package.relationships+xml"); w.WriteEndElement();
                w.WriteStartElement("Default", Content); w.WriteAttributeString("Extension", "xml"); w.WriteAttributeString("ContentType", "application/xml"); w.WriteEndElement();
                Override(w, "/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
                Override(w, "/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
                for (var i = 1; i <= sheets.Count; i++) Override(w, $"/xl/worksheets/sheet{i}.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
                w.WriteEndElement();
            });
            WriteXml(zip, "_rels/.rels", w =>
            {
                w.WriteStartElement("Relationships", PackageRel);
                Relationship(w, "rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument", "xl/workbook.xml");
                w.WriteEndElement();
            });
            WriteXml(zip, "xl/workbook.xml", w =>
            {
                w.WriteStartElement("workbook", Main); w.WriteAttributeString("xmlns", "r", null, Rel);
                w.WriteStartElement("sheets", Main);
                for (var i = 0; i < sheets.Count; i++)
                {
                    w.WriteStartElement("sheet", Main); w.WriteAttributeString("name", sheets[i].Name);
                    w.WriteAttributeString("sheetId", (i + 1).ToString(CultureInfo.InvariantCulture));
                    w.WriteAttributeString("r", "id", Rel, $"rId{i + 1}"); w.WriteEndElement();
                }
                w.WriteEndElement(); w.WriteEndElement();
            });
            WriteXml(zip, "xl/_rels/workbook.xml.rels", w =>
            {
                w.WriteStartElement("Relationships", PackageRel);
                for (var i = 0; i < sheets.Count; i++) Relationship(w, $"rId{i + 1}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet", $"worksheets/sheet{i + 1}.xml");
                Relationship(w, $"rId{sheets.Count + 1}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles", "styles.xml");
                w.WriteEndElement();
            });
            WriteXml(zip, "xl/styles.xml", WriteStyles);
            for (var i = 0; i < sheets.Count; i++)
            {
                var sheet = sheets[i];
                WriteXml(zip, $"xl/worksheets/sheet{i + 1}.xml", w => WriteSheet(w, sheet));
            }
        }
        return output.ToArray();
    }

    private static void WriteSheet(XmlWriter w, Sheet sheet)
    {
        w.WriteStartElement("worksheet", Main);
        w.WriteStartElement("sheetViews", Main); w.WriteStartElement("sheetView", Main); w.WriteAttributeString("workbookViewId", "0");
        w.WriteStartElement("pane", Main); w.WriteAttributeString("ySplit", "6"); w.WriteAttributeString("topLeftCell", "A7");
        w.WriteAttributeString("activePane", "bottomLeft"); w.WriteAttributeString("state", "frozen"); w.WriteEndElement();
        w.WriteEndElement(); w.WriteEndElement();
        w.WriteStartElement("sheetFormatPr", Main); w.WriteAttributeString("defaultRowHeight", "20"); w.WriteEndElement();
        w.WriteStartElement("cols", Main);
        for (var i = 0; i < sheet.Widths.Length; i++)
        {
            w.WriteStartElement("col", Main); w.WriteAttributeString("min", (i + 1).ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("max", (i + 1).ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("width", sheet.Widths[i].ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("customWidth", "1"); w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteStartElement("sheetData", Main);
        WriteRow(w, 1, [sheet.Title], 3, 34);
        WriteRow(w, 2, ["SISTEMI POS · REPORTE ADMINISTRATIVO"], 4, 23);
        WriteRow(w, 3, [sheet.Subtitle], 4, 40);
        WriteRow(w, 4, ["Los documentos anulados se excluyen. Las compras a crédito no forman parte del egreso pagado."], 4, 24);
        WriteRow(w, 5, [], 0, 8);
        WriteRow(w, 6, sheet.Headers.Cast<object?>().ToArray(), 5, 35);
        for (var i = 0; i < sheet.Rows.Count; i++)
        {
            var rowIndex = i + 7;
            var total = sheet.TotalRow == i + 1;
            WriteRow(w, rowIndex, sheet.Rows[i], sheet, total, i % 2 == 1, 25);
        }
        w.WriteEndElement();
        if (sheet.Filter && sheet.Rows.Count > 0)
        {
            w.WriteStartElement("autoFilter", Main);
            w.WriteAttributeString("ref", $"A6:{Col(sheet.Headers.Length)}{sheet.Rows.Count + 6}"); w.WriteEndElement();
        }
        w.WriteStartElement("mergeCells", Main); w.WriteAttributeString("count", "4");
        for (var row = 1; row <= 4; row++)
        {
            w.WriteStartElement("mergeCell", Main); w.WriteAttributeString("ref", $"A{row}:{Col(sheet.Headers.Length)}{row}"); w.WriteEndElement();
        }
        w.WriteEndElement(); w.WriteEndElement();
    }

    private static void WriteRow(XmlWriter w, int row, IReadOnlyList<object?> values, Sheet sheet, bool total, bool zebra, double height)
    {
        w.WriteStartElement("row", Main); w.WriteAttributeString("r", row.ToString(CultureInfo.InvariantCulture));
        w.WriteAttributeString("ht", height.ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("customHeight", "1");
        for (var i = 0; i < values.Count; i++)
        {
            var value = values[i]; if (value is null) continue;
            var style = total ? (value is decimal or int or long ? 12 : 11)
                : sheet.Summary ? (i == 1 && value is decimal ? 10 : i == 0 ? 9 : 7)
                : value is DateOnly ? 2
                : sheet.CurrencyColumns.Contains(i) && value is decimal ? 1
                : zebra ? 8 : 7;
            if (sheet.CurrencyColumns.Contains(i) && value is decimal) style = total ? 12 : zebra ? 13 : 1;
            WriteCell(w, $"{Col(i + 1)}{row}", value, style);
        }
        w.WriteEndElement();
    }

    private static void WriteRow(XmlWriter w, int row, IReadOnlyList<object?> values, int style, double height)
    {
        w.WriteStartElement("row", Main); w.WriteAttributeString("r", row.ToString(CultureInfo.InvariantCulture));
        w.WriteAttributeString("ht", height.ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("customHeight", "1");
        for (var i = 0; i < values.Count; i++) if (values[i] is not null) WriteCell(w, $"{Col(i + 1)}{row}", values[i]!, style);
        w.WriteEndElement();
    }

    private static void WriteCell(XmlWriter w, string address, object value, int style)
    {
        w.WriteStartElement("c", Main); w.WriteAttributeString("r", address);
        if (style != 0) w.WriteAttributeString("s", style.ToString(CultureInfo.InvariantCulture));
        switch (value)
        {
            case DateOnly date:
                w.WriteElementString("v", Main, (date.DayNumber - new DateOnly(1899, 12, 30).DayNumber).ToString(CultureInfo.InvariantCulture)); break;
            case decimal or int or long:
                w.WriteElementString("v", Main, Convert.ToString(value, CultureInfo.InvariantCulture)!); break;
            default:
                w.WriteAttributeString("t", "inlineStr"); w.WriteStartElement("is", Main); w.WriteStartElement("t", Main);
                w.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
                w.WriteString(Convert.ToString(value, CultureInfo.CurrentCulture) ?? "");
                w.WriteEndElement(); w.WriteEndElement(); break;
        }
        w.WriteEndElement();
    }

    private static void WriteStyles(XmlWriter w)
    {
        w.WriteStartElement("styleSheet", Main);
        w.WriteStartElement("numFmts", Main); w.WriteAttributeString("count", "2");
        w.WriteStartElement("numFmt", Main); w.WriteAttributeString("numFmtId", "164"); w.WriteAttributeString("formatCode", "\"Q\" #,##0.00;[Red]-\"Q\" #,##0.00"); w.WriteEndElement();
        w.WriteStartElement("numFmt", Main); w.WriteAttributeString("numFmtId", "165"); w.WriteAttributeString("formatCode", "dd/mm/yyyy"); w.WriteEndElement(); w.WriteEndElement();
        w.WriteStartElement("fonts", Main); w.WriteAttributeString("count", "4");
        Font(w, false, "243B4A", 10); Font(w, true, "FFFFFF", 18); Font(w, true, "FFFFFF", 10); Font(w, true, "176F72", 10); w.WriteEndElement();
        w.WriteStartElement("fills", Main); w.WriteAttributeString("count", "5");
        Fill(w, "none"); Fill(w, "gray125"); Fill(w, "solid", "172D3D"); Fill(w, "solid", "28777A"); Fill(w, "solid", "F1F7F7"); w.WriteEndElement();
        w.WriteStartElement("borders", Main); w.WriteAttributeString("count", "2");
        w.WriteStartElement("border", Main); foreach (var side in new[] { "left", "right", "top", "bottom", "diagonal" }) w.WriteElementString(side, Main, ""); w.WriteEndElement();
        w.WriteStartElement("border", Main); w.WriteElementString("left", Main, ""); w.WriteElementString("right", Main, ""); w.WriteElementString("top", Main, "");
        w.WriteStartElement("bottom", Main); w.WriteAttributeString("style", "thin"); w.WriteStartElement("color", Main); w.WriteAttributeString("rgb", "FFD7E2E4"); w.WriteEndElement(); w.WriteEndElement();
        w.WriteElementString("diagonal", Main, ""); w.WriteEndElement(); w.WriteEndElement();
        w.WriteStartElement("cellStyleXfs", Main); w.WriteAttributeString("count", "1"); Xf(w, 0, 0, 0); w.WriteEndElement();
        w.WriteStartElement("cellXfs", Main); w.WriteAttributeString("count", "14");
        Xf(w, 0, 0, 0, 1, "left", true);
        Xf(w, 164, 0, 0, 1, "right");
        Xf(w, 165, 0, 0, 1, "center");
        Xf(w, 0, 1, 2, 0, "left", true);
        Xf(w, 0, 3, 0, 0, "left", true);
        Xf(w, 0, 2, 3, 1, "left", true);
        Xf(w, 164, 2, 3, 1, "right");
        Xf(w, 164, 0, 4, 1, "right");
        Xf(w, 0, 0, 0, 1, "left", true);
        Xf(w, 0, 0, 4, 1, "left", true);
        Xf(w, 0, 3, 4, 1, "left", true);
        Xf(w, 164, 3, 4, 1, "right");
        Xf(w, 0, 2, 3, 1, "left", true);
        Xf(w, 164, 2, 3, 1, "right");
        w.WriteEndElement();
        w.WriteStartElement("cellStyles", Main); w.WriteAttributeString("count", "1");
        w.WriteStartElement("cellStyle", Main); w.WriteAttributeString("name", "Normal"); w.WriteAttributeString("xfId", "0"); w.WriteAttributeString("builtinId", "0"); w.WriteEndElement(); w.WriteEndElement();
        w.WriteEndElement();
    }

    private static void Font(XmlWriter w, bool bold, string color, int size)
    {
        w.WriteStartElement("font", Main); if (bold) w.WriteElementString("b", Main, "");
        w.WriteStartElement("sz", Main); w.WriteAttributeString("val", size.ToString(CultureInfo.InvariantCulture)); w.WriteEndElement();
        w.WriteStartElement("color", Main); w.WriteAttributeString("rgb", "FF" + color); w.WriteEndElement();
        w.WriteStartElement("name", Main); w.WriteAttributeString("val", "Aptos"); w.WriteEndElement(); w.WriteEndElement();
    }
    private static void Fill(XmlWriter w, string pattern, string? color = null)
    {
        w.WriteStartElement("fill", Main); w.WriteStartElement("patternFill", Main); w.WriteAttributeString("patternType", pattern);
        if (color is not null)
        {
            w.WriteStartElement("fgColor", Main); w.WriteAttributeString("rgb", "FF" + color); w.WriteEndElement();
            w.WriteStartElement("bgColor", Main); w.WriteAttributeString("indexed", "64"); w.WriteEndElement();
        }
        w.WriteEndElement(); w.WriteEndElement();
    }
    private static void Xf(XmlWriter w, int format, int font, int fill, int border = 0, string? horizontal = null, bool wrap = false)
    {
        w.WriteStartElement("xf", Main); w.WriteAttributeString("numFmtId", format.ToString(CultureInfo.InvariantCulture));
        w.WriteAttributeString("fontId", font.ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("fillId", fill.ToString(CultureInfo.InvariantCulture));
        w.WriteAttributeString("borderId", border.ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("xfId", "0");
        if (format != 0) w.WriteAttributeString("applyNumberFormat", "1"); if (font != 0) w.WriteAttributeString("applyFont", "1");
        if (fill != 0) w.WriteAttributeString("applyFill", "1"); if (border != 0) w.WriteAttributeString("applyBorder", "1");
        if (horizontal is not null || wrap)
        {
            w.WriteAttributeString("applyAlignment", "1"); w.WriteStartElement("alignment", Main);
            if (horizontal is not null) w.WriteAttributeString("horizontal", horizontal);
            w.WriteAttributeString("vertical", "center"); if (wrap) w.WriteAttributeString("wrapText", "1"); w.WriteEndElement();
        }
        w.WriteEndElement();
    }
    private static void Override(XmlWriter w, string path, string type)
    { w.WriteStartElement("Override", Content); w.WriteAttributeString("PartName", path); w.WriteAttributeString("ContentType", type); w.WriteEndElement(); }
    private static void Relationship(XmlWriter w, string id, string type, string target)
    { w.WriteStartElement("Relationship", PackageRel); w.WriteAttributeString("Id", id); w.WriteAttributeString("Type", type); w.WriteAttributeString("Target", target); w.WriteEndElement(); }
    private static void WriteXml(ZipArchive zip, string path, Action<XmlWriter> write)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal); using var stream = entry.Open();
        using var w = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false });
        w.WriteStartDocument(); write(w); w.WriteEndDocument();
    }
    private static string Col(int index)
    {
        var name = ""; while (index > 0) { index--; name = (char)('A' + index % 26) + name; index /= 26; } return name;
    }
}
