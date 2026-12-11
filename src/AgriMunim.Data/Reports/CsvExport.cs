using System.Text;
using AgriMunim.Core.Reports;

namespace AgriMunim.Data.Reports;

/// <summary>
/// RFC 4180 CSV. The stream starts with a UTF-8 BOM so Excel opens Marathi/Hindi text correctly.
/// </summary>
public static class CsvExport
{
    public static void Write(ReportDocument document, Stream output)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(output);

        using var writer = new StreamWriter(output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), 4096, leaveOpen: true)
        {
            NewLine = "\r\n"
        };

        writer.WriteLine(Escape(document.Title));
        writer.WriteLine(Escape(document.BusinessName));
        writer.WriteLine(Escape(document.DateRange));
        if (!string.IsNullOrWhiteSpace(document.FilterDescription))
        {
            writer.WriteLine(Escape(document.FilterDescription));
        }

        writer.WriteLine();

        for (var index = 0; index < document.Sections.Count; index++)
        {
            var section = document.Sections[index];
            if (!string.IsNullOrWhiteSpace(section.Title))
            {
                writer.WriteLine(Escape(section.Title));
            }

            writer.WriteLine(string.Join(",", section.Columns.Select(column => Escape(column.Header))));
            foreach (var row in section.Rows)
            {
                writer.WriteLine(string.Join(",", Cells(row, section)));
            }

            if (section.Totals is not null)
            {
                writer.WriteLine(string.Join(",", Cells(section.Totals, section)));
            }

            if (index != document.Sections.Count - 1)
            {
                writer.WriteLine();
            }
        }

        writer.Flush();
    }

    private static IEnumerable<string> Cells(ReportRow row, ReportSection section)
    {
        for (var index = 0; index < section.Columns.Count; index++)
        {
            var column = section.Columns[index];
            var cell = index < row.Cells.Count ? row.Cells[index] : ReportCell.Empty;
            yield return Escape(Display(cell, column));
        }
    }

    private static string Display(ReportCell cell, ReportColumn column) => column.Format switch
    {
        ReportColumnFormat.Money when cell.MoneyPaise.HasValue =>
            (cell.MoneyPaise.Value / 100m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
        ReportColumnFormat.Number when cell.Number.HasValue =>
            cell.Number.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
        _ => cell.Text
    };

    /// <summary>Quote a field when it contains a comma, a quote, CR or LF; double embedded quotes.</summary>
    public static string Escape(string value)
    {
        value = GuardFormula(value ?? string.Empty);
        if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    /// <summary>
    /// A cell that starts with = + - @ or a tab is run as a formula when the file is opened in Excel,
    /// so such text gets a leading apostrophe; plain numbers keep their sign.
    /// </summary>
    private static string GuardFormula(string value)
    {
        if (value.Length == 0) return value;

        var first = value[0];
        if (first is not ('=' or '+' or '-' or '@' or '\t' or '\r')) return value;

        if (first is '-' or '+' &&
            decimal.TryParse(value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            return value;
        }

        return "'" + value;
    }
}
