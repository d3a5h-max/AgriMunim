using System.Globalization;
using System.Text;

namespace AgriMunim.Data.Reports;

/// <summary>One rendered page: JPEG pixels plus the physical page size in PDF points.</summary>
public sealed record ImagePdfPage(byte[] Jpeg, int PixelWidth, int PixelHeight, double WidthPoints, double HeightPoints);

/// <summary>
/// Wraps rendered pages into a PDF 1.4 file. Pages are JPEG images on purpose: WPF renders the
/// invoice with the same fonts the printer uses, so Marathi and Hindi glyphs keep their shaping.
/// </summary>
public static class ImagePdf
{
    public static void Write(IReadOnlyList<ImagePdfPage> pages, Stream output)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(output);
        if (pages.Count == 0) throw new ArgumentException("A PDF needs at least one page.", nameof(pages));

        void Raw(string text) => output.Write(Encoding.Latin1.GetBytes(text));

        Raw("%PDF-1.4\n");
        output.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A });

        var objectCount = 2 + pages.Count * 3;
        var offsets = new long[objectCount + 1];

        void BeginObject(int id)
        {
            offsets[id] = output.Position;
            Raw($"{id} 0 obj\n");
        }

        BeginObject(1);
        Raw("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        BeginObject(2);
        var kids = string.Join(" ", Enumerable.Range(0, pages.Count).Select(index => $"{5 + index * 3} 0 R"));
        Raw($"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>\nendobj\n");

        for (var index = 0; index < pages.Count; index++)
        {
            var page = pages[index];
            var imageId = 3 + index * 3;
            var contentId = 4 + index * 3;
            var pageId = 5 + index * 3;

            BeginObject(imageId);
            Raw($"<< /Type /XObject /Subtype /Image /Width {page.PixelWidth} /Height {page.PixelHeight} " +
                "/ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode " +
                $"/Length {page.Jpeg.Length} >>\nstream\n");
            output.Write(page.Jpeg, 0, page.Jpeg.Length);
            Raw("\nendstream\nendobj\n");

            var content = string.Create(
                CultureInfo.InvariantCulture,
                $"q\n{Number(page.WidthPoints)} 0 0 {Number(page.HeightPoints)} 0 0 cm\n/Im0 Do\nQ\n");
            var contentBytes = Encoding.Latin1.GetBytes(content);

            BeginObject(contentId);
            Raw($"<< /Length {contentBytes.Length} >>\nstream\n");
            output.Write(contentBytes, 0, contentBytes.Length);
            Raw("\nendstream\nendobj\n");

            BeginObject(pageId);
            Raw($"<< /Type /Page /Parent 2 0 R " +
                $"/MediaBox [0 0 {Number(page.WidthPoints)} {Number(page.HeightPoints)}] " +
                $"/Resources << /XObject << /Im0 {imageId} 0 R >> >> /Contents {contentId} 0 R >>\nendobj\n");
        }

        var xrefOffset = output.Position;
        Raw($"xref\n0 {objectCount + 1}\n");
        Raw("0000000000 65535 f \n");
        for (var id = 1; id <= objectCount; id++)
        {
            Raw($"{offsets[id]:D10} 00000 n \n");
        }

        Raw($"trailer\n<< /Size {objectCount + 1} /Root 1 0 R >>\n");
        Raw($"startxref\n{xrefOffset}\n%%EOF\n");
    }

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
