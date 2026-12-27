using System.Globalization;

namespace Morion.Document.Markdown.Core.ColorCodes;

public static partial class MarkdownColorCodeEngine
{
    private const NumberStyles DecimalNumberStyles =
        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    private static ParsedChannels? ParseHexSpan(ReadOnlySpan<char> span)
    {
        if (span.Length == 0 || span[0] != '#') return null;

        ReadOnlySpan<char> d = span[1..];
        switch (d.Length)
        {
            case 3:
                int nr = HexNibble(d[0]);
                int ng = HexNibble(d[1]);
                int nb = HexNibble(d[2]);
                if ((nr | ng | nb) < 0) return null;
                return new ParsedChannels(byte.MaxValue, (byte)((nr << 4) | nr), (byte)((ng << 4) | ng), (byte)((nb << 4) | nb), ColorCodeFormat.Hex3);

            case 6:
                if (!TryHexByte(d[0], d[1], out byte r6) ||
                    !TryHexByte(d[2], d[3], out byte g6) ||
                    !TryHexByte(d[4], d[5], out byte b6)) return null;
                return new ParsedChannels(byte.MaxValue, r6, g6, b6, ColorCodeFormat.Hex6);

            case 8:
                // 8 位色碼遵循標準 WinUI／WPF／XAML .NET #AARRGGBB 順序
                if (!TryHexByte(d[0], d[1], out byte a8) ||
                    !TryHexByte(d[2], d[3], out byte r8) ||
                    !TryHexByte(d[4], d[5], out byte g8) ||
                    !TryHexByte(d[6], d[7], out byte b8)) return null;
                return new ParsedChannels(a8, r8, g8, b8, ColorCodeFormat.Hex8Argb);

            default:
                return null;
        }
    }

    private static ParsedChannels? ParseFunctionalColorSpan(ReadOnlySpan<char> span, bool allowExtendedHueUnits)
    {
        if (span.Length < 8 || span[^1] != ')') return null;
        int openParen = span.IndexOf('(');
        if (openParen < 3 || openParen >= span.Length - 2) return null;

        ReadOnlySpan<char> name = span[..openParen];
        ReadOnlySpan<char> args = span.Slice(openParen + 1, span.Length - openParen - 2).Trim();
        if (args.IsEmpty) return null;

        if (name.Equals("rgb", StringComparison.OrdinalIgnoreCase)) return ParseRgbArgs(args, requireAlpha: false);
        if (name.Equals("rgba", StringComparison.OrdinalIgnoreCase)) return ParseRgbArgs(args, requireAlpha: true);
        if (name.Equals("hsl", StringComparison.OrdinalIgnoreCase)) return ParseHslArgs(args, requireAlpha: false, allowExtendedHueUnits);
        if (name.Equals("hsla", StringComparison.OrdinalIgnoreCase)) return ParseHslArgs(args, requireAlpha: true, allowExtendedHueUnits);
        return null;
    }

    private static ParsedChannels? ParseRgbArgs(ReadOnlySpan<char> args, bool requireAlpha)
    {
        if (!TrySplitColorArgs(args, requireAlpha, out var c0, out var c1, out var c2, out var alphaToken, out bool hasAlpha))
        {
            return null;
        }

        if (!TryParseRgbChannel(c0, out byte r) ||
            !TryParseRgbChannel(c1, out byte g) ||
            !TryParseRgbChannel(c2, out byte b))
        {
            return null;
        }

        if (!hasAlpha) return new ParsedChannels(byte.MaxValue, r, g, b, ColorCodeFormat.Rgb);
        return TryParseAlphaChannel(alphaToken, out byte a)
            ? new ParsedChannels(a, r, g, b, ColorCodeFormat.Rgba)
            : null;
    }

    private static ParsedChannels? ParseHslArgs(ReadOnlySpan<char> args, bool requireAlpha, bool allowExtendedHueUnits)
    {
        if (!TrySplitColorArgs(args, requireAlpha, out var hToken, out var sToken, out var lToken, out var alphaToken, out bool hasAlpha))
        {
            return null;
        }

        if (!TryParseHueDegrees(hToken, allowExtendedHueUnits, out double hueDeg) ||
            !TryParsePercentage(sToken, out double satPct) ||
            !TryParsePercentage(lToken, out double lightPct))
        {
            return null;
        }

        ConvertHslToRgb(hueDeg, satPct / 100.0, lightPct / 100.0, out byte r, out byte g, out byte b);
        if (!hasAlpha) return new ParsedChannels(byte.MaxValue, r, g, b, ColorCodeFormat.Hsl);
        return TryParseAlphaChannel(alphaToken, out byte a)
            ? new ParsedChannels(a, r, g, b, ColorCodeFormat.Hsla)
            : null;
    }

