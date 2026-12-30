using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Implements Excel engineering complex-number functions (<c>COMPLEX</c>, <c>IMREAL</c>..<c>IMCSCH</c> with <c>i</c>/<c>j</c> suffix preservation)
/// and cylindrical/modified Bessel functions (<c>BESSELI</c>, <c>BESSELJ</c>, <c>BESSELK</c>, <c>BESSELY</c>) using pure .NET BCL math.
/// </summary>
internal static class FormulaEngineeringComplexBesselFunctions
{
    private const double EulerGamma = 0.5772156649015328606065120900824;

    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["COMPLEX"] = FnComplex;
        map["IMREAL"] = static (c, s, a) => FnImUnaryScalar(c, s, a, static z => FormulaValue.FromNumber(z.Real));
        map["IMAGINARY"] = static (c, s, a) => FnImUnaryScalar(c, s, a, static z => FormulaValue.FromNumber(z.Imaginary));
        map["IMABS"] = static (c, s, a) => FnImUnaryScalar(c, s, a, static z => FormulaValue.FromNumber(Complex.Abs(z)));
        map["IMARGUMENT"] = static (c, s, a) => FnImUnaryScalar(c, s, a, static z =>
            z == Complex.Zero ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber(Math.Atan2(z.Imaginary, z.Real)));
        map["IMCONJUGATE"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z => Complex.Conjugate(z));
        map["IMSUM"] = static (c, s, a) => FnImFold(c, s, a, isProduct: false);
        map["IMPRODUCT"] = static (c, s, a) => FnImFold(c, s, a, isProduct: true);
        map["IMSUB"] = static (c, s, a) => FnImBinary(c, s, a, static (z1, z2) => z1 - z2);
        map["IMDIV"] = static (c, s, a) => FnImBinary(c, s, a, static (z1, z2) =>
            z2 == Complex.Zero ? new Complex(double.NaN, double.NaN) : z1 / z2);
        map["IMPOWER"] = FnImPower;
        map["IMSQRT"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z => Complex.Sqrt(z));
        map["IMEXP"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z => Complex.Exp(z));
        map["IMLN"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z =>
            z == Complex.Zero ? new Complex(double.NaN, double.NaN) : Complex.Log(z));
        map["IMLOG10"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z =>
            z == Complex.Zero ? new Complex(double.NaN, double.NaN) : Complex.Log10(z));
        map["IMLOG2"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z =>
            z == Complex.Zero ? new Complex(double.NaN, double.NaN) : Complex.Log(z) / Math.Log(2.0));
        map["IMSIN"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z => Complex.Sin(z));
        map["IMCOS"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z => Complex.Cos(z));
        map["IMTAN"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z => Complex.Tan(z));
        map["IMSEC"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z => SafeReciprocal(Complex.Cos(z)));
        map["IMCSC"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z => SafeReciprocal(Complex.Sin(z)));
        map["IMCOT"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z =>
        {
            if (Math.Abs(z.Imaginary) > 20.0)
            {
                return new Complex(0.0, z.Imaginary > 0.0 ? -1.0 : 1.0);
            }
            Complex tan = Complex.Tan(z);
            return tan == Complex.Zero ? new Complex(double.NaN, double.NaN) : Complex.One / tan;
        });
        map["IMSINH"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z => Complex.Sinh(z));
        map["IMCOSH"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z => Complex.Cosh(z));
        map["IMSECH"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z => SafeReciprocal(Complex.Cosh(z)));
        map["IMCSCH"] = static (c, s, a) => FnImUnaryComplex(c, s, a, static z => SafeReciprocal(Complex.Sinh(z)));

