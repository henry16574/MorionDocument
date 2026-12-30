using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Diagrams;
using Morion.Document.Equations;
using Morion.Document.Export;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Wordprocessing.StandaloneTests;

/// <summary>
/// 驗證 Cycle 1 深度稽核所發現之 OoxmlCommon 與 Wordprocessing 隱藏缺陷修復與回歸防禦。
/// </summary>
[TestClass]
public sealed class WordprocessingAuditCycle1Tests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace M = OmmlXmlCodec.M;

    /// <summary>
    /// 驗證當 UTF-8 寫入緩衝區於多部件寫入過程發生擴容且觸發空白 pPr/rPr 回退時，不會損壞 XML 或洩漏殘留 ArrayPool 位元組。
    /// </summary>
    [TestMethod]
    public void Given_WordDocumentExceedingInitialUtf8ArenaWithCoreProps_When_BuiltAndRead_Then_ProducesValidXmlWithoutCorruption()
    {
        // Arrange
        WordDocumentBuilder builder = MorionWord.Create()
            .WithMetadata(m => m
                .Title("UTF-8 Arena Rewind Stress Test")
                .Author("Audit Suite")
                .Subject("Verify CurrentPartLength RewindPartTo invariant across Grow()"));

        const int paragraphCount = 450;
        for (int i = 0; i < paragraphCount; i++)
        {
            // Plain paragraphs have empty <w:pPr> and <w:rPr>, forcing RewindPartTo across 16 KiB buffer growth boundaries.
            builder.AddParagraph($"Paragraph {i:D4}: plain run payload crossing pooled buffer growth boundary.");
        }

        // Act
        byte[] docx = builder.ToBytes();
        WordReadDocument readDoc = MorionWord.Read(docx);

        // Assert
        Assert.AreEqual(paragraphCount, readDoc.Paragraphs.Count);
        Assert.AreEqual("Paragraph 0000: plain run payload crossing pooled buffer growth boundary.", readDoc.Paragraphs[0].Text);
        Assert.AreEqual($"Paragraph {paragraphCount - 1:D4}: plain run payload crossing pooled buffer growth boundary.", readDoc.Paragraphs[^1].Text);
    }

    /// <summary>
    /// 驗證以點開頭之隱藏檔名帶有巨集副檔名（如 .hidden.docm）時，仍會被嚴格判定並拒絕。
    /// </summary>
    [TestMethod]
    public void Given_DotfileWithMacroExtension_When_CheckingMacroGuard_Then_DetectsAndThrowsNotSupportedException()
    {
        // Arrange
        const string dotfileMacro = ".hidden.docm";

        // Act
        bool isMacro = OoxmlFormatCatalog.IsMacroEnabledExtension(dotfileMacro);
        Action act = () => OoxmlFormatCatalog.ThrowIfMacroEnabled(dotfileMacro);

        // Assert
        Assert.IsTrue(isMacro);
        Assert.ThrowsException<NotSupportedException>(act);
    }

    /// <summary>
    /// 驗證以點開頭之隱藏檔名帶有合法非巨集副檔名（如 .draft.docx）時，能正確辨識為 Docx 格式。
    /// </summary>
    [TestMethod]
    public void Given_DotfileWithDocxExtension_When_DetectingFormat_Then_ReturnsDocx()
    {
        // Arrange
        const string dotfileDocx = ".draft.docx";

        // Act
        OoxmlPackageFormat? detected = OoxmlFormatCatalog.DetectFormatFromExtension(dotfileDocx);

        // Assert
        Assert.AreEqual(OoxmlPackageFormat.Docx, detected);
    }

    /// <summary>
    /// 驗證 WordReadParagraph 對於超出標準範圍之 TextAlignment 與 HeadingLevel 列舉/整數值能無損保存。
    /// </summary>
    [TestMethod]
    public void Given_OutOfRangeAlignmentAndHeadingLevel_When_ConstructingWordReadParagraph_Then_PreservesExactValues()
    {
        // Arrange
        var oobAlign = (TextAlignment)7;
        var negAlign = (TextAlignment)(-1);

        // Act
        var p1 = new WordReadParagraph("A", styleId: null, headingLevel: 42, alignment: oobAlign, runs: []);
        var p2 = new WordReadParagraph("B", styleId: null, headingLevel: -3, alignment: negAlign, runs: []);

        // Assert
        Assert.AreEqual(42, p1.HeadingLevel);
        Assert.AreEqual(oobAlign, p1.Alignment);
        Assert.AreEqual(-3, p2.HeadingLevel);
        Assert.AreEqual(negAlign, p2.Alignment);
    }

    /// <summary>
    /// 驗證 WordReadRun 使用獨立旗標位元追蹤 FontSizePt，使 null 與明確值（含 NaN）互不混淆。
    /// </summary>
    [TestMethod]
    public void Given_ExplicitNaNAndNullFontSize_When_ConstructingWordReadRun_Then_PreservesHasValueDistinction()
    {
        // Arrange
        double? nanSize = double.NaN;
        double? nullSize = null;

        // Act
        var nanRun = new WordReadRun("NaN", fontSizePt: nanSize);
        var nullRun = new WordReadRun("Null", fontSizePt: nullSize);

        // Assert
        Assert.IsTrue(nanRun.FontSizePt.HasValue);
        Assert.IsTrue(double.IsNaN(nanRun.FontSizePt.Value));
        Assert.IsFalse(nullRun.FontSizePt.HasValue);
    }

    /// <summary>
    /// 驗證 Heading1 樣式搭配明確 outlineLvl=9（ECMA-376 本文）時，讀取器與 HTML 轉換器皆不誤判為標題。
    /// </summary>
    [TestMethod]
    public void Given_Heading1ParagraphWithOutlineLevel9_When_ReadAndExportedToHtml_Then_TreatsAsBodyText()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create().AddHeading("Original Heading", 1).ToBytes();
        byte[] patchedDocx = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement pPr = doc.Descendants(W + "pPr").First();
            pPr.Element(W + "outlineLvl")?.Remove();
            pPr.Add(new XElement(W + "outlineLvl", new XAttribute(W + "val", "9")));
        });

        // Act
        WordReadDocument readDoc = MorionWord.Read(patchedDocx);
        string html = MorionWord.ConvertToHtml(patchedDocx);

        // Assert
        Assert.IsNull(readDoc.Paragraphs[0].HeadingLevel);
        Assert.IsFalse(html.Contains("<h1", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains("<h4", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(html, "Original Heading");
    }

    /// <summary>
    /// 驗證單一 w:r 同時包含 w:t、w:br 與 w:endnoteReference 時，HTML 轉換器保留所有文字並輸出尾註連結。
    /// </summary>
    [TestMethod]
    public void Given_RunContainingInterleavedTextBreakAndEndnoteRef_When_ConvertedToHtml_Then_PreservesAllContent()
    {
        // Arrange
        byte[] baseDocx = MorionWord.Create().AddParagraph("Placeholder").ToBytes();
        byte[] patchedDocx = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement r = doc.Descendants(W + "r").First();
            r.RemoveNodes();
            r.Add(
                new XElement(W + "t", "First line"),
                new XElement(W + "br"),
                new XElement(W + "t", "Second line"),
                new XElement(W + "endnoteReference", new XAttribute(W + "id", "2")));
        });

        // Act
        string html = MorionWord.ConvertToHtml(patchedDocx, new OoxmlHtmlExportOptions { IncludeCommentsAndFootnotes = true });

        // Assert
        StringAssert.Contains(html, "First line");
        StringAssert.Contains(html, "<br />");
        StringAssert.Contains(html, "Second line");
        StringAssert.Contains(html, "#en-2");
    }

    /// <summary>
    /// 驗證 WordTableBuilder.WidthPercent 傳入 NaN 時應立即拋出 ArgumentOutOfRangeException，避免寫出無效負數寬度。
    /// </summary>
    [TestMethod]
    public void Given_NaNWidthPercent_When_ConfiguringWordTableBuilder_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var table = new WordTableBuilder();

        // Act
        Action act = () => table.WidthPercent(double.NaN);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證 Word 範本包含空白區段標籤（{{ #Items }}）與空白圖片標籤（{{ image:Logo }}）時，皆能正確展開與插入圖片。
    /// </summary>
    [TestMethod]
    public void Given_WordTemplateWithSpacedSectionAndImageTags_When_Bound_Then_RendersSectionAndImage()
    {
        // Arrange
        byte[] tinyPng =
        [
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
            0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
            0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
            0x89, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x44, 0x41,
            0x54, 0x78, 0x9C, 0x63, 0x60, 0x90, 0xC8, 0xF8,
            0x0F, 0x00, 0x02, 0x88, 0x01, 0x80, 0x71, 0x26,
            0x98, 0x4B, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45,
            0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82
        ];

        byte[] templateBytes = MorionWord.Create()
            .AddParagraph("{{ #Items }}")
            .AddParagraph("Item: {{ Name }}")
            .AddParagraph("{{ /Items }}")
            .AddParagraph("Logo: {{ image:Logo }}")
            .ToBytes();

        var data = TemplateDataModel.Create()
            .SetList("Items", [TemplateDataModel.Create().Set("Name", "Alpha")])
            .SetImage("Logo", tinyPng, widthInches: 1.0, heightInches: 1.0);

        // Act
        byte[] boundBytes = WordTemplateEditor.Open(templateBytes).BindData(data).ToBytes();
        WordReadDocument readDoc = MorionWord.Read(boundBytes);

        // Assert
        Assert.IsTrue(readDoc.Paragraphs.Any(p => p.Text.Contains("Item: Alpha", StringComparison.Ordinal)));
        Assert.IsTrue(readDoc.Images.Count >= 1);
    }

    /// <summary>
    /// 驗證 OMML 解碼器正確尊重 w:b/w:i/m:nor 之 val="0"、m:nary 之 subHide/supHide，以及自訂矩陣定界符號。
    /// </summary>
    [TestMethod]
    public void Given_OmmlWithFalseToggleFlagsHiddenNaryLimitsAndCustomMatrixDelimiters_When_Decoded_Then_PreservesExactAst()
    {
        // Arrange
        XElement oMath = new(M + "oMath",
            new XElement(M + "r",
                new XElement(M + "rPr", new XElement(M + "nor", new XAttribute(M + "val", "0"))),
                new XElement(W + "rPr",
                    new XElement(W + "b", new XAttribute(W + "val", "0")),
                    new XElement(W + "i", new XAttribute(W + "val", "0"))),
                new XElement(M + "t", "x")),
            new XElement(M + "nary",
                new XElement(M + "naryPr",
                    new XElement(M + "chr", new XAttribute(M + "val", "\u2211")),
                    new XElement(M + "subHide", new XAttribute(M + "val", "1")),
                    new XElement(M + "supHide", new XAttribute(M + "val", "1"))),
                new XElement(M + "sub", new XElement(M + "r", new XElement(M + "t", "i"))),
                new XElement(M + "sup", new XElement(M + "r", new XElement(M + "t", "n"))),
                new XElement(M + "e", new XElement(M + "r", new XElement(M + "t", "k")))),
            new XElement(M + "d",
                new XElement(M + "dPr",
                    new XElement(M + "begChr", new XAttribute(M + "val", "\u27E8")),
                    new XElement(M + "endChr", new XAttribute(M + "val", "\u27E9"))),
                new XElement(M + "e",
                    new XElement(M + "m",
                        new XElement(M + "mr",
                            new XElement(M + "e", new XElement(M + "r", new XElement(M + "t", "1"))))))));

        // Act
        MathNode decoded = OmmlXmlCodec.FromOmmlElement(oMath);

        // Assert
        var row = (MathRowNode)decoded;
        var token = (MathTokenNode)row.Children[0];
        var nary = (MathNaryNode)row.Children[1];
        var delim = (MathDelimiterNode)row.Children[2];
        Assert.IsFalse(token.IsBold);
        Assert.IsFalse(token.IsItalic);
        Assert.AreEqual(MathTokenKind.Identifier, token.Kind);
        Assert.IsNull(nary.LowerLimit);
        Assert.IsNull(nary.UpperLimit);
        Assert.AreEqual("\u27E8", delim.OpenSymbol);
        Assert.AreEqual("\u27E9", delim.CloseSymbol);
    }

    /// <summary>
    /// 驗證 OMML 編碼器在 FontSizePt 為 PositiveInfinity 時回退至有限預設字級，避免產生 int.MinValue 屬性。
    /// </summary>
    [TestMethod]
    public void Given_InfiniteFontSizeOption_When_EncodingOmml_Then_EmitsFinitePositiveSizeAttributes()
    {
        // Arrange
        var node = new MathTokenNode("x", MathTokenKind.Identifier);
        var opts = new MathEquationOptions(FontSizePt: double.PositiveInfinity);

        // Act
        XElement wordOmml = OmmlXmlCodec.ToOmmlElement(node, MathDisplayMode.Display, opts);
        XElement pptOmml = OmmlXmlCodec.ToPresentationAlternateContent(node, fontSizePt: double.PositiveInfinity);

        // Assert
        string? wordSz = wordOmml.Descendants(W + "sz").FirstOrDefault()?.Attribute(W + "val")?.Value;
        string? pptSz = pptOmml.Descendants().FirstOrDefault(e => e.Name.LocalName == "rPr")?.Attribute("sz")?.Value;
        Assert.AreEqual("28", wordSz);
        Assert.AreEqual("1800", pptSz);
    }

    /// <summary>
    /// 驗證關係目標包含逾越套件根目錄之 .. 路徑遍歷時，OoxmlPackageValidator 會回報 REL_PATH_TRAVERSAL 錯誤。
    /// </summary>
    [TestMethod]
    public void Given_RelationshipTargetEscapingPackageRoot_When_Validated_Then_ReportsRelPathTraversalError()
    {
        // Arrange
        byte[] docx = MorionWord.Create().AddParagraph("Traversal test").ToBytes();
        byte[] poisoned = PatchZipXmlEntry(docx, "word/_rels/document.xml.rels", relsDoc =>
        {
            XNamespace relNs = relsDoc.Root!.Name.Namespace;
            relsDoc.Root.Add(new XElement(relNs + "Relationship",
                new XAttribute("Id", "rId999"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml"),
                new XAttribute("Target", "../../outside.xml")));
        });

        // Act
        using var ms = new MemoryStream(poisoned, writable: false);
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(ms);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "REL_PATH_TRAVERSAL"));
    }

    /// <summary>
    /// 驗證使用非預設命名空間前綴（如 &lt;p:package&gt;）之 Flat OPC XML 可被正確偵測並解包。
    /// </summary>
    [TestMethod]
    public void Given_FlatOpcXmlWithCustomNamespacePrefix_When_DetectingAndUnwrapping_Then_ProducesValidDocx()
    {
        // Arrange
        byte[] docx = MorionWord.Create().AddParagraph("Custom Prefix Flat OPC").ToBytes();
        string flatXml = FlatOpcXmlConverter.ToFlatOpcXml(docx)
            .Replace("xmlns:pkg=", "xmlns:p=", StringComparison.Ordinal)
            .Replace("<pkg:", "<p:", StringComparison.Ordinal)
            .Replace("</pkg:", "</p:", StringComparison.Ordinal)
            .Replace(" pkg:", " p:", StringComparison.Ordinal);
        byte[] flatBytes = Encoding.UTF8.GetBytes(flatXml);

        // Act
        bool detected = FlatOpcXmlConverter.IsFlatOpcXml(flatBytes);
        byte[] unwrapped = FlatOpcXmlConverter.FromFlatOpcXml(flatBytes);
        WordReadDocument readDoc = MorionWord.Read(unwrapped);

        // Assert
        Assert.IsTrue(detected);
        Assert.IsTrue(readDoc.Paragraphs.Any(p => p.Text.Contains("Custom Prefix Flat OPC", StringComparison.Ordinal)));
    }

    /// <summary>
    /// 驗證 OoxmlUnits.PixelsToEmu 與 TemplateImageValue 拒絕 NaN 與 Infinity 參數。
    /// </summary>
    [TestMethod]
    public void Given_NonFiniteDpiOrImageDimension_When_ValidatingGuards_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] dummyBytes = [1, 2, 3, 4];

        // Act
        Action dpiNanAct = () => OoxmlUnits.PixelsToEmu(100, double.NaN);
        Action imgInfAct = () => _ = new TemplateImageValue(dummyBytes, widthInches: double.PositiveInfinity);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(dpiNanAct);
        Assert.ThrowsException<ArgumentOutOfRangeException>(imgInfAct);
    }

    /// <summary>
    /// 驗證 Word 文件包含兩個 SmartArt 圖表時，讀取器正確配對各自之 drawing 部件，而非混淆為同一部件。
    /// </summary>
    [TestMethod]
    public void Given_WordDocumentWithTwoSmartArtDiagrams_When_Read_Then_PreservesDistinctDiagramNodes()
    {
        // Arrange
        byte[] docx = MorionWord.Create()
            .AddSmartArt(d =>
            {
                d.Layout = SmartArtLayoutKind.BasicProcess;
                d.Nodes.Add(new SmartArtNode("a1", "Alpha-1"));
                d.Nodes.Add(new SmartArtNode("a2", "Alpha-2"));
            })
            .AddSmartArt(d =>
            {
                d.Layout = SmartArtLayoutKind.BasicProcess;
                d.Nodes.Add(new SmartArtNode("b1", "Beta-1"));
                d.Nodes.Add(new SmartArtNode("b2", "Beta-2"));
            })
            .ToBytes();

        // Act
        WordReadDocument readDoc = MorionWord.Read(docx);

        // Assert
        Assert.AreEqual(2, readDoc.SmartArtDiagrams.Count);
        Assert.AreEqual("Alpha-1", readDoc.SmartArtDiagrams[0].Diagram.Nodes[0].Text);
        Assert.AreEqual("Beta-1", readDoc.SmartArtDiagrams[1].Diagram.Nodes[0].Text);
    }

    private static byte[] PatchZipXmlEntry(byte[] zipBytes, string entryPath, Action<XDocument> mutator)
    {
        using var ms = new MemoryStream();
        ms.Write(zipBytes, 0, zipBytes.Length);
        ms.Position = 0;
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            ZipArchiveEntry entry = archive.Entries.First(e =>
                string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
            XDocument doc;
            using (Stream s = entry.Open())
            {
                doc = XDocument.Load(s);
            }

            mutator(doc);
            entry.Delete();
            ZipArchiveEntry replacement = archive.CreateEntry(entryPath);
            using Stream outStream = replacement.Open();
            doc.Save(outStream);
        }

        return ms.ToArray();
    }
}
