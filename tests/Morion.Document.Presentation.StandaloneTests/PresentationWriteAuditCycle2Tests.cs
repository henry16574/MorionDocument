using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Diagrams;
using Morion.Document.Merge;
using Morion.Document.Presentation;
using Morion.Document.Styling;
using Morion.Document.Templates;

namespace Morion.Document.Presentation.StandaloneTests;

/// <summary>
/// 驗證 Cycle 2 深度稽核所發現之 Presentation 寫入／建構／範本／合併／編解碼缺陷修復與回歸防禦（P1–P7、P12–P16、P19、P23、P25）。
/// </summary>
[TestClass]
public sealed class PresentationWriteAuditCycle2Tests
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P188 = "http://schemas.microsoft.com/office/powerpoint/2018/8/main";
    private static readonly XNamespace Asvg = "http://schemas.microsoft.com/office/drawing/2016/SVG/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace DsNs = "http://schemas.openxmlformats.org/officeDocument/2006/customXml";

    private static readonly byte[] MinimalPngBytes =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x44, 0x41, 0x54, 0x78, 0x9C, 0x63, 0x60, 0x90, 0xC8, 0xF8,
        0x0F, 0x00, 0x02, 0x88, 0x01, 0x80, 0x71, 0x26, 0x98, 0x4B, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45,
        0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82
    ];
    private static readonly byte[] MinimalJpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0, 0xFF, 0xD9];
    private static readonly byte[] MinimalJpegBytesB = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 2, 0, 2, 0, 0, 0xFF, 0xD9];
    private static readonly byte[] MinimalSvgBytes = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"64\" height=\"64\" viewBox=\"0 0 64 64\"><rect x=\"4\" y=\"4\" width=\"56\" height=\"56\" fill=\"#0F6CBD\"/></svg>");
    private static readonly byte[] MinimalMp3A = [0x49, 0x44, 0x33, 0x03, 0, 0, 0, 0, 0, 1, 0xAA];
    private static readonly byte[] MinimalMp3B = [0x49, 0x44, 0x33, 0x03, 0, 0, 0, 0, 0, 2, 0xBB];
    private static readonly byte[] MinimalMp4Bytes = [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2', 0, 0, 0, 0];
    private static readonly byte[] MinimalOlePayload = [1, 2, 3, 4];
    private static readonly string[] ExpectedJumpTargets = ["slide2.xml", "slide3.xml"];
    private static readonly string[] SingleBulletItem = ["Item 1"];

    /// <summary>
    /// 驗證 SingleSlidePackageCodec.ConvertSldxToPptx 於關係重排後會同步重映射 SmartArt 的 dsp:dataModelExt/@relId（P1）。
    /// </summary>
    [TestMethod]
    public void Given_SldxWithSmartArtAfterDroppedJumpRel_When_ConvertSldxToPptx_Then_RemapsDataModelExtRelId()
    {
        // Arrange
        byte[] deck = MorionPresentation.Create()
            .AddSlide(s => s
                .AddShape(ShapeKind.Rectangle, 0.5, 0.5, 2.0, 1.0, sh => sh.LinkToSlide(2))
                .AddSmartArt(SmartArtLayoutKind.BasicProcess, d =>
                {
                    d.Nodes.Add(new SmartArtNode("s1", "Alpha"));
                    d.Nodes.Add(new SmartArtNode("s2", "Beta"));
                }, 3.0, 0.5, 5.0, 3.0))
            .AddSlide(s => s.Title("Slide 2"))
            .ToBytes();
        byte[] sldx = SingleSlidePackageCodec.ExportSlide(deck, 1);

        // Act
        byte[] converted = SingleSlidePackageCodec.ConvertSldxToPptx(sldx);

        // Assert
        XDocument slideRels = ReadZipXmlEntry(converted, "ppt/slides/_rels/slide1.xml.rels");
        string? drawingRid = (string?)slideRels.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Type"), SmartArtXmlCodec.DrawingRelType, StringComparison.Ordinal))
            ?.Attribute("Id");
        XDocument dataDoc = ReadZipXmlEntry(converted, "ppt/diagrams/data1.xml");
        string? dspRelId = (string?)dataDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "dataModelExt")?.Attribute("relId");
        Assert.IsFalse(string.IsNullOrEmpty(drawingRid));
        Assert.AreEqual(drawingRid, dspRelId);
    }

    /// <summary>
    /// 驗證 PresentationMerger.Merge 合併含 SmartArt 之簡報時會重映射 dsp:dataModelExt/@relId 指向新的 drawing 關係（P1）。
    /// </summary>
    [TestMethod]
    public void Given_EditedDeckWithShiftedSmartArtRels_When_Merged_Then_RemapsDataModelExtRelId()
    {
        // Arrange
        byte[] deckA = MorionPresentation.Create().AddSlide(s => s.Title("Deck A")).ToBytes();
        byte[] deckBFull = MorionPresentation.Create()
            .AddSlide(s => s
                .AddShape(ShapeKind.Rectangle, 0.5, 0.5, 2.0, 1.0, sh => sh.LinkToSlide(2))
                .AddSmartArt(SmartArtLayoutKind.BasicProcess, d =>
                {
                    d.Nodes.Add(new SmartArtNode("n1", "One"));
                    d.Nodes.Add(new SmartArtNode("n2", "Two"));
                }, 3.0, 0.5, 5.0, 3.0))
            .AddSlide(s => s.Title("Removed"))
            .ToBytes();
        byte[] deckBEdited = PresentationTemplateEditor.Open(deckBFull).DeleteSlide(2).ToBytes();

        // Act
        byte[] merged = PresentationMerger.Merge([deckA, deckBEdited]);

        // Assert
        XDocument slide2Rels = ReadZipXmlEntry(merged, "ppt/slides/_rels/slide2.xml.rels");
        string? drawingRid = (string?)slide2Rels.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Type"), SmartArtXmlCodec.DrawingRelType, StringComparison.Ordinal))
            ?.Attribute("Id");
        string? dataTarget = (string?)slide2Rels.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Type"), SmartArtXmlCodec.DataRelType, StringComparison.Ordinal))
            ?.Attribute("Target");
        Assert.IsFalse(string.IsNullOrEmpty(drawingRid));
        Assert.IsFalse(string.IsNullOrEmpty(dataTarget));
        string dataPart = "ppt/" + dataTarget!.TrimStart('.').TrimStart('/');
        XDocument dataDoc = ReadZipXmlEntry(merged, dataPart);
        string? dspRelId = (string?)dataDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "dataModelExt")?.Attribute("relId");
        Assert.AreEqual(drawingRid, dspRelId);
    }

    /// <summary>
    /// 驗證 ImportSlideFromSldx 複製任意子部件時會阻擋連回投影片與 presentation.xml 的循環參照（P1）。
    /// </summary>
    [TestMethod]
    public void Given_SldxSubPartReferencingSlideAndPresentation_When_ImportSlideFromSldx_Then_DoesNotDuplicateSlideTree()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create().AddSlide(s => s.Title("Base")).ToBytes();
        byte[] rawSldx = SingleSlidePackageCodec.ExportSlide(baseDeck, 1);
        byte[] cyclicSldx = MutateZip(rawSldx, archive =>
        {
            WriteZipXml(archive, "ppt/customSub/meta1.xml", new XDocument(new XElement("meta", "ok")));
            WriteZipXml(archive, "ppt/customSub/_rels/meta1.xml.rels", new XDocument(
                new XElement(RelNs + "Relationships",
                    new XElement(RelNs + "Relationship", new XAttribute("Id", "rId1"), new XAttribute("Type", "http://example.com/rel/self"), new XAttribute("Target", "../slides/slide1.xml")),
                    new XElement(RelNs + "Relationship", new XAttribute("Id", "rId2"), new XAttribute("Type", "http://example.com/rel/other"), new XAttribute("Target", "../slides/slide99.xml")),
                    new XElement(RelNs + "Relationship", new XAttribute("Id", "rId3"), new XAttribute("Type", "http://example.com/rel/pres"), new XAttribute("Target", "../presentation.xml")))));
            WriteZipXml(archive, "ppt/slides/slide99.xml", new XDocument(new XElement(P + "sld")));
            WriteZipXml(archive, "ppt/presentation.xml", new XDocument(new XElement(P + "presentation")));

            XDocument rels = ReadEntryXmlFromArchive(archive, "ppt/slides/_rels/slide1.xml.rels");
            rels.Root!.Add(new XElement(RelNs + "Relationship", new XAttribute("Id", "rId99"), new XAttribute("Type", "http://example.com/rel/meta"), new XAttribute("Target", "../customSub/meta1.xml")));
            WriteZipXml(archive, "ppt/slides/_rels/slide1.xml.rels", rels);
        });

        // Act
        byte[] imported = PresentationTemplateEditor.Open(baseDeck).ImportSlideFromSldx(cyclicSldx).ToBytes();

        // Assert
        List<string> slideEntries = ListZipEntries(imported)
            .Where(e => e.StartsWith("ppt/slides/", StringComparison.OrdinalIgnoreCase) &&
                        !e.Contains("/_rels/", StringComparison.OrdinalIgnoreCase) &&
                        e.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .ToList();
        List<string> presEntries = ListZipEntries(imported)
            .Where(e => e.StartsWith("ppt/presentation", StringComparison.OrdinalIgnoreCase) &&
                        e.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.AreEqual(2, slideEntries.Count);
        Assert.AreEqual(1, presEntries.Count);
    }

    /// <summary>
    /// 驗證 PresentationTemplateEditor.AddSlide 新增多段音訊時會分配不衝突的 media1/media2 路徑，不覆寫既有音檔（P2）。
    /// </summary>
    [TestMethod]
    public void Given_DeckWithoutImages_When_AddSlideWithTwoAudioClips_Then_AllocatesDistinctMediaFiles()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create().AddSlide(s => s.Title("Base")).ToBytes();

        // Act
        byte[] updated = PresentationTemplateEditor.Open(baseDeck)
            .AddSlide(s => s
                .AddAudio(MinimalMp3A, "a.mp3", 1.0, 1.0)
                .AddAudio(MinimalMp3B, "b.mp3", 3.0, 1.0))
            .ToBytes();

        // Assert
        List<string> mp3Entries = ListZipEntries(updated)
            .Where(e => e.StartsWith("ppt/media/media", StringComparison.OrdinalIgnoreCase) &&
                        e.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Assert.AreEqual(2, mp3Entries.Count);
        CollectionAssert.AreEqual(MinimalMp3A, ReadZipBytes(updated, mp3Entries[0]));
        CollectionAssert.AreEqual(MinimalMp3B, ReadZipBytes(updated, mp3Entries[1]));
    }

    /// <summary>
    /// 驗證 PresentationTemplateEditor.SetThumbnail 於 _rels/.rels 含前導斜線目標時不會誤刪剛寫入的縮圖（P3）。
    /// </summary>
    [TestMethod]
    public void Given_DeckWithRootSlashThumbnailRel_When_SetThumbnailWithSameFormat_Then_PreservesUpdatedThumbnail()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .WithThumbnail(MinimalJpegBytes)
            .AddSlide(s => s.Title("Thumb"))
            .ToBytes();
        byte[] slashTargetDeck = PatchZipXmlEntry(baseDeck, "_rels/.rels", doc =>
        {
            XElement rel = doc.Descendants().First(e =>
                e.Name.LocalName == "Relationship" &&
                ((string?)e.Attribute("Type"))?.EndsWith("/thumbnail", StringComparison.OrdinalIgnoreCase) == true);
            rel.SetAttributeValue("Target", "/docProps/thumbnail.jpeg");
        });

        // Act
        byte[] saved = PresentationTemplateEditor.Open(slashTargetDeck).SetThumbnail(MinimalJpegBytesB).ToBytes();

        // Assert
        Assert.IsTrue(ZipHasEntry(saved, "docProps/thumbnail.jpeg"));
        CollectionAssert.AreEqual(MinimalJpegBytesB, ReadZipBytes(saved, "docProps/thumbnail.jpeg"));
    }

    /// <summary>
    /// 驗證 PresentationTemplateEditor.SetThumbnail 變更縮圖格式時會清除舊縮圖與殘留 Override ContentType（P3）。
    /// </summary>
    [TestMethod]
    public void Given_DeckWithPngThumbnailOverride_When_SetThumbnailWithJpeg_Then_RemovesOldPartAndStaleOverride()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .WithThumbnail(MinimalPngBytes)
            .AddSlide(s => s.Title("Thumb"))
            .ToBytes();
        byte[] deckWithOverride = MutateZip(baseDeck, archive =>
        {
            XDocument ct = ReadEntryXmlFromArchive(archive, "[Content_Types].xml");
            ct.Root!.Add(new XElement(CtNs + "Override",
                new XAttribute("PartName", "/docProps/thumbnail.png"),
                new XAttribute("ContentType", "image/png")));
            WriteZipXml(archive, "[Content_Types].xml", ct);
            XDocument rels = ReadEntryXmlFromArchive(archive, "_rels/.rels");
            rels.Descendants().First(e => e.Name.LocalName == "Relationship" &&
                ((string?)e.Attribute("Type"))?.EndsWith("/thumbnail", StringComparison.OrdinalIgnoreCase) == true)
                .SetAttributeValue("Target", "/docProps/thumbnail.png");
            WriteZipXml(archive, "_rels/.rels", rels);
        });

        // Act
        byte[] saved = PresentationTemplateEditor.Open(deckWithOverride).SetThumbnail(MinimalJpegBytes).ToBytes();

        // Assert
        Assert.IsFalse(ZipHasEntry(saved, "docProps/thumbnail.png"));
        Assert.IsTrue(ZipHasEntry(saved, "docProps/thumbnail.jpeg"));
        XDocument savedCt = ReadZipXmlEntry(saved, "[Content_Types].xml");
        Assert.IsFalse(savedCt.Descendants().Any(e =>
            e.Name.LocalName == "Override" &&
            string.Equals((string?)e.Attribute("PartName"), "/docProps/thumbnail.png", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// 驗證 UpdateSmartArtNodeText 優先透過 dataModelExt/@relId 配對 drawing*.xml，不誤寫第二個 SmartArt 的視覺快取（P4）。
    /// </summary>
    [TestMethod]
    public void Given_TwoSmartArtsWhereFirstOmitsDrawing_When_UpdateFirstSmartArtNodeText_Then_DoesNotCorruptSecondDrawing()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s
                .AddSmartArt(SmartArtLayoutKind.BasicProcess, d => d.Nodes.Add(new SmartArtNode("a", "Old A")), 0.5, 0.5, 4.0, 2.5)
                .AddSmartArt(SmartArtLayoutKind.BasicProcess, d => d.Nodes.Add(new SmartArtNode("b", "Keep B")), 5.5, 0.5, 4.0, 2.5))
            .ToBytes();
        byte[] patched = MutateZip(baseDeck, archive =>
        {
            XDocument data1 = ReadEntryXmlFromArchive(archive, "ppt/diagrams/data1.xml");
            data1.Descendants().Where(e => e.Name.LocalName == "dataModelExt").Remove();
            WriteZipXml(archive, "ppt/diagrams/data1.xml", data1);

            XDocument rels = ReadEntryXmlFromArchive(archive, "ppt/slides/_rels/slide1.xml.rels");
            rels.Descendants().Where(e =>
                e.Name.LocalName == "Relationship" &&
                string.Equals((string?)e.Attribute("Target"), "../diagrams/drawing1.xml", StringComparison.OrdinalIgnoreCase)).Remove();
            WriteZipXml(archive, "ppt/slides/_rels/slide1.xml.rels", rels);

            archive.Entries.FirstOrDefault(e =>
                string.Equals(e.FullName.Replace('\\', '/'), "ppt/diagrams/drawing1.xml", StringComparison.OrdinalIgnoreCase))?.Delete();
        });

        // Act
        byte[] updated = PresentationTemplateEditor.Open(patched).UpdateSmartArtNodeText(1, 0, "New A", diagramIndex: 0).ToBytes();

        // Assert
        StringAssert.Contains(ReadZipXmlEntry(updated, "ppt/diagrams/data1.xml").ToString(), "New A");
        string drawing2Xml = ReadZipXmlEntry(updated, "ppt/diagrams/drawing2.xml").ToString();
        StringAssert.Contains(drawing2Xml, "Keep B");
        Assert.IsFalse(drawing2Xml.Contains("New A", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證 PresentationTemplateEditor.ReplaceSlide 保留跳轉至下一張與後續投影片的超連結，並維持節區與自訂放映清單（P5）。
    /// </summary>
    [TestMethod]
    public void Given_ThreeSlideDeckWithSectionAndCustomShow_When_ReplaceSlide1WithJumps_Then_PreservesJumpsSectionAndCustomShow()
    {
        // Arrange
        byte[] deck = MorionPresentation.Create()
            .AddSlide(s => s.Title("Old Slide 1"))
            .AddSlide(s => s.Title("Slide 2"))
            .AddSlide(s => s.Title("Slide 3"))
            .AddSection("Main", 1, 2, 3)
            .AddCustomShow("AllSlides", 1, 2, 3)
            .ToBytes();

        // Act
        byte[] replaced = PresentationTemplateEditor.Open(deck)
            .ReplaceSlide(1, s => s
                .AddShape(ShapeKind.Rectangle, 1.0, 1.0, 2.0, 1.0, sh => sh.LinkToSlide(2))
                .AddShape(ShapeKind.Rectangle, 4.0, 1.0, 2.0, 1.0, sh => sh.LinkToSlide(3)))
            .ToBytes();

        // Assert
        XDocument presDoc = ReadZipXmlEntry(replaced, "ppt/presentation.xml");
        List<string> slideIds = presDoc.Root!.Element(P + "sldIdLst")!.Elements(P + "sldId")
            .Select(e => (string)e.Attribute("id")!).ToList();
        List<string> slideRids = presDoc.Root!.Element(P + "sldIdLst")!.Elements(P + "sldId")
            .Select(e => (string)e.Attribute(R + "id")!).ToList();
        List<string> sectionIds = presDoc.Descendants().First(e => e.Name.LocalName == "sectionLst")
            .Descendants().Where(e => e.Name.LocalName == "sldId")
            .Select(e => (string)e.Attribute("id")!).ToList();
        List<string> custShowRids = presDoc.Root!.Element(P + "custShowLst")!
            .Descendants(P + "sld").Select(e => (string)e.Attribute(R + "id")!).ToList();

        XDocument presRels = ReadZipXmlEntry(replaced, "ppt/_rels/presentation.xml.rels");
        string slide1Target = (string)presRels.Descendants().First(e =>
            e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Id"), slideRids[0], StringComparison.Ordinal))
            .Attribute("Target")!;
        string slide1RelsPath = "ppt/slides/_rels/" + Path.GetFileName(slide1Target) + ".rels";
        List<string> jumpTargets = ReadZipXmlEntry(replaced, slide1RelsPath).Descendants()
            .Where(e => e.Name.LocalName == "Relationship" &&
                        string.Equals((string?)e.Attribute("Type"), "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide", StringComparison.Ordinal))
            .Select(e => (string)e.Attribute("Target")!)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Assert.AreEqual(3, slideIds.Count);
        CollectionAssert.AreEqual(slideIds, sectionIds);
        CollectionAssert.AreEqual(slideRids, custShowRids);
        CollectionAssert.AreEqual(ExpectedJumpTargets, jumpTargets);
    }

    /// <summary>
    /// 驗證 ReplaceSlide 設定 TotalSlidesOverride 為原總頁數，跳轉超出總頁數時應拋出 ArgumentOutOfRangeException（P5 反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_TwoSlideDeck_When_ReplaceSlideLinksToSlide3_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] deck = MorionPresentation.Create()
            .AddSlide(s => s.Title("Slide 1"))
            .AddSlide(s => s.Title("Slide 2"))
            .ToBytes();
        PresentationTemplateEditor editor = PresentationTemplateEditor.Open(deck);

        // Act
        Action act = () => editor.ReplaceSlide(1, s => s.AddShape(ShapeKind.Rectangle, 1.0, 1.0, 2.0, 1.0, sh => sh.LinkToSlide(3)));

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證跨投影片、AddSlide、ImportSlideFromSldx 與 PresentationMerger.Merge 之現代註解 ID 皆全域唯一（P6）。
    /// </summary>
    [TestMethod]
    public void Given_IdenticalModernCommentsAcrossSlidesAndMerge_When_BuiltAndMerged_Then_AllCommentIdsAreGloballyUnique()
    {
        // Arrange
        byte[] deck1 = MorionPresentation.Create()
            .AddSlide(s => s.AddModernComment("Alice", "Check"))
            .AddSlide(s => s.AddModernComment("Alice", "Check"))
            .ToBytes();
        byte[] deck2 = MorionPresentation.Create()
            .AddSlide(s => s.AddModernComment("Alice", "Check"))
            .ToBytes();
        byte[] sldx = SingleSlidePackageCodec.ExportSlide(deck2, 1);

        // Act
        byte[] merged = PresentationMerger.Merge([deck1, deck2]);
        byte[] expanded = PresentationTemplateEditor.Open(merged)
            .AddSlide(s => s.AddModernComment("Alice", "Check"))
            .ImportSlideFromSldx(sldx)
            .ToBytes();

        // Assert
        List<string> allIds = CollectAllModernCommentIds(expanded);
        Assert.AreEqual(5, allIds.Count);
        Assert.AreEqual(allIds.Count, allIds.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    /// <summary>
    /// 驗證現代註解之連鎖孤兒回覆與自我指派父節點不會重複輸出相同 ID（P6）。
    /// </summary>
    [TestMethod]
    public void Given_ChainedOrphanAndSelfParentModernComments_When_Built_Then_EmitsEachCommentExactlyOnceWithoutDuplicateIds()
    {
        // Arrange
        PresentationBuilder builder = MorionPresentation.Create()
            .AddSlide(s => s
                .AddModernComment("A", "Orphan Root", parentCommentId: "MISSING", commentId: "R1")
                .AddModernComment("B", "Orphan Child", parentCommentId: "R1", commentId: "R2")
                .AddModernComment("C", "Self Parent", parentCommentId: "SELF", commentId: "SELF"));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        List<string> allIds = CollectAllModernCommentIds(pptx);
        Assert.AreEqual(3, allIds.Count);
        Assert.AreEqual(3, allIds.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        CollectionAssert.Contains(allIds, "R1");
        CollectionAssert.Contains(allIds, "R2");
        CollectionAssert.Contains(allIds, "SELF");
    }

    /// <summary>
    /// 驗證同步 PresentationTemplateEditor.Open(Stream) 強制執行 256 MiB 上限以防禦 ZipBomb（P7 反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_StreamExceeding256MiB_When_TemplateEditorOpenStream_Then_ThrowsInvalidDataException()
    {
        // Arrange
        using var oversized = new OversizedDummyStream(OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes + 1024L, canSeek: false);

        // Act
        Action act = () => PresentationTemplateEditor.Open(oversized);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>
    /// 驗證非同步 MorionPresentation.ConvertToHtmlAsync(Stream) 於不可搜尋與可搜尋串流皆強制執行 256 MiB 上限（P7 反面測試）。
    /// </summary>
    [TestMethod]
    public async Task Given_OversizedStream_When_ConvertToHtmlAsync_Then_ThrowsInvalidDataException()
    {
        // Arrange
        using var oversized = new OversizedDummyStream(OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes + 1024L, canSeek: false);

        // Act
        Func<Task> act = () => MorionPresentation.ConvertToHtmlAsync(oversized);

        // Assert
        await Assert.ThrowsExceptionAsync<InvalidDataException>(act);
    }

    /// <summary>
    /// 驗證深色主題下 ThemeOverride 與 ExtraColorScheme 保留 SourceTheme 槽位，不以亮色預設覆寫（P12）。
    /// </summary>
    [TestMethod]
    public void Given_FluentDarkDeck_When_WithThemeOverrideAndExtraColorScheme_Then_PreservesDarkSourceThemeSlots()
    {
        // Arrange
        PresentationBuilder builder = MorionPresentation.Create()
            .WithTheme(OoxmlThemePresets.FluentDark)
            .AddThemeExtraColorScheme(e => e.Name("EmeraldDark").PrimaryColor("10B981"))
            .AddSlide(s => s
                .WithThemeOverride(o => o.PrimaryColor("E11D48"))
                .Title("Dark Slide"));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument ovrDoc = ReadZipXmlEntry(pptx, "ppt/theme/themeOverride1.xml");
        XElement ovrScheme = ovrDoc.Root!.Element(A + "clrScheme")!;
        Assert.AreEqual(OoxmlThemePresets.FluentDark.Colors.TextPrimary, (string?)ovrScheme.Element(A + "dk1")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.AreEqual(OoxmlThemePresets.FluentDark.Colors.Canvas, (string?)ovrScheme.Element(A + "lt1")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.AreEqual(OoxmlThemePresets.FluentDark.Colors.Card, (string?)ovrScheme.Element(A + "lt2")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.AreEqual("E11D48", (string?)ovrScheme.Element(A + "accent1")?.Element(A + "srgbClr")?.Attribute("val"));

        XDocument themeDoc = ReadZipXmlEntry(pptx, "ppt/theme/theme1.xml");
        XElement extraScheme = themeDoc.Descendants(A + "extraClrScheme").First().Element(A + "clrScheme")!;
        Assert.AreEqual(OoxmlThemePresets.FluentDark.Colors.TextPrimary, (string?)extraScheme.Element(A + "dk1")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.AreEqual(OoxmlThemePresets.FluentDark.Colors.Canvas, (string?)extraScheme.Element(A + "lt1")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.AreEqual("10B981", (string?)extraScheme.Element(A + "accent1")?.Element(A + "srgbClr")?.Attribute("val"));
    }

    /// <summary>
    /// 驗證深色主題與超出上限之 LayoutIndex1Based 仍正確省略 p:bg 以繼承自訂版面背景（P13）。
    /// </summary>
    [TestMethod]
    public void Given_FluentDarkWithCustomLayoutBackgroundAndClampedIndex_When_Built_Then_SlidesOmitShadowingBackground()
    {
        // Arrange
        PresentationBuilder builder = MorionPresentation.Create()
            .WithTheme(OoxmlThemePresets.FluentDark)
            .AddCustomLayout(l => l.BackgroundColor("0B132B"), out int idx)
            .AddBlankSlide(idx)
            .AddBlankSlide(idx + 5);

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        XDocument slide2 = ReadZipXmlEntry(pptx, "ppt/slides/slide2.xml");
        Assert.IsNull(slide1.Root!.Element(P + "cSld")!.Element(P + "bg"));
        Assert.IsNull(slide2.Root!.Element(P + "cSld")!.Element(P + "bg"));
    }

    /// <summary>
    /// 驗證 AddPlaceholderContent 處理空富文字、深色主題預設色及純文字多行/對齊/超連結樣式（P14a）。
    /// </summary>
    [TestMethod]
    public void Given_EmptyRichDarkRichAndStyledPlainPlaceholders_When_Built_Then_EmitsValidTxBodyAndPreservesStyles()
    {
        // Arrange
        PresentationBuilder builder = MorionPresentation.Create()
            .WithTheme(OoxmlThemePresets.FluentDark)
            .AddSlide(s => s
                .WithLayout(3)
                .AddPlaceholderContent("title", _ => { })
                .AddPlaceholderContent("body", rt => rt.AddParagraph("Dark Content"), "1")
                .AddPlaceholderContent("body", "Line 1\nLine 2", "2", configureStyle: t => t
                    .Align(TextAlignment.Center)
                    .Hyperlink("https://example.com")
                    .AltText("Styled PH")));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        XDocument theme1 = ReadZipXmlEntry(pptx, "ppt/theme/theme1.xml");
        List<XElement> shapes = slide1.Descendants(P + "sp").ToList();
        XElement emptyPh = shapes.First(sp => (string?)sp.Descendants(P + "ph").FirstOrDefault()?.Attribute("type") == "title");
        XElement darkRichPh = shapes.First(sp => (string?)sp.Descendants(P + "ph").FirstOrDefault()?.Attribute("idx") == "1");
        XElement styledPlainPh = shapes.First(sp => (string?)sp.Descendants(P + "ph").FirstOrDefault()?.Attribute("idx") == "2");

        Assert.AreEqual(1, emptyPh.Element(P + "txBody")!.Elements(A + "p").Count());
        Assert.AreEqual(
            OoxmlThemePresets.FluentDark.Colors.TextPrimary,
            ResolveRunColorHex(darkRichPh.Descendants(A + "rPr").First(), theme1));
        Assert.AreEqual(2, styledPlainPh.Element(P + "txBody")!.Elements(A + "p").Count());
        Assert.AreEqual("ctr", (string?)styledPlainPh.Descendants(A + "pPr").First().Attribute("algn"));
        Assert.IsTrue(styledPlainPh.Descendants(A + "hlinkClick").Any());
        Assert.AreEqual("Styled PH", (string?)styledPlainPh.Descendants(P + "cNvPr").First().Attribute("descr"));
    }

    /// <summary>
    /// 驗證表格垂直 MergeCells 超出總列數時自動鉗制 rowSpan，不輸出懸空 rowSpan（P14b）。
    /// </summary>
    [TestMethod]
    public void Given_TableWithOutOfBoundsVerticalMerge_When_Built_Then_ClampsRowSpanToRemainingRows()
    {
        // Arrange
        PresentationBuilder builder = MorionPresentation.Create()
            .AddSlide(s => s
                .AddTable(t => t
                    .AddRow("A", "B")
                    .AddRow("C", "D")
                    .MergeCells(1, 0, rowSpan: 3, colSpan: 1)));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        Assert.IsFalse(slide1.Descendants(A + "tc").Any(tc => tc.Attribute("rowSpan") is not null));
    }

    /// <summary>
    /// 驗證 ApplyExtendedEffects 面對極小負角度時以 21600000 取餘數，確保 dir 嚴格小於 21600000（P14c）。
    /// </summary>
    [TestMethod]
    public void Given_TinyNegativeEffectDirection_When_Built_Then_EmitsModuloPositiveFixedAngle()
    {
        // Arrange
        PresentationBuilder builder = MorionPresentation.Create()
            .AddSlide(s => s.AddShape(ShapeKind.Rectangle, 1.0, 1.0, 3.0, 2.0, sh => sh
                .ExtendedEffects(e => e
                    .InnerShadow(directionDegrees: -0.000001)
                    .PresetShadow(directionDegrees: -0.000001)
                    .Reflection(directionDegrees: -0.000001))));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        string? innerDir = (string?)slide1.Descendants(A + "innerShdw").First().Attribute("dir");
        string? presetDir = (string?)slide1.Descendants(A + "prstShdw").First().Attribute("dir");
        string? reflectDir = (string?)slide1.Descendants(A + "reflection").First().Attribute("dir");
        Assert.AreEqual("0", innerDir);
        Assert.AreEqual("0", presetDir);
        Assert.AreEqual("0", reflectDir);
    }

    /// <summary>
    /// 驗證 AddAudio、AddVideo 與 AddOleObject 使用 SVG 海報／預覽圖時會寫入 PNG 備援並附加 asvg:svgBlip（P15）。
    /// </summary>
    [TestMethod]
    public void Given_SvgPostersAndPreviewForAudioVideoAndOle_When_Built_Then_EmitsPngFallbackAndSvgBlip()
    {
        // Arrange
        PresentationBuilder builder = MorionPresentation.Create()
            .AddSlide(s => s
                .AddAudio(MinimalMp3A, "clip.mp3", 0.5, 0.5, 1.0, 1.0, posterImageBytes: MinimalSvgBytes)
                .AddVideo(MinimalMp4Bytes, "movie.mp4", 2.0, 0.5, 3.0, 2.0, posterImageBytes: MinimalSvgBytes)
                .AddOleObject("Sheet", "Excel.Sheet.12", MinimalOlePayload, 6.0, 0.5, 2.0, 2.0, previewImageBytes: MinimalSvgBytes));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        XDocument slideRels = ReadZipXmlEntry(pptx, "ppt/slides/_rels/slide1.xml.rels");
        Dictionary<string, string> relTargetById = slideRels.Descendants()
            .Where(e => e.Name.LocalName == "Relationship")
            .ToDictionary(e => (string)e.Attribute("Id")!, e => (string)e.Attribute("Target")!, StringComparer.Ordinal);

        List<XElement> blips = slide1.Descendants(A + "blip").ToList();
        Assert.AreEqual(3, blips.Count);
        foreach (XElement blip in blips)
        {
            string rasterRid = (string)blip.Attribute(R + "embed")!;
            string? svgRid = (string?)blip.Descendants(Asvg + "svgBlip").FirstOrDefault()?.Attribute(R + "embed");
            Assert.IsTrue(relTargetById[rasterRid].EndsWith(".png", StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(string.IsNullOrEmpty(svgRid));
            Assert.IsTrue(relTargetById[svgRid!].EndsWith(".svg", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// 驗證 AddImageToSlide 面對 NaN 座標或尺寸時立即拋出 ArgumentOutOfRangeException（P16 反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_NaNDimensions_When_TemplateEditorAddImageToSlide_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] deck = MorionPresentation.Create().AddSlide(s => s.Title("Base")).ToBytes();
        PresentationTemplateEditor editor = PresentationTemplateEditor.Open(deck);

        // Act
        Action act = () => editor.AddImageToSlide(1, MinimalPngBytes, double.NaN, 1.0, double.NaN, 2.0);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證 AddComment 面對 NaN 或 Infinity 座標時立即拋出 ArgumentOutOfRangeException（P16 反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_NonFiniteCommentCoords_When_TemplateEditorAddComment_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] deck = MorionPresentation.Create().AddSlide(s => s.Title("Base")).ToBytes();
        PresentationTemplateEditor editor = PresentationTemplateEditor.Open(deck);

        // Act
        Action act = () => editor.AddComment(1, "Alice", "Text", double.NaN, double.PositiveInfinity);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證 SlideAnimationOptionsBuilder.RepeatCount 超過 int.MaxValue / 1000 時拋出 ArgumentOutOfRangeException 防止溢位（P16 反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_OverflowRepeatCount_When_ConfiguringAnimation_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var opts = new SlideAnimationOptionsBuilder();

        // Act
        Action act = () => opts.RepeatCount(3_000_000);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證極大圓角半徑於 roundRect 計算時會於 double 階段先鉗制，輸出最大合法值 val 50000（P16 正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_HugeCornerRadiusOnTinyRoundedRect_When_Built_Then_ClampsAdjTo50000()
    {
        // Arrange
        PresentationBuilder builder = MorionPresentation.Create()
            .AddSlide(s => s
                .WithHidden(true)
                .AddShape(ShapeKind.RoundedRectangle, 1.0, 1.0, 0.01, 0.01, sh => sh.CornerRadiusPt(16000.0)));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        string? fmla = (string?)slide1.Descendants(A + "gd")
            .FirstOrDefault(g => string.Equals((string?)g.Attribute("name"), "adj", StringComparison.Ordinal))
            ?.Attribute("fmla");
        Assert.AreEqual("val 50000", fmla);
    }

    /// <summary>
    /// 驗證 DOM XML 寫入路徑會清理項目符號、語言、字型與現代註解 ID 中的非法 XML 控制字元，不拋出 ArgumentException（P19）。
    /// </summary>
    [TestMethod]
    public void Given_ControlCharsInBulletLanguageFontAndCommentId_When_BuiltOnDomPath_Then_SanitizesAndSucceeds()
    {
        // Arrange
        PresentationBuilder builder = MorionPresentation.Create()
            .WithTheme(t => t.HeadingFont("Heading\u0001Font").BodyFont("Body\u0001Font"))
            .AddSlide(s => s
                .WithHidden(true)
                .AddBullets(SingleBulletItem, configure: b => b.Bullet("•\u0001"))
                .AddTextBox("Hello", 1.0, 4.0, 4.0, 1.0, tb => tb.Language("en-US\u0001").FontFamily("Arial\u0001"))
                .AddModernComment("Alice", "Note", commentId: "cm\u0001id"));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        XDocument theme1 = ReadZipXmlEntry(pptx, "ppt/theme/theme1.xml");
        XDocument modernCm = ReadZipXmlEntry(pptx, "ppt/comments/modernComment1.xml");
        Assert.AreEqual("•", (string?)slide1.Descendants(A + "buChar").First().Attribute("char"));
        Assert.AreEqual("en-US", (string?)slide1.Descendants(A + "rPr").Last().Attribute("lang"));
        Assert.AreEqual("Arial", (string?)slide1.Descendants(A + "latin").Last().Attribute("typeface"));
        Assert.AreEqual("HeadingFont", (string?)theme1.Descendants(A + "majorFont").First().Element(A + "latin")?.Attribute("typeface"));
        Assert.AreEqual("cmid", (string?)modernCm.Descendants(P188 + "cm").First().Attribute("id"));
    }

    /// <summary>
    /// 驗證 SingleSlidePackageCodec.ExportSlide 會一併複製 theme1.xml 的非結構化圖片關係，不殘留懸空 r:embed（P23b）。
    /// </summary>
    [TestMethod]
    public void Given_DeckWhoseThemeReferencesImage_When_ExportSlideToSldx_Then_PreservesThemeImageAndRels()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create().AddSlide(s => s.Title("Theme Img")).ToBytes();
        byte[] patchedDeck = MutateZip(baseDeck, archive =>
        {
            WriteZipBytes(archive, "ppt/media/themeBg1.png", MinimalPngBytes);
            WriteZipXml(archive, "ppt/theme/_rels/theme1.xml.rels", new XDocument(
                new XElement(RelNs + "Relationships",
                    new XElement(RelNs + "Relationship",
                        new XAttribute("Id", "rId7"),
                        new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"),
                        new XAttribute("Target", "../media/themeBg1.png")))));
            XDocument themeDoc = ReadEntryXmlFromArchive(archive, "ppt/theme/theme1.xml");
            XElement bgFillLst = themeDoc.Descendants(A + "bgFillStyleLst").First();
            bgFillLst.Add(new XElement(A + "blipFill",
                new XElement(A + "blip", new XAttribute(R + "embed", "rId7")),
                new XElement(A + "stretch", new XElement(A + "fillRect"))));
            WriteZipXml(archive, "ppt/theme/theme1.xml", themeDoc);
        });

        // Act
        byte[] sldx = SingleSlidePackageCodec.ExportSlide(patchedDeck, 1);

        // Assert
        Assert.IsTrue(ZipHasEntry(sldx, "ppt/theme/_rels/theme1.xml.rels"));
        XDocument exportedTheme = ReadZipXmlEntry(sldx, "ppt/theme/theme1.xml");
        XDocument exportedThemeRels = ReadZipXmlEntry(sldx, "ppt/theme/_rels/theme1.xml.rels");
        string? blipRid = (string?)exportedTheme.Descendants(A + "blip").FirstOrDefault()?.Attribute(R + "embed");
        string? relTarget = (string?)exportedThemeRels.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Id"), blipRid, StringComparison.Ordinal))
            ?.Attribute("Target");
        Assert.IsFalse(string.IsNullOrEmpty(relTarget));
        string expectedPart = "ppt/" + relTarget!.TrimStart('.').TrimStart('/');
        Assert.IsTrue(ZipHasEntry(sldx, expectedPart));
    }

    /// <summary>
    /// 驗證 DuplicateSlide 複製含 customXmlProps 的投影片時會同步克隆 itemProps 並重新產生不重複的 ds:itemID（P23c）。
    /// </summary>
    [TestMethod]
    public void Given_SlideWithCustomXmlAndItemProps_When_DuplicateSlide_Then_ClonesCustomXmlPropsWithUniqueItemId()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.Title("CustomXml").AddCustomDataXml("<payload>v1</payload>"))
            .ToBytes();
        const string originalGuid = "{11111111-1111-4111-8111-111111111111}";
        byte[] deckWithProps = MutateZip(baseDeck, archive =>
        {
            WriteZipXml(archive, "customXml/itemProps1.xml", new XDocument(
                new XElement(DsNs + "datastoreItem",
                    new XAttribute(XNamespace.Xmlns + "ds", DsNs.NamespaceName),
                    new XAttribute(DsNs + "itemID", originalGuid))));
            WriteZipXml(archive, "customXml/_rels/item1.xml.rels", new XDocument(
                new XElement(RelNs + "Relationships",
                    new XElement(RelNs + "Relationship",
                        new XAttribute("Id", "rId1"),
                        new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXmlProps"),
                        new XAttribute("Target", "itemProps1.xml")))));
            XDocument ct = ReadEntryXmlFromArchive(archive, "[Content_Types].xml");
            ct.Root!.Add(new XElement(CtNs + "Override",
                new XAttribute("PartName", "/customXml/itemProps1.xml"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.customXmlProperties+xml")));
            WriteZipXml(archive, "[Content_Types].xml", ct);
        });

        // Act
        byte[] duplicated = PresentationTemplateEditor.Open(deckWithProps).DuplicateSlide(1).ToBytes();

        // Assert
        Assert.IsTrue(ZipHasEntry(duplicated, "customXml/itemProps1.xml"));
        Assert.IsTrue(ZipHasEntry(duplicated, "customXml/itemProps2.xml"));
        XDocument item2Rels = ReadZipXmlEntry(duplicated, "customXml/_rels/item2.xml.rels");
        string? item2PropsTarget = (string?)item2Rels.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship")
            ?.Attribute("Target");
        string? item1Id = (string?)ReadZipXmlEntry(duplicated, "customXml/itemProps1.xml").Root!.Attribute(DsNs + "itemID");
        string? item2Id = (string?)ReadZipXmlEntry(duplicated, "customXml/itemProps2.xml").Root!.Attribute(DsNs + "itemID");

        Assert.AreEqual("itemProps2.xml", item2PropsTarget);
        Assert.AreEqual(originalGuid, item1Id);
        Assert.IsFalse(string.IsNullOrEmpty(item2Id));
        Assert.AreNotEqual(item1Id, item2Id);
    }

    /// <summary>
    /// 驗證 AddTitleSlide 計算 WCAG 對比度時會採計 BackgroundGradient 起始色，淺色漸層封面自動切換為深色標題文字（P25）。
    /// </summary>
    [TestMethod]
    public void Given_LightGradientBackgroundOnTitleSlide_When_AddTitleSlide_Then_PicksDarkContrastingTitleColor()
    {
        // Arrange
        PresentationBuilder builder = MorionPresentation.Create()
            .AddTitleSlide(s => s
                .Title("Light Cover")
                .Subtitle("Readable Subtitle")
                .BackgroundGradient("FFFFFF", "F0F4F8"));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        XDocument theme1 = ReadZipXmlEntry(pptx, "ppt/theme/theme1.xml");
        XElement titleShape = slide1.Descendants(P + "sp")
            .First(sp => sp.Descendants(A + "t").Any(t => t.Value == "Light Cover"));
        string? titleColorHex = ResolveRunColorHex(titleShape.Descendants(A + "rPr").First(), theme1);
        Assert.IsFalse(string.IsNullOrEmpty(titleColorHex));
        Assert.IsTrue(DocumentColor.GetContrastRatio("FFFFFF", titleColorHex!) >= 4.5);
    }

    private static string? ResolveRunColorHex(XElement rPr, XDocument themeDoc)
    {
        XElement? solidFill = rPr.Element(A + "solidFill");
        if (solidFill is null) return null;
        string? srgb = (string?)solidFill.Element(A + "srgbClr")?.Attribute("val");
        if (!string.IsNullOrEmpty(srgb)) return srgb;
        string? scheme = (string?)solidFill.Element(A + "schemeClr")?.Attribute("val");
        if (string.IsNullOrEmpty(scheme)) return null;
        string mappedSlot = scheme switch { "tx1" => "dk1", "bg1" => "lt1", "tx2" => "dk2", "bg2" => "lt2", _ => scheme };
        XElement? slotEl = themeDoc.Descendants(A + "clrScheme").FirstOrDefault()?.Element(A + mappedSlot);
        return (string?)slotEl?.Element(A + "srgbClr")?.Attribute("val") ?? (string?)slotEl?.Element(A + "sysClr")?.Attribute("lastClr");
    }

    private static List<string> CollectAllModernCommentIds(byte[] zipBytes)
    {
        var ids = new List<string>();
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string norm = entry.FullName.Replace('\\', '/');
            if (!norm.StartsWith("ppt/comments/modernComment", StringComparison.OrdinalIgnoreCase) || !norm.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                continue;
            using Stream s = entry.Open();
            foreach (XElement el in XDocument.Load(s).Descendants())
                if (el.Name == P188 + "cm" || el.Name == P188 + "reply") ids.Add((string)el.Attribute("id")!);
        }
        return ids;
    }

    private static XDocument ReadZipXmlEntry(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        using Stream s = archive.Entries.First(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase)).Open();
        return XDocument.Load(s);
    }

    private static byte[] ReadZipBytes(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        using Stream s = archive.Entries.First(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase)).Open();
        using var copy = new MemoryStream();
        s.CopyTo(copy);
        return copy.ToArray();
    }

    private static bool ZipHasEntry(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        return archive.Entries.Any(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> ListZipEntries(byte[] zipBytes)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        return archive.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
    }

    private static byte[] PatchZipXmlEntry(byte[] zipBytes, string entryPath, Action<XDocument> mutator) =>
        MutateZip(zipBytes, archive => { XDocument doc = ReadEntryXmlFromArchive(archive, entryPath); mutator(doc); WriteZipXml(archive, entryPath, doc); });

    private static byte[] MutateZip(byte[] zipBytes, Action<ZipArchive> mutator)
    {
        using var ms = new MemoryStream();
        ms.Write(zipBytes, 0, zipBytes.Length);
        ms.Position = 0;
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true)) mutator(archive);
        return ms.ToArray();
    }

    private static XDocument ReadEntryXmlFromArchive(ZipArchive archive, string entryPath)
    {
        using Stream s = archive.Entries.First(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase)).Open();
        return XDocument.Load(s);
    }

    private static void WriteZipXml(ZipArchive archive, string entryPath, XDocument doc)
    {
        archive.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase))?.Delete();
        using Stream os = archive.CreateEntry(entryPath).Open();
        doc.Save(os);
    }

    private static void WriteZipBytes(ZipArchive archive, string entryPath, byte[] bytes)
    {
        archive.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase))?.Delete();
        using Stream os = archive.CreateEntry(entryPath).Open();
        os.Write(bytes, 0, bytes.Length);
    }

    private sealed class OversizedDummyStream(long totalBytes, bool canSeek) : Stream
    {
        private long _position;
        public override bool CanRead => true;
        public override bool CanSeek => canSeek;
        public override bool CanWrite => false;
        public override long Length => canSeek ? totalBytes : throw new NotSupportedException();
        public override long Position { get => _position; set => _position = canSeek ? value : throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            long remaining = totalBytes - _position;
            if (remaining <= 0) return 0;
            int toRead = (int)Math.Min(count, remaining);
            Array.Clear(buffer, offset, toRead);
            _position += toRead;
            return toRead;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long remaining = totalBytes - _position;
            if (remaining <= 0) return ValueTask.FromResult(0);
            int toRead = (int)Math.Min(buffer.Length, remaining);
            buffer.Span[..toRead].Clear();
            _position += toRead;
            return ValueTask.FromResult(toRead);
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
