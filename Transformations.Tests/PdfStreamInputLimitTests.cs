using NUnit.Framework;
using Transformations.Text;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Transformations.Tests;

[TestFixture]
public class PdfStreamInputLimitTests
{
    [Test]
    public void ExtractFromStream_enforces_MaxInputBytes()
    {
        byte[] pdf = CreatePdf("Hello PDF");
        Assert.That(pdf.Length, Is.GreaterThan(100));

        using var stream = new MemoryStream(pdf);

        Assert.Throws<ExtractionLimitExceededException>(() =>
            new PdfExtractor().ExtractFromStream(stream, new ExtractionOptions { MaxInputBytes = 100 }));
    }

    [Test]
    public void ExtractFromStream_without_limit_extracts_text()
    {
        using var stream = new MemoryStream(CreatePdf("Hello PDF"));

        string text = new PdfExtractor().ExtractFromStream(stream);

        Assert.That(text, Does.Contain("Hello PDF"));
    }

    private static byte[] CreatePdf(string text)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText(text, 12, new PdfPoint(25, 700), font);
        return builder.Build();
    }
}
