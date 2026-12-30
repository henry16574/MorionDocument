using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Pdf.Html;

internal sealed partial class HtmlCssComputedStyle
{
    private static readonly char[] ColorFuncSeparators = [',', ' ', '\t', '/'];

    private static readonly FrozenDictionary<string, string> NamedColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["black"] = "000000", ["white"] = "FFFFFF", ["red"] = "FF0000", ["green"] = "008000",
        ["blue"] = "0000FF", ["yellow"] = "FFFF00", ["cyan"] = "00FFFF", ["aqua"] = "00FFFF",
        ["magenta"] = "FF00FF", ["orange"] = "FFA500", ["purple"] = "800080", ["gray"] = "808080",
        ["grey"] = "808080", ["silver"] = "C0C0C0", ["lightgray"] = "D3D3D3", ["lightgrey"] = "D3D3D3",
        ["darkgray"] = "A9A9A9", ["navy"] = "000080", ["teal"] = "008080", ["maroon"] = "800000",
        ["olive"] = "808000", ["lime"] = "00FF00", ["indigo"] = "4B0082", ["gold"] = "FFD700",
        ["coral"] = "FF7F50", ["crimson"] = "DC143C", ["steelblue"] = "4682B4", ["royalblue"] = "4169E1",
        ["slategray"] = "708090", ["aliceblue"] = "F0F8FF", ["whitesmoke"] = "F5F5F5", ["beige"] = "F5F5DC",
        ["ivory"] = "FFFFF0", ["khaki"] = "F0E68C", ["lavender"] = "E6E6FA", ["pink"] = "FFC0CB",
        ["brown"] = "A52A2A", ["tan"] = "D2B48C", ["tomato"] = "FF6347", ["turquoise"] = "40E0D0"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    internal static bool TryParseFiniteDouble(string raw, out double value) =>
        TryParseFiniteDouble(raw.AsSpan(), out value);

