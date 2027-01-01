using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證緊湊化後之 <see cref="WordReadRun"/> 與 <see cref="WordReadParagraph"/> 在精簡與全欄位模式下均完整無損往返。
/// </summary>
[TestClass]
public sealed class WordCompactReadModelsTests
{
    /// <summary>驗證預設精簡 <see cref="WordReadRun"/> 之全部 34 個屬性皆為預期預設值。</summary>
    [TestMethod]
    public void Given_MinimalWordReadRun_When_Inspected_Then_AllOptionalPropertiesAreDefault()
    {
        // Arrange
        // Act
        var run = new WordReadRun("Hello", bold: true, colorHex: "0F6CBD", fontSizePt: 11.0);

        // Assert
        Assert.AreEqual("Hello", run.Text);
        Assert.IsTrue(run.Bold);
        Assert.IsFalse(run.Italic);
        Assert.IsFalse(run.Underline);
        Assert.IsFalse(run.Strikethrough);
        Assert.AreEqual("0F6CBD", run.ColorHex);
        Assert.AreEqual(11.0, run.FontSizePt);
        Assert.IsNull(run.FontName);
        Assert.IsNull(run.HyperlinkUri);
        Assert.IsNull(run.CharacterStyleId);
        Assert.IsNull(run.HighlightColor);
        Assert.IsFalse(run.IsSubscript);
        Assert.IsFalse(run.IsSuperscript);
        Assert.IsFalse(run.IsAllCaps);
        Assert.IsFalse(run.IsSmallCaps);
        Assert.IsFalse(run.IsDoubleStrikethrough);
        Assert.IsFalse(run.IsVanish);
        Assert.IsFalse(run.IsRightToLeft);
        Assert.IsNull(run.UnderlineStyle);
        Assert.IsNull(run.ShadingFillHex);
        Assert.IsNull(run.Language);
        Assert.IsFalse(run.HasGlow);
        Assert.IsFalse(run.HasShadow);
        Assert.IsFalse(run.HasReflection);
        Assert.IsNull(run.KerningPt);
        Assert.IsNull(run.PositionPt);
        Assert.IsNull(run.CharacterScalePercent);
        Assert.IsNull(run.EmphasisMark);
        Assert.IsFalse(run.IsEmboss);
        Assert.IsFalse(run.IsImprint);
        Assert.IsFalse(run.IsOutline);
        Assert.IsFalse(run.IsTextShadow);
        Assert.IsFalse(run.IsSpecVanish);
        Assert.IsFalse(run.IsNoProof);
    }

    /// <summary>驗證全屬性填入之 <see cref="WordReadRun"/> 可完整保留所有位元旗標與延伸欄位。</summary>
    [TestMethod]
    public void Given_FullyPopulatedWordReadRun_When_Inspected_Then_All34PropertiesRoundTrip()
    {
        // Arrange
        // Act
        var run = new WordReadRun(
            text: "Full",
            bold: true, italic: true, underline: true, strikethrough: true,
            colorHex: "112233", fontSizePt: 14.5, fontName: "Segoe UI", hyperlinkUri: "https://example.com",
            characterStyleId: "Strong", highlightColor: "yellow",
            isSubscript: true, isSuperscript: true, isAllCaps: true, isSmallCaps: true,
            isDoubleStrikethrough: true, isVanish: true, isRightToLeft: true,
            underlineStyle: "double", shadingFillHex: "DDEEFF", language: "zh-TW",
            hasGlow: true, hasShadow: true, hasReflection: true,
            kerningPt: 12.0, positionPt: 2.5, characterScalePercent: 110, emphasisMark: "dot",
            isEmboss: true, isImprint: true, isOutline: true, isTextShadow: true, isSpecVanish: true, isNoProof: true);

        // Assert
        Assert.AreEqual("Full", run.Text);
        Assert.IsTrue(run.Bold && run.Italic && run.Underline && run.Strikethrough);
        Assert.AreEqual("112233", run.ColorHex);
        Assert.AreEqual(14.5, run.FontSizePt);
        Assert.AreEqual("Segoe UI", run.FontName);
        Assert.AreEqual("https://example.com", run.HyperlinkUri);
        Assert.AreEqual("Strong", run.CharacterStyleId);
        Assert.AreEqual("yellow", run.HighlightColor);
        Assert.IsTrue(run.IsSubscript && run.IsSuperscript && run.IsAllCaps && run.IsSmallCaps);
        Assert.IsTrue(run.IsDoubleStrikethrough && run.IsVanish && run.IsRightToLeft);
        Assert.AreEqual("double", run.UnderlineStyle);
        Assert.AreEqual("DDEEFF", run.ShadingFillHex);
        Assert.AreEqual("zh-TW", run.Language);
        Assert.IsTrue(run.HasGlow && run.HasShadow && run.HasReflection);
        Assert.AreEqual(12.0, run.KerningPt);
        Assert.AreEqual(2.5, run.PositionPt);
        Assert.AreEqual(110, run.CharacterScalePercent);
        Assert.AreEqual("dot", run.EmphasisMark);
        Assert.IsTrue(run.IsEmboss && run.IsImprint && run.IsOutline && run.IsTextShadow && run.IsSpecVanish && run.IsNoProof);
    }

