using System.Text;
using AgriMunim.Data.Reports;
using Xunit;

namespace AgriMunim.Tests;

public class ImagePdfTests
{
    [Fact]
    public void Pages_become_a_valid_pdf_with_the_requested_page_boxes()
    {
        var pages = new[]
        {
            new ImagePdfPage(new byte[] { 0xFF, 0xD8, 0x01, 0x02 }, 100, 200, 164.41, 400),
            new ImagePdfPage(new byte[] { 0xFF, 0xD8, 0x03 }, 100, 100, 595.28, 841.89)
        };

        using var stream = new MemoryStream();
        ImagePdf.Write(pages, stream);
        var text = Encoding.Latin1.GetString(stream.ToArray());

        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("/Count 2", text);
        Assert.Contains("/MediaBox [0 0 164.41 400]", text);
        Assert.Contains("/MediaBox [0 0 595.28 841.89]", text);
        Assert.Contains("/Filter /DCTDecode", text);
        Assert.Contains("/Width 100 /Height 200", text);
        Assert.EndsWith("%%EOF\n", text);

        var startxref = int.Parse(text[(text.LastIndexOf("startxref", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
        Assert.Equal("xref", text.Substring(startxref, 4));
    }

    [Fact]
    public void No_pages_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => ImagePdf.Write(Array.Empty<ImagePdfPage>(), new MemoryStream()));
    }
}
