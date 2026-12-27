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
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Styling;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證單頁投影片封裝、Word 建置上下文傳遞與多節方向、Spreadsheet 公式引擎與讀寫器、數學算繪、圖片效果及水平堆疊長條圖 SVG 修正之決定性單元測試。
/// </summary>
[TestClass]
public sealed class OoxmlAndSpreadsheetBottomLayerTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>驗證將單頁 .sldx 轉回 .pptx 時只保留實際匯入的投影片且不含合成空白頁，並通過 OpenXmlValidator 驗證。</summary>
    [TestMethod]
    public void Given_ExportedSldxWithRealContent_When_ConvertSldxToPptx_Then_ProducesSingleRealSlideAndPassesValidation()
    {
        // Arrange
        byte[] sourcePptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("First Deck Slide"))
            .AddSlide(s => s.Title("Target Real Slide").AddBullets(["Alpha", "Beta"]))
            .ToBytes();
        byte[] sldxBytes = SingleSlidePackageCodec.ExportSlide(sourcePptx, slide1Based: 2);

        // Act
        byte[] wrappedPptx = SingleSlidePackageCodec.ConvertSldxToPptx(sldxBytes);

        // Assert
        List<string> errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(wrappedPptx, OoxmlDocumentKind.Presentation);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        var parts = ReadXmlParts(wrappedPptx);
        List<XElement> sldIds = parts["ppt/presentation.xml"].Root!.Element(P + "sldIdLst")!.Elements(P + "sldId").ToList();
        Assert.AreEqual(1, sldIds.Count);
        string relId = (string)sldIds[0].Attribute(R + "id")!;
        string target = (string)parts["ppt/_rels/presentation.xml.rels"].Descendants()
            .First(e => e.Name.LocalName == "Relationship" && (string?)e.Attribute("Id") == relId).Attribute("Target")!;
        string slidePath = "ppt/" + target.TrimStart('/');
        string slideText = string.Concat(parts[slidePath].Descendants(A + "t").Select(t => t.Value));
        StringAssert.Contains(slideText, "Target Real Slide");
        Assert.IsFalse(slideText.Contains("Empty Slide", StringComparison.Ordinal));
    }

    /// <summary>驗證套用主題至 .sldx 檔案後仍保留原投影片內容並可由 PresentationTemplateEditor 開啟。</summary>
    [TestMethod]
    public void Given_SldxFile_When_ApplyThemeToFile_Then_OutputPreservesOriginalSlideContent()
    {
        // Arrange
        string dir = Path.Combine(Path.GetTempPath(), "MorionSldxTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string inputSldx = Path.Combine(dir, "in.sldx");
            string outputSldx = Path.Combine(dir, "out.sldx");
            byte[] pptx = MorionDocument.CreatePresentation()
                .AddSlide(s => s.Title("Preserved Slide Title"))
                .ToBytes();
            File.WriteAllBytes(inputSldx, SingleSlidePackageCodec.ExportSlide(pptx, 1));
            OoxmlTheme theme = OoxmlTheme.FromPreset("FluentDark");

            // Act
            OoxmlThemeApplier.ApplyThemeToFile(inputSldx, outputSldx, theme);
            byte[] roundTrippedPptx = SingleSlidePackageCodec.ConvertSldxToPptx(File.ReadAllBytes(outputSldx));

            // Assert
            var parts = ReadXmlParts(roundTrippedPptx);
            string allText = string.Concat(parts.Where(k => k.Key.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase))
                .SelectMany(k => k.Value.Descendants(A + "t")).Select(t => t.Value));
            StringAssert.Contains(allText, "Preserved Slide Title");
            Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(roundTrippedPptx, OoxmlDocumentKind.Presentation).Count);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>驗證 Word 表格儲存格內的超連結、註腳、註解與書籤皆透過 WordBuildContext 正確寫入且通過驗證。</summary>
    [TestMethod]
    public void Given_WordTableCellWithRichAnnotations_When_Built_Then_AllPartsAndUniqueBookmarksAreEmitted()
    {
        // Arrange
        var doc = MorionDocument.CreateWord()
            .WithHeader(h => h.WithBookmark("hdr_bm").AddHyperlink("Header Link", "https://example.com/header"))
            .WithFooter(f => f.WithBookmark("ftr_bm").AddHyperlink("Footer Link", "https://example.com/footer"))
            .AddParagraph(p => p.WithBookmark("body_bm").AddText("Body text"))
            .AddTable(t => t.AddRow(r => r.AddCell(c => c.AddParagraph(p =>
                p.WithBookmark("cell_bm")
                 .AddHyperlink("Cell Link", "https://example.com/cell")
                 .AddFootnote("Cell footnote text")
                 .AddComment("Annotated", "Cell comment text", "Reviewer")))));

        // Act
        byte[] docx = doc.ToBytes();

        // Assert
        List<string> errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        var parts = ReadXmlParts(docx);
        Assert.IsTrue(parts.ContainsKey("word/footnotes.xml"));
        StringAssert.Contains(parts["word/footnotes.xml"].ToString(), "Cell footnote text");
        Assert.IsTrue(parts.ContainsKey("word/comments.xml"));
        StringAssert.Contains(parts["word/comments.xml"].ToString(), "Cell comment text");
        StringAssert.Contains(parts["word/_rels/header1.xml.rels"].ToString(), "https://example.com/header");
        StringAssert.Contains(parts["word/_rels/footer1.xml.rels"].ToString(), "https://example.com/footer");
        StringAssert.Contains(parts["word/_rels/document.xml.rels"].ToString(), "https://example.com/cell");
        List<string> allBmIds = parts.Where(kv => kv.Key is "word/document.xml" or "word/header1.xml" or "word/footer1.xml")
            .SelectMany(kv => kv.Value.Descendants(W + "bookmarkStart"))
            .Select(el => (string)el.Attribute(W + "id")!)
            .ToList();
        Assert.AreEqual(allBmIds.Count, allBmIds.Distinct(StringComparer.Ordinal).Count());
        Assert.AreEqual(4, allBmIds.Count);
    }

    /// <summary>驗證 WordTemplateEditor 新增含超連結、註腳、註解與書籤之段落時完整寫入關聯與獨立 XML 部件。</summary>
    [TestMethod]
    public void Given_ExistingDocx_When_TemplateEditorAppendsRichParagraph_Then_PreservesAnnotationsAndPassesValidation()
    {
        // Arrange
        byte[] seed = MorionDocument.CreateWord()
            .AddParagraph(p => p.WithBookmark("seed_bm").AddText("ANCHOR"))
            .ToBytes();
        WordTemplateEditor editor = WordTemplateEditor.Open(seed);

        // Act
        editor.AppendParagraph(p =>
            p.WithBookmark("appended_bm")
             .AddHyperlink("Docs", "https://example.com/docs")
             .AddFootnote("Editor footnote")
             .AddComment("Target", "Editor comment"));
        editor.AppendHeading("After Heading", level: 2, bookmarkName: "heading_bm");
        editor.InsertParagraphAfter("ANCHOR", p => p.WithBookmark("inserted_bm").AddText("Inserted line"));
        byte[] updated = editor.ToBytes();

        // Assert
        List<string> errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(updated, OoxmlDocumentKind.Word);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        var parts = ReadXmlParts(updated);
        StringAssert.Contains(parts["word/_rels/document.xml.rels"].ToString(), "https://example.com/docs");
        StringAssert.Contains(parts["word/footnotes.xml"].ToString(), "Editor footnote");
        StringAssert.Contains(parts["word/comments.xml"].ToString(), "Editor comment");
        List<string> bmIds = parts["word/document.xml"].Descendants(W + "bookmarkStart")
            .Select(el => (string)el.Attribute(W + "id")!).ToList();
        Assert.AreEqual(bmIds.Count, bmIds.Distinct(StringComparer.Ordinal).Count());
        Assert.AreEqual(4, bmIds.Count);
    }

    /// <summary>驗證 Word 多節文件透過 CopyPageSetup 切換頁面設定時完整保留各節的 WritingDirection。</summary>
    [TestMethod]
    public void Given_MultiSectionWordDocWithDistinctWritingDirections_When_Built_Then_EachSectionPreservesDirection()
    {
        // Arrange
        var source = new WordPageSetup().VerticalRightToLeft();
        var target = new WordPageSetup().HorizontalLeftToRight();

        // Act
        WordAdvancedHelper.CopyPageSetup(source, target);

        // Assert
        Assert.AreEqual(WordWritingDirection.VerticalRightToLeft, target.WritingDirection);
    }

    /// <summary>驗證 Word 多節文件匯出後每一節的 sectPr 均正確寫出各自的文字方向屬性。</summary>
    [TestMethod]
    public void Given_WordDocumentWithVerticalAndRtlSections_When_Exported_Then_BothSectPrElementsRetainDirection()
    {
        // Arrange
        var doc = MorionDocument.CreateWord()
            .WithPageSetup(ps => ps.VerticalRightToLeft())
            .AddParagraph("Section 1 vertical")
            .AddSectionBreak(ps => ps.HorizontalRightToLeft(), WordSectionBreakType.NextPage)
            .AddParagraph("Section 2 RTL");

        // Act
        byte[] docx = doc.ToBytes();

        // Assert
        List<string> errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        var parts = ReadXmlParts(docx);
        List<XElement> sectPrs = parts["word/document.xml"].Descendants(W + "sectPr").ToList();
        Assert.AreEqual(2, sectPrs.Count);
        Assert.IsNotNull(sectPrs[0].Element(W + "textDirection"));
        Assert.IsNotNull(sectPrs[1].Element(W + "bidi"));
    }

    /// <summary>驗證 PIVOTBY 支援列/欄排序、篩選陣列與負數總計位置（置頂與置左）。</summary>
    [TestMethod]
    public void Given_TabularSalesData_When_EvaluatingPivotByWithSortFilterAndTopTotals_Then_ReturnsExpectedMatrix()
    {
        // Arrange
        var sheet = new InMemoryWorksheet("Data", [
            Cell(1, 1, "Region"), Cell(1, 2, "Quarter"), Cell(1, 3, "Amount"), Cell(1, 4, "Keep"),
            Cell(2, 1, "Alpha"), Cell(2, 2, "Q1"), Num(2, 3, 10), Bool(2, 4, true),
            Cell(3, 1, "Beta"), Cell(3, 2, "Q2"), Num(3, 3, 20), Bool(3, 4, true),
            Cell(4, 1, "Alpha"), Cell(4, 2, "Q2"), Num(4, 3, 30), Bool(4, 4, true),
            Cell(5, 1, "Gamma"), Cell(5, 2, "Q1"), Num(5, 3, 999), Bool(5, 4, false)
        ]);

        // Act
        FormulaValue result = SpreadsheetFormulaEvaluator.EvaluateFormula(
            [sheet], "Data",
            "PIVOTBY(A1:A5, B1:B5, C1:C5, SUM, 1, -1, -1, -1, -1, D1:D5)");

        // Assert
        Assert.AreEqual(FormulaValueKind.Array, result.Kind);
        FormulaValue[,] m = result.RawArray!;
        // Row 0: [empty, "Total", "Q2", "Q1"]
        Assert.AreEqual("Total", m[0, 1].TextValue);
        Assert.AreEqual("Q2", m[0, 2].TextValue);
        Assert.AreEqual("Q1", m[0, 3].TextValue);
        // Row 1: ["Total", 60, 50, 10] (Gamma excluded by filter)
        Assert.AreEqual("Total", m[1, 0].TextValue);
        Assert.AreEqual(60.0, m[1, 1].NumberValue, 1e-9);
        Assert.AreEqual(50.0, m[1, 2].NumberValue, 1e-9);
        Assert.AreEqual(10.0, m[1, 3].NumberValue, 1e-9);
        // Row 2: ["Beta", 20, 20, empty]
        Assert.AreEqual("Beta", m[2, 0].TextValue);
        Assert.AreEqual(20.0, m[2, 1].NumberValue, 1e-9);
    }

    /// <summary>驗證 SUBTOTAL(109) 與 AGGREGATE 會依選項正確跳過隱藏列與巢狀 SUBTOTAL/AGGREGATE 儲存格。</summary>
    [TestMethod]
    public void Given_WorksheetWithHiddenRowAndNestedSubtotal_When_EvaluatingSubtotalAndAggregate_Then_SkipsExpectedCells()
    {
        // Arrange
        byte[] xlsx = BuildCustomXlsx(
            sheetXml: """
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1"><v>10</v></c></row>
                    <row r="2" hidden="1"><c r="A2"><v>100</v></c></row>
                    <row r="3"><c r="A3"><f>SUBTOTAL(9,A1:A1)</f><v>10</v></c></row>
                    <row r="4"><c r="A4"><v>20</v></c></row>
                  </sheetData>
                </worksheet>
                """);
        WorkbookReadData wb = WorkbookReader.Read(xlsx);

        // Act
        FormulaValue sub109 = SpreadsheetFormulaEvaluator.EvaluateFormula(wb, "Sheet1", "SUBTOTAL(109,A1:A4)");
        FormulaValue aggOpt1 = SpreadsheetFormulaEvaluator.EvaluateFormula(wb, "Sheet1", "AGGREGATE(9,1,A1:A4)");
        FormulaValue aggOpt5 = SpreadsheetFormulaEvaluator.EvaluateFormula(wb, "Sheet1", "AGGREGATE(9,5,A1:A4)");

        // Assert
        Assert.AreEqual(30.0, sub109.NumberValue, 1e-9);
        Assert.AreEqual(30.0, aggOpt1.NumberValue, 1e-9);
        Assert.AreEqual(40.0, aggOpt5.NumberValue, 1e-9);
    }

    /// <summary>驗證 IFERROR、IFNA 與 VALUETOTEXT 在陣列含錯誤元素時不會在 BroadcastBinary 提前短路。</summary>
    [TestMethod]
    public void Given_ArrayContainingErrors_When_EvaluatingIfErrorIfNaAndValueToText_Then_TrapsErrorsElementwise()
    {
        // Arrange
        var sheet = new InMemoryWorksheet("S1", []);

        // Act
        FormulaValue ifErr = SpreadsheetFormulaEvaluator.EvaluateFormula([sheet], "S1", "IFERROR({1,#DIV/0!},99)");
        FormulaValue ifNa = SpreadsheetFormulaEvaluator.EvaluateFormula([sheet], "S1", "IFNA({1,#N/A},42)");
        FormulaValue vtt = SpreadsheetFormulaEvaluator.EvaluateFormula([sheet], "S1", "VALUETOTEXT({1,#DIV/0!})");

        // Assert
        Assert.AreEqual(99.0, ifErr.RawArray![0, 1].NumberValue, 1e-9);
        Assert.AreEqual(42.0, ifNa.RawArray![0, 1].NumberValue, 1e-9);
        Assert.AreEqual("#DIV/0!", vtt.RawArray![0, 1].TextValue);
    }

    /// <summary>驗證 SpreadsheetXmlWriter 會將 DefinedNames、Excel Tables 傳入求值器並將溢出動態陣列寫入 sheetData。</summary>
    [TestMethod]
    public void Given_WorkbookWithNamedRangeTableAndSpillFormula_When_Built_Then_CachesValuesAndSpillsToSheetData()
    {
        // Arrange
        var wb = MorionDocument.CreateWorkbook()
            .AddNamedRange("TaxRate", "0.1")
            .AddSheet("Sales", ws =>
            {
                ws.Cell("A1", c => c.Text("Item"));
                ws.Cell("B1", c => c.Text("Amount"));
                ws.Cell("A2", c => c.Text("Pen"));
                ws.Cell("B2", c => c.Number(100));
                ws.Cell("A3", c => c.Text("Book"));
                ws.Cell("B3", c => c.Number(200));
                ws.AddExcelTable("SalesTbl", "A1:B3");
                ws.Cell("D1", c => c.Formula("SUM(SalesTbl[Amount])*TaxRate"));
                ws.Cell("E1", c => c.Formula("SEQUENCE(3,1,1,1)"));
            });

        // Act
        byte[] xlsx = wb.ToBytes();

        // Assert
        List<string> errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsx, OoxmlDocumentKind.Spreadsheet);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        WorkbookReadData read = WorkbookReader.Read(xlsx);
        Assert.AreEqual("30", read["Sales"].GetCell("D1")?.RawValue);
        Assert.AreEqual("1", read["Sales"].GetCell("E1")?.RawValue);
        Assert.AreEqual("2", read["Sales"].GetCell("E2")?.RawValue);
        Assert.AreEqual("3", read["Sales"].GetCell("E3")?.RawValue);
    }

    /// <summary>驗證 SpreadsheetCellBuilder.Date 使用 ExcelDateHelper.ToExcelSerial 正確處理 1900 潤年修正。</summary>
    [TestMethod]
    public void Given_Early1900Date_When_AssignedViaDateBuilder_Then_UsesExcelSerialNotOaDate()
    {
        // Arrange
        var cell = new SpreadsheetCellBuilder();
        var dt = new DateTime(1900, 1, 15);

        // Act
        cell.Date(dt);

        // Assert
        Assert.AreEqual(15.0, cell.NumericValue, 1e-9);
    }

    /// <summary>驗證 PivotTableXmlWriter 針對公式儲存格會寫入求值後結果而非遺漏值標記。</summary>
    [TestMethod]
    public void Given_PivotSourceWithFormulaColumn_When_Built_Then_PivotCacheRecordsContainCalculatedNumber()
    {
        // Arrange
        var wb = MorionDocument.CreateWorkbook()
            .AddSheet("Data", ws =>
            {
                ws.Cell("A1", c => c.Text("Category"));
                ws.Cell("B1", c => c.Text("Total"));
                ws.Cell("A2", c => c.Text("A"));
                ws.Cell("B2", c => c.Formula("20+22"));
                ws.AddPivotTable(pt => pt
                    .Name("Pivot1")
                    .SourceSheet("Data", "A1:B2")
                    .TargetCell("D1")
                    .AddRowField("Category")
                    .AddValueField("Total", PivotAggregation.Sum));
            });

        // Act
        byte[] xlsx = wb.ToBytes();

        // Assert
        List<string> errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsx, OoxmlDocumentKind.Spreadsheet);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        var parts = ReadXmlParts(xlsx);
        XDocument recDoc = parts["xl/pivotCache/pivotCacheRecords1.xml"];
        Assert.AreEqual("42", (string?)recDoc.Descendants(S + "n").First().Attribute("v"));
    }

    /// <summary>驗證 WorkbookReader 支援解析 notEqual、greaterThanOrEqual、lessThanOrEqual 與 expression 條件式格式、rPh 拼音及保護/對齊中繼資料。</summary>
    [TestMethod]
    public void Given_XlsxWithExtendedCfPhoneticsAndStyleMetadata_When_ReadAndEvaluated_Then_ReturnsRealMetadata()
    {
        // Arrange
        byte[] xlsx = BuildCustomXlsx(
            sheetXml: """
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1">
                      <c r="A1" t="s" s="1"><v>0</v></c>
                      <c r="B1" s="2"><v>42</v></c>
                    </row>
                  </sheetData>
                  <conditionalFormatting sqref="B1:B5">
                    <cfRule type="cellIs" operator="notEqual" priority="1"><formula>0</formula></cfRule>
                    <cfRule type="cellIs" operator="greaterThanOrEqual" priority="2"><formula>10</formula></cfRule>
                    <cfRule type="cellIs" operator="lessThanOrEqual" priority="3"><formula>100</formula></cfRule>
                    <cfRule type="expression" priority="4"><formula>B1&gt;5</formula></cfRule>
                  </conditionalFormatting>
                </worksheet>
                """,
            sharedStringsXml: """
                <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="1" uniqueCount="1">
                  <si><t>東京</t><rPh sb="0" eb="2"><t>トウキョウ</t></rPh></si>
                </sst>
                """,
            stylesXml: """
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <numFmts count="1">
                    <numFmt numFmtId="164" formatCode="(#,##0.00);[Red](#,##0.00)"/>
                  </numFmts>
                  <fonts count="1"><font/></fonts>
                  <fills count="1"><fill/></fills>
                  <borders count="1"><border/></borders>
                  <cellXfs count="3">
                    <xf numFmtId="0"/>
                    <xf numFmtId="0"><alignment horizontal="right"/><protection locked="0"/></xf>
                    <xf numFmtId="164"/>
                  </cellXfs>
                </styleSheet>
                """);
        WorkbookReadData wb = WorkbookReader.Read(xlsx);

        // Act
        FormulaValue phonetic = SpreadsheetFormulaEvaluator.EvaluateFormula(wb, "Sheet1", "PHONETIC(A1)");
        FormulaValue prot = SpreadsheetFormulaEvaluator.EvaluateFormula(wb, "Sheet1", "CELL(\"protect\",A1)");
        FormulaValue prefix = SpreadsheetFormulaEvaluator.EvaluateFormula(wb, "Sheet1", "CELL(\"prefix\",A1)");
        FormulaValue color = SpreadsheetFormulaEvaluator.EvaluateFormula(wb, "Sheet1", "CELL(\"color\",B1)");
        FormulaValue parens = SpreadsheetFormulaEvaluator.EvaluateFormula(wb, "Sheet1", "CELL(\"parentheses\",B1)");
        FormulaValue fmt = SpreadsheetFormulaEvaluator.EvaluateFormula(wb, "Sheet1", "CELL(\"format\",B1)");

        // Assert
        IReadOnlyList<SpreadsheetConditionalFormatRule> rules = wb["Sheet1"].ConditionalFormats;
        Assert.AreEqual(4, rules.Count);
        Assert.AreEqual(SpreadsheetConditionalFormatKind.CellIsNotEqual, rules[0].Kind);
        Assert.AreEqual(SpreadsheetConditionalFormatKind.CellIsGreaterThanOrEqual, rules[1].Kind);
        Assert.AreEqual(SpreadsheetConditionalFormatKind.CellIsLessThanOrEqual, rules[2].Kind);
        Assert.AreEqual(SpreadsheetConditionalFormatKind.Expression, rules[3].Kind);
        Assert.AreEqual("トウキョウ", phonetic.TextValue);
        Assert.AreEqual(0.0, prot.NumberValue, 1e-9);
        Assert.AreEqual("\"", prefix.TextValue);
        Assert.AreEqual(1.0, color.NumberValue, 1e-9);
        Assert.AreEqual(1.0, parens.NumberValue, 1e-9);
        Assert.AreEqual(",2", fmt.TextValue);
    }

    /// <summary>驗證 MathLatexParser 正確解析多字元定界符 \langle、\rangle、\lfloor、\rfloor、\lceil、\rceil。</summary>
    [TestMethod]
    public void Given_MultiCharLatexDelimiters_When_Parsed_Then_ProducesCorrectUnicodeDelimiters()
    {
        // Arrange
        const string latex = @"\left\langle x \right\rangle + \left\lfloor y \right\rfloor + \left\lceil z \right\rceil";

        // Act
        MathRowNode row = MathLatexParser.Parse(latex);

        // Assert
        List<MathDelimiterNode> delims = row.Children.OfType<MathDelimiterNode>().ToList();
        Assert.AreEqual(3, delims.Count);
        Assert.AreEqual("\u27E8", delims[0].OpenSymbol);
        Assert.AreEqual("\u27E9", delims[0].CloseSymbol);
        Assert.AreEqual("\u230A", delims[1].OpenSymbol);
        Assert.AreEqual("\u230B", delims[1].CloseSymbol);
        Assert.AreEqual("\u2308", delims[2].OpenSymbol);
        Assert.AreEqual("\u2309", delims[2].CloseSymbol);
    }

    /// <summary>驗證 PdfMathVectorRenderer 為 overbrace 與 underbrace 繪製真正的三次貝茲曲線大括號。</summary>
    [TestMethod]
    public void Given_OverbraceAndUnderbraceLatex_When_RenderedToPdfContentStream_Then_EmitsCubicBezierCurves()
    {
        // Arrange
        MathRowNode node = MathLatexParser.Parse(@"\overbrace{a+b} + \underbrace{c+d}");
        var sb = new StringBuilder();
        var reg = Pdf.Fonts.PdfFontFamilyRegistry.Create(
            Pdf.Fonts.PdfEmbeddedFontManager.Create(explicitFontBytes: null, autoDiscoverSystemFont: false));

        // Act
        PdfMathVectorRenderer.AppendEquationInRect(sb, node, 0, 0, 200, 60, 14, "000000", TextAlignment.Center, null, reg);

        // Assert
        string ops = sb.ToString();
        int bezierCount = ops.Split(" c ", StringSplitOptions.None).Length - 1;
        Assert.IsTrue(bezierCount >= 8, $"Expected at least 8 cubic Bezier segments for two braces, found {bezierCount}.");
    }

    /// <summary>驗證 DrawingMlImageEffectWriter 在點陣特效已烘焙時不再重複輸出 glow XML。</summary>
    [TestMethod]
    public void Given_RasterProcessedGlowOptions_When_BuildEffectList_Then_OmitsDuplicateGlowElement()
    {
        // Arrange
        var eff = new DocumentImageEffectOptions { GlowColorHex = "#0F6CBD", GlowRadiusPt = 6.0 };

        // Act
        XElement? baked = DrawingMlImageEffectWriter.BuildEffectList(eff, rasterProcessed: true);
        XElement? unbaked = DrawingMlImageEffectWriter.BuildEffectList(eff, rasterProcessed: false);

        // Assert
        Assert.IsNull(baked);
        Assert.IsNotNull(unbaked);
        Assert.IsTrue(unbaked.Elements().Any(e => e.Name.LocalName == "glow"));
    }

    /// <summary>驗證 OoxmlChartSvgRenderer 繪製水平堆疊長條圖時以累加 X 偏移量串接各數列矩形。</summary>
    [TestMethod]
    public void Given_HorizontalStackedBarChart_When_RenderedToSvg_Then_SecondSeriesStartsAtEndOfFirstSeries()
    {
        // Arrange
        XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        var doc = new XDocument(
            new XElement(C + "chartSpace",
                new XElement(C + "chart",
                    new XElement(C + "plotArea",
                        new XElement(C + "barChart",
                            new XElement(C + "barDir", new XAttribute("val", "bar")),
                            new XElement(C + "grouping", new XAttribute("val", "stacked")),
                            new XElement(C + "ser",
                                new XElement(C + "idx", new XAttribute("val", "0")),
                                new XElement(C + "tx", new XElement(C + "v", "S1")),
                                new XElement(C + "cat", new XElement(C + "strLit", new XElement(C + "pt", new XAttribute("idx", "0"), new XElement(C + "v", "Cat1")))),
                                new XElement(C + "val", new XElement(C + "numLit", new XElement(C + "pt", new XAttribute("idx", "0"), new XElement(C + "v", "40"))))),
                            new XElement(C + "ser",
                                new XElement(C + "idx", new XAttribute("val", "1")),
                                new XElement(C + "tx", new XElement(C + "v", "S2")),
                                new XElement(C + "val", new XElement(C + "numLit", new XElement(C + "pt", new XAttribute("idx", "0"), new XElement(C + "v", "60"))))))))));

        // Act
        string svg = OoxmlChartSvgRenderer.RenderChartSvg(doc);

        // Assert
        XDocument svgDoc = XDocument.Parse(svg);
        List<XElement> barRects = svgDoc.Root!.Elements()
            .Where(e => e.Name.LocalName == "rect" &&
                        double.Parse((string)e.Attribute("height")!, System.Globalization.CultureInfo.InvariantCulture) > 12.0)
            .Skip(1).ToList();
        Assert.AreEqual(2, barRects.Count);
        double x0 = double.Parse((string)barRects[0].Attribute("x")!, System.Globalization.CultureInfo.InvariantCulture);
        double w0 = double.Parse((string)barRects[0].Attribute("width")!, System.Globalization.CultureInfo.InvariantCulture);
        double x1 = double.Parse((string)barRects[1].Attribute("x")!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.AreEqual(x0 + w0, x1, 0.2);
    }

    /// <summary>驗證缺少 styles.xml 或樣式索引超出範圍時 ExcelStyleLookup.GetStyle 回傳 IsLocked=true 而非 default(false)。</summary>
    [TestMethod]
    public void Given_MissingStylesAndOutOfRangeStyleIndex_When_ReadingCell_Then_IsLockedDefaultsToTrue()
    {
        // Arrange
        byte[] xlsx = BuildCustomXlsx(
            sheetXml: """
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1" s="99"><v>123</v></c></row>
                  </sheetData>
                </worksheet>
                """);

        // Act
        ExcelStyleInfo emptyStyle = ExcelStyleLookup.Empty.GetStyle(5);
        WorkbookReadData wb = WorkbookReader.Read(xlsx);
        SpreadsheetCellData? cell = wb["Sheet1"].GetCell("A1");

        // Assert
        Assert.IsTrue(emptyStyle.IsLocked);
        Assert.IsNotNull(cell);
        Assert.IsTrue(cell.IsLocked);
    }

    /// <summary>驗證 SUBTOTAL/AGGREGATE 支援 _xlfn. 前綴與括號前空白之巢狀偵測、COUNT 忽略範圍內錯誤值及 InMemoryWorksheet.HiddenRows。</summary>
    [TestMethod]
    public void Given_XlfnNestedCallsErrorCellAndHiddenRows_When_EvaluatingSubtotalAndAggregate_Then_MatchesExcel()
    {
        // Arrange
        var hidden = new HashSet<int> { 2 };
        var sheet = new InMemoryWorksheet("Data", [
            Num(1, 1, 10),
            Num(2, 1, 100),
            new InMemorySpreadsheetCell(3, 1, SpreadsheetReadValueType.Empty, null, Formula: "_xlfn.AGGREGATE(9,1,A1:A1)"),
            new InMemorySpreadsheetCell(4, 1, SpreadsheetReadValueType.Empty, null, Formula: "SUBTOTAL (9, A1:A1)"),
            new InMemorySpreadsheetCell(5, 1, SpreadsheetReadValueType.Error, "#DIV/0!"),
            Num(6, 1, 20)
        ], hidden);

        // Act
        FormulaValue sum109 = SpreadsheetFormulaEvaluator.EvaluateFormula([sheet], "Data", "SUBTOTAL(109,A1:A4,A6)");
        FormulaValue count2 = SpreadsheetFormulaEvaluator.EvaluateFormula([sheet], "Data", "SUBTOTAL(2,A1:A6)");
        FormulaValue count102 = SpreadsheetFormulaEvaluator.EvaluateFormula([sheet], "Data", "SUBTOTAL(102,A1:A6)");

        // Assert
        Assert.AreEqual(30.0, sum109.NumberValue, 1e-9);
        Assert.AreEqual(3.0, count2.NumberValue, 1e-9);
        Assert.AreEqual(2.0, count102.NumberValue, 1e-9);
    }

    /// <summary>驗證溢出動態陣列可寫入已套用樣式的空白目標儲存格並保留原樣式屬性 s。</summary>
    [TestMethod]
    public void Given_StyledEmptySpillTargetCell_When_WorkbookBuilt_Then_WritesSpilledValueAndPreservesStyle()
    {
        // Arrange
        var wb = MorionDocument.CreateWorkbook()
            .AddSheet("Spill", ws =>
            {
                ws.Cell("A1", c => c.Formula("SEQUENCE(3,1,1,1)"));
                ws.Cell("A2", c => c.Fill("FFE699"));
            });

        // Act
        byte[] xlsx = wb.ToBytes();

        // Assert
        List<string> errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsx, OoxmlDocumentKind.Spreadsheet);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        var parts = ReadXmlParts(xlsx);
        XElement a2 = parts["xl/worksheets/sheet1.xml"].Descendants(S + "c").First(c => (string?)c.Attribute("r") == "A2");
        Assert.IsNotNull(a2.Attribute("s"));
        Assert.AreEqual("2", (string?)a2.Element(S + "v"));
    }

    /// <summary>驗證僅於 Word 表格儲存格內含清單編號時仍會輸出 word/numbering.xml 並通過驗證。</summary>
    [TestMethod]
    public void Given_WordDocumentWithNumberingOnlyInsideTableCell_When_Built_Then_EmitsNumberingPart()
    {
        // Arrange
        var doc = MorionDocument.CreateWord()
            .AddTable(t => t.AddRow(r => r.AddCell(c => c.AddParagraph(p =>
            {
                p.NumberingId = 1;
                p.NumberingLevel = 0;
                p.AddText("List item inside table");
            }))));

        // Act
        byte[] docx = doc.ToBytes();

        // Assert
        List<string> errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        var parts = ReadXmlParts(docx);
        Assert.IsTrue(parts.ContainsKey("word/numbering.xml"));
    }

    /// <summary>驗證 WordTemplateEditor.CreatePageSetupSnapshot 保留原文件之 WritingDirection。</summary>
    [TestMethod]
    public void Given_VerticalRtlWordDoc_When_TemplateEditorAppendsContent_Then_PreservesSectionWritingDirection()
    {
        // Arrange
        byte[] seed = MorionDocument.CreateWord()
            .WithPageSetup(ps => ps.VerticalRightToLeft())
            .AddParagraph("Vertical seed")
            .ToBytes();
        WordTemplateEditor editor = WordTemplateEditor.Open(seed);

        // Act
        editor.AppendTable(t => t.AddRow("Cell A"));
        byte[] updated = editor.ToBytes();

        // Assert
        var parts = ReadXmlParts(updated);
        XElement sectPr = parts["word/document.xml"].Descendants(W + "sectPr").Last();
        Assert.AreEqual("tbRl", (string?)sectPr.Element(W + "textDirection")?.Attribute(W + "val"));
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(updated, OoxmlDocumentKind.Word).Count);
    }

    /// <summary>驗證 SingleSlidePackageCodec 複製圖表子部件時註冊 Content_Types 且避免與既有內嵌活頁簿路徑衝突。</summary>
    [TestMethod]
    public void Given_TwoDecksWithCollidingChartSubParts_When_ImportingSlide_Then_RemapsPathsAndRegistersContentTypes()
    {
        // Arrange
        byte[] deckA = BuildDeckWithChartSubParts("DECK_A_XLSX", "DeckAStyle");
        byte[] deckB = BuildDeckWithChartSubParts("DECK_B_XLSX", "DeckBStyle");
        byte[] sldxB = SingleSlidePackageCodec.ExportSlide(deckB, slide1Based: 1);
        TemplatePackage targetPkg = TemplatePackage.Open(deckA, "ppt/presentation.xml");

        // Act
        SingleSlidePackageCodec.ImportSlideIntoPackage(targetPkg, sldxB, insertAt1Based: null);

        // Assert
        var xlsxParts = targetPkg.BinaryParts.Where(k => k.Key.StartsWith("ppt/embeddings/", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.AreEqual(2, xlsxParts.Count);
        Assert.IsTrue(xlsxParts.Any(k => Encoding.UTF8.GetString(k.Value) == "DECK_A_XLSX"));
        Assert.IsTrue(xlsxParts.Any(k => Encoding.UTF8.GetString(k.Value) == "DECK_B_XLSX"));
        string ctXml = targetPkg.XmlParts["[Content_Types].xml"].ToString();
        StringAssert.Contains(ctXml, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        StringAssert.Contains(ctXml, "application/vnd.ms-office.chartstyle+xml");
        Assert.AreEqual(2, targetPkg.XmlParts.Keys.Count(k => k.StartsWith("ppt/charts/style", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>驗證 Word 與 PowerPoint 內嵌 SVG 時同時輸出 PNG 備援與 asvg:svgBlip 擴充，並通過 OpenXmlValidator。</summary>
    [TestMethod]
    public void Given_SvgImage_When_EmbeddedInWordAndPresentation_Then_EmitsPngFallbackAndAsvgBlip()
    {
        // Arrange
        XNamespace Asvg = "http://schemas.microsoft.com/office/drawing/2016/SVG/main";
        byte[] svgBytes = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"100\" viewBox=\"0 0 200 100\"><rect width=\"200\" height=\"100\" fill=\"#0F6CBD\"/></svg>");

        // Act
        byte[] docx = MorionDocument.CreateWord().AddImage(svgBytes, i => i.AltText("Vector")).ToBytes();
        byte[] pptx = MorionDocument.CreatePresentation().AddSlide(s => s.Title("SVG").AddImage(svgBytes, 1, 2, 4, 2)).ToBytes();

        // Assert
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word).Count);
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation).Count);
        var wParts = ReadXmlParts(docx);
        var pParts = ReadXmlParts(pptx);
        Assert.AreEqual(1, wParts["word/document.xml"].Descendants(Asvg + "svgBlip").Count());
        Assert.AreEqual(1, pParts["ppt/slides/slide1.xml"].Descendants(Asvg + "svgBlip").Count());
        StringAssert.Contains(wParts["[Content_Types].xml"].ToString(), "image/png");
        StringAssert.Contains(wParts["[Content_Types].xml"].ToString(), "image/svg+xml");
        StringAssert.Contains(pParts["[Content_Types].xml"].ToString(), "image/png");
        StringAssert.Contains(pParts["[Content_Types].xml"].ToString(), "image/svg+xml");
    }

    private static byte[] BuildDeckWithChartSubParts(string xlsxPayload, string styleLabel)
    {
        byte[] basePptx = MorionDocument.CreatePresentation().AddSlide(s => s.Title("Chart Deck")).ToBytes();
        TemplatePackage pkg = TemplatePackage.Open(basePptx, "ppt/presentation.xml");
        pkg.XmlParts["ppt/charts/chart1.xml"] = XDocument.Parse("<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"/>");
        pkg.SetOverrideContentType("ppt/charts/chart1.xml", "application/vnd.openxmlformats-officedocument.drawingml.chart+xml");
        pkg.XmlParts["ppt/charts/style1.xml"] = XDocument.Parse($"<cs:chartStyle xmlns:cs=\"http://schemas.microsoft.com/office/drawing/2012/chartStyle\" id=\"{styleLabel}\"/>");
        pkg.SetOverrideContentType("ppt/charts/style1.xml", "application/vnd.ms-office.chartstyle+xml");
        pkg.BinaryParts["ppt/embeddings/Microsoft_Excel_Worksheet1.xlsx"] = Encoding.UTF8.GetBytes(xlsxPayload);
        pkg.EnsureDefaultContentType("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        pkg.AddRelationship("ppt/charts/chart1.xml", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/package", "../embeddings/Microsoft_Excel_Worksheet1.xlsx");
        pkg.AddRelationship("ppt/charts/chart1.xml", "http://schemas.microsoft.com/office/2011/relationships/chartStyle", "style1.xml");
        string chartRid = pkg.AddRelationship("ppt/slides/slide1.xml", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart", "../charts/chart1.xml");
        XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        pkg.GetRequiredXml("ppt/slides/slide1.xml").Root!.Element(P + "cSld")!.Element(P + "spTree")!.Add(
            new XElement(P + "graphicFrame",
                new XElement(P + "nvGraphicFramePr", new XElement(P + "cNvPr", new XAttribute("id", "99"), new XAttribute("name", "Chart 1")), new XElement(P + "cNvGraphicFramePr"), new XElement(P + "nvPr")),
                new XElement(P + "xfrm", new XElement(A + "off", new XAttribute("x", "0"), new XAttribute("y", "0")), new XElement(A + "ext", new XAttribute("cx", "1000000"), new XAttribute("cy", "1000000"))),
                new XElement(A + "graphic", new XElement(A + "graphicData", new XAttribute("uri", "http://schemas.openxmlformats.org/drawingml/2006/chart"), new XElement(C + "chart", new XAttribute(R + "id", chartRid))))));
        return pkg.ToBytes();
    }

    private static InMemorySpreadsheetCell Cell(int r, int c, string text) =>
        new(r, c, SpreadsheetReadValueType.Text, text);

    private static InMemorySpreadsheetCell Num(int r, int c, double val) =>
        new(r, c, SpreadsheetReadValueType.Number, val.ToString(System.Globalization.CultureInfo.InvariantCulture), NumericValue: val);

    private static InMemorySpreadsheetCell Bool(int r, int c, bool val) =>
        new(r, c, SpreadsheetReadValueType.Boolean, val ? "TRUE" : "FALSE", BoolValue: val);

    private static Dictionary<string, XDocument> ReadXmlParts(byte[] zipBytes)
    {
        var map = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = entry.Open();
                map[entry.FullName.Replace('\\', '/').TrimStart('/')] = XDocument.Load(s);
            }
        }
        return map;
    }

    private static byte[] BuildCustomXlsx(string sheetXml, string? sharedStringsXml = null, string? stylesXml = null)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddEntry(zip, "[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                </Types>
                """);
            AddEntry(zip, "_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);
            AddEntry(zip, "xl/workbook.xml", """
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets><sheet name="Sheet1" sheetId="1" r:id="rId1"/></sheets>
                </workbook>
                """);
            AddEntry(zip, "xl/_rels/workbook.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                </Relationships>
                """);
            AddEntry(zip, "xl/worksheets/sheet1.xml", sheetXml);
            if (sharedStringsXml is not null) AddEntry(zip, "xl/sharedStrings.xml", sharedStringsXml);
            if (stylesXml is not null) AddEntry(zip, "xl/styles.xml", stylesXml);
        }
        return ms.ToArray();
    }

    private static void AddEntry(ZipArchive zip, string path, string content)
    {
        ZipArchiveEntry entry = zip.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
