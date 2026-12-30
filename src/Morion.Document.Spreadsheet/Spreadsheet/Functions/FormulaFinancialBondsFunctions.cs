using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

internal static class FormulaFinancialBondsFunctions
{
    internal static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["ACCRINT"] = FnAccrInt;
        map["ACCRINTM"] = FnAccrIntM;
        map["DISC"] = FnDisc;
        map["INTRATE"] = FnIntRate;
        map["RECEIVED"] = FnReceived;
        map["PRICEDISC"] = FnPriceDisc;
        map["PRICEMAT"] = FnPriceMat;
        map["YIELDDISC"] = FnYieldDisc;
        map["YIELDMAT"] = FnYieldMat;
        map["PRICE"] = FnPrice;
        map["YIELD"] = FnYield;
        map["DURATION"] = static (c, s, a) => FnDurationCore(c, s, a, modified: false);
        map["MDURATION"] = static (c, s, a) => FnDurationCore(c, s, a, modified: true);
        map["TBILLEQ"] = FnTBillEq;
        map["TBILLPRICE"] = FnTBillPrice;
        map["TBILLYIELD"] = FnTBillYield;
        map["COUPDAYBS"] = static (c, s, a) => FnCoupCore(c, s, a, mode: 0);
        map["COUPDAYS"] = static (c, s, a) => FnCoupCore(c, s, a, mode: 1);
        map["COUPDAYSNC"] = static (c, s, a) => FnCoupCore(c, s, a, mode: 2);
        map["COUPNCD"] = static (c, s, a) => FnCoupCore(c, s, a, mode: 3);
        map["COUPNUM"] = static (c, s, a) => FnCoupCore(c, s, a, mode: 4);
        map["COUPPCD"] = static (c, s, a) => FnCoupCore(c, s, a, mode: 5);
        map["ODDFPRICE"] = FnOddFPrice;
        map["ODDFYIELD"] = FnOddFYield;
        map["ODDLPRICE"] = FnOddLPrice;
        map["ODDLYIELD"] = FnOddLYield;
    }

    private static FormulaValue FnAccrInt(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 6 or > 8) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double issue, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double firstInt, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[2], out double settlement, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out double rate, out err)) return err;
        double par = 1000.0;
        if (args[4] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[4], out par, out err)) return err;
        }
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[5], out double freqD, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 6, out int basis, out err)) return err;

        bool calcMethod = true;
        if (args.Count == 8 && args[7] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue cv = ctx.Eval(args[7], sheet).AsScalar();
            if (cv.IsError) return cv;
            if (!cv.TryAsBoolean(out calcMethod)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        int freq = (int)Math.Truncate(freqD);
        if (!FormulaFinancialBondsHelpers.IsValidFrequency(freq) || rate <= 0.0 || par <= 0.0 || issue >= settlement)
            return FormulaValue.FromError(FormulaValue.NumError);

        double startDate = (!calcMethod && settlement > firstInt) ? firstInt : issue;
        if (basis == 1)
        {
            // Sum fractional quasi-coupon periods from startDate to settlement anchored at firstInt.
            int stepMonths = 12 / freq;
            if (!SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(firstInt, ctx.IsDate1904, out int fy, out int fm, out int fd))
                return FormulaValue.FromError(FormulaValue.NumError);
            bool isEom = FormulaFinancialBondsHelpers.IsEndOfMonth(fy, fm, fd, ctx.IsDate1904);

            int k = 0;
            bool TryAnchor(int steps, out double serial) =>
                FormulaFinancialBondsHelpers.TryAddQuasiMonths(fy, fm, Math.Max(1, fd), steps * stepMonths, isEom, ctx.IsDate1904, out serial);

            while (TryAnchor(k, out double anchorCur) && anchorCur > startDate)
            {
                k--;
                if (k < -40_000) return FormulaValue.FromError(FormulaValue.NumError);
            }

            double fracSum = 0.0;
            int guard = 0;
            while (TryAnchor(k, out double qL) && qL < settlement)
            {
                if (++guard > 40_000 || !TryAnchor(k + 1, out double qR) || qR <= qL)
                    return FormulaValue.FromError(FormulaValue.NumError);
                double segStart = Math.Max(startDate, qL);
                double segEnd = Math.Min(settlement, qR);
                if (segEnd > segStart) fracSum += (segEnd - segStart) / (qR - qL);
                k++;
            }
            return FormulaValue.FromNumber(par * (rate / freq) * fracSum);
        }

        if (!FormulaDateTimeFunctions.TryCalcYearFrac(startDate, settlement, basis, ctx.IsDate1904, out double yf))
            return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(par * rate * yf);
    }

    private static FormulaValue FnAccrIntM(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double issue, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double settlement, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[2], out double rate, out err)) return err;
        double par = 1000.0;
        if (args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out par, out err)) return err;
        }
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 4, out int basis, out err)) return err;

        if (rate <= 0.0 || par <= 0.0 || issue >= settlement) return FormulaValue.FromError(FormulaValue.NumError);
        double yf = FormulaDateTimeFunctions.CalcYearFrac(issue, settlement, basis, ctx.IsDate1904);
        return FormulaValue.FromNumber(par * rate * yf);
    }

    private static FormulaValue FnDisc(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 4 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[2], out double pr, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out double redemption, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 4, out int basis, out err)) return err;

        if (settlement >= maturity || pr <= 0.0 || redemption <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        double yf = FormulaDateTimeFunctions.CalcYearFrac(settlement, maturity, basis, ctx.IsDate1904);
        return FormulaValue.FromNumber((redemption - pr) / redemption / yf);
    }

    private static FormulaValue FnIntRate(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 4 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[2], out double investment, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out double redemption, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 4, out int basis, out err)) return err;

        if (settlement >= maturity || investment <= 0.0 || redemption <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        double yf = FormulaDateTimeFunctions.CalcYearFrac(settlement, maturity, basis, ctx.IsDate1904);
        return FormulaValue.FromNumber((redemption - investment) / investment / yf);
    }

    private static FormulaValue FnReceived(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 4 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[2], out double investment, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out double discount, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 4, out int basis, out err)) return err;

        if (settlement >= maturity || investment <= 0.0 || discount <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        double yf = FormulaDateTimeFunctions.CalcYearFrac(settlement, maturity, basis, ctx.IsDate1904);
        double denom = 1.0 - discount * yf;
        return denom <= 0.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(investment / denom);
    }

    private static FormulaValue FnPriceDisc(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 4 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[2], out double discount, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out double redemption, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 4, out int basis, out err)) return err;

        if (settlement >= maturity || discount <= 0.0 || redemption <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        double yf = FormulaDateTimeFunctions.CalcYearFrac(settlement, maturity, basis, ctx.IsDate1904);
        return FormulaValue.FromNumber(redemption - discount * redemption * yf);
    }

    private static FormulaValue FnYieldDisc(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 4 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[2], out double pr, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out double redemption, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 4, out int basis, out err)) return err;

        if (settlement >= maturity || pr <= 0.0 || redemption <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        double yf = FormulaDateTimeFunctions.CalcYearFrac(settlement, maturity, basis, ctx.IsDate1904);
        return FormulaValue.FromNumber((redemption - pr) / pr / yf);
    }

    private static FormulaValue FnPriceMat(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 5 or > 6) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[2], out double issue, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out double rate, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[4], out double yld, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 5, out int basis, out err)) return err;

        if (settlement >= maturity || issue >= settlement || rate < 0.0 || yld < 0.0)
            return FormulaValue.FromError(FormulaValue.NumError);

        double dimB = FormulaDateTimeFunctions.CalcYearFrac(issue, maturity, basis, ctx.IsDate1904);
        double dsmB = FormulaDateTimeFunctions.CalcYearFrac(settlement, maturity, basis, ctx.IsDate1904);
        double aB = FormulaDateTimeFunctions.CalcYearFrac(issue, settlement, basis, ctx.IsDate1904);
        return FormulaValue.FromNumber((100.0 + dimB * rate * 100.0) / (1.0 + dsmB * yld) - aB * rate * 100.0);
    }

    private static FormulaValue FnYieldMat(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 5 or > 6) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[2], out double issue, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out double rate, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[4], out double pr, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 5, out int basis, out err)) return err;

        if (settlement >= maturity || issue >= settlement || rate < 0.0 || pr <= 0.0)
            return FormulaValue.FromError(FormulaValue.NumError);

        double dimB = FormulaDateTimeFunctions.CalcYearFrac(issue, maturity, basis, ctx.IsDate1904);
        double dsmB = FormulaDateTimeFunctions.CalcYearFrac(settlement, maturity, basis, ctx.IsDate1904);
        double aB = FormulaDateTimeFunctions.CalcYearFrac(issue, settlement, basis, ctx.IsDate1904);
        return FormulaValue.FromNumber(((100.0 + dimB * rate * 100.0) / (pr + aB * rate * 100.0) - 1.0) / dsmB);
    }

    private static FormulaValue FnPrice(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 6 or > 7) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[2], out double rate, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out double yld, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[4], out double redemption, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[5], out double freqD, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 6, out int basis, out err)) return err;

        int freq = (int)Math.Truncate(freqD);
        if (settlement >= maturity || rate < 0.0 || yld < 0.0 || redemption <= 0.0 || !FormulaFinancialBondsHelpers.IsValidFrequency(freq))
            return FormulaValue.FromError(FormulaValue.NumError);

        return FormulaValue.FromNumber(FormulaFinancialBondsHelpers.CalcBondPrice(
            settlement, maturity, rate, yld, redemption, freq, basis, ctx.IsDate1904));
    }

    private static FormulaValue FnYield(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 6 or > 7) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[2], out double rate, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out double pr, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[4], out double redemption, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[5], out double freqD, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 6, out int basis, out err)) return err;

        int freq = (int)Math.Truncate(freqD);
        if (settlement >= maturity || rate < 0.0 || pr <= 0.0 || redemption <= 0.0 || !FormulaFinancialBondsHelpers.IsValidFrequency(freq))
            return FormulaValue.FromError(FormulaValue.NumError);

        FormulaFinancialBondsHelpers.GetCouponSchedule(settlement, maturity, freq, ctx.IsDate1904, out _, out _, out int n);
        if (n == 1)
        {
            double e = FormulaFinancialBondsHelpers.CalcCoupDays(settlement, maturity, freq, basis, ctx.IsDate1904);
            double a = FormulaFinancialBondsHelpers.CalcCoupDayBS(settlement, maturity, freq, basis, ctx.IsDate1904);
            double dsc = FormulaFinancialBondsHelpers.CalcCoupDaysNC(settlement, maturity, freq, basis, ctx.IsDate1904);
            double num = (redemption / 100.0 + rate / freq) - (pr / 100.0 + (a / e) * (rate / freq));
            double den = pr / 100.0 + (a / e) * (rate / freq);
            return FormulaValue.FromNumber((num / den) * freq * (e / dsc));
        }

        double guess = rate > 0.0 ? rate : 0.05;
        return FormulaFinancialBondsHelpers.TrySolveYield(
            y => FormulaFinancialBondsHelpers.CalcBondPrice(settlement, maturity, rate, y, redemption, freq, basis, ctx.IsDate1904),
            pr,
            guess,
            freq,
            out double solved)
            ? FormulaValue.FromNumber(solved)
            : FormulaValue.FromError(FormulaValue.NumError);
    }

    private static FormulaValue FnDurationCore(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool modified)
    {
        if (args.Count is < 5 or > 6) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[2], out double couponRate, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out double yld, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[4], out double freqD, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 5, out int basis, out err)) return err;

        int freq = (int)Math.Truncate(freqD);
        if (settlement >= maturity || couponRate < 0.0 || yld < 0.0 || !FormulaFinancialBondsHelpers.IsValidFrequency(freq))
            return FormulaValue.FromError(FormulaValue.NumError);

        if (!FormulaFinancialBondsHelpers.TryGetCouponSchedule(settlement, maturity, freq, ctx.IsDate1904, out _, out _, out int n))
            return FormulaValue.FromError(FormulaValue.NumError);
        double e = FormulaFinancialBondsHelpers.CalcCoupDays(settlement, maturity, freq, basis, ctx.IsDate1904);
        double dsc = FormulaFinancialBondsHelpers.CalcCoupDaysNC(settlement, maturity, freq, basis, ctx.IsDate1904);
        double dscE = dsc / e;
        double c = 100.0 * couponRate / freq;
        double r = 1.0 + yld / freq;

        // Zero-coupon bond has a single cash flow at maturity, so its discount factor cancels identically.
        if (c == 0.0)
        {
            double zeroDur = (n - 1.0 + dscE) / freq;
            return FormulaValue.FromNumber(modified ? zeroDur / r : zeroDur);
        }

        // Factor out r^(-dscE) from both numerator and denominator to avoid Pow(r, t) overflow/underflow.
        double weightedSum = 0.0;
        double pvSum = 0.0;
        double disc = 1.0;
        double invR = 1.0 / r;
        for (int k = 1; k <= n; k++)
        {
            double t = k - 1.0 + dscE;
            double cf = k == n ? c + 100.0 : c;
            double pv = cf * disc;
            weightedSum += (t / freq) * pv;
            pvSum += pv;
            disc *= invR;
        }

        double duration = weightedSum / pvSum;
        return FormulaValue.FromNumber(modified ? duration / r : duration);
    }

    private static FormulaValue FnTBillPrice(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[2], out double discount, out err)) return err;

        double dsm = maturity - settlement;
        if (dsm <= 0.0 || dsm > 365.0 || discount <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        double pr = 100.0 * (1.0 - discount * dsm / 360.0);
        return pr <= 0.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(pr);
    }

    private static FormulaValue FnTBillYield(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[2], out double pr, out err)) return err;

        double dsm = maturity - settlement;
        if (dsm <= 0.0 || dsm > 365.0 || pr <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(((100.0 - pr) / pr) * (360.0 / dsm));
    }

    private static FormulaValue FnTBillEq(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[2], out double discount, out err)) return err;

        double dsm = maturity - settlement;
        if (dsm <= 0.0 || dsm > 365.0 || discount <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);

        if (dsm <= 182.0)
        {
            double denom = 360.0 - discount * dsm;
            return denom <= 0.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber((365.0 * discount) / denom);
        }

        double pr = 1.0 - discount * dsm / 360.0;
        if (pr <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        double t = dsm / 365.0;
        double disc = t * t - (2.0 * t - 1.0) * (1.0 - 1.0 / pr);
        if (disc < 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber((-2.0 * t + 2.0 * Math.Sqrt(disc)) / (2.0 * t - 1.0));
    }

    private static FormulaValue FnCoupCore(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, int mode)
    {
        if (args.Count is < 3 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[2], out double freqD, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 3, out int basis, out err)) return err;

        int freq = (int)Math.Truncate(freqD);
        if (settlement >= maturity || !FormulaFinancialBondsHelpers.IsValidFrequency(freq))
            return FormulaValue.FromError(FormulaValue.NumError);

        FormulaFinancialBondsHelpers.GetCouponSchedule(settlement, maturity, freq, ctx.IsDate1904, out double pcd, out double ncd, out int coupNum);
        return mode switch
        {
            0 => FormulaValue.FromNumber(FormulaFinancialBondsHelpers.CalcCoupDayBS(settlement, maturity, freq, basis, ctx.IsDate1904)),
            1 => FormulaValue.FromNumber(FormulaFinancialBondsHelpers.CalcCoupDays(settlement, maturity, freq, basis, ctx.IsDate1904)),
            2 => FormulaValue.FromNumber(FormulaFinancialBondsHelpers.CalcCoupDaysNC(settlement, maturity, freq, basis, ctx.IsDate1904)),
            3 => FormulaValue.FromNumber(ncd),
            4 => FormulaValue.FromNumber(coupNum),
            _ => FormulaValue.FromNumber(pcd)
        };
    }

    private static FormulaValue FnOddFPrice(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 8 or > 9) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[2], out double issue, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[3], out double firstCoupon, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[4], out double rate, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[5], out double yld, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[6], out double redemption, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[7], out double freqD, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 8, out int basis, out err)) return err;

        int freq = (int)Math.Truncate(freqD);
        if (issue >= settlement || settlement >= firstCoupon || firstCoupon >= maturity ||
            rate < 0.0 || yld < 0.0 || redemption <= 0.0 || !FormulaFinancialBondsHelpers.IsValidFrequency(freq))
        {
            return FormulaValue.FromError(FormulaValue.NumError);
        }

        return FormulaValue.FromNumber(FormulaFinancialBondsHelpers.CalcOddFirstPrice(
            settlement, maturity, issue, firstCoupon, rate, yld, redemption, freq, basis, ctx.IsDate1904));
    }

    private static FormulaValue FnOddFYield(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 8 or > 9) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[2], out double issue, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[3], out double firstCoupon, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[4], out double rate, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[5], out double pr, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[6], out double redemption, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[7], out double freqD, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 8, out int basis, out err)) return err;

        int freq = (int)Math.Truncate(freqD);
        if (issue >= settlement || settlement >= firstCoupon || firstCoupon >= maturity ||
            rate < 0.0 || pr <= 0.0 || redemption <= 0.0 || !FormulaFinancialBondsHelpers.IsValidFrequency(freq))
        {
            return FormulaValue.FromError(FormulaValue.NumError);
        }

        double guess = rate > 0.0 ? rate : 0.05;
        return FormulaFinancialBondsHelpers.TrySolveYield(
            y => FormulaFinancialBondsHelpers.CalcOddFirstPrice(settlement, maturity, issue, firstCoupon, rate, y, redemption, freq, basis, ctx.IsDate1904),
            pr,
            guess,
            freq,
            out double solved)
            ? FormulaValue.FromNumber(solved)
            : FormulaValue.FromError(FormulaValue.NumError);
    }

    private static FormulaValue FnOddLPrice(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 7 or > 8) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[2], out double lastInt, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out double rate, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[4], out double yld, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[5], out double redemption, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[6], out double freqD, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 7, out int basis, out err)) return err;

        int freq = (int)Math.Truncate(freqD);
        if (lastInt >= settlement || settlement >= maturity || rate < 0.0 || yld < 0.0 || redemption <= 0.0 ||
            !FormulaFinancialBondsHelpers.IsValidFrequency(freq))
        {
            return FormulaValue.FromError(FormulaValue.NumError);
        }

        if (!FormulaFinancialBondsHelpers.TryCalcOddLastTerms(settlement, maturity, lastInt, freq, basis, ctx.IsDate1904, out double dc, out double a, out double dsc))
            return FormulaValue.FromError(FormulaValue.NumError);
        double c = 100.0 * rate / freq;
        return FormulaValue.FromNumber((redemption + c * dc) / (1.0 + dsc * yld / freq) - c * a);
    }

    private static FormulaValue FnOddLYield(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 7 or > 8) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[0], out double settlement, out FormulaValue err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[1], out double maturity, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalDate(ctx, sheet, args[2], out double lastInt, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[3], out double rate, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[4], out double pr, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[5], out double redemption, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalNum(ctx, sheet, args[6], out double freqD, out err)) return err;
        if (!FormulaFinancialBondsHelpers.TryEvalOptBasis(ctx, sheet, args, 7, out int basis, out err)) return err;

        int freq = (int)Math.Truncate(freqD);
        if (lastInt >= settlement || settlement >= maturity || rate < 0.0 || pr <= 0.0 || redemption <= 0.0 ||
            !FormulaFinancialBondsHelpers.IsValidFrequency(freq))
        {
            return FormulaValue.FromError(FormulaValue.NumError);
        }

        if (!FormulaFinancialBondsHelpers.TryCalcOddLastTerms(settlement, maturity, lastInt, freq, basis, ctx.IsDate1904, out double dc, out double a, out double dsc) ||
            dsc == 0.0)
            return FormulaValue.FromError(FormulaValue.NumError);
        double c = 100.0 * rate / freq;
        return FormulaValue.FromNumber(((redemption + c * dc) / (pr + c * a) - 1.0) * freq / dsc);
    }
}