        map["BESSELI"] = static (c, s, a) => FnBessel(c, s, a, kind: 0);
        map["BESSELJ"] = static (c, s, a) => FnBessel(c, s, a, kind: 1);
        map["BESSELK"] = static (c, s, a) => FnBessel(c, s, a, kind: 2);
        map["BESSELY"] = static (c, s, a) => FnBessel(c, s, a, kind: 3);
    }

    private static Complex SafeReciprocal(Complex denom) =>
        denom == Complex.Zero ? new Complex(double.NaN, double.NaN) : Complex.One / denom;

    private static FormulaValue FnComplex(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue vr = ctx.Eval(args[0], sheet);
        FormulaValue vi = ctx.Eval(args[1], sheet);
        if (!FormulaEngineeringBaseBitFunctions.TryReadEngineeringNumber(vr, out double re, out string? er))
            return FormulaValue.FromError(er!);
        if (!FormulaEngineeringBaseBitFunctions.TryReadEngineeringNumber(vi, out double im, out string? ei))
            return FormulaValue.FromError(ei!);

        char suffix = 'i';
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue vs = ctx.Eval(args[2], sheet);
            if (vs.IsError) return vs;
            if (vs.Kind != FormulaValueKind.Text) return FormulaValue.FromError(FormulaValue.ValueError);
            if (string.Equals(vs.TextValue, "i", StringComparison.Ordinal)) suffix = 'i';
            else if (string.Equals(vs.TextValue, "j", StringComparison.Ordinal)) suffix = 'j';
            else return FormulaValue.FromError(FormulaValue.ValueError);
        }

        return FormatComplex(new Complex(re, im), suffix);
    }

    private static FormulaValue FnImUnaryScalar(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        Func<Complex, FormulaValue> op)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(v, item =>
        {
            if (item.IsError) return item;
            if (!TryParseComplex(item, out Complex z, out _, out _, out string? err))
                return FormulaValue.FromError(err!);
            return op(z);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnImUnaryComplex(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        Func<Complex, Complex> op)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(v, item =>
        {
            if (item.IsError) return item;
            if (!TryParseComplex(item, out Complex z, out char suffix, out _, out string? err))
                return FormulaValue.FromError(err!);
            return FormatComplex(op(z), suffix);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnImBinary(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        Func<Complex, Complex, Complex> op)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v1 = ctx.Eval(args[0], sheet);
        FormulaValue v2 = ctx.Eval(args[1], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(v1, v2, (a, b) =>
        {
            if (!TryParseComplex(a, out Complex z1, out char s1, out bool h1, out string? e1))
                return FormulaValue.FromError(e1!);
            if (!TryParseComplex(b, out Complex z2, out char s2, out bool h2, out string? e2))
                return FormulaValue.FromError(e2!);
            if (h1 && h2 && s1 != s2) return FormulaValue.FromError(FormulaValue.ValueError);
            char suffix = h1 ? s1 : (h2 ? s2 : 'i');
            return FormatComplex(op(z1, z2), suffix);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnImPower(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue vz = ctx.Eval(args[0], sheet);
        FormulaValue vn = ctx.Eval(args[1], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(vz, vn, static (zv, nv) =>
        {
            if (!TryParseComplex(zv, out Complex z, out char suffix, out _, out string? ez))
                return FormulaValue.FromError(ez!);
            if (!FormulaEngineeringBaseBitFunctions.TryReadEngineeringNumber(nv, out double p, out string? ep))
                return FormulaValue.FromError(ep!);
            if (z == Complex.Zero && p <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);
            return FormatComplex(Complex.Pow(z, p), suffix);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnImFold(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool isProduct)
    {
        if (args.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);
        Complex acc = isProduct ? Complex.One : Complex.Zero;
        char? resolvedSuffix = null;

        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] is FormulaOmittedArgumentExpression) continue;

            if (ctx.TryResolveReference(args[i], sheet, out FormulaReference reference, out string? refErr))
            {
                for (int a = 0; a < reference.Areas.Count; a++)
                {
                    FormulaArea area = reference.Areas[a];
                    for (int r = area.StartRow; r <= area.EndRow; r++)
                    {
                        for (int c = area.StartCol; c <= area.EndCol; c++)
                        {
                            FormulaValue cv = ctx.EvaluateCell(area.SheetName, r, c);
                            if (cv.Kind == FormulaValueKind.Array) cv = cv.AsScalar();
                            if (cv.Kind == FormulaValueKind.Empty) continue;
                            if (!FoldOneComplex(cv, isProduct, ref acc, ref resolvedSuffix, out FormulaValue? err))
                                return err!.Value;
                        }
                    }
                }
                continue;
            }
            if (refErr is not null) return FormulaValue.FromError(refErr);

            FormulaValue val = ctx.Eval(args[i], sheet);
            if (val.IsError) return val;
            if (val.Kind == FormulaValueKind.Array && val.RawArray is { } arr)
            {
                for (int r = 0; r < arr.GetLength(0); r++)
                {
                    for (int c = 0; c < arr.GetLength(1); c++)
                    {
                        if (arr[r, c].Kind == FormulaValueKind.Empty) continue;
                        if (!FoldOneComplex(arr[r, c], isProduct, ref acc, ref resolvedSuffix, out FormulaValue? err))
                            return err!.Value;
                    }
                }
                continue;
            }

            if (!FoldOneComplex(val, isProduct, ref acc, ref resolvedSuffix, out FormulaValue? sErr))
                return sErr!.Value;
        }

        return FormatComplex(acc, resolvedSuffix ?? 'i');
    }

    private static bool FoldOneComplex(
        FormulaValue item,
        bool isProduct,
        ref Complex acc,
        ref char? resolvedSuffix,
        out FormulaValue? error)
    {
        error = null;
        if (item.IsError) { error = item; return false; }
        if (!TryParseComplex(item, out Complex z, out char sfx, out bool hasSfx, out string? err))
        {
            error = FormulaValue.FromError(err!);
            return false;
        }
        if (hasSfx)
        {
            if (resolvedSuffix.HasValue && resolvedSuffix.Value != sfx)
            {
                error = FormulaValue.FromError(FormulaValue.ValueError);
                return false;
            }
            resolvedSuffix = sfx;
        }
        acc = isProduct ? acc * z : acc + z;
        return true;
    }

    internal static bool TryParseComplex(
        FormulaValue val,
        out Complex result,
        out char suffix,
        out bool hasExplicitSuffix,
        out string? errorCode)
    {
        result = Complex.Zero;
        suffix = 'i';
        hasExplicitSuffix = false;
        errorCode = null;

        if (val.IsError) { errorCode = val.ErrorCode; return false; }
        if (val.Kind == FormulaValueKind.Boolean) { errorCode = FormulaValue.ValueError; return false; }
        if (val.Kind == FormulaValueKind.Empty) return true;
        if (val.Kind == FormulaValueKind.Number) { result = new Complex(val.NumberValue, 0.0); return true; }
        if (val.Kind != FormulaValueKind.Text) { errorCode = FormulaValue.ValueError; return false; }

        ReadOnlySpan<char> s = val.TextValue.AsSpan().Trim();
        if (s.IsEmpty) { errorCode = FormulaValue.NumError; return false; }

        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double pureReal) && double.IsFinite(pureReal))
        {
            result = new Complex(pureReal, 0.0);
            return true;
        }

        char last = s[^1];
        if (last is not ('i' or 'j'))
        {
            errorCode = FormulaValue.NumError;
            return false;
        }

        suffix = last;
        hasExplicitSuffix = true;
        ReadOnlySpan<char> body = s[..^1];

        if (body.IsEmpty || body.SequenceEqual("+")) { result = new Complex(0.0, 1.0); return true; }
        if (body.SequenceEqual("-")) { result = new Complex(0.0, -1.0); return true; }

        int splitIdx = FindComplexSplitSign(body);
        if (splitIdx < 0)
        {
            if (!double.TryParse(body, NumberStyles.Float, CultureInfo.InvariantCulture, out double imOnly) || !double.IsFinite(imOnly))
            {
                errorCode = FormulaValue.NumError;
                return false;
            }
            result = new Complex(0.0, imOnly);
            return true;
        }

        ReadOnlySpan<char> realSpan = body[..splitIdx];
        ReadOnlySpan<char> imagSpan = body[splitIdx..];
        if (!double.TryParse(realSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out double re) || !double.IsFinite(re))
        {
            errorCode = FormulaValue.NumError;
            return false;
        }

        double im;
        if (imagSpan.SequenceEqual("+")) im = 1.0;
        else if (imagSpan.SequenceEqual("-")) im = -1.0;
        else if (!double.TryParse(imagSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out im) || !double.IsFinite(im))
        {
            errorCode = FormulaValue.NumError;
            return false;
        }

        result = new Complex(re, im);
        return true;
    }

    private static int FindComplexSplitSign(ReadOnlySpan<char> body)
    {
        for (int i = body.Length - 1; i >= 1; i--)
        {
            if (body[i] is '+' or '-' && body[i - 1] is not ('e' or 'E'))
            {
                return i;
            }
        }
        return -1;
    }

    internal static FormulaValue FormatComplex(Complex z, char suffix)
    {
        if (double.IsNaN(z.Real) || double.IsInfinity(z.Real) ||
            double.IsNaN(z.Imaginary) || double.IsInfinity(z.Imaginary))
        {
            return FormulaValue.FromError(FormulaValue.NumError);
        }

        double re = z.Real == 0.0 ? 0.0 : z.Real;
        double im = z.Imaginary == 0.0 ? 0.0 : z.Imaginary;

        if (im == 0.0) return FormulaValue.FromText(re.ToString("G15", CultureInfo.InvariantCulture));
        if (re == 0.0)
        {
            string sfx = suffix == 'j' ? "j" : "i";
            if (im == 1.0) return FormulaValue.FromText(sfx);
            if (im == -1.0) return FormulaValue.FromText("-" + sfx);
            return FormulaValue.FromText(im.ToString("G15", CultureInfo.InvariantCulture) + sfx);
        }

        string reStr = re.ToString("G15", CultureInfo.InvariantCulture);
        string sign = im < 0.0 ? "-" : "+";
        double absIm = Math.Abs(im);
        string imPart = absIm == 1.0 ? string.Empty : absIm.ToString("G15", CultureInfo.InvariantCulture);
        return FormulaValue.FromText(reStr + sign + imPart + suffix);
    }

    private static FormulaValue FnBessel(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, int kind)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue vx = ctx.Eval(args[0], sheet);
        FormulaValue vn = ctx.Eval(args[1], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(vx, vn, (xv, nv) =>
        {
            if (!FormulaEngineeringBaseBitFunctions.TryReadEngineeringNumber(xv, out double x, out string? ex))
                return FormulaValue.FromError(ex!);
            if (!FormulaEngineeringBaseBitFunctions.TryReadEngineeringNumber(nv, out double nd, out string? en))
                return FormulaValue.FromError(en!);

            double nt = Math.Truncate(nd);
            if (!double.IsFinite(nt) || nt < 0.0 || nt > 10000.0) return FormulaValue.FromError(FormulaValue.NumError);
            int n = (int)nt;
            if (kind is 2 or 3 && x <= 0.0) return FormulaValue.FromError(FormulaValue.NumError);

            double res = kind switch
            {
                0 => ComputeBesselI(x, n),
                1 => ComputeBesselJ(x, n),
                2 => ComputeBesselK(x, n),
                _ => ComputeBesselY(x, n)
            };
            return FormulaValue.FromNumber(res);
        }, ctx.Options.MaxArrayElements);
    }

    internal static double ComputeBesselJ(double x, int n)
    {
        if (x == 0.0) return n == 0 ? 1.0 : 0.0;
        if (x < 0.0) return ((n & 1) == 0 ? 1.0 : -1.0) * ComputeBesselJ(-x, n);

        if (x <= 10.0 || (x * x <= 2.0 * (n + 1)))
        {
            double halfX = 0.5 * x;
            double term = Math.Exp((n * Math.Log(halfX)) - LogFactorial(n));
            double sum = term;
            double negHalfX2 = -(halfX * halfX);
            for (int k = 1; k <= 300; k++)
            {
                term *= negHalfX2 / ((double)k * (n + k));
                sum += term;
                if (Math.Abs(term) <= 1e-16 * Math.Abs(sum)) break;
            }
            return sum;
        }

        double hankelThreshold = Math.Max(500.0, 4.0 * n * n);
        if (x <= hankelThreshold)
        {
            double maxNX = Math.Max(n, x);
            int m = (int)Math.Ceiling(maxNX + Math.Max(48.0, (12.0 * Math.Cbrt(maxNX)) + 20.0));
            if ((m & 1) != 0) m++;

            double jNext = 0.0;
            double jCurr = 1e-30;
            double norm = 0.0;
            double target = 0.0;

            for (int k = m; k >= 1; k--)
            {
                double jPrev = ((2.0 * k / x) * jCurr) - jNext;
                jNext = jCurr;
                jCurr = jPrev;

                int idx = k - 1;
                if (idx == n) target = jCurr;
                if (idx == 0) norm += jCurr;
                else if ((idx & 1) == 0) norm += 2.0 * jCurr;

                if (Math.Abs(jCurr) > 1e100)
                {
                    jCurr *= 1e-100;
                    jNext *= 1e-100;
                    norm *= 1e-100;
                    target *= 1e-100;
                }
            }
            return target / norm;
        }

        ComputeHankelPQ(n, x, out double p, out double q);
        double chi = x - (((0.5 * n) + 0.25) * Math.PI);
        return Math.Sqrt(2.0 / (Math.PI * x)) * ((p * Math.Cos(chi)) - (q * Math.Sin(chi)));
    }

    internal static double ComputeBesselI(double x, int n)
    {
        if (x == 0.0) return n == 0 ? 1.0 : 0.0;
        if (x < 0.0) return ((n & 1) == 0 ? 1.0 : -1.0) * ComputeBesselI(-x, n);

        double halfX = 0.5 * x;
        double logHalfX = Math.Log(halfX);
        double kPeakD = Math.Floor(0.5 * (double.Hypot(n, x) - n));
        if (kPeakD < 0.0) kPeakD = 0.0;

        double logPeak = ((n + (2.0 * kPeakD)) * logHalfX)
            - FormulaSpecialMath.LogGamma(kPeakD + 1.0)
            - FormulaSpecialMath.LogGamma(n + kPeakD + 1.0);
        if (logPeak > 715.0) return double.PositiveInfinity;
        if (logPeak < -760.0) return 0.0;

        long kPeak = (long)kPeakD;
        double halfX2 = halfX * halfX;
        double sum = 1.0;

        double termUp = 1.0;
        for (long k = kPeak + 1; ; k++)
        {
            termUp *= halfX2 / ((double)k * (n + k));
            sum += termUp;
            if (termUp <= 1e-16 * sum || termUp == 0.0) break;
        }

        double termDown = 1.0;
        for (long k = kPeak; k >= 1; k--)
        {
            termDown *= ((double)k * (n + k)) / halfX2;
            sum += termDown;
            if (termDown <= 1e-16 * sum || termDown == 0.0) break;
        }

        double logResult = logPeak + Math.Log(sum);
        if (logResult > 709.782712893384) return double.PositiveInfinity;
        return Math.Exp(logResult);
    }

    internal static double ComputeBesselY(double x, int n)
    {
        double y0, y1;
        if (x <= 15.0)
        {
            double halfX = 0.5 * x;
            double halfX2 = halfX * halfX;
            double logTerm = Math.Log(halfX) + EulerGamma;

            double sum0 = 0.0;
            double coeff0 = 1.0;
            double harmonic = 0.0;
            for (int k = 1; k <= 200; k++)
            {
                harmonic += 1.0 / k;
                coeff0 *= -halfX2 / ((double)k * k);
                double add = coeff0 * harmonic;
                sum0 += add;
                if (Math.Abs(add) <= 1e-16 * Math.Abs(sum0)) break;
            }
            y0 = (2.0 / Math.PI) * ((logTerm * ComputeBesselJ(x, 0)) - sum0);

            double sum1 = 1.0;
            double coeff1 = 1.0;
            double hk = 0.0;
            double hk1 = 1.0;
            for (int k = 1; k <= 200; k++)
            {
                hk = hk1;
                hk1 += 1.0 / (k + 1);
                coeff1 *= -halfX2 / ((double)k * (k + 1));
                double add = coeff1 * (hk + hk1);
                sum1 += add;
                if (Math.Abs(add) <= 1e-16 * Math.Abs(sum1)) break;
            }
            y1 = ((2.0 / Math.PI) * logTerm * ComputeBesselJ(x, 1)) - (2.0 / (Math.PI * x)) - ((x / (2.0 * Math.PI)) * sum1);
        }
        else
        {
            double scale = Math.Sqrt(2.0 / (Math.PI * x));
            ComputeHankelPQ(0, x, out double p0, out double q0);
            double chi0 = x - (0.25 * Math.PI);
            y0 = scale * ((p0 * Math.Sin(chi0)) + (q0 * Math.Cos(chi0)));

            ComputeHankelPQ(1, x, out double p1, out double q1);
            double chi1 = x - (0.75 * Math.PI);
            y1 = scale * ((p1 * Math.Sin(chi1)) + (q1 * Math.Cos(chi1)));
        }

        if (n == 0) return y0;
        if (n == 1) return y1;

        double yPrev = y0, yCurr = y1;
        for (int k = 1; k < n; k++)
        {
            double yNext = ((2.0 * k / x) * yCurr) - yPrev;
            yPrev = yCurr;
            yCurr = yNext;
            if (double.IsInfinity(yCurr)) break;
        }
        return yCurr;
    }

    internal static double ComputeBesselK(double x, int n)
    {
        double k0, k1;
        if (x <= 2.0)
        {
            double halfX = 0.5 * x;
            double halfX2 = halfX * halfX;
            double logTerm = Math.Log(halfX) + EulerGamma;

            double sum0 = 0.0;
            double coeff0 = 1.0;
            double harmonic = 0.0;
            for (int k = 1; k <= 100; k++)
            {
                harmonic += 1.0 / k;
                coeff0 *= halfX2 / ((double)k * k);
                double add = coeff0 * harmonic;
                sum0 += add;
                if (add <= 1e-16 * sum0) break;
            }
            k0 = (-logTerm * ComputeBesselI(x, 0)) + sum0;

            double sum1 = 0.5;
            double coeff1 = 0.5;
            double hk = 0.0;
            double hk1 = 1.0;
            for (int k = 1; k <= 100; k++)
            {
                hk = hk1;
                hk1 += 1.0 / (k + 1);
                coeff1 *= halfX2 / ((double)k * (k + 1));
                double add = coeff1 * (hk + hk1);
                sum1 += add;
                if (add <= 1e-16 * sum1) break;
            }
            k1 = (logTerm * ComputeBesselI(x, 1)) + (1.0 / x) - (halfX * sum1);
        }
        else
        {
            double h = Math.Min(0.15, 0.25 / Math.Sqrt(x));
            double s0 = 0.5;
            double s1 = 0.5;
            for (int k = 1; k <= 500; k++)
            {
                double t = k * h;
                double ch = Math.Cosh(t);
                double arg = x * (ch - 1.0);
                if (arg > 45.0) break;
                double e = Math.Exp(-arg);
                s0 += e;
                s1 += e * ch;
            }
            if (n == 0) return Math.Exp(-x) * h * s0;
            if (n == 1) return Math.Exp(-x) * h * s1;

            double kPrevScaled = h * s0;
            double kCurrScaled = h * s1;
            double logScale = -x;
            double logRescaleStep = Math.Log(1e100);
            for (int k = 1; k < n; k++)
            {
                double kNextScaled = ((2.0 * k / x) * kCurrScaled) + kPrevScaled;
                kPrevScaled = kCurrScaled;
                kCurrScaled = kNextScaled;
                if (kCurrScaled > 1e100)
                {
                    kPrevScaled *= 1e-100;
                    kCurrScaled *= 1e-100;
                    logScale += logRescaleStep;
                }
                else if (double.IsInfinity(kCurrScaled))
                {
                    return double.PositiveInfinity;
                }
            }
            return kCurrScaled > 0.0 ? Math.Exp(logScale + Math.Log(kCurrScaled)) : 0.0;
        }

        if (n == 0) return k0;
        if (n == 1) return k1;

        double kPrev = k0, kCurr = k1;
        for (int k = 1; k < n; k++)
        {
            double kNext = ((2.0 * k / x) * kCurr) + kPrev;
            kPrev = kCurr;
            kCurr = kNext;
            if (double.IsInfinity(kCurr)) break;
        }
        return kCurr;
    }

    private static void ComputeHankelPQ(int n, double x, out double p, out double q)
    {
        double mu = 4.0 * n * n;
        double inv8x = 1.0 / (8.0 * x);
        p = 1.0;
        q = 0.0;
        double term = 1.0;
        double prevMag = double.MaxValue;

        for (int k = 1; k <= 24; k++)
        {
            double odd = (2 * k) - 1;
            term *= (mu - (odd * odd)) * inv8x / k;
            double mag = Math.Abs(term);
            if (mag > prevMag) break;
            prevMag = mag;

            if ((k & 1) == 1) q += ((k & 2) == 0 ? 1.0 : -1.0) * term;
            else p += ((k & 2) == 0 ? 1.0 : -1.0) * term;

            if (mag < 1e-16) break;
        }
    }

    private static double LogFactorial(int n)
    {
        if (n <= 1) return 0.0;
        if (n <= 20)
        {
            double f = 1.0;
            for (int i = 2; i <= n; i++) f *= i;
            return Math.Log(f);
        }
        double x = n + 1.0;
        return ((x - 0.5) * Math.Log(x)) - x + (0.5 * Math.Log(2.0 * Math.PI))
               + (1.0 / (12.0 * x)) - (1.0 / (360.0 * x * x * x));
    }
}
