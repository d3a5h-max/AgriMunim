using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using AgriMunim.Core.Billing;

namespace AgriMunim.Desktop.Services;

public static class ReceiptDocumentBuilder
{
    private static readonly FontFamily Family = new("Segoe UI, Nirmala UI, Mangal, Arial");
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(90, 90, 90));

    public static FlowDocument Build(ReceiptPrintModel model)
    {
        var (pageWidth, pageHeight) = InvoiceDocumentBuilder.PageSize(model.Paper);
        var thermal = InvoicePapers.IsThermal(model.Paper);
        var margin = thermal ? 10d : 36d;

        var document = new FlowDocument
        {
            PageWidth = pageWidth,
            PageHeight = pageHeight,
            PagePadding = new Thickness(margin),
            ColumnWidth = pageWidth,
            FontFamily = Family,
            FontSize = thermal ? 10 : 11.5,
            Background = Brushes.White,
            Foreground = Brushes.Black
        };

        document.Blocks.Add(new Paragraph(new Run(model.ShopName))
        {
            FontSize = thermal ? 14 : 20,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 2)
        });

        foreach (var detail in model.ShopDetails)
            document.Blocks.Add(Small(detail));

        document.Blocks.Add(new Paragraph(new Run(model.Title))
        {
            FontSize = thermal ? 12 : 15,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 10, 0, 10)
        });

        foreach (var field in model.Fields)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0, 1, 0, 1) };
            paragraph.Inlines.Add(new Run(field.Label + ": ") { Foreground = Muted });
            paragraph.Inlines.Add(new Run(field.Value) { FontWeight = FontWeights.SemiBold });
            document.Blocks.Add(paragraph);
        }

        if (model.Allocations.Count > 0)
        {
            document.Blocks.Add(new Paragraph(new Run(model.AppliedToLabel))
            {
                FontSize = 9.5,
                Foreground = Muted,
                Margin = new Thickness(0, 10, 0, 2)
            });

            foreach (var allocation in model.Allocations)
            {
                var paragraph = new Paragraph { Margin = new Thickness(0, 1, 0, 1) };
                paragraph.Inlines.Add(new Run(allocation.InvoiceNumber));
                paragraph.Inlines.Add(new Run("  " + allocation.Amount) { FontWeight = FontWeights.SemiBold });
                paragraph.TextAlignment = TextAlignment.Left;
                document.Blocks.Add(paragraph);
            }
        }

        document.Blocks.Add(new Paragraph(new Run(model.AmountInWordsText))
        {
            FontSize = 9,
            FontStyle = FontStyles.Italic,
            Margin = new Thickness(0, 12, 0, 0)
        });

        document.Blocks.Add(Small(model.FooterNote, new Thickness(0, 12, 0, 0)));
        return document;
    }

    private static Paragraph Small(string text, Thickness? margin = null) =>
        new(new Run(text))
        {
            FontSize = 9.5,
            Foreground = Muted,
            TextAlignment = TextAlignment.Center,
            Margin = margin ?? new Thickness(0, 0, 0, 1)
        };
}
