using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Presentation;
using Morion.Document.Styling;
using Morion.Document.Templates;

namespace Morion.Document.Presentation.StandaloneTests;

/// <summary>
/// 驗證 <c>Morion.Document.Presentation</c> 語意投影片回歸修正（<c>CoverSlideSpec</c> / <c>SectionSlideSpec</c> 頁尾與頁碼）、
/// <see cref="MorionPresentation"/> 門面、幾何目錄零配置熱路徑與範本編輯器之正反面測試。
/// </summary>
[TestClass]
public sealed class PresentationStandaloneComprehensiveFeatureTests
{
    /// <summary>
    /// 測試 <see cref="SectionSlideSpec"/> 與 <see cref="CoverSlideSpec"/> 設定 <c>Footer</c>、<c>MetaText</c> 與 <c>ShowSlideNumber</c> 時應實際輸出頁尾與頁碼（正面回歸測試）
    /// </summary>
    [TestMethod]
    public void Given_CoverAndSectionSlideSpecsWithFooterAndSlideNumber_When_RenderedAndReadBack_Then_PreservesFooterMetaTextAndSlideNumber()
    {
        // Arrange
        var coverSpec = new CoverSlideSpec
        {
            Title = "Q4 Executive Briefing",
            MetaText = "Prepared by Architecture Team",
            Footer = "Confidential Cover Footer",
            ShowSlideNumber = true
        };
        var sectionSpec = new SectionSlideSpec
        {
            Title = "Financial Deep Dive",
            SectionLabel = "PART 01",
            Footer = "Section Footer Token",
            ShowSlideNumber = true
        };

        // Act
        byte[] pptx = MorionPresentation.Create()
            .AddCoverSlide(coverSpec)
            .AddSectionSlide(sectionSpec)
            .ToBytes();
        PresentationReadDocument read = MorionPresentation.Read(pptx);
        string slide1Text = read.Slides[0].PlainText;

        using var zip = new ZipArchive(new MemoryStream(pptx), ZipArchiveMode.Read);
        using var s1Reader = new StreamReader(zip.GetEntry("ppt/slides/slide1.xml")!.Open());
        string slide1Xml = s1Reader.ReadToEnd();
        using var s2Reader = new StreamReader(zip.GetEntry("ppt/slides/slide2.xml")!.Open());
        string slide2Xml = s2Reader.ReadToEnd();

        // Assert
        Assert.AreEqual(2, read.Slides.Count);
        StringAssert.Contains(slide1Text, "Prepared by Architecture Team");
        StringAssert.Contains(slide1Xml, "Confidential Cover Footer");
        StringAssert.Contains(slide1Xml, "<a:t>1</a:t>");
        StringAssert.Contains(slide2Xml, "Section Footer Token");
        StringAssert.Contains(slide2Xml, "<a:t>2</a:t>");
    }

    /// <summary>
    /// 測試 <see cref="DrawingPresetGeometryCatalog.IsValidPreset"/> 查詢合法 ECMA-376 預設幾何名稱時應回傳 true 且暖機後維持 0 B 配置（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_ValidEcmaPresetGeometryName_When_IsValidPresetAfterWarmup_Then_ReturnsTrueWithZeroAllocation()
    {
        // Arrange
        _ = DrawingPresetGeometryCatalog.IsValidPreset("roundRect");

        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        bool valid = DrawingPresetGeometryCatalog.IsValidPreset("roundRect");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.IsTrue(valid);
        Assert.AreEqual(0L, allocated, "DrawingPresetGeometryCatalog.IsValidPreset 熱路徑於暖機後必須為 0 B 配置。");
    }

    /// <summary>
    /// 測試 <see cref="DrawingPresetGeometryCatalog.IsValidPreset"/> 面對未知或空白幾何名稱時應回傳 false 且維持 0 B 配置（反面測試）
    /// </summary>
    [TestMethod]
    [DataRow("")]
    [DataRow("nonExistentGeometry999")]
    public void Given_InvalidGeometryPresetName_When_IsValidPreset_Then_ReturnsFalseWithZeroAllocation(string invalidName)
    {
        // Arrange
        _ = DrawingPresetGeometryCatalog.IsValidPreset(invalidName);

        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        bool valid = DrawingPresetGeometryCatalog.IsValidPreset(invalidName);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.IsFalse(valid);
        Assert.AreEqual(0L, allocated);
    }

    /// <summary>
    /// 測試 <see cref="MorionPresentation"/> 建立空白範本、合併、同步與非同步匯出 HTML / C# 以及 <see cref="PresentationSlideInspector"/> 檢查（正面測試）
    /// </summary>
    [TestMethod]
    public async Task Given_TwoPresentations_When_MergedInspectedAndExportedViaMorionPresentation_Then_ProducesValidDeckHtmlAndCSharp()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"morion-ppt-cov-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string ppt1 = Path.Combine(tempDir, "deck1.pptx");
        string ppt2 = Path.Combine(tempDir, "deck2.pptx");
        string mergedSync = Path.Combine(tempDir, "merged-sync.pptx");
        string mergedAsync = Path.Combine(tempDir, "merged-async.pptx");
        string htmlSync = Path.Combine(tempDir, "deck-sync.html");
        string htmlAsync = Path.Combine(tempDir, "deck-async.html");
        string csSync = Path.Combine(tempDir, "deck-sync.cs");
        string csAsync = Path.Combine(tempDir, "deck-async.cs");
        string sldxPath = Path.Combine(tempDir, "slide1.sldx");

