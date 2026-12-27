using System;

namespace Morion.Document.Spreadsheet;

internal static class FormulaFinancialBondsHelpers
{
    internal static bool IsValidFrequency(int freq) => freq is 1 or 2 or 4;

    internal static bool IsValidBasis(int basis) => basis is >= 0 and <= 4;

    internal static bool TryEvalDate(EvalContext ctx, string sheet, FormulaExpression expr, out double dateSerial, out FormulaValue err)
    {
        FormulaValue v = ctx.Eval(expr, sheet).AsScalar();
        if (v.IsError) { dateSerial = 0.0; err = v; return false; }
        if (!FormulaDateTimeFunctions.TryCoerceDateSerial(v, ctx.IsDate1904, out double raw))
        {
            dateSerial = 0.0;
            err = FormulaValue.FromError(FormulaValue.ValueError);
            return false;
        }
        dateSerial = Math.Floor(raw);
        if (dateSerial < 0.0) { err = FormulaValue.FromError(FormulaValue.NumError); return false; }
        err = FormulaValue.Empty;
        return true;
    }

    internal static bool TryEvalNum(EvalContext ctx, string sheet, FormulaExpression expr, out double val, out FormulaValue err)
    {
        FormulaValue v = ctx.Eval(expr, sheet).AsScalar();
        if (v.IsError) { val = 0.0; err = v; return false; }
        if (!v.TryAsNumber(out val)) { err = FormulaValue.FromError(FormulaValue.ValueError); return false; }
        err = FormulaValue.Empty;
        return true;
    }

    internal static bool TryEvalOptBasis(
        EvalContext ctx,
        string sheet,
        System.Collections.Generic.IReadOnlyList<FormulaExpression> args,
        int idx,
        out int basis,
        out FormulaValue err)
    {
        if (idx >= args.Count || args[idx] is FormulaOmittedArgumentExpression)
        {
            basis = 0;
            err = FormulaValue.Empty;
            return true;
        }
        if (!TryEvalNum(ctx, sheet, args[idx], out double bd, out err)) { basis = 0; return false; }
        basis = (int)Math.Truncate(bd);
        if (!IsValidBasis(basis)) { err = FormulaValue.FromError(FormulaValue.NumError); return false; }
        return true;
    }

    internal static void GetCouponSchedule(
        double settlement,
        double maturity,
        int freq,
        bool isDate1904,
        out double pcd,
        out double ncd,
        out int coupNum)
    {
        int stepMonths = 12 / freq;
        SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(maturity, isDate1904, out int my, out int mm, out int md);
        SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(settlement, isDate1904, out int sy, out int sm, out _);
        bool isMatEom = IsEndOfMonth(my, mm, md, isDate1904);

        int approxSteps = Math.Max(1, ((my - sy) * 12 + (mm - sm)) / stepMonths);
        int k = approxSteps;

        double StepDate(int stepsBack)
        {
            FormulaDateTimeFunctions.AddCalendarMonths(my, mm, Math.Max(1, md), -stepsBack * stepMonths, isMatEom, isDate1904, out double s);
            return s;
        }

        while (StepDate(k) > settlement) k++;
        while (k > 1 && StepDate(k - 1) <= settlement) k--;

        pcd = StepDate(k);
        ncd = StepDate(k - 1);
        coupNum = k;
    }

    internal static double CalcCoupDayBS(double settlement, double maturity, int freq, int basis, bool isDate1904)
    {
        GetCouponSchedule(settlement, maturity, freq, isDate1904, out double pcd, out _, out _);
        return DaysBetweenBasis(pcd, settlement, basis, isDate1904);
    }

    internal static double CalcCoupDays(double settlement, double maturity, int freq, int basis, bool isDate1904)
    {
        if (basis is 0 or 2 or 4) return 360.0 / freq;
        if (basis == 3) return 365.0 / freq;
        GetCouponSchedule(settlement, maturity, freq, isDate1904, out double pcd, out double ncd, out _);
        return ncd - pcd;
    }

    internal static double CalcCoupDaysNC(double settlement, double maturity, int freq, int basis, bool isDate1904)
    {
        if (basis == 0)
        {
            return CalcCoupDays(settlement, maturity, freq, basis, isDate1904) -
                   CalcCoupDayBS(settlement, maturity, freq, basis, isDate1904);
        }
        GetCouponSchedule(settlement, maturity, freq, isDate1904, out _, out double ncd, out _);
        return DaysBetweenBasis(settlement, ncd, basis, isDate1904);
    }

