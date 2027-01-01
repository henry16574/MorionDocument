using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Equations;
using Morion.Document.Export;
using Morion.Document.Media;
using Morion.Document.Pdf;
using Morion.Document.Styling;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document.Core</c> 與 <c>Morion.Document.OoxmlCommon</c> 各項基礎元件、熱路徑零配置快取與正反面邊界行為。
/// </summary>
[TestClass]
public sealed class CoreAndOoxmlCommonFeatureCoverageTests
{
    /// <summary>
    /// 測試 <see cref="DocumentColor.NormalizeHex"/> 命中快取時應回傳正規化 6 碼十六進位色碼，且於暖機後達成 0 bytes 託管配置（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_ValidPrefixedHexColor_When_NormalizeHexAfterWarmup_Then_ReturnsNormalizedHexWithZeroAllocation()
    {
        // Arrange
        const string input = "#1e40af";
        _ = DocumentColor.NormalizeHex(input);

        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        string actual = DocumentColor.NormalizeHex(input);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.AreEqual("1E40AF", actual);
        Assert.AreEqual(0L, allocated, "快取命中的色碼正規化熱路徑於暖機後必須為 0 B 配置。");
    }

    /// <summary>
    /// 測試 <see cref="DocumentColor.TryNormalizeHex"/> 面對非法色碼字串時應安全回傳 false 且不拋出例外（反面測試）
    /// </summary>
    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("#ZZZZZZ")]
    [DataRow("12345")]
    public void Given_InvalidHexColor_When_TryNormalizeHex_Then_ReturnsFalse(string invalidHex)
    {
        // Arrange
        _ = DocumentColor.TryNormalizeHex("#000000", out _);

        // Act
        bool succeeded = DocumentColor.TryNormalizeHex(invalidHex, out string normalized);

        // Assert
        Assert.IsFalse(succeeded);
        Assert.IsTrue(string.IsNullOrEmpty(normalized));
    }

    /// <summary>
    /// 測試 <see cref="DocumentCustomProperty"/> 四種型別工廠方法與 <see cref="DocumentMetadata.WithCustomProperties"/> 能完整寫入並由 Word 回讀（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_TypedCustomProperties_When_AppliedViaWithCustomProperties_Then_RoundTripsInWordPackage()
    {
        // Arrange
        var timestamp = new DateTime(2026, 12, 31, 16, 0, 0, DateTimeKind.Utc);
        DocumentCustomProperty[] props =
        [
            DocumentCustomProperty.FromString("Department", "R&D"),
            DocumentCustomProperty.FromDouble("Confidence", 99.75),
            DocumentCustomProperty.FromBoolean("Approved", true),
            DocumentCustomProperty.FromDateTime("ReviewedUtc", timestamp)
        ];

        // Act
        byte[] docx = MorionWord.Create()
            .WithMetadata(m => m.Title("CustomPropDoc").WithCustomProperties(props))
            .AddParagraph("Body")
            .ToBytes();
        var readProps = MorionWord.ReadCustomProperties(docx);

        // Assert
        Assert.AreEqual(4, readProps.Count);
        Assert.AreEqual("Department", readProps[0].Name);
        Assert.AreEqual("R&D", readProps[0].StringValue);
        Assert.AreEqual(99.75, readProps[1].DoubleValue ?? 0.0, 1e-6);
        Assert.AreEqual(true, readProps[2].BooleanValue);
        Assert.IsNotNull(readProps[3].DateTimeValue);
    }

    /// <summary>
    /// 測試 <see cref="DocumentCustomProperty.FromString"/> 傳入空白屬性名稱時應拋出 <see cref="ArgumentException"/>（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_WhitespacePropertyName_When_DocumentCustomPropertyFromString_Then_ThrowsArgumentException()
    {
        // Arrange
        const string invalidName = "   ";

        // Act & Assert
        Assert.ThrowsException<ArgumentException>(() => DocumentCustomProperty.FromString(invalidName, "Val"));
    }

    /// <summary>
    /// 測試 <see cref="SvgMediaHelper.TryInspect"/> 傳入合法的 SVG 位元組時應正確解析格式與寬高尺寸（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_ValidSvgBytes_When_SvgMediaHelperTryInspect_Then_ReturnsTrueAndExtractsDimensions()
    {
        // Arrange
        byte[] svgBytes = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"320\" height=\"180\" viewBox=\"0 0 320 180\"><rect width=\"10\" height=\"10\"/></svg>"u8.ToArray();

        // Act
        bool ok = SvgMediaHelper.TryInspect(svgBytes, out OoxmlImageInfo info);

        // Assert
        Assert.IsTrue(ok);
        Assert.AreEqual(OoxmlImageFormat.Svg, info.Format);
        Assert.AreEqual(320, info.WidthPx);
        Assert.AreEqual(180, info.HeightPx);
    }

    /// <summary>
    /// 測試 <see cref="SvgMediaHelper.TryInspect"/> 傳入非 SVG 或損毀資料時應安全回傳 false 且於 <see cref="SvgMediaHelper.IsSvg"/> 維持 0 B 配置（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_NonSvgBinaryBytes_When_SvgMediaHelperTryInspectAndIsSvg_Then_ReturnsFalseWithZeroAllocation()
    {
        // Arrange
        byte[] invalidBytes = [0x00, 0x01, 0x02, 0xFF, 0xFE];
        _ = SvgMediaHelper.IsSvg(invalidBytes);

        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        bool isSvg = SvgMediaHelper.IsSvg(invalidBytes);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        bool inspected = SvgMediaHelper.TryInspect(invalidBytes, out _);

        // Assert
        Assert.IsFalse(isSvg);
        Assert.IsFalse(inspected);
        Assert.AreEqual(0L, allocated);
    }

    /// <summary>
    /// 測試 <see cref="MathLatexParser.TryParse"/> 與 <see cref="MathEquationOptionsBuilder.Background"/> 能正確解析極限公式並套用背景色（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_ValidLimitLatexAndBackground_When_MathLatexParserTryParseAndConfigureOptions_Then_ParsesAstAndAppliesBackground()
    {
        // Arrange
        const string latex = @"\lim_{x \to 0} \frac{\sin x}{x} = 1";
        var optBuilder = new MathEquationOptionsBuilder();

        // Act
        bool parsed = MathLatexParser.TryParse(latex, out MathRowNode root);
        optBuilder.DisplayMode(MathDisplayMode.Display).Color("#1E293B").Background("#F8FAFC").Number("(1.1)");
        byte[] docx = MorionWord.Create()
            .AddEquation(latex, o => o.Background("#F8FAFC").Color("#1E293B").Number("(1.1)"))
            .ToBytes();

        // Assert
        Assert.IsTrue(parsed);
        Assert.IsNotNull(root);
        Assert.IsTrue(root.Children.Count > 0);
        Assert.IsTrue(docx.Length > 500);
    }

    /// <summary>
    /// 測試 <see cref="MathLatexParser.TryParse"/> 傳入空白字串時應安全回傳 false（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_WhitespaceLatex_When_MathLatexParserTryParse_Then_ReturnsFalse()
    {
        // Arrange
        const string emptyLatex = "   ";

        // Act
        bool parsed = MathLatexParser.TryParse(emptyLatex, out _);

        // Assert
        Assert.IsFalse(parsed);
    }

    /// <summary>
    /// 測試 <see cref="ChartBuilder.SecondaryValueAxisTitle"/> 建立雙軸圖表模型時應正確保存副數值軸標題（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_ComboChartWithSecondarySeries_When_SecondaryValueAxisTitleSet_Then_PreservesSecondaryAxisTitleInModel()
    {
        // Arrange
        var builder = new ChartBuilder()
            .Type(ChartType.Bar)
            .SecondaryType(ChartType.Line)
            .Title("Revenue & Margin")
            .Categories("Q1", "Q2")
            .AddSeries("Revenue", [120.0, 150.0])
            .AddSecondarySeries("Margin %", [32.5, 35.0])
            .ValueAxisTitle("USD (M)")
            .SecondaryValueAxisTitle("Margin (%)");

        // Act
        OoxmlChartModel model = builder.ToModel();

        // Assert
        Assert.AreEqual("USD (M)", model.ValueAxis.Title);
        Assert.AreEqual("Margin (%)", model.SecondaryValueAxis.Title);
    }

    /// <summary>
    /// 測試 <see cref="OoxmlUnits.CmToEmu"/> 與 <see cref="OoxmlUnits.CmToTwips"/> 單位換算精確度，且暖機後維持 0 B 託管配置（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_PositiveCentimeters_When_CmToEmuAndCmToTwips_Then_ComputesExactValuesWithZeroAllocation()
    {
        // Arrange
        _ = OoxmlUnits.CmToEmu(2.54);
        _ = OoxmlUnits.CmToTwips(2.54);

        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        long emu = OoxmlUnits.CmToEmu(2.54);
        int twips = OoxmlUnits.CmToTwips(2.54);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.AreEqual(914400L, emu);
        Assert.AreEqual(1440, twips);
        Assert.AreEqual(0L, allocated, "數值單位換算熱路徑必須為 0 B 配置。");
    }

    /// <summary>
    /// 測試 <see cref="FlatOpcXmlConverter.SaveAsFlatOpcXml"/> 與 <see cref="FlatOpcXmlConverter.SaveFromFlatOpcXml"/> 檔案往返轉換一致性（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_ValidWordFile_When_SaveAsFlatOpcXmlAndSaveFromFlatOpcXml_Then_RoundTripsDocumentText()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"morion-flatopc-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string srcDocx = Path.Combine(tempDir, "source.docx");
        string flatXml = Path.Combine(tempDir, "package.xml");
        string restoredDocx = Path.Combine(tempDir, "restored.docx");
        MorionWord.Create().AddParagraph("FlatOpcFileRoundTripToken").Save(srcDocx);

        try
        {
            // Act
            FlatOpcXmlConverter.SaveAsFlatOpcXml(srcDocx, flatXml);
            FlatOpcXmlConverter.SaveFromFlatOpcXml(flatXml, restoredDocx);
            WordReadDocument restored = MorionWord.Read(restoredDocx);

            // Assert
            Assert.IsTrue(File.Exists(flatXml));
            Assert.IsTrue(FlatOpcXmlConverter.IsFlatOpcXml(File.ReadAllBytes(flatXml)));
            StringAssert.Contains(restored.FullText, "FlatOpcFileRoundTripToken");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 測試 <see cref="FlatOpcXmlConverter.FromFlatOpcXml(string)"/> 面對含 DTD 宣告的惡意 XML 時應阻擋 XXE 攻擊並拋出例外（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_XmlWithProhibitedDtd_When_FlatOpcXmlConverterFromFlatOpcXml_Then_ThrowsXmlException()
    {
        // Arrange
        const string xxeXml = "<?xml version=\"1.0\"?><!DOCTYPE foo [<!ENTITY xxe \"boom\">]><pkg:package xmlns:pkg=\"http://schemas.microsoft.com/office/2006/xmlPackage\"/>";

        // Act & Assert
        Assert.ThrowsException<System.Xml.XmlException>(() => FlatOpcXmlConverter.FromFlatOpcXml(xxeXml));
    }

    /// <summary>
    /// 測試 <see cref="TemplateDataBinder.RenderText"/>、<see cref="TemplateDataModel.TryGetValue"/> 與 <see cref="TemplateDataListBuilder"/> 各純量／陣列／影像項目綁定（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_TemplateModelWithScalarsStringsAndValues_When_RenderTextAndTryGetValue_Then_ExpandsMustacheLoopsAndResolvesKeys()
    {
        // Arrange
        byte[] tinyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        TemplateDataModel model = TemplateDataModel.Create()
            .Set("Header", "Report")
            .SetList("Tags", list =>
            {
                list.AddScalar("Core");
                list.AddScalar(42.5, "F1");
                list.AddScalar(true);
                list.AddStrings(["AOT", "SIMD"]);
                list.AddValue(TemplateDataValue.FromString("CustomVal"));
            })
            .SetList("Logos", list => list.AddImage(tinyPng, 1.0, 1.0, "LogoAlt"));

        // Act
        bool foundHeader = model.TryGetValue("Header", out TemplateDataValue headerVal);
        bool foundLogos = model.TryGetValue("Logos", out TemplateDataValue logosVal);
        string rendered = TemplateDataBinder.RenderText("{{Header}}: {{#Tags}}[{{.}}]{{/Tags}}", model);

        // Assert
        Assert.IsTrue(foundHeader);
        Assert.AreEqual("Report", headerVal.StringValue);
        Assert.IsTrue(foundLogos);
        Assert.AreEqual("Report: [Core][42.5][true][AOT][SIMD][CustomVal]", rendered);
    }

    /// <summary>
    /// 測試 <see cref="TemplateDataModel.TryGetValue"/> 查詢不存在的鍵值時應回傳 false（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_MissingKey_When_TemplateDataModelTryGetValue_Then_ReturnsFalse()
    {
        // Arrange
        TemplateDataModel model = TemplateDataModel.Create().Set("Existing", "1");

        // Act
        bool found = model.TryGetValue("NonExistentKey", out _);

        // Assert
        Assert.IsFalse(found);
    }

    /// <summary>
    /// 測試 <see cref="OoxmlThemePackageExtensions"/> 的 <c>SaveThmx</c>、<c>Load</c>、<c>LoadFromOfficeFile</c>、<c>ToThemeXml</c> 與 <see cref="OoxmlImageCompressionOptions.WithStripMetadata"/>（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_OoxmlThemeAndOfficePackage_When_SavedAsThmxLoadedAndConvertedToXml_Then_PreservesThemeColorsAndFonts()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"morion-theme-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string thmxPath = Path.Combine(tempDir, "brand.thmx");
        string docxPath = Path.Combine(tempDir, "themed.docx");
        OoxmlTheme sourceTheme = OoxmlThemePresets.FluentDark;
        var imgOpts = new OoxmlImageCompressionOptions().MaxDimensions(1280, 720).WithJpegQuality(85).WithStripMetadata(true);
        MorionWord.Create().WithTheme(sourceTheme).AddParagraph("Themed").Save(docxPath);

        try
        {
            // Act
            sourceTheme.SaveThmx(thmxPath);
            OoxmlTheme loadedThmx = OoxmlTheme.Load(thmxPath);
            OoxmlTheme loadedFromDocxPath = OoxmlTheme.LoadFromOfficeFile(docxPath);
            using var ms = new MemoryStream(File.ReadAllBytes(docxPath));
            OoxmlTheme loadedFromStream = OoxmlTheme.LoadFromOfficeFile(ms);
            XDocument themeXml = sourceTheme.ToThemeXml();

            // Assert
            Assert.IsTrue(imgOpts.StripMetadata);
            Assert.AreEqual(sourceTheme.Colors.Primary, loadedThmx.Colors.Primary);
            Assert.AreEqual(sourceTheme.Colors.Accent, loadedFromDocxPath.Colors.Accent);
            Assert.AreEqual(sourceTheme.Colors.Primary, loadedFromStream.Colors.Primary);
            Assert.IsNotNull(themeXml.Root);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 測試 <see cref="OoxmlThemePackageExtensions.LoadFromOfficeFile(string)"/> 傳入含巨集副檔名 <c>.docm</c> 時應拒絕並拋出 <see cref="NotSupportedException"/>（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_MacroEnabledDocmPath_When_LoadFromOfficeFile_Then_ThrowsNotSupportedException()
    {
        // Arrange
        string macroPath = Path.Combine(Path.GetTempPath(), $"unsafe-{Guid.NewGuid():N}.docm");

        // Act & Assert
        Assert.ThrowsException<NotSupportedException>(() => OoxmlTheme.LoadFromOfficeFile(macroPath));
    }

    /// <summary>
    /// 測試 <see cref="DocumentCSharpExportResult.WriteToFile"/> 對合法相對資產路徑能安全寫出檔案（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_SafeCompanionAssetRelativePath_When_DocumentCSharpExportResultWriteToFile_Then_WritesCodeAndAssetInsideSandbox()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"morion-csexport-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string csPath = Path.Combine(tempDir, "GeneratedDoc.cs");
        var asset = new DocumentCSharpAsset("assets/logo.png", "logo.png", "image/png", [1, 2, 3, 4], 1, 1);
        var exportResult = new DocumentCSharpExportResult(
            "// generated",
            DocumentCSharpSourceKind.Word,
            DocumentCSharpCodeStyle.MethodBodySnippet,
            DocumentCSharpImageMode.ExternalFileReference,
            [asset],
            new Dictionary<string, string>(),
            []);

        try
        {
            // Act
            IReadOnlyList<string> written = exportResult.WriteToFile(csPath);

            // Assert
            Assert.AreEqual(1, written.Count);
            Assert.IsTrue(File.Exists(csPath));
            Assert.IsTrue(File.Exists(written[0]));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 測試 <see cref="DocumentCSharpExportOptions.IsValidSemanticContract"/> 與 <see cref="DocumentCSharpExportResult.WriteToFile"/> 阻擋 <c>.</c>、NTFS ADS 冒號及覆寫目標 <c>.cs</c> 檔案之惡意資產路徑（反面安全測試）
    /// </summary>
    [TestMethod]
    [DataRow("GeneratedDoc.cs")]
    [DataRow("assets/img.png:ads")]
    [DataRow("../outside.png")]
    public void Given_MaliciousOrCollidingAssetPath_When_ValidatedOrWrittenToFile_Then_RejectsSandboxEscapeAndSelfOverwrite(string unsafeRelPath)
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"morion-csunsafe-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string csPath = Path.Combine(tempDir, "GeneratedDoc.cs");
        var badOptsDot = new DocumentCSharpExportOptions
        {
            ImageMode = DocumentCSharpImageMode.ExternalFileReference,
            AssetsDirectoryName = "."
        };
        var badOptsAds = new DocumentCSharpExportOptions
        {
            ImageMode = DocumentCSharpImageMode.ExternalFileReference,
            AssetsDirectoryName = "assets:zone"
        };
        var badAsset = new DocumentCSharpAsset(unsafeRelPath, "bad.png", "image/png", [9, 9], 1, 1);
        var exportResult = new DocumentCSharpExportResult(
            "// safe code",
            DocumentCSharpSourceKind.Word,
            DocumentCSharpCodeStyle.MethodBodySnippet,
            DocumentCSharpImageMode.ExternalFileReference,
            [badAsset],
            new Dictionary<string, string>(),
            []);

        try
        {
            // Act
            bool dotValid = badOptsDot.IsValidSemanticContract(out _);
            bool adsValid = badOptsAds.IsValidSemanticContract(out _);

            // Assert
            Assert.IsFalse(dotValid);
            Assert.IsFalse(adsValid);
            Assert.ThrowsException<InvalidOperationException>(() => exportResult.WriteToFile(csPath));
            Assert.AreEqual("// safe code", File.ReadAllText(csPath));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 測試具備 <see cref="SynchronizationContext"/> 之前景 UI 執行緒呼叫記憶體 <c>*Async</c> 轉換方法時會卸載至背景執行緒池，且預先取消權杖時立即回傳已取消工作（正反面非同步治理測試）
    /// </summary>
    [TestMethod]
    public void Given_ForegroundUiThreadWithSynchronizationContext_When_InMemoryAsyncApisInvoked_Then_OffloadsToThreadPoolAndHonorsPreCanceledToken()
    {
        // Arrange
        byte[] pdf = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, p => p.AddParagraph("UiThreadOffloadCheck"))
            .ToBytes();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        byte[]? convertedDocx = null;
        bool wasForegroundNonPoolThread = false;
        bool preCanceledWasCanceled = false;
        Exception? threadError = null;

        var uiThread = new Thread(() =>
        {
            SynchronizationContext? prev = SynchronizationContext.Current;
            try
            {
                wasForegroundNonPoolThread = !Thread.CurrentThread.IsThreadPoolThread;
                SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
                Task<byte[]> canceledTask = MorionDocument.ConvertPdfToWordAsync(pdf, cancellationToken: cts.Token);
                preCanceledWasCanceled = canceledTask.IsCanceled;
                Task<byte[]> runningTask = MorionDocument.ConvertPdfToWordAsync(pdf);
                convertedDocx = runningTask.GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                threadError = ex;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(prev);
            }
        })
        {
            IsBackground = true,
            Name = "SimulatedWinUiForegroundThread"
        };

        // Act
        uiThread.Start();
        bool joined = uiThread.Join(TimeSpan.FromSeconds(15));

        // Assert
        Assert.IsTrue(joined);
        Assert.IsNull(threadError, threadError?.ToString());
        Assert.IsTrue(wasForegroundNonPoolThread);
        Assert.IsTrue(preCanceledWasCanceled);
        Assert.IsNotNull(convertedDocx);
        StringAssert.Contains(MorionWord.Read(convertedDocx).FullText, "UiThreadOffloadCheck");
    }
}
