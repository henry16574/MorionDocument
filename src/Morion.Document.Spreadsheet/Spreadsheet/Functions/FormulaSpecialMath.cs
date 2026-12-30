using System;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Pure BCL high-precision special mathematical functions (Lanczos LogGamma, Error Function,
/// Regularized Incomplete Gamma/Beta, Acklam Normal Inverse, and safeguarded Newton-Bisection solvers)
/// shared by statistical distribution and regression formulas.
/// </summary>
internal static class FormulaSpecialMath
{
    private const double Sqrt2 = 1.4142135623730950488016887242097;
    private const double InvSqrt2Pi = 0.39894228040143267793994605993438;
    private const double LogSqrt2Pi = 0.91893853320467274178032973640562;

    private static readonly double[] LanczosCoeffs =
    [
        0.99999999999980993,
        676.5203681218851,
        -1259.1392167224028,
        771.32342877765313,
        -176.61502916214059,
        12.507343278686905,
        -0.13857109526572012,
        9.9843695780195716e-6,
        1.5056327351493116e-7
    ];

    /// <summary>Computes <c>ln(Gamma(x))</c> for <paramref name="x"/> &gt; 0 via 9-term Lanczos approximation.</summary>
    public static double LogGamma(double x)
    {
        if (x <= 0.0 || double.IsNaN(x)) return double.NaN;
        if (x < 0.5)
        {
            double sinPiX = Math.Sin(Math.PI * x);
            return Math.Log(Math.PI / sinPiX) - LogGamma(1.0 - x);
        }

        double z = x - 1.0;
        double acc = LanczosCoeffs[0];
        for (int i = 1; i < LanczosCoeffs.Length; i++)
        {
            acc += LanczosCoeffs[i] / (z + i);
        }

        double t = z + 7.5;
        return LogSqrt2Pi + (z + 0.5) * Math.Log(t) - t + Math.Log(acc);
    }

    /// <summary>Computes <c>Gamma(x)</c> for all real numbers except non-positive integers.</summary>
    public static double Gamma(double x)
    {
        if (double.IsNaN(x) || double.IsInfinity(x)) return double.NaN;
        if (x <= 0.0)
        {
            if (x == Math.Truncate(x)) return double.NaN;
            double sinPiX = Math.Sin(Math.PI * x);
            return Math.PI / (sinPiX * Math.Exp(LogGamma(1.0 - x)));
        }

        if (x <= 20.0 && x == Math.Truncate(x))
        {
            double fact = 1.0;
            int n = (int)x - 1;
            for (int i = 2; i <= n; i++) fact *= i;
            return fact;
        }

        return Math.Exp(LogGamma(x));
    }

    /// <summary>Computes <c>ln(Beta(a, b))</c> for positive <paramref name="a"/> and <paramref name="b"/>.</summary>
    public static double LogBeta(double a, double b) => LogGamma(a) + LogGamma(b) - LogGamma(a + b);

    /// <summary>Computes the error function <c>erf(x)</c> to ~1e-15 accuracy via regularized incomplete gamma.</summary>
    public static double Erf(double x)
    {
        if (double.IsNaN(x)) return double.NaN;
        if (x == 0.0) return 0.0;
        double absX = Math.Abs(x);
        if (absX > 6.5) return x > 0.0 ? 1.0 : -1.0;
        double p = GammaP(0.5, absX * absX);
        return x >= 0.0 ? p : -p;
    }

    /// <summary>Computes the complementary error function <c>erfc(x)</c> without catastrophic cancellation in upper tail.</summary>
    public static double Erfc(double x)
    {
        if (double.IsNaN(x)) return double.NaN;
        if (x == 0.0) return 1.0;
        if (x < 0.0) return 2.0 - Erfc(-x);
        if (x > 27.5) return 0.0;
        return GammaQ(0.5, x * x);
    }

    /// <summary>Regularized lower incomplete gamma <c>P(a, x)</c> for <paramref name="a"/> &gt; 0 and <paramref name="x"/> &gt;= 0.</summary>
    public static double GammaP(double a, double x)
    {
        if (a <= 0.0 || x < 0.0 || double.IsNaN(a) || double.IsNaN(x)) return double.NaN;
        if (x == 0.0) return 0.0;
        if (a >= 100.0) return x < a ? GammaLargeTail(a, x, lower: true) : 1.0 - GammaLargeTail(a, x, lower: false);
        return x < a + 1.0 ? GammaSeries(a, x) : 1.0 - GammaContinuedFraction(a, x);
    }

    /// <summary>Regularized upper incomplete gamma <c>Q(a, x) = 1 - P(a, x)</c>.</summary>
    public static double GammaQ(double a, double x)
    {
        if (a <= 0.0 || x < 0.0 || double.IsNaN(a) || double.IsNaN(x)) return double.NaN;
        if (x == 0.0) return 1.0;
        if (a >= 100.0) return x < a ? 1.0 - GammaLargeTail(a, x, lower: true) : GammaLargeTail(a, x, lower: false);
        return x < a + 1.0 ? 1.0 - GammaSeries(a, x) : GammaContinuedFraction(a, x);
    }

    private static double StirlingDelta(double a)
    {
        double invA = 1.0 / a;
        double invA2 = invA * invA;
        return invA * ((1.0 / 12.0) + invA2 * ((-1.0 / 360.0) + invA2 * ((1.0 / 1260.0) + invA2 * ((-1.0 / 1680.0) + invA2 * (1.0 / 1188.0)))));
    }

    private static double GammaLogIntegrand(double a, double sqrtA, double y)
    {
        double u = y / sqrtA;
        if (Math.Abs(u) < 0.01)
        {
            double poly = 0.5 + u * ((1.0 / 6.0) + u * ((1.0 / 24.0) + u * ((1.0 / 120.0) + u * ((1.0 / 720.0) + u * ((1.0 / 5040.0) + u * (1.0 / 40320.0))))));
            return -(y * y) * poly;
        }
        return a * (u - (Math.Exp(u) - 1.0));
    }

    private static double GammaLargeTail(double a, double x, bool lower)
    {
        double sqrtA = Math.Sqrt(a);
        double mu = (x - a) / a;
        double lnRatio = Math.Abs(mu) < 1e-4
            ? mu * (1.0 - mu * (0.5 - mu * ((1.0 / 3.0) - mu * (0.25 - mu * 0.2))))
            : Math.Log(x / a);
        double y0 = sqrtA * lnRatio;
        double h0 = GammaLogIntegrand(a, sqrtA, y0);
        if (h0 < -750.0) return 0.0;

        double u0 = y0 / sqrtA;
        double slope = lower
            ? sqrtA * (Math.Abs(u0) < 1e-4 ? -u0 * (1.0 + u0 * (0.5 + (u0 / 6.0))) : (1.0 - Math.Exp(u0)))
            : sqrtA * (Math.Abs(u0) < 1e-4 ? u0 * (1.0 + u0 * (0.5 + (u0 / 6.0))) : (Math.Exp(u0) - 1.0));
        double w = slope > 4.0 ? 45.0 / slope : 10.0;

        if (lower)
        {
            while (GammaLogIntegrand(a, sqrtA, y0 - w) - h0 > -42.0 && w < 1e6) w *= 2.0;
            while (GammaLogIntegrand(a, sqrtA, y0 - (0.5 * w)) - h0 < -45.0 && w > 1e-12) w *= 0.5;
        }
        else
        {
            while (GammaLogIntegrand(a, sqrtA, y0 + w) - h0 > -42.0 && w < 100.0) w *= 2.0;
            while (GammaLogIntegrand(a, sqrtA, y0 + (0.5 * w)) - h0 < -45.0 && w > 1e-12) w *= 0.5;
        }

        double lo = lower ? y0 - w : y0;
        double hi = lower ? y0 : y0 + w;

        Span<double> rPrev = stackalloc double[10];
        Span<double> rCurr = stackalloc double[10];
        double span = hi - lo;
        double fLo = Math.Exp(GammaLogIntegrand(a, sqrtA, lo) - h0);
        double fHi = Math.Exp(GammaLogIntegrand(a, sqrtA, hi) - h0);
        rPrev[0] = 0.5 * span * (fLo + fHi);
        double integral = rPrev[0];
        int steps = 1;
        for (int k = 1; k < 10; k++)
        {
            double step = span / (2 * steps);
            double sum = 0.0;
            for (int j = 0; j < steps; j++)
            {
                double y = lo + ((2 * j + 1) * step);
                sum += Math.Exp(GammaLogIntegrand(a, sqrtA, y) - h0);
            }
            rCurr[0] = (0.5 * rPrev[0]) + (step * sum);
            double factor = 4.0;
            for (int m = 1; m <= k; m++)
            {
                rCurr[m] = rCurr[m - 1] + ((rCurr[m - 1] - rPrev[m - 1]) / (factor - 1.0));
                factor *= 4.0;
            }
            integral = rCurr[k];
            if (k >= 4 && Math.Abs(rCurr[k] - rPrev[k - 1]) <= 1e-14 * Math.Max(Math.Abs(rCurr[k]), 1e-300))
            {
                break;
            }
            rCurr[..(k + 1)].CopyTo(rPrev);
            steps <<= 1;
        }

        double res = InvSqrt2Pi * Math.Exp(h0 - StirlingDelta(a)) * integral;
        return Math.Clamp(res, 0.0, 1.0);
    }

    private static double GammaSeries(double a, double x)
    {
        const int maxIter = 500;
        const double eps = 3e-15;
        double ap = a;
        double sum = 1.0 / a;
        double del = sum;
        for (int n = 1; n <= maxIter; n++)
        {
            ap += 1.0;
            del *= x / ap;
            sum += del;
            if (Math.Abs(del) < Math.Abs(sum) * eps) break;
        }
        double logVal = a * Math.Log(x) - x - LogGamma(a);
        double res = sum * Math.Exp(logVal);
        return Math.Clamp(res, 0.0, 1.0);
    }

    private static double GammaContinuedFraction(double a, double x)
    {
        const int maxIter = 500;
        const double eps = 3e-15;
        const double fpMin = 1e-300;
        double b = x + 1.0 - a;
        double c = 1.0 / fpMin;
        double d = Math.Abs(b) < fpMin ? 1.0 / fpMin : 1.0 / b;
        double h = d;
        for (int i = 1; i <= maxIter; i++)
        {
            double an = -i * (i - a);
            b += 2.0;
            d = an * d + b;
            if (Math.Abs(d) < fpMin) d = fpMin;
            c = b + an / c;
            if (Math.Abs(c) < fpMin) c = fpMin;
            d = 1.0 / d;
            double del = d * c;
            h *= del;
            if (Math.Abs(del - 1.0) < eps) break;
        }
        double logVal = a * Math.Log(x) - x - LogGamma(a);
        double res = Math.Exp(logVal) * h;
        return Math.Clamp(res, 0.0, 1.0);
    }

    /// <summary>Regularized incomplete beta function <c>I_x(a, b)</c> for <paramref name="x"/> in [0, 1], <paramref name="a"/> &gt; 0, <paramref name="b"/> &gt; 0.</summary>
    public static double BetaI(double x, double a, double b)
    {
        if (a <= 0.0 || b <= 0.0 || x < 0.0 || x > 1.0 || double.IsNaN(x)) return double.NaN;
        if (x == 0.0) return 0.0;
        if (x == 1.0) return 1.0;

        double logFront = a * Math.Log(x) + b * Math.Log(1.0 - x) - LogBeta(a, b);
        double front = Math.Exp(logFront);
        if (x < (a + 1.0) / (a + b + 2.0))
        {
            return Math.Clamp(front * BetaContinuedFraction(a, b, x) / a, 0.0, 1.0);
        }

        return Math.Clamp(1.0 - front * BetaContinuedFraction(b, a, 1.0 - x) / b, 0.0, 1.0);
    }

    private static double BetaContinuedFraction(double a, double b, double x)
    {
        const int maxIter = 500;
        const double eps = 3e-15;
        const double fpMin = 1e-300;
        double qab = a + b;
        double qap = a + 1.0;
        double qam = a - 1.0;
        double c = 1.0;
        double d = 1.0 - qab * x / qap;
        if (Math.Abs(d) < fpMin) d = fpMin;
        d = 1.0 / d;
        double h = d;
        for (int m = 1; m <= maxIter; m++)
        {
            int m2 = 2 * m;
            double aa = m * (b - m) * x / ((qam + m2) * (a + m2));
            d = 1.0 + aa * d;
            if (Math.Abs(d) < fpMin) d = fpMin;
            c = 1.0 + aa / c;
            if (Math.Abs(c) < fpMin) c = fpMin;
            d = 1.0 / d;
            h *= d * c;
            aa = -(a + m) * (qab + m) * x / ((a + m2) * (qap + m2));
            d = 1.0 + aa * d;
            if (Math.Abs(d) < fpMin) d = fpMin;
            c = 1.0 + aa / c;
            if (Math.Abs(c) < fpMin) c = fpMin;
            d = 1.0 / d;
            double del = d * c;
            h *= del;
            if (Math.Abs(del - 1.0) < eps) break;
        }
        return h;
    }

    /// <summary>Standard normal probability density function.</summary>
    public static double NormalPdf(double z) => InvSqrt2Pi * Math.Exp(-0.5 * z * z);

    /// <summary>Standard normal cumulative distribution function.</summary>
    public static double NormalCdf(double z) => 0.5 * Erfc(-z / Sqrt2);

    /// <summary>Standard normal inverse CDF via Acklam's rational approximation plus Halley refinement.</summary>
    public static double NormalInv(double p)
    {
        if (p <= 0.0 || p >= 1.0 || double.IsNaN(p)) return double.NaN;
        if (p == 0.5) return 0.0;

        const double a1 = -3.969683028665376e+01;
        const double a2 = 2.209460984245205e+02;
        const double a3 = -2.759285104469687e+02;
        const double a4 = 1.383577518672690e+02;
        const double a5 = -3.066479806614716e+01;
        const double a6 = 2.506628277459239e+00;

        const double b1 = -5.447609879822406e+01;
        const double b2 = 1.615858368580409e+02;
        const double b3 = -1.556989798598866e+02;
        const double b4 = 6.680131188771972e+01;
        const double b5 = -1.328068155288572e+01;

        const double c1 = -7.784894002430293e-03;
        const double c2 = -3.223964580411365e-01;
        const double c3 = -2.400758277161838e+00;
        const double c4 = -2.549732539343734e+00;
        const double c5 = 4.374664141464968e+00;
        const double c6 = 2.938163982698783e+00;

        const double d1 = 7.784695709041462e-03;
        const double d2 = 3.224671290700398e-01;
        const double d3 = 2.445134137142996e+00;
        const double d4 = 3.754408661907416e+00;

        const double pLow = 0.02425;
        const double pHigh = 1.0 - pLow;
        double x;
        if (p < pLow)
        {
            double q = Math.Sqrt(-2.0 * Math.Log(p));
            x = (((((c1 * q + c2) * q + c3) * q + c4) * q + c5) * q + c6) /
                ((((d1 * q + d2) * q + d3) * q + d4) * q + 1.0);
        }
        else if (p <= pHigh)
        {
            double q = p - 0.5;
            double r = q * q;
            x = (((((a1 * r + a2) * r + a3) * r + a4) * r + a5) * r + a6) * q /
                (((((b1 * r + b2) * r + b3) * r + b4) * r + b5) * r + 1.0);
        }
        else
        {
            double q = Math.Sqrt(-2.0 * Math.Log(1.0 - p));
            x = -(((((c1 * q + c2) * q + c3) * q + c4) * q + c5) * q + c6) /
                 ((((d1 * q + d2) * q + d3) * q + d4) * q + 1.0);
        }

        // Halley refinement to full IEEE-754 precision
        for (int iter = 0; iter < 2; iter++)
        {
            double err = NormalCdf(x) - p;
            double pdf = NormalPdf(x);
            if (pdf <= 0.0) break;
            double u = err / pdf;
            x -= u / (1.0 + 0.5 * x * u);
        }
        return x;
    }

    /// <summary>Student-t probability density function.</summary>
    public static double StudentTPdf(double x, double df)
    {
        double logC = LogGamma(0.5 * (df + 1.0)) - LogGamma(0.5 * df) - 0.5 * Math.Log(df * Math.PI);
        return Math.Exp(logC - 0.5 * (df + 1.0) * Math.Log(1.0 + (x * x) / df));
    }

    /// <summary>Student-t cumulative distribution function (left-tailed).</summary>
    public static double StudentTCdf(double x, double df)
    {
        if (df <= 0.0 || double.IsNaN(x)) return double.NaN;
        if (x == 0.0) return 0.5;
        double t2 = x * x;
        double u = df / (df + t2);
        double ib = 0.5 * BetaI(u, 0.5 * df, 0.5);
        return x > 0.0 ? 1.0 - ib : ib;
    }

    /// <summary>Student-t inverse CDF (left-tailed) for <paramref name="p"/> in (0, 1) and <paramref name="df"/> &gt; 0.</summary>
    public static double StudentTInv(double p, double df)
    {
        if (p <= 0.0 || p >= 1.0 || df <= 0.0) return double.NaN;
        if (p == 0.5) return 0.0;
        if (Math.Abs(df - 1.0) < 1e-12) return Math.Tan(Math.PI * (p - 0.5));
        if (Math.Abs(df - 2.0) < 1e-12) return (2.0 * p - 1.0) / Math.Sqrt(2.0 * p * (1.0 - p));

        bool upper = p > 0.5;
        double q = upper ? 1.0 - p : p;
        // BetaI(df/(df+t^2), df/2, 0.5) = 2*q
        double u = BetaInv(2.0 * q, 0.5 * df, 0.5);
        if (u <= 0.0) return double.NaN;
        double t = Math.Sqrt(df * (1.0 - u) / u);
        return upper ? t : -t;
    }

    /// <summary>Chi-square cumulative distribution function (left-tailed).</summary>
    public static double ChiSqCdf(double x, double df) =>
        x <= 0.0 ? 0.0 : GammaP(0.5 * df, 0.5 * x);

    /// <summary>Chi-square probability density function.</summary>
    public static double ChiSqPdf(double x, double df)
    {
        if (x < 0.0) return 0.0;
        if (x == 0.0) return df < 2.0 ? double.PositiveInfinity : (df == 2.0 ? 0.5 : 0.0);
        double k = 0.5 * df;
        return Math.Exp((k - 1.0) * Math.Log(x) - 0.5 * x - k * Math.Log(2.0) - LogGamma(k));
    }

    /// <summary>Regularized incomplete beta inverse <c>x</c> such that <c>BetaI(x, a, b) = p</c>.</summary>
    public static double BetaInv(double p, double a, double b)
    {
        if (p < 0.0 || p > 1.0 || a <= 0.0 || b <= 0.0) return double.NaN;
        if (p == 0.0) return 0.0;
        if (p == 1.0) return 1.0;

        double lo = 0.0;
        double hi = 1.0;
        double x = a / (a + b);
        double logB = LogBeta(a, b);

        // Better initial guess via normal approximation when a, b >= 1
        if (a >= 1.0 && b >= 1.0)
        {
            double pp = p < 0.5 ? p : 1.0 - p;
            double t = Math.Sqrt(-2.0 * Math.Log(pp));
            double x0 = (2.30753 + t * 0.27061) / (1.0 + t * (0.99229 + t * 0.04481)) - t;
            if (p < 0.5) x0 = -x0;
            double al = (x0 * x0 - 3.0) / 6.0;
            double h = 2.0 / (1.0 / (2.0 * a - 1.0) + 1.0 / (2.0 * b - 1.0));
            double w = x0 * Math.Sqrt(al + h) / h - (1.0 / (2.0 * b - 1.0) - 1.0 / (2.0 * a - 1.0)) * (al + 5.0 / 6.0 - 2.0 / (3.0 * h));
            double cand = a / (a + b * Math.Exp(2.0 * w));
            if (cand > 1e-12 && cand < 1.0 - 1e-12) x = cand;
        }
        else
        {
            double lna = Math.Log(a / (a + b));
            double lnb = Math.Log(b / (a + b));
            double t = Math.Exp(a * lna) / a;
            double u = Math.Exp(b * lnb) / b;
            double w = t + u;
            x = p < t / w
                ? Math.Pow(a * w * p, 1.0 / a)
                : 1.0 - Math.Pow(b * w * (1.0 - p), 1.0 / b);
            x = Math.Clamp(x, 1e-15, 1.0 - 1e-15);
        }

        return SolveBracketedNewton(
            x, lo, hi, p,
            v => BetaI(v, a, b),
            v => Math.Exp((a - 1.0) * Math.Log(v) + (b - 1.0) * Math.Log(1.0 - v) - logB));
    }

    /// <summary>Inverse regularized lower incomplete gamma <c>x</c> such that <c>GammaP(a, x) = p</c>.</summary>
    public static double GammaPInv(double p, double a)
    {
        if (p < 0.0 || p >= 1.0 || a <= 0.0) return double.NaN;
        if (p == 0.0) return 0.0;

        double logG = LogGamma(a);
        double x;
        if (a > 1.0)
        {
            double z = NormalInv(p);
            double c = 1.0 - 1.0 / (9.0 * a) + z / Math.Sqrt(9.0 * a);
            x = c > 0.0 ? a * c * c * c : Math.Pow(p * a * Math.Exp(logG), 1.0 / a);
        }
        else
        {
            double t = 1.0 - a * (0.253 + a * 0.12);
            x = p < t ? Math.Pow(p / t, 1.0 / a) : 1.0 - Math.Log(1.0 - (p - t) / (1.0 - t));
        }

        if (x <= 0.0 || double.IsNaN(x)) x = 1e-6;

        double lo = 0.0;
        double hi = Math.Max(x * 2.0, a + 10.0);
        int expand = 0;
        while (GammaP(a, hi) < p && expand < 100)
        {
            lo = hi;
            hi *= 2.0;
            expand++;
        }

        return SolveBracketedNewton(
            Math.Clamp(x, lo, hi), lo, hi, p,
            v => GammaP(a, v),
            v => v <= 0.0 ? 0.0 : Math.Exp((a - 1.0) * Math.Log(v) - v - logG));
    }

    /// <summary>Inverse regularized upper incomplete gamma <c>x</c> such that <c>GammaQ(a, x) = q</c>.</summary>
    public static double GammaQInv(double q, double a)
    {
        if (q <= 0.0 || q > 1.0 || a <= 0.0) return double.NaN;
        if (q == 1.0) return 0.0;
        if (q >= 0.5) return GammaPInv(1.0 - q, a);

        double logG = LogGamma(a);
        double z = -NormalInv(q);
        double x;
        if (a > 1.0)
        {
            double c = 1.0 - 1.0 / (9.0 * a) + z / Math.Sqrt(9.0 * a);
            x = c > 0.0 ? a * c * c * c : a + z * Math.Sqrt(a);
        }
        else
        {
            x = Math.Max(1e-6, -Math.Log(q));
        }

        double lo = 0.0;
        double hi = Math.Max(x * 2.0, a + 10.0);
        int expand = 0;
        while (GammaQ(a, hi) > q && expand < 100)
        {
            lo = hi;
            hi *= 2.0;
            expand++;
        }

        // GammaQ is strictly decreasing, so -GammaQ is strictly increasing
        return SolveBracketedNewton(
            Math.Clamp(x, lo, hi), lo, hi, -q,
            v => -GammaQ(a, v),
            v => v <= 0.0 ? 0.0 : Math.Exp((a - 1.0) * Math.Log(v) - v - logG));
    }

    /// <summary>Safeguarded Newton-Raphson with bisection fallback for strictly increasing CDFs.</summary>
    public static double SolveBracketedNewton(
        double x,
        double lo,
        double hi,
        double target,
        Func<double, double> cdf,
        Func<double, double> pdf)
    {
        const double tol = 1e-13;
        double fTol = tol * Math.Max(Math.Abs(target), 1e-300);
        for (int iter = 0; iter < 120; iter++)
        {
            double fx = cdf(x) - target;
            if (Math.Abs(fx) <= fTol) break;
            if (fx < 0.0) lo = x;
            else hi = x;
            if (hi - lo <= tol * Math.Max(Math.Abs(x), 1e-300)) return 0.5 * (lo + hi);

            double deriv = pdf(x);
            double next = (deriv > 1e-300 && !double.IsInfinity(deriv)) ? x - fx / deriv : double.NaN;
            if (double.IsNaN(next) || next <= lo || next >= hi)
            {
                x = 0.5 * (lo + hi);
            }
            else
            {
                x = next;
            }
        }
        return x;
    }

    /// <summary>Upper exclusive bound (<c>2^52</c>) for exact integer binomial trial counts in IEEE 754 double.</summary>
    public const double MaxExactBinomTrials = 4_503_599_627_370_496.0;

    /// <summary>Computes binomial PMF <c>C(n, k) p^k (1-p)^(n-k)</c> safely in log-space.</summary>
    public static double BinomPmf(long k, long n, double p)
    {
        if (k < 0 || k > n) return 0.0;
        if (p == 0.0) return k == 0 ? 1.0 : 0.0;
        if (p == 1.0) return k == n ? 1.0 : 0.0;
        double logC = LogGamma(n + 1.0) - LogGamma(k + 1.0) - LogGamma((n - k) + 1.0);
        return Math.Exp(logC + (k * Math.Log(p)) + ((n - k) * Math.Log(1.0 - p)));
    }

    /// <summary>Computes binomial CDF <c>P(X &lt;= k)</c> via regularized incomplete beta without underflow.</summary>
    public static double BinomCdf(long k, long n, double p)
    {
        if (k < 0) return 0.0;
        if (k >= n) return 1.0;
        if (p == 0.0) return 1.0;
        if (p == 1.0) return 0.0;
        return BetaI(1.0 - p, n - k, k + 1.0);
    }
}
