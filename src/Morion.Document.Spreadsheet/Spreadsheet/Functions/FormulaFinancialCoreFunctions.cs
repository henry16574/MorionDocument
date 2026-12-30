using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

internal static partial class FormulaFinancialCoreFunctions
{
    internal static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["PV"] = FnPv;
        map["FV"] = FnFv;
        map["FVSCHEDULE"] = FnFvSchedule;
        map["PMT"] = FnPmt;
        map["PPMT"] = static (c, s, a) => FnPpmtOrIpmt(c, s, a, isInterest: false);
        map["IPMT"] = static (c, s, a) => FnPpmtOrIpmt(c, s, a, isInterest: true);
        map["NPER"] = FnNper;
        map["RATE"] = FnRate;
        map["NPV"] = FnNpv;
        map["XNPV"] = FnXnpv;
        map["IRR"] = FnIrr;
        map["XIRR"] = FnXirr;
        map["MIRR"] = FnMirr;
        map["CUMIPMT"] = static (c, s, a) => FnCumCore(c, s, a, isInterest: true);
        map["CUMPRINC"] = static (c, s, a) => FnCumCore(c, s, a, isInterest: false);
        map["ISPMT"] = FnIspmt;
        map["EFFECT"] = FnEffect;
        map["NOMINAL"] = FnNominal;
        map["PDURATION"] = FnPduration;
        map["RRI"] = FnRri;
        map["DOLLARDE"] = static (c, s, a) => FnDollarFrac(c, s, a, toDecimal: true);
        map["DOLLARFR"] = static (c, s, a) => FnDollarFrac(c, s, a, toDecimal: false);
        map["SLN"] = FnSln;
        map["SYD"] = FnSyd;
        map["DB"] = FnDb;
        map["DDB"] = FnDdb;
        map["VDB"] = FnVdb;
        map["AMORDEGRC"] = FnAmorDegrc;
        map["AMORLINC"] = FnAmorLinc;
        map["EUROCONVERT"] = FnEuroConvert;
    }

    private static bool TryEvalNum(EvalContext ctx, string sheet, FormulaExpression expr, out double val, out FormulaValue err)
    {
        FormulaValue v = ctx.Eval(expr, sheet).AsScalar();
        if (v.IsError) { val = 0.0; err = v; return false; }
        if (!v.TryAsNumber(out val)) { err = FormulaValue.FromError(FormulaValue.ValueError); return false; }
        err = FormulaValue.Empty;
        return true;
    }

    private static bool TryEvalOptNum(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, int idx, double defaultVal, out double val, out FormulaValue err)
    {
        if (idx >= args.Count || args[idx] is FormulaOmittedArgumentExpression)
        {
            val = defaultVal;
            err = FormulaValue.Empty;
            return true;
        }
        return TryEvalNum(ctx, sheet, args[idx], out val, out err);
    }

    private static double CalcPv(double rate, double nper, double pmt, double fv, int type)
    {
        if (rate == 0.0) return -(fv + pmt * nper);
        double f = Math.Pow(1.0 + rate, nper);
        return -(fv + pmt * (1.0 + rate * type) * (f - 1.0) / rate) / f;
    }

    private static double CalcFv(double rate, double nper, double pmt, double pv, int type)
    {
        if (rate == 0.0) return -(pv + pmt * nper);
        double f = Math.Pow(1.0 + rate, nper);
        return -(pv * f + pmt * (1.0 + rate * type) * (f - 1.0) / rate);
    }

    private static double CalcPmt(double rate, double nper, double pv, double fv, int type)
    {
        if (rate == 0.0) return -(pv + fv) / nper;
        double f = Math.Pow(1.0 + rate, nper);
        return -(fv + pv * f) * rate / ((1.0 + rate * type) * (f - 1.0));
    }

    private static double CalcIpmt(double rate, double per, double nper, double pv, double fv, int type)
    {
        if (type != 0 && per == 1.0) return 0.0;
        double pmt = CalcPmt(rate, nper, pv, fv, type);
        if (type == 0)
        {
            return CalcFv(rate, per - 1.0, pmt, pv, 0) * rate;
        }
        return (CalcFv(rate, per - 2.0, pmt, pv, 1) - pmt) * rate;
    }

    private static FormulaValue FnPv(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double rate, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double nper, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double pmt, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 3, 0.0, out double fv, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 4, 0.0, out double typeD, out err)) return err;
        int type = typeD != 0.0 ? 1 : 0;
        if (rate <= -1.0 && nper != Math.Truncate(nper)) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(CalcPv(rate, nper, pmt, fv, type));
    }

    private static FormulaValue FnFv(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double rate, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double nper, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double pmt, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 3, 0.0, out double pv, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 4, 0.0, out double typeD, out err)) return err;
        int type = typeD != 0.0 ? 1 : 0;
        return FormulaValue.FromNumber(CalcFv(rate, nper, pmt, pv, type));
    }

    private static FormulaValue FnFvSchedule(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double principal, out FormulaValue err)) return err;
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? mat, out FormulaValue? mErr))
            return mErr ?? FormulaValue.FromError(FormulaValue.ValueError);

        double acc = principal;
        for (int r = 0; r < mat!.GetLength(0); r++)
        {
            for (int c = 0; c < mat.GetLength(1); c++)
            {
                FormulaValue cell = mat[r, c];
                if (cell.IsError) return cell;
                if (cell.Kind == FormulaValueKind.Empty) continue;
                if (cell.Kind != FormulaValueKind.Number) return FormulaValue.FromError(FormulaValue.ValueError);
                acc *= 1.0 + cell.NumberValue;
            }
        }
        return FormulaValue.FromNumber(acc);
    }

    private static FormulaValue FnPmt(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double rate, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double nper, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double pv, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 3, 0.0, out double fv, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 4, 0.0, out double typeD, out err)) return err;
        if (nper == 0.0) return FormulaValue.FromError(rate == 0.0 ? FormulaValue.DivZeroError : FormulaValue.NumError);
        int type = typeD != 0.0 ? 1 : 0;
        return FormulaValue.FromNumber(CalcPmt(rate, nper, pv, fv, type));
    }

    private static FormulaValue FnPpmtOrIpmt(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool isInterest)
    {
        if (args.Count is < 4 or > 6) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double rate, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double per, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double nper, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[3], out double pv, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 4, 0.0, out double fv, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 5, 0.0, out double typeD, out err)) return err;

        if (nper <= 0.0 || per < 1.0 || per > nper) return FormulaValue.FromError(FormulaValue.NumError);
        int type = typeD != 0.0 ? 1 : 0;
        double ipmt = CalcIpmt(rate, per, nper, pv, fv, type);
        if (isInterest) return FormulaValue.FromNumber(ipmt);
        double pmt = CalcPmt(rate, nper, pv, fv, type);
        return FormulaValue.FromNumber(pmt - ipmt);
    }

    private static FormulaValue FnNper(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double rate, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double pmt, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double pv, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 3, 0.0, out double fv, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 4, 0.0, out double typeD, out err)) return err;

        if (rate == 0.0)
        {
            return pmt == 0.0
                ? FormulaValue.FromError(FormulaValue.DivZeroError)
                : FormulaValue.FromNumber(-(pv + fv) / pmt);
        }
        if (rate <= -1.0) return FormulaValue.FromError(FormulaValue.NumError);

        int type = typeD != 0.0 ? 1 : 0;
        double z = pmt * (1.0 + rate * type) / rate;
        double ratio = (z - fv) / (pv + z);
        if (ratio <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(Math.Log(ratio) / Math.Log(1.0 + rate));
    }

    private static readonly double[] RateBracketGrid =
    [
        -0.999, -0.99, -0.9, -0.75, -0.5, -0.25, -0.1, -0.05, -0.02, -0.01, -0.005, -0.001, -0.0001,
        0.0, 0.0001, 0.0005, 0.001, 0.002, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1.0, 2.0, 5.0, 10.0, 50.0, 100.0
    ];

    private static bool TrySolveFinancialRoot(
        Func<double, (double F, double Df)> eval,
        double guess,
        double tol,
        double scale,
        out double root)
    {
        root = 0.0;
        double effScale = scale > 0.0 && double.IsFinite(scale) ? scale : 1.0;
        double fTol = tol * effScale;
        double acceptTol = 1e-5 * effScale;
        double dfMin = 1e-15 * effScale;
        double r = guess <= -1.0 ? -0.999999 : guess;

        for (int iter = 0; iter < 120; iter++)
        {
            if (r <= -1.0) r = -0.999999;
            (double f, double df) = eval(r);
            if (!double.IsFinite(f)) break;
            if (Math.Abs(f) <= fTol) { root = r; return true; }
            if (!double.IsFinite(df) || Math.Abs(df) < dfMin) break;

            double step = f / df;
            double next = r - step;
            if (next <= -1.0) next = (r - 1.0) * 0.5;
            if (Math.Abs(next - r) < tol)
            {
                (double fNext, _) = eval(next);
                if (double.IsFinite(fNext) && Math.Abs(fNext) <= acceptTol)
                {
                    root = next;
                    return true;
                }
            }
            r = next;
        }

        // Safeguarded bracketed Newton-Bisection fallback around closest sign change to guess.
        bool foundBracket = false;
        double bestLo = 0.0, bestHi = 0.0, bestFLo = 0.0, bestDist = double.PositiveInfinity;
        double prevX = double.NaN, prevF = double.NaN;

        for (int i = 0; i < RateBracketGrid.Length; i++)
        {
            double x = RateBracketGrid[i];
            (double fx, _) = eval(x);
            if (!double.IsFinite(fx))
            {
                prevX = double.NaN;
                prevF = double.NaN;
                continue;
            }

            if (Math.Abs(fx) <= fTol) { root = x; return true; }

            if (!double.IsNaN(prevF) && ((prevF < 0.0 && fx > 0.0) || (prevF > 0.0 && fx < 0.0)))
            {
                double mid = 0.5 * (prevX + x);
                double dist = Math.Abs(mid - guess);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestLo = prevX;
                    bestHi = x;
                    bestFLo = prevF;
                    foundBracket = true;
                }
            }

            prevX = x;
            prevF = fx;
        }

        if (!foundBracket) return false;

        double lo = bestLo, hi = bestHi, fLo = bestFLo;
        double cur = 0.5 * (lo + hi);
        for (int iter = 0; iter < 120; iter++)
        {
            (double f, double df) = eval(cur);
            if (!double.IsFinite(f))
            {
                cur = 0.5 * (lo + hi);
                continue;
            }

            if (Math.Abs(f) <= fTol || Math.Abs(hi - lo) < tol)
            {
                root = cur;
                return true;
            }

            if ((fLo < 0.0 && f < 0.0) || (fLo > 0.0 && f > 0.0))
            {
                lo = cur;
                fLo = f;
            }
            else
            {
                hi = cur;
            }

            if (double.IsFinite(df) && Math.Abs(df) > dfMin)
            {
                double newton = cur - (f / df);
                if (newton > lo && newton < hi)
                {
                    cur = newton;
                    continue;
                }
            }

            cur = 0.5 * (lo + hi);
        }

        root = cur;
        (double finalF, _) = eval(root);
        return double.IsFinite(finalF) && Math.Abs(finalF) <= acceptTol;
    }

    private static FormulaValue FnRate(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 6) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double nper, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double pmt, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double pv, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 3, 0.0, out double fv, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 4, 0.0, out double typeD, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 5, 0.1, out double guess, out err)) return err;
        if (nper <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);

        int type = typeD != 0.0 ? 1 : 0;
        double rateScale = Math.Max(Math.Abs(pv), Math.Max(Math.Abs(fv), Math.Abs(pmt) * nper));
        return TrySolveFinancialRoot(r =>
        {
            if (Math.Abs(r) < 1e-12)
            {
                double f0 = pv + pmt * nper + fv;
                double df0 = pv * nper + pmt * nper * (nper - 1.0 + 2.0 * type) / 2.0;
                return (f0, df0);
            }

            double p = Math.Pow(1.0 + r, nper);
            double dp = nper * Math.Pow(1.0 + r, nper - 1.0);
            double ann = (p - 1.0) / r;
            double dAnn = (dp * r - (p - 1.0)) / (r * r);
            double f = pv * p + pmt * (1.0 + r * type) * ann + fv;
            double df = pv * dp + pmt * (type * ann + (1.0 + r * type) * dAnn);
            return (f, df);
        }, guess, 1e-10, rateScale, out double solved)
            ? FormulaValue.FromNumber(solved)
            : FormulaValue.FromError(FormulaValue.NumError);
    }

    private static FormulaValue FnNpv(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count < 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double rate, out FormulaValue err)) return err;
        if (rate == -1.0) return FormulaValue.FromError(FormulaValue.DivZeroError);

        List<double> flows = ctx.RentDoubleList();
        try
        {
            if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, args, flows, startIndex: 1) is { } collectErr) return collectErr;

            double npv = 0.0;
            double denom = 1.0 + rate;
            double factor = denom;
            for (int i = 0; i < flows.Count; i++)
            {
                npv += flows[i] / factor;
                factor *= denom;
            }
            return FormulaValue.FromNumber(npv);
        }
        finally
        {
            ctx.ReturnDoubleList(flows);
        }
    }

    private static FormulaValue FnXnpv(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double rate, out FormulaValue err)) return err;
        if (rate <= -1.0) return FormulaValue.FromError(FormulaValue.NumError);

        if (!TryCollectCashFlowsAndDates(ctx, sheet, args[1], args[2], out List<double> values, out List<double> dates, out FormulaValue cErr))
            return cErr;

        double d0 = dates[0];
        double total = 0.0;
        for (int i = 0; i < values.Count; i++)
        {
            if (dates[i] < d0) return FormulaValue.FromError(FormulaValue.NumError);
            total += values[i] / Math.Pow(1.0 + rate, (dates[i] - d0) / 365.0);
        }
        return FormulaValue.FromNumber(total);
    }

    private static FormulaValue FnIrr(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalOptNum(ctx, sheet, args, 1, 0.1, out double guess, out FormulaValue err)) return err;

        var flows = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[0]], flows) is { } cErr) return cErr;
        if (!HasPositiveAndNegative(flows)) return FormulaValue.FromError(FormulaValue.NumError);

        double irrScale = 0.0;
        for (int i = 0; i < flows.Count; i++) irrScale = Math.Max(irrScale, Math.Abs(flows[i]));

        return TrySolveFinancialRoot(r =>
        {
            double f = 0.0, df = 0.0;
            for (int i = 0; i < flows.Count; i++)
            {
                double denom = Math.Pow(1.0 + r, i);
                f += flows[i] / denom;
                if (i > 0) df -= i * flows[i] / (denom * (1.0 + r));
            }
            return (f, df);
        }, guess, 1e-10, irrScale, out double solved)
            ? FormulaValue.FromNumber(solved)
            : FormulaValue.FromError(FormulaValue.NumError);
    }

    private static FormulaValue FnXirr(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalOptNum(ctx, sheet, args, 2, 0.1, out double guess, out FormulaValue err)) return err;
        if (!TryCollectCashFlowsAndDates(ctx, sheet, args[0], args[1], out List<double> values, out List<double> dates, out FormulaValue cErr))
            return cErr;
        if (!HasPositiveAndNegative(values)) return FormulaValue.FromError(FormulaValue.NumError);

        double d0 = dates[0];
        double xirrScale = Math.Abs(values[0]);
        for (int i = 1; i < dates.Count; i++)
        {
            if (dates[i] < d0) d0 = dates[i];
            xirrScale = Math.Max(xirrScale, Math.Abs(values[i]));
        }

        return TrySolveFinancialRoot(r =>
        {
            double f = 0.0, df = 0.0;
            for (int i = 0; i < values.Count; i++)
            {
                double t = (dates[i] - d0) / 365.0;
                double p = Math.Pow(1.0 + r, t);
                f += values[i] / p;
                if (t != 0.0) df -= t * values[i] / (p * (1.0 + r));
            }
            return (f, df);
        }, guess, 1e-9, xirrScale, out double solved)
            ? FormulaValue.FromNumber(solved)
            : FormulaValue.FromError(FormulaValue.NumError);
    }

    private static FormulaValue FnMirr(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[1], out double financeRate, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double reinvestRate, out err)) return err;
        if (financeRate == -1.0 || reinvestRate == -1.0) return FormulaValue.FromError(FormulaValue.DivZeroError);

        var flows = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[0]], flows) is { } cErr) return cErr;
        if (flows.Count < 2 || !HasPositiveAndNegative(flows)) return FormulaValue.FromError(FormulaValue.DivZeroError);

        int n = flows.Count;
        double fvPos = 0.0, pvNeg = 0.0;
        for (int i = 0; i < n; i++)
        {
            if (flows[i] > 0.0) fvPos += flows[i] * Math.Pow(1.0 + reinvestRate, n - 1 - i);
            else if (flows[i] < 0.0) pvNeg += flows[i] / Math.Pow(1.0 + financeRate, i);
        }
        if (pvNeg == 0.0 || fvPos == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);
        return FormulaValue.FromNumber(Math.Pow(-fvPos / pvNeg, 1.0 / (n - 1)) - 1.0);
    }

    private static FormulaValue FnCumCore(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool isInterest)
    {
        if (args.Count != 6) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double rate, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double nperD, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double pv, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[3], out double startD, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[4], out double endD, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[5], out double typeD, out err)) return err;

        int nper = (int)Math.Truncate(nperD);
        int start = (int)Math.Truncate(startD);
        int end = (int)Math.Truncate(endD);
        int type = (int)Math.Truncate(typeD);
        if (rate <= 0.0 || nper <= 0 || pv <= 0.0 || start < 1 || end < 1 || start > end || end > nper || type is not (0 or 1))
            return FormulaValue.FromError(FormulaValue.NumError);

        double pmt = CalcPmt(rate, nper, pv, 0.0, type);
        double total = 0.0;
        for (int p = start; p <= end; p++)
        {
            double ipmt = CalcIpmt(rate, p, nper, pv, 0.0, type);
            total += isInterest ? ipmt : (pmt - ipmt);
        }
        return FormulaValue.FromNumber(total);
    }

    private static FormulaValue FnIspmt(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double rate, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double per, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double nper, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[3], out double pv, out err)) return err;
        if (nper == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);
        return FormulaValue.FromNumber(-pv * rate * (1.0 - per / nper));
    }

    private static FormulaValue FnEffect(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double nominal, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double nperyD, out err)) return err;
        int n = (int)Math.Truncate(nperyD);
        if (nominal <= 0.0 || n < 1) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(Math.Pow(1.0 + nominal / n, n) - 1.0);
    }

    private static FormulaValue FnNominal(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double eff, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double nperyD, out err)) return err;
        int n = (int)Math.Truncate(nperyD);
        if (eff <= 0.0 || n < 1) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(n * (Math.Pow(1.0 + eff, 1.0 / n) - 1.0));
    }

    private static FormulaValue FnPduration(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double rate, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double pv, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double fv, out err)) return err;
        if (rate <= 0.0 || pv <= 0.0 || fv <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber((Math.Log(fv) - Math.Log(pv)) / Math.Log(1.0 + rate));
    }

    private static FormulaValue FnRri(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double nper, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double pv, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double fv, out err)) return err;
        if (nper <= 0.0 || pv == 0.0 || (pv > 0.0 && fv < 0.0) || (pv < 0.0 && fv > 0.0))
            return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(fv == 0.0 ? -1.0 : Math.Pow(fv / pv, 1.0 / nper) - 1.0);
    }

    private static FormulaValue FnDollarFrac(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool toDecimal)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double value, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double fracD, out err)) return err;
        int f = (int)Math.Truncate(fracD);
        if (f < 0) return FormulaValue.FromError(FormulaValue.NumError);
        if (f == 0) return FormulaValue.FromError(FormulaValue.DivZeroError);

        int sign = value < 0.0 ? -1 : 1;
        double absVal = Math.Abs(value);
        double intPart = Math.Truncate(absVal);
        double fracPart = absVal - intPart;
        double digits = f <= 1 ? 0.0 : Math.Ceiling(Math.Log10(f));
        double scale = Math.Pow(10.0, digits);
        double res = toDecimal ? intPart + fracPart * scale / f : intPart + fracPart * f / scale;
        return FormulaValue.FromNumber(sign * res);
    }

    private static bool TryCollectCashFlowsAndDates(
        EvalContext ctx,
        string sheet,
        FormulaExpression valuesExpr,
        FormulaExpression datesExpr,
        out List<double> values,
        out List<double> dates,
        out FormulaValue error)
    {
        values = new List<double>();
        dates = new List<double>();
        error = FormulaValue.Empty;

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, valuesExpr, sheet, out FormulaValue[,]? vMat, out FormulaValue? vErr))
        {
            error = vErr ?? FormulaValue.FromError(FormulaValue.ValueError);
            return false;
        }
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, datesExpr, sheet, out FormulaValue[,]? dMat, out FormulaValue? dErr))
        {
            error = dErr ?? FormulaValue.FromError(FormulaValue.ValueError);
            return false;
        }

        if (vMat!.Length != dMat!.Length || vMat.Length == 0)
        {
            error = FormulaValue.FromError(FormulaValue.NumError);
            return false;
        }

        foreach (FormulaValue v in FlattenMatrix(vMat))
        {
            if (v.IsError) { error = v; return false; }
            if (v.Kind != FormulaValueKind.Number) { error = FormulaValue.FromError(FormulaValue.ValueError); return false; }
            values.Add(v.NumberValue);
        }

        foreach (FormulaValue d in FlattenMatrix(dMat))
        {
            if (d.IsError) { error = d; return false; }
            if (!FormulaDateTimeFunctions.TryCoerceDateSerial(d, ctx.IsDate1904, out double serial))
            {
                error = FormulaValue.FromError(FormulaValue.ValueError);
                return false;
            }
            dates.Add(Math.Floor(serial));
        }

        return true;
    }

    private static List<FormulaValue> FlattenMatrix(FormulaValue[,] mat)
    {
        int rows = mat.GetLength(0);
        int cols = mat.GetLength(1);
        var list = new List<FormulaValue>(rows * cols);
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                list.Add(mat[r, c]);
        return list;
    }

    private static bool HasPositiveAndNegative(List<double> flows)
    {
        bool pos = false, neg = false;
        for (int i = 0; i < flows.Count; i++)
        {
            if (flows[i] > 0.0) pos = true;
            else if (flows[i] < 0.0) neg = true;
        }
        return pos && neg;
    }
}
