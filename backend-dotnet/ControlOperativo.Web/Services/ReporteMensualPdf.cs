using System.Globalization;
using ControlOperativo.Application.Abstractions;
using SkiaSharp;

namespace ControlOperativo.Web.Services;

public static class ReporteMensualPdf
{
    public static byte[] Create(ReporteMensual reporte, string empresa, string sucursal, string filtros, string? seccion = null)
    {
        var sections = ReporteMensualFormato.Secciones(reporte, seccion);
        using var output = new MemoryStream();
        using (var writer = new ReportWriter(output, reporte, empresa, sucursal, filtros))
            foreach (var section in sections) writer.Section(section);
        return output.ToArray();
    }

    private sealed class ReportWriter : IDisposable
    {
        private const float PageWidth = 842;
        private const float PageHeight = 595;
        private const float Margin = 28;
        private const float ContentWidth = PageWidth - 2 * Margin;
        private const float Bottom = PageHeight - 33;
        private const float LineHeight = 12;
        private static readonly SKColor Navy = SKColor.Parse("#172d3d");
        private static readonly SKColor Teal = SKColor.Parse("#28777a");
        private static readonly SKColor Ink = SKColor.Parse("#243b4a");
        private static readonly SKColor Muted = SKColor.Parse("#536a75");
        private static readonly SKColor Pale = SKColor.Parse("#f1f7f7");
        private readonly SKDocument document;
        private readonly SKTypeface face = SKTypeface.FromFamilyName("DejaVu Sans");
        private readonly SKTypeface boldFace = SKTypeface.FromFamilyName("DejaVu Sans", SKFontStyle.Bold);
        private readonly SKFont body;
        private readonly SKFont small;
        private readonly SKFont heading;
        private readonly SKFont large;
        private readonly SKFont strong;
        private readonly SKPaint paint = new() { IsAntialias = true };
        private readonly ReporteMensual report;
        private readonly string company;
        private readonly string branch;
        private readonly string filters;
        private SKCanvas? canvas;
        private string sectionTitle = "";
        private int page;
        private float y;

        public ReportWriter(Stream output, ReporteMensual report, string company, string branch, string filters)
        {
            document = SKDocument.CreatePdf(output) ?? throw new InvalidOperationException("No se pudo crear el documento PDF.");
            body = new(face, 9); small = new(face, 8); heading = new(boldFace, 12); large = new(boldFace, 17); strong = new(boldFace, 9);
            this.report = report; this.company = company; this.branch = branch; this.filters = filters;
        }

        public void Section(SeccionMensual section)
        {
            sectionTitle = section.Titulo;
            NewPage();
            SectionHeading("Resumen del período");
            Indicators(section.Indicadores);
            foreach (var graph in section.Graficos) Chart(graph);
            if (section.Notas.Count > 0)
            {
                SectionHeading("Criterios y procedencia");
                foreach (var note in section.Notas) Paragraph(note, body, Muted, 4);
            }
            if (section.Columnas.Count > 0)
            {
                SectionHeading("Detalle de operaciones");
                Table(section);
            }
        }

        private void NewPage()
        {
            if (canvas is not null) document.EndPage();
            canvas = document.BeginPage(PageWidth, PageHeight);
            canvas.Clear(SKColors.White);
            page++;
            var contextLines = Wrap(company + " · " + branch, strong, ContentWidth - 20);
            var filterLines = Wrap("Filtros aplicados · " + (string.IsNullOrWhiteSpace(filters) ? "Sin filtros adicionales" : filters), small, ContentWidth - 20);
            var titleLines = Wrap("Reporte mensual · " + sectionTitle, large, ContentWidth - 20);
            var headerHeight = 31 + titleLines.Count * 20 + contextLines.Count * 12 + filterLines.Count * 11 + 17;
            FillRect(Margin, Margin, ContentWidth, headerHeight, Navy);
            var headerY = Margin + 23;
            foreach (var line in titleLines) { Text(line, Margin + 10, headerY, large, SKColors.White); headerY += 20; }
            foreach (var line in contextLines) { Text(line, Margin + 10, headerY, strong, SKColors.White); headerY += 12; }
            Text($"Período {report.Desde:dd/MM/yyyy} al {report.Hasta:dd/MM/yyyy} · Generado {ReporteMensualFormato.Guatemala(report.GeneradoAt):dd/MM/yyyy HH:mm} · Guatemala", Margin + 10, headerY, small, SKColors.White);
            headerY += 15;
            foreach (var line in filterLines) { Text(line, Margin + 10, headerY, small, SKColors.White); headerY += 11; }
            y = Margin + headerHeight + 17;
            Text("SISTEMI · Finanzas · Importes en quetzales (Q)", Margin, PageHeight - 17, small, Muted);
            var number = "Página " + page.ToString(CultureInfo.InvariantCulture);
            Text(number, PageWidth - Margin - small.MeasureText(number), PageHeight - 17, small, Muted);
        }

