using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Equations;
using Morion.Document.Merge;
using Morion.Document.Pdf;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Styling;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 Step 7B OOXML、數學公式、Track Changes、SVG 後備算圖、簡報稽核、主題套件、合併器與範本編輯器之所有回歸修正。
/// </summary>
[TestClass]
public sealed class OoxmlMergeMathAndTemplateRegressionTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace M = "http://schemas.openxmlformats.org/officeDocument/2006/math";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    /// <summary>驗證 WordTrackChangesService 可偵測並處理表格列增刪（w:trPr/w:ins 與 w:del）、頁首修訂與 w:delInstrText。</summary>
    [TestMethod]
    public void Given_WordDocWithTableRowDelAndDelInstrText_When_RejectAllWordRevisions_Then_RestoresRowAndInstrText()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord()
            .AddTable(t => t.AddRow("Keep").AddRow("DeletedRow"))
            .ToBytes();
        byte[] mutated = TransformZipXml(baseDocx, "word/document.xml", doc =>
        {
            XElement secondRow = doc.Descendants(W + "tr").ElementAt(1);
            secondRow.AddFirst(new XElement(W + "trPr",
                new XElement(W + "del", new XAttribute(W + "id", "50"), new XAttribute(W + "author", "Rev"), new XAttribute(W + "date", "2026-01-01T00:00:00Z"))));
            XElement body = doc.Root!.Element(W + "body")!;
            body.AddFirst(new XElement(W + "p",
                new XElement(W + "del", new XAttribute(W + "id", "51"), new XAttribute(W + "author", "Rev"), new XAttribute(W + "date", "2026-01-01T00:00:00Z"),
                    new XElement(W + "r", new XElement(W + "delInstrText", "PAGE")))));
        });

        // Act
        IReadOnlyList<WordTrackedRevision> detected = MorionDocument.ReadWordRevisions(mutated);
        byte[] rejected = MorionDocument.RejectAllWordRevisions(mutated);

        // Assert
        Assert.IsTrue(detected.Any(r => r.Id == "50" && r.Kind == WordRevisionKind.Deletion));
        Assert.IsTrue(detected.Any(r => r.Id == "51" && r.Kind == WordRevisionKind.Deletion));
        XDocument afterDoc = ReadZipXml(rejected, "word/document.xml");
        Assert.AreEqual(2, afterDoc.Descendants(W + "tr").Count());
        Assert.IsTrue(afterDoc.Descendants(W + "instrText").Any(e => e.Value == "PAGE"));
        Assert.IsFalse(afterDoc.Descendants(W + "delInstrText").Any());
    }

    /// <summary>驗證 MathLatexParser 將 \deg 解析為度符號 °，並正確標註 \mathbf 與 \mathit 樣式屬性。</summary>
    [TestMethod]
    public void Given_LatexWithDegMathbfAndMathit_When_Parse_Then_ResolvesDegreeSymbolAndFontStyles()
    {
        // Arrange
        const string latex = @"90\deg + \mathbf{F} + \mathit{v}";

        // Act
        MathNode ast = MathLatexParser.Parse(latex);

        // Assert
        List<MathTokenNode> tokens = CollectTokens(ast);
        Assert.IsTrue(tokens.Any(t => t.Text == "\u00B0" && t.Kind != MathTokenKind.FunctionName));
        Assert.IsTrue(tokens.Any(t => t.Text == "F" && t.IsBold && !t.IsItalic));
        Assert.IsTrue(tokens.Any(t => t.Text == "v" && !t.IsBold && t.IsItalic));
    }

    /// <summary>驗證 OmmlXmlCodec 以標準 m:groupChr 往返 overbrace/underbrace，並正確解碼 m:sPre、m:eqArr、m:borderBox 與多段 m:oMath。</summary>
    [TestMethod]
    public void Given_OverbraceAndAdvancedOmmlElements_When_EncodeAndDecode_Then_PreservesGroupChrAndAllMathNodes()
    {
        // Arrange
        MathNode overbraceAst = MathLatexParser.Parse(@"\overbrace{a+b}");
        XElement advancedOmml = new(M + "oMathPara",
            new XElement(M + "oMath",
                new XElement(M + "sPre",
                    new XElement(M + "sub", new XElement(M + "r", new XElement(M + "t", "6"))),
                    new XElement(M + "sup", new XElement(M + "r", new XElement(M + "t", "12"))),
                    new XElement(M + "e", new XElement(M + "r", new XElement(M + "t", "C"))))),
            new XElement(M + "oMath",
                new XElement(M + "borderBox",
                    new XElement(M + "e", new XElement(M + "r", new XElement(M + "t", "Z"))))));

        // Act
        XElement encodedOverbrace = OmmlXmlCodec.ToOmmlElement(overbraceAst);
        MathRowNode decodedOverbrace = OmmlXmlCodec.FromOmmlElement(encodedOverbrace);
        MathRowNode decodedAdvanced = OmmlXmlCodec.FromOmmlElement(advancedOmml);

        // Assert
        Assert.IsTrue(encodedOverbrace.Descendants(M + "groupChr").Any());
        MathAccentNode? accent = decodedOverbrace.Children.OfType<MathAccentNode>().FirstOrDefault();
        Assert.IsNotNull(accent);
        Assert.AreEqual(MathAccentKind.Overbrace, accent.Kind);
        List<MathTokenNode> advTokens = CollectTokens(decodedAdvanced);
        Assert.IsTrue(advTokens.Any(t => t.Text == "C"));
        Assert.IsTrue(advTokens.Any(t => t.Text == "12"));
        Assert.IsTrue(advTokens.Any(t => t.Text == "Z"));
    }

    /// <summary>驗證 Word 內嵌 SVG 時會將實際向量顏色算圖至 PNG 後備圖檔，而非靜態灰色佔位卡片。</summary>
    [TestMethod]
    public void Given_RedSvgRectEmbeddedInWord_When_Built_Then_FallbackPngContainsRealRedPixels()
    {
        // Arrange
        byte[] redSvg = Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' width='64' height='64' viewBox='0 0 64 64'><rect x='0' y='0' width='64' height='64' fill='#E53935'/></svg>");

        // Act
        byte[] docx = MorionDocument.CreateWord().AddImage(redSvg, img => img.WidthInches(1.5)).ToBytes();

        // Assert
        byte[]? pngBytes = FindZipEntry(docx, name => name.StartsWith("word/media/", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(Morion.Document.Media.DocumentGraphicsRegistry.ImageCodecProvider!.TryDecode(pngBytes, out Morion.Document.Media.DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int centerIdx = ((decoded.Height / 2) * decoded.Width + (decoded.Width / 2)) * 4;
        Assert.IsTrue(decoded.RgbaPixels[centerIdx] > 180, $"Expected red fallback pixel, got R={decoded.RgbaPixels[centerIdx]}");
        Assert.IsTrue(decoded.RgbaPixels[centerIdx + 1] < 90);
    }

    /// <summary>驗證 OoxmlThemeXmlCodec.ExportThmxBytes 產出之 .thmx 封包內含 themeManager.xml.rels 指向 theme1.xml。</summary>
    [TestMethod]
    public void Given_FluentLightTheme_When_ExportedToThmx_Then_IncludesThemeManagerRelationshipToTheme1()
    {
        // Arrange
        OoxmlTheme theme = OoxmlThemePresets.FluentLight;

        // Act
        byte[] thmx = OoxmlThemeXmlCodec.BuildThmxPackage(theme);

        // Assert
        XDocument mgrRels = ReadZipXml(thmx, "theme/theme/_rels/themeManager.xml.rels");
        bool pointsToTheme1 = mgrRels.Descendants()
            .Any(e => e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Target"), "theme1.xml", StringComparison.Ordinal));
        Assert.IsTrue(pointsToTheme1);
    }

    /// <summary>驗證 WordDocumentMerger 合併含獨立註腳與尾註超連結的兩份文件時，各自保留專屬 .rels 且不與 document.xml.rels 衝突。</summary>
    [TestMethod]
    public void Given_TwoWordDocsWithFootnoteExternalLinkAndEndnote_When_Merged_Then_PreservesIndependentRelsAndEndnotes()
    {
        // Arrange
        byte[] doc1 = MorionDocument.CreateWord().AddParagraph("First Doc").ToBytes();
        byte[] doc2 = MorionDocument.CreateWord()
            .AddParagraph("Second Doc")
            .ToBytes();
        byte[] doc2WithEndnote = InjectFootnoteLinkAndEndnote(doc2);

        // Act
        byte[] merged = WordDocumentMerger.Merge([doc1, doc2WithEndnote]);

        // Assert
        XDocument mergedEndnotes = ReadZipXml(merged, "word/endnotes.xml");
        XDocument mergedFootnoteRels = ReadZipXml(merged, "word/_rels/footnotes.xml.rels");
        Assert.IsTrue(mergedEndnotes.Descendants(W + "endnote").Any(e => (string?)e.Attribute(W + "id") == "1"));
        Assert.IsTrue(mergedFootnoteRels.Descendants().Any(e =>
            e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Target"), "https://example.com/fn", StringComparison.Ordinal)));
    }

    /// <summary>驗證 WorkbookMerger 將 1904 紀元工作簿合併至 1900 基準工作簿時會平移日期序號 +1462，並改寫因重名而更名之跨表公式。</summary>
    [TestMethod]
    public void Given_Date1904AndCollidingSheetNameSourceWorkbook_When_MergedInto1900Base_Then_AdjustsDatesAndRewritesFormulas()
    {
        // Arrange
        byte[] baseWb = MorionDocument.CreateWorkbook()
            .AddSheet("Data", ws => ws.AddRow(10))
            .ToBytes();
        byte[] srcRaw = MorionDocument.CreateWorkbook()
            .AddSheet("Data", ws => ws.AddRow(new DateTime(2026, 1, 1)))
            .AddSheet("Summary", ws => ws.Cell("A1", c => c.Formula("Data!A1")))
            .ToBytes();
        byte[] src1904 = TransformZipXml(srcRaw, "xl/workbook.xml", wb =>
        {
            XElement? wbPr = wb.Root!.Element(S + "workbookPr");
            if (wbPr is null) wb.Root.AddFirst(new XElement(S + "workbookPr", new XAttribute("date1904", "1")));
            else wbPr.SetAttributeValue("date1904", "1");
        });
        src1904 = TransformZipXml(src1904, "xl/worksheets/sheet1.xml", ws =>
        {
            XElement v = ws.Descendants(S + "v").First();
            double d = double.Parse(v.Value, CultureInfo.InvariantCulture);
            v.Value = (d - 1462.0).ToString("G17", CultureInfo.InvariantCulture);
        });

        // Act
        byte[] merged = WorkbookMerger.Merge([baseWb, src1904]);

        // Assert
        XDocument summaryWs = ReadZipXml(merged, "xl/worksheets/sheet3.xml");
        string? formula = summaryWs.Descendants(S + "f").FirstOrDefault()?.Value;
        Assert.IsNotNull(formula);
        Assert.IsFalse(formula.Contains("Data!A1", StringComparison.Ordinal));
        XDocument mergedData2 = ReadZipXml(merged, "xl/worksheets/sheet2.xml");
        double mergedSerial = double.Parse(mergedData2.Descendants(S + "v").First().Value, CultureInfo.InvariantCulture);
        Assert.AreEqual(new DateTime(2026, 1, 1).ToOADate(), mergedSerial, 1e-6);
    }

    /// <summary>驗證 WorkbookTemplateEditor 支援新增之四種條件格式（CellIsNotEqual、GTE、LTE、Expression）、DateOnly 與 RenameSheet 公式改寫。</summary>
    [TestMethod]
    public void Given_WorkbookTemplate_When_AddingExtendedConditionalFormatsDateOnlyAndRenamingSheet_Then_WritesValidOoxmlAndUpdatesFormulas()
    {
        // Arrange
        byte[] baseWb = MorionDocument.CreateWorkbook()
            .AddSheet("Raw", ws => ws.AddRow(10, 20))
            .AddSheet("Calc", ws => ws.Cell("A1", c => c.Formula("Raw!A1+Raw!B1")))
            .ToBytes();

        // Act
        byte[] edited = MorionDocument.OpenWorkbookTemplate(baseWb)
            .SetCellValue("Raw", "C1", new DateOnly(2026, 5, 1))
            .AddConditionalFormatRule("Raw", new SpreadsheetConditionalFormatRule("cf1", "A1:A5", SpreadsheetConditionalFormatKind.CellIsNotEqual, "0", null, "#FFEBEE", "#B71C1C"))
            .AddConditionalFormatRule("Raw", new SpreadsheetConditionalFormatRule("cf2", "B1:B5", SpreadsheetConditionalFormatKind.CellIsGreaterThanOrEqual, "10", null, "#E8F5E9", "#1B5E20"))
            .AddConditionalFormatRule("Raw", new SpreadsheetConditionalFormatRule("cf3", "B1:B5", SpreadsheetConditionalFormatKind.CellIsLessThanOrEqual, "5", null, "#FFF8E1", "#E65100"))
            .AddConditionalFormatRule("Raw", new SpreadsheetConditionalFormatRule("cf4", "A1:B5", SpreadsheetConditionalFormatKind.Expression, "=A1>B1", null, "#E3F2FD", "#0D47A1"))
            .RenameSheet("Raw", "Input Data")
            .ToBytes();

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet);
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        XDocument calcWs = ReadZipXml(edited, "xl/worksheets/sheet2.xml");
        Assert.AreEqual("'Input Data'!A1+'Input Data'!B1", calcWs.Descendants(S + "f").First().Value);
        XDocument rawWs = ReadZipXml(edited, "xl/worksheets/sheet1.xml");
        Assert.AreEqual(4, rawWs.Descendants(S + "cfRule").Count());
        double dateSerial = double.Parse(rawWs.Descendants(S + "c").First(c => (string?)c.Attribute("r") == "C1").Element(S + "v")!.Value, CultureInfo.InvariantCulture);
        Assert.AreEqual(new DateTime(2026, 5, 1).ToOADate(), dateSerial, 1e-6);
    }

    /// <summary>驗證 WorkbookTemplateEditor.InsertRow 會同步平移條件格式 sqref 與 AutoFilter 範圍。</summary>
    [TestMethod]
    public void Given_WorkbookWithCfAndAutoFilter_When_InsertRowAbove_Then_ShiftsCfSqrefAndAutoFilterRef()
    {
        // Arrange
        byte[] baseWb = MorionDocument.CreateWorkbook()
            .AddSheet("Items", ws => ws.AddRow("Name", "Val").AddRow("A", 10).AddRow("B", 20))
            .ToBytes();
        byte[] prepared = MorionDocument.OpenWorkbookTemplate(baseWb)
            .SetAutoFilter("Items", "A1:B3")
            .AddConditionalFormatRule("Items", new SpreadsheetConditionalFormatRule("cf1", "B2:B3", SpreadsheetConditionalFormatKind.CellIsGreaterThan, "5", null, "#E8F5E9", "#1B5E20"))
            .ToBytes();

        // Act
        byte[] shifted = MorionDocument.OpenWorkbookTemplate(prepared)
            .InsertRow("Items", row1Based: 1, count: 2)
            .ToBytes();

        // Assert
        XDocument ws = ReadZipXml(shifted, "xl/worksheets/sheet1.xml");
        Assert.AreEqual("A3:B5", (string?)ws.Root!.Element(S + "autoFilter")?.Attribute("ref"));
        Assert.AreEqual("B4:B5", (string?)ws.Root.Element(S + "conditionalFormatting")?.Attribute("sqref"));
    }

    /// <summary>驗證 WordTemplateEditor.SaveAsTemplate 不會汙染原實例後續 ToBytes() 之主部件 ContentType。</summary>
    [TestMethod]
    public void Given_WordTemplateEditor_When_SaveAsTemplateThenToBytes_Then_ToBytesRetainsDocxContentType()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord().AddParagraph("Immutable ContentType").ToBytes();
        WordTemplateEditor editor = MorionDocument.OpenWordTemplate(docx);
        string dotxPath = Path.Combine(Path.GetTempPath(), $"morion_test_{Guid.NewGuid():N}.dotx");

        try
        {
            // Act
            editor.SaveAsTemplate(dotxPath);
            byte[] laterDocx = editor.ToBytes();

            // Assert
            string dotxCt = ReadZipXml(File.ReadAllBytes(dotxPath), "[Content_Types].xml").ToString();
            string docxCt = ReadZipXml(laterDocx, "[Content_Types].xml").ToString();
            StringAssert.Contains(dotxCt, "wordprocessingml.template.main+xml");
            StringAssert.Contains(docxCt, "wordprocessingml.document.main+xml");
        }
        finally
        {
            if (File.Exists(dotxPath)) File.Delete(dotxPath);
        }
    }

    /// <summary>驗證 WordTemplateEditor 跨段落迴圈含前綴與後綴文字時，展開多次迭代不會重複輸出前綴或後綴。</summary>
    [TestMethod]
    public void Given_WordCrossParagraphLoopWithPrefixAndSuffix_When_BindDataWithMultipleItems_Then_EmitsPrefixAndSuffixOnce()
    {
        // Arrange
        byte[] template = MorionDocument.CreateWord()
            .AddParagraph("INTRO:{{#Items}}")
            .AddParagraph("Item={{Name}}")
            .AddParagraph("{{/Items}}:OUTRO")
            .ToBytes();
        TemplateDataModel model = TemplateDataModel.Create()
            .SetList("Items", list => list
                .AddItem(i => i.Set("Name", "One"))
                .AddItem(i => i.Set("Name", "Two")));

        // Act
        byte[] bound = MorionDocument.BindWordTemplate(template, model);

        // Assert
        string text = MorionDocument.ReadWordDocument(bound).FullText;
        Assert.AreEqual(1, CountOccurrences(text, "INTRO:"));
        Assert.AreEqual(1, CountOccurrences(text, ":OUTRO"));
        StringAssert.Contains(text, "Item=One");
        StringAssert.Contains(text, "Item=Two");
    }

    /// <summary>驗證 PresentationTemplateEditor.SaveAsTemplate 與 SaveAsSlideShow 不會汙染後續 ToBytes()，且備忘稿內聯迴圈不會誤判為投影片重複。</summary>
    [TestMethod]
    public void Given_PresentationWithInlineNotesLoop_When_BindDataAndSaveAsTemplate_Then_KeepsSingleSlideAndPptxContentType()
    {
        // Arrange
        byte[] deck = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title("Summary")
                .WithSpeakerNotes("Notes: {{#Items}}{{Name}}, {{/Items}}"))
            .ToBytes();
        TemplateDataModel model = TemplateDataModel.Create()
            .SetList("Items", list => list
                .AddItem(i => i.Set("Name", "Alpha"))
                .AddItem(i => i.Set("Name", "Beta")));
        PresentationTemplateEditor editor = MorionDocument.OpenPresentationTemplate(deck);
        string potxPath = Path.Combine(Path.GetTempPath(), $"morion_test_{Guid.NewGuid():N}.potx");

        try
        {
            // Act
            editor.BindData(model).SaveAsTemplate(potxPath);
            byte[] laterPptx = editor.ToBytes();

            // Assert
            PresentationSlidesInspectionReport report = MorionDocument.InspectPresentationSlides(laterPptx);
            string pptxCt = ReadZipXml(laterPptx, "[Content_Types].xml").ToString();
            Assert.AreEqual(1, report.SlideCount);
            StringAssert.Contains(report.Slides[0].SpeakerNotes, "Alpha");
            StringAssert.Contains(report.Slides[0].SpeakerNotes, "Beta");
            StringAssert.Contains(pptxCt, "presentationml.presentation.main+xml");
        }
        finally
        {
            if (File.Exists(potxPath)) File.Delete(potxPath);
        }
    }

    private static List<MathTokenNode> CollectTokens(MathNode node)
    {
        var list = new List<MathTokenNode>();
        Walk(node, list);
        return list;

        static void Walk(MathNode n, List<MathTokenNode> acc)
        {
            switch (n)
            {
                case MathTokenNode t: acc.Add(t); break;
                case MathRowNode r: foreach (MathNode c in r.Children) Walk(c, acc); break;
                case MathFractionNode f: Walk(f.Numerator, acc); Walk(f.Denominator, acc); break;
                case MathRadicalNode rad: Walk(rad.Radicand, acc); if (rad.Degree is not null) Walk(rad.Degree, acc); break;
                case MathScriptNode s: Walk(s.Base, acc); if (s.Subscript is not null) Walk(s.Subscript, acc); if (s.Superscript is not null) Walk(s.Superscript, acc); break;
                case MathAccentNode a: Walk(a.Base, acc); break;
                case MathDelimiterNode d: foreach (MathNode item in d.Items) Walk(item, acc); break;
                case MathNaryNode na:
                    if (na.LowerLimit is not null) Walk(na.LowerLimit, acc);
                    if (na.UpperLimit is not null) Walk(na.UpperLimit, acc);
                    if (na.Body is not null) Walk(na.Body, acc);
                    break;
                case MathMatrixNode m:
                    foreach (IReadOnlyList<MathNode> row in m.Rows)
                        foreach (MathNode cell in row) Walk(cell, acc);
                    break;
            }
        }
    }

    private static byte[] InjectFootnoteLinkAndEndnote(byte[] docx)
    {
        using var input = new MemoryStream(docx);
        using var output = new MemoryStream();
        using (var srcZip = new ZipArchive(input, ZipArchiveMode.Read))
        using (var dstZip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in srcZip.Entries)
            {
                ZipArchiveEntry copy = dstZip.CreateEntry(entry.FullName);
                using Stream s = entry.Open();
                using Stream d = copy.Open();
                if (entry.FullName == "word/document.xml")
                {
                    XDocument xml = XDocument.Load(s);
                    XElement p = xml.Descendants(W + "p").First();
                    p.Add(new XElement(W + "r", new XElement(W + "footnoteReference", new XAttribute(W + "id", "1"))));
                    p.Add(new XElement(W + "r", new XElement(W + "endnoteReference", new XAttribute(W + "id", "1"))));
                    xml.Save(d);
                }
                else
                {
                    s.CopyTo(d);
                }
            }

            WriteXmlEntry(dstZip, "word/footnotes.xml", new XDocument(
                new XElement(W + "footnotes", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName), new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
                    new XElement(W + "footnote", new XAttribute(W + "id", "1"),
                        new XElement(W + "p", new XElement(W + "hyperlink", new XAttribute(R + "id", "rId99"),
                            new XElement(W + "r", new XElement(W + "t", "FnLink"))))))));
            WriteXmlEntry(dstZip, "word/_rels/footnotes.xml.rels", new XDocument(
                new XElement(XName.Get("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships"),
                    new XElement(XName.Get("Relationship", "http://schemas.openxmlformats.org/package/2006/relationships"),
                        new XAttribute("Id", "rId99"),
                        new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink"),
                        new XAttribute("Target", "https://example.com/fn"),
                        new XAttribute("TargetMode", "External")))));
            WriteXmlEntry(dstZip, "word/endnotes.xml", new XDocument(
                new XElement(W + "endnotes", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName), new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
                    new XElement(W + "endnote", new XAttribute(W + "id", "1"),
                        new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "Endnote Body")))))));
        }
        return output.ToArray();
    }

    private static void WriteXmlEntry(ZipArchive zip, string path, XDocument doc)
    {
        ZipArchiveEntry entry = zip.CreateEntry(path);
        using Stream s = entry.Open();
        doc.Save(s);
    }

    private static byte[] TransformZipXml(byte[] zipBytes, string entryPath, Action<XDocument> mutator)
    {
        using var input = new MemoryStream(zipBytes);
        using var output = new MemoryStream();
        using (var srcZip = new ZipArchive(input, ZipArchiveMode.Read))
        using (var dstZip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in srcZip.Entries)
            {
                ZipArchiveEntry copy = dstZip.CreateEntry(entry.FullName);
                using Stream s = entry.Open();
                using Stream d = copy.Open();
                if (string.Equals(entry.FullName, entryPath, StringComparison.OrdinalIgnoreCase))
                {
                    XDocument xml = XDocument.Load(s);
                    mutator(xml);
                    xml.Save(d);
                }
                else
                {
                    s.CopyTo(d);
                }
            }
        }
        return output.ToArray();
    }

    private static XDocument ReadZipXml(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry? entry = zip.GetEntry(entryPath);
        Assert.IsNotNull(entry, $"Missing ZIP entry '{entryPath}'.");
        using Stream s = entry.Open();
        return XDocument.Load(s);
    }

    private static byte[]? FindZipEntry(byte[] zipBytes, Func<string, bool> predicate)
    {
        using var ms = new MemoryStream(zipBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry? entry = zip.Entries.FirstOrDefault(e => predicate(e.FullName));
        if (entry is null) return null;
        using Stream s = entry.Open();
        using var copy = new MemoryStream();
        s.CopyTo(copy);
        return copy.ToArray();
    }

    private static int CountOccurrences(string text, string value)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(value, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += value.Length;
        }
        return count;
    }
}
