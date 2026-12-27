using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document</c> Wave 2B 全部 56 個財務函式（TVM、現金流、折舊、歐元轉換、公債定價、殖利率、存續期間、國庫券與畸零期債券）。
/// </summary>
[TestClass]
public sealed class SpreadsheetFormulaFinancialTests
{
    private static FormulaValue Eval(string formula, IReadOnlyList<InMemoryWorksheet>? sheets = null)
    {
        IReadOnlyList<InMemoryWorksheet> target = sheets ?? [new("Fin", [])];
        return SpreadsheetFormulaEvaluator.EvaluateFormula(target, target[0].Name, formula);
    }

    /// <summary>
    /// 測試 TVM 與貸款攤還函式：<c>PV</c>、<c>FV</c>、<c>FVSCHEDULE</c>、<c>PMT</c>、<c>IPMT</c>、<c>PPMT</c>、<c>NPER</c>、<c>RATE</c>、<c>CUMIPMT</c>、<c>CUMPRINC</c> 與 <c>ISPMT</c>。
    /// </summary>
    [TestMethod]
    public void Given_TvmAndLoanFormulas_When_Evaluating_Then_MatchesExactExcelFinancialIdentities()
    {
        // Arrange & Act
        double pmt = Eval("=PMT(0.06/12, 360, 200000)").NumberValue;
        double ipmt1 = Eval("=IPMT(0.06/12, 1, 360, 200000)").NumberValue;
        double ppmt1 = Eval("=PPMT(0.06/12, 1, 360, 200000)").NumberValue;
        double pmtDue = Eval("=PMT(0.06/12, 12, 10000, 0, 1)").NumberValue;
        double ipmtDue2 = Eval("=IPMT(0.06/12, 2, 12, 10000, 0, 1)").NumberValue;
        double ppmtDue2 = Eval("=PPMT(0.06/12, 2, 12, 10000, 0, 1)").NumberValue;

        // Assert
        Assert.AreEqual(-1199.1010503, pmt, 1e-6);
        Assert.AreEqual(-1000.0, ipmt1, 1e-9);
        Assert.AreEqual(pmt, ipmt1 + ppmt1, 1e-9);
        Assert.AreEqual(0.0, Eval("=IPMT(0.06/12, 1, 12, 10000, 0, 1)").NumberValue, 1e-12);
        Assert.AreEqual(pmtDue, ipmtDue2 + ppmtDue2, 1e-9);

        Assert.AreEqual(59777.14585, Eval("=PV(0.08/12, 240, -500)").NumberValue, 1e-4);
        Assert.AreEqual(2301.4018303, Eval("=FV(0.06/12, 12, -100, -1000, 1)").NumberValue, 1e-6);
        Assert.AreEqual(1.33089, Eval("=FVSCHEDULE(1, {0.09, 0.11, 0.10})").NumberValue, 1e-6);
        Assert.AreEqual(360.0, Eval("=NPER(0.06/12, -1199.1010503, 200000)").NumberValue, 1e-4);
        Assert.AreEqual(0.005, Eval("=RATE(360, -1199.1010503, 200000)").NumberValue, 1e-7);

        double cumI = Eval("=CUMIPMT(0.09/12, 360, 125000, 13, 24, 0)").NumberValue;
        double cumP = Eval("=CUMPRINC(0.09/12, 360, 125000, 13, 24, 0)").NumberValue;
        double pmt125 = Eval("=PMT(0.09/12, 360, 125000)").NumberValue;
        Assert.AreEqual(pmt125 * 12.0, cumI + cumP, 1e-7);
        Assert.AreEqual(-11135.23213, cumI, 1e-4);
        Assert.AreEqual(-934.10712, cumP, 1e-4);
        Assert.AreEqual(-64814.8148148, Eval("=ISPMT(0.1/12, 1, 36, 8000000)").NumberValue, 1e-5);
    }

