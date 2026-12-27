using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Excel descriptive statistics, conditional aggregates, ranking, order statistics, quantiles, and frequency functions.
/// </summary>
internal static class FormulaStatisticalFunctions
{
    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        // Note: AVERAGE, COUNT, COUNTA, MAX, MIN are registered in Wave 1 core table; COUNTIF is enhanced below.
        map["AVERAGEA"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: true, ComputeMean);
        map["AVERAGEIF"] = FnAverageIf;
        map["AVERAGEIFS"] = FnAverageIfs;
        map["COUNTBLANK"] = FnCountBlank;
        map["COUNTIF"] = FnCountIf;
        map["COUNTIFS"] = FnCountIfs;
        map["MAXA"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: true, ComputeMax);
        map["MAXIFS"] = static (c, s, a) => FnExtremumIfs(c, s, a, isMax: true);
        map["MINA"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: true, ComputeMin);
        map["MINIFS"] = static (c, s, a) => FnExtremumIfs(c, s, a, isMax: false);
        map["MEDIAN"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, ComputeMedian);
        map["MODE"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, ComputeModeSingle);
        map["MODE.SNGL"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, ComputeModeSingle);
        map["MODE.MULT"] = FnModeMult;
        map["GEOMEAN"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, ComputeGeoMean);
        map["HARMEAN"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, ComputeHarMean);
        map["TRIMMEAN"] = FnTrimMean;
        map["AVEDEV"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, ComputeAveDev);
        map["DEVSQ"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, ComputeDevSq);
        map["PERCENTOF"] = FnPercentOf;
        map["STDEV"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, static n => ComputeStdDev(n, sample: true));
        map["STDEV.S"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, static n => ComputeStdDev(n, sample: true));
        map["STDEV.P"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, static n => ComputeStdDev(n, sample: false));
        map["STDEVP"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, static n => ComputeStdDev(n, sample: false));
        map["STDEVA"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: true, static n => ComputeStdDev(n, sample: true));
        map["STDEVPA"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: true, static n => ComputeStdDev(n, sample: false));
        map["VAR"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, static n => ComputeVariance(n, sample: true));
        map["VAR.S"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, static n => ComputeVariance(n, sample: true));
        map["VAR.P"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, static n => ComputeVariance(n, sample: false));
        map["VARP"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, static n => ComputeVariance(n, sample: false));
        map["VARA"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: true, static n => ComputeVariance(n, sample: true));
        map["VARPA"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: true, static n => ComputeVariance(n, sample: false));
        map["SKEW"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, static n => ComputeSkew(n, sample: true));
        map["SKEW.P"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, static n => ComputeSkew(n, sample: false));
        map["KURT"] = static (c, s, a) => EvalNumAgg(c, s, a, includeTextAndBool: false, ComputeKurt);
        map["STANDARDIZE"] = FnStandardize;
        map["LARGE"] = static (c, s, a) => FnKth(c, s, a, largest: true);
        map["SMALL"] = static (c, s, a) => FnKth(c, s, a, largest: false);
        map["RANK"] = static (c, s, a) => FnRank(c, s, a, averageTies: false);
        map["RANK.EQ"] = static (c, s, a) => FnRank(c, s, a, averageTies: false);
        map["RANK.AVG"] = static (c, s, a) => FnRank(c, s, a, averageTies: true);
        map["PERCENTILE"] = static (c, s, a) => FnPercentile(c, s, a, inclusive: true);
        map["PERCENTILE.INC"] = static (c, s, a) => FnPercentile(c, s, a, inclusive: true);
        map["PERCENTILE.EXC"] = static (c, s, a) => FnPercentile(c, s, a, inclusive: false);
        map["QUARTILE"] = static (c, s, a) => FnQuartile(c, s, a, inclusive: true);
        map["QUARTILE.INC"] = static (c, s, a) => FnQuartile(c, s, a, inclusive: true);
        map["QUARTILE.EXC"] = static (c, s, a) => FnQuartile(c, s, a, inclusive: false);
        map["PERCENTRANK"] = static (c, s, a) => FnPercentRank(c, s, a, inclusive: true);
        map["PERCENTRANK.INC"] = static (c, s, a) => FnPercentRank(c, s, a, inclusive: true);
        map["PERCENTRANK.EXC"] = static (c, s, a) => FnPercentRank(c, s, a, inclusive: false);
        map["FREQUENCY"] = FnFrequency;
        map["PROB"] = FnProb;
    }

    private static FormulaValue EvalNumAgg(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        bool includeTextAndBool,
        Func<List<double>, FormulaValue> reducer)
    {
        if (args.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);
        List<double> nums = ctx.RentDoubleList();
        try
        {
            if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, args, nums, includeTextAndBool) is { } err) return err;
            return reducer(nums);
        }
        finally
        {
            ctx.ReturnDoubleList(nums);
        }
    }

    internal static FormulaValue ComputeMean(List<double> nums)
    {
        if (nums.Count == 0) return FormulaValue.FromError(FormulaValue.DivZeroError);
        double sum = 0.0;
        for (int i = 0; i < nums.Count; i++) sum += nums[i];
        return FormulaValue.FromNumber(sum / nums.Count);
    }

    internal static FormulaValue ComputeMax(List<double> nums)
    {
        if (nums.Count == 0) return FormulaValue.FromNumber(0.0);
        double m = nums[0];
        for (int i = 1; i < nums.Count; i++) if (nums[i] > m) m = nums[i];
        return FormulaValue.FromNumber(m);
    }

    internal static FormulaValue ComputeMin(List<double> nums)
    {
        if (nums.Count == 0) return FormulaValue.FromNumber(0.0);
        double m = nums[0];
        for (int i = 1; i < nums.Count; i++) if (nums[i] < m) m = nums[i];
        return FormulaValue.FromNumber(m);
    }

    internal static FormulaValue ComputeMedian(List<double> nums)
    {
        if (nums.Count == 0) return FormulaValue.FromError(FormulaValue.NumError);
        nums.Sort();
        int mid = nums.Count / 2;
        return FormulaValue.FromNumber(nums.Count % 2 == 1 ? nums[mid] : 0.5 * (nums[mid - 1] + nums[mid]));
    }

    internal static FormulaValue ComputeModeSingle(List<double> nums)
    {
        if (nums.Count < 2) return FormulaValue.FromError(FormulaValue.NotAvailableError);
        var counts = new Dictionary<double, int>();
        var order = new List<double>();
        for (int i = 0; i < nums.Count; i++)
        {
            double v = nums[i];
            if (counts.TryGetValue(v, out int c)) counts[v] = c + 1;
            else { counts[v] = 1; order.Add(v); }
        }
        int bestCount = 1;
        double bestVal = 0.0;
        for (int i = 0; i < order.Count; i++)
        {
            int c = counts[order[i]];
            if (c > bestCount) { bestCount = c; bestVal = order[i]; }
        }
        return bestCount < 2 ? FormulaValue.FromError(FormulaValue.NotAvailableError) : FormulaValue.FromNumber(bestVal);
    }

    private static FormulaValue FnModeMult(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);
        var nums = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, args, nums) is { } err) return err;
        if (nums.Count < 2) return FormulaValue.FromError(FormulaValue.NotAvailableError);

        var counts = new Dictionary<double, int>();
        var order = new List<double>();
        int maxCount = 0;
        for (int i = 0; i < nums.Count; i++)
        {
            double v = nums[i];
            if (counts.TryGetValue(v, out int c)) c++;
            else { c = 1; order.Add(v); }
            counts[v] = c;
            if (c > maxCount) maxCount = c;
        }
        if (maxCount < 2) return FormulaValue.FromError(FormulaValue.NotAvailableError);

        var modes = new List<double>();
        for (int i = 0; i < order.Count; i++)
        {
            if (counts[order[i]] == maxCount) modes.Add(order[i]);
        }

        var mat = new FormulaValue[modes.Count, 1];
        for (int i = 0; i < modes.Count; i++) mat[i, 0] = FormulaValue.FromNumber(modes[i]);
        return modes.Count == 1 ? mat[0, 0] : FormulaValue.WrapArray(mat);
    }

    private static FormulaValue ComputeGeoMean(List<double> nums)
    {
        if (nums.Count == 0) return FormulaValue.FromError(FormulaValue.NumError);
        double logSum = 0.0;
        for (int i = 0; i < nums.Count; i++)
        {
            if (nums[i] <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
            logSum += Math.Log(nums[i]);
        }
        return FormulaValue.FromNumber(Math.Exp(logSum / nums.Count));
    }

    private static FormulaValue ComputeHarMean(List<double> nums)
    {
        if (nums.Count == 0) return FormulaValue.FromError(FormulaValue.NumError);
        double invSum = 0.0;
        for (int i = 0; i < nums.Count; i++)
        {
            if (nums[i] <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
            invSum += 1.0 / nums[i];
        }
        return FormulaValue.FromNumber(nums.Count / invSum);
    }

    private static FormulaValue FnTrimMean(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        var nums = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[0]], nums) is { } err) return err;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double pct, out FormulaValue? pErr)) return pErr!.Value;
        if (nums.Count == 0 || pct < 0.0 || pct >= 1.0) return FormulaValue.FromError(FormulaValue.NumError);

        nums.Sort();
        int trimEach = (int)Math.Floor(nums.Count * pct * 0.5);
        int start = trimEach;
        int end = nums.Count - trimEach;
        if (end <= start) return FormulaValue.FromError(FormulaValue.NumError);
        double sum = 0.0;
        for (int i = start; i < end; i++) sum += nums[i];
        return FormulaValue.FromNumber(sum / (end - start));
    }

    private static FormulaValue ComputeAveDev(List<double> nums)
    {
        if (nums.Count == 0) return FormulaValue.FromError(FormulaValue.NumError);
        double mean = RawMean(nums);
        double sum = 0.0;
        for (int i = 0; i < nums.Count; i++) sum += Math.Abs(nums[i] - mean);
        return FormulaValue.FromNumber(sum / nums.Count);
    }

    private static FormulaValue ComputeDevSq(List<double> nums)
    {
        if (nums.Count == 0) return FormulaValue.FromNumber(0.0);
        return FormulaValue.FromNumber(RawSumSqDev(nums, RawMean(nums)));
    }

    internal static FormulaValue ComputeVariance(List<double> nums, bool sample)
    {
        int denom = sample ? nums.Count - 1 : nums.Count;
        if (denom <= 0) return FormulaValue.FromError(FormulaValue.DivZeroError);
        double mean = RawMean(nums);
        return FormulaValue.FromNumber(RawSumSqDev(nums, mean) / denom);
    }

    internal static FormulaValue ComputeStdDev(List<double> nums, bool sample)
    {
        FormulaValue v = ComputeVariance(nums, sample);
        return v.IsError ? v : FormulaValue.FromNumber(Math.Sqrt(v.NumberValue));
    }

    private static FormulaValue ComputeSkew(List<double> nums, bool sample)
    {
        int n = nums.Count;
        if (sample && n < 3) return FormulaValue.FromError(FormulaValue.DivZeroError);
        if (!sample && n < 1) return FormulaValue.FromError(FormulaValue.DivZeroError);
        double mean = RawMean(nums);
        double ss = RawSumSqDev(nums, mean);
        if (ss == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);

        if (sample)
        {
            double s = Math.Sqrt(ss / (n - 1));
            double m3 = 0.0;
            for (int i = 0; i < n; i++)
            {
                double z = (nums[i] - mean) / s;
                m3 += z * z * z;
            }
            return FormulaValue.FromNumber((double)n / ((n - 1.0) * (n - 2.0)) * m3);
        }

        double sigma = Math.Sqrt(ss / n);
        double sum3 = 0.0;
        for (int i = 0; i < n; i++)
        {
            double z = (nums[i] - mean) / sigma;
            sum3 += z * z * z;
        }
        return FormulaValue.FromNumber(sum3 / n);
    }

    private static FormulaValue ComputeKurt(List<double> nums)
    {
        int n = nums.Count;
        if (n < 4) return FormulaValue.FromError(FormulaValue.DivZeroError);
        double mean = RawMean(nums);
        double ss = RawSumSqDev(nums, mean);
        if (ss == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);

        double s = Math.Sqrt(ss / (n - 1));
        double sum4 = 0.0;
        for (int i = 0; i < n; i++)
        {
            double z = (nums[i] - mean) / s;
            double z2 = z * z;
            sum4 += z2 * z2;
        }
        double a = (double)n * (n + 1.0) / ((n - 1.0) * (n - 2.0) * (n - 3.0));
        double b = 3.0 * (n - 1.0) * (n - 1.0) / ((n - 2.0) * (n - 3.0));
        return FormulaValue.FromNumber(a * sum4 - b);
    }

    private static double RawMean(List<double> nums)
    {
        double s = 0.0;
        for (int i = 0; i < nums.Count; i++) s += nums[i];
        return s / nums.Count;
    }

    private static double RawSumSqDev(List<double> nums, double mean)
    {
        double ss = 0.0;
        for (int i = 0; i < nums.Count; i++)
        {
            double d = nums[i] - mean;
            ss += d * d;
        }
        return ss;
    }

    private static FormulaValue FnPercentOf(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        var sub = new List<double>();
        var all = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[0]], sub) is { } err1) return err1;
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[1]], all) is { } err2) return err2;
        double sumSub = 0.0, sumAll = 0.0;
        for (int i = 0; i < sub.Count; i++) sumSub += sub[i];
        for (int i = 0; i < all.Count; i++) sumAll += all[i];
        return sumAll == 0.0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber(sumSub / sumAll);
    }

    private static FormulaValue FnStandardize(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double mean, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double sd, out err)) return err!.Value;
        return sd <= 0.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber((x - mean) / sd);
    }

    private static FormulaValue FnCountBlank(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        int count = 0;
        for (int r = 0; r < mat!.GetLength(0); r++)
            for (int c = 0; c < mat.GetLength(1); c++)
            {
                FormulaValue v = mat[r, c];
                if (v.Kind == FormulaValueKind.Empty || (v.Kind == FormulaValueKind.Text && v.TextValue.Length == 0)) count++;
            }
        return FormulaValue.FromNumber(count);
    }

    private static FormulaValue FnCountIf(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (ctx.TryResolveDirectSingleArea(args[0], sheet, out WorksheetReadData? directWs, out FormulaArea area, out _))
        {
            FormulaValue fastCrit = ctx.Eval(args[1], sheet);
            if (fastCrit.IsError) return fastCrit;
            var prep = SpreadsheetFormulaEvaluator.PreparedCriteria.Create(fastCrit);
            WorksheetReadData ws = directWs!;
            int fastCount = 0;
            for (int r = area.StartRow; r <= area.EndRow; r++)
                for (int c = area.StartCol; c <= area.EndCol; c++)
                    if (prep.Matches(ctx.EvaluateSheetCell(ws, r, c))) fastCount++;
            return FormulaValue.FromNumber(fastCount);
        }

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue criteria = ctx.Eval(args[1], sheet);
        if (criteria.IsError) return criteria;
        var prepared = SpreadsheetFormulaEvaluator.PreparedCriteria.Create(criteria);

        int count = 0;
        for (int r = 0; r < mat!.GetLength(0); r++)
            for (int c = 0; c < mat.GetLength(1); c++)
                if (prepared.Matches(mat[r, c])) count++;
        return FormulaValue.FromNumber(count);
    }

    private static FormulaValue FnCountIfs(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count < 2 || args.Count % 2 != 0) return FormulaValue.FromError(FormulaValue.ValueError);
        int pairs = args.Count / 2;
        var ranges = new FormulaValue[pairs][,];
        var crits = new SpreadsheetFormulaEvaluator.PreparedCriteria[pairs];
        int rows = 0, cols = 0;
        for (int p = 0; p < pairs; p++)
        {
            if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[p * 2], sheet, out FormulaValue[,]? rArr, out FormulaValue? err))
                return err ?? FormulaValue.FromError(FormulaValue.ValueError);
            if (p == 0) { rows = rArr!.GetLength(0); cols = rArr.GetLength(1); }
            else if (rArr!.GetLength(0) != rows || rArr.GetLength(1) != cols)
                return FormulaValue.FromError(FormulaValue.ValueError);

            FormulaValue cv = ctx.Eval(args[p * 2 + 1], sheet);
            if (cv.IsError) return cv;
            ranges[p] = rArr;
            crits[p] = SpreadsheetFormulaEvaluator.PreparedCriteria.Create(cv);
        }

        int count = 0;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                bool ok = true;
                for (int p = 0; p < pairs; p++)
                {
                    if (!crits[p].Matches(ranges[p][r, c])) { ok = false; break; }
                }
                if (ok) count++;
            }
        return FormulaValue.FromNumber(count);
    }

    private static FormulaValue FnAverageIf(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue criteria = ctx.Eval(args[1], sheet);
        if (criteria.IsError) return criteria;

        if (ctx.TryResolveReference(args[0], sheet, out FormulaReference critRef, out string? cErr) && critRef.Areas.Count == 1)
        {
            FormulaArea critArea = critRef.Areas[0];
            FormulaArea avgArea = critArea;
            if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
            {
                if (!ctx.TryResolveReference(args[2], sheet, out FormulaReference avgRef, out string? aErr) || avgRef.Areas.Count != 1)
                    return FormulaValue.FromError(aErr ?? FormulaValue.ValueError);
                avgArea = avgRef.Areas[0];
            }

            double refSum = 0.0;
            int refCount = 0;
            for (int dr = 0; dr < critArea.RowCount; dr++)
            {
                int targetR = avgArea.StartRow + dr;
                if (targetR > A1CellAddress.MaxRow) break;
                for (int dc = 0; dc < critArea.ColCount; dc++)
                {
                    int targetC = avgArea.StartCol + dc;
                    if (targetC > A1CellAddress.MaxColumn) break;
                    FormulaValue cv = ctx.EvaluateCell(critArea.SheetName, critArea.StartRow + dr, critArea.StartCol + dc);
                    if (SpreadsheetFormulaEvaluator.MatchesCriteria(cv, criteria))
                    {
                        FormulaValue v = ctx.EvaluateCell(avgArea.SheetName, targetR, targetC);
                        if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
                        if (v.IsError) return v;
                        if (v.Kind == FormulaValueKind.Number) { refSum += v.NumberValue; refCount++; }
                    }
                }
            }
            return refCount == 0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber(refSum / refCount);
        }

        if (cErr is not null) return FormulaValue.FromError(cErr);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? critArr, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue[,]? avgArr = critArr;
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression &&
            !SpreadsheetFormulaEvaluator.To2DArray(ctx, args[2], sheet, out avgArr, out err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        int rows = critArr!.GetLength(0);
        int cols = critArr.GetLength(1);
        if (avgArr!.GetLength(0) != rows || avgArr.GetLength(1) != cols)
            return FormulaValue.FromError(FormulaValue.ValueError);

        double sum = 0.0;
        int count = 0;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                if (SpreadsheetFormulaEvaluator.MatchesCriteria(critArr[r, c], criteria))
                {
                    FormulaValue v = avgArr[r, c];
                    if (v.IsError) return v;
                    if (v.Kind == FormulaValueKind.Number) { sum += v.NumberValue; count++; }
                }
        return count == 0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber(sum / count);
    }

    private static FormulaValue FnAverageIfs(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (!TryCollectCriteriaFilteredNumbers(ctx, sheet, args, out List<double>? matches, out FormulaValue? err))
            return err!.Value;
        return matches!.Count == 0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : ComputeMean(matches);
    }

    private static FormulaValue FnExtremumIfs(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool isMax)
    {
        if (!TryCollectCriteriaFilteredNumbers(ctx, sheet, args, out List<double>? matches, out FormulaValue? err))
            return err!.Value;
        return isMax ? ComputeMax(matches!) : ComputeMin(matches!);
    }

    private static bool TryCollectCriteriaFilteredNumbers(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        out List<double>? matches,
        out FormulaValue? error)
    {
        matches = null;
        error = null;
        if (args.Count < 3 || args.Count % 2 == 0)
        {
            error = FormulaValue.FromError(FormulaValue.ValueError);
            return false;
        }
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? targetArr, out error))
            return false;

        int rows = targetArr!.GetLength(0);
        int cols = targetArr.GetLength(1);
        int pairs = (args.Count - 1) / 2;
        var critRanges = new FormulaValue[pairs][,];
        var critVals = new FormulaValue[pairs];

        for (int p = 0; p < pairs; p++)
        {
            if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1 + p * 2], sheet, out FormulaValue[,]? cr, out error))
                return false;
            if (cr!.GetLength(0) != rows || cr.GetLength(1) != cols)
            {
                error = FormulaValue.FromError(FormulaValue.ValueError);
                return false;
            }
            FormulaValue cv = ctx.Eval(args[2 + p * 2], sheet);
            if (cv.IsError) { error = cv; return false; }
            critRanges[p] = cr;
            critVals[p] = cv;
        }

        var list = new List<double>();
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                bool ok = true;
                for (int p = 0; p < pairs; p++)
                {
                    if (!SpreadsheetFormulaEvaluator.MatchesCriteria(critRanges[p][r, c], critVals[p])) { ok = false; break; }
                }
                if (ok)
                {
                    FormulaValue tv = targetArr[r, c];
                    if (tv.IsError) { error = tv; return false; }
                    if (tv.Kind == FormulaValueKind.Number) list.Add(tv.NumberValue);
                }
            }

        matches = list;
        return true;
    }

    private static FormulaValue FnKth(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool largest)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        var nums = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[0]], nums) is { } err) return err;
        FormulaValue kv = ctx.Eval(args[1], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(kv, item =>
        {
            if (item.IsError) return item;
            if (!item.TryAsNumber(out double kd)) return FormulaValue.FromError(FormulaValue.ValueError);
            return ComputeKth(nums, (int)Math.Truncate(kd), largest);
        }, ctx.Options.MaxArrayElements);
    }

    internal static FormulaValue ComputeKth(List<double> nums, int k, bool largest)
    {
        if (nums.Count == 0 || k < 1 || k > nums.Count) return FormulaValue.FromError(FormulaValue.NumError);
        var sorted = new List<double>(nums);
        sorted.Sort();
        return FormulaValue.FromNumber(largest ? sorted[sorted.Count - k] : sorted[k - 1]);
    }

    private static FormulaValue FnRank(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool averageTies)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double num, out FormulaValue? err)) return err!.Value;
        var nums = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[1]], nums) is { } cErr) return cErr;

        bool ascending = false;
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double ord, out err)) return err!.Value;
            ascending = ord != 0.0;
        }

        int better = 0;
        int equal = 0;
        for (int i = 0; i < nums.Count; i++)
        {
            if (nums[i] == num) equal++;
            else if (ascending ? nums[i] < num : nums[i] > num) better++;
        }

        if (equal == 0) return FormulaValue.FromError(FormulaValue.NotAvailableError);
        double rank = better + 1.0;
        if (averageTies && equal > 1) rank += (equal - 1.0) * 0.5;
        return FormulaValue.FromNumber(rank);
    }

    private static FormulaValue FnPercentile(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool inclusive)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        var nums = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[0]], nums) is { } err) return err;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double k, out FormulaValue? kErr)) return kErr!.Value;
        return ComputePercentile(nums, k, inclusive);
    }

    internal static FormulaValue ComputePercentile(List<double> nums, double k, bool inclusive)
    {
        int n = nums.Count;
        if (n == 0) return FormulaValue.FromError(FormulaValue.NumError);
        if (inclusive)
        {
            if (k < 0.0 || k > 1.0) return FormulaValue.FromError(FormulaValue.NumError);
            var sorted = new List<double>(nums);
            sorted.Sort();
            double pos = k * (n - 1);
            int lo = (int)Math.Floor(pos);
            int hi = Math.Min(lo + 1, n - 1);
            return FormulaValue.FromNumber(sorted[lo] + (pos - lo) * (sorted[hi] - sorted[lo]));
        }
        else
        {
            if (k <= 0.0 || k >= 1.0) return FormulaValue.FromError(FormulaValue.NumError);
            double pos = k * (n + 1) - 1.0;
            if (pos < 0.0 || pos > n - 1) return FormulaValue.FromError(FormulaValue.NumError);
            var sorted = new List<double>(nums);
            sorted.Sort();
            int lo = (int)Math.Floor(pos);
            int hi = Math.Min(lo + 1, n - 1);
            return FormulaValue.FromNumber(sorted[lo] + (pos - lo) * (sorted[hi] - sorted[lo]));
        }
    }

    private static FormulaValue FnQuartile(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool inclusive)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        var nums = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[0]], nums) is { } err) return err;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double qd, out FormulaValue? qErr)) return qErr!.Value;
        return ComputeQuartile(nums, (int)Math.Truncate(qd), inclusive);
    }

    internal static FormulaValue ComputeQuartile(List<double> nums, int quart, bool inclusive)
    {
        if (inclusive && quart is < 0 or > 4) return FormulaValue.FromError(FormulaValue.NumError);
        if (!inclusive && quart is < 1 or > 3) return FormulaValue.FromError(FormulaValue.NumError);
        return ComputePercentile(nums, quart * 0.25, inclusive);
    }

    private static FormulaValue FnPercentRank(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool inclusive)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        var nums = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[0]], nums) is { } err) return err;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double x, out FormulaValue? xErr)) return xErr!.Value;

        int sig = 3;
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double sd, out FormulaValue? sErr)) return sErr!.Value;
            sig = (int)Math.Truncate(sd);
            if (sig < 1) return FormulaValue.FromError(FormulaValue.NumError);
        }

        int n = nums.Count;
        if (n == 0) return FormulaValue.FromError(FormulaValue.NumError);
        nums.Sort();
        if (x < nums[0] || x > nums[n - 1]) return FormulaValue.FromError(FormulaValue.NotAvailableError);

        double rank;
        if (n == 1)
        {
            rank = inclusive ? 1.0 : 0.5;
        }
        else
        {
            int less = 0;
            bool exact = false;
            for (int i = 0; i < n; i++)
            {
                if (nums[i] < x) less++;
                else if (nums[i] == x) { exact = true; break; }
                else break;
            }

            if (exact)
            {
                rank = inclusive ? (double)less / (n - 1) : (double)(less + 1) / (n + 1);
            }
            else
            {
                int lo = less - 1;
                double frac = (x - nums[lo]) / (nums[lo + 1] - nums[lo]);
                rank = inclusive ? (lo + frac) / (n - 1) : (lo + 1.0 + frac) / (n + 1);
            }
        }

        double factor = Math.Pow(10.0, Math.Min(sig, 15));
        double truncated = Math.Truncate(rank * factor + 1e-12) / factor;
        return FormulaValue.FromNumber(truncated);
    }

    private static FormulaValue FnFrequency(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        var data = new List<double>();
        var bins = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[0]], data) is { } err1) return err1;
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[1]], bins) is { } err2) return err2;

        int m = bins.Count;
        var indexed = new (double Val, int OrigIdx)[m];
        for (int i = 0; i < m; i++) indexed[i] = (bins[i], i);
        Array.Sort(indexed, static (a, b) => a.Val != b.Val ? a.Val.CompareTo(b.Val) : a.OrigIdx.CompareTo(b.OrigIdx));

        var counts = new int[m + 1];
        for (int i = 0; i < data.Count; i++)
        {
            double d = data[i];
            int slot = m;
            for (int j = 0; j < m; j++)
            {
                if (d <= indexed[j].Val) { slot = indexed[j].OrigIdx; break; }
            }
            counts[slot]++;
        }

        var res = new FormulaValue[m + 1, 1];
        for (int i = 0; i <= m; i++) res[i, 0] = FormulaValue.FromNumber(counts[i]);
        return FormulaValue.WrapArray(res);
    }

    private static FormulaValue FnProb(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? xArr, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? pArr, out err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double lo, out err)) return err!.Value;

        bool hasUpper = args.Count == 4 && args[3] is not FormulaOmittedArgumentExpression;
        double hi = lo;
        if (hasUpper && !FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[3], out hi, out err)) return err!.Value;

        int xLen = xArr!.GetLength(0) * xArr.GetLength(1);
        int pLen = pArr!.GetLength(0) * pArr.GetLength(1);
        if (xLen != pLen) return FormulaValue.FromError(FormulaValue.NotAvailableError);

        int xCols = xArr.GetLength(1);
        int pCols = pArr.GetLength(1);
        double totalProb = 0.0;
        double matchedProb = 0.0;
        for (int i = 0; i < xLen; i++)
        {
            FormulaValue xv = xArr[i / xCols, i % xCols];
            FormulaValue pv = pArr[i / pCols, i % pCols];
            if (xv.IsError) return xv;
            if (pv.IsError) return pv;
            if (xv.Kind != FormulaValueKind.Number || pv.Kind != FormulaValueKind.Number) continue;
            double p = pv.NumberValue;
            if (p < 0.0 || p > 1.0) return FormulaValue.FromError(FormulaValue.NumError);
            totalProb += p;
            double x = xv.NumberValue;
            if (hasUpper ? (x >= lo && x <= hi) : (x == lo)) matchedProb += p;
        }

        if (Math.Abs(totalProb - 1.0) > 1e-7) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(matchedProb);
    }
}
