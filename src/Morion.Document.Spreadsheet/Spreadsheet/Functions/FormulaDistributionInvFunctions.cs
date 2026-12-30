using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Excel inverse cumulative distribution functions (<c>NORM.INV</c>, <c>LOGNORM.INV</c>, <c>T.INV*</c>,
/// <c>CHISQ.INV*</c>, <c>F.INV*</c>, <c>BINOM.INV</c>, <c>GAMMA.INV</c>, <c>BETA.INV</c>).
/// </summary>
internal static class FormulaDistributionInvFunctions
{
    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["NORM.INV"] = FnNormInv;
        map["NORMINV"] = FnNormInv;
        map["NORM.S.INV"] = FnNormSInv;
        map["NORMSINV"] = FnNormSInv;
        map["LOGNORM.INV"] = FnLogNormInv;
        map["LOGINV"] = FnLogNormInv;
        map["T.INV"] = FnTInv;
        map["T.INV.2T"] = FnTInv2T;
        map["TINV"] = FnTInv2T;
        map["CHISQ.INV"] = FnChiSqInv;
        map["CHISQ.INV.RT"] = FnChiSqInvRt;
        map["CHIINV"] = FnChiSqInvRt;
        map["F.INV"] = FnFInv;
        map["F.INV.RT"] = FnFInvRt;
        map["FINV"] = FnFInvRt;
        map["BINOM.INV"] = FnBinomInv;
        map["CRITBINOM"] = FnBinomInv;
        map["GAMMA.INV"] = FnGammaInv;
        map["GAMMAINV"] = FnGammaInv;
        map["BETA.INV"] = FnBetaInv;
        map["BETAINV"] = FnBetaInv;
    }

    private static FormulaValue FnNormInv(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double p, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double mean, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double sd, out err)) return err!.Value;
        if (p <= 0.0 || p >= 1.0 || sd <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(mean + sd * FormulaSpecialMath.NormalInv(p));
    }

    private static FormulaValue FnNormSInv(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        FormulaMathFunctions.UnaryMath(ctx, sheet, args, static p =>
            p <= 0.0 || p >= 1.0
                ? FormulaValue.FromError(FormulaValue.NumError)
                : FormulaValue.FromNumber(FormulaSpecialMath.NormalInv(p)));

    private static FormulaValue FnLogNormInv(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double p, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double mean, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double sd, out err)) return err!.Value;
        if (p <= 0.0 || p >= 1.0 || sd <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(Math.Exp(mean + sd * FormulaSpecialMath.NormalInv(p)));
    }

    private static FormulaValue FnTInv(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double p, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double dfD, out err)) return err!.Value;
        double df = Math.Truncate(dfD);
        if (p <= 0.0 || p >= 1.0 || df < 1.0) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(FormulaSpecialMath.StudentTInv(p, df));
    }

    private static FormulaValue FnTInv2T(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double p, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double dfD, out err)) return err!.Value;
        double df = Math.Truncate(dfD);
        if (p <= 0.0 || p > 1.0 || df < 1.0) return FormulaValue.FromError(FormulaValue.NumError);
        if (p == 1.0) return FormulaValue.FromNumber(0.0);
        return FormulaValue.FromNumber(-FormulaSpecialMath.StudentTInv(0.5 * p, df));
    }

    private static FormulaValue FnChiSqInv(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double p, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double dfD, out err)) return err!.Value;
        double df = Math.Truncate(dfD);
        if (p < 0.0 || p >= 1.0 || df < 1.0 || df > 1e10) return FormulaValue.FromError(FormulaValue.NumError);
        if (p == 0.0) return FormulaValue.FromNumber(0.0);
        return FormulaValue.FromNumber(2.0 * FormulaSpecialMath.GammaPInv(p, 0.5 * df));
    }

    private static FormulaValue FnChiSqInvRt(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double p, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double dfD, out err)) return err!.Value;
        double df = Math.Truncate(dfD);
        if (p <= 0.0 || p > 1.0 || df < 1.0 || df > 1e10) return FormulaValue.FromError(FormulaValue.NumError);
        if (p == 1.0) return FormulaValue.FromNumber(0.0);
        return FormulaValue.FromNumber(2.0 * FormulaSpecialMath.GammaQInv(p, 0.5 * df));
    }

    private static FormulaValue FnFInv(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double p, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double d1, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double d2, out err)) return err!.Value;
        double df1 = Math.Truncate(d1), df2 = Math.Truncate(d2);
        if (p < 0.0 || p >= 1.0 || df1 < 1.0 || df2 < 1.0) return FormulaValue.FromError(FormulaValue.NumError);
        if (p == 0.0) return FormulaValue.FromNumber(0.0);

        double y = FormulaSpecialMath.BetaInv(p, 0.5 * df1, 0.5 * df2);
        return y >= 1.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber((df2 * y) / (df1 * (1.0 - y)));
    }

    private static FormulaValue FnFInvRt(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double p, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double d1, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double d2, out err)) return err!.Value;
        double df1 = Math.Truncate(d1), df2 = Math.Truncate(d2);
        if (p <= 0.0 || p > 1.0 || df1 < 1.0 || df2 < 1.0) return FormulaValue.FromError(FormulaValue.NumError);
        if (p == 1.0) return FormulaValue.FromNumber(0.0);

        double y = FormulaSpecialMath.BetaInv(p, 0.5 * df2, 0.5 * df1);
        return y <= 0.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber((df2 * (1.0 - y)) / (df1 * y));
    }

    private static FormulaValue FnBinomInv(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double nd, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double p, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double alpha, out err)) return err!.Value;
        double ndT = Math.Truncate(nd);
        if (!double.IsFinite(ndT) || ndT < 0.0 || ndT >= FormulaSpecialMath.MaxExactBinomTrials ||
            p < 0.0 || p > 1.0 || alpha <= 0.0 || alpha >= 1.0)
        {
            return FormulaValue.FromError(FormulaValue.NumError);
        }
        long n = (long)ndT;
        if (n == 0 || p == 0.0) return FormulaValue.FromNumber(0.0);
        if (p == 1.0) return FormulaValue.FromNumber(n);

        long lo = 0;
        long hi = n;
        while (lo < hi)
        {
            long mid = lo + ((hi - lo) / 2);
            if (FormulaSpecialMath.BinomCdf(mid, n, p) >= alpha * (1.0 - 1e-13)) hi = mid;
            else lo = mid + 1;
        }
        return FormulaValue.FromNumber(lo);
    }

    private static FormulaValue FnGammaInv(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double p, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double alpha, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double beta, out err)) return err!.Value;
        if (p < 0.0 || p >= 1.0 || alpha <= 0.0 || beta <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        if (p == 0.0) return FormulaValue.FromNumber(0.0);
        return FormulaValue.FromNumber(beta * FormulaSpecialMath.GammaPInv(p, alpha));
    }

    private static FormulaValue FnBetaInv(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double p, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double alpha, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double beta, out err)) return err!.Value;
        double lo = 0.0, hi = 1.0;
        if (args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression && !FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[3], out lo, out err)) return err!.Value;
        if (args.Count == 5 && args[4] is not FormulaOmittedArgumentExpression && !FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[4], out hi, out err)) return err!.Value;
        if (p <= 0.0 || p >= 1.0 || alpha <= 0.0 || beta <= 0.0 || lo >= hi) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(lo + (hi - lo) * FormulaSpecialMath.BetaInv(p, alpha, beta));
    }
}
