using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AgriMunim.Core.Billing;
using AgriMunim.Core.Money;
using AgriMunim.Data.Reports;

namespace AgriMunim.Desktop.Services;

/// <summary>One layout for preview, printer and PDF, so all three show the same bill.</summary>
public static class InvoiceDocumentBuilder
{
    private static readonly FontFamily Family = new("Segoe UI, Nirmala UI, Mangal, Arial");
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(90, 90, 90));
    private static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(180, 180, 180));

    public const double Dpi = 200;

    public static (double Width, double Height) PageSize(InvoicePaper paper) => paper switch
    {
        InvoicePaper.A5 => (559.37, 793.70),
        InvoicePaper.Thermal80 => (302.36, 1700),
        InvoicePaper.Thermal58 => (219.21, 1700),
        _ => (793.70, 1122.52)
    };

    public static FlowDocument Build(InvoicePrintModel model, double? width = null, double? height = null)
    {
        var (paperWidth, paperHeight) = PageSize(model.Paper);
        var thermal = InvoicePapers.IsThermal(model.Paper);
        var pageWidth = width ?? paperWidth;
        var pageHeight = height ?? paperHeight;
        var margin = thermal ? 10d : 36d;

        var document = new FlowDocument
        {
            PageWidth = pageWidth,
            PageHeight = pageHeight,
            PagePadding = new Thickness(margin),
            ColumnWidth = pageWidth,
            FontFamily = Family,
            FontSize = thermal ? 10 : 11.5,
            Foreground = Brushes.Black,
            Background = Brushes.White
        };

        document.Blocks.Add(new Paragraph(new Run(model.ShopName))
        {
            FontSize = thermal ? 14 : 20,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 2)
        });

        foreach (var detail in model.ShopDetails)
        {
            document.Blocks.Add(Small(detail, TextAlignment.Center));
        }

        document.Blocks.Add(new Paragraph(new Run(model.Title))
        {
            FontSize = thermal ? 11 : 13,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 8, 0, 4),
            BorderBrush = Rule,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 0, 0, 4)
        });

        if (model.CancelledNotice is not null)
        {
            document.Blocks.Add(new Paragraph(new Run(model.CancelledNotice))
            {
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.Firebrick,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 2, 0, 4)
            });
        }

        document.Blocks.Add(MetaLine(model));
        var customer = string.Join(", ", new[] { model.CustomerName }.Concat(model.CustomerDetails));
        document.Blocks.Add(Small($"{model.CustomerHeading}: {customer}", TextAlignment.Left, new Thickness(0, 0, 0, 6)));

        if (thermal)
        {
            document.Blocks.Add(StackedLines(model));
        }
        else
        {
            document.Blocks.Add(ItemsTable(model, pageWidth - margin * 2));
        }

        document.Blocks.Add(TotalsTable(model, pageWidth - margin * 2, thermal));

        document.Blocks.Add(new Paragraph(new Run($"{model.AmountInWordsLabel}: {model.AmountInWordsText}"))
        {
            FontSize = 9,
            FontStyle = FontStyles.Italic,
            Margin = new Thickness(0, 8, 0, 2)
        });
        document.Blocks.Add(Small(model.FooterNote, TextAlignment.Center, new Thickness(0, 10, 0, 0)));

        return document;
    }

    private static Paragraph Small(string text, TextAlignment align, Thickness? margin = null) =>
        new(new Run(text))
        {
            FontSize = 9.5,
            Foreground = Muted,
            TextAlignment = align,
            Margin = margin ?? new Thickness(0, 0, 0, 1)
        };

    private static Paragraph MetaLine(InvoicePrintModel model)
    {
        var parts = model.Meta.Select(field => $"{field.Label}: {field.Value}");
        return new Paragraph(new Run(string.Join("    ", parts)))
        {
            FontSize = 10,
            Margin = new Thickness(0, 2, 0, 2)
        };
    }

    private static Table ItemsTable(InvoicePrintModel model, double usable)
    {
        var widths = new[] { 0.36, 0.14, 0.13, 0.12, 0.09, 0.16 };
        var table = NewTable(widths.Select(fraction => fraction * usable).ToArray());

        var header = new TableRow { Background = Brushes.WhiteSmoke };
        for (var index = 0; index < model.ItemHeaders.Count; index++)
        {
            header.Cells.Add(Cell(model.ItemHeaders[index], bold: true, align: index >= 2 ? TextAlignment.Right : TextAlignment.Left));
        }

        var group = new TableRowGroup();
        group.Rows.Add(header);
        foreach (var line in model.Lines)
        {
            var row = new TableRow();
            row.Cells.Add(Cell(line.Description));
            row.Cells.Add(Cell(line.Batch));
            row.Cells.Add(Cell(line.Quantity, align: TextAlignment.Right));
            row.Cells.Add(Cell(line.Rate, align: TextAlignment.Right));
            row.Cells.Add(Cell(line.Gst, align: TextAlignment.Right));
            row.Cells.Add(Cell(line.Amount, align: TextAlignment.Right));
            group.Rows.Add(row);
        }

        table.RowGroups.Add(group);
        table.Margin = new Thickness(0, 0, 0, 6);
        return table;
    }

    private static Table StackedLines(InvoicePrintModel model)
    {
        var table = NewTable(new[] { 1d });
        var group = new TableRowGroup();
        var first = true;
        foreach (var line in model.Lines)
        {
            if (!first)
            {
                var separator = new TableRow();
                separator.Cells.Add(Cell(string.Empty));
                separator.Cells[0].BorderThickness = new Thickness(0, 1, 0, 0);
                separator.Cells[0].BorderBrush = Rule;
                group.Rows.Add(separator);
            }

            var description = new TableRow();
            description.Cells.Add(Cell(line.Description, bold: true));
            group.Rows.Add(description);

            var detail = new TableRow();
            var text = $"{line.Quantity} x {line.Rate}  ({line.Gst})";
            detail.Cells.Add(Cell(text, align: TextAlignment.Left, size: 9));
            detail.Cells[0].TextAlignment = TextAlignment.Left;
            var amountRow = new TableRow();
            amountRow.Cells.Add(Cell(line.Amount, align: TextAlignment.Right, bold: true));
            group.Rows.Add(detail);
            group.Rows.Add(amountRow);
            first = false;
        }

        table.RowGroups.Add(group);
        return table;
    }

    private static Table TotalsTable(InvoicePrintModel model, double usable, bool thermal)
    {
        var table = NewTable(new[] { usable * 0.68, usable * 0.32 });
        table.Margin = new Thickness(0, 5, 0, 0);
        var group = new TableRowGroup();
        for (var index = 0; index < model.Totals.Count; index++)
        {
            var total = model.Totals[index];
            var strong = index == model.Totals.Count - 1;
            var row = new TableRow();
            row.Cells.Add(Cell(total.Label, bold: strong, align: TextAlignment.Right, size: thermal ? 9.5 : 10.5));
            row.Cells.Add(Cell(total.Value, bold: strong, align: TextAlignment.Right, size: thermal ? 9.5 : 10.5));
            group.Rows.Add(row);
        }

        table.RowGroups.Add(group);
        return table;
    }

    private static Table NewTable(double[] widths)
    {
        var table = new Table { CellSpacing = 0 };
        foreach (var width in widths)
        {
            table.Columns.Add(new TableColumn { Width = new GridLength(width) });
        }

        return table;
    }

    private static TableCell Cell(string text, bool bold = false, TextAlignment align = TextAlignment.Left, double size = 10) =>
        new(new Paragraph(new Run(text))
        {
            FontSize = size,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextAlignment = align,
            Margin = new Thickness(0, 1, 2, 1)
        })
        {
            Padding = new Thickness(2, 1, 2, 1),
            TextAlignment = align
        };

    public static string SuggestedFileName(InvoicePrintModel model)
    {
        var safe = string.Concat(model.Meta[0].Value.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
        return safe + ".pdf";
    }
}