    private static bool TrySplitColorArgs(
        ReadOnlySpan<char> args,
        bool requireAlpha,
        out ReadOnlySpan<char> part0,
        out ReadOnlySpan<char> part1,
        out ReadOnlySpan<char> part2,
        out ReadOnlySpan<char> alphaPart,
        out bool hasAlpha)
    {
        part0 = part1 = part2 = alphaPart = default;
        hasAlpha = false;

        int c0 = args.IndexOf(',');
        if (c0 >= 0)
        {
            if (args.IndexOf('/') >= 0) return false;

            part0 = args[..c0].Trim();
            int afterC0 = c0 + 1;
            int c1Rel = args[afterC0..].IndexOf(',');
            if (c1Rel < 0) return false;

            int c1 = afterC0 + c1Rel;
            part1 = args[afterC0..c1].Trim();
            if (part0.IsEmpty || part1.IsEmpty || ContainsWhitespace(part0) || ContainsWhitespace(part1))
            {
                return false;
            }

            int afterC1 = c1 + 1;
            int c2Rel = args[afterC1..].IndexOf(',');
            if (c2Rel < 0)
            {
                if (requireAlpha) return false;
                part2 = args[afterC1..].Trim();
                return !part2.IsEmpty && !ContainsWhitespace(part2);
            }

            if (!requireAlpha) return false;
            int c2 = afterC1 + c2Rel;
            part2 = args[afterC1..c2].Trim();
            alphaPart = args[(c2 + 1)..].Trim();
            if (part2.IsEmpty || alphaPart.IsEmpty || alphaPart.IndexOf(',') >= 0 ||
                ContainsWhitespace(part2) || ContainsWhitespace(alphaPart))
            {
                return false;
            }

            hasAlpha = true;
            return true;
        }

        int slashIdx = args.IndexOf('/');
        int channelsEnd;
        if (slashIdx >= 0)
        {
            channelsEnd = slashIdx;
            alphaPart = args[(slashIdx + 1)..].Trim();
            if (alphaPart.IsEmpty || alphaPart.IndexOf('/') >= 0 || ContainsWhitespace(alphaPart)) return false;
            hasAlpha = true;
        }
        else
        {
            if (requireAlpha) return false;
            channelsEnd = args.Length;
        }

        if (!TryFindWhitespaceTokenRange(args, 0, channelsEnd, out int s0, out int e0) ||
            !TryFindWhitespaceTokenRange(args, e0, channelsEnd, out int s1, out int e1) ||
            !TryFindWhitespaceTokenRange(args, e1, channelsEnd, out int s2, out int e2) ||
            TryFindWhitespaceTokenRange(args, e2, channelsEnd, out _, out _))
        {
            return false;
        }

        part0 = args[s0..e0];
        part1 = args[s1..e1];
        part2 = args[s2..e2];
        return true;
    }

    private static bool TryFindWhitespaceTokenRange(
        ReadOnlySpan<char> source,
        int searchStart,
        int searchEnd,
        out int tokenStart,
        out int tokenEnd)
    {
        int i = searchStart;
        while (i < searchEnd && char.IsWhiteSpace(source[i])) i++;
        if (i >= searchEnd)
        {
            tokenStart = 0;
            tokenEnd = 0;
            return false;
        }

        tokenStart = i;
        while (i < searchEnd && !char.IsWhiteSpace(source[i])) i++;
        tokenEnd = i;
        return tokenEnd > tokenStart;
    }

    private static bool ContainsWhitespace(ReadOnlySpan<char> span)
    {
        for (int i = 0; i < span.Length; i++)
        {
            if (char.IsWhiteSpace(span[i])) return true;
        }

        return false;
    }

    private static bool TryParseRgbChannel(ReadOnlySpan<char> token, out byte channel)
    {
        channel = 0;
        if (token.IsEmpty || token[0] is '-' or '+') return false;
        if (token[^1] == '%')
        {
            if (!TryParsePercentage(token, out double pct)) return false;
            channel = RoundToByte(pct * 2.55);
            return true;
        }

        if (!char.IsAsciiDigit(token[^1]) ||
            !double.TryParse(token, DecimalNumberStyles, CultureInfo.InvariantCulture, out double value) ||
            !double.IsFinite(value) || value is < 0.0 or > 255.0)
        {
            return false;
        }

        channel = RoundToByte(value);
        return true;
    }

