using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Export;
using Morion.Document.Presentation;
using Morion.Document.Styling;

namespace Morion.Document.Presentation.StandaloneTests;

/// <summary>
/// 驗證 <c>Morion.Document.Presentation</c> 可在不參考傘狀封裝、<c>Pdf</c>、<c>Wordprocessing</c> 或 <c>Spreadsheet</c>
/// 的情況下獨立運作，並涵蓋 <see cref="MorionPresentation"/> 門面、擴充相容橋接與組件隔離測試。
/// </summary>
[TestClass]
public sealed class PresentationStandaloneIsolationTests
{
    private static readonly string[] ForbiddenAssemblies =
    [
        "Morion.Document",
        "Morion.Document.Pdf",
        "Morion.Document.Wordprocessing",
        "Morion.Document.Spreadsheet"
    ];

    /// <summary>驗證建立簡報後可透過 <see cref="MorionPresentation.Read(byte[])"/>、<see cref="MorionPresentation.InspectSlides(byte[])"/> 與 <see cref="OoxmlPackageInspector.InspectPresentationSlides(byte[])"/> 往返讀取。</summary>
    [TestMethod]
    public void Given_StandalonePresentation_When_ReadAndInspected_Then_ReportsExpectedSlideContent()
    {
        // Arrange
        byte[] pptxBytes = MorionPresentation.Create()
            .WithMetadata(m => m.Title("Standalone Deck"))
            .AddTitleSlide(s => s.Title("Quarterly Review").Subtitle("Wave A Standalone"))
            .ToBytes();

        // Act
        PresentationReadDocument readDoc = MorionPresentation.Read(pptxBytes);
        PresentationSlidesInspectionReport facadeReport = MorionPresentation.InspectSlides(pptxBytes);
        PresentationSlidesInspectionReport extReport = OoxmlPackageInspector.InspectPresentationSlides(pptxBytes);

        // Assert
        Assert.AreEqual(1, readDoc.Slides.Count);
        Assert.AreEqual(1, facadeReport.SlideCount);
        Assert.AreEqual(1, extReport.SlideCount);
        Assert.IsTrue(facadeReport.Slides[0].Title.Contains("Quarterly Review", StringComparison.Ordinal));
    }

    /// <summary>驗證版面稽核、HTML 匯出與 C# 匯出皆可於獨立簡報套件下正常執行。</summary>
    [TestMethod]
    public void Given_PresentationBytes_When_AuditedAndExported_Then_ProducesAuditHtmlAndCSharp()
    {
        // Arrange
        byte[] pptxBytes = MorionPresentation.Create()
            .AddTitleSlide(s => s.Title("Deck Export").Subtitle("Summary Subtitle"))
            .ToBytes();

        // Act
        PresentationLayoutAuditReport audit = MorionPresentation.AuditLayout(pptxBytes);
        string html = MorionPresentation.ConvertToHtml(pptxBytes);
        DocumentCSharpExportResult csResult = MorionPresentation.ConvertToCSharp(pptxBytes);

        // Assert
        Assert.AreEqual(1, audit.SlideCount);
        Assert.IsTrue(html.Contains("Deck Export", StringComparison.Ordinal));
        Assert.IsTrue(csResult.Code.Contains("CreatePresentation", StringComparison.Ordinal));
    }

    /// <summary>驗證 <see cref="MorionPresentation.ApplyThemeToFile(string, string, string)"/> 可套用內建主題並寫出簡報檔。</summary>
    [TestMethod]
    public void Given_PresentationFileOnDisk_When_ApplyingThemePreset_Then_WritesThemedDeck()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"morion-ppt-standalone-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string inputPath = Path.Combine(tempDir, "input.pptx");
        string outputPath = Path.Combine(tempDir, "output.pptx");
        try
        {
            MorionPresentation.Create()
                .AddTitleSlide(s => s.Title("Themed Slide").Subtitle("Subtitle"))
                .Save(inputPath);

            // Act
            MorionPresentation.ApplyThemeToFile(inputPath, outputPath, OoxmlThemePresets.FluentLight.Name);

            // Assert
            Assert.IsTrue(File.Exists(outputPath));
            PresentationSlidesInspectionReport report = MorionPresentation.InspectSlides(outputPath);
            Assert.AreEqual(1, report.SlideCount);
            Assert.AreEqual(OoxmlThemePresets.FluentLight.Name, report.ThemeName);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>驗證含巨集副檔名 <c>.pptm</c> 的輸入路徑會被拒絕並擲回 <see cref="NotSupportedException"/>。</summary>
    [TestMethod]
    public void Given_MacroEnabledPptmPath_When_ConvertingToHtml_Then_ThrowsNotSupportedException()
    {
        // Arrange
        string fakeMacroPath = Path.Combine(Path.GetTempPath(), "blocked.pptm");

        // Act
        NotSupportedException? thrown = null;
        try
        {
            _ = MorionPresentation.ConvertToHtml(fakeMacroPath);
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
    public void Given_StandalonePresentationAssembly_When_CheckingReferencesAndLoadedAssemblies_Then_ZeroForbiddenDependencies()
    {
        // Arrange
        Assembly pptAsm = typeof(MorionPresentation).Assembly;

        // Act
        string[] staticRefs = pptAsm.GetReferencedAssemblies()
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
