using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Html;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Pdf.StandaloneTests;

/// <summary>
/// 第二輪 HTML5 與 CSS3 轉 PDF 引擎深度稽核之回歸測試，驗證深層 <c>@media</c> 堆疊溢位防禦、
/// 危險 URI 協議（<c>javascript:</c>/<c>vbscript:</c>/<c>data:</c>）控制字元繞過攔截、CSS <c>NaN</c>/<c>Infinity</c> 數值防護、
/// <c>html</c>/<c>body</c> 與表格區段（<c>thead</c>/<c>tbody</c>/<c>tfoot</c>）樣式祖先追蹤與 <c>display:none</c>、
/// CSS 後代組合子回溯、串接覆寫（<c>font-family</c>、<c>border:0px</c>、<c>background</c>、<c>margin</c>、<c>a{text-decoration:none}</c>）、
/// 線性漸層角度校正、表格結構標籤去重、區段獨立欄數計算與跨區段空白摺疊。
/// </summary>
[TestClass]
public sealed class PdfHtmlLayoutCompilationTests
{
    private static readonly char[] PdfTokenDelimiters =
        [' ', '\t', '\r', '\n', '[', ']', '(', ')', '<', '>', '/'];

    private static readonly char[] WhitespaceDelimiters =
        [' ', '\t', '\r', '\n'];

    #region 1. 深層 @media 巢狀遞迴防禦

    /// <summary>
    /// 驗證當 CSS 包含 8,000 層巢狀 <c>@media</c> 區塊時，解析與轉換不會發生 <see cref="StackOverflowException"/> 並能正常輸出文件文字。
    /// </summary>
    [TestMethod]
    public void Given_EightThousandNestedAtMediaBlocks_When_ConvertingHtmlToPdf_Then_CompletesWithoutStackOverflow()
    {
        // Arrange
        const int nestingDepth = 8_000;
        var sb = new StringBuilder(nestingDepth * 9 + 64);
        sb.Append("<style>");
        for (int i = 0; i < nestingDepth; i++)
            sb.Append("@media{");
        sb.Append("p{color:red}");
        for (int i = 0; i < nestingDepth; i++)
            sb.Append('}');
        sb.Append("</style><p>DeepMediaSafe</p>");
        string html = sb.ToString();

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        string extracted = MorionPdf.ExtractText(pdfBytes);

        // Assert
        Assert.IsTrue(pdfBytes.Length > 100);
        StringAssert.Contains(extracted, "DeepMediaSafe");
    }

    /// <summary>
    /// 驗證正常深度內的巢狀 <c>@media print</c> 規則與內含 CSS 註解能正確解析並套用文字顏色。
    /// </summary>
    [TestMethod]
    public void Given_ShallowNestedAtMediaPrintWithComments_When_ConvertingHtmlToPdf_Then_AppliesInnerRuleColor()
    {
        // Arrange
        const string html = """
            <style>
              /* outer comment */
              @media print {
                /* inner comment */
                @media all {
                  p { color: #FF0000; }
                }
              }
            </style>
            <p>PrintRedText</p>
            """;

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);

