using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

internal static partial class FormulaFinancialCoreFunctions
{
    private static readonly Dictionary<string, (double Rate, int Decimals)> EuroRates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EUR"] = (1.0, 2),
        ["ATS"] = (13.7603, 2),
        ["BEF"] = (40.3399, 0),
        ["CYP"] = (0.585274, 2),
        ["DEM"] = (1.95583, 2),
        ["EEK"] = (15.6466, 2),
        ["ESP"] = (166.386, 0),
        ["FIM"] = (5.94573, 2),
        ["FRF"] = (6.55957, 2),
        ["GRD"] = (340.750, 0),
        ["HRK"] = (7.53450, 2),
        ["IEP"] = (0.787564, 2),
        ["ITL"] = (1936.27, 0),
        ["LTL"] = (3.45280, 2),
        ["LUF"] = (40.3399, 0),
        ["LVL"] = (0.702804, 2),
        ["MTL"] = (0.429300, 2),
        ["NLG"] = (2.20371, 2),
        ["PTE"] = (200.482, 0),
        ["SIT"] = (239.640, 2),
        ["SKK"] = (30.1260, 2)
    };

    private static FormulaValue FnSln(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double cost, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double salvage, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double life, out err)) return err;
        if (life == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);
        return FormulaValue.FromNumber((cost - salvage) / life);
    }

    private static FormulaValue FnSyd(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double cost, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double salvage, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double life, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[3], out double per, out err)) return err;
        if (life <= 0.0 || per <= 0.0 || per > life) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber((cost - salvage) * (life - per + 1.0) * 2.0 / (life * (life + 1.0)));
    }

    private static FormulaValue FnDb(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 4 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double cost, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double salvage, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double lifeD, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[3], out double perD, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 4, 12.0, out double monthD, out err)) return err;

        int life = (int)Math.Truncate(lifeD);
        int per = (int)Math.Truncate(perD);
        int month = (int)Math.Truncate(monthD);
        if (cost < 0.0 || salvage < 0.0 || life <= 0 || per <= 0 || month is < 1 or > 12)
            return FormulaValue.FromError(FormulaValue.NumError);
        int maxPer = month < 12 ? life + 1 : life;
        if (per > maxPer) return FormulaValue.FromError(FormulaValue.NumError);
        if (cost == 0.0) return FormulaValue.FromNumber(0.0);

        double rate = Math.Round(1.0 - Math.Pow(salvage / cost, 1.0 / life), 3, MidpointRounding.AwayFromZero);
        double totalDep = 0.0;
        double dep = 0.0;
        for (int p = 1; p <= per; p++)
        {
            if (p == 1) dep = cost * rate * month / 12.0;
            else if (p == life + 1) dep = (cost - totalDep) * rate * (12.0 - month) / 12.0;
            else dep = (cost - totalDep) * rate;
            totalDep += dep;
        }
        return FormulaValue.FromNumber(dep);
    }

    private static FormulaValue FnDdb(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 4 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double cost, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double salvage, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double life, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[3], out double period, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 4, 2.0, out double factor, out err)) return err;

        if (cost < 0.0 || salvage < 0.0 || life <= 0.0 || period <= 0.0 || period > life || factor <= 0.0)
            return FormulaValue.FromError(FormulaValue.NumError);
        if (cost <= salvage) return FormulaValue.FromNumber(0.0);

        double dep = CalcVdb(cost, salvage, life, Math.Max(0.0, period - 1.0), period, factor, noSwitch: true);
        return FormulaValue.FromNumber(dep);
    }

    private static FormulaValue FnVdb(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 5 or > 7) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double cost, out FormulaValue err)) return err;
        if (!TryEvalNum(ctx, sheet, args[1], out double salvage, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[2], out double life, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[3], out double startPer, out err)) return err;
        if (!TryEvalNum(ctx, sheet, args[4], out double endPer, out err)) return err;
        if (!TryEvalOptNum(ctx, sheet, args, 5, 2.0, out double factor, out err)) return err;

        bool noSwitch = false;
        if (args.Count == 7 && args[6] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue nv = ctx.Eval(args[6], sheet).AsScalar();
            if (nv.IsError) return nv;
            if (!nv.TryAsBoolean(out noSwitch)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        if (cost < 0.0 || salvage < 0.0 || life <= 0.0 || startPer < 0.0 || endPer < startPer || endPer > life || factor <= 0.0)
            return FormulaValue.FromError(FormulaValue.NumError);

        return FormulaValue.FromNumber(CalcVdb(cost, salvage, life, startPer, endPer, factor, noSwitch));
    }

    private static double CalcVdb(double cost, double salvage, double life, double startPer, double endPer, double factor, bool noSwitch)
    {
        if (cost <= salvage || startPer >= endPer) return 0.0;
        double maxPeriodD = Math.Ceiling(Math.Min(life, endPer));
        if (!double.IsFinite(maxPeriodD) || maxPeriodD <= 0.0) return 0.0;
        long totalPeriods = maxPeriodD >= long.MaxValue ? long.MaxValue : (long)maxPeriodD;

        double book = cost;
        double rate = Math.Min(1.0, factor / life);
        double sum = 0.0;
        bool switched = false;
        double slDep = 0.0;

        long firstP = 1;
        if (noSwitch && startPer >= 10000.0 && rate > 0.0 && rate < 1.0)
        {
            long skip = startPer >= long.MaxValue ? long.MaxValue - 1 : (long)Math.Floor(startPer);
            book = Math.Max(salvage, cost * Math.Pow(1.0 - rate, skip));
            firstP = skip + 1;
        }

        for (long p = firstP; p <= totalPeriods; p++)
        {
            double remaining = Math.Max(0.0, book - salvage);
            double dep;
            if (remaining <= 0.0) dep = 0.0;
            else if (switched) dep = Math.Min(slDep, remaining);
            else
            {
                double ddb = Math.Min(book * rate, remaining);
                double remLife = life - (p - 1);
                double sl = remLife > 0.0 ? remaining / remLife : remaining;
                if (!noSwitch && sl >= ddb)
                {
                    switched = true;
                    slDep = sl;
                    dep = Math.Min(slDep, remaining);
                }
                else
                {
                    dep = ddb;
                }
            }

            book -= dep;
            double lo = Math.Max(startPer, p - 1.0);
            double hi = Math.Min(endPer, p);
            if (hi > lo) sum += dep * (hi - lo);
            if (p >= endPer) break;
        }

        return sum;
    }

    private static FormulaValue FnAmorDegrc(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 6 or > 7) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalAmorArgs(ctx, sheet, args, out double cost, out double dPurch, out double dFirst, out double salvage, out int per, out double rate, out int basis, out FormulaValue err))
            return err;

        double usePer = 1.0 / rate;
        if (usePer < 1.0) return FormulaValue.FromError(FormulaValue.NumError);
        double coeff = usePer < 3.0 ? 1.0 : (usePer < 5.0 ? 1.5 : (usePer <= 6.0 ? 2.0 : 2.5));
        double adjRate = rate * coeff;

        double f0 = FormulaDateTimeFunctions.CalcYearFrac(dPurch, dFirst, basis, ctx.IsDate1904);
        double dep = Math.Round(f0 * adjRate * cost, 0, MidpointRounding.AwayFromZero);
        if (dep > cost - salvage) dep = Math.Max(0.0, cost - salvage);
        if (per == 0) return FormulaValue.FromNumber(dep);

        double book = cost - dep;
        double nD = Math.Ceiling(usePer - f0);
        if (per > nD) return FormulaValue.FromNumber(0.0);
        double lastHalfBase = 0.0;

        for (int i = 1; i <= per; i++)
        {
            if (book <= salvage || i > nD) { dep = 0.0; continue; }
            if (i < nD - 1.0) dep = Math.Round(adjRate * book, 0, MidpointRounding.AwayFromZero);
            else if (i == nD - 1.0)
            {
                lastHalfBase = book;
                dep = Math.Round(0.5 * lastHalfBase, 0, MidpointRounding.AwayFromZero);
            }
            else if (nD == 1.0)
            {
                dep = Math.Round(book, 0, MidpointRounding.AwayFromZero);
            }
            else dep = Math.Round(0.5 * lastHalfBase, 0, MidpointRounding.AwayFromZero);

            if (book - dep < salvage) dep = Math.Max(0.0, book - salvage);
            book -= dep;
        }
        return FormulaValue.FromNumber(dep);
    }

    private static FormulaValue FnAmorLinc(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 6 or > 7) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalAmorArgs(ctx, sheet, args, out double cost, out double dPurch, out double dFirst, out double salvage, out int per, out double rate, out int basis, out FormulaValue err))
            return err;

        double f0 = FormulaDateTimeFunctions.CalcYearFrac(dPurch, dFirst, basis, ctx.IsDate1904);
        double dep0 = Math.Min(cost * rate * f0, cost - salvage);
        if (per == 0) return FormulaValue.FromNumber(dep0);

        double annual = cost * rate;
        double remaining = cost - salvage - dep0 - (per - 1) * annual;
        if (remaining <= 0.0) return FormulaValue.FromNumber(0.0);
        return FormulaValue.FromNumber(Math.Min(annual, remaining));
    }

    private static bool TryEvalAmorArgs(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        out double cost,
        out double dPurch,
        out double dFirst,
        out double salvage,
        out int per,
        out double rate,
        out int basis,
        out FormulaValue err)
    {
        cost = dPurch = dFirst = salvage = rate = 0.0;
        per = basis = 0;

        if (!TryEvalNum(ctx, sheet, args[0], out cost, out err)) return false;

        FormulaValue pv = ctx.Eval(args[1], sheet).AsScalar();
        FormulaValue fv = ctx.Eval(args[2], sheet).AsScalar();
        if (pv.IsError) { err = pv; return false; }
        if (fv.IsError) { err = fv; return false; }
        if (!FormulaDateTimeFunctions.TryCoerceDateSerial(pv, ctx.IsDate1904, out dPurch) ||
            !FormulaDateTimeFunctions.TryCoerceDateSerial(fv, ctx.IsDate1904, out dFirst))
        {
            err = FormulaValue.FromError(FormulaValue.ValueError);
            return false;
        }
        dPurch = Math.Floor(dPurch);
        dFirst = Math.Floor(dFirst);

        if (!TryEvalNum(ctx, sheet, args[3], out salvage, out err)) return false;
        if (!TryEvalNum(ctx, sheet, args[4], out double perD, out err)) return false;
        if (!TryEvalNum(ctx, sheet, args[5], out rate, out err)) return false;
        if (!TryEvalOptNum(ctx, sheet, args, 6, 0.0, out double basisD, out err)) return false;

        double perT = Math.Truncate(perD);
        double basisT = Math.Truncate(basisD);
        double maxSerial = FormulaDateTimeFunctions.GetMaxExcelSerial(ctx.IsDate1904);
        if (!double.IsFinite(perT) || perT < 0.0 || perT > int.MaxValue ||
            !double.IsFinite(basisT) || basisT < 0.0 || basisT > 4.0)
        {
            err = FormulaValue.FromError(FormulaValue.NumError);
            return false;
        }
        per = (int)perT;
        basis = (int)basisT;
        if (cost < 0.0 || salvage < 0.0 || salvage >= cost || rate <= 0.0 ||
            dPurch < 0.0 || dPurch > maxSerial || dFirst < dPurch || dFirst > maxSerial || basis == 2)
        {
            err = FormulaValue.FromError(FormulaValue.NumError);
            return false;
        }

        return true;
    }

    private static FormulaValue FnEuroConvert(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNum(ctx, sheet, args[0], out double number, out FormulaValue err)) return err;

        FormulaValue srcVal = ctx.Eval(args[1], sheet).AsScalar();
        FormulaValue tgtVal = ctx.Eval(args[2], sheet).AsScalar();
        if (srcVal.IsError) return srcVal;
        if (tgtVal.IsError) return tgtVal;

        string srcCode = srcVal.AsString().Trim();
        string tgtCode = tgtVal.AsString().Trim();
        if (!EuroRates.TryGetValue(srcCode, out (double Rate, int Decimals) srcInfo) ||
            !EuroRates.TryGetValue(tgtCode, out (double Rate, int Decimals) tgtInfo))
        {
            return FormulaValue.FromError(FormulaValue.ValueError);
        }

        bool fullPrecision = false;
        if (args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue fpv = ctx.Eval(args[3], sheet).AsScalar();
            if (fpv.IsError) return fpv;
            if (!fpv.TryAsBoolean(out fullPrecision)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        int? triPrecision = null;
        if (args.Count == 5 && args[4] is not FormulaOmittedArgumentExpression)
        {
            if (!TryEvalNum(ctx, sheet, args[4], out double tpD, out err)) return err;
            int tp = (int)Math.Truncate(tpD);
            if (tp < 3) return FormulaValue.FromError(FormulaValue.ValueError);
            triPrecision = tp;
        }

        if (StringComparer.OrdinalIgnoreCase.Equals(srcCode, tgtCode))
        {
            return FormulaValue.FromNumber(number);
        }

        double eur = number / srcInfo.Rate;
        if (triPrecision.HasValue &&
            !StringComparer.OrdinalIgnoreCase.Equals(srcCode, "EUR") &&
            !StringComparer.OrdinalIgnoreCase.Equals(tgtCode, "EUR"))
        {
            eur = Math.Round(eur, Math.Min(triPrecision.Value, 15), MidpointRounding.AwayFromZero);
        }

        double converted = eur * tgtInfo.Rate;
        if (!fullPrecision)
        {
            converted = Math.Round(converted, tgtInfo.Decimals, MidpointRounding.AwayFromZero);
        }
        return FormulaValue.FromNumber(converted);
    }
}
