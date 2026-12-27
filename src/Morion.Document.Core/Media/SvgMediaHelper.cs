using System;
using System.Buffers;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document.Media;

/// <summary>
/// Intrinsic dimensions and <c>viewBox</c> metadata parsed from an SVG XML document.
/// </summary>
/// <param name="WidthPx">Resolved intrinsic width in CSS pixels (96 DPI).</param>
/// <param name="HeightPx">Resolved intrinsic height in CSS pixels (96 DPI).</param>
/// <param name="ViewBoxMinX">Parsed <c>viewBox</c> minimum X coordinate, or <c>0</c> if absent.</param>
/// <param name="ViewBoxMinY">Parsed <c>viewBox</c> minimum Y coordinate, or <c>0</c> if absent.</param>
/// <param name="ViewBoxWidth">Parsed <c>viewBox</c> width, or <c>0</c> if absent.</param>
/// <param name="ViewBoxHeight">Parsed <c>viewBox</c> height, or <c>0</c> if absent.</param>
/// <param name="HasViewBox"><see langword="true"/> when a valid positive <c>viewBox</c> attribute was present.</param>
/// <param name="HasExplicitDimensions"><see langword="true"/> when explicit <c>width</c> and <c>height</c> attributes were present.</param>
public readonly record struct SvgImageMetadata(
    int WidthPx,
    int HeightPx,
    double ViewBoxMinX,
    double ViewBoxMinY,
    double ViewBoxWidth,
    double ViewBoxHeight,
    bool HasViewBox,
    bool HasExplicitDimensions);

/// <summary>
/// Pure-managed, XXE-safe SVG (<c>image/svg+xml</c>) detector and intrinsic dimension parser
/// supporting <c>viewBox</c> and CSS length units (<c>px</c>, <c>pt</c>, <c>pc</c>, <c>in</c>, <c>cm</c>, <c>mm</c>, <c>em</c>, <c>rem</c>, <c>%</c>).
/// </summary>
public static class SvgMediaHelper
{
    /// <summary>MIME content type for Scalable Vector Graphics.</summary>
    public const string ContentType = "image/svg+xml";

    /// <summary>Default file extension (without leading dot) for SVG files.</summary>
    public const string Extension = "svg";

    /// <summary>W3C SVG fallback intrinsic width in CSS pixels when no dimensions or <c>viewBox</c> are declared.</summary>
    public const int DefaultFallbackWidthPx = 300;

    /// <summary>W3C SVG fallback intrinsic height in CSS pixels when no dimensions or <c>viewBox</c> are declared.</summary>
    public const int DefaultFallbackHeightPx = 150;

    private static readonly SearchValues<byte> AsciiWhitespaceBytes = SearchValues.Create(" \t\r\n"u8);
    private static readonly SearchValues<char> ViewBoxSeparators = SearchValues.Create(" ,\t\r\n");

    /// <summary>Quickly checks whether <paramref name="data"/> begins with XML/SVG markup containing an <c>&lt;svg</c> root tag.</summary>
    public static bool IsSvg(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> span = SkipBomAndWhitespace(data);
        if (span.Length < 4 || span[0] != (byte)'<') return false;

        ReadOnlySpan<byte> probe = span[..Math.Min(span.Length, 4096)];
        int pos = 0;
        while (pos < probe.Length)
        {
            while (pos < probe.Length && AsciiWhitespaceBytes.Contains(probe[pos])) pos++;
            if (pos >= probe.Length || probe[pos] != (byte)'<') return false;

            if (pos + 1 < probe.Length && probe[pos + 1] == (byte)'?')
            {
                int endPi = probe[pos..].IndexOf("?>"u8);
                if (endPi < 0) return false;
                pos += endPi + 2;
                continue;
            }

            if (pos + 3 < probe.Length && probe.Slice(pos, 4).SequenceEqual("<!--"u8))
            {
                int endComment = probe[pos..].IndexOf("-->"u8);
                if (endComment < 0) return false;
                pos += endComment + 3;
                continue;
            }

            if (pos + 2 < probe.Length && probe[pos + 1] == (byte)'!')
            {
                int endDecl = FindDeclarationEnd(probe[pos..]);
                if (endDecl < 0) return false;
                pos += endDecl + 1;
                continue;
            }

            return MatchesSvgStartTag(probe[pos..]);
        }

        return false;
    }

