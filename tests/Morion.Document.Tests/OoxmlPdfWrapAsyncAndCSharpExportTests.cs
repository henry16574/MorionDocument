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
using Morion.Document.Merge;
using Morion.Document.Pdf;
using Morion.Document.Styling;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 Cycle 3 跨層覆核所修復之 Morion.Document.OoxmlCommon（#1–#11）與 Morion.Document 門面（#17–#18）共 13 項缺陷。
/// </summary>
[TestClass]
public sealed class OoxmlPdfWrapAsyncAndCSharpExportTests
{
    private static readonly XNamespace M = OmmlXmlCodec.M;
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>
    /// 驗證檔名本身含字面 %20 之媒體零件（word/media/sale%2050.bmp 配 RFC 3986 目標 media/sale%252050.bmp）在連續兩次替換後皆正確更新關聯（#1）。
    /// </summary>
    [TestMethod]
    public void Given_LiteralPercentInMediaFileName_When_ReplacingMediaTwice_Then_KeepsValidRelationshipTarget()
    {
        // Arrange
        byte[] bmp = CreateSolid1x1Bmp(0x20, 0x40, 0x60);
        byte[] png = CreateSolid1x1Png(0x80, 0x90, 0xA0);
        byte[] baseDocx = MorionDocument.CreateWord().AddImage(png).ToBytes();
        TemplatePackage pkg = TemplatePackage.Open(baseDocx, "word/document.xml");
        string origMedia = pkg.BinaryParts.Keys.First(k => k.StartsWith("word/media/", StringComparison.OrdinalIgnoreCase));
        pkg.BinaryParts.Remove(origMedia);
        pkg.BinaryParts["word/media/sale%2050.bmp"] = bmp;
        XElement imgRel = pkg.XmlParts["word/_rels/document.xml.rels"].Descendants()
            .First(e => e.Name.LocalName == "Relationship" && ((string?)e.Attribute("Target") ?? string.Empty).Contains("media/", StringComparison.OrdinalIgnoreCase));
        imgRel.SetAttributeValue("Target", "media/sale%252050.bmp");

        // Act
        pkg.ReplaceMedia("word/media/", "sale%2050.bmp", png);
        pkg.ReplaceMedia("word/media/", "sale%2050.png", bmp);
        using var savedMs = new MemoryStream(pkg.ToBytes());
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(savedMs);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join(Environment.NewLine, report.Issues.Select(i => $"{i.Code}: {i.Message}")));
    }

    /// <summary>
    /// 驗證百分比編碼之非法路徑字元（%3A、%2e%2e、%00）傳入 BuildImageDataUri 時安全回傳 null 而非拋出未處理 InvalidDataException（#2）。
    /// </summary>
    [TestMethod]
    public void Given_PercentEncodedInvalidMediaPath_When_BuildImageDataUri_Then_ReturnsNullWithoutThrowing()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Safe").ToBytes();
        TemplatePackage pkg = TemplatePackage.Open(baseDocx, "word/document.xml");

        // Act
        string? colonUri = HtmlExportShared.BuildImageDataUri(pkg, "word/media/img%3A1.png");
        string? traversalUri = HtmlExportShared.BuildImageDataUri(pkg, "word/media/%2e%2e/x.png");
        string? nulUri = HtmlExportShared.BuildImageDataUri(pkg, "word/media/a%00.png");

        // Assert
        Assert.IsNull(colonUri);
        Assert.IsNull(traversalUri);
        Assert.IsNull(nulUri);
    }

    /// <summary>
    /// 驗證來源封裝含百分比編碼媒體關聯目標（media/company%20logo.png）時，MergePackageHelpers.CopyMediaPart 可安全解析並複製媒體（#3）。
    /// </summary>
    [TestMethod]
    public void Given_SourcePackageWithPercentEncodedMediaTarget_When_CopyMediaPart_Then_ResolvesAndCopiesBinaryPart()
    {
        // Arrange
        byte[] png = CreateSolid1x1Png(0x11, 0x22, 0x33);
        byte[] srcDocx = MorionDocument.CreateWord().AddImage(png).ToBytes();
        byte[] dstDocx = MorionDocument.CreateWord().AddParagraph("Dest").ToBytes();
        TemplatePackage srcPkg = TemplatePackage.Open(srcDocx, "word/document.xml");
        TemplatePackage dstPkg = TemplatePackage.Open(dstDocx, "word/document.xml");
        string origMedia = srcPkg.BinaryParts.Keys.First(k => k.StartsWith("word/media/", StringComparison.OrdinalIgnoreCase));
        srcPkg.BinaryParts.Remove(origMedia);
        srcPkg.BinaryParts["word/media/company logo.png"] = png;
        int counter = 0;

        // Act
        string copiedPath = MergePackageHelpers.CopyMediaPart(srcPkg, dstPkg, "word/media/company%20logo.png", "word/media", "m2", ref counter);

        // Assert
        Assert.IsTrue(dstPkg.BinaryParts.ContainsKey(copiedPath));
        CollectionAssert.AreEqual(png, dstPkg.BinaryParts[copiedPath]);
    }

    /// <summary>
    /// 驗證 charts/ 下的 c:userShapes 零件與合併後含 AddUserShape 之圖表封裝均通過 OoxmlPackageValidator 零錯誤驗證（#4）。
    /// </summary>
    [TestMethod]
    public void Given_MergedChartWithUserShapesDrawing_When_ValidatingPackage_Then_PassesWithoutChartStructureError()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Base").ToBytes();
        byte[] chartDocx = MorionDocument.CreateWord()
            .AddChart(ch => ch
                .Title("Annotated")
                .Categories(["Q1", "Q2"])
                .AddSeries("Rev", [10.0, 20.0])
                .AddUserShape(new ChartUserShapeModel { FromX = 0.1, FromY = 0.1, ToX = 0.4, ToY = 0.3, Text = "Callout" }))
            .ToBytes();

        // Act
        byte[] merged = MorionWord.Merge([baseDocx, chartDocx]);
        using var mergedMs = new MemoryStream(merged);
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(mergedMs);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join(Environment.NewLine, report.Issues.Select(i => $"{i.Code}: {i.Message}")));
    }

    /// <summary>
    /// 驗證公開 OoxmlChartModel 指定不支援的 SecondaryChartType（例如 Column3D）且具次座標數列時立即拋出 ArgumentOutOfRangeException（#5）。
    /// </summary>
    [TestMethod]
    public void Given_OoxmlChartModelWithUnsupportedSecondaryChartType_When_BuildChartSpaceXml_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var model = new OoxmlChartModel
        {
            ChartType = ChartType.Column,
            SecondaryChartType = ChartType.Column3D,
            Categories = ["A", "B"],
            Series = [new ChartSeriesModel("Primary", [10.0, 20.0])],
            SecondarySeries = [new ChartSeriesModel("Secondary", [5.0, 15.0])]
        };

        // Act
        Action act = () => ChartXmlWriter.BuildChartSpaceXml(model);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證公開 OoxmlChartModel 會淨化 EmbeddedWorkbookRelId 控制字元並正規化含前導 # 的色碼為 6 碼十六進位（#6）。
    /// </summary>
    [TestMethod]
    public void Given_OoxmlChartModelWithHashColorAndControlCharRelId_When_BuildChartSpaceXml_Then_SanitizesAndNormalizesHex()
    {
        // Arrange
        var model = new OoxmlChartModel
        {
            ChartType = ChartType.Column,
            Categories = ["A"],
            Series = [new ChartSeriesModel("S1", [12.0], ColorHex: "#0f6cbd")],
            EmbeddedWorkbookRelId = "rId1\u0001"
        };

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(model);
        string xml = doc.ToString(SaveOptions.DisableFormatting);
        string? colorVal = (string?)doc.Descendants(A + "srgbClr").First().Attribute("val");
        string? extRelId = (string?)doc.Descendants(C + "externalData").First().Attribute(XNamespace.Get("http://schemas.openxmlformats.org/officeDocument/2006/relationships") + "id");

        // Assert
        Assert.AreEqual("0F6CBD", colorVal);
        Assert.AreEqual("rId1", extRelId);
        Assert.IsFalse(xml.Contains('\u0001'));
    }

    /// <summary>
    /// 驗證多字元分隔符（\left\foo x \right\bar 與 MathDelimiterNode("((", "))")）受 ECMA-376 ST_Char 單一純量長度限制並通過 OpenXmlValidator（#7）。
    /// </summary>
    [TestMethod]
    public void Given_MultiCharDelimitersInLatexAndAst_When_BuildingWordDoc_Then_ClampsToSingleScalarAndPassesOpenXmlValidator()
    {
        // Arrange
        XElement directOmml = OmmlXmlCodec.ParseLatexToOmmlDirect(@"\left\foo x \right\bar", MathDisplayMode.Inline);
        XElement astOmml = OmmlXmlCodec.ToOmmlElement(
            new MathDelimiterNode("((", "))", [new MathTokenNode("x", MathTokenKind.Identifier)], Separator: ", "),
            MathDisplayMode.Inline);
        byte[] docx = MorionDocument.CreateWord()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddEquation(@"\left\foo x \right\bar")
            .ToBytes();

        // Act
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);

        // Assert
        Assert.AreEqual("f", (string?)directOmml.Descendants(M + "begChr").First().Attribute(M + "val"));
        Assert.AreEqual("b", (string?)directOmml.Descendants(M + "endChr").First().Attribute(M + "val"));
        Assert.AreEqual("(", (string?)astOmml.Descendants(M + "begChr").First().Attribute(M + "val"));
        Assert.AreEqual(",", (string?)astOmml.Descendants(M + "sepChr").First().Attribute(M + "val"));
        Assert.AreEqual(")", (string?)astOmml.Descendants(M + "endChr").First().Attribute(M + "val"));
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 驗證單字元 m:limUpp 解碼維持 MathScriptNode（不誤轉 m:nary），且雙側多字元 MathNaryNode("max", x, n) 往返保留上下極限（#8）。
    /// </summary>
    [TestMethod]
    public void Given_SingleCharLimUppAndTwoSidedMultiCharNary_When_RoundTrippingOmml_Then_PreservesExactStructure()
    {
        // Arrange
        XElement singleCharLimUpp = new(M + "oMath",
            new XElement(M + "limUpp",
                new XElement(M + "e", new XElement(M + "r", new XElement(M + "t", "="))),
                new XElement(M + "lim", new XElement(M + "r", new XElement(M + "t", "def")))));
        var twoSidedMax = new MathNaryNode(
            "max",
            LowerLimit: new MathTokenNode("x", MathTokenKind.Identifier),
            UpperLimit: new MathTokenNode("n", MathTokenKind.Identifier),
            Body: null,
            LimitsAboveBelow: true);

        // Act
        MathRowNode singleDecoded = OmmlXmlCodec.FromOmmlElement(singleCharLimUpp);
        XElement maxEncoded = OmmlXmlCodec.ToOmmlElement(twoSidedMax, MathDisplayMode.Inline);
        MathRowNode maxDecoded = OmmlXmlCodec.FromOmmlElement(maxEncoded);
        XElement maxReEncoded = OmmlXmlCodec.ToOmmlElement(maxDecoded, MathDisplayMode.Inline);

        // Assert
        Assert.IsInstanceOfType<MathScriptNode>(singleDecoded.Children[0]);
        MathNaryNode rtMax = (MathNaryNode)maxDecoded.Children[0];
        Assert.AreEqual("max", rtMax.OperatorSymbol);
        Assert.IsNotNull(rtMax.LowerLimit);
        Assert.IsNotNull(rtMax.UpperLimit);
        Assert.IsNotNull(maxReEncoded.Descendants(M + "limUpp").FirstOrDefault());
        Assert.IsNotNull(maxReEncoded.Descendants(M + "limLow").FirstOrDefault());
        Assert.AreEqual(0, maxReEncoded.Descendants(M + "sSup").Count());
    }

    /// <summary>
    /// 驗證含極小正邊界（w:pgMar w:top="5" 四捨五入為 0.00 吋）之 Word 文件擷取佈景主題時不拋出 ArgumentOutOfRangeException（#9）。
    /// </summary>
    [TestMethod]
    public void Given_WordDocWithTinyPositiveMarginTwips_When_ExtractThemeFromPackage_Then_SucceedsWithoutThrowing()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Tiny Margin").ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement pgMar = doc.Descendants(W + "pgMar").First();
            pgMar.SetAttributeValue(W + "top", "5");
        });

        // Act
        OoxmlTheme theme = OoxmlThemeXmlCodec.ExtractThemeFromPackage(patched);

        // Assert
        Assert.IsNotNull(theme);
        Assert.IsTrue(theme.Styles.WordMarginInches > 0.0);
    }

    /// <summary>
    /// 驗證超大有限百分比 RGB（rgb(1e12%, 0%, 0%) 與 scrgbClr r="1e12%"）於 double 先夾限再轉 byte，飽和為 255 而非溢位歸零（#10）。
    /// </summary>
    [TestMethod]
    public void Given_HugeFinitePercentageRgb_When_RasterizingSvgAndParsingTheme_Then_SaturatesTo255InsteadOfZero()
    {
        // Arrange
        byte[] svg = Encoding.UTF8.GetBytes(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"8\" height=\"8\" viewBox=\"0 0 8 8\">" +
            "<rect x=\"0\" y=\"0\" width=\"8\" height=\"8\" fill=\"rgb(1e12%, 0%, 0%)\"/>" +
            "</svg>");
        XDocument themeDoc = new(
            new XElement(A + "theme", new XAttribute("name", "HugeScrgb"),
                new XElement(A + "themeElements",
                    new XElement(A + "clrScheme", new XAttribute("name", "S"),
                        new XElement(A + "accent1",
                            new XElement(A + "scrgbClr", new XAttribute("r", "1e12%"), new XAttribute("g", "0%"), new XAttribute("b", "0%")))))));

        // Act
        byte[] png = OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(svg, 8, 8);
        (byte r, byte g, byte b) = ReadPngTopLeftPixel(png);
        OoxmlTheme parsedTheme = OoxmlThemeXmlCodec.ParseDrawingMlThemeXml(themeDoc);

        // Assert
        Assert.AreEqual(255, r);
        Assert.AreEqual(0, g);
        Assert.AreEqual(0, b);
        Assert.AreEqual("FF0000", parsedTheme.Colors.Primary);
    }

    /// <summary>
    /// 驗證 OoxmlPackageInspector 擷取 Word 文字時略過 w:ruby/w:rt 注音、w:moveFrom 來源與 w:del 已刪除內容（#11）。
    /// </summary>
    [TestMethod]
    public void Given_WordWithRubyRtMoveFromAndDeletedMath_When_ExtractText_Then_ExcludesFuriganaAndDeletedContent()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Start").ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement p = doc.Descendants(W + "p").First();
            p.RemoveNodes();
            p.Add(
                new XElement(W + "ruby",
                    new XElement(W + "rt", new XElement(W + "r", new XElement(W + "t", "トウキョウ"))),
                    new XElement(W + "rubyBase", new XElement(W + "r", new XElement(W + "t", "東京")))),
                new XElement(W + "moveFrom", new XAttribute(W + "id", "1"), new XAttribute(W + "author", "A"),
                    new XElement(W + "r", new XElement(W + "t", "MOVED_OLD"))),
                new XElement(W + "moveTo", new XAttribute(W + "id", "2"), new XAttribute(W + "author", "A"),
                    new XElement(W + "r", new XElement(W + "t", "MOVED_NEW"))),
                new XElement(W + "del", new XAttribute(W + "id", "3"), new XAttribute(W + "author", "A"),
                    OmmlXmlCodec.ParseLatexToOmmlDirect("z+q", MathDisplayMode.Inline)));
        });

        // Act
        using var ms = new MemoryStream(patched);
        string text = OoxmlPackageInspector.ExtractText(ms);

        // Assert
        StringAssert.Contains(text, "東京");
        StringAssert.Contains(text, "MOVED_NEW");
        Assert.IsFalse(text.Contains("トウキョウ", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("MOVED_OLD", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains('z'));
    }

    /// <summary>
    /// 驗證工作表尾端超出已填欄數之預設 col（min="3" max="16384" width="8.43"）不覆寫最後一欄既定寬度（#17）。
    /// </summary>
    [TestMethod]
    public void Given_SpreadsheetWithTrailingWideDefaultColRange_When_ExportedToPdf_Then_DoesNotOverwriteLastPopulatedColumnWidth()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Cols", ws =>
            {
                ws.ColumnWidth(1, 10.0);
                ws.ColumnWidth(2, 50.0);
                ws.Cell("A1", c => c.Text("Short"));
                ws.Cell("B1", c => c.Text("VeryLongUnbrokenDescriptionColumnTwoValue"));
            })
            .ToBytes();
        byte[] patched = PatchZipXmlEntry(baseXlsx, "xl/worksheets/sheet1.xml", doc =>
        {
            XElement cols = doc.Root!.Element(S + "cols")!;
            cols.Add(new XElement(S + "col",
                new XAttribute("min", "3"),
                new XAttribute("max", "16384"),
                new XAttribute("width", "4.0"),
                new XAttribute("customWidth", "1")));
        });

        // Act
        byte[] pdfBytes = OoxmlPdfExporter.ConvertToPdf(patched);
        string text = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        StringAssert.Contains(text, "VeryLongUnbrokenDescriptionColumnTwoValue");
    }

    /// <summary>
    /// 驗證 Word 匯出 PDF 附註區會略過 continuationNotice 系統註腳，並排除註腳與註解內之 w:del、w:moveFrom 與 mc:Fallback（#18）。
    /// </summary>
    [TestMethod]
    public void Given_WordWithContinuationNoticeAndDeletedFallbackInAnnotations_When_ExportedToPdf_Then_ExcludesNoiseFromNotesSection()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord()
            .AddParagraph(p => p.AddText("Body").AddFootnote("KeepFn").AddComment("KeepCm", "Reviewer"))
            .ToBytes();
        byte[] patched = PatchZipArchive(baseDocx, archive =>
        {
            PatchArchiveXml(archive, "word/footnotes.xml", fnDoc =>
            {
                fnDoc.Root!.Add(new XElement(W + "footnote",
                    new XAttribute(W + "type", "continuationNotice"),
                    new XAttribute(W + "id", "99"),
                    new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "ContinuationNoticeBoilerplate")))));
                XElement realFn = fnDoc.Root.Elements(W + "footnote").First(f => (string?)f.Attribute(W + "id") == "1");
                realFn.Element(W + "p")!.Add(
                    new XElement(W + "del", new XAttribute(W + "id", "1"), new XAttribute(W + "author", "A"),
                        new XElement(W + "r", new XElement(W + "t", "DeletedFnText"))),
                    new XElement(Mc + "AlternateContent",
                        new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
                        new XElement(Mc + "Choice", new XAttribute("Requires", "w14"),
                            new XElement(W + "r", new XElement(W + "t", " ChoiceFn"))),
                        new XElement(Mc + "Fallback",
                            new XElement(W + "r", new XElement(W + "t", " FallbackFnDup")))));
            });
            PatchArchiveXml(archive, "word/comments.xml", cmDoc =>
            {
                XElement cm = cmDoc.Root!.Elements(W + "comment").First();
                cm.Element(W + "p")!.Add(
                    new XElement(W + "moveFrom", new XAttribute(W + "id", "2"), new XAttribute(W + "author", "A"),
                        new XElement(W + "r", new XElement(W + "t", "MovedCommentNoise"))));
            });
        });

        // Act
        byte[] pdfBytes = OoxmlPdfExporter.ConvertToPdf(patched);
        string text = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        StringAssert.Contains(text, "KeepFn");
        StringAssert.Contains(text, "ChoiceFn");
        StringAssert.Contains(text, "KeepCm");
        Assert.IsFalse(text.Contains("ContinuationNoticeBoilerplate", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("DeletedFnText", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("FallbackFnDup", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("MovedCommentNoise", StringComparison.Ordinal));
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
            if (type == "IHDR" && pos + 8 + 10 <= png.Length) colorType = png[pos + 8 + 9];
            else if (type == "IDAT" && len > 0 && pos + 8 + len <= png.Length) idat.Write(png, pos + 8, len);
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
        PatchZipArchive(zipBytes, archive => PatchArchiveXml(archive, entryPath, mutator));

    private static void PatchArchiveXml(ZipArchive archive, string entryPath, Action<XDocument> mutator)
    {
        ZipArchiveEntry entry = archive.Entries.First(e =>
            string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
        XDocument doc;
        using (Stream s = entry.Open()) doc = XDocument.Load(s);
        mutator(doc);
        entry.Delete();
        using Stream outStream = archive.CreateEntry(entryPath).Open();
        doc.Save(outStream);
    }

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
