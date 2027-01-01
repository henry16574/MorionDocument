using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Graphics;
using Morion.Document.Media;
using Morion.Document.Pdf.Rendering;
using Morion.Graphics;
using Morion.Graphics.Vectors;

namespace Morion.Document.Graphics.Tests;

/// <summary>
/// 針對升級至 <c>Morion.Graphics 1.1.1</c> 與深度稽核修正之回歸測試套件：
/// 驗證緩衝寫入器溢位與釋放後防護、工作區租借雙重釋放防護、SVG 單位與繼承對齊、
/// 內聯 <c>&lt;tspan&gt;</c> 群組置中、PDF 光柵化 <c>NaN</c> 防護、超長 RGBA 切片與自訂編解碼容錯。
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class MorionGraphicsExtendedCodecAuditTests
{
    private static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "MorionGraphicsExtendedCodecAuditTests");

    /// <summary>每個測試執行前建立乾淨暫存目錄並還原預設圖形提供者與工作區池。</summary>
    [TestInitialize]
    public void Setup()
    {
        MorionDocumentGraphicsBootstrap.ResetToDefaults();
        PdfGraphics.ReleasePooledWorkspaces();
        if (Directory.Exists(TempRoot))
        {
            Directory.Delete(TempRoot, recursive: true);
        }

        Directory.CreateDirectory(TempRoot);
    }

    /// <summary>每個測試結束後還原預設圖形提供者、清空工作區池並移除暫存目錄。</summary>
    [TestCleanup]
    public void Cleanup()
    {
        MorionDocumentGraphicsBootstrap.ResetToDefaults();
        PdfGraphics.ReleasePooledWorkspaces();
        if (!Directory.Exists(TempRoot))
        {
            return;
        }

        try
        {
            Directory.Delete(TempRoot, recursive: true);
        }
        catch
        {
            // Ignore transient OS handle release delays during test cleanup.
        }
    }

    #region Morion.Graphics 1.1.1 版本與平行選項驗證

    /// <summary>驗證已載入之 Morion.Graphics 組件版本至少為 1.1.1 且新公開之 MaxDegreeOfParallelism 預設為正整數（正面測試）。</summary>
    [TestMethod]
    public void Given_MorionGraphics111Loaded_When_InspectingAssemblyVersionAndParallelism_Then_Reports111AndPositiveDefaultDop()
    {
        // Arrange
        Version? asmVersion = typeof(MorionExecutionOptions).Assembly.GetName().Version;

        // Act
        int defaultDop = MorionExecutionOptions.MaxDegreeOfParallelism;

        // Assert
        Assert.IsNotNull(asmVersion);
        Assert.IsTrue(asmVersion >= new Version(1, 1, 1), $"Expected Morion.Graphics >= 1.1.1, actual={asmVersion}.");
        Assert.IsTrue(defaultDop >= 1);
    }

    #endregion

    #region PooledByteBufferWriter 與 BoundedWorkspacePool 安全性驗證

    /// <summary>驗證 PooledByteBufferWriter 請求超出 Array.MaxLength 之容量時應明確拋出 InvalidOperationException 而非整數溢位傳入負值給 ArrayPool（反面溢位測試）。</summary>
    [TestMethod]
    public void Given_BufferWithWrittenBytes_When_GetSpanExceedsArrayMaxLength_Then_ThrowsInvalidOperationExceptionWithoutIntOverflow()
    {
        // Arrange
        using var writer = new PooledByteBufferWriter(4096);
        writer.GetSpan(1024);
        writer.Advance(1024);

        // Act
        Action act = () => writer.GetSpan(int.MaxValue);

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    /// <summary>驗證 PooledByteBufferWriter 呼叫 Dispose 後再呼叫 GetSpan 應立即拋出 ObjectDisposedException，避免洩漏新租借之 ArrayPool 陣列（反面釋放後使用測試）。</summary>
    [TestMethod]
    public void Given_DisposedPooledByteBufferWriter_When_CallingGetSpan_Then_ThrowsObjectDisposedException()
    {
        // Arrange
        var writer = new PooledByteBufferWriter(4096);
        writer.Dispose();

        // Act
        Action act = () => writer.GetSpan(64);

        // Assert
        Assert.ThrowsException<ObjectDisposedException>(act);
    }

    /// <summary>驗證 WorkspaceLease 遭到雙重 Dispose 時，BoundedWorkspacePool 僅保留單一執行個體且畫布總位元組不重複累計（反面雙重釋放測試）。</summary>
    [TestMethod]
    public void Given_RentedWorkspaceLease_When_DisposedTwice_Then_PoolRetainsSingleInstanceWithoutDoubleCounting()
    {
        // Arrange
        var pool = new BoundedWorkspacePool(maxCount: 4, maxSingleCanvasBytes: 1024 * 1024, maxTotalCanvasBytes: 4 * 1024 * 1024);
        WorkspaceLease lease = pool.Rent(16, 16);

        // Act
        lease.Dispose();
        lease.Dispose();

        // Assert
        Assert.AreEqual(1, pool.RetainedCount);
        Assert.AreEqual(16L * 16L * 4L, pool.RetainedCanvasBytes);
        pool.TrimAll();
    }

    /// <summary>驗證單槽位池中之 WorkspaceLease 雙重 Dispose 後，下次租借取得之工作區仍有效且未被過早釋放（反面防毀損測試）。</summary>
    [TestMethod]
    public void Given_SingleSlotPoolLease_When_DisposedTwiceAndRentedAgain_Then_PooledWorkspaceRemainsUsable()
    {
        // Arrange
        var pool = new BoundedWorkspacePool(maxCount: 1, maxSingleCanvasBytes: 1024 * 1024, maxTotalCanvasBytes: 1024 * 1024);
        WorkspaceLease firstLease = pool.Rent(16, 16);

        // Act
        firstLease.Dispose();
        firstLease.Dispose();
        using WorkspaceLease secondLease = pool.Rent(16, 16);
        int width = secondLease.Backend.Width;
        secondLease.Backend.Submit(secondLease.Buffer);

        // Assert
        Assert.AreEqual(16, width);
        Assert.AreEqual(0, pool.RetainedCount);
        pool.TrimAll();
    }

    /// <summary>驗證過期之第一代 WorkspaceLease 在工作區已被第二代租借持有後遭到重複 Dispose 時，不得干擾或提前歸還第二代租借（版本化 Handle ABA 防禦測試）。</summary>
    [TestMethod]
    public void Given_ReusedWorkspaceHeldBySecondLease_When_StaleFirstLeaseDisposedAgain_Then_DoesNotReturnActiveWorkspace()
    {
        // Arrange
        var pool = new BoundedWorkspacePool(maxCount: 2, maxSingleCanvasBytes: 1024 * 1024, maxTotalCanvasBytes: 2 * 1024 * 1024);
        WorkspaceLease firstLease = pool.Rent(16, 16);
        firstLease.Dispose();
        using WorkspaceLease secondLease = pool.Rent(16, 16);

        // Act
        firstLease.Dispose();

        // Assert
        Assert.AreEqual(0, pool.RetainedCount);
        Assert.AreEqual(0L, pool.RetainedCanvasBytes);
        Assert.AreEqual(16, secondLease.Backend.Width);
    }

    #endregion

    #region SVG 長度單位、繼承對齊與內聯 tspan 回歸驗證

    /// <summary>驗證 SVG &lt;tspan&gt; 使用 em 相對單位之 dy 偏移（例如 dy="2.5em"）時能依字級正確下移至下半畫布，而非退回 0 導致重疊（正面回歸測試）。</summary>
    [TestMethod]
    public void Given_SvgTspanWithEmDyUnit_When_TryRasterizeToPng_Then_OffsetsSecondLineIntoLowerHalf()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="160" height="100" viewBox="0 0 160 100">
              <text x="12" y="28" font-size="16">
                <tspan x="12" dy="0" fill="#DC2626">AAA</tspan>
                <tspan x="12" dy="2.5em" fill="#16A34A">BBB</tspan>
              </text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 160, heightPx: 100, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int lowerHalfGreen = CountMatchingPixels(decoded, 0, decoded.Width, decoded.Height / 2, decoded.Height, static (r, g, b, a) => a > 128 && g > 130 && r < 80);
        Assert.IsTrue(lowerHalfGreen > 10, $"Expected green pixels in lower half from dy='2.5em', actual={lowerHalfGreen}.");
    }

    /// <summary>驗證 SVG 父層 &lt;g text-anchor="end"&gt; 能被子 &lt;text&gt; 繼承並正確靠右對齊於畫布內，而非超出右邊界裁切（正面繼承測試）。</summary>
    [TestMethod]
    public void Given_SvgParentGroupWithTextAnchorEnd_When_TryRasterizeToPng_Then_InheritsAnchorAndRendersInsideCanvas()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="180" height="70" viewBox="0 0 180 70">
              <g text-anchor="end" font-size="22" fill="#DC2626">
                <text x="176" y="45">END</text>
              </g>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 180, heightPx: 70, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int redInCanvas = CountMatchingPixels(decoded, 80, 178, 0, decoded.Height, static (r, g, b, a) => a > 128 && r > 170 && g < 80);
        Assert.IsTrue(redInCanvas > 20, $"Expected inherited text-anchor='end' text to render inside [80..178], actual={redInCanvas}.");
    }

    /// <summary>驗證 &lt;text text-anchor="middle"&gt; 混合前置文字與同列內聯 &lt;tspan&gt; 時，兩段文字以整列總寬共同置中且左右分開不互相重疊（正面內聯置中測試）。</summary>
    [TestMethod]
    public void Given_CenteredTextWithInlineTspan_When_TryRasterizeToPng_Then_SeparatesLeadAndTailWithoutOverlap()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="240" height="70" viewBox="0 0 240 70">
              <text x="120" y="44" text-anchor="middle" font-size="20" fill="#1D4ED8">MMMM <tspan fill="#DC2626">WWWW</tspan></text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 240, heightPx: 70, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int maxBlueX = -1;
        int minRedX = int.MaxValue;
        for (int y = 0; y < decoded.Height; y++)
        {
            int rowBase = y * decoded.Width * 4;
            for (int x = 0; x < decoded.Width; x++)
            {
                int o = rowBase + (x * 4);
                byte r = decoded.RgbaPixels[o];
                byte b = decoded.RgbaPixels[o + 2];
                byte a = decoded.RgbaPixels[o + 3];
                if (a > 128 && b > 170 && r < 80 && x > maxBlueX) maxBlueX = x;
                if (a > 128 && r > 170 && b < 80 && x < minRedX) minRedX = x;
            }
        }

        Assert.IsTrue(maxBlueX > 0, "Expected visible blue lead text pixels.");
        Assert.IsTrue(minRedX < decoded.Width, "Expected visible red inline tspan pixels.");
        Assert.IsTrue(maxBlueX < minRedX, $"Expected lead blue text (maxX={maxBlueX}) strictly left of inline red tspan (minX={minRedX}) without overlap.");
    }

    /// <summary>驗證空白 &lt;tspan dy="36"&gt; 之垂直位移仍會保留至後續 &lt;tspan&gt;，且 font-size="18pt" 能正確換算為 24px（正面回歸測試）。</summary>
    [TestMethod]
    public void Given_SvgWithPtFontSizeAndEmptySpacerTspan_When_TryRasterizeToPng_Then_PreservesSpacerOffset()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="160" height="120" viewBox="0 0 160 120">
              <text x="12" y="26" font-size="18pt">
                <tspan x="12" dy="0" fill="#DC2626">TOP</tspan>
                <tspan x="12" dy="32"> </tspan>
                <tspan x="12" dy="32" fill="#16A34A">BOT</tspan>
              </text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 160, heightPx: 120, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int bottomGreen = CountMatchingPixels(decoded, 0, decoded.Width, 65, decoded.Height, static (r, g, b, a) => a > 128 && g > 130 && r < 80);
        Assert.IsTrue(bottomGreen > 15, $"Expected green text shifted below y=65 after spacer tspan, actual={bottomGreen}.");
    }

    /// <summary>驗證 SVG 含非有限數值屬性（font-size="Infinity"、x="NaN"）時不會污染畫布座標或擲出未捕捉例外（反面非有限值防禦測試）。</summary>
    [TestMethod]
    public void Given_SvgWithNonFiniteTextAttributes_When_TryRasterizeToPng_Then_SafelyFallsBackAndProducesValidPng()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="80" height="60" viewBox="0 0 80 60">
              <rect x="0" y="0" width="80" height="60" fill="#1D4ED8" />
              <text x="NaN" y="Infinity" font-size="Infinity" fill="#FFFFFF">Safe</text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 80, heightPx: 60, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(pngBytes.Length > 20);
    }

    /// <summary>驗證父層 &lt;text style="font-size:24px;fill:#FF0000"&gt; 內之子 &lt;tspan font-size="10" fill="#0000FF" dy="1em"&gt; 能以子屬性覆寫繼承內聯樣式，實際以 10px 藍色算繪且無紅色滲漏（正面覆寫回歸測試）。</summary>
    [TestMethod]
    public void Given_SvgParentTextInlineStyleOverriddenByTspanAttributes_When_TryRasterizeToPng_Then_AppliesChildFillAndFontSize()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="200" height="80" viewBox="0 0 200 80">
              <text x="10" y="30" style="font-size:24px;fill:#FF0000">
                <tspan font-size="10" fill="#0000FF" dy="1em">SmallBlue</tspan>
              </text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 200, heightPx: 80, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int blueCount = 0;
        int redCount = 0;
        int minBlueY = int.MaxValue;
        int maxBlueY = -1;
        for (int y = 0; y < decoded.Height; y++)
        {
            int rowBase = y * decoded.Width * 4;
            for (int x = 0; x < decoded.Width; x++)
            {
                int o = rowBase + (x * 4);
                byte r = decoded.RgbaPixels[o];
                byte b = decoded.RgbaPixels[o + 2];
                byte a = decoded.RgbaPixels[o + 3];
                if (a > 128 && b > 170 && r < 80)
                {
                    blueCount++;
                    if (y < minBlueY) minBlueY = y;
                    if (y > maxBlueY) maxBlueY = y;
                }
                else if (a > 128 && r > 170 && b < 80)
                {
                    redCount++;
                }
            }
        }

        int blueHeight = maxBlueY >= minBlueY ? (maxBlueY - minBlueY + 1) : 0;
        Assert.IsTrue(blueCount > 15, $"Expected child tspan blue pixels > 15, actual={blueCount}.");
        Assert.AreEqual(0, redCount, $"Expected parent inline style fill=#FF0000 not to override child fill=#0000FF, redCount={redCount}.");
        Assert.IsTrue(blueHeight > 0 && blueHeight <= 14, $"Expected 10px font glyph height <= 14px (not parent 24px), actual={blueHeight} (y={minBlueY}..{maxBlueY}).");
    }

    /// <summary>驗證 NormalizeSvgTextNodes 展開具屬性覆寫之 &lt;tspan&gt; 後，會移除父層殘留之同名 InlineStyles 鍵並使 dy="1em" 與字級同步解析為 10px（正面 DOM 正規化測試）。</summary>
    [TestMethod]
    public void Given_SvgParentTextInlineStyleOverriddenByTspanAttributes_When_NormalizeSvgTextNodes_Then_ClearsShadowedParentInlineStylesAndSyncsDy()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="200" height="80" viewBox="0 0 200 80">
              <text x="10" y="30" style="font-size:24px;fill:#FF0000;text-anchor:end">
                <tspan font-size="10" fill="#0000FF" text-anchor="start" dy="1em">SmallBlue</tspan>
              </text>
            </svg>
            """;
        SvgDocument doc = SvgDocument.Parse(svg);

        // Act
        MorionSvgRasterizerProvider.NormalizeSvgTextNodes(doc.Root, inheritedFontSize: 16f, inheritedFontFamily: "Segoe UI", inheritedWeight: 400);

        // Assert
        Assert.AreEqual(1, doc.Root.Children.Count);
        SvgElementNode expanded = doc.Root.Children[0];
        Assert.AreEqual("10", expanded.Attributes["font-size"]);
        Assert.AreEqual("#0000FF", expanded.Attributes["fill"]);
        Assert.AreEqual("start", expanded.Attributes["text-anchor"]);
        Assert.AreEqual("40", expanded.Attributes["y"]);
        Assert.IsFalse(expanded.InlineStyles.ContainsKey("font-size"));
        Assert.IsFalse(expanded.InlineStyles.ContainsKey("fill"));
        Assert.IsFalse(expanded.InlineStyles.ContainsKey("text-anchor"));
    }

    /// <summary>驗證展開 &lt;tspan&gt; 時，同元素內聯樣式優先權（style 勝過同元素屬性）以及空白子屬性不覆蓋父層有效內聯樣式之防禦仍維持正確（反面優先權保護測試）。</summary>
    [TestMethod]
    public void Given_SvgTspanWithOwnInlineStyleAndBlankAttribute_When_TryRasterizeToPng_Then_PreservesSameElementInlineStylePrecedence()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="220" height="90" viewBox="0 0 220 90">
              <text x="10" y="32" fill="#FF0000" style="fill:#16A34A;font-size:20px">
                <tspan fill="   ">InheritedGreen</tspan>
                <tspan x="10" dy="26" fill="#FF0000" style="fill:#16A34A">OwnStyleWins</tspan>
              </text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 220, heightPx: 90, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int greenCount = CountMatchingPixels(decoded, 0, decoded.Width, 0, decoded.Height, static (r, g, b, a) => a > 128 && g > 130 && r < 80);
        int redCount = CountMatchingPixels(decoded, 0, decoded.Width, 0, decoded.Height, static (r, g, b, a) => a > 128 && r > 170 && g < 80);
        Assert.IsTrue(greenCount > 30, $"Expected green pixels from inherited and own inline styles > 30, actual={greenCount}.");
        Assert.AreEqual(0, redCount, $"Expected red presentation attributes not to win over same-element inline styles, redCount={redCount}.");
    }

    /// <summary>驗證巢狀 &lt;tspan&gt;（外層含文字且內含子 &lt;tspan fill="#DC2626"&gt;）展開時不得遺失內層文字，且左右順序接續不重疊（正面巢狀 tspan 測試）。</summary>
    [TestMethod]
    public void Given_NestedTspanInsideTspan_When_TryRasterizeToPng_Then_RendersOuterAndInnerTextWithInheritedStyles()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="200" height="60" viewBox="0 0 200 60">
              <text x="10" y="36" font-size="20" fill="#000000">
                <tspan>Outer <tspan fill="#DC2626">Inner</tspan></tspan>
              </text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 200, heightPx: 60, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int darkCount = 0;
        int redCount = 0;
        int maxDarkX = -1;
        int minRedX = int.MaxValue;
        for (int y = 0; y < decoded.Height; y++)
        {
            int rowBase = y * decoded.Width * 4;
            for (int x = 0; x < decoded.Width; x++)
            {
                int o = rowBase + (x * 4);
                byte r = decoded.RgbaPixels[o];
                byte g = decoded.RgbaPixels[o + 1];
                byte b = decoded.RgbaPixels[o + 2];
                byte a = decoded.RgbaPixels[o + 3];
                if (a > 128 && r < 40 && g < 40 && b < 40)
                {
                    darkCount++;
                    if (x > maxDarkX) maxDarkX = x;
                }
                else if (a > 128 && r > 170 && g < 80 && b < 80)
                {
                    redCount++;
                    if (x < minRedX) minRedX = x;
                }
            }
        }

        Assert.IsTrue(darkCount > 15, $"Expected outer dark tspan pixels > 15, actual={darkCount}.");
        Assert.IsTrue(redCount > 15, $"Expected nested red tspan pixels > 15, actual={redCount}.");
        Assert.IsTrue(maxDarkX < minRedX, $"Expected outer dark text (maxX={maxDarkX}) strictly left of nested red tspan (minX={minRedX}).");
    }

    /// <summary>驗證外層 &lt;tspan&gt; 僅包裹內層 &lt;tspan&gt; 而無直接文字時，展開後不得整段刪除文字節點，應正常算繪內層文字（反面空外層巢狀測試）。</summary>
    [TestMethod]
    public void Given_WrapperTspanWithOnlyNestedTspanChild_When_TryRasterizeToPng_Then_RendersNestedTspanText()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="200" height="60" viewBox="0 0 200 60">
              <text x="10" y="36" font-size="20" fill="#DC2626">
                <tspan font-weight="bold"><tspan>Nested</tspan></tspan>
              </text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 200, heightPx: 60, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int redCount = CountMatchingPixels(decoded, 0, decoded.Width, 0, decoded.Height, static (r, g, b, a) => a > 128 && r > 170 && g < 80);
        Assert.IsTrue(redCount > 20, $"Expected nested tspan inside empty wrapper tspan to render red pixels > 20, actual={redCount}.");
    }

    /// <summary>驗證 &lt;text id="title"&gt; 透過 &lt;style&gt; #title 規則設定顏色與字級時，展開子 &lt;tspan&gt; 後仍保留 #title 繼承樣式（正面 ID 選擇器繼承測試）。</summary>
    [TestMethod]
    public void Given_SvgTextWithIdCssRuleAndTspan_When_TryRasterizeToPng_Then_AppliesIdRuleToExpandedTspan()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="200" height="60" viewBox="0 0 200 60">
              <style>#title { fill: #DC2626; font-size: 24px; }</style>
              <text id="title" x="10" y="36"><tspan>Hello</tspan></text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 200, heightPx: 60, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int redCount = CountMatchingPixels(decoded, 0, decoded.Width, 0, decoded.Height, static (r, g, b, a) => a > 128 && r > 170 && g < 80);
        int blackCount = CountMatchingPixels(decoded, 0, decoded.Width, 0, decoded.Height, static (r, g, b, a) => a > 128 && r < 40 && g < 40 && b < 40);
        Assert.IsTrue(redCount > 20, $"Expected #title CSS fill=#DC2626 to apply to expanded tspan, actual={redCount}.");
        Assert.AreEqual(0, blackCount, $"Expected expanded tspan not to fall back to black, actual={blackCount}.");
    }

    /// <summary>驗證父層 &lt;text class="blue"&gt; 套用 .blue 與 text 標籤 CSS 規則時，子 &lt;tspan fill="#DC2626" font-size="10"&gt; 屬性仍可正確覆寫父層 CSS 樣式（正面子屬性覆寫 CSS 測試）。</summary>
    [TestMethod]
    public void Given_SvgTextWithClassAndTagCssOverriddenByTspanAttributes_When_TryRasterizeToPng_Then_ChildAttributesWinOverParentCss()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="200" height="70" viewBox="0 0 200 70">
              <style>.blue { fill: #1D4ED8; font-size: 24px; } text { fill: #1D4ED8; }</style>
              <text class="blue" x="10" y="36"><tspan fill="#DC2626" font-size="10">SmallRed</tspan></text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 200, heightPx: 70, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int redCount = 0;
        int blueCount = 0;
        int minRedY = int.MaxValue;
        int maxRedY = -1;
        for (int y = 0; y < decoded.Height; y++)
        {
            int rowBase = y * decoded.Width * 4;
            for (int x = 0; x < decoded.Width; x++)
            {
                int o = rowBase + (x * 4);
                byte r = decoded.RgbaPixels[o];
                byte b = decoded.RgbaPixels[o + 2];
                byte a = decoded.RgbaPixels[o + 3];
                if (a > 128 && r > 170 && b < 80)
                {
                    redCount++;
                    if (y < minRedY) minRedY = y;
                    if (y > maxRedY) maxRedY = y;
                }
                else if (a > 128 && b > 170 && r < 80)
                {
                    blueCount++;
                }
            }
        }

        int redHeight = maxRedY >= minRedY ? (maxRedY - minRedY + 1) : 0;
        Assert.IsTrue(redCount > 15, $"Expected child tspan red pixels > 15, actual={redCount}.");
        Assert.AreEqual(0, blueCount, $"Expected parent .blue/text CSS not to override child fill=#DC2626, blueCount={blueCount}.");
        Assert.IsTrue(redHeight > 0 && redHeight <= 14, $"Expected child font-size=10 glyph height <= 14px, actual={redHeight}.");
    }

    /// <summary>驗證 &lt;style&gt; 內設定 text-anchor:end 與 font-size:22px 時，單一 &lt;text class="end-lbl"&gt; 能正確靠右對齊於畫布內而非超出右邊界（正面 CSS 對齊測試）。</summary>
    [TestMethod]
    public void Given_SvgTextStyledViaCssWithEndAnchor_When_TryRasterizeToPng_Then_AppliesCssTextAnchorInsideCanvas()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="180" height="70" viewBox="0 0 180 70">
              <style>.end-lbl { font-size: 22px; text-anchor: end; font-family: monospace; fill: #DC2626; }</style>
              <text class="end-lbl" x="176" y="45">END</text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 180, heightPx: 70, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int redInCanvas = CountMatchingPixels(decoded, 80, 178, 0, decoded.Height, static (r, g, b, a) => a > 128 && r > 170 && g < 80);
        Assert.IsTrue(redInCanvas > 20, $"Expected CSS text-anchor:end text to render inside [80..178], actual={redInCanvas}.");
    }

    /// <summary>驗證 NormalizeSvgTextNodes 接收 svgDoc.CssRules 後，能將 CSS 類別中之 generic font-family（monospace）正規化為 Consolas 並正確以 CSS 字級換算 dy="1.5em"（正面 CSS DOM 正規化測試）。</summary>
    [TestMethod]
    public void Given_SvgCssRulesWithGenericFontFamilyAndRelativeDy_When_NormalizeSvgTextNodes_Then_NormalizesFontFamilyAndResolvesEmUsingCssFontSize()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="200" height="90" viewBox="0 0 200 90">
              <style>.mono-big { font-size: 20px; font-family: monospace; }</style>
              <text class="mono-big" x="10" y="20"><tspan dy="1.5em">Code</tspan></text>
            </svg>
            """;
        SvgDocument doc = SvgDocument.Parse(svg);

        // Act
        MorionSvgRasterizerProvider.NormalizeSvgTextNodes(
            doc.Root, inheritedFontSize: 16f, inheritedFontFamily: "Segoe UI", inheritedWeight: 400, cssRules: doc.CssRules);

        // Assert
        SvgElementNode? expanded = null;
        int textCount = 0;
        for (int i = 0; i < doc.Root.Children.Count; i++)
        {
            if (doc.Root.Children[i].Tag.Equals("text", StringComparison.OrdinalIgnoreCase))
            {
                textCount++;
                expanded = doc.Root.Children[i];
            }
        }

        Assert.AreEqual(1, textCount);
        Assert.IsNotNull(expanded);
        Assert.AreEqual("20", expanded.Attributes["font-size"]);
        Assert.AreEqual("Consolas", expanded.Attributes["font-family"]);
        Assert.AreEqual("50", expanded.Attributes["y"]);
    }

    #endregion

    #region MorionPdfRasterizer 非有限值防護、列舉驗證與格式邊界

    /// <summary>驗證 PDF 場景含 NaN／Infinity 座標、透明度或非正字級時，MorionPdfRasterizer 能安全忽略異常圖元並保持純白背景不崩潰（反面 NaN 防禦測試）。</summary>
    [TestMethod]
    public void Given_PdfSceneWithNaNAndZeroFontSizePrimitives_When_RenderSceneToRgba_Then_SkipsInvalidPrimitivesSafely()
    {
        // Arrange
        var scene = new PdfPageRenderScene(
            PageNumber: 1,
            WidthPt: 64,
            HeightPt: 64,
            BackgroundColorHex: "#FFFFFF",
            BackgroundGradientEndHex: null,
            BackgroundGradientAngle: double.NaN,
            BackgroundImage: null,
            TextRuns:
            [
                new PdfRenderTextRun("NaNFont", 10, 10, 50, 24, 20, double.NaN, false, false, false, "#000000", "Segoe UI", 1.0, 0.0, 1),
                new PdfRenderTextRun("ZeroRot", 10, 20, 50, 34, 30, 0.0, false, false, false, "#000000", "Segoe UI", 1.0, 45.0, 2),
                new PdfRenderTextRun("NaNOpacity", 10, 30, 50, 44, 40, 12.0, false, false, false, "#000000", "Segoe UI", double.NaN, 0.0, 3)
            ],
            Rectangles:
            [
                new PdfRenderRect(double.NaN, 10, 20, 20, "#DC2626", null, 0, 0, 1.0, 4),
                new PdfRenderRect(10, 10, -5, 20, "#DC2626", null, 0, 0, 1.0, 5)
            ],
            Rules:
            [
                new PdfRenderRule(0, double.PositiveInfinity, 50, 50, "#000000", 2.0, true, 6)
            ],
            Images:
            [
                new PdfRenderImage(CreateSolidPng(4, 4, 255, 0, 0, 255), "image/png", 4, 4, 5, 5, 20, 20, double.NaN, 7)
            ],
            Paths: []);
        var options = new PdfRasterizationOptions { Dpi = 72.0, Format = PdfRasterImageFormat.RawRgba32 };

        // Act
        (byte[] rgba, PdfPixelRect bounds) = MorionPdfRasterizer.Default.RenderSceneToRgba(scene, options);

        // Assert
        Assert.AreEqual(64, bounds.Width);
        Assert.AreEqual(64, bounds.Height);
        bool anyNonWhite = false;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i] != 255 || rgba[i + 1] != 255 || rgba[i + 2] != 255)
            {
                anyNonWhite = true;
                break;
            }
        }

        Assert.IsFalse(anyNonWhite, "Invalid NaN/negative/zero-font-size primitives must not paint artifacts onto white background.");
    }

    /// <summary>驗證 MorionPdfRasterizer.RasterizePageAsync 收到未定義之 PdfRasterImageFormat 列舉值時應拋出 ArgumentOutOfRangeException（Switch Default 反面測試）。</summary>
    [TestMethod]
    public async Task Given_UndefinedPdfRasterImageFormat_When_RasterizePageAsync_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var scene = new PdfPageRenderScene(1, 50, 50, "#FFFFFF", null, 0, null, [], [], [], [], []);
        var input = new PdfPageRenderInput(1, 1, scene, ReadOnlyMemory<byte>.Empty);
        var options = new PdfRasterizationOptions { Dpi = 72.0, Format = (PdfRasterImageFormat)999 };

        // Act
        Func<Task> act = async () => await MorionPdfRasterizer.Default.RasterizePageAsync(input, options);

        // Assert
        await Assert.ThrowsExceptionAsync<ArgumentOutOfRangeException>(act);
    }

    #endregion

    #region 超長 RGBA 切片、自訂編解碼空緩衝防禦與提前取消驗證

    /// <summary>驗證傳入大於 Width*Height*4 之池化超長 RGBA 陣列給 CodecProvider.EncodePng 與 EncodeJpeg 時仍能正確切片編碼並往返解碼（正面邊界測試）。</summary>
    [TestMethod]
    public void Given_OversizedPooledRgbaBuffer_When_EncodingPngAndJpeg_Then_SlicesExactPixelsAndRoundTrips()
    {
        // Arrange
        byte[] oversized = new byte[4096];
        for (int i = 0; i < 8 * 8; i++)
        {
            oversized[i * 4] = 20;
            oversized[(i * 4) + 1] = 180;
            oversized[(i * 4) + 2] = 90;
            oversized[(i * 4) + 3] = 255;
        }

        var img = new DocumentRgbaImage(8, 8, oversized, HasNonOpaqueAlpha: false);
        MorionGraphicsImageCodecProvider sut = MorionGraphicsImageCodecProvider.Default;

        // Act
        byte[] png = sut.EncodePng(img);
        byte[] jpeg = sut.EncodeJpeg(img, quality: 92);

        // Assert
        Assert.IsTrue(sut.TryDecode(png, out DocumentRgbaImage? decodedPng));
        Assert.IsTrue(sut.TryDecode(jpeg, out DocumentRgbaImage? decodedJpeg));
        Assert.AreEqual(8, decodedPng!.Width);
        Assert.AreEqual(8, decodedPng.Height);
        Assert.AreEqual(8, decodedJpeg!.Width);
        Assert.AreEqual(8, decodedJpeg.Height);
    }

    /// <summary>驗證自訂 IDocumentImageCodecProvider 回傳 RgbaPixels 為 null 時，PdfAtomicPngWriter.TryDecodeRgbaFromPngFile 仍能安全回退至內建解碼器而不拋出 NullReferenceException（反面容錯測試）。</summary>
    [TestMethod]
    public void Given_BrokenCustomCodecReturningNullPixels_When_TryDecodeRgbaFromPngFile_Then_FallsBackWithoutThrowingNre()
    {
        // Arrange
        string pngPath = Path.Combine(TempRoot, "valid.png");
        File.WriteAllBytes(pngPath, CreateSolidPng(6, 6, 40, 80, 200, 255));
        MorionDocumentGraphicsBootstrap.Register(imageCodec: new NullPixelsCodecProvider());

        // Act
        bool ok = PdfAtomicPngWriter.TryDecodeRgbaFromPngFile(pngPath, out byte[] rgba, out int width, out int height);

        // Assert
        Assert.IsTrue(ok);
        Assert.AreEqual(6, width);
        Assert.AreEqual(6, height);
        Assert.AreEqual(6 * 6 * 4, rgba.Length);
    }

    /// <summary>驗證 PdfGraphics.SaveImagesAsync 在已取消的 CancellationToken 下立即拋出 OperationCanceledException，而不執行無效 PDF 解析（反面取消測試）。</summary>
    [TestMethod]
    public async Task Given_CanceledToken_When_SaveImagesAsyncInvoked_Then_ThrowsOperationCanceledExceptionImmediately()
    {
        // Arrange
        byte[] notEvenAPdf = [0x01, 0x02, 0x03];
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = async () => await PdfGraphics.SaveImagesAsync(notEvenAPdf, TempRoot, fileNamePrefix: "doc", ct: cts.Token);

        // Assert
        await Assert.ThrowsExceptionAsync<OperationCanceledException>(act);
    }

    /// <summary>驗證自訂 IPdfPageRasterizer 回傳 null ImageBytes 時，PdfGraphics.ComparePagesAsync 應拋出明確 InvalidOperationException 而非 NullReferenceException（反面容錯測試）。</summary>
    [TestMethod]
    public async Task Given_CustomRasterizerReturningNullImageBytes_When_ComparePagesAsync_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("NullBytesCheck")
            .ToBytes();
        MorionDocumentGraphicsBootstrap.Register(pageRasterizer: new NullBytesPdfRasterizer());

        // Act
        Func<Task> act = async () => await PdfGraphics.ComparePagesAsync(pdf, pdf, page: 1, dpi: 72.0);

        // Assert
        await Assert.ThrowsExceptionAsync<InvalidOperationException>(act);
    }

    /// <summary>驗證 PdfPixelDiffEngine.ComputeDiff 於多種寬度尾端（1、3、4、5、7、8、9、17 像素）皆與純量基準完全等價（SIMD 尾端與跨 ISA 等價測試）。</summary>
    [TestMethod]
    [DataRow(1)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(5)]
    [DataRow(7)]
    [DataRow(8)]
    [DataRow(9)]
    [DataRow(17)]
    public void Given_VariousPixelCountsAcrossSimdBoundaries_When_ComputeDiff_Then_MatchesExactScalarCount(int pixelCount)
    {
        // Arrange
        byte[] left = new byte[pixelCount * 4];
        byte[] right = new byte[pixelCount * 4];
        long expectedChanged = 0;
        for (int p = 0; p < pixelCount; p++)
        {
            int o = p * 4;
            left[o] = 100;
            left[o + 1] = 100;
            left[o + 2] = 100;
            left[o + 3] = 255;
            right[o] = (p & 1) == 0 ? (byte)106 : (byte)104;
            right[o + 1] = 100;
            right[o + 2] = 100;
            right[o + 3] = 255;
            if ((p & 1) == 0)
            {
                expectedChanged++;
            }
        }

        // Act
        PdfImagePixelDiffResult diff = PdfPixelDiffEngine.ComputeDiff(
            left, pixelCount, 1,
            right, pixelCount, 1,
            pixelDeltaThreshold: 4,
            maxHeatmapEdgePx: 64);

        // Assert
        Assert.IsTrue(diff.DimensionsMatch);
        Assert.AreEqual(expectedChanged, diff.ChangedPixels);
    }

    #endregion

    private static int CountMatchingPixels(
        DocumentRgbaImage image,
        int xStart,
        int xEnd,
        int yStart,
        int yEnd,
        Func<byte, byte, byte, byte, bool> predicate)
    {
        int count = 0;
        byte[] pixels = image.RgbaPixels;
        for (int y = yStart; y < yEnd; y++)
        {
            int rowBase = y * image.Width * 4;
            for (int x = xStart; x < xEnd; x++)
            {
                int o = rowBase + (x * 4);
                if (predicate(pixels[o], pixels[o + 1], pixels[o + 2], pixels[o + 3]))
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static byte[] CreateSolidPng(int width, int height, byte r, byte g, byte b, byte a)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            int o = i * 4;
            pixels[o] = r;
            pixels[o + 1] = g;
            pixels[o + 2] = b;
            pixels[o + 3] = a;
        }

        return MorionGraphicsImageCodecProvider.Default.EncodePng(new DocumentRgbaImage(width, height, pixels, a < 255));
    }

    private sealed class NullPixelsCodecProvider : IDocumentImageCodecProvider
    {
        public bool TryDecode(ReadOnlySpan<byte> encodedBytes, [NotNullWhen(true)] out DocumentRgbaImage? image)
        {
            image = new DocumentRgbaImage(6, 6, null!, false);
            return true;
        }

        public DocumentRgbaImage Resize(DocumentRgbaImage source, int targetWidth, int targetHeight) => source;
        public byte[] EncodePng(DocumentRgbaImage image) => [];
        public byte[] EncodeJpeg(DocumentRgbaImage image, int quality) => [];
    }

    private sealed class NullBytesPdfRasterizer : IPdfPageRasterizer
    {
        public Task<PdfRasterizedPage> RasterizePageAsync(PdfPageRenderInput input, PdfRasterizationOptions options, CancellationToken ct = default) =>
            Task.FromResult(new PdfRasterizedPage(input.PageNumber, 8, 8, options.Dpi, PdfRasterImageFormat.RawRgba32, null!));
    }
}
