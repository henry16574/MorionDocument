using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Morion.Document;

/// <summary>
/// Color normalization utilities and built-in Fluent 2 palette constants for OOXML documents.
/// </summary>
public static class DocumentColor
{
    private sealed record HexCacheEntry(string Input, string Output);

    private static readonly HexCacheEntry?[] HexCache = new HexCacheEntry?[64];
    private static readonly double[] SrgbLinearLut = BuildSrgbLinearLut();

    /// <summary>
    /// Normalizes a hex color string to 6 uppercase RGB hex digits (without leading '#').
    /// Accepts #RGB, RGB, #RRGGBB, RRGGBB, #AARRGGBB, AARRGGBB.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string NormalizeHex(string? hex, string fallback = "000000")
    {
        if (hex is not null)
        {
            if (hex.Length == 6 && IsAllUpperHex6(hex))
            {
                return hex;
            }

            if (hex.Length == 7 && hex[0] == '#')
            {
                int slot = (hex[1] * 31 + hex[3] * 17 + hex[5] * 7 + hex[6]) & 63;
                HexCacheEntry? entry = Volatile.Read(ref HexCache[slot]);
                if (entry is not null && string.Equals(entry.Input, hex, StringComparison.Ordinal))
                {
                    return entry.Output;
                }
            }
        }

        return NormalizeHexSlow(hex, fallback);
    }

    private static string NormalizeHexSlow(string? hex, string fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        ReadOnlySpan<char> span = hex.AsSpan().Trim();
        if (span.StartsWith('#'))
        {
            span = span[1..];
        }

        if (span.Length == 3)
        {
            Span<char> expanded = stackalloc char[6];
            for (int i = 0; i < 3; i++)
            {
                char c = char.ToUpperInvariant(span[i]);
                if (!IsHexDigit(c))
                {
                    throw new ArgumentException($"Invalid hex color '{hex}'.", nameof(hex));
                }

                expanded[i * 2] = c;
                expanded[i * 2 + 1] = c;
            }

            return new string(expanded);
        }

        if (span.Length == 8)
        {
            span = span[2..];
        }

        if (span.Length != 6)
        {
            throw new ArgumentException($"Hex color '{hex}' must be 3, 6, or 8 hex digits.", nameof(hex));
        }

        Span<char> normalized = stackalloc char[6];
        for (int i = 0; i < 6; i++)
        {
            char c = char.ToUpperInvariant(span[i]);
            if (!IsHexDigit(c))
            {
                throw new ArgumentException($"Invalid hex color '{hex}'.", nameof(hex));
            }

            normalized[i] = c;
        }

        string result = new string(normalized);
        if (hex.Length == 7 && hex[0] == '#')
        {
            int slot = (hex[1] * 31 + hex[3] * 17 + hex[5] * 7 + hex[6]) & 63;
            Volatile.Write(ref HexCache[slot], new HexCacheEntry(hex, result));
        }

        return result;
    }