        MorionPresentation.Create()
            .AddSlide(s => s.BackgroundColor("1E3A8A").AddTextBox("Deck One", 1.0, 1.0, 6.0, 1.2, tb => tb.Color("FFFFFF").Bold()))
            .Save(ppt1);
        MorionPresentation.Create()
            .AddSlide(s =>
            {
                s.WithWatermark("DRAFT", null);
                s.AddShape(ShapeKind.RoundedRectangle, 1.0, 1.0, 2.0, 1.0, sh => sh.Fill("2563EB"));
                s.AddTextBox("DeckTwoToken", 1.0, 2.5, 4.0, 1.0, _ => { });
            })
            .Save(ppt2);

        try
        {
            // Act
            byte[] blank = MorionPresentation.CreateBlankTemplate().ToBytes();
            byte[] inMemMerged = MorionPresentation.Merge([File.ReadAllBytes(ppt1), File.ReadAllBytes(ppt2)]);
            MorionPresentation.MergeToFile([ppt1, ppt2], mergedSync);
            await MorionPresentation.MergeToFileAsync([ppt1, ppt2], mergedAsync);
            MorionPresentation.SaveAsHtml(mergedSync, htmlSync);
            await MorionPresentation.SaveAsHtmlAsync(mergedAsync, htmlAsync);
            var cs1 = MorionPresentation.SaveAsCSharp(mergedSync, csSync);
            var cs2 = await MorionPresentation.SaveAsCSharpAsync(mergedAsync, csAsync);
            SingleSlidePackageCodec.ExportSlideToFile(mergedSync, 1, sldxPath);
            var inspection = PresentationSlideInspector.InspectPresentationSlides(inMemMerged);

            // Assert
            Assert.IsTrue(blank.Length > 500);
            Assert.AreEqual(2, MorionPresentation.Read(inMemMerged).Slides.Count);
            Assert.AreEqual(2, inspection.SlideCount);
            StringAssert.Contains(File.ReadAllText(htmlSync), "Deck One");
            StringAssert.Contains(File.ReadAllText(htmlAsync), "DeckTwoToken");
            Assert.IsTrue(File.Exists(csSync) && cs1.Code.Length > 50);
            Assert.IsTrue(File.Exists(csAsync) && cs2.Code.Length > 50);
            Assert.IsTrue(File.Exists(sldxPath));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 測試 <see cref="PresentationTemplateEditor"/> 的 <c>ReplaceAll</c>、<c>ReplaceAllOnSlide</c>、<c>AddSection</c> 與 <c>RemoveSection</c>（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithPlaceholders_When_EditedWithReplaceAllAndSections_Then_UpdatesTargetSlidesAndSections()
    {
        // Arrange
        byte[] source = MorionPresentation.Create()
            .AddSlide(s => s.AddTextBox("{{Company}} Slide1 {{Tag}}", 1, 1, 5, 1, _ => { }))
            .AddSlide(s => s.AddTextBox("{{Company}} Slide2 {{Tag}}", 1, 1, 5, 1, _ => { }))
            .ToBytes();
        var globalMap = new Dictionary<string, string> { ["{{Company}}"] = "MorionCorp" };
        var slide2Map = new Dictionary<string, string> { ["{{Tag}}"] = "OnlySlide2" };

        // Act
        byte[] edited = MorionPresentation.Edit(source)
            .ReplaceAll(globalMap)
            .ReplaceAllOnSlide(2, slide2Map)
            .AddSection("IntroSection", [1])
            .AddSection("TempSection", [2])
            .RemoveSection("TempSection")
            .ToBytes();
        PresentationReadDocument read = MorionPresentation.Read(edited);

        // Assert
        StringAssert.Contains(read.Slides[0].PlainText, "MorionCorp Slide1 {{Tag}}");
        StringAssert.Contains(read.Slides[1].PlainText, "MorionCorp Slide2 OnlySlide2");
        Assert.AreEqual(1, read.Sections.Count);
        Assert.AreEqual("IntroSection", read.Sections[0].Name);
    }

    /// <summary>
    /// 測試 <see cref="MorionPresentation.OpenTemplate(string)"/> 傳入含巨集 <c>.pptm</c> 路徑或越界投影片索引時應拋出例外（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_MacroPptmPathOrInvalidSlideIndex_When_MorionPresentationOpenedOrDeleted_Then_ThrowsExpectedException()
    {
        // Arrange
        string macroPath = Path.Combine(Path.GetTempPath(), $"unsafe-{Guid.NewGuid():N}.pptm");
        byte[] validDeck = MorionPresentation.Create().AddSlide(s => s.AddTextBox("S1", 1, 1, 3, 1, _ => { })).ToBytes();

        // Act & Assert
        Assert.ThrowsException<NotSupportedException>(() => MorionPresentation.OpenTemplate(macroPath));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => MorionPresentation.Edit(validDeck).DeleteSlide(99));
    }
}
