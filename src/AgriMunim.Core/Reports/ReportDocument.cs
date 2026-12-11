using System.Globalization;

namespace AgriMunim.Core.Reports;

public enum ReportColumnFormat
{
    Text = 0,
    Number = 1,
    Money = 2
}

public enum ReportAlignment
{
    Left = 0,
    Center = 1,
    Right = 2
}

/// <summary>One printable column. Money is fed to writers as integer paise.</summary>
public sealed record ReportColumn(
    string Header,
    ReportColumnFormat Format = ReportColumnFormat.Text,
    ReportAlignment Alignment = ReportAlignment.Left)
{
    public static ReportColumn Text(string header) => new(header, ReportColumnFormat.Text, ReportAlignment.Left);

    public static ReportColumn Number(string header) => new(header, ReportColumnFormat.Number, ReportAlignment.Right);

    public static ReportColumn Money(string header) => new(header, ReportColumnFormat.Money, ReportAlignment.Right);
}

/// <summary>
/// One cell. <see cref="Text"/> is the display fallback, <see cref="Number"/> carries a plain decimal and
/// <see cref="MoneyPaise"/> carries integer paise so writers never round-trip through a double.
/// </summary>
public sealed record ReportCell(string Text, decimal? Number = null, long? MoneyPaise = null)
{
    public static ReportCell FromText(string? text) => new(text ?? string.Empty);

    public static ReportCell FromNumber(decimal value, string? text = null) =>
        new(text ?? value.ToString("0.##", CultureInfo.InvariantCulture), value);

    public static ReportCell FromMoney(long paise, string? text = null) =>
        new(text ?? (paise / 100m).ToString("0.00", CultureInfo.InvariantCulture), MoneyPaise: paise);

    public static ReportCell Empty { get; } = new(string.Empty);
}

public sealed record ReportRow(IReadOnlyList<ReportCell> Cells)
{
    public static ReportRow Of(params ReportCell[] cells) => new(cells);
}

/// <summary>A titled table. <see cref="Totals"/> is rendered as a bold footer row.</summary>
public sealed record ReportSection(
    string Title,
    IReadOnlyList<ReportColumn> Columns,
    IReadOnlyList<ReportRow> Rows,
    ReportRow? Totals = null);

/// <summary>
/// The single shape every export writer consumes, so the UI builds a report once and can emit
/// CSV, Excel XML and PDF from the same object. Money cells always carry paise.
/// </summary>
public sealed record ReportDocument(
    string Title,
    string BusinessName,
    string DateRange,
    string FilterDescription,
    IReadOnlyList<ReportSection> Sections);
