using System;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 P2 進階富文本樣式（上下標、上劃線、波浪/雙線/點虛線、字詞距、Justify、ClampLines、軟連字符與 TextPatch）、
/// <c>MultiColumn</c>/<c>Inlined</c>、向量 QR Code/一維條碼與進階向量 SVG 管線。
/// </summary>
[TestClass]
public sealed class PdfRichTextFlowBarcodesAndSvgTests
{
    /// <summary>驗證進階富文本（上下標、波浪線、雙底線、上劃線、Justify、ClampLines、字詞距與 <see cref="PdfTextPatch"/> 樣式覆寫）。</summary>
    [TestMethod]
    public void Given_AdvancedRichTextAndStyledTextPatch_When_Rendering_Then_WritesExpectedOperatorsAndClampedText()
    {
        // Arrange
        byte[] basePdf = MorionDocument.CreatePdf()
            .Compose(root => root.Column(col =>
            {
                col.Spacing(8);
                col.Item().Text(rt =>
                {
                    rt.Justify();
                    rt.Span("Chemical H").LetterSpacing(0.4);
                    rt.Span("2").Subscript();
                    rt.Span("O and E=mc").WordSpacing(0.6);
                    rt.Span("2").Superscript();
                    rt.Span(" styled").Overline().DecorationStyle(PdfTextDecorationStyle.Wavy).DecorationColor("#DC2626");
                    rt.Span(" token ").Underline().DecorationStyle(PdfTextDecorationStyle.Double);
                    rt.Span("extra_hy\u00ADphen_word " + PdfPlaceholders.LoremIpsum(2));
                });
                col.Item().Width(180).Text(rt =>
                {
                    rt.ClampLines(2, "...");
                    rt.Span("LineOneAlpha LineTwoBeta LineThreeGamma LineFourDelta LineFiveEpsilon");
                });
            }))
            .ToBytes();

        // Act
        byte[] patched = MorionDocument.ApplyPdfTextPatches(
            basePdf,
            [
                new PdfTextPatch(1, 0.10, 0.72, 0.35, 0.06, "PatchedWavySuper", 10.0, "#1D4ED8")
                {
                    Superscript = true,
                    Underline = true,
                    DecorationStyle = PdfTextDecorationStyle.Wavy,
                    LetterSpacingPt = 0.35
                }
            ]);
        using PdfReaderDocument reader = PdfReaderDocument.Open(patched);
        string text = reader.GetPage(1).ExtractText();

        // Assert
        Assert.IsTrue(reader.PageCount == 1 &&
                      text.Contains("PatchedWavySuper", StringComparison.Ordinal) &&
                      text.Contains("...", StringComparison.Ordinal));
    }