    private static bool TryParseAlphaChannel(ReadOnlySpan<char> token, out byte alpha)
    {
        alpha = byte.MaxValue;
        if (token.IsEmpty || token[0] is '-' or '+') return false;
        if (token[^1] == '%')
        {
            if (!TryParsePercentage(token, out double pct)) return false;
            alpha = RoundToByte((pct / 100.0) * 255.0);
            return true;
        }

        if (!char.IsAsciiDigit(token[^1]) ||
            !double.TryParse(token, DecimalNumberStyles, CultureInfo.InvariantCulture, out double value) ||
            !double.IsFinite(value) || value is < 0.0 or > 1.0)
        {
            return false;
        }

        alpha = RoundToByte(value * 255.0);
        return true;
    }

    private static bool TryParsePercentage(ReadOnlySpan<char> token, out double percent)
    {
        percent = 0;
        if (token.Length < 2 || token[^1] != '%' || token[0] is '-' or '+') return false;
        ReadOnlySpan<char> inner = token[..^1];
        if (inner.IsEmpty || !char.IsAsciiDigit(inner[^1]) ||
            !double.TryParse(inner, DecimalNumberStyles, CultureInfo.InvariantCulture, out double value) ||
            !double.IsFinite(value) || value is < 0.0 or > 100.0)
        {
            return false;
        }

        percent = value;
        return true;
    }

    private static bool TryParseHueDegrees(ReadOnlySpan<char> token, bool allowExtendedHueUnits, out double degrees)
    {
        degrees = 0;
        if (token.IsEmpty) return false;

        if (!allowExtendedHueUnits)
        {
            ReadOnlySpan<char> strictSpan = token.EndsWith("deg", StringComparison.OrdinalIgnoreCase)
                ? token[..^3]
                : token;
            if (strictSpan.IsEmpty || strictSpan[0] is '-' or '+' || !char.IsAsciiDigit(strictSpan[^1]) ||
                !double.TryParse(strictSpan, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double strictRaw) ||
                !double.IsFinite(strictRaw) || strictRaw < 0.0 || strictRaw > 360.0)
            {
                return false;
            }

            degrees = strictRaw >= 360.0 ? 0.0 : strictRaw;
            return true;
        }

        (double mult, int suffixLen) = token switch
        {
            _ when token.EndsWith("turn", StringComparison.OrdinalIgnoreCase) => (360.0, 4),
            _ when token.EndsWith("grad", StringComparison.OrdinalIgnoreCase) => (0.9, 4),
            _ when token.EndsWith("deg", StringComparison.OrdinalIgnoreCase) => (1.0, 3),
            _ when token.EndsWith("rad", StringComparison.OrdinalIgnoreCase) => (180.0 / Math.PI, 3),
            _ => (1.0, 0)
        };

        ReadOnlySpan<char> numSpan = suffixLen > 0 ? token[..^suffixLen] : token;
        if (numSpan.IsEmpty || !char.IsAsciiDigit(numSpan[^1]) ||
            !double.TryParse(numSpan, DecimalNumberStyles, CultureInfo.InvariantCulture, out double raw) ||
            !double.IsFinite(raw))
        {
            return false;
        }

        degrees = raw * mult;
        return true;
    }

    private static void ConvertHslToRgb(double hueDegrees, double saturation, double lightness, out byte r, out byte g, out byte b)
    {
        double h = ((hueDegrees % 360.0) + 360.0) % 360.0;
        double c = (1.0 - Math.Abs((2.0 * lightness) - 1.0)) * saturation;
        double x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
        double m = lightness - (c / 2.0);

        (double r1, double g1, double b1) = h switch
        {
            < 60.0 => (c, x, 0.0),
            < 120.0 => (x, c, 0.0),
            < 180.0 => (0.0, c, x),
            < 240.0 => (0.0, x, c),
            < 300.0 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        r = RoundToByte((r1 + m) * 255.0);
        g = RoundToByte((g1 + m) * 255.0);
        b = RoundToByte((b1 + m) * 255.0);
    }

    private static byte RoundToByte(double value) =>
        (byte)Math.Clamp((int)Math.Round(value, MidpointRounding.AwayFromZero), 0, 255);

    private static bool TryHexByte(char hi, char lo, out byte value)
    {
        int h = HexNibble(hi);
        int l = HexNibble(lo);
        if ((h | l) < 0) { value = 0; return false; }
        value = (byte)((h << 4) | l);
        return true;
    }

    private static int HexNibble(char ch) => ch switch
    {
        >= '0' and <= '9' => ch - '0',
        >= 'A' and <= 'F' => (ch - 'A') + 10,
        >= 'a' and <= 'f' => (ch - 'a') + 10,
        _ => -1
    };
}
