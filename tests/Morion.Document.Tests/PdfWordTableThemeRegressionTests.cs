using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Styling;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <see cref="PdfWordTableExtensions"/> 在套用主題預設樣式與明確覆寫樣式時的行為回歸。
/// </summary>
[TestClass]
public sealed class PdfWordTableThemeRegressionTests
{
    /// <summary>
    /// 驗證透過 <see cref="PdfDocumentBuilder.WithTheme(OoxmlTheme)"/> 套用 <see cref="WordTablePreset.HeaderAccent"/> 後，
    /// 呼叫 <c>AddTable(Action&lt;WordTableBuilder&gt;)</c> 會繼承與 <c>AddFlowTable</c> 相同的主題預設樣式。
    /// </summary>
    [TestMethod]
    public void GivenThemeWithHeaderAccent_WhenCallingAddTableWithoutExplicitStyle_ThenInheritsHeaderAccentPreset()
    {
        // Arrange
        var theme = new OoxmlTheme(
            name: "HeaderAccentTest",
            styles: new OoxmlDocumentStyleDefaults { WordTablePreset = WordTablePreset.HeaderAccent });
        var builder = new PdfDocumentBuilder().WithTheme(theme);

        // Act
        builder.AddTable(t => t
            .AddHeaderRow("ColA", "ColB")
            .AddRow("1", "2"));

        // Assert
        var tableBlock = (PdfTableBlock)builder.Pages[0].Blocks[0];
        Assert.AreEqual(WordTablePreset.HeaderAccent, tableBlock.Table.Preset);
    }

    /// <summary>
    /// 驗證在 <c>AddTable</c> 回呼內明確指定 <see cref="WordTablePreset.Plain"/> 時，
    /// 主題預設樣式不會覆寫呼叫端的明確設定。
    /// </summary>
    [TestMethod]
    public void GivenThemeWithHeaderAccent_WhenCallingAddTableWithExplicitPlainStyle_ThenPreservesPlainPreset()
    {
        // Arrange
        var theme = new OoxmlTheme(
            name: "HeaderAccentOverrideTest",
            styles: new OoxmlDocumentStyleDefaults { WordTablePreset = WordTablePreset.HeaderAccent });
        var builder = new PdfDocumentBuilder().WithTheme(theme);

        // Act
        builder.AddTable(t => t
            .Style(WordTablePreset.Plain)
            .AddHeaderRow("ColA", "ColB")
            .AddRow("1", "2"));

        // Assert
        var tableBlock = (PdfTableBlock)builder.Pages[0].Blocks[0];
        Assert.AreEqual(WordTablePreset.Plain, tableBlock.Table.Preset);
    }
}