    /// <summary>Inspects SVG UTF-8 bytes and returns an <see cref="OoxmlImageInfo"/> with resolved pixel dimensions.</summary>
    public static OoxmlImageInfo Inspect(ReadOnlySpan<byte> data)
    {
        SvgImageMetadata meta = ParseMetadata(data);
        return new OoxmlImageInfo(OoxmlImageFormat.Svg, meta.WidthPx, meta.HeightPx, ContentType, Extension);
    }

    /// <summary>Attempts to inspect SVG UTF-8 bytes without throwing on invalid or non-SVG input.</summary>
    public static bool TryInspect(ReadOnlySpan<byte> data, out OoxmlImageInfo info)
    {
        if (TryParseMetadata(data, out SvgImageMetadata meta))
        {
            info = new OoxmlImageInfo(OoxmlImageFormat.Svg, meta.WidthPx, meta.HeightPx, ContentType, Extension);
            return true;
        }

        info = default;
        return false;
    }

    /// <summary>Parses intrinsic dimensions and <c>viewBox</c> metadata from UTF-8 SVG bytes.</summary>
    public static SvgImageMetadata ParseMetadata(ReadOnlySpan<byte> data) =>
        TryParseMetadata(data, out SvgImageMetadata metadata)
            ? metadata
            : throw new InvalidDataException("Data is not a valid SVG XML document.");

    /// <summary>Parses intrinsic dimensions and <c>viewBox</c> metadata from an SVG XML string.</summary>
    public static SvgImageMetadata ParseMetadata(string svgXml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(svgXml);
        return ParseMetadata(Encoding.UTF8.GetBytes(svgXml));
    }

    /// <summary>Attempts to parse intrinsic dimensions and <c>viewBox</c> metadata from UTF-8 SVG bytes.</summary>
    public static bool TryParseMetadata(ReadOnlySpan<byte> data, out SvgImageMetadata metadata)
    {
        metadata = default;
        if (!IsSvg(data)) return false;

        if (!TryReadRootSvgAttributes(data, out string? rawViewBox, out string? rawWidth, out string? rawHeight))
        {
            return false;
        }

        bool hasViewBox = TryParseViewBox(
            rawViewBox,
            out double vbMinX, out double vbMinY, out double vbW, out double vbH);

        bool hasW = TryParseSvgLength(rawWidth, hasViewBox ? vbW : null, out double rawW, out bool wIsPct);
        bool hasH = TryParseSvgLength(rawHeight, hasViewBox ? vbH : null, out double rawH, out bool hIsPct);
        bool explicitW = hasW && !wIsPct && rawW > 0;
        bool explicitH = hasH && !hIsPct && rawH > 0;

        (double resolvedW, double resolvedH) = (explicitW, explicitH, hasViewBox) switch
        {
            (true, true, _) => (rawW, rawH),
            (true, false, true) => (rawW, rawW * (vbH / vbW)),
            (false, true, true) => (rawH * (vbW / vbH), rawH),
            (false, false, true) => (hasW && wIsPct && rawW > 0 ? rawW : vbW, hasH && hIsPct && rawH > 0 ? rawH : vbH),
            _ => (explicitW ? rawW : DefaultFallbackWidthPx, explicitH ? rawH : DefaultFallbackHeightPx)
        };

        int widthPx = (int)Math.Round(Math.Clamp(resolvedW, 1.0, 65535.0));
        int heightPx = (int)Math.Round(Math.Clamp(resolvedH, 1.0, 65535.0));

        metadata = new SvgImageMetadata(
            widthPx, heightPx,
            hasViewBox ? vbMinX : 0.0, hasViewBox ? vbMinY : 0.0,
            hasViewBox ? vbW : 0.0, hasViewBox ? vbH : 0.0,
            hasViewBox, explicitW && explicitH);
        return true;
    }

