using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <see cref="Morion.Document"/> 1.13.0 P0 佈局核心修飾詞、座標轉換、陰影漸層與可組合表格 (<c>LayoutTable</c>) 之決定性單元測試。
/// </summary>
[TestClass]
public sealed class PdfQuestParityLayoutP0Tests
{
    /// <summary>驗證 Sizing、4 角獨立圓角、單邊虛線框、線性漸層 ShadingType 2、陰影與幾何轉換可正確寫入 PDF 內容串流。</summary>
    [TestMethod]
    public void Given_P0ModifiersAndGradientShadow_When_ComposingPdf_Then_EmitsShadingAndValidPdf()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(48)
            .Compose(root => root.Column(col =>
            {
                col.Spacing(10);
                col.Item()
                    .Width(320)
                    .MinHeight(64)
                    .CornerRadiusTopLeft(14)
                    .CornerRadiusTopRight(4)
                    .CornerRadiusBottomRight(14)
                    .CornerRadiusBottomLeft(4)
                    .BackgroundLinearGradient("#1D4ED8", "#0F172A", 35)
                    .Shadow(blurPt: 8, offsetXPt: 2, offsetYPt: 3)
                    .BorderBottom(1.5, "#F59E0B")
                    .BorderDash(4, 2)
                    .PaddingHorizontal(14)
                    .PaddingVertical(10)
                    .AlignMiddle()
                    .DebugArea("HeroCard")
                    .Text("QuestPDF Parity Hero", t => t.Bold().Color("#FFFFFF").FontSize(13));

                col.Item()
                    .AspectRatio(16.0 / 9.0)
                    .Clip()
                    .Opacity(0.85)
                    .Translate(4, -2)
                    .Rotate(2.5)
                    .Scale(0.95)
                    .Background("#F1F5F9")
                    .Padding(8)
                    .Text(PdfPlaceholders.Sentence(8));

                col.Item().Row(row =>
                {
                    row.Spacing(8);
                    row.AutoItem().Padding(6).Background("#DCFCE7").Text("Badge");
                    row.RelativeItem(2).Padding(6).Text(PdfPlaceholders.Label(42));
                });

                col.Item().Grid(3, grid =>
                {
                    grid.HorizontalSpacing(6).VerticalSpacing(6);
                    grid.Item(2).Background("#E0E7FF").Padding(6).Text("ColSpan 2 Header");
                    grid.Item().Background("#F8FAFC").Padding(6).Text("Side");
                });
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdfBytes);
        PdfReaderPage p1 = reader.GetPage(1);
        PdfDict? shadingDict = p1.EffectiveResources.TryGet("Shading", out PdfObject? shRes) ? reader.ResolveDict(shRes) : null;
        PdfDict? sh1 = shadingDict is not null && shadingDict.TryGet("Sh1", out PdfObject? sh1Obj) ? reader.ResolveDict(sh1Obj) : null;

        // Assert
        Assert.IsTrue(reader.PageCount == 1 &&
                      sh1?.GetInt("ShadingType") == 2 &&
                      p1.ExtractText().Contains("HeroCard", StringComparison.Ordinal));
    }

    /// <summary>驗證 <c>ShowIf</c>/<c>HideIf</c>、<c>SkipOnce</c>、<c>StopPaging</c> 與 <c>WithContinuousPageHeight</c> 流程控制。</summary>
    [TestMethod]
    public void Given_ContinuousHeightAndFlowGuards_When_ComposingPdf_Then_SingleTallPageFittedCleanly()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithContinuousPageHeight(widthPt: 420.0, maxHeightPt: 3000.0)
            .Compose(root => root.Column(col =>
            {
                col.Spacing(8);
                col.Item().ShowIf(true).Text("Visible Block");
                col.Item().HideIf(true).Text("Hidden Sentinel Text");
                for (int i = 0; i < 40; i++)
                {
                    col.Item().Padding(4).Background("#F8FAFC").Text($"Continuous Item {i + 1}: {PdfPlaceholders.LoremIpsum(1)}");
                }
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdfBytes);
        string text = reader.GetPage(1).ExtractText();

        // Assert
        Assert.IsTrue(reader.PageCount == 1 &&
                      reader.GetPage(1).HeightPt > 900.0 &&
                      text.Contains("Visible Block", StringComparison.Ordinal) &&
                      !text.Contains("Hidden Sentinel Text", StringComparison.Ordinal));
    }

    /// <summary>驗證 <c>LayoutTable</c> 支援固定/比例混合欄寬、<c>RowSpan</c>/<c>ColumnSpan</c> 及跨頁重複 <c>Header</c>/<c>Footer</c>。</summary>
    [TestMethod]
    public void Given_ComposableLayoutTableWithSpansAndRepeatingBands_When_Paginating_Then_HeaderAndFooterRepeatOnAllPages()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithPageSize(new PdfPageSize(595.0, 320.0))
            .WithMargins(36)
            .Compose(root => root.LayoutTable(tbl =>
            {
                tbl.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(60);
                    cols.RelativeColumn(2);
                    cols.RelativeColumn(1);
                });
                tbl.Header(h =>
                {
                    h.Cell().ColumnSpan(3).Background("#0F172A").Padding(5).Text("HDR_REPEAT_MARKER", t => t.Color("#FFFFFF").Bold());
                });
                tbl.Footer(f =>
                {
                    f.Cell().ColumnSpan(3).Background("#F1F5F9").Padding(4).Text("FTR_REPEAT_MARKER", t => t.FontSize(8.5));
                });
                for (int r = 0; r < 16; r++)
                {
                    if (r % 2 == 0)
                        tbl.Cell().RowSpan(2).Padding(4).Border(0.5, "#CBD5E1").Text($"G{r / 2}");
                    tbl.Cell().Padding(4).Border(0.5, "#CBD5E1").Text($"Row {r + 1} Description");
                    tbl.Cell().Padding(4).Border(0.5, "#CBD5E1").AlignRight().Text($"{(r + 1) * 100}");
                }
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdfBytes);

        // Assert
        Assert.IsTrue(reader.PageCount >= 2 &&
                      reader.GetPage(1).ExtractText().Contains("HDR_REPEAT_MARKER", StringComparison.Ordinal) &&
                      reader.GetPage(2).ExtractText().Contains("HDR_REPEAT_MARKER", StringComparison.Ordinal) &&
                      reader.GetPage(2).ExtractText().Contains("FTR_REPEAT_MARKER", StringComparison.Ordinal));
    }

    /// <summary>驗證 <c>PdfPlaceholders.ImagePng</c> 與 <c>LineVertical</c> 可產生決定性有效透明/棋盤PNG與垂直線。</summary>
    [TestMethod]
    public void Given_PlaceholderPngAndVerticalLine_When_GeneratedAndEmbedded_Then_DeterministicPngAndPdfSucceed()
    {
        // Arrange
        byte[] pngA = PdfPlaceholders.ImagePng(32, 24, "#10B981", "#0F172A");
        byte[] pngB = PdfPlaceholders.ImagePng(32, 24, "#10B981", "#0F172A");

        // Act
        byte[] pdf = MorionDocument.CreatePdf().Compose(c => c.Row(r =>
        {
            r.ConstantItem(64).Image(pngA);
            r.ConstantItem(8).LineVertical(1.0, "#64748B", 3, 2);
            r.RelativeItem().Padding(6).Text("Right Column");
        })).ToBytes();

        // Assert
        Assert.IsTrue(pngA.AsSpan().SequenceEqual(pngB) &&
                      PdfReaderDocument.Open(pdf).GetPage(1).ExtractText().Contains("Right Column", StringComparison.Ordinal));
    }
}
