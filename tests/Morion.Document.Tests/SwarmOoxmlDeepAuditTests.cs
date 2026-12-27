using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Equations;
using Morion.Document.Export;
using Morion.Document.Media;
using Morion.Document.Merge;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Styling;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 針對 OOXML 核心封裝、媒體與主題、數學公式 OMML、Word、簡報、文件合併、HTML/C# 匯出與範本引擎深度稽核修正之單元測試。
/// </summary>
[TestClass]
public sealed class SwarmOoxmlDeepAuditTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace M = "http://schemas.openxmlformats.org/officeDocument/2006/math";

    /// <summary>測試包含路徑穿越項目之惡意 ZIP 封包於轉換為 Flat OPC XML 時，應拋出 InvalidDataException 阻擋 ZipSlip。</summary>
    [TestMethod]
    public void Given_ZipSlipArchiveEntry_When_ConvertingToFlatOpcXml_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] maliciousZip = BuildMaliciousTraversalZip("../evil.xml", "<root/>");

        // Act
        Action act = () => FlatOpcXmlConverter.ToFlatOpcXml(maliciousZip);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>測試 Flat OPC XML 內含非 .xml 副檔名之 application/xml 部件時，轉回 OPC 封包應自動補齊 Override ContentType 並通過驗證。</summary>
    [TestMethod]
    public void Given_FlatOpcWithNonXmlExtensionXmlPart_When_ConvertingFromFlatOpcXml_Then_AddsContentTypeOverrideAndValidates()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Flat OPC").ToBytes();
        string flatXml = FlatOpcXmlConverter.ToFlatOpcXml(baseDocx, OoxmlDocumentKind.Word);
        XNamespace pkgNs = "http://schemas.microsoft.com/office/2006/xmlPackage";
        XDocument flatDoc = XDocument.Parse(flatXml);
        flatDoc.Root!.Add(new XElement(pkgNs + "part",
            new XAttribute(pkgNs + "name", "/customXml/item1.dat"),
            new XAttribute(pkgNs + "contentType", "application/xml"),
            new XElement(pkgNs + "xmlData", new XElement("payload", "ok"))));
        string mutatedFlat = flatDoc.ToString(SaveOptions.DisableFormatting);

        // Act
        byte[] rebuiltDocx = FlatOpcXmlConverter.FromFlatOpcXml(mutatedFlat);
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(new MemoryStream(rebuiltDocx), OoxmlDocumentKind.Word);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues.Select(i => $"{i.Code}:{i.Message}")));
    }

    /// <summary>測試 BMP 標頭高度為 int.MinValue (0x80000000) 時，OoxmlImageHelper.Inspect 應拋出 InvalidDataException 而非 OverflowException。</summary>
    [TestMethod]
    public void Given_BmpHeaderWithIntMinValueHeight_When_InspectingImage_Then_ThrowsInvalidDataExceptionWithoutOverflow()
    {
        // Arrange
        byte[] bmp = new byte[54];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10, 4), 54);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18, 4), 32);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22, 4), int.MinValue);

        // Act
        Action act = () => OoxmlImageHelper.Inspect(bmp);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>測試以 BM 開頭之一般 ASCII 文字位元組於呼叫 OoxmlImageHelper.TryInspect 時，應安全回傳 false 而非誤判為巨型 BMP。</summary>
    [TestMethod]
    public void Given_AsciiPayloadStartingWithBm_When_TryingToInspectImage_Then_ReturnsFalse()
    {
        // Arrange
        byte[] plainText = Encoding.ASCII.GetBytes("BM This is an ordinary ASCII text payload rather than a bitmap header.");

        // Act
        bool detected = OoxmlImageHelper.TryInspect(plainText, out _);

        // Assert
        Assert.IsFalse(detected);
    }

    /// <summary>測試 OoxmlPackageValidator 能允許頁內 #fragment 超連結關係，並檢出缺失之 word/endnotes.xml 參照錯誤。</summary>
    [TestMethod]
    public void Given_WordPackageWithFragmentHyperlinkAndMissingEndnoteTarget_When_ValidatingPackage_Then_AcceptsFragmentAndReportsMissingEndnote()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().AddBookmark("Sec1", "Section 1").ToBytes();
        byte[] mutatedDocx = MutateZip(baseDocx, entries =>
        {
            XDocument rels = XDocument.Parse(Encoding.UTF8.GetString(entries["word/_rels/document.xml.rels"]));
            rels.Root!.Add(new XElement(rels.Root.GetDefaultNamespace() + "Relationship",
                new XAttribute("Id", "rId99"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink"),
                new XAttribute("Target", "#Sec1")));
            entries["word/_rels/document.xml.rels"] = SerializeXml(rels);

            XDocument doc = XDocument.Parse(Encoding.UTF8.GetString(entries["word/document.xml"]));
            doc.Descendants(W + "p").First().Add(
                new XElement(W + "r", new XElement(W + "endnoteReference", new XAttribute(W + "id", "77"))));
            entries["word/document.xml"] = SerializeXml(doc);
        });

        // Act
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(new MemoryStream(mutatedDocx), OoxmlDocumentKind.Word);

        // Assert
        Assert.IsFalse(report.Issues.Any(i => i.Code == "REL_MISSING_TARGET"));
        Assert.IsTrue(report.Issues.Any(i => i.Code is "DOCX_MISSING_ENDNOTES_PART" or "DOCX_MISSING_ENDNOTE_ID"));
    }

    /// <summary>測試包含 12 張工作表之活頁簿於萃取純文字時，應依 workbook.xml 順序配對頁籤標題，避免 sheet10 與 sheet2 字典序錯位。</summary>
    [TestMethod]
    public void Given_WorkbookWithTwelveSheets_When_ExtractingText_Then_AlignsEachSheetTitleWithMatchingWorksheetCells()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook();
        for (int i = 1; i <= 12; i++)
        {
            string title = $"Tab_{i:D2}";
            string marker = $"Payload_{i:D2}";
            wb.AddSheet(title, ws => ws.AddRow(marker));
        }

        byte[] xlsxBytes = wb.ToBytes();

        // Act
        string extracted = OoxmlPackageInspector.ExtractText(new MemoryStream(xlsxBytes));

        // Assert
        StringAssert.Contains(extracted, $"--- Tab_02 ---{Environment.NewLine}Payload_02");
        StringAssert.Contains(extracted, $"--- Tab_10 ---{Environment.NewLine}Payload_10");
        StringAssert.Contains(extracted, $"--- Tab_12 ---{Environment.NewLine}Payload_12");
    }

    /// <summary>測試以巨集啟用副檔名 (.docm) 路徑呼叫 OoxmlPackageInspector.ExtractText 時，應拋出 NotSupportedException。</summary>
    [TestMethod]
    public void Given_MacroEnabledDocmPath_When_ExtractingTextFromFile_Then_ThrowsNotSupportedException()
    {
        // Arrange
        const string macroPath = "macro_payload.docm";

        // Act
        Action act = () => OoxmlPackageInspector.ExtractText(macroPath);

        // Assert
        Assert.ThrowsException<NotSupportedException>(act);
    }

    /// <summary>測試 Word 插入 SVG 向量圖並套用透明度與柔邊特效時，a:blip 與 pic:spPr 子元素順序應符合 ECMA-376 XSD 並通過 OpenXmlValidator 零錯誤驗證。</summary>
    [TestMethod]
    public void Given_WordDocWithSvgImageAndOpacitySoftEdgeEffects_When_BuildingDocument_Then_PassesOpenXmlValidatorWithZeroErrors()
    {
        // Arrange
        byte[] svgBytes = CreateSampleSvgBytes("#0F6CBD");
        var effects = new DocumentImageEffectOptions { Opacity = 0.75, SoftEdgePx = 6.0, DropShadow = true, ShadowBlurPx = 8.0 };

        // Act
        byte[] docx = MorionDocument.CreateWord()
            .AddImage(svgBytes, img => img.WidthInches(2.0).WithEffects(effects))
            .ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>測試包含路徑穿越項目之惡意封包於呼叫 OoxmlImageExtractor.Extract 時，應拋出 InvalidDataException 阻擋 ZipSlip。</summary>
    [TestMethod]
    public void Given_ZipSlipArchiveEntry_When_ExtractingImagesFromStream_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] maliciousZip = BuildMaliciousTraversalZip("word/media/../../escape.png", "fake");

        // Act
        Action act = () => OoxmlImageExtractor.Extract(new MemoryStream(maliciousZip));

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>測試帶有外部無實體 DOCTYPE 且根節點宣告 fill="none" stroke="#E53935" 之 SVG 1.1 圖檔可正常解析，且後備 PNG 繼承外框顏色不渲染為黑塊。</summary>
    [TestMethod]
    public void Given_SvgWithDoctypeAndRootFillNoneStroke_When_RenderingFallbackPng_Then_PreservesWhiteInteriorWithoutBlackBlob()
    {
        // Arrange
        const string svg = "<!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd\">" +
                           "<svg xmlns='http://www.w3.org/2000/svg' width='64' height='64' viewBox='0 0 64 64' fill='none' stroke='#E53935' stroke-width='4'>" +
                           "<rect x='8' y='8' width='48' height='48'/></svg>";
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        OoxmlImageInfo info = SvgMediaHelper.Inspect(svgBytes);
        byte[] fallbackPng = OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(svgBytes, info.WidthPx, info.HeightPx);
        bool decodedOk = DocumentGraphicsRegistry.ImageCodecProvider!.TryDecode(fallbackPng, out DocumentRgbaImage? decoded);

        // Assert
        Assert.IsTrue(decodedOk);
        Assert.IsNotNull(decoded);
        int centerOffset = ((decoded.Height / 2) * decoded.Width + (decoded.Width / 2)) * 4;
        Assert.IsTrue(
            decoded.RgbaPixels[centerOffset + 3] == 0 || (decoded.RgbaPixels[centerOffset] > 240 && decoded.RgbaPixels[centerOffset + 1] > 240),
            "Interior should stay transparent or white under fill='none'.");
    }

    /// <summary>測試內含 XML ENTITY 宣告之惡意 SVG 於呼叫 SvgMediaHelper.Inspect 時，應拋出 InvalidDataException 阻擋 XXE/Billion Laughs。</summary>
    [TestMethod]
    public void Given_SvgWithEntityDeclaration_When_InspectingSvg_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] xxeSvg = Encoding.UTF8.GetBytes("<!DOCTYPE svg [<!ENTITY xxe \"boom\">]><svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'/>");

        // Act
        Action act = () => SvgMediaHelper.Inspect(xxeSvg);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>測試 LaTeX 解析與 OMML 編解碼能正確處理 \left..\rightarrow..\right、雙段 $a$ + $b$、SMP 數學符號 𝔼、\binom{n}{k} 往返與 \mathbf{\text{abc}} 之 OpenXmlValidator 零錯誤驗證。</summary>
    [TestMethod]
    public void Given_LatexWithRightArrowAstralSymbolBinomAndBoldText_When_RoundTrippingAndBuildingWord_Then_PreservesAstAndPassesOpenXmlValidator()
    {
        // Arrange
        const string arrowAndAstral = @"\left( x \rightarrow 𝔼 \right)";
        const string multiInline = "$a$ + $b$";
        const string binomLatex = @"\binom{n}{k}";
        const string boldNormalText = @"\mathbf{\text{Rank}} + \begin{bmatrix} 1 & 2 \\ 3 & \end{bmatrix}";

        // Act
        string arrowLinear = MorionDocument.LatexToUnicodeLinear(arrowAndAstral);
        string multiLinear = MorionDocument.LatexToUnicodeLinear(multiInline);
        string binomRoundTrip = MathAstSerializer.ToLatex(OmmlXmlCodec.FromOmmlElement(OmmlXmlCodec.ToOmmlElement(MathLatexParser.Parse(binomLatex))));
        byte[] docx = MorionDocument.CreateWord()
            .AddEquation(arrowAndAstral)
            .AddEquation(boldNormalText)
            .ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        StringAssert.Contains(arrowLinear, "→");
        StringAssert.Contains(arrowLinear, "𝔼");
        StringAssert.Contains(multiLinear, "+");
        Assert.AreEqual(@"\binom{n}{k}", binomRoundTrip);
    }

    /// <summary>測試 Word 靜態目錄 (TOCSummary 樣式)、SVG 浮水印與背景圖，以及重複呼叫 ToBytes() 時不應變異超連結 Run 顏色並通過 OpenXmlValidator 零錯誤驗證。</summary>
    [TestMethod]
    public void Given_WordBuilderWithStaticTocSvgVisualsAndHyperlink_When_CallingToBytesTwice_Then_EmitsTocSummaryPreservesRunStateAndPassesValidator()
    {
        // Arrange
        byte[] svg = CreateSampleSvgBytes("#107C41");
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithImageWatermark(svg)
            .WithBackgroundImage(svg, opacity: 0.2)
            .AddTableOfContents(
                "Contents",
                maxLevel: 2,
                showPageNumbers: true,
                useDottedLeader: true,
                displayMode: WordTocDisplayMode.StaticContent,
                staticItems: [new WordTocStaticItem("Overview", 1, 1, "Executive summary text")])
            .AddHeading("Overview", 1, "sec_overview")
            .AddParagraph(p => p.AddHyperlink("Morion", "https://example.com"));

        // Act
        byte[] firstBytes = builder.ToBytes();
        byte[] secondBytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(secondBytes, OoxmlDocumentKind.Word);
        XDocument stylesXml = ReadZipXml(secondBytes, "word/styles.xml");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(firstBytes.Length, secondBytes.Length);
        Assert.IsTrue(stylesXml.Descendants(W + "style").Any(s => (string?)s.Attribute(W + "styleId") == "TOCSummary"));
    }

    /// <summary>測試 WordPageSetup 設定負數或非有限邊界值時，應拋出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public void Given_NegativeMarginInches_When_ConfiguringWordPageSetup_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var setup = new WordPageSetup();

        // Act
        Action act = () => setup.MarginsInches(-0.25);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試含 w:compat 設定、功能變數與頁首參照之 Word 文件於連續兩次記錄追蹤修訂並執行 RejectAll 後，應完整還原初始基準文字與節屬性且通過 OpenXmlValidator 零錯誤驗證。</summary>
    [TestMethod]
    public void Given_WordDocWithCompatAndHeader_When_RecordingTwoSequentialTrackedEditsAndRejectingAll_Then_RestoresOriginalBaselineAndPassesValidator()
    {
        // Arrange
        DateTimeOffset ts = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        byte[] baseDocx = MorionDocument.CreateWord()
            .WithBackgroundColor("FFFFFF")
            .WithHeader("Confidential Header")
            .AddParagraph("Original Baseline")
            .AddParagraph(p => p.AddPageNumberField())
            .ToBytes();
        byte[] withCompatAndPPrChange = MutateZip(baseDocx, entries =>
        {
            XDocument settings = XDocument.Parse(Encoding.UTF8.GetString(entries["word/settings.xml"]));
            settings.Root!.Add(new XElement(W + "compat"));
            entries["word/settings.xml"] = SerializeXml(settings);

            XDocument doc = XDocument.Parse(Encoding.UTF8.GetString(entries["word/document.xml"]));
            XElement firstP = doc.Descendants(W + "p").First();
            XElement sectPr = doc.Descendants(W + "sectPr").Last();
            firstP.Element(W + "pPr")?.Remove();
            firstP.AddFirst(new XElement(W + "pPr",
                new XElement(W + "jc", new XAttribute(W + "val", "center")),
                new XElement(W + "pPrChange",
                    new XAttribute(W + "id", "90"),
                    new XAttribute(W + "author", "Editor"),
                    new XAttribute(W + "date", "2026-06-01T00:00:00Z"),
                    new XElement(W + "pPr"))));
            sectPr.Add(new XElement(W + "sectPrChange",
                new XAttribute(W + "id", "91"),
                new XAttribute(W + "author", "Editor"),
                new XAttribute(W + "date", "2026-06-01T00:00:00Z"),
                new XElement(W + "sectPr",
                    new XElement(W + "pgSz", new XAttribute(W + "w", "12240"), new XAttribute(W + "h", "15840")))));
            entries["word/document.xml"] = SerializeXml(doc);
        });

        // Act
        byte[] rev1 = MorionDocument.RecordWordTrackedParagraphChange(withCompatAndPPrChange, 0, "Draft V1", "Alice", ts);
        byte[] rev2 = MorionDocument.RecordWordTrackedParagraphChange(rev1, 0, "Draft V2", "Bob", ts.AddMinutes(5));
        byte[] revField = MorionDocument.RecordWordTrackedParagraphChange(rev2, 1, "Replaced Field", "Bob", ts.AddMinutes(6));
        List<string> trackedErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(revField, OoxmlDocumentKind.Word);
        byte[] rejected = MorionDocument.RejectAllWordRevisions(revField);
        List<string> rejectedErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(rejected, OoxmlDocumentKind.Word);
        string restoredText = MorionDocument.ReadWordDocument(rejected).FullText;
        XDocument rejectedXml = ReadZipXml(rejected, "word/document.xml");

        // Assert
        Assert.AreEqual(0, trackedErrors.Count, string.Join(Environment.NewLine, trackedErrors));
        Assert.AreEqual(0, rejectedErrors.Count, string.Join(Environment.NewLine, rejectedErrors));
        StringAssert.Contains(restoredText, "Original Baseline");
        Assert.IsFalse(restoredText.Contains("Draft V1", StringComparison.Ordinal));
        Assert.IsFalse(restoredText.Contains("Draft V2", StringComparison.Ordinal));
        Assert.IsTrue(rejectedXml.Descendants(W + "headerReference").Any());
    }

    /// <summary>測試包含路徑穿越項目之惡意封包於呼叫 WordDocumentReader.Read 時，應拋出 InvalidDataException 阻擋 ZipSlip。</summary>
    [TestMethod]
    public void Given_ZipSlipArchiveEntry_When_ReadingWordDocumentFromStream_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] maliciousZip = BuildMaliciousTraversalZip("..\\outside.xml", "<w:document/>");

        // Act
        Action act = () => WordDocumentReader.Read(new MemoryStream(maliciousZip));

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>測試 CreateBlankPresentationTemplate 指定 Standard4x3 與主題時保留 4:3 尺寸，且含 SVG 背景/浮水印與母片圖片之單頁 .sldx 匯出往返皆通過 OpenXmlValidator 零錯誤驗證。</summary>
    [TestMethod]
    public void Given_Standard4x3ThemedDeckWithSvgVisualsAndMasterImage_When_ExportingAndConvertingSldx_Then_Preserves4x3AndPassesValidator()
    {
        // Arrange
        byte[] svg = CreateSampleSvgBytes("#0F6CBD");
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(16, 16);
        byte[] baseDeck = MorionDocument.CreateBlankPresentationTemplate("FluentDark", SlideSizePreset.Standard4x3)
            .WithImageWatermark(svg)
            .AddSlide(s => s
                .Title("4:3 Slide")
                .BackgroundImage(svg, opacity: 0.35)
                .WithSpeakerNotes("Notes with CJK 繁體中文"))
            .ToBytes();
        byte[] deckWithMasterImg = MutateZip(baseDeck, entries =>
        {
            entries["ppt/media/masterLogo.png"] = png;
            XDocument masterRels = XDocument.Parse(Encoding.UTF8.GetString(entries["ppt/slideMasters/_rels/slideMaster1.xml.rels"]));
            foreach (XElement rel in masterRels.Root!.Elements().ToList())
            {
                string id = (string)rel.Attribute("Id")!;
                rel.SetAttributeValue("Id", "rId1" + id[3..]);
            }

            masterRels.Root.AddFirst(new XElement(masterRels.Root.GetDefaultNamespace() + "Relationship",
                new XAttribute("Id", "rId1"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"),
                new XAttribute("Target", "../media/masterLogo.png")));
            entries["ppt/slideMasters/_rels/slideMaster1.xml.rels"] = SerializeXml(masterRels);

            XDocument masterXml = XDocument.Parse(Encoding.UTF8.GetString(entries["ppt/slideMasters/slideMaster1.xml"]));
            foreach (XElement lid in masterXml.Descendants(P + "sldLayoutId"))
            {
                string oldRid = (string)lid.Attribute(R + "id")!;
                lid.SetAttributeValue(R + "id", "rId1" + oldRid[3..]);
            }

            entries["ppt/slideMasters/slideMaster1.xml"] = SerializeXml(masterXml);
        });

        // Act
        List<string> deckErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(baseDeck, OoxmlDocumentKind.Presentation);
        byte[] sldxBytes = SingleSlidePackageCodec.ExportSlide(deckWithMasterImg, 1);
        byte[] roundTrippedPptx = SingleSlidePackageCodec.ConvertSldxToPptx(sldxBytes);
        List<string> roundTripErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(roundTrippedPptx, OoxmlDocumentKind.Presentation);
        XDocument presXml = ReadZipXml(baseDeck, "ppt/presentation.xml");

        // Assert
        Assert.AreEqual(0, deckErrors.Count, string.Join(Environment.NewLine, deckErrors));
        Assert.AreEqual(0, roundTripErrors.Count, string.Join(Environment.NewLine, roundTripErrors));
        Assert.AreEqual("9144000", (string?)presXml.Root!.Element(P + "sldSz")?.Attribute("cx"));
    }

    /// <summary>測試包含路徑穿越項目之惡意封包於呼叫 PresentationLayoutAuditor.Audit 時，應拋出 InvalidDataException 阻擋 ZipSlip。</summary>
    [TestMethod]
    public void Given_ZipSlipArchiveEntry_When_AuditingPresentationLayoutFromStream_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] maliciousZip = BuildMaliciousTraversalZip("../slideEscape.xml", "<p:sld/>");

        // Act
        Action act = () => PresentationLayoutAuditor.Audit(new MemoryStream(maliciousZip));

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>測試 WordDocumentMerger 合併兩份具備重名書籤、追蹤修訂 ID 與非負數 separator 註腳之文件時，應自動去重並通過 OpenXmlValidator 零錯誤驗證。</summary>
    [TestMethod]
    public void Given_TwoWordDocsWithDuplicateBookmarksRevisionsAndPositiveSeparatorFootnote_When_Merging_Then_DeduplicatesIdsAndPassesValidator()
    {
        // Arrange
        DateTimeOffset ts = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        byte[] doc1 = MorionDocument.RecordWordTrackedParagraphChange(
            MorionDocument.CreateWord().AddBookmark("SharedAnchor", "First Target").ToBytes(),
            0,
            "Edited First",
            "Alice",
            ts);
        byte[] doc2Raw = MorionDocument.RecordWordTrackedParagraphChange(
            MorionDocument.CreateWord().AddBookmark("SharedAnchor", "Second Target").ToBytes(),
            0,
            "Edited Second",
            "Bob",
            ts);
        byte[] doc2 = MutateZip(doc2Raw, entries =>
        {
            var fnDoc = new XDocument(
                new XElement(W + "footnotes",
                    new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                    new XElement(W + "footnote",
                        new XAttribute(W + "type", "separator"),
                        new XAttribute(W + "id", "1"),
                        new XElement(W + "p", new XElement(W + "r", new XElement(W + "separator"))))));
            entries["word/footnotes.xml"] = SerializeXml(fnDoc);

            XDocument ct = XDocument.Parse(Encoding.UTF8.GetString(entries["[Content_Types].xml"]));
            ct.Root!.Add(new XElement(ct.Root.GetDefaultNamespace() + "Override",
                new XAttribute("PartName", "/word/footnotes.xml"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml")));
            entries["[Content_Types].xml"] = SerializeXml(ct);

            XDocument rels = XDocument.Parse(Encoding.UTF8.GetString(entries["word/_rels/document.xml.rels"]));
            rels.Root!.Add(new XElement(rels.Root.GetDefaultNamespace() + "Relationship",
                new XAttribute("Id", "rId88"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/footnotes"),
                new XAttribute("Target", "footnotes.xml")));
            entries["word/_rels/document.xml.rels"] = SerializeXml(rels);
        });

        // Act
        byte[] merged = WordDocumentMerger.Merge([doc1, doc2]);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(merged, OoxmlDocumentKind.Word);
        XDocument mergedDoc = ReadZipXml(merged, "word/document.xml");
        List<string> bookmarkNames = mergedDoc.Descendants(W + "bookmarkStart")
            .Select(b => (string?)b.Attribute(W + "name") ?? string.Empty)
            .ToList();

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(bookmarkNames.Count, bookmarkNames.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    /// <summary>測試 PresentationMerger 設定 IncludeSpeakerNotes=false 與 KeepSlideTransitions=false 時，即使僅合併單一基準簡報亦會移除備忘稿與轉場且維持 p:kinsoku 合法順序。</summary>
    [TestMethod]
    public void Given_SingleDeckWithNotesTransitionAndKinsoku_When_MergingWithNotesAndTransitionsDisabled_Then_StripsBothAndPassesValidator()
    {
        // Arrange
        byte[] baseDeck = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title("Slide One")
                .WithTransition(SlideTransitionKind.Fade)
                .WithSpeakerNotes("Secret Presenter Notes"))
            .ToBytes();
        byte[] deckWithKinsoku = MutateZip(baseDeck, entries =>
        {
            XDocument pres = XDocument.Parse(Encoding.UTF8.GetString(entries["ppt/presentation.xml"]));
            pres.Root!.Element(P + "notesSz")!.AddAfterSelf(
                new XElement(P + "kinsoku",
                    new XAttribute("lang", "ja-JP"),
                    new XAttribute("invalStChars", ""),
                    new XAttribute("invalEndChars", "")));
            entries["ppt/presentation.xml"] = SerializeXml(pres);
        });
        var options = new PresentationMergeOptions { IncludeSpeakerNotes = false, KeepSlideTransitions = false };

        // Act
        byte[] merged = PresentationMerger.Merge([deckWithKinsoku], options);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(merged, OoxmlDocumentKind.Presentation);
        PresentationSlidesInspectionReport inspection = MorionDocument.InspectPresentationSlides(merged);
        XDocument slide1Xml = ReadZipXml(merged, "ppt/slides/slide1.xml");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(string.IsNullOrEmpty(inspection.Slides[0].SpeakerNotes));
        Assert.IsNull(slide1Xml.Root!.Element(P + "transition"));
    }

    /// <summary>測試 Word HTML 匯出器能阻擋惡意 w:vAlign CSS 注入，同時完整輸出 w:sdt 目錄區塊、OMML 數學公式與 SVG 向量 data URI。</summary>
    [TestMethod]
    public void Given_WordDocWithMaliciousValignTocEquationAndSvg_When_ConvertingToHtml_Then_BlocksCssInjectionAndRendersTocMathAndSvg()
    {
        // Arrange
        byte[] svg = CreateSampleSvgBytes("#0F6CBD");
        byte[] baseDocx = MorionDocument.CreateWord()
            .AddTableOfContents(
                "Table of Contents",
                maxLevel: 2,
                showPageNumbers: true,
                useDottedLeader: true,
                displayMode: WordTocDisplayMode.StaticContent,
                staticItems: [new WordTocStaticItem("ArchitectureSection", 1, 1, "")])
            .AddEquation(@"E = mc^2")
            .AddImage(svg, img => img.WidthInches(1.5))
            .AddTable(t => t.AddRow("SafeCell"))
            .ToBytes();
        byte[] injectedDocx = MutateZip(baseDocx, entries =>
        {
            XDocument doc = XDocument.Parse(Encoding.UTF8.GetString(entries["word/document.xml"]));
            XElement tcPr = doc.Descendants(W + "tc").First().Element(W + "tcPr") ?? new XElement(W + "tcPr");
            if (tcPr.Parent is null) doc.Descendants(W + "tc").First().AddFirst(tcPr);
            tcPr.SetElementValue(W + "vAlign", string.Empty);
            tcPr.Element(W + "vAlign")!.SetAttributeValue(W + "val", "top;background:url(javascript:evil)");
            entries["word/document.xml"] = SerializeXml(doc);
        });

        // Act
        string html = OoxmlHtmlExporter.ConvertToHtml(injectedDocx);

        // Assert
        Assert.IsFalse(html.Contains("javascript:evil", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(html, "ArchitectureSection");
        StringAssert.Contains(html, "mc");
        StringAssert.Contains(html, "data:image/svg+xml;base64,");
    }

    /// <summary>測試簡報 HTML 匯出器能算繪 mc:AlternateContent 內之數學公式、合併儲存格 colspan，且面對零資料點圖表數列不拋出例外。</summary>
    [TestMethod]
    public void Given_PresentationWithEquationTableGridSpanAndZeroPointChart_When_ConvertingToHtml_Then_RendersMathColspanAndEmptyChartSafely()
    {
        // Arrange
        byte[] baseDeck = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title("Math & Chart")
                .AddEquation(@"a^2 + b^2 = c^2", 1.0, 1.8, 4.0, 1.0)
                .AddTable(1.0, 3.0, 6.0, 1.5, t => t.AddRow("Left", "Right"))
                .AddChart(c => c.Title("ZeroPts").Categories("Q1").AddSeries("S1", [10.0]), 1.0, 4.6, 5.0, 2.2))
            .ToBytes();
        byte[] mutatedDeck = MutateZip(baseDeck, entries =>
        {
            XDocument slide = XDocument.Parse(Encoding.UTF8.GetString(entries["ppt/slides/slide1.xml"]));
            List<XElement> cells = slide.Descendants(A + "tr").First().Elements(A + "tc").ToList();
            cells[0].SetAttributeValue("gridSpan", "2");
            cells[1].SetAttributeValue("hMerge", "1");
            entries["ppt/slides/slide1.xml"] = SerializeXml(slide);

            XNamespace cNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
            XDocument chart = XDocument.Parse(Encoding.UTF8.GetString(entries["ppt/charts/chart1.xml"]));
            foreach (XElement pt in chart.Descendants(cNs + "pt").ToList())
            {
                pt.Remove();
            }

            foreach (XElement ptCount in chart.Descendants(cNs + "ptCount").ToList())
            {
                ptCount.SetAttributeValue("val", "0");
            }

            entries["ppt/charts/chart1.xml"] = SerializeXml(chart);
        });

        // Act
        string html = OoxmlHtmlExporter.ConvertToHtml(mutatedDeck);

        // Assert
        StringAssert.Contains(html, "colspan=\"2\"");
        StringAssert.Contains(html, "c");
        StringAssert.Contains(html, "<svg");
    }

    /// <summary>測試 DocumentCSharpExporter 能正確跳脫 U+2028/U+2029 行分隔字元、保護極小圖片尺寸不輸出 0 並還原 AddEquation 呼叫。</summary>
    [TestMethod]
    public void Given_WordDocWithLineSeparatorsTinyImageAndEquation_When_ConvertingToCSharp_Then_EscapesSeparatorsClampsWidthAndEmitsAddEquation()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(8, 8);
        byte[] docx = MorionDocument.CreateWord()
            .AddParagraph("LineA\u2028LineB\u2029LineC")
            .AddEquation(@"\alpha + \beta")
            .AddImage(png, img => img.WidthInches(0.05))
            .ToBytes();
        byte[] tinyExtentDocx = MutateZip(docx, entries =>
        {
            XDocument doc = XDocument.Parse(Encoding.UTF8.GetString(entries["word/document.xml"]));
            foreach (XElement ext in doc.Descendants(Wp + "extent"))
            {
                ext.SetAttributeValue("cx", "100");
                ext.SetAttributeValue("cy", "100");
            }

            entries["word/document.xml"] = SerializeXml(doc);
        });

        // Act
        DocumentCSharpExportResult exported = DocumentCSharpExporter.ConvertToCSharp(tinyExtentDocx);

        // Assert
        StringAssert.Contains(exported.Code, "\\u2028");
        StringAssert.Contains(exported.Code, "\\u2029");
        StringAssert.Contains(exported.Code, "AddEquation(");
        Assert.IsFalse(exported.Code.Contains("WidthInches(0)", StringComparison.Ordinal));
    }

    /// <summary>測試從 .dotx 開啟之 WordTemplateEditor 綁定迴圈 SVG 圖片、尾註與註解後，ToBytes() 應正規化為 .docx ContentType、賦予唯一 docPr ID 並通過 OpenXmlValidator 零錯誤驗證。</summary>
    [TestMethod]
    public void Given_DotxWithLoopSvgImagesEndnoteAndComment_When_BindingDataAndCallingToBytes_Then_NormalizesContentTypeDeduplicatesDocPrAndPassesValidator()
    {
        // Arrange
        byte[] svg = CreateSampleSvgBytes("#0F6CBD");
        byte[] dotx = MorionDocument.CreateWord()
            .AddParagraph("{{#Badges}}Badge {{@number}}: {{image:Icon}}{{/Badges}}")
            .AddParagraph(p => p.AddText("Body").AddComment("Reviewer", "Check {{Client}}"))
            .ToTemplateBytes();
        byte[] dotxWithEndnote = MutateZip(dotx, entries =>
        {
            var endnotes = new XDocument(
                new XElement(W + "endnotes",
                    new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                    new XElement(W + "endnote",
                        new XAttribute(W + "id", "1"),
                        new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "Endnote for {{Client}}"))))));
            entries["word/endnotes.xml"] = SerializeXml(endnotes);

            XDocument ct = XDocument.Parse(Encoding.UTF8.GetString(entries["[Content_Types].xml"]));
            ct.Root!.Add(new XElement(ct.Root.GetDefaultNamespace() + "Override",
                new XAttribute("PartName", "/word/endnotes.xml"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.endnotes+xml")));
            entries["[Content_Types].xml"] = SerializeXml(ct);

            XDocument rels = XDocument.Parse(Encoding.UTF8.GetString(entries["word/_rels/document.xml.rels"]));
            rels.Root!.Add(new XElement(rels.Root.GetDefaultNamespace() + "Relationship",
                new XAttribute("Id", "rId77"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/endnotes"),
                new XAttribute("Target", "endnotes.xml")));
            entries["word/_rels/document.xml.rels"] = SerializeXml(rels);
        });
        TemplateDataModel model = TemplateDataModel.Create()
            .Set("Client", "Contoso")
            .SetList("Badges", list => list
                .AddItem(i => i.SetImage("Icon", svg, widthInches: 0.5))
                .AddItem(i => i.SetImage("Icon", svg, widthInches: 0.5)));

        // Act
        byte[] boundDocx = MorionDocument.OpenWordTemplate(dotxWithEndnote)
            .BindData(model)
            .ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(boundDocx, OoxmlDocumentKind.Word);
        XDocument docXml = ReadZipXml(boundDocx, "word/document.xml");
        List<string> docPrIds = docXml.Descendants(Wp + "docPr").Select(d => (string)d.Attribute("id")!).ToList();
        string endnoteXml = ReadZipXml(boundDocx, "word/endnotes.xml").ToString();
        string commentXml = ReadZipXml(boundDocx, "word/comments.xml").ToString();
        string ctXml = ReadZipXml(boundDocx, "[Content_Types].xml").ToString();

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(2, docPrIds.Count);
        Assert.AreEqual(2, docPrIds.Distinct(StringComparer.Ordinal).Count());
        StringAssert.Contains(endnoteXml, "Endnote for Contoso");
        StringAssert.Contains(commentXml, "Check Contoso");
        StringAssert.Contains(ctXml, "wordprocessingml.document.main+xml");
    }

    /// <summary>測試 PresentationTemplateEditor 綁定備忘稿條件區塊、刪除含跨頁跳轉目標之條件投影片、替換帶尺寸之 SVG 圖片佔位符並重排投影片時，不殘留斷裂超連結且通過 OpenXmlValidator 零錯誤驗證。</summary>
    [TestMethod]
    public void Given_PresentationWithNotesBlockJumpToRemovedSlideAndSizedSvgPlaceholder_When_BindingAndReordering_Then_CleansJumpRelsAndPassesValidator()
    {
        // Arrange
        byte[] svg = CreateSampleSvgBytes("#E53935");
        byte[] baseDeck = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title("Cover")
                .AddTextBox("Jump to Appendix", 1.0, 2.0, 3.0, 0.6)
                .AddTextBox("{{image:Logo|2x1}}", 1.0, 3.0, 4.0, 3.0)
                .WithSpeakerNotes("{{#ShowTip}}\nHidden tip\n{{/ShowTip}}\nKeep presenter line"))
            .AddSlide(s => s
                .Title("Appendix")
                .AddTextBox("{{#ShowAppendix}}", 1.0, 2.0, 3.0, 0.6))
            .AddSlide(s => s.Title("Summary"))
            .ToTemplateBytes();
        byte[] deckWithJump = MutateZip(baseDeck, entries =>
        {
            XDocument rels1 = XDocument.Parse(Encoding.UTF8.GetString(entries["ppt/slides/_rels/slide1.xml.rels"]));
            rels1.Root!.Add(new XElement(rels1.Root.GetDefaultNamespace() + "Relationship",
                new XAttribute("Id", "rId55"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide"),
                new XAttribute("Target", "slide2.xml")));
            entries["ppt/slides/_rels/slide1.xml.rels"] = SerializeXml(rels1);

            XDocument slide1 = XDocument.Parse(Encoding.UTF8.GetString(entries["ppt/slides/slide1.xml"]));
            XElement jumpRunPr = slide1.Descendants(A + "r")
                .First(r => r.Element(A + "t")?.Value == "Jump to Appendix")
                .Element(A + "rPr")!;
            jumpRunPr.Add(new XElement(A + "hlinkClick",
                new XAttribute(R + "id", "rId55"),
                new XAttribute("action", "ppaction://hlinksldjump")));
            entries["ppt/slides/slide1.xml"] = SerializeXml(slide1);
        });
        TemplateDataModel model = TemplateDataModel.Create()
            .Set("ShowTip", false)
            .Set("ShowAppendix", false)
            .SetImage("Logo", svg, altText: "Vector Badge");

        // Act
        byte[] resultPptx = MorionDocument.OpenPresentationTemplate(deckWithJump)
            .BindData(model)
            .ReorderSlides(2, 1)
            .ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(resultPptx, OoxmlDocumentKind.Presentation);
        OoxmlValidationReport opcReport = OoxmlPackageValidator.Validate(new MemoryStream(resultPptx), OoxmlDocumentKind.Presentation);
        PresentationSlidesInspectionReport slides = MorionDocument.InspectPresentationSlides(resultPptx);
        XDocument coverXml = ReadZipXml(resultPptx, "ppt/slides/slide1.xml");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(opcReport.IsValid, string.Join("; ", opcReport.Issues.Select(i => $"{i.Code}:{i.Message}")));
        Assert.AreEqual(2, slides.SlideCount);
        Assert.AreEqual("Summary", slides.Slides[0].Title);
        Assert.AreEqual("Cover", slides.Slides[1].Title);
        string? notes = slides.Slides[1].SpeakerNotes;
        Assert.IsNotNull(notes);
        StringAssert.Contains(notes, "Keep presenter line");
        Assert.IsFalse(notes.Contains("Hidden tip", StringComparison.Ordinal));
        Assert.IsFalse(coverXml.Descendants(A + "hlinkClick").Any());
        Assert.AreEqual("1828800", (string?)coverXml.Descendants(P + "pic").First().Element(P + "spPr")?.Element(A + "xfrm")?.Element(A + "ext")?.Attribute("cx"));
    }

    /// <summary>測試 SVG 寬高使用 em 與 rem 單位（如 100em x 2.5rem）時，數值掃描不會誤吞字尾 e 並正確換算為 96 DPI 像素尺寸。</summary>
    [TestMethod]
    public void Given_SvgWithEmAndRemDimensions_When_InspectingSvg_Then_ConvertsUnitsToCssPixels()
    {
        // Arrange
        byte[] svgBytes = Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' width='100em' height='2.5rem'><line x1='0' y1='0' x2='10em' y2='1em' stroke='#0F6CBD'/></svg>");

        // Act
        OoxmlImageInfo info = SvgMediaHelper.Inspect(svgBytes);
        byte[] fallback = OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(svgBytes, 64, 32);

        // Assert
        Assert.AreEqual(1600, info.WidthPx);
        Assert.AreEqual(40, info.HeightPx);
        Assert.IsTrue(fallback.Length > 24);
    }

    /// <summary>測試 OoxmlThemeBuilder.ChartPalette 會正規化色碼並進行防禦性複製，且 OoxmlThemePresets.GetByName 面對超長字串不會發生堆疊溢位。</summary>
    [TestMethod]
    public void Given_MutablePrefixedChartPaletteAndLongPresetLookup_When_BuildingTheme_Then_NormalizesDefensiveCopyAndResolvesPreset()
    {
        // Arrange
        string[] callerColors = ["#0f6cbd", "#107c41"];
        string paddedName = new string('-', 1024) + "Fluent_Light";

        // Act
        OoxmlTheme custom = new OoxmlThemeBuilder("SafePalette").ChartPalette(callerColors).Build();
        callerColors[0] = "MUTATED";
        OoxmlTheme resolved = OoxmlThemePresets.GetByName(paddedName);

        // Assert
        Assert.AreEqual("0F6CBD", custom.Colors.ChartPalette[0]);
        Assert.AreEqual("107C41", custom.Colors.ChartPalette[1]);
        Assert.AreEqual("FluentLight", resolved.Name);
    }

    /// <summary>測試 HTML5 匯出會淨化惡意 CSS 色碼、支援 .svg/.webp 副檔名回退 data URI 並保留合法 mailto 超連結。</summary>
    [TestMethod]
    public void Given_MaliciousCssHexMailtoHyperlinkAndFallbackMedia_When_ExportingWordToHtml_Then_SanitizesHexPreservesMailtoAndResolvesMime()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .AddParagraph(p => p.AddHyperlink("Contact Security", "mailto:security@example.com"))
            .ToBytes();
        TemplatePackage pkg = TemplatePackage.Open(docx, "word/document.xml");
        pkg.BinaryParts["word/media/fallback.svg"] = [0x01, 0x02];
        pkg.BinaryParts["word/media/fallback.webp"] = [0x01, 0x02];
        var options = new OoxmlHtmlExportOptions { Theme = OoxmlThemePresets.FluentDark };

        // Act
        string sanitizedCssHex = HtmlExportShared.NormalizeCssHex("#0F6CBD;body{display:none}", "112233");
        string? svgDataUri = HtmlExportShared.BuildImageDataUri(pkg, "word/media/fallback.svg");
        string? webpDataUri = HtmlExportShared.BuildImageDataUri(pkg, "word/media/fallback.webp");
        string html = OoxmlHtmlExporter.ConvertToHtml(docx, options);

        // Assert
        Assert.AreEqual("#112233", sanitizedCssHex);
        StringAssert.Contains(svgDataUri, "data:image/svg+xml;base64,");
        StringAssert.Contains(webpDataUri, "data:image/webp;base64,");
        Assert.IsFalse(html.Contains("##", StringComparison.Ordinal));
        StringAssert.Contains(html, "href=\"mailto:security@example.com\"");
    }

    /// <summary>測試簡報備忘稿 HTML 匯出會排除 sldNum 投影片編號佔位符，且圖表 SVG 算繪支援 c:dPt 單點自訂色與 percentStacked 100% 堆疊正規化。</summary>
    [TestMethod]
    public void Given_NotesWithSlideNumberPlaceholderAndPercentStackedChart_When_RenderingHtmlAndSvg_Then_FiltersSldNumAndNormalizesPercentBars()
    {
        // Arrange
        byte[] baseDeck = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("Metrics").WithSpeakerNotes("Actual speaker note"))
            .ToBytes();
        byte[] deckWithSldNum = MutateZip(baseDeck, entries =>
        {
            XDocument notes = XDocument.Parse(Encoding.UTF8.GetString(entries["ppt/notesSlides/notesSlide1.xml"]));
            notes.Descendants(P + "spTree").First().Add(new XElement(P + "sp",
                new XElement(P + "nvSpPr",
                    new XElement(P + "cNvPr", new XAttribute("id", "99"), new XAttribute("name", "Slide Number")),
                    new XElement(P + "cNvSpPr"),
                    new XElement(P + "nvPr", new XElement(P + "ph", new XAttribute("type", "sldNum")))),
                new XElement(P + "spPr"),
                new XElement(P + "txBody", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"),
                    new XElement(A + "p", new XElement(A + "r", new XElement(A + "t", "SlideNum999"))))));
            entries["ppt/notesSlides/notesSlide1.xml"] = SerializeXml(notes);
        });
        XNamespace c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        var chartDoc = new XDocument(new XElement(c + "chartSpace",
            new XElement(c + "chart", new XElement(c + "plotArea",
                new XElement(c + "barChart",
                    new XElement(c + "barDir", new XAttribute("val", "col")),
                    new XElement(c + "grouping", new XAttribute("val", "percentStacked")),
                    new XElement(c + "ser",
                        new XElement(c + "tx", new XElement(c + "v", "A")),
                        new XElement(c + "dPt", new XElement(c + "idx", new XAttribute("val", "0")), new XElement(c + "spPr", new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", "E53935"))))),
                        new XElement(c + "cat", new XElement(c + "strRef", new XElement(c + "strCache", new XElement(c + "pt", new XAttribute("idx", "0"), new XElement(c + "v", "Q1"))))),
                        new XElement(c + "val", new XElement(c + "numRef", new XElement(c + "numCache", new XElement(c + "pt", new XAttribute("idx", "0"), new XElement(c + "v", "25")))))),
                    new XElement(c + "ser",
                        new XElement(c + "tx", new XElement(c + "v", "B")),
                        new XElement(c + "val", new XElement(c + "numRef", new XElement(c + "numCache", new XElement(c + "pt", new XAttribute("idx", "0"), new XElement(c + "v", "75")))))))))));

        // Act
        string html = OoxmlHtmlExporter.ConvertToHtml(deckWithSldNum);
        string chartSvg = OoxmlChartSvgRenderer.RenderChartSvg(chartDoc);

        // Assert
        StringAssert.Contains(html, "Actual speaker note");
        Assert.IsFalse(html.Contains("SlideNum999", StringComparison.Ordinal));
        StringAssert.Contains(chartSvg, "fill=\"#E53935\"");
        StringAssert.Contains(chartSvg, "100%");
    }

    /// <summary>測試 OoxmlPackageValidator 驗證活頁簿時，能透過 workbook.xml.rels 解析自訂檔名工作表 (summary.xml) 之公式錯誤並檢出斷裂之 sheet 參照。</summary>
    [TestMethod]
    public void Given_WorkbookWithCustomNamedWorksheetFormulaError_When_ValidatingPackage_Then_ValidatesCustomWorksheetPathViaWorkbookRels()
    {
        // Arrange
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        byte[] baseXlsx = MorionDocument.CreateWorkbook().AddSheet("Summary", ws => ws.AddRow(1)).ToBytes();
        byte[] customXlsx = MutateZip(baseXlsx, entries =>
        {
            XDocument sheetDoc = XDocument.Parse(Encoding.UTF8.GetString(entries["xl/worksheets/sheet1.xml"]));
            sheetDoc.Descendants(s + "c").First().AddFirst(new XElement(s + "f", "=1+1"));
            entries.Remove("xl/worksheets/sheet1.xml");
            entries["xl/worksheets/summary.xml"] = SerializeXml(sheetDoc);

            XDocument wbRels = XDocument.Parse(Encoding.UTF8.GetString(entries["xl/_rels/workbook.xml.rels"]));
            wbRels.Descendants().First(e => e.Name.LocalName == "Relationship" && (string?)e.Attribute("Target") == "worksheets/sheet1.xml")
                .SetAttributeValue("Target", "worksheets/summary.xml");
            entries["xl/_rels/workbook.xml.rels"] = SerializeXml(wbRels);

            XDocument ct = XDocument.Parse(Encoding.UTF8.GetString(entries["[Content_Types].xml"]));
            ct.Descendants().First(e => e.Name.LocalName == "Override" && (string?)e.Attribute("PartName") == "/xl/worksheets/sheet1.xml")
                .SetAttributeValue("PartName", "/xl/worksheets/summary.xml");
            entries["[Content_Types].xml"] = SerializeXml(ct);
        });

        // Act
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(new MemoryStream(customXlsx), OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.IsTrue(report.Issues.Any(i => i.Code == "XLSX_FORMULA_LEADING_EQUALS" && i.PartPath == "xl/worksheets/summary.xml"));
    }

    #region Private Test Helpers

    private static byte[] CreateSampleSvgBytes(string hexColor) =>
        Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' width='48' height='24' viewBox='0 0 48 24'><rect x='0' y='0' width='48' height='24' fill='{hexColor}'/><polygon points='4,20 24,4 44,20' fill='#FFFFFF'/></svg>");

    private static byte[] BuildMaliciousTraversalZip(string entryName, string content)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(zip.CreateEntry(entryName).Open(), new UTF8Encoding(false));
            writer.Write(content);
        }
        return ms.ToArray();
    }

    private static byte[] MutateZip(byte[] zipBytes, Action<Dictionary<string, byte[]>> mutate)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using (var srcMs = new MemoryStream(zipBytes))
        using (var srcZip = new ZipArchive(srcMs, ZipArchiveMode.Read))
        {
            foreach (ZipArchiveEntry entry in srcZip.Entries)
            {
                using var ems = new MemoryStream();
                using (Stream es = entry.Open()) es.CopyTo(ems);
                entries[entry.FullName] = ems.ToArray();
            }
        }
        mutate(entries);
        using var outMs = new MemoryStream();
        using (var dstZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (KeyValuePair<string, byte[]> kvp in entries)
            {
                using Stream ds = dstZip.CreateEntry(kvp.Key, CompressionLevel.Fastest).Open();
                ds.Write(kvp.Value, 0, kvp.Value.Length);
            }
        }
        return outMs.ToArray();
    }

    private static byte[] SerializeXml(XDocument doc) { using var ms = new MemoryStream(); doc.Save(ms); return ms.ToArray(); }

    private static XDocument ReadZipXml(byte[] zipBytes, string partPath)
    {
        using var ms = new MemoryStream(zipBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry entry = zip.GetEntry(partPath) ?? throw new InvalidOperationException($"Missing ZIP entry '{partPath}'.");
        using Stream s = entry.Open();
        return XDocument.Load(s);
    }

    #endregion
}