    private static bool TryReadRootSvgAttributes(
        ReadOnlySpan<byte> data,
        out string? viewBox,
        out string? width,
        out string? height)
    {
        viewBox = null;
        width = null;
        height = null;

        if (data.Length > OoxmlXmlSecurity.DefaultMaxUncompressedEntryBytes || ContainsDtdEntityDeclaration(data))
        {
            return false;
        }

        byte[] rented = ArrayPool<byte>.Shared.Rent(data.Length);
        try
        {
            data.CopyTo(rented);
            using var ms = new MemoryStream(rented, 0, data.Length, writable: false);
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                MaxCharactersFromEntities = 1024,
                MaxCharactersInDocument = OoxmlXmlSecurity.DefaultMaxCharactersInDocument,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                CloseInput = false
            };

            using var reader = XmlReader.Create(ms, settings);
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                if (!string.Equals(reader.LocalName, "svg", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (reader.MoveToFirstAttribute())
                {
                    do
                    {
                        string local = reader.LocalName;
                        if (string.Equals(local, "viewBox", StringComparison.OrdinalIgnoreCase))
                        {
                            viewBox = reader.Value;
                        }
                        else if (string.Equals(local, "width", StringComparison.OrdinalIgnoreCase))
                        {
                            width = reader.Value;
                        }
                        else if (string.Equals(local, "height", StringComparison.OrdinalIgnoreCase))
                        {
                            height = reader.Value;
                        }
                    }
                    while (reader.MoveToNextAttribute());
                }

                return true;
            }

            return false;
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException)
        {
            return false;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static bool TryParseViewBox(string? raw, out double minX, out double minY, out double width, out double height)
    {
        minX = minY = width = height = 0.0;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        Span<double> values = stackalloc double[4];
        int count = 0;
        ReadOnlySpan<char> remaining = raw.AsSpan();
        while (!remaining.IsEmpty)
        {
            int nonSep = remaining.IndexOfAnyExcept(ViewBoxSeparators);
            if (nonSep < 0) break;

            remaining = remaining[nonSep..];
            int nextSep = remaining.IndexOfAny(ViewBoxSeparators);
            ReadOnlySpan<char> token = nextSep < 0 ? remaining : remaining[..nextSep];
            if (count >= 4 || !double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v))
            {
                return false;
            }

            values[count++] = v;
            remaining = nextSep < 0 ? ReadOnlySpan<char>.Empty : remaining[(nextSep + 1)..];
        }

        if (count != 4 || values[2] <= 0.0 || values[3] <= 0.0) return false;
        (minX, minY, width, height) = (values[0], values[1], values[2], values[3]);
        return true;
    }

    private static bool TryParseSvgLength(string? raw, double? percentageBasis, out double pixels, out bool isPercentage)
    {
        pixels = 0.0;
        isPercentage = false;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        ReadOnlySpan<char> span = raw.AsSpan().Trim();
        int numEnd = ScanSvgNumberEnd(span);

        if (numEnd == 0 || !double.TryParse(span[..numEnd], NumberStyles.Float, CultureInfo.InvariantCulture, out double val) ||
            !double.IsFinite(val) || val <= 0.0)
        {
            return false;
        }

        ReadOnlySpan<char> unit = span[numEnd..].Trim();
        if (unit.IsEmpty || unit.Equals("px", StringComparison.OrdinalIgnoreCase)) { pixels = val; return true; }
        if (unit.Equals("pt", StringComparison.OrdinalIgnoreCase)) { pixels = val * (96.0 / 72.0); return true; }
        if (unit.Equals("pc", StringComparison.OrdinalIgnoreCase)) { pixels = val * 16.0; return true; }
        if (unit.Equals("in", StringComparison.OrdinalIgnoreCase)) { pixels = val * 96.0; return true; }
        if (unit.Equals("cm", StringComparison.OrdinalIgnoreCase)) { pixels = val * (96.0 / 2.54); return true; }
        if (unit.Equals("mm", StringComparison.OrdinalIgnoreCase)) { pixels = val * (96.0 / 25.4); return true; }
        if (unit.Equals("em", StringComparison.OrdinalIgnoreCase) || unit.Equals("rem", StringComparison.OrdinalIgnoreCase)) { pixels = val * 16.0; return true; }
        if (unit.Length == 1 && unit[0] == '%')
        {
            isPercentage = true;
            if (percentageBasis is > 0.0) { pixels = percentageBasis.Value * (val / 100.0); return true; }
        }

        return false;
    }

    private static string? GetAttributeCaseInsensitive(XElement element, string localName)
    {
        foreach (XAttribute attr in element.Attributes())
        {
            if (string.Equals(attr.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase)) return attr.Value;
        }

        return null;
    }

    private static ReadOnlySpan<byte> SkipBomAndWhitespace(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) data = data[3..];
        int firstNonWs = data.IndexOfAnyExcept(AsciiWhitespaceBytes);
        return firstNonWs < 0 ? ReadOnlySpan<byte>.Empty : data[firstNonWs..];
    }

