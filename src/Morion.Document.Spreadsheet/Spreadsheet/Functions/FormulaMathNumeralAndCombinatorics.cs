using System;
using System.Collections.Generic;
using System.Text;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Excel combinatorics, number theory (<c>FACT</c>, <c>COMBIN</c>, <c>PERMUT</c>, <c>GCD</c>, <c>LCM</c>, <c>MULTINOMIAL</c>),
/// power series (<c>SERIESSUM</c>), and numeral base/Roman conversion (<c>ROMAN</c>, <c>ARABIC</c>, <c>BASE</c>, <c>DECIMAL</c>) functions.
/// </summary>
internal static class FormulaMathNumeralAndCombinatorics
{
    private const string BaseDigits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private static readonly (int Value, string Symbol, int MinForm)[] RomanTable =
    [
        (1000, "M", 0), (999, "IM", 4), (995, "VM", 3), (990, "XM", 2), (950, "LM", 1), (900, "CM", 0),
        (500, "D", 0), (499, "ID", 4), (495, "VD", 3), (490, "XD", 2), (450, "LD", 1), (400, "CD", 0),
        (100, "C", 0), (99, "IC", 2), (95, "VC", 1), (90, "XC", 0),
        (50, "L", 0), (49, "IL", 2), (45, "VL", 1), (40, "XL", 0),
        (10, "X", 0), (9, "IX", 0), (5, "V", 0), (4, "IV", 0), (1, "I", 0)
    ];

    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["FACT"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, FactScalar);
        map["FACTDOUBLE"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, FactDoubleScalar);
        map["COMBIN"] = static (c, s, a) => FormulaMathFunctions.BinaryMath(c, s, a, CombinScalar);
        map["COMBINA"] = static (c, s, a) => FormulaMathFunctions.BinaryMath(c, s, a, CombinAScalar);
        map["PERMUT"] = static (c, s, a) => FormulaMathFunctions.BinaryMath(c, s, a, PermutScalar);
        map["PERMUTATIONA"] = static (c, s, a) => FormulaMathFunctions.BinaryMath(c, s, a, PermutAScalar);
        map["GCD"] = FnGcd;
        map["LCM"] = FnLcm;
        map["MULTINOMIAL"] = FnMultinomial;
        map["SERIESSUM"] = FnSeriesSum;
        map["ROMAN"] = FnRoman;
        map["ARABIC"] = FnArabic;
        map["BASE"] = FnBase;
        map["DECIMAL"] = FnDecimal;
    }

    private static FormulaValue FactScalar(double x)
    {
        if (x < 0.0 || !double.IsFinite(x)) return FormulaValue.FromError(FormulaValue.NumError);
        double nt = Math.Truncate(x);
        if (nt > 170.0) return FormulaValue.FromError(FormulaValue.NumError);
        int n = (int)nt;
        double res = 1.0;
        for (int i = 2; i <= n; i++) res *= i;
        return FormulaValue.FromNumber(res);
    }

    private static FormulaValue FactDoubleScalar(double x)
    {
        if (x < -1.0 || !double.IsFinite(x)) return FormulaValue.FromError(FormulaValue.NumError);
        double nt = Math.Truncate(x);
        if (nt > 301.0) return FormulaValue.FromError(FormulaValue.NumError);
        int n = (int)nt;
        if (n <= 0) return FormulaValue.FromNumber(1.0);
        double res = 1.0;
        for (int i = n; i >= 2; i -= 2)
        {
            res *= i;
            if (double.IsInfinity(res)) return FormulaValue.FromError(FormulaValue.NumError);
        }
        return FormulaValue.FromNumber(res);
    }

    private static FormulaValue CombinScalar(double nd, double kd)
    {
        if (nd < 0.0 || kd < 0.0 || !double.IsFinite(nd) || !double.IsFinite(kd))
            return FormulaValue.FromError(FormulaValue.NumError);
        double nt = Math.Truncate(nd);
        double kt = Math.Truncate(kd);
        if (kt > nt || nt >= 9007199254740992.0) return FormulaValue.FromError(FormulaValue.NumError);
        return FormulaValue.FromNumber(ComputeCombin((long)nt, (long)kt));
    }

    private static FormulaValue CombinAScalar(double nd, double kd)
    {
        if (nd < 0.0 || kd < 0.0 || !double.IsFinite(nd) || !double.IsFinite(kd))
            return FormulaValue.FromError(FormulaValue.NumError);
        double nt = Math.Truncate(nd);
        double kt = Math.Truncate(kd);
        if (nt == 0.0 && kt == 0.0) return FormulaValue.FromNumber(1.0);
        if (nt == 0.0) return FormulaValue.FromError(FormulaValue.NumError);
        if (kt == 0.0 || nt == 1.0) return FormulaValue.FromNumber(1.0);
        if (nt >= 4_503_599_627_370_496.0 || kt >= 4_503_599_627_370_496.0)
            return FormulaValue.FromError(FormulaValue.NumError);
        long n = (long)nt;
        long k = (long)kt;
        return FormulaValue.FromNumber(ComputeCombin(n + k - 1L, k));
    }

    internal static double ComputeCombin(long n, long k)
    {
        if (k < 0 || k > n) return double.NaN;
        k = Math.Min(k, n - k);
        if (k == 0) return 1.0;
        double res = 1.0;
        for (long i = 1; i <= k; i++)
        {
            res = res * (n - k + i) / i;
            if (double.IsInfinity(res)) return double.NaN;
        }
        return Math.Round(res);
    }

    private static FormulaValue PermutScalar(double nd, double kd)
    {
        if (nd < 0.0 || kd < 0.0 || !double.IsFinite(nd) || !double.IsFinite(kd))
            return FormulaValue.FromError(FormulaValue.NumError);
        double nt = Math.Truncate(nd);
        double kt = Math.Truncate(kd);
        if (kt > nt) return FormulaValue.FromError(FormulaValue.NumError);
        if (kt == 0.0) return FormulaValue.FromNumber(1.0);
        if (nt >= 9007199254740992.0) return FormulaValue.FromError(FormulaValue.NumError);
        long n = (long)nt;
        long k = (long)kt;
        double res = 1.0;
        for (long i = 0; i < k; i++)
        {
            res *= (n - i);
            if (double.IsInfinity(res)) return FormulaValue.FromError(FormulaValue.NumError);
        }
        return FormulaValue.FromNumber(res);
    }

    private static FormulaValue PermutAScalar(double nd, double kd)
    {
        if (nd < 0.0 || kd < 0.0 || !double.IsFinite(nd) || !double.IsFinite(kd))
            return FormulaValue.FromError(FormulaValue.NumError);
        double nt = Math.Truncate(nd);
        double kt = Math.Truncate(kd);
        if (nt == 0.0 && kt == 0.0) return FormulaValue.FromNumber(1.0);
        if (kt == 0.0 || nt == 1.0) return FormulaValue.FromNumber(1.0);
        if (nt == 0.0) return FormulaValue.FromNumber(0.0);
        return FormulaValue.FromNumber(Math.Pow(nt, kt));
    }

    private static FormulaValue FnGcd(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        var nums = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, args, nums) is { } err) return err;
        if (nums.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);
        long acc = 0;
        for (int i = 0; i < nums.Count; i++)
        {
            if (nums[i] < 0.0 || nums[i] >= 9007199254740992.0) return FormulaValue.FromError(FormulaValue.NumError);
            acc = GcdLong(acc, (long)Math.Truncate(nums[i]));
        }
        return FormulaValue.FromNumber(acc);
    }

    private static FormulaValue FnLcm(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        var nums = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, args, nums) is { } err) return err;
        if (nums.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);
        long acc = 1;
        for (int i = 0; i < nums.Count; i++)
        {
            if (nums[i] < 0.0 || nums[i] >= 9007199254740992.0) return FormulaValue.FromError(FormulaValue.NumError);
            long v = (long)Math.Truncate(nums[i]);
            if (v == 0) return FormulaValue.FromNumber(0.0);
            long g = GcdLong(acc, v);
            double next = (double)(acc / g) * v;
            if (next >= 9007199254740992.0) return FormulaValue.FromError(FormulaValue.NumError);
            acc = (long)next;
        }
        return FormulaValue.FromNumber(acc);
    }

    private static long GcdLong(long a, long b)
    {
        while (b != 0)
        {
            long t = a % b;
            a = b;
            b = t;
        }
        return a;
    }

    private static FormulaValue FnMultinomial(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        var nums = new List<double>();
        if (SpreadsheetFormulaEvaluator.CollectNumbers(ctx, sheet, args, nums) is { } err) return err;
        if (nums.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);

        double result = 1.0;
        long runningSum = 0;
        for (int i = 0; i < nums.Count; i++)
        {
            if (nums[i] < 0.0 || nums[i] >= 9007199254740992.0) return FormulaValue.FromError(FormulaValue.NumError);
            long k = (long)Math.Truncate(nums[i]);
            if (runningSum > long.MaxValue - k) return FormulaValue.FromError(FormulaValue.NumError);
            runningSum += k;
            double c = ComputeCombin(runningSum, k);
            if (double.IsNaN(c)) return FormulaValue.FromError(FormulaValue.NumError);
            result *= c;
            if (double.IsInfinity(result)) return FormulaValue.FromError(FormulaValue.NumError);
        }
        return FormulaValue.FromNumber(Math.Round(result));
    }

    private static FormulaValue FnSeriesSum(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double x, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double n, out err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double m, out err)) return err!.Value;
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[3], sheet, out FormulaValue[,]? coeffArr, out err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        double sum = 0.0;
        int idx = 0;
        for (int r = 0; r < coeffArr!.GetLength(0); r++)
        {
            for (int c = 0; c < coeffArr.GetLength(1); c++)
            {
                FormulaValue cv = coeffArr[r, c];
                if (cv.IsError) return cv;
                if (!cv.TryAsNumber(out double a)) return FormulaValue.FromError(FormulaValue.ValueError);
                double power = Math.Pow(x, n + idx * m);
                if (double.IsNaN(power) || double.IsInfinity(power)) return FormulaValue.FromError(FormulaValue.NumError);
                sum += a * power;
                idx++;
            }
        }
        return FormulaValue.FromNumber(sum);
    }

    private static FormulaValue FnRoman(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double nd, out FormulaValue? err)) return err!.Value;
        double nt = Math.Truncate(nd);
        if (nt is < 0.0 or > 3999.0 || !double.IsFinite(nt)) return FormulaValue.FromError(FormulaValue.ValueError);
        int num = (int)nt;

        int form = 0;
        if (args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue fv = ctx.Eval(args[1], sheet);
            if (fv.Kind == FormulaValueKind.Array) fv = fv.AsScalar();
            if (fv.IsError) return fv;
            if (fv.Kind == FormulaValueKind.Boolean) form = fv.BooleanValue ? 0 : 4;
            else if (fv.TryAsNumber(out double fd))
            {
                double ft = Math.Truncate(fd);
                if (ft is < 0.0 or > 4.0 || !double.IsFinite(ft)) return FormulaValue.FromError(FormulaValue.ValueError);
                form = (int)ft;
            }
            else return FormulaValue.FromError(FormulaValue.ValueError);
        }

        if (num == 0) return FormulaValue.FromText(string.Empty);
        var sb = new StringBuilder(16);
        for (int i = 0; i < RomanTable.Length && num > 0; i++)
        {
            if (RomanTable[i].MinForm > form) continue;
            while (num >= RomanTable[i].Value)
            {
                sb.Append(RomanTable[i].Symbol);
                num -= RomanTable[i].Value;
            }
        }
        return FormulaValue.FromText(sb.ToString());
    }

    private static FormulaValue FnArabic(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(v, static item =>
        {
            if (item.IsError) return item;
            ReadOnlySpan<char> s = item.AsString().AsSpan().Trim();
            if (s.IsEmpty) return FormulaValue.FromNumber(0.0);
            bool negative = false;
            if (s[0] == '-')
            {
                negative = true;
                s = s[1..].TrimStart();
                if (s.IsEmpty) return FormulaValue.FromError(FormulaValue.ValueError);
            }

            int total = 0;
            int runSum = 0;
            int prevVal = 0;
            for (int i = 0; i < s.Length; i++)
            {
                int val = RomanCharValue(char.ToUpperInvariant(s[i]));
                if (val == 0) return FormulaValue.FromError(FormulaValue.ValueError);

                if (prevVal == 0) runSum = val;
                else if (val == prevVal) runSum += val;
                else if (val > prevVal) { total -= runSum; runSum = val; }
                else { total += runSum; runSum = val; }
                prevVal = val;
            }
            total += runSum;
            return FormulaValue.FromNumber(negative ? -total : total);
        }, ctx.Options.MaxArrayElements);
    }

    private static int RomanCharValue(char c) => c switch
    {
        'I' => 1, 'V' => 5, 'X' => 10, 'L' => 50, 'C' => 100, 'D' => 500, 'M' => 1000, _ => 0
    };

    private static FormulaValue FnBase(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[0], out double nd, out FormulaValue? err)) return err!.Value;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double rd, out err)) return err!.Value;
        int minLen = 0;
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double md, out err)) return err!.Value;
            if (md < 0.0 || md > 255.0) return FormulaValue.FromError(FormulaValue.NumError);
            minLen = (int)Math.Truncate(md);
        }

        if (nd < 0.0 || nd >= 9007199254740992.0) return FormulaValue.FromError(FormulaValue.NumError);
        double rt = Math.Truncate(rd);
        if (rt is < 2.0 or > 36.0 || !double.IsFinite(rt)) return FormulaValue.FromError(FormulaValue.NumError);
        int radix = (int)rt;

        long n = (long)Math.Truncate(nd);
        Span<char> buf = stackalloc char[64];
        int pos = buf.Length;
        if (n == 0)
        {
            buf[--pos] = '0';
        }
        else
        {
            while (n > 0)
            {
                buf[--pos] = BaseDigits[(int)(n % radix)];
                n /= radix;
            }
        }

        string raw = new(buf[pos..]);
        return FormulaValue.FromText(raw.Length < minLen ? raw.PadLeft(minLen, '0') : raw);
    }

    private static FormulaValue FnDecimal(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue tv = ctx.Eval(args[0], sheet);
        if (tv.Kind == FormulaValueKind.Array) tv = tv.AsScalar();
        if (tv.IsError) return tv;
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[1], out double rd, out FormulaValue? err)) return err!.Value;

        double rt = Math.Truncate(rd);
        if (rt is < 2.0 or > 36.0 || !double.IsFinite(rt)) return FormulaValue.FromError(FormulaValue.NumError);
        int radix = (int)rt;

        ReadOnlySpan<char> text = tv.AsString().AsSpan().Trim();
        if (text.Length > 255) return FormulaValue.FromError(FormulaValue.ValueError);
        if (text.IsEmpty) return FormulaValue.FromNumber(0.0);

        double acc = 0.0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = char.ToUpperInvariant(text[i]);
            int digit = c is >= '0' and <= '9' ? c - '0'
                : (c is >= 'A' and <= 'Z' ? c - 'A' + 10 : -1);
            if (digit < 0 || digit >= radix) return FormulaValue.FromError(FormulaValue.NumError);
            acc = acc * radix + digit;
        }
        return FormulaValue.FromNumber(acc);
    }
}