    internal static double DaysBetweenBasis(double startSerial, double endSerial, int basis, bool isDate1904) => basis switch
    {
        0 => FormulaDateTimeFunctions.CalcDays360Us(startSerial, endSerial, isDate1904),
        4 => FormulaDateTimeFunctions.CalcDays360Eu(startSerial, endSerial, isDate1904),
        _ => endSerial - startSerial
    };

    internal static double QuasiPeriodLength(double startSerial, double endSerial, int freq, int basis) => basis switch
    {
        0 or 2 or 4 => 360.0 / freq,
        3 => 365.0 / freq,
        _ => endSerial - startSerial
    };

    internal static double CalcBondPrice(
        double settlement,
        double maturity,
        double rate,
        double yld,
        double redemption,
        int freq,
        int basis,
        bool isDate1904)
    {
        GetCouponSchedule(settlement, maturity, freq, isDate1904, out _, out _, out int n);
        double e = CalcCoupDays(settlement, maturity, freq, basis, isDate1904);
        double a = CalcCoupDayBS(settlement, maturity, freq, basis, isDate1904);
        double dsc = CalcCoupDaysNC(settlement, maturity, freq, basis, isDate1904);
        double coupon = 100.0 * rate / freq;

        if (n == 1)
        {
            double t1 = coupon + redemption;
            double t2 = (yld / freq) * (dsc / e) + 1.0;
            double t3 = coupon * (a / e);
            return t1 / t2 - t3;
        }

        double r = 1.0 + yld / freq;
        double dscE = dsc / e;
        double pv = redemption / Math.Pow(r, n - 1.0 + dscE);
        for (int k = 1; k <= n; k++)
        {
            pv += coupon / Math.Pow(r, k - 1.0 + dscE);
        }
        return pv - coupon * (a / e);
    }

    internal static double CalcOddFirstPrice(
        double settlement,
        double maturity,
        double issue,
        double firstCoupon,
        double rate,
        double yld,
        double redemption,
        int freq,
        int basis,
        bool isDate1904)
    {
        int stepMonths = 12 / freq;
        SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(firstCoupon, isDate1904, out int fy, out int fm, out int fd);
        bool isFcEom = IsEndOfMonth(fy, fm, fd, isDate1904);

        // Count regular coupons after firstCoupon plus firstCoupon itself.
        int regularAfter = 0;
        if (maturity > firstCoupon)
        {
            GetCouponSchedule(firstCoupon, maturity, freq, isDate1904, out _, out _, out regularAfter);
        }
        int totalCoupons = 1 + regularAfter;
        double coupon = 100.0 * rate / freq;
        double r = 1.0 + yld / freq;

        FormulaDateTimeFunctions.AddCalendarMonths(fy, fm, Math.Max(1, fd), -stepMonths, isFcEom, isDate1904, out double prevQuasi);

        if (issue >= prevQuasi)
        {
            // Short odd first coupon period.
            double e = QuasiPeriodLength(prevQuasi, firstCoupon, freq, basis);
            double dfc = DaysBetweenBasis(issue, firstCoupon, basis, isDate1904);
            double dsc = DaysBetweenBasis(settlement, firstCoupon, basis, isDate1904);
            double a = DaysBetweenBasis(issue, settlement, basis, isDate1904);
            double dscE = dsc / e;

            double pv = redemption / Math.Pow(r, totalCoupons - 1.0 + dscE);
            pv += coupon * (dfc / e) / Math.Pow(r, dscE);
            for (int k = 2; k <= totalCoupons; k++)
            {
                pv += coupon / Math.Pow(r, k - 1.0 + dscE);
            }
            return pv - coupon * (a / e);
        }

        // Long odd first coupon period: step quasi-coupons backward from firstCoupon until <= issue.
        double dcSum = 0.0;
        double accSum = 0.0;
        double dscSum = 0.0;
        int nq = 0;
        double qRight = firstCoupon;
        int step = 1;
        while (qRight > issue)
        {
            FormulaDateTimeFunctions.AddCalendarMonths(fy, fm, Math.Max(1, fd), -step * stepMonths, isFcEom, isDate1904, out double qLeft);
            double nl = QuasiPeriodLength(qLeft, qRight, freq, basis);

            double segStart = Math.Max(issue, qLeft);
            dcSum += DaysBetweenBasis(segStart, qRight, basis, isDate1904) / nl;

            if (segStart < settlement)
            {
                double accEnd = Math.Min(settlement, qRight);
                accSum += DaysBetweenBasis(segStart, accEnd, basis, isDate1904) / nl;
            }

            if (qRight > settlement)
            {
                if (qLeft >= settlement) nq++;
                else dscSum = DaysBetweenBasis(settlement, qRight, basis, isDate1904) / nl;
            }

            qRight = qLeft;
            step++;
        }

        double expFirst = dscSum + nq;
        double totalPv = redemption / Math.Pow(r, totalCoupons - 1.0 + expFirst);
        totalPv += coupon * dcSum / Math.Pow(r, expFirst);
        for (int k = 2; k <= totalCoupons; k++)
        {
            totalPv += coupon / Math.Pow(r, k - 1.0 + expFirst);
        }
        return totalPv - coupon * accSum;
    }

