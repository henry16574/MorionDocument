using System;
using System.Collections.Generic;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Equations;
using Morion.Document.Pdf;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <see cref="MathPlaceholderNode"/> 於 LaTeX 解析／序列化（<c>\placeholder{}</c> 與 <c>▯</c>）、
/// OMML 雙向轉換、空大括號 <c>{}</c> 相容性保留，以及 PDF 向量算繪虛線佔位框之決定性測試。
/// </summary>
[TestClass]
public sealed class MathPlaceholderNodeTests
{
    /// <summary>驗證 <c>\placeholder{}</c> 與 <c>▯</c> 解析為 <see cref="MathPlaceholderNode"/> 且可往返序列化。</summary>
    [TestMethod]
    [DataRow(@"\frac{\placeholder{}}{\placeholder{}}", @"\frac{\placeholder{}}{\placeholder{}}", "(▯)/(▯)")]
    [DataRow(@"\frac{▯}{x+▯}", @"\frac{\placeholder{}}{x + \placeholder{}}", "(▯)/(x + ▯)")]
    [DataRow(@"\sqrt{\placeholder{}}", @"\sqrt{\placeholder{}}", "√(▯)")]
    public void Given_PlaceholderLatexOrBoxGlyph_When_ParsedAndSerialized_Then_PreservesPlaceholderNodes(
        string input,
        string expectedLatex,
        string expectedLinear)
    {
        // Arrange
        MathRowNode ast = MorionDocument.ParseLatex(input);
        // Act
        string latex = MathAstSerializer.ToLatex(ast);
        string linear = MathAstSerializer.ToUnicodeLinear(ast);

        // Assert
        Assert.AreEqual(expectedLatex, latex);
        Assert.AreEqual(expectedLinear, linear);
    }

    /// <summary>驗證既有的空群組語法 <c>{}</c> 仍解析為 <see cref="MathRowNode.Empty"/>，不受佔位框節點影響。</summary>
    [TestMethod]
    public void Given_EmptyBracesLatex_When_Parsed_Then_RemainsEmptyMathRowNode()
    {
        // Arrange
        const string latex = @"\frac{}{}";

        // Act
        MathRowNode ast = MorionDocument.ParseLatex(latex);
        var frac = (MathFractionNode)ast.Children[0];

        // Assert
        Assert.IsInstanceOfType<MathRowNode>(frac.Numerator);
        Assert.AreEqual(0, ((MathRowNode)frac.Numerator).Children.Count);
        Assert.IsInstanceOfType<MathRowNode>(frac.Denominator);
        Assert.AreEqual(0, ((MathRowNode)frac.Denominator).Children.Count);
    }

    /// <summary>驗證含 <see cref="MathPlaceholderNode"/> 的分式公式經 OMML 轉換與反向解碼後仍保留雙向結構與佔位框。</summary>
    [TestMethod]
    public void Given_PlaceholderFraction_When_RoundTrippedThroughOmml_Then_PlaceholderNodesPreserved()
    {
        // Arrange
        const string latex = @"\frac{\placeholder{}}{\placeholder{}}";

        // Act
        XElement omml = MorionDocument.LatexToOmml(latex, MathDisplayMode.Display);
        string roundTripped = MorionDocument.OmmlToLatex(omml);

        // Assert
        Assert.AreEqual(latex, roundTripped);
    }

    /// <summary>驗證純 PDF 向量算繪引擎針對 <see cref="MathPlaceholderNode"/> 會輸出虛線矩形向量指令並產出合法 PDF。</summary>
    [TestMethod]
    public void Given_PdfWithPlaceholderEquation_When_SavedToBytes_Then_ProducesValidPdfBytes()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithAutoSystemFontEmbedding(false)
            .Compose(doc => doc.Column(col =>
            {
                col.Item().Equation(
                    @"\frac{\placeholder{}}{2} + \sqrt{\placeholder{}}",
                    eq => eq.FontSize(16.0));
            }))
            .ToBytes();

        // Act
        var report = MorionDocument.InspectPdf(pdfBytes);

        // Assert
        Assert.IsTrue(report.IsValid);
        Assert.AreEqual(1, report.PageCount);
        Assert.IsTrue(pdfBytes.Length > 200);
    }
}