    /// <summary>
    /// Normalizes a hex color string to 8 uppercase AARRGGBB digits for SpreadsheetML color elements.
    /// </summary>
    public static string NormalizeArgbHex(string? hex, string fallback = "FF000000")
    {
        if (hex is not null && hex.Length == 8 && IsAllUpperHex8(hex))
        {
            return hex;
        }

        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        ReadOnlySpan<char> span = hex.AsSpan().Trim();
        if (span.StartsWith('#'))
        {
            span = span[1..];
        }

        if (span.Length == 8)
        {
            Span<char> argb = stackalloc char[8];
            for (int i = 0; i < 8; i++)
            {
                char c = char.ToUpperInvariant(span[i]);
                if (!IsHexDigit(c))
                {
                    throw new ArgumentException($"Invalid ARGB hex color '{hex}'.", nameof(hex));
                }

                argb[i] = c;
            }

            return new string(argb);
        }

        return "FF" + NormalizeHex(hex);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsUpperHexDigit(char c) =>
        (uint)(c - '0') <= 9 || (uint)(c - 'A') <= 5;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsAllUpperHex6(string s) =>
        IsUpperHexDigit(s[0]) && IsUpperHexDigit(s[1]) &&
        IsUpperHexDigit(s[2]) && IsUpperHexDigit(s[3]) &&
        IsUpperHexDigit(s[4]) && IsUpperHexDigit(s[5]);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsAllUpperHex8(string s) =>
        IsUpperHexDigit(s[0]) && IsUpperHexDigit(s[1]) &&
        IsUpperHexDigit(s[2]) && IsUpperHexDigit(s[3]) &&
        IsUpperHexDigit(s[4]) && IsUpperHexDigit(s[5]) &&
        IsUpperHexDigit(s[6]) && IsUpperHexDigit(s[7]);

    private static bool IsHexDigit(char c) =>
        (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f');

    /// <summary>
    /// Attempts to normalize a hex color string to 6 uppercase RGB hex digits without throwing.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryNormalizeHex(string? hex, out string normalized)
    {
        if (hex is not null)
        {
            if (hex.Length == 6 && IsAllUpperHex6(hex))
            {
                normalized = hex;
                return true;
            }

            if (hex.Length == 7 && hex[0] == '#')
            {
                int slot = (hex[1] * 31 + hex[3] * 17 + hex[5] * 7 + hex[6]) & 63;
                HexCacheEntry? entry = Volatile.Read(ref HexCache[slot]);
                if (entry is not null && string.Equals(entry.Input, hex, StringComparison.Ordinal))
                {
                    normalized = entry.Output;
                    return true;
                }
            }
        }

        return TryNormalizeHexSlow(hex, out normalized);
    }

    private static bool TryNormalizeHexSlow(string? hex, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            normalized = string.Empty;
            return false;
        }

        ReadOnlySpan<char> span = hex.AsSpan().Trim();
        if (span.StartsWith('#'))
        {
            span = span[1..];
        }

        if (span.Length == 3)
        {
            Span<char> expanded = stackalloc char[6];
            for (int i = 0; i < 3; i++)
            {
                char c = char.ToUpperInvariant(span[i]);
                if (!IsHexDigit(c))
                {
                    normalized = string.Empty;
                    return false;
                }

                expanded[i * 2] = c;
                expanded[i * 2 + 1] = c;
            }

            normalized = new string(expanded);
            return true;
        }

        if (span.Length == 8)
        {
            span = span[2..];
        }

        if (span.Length != 6)
        {
            normalized = string.Empty;
            return false;
        }

        Span<char> buf = stackalloc char[6];
        for (int i = 0; i < 6; i++)
        {
            char c = char.ToUpperInvariant(span[i]);
            if (!IsHexDigit(c))
            {
                normalized = string.Empty;
                return false;
            }

            buf[i] = c;
        }

        normalized = new string(buf);
        if (hex.Length == 7 && hex[0] == '#')
        {
            int slot = (hex[1] * 31 + hex[3] * 17 + hex[5] * 7 + hex[6]) & 63;
            Volatile.Write(ref HexCache[slot], new HexCacheEntry(hex, normalized));
        }

        return true;
    }

    /// <summary>
    /// Computes the WCAG 2.1 relative luminance (<c>0.0</c> black to <c>1.0</c> white) of an RGB hex color.
    /// </summary>
    public static double GetRelativeLuminance(string hex)
    {
        string n = NormalizeHex(hex);
        double r = SrgbLinearLut[ParseHexByte(n[0], n[1])];
        double g = SrgbLinearLut[ParseHexByte(n[2], n[3])];
        double b = SrgbLinearLut[ParseHexByte(n[4], n[5])];
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    /// <summary>
    /// Computes the WCAG 2.1 contrast ratio (<c>1.0</c> to <c>21.0</c>) between two RGB hex colors.
    /// </summary>
    public static double GetContrastRatio(string hexA, string hexB)
    {
        double l1 = GetRelativeLuminance(hexA);
        double l2 = GetRelativeLuminance(hexB);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    /// <summary>
    /// Picks whichever candidate text color (<paramref name="darkHex"/> or <paramref name="lightHex"/>)
    /// achieves higher WCAG 2.1 contrast against <paramref name="backgroundHex"/>.
    /// </summary>
    public static string PickContrastingTextColor(
        string backgroundHex,
        string darkHex = "1F1F1F",
        string lightHex = "FFFFFF")
    {
        string bg = NormalizeHex(backgroundHex, "FFFFFF");
        string dark = NormalizeHex(darkHex, "1F1F1F");
        string light = NormalizeHex(lightHex, "FFFFFF");
        return GetContrastRatio(bg, dark) >= GetContrastRatio(bg, light) ? dark : light;
    }

    private static double[] BuildSrgbLinearLut()
    {
        var lut = new double[256];
        for (int i = 0; i < 256; i++)
        {
            double c = i / 255.0;
            lut[i] = c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return lut;
    }

    private static int ParseHexByte(char hi, char lo) => (HexVal(hi) << 4) | HexVal(lo);

    private static int HexVal(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'F' => c - 'A' + 10,
        >= 'a' and <= 'f' => c - 'a' + 10,
        _ => 0
    };
}

/// <summary>
/// Fluent 2 inspired color tokens (6-digit uppercase RGB hex).
/// </summary>
public static class DocumentFluentPalette
{
    /// <summary>Represents the brand primary constant or field.</summary>
    public const string BrandPrimary = "0F6CBD";
    /// <summary>Represents the brand primary dark constant or field.</summary>
    public const string BrandPrimaryDark = "115EA3";
    /// <summary>Represents the brand primary tint constant or field.</summary>
    public const string BrandPrimaryTint = "EBF3FC";
    /// <summary>Represents the brand accent constant or field.</summary>
    public const string BrandAccent = "038387";
    /// <summary>Represents the surface canvas constant or field.</summary>
    public const string SurfaceCanvas = "F5F5F5";
    /// <summary>Represents the surface card constant or field.</summary>
    public const string SurfaceCard = "FFFFFF";
    /// <summary>Represents the surface subtle constant or field.</summary>
    public const string SurfaceSubtle = "FAFAFA";
    /// <summary>Represents the surface code constant or field.</summary>
    public const string SurfaceCode = "F3F2F1";
    /// <summary>Represents the stroke subtle constant or field.</summary>
    public const string StrokeSubtle = "E0E0E0";
    /// <summary>Represents the stroke strong constant or field.</summary>
    public const string StrokeStrong = "D1D1D1";
    /// <summary>Represents the text primary constant or field.</summary>
    public const string TextPrimary = "242424";
    /// <summary>Represents the text secondary constant or field.</summary>
    public const string TextSecondary = "616161";
    /// <summary>Represents the text muted constant or field.</summary>
    public const string TextMuted = "8A8A8A";
    /// <summary>Represents the text on brand constant or field.</summary>
    public const string TextOnBrand = "FFFFFF";
    /// <summary>Represents the semantic success constant or field.</summary>
    public const string SemanticSuccess = "107C10";
    /// <summary>Represents the semantic success tint constant or field.</summary>
    public const string SemanticSuccessTint = "DFF6DD";
    /// <summary>Represents the semantic warning constant or field.</summary>
    public const string SemanticWarning = "F7630C";
    /// <summary>Represents the semantic warning tint constant or field.</summary>
    public const string SemanticWarningTint = "FFF4CE";
    /// <summary>Represents the semantic danger constant or field.</summary>
    public const string SemanticDanger = "D13438";
    /// <summary>Represents the semantic danger tint constant or field.</summary>
    public const string SemanticDangerTint = "FDE7E9";
    /// <summary>Represents the dark canvas constant or field.</summary>
    public const string DarkCanvas = "1F1F1F";
    /// <summary>Represents the dark card constant or field.</summary>
    public const string DarkCard = "292929";
    /// <summary>Represents the dark stroke constant or field.</summary>
    public const string DarkStroke = "3D3D3D";
    /// <summary>Represents the dark text primary constant or field.</summary>
    public const string DarkTextPrimary = "FFFFFF";
    /// <summary>Represents the dark text secondary constant or field.</summary>
    public const string DarkTextSecondary = "C8C8C8";
}