    /// <summary>驗證 <see cref="WordReadParagraph"/> 的三態布林、對齊方式與標題層級（含超出 1..9 之值）皆可正確封裝解包。</summary>
    [TestMethod]
    [DataRow(null, null, null)]
    [DataRow(1, TextAlignment.Left, false)]
    [DataRow(9, TextAlignment.Justify, true)]
    [DataRow(12, TextAlignment.Center, false)]
    public void Given_ParagraphFlagsAndHeadingLevel_When_Constructed_Then_RoundTripsExactValues(
        int? headingLevel,
        TextAlignment? alignment,
        bool? triState)
    {
        // Arrange
        var runs = new[] { new WordReadRun("Sample") };

        // Act
        var p = new WordReadParagraph(
            text: "Sample",
            styleId: "Heading1",
            headingLevel: headingLevel,
            alignment: alignment,
            runs: runs,
            isRightToLeft: triState == true,
            keepNext: triState == false,
            keepLines: triState == true,
            pageBreakBefore: triState == false,
            widowControl: triState,
            contextualSpacing: triState == true,
            mirrorIndents: triState == false,
            suppressAutoHyphens: triState == true,
            suppressLineNumbers: triState == false,
            snapToGrid: triState,
            kinsoku: triState,
            overflowPunctuation: triState,
            topLinePunctuation: triState,
            autoSpaceEastAsiaAndLatin: triState,
            autoSpaceEastAsiaAndNumbers: triState);

        // Assert
        Assert.AreEqual(headingLevel, p.HeadingLevel);
        Assert.AreEqual(alignment, p.Alignment);
        Assert.AreEqual(triState, p.WidowControl);
        Assert.AreEqual(triState, p.SnapToGrid);
        Assert.AreEqual(triState, p.Kinsoku);
        Assert.AreEqual(triState, p.OverflowPunctuation);
        Assert.AreEqual(triState, p.TopLinePunctuation);
        Assert.AreEqual(triState, p.AutoSpaceEastAsiaAndLatin);
        Assert.AreEqual(triState, p.AutoSpaceEastAsiaAndNumbers);
        Assert.AreEqual(0, p.TabStops.Count);
        Assert.AreEqual(0, p.Fields.Count);
        Assert.IsNull(p.Borders);
    }

    /// <summary>驗證全屬性填入之 <see cref="WordReadParagraph"/> 正確保存延伸排版與清單欄位。</summary>
    [TestMethod]
    public void Given_FullyPopulatedWordReadParagraph_When_Inspected_Then_AllExtrasRoundTrip()
    {
        // Arrange
        var borders = new WordReadBorders(top: new WordReadBorder("single", "000000", 0.5, 0));
        var tabs = new[] { new WordReadTabStop(36.0, "right", "dot") };
        var fields = new[] { new WordReadField("PAGE", "1", IsSimpleField: true) };

        // Act
        var p = new WordReadParagraph(
            text: "Item", styleId: "ListParagraph", headingLevel: 3, alignment: TextAlignment.Right,
            runs: [new WordReadRun("Item")],
            isRightToLeft: true,
            numberingId: 7, numberingLevel: 2, numberingFormat: "decimal", numberingLevelText: "%1.%2.",
            spaceBeforePt: 6.0, spaceAfterPt: 4.0, lineSpacingMultiple: 1.5,
            leftIndentPt: 18.0, rightIndentPt: 12.0, firstLineIndentPt: 6.0, hangingIndentPt: 9.0,
            shadingFillHex: "F0F0F0", keepNext: true, keepLines: true, pageBreakBefore: true,
            widowControl: true, borders: borders, tabStops: tabs, fields: fields,
            contextualSpacing: true, mirrorIndents: true, suppressAutoHyphens: true, suppressLineNumbers: true,
            snapToGrid: false, verticalTextAlignment: "center", kinsoku: true, overflowPunctuation: false,
            topLinePunctuation: true, autoSpaceEastAsiaAndLatin: false, autoSpaceEastAsiaAndNumbers: true);

        // Assert
        Assert.AreEqual(7, p.NumberingId);
        Assert.AreEqual(2, p.NumberingLevel);
        Assert.AreEqual("decimal", p.NumberingFormat);
        Assert.AreEqual("%1.%2.", p.NumberingLevelText);
        Assert.AreEqual(6.0, p.SpaceBeforePt);
        Assert.AreEqual(4.0, p.SpaceAfterPt);
        Assert.AreEqual(1.5, p.LineSpacingMultiple);
        Assert.AreEqual(18.0, p.LeftIndentPt);
        Assert.AreEqual(12.0, p.RightIndentPt);
        Assert.AreEqual(6.0, p.FirstLineIndentPt);
        Assert.AreEqual(9.0, p.HangingIndentPt);
        Assert.AreEqual("F0F0F0", p.ShadingFillHex);
        Assert.AreSame(borders, p.Borders);
        Assert.AreEqual(1, p.TabStops.Count);
        Assert.AreEqual(1, p.Fields.Count);
        Assert.AreEqual("center", p.VerticalTextAlignment);
    }
}
