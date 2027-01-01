using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Wordprocessing.StandaloneTests;

/// <summary>
/// 驗證 Cycle 3 深度稽核所發現之 5 項 Wordprocessing 缺陷（#12–#16）修復與回歸防禦。
/// </summary>
[TestClass]
public sealed class WordAsyncForegroundOffloadTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly string[] SingleListItem = ["Item A"];

    private static readonly byte[] TinyPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x60, 0x90, 0xC8, 0xF8,
        0x0F, 0x00, 0x02, 0x88, 0x01, 0x80, 0x71, 0x26,
        0x98, 0x4B, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45,
        0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82
    ];

    /// <summary>
    /// 驗證不含超連結或 SDT 且僅含零文字繪圖 run 之段落錄製追蹤修訂時，不會靜默刪除該繪圖並可於拒絕修訂後完整復原（#12）。
    /// </summary>
    [TestMethod]
    public void Given_PlainParagraphWithOnlyZeroTextDrawingRun_When_RecordingTrackedChange_Then_PreservesDrawingAndRecoversOnReject()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create().AddParagraph("Placeholder").ToBytes();
        byte[] drawingOnlyDocx = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement p = doc.Descendants(W + "p").First();
            p.Elements(W + "r").Remove();
            p.Add(new XElement(W + "r", new XElement(W + "drawing", new XElement(Wp + "inline"))));
        });
        DateTimeOffset ts = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

        // Act
        byte[] edited = MorionWord.RecordTrackedParagraphChange(drawingOnlyDocx, 0, "Caption", "Alice", ts);
        byte[] accepted = MorionWord.AcceptAllRevisions(edited);
        byte[] rejected = MorionWord.RejectAllRevisions(edited);

        // Assert
        Assert.AreEqual(1, ReadZipXmlEntry(edited, "word/document.xml").Descendants(W + "drawing").Count());
        Assert.AreEqual(1, ReadZipXmlEntry(accepted, "word/document.xml").Descendants(W + "drawing").Count());
        Assert.AreEqual(1, ReadZipXmlEntry(rejected, "word/document.xml").Descendants(W + "drawing").Count());
        Assert.AreEqual("Caption", MorionWord.Read(accepted).Paragraphs[0].Text);
        Assert.AreEqual(string.Empty, MorionWord.Read(rejected).Paragraphs[0].Text);
    }

    /// <summary>
    /// 驗證不含超連結之段落同時含零文字 footnoteReference 與一般文字 run 時，錄製追蹤修訂會保留註腳參照並追蹤文字變更（#12）。
    /// </summary>
    [TestMethod]
    public void Given_PlainParagraphWithZeroTextFootnoteReferenceAndText_When_RecordingTrackedChange_Then_PreservesFootnoteReferenceAndTracksTextEdit()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create().AddParagraph("Old").ToBytes();
        byte[] withFootnoteRef = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement p = doc.Descendants(W + "p").First();
            XElement firstRun = p.Elements(W + "r").First();
            firstRun.AddBeforeSelf(new XElement(W + "r",
                new XElement(W + "footnoteReference", new XAttribute(W + "id", "1"))));
        });
        DateTimeOffset ts = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

        // Act
        byte[] edited = MorionWord.RecordTrackedParagraphChange(withFootnoteRef, 0, "New", "Alice", ts);
        byte[] rejected = MorionWord.RejectAllRevisions(edited);

        // Assert
        XDocument editedXml = ReadZipXmlEntry(edited, "word/document.xml");
        XDocument rejectedXml = ReadZipXmlEntry(rejected, "word/document.xml");
        Assert.AreEqual(1, editedXml.Descendants(W + "footnoteReference").Count());
        Assert.AreEqual(1, rejectedXml.Descendants(W + "footnoteReference").Count());
        Assert.IsTrue(editedXml.Descendants(W + "delText").Any(e => e.Value == "Old"));
        Assert.AreEqual("Old", MorionWord.Read(rejected).Paragraphs[0].Text);
    }

    /// <summary>
    /// 驗證超連結之前帶有複合功能變數（begin/instrText/separate/t/end）之段落於起點插入文字時，完整保留 w:instrText 且不於功能變數代碼區內注入 w:ins（#13）。
    /// </summary>
    [TestMethod]
    public void Given_ComplexFieldBeforeHyperlink_When_RecordingTrackedInsertionAtStart_Then_PreservesInstrTextOutsideFieldCodeAndRecoversOnReject()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create()
            .AddParagraph(p => p.AddHyperlink(" Link", "https://example.com"))
            .ToBytes();
        byte[] withComplexField = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement p = doc.Descendants(W + "p").First();
            XElement hyperlink = p.Element(W + "hyperlink")!;
            hyperlink.AddBeforeSelf(
                new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "begin"))),
                new XElement(W + "r", new XElement(W + "instrText", new XAttribute(XNamespace.Xml + "space", "preserve"), " PAGE ")),
                new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "separate"))),
                new XElement(W + "r", new XElement(W + "t", "1")),
                new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "end"))));
        });
        DateTimeOffset ts = new(2026, 3, 2, 0, 0, 0, TimeSpan.Zero);

        // Act
        byte[] edited = MorionWord.RecordTrackedParagraphChange(withComplexField, 0, "Page 1 Link", "Alice", ts);
        byte[] accepted = MorionWord.AcceptAllRevisions(edited);
        byte[] rejected = MorionWord.RejectAllRevisions(edited);

        // Assert
        XDocument editedXml = ReadZipXmlEntry(edited, "word/document.xml");
        XElement editedP = editedXml.Descendants(W + "p").First();
        List<XElement> children = editedP.Elements().Where(e => e.Name != W + "pPr").ToList();
        int beginIdx = children.FindIndex(e => e.Element(W + "fldChar")?.Attribute(W + "fldCharType")?.Value == "begin");
        int instrIdx = children.FindIndex(e => e.Element(W + "instrText")?.Value == " PAGE ");
        int sepIdx = children.FindIndex(e => e.Element(W + "fldChar")?.Attribute(W + "fldCharType")?.Value == "separate");
        int insIdx = children.FindIndex(e => e.Name == W + "ins");

        Assert.IsTrue(beginIdx >= 0 && instrIdx == beginIdx + 1 && sepIdx == instrIdx + 1, "Complex field code sequence must remain contiguous.");
        Assert.IsTrue(insIdx > sepIdx, "Tracked insertion must not be injected between fldChar begin and separate.");
        Assert.AreEqual(1, editedXml.Descendants(W + "hyperlink").Count());
        Assert.AreEqual("Page 1 Link", MorionWord.Read(accepted).Paragraphs[0].Text);
        Assert.AreEqual("1 Link", MorionWord.Read(rejected).Paragraphs[0].Text);
        Assert.IsTrue(ReadZipXmlEntry(rejected, "word/document.xml").Descendants(W + "instrText").Any(e => e.Value == " PAGE "));
    }

    /// <summary>
    /// 驗證含超連結段落中若單一 run 同時包含可見文字與 w:instrText，取代可見文字時仍會透過 BuildPreservedNonTextRun 保留 w:instrText（#13）。
    /// </summary>
    [TestMethod]
    public void Given_MixedTextAndInstrTextRunBeforeHyperlink_When_RecordingTrackedReplacement_Then_PreservesInstrTextInBuiltRun()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create()
            .AddParagraph(p => p.AddText("Old").AddHyperlink(" Link", "https://example.com"))
            .ToBytes();
        byte[] withMixedRun = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement firstRun = doc.Descendants(W + "p").First().Elements(W + "r").First();
            firstRun.Add(new XElement(W + "instrText", new XAttribute(XNamespace.Xml + "space", "preserve"), " REF Target "));
        });
        DateTimeOffset ts = new(2026, 3, 2, 0, 0, 0, TimeSpan.Zero);

        // Act
        byte[] edited = MorionWord.RecordTrackedParagraphChange(withMixedRun, 0, "New Link", "Alice", ts);
        byte[] accepted = MorionWord.AcceptAllRevisions(edited);

        // Assert
        XDocument editedXml = ReadZipXmlEntry(edited, "word/document.xml");
        Assert.IsTrue(editedXml.Descendants(W + "instrText").Any(e => e.Value == " REF Target "));
        Assert.AreEqual("New Link", MorionWord.Read(accepted).Paragraphs[0].Text);
    }

    /// <summary>
    /// 驗證合併兩份於 document.xml 段落/表格列與 footnotes.xml 共享相同 w14:paraId 之文件時，所有重複 paraId 皆會重映射且符合 MS-DOCX 範圍（#14）。
    /// </summary>
    [TestMethod]
    public void Given_TwoDocumentsWithDuplicateBodyAndFootnoteParaIds_When_Merged_Then_RemapsCollidingParaIdsWithinValidRange()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create()
            .AddParagraph(p => p.AddText("Body").AddFootnote("Footnote text"))
            .AddTable(t => t.AddRow("Cell"))
            .ToBytes();
        byte[] withParaIds = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            EnsureXmlns(doc.Root!, "w14", W14.NamespaceName);
            doc.Descendants(W + "p").First().SetAttributeValue(W14 + "paraId", "1A2B3C41");
            doc.Descendants(W + "tr").First().SetAttributeValue(W14 + "paraId", "1A2B3C42");
        });
        withParaIds = PatchZipXmlEntry(withParaIds, "word/footnotes.xml", fnDoc =>
        {
            EnsureXmlns(fnDoc.Root!, "w14", W14.NamespaceName);
            XElement userFn = fnDoc.Root!.Elements(W + "footnote").Single(e => (string?)e.Attribute(W + "id") == "1");
            userFn.Element(W + "p")!.SetAttributeValue(W14 + "paraId", "1A2B3C43");
        });

        // Act
        byte[] merged = MorionWord.Merge([withParaIds, withParaIds]);
        XDocument mergedDoc = ReadZipXmlEntry(merged, "word/document.xml");
        XDocument mergedFn = ReadZipXmlEntry(merged, "word/footnotes.xml");

        // Assert
        List<string> allParaIds = mergedDoc.Descendants()
            .Concat(mergedFn.Descendants())
            .SelectMany(e => e.Attributes())
            .Where(a => a.Name.LocalName == "paraId" && !string.IsNullOrWhiteSpace(a.Value))
            .Select(a => a.Value)
            .ToList();
        Assert.AreEqual(6, allParaIds.Count);
        Assert.AreEqual(6, allParaIds.Distinct(StringComparer.OrdinalIgnoreCase).Count(), string.Join(", ", allParaIds));
        foreach (string pid in allParaIds)
        {
            Assert.AreEqual(8, pid.Length, $"Expected 8-hex-digit paraId, got '{pid}'.");
            uint parsed = uint.Parse(pid, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            Assert.IsTrue(parsed > 0u && parsed < 0x80000000u, $"paraId '{pid}' must satisfy 0 < v < 0x80000000.");
        }
    }

    /// <summary>
    /// 驗證第二份文件正文帶有與分配器首個種子（2A3B4C51）相同之 w14:paraId 且同時有衝突註解時，合併後正文與註解之 paraId 互不衝突且執行緒回覆鏈完整（#14）。
    /// </summary>
    [TestMethod]
    public void Given_Doc2BodyParaIdMatchingFirstAllocatorSeedWithCollidingComments_When_Merged_Then_EliminatesCrossPartParaIdCollisionAndPreservesThreadLink()
    {
        // Arrange
        byte[] doc1 = MorionWord.Create()
            .AddThreadedComment("Alpha", c => { c.Author = "Alice"; c.Text = "Root 1"; }, out int id1)
            .AddCommentReply(id1, "Bob", "Reply 1")
            .ToBytes();
        byte[] doc2 = MorionWord.Create()
            .AddThreadedComment("Beta", c => { c.Author = "Carol"; c.Text = "Root 2"; }, out int id2)
            .AddCommentReply(id2, "Dave", "Reply 2")
            .ToBytes();
        doc2 = PatchZipXmlEntry(doc2, "word/document.xml", doc =>
        {
            EnsureXmlns(doc.Root!, "w14", W14.NamespaceName);
            doc.Descendants(W + "p").First().SetAttributeValue(W14 + "paraId", "2A3B4C51");
        });

        // Act
        byte[] merged = MorionWord.Merge([doc1, doc2]);
        WordReadDocument readDoc = MorionWord.Read(merged);
        XDocument mergedBody = ReadZipXmlEntry(merged, "word/document.xml");
        XDocument mergedComments = ReadZipXmlEntry(merged, "word/comments.xml");

        // Assert
        List<string> allParaIds = mergedBody.Descendants()
            .Concat(mergedComments.Descendants())
            .SelectMany(e => e.Attributes())
            .Where(a => a.Name.LocalName == "paraId" && !string.IsNullOrWhiteSpace(a.Value))
            .Select(a => a.Value)
            .ToList();
        Assert.AreEqual(allParaIds.Count, allParaIds.Distinct(StringComparer.OrdinalIgnoreCase).Count(), string.Join(", ", allParaIds));
        Assert.AreEqual(4, readDoc.ThreadedComments.Count);
        WordReadThreadedCommentInfo root2 = readDoc.ThreadedComments.Single(c => c.Author == "Carol");
        WordReadThreadedCommentInfo reply2 = readDoc.ThreadedComments.Single(c => c.Author == "Dave");
        Assert.AreEqual(root2.CommentId, reply2.ParentCommentId);
    }

    /// <summary>
    /// 驗證多列表格迴圈之結束列同時含同名行內區段（["end{{/A}}", "{{#A}}Y{{/A}}"]）時，深度感知剝除僅移除配對關閉標籤而不損毀第二欄（#15）。
    /// </summary>
    [TestMethod]
    public void Given_MultiRowTableLoopWithInlineSameNameSectionOnClosingRow_When_Bound_Then_StripsMatchingCloseWithoutCorruptingInlineCell()
    {
        // Arrange
        byte[] templateBytes = MorionWord.Create()
            .AddTable(t => t
                .AddRow("{{#A}}{{V}}", "start")
                .AddRow("end{{/A}}", "{{#A}}Y{{/A}}"))
            .ToBytes();
        TemplateDataModel data = TemplateDataModel.Create().SetList("A",
        [
            TemplateDataModel.Create().Set("V", "One"),
            TemplateDataModel.Create().Set("V", "Two")
        ]);

        // Act
        byte[] bound = WordTemplateEditor.Open(templateBytes).BindData(data).ToBytes();
        WordReadDocument readDoc = MorionWord.Read(bound);

        // Assert
        Assert.AreEqual(1, readDoc.Tables.Count);
        List<string> rowTexts = readDoc.Tables[0].Rows
            .Select(r => string.Join("|", r.Cells.Select(c => c.Text)))
            .ToList();
        Assert.AreEqual(4, rowTexts.Count);
        Assert.AreEqual("One|start", rowTexts[0]);
        Assert.AreEqual("end|YY", rowTexts[1]);
        Assert.AreEqual("Two|start", rowTexts[2]);
        Assert.AreEqual("end|YY", rowTexts[3]);
    }

    /// <summary>
    /// 驗證多列表格迴圈之起始列前側欄位含已平衡之同名行內區段（["{{#A}}X{{/A}}", "{{#A}}{{V}}"]）時，僅剝除未閉合起始標籤而不損毀第一欄（#15）。
    /// </summary>
    [TestMethod]
    public void Given_MultiRowTableLoopWithBalancedInlineSectionBeforeOpenTag_When_Bound_Then_StripsUnclosedOpenWithoutCorruptingEarlierCell()
    {
        // Arrange
        byte[] templateBytes = MorionWord.Create()
            .AddTable(t => t
                .AddRow("{{#A}}X{{/A}}", "{{#A}}{{V}}")
                .AddRow("end{{/A}}", string.Empty))
            .ToBytes();
        TemplateDataModel data = TemplateDataModel.Create().SetList("A",
        [
            TemplateDataModel.Create().Set("V", "One"),
            TemplateDataModel.Create().Set("V", "Two")
        ]);

        // Act
        byte[] bound = WordTemplateEditor.Open(templateBytes).BindData(data).ToBytes();
        WordReadDocument readDoc = MorionWord.Read(bound);

        // Assert
        Assert.AreEqual(1, readDoc.Tables.Count);
        List<string> rowTexts = readDoc.Tables[0].Rows
            .Select(r => string.Join("|", r.Cells.Select(c => c.Text)))
            .ToList();
        Assert.AreEqual(4, rowTexts.Count);
        Assert.AreEqual("XX|One", rowTexts[0]);
        Assert.AreEqual("end|", rowTexts[1]);
        Assert.AreEqual("XX|Two", rowTexts[2]);
        Assert.AreEqual("end|", rowTexts[3]);
    }

    /// <summary>
    /// 驗證多列表格迴圈起始列內開啟第二層同名未閉合區段時，TryDetectMultiRowWordLoop 會以起始列後續標籤初始化深度並正確配對外層關閉列（#15）。
    /// </summary>
    [TestMethod]
    public void Given_MultiRowTableLoopWithNestedSameNameSectionOpeningOnStartRow_When_Bound_Then_SeedsDepthAndMatchesOuterCloseRow()
    {
        // Arrange
        byte[] templateBytes = MorionWord.Create()
            .AddTable(t => t
                .AddRow("{{#A}}{{V}}", "{{#A}}{{V}}")
                .AddRow("mid{{/A}}", string.Empty)
                .AddRow("end{{/A}}", "{{#A}}Z{{/A}}"))
            .ToBytes();
        TemplateDataModel data = TemplateDataModel.Create().SetList("A",
        [
            TemplateDataModel.Create().Set("V", "One"),
            TemplateDataModel.Create().Set("V", "Two")
        ]);

        // Act
        byte[] bound = WordTemplateEditor.Open(templateBytes).BindData(data).ToBytes();
        WordReadDocument readDoc = MorionWord.Read(bound);

        // Assert
        Assert.AreEqual(1, readDoc.Tables.Count);
        List<string> rowTexts = readDoc.Tables[0].Rows
            .Select(r => string.Join("|", r.Cells.Select(c => c.Text)))
            .ToList();
        Assert.AreEqual(10, rowTexts.Count);
        Assert.IsFalse(rowTexts.Any(r => r.Contains("{{", StringComparison.Ordinal) || r.Contains("}}", StringComparison.Ordinal)), string.Join(" ; ", rowTexts));
        Assert.AreEqual("end|ZZ", rowTexts[4]);
        Assert.AreEqual("end|ZZ", rowTexts[9]);
    }

    /// <summary>
    /// 驗證設定非有限值（NaN 或 Infinity）之 DefaultTabStopPt 與 HyphenationZonePt 時，應立即拋出 ArgumentOutOfRangeException（#16a）。
    /// </summary>
    [TestMethod]
    public void Given_NonFiniteDocumentSettingsTabStopOrHyphenationZone_When_Configuring_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        WordDocumentBuilder builder = MorionWord.Create();

        // Act
        Action tabInf = () => builder.WithDocumentSettings(s => s.DefaultTabStopPt = double.PositiveInfinity);
        Action tabNan = () => builder.WithDocumentSettings(s => s.DefaultTabStopPt = double.NaN);
        Action hyphInf = () => builder.WithDocumentSettings(s => s.HyphenationZonePt = double.PositiveInfinity);
        Action hyphNegInf = () => builder.WithDocumentSettings(s => s.HyphenationZonePt = double.NegativeInfinity);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(tabInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(tabNan);
        Assert.ThrowsException<ArgumentOutOfRangeException>(hyphInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(hyphNegInf);
    }

    /// <summary>
    /// 驗證自訂編號定義之 PictureBulletSizePt 與 IndentLeftPt 傳入 NaN 或 Infinity 時，應立即拋出 ArgumentOutOfRangeException（#16b）。
    /// </summary>
    [TestMethod]
    public void Given_NonFiniteCustomNumberingBulletSizeOrIndent_When_Configuring_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        WordDocumentBuilder builder = MorionWord.Create();

        // Act
        Action bulletNan = () => builder.AddCustomNumberedList(
            new WordCustomNumberingDefinition { PictureBulletBytes = TinyPng, PictureBulletSizePt = double.NaN }, SingleListItem);
        Action bulletInf = () => builder.AddCustomNumberedList(
            new WordCustomNumberingDefinition { PictureBulletBytes = TinyPng, PictureBulletSizePt = double.PositiveInfinity }, SingleListItem);
        Action indentNan = () => builder.AddCustomNumberedList(
            new WordCustomNumberingDefinition { IndentLeftPt = double.NaN }, SingleListItem);
        Action indentInf = () => builder.AddCustomNumberedList(
            new WordCustomNumberingDefinition { IndentLeftPt = double.PositiveInfinity }, SingleListItem);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(bulletNan);
        Assert.ThrowsException<ArgumentOutOfRangeException>(bulletInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(indentNan);
        Assert.ThrowsException<ArgumentOutOfRangeException>(indentInf);
    }

    /// <summary>
    /// 驗證傳統核取方塊表單欄位之 CheckBoxSizePt 傳入 NaN 或 Infinity 時，應立即拋出 ArgumentOutOfRangeException（#16c）。
    /// </summary>
    [TestMethod]
    public void Given_NonFiniteCheckBoxSizePt_When_ConfiguringLegacyFormField_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        WordDocumentBuilder builder = MorionWord.Create();

        // Act
        Action cbInf = () => builder.AddLegacyFormField(new WordLegacyFormFieldDefinition
        {
            Kind = WordLegacyFormFieldKind.CheckBox,
            CheckBoxSizePt = double.PositiveInfinity
        });
        Action cbNan = () => builder.AddLegacyFormField(new WordLegacyFormFieldDefinition
        {
            Kind = WordLegacyFormFieldKind.CheckBox,
            CheckBoxSizePt = double.NaN
        });

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(cbInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(cbNan);
    }

    /// <summary>
    /// 驗證頁面框線 AllEdges 與個別框線邊緣傳入 NaN 或 Infinity 寬度時，應立即拋出 ArgumentOutOfRangeException（#16d）。
    /// </summary>
    [TestMethod]
    public void Given_NonFinitePageBorderWidth_When_ConfiguringPageBorders_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        WordDocumentBuilder builder = MorionWord.Create();

        // Act
        Action allEdgesNan = () => builder.WithPageSetup(ps => ps.PageBorders(b => b.AllEdges("000000", double.NaN)));
        Action allEdgesInf = () => builder.WithPageSetup(ps => ps.PageBorders(b => b.AllEdges("000000", double.PositiveInfinity)));
        Action topEdgeNan = () => builder.WithPageSetup(ps => ps.PageBorders(b => b.Top = new WordBorderEdge(WordBorderStyle.Single, "000000", double.NaN)));

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(allEdgesNan);
        Assert.ThrowsException<ArgumentOutOfRangeException>(allEdgesInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(topEdgeNan);
    }

    /// <summary>
    /// 驗證浮動圖片錨點設定之水平／垂直位移與四向繞圖距離傳入 NaN 或 Infinity 時，應立即拋出 ArgumentOutOfRangeException（#16e）。
    /// </summary>
    [TestMethod]
    public void Given_NonFiniteFloatingImageOffsetsOrDistances_When_Configuring_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var img = new WordImageBuilder();

        // Act
        Action hOffNan = () => img.Floating(f => f.HorizontalOffsetInches = double.NaN);
        Action vOffInf = () => img.Floating(f => f.VerticalOffsetInches = double.PositiveInfinity);
        Action distTopNan = () => img.Floating(f => f.DistTopInches = double.NaN);
        Action distBottomInf = () => img.Floating(f => f.DistBottomInches = double.PositiveInfinity);
        Action distLeftNan = () => img.Floating(f => f.DistLeftInches = double.NaN);
        Action distRightNegInf = () => img.Floating(f => f.DistRightInches = double.NegativeInfinity);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(hOffNan);
        Assert.ThrowsException<ArgumentOutOfRangeException>(vOffInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(distTopNan);
        Assert.ThrowsException<ArgumentOutOfRangeException>(distBottomInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(distLeftNan);
        Assert.ThrowsException<ArgumentOutOfRangeException>(distRightNegInf);
    }

    /// <summary>
    /// 驗證所有設定、圖片項目符號、核取方塊表單、頁面框線與浮動圖片使用合法有限數值（含合法負位移）時，可產出無溢位且合法之 OOXML 套件（#16 正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_ValidFiniteSettingsNumberingCheckBoxBordersAndFloatingLayout_When_Built_Then_EmitsValidOoxmlWithoutOverflowOrNaN()
    {
        // Arrange
        WordDocumentBuilder builder = MorionWord.Create()
            .WithDocumentSettings(s =>
            {
                s.DefaultTabStopPt = 36.0;
                s.HyphenationZonePt = 18.0;
            })
            .WithPageSetup(ps => ps.PageBorders(b => b.AllEdges("1F4E79", 1.5)))
            .AddCustomNumberedList(new WordCustomNumberingDefinition
            {
                NumberFormat = "bullet",
                LevelText = "\uF0B7",
                PictureBulletBytes = TinyPng,
                PictureBulletSizePt = 10.0,
                IndentLeftPt = 36.0
            }, SingleListItem)
            .AddLegacyFormField(new WordLegacyFormFieldDefinition
            {
                Kind = WordLegacyFormFieldKind.CheckBox,
                Name = "AcceptTerms",
                CheckBoxSizePt = 12.0,
                Checked = true
            })
            .AddImage(TinyPng, i => i.WidthInches(1.0).Floating(f =>
            {
                f.WrapStyle = WordImageWrapStyle.Square;
                f.HorizontalOffsetInches = -0.25;
                f.VerticalOffsetInches = 0.5;
                f.DistTopInches = 0.1;
                f.DistBottomInches = 0.1;
                f.DistLeftInches = 0.125;
                f.DistRightInches = 0.125;
            }));

        // Act
        byte[] docx = builder.ToBytes();
        using var ms = new MemoryStream(docx, writable: false);
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(ms);
        XDocument settingsDoc = ReadZipXmlEntry(docx, "word/settings.xml");
        XDocument numberingDoc = ReadZipXmlEntry(docx, "word/numbering.xml");
        XDocument documentDoc = ReadZipXmlEntry(docx, "word/document.xml");
        string numberingXml = numberingDoc.ToString(SaveOptions.DisableFormatting);
        string documentXml = documentDoc.ToString(SaveOptions.DisableFormatting);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues.Select(i => $"{i.Code}:{i.Message}")));
        Assert.AreEqual("720", (string?)settingsDoc.Descendants(W + "defaultTabStop").Single().Attribute(W + "val"));
        Assert.AreEqual("360", (string?)settingsDoc.Descendants(W + "hyphenationZone").Single().Attribute(W + "val"));
        StringAssert.Contains(numberingXml, "width:10pt;height:10pt");
        Assert.AreEqual("24", (string?)documentDoc.Descendants(W + "checkBox").Single().Element(W + "size")?.Attribute(W + "val"));
        Assert.AreEqual("12", (string?)documentDoc.Descendants(W + "pgBorders").Single().Element(W + "top")?.Attribute(W + "sz"));
        Assert.AreEqual("-228600", documentDoc.Descendants(Wp + "posOffset").First().Value);
        Assert.IsFalse(documentXml.Contains("-2147483648", StringComparison.Ordinal));
        Assert.IsFalse(documentXml.Contains("-9223372036854775808", StringComparison.Ordinal));
        Assert.IsFalse(numberingXml.Contains("NaN", StringComparison.Ordinal));
    }

    private static void EnsureXmlns(XElement root, string prefix, string namespaceUri)
    {
        if (root.Attribute(XNamespace.Xmlns + prefix) is null)
        {
            root.Add(new XAttribute(XNamespace.Xmlns + prefix, namespaceUri));
        }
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

    private static XDocument ReadZipXmlEntry(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry entry = archive.Entries.First(e =>
            string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
        using Stream s = entry.Open();
        return XDocument.Load(s);
    }
}
