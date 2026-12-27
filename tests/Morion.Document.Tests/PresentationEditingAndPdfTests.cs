using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Pdf;
using Morion.Document.Presentation;
using Morion.Document.Styling;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PresentationEditingAndPdfTests
{
    /// <summary>
    /// 測試超過 10 頁之簡報在萃取文字與結構檢視時，必須依照 ppt/presentation.xml 的 sldIdLst 真實順序（第 2 頁早於第 10 頁），不得依檔名字典序錯亂。
    /// </summary>
    [TestMethod]
    public void Given_TwelveSlideDeck_When_ExtractingTextAndInspectingSlides_Then_FollowsSldIdLstOrderNotAlphabetical()
    {
        // Arrange
        PresentationBuilder pres = MorionDocument.CreatePresentation().WithTheme(OoxmlThemePresets.FluentLight);
        for (int i = 1; i <= 12; i++)
        {
            int idx = i;
            pres.AddBulletsSlide(new BulletsSlideSpec
            {
                Title = $"SlideTitle-{idx:00}",
                Items = [$"Body item {idx:00}"],
                SpeakerNotes = $"Speaker note {idx:00}"
            });
        }

        byte[] pptxBytes = pres.ToBytes();

        // Act
        string extractedText = MorionDocument.ExtractText(new MemoryStream(pptxBytes));
        PresentationSlidesInspectionReport report = MorionDocument.InspectPresentationSlides(pptxBytes);

        // Assert
        int pos2 = extractedText.IndexOf("SlideTitle-02", StringComparison.Ordinal);
        int pos10 = extractedText.IndexOf("SlideTitle-10", StringComparison.Ordinal);
        Assert.IsTrue(pos2 >= 0 && pos10 > pos2, "Slide 2 must appear before Slide 10 in ExtractText.");
        Assert.AreEqual(12, report.SlideCount);
        Assert.AreEqual("SlideTitle-02", report.Slides[1].Title);
        Assert.AreEqual("SlideTitle-10", report.Slides[9].Title);
        Assert.AreEqual("Speaker note 10", report.Slides[9].SpeakerNotes);
    }

    /// <summary>
    /// 測試重新排序投影片後，InspectPresentationSlides 應正確反映新順序、元素數量、邊界資訊與 .rels 解析之演講者備忘稿。
    /// </summary>
    [TestMethod]
    public void Given_ReorderedDeckWithTimelineAndNotes_When_InspectingSlides_Then_ReturnsAccurateOrderCountsAndNotes()
    {
        // Arrange
        byte[] original = MorionDocument.CreatePresentation()
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddBulletsSlide(new BulletsSlideSpec
            {
                Title = "Alpha Slide",
                Items = ["One", "Two"],
                SpeakerNotes = "Alpha notes"
            })
            .AddTimelineSlide(new TimelineSlideSpec
            {
                Title = "Beta Timeline",
                Steps =
                [
                    new TimelineStepItem { StepLabel = "1", Title = "Plan", Description = "Define goals" },
                    new TimelineStepItem { StepLabel = "2", Title = "Build", Description = "Implement core" },
                    new TimelineStepItem { StepLabel = "3", Title = "Verify", Description = "Run audits" }
                ],
                SpeakerNotes = "Beta notes"
            })
            .ToBytes();

        byte[] reordered = MorionDocument.EditPresentation(original)
            .ReorderSlides(2, 1)
            .ToBytes();

        // Act
        PresentationSlidesInspectionReport report = MorionDocument.InspectPresentationSlides(reordered);

        // Assert
        Assert.AreEqual(2, report.SlideCount);
        Assert.AreEqual("Beta Timeline", report.Slides[0].Title);
        Assert.AreEqual(2, report.Slides[0].ConnectorCount);
        Assert.AreEqual("Beta notes", report.Slides[0].SpeakerNotes);
        Assert.IsTrue(report.Slides[0].ShapeBounds.Count > 0);
        Assert.AreEqual("Alpha Slide", report.Slides[1].Title);
        Assert.AreEqual("Alpha notes", report.Slides[1].SpeakerNotes);
    }

    /// <summary>
    /// 測試在既有深色主題簡報中新增與插入語意投影片時，應保留完整深色主題並通過 OpenXmlValidator Office2021 零錯誤與版面稽核。
    /// </summary>
    [TestMethod]
    public void Given_DarkThemePresentation_When_AddingAndInsertingSemanticSlides_Then_PreservesThemeAndValidatesCleanly()
    {
        // Arrange
        byte[] baseDeck = MorionDocument.CreatePresentation()
            .WithTheme(OoxmlThemePresets.FluentDark)
            .AddCoverSlide(new CoverSlideSpec { Title = "Dark Base Deck", Subtitle = "Initial cover" })
            .AddBulletsSlide(new BulletsSlideSpec { Title = "Closing Slide", Items = ["End point"] })
            .ToBytes();

        // Act
        byte[] edited = MorionDocument.EditPresentation(baseDeck)
            .InsertSlide(2, new KpiSlideSpec
            {
                Title = "Inserted KPI",
                Kpis =
                [
                    new KpiItem { Value = "99.9%", Label = "Availability", Description = "Production SLA" },
                    new KpiItem { Value = "12ms", Label = "Latency", Description = "P95 response" }
                ]
            })
            .AddSlide(new BulletsSlideSpec
            {
                Title = "Appended Summary",
                Items = ["Preserves dark surface and contrast"]
            })
            .ToBytes();

        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Presentation);
        PresentationSlidesInspectionReport slides = MorionDocument.InspectPresentationSlides(edited);
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(edited);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(4, slides.SlideCount);
        Assert.AreEqual("Inserted KPI", slides.Slides[1].Title);
        Assert.AreEqual("Closing Slide", slides.Slides[2].Title);
        Assert.AreEqual("Appended Summary", slides.Slides[3].Title);
        Assert.AreEqual(0, audit.ErrorCount, string.Join("; ", audit.Issues.Select(i => i.Message)));
        Assert.AreEqual(0, audit.WarningCount, string.Join("; ", audit.Issues.Select(i => i.Message)));
    }

    /// <summary>
    /// 測試 ReplaceSlide 原地替換指定投影片後，總頁數不變、指定頁已更新、其餘頁保留且通過 OpenXmlValidator 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_MultiSlidePresentation_When_ReplacingMiddleSlideInPlace_Then_UpdatesTargetOnlyAndValidatesCleanly()
    {
        // Arrange
        byte[] original = MorionDocument.CreatePresentation()
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddCoverSlide(new CoverSlideSpec { Title = "Cover Keep" })
            .AddBulletsSlide(new BulletsSlideSpec { Title = "Old Middle", Items = ["Deprecated content"], SpeakerNotes = "Old note" })
            .AddBulletsSlide(new BulletsSlideSpec { Title = "Final Keep", Items = ["Unchanged end"] })
            .ToBytes();

        // Act
        byte[] replaced = MorionDocument.EditPresentation(original)
            .ReplaceSlide(2, new ComparisonTableSlideSpec
            {
                Title = "New Middle Table",
                Headers = ["Item", "Status"],
                Rows = [["API", "Ready"], ["Audit", "Passed"]],
                SpeakerNotes = "Updated middle note"
            })
            .ToBytes();

        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(replaced, OoxmlDocumentKind.Presentation);
        PresentationSlidesInspectionReport slides = MorionDocument.InspectPresentationSlides(replaced);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(3, slides.SlideCount);
        Assert.AreEqual("Cover Keep", slides.Slides[0].Title);
        Assert.AreEqual("New Middle Table", slides.Slides[1].Title);
        Assert.AreEqual("Updated middle note", slides.Slides[1].SpeakerNotes);
        Assert.AreEqual(1, slides.Slides[1].TableCount);
        Assert.AreEqual("Final Keep", slides.Slides[2].Title);
    }

    /// <summary>
    /// 測試 ReplaceTextOnSlide 僅針對指定單頁與其備忘稿執行取代，絕不誤改其他投影片中相同的字詞。
    /// </summary>
    [TestMethod]
    public void Given_TwoSlidesWithSharedToken_When_ReplacingTextOnSlideTwo_Then_SlideOneRemainsUntouched()
    {
        // Arrange
        byte[] original = MorionDocument.CreatePresentation()
            .AddBulletsSlide(new BulletsSlideSpec
            {
                Title = "Draft Q1",
                Items = ["Target TOKEN_X on slide 1"],
                SpeakerNotes = "Note TOKEN_X on slide 1"
            })
            .AddBulletsSlide(new BulletsSlideSpec
            {
                Title = "Draft Q2",
                Items = ["Target TOKEN_X on slide 2"],
                SpeakerNotes = "Note TOKEN_X on slide 2"
            })
            .ToBytes();

        // Act
        byte[] updated = MorionDocument.EditPresentation(original)
            .ReplaceTextOnSlide(2, "TOKEN_X", "FINAL_Y", includeSpeakerNotes: true)
            .ToBytes();

        PresentationSlidesInspectionReport slides = MorionDocument.InspectPresentationSlides(updated);

        // Assert
        Assert.IsTrue(slides.Slides[0].TextLines.Any(l => l.Contains("TOKEN_X", StringComparison.Ordinal)));
        Assert.AreEqual("Note TOKEN_X on slide 1", slides.Slides[0].SpeakerNotes);
        Assert.IsTrue(slides.Slides[1].TextLines.Any(l => l.Contains("FINAL_Y", StringComparison.Ordinal)));
        Assert.IsFalse(slides.Slides[1].TextLines.Any(l => l.Contains("TOKEN_X", StringComparison.Ordinal)));
        Assert.AreEqual("Note FINAL_Y on slide 2", slides.Slides[1].SpeakerNotes);
    }

    /// <summary>
    /// 測試升級後之純託管 PPTX 轉 PDF 匯出器能完整渲染漸層背景、原生項目符號、箭頭連接線與多段落格式並產出有效 PDF。
    /// </summary>
    [TestMethod]
    public void Given_SemanticPresentationWithGradientBulletsAndArrows_When_ConvertingToPdf_Then_ProducesValidPdfWithMatchingPagesAndContent()
    {
        // Arrange
        byte[] pptxBytes = MorionDocument.CreatePresentation()
            .WithTheme(OoxmlThemePresets.FluentDark)
            .AddCoverSlide(new CoverSlideSpec
            {
                Title = "PDF Preview Fidelity",
                Subtitle = "Gradient, arrows, and bullets test"
            })
            .AddTimelineSlide(new TimelineSlideSpec
            {
                Title = "Workflow Connectors",
                Steps =
                [
                    new TimelineStepItem { StepLabel = "01", Title = "Ingest", Description = "Load semantic JSON" },
                    new TimelineStepItem { StepLabel = "02", Title = "Layout", Description = "Compute safe bounds" },
                    new TimelineStepItem { StepLabel = "03", Title = "Export", Description = "Render vector PDF" }
                ],
                SummaryItems = ["Native connector arrows rendered in PDF", "Bullet hanging indents preserved"],
                SpeakerNotes = "PDF preview speaker note"
            })
            .ToBytes();

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(pptxBytes);
        PdfInspectionReport pdfReport = MorionDocument.InspectPdf(pdfBytes);
        string pdfText = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        Assert.IsTrue(pdfReport.IsValid, string.Join("; ", pdfReport.Issues));
        Assert.AreEqual(2, pdfReport.PageCount);
        Assert.IsTrue(pdfText.Contains("PDF Preview Fidelity", StringComparison.Ordinal));
        Assert.IsTrue(pdfText.Contains("Workflow Connectors", StringComparison.Ordinal));
        Assert.IsTrue(pdfText.Contains("Native connector arrows rendered in PDF", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試簡報含演講者備忘稿與頁尾時，純託管 PDF 匯出會將備忘稿獨立置於 16:9 畫布下方擴展區，絕不覆蓋頁尾與頁碼。
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithFooterAndSpeakerNotes_When_ExportingPdf_Then_ExtendsPageHeightForNotesBandBelowSlideFrame()
    {
        // Arrange
        byte[] pptxBytes = MorionDocument.CreatePresentation()
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddBulletsSlide(new BulletsSlideSpec
            {
                Title = "Footer Protection Slide",
                Items = ["Ensure footer remains fully visible in PDF export."],
                Footer = "Morion Confidential Footer",
                ShowSlideNumber = true,
                SpeakerNotes = "Speaker notes rendered in a dedicated band below the 16:9 slide frame."
            })
            .ToBytes();

        // Act
        byte[] pdfWithNotes = MorionDocument.ConvertToPdf(pptxBytes, new OoxmlPdfExportOptions { IncludeSpeakerNotes = true });
        byte[] pdfWithoutNotes = MorionDocument.ConvertToPdf(pptxBytes, new OoxmlPdfExportOptions { IncludeSpeakerNotes = false });
        using PdfReaderDocument docWithNotes = MorionDocument.OpenPdf(pdfWithNotes);
        using PdfReaderDocument docWithoutNotes = MorionDocument.OpenPdf(pdfWithoutNotes);
        string textWithNotes = docWithNotes.ExtractAllText();

        // Assert
        Assert.AreEqual(1, docWithNotes.PageCount);
        Assert.AreEqual(540.0, docWithoutNotes.Pages[0].HeightPt, 0.5);
        Assert.IsTrue(docWithNotes.Pages[0].HeightPt > 565.0, $"Expected extended page height > 565pt, got {docWithNotes.Pages[0].HeightPt}.");
        Assert.IsTrue(textWithNotes.Contains("Morion Confidential Footer", StringComparison.Ordinal));
        Assert.IsTrue(textWithNotes.Contains("Speaker notes rendered in a dedicated band", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試橫向長條圖 (ChartType.Bar) 含數值標籤匯出 PDF 時，能正確解析 dLbls 並在 Y 軸繪製類別與於長條尾端繪製數值。
    /// </summary>
    [TestMethod]
    public void Given_HorizontalBarChartWithDataLabels_When_ExportingPresentationToPdf_Then_RendersCategoryLabelsAndDataValues()
    {
        // Arrange
        byte[] pptxBytes = MorionDocument.CreatePresentation()
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddChartSidebarSlide(new ChartSidebarSlideSpec
            {
                Title = "Tool Action Distribution",
                ConfigureChart = ch => ch
                    .Type(ChartType.Bar)
                    .Title("Actions by Module")
                    .Categories("morion_document", "workspace_git", "plugin_diff")
                    .AddSeries("Actions", [25.0, 23.0, 16.0])
                    .ShowDataLabels(true),
                BadgeText = "BAR CHART",
                SidebarHeading = "Summary",
                Takeaways = ["Horizontal bars align with Y-axis categories and display bar-end labels."]
            })
            .ToBytes();

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(pptxBytes);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);
        string pdfText = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.IsTrue(pdfText.Contains("morion_document", StringComparison.Ordinal));
        Assert.IsTrue(pdfText.Contains("25", StringComparison.Ordinal));
        Assert.IsTrue(pdfText.Contains("23", StringComparison.Ordinal));
        Assert.IsTrue(pdfText.Contains("16", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試 PDF 文字換行器處理含頓號與括號之中英混排字串時，應遵守避頭尾禁則（無任何行以 、，。） 開頭或以 （「 開尾）。
    /// </summary>
    [TestMethod]
    public void Given_MixedCjkTextWithPunctuation_When_WrappingPdfTextAcrossWidths_Then_EnforcesKinsokuNoLeadingPunctuation()
    {
        // Arrange
        const string sample = "涵蓋語意簡報、Word/Excel、主題與 PDF 1.7/2.0（完整支援「繁體中文」排版）。";
        double[] widthsPt = [110.0, 128.0, 145.0, 162.0, 180.0, 200.0];
        const string forbiddenStarts = "、，。；：！？）》】」』";
        const string forbiddenEnds = "（《【「『";

        // Act
        var violations = new List<string>();
        foreach (double w in widthsPt)
        {
            List<string> lines = PdfWriterEngine.WrapText(sample, w, 13.5, PdfFontFamily.Sans);
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                if (forbiddenStarts.Contains(line[0], StringComparison.Ordinal))
                {
                    violations.Add($"w={w} line {i + 1} starts with '{line[0]}': {line}");
                }
                if (i < lines.Count - 1 && forbiddenEnds.Contains(line[^1], StringComparison.Ordinal))
                {
                    violations.Add($"w={w} line {i + 1} ends with '{line[^1]}': {line}");
                }
            }
        }

        // Assert
        Assert.AreEqual(0, violations.Count, string.Join(Environment.NewLine, violations));
    }
}
