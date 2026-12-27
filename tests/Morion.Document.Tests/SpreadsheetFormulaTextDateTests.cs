using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document</c> Wave 2B Excel 文字、正規表示式、格式引擎、XML XPath 與 25 個日期時間函式之決定性求值。
/// </summary>
[TestClass]
public sealed class SpreadsheetFormulaTextDateTests
{
    private sealed class FixedTimeProvider(DateTimeOffset fixedUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => fixedUtc;
    }

    private static FormulaValue Eval(string formula, IReadOnlyList<InMemoryWorksheet>? sheets = null, FormulaEvaluationOptions? options = null)
    {
        IReadOnlyList<InMemoryWorksheet> target = sheets ?? [new("S1", [])];
        return SpreadsheetFormulaEvaluator.EvaluateFormula(target, target[0].Name, formula, options);
    }

    /// <summary>
    /// 測試核心文字串接、擷取、長度、大小寫、清除、取代與重複函式。
    /// </summary>
    [TestMethod]
    public void Given_CoreTextFormulas_When_Evaluating_Then_ReturnsExactExcelTextResults()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("S1",
            [
                new(1, 1, SpreadsheetReadValueType.Text, "Alpha"),
                new(2, 1, SpreadsheetReadValueType.Empty, null),
                new(3, 1, SpreadsheetReadValueType.Text, "Beta"),
                new(4, 1, SpreadsheetReadValueType.Text, "Gamma")
            ])
        ];

        // Act & Assert
        Assert.AreEqual("AlphaBetaGamma", Eval("=CONCAT(A1:A4)", sheets).TextValue);
        Assert.AreEqual("Alpha-Beta-Gamma", Eval("=TEXTJOIN(\"-\", TRUE, A1:A4)", sheets).TextValue);
        Assert.AreEqual("Alpha--Beta-Gamma", Eval("=TEXTJOIN(\"-\", FALSE, A1:A4)", sheets).TextValue);
        Assert.AreEqual("Alpha|Beta:Gamma", Eval("=TEXTJOIN({\"|\",\":\"}, TRUE, A1:A4)", sheets).TextValue);

        FormulaValue concatBroadcast = Eval("=CONCATENATE({\"X\";\"Y\"}, \"-\", {1;2})");
        Assert.AreEqual(FormulaValueKind.Array, concatBroadcast.Kind);
        Assert.AreEqual("X-1", concatBroadcast.AsArray()[0, 0].TextValue);
        Assert.AreEqual("Y-2", concatBroadcast.AsArray()[1, 0].TextValue);

        Assert.AreEqual("Hello World 2Nd", Eval("=PROPER(\"hello WORLD 2nd\")").TextValue);
        Assert.AreEqual("ab cd", Eval("=TRIM(\"  ab   cd  \")").TextValue);
        Assert.AreEqual("CleanText", Eval("=CLEAN(CHAR(7) & \"Clean\" & CHAR(10) & \"Text\")").TextValue);
        Assert.AreEqual("ha-ha-ha-", Eval("=REPT(\"ha-\", 3)").TextValue);
        Assert.IsTrue(Eval("=EXACT(\"Abc\", \"Abc\")").BooleanValue);
        Assert.IsFalse(Eval("=EXACT(\"Abc\", \"abc\")").BooleanValue);
        Assert.AreEqual("a-X-a-a", Eval("=SUBSTITUTE(\"a-a-a-a\", \"a\", \"X\", 2)").TextValue);
        Assert.AreEqual("abXYef", Eval("=REPLACE(\"abcdef\", 3, 2, \"XY\")").TextValue);
        Assert.AreEqual("€", Eval("=CHAR(128)").TextValue);
        Assert.AreEqual(128.0, Eval("=CODE(\"€\")").NumberValue, 1e-12);
        Assert.AreEqual(65.0, Eval("=CODE(\"ABC\")").NumberValue, 1e-12);
        Assert.AreEqual("😀", Eval("=UNICHAR(128512)").TextValue);
        Assert.AreEqual(128512.0, Eval("=UNICODE(\"😀\")").NumberValue, 1e-12);
        Assert.AreEqual("hi", Eval("=T(\"hi\")").TextValue);
        Assert.AreEqual(string.Empty, Eval("=T(123)").TextValue);
        Assert.AreEqual(1.0, Eval("=N(TRUE)").NumberValue, 1e-12);
        Assert.AreEqual(0.0, Eval("=N(\"abc\")").NumberValue, 1e-12);
        Assert.AreEqual("AlphaBetaGamma", Eval("=PHONETIC(A1:A4)", sheets).TextValue);
    }

    /// <summary>
    /// 測試 DBCS 位元組文字函式 (<c>LENB</c>/<c>LEFTB</c>/<c>RIGHTB</c>/<c>MIDB</c>/<c>FINDB</c>/<c>SEARCHB</c>/<c>REPLACEB</c>) 與 <c>ASC</c>/<c>DBCS</c>/<c>JIS</c>。
    /// </summary>
    [TestMethod]
    public void Given_DbcsAndByteTextFormulas_When_Evaluating_Then_HandlesDoubleByteAndWidthConversion()
    {
        // Arrange & Act & Assert
        Assert.AreEqual(5.0, Eval("=LENB(\"A中文\")").NumberValue, 1e-12);
        Assert.AreEqual("A中", Eval("=LEFTB(\"A中文\", 3)").TextValue);
        Assert.AreEqual("文", Eval("=RIGHTB(\"A中文\", 2)").TextValue);
        Assert.AreEqual("中", Eval("=MIDB(\"A中文\", 2, 2)").TextValue);
        Assert.AreEqual(4.0, Eval("=FINDB(\"文\", \"A中文\")").NumberValue, 1e-12);
        Assert.AreEqual(4.0, Eval("=SEARCHB(\"文\", \"A中文\")").NumberValue, 1e-12);
        Assert.AreEqual("AX文", Eval("=REPLACEB(\"A中文\", 2, 2, \"X\")").TextValue);

        Assert.AreEqual("ABC 123", Eval("=ASC(\"ＡＢＣ　１２３\")").TextValue);
        Assert.AreEqual("ＡＢＣ　１２３", Eval("=DBCS(\"ABC 123\")").TextValue);
        Assert.AreEqual("ＡＢＣ", Eval("=JIS(\"ABC\")").TextValue);
        Assert.AreEqual("ｶﾞｷﾞ", Eval("=ASC(\"ガギ\")").TextValue);
        Assert.AreEqual("ガギ", Eval("=DBCS(\"ｶﾞｷﾞ\")").TextValue);
    }

    /// <summary>
    /// 測試 <c>FIND</c>、<c>SEARCH</c> 萬用字元與跳脫字元 (<c>?</c>/<c>*</c>/<c>~</c>)。
    /// </summary>
    [TestMethod]
    public void Given_FindAndSearchWildcardFormulas_When_Evaluating_Then_RespectsCaseSensitivityAndEscapes()
    {
        // Arrange & Act & Assert
        Assert.AreEqual(7.0, Eval("=FIND(\"World\", \"Hello World\")").NumberValue, 1e-12);
        Assert.AreEqual(FormulaValue.ValueError, Eval("=FIND(\"world\", \"Hello World\")").ErrorCode);
        Assert.AreEqual(7.0, Eval("=SEARCH(\"w?r*d\", \"Hello World\")").NumberValue, 1e-12);
        Assert.AreEqual(6.0, Eval("=SEARCH(\"~*\", \"price*qty\")").NumberValue, 1e-12);
        Assert.AreEqual(4.0, Eval("=SEARCH(\"~?\", \"abc?def\")").NumberValue, 1e-12);
        Assert.AreEqual(2.0, Eval("=SEARCH(\"~~\", \"a~b\")").NumberValue, 1e-12);
        Assert.AreEqual(FormulaValue.ValueError, Eval("=SEARCH(\"~*\", \"priceXqty\")").ErrorCode);
    }

    /// <summary>
    /// 測試 Excel 365 <c>TEXTSPLIT</c>、<c>TEXTBEFORE</c> 與 <c>TEXTAFTER</c> 動態陣列與各種可選參數。
    /// </summary>
    [TestMethod]
    public void Given_TextSplitBeforeAfterFormulas_When_Evaluating_Then_HandlesDelimitersPaddingAndMatchEnd()
    {
        // Arrange & Act
        FormulaValue split = Eval("=TEXTSPLIT(\"A,B;C,D,E\", \",\", \";\", FALSE, 0, \"PAD\")");
        FormulaValue[,] mat = split.AsArray();

        // Assert
        Assert.AreEqual(2, mat.GetLength(0));
        Assert.AreEqual(3, mat.GetLength(1));
        Assert.AreEqual("A", mat[0, 0].TextValue);
        Assert.AreEqual("B", mat[0, 1].TextValue);
        Assert.AreEqual("PAD", mat[0, 2].TextValue);
        Assert.AreEqual("C", mat[1, 0].TextValue);
        Assert.AreEqual("E", mat[1, 2].TextValue);

        Assert.AreEqual("red-green", Eval("=TEXTBEFORE(\"red-green-blue\", \"-\", 2)").TextValue);
        Assert.AreEqual("red-green", Eval("=TEXTBEFORE(\"red-green-blue\", \"-\", -1)").TextValue);
        Assert.AreEqual("blue", Eval("=TEXTAFTER(\"red-green-blue\", \"-\", -1)").TextValue);
        Assert.AreEqual("green-blue", Eval("=TEXTAFTER(\"red-green-blue\", \"-\", 1)").TextValue);
        Assert.AreEqual("red-", Eval("=TEXTBEFORE(\"red-GREEN-blue\", \"green\", 1, 1)").TextValue);
        Assert.AreEqual("only", Eval("=TEXTBEFORE(\"only\", \"-\", 1, 0, 1)").TextValue);
        Assert.AreEqual(string.Empty, Eval("=TEXTAFTER(\"only\", \"-\", 1, 0, 1)").TextValue);
        Assert.AreEqual("FALLBACK", Eval("=TEXTBEFORE(\"only\", \"-\", 1, 0, 0, \"FALLBACK\")").TextValue);
        Assert.AreEqual(FormulaValue.NotAvailableError, Eval("=TEXTAFTER(\"only\", \"-\")").ErrorCode);
    }

    /// <summary>
    /// 測試 <c>VALUE</c>、<c>NUMBERVALUE</c>、<c>TEXT</c> 完整格式引擎、<c>FIXED</c>、<c>DOLLAR</c>、<c>VALUETOTEXT</c>、<c>ARRAYTOTEXT</c>、<c>BAHTTEXT</c> 與 <c>ENCODEURL</c>。
    /// </summary>
    [TestMethod]
    public void Given_FormatAndConversionTextFormulas_When_Evaluating_Then_ProducesExactExcelFormatting()
    {
        // Arrange & Act & Assert
        Assert.AreEqual(1234.56, Eval("=VALUE(\"$1,234.56\")").NumberValue, 1e-9);
        Assert.AreEqual(-42.5, Eval("=VALUE(\"(42.5)\")").NumberValue, 1e-9);
        Assert.AreEqual(0.25, Eval("=VALUE(\"25%\")").NumberValue, 1e-9);
        Assert.AreEqual(2500.27, Eval("=NUMBERVALUE(\"2.500,27\", \",\", \".\")").NumberValue, 1e-9);
        Assert.AreEqual(0.005, Eval("=NUMBERVALUE(\"50%%\")").NumberValue, 1e-12);

        Assert.AreEqual("1,234.57", Eval("=TEXT(1234.567, \"#,##0.00\")").TextValue);
        Assert.AreEqual("12.5%", Eval("=TEXT(0.125, \"0.0%\")").TextValue);
        Assert.AreEqual("1.23E+03", Eval("=TEXT(1234, \"0.00E+00\")").TextValue);
        Assert.AreEqual("1.23E-03", Eval("=TEXT(0.00123, \"0.00E+00\")").TextValue);
        Assert.AreEqual("($1,234.50)", Eval("=TEXT(-1234.5, \"$#,##0.00;($#,##0.00);\"\"-\"\"\")").TextValue);
        Assert.AreEqual("-", Eval("=TEXT(0, \"$#,##0.00;($#,##0.00);\"\"-\"\"\")").TextValue);
        Assert.AreEqual("[Hi]", Eval("=TEXT(\"Hi\", \"0;-0;0;\"\"[\"\"@\"\"]\"\"\")").TextValue);
        Assert.AreEqual("2024-02-29", Eval("=TEXT(DATE(2024,2,29), \"yyyy-mm-dd\")").TextValue);
        Assert.AreEqual("Thursday, February 29, 2024", Eval("=TEXT(DATE(2024,2,29), \"dddd, mmmm d, yyyy\")").TextValue);
        Assert.AreEqual("Fri Mar 15", Eval("=TEXT(DATE(2024,3,15), \"ddd mmm dd\")").TextValue);
        Assert.AreEqual("15:30:45", Eval("=TEXT(TIME(15,30,45), \"hh:mm:ss\")").TextValue);
        Assert.AreEqual("3:30 PM", Eval("=TEXT(TIME(15,30,0), \"h:mm AM/PM\")").TextValue);
        Assert.AreEqual("36:00:00", Eval("=TEXT(1.5, \"[h]:mm:ss\")").TextValue);

        Assert.AreEqual("1,234.57", Eval("=FIXED(1234.567, 2)").TextValue);
        Assert.AreEqual("1230", Eval("=FIXED(1234.567, -1, TRUE)").TextValue);
        Assert.AreEqual("($1,234.57)", Eval("=DOLLAR(-1234.567, 2)").TextValue);
        Assert.AreEqual("\"Hello\"", Eval("=VALUETOTEXT(\"Hello\", 1)").TextValue);
        Assert.AreEqual("{1,\"a\";TRUE,2}", Eval("=ARRAYTOTEXT({1,\"a\";TRUE,2}, 1)").TextValue);
        Assert.AreEqual("1, a, TRUE, 2", Eval("=ARRAYTOTEXT({1,\"a\";TRUE,2}, 0)").TextValue);
        Assert.AreEqual("หนึ่งพันสองร้อยสามสิบสี่บาทห้าสิบสตางค์", Eval("=BAHTTEXT(1234.50)").TextValue);
        Assert.AreEqual("ศูนย์บาทถ้วน", Eval("=BAHTTEXT(0)").TextValue);
        Assert.AreEqual("hello%20world%26a%3D1", Eval("=ENCODEURL(\"hello world&a=1\")").TextValue);
    }

    /// <summary>
    /// 測試 <c>FILTERXML</c> 安全 XML 解析（包含 XXE 防護）與 <c>REGEXTEST</c>/<c>REGEXEXTRACT</c>/<c>REGEXREPLACE</c>。
    /// </summary>
    [TestMethod]
    public void Given_FilterXmlAndRegexFormulas_When_Evaluating_Then_ExtractsSafelyAndBlocksXxe()
    {
        // Arrange
        const string xmlFormula = "=FILTERXML(\"<books><book id='1'>Alpha</book><book id='2'>Beta</book></books>\", \"//book\")";
        const string xxeFormula = "=FILTERXML(\"<!DOCTYPE foo [<!ENTITY xxe SYSTEM 'file:///etc/passwd'>]><r>&xxe;</r>\", \"/r\")";

        // Act
        FormulaValue xmlRes = Eval(xmlFormula);
        FormulaValue xxeRes = Eval(xxeFormula);
        FormulaValue extractAll = Eval("=REGEXEXTRACT(\"Item 12, Item 345\", \"[0-9]+\", 1)");
        FormulaValue extractGroups = Eval("=REGEXEXTRACT(\"2026-06-15\", \"([0-9]{4})-([0-9]{2})-([0-9]{2})\", 2)");

        // Assert
        Assert.AreEqual(FormulaValueKind.Array, xmlRes.Kind);
        Assert.AreEqual("Alpha", xmlRes.AsArray()[0, 0].TextValue);
        Assert.AreEqual("Beta", xmlRes.AsArray()[1, 0].TextValue);
        Assert.AreEqual(FormulaValue.ValueError, xxeRes.ErrorCode);

        Assert.IsTrue(Eval("=REGEXTEST(\"Order-99\", \"^order-[0-9]+$\", 1)").BooleanValue);
        Assert.IsFalse(Eval("=REGEXTEST(\"Order-99\", \"^order-[0-9]+$\", 0)").BooleanValue);
        Assert.AreEqual("12", Eval("=REGEXEXTRACT(\"Item 12, Item 345\", \"[0-9]+\")").TextValue);
        Assert.AreEqual("12", extractAll.AsArray()[0, 0].TextValue);
        Assert.AreEqual("345", extractAll.AsArray()[0, 1].TextValue);
        Assert.AreEqual("2026", extractGroups.AsArray()[0, 0].TextValue);
        Assert.AreEqual("06", extractGroups.AsArray()[0, 1].TextValue);
        Assert.AreEqual("15", extractGroups.AsArray()[0, 2].TextValue);
        Assert.AreEqual("a-X-c", Eval("=REGEXREPLACE(\"a-123-c\", \"[0-9]+\", \"X\")").TextValue);
        Assert.AreEqual("1-X-3", Eval("=REGEXREPLACE(\"1-2-3\", \"[0-9]\", \"X\", 2)").TextValue);
        Assert.AreEqual("1-2-X", Eval("=REGEXREPLACE(\"1-2-3\", \"[0-9]\", \"X\", -1)").TextValue);
        Assert.AreEqual("Doe, John", Eval("=REGEXREPLACE(\"John Doe\", \"(\\w+) (\\w+)\", \"$2, $1\")").TextValue);
    }

    /// <summary>
    /// 測試全部 25 個日期時間函式，包含固定 <see cref="TimeProvider"/>、1900 序列值 60 閏年與 1904 日期制。
    /// </summary>
    [TestMethod]
    public void Given_All25DateTimeFormulas_When_EvaluatingWithFixedTimeProvider_Then_MatchesExactExcelSemantics()
    {
        // Arrange
        var fixedTime = new DateTimeOffset(2026, 6, 15, 14, 30, 45, TimeSpan.Zero);
        var opts = new FormulaEvaluationOptions(TimeProvider: new FixedTimeProvider(fixedTime));
        var wb1904 = new WorkbookReadData(
            WorkbookReadMetadata.Empty,
            isDate1904: true,
            [new WorksheetReadData("S1", 0, "xl/worksheets/sheet1.xml", [], [], new Dictionary<(int, int), SpreadsheetCellData>(), System.Collections.Frozen.FrozenDictionary<string, SpreadsheetCellData>.Empty)]);

        // Act & Assert — DATE / serial 60 / TODAY / NOW / 1904
        Assert.AreEqual(45351.0, Eval("=DATE(2024, 2, 29)").NumberValue, 1e-12);
        Assert.AreEqual(60.0, Eval("=DATE(1900, 2, 29)").NumberValue, 1e-12);
        Assert.AreEqual(1900.0, Eval("=YEAR(60)").NumberValue, 1e-12);
        Assert.AreEqual(2.0, Eval("=MONTH(60)").NumberValue, 1e-12);
        Assert.AreEqual(29.0, Eval("=DAY(60)").NumberValue, 1e-12);
        Assert.AreEqual(4.0, Eval("=WEEKDAY(60)").NumberValue, 1e-12);

        Assert.AreEqual(46188.0, Eval("=TODAY()", options: opts).NumberValue, 1e-12);
        double expectedNow = 46188.0 + (14 * 3600 + 30 * 60 + 45) / 86400.0;
        Assert.AreEqual(expectedNow, Eval("=NOW()", options: opts).NumberValue, 1e-9);
        Assert.AreEqual(44726.0, SpreadsheetFormulaEvaluator.EvaluateFormula(wb1904, "S1", "=TODAY()", opts).NumberValue, 1e-12);
        Assert.AreEqual(0.0, SpreadsheetFormulaEvaluator.EvaluateFormula(wb1904, "S1", "=DATE(1904, 1, 1)", opts).NumberValue, 1e-12);

        // DATEVALUE / TIME / TIMEVALUE / HOUR / MINUTE / SECOND
        Assert.AreEqual(45351.0, Eval("=DATEVALUE(\"2024-02-29\")").NumberValue, 1e-12);
        Assert.AreEqual(0.604166666666667, Eval("=TIME(14, 30, 0)").NumberValue, 1e-9);
        Assert.AreEqual(0.604166666666667, Eval("=TIMEVALUE(\"2:30 PM\")").NumberValue, 1e-9);
        Assert.AreEqual(14.0, Eval("=HOUR(TIME(14, 30, 45))").NumberValue, 1e-12);
        Assert.AreEqual(30.0, Eval("=MINUTE(TIME(14, 30, 45))").NumberValue, 1e-12);
        Assert.AreEqual(45.0, Eval("=SECOND(TIME(14, 30, 45))").NumberValue, 1e-12);

        // DAYS / DATEDIF / DAYS360 / EDATE / EOMONTH
        Assert.AreEqual(366.0, Eval("=DAYS(DATE(2025,1,1), DATE(2024,1,1))").NumberValue, 1e-12);
        Assert.AreEqual(3.0, Eval("=DATEDIF(DATE(2020,3,15), DATE(2023,5,20), \"Y\")").NumberValue, 1e-12);
        Assert.AreEqual(38.0, Eval("=DATEDIF(DATE(2020,3,15), DATE(2023,5,20), \"M\")").NumberValue, 1e-12);
        Assert.AreEqual(1161.0, Eval("=DATEDIF(DATE(2020,3,15), DATE(2023,5,20), \"D\")").NumberValue, 1e-12);
        Assert.AreEqual(2.0, Eval("=DATEDIF(DATE(2020,3,15), DATE(2023,5,20), \"YM\")").NumberValue, 1e-12);
        Assert.AreEqual(5.0, Eval("=DATEDIF(DATE(2020,3,15), DATE(2023,5,20), \"MD\")").NumberValue, 1e-12);
        Assert.AreEqual(66.0, Eval("=DATEDIF(DATE(2020,3,15), DATE(2023,5,20), \"YD\")").NumberValue, 1e-12);

        Assert.AreEqual(62.0, Eval("=DAYS360(DATE(2024,1,29), DATE(2024,3,31), FALSE)").NumberValue, 1e-12);
        Assert.AreEqual(61.0, Eval("=DAYS360(DATE(2024,1,29), DATE(2024,3,31), TRUE)").NumberValue, 1e-12);
        Assert.AreEqual(45351.0, Eval("=EDATE(DATE(2024,1,31), 1)").NumberValue, 1e-12);
        Assert.AreEqual(45351.0, Eval("=EOMONTH(DATE(2024,1,15), 1)").NumberValue, 1e-12);

        // WEEKDAY / WEEKNUM / ISOWEEKNUM
        Assert.AreEqual(5.0, Eval("=WEEKDAY(DATE(2024,2,29), 1)").NumberValue, 1e-12);
        Assert.AreEqual(4.0, Eval("=WEEKDAY(DATE(2024,2,29), 2)").NumberValue, 1e-12);
        Assert.AreEqual(3.0, Eval("=WEEKDAY(DATE(2024,2,29), 3)").NumberValue, 1e-12);
        Assert.AreEqual(9.0, Eval("=ISOWEEKNUM(DATE(2024,2,29))").NumberValue, 1e-12);
        Assert.AreEqual(9.0, Eval("=WEEKNUM(DATE(2024,2,29), 21)").NumberValue, 1e-12);
        Assert.AreEqual(9.0, Eval("=WEEKNUM(DATE(2024,2,29), 1)").NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試 <c>NETWORKDAYS</c>、<c>NETWORKDAYS.INTL</c>、<c>WORKDAY</c>、<c>WORKDAY.INTL</c> 與 <c>YEARFRAC</c> 全部 5 種計日基準。
    /// </summary>
    [TestMethod]
    public void Given_WorkdayNetworkdaysAndYearFracBases_When_Evaluating_Then_MatchesExactExcelValues()
    {
        // Arrange & Act & Assert — NETWORKDAYS & WORKDAY (2024-01-01 Mon .. 2024-01-14 Sun = 10 Mon-Fri days)
        Assert.AreEqual(10.0, Eval("=NETWORKDAYS(DATE(2024,1,1), DATE(2024,1,14))").NumberValue, 1e-12);
        Assert.AreEqual(9.0, Eval("=NETWORKDAYS(DATE(2024,1,1), DATE(2024,1,14), DATE(2024,1,1))").NumberValue, 1e-12);
        Assert.AreEqual(10.0, Eval("=NETWORKDAYS.INTL(DATE(2024,1,1), DATE(2024,1,14), 7)").NumberValue, 1e-12);
        Assert.AreEqual(12.0, Eval("=NETWORKDAYS.INTL(DATE(2024,1,1), DATE(2024,1,14), \"0000001\")").NumberValue, 1e-12);
        Assert.AreEqual(Eval("=DATE(2024,1,8)").NumberValue, Eval("=WORKDAY(DATE(2024,1,1), 5)").NumberValue, 1e-12);
        Assert.AreEqual(Eval("=DATE(2024,1,9)").NumberValue, Eval("=WORKDAY(DATE(2024,1,1), 5, DATE(2024,1,3))").NumberValue, 1e-12);
        Assert.AreEqual(Eval("=DATE(2024,1,8)").NumberValue, Eval("=WORKDAY.INTL(DATE(2024,1,1), 5, 7)").NumberValue, 1e-12);
        Assert.AreEqual(Eval("=DATE(2024,1,6)").NumberValue, Eval("=WORKDAY.INTL(DATE(2024,1,1), 5, \"0000001\")").NumberValue, 1e-12);

        // YEARFRAC bases 0, 1, 2, 3, 4 on 2024-01-01 to 2024-07-01 (182 actual days in leap year 2024)
        Assert.AreEqual(0.5, Eval("=YEARFRAC(DATE(2024,1,1), DATE(2024,7,1), 0)").NumberValue, 1e-12);
        Assert.AreEqual(182.0 / 366.0, Eval("=YEARFRAC(DATE(2024,1,1), DATE(2024,7,1), 1)").NumberValue, 1e-12);
        Assert.AreEqual(182.0 / 360.0, Eval("=YEARFRAC(DATE(2024,1,1), DATE(2024,7,1), 2)").NumberValue, 1e-12);
        Assert.AreEqual(182.0 / 365.0, Eval("=YEARFRAC(DATE(2024,1,1), DATE(2024,7,1), 3)").NumberValue, 1e-12);
        Assert.AreEqual(0.5, Eval("=YEARFRAC(DATE(2024,1,1), DATE(2024,7,1), 4)").NumberValue, 1e-12);
    }
}