        private void Ensure(float height)
        {
            if (y + height > Bottom) NewPage();
        }

        private void SectionHeading(string text)
        {
            Ensure(30);
            Text(text, Margin, y + 13, heading, Teal);
            y += 25;
        }

        private void Indicators(IReadOnlyList<IndicadorMensual> indicators)
        {
            const int across = 3;
            const float gap = 9;
            var width = (ContentWidth - gap * (across - 1)) / across;
            for (var i = 0; i < indicators.Count; i += across)
            {
                var group = indicators.Skip(i).Take(across).ToArray();
                var labels = group.Select(x => Wrap(x.Titulo, strong, width - 18)).ToArray();
                var descriptions = group.Select(x => Wrap(x.Descripcion, small, width - 18)).ToArray();
                var height = 40 + labels.Max(x => x.Count) * 12 + descriptions.Max(x => x.Count) * 10;
                Ensure(height + 8);
                for (var c = 0; c < group.Length; c++)
                {
                    var left = Margin + c * (width + gap);
                    FillRect(left, y, width, height, Pale);
                    var top = y + 16;
                    foreach (var line in labels[c]) { Text(line, left + 9, top, strong, Ink); top += 12; }
                    var type = group[c].Unidad is "Q" or "GTQ" ? "moneda" : group[c].Unidad == "%" ? "porcentaje" : "numero";
                    Text(ReporteMensualFormato.Format(group[c].Valor, type), left + 9, top + 8, heading, Teal);
                    top += 24;
                    foreach (var line in descriptions[c]) { Text(line, left + 9, top, small, Muted); top += 10; }
                }
                y += height + 8;
            }
        }

        private void Chart(GraficoMensual graph)
        {
            SectionHeading(graph.Titulo);
            if (graph.Datos.Count == 0) { Paragraph("Sin datos para el gráfico.", body, Muted); return; }
            var maximum = graph.Datos.Max(datum => Math.Abs(datum.Valor));
            const float labelWidth = 220;
            const float valueWidth = 120;
            var barWidth = ContentWidth - labelWidth - valueWidth - 12;
            foreach (var datum in graph.Datos)
            {
                var labelLines = Wrap(datum.Nombre, body, labelWidth - 10);
                var height = Math.Max(25, labelLines.Count * LineHeight + 6);
                Ensure(height + 4);
                var labelY = y + 13;
                foreach (var line in labelLines) { Text(line, Margin, labelY, body, Ink); labelY += LineHeight; }
                FillRect(Margin + labelWidth, y + 4, barWidth, 12, Pale);
                var fraction = maximum == 0 ? 0 : (float)(Math.Abs(datum.Valor) / maximum);
                FillRect(Margin + labelWidth, y + 4, barWidth * fraction, 12, datum.Valor < 0 ? SKColor.Parse("#b54034") : Teal);
                var value = ReporteMensualFormato.Format(datum.Valor, "moneda");
                Text(value, PageWidth - Margin - body.MeasureText(value), y + 14, body, Ink);
                y += height;
            }
            y += 7;
        }

