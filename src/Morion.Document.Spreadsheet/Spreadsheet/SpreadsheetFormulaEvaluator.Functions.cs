using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

public static partial class SpreadsheetFormulaEvaluator
{
    private static FrozenDictionary<string, FormulaFunction> BuildFunctionTable()
    {
        var map = new Dictionary<string, FormulaFunction>(StringComparer.OrdinalIgnoreCase)
        {
            ["SUM"] = FnSum,
            ["AVERAGE"] = FnAverage,
            ["MIN"] = FnMin,
            ["MAX"] = FnMax,
            ["COUNT"] = FnCount,
            ["COUNTA"] = FnCountA,
            ["ROUND"] = static (c, s, a) => FnRoundCore(c, s, a, 0),
            ["ROUNDUP"] = static (c, s, a) => FnRoundCore(c, s, a, 1),
            ["ROUNDDOWN"] = static (c, s, a) => FnRoundCore(c, s, a, -1),
            ["ABS"] = FnAbs
        };

        RegisterMathStatFunctions(map);
        RegisterTextDateFinFunctions(map);
        RegisterLookupEngDbFunctions(map);

        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    static partial void RegisterMathStatFunctions(Dictionary<string, FormulaFunction> map);
    static partial void RegisterTextDateFinFunctions(Dictionary<string, FormulaFunction> map);
    static partial void RegisterLookupEngDbFunctions(Dictionary<string, FormulaFunction> map);

    private static FormulaValue FnSum(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (AccumulateNumbers(ctx, sheet, args, out double sum, out _, out _, out _) is { } err) return err;
        return FormulaValue.FromNumber(sum);
    }

    private static FormulaValue FnAverage(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (AccumulateNumbers(ctx, sheet, args, out double sum, out _, out _, out int count) is { } err) return err;
        return count == 0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber(sum / count);
    }

    private static FormulaValue FnMin(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (AccumulateNumbers(ctx, sheet, args, out _, out double min, out _, out int count) is { } err) return err;
        return FormulaValue.FromNumber(count == 0 ? 0.0 : min);
    }

    private static FormulaValue FnMax(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (AccumulateNumbers(ctx, sheet, args, out _, out _, out double max, out int count) is { } err) return err;
        return FormulaValue.FromNumber(count == 0 ? 0.0 : max);
    }

    private static FormulaValue FnCount(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        int count = 0;
        for (int i = 0; i < args.Count; i++)
        {
            if (ctx.TryResolveReference(args[i], sheet, out FormulaReference reference, out string? refErr))
            {
                for (int a = 0; a < reference.Areas.Count; a++)
                {
                    FormulaArea area = reference.Areas[a];
                    for (int r = area.StartRow; r <= area.EndRow; r++)
                        for (int c = area.StartCol; c <= area.EndCol; c++)
                        {
                            FormulaValue cv = ctx.EvaluateCell(area.SheetName, r, c);
                            if (cv.Kind == FormulaValueKind.Array) cv = cv.AsScalar();
                            if (cv.Kind == FormulaValueKind.Number) count++;
                        }
                }
            }
            else if (refErr is not null)
            {
                return FormulaValue.FromError(refErr);
            }
            else
            {
                FormulaValue v = ctx.Eval(args[i], sheet);
                if (v.Kind == FormulaValueKind.Array && v.RawArray is { } arr)
                {
                    for (int r = 0; r < arr.GetLength(0); r++)
                        for (int c = 0; c < arr.GetLength(1); c++)
                            if (arr[r, c].Kind == FormulaValueKind.Number) count++;
                }
                else if (v.Kind == FormulaValueKind.Number ||
                         (args[i] is not FormulaCellReferenceExpression && v.Kind != FormulaValueKind.Empty && v.TryAsNumber(out _)))
                {
                    count++;
                }
            }
        }
        return FormulaValue.FromNumber(count);
    }

    private static FormulaValue FnCountA(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        int count = 0;
        for (int i = 0; i < args.Count; i++)
        {
            if (ctx.TryResolveReference(args[i], sheet, out FormulaReference reference, out string? refErr))
            {
                for (int a = 0; a < reference.Areas.Count; a++)
                {
                    FormulaArea area = reference.Areas[a];
                    for (int r = area.StartRow; r <= area.EndRow; r++)
                        for (int c = area.StartCol; c <= area.EndCol; c++)
                        {
                            FormulaValue cv = ctx.EvaluateCell(area.SheetName, r, c);
                            if (cv.Kind == FormulaValueKind.Array) cv = cv.AsScalar();
                            if (cv.Kind != FormulaValueKind.Empty) count++;
                        }
                }
            }
            else if (refErr is not null)
            {
                return FormulaValue.FromError(refErr);
            }
            else
            {
                FormulaValue v = ctx.Eval(args[i], sheet);
                if (v.Kind == FormulaValueKind.Array && v.RawArray is { } arr)
                {
                    for (int r = 0; r < arr.GetLength(0); r++)
                        for (int c = 0; c < arr.GetLength(1); c++)
                            if (arr[r, c].Kind != FormulaValueKind.Empty) count++;
                }
                else if (v.Kind != FormulaValueKind.Empty)
                {
                    count++;
                }
            }
        }
        return FormulaValue.FromNumber(count);
    }

    private static FormulaValue FnRoundCore(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, int mode)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue vNum = ctx.Eval(args[0], sheet);
        FormulaValue vDig = ctx.Eval(args[1], sheet);
        if (vNum.Kind != FormulaValueKind.Array && vDig.Kind != FormulaValueKind.Array)
        {
            return ApplyRoundScalar(vNum, vDig, mode);
        }

        Func<FormulaValue, FormulaValue, FormulaValue> roundOp = mode switch
        {
            1 => static (nv, dv) => ApplyRoundScalar(nv, dv, 1),
            -1 => static (nv, dv) => ApplyRoundScalar(nv, dv, -1),
            _ => static (nv, dv) => ApplyRoundScalar(nv, dv, 0)
        };
        return BroadcastBinary(vNum, vDig, roundOp, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue ApplyRoundScalar(FormulaValue nv, FormulaValue dv, int mode)
    {
        if (nv.IsError) return nv;
        if (dv.IsError) return dv;
        if (!nv.TryAsNumber(out double num) || !dv.TryAsNumber(out double digD))
            return FormulaValue.FromError(FormulaValue.ValueError);

        return RoundDoubleCore(num, digD, mode);
    }

    internal static FormulaValue RoundDoubleCore(double num, double digD, int mode)
    {
        if (!double.IsFinite(num) || !double.IsFinite(digD))
        {
            return FormulaValue.FromError(FormulaValue.NumError);
        }

        if (num == 0.0)
        {
            return FormulaValue.FromNumber(0.0);
        }

        double digTrunc = Math.Truncate(digD);
        if (digTrunc >= 0.0)
        {
            if (Math.Abs(num) >= 4_503_599_627_370_496.0 || digTrunc > 325.0)
            {
                return FormulaValue.FromNumber(num);
            }
        }
        else if (digTrunc <= -309.0)
        {
            return mode == 1
                ? FormulaValue.FromError(FormulaValue.NumError)
                : FormulaValue.FromNumber(0.0);
        }

        int digits = (int)digTrunc;
        Span<char> g15Buf = stackalloc char[32];
        if (digits is >= -14 and <= 14 && Math.Abs(num) < 1e14 &&
            num.TryFormat(g15Buf, out int g15Len, "G15", CultureInfo.InvariantCulture) &&
            decimal.TryParse(g15Buf[..g15Len], NumberStyles.Float, CultureInfo.InvariantCulture, out decimal dec))
        {
            decimal decFactor = Pow10Decimal(Math.Abs(digits));
            decimal decScaled = digits >= 0 ? dec * decFactor : dec / decFactor;
            decimal decRounded = mode switch
            {
                1 => decScaled >= 0m ? decimal.Ceiling(decScaled) : decimal.Floor(decScaled),
                -1 => decimal.Truncate(decScaled),
                _ => decimal.Round(decScaled, 0, MidpointRounding.AwayFromZero)
            };
            decimal result = digits >= 0 ? decRounded / decFactor : decRounded * decFactor;
            return FormulaValue.FromNumber((double)result);
        }

        if (digits >= 0)
        {
            if (digits <= 308)
            {
                double factor = Math.Pow(10.0, digits);
                double scaled = num * factor;
                if (!double.IsFinite(scaled))
                {
                    return FormulaValue.FromNumber(num);
                }

                double rounded = ApplyRoundingMode(scaled, mode);
                return FormulaValue.FromNumber(rounded / factor);
            }

            const double f1 = 1e160;
            double f2 = Math.Pow(10.0, digits - 160);
            double scaled2 = (num * f1) * f2;
            if (!double.IsFinite(scaled2))
            {
                return FormulaValue.FromNumber(num);
            }

            double rounded2 = ApplyRoundingMode(scaled2, mode);
            return FormulaValue.FromNumber((rounded2 / f2) / f1);
        }

        double scale = Math.Pow(10.0, -digits);
        double negScaled = num / scale;
        double negRounded = ApplyRoundingMode(negScaled, mode);
        return FormulaValue.FromNumber(negRounded * scale);
    }

    private static double ApplyRoundingMode(double scaled, int mode) => mode switch
    {
        1 => scaled >= 0.0 ? Math.Ceiling(scaled) : Math.Floor(scaled),
        -1 => Math.Truncate(scaled),
        _ => Math.Round(scaled, MidpointRounding.AwayFromZero)
    };

    private static decimal Pow10Decimal(int exp)
    {
        decimal result = 1m;
        for (int i = 0; i < exp; i++) result *= 10m;
        return result;
    }

    private static FormulaValue FnAbs(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet);
        return BroadcastUnary(v, static item =>
        {
            if (item.IsError) return item;
            return item.TryAsNumber(out double n)
                ? FormulaValue.FromNumber(Math.Abs(n))
                : FormulaValue.FromError(FormulaValue.ValueError);
        }, ctx.Options.MaxArrayElements);
    }

    internal static bool TryResolveVector(
        EvalContext ctx,
        FormulaExpression expr,
        string defaultSheet,
        out List<FormulaValue>? values,
        out FormulaValue? error)
    {
        values = null;
        error = null;
        if (!To2DArray(ctx, expr, defaultSheet, out FormulaValue[,]? mat, out error))
        {
            return false;
        }

        int rows = mat!.GetLength(0);
        int cols = mat.GetLength(1);
        if (rows > 1 && cols > 1)
        {
            error = FormulaValue.FromError(FormulaValue.NotAvailableError);
            return false;
        }

        values = new List<FormulaValue>(rows * cols);
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                values.Add(mat[r, c]);
        return true;
    }
}
