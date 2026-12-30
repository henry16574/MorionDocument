using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Excel matrix algebra (<c>MDETERM</c>, <c>MINVERSE</c>, <c>MMULT</c>, <c>MUNIT</c>),
/// dynamic sequence (<c>SEQUENCE</c>), and deterministic PRNG (<c>RAND</c>, <c>RANDBETWEEN</c>, <c>RANDARRAY</c>) functions.
/// </summary>
internal static class FormulaMatrixAndSeqFunctions
{
    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["MDETERM"] = FnMDeterm;
        map["MINVERSE"] = FnMInverse;
        map["MMULT"] = FnMMult;
        map["MUNIT"] = FnMUnit;
        map["SEQUENCE"] = FnSequence;
        map["RAND"] = FnRand;
        map["RANDBETWEEN"] = FnRandBetween;
        map["RANDARRAY"] = FnRandArray;
    }

    private static bool TryExtractNumericMatrix(
        EvalContext ctx,
        FormulaExpression expr,
        string sheet,
        out double[,]? matrix,
        out FormulaValue? error)
    {
        matrix = null;
        error = null;
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, expr, sheet, out FormulaValue[,]? raw, out error))
            return false;

        int rows = raw!.GetLength(0);
        int cols = raw.GetLength(1);
        var m = new double[rows, cols];
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                FormulaValue v = raw[r, c];
                if (v.IsError) { error = v; return false; }
                if (v.Kind != FormulaValueKind.Number)
                {
                    error = FormulaValue.FromError(FormulaValue.ValueError);
                    return false;
                }
                m[r, c] = v.NumberValue;
            }
        }
        matrix = m;
        return true;
    }

    private static FormulaValue FnMDeterm(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryExtractNumericMatrix(ctx, args[0], sheet, out double[,]? m, out FormulaValue? err)) return err!.Value;
        int n = m!.GetLength(0);
        if (n != m.GetLength(1)) return FormulaValue.FromError(FormulaValue.ValueError);

        var a = (double[,])m.Clone();
        var rowExp = new int[n];
        for (int r = 0; r < n; r++)
        {
            double maxAbs = 0.0;
            for (int c = 0; c < n; c++)
            {
                double v = Math.Abs(a[r, c]);
                if (!double.IsFinite(v)) return FormulaValue.FromError(FormulaValue.NumError);
                if (v > maxAbs) maxAbs = v;
            }
            if (maxAbs == 0.0) return FormulaValue.FromNumber(0.0);
            int exp = Math.ILogB(maxAbs);
            rowExp[r] = exp;
            if (exp != 0)
                for (int c = 0; c < n; c++) a[r, c] = Math.ScaleB(a[r, c], -exp);
        }

        var colExp = new int[n];
        for (int c = 0; c < n; c++)
        {
            double maxAbs = 0.0;
            for (int r = 0; r < n; r++)
            {
                double v = Math.Abs(a[r, c]);
                if (v > maxAbs) maxAbs = v;
            }
            if (maxAbs == 0.0) return FormulaValue.FromNumber(0.0);
            int exp = Math.ILogB(maxAbs);
            colExp[c] = exp;
            if (exp != 0)
                for (int r = 0; r < n; r++) a[r, c] = Math.ScaleB(a[r, c], -exp);
        }

        const double pivotTol = 1e-14;
        double det = 1.0;
        int detExp = 0;
        for (int k = 0; k < n; k++)
        {
            int pivotRow = k;
            double maxVal = Math.Abs(a[k, k]);
            for (int r = k + 1; r < n; r++)
            {
                double cand = Math.Abs(a[r, k]);
                if (cand > maxVal) { maxVal = cand; pivotRow = r; }
            }

            if (maxVal <= pivotTol) return FormulaValue.FromNumber(0.0);
            if (pivotRow != k)
            {
                det = -det;
                for (int c = k; c < n; c++) (a[k, c], a[pivotRow, c]) = (a[pivotRow, c], a[k, c]);
            }

            double pivot = a[k, k];
            det *= pivot;
            double absDet = Math.Abs(det);
            if (absDet > 1e100 || (absDet > 0.0 && absDet < 1e-100))
            {
                int normExp = Math.ILogB(absDet);
                det = Math.ScaleB(det, -normExp);
                detExp += normExp;
            }

            for (int r = k + 1; r < n; r++)
            {
                double factor = a[r, k] / pivot;
                for (int c = k + 1; c < n; c++) a[r, c] -= factor * a[k, c];
            }
        }

        for (int i = 0; i < n; i++) detExp += rowExp[i] + colExp[i];
        return FormulaValue.FromNumber(Math.ScaleB(det, detExp));
    }

    private static FormulaValue FnMInverse(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryExtractNumericMatrix(ctx, args[0], sheet, out double[,]? m, out FormulaValue? err)) return err!.Value;
        int n = m!.GetLength(0);
        if (n != m.GetLength(1)) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!InvertMatrix(m, out double[,]? inv) || inv is null)
            return FormulaValue.FromError(FormulaValue.NumError);

        return WrapDoubleMatrix(inv);
    }

    internal static bool InvertMatrix(double[,] src, out double[,]? inv)
    {
        int n = src.GetLength(0);
        var aug = new double[n, 2 * n];
        var rowExp = new int[n];
        for (int r = 0; r < n; r++)
        {
            double maxAbs = 0.0;
            for (int c = 0; c < n; c++)
            {
                double val = src[r, c];
                if (!double.IsFinite(val)) { inv = null; return false; }
                aug[r, c] = val;
                double aVal = Math.Abs(val);
                if (aVal > maxAbs) maxAbs = aVal;
            }
            if (maxAbs == 0.0) { inv = null; return false; }
            int exp = Math.ILogB(maxAbs);
            rowExp[r] = exp;
            if (exp != 0)
                for (int c = 0; c < n; c++) aug[r, c] = Math.ScaleB(aug[r, c], -exp);
            aug[r, n + r] = 1.0;
        }

        var colExp = new int[n];
        for (int c = 0; c < n; c++)
        {
            double maxAbs = 0.0;
            for (int r = 0; r < n; r++)
            {
                double aVal = Math.Abs(aug[r, c]);
                if (aVal > maxAbs) maxAbs = aVal;
            }
            if (maxAbs == 0.0) { inv = null; return false; }
            int exp = Math.ILogB(maxAbs);
            colExp[c] = exp;
            if (exp != 0)
                for (int r = 0; r < n; r++) aug[r, c] = Math.ScaleB(aug[r, c], -exp);
        }

        const double pivotTol = 1e-13;
        for (int k = 0; k < n; k++)
        {
            int pivotRow = k;
            double maxVal = Math.Abs(aug[k, k]);
            for (int r = k + 1; r < n; r++)
            {
                double cand = Math.Abs(aug[r, k]);
                if (cand > maxVal) { maxVal = cand; pivotRow = r; }
            }

            if (maxVal <= pivotTol) { inv = null; return false; }
            if (pivotRow != k)
            {
                for (int c = 0; c < 2 * n; c++) (aug[k, c], aug[pivotRow, c]) = (aug[pivotRow, c], aug[k, c]);
            }

            double pivot = aug[k, k];
            for (int c = 0; c < 2 * n; c++) aug[k, c] /= pivot;

            for (int r = 0; r < n; r++)
            {
                if (r == k) continue;
                double factor = aug[r, k];
                if (factor == 0.0) continue;
                for (int c = 0; c < 2 * n; c++) aug[r, c] -= factor * aug[k, c];
            }
        }

        inv = new double[n, n];
        for (int r = 0; r < n; r++)
        {
            for (int c = 0; c < n; c++)
            {
                double val = Math.ScaleB(aug[r, n + c], -(colExp[r] + rowExp[c]));
                if (!double.IsFinite(val)) { inv = null; return false; }
                inv[r, c] = val;
            }
        }
        return true;
    }

    private static FormulaValue FnMMult(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryExtractNumericMatrix(ctx, args[0], sheet, out double[,]? a, out FormulaValue? err)) return err!.Value;
        if (!TryExtractNumericMatrix(ctx, args[1], sheet, out double[,]? b, out err)) return err!.Value;

        int m = a!.GetLength(0);
        int k = a.GetLength(1);
        int kb = b!.GetLength(0);
        int n = b.GetLength(1);
        if (k != kb) return FormulaValue.FromError(FormulaValue.ValueError);
        if ((long)m * n > ctx.Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);

        var res = new FormulaValue[m, n];
        for (int r = 0; r < m; r++)
        {
            for (int c = 0; c < n; c++)
            {
                double sum = 0.0;
                for (int i = 0; i < k; i++) sum += a[r, i] * b[i, c];
                res[r, c] = FormulaValue.FromNumber(sum);
            }
        }
        return m == 1 && n == 1 ? res[0, 0] : FormulaValue.WrapArray(res);
    }

    private static FormulaValue FnMUnit(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double dd, out FormulaValue? err)) return err!.Value;
        int dim = (int)Math.Truncate(dd);
        if (dim <= 0) return FormulaValue.FromError(FormulaValue.ValueError);
        if ((long)dim * dim > ctx.Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);

        var res = new FormulaValue[dim, dim];
        for (int r = 0; r < dim; r++)
            for (int c = 0; c < dim; c++)
                res[r, c] = FormulaValue.FromNumber(r == c ? 1.0 : 0.0);
        return dim == 1 ? res[0, 0] : FormulaValue.WrapArray(res);
    }

    private static FormulaValue FnSequence(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double rowsD, out FormulaValue? err)) return err!.Value;
        int rows = (int)Math.Truncate(rowsD);

        int cols = 1;
        if (args.Count >= 2 && args[1] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double colsD, out err)) return err!.Value;
            cols = (int)Math.Truncate(colsD);
        }

        double start = 1.0;
        if (args.Count >= 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out start, out err)) return err!.Value;
        }

        double step = 1.0;
        if (args.Count == 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[3], out step, out err)) return err!.Value;
        }

        if (rows < 1 || cols < 1) return FormulaValue.FromError(FormulaValue.CalcError);
        if ((long)rows * cols > ctx.Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);

        var res = new FormulaValue[rows, cols];
        long idx = 0;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                res[r, c] = FormulaValue.FromNumber(start + (idx++) * step);
        return rows == 1 && cols == 1 ? res[0, 0] : FormulaValue.WrapArray(res);
    }

    private static FormulaValue FnRand(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        args.Count == 0
            ? FormulaValue.FromNumber(ctx.NextDouble())
            : FormulaValue.FromError(FormulaValue.ValueError);

    private static FormulaValue FnRandBetween(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double b, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double t, out err)) return err!.Value;
        double lo = Math.Ceiling(b);
        double hi = Math.Floor(t);
        if (lo > hi) return FormulaValue.FromError(FormulaValue.NumError);
        double val = lo + Math.Floor(ctx.NextDouble() * (hi - lo + 1.0));
        return FormulaValue.FromNumber(Math.Min(val, hi));
    }

    private static FormulaValue FnRandArray(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count > 5) return FormulaValue.FromError(FormulaValue.ValueError);

        int rows = 1, cols = 1;
        double min = 0.0, max = 1.0;
        bool whole = false;

        if (args.Count >= 1 && args[0] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double rd, out FormulaValue? err)) return err!.Value;
            rows = (int)Math.Truncate(rd);
        }
        if (args.Count >= 2 && args[1] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double cd, out FormulaValue? err)) return err!.Value;
            cols = (int)Math.Truncate(cd);
        }
        if (args.Count >= 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out min, out FormulaValue? err)) return err!.Value;
        }
        if (args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[3], out max, out FormulaValue? err)) return err!.Value;
        }
        if (args.Count == 5 && args[4] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[4], out whole, out FormulaValue? err)) return err!.Value;
        }

        if (rows < 1 || cols < 1 || min > max) return FormulaValue.FromError(FormulaValue.ValueError);
        if (whole && (min != Math.Truncate(min) || max != Math.Truncate(max)))
            return FormulaValue.FromError(FormulaValue.ValueError);
        if ((long)rows * cols > ctx.Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);

        var res = new FormulaValue[rows, cols];
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                double u = ctx.NextDouble();
                double v = whole
                    ? Math.Min(min + Math.Floor(u * (max - min + 1.0)), max)
                    : min + u * (max - min);
                res[r, c] = FormulaValue.FromNumber(v);
            }
        }
        return rows == 1 && cols == 1 ? res[0, 0] : FormulaValue.WrapArray(res);
    }

    private static FormulaValue WrapDoubleMatrix(double[,] m)
    {
        int rows = m.GetLength(0);
        int cols = m.GetLength(1);
        var res = new FormulaValue[rows, cols];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                res[r, c] = FormulaValue.FromNumber(m[r, c]);
        return rows == 1 && cols == 1 ? res[0, 0] : FormulaValue.WrapArray(res);
    }
}
