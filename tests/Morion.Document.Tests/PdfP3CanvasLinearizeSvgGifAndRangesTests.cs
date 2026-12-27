using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Media;
using Morion.Document.Pdf;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PdfP3CanvasLinearizeSvgGifAndRangesTests
{
    [TestMethod]
    public void Given_CanvasRadialGradientGradientLinesDebugPointerAndLazy_When_Rendered_Then_EmitsExpectedOperators()
    {
        int lazyCalls = 0;
        byte[] pdf = MorionDocument.CreatePdf()
            .UseObjectStreams(false)
            .Compose(root =>
            {
                root.Column(col =>
                {
                    col.Spacing(8);
                    col.Item()
                        .BackgroundRadialGradient("#E0F2FE", "#1D4ED8")
                        .DebugPointer("ORIGIN", "#DC2626")
                        .Padding(10)
                        .Canvas(220, 90, canvas =>
                        {
                            canvas.FillColor("#DBEAFE", 0.9)
                                  .StrokeColor("#1E40AF")
                                  .LineWidth(1.5)
                                  .RoundedRectangle(5, 5, 100, 40, 6)
                                  .FillAndStroke();
                            canvas.FillColor("#EF4444").Circle(160, 45, 18).Fill();
                            canvas.MoveTo(10, 70).CurveTo(60, 20, 120, 80, 190, 60).Stroke();
                            canvas.FillColor("#0F172A").DrawText("VectorCanvas OK", 12, 30, fontSizePt: 10, bold: true);
                        });
                    col.Item().LineHorizontalGradient(3, "#0EA5E9", "#8B5CF6");
                    col.Item().Height(24).Width(4).LineVerticalGradient(3, "#10B981", "#059669");
                    col.Item().Lazy(lazy =>
                    {
                        lazyCalls++;
                        lazy.Text(t => t.Span("Materialized lazily"));
                    });
                });
            })
            .ToBytes();

        Assert.IsTrue(lazyCalls >= 1);
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdf);
        string stream = ReadPageStreamAscii(reader, 1);
        Assert.IsTrue(stream.Contains("VectorCanvas OK", StringComparison.Ordinal));
        Assert.IsTrue(stream.Contains("ORIGIN", StringComparison.Ordinal));
        Assert.IsTrue(stream.Contains("sh Q", StringComparison.Ordinal));

        string rawPdf = Encoding.Latin1.GetString(pdf);
        Assert.IsTrue(rawPdf.Contains("/ShadingType 3", StringComparison.Ordinal));
        Assert.IsTrue(rawPdf.Contains("/ShadingType 2", StringComparison.Ordinal));
        Assert.IsTrue(reader.ExtractAllText().Contains("Materialized lazily", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Given_InlineTextElementAndTallMultiPageRow_When_Rendered_Then_FlowsAcrossPagesCleanly()
    {
        byte[] pdf = MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(40)
            .Compose(root =>
            {
                root.Column(col =>
                {
                    col.Spacing(12);
                    col.Item().Text(t =>
                    {
                        t.Span("Status: ").Bold();
                        t.Element(56, 16, el =>
                        {
                            el.Background("#DCFCE7").CornerRadius(4).Padding(2).AlignMiddle().AlignCenter()
                              .Text(b => b.Span("PASSED").FontSize(8).Color("#166534").Bold());
                        });
                        t.Span(" verified inline badge inside paragraph.");
                    });

                    col.Item().Row(row =>
                    {
                        row.Spacing(12);
                        row.RelativeItem(1).Column(left =>
                        {
                            for (int i = 1; i <= 55; i++)
                                left.Item().Padding(2).Text(lt => lt.Span($"Left Column Line {i:D2}"));
                        });
                        row.RelativeItem(1).Column(right =>
                        {
                            for (int i = 1; i <= 55; i++)
                                right.Item().Padding(2).Text(rt => rt.Span($"Right Column Line {i:D2}"));
                        });
                    });
                });
            })
            .ToBytes();

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.IsTrue(doc.PageCount >= 2, $"Expected tall Row columns to continue across multiple pages, actual PageCount={doc.PageCount}");
        string allText = doc.ExtractAllText();
        Assert.IsTrue(allText.Contains("PASSED", StringComparison.Ordinal));
        Assert.IsTrue(allText.Contains("Left Column Line 01", StringComparison.Ordinal));
        Assert.IsTrue(allText.Contains("Left Column Line 55", StringComparison.Ordinal));
        Assert.IsTrue(allText.Contains("Right Column Line 55", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("1-3, 5, r1, r3-r2, z", 8, new[] { 1, 2, 3, 5, 8, 6, 7, 8 })]
    [DataRow("5-3, r2-r1", 6, new[] { 5, 4, 3, 5, 6 })]
    public void Given_PageRangeExpression_When_ParsedAndExtracted_Then_ReturnsExactOrderedPages(
        string expr, int total, int[] expected)
    {
        IReadOnlyList<int> parsed = PdfPageRangeParser.Parse(expr, total);
        CollectionAssert.AreEqual(expected, new List<int>(parsed));
    }

    [TestMethod]
    public void Given_MultiPagePdf_When_ExtractByRangeAndLinearized_Then_MatchesPageCountAndAnnexFHeader()
    {
        byte[] source = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Linearized Multi-Page Source"))
            .Compose(root =>
            {
                root.Column(c =>
                {
                    c.Item().Text("Page One Marker");
                    c.Item().PageBreak();
                    c.Item().Text("Page Two Marker");
                    c.Item().PageBreak();
                    c.Item().Text("Page Three Marker");
                });
            })
            .ToBytes();

        byte[] extracted = MorionDocument.ExtractPdfPages(source, "r1, 1-2");
        using (PdfReaderDocument exDoc = PdfReaderDocument.Open(extracted))
        {
            Assert.AreEqual(3, exDoc.PageCount);
            Assert.IsTrue(exDoc.GetPage(1).ExtractText().Contains("Page Three", StringComparison.Ordinal));
            Assert.IsTrue(exDoc.GetPage(2).ExtractText().Contains("Page One", StringComparison.Ordinal));
        }

        byte[] linearized = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Builder Linearized"))
            .WithLinearization(true)
            .Compose(r =>
            {
                r.Column(c =>
                {
                    c.Item().Text("Linearized Page 1");
                    c.Item().PageBreak();
                    c.Item().Text("Linearized Page 2");
                });
            })
            .ToBytes();

        string headPrefix = Encoding.Latin1.GetString(linearized, 0, Math.Min(512, linearized.Length));
        Assert.IsTrue(headPrefix.Contains("/Linearized 1", StringComparison.Ordinal));
        Assert.IsTrue(headPrefix.Contains($"/L {linearized.Length:D10}", StringComparison.Ordinal));
        Assert.IsTrue(headPrefix.Contains("/N 2", StringComparison.Ordinal));

        using PdfReaderDocument linDoc = PdfReaderDocument.Open(linearized);
        Assert.IsTrue(linDoc.HasValidXref);
        Assert.AreEqual(2, linDoc.PageCount);
        Assert.IsTrue(linDoc.GetPage(1).ExtractText().Contains("Linearized Page 1", StringComparison.Ordinal));
        Assert.IsTrue(linDoc.GetPage(2).ExtractText().Contains("Linearized Page 2", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Given_Gif89aWithTransparency_When_DecodedAndDownsampledInPdf_Then_RendersWithoutErrors()
    {
        byte[] gif = BuildDeterministic4x4TransparentGif89a();
        Assert.IsTrue(PureManagedImageCodec.IsGif(gif));
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(gif, out DecodedRgbaImage? img));
        Assert.AreEqual(4, img.Width);
        Assert.AreEqual(4, img.Height);
        Assert.IsTrue(img.HasNonOpaqueAlpha);

        byte[] largePng = PureManagedImageCodec.EncodePng(new DecodedRgbaImage(160, 160, BuildSolidRgba(160, 160, 30, 120, 220), false));
        byte[] pdf = MorionDocument.CreatePdf()
            .WithImageCompression(new PdfImageCompressionOptions(TargetDpi: 72, MaxImageDimensionPx: 40, StripMetadata: true))
            .Compose(r =>
            {
                r.Column(c =>
                {
                    c.Item().Image(gif, maxWidthPt: 40);
                    c.Item().Image(largePng, maxWidthPt: 80);
                });
            })
            .ToBytes();

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.AreEqual(1, doc.PageCount);
        string raw = Encoding.Latin1.GetString(pdf);
        Assert.IsTrue(raw.Contains("/Subtype /Image", StringComparison.Ordinal));
        Assert.IsTrue(raw.Contains("/Width 40", StringComparison.Ordinal), "Expected 160px image to downsample to MaxImageDimensionPx=40.");
    }

    [TestMethod]
    public void Given_PdfPages_When_ExportedToSvg_Then_ProducesValidSvgMarkupWithTextAndVectorShapes()
    {
        byte[] pdf = MorionDocument.CreatePdf()
            .Compose(r =>
            {
                r.Column(c =>
                {
                    c.Spacing(6);
                    c.Item().Background("#F1F5F9").Border(1, "#CBD5E1").Padding(8).Text("SVG Export Title");
                    c.Item().LineHorizontal(2, "#2563EB");
                });
            })
            .ToBytes();

        IReadOnlyList<string> svgs = MorionDocument.ExportPdfPagesToSvg(pdf);
        Assert.AreEqual(1, svgs.Count);
        Assert.IsTrue(svgs[0].StartsWith("<svg ", StringComparison.Ordinal));
        Assert.IsTrue(svgs[0].Contains("SVG Export Title", StringComparison.Ordinal));
        Assert.IsTrue(svgs[0].Contains("<rect ", StringComparison.Ordinal));
        Assert.IsTrue(svgs[0].Contains("<line ", StringComparison.Ordinal));

        IReadOnlyList<string> builderSvgs = MorionDocument.CreatePdf()
            .Compose(r => r.Text("Builder SVG RoundTrip"))
            .ToSvgPages();
        Assert.AreEqual(1, builderSvgs.Count);
        Assert.IsTrue(builderSvgs[0].Contains("Builder SVG RoundTrip", StringComparison.Ordinal));
    }

    private static byte[] BuildSolidRgba(int w, int h, byte r, byte g, byte b)
    {
        byte[] px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4)
        {
            px[i] = r; px[i + 1] = g; px[i + 2] = b; px[i + 3] = 255;
        }
        return px;
    }

    private static byte[] BuildDeterministic4x4TransparentGif89a()
    {
        // Minimal valid 4x4 GIF89a with 2-color GCT (idx0=transparent, idx1=blue) + uncompressed LZW clear+codes+EOI
        return
        [
            (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a',
            4, 0, 4, 0, 0x80, 0, 0,
            0x00, 0x00, 0x00, // idx 0: transparent black
            0x25, 0x63, 0xEB, // idx 1: blue
            0x21, 0xF9, 0x04, 0x01, 0, 0, 0, 0x00, // GCE transparent index = 0
            0x2C, 0, 0, 0, 0, 4, 0, 4, 0, 0x00,
            0x02, // LZW min code size = 2
            // Sub-block with 3-bit LZW codes (LSB-first): Clear(4)=100, 1,0,1,0,1,0,1,0,1,0,1,0,1,0,1,0, EOI(5)=101
            7,
            0x2C, 0x88, 0x20, 0x82, 0x08, 0x22, 0x2A,
            0x00, 0x3B
        ];
    }

    private static string ReadPageStreamAscii(PdfReaderDocument reader, int page1Based)
    {
        PdfReaderPage page = reader.GetPage(page1Based);
        if (!page.PageDict.TryGet("Contents", out PdfObject? rawContents)) return string.Empty;
        PdfStream? stm = reader.ResolveStream(rawContents);
        return stm is null ? string.Empty : Encoding.Latin1.GetString(reader.GetStreamBytes(stm));
    }
}