public static class InvoicePrinter
{
    public static void Print(InvoicePrintModel model) =>
        DocumentPages.Print(InvoiceDocumentBuilder.Build(model), model.Meta[0].Value);

    public static void SavePdf(InvoicePrintModel model, string path) =>
        DocumentPages.SavePdf(InvoiceDocumentBuilder.Build(model), model.Paper, path);
}

/// <summary>Shared printing and PDF rendering for invoices and receipts.</summary>
public static class DocumentPages
{
    public static void Print(FlowDocument document, string jobName)
    {
        var dialog = new System.Windows.Controls.PrintDialog();
        if (dialog.ShowDialog() != true) return;

        document.PageWidth = dialog.PrintableAreaWidth;
        document.PageHeight = dialog.PrintableAreaHeight;
        document.PagePadding = new Thickness(16);
        dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, jobName);
    }

    public static void SavePdf(FlowDocument document, InvoicePaper paper, string path)
    {
        var (pageWidth, pageHeight) = InvoiceDocumentBuilder.PageSize(paper);
        var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
        paginator.PageSize = new Size(pageWidth, pageHeight);
        paginator.ComputePageCount();

        var pages = new List<ImagePdfPage>();
        for (var index = 0; index < paginator.PageCount; index++)
        {
            using var page = paginator.GetPage(index);
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawRectangle(Brushes.White, null, new Rect(0, 0, pageWidth, pageHeight));
                var brush = new VisualBrush(page.Visual) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
                context.DrawRectangle(brush, null, new Rect(0, 0, pageWidth, pageHeight));
            }

            var pixelWidth = (int)Math.Ceiling(pageWidth * InvoiceDocumentBuilder.Dpi / 96);
            var pixelHeight = (int)Math.Ceiling(pageHeight * InvoiceDocumentBuilder.Dpi / 96);
            var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, InvoiceDocumentBuilder.Dpi, InvoiceDocumentBuilder.Dpi, PixelFormats.Pbgra32);
            bitmap.Render(visual);

            var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var image = new MemoryStream();
            encoder.Save(image);

            pages.Add(new ImagePdfPage(
                image.ToArray(),
                pixelWidth,
                pixelHeight,
                pageWidth * 72 / 96,
                pageHeight * 72 / 96));
        }

        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        using var output = File.Create(path);
        ImagePdf.Write(pages, output);
    }
}
