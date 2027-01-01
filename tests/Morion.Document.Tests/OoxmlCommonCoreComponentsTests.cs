using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Equations;
using Morion.Document.Export;
using Morion.Document.Media;
using Morion.Document.Styling;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 Cycle 2 輪換稽核所修復之 Morion.Document.OoxmlCommon 14 項安全、結構、OMML、圖表與媒體缺陷。
/// </summary>
[TestClass]
public sealed class OoxmlCommonCoreComponentsTests
{
    private static readonly XNamespace M = OmmlXmlCodec.M;
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>
    /// 驗證具尾隨點號與空白之巨集副檔名路徑（Windows 路徑正規化繞過情境）仍被嚴格拒絕並拋出 NotSupportedException。
    /// </summary>
    [TestMethod]
    public void Given_MacroExtensionWithTrailingDotsAndSpaces_When_ThrowIfMacroEnabled_Then_ThrowsNotSupportedException()
    {
        // Arrange
        string bypassPath = @"C:\tmp\evil.docm.  ";

        // Act
        Action act = () => OoxmlFormatCatalog.ThrowIfMacroEnabled(bypassPath);

        // Assert
        Assert.ThrowsException<NotSupportedException>(act);
    }

    /// <summary>
    /// 驗證非巨集副檔名即便附帶尾隨點號時，仍判定為安全非巨集格式而不誤判。
    /// </summary>
    [TestMethod]
    public void Given_NonMacroDocxPathWithTrailingDot_When_IsMacroEnabledPath_Then_ReturnsFalse()
    {
        // Arrange
        string safePath = @"C:\tmp\report.docx.";

        // Act
        bool isMacro = OoxmlFormatCatalog.IsMacroEnabledExtension(safePath);

        // Assert
        Assert.IsFalse(isMacro);
    }

    /// <summary>
    /// 驗證超過 256 MiB 上限之串流傳入 OoxmlThemeXmlCodec.ExtractThemeFromPackage 時即時拒絕以防 OOM DoS。
    /// </summary>
    [TestMethod]
    public void Given_OversizedStreamOver256MiB_When_ExtractThemeFromPackage_Then_ThrowsInvalidDataException()
    {
        // Arrange
        using var oversized = new NonAllocatingOversizedStream(OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes + 4096L);

        // Act
        Action act = () => OoxmlThemeXmlCodec.ExtractThemeFromPackage(oversized);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>
    /// 驗證啟用預設圖表樣式與色彩零件（WithDefaultStyleParts）之 Word 圖表通過 OoxmlPackageValidator 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordChartWithDefaultStyleParts_When_ValidatingPackage_Then_ReturnsValidWithZeroChartErrors()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .AddChart(ch => ch
                .Title("Quarterly Revenue")
                .Categories(["Q1", "Q2"])
                .AddSeries("FY26", [100.0, 140.0])
                .WithDefaultStyleParts(true))
            .ToBytes();

