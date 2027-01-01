using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Diagrams;
using Morion.Document.Export;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Wordprocessing.StandaloneTests;

/// <summary>
/// 驗證 Cycle 2 深度稽核所發現之 17 項 Wordprocessing 缺陷（#15–#31）修復與回歸防禦。
/// </summary>
[TestClass]
public sealed class WordReaderAndWriterFidelityTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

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
    /// 驗證拒絕同時包含 w:pPrChange 與巢狀 w:rPrChange/w:sectPrChange 之段落屬性修訂時，所有巢狀屬性變更皆會被完整拒絕（#15）。
    /// </summary>
    [TestMethod]
    public void Given_PPrChangeWithNestedRPrChangeAndSectPrChange_When_RejectAllRevisions_Then_RemovesAllNestedPropertyChanges()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create().AddParagraph("Tracked props").ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement p = doc.Descendants(W + "p").First();
            p.Element(W + "pPr")?.Remove();
            p.AddFirst(new XElement(W + "pPr",
                new XElement(W + "rPr",
                    new XElement(W + "b"),
                    new XElement(W + "rPrChange",
                        new XAttribute(W + "id", "10"),
                        new XAttribute(W + "author", "Alice"),
                        new XAttribute(W + "date", "2026-01-01T00:00:00Z"),
                        new XElement(W + "rPr"))),
                new XElement(W + "sectPr",
                    new XElement(W + "sectPrChange",
                        new XAttribute(W + "id", "11"),
                        new XAttribute(W + "author", "Alice"),
                        new XAttribute(W + "date", "2026-01-01T00:00:00Z"),
                        new XElement(W + "sectPr"))),
                new XElement(W + "pPrChange",
                    new XAttribute(W + "id", "12"),
                    new XAttribute(W + "author", "Alice"),
                    new XAttribute(W + "date", "2026-01-01T00:00:00Z"),
                    new XElement(W + "pPr"))));
        });

        // Act
        byte[] rejected = MorionWord.RejectAllRevisions(patched);
        IReadOnlyList<WordTrackedRevision> remaining = MorionWord.ReadRevisions(rejected);

        // Assert
        Assert.AreEqual(0, remaining.Count);
        XDocument docXml = ReadZipXmlEntry(rejected, "word/document.xml");
        Assert.IsFalse(docXml.Descendants(W + "pPrChange").Any());
        Assert.IsFalse(docXml.Descendants(W + "rPrChange").Any());
        Assert.IsFalse(docXml.Descendants(W + "sectPrChange").Any());
    }

    /// <summary>
    /// 驗證含超連結段落前端帶有零文字之非文字 run（如 w:drawing 或 w:footnoteReference）時，於起點錄製插入修訂不會刪除該元素（#16）。
    /// </summary>
    [TestMethod]
    public void Given_ParagraphWithZeroTextDrawingAndHyperlink_When_RecordingTrackedInsertionAtStart_Then_PreservesDrawingAndRecoversOnReject()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create()
            .AddParagraph(p => p.AddText("Hi").AddHyperlink("Link", "https://example.com"))
            .ToBytes();
        byte[] withDrawing = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement p = doc.Descendants(W + "p").First();
            XElement firstRun = p.Elements(W + "r").First();
            firstRun.AddBeforeSelf(
                new XElement(W + "r", new XElement(W + "drawing", new XElement(Wp + "inline"))),
                new XElement(W + "r", new XElement(W + "footnoteReference", new XAttribute(W + "id", "1"))));
        });

        // Act
        byte[] edited = MorionWord.RecordTrackedParagraphChange(
            withDrawing, 0, "New HiLink", "Alice", new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero));
        byte[] rejected = MorionWord.RejectAllRevisions(edited);

        // Assert
        XDocument editedXml = ReadZipXmlEntry(edited, "word/document.xml");
        XDocument rejectedXml = ReadZipXmlEntry(rejected, "word/document.xml");
        Assert.AreEqual(1, editedXml.Descendants(W + "drawing").Count());
        Assert.AreEqual(1, editedXml.Descendants(W + "footnoteReference").Count());
        Assert.AreEqual(1, rejectedXml.Descendants(W + "drawing").Count());
        Assert.AreEqual("HiLink", MorionWord.Read(rejected).Paragraphs[0].Text);
    }

    /// <summary>
    /// 驗證僅拒絕表格列刪除修訂（w:trPr/w:del）而保留其內部未決巢狀 w:del 時，巢狀 w:del 仍保有合法之 w:delText（#17）。
    /// </summary>
    [TestMethod]
    public void Given_DeletedTableRowContainingUndecidedNestedDeletion_When_RejectingOnlyRowDeletion_Then_PreservesNestedDelText()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create()
            .AddTable(t => t.AddRow("Cell"))
            .ToBytes();
        byte[] withRevs = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement tr = doc.Descendants(W + "tr").First();
            tr.AddFirst(new XElement(W + "trPr",
                new XElement(W + "del",
                    new XAttribute(W + "id", "1"),
                    new XAttribute(W + "author", "Alice"),
                    new XAttribute(W + "date", "2026-01-01T00:00:00Z"))));
            XElement p = tr.Descendants(W + "p").First();
            p.Elements(W + "r").Remove();
            p.Add(
                new XElement(W + "r", new XElement(W + "delText", "RowCell")),
                new XElement(W + "del",
                    new XAttribute(W + "id", "2"),
                    new XAttribute(W + "author", "Bob"),
                    new XAttribute(W + "date", "2026-01-02T00:00:00Z"),
                    new XElement(W + "r", new XElement(W + "delText", "NestedOld"))));
        });

        // Act
        byte[] result = MorionWord.ApplyRevisionDecisions(withRevs, [new WordRevisionDecision("1", Accept: false)]);

        // Assert
        XDocument resultXml = ReadZipXmlEntry(result, "word/document.xml");
        XElement nestedDel = resultXml.Descendants(W + "del").Single(d => (string?)d.Attribute(W + "id") == "2");
        Assert.AreEqual("NestedOld", nestedDel.Descendants(W + "delText").Single().Value);
        Assert.IsFalse(nestedDel.Descendants(W + "t").Any());
        Assert.IsTrue(resultXml.Descendants(W + "t").Any(t => t.Value == "RowCell"));
    }

    /// <summary>
    /// 驗證合併無編號之基底文件與含圖片項目符號清單之第二份文件時，會完整複製 numbering.xml.rels 與圖片媒體（#18 空基底分支）。
    /// </summary>
    [TestMethod]
    public void Given_EmptyBaseAndPictureBulletSecondDoc_When_Merged_Then_CopiesNumberingRelsAndMedia()
    {
        // Arrange
        byte[] doc1 = MorionWord.Create().AddParagraph("Plain base").ToBytes();
        byte[] doc2 = MorionWord.Create().AddPictureBulletList(TinyPng, ["Item A"]).ToBytes();

        // Act
        byte[] merged = MorionWord.Merge([doc1, doc2]);
        using var ms = new MemoryStream(merged, writable: false);
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(ms);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues.Select(i => $"{i.Code}:{i.Message}")));
        XDocument numXml = ReadZipXmlEntry(merged, "word/numbering.xml");
        XDocument numRels = ReadZipXmlEntry(merged, "word/_rels/numbering.xml.rels");
        string? rid = numXml.Descendants().First(e => e.Name.LocalName == "imagedata").Attribute(R + "id")?.Value;
        Assert.IsFalse(string.IsNullOrEmpty(rid));
        Assert.IsTrue(numRels.Descendants().Any(e => e.Name.LocalName == "Relationship" && (string?)e.Attribute("Id") == rid));
    }

    /// <summary>
    /// 驗證合併兩份皆含圖片項目符號清單之文件時，w:numPicBullet 置於 w:abstractNum 之前並正確重映射 numPicBulletId、r:id 與 lvlPicBulletId（#18 合併分支）。
    /// </summary>
    [TestMethod]
    public void Given_TwoPictureBulletDocuments_When_Merged_Then_RemapsNumPicBulletAndLvlPicBulletIdsWithoutCollision()
    {
        // Arrange
        byte[] doc1 = MorionWord.Create().AddPictureBulletList(TinyPng, ["First A"]).ToBytes();
        byte[] doc2 = MorionWord.Create().AddPictureBulletList(TinyPng, ["Second B"]).ToBytes();

        // Act
        byte[] merged = MorionWord.Merge([doc1, doc2]);
        using var ms = new MemoryStream(merged, writable: false);
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(ms);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues.Select(i => $"{i.Code}:{i.Message}")));
        XDocument numXml = ReadZipXmlEntry(merged, "word/numbering.xml");
        List<XElement> topChildren = numXml.Root!.Elements().ToList();
        int lastPicIdx = topChildren.FindLastIndex(e => e.Name == W + "numPicBullet");
        int firstAbsIdx = topChildren.FindIndex(e => e.Name == W + "abstractNum");
        Assert.IsTrue(lastPicIdx >= 1 && lastPicIdx < firstAbsIdx);

        HashSet<string?> picIds = numXml.Root.Elements(W + "numPicBullet").Select(e => (string?)e.Attribute(W + "numPicBulletId")).ToHashSet();
        HashSet<string?> lvlPicIds = numXml.Root.Descendants(W + "lvlPicBulletId").Select(e => (string?)e.Attribute(W + "val")).ToHashSet();
        Assert.AreEqual(2, picIds.Count);
        Assert.IsTrue(lvlPicIds.SetEquals(picIds));
    }

    /// <summary>
    /// 驗證合併含同名書籤（如 page 或 ref）且交叉參照指令名稱含該子字串（PAGEREF page / REF ref）之文件時，僅改寫目標書籤而不損毀指令（#19）。
    /// </summary>
    [TestMethod]
    public void Given_TwoDocumentsWithCollidingPageBookmarkAndPageRefField_When_Merged_Then_RewritesTargetWithoutCorruptingCommand()
    {
        // Arrange
        byte[] doc1 = MorionWord.Create()
            .AddBookmark("page", "Target 1")
            .AddBookmark("ref", "Ref 1")
            .ToBytes();
        byte[] doc2 = MorionWord.Create()
            .AddBookmark("page", "Target 2")
            .AddBookmark("ref", "Ref 2")
            .AddParagraph(p => p
                .AddCrossReference("page", WordCrossReferenceKind.PageNumber)
                .AddText(" ")
                .AddCrossReference("ref", WordCrossReferenceKind.Text))
            .ToBytes();

        // Act
        byte[] merged = MorionWord.Merge([doc1, doc2]);
        XDocument mergedXml = ReadZipXmlEntry(merged, "word/document.xml");

        // Assert
        List<string> instrs = mergedXml.Descendants(W + "instrText").Select(e => e.Value).ToList();
        Assert.IsTrue(instrs.Any(s => s.Contains("PAGEREF page_2", StringComparison.Ordinal)), string.Join(" | ", instrs));
        Assert.IsTrue(instrs.Any(s => s.Contains("REF ref_2", StringComparison.Ordinal)), string.Join(" | ", instrs));
        Assert.IsFalse(instrs.Any(s => s.Contains("page_2REF", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// 驗證合併兩份皆含現代執行緒註解與回覆之文件時，完整合併 commentsExtended/commentsIds/commentsExtensible 與 people.xml，並消除 paraId/durableId 衝突（#20）。
    /// </summary>
    [TestMethod]
    public void Given_TwoDocumentsWithThreadedCommentsAndReplies_When_Merged_Then_PreservesBothThreadsUniqueIdsAndPeople()
    {
        // Arrange
        byte[] doc1 = MorionWord.Create()
            .AddThreadedComment("Alpha", c => { c.Author = "Alice"; c.Text = "Root 1"; c.IsResolved = true; c.UserId = "alice@example.com"; }, out int id1)
            .AddCommentReply(id1, "Bob", "Reply 1", userId: "bob@example.com")
            .ToBytes();
        byte[] doc2 = MorionWord.Create()
            .AddThreadedComment("Beta", c => { c.Author = "Carol"; c.Text = "Root 2"; c.UserId = "carol@example.com"; }, out int id2)
            .AddCommentReply(id2, "Dave", "Reply 2", isResolved: true, userId: "dave@example.com")
            .ToBytes();

        // Act
        byte[] merged = MorionWord.Merge([doc1, doc2]);
        WordReadDocument readDoc = MorionWord.Read(merged);

        // Assert
        Assert.AreEqual(4, readDoc.ThreadedComments.Count);
        Assert.AreEqual(4, readDoc.ThreadedComments.Select(c => c.ParaId).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.AreEqual(4, readDoc.ThreadedComments.Select(c => c.DurableId).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        WordReadThreadedCommentInfo root2 = readDoc.ThreadedComments.Single(c => c.Author == "Carol");
        WordReadThreadedCommentInfo reply2 = readDoc.ThreadedComments.Single(c => c.Author == "Dave");
        Assert.AreEqual(root2.CommentId, reply2.ParentCommentId);
        Assert.IsTrue(reply2.IsResolved);
        Assert.IsTrue(readDoc.People.Any(p => p.Author == "Carol" && p.UserId == "carol@example.com"));
        Assert.IsTrue(readDoc.People.Any(p => p.Author == "Dave" && p.UserId == "dave@example.com"));
    }

    /// <summary>
    /// 驗證透過 WordTemplateEditor.AppendParagraph 附加富文字註腳、富文字尾註與執行緒註解時，能正確寫入所有部件與現代註解配套部件（#21）。
    /// </summary>
    [TestMethod]
    public void Given_TemplateEditorAppendingRichNotesAndThreadedComment_When_SavedAndRead_Then_PersistsAllNotesAndModernCommentParts()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create().AddParagraph("Base body").ToBytes();
        var commentOpts = new WordThreadedCommentOptions
        {
            Author = "Eve",
            Text = "Template threaded comment",
            IsResolved = true,
            UserId = "eve@example.com"
        };

        // Act
        byte[] updated = WordTemplateEditor.Open(baseDocx)
            .AppendParagraph(p => p
                .AddText("Edited")
                .AddRichFootnote(fn => fn.AddText("Rich footnote body"))
                .AddRichEndnote(en => en.AddText("Rich endnote body"))
                .AddThreadedComment("Target", commentOpts))
            .ToBytes();
        WordReadDocument readDoc = MorionWord.Read(updated);
        using var ms = new MemoryStream(updated, writable: false);
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(ms);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues.Select(i => $"{i.Code}:{i.Message}")));
        Assert.AreEqual(1, readDoc.Footnotes.Count);
        StringAssert.Contains(readDoc.Footnotes[0].Text, "Rich footnote body");
        Assert.AreEqual(1, readDoc.Endnotes.Count);
        StringAssert.Contains(readDoc.Endnotes[0].Text, "Rich endnote body");
        Assert.AreEqual(1, readDoc.ThreadedComments.Count);
        Assert.IsTrue(readDoc.ThreadedComments[0].IsResolved);
        Assert.IsTrue(readDoc.People.Any(p => p.Author == "Eve"));
    }

    /// <summary>
    /// 驗證富文字註腳、尾註與註解內含超連結時，會於對應部件建立合法超連結關係並正確防護遞迴巢狀註腳（#22）。
    /// </summary>
    [TestMethod]
    public void Given_RichFootnoteAndThreadedCommentWithHyperlinks_When_BuiltAndRead_Then_PreservesHyperlinkRelationshipsAndGuardsRecursiveNotes()
    {
        // Arrange
        WordDocumentBuilder builder = MorionWord.Create()
            .AddParagraph("Main")
            .AddRichFootnote(fn => fn
                .AddHyperlink("RefSite", "https://example.org/fn")
                .AddFootnote("Ignored recursive footnote"))
            .AddThreadedComment("Anchor", c =>
            {
                c.Author = "Alice";
                c.AddParagraph(p => p
                    .AddHyperlink("CommentLink", "https://example.org/cm")
                    .AddComment("Nested", "Ignored recursive comment"));
            }, out _);

        // Act
        byte[] docx = builder.ToBytes();
        WordReadDocument readDoc = MorionWord.Read(docx);
        using var ms = new MemoryStream(docx, writable: false);
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(ms);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues.Select(i => $"{i.Code}:{i.Message}")));
        Assert.AreEqual(1, readDoc.Footnotes.Count);
        Assert.IsTrue(readDoc.Footnotes[0].Paragraphs[0].Runs.Any(r => r.HyperlinkUri == "https://example.org/fn"));
        Assert.AreEqual(1, readDoc.ThreadedComments.Count);
        Assert.IsTrue(readDoc.ThreadedComments[0].Paragraphs[0].Runs.Any(r => r.HyperlinkUri == "https://example.org/cm"));
    }

    /// <summary>
    /// 驗證於執行緒註解之前先加入一般註解時，執行緒根註解仍保留預先配置之 commentId，回覆亦維持正確父子連結（#23）。
    /// </summary>
    [TestMethod]
    public void Given_SimpleCommentBeforeThreadedCommentAndReply_When_BuiltAndRead_Then_PreservesThreadedCommentIdAndParentLink()
    {
        // Arrange
        WordDocumentBuilder builder = MorionWord.Create()
            .AddParagraph(p => p.AddComment("SimpleAnchor", "Simple note"))
            .AddThreadedComment("ThreadAnchor", c => { c.Author = "Bob"; c.Text = "Thread root"; }, out int threadId)
            .AddCommentReply(threadId, "Carol", "Thread reply");

        // Act
        byte[] docx = builder.ToBytes();
        WordReadDocument readDoc = MorionWord.Read(docx);

        // Assert
        Assert.AreEqual(3, readDoc.ThreadedComments.Count);
        WordReadThreadedCommentInfo root = readDoc.ThreadedComments.Single(c => c.Author == "Bob");
        WordReadThreadedCommentInfo reply = readDoc.ThreadedComments.Single(c => c.Author == "Carol");
        Assert.AreEqual(threadId.ToString(System.Globalization.CultureInfo.InvariantCulture), root.CommentId);
        Assert.AreEqual(root.CommentId, reply.ParentCommentId);
    }

    /// <summary>
    /// 驗證多列表格迴圈內含巢狀單列表格迴圈時，外層與內層迴圈皆能正確遞迴展開且無殘留標籤（#24a）。
    /// </summary>
    [TestMethod]
    public void Given_MultiRowTableLoopContainingNestedSingleRowLoop_When_Bound_Then_ExpandsOuterAndInnerLoops()
    {
        // Arrange
        byte[] templateBytes = MorionWord.Create()
            .AddTable(t => t
                .AddRow("{{#Groups}}", "")
                .AddRow("Group: {{Name}}", "")
                .AddRow("{{#Items}}{{Title}}", "{{Price}}{{/Items}}")
                .AddRow("{{/Groups}}", ""))
            .ToBytes();

        var data = TemplateDataModel.Create().SetList("Groups",
        [
            TemplateDataModel.Create()
                .Set("Name", "Fruit")
                .SetList("Items",
                [
                    TemplateDataModel.Create().Set("Title", "Apple").Set("Price", "10"),
                    TemplateDataModel.Create().Set("Title", "Pear").Set("Price", "20")
                ]),
            TemplateDataModel.Create()
                .Set("Name", "EmptyGroup")
                .SetList("Items", Array.Empty<TemplateDataModel>())
        ]);

        // Act
        byte[] bound = WordTemplateEditor.Open(templateBytes).BindData(data).ToBytes();
        WordReadDocument readDoc = MorionWord.Read(bound);

        // Assert
        Assert.AreEqual(1, readDoc.Tables.Count);
        List<string> rowTexts = readDoc.Tables[0].Rows.Select(r => string.Join("|", r.Cells.Select(c => c.Text))).ToList();
        Assert.AreEqual(4, rowTexts.Count);
        Assert.AreEqual("Group: Fruit|", rowTexts[0]);
        Assert.AreEqual("Apple|10", rowTexts[1]);
        Assert.AreEqual("Pear|20", rowTexts[2]);
        Assert.AreEqual("Group: EmptyGroup|", rowTexts[3]);
    }

    /// <summary>
    /// 驗證單列表格包含相鄰同名區段標籤（[{{#A}}x | {{/A}} | {{#A}}y{{/A}}]）時，正向深度追蹤會配對最近關閉標籤而不損毀第三欄（#24b）。
    /// </summary>
    [TestMethod]
    public void Given_SingleRowWithSiblingSameNameSections_When_Bound_Then_MatchesNearestClosingTagWithoutCorruptingSiblingCell()
    {
        // Arrange
        byte[] templateBytes = MorionWord.Create()
            .AddTable(t => t.AddRow("{{#A}}{{V}}", "{{/A}}", "{{#A}}Y{{/A}}"))
            .ToBytes();
        var data = TemplateDataModel.Create().SetList("A",
        [
            TemplateDataModel.Create().Set("V", "One"),
            TemplateDataModel.Create().Set("V", "Two")
        ]);

        // Act
        byte[] bound = WordTemplateEditor.Open(templateBytes).BindData(data).ToBytes();
        WordReadDocument readDoc = MorionWord.Read(bound);

        // Assert
        Assert.AreEqual(2, readDoc.Tables[0].Rows.Count);
        Assert.AreEqual("One", readDoc.Tables[0].Rows[0].Cells[0].Text);
        Assert.AreEqual(string.Empty, readDoc.Tables[0].Rows[0].Cells[1].Text);
        Assert.AreEqual("YY", readDoc.Tables[0].Rows[0].Cells[2].Text);
        Assert.AreEqual("Two", readDoc.Tables[0].Rows[1].Cells[0].Text);
    }

    /// <summary>
    /// 驗證符合 ECMA-376 之負值固定邊界（w:pgMar/@w:top="-1440"）於範本編輯與 C# 匯出時取絕對值而不拋例外（#25）。
    /// </summary>
    [TestMethod]
    public void Given_DocumentWithNegativeSignedPgMar_When_EditedAndExportedToCSharp_Then_UsesAbsoluteMarginsWithoutThrowing()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create().AddParagraph("Signed margin").ToBytes();
        byte[] signedDocx = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement pgMar = doc.Descendants(W + "pgMar").First();
            pgMar.SetAttributeValue(W + "top", "-1440");
            pgMar.SetAttributeValue(W + "bottom", "-1440");
        });

        // Act
        byte[] edited = WordTemplateEditor.Open(signedDocx)
            .AppendTable(t => t.AddRow("OK"))
            .ToBytes();
        DocumentCSharpExportResult csResult = MorionWord.ConvertToCSharp(signedDocx);

        // Assert
        Assert.AreEqual(1, MorionWord.Read(edited).Tables.Count);
        StringAssert.Contains(csResult.Code, ".MarginsInches(1.0,");
        Assert.IsFalse(csResult.Code.Contains(".MarginsInches(-", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證含非有限值（Infinity）之 w:pgSz 與 w:sz 屬性時，WordCSharpConverter 會安全略過而非產出無法編譯之 Infinity 程式碼（#25）。
    /// </summary>
    [TestMethod]
    public void Given_DocumentWithInfinitePgSzAndRunSz_When_ConvertedToCSharp_Then_SkipsNonFiniteAttributes()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create().AddParagraph(p => p.AddRun("Hello", r => r.FontSize(12))).ToBytes();
        byte[] poisoned = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            doc.Descendants(W + "pgSz").First().SetAttributeValue(W + "w", "Infinity");
            doc.Descendants(W + "sz").First().SetAttributeValue(W + "val", "Infinity");
        });

        // Act
        DocumentCSharpExportResult csResult = MorionWord.ConvertToCSharp(poisoned);

        // Assert
        Assert.IsFalse(csResult.Code.Contains("Infinity", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(csResult.Code.Contains("NaN", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(csResult.Code, "Hello");
    }

    /// <summary>
    /// 驗證置於 RichText 內容控制項內之 SmartTag 會在 mc:AlternateContent 本身宣告 xmlns:mst，確保 Requires="mst" 前綴合法（#26）。
    /// </summary>
    [TestMethod]
    public void Given_SmartTagInsideRichContentControl_When_Built_Then_DeclaresMstXmlnsOnAlternateContent()
    {
        // Arrange
        WordDocumentBuilder builder = MorionWord.Create()
            .AddContentControl(c =>
            {
                c.Kind = WordContentControlKind.RichText;
                c.AddRichParagraph(p => p.AddSmartTag("Acme", "urn:example", "org"));
            });

        // Act
        byte[] docx = builder.ToBytes();
        XDocument docXml = ReadZipXmlEntry(docx, "word/document.xml");

        // Assert
        XElement altContent = docXml.Descendants(Mc + "AlternateContent").Single();
        Assert.AreEqual("urn:schemas-microsoft-com:office:smarttags", (string?)altContent.Attribute(XNamespace.Xmlns + "mst"));
        Assert.IsNotNull(altContent.GetNamespaceOfPrefix("mst"));
    }

    /// <summary>
    /// 驗證最終 w:sectPr 內嵌歷史 w:sectPrChange/w:sectPr 時，讀取器、範本編輯器、HTML 與 C# 匯出器皆僅操作現行活體 sectPr（#27）。
    /// </summary>
    [TestMethod]
    public void Given_FinalSectPrContainingHistoricalSectPrChange_When_ReadEditedAndExported_Then_UsesOnlyLiveSectPr()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create()
            .WithPageSetup(ps => ps.VerticalRightToLeft())
            .AddParagraph("Vertical live section")
            .ToBytes();
        byte[] withHistory = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement liveSectPr = doc.Root!.Element(W + "body")!.Element(W + "sectPr")!;
            liveSectPr.Add(new XElement(W + "sectPrChange",
                new XAttribute(W + "id", "50"),
                new XAttribute(W + "author", "Hist"),
                new XAttribute(W + "date", "2026-01-01T00:00:00Z"),
                new XElement(W + "sectPr")));
        });

        // Act
        WordReadDocument readDoc = MorionWord.Read(withHistory);
        string html = MorionWord.ConvertToHtml(withHistory);
        DocumentCSharpExportResult cs = MorionWord.ConvertToCSharp(withHistory);
        byte[] withWatermark = WordTemplateEditor.Open(withHistory).SetWatermark("LIVE").ToBytes();

        // Assert
        Assert.AreEqual(WordWritingDirection.VerticalRightToLeft, readDoc.WritingDirection);
        StringAssert.Contains(html, "writing-mode:vertical-rl;");
        StringAssert.Contains(cs.Code, "WordWritingDirection.VerticalRightToLeft");
        XDocument wmDoc = ReadZipXmlEntry(withWatermark, "word/document.xml");
        XElement histSectPr = wmDoc.Descendants(W + "sectPrChange").Single().Element(W + "sectPr")!;
        Assert.IsFalse(histSectPr.Elements(W + "headerReference").Any());
    }

    /// <summary>
    /// 驗證 WordImageBuilder、WordTemplateEditor 圖片 API 與 WordDocumentBuilder 收到 NaN 或 Infinity 尺寸時應立即拋出 ArgumentOutOfRangeException（#28）。
    /// </summary>
    [TestMethod]
    public void Given_NaNOrInfinityOnImageAndBuilderDimensions_When_Configuring_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create().AddParagraph("Img").ToBytes();
        var imgBuilder = new WordImageBuilder();
        WordDocumentBuilder docBuilder = MorionWord.Create();
        WordTemplateEditor editor = WordTemplateEditor.Open(baseDocx);

        // Act
        Action imgWidthNan = () => imgBuilder.WidthInches(double.NaN);
        Action imgHeightInf = () => imgBuilder.HeightInches(double.PositiveInfinity);
        Action imgMaxInf = () => imgBuilder.MaxWidthInches(double.PositiveInfinity);
        Action tplImgNan = () => editor.AppendImage(TinyPng, double.NaN);
        Action tplStartInf = () => editor.InsertImageAtStart(TinyPng, double.PositiveInfinity);
        Action defaultFontInf = () => docBuilder.WithDefaultFont("A", "B", double.PositiveInfinity);
        Action chartNan = () => docBuilder.AddChart(_ => { }, widthInches: double.NaN);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(imgWidthNan);
        Assert.ThrowsException<ArgumentOutOfRangeException>(imgHeightInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(imgMaxInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(tplImgNan);
        Assert.ThrowsException<ArgumentOutOfRangeException>(tplStartInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(defaultFontInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(chartNan);
    }

    /// <summary>
    /// 驗證 WordParagraphBuilder、WordRunBuilder 與 WordTableCellBuilder 收到 NaN 或 Infinity 數值時應拋出 ArgumentOutOfRangeException（#28）。
    /// </summary>
    [TestMethod]
    public void Given_NaNOrInfinityOnParagraphRunAndCellMetrics_When_Configuring_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var p = new WordParagraphBuilder();
        var cell = new WordTableCellBuilder();

        // Act
        Action spacingNan = () => p.SpacingBeforePt(double.NaN);
        Action lineInf = () => p.LineSpacing(double.PositiveInfinity);
        Action runSizeNan = () => p.AddRun("x", r => r.FontSize(double.NaN));
        Action shadowNan = () => p.AddRun("x", r => r.Shadow(directionDegrees: double.NaN));
        Action reflInf = () => p.AddRun("x", r => r.Reflection(blurRadiusPt: double.PositiveInfinity));
        Action cellFontInf = () => cell.FontSize(double.PositiveInfinity);
        Action cellPadNan = () => cell.PaddingPt(double.NaN, 1, 1, 1);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(spacingNan);
        Assert.ThrowsException<ArgumentOutOfRangeException>(lineInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(runSizeNan);
        Assert.ThrowsException<ArgumentOutOfRangeException>(shadowNan);
        Assert.ThrowsException<ArgumentOutOfRangeException>(reflInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(cellFontInf);
        Assert.ThrowsException<ArgumentOutOfRangeException>(cellPadNan);
    }

    /// <summary>
    /// 驗證含兩個 SmartArt 且僅第二個圖表具 drawing2.xml 時，UpdateSmartArtNodeText(diagramIndex: 1) 會正確配對並更新 drawing2.xml（#29）。
    /// </summary>
    [TestMethod]
    public void Given_TwoSmartArtDiagramsWhereOnlySecondHasDrawingPart_When_UpdatingSecondDiagramNode_Then_UpdatesDrawing2Xml()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create()
            .AddSmartArt(d =>
            {
                d.Layout = SmartArtLayoutKind.BasicProcess;
                d.Nodes.Add(new SmartArtNode("a1", "Alpha-1"));
            })
            .AddSmartArt(d =>
            {
                d.Layout = SmartArtLayoutKind.BasicProcess;
                d.Nodes.Add(new SmartArtNode("b1", "Beta-1"));
            })
            .ToBytes();
        byte[] withoutDrawing1 = RemoveZipEntryAndRel(baseDocx, "word/diagrams/drawing1.xml", "diagrams/drawing1.xml");

        // Act
        byte[] updated = WordTemplateEditor.Open(withoutDrawing1)
            .UpdateSmartArtNodeText(0, "Beta-Updated", diagramIndex: 1)
            .ToBytes();
        XDocument drawing2Xml = ReadZipXmlEntry(updated, "word/diagrams/drawing2.xml");

        // Assert
        Assert.IsTrue(drawing2Xml.Descendants(A + "t").Any(t => t.Value == "Beta-Updated"));
        Assert.AreEqual("Beta-Updated", MorionWord.Read(updated).SmartArtDiagrams[1].Diagram.Nodes[0].Text);
    }

    /// <summary>
    /// 驗證 HTML 匯出正確處理巢狀功能變數、numId="0" 取消清單、註腳 continuationNotice 與 mc:Fallback 略過，以及僅 behindDoc="1" 之頁首錨點才視為浮水印（#30）。
    /// </summary>
    [TestMethod]
    public void Given_WordDocWithNestedFieldNumIdZeroContinuationNoticeFallbackAndForegroundHeaderAnchor_When_ConvertedToHtml_Then_RendersCleanHtml()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create()
            .WithHeader("HeaderText")
            .AddParagraph(p => p.AddText("Body").AddFootnote("RealFootnote"))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement body = doc.Root!.Element(W + "body")!;
            XElement sectPr = body.Element(W + "sectPr")!;
            sectPr.AddBeforeSelf(
                new XElement(W + "p",
                    new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "begin"))),
                    new XElement(W + "r", new XElement(W + "instrText", " IF ")),
                    new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "begin"))),
                    new XElement(W + "r", new XElement(W + "instrText", " PAGE ")),
                    new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "separate"))),
                    new XElement(W + "r", new XElement(W + "t", "1")),
                    new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "end"))),
                    new XElement(W + "r", new XElement(W + "instrText", " = 1 \"Yes\" \"No\" ")),
                    new XElement(W + "r", new XElement(W + "t", "LEAKED_INSTR_TEXT")),
                    new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "separate"))),
                    new XElement(W + "r", new XElement(W + "t", "FieldResultOK")),
                    new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "end")))),
                new XElement(W + "p",
                    new XElement(W + "pPr",
                        new XElement(W + "numPr",
                            new XElement(W + "ilvl", new XAttribute(W + "val", "0")),
                            new XElement(W + "numId", new XAttribute(W + "val", "0")))),
                    new XElement(W + "r", new XElement(W + "t", "NotAListItem"))));
        });
        patched = PatchZipXmlEntry(patched, "word/footnotes.xml", fnDoc =>
        {
            fnDoc.Root!.Add(new XElement(W + "footnote",
                new XAttribute(W + "type", "continuationNotice"),
                new XAttribute(W + "id", "2"),
                new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "ContinuationNoticeNoise")))));
            XElement realFn = fnDoc.Root.Elements(W + "footnote").Single(f => (string?)f.Attribute(W + "id") == "1");
            realFn.Element(W + "p")!.Add(new XElement(Mc + "AlternateContent",
                new XElement(Mc + "Choice", new XAttribute("Requires", "w14"), new XElement(W + "r", new XElement(W + "t", " ChoiceOnly"))),
                new XElement(Mc + "Fallback", new XElement(W + "r", new XElement(W + "t", " FallbackDup")))));
        });
        patched = PatchHeaderWithForegroundAnchorLogo(patched);

        // Act
        string html = MorionWord.ConvertToHtml(patched, new OoxmlHtmlExportOptions
        {
            IncludeCommentsAndFootnotes = true,
            EmbedImagesAsBase64 = true
        });

        // Assert
        StringAssert.Contains(html, "FieldResultOK");
        Assert.IsFalse(html.Contains("LEAKED_INSTR_TEXT", StringComparison.Ordinal));
        Assert.IsFalse(html.Contains("<li>NotAListItem</li>", StringComparison.Ordinal));
        StringAssert.Contains(html, "<p>NotAListItem</p>");
        Assert.IsFalse(html.Contains("ContinuationNoticeNoise", StringComparison.Ordinal));
        Assert.IsFalse(html.Contains("FallbackDup", StringComparison.Ordinal));
        Assert.IsFalse(html.Contains("class=\"morion-watermark\"", StringComparison.Ordinal));
        StringAssert.Contains(html, "data:image/png;base64,");
    }

    /// <summary>
    /// 驗證 C# 匯出器正確處理 outlineLvl="9" 本文、numId="0" 非清單、寬欄跨列 vMerge 去重與略過 mc:Fallback 重複內容（#31）。
    /// </summary>
    [TestMethod]
    public void Given_WordDocWithOutlineLvl9NumIdZeroWideVMergeAndMcFallback_When_ConvertedToCSharp_Then_EmitsAccurateCodeWithoutDuplicates()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create()
            .AddHeading("BodyNotHeading", 1)
            .AddTable(t => t
                .AddRow(r => r.AddCell("Merged", c => c.ColSpan(2).RowSpan(2)))
                .AddRow("RightOnly"))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement body = doc.Root!.Element(W + "body")!;
            XElement firstP = body.Elements(W + "p").First();
            firstP.Element(W + "pPr")!.Element(W + "outlineLvl")?.Remove();
            firstP.Element(W + "pPr")!.Add(new XElement(W + "outlineLvl", new XAttribute(W + "val", "9")));

            // Replace row 2's single colSpan=2 continuation cell with two colSpan=1 vMerge continuation cells.
            XElement tbl = body.Element(W + "tbl")!;
            XElement row2 = tbl.Elements(W + "tr").ElementAt(1);
            row2.Elements(W + "tc").Remove();
            row2.Add(
                new XElement(W + "tc",
                    new XElement(W + "tcPr", new XElement(W + "vMerge")),
                    new XElement(W + "p")),
                new XElement(W + "tc",
                    new XElement(W + "tcPr", new XElement(W + "vMerge")),
                    new XElement(W + "p")));

            XElement sectPr = body.Element(W + "sectPr")!;
            sectPr.AddBeforeSelf(
                new XElement(W + "p",
                    new XElement(W + "pPr",
                        new XElement(W + "numPr",
                            new XElement(W + "ilvl", new XAttribute(W + "val", "0")),
                            new XElement(W + "numId", new XAttribute(W + "val", "0")))),
                    new XElement(W + "r", new XElement(W + "t", "PlainZeroNum"))),
                new XElement(W + "p",
                    new XElement(Mc + "AlternateContent",
                        new XElement(Mc + "Choice", new XAttribute("Requires", "w14"),
                            new XElement(W + "r", new XElement(W + "t", "UniqueChoice"))),
                        new XElement(Mc + "Fallback",
                            new XElement(W + "r", new XElement(W + "t", "DuplicateFallback"))))));
        });

        // Act
        DocumentCSharpExportResult result = MorionWord.ConvertToCSharp(patched);

        // Assert
        Assert.IsFalse(result.Code.Contains("AddHeading(\"BodyNotHeading\"", StringComparison.Ordinal));
        StringAssert.Contains(result.Code, "BodyNotHeading");
        Assert.IsFalse(result.Code.Contains("AddBulletList", StringComparison.Ordinal));
        StringAssert.Contains(result.Code, "PlainZeroNum");
        StringAssert.Contains(result.Code, ".RowSpan(2)");
        Assert.IsFalse(result.Code.Contains(".RowSpan(3)", StringComparison.Ordinal));
        StringAssert.Contains(result.Code, "UniqueChoice");
        Assert.IsFalse(result.Code.Contains("DuplicateFallback", StringComparison.Ordinal));
    }

    private static byte[] PatchHeaderWithForegroundAnchorLogo(byte[] docxBytes)
    {
        using var ms = new MemoryStream();
        ms.Write(docxBytes, 0, docxBytes.Length);
        ms.Position = 0;
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            ZipArchiveEntry media = archive.CreateEntry("word/media/logo.png");
            using (Stream s = media.Open()) s.Write(TinyPng, 0, TinyPng.Length);

            ZipArchiveEntry ctEntry = archive.Entries.First(e => e.FullName == "[Content_Types].xml");
            XDocument ctDoc;
            using (Stream s = ctEntry.Open()) ctDoc = XDocument.Load(s);
            XNamespace ctNs = ctDoc.Root!.Name.Namespace;
            if (!ctDoc.Root.Elements(ctNs + "Default").Any(e => string.Equals((string?)e.Attribute("Extension"), "png", StringComparison.OrdinalIgnoreCase)))
            {
                ctDoc.Root.Add(new XElement(ctNs + "Default", new XAttribute("Extension", "png"), new XAttribute("ContentType", "image/png")));
            }
            ctEntry.Delete();
            using (Stream s = archive.CreateEntry("[Content_Types].xml").Open()) ctDoc.Save(s);

            XNamespace relNs = "http://schemas.openxmlformats.org/package/2006/relationships";
            var hdrRels = new XDocument(new XElement(relNs + "Relationships",
                new XElement(relNs + "Relationship",
                    new XAttribute("Id", "rIdLogo"),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"),
                    new XAttribute("Target", "media/logo.png"))));
            using (Stream s = archive.CreateEntry("word/_rels/header1.xml.rels").Open()) hdrRels.Save(s);

            ZipArchiveEntry hdrEntry = archive.Entries.First(e => e.FullName.Equals("word/header1.xml", StringComparison.OrdinalIgnoreCase));
            XDocument hdrDoc;
            using (Stream s = hdrEntry.Open()) hdrDoc = XDocument.Load(s);
            hdrDoc.Root!.AddFirst(new XElement(W + "p",
                new XElement(W + "r",
                    new XElement(W + "drawing",
                        new XElement(Wp + "anchor",
                            new XAttribute("behindDoc", "0"),
                            new XElement(Wp + "docPr", new XAttribute("id", "99"), new XAttribute("name", "HeaderLogo")),
                            new XElement(A + "graphic",
                                new XElement(A + "graphicData",
                                    new XElement(A + "blip", new XAttribute(R + "embed", "rIdLogo")))))))));
            hdrEntry.Delete();
            using (Stream s = archive.CreateEntry("word/header1.xml").Open()) hdrDoc.Save(s);
        }

        return ms.ToArray();
    }

    private static byte[] RemoveZipEntryAndRel(byte[] zipBytes, string entryPath, string relTarget)
    {
        using var ms = new MemoryStream();
        ms.Write(zipBytes, 0, zipBytes.Length);
        ms.Position = 0;
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            archive.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/').Equals(entryPath, StringComparison.OrdinalIgnoreCase))?.Delete();
            ZipArchiveEntry relsEntry = archive.Entries.First(e => e.FullName.Replace('\\', '/').Equals("word/_rels/document.xml.rels", StringComparison.OrdinalIgnoreCase));
            XDocument relsDoc;
            using (Stream s = relsEntry.Open()) relsDoc = XDocument.Load(s);
            relsDoc.Root!.Elements().Where(e => string.Equals((string?)e.Attribute("Target"), relTarget, StringComparison.OrdinalIgnoreCase)).Remove();
            relsEntry.Delete();
            using (Stream s = archive.CreateEntry("word/_rels/document.xml.rels").Open()) relsDoc.Save(s);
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
