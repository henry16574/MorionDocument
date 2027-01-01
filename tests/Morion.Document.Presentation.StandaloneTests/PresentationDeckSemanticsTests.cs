using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Diagrams;
using Morion.Document.Export;
using Morion.Document.Presentation;
using Morion.Document.Templates;

namespace Morion.Document.Presentation.StandaloneTests;

/// <summary>
/// 驗證 Cycle 1 深度稽核所發現之 Presentation 隱藏缺陷修復與回歸防禦（C1–C3、H1–H10、M1–M6）。
/// </summary>
[TestClass]
public sealed class PresentationDeckSemanticsTests
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    private static readonly int[] ExpectedThreeCommentIndices = [1, 2, 3];

    private static readonly byte[] MinimalSvgBytes = Encoding.UTF8.GetBytes(
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"64\" height=\"64\" viewBox=\"0 0 64 64\"><rect x=\"4\" y=\"4\" width=\"56\" height=\"56\" fill=\"#0F6CBD\"/></svg>");

    private static readonly byte[] MinimalMp4Bytes = [0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2', 0, 0, 0, 0];

    /// <summary>
    /// 驗證 PresentationTemplateEditor.AddSlide 完整保留圖表內嵌活頁簿與 SmartArt/SlideSyncData 等所有子部件（C1）。
    /// </summary>
    [TestMethod]
    public void Given_TemplateEditorAddSlideWithChartSmartArtAndSyncData_When_SavedAndRead_Then_PreservesAllSubPartsAndWorkbook()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create().AddTitleSlide(s => s.Title("Base")).ToBytes();
        PresentationTemplateEditor editor = PresentationTemplateEditor.Open(baseDeck);

        // Act
        byte[] updated = editor
            .AddSlide(s => s
                .AddChart(c => c.Title("Sales").Categories("Q1", "Q2").AddSeries("Rev", [10.0, 20.0]), 0.5, 0.5, 5.0, 3.0)
                .AddSmartArt(SmartArtLayoutKind.BasicProcess, d =>
                {
                    d.Nodes.Add(new SmartArtNode("s1", "Step 1"));
                    d.Nodes.Add(new SmartArtNode("s2", "Step 2"));
                }, 6.0, 0.5, 5.0, 3.0)
                .WithSlideSyncData("SRV-C1"))
            .ToBytes();
        PresentationReadDocument dom = MorionPresentation.Read(updated);

        // Assert
        PresentationReadSlide added = dom.Slides[1];
        Assert.AreEqual(1, added.Charts.Count);
        Assert.IsFalse(string.IsNullOrEmpty(added.Charts[0].EmbeddedWorkbookPartPath));
        Assert.IsNotNull(added.SmartArtDiagrams);
        Assert.AreEqual(1, added.SmartArtDiagrams.Count);
        Assert.AreEqual("Step 1", added.SmartArtDiagrams[0].Nodes[0].Text);
        Assert.AreEqual("SRV-C1", added.SlideSyncData?.ServerSlideId);
    }

    /// <summary>
    /// 驗證 PresentationCSharpConverter 能解析自母片/版面繼承之預留位置座標，不靜默丟失標題與副標題（C2）。
    /// </summary>
    [TestMethod]
    public void Given_SlideWithLayoutInheritedPlaceholders_When_ConvertedToCSharp_Then_EmitsTitleAndSubtitle()
    {
        // Arrange
        byte[] pptx = MorionPresentation.Create()
            .AddSlide(s => s
                .WithLayout(2)
                .AddPlaceholderContent("ctrTitle", "Annual Report")
                .AddPlaceholderContent("subTitle", "FY2026 Summary", "1"))
            .ToBytes();

        // Act
        DocumentCSharpExportResult exported = MorionPresentation.ConvertToCSharp(pptx);

        // Assert
        StringAssert.Contains(exported.Code, "Annual Report");
        StringAssert.Contains(exported.Code, "FY2026 Summary");
    }

    /// <summary>
    /// 驗證 PresentationBuilder.AddCustomDataXml 與 PresentationSlideBuilder.AddCustomDataXml 立即拒絕含 DOCTYPE/DTD 之 XML（C3）。
    /// </summary>
    [TestMethod]
    public void Given_CustomDataXmlContainingDtd_When_AddedToBuilderOrSlide_Then_ThrowsXmlException()
    {
        // Arrange
        const string dtdXml = "<!DOCTYPE x [<!ENTITY a 'boom'>]><root>&a;</root>";
        PresentationBuilder pres = MorionPresentation.Create();
        var slide = new PresentationSlideBuilder();

        // Act
        Action presAct = () => pres.AddCustomDataXml(dtdXml);
        Action slideAct = () => slide.AddCustomDataXml(dtdXml);

        // Assert
        Assert.ThrowsException<XmlException>(presAct);
        Assert.ThrowsException<XmlException>(slideAct);
    }

    /// <summary>
    /// 驗證標準轉場之 DurationMs、ThroughBlack 與 Ripple 方向設定能完整往返讀回並正確寫入 XML（H1）。
    /// </summary>
    [TestMethod]
    public void Given_FadeWithDurationAndThroughBlackAndRippleWithCornerDirection_When_RoundTripped_Then_PreservesAllProperties()
    {
        // Arrange
        byte[] pptx = MorionPresentation.Create()
            .AddSlide(s => s
                .Title("Fade Slide")
                .WithTransition(SlideTransitionKind.Fade, o => o.DurationMs(1500).ThroughBlack(true)))
            .AddSlide(s => s
                .Title("Ripple Slide")
                .WithTransition(SlideTransitionKind.Ripple, o => o.Direction(SlideTransitionDirection.LeftUp)))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(pptx);
        XDocument slide1Xml = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        string? thruBlk = (string?)slide1Xml.Descendants(P + "fade").FirstOrDefault()?.Attribute("thruBlk");

        // Assert
        Assert.AreEqual(1500, dom.Slides[0].Transition?.DurationMs);
        Assert.AreEqual("1", thruBlk);
        Assert.AreEqual("lu", dom.Slides[1].Transition?.Direction);
    }

    /// <summary>
    /// 驗證 clrMap 對調別名（accent1↔accent2）時以不可變基礎槽位解析，不彼此覆蓋（H2）。
    /// </summary>
    [TestMethod]
    public void Given_SwappedClrMapAliases_When_ReadingSlideShapeWithAccentSchemeColors_Then_DoesNotClobberSwappedSlots()
    {
        // Arrange
        byte[] pptx = MorionPresentation.Create()
            .AddSlide(s => s
                .AddShape(ShapeKind.Rectangle, 1.0, 1.0, 2.0, 1.0, sh => sh.Fill("112233"))
                .AddShape(ShapeKind.Rectangle, 4.0, 1.0, 2.0, 1.0, sh => sh.Fill("AABBCC")))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(pptx, "ppt/theme/theme1.xml", doc =>
        {
            XElement clrScheme = doc.Descendants(A + "clrScheme").First();
            clrScheme.Element(A + "accent1")!.Elements().First().SetAttributeValue("val", "112233");
            clrScheme.Element(A + "accent2")!.Elements().First().SetAttributeValue("val", "AABBCC");
        });
        patched = PatchZipXmlEntry(patched, "ppt/slideMasters/slideMaster1.xml", doc =>
        {
            XElement clrMap = doc.Descendants(P + "clrMap").First();
            clrMap.SetAttributeValue("accent1", "accent2");
            clrMap.SetAttributeValue("accent2", "accent1");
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
        Assert.AreEqual("AABBCC", dom.Slides[0].Shapes[0].FillColorHex);
        Assert.AreEqual("112233", dom.Slides[0].Shapes[1].FillColorHex);
    }

    /// <summary>
    /// 驗證單一投影片包含兩個 SmartArt 圖表時，讀取器分別對應至不同的 drawing 部件（H3）。
    /// </summary>
    [TestMethod]
    public void Given_SlideWithTwoSmartArtDiagrams_When_Read_Then_PairsDistinctDrawingParts()
    {
        // Arrange
        byte[] pptx = MorionPresentation.Create()
            .AddSlide(s => s
                .AddSmartArt(SmartArtLayoutKind.BasicProcess, d => d.Nodes.Add(new SmartArtNode("n1", "One")), 0.5, 0.5, 5.0, 2.5)
                .AddSmartArt(SmartArtLayoutKind.BasicProcess, d => d.Nodes.Add(new SmartArtNode("n2", "Two")), 6.0, 0.5, 5.0, 2.5))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(pptx);

        // Assert
        Assert.IsNotNull(dom.Slides[0].SmartArtDiagrams);
        Assert.AreEqual(2, dom.Slides[0].SmartArtDiagrams!.Count);
        Assert.AreNotEqual(
            dom.Slides[0].SmartArtDiagrams![0].DrawingPartPath,
            dom.Slides[0].SmartArtDiagrams![1].DrawingPartPath);
    }

    /// <summary>
    /// 驗證 AddSlide 匯入含多筆傳統註解與影片之投影片時，指派不重複之註解索引且不重複寫入影片檔（H4）。
    /// </summary>
    [TestMethod]
    public void Given_TemplateEditorAddSlideWithCommentsAndVideo_When_Saved_Then_AssignsUniqueIdxAndSingleMediaFile()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.Title("S1").AddComment("Alice", "First"))
            .ToBytes();

        // Act
        byte[] updated = PresentationTemplateEditor.Open(baseDeck)
            .AddSlide(s => s
                .Title("S2")
                .AddComment("Alice", "Second")
                .AddComment("Alice", "Third")
                .AddVideo(MinimalMp4Bytes, "clip.mp4", 1.0, 1.0, 3.0, 2.0))
            .ToBytes();
        (List<int> allIndices, int mp4Count) = InspectCommentsAndMp4Count(updated);

        // Assert
        CollectionAssert.AreEqual(ExpectedThreeCommentIndices, allIndices);
        Assert.AreEqual(1, mp4Count);
    }

    /// <summary>
    /// 驗證 DuplicateSlide 後修改第二張投影片之 SlideSyncData 不得污染第一張投影片（H5）。
    /// </summary>
    [TestMethod]
    public void Given_DuplicatedSlideWithSyncData_When_UpdatingSecondSlideSyncData_Then_FirstSlideRemainsUnchanged()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.Title("S1").WithSlideSyncData("SRV-1"))
            .ToBytes();

        // Act
        byte[] updated = PresentationTemplateEditor.Open(baseDeck)
            .DuplicateSlide(1)
            .SetSlideSyncData(2, "SRV-2")
            .ToBytes();
        PresentationReadDocument dom = MorionPresentation.Read(updated);

        // Assert
        Assert.AreEqual("SRV-1", dom.Slides[0].SlideSyncData?.ServerSlideId);
        Assert.AreEqual("SRV-2", dom.Slides[1].SlideSyncData?.ServerSlideId);
    }

    /// <summary>
    /// 驗證 showNarration 遵循 ECMA-376 預設 false：明確 true 時輸出 showNarration="1"，省略屬性時讀回 false（H6）。
    /// </summary>
    [TestMethod]
    public void Given_ShowPropertiesWithNarrationEnabledAndAbsentAttribute_When_Read_Then_FollowsEcma376DefaultFalse()
    {
        // Arrange
        byte[] withNarration = MorionPresentation.Create()
            .AddTitleSlide(s => s.Title("Narration"))
            .WithShowProperties(p => p.ShowNarration(true))
            .ToBytes();
        byte[] absentAttr = PatchZipXmlEntry(withNarration, "ppt/presProps.xml", doc =>
        {
            doc.Descendants(P + "showPr").First().Attribute("showNarration")?.Remove();
        });

        // Act
        PresentationReadDocument domTrue = MorionPresentation.Read(withNarration);
        PresentationReadDocument domAbsent = MorionPresentation.Read(absentAttr);

        // Assert
        Assert.IsTrue(domTrue.ShowProperties!.ShowNarration);
        Assert.IsFalse(domAbsent.ShowProperties!.ShowNarration);
    }

    /// <summary>
    /// 驗證對缺乏 viewProps.xml 之簡報呼叫 SetViewProperties 時，同時建立 presentation.xml.rels 關係（H7）。
    /// </summary>
    [TestMethod]
    public void Given_DeckWithoutViewProps_When_SetViewProperties_Then_AddsPresentationRelationship()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create().AddTitleSlide(s => s.Title("No ViewProps")).ToBytes();

        // Act
        byte[] updated = PresentationTemplateEditor.Open(baseDeck)
            .SetViewProperties(v => v.LastView(PresentationViewKind.SlideView))
            .ToBytes();
        XDocument presRels = ReadZipXmlEntry(updated, "ppt/_rels/presentation.xml.rels");
        bool hasRel = presRels.Descendants().Any(e =>
            e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), "http://schemas.openxmlformats.org/officeDocument/2006/relationships/viewProps", StringComparison.Ordinal));
        bool hasPart = ZipHasEntry(updated, "ppt/viewProps.xml");

        // Assert
        Assert.IsTrue(hasRel);
        Assert.IsTrue(hasPart);
    }

    /// <summary>
    /// 驗證版面稽核器解析自訂深色版面背景不誤報白字低對比警告（H8），且 AddBlankSlide 支援索引 6 以上之自訂版面（H9）。
    /// </summary>
    [TestMethod]
    public void Given_DarkCustomLayoutIndex6WithWhiteText_When_AuditedAndRead_Then_UsesCustomLayoutAndNoFalseContrastWarning()
    {
        // Arrange
        PresentationBuilder pres = MorionPresentation.Create();
        pres.AddCustomLayout(l => l.Name("Dark Custom").BackgroundColor("0F172A"), out int customIdx);
        pres.AddBlankSlide(customIdx);
        pres.AddSlide(s => s
            .WithLayout(customIdx)
            .AddTextBox("Crisp White Heading", 1.0, 1.0, 8.0, 1.2, tb => tb.FontSize(28).Color("FFFFFF")));
        byte[] pptx = pres.ToBytes();

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(pptx);
        PresentationLayoutAuditReport audit = MorionPresentation.AuditLayout(pptx);

        // Assert
        Assert.AreEqual("ppt/slideLayouts/slideLayout6.xml", dom.Slides[0].LayoutPartPath);
        Assert.AreEqual("ppt/slideLayouts/slideLayout6.xml", dom.Slides[1].LayoutPartPath);
        Assert.IsFalse(audit.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeLowContrast));
    }

    /// <summary>
    /// 驗證 spTree 內包含 mc:AlternateContent 包裹之形狀時，讀取器與 HTML/C# 匯出器皆正確處理（H10）。
    /// </summary>
    [TestMethod]
    public void Given_SlideWithMcAlternateContentShape_When_ReadAndExported_Then_IncludesChoiceShape()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.AddTextBox("Wrapped Choice Text", 1.0, 1.0, 4.0, 1.0))
            .ToBytes();
        byte[] wrapped = PatchZipXmlEntry(baseDeck, "ppt/slides/slide1.xml", doc =>
        {
            XElement sp = doc.Descendants(P + "sp").First();
            XElement spTree = sp.Parent!;
            sp.Remove();
            spTree.Add(new XElement(Mc + "AlternateContent",
                new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
                new XElement(Mc + "Choice", new XAttribute("Requires", "p14"), sp),
                new XElement(Mc + "Fallback")));
        });

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(wrapped);
        string html = MorionPresentation.ConvertToHtml(wrapped);
        DocumentCSharpExportResult cs = MorionPresentation.ConvertToCSharp(wrapped);

        // Assert
        Assert.IsTrue(dom.Slides[0].Shapes.Any(sh => sh.Text.Contains("Wrapped Choice Text", StringComparison.Ordinal)));
        StringAssert.Contains(html, "Wrapped Choice Text");
        StringAssert.Contains(cs.Code, "Wrapped Choice Text");
    }

    /// <summary>
    /// 驗證動畫設定 RepeatCount 與 AutoReverse 時，屬性僅寫入一次而不重複於內外兩層 cTn（M1）。
    /// </summary>
    [TestMethod]
    public void Given_AnimationWithRepeatAndAutoReverse_When_Built_Then_EmitsRepeatCountOnce()
    {
        // Arrange
        byte[] pptx = MorionPresentation.Create()
            .AddSlide(s => s
                .AddShape(ShapeKind.Rectangle, 1.0, 1.0, 2.0, 1.0, sh => sh.Fill("0F6CBD"))
                .AddAnimationForLastElement(SlideAnimationEffect.Fade, o => o.RepeatCount(2).AutoReverse(true)))
            .ToBytes();

        // Act
        XDocument slideDoc = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        int repeatAttrCount = slideDoc.Descendants(P + "cTn").Count(e => e.Attribute("repeatCount") is not null);
        int autoRevAttrCount = slideDoc.Descendants(P + "cTn").Count(e => e.Attribute("autoRev") is not null);

        // Assert
        Assert.AreEqual(1, repeatAttrCount);
        Assert.AreEqual(1, autoRevAttrCount);
    }

    /// <summary>
    /// 驗證單頁 .sldx 帶有 4:3 尺寸時，稽核器與檢視器回報實際 10x7.5 吋而非硬編碼 16:9（M2）。
    /// </summary>
    [TestMethod]
    public void Given_FourByThreeSldxPackage_When_AuditedAndInspected_Then_ReportsActualSlideDimensions()
    {
        // Arrange
        byte[] sldx = MorionPresentation.Create()
            .WithSlideSize(SlideSizePreset.Standard4x3)
            .AddTitleSlide(s => s.Title("4:3 Slide"))
            .ToSldxBytes(1);

        // Act
        PresentationLayoutAuditReport audit = MorionPresentation.AuditLayout(sldx);
        PresentationSlidesInspectionReport inspect = MorionPresentation.InspectSlides(sldx);

        // Assert
        Assert.AreEqual(10.0, audit.SlideWidthInches, 0.01);
        Assert.AreEqual(7.5, audit.SlideHeightInches, 0.01);
        Assert.AreEqual(10.0, inspect.SlideWidthInches, 0.01);
        Assert.AreEqual(7.5, inspect.SlideHeightInches, 0.01);
    }

    /// <summary>
    /// 驗證無關聯 ID 之 NextSlide 跳轉動作符合 OpenXML SDK 要求輸出 r:id=""，且過濾 tooltip 中之非法 XML 控制字元（M3）。
    /// </summary>
    [TestMethod]
    public void Given_ShapeWithNextSlideActionAndControlCharTooltip_When_Built_Then_EmitsEmptyRelIdAndSanitizesTooltip()
    {
        // Arrange
        byte[] pptx = MorionPresentation.Create()
            .AddSlide(s => s.AddShape(ShapeKind.Rectangle, 1.0, 1.0, 2.0, 1.0,
                sh => sh.ClickAction(SlideShowJumpAction.NextSlide, "Next\x01Slide")))
            .ToBytes();

        // Act
        XElement hlink = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml").Descendants(A + "hlinkClick").First();

        // Assert
        Assert.AreEqual(string.Empty, (string?)hlink.Attribute(R + "id"));
        Assert.AreEqual("NextSlide", (string?)hlink.Attribute("tooltip"));
    }

    /// <summary>
    /// 驗證帶超連結之文字方塊匯出 HTML 時不會產生巢狀 &lt;a&gt; 標籤（M4）。
    /// </summary>
    [TestMethod]
    public void Given_HyperlinkedTextBox_When_ConvertedToHtml_Then_DoesNotEmitNestedAnchorElements()
    {
        // Arrange
        byte[] pptx = MorionPresentation.Create()
            .AddSlide(s => s.AddTextBox("Visit Site", 1.0, 1.0, 3.0, 1.0, tb => tb.Hyperlink("https://example.com")))
            .ToBytes();

        // Act
        string html = MorionPresentation.ConvertToHtml(pptx);
        int anchorOpenCount = html.Split("<a ", StringSplitOptions.None).Length - 1;

        // Assert
        Assert.AreEqual(1, anchorOpenCount);
        StringAssert.Contains(html, "https://example.com");
    }

    /// <summary>
    /// 驗證形狀使用 SVG 圖片填滿時，產生 PNG 回退與 asvg:svgBlip 延伸節點（M5）。
    /// </summary>
    [TestMethod]
    public void Given_ShapeWithSvgImageFill_When_Built_Then_WritesPngFallbackAndSvgBlipExtension()
    {
        // Arrange
        byte[] pptx = MorionPresentation.Create()
            .AddSlide(s => s.AddShape(ShapeKind.Rectangle, 1.0, 1.0, 3.0, 2.0, sh => sh.ImageFill(MinimalSvgBytes)))
            .ToBytes();

        // Act
        XDocument slideDoc = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        bool hasSvgBlip = slideDoc.Descendants().Any(e => e.Name.LocalName == "svgBlip");
        bool hasPngMedia = ZipHasExtension(pptx, ".png");
        bool hasSvgMedia = ZipHasExtension(pptx, ".svg");

        // Assert
        Assert.IsTrue(hasSvgBlip);
        Assert.IsTrue(hasPngMedia);
        Assert.IsTrue(hasSvgMedia);
    }

    /// <summary>
    /// 驗證母片指向非預設 theme2.xml 時，ReadPresentation 與 InspectSlides 仍能正確讀取佈景主題資訊（M6）。
    /// </summary>
    [TestMethod]
    public void Given_DeckWithMasterReferencingTheme2_When_ReadAndInspected_Then_ResolvesThemeFromMasterRel()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create().AddTitleSlide(s => s.Title("Theme2")).ToBytes();
        byte[] remapped = RenameTheme1ToTheme2(baseDeck, "CustomThemeTwo");

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(remapped);
        PresentationSlidesInspectionReport inspect = MorionPresentation.InspectSlides(remapped);

        // Assert
        Assert.AreEqual("CustomThemeTwo", dom.ThemeInfo?.Name);
        Assert.AreEqual("CustomThemeTwo", inspect.ThemeName);
    }

    private static XDocument ReadZipXmlEntry(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry entry = archive.Entries.First(e =>
            string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
        using Stream s = entry.Open();
        return XDocument.Load(s);
    }

    private static bool ZipHasEntry(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        return archive.Entries.Any(e =>
            string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ZipHasExtension(byte[] zipBytes, string ext)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        return archive.Entries.Any(e => e.FullName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
    }

    private static (List<int> Indices, int Mp4Count) InspectCommentsAndMp4Count(byte[] zipBytes)
    {
        var indices = new List<int>();
        int mp4Count = 0;
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string norm = entry.FullName.Replace('\\', '/');
            if (norm.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                mp4Count++;
            }
            else if (norm.StartsWith("ppt/comments/comment", StringComparison.OrdinalIgnoreCase) &&
                     norm.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = entry.Open();
                XDocument doc = XDocument.Load(s);
                foreach (XElement cm in doc.Descendants(P + "cm"))
                {
                    indices.Add(int.Parse((string)cm.Attribute("idx")!, CultureInfo.InvariantCulture));
                }
            }
        }

        indices.Sort();
        return (indices, mp4Count);
    }

    private static byte[] RenameTheme1ToTheme2(byte[] zipBytes, string themeName)
    {
        using var ms = new MemoryStream();
        ms.Write(zipBytes, 0, zipBytes.Length);
        ms.Position = 0;
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            ZipArchiveEntry themeEntry = archive.Entries.First(e =>
                string.Equals(e.FullName.Replace('\\', '/'), "ppt/theme/theme1.xml", StringComparison.OrdinalIgnoreCase));
            XDocument themeDoc;
            using (Stream s = themeEntry.Open())
            {
                themeDoc = XDocument.Load(s);
            }

            themeDoc.Root!.SetAttributeValue("name", themeName);
            themeEntry.Delete();
            ZipArchiveEntry theme2Entry = archive.CreateEntry("ppt/theme/theme2.xml");
            using (Stream os = theme2Entry.Open())
            {
                themeDoc.Save(os);
            }

            ZipArchiveEntry masterRels = archive.Entries.First(e =>
                string.Equals(e.FullName.Replace('\\', '/'), "ppt/slideMasters/_rels/slideMaster1.xml.rels", StringComparison.OrdinalIgnoreCase));
            XDocument relsDoc;
            using (Stream s = masterRels.Open())
            {
                relsDoc = XDocument.Load(s);
            }

            relsDoc.Descendants()
                .First(e => e.Name.LocalName == "Relationship" && ((string?)e.Attribute("Target"))?.Contains("theme1.xml", StringComparison.OrdinalIgnoreCase) == true)
                .SetAttributeValue("Target", "../theme/theme2.xml");
            masterRels.Delete();
            ZipArchiveEntry newRels = archive.CreateEntry("ppt/slideMasters/_rels/slideMaster1.xml.rels");
            using (Stream os = newRels.Open())
            {
                relsDoc.Save(os);
            }

            ZipArchiveEntry ctEntry = archive.Entries.First(e =>
                string.Equals(e.FullName.Replace('\\', '/'), "[Content_Types].xml", StringComparison.OrdinalIgnoreCase));
            XDocument ctDoc;
            using (Stream s = ctEntry.Open())
            {
                ctDoc = XDocument.Load(s);
            }

            foreach (XElement ov in ctDoc.Descendants().Where(e => string.Equals((string?)e.Attribute("PartName"), "/ppt/theme/theme1.xml", StringComparison.OrdinalIgnoreCase)))
            {
                ov.SetAttributeValue("PartName", "/ppt/theme/theme2.xml");
            }

            ctEntry.Delete();
            ZipArchiveEntry newCt = archive.CreateEntry("[Content_Types].xml");
            using (Stream os = newCt.Open())
            {
                ctDoc.Save(os);
            }
        }

        return ms.ToArray();
    }

    private static byte[] PatchZipXmlEntry(byte[] zipBytes, string entryPath, Action<XDocument> mutator)
    {
        using var ms = new MemoryStream();
        ms.Write(zipBytes, 0, zipBytes.Length);
        ms.Position = 0;
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            ZipArchiveEntry entry = archive.Entries.First(e =>
                string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
            XDocument doc;
            using (Stream s = entry.Open())
            {
                doc = XDocument.Load(s);
            }

            mutator(doc);
            entry.Delete();
            ZipArchiveEntry replacement = archive.CreateEntry(entryPath);
            using Stream outStream = replacement.Open();
            doc.Save(outStream);
        }

        return ms.ToArray();
    }
}