        private void Table(SeccionMensual section)
        {
            var columns = section.Columnas;
            var widths = columns.Select(column => column.Tipo switch
            {
                "moneda" => 95f, "fecha" => 75f, "fechahora" => 100f, "numero" or "porcentaje" => 57f,
                _ => Math.Clamp(45 + column.Titulo.Length * 2.5f, 75, 135)
            }).ToArray();
            var sum = widths.Sum();
            for (var i = 0; i < widths.Length; i++) widths[i] = widths[i] / sum * ContentWidth;
            var headerLines = columns.Select((column, i) => Wrap(column.Titulo, strong, widths[i] - 10)).ToArray();
            var headerHeight = headerLines.Max(lines => lines.Count) * LineHeight + 12;

            void Header()
            {
                Ensure(headerHeight + 24);
                FillRect(Margin, y, ContentWidth, headerHeight, Teal);
                var left = Margin;
                for (var i = 0; i < columns.Count; i++)
                {
                    var textY = y + 15;
                    foreach (var line in headerLines[i]) { Text(line, left + 5, textY, strong, SKColors.White); textY += LineHeight; }
                    left += widths[i];
                }
                y += headerHeight;
            }
            Header();
            if (section.Filas.Count == 0) { Paragraph("No hay operaciones para el período y filtros seleccionados.", body, Muted); return; }
            for (var rowIndex = 0; rowIndex < section.Filas.Count; rowIndex++)
            {
                var row = section.Filas[rowIndex];
                var lines = columns.Select((column, i) => Wrap(ReporteMensualFormato.Format(row.Valores.GetValueOrDefault(column.Clave), column.Tipo), small, widths[i] - 10)).ToArray();
                var maxLines = lines.Max(x => x.Count);
                var offset = 0;
                while (offset < maxLines)
                {
                    if (y + 24 > Bottom) { NewPage(); Header(); }
                    var count = Math.Max(1, Math.Min(maxLines - offset, (int)((Bottom - y - 10) / LineHeight)));
                    var height = count * LineHeight + 10;
                    FillRect(Margin, y, ContentWidth, height, rowIndex % 2 == 0 ? Pale : SKColors.White);
                    var left = Margin;
                    for (var i = 0; i < columns.Count; i++)
                    {
                        var textY = y + 13;
                        foreach (var line in lines[i].Skip(offset).Take(count))
                        {
                            var alignRight = columns[i].Tipo is "moneda" or "numero" or "porcentaje";
                            var x = alignRight ? left + widths[i] - 5 - small.MeasureText(line) : left + 5;
                            Text(line, x, textY, small, Ink); textY += LineHeight;
                        }
                        left += widths[i];
                    }
                    y += height;
                    offset += count;
                }
                if (!string.IsNullOrWhiteSpace(row.Detalle))
                {
                    // Long operation descriptions continue on subsequent pages without losing content.
                    var detailLines = Wrap("Detalle · " + row.Detalle, small, ContentWidth - 16);
                    foreach (var line in detailLines)
                    {
                        if (y + LineHeight + 3 > Bottom) { NewPage(); Header(); }
                        Text(line, Margin + 8, y + 10, small, Muted);
                        y += LineHeight;
                    }
                    y += 5;
                }
            }
        }

        private void Paragraph(string text, SKFont font, SKColor color, float after = 7)
        {
            foreach (var line in Wrap(text, font, ContentWidth))
            {
                Ensure(LineHeight + 2);
                Text(line, Margin, y + 10, font, color);
                y += LineHeight;
            }
            y += after;
        }

        private static List<string> Wrap(string text, SKFont font, float width)
        {
            var result = new List<string>();
            foreach (var paragraph in text.Replace("\r", "").Split('\n'))
            {
                var remaining = paragraph;
                if (remaining.Length == 0) { result.Add(""); continue; }
                while (remaining.Length > 0)
                {
                    if (font.MeasureText(remaining) <= width) { result.Add(remaining); break; }
                    var low = 1; var high = remaining.Length;
                    while (low < high)
                    {
                        var middle = (low + high + 1) / 2;
                        if (font.MeasureText(remaining[..middle]) <= width) low = middle; else high = middle - 1;
                    }
                    var cut = Math.Max(1, low);
                    var space = remaining.LastIndexOf(' ', cut - 1, cut);
                    if (space > 0) cut = space;
                    result.Add(remaining[..cut]);
                    remaining = remaining[cut..].TrimStart();
                }
            }
            return result.Count == 0 ? [""] : result;
        }

        private void FillRect(float x, float top, float width, float height, SKColor color)
        {
            paint.Color = color; paint.Style = SKPaintStyle.Fill;
            canvas!.DrawRect(x, top, Math.Max(0, width), height, paint);
        }
        private void Text(string value, float x, float baseline, SKFont font, SKColor color)
        {
            paint.Color = color; paint.Style = SKPaintStyle.Fill;
            canvas!.DrawText(value, x, baseline, SKTextAlign.Left, font, paint);
        }
        public void Dispose()
        {
            if (canvas is not null) document.EndPage();
            document.Close(); document.Dispose();
            body.Dispose(); small.Dispose(); heading.Dispose(); large.Dispose(); strong.Dispose();
            face.Dispose(); boldFace.Dispose(); paint.Dispose();
        }
    }
}