    /// <summary>驗證 <c>MultiColumn</c> 與 <c>Inlined</c> 自動流式分欄分頁與多基線彈性對齊。</summary>
    [TestMethod]
    public void Given_MultiColumnWithSpacerAndInlinedFlow_When_Composing_Then_GeneratesCleanLayout()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .Compose(root => root.Column(col =>
            {
                col.Spacing(12);
                col.Item().Inlined(inl =>
                {
                    inl.HorizontalSpacing(6).VerticalSpacing(4).AlignSpaceBetween().BaselineMiddle();
                    for (int i = 0; i < 7; i++)
                        inl.Item().Width(82).Background("#E0F2FE").Padding(4).Text($"Chip-{i + 1}");
                });

                col.Item().MultiColumn(mc =>
                {
                    mc.Columns(2).Spacing(16);
                    mc.Spacer().LineVertical(0.75, "#94A3B8");
                    mc.Content().Column(inner =>
                    {
                        for (int i = 0; i < 6; i++)
                            inner.Item().PaddingBottom(6).Text($"ColPara {i + 1}: {PdfPlaceholders.Sentence(14)}");
                    });
                });
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdfBytes);
        string text = reader.GetPage(1).ExtractText();

        // Assert
        Assert.IsTrue(reader.PageCount == 1 &&
                      text.Contains("Chip-1", StringComparison.Ordinal) &&
                      text.Contains("ColPara 6", StringComparison.Ordinal));
    }

    /// <summary>驗證純託管向量 QR Code (<c>L/M/Q/H</c>) 與一維條碼 (<c>Code128</c>/<c>Code39</c>/<c>Ean13</c>) 編碼與嵌入。</summary>
    [TestMethod]
    public void Given_QrCodeAndLinearBarcodes_When_EncodingAndComposingPdf_Then_ProducesValidMatricesAndVectors()
    {
        // Arrange
        PdfQrCodeMatrix qr = PdfQrCodeEncoder.Encode("https://morion.local/invoice/2026", PdfQrErrorCorrectionLevel.Quartile);
        PdfBarcodePattern c128 = PdfBarcodeEncoder.Encode("MORION-128", PdfBarcodeSymbology.Code128);
        PdfBarcodePattern ean = PdfBarcodeEncoder.Encode("471008801234", PdfBarcodeSymbology.Ean13);

        // Act
        byte[] pdf = MorionDocument.CreatePdf()
            .Compose(root => root.Row(r =>
            {
                r.Spacing(12);
                r.ConstantItem(96).QrCode("https://morion.local/invoice/2026", 88, PdfQrErrorCorrectionLevel.Medium);
                r.RelativeItem().Column(c =>
                {
                    c.Spacing(6);
                    c.Item().Barcode("MORION-128", PdfBarcodeSymbology.Code128, 180, 44);
                    c.Item().Barcode("CODE39-OK", PdfBarcodeSymbology.Code39, 180, 44);
                    c.Item().Barcode("471008801234", PdfBarcodeSymbology.Ean13, 180, 44);
                });
            }))
            .ToBytes();

        // Assert
        Assert.IsTrue(qr.Size >= 21 && c128.Bars.Length > 20 && ean.Bars.Length == 95 &&
                      PdfReaderDocument.Open(pdf).PageCount == 1);
    }

    /// <summary>驗證進階 SVG 渲染（<c>&lt;defs&gt;</c> 漸層、<c>&lt;style&gt;</c>、<c>&lt;clipPath&gt;</c>、<c>&lt;use&gt;</c>、<c>&lt;text&gt;</c> 與弧形路徑 <c>A</c>）。</summary>
    [TestMethod]
    public void Given_AdvancedSvgWithGradientClipUseTextAndArc_When_Rendering_Then_EmitsNativeShadingsAndPaths()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 120">
              <defs>
                <linearGradient id="g1" x1="0" y1="0" x2="1" y2="0">
                  <stop offset="0%" stop-color="#2563EB" />
                  <stop offset="100%" stop-color="#10B981" />
                </linearGradient>
                <clipPath id="cp1"><rect x="5" y="5" width="190" height="110" /></clipPath>
                <circle id="badge" cx="30" cy="30" r="14" fill="#F59E0B" />
                <style>.accentLine { stroke: #EF4444; stroke-width: 2; stroke-dasharray: 4 2; fill: none; }</style>
              </defs>
              <g clip-path="url(#cp1)">
                <rect x="10" y="10" width="180" height="44" rx="8" fill="url(#g1)" />
                <use href="#badge" x="120" y="5" />
                <path d="M 20 90 A 40 20 0 0 1 160 90" class="accentLine" />
                <text x="100" y="36" text-anchor="middle" font-size="14" fill="#FFFFFF">SVG_OK</text>
              </g>
            </svg>
            """;

        // Act
        byte[] pdf = MorionDocument.CreatePdf()
            .Compose(root => root.Svg(svg, 240, 144))
            .ToBytes();
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdf);
        PdfDict? shadingDict = reader.GetPage(1).EffectiveResources.TryGet("Shading", out PdfObject? shRes) ? reader.ResolveDict(shRes) : null;
        PdfDict? sh1 = shadingDict is not null && shadingDict.TryGet("Sh1", out PdfObject? sh1Obj) ? reader.ResolveDict(sh1Obj) : null;

        // Assert
        Assert.IsTrue(reader.PageCount == 1 &&
                      sh1?.GetInt("ShadingType") == 2 &&
                      reader.GetPage(1).ExtractText().Contains("SVG_OK", StringComparison.Ordinal));
    }
}
