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
        double maxSerial = FormulaDateTimeFunctions.GetMaxExcelSerial(ctx.IsDate1904);
        if (!double.IsFinite(dateSerial) || dateSerial < 0.0 || dateSerial > maxSerial)
        {
            err = FormulaValue.FromError(FormulaValue.NumError);
            return false;
        }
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

    internal static bool TryAddQuasiMonths(
        int year,
        int month,
        int day,
        int deltaMonths,
        bool endOfMonth,
        bool isDate1904,
        out double serial)
    {
        serial = 0.0;
        long totalMonths = ((long)year * 12L) + (month - 1L) + deltaMonths;
        long targetYear = totalMonths / 12L;
        long rem = totalMonths % 12L;
        if (rem < 0)
        {
            rem += 12L;
            targetYear--;
        }
        int targetMonth = (int)rem + 1;
        if (targetYear < 1 || targetYear > 9999) return false;

        int maxDay = (!isDate1904 && targetYear == 1900 && targetMonth == 2)
            ? 29
            : DateTime.DaysInMonth((int)targetYear, targetMonth);
        int targetDay = endOfMonth ? maxDay : Math.Min(Math.Max(1, day), maxDay);

        if (!isDate1904 && targetYear == 1900 && targetMonth == 2 && targetDay == 29)
        {
            serial = 60.0;
            return true;
        }

        var dt = new DateTime((int)targetYear, targetMonth, targetDay, 0, 0, 0, DateTimeKind.Unspecified);
        if (isDate1904)
        {
            serial = (dt - new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Unspecified)).TotalDays;
            return true;
        }

        // Preserve exact Excel 1900 serial continuity across 1900-02-29 (serial 60) and pre-1900 quasi dates.
        serial = dt >= new DateTime(1900, 3, 1, 0, 0, 0, DateTimeKind.Unspecified)
            ? (dt - new DateTime(1899, 12, 30, 0, 0, 0, DateTimeKind.Unspecified)).TotalDays
            : (dt - new DateTime(1899, 12, 31, 0, 0, 0, DateTimeKind.Unspecified)).TotalDays;
        return true;
    }

    private static bool TryDecomposeQuasiDate(double serial, bool isDate1904, out int year, out int month, out int day)
    {
        if (serial >= 0.0 && SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(serial, isDate1904, out year, out month, out day))
        {
            return true;
        }

        year = month = day = 0;
        if (!double.IsFinite(serial)) return false;
        double whole = Math.Floor(serial);
        DateTime baseEpoch = isDate1904
            ? new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Unspecified)
            : new DateTime(1899, 12, 31, 0, 0, 0, DateTimeKind.Unspecified);
        double minDays = (DateTime.MinValue - baseEpoch).TotalDays;
        double maxDays = (DateTime.MaxValue - baseEpoch).TotalDays;
        if (whole < minDays || whole > maxDays) return false;
        DateTime dt = baseEpoch.AddDays(whole);
        year = dt.Year;
        month = dt.Month;
        day = dt.Day;
        return true;
    }

    internal static bool TryGetCouponSchedule(
        double settlement,
        double maturity,
        int freq,
        bool isDate1904,
        out double pcd,
        out double ncd,
        out int coupNum)
    {
        pcd = ncd = 0.0;
        coupNum = 0;
        int stepMonths = 12 / freq;
        if (!SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(maturity, isDate1904, out int my, out int mm, out int md) ||
            !SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(settlement, isDate1904, out int sy, out int sm, out _))
        {
            return false;
        }

        bool isMatEom = IsEndOfMonth(my, mm, md, isDate1904);
        int approxSteps = Math.Max(1, (((my - sy) * 12) + (mm - sm)) / stepMonths);
        int k = approxSteps;

        bool TryStepDate(int stepsBack, out double s) =>
            TryAddQuasiMonths(my, mm, Math.Max(1, md), -stepsBack * stepMonths, isMatEom, isDate1904, out s);

        if (!TryStepDate(k, out double cur)) return false;
        int guard = 0;
        while (cur > settlement)
        {
            if (++guard > 40_000) return false;
            k++;
            if (!TryStepDate(k, out cur)) return false;
        }

        while (k > 1)
        {
            if (!TryStepDate(k - 1, out double prev)) return false;
            if (prev <= settlement)
            {
                k--;
                cur = prev;
            }
            else
            {
                break;
            }
        }

        if (!TryStepDate(k, out pcd) || !TryStepDate(k - 1, out ncd)) return false;
        coupNum = k;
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
        TryGetCouponSchedule(settlement, maturity, freq, isDate1904, out pcd, out ncd, out coupNum);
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

    internal static double DaysBetweenBasis(double startSerial, double endSerial, int basis, bool isDate1904)
    {
        if (basis is 0 or 4 && (startSerial < 0.0 || endSerial < 0.0))
        {
            if (!TryDecomposeQuasiDate(startSerial, isDate1904, out int y1, out int m1, out int d1) ||
                !TryDecomposeQuasiDate(endSerial, isDate1904, out int y2, out int m2, out int d2))
            {
                return double.NaN;
            }
            if (basis == 0)
            {
                bool sFeb = m1 == 2 && IsEndOfMonth(y1, m1, d1, isDate1904);
                bool eFeb = m2 == 2 && IsEndOfMonth(y2, m2, d2, isDate1904);
                if (sFeb) d1 = 30;
                if (sFeb && eFeb) d2 = 30;
                if (d1 == 31) d1 = 30;
                if (d2 == 31 && d1 == 30) d2 = 30;
            }
            else
            {
                if (d1 == 31) d1 = 30;
                if (d2 == 31) d2 = 30;
            }
            return ((y2 - y1) * 360) + ((m2 - m1) * 30) + (d2 - d1);
        }

        return basis switch
        {
            0 => FormulaDateTimeFunctions.CalcDays360Us(startSerial, endSerial, isDate1904),
            4 => FormulaDateTimeFunctions.CalcDays360Eu(startSerial, endSerial, isDate1904),
            _ => endSerial - startSerial
        };
    }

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
        if (!SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(firstCoupon, isDate1904, out int fy, out int fm, out int fd))
            return double.NaN;
        bool isFcEom = IsEndOfMonth(fy, fm, fd, isDate1904);

        // Count regular coupons after firstCoupon plus firstCoupon itself.
        int regularAfter = 0;
        if (maturity > firstCoupon)
        {
            if (!TryGetCouponSchedule(firstCoupon, maturity, freq, isDate1904, out _, out _, out regularAfter))
                return double.NaN;
        }
        int totalCoupons = 1 + regularAfter;
        double coupon = 100.0 * rate / freq;
        double r = 1.0 + yld / freq;

        if (!TryAddQuasiMonths(fy, fm, Math.Max(1, fd), -stepMonths, isFcEom, isDate1904, out double prevQuasi))
            return double.NaN;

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
            if (step > 40_000 ||
                !TryAddQuasiMonths(fy, fm, Math.Max(1, fd), -step * stepMonths, isFcEom, isDate1904, out double qLeft) ||
                qLeft >= qRight)
            {
                return double.NaN;
            }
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

    internal static bool TrySolveYield(
        Func<double, double> priceAtYield,
        double targetPrice,
        double initialGuess,
        int freq,
        out double yld)
    {
        double minYield = -freq + 1e-6;
        double y = Math.Max(initialGuess, minYield + 1e-4);
        double fTol = Math.Max(1e-9, 1e-9 * Math.Abs(targetPrice));
        double acceptTol = Math.Max(1e-5, 1e-5 * Math.Abs(targetPrice));

        for (int iter = 0; iter < 120; iter++)
        {
            double f = priceAtYield(y) - targetPrice;
            if (!double.IsFinite(f)) break;
            if (Math.Abs(f) <= fTol) { yld = y; return true; }

            double h = Math.Max(1e-7, Math.Abs(y) * 1e-6);
            double fPlus = priceAtYield(y + h) - targetPrice;
            double df = (fPlus - f) / h;
            if (!double.IsFinite(df) || Math.Abs(df) < 1e-14) break;

            double next = y - (f / df);
            if (next <= minYield) next = 0.5 * (y + minYield);
            if (Math.Abs(next - y) < 1e-10)
            {
                double fNext = priceAtYield(next) - targetPrice;
                if (double.IsFinite(fNext) && Math.Abs(fNext) <= acceptTol)
                {
                    yld = next;
                    return true;
                }
                break;
            }
            y = next;
        }

        // Safeguarded bracketed bisection across (-freq, 200.0].
        ReadOnlySpan<double> grid =
        [
            -freq + 1e-5, -freq + 1e-3, -freq + 0.02, -freq * 0.9, -freq * 0.75, -freq * 0.5,
            -0.5, -0.1, 0.0, 0.05, 0.2, 0.5, 1.0, 2.0, 5.0, 10.0, 50.0, 200.0
        ];

        double lo = double.NaN, hi = double.NaN, fLo = double.NaN;
        double prevX = double.NaN, prevF = double.NaN;
        for (int i = 0; i < grid.Length; i++)
        {
            double gx = grid[i];
            if (gx <= minYield) continue;
            double fg = priceAtYield(gx) - targetPrice;
            if (!double.IsFinite(fg)) continue;
            if (Math.Abs(fg) <= fTol) { yld = gx; return true; }
            if (!double.IsNaN(prevF) && ((prevF < 0.0 && fg > 0.0) || (prevF > 0.0 && fg < 0.0)))
            {
                lo = prevX;
                hi = gx;
                fLo = prevF;
                break;
            }
            prevX = gx;
            prevF = fg;
        }

        if (double.IsNaN(lo))
        {
            yld = 0.0;
            return false;
        }

        for (int iter = 0; iter < 120; iter++)
        {
            double mid = 0.5 * (lo + hi);
            double fMid = priceAtYield(mid) - targetPrice;
            if (!double.IsFinite(fMid)) { yld = 0.0; return false; }
            if (Math.Abs(fMid) <= fTol || (hi - lo) <= 1e-11 * Math.Max(1.0, Math.Abs(mid)))
            {
                if (Math.Abs(fMid) <= acceptTol) { yld = mid; return true; }
                yld = 0.0;
                return false;
            }
            if ((fLo > 0.0 && fMid > 0.0) || (fLo < 0.0 && fMid < 0.0)) { lo = mid; fLo = fMid; }
            else { hi = mid; }
        }

        double best = 0.5 * (lo + hi);
        double finalErr = priceAtYield(best) - targetPrice;
        if (double.IsFinite(finalErr) && Math.Abs(finalErr) <= acceptTol)
        {
            yld = best;
            return true;
        }
        yld = 0.0;
        return false;
    }

    internal static bool IsEndOfMonth(int year, int month, int day, bool isDate1904)
    {
        if (month is < 1 or > 12) return false;
        int maxDay = (!isDate1904 && year == 1900 && month == 2)
            ? 29
            : DateTime.DaysInMonth(Math.Clamp(year, 1, 9999), month);
        return day == maxDay;
    }
}