    /// <summary>
    /// 測試現金流、內部報酬率、利率換算與分數美元函式：<c>NPV</c>、<c>XNPV</c>、<c>IRR</c>、<c>XIRR</c>、<c>MIRR</c>、<c>EFFECT</c>、<c>NOMINAL</c>、<c>PDURATION</c>、<c>RRI</c>、<c>DOLLARDE</c> 與 <c>DOLLARFR</c>。
    /// </summary>
    [TestMethod]
    public void Given_CashFlowAndRateConversionFormulas_When_Evaluating_Then_ConvergesAccurately()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Fin",
            [
                new(1, 1, SpreadsheetReadValueType.Number, "-10000", NumericValue: -10000),
                new(2, 1, SpreadsheetReadValueType.Number, "2750", NumericValue: 2750),
                new(3, 1, SpreadsheetReadValueType.Number, "4250", NumericValue: 4250),
                new(4, 1, SpreadsheetReadValueType.Number, "3250", NumericValue: 3250),
                new(5, 1, SpreadsheetReadValueType.Number, "2750", NumericValue: 2750),
                new(1, 2, SpreadsheetReadValueType.Number, "39448", NumericValue: 39448), // 2008-01-01
                new(2, 2, SpreadsheetReadValueType.Number, "39508", NumericValue: 39508), // 2008-03-01
                new(3, 2, SpreadsheetReadValueType.Number, "39751", NumericValue: 39751), // 2008-10-30
                new(4, 2, SpreadsheetReadValueType.Number, "39859", NumericValue: 39859), // 2009-02-15
                new(5, 2, SpreadsheetReadValueType.Number, "39904", NumericValue: 39904)  // 2009-04-01
            ])
        ];

        // Act & Assert
        Assert.AreEqual(1188.4434123, Eval("=NPV(0.1, -10000, 3000, 4200, 6800)").NumberValue, 1e-5);
        Assert.AreEqual(2086.6476020, Eval("=XNPV(0.09, A1:A5, B1:B5)", sheets).NumberValue, 1e-5);
        Assert.AreEqual(0.373362535, Eval("=XIRR(A1:A5, B1:B5)", sheets).NumberValue, 1e-6);
        Assert.AreEqual(0.086630948, Eval("=IRR({-70000, 12000, 15000, 18000, 21000, 26000})").NumberValue, 1e-6);
        Assert.AreEqual(0.126094130, Eval("=MIRR({-120000, 39000, 30000, 21000, 37000, 46000}, 0.1, 0.12)").NumberValue, 1e-6);

        double eff = Eval("=EFFECT(0.0525, 4)").NumberValue;
        Assert.AreEqual(0.053542667, eff, 1e-7);
        Assert.AreEqual(0.0525, Eval($"=NOMINAL({eff.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}, 4)").NumberValue, 1e-9);
        Assert.AreEqual(9.03685467, Eval("=PDURATION(0.025, 2000, 2500)").NumberValue, 1e-6);
        Assert.AreEqual(0.01449312, Eval("=RRI(8, 10000, 11220)").NumberValue, 1e-6);
        Assert.AreEqual(1.125, Eval("=DOLLARDE(1.02, 16)").NumberValue, 1e-12);
        Assert.AreEqual(1.02, Eval("=DOLLARFR(1.125, 16)").NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試全部折舊與歐元換算函式：<c>SLN</c>、<c>SYD</c>、<c>DB</c>、<c>DDB</c>、<c>VDB</c>、<c>AMORDEGRC</c>、<c>AMORLINC</c> 與 <c>EUROCONVERT</c>。
    /// </summary>
    [TestMethod]
    public void Given_DepreciationAndEuroConvertFormulas_When_Evaluating_Then_MatchesExactExcelSpecs()
    {
        // Arrange & Act & Assert
        Assert.AreEqual(2250.0, Eval("=SLN(30000, 7500, 10)").NumberValue, 1e-9);
        Assert.AreEqual(4090.9090909, Eval("=SYD(30000, 7500, 10, 1)").NumberValue, 1e-6);
        Assert.AreEqual(409.0909091, Eval("=SYD(30000, 7500, 10, 10)").NumberValue, 1e-6);
        Assert.AreEqual(186083.333333, Eval("=DB(1000000, 100000, 6, 1, 7)").NumberValue, 1e-4);
        Assert.AreEqual(480.0, Eval("=DDB(2400, 300, 10, 1, 2)").NumberValue, 1e-9);
        Assert.AreEqual(315.0, Eval("=VDB(2400, 300, 10, 0, 0.875, 1.5, FALSE)").NumberValue, 1e-9);
        Assert.AreEqual(2100.0, Eval("=VDB(2400, 300, 10, 0, 10, 2, FALSE)").NumberValue, 1e-9);
        Assert.AreEqual(776.0, Eval("=AMORDEGRC(2400, DATE(2008,8,19), DATE(2008,12,31), 300, 1, 0.15, 1)").NumberValue, 1e-9);
        Assert.AreEqual(360.0, Eval("=AMORLINC(2400, DATE(2008,8,19), DATE(2008,12,31), 300, 1, 0.15, 1)").NumberValue, 1e-9);

        Assert.AreEqual(0.51, Eval("=EUROCONVERT(1, \"DEM\", \"EUR\")").NumberValue, 1e-12);
        Assert.AreEqual(1.0, Eval("=EUROCONVERT(1.95583, \"DEM\", \"EUR\", TRUE)").NumberValue, 1e-12);
        Assert.AreEqual(3.35, Eval("=EUROCONVERT(1, \"DEM\", \"FRF\", FALSE, 3)").NumberValue, 1e-12);
        Assert.AreEqual(1936.0, Eval("=EUROCONVERT(1, \"EUR\", \"ITL\")").NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試全部 6 個配息日曆函式 (<c>COUP*</c>)、應計利息 (<c>ACCRINT</c>/<c>ACCRINTM</c>) 與貼現／到期債券函式。
    /// </summary>
    [TestMethod]
    public void Given_CouponScheduleAndDiscountBondFormulas_When_Evaluating_Then_MatchesExactExcelValues()
    {
        // Arrange & Act & Assert — COUP* (settlement=2007-01-25, maturity=2008-11-15, freq=2, basis=1)
        Assert.AreEqual(Eval("=DATE(2006,11,15)").NumberValue, Eval("=COUPPCD(DATE(2007,1,25), DATE(2008,11,15), 2, 1)").NumberValue, 1e-12);
        Assert.AreEqual(Eval("=DATE(2007,5,15)").NumberValue, Eval("=COUPNCD(DATE(2007,1,25), DATE(2008,11,15), 2, 1)").NumberValue, 1e-12);
        Assert.AreEqual(4.0, Eval("=COUPNUM(DATE(2007,1,25), DATE(2008,11,15), 2, 1)").NumberValue, 1e-12);
        Assert.AreEqual(71.0, Eval("=COUPDAYBS(DATE(2007,1,25), DATE(2008,11,15), 2, 1)").NumberValue, 1e-12);
        Assert.AreEqual(181.0, Eval("=COUPDAYS(DATE(2007,1,25), DATE(2008,11,15), 2, 1)").NumberValue, 1e-12);
        Assert.AreEqual(110.0, Eval("=COUPDAYSNC(DATE(2007,1,25), DATE(2008,11,15), 2, 1)").NumberValue, 1e-12);

        // ACCRINT / ACCRINTM
        Assert.AreEqual(16.6666667, Eval("=ACCRINT(DATE(2008,3,1), DATE(2008,8,31), DATE(2008,5,1), 0.1, 1000, 2, 0)").NumberValue, 1e-5);
        Assert.AreEqual(20.5479452, Eval("=ACCRINTM(DATE(2008,4,1), DATE(2008,6,15), 0.1, 1000, 3)").NumberValue, 1e-5);

        // DISC / INTRATE / RECEIVED / PRICEDISC / YIELDDISC
        Assert.AreEqual(0.05170213, Eval("=DISC(DATE(2007,1,25), DATE(2007,6,15), 97.975, 100, 2)").NumberValue, 1e-5);
        Assert.AreEqual(0.05768, Eval("=INTRATE(DATE(2008,2,15), DATE(2008,5,15), 1000000, 1014420, 2)").NumberValue, 1e-5);
        Assert.AreEqual(1014584.6544, Eval("=RECEIVED(DATE(2008,2,15), DATE(2008,5,15), 1000000, 0.0575, 2)").NumberValue, 1e-3);
        double pd = Eval("=PRICEDISC(DATE(2008,2,16), DATE(2008,3,1), 0.0525, 100, 2)").NumberValue;
        Assert.AreEqual(99.79583333, pd, 1e-5);
        Assert.AreEqual(0.0525, Eval($"=DISC(DATE(2008,2,16), DATE(2008,3,1), {pd.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}, 100, 2)").NumberValue, 1e-9);
        Assert.AreEqual(0.0528226, Eval("=YIELDDISC(DATE(2008,2,16), DATE(2008,3,1), 99.795, 100, 2)").NumberValue, 1e-5);

        // PRICEMAT & YIELDMAT exact round-trip
        double pm = Eval("=PRICEMAT(DATE(2008,2,15), DATE(2008,4,13), DATE(2007,11,11), 0.061, 0.061, 0)").NumberValue;
        Assert.AreEqual(99.98449888, pm, 1e-6);
        Assert.AreEqual(0.061, Eval($"=YIELDMAT(DATE(2008,2,15), DATE(2008,4,13), DATE(2007,11,11), 0.061, {pm.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}, 0)").NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試正規債券定價與殖利率 (<c>PRICE</c>/<c>YIELD</c>/<c>DURATION</c>/<c>MDURATION</c>)、國庫券 (<c>TBILL*</c>) 與畸零首尾期 (<c>ODDF*</c>/<c>ODDL*</c>)。
    /// </summary>
    [TestMethod]
    public void Given_RegularBondsTBillsAndOddPeriodBonds_When_Evaluating_Then_RoundTripsToHighPrecision()
    {
        // Arrange & Act & Assert — PRICE / YIELD (multi-period & single-period)
        double priceMulti = Eval("=PRICE(DATE(2008,2,15), DATE(2017,11,15), 0.0575, 0.065, 100, 2, 0)").NumberValue;
        Assert.AreEqual(94.6343616, priceMulti, 1e-5);
        Assert.AreEqual(0.065, Eval($"=YIELD(DATE(2008,2,15), DATE(2017,11,15), 0.0575, {priceMulti.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}, 100, 2, 0)").NumberValue, 1e-7);

        double priceSingle = Eval("=PRICE(DATE(2024,8,15), DATE(2024,11,15), 0.05, 0.06, 100, 2, 0)").NumberValue;
        Assert.AreEqual(0.06, Eval($"=YIELD(DATE(2024,8,15), DATE(2024,11,15), 0.05, {priceSingle.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}, 100, 2, 0)").NumberValue, 1e-9);

        // DURATION / MDURATION
        double dur = Eval("=DURATION(DATE(2018,7,1), DATE(2048,1,1), 0.08, 0.09, 2, 1)").NumberValue;
        Assert.AreEqual(10.91914528, dur, 1e-5);
        Assert.AreEqual(dur / 1.045, Eval("=MDURATION(DATE(2018,7,1), DATE(2048,1,1), 0.08, 0.09, 2, 1)").NumberValue, 1e-9);

        // TBILLPRICE / TBILLYIELD / TBILLEQ (short <= 182d & long > 182d)
        Assert.AreEqual(98.45, Eval("=TBILLPRICE(DATE(2008,3,31), DATE(2008,6,1), 0.09)").NumberValue, 1e-9);
        Assert.AreEqual(0.09141696, Eval("=TBILLYIELD(DATE(2008,3,31), DATE(2008,6,1), 98.45)").NumberValue, 1e-6);
        Assert.AreEqual(0.09415149, Eval("=TBILLEQ(DATE(2008,3,31), DATE(2008,6,1), 0.0914)").NumberValue, 1e-6);
        double tbillLongEq = Eval("=TBILLEQ(DATE(2024,1,1), DATE(2024,10,1), 0.05)").NumberValue;
        Assert.IsTrue(tbillLongEq > 0.05 && tbillLongEq < 0.06);

        // ODDFPRICE / ODDFYIELD (short odd first & long odd first)
        double oddFShort = Eval("=ODDFPRICE(DATE(2008,11,11), DATE(2021,3,1), DATE(2008,10,15), DATE(2009,3,1), 0.0785, 0.0625, 100, 2, 1)").NumberValue;
        Assert.AreEqual(113.59771747, oddFShort, 1e-5);
        Assert.AreEqual(0.0625, Eval($"=ODDFYIELD(DATE(2008,11,11), DATE(2021,3,1), DATE(2008,10,15), DATE(2009,3,1), 0.0785, {oddFShort.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}, 100, 2, 1)").NumberValue, 1e-7);

        double oddFLong = Eval("=ODDFPRICE(DATE(2008,11,11), DATE(2021,9,1), DATE(2008,10,15), DATE(2009,9,1), 0.0785, 0.0625, 100, 2, 1)").NumberValue;
        Assert.AreEqual(0.0625, Eval($"=ODDFYIELD(DATE(2008,11,11), DATE(2021,9,1), DATE(2008,10,15), DATE(2009,9,1), 0.0785, {oddFLong.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}, 100, 2, 1)").NumberValue, 1e-7);

        // ODDLPRICE / ODDLYIELD exact round-trip
        double oddL = Eval("=ODDLPRICE(DATE(2008,2,7), DATE(2008,6,15), DATE(2007,10,15), 0.0375, 0.0405, 100, 2, 0)").NumberValue;
        Assert.AreEqual(99.87828601, oddL, 1e-5);
        Assert.AreEqual(0.0405, Eval($"=ODDLYIELD(DATE(2008,2,7), DATE(2008,6,15), DATE(2007,10,15), 0.0375, {oddL.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}, 100, 2, 0)").NumberValue, 1e-9);
    }
}
