using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Presentation;
using Morion.Document.Styling;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PresentationSemanticAndAuditTests
{
    private static readonly string[] SampleBullets =
    {
        "無需手算 EMU 或英吋邊界，由安全區引擎自動排版",
        "原生支援中文換行 (eaLnBrk) 與標點避頭尾 (hangingPunct)",
        "內建 WCAG 2.1 對比度選色與字體最小 12pt 護欄"
    };

    private static readonly string[] ComparisonHeaders = { "指標", "舊版手寫 XML", "Morion 1.1 語意引擎" };
    private static readonly IReadOnlyList<string>[] ComparisonRows =
    {
        new[] { "建置回合", "12+ 回合修補", "1 回合直出" },
        new[] { "圓角半徑", "46pt 浴缸圓角", "精準 8pt 圓角" },
        new[] { "文字對比", "常低於 2.5:1", "WCAG >= 4.5:1" }
    };

    /// <summary>
    /// 測試淺色主題下全部 9 種語意版型與空白頁應通過 OpenXmlValidator Office2021 零錯誤驗證，且版面稽核零錯誤零警告。
    /// </summary>
    [TestMethod]
    public void Given_AllNineSemanticArchetypesLightTheme_When_ValidatingAndAuditing_Then_ZeroSdkErrorsAndZeroAuditIssues()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(64, 48);
        PresentationBuilder builder = BuildCompleteSemanticDeck(OoxmlThemePresets.FluentLight, png);

        // Act
        byte[] pptxBytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptxBytes, OoxmlDocumentKind.Presentation);
        OoxmlValidationReport nativeReport = MorionDocument.Validate(new MemoryStream(pptxBytes), OoxmlDocumentKind.Presentation);
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptxBytes);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(nativeReport.IsValid, string.Join(Environment.NewLine, nativeReport.Issues.Select(i => i.Message)));
        Assert.AreEqual(10, audit.SlideCount);
        Assert.AreEqual(0, audit.ErrorCount, FormatAuditIssues(audit));
        Assert.AreEqual(0, audit.WarningCount, FormatAuditIssues(audit));
    }

    /// <summary>
    /// 測試深色主題 (FluentDark) 與繁體中文內容下全部 9 種語意版型應通過 OpenXmlValidator 與版面稽核零違規。
    /// </summary>
    [TestMethod]
    public void Given_AllNineSemanticArchetypesDarkThemeCjk_When_ValidatingAndAuditing_Then_ZeroSdkErrorsAndZeroAuditIssues()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(64, 48);
        PresentationBuilder builder = BuildCompleteSemanticDeck(OoxmlThemePresets.FluentDark, png);

        // Act
        byte[] pptxBytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptxBytes, OoxmlDocumentKind.Presentation);
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptxBytes);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(10, audit.SlideCount);
        Assert.AreEqual(0, audit.ErrorCount, FormatAuditIssues(audit));
        Assert.AreEqual(0, audit.WarningCount, FormatAuditIssues(audit));
    }

    /// <summary>
    /// 測試空白簡報範本應內建全部 5 種標準版面配置、文字樣式與核心屬性，並通過 OpenXmlValidator Office2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_BlankPresentationTemplate_When_ExportedAsPptxAndPotx_Then_ContainsFiveStandardLayoutsAndPassesOpenXmlSdk()
    {
        // Arrange
        PresentationBuilder template = MorionDocument.CreateBlankPresentationTemplate(
            themePresetOrPath: "FluentLight",
            slideSize: SlideSizePreset.Widescreen16x9,
            title: "企業標準簡報範本",
            author: "Morion AIVA",
            includeStarterTitleSlide: true);

        // Act
        byte[] pptxBytes = template.ToBytes();
        byte[] potxBytes = template.ToTemplateBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptxBytes, OoxmlDocumentKind.Presentation);
        Dictionary<string, string> xmlParts = ReadZipXmlTexts(potxBytes);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(xmlParts.ContainsKey("ppt/slideLayouts/slideLayout1.xml"));
        Assert.IsTrue(xmlParts.ContainsKey("ppt/slideLayouts/slideLayout2.xml"));
        Assert.IsTrue(xmlParts.ContainsKey("ppt/slideLayouts/slideLayout3.xml"));
        Assert.IsTrue(xmlParts.ContainsKey("ppt/slideLayouts/slideLayout4.xml"));
        Assert.IsTrue(xmlParts.ContainsKey("ppt/slideLayouts/slideLayout5.xml"));
        Assert.IsTrue(xmlParts["ppt/slideLayouts/slideLayout1.xml"].Contains("name=\"Blank\"", StringComparison.Ordinal));
        Assert.IsTrue(xmlParts["ppt/slideLayouts/slideLayout2.xml"].Contains("name=\"Title Slide\"", StringComparison.Ordinal));
        Assert.IsTrue(xmlParts["ppt/slideLayouts/slideLayout3.xml"].Contains("name=\"Title and Content\"", StringComparison.Ordinal));
        Assert.IsTrue(xmlParts["ppt/slideLayouts/slideLayout4.xml"].Contains("name=\"Two Content\"", StringComparison.Ordinal));
        Assert.IsTrue(xmlParts["ppt/slideLayouts/slideLayout5.xml"].Contains("name=\"Section Header\"", StringComparison.Ordinal));
        Assert.IsTrue(xmlParts["ppt/slideMasters/slideMaster1.xml"].Contains("txStyles", StringComparison.Ordinal));
        Assert.IsTrue(xmlParts.ContainsKey("docProps/core.xml"));
        Assert.IsTrue(xmlParts.ContainsKey("docProps/app.xml"));
    }

    /// <summary>
    /// 測試卡片、徽章、項目符號與表格應輸出精準 roundRect adj、中文語系屬性 (zh-TW/eaLnBrk/hangingPunct)、自動縮放與原生懸掛項目符號。
    /// </summary>
    [TestMethod]
    public void Given_CardBadgeBulletsPrimitives_When_BuildingPresentation_Then_EmitsAccurateRoundRectCjkTypographyAndNativeBullets()
    {
        // Arrange
        PresentationBuilder pres = MorionDocument.CreatePresentation()
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddSlide(s => s
                .Title("系統架構重點")
                .AddCard("核心引擎", "完整支援繁體中文斷行與原生透明圖層渲染。", 0.70, 1.50, 5.60, 2.20)
                .AddBadge("通過驗證", 6.80, 1.50, 0.0, 0.38, "107C10")
                .AddBullets(SampleBullets, 6.80, 2.10, 5.80, 3.20)
                .WithFooter("內部技術規格")
                .WithSlideNumber(true));

        // Act
        byte[] pptxBytes = pres.ToBytes();
        Dictionary<string, string> xmlParts = ReadZipXmlTexts(pptxBytes);
        string slideXml = xmlParts["ppt/slides/slide1.xml"];
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptxBytes);

        // Assert
        Assert.IsTrue(slideXml.Contains("name=\"adj\" fmla=\"val 5051\"", StringComparison.Ordinal), "Expected exact 8pt adj on 2.2in tall card.");
        Assert.IsTrue(slideXml.Contains("lang=\"zh-TW\"", StringComparison.Ordinal));
        Assert.IsTrue(slideXml.Contains("eaLnBrk=\"1\"", StringComparison.Ordinal));
        Assert.IsTrue(slideXml.Contains("hangingPunct=\"1\"", StringComparison.Ordinal));
        Assert.IsTrue(slideXml.Contains("normAutofit", StringComparison.Ordinal));
        Assert.IsTrue(slideXml.Contains("buChar char=\"•\"", StringComparison.Ordinal));
        Assert.IsTrue(slideXml.Contains("indent=\"-274320\"", StringComparison.Ordinal));
        Assert.AreEqual(0, audit.ErrorCount, FormatAuditIssues(audit));
        Assert.AreEqual(0, audit.WarningCount, FormatAuditIssues(audit));
    }

    /// <summary>
    /// 測試 FluentDark 主題呼叫 AddTitleSlide 時應採用深色漸層背景（而非亮青色 #4CC2FF），且頁尾不小於 12pt 並維持高對比度。
    /// </summary>
    [TestMethod]
    public void Given_FluentDarkTitleSlide_When_Generated_Then_UsesDarkHighContrastGradientAndReadableFooter()
    {
        // Arrange
        PresentationBuilder pres = MorionDocument.CreatePresentation()
            .WithTheme(OoxmlThemePresets.FluentDark)
            .AddTitleSlide(t => t
                .Title("深色主題封面測試")
                .Subtitle("驗證高對比度漸層與 12pt 頁尾")
                .Footer("2026 Morion AIVA"));

        // Act
        byte[] pptxBytes = pres.ToBytes();
        Dictionary<string, string> xmlParts = ReadZipXmlTexts(pptxBytes);
        string slideXml = xmlParts["ppt/slides/slide1.xml"];
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptxBytes);

        // Assert
        Assert.IsTrue(slideXml.Contains("val=\"163554\"", StringComparison.Ordinal));
        Assert.IsFalse(slideXml.Contains("val=\"4CC2FF\"", StringComparison.Ordinal));
        Assert.IsFalse(audit.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeLowContrast), FormatAuditIssues(audit));
        Assert.IsFalse(audit.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeFontTooSmall), FormatAuditIssues(audit));
    }

    /// <summary>
    /// 測試超出畫布邊界之元素應由版面稽核器回報 SLIDE_OUT_OF_BOUNDS 錯誤。
    /// </summary>
    [TestMethod]
    public void Given_OutOfBoundsShape_When_AuditingLayout_Then_ReportsOutOfBoundsError()
    {
        // Arrange
        byte[] pptxBytes = MorionDocument.CreatePresentation()
            .AddSlide(s => s.AddTextBox("Overflow right edge", 12.50, 1.50, 2.00, 0.80, tb => tb.FontSize(14)))
            .ToBytes();

        // Act
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptxBytes);

        // Assert
        Assert.IsTrue(audit.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeOutOfBounds &&
                                            i.Severity == PresentationLayoutIssueSeverity.Error));
    }

    /// <summary>
    /// 測試貼邊違反安全邊界之文字方塊應回報 SLIDE_SAFE_MARGIN_VIOLATION 警告。
    /// </summary>
    [TestMethod]
    public void Given_SafeMarginViolationShape_When_AuditingLayout_Then_ReportsSafeMarginWarning()
    {
        // Arrange
        byte[] pptxBytes = MorionDocument.CreatePresentation()
            .AddSlide(s => s.AddTextBox("Too close to left edge", 0.10, 1.50, 4.00, 0.80, tb => tb.FontSize(14)))
            .ToBytes();

        // Act
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptxBytes);

        // Assert
        Assert.IsTrue(audit.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeSafeMarginViolation &&
                                            i.Severity == PresentationLayoutIssueSeverity.Warning));
    }

    /// <summary>
    /// 測試兩個同層內容文字框重疊時應回報 SLIDE_ELEMENT_OVERLAP 警告。
    /// </summary>
    [TestMethod]
    public void Given_OverlappingSiblingTextBoxes_When_AuditingLayout_Then_ReportsElementOverlapWarning()
    {
        // Arrange
        byte[] pptxBytes = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .AddTextBox("First overlapping box", 1.00, 1.50, 4.00, 1.20, tb => tb.FontSize(16))
                .AddTextBox("Second overlapping box", 2.50, 1.80, 4.00, 1.20, tb => tb.FontSize(16)))
            .ToBytes();

        // Act
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptxBytes);

        // Assert
        Assert.IsTrue(audit.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeElementOverlap));
    }

    /// <summary>
    /// 測試過長文字塞入過矮文字框時應回報 SLIDE_TEXT_OVERFLOW 警告。
    /// </summary>
    [TestMethod]
    public void Given_OverflowingTextBox_When_AuditingLayout_Then_ReportsTextOverflowWarning()
    {
        // Arrange
        string longParagraph = string.Concat(Enumerable.Repeat("這是一段用來測試高度溢位的超長中文段落文字內容。", 12));
        byte[] pptxBytes = MorionDocument.CreatePresentation()
            .AddSlide(s => s.AddTextBox(longParagraph, 1.00, 1.50, 3.00, 0.55, tb => tb.FontSize(16).AutoFit(false)))
            .ToBytes();

        // Act
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptxBytes);

        // Assert
        Assert.IsTrue(audit.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeTextOverflow));
    }

    /// <summary>
    /// 測試使用小於 12pt 字級之文字應回報 SLIDE_FONT_TOO_SMALL 警告。
    /// </summary>
    [TestMethod]
    public void Given_Sub12PtFontRun_When_AuditingLayout_Then_ReportsFontTooSmallWarning()
    {
        // Arrange
        byte[] pptxBytes = MorionDocument.CreatePresentation()
            .AddSlide(s => s.AddTextBox("Tiny 9pt caption", 1.00, 1.50, 4.00, 0.80, tb => tb.FontSize(9.0)))
            .ToBytes();

        // Act
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptxBytes);

        // Assert
        Assert.IsTrue(audit.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeFontTooSmall));
    }

    /// <summary>
    /// 測試淺灰字放在白色背景上（低於 WCAG 4.5:1 對比度）應回報 SLIDE_LOW_CONTRAST 警告。
    /// </summary>
    [TestMethod]
    public void Given_LowContrastTextOnWhiteBackground_When_AuditingLayout_Then_ReportsLowContrastWarning()
    {
        // Arrange
        byte[] pptxBytes = MorionDocument.CreatePresentation()
            .AddSlide(s => s.AddTextBox("Barely visible text", 1.00, 1.50, 5.00, 0.80, tb => tb.FontSize(14.0).Color("D9D9D9").Fill("FFFFFF")))
            .ToBytes();

        // Act
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptxBytes);

        // Assert
        Assert.IsTrue(audit.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeLowContrast));
    }

    private static PresentationBuilder BuildCompleteSemanticDeck(OoxmlTheme theme, byte[] pngBytes)
    {
        return MorionDocument.CreatePresentation()
            .WithMetadata(m => m
                .Title("Morion 1.1 語意簡報驗證")
                .Author("Morion AIVA")
                .Subject("Automated Architecture")
                .CreatedUtc(OoxmlTestFixtures.FixedUtc)
                .ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithTheme(theme)
            .AddCoverSlide(new CoverSlideSpec
            {
                Eyebrow = "ARCHITECTURE 2026",
                Title = "Morion.Document 1.1 語意排版引擎",
                Subtitle = "零手動座標計算、全自動安全區與 WCAG 2.1 對比守護",
                MetaText = "2026 Q2 技術評審",
                Highlights =
                [
                    new CoverHighlightItem("LAYOUTS", "9 大語意版型", "涵蓋封面、KPI、流程、比較表與圖表"),
                    new CoverHighlightItem("SPEED", "1 回合完成", "告別反覆修補與邊界試錯"),
                    new CoverHighlightItem("QUALITY", "0 違規稽核", "內建 OpenXML 與排版自動化驗證")
                ],
                SpeakerNotes = "開場介紹語意排版引擎與零修補目標。"
            })
            .AddSectionSlide(new SectionSlideSpec
            {
                SectionLabel = "SECTION 01",
                Title = "核心排版與視覺升級",
                Subtitle = "從基礎幾何圓角到多欄卡片自動對齊"
            })
            .AddBulletsSlide(new BulletsSlideSpec
            {
                Title = "三大核心能力升級",
                Lead = "全面對齊 Fluent 2 與繁體中文閱讀體驗",
                Items = SampleBullets,
                CalloutBadge = "ZERO MATH",
                CalloutTitle = "自動安全區",
                CalloutBody = "標題換行高度與底線位置動態計算，永遠不與內文重疊。",
                Footer = "Morion.Document 1.1"
            })
            .AddTwoColumnSlide(new TwoColumnSlideSpec
            {
                Title = "雙欄圖文與重點對照",
                Left = new TwoColumnBlock
                {
                    Badge = "架構圖示",
                    Heading = "原生安全畫布",
                    ImageBytes = pngBytes,
                    Body = "圖片與說明自動分配垂直空間。"
                },
                Right = new TwoColumnBlock
                {
                    Badge = "工程效益",
                    Heading = "品質與速度兼顧",
                    Bullets = ["單一 JSON 直出完整簡報", "支援針對單頁替換與局部修文"],
                    AccentTone = SlideAccentTone.Accent
                },
                Footer = "Morion.Document 1.1"
            })
            .AddBentoCardsSlide(new BentoCardsSlideSpec
            {
                Title = "四格 Bento 能力矩陣",
                Cards =
                [
                    new BentoCardItem { Badge = "01", Title = "精準圓角", Body = "依圖形寬高反算 adj，徹底消除巨型圓角。" },
                    new BentoCardItem { Badge = "02", Title = "中文排版", Body = "自動注入 zh-TW、eaLnBrk 與標點避頭尾。", AccentTone = SlideAccentTone.Accent },
                    new BentoCardItem { Badge = "03", Title = "五種母片", Body = "空白範本即內建完整 5 種 PowerPoint 標準版型。", AccentTone = SlideAccentTone.Success },
                    new BentoCardItem { Badge = "04", Title = "精準稽核", Body = "出圖即時掃描溢位、重疊與低對比。", AccentTone = SlideAccentTone.Warning }
                ],
                Footer = "Morion.Document 1.1"
            })
            .AddKpiSlide(new KpiSlideSpec
            {
                Title = "端對端效能指標",
                Kpis =
                [
                    new KpiItem { Value = "1 回合", Label = "平均生成次數", Description = "從 12 回合大幅收斂", DeltaBadge = "+92% 效率", Tone = SlideAccentTone.Primary },
                    new KpiItem { Value = "0 錯誤", Label = "OpenXML 驗證", Description = "Office 2021 嚴格通過", DeltaBadge = "100% 合規", Tone = SlideAccentTone.Success },
                    new KpiItem { Value = "≥ 4.5:1", Label = "WCAG 對比度", Description = "深淺雙主題自動選色", DeltaBadge = "AA 等級", Tone = SlideAccentTone.Accent }
                ],
                TakeawayHeading = "關鍵結論",
                Takeaways = ["語意宣告徹底消除 LLM 座標計算幻覺。", "支援直接匯出高品質純託管 PDF 預覽。"],
                Footer = "Morion.Document 1.1"
            })
            .AddTimelineSlide(new TimelineSlideSpec
            {
                Title = "四階段自動化出圖管線",
                Steps =
                [
                    new TimelineStepItem { StepLabel = "STEP 1", Title = "語意宣告", Description = "提供大綱與版型規格", Tone = SlideAccentTone.Primary },
                    new TimelineStepItem { StepLabel = "STEP 2", Title = "自動排版", Description = "安全區與字級自適應", Tone = SlideAccentTone.Accent },
                    new TimelineStepItem { StepLabel = "STEP 3", Title = "結構驗證", Description = "OpenXML 與版面稽核", Tone = SlideAccentTone.Success },
                    new TimelineStepItem { StepLabel = "STEP 4", Title = "即時預覽", Description = "零 COM 純託管 PDF 渲染", Tone = SlideAccentTone.Warning }
                ],
                SummaryHeading = "管線特色",
                SummaryItems = ["全程 NativeAOT 零外部相依", "內建箭頭連接線與摘要帶"],
                Footer = "Morion.Document 1.1"
            })
            .AddComparisonTableSlide(new ComparisonTableSlideSpec
            {
                Title = "新舊管線對比表",
                Headers = ComparisonHeaders,
                Rows = ComparisonRows,
                ColumnWidthsPercent = [22.0, 38.0, 40.0],
                HighlightColumnIndex = 2,
                Takeaway = "升級後大幅減少思考 Token 並完全避免破版與重疊。",
                Footer = "Morion.Document 1.1"
            })
            .AddChartSidebarSlide(new ChartSidebarSlideSpec
            {
                Title = "各季生成耗時趨勢",
                ConfigureChart = ch => ch
                    .Type(ChartType.Column)
                    .Title("平均耗時（秒）")
                    .Categories("Q1", "Q2", "Q3", "Q4")
                    .AddSeries("舊管線", [180.0, 165.0, 150.0, 145.0])
                    .AddSeries("Morion 1.1", [18.0, 12.0, 9.0, 8.0]),
                BadgeText = "提速 18 倍",
                BadgeTone = SlideAccentTone.Success,
                SidebarHeading = "數據解讀",
                Takeaways = ["省去 Roslyn 反覆編譯與重試。", "直接序列化 OOXML 毫秒級產出。"],
                Footer = "Morion.Document 1.1"
            })
            .AddSemanticSlide(new BlankSlideSpec
            {
                LayoutIndex1Based = 1,
                SpeakerNotes = "預留空白頁供現場延伸討論。"
            });
    }

    private static Dictionary<string, string> ReadZipXmlTexts(byte[] bytes)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var ms = new MemoryStream(bytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = new StreamReader(entry.Open());
                result[entry.FullName.Replace('\\', '/')] = reader.ReadToEnd();
            }
        }

        return result;
    }

    private static string FormatAuditIssues(PresentationLayoutAuditReport report) =>
        string.Join(Environment.NewLine, report.Issues.Select(i => $"[Slide {i.SlideNumber} {i.Severity} {i.Code}] {i.Message}"));
}
