using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document</c> 機率分佈、高精度特殊數學函式、反累積分佈函式 (Inverse CDF)
/// 與統計假設檢定 (<c>T.TEST</c>、<c>CHISQ.TEST</c>、<c>F.TEST</c>、<c>Z.TEST</c>、<c>CONFIDENCE*</c>)。
/// </summary>
[TestClass]
public sealed class SpreadsheetFormulaDistributionTests
{
    private static readonly IReadOnlyList<InMemoryWorksheet> EmptySheets =
    [
        new("Sheet1", Array.Empty<InMemorySpreadsheetCell>())
    ];

    private static FormulaValue Eval(string formula) =>
        SpreadsheetFormulaEvaluator.EvaluateFormula(EmptySheets, "Sheet1", formula);

    /// <summary>
    /// 測試 <c>GAMMA</c>、<c>GAMMALN</c>、<c>PHI</c>、<c>GAUSS</c>、常態分佈與對數常態分佈及其反函式往返精度。
    /// </summary>
    [TestMethod]
    public void Given_GammaNormalAndLogNormalDistributions_When_EvaluatingCdfPdfAndInverse_Then_MatchesHighPrecisionTargets()
    {
        // Arrange
        FormulaValue gamma5 = Eval("=GAMMA(5)");
        // Act
        FormulaValue gammaHalf = Eval("=GAMMA(0.5)");
        FormulaValue gammaNegHalf = Eval("=GAMMA(-0.5)");
        FormulaValue gammaNegInt = Eval("=GAMMA(-2)");
        FormulaValue gammaLn = Eval("=GAMMALN.PRECISE(5)");
        FormulaValue phi0 = Eval("=PHI(0)");
        FormulaValue gauss = Eval("=GAUSS(1.959963984540054)");
        FormulaValue normCdf = Eval("=NORM.DIST(115, 100, 15, TRUE)");
        FormulaValue normPdf = Eval("=NORM.DIST(100, 100, 15, FALSE)");
        FormulaValue normSCdf = Eval("=NORM.S.DIST(1.959963984540054, TRUE)");
        FormulaValue normSInv = Eval("=NORM.S.INV(0.975)");
        FormulaValue normInv = Eval("=NORM.INV(0.8413447460685429, 100, 15)");
        FormulaValue logNormCdf = Eval("=LOGNORM.DIST(EXP(1), 1, 0.5, TRUE)");
        FormulaValue logNormPdf = Eval("=LOGNORM.DIST(EXP(1), 1, 0.5, FALSE)");
        FormulaValue logNormInv = Eval("=LOGNORM.INV(0.5, 1, 0.5)");

        // Assert
        Assert.AreEqual(24.0, gamma5.NumberValue, 1e-12);
        Assert.AreEqual(Math.Sqrt(Math.PI), gammaHalf.NumberValue, 1e-12);
        Assert.AreEqual(-2.0 * Math.Sqrt(Math.PI), gammaNegHalf.NumberValue, 1e-12);
        Assert.AreEqual(FormulaValue.NumError, gammaNegInt.ErrorCode);
        Assert.AreEqual(Math.Log(24.0), gammaLn.NumberValue, 1e-12);
        Assert.AreEqual(1.0 / Math.Sqrt(2.0 * Math.PI), phi0.NumberValue, 1e-12);
        Assert.AreEqual(0.475, gauss.NumberValue, 1e-10);
        Assert.AreEqual(0.8413447460685429, normCdf.NumberValue, 1e-11);
        Assert.AreEqual(1.0 / (15.0 * Math.Sqrt(2.0 * Math.PI)), normPdf.NumberValue, 1e-12);
        Assert.AreEqual(0.975, normSCdf.NumberValue, 1e-11);
        Assert.AreEqual(1.959963984540054, normSInv.NumberValue, 1e-11);
        Assert.AreEqual(115.0, normInv.NumberValue, 1e-9);
        Assert.AreEqual(0.5, logNormCdf.NumberValue, 1e-12);
        Assert.AreEqual(1.0 / (Math.E * 0.5 * Math.Sqrt(2.0 * Math.PI)), logNormPdf.NumberValue, 1e-12);
        Assert.AreEqual(Math.E, logNormInv.NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試 Student-t 分佈 (<c>T.DIST*</c>、<c>TDIST</c>)、反函式 (<c>T.INV*</c>、<c>TINV</c>) 與三種 <c>T.TEST</c> 類型。
    /// </summary>
    [TestMethod]
    public void Given_StudentTDistributionInverseAndTTest_When_Evaluating_Then_ReturnsAccurateProbabilities()
    {
        // Arrange
        FormulaValue tCdf0 = Eval("=T.DIST(0, 10, TRUE)");
        // Act
        FormulaValue t2t = Eval("=T.DIST.2T(2.2281388519649385, 10)");
        FormulaValue tRt = Eval("=T.DIST.RT(2.2281388519649385, 10)");
        FormulaValue tLegacy = Eval("=TDIST(2.2281388519649385, 10, 2)");
        FormulaValue tInvLeft = Eval("=T.INV(0.975, 10)");
        FormulaValue tInv2t = Eval("=T.INV.2T(0.05, 10)");
        FormulaValue tInv1 = Eval("=T.INV(0.75, 1)"); // Cauchy exact = 1.0
        FormulaValue tTestPaired = Eval("=T.TEST({3,4,5,8,9,1,2,4,5}, {6,19,3,2,14,4,5,17,1}, 2, 1)");
        FormulaValue tTestEqualVar = Eval("=T.TEST({3,4,5,8,9,1,2,4,5}, {6,19,3,2,14,4,5,17,1}, 2, 2)");
        FormulaValue tTestWelch = Eval("=T.TEST({3,4,5,8,9,1,2,4,5}, {6,19,3,2,14,4,5,17,1}, 2, 3)");

        // Assert
        Assert.AreEqual(0.5, tCdf0.NumberValue, 1e-12);
        Assert.AreEqual(0.05, t2t.NumberValue, 1e-11);
        Assert.AreEqual(0.025, tRt.NumberValue, 1e-11);
        Assert.AreEqual(0.05, tLegacy.NumberValue, 1e-11);
        Assert.AreEqual(2.2281388519649385, tInvLeft.NumberValue, 1e-10);
        Assert.AreEqual(2.2281388519649385, tInv2t.NumberValue, 1e-10);
        Assert.AreEqual(1.0, tInv1.NumberValue, 1e-12);
        Assert.AreEqual(0.196015785, tTestPaired.NumberValue, 1e-6);
        Assert.AreEqual(0.191995887, tTestEqualVar.NumberValue, 1e-6);
        Assert.AreEqual(0.202293923, tTestWelch.NumberValue, 1e-6);
    }

    /// <summary>
    /// 測試卡方分佈 (<c>CHISQ.DIST*</c>、<c>CHISQ.INV*</c>、<c>CHISQ.TEST</c>) 與 F 分佈 (<c>F.DIST*</c>、<c>F.INV*</c>、<c>F.TEST</c>)。
    /// </summary>
    [TestMethod]
    public void Given_ChiSquareAndFDistributionsAndTests_When_Evaluating_Then_MatchesExactValuesAndRoundTrips()
    {
        // Arrange
        FormulaValue chiCdf = Eval("=CHISQ.DIST(3.841458820694124, 1, TRUE)");
        // Act
        FormulaValue chiRt = Eval("=CHISQ.DIST.RT(3.841458820694124, 1)");
        FormulaValue chiInv = Eval("=CHISQ.INV(0.95, 1)");
        FormulaValue chiInvRt = Eval("=CHISQ.INV.RT(0.05, 1)");
        FormulaValue chiInv10 = Eval("=CHISQ.INV.RT(0.01, 10)");
        FormulaValue chiRound = Eval("=CHISQ.DIST.RT(CHISQ.INV.RT(0.001, 12), 12)");
        FormulaValue chiTest = Eval("=CHISQ.TEST({58,35;11,25;10,23}, {45.35,47.65;17.56,18.44;16.09,16.91})");

        FormulaValue fCdfSym = Eval("=F.DIST(1, 5, 5, TRUE)");
        FormulaValue fRtSym = Eval("=F.DIST.RT(1, 5, 5)");
        FormulaValue fInvSym = Eval("=F.INV(0.5, 5, 5)");
        FormulaValue fInvRt = Eval("=F.INV.RT(0.05, 6, 4)");
        FormulaValue fRound = Eval("=F.DIST(F.INV(0.95, 5, 10), 5, 10, TRUE)");
        FormulaValue fTest = Eval("=F.TEST({6,7,9,15,21}, {20,28,31,38,40})");

        // Assert
        Assert.AreEqual(0.95, chiCdf.NumberValue, 1e-11);
        Assert.AreEqual(0.05, chiRt.NumberValue, 1e-11);
        Assert.AreEqual(3.841458820694124, chiInv.NumberValue, 1e-10);
        Assert.AreEqual(3.841458820694124, chiInvRt.NumberValue, 1e-10);
        Assert.AreEqual(23.209251158954356, chiInv10.NumberValue, 1e-9);
        Assert.AreEqual(0.001, chiRound.NumberValue, 1e-11);
        Assert.AreEqual(0.000308192, chiTest.NumberValue, 1e-6);

        Assert.AreEqual(0.5, fCdfSym.NumberValue, 1e-12);
        Assert.AreEqual(0.5, fRtSym.NumberValue, 1e-12);
        Assert.AreEqual(1.0, fInvSym.NumberValue, 1e-11);
        Assert.AreEqual(6.16313227920996, fInvRt.NumberValue, 1e-8);
        Assert.AreEqual(0.95, fRound.NumberValue, 1e-11);
        Assert.AreEqual(0.648317846786175, fTest.NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試離散機率分佈 (<c>BINOM.DIST*</c>、<c>BINOM.INV</c>、<c>NEGBINOM.DIST</c>、<c>POISSON.DIST</c>、<c>HYPGEOM.DIST</c>)。
    /// </summary>
    [TestMethod]
    public void Given_DiscreteProbabilityDistributions_When_Evaluating_Then_MatchesExactCombinatorialProbabilities()
    {
        // Arrange
        FormulaValue binPmf = Eval("=BINOM.DIST(2, 5, 0.5, FALSE)");
        // Act
        FormulaValue binCdf = Eval("=BINOM.DIST(2, 5, 0.5, TRUE)");
        FormulaValue binRange = Eval("=BINOM.DIST.RANGE(5, 0.5, 1, 3)");
        FormulaValue binInv = Eval("=BINOM.INV(5, 0.5, 0.5)");
        FormulaValue critBinom = Eval("=CRITBINOM(6, 0.5, 0.75)");
        FormulaValue negBinPmf = Eval("=NEGBINOM.DIST(2, 3, 0.5, FALSE)");
        FormulaValue negBinCdf = Eval("=NEGBINOM.DIST(2, 3, 0.5, TRUE)");
        FormulaValue poisPmf = Eval("=POISSON.DIST(0, 2, FALSE)");
        FormulaValue poisCdf = Eval("=POISSON.DIST(2, 2, TRUE)");
        FormulaValue hypPmf = Eval("=HYPGEOM.DIST(1, 4, 8, 20, FALSE)");
        FormulaValue hypCdf = Eval("=HYPGEOM.DIST(1, 4, 8, 20, TRUE)");

        // Assert
        Assert.AreEqual(0.3125, binPmf.NumberValue, 1e-12);
        Assert.AreEqual(0.5, binCdf.NumberValue, 1e-12);
        Assert.AreEqual(0.78125, binRange.NumberValue, 1e-12);
        Assert.AreEqual(2.0, binInv.NumberValue, 1e-12);
        Assert.AreEqual(4.0, critBinom.NumberValue, 1e-12);
        Assert.AreEqual(0.1875, negBinPmf.NumberValue, 1e-12);
        Assert.AreEqual(0.5, negBinCdf.NumberValue, 1e-12);
        Assert.AreEqual(Math.Exp(-2.0), poisPmf.NumberValue, 1e-12);
        Assert.AreEqual(5.0 * Math.Exp(-2.0), poisCdf.NumberValue, 1e-12);
        Assert.AreEqual(1760.0 / 4845.0, hypPmf.NumberValue, 1e-12);
        Assert.AreEqual((495.0 + 1760.0) / 4845.0, hypCdf.NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試連續分佈 (<c>EXPON.DIST</c>、<c>GAMMA.DIST/INV</c>、<c>BETA.DIST/INV</c>、<c>WEIBULL.DIST</c>)、信賴區間與 <c>Z.TEST</c>。
    /// </summary>
    [TestMethod]
    public void Given_ContinuousDistributionsConfidenceAndZTest_When_Evaluating_Then_MatchesAnalyticValues()
    {
        // Arrange
        FormulaValue expCdf = Eval("=EXPON.DIST(1, 2, TRUE)");
        // Act
        FormulaValue expPdf = Eval("=EXPON.DIST(1, 2, FALSE)");
        FormulaValue gamCdf = Eval("=GAMMA.DIST(2, 1, 2, TRUE)");
        FormulaValue gamInv = Eval("=GAMMA.INV(GAMMA.DIST(2, 1, 2, TRUE), 1, 2)");
        FormulaValue gamInvNonInt = Eval("=GAMMA.DIST(GAMMA.INV(0.7, 2.5, 3), 2.5, 3, TRUE)");
        FormulaValue betaCdf = Eval("=BETA.DIST(5, 2, 2, TRUE, 0, 10)");
        FormulaValue betaPdf = Eval("=BETA.DIST(0.5, 2, 2, FALSE)");
        FormulaValue betaInv = Eval("=BETA.INV(0.5, 2, 2, 0, 10)");
        FormulaValue betaRound = Eval("=BETA.DIST(BETA.INV(0.8, 3, 5, 2, 12), 3, 5, TRUE, 2, 12)");
        FormulaValue weibCdf = Eval("=WEIBULL.DIST(2, 2, 2, TRUE)");
        FormulaValue weibPdf = Eval("=WEIBULL.DIST(2, 2, 2, FALSE)");
        FormulaValue confNorm = Eval("=CONFIDENCE.NORM(0.05, 2.5, 100)");
        FormulaValue confT = Eval("=CONFIDENCE.T(0.05, 2.5, 11)");
        FormulaValue zTest = Eval("=Z.TEST({3,6,7,8,6,5,4,2,1,9}, 4)");

        // Assert
        Assert.AreEqual(1.0 - Math.Exp(-2.0), expCdf.NumberValue, 1e-12);
        Assert.AreEqual(2.0 * Math.Exp(-2.0), expPdf.NumberValue, 1e-12);
        Assert.AreEqual(1.0 - Math.Exp(-1.0), gamCdf.NumberValue, 1e-12);
        Assert.AreEqual(2.0, gamInv.NumberValue, 1e-10);
        Assert.AreEqual(0.7, gamInvNonInt.NumberValue, 1e-11);
        Assert.AreEqual(0.5, betaCdf.NumberValue, 1e-12);
        Assert.AreEqual(1.5, betaPdf.NumberValue, 1e-12);
        Assert.AreEqual(5.0, betaInv.NumberValue, 1e-11);
        Assert.AreEqual(0.8, betaRound.NumberValue, 1e-11);
        Assert.AreEqual(1.0 - Math.Exp(-1.0), weibCdf.NumberValue, 1e-12);
        Assert.AreEqual(Math.Exp(-1.0), weibPdf.NumberValue, 1e-12);
        Assert.AreEqual(1.959963984540054 * 0.25, confNorm.NumberValue, 1e-10);
        Assert.AreEqual(2.2281388519649385 * 2.5 / Math.Sqrt(11.0), confT.NumberValue, 1e-10);
        Assert.AreEqual(0.09057419685136381, zTest.NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試所有分佈與反函式在非法參數範圍時正確回傳 <c>#NUM!</c> 或 <c>#DIV/0!</c> 錯誤碼。
    /// </summary>
    [TestMethod]
    [DataRow("=NORM.INV(0, 0, 1)", "#NUM!")]
    [DataRow("=NORM.INV(1, 0, 1)", "#NUM!")]
    [DataRow("=T.DIST.2T(-1, 5)", "#NUM!")]
    [DataRow("=CHISQ.INV(0.5, 0)", "#NUM!")]
    [DataRow("=F.DIST(-0.1, 2, 3, TRUE)", "#NUM!")]
    [DataRow("=BETA.INV(0.5, 2, 3, 10, 5)", "#NUM!")]
    [DataRow("=CONFIDENCE.T(0.05, 1, 1)", "#DIV/0!")]
    public void Given_InvalidDistributionDomainArguments_When_Evaluating_Then_ReturnsExpectedExcelError(string formula, string expectedError)
    {
        // Arrange
        // Act
        FormulaValue actual = Eval(formula);

        // Assert
        Assert.IsTrue(actual.IsError);
        Assert.AreEqual(expectedError, actual.ErrorCode);
    }
}
