using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Diagrams;
using Morion.Document.Export;
using Morion.Document.Merge;
using Morion.Document.Presentation;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PresentationOoxmlCompanionPartsTests
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    private static readonly string[] QuarterCategories = ["Q1", "Q2", "Q3", "Q4"];
    private static readonly string[] OfPieCategories = ["Enterprise", "MidMarket", "SMB", "Partner", "Other"];
    private static readonly double[] SeriesA = [110.0, 138.0, 152.0, 189.0];
    private static readonly double[] SeriesB = [82.0, 95.0, 121.0, 144.0];
    private static readonly double[] SeriesC = [64.0, 79.0, 96.0, 118.0];
    private static readonly double[] OfPieValues = [48.0, 27.0, 13.0, 8.0, 4.0];
    private static readonly byte[] FakeVbaPayload = [0xD0, 0xCF, 0x11, 0xE0];

    private static readonly DrawingCustomDashStop[] CustomDashStops =
    [
        new DrawingCustomDashStop(400.0, 200.0),
        new DrawingCustomDashStop(150.0, 150.0)
    ];

    private static readonly SlideTransitionKind[] AllOffice2010P14Transitions =
    [
        SlideTransitionKind.Vortex, SlideTransitionKind.Switch, SlideTransitionKind.Flip, SlideTransitionKind.Ripple,
        SlideTransitionKind.Honeycomb, SlideTransitionKind.Prism, SlideTransitionKind.Doors, SlideTransitionKind.Window,
        SlideTransitionKind.Ferris, SlideTransitionKind.Conveyor, SlideTransitionKind.Rotate, SlideTransitionKind.Glitter,
        SlideTransitionKind.Warp, SlideTransitionKind.Flythrough, SlideTransitionKind.Flash, SlideTransitionKind.Shred,
        SlideTransitionKind.Reveal, SlideTransitionKind.WheelReverse, SlideTransitionKind.Gallery, SlideTransitionKind.Pan
    ];

    private static readonly (SlideTransitionKind Kind, string ExpectedPreset)[] AllOffice2013P15Transitions =
    [
        (SlideTransitionKind.FallOver, "fallOver"), (SlideTransitionKind.Drape, "drape"),
        (SlideTransitionKind.Curtains, "curtains"), (SlideTransitionKind.Wind, "wind"),
        (SlideTransitionKind.Prestige, "prestige"), (SlideTransitionKind.Fracture, "fracture"),
        (SlideTransitionKind.Crush, "crush"), (SlideTransitionKind.PeelOff, "peelOff"),
        (SlideTransitionKind.PageCurlDouble, "pageCurlDouble"), (SlideTransitionKind.PageCurlSingle, "pageCurlSingle"),
        (SlideTransitionKind.Airplane, "airplane"), (SlideTransitionKind.Origami, "origami")
    ];

    #region PhotoAlbum (p:photoAlbum)

    /// <summary>
    /// 測試設定 p:photoAlbum（黑白、顯示標題、版面與邊框樣式）後，PresentationReader 能完整讀回且通過 Office 2021 與 Microsoft 365 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_PhotoAlbumOptions_When_BuildingAndReadingPresentation_Then_RoundTripsLayoutFrameFlagsAndPassesSdkValidation()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithPhotoAlbum(a => a.BlackWhite(true).ShowCaptions(true).Layout(PhotoAlbumLayout.FourPicturesWithTitle).Frame(PhotoAlbumFrameShape.Style6))
            .AddSlide(s => s.Title("Photo Album Cover"))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);

        // Assert
        AssertSdkValidBothVersions(pptx);
        Assert.IsNotNull(dom.PhotoAlbum);
        Assert.IsTrue(dom.PhotoAlbum.BlackWhite);
        Assert.IsTrue(dom.PhotoAlbum.ShowCaptions);
        Assert.AreEqual(PhotoAlbumLayout.FourPicturesWithTitle, dom.PhotoAlbum.Layout);
        Assert.AreEqual(PhotoAlbumFrameShape.Style6, dom.PhotoAlbum.Frame);
    }

    /// <summary>
    /// 測試當 PhotoAlbumLayout 傳入未定義之列舉值時，應拋出 ArgumentOutOfRangeException（邊界反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_InvalidPhotoAlbumLayout_When_SettingLayout_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var options = new PresentationPhotoAlbumOptions();
        var invalidLayout = (PhotoAlbumLayout)999;

        // Act
        Action act = () => options.Layout(invalidLayout);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    #endregion

    #region SmartTags & CustomData (p:custDataLst / CustomXmlPart)

    /// <summary>
    /// 測試於簡報與投影片層級同時附加 SmartTags、原始 CustomXmlPart 與 UserDefinedTags 時，能共存於 p:custDataLst、完整讀回並通過雙版本 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_PresentationAndSlideSmartTagsAndCustomData_When_BuildingAndReadingDeck_Then_RoundTripsCoexistingWithTagsAndPassesSdkValidation()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddTag("DECK_ENV", "PROD")
            .AddSmartTag("classification", "Confidential", "urn:corp:security")
            .AddCustomDataXml("<metadata xmlns=\"urn:corp:deck\"><owner>Finance</owner></metadata>")
            .AddSlide(s => s
                .Title("Tagged Slide")
                .AddTag("SLIDE_ROLE", "SUMMARY")
                .AddSmartTag("kpi_code", "ARR_Q4", "urn:corp:kpi")
                .AddCustomDataXml("<slideMeta xmlns=\"urn:corp:slide\"><approved>true</approved></slideMeta>"))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);

        // Assert
        AssertSdkValidBothVersions(pptx);
        Assert.IsTrue(PackageContainsPart(pptx, "customXml/item1.xml"));
        Assert.IsTrue(PackageContainsPart(pptx, "customXml/item4.xml"));
        Assert.AreEqual("PROD", dom.PresentationTags[0].Value);
        Assert.AreEqual("classification", dom.SmartTags![0].Name);
        Assert.AreEqual("Confidential", dom.SmartTags[0].Value);
        Assert.AreEqual("urn:corp:security", dom.SmartTags[0].NamespaceUri);
        Assert.AreEqual(2, dom.CustomDataParts!.Count);
        Assert.IsTrue(dom.CustomDataParts.Any(p => p.XmlContent.Contains("<owner>Finance</owner>", StringComparison.Ordinal)));

        PresentationReadSlide slide = dom.Slides[0];
        Assert.AreEqual("SUMMARY", slide.Tags[0].Value);
        Assert.AreEqual("kpi_code", slide.SmartTags![0].Name);
        Assert.AreEqual("ARR_Q4", slide.SmartTags[0].Value);
        Assert.AreEqual(2, slide.CustomDataParts!.Count);
        Assert.IsTrue(slide.CustomDataParts.Any(p => p.XmlContent.Contains("<approved>true</approved>", StringComparison.Ordinal)));
    }

    /// <summary>
    /// 測試當 AddCustomDataXml 傳入無效 XML 字串時，應立即拋出 XmlException（反面防禦測試）。
    /// </summary>
    [TestMethod]
    public void Given_MalformedCustomDataXml_When_AddingCustomDataXml_Then_ThrowsXmlException()
    {
        // Arrange
        PresentationBuilder builder = MorionDocument.CreatePresentation();

        // Act
        Action act = () => builder.AddCustomDataXml("<unclosed>");

        // Assert
        Assert.ThrowsException<XmlException>(act);
    }

    #endregion

    #region SlideSyncDataPart (16/16 PPT-Specific Parts)

    /// <summary>
    /// 測試透過 PresentationSlideBuilder.WithSlideSyncData 寫入離線 SlideSyncDataPart（p:sldSyncPr）時，能完整讀回並通過雙版本 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_SlideWithSyncData_When_BuildingAndReadingDeck_Then_EmitsSlideSyncDataPartAndRoundTripsWithZeroSdkErrors()
    {
        // Arrange
        var serverModUtc = new DateTime(2026, 4, 15, 9, 30, 0, DateTimeKind.Utc);
        var clientInsUtc = new DateTime(2026, 4, 16, 14, 45, 0, DateTimeKind.Utc);
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("Synced Slide").WithSlideSyncData("SLD-LIB-2026-0042", serverModUtc, clientInsUtc))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);

        // Assert
        AssertSdkValidBothVersions(pptx);
        Assert.IsTrue(PackageContainsPart(pptx, "ppt/slideSyncData/slideSyncData1.xml"));
        PresentationReadSlideSyncData? sync = dom.Slides[0].SlideSyncData;
        Assert.IsNotNull(sync);
        Assert.AreEqual("ppt/slideSyncData/slideSyncData1.xml", sync.PartPath);
        Assert.AreEqual("SLD-LIB-2026-0042", sync.ServerSlideId);
        Assert.AreEqual(serverModUtc, sync.ServerSlideModifiedTimeUtc);
        Assert.AreEqual(clientInsUtc, sync.ClientInsertedTimeUtc);
    }

    /// <summary>
    /// 測試透過 PresentationTemplateEditor.SetSlideSyncData 更新既有簡報之 SlideSyncDataPart，能寫入有效同步中繼資料且零 SDK 錯誤。
    /// </summary>
    [TestMethod]
    public void Given_ExistingDeck_When_TemplateEditorSetsSlideSyncData_Then_WritesSyncPartAndPassesSdkValidation()
    {
        // Arrange
        byte[] original = MorionDocument.CreatePresentation().AddSlide(s => s.Title("Editable Slide")).ToBytes();
        var modUtc = new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc);

        // Act
        byte[] updated = PresentationTemplateEditor.Open(original)
            .SetSlideSyncData(1, "LIB-SYNC-99", modUtc, modUtc.AddHours(2))
            .ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(updated);

        // Assert
        AssertSdkValidBothVersions(updated);
        Assert.IsNotNull(dom.Slides[0].SlideSyncData);
        Assert.AreEqual("LIB-SYNC-99", dom.Slides[0].SlideSyncData!.ServerSlideId);
        Assert.AreEqual(modUtc, dom.Slides[0].SlideSyncData!.ServerSlideModifiedTimeUtc);
    }

    /// <summary>
    /// 測試當 WithSlideSyncData 傳入空白 serverSlideId 時，應拋出 ArgumentException（邊界反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_WhitespaceServerSlideId_When_WithSlideSyncData_Then_ThrowsArgumentException()
    {
        // Arrange
        var slide = new PresentationSlideBuilder();

        // Act
        Action act = () => slide.WithSlideSyncData("   ");

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    #endregion

    #region Office 2010 p14:* & Office 2013 p15:prstTrans Transitions

    /// <summary>
    /// 測試全部 20 種 Office 2010 p14:* 轉場（含 18 種指定轉場與 gallery/pan）皆以 mc:AlternateContent 包裝並附帶 p:fade 回退、100% 讀寫一致且通過雙版本 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_AllOffice2010P14Transitions_When_BuildingAndReadingDeck_Then_WrapsInAlternateContentRoundTripsAllKindsAndPassesSdkValidation()
    {
        // Arrange
        PresentationBuilder builder = MorionDocument.CreatePresentation();
        foreach (SlideTransitionKind kind in AllOffice2010P14Transitions)
        {
            SlideTransitionKind captured = kind;
            builder.AddSlide(s => s
                .Title(captured.ToString())
                .WithTransition(captured, t =>
                {
                    t.Speed(SlideTransitionSpeed.Fast).DurationMs(750).AdvanceAfterMs(3000);
                    if (captured == SlideTransitionKind.Glitter) t.Pattern("diamond");
                    if (captured == SlideTransitionKind.Shred) t.Pattern("rectangle");
                    if (captured == SlideTransitionKind.WheelReverse) t.WheelSpokes(6);
                    if (captured == SlideTransitionKind.Flythrough) t.HasBounce(true);
                    if (captured == SlideTransitionKind.Reveal) t.ThroughBlack(true);
                }));
        }

        byte[] pptx = builder.ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        XDocument firstSlideXml = ReadPackageXml(pptx, "ppt/slides/slide1.xml");

        // Assert
        AssertSdkValidBothVersions(pptx);
        Assert.AreEqual(AllOffice2010P14Transitions.Length, dom.Slides.Count);
        XElement? alt = firstSlideXml.Root?.Element(Mc + "AlternateContent");
        Assert.IsNotNull(alt);
        Assert.AreEqual("p14", (string?)alt.Element(Mc + "Choice")?.Attribute("Requires"));
        Assert.IsNotNull(alt.Element(Mc + "Fallback")?.Element(P + "transition")?.Element(P + "fade"));

        for (int i = 0; i < AllOffice2010P14Transitions.Length; i++)
        {
            PresentationReadTransition? tr = dom.Slides[i].Transition;
            Assert.IsNotNull(tr, $"Slide {i + 1} missing transition.");
            Assert.AreEqual(AllOffice2010P14Transitions[i], tr.Kind, $"Slide {i + 1} transition mismatch.");
            Assert.AreEqual("p14", tr.ExtensionPrefix);
            Assert.AreEqual(750, tr.DurationMs);
            Assert.AreEqual(3000, tr.AdvanceAfterMs);
        }

        Assert.AreEqual("diamond", dom.Slides[11].Transition!.Pattern);
        Assert.AreEqual("rectangle", dom.Slides[15].Transition!.Pattern);
        Assert.AreEqual(6, dom.Slides[17].Transition!.WheelSpokes);
    }

    /// <summary>
    /// 測試全部 12 種 Office 2013 p15:prstTrans 轉場皆以 mc:AlternateContent（Requires="p15"）包裝、附帶 p:fade 回退、100% 讀寫一致且通過雙版本 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_AllOffice2013P15Transitions_When_BuildingAndReadingDeck_Then_WrapsInAlternateContentRoundTripsAllTwelveAndPassesSdkValidation()
    {
        // Arrange
        PresentationBuilder builder = MorionDocument.CreatePresentation();
        foreach ((SlideTransitionKind kind, _) in AllOffice2013P15Transitions)
        {
            SlideTransitionKind captured = kind;
            builder.AddSlide(s => s
                .Title(captured.ToString())
                .WithTransition(captured, t => t.Speed(SlideTransitionSpeed.Medium).DurationMs(900).InvertX(true).InvertY(false)));
        }

        byte[] pptx = builder.ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        XDocument firstSlideXml = ReadPackageXml(pptx, "ppt/slides/slide1.xml");

        // Assert
        AssertSdkValidBothVersions(pptx);
        Assert.AreEqual(AllOffice2013P15Transitions.Length, dom.Slides.Count);
        XElement? alt = firstSlideXml.Root?.Element(Mc + "AlternateContent");
        Assert.IsNotNull(alt);
        Assert.AreEqual("p15", (string?)alt.Element(Mc + "Choice")?.Attribute("Requires"));
        Assert.IsNotNull(alt.Element(Mc + "Fallback")?.Element(P + "transition")?.Element(P + "fade"));

        for (int i = 0; i < AllOffice2013P15Transitions.Length; i++)
        {
            PresentationReadTransition? tr = dom.Slides[i].Transition;
            Assert.IsNotNull(tr, $"Slide {i + 1} missing p15 transition.");
            Assert.AreEqual(AllOffice2013P15Transitions[i].Kind, tr.Kind);
            Assert.AreEqual(AllOffice2013P15Transitions[i].ExpectedPreset, tr.RawEffectName);
            Assert.AreEqual("p15", tr.ExtensionPrefix);
            Assert.AreEqual(900, tr.DurationMs);
        }
    }

    /// <summary>
    /// 測試含 p14 與 p15 轉場之簡報在 C# 匯出器能正確輸出列舉名稱，且經 PresentationMerger 關閉 KeepSlideTransitions 時能移除 mc:AlternateContent 轉場節點。
    /// </summary>
    [TestMethod]
    public void Given_DeckWithP14AndP15Transitions_When_ExportingCSharpAndMergingWithoutTransitions_Then_EmitsKindsAndStripsAlternateContent()
    {
        // Arrange
        byte[] deckA = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("Vortex Slide").WithTransition(SlideTransitionKind.Vortex, t => t.Speed(SlideTransitionSpeed.Fast)))
            .ToBytes();
        byte[] deckB = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("Origami Slide").WithTransition(SlideTransitionKind.Origami, t => t.Speed(SlideTransitionSpeed.Slow)))
            .ToBytes();
        byte[][] decks = [deckA, deckB];

        // Act
        DocumentCSharpExportResult csA = DocumentCSharpExporter.ConvertToCSharp(deckA);
        DocumentCSharpExportResult csB = DocumentCSharpExporter.ConvertToCSharp(deckB);
        byte[] mergedStripped = PresentationMerger.Merge(decks, new PresentationMergeOptions { KeepSlideTransitions = false });
        PresentationReadDocument mergedDom = MorionDocument.ReadPresentation(mergedStripped);

        // Assert
        StringAssert.Contains(csA.Code, "SlideTransitionKind.Vortex");
        StringAssert.Contains(csB.Code, "SlideTransitionKind.Origami");
        Assert.AreEqual(2, mergedDom.Slides.Count);
        Assert.IsNull(mergedDom.Slides[0].Transition);
        Assert.IsNull(mergedDom.Slides[1].Transition);
    }

    /// <summary>
    /// 測試當 WithTransition 傳入未定義之 SlideTransitionKind 時，應拋出 ArgumentOutOfRangeException（邊界反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_InvalidTransitionKind_When_WithTransition_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var slide = new PresentationSlideBuilder();
        var invalidKind = (SlideTransitionKind)999;

        // Act
        Action act = () => slide.WithTransition(invalidKind, _ => { });

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    #endregion

    #region Real ViewPropertiesPart (ppt/viewProps.xml)

    /// <summary>
    /// 測試真實 viewProps.xml（normalViewPr、slideViewPr、導線、notesViewPr、sorterViewPr、gridSpacing 與 lastView）寫入與讀回一致，且通過雙版本 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_FullViewPropertiesConfiguration_When_BuildingAndReadingDeck_Then_RoundTripsAllViewsGuidesGridAndPassesSdkValidation()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithViewProperties(vp => vp
                .LastView(PresentationViewKind.SlideSorterView)
                .ShowComments(false)
                .NormalView(20.5, 88.25, verticalBarState: PresentationSplitterBarState.Restored, horizontalBarState: PresentationSplitterBarState.Minimized)
                .SlideView(zoomPercent: 125, snapToGrid: false, snapToObjects: true, showGuides: true)
                .AddSlideGuide(isHorizontal: true, positionEighthPoints: 2160)
                .AddSlideGuide(isHorizontal: false, positionEighthPoints: 3840)
                .NotesView(zoomPercent: 90)
                .SorterView(zoomPercent: 75, showFormatting: false)
                .GridSpacingEmu(72008, 72008))
            .AddSlide(s => s.Title("View Props Slide"))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);

        // Assert
        AssertSdkValidBothVersions(pptx);
        PresentationReadViewProperties? vp = dom.ViewProperties;
        Assert.IsNotNull(vp);
        Assert.AreEqual(PresentationViewKind.SlideSorterView, vp.LastView);
        Assert.IsFalse(vp.ShowComments);
        Assert.AreEqual(20.5, vp.NormalRestoredLeftPercent!.Value, 0.01);
        Assert.AreEqual(88.25, vp.NormalRestoredTopPercent!.Value, 0.01);
        Assert.AreEqual(PresentationSplitterBarState.Restored, vp.NormalVerticalBarState);
        Assert.AreEqual(PresentationSplitterBarState.Minimized, vp.NormalHorizontalBarState);
        Assert.AreEqual(125, vp.SlideZoomPercent);
        Assert.AreEqual<bool?>(false, vp.SlideSnapToGrid);
        Assert.AreEqual<bool?>(true, vp.SlideSnapToObjects);
        Assert.AreEqual<bool?>(true, vp.SlideShowGuides);
        Assert.AreEqual(2, vp.SlideGuides.Count);
        Assert.IsTrue(vp.SlideGuides[0].IsHorizontal);
        Assert.AreEqual(2160, vp.SlideGuides[0].PositionEighthPoints);
        Assert.IsFalse(vp.SlideGuides[1].IsHorizontal);
        Assert.AreEqual(3840, vp.SlideGuides[1].PositionEighthPoints);
        Assert.AreEqual(90, vp.NotesZoomPercent);
        Assert.AreEqual(75, vp.SorterZoomPercent);
        Assert.AreEqual<bool?>(false, vp.SorterShowFormatting);
        Assert.AreEqual(72008L, vp.GridSpacingCxEmu);
        Assert.AreEqual(72008L, vp.GridSpacingCyEmu);
    }

    /// <summary>
    /// 測試透過 PresentationTemplateEditor.SetViewProperties 更新既有簡報之 viewProps.xml 後能正確讀回且通過 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_ExistingDeck_When_TemplateEditorSetsViewProperties_Then_UpdatesViewPropsPartAndPassesSdkValidation()
    {
        // Arrange
        byte[] original = MorionDocument.CreatePresentation().AddSlide(s => s.Title("Base Deck")).ToBytes();

        // Act
        byte[] updated = PresentationTemplateEditor.Open(original)
            .SetViewProperties(vp => vp.LastView(PresentationViewKind.OutlineView).SlideView(zoomPercent: 150).GridSpacingInches(0.25, 0.25))
            .ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(updated);

        // Assert
        AssertSdkValidBothVersions(updated);
        Assert.IsNotNull(dom.ViewProperties);
        Assert.AreEqual(PresentationViewKind.OutlineView, dom.ViewProperties.LastView);
        Assert.AreEqual(150, dom.ViewProperties.SlideZoomPercent);
        Assert.AreEqual(OoxmlUnits.InchesToEmu(0.25), dom.ViewProperties.GridSpacingCxEmu);
    }

    /// <summary>
    /// 測試當 SlideView 縮放比例超出 10..400 有效範圍時，應拋出 ArgumentOutOfRangeException（邊界反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_OutOfRangeZoomPercent_When_ConfiguringSlideView_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var vp = new PresentationViewPropertiesBuilder();

        // Act
        Action act = () => vp.SlideView(zoomPercent: 500);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    #endregion

    #region ThumbnailPart (OoxmlThumbnailCodec)

    /// <summary>
    /// 測試透過 PresentationBuilder.WithThumbnail 內嵌 PNG 縮圖時，能正確建立 docProps/thumbnail.png 並透過 PresentationReader 完整讀回位元組且通過雙版本 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_PngThumbnail_When_BuildingAndReadingDeck_Then_EmbedsThumbnailPartAndRoundTripsBytesWithZeroSdkErrors()
    {
        // Arrange
        byte[] pngThumb = OoxmlTestFixtures.CreateDeterministicPng(48, 27);
        byte[] pptx = MorionDocument.CreatePresentation().WithThumbnail(pngThumb).AddSlide(s => s.Title("Thumbnail Deck")).ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);

        // Assert
        AssertSdkValidBothVersions(pptx);
        Assert.IsTrue(PackageContainsPart(pptx, "docProps/thumbnail.png"));
        Assert.IsNotNull(dom.ThumbnailBytes);
        CollectionAssert.AreEqual(pngThumb, dom.ThumbnailBytes);
    }

    /// <summary>
    /// 測試透過 PresentationTemplateEditor.SetThumbnail 將既有 PNG 縮圖替換為 JPEG 縮圖時，會移除舊 PNG 部件、更新關聯目標並通過 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_DeckWithPngThumbnail_When_TemplateEditorReplacesWithJpegThumbnail_Then_ReplacesPartAndUpdatesRelationship()
    {
        // Arrange
        byte[] pngThumb = OoxmlTestFixtures.CreateDeterministicPng(32, 18);
        byte[] jpegThumb = OoxmlTestFixtures.CreateMinimalJpegHeader(320, 180);
        byte[] original = MorionDocument.CreatePresentation().WithThumbnail(pngThumb).AddSlide(s => s.Title("Thumb Replace")).ToBytes();

        // Act
        byte[] replaced = PresentationTemplateEditor.Open(original).SetThumbnail(jpegThumb).ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(replaced);

        // Assert
        AssertSdkValidBothVersions(replaced);
        Assert.IsFalse(PackageContainsPart(replaced, "docProps/thumbnail.png"));
        Assert.IsTrue(PackageContainsPart(replaced, "docProps/thumbnail.jpeg"));
        Assert.IsNotNull(dom.ThumbnailBytes);
        CollectionAssert.AreEqual(jpegThumb, dom.ThumbnailBytes);
    }

    /// <summary>
    /// 測試當 WithThumbnail 傳入空陣列時，應拋出 ArgumentException（邊界反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_EmptyThumbnailBytes_When_WithThumbnail_Then_ThrowsArgumentException()
    {
        // Arrange
        PresentationBuilder builder = MorionDocument.CreatePresentation();

        // Act
        Action act = () => builder.WithThumbnail(Array.Empty<byte>());

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    #endregion

    #region Chart Engine V3 on Slides (3D / Surface / OfPie + ChartStylePart / ChartColorStylePart / ChartDrawingPart)

    /// <summary>
    /// 測試投影片掛載 Column3D（含 3D 視角、PivotSource、ChartStylePart、ChartColorStylePart、ChartDrawingPart）、Surface3D 與 PieOfPie 圖表時，能完整讀回所有輔助部件並通過雙版本 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_ThreeDSurfaceAndOfPieChartsWithStyleAndDrawingParts_When_BuildingAndReadingDeck_Then_EmitsAllCompanionPartsRoundTripsV3MetadataAndPassesSdkValidation()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title("3D Column + Style + UserShapes")
                .AddChart(c => c
                    .Type(ChartType.Column3D)
                    .Title("3D Regional ARR")
                    .Categories(QuarterCategories)
                    .AddSeries("North", SeriesA, "#0F6CBD")
                    .AddSeries("EMEA", SeriesB, "#038387")
                    .With3DView(rotX: 20, rotY: 35, perspective: 40, rightAngleAxes: false)
                    .WithPivotSource("[Book1.xlsx]PivotSheet!PivotTable1", formatId: 3)
                    .WithDefaultStyleParts(true)
                    .AddUserShape(new ChartUserShapeModel
                    {
                        FromX = 0.15, FromY = 0.10, ToX = 0.45, ToY = 0.28,
                        Text = "Peak Q4", FillHex = "#EFF6FF", StrokeHex = "#0F6CBD"
                    }),
                    0.7, 1.4, 11.8, 5.4))
            .AddSlide(s => s
                .Title("Surface3D & PieOfPie")
                .AddChart(c => c
                    .Type(ChartType.Surface3D).Title("Yield Surface").Categories(QuarterCategories)
                    .AddSeries("Low", SeriesC).AddSeries("Mid", SeriesB).AddSeries("High", SeriesA)
                    .With3DView(25, 30, 25, true),
                    0.6, 1.4, 5.8, 5.2)
                .AddChart(c => c
                    .Type(ChartType.PieOfPie).Title("Segment Breakdown").Categories(OfPieCategories)
                    .AddSeries("Share", OfPieValues).WithOfPieSplitPosition(2.0),
                    6.8, 1.4, 5.8, 5.2))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);

        // Assert
        AssertSdkValidBothVersions(pptx);
        Assert.IsTrue(PackageContainsPart(pptx, "ppt/charts/style1.xml"));
        Assert.IsTrue(PackageContainsPart(pptx, "ppt/charts/colors1.xml"));
        Assert.IsTrue(PackageContainsPart(pptx, "ppt/drawings/chartDrawing1.xml"));

        PresentationReadChart col3d = dom.Slides[0].Charts[0];
        Assert.AreEqual(ChartType.Column3D, col3d.ChartData!.ChartType);
        Assert.AreEqual(20, col3d.ChartData.View3D!.RotX);
        Assert.AreEqual(35, col3d.ChartData.View3D.RotY);
        Assert.AreEqual(40, col3d.ChartData.View3D.Perspective);
        Assert.IsFalse(col3d.ChartData.View3D.RightAngleAxes);
        Assert.AreEqual("[Book1.xlsx]PivotSheet!PivotTable1", col3d.ChartData.PivotSourceName);
        Assert.AreEqual(3u, col3d.ChartData.PivotSourceFormatId);
        Assert.AreEqual("ppt/charts/style1.xml", col3d.StyleParts!.StylePartPath);
        Assert.AreEqual("ppt/charts/colors1.xml", col3d.StyleParts.ColorStylePartPath);
        Assert.AreEqual("ppt/drawings/chartDrawing1.xml", col3d.StyleParts.DrawingPartPath);
        Assert.AreEqual(1, col3d.StyleParts.UserShapes.Count);
        Assert.AreEqual("Peak Q4", col3d.StyleParts.UserShapes[0].Text);

        Assert.AreEqual(ChartType.Surface3D, dom.Slides[1].Charts[0].ChartData!.ChartType);
        Assert.IsTrue(dom.Slides[1].Charts[0].ChartData!.HasFloor);
        Assert.AreEqual(ChartType.PieOfPie, dom.Slides[1].Charts[1].ChartData!.ChartType);
        Assert.AreEqual(2.0, dom.Slides[1].Charts[1].ChartData!.OfPieSplitPosition);
    }

    #endregion

    #region Presentation-Level p:* Completeness (Flags, Kinsoku, ModifyVerifier, p:hf)

    /// <summary>
    /// 測試簡報層級屬性旗標、p:kinsoku、SHA-512 p:modifyVerifier 寫入保護雜湊驗證與全母片/版面/投影片頁首頁尾（p:hf），能完整讀回且通過雙版本 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_PresentationFlagsKinsokuModifyVerifierAndHeaderFooter_When_BuildingAndReadingDeck_Then_VerifiesPasswordRoundTripsAllMetadataAndPassesSdkValidation()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithPresentationFlags(f => f
                .FirstSlideNumber(5).ShowSpecialPlaceholdersOnTitleSlide(false).RightToLeft(true)
                .StrictFirstAndLastChars(false).SaveSubsetFonts(true).AutoCompressPictures(false)
                .EmbedTrueTypeFonts(true).RemovePersonalInfoOnSave(true))
            .WithKinsoku("zh-TW", "!),.:;?]}", "([{")
            .WithWriteProtectionPassword("Morion!Secret2026", spinCount: 2000)
            .WithHeaderFooter(hf => hf.Header(true, "Morion Corp").Footer(true, "Confidential 2026").SlideNumber(true).DateTime(true, "2026-06-01"))
            .WithHandoutMaster(include: true, headerText: "Handout Header", footerText: "Handout Footer")
            .AddSlide(s => s
                .Title("Protected Slide")
                .WithSpeakerNotes("Board review notes.")
                .WithHeaderFooter(hf => hf.Footer(true, "Slide Footer Text").DateTime(true, "2026-06-01").SlideNumber(true)))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);

        // Assert
        AssertSdkValidBothVersions(pptx);
        Assert.AreEqual(5, dom.PresentationFlags!.FirstSlideNumber);
        Assert.IsFalse(dom.PresentationFlags.ShowSpecialPlaceholdersOnTitleSlide);
        Assert.IsTrue(dom.PresentationFlags.RightToLeft);
        Assert.IsFalse(dom.PresentationFlags.StrictFirstAndLastChars);
        Assert.IsTrue(dom.PresentationFlags.SaveSubsetFonts);
        Assert.IsFalse(dom.PresentationFlags.AutoCompressPictures);
        Assert.IsTrue(dom.PresentationFlags.EmbedTrueTypeFonts);
        Assert.IsTrue(dom.PresentationFlags.RemovePersonalInfoOnSave);

        Assert.AreEqual("zh-TW", dom.Kinsoku!.Language);
        Assert.AreEqual("!),.:;?]}", dom.Kinsoku.InvalidStartChars);
        Assert.AreEqual("([{", dom.Kinsoku.InvalidEndChars);

        Assert.AreEqual("SHA-512", dom.ModifyVerifier!.AlgorithmName);
        Assert.AreEqual(2000, dom.ModifyVerifier.SpinCount);
        Assert.IsTrue(dom.ModifyVerifier.VerifyPassword("Morion!Secret2026"));
        Assert.IsFalse(dom.ModifyVerifier.VerifyPassword("WrongPassword"));

        Assert.IsTrue(dom.HeaderFooterConfig!.ShowHeader);
        Assert.IsTrue(dom.HeaderFooterConfig.ShowFooter);
        Assert.IsNotNull(dom.Layouts[0].HeaderFooter);
        Assert.IsNotNull(dom.NotesMaster?.HeaderFooter);
        Assert.IsNotNull(dom.HandoutMaster?.HeaderFooter);
        Assert.IsTrue(dom.Slides[0].Shapes.Any(sh => sh.PlaceholderType == "ftr" && sh.Text == "Slide Footer Text"));
        Assert.IsTrue(dom.Slides[0].Shapes.Any(sh => sh.PlaceholderType == "dt" && sh.Text == "2026-06-01"));
        Assert.IsTrue(dom.Slides[0].Shapes.Any(sh => sh.PlaceholderType == "sldNum"));
    }

    /// <summary>
    /// 測試當 WithWriteProtectionPassword 傳入空密碼字串時，應拋出 ArgumentException（邊界反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_EmptyWriteProtectionPassword_When_WithWriteProtectionPassword_Then_ThrowsArgumentException()
    {
        // Arrange
        PresentationBuilder builder = MorionDocument.CreatePresentation();

        // Act
        Action act = () => builder.WithWriteProtectionPassword(string.Empty);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    #endregion

    #region DrawingML a:* Completeness & Theme ObjectDefaults / ExtraClrSchemeLst

    /// <summary>
    /// 測試完整 DrawingML a:* 擴充屬性（a:tile、影像色彩轉換、a:innerShdw/a:prstShdw/a:reflection、複合線段與自訂虛線、全鎖定旗標、a:bodyPr 多欄與旋轉、a:tabLst、a:highlight/cap/spc/uLn/uFill 與表格對角框線），全部 100% 讀寫一致且通過雙版本 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_AllDrawingMlCompanionPartsFeatures_When_BuildingAndReadingDeck_Then_RoundTripsEveryDrawingPropertyAndPassesSdkValidation()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(32, 24);
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title("DrawingML Completeness")
                .AddImage(png, 0.5, 1.3, 3.0, 2.0, img => img
                    .Tile(t => t.OffsetInches(0.1, 0.2).ScalePercent(50.0, 75.0).Flip(DrawingTileFlipMode.HorizontalAndVertical).Alignment(DrawingRectangleAlignment.Center))
                    .ColorTransforms(ct => ct.BiLevel(45.0).Grayscale(true).Luminance(15.0, -10.0).Duotone("#0F172A", "#E2E8F0").ColorChange("#FFFFFF", "#0F6CBD", useAlpha: true))
                    .ExtendedEffects(ef => ef
                        .InnerShadow(blurRadiusPt: 4.0, distancePt: 2.0, directionDegrees: 90.0, colorHex: "#1E293B")
                        .PresetShadow(DrawingPresetShadowKind.BottomRightDropShadow, distancePt: 3.0, colorHex: "#334155")
                        .Reflection(blurRadiusPt: 1.5, startAlphaPercent: 45.0, endPosPercent: 50.0))
                    .Locks(l => l.NoCrop().NoMove().NoResize().NoRotate())
                    .Border("#0F6CBD", 2.0)
                    .BorderLineStyle(DrawingCompoundLineKind.Double, DrawingLineCapStyle.Round, DrawingLineJoinStyle.Bevel, CustomDashStops))
                .AddShape(DrawingShapePreset.RoundedRectangle, 3.8, 1.3, 3.4, 2.0, sh => sh
                    .PatternFill("dnDiag", "#0F6CBD", "#EFF6FF")
                    .Border("#1E3A8A", 2.5)
                    .LineStyle(cap: DrawingLineCapStyle.Square, join: DrawingLineJoinStyle.Miter, headArrow: DrawingArrowHeadKind.Oval, tailArrow: DrawingArrowHeadKind.Stealth, compound: DrawingCompoundLineKind.ThickThin, customDash: CustomDashStops)
                    .ExtendedEffects(ef => ef.InnerShadow(blurRadiusPt: 3.0, distancePt: 2.0, colorHex: "#000000"))
                    .ThreeD(td => td.Camera("isometricLeftDown").Lighting("threePt", "t").Material("plastic").Extrusion(8.0, "#1E40AF").Contour(1.5, "#0F172A").TopBevel("circle").BottomBevel("relaxedInset"))
                    .Locks(l => l.NoTextEdit().NoEditPoints().NoAdjustHandles().NoChangeArrowheads().NoChangeShapeType())
                    .TextBodyLayout(bl => bl.Columns(2, 0.25).TextRotation(15.0).FromWordArt(true).Upright(true))
                    .Text("Pattern + 3D + Locks"))
                .AddShape(DrawingShapePreset.Rectangle, 7.5, 1.3, 2.4, 2.0, sh => sh
                    .ImageFill(png, t => t.ScalePercent(60.0, 60.0).Flip(DrawingTileFlipMode.Horizontal), ct => ct.Grayscale(true)))
                .AddRichTextBox(0.5, 3.6, 5.8, 2.6, rt => rt
                    .TextBodyLayout(bl => bl.Columns(2, 0.2).Upright(true))
                    .Locks(l => l.NoMove().NoTextEdit())
                    .ExtendedEffects(ef => ef.Reflection(blurRadiusPt: 2.0))
                    .AddParagraph(p => p
                        .AddTabStop(1.25, DrawingTabAlignment.Center)
                        .AddTabStop(3.5, DrawingTabAlignment.Decimal)
                        .AddRun("Highlighted Caps", r => r
                            .Highlight("#FEF08A").Caps(DrawingTextCaps.Small).CharacterSpacingPt(2.5)
                            .UnderlineLine("#DC2626", 1.5).UnderlineFill("#EA580C")
                            .Strikethrough(true, doubleStrike: true)
                            .HoverHyperlink("https://example.org/hover", "Hover Tip"))))
                .AddConnector(6.6, 3.8, 9.6, 3.8, c => c
                    .Preset(SlideConnectorPreset.Bent).Color("#038387").WidthPt(2.0)
                    .CompoundLine(DrawingCompoundLineKind.Triple).CapStyle(DrawingLineCapStyle.Round)
                    .JoinStyle(DrawingLineJoinStyle.Bevel).CustomDash(CustomDashStops))
                .AddGroup("Locked Group", 10.1, 1.3, 2.6, 2.0, g => g
                    .AddShape(DrawingShapePreset.Ellipse, 10.2, 1.4, 2.4, 1.8, sh => sh.Fill("#107C10").Text("Inside")),
                    configureLocks: l => l.NoUngroup().NoMove())
                .AddTable(6.6, 4.3, 6.0, 2.2, tbl => tbl
                    .AddHeaderRow("Item", "Value").AddRow("Diagonal", "100")
                    .StyleFlags(lastRow: true, firstCol: true, lastCol: true, bandRow: true, bandCol: true)
                    .Locks(l => l.NoDrilldown().NoResize())
                    .ConfigureCell(1, 0, c => c.BorderDiagonalDown("#DC2626", 1.5).BorderDiagonalUp("#2563EB", 1.5))))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);

        // Assert
        AssertSdkValidBothVersions(pptx);
        PresentationReadSlide slide = dom.Slides[0];

        PresentationReadImage imgRead = slide.Images[0];
        Assert.AreEqual(50.0, imgRead.Tile!.ScaleXPercent, 0.01);
        Assert.AreEqual("xy", imgRead.Tile.Flip);
        Assert.AreEqual("ctr", imgRead.Tile.Alignment);
        Assert.AreEqual(45.0, imgRead.ColorTransforms!.BiLevelThresholdPercent!.Value, 0.01);
        Assert.IsTrue(imgRead.ColorTransforms.Grayscale);
        Assert.AreEqual(15.0, imgRead.ColorTransforms.BrightnessPercent!.Value, 0.01);
        Assert.AreEqual(-10.0, imgRead.ColorTransforms.ContrastPercent!.Value, 0.01);
        Assert.AreEqual("0F172A", imgRead.ColorTransforms.DuotoneColor1Hex);
        Assert.AreEqual("E2E8F0", imgRead.ColorTransforms.DuotoneColor2Hex);
        Assert.AreEqual("FFFFFF", imgRead.ColorTransforms.ColorChangeFromHex);
        Assert.AreEqual("0F6CBD", imgRead.ColorTransforms.ColorChangeToHex);
        Assert.AreEqual<bool?>(true, imgRead.ColorTransforms.ColorChangeUseAlpha);
        Assert.AreEqual(4.0, imgRead.Effects!.InnerShadowBlurPt!.Value, 0.01);
        Assert.AreEqual("shdw6", imgRead.Effects.PresetShadowName);
        Assert.IsTrue(imgRead.Effects.HasReflection);
        Assert.IsTrue(imgRead.Locks!.NoCrop && imgRead.Locks.NoMove);
        Assert.AreEqual("dbl", imgRead.BorderLineDetails!.CompoundKind);
        Assert.AreEqual("rnd", imgRead.BorderLineDetails.CapStyle);
        Assert.AreEqual("bevel", imgRead.BorderLineDetails.JoinStyle);
        Assert.AreEqual(2, imgRead.BorderLineDetails.CustomDashStops.Count);

        PresentationReadShape patternShape = slide.Shapes.First(sh => sh.PatternFill is not null);
        Assert.AreEqual("dnDiag", patternShape.PatternFill!.PresetPattern);
        Assert.AreEqual("0F6CBD", patternShape.PatternFill.ForegroundHex);
        Assert.AreEqual("thickThin", patternShape.LineDetails!.CompoundKind);
        Assert.AreEqual("sq", patternShape.LineDetails.CapStyle);
        Assert.AreEqual("miter", patternShape.LineDetails.JoinStyle);
        Assert.AreEqual("oval", patternShape.LineDetails.HeadArrowType);
        Assert.AreEqual("stealth", patternShape.LineDetails.TailArrowType);
        Assert.AreEqual("isometricLeftDown", patternShape.ThreeD!.CameraPreset);
        Assert.AreEqual("plastic", patternShape.ThreeD.MaterialPreset);
        Assert.IsTrue(patternShape.Locks!.NoTextEdit && patternShape.Locks.NoEditPoints);
        Assert.AreEqual(2, patternShape.TextBodyLayout!.ColumnCount);
        Assert.AreEqual(0.25, patternShape.TextBodyLayout.ColumnSpacingInches!.Value, 0.01);
        Assert.AreEqual(15.0, patternShape.TextBodyLayout.TextRotationDegrees!.Value, 0.01);
        Assert.AreEqual<bool?>(true, patternShape.TextBodyLayout.FromWordArt);
        Assert.AreEqual<bool?>(true, patternShape.TextBodyLayout.Upright);

        PresentationReadShape blipShape = slide.Shapes.First(sh => sh.BlipFillTile is not null);
        Assert.AreEqual(60.0, blipShape.BlipFillTile!.ScaleXPercent, 0.01);
        Assert.IsTrue(blipShape.BlipColorTransforms!.Grayscale);

        PresentationReadShape richShape = slide.Shapes.First(sh => sh.Paragraphs.Any(p => p.TabStops is { Count: 2 }));
        Assert.AreEqual("ctr", richShape.Paragraphs[0].TabStops![0].Alignment);
        Assert.AreEqual("dec", richShape.Paragraphs[0].TabStops![1].Alignment);
        PresentationReadRun richRun = richShape.Paragraphs[0].Runs[0];
        Assert.AreEqual("FEF08A", richRun.HighlightColorHex);
        Assert.AreEqual("small", richRun.Capitalization);
        Assert.AreEqual(2.5, richRun.CharacterSpacingPt!.Value, 0.01);
        Assert.AreEqual("DC2626", richRun.UnderlineLineColorHex);
        Assert.AreEqual("EA580C", richRun.UnderlineFillColorHex);
        Assert.IsTrue(richRun.DoubleStrikethrough);
        Assert.AreEqual("https://example.org/hover", richRun.HoverHyperlinkTarget);

        Assert.AreEqual("tri", slide.Connectors[0].LineDetails!.CompoundKind);
        Assert.AreEqual(2, slide.Connectors[0].LineDetails!.CustomDashStops.Count);
        Assert.IsTrue(slide.Groups[0].Locks!.NoUngroup && slide.Groups[0].Locks!.NoMove);

        PresentationReadTable tbl = slide.Tables[0];
        Assert.IsTrue(tbl.Locks!.NoDrilldown && tbl.Locks.NoResize);
        Assert.IsTrue(tbl.FirstRow && tbl.LastRow && tbl.FirstColumn && tbl.LastColumn && tbl.BandRow && tbl.BandColumn);
        Assert.AreEqual("DC2626", tbl.Rows[1][0].BorderDiagonalDownColorHex);
        Assert.AreEqual("2563EB", tbl.Rows[1][0].BorderDiagonalUpColorHex);
    }

    /// <summary>
    /// 測試佈景主題（ThemePart）寫入 a:objectDefaults（spDef/lnDef/txDef）與多個 a:extraClrSchemeLst 後，PresentationReader.ThemeInfo 能完整讀回且通過雙版本 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_ThemeObjectDefaultsAndExtraColorSchemes_When_BuildingAndReadingDeck_Then_RoundTripsThemeInfoAndPassesSdkValidation()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithThemeObjectDefaults(d => d
                .ShapeDefault(fillHex: "#EFF6FF", strokeHex: "#0F6CBD", strokeWidthPt: 1.5)
                .LineDefault(strokeHex: "#038387", strokeWidthPt: 2.0)
                .TextDefault(colorHex: "#1E293B", fontSizePt: 14.0))
            .AddThemeExtraColorScheme(c => c.Name("HighContrastDark").PrimaryColor("#38BDF8").AccentColor("#F59E0B"))
            .AddThemeExtraColorScheme(c => c.Name("WarmExecutive").PrimaryColor("#B45309").AccentColor("#047857"))
            .AddSlide(s => s.Title("Theme Completeness"))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);

        // Assert
        AssertSdkValidBothVersions(pptx);
        Assert.IsNotNull(dom.ThemeInfo);
        Assert.IsTrue(dom.ThemeInfo.HasObjectDefaults && dom.ThemeInfo.HasShapeDefault && dom.ThemeInfo.HasLineDefault && dom.ThemeInfo.HasTextDefault);
        Assert.AreEqual(2, dom.ThemeInfo.ExtraColorSchemeNames.Count);
        Assert.AreEqual("HighContrastDark", dom.ThemeInfo.ExtraColorSchemeNames[0]);
        Assert.AreEqual("WarmExecutive", dom.ThemeInfo.ExtraColorSchemeNames[1]);
    }

    /// <summary>
    /// 測試當 DrawingTextBodyLayoutOptions.Columns 傳入 0 欄（低於 1..16 範圍）時，應拋出 ArgumentOutOfRangeException（邊界反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_ZeroColumns_When_ConfiguringTextBodyLayout_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var layout = new DrawingTextBodyLayoutOptions();

        // Act
        Action act = () => layout.Columns(0);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    #endregion

    #region Full Read/Write Parity (SmartArt, OMML Equations, Masters, TableStyles) & Macro Rejection

    /// <summary>
    /// 測試 SmartArt（SmartArtReadDiagram）、OMML 數學方程式（PresentationReadEquation）、NotesMaster、HandoutMaster 與 TableStyles 之完整讀回一致，並通過雙版本 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_DeckWithSmartArtEquationNotesHandoutAndTableStyles_When_ReadingPresentation_Then_AchievesFullReadWriteParityWithZeroSdkErrors()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithHandoutMaster(include: true, headerText: "Quarterly Pack", footerText: "Morion Confidential")
            .AddSlide(s => s
                .Title("Parity Showcase")
                .WithSpeakerNotes("Explain Euler identity and diagram stages.")
                .AddEquation(@"\frac{a+b}{c} = x^2", 0.7, 1.5, 5.5, 1.1)
                .AddSmartArt(SmartArtLayoutKind.BasicCycle, d =>
                {
                    d.AccentColorHex = "#038387";
                    d.Nodes.Add(new SmartArtNode("c1", "Plan"));
                    d.Nodes.Add(new SmartArtNode("c2", "Build"));
                    d.Nodes.Add(new SmartArtNode("c3", "Verify"));
                }, 0.7, 3.0, 11.5, 3.6))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);

        // Assert
        AssertSdkValidBothVersions(pptx);
        Assert.AreEqual("ppt/notesMasters/notesMaster1.xml", dom.NotesMaster!.PartPath);
        Assert.AreEqual("Quarterly Pack", dom.HandoutMaster!.HeaderText);
        Assert.AreEqual("Morion Confidential", dom.HandoutMaster.FooterText);
        Assert.IsTrue(dom.TableStyles!.Count >= 3 && dom.TableStyles.Any(ts => ts.IsDefault));

        PresentationReadSlide slide = dom.Slides[0];
        Assert.AreEqual(1, slide.Equations!.Count);
        Assert.AreEqual(@"\frac{a+b}{c} = x^2", slide.Equations[0].Latex);
        Assert.IsFalse(string.IsNullOrWhiteSpace(slide.Equations[0].LinearText));

        SmartArtReadDiagram? diag = slide.SmartArtDiagrams![0].Diagram;
        Assert.IsNotNull(diag);
        Assert.AreEqual(SmartArtLayoutKind.BasicCycle, diag.Layout);
        Assert.AreEqual("038387", diag.AccentColorHex);
        Assert.AreEqual(3, diag.Nodes.Count);
        Assert.IsTrue(diag.FallbackShapeCount >= 3);
    }

    /// <summary>
    /// 測試含 VBA 巨集部件（ppt/vbaProject.bin）之簡報封裝在 PresentationReader 讀取時仍被強制拒絕並拋出 NotSupportedException（安全紅線不變）。
    /// </summary>
    [TestMethod]
    public void Given_PresentationPackageContainingVbaProjectBin_When_ReadingPresentation_Then_ThrowsNotSupportedException()
    {
        // Arrange
        byte[] basePptx = MorionDocument.CreatePresentation().AddSlide(s => s.Title("Macro Probe")).ToBytes();
        byte[] macroPptx = InjectPartIntoZip(basePptx, "ppt/vbaProject.bin", FakeVbaPayload);

        // Act
        Action act = () => MorionDocument.ReadPresentation(macroPptx);

        // Assert
        Assert.ThrowsException<NotSupportedException>(act);
    }

    #endregion

    private static void AssertSdkValidBothVersions(byte[] pptxBytes)
    {
        List<string> o2021Errors = ValidateWithOpenXmlSdk(pptxBytes, FileFormatVersions.Office2021);
        List<string> m365Errors = ValidateWithOpenXmlSdk(pptxBytes, FileFormatVersions.Microsoft365);
        Assert.AreEqual(0, o2021Errors.Count, "Office2021 SDK validation failed:\n" + string.Join(Environment.NewLine, o2021Errors));
        Assert.AreEqual(0, m365Errors.Count, "Microsoft365 SDK validation failed:\n" + string.Join(Environment.NewLine, m365Errors));
    }

    private static List<string> ValidateWithOpenXmlSdk(byte[] pptxBytes, FileFormatVersions version)
    {
        using var ms = new MemoryStream(pptxBytes, writable: false);
        using PresentationDocument doc = PresentationDocument.Open(ms, isEditable: false);
        var validator = new OpenXmlValidator(version);
        var errors = new List<string>();
        foreach (ValidationErrorInfo err in validator.Validate(doc))
        {
            errors.Add($"{err.Part?.Uri}: {err.ErrorType} - {err.Description} (Path: {err.Path?.XPath})");
        }

        return errors;
    }

    private static bool PackageContainsPart(byte[] pptxBytes, string partPath)
    {
        using var ms = new MemoryStream(pptxBytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        return zip.Entries.Any(e => string.Equals(e.FullName.Replace('\\', '/'), partPath, StringComparison.OrdinalIgnoreCase));
    }

    private static XDocument ReadPackageXml(byte[] pptxBytes, string partPath)
    {
        using var ms = new MemoryStream(pptxBytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        ZipArchiveEntry entry = zip.Entries.First(e => string.Equals(e.FullName.Replace('\\', '/'), partPath, StringComparison.OrdinalIgnoreCase));
        using Stream stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static byte[] InjectPartIntoZip(byte[] zipBytes, string partPath, byte[] payload)
    {
        using var ms = new MemoryStream();
        ms.Write(zipBytes, 0, zipBytes.Length);
        ms.Position = 0;
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            ZipArchiveEntry entry = zip.CreateEntry(partPath, CompressionLevel.NoCompression);
            using Stream s = entry.Open();
            s.Write(payload, 0, payload.Length);
        }

        return ms.ToArray();
    }
}
