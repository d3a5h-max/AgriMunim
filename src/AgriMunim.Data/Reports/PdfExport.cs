using System.Globalization;
using System.Text;
using AgriMunim.Core.Reports;

namespace AgriMunim.Data.Reports;

/// <summary>
/// Minimal hand-written PDF 1.4 writer (Helvetica base fonts, no external packages).
/// Pages are A4 landscape, table headers repeat after a page break, money columns are right aligned
/// and prefixed with "Rs." in headings — Helvetica has no rupee glyph.
/// </summary>
public static class PdfExport
{
    private const double PageWidth = 841.89;
    private const double PageHeight = 595.28;
    private const double Margin = 36;
    private const double Bottom = 36;
    private const double Gap = 4;

    public static void Write(ReportDocument document, Stream output)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(output);

        var pages = Layout(document);
        AddPageNumbers(pages);
        var bytes = BuildPdf(pages);
        output.Write(bytes, 0, bytes.Length);
    }

    // -----------------------------------------------------------------------
    // Layout
    // -----------------------------------------------------------------------

    private static List<StringBuilder> Layout(ReportDocument document)
    {
        var pages = new List<StringBuilder>();
        var page = new StringBuilder();
        pages.Add(page);
        var y = PageHeight - Margin;

        Text(page, Margin, ref y, document.Title, 16, bold: true, advance: 23);
        Text(page, Margin, ref y, document.BusinessName, 11, bold: true, advance: 16);
        Text(page, Margin, ref y, document.DateRange, 10, bold: false, advance: 14);
        if (!string.IsNullOrWhiteSpace(document.FilterDescription))
        {
            Text(page, Margin, ref y, document.FilterDescription, 9, bold: false, advance: 14);
        }

        y -= 6;

        foreach (var section in document.Sections)
        {
            if (section.Columns.Count == 0)
            {
                continue;
            }

            var widths = ColumnWidths(section);
            var tableWidth = widths.Sum() + Gap * (widths.Count - 1);

            var startedNew = EnsureSpace(pages, ref page, ref y, 46, document, section, widths);
            if (!startedNew)
            {
                if (!string.IsNullOrWhiteSpace(section.Title))
                {
                    Text(page, Margin, ref y, section.Title, 11, bold: true, advance: 17);
                }

                DrawHeader(page, section, widths, tableWidth, ref y);
            }

            foreach (var row in section.Rows)
            {
                if (y < Bottom + 14)
                {
                    page = NewPage(pages, document, section, widths, out y);
                }

                DrawRow(page, row, section, widths, ref y, bold: false);
            }

            if (section.Totals is not null)
            {
                if (y < Bottom + 30)
                {
                    page = NewPage(pages, document, section, widths, out y);
                }

                DrawRule(page, Margin, y + 3, Margin + tableWidth);
                DrawRow(page, section.Totals, section, widths, ref y, bold: true);
            }

            y -= 9;
        }

        return pages;
    }

    private static StringBuilder NewPage(
        List<StringBuilder> pages,
        ReportDocument document,
        ReportSection section,
        IReadOnlyList<double> widths,
        out double y)
    {
        var page = new StringBuilder();
        pages.Add(page);
        y = PageHeight - Margin;
        Text(page, Margin, ref y, document.Title + " (continued)", 11, bold: true, advance: 17);
        if (!string.IsNullOrWhiteSpace(section.Title))
        {
            Text(page, Margin, ref y, section.Title, 10, bold: true, advance: 15);
        }

        var tableWidth = widths.Sum() + Gap * (widths.Count - 1);
        DrawHeader(page, section, widths, tableWidth, ref y);
        return page;
    }

    private static bool EnsureSpace(
        List<StringBuilder> pages,
        ref StringBuilder page,
        ref double y,
        double needed,
        ReportDocument document,
        ReportSection section,
        IReadOnlyList<double> widths)
    {
        if (y - needed >= Bottom)
        {
            return false;
        }

        page = NewPage(pages, document, section, widths, out y);
        return true;
    }

    private static void DrawHeader(
        StringBuilder page,
        ReportSection section,
        IReadOnlyList<double> widths,
        double tableWidth,
        ref double y)
    {
        var x = Margin;
        var rect = new StringBuilder();
        rect.Append("0.91 0.93 0.97 rg ")
            .Append(Number(x)).Append(' ').Append(Number(y - 4)).Append(' ')
            .Append(Number(tableWidth)).Append(" 15 re f 0 0 0 rg\n");
        page.Append(rect);

        for (var index = 0; index < section.Columns.Count; index++)
        {
            var column = section.Columns[index];
            var header = column.Format == ReportColumnFormat.Money && !column.Header.StartsWith("Rs.", StringComparison.Ordinal)
                ? "Rs. " + column.Header
                : column.Header;
            DrawCell(page, header, x, widths[index], column.Alignment, y, 9, bold: true);
            x += widths[index] + Gap;
        }

        DrawRule(page, Margin, y - 5, Margin + tableWidth);
        y -= 17;
    }

    private static void DrawRow(
        StringBuilder page,
        ReportRow row,
        ReportSection section,
        IReadOnlyList<double> widths,
        ref double y,
        bool bold)
    {
        var x = Margin;
        for (var index = 0; index < section.Columns.Count; index++)
        {
            var column = section.Columns[index];
            var cell = index < row.Cells.Count ? row.Cells[index] : ReportCell.Empty;
            var value = Display(cell, column);
            DrawCell(page, value, x, widths[index], column.Alignment, y, 9, bold);
            x += widths[index] + Gap;
        }

        y -= 13;
    }

    private static void DrawCell(
        StringBuilder page,
        string value,
        double x,
        double width,
        ReportAlignment alignment,
        double y,
        double size,
        bool bold)
    {
        var text = Fit(value, width, size, bold);
        var start = alignment switch
        {
            ReportAlignment.Right => x + width - Measure(text, size, bold),
            ReportAlignment.Center => x + (width - Measure(text, size, bold)) / 2,
            _ => x
        };

        Text(page, start, y, text, size, bold);
    }

    private static void DrawRule(StringBuilder page, double x1, double y, double x2)
    {
        page.Append("0.6 w 0.6 G ")
            .Append(Number(x1)).Append(' ').Append(Number(y)).Append(" m ")
            .Append(Number(x2)).Append(' ').Append(Number(y)).Append(" l S 0 G\n");
    }

    private static void Text(StringBuilder page, double x, double y, string text, double size, bool bold)
    {
        page.Append("BT /").Append(bold ? "F2" : "F1").Append(' ')
            .Append(Number(size)).Append(" Tf 1 0 0 1 ")
            .Append(Number(x)).Append(' ').Append(Number(y))
            .Append(" Tm (").Append(PdfText(text)).Append(") Tj ET\n");
    }

    private static void Text(StringBuilder page, double x, ref double y, string text, double size, bool bold, double advance)
    {
        Text(page, x, y, text, size, bold);
        y -= advance;
    }

    private static IReadOnlyList<double> ColumnWidths(ReportSection section)
    {
        var usable = PageWidth - Margin * 2;
        var gaps = Gap * (section.Columns.Count - 1);
        var fixedWidth = section.Columns.Sum(column => column.Format switch
        {
            ReportColumnFormat.Money => 86d,
            ReportColumnFormat.Number => 62d,
            _ => 0d
        });
        var textCount = section.Columns.Count(column => column.Format == ReportColumnFormat.Text);
        var remaining = Math.Max(60, usable - gaps - fixedWidth);
        var textWidth = textCount == 0 ? 0 : remaining / textCount;

        var widths = section.Columns.Select(column => column.Format switch
        {
            ReportColumnFormat.Money => 86d,
            ReportColumnFormat.Number => 62d,
            _ => textWidth
        }).ToList();

        var total = widths.Sum() + gaps;
        if (total > usable)
        {
            var scale = usable / total;
            widths = widths.Select(width => width * scale).ToList();
        }

        return widths;
    }

    private static string Display(ReportCell cell, ReportColumn column) => column.Format switch
    {
        ReportColumnFormat.Money when cell.MoneyPaise.HasValue =>
            (cell.MoneyPaise.Value / 100m).ToString("0.00", CultureInfo.InvariantCulture),
        ReportColumnFormat.Number when cell.Number.HasValue =>
            cell.Number.Value.ToString("0.##", CultureInfo.InvariantCulture),
        _ => cell.Text
    };

    private static string Fit(string value, double width, double size, bool bold)
    {
        value ??= string.Empty;
        if (Measure(value, size, bold) <= width)
        {
            return value;
        }

        const string suffix = "...";
        var limit = Math.Max(0, value.Length - 1);
        while (limit > 0 && Measure(value[..limit] + suffix, size, bold) > width)
        {
            limit--;
        }

        return limit <= 0 ? string.Empty : value[..limit] + suffix;
    }

    /// <summary>Helvetica width approximation, adequate for column alignment and truncation.</summary>
    private static double Measure(string value, double size, bool bold)
    {
        var factor = bold ? 0.55 : 0.51;
        var width = 0d;
        foreach (var character in value)
        {
            width += character switch
            {
                'i' or 'l' or 'I' or 'j' or '.' or ',' or ' ' => 0.30,
                'm' or 'w' or 'M' or 'W' => 0.85,
                >= 'A' and <= 'Z' => 0.68,
                >= '0' and <= '9' => 0.56,
                _ => factor
            } * size;
        }

        return width;
    }

    private static void AddPageNumbers(List<StringBuilder> pages)
    {
        for (var index = 0; index < pages.Count; index++)
        {
            var label = string.Create(CultureInfo.InvariantCulture, $"Page {index + 1} of {pages.Count}");
            var x = PageWidth - Margin - Measure(label, 8, false);
            Text(pages[index], x, 18, label, 8, false);
        }
    }

    // -----------------------------------------------------------------------
    // PDF object assembly
    // -----------------------------------------------------------------------

    private static byte[] BuildPdf(List<StringBuilder> pages)
    {
        var stream = new MemoryStream();
        void Raw(string text) => stream.Write(Encoding.Latin1.GetBytes(text));

        Raw("%PDF-1.4\n");
        stream.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A });

        var objectCount = 4 + pages.Count * 2;
        var offsets = new long[objectCount + 1];

        void BeginObject(int id)
        {
            offsets[id] = stream.Position;
            Raw($"{id} 0 obj\n");
        }

        BeginObject(1);
        Raw("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        BeginObject(2);
        var kids = string.Join(" ", Enumerable.Range(0, pages.Count).Select(index => $"{6 + index * 2} 0 R"));
        Raw($"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>\nendobj\n");

        BeginObject(3);
        Raw("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj\n");

        BeginObject(4);
        Raw("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>\nendobj\n");

        for (var index = 0; index < pages.Count; index++)
        {
            var contentId = 5 + index * 2;
            var pageId = 6 + index * 2;
            var content = Encoding.Latin1.GetBytes(pages[index].ToString());

            BeginObject(contentId);
            Raw($"<< /Length {content.Length} >>\nstream\n");
            stream.Write(content, 0, content.Length);
            Raw("\nendstream\nendobj\n");

            BeginObject(pageId);
            Raw($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Number(PageWidth)} {Number(PageHeight)}] " +
                $"/Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {contentId} 0 R >>\nendobj\n");
        }

        var xrefOffset = stream.Position;
        Raw($"xref\n0 {objectCount + 1}\n");
        Raw("0000000000 65535 f \n");
        for (var id = 1; id <= objectCount; id++)
        {
            Raw($"{offsets[id]:D10} 00000 n \n");
        }

        Raw($"trailer\n<< /Size {objectCount + 1} /Root 1 0 R >>\n");
        Raw($"startxref\n{xrefOffset}\n%%EOF\n");

        return stream.ToArray();
    }

    private static string PdfText(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value ?? string.Empty)
        {
            _ = character switch
            {
                '\\' => builder.Append("\\\\"),
                '(' => builder.Append("\\("),
                ')' => builder.Append("\\)"),
                '\r' or '\n' or '\t' => builder.Append(' '),
                < ' ' or > '~' => builder.Append('?'),
                _ => builder.Append(character)
            };
        }

        return builder.ToString();
    }

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
