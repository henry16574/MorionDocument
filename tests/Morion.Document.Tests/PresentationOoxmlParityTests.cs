using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Export;
using Morion.Document.Media;
using Morion.Document.Merge;
using Morion.Document.Pdf;
using Morion.Document.Presentation;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PresentationOoxmlParityTests
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly double[] ChartValues = [15.0, 32.0, 48.0];
    private static readonly double[] TwoPointValues = [10.0, 20.0];
    private static readonly int[] ExpectedSlideOne = [1];
    private static readonly int[] ExpectedSlideTwo = [2];
    private static readonly int[] ExpectedSlidesTwoAndThree = [2, 3];
    private static readonly byte[] MinimalWavPayload = Encoding.ASCII.GetBytes("RIFF$\0\0\0WAVEfmt \x10\0\0\0\x01\0\x01\0\x40\x1f\0\0\x40\x1f\0\0\x01\0\x08\0data\0\0\0\0");
    private static readonly byte[] MinimalMp4Payload = [0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2', 0x00, 0x00, 0x00, 0x00, (byte)'m', (byte)'p', (byte)'4', (byte)'2', (byte)'i', (byte)'s', (byte)'o', (byte)'m'];

    /// <summary>
    /// 測試完整企業級簡報經由 MorionDocument.ReadPresentation 讀取後，應精準還原版面、母片、章節、自訂放映、群組、圖表、表格、備忘稿與標籤，且通過 OpenXmlValidator 零錯誤。
    /// </summary>
    [TestMethod]
    public void Given_FullFeaturedDeck_When_ReadingPresentationDom_Then_ReturnsStructuredDocumentWithZeroSdkErrors()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(24, 16);
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Enterprise Deck").Author("Morion QA").Subject("Parity").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithSlideSize(SlideSizePreset.Widescreen16x9)
            .AddSection("Overview", 1)
            .AddSection("Details", 2)
            .AddCustomShow("Exec Brief", 1, 2)
            .WithShowProperties(p => p.ShowType(PresentationShowType.Browse).LoopContinuously(true).PenColor("#0F6CBD"))
            .WithHandoutMaster(true, "Handout Top", "Handout Bottom")
            .AddTag("DECK_ENV", "PROD")
            .AddTitleSlide(t => t.Title("Annual Review").Subtitle("FY 2026"))
            .AddSlide(s => s
                .Title("Deep Dive")
                .AddGroup("KPI Cluster", 0.6, 1.4, 4.0, 2.2, g => g
                    .AddShape(DrawingShapePreset.RoundedRectangle, 0.7, 1.5, 3.8, 1.0, sh => sh.Fill("#0F6CBD").Text("Revenue +24%", "#FFFFFF").AltText("KPI Card")))
                .AddTable(t => t.AddHeaderRow("Metric", "Value").AddRow("ARR", "$12M"), 5.0, 1.4, 3.5, 1.8)
                .AddImage(png, 0.6, 4.0, 2.0, 1.5, o => o.AltText("Product Visual"))
                .AddChart(c => c.Type(ChartType.Column).Title("Trend").Categories("Q1", "Q2", "Q3").AddSeries("FY26", ChartValues), 5.0, 3.6, 4.5, 2.8)
                .AddConnector(4.6, 2.0, 5.0, 2.0, c => c.Preset(SlideConnectorPreset.Straight).Color("#0F6CBD"))
                .WithSpeakerNotes("Discuss ARR trajectory.")
                .AddTag("OWNER", "FINANCE"))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("Enterprise Deck", dom.Metadata.Title);
        Assert.AreEqual("Morion QA", dom.Metadata.Author);
        Assert.AreEqual(2, dom.Slides.Count);
        Assert.IsTrue(dom.Masters.Count >= 1);
        Assert.IsTrue(dom.Layouts.Count >= 1);
        Assert.AreEqual(2, dom.Sections.Count);
        Assert.AreEqual("Overview", dom.Sections[0].Name);
        Assert.AreEqual(1, dom.CustomShows.Count);
        Assert.AreEqual("Exec Brief", dom.CustomShows[0].Name);
        Assert.IsNotNull(dom.ShowProperties);
        Assert.AreEqual(PresentationShowType.Browse, dom.ShowProperties.ShowType);
        Assert.IsTrue(dom.ShowProperties.LoopContinuously);
        Assert.IsNotNull(dom.HandoutMasterPartPath);
        Assert.IsTrue(dom.PresentationTags.Any(t => t.Name == "DECK_ENV" && t.Value == "PROD"));
        PresentationReadSlide slide2 = dom.Slides[1];
        Assert.AreEqual(1, slide2.Groups.Count);
        Assert.AreEqual("KPI Cluster", slide2.Groups[0].Name);
        Assert.AreEqual(1, slide2.Tables.Count);
        Assert.AreEqual(1, slide2.Images.Count);
        Assert.AreEqual("Product Visual", slide2.Images[0].AltText);
        Assert.AreEqual(1, slide2.Charts.Count);
        Assert.AreEqual(1, slide2.Connectors.Count);
        Assert.AreEqual("Discuss ARR trajectory.", slide2.NotesText);
        Assert.IsTrue(slide2.Tags.Any(t => t.Name == "OWNER" && t.Value == "FINANCE"));
    }

    /// <summary>
    /// 測試當簡報封包包含 VBA 巨集部件時，MorionDocument.ReadPresentation 應拒絕讀取並擲出 NotSupportedException。
    /// </summary>
    [TestMethod]
    public void Given_MacroEnabledPresentation_When_ReadingPresentationDom_Then_ThrowsNotSupportedException()
    {
        // Arrange
        byte[] cleanPptx = MorionDocument.CreatePresentation().AddSlide(s => s.Title("Clean")).ToBytes();
        TemplatePackage pkg = TemplatePackage.Open(cleanPptx, "ppt/presentation.xml");
        pkg.BinaryParts["ppt/vbaProject.bin"] = [0x01, 0x02, 0x03];
        byte[] macroBytes = pkg.ToBytes();

        // Act
        Action act = () => MorionDocument.ReadPresentation(macroBytes);

        // Assert
        Assert.ThrowsException<NotSupportedException>(act);
    }

    /// <summary>
    /// 測試投影片省略佔位符座標 a:xfrm 與背景 p:bg 時，ReadPresentation、InspectPresentationSlides、HTML 與 PDF 匯出皆應沿 slide → slideLayout → slideMaster 繼承解析。
    /// </summary>
    [TestMethod]
    public void Given_SlideInheritingPlaceholderTransformAndBackground_When_ReadingInspectingAndExporting_Then_ResolvesLayoutAndMasterDefaults()
    {
        // Arrange
        byte[] basePptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s.Title("Placeholder Fallback"))
            .ToBytes();
        TemplatePackage pkg = TemplatePackage.Open(basePptx, "ppt/presentation.xml");
        XDocument masterDoc = pkg.GetRequiredXml("ppt/slideMasters/slideMaster1.xml");
        XElement masterCSld = masterDoc.Root!.Element(P + "cSld")!;
        masterCSld.Element(P + "bg")?.Remove();
        masterCSld.AddFirst(new XElement(P + "bg",
            new XElement(P + "bgPr",
                new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", "102A43"))),
                new XElement(A + "effectLst"))));

        XDocument layoutDoc = pkg.GetRequiredXml("ppt/slideLayouts/slideLayout1.xml");
        XElement layoutSpTree = layoutDoc.Root!.Element(P + "cSld")!.Element(P + "spTree")!;
        layoutSpTree.Add(new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr", new XAttribute("id", "20"), new XAttribute("name", "Title Placeholder")),
                new XElement(P + "cNvSpPr"),
                new XElement(P + "nvPr", new XElement(P + "ph", new XAttribute("type", "title")))),
            new XElement(P + "spPr",
                new XElement(A + "xfrm",
                    new XElement(A + "off", new XAttribute("x", "914400"), new XAttribute("y", "457200")),
                    new XElement(A + "ext", new XAttribute("cx", "7315200"), new XAttribute("cy", "914400"))),
                new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")))));

        XDocument slideDoc = pkg.GetRequiredXml("ppt/slides/slide1.xml");
        XElement slideCSld = slideDoc.Root!.Element(P + "cSld")!;
        slideCSld.Element(P + "bg")?.Remove();
        XElement slideSpTree = slideCSld.Element(P + "spTree")!;
        slideSpTree.Elements(P + "sp").Remove();
        slideSpTree.Add(new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr", new XAttribute("id", "2"), new XAttribute("name", "Inherited Title")),
                new XElement(P + "cNvSpPr"),
                new XElement(P + "nvPr", new XElement(P + "ph", new XAttribute("type", "title")))),
            new XElement(P + "spPr"),
            new XElement(P + "txBody",
                new XElement(A + "bodyPr"),
                new XElement(A + "lstStyle"),
                new XElement(A + "p",
                    new XElement(A + "r", new XElement(A + "rPr", new XAttribute("lang", "en-US")), new XElement(A + "t", "Inherited Heading"))))));
        byte[] inheritedPptx = pkg.ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(inheritedPptx);
        PresentationSlidesInspectionReport inspection = OoxmlPackageInspector.InspectPresentationSlides(inheritedPptx);
        string html = OoxmlHtmlExporter.ConvertToHtml(inheritedPptx);
        byte[] pdf = OoxmlPdfExporter.ConvertToPdf(inheritedPptx);

        // Assert
        Assert.AreEqual("102A43", dom.Slides[0].Background.ColorHex);
        Assert.AreEqual(1, dom.Slides[0].Shapes.Count);
        Assert.AreEqual(1.0, dom.Slides[0].Shapes[0].XInches, 0.01);
        Assert.AreEqual(0.5, dom.Slides[0].Shapes[0].YInches, 0.01);
        Assert.AreEqual(8.0, dom.Slides[0].Shapes[0].WInches, 0.01);
        Assert.AreEqual(1.0, dom.Slides[0].Shapes[0].HInches, 0.01);
        Assert.AreEqual(1.0, inspection.Slides[0].ShapeBounds[0].XInches, 0.01);
        StringAssert.Contains(html, "Inherited Heading");
        StringAssert.Contains(html, "#102A43");
        StringAssert.StartsWith(Encoding.ASCII.GetString(pdf, 0, 5), "%PDF-");
    }

    /// <summary>
    /// 測試透過 WithHidden 與 PresentationTemplateEditor.SetSlideHidden 標記隱藏投影片（show="0"）時，讀取器與檢查器應回報 IsHidden 且 HTML 與 PDF 預設應略過隱藏頁。
    /// </summary>
    [TestMethod]
    public void Given_HiddenSlidesAuthoredAndEdited_When_ReadingInspectingAndExporting_Then_MarksShowZeroAndSkipsHiddenInHtmlAndPdf()
    {
        // Arrange
        byte[] raw = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s.Title("Visible Slide One"))
            .AddSlide(s => s.Title("Authored Hidden Slide").WithHidden(true))
            .AddSlide(s => s.Title("Edited Hidden Slide"))
            .ToBytes();

        // Act
        byte[] edited = PresentationTemplateEditor.Open(raw).SetSlideHidden(3, true).ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(edited);
        PresentationSlidesInspectionReport inspection = OoxmlPackageInspector.InspectPresentationSlides(edited);
        string html = OoxmlHtmlExporter.ConvertToHtml(edited);
        byte[] pdf = OoxmlPdfExporter.ConvertToPdf(edited);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsFalse(dom.Slides[0].IsHidden);
        Assert.IsTrue(dom.Slides[1].IsHidden);
        Assert.IsTrue(dom.Slides[2].IsHidden);
        Assert.IsFalse(inspection.Slides[0].IsHidden);
        Assert.IsTrue(inspection.Slides[1].IsHidden);
        Assert.IsTrue(inspection.Slides[2].IsHidden);
        StringAssert.Contains(html, "Visible Slide One");
        Assert.IsFalse(html.Contains("Authored Hidden Slide", StringComparison.Ordinal));
        Assert.IsFalse(html.Contains("Edited Hidden Slide", StringComparison.Ordinal));
        StringAssert.StartsWith(Encoding.ASCII.GetString(pdf, 0, 5), "%PDF-");
    }

    /// <summary>
    /// 測試表格合併儲存格（gridSpan/rowSpan/hMerge/vMerge）、單格邊框/填色/對齊/富文字與真實 tableStyles.xml 定義皆正確輸出且通過 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_TableWithMergesCellStylesAndRealTableStyles_When_BuildingPresentation_Then_WritesValidSpansAndPassesSdkValidation()
    {
        // Arrange
        PresentationBuilder builder = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("Merged Table")
                .AddTable(t => t
                    .AddHeaderRow("Region", "Q1", "Q2")
                    .AddRow("APAC", "10", "12")
                    .AddRow("", "14", "18")
                    .MergeCells(0, 1, 1, 2)
                    .MergeCells(1, 0, 2, 1)
                    .RowHeight(0, 0.65)
                    .TableStyleId("{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}")
                    .StyleFlags(lastRow: true, firstCol: true)
                    .ConfigureCell(0, 1, c => c.Text("H1 Combined").Align(TextAlignment.Center).VerticalAlign(VerticalAlignment.Middle).Fill("#1E3A8A").TextColor("#FFFFFF").Borders("#FFFFFF", 1.5))
                    .ConfigureCell(1, 1, c => c.Fill("#ECFDF5").BorderLeft("#059669", 2.0).AddParagraph(p => p.AddRun("10", r => r.Bold().Color("#065F46")))),
                    0.8, 1.4, 10.0, 3.2));

        // Act
        byte[] pptx = builder.ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        TemplatePackage pkg = TemplatePackage.Open(pptx, "ppt/presentation.xml");
        int styleCount = pkg.GetRequiredXml("ppt/tableStyles.xml").Descendants(A + "tblStyle").Count();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(styleCount >= 3);
        PresentationReadTable table = dom.Slides[0].Tables[0];
        Assert.AreEqual("{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}", table.TableStyleId);
        Assert.AreEqual(2, table.Rows[0][1].GridSpan);
        Assert.IsTrue(table.Rows[0][2].IsHorizontalMergeContinuation);
        Assert.AreEqual(2, table.Rows[1][0].RowSpan);
        Assert.IsTrue(table.Rows[2][0].IsVerticalMergeContinuation);
        Assert.AreEqual("1E3A8A", table.Rows[0][1].FillColorHex);
        Assert.AreEqual("059669", table.Rows[1][1].BorderLeftColorHex);
    }

    /// <summary>
    /// 測試表格合併區域發生重疊時，SlideTableBuilder.MergeCells 應防禦並擲出 InvalidOperationException。
    /// </summary>
    [TestMethod]
    public void Given_OverlappingTableMergeRange_When_CallingMergeCells_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        var table = new SlideTableBuilder().AddRow("A", "B", "C").AddRow("D", "E", "F").MergeCells(0, 0, 2, 2);

        // Act
        Action act = () => table.MergeCells(1, 1, 1, 2);

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    /// <summary>
    /// 測試 187 種 ECMA-376 預設幾何目錄、自訂向量路徑 a:custGeom、旋轉翻轉、漸層/圖樣/圖片填滿、虛線箭頭、效果清單、替代文字與 AddGroup 群組。
    /// </summary>
    [TestMethod]
    public void Given_AdvancedShapesCustomGeometryFillsEffectsAndGroups_When_BuildingPresentation_Then_PreservesAllGeometryAndPassesSdkValidation()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(16, 16);
        var shadowGlow = new DocumentImageEffectOptions { DropShadow = true, ShadowBlurPx = 6.0, GlowRadiusPt = 4.0, GlowColorHex = "#0F6CBD" };
        PresentationBuilder builder = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("Shapes Parity")
                .AddShape(DrawingShapePreset.Star5, 0.5, 1.4, 2.0, 2.0, sh => sh
                    .GradientFill("#0F6CBD", "#38BDF8", 45.0)
                    .Border("#0C4A6E", 2.0)
                    .LineStyle(DrawingLineDashStyle.Dash, DrawingLineCapStyle.Round, DrawingLineJoinStyle.Miter, DrawingArrowHeadKind.Oval, DrawingArrowHeadKind.Triangle)
                    .Rotation(30.0).FlipHorizontal().Effects(shadowGlow).AltText("Gradient Star"))
                .AddShape("gear6", 3.0, 1.4, 2.0, 2.0, sh => sh.PatternFill("pct20", "#1E3A8A", "#DBEAFE").AltText("Gear Six"))
                .AddShape(ShapeKind.Rectangle, 5.5, 1.4, 2.2, 2.0, sh => sh
                    .CustomGeometry(g => g.CoordinateSpace(1000, 1000).MoveTo(0, 1000).LineTo(500, 0).CubicBezierTo(700, 200, 900, 600, 1000, 1000).Close())
                    .ImageFill(png).FlipVertical().AltText("Custom Path"))
                .AddGroup("Auto Bounded Group", g => g
                    .AddShape(DrawingShapePreset.Hexagon, 8.2, 1.4, 1.8, 1.4, sh => sh.Fill("#059669").Text("Node A", "#FFFFFF"))
                    .AddShape(DrawingShapePreset.Diamond, 10.2, 1.4, 1.6, 1.4, sh => sh.NoFill().Border("#059669", 1.5))));

        // Act
        byte[] pptx = builder.ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(187, DrawingPresetGeometryCatalog.AllPresets.Count);
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        PresentationReadSlide slide = dom.Slides[0];
        PresentationReadShape star = slide.Shapes.First(sh => sh.PresetGeometry == "star5");
        Assert.AreEqual("gradient", star.FillKind);
        Assert.AreEqual(30.0, star.RotationDegrees, 0.1);
        Assert.IsTrue(star.FlipHorizontal);
        Assert.AreEqual("dash", star.StrokeDashStyle);
        Assert.AreEqual("Gradient Star", star.AltText);
        Assert.IsTrue(slide.Shapes.Any(sh => sh.PresetGeometry == "gear6" && sh.FillKind == "pattern"));
        PresentationReadShape custom = slide.Shapes.First(sh => sh.HasCustomGeometry);
        Assert.IsTrue(custom.FlipVertical);
        Assert.AreEqual("blip", custom.FillKind);
        Assert.AreEqual(1, slide.Groups.Count);
        Assert.AreEqual(2, slide.Groups[0].Shapes.Count);
    }

    /// <summary>
    /// 測試傳入不合法的預設幾何名稱時，DrawingPresetGeometryCatalog.NormalizePreset 應擲出 ArgumentException。
    /// </summary>
    [TestMethod]
    public void Given_UnknownPresetGeometryName_When_NormalizingPreset_Then_ThrowsArgumentException()
    {
        // Arrange
        const string invalidPreset = "nonExistentPolygon999";

        // Act
        Action act = () => DrawingPresetGeometryCatalog.NormalizePreset(invalidPreset);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 測試 DrawingML 富文字編號清單 a:buAutoNum、多階層縮排 lvl、刪除線、上下標、動態欄位 a:fld、AutoFit、RTL 與直書皆正確還原並通過 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_RichDrawingMlTextFeatures_When_BuildingPresentation_Then_RoundTripsAllTypographyAndPassesSdkValidation()
    {
        // Arrange
        PresentationBuilder builder = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("Typography Parity")
                .AddRichTextBox(0.6, 1.4, 8.0, 3.8, rt => rt
                    .AutoFitMode(SlideTextAutoFitMode.Shape)
                    .AltText("Rich Frame")
                    .AddParagraph(p => p
                        .NumberedBullet("arabicPeriod", 3)
                        .Level(2)
                        .RightToLeft(true)
                        .AddRun("H", r => r.Bold())
                        .AddRun("2", r => r.Subscript())
                        .AddRun("O ", r => r.Strikethrough())
                        .AddRun("TM", r => r.Superscript()))
                    .AddParagraph(p => p
                        .AddText("Page ")
                        .AddSlideNumberField()
                        .AddText(" | ")
                        .AddDateTimeField("2026-12-27")
                        .AddText(" | ")
                        .AddFooterField("Confidential")))
                .AddRichTextBox(9.0, 1.4, 2.5, 4.0, rt => rt
                    .AutoFitMode(SlideTextAutoFitMode.None)
                    .VerticalText(SlideVerticalTextDirection.EastAsianVertical)
                    .AddParagraph("直書排版測試")));

        // Act
        byte[] pptx = builder.ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        PresentationReadShape richShape = dom.Slides[0].Shapes.First(sh => sh.AltText == "Rich Frame");
        Assert.AreEqual("shape", richShape.AutoFitMode);
        PresentationReadParagraph p0 = richShape.Paragraphs[0];
        Assert.AreEqual("arabicPeriod", p0.AutoNumberType);
        Assert.AreEqual(3, p0.AutoNumberStartAt);
        Assert.AreEqual(2, p0.Level);
        Assert.IsTrue(p0.IsRightToLeft);
        Assert.IsTrue(p0.Runs.Any(r => r.BaselinePermille == -25000));
        Assert.IsTrue(p0.Runs.Any(r => r.Strikethrough));
        Assert.IsTrue(p0.Runs.Any(r => r.BaselinePermille == 30000));
        PresentationReadParagraph p1 = richShape.Paragraphs[1];
        Assert.IsTrue(p1.Runs.Any(r => r.IsField && r.FieldType == "slidenum"));
        Assert.IsTrue(p1.Runs.Any(r => r.IsField && r.FieldType == "datetime"));
        Assert.IsTrue(p1.Runs.Any(r => r.IsField && r.FieldType == "footer"));
        PresentationReadShape vertShape = dom.Slides[0].Shapes.First(sh => sh.VerticalTextDirection == "eaVert");
        Assert.AreEqual("none", vertShape.AutoFitMode);
    }

    /// <summary>
    /// 測試段落大綱層級超出 0..8 範圍時，SlideRichParagraphBuilder.Level 應擲出 ArgumentOutOfRangeException。
    /// </summary>
    [TestMethod]
    public void Given_OutOfRangeParagraphLevel_When_CallingLevel_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var para = new SlideRichParagraphBuilder();

        // Act
        Action act = () => para.Level(9);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試圖片裁切 a:srcRect、旋轉翻轉、邊框 a:ln 與替代文字 descr 皆正確輸出且可由 PresentationReader 還原並通過 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_CroppedRotatedBorderedPicture_When_BuildingPresentation_Then_WritesSrcRectBorderAndAltTextWithZeroSdkErrors()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(32, 24);
        PresentationBuilder builder = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("Picture Parity")
                .AddImage(png, 1.0, 1.5, 4.0, 3.0, o => o
                    .Crop(10.0, 5.0, 15.0, 20.0)
                    .Rotation(15.0)
                    .FlipHorizontal()
                    .Border("#0F6CBD", 2.5, DrawingLineDashStyle.Dash)
                    .AltText("Cropped Architecture Photo")));

        // Act
        byte[] pptx = builder.ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        PresentationReadImage img = dom.Slides[0].Images[0];
        Assert.AreEqual("Cropped Architecture Photo", img.AltText);
        Assert.AreEqual(10.0, img.CropLeftPercent!.Value, 0.1);
        Assert.AreEqual(5.0, img.CropTopPercent!.Value, 0.1);
        Assert.AreEqual(15.0, img.CropRightPercent!.Value, 0.1);
        Assert.AreEqual(20.0, img.CropBottomPercent!.Value, 0.1);
        Assert.AreEqual(15.0, img.RotationDegrees, 0.1);
        Assert.IsTrue(img.FlipHorizontal);
        Assert.AreEqual("0F6CBD", img.BorderColorHex);
        Assert.AreEqual(2.5, img.BorderWidthPt!.Value, 0.05);
    }

    /// <summary>
    /// 測試傳統留言（p:cmLst）與現代 Office 2021+ 留言及回覆（p188:cmLst）的建立、範本編輯器新增與讀取皆正確無誤並通過 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_LegacyAndModernP188CommentsWithReplies_When_AuthoringAndEditing_Then_RoundTripsBothFormatsWithZeroSdkErrors()
    {
        // Arrange
        const string rootCommentId = "{11111111-1111-4111-8111-111111111111}";
        byte[] created = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("Comments Slide")
                .AddComment("Alice Chen", "Verify Q4 baseline.", 1.0, 1.2, "AC", OoxmlTestFixtures.FixedUtc)
                .AddModernComment("Bob Lin", "Let us tighten the headline.", "BL", commentId: rootCommentId, status: "active", createdUtc: OoxmlTestFixtures.FixedUtc)
                .AddModernComment("Carol Wu", "Updated headline copy.", "CW", parentCommentId: rootCommentId, status: "resolved", createdUtc: OoxmlTestFixtures.FixedUtc))
            .ToBytes();

        // Act
        byte[] edited = PresentationTemplateEditor.Open(created)
            .AddComment(1, "Dave Ho", "Editor legacy remark.", 2.0, 2.0, "DH", OoxmlTestFixtures.FixedUtc)
            .AddModernComment(1, "Eve Li", "Editor modern reply.", "EL", parentCommentId: rootCommentId, status: "resolved", createdUtc: OoxmlTestFixtures.FixedUtc)
            .ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(edited);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        IReadOnlyList<PresentationReadComment> comments = dom.Slides[0].Comments;
        Assert.AreEqual(5, comments.Count);
        Assert.AreEqual(2, comments.Count(c => !c.IsModern));
        Assert.AreEqual(3, comments.Count(c => c.IsModern));
        Assert.IsTrue(comments.Any(c => !c.IsModern && c.Author == "Alice Chen" && c.Text.Contains("Q4 baseline", StringComparison.Ordinal)));
        Assert.IsTrue(comments.Any(c => !c.IsModern && c.Author == "Dave Ho" && c.Text.Contains("Editor legacy", StringComparison.Ordinal)));
        Assert.AreEqual(2, comments.Count(c => c.IsModern && string.Equals(c.ParentCommentId, rootCommentId, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// 測試折線與曲線連接線（a:stCxn/a:endCxn、雙向箭頭、虛線）及滑鼠懸停連結、提示文字與 ppaction://hlinkshowjump 動作連結。
    /// </summary>
    [TestMethod]
    public void Given_GluedConnectorsAndHoverShowJumpActions_When_BuildingPresentation_Then_EmitsValidAnchorsAndActionsWithZeroSdkErrors()
    {
        // Arrange
        PresentationBuilder builder = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("Connectors And Actions")
                .AddShape(DrawingShapePreset.Rectangle, 0.8, 1.6, 2.2, 1.0, sh => sh
                    .Fill("#0F6CBD").Text("Next", "#FFFFFF")
                    .ClickAction(SlideShowJumpAction.NextSlide, "Advance Slide")
                    .HoverAction(SlideShowJumpAction.LastSlide, "Jump Last"))
                .AddShape(DrawingShapePreset.Rectangle, 5.2, 3.0, 2.2, 1.0, sh => sh
                    .Fill("#059669").Text("Finish", "#FFFFFF")
                    .ClickAction(SlideShowJumpAction.EndShow, "End Show")
                    .HoverHyperlink("https://example.com/help", "Open Help"))
                .AddRichTextBox(0.8, 4.4, 4.0, 0.8, rt => rt.AddParagraph(p => p
                    .AddRun("Hover Docs", r => r.ClickAction(SlideShowJumpAction.FirstSlide, "First").HoverHyperlink("https://example.com/hover", "Hover Tip"))))
                .AddConnector(3.0, 2.1, 5.2, 3.5, c => c
                    .Preset(SlideConnectorPreset.Bent).Color("#1E3A8A").WidthPt(2.0).DashStyle(DrawingLineDashStyle.Dash)
                    .HeadArrow(DrawingArrowHeadKind.Oval, DrawingArrowSize.Small, DrawingArrowSize.Large)
                    .TailArrow(DrawingArrowHeadKind.Triangle, DrawingArrowSize.Large, DrawingArrowSize.Large)
                    .ConnectStart(3, 1).ConnectEnd(4, 3))
                .AddConnector(3.0, 2.4, 5.2, 3.8, c => c.Preset(SlideConnectorPreset.Curved).Color("#7C3AED").ConnectStart(3, 2).ConnectEnd(4, 0)));

        // Act
        byte[] pptx = builder.ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        PresentationReadSlide slide = dom.Slides[0];
        Assert.AreEqual(2, slide.Connectors.Count);
        Assert.AreEqual("bentConnector3", slide.Connectors[0].PresetGeometry);
        Assert.AreEqual(3u, slide.Connectors[0].StartConnectedShapeId);
        Assert.AreEqual(4u, slide.Connectors[0].EndConnectedShapeId);
        Assert.AreEqual("oval", slide.Connectors[0].HeadArrowType);
        Assert.AreEqual("triangle", slide.Connectors[0].TailArrowType);
        Assert.AreEqual("dash", slide.Connectors[0].DashStyle);
        Assert.AreEqual("curvedConnector3", slide.Connectors[1].PresetGeometry);
        PresentationReadShape nextBtn = slide.Shapes.First(sh => sh.Text == "Next");
        Assert.AreEqual("ppaction://hlinkshowjump?jump=nextslide", nextBtn.ClickAction);
        Assert.AreEqual("ppaction://hlinkshowjump?jump=lastslide", nextBtn.HoverAction);
        Assert.AreEqual("Advance Slide", nextBtn.Tooltip);
    }

    /// <summary>
    /// 測試全部 54 種轉場（21 種 ECMA-376、p159:morph、20 種 Office 2010 p14:* 與 12 種 Office 2013 p15:prstTrans）、方向與 advClick="0" 設定，以及基本 p:timing 進入/強調/離開動畫皆通過 Office2021 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_All21TransitionsMorphAndBasicAnimations_When_BuildingPresentation_Then_AllRoundTripWithZeroSdkErrors()
    {
        // Arrange
        PresentationBuilder builder = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc));
        SlideTransitionKind[] allKinds = Enum.GetValues<SlideTransitionKind>().Where(k => k != SlideTransitionKind.None).ToArray();
        for (int i = 0; i < allKinds.Length; i++)
        {
            SlideTransitionKind kind = allKinds[i];
            SlideTransitionDirection dir = kind switch
            {
                SlideTransitionKind.Blinds or SlideTransitionKind.Checker or SlideTransitionKind.Comb or SlideTransitionKind.RandomBar => SlideTransitionDirection.Vertical,
                SlideTransitionKind.Strips => SlideTransitionDirection.RightUp,
                SlideTransitionKind.Split or SlideTransitionKind.Zoom => SlideTransitionDirection.In,
                _ => SlideTransitionDirection.Left
            };
            builder.AddSlide(s =>
            {
                s.Title($"Transition {kind}")
                 .WithTransition(kind, SlideTransitionSpeed.Fast, advanceAfterMs: 1500, direction: dir, advanceOnClick: false, wheelSpokes: 6);
                if (i == 0)
                {
                    s.AddShape(DrawingShapePreset.RoundedRectangle, 1.0, 2.0, 3.0, 1.0, sh => sh.Fill("#0F6CBD").Text("Animated"))
                     .AddAnimationForLastElement(SlideAnimationEffect.Fade, SlideAnimationTrigger.OnClick, 500, 0)
                     .AddAnimationForLastElement(SlideAnimationEffect.Pulse, SlideAnimationTrigger.AfterPrevious, 400, 100)
                     .AddAnimationForLastElement(SlideAnimationEffect.Spin, SlideAnimationTrigger.WithPrevious, 600, 0)
                     .AddAnimationForLastElement(SlideAnimationEffect.FadeOut, SlideAnimationTrigger.AfterPrevious, 450, 200);
                }
            });
        }

        // Act
        byte[] pptx = builder.ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(54, allKinds.Length);
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(54, dom.Slides.Count);
        Assert.IsTrue(dom.Slides.All(sl => sl.Transition is not null && !sl.Transition.AdvanceOnClick && sl.Transition.AdvanceAfterMs == 1500));
        PresentationReadSlide morphSlide = dom.Slides.First(sl => sl.Transition!.Kind == SlideTransitionKind.Morph);
        Assert.IsTrue(morphSlide.Transition!.IsMorph);
        Assert.AreEqual(4, dom.Slides[0].Animations.Count);
        Assert.AreEqual("Entrance", dom.Slides[0].Animations[0].Category);
        Assert.AreEqual("Emphasis", dom.Slides[0].Animations[1].Category);
        Assert.AreEqual("Exit", dom.Slides[0].Animations[3].Category);
    }

    /// <summary>
    /// 測試音訊與視訊內嵌（a:audioFile/a:videoFile/p14:media）、p:showPr（Kiosk/Loop/SlideRange）、自訂放映、講義母片與標籤皆通過 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_MediaShowPropsCustomShowsHandoutMasterAndTags_When_BuildingPresentation_Then_WritesAllEnterprisePartsWithZeroSdkErrors()
    {
        // Arrange
        byte[] poster = OoxmlTestFixtures.CreateDeterministicPng(24, 16);
        PresentationBuilder builder = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("Media Slide")
                .AddAudio(MinimalWavPayload, "narration.wav", 0.6, 5.2, 0.8, 0.8)
                .AddVideo(MinimalMp4Payload, "demo.mp4", 2.0, 1.8, 4.8, 2.8, poster)
                .AddTag("MEDIA_TAG", "VERIFIED"))
            .AddSlide(s => s.Title("Second Slide"))
            .AddCustomShow("Short Show", 1)
            .WithShowProperties(p => p.ShowType(PresentationShowType.Kiosk).LoopContinuously(true).SlideRange(1, 2).ShowNarration(false).PenColor("#DC2626"))
            .WithHandoutMaster(true, "Confidential Handout", "Page Footer")
            .AddTag("PRES_TAG", "OK");

        // Act
        byte[] pptx = builder.ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(2, dom.Slides[0].MediaItems.Count);
        Assert.IsTrue(dom.Slides[0].MediaItems.Any(m => m.Kind == "audio" && m.MediaPartPath!.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)));
        Assert.IsTrue(dom.Slides[0].MediaItems.Any(m => m.Kind == "video" && m.MediaPartPath!.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)));
        Assert.AreEqual(PresentationShowType.Kiosk, dom.ShowProperties!.ShowType);
        Assert.AreEqual(1, dom.ShowProperties.SlideRangeStart);
        Assert.AreEqual(2, dom.ShowProperties.SlideRangeEnd);
        Assert.AreEqual("DC2626", dom.ShowProperties.PenColorHex);
        Assert.AreEqual("ppt/handoutMasters/handoutMaster1.xml", dom.HandoutMasterPartPath);
        Assert.IsTrue(dom.Slides[0].Tags.Any(t => t.Name == "MEDIA_TAG" && t.Value == "VERIFIED"));
    }

    /// <summary>
    /// 測試 PresentationTemplateEditor.DuplicateSlide 必須深層複製留言、現代留言、標籤、主題覆寫、圖表與備忘稿子部件，確保原始頁與複製頁絕不共用可變子部件。
    /// </summary>
    [TestMethod]
    public void Given_SlideWithExclusiveSubParts_When_DuplicatingSlideInTemplateEditor_Then_DeepClonesAllExclusiveSubPartsIndependently()
    {
        // Arrange
        byte[] source = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSection("Main", 1)
            .AddSlide(s => s
                .Title("Source Slide")
                .AddChart(c => c.Type(ChartType.Bar).Title("KPI").Categories("A", "B").AddSeries("S1", TwoPointValues), 0.8, 1.5, 5.0, 3.0)
                .AddComment("Alice", "Comment 1", 0.5, 0.5, "AL", OoxmlTestFixtures.FixedUtc)
                .AddModernComment("Bob", "Modern 1", "BO", createdUtc: OoxmlTestFixtures.FixedUtc)
                .AddTag("TAG_A", "1")
                .WithSpeakerNotes("Notes 1"))
            .ToBytes();
        TemplatePackage prep = TemplatePackage.Open(source, "ppt/presentation.xml");
        prep.XmlParts["ppt/theme/themeOverride1.xml"] = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(A + "themeOverride", new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName)));
        prep.SetOverrideContentType("ppt/theme/themeOverride1.xml", "application/vnd.openxmlformats-officedocument.themeOverride+xml");
        prep.AddRelationship("ppt/slides/slide1.xml", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/themeOverride", "../theme/themeOverride1.xml");
        byte[] enriched = prep.ToBytes();

        // Act
        byte[] duplicated = PresentationTemplateEditor.Open(enriched).DuplicateSlide(1, 2).ToBytes();
        TemplatePackage resultPkg = TemplatePackage.Open(duplicated, "ppt/presentation.xml");
        PresentationReadDocument dom = MorionDocument.ReadPresentation(duplicated);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(duplicated, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(2, dom.Slides.Count);
        Assert.AreEqual(2, dom.Sections[0].SlideNumbers.Count);
        Assert.AreEqual(2, resultPkg.XmlParts.Keys.Count(k => k.StartsWith("ppt/comments/comment", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)));
        Assert.AreEqual(2, resultPkg.XmlParts.Keys.Count(k => k.StartsWith("ppt/comments/modernComment", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)));
        Assert.AreEqual(2, resultPkg.XmlParts.Keys.Count(k => k.StartsWith("ppt/tags/tag", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)));
        Assert.AreEqual(2, resultPkg.XmlParts.Keys.Count(k => k.StartsWith("ppt/theme/themeOverride", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)));
        Assert.AreEqual(2, resultPkg.XmlParts.Keys.Count(k => k.StartsWith("ppt/charts/chart", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)));
        Assert.AreEqual(2, resultPkg.XmlParts.Keys.Count(k => k.StartsWith("ppt/notesSlides/notesSlide", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// 測試 PresentationTemplateEditor.DeleteSlide 必須垃圾回收孤立的圖表、留言、標籤與媒體部件，並同步清理 p14:sectionLst 與 p:custShowLst 中的懸空參照。
    /// </summary>
    [TestMethod]
    public void Given_SlideWithExclusiveAssetsSectionAndCustomShow_When_DeletingSlide_Then_CollectsOrphansAndPrunesDanglingRefs()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(20, 20);
        byte[] source = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSection("All", 1, 2)
            .AddCustomShow("Demo", 1, 2)
            .AddSlide(s => s.Title("Keep Slide"))
            .AddSlide(s => s
                .Title("Delete Slide")
                .AddImage(png, 1.0, 1.5, 2.0, 2.0)
                .AddChart(c => c.Type(ChartType.Pie).Title("Orphan Chart").Categories("X", "Y").AddSeries("V", TwoPointValues), 4.0, 1.5, 4.0, 3.0)
                .AddComment("Alice", "Orphan Comment", 0.5, 0.5, "AL", OoxmlTestFixtures.FixedUtc)
                .AddTag("ORPHAN", "YES"))
            .ToBytes();

        // Act
        byte[] afterDelete = PresentationTemplateEditor.Open(source).DeleteSlide(2).ToBytes();
        TemplatePackage resultPkg = TemplatePackage.Open(afterDelete, "ppt/presentation.xml");
        PresentationReadDocument dom = MorionDocument.ReadPresentation(afterDelete);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(afterDelete, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(1, dom.Slides.Count);
        CollectionAssert.AreEqual(ExpectedSlideOne, dom.Sections[0].SlideNumbers.ToArray());
        CollectionAssert.AreEqual(ExpectedSlideOne, dom.CustomShows[0].SlideNumbers.ToArray());
        Assert.IsFalse(resultPkg.XmlParts.Keys.Any(k => k.StartsWith("ppt/charts/chart", StringComparison.OrdinalIgnoreCase)));
        Assert.IsFalse(resultPkg.XmlParts.Keys.Any(k => k.StartsWith("ppt/comments/comment", StringComparison.OrdinalIgnoreCase)));
        Assert.IsFalse(resultPkg.XmlParts.Keys.Any(k => k.StartsWith("ppt/tags/tag", StringComparison.OrdinalIgnoreCase)));
        Assert.IsFalse(resultPkg.BinaryParts.Keys.Any(k => k.StartsWith("ppt/media/", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// 測試 PresentationTemplateEditor.ReorderSlides 與章節重新命名操作後，p14:sectionLst 的投影片順序與名稱應同步更新且通過 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_SectionedDeck_When_ReorderingSlidesAndRenamingSection_Then_SyncsSectionOrderingWithZeroSdkErrors()
    {
        // Arrange
        byte[] source = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSection("SecA", 1, 2)
            .AddSection("SecB", 3)
            .AddSlide(s => s.Title("Slide 1"))
            .AddSlide(s => s.Title("Slide 2"))
            .AddSlide(s => s.Title("Slide 3"))
            .ToBytes();

        // Act
        byte[] reordered = PresentationTemplateEditor.Open(source)
            .ReorderSlides(3, 2, 1)
            .RenameSection("SecB", "Opening")
            .ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(reordered);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(reordered, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("Opening", dom.Sections[0].Name);
        CollectionAssert.AreEqual(ExpectedSlideOne, dom.Sections[0].SlideNumbers.ToArray());
        Assert.AreEqual("SecA", dom.Sections[1].Name);
        CollectionAssert.AreEqual(ExpectedSlidesTwoAndThree, dom.Sections[1].SlideNumbers.ToArray());
    }

    /// <summary>
    /// 測試開啟 .potx 範本並編輯後，ToBytes() 應保留原始 template.main+xml ContentType，而 Save("*.pptx") 應輸出標準 presentation.main+xml。
    /// </summary>
    [TestMethod]
    public void Given_PotxTemplate_When_CallingToBytesAndSavePptx_Then_ToBytesPreservesPotxContentTypeAndSaveWritesPptx()
    {
        // Arrange
        byte[] potxBytes = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s.Title("Template Slide"))
            .ToTemplateBytes();
        string tempPptx = Path.Combine(Path.GetTempPath(), $"MorionPotxSave_{Guid.NewGuid():N}.pptx");

        // Act
        PresentationTemplateEditor editor = PresentationTemplateEditor.Open(potxBytes).AddSlideTag(1, "K", "V");
        byte[] roundTrippedPotx = editor.ToBytes();
        editor.Save(tempPptx);
        byte[] savedPptx = File.ReadAllBytes(tempPptx);
        File.Delete(tempPptx);

        // Assert
        string? potxCt = TemplatePackage.Open(roundTrippedPotx, "ppt/presentation.xml").GetOverrideContentType("ppt/presentation.xml");
        string? pptxCt = TemplatePackage.Open(savedPptx, "ppt/presentation.xml").GetOverrideContentType("ppt/presentation.xml");
        Assert.AreEqual(OoxmlThemeApplier.PotxMainContentType, potxCt);
        Assert.AreEqual(OoxmlThemeApplier.PptxMainContentType, pptxCt);
    }

    /// <summary>
    /// 測試透過 PresentationTemplateEditor.AddSlide 插入含 LinkToSlide 的投影片時，應保留 RelSlide 跳頁關聯而非靜默丟棄，且通過 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_BuilderSlideWithLinkToSlide_When_AddingViaTemplateEditor_Then_PreservesSlideJumpRelationship()
    {
        // Arrange
        byte[] baseDeck = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s.Title("Cover Slide"))
            .ToBytes();

        // Act
        byte[] updated = PresentationTemplateEditor.Open(baseDeck)
            .AddSlide(s => s
                .Title("Navigation Slide")
                .AddShape(ShapeKind.Rectangle, 1.0, 2.0, 3.0, 0.8, sh => sh.Fill("#0F6CBD").Text("Back Home", "#FFFFFF").LinkToSlide(1)))
            .ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(updated);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(updated, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        PresentationReadShape navBtn = dom.Slides[1].Shapes.First(sh => sh.Text == "Back Home");
        Assert.AreEqual("ppaction://hlinksldjump", navBtn.ClickAction);
        Assert.AreEqual("ppt/slides/slide1.xml", navBtn.ClickHyperlinkTarget);
    }

    /// <summary>
    /// 測試自訂尺寸且包含音訊、留言、標籤與自訂母片背景的投影片經 .sldx 匯出與 ConvertSldxToPptx 還原後，應保留原始尺寸、母片版面與所有非巨集子部件。
    /// </summary>
    [TestMethod]
    public void Given_CustomSizedSlideWithAudioCommentsTagsAndCustomMaster_When_RoundTrippingSldx_Then_PreservesSizeMasterAndAllAssets()
    {
        // Arrange
        byte[] deck = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithSlideSizeInches(10.0, 6.0)
            .AddSlide(s => s
                .Title("Rich SLDX Slide")
                .AddAudio(MinimalWavPayload, "voice.wav", 0.5, 4.5, 0.8, 0.8)
                .AddComment("Alice", "SLDX Legacy Note", 1.0, 1.0, "AL", OoxmlTestFixtures.FixedUtc)
                .AddModernComment("Bob", "SLDX Modern Note", "BO", createdUtc: OoxmlTestFixtures.FixedUtc)
                .AddTag("SLDX_TAG", "KEEP"))
            .ToBytes();
        TemplatePackage customPkg = TemplatePackage.Open(deck, "ppt/presentation.xml");
        XElement masterCSld = customPkg.GetRequiredXml("ppt/slideMasters/slideMaster1.xml").Root!.Element(P + "cSld")!;
        masterCSld.Element(P + "bg")?.Remove();
        masterCSld.AddFirst(new XElement(P + "bg",
            new XElement(P + "bgPr",
                new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", "1F2937"))),
                new XElement(A + "effectLst"))));
        byte[] customDeck = customPkg.ToBytes();

        // Act
        byte[] sldx = SingleSlidePackageCodec.ExportSlide(customDeck, 1);
        byte[] restoredPptx = SingleSlidePackageCodec.ConvertSldxToPptx(sldx);
        PresentationReadDocument dom = MorionDocument.ReadPresentation(restoredPptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(restoredPptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(10.0, dom.SlideWidthInches, 0.01);
        Assert.AreEqual(6.0, dom.SlideHeightInches, 0.01);
        Assert.AreEqual("1F2937", dom.Masters[0].BackgroundColorHex);
        Assert.AreEqual(1, dom.Slides[0].MediaItems.Count);
        Assert.AreEqual(2, dom.Slides[0].Comments.Count);
        Assert.IsTrue(dom.Slides[0].Comments.Any(c => !c.IsModern && c.Author == "Alice"));
        Assert.IsTrue(dom.Slides[0].Comments.Any(c => c.IsModern && c.Author == "Bob"));
        Assert.IsTrue(dom.Slides[0].Tags.Any(t => t.Name == "SLDX_TAG" && t.Value == "KEEP"));
    }

    /// <summary>
    /// 測試 PresentationMerger 合併兩份具備獨立留言作者、章節與不同母片佈景主題的簡報（keepSourceFormatting=true）時，應合併作者並重映 authorId、合併章節且保留雙母片與零 SDK 錯誤。
    /// </summary>
    [TestMethod]
    public void Given_TwoDecksWithDistinctAuthorsSectionsAndThemes_When_MergingWithKeepSourceFormatting_Then_RemapsAuthorsMergesSectionsAndPreservesMasters()
    {
        // Arrange
        byte[] deckA = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithTheme(t => t.PrimaryColor("#0F6CBD"))
            .AddSection("DeckA Intro", 1)
            .AddSlide(s => s
                .Title("Deck A Slide 1")
                .AddComment("Alice", "Deck A remark", 0.5, 0.5, "AL", OoxmlTestFixtures.FixedUtc)
                .AddModernComment("Alice", "Deck A modern", "AL", createdUtc: OoxmlTestFixtures.FixedUtc))
            .ToBytes();
        byte[] deckB = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithTheme(t => t.PrimaryColor("#B91C1C"))
            .AddSection("DeckB Summary", 1)
            .AddSlide(s => s
                .Title("Deck B Slide 1")
                .AddComment("Bob", "Deck B remark", 0.5, 0.5, "BO", OoxmlTestFixtures.FixedUtc)
                .AddModernComment("Bob", "Deck B modern", "BO", createdUtc: OoxmlTestFixtures.FixedUtc))
            .ToBytes();

        // Act
        byte[] merged = PresentationMerger.Merge([deckA, deckB], new PresentationMergeOptions(), keepSourceFormatting: true);
        PresentationReadDocument dom = MorionDocument.ReadPresentation(merged);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(merged, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(2, dom.Slides.Count);
        Assert.AreEqual(2, dom.Masters.Count);
        Assert.AreNotEqual(dom.Slides[0].MasterPartPath, dom.Slides[1].MasterPartPath);
        Assert.AreEqual(2, dom.Sections.Count);
        Assert.AreEqual("DeckA Intro", dom.Sections[0].Name);
        CollectionAssert.AreEqual(ExpectedSlideOne, dom.Sections[0].SlideNumbers.ToArray());
        Assert.AreEqual("DeckB Summary", dom.Sections[1].Name);
        CollectionAssert.AreEqual(ExpectedSlideTwo, dom.Sections[1].SlideNumbers.ToArray());
        Assert.IsTrue(dom.Slides[0].Comments.Any(c => !c.IsModern && c.Author == "Alice"));
        Assert.IsTrue(dom.Slides[1].Comments.Any(c => !c.IsModern && c.Author == "Bob"));
        Assert.IsTrue(dom.Slides[1].Comments.Any(c => c.IsModern && c.Author == "Bob"));
    }
}