    internal static bool TryCalcOddLastTerms(
        double settlement,
        double maturity,
        double lastInterest,
        int freq,
        int basis,
        bool isDate1904,
        out double dcSum,
        out double aSum,
        out double dscSum)
    {
        dcSum = 0.0;
        aSum = 0.0;
        dscSum = 0.0;
        int stepMonths = 12 / freq;
        if (!SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(lastInterest, isDate1904, out int ly, out int lm, out int ld))
            return false;
        bool isLastEom = IsEndOfMonth(ly, lm, ld, isDate1904);

        double qLeft = lastInterest;
        int step = 1;
        while (qLeft < maturity)
        {
            if (step > 40_000 ||
                !FormulaDateTimeFunctions.AddCalendarMonths(ly, lm, Math.Max(1, ld), step * stepMonths, isLastEom, isDate1904, out double qRight) ||
                qRight <= qLeft)
            {
                return false;
            }

            double nl = QuasiPeriodLength(qLeft, qRight, freq, basis);
            if (nl <= 0.0) return false;
            double matEnd = Math.Min(qRight, maturity);

            dcSum += DaysBetweenBasis(qLeft, matEnd, basis, isDate1904) / nl;

            if (qLeft < settlement)
            {
                double accEnd = Math.Min(qRight, settlement);
                aSum += DaysBetweenBasis(qLeft, accEnd, basis, isDate1904) / nl;
            }

            if (matEnd > settlement)
            {
                double dscStart = Math.Max(qLeft, settlement);
                dscSum += DaysBetweenBasis(dscStart, matEnd, basis, isDate1904) / nl;
            }

            qLeft = qRight;
            step++;
        }

        return true;
    }

    internal static bool TrySolveYield(Func<double, double> priceAtYield, double targetPrice, double initialGuess, out double yld)
    {
        double y = initialGuess;
        const double tol = 1e-9;

        for (int iter = 0; iter < 100; iter++)
        {
            double f = priceAtYield(y) - targetPrice;
            if (Math.Abs(f) < tol) { yld = y; return true; }

            double h = Math.Max(1e-7, Math.Abs(y) * 1e-6);
            double fPlus = priceAtYield(y + h) - targetPrice;
            double df = (fPlus - f) / h;
            if (Math.Abs(df) < 1e-14 || double.IsNaN(df) || double.IsInfinity(df)) break;

            double next = y - f / df;
            if (next < -0.99) next = (y - 0.99) * 0.5;
            if (Math.Abs(next - y) < tol) { yld = next; return true; }
            y = next;
        }

        // Bisection fallback across [-0.5, 10.0].
        double lo = -0.5, hi = 10.0;
        double fLo = priceAtYield(lo) - targetPrice;
        double fHi = priceAtYield(hi) - targetPrice;
        if (double.IsNaN(fLo) || double.IsNaN(fHi) || fLo * fHi > 0.0)
        {
            yld = 0.0;
            return false;
        }

        for (int iter = 0; iter < 100; iter++)
        {
            double mid = 0.5 * (lo + hi);
            double fMid = priceAtYield(mid) - targetPrice;
            if (Math.Abs(fMid) < tol || (hi - lo) < tol) { yld = mid; return true; }
            if ((fLo > 0.0 && fMid > 0.0) || (fLo < 0.0 && fMid < 0.0)) { lo = mid; fLo = fMid; }
            else { hi = mid; }
        }

        yld = 0.5 * (lo + hi);
        return true;
    }

    internal static bool IsEndOfMonth(int year, int month, int day, bool isDate1904)
    {
        int maxDay = (!isDate1904 && year == 1900 && month == 2)
            ? 29
            : DateTime.DaysInMonth(Math.Clamp(year, 1, 9999), month);
        return day == maxDay;
    }
}