    internal static bool TryParseFiniteDouble(ReadOnlySpan<char> raw, out double value)
    {
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value))
            return true;
        value = 0.0;
        return false;
    }

    internal static bool TryParseFontSizePt(string val, double parentFontPt, double rootFontPt, out double pt)
    {
        string lower = val.Trim().ToLowerInvariant();
        switch (lower)
        {
            case "xx-small": pt = 6.75; return true;
            case "x-small": pt = 7.5; return true;
            case "small": pt = 9.75; return true;
            case "medium": pt = 10.5; return true;
            case "large": pt = 13.5; return true;
            case "x-large": pt = 18.0; return true;
            case "xx-large": pt = 24.0; return true;
        }
        return TryParseLengthPt(val, parentFontPt, rootFontPt, parentFontPt, out pt);
    }

    internal static bool TryParseLengthPt(string raw, double parentFontPt, double rootFontPt, double refPercentPt, out double pt)
    {
        pt = 0.0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        ReadOnlySpan<char> s = raw.AsSpan().Trim();
        if (s.Length == 1 && s[0] == '0') { pt = 0.0; return true; }

        double computed;
        if (s.EndsWith("pt", StringComparison.OrdinalIgnoreCase) && TryParseFiniteDouble(s[..^2], out double vPt))
            computed = vPt;
        else if (s.EndsWith("px", StringComparison.OrdinalIgnoreCase) && TryParseFiniteDouble(s[..^2], out double px))
            computed = px * 0.75;
        else if (s.EndsWith("in", StringComparison.OrdinalIgnoreCase) && TryParseFiniteDouble(s[..^2], out double inch))
            computed = inch * 72.0;
        else if (s.EndsWith("cm", StringComparison.OrdinalIgnoreCase) && TryParseFiniteDouble(s[..^2], out double cm))
            computed = cm * (72.0 / 2.54);
        else if (s.EndsWith("mm", StringComparison.OrdinalIgnoreCase) && TryParseFiniteDouble(s[..^2], out double mm))
            computed = mm * (72.0 / 25.4);
        else if (s.EndsWith("rem", StringComparison.OrdinalIgnoreCase) && TryParseFiniteDouble(s[..^3], out double rem))
            computed = rem * rootFontPt;
        else if (s.EndsWith("em", StringComparison.OrdinalIgnoreCase) && TryParseFiniteDouble(s[..^2], out double em))
            computed = em * parentFontPt;
        else if (s.Length > 1 && s[^1] == '%' && TryParseFiniteDouble(s[..^1], out double pct))
            computed = refPercentPt * (pct / 100.0);
        else if (TryParseFiniteDouble(s, out double bare))
            computed = bare * 0.75;
        else
            return false;

        if (!double.IsFinite(computed))
            return false;

        pt = computed;
        return true;
    }

    internal static bool TryParseColor(string raw, out string hex)
    {
        bool ok = TryParseColorWithAlpha(raw, out hex, out _);
        return ok;
    }

    internal static bool TryParseColorWithAlpha(string raw, out string hex, out double alpha)
    {
        hex = "000000";
        alpha = 1.0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim();
        if (s.Equals("transparent", StringComparison.OrdinalIgnoreCase)) { alpha = 0.0; return false; }

        if (NamedColors.TryGetValue(s, out string? named))
        {
            hex = named;
            return true;
        }

        if (s.StartsWith('#'))
        {
            string h = s[1..];
            if (h.Length == 3 && IsHexDigits(h))
            {
                hex = string.Create(6, h, static (dst, src) =>
                {
                    dst[0] = dst[1] = char.ToUpperInvariant(src[0]);
                    dst[2] = dst[3] = char.ToUpperInvariant(src[1]);
                    dst[4] = dst[5] = char.ToUpperInvariant(src[2]);
                });
                return true;
            }
            if (h.Length == 4 && IsHexDigits(h))
            {
                hex = string.Create(6, h, static (dst, src) =>
                {
                    dst[0] = dst[1] = char.ToUpperInvariant(src[0]);
                    dst[2] = dst[3] = char.ToUpperInvariant(src[1]);
                    dst[4] = dst[5] = char.ToUpperInvariant(src[2]);
                });
                char aNib = h[3];
                int nib = aNib <= '9' ? aNib - '0' : (char.ToUpperInvariant(aNib) - 'A' + 10);
                alpha = ((nib << 4) | nib) / 255.0;
                return alpha > 0.001;
            }
            if (h.Length == 6 && IsHexDigits(h))
            {
                hex = h.ToUpperInvariant();
                return true;
            }
            if (h.Length == 8 && IsHexDigits(h))
            {
                hex = h[..6].ToUpperInvariant();
                if (byte.TryParse(h.AsSpan(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte aByte))
                    alpha = aByte / 255.0;
                return alpha > 0.001;
            }
            return false;
        }

        if ((s.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) || s.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase)) &&
            s.EndsWith(')'))
        {
            int open = s.IndexOf('(');
            string[] parts = s[(open + 1)..^1].Split(ColorFuncSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length >= 3 &&
                TryParseRgbChannel(parts[0], out int r) &&
                TryParseRgbChannel(parts[1], out int g) &&
                TryParseRgbChannel(parts[2], out int b))
            {
                if (parts.Length >= 4)
                {
                    if (!TryParseAlphaChannel(parts[3], out double a))
                        return false;
                    alpha = a;
                }
                hex = string.Create(CultureInfo.InvariantCulture, $"{r:X2}{g:X2}{b:X2}");
                return alpha > 0.001;
            }
        }

        if ((s.StartsWith("hsl(", StringComparison.OrdinalIgnoreCase) || s.StartsWith("hsla(", StringComparison.OrdinalIgnoreCase)) &&
            s.EndsWith(')'))
        {
            int open = s.IndexOf('(');
            string[] parts = s[(open + 1)..^1].Split(ColorFuncSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length >= 3 &&
                TryParseHueDegrees(parts[0], out double hueDeg) &&
                TryParsePercent01(parts[1], out double sat) &&
                TryParsePercent01(parts[2], out double light))
            {
                if (parts.Length >= 4)
                {
                    if (!TryParseAlphaChannel(parts[3], out double a))
                        return false;
                    alpha = a;
                }
                HslToRgbBytes(hueDeg, sat, light, out int r, out int g, out int b);
                hex = string.Create(CultureInfo.InvariantCulture, $"{r:X2}{g:X2}{b:X2}");
                return alpha > 0.001;
            }
        }

        return false;
    }

    private static bool TryParseRgbChannel(string token, out int value)
    {
        value = 0;
        ReadOnlySpan<char> span = token.AsSpan();
        if (span.Length > 1 && span[^1] == '%' && TryParseFiniteDouble(span[..^1], out double pct))
        {
            double scaled = pct * 2.55;
            if (!double.IsFinite(scaled))
                return false;
            value = Math.Clamp((int)Math.Round(Math.Clamp(scaled, 0.0, 255.0)), 0, 255);
            return true;
        }
        if (TryParseFiniteDouble(span, out double num))
        {
            value = Math.Clamp((int)Math.Round(Math.Clamp(num, 0.0, 255.0)), 0, 255);
            return true;
        }
        return false;
    }

    private static bool TryParseAlphaChannel(string token, out double alpha)
    {
        alpha = 1.0;
        ReadOnlySpan<char> span = token.AsSpan();
        if (span.Length > 1 && span[^1] == '%' && TryParseFiniteDouble(span[..^1], out double pct))
        {
            double ratio = pct / 100.0;
            if (!double.IsFinite(ratio))
                return false;
            alpha = Math.Clamp(ratio, 0.0, 1.0);
            return true;
        }
        if (TryParseFiniteDouble(span, out double num))
        {
            alpha = Math.Clamp(num, 0.0, 1.0);
            return true;
        }
        return false;
    }

    private static bool TryParseHueDegrees(string token, out double deg)
    {
        deg = 0.0;
        ReadOnlySpan<char> s = token.AsSpan().Trim();
        double mult = 1.0;
        if (s.EndsWith("deg", StringComparison.OrdinalIgnoreCase)) s = s[..^3];
        else if (s.EndsWith("turn", StringComparison.OrdinalIgnoreCase)) { s = s[..^4]; mult = 360.0; }
        else if (s.EndsWith("rad", StringComparison.OrdinalIgnoreCase)) { s = s[..^3]; mult = 180.0 / Math.PI; }
        else if (s.EndsWith("grad", StringComparison.OrdinalIgnoreCase)) { s = s[..^4]; mult = 0.9; }
        if (!TryParseFiniteDouble(s, out double v))
            return false;
        double scaled = v * mult;
        if (!double.IsFinite(scaled))
            return false;
        deg = ((scaled % 360.0) + 360.0) % 360.0;
        return double.IsFinite(deg);
    }

    private static bool TryParsePercent01(string token, out double ratio)
    {
        ratio = 0.0;
        ReadOnlySpan<char> span = token.AsSpan();
        bool isPercent = span.Length > 1 && span[^1] == '%';
        ReadOnlySpan<char> s = isPercent ? span[..^1] : span;
        if (!TryParseFiniteDouble(s, out double v))
            return false;
        double scaled = isPercent ? v / 100.0 : v;
        if (!double.IsFinite(scaled))
            return false;
        ratio = Math.Clamp(scaled, 0.0, 1.0);
        return true;
    }

    private static void HslToRgbBytes(double hueDeg, double s, double l, out int r, out int g, out int b)
    {
        double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        double x = c * (1.0 - Math.Abs((hueDeg / 60.0) % 2.0 - 1.0));
        double m = l - c * 0.5;
        (double r1, double g1, double b1) = (hueDeg / 60.0) switch
        {
            < 1.0 => (c, x, 0.0),
            < 2.0 => (x, c, 0.0),
            < 3.0 => (0.0, c, x),
            < 4.0 => (0.0, x, c),
            < 5.0 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };
        r = Math.Clamp((int)Math.Round((r1 + m) * 255.0), 0, 255);
        g = Math.Clamp((int)Math.Round((g1 + m) * 255.0), 0, 255);
        b = Math.Clamp((int)Math.Round((b1 + m) * 255.0), 0, 255);
    }

    private static bool IsHexDigits(string s)
    {
        foreach (char c in s)
        {
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                return false;
        }
        return true;
    }

    private static string FirstToken(string s)
    {
        int sp = s.IndexOf(' ');
        return sp > 0 ? s[..sp] : s;
    }

    private static bool TryParseCssGradient(string inner, bool radial, out HtmlCssGradient gradient)
    {
        gradient = default;
        List<string> parts = SplitTopLevelCommas(inner);
        double angle = 180.0;
        var rawStops = new List<(double? Offset, string Hex)>();

        for (int idx = 0; idx < parts.Count; idx++)
        {
            string part = parts[idx];
            List<string> tokens = SplitTopLevelSpaces(part);
            if (tokens.Count == 0)
                continue;
            if (idx == 0)
            {
                if (!radial)
                {
                    if (TryParseGradientAngleOrDirection(part, out double parsedAngle))
                    {
                        angle = parsedAngle;
                        continue;
                    }
                    if (!TryParseColor(tokens[0], out _))
                        return false;
                }
                else if (!TryParseColor(tokens[0], out _))
                {
                    continue;
                }
            }

            if (!TryParseColor(tokens[0], out string hex))
                continue;

            int addedPositions = 0;
            for (int t = 1; t < tokens.Count && addedPositions < 2; t++)
            {
                string posTok = tokens[t];
                if (posTok.EndsWith('%'))
                {
                    if (!TryParseFiniteDouble(posTok.AsSpan(0, posTok.Length - 1), out double pct))
                        return false;
                    rawStops.Add((Math.Clamp(pct / 100.0, 0.0, 1.0), hex));
                    addedPositions++;
                }
                else if (string.Equals(posTok, "0", StringComparison.Ordinal))
                {
                    rawStops.Add((0.0, hex));
                    addedPositions++;
                }
            }

            if (addedPositions == 0)
                rawStops.Add((null, hex));
        }

        if (rawStops.Count < 2 || !double.IsFinite(angle))
            return false;

        var resolved = new (double Offset, string Hex)[rawStops.Count];
        bool[] hasExplicit = new bool[rawStops.Count];
        double maxExplicit = 0.0;
        for (int i = 0; i < rawStops.Count; i++)
        {
            if (rawStops[i].Offset.HasValue)
            {
                double clamped = Math.Max(maxExplicit, rawStops[i].Offset!.Value);
                maxExplicit = clamped;
                resolved[i] = (clamped, rawStops[i].Hex);
                hasExplicit[i] = true;
            }
            else
            {
                resolved[i] = (0.0, rawStops[i].Hex);
            }
        }

        if (!hasExplicit[0]) { resolved[0] = (0.0, rawStops[0].Hex); hasExplicit[0] = true; }
        if (!hasExplicit[^1]) { resolved[^1] = (Math.Max(maxExplicit, 1.0), rawStops[^1].Hex); hasExplicit[^1] = true; }

        int segStart = 0;
        while (segStart < resolved.Length - 1)
        {
            int segEnd = segStart + 1;
            while (segEnd < resolved.Length - 1 && !hasExplicit[segEnd])
                segEnd++;
            if (segEnd > segStart + 1)
            {
                double o0 = resolved[segStart].Offset;
                double o1 = resolved[segEnd].Offset;
                int span = segEnd - segStart;
                for (int k = 1; k < span; k++)
                    resolved[segStart + k] = (o0 + (o1 - o0) * k / span, resolved[segStart + k].Hex);
            }
            segStart = segEnd;
        }

        gradient = new HtmlCssGradient(radial, resolved[0].Hex, resolved[^1].Hex, angle, resolved);
        return true;
    }

    private static bool TryParseGradientAngleOrDirection(string token, out double angleDeg)
    {
        if (TryParseHueDegrees(token, out angleDeg))
            return true;
        angleDeg = token.ToUpperInvariant() switch
        {
            "TO TOP" => 0.0,
            "TO TOP RIGHT" or "TO RIGHT TOP" => 45.0,
            "TO RIGHT" => 90.0,
            "TO BOTTOM RIGHT" or "TO RIGHT BOTTOM" => 135.0,
            "TO BOTTOM" => 180.0,
            "TO BOTTOM LEFT" or "TO LEFT BOTTOM" => 225.0,
            "TO LEFT" => 270.0,
            "TO TOP LEFT" or "TO LEFT TOP" => 315.0,
            _ => -1.0
        };
        return angleDeg >= 0.0;
    }

    private static List<string> SplitTopLevelCommas(string s)
    {
        var list = new List<string>();
        int depth = 0, segStart = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;
            else if (c == ',' && depth == 0)
            {
                string trimmed = s[segStart..i].Trim();
                if (trimmed.Length > 0) list.Add(trimmed);
                segStart = i + 1;
            }
        }
        if (segStart < s.Length)
        {
            string tail = s[segStart..].Trim();
            if (tail.Length > 0) list.Add(tail);
        }
        return list;
    }

    private static List<string> SplitTopLevelSpaces(string s)
    {
        var list = new List<string>();
        int depth = 0, start = -1;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;
            else if (char.IsWhiteSpace(c) && depth == 0)
            {
                if (start >= 0) { list.Add(s[start..i]); start = -1; }
                continue;
            }
            if (start < 0) start = i;
        }
        if (start >= 0) list.Add(s[start..]);
        return list;
    }
}