        // Assert
        Assert.AreEqual(1, scenes.Count);
        PdfRenderTextRun? run = FindTextRunContaining(scenes[0], "PrintRedText");
        Assert.IsNotNull(run);
        Assert.AreEqual("#FF0000", run.ColorHex.ToUpperInvariant());
    }

    #endregion

    #region 2. 危險 URI 協議與控制字元繞過攔截

    /// <summary>
    /// 驗證含有前導空白、換行實體、嵌入控制字元或大小寫混淆的 <c>javascript:</c>、<c>vbscript:</c> 與 <c>data:</c> 超連結皆被攔截，不輸出任何 PDF 連結註解。
    /// </summary>
    [TestMethod]
    public void Given_ObfuscatedDangerousHrefSchemes_When_ConvertingHtmlToPdf_Then_EmitsNoLinkAnnotation()
    {
        // Arrange
        const string html = """
            <p>
              <a href="  javascript:alert(1)">SpaceJS</a>
              <a href="&#10;javascript:alert(2)">LfJS</a>
              <a href="java&#x09;script:alert(3)">TabJS</a>
              <a href="&#127;VbScRiPt:msgbox(1)">DelVbs</a>
              <a href="  DATA:text/html,&lt;script&gt;alert(4)&lt;/script&gt;">DataUri</a>
            </p>
            """;

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        string fullPdfText = ExtractAllPdfText(pdfBytes);

        // Assert
        using PdfReaderDocument doc = MorionPdf.Open(pdfBytes);
        Assert.IsFalse(doc.GetPage(1).PageDict.ContainsKey("Annots"),
            "Dangerous obfuscated URI schemes must never produce PDF link annotations.");
        Assert.IsFalse(fullPdfText.Contains("/S /URI", StringComparison.Ordinal));
        StringAssert.Contains(doc.GetPage(1).ExtractText(), "SpaceJS");
    }

    /// <summary>
    /// 驗證前後含有空白的安全 <c>https://</c> 超連結經修剪後仍可正常輸出可點擊之 PDF <c>/URI</c> 連結註解。
    /// </summary>
    [TestMethod]
    public void Given_TrimmedSafeHttpsHref_When_ConvertingHtmlToPdf_Then_EmitsHttpsLinkAnnotation()
    {
        // Arrange
        const string html = """<p><a href="  https://example.com/audit-report  ">AuditLink</a></p>""";

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        string fullPdfText = ExtractAllPdfText(pdfBytes);

        // Assert
        using PdfReaderDocument doc = MorionPdf.Open(pdfBytes);
        Assert.IsTrue(doc.GetPage(1).PageDict.ContainsKey("Annots"));
        StringAssert.Contains(fullPdfText, "https://example.com/audit-report");
    }

    /// <summary>
    /// 驗證 <see cref="HtmlToPdfTableAndInlineCompiler.TrySanitizeHyperlinkHref"/> 會攔截夾雜 ASCII 控制字元之 <c>javascript:</c> 協議並回傳 <see langword="false"/>。
    /// </summary>
    [TestMethod]
    public void Given_ControlCharEmbeddedJavascriptHref_When_SanitizingHref_Then_ReturnsFalse()
    {
        // Arrange
        const string maliciousHref = " \t\r\n\u007Fja\x01va\tscr\nipt:alert(1)";

        // Act
        bool allowed = HtmlToPdfTableAndInlineCompiler.TrySanitizeHyperlinkHref(maliciousHref, out string safeHref);

        // Assert
        Assert.IsFalse(allowed);
        Assert.AreEqual(string.Empty, safeHref);
    }

    #endregion

    #region 3. CSS NaN 與 Infinity 非有限數值防護

    /// <summary>
    /// 驗證 <c>@page</c> 與行內樣式包含 <c>NaN</c> 及 <c>Infinity</c> 數值時會被完整拒絕，頁面維持預設 A4 尺寸且 PDF 內容串流不得出現 <c>NaN</c> 或 <c>Infinity</c> 權杖。
    /// </summary>
    [TestMethod]
    public void Given_NonFiniteCssValuesInAtPageAndDeclarations_When_ConvertingHtmlToPdf_Then_RejectsNonFiniteValuesAndEmitsCleanPdf()
    {
        // Arrange
        const string html = """
            <style>
              @page { size: Infinitypt Infinitypt; margin: NaNpt; }
            </style>
            <div style="padding:NaNpx;width:Infinitypx;font-size:NaNpt;line-height:NaN;opacity:NaN;box-shadow:NaNpx NaNpx 4px black;background:linear-gradient(NaNdeg,red,blue);color:rgb(NaN,Infinity,0)">FiniteGuardBody</div>
            """;

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        string decodedStreams = ExtractDecodedFlateStreams(pdfBytes);

        // Assert
        using PdfReaderDocument doc = MorionPdf.Open(pdfBytes);
        Assert.AreEqual(595.28, doc.GetPage(1).WidthPt, 0.5);
        Assert.AreEqual(841.89, doc.GetPage(1).HeightPt, 0.5);
        Assert.IsFalse(ContainsPdfToken(decodedStreams, "NaN"), "PDF content stream must not contain NaN.");
        Assert.IsFalse(ContainsPdfToken(decodedStreams, "Infinity"), "PDF content stream must not contain Infinity.");
        Assert.IsFalse(ContainsPdfToken(decodedStreams, "-Infinity"), "PDF content stream must not contain -Infinity.");
        StringAssert.Contains(doc.GetPage(1).ExtractText(), "FiniteGuardBody");
    }

    /// <summary>
    /// 驗證 CSS 長度、顏色通道與角度解析器遇到 <c>NaN</c>、<c>Infinity</c> 與單位乘法溢位時皆回傳 <see langword="false"/>。
    /// </summary>
    [TestMethod]
    public void Given_NonFiniteLengthAndColorInputs_When_ParsingCssValues_Then_RejectsAllNonFiniteInputs()
    {
        // Arrange
        string[] invalidLengths = ["NaNpx", "Infinitypt", "-Infinityem", "NaN%", "1e308in"];
        string[] invalidColors = ["rgb(NaN, 0, 0)", "rgba(255, 0, 0, NaN)", "hsl(NaNdeg, 50%, 50%)", "hsl(Infinityturn, 50%, 50%)"];
        bool anyAccepted = false;

        // Act
        foreach (string len in invalidLengths)
        {
            if (HtmlCssComputedStyle.TryParseLengthPt(len, 10.5, 10.5, 500.0, out _))
                anyAccepted = true;
        }
        foreach (string col in invalidColors)
        {
            if (HtmlCssComputedStyle.TryParseColorWithAlpha(col, out _, out _))
                anyAccepted = true;
        }

        // Assert
        Assert.IsFalse(anyAccepted);
    }

    /// <summary>
    /// 驗證合法有限的 <c>@page</c> 頁面尺寸與 CSS 數值宣告能正確套用於 PDF 頁面尺寸與文字色彩（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_ValidFiniteAtPageAndStyleValues_When_ConvertingHtmlToPdf_Then_AppliesDimensionsAndColor()
    {
        // Arrange
        const string html = """
            <style>
              @page { size: 420pt 620pt; margin: 24pt; }
            </style>
            <p style="font-size: 14pt; color: rgb(255, 0, 0);">ValidFiniteText</p>
            """;

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);

        // Assert
        Assert.AreEqual(1, scenes.Count);
        Assert.AreEqual(420.0, scenes[0].WidthPt, 0.5);
        Assert.AreEqual(620.0, scenes[0].HeightPt, 0.5);
        PdfRenderTextRun? run = FindTextRunContaining(scenes[0], "ValidFiniteText");
        Assert.IsNotNull(run);
        Assert.AreEqual("#FF0000", run.ColorHex.ToUpperInvariant());
        Assert.AreEqual(14.0, run.FontSizePt, 0.5);
    }

    #endregion

    #region 4. html/body 與 thead/tbody/tfoot 樣式祖先追蹤與 display:none

    /// <summary>
    /// 驗證 <c>html</c> 與 <c>body</c> 皆會正確計算樣式並壓入祖先堆疊，使 <c>html { font-size }</c>、<c>rem</c>、<c>body p</c>、<c>body &gt; h1</c> 與 <c>#app</c> 選擇器皆能正確匹配與繼承。
    /// </summary>
    [TestMethod]
    public void Given_HtmlFontSizeAndBodySelectors_When_ConvertingHtmlToPdf_Then_MatchesAncestorsAndUpdatesRootRem()
    {
        // Arrange
        const string html = """
            <html>
              <head>
                <style>
                  html { font-size: 16pt; }
                  body > h1 { color: #0000FF; }
                  body p { color: #FF0000; }
                  #app .scaled { font-size: 1.5rem; }
                </style>
              </head>
              <body id="app">
                <h1>RootHeading</h1>
                <p>InheritedBodyPara</p>
                <div class="scaled">RemScaledText</div>
              </body>
            </html>
            """;

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);

        // Assert
        Assert.AreEqual(1, scenes.Count);
        PdfRenderTextRun? headingRun = FindTextRunContaining(scenes[0], "RootHeading");
        PdfRenderTextRun? bodyRun = FindTextRunContaining(scenes[0], "InheritedBodyPara");
        PdfRenderTextRun? remRun = FindTextRunContaining(scenes[0], "RemScaledText");
        Assert.IsNotNull(headingRun);
        Assert.IsNotNull(bodyRun);
        Assert.IsNotNull(remRun);
        Assert.AreEqual("#0000FF", headingRun.ColorHex.ToUpperInvariant());
        Assert.AreEqual("#FF0000", bodyRun.ColorHex.ToUpperInvariant());
        Assert.AreEqual(16.0, bodyRun.FontSizePt, 0.5);
        Assert.AreEqual(24.0, remRun.FontSizePt, 0.5);
    }

    /// <summary>
    /// 驗證表格會保留 <c>thead</c>/<c>tbody</c>/<c>tfoot</c> 區段元素至祖先堆疊，正確套用 <c>thead th</c>、<c>tbody tr:first-child</c>、區段與列背景色，並完整隱藏 <c>display:none</c> 之區段、列與儲存格。
    /// </summary>
    [TestMethod]
    public void Given_TableWithSectionSelectorsRowBackgroundAndDisplayNone_When_ConvertingHtmlToPdf_Then_AppliesSectionStylesAndSkipsHiddenElements()
    {
        // Arrange
        const string html = """
            <style>
              thead th { color: #FFFFFF; }
              tbody tr:first-child { background: #FEF08A; }
              tfoot td { color: #008000; }
            </style>
            <table>
              <thead style="background:#000000">
                <tr><th>HeaderTitle</th></tr>
              </thead>
              <tbody>
                <tr><td>FirstRowCell</td></tr>
                <tr style="display:none"><td>HiddenRowCell</td></tr>
                <tr><td>VisibleCell</td><td style="display:none">HiddenSingleCell</td></tr>
              </tbody>
              <tbody style="display:none">
                <tr><td>HiddenSectionCell</td></tr>
              </tbody>
              <tfoot>
                <tr><td>FooterTotal</td></tr>
              </tfoot>
            </table>
            """;

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);
        string extracted = MorionPdf.ExtractText(pdfBytes);

        // Assert
        Assert.AreEqual(1, scenes.Count);
        StringAssert.Contains(extracted, "HeaderTitle");
        StringAssert.Contains(extracted, "FirstRowCell");
        StringAssert.Contains(extracted, "VisibleCell");
        StringAssert.Contains(extracted, "FooterTotal");
        Assert.IsFalse(extracted.Contains("HiddenRowCell", StringComparison.Ordinal));
        Assert.IsFalse(extracted.Contains("HiddenSingleCell", StringComparison.Ordinal));
        Assert.IsFalse(extracted.Contains("HiddenSectionCell", StringComparison.Ordinal));

        PdfRenderTextRun? headerRun = FindTextRunContaining(scenes[0], "HeaderTitle");
        PdfRenderTextRun? footerRun = FindTextRunContaining(scenes[0], "FooterTotal");
        Assert.IsNotNull(headerRun);
        Assert.IsNotNull(footerRun);
        Assert.AreEqual("#FFFFFF", headerRun.ColorHex.ToUpperInvariant());
        Assert.AreEqual("#008000", footerRun.ColorHex.ToUpperInvariant());
        Assert.IsNotNull(FindRectWithFill(scenes[0], "#000000"), "Expected thead background fill #000000.");
        Assert.IsNotNull(FindRectWithFill(scenes[0], "#FEF08A"), "Expected tbody tr:first-child background fill #FEF08A.");
    }

    #endregion

    #region 5. CSS 後代組合子回溯匹配

    /// <summary>
    /// 驗證當內層重複出現相同類別阻斷直接子代選擇器時，後代組合子會回溯外層祖先並正確匹配 <c>.a &gt; .b span</c>（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_InnerDuplicateClassBreakingDirectChildSelector_When_ConvertingHtmlToPdf_Then_BacktracksToOuterAncestorAndMatches()
    {
        // Arrange
        const string html = """
            <style>
              .a > .b span { color: #FF0000; }
            </style>
            <div class="a">
              <div class="b">
                <div class="c">
                  <div class="b"><span>BacktrackHit</span></div>
                </div>
              </div>
            </div>
            """;

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);

        // Assert
        Assert.AreEqual(1, scenes.Count);
        PdfRenderTextRun? run = FindTextRunContaining(scenes[0], "BacktrackHit");
        Assert.IsNotNull(run);
        Assert.AreEqual("#FF0000", run.ColorHex.ToUpperInvariant());
    }

    /// <summary>
    /// 驗證當所有 <c>.b</c> 祖先皆非 <c>.a</c> 的直接子代時，<c>.a &gt; .b span</c> 不得誤匹配（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_NoDirectChildMatchInAncestorChain_When_ConvertingHtmlToPdf_Then_DoesNotApplySelectorRule()
    {
        // Arrange
        const string html = """
            <style>
              .a > .b span { color: #FF0000; }
            </style>
            <div class="a">
              <div class="c">
                <div class="b"><span>BacktrackMiss</span></div>
              </div>
            </div>
            """;

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);

        // Assert
        Assert.AreEqual(1, scenes.Count);
        PdfRenderTextRun? run = FindTextRunContaining(scenes[0], "BacktrackMiss");
        Assert.IsNotNull(run);
        Assert.IsFalse(string.Equals("#FF0000", run.ColorHex, StringComparison.OrdinalIgnoreCase));
    }

    #endregion

    #region 6. CSS 串接覆寫（font-family / border:0px / background / margin / a text-decoration）

    /// <summary>
    /// 驗證較高優先權之非等寬 <c>font-family</c> 宣告能正確覆寫繼承字型家族並清除 <c>Monospace</c> 旗標。
    /// </summary>
    [TestMethod]
    public void Given_InheritedMonospaceFontFamily_When_OverriddenWithNonMonospaceFontFamily_Then_UpdatesFamilyAndClearsMonospace()
    {
        // Arrange
        var style = new HtmlCssComputedStyle();
        style.ApplyDeclaration("font-family", "'Courier New', monospace", 10.5, 10.5, 500.0);

        // Act
        style.ApplyDeclaration("font-family", "'Inter', sans-serif", 10.5, 10.5, 500.0);

        // Assert
        Assert.AreEqual("Inter", style.FontFamily);
        Assert.IsFalse(style.Monospace);
    }

    /// <summary>
    /// 驗證 <c>border: 0px</c>、<c>border: 0px solid red</c> 與 <c>border-style: hidden</c> 皆會清除邊框寬度為 <c>0</c>，不殘留預設 <c>0.75pt</c> 邊框。
    /// </summary>
    [TestMethod]
    public void Given_ExistingBorders_When_OverriddenWithZeroPxOrHidden_Then_ClearsAllBorderWidths()
    {
        // Arrange
        var style = new HtmlCssComputedStyle();
        style.ApplyDeclaration("border", "2pt solid #FF0000", 10.5, 10.5, 500.0);

        // Act
        style.ApplyDeclaration("border-top", "0px solid #FF0000", 10.5, 10.5, 500.0);
        style.ApplyDeclaration("border-right", "0pt", 10.5, 10.5, 500.0);
        style.ApplyDeclaration("border-bottom", "1px hidden #000000", 10.5, 10.5, 500.0);
        style.ApplyDeclaration("border-left", "none", 10.5, 10.5, 500.0);

        // Assert
        Assert.AreEqual(0.0, style.BorderTop.WidthPt);
        Assert.AreEqual(0.0, style.BorderRight.WidthPt);
        Assert.AreEqual(0.0, style.BorderBottom.WidthPt);
        Assert.AreEqual(0.0, style.BorderLeft.WidthPt);
    }

    /// <summary>
    /// 驗證對預設帶黃色螢光底的 <c>&lt;mark&gt;</c> 設定 <c>background: none</c> 時，應同時清除 <c>BackgroundHex</c> 與 <c>InlineBackgroundHex</c>。
    /// </summary>
    [TestMethod]
    public void Given_MarkElementWithBackgroundNone_When_ComputingStyle_Then_ClearsInlineBackgroundHex()
    {
        // Arrange
        HtmlElementNode root = HtmlDocumentParser.Parse("""<p><mark style="background: none">Unmarked</mark></p>""");
        HtmlCssStyleEngine engine = HtmlCssStyleEngine.Build(root, baseCss: null);
        HtmlElementNode pEl = (HtmlElementNode)root.Children[0];
        HtmlElementNode markEl = (HtmlElementNode)pEl.Children[0];
        var baseStyle = new HtmlCssComputedStyle();

        // Act
        HtmlCssComputedStyle computed = engine.ComputeStyle(markEl, [pEl], baseStyle, 10.5, 500.0, defaultFontFamily: null);

        // Assert
        Assert.IsNull(computed.BackgroundHex);
        Assert.IsNull(computed.InlineBackgroundHex);
    }

    /// <summary>
    /// 驗證純色 <c>background</c> 宣告覆寫先前的 <c>linear-gradient</c> 時，應清除 <c>BackgroundGradient</c> 並套用新的純色背景。
    /// </summary>
    [TestMethod]
    public void Given_GradientBackground_When_OverriddenWithSolidColor_Then_ClearsGradientAndAppliesSolidHex()
    {
        // Arrange
        var style = new HtmlCssComputedStyle();
        style.ApplyDeclaration("background", "linear-gradient(red, blue)", 10.5, 10.5, 500.0);

        // Act
        style.ApplyDeclaration("background", "#00FF00", 10.5, 10.5, 500.0);

        // Assert
        Assert.IsNull(style.BackgroundGradient);
        Assert.AreEqual("00FF00", style.BackgroundHex);
    }

    /// <summary>
    /// 驗證顯式水平外距（<c>margin: 0; margin-left: 60pt</c>）覆寫 <c>margin: 0 auto</c> 時，會重置置中旗標並於排版時套用實際左外距位移。
    /// </summary>
    [TestMethod]
    public void Given_MarginAutoOverriddenByExplicitLeftMargin_When_ConvertingHtmlToPdf_Then_AppliesLeftMarginInsteadOfCentering()
    {
        // Arrange
        const string html = """
            <style>
              @page { size: 500pt 400pt; margin: 40pt; }
              .box { margin: 0 auto; width: 180pt; height: 28pt; background: #FF0000; }
              .box.left-shifted { margin: 0; margin-left: 60pt; }
            </style>
            <div class="box left-shifted">ShiftedBox</div>
            """;

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);

        // Assert
        Assert.AreEqual(1, scenes.Count);
        PdfRenderRect? redRect = FindRectWithFill(scenes[0], "#FF0000");
        Assert.IsNotNull(redRect);
        Assert.AreEqual(100.0, redRect.LeftPt, 2.0,
            $"Expected LeftPt near 100pt (40pt page margin + 60pt element margin-left), got {redRect.LeftPt}.");
    }

    /// <summary>
    /// 驗證設定 <c>text-decoration: none</c> 的超連結仍保留可點擊連結註解，但不會繪製底線線段（反面／覆寫測試）。
    /// </summary>
    [TestMethod]
    public void Given_HyperlinkWithTextDecorationNone_When_ConvertingHtmlToPdf_Then_EmitsLinkWithoutUnderline()
    {
        // Arrange
        const string html = """<p><a href="https://example.com" style="text-decoration: none;">PlainHyperlink</a></p>""";

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);

        // Assert
        using PdfReaderDocument doc = MorionPdf.Open(pdfBytes);
        Assert.IsTrue(doc.GetPage(1).PageDict.ContainsKey("Annots"));
        Assert.AreEqual(1, scenes.Count);
        Assert.AreEqual(0, scenes[0].Rules.Count, "Hyperlink with text-decoration:none must not draw an underline rule.");
    }

    /// <summary>
    /// 驗證未覆寫裝飾樣式的預設超連結會同時輸出連結註解與底線線段（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_DefaultHyperlink_When_ConvertingHtmlToPdf_Then_EmitsLinkWithUnderline()
    {
        // Arrange
        const string html = """<p><a href="https://example.com">UnderlinedHyperlink</a></p>""";

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);

        // Assert
        using PdfReaderDocument doc = MorionPdf.Open(pdfBytes);
        Assert.IsTrue(doc.GetPage(1).PageDict.ContainsKey("Annots"));
        Assert.AreEqual(1, scenes.Count);
        Assert.IsTrue(scenes[0].Rules.Count > 0, "Default hyperlink should draw an underline rule.");
    }

    #endregion

    #region 7. CSS linear-gradient 角度校正

    /// <summary>
    /// 驗證 CSS 預設 <c>linear-gradient(red, blue)</c>（即 <c>180deg</c> / <c>to bottom</c>）在 PDF Shading <c>/Coords</c> 中呈垂直由上往下繪製（<c>x0 == x1</c> 且 <c>y0 &gt; y1</c>）。
    /// </summary>
    [TestMethod]
    public void Given_DefaultTopToBottomLinearGradient_When_ConvertingHtmlToPdf_Then_EmitsVerticalTopDownCoords()
    {
        // Arrange
        const string html = """<div style="background: linear-gradient(red, blue); width: 200pt; height: 100pt;">GradVertical</div>""";

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        string fullPdfText = ExtractAllPdfText(pdfBytes);
        bool parsed = TryExtractFirstShadingCoords(fullPdfText, out double x0, out double y0, out double x1, out double y1);

        // Assert
        Assert.IsTrue(parsed, "Expected Type 2 Shading /Coords in generated PDF.");
        Assert.AreEqual(x0, x1, 0.5, $"Expected vertical gradient (x0 == x1), got ({x0}, {y0}) -> ({x1}, {y1}).");
        Assert.IsTrue(y0 - y1 > 90.0, $"Expected top-to-bottom PDF Y direction (y0 > y1 by ~100pt), got y0={y0}, y1={y1}.");
    }

    /// <summary>
    /// 驗證 CSS <c>linear-gradient(to right, red, blue)</c>（即 <c>90deg</c>）在 PDF Shading <c>/Coords</c> 中呈水平由左往右繪製（<c>y0 == y1</c> 且 <c>x1 &gt; x0</c>）。
    /// </summary>
    [TestMethod]
    public void Given_ToRightLinearGradient_When_ConvertingHtmlToPdf_Then_EmitsHorizontalLeftToRightCoords()
    {
        // Arrange
        const string html = """<div style="background: linear-gradient(to right, red, blue); width: 200pt; height: 100pt;">GradHorizontal</div>""";

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        string fullPdfText = ExtractAllPdfText(pdfBytes);
        bool parsed = TryExtractFirstShadingCoords(fullPdfText, out double x0, out double y0, out double x1, out double y1);

        // Assert
        Assert.IsTrue(parsed, "Expected Type 2 Shading /Coords in generated PDF.");
        Assert.AreEqual(y0, y1, 0.5, $"Expected horizontal gradient (y0 == y1), got ({x0}, {y0}) -> ({x1}, {y1}).");
        Assert.IsTrue(x1 - x0 > 190.0, $"Expected left-to-right PDF X direction (x1 > x0 by ~200pt), got x0={x0}, x1={x1}.");
    }

    #endregion

    #region 8. 表格去重標籤、區段獨立欄數計算與跨區段空白摺疊

    /// <summary>
    /// 驗證啟用 PDF/UA 時，單一 HTML 表格僅會產出單層 <c>/S /Table</c> 結構節點，不得出現非法巢狀 <c>&lt;Table&gt;&lt;Table&gt;</c>。
    /// </summary>
    [TestMethod]
    public void Given_HtmlTableWithPdfUaConformance_When_ConvertingHtmlToPdf_Then_EmitsSingleTableStructureElement()
    {
        // Arrange
        const string html = """
            <table>
              <thead><tr><th>Name</th><th>Score</th></tr></thead>
              <tbody><tr><td>Alice</td><td>98</td></tr></tbody>
            </table>
            """;
        var opts = new HtmlToPdfOptions
        {
            Title = "Single Table Structure Test",
            PdfUaConformance = PdfUaConformanceLevel.PdfUa1,
            LanguageTag = "en-US"
        };

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html, opts);
        string fullPdfText = ExtractAllPdfText(pdfBytes);
        int tableStructCount = CountSubstringOccurrences(fullPdfText, "/S /Table");

        // Assert
        Assert.AreEqual(1, tableStructCount, $"Expected exactly 1 /S /Table structure element, found {tableStructCount}.");
    }

    /// <summary>
    /// 驗證 <c>thead</c> 內的 <c>rowspan="2"</c> 不得滲漏至 <c>tbody</c> 的欄數計算，維持 2 欄各 100pt 而不產生第 3 欄幽靈空欄。
    /// </summary>
    [TestMethod]
    public void Given_HtmlTableWithTheadRowspan_When_ConvertingHtmlToPdf_Then_ComputesColumnCountIndependentlyPerSection()
    {
        // Arrange
        const string html = """
            <div style="width: 200pt;">
              <table>
                <thead><tr><th rowspan="2">ColA</th><th>ColB</th></tr></thead>
                <tbody><tr><td style="background:#FF0000">1</td><td style="background:#0000FF">2</td></tr></tbody>
              </table>
            </div>
            """;

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);

        // Assert
        Assert.AreEqual(1, scenes.Count);
        PdfRenderRect? redCell = FindRectWithFill(scenes[0], "#FF0000");
        Assert.IsNotNull(redCell);
        Assert.AreEqual(100.0, redCell.WidthPt, 2.0,
            $"Expected 2-column cell width ~100pt (no phantom 3rd column), got {redCell.WidthPt}.");
    }

    /// <summary>
    /// 驗證相鄰行內 <c>&lt;span&gt;</c> 邊界的重複空白與 <c>&lt;br/&gt;</c> 後的前導空白皆會正確摺疊消除。
    /// </summary>
    [TestMethod]
    public void Given_AdjacentSpansAndBrWithWhitespace_When_ConvertingHtmlToPdf_Then_CollapsesDuplicateAndLeadingSpaces()
    {
        // Arrange
        const string html = """
            <p><span>Hello </span><span> world</span></p>
            <p>LineAlpha<br/> LineBeta</p>
            """;

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        string extracted = MorionPdf.ExtractText(pdfBytes);
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);

        // Assert
        StringAssert.Contains(extracted, "Hello world");
        Assert.IsFalse(extracted.Contains("Hello  world", StringComparison.Ordinal),
            "Adjacent inline spans must collapse boundary spaces into a single space.");
        Assert.AreEqual(1, scenes.Count);
        PdfRenderTextRun? alphaRun = FindTextRunContaining(scenes[0], "LineAlpha");
        PdfRenderTextRun? betaRun = FindTextRunContaining(scenes[0], "LineBeta");
        Assert.IsNotNull(alphaRun);
        Assert.IsNotNull(betaRun);
        Assert.IsFalse(betaRun.Text.StartsWith(' '), "Text immediately after <br/> must not retain a leading space.");
        Assert.AreEqual(alphaRun.LeftPt, betaRun.LeftPt, 1.0,
            $"Expected LineBeta to align flush with LineAlpha ({alphaRun.LeftPt}pt), got {betaRun.LeftPt}pt.");
    }

    #endregion

    #region Test Helpers

    private static PdfRenderTextRun? FindTextRunContaining(PdfPageRenderScene scene, string needle)
    {
        foreach (PdfRenderTextRun run in scene.TextRuns)
        {
            if (run.Text.Contains(needle, StringComparison.Ordinal))
                return run;
        }
        return null;
    }

    private static PdfRenderRect? FindRectWithFill(PdfPageRenderScene scene, string fillHex)
    {
        foreach (PdfRenderRect rect in scene.Rectangles)
        {
            if (string.Equals(rect.FillColorHex, fillHex, StringComparison.OrdinalIgnoreCase))
                return rect;
        }
        return null;
    }

    private static bool ContainsPdfToken(string contentStream, string token)
    {
        foreach (string part in contentStream.Split(PdfTokenDelimiters, StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(part, token, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static int CountSubstringOccurrences(string text, string pattern)
    {
        int count = 0;
        int idx = 0;
        while ((idx = text.IndexOf(pattern, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += pattern.Length;
        }
        return count;
    }

    private static bool TryExtractFirstShadingCoords(
        string pdfText,
        out double x0,
        out double y0,
        out double x1,
        out double y1)
    {
        x0 = y0 = x1 = y1 = 0.0;
        int coordsIdx = pdfText.IndexOf("/Coords [", StringComparison.Ordinal);
        if (coordsIdx < 0)
            return false;

        int start = coordsIdx + "/Coords [".Length;
        int end = pdfText.IndexOf(']', start);
        if (end < 0)
            return false;

        string[] tokens = pdfText[start..end].Split(
            WhitespaceDelimiters,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length != 4)
            return false;

        return double.TryParse(tokens[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x0) &&
               double.TryParse(tokens[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y0) &&
               double.TryParse(tokens[2], NumberStyles.Float, CultureInfo.InvariantCulture, out x1) &&
               double.TryParse(tokens[3], NumberStyles.Float, CultureInfo.InvariantCulture, out y1);
    }

    private static string ExtractAllPdfText(byte[] pdfBytes) =>
        Encoding.Latin1.GetString(pdfBytes) + "\n" + ExtractDecodedFlateStreams(pdfBytes);

    private static string ExtractDecodedFlateStreams(byte[] pdfBytes)
    {
        ReadOnlySpan<byte> data = pdfBytes;
        ReadOnlySpan<byte> startMarker = "stream"u8;
        ReadOnlySpan<byte> endMarker = "endstream"u8;
        var sb = new StringBuilder();
        int pos = 0;

        while (pos < data.Length)
        {
            int idx = data[pos..].IndexOf(startMarker);
            if (idx < 0) break;
            int bodyStart = pos + idx + startMarker.Length;
            if (bodyStart < data.Length && data[bodyStart] == (byte)'\r') bodyStart++;
            if (bodyStart < data.Length && data[bodyStart] == (byte)'\n') bodyStart++;

            int endIdx = data[bodyStart..].IndexOf(endMarker);
            if (endIdx < 0) break;
            int bodyLen = endIdx;
            while (bodyLen > 0 && data[bodyStart + bodyLen - 1] is (byte)'\r' or (byte)'\n')
                bodyLen--;

            try
            {
                using var src = new MemoryStream(pdfBytes, bodyStart, bodyLen, writable: false);
                using var zlib = new ZLibStream(src, CompressionMode.Decompress);
                using var dst = new MemoryStream();
                zlib.CopyTo(dst);
                sb.Append(Encoding.Latin1.GetString(dst.ToArray())).Append('\n');
            }
            catch (InvalidDataException)
            {
                // Skip non-zlib streams such as XMP metadata or uncompressed streams
            }

            pos = bodyStart + endIdx + endMarker.Length;
        }

        return sb.ToString();
    }

    #endregion
}
