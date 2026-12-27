using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Presentation;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PresentationAdvancedTests
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private static readonly string[] Categories = ["Q1", "Q2", "Q3", "Q4"];
    private static readonly double[] Revenue = [100.0, 130.0, 155.0, 185.0];
    private static readonly double[] Margin = [32.0, 41.0, 48.0, 62.0];
    private static readonly string[] ExpectedSlideChildOrder = ["cSld", "clrMapOvr", "transition"];

    /// <summary>
    /// 測試所有投影片轉場效果於封面與內容投影片皆應位於 clrMapOvr 之後且通過 Office 2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    [DataRow(SlideTransitionKind.None, SlideTransitionSpeed.Medium, null)]
    [DataRow(SlideTransitionKind.Fade, SlideTransitionSpeed.Slow, "fade")]
    [DataRow(SlideTransitionKind.Push, SlideTransitionSpeed.Medium, "push")]
    [DataRow(SlideTransitionKind.Wipe, SlideTransitionSpeed.Fast, "wipe")]
    [DataRow(SlideTransitionKind.Split, SlideTransitionSpeed.Medium, "split")]
    [DataRow(SlideTransitionKind.Cut, SlideTransitionSpeed.Fast, "cut")]
    [DataRow(SlideTransitionKind.Dissolve, SlideTransitionSpeed.Slow, "dissolve")]
    [DataRow(SlideTransitionKind.Cover, SlideTransitionSpeed.Medium, "cover")]
    public void Given_SlideTransitions_When_ValidatingWithOpenXmlSdk_Then_EmitsTransitionAfterClrMapOvrAndZeroErrors(
        SlideTransitionKind kind,
        SlideTransitionSpeed speed,
        string? expectedEffectElement)
    {
        // Arrange
        var pres = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddTitleSlide(s => s
                .Title("Transition Cover")
                .WithTransition(kind, speed, kind == SlideTransitionKind.None ? null : 3500))
            .AddSlide(s => s
                .Title("Content Slide")
                .WithTransition(kind, speed));

        // Act
        byte[] bytes = pres.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Presentation);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        XElement slide1Root = xmlParts["ppt/slides/slide1.xml"].Root!;
        XElement slide2Root = xmlParts["ppt/slides/slide2.xml"].Root!;

        if (expectedEffectElement is null)
        {
            Assert.IsNull(slide1Root.Element(P + "transition"));
            Assert.IsNull(slide2Root.Element(P + "transition"));
        }
        else
        {
            List<string> childOrder = slide1Root.Elements().Select(e => e.Name.LocalName).ToList();
            CollectionAssert.AreEqual(ExpectedSlideChildOrder, childOrder);
            XElement transition = slide1Root.Element(P + "transition")!;
            Assert.AreEqual("3500", transition.Attribute("advTm")?.Value);
            Assert.IsNotNull(transition.Element(P + expectedEffectElement));
            Assert.IsNotNull(slide2Root.Element(P + "transition")?.Element(P + expectedEffectElement));
        }
    }

    /// <summary>
    /// 測試投影片內嵌原生圖表（StackedColumn、Area、Doughnut）應建立 chartN.xml 與合法 graphicFrame。
    /// </summary>
    [TestMethod]
    [DataRow(ChartType.StackedColumn)]
    [DataRow(ChartType.Area)]
    [DataRow(ChartType.Doughnut)]
    public void Given_SlideWithNativeChart_When_ValidatingWithOpenXmlSdk_Then_EmitsChartPartAndZeroErrors(ChartType chartType)
    {
        // Arrange
        var pres = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title($"Chart {chartType}")
                .AddChart(c =>
                {
                    c.Type(chartType)
                     .Title("Performance")
                     .Categories(Categories)
                     .AddSeries("Revenue", Revenue);
                    if (chartType != ChartType.Doughnut)
                    {
                        c.AddSeries("Margin", Margin);
                    }
                }));

        // Act
        byte[] bytes = pres.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Presentation);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(xmlParts.ContainsKey("ppt/charts/chart1.xml"));
        Assert.AreEqual(1, xmlParts["ppt/slides/slide1.xml"].Descendants(C + "chart").Count());

        XElement? chartRel = xmlParts["ppt/slides/_rels/slide1.xml.rels"].Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship"
                              && (string?)e.Attribute("Target") == "../charts/chart1.xml");
        Assert.IsNotNull(chartRel);
    }

    /// <summary>
    /// 測試 TextBox、Shape 與 RichTextBox 的外部超連結與內部跳頁連結應輸出正確 hlinkClick 與關係。
    /// </summary>
    [TestMethod]
    public void Given_SlideHyperlinksAndSlideJumps_When_ValidatingWithOpenXmlSdk_Then_EmitsHlinkClickAndZeroErrors()
    {
        // Arrange
        var pres = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title("Navigation Slide")
                .AddTextBox("External Link", 0.8, 1.5, 4.0, 0.5, tb => tb.Hyperlink("https://example.com/docs"))
                .AddShape(ShapeKind.RoundedRectangle, 0.8, 2.2, 3.2, 0.6, sh => sh
                    .Fill(DocumentFluentPalette.BrandPrimary)
                    .Text("Next Slide")
                    .LinkToSlide(2))
                .AddRichTextBox(0.8, 3.1, 8.0, 1.5, rt => rt
                    .AddParagraph(p => p
                        .AddText("Read ")
                        .AddRun("Reference", r => r.Bold().Hyperlink("https://example.com/ref"))
                        .AddText(" or ")
                        .AddRun("Jump to Slide 2", r => r.LinkToSlide(2)))))
            .AddSlide(s => s
                .Title("Destination Slide")
                .AddTextBox("Back to Slide 1", 0.8, 1.5, 3.0, 0.5, tb => tb.LinkToSlide(1)));

        // Act
        byte[] bytes = pres.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Presentation);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        List<XElement> slide1Links = xmlParts["ppt/slides/slide1.xml"].Descendants(A + "hlinkClick").ToList();
        Assert.IsTrue(slide1Links.Count >= 4);
        Assert.IsTrue(slide1Links.Any(h => h.Attribute("action")?.Value == "ppaction://hlinksldjump"));

        List<XElement> rels = xmlParts["ppt/slides/_rels/slide1.xml.rels"].Descendants()
            .Where(e => e.Name.LocalName == "Relationship")
            .ToList();
        Assert.IsTrue(rels.Any(r => r.Attribute("Target")?.Value == "slide2.xml" && r.Attribute("TargetMode") is null));
        Assert.IsTrue(rels.Any(r => r.Attribute("Target")?.Value == "https://example.com/docs" && r.Attribute("TargetMode")?.Value == "External"));
        Assert.IsTrue(rels.Any(r => r.Attribute("Target")?.Value == "https://example.com/ref" && r.Attribute("TargetMode")?.Value == "External"));
    }

    /// <summary>
    /// 測試 RichTextBox、Badge 與四象限方向連接線 (Connector flipH/flipV 與 tailEnd) 應通過 Office 2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_RichTextBoxBadgesAndAllDirectionConnectors_When_ValidatingWithOpenXmlSdk_Then_EmitsValidGeometryAndZeroErrors()
    {
        // Arrange
        var pres = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Architecture Diagram").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("Flow & Callouts")
                .AddBadge("PHASE 1", 0.8, 1.4, 1.6, 0.36)
                .AddBadge("LIVE", 2.6, 1.4, 1.2, 0.36, DocumentFluentPalette.SemanticSuccessTint, DocumentFluentPalette.SemanticSuccess)
                .AddRichTextBox(0.8, 2.0, 5.5, 2.5, rt => rt
                    .Fill(DocumentFluentPalette.SurfaceCard)
                    .Border(DocumentFluentPalette.StrokeSubtle, 1.0)
                    .VerticalAlign(VerticalAlignment.Middle)
                    .AddParagraph(p => p
                        .SpaceAfterPt(6)
                        .LineSpacing(1.2)
                        .AddRun("Summary: ", r => r.Bold().Color(DocumentFluentPalette.BrandPrimary))
                        .AddRun("Deterministic multi-run layout.", r => r.Italic()))
                    .AddParagraph(p => p
                        .Bullet()
                        .AddRun("Zero native deps")))
                .AddConnector(6.8, 2.0, 9.5, 3.0, DocumentFluentPalette.BrandPrimary, 1.5, endArrow: true)
                .AddConnector(9.5, 3.2, 6.8, 4.2, DocumentFluentPalette.BrandAccent, 2.0, endArrow: true)
                .AddConnector(6.8, 5.5, 9.5, 4.5, DocumentFluentPalette.SemanticWarning, 1.5, endArrow: false)
                .AddConnector(9.5, 5.8, 6.8, 4.8, DocumentFluentPalette.SemanticDanger, 1.5, endArrow: true));

        // Act
        byte[] bytes = pres.ToBytes();
        using var ms = new MemoryStream(bytes);
        OoxmlValidationReport morionReport = MorionDocument.Validate(ms, OoxmlDocumentKind.Presentation);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Presentation);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

        // Assert
        Assert.IsTrue(morionReport.IsValid, string.Join("; ", morionReport.Issues));
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));

        List<XElement> connectors = xmlParts["ppt/slides/slide1.xml"].Descendants(P + "cxnSp").ToList();
        Assert.AreEqual(4, connectors.Count);
        Assert.IsNull(connectors[0].Descendants(A + "xfrm").Single().Attribute("flipH"));
        Assert.IsNull(connectors[0].Descendants(A + "xfrm").Single().Attribute("flipV"));
        Assert.AreEqual("1", connectors[1].Descendants(A + "xfrm").Single().Attribute("flipH")?.Value);
        Assert.IsNull(connectors[1].Descendants(A + "xfrm").Single().Attribute("flipV"));
        Assert.AreEqual("1", connectors[2].Descendants(A + "xfrm").Single().Attribute("flipV")?.Value);
        Assert.IsNull(connectors[2].Descendants(A + "tailEnd").FirstOrDefault());
        Assert.AreEqual("1", connectors[3].Descendants(A + "xfrm").Single().Attribute("flipH")?.Value);
        Assert.AreEqual("1", connectors[3].Descendants(A + "xfrm").Single().Attribute("flipV")?.Value);
        Assert.AreEqual("triangle", connectors[3].Descendants(A + "tailEnd").Single().Attribute("type")?.Value);
    }

    /// <summary>
    /// 測試 LinkToSlide 指向超出總投影片數量之目標頁時應擲出 ArgumentOutOfRangeException 避免產生損壞關聯。
    /// </summary>
    [TestMethod]
    public void Given_LinkToSlideOutOfRange_When_BuildingPresentation_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var pres = MorionDocument.CreatePresentation()
            .AddSlide(s => s.AddTextBox("Broken Jump", 1.0, 1.0, 2.0, 0.5, tb => tb.LinkToSlide(5)));

        // Act & Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => pres.ToBytes());
    }

    private static Dictionary<string, XDocument> ReadAllXmlParts(byte[] packageBytes)
    {
        var result = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        using var ms = new MemoryStream(packageBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = entry.Open();
                result[entry.FullName.Replace('\\', '/')] = OoxmlXmlSecurity.LoadSecureXDocument(s);
            }
        }

        return result;
    }
}
