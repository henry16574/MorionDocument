using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

public static partial class SpreadsheetFormulaEvaluator
{
    static partial void RegisterMathStatFunctions(Dictionary<string, FormulaFunction> map)
    {
        FormulaMathFunctions.Register(map);
        FormulaMathNumeralAndCombinatorics.Register(map);
        FormulaTrigFunctions.Register(map);
        FormulaMatrixAndSeqFunctions.Register(map);
        FormulaStatisticalFunctions.Register(map);
        FormulaRegressionFunctions.Register(map);
        FormulaForecastEtsFunctions.Register(map);
        FormulaDistributionFunctions.Register(map);
        FormulaDistributionInvFunctions.Register(map);
    }
}

/// <summary>
/// Excel math, arithmetic, rounding, power, logarithm, and conditional sum functions.
/// </summary>
internal static class FormulaMathFunctions
{
    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        // Note: SUM, ABS, ROUND, ROUNDDOWN, ROUNDUP are registered in Wave 1 core table; SUMIF is enhanced below.
        map["SIGN"] = static (c, s, a) => UnaryMath(c, s, a, static x => FormulaValue.FromNumber(Math.Sign(x)));
        map["MOD"] = FnMod;
        map["INT"] = static (c, s, a) => UnaryMath(c, s, a, static x => FormulaValue.FromNumber(Math.Floor(x)));
        map["TRUNC"] = FnTrunc;
        map["QUOTIENT"] = FnQuotient;
        map["PRODUCT"] = FnProduct;
        map["SUMIF"] = FnSumIf;
        map["SUMIFS"] = FnSumIfs;
        map["SUMPRODUCT"] = FnSumProduct;
        map["SUMSQ"] = FnSumSq;
        map["SUMX2MY2"] = static (c, s, a) => FnSumXY(c, s, a, 0);
        map["SUMX2PY2"] = static (c, s, a) => FnSumXY(c, s, a, 1);
        map["SUMXMY2"] = static (c, s, a) => FnSumXY(c, s, a, 2);
        map["SUBTOTAL"] = FnSubtotal;
        map["AGGREGATE"] = FnAggregate;
        map["MROUND"] = FnMRound;
        map["CEILING"] = FnCeiling;
        map["CEILING.MATH"] = FnCeilingMath;
        map["CEILING.PRECISE"] = FnCeilingPrecise;
        map["ISO.CEILING"] = FnCeilingPrecise;
        map["FLOOR"] = FnFloor;
        map["FLOOR.MATH"] = FnFloorMath;
        map["FLOOR.PRECISE"] = FnFloorPrecise;
        map["EVEN"] = static (c, s, a) => UnaryMath(c, s, a, static x => FormulaValue.FromNumber(RoundAwayToParity(x, even: true)));
        map["ODD"] = static (c, s, a) => UnaryMath(c, s, a, static x => FormulaValue.FromNumber(RoundAwayToParity(x, even: false)));
        map["POWER"] = FnPower;
        map["SQRT"] = static (c, s, a) => UnaryMath(c, s, a, static x => x < 0.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(Math.Sqrt(x)));
        map["SQRTPI"] = static (c, s, a) => UnaryMath(c, s, a, static x => x < 0.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(Math.Sqrt(x * Math.PI)));
        map["EXP"] = static (c, s, a) => UnaryMath(c, s, a, static x => FormulaValue.FromNumber(Math.Exp(x)));
        map["LN"] = static (c, s, a) => UnaryMath(c, s, a, static x => x <= 0.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(Math.Log(x)));
        map["LOG"] = FnLog;
        map["LOG10"] = static (c, s, a) => UnaryMath(c, s, a, static x => x <= 0.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(Math.Log10(x)));
    }

    internal static FormulaValue UnaryMath(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        Func<double, FormulaValue> op)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet);
        if (v.Kind != FormulaValueKind.Array)
        {
            if (v.IsError) return v;
            return v.TryAsNumber(out double n) ? op(n) : FormulaValue.FromError(FormulaValue.ValueError);
        }

        return SpreadsheetFormulaEvaluator.BroadcastUnary(v, item =>
        {
            if (item.IsError) return item;
            return item.TryAsNumber(out double n) ? op(n) : FormulaValue.FromError(FormulaValue.ValueError);
        }, ctx.Options.MaxArrayElements);
    }

    internal static FormulaValue BinaryMath(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        Func<double, double, FormulaValue> op)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue a = ctx.Eval(args[0], sheet);
        FormulaValue b = ctx.Eval(args[1], sheet);
        if (a.Kind != FormulaValueKind.Array && b.Kind != FormulaValueKind.Array)
        {
            if (a.IsError) return a;
            if (b.IsError) return b;
            return a.TryAsNumber(out double x) && b.TryAsNumber(out double y)
                ? op(x, y)
                : FormulaValue.FromError(FormulaValue.ValueError);
        }

        return SpreadsheetFormulaEvaluator.BroadcastBinary(a, b, (lv, rv) =>
        {
            if (lv.IsError) return lv;
            if (rv.IsError) return rv;
            return lv.TryAsNumber(out double x) && rv.TryAsNumber(out double y)
                ? op(x, y)
                : FormulaValue.FromError(FormulaValue.ValueError);
        }, ctx.Options.MaxArrayElements);
    }

    internal static bool TryEvalNumber(EvalContext ctx, string sheet, FormulaExpression expr, out double number, out FormulaValue? error)
    {
        number = 0.0;
        error = null;
        FormulaValue v = ctx.Eval(expr, sheet);
        if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
        if (v.IsError) { error = v; return false; }
        if (!v.TryAsNumber(out number)) { error = FormulaValue.FromError(FormulaValue.ValueError); return false; }
        return true;
    }

    internal static bool TryEvalBool(EvalContext ctx, string sheet, FormulaExpression expr, out bool value, out FormulaValue? error)
    {
        value = false;
        error = null;
        FormulaValue v = ctx.Eval(expr, sheet);
        if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
        if (v.IsError) { error = v; return false; }
        if (!v.TryAsBoolean(out value)) { error = FormulaValue.FromError(FormulaValue.ValueError); return false; }
        return true;
    }

    private static FormulaValue FnMod(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        BinaryMath(ctx, sheet, args, static (n, d) =>
        {
            if (d == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);
            double res = n - d * Math.Floor(n / d);
            if (Math.Abs(res - d) <= 1e-14 * Math.Abs(d)) res = 0.0;
            return FormulaValue.FromNumber(res);
        });

    private static FormulaValue FnTrunc(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue vNum = ctx.Eval(args[0], sheet);
        FormulaValue vDig = args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[1], sheet)
            : FormulaValue.FromNumber(0.0);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(vNum, vDig, static (nv, dv) =>
        {
            if (nv.IsError) return nv;
            if (dv.IsError) return dv;
            if (!nv.TryAsNumber(out double num) || !dv.TryAsNumber(out double digD))
                return FormulaValue.FromError(FormulaValue.ValueError);

            int digits = (int)Math.Truncate(digD);
            Span<char> g15Buf = stackalloc char[32];
            if (digits is >= -14 and <= 14 && Math.Abs(num) < 1e14 &&
                num.TryFormat(g15Buf, out int g15Len, "G15", CultureInfo.InvariantCulture) &&
                decimal.TryParse(g15Buf[..g15Len], NumberStyles.Float, CultureInfo.InvariantCulture, out decimal dec))
            {
                decimal f = Pow10Dec(Math.Abs(digits));
                decimal scaled = digits >= 0 ? dec * f : dec / f;
                decimal trunc = decimal.Truncate(scaled);
                return FormulaValue.FromNumber((double)(digits >= 0 ? trunc / f : trunc * f));
            }

            double factor = Math.Pow(10.0, digits);
            return FormulaValue.FromNumber(Math.Truncate(num * factor) / factor);
        }, ctx.Options.MaxArrayElements);
    }

    private static decimal Pow10Dec(int exp)
    {
        decimal r = 1m;
        for (int i = 0; i < exp; i++) r *= 10m;
        return r;
    }

    private static FormulaValue FnQuotient(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        BinaryMath(ctx, sheet, args, static (n, d) =>
            d == 0.0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber(Math.Truncate(n / d)));

    private static FormulaValue FnProduct(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        List<double> nums = ctx.RentDoubleList();
        try
        {
            if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, args, nums) is { } err) return err;
            if (nums.Count == 0) return FormulaValue.FromNumber(0.0);
            double prod = 1.0;
            for (int i = 0; i < nums.Count; i++) prod *= nums[i];
            return FormulaValue.FromNumber(prod);
        }
        finally
        {
            ctx.ReturnDoubleList(nums);
        }
    }

    private static FormulaValue FnSumIf(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue criteria = ctx.Eval(args[1], sheet);
        if (criteria.IsError) return criteria;
        var prepared = SpreadsheetFormulaEvaluator.PreparedCriteria.Create(criteria);

        if (ctx.TryResolveReference(args[0], sheet, out FormulaReference critRef, out string? cErr) && critRef.Areas.Count == 1)
        {
            FormulaArea critArea = critRef.Areas[0];
            FormulaArea sumArea = critArea;
            if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
            {
                if (!ctx.TryResolveReference(args[2], sheet, out FormulaReference sumRef, out string? sErr) || sumRef.Areas.Count != 1)
                    return FormulaValue.FromError(sErr ?? FormulaValue.ValueError);
                sumArea = sumRef.Areas[0];
            }

            if (!ctx.TryGetSheet(critArea.SheetName, out WorksheetReadData? critWs) || critWs is null ||
                !ctx.TryGetSheet(sumArea.SheetName, out WorksheetReadData? sumWs) || sumWs is null)
            {
                return FormulaValue.FromError(FormulaValue.RefError);
            }

            double total = 0.0;
            for (int dr = 0; dr < critArea.RowCount; dr++)
            {
                for (int dc = 0; dc < critArea.ColCount; dc++)
                {
                    FormulaValue cv = ctx.EvaluateSheetCell(critWs, critArea.StartRow + dr, critArea.StartCol + dc);
                    if (prepared.Matches(cv))
                    {
                        int targetRow = sumArea.StartRow + dr;
                        int targetCol = sumArea.StartCol + dc;
                        if (targetRow > A1CellAddress.MaxRow || targetCol > A1CellAddress.MaxColumn) continue;
                        FormulaValue sv = ctx.EvaluateSheetCell(sumWs, targetRow, targetCol);
                        if (sv.Kind == FormulaValueKind.Array) sv = sv.AsScalar();
                        if (sv.IsError) return sv;
                        if (sv.Kind == FormulaValueKind.Number) total += sv.NumberValue;
                    }
                }
            }
            return FormulaValue.FromNumber(total);
        }

        if (cErr is not null) return FormulaValue.FromError(cErr);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? critArr, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue[,]? sumArr = critArr;
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression &&
            !SpreadsheetFormulaEvaluator.To2DArray(ctx, args[2], sheet, out sumArr, out err))
        {
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);
        }

        int rows = critArr!.GetLength(0);
        int cols = critArr.GetLength(1);
        if (sumArr!.GetLength(0) != rows || sumArr.GetLength(1) != cols)
            return FormulaValue.FromError(FormulaValue.ValueError);

        double sum = 0.0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (prepared.Matches(critArr[r, c]))
                {
                    FormulaValue sv = sumArr[r, c];
                    if (sv.IsError) return sv;
                    if (sv.Kind == FormulaValueKind.Number) sum += sv.NumberValue;
                }
            }
        }
        return FormulaValue.FromNumber(sum);
    }

    private static FormulaValue FnSumIfs(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count < 3 || args.Count % 2 == 0) return FormulaValue.FromError(FormulaValue.ValueError);

        if (args.Count == 3 &&
            ctx.TryResolveDirectSingleArea(args[0], sheet, out WorksheetReadData? directSumWs, out FormulaArea sumArea, out _) &&
            ctx.TryResolveDirectSingleArea(args[1], sheet, out WorksheetReadData? directCritWs, out FormulaArea critArea, out _))
        {
            if (critArea.RowCount != sumArea.RowCount || critArea.ColCount != sumArea.ColCount)
                return FormulaValue.FromError(FormulaValue.ValueError);

            FormulaValue critVal = ctx.Eval(args[2], sheet);
            if (critVal.IsError) return critVal;
            var prep = SpreadsheetFormulaEvaluator.PreparedCriteria.Create(critVal);

            WorksheetReadData sumWs = directSumWs!;
            WorksheetReadData critWs = directCritWs!;
            double fastTotal = 0.0;
            for (int dr = 0; dr < critArea.RowCount; dr++)
            {
                for (int dc = 0; dc < critArea.ColCount; dc++)
                {
                    FormulaValue cv = ctx.EvaluateSheetCell(critWs, critArea.StartRow + dr, critArea.StartCol + dc);
                    if (prep.Matches(cv))
                    {
                        FormulaValue sv = ctx.EvaluateSheetCell(sumWs, sumArea.StartRow + dr, sumArea.StartCol + dc);
                        if (sv.Kind == FormulaValueKind.Array) sv = sv.AsScalar();
                        if (sv.IsError) return sv;
                        if (sv.Kind == FormulaValueKind.Number) fastTotal += sv.NumberValue;
                    }
                }
            }
            return FormulaValue.FromNumber(fastTotal);
        }

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? sumArr, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        int rows = sumArr!.GetLength(0);
        int cols = sumArr.GetLength(1);
        int pairCount = (args.Count - 1) / 2;
        var critRanges = new FormulaValue[pairCount][,];
        var criteriaPreps = new SpreadsheetFormulaEvaluator.PreparedCriteria[pairCount];

        for (int p = 0; p < pairCount; p++)
        {
            if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1 + p * 2], sheet, out FormulaValue[,]? cr, out err))
                return err ?? FormulaValue.FromError(FormulaValue.ValueError);
            if (cr!.GetLength(0) != rows || cr.GetLength(1) != cols)
                return FormulaValue.FromError(FormulaValue.ValueError);

            FormulaValue cv = ctx.Eval(args[2 + p * 2], sheet);
            if (cv.IsError) return cv;
            critRanges[p] = cr;
            criteriaPreps[p] = SpreadsheetFormulaEvaluator.PreparedCriteria.Create(cv);
        }

        double total = 0.0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                bool match = true;
                for (int p = 0; p < pairCount; p++)
                {
                    if (!criteriaPreps[p].Matches(critRanges[p][r, c]))
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                {
                    FormulaValue sv = sumArr[r, c];
                    if (sv.IsError) return sv;
                    if (sv.Kind == FormulaValueKind.Number) total += sv.NumberValue;
                }
            }
        }
        return FormulaValue.FromNumber(total);
    }

    private static FormulaValue FnSumProduct(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);

        if (args.Count == 2 &&
            ctx.TryResolveDirectSingleArea(args[0], sheet, out WorksheetReadData? ws0, out FormulaArea area0, out _) &&
            ctx.TryResolveDirectSingleArea(args[1], sheet, out WorksheetReadData? ws1, out FormulaArea area1, out _))
        {
            if (area0.RowCount != area1.RowCount || area0.ColCount != area1.ColCount)
            {
                return FormulaValue.FromError(FormulaValue.ValueError);
            }

            WorksheetReadData s0 = ws0!;
            WorksheetReadData s1 = ws1!;
            double fastSum = 0.0;
            for (int dr = 0; dr < area0.RowCount; dr++)
            {
                for (int dc = 0; dc < area0.ColCount; dc++)
                {
                    FormulaValue v0 = ctx.EvaluateSheetCell(s0, area0.StartRow + dr, area0.StartCol + dc);
                    if (v0.Kind == FormulaValueKind.Array) v0 = v0.AsScalar();
                    if (v0.IsError) return v0;

                    FormulaValue v1 = ctx.EvaluateSheetCell(s1, area1.StartRow + dr, area1.StartCol + dc);
                    if (v1.Kind == FormulaValueKind.Array) v1 = v1.AsScalar();
                    if (v1.IsError) return v1;

                    double d0 = v0.Kind == FormulaValueKind.Number ? v0.NumberValue : 0.0;
                    double d1 = v1.Kind == FormulaValueKind.Number ? v1.NumberValue : 0.0;
                    fastSum += d0 * d1;
                }
            }
            return FormulaValue.FromNumber(fastSum);
        }

        var arrays = new FormulaValue[args.Count][,];
        int rows = 0, cols = 0;
        for (int i = 0; i < args.Count; i++)
        {
            if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[i], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
                return err ?? FormulaValue.FromError(FormulaValue.ValueError);
            if (i == 0)
            {
                rows = mat!.GetLength(0);
                cols = mat.GetLength(1);
            }
            else if (mat!.GetLength(0) != rows || mat.GetLength(1) != cols)
            {
                return FormulaValue.FromError(FormulaValue.ValueError);
            }
            arrays[i] = mat;
        }

        double sum = 0.0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                double prod = 1.0;
                for (int a = 0; a < arrays.Length; a++)
                {
                    FormulaValue v = arrays[a][r, c];
                    if (v.IsError) return v;
                    prod *= v.Kind == FormulaValueKind.Number ? v.NumberValue : 0.0;
                }
                sum += prod;
            }
        }
        return FormulaValue.FromNumber(sum);
    }

    private static FormulaValue FnSumSq(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        List<double> nums = ctx.RentDoubleList();
        try
        {
            if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, args, nums) is { } err) return err;
            double sum = 0.0;
            for (int i = 0; i < nums.Count; i++) sum += nums[i] * nums[i];
            return FormulaValue.FromNumber(sum);
        }
        finally
        {
            ctx.ReturnDoubleList(nums);
        }
    }

    private static FormulaValue FnSumXY(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, int mode)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? xArr, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? yArr, out err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        int xLen = xArr!.GetLength(0) * xArr.GetLength(1);
        int yLen = yArr!.GetLength(0) * yArr.GetLength(1);
        if (xLen != yLen) return FormulaValue.FromError(FormulaValue.NotAvailableError);

        int xCols = xArr.GetLength(1);
        int yCols = yArr.GetLength(1);
        double total = 0.0;
        for (int i = 0; i < xLen; i++)
        {
            FormulaValue xv = xArr[i / xCols, i % xCols];
            FormulaValue yv = yArr[i / yCols, i % yCols];
            if (xv.IsError) return xv;
            if (yv.IsError) return yv;
            if (xv.Kind != FormulaValueKind.Number || yv.Kind != FormulaValueKind.Number) continue;
            double x = xv.NumberValue;
            double y = yv.NumberValue;
            total += mode switch
            {
                0 => x * x - y * y,
                1 => x * x + y * y,
                _ => (x - y) * (x - y)
            };
        }
        return FormulaValue.FromNumber(total);
    }

    private static FormulaValue FnSubtotal(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count < 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNumber(ctx, sheet, args[0], out double fnD, out FormulaValue? err)) return err!.Value;
        int fnNum = (int)Math.Truncate(fnD);
        int op = fnNum is >= 1 and <= 11 ? fnNum : (fnNum is >= 101 and <= 111 ? fnNum - 100 : -1);
        if (op < 0) return FormulaValue.FromError(FormulaValue.ValueError);

        bool ignoreHidden = fnNum is >= 101 and <= 111;
        var slice = new List<FormulaExpression>(args.Count - 1);
        for (int i = 1; i < args.Count; i++) slice.Add(args[i]);
        return EvaluateAggregateCore(ctx, sheet, op, ignoreErrors: false, ignoreHidden: ignoreHidden, ignoreNested: true, slice, kExpr: null);
    }

    private static FormulaValue FnAggregate(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count < 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalNumber(ctx, sheet, args[0], out double fnD, out FormulaValue? err)) return err!.Value;
        if (!TryEvalNumber(ctx, sheet, args[1], out double optD, out err)) return err!.Value;
        int fnNum = (int)Math.Truncate(fnD);
        int opt = (int)Math.Truncate(optD);
        if (fnNum is < 1 or > 19) return FormulaValue.FromError(FormulaValue.ValueError);
        if (opt is < 0 or > 7) return FormulaValue.FromError(FormulaValue.NumError);

        bool ignoreNested = opt is 0 or 1 or 2 or 3;
        bool ignoreHidden = opt is 1 or 3 or 5 or 7;
        bool ignoreErrors = opt is 2 or 3 or 6 or 7;
        if (fnNum >= 14)
        {
            if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
            return EvaluateAggregateCore(ctx, sheet, fnNum, ignoreErrors, ignoreHidden, ignoreNested, [args[2]], args[3]);
        }

        var slice = new List<FormulaExpression>(args.Count - 2);
        for (int i = 2; i < args.Count; i++) slice.Add(args[i]);
        return EvaluateAggregateCore(ctx, sheet, fnNum, ignoreErrors, ignoreHidden, ignoreNested, slice, kExpr: null);
    }

    private static FormulaValue EvaluateAggregateCore(
        EvalContext ctx,
        string sheet,
        int fnNum,
        bool ignoreErrors,
        bool ignoreHidden,
        bool ignoreNested,
        List<FormulaExpression> dataArgs,
        FormulaExpression? kExpr)
    {
        if (fnNum == 3)
        {
            // COUNTA
            int nonEmpty = 0;
            for (int i = 0; i < dataArgs.Count; i++)
            {
                if (ctx.TryResolveReference(dataArgs[i], sheet, out FormulaReference countRef, out string? countRefErr))
                {
                    for (int a = 0; a < countRef.Areas.Count; a++)
                    {
                        FormulaArea area = countRef.Areas[a];
                        ctx.TryGetSheet(area.SheetName, out WorksheetReadData? ws);
                        for (int r = area.StartRow; r <= area.EndRow; r++)
                        {
                            if (ignoreHidden && ws?.HiddenRows.Contains(r) == true) continue;
                            for (int c = area.StartCol; c <= area.EndCol; c++)
                            {
                                if (ignoreNested && IsNestedSubtotalOrAggregateCell(ws, r, c)) continue;
                                FormulaValue v = ctx.EvaluateCell(area.SheetName, r, c);
                                if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
                                if (v.IsError && ignoreErrors) continue;
                                if (v.Kind != FormulaValueKind.Empty) nonEmpty++;
                            }
                        }
                    }
                    continue;
                }

                if (countRefErr is not null)
                {
                    if (ignoreErrors) continue;
                    return FormulaValue.FromError(countRefErr);
                }

                if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, dataArgs[i], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
                {
                    if (ignoreErrors) continue;
                    return err ?? FormulaValue.FromError(FormulaValue.ValueError);
                }
                for (int r = 0; r < mat!.GetLength(0); r++)
                    for (int c = 0; c < mat.GetLength(1); c++)
                    {
                        FormulaValue v = mat[r, c];
                        if (v.IsError && ignoreErrors) continue;
                        if (v.Kind != FormulaValueKind.Empty) nonEmpty++;
                    }
            }
            return FormulaValue.FromNumber(nonEmpty);
        }

        var nums = new List<double>();
        for (int i = 0; i < dataArgs.Count; i++)
        {
            if (ctx.TryResolveReference(dataArgs[i], sheet, out FormulaReference reference, out string? refErr))
            {
                for (int a = 0; a < reference.Areas.Count; a++)
                {
                    FormulaArea area = reference.Areas[a];
                    ctx.TryGetSheet(area.SheetName, out WorksheetReadData? ws);
                    for (int r = area.StartRow; r <= area.EndRow; r++)
                    {
                        if (ignoreHidden && ws?.HiddenRows.Contains(r) == true) continue;
                        for (int c = area.StartCol; c <= area.EndCol; c++)
                        {
                            if (ignoreNested && IsNestedSubtotalOrAggregateCell(ws, r, c)) continue;
                            FormulaValue v = ctx.EvaluateCell(area.SheetName, r, c);
                            if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
                            if (v.IsError) { if (!ignoreErrors && fnNum != 2) return v; continue; }
                            if (v.Kind == FormulaValueKind.Number) nums.Add(v.NumberValue);
                        }
                    }
                }
            }
            else if (refErr is not null)
            {
                if (!ignoreErrors) return FormulaValue.FromError(refErr);
            }
            else
            {
                FormulaValue val = ctx.Eval(dataArgs[i], sheet);
                if (val.IsError) { if (!ignoreErrors) return val; continue; }
                if (val.Kind == FormulaValueKind.Array && val.RawArray is { } arr)
                {
                    for (int r = 0; r < arr.GetLength(0); r++)
                        for (int c = 0; c < arr.GetLength(1); c++)
                        {
                            FormulaValue el = arr[r, c];
                            if (el.IsError) { if (!ignoreErrors) return el; continue; }
                            if (el.Kind == FormulaValueKind.Number) nums.Add(el.NumberValue);
                        }
                }
                else if (val.Kind == FormulaValueKind.Number)
                {
                    nums.Add(val.NumberValue);
                }
            }
        }

        double kVal = 0.0;
        if (kExpr is not null)
        {
            if (!TryEvalNumber(ctx, sheet, kExpr, out kVal, out FormulaValue? kErr)) return kErr!.Value;
        }

        return fnNum switch
        {
            1 => FormulaStatisticalFunctions.ComputeMean(nums),
            2 => FormulaValue.FromNumber(nums.Count),
            4 => FormulaStatisticalFunctions.ComputeMax(nums),
            5 => FormulaStatisticalFunctions.ComputeMin(nums),
            6 => ComputeProductList(nums),
            7 => FormulaStatisticalFunctions.ComputeStdDev(nums, sample: true),
            8 => FormulaStatisticalFunctions.ComputeStdDev(nums, sample: false),
            9 => ComputeSumList(nums),
            10 => FormulaStatisticalFunctions.ComputeVariance(nums, sample: true),
            11 => FormulaStatisticalFunctions.ComputeVariance(nums, sample: false),
            12 => FormulaStatisticalFunctions.ComputeMedian(nums),
            13 => FormulaStatisticalFunctions.ComputeModeSingle(nums),
            14 => FormulaStatisticalFunctions.ComputeKth(nums, (int)Math.Truncate(kVal), largest: true),
            15 => FormulaStatisticalFunctions.ComputeKth(nums, (int)Math.Truncate(kVal), largest: false),
            16 => FormulaStatisticalFunctions.ComputePercentile(nums, kVal, inclusive: true),
            17 => FormulaStatisticalFunctions.ComputeQuartile(nums, (int)Math.Truncate(kVal), inclusive: true),
            18 => FormulaStatisticalFunctions.ComputePercentile(nums, kVal, inclusive: false),
            19 => FormulaStatisticalFunctions.ComputeQuartile(nums, (int)Math.Truncate(kVal), inclusive: false),
            _ => FormulaValue.FromError(FormulaValue.ValueError)
        };
    }

    private static bool IsNestedSubtotalOrAggregateCell(WorksheetReadData? ws, int row, int col)
    {
        if (ws is null) return false;
        SpreadsheetCellData? cell = ws.GetCell(row, col);
        if (cell is null || !cell.HasFormula) return false;
        return ContainsSubtotalOrAggregateCall(cell.Formula!);
    }

    private static bool ContainsSubtotalOrAggregateCall(string formula)
    {
        bool inQuotes = false;
        for (int i = 0; i < formula.Length; i++)
        {
            char c = formula[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }
            if (inQuotes) continue;

            bool prevIsIdent = i > 0 && (char.IsLetterOrDigit(formula[i - 1]) || formula[i - 1] is '_' or '.');
            if (prevIsIdent) continue;

            ReadOnlySpan<char> rest = formula.AsSpan(i);
            if (rest.StartsWith("_xlfn.", StringComparison.OrdinalIgnoreCase))
            {
                rest = rest[6..];
            }

            int nameLen;
            if (rest.StartsWith("SUBTOTAL", StringComparison.OrdinalIgnoreCase))
            {
                nameLen = 8;
            }
            else if (rest.StartsWith("AGGREGATE", StringComparison.OrdinalIgnoreCase))
            {
                nameLen = 9;
            }
            else
            {
                continue;
            }

            ReadOnlySpan<char> after = rest[nameLen..];
            if (!after.IsEmpty && (char.IsLetterOrDigit(after[0]) || after[0] is '_' or '.'))
            {
                continue;
            }

            after = after.TrimStart();
            if (!after.IsEmpty && after[0] == '(')
            {
                return true;
            }
        }
        return false;
    }

    private static FormulaValue ComputeSumList(List<double> nums)
    {
        double s = 0.0;
        for (int i = 0; i < nums.Count; i++) s += nums[i];
        return FormulaValue.FromNumber(s);
    }

    private static FormulaValue ComputeProductList(List<double> nums)
    {
        if (nums.Count == 0) return FormulaValue.FromNumber(0.0);
        double p = 1.0;
        for (int i = 0; i < nums.Count; i++) p *= nums[i];
        return FormulaValue.FromNumber(p);
    }

    private static FormulaValue FnMRound(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        BinaryMath(ctx, sheet, args, static (n, m) =>
        {
            if (m == 0.0) return FormulaValue.FromNumber(0.0);
            if (n != 0.0 && Math.Sign(n) != Math.Sign(m)) return FormulaValue.FromError(FormulaValue.NumError);
            return FormulaValue.FromNumber(Math.Round(n / m, MidpointRounding.AwayFromZero) * m);
        });

    private static FormulaValue FnCeiling(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        BinaryMath(ctx, sheet, args, static (n, s) =>
        {
            if (s == 0.0) return FormulaValue.FromNumber(0.0);
            if (n > 0.0 && s < 0.0) return FormulaValue.FromError(FormulaValue.NumError);
            return FormulaValue.FromNumber(Math.Ceiling(n / s) * s);
        });

    private static FormulaValue FnCeilingPrecise(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue vNum = ctx.Eval(args[0], sheet);
        FormulaValue vSig = args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[1], sheet)
            : FormulaValue.FromNumber(1.0);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(vNum, vSig, static (nv, sv) =>
        {
            if (nv.IsError) return nv;
            if (sv.IsError) return sv;
            if (!nv.TryAsNumber(out double n) || !sv.TryAsNumber(out double s))
                return FormulaValue.FromError(FormulaValue.ValueError);
            double sig = Math.Abs(s);
            return sig == 0.0 ? FormulaValue.FromNumber(0.0) : FormulaValue.FromNumber(Math.Ceiling(n / sig) * sig);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnCeilingMath(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        EvalRoundingMathWithMode(ctx, sheet, args, isFloor: false);

    private static FormulaValue FnFloor(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        BinaryMath(ctx, sheet, args, static (n, s) =>
        {
            if (s == 0.0) return n == 0.0 ? FormulaValue.FromNumber(0.0) : FormulaValue.FromError(FormulaValue.DivZeroError);
            if ((n > 0.0 && s < 0.0) || (n < 0.0 && s > 0.0)) return FormulaValue.FromError(FormulaValue.NumError);
            return FormulaValue.FromNumber(Math.Floor(n / s) * s);
        });

    private static FormulaValue FnFloorPrecise(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue vNum = ctx.Eval(args[0], sheet);
        FormulaValue vSig = args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[1], sheet)
            : FormulaValue.FromNumber(1.0);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(vNum, vSig, static (nv, sv) =>
        {
            if (nv.IsError) return nv;
            if (sv.IsError) return sv;
            if (!nv.TryAsNumber(out double n) || !sv.TryAsNumber(out double s))
                return FormulaValue.FromError(FormulaValue.ValueError);
            double sig = Math.Abs(s);
            return sig == 0.0 ? FormulaValue.FromNumber(0.0) : FormulaValue.FromNumber(Math.Floor(n / sig) * sig);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnFloorMath(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        EvalRoundingMathWithMode(ctx, sheet, args, isFloor: true);

    private static FormulaValue EvalRoundingMathWithMode(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        bool isFloor)
    {
        if (args.Count is < 1 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue vNum = ctx.Eval(args[0], sheet);
        FormulaValue vSig = args.Count >= 2 && args[1] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[1], sheet)
            : FormulaValue.FromNumber(1.0);
        FormulaValue vMode = args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[2], sheet)
            : FormulaValue.FromNumber(0.0);

        bool anyArr = vNum.Kind == FormulaValueKind.Array ||
                      vSig.Kind == FormulaValueKind.Array ||
                      vMode.Kind == FormulaValueKind.Array;
        if (!anyArr)
        {
            return ApplyRoundingMathScalar(vNum, vSig, vMode, isFloor);
        }

        FormulaValue[,] nArr = vNum.AsArray();
        FormulaValue[,] sArr = vSig.AsArray();
        FormulaValue[,] mArr = vMode.AsArray();
        int rows = Math.Max(nArr.GetLength(0), Math.Max(sArr.GetLength(0), mArr.GetLength(0)));
        int cols = Math.Max(nArr.GetLength(1), Math.Max(sArr.GetLength(1), mArr.GetLength(1)));
        if ((long)rows * cols > ctx.Options.MaxArrayElements)
        {
            return FormulaValue.FromError(FormulaValue.CalcError);
        }

        var res = new FormulaValue[rows, cols];
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                FormulaValue nv = GetMatrixBroadcastCell(nArr, r, c);
                FormulaValue sv = GetMatrixBroadcastCell(sArr, r, c);
                FormulaValue mv = GetMatrixBroadcastCell(mArr, r, c);
                res[r, c] = ApplyRoundingMathScalar(nv, sv, mv, isFloor);
            }
        }

        return rows == 1 && cols == 1 ? res[0, 0] : FormulaValue.WrapArray(res);
    }

    private static FormulaValue ApplyRoundingMathScalar(FormulaValue nv, FormulaValue sv, FormulaValue mv, bool isFloor)
    {
        if (nv.IsError) return nv;
        if (sv.IsError) return sv;
        if (mv.IsError) return mv;
        if (!nv.TryAsNumber(out double n) || !sv.TryAsNumber(out double s) || !mv.TryAsNumber(out double mode))
        {
            return FormulaValue.FromError(FormulaValue.ValueError);
        }

        double sig = Math.Abs(s);
        if (sig == 0.0) return FormulaValue.FromNumber(0.0);
        double res = isFloor
            ? ((n < 0.0 && mode != 0.0) ? Math.Ceiling(n / sig) * sig : Math.Floor(n / sig) * sig)
            : ((n < 0.0 && mode != 0.0) ? Math.Floor(n / sig) * sig : Math.Ceiling(n / sig) * sig);
        return FormulaValue.FromNumber(res);
    }

    private static FormulaValue GetMatrixBroadcastCell(FormulaValue[,] arr, int r, int c)
    {
        int rows = arr.GetLength(0), cols = arr.GetLength(1);
        if (rows == 1 && cols == 1) return arr[0, 0];
        if (rows == 1) return c < cols ? arr[0, c] : FormulaValue.FromError(FormulaValue.NotAvailableError);
        if (cols == 1) return r < rows ? arr[r, 0] : FormulaValue.FromError(FormulaValue.NotAvailableError);
        return r < rows && c < cols ? arr[r, c] : FormulaValue.FromError(FormulaValue.NotAvailableError);
    }

    private static double RoundAwayToParity(double x, bool even)
    {
        if (x == 0.0) return even ? 0.0 : 1.0;
        double sign = x < 0.0 ? -1.0 : 1.0;
        double a = Math.Ceiling(Math.Abs(x));
        bool isEven = Math.Abs(a % 2.0) < 0.5;
        if (even != isEven) a += 1.0;
        return sign * a;
    }

    private static FormulaValue FnPower(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        BinaryMath(ctx, sheet, args, static (n, p) =>
        {
            if (n == 0.0 && p == 0.0) return FormulaValue.FromError(FormulaValue.NumError);
            if (n == 0.0 && p < 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);
            return FormulaValue.FromNumber(Math.Pow(n, p));
        });

    private static FormulaValue FnLog(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue vNum = ctx.Eval(args[0], sheet);
        FormulaValue vBase = args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[1], sheet)
            : FormulaValue.FromNumber(10.0);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(vNum, vBase, static (nv, bv) =>
        {
            if (nv.IsError) return nv;
            if (bv.IsError) return bv;
            if (!nv.TryAsNumber(out double n) || !bv.TryAsNumber(out double b))
                return FormulaValue.FromError(FormulaValue.ValueError);
            if (n <= 0.0 || b <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
            if (b == 1.0) return FormulaValue.FromError(FormulaValue.DivZeroError);
            return FormulaValue.FromNumber(Math.Log(n, b));
        }, ctx.Options.MaxArrayElements);
    }
}
