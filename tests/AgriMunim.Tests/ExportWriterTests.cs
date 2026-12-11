using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AgriMunim.Core.Reports;
using AgriMunim.Data.Reports;
using Xunit;

namespace AgriMunim.Tests;

public sealed class ExportWriterTests
{
    private static ReportDocument Document(int rowCount = 2, string specialText = "Shop Road")
    {
        var rows = new List<ReportRow>();
        for (var index = 0; index < rowCount; index++)
        {
            rows.Add(ReportRow.Of(
                ReportCell.FromText(index == 0 ? specialText : $"2026-11-{index + 1:00}"),
                ReportCell.FromNumber(index + 1),
                ReportCell.FromMoney((index + 1) * 12_345L)));
        }

        return new ReportDocument(
            "Sales Report",
            "Shree Agri Seva",
            "01-11-2026 to 29-11-2026",
            "Payment method: All",
            new[]
            {
                new ReportSection(
                    "Sales by day",
                    new[]
                    {
                        ReportColumn.Text("Customer"),
                        ReportColumn.Number("Bills"),
                        ReportColumn.Money("Amount")
                    },
                    rows,
                    ReportRow.Of(
                        ReportCell.FromText("Total"),
                        ReportCell.FromNumber(rowCount),
                        ReportCell.FromMoney(rowCount * 12_345L))),
                new ReportSection(
                    "Sales by method",
                    new[]
                    {
                        ReportColumn.Text("Method"),
                        ReportColumn.Money("Collected")
                    },
                    new[]
                    {
                        ReportRow.Of(ReportCell.FromText("Cash"), ReportCell.FromMoney(12_345)),
                        ReportRow.Of(ReportCell.FromText("Upi"), ReportCell.FromMoney(6_789))
                    })
            });
    }

    [Fact]
    public void Csv_is_utf8_bom_rfc4180_and_round_trips()
    {
        var special = "Shop, \"Main\"\nRoad";
        using var stream = new MemoryStream();
        CsvExport.Write(Document(3, special), stream);

        var bytes = stream.ToArray();
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var rows = ParseCsv(text);

        Assert.Equal("Sales Report", rows[0][0]);
        Assert.Equal("Shree Agri Seva", rows[1][0]);
        Assert.Contains(rows, row => row.Count == 3 && row[0] == special);
        Assert.Contains(rows, row => row.Count == 3 && row[2] == "123.45");
        Assert.Contains(rows, row => row.Count == 2 && row[0] == "Cash" && row[1] == "123.45");
        Assert.Contains(rows, row => row.Count == 3 && row[0] == "Total" && row[2] == "370.35");
    }

    [Fact]
    public void Csv_escape_quotes_only_when_needed()
    {
        Assert.Equal("plain", CsvExport.Escape("plain"));
        Assert.Equal("\"a,b\"", CsvExport.Escape("a,b"));
        Assert.Equal("\"a\"\"b\"", CsvExport.Escape("a\"b"));
        Assert.Equal("\"a\nb\"", CsvExport.Escape("a\nb"));
    }

    [Fact]
    public void Excel_is_well_formed_spreadsheetml_with_number_and_money_cells()
    {
        using var stream = new MemoryStream();
        ExcelExport.Write(Document(2), stream);
        stream.Position = 0;

        var document = XDocument.Load(stream);
        var ns = XNamespace.Get("urn:schemas-microsoft-com:office:spreadsheet");
        var ss = XNamespace.Get("urn:schemas-microsoft-com:office:spreadsheet");

        Assert.Equal("Workbook", document.Root!.Name.LocalName);
        Assert.Equal("Worksheet", document.Root.Element(ns + "Worksheet")!.Name.LocalName);

        var styles = document.Root.Element(ns + "Styles")!;
        var headerStyle = styles.Elements(ns + "Style").Single(element => (string?)element.Attribute(ss + "ID") == "sHeader");
        Assert.Equal("1", (string?)headerStyle.Element(ns + "Font")!.Attribute(ss + "Bold"));

        var data = document.Descendants(ns + "Data").ToList();
        Assert.Contains(data, cell => (string?)cell.Attribute(ss + "Type") == "Number" && cell.Value == "1");
        Assert.Contains(data, cell => (string?)cell.Attribute(ss + "Type") == "Number" && cell.Value == "123.45");
        Assert.Contains(data, cell => (string?)cell.Attribute(ss + "Type") == "String" && cell.Value == "Sales by day");
        Assert.Contains(data, cell => cell.Value == "Total");
    }

