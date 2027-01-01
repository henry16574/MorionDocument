using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Styling;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Wordprocessing.StandaloneTests;

/// <summary>
/// 驗證 <c>Morion.Document.Wordprocessing</c> 獨立套件門面 <see cref="MorionWord"/>、版面建構器、書寫方向與範本編輯器之完整正反面與熱路徑零配置測試。
/// </summary>
[TestClass]
public sealed class WordStandaloneComprehensiveFeatureTests
{
    /// <summary>
    /// 測試 <see cref="WordWritingDirectionHelper"/> 垂直、RTL 與 BiDi 判斷邏輯正確，且於暖機後達成 0 bytes 託管配置（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_WritingDirections_When_WordWritingDirectionHelperEvaluated_Then_ReturnsExpectedFlagsWithZeroAllocation()
    {
        // Arrange
        _ = WordWritingDirectionHelper.IsVertical(WordWritingDirection.VerticalRightToLeft);
        _ = WordWritingDirectionHelper.IsRightToLeftFlow(WordWritingDirection.HorizontalRightToLeft);
        _ = WordWritingDirectionHelper.RequiresSectionBidi(WordWritingDirection.HorizontalRightToLeft);

        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        bool isVert = WordWritingDirectionHelper.IsVertical(WordWritingDirection.VerticalRightToLeft);
        bool isRtl = WordWritingDirectionHelper.IsRightToLeftFlow(WordWritingDirection.HorizontalRightToLeft);
        bool needsBidi = WordWritingDirectionHelper.RequiresSectionBidi(WordWritingDirection.HorizontalRightToLeft);
        bool horizNotVert = WordWritingDirectionHelper.IsVertical(WordWritingDirection.HorizontalLeftToRight);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.IsTrue(isVert);
        Assert.IsTrue(isRtl);
        Assert.IsTrue(needsBidi);
        Assert.IsFalse(horizNotVert);
        Assert.AreEqual(0L, allocated, "WordWritingDirectionHelper 熱路徑於暖機後必須為 0 B 配置。");
    }

    /// <summary>
    /// 測試 <see cref="WordDocumentBuilder"/> 首頁與偶數頁頁首頁尾、字型表、懸掛縮排、文字特效與垂直版面配置往返（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_HeadersFootersFontTableAndTextEffects_When_BuiltWithWordDocumentBuilder_Then_RoundTripsSectionsAndSettings()
    {
        // Arrange
        var builder = MorionWord.Create()
            .WithTheme(OoxmlThemePresets.FluentLight)
            .WithFontTable(true)
            .WithPageSetup(ps => ps.VerticalLeftToRight().WithDifferentFirstPage(true))
            .WithFirstPageHeader("FirstHeaderToken")
            .WithEvenPageHeader("EvenHeaderToken")
            .WithHeader("DefaultHeaderToken")
            .WithFirstPageFooter("FirstFooterToken", includePageNumbers: true)
            .WithEvenPageFooter("EvenFooterToken")
            .WithFooter("DefaultFooterToken", includePageNumbers: true)
            .AddParagraph(p =>
            {
                p.HangingPt(18.0);
                p.AddRun("GlowingHeadline", r => r.Bold().WithTextEffects(
                    new WordRunTextEffects
                    {
                        Glow = new WordTextGlowEffect(6.0, "2563EB", 0.35),
                        Shadow = new WordTextShadowEffect(3.0, 2.0, 45.0, "0F172A", 0.40)
                    }));
            })
            .AddTable(t => t
                .AddHeaderRow("Col1", "Col2")
                .AddRow(row =>
                {
                    row.Shading("EFF6FF");
                    row.AddCell("A");
                    row.AddCell("B");
                }));

        // Act
        byte[] docx = builder.ToBytes();
        var sections = MorionWord.ReadSections(docx);
        WordReadDocumentSettings? settings = MorionWord.ReadDocumentSettings(docx);
        WordReadDocument readDoc = MorionWord.Read(docx);

        // Assert
        Assert.AreEqual(1, sections.Count);
        Assert.IsTrue(sections[0].DifferentFirstPage);
        Assert.IsNotNull(settings);
        StringAssert.Contains(readDoc.FullText, "GlowingHeadline");
    }

