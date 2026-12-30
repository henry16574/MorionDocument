using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Excel correlation, covariance, linear/exponential regression (<c>LINEST</c>, <c>LOGEST</c>, <c>TREND</c>, <c>GROWTH</c>),
/// and Fisher transform functions.
/// </summary>
internal static class FormulaRegressionFunctions
{
    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["CORREL"] = FnCorrel;
        map["PEARSON"] = FnCorrel;
        map["COVAR"] = static (c, s, a) => FnCovariance(c, s, a, sample: false);
        map["COVARIANCE.P"] = static (c, s, a) => FnCovariance(c, s, a, sample: false);
        map["COVARIANCE.S"] = static (c, s, a) => FnCovariance(c, s, a, sample: true);
        map["SLOPE"] = static (c, s, a) => FnSimpleLinearStat(c, s, a, 0);
        map["INTERCEPT"] = static (c, s, a) => FnSimpleLinearStat(c, s, a, 1);
        map["RSQ"] = static (c, s, a) => FnSimpleLinearStat(c, s, a, 2);
        map["STEYX"] = static (c, s, a) => FnSimpleLinearStat(c, s, a, 3);
        map["FORECAST"] = FnForecastLinear;
        map["FORECAST.LINEAR"] = FnForecastLinear;
        map["TREND"] = static (c, s, a) => FnTrendOrGrowth(c, s, a, exponential: false);
        map["GROWTH"] = static (c, s, a) => FnTrendOrGrowth(c, s, a, exponential: true);
        map["LINEST"] = static (c, s, a) => FnLinestOrLogest(c, s, a, exponential: false);
        map["LOGEST"] = static (c, s, a) => FnLinestOrLogest(c, s, a, exponential: true);
        map["FISHER"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x =>
            x is <= -1.0 or >= 1.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(0.5 * Math.Log((1.0 + x) / (1.0 - x))));
        map["FISHERINV"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static y => FormulaValue.FromNumber(Math.Tanh(y)));
    }

    internal static bool TryCollectPairs(
        EvalContext ctx,
        string sheet,
        FormulaExpression firstExpr,
        FormulaExpression secondExpr,
        out List<double> first,
        out List<double> second,
        out FormulaValue? error)
    {
        first = new List<double>();
        second = new List<double>();
        error = null;

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, firstExpr, sheet, out FormulaValue[,]? a1, out error)) return false;
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, secondExpr, sheet, out FormulaValue[,]? a2, out error)) return false;

        int len1 = a1!.GetLength(0) * a1.GetLength(1);
        int len2 = a2!.GetLength(0) * a2.GetLength(1);
        if (len1 != len2)
        {
            error = FormulaValue.FromError(FormulaValue.NotAvailableError);
            return false;
        }

        int c1 = a1.GetLength(1);
        int c2 = a2.GetLength(1);
        for (int i = 0; i < len1; i++)
        {
            FormulaValue v1 = a1[i / c1, i % c1];
            FormulaValue v2 = a2[i / c2, i % c2];
            if (v1.IsError) { error = v1; return false; }
            if (v2.IsError) { error = v2; return false; }
            if (v1.Kind == FormulaValueKind.Number && v2.Kind == FormulaValueKind.Number)
            {
                first.Add(v1.NumberValue);
                second.Add(v2.NumberValue);
            }
        }
        return true;
    }

    private static void ComputePairMoments(List<double> y, List<double> x, out double mx, out double my, out double sxx, out double syy, out double sxy)
    {
        int n = x.Count;
        mx = 0.0; my = 0.0;
        for (int i = 0; i < n; i++) { mx += x[i]; my += y[i]; }
        mx /= n; my /= n;
        sxx = 0.0; syy = 0.0; sxy = 0.0;
        for (int i = 0; i < n; i++)
        {
            double dx = x[i] - mx;
            double dy = y[i] - my;
            sxx += dx * dx;
            syy += dy * dy;
            sxy += dx * dy;
        }
    }

    private static FormulaValue FnCorrel(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryCollectPairs(ctx, sheet, args[0], args[1], out List<double> a, out List<double> b, out FormulaValue? err)) return err!.Value;
        if (a.Count < 2) return FormulaValue.FromError(FormulaValue.DivZeroError);
        ComputePairMoments(a, b, out _, out _, out double sbb, out double saa, out double sab);
        double denom = Math.Sqrt(saa * sbb);
        return denom == 0.0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber(sab / denom);
    }

    private static FormulaValue FnCovariance(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool sample)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryCollectPairs(ctx, sheet, args[0], args[1], out List<double> a, out List<double> b, out FormulaValue? err)) return err!.Value;
        int denom = sample ? a.Count - 1 : a.Count;
        if (denom <= 0) return FormulaValue.FromError(FormulaValue.DivZeroError);
        ComputePairMoments(a, b, out _, out _, out _, out _, out double sab);
        return FormulaValue.FromNumber(sab / denom);
    }

    private static FormulaValue FnSimpleLinearStat(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, int kind)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryCollectPairs(ctx, sheet, args[0], args[1], out List<double> y, out List<double> x, out FormulaValue? err)) return err!.Value;
        int n = x.Count;
        if (n < 2) return FormulaValue.FromError(FormulaValue.DivZeroError);
        ComputePairMoments(y, x, out double mx, out double my, out double sxx, out double syy, out double sxy);
        if (sxx == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);

        double slope = sxy / sxx;
        return kind switch
        {
            0 => FormulaValue.FromNumber(slope),
            1 => FormulaValue.FromNumber(my - slope * mx),
            2 => syy == 0.0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber((sxy * sxy) / (sxx * syy)),
            _ => n < 3
                ? FormulaValue.FromError(FormulaValue.DivZeroError)
                : FormulaValue.FromNumber(Math.Sqrt(Math.Max(0.0, syy - (sxy * sxy) / sxx) / (n - 2)))
        };
    }

    private static FormulaValue FnForecastLinear(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue xVal = ctx.Eval(args[0], sheet);
        if (!TryCollectPairs(ctx, sheet, args[1], args[2], out List<double> y, out List<double> x, out FormulaValue? err)) return err!.Value;
        if (x.Count < 2) return FormulaValue.FromError(FormulaValue.DivZeroError);
        ComputePairMoments(y, x, out double mx, out double my, out double sxx, out _, out double sxy);
        if (sxx == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);

        double slope = sxy / sxx;
        double intercept = my - slope * mx;
        return SpreadsheetFormulaEvaluator.BroadcastUnary(xVal, item =>
        {
            if (item.IsError) return item;
            return item.TryAsNumber(out double xv)
                ? FormulaValue.FromNumber(intercept + slope * xv)
                : FormulaValue.FromError(FormulaValue.ValueError);
        }, ctx.Options.MaxArrayElements);
    }

    private sealed record OlsFit(
        double[] Slopes,
        double Intercept,
        double[] SlopeErrors,
        double InterceptError,
        double RSquared,
        double StdErrorY,
        double FStat,
        int Df,
        double SsReg,
        double SsResid,
        bool IncludeConst,
        bool RowOriented);

    private static bool TryExtractNumericGrid(
        EvalContext ctx,
        FormulaExpression expr,
        string sheet,
        out double[,]? grid,
        out FormulaValue? error)
    {
        grid = null;
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, expr, sheet, out FormulaValue[,]? mat, out error)) return false;
        int rows = mat!.GetLength(0);
        int cols = mat.GetLength(1);
        var res = new double[rows, cols];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                FormulaValue v = mat[r, c];
                if (v.IsError) { error = v; return false; }
                if (v.Kind != FormulaValueKind.Number) { error = FormulaValue.FromError(FormulaValue.ValueError); return false; }
                res[r, c] = v.NumberValue;
            }
        grid = res;
        return true;
    }

    private static bool TryFitOls(
        EvalContext ctx,
        string sheet,
        FormulaExpression yExpr,
        FormulaExpression? xExpr,
        bool includeConst,
        bool logY,
        out OlsFit? fit,
        out FormulaValue? error)
    {
        fit = null;
        if (!TryExtractNumericGrid(ctx, yExpr, sheet, out double[,]? yGrid, out error)) return false;
        int rY = yGrid!.GetLength(0);
        int cY = yGrid.GetLength(1);
        bool rowOriented = rY == 1 && cY > 1;

        double[] yVec;
        double[,] xMat; // n x k
        int n;
        int k;

        if (rY > 1 && cY > 1)
        {
            n = rY * cY;
            k = 1;
            yVec = new double[n];
            xMat = new double[n, 1];
            double[,]? xGrid = null;
            if (xExpr is not null && xExpr is not FormulaOmittedArgumentExpression)
            {
                if (!TryExtractNumericGrid(ctx, xExpr, sheet, out xGrid, out error)) return false;
                if (xGrid!.GetLength(0) != rY || xGrid.GetLength(1) != cY)
                {
                    error = FormulaValue.FromError(FormulaValue.RefError);
                    return false;
                }
            }
            for (int i = 0; i < n; i++)
            {
                yVec[i] = yGrid[i / cY, i % cY];
                xMat[i, 0] = xGrid is null ? i + 1 : xGrid[i / cY, i % cY];
            }
        }
        else
        {
            n = rowOriented ? cY : rY;
            yVec = new double[n];
            for (int i = 0; i < n; i++) yVec[i] = rowOriented ? yGrid[0, i] : yGrid[i, 0];

            if (xExpr is null || xExpr is FormulaOmittedArgumentExpression)
            {
                k = 1;
                xMat = new double[n, 1];
                for (int i = 0; i < n; i++) xMat[i, 0] = i + 1;
            }
            else
            {
                if (!TryExtractNumericGrid(ctx, xExpr, sheet, out double[,]? xGrid, out error)) return false;
                int rX = xGrid!.GetLength(0);
                int cX = xGrid.GetLength(1);
                if (rowOriented)
                {
                    if (cX != n) { error = FormulaValue.FromError(FormulaValue.RefError); return false; }
                    k = rX;
                    xMat = new double[n, k];
                    for (int i = 0; i < n; i++)
                        for (int j = 0; j < k; j++) xMat[i, j] = xGrid[j, i];
                }
                else
                {
                    if (rX != n) { error = FormulaValue.FromError(FormulaValue.RefError); return false; }
                    k = cX;
                    xMat = new double[n, k];
                    for (int i = 0; i < n; i++)
                        for (int j = 0; j < k; j++) xMat[i, j] = xGrid[i, j];
                }
            }
        }

        if (logY)
        {
            for (int i = 0; i < n; i++)
            {
                if (yVec[i] <= 0.0) { error = FormulaValue.FromError(FormulaValue.NumError); return false; }
                yVec[i] = Math.Log(yVec[i]);
            }
        }

        int p = includeConst ? k + 1 : k;
        if (n < p)
        {
            error = FormulaValue.FromError(FormulaValue.NumError);
            return false;
        }

        double yMean = 0.0;
        for (int i = 0; i < n; i++) yMean += yVec[i];
        yMean /= n;

        var xMean = includeConst ? new double[k] : null;
        if (xMean is not null)
        {
            for (int j = 0; j < k; j++)
            {
                double s = 0.0;
                for (int i = 0; i < n; i++) s += xMat[i, j];
                xMean[j] = s / n;
            }
        }

        // Build centered (when includeConst) and column-normalized design matrix for Householder QR.
        var aMat = new double[n, k];
        var rhs = new double[n];
        var colScale = new double[k];
        for (int i = 0; i < n; i++) rhs[i] = includeConst ? (yVec[i] - yMean) : yVec[i];
        for (int j = 0; j < k; j++)
        {
            double meanJ = xMean is not null ? xMean[j] : 0.0;
            double normSq = 0.0;
            for (int i = 0; i < n; i++)
            {
                double v = xMat[i, j] - meanJ;
                aMat[i, j] = v;
                normSq += v * v;
            }
            double scale = Math.Sqrt(normSq);
            if (scale == 0.0 || !double.IsFinite(scale))
            {
                error = FormulaValue.FromError(FormulaValue.NumError);
                return false;
            }
            colScale[j] = scale;
            double invScale = 1.0 / scale;
            for (int i = 0; i < n; i++) aMat[i, j] *= invScale;
        }

        // Householder QR decomposition on aMat (n x k) and rhs (n).
        for (int j = 0; j < k; j++)
        {
            double tailSq = 0.0;
            for (int i = j + 1; i < n; i++) tailSq += aMat[i, j] * aMat[i, j];
            double diag = aMat[j, j];
            double norm = Math.Sqrt((diag * diag) + tailSq);
            if (norm == 0.0)
            {
                error = FormulaValue.FromError(FormulaValue.NumError);
                return false;
            }

            double alpha = diag >= 0.0 ? -norm : norm;
            double v0 = diag - alpha;
            double vNormSq = (v0 * v0) + tailSq;
            if (vNormSq == 0.0) continue;

            double betaH = 2.0 / vNormSq;
            aMat[j, j] = alpha;

            for (int c = j + 1; c < k; c++)
            {
                double dot = v0 * aMat[j, c];
                for (int i = j + 1; i < n; i++) dot += aMat[i, j] * aMat[i, c];
                double factor = betaH * dot;
                aMat[j, c] -= factor * v0;
                for (int i = j + 1; i < n; i++) aMat[i, c] -= factor * aMat[i, j];
            }

            double rhsDot = v0 * rhs[j];
            for (int i = j + 1; i < n; i++) rhsDot += aMat[i, j] * rhs[i];
            double rhsFactor = betaH * rhsDot;
            rhs[j] -= rhsFactor * v0;
            for (int i = j + 1; i < n; i++) rhs[i] -= rhsFactor * aMat[i, j];
        }

        // Check numerical rank on normalized R diagonal.
        for (int j = 0; j < k; j++)
        {
            if (Math.Abs(aMat[j, j]) <= 1e-12 || !double.IsFinite(aMat[j, j]))
            {
                error = FormulaValue.FromError(FormulaValue.NumError);
                return false;
            }
        }

        // Back-substitute R * gamma = rhs[0..k-1].
        var gamma = new double[k];
        for (int j = k - 1; j >= 0; j--)
        {
            double s = rhs[j];
            for (int c = j + 1; c < k; c++) s -= aMat[j, c] * gamma[c];
            gamma[j] = s / aMat[j, j];
        }

        // Invert upper-triangular R for coefficient covariance factors.
        var rInv = new double[k, k];
        for (int col = 0; col < k; col++)
        {
            rInv[col, col] = 1.0 / aMat[col, col];
            for (int row = col - 1; row >= 0; row--)
            {
                double s = 0.0;
                for (int m = row + 1; m <= col; m++) s += aMat[row, m] * rInv[m, col];
                rInv[row, col] = -s / aMat[row, row];
            }
        }

        var slopes = new double[k];
        for (int j = 0; j < k; j++) slopes[j] = gamma[j] / colScale[j];

        double intercept = 0.0;
        if (xMean is not null)
        {
            intercept = yMean;
            for (int j = 0; j < k; j++) intercept -= slopes[j] * xMean[j];
        }

        double ssResid = 0.0, ssTotal = 0.0;
        for (int i = 0; i < n; i++)
        {
            double yHat = xMean is not null ? yMean : 0.0;
            for (int j = 0; j < k; j++)
                yHat += slopes[j] * (xMean is not null ? (xMat[i, j] - xMean[j]) : xMat[i, j]);
            double resid = yVec[i] - yHat;
            ssResid += resid * resid;
            double dev = includeConst ? (yVec[i] - yMean) : yVec[i];
            ssTotal += dev * dev;
        }

        double ssReg = Math.Max(0.0, ssTotal - ssResid);
        double r2 = ssTotal == 0.0 ? 1.0 : ssReg / ssTotal;
        int df = n - p;
        double mse = df > 0 ? ssResid / df : double.NaN;
        double seY = df > 0 ? Math.Sqrt(Math.Max(0.0, mse)) : double.NaN;
        double fStat = (df > 0 && k > 0 && ssResid > 0.0) ? (ssReg / k) / mse : double.NaN;

        var seSlopes = new double[k];
        for (int j = 0; j < k; j++)
        {
            if (df > 0)
            {
                double rowNormSq = 0.0;
                for (int m = j; m < k; m++) rowNormSq += rInv[j, m] * rInv[j, m];
                double varFactor = rowNormSq / (colScale[j] * colScale[j]);
                seSlopes[j] = Math.Sqrt(Math.Max(0.0, mse * varFactor));
            }
            else
            {
                seSlopes[j] = double.NaN;
            }
        }

        double seIntercept = double.NaN;
        if (xMean is not null && df > 0)
        {
            double quadForm = 0.0;
            for (int m = 0; m < k; m++)
            {
                double wm = 0.0;
                for (int j = 0; j <= m; j++) wm += (xMean[j] / colScale[j]) * rInv[j, m];
                quadForm += wm * wm;
            }
            seIntercept = Math.Sqrt(Math.Max(0.0, mse * ((1.0 / n) + quadForm)));
        }

        fit = new OlsFit(slopes, intercept, seSlopes, seIntercept, r2, seY, fStat, df, ssReg, ssResid, includeConst, rowOriented);
        return true;
    }

    private static FormulaValue FnLinestOrLogest(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool exponential)
    {
        if (args.Count is < 1 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaExpression? xExpr = args.Count >= 2 ? args[1] : null;
        bool includeConst = true;
        if (args.Count >= 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[2], out includeConst, out FormulaValue? err)) return err!.Value;
        }
        bool stats = false;
        if (args.Count == 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[3], out stats, out FormulaValue? err)) return err!.Value;
        }

        if (!TryFitOls(ctx, sheet, args[0], xExpr, includeConst, logY: exponential, out OlsFit? fit, out FormulaValue? fitErr))
            return fitErr!.Value;

        int k = fit!.Slopes.Length;
        int cols = k + 1;
        int rows = stats ? 5 : 1;
        var res = new FormulaValue[rows, cols];
        FormulaValue na = FormulaValue.FromError(FormulaValue.NotAvailableError);

        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++) res[r, c] = na;

        // Excel reverses slope order: m_k, ..., m_1, b
        for (int j = 0; j < k; j++)
        {
            double s = fit.Slopes[k - 1 - j];
            res[0, j] = FormulaValue.FromNumber(exponential ? Math.Exp(s) : s);
        }
        res[0, k] = FormulaValue.FromNumber(exponential ? (includeConst ? Math.Exp(fit.Intercept) : 1.0) : fit.Intercept);

        if (stats)
        {
            for (int j = 0; j < k; j++)
            {
                double se = fit.SlopeErrors[k - 1 - j];
                res[1, j] = double.IsNaN(se) ? na : FormulaValue.FromNumber(se);
            }
            res[1, k] = (includeConst && !double.IsNaN(fit.InterceptError)) ? FormulaValue.FromNumber(fit.InterceptError) : na;
            res[2, 0] = FormulaValue.FromNumber(fit.RSquared);
            res[2, 1] = double.IsNaN(fit.StdErrorY) ? na : FormulaValue.FromNumber(fit.StdErrorY);
            res[3, 0] = double.IsNaN(fit.FStat)
                ? (fit.Df > 0 && fit.SsResid == 0.0 ? FormulaValue.FromError(FormulaValue.NumError) : na)
                : FormulaValue.FromNumber(fit.FStat);
            res[3, 1] = FormulaValue.FromNumber(fit.Df);
            res[4, 0] = FormulaValue.FromNumber(fit.SsReg);
            res[4, 1] = FormulaValue.FromNumber(fit.SsResid);
        }

        return FormulaValue.WrapArray(res);
    }

    private static FormulaValue FnTrendOrGrowth(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool exponential)
    {
        if (args.Count is < 1 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaExpression? xExpr = args.Count >= 2 ? args[1] : null;
        FormulaExpression? newXExpr = args.Count >= 3 ? args[2] : null;
        bool includeConst = true;
        if (args.Count == 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[3], out includeConst, out FormulaValue? err)) return err!.Value;
        }

        if (!TryFitOls(ctx, sheet, args[0], xExpr, includeConst, logY: exponential, out OlsFit? fit, out FormulaValue? fitErr))
            return fitErr!.Value;

        int k = fit!.Slopes.Length;
        double[,] newX;

        if (newXExpr is null || newXExpr is FormulaOmittedArgumentExpression)
        {
            if (xExpr is not null && xExpr is not FormulaOmittedArgumentExpression)
            {
                if (!TryExtractNumericGrid(ctx, xExpr, sheet, out double[,]? xg, out FormulaValue? err)) return err!.Value;
                newX = xg!;
            }
            else
            {
                if (!TryExtractNumericGrid(ctx, args[0], sheet, out double[,]? yg, out FormulaValue? err)) return err!.Value;
                int ry = yg!.GetLength(0), cy = yg.GetLength(1);
                newX = new double[ry, cy];
                int idx = 1;
                for (int r = 0; r < ry; r++)
                    for (int c = 0; c < cy; c++) newX[r, c] = idx++;
            }
        }
        else
        {
            if (!TryExtractNumericGrid(ctx, newXExpr, sheet, out double[,]? ng, out FormulaValue? err)) return err!.Value;
            newX = ng!;
        }

        if (k == 1)
        {
            int outRows = newX.GetLength(0);
            int outCols = newX.GetLength(1);
            var res = new FormulaValue[outRows, outCols];
            for (int r = 0; r < outRows; r++)
                for (int c = 0; c < outCols; c++)
                {
                    double yHat = fit.Intercept + fit.Slopes[0] * newX[r, c];
                    res[r, c] = FormulaValue.FromNumber(exponential ? Math.Exp(yHat) : yHat);
                }
            return outRows == 1 && outCols == 1 ? res[0, 0] : FormulaValue.WrapArray(res);
        }

        if (fit.RowOriented)
        {
            if (newX.GetLength(0) != k) return FormulaValue.FromError(FormulaValue.RefError);
            int m = newX.GetLength(1);
            var res = new FormulaValue[1, m];
            for (int i = 0; i < m; i++)
            {
                double yHat = fit.Intercept;
                for (int j = 0; j < k; j++) yHat += fit.Slopes[j] * newX[j, i];
                res[0, i] = FormulaValue.FromNumber(exponential ? Math.Exp(yHat) : yHat);
            }
            return m == 1 ? res[0, 0] : FormulaValue.WrapArray(res);
        }
        else
        {
            if (newX.GetLength(1) != k) return FormulaValue.FromError(FormulaValue.RefError);
            int m = newX.GetLength(0);
            var res = new FormulaValue[m, 1];
            for (int i = 0; i < m; i++)
            {
                double yHat = fit.Intercept;
                for (int j = 0; j < k; j++) yHat += fit.Slopes[j] * newX[i, j];
                res[i, 0] = FormulaValue.FromNumber(exponential ? Math.Exp(yHat) : yHat);
            }
            return m == 1 ? res[0, 0] : FormulaValue.WrapArray(res);
        }
    }
}
