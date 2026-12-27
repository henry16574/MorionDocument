using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Export;
using Morion.Document.Styling;
using Morion.Document.Word;

namespace Morion.Document.Wordprocessing.StandaloneTests;

/// <summary>
/// 驗證 <c>Morion.Document.Wordprocessing</c> 可在不參考傘狀封裝、<c>Pdf</c>、<c>Presentation</c> 或 <c>Spreadsheet</c>
/// 的情況下獨立運作，並涵蓋 <see cref="MorionWord"/> 門面與組件隔離測試。
/// </summary>
[TestClass]
public sealed class WordprocessingStandaloneIsolationTests
{
    private static readonly string[] ForbiddenAssemblies =
    [
        "Morion.Document",
        "Morion.Document.Pdf",
        "Morion.Document.Presentation",
        "Morion.Document.Spreadsheet"
    ];

    /// <summary>驗證透過 <see cref="MorionWord.Create"/> 建立之文件可經由 <see cref="MorionWord.Read(byte[])"/> 完整往返讀取。</summary>
    [TestMethod]
    public void Given_StandaloneWordDocument_When_CreatedAndRead_Then_PreservesHeadingAndParagraphText()
    {
        // Arrange
        byte[] docxBytes = MorionWord.Create()
            .WithMetadata(m => m.Title("Standalone Word"))
            .AddHeading("Wave A Header", 1)
            .AddParagraph("Body content from standalone package.")
            .ToBytes();

        // Act
        WordReadDocument readDoc = MorionWord.Read(docxBytes);

        // Assert
        Assert.IsTrue(docxBytes.Length > 0);
        Assert.AreEqual("Standalone Word", readDoc.Metadata.Title);
        Assert.IsTrue(readDoc.Paragraphs.Any(p => p.Text.Contains("Wave A Header", StringComparison.Ordinal)));
        Assert.IsTrue(readDoc.Paragraphs.Any(p => p.Text.Contains("Body content from standalone package.", StringComparison.Ordinal)));
    }

    /// <summary>驗證追蹤修訂紀錄與全部接受修訂流程可於獨立 Word 套件運作。</summary>
    [TestMethod]
    public void Given_TrackedParagraphChange_When_AcceptedAll_Then_RevisionsClearedAndNewTextCommitted()
    {
        // Arrange
        byte[] original = MorionWord.Create()
            .AddParagraph("Draft text")
            .ToBytes();
        DateTimeOffset ts = new(2026, 12, 28, 0, 0, 0, TimeSpan.Zero);

        // Act
        byte[] tracked = MorionWord.RecordTrackedParagraphChange(original, 0, "Approved text", "Reviewer", ts);
        IReadOnlyList<WordTrackedRevision> revisions = MorionWord.ReadRevisions(tracked);
        byte[] accepted = MorionWord.AcceptAllRevisions(tracked);
        WordReadDocument readAccepted = MorionWord.Read(accepted);

        // Assert
        Assert.IsTrue(revisions.Count >= 2);
        Assert.AreEqual(0, MorionWord.ReadRevisions(accepted).Count);
        Assert.IsTrue(readAccepted.Paragraphs.Any(p => p.Text.Contains("Approved text", StringComparison.Ordinal)));
    }

    /// <summary>驗證 HTML 與 C# 匯出皆可透過 <see cref="MorionWord"/> 在無傘狀封裝下完成。</summary>
    [TestMethod]
    public void Given_WordDocumentBytes_When_ExportedToHtmlAndCSharp_Then_ProducesExpectedOutputs()
    {
        // Arrange
        byte[] docxBytes = MorionWord.Create()
            .AddHeading("Export Title", 1)
            .AddParagraph("Export paragraph.")
            .ToBytes();

        // Act
        string html = MorionWord.ConvertToHtml(docxBytes);
        DocumentCSharpExportResult csResult = MorionWord.ConvertToCSharp(docxBytes);

        // Assert
        Assert.IsTrue(html.Contains("Export Title", StringComparison.Ordinal));
        Assert.IsTrue(html.Contains("Export paragraph.", StringComparison.Ordinal));
        Assert.IsTrue(csResult.Code.Contains("CreateWord", StringComparison.Ordinal));
    }

    /// <summary>驗證 <see cref="MorionWord.ApplyThemeToFile(string, string, string)"/> 可套用內建主題並寫出新檔。</summary>
    [TestMethod]
    public void Given_WordFileOnDisk_When_ApplyingThemePreset_Then_WritesThemedPackage()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"morion-word-standalone-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string inputPath = Path.Combine(tempDir, "input.docx");
        string outputPath = Path.Combine(tempDir, "output.docx");
        try
        {
            MorionWord.Create().AddParagraph("Themed body").Save(inputPath);

            // Act
            MorionWord.ApplyThemeToFile(inputPath, outputPath, OoxmlThemePresets.FluentLight.Name);

            // Assert
            Assert.IsTrue(File.Exists(outputPath));
            WordReadDocument doc = MorionWord.Read(outputPath);
            Assert.IsTrue(doc.Paragraphs.Any(p => p.Text.Contains("Themed body", StringComparison.Ordinal)));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>驗證含巨集副檔名 <c>.docm</c> 的輸入路徑會被拒絕並擲回 <see cref="NotSupportedException"/>。</summary>
    [TestMethod]
    public void Given_MacroEnabledDocmPath_When_ConvertingToHtml_Then_ThrowsNotSupportedException()
    {
        // Arrange
        string fakeMacroPath = Path.Combine(Path.GetTempPath(), "blocked.docm");

        // Act
        NotSupportedException? thrown = null;
        try
        {
            _ = MorionWord.ConvertToHtml(fakeMacroPath);
        }
        catch (NotSupportedException ex)
        {
            thrown = ex;
        }

        // Assert
        Assert.IsNotNull(thrown);
    }

    /// <summary>驗證靜態參考與執行期已載入組件皆不包含傘狀封裝或其他格式組件。</summary>
    [TestMethod]
    public void Given_StandaloneWordAssembly_When_CheckingReferencesAndLoadedAssemblies_Then_ZeroForbiddenDependencies()
    {
        // Arrange
        Assembly wordAsm = typeof(MorionWord).Assembly;

        // Act
        string[] staticRefs = wordAsm.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToArray();
        string[] loadedNames = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetName().Name ?? string.Empty)
            .ToArray();

        // Assert
        foreach (string forbidden in ForbiddenAssemblies)
        {
            Assert.IsFalse(staticRefs.Contains(forbidden, StringComparer.OrdinalIgnoreCase),
                $"Static reference illegally contains '{forbidden}'.");
            Assert.IsFalse(loadedNames.Contains(forbidden, StringComparer.OrdinalIgnoreCase),
                $"Loaded AppDomain illegally contains '{forbidden}'.");
        }
    }
}