    internal static int ScanSvgNumberEnd(ReadOnlySpan<char> span)
    {
        int i = 0;
        if (i < span.Length && span[i] is '+' or '-') i++;
        bool sawDigit = false;
        while (i < span.Length && char.IsAsciiDigit(span[i]))
        {
            i++;
            sawDigit = true;
        }

        if (i < span.Length && span[i] == '.')
        {
            int dot = i + 1;
            if (sawDigit || (dot < span.Length && char.IsAsciiDigit(span[dot])))
            {
                i = dot;
                while (i < span.Length && char.IsAsciiDigit(span[i]))
                {
                    i++;
                    sawDigit = true;
                }
            }
        }

        if (sawDigit && i < span.Length && span[i] is 'e' or 'E')
        {
            int exp = i + 1;
            if (exp < span.Length && span[exp] is '+' or '-') exp++;
            if (exp < span.Length && char.IsAsciiDigit(span[exp]))
            {
                i = exp + 1;
                while (i < span.Length && char.IsAsciiDigit(span[i])) i++;
            }
        }

        return sawDigit ? i : 0;
    }

    internal static XDocument LoadSecureSvgXDocument(ReadOnlySpan<byte> data)
    {
        if (data.Length > OoxmlXmlSecurity.DefaultMaxUncompressedEntryBytes)
        {
            throw new InvalidDataException($"SVG payload exceeds maximum permitted size ({OoxmlXmlSecurity.DefaultMaxUncompressedEntryBytes} bytes).");
        }

        if (ContainsDtdEntityDeclaration(data))
        {
            throw new XmlException("DTD ENTITY declarations are prohibited in SVG documents.");
        }

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersFromEntities = 1024,
            MaxCharactersInDocument = OoxmlXmlSecurity.DefaultMaxCharactersInDocument,
            IgnoreComments = false,
            IgnoreProcessingInstructions = false,
            CloseInput = false
        };

        using var ms = new MemoryStream(data.ToArray(), writable: false);
        using var reader = XmlReader.Create(ms, settings);
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static bool ContainsDtdEntityDeclaration(ReadOnlySpan<byte> data)
    {
        for (int i = 0; i + 8 <= data.Length; i++)
        {
            if (data[i] == (byte)'<' &&
                data[i + 1] == (byte)'!' &&
                (data[i + 2] is (byte)'E' or (byte)'e') &&
                (data[i + 3] is (byte)'N' or (byte)'n') &&
                (data[i + 4] is (byte)'T' or (byte)'t') &&
                (data[i + 5] is (byte)'I' or (byte)'i') &&
                (data[i + 6] is (byte)'T' or (byte)'t') &&
                (data[i + 7] is (byte)'Y' or (byte)'y'))
            {
                return true;
            }
        }

        return false;
    }

    private static int FindDeclarationEnd(ReadOnlySpan<byte> slice)
    {
        int bracketDepth = 0;
        byte quote = 0;
        for (int i = 2; i < slice.Length; i++)
        {
            byte b = slice[i];
            if (quote != 0)
            {
                if (b == quote) quote = 0;
                continue;
            }

            if (b is (byte)'"' or (byte)'\'')
            {
                quote = b;
            }
            else if (b == (byte)'[')
            {
                bracketDepth++;
            }
            else if (b == (byte)']' && bracketDepth > 0)
            {
                bracketDepth--;
            }
            else if (b == (byte)'>' && bracketDepth == 0)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool MatchesSvgStartTag(ReadOnlySpan<byte> tag)
    {
        if (tag.Length < 4 || tag[0] != (byte)'<') return false;
        int i = 1, colonIdx = -1;
        while (i < tag.Length)
        {
            byte b = tag[i];
            if (b is (byte)'>' or (byte)'/' || AsciiWhitespaceBytes.Contains(b)) break;
            if (b == (byte)':') colonIdx = i;
            if (++i > 40) return false;
        }

        int localStart = colonIdx >= 0 ? colonIdx + 1 : 1;
        return i < tag.Length && i - localStart == 3 &&
               (tag[localStart] is (byte)'s' or (byte)'S') &&
               (tag[localStart + 1] is (byte)'v' or (byte)'V') &&
               (tag[localStart + 2] is (byte)'g' or (byte)'G');
    }
}
