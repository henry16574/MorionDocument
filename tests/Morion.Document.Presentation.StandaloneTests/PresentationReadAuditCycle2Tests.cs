using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Export;
using Morion.Document.Presentation;

namespace Morion.Document.Presentation.StandaloneTests;

/// <summary>
/// 驗證 Cycle 2B Read / Inspect / Audit / Placeholder / Transitions / Export 面向所修復之 13 項隱藏缺陷與回歸防禦。
/// </summary>
[TestClass]
public sealed class PresentationReadAuditCycle2Tests
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly XNamespace Cx = "http://schemas.microsoft.com/office/drawing/2014/chartex";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    private static readonly double[] TwoPointSeries = [10.0, 20.0];

    // Minimal valid 1x1 transparent PNG bytes.
    private static readonly byte[] MinimalPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    /// <summary>
    /// 驗證有效簡報串流透過 PresentationReader.Read(Stream) 可正確解析為 DOM（P7 正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_ValidPresentationStream_When_ReadFromStream_Then_ReturnsExpectedSlideDom()
    {
        // Arrange
        byte[] pptx = MorionPresentation.Create()
            .AddSlide(s => s.Title("Stream Read Title"))
            .ToBytes();
        using var stream = new MemoryStream(pptx, writable: false);

        // Act
        PresentationReadDocument dom = PresentationReader.Read(stream);

        // Assert
        Assert.AreEqual(1, dom.Slides.Count);
        StringAssert.Contains(dom.Slides[0].PlainText, "Stream Read Title");
    }

    /// <summary>
    /// 驗證超過 256 MiB 上限之串流傳入 PresentationReader.Read(Stream) 時，必須觸發上限檢查並拋出 InvalidDataException（P7 反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_OversizedStreamExceeding256MiB_When_ReadFromStream_Then_ThrowsInvalidDataExceptionForLimit()
    {
        // Arrange
        using var oversized = new OversizedZeroStream(OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes + 65536L);

        // Act
        Action act = () => PresentationReader.Read(oversized);

        // Assert
        InvalidDataException ex = Assert.ThrowsException<InvalidDataException>(act);
        StringAssert.Contains(ex.Message, "exceeds maximum");
    }

    /// <summary>
    /// 驗證含投影片轉場與連接線之簡報轉換為 C# 程式碼時，自動匯入 Morion.Document.Presentation 命名空間避免 CS0103（P8）。
    /// </summary>
    [TestMethod]
    public void Given_SlideWithTransitionAndConnector_When_ConvertedToCSharp_Then_IncludesPresentationNamespaceUsing()
    {
        // Arrange
        byte[] pptx = MorionPresentation.Create()
            .AddSlide(s => s
                .WithTransition(SlideTransitionKind.Fade)
                .AddConnector(1.0, 1.0, 4.0, 1.0))
            .ToBytes();

        // Act
        DocumentCSharpExportResult exported = MorionPresentation.ConvertToCSharp(pptx);

        // Assert
        StringAssert.Contains(exported.Code, "using Morion.Document.Presentation;");
        StringAssert.Contains(exported.Code, "SlideTransitionKind.Fade");
        StringAssert.Contains(exported.Code, "SlideConnectorPreset.Straight");
    }

    /// <summary>
    /// 驗證深色版面 p:clrMapOvr/a:overrideClrMapping 疊加於淺色母片上時，投影片背景與文字正確解析為反轉後之色碼（P9）。
    /// </summary>
    [TestMethod]
    public void Given_DarkLayoutClrMapOverrideOnLightMaster_When_ReadAndConvertedToHtml_Then_ResolvesLayoutOverriddenBg1AndTx1()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s
                .WithLayout(2)
                .AddTextBox("Inverted Text", 1.0, 1.0, 5.0, 1.0, tb => tb.Color("111111")))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/theme/theme1.xml", doc =>
        {
            XElement clrScheme = doc.Descendants(A + "clrScheme").First();
            clrScheme.Element(A + "lt1")!.ReplaceNodes(new XElement(A + "srgbClr", new XAttribute("val", "FFFFFF")));
            clrScheme.Element(A + "dk1")!.ReplaceNodes(new XElement(A + "srgbClr", new XAttribute("val", "111111")));
        });
        patched = PatchZipXmlEntry(patched, "ppt/slideLayouts/slideLayout2.xml", doc =>
        {
            XElement clrMapOvr = doc.Root!.Element(P + "clrMapOvr")!;
            clrMapOvr.ReplaceNodes(new XElement(A + "overrideClrMapping",
                new XAttribute("bg1", "dk1"),
                new XAttribute("tx1", "lt1"),
                new XAttribute("bg2", "dk2"),
                new XAttribute("tx2", "lt2"),
                new XAttribute("accent1", "accent1"),
                new XAttribute("accent2", "accent2"),
                new XAttribute("accent3", "accent3"),
                new XAttribute("accent4", "accent4"),
                new XAttribute("accent5", "accent5"),
                new XAttribute("accent6", "accent6"),
                new XAttribute("hlink", "hlink"),
                new XAttribute("folHlink", "folHlink")));
        });
        patched = PatchZipXmlEntry(patched, "ppt/slides/slide1.xml", doc =>
        {
            XElement cSld = doc.Root!.Element(P + "cSld")!;
            cSld.Element(P + "bg")?.Remove();
            cSld.AddFirst(new XElement(P + "bg",
                new XElement(P + "bgRef",
                    new XAttribute("idx", "1001"),
                    new XElement(A + "schemeClr", new XAttribute("val", "bg1")))));
            doc.Root.Element(P + "clrMapOvr")?.Remove();
            cSld.AddAfterSelf(new XElement(P + "clrMapOvr", new XElement(A + "masterClrMapping")));
            XElement runFill = doc.Descendants(A + "rPr").First().Element(A + "solidFill")!;
            runFill.ReplaceNodes(new XElement(A + "schemeClr", new XAttribute("val", "tx1")));
        });

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(patched);
        string html = MorionPresentation.ConvertToHtml(patched);

        // Assert
        Assert.AreEqual("111111", dom.Slides[0].Background.ColorHex);
        Assert.AreEqual("FFFFFF", dom.Slides[0].Shapes[0].Paragraphs[0].Runs[0].ColorHex);
        StringAssert.Contains(html, "background-color:#111111;");
        StringAssert.Contains(html, "color:#FFFFFF;");
    }

    /// <summary>
    /// 驗證版面層級 themeOverride 先套用、投影片層級 themeOverride 後覆寫之正確繼承順序（P9）。
    /// </summary>
    [TestMethod]
    public void Given_LayoutThemeOverrideAndSlideThemeOverride_When_Read_Then_AppliesLayoutOverrideBeforeSlideOverride()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s
                .WithLayout(2)
                .WithThemeOverride(o => o.PrimaryColor("E11D48"))
                .AddShape(ShapeKind.Rectangle, 1.0, 1.0, 2.0, 1.0, sh => sh.Fill("0F6CBD"))
                .AddShape(ShapeKind.Rectangle, 4.0, 1.0, 2.0, 1.0, sh => sh.Fill("107C10")))
            .ToBytes();
        var layoutOverrideDoc = new XDocument(
            new XElement(A + "themeOverride",
                new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
                new XElement(A + "clrScheme",
                    new XAttribute("name", "LayoutOverride"),
                    new XElement(A + "accent1", new XElement(A + "srgbClr", new XAttribute("val", "123456"))),
                    new XElement(A + "accent2", new XElement(A + "srgbClr", new XAttribute("val", "654321"))))));
        byte[] patched = AddOrReplaceZipXmlEntry(baseDeck, "ppt/theme/themeOverrideLayout.xml", layoutOverrideDoc);
        patched = PatchZipXmlEntry(patched, "ppt/slideLayouts/_rels/slideLayout2.xml.rels", doc =>
        {
            doc.Root!.Add(new XElement(RelNs + "Relationship",
                new XAttribute("Id", "rId99"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/themeOverride"),
                new XAttribute("Target", "../theme/themeOverrideLayout.xml")));
        });
        patched = PatchZipXmlEntry(patched, "ppt/theme/themeOverride1.xml", doc =>
        {
            XElement clrScheme = doc.Descendants(A + "clrScheme").First();
            clrScheme.Element(A + "accent2")?.Remove();
            clrScheme.Element(A + "accent1")!.ReplaceNodes(new XElement(A + "srgbClr", new XAttribute("val", "E11D48")));
        });
        patched = PatchZipXmlEntry(patched, "ppt/slides/slide1.xml", doc =>
        {
            List<XElement> shapes = doc.Descendants(P + "sp").ToList();
            shapes[0].Descendants(A + "solidFill").First().ReplaceNodes(new XElement(A + "schemeClr", new XAttribute("val", "accent1")));
            shapes[1].Descendants(A + "solidFill").First().ReplaceNodes(new XElement(A + "schemeClr", new XAttribute("val", "accent2")));
        });

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(patched);

        // Assert
        Assert.AreEqual("E11D48", dom.Slides[0].Shapes[0].FillColorHex);
        Assert.AreEqual("654321", dom.Slides[0].Shapes[1].FillColorHex);
    }

    /// <summary>
    /// 驗證僅含 idx 而省略 type 之投影片預留位置不得捏造為 body 誤配版面 body idx=1，須精準繼承母片 idx=11 座標（P10）。
    /// </summary>
    [TestMethod]
    public void Given_SlidePlaceholderWithIdxOnlyOmittedType_When_ReadAndInspected_Then_InheritsMasterExactIdxWithoutFabricatingBody()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.WithLayout(3))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/slideMasters/slideMaster1.xml", doc =>
        {
            XElement spTree = doc.Descendants(P + "spTree").First();
            spTree.Add(CreatePlaceholderShape(50, "Master Body", "body", "1", 0.7, 1.4, 11.9, 5.4));
            spTree.Add(CreatePlaceholderShape(51, "Master Footer", "ftr", "11", 3.5, 6.95, 7.0, 0.36));
        });
        patched = PatchZipXmlEntry(patched, "ppt/slides/slide1.xml", doc =>
        {
            XElement spTree = doc.Descendants(P + "spTree").First();
            spTree.Add(CreateSlidePlaceholderWithoutXfrm(60, "Footer 11", phType: null, phIdx: "11", text: "Footer Note"));
        });

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(patched);
        PresentationSlidesInspectionReport report = MorionPresentation.InspectSlides(patched);

        // Assert
        PresentationReadShape footer = dom.Slides[0].Shapes.First(sh => sh.PlaceholderIndex == "11");
        Assert.AreEqual(3.5, footer.XInches, 0.01);
        Assert.AreEqual(6.95, footer.YInches, 0.01);
        Assert.AreEqual(7.0, footer.WInches, 0.01);
        Assert.AreEqual(0.36, footer.HInches, 0.01);
        SlideElementBoundsInfo inspected = report.Slides[0].ShapeBounds.First(e => e.Name == "Footer 11");
        Assert.AreEqual(3.5, inspected.XInches, 0.01);
        Assert.AreEqual(6.95, inspected.YInches, 0.01);
    }

    /// <summary>
    /// 驗證投影片預留位置 type=body idx=2 於版面僅有 idx=1 時，不得誤配衝突 idx=1，應匹配母片之 exact idx=2（P10）。
    /// </summary>
    [TestMethod]
    public void Given_SlidePlaceholderWithBodyIdx2OnLayoutWithOnlyIdx1_When_Read_Then_MatchesMasterIdx2InsteadOfConflictingLayoutIdx1()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.WithLayout(3))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/slideMasters/slideMaster1.xml", doc =>
        {
            XElement spTree = doc.Descendants(P + "spTree").First();
            spTree.Add(CreatePlaceholderShape(52, "Master Body 2", "body", "2", 7.0, 2.0, 5.0, 3.0));
        });
        patched = PatchZipXmlEntry(patched, "ppt/slides/slide1.xml", doc =>
        {
            XElement spTree = doc.Descendants(P + "spTree").First();
            spTree.Add(CreateSlidePlaceholderWithoutXfrm(61, "Body 2", phType: "body", phIdx: "2", text: "Column Two"));
        });

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(patched);

        // Assert
        PresentationReadShape body2 = dom.Slides[0].Shapes.First(sh => sh.Name == "Body 2");
        Assert.AreEqual(7.0, body2.XInches, 0.01);
        Assert.AreEqual(2.0, body2.YInches, 0.01);
        Assert.AreEqual(5.0, body2.WInches, 0.01);
        Assert.AreEqual(3.0, body2.HInches, 0.01);
    }

    /// <summary>
    /// 驗證版面稽核器面對零尺寸 xfrm 與僅設 idx=1 之預留位置時，優先繼承版面座標（不被母片覆蓋）並檢出繼承之過小字體與低對比問題（P11）。
    /// </summary>
    [TestMethod]
    public void Given_SlidePlaceholderIdx1WithZeroSizeXfrmAndInherited8PtLowContrastText_When_Audited_Then_UsesLayoutBoundsAndDetectsFontAndContrastIssues()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.WithLayout(2))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/slideMasters/slideMaster1.xml", doc =>
        {
            XElement spTree = doc.Descendants(P + "spTree").First();
            spTree.Add(CreatePlaceholderShape(50, "Master Body 1", "body", "1", 0.7, 1.4, 11.9, 5.4));
            XElement bodyStyle = doc.Descendants(P + "bodyStyle").First();
            XElement defRPr = bodyStyle.Element(A + "lvl1pPr")!.Element(A + "defRPr")!;
            defRPr.SetAttributeValue("sz", "800");
            defRPr.Element(A + "solidFill")!.ReplaceNodes(new XElement(A + "srgbClr", new XAttribute("val", "EEEEEE")));
        });
        patched = PatchZipXmlEntry(patched, "ppt/slideLayouts/slideLayout2.xml", doc =>
        {
            XElement subTitle = doc.Descendants(P + "sp")
                .First(sp => string.Equals((string?)sp.Descendants(P + "ph").FirstOrDefault()?.Attribute("idx"), "1", StringComparison.Ordinal));
            XElement xfrm = subTitle.Descendants(A + "xfrm").First();
            xfrm.Element(A + "off")!.SetAttributeValue("x", ((long)Math.Round(12.5 * OoxmlUnits.EmusPerInch)).ToString(CultureInfo.InvariantCulture));
            xfrm.Element(A + "ext")!.SetAttributeValue("cx", ((long)Math.Round(3.0 * OoxmlUnits.EmusPerInch)).ToString(CultureInfo.InvariantCulture));
        });
        patched = PatchZipXmlEntry(patched, "ppt/slides/slide1.xml", doc =>
        {
            XElement spTree = doc.Descendants(P + "spTree").First();
            XElement phShape = CreateSlidePlaceholderWithoutXfrm(62, "Sub Placeholder", phType: null, phIdx: "1", text: "Tiny low contrast");
            phShape.Element(P + "spPr")!.Add(new XElement(A + "xfrm",
                new XElement(A + "off", new XAttribute("x", "0"), new XAttribute("y", "0")),
                new XElement(A + "ext", new XAttribute("cx", "0"), new XAttribute("cy", "0"))));
            spTree.Add(phShape);
        });

        // Act
        PresentationLayoutAuditReport report = MorionPresentation.AuditLayout(patched);

        // Assert
        Assert.IsTrue(report.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeOutOfBounds && i.ElementName == "Sub Placeholder"));
        Assert.IsTrue(report.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeFontTooSmall && i.ElementName == "Sub Placeholder"));
        Assert.IsTrue(report.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeLowContrast && i.ElementName == "Sub Placeholder"));
    }

    /// <summary>
    /// 驗證版面稽核器對 ctrTitle 執行標準化配對母片 title 座標，不再遺漏 ctrTitle 越界檢核（P11）。
    /// </summary>
    [TestMethod]
    public void Given_SlideCtrTitleInheritingOutOfBoundsMasterTitle_When_Audited_Then_DetectsOutOfBoundsOnCtrTitle()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.WithLayout(1))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/slideMasters/slideMaster1.xml", doc =>
        {
            XElement spTree = doc.Descendants(P + "spTree").First();
            spTree.Add(CreatePlaceholderShape(55, "Master Title", "title", null, 12.0, 0.5, 4.0, 1.0));
        });
        patched = PatchZipXmlEntry(patched, "ppt/slides/slide1.xml", doc =>
        {
            XElement spTree = doc.Descendants(P + "spTree").First();
            spTree.Add(CreateSlidePlaceholderWithoutXfrm(63, "Center Title", phType: "ctrTitle", phIdx: null, text: "Overflow Heading"));
        });

        // Act
        PresentationLayoutAuditReport report = MorionPresentation.AuditLayout(patched);

        // Assert
        Assert.IsTrue(report.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeOutOfBounds && i.ElementName == "Center Title"));
    }

    /// <summary>
    /// 驗證漸層角度為 NaN 時 HTML 背景不輸出 NaNdeg，且 viewProps 縮放比溢位時不轉型為負數 int.MinValue（P16）。
    /// </summary>
    [TestMethod]
    public void Given_NonFiniteGradientAngleAndOverflowViewZoom_When_ConvertedToHtmlAndRead_Then_GuardsNaNAndIntOverflow()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .WithViewProperties(v => v.SlideView(zoomPercent: 100))
            .AddSlide(s => s.BackgroundGradient("0F6CBD", "115EA3", 45.0).Title("Gradient Slide"))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/slides/slide1.xml", doc =>
        {
            XElement lin = doc.Descendants(A + "lin").First();
            lin.SetAttributeValue("ang", "NaN");
        });
        patched = PatchZipXmlEntry(patched, "ppt/viewProps.xml", doc =>
        {
            XElement sx = doc.Descendants(A + "sx").First();
            sx.SetAttributeValue("n", "1e20");
            sx.SetAttributeValue("d", "1");
        });

        // Act
        string html = MorionPresentation.ConvertToHtml(patched);
        PresentationReadDocument dom = MorionPresentation.Read(patched);

        // Assert
        Assert.IsFalse(html.Contains("NaNdeg", StringComparison.Ordinal));
        StringAssert.Contains(html, "linear-gradient(135deg,");
        Assert.IsNull(dom.ViewProperties?.SlideZoomPercent);
    }

    /// <summary>
    /// 驗證 mc:AlternateContent 首個 Choice 不支援、第二個 Choice 為合法 p:sp 時，全管線依序選取第二個 Choice（P17）。
    /// </summary>
    [TestMethod]
    public void Given_AlternateContentWithUnsupportedFirstChoiceAndSupportedSecondChoice_When_Processed_Then_SelectsSecondChoice()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.AddTextBox("Second Choice Wins", 1.0, 1.0, 4.0, 1.0))
            .ToBytes();
        XNamespace futureNs = "http://schemas.example.com/future/2099";
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/slides/slide1.xml", doc =>
        {
            XElement sp = doc.Descendants(P + "sp").First();
            XElement spTree = sp.Parent!;
            sp.Remove();
            spTree.Add(new XElement(Mc + "AlternateContent",
                new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
                new XElement(Mc + "Choice",
                    new XAttribute(XNamespace.Xmlns + "fut", futureNs.NamespaceName),
                    new XAttribute("Requires", "fut"),
                    new XElement(futureNs + "sp", new XAttribute("id", "999"))),
                new XElement(Mc + "Choice",
                    new XAttribute("Requires", "p14"),
                    sp),
                new XElement(Mc + "Fallback")));
        });

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(patched);
        PresentationSlidesInspectionReport inspect = MorionPresentation.InspectSlides(patched);
        string html = MorionPresentation.ConvertToHtml(patched);
        DocumentCSharpExportResult cs = MorionPresentation.ConvertToCSharp(patched);

        // Assert
        Assert.IsTrue(dom.Slides[0].Shapes.Any(sh => sh.Text.Contains("Second Choice Wins", StringComparison.Ordinal)));
        Assert.IsTrue(inspect.Slides[0].TextLines.Any(l => l.Contains("Second Choice Wins", StringComparison.Ordinal)));
        StringAssert.Contains(html, "Second Choice Wins");
        StringAssert.Contains(cs.Code, "Second Choice Wins");
    }

    /// <summary>
    /// 驗證 mc:Choice 包含 C# 匯出器不支援之 cx:chart graphicFrame 時，正確回退至 mc:Fallback 中之圖片（P17）。
    /// </summary>
    [TestMethod]
    public void Given_AlternateContentWithChartExChoiceAndPictureFallback_When_ConvertedToCSharp_Then_FallsBackToPicture()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.AddImage(MinimalPngBytes, 1.0, 1.0, 3.0, 2.0))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/slides/slide1.xml", doc =>
        {
            XElement pic = doc.Descendants(P + "pic").First();
            XElement spTree = pic.Parent!;
            pic.Remove();
            XElement cxFrame = new XElement(P + "graphicFrame",
                new XElement(P + "nvGraphicFramePr",
                    new XElement(P + "cNvPr", new XAttribute("id", "90"), new XAttribute("name", "ChartEx 1")),
                    new XElement(P + "cNvGraphicFramePr"),
                    new XElement(P + "nvPr")),
                new XElement(P + "xfrm",
                    new XElement(A + "off", new XAttribute("x", "914400"), new XAttribute("y", "914400")),
                    new XElement(A + "ext", new XAttribute("cx", "2743200"), new XAttribute("cy", "1828800"))),
                new XElement(A + "graphic",
                    new XElement(A + "graphicData",
                        new XAttribute("uri", Cx.NamespaceName),
                        new XElement(Cx + "chart", new XAttribute(R + "id", "rId99")))));
            spTree.Add(new XElement(Mc + "AlternateContent",
                new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
                new XElement(Mc + "Choice",
                    new XAttribute(XNamespace.Xmlns + "cx", Cx.NamespaceName),
                    new XAttribute("Requires", "cx"),
                    cxFrame),
                new XElement(Mc + "Fallback", pic)));
        });

        // Act
        DocumentCSharpExportResult cs = MorionPresentation.ConvertToCSharp(patched);

        // Assert
        StringAssert.Contains(cs.Code, ".AddImage(");
    }

    /// <summary>
    /// 驗證 AddEquation 產生之 mc:AlternateContent 數學方程式在 ReadParagraphs 解包後可透過形狀 Text 與投影片 PlainText 讀出（P17）。
    /// </summary>
    [TestMethod]
    public void Given_SlideWithEquationShape_When_Read_Then_PopulatesShapeTextAndSlidePlainText()
    {
        // Arrange
        byte[] pptx = MorionPresentation.Create()
            .AddSlide(s => s.AddEquation("x^2 + y^2 = z^2", 1.0, 1.0, 4.0, 1.0))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(pptx);

        // Assert
        Assert.IsTrue(dom.Slides[0].Shapes.Count >= 1);
        Assert.IsFalse(string.IsNullOrWhiteSpace(dom.Slides[0].Shapes[0].Text));
        Assert.IsFalse(string.IsNullOrWhiteSpace(dom.Slides[0].PlainText));
        StringAssert.Contains(dom.Slides[0].PlainText, "x");
    }

    /// <summary>
    /// 驗證轉場位於第二個 AlternateContent 或第二個 Choice 仍可讀取，且完整讀回 ThroughBlack 與 Split Orientation（P18）。
    /// </summary>
    [TestMethod]
    public void Given_PrecedingAlternateContentAndFadeThroughBlackAndSplitOrientDir_When_Read_Then_ReadsTransitionThroughBlackAndOrientation()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.WithTransition(SlideTransitionKind.Fade, o => o.DurationMs(1200).ThroughBlack(true)))
            .AddSlide(s => s.WithTransition(SlideTransitionKind.Split, o => o.Direction(SlideTransitionDirection.Out)))
            .ToBytes();
        XNamespace otherNs = "http://schemas.example.com/other/2026";
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/slides/slide1.xml", doc =>
        {
            XElement transAlt = doc.Root!.Element(Mc + "AlternateContent")!;
            XElement firstChoice = transAlt.Element(Mc + "Choice")!;
            firstChoice.AddBeforeSelf(new XElement(Mc + "Choice",
                new XAttribute(XNamespace.Xmlns + "oth", otherNs.NamespaceName),
                new XAttribute("Requires", "oth"),
                new XElement(otherNs + "meta")));
            transAlt.AddBeforeSelf(new XElement(Mc + "AlternateContent",
                new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
                new XElement(Mc + "Choice",
                    new XAttribute(XNamespace.Xmlns + "oth", otherNs.NamespaceName),
                    new XAttribute("Requires", "oth"),
                    new XElement(otherNs + "unrelated"))));
        });
        patched = PatchZipXmlEntry(patched, "ppt/slides/slide2.xml", doc =>
        {
            XElement split = doc.Descendants(P + "split").First();
            split.SetAttributeValue("orient", "vert");
            split.SetAttributeValue("dir", "out");
        });

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(patched);

        // Assert
        PresentationReadTransition? tr1 = dom.Slides[0].Transition;
        Assert.IsNotNull(tr1);
        Assert.AreEqual(SlideTransitionKind.Fade, tr1.Kind);
        Assert.AreEqual(true, tr1.ThroughBlack);
        Assert.AreEqual(1200, tr1.DurationMs);

        PresentationReadTransition? tr2 = dom.Slides[1].Transition;
        Assert.IsNotNull(tr2);
        Assert.AreEqual(SlideTransitionKind.Split, tr2.Kind);
        Assert.AreEqual("out", tr2.Direction);
        Assert.AreEqual("vert", tr2.Orientation);
    }

    /// <summary>
    /// 驗證雙母片簡報中第二母片以自身 clrMap 解析背景色，且存在 themeOverride 時 ShowProperties 正確解析主佈景主題色（P20）。
    /// </summary>
    [TestMethod]
    public void Given_TwoMasterDeckWithDistinctClrMapsAndThemeOverride_When_Read_Then_ResolvesSecondMasterAndPrimaryThemeCorrectly()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .WithShowProperties(p => p.PenColor("FF00AA"))
            .AddSlide(s => s.WithThemeOverride(o => o.PrimaryColor("ABCDEF")).Title("Multi-Master"))
            .ToBytes();
        XDocument themeDoc = ReadZipXmlEntry(baseDeck, "ppt/theme/theme1.xml");
        XElement clrScheme = themeDoc.Descendants(A + "clrScheme").First();
        clrScheme.Element(A + "lt1")!.ReplaceNodes(new XElement(A + "srgbClr", new XAttribute("val", "FFFFFF")));
        clrScheme.Element(A + "dk1")!.ReplaceNodes(new XElement(A + "srgbClr", new XAttribute("val", "111111")));
        clrScheme.Element(A + "accent1")!.ReplaceNodes(new XElement(A + "srgbClr", new XAttribute("val", "224488")));
        byte[] patched = ReplaceTheme1WithTheme2(baseDeck, themeDoc);
        XDocument master1 = ReadZipXmlEntry(patched, "ppt/slideMasters/slideMaster1.xml");
        var master2 = new XDocument(master1);
        master2.Descendants(P + "clrMap").First().SetAttributeValue("bg1", "dk1");
        patched = AddOrReplaceZipXmlEntry(patched, "ppt/slideMasters/slideMaster2.xml", master2);
        var master2Rels = new XDocument(new XElement(RelNs + "Relationships",
            new XElement(RelNs + "Relationship",
                new XAttribute("Id", "rId1"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme"),
                new XAttribute("Target", "../theme/theme2.xml"))));
        patched = AddOrReplaceZipXmlEntry(patched, "ppt/slideMasters/_rels/slideMaster2.xml.rels", master2Rels);
        patched = PatchZipXmlEntry(patched, "ppt/presProps.xml", doc =>
        {
            doc.Descendants(P + "penClr").First().ReplaceNodes(new XElement(A + "schemeClr", new XAttribute("val", "accent1")));
        });

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(patched);

        // Assert
        Assert.AreEqual(2, dom.Masters.Count);
        Assert.AreEqual("FFFFFF", dom.Masters[0].BackgroundColorHex);
        Assert.AreEqual("111111", dom.Masters[1].BackgroundColorHex);
        Assert.AreEqual("224488", dom.ShowProperties?.PenColorHex);
    }

    /// <summary>
    /// 驗證無主標題但具座標軸標題之圖表，ChartTitle 與 ChartData.Title 皆維持 null 而不誤讀座標軸標題（P21）。
    /// </summary>
    [TestMethod]
    public void Given_UntitledChartWithCategoryAxisTitle_When_Read_Then_ChartTitleRemainsNull()
    {
        // Arrange
        byte[] pptx = MorionPresentation.Create()
            .AddSlide(s => s.AddChart(c => c
                .Categories("Q1", "Q2")
                .AddSeries("Rev", TwoPointSeries)
                .CategoryAxis(a => a.Title("Quarter")), 1.0, 1.0, 6.0, 3.5))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(pptx);

        // Assert
        Assert.AreEqual(1, dom.Slides[0].Charts.Count);
        Assert.IsNull(dom.Slides[0].Charts[0].ChartTitle);
        Assert.IsNull(dom.Slides[0].Charts[0].ChartData?.Title);
    }

    /// <summary>
    /// 驗證形狀具 pattFill 或 blipFill 同時帶 p:style/a:fillRef 時，不被 fillRef accent1 覆寫（P21）。
    /// </summary>
    [TestMethod]
    public void Given_ShapesWithPatternFillAndBlipFillPlusStyleFillRef_When_ReadAndConvertedToHtml_Then_FillRefDoesNotClobberFill()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s
                .AddShape(ShapeKind.Rectangle, 1.0, 1.0, 2.0, 1.5, sh => sh.Fill("0F6CBD"))
                .AddShape(ShapeKind.Rectangle, 4.0, 1.0, 2.0, 1.5, sh => sh.Fill("0F6CBD")))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/slides/slide1.xml", doc =>
        {
            List<XElement> shapes = doc.Descendants(P + "sp").ToList();
            XElement styleFillRef = new XElement(P + "style",
                new XElement(A + "fillRef",
                    new XAttribute("idx", "1"),
                    new XElement(A + "schemeClr", new XAttribute("val", "accent1"))));

            XElement spPr0 = shapes[0].Element(P + "spPr")!;
            spPr0.Element(A + "solidFill")?.Remove();
            spPr0.Add(new XElement(A + "pattFill",
                new XAttribute("prst", "pct20"),
                new XElement(A + "fgClr", new XElement(A + "srgbClr", new XAttribute("val", "FF0000")))));
            shapes[0].Add(new XElement(styleFillRef));

            XElement spPr1 = shapes[1].Element(P + "spPr")!;
            spPr1.Element(A + "solidFill")?.Remove();
            spPr1.Add(new XElement(A + "blipFill",
                new XElement(A + "blip", new XAttribute(R + "embed", "rIdMissing"))));
            shapes[1].Add(new XElement(styleFillRef));
        });

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(patched);
        string html = MorionPresentation.ConvertToHtml(patched);

        // Assert
        Assert.AreEqual("pattern", dom.Slides[0].Shapes[0].FillKind);
        Assert.AreEqual("FF0000", dom.Slides[0].Shapes[0].FillColorHex);
        Assert.AreEqual("blip", dom.Slides[0].Shapes[1].FillKind);
        Assert.IsNull(dom.Slides[0].Shapes[1].FillColorHex);
        StringAssert.Contains(html, "background-color:#FF0000;");
        Assert.IsFalse(html.Contains("background-color:#0F6CBD;", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 驗證備忘稿頁尾預留位置 ftr 不外洩至 NotesText/SpeakerNotes，且 wavAudioFile 透過 r:embed 正確解析媒體路徑（P22）。
    /// </summary>
    [TestMethod]
    public void Given_NotesFooterPlaceholderAndWavAudioEmbed_When_ReadAndInspected_Then_SkipsFooterAndReadsWavRelId()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.Title("Media And Notes").WithSpeakerNotes("Temp"))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/notesSlides/notesSlide1.xml", doc =>
        {
            foreach (XElement sp in doc.Descendants(P + "sp"))
            {
                string? phType = (string?)sp.Descendants(P + "ph").FirstOrDefault()?.Attribute("type");
                if (string.Equals(phType, "body", StringComparison.OrdinalIgnoreCase))
                {
                    sp.Element(P + "txBody")?.ReplaceNodes(
                        new XElement(A + "bodyPr"),
                        new XElement(A + "lstStyle"),
                        new XElement(A + "p", new XElement(A + "endParaRPr", new XAttribute("lang", "en-US"))));
                }
            }

            XElement spTree = doc.Descendants(P + "spTree").First();
            spTree.Add(CreateSlidePlaceholderWithoutXfrm(91, "Notes Footer", phType: "ftr", phIdx: null, text: "Confidential"));
        });
        patched = PatchZipXmlEntry(patched, "ppt/slides/_rels/slide1.xml.rels", doc =>
        {
            doc.Root!.Add(new XElement(RelNs + "Relationship",
                new XAttribute("Id", "rIdWav1"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/audio"),
                new XAttribute("Target", "../media/audio1.wav")));
        });
        patched = PatchZipXmlEntry(patched, "ppt/slides/slide1.xml", doc =>
        {
            XElement spTree = doc.Descendants(P + "spTree").First();
            spTree.Add(new XElement(P + "pic",
                new XElement(P + "nvPicPr",
                    new XElement(P + "cNvPr", new XAttribute("id", "92"), new XAttribute("name", "Sound Clip")),
                    new XElement(P + "cNvPicPr"),
                    new XElement(P + "nvPr",
                        new XElement(A + "wavAudioFile", new XAttribute(R + "embed", "rIdWav1")))),
                new XElement(P + "blipFill"),
                new XElement(P + "spPr",
                    new XElement(A + "xfrm",
                        new XElement(A + "off", new XAttribute("x", "914400"), new XAttribute("y", "914400")),
                        new XElement(A + "ext", new XAttribute("cx", "914400"), new XAttribute("cy", "914400"))))));
        });

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(patched);
        PresentationSlidesInspectionReport inspect = MorionPresentation.InspectSlides(patched);

        // Assert
        Assert.IsNull(dom.Slides[0].NotesText);
        Assert.IsNull(inspect.Slides[0].SpeakerNotes);
        Assert.AreEqual(1, dom.Slides[0].MediaItems.Count);
        Assert.AreEqual("rIdWav1", dom.Slides[0].MediaItems[0].RelId);
        Assert.AreEqual("ppt/media/audio1.wav", dom.Slides[0].MediaItems[0].MediaPartPath);
    }

    /// <summary>
    /// 驗證單頁 .sldx 封裝之投影片部件路徑為非標準 ppt/slides/cover.xml 時，讀取、檢視與稽核皆正確辨識 1 張投影片（P23a）。
    /// </summary>
    [TestMethod]
    public void Given_SldxWithNonStandardSlidePathCoverXml_When_ReadInspectedAndAudited_Then_ResolvesSingleSlide()
    {
        // Arrange
        byte[] sldx = MorionPresentation.Create()
            .AddTitleSlide(s => s.Title("Cover Slide"))
            .ToSldxBytes(1);
        byte[] renamed = RenameSldxSlideToCoverXml(sldx);

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(renamed);
        PresentationSlidesInspectionReport inspect = MorionPresentation.InspectSlides(renamed);
        PresentationLayoutAuditReport audit = MorionPresentation.AuditLayout(renamed);

        // Assert
        Assert.AreEqual(1, dom.Slides.Count);
        Assert.AreEqual("ppt/slides/cover.xml", dom.Slides[0].PartPath);
        Assert.AreEqual(1, inspect.SlideCount);
        Assert.AreEqual(1, audit.SlideCount);
    }

    /// <summary>
    /// 驗證省略 p:guide/@orient 預設為垂直（IsHorizontal=false）且省略 a:clrChange/@useA 預設為 true（P24）。
    /// </summary>
    [TestMethod]
    public void Given_OmittedGuideOrientAndClrChangeUseA_When_Read_Then_UsesEcma376Defaults()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .WithViewProperties(v => v.SlideView(zoomPercent: 100))
            .AddSlide(s => s.AddImage(MinimalPngBytes, 1.0, 1.0, 2.0, 2.0))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/viewProps.xml", doc =>
        {
            XElement cSldViewPr = doc.Descendants(P + "cSldViewPr").First();
            cSldViewPr.Add(new XElement(P + "guideLst",
                new XElement(P + "guide", new XAttribute("id", "1"), new XAttribute("pos", "2880")),
                new XElement(P + "guide", new XAttribute("id", "2"), new XAttribute("orient", "horz"), new XAttribute("pos", "1440"))));
        });
        patched = PatchZipXmlEntry(patched, "ppt/slides/slide1.xml", doc =>
        {
            XElement blip = doc.Descendants(A + "blip").First();
            blip.Add(new XElement(A + "clrChange",
                new XElement(A + "clrFrom", new XElement(A + "srgbClr", new XAttribute("val", "FFFFFF"))),
                new XElement(A + "clrTo", new XElement(A + "srgbClr", new XAttribute("val", "000000")))));
        });

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(patched);

        // Assert
        Assert.AreEqual(2, dom.ViewProperties?.SlideGuides.Count);
        Assert.IsFalse(dom.ViewProperties!.SlideGuides[0].IsHorizontal);
        Assert.IsTrue(dom.ViewProperties.SlideGuides[1].IsHorizontal);
        Assert.AreEqual(true, dom.Slides[0].Images[0].ColorTransforms?.ColorChangeUseAlpha);
    }

    /// <summary>
    /// 驗證表格儲存格與現代註解包含 mc:AlternateContent/mc:Fallback 時，檢視器與讀取器皆排除 Fallback 文字避免重複（P24）。
    /// </summary>
    [TestMethod]
    public void Given_TableCellAndModernCommentWithMcFallback_When_InspectedAndRead_Then_DoesNotDuplicateFallbackText()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s
                .AddTable(1.0, 1.0, 6.0, 2.0, t => t.AddHeaderRow("Metric").AddRow("CellBase"))
                .AddModernComment("Alice", "CommentBase"))
            .ToBytes();
        XElement altContent = new XElement(Mc + "AlternateContent",
            new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
            new XElement(Mc + "Choice",
                new XAttribute("Requires", "p14"),
                new XElement(A + "r", new XElement(A + "t", "KeepOnly"))),
            new XElement(Mc + "Fallback",
                new XElement(A + "r", new XElement(A + "t", "DUP_FALLBACK"))));
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/slides/slide1.xml", doc =>
        {
            XElement cellP = doc.Descendants(A + "tc").Last().Descendants(A + "p").First();
            cellP.ReplaceNodes(new XElement(altContent));
        });
        patched = PatchZipXmlEntry(patched, "ppt/comments/modernComment1.xml", doc =>
        {
            XElement cmP = doc.Descendants(A + "p").First();
            cmP.ReplaceNodes(new XElement(altContent));
        });

        // Act
        PresentationSlidesInspectionReport inspect = MorionPresentation.InspectSlides(patched);
        PresentationReadDocument dom = MorionPresentation.Read(patched);

        // Assert
        string joinedLines = string.Join("\n", inspect.Slides[0].TextLines);
        StringAssert.Contains(joinedLines, "KeepOnly");
        Assert.IsFalse(joinedLines.Contains("DUP_FALLBACK", StringComparison.Ordinal));
        Assert.AreEqual("KeepOnly", dom.Slides[0].Comments[0].Text);
    }

    private static XElement CreatePlaceholderShape(
        uint id, string name, string phType, string? phIdx, double xIn, double yIn, double wIn, double hIn)
    {
        var ph = new XElement(P + "ph", new XAttribute("type", phType));
        if (!string.IsNullOrEmpty(phIdx)) ph.Add(new XAttribute("idx", phIdx));
        return new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr", new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)), new XAttribute("name", name)),
                new XElement(P + "cNvSpPr"),
                new XElement(P + "nvPr", ph)),
            new XElement(P + "spPr",
                new XElement(A + "xfrm",
                    new XElement(A + "off", new XAttribute("x", ToEmu(xIn)), new XAttribute("y", ToEmu(yIn))),
                    new XElement(A + "ext", new XAttribute("cx", ToEmu(wIn)), new XAttribute("cy", ToEmu(hIn))))));
    }

    private static XElement CreateSlidePlaceholderWithoutXfrm(uint id, string name, string? phType, string? phIdx, string text)
    {
        var ph = new XElement(P + "ph");
        if (!string.IsNullOrEmpty(phType)) ph.Add(new XAttribute("type", phType));
        if (!string.IsNullOrEmpty(phIdx)) ph.Add(new XAttribute("idx", phIdx));
        return new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr", new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)), new XAttribute("name", name)),
                new XElement(P + "cNvSpPr"),
                new XElement(P + "nvPr", ph)),
            new XElement(P + "spPr"),
            new XElement(P + "txBody",
                new XElement(A + "bodyPr"),
                new XElement(A + "lstStyle"),
                new XElement(A + "p",
                    new XElement(A + "r", new XElement(A + "rPr", new XAttribute("lang", "en-US")), new XElement(A + "t", text)))));
    }

    private static string ToEmu(double inches) =>
        ((long)Math.Round(inches * OoxmlUnits.EmusPerInch)).ToString(CultureInfo.InvariantCulture);

    private static XDocument ReadZipXmlEntry(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry entry = archive.Entries.First(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
        using Stream s = entry.Open();
        return XDocument.Load(s);
    }

    private static byte[] MutateZip(byte[] zipBytes, Action<ZipArchive> mutator)
    {
        using var ms = new MemoryStream();
        ms.Write(zipBytes, 0, zipBytes.Length);
        ms.Position = 0;
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true)) mutator(archive);
        return ms.ToArray();
    }

    private static void SaveXmlEntry(ZipArchive archive, string entryPath, XDocument doc)
    {
        archive.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase))?.Delete();
        using Stream outStream = archive.CreateEntry(entryPath).Open();
        doc.Save(outStream);
    }

    private static byte[] PatchZipXmlEntry(byte[] zipBytes, string entryPath, Action<XDocument> mutator) =>
        MutateZip(zipBytes, archive =>
        {
            ZipArchiveEntry entry = archive.Entries.First(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
            XDocument doc;
            using (Stream s = entry.Open()) doc = XDocument.Load(s);
            mutator(doc);
            SaveXmlEntry(archive, entryPath, doc);
        });

    private static byte[] AddOrReplaceZipXmlEntry(byte[] zipBytes, string entryPath, XDocument doc) =>
        MutateZip(zipBytes, archive => SaveXmlEntry(archive, entryPath, doc));

    private static byte[] ReplaceTheme1WithTheme2(byte[] zipBytes, XDocument themeDoc) =>
        MutateZip(zipBytes, archive =>
        {
            archive.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), "ppt/theme/theme1.xml", StringComparison.OrdinalIgnoreCase))?.Delete();
            SaveXmlEntry(archive, "ppt/theme/theme2.xml", themeDoc);
            PatchEntryInArchive(archive, "ppt/slideMasters/_rels/slideMaster1.xml.rels", relsDoc =>
                relsDoc.Descendants().First(e => e.Name.LocalName == "Relationship" && ((string?)e.Attribute("Target"))?.Contains("theme1.xml", StringComparison.OrdinalIgnoreCase) == true)
                    .SetAttributeValue("Target", "../theme/theme2.xml"));
            PatchEntryInArchive(archive, "[Content_Types].xml", ctDoc =>
            {
                foreach (XElement ov in ctDoc.Descendants().Where(e => string.Equals((string?)e.Attribute("PartName"), "/ppt/theme/theme1.xml", StringComparison.OrdinalIgnoreCase)))
                    ov.SetAttributeValue("PartName", "/ppt/theme/theme2.xml");
            });
        });

    private static byte[] RenameSldxSlideToCoverXml(byte[] sldxBytes) =>
        MutateZip(sldxBytes, archive =>
        {
            MoveZipEntry(archive, "ppt/slides/slide1.xml", "ppt/slides/cover.xml");
            MoveZipEntry(archive, "ppt/slides/_rels/slide1.xml.rels", "ppt/slides/_rels/cover.xml.rels");
            PatchEntryInArchive(archive, "_rels/.rels", rootRels =>
            {
                foreach (XElement rel in rootRels.Descendants().Where(e => e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Target"), "ppt/slides/slide1.xml", StringComparison.OrdinalIgnoreCase)))
                    rel.SetAttributeValue("Target", "ppt/slides/cover.xml");
            });
            PatchEntryInArchive(archive, "[Content_Types].xml", ctDoc =>
            {
                foreach (XElement ov in ctDoc.Descendants().Where(e => string.Equals((string?)e.Attribute("PartName"), "/ppt/slides/slide1.xml", StringComparison.OrdinalIgnoreCase)))
                    ov.SetAttributeValue("PartName", "/ppt/slides/cover.xml");
            });
        });

    private static void PatchEntryInArchive(ZipArchive archive, string entryPath, Action<XDocument> mutator)
    {
        ZipArchiveEntry entry = archive.Entries.First(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
        XDocument doc;
        using (Stream s = entry.Open()) doc = XDocument.Load(s);
        mutator(doc);
        SaveXmlEntry(archive, entryPath, doc);
    }

    private static void MoveZipEntry(ZipArchive archive, string oldPath, string newPath)
    {
        ZipArchiveEntry? entry = archive.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), oldPath, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return;
        byte[] payload;
        using (Stream s = entry.Open())
        using (var copy = new MemoryStream()) { s.CopyTo(copy); payload = copy.ToArray(); }
        entry.Delete();
        using Stream dst = archive.CreateEntry(newPath).Open();
        dst.Write(payload, 0, payload.Length);
    }

    private sealed class OversizedZeroStream(long totalBytes) : Stream
    {
        private long _remaining = totalBytes;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_remaining <= 0) return 0;
            int toRead = (int)Math.Min(count, _remaining);
            Array.Clear(buffer, offset, toRead);
            _remaining -= toRead;
            return toRead;
        }
    }
}
