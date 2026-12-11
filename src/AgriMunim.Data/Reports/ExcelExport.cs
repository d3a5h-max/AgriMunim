using System.Globalization;
using System.Text;
using System.Xml;
using AgriMunim.Core.Reports;

namespace AgriMunim.Data.Reports;

/// <summary>
/// SpreadsheetML 2003 XML workbook (.xls) written with the BCL only. Opens in Excel, WPS and LibreOffice;
/// header rows are bold, numbers are Number cells and money is formatted to two decimals in rupees.
/// </summary>
public static class ExcelExport
{
    private const string SpreadsheetNs = "urn:schemas-microsoft-com:office:spreadsheet";
    private const string SsNs = "urn:schemas-microsoft-com:office:spreadsheet";

    public static void Write(ReportDocument document, Stream output)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(output);

        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            CloseOutput = false
        };

        using (var writer = XmlWriter.Create(output, settings))
        {
            writer.WriteProcessingInstruction("xml", "version=\"1.0\"");
            writer.WriteProcessingInstruction("mso-application", "progid=\"Excel.Sheet\"");

            writer.WriteStartElement("Workbook", SpreadsheetNs);
            writer.WriteAttributeString("xmlns", "ss", null, SsNs);

            WriteStyles(writer);

            writer.WriteStartElement("Worksheet", SpreadsheetNs);
            writer.WriteAttributeString("ss", "Name", SsNs, "Report");

            var columnCount = document.Sections.Count == 0
                ? 1
                : document.Sections.Max(section => section.Columns.Count);

            writer.WriteStartElement("Table", SpreadsheetNs);
            for (var index = 0; index < columnCount; index++)
            {
                writer.WriteStartElement("Column", SpreadsheetNs);
                writer.WriteAttributeString("ss", "Width", SsNs, "130");
                writer.WriteEndElement();
            }

            WriteMergedText(writer, document.Title, "sTitle", columnCount);
            WriteMergedText(writer, document.BusinessName, "sSubTitle", columnCount);
            WriteMergedText(writer, document.DateRange, "sText", columnCount);
            if (!string.IsNullOrWhiteSpace(document.FilterDescription))
            {
                WriteMergedText(writer, document.FilterDescription, "sText", columnCount);
            }

            WriteEmptyRow(writer, columnCount);

            foreach (var section in document.Sections)
            {
                if (!string.IsNullOrWhiteSpace(section.Title))
                {
                    WriteMergedText(writer, section.Title, "sSection", columnCount);
                }

                writer.WriteStartElement("Row", SpreadsheetNs);
                foreach (var column in section.Columns)
                {
                    WriteCell(writer, ReportCell.FromText(column.Header), column, "sHeader");
                }

                writer.WriteEndElement();

                foreach (var row in section.Rows)
                {
                    WriteRow(writer, row, section, total: false);
                }

                if (section.Totals is not null)
                {
                    WriteRow(writer, section.Totals, section, total: true);
                }

                WriteEmptyRow(writer, columnCount);
            }

            writer.WriteEndElement(); // Table
            writer.WriteEndElement(); // Worksheet
            writer.WriteEndElement(); // Workbook
        }
    }

    private static void WriteStyles(XmlWriter writer)
    {
        writer.WriteStartElement("Styles", SpreadsheetNs);

        WriteStyle(writer, "sTitle", bold: true, size: 14, format: null);
        WriteStyle(writer, "sSubTitle", bold: true, size: 11, format: null);
        WriteStyle(writer, "sSection", bold: true, size: 11, format: null);
        WriteStyle(writer, "sText", bold: false, size: 10, format: null);
        WriteStyle(writer, "sHeader", bold: true, size: 10, format: null, background: "#D9E1F2");
        WriteStyle(writer, "sNumber", bold: false, size: 10, format: "0.##");
        WriteStyle(writer, "sMoney", bold: false, size: 10, format: "#,##0.00");
        WriteStyle(writer, "sTotalText", bold: true, size: 10, format: null);
        WriteStyle(writer, "sTotalNumber", bold: true, size: 10, format: "0.##");
        WriteStyle(writer, "sTotalMoney", bold: true, size: 10, format: "#,##0.00");

        writer.WriteEndElement();
    }

    private static void WriteStyle(XmlWriter writer, string id, bool bold, int size, string? format, string? background = null)
    {
        writer.WriteStartElement("Style", SpreadsheetNs);
        writer.WriteAttributeString("ss", "ID", SsNs, id);

        writer.WriteStartElement("Font", SpreadsheetNs);
        writer.WriteAttributeString("ss", "Bold", SsNs, bold ? "1" : "0");
        writer.WriteAttributeString("ss", "FontName", SsNs, "Arial");
        writer.WriteAttributeString("ss", "Size", SsNs, size.ToString(CultureInfo.InvariantCulture));
        writer.WriteEndElement();

        if (format is not null)
        {
            writer.WriteStartElement("NumberFormat", SpreadsheetNs);
            writer.WriteAttributeString("ss", "Format", SsNs, format);
            writer.WriteEndElement();
        }

        if (background is not null)
        {
            writer.WriteStartElement("Interior", SpreadsheetNs);
            writer.WriteAttributeString("ss", "Color", SsNs, background);
            writer.WriteAttributeString("ss", "Pattern", SsNs, "Solid");
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
    }

    private static void WriteRow(XmlWriter writer, ReportRow row, ReportSection section, bool total)
    {
        writer.WriteStartElement("Row", SpreadsheetNs);
        for (var index = 0; index < section.Columns.Count; index++)
        {
            var column = section.Columns[index];
            var cell = index < row.Cells.Count ? row.Cells[index] : ReportCell.Empty;
            var style = StyleFor(column.Format, total);
            WriteCell(writer, cell, column, style);
        }

        writer.WriteEndElement();
    }

    private static void WriteCell(XmlWriter writer, ReportCell cell, ReportColumn column, string style)
    {
        writer.WriteStartElement("Cell", SpreadsheetNs);
        writer.WriteAttributeString("ss", "StyleID", SsNs, style);

        if (column.Format == ReportColumnFormat.Money && cell.MoneyPaise.HasValue)
        {
            WriteData(writer, "Number", (cell.MoneyPaise.Value / 100m).ToString(CultureInfo.InvariantCulture));
        }
        else if (column.Format == ReportColumnFormat.Number && cell.Number.HasValue)
        {
            WriteData(writer, "Number", cell.Number.Value.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            WriteData(writer, "String", cell.Text);
        }

        writer.WriteEndElement();
    }

    private static void WriteData(XmlWriter writer, string type, string value)
    {
        writer.WriteStartElement("Data", SpreadsheetNs);
        writer.WriteAttributeString("ss", "Type", SsNs, type);
        writer.WriteString(value);
        writer.WriteEndElement();
    }

    private static void WriteMergedText(XmlWriter writer, string text, string style, int columns)
    {
        writer.WriteStartElement("Row", SpreadsheetNs);
        writer.WriteStartElement("Cell", SpreadsheetNs);
        writer.WriteAttributeString("ss", "StyleID", SsNs, style);
        writer.WriteAttributeString("ss", "MergeAcross", SsNs, Math.Max(0, columns - 1).ToString(CultureInfo.InvariantCulture));
        WriteData(writer, "String", text);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteEmptyRow(XmlWriter writer, int columns)
    {
        writer.WriteStartElement("Row", SpreadsheetNs);
        for (var index = 0; index < columns; index++)
        {
            writer.WriteStartElement("Cell", SpreadsheetNs);
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
    }

    private static string StyleFor(ReportColumnFormat format, bool total) => format switch
    {
        ReportColumnFormat.Money => total ? "sTotalMoney" : "sMoney",
        ReportColumnFormat.Number => total ? "sTotalNumber" : "sNumber",
        _ => total ? "sTotalText" : "sText"
    };
}
