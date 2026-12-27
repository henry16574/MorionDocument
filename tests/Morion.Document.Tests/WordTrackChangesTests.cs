using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document 1.6.0</c> 原生 OOXML Word 追蹤修訂 (<c>w:ins</c> / <c>w:del</c>) 引擎：
/// 讀取修訂清單、錄製段落變更與決定性唯一 <c>w:id</c>、單筆接受／拒絕、全部接受／拒絕、格式保留與 OpenXmlValidator 零錯誤合規。
/// </summary>
[TestClass]
public sealed class WordTrackChangesTests
{
    private static readonly DateTimeOffset FixedRevisionTimeUtc = new(2026, 6, 15, 9, 30, 0, TimeSpan.Zero);
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MorionDocument_WordTrackChangesTests_Deterministic");
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    /// <summary>
    /// 測試對既有 Word 段落錄製追蹤修訂後，輸出合法 ECMA-376 w:del 與 w:ins 元素、決定性唯一 w:id、通過 OpenXmlValidator 且可正確讀回。
    /// </summary>
    [TestMethod]
    public void Given_WordDocument_When_RecordWordTrackedParagraphChange_Then_EmitsValidOoxmlRevisionsWithUniqueIds()
    {
        // Arrange
        byte[] docx = CreateTwoParagraphWordDoc("Original Clause One", "Original Clause Two");

        // Act
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
            docx, paragraphIndex: 0, newText: "Revised Clause One", author: "Alice", timestampUtc: FixedRevisionTimeUtc);

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(tracked, OoxmlDocumentKind.Word);
        IReadOnlyList<WordTrackedRevision> revisions = MorionDocument.ReadWordRevisions(tracked);
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(2, revisions.Count);
        Assert.AreEqual(WordRevisionKind.Deletion, revisions[0].Kind);
        Assert.AreEqual("Original Clause One", revisions[0].Text);
        Assert.AreEqual(0, revisions[0].ParagraphIndex);
        Assert.AreEqual("Alice", revisions[0].Author);
        Assert.AreEqual(FixedRevisionTimeUtc, revisions[0].DateUtc);
        Assert.AreEqual(WordRevisionKind.Insertion, revisions[1].Kind);
        Assert.AreEqual("Revised Clause One", revisions[1].Text);
        Assert.AreEqual(0, revisions[1].ParagraphIndex);
        Assert.AreNotEqual(revisions[0].Id, revisions[1].Id);
    }

    /// <summary>
    /// 測試於不同段落連續錄製多筆追蹤修訂時，所有修訂皆分配嚴格不重複且具決定性之遞增 w:id，且段落索引對應正確。
    /// </summary>
    [TestMethod]
    public void Given_MultipleTrackedChangesAcrossParagraphs_When_ReadWordRevisions_Then_ReturnsDistinctIdsAndAccurateParagraphIndices()
    {
        // Arrange
        byte[] docx = CreateTwoParagraphWordDoc("First Draft", "Second Draft");
        byte[] pass1 = MorionDocument.RecordWordTrackedParagraphChange(docx, 0, "First Final", "Alice", FixedRevisionTimeUtc);

        // Act
        byte[] pass2 = MorionDocument.RecordWordTrackedParagraphChange(
            pass1, 1, "Second Final", "Bob", FixedRevisionTimeUtc.AddMinutes(5));

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pass2, OoxmlDocumentKind.Word);
        IReadOnlyList<WordTrackedRevision> revisions = MorionDocument.ReadWordRevisions(pass2);
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(4, revisions.Count);
        Assert.AreEqual(4, revisions.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.AreEqual(0, revisions[0].ParagraphIndex);
        Assert.AreEqual(0, revisions[1].ParagraphIndex);
        Assert.AreEqual(1, revisions[2].ParagraphIndex);
        Assert.AreEqual(1, revisions[3].ParagraphIndex);
        Assert.AreEqual("Bob", revisions[3].Author);
    }

    /// <summary>
    /// 測試空白段落新增文字時僅產生 w:ins 而不產生空 w:del。
    /// </summary>
    [TestMethod]
    public void Given_EmptyParagraph_When_RecordWordTrackedParagraphChange_Then_EmitsInsertionOnly()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord().AddParagraph(string.Empty).ToBytes();

        // Act
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(docx, 0, "Newly Inserted Text", "Alice", FixedRevisionTimeUtc);

        // Assert
        IReadOnlyList<WordTrackedRevision> revisions = MorionDocument.ReadWordRevisions(tracked);
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(tracked, OoxmlDocumentKind.Word).Count);
        Assert.AreEqual(1, revisions.Count);
        Assert.AreEqual(WordRevisionKind.Insertion, revisions[0].Kind);
        Assert.AreEqual("Newly Inserted Text", revisions[0].Text);
    }

    /// <summary>
    /// 測試將段落文字清空時僅產生 w:del 而不產生空 w:ins。
    /// </summary>
    [TestMethod]
    public void Given_NonEmptyParagraphClearedToEmpty_When_RecordWordTrackedParagraphChange_Then_EmitsDeletionOnly()
    {
        // Arrange
        byte[] docx = CreateTwoParagraphWordDoc("Text To Delete", "Untouched");

        // Act
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(docx, 0, string.Empty, "Alice", FixedRevisionTimeUtc);

        // Assert
        IReadOnlyList<WordTrackedRevision> revisions = MorionDocument.ReadWordRevisions(tracked);
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(tracked, OoxmlDocumentKind.Word).Count);
        Assert.AreEqual(1, revisions.Count);
        Assert.AreEqual(WordRevisionKind.Deletion, revisions[0].Kind);
        Assert.AreEqual("Text To Delete", revisions[0].Text);
    }

    /// <summary>
    /// 測試傳入與原段落完全相同之文字時不產生多餘修訂紀錄。
    /// </summary>
    [TestMethod]
    public void Given_IdenticalParagraphText_When_RecordWordTrackedParagraphChange_Then_EmitsZeroRevisions()
    {
        // Arrange
        byte[] docx = CreateTwoParagraphWordDoc("Unchanged Line", "Other");

        // Act
        byte[] result = MorionDocument.RecordWordTrackedParagraphChange(docx, 0, "Unchanged Line", "Alice", FixedRevisionTimeUtc);

        // Assert
        Assert.AreEqual(0, MorionDocument.ReadWordRevisions(result).Count);
    }

    /// <summary>
    /// 測試單獨接受 w:ins 修訂（分支 1）時，應解包保留其內部文字 Run 且維持未決之 w:del 存在。
    /// </summary>
    [TestMethod]
    public void Given_TrackedDeletionAndInsertion_When_AcceptingInsertionOnly_Then_UnwrapsInsertionAndKeepsDeletion()
    {
        // Arrange
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
            CreateTwoParagraphWordDoc("Old Text", "Second"), 0, "New Text", "Alice", FixedRevisionTimeUtc);
        WordTrackedRevision ins = MorionDocument.ReadWordRevisions(tracked).Single(r => r.Kind == WordRevisionKind.Insertion);

        // Act
        byte[] resolved = MorionDocument.ApplyWordRevisionDecisions(tracked, [new WordRevisionDecision(ins.Id, Accept: true)]);

        // Assert
        IReadOnlyList<WordTrackedRevision> remaining = MorionDocument.ReadWordRevisions(resolved);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(resolved);
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(resolved, OoxmlDocumentKind.Word).Count);
        Assert.AreEqual(1, remaining.Count);
        Assert.AreEqual(WordRevisionKind.Deletion, remaining[0].Kind);
        Assert.AreEqual("New Text", readDoc.Paragraphs[0].Text);
    }

    /// <summary>
    /// 測試單獨拒絕 w:ins 修訂（分支 2）時，應移除整個 w:ins 元素且保留未決之 w:del。
    /// </summary>
    [TestMethod]
    public void Given_TrackedDeletionAndInsertion_When_RejectingInsertionOnly_Then_RemovesInsertionElement()
    {
        // Arrange
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
            CreateTwoParagraphWordDoc("Old Text", "Second"), 0, "New Text", "Alice", FixedRevisionTimeUtc);
        WordTrackedRevision ins = MorionDocument.ReadWordRevisions(tracked).Single(r => r.Kind == WordRevisionKind.Insertion);

        // Act
        byte[] resolved = MorionDocument.ApplyWordRevisionDecisions(tracked, [new WordRevisionDecision(ins.Id, Accept: false)]);

        // Assert
        IReadOnlyList<WordTrackedRevision> remaining = MorionDocument.ReadWordRevisions(resolved);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(resolved);
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(resolved, OoxmlDocumentKind.Word).Count);
        Assert.AreEqual(1, remaining.Count);
        Assert.AreEqual(WordRevisionKind.Deletion, remaining[0].Kind);
        Assert.AreEqual(string.Empty, readDoc.Paragraphs[0].Text);
    }

    /// <summary>
    /// 測試單獨接受 w:del 修訂（分支 3）時，應移除整個 w:del 元素且保留未決之 w:ins。
    /// </summary>
    [TestMethod]
    public void Given_TrackedDeletionAndInsertion_When_AcceptingDeletionOnly_Then_RemovesDeletionElement()
    {
        // Arrange
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
            CreateTwoParagraphWordDoc("Old Text", "Second"), 0, "New Text", "Alice", FixedRevisionTimeUtc);
        WordTrackedRevision del = MorionDocument.ReadWordRevisions(tracked).Single(r => r.Kind == WordRevisionKind.Deletion);

        // Act
        byte[] resolved = MorionDocument.ApplyWordRevisionDecisions(tracked, [new WordRevisionDecision(del.Id, Accept: true)]);

        // Assert
        IReadOnlyList<WordTrackedRevision> remaining = MorionDocument.ReadWordRevisions(resolved);
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(resolved, OoxmlDocumentKind.Word).Count);
        Assert.AreEqual(1, remaining.Count);
        Assert.AreEqual(WordRevisionKind.Insertion, remaining[0].Kind);
        Assert.AreEqual("New Text", remaining[0].Text);
    }

    /// <summary>
    /// 測試單獨拒絕 w:del 修訂（分支 4）時，應將 w:delText 轉回 w:t 並保留原 Run 粗體樣式。
    /// </summary>
    [TestMethod]
    public void Given_BoldParagraphTrackedChange_When_RejectingDeletionOnly_Then_RestoresDelTextToRunPreservingBoldStyle()
    {
        // Arrange
        byte[] boldDoc = MorionDocument.CreateWord()
            .AddParagraph(p => p.AddRun("Bold Original", r => r.Bold()))
            .ToBytes();
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(boldDoc, 0, "Replacement", "Alice", FixedRevisionTimeUtc);
        IReadOnlyList<WordTrackedRevision> revs = MorionDocument.ReadWordRevisions(tracked);
        WordTrackedRevision del = revs.Single(r => r.Kind == WordRevisionKind.Deletion);
        WordTrackedRevision ins = revs.Single(r => r.Kind == WordRevisionKind.Insertion);

        // Act
        byte[] resolved = MorionDocument.ApplyWordRevisionDecisions(
            tracked,
            [new WordRevisionDecision(del.Id, Accept: false), new WordRevisionDecision(ins.Id, Accept: false)]);

        // Assert
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(resolved);
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(resolved, OoxmlDocumentKind.Word).Count);
        Assert.AreEqual(0, MorionDocument.ReadWordRevisions(resolved).Count);
        Assert.AreEqual("Bold Original", readDoc.Paragraphs[0].Text);
        Assert.IsTrue(readDoc.Paragraphs[0].Runs[0].Bold);
    }

    /// <summary>
    /// 測試 AcceptAllWordRevisions 能一次接受所有插入與刪除修訂，文件文字更新為新版且殘留修訂數為 0。
    /// </summary>
    [TestMethod]
    public void Given_MultipleParagraphRevisions_When_AcceptAllWordRevisions_Then_AppliesAllChangesAndClearsRevisions()
    {
        // Arrange
        byte[] docx = CreateTwoParagraphWordDoc("Old A", "Old B");
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
            MorionDocument.RecordWordTrackedParagraphChange(docx, 0, "Accepted A", "Alice", FixedRevisionTimeUtc),
            1, "Accepted B", "Bob", FixedRevisionTimeUtc);

        // Act
        byte[] accepted = MorionDocument.AcceptAllWordRevisions(tracked);

        // Assert
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(accepted);
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(accepted, OoxmlDocumentKind.Word).Count);
        Assert.AreEqual(0, MorionDocument.ReadWordRevisions(accepted).Count);
        Assert.AreEqual("Accepted A", readDoc.Paragraphs[0].Text);
        Assert.AreEqual("Accepted B", readDoc.Paragraphs[1].Text);
    }

    /// <summary>
    /// 測試 RejectAllWordRevisions 能一次拒絕所有插入並還原所有刪除文字，文件回到原始內容且殘留修訂數為 0。
    /// </summary>
    [TestMethod]
    public void Given_MultipleParagraphRevisions_When_RejectAllWordRevisions_Then_RestoresOriginalTextAndClearsRevisions()
    {
        // Arrange
        byte[] docx = CreateTwoParagraphWordDoc("Origin A", "Origin B");
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
            MorionDocument.RecordWordTrackedParagraphChange(docx, 0, "Draft A", "Alice", FixedRevisionTimeUtc),
            1, "Draft B", "Bob", FixedRevisionTimeUtc);

        // Act
        byte[] rejected = MorionDocument.RejectAllWordRevisions(tracked);

        // Assert
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(rejected);
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(rejected, OoxmlDocumentKind.Word).Count);
        Assert.AreEqual(0, MorionDocument.ReadWordRevisions(rejected).Count);
        Assert.AreEqual("Origin A", readDoc.Paragraphs[0].Text);
        Assert.AreEqual("Origin B", readDoc.Paragraphs[1].Text);
    }

    /// <summary>
    /// 測試從磁碟路徑讀取追蹤修訂與非同步 ReadWordRevisionsAsync 結果完全一致。
    /// </summary>
    [TestMethod]
    public async Task Given_TrackedDocxOnDisk_When_ReadingByPathAndAsync_Then_ReturnsMatchingRevisions()
    {
        // Arrange
        string path = Path.Combine(_tempDir, "tracked.docx");
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
            CreateTwoParagraphWordDoc("Disk Old", "Keep"), 0, "Disk New", "Reviewer", FixedRevisionTimeUtc);
        await File.WriteAllBytesAsync(path, tracked);

        // Act
        IReadOnlyList<WordTrackedRevision> fromPath = MorionDocument.ReadWordRevisions(path);
        IReadOnlyList<WordTrackedRevision> fromAsync = await MorionDocument.ReadWordRevisionsAsync(tracked);

        // Assert
        Assert.AreEqual(2, fromPath.Count);
        Assert.AreEqual(fromPath.Count, fromAsync.Count);
        Assert.AreEqual(fromPath[0], fromAsync[0]);
        Assert.AreEqual(fromPath[1], fromAsync[1]);
    }

    /// <summary>
    /// 測試 paragraphIndex 越界時 RecordWordTrackedParagraphChange 應拋出 ArgumentOutOfRangeException。
    /// </summary>
    [TestMethod]
    [DataRow(-1)]
    [DataRow(2)]
    public void Given_OutOfRangeParagraphIndex_When_RecordWordTrackedParagraphChange_Then_ThrowsArgumentOutOfRangeException(int badIndex)
    {
        // Arrange
        byte[] docx = CreateTwoParagraphWordDoc("P0", "P1");

        // Act
        Action act = () => MorionDocument.RecordWordTrackedParagraphChange(docx, badIndex, "Updated", "Alice", FixedRevisionTimeUtc);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試 author 為空白字串時 RecordWordTrackedParagraphChange 應拋出 ArgumentException。
    /// </summary>
    [TestMethod]
    public void Given_BlankAuthor_When_RecordWordTrackedParagraphChange_Then_ThrowsArgumentException()
    {
        // Arrange
        byte[] docx = CreateTwoParagraphWordDoc("P0", "P1");

        // Act
        Action act = () => MorionDocument.RecordWordTrackedParagraphChange(docx, 0, "Updated", "   ", FixedRevisionTimeUtc);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 測試傳入含巨集副檔名 (.docm) 路徑時 ReadWordRevisions 應依安全紅線拋出 NotSupportedException。
    /// </summary>
    [TestMethod]
    public void Given_MacroEnabledDocmPath_When_ReadWordRevisions_Then_ThrowsNotSupportedException()
    {
        // Arrange
        string macroPath = Path.Combine(_tempDir, "blocked.docm");

        // Act
        Action act = () => MorionDocument.ReadWordRevisions(macroPath);

        // Assert
        Assert.ThrowsException<NotSupportedException>(act);
    }

    /// <summary>
    /// 測試已取消 CancellationToken 呼叫 AcceptAllWordRevisionsAsync 時應拋出 TaskCanceledException。
    /// </summary>
    [TestMethod]
    public async Task Given_CancelledToken_When_AcceptAllWordRevisionsAsync_Then_ThrowsTaskCanceledException()
    {
        // Arrange
        byte[] docx = CreateTwoParagraphWordDoc("P0", "P1");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = () => MorionDocument.AcceptAllWordRevisionsAsync(docx, cts.Token);

        // Assert
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(act);
    }

    private static byte[] CreateTwoParagraphWordDoc(string p0, string p1) =>
        MorionDocument.CreateWord()
            .AddParagraph(p0)
            .AddParagraph(p1)
            .ToBytes();
}
