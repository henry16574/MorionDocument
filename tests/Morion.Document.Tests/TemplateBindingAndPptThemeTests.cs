using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Export;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Styling;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed class TemplateBindingAndPptThemeTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

    /// <summary>
    /// 測試 WordTemplateEditor.BindData 處理跨 Run 巢狀鍵值、布林條件區塊與反向條件區塊時，應正確展開頁首、頁尾與內文並通過 Office 2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordTemplateWithSplitRunsNestedFieldsAndConditionals_When_BindingData_Then_ExpandsScalarsAndSectionsWithZeroSdkErrors()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Invoice Template").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithHeader("Account: {{Customer.Name}}")
            .WithFooter("Invoice #{{Invoice.Number}}")
            .AddParagraph("Placeholder")
            .AddParagraph("{{#ShowDiscount}}VIP discount {{DiscountPct}}% applied.{{/ShowDiscount}}{{#HiddenFlag}}SHOULD_NOT_APPEAR{{/HiddenFlag}}")
            .AddParagraph("{{^HasBackorder}}All items in stock.{{/HasBackorder}}")
            .AddParagraph("{{#ShowExtraBlock}}")
            .AddParagraph("Extra clause for {{Customer.City}}.")
            .AddParagraph("{{/ShowExtraBlock}}")
            .AddParagraph("{{#SkipBlock}}")
            .AddParagraph("Removed block text.")
            .AddParagraph("{{/SkipBlock}}")
            .ToBytes();

        byte[] templateDocx = MutateZip(baseDocx, entries =>
        {
            XDocument docXml = ParseXml(entries["word/document.xml"]);
            XElement firstP = docXml.Descendants(W + "p").First();
            firstP.Elements(W + "r").Remove();
            firstP.Add(
                new XElement(W + "r", new XElement(W + "rPr", new XElement(W + "b")), new XElement(W + "t", "Dear {{Cus")),
                new XElement(W + "r", new XElement(W + "t", "tomer.Na")),
                new XElement(W + "r", new XElement(W + "t", "me}}, Total: ${{Invoice.Total}}")));
            entries["word/document.xml"] = SerializeXml(docXml);
        });

        TemplateDataModel model = TemplateDataModel.Create()
            .SetObject("Customer", c => c.Set("Name", "Contoso").Set("City", "Taipei"))
            .SetObject("Invoice", inv => inv.Set("Number", 2026001).Set("Total", 1499.50m, "N2"))
            .Set("ShowDiscount", true)
            .Set("DiscountPct", 15)
            .Set("HiddenFlag", false)
            .Set("HasBackorder", false)
            .Set("ShowExtraBlock", true)
            .Set("SkipBlock", false);

        // Act
        byte[] boundBytes = MorionDocument.BindWordTemplate(templateDocx, model);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(boundBytes, OoxmlDocumentKind.Word);
        string bodyText = MorionDocument.ExtractText(new MemoryStream(boundBytes));
        string headerXml = ReadZipEntryText(boundBytes, "word/header1.xml");
        string footerXml = ReadZipEntryText(boundBytes, "word/footer1.xml");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        StringAssert.Contains(bodyText, "Dear Contoso, Total: $1,499.50");
        StringAssert.Contains(bodyText, "VIP discount 15% applied.");
        StringAssert.Contains(bodyText, "All items in stock.");
        StringAssert.Contains(bodyText, "Extra clause for Taipei.");
        Assert.IsFalse(bodyText.Contains("SHOULD_NOT_APPEAR", StringComparison.Ordinal));
        Assert.IsFalse(bodyText.Contains("Removed block text.", StringComparison.Ordinal));
        StringAssert.Contains(headerXml, "Account: Contoso");
        StringAssert.Contains(footerXml, "Invoice #2026001");
    }

    /// <summary>
    /// 測試 Word 表格列迴圈與段落區塊迴圈應複製範本列並保留儲存格底色與字型，同時展開所有項目且通過 Office 2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordTemplateWithTableRowLoopAndParagraphBlockLoop_When_BindingData_Then_ClonesRowsPreservingStylesAndExpandsBlocks()
    {
        // Arrange
        byte[] templateDocx = MorionDocument.CreateWord()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddTable(t => t
                .Style(WordTablePreset.HeaderAccent)
                .AddHeaderRow("Item", "Qty", "Price")
                .AddRow(r => r
                    .AddCell("{{#Items}}{{Name}}", c => c.Shading("EBF3FC").Bold())
                    .AddCell("{{Qty}}", c => c.Shading("EBF3FC"))
                    .AddCell("${{Price}}{{/Items}}", c => c.Shading("EBF3FC"))))
            .AddParagraph("{{#Sections}}")
            .AddParagraph("Section {{@number}}: {{Title}} - {{Summary}}")
            .AddParagraph("{{/Sections}}")
            .AddParagraph("{{^PendingAlerts}}Zero alerts{{/PendingAlerts}}")
            .ToBytes();

        TemplateDataModel model = TemplateDataModel.Create()
            .SetList("Items", list => list
                .AddItem(i => i.Set("Name", "GPU").Set("Qty", 2).Set("Price", "1200"))
                .AddItem(i => i.Set("Name", "SSD").Set("Qty", 4).Set("Price", "180"))
                .AddItem(i => i.Set("Name", "RAM").Set("Qty", 8).Set("Price", "95")))
            .SetList("Sections", list => list
                .AddItem(s => s.Set("Title", "Compute").Set("Summary", "Dual accelerators"))
                .AddItem(s => s.Set("Title", "Storage").Set("Summary", "NVMe RAID")))
            .SetList("PendingAlerts", _ => { });

        // Act
        byte[] boundBytes = MorionDocument.BindWordTemplate(templateDocx, model);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(boundBytes, OoxmlDocumentKind.Word);
        XDocument docXml = ReadZipXml(boundBytes, "word/document.xml");
        List<XElement> rows = docXml.Descendants(W + "tr").ToList();
        string bodyText = MorionDocument.ExtractText(new MemoryStream(boundBytes));

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(4, rows.Count, "Header row + 3 cloned item rows expected.");
        Assert.AreEqual(9, rows.Skip(1).SelectMany(r => r.Descendants(W + "shd")).Count(s => (string?)s.Attribute(W + "fill") == "EBF3FC"));
        StringAssert.Contains(bodyText, "GPU");
        StringAssert.Contains(bodyText, "SSD");
        StringAssert.Contains(bodyText, "RAM");
        StringAssert.Contains(bodyText, "Section 1: Compute - Dual accelerators");
        StringAssert.Contains(bodyText, "Section 2: Storage - NVMe RAID");
        StringAssert.Contains(bodyText, "Zero alerts");
    }

    /// <summary>
    /// 測試 Word 行內圖片佔位符 ({{image:Logo}}) 在跨 Run 拆分時應正確替換為合法 w:drawing 並通過 Office 2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordTemplateWithInlineImagePlaceholder_When_BindingData_Then_ReplacesTagWithValidDrawingAndZeroSdkErrors()
    {
        // Arrange
        byte[] logoPng = OoxmlTestFixtures.CreateDeterministicPng(40, 20);
        byte[] baseDocx = MorionDocument.CreateWord()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddParagraph("Image holder")
            .ToBytes();

        byte[] templateDocx = MutateZip(baseDocx, entries =>
        {
            XDocument docXml = ParseXml(entries["word/document.xml"]);
            XElement p = docXml.Descendants(W + "p").First();
            p.Elements(W + "r").Remove();
            p.Add(
                new XElement(W + "r", new XElement(W + "t", "Brand: {{ima")),
                new XElement(W + "r", new XElement(W + "t", "ge:Logo}} Official")));
            entries["word/document.xml"] = SerializeXml(docXml);
        });

        // Act
        byte[] boundBytes = MorionDocument.BindWordTemplate(templateDocx, data => data
            .SetImage("Logo", logoPng, widthInches: 1.5, altText: "Company Logo"));
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(boundBytes, OoxmlDocumentKind.Word);
        XDocument outDoc = ReadZipXml(boundBytes, "word/document.xml");
        string extractedText = MorionDocument.ExtractText(new MemoryStream(boundBytes));

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(1, outDoc.Descendants(W + "drawing").Count());
        Assert.AreEqual("Company Logo", (string?)outDoc.Descendants(Wp + "docPr").First().Attribute("descr"));
        StringAssert.Contains(extractedText, "Brand:");
        StringAssert.Contains(extractedText, "Official");
        Assert.IsFalse(extractedText.Contains("{{image:Logo}}", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試 PresentationTemplateEditor.BindData 應正確展開純量、條件、投影片重複迴圈 ({{#Slides}}) 與表格列迴圈並維持 sldIdLst 順序及獨立備忘稿。
    /// </summary>
    [TestMethod]
    public void Given_PresentationTemplateWithSlideRepeatLoopAndTableLoop_When_BindingData_Then_ClonesSlidesInOrderWithExclusiveNotesAndRows()
    {
        // Arrange
        byte[] templatePptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Quarterly Deck").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddSlide(s => s
                .Title("{{DeckTitle}} {{#ShowDraft}}(DRAFT){{/ShowDraft}}")
                .AddTextBox("Prepared for {{Client}}", 0.8, 1.8, 10.0, 0.8)
                .WithSpeakerNotes("Opening for {{Client}}"))
            .AddSlide(s => s
                .Title("Region: {{Region}}")
                .AddTable(0.8, 1.8, 10.5, 3.0, tbl => tbl
                    .AddHeaderRow("Metric", "Value")
                    .AddRow("{{#Metrics}}{{Label}}", "{{Amount}}{{/Metrics}}"))
                .WithSpeakerNotes("{{#Slides}}\nPresenter notes for {{Region}}"))
            .AddSlide(s => s
                .Title("Closing {{Year}}")
                .AddTextBox("{{^HasOpenRisks}}All clear{{/HasOpenRisks}}", 0.8, 1.8, 8.0, 0.8))
            .ToBytes();

        TemplateDataModel model = TemplateDataModel.Create()
            .Set("DeckTitle", "FY26 Review")
            .Set("ShowDraft", true)
            .Set("Client", "Fabrikam")
            .Set("Year", 2026)
            .Set("HasOpenRisks", false)
            .SetList("Slides", slides => slides
                .AddItem(s => s.Set("Region", "North").SetList("Metrics", m => m
                    .AddItem(r => r.Set("Label", "ARR").Set("Amount", "$4.2M"))
                    .AddItem(r => r.Set("Label", "NPS").Set("Amount", "72"))))
                .AddItem(s => s.Set("Region", "South").SetList("Metrics", m => m
                    .AddItem(r => r.Set("Label", "ARR").Set("Amount", "$3.1M"))
                    .AddItem(r => r.Set("Label", "NPS").Set("Amount", "68"))))
                .AddItem(s => s.Set("Region", "West").SetList("Metrics", m => m
                    .AddItem(r => r.Set("Label", "ARR").Set("Amount", "$5.8M"))
                    .AddItem(r => r.Set("Label", "NPS").Set("Amount", "79")))));

        // Act
        byte[] boundBytes = MorionDocument.BindPresentationTemplate(templatePptx, model);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(boundBytes, OoxmlDocumentKind.Presentation);
        PresentationSlidesInspectionReport report = MorionDocument.InspectPresentationSlides(boundBytes);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(5, report.SlideCount);
        Assert.AreEqual("FY26 Review (DRAFT)", report.Slides[0].Title);
        Assert.AreEqual("Opening for Fabrikam", report.Slides[0].SpeakerNotes);
        Assert.AreEqual("Region: North", report.Slides[1].Title);
        Assert.AreEqual("Presenter notes for North", report.Slides[1].SpeakerNotes);
        Assert.AreEqual("Region: South", report.Slides[2].Title);
        Assert.AreEqual("Presenter notes for South", report.Slides[2].SpeakerNotes);
        Assert.AreEqual("Region: West", report.Slides[3].Title);
        Assert.AreEqual("Presenter notes for West", report.Slides[3].SpeakerNotes);
        Assert.AreEqual("Closing 2026", report.Slides[4].Title);
        Assert.IsTrue(report.Slides[1].TextLines.Any(t => t.Contains("$4.2M", StringComparison.Ordinal)));
        Assert.IsTrue(report.Slides[3].TextLines.Any(t => t.Contains("$5.8M", StringComparison.Ordinal)));
        Assert.IsTrue(report.Slides[4].TextLines.Any(t => t.Contains("All clear", StringComparison.Ordinal)));
    }

    /// <summary>
    /// 測試簡報輸出應使用原生 DrawingML a:schemeClr 與 +mj-/+mn- 主題字型綁定，且切換 theme1.xml 後 HTML5 輸出會動態反映新主題色槽。
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithThemeColorsAndFonts_When_SwitchingThemeXml_Then_EmitsSchemeClrAndDynamicallyUpdatesRenderedAccent()
    {
        // Arrange
        byte[] initialPptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Theme Binding Deck").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddSlide(s => s
                .Title("Dynamic Theme Heading")
                .AddShape(ShapeKind.RoundedRectangle, 0.8, 1.8, 4.0, 1.2, sh => sh
                    .Fill(OoxmlThemePresets.FluentLight.Colors.Primary)
                    .Text("Accent Card", "FFFFFF", 16.0, bold: true))
                .AddTextBox("Body text bound to dk1", 0.8, 3.3, 6.0, 0.8, tb => tb
                    .Color(OoxmlThemePresets.FluentLight.Colors.TextPrimary)))
            .ToBytes();

        // Act
        string slide1Xml = ReadZipEntryText(initialPptx, "ppt/slides/slide1.xml");
        byte[] rethemedPptx = PresentationTemplateEditor.Open(initialPptx)
            .ApplyTheme(OoxmlThemePresets.ExecutiveEmerald)
            .ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(rethemedPptx, OoxmlDocumentKind.Presentation);
        string rethemedHtml = OoxmlHtmlExporter.ConvertToHtml(rethemedPptx);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        StringAssert.Contains(slide1Xml, "<a:schemeClr val=\"accent1\"");
        StringAssert.Contains(slide1Xml, "<a:schemeClr val=\"dk1\"");
        StringAssert.Contains(slide1Xml, "typeface=\"+mj-lt\"");
        StringAssert.Contains(slide1Xml, "typeface=\"+mj-ea\"");
        StringAssert.Contains(slide1Xml, "typeface=\"+mn-lt\"");
        StringAssert.Contains(slide1Xml, "typeface=\"+mn-ea\"");
        StringAssert.Contains(rethemedHtml, "#0F5132");
    }

    /// <summary>
    /// 測試語意 Bento、KPI、Timeline 與 TwoColumn 投影片應將複合卡片群組化為合法 OOXML p:grpSp，並同時通過 OpenXmlValidator Office2021 零錯誤與版面稽核零警告。
    /// </summary>
    [TestMethod]
    public void Given_SemanticBentoKpiTimelineTwoColumnSlides_When_ValidatingAndAuditing_Then_EmitsValidGrpSpWithZeroErrorsAndZeroWarnings()
    {
        // Arrange
        byte[] pptxBytes = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Grouped Cards Deck").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddTwoColumnSlide(new TwoColumnSlideSpec
            {
                Title = "Two Column Grouped Cards",
                Left = new TwoColumnBlock { Badge = "LEFT", Heading = "Architecture", Body = "Grouped card left column." },
                Right = new TwoColumnBlock { Badge = "RIGHT", Heading = "Delivery", Body = "Grouped card right column.", AccentTone = SlideAccentTone.Accent }
            })
            .AddBentoCardsSlide(new BentoCardsSlideSpec
            {
                Title = "Bento Grouped Matrix",
                Cards =
                [
                    new BentoCardItem { Badge = "01", Title = "Speed", Body = "Zero reflection AOT speed." },
                    new BentoCardItem { Badge = "02", Title = "Fidelity", Body = "Native theme color binding.", AccentTone = SlideAccentTone.Accent },
                    new BentoCardItem { Badge = "03", Title = "Grouping", Body = "Single-drag PowerPoint cards.", AccentTone = SlideAccentTone.Success }
                ]
            })
            .AddKpiSlide(new KpiSlideSpec
            {
                Title = "Grouped KPI Tiles",
                Kpis =
                [
                    new KpiItem { Value = "99.9%", Label = "Uptime", Description = "Measured SLA", DeltaBadge = "+0.4%" },
                    new KpiItem { Value = "0", Label = "SDK Errors", Description = "Office 2021 schema", DeltaBadge = "PASS", Tone = SlideAccentTone.Success }
                ]
            })
            .AddTimelineSlide(new TimelineSlideSpec
            {
                Title = "Grouped Timeline Steps",
                Steps =
                [
                    new TimelineStepItem { StepLabel = "STEP 1", Title = "Design", Description = "Define semantic model" },
                    new TimelineStepItem { StepLabel = "STEP 2", Title = "Build", Description = "Emit native OOXML", Tone = SlideAccentTone.Accent },
                    new TimelineStepItem { StepLabel = "STEP 3", Title = "Verify", Description = "Audit layout and SDK", Tone = SlideAccentTone.Success }
                ]
            })
            .ToBytes();

        // Act
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptxBytes, OoxmlDocumentKind.Presentation);
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptxBytes);
        XDocument slide1 = ReadZipXml(pptxBytes, "ppt/slides/slide1.xml");
        XDocument slide2 = ReadZipXml(pptxBytes, "ppt/slides/slide2.xml");
        XDocument slide3 = ReadZipXml(pptxBytes, "ppt/slides/slide3.xml");
        XDocument slide4 = ReadZipXml(pptxBytes, "ppt/slides/slide4.xml");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(0, audit.ErrorCount, string.Join("; ", audit.Issues.Select(i => i.Message)));
        Assert.AreEqual(0, audit.WarningCount, string.Join("; ", audit.Issues.Select(i => i.Message)));
        Assert.AreEqual(2, slide1.Descendants(P + "grpSp").Count());
        Assert.AreEqual(3, slide2.Descendants(P + "grpSp").Count());
        Assert.AreEqual(2, slide3.Descendants(P + "grpSp").Count());
        Assert.AreEqual(3, slide4.Descendants(P + "grpSp").Count());
    }

    /// <summary>
    /// 測試 PresentationLayoutAuditor 面對帶有非等比縮放 chOff/chExt 之 p:grpSp 群組時，應正確轉換子圖形座標並檢出超出邊界之錯誤。
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithOutOfBoundsChildInsideScaledGrpSp_When_AuditingLayout_Then_ResolvesGroupTransformAndReportsOutOfBoundsError()
    {
        // Arrange
        byte[] basePptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s.Title("Scaled Group Audit"))
            .ToBytes();

        byte[] mutatedPptx = MutateZip(basePptx, entries =>
        {
            XDocument slide1 = ParseXml(entries["ppt/slides/slide1.xml"]);
            XElement spTree = slide1.Descendants(P + "spTree").Single();
            // Group at x=10in, y=2in, ext=4x2in with child space chOff=(0,0), chExt=2x1in (2x scale).
            // Child at x=1in, w=2in maps to absX=12in, absW=4in -> right=16in > 13.333in.
            spTree.Add(new XElement(P + "grpSp",
                new XElement(P + "nvGrpSpPr",
                    new XElement(P + "cNvPr", new XAttribute("id", "90"), new XAttribute("name", "Scaled Group")),
                    new XElement(P + "cNvGrpSpPr"),
                    new XElement(P + "nvPr")),
                new XElement(P + "grpSpPr",
                    new XElement(A + "xfrm",
                        new XElement(A + "off", new XAttribute("x", "9144000"), new XAttribute("y", "1828800")),
                        new XElement(A + "ext", new XAttribute("cx", "3657600"), new XAttribute("cy", "1828800")),
                        new XElement(A + "chOff", new XAttribute("x", "0"), new XAttribute("y", "0")),
                        new XElement(A + "chExt", new XAttribute("cx", "1828800"), new XAttribute("cy", "914400")))),
                new XElement(P + "sp",
                    new XElement(P + "nvSpPr",
                        new XElement(P + "cNvPr", new XAttribute("id", "91"), new XAttribute("name", "Overflow Child")),
                        new XElement(P + "cNvSpPr", new XAttribute("txBox", "1")),
                        new XElement(P + "nvPr")),
                    new XElement(P + "spPr",
                        new XElement(A + "xfrm",
                            new XElement(A + "off", new XAttribute("x", "914400"), new XAttribute("y", "0")),
                            new XElement(A + "ext", new XAttribute("cx", "1828800"), new XAttribute("cy", "457200"))),
                        new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")),
                        new XElement(A + "noFill")),
                    new XElement(P + "txBody",
                        new XElement(A + "bodyPr", new XAttribute("wrap", "square")),
                        new XElement(A + "lstStyle"),
                        new XElement(A + "p",
                            new XElement(A + "r",
                                new XElement(A + "rPr", new XAttribute("lang", "en-US"), new XAttribute("sz", "1400")),
                                new XElement(A + "t", "Scaled Overflow")))))));
            entries["ppt/slides/slide1.xml"] = SerializeXml(slide1);
        });

        // Act
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(mutatedPptx);

        // Assert
        Assert.IsTrue(audit.Issues.Any(i =>
            i.Code == PresentationLayoutAuditor.CodeOutOfBounds &&
            string.Equals(i.ElementName, "Overflow Child", StringComparison.Ordinal)));
    }

    /// <summary>
    /// 測試 Word 匯出 HTML5 時應完整支援 w:gridSpan (colspan)、w:vMerge (rowspan)、tblGrid 欄寬與頁首／頁尾區塊。
    /// </summary>
    [TestMethod]
    public void Given_WordWithGridSpanVMergeAndHeaderFooter_When_ExportingHtml_Then_EmitsColspanRowspanColgroupAndHeaderFooterBands()
    {
        // Arrange
        byte[] docxBytes = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Merged Table Spec").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithHeader("Quarterly Architecture Spec")
            .WithFooter("Confidential Document")
            .AddTable(t => t
                .Style(WordTablePreset.HeaderAccent)
                .ColumnWidthsPercent(30, 35, 35)
                .AddHeaderRow("Category", "Metric", "Result")
                .AddRow(r => r
                    .AddCell("Reliability", c => c.RowSpan(2))
                    .AddCell("Uptime")
                    .AddCell("99.95%"))
                .AddRow(r => r
                    .AddCell("Combined Summary", c => c.ColSpan(2))))
            .ToBytes();

        // Act
        string html = MorionDocument.ConvertToHtml(docxBytes);

        // Assert
        StringAssert.Contains(html, "<header class=\"morion-header\">");
        StringAssert.Contains(html, "Quarterly Architecture Spec");
        StringAssert.Contains(html, "<footer class=\"morion-footer\">");
        StringAssert.Contains(html, "Confidential Document");
        StringAssert.Contains(html, "<colgroup>");
        StringAssert.Contains(html, "rowspan=\"2\"");
        StringAssert.Contains(html, "colspan=\"2\"");
    }

    /// <summary>
    /// 測試 PowerPoint 匯出 HTML5 時應遞迴渲染 p:grpSp 群組卡片、依 roundRect adj 精算 border-radius 並以 SVG 繪製 p:cxnSp 箭頭連接線。
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithGroupedCardsRoundRectAndConnectorArrows_When_ExportingHtml_Then_RendersGrpSpAccurateRadiusAndSvgArrows()
    {
        // Arrange
        byte[] pptxBytes = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("HTML Fidelity Deck").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddTimelineSlide(new TimelineSlideSpec
            {
                Title = "Delivery Pipeline",
                Steps =
                [
                    new TimelineStepItem { StepLabel = "STAGE 1", Title = "Ingest", Description = "Parse OOXML package" },
                    new TimelineStepItem { StepLabel = "STAGE 2", Title = "Render", Description = "Export responsive HTML5", Tone = SlideAccentTone.Accent }
                ]
            })
            .ToBytes();

        // Act
        string html = MorionDocument.ConvertToHtml(pptxBytes);

        // Assert
        StringAssert.Contains(html, "<div class=\"slide-group\" data-group=\"Timeline Step 1\">");
        StringAssert.Contains(html, "<div class=\"slide-group\" data-group=\"Timeline Step 2\">");
        StringAssert.Contains(html, "border-radius:10.67px;");
        StringAssert.Contains(html, "<svg class=\"slide-el slide-connector\"");
        StringAssert.Contains(html, "<line ");
        StringAssert.Contains(html, "<polygon points=");
    }

    /// <summary>
    /// 測試 Excel 匯出 HTML5 時應輸出欄寬 colgroup、合併儲存格 colspan/rowspan、漸層色階與資料橫條條件式格式。
    /// </summary>
    [TestMethod]
    public void Given_SpreadsheetWithConditionalFormattingColumnWidthsAndMergedCells_When_ExportingHtml_Then_RendersColgroupSpansTintsAndDataBars()
    {
        // Arrange
        byte[] xlsxBytes = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.Title("CF Fidelity Sheet").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("Metrics", ws => ws
                .ColumnWidth(1, 24.0)
                .ColumnWidth(2, 16.0)
                .ColumnWidth(3, 18.0)
                .Cell("A1", c => c.Text("Executive Summary").Bold())
                .MergeCells("A1:C1")
                .Cell("A2", c => c.Text("Cluster A"))
                .MergeCells("A2:A3")
                .Cell("B2", c => c.Number(20.0))
                .Cell("C2", c => c.Number(40.0))
                .Cell("B3", c => c.Number(80.0))
                .Cell("C3", c => c.Number(100.0))
                .AddConditionalFormatting("B2:B3", cf => cf.ColorScale3("FDE7E9", "FFF4CE", "DFF6DD"))
                .AddConditionalFormatting("C2:C3", cf => cf
                    .DataBar("0F6CBD")
                    .WhenCellValue(ConditionalOperator.GreaterThan, "80", fillHex: "DFF6DD", fontColorHex: "107C10", bold: true)))
            .ToBytes();

        // Act
        string html = MorionDocument.ConvertToHtml(xlsxBytes);

        // Assert
        StringAssert.Contains(html, "<colgroup><col style=\"width:192px;\" />");
        StringAssert.Contains(html, "colspan=\"3\"");
        StringAssert.Contains(html, "rowspan=\"2\"");
        StringAssert.Contains(html, "background-color:#FDE7E9;");
        StringAssert.Contains(html, "background-color:#DFF6DD;");
        StringAssert.Contains(html, "color:#107C10;");
        StringAssert.Contains(html, "wb-databar-fill");
        StringAssert.Contains(html, "border-right:1px solid #0F6CBD;");
    }

    private static byte[] MutateZip(byte[] sourceBytes, Action<Dictionary<string, byte[]>> mutate)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using (var ms = new MemoryStream(sourceBytes))
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                using Stream s = entry.Open();
                using var copy = new MemoryStream();
                s.CopyTo(copy);
                entries[entry.FullName.Replace('\\', '/')] = copy.ToArray();
            }
        }

        mutate(entries);

        using var outMs = new MemoryStream();
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (KeyValuePair<string, byte[]> kvp in entries)
            {
                ZipArchiveEntry e = outZip.CreateEntry(kvp.Key, CompressionLevel.Optimal);
                e.LastWriteTime = OoxmlTestFixtures.FixedUtc;
                using Stream es = e.Open();
                es.Write(kvp.Value, 0, kvp.Value.Length);
            }
        }

        return outMs.ToArray();
    }

    private static XDocument ParseXml(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        return OoxmlXmlSecurity.LoadSecureXDocument(ms);
    }

    private static XDocument ReadZipXml(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry? entry = zip.GetEntry(entryPath);
        Assert.IsNotNull(entry, $"Missing ZIP entry '{entryPath}'.");
        using Stream s = entry.Open();
        return OoxmlXmlSecurity.LoadSecureXDocument(s);
    }

    private static string ReadZipEntryText(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry? entry = zip.GetEntry(entryPath);
        Assert.IsNotNull(entry, $"Missing ZIP entry '{entryPath}'.");
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static byte[] SerializeXml(XDocument doc)
    {
        using var ms = new MemoryStream();
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = false,
            OmitXmlDeclaration = false,
            CloseOutput = false
        };
        using (var writer = XmlWriter.Create(ms, settings))
        {
            doc.Save(writer);
        }

        return ms.ToArray();
    }
}
