using System;
using System.Collections.Generic;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Equations;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證單遍零 AST 直寫引擎 <see cref="OmmlXmlCodec.ParseLatexToOmmlDirect"/>
/// 與雙遍 <see cref="MathLatexParser.Parse"/> + <see cref="OmmlXmlCodec.ToOmmlElement"/> 輸出完全等價。
/// </summary>
[TestClass]
public sealed class DirectLatexOmmlEquivalenceTests
{
    /// <summary>驗證全部 12 組經典數學預設於 Display 與 Inline 模式下直寫與雙遍輸出完全一致。</summary>
    [TestMethod]
    public void Given_All12MathPresets_When_ConvertedDirectAndViaAst_Then_XmlOutputsMatchExactly()
    {
        // Arrange
        IReadOnlyList<MathEquationPreset> presets = MorionDocument.GetMathPresets();
        var diffs = new List<string>();

        // Act
        for (int i = 0; i < presets.Count; i++)
        {
            MathEquationPreset preset = presets[i];
            foreach (MathDisplayMode mode in new[] { MathDisplayMode.Display, MathDisplayMode.Inline })
            {
                string expected = OmmlXmlCodec.ToOmmlElement(MathLatexParser.Parse(preset.Latex), mode)
                    .ToString(SaveOptions.DisableFormatting);
                string actual = OmmlXmlCodec.ParseLatexToOmmlDirect(preset.Latex, mode)
                    .ToString(SaveOptions.DisableFormatting);
                if (!string.Equals(expected, actual, StringComparison.Ordinal))
                {
                    diffs.Add($"Preset '{preset.Id}' ({mode}):\n  AST:    {expected}\n  Direct: {actual}");
                }
            }
        }

        // Assert
        Assert.AreEqual(0, diffs.Count, string.Join(Environment.NewLine, diffs));
    }

    /// <summary>驗證全部 9 類結構範本與自訂樣式選項下直寫與雙遍輸出完全一致。</summary>
    [TestMethod]
    public void Given_TemplatesAndCustomOptions_When_ConvertedDirectAndViaAst_Then_XmlOutputsMatchExactly()
    {
        // Arrange
        IReadOnlyList<MathTemplateSnippet> templates = MorionDocument.GetMathTemplates();
        var opts = new MathEquationOptions(
            DisplayMode: MathDisplayMode.Display,
            Alignment: TextAlignment.Left,
            FontSizePt: 16.0,
            ColorHex: "0F6CBD");
        var diffs = new List<string>();

        // Act
        for (int i = 0; i < templates.Count; i++)
        {
            string latex = templates[i].LatexSnippet;
            string expected = OmmlXmlCodec.ToOmmlElement(MathLatexParser.Parse(latex), MathDisplayMode.Display, opts)
                .ToString(SaveOptions.DisableFormatting);
            string actual = OmmlXmlCodec.ParseLatexToOmmlDirect(latex, MathDisplayMode.Display, opts)
                .ToString(SaveOptions.DisableFormatting);
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                diffs.Add($"Template '{templates[i].Id}':\n  AST:    {expected}\n  Direct: {actual}");
            }
        }

        // Assert
        Assert.AreEqual(0, diffs.Count, string.Join(Environment.NewLine, diffs));
    }

    /// <summary>驗證邊界與異常 LaTeX 輸入（空字串、巢狀樣式、質數撇號、矩陣與未閉合括號）直寫與雙遍輸出一致。</summary>
    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow(@"\mathbf{x}_1'^2 + f''(x)")]
    [DataRow(@"\lim_{x \to 0} \frac{\sin x}{x} = 1")]
    [DataRow(@"\binom{n}{k} = \frac{n!}{k!(n-k)!}")]
    [DataRow(@"\begin{cases} x & x \ge 0 \\ -x & x < 0 \end{cases}")]
    [DataRow(@"\frac{a}")]
    [DataRow(@"\sqrt[3]{x + ")]
    public void Given_EdgeCaseLatex_When_ConvertedDirectAndViaAst_Then_XmlOutputsMatchExactly(string latex)
    {
        // Arrange
        string expected = OmmlXmlCodec.ToOmmlElement(MathLatexParser.Parse(latex), MathDisplayMode.Display)
            .ToString(SaveOptions.DisableFormatting);

        // Act
        string actual = OmmlXmlCodec.ParseLatexToOmmlDirect(latex, MathDisplayMode.Display)
            .ToString(SaveOptions.DisableFormatting);

        // Assert
        Assert.AreEqual(expected, actual);
    }

    /// <summary>驗證傳入非法十六進位色碼選項時，直寫轉換器應擲出 ArgumentException（反面測試）。</summary>
    [TestMethod]
    public void Given_InvalidColorHexOption_When_ParseLatexToOmmlDirect_Then_ThrowsArgumentException()
    {
        // Arrange
        var invalidOptions = new MathEquationOptions(
            DisplayMode: MathDisplayMode.Display,
            Alignment: TextAlignment.Center,
            FontSizePt: 14.0,
            ColorHex: "#ZZZZZZ");

        // Act
        Action act = () => OmmlXmlCodec.ParseLatexToOmmlDirect("x^2 + 1", MathDisplayMode.Display, invalidOptions);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }
}
