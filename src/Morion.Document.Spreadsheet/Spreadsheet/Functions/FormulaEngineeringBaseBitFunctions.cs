using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Implements Excel engineering base conversion (<c>BIN2DEC</c>..<c>OCT2HEX</c> with 10/30/40-bit two's complement parity),
/// bitwise (<c>BITAND</c>..<c>BITRSHIFT</c>), step (<c>DELTA</c>, <c>GESTEP</c>), and error (<c>ERF</c>, <c>ERF.PRECISE</c>, <c>ERFC</c>, <c>ERFC.PRECISE</c>) functions.
/// </summary>
internal static class FormulaEngineeringBaseBitFunctions
{
    private const long MaxBitValue = (1L << 48) - 1;
    private const double SqrtPi = 1.7724538509055160272981674833411;

    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["BIN2DEC"] = static (c, s, a) => FnBaseToDec(c, s, a, fromBase: 2, bits: 10);
        map["BIN2HEX"] = static (c, s, a) => FnBaseToBase(c, s, a, fromBase: 2, fromBits: 10, toBase: 16, toBits: 40);
        map["BIN2OCT"] = static (c, s, a) => FnBaseToBase(c, s, a, fromBase: 2, fromBits: 10, toBase: 8, toBits: 30);

        map["DEC2BIN"] = static (c, s, a) => FnDecToBase(c, s, a, toBase: 2, toBits: 10);
        map["DEC2HEX"] = static (c, s, a) => FnDecToBase(c, s, a, toBase: 16, toBits: 40);
        map["DEC2OCT"] = static (c, s, a) => FnDecToBase(c, s, a, toBase: 8, toBits: 30);

        map["HEX2BIN"] = static (c, s, a) => FnBaseToBase(c, s, a, fromBase: 16, fromBits: 40, toBase: 2, toBits: 10);
        map["HEX2DEC"] = static (c, s, a) => FnBaseToDec(c, s, a, fromBase: 16, bits: 40);
        map["HEX2OCT"] = static (c, s, a) => FnBaseToBase(c, s, a, fromBase: 16, fromBits: 40, toBase: 8, toBits: 30);

        map["OCT2BIN"] = static (c, s, a) => FnBaseToBase(c, s, a, fromBase: 8, fromBits: 30, toBase: 2, toBits: 10);
        map["OCT2DEC"] = static (c, s, a) => FnBaseToDec(c, s, a, fromBase: 8, bits: 30);
        map["OCT2HEX"] = static (c, s, a) => FnBaseToBase(c, s, a, fromBase: 8, fromBits: 30, toBase: 16, toBits: 40);

        map["BITAND"] = static (c, s, a) => FnBitBinary(c, s, a, op: 0);
        map["BITOR"] = static (c, s, a) => FnBitBinary(c, s, a, op: 1);
        map["BITXOR"] = static (c, s, a) => FnBitBinary(c, s, a, op: 2);
        map["BITLSHIFT"] = static (c, s, a) => FnBitShift(c, s, a, left: true);
        map["BITRSHIFT"] = static (c, s, a) => FnBitShift(c, s, a, left: false);

        map["DELTA"] = FnDelta;
        map["GESTEP"] = FnGeStep;
        map["ERF"] = FnErf;
        map["ERF.PRECISE"] = FnErfPrecise;
        map["ERFC"] = FnErfc;
        map["ERFC.PRECISE"] = FnErfc;
    }

    private static FormulaValue FnBaseToDec(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        int fromBase,
        int bits)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(v, item =>
        {
            if (item.IsError) return item;
            if (!TryParseSignedBase(item, fromBase, bits, out long signedVal, out string? err))
                return FormulaValue.FromError(err!);
            return FormulaValue.FromNumber(signedVal);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnDecToBase(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        int toBase,
        int toBits)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet);
        if (v.IsError) return v;
        if (!TryReadEngineeringNumber(v, out double num, out string? nErr))
            return FormulaValue.FromError(nErr!);

        double truncated = Math.Truncate(num);
        long minVal = -(1L << (toBits - 1));
        long maxVal = (1L << (toBits - 1)) - 1;
        if (truncated < minVal || truncated > maxVal)
            return FormulaValue.FromError(FormulaValue.NumError);

        if (!TryReadOptionalPlaces(ctx, sheet, args, out int? places, out FormulaValue? pErr))
            return pErr!.Value;

        return FormatSignedBase((long)truncated, toBase, toBits, places);
    }

    private static FormulaValue FnBaseToBase(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        int fromBase,
        int fromBits,
        int toBase,
        int toBits)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet);
        if (v.IsError) return v;
        if (!TryParseSignedBase(v, fromBase, fromBits, out long signedVal, out string? err))
            return FormulaValue.FromError(err!);

        if (!TryReadOptionalPlaces(ctx, sheet, args, out int? places, out FormulaValue? pErr))
            return pErr!.Value;

        return FormatSignedBase(signedVal, toBase, toBits, places);
    }

    private static bool TryParseSignedBase(FormulaValue val, int radix, int bits, out long signedVal, out string? errorCode)
    {
        signedVal = 0;
        errorCode = null;
        if (val.Kind == FormulaValueKind.Boolean) { errorCode = FormulaValue.ValueError; return false; }

        string raw;
        if (val.Kind == FormulaValueKind.Empty)
        {
            raw = "0";
        }
        else if (val.Kind == FormulaValueKind.Number)
        {
            double n = val.NumberValue;
            if (n < 0 || Math.Truncate(n) != n || n >= 1e10)
            {
                errorCode = FormulaValue.NumError;
                return false;
            }
            raw = ((long)n).ToString(CultureInfo.InvariantCulture);
        }
        else if (val.Kind == FormulaValueKind.Text)
        {
            raw = val.TextValue.Trim();
            if (raw.Length == 0) { errorCode = FormulaValue.NumError; return false; }
        }
        else
        {
            errorCode = FormulaValue.ValueError;
            return false;
        }

        if (raw.Length > 10) { errorCode = FormulaValue.NumError; return false; }

        ulong acc = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            int digit = CharToDigit(raw[i]);
            if (digit < 0 || digit >= radix) { errorCode = FormulaValue.NumError; return false; }
            acc = (acc * (ulong)radix) + (ulong)digit;
        }

        ulong signBit = 1UL << (bits - 1);
        ulong modulus = 1UL << bits;
        if (raw.Length == 10 && (acc & signBit) != 0)
        {
            signedVal = (long)acc - (long)modulus;
        }
        else
        {
            signedVal = (long)acc;
        }
        return true;
    }

    private static int CharToDigit(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'F' => c - 'A' + 10,
        >= 'a' and <= 'f' => c - 'a' + 10,
        _ => -1
    };

    private static bool TryReadOptionalPlaces(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        out int? places,
        out FormulaValue? error)
    {
        places = null;
        error = null;
        if (args.Count < 2 || args[1] is FormulaOmittedArgumentExpression) return true;

        FormulaValue pv = ctx.Eval(args[1], sheet);
        if (pv.IsError) { error = pv; return false; }
        if (!TryReadEngineeringNumber(pv, out double pd, out string? nErr))
        {
            error = FormulaValue.FromError(nErr!);
            return false;
        }

        int p = (int)Math.Truncate(pd);
        if (p <= 0 || p > 10)
        {
            error = FormulaValue.FromError(FormulaValue.NumError);
            return false;
        }
        places = p;
        return true;
    }

    private static FormulaValue FormatSignedBase(long value, int toBase, int toBits, int? places)
    {
        long minVal = -(1L << (toBits - 1));
        long maxVal = (1L << (toBits - 1)) - 1;
        if (value < minVal || value > maxVal) return FormulaValue.FromError(FormulaValue.NumError);

        if (value < 0)
        {
            long masked = value & ((1L << toBits) - 1);
            string negStr = Convert.ToString(masked, toBase).ToUpperInvariant().PadLeft(10, '0');
            return FormulaValue.FromText(negStr);
        }

        string posStr = Convert.ToString(value, toBase).ToUpperInvariant();
        if (places.HasValue)
        {
            if (places.Value < posStr.Length) return FormulaValue.FromError(FormulaValue.NumError);
            posStr = posStr.PadLeft(places.Value, '0');
        }
        return FormulaValue.FromText(posStr);
    }

    private static FormulaValue FnBitBinary(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, int op)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue va = ctx.Eval(args[0], sheet);
        FormulaValue vb = ctx.Eval(args[1], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(va, vb, (a, b) =>
        {
            if (!TryReadBitOperand(a, out long la, out string? ea)) return FormulaValue.FromError(ea!);
            if (!TryReadBitOperand(b, out long lb, out string? eb)) return FormulaValue.FromError(eb!);
            long res = op switch
            {
                0 => la & lb,
                1 => la | lb,
                _ => la ^ lb
            };
            return FormulaValue.FromNumber(res);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnBitShift(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool left)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue vn = ctx.Eval(args[0], sheet);
        FormulaValue vs = ctx.Eval(args[1], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(vn, vs, (nVal, sVal) =>
        {
            if (!TryReadBitOperand(nVal, out long num, out string? en)) return FormulaValue.FromError(en!);
            if (!TryReadEngineeringNumber(sVal, out double sd, out string? es)) return FormulaValue.FromError(es!);
            if (Math.Truncate(sd) != sd || sd < -53 || sd > 53) return FormulaValue.FromError(FormulaValue.NumError);

            int shift = (int)sd;
            if (!left) shift = -shift;

            if (shift == 0) return FormulaValue.FromNumber(num);
            if (shift > 0)
            {
                if (num == 0) return FormulaValue.FromNumber(0);
                if (shift >= 48 || num > (MaxBitValue >> shift)) return FormulaValue.FromError(FormulaValue.NumError);
                return FormulaValue.FromNumber(num << shift);
            }

            int rShift = -shift;
            return FormulaValue.FromNumber(rShift >= 48 ? 0L : (num >> rShift));
        }, ctx.Options.MaxArrayElements);
    }

    private static bool TryReadBitOperand(FormulaValue val, out long result, out string? errorCode)
    {
        result = 0;
        errorCode = null;
        if (!TryReadEngineeringNumber(val, out double d, out errorCode)) return false;
        if (d < 0 || d > MaxBitValue || Math.Truncate(d) != d)
        {
            errorCode = FormulaValue.NumError;
            return false;
        }
        result = (long)d;
        return true;
    }

    private static FormulaValue FnDelta(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v1 = ctx.Eval(args[0], sheet);
        FormulaValue v2 = args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[1], sheet)
            : FormulaValue.FromNumber(0.0);

        return SpreadsheetFormulaEvaluator.BroadcastBinary(v1, v2, static (a, b) =>
        {
            if (!TryReadEngineeringNumber(a, out double da, out string? ea)) return FormulaValue.FromError(ea!);
            if (!TryReadEngineeringNumber(b, out double db, out string? eb)) return FormulaValue.FromError(eb!);
            return FormulaValue.FromNumber(da == db ? 1.0 : 0.0);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnGeStep(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v1 = ctx.Eval(args[0], sheet);
        FormulaValue v2 = args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[1], sheet)
            : FormulaValue.FromNumber(0.0);

        return SpreadsheetFormulaEvaluator.BroadcastBinary(v1, v2, static (a, b) =>
        {
            if (!TryReadEngineeringNumber(a, out double da, out string? ea)) return FormulaValue.FromError(ea!);
            if (!TryReadEngineeringNumber(b, out double db, out string? eb)) return FormulaValue.FromError(eb!);
            return FormulaValue.FromNumber(da >= db ? 1.0 : 0.0);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnErf(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue vLow = ctx.Eval(args[0], sheet);
        if (args.Count == 1 || args[1] is FormulaOmittedArgumentExpression)
        {
            return SpreadsheetFormulaEvaluator.BroadcastUnary(vLow, static a =>
            {
                if (a.IsError) return a;
                if (!TryReadEngineeringNumber(a, out double x, out string? e)) return FormulaValue.FromError(e!);
                return FormulaValue.FromNumber(ComputeErf(x));
            }, ctx.Options.MaxArrayElements);
        }

        FormulaValue vHigh = ctx.Eval(args[1], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(vLow, vHigh, static (a, b) =>
        {
            if (!TryReadEngineeringNumber(a, out double low, out string? ea)) return FormulaValue.FromError(ea!);
            if (!TryReadEngineeringNumber(b, out double high, out string? eb)) return FormulaValue.FromError(eb!);
            return FormulaValue.FromNumber(ComputeErf(high) - ComputeErf(low));
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnErfPrecise(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(v, static a =>
        {
            if (a.IsError) return a;
            if (!TryReadEngineeringNumber(a, out double x, out string? e)) return FormulaValue.FromError(e!);
            return FormulaValue.FromNumber(ComputeErf(x));
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnErfc(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(v, static a =>
        {
            if (a.IsError) return a;
            if (!TryReadEngineeringNumber(a, out double x, out string? e)) return FormulaValue.FromError(e!);
            return FormulaValue.FromNumber(ComputeErfc(x));
        }, ctx.Options.MaxArrayElements);
    }

    internal static bool TryReadEngineeringNumber(FormulaValue val, out double number, out string? errorCode)
    {
        number = 0.0;
        errorCode = null;
        if (val.IsError) { errorCode = val.ErrorCode; return false; }
        if (val.Kind == FormulaValueKind.Boolean) { errorCode = FormulaValue.ValueError; return false; }
        if (val.Kind == FormulaValueKind.Empty) { number = 0.0; return true; }
        if (val.Kind == FormulaValueKind.Number && double.IsFinite(val.NumberValue)) { number = val.NumberValue; return true; }
        if (val.Kind == FormulaValueKind.Text &&
            double.TryParse(val.TextValue.AsSpan().Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out number) &&
            double.IsFinite(number))
        {
            return true;
        }
        errorCode = FormulaValue.ValueError;
        return false;
    }

    internal static double ComputeErf(double x)
    {
        if (x == 0.0) return 0.0;
        if (x < 0.0) return -ComputeErf(-x);
        if (x > 6.0) return 1.0;
        if (x > 2.0) return 1.0 - ComputeErfcContinuedFraction(x);
        return ComputeErfSeries(x);
    }

    internal static double ComputeErfc(double x)
    {
        if (x == 0.0) return 1.0;
        if (x < 0.0) return 2.0 - ComputeErfc(-x);
        if (x > 27.3) return 0.0;
        if (x > 2.0) return ComputeErfcContinuedFraction(x);
        return 1.0 - ComputeErfSeries(x);
    }

    private static double ComputeErfSeries(double x)
    {
        double x2 = 2.0 * x * x;
        double term = x;
        double sum = x;
        for (int k = 1; k <= 200; k++)
        {
            term *= x2 / (2 * k + 1);
            sum += term;
            if (term <= 1e-16 * sum) break;
        }
        return (2.0 / SqrtPi) * Math.Exp(-x * x) * sum;
    }

    private static double ComputeErfcContinuedFraction(double z)
    {
        const double tiny = 1e-30;
        double f = z;
        double c = z;
        double d = 0.0;
        for (int k = 1; k <= 200; k++)
        {
            double a = k * 0.5;
            d = z + (a * d);
            if (Math.Abs(d) < tiny) d = tiny;
            d = 1.0 / d;

            c = z + (a / c);
            if (Math.Abs(c) < tiny) c = tiny;

            double delta = c * d;
            f *= delta;
            if (Math.Abs(delta - 1.0) < 1e-15) break;
        }

        return (Math.Exp(-z * z) / SqrtPi) / f;
    }
}