    [Fact]
    public void Pdf_has_valid_header_xref_offsets_and_eof()
    {
        using var stream = new MemoryStream();
        PdfExport.Write(Document(5), stream);
        var bytes = stream.ToArray();
        var text = Encoding.Latin1.GetString(bytes);

        Assert.StartsWith("%PDF-1.4", text);
        Assert.EndsWith("%%EOF\n", text);
        Assert.Contains("Rs. Amount", text);
        Assert.DoesNotContain("₹", text);

        AssertXrefOffsets(text);

        var pageCount = Regex.Matches(text, @"/Type /Page\b").Count;
        Assert.Single(Regex.Matches(text, @"/Type /Pages\b"));
        Assert.True(pageCount >= 1);
        Assert.Contains($"/Count {pageCount}", text);
    }

    [Fact]
    public void Pdf_breaks_large_tables_across_pages_and_repeats_the_header()
    {
        using var stream = new MemoryStream();
        PdfExport.Write(Document(120), stream);
        var text = Encoding.Latin1.GetString(stream.ToArray());

        var pageCount = Regex.Matches(text, @"/Type /Page\b").Count;
        Assert.True(pageCount > 1);

        // The money header appears once per page, proving the table header is repeated after every break.
        Assert.Equal(pageCount, Regex.Matches(text, @"Rs\. Amount").Count);
        AssertXrefOffsets(text);
    }

    private static void AssertXrefOffsets(string text)
    {
        var startxrefIndex = text.LastIndexOf("startxref", StringComparison.Ordinal);
        Assert.True(startxrefIndex > 0);

        var afterStart = text[(startxrefIndex + "startxref".Length)..].TrimStart('\r', '\n');
        var xrefOffset = int.Parse(afterStart[..afterStart.IndexOf('\n')].Trim());

        var xref = text[xrefOffset..];
        Assert.StartsWith("xref\n", xref);

        var lines = xref.Split('\n');
        var count = int.Parse(lines[1].Split(' ')[1]);

        for (var id = 1; id < count; id++)
        {
            var entry = lines[2 + id];
            Assert.Equal(20, entry.Length + 1);
            var offset = int.Parse(entry[..10]);
            Assert.StartsWith($"{id} 0 obj", text[offset..]);
        }
    }

    private static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var value = new StringBuilder();
        var quoted = false;

        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quoted)
            {
                if (character == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"')
                    {
                        value.Append('"');
                        index++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    value.Append(character);
                }

                continue;
            }

            switch (character)
            {
                case '"':
                    quoted = true;
                    break;
                case ',':
                    row.Add(value.ToString());
                    value.Clear();
                    break;
                case '\r':
                    if (index + 1 < text.Length && text[index + 1] == '\n')
                    {
                        index++;
                    }

                    row.Add(value.ToString());
                    value.Clear();
                    rows.Add(row);
                    row = new List<string>();
                    break;
                case '\n':
                    row.Add(value.ToString());
                    value.Clear();
                    rows.Add(row);
                    row = new List<string>();
                    break;
                default:
                    value.Append(character);
                    break;
            }
        }

        if (value.Length > 0 || row.Count > 0)
        {
            row.Add(value.ToString());
            rows.Add(row);
        }

        return rows;
    }

    [Fact]
    public void Text_that_looks_like_a_formula_is_written_as_text()
    {
        using var stream = new MemoryStream();
        CsvExport.Write(Document(1, "=1+1"), stream);

        var csv = Encoding.UTF8.GetString(stream.ToArray());

        Assert.Contains("'=1+1", csv);
    }

    [Fact]
    public void Text_without_a_leading_formula_character_is_left_alone()
    {
        using var stream = new MemoryStream();
        CsvExport.Write(Document(1, "Shop Road"), stream);

        var csv = Encoding.UTF8.GetString(stream.ToArray());

        Assert.DoesNotContain("'Shop Road", csv);
    }
}
