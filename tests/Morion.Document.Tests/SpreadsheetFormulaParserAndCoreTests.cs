using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document</c> Excel 公式詞法分析器、遞迴下降 AST 解析器、
/// 動態陣列溢位 (<c>#SPILL!</c> / <c>#</c>)、陣列廣播、參考代數（聯集／交集／3D／整欄整列）、
/// <c>&lt;definedNames&gt;</c>、Excel Table 結構化參照、<c>LET</c>/<c>LAMBDA</c> 與決定性求值選項。
/// </summary>
[TestClass]
public sealed class SpreadsheetFormulaParserAndCoreTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private sealed class FixedTimeProvider(DateTimeOffset fixedUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => fixedUtc;
    }

    /// <summary>
    /// 測試詞法與語法解析器對科學記號、字串逸出、引號工作表、3D 跨表、整欄整列、省略引數與 <c>_xlfn.</c> 前綴產生正確 AST。
    /// </summary>
    [TestMethod]
    public void Given_ComplexExcelFormulaSyntax_When_ParsingToAst_Then_ProducesExpectedImmutableNodes()
    {
        // Arrange
        const string f1 = "=1.5E-3 + .5";
        const string f2 = "=\"He said \"\"Hi\"\"\"";
        const string f3 = "=_xlfn.XLOOKUP(\"k\", 'Q1''s Data'!$A$1:$A$5, 'Sheet 1:Sheet 3'!B1:B5, , 2)";
        const string f4 = "=_xlfn.SINGLE(A1:A5)";
        const string f5 = "=SUM(Sheet1:Sheet3!A:C, $2:$10)";

        // Act
        FormulaParseResult r1 = SpreadsheetFormulaParser.Parse(f1);
        FormulaParseResult r2 = SpreadsheetFormulaParser.Parse(f2);
        FormulaParseResult r3 = SpreadsheetFormulaParser.Parse(f3);
        FormulaParseResult r4 = SpreadsheetFormulaParser.Parse(f4);
        FormulaParseResult r5 = SpreadsheetFormulaParser.Parse(f5);

        // Assert
        Assert.IsTrue(r1.Success);
        var bin1 = (FormulaBinaryExpression)r1.Root!;
        Assert.AreEqual(FormulaBinaryOperator.Add, bin1.Operator);
        Assert.AreEqual(0.0015, ((FormulaLiteralExpression)bin1.Left).Value.NumberValue, 1e-12);
        Assert.AreEqual(0.5, ((FormulaLiteralExpression)bin1.Right).Value.NumberValue, 1e-12);

        Assert.IsTrue(r2.Success);
        Assert.AreEqual("He said \"Hi\"", ((FormulaLiteralExpression)r2.Root!).Value.TextValue);

        Assert.IsTrue(r3.Success);
        var call3 = (FormulaFunctionCallExpression)r3.Root!;
        Assert.AreEqual("XLOOKUP", call3.FunctionName);
        Assert.AreEqual("_xlfn.XLOOKUP", call3.RawFunctionName);
        Assert.AreEqual(5, call3.Arguments.Count);
        var qRange = (FormulaRangeReferenceExpression)call3.Arguments[1];
        Assert.AreEqual("Q1's Data", qRange.StartSheet);
        var d3Range = (FormulaRangeReferenceExpression)call3.Arguments[2];
        Assert.AreEqual("Sheet 1", d3Range.StartSheet);
        Assert.AreEqual("Sheet 3", d3Range.EndSheet);
        Assert.IsInstanceOfType<FormulaOmittedArgumentExpression>(call3.Arguments[3]);

        Assert.IsTrue(r4.Success);
        Assert.IsInstanceOfType<FormulaImplicitIntersectionExpression>(r4.Root);

        Assert.IsTrue(r5.Success);
        var call5 = (FormulaFunctionCallExpression)r5.Root!;
        var fullCol = (FormulaRangeReferenceExpression)call5.Arguments[0];
        var fullRow = (FormulaRangeReferenceExpression)call5.Arguments[1];
        Assert.IsTrue(fullCol.IsFullColumn);
        Assert.AreEqual("Sheet1", fullCol.StartSheet);
        Assert.AreEqual("Sheet3", fullCol.EndSheet);
        Assert.IsTrue(fullRow.IsFullRow);
        Assert.AreEqual(2, fullRow.StartRow);
        Assert.AreEqual(10, fullRow.EndRow);
    }

    /// <summary>
    /// 測試 <see cref="SpreadsheetFormulaParser.NormalizeFunctionName"/> 能剝除 <c>_xlfn.</c>、<c>_xlfn._xlws.</c> 與 <c>_xlfn._xlpm.</c> 前綴。
    /// </summary>
    [TestMethod]
    [DataRow("_xlfn.XLOOKUP", "XLOOKUP")]
    [DataRow("_xlfn._xlws.FILTER", "FILTER")]
    [DataRow("_xlfn._xlpm.param1", "PARAM1")]
    [DataRow("sum", "SUM")]
    public void Given_PrefixedExcelFunctionNames_When_Normalizing_Then_ReturnsCanonicalUppercaseName(string raw, string expected)
    {
        // Arrange
        // Act
        string actual = SpreadsheetFormulaParser.NormalizeFunctionName(raw);

        // Assert
        Assert.AreEqual(expected, actual);
    }

    /// <summary>
    /// 測試全部 14 種標準 Excel 錯誤常值皆可正確詞法化、解析為 <see cref="FormulaErrorExpression"/> 並求值保留錯誤碼。
    /// </summary>
    [TestMethod]
    [DataRow("#NULL!")]
    [DataRow("#DIV/0!")]
    [DataRow("#VALUE!")]
    [DataRow("#REF!")]
    [DataRow("#NAME?")]
    [DataRow("#NUM!")]
    [DataRow("#N/A")]
    [DataRow("#GETTING_DATA")]
    [DataRow("#SPILL!")]
    [DataRow("#CALC!")]
    [DataRow("#FIELD!")]
    [DataRow("#BLOCKED!")]
    [DataRow("#CONNECT!")]
    [DataRow("#UNKNOWN!")]
    public void Given_All14ExcelErrorLiterals_When_ParsingAndEvaluating_Then_PreservesCanonicalErrorCode(string errorLiteral)
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("S1", [])];

        // Act
        FormulaParseResult parsed = SpreadsheetFormulaParser.Parse("=" + errorLiteral);
        FormulaValue evaluated = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=" + errorLiteral);

        // Assert
        Assert.IsTrue(parsed.Success);
        Assert.IsInstanceOfType<FormulaErrorExpression>(parsed.Root);
        Assert.AreEqual(errorLiteral, ((FormulaErrorExpression)parsed.Root!).ErrorCode);
        Assert.AreEqual(FormulaValueKind.Error, evaluated.Kind);
        Assert.AreEqual(errorLiteral, evaluated.ErrorCode);
    }

    /// <summary>
    /// 測試 Excel 運算子優先序：一元負號高於次方 (<c>-2^2 = 4</c>)、二元減號低於次方 (<c>0-2^2 = -4</c>)、次方左結合 (<c>2^3^2 = 64</c>)。
    /// </summary>
    [TestMethod]
    [DataRow("=-2^2", 4.0)]
    [DataRow("=0-2^2", -4.0)]
    [DataRow("=2^3^2", 64.0)]
    [DataRow("=2^3^2 + 1", 65.0)]
    [DataRow("=-10%", -0.1)]
    [DataRow("=(10+5)%", 0.15)]
    public void Given_ExcelPrecedenceFormulas_When_Evaluating_Then_FollowsExactExcelPrecedenceAndAssociativity(
        string formula,
        double expected)
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("P", [])];

        // Act
        FormulaValue actual = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "P", formula);

        // Assert
        Assert.AreEqual(FormulaValueKind.Number, actual.Kind);
        Assert.AreEqual(expected, actual.NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試 2D 陣列常數解析與求值，以及陣列廣播（純量乘陣列、1xN 與 Mx1 外積廣播、不等長陣列補 <c>#N/A</c>）。
    /// </summary>
    [TestMethod]
    public void Given_2DArrayConstantsAndBroadcastingOps_When_Evaluating_Then_ComputesElementwiseAndOuterBroadcastMatrices()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("Arr", [])];

        // Act
        FormulaValue literal = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Arr", "={1,2,3;4,5,6}");
        FormulaValue sumLit = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Arr", "=SUM({1,2,3;4,5,6})");
        FormulaValue outer = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Arr", "={10;20;30}+{1,2}");
        FormulaValue mismatch = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Arr", "={1;2}+{10;20;30}");
        FormulaValue negated = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Arr", "=-{2,4}");

        // Assert
        Assert.AreEqual(FormulaValueKind.Array, literal.Kind);
        Assert.AreEqual(2, literal.RowCount);
        Assert.AreEqual(3, literal.ColumnCount);
        Assert.AreEqual(6.0, literal.AsArray()[1, 2].NumberValue, 1e-9);
        Assert.AreEqual(1.0, literal.AsScalar().NumberValue, 1e-9);
        Assert.AreEqual(21.0, sumLit.NumberValue, 1e-9);

        Assert.AreEqual(3, outer.RowCount);
        Assert.AreEqual(2, outer.ColumnCount);
        FormulaValue[,] outerMat = outer.AsArray();
        Assert.AreEqual(11.0, outerMat[0, 0].NumberValue, 1e-9);
        Assert.AreEqual(22.0, outerMat[1, 1].NumberValue, 1e-9);
        Assert.AreEqual(32.0, outerMat[2, 1].NumberValue, 1e-9);

        FormulaValue[,] misMat = mismatch.AsArray();
        Assert.AreEqual(11.0, misMat[0, 0].NumberValue, 1e-9);
        Assert.AreEqual(22.0, misMat[1, 0].NumberValue, 1e-9);
        Assert.AreEqual(FormulaValue.NotAvailableError, misMat[2, 0].ErrorCode);

        FormulaValue[,] negMat = negated.AsArray();
        Assert.AreEqual(-2.0, negMat[0, 0].NumberValue, 1e-9);
        Assert.AreEqual(-4.0, negMat[0, 1].NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試動態陣列溢位至空相鄰儲存格、<c>A1#</c> 溢位參照求值、XML 寫回通過 OpenXML SDK 驗證，以及遇到阻擋時回報 <c>#SPILL!</c>。
    /// </summary>
    [TestMethod]
    public void Given_DynamicArraySpillAndBlockedSpill_When_EvaluatingInMemoryAndWorkbookXml_Then_SpillsValuesResolvesHashAndReportsSpillError()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> spillSheets =
        [
            new("Spill",
            [
                new(1, 1, SpreadsheetReadValueType.Empty, null, Formula: "={10;20;30}"),
                new(1, 2, SpreadsheetReadValueType.Empty, null, Formula: "=SUM(A1#)"),
                new(2, 2, SpreadsheetReadValueType.Empty, null, Formula: "=A2 + A3")
            ]),
            new("Blocked",
            [
                new(1, 1, SpreadsheetReadValueType.Empty, null, Formula: "={10;20;30}"),
                new(2, 1, SpreadsheetReadValueType.Number, "99", NumericValue: 99.0),
                new(1, 2, SpreadsheetReadValueType.Empty, null, Formula: "=SUM(A1#)")
            ])
        ];

        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("SpillXml", ws => ws
                .Cell("A1", c => c.Formula("={10;20;30}"))
                .Cell("B1", c => c.Formula("=SUM(A1#)")))
            .ToBytes();

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> map =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(spillSheets);
        byte[] recalculated = SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(xlsx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(recalculated, OoxmlDocumentKind.Spreadsheet);
        WorksheetReadData wsXml = WorkbookReader.Read(recalculated).GetSheet("SpillXml");

        // Assert
        Assert.AreEqual(10.0, map[("Spill", 1, 1)].NumberValue, 1e-9);
        Assert.AreEqual(20.0, map[("Spill", 2, 1)].NumberValue, 1e-9);
        Assert.AreEqual(30.0, map[("Spill", 3, 1)].NumberValue, 1e-9);
        Assert.AreEqual(60.0, map[("Spill", 1, 2)].NumberValue, 1e-9);
        Assert.AreEqual(50.0, map[("Spill", 2, 2)].NumberValue, 1e-9);

        Assert.AreEqual(FormulaValue.SpillError, map[("Blocked", 1, 1)].ErrorCode);
        Assert.AreEqual(FormulaValue.SpillError, map[("Blocked", 1, 2)].ErrorCode);

        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(10.0, wsXml.GetCell("A1")!.TryGetDouble(out double x1) ? x1 : -1, 1e-9);
        Assert.AreEqual(20.0, wsXml.GetCell("A2")!.TryGetDouble(out double x2) ? x2 : -1, 1e-9);
        Assert.AreEqual(30.0, wsXml.GetCell("A3")!.TryGetDouble(out double x3) ? x3 : -1, 1e-9);
        Assert.AreEqual(60.0, wsXml.GetCell("B1")!.TryGetDouble(out double xb1) ? xb1 : -1, 1e-9);
    }

    /// <summary>
    /// 測試參考代數：聯集 <c>(A1:A2, C1:C2)</c>、交集 <c>A1:B3 B2:C4</c>、無交集回傳 <c>#NULL!</c>、
    /// 3D 跨表加總 <c>SUM(Sheet1:Sheet3!A1)</c>、整欄整列加總 <c>SUM(A:A)</c> / <c>SUM(1:1)</c> 與隱式交集 <c>@</c>。
    /// </summary>
    [TestMethod]
    public void Given_UnionIntersection3DFullColRowAndImplicitIntersection_When_Evaluating_Then_ComputesExactReferenceAlgebraResults()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Sheet1",
            [
                new(1, 1, SpreadsheetReadValueType.Number, "1", NumericValue: 1.0),
                new(1, 2, SpreadsheetReadValueType.Number, "2", NumericValue: 2.0),
                new(1, 3, SpreadsheetReadValueType.Number, "3", NumericValue: 3.0),
                new(2, 1, SpreadsheetReadValueType.Number, "10", NumericValue: 10.0),
                new(2, 2, SpreadsheetReadValueType.Number, "20", NumericValue: 20.0),
                new(2, 3, SpreadsheetReadValueType.Number, "30", NumericValue: 30.0),
                new(3, 1, SpreadsheetReadValueType.Number, "100", NumericValue: 100.0),
                new(3, 2, SpreadsheetReadValueType.Number, "200", NumericValue: 200.0),
                new(2, 5, SpreadsheetReadValueType.Empty, null, Formula: "=@A1:A3"),
                new(3, 5, SpreadsheetReadValueType.Empty, null, Formula: "=_xlfn.SINGLE(B1:B3)")
            ]),
            new("Sheet2",
            [
                new(1, 1, SpreadsheetReadValueType.Number, "50", NumericValue: 50.0)
            ]),
            new("Sheet3",
            [
                new(1, 1, SpreadsheetReadValueType.Number, "100", NumericValue: 100.0)
            ])
        ];

        // Act
        FormulaValue unionSum = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Sheet1", "=SUM((A1:A2, C1:C2))");
        FormulaValue interSum = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Sheet1", "=SUM(A1:B3 B2:C4)");
        FormulaValue disjointErr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Sheet1", "=SUM(A1:A2 C1:C2)");
        FormulaValue sum3D = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Sheet1", "=SUM(Sheet1:Sheet3!A1)");
        FormulaValue sumFullCol = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Sheet1", "=SUM(A:A)");
        FormulaValue sumFullRow = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Sheet1", "=SUM(1:1)");
        FormulaValue dynRange = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Sheet1", "=SUM(INDEX(A1:C3,1,1):INDEX(A1:C3,2,2))");
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> all =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(44.0, unionSum.NumberValue, 1e-9);
        Assert.AreEqual(220.0, interSum.NumberValue, 1e-9);
        Assert.AreEqual(FormulaValue.NullError, disjointErr.ErrorCode);
        Assert.AreEqual(151.0, sum3D.NumberValue, 1e-9);
        Assert.AreEqual(111.0, sumFullCol.NumberValue, 1e-9);
        Assert.AreEqual(6.0, sumFullRow.NumberValue, 1e-9);
        Assert.AreEqual(33.0, dynRange.NumberValue, 1e-9);
        Assert.AreEqual(10.0, all[("Sheet1", 2, 5)].NumberValue, 1e-9);
        Assert.AreEqual(200.0, all[("Sheet1", 3, 5)].NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試 <see cref="WorkbookReader.Read(byte[])"/> 解析 <c>&lt;definedNames&gt;</c>（全域與工作表區域）並由公式引擎求值。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithDefinedNames_When_ReadingAndEvaluatingFormulas_Then_ResolvesGlobalAndSheetScopedDefinedNames()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Rates", ws => ws
                .AddRow(100, 200)
                .AddRow(300, 400))
            .AddSheet("LocalSheet", ws => ws
                .AddRow(10))
            .ToBytes();

        byte[] withNames = MutateZipXml(baseXlsx, "xl/workbook.xml", doc =>
        {
            XElement root = doc.Root!;
            var definedNames = new XElement(S + "definedNames",
                new XElement(S + "definedName", new XAttribute("name", "TaxRate"), "0.08"),
                new XElement(S + "definedName", new XAttribute("name", "PriceRange"), "Rates!$A$1:$B$2"),
                new XElement(S + "definedName", new XAttribute("name", "Bonus"), "5"),
                new XElement(S + "definedName", new XAttribute("name", "Bonus"), new XAttribute("localSheetId", "1"), "25"));
            root.Element(S + "sheets")!.AddAfterSelf(definedNames);
        });

        // Act
        WorkbookReadData wb = WorkbookReader.Read(withNames);
        FormulaValue totalWithTax = SpreadsheetFormulaEvaluator.EvaluateFormula(wb, "Rates", "=SUM(PriceRange) * (1 + TaxRate)");
        FormulaValue globalBonus = SpreadsheetFormulaEvaluator.EvaluateFormula(wb, "Rates", "=Bonus");
        FormulaValue localBonus = SpreadsheetFormulaEvaluator.EvaluateFormula(wb, "LocalSheet", "=A1 + Bonus");

        // Assert
        Assert.AreEqual(4, wb.DefinedNames.Count);
        Assert.AreEqual(1080.0, totalWithTax.NumberValue, 1e-9);
        Assert.AreEqual(5.0, globalBonus.NumberValue, 1e-9);
        Assert.AreEqual(35.0, localBonus.NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試 <see cref="WorkbookReader.Read(byte[])"/> 解析工作表 <c>&lt;tableParts&gt;</c> 與 <c>xl/tables/table*.xml</c>，
    /// 並正確求值 <c>Sales[Amount]</c>、<c>[@Qty]*[@[Unit Price]]</c> 與 <c>Sales[#Headers]</c> 結構化參照。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithExcelTableAndStructuredRefs_When_ReadingAndEvaluating_Then_ResolvesTableColumnsAndThisRowFormulas()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Orders", ws => ws
                .AddRow("Item", "Qty", "Unit Price", "Amount")
                .AddRow("Widget", 3, 10, null)
                .AddRow("Gadget", 5, 20, null)
                .Cell("D2", c => c.Formula("=[@Qty]*[@[Unit Price]]"))
                .Cell("D3", c => c.Formula("=[@Qty]*[@[Unit Price]]"))
                .Cell("E1", c => c.Formula("=SUM(Sales[Amount])"))
                .Cell("E2", c => c.Formula("=INDEX(Sales[#Headers], 1, 3)"))
                .AddExcelTable("Sales", "A1:D3"))
            .ToBytes();

        // Act
        WorkbookReadData wb = WorkbookReader.Read(xlsx);
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> evaluated =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(wb);

        // Assert
        Assert.AreEqual(1, wb.Tables.Count);
        SpreadsheetTableMetadata tbl = wb.Tables[0];
        Assert.AreEqual("Sales", tbl.Name);
        Assert.AreEqual("Orders", tbl.SheetName);
        Assert.AreEqual("A1:D3", tbl.RefA1);
        Assert.IsTrue(tbl.HasHeaderRow);
        Assert.AreEqual(4, tbl.ColumnNames.Count);

        Assert.AreEqual(30.0, evaluated[("Orders", 2, 4)].NumberValue, 1e-9);
        Assert.AreEqual(100.0, evaluated[("Orders", 3, 4)].NumberValue, 1e-9);
        Assert.AreEqual(130.0, evaluated[("Orders", 1, 5)].NumberValue, 1e-9);
        Assert.AreEqual("Unit Price", evaluated[("Orders", 2, 5)].TextValue);
    }

    /// <summary>
    /// 測試 <c>LET</c>、<c>LAMBDA</c> 鏈式呼叫 (<c>LAMBDA(x,x*2)(5)</c>)、閉包擷取、<c>ISOMITTED</c> 與遞迴深度上限保護。
    /// </summary>
    [TestMethod]
    public void Given_LetLambdaAndIsOmittedFormulas_When_Evaluating_Then_SupportsLexicalScopeClosuresAndRecursionLimit()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("Fn", [])];
        var lowDepthOpts = new FormulaEvaluationOptions(MaxRecursionDepth: 4);

        // Act
        FormulaValue directInvoke = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Fn", "=LAMBDA(x, x*2)(5)");
        FormulaValue letLambda = SpreadsheetFormulaEvaluator.EvaluateFormula(
            sheets, "Fn", "=_xlfn.LET(_xlpm.base, 10, _xlpm.fn, _xlfn.LAMBDA(_xlpm.x, _xlpm.y, IF(_xlfn.ISOMITTED(_xlpm.y), _xlpm.x + _xlpm.base, _xlpm.x + _xlpm.y)), _xlpm.fn(5) + _xlpm.fn(5, 2))");
        FormulaValue deepRecursion = SpreadsheetFormulaEvaluator.EvaluateFormula(
            sheets, "Fn", "=LET(f, LAMBDA(self, n, IF(n<=0, 0, self(self, n-1))), f(f, 10))", lowDepthOpts);
        FormulaValue bareLambda = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Fn", "=LAMBDA(x, x+1)");

        // Assert
        Assert.AreEqual(10.0, directInvoke.NumberValue, 1e-9);
        Assert.AreEqual(22.0, letLambda.NumberValue, 1e-9);
        Assert.AreEqual(FormulaValue.NumError, deepRecursion.ErrorCode);
        Assert.IsTrue(bareLambda.IsLambda);
        Assert.AreEqual(FormulaValue.CalcError, SpreadsheetFormulaEvaluator.FormatFormulaDisplayValue(bareLambda));
    }

    /// <summary>
    /// 測試 <see cref="FormulaEvaluationOptions"/> 之固定 <see cref="TimeProvider"/> 與 <c>RandomSeed</c> SplitMix64 決定性輸出，
    /// 以及 1900 序列值 60 閏年與 1904 日期換算輔助方法。
    /// </summary>
    [TestMethod]
    public void Given_FormulaEvaluationOptionsAndDateSerialHelpers_When_Executing_Then_ProducesDeterministicSequencesAndExactDates()
    {
        // Arrange
        var fixedTime = new DateTimeOffset(2026, 6, 15, 12, 30, 0, TimeSpan.Zero);
        var opts1 = new FormulaEvaluationOptions(TimeProvider: new FixedTimeProvider(fixedTime), RandomSeed: 123456789UL);
        var opts2 = new FormulaEvaluationOptions(TimeProvider: new FixedTimeProvider(fixedTime), RandomSeed: 123456789UL);
        WorkbookReadData wb = new(WorkbookReadMetadata.Empty, isDate1904: false, Array.Empty<WorksheetReadData>());

        // Act
        var ctx1 = new EvalContext(wb, opts1);
        var ctx2 = new EvalContext(wb, opts2);
        double[] seq1 = [ctx1.NextDouble(), ctx1.NextDouble(), ctx1.NextDouble()];
        double[] seq2 = [ctx2.NextDouble(), ctx2.NextDouble(), ctx2.NextDouble()];
        bool ok60 = SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(60.0, isDate1904: false, out int y60, out int m60, out int d60);
        bool ok1904 = SpreadsheetFormulaEvaluator.ExcelSerialToDateTime(1.0, isDate1904: true, out DateTime dt1904);
        double serial61 = SpreadsheetFormulaEvaluator.DateTimeToExcelSerial(new DateTime(1900, 3, 1), isDate1904: false);

        // Assert
        Assert.AreEqual(fixedTime, ctx1.TimeProvider.GetUtcNow());
        CollectionAssert.AreEqual(seq1, seq2);
        Assert.IsTrue(seq1[0] is >= 0.0 and < 1.0 && seq1[0] != seq1[1]);
        Assert.IsTrue(ok60);
        Assert.AreEqual((1900, 2, 29), (y60, m60, d60));
        Assert.IsTrue(ok1904);
        Assert.AreEqual(new DateTime(1904, 1, 2), dt1904);
        Assert.AreEqual(61.0, serial61, 1e-9);
    }

    /// <summary>
    /// 測試 <c>COUNTIF</c> / <c>MatchesCriteria</c> 支援逸出萬用字元 (<c>~*</c>、<c>~?</c>、<c>~~</c>) 與解析錯誤回傳明確位置。
    /// </summary>
    [TestMethod]
    public void Given_EscapedWildcardCriteriaAndInvalidFormulaSyntax_When_EvaluatingAndParsing_Then_MatchesLiteralsAndReportsSyntaxError()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Wild",
            [
                new(1, 1, SpreadsheetReadValueType.Text, "a*b"),
                new(2, 1, SpreadsheetReadValueType.Text, "axb"),
                new(3, 1, SpreadsheetReadValueType.Text, "a?b"),
                new(4, 1, SpreadsheetReadValueType.Text, "a~b")
            ])
        ];

        // Act
        FormulaValue starLiteral = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Wild", "=COUNTIF(A1:A4, \"a~*b\")");
        FormulaValue qLiteral = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Wild", "=COUNTIF(A1:A4, \"a~?b\")");
        FormulaValue tildeLiteral = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Wild", "=COUNTIF(A1:A4, \"a~~b\")");
        FormulaParseResult badParse = SpreadsheetFormulaParser.Parse("=SUM(A1:A2");

        // Assert
        Assert.AreEqual(1.0, starLiteral.NumberValue, 1e-9);
        Assert.AreEqual(1.0, qLiteral.NumberValue, 1e-9);
        Assert.AreEqual(1.0, tildeLiteral.NumberValue, 1e-9);
        Assert.IsFalse(badParse.Success);
        Assert.IsNotNull(badParse.ErrorMessage);
        StringAssert.Contains(badParse.ErrorMessage, "')'", StringComparison.Ordinal);
    }

    private static byte[] MutateZipXml(byte[] zipBytes, string entryPath, Action<XDocument> mutator)
    {
        using var inMs = new MemoryStream(zipBytes, writable: false);
        using var inZip = new ZipArchive(inMs, ZipArchiveMode.Read);
        using var outMs = new MemoryStream(zipBytes.Length + 1024);
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry src in inZip.Entries)
            {
                ZipArchiveEntry dst = outZip.CreateEntry(src.FullName, CompressionLevel.Optimal);
                if (string.Equals(src.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase))
                {
                    XDocument doc;
                    using (Stream s = src.Open()) doc = XDocument.Load(s);
                    mutator(doc);
                    using Stream ds = dst.Open();
                    using var writer = new StreamWriter(ds, Utf8NoBom, leaveOpen: true);
                    doc.Save(writer);
                }
                else
                {
                    using Stream ss = src.Open();
                    using Stream ds = dst.Open();
                    ss.CopyTo(ds);
                }
            }
        }
        return outMs.ToArray();
    }
}