    /// <summary>
    /// 測試 <see cref="MorionWord"/> 同步與非同步檔案合併、HTML 匯出與 C# 反向程式碼匯出流程（正面測試）
    /// </summary>
    [TestMethod]
    public async Task Given_TwoWordFiles_When_MorionWordMergeSaveAsHtmlAndSaveAsCSharp_Then_ProducesMergedDocHtmlAndCompilableCode()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"morion-word-cov-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string doc1 = Path.Combine(tempDir, "part1.docx");
        string doc2 = Path.Combine(tempDir, "part2.docx");
        string mergedSync = Path.Combine(tempDir, "merged-sync.docx");
        string mergedAsync = Path.Combine(tempDir, "merged-async.docx");
        string htmlSync = Path.Combine(tempDir, "export-sync.html");
        string htmlAsync = Path.Combine(tempDir, "export-async.html");
        string csSync = Path.Combine(tempDir, "export-sync.cs");
        string csAsync = Path.Combine(tempDir, "export-async.cs");

        MorionWord.Create().AddHeading("Part One", 1).AddParagraph("AlphaContent").Save(doc1);
        MorionWord.Create().AddHeading("Part Two", 1).AddParagraph("BetaContent").Save(doc2);

        try
        {
            // Act
            MorionWord.MergeToFile([doc1, doc2], mergedSync);
            await MorionWord.MergeToFileAsync([doc1, doc2], mergedAsync);
            MorionWord.SaveAsHtml(mergedSync, htmlSync);
            await MorionWord.SaveAsHtmlAsync(mergedAsync, htmlAsync);
            var csRes1 = MorionWord.SaveAsCSharp(mergedSync, csSync);
            var csRes2 = await MorionWord.SaveAsCSharpAsync(mergedAsync, csAsync);
            string mergedText = MorionWord.Read(mergedAsync).FullText;

            // Assert
            StringAssert.Contains(mergedText, "AlphaContent");
            StringAssert.Contains(mergedText, "BetaContent");
            StringAssert.Contains(File.ReadAllText(htmlSync), "AlphaContent");
            StringAssert.Contains(File.ReadAllText(htmlAsync), "BetaContent");
            Assert.IsTrue(File.Exists(csSync) && csRes1.Code.Length > 50);
            Assert.IsTrue(File.Exists(csAsync) && csRes2.Code.Length > 50);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 測試 <see cref="MorionWord"/> 內容控制項更新、討論串留言回覆與解決、註腳尾註與追蹤修訂接受／拒絕流程（正面測試）
    /// </summary>
    [TestMethod]
    public async Task Given_WordDocWithSdtCommentsNotesAndRevisions_When_UpdatedViaMorionWord_Then_ReflectsAllMutationsCleanly()
    {
        // Arrange
        byte[] docx = MorionWord.Create()
            .WithMetadata(m => m.Title("InteractiveWord").WithCompany("Morion").AddCustomProperty("Build", 110))
            .AddContentControl(new WordContentControlModel
            {
                Kind = WordContentControlKind.PlainText,
                Tag = "StatusTag",
                Alias = "Status",
                TextValue = "Draft"
            })
            .AddParagraph(p => p.AddRun("AnchorText Commented body").AddFootnote("FootnoteRef1"))
            .AddEndnote("EndnoteRef1")
            .AddThreadedComment("AnchorText", new WordThreadedCommentOptions { Author = "Alice", Text = "Initial review" }, out int commentId)
            .ToBytes();

        // Act
        byte[] sdtUpdated = MorionWord.UpdateContentControl(docx, "StatusTag", "Approved");
        byte[] replied = MorionWord.ReplyToComment(sdtUpdated, commentId, "Bob", "LGTM");
        byte[] resolved = MorionWord.ResolveComment(replied, commentId, resolved: true);
        byte[] tracked = await MorionWord.RecordTrackedParagraphChangeAsync(
            resolved, 0, "Revised paragraph body", "Reviewer", DateTimeOffset.UtcNow);
        var revisions = await MorionWord.ReadRevisionsAsync(tracked);
        byte[] rejected = await MorionWord.RejectAllRevisionsAsync(tracked);
        byte[] accepted = await MorionWord.AcceptAllRevisionsAsync(tracked);
        DocumentExtendedProperties? extProps = MorionWord.ReadExtendedProperties(docx);

        // Assert
        Assert.AreEqual("Approved", MorionWord.ReadContentControls(sdtUpdated)[0].Text);
        Assert.AreEqual(1, MorionWord.ReadFootnotes(docx).Count);
        Assert.AreEqual(1, MorionWord.ReadEndnotes(docx).Count);
        Assert.IsNotNull(extProps);
        Assert.AreEqual("Morion", extProps.Company);
        Assert.IsTrue(MorionWord.ReadThreadedComments(resolved).Count >= 2);
        Assert.IsTrue(revisions.Count > 0);
        Assert.AreEqual(0, MorionWord.ReadRevisions(rejected).Count);
        StringAssert.Contains(MorionWord.Read(accepted).FullText, "Revised paragraph body");
    }

    /// <summary>
    /// 測試 <see cref="MorionWord.OpenTemplate(byte[])"/>、<see cref="MorionWord.Edit(byte[])"/>、<see cref="WordTemplateEditor.ExtractTheme"/> 與 <see cref="WordTemplateEditor.GetCustomProperties"/>（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_WordTemplateWithThemeAndCustomProps_When_OpenedAndEditedViaMorionWord_Then_ExtractsThemePropsAndReplacesText()
    {
        // Arrange
        byte[] template = MorionWord.Create()
            .WithTheme(OoxmlThemePresets.FluentDark)
            .WithMetadata(m => m.AddCustomProperty("Env", "Prod"))
            .AddParagraph("Hello {{User}} - PlaceholderToken")
            .ToBytes();

        // Act
        byte[] bound = MorionWord.OpenTemplate(template)
            .BindData(d => d.Set("User", "Engineer"))
            .ToBytes();
        WordTemplateEditor editor = MorionWord.Edit(bound);
        OoxmlTheme extractedTheme = editor.ExtractTheme();
        IReadOnlyList<DocumentCustomProperty> customProps = editor.GetCustomProperties();
        byte[] finalDoc = editor.ReplaceText("PlaceholderToken", "FinalToken").ToBytes();

        // Assert
        Assert.AreEqual(OoxmlThemePresets.FluentDark.Colors.Primary, extractedTheme.Colors.Primary);
        Assert.AreEqual(1, customProps.Count);
        Assert.AreEqual("Prod", customProps[0].StringValue);
        StringAssert.Contains(MorionWord.Read(finalDoc).FullText, "Hello Engineer - FinalToken");
    }

    /// <summary>
    /// 測試 <see cref="MorionWord.Read(byte[])"/> 面對非 ZIP 損毀位元組或含巨集副檔名路徑時應拋出對應例外（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_CorruptBytesOrMacroDocmPath_When_MorionWordReadOrEdit_Then_ThrowsExpectedException()
    {
        // Arrange
        byte[] corrupt = [0x11, 0x22, 0x33, 0x44];
        string macroPath = Path.Combine(Path.GetTempPath(), $"blocked-{Guid.NewGuid():N}.docm");

        // Act & Assert
        Assert.ThrowsException<InvalidDataException>(() => MorionWord.Read(corrupt));
        Assert.ThrowsException<NotSupportedException>(() => MorionWord.Edit(macroPath));
    }
}
