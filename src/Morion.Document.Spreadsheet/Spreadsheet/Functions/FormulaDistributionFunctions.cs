using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Excel probability density, cumulative distribution, confidence interval, and hypothesis test functions.
/// </summary>
internal static class FormulaDistributionFunctions
{
    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["GAMMA"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x =>
        {
            double g = FormulaSpecialMath.Gamma(x);
            return double.IsNaN(g) ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(g);
        });
        map["GAMMALN"] = FnGammaLn;
        map["GAMMALN.PRECISE"] = FnGammaLn;
        map["PHI"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static z => FormulaValue.FromNumber(FormulaSpecialMath.NormalPdf(z)));
        map["GAUSS"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static z => FormulaValue.FromNumber(FormulaSpecialMath.NormalCdf(z) - 0.5));
        map["NORM.DIST"] = FnNormDist;
        map["NORMDIST"] = FnNormDist;
        map["NORM.S.DIST"] = FnNormSDist;
        map["NORMSDIST"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static z => FormulaValue.FromNumber(FormulaSpecialMath.NormalCdf(z)));
        map["LOGNORM.DIST"] = FnLogNormDist;
        map["LOGNORMDIST"] = FnLogNormDistLegacy;
        map["T.DIST"] = FnTDist;
        map["T.DIST.2T"] = FnTDist2T;
        map["T.DIST.RT"] = FnTDistRt;
        map["TDIST"] = FnTDistLegacy;
        map["T.TEST"] = FnTTest;
        map["TTEST"] = FnTTest;
        map["CHISQ.DIST"] = FnChiSqDist;
        map["CHISQ.DIST.RT"] = FnChiSqDistRt;
        map["CHIDIST"] = FnChiSqDistRt;
        map["CHISQ.TEST"] = FnChiSqTest;
        map["CHITEST"] = FnChiSqTest;
        map["F.DIST"] = FnFDist;
        map["F.DIST.RT"] = FnFDistRt;
        map["FDIST"] = FnFDistRt;
        map["F.TEST"] = FnFTest;
        map["FTEST"] = FnFTest;
        map["BINOM.DIST"] = FnBinomDist;
        map["BINOMDIST"] = FnBinomDist;
        map["BINOM.DIST.RANGE"] = FnBinomDistRange;
        map["NEGBINOM.DIST"] = FnNegBinomDist;
        map["NEGBINOMDIST"] = FnNegBinomDistLegacy;
        map["POISSON.DIST"] = FnPoissonDist;
        map["POISSON"] = FnPoissonDist;
        map["HYPGEOM.DIST"] = FnHypGeomDist;
        map["HYPGEOMDIST"] = FnHypGeomDistLegacy;
        map["EXPON.DIST"] = FnExponDist;
        map["EXPONDIST"] = FnExponDist;
        map["GAMMA.DIST"] = FnGammaDist;
        map["GAMMADIST"] = FnGammaDist;
        map["BETA.DIST"] = FnBetaDist;
        map["BETADIST"] = FnBetaDistLegacy;
        map["WEIBULL.DIST"] = FnWeibullDist;
        map["WEIBULL"] = FnWeibullDist;
        map["CONFIDENCE"] = static (c, s, a) => FnConfidence(c, s, a, useT: false);
        map["CONFIDENCE.NORM"] = static (c, s, a) => FnConfidence(c, s, a, useT: false);
        map["CONFIDENCE.T"] = static (c, s, a) => FnConfidence(c, s, a, useT: true);
        map["Z.TEST"] = FnZTest;
        map["ZTEST"] = FnZTest;
    }

    private static FormulaValue FnGammaLn(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        FormulaMathFunctions.UnaryMath(ctx, sheet, args, static x =>
            x <= 0.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(FormulaSpecialMath.LogGamma(x)));

    private static FormulaValue FnNormDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double mean, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double sd, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[3], out bool cumulative, out err)) return err!.Value;
        if (sd <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);

        double z = (x - mean) / sd;
        return FormulaValue.FromNumber(cumulative ? FormulaSpecialMath.NormalCdf(z) : FormulaSpecialMath.NormalPdf(z) / sd);
    }

    private static FormulaValue FnNormSDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double z, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[1], out bool cumulative, out err)) return err!.Value;
        return FormulaValue.FromNumber(cumulative ? FormulaSpecialMath.NormalCdf(z) : FormulaSpecialMath.NormalPdf(z));
    }

    private static FormulaValue FnLogNormDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double mean, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double sd, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[3], out bool cumulative, out err)) return err!.Value;
        if (x <= 0.0 || sd <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);

        double z = (Math.Log(x) - mean) / sd;
        return FormulaValue.FromNumber(cumulative ? FormulaSpecialMath.NormalCdf(z) : FormulaSpecialMath.NormalPdf(z) / (x * sd));
    }

    private static FormulaValue FnLogNormDistLegacy(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double mean, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double sd, out err)) return err!.Value;
        if (x <= 0.0 || sd <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(FormulaSpecialMath.NormalCdf((Math.Log(x) - mean) / sd));
    }

    private static FormulaValue FnTDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double dfD, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[2], out bool cumulative, out err)) return err!.Value;
        double df = Math.Truncate(dfD);
        if (df < 1.0) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(cumulative ? FormulaSpecialMath.StudentTCdf(x, df) : FormulaSpecialMath.StudentTPdf(x, df));
    }

    private static FormulaValue FnTDist2T(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double dfD, out err)) return err!.Value;
        double df = Math.Truncate(dfD);
        if (x < 0.0 || df < 1.0) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(FormulaSpecialMath.BetaI(df / (df + x * x), 0.5 * df, 0.5));
    }

    private static FormulaValue FnTDistRt(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double dfD, out err)) return err!.Value;
        double df = Math.Truncate(dfD);
        if (df < 1.0) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(FormulaSpecialMath.StudentTCdf(-x, df));
    }

    private static FormulaValue FnTDistLegacy(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double dfD, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double tailsD, out err)) return err!.Value;
        double df = Math.Truncate(dfD);
        int tails = (int)Math.Truncate(tailsD);
        if (x < 0.0 || df < 1.0 || tails is not (1 or 2)) return FormulaValue.FromError(FormulaValue.NumError);
        double twoTail = FormulaSpecialMath.BetaI(df / (df + x * x), 0.5 * df, 0.5);
        return FormulaValue.FromNumber(tails == 1 ? 0.5 * twoTail : twoTail);
    }

    private static FormulaValue FnTTest(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double tailsD, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[3], out double typeD, out err)) return err!.Value;
        int tails = (int)Math.Truncate(tailsD);
        int type = (int)Math.Truncate(typeD);
        if (tails is not (1 or 2) || type is < 1 or > 3) return FormulaValue.FromError(FormulaValue.NumError);

        double tStat;
        double df;
        if (type == 1)
        {
            if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? a1, out err)) return err!.Value;
            if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? a2, out err)) return err!.Value;
            int len1 = a1!.GetLength(0) * a1.GetLength(1);
            int len2 = a2!.GetLength(0) * a2.GetLength(1);
            if (len1 != len2) return FormulaValue.FromError(FormulaValue.NotAvailableError);
            int c1 = a1.GetLength(1), c2 = a2.GetLength(1);
            var diffs = new List<double>();
            for (int i = 0; i < len1; i++)
            {
                FormulaValue v1 = a1[i / c1, i % c1];
                FormulaValue v2 = a2[i / c2, i % c2];
                if (v1.IsError) return v1;
                if (v2.IsError) return v2;
                if (v1.Kind == FormulaValueKind.Number && v2.Kind == FormulaValueKind.Number)
                    diffs.Add(v1.NumberValue - v2.NumberValue);
            }
            if (diffs.Count < 2) return FormulaValue.FromError(FormulaValue.DivZeroError);
            ComputeMeanAndSumSq(diffs, out double md, out double ssd);
            double varD = ssd / (diffs.Count - 1);
            if (varD == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);
            tStat = Math.Abs(md) / Math.Sqrt(varD / diffs.Count);
            df = diffs.Count - 1;
        }
        else
        {
            var x1 = new List<double>();
            var x2 = new List<double>();
            if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[0]], x1) is { } e1) return e1;
            if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[1]], x2) is { } e2) return e2;
            int n1 = x1.Count, n2 = x2.Count;
            if (n1 < 1 || n2 < 1 || (type == 2 && n1 + n2 <= 2) || (type == 3 && (n1 < 2 || n2 < 2)))
                return FormulaValue.FromError(FormulaValue.DivZeroError);

            ComputeMeanAndSumSq(x1, out double m1, out double ss1);
            ComputeMeanAndSumSq(x2, out double m2, out double ss2);
            if (type == 2)
            {
                df = n1 + n2 - 2;
                double sp2 = (ss1 + ss2) / df;
                double se = Math.Sqrt(sp2 * (1.0 / n1 + 1.0 / n2));
                if (se == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);
                tStat = Math.Abs(m1 - m2) / se;
            }
            else
            {
                double v1 = (ss1 / (n1 - 1)) / n1;
                double v2 = (ss2 / (n2 - 1)) / n2;
                double se2 = v1 + v2;
                if (se2 == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);
                tStat = Math.Abs(m1 - m2) / Math.Sqrt(se2);
                df = (se2 * se2) / ((v1 * v1) / (n1 - 1) + (v2 * v2) / (n2 - 1));
            }
        }

        double twoTail = FormulaSpecialMath.BetaI(df / (df + tStat * tStat), 0.5 * df, 0.5);
        return FormulaValue.FromNumber(tails == 1 ? 0.5 * twoTail : twoTail);
    }

    private static FormulaValue FnChiSqDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double dfD, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[2], out bool cumulative, out err)) return err!.Value;
        double df = Math.Truncate(dfD);
        if (x < 0.0 || df < 1.0 || df > 1e10) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(cumulative ? FormulaSpecialMath.ChiSqCdf(x, df) : FormulaSpecialMath.ChiSqPdf(x, df));
    }

    private static FormulaValue FnChiSqDistRt(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double dfD, out err)) return err!.Value;
        double df = Math.Truncate(dfD);
        if (x < 0.0 || df < 1.0 || df > 1e10) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(FormulaSpecialMath.GammaQ(0.5 * df, 0.5 * x));
    }

    private static FormulaValue FnChiSqTest(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? act, out FormulaValue? err)) return err!.Value;
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? exp, out err)) return err!.Value;

        int r = act!.GetLength(0), c = act.GetLength(1);
        if (exp!.GetLength(0) != r || exp.GetLength(1) != c) return FormulaValue.FromError(FormulaValue.NotAvailableError);
        int df = (r > 1 && c > 1) ? (r - 1) * (c - 1) : r * c - 1;
        if (df < 1) return FormulaValue.FromError(FormulaValue.NumError);

        double chi2 = 0.0;
        for (int i = 0; i < r; i++)
            for (int j = 0; j < c; j++)
            {
                FormulaValue av = act[i, j], ev = exp[i, j];
                if (av.IsError) return av;
                if (ev.IsError) return ev;
                if (av.Kind != FormulaValueKind.Number || ev.Kind != FormulaValueKind.Number) continue;
                if (ev.NumberValue == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);
                double diff = av.NumberValue - ev.NumberValue;
                chi2 += (diff * diff) / ev.NumberValue;
            }
        return FormulaValue.FromNumber(FormulaSpecialMath.GammaQ(0.5 * df, 0.5 * chi2));
    }

    private static FormulaValue FnFDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double d1, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double d2, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[3], out bool cumulative, out err)) return err!.Value;
        double df1 = Math.Truncate(d1), df2 = Math.Truncate(d2);
        if (x < 0.0 || df1 < 1.0 || df2 < 1.0) return FormulaValue.FromError(FormulaValue.NumError);

        if (cumulative)
        {
            if (x == 0.0) return FormulaValue.FromNumber(0.0);
            double ratio = 1.0 / (1.0 + ((df2 / df1) / x));
            return FormulaValue.FromNumber(FormulaSpecialMath.BetaI(ratio, 0.5 * df1, 0.5 * df2));
        }
        if (x == 0.0)
        {
            return df1 < 2.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(df1 == 2.0 ? 1.0 : 0.0);
        }
        double logDenom = (df1 * x > 1e150 || double.IsInfinity(df1 * x))
            ? Math.Log(df1) + Math.Log(x) + Math.Log(1.0 + ((df2 / df1) / x))
            : Math.Log(df2 + (df1 * x));
        double logPdf = 0.5 * (df1 * Math.Log(df1) + df2 * Math.Log(df2))
                        + (0.5 * df1 - 1.0) * Math.Log(x)
                        - 0.5 * (df1 + df2) * logDenom
                        - FormulaSpecialMath.LogBeta(0.5 * df1, 0.5 * df2);
        return FormulaValue.FromNumber(Math.Exp(logPdf));
    }

    private static FormulaValue FnFDistRt(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double d1, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double d2, out err)) return err!.Value;
        double df1 = Math.Truncate(d1), df2 = Math.Truncate(d2);
        if (x < 0.0 || df1 < 1.0 || df2 < 1.0) return FormulaValue.FromError(FormulaValue.NumError);
        if (x == 0.0) return FormulaValue.FromNumber(1.0);
        double u = 1.0 / (1.0 + ((df1 / df2) * x));
        return FormulaValue.FromNumber(FormulaSpecialMath.BetaI(u, 0.5 * df2, 0.5 * df1));
    }

    private static FormulaValue FnFTest(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        var x1 = new List<double>();
        var x2 = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[0]], x1) is { } e1) return e1;
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[1]], x2) is { } e2) return e2;
        if (x1.Count < 2 || x2.Count < 2) return FormulaValue.FromError(FormulaValue.DivZeroError);

        ComputeMeanAndSumSq(x1, out _, out double ss1);
        ComputeMeanAndSumSq(x2, out _, out double ss2);
        double df1 = x1.Count - 1, df2 = x2.Count - 1;
        double v1 = ss1 / df1, v2 = ss2 / df2;
        if (v1 == 0.0 || v2 == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);
        if (!double.IsFinite(v1) || !double.IsFinite(v2)) return FormulaValue.FromError(FormulaValue.NumError);

        double f = v1 / v2;
        if (double.IsInfinity(f) || f == 0.0) return FormulaValue.FromNumber(0.0);
        double xLeft = 1.0 / (1.0 + ((df2 / df1) / f));
        double xRight = 1.0 / (1.0 + ((df1 / df2) * f));
        double pLeft = FormulaSpecialMath.BetaI(xLeft, 0.5 * df1, 0.5 * df2);
        double pRight = FormulaSpecialMath.BetaI(xRight, 0.5 * df2, 0.5 * df1);
        return FormulaValue.FromNumber(Math.Min(1.0, 2.0 * Math.Min(pLeft, pRight)));
    }

    private static FormulaValue FnBinomDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double sd, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double nd, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double p, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[3], out bool cumulative, out err)) return err!.Value;
        double kd = Math.Truncate(sd), ndT = Math.Truncate(nd);
        if (!double.IsFinite(kd) || !double.IsFinite(ndT) ||
            kd < 0.0 || ndT < 0.0 || kd > ndT || ndT >= FormulaSpecialMath.MaxExactBinomTrials ||
            p < 0.0 || p > 1.0)
        {
            return FormulaValue.FromError(FormulaValue.NumError);
        }
        long k = (long)kd, n = (long)ndT;
        return FormulaValue.FromNumber(cumulative ? FormulaSpecialMath.BinomCdf(k, n, p) : FormulaSpecialMath.BinomPmf(k, n, p));
    }

    private static FormulaValue FnBinomDistRange(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double nd, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double p, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double s1d, out err)) return err!.Value;
        double ndT = Math.Truncate(nd), s1T = Math.Truncate(s1d), s2T = s1T;
        if (args.Count == 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[3], out double s2d, out err)) return err!.Value;
            s2T = Math.Truncate(s2d);
        }
        if (!double.IsFinite(ndT) || !double.IsFinite(s1T) || !double.IsFinite(s2T) ||
            ndT < 0.0 || ndT >= FormulaSpecialMath.MaxExactBinomTrials ||
            p < 0.0 || p > 1.0 || s1T < 0.0 || s1T > ndT || s2T < s1T || s2T > ndT)
        {
            return FormulaValue.FromError(FormulaValue.NumError);
        }
        long n = (long)ndT, s1 = (long)s1T, s2 = (long)s2T;

        if (s1 == s2) return FormulaValue.FromNumber(FormulaSpecialMath.BinomPmf(s1, n, p));
        double hi = FormulaSpecialMath.BinomCdf(s2, n, p);
        double lo = s1 > 0 ? FormulaSpecialMath.BinomCdf(s1 - 1, n, p) : 0.0;
        return FormulaValue.FromNumber(Math.Clamp(hi - lo, 0.0, 1.0));
    }

    private static FormulaValue FnNegBinomDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double fd, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double sd, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double p, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[3], out bool cumulative, out err)) return err!.Value;
        return EvalNegBinomCore(Math.Truncate(fd), Math.Truncate(sd), p, cumulative);
    }

    private static FormulaValue FnNegBinomDistLegacy(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double fd, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double sd, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double p, out err)) return err!.Value;
        return EvalNegBinomCore(Math.Truncate(fd), Math.Truncate(sd), p, cumulative: false);
    }

    private static FormulaValue EvalNegBinomCore(double f, double s, double p, bool cumulative)
    {
        if (!double.IsFinite(f) || !double.IsFinite(s) || f < 0.0 || s < 1.0 || p <= 0.0 || p > 1.0)
            return FormulaValue.FromError(FormulaValue.NumError);
        if (p == 1.0) return FormulaValue.FromNumber(cumulative ? 1.0 : (f == 0.0 ? 1.0 : 0.0));
        if (cumulative) return FormulaValue.FromNumber(FormulaSpecialMath.BetaI(p, s, f + 1.0));
        double logC = FormulaSpecialMath.LogGamma(f + s) - FormulaSpecialMath.LogGamma(s) - FormulaSpecialMath.LogGamma(f + 1.0);
        return FormulaValue.FromNumber(Math.Exp(logC + s * Math.Log(p) + f * Math.Log(1.0 - p)));
    }

    private static FormulaValue FnPoissonDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double xd, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double mean, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[2], out bool cumulative, out err)) return err!.Value;
        double k = Math.Truncate(xd);
        if (!double.IsFinite(k) || k < 0.0 || mean < 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        if (mean == 0.0) return FormulaValue.FromNumber(cumulative ? 1.0 : (k == 0.0 ? 1.0 : 0.0));
        return FormulaValue.FromNumber(cumulative
            ? FormulaSpecialMath.GammaQ(k + 1.0, mean)
            : Math.Exp(k * Math.Log(mean) - mean - FormulaSpecialMath.LogGamma(k + 1.0)));
    }

    private static FormulaValue FnHypGeomDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double kd, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double nd, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double md, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[3], out double popD, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[4], out bool cumulative, out err)) return err!.Value;
        return EvalHypGeomCore(kd, nd, md, popD, cumulative);
    }

    private static FormulaValue FnHypGeomDistLegacy(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double kd, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double nd, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double md, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[3], out double popD, out err)) return err!.Value;
        return EvalHypGeomCore(kd, nd, md, popD, cumulative: false);
    }

    private static FormulaValue EvalHypGeomCore(double kd, double nd, double md, double popD, bool cumulative)
    {
        double kt = Math.Truncate(kd), nt = Math.Truncate(nd), mt = Math.Truncate(md), pt = Math.Truncate(popD);
        if (!double.IsFinite(kt) || !double.IsFinite(nt) || !double.IsFinite(mt) || !double.IsFinite(pt) ||
            kt < 0.0 || nt <= 0.0 || mt < 0.0 || pt <= 0.0 ||
            pt >= 4_503_599_627_370_496.0 || nt > pt || mt > pt || kt > nt || kt > mt || (nt - kt) > (pt - mt))
        {
            return FormulaValue.FromError(FormulaValue.NumError);
        }

        long k = (long)kt, n = (long)nt, m = (long)mt, pop = (long)pt;
        if (!cumulative) return FormulaValue.FromNumber(HypGeomPmf(k, n, m, pop));

        long lo = Math.Max(0L, n + m - pop);
        long hi = Math.Min(n, m);
        if (k >= hi) return FormulaValue.FromNumber(1.0);

        // Hypergeometric PMF is unimodal around mode; walk away from mode using O(1) ratio recurrence.
        double modeD = ((double)(n + 1) * (m + 1)) / (pop + 2.0);
        if (k <= modeD)
        {
            double term = HypGeomPmf(k, n, m, pop);
            double sum = term;
            for (long i = k; i > lo && term > 1e-16 * sum; i--)
            {
                term *= ((double)i * (pop - m - n + i)) / ((double)(m - i + 1) * (n - i + 1));
                sum += term;
            }
            return FormulaValue.FromNumber(Math.Clamp(sum, 0.0, 1.0));
        }
        else
        {
            double term = HypGeomPmf(k + 1, n, m, pop);
            double tailSum = term;
            for (long i = k + 2; i <= hi && term > 1e-16 * tailSum; i++)
            {
                term *= ((double)(m - i + 1) * (n - i + 1)) / ((double)i * (pop - m - n + i));
                tailSum += term;
            }
            return FormulaValue.FromNumber(Math.Clamp(1.0 - tailSum, 0.0, 1.0));
        }
    }

    private static double HypGeomPmf(long k, long n, long m, long pop)
    {
        double logP = LogCombin(m, k) + LogCombin(pop - m, n - k) - LogCombin(pop, n);
        return Math.Exp(logP);
    }

    private static double LogCombin(long n, long k) =>
        FormulaSpecialMath.LogGamma(n + 1.0) - FormulaSpecialMath.LogGamma(k + 1.0) - FormulaSpecialMath.LogGamma(n - k + 1.0);

    private static FormulaValue FnExponDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double lam, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[2], out bool cumulative, out err)) return err!.Value;
        if (x < 0.0 || lam <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(cumulative ? 1.0 - Math.Exp(-lam * x) : lam * Math.Exp(-lam * x));
    }

    private static FormulaValue FnGammaDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double alpha, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double beta, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[3], out bool cumulative, out err)) return err!.Value;
        if (x < 0.0 || alpha <= 0.0 || beta <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);

        if (cumulative) return FormulaValue.FromNumber(FormulaSpecialMath.GammaP(alpha, x / beta));
        if (x == 0.0)
        {
            if (alpha < 1.0) return FormulaValue.FromError(FormulaValue.NumError);
            return FormulaValue.FromNumber(alpha == 1.0 ? 1.0 / beta : 0.0);
        }
        double logPdf = (alpha - 1.0) * Math.Log(x) - x / beta - alpha * Math.Log(beta) - FormulaSpecialMath.LogGamma(alpha);
        return FormulaValue.FromNumber(Math.Exp(logPdf));
    }

    private static FormulaValue FnBetaDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 4 or > 6) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double alpha, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double beta, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[3], out bool cumulative, out err)) return err!.Value;
        double lo = 0.0, hi = 1.0;
        if (args.Count >= 5 && args[4] is not FormulaOmittedArgumentExpression && !FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[4], out lo, out err)) return err!.Value;
        if (args.Count == 6 && args[5] is not FormulaOmittedArgumentExpression && !FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[5], out hi, out err)) return err!.Value;
        return EvalBetaCore(x, alpha, beta, cumulative, lo, hi);
    }

    private static FormulaValue FnBetaDistLegacy(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double alpha, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double beta, out err)) return err!.Value;
        double lo = 0.0, hi = 1.0;
        if (args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression && !FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[3], out lo, out err)) return err!.Value;
        if (args.Count == 5 && args[4] is not FormulaOmittedArgumentExpression && !FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[4], out hi, out err)) return err!.Value;
        return EvalBetaCore(x, alpha, beta, cumulative: true, lo, hi);
    }

    private static FormulaValue EvalBetaCore(double x, double alpha, double beta, bool cumulative, double lo, double hi)
    {
        if (alpha <= 0.0 || beta <= 0.0 || lo >= hi || x < lo || x > hi) return FormulaValue.FromError(FormulaValue.NumError);
        double span = hi - lo;
        double u = (x - lo) / span;
        if (cumulative) return FormulaValue.FromNumber(FormulaSpecialMath.BetaI(u, alpha, beta));
        if (u == 0.0) return alpha < 1.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(alpha == 1.0 ? beta / span : 0.0);
        if (u == 1.0) return beta < 1.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(beta == 1.0 ? alpha / span : 0.0);
        double logPdf = (alpha - 1.0) * Math.Log(u) + (beta - 1.0) * Math.Log(1.0 - u) - FormulaSpecialMath.LogBeta(alpha, beta) - Math.Log(span);
        return FormulaValue.FromNumber(Math.Exp(logPdf));
    }

    private static FormulaValue FnWeibullDist(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double alpha, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double beta, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalBool(ctx, sheet, args[3], out bool cumulative, out err)) return err!.Value;
        if (x < 0.0 || alpha <= 0.0 || beta <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);

        if (cumulative) return FormulaValue.FromNumber(1.0 - Math.Exp(-Math.Pow(x / beta, alpha)));
        if (x == 0.0)
        {
            if (alpha < 1.0) return FormulaValue.FromError(FormulaValue.NumError);
            return FormulaValue.FromNumber(alpha == 1.0 ? 1.0 / beta : 0.0);
        }
        double r = x / beta;
        double logR = Math.Log(r);
        double powRA = Math.Exp(alpha * logR);
        if (double.IsPositiveInfinity(powRA))
        {
            return FormulaValue.FromNumber(0.0);
        }
        double logPdf = Math.Log(alpha) - Math.Log(beta) + ((alpha - 1.0) * logR) - powRA;
        return FormulaValue.FromNumber(Math.Exp(logPdf));
    }

    private static FormulaValue FnConfidence(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool useT)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double alpha, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double sd, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double sizeD, out err)) return err!.Value;
        double n = Math.Truncate(sizeD);
        if (alpha <= 0.0 || alpha >= 1.0 || sd <= 0.0 || n < 1.0) return FormulaValue.FromError(FormulaValue.NumError);

        if (!useT)
        {
            return FormulaValue.FromNumber(-FormulaSpecialMath.NormalInv(0.5 * alpha) * sd / Math.Sqrt(n));
        }
        if (n == 1.0) return FormulaValue.FromError(FormulaValue.DivZeroError);
        return FormulaValue.FromNumber(-FormulaSpecialMath.StudentTInv(0.5 * alpha, n - 1.0) * sd / Math.Sqrt(n));
    }

    private static FormulaValue FnZTest(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        var nums = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, [args[0]], nums) is { } cErr) return cErr;
        if (nums.Count == 0) return FormulaValue.FromError(FormulaValue.NotAvailableError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double x, out FormulaValue? err)) return err!.Value;

        ComputeMeanAndSumSq(nums, out double mean, out double ss);
        double sigma;
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out sigma, out err)) return err!.Value;
            if (sigma <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        }
        else
        {
            if (nums.Count < 2 || ss == 0.0) return FormulaValue.FromError(FormulaValue.DivZeroError);
            sigma = Math.Sqrt(ss / (nums.Count - 1));
        }

        double z = (mean - x) / (sigma / Math.Sqrt(nums.Count));
        return FormulaValue.FromNumber(FormulaSpecialMath.NormalCdf(-z));
    }

    private static void ComputeMeanAndSumSq(List<double> nums, out double mean, out double ss)
    {
        mean = 0.0;
        for (int i = 0; i < nums.Count; i++) mean += nums[i];
        mean /= nums.Count;
        ss = 0.0;
        for (int i = 0; i < nums.Count; i++) { double d = nums[i] - mean; ss += d * d; }
    }
}