        // Act
        using var ms = new MemoryStream(docx);
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(ms);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join(Environment.NewLine, report.Issues.Select(i => $"{i.Code}: {i.Message}")));
    }

    /// <summary>
    /// 驗證於既有文件更新中繼資料時完整保留 docProps/app.xml 既有統計元素並寫入所有七項擴充核心屬性。
    /// </summary>
    [TestMethod]
    public void Given_ExistingDocxWithCustomAppProps_When_UpdatingExtendedMetadata_Then_PreservesAppXmlAndWritesAllSevenCoreFields()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord()
            .AddParagraph("Metadata Roundtrip")
            .ToBytes();
        XNamespace ep = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
        byte[] seededDocx = PatchZipXmlEntry(baseDocx, "docProps/app.xml", doc =>
        {
            doc.Root!.Add(new XElement(ep + "Manager", "Ada Lovelace"));
            doc.Root!.Add(new XElement(ep + "Pages", "42"));
        });
        DateTime printedUtc = new(2026, 6, 1, 8, 30, 0, DateTimeKind.Utc);

        // Act
        WordTemplateEditor editor = WordTemplateEditor.Open(seededDocx);
        editor.SetMetadata(m =>
        {
            m.LastModifiedBy("Reviewer A")
                .Revision("7")
                .ContentStatus("Final")
                .Version("2.1")
                .Language("zh-TW")
                .Identifier("DOC-2026-009")
                .LastPrintedUtc(printedUtc);
            m.Company = "Morion Labs";
        });
        byte[] updated = editor.ToBytes();

        // Assert
        TemplatePackage pkg = TemplatePackage.Open(updated, "word/document.xml");
        XElement coreRoot = pkg.XmlParts["docProps/core.xml"].Root!;
        XElement appRoot = pkg.XmlParts["docProps/app.xml"].Root!;
        Assert.AreEqual("Reviewer A", coreRoot.Elements().First(e => e.Name.LocalName == "lastModifiedBy").Value);
        Assert.AreEqual("7", coreRoot.Elements().First(e => e.Name.LocalName == "revision").Value);
        Assert.AreEqual("Final", coreRoot.Elements().First(e => e.Name.LocalName == "contentStatus").Value);
        Assert.AreEqual("2.1", coreRoot.Elements().First(e => e.Name.LocalName == "version").Value);
        Assert.AreEqual("zh-TW", coreRoot.Elements().First(e => e.Name.LocalName == "language").Value);
        Assert.AreEqual("DOC-2026-009", coreRoot.Elements().First(e => e.Name.LocalName == "identifier").Value);
        Assert.IsTrue(coreRoot.Elements().First(e => e.Name.LocalName == "lastPrinted").Value.StartsWith("2026-06-01T08:30:00", StringComparison.Ordinal));
        Assert.AreEqual("Ada Lovelace", appRoot.Elements().First(e => e.Name.LocalName == "Manager").Value);
        Assert.AreEqual("42", appRoot.Elements().First(e => e.Name.LocalName == "Pages").Value);
        Assert.AreEqual("Morion Labs", appRoot.Elements().First(e => e.Name.LocalName == "Company").Value);
    }

    /// <summary>
    /// 驗證散佈圖包含次座標軸數列時正確輸出次座標軸 1003/1004 並通過 OpenXML SDK 結構驗證。
    /// </summary>
    [TestMethod]
    public void Given_ScatterChartWithSecondarySeries_When_BuildingWordDoc_Then_EmitsSecondaryAxesAndPassesSdkValidation()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddChart(ch => ch
                .Type(ChartType.Scatter)
                .Title("Scatter Combo")
                .Categories(["1", "2", "3"])
                .AddSeries("Points", [10.0, 20.0, 30.0])
                .AddSecondarySeries("Trend", [5.0, 15.0, 25.0]))
            .ToBytes();

        // Act
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);
        TemplatePackage pkg = TemplatePackage.Open(docx, "word/document.xml");
        XDocument chartDoc = pkg.XmlParts["word/charts/chart1.xml"];
        List<string?> axisIds = chartDoc.Descendants(C + "axId").Select(a => (string?)a.Attribute("val")).ToList();

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        CollectionAssert.Contains(axisIds, "1003");
        CollectionAssert.Contains(axisIds, "1004");
    }

    /// <summary>
    /// 驗證含控制字元分隔符與跳脫補充平面代理對之 LaTeX 轉 OMML 時安全淨化控制字元且保留完整代理對。
    /// </summary>
    [TestMethod]
    public void Given_LatexWithControlCharDelimiterAndEscapedAstralPair_When_ConvertingToOmml_Then_SavesCleanXmlAndPreservesSurrogatePair()
    {
        // Arrange
        string latex = "\\left\u0001 x \\right) + \\\U0001F600";

        // Act
        XElement omml = OmmlXmlCodec.ParseLatexToOmmlDirect(latex, MathDisplayMode.Inline);
        string xml = omml.ToString(SaveOptions.DisableFormatting);

        // Assert
        StringAssert.Contains(xml, "\U0001F600");
        Assert.IsFalse(xml.Contains('\u0001'));
    }

    /// <summary>
    /// 驗證上極限（\lim^{n}）與多字元運算子（max）皆輸出合法 m:limUpp/m:limLow 而非違法多字元 m:chr。
    /// </summary>
    [TestMethod]
    public void Given_UpperLimitAndMultiCharNaryNode_When_ConvertingToOmml_Then_EmitsLimUppAndLimLowWithoutMultiCharChr()
    {
        // Arrange
        var maxNary = new MathNaryNode(
            "max",
            LowerLimit: new MathTokenNode("x", MathTokenKind.Identifier),
            UpperLimit: new MathTokenNode("n", MathTokenKind.Identifier),
            Body: new MathTokenNode("f", MathTokenKind.Identifier),
            LimitsAboveBelow: true);

        // Act
        XElement limUpper = OmmlXmlCodec.ParseLatexToOmmlDirect(@"\lim^{n} a_n", MathDisplayMode.Inline);
        XElement maxOmml = OmmlXmlCodec.ToOmmlElement(maxNary, MathDisplayMode.Inline);

        // Assert
        Assert.IsNotNull(limUpper.Descendants(M + "limUpp").FirstOrDefault());
        Assert.IsNotNull(maxOmml.Descendants(M + "limUpp").FirstOrDefault());
        Assert.IsNotNull(maxOmml.Descendants(M + "limLow").FirstOrDefault());
        Assert.AreEqual(0, maxOmml.Descendants(M + "nary").Count());
    }

    /// <summary>
    /// 驗證解碼含 m:degHide m:val="off" 之根式時正確識別為未隱藏並保留根指數。
    /// </summary>
    [TestMethod]
    public void Given_OmmlRadicalWithDegHideOff_When_DecodingOmml_Then_PreservesRadicalDegree()
    {
        // Arrange
        XElement omml = new(M + "oMath",
            new XElement(M + "rad",
                new XElement(M + "radPr", new XElement(M + "degHide", new XAttribute(M + "val", "off"))),
                new XElement(M + "deg", new XElement(M + "r", new XElement(M + "t", "3"))),
                new XElement(M + "e", new XElement(M + "r", new XElement(M + "t", "x")))));

        // Act
        MathNode decoded = OmmlXmlCodec.FromOmmlElement(omml);
        string latex = MathAstSerializer.ToLatex(decoded);

        // Assert
        StringAssert.Contains(latex, @"\sqrt[3]{x}");
    }

    /// <summary>
    /// 驗證粗體一般文字與粗體具名函式（\mathbf{\text{Bold}}、\mathbf{\sin}）在合法 CT_RPR 結構下透過 w:rPr 保留粗體並可無損解碼。
    /// </summary>
    [TestMethod]
    public void Given_BoldTextAndBoldFunctionInLatex_When_ConvertingToOmml_Then_PreservesBoldViaWordRPrAndDecodesIsBold()
    {
        // Arrange
        string latex = @"\mathbf{\text{Bold}} + \mathbf{\sin} x";
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

        // Act
        XElement omml = OmmlXmlCodec.ParseLatexToOmmlDirect(latex, MathDisplayMode.Inline);
        XElement boldTextRun = omml.Descendants(M + "r").First(r => r.Element(M + "t")?.Value == "Bold");
        XElement boldFuncRun = omml.Descendants(M + "r").First(r => r.Element(M + "t")?.Value == "sin");
        MathRowNode decoded = OmmlXmlCodec.FromOmmlElement(omml);
        List<MathTokenNode> tokens = decoded.Children.OfType<MathTokenNode>().ToList();

        // Assert
        Assert.IsNotNull(boldTextRun.Element(M + "rPr")?.Element(M + "nor"));
        Assert.IsNull(boldTextRun.Element(M + "rPr")?.Element(M + "sty"));
        Assert.IsNotNull(boldTextRun.Element(w + "rPr")?.Element(w + "b"));
        Assert.IsNotNull(boldFuncRun.Element(M + "rPr")?.Element(M + "nor"));
        Assert.IsNull(boldFuncRun.Element(M + "rPr")?.Element(M + "sty"));
        Assert.IsNotNull(boldFuncRun.Element(w + "rPr")?.Element(w + "b"));
        Assert.IsTrue(tokens.First(t => t.Text == "Bold").IsBold);
        Assert.IsTrue(tokens.First(t => t.Text == "sin").IsBold);
    }

    /// <summary>
    /// 驗證百分比編碼之媒體關聯目標（media/company%20logo.png）在建立 Data URI 與 ReplaceMedia 時正確解析並更新關聯。
    /// </summary>
    [TestMethod]
    public void Given_PercentEncodedMediaRelTarget_When_BuildingDataUriAndReplacingMedia_Then_ResolvesAndUpdatesRelationship()
    {
        // Arrange
        byte[] pngBytes = CreateSolid1x1Png(0x10, 0x20, 0x30);
        byte[] bmpBytes = CreateSolid1x1Bmp(0xAA, 0xBB, 0xCC);
        byte[] baseDocx = MorionDocument.CreateWord()
            .AddImage(pngBytes)
            .ToBytes();
        TemplatePackage pkg = TemplatePackage.Open(baseDocx, "word/document.xml");
        string origMediaPath = pkg.BinaryParts.Keys.First(k => k.StartsWith("word/media/", StringComparison.OrdinalIgnoreCase));
        string spacedPath = "word/media/company logo.png";
        pkg.BinaryParts.Remove(origMediaPath);
        pkg.BinaryParts[spacedPath] = pngBytes;
        XDocument docRels = pkg.XmlParts["word/_rels/document.xml.rels"];
        XElement imgRel = docRels.Descendants().First(e =>
            e.Name.LocalName == "Relationship" &&
            ((string?)e.Attribute("Target") ?? string.Empty).Contains("media/", StringComparison.OrdinalIgnoreCase));
        imgRel.SetAttributeValue("Target", "media/company%20logo.png");

        // Act
        string? dataUriBefore = HtmlExportShared.BuildImageDataUri(pkg, "word/media/company%20logo.png");
        pkg.ReplaceMedia("word/media/", "company logo.png", bmpBytes);
        byte[] saved = pkg.ToBytes();
        using var savedMs = new MemoryStream(saved);
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(savedMs);

        // Assert
        Assert.IsNotNull(dataUriBefore);
        StringAssert.StartsWith(dataUriBefore, "data:image/png;base64,");
        Assert.IsTrue(report.IsValid, string.Join(Environment.NewLine, report.Issues.Select(i => $"{i.Code}: {i.Message}")));
    }

    /// <summary>
    /// 驗證公開 OoxmlChartModel 包含非有限數值（NaN）時在 ChartXmlWriter 建置階段立即拋出 ArgumentOutOfRangeException。
    /// </summary>
    [TestMethod]
    public void Given_OoxmlChartModelWithNaNValue_When_BuildChartSpaceXml_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var model = new OoxmlChartModel
        {
            ChartType = ChartType.Column,
            Title = "Invalid Chart",
            Categories = ["A", "B"],
            Series = [new ChartSeriesModel("S1", [1.0, double.NaN])]
        };

        // Act
        Action act = () => ChartXmlWriter.BuildChartSpaceXml(model);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證公開 OoxmlChartModel 標題與類別包含非法 XML 控制字元時自動淨化且可安全序列化為有效 XML。
    /// </summary>
    [TestMethod]
    public void Given_OoxmlChartModelWithControlChars_When_BuildChartSpaceXml_Then_StripsControlCharsAndSerializesCleanly()
    {
        // Arrange
        var model = new OoxmlChartModel
        {
            ChartType = ChartType.Column,
            Title = "Sales\u0001Report",
            Categories = ["Q1\u0002", "Q2\u0003"],
            Series = [new ChartSeriesModel("Rev\u0004", [10.0, 20.0])]
        };

        // Act
        XDocument chartXml = ChartXmlWriter.BuildChartSpaceXml(model);
        string serialized = chartXml.ToString(SaveOptions.DisableFormatting);

        // Assert
        StringAssert.Contains(serialized, "SalesReport");
        Assert.IsFalse(serialized.Contains('\u0001'));
        Assert.IsFalse(serialized.Contains('\u0002'));
    }

    /// <summary>
    /// 驗證極端有限值（[-1e308, 1e308] 與圓餅圖 [1e308, 1e308]）轉為 SVG 時不會溢位產生 NaN 或 Infinity 座標。
    /// </summary>
    [TestMethod]
    public void Given_ExtremeFiniteValuesInBarAndPieCharts_When_RenderingChartSvg_Then_EmitsFiniteSvgWithoutNaNOrInfinity()
    {
        // Arrange
        XDocument barDoc = ChartXmlWriter.BuildChartSpaceXml(new OoxmlChartModel
        {
            ChartType = ChartType.Column,
            Title = "Extreme Bar",
            Categories = ["Min", "Max"],
            Series = [new ChartSeriesModel("Extreme", [-1e308, 1e308])]
        });
        XDocument pieDoc = ChartXmlWriter.BuildChartSpaceXml(new OoxmlChartModel
        {
            ChartType = ChartType.Pie,
            Title = "Extreme Pie",
            Categories = ["HalfA", "HalfB"],
            Series = [new ChartSeriesModel("Halves", [1e308, 1e308])]
        });

        // Act
        string barSvg = OoxmlChartSvgRenderer.RenderChartSvg(barDoc);
        string pieSvg = OoxmlChartSvgRenderer.RenderChartSvg(pieDoc);

        // Assert
        Assert.IsFalse(barSvg.Contains("NaN", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(barSvg.Contains("Infinity", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(pieSvg.Contains("NaN", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(pieSvg.Contains("Infinity", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(pieSvg, "50%");
    }

    /// <summary>
    /// 驗證 SVG 回退點陣化略過 defs 內隱藏形狀且超大座標（1e12）於 double 夾限後不溢位仍能繪出目標矩形。
    /// </summary>
    [TestMethod]
    public void Given_SvgWithDefsShapeAndOverflowingRectSize_When_BuildSvgFallbackPng_Then_SkipsDefsAndRendersGreenRect()
    {
        // Arrange
        byte[] svg = Encoding.UTF8.GetBytes(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\">" +
            "<defs><rect x=\"0\" y=\"0\" width=\"16\" height=\"16\" fill=\"#FF0000\"/></defs>" +
            "<rect x=\"0\" y=\"0\" width=\"1e12\" height=\"1e12\" fill=\"#00FF00\"/>" +
            "</svg>");

        // Act
        byte[] png = OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(svg, 16, 16);
        (byte r, byte g, byte b) = ReadPngTopLeftPixel(png);

        // Assert
        Assert.AreEqual(0, r);
        Assert.AreEqual(255, g);
        Assert.AreEqual(0, b);
    }

    /// <summary>
    /// 驗證 OoxmlThemeXmlCodec 忽略 xl/styles.xml 非有限字體大小與 themeOverride 並正確讀取真正 a:theme 零件。
    /// </summary>
    [TestMethod]
    public void Given_PackageWithNaNStyleFontSizeAndThemeOverride_When_ExtractThemeFromPackage_Then_IgnoresNaNAndReadsTrueTheme()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("S1", ws => ws.Cell("A1", c => c.Text("Hi")))
            .ToBytes();
        byte[] patched = PatchZipArchive(xlsx, archive =>
        {
            ZipArchiveEntry? stylesEntry = archive.Entries.FirstOrDefault(e => e.FullName.Equals("xl/styles.xml", StringComparison.OrdinalIgnoreCase));
            if (stylesEntry is not null)
            {
                XDocument stylesDoc;
                using (Stream s = stylesEntry.Open()) stylesDoc = XDocument.Load(s);
                XElement? sz = stylesDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "sz");
                sz?.SetAttributeValue("val", "NaN");
                stylesEntry.Delete();
                using Stream outS = archive.CreateEntry("xl/styles.xml").Open();
                stylesDoc.Save(outS);
            }

            XDocument overrideDoc = new(new XElement(A + "themeOverride",
                new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
                new XElement(A + "clrScheme", new XAttribute("name", "BogusOverride"))));
            using Stream ovS = archive.CreateEntry("xl/theme/theme0Override.xml").Open();
            overrideDoc.Save(ovS);
        });

        // Act
        OoxmlTheme theme = OoxmlThemeXmlCodec.ExtractThemeFromPackage(patched);

        // Assert
        Assert.IsTrue(double.IsFinite(theme.Typography.BodySizePt));
        Assert.AreNotEqual("BogusOverride", theme.Name);
    }

    /// <summary>
    /// 驗證試算表 inlineStr 包含 rPh 注音元素時，OoxmlPackageInspector 僅擷取正文而不併入注音文字。
    /// </summary>
    [TestMethod]
    public void Given_SpreadsheetWithInlineStrFurigana_When_InspectingPlainText_Then_ExcludesPhoneticRunText()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("RubySheet", ws => ws.Cell("A1", c => c.Text("Placeholder")))
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(xlsx, "xl/worksheets/sheet1.xml", doc =>
        {
            XElement cell = doc.Descendants(S + "c").First();
            cell.SetAttributeValue("t", "inlineStr");
            cell.RemoveNodes();
            cell.Add(new XElement(S + "is",
                new XElement(S + "t", "東京"),
                new XElement(S + "rPh", new XAttribute("sb", "0"), new XAttribute("eb", "2"),
                    new XElement(S + "t", "トウキョウ"))));
        });

        // Act
        using var ms = new MemoryStream(patched);
        string plainText = OoxmlPackageInspector.ExtractText(ms);

        // Assert
        StringAssert.Contains(plainText, "東京");
        Assert.IsFalse(plainText.Contains("トウキョウ", StringComparison.Ordinal));
    }

    private sealed class NonAllocatingOversizedStream(long length) : Stream
    {
        private long _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set => _position = value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            long remaining = length - _position;
            if (remaining <= 0) return 0;
            int toRead = (int)Math.Min(count, remaining);
            Array.Clear(buffer, offset, toRead);
            _position += toRead;
            return toRead;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static byte[] CreateSolid1x1Png(byte r, byte g, byte b) =>
        OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(
            Encoding.UTF8.GetBytes($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1\" height=\"1\"><rect x=\"0\" y=\"0\" width=\"1\" height=\"1\" fill=\"#{r:X2}{g:X2}{b:X2}\"/></svg>"),
            1, 1);

    private static byte[] CreateSolid1x1Bmp(byte r, byte g, byte b)
    {
        byte[] bmp = new byte[58];
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BitConverter.TryWriteBytes(bmp.AsSpan(2, 4), 58);
        BitConverter.TryWriteBytes(bmp.AsSpan(10, 4), 54);
        BitConverter.TryWriteBytes(bmp.AsSpan(14, 4), 40);
        BitConverter.TryWriteBytes(bmp.AsSpan(18, 4), 1);
        BitConverter.TryWriteBytes(bmp.AsSpan(22, 4), 1);
        BitConverter.TryWriteBytes(bmp.AsSpan(26, 2), (short)1);
        BitConverter.TryWriteBytes(bmp.AsSpan(28, 2), (short)24);
        BitConverter.TryWriteBytes(bmp.AsSpan(34, 4), 4);
        bmp[54] = b; bmp[55] = g; bmp[56] = r; bmp[57] = 0;
        return bmp;
    }

    private static (byte R, byte G, byte B) ReadPngTopLeftPixel(byte[] png)
    {
        int pos = 8;
        int colorType = 2;
        using var idat = new MemoryStream();
        while (pos + 8 <= png.Length)
        {
            int len = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(pos, 4));
            string type = Encoding.ASCII.GetString(png, pos + 4, 4);
            if (type == "IHDR" && pos + 8 + 10 <= png.Length)
            {
                colorType = png[pos + 8 + 9];
            }
            else if (type == "IDAT" && len > 0 && pos + 8 + len <= png.Length)
            {
                idat.Write(png, pos + 8, len);
            }

            pos += 12 + len;
        }

        idat.Position = 0;
        using var zlib = new ZLibStream(idat, CompressionMode.Decompress);
        byte[] scanline = new byte[16];
        _ = zlib.Read(scanline, 0, scanline.Length);
        int bpp = colorType == 6 ? 4 : 3;
        return bpp >= 3 ? (scanline[1], scanline[2], scanline[3]) : ((byte)0, (byte)0, (byte)0);
    }

    private static byte[] PatchZipXmlEntry(byte[] zipBytes, string entryPath, Action<XDocument> mutator) =>
        PatchZipArchive(zipBytes, archive =>
        {
            ZipArchiveEntry entry = archive.Entries.First(e =>
                string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
            XDocument doc;
            using (Stream s = entry.Open()) doc = XDocument.Load(s);
            mutator(doc);
            entry.Delete();
            using Stream outStream = archive.CreateEntry(entryPath).Open();
            doc.Save(outStream);
        });

    private static byte[] PatchZipArchive(byte[] zipBytes, Action<ZipArchive> mutator)
    {
        using var ms = new MemoryStream();
        ms.Write(zipBytes, 0, zipBytes.Length);
        ms.Position = 0;
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            mutator(archive);
        }

        return ms.ToArray();
    }
}
