using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Media;

namespace Morion.Document.Pdf;

/// <summary>Supported output PDF specification versions (PDF 1.4, PDF 1.7, and PDF 2.0).</summary>
public enum PdfVersion
{
    /// <summary>PDF 1.7 (ISO 32000-1).</summary>
    Pdf17 = 0,
    /// <summary>PDF 2.0 (ISO 32000-2).</summary>
    Pdf20 = 1,
    /// <summary>PDF 1.4 (used by ISO 19005-1 PDF/A-1).</summary>
    Pdf14 = 2
}

/// <summary>Immutable PDF rectangle in user-space points (bottom-left origin: Left &lt;= Right, Bottom &lt;= Top).</summary>
public readonly record struct PdfRect(double Left, double Bottom, double Right, double Top)
{
    /// <summary>Gets or sets the width.</summary>
    public double Width => Right - Left;
    /// <summary>Gets or sets the height.</summary>
    public double Height => Top - Bottom;

    /// <summary>Performs the normalized operation.</summary>
    public PdfRect Normalized() =>
        new(Math.Min(Left, Right), Math.Min(Bottom, Top), Math.Max(Left, Right), Math.Max(Bottom, Top));

    /// <summary>Performs the top down y operation.</summary>
    public double TopDownY(double pageHeightPt) => pageHeightPt - Top;

    /// <summary>Performs the from top down operation.</summary>
    public static PdfRect FromTopDown(double x, double yTop, double width, double height, double pageHeightPt) =>
        new(x, pageHeightPt - yTop - height, x + width, pageHeightPt - yTop);

    /// <summary>Performs the to pdf array string operation.</summary>
    public string ToPdfArrayString() => string.Create(
        CultureInfo.InvariantCulture,
        $"[ {FormatPt(Left)} {FormatPt(Bottom)} {FormatPt(Right)} {FormatPt(Top)} ]");

    private static string FormatPt(double v) =>
        (Math.Abs(v) < 0.0005 ? 0.0 : v).ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>Options for opening and reading a PDF binary document.</summary>
public sealed record PdfReadOptions(string? Password = null);

/// <summary>Document metadata parsed from the PDF /Info dictionary or XMP metadata stream.</summary>
public sealed record PdfDocumentMetadata(
    string? Title,
    string? Author,
    string? Subject,
    string? Keywords,
    string? Creator,
    string? Producer);

/// <summary>A single extracted word or CJK run with its bounding box in PDF points (bottom-left origin).</summary>
public sealed record PdfExtractedWord(string Text, PdfRect BoundingBox, double FontSizePt);

/// <summary>An embedded PDF Image XObject extracted from a page with placement coordinates and raw/mask bytes.</summary>
public sealed record PdfExtractedImage(
    int PageNumber,
    int WidthPx,
    int HeightPx,
    PdfRect BoundingBox,
    string ColorSpace,
    int BitsPerComponent,
    string? Filter,
    byte[] RawBytes,
    byte[]? SoftMaskBytes = null,
    int? SoftMaskWidthPx = null,
    int? SoftMaskHeightPx = null)
{
    /// <summary>
    /// Encodes decoded raw pixel samples (DeviceRGB / DeviceGray / DeviceCMYK + optional /SMask) to PNG bytes.
    /// Returns <see langword="false"/> for pass-through compressed formats such as JPEG (<c>DCTDecode</c>) where
    /// <see cref="RawBytes"/> already holds the encoded image stream.
    /// </summary>
    public bool TryGetPngBytes(out byte[] pngBytes)
    {
        pngBytes = [];
        if (WidthPx <= 0 || HeightPx <= 0 || RawBytes.Length == 0)
            return false;

        if (string.Equals(Filter, "DCTDecode", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Filter, "JPXDecode", StringComparison.OrdinalIgnoreCase))
            return false;

        long pixelCountLong = (long)WidthPx * HeightPx;
        if (pixelCountLong <= 0 || pixelCountLong > 64_000_000L)
            return false;
        int pixelCount = (int)pixelCountLong;

        byte[] rgba = new byte[checked(pixelCount * 4)];
        int bpc = BitsPerComponent > 0 ? BitsPerComponent : 8;
        if (bpc != 8)
            return false;

        if (string.Equals(ColorSpace, "DeviceRGB", StringComparison.OrdinalIgnoreCase))
        {
            if (RawBytes.Length < pixelCount * 3) return false;
            for (int p = 0; p < pixelCount; p++)
            {
                int si = p * 3, di = p * 4;
                rgba[di] = RawBytes[si];
                rgba[di + 1] = RawBytes[si + 1];
                rgba[di + 2] = RawBytes[si + 2];
                rgba[di + 3] = 255;
            }
        }
        else if (string.Equals(ColorSpace, "DeviceGray", StringComparison.OrdinalIgnoreCase))
        {
            if (RawBytes.Length < pixelCount) return false;
            for (int p = 0; p < pixelCount; p++)
            {
                byte g = RawBytes[p];
                int di = p * 4;
                rgba[di] = g;
                rgba[di + 1] = g;
                rgba[di + 2] = g;
                rgba[di + 3] = 255;
            }
        }
        else if (string.Equals(ColorSpace, "DeviceCMYK", StringComparison.OrdinalIgnoreCase))
        {
            if (RawBytes.Length < pixelCount * 4) return false;
            for (int p = 0; p < pixelCount; p++)
            {
                int si = p * 4, di = p * 4;
                double c = RawBytes[si] / 255.0;
                double m = RawBytes[si + 1] / 255.0;
                double y = RawBytes[si + 2] / 255.0;
                double k = RawBytes[si + 3] / 255.0;
                rgba[di] = (byte)Math.Clamp((int)Math.Round(255.0 * (1.0 - c) * (1.0 - k)), 0, 255);
                rgba[di + 1] = (byte)Math.Clamp((int)Math.Round(255.0 * (1.0 - m) * (1.0 - k)), 0, 255);
                rgba[di + 2] = (byte)Math.Clamp((int)Math.Round(255.0 * (1.0 - y) * (1.0 - k)), 0, 255);
                rgba[di + 3] = 255;
            }
        }
        else
        {
            return false;
        }

        bool hasNonOpaqueAlpha = false;
        if (SoftMaskBytes is { Length: > 0 } && SoftMaskBytes.Length >= pixelCount &&
            (SoftMaskWidthPx is null || SoftMaskWidthPx == WidthPx) &&
            (SoftMaskHeightPx is null || SoftMaskHeightPx == HeightPx))
        {
            for (int p = 0; p < pixelCount; p++)
            {
                byte a = SoftMaskBytes[p];
                rgba[p * 4 + 3] = a;
                if (a < 255) hasNonOpaqueAlpha = true;
            }
        }

        pngBytes = PureManagedImageCodec.EncodePng(new DecodedRgbaImage(WidthPx, HeightPx, rgba, hasNonOpaqueAlpha));
        return pngBytes.Length > 0;
    }
}

internal abstract record PdfObject;

internal sealed record PdfNull : PdfObject
{
    public static readonly PdfNull Instance = new();
}

internal sealed record PdfBool(bool Value) : PdfObject
{
    public static readonly PdfBool True = new(true);
    public static readonly PdfBool False = new(false);
}

internal sealed record PdfNumber(double Value, bool IsInteger = false) : PdfObject
{
    private const int MinCachedInt = -16;
    private const int MaxCachedInt = 512;
    private static readonly PdfNumber[] CachedInts = CreateCachedInts();

    private static PdfNumber[] CreateCachedInts()
    {
        var arr = new PdfNumber[MaxCachedInt - MinCachedInt + 1];
        for (int i = 0; i < arr.Length; i++)
            arr[i] = new PdfNumber(MinCachedInt + i, IsInteger: true);
        return arr;
    }

    public static PdfNumber FromInt(long value) =>
        value is >= MinCachedInt and <= MaxCachedInt
            ? CachedInts[(int)value - MinCachedInt]
            : new PdfNumber(value, IsInteger: true);

    public int AsInt => (int)Math.Round(Value);
    public long AsLong => (long)Math.Round(Value);
}

internal sealed record PdfName(string Name) : PdfObject;

internal sealed record PdfString(byte[] RawBytes, bool IsHex = false) : PdfObject
{
    public string ToDecodedText()
    {
        if (RawBytes.Length == 0) return string.Empty;
        if (RawBytes.Length >= 2 && RawBytes[0] == 0xFE && RawBytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(RawBytes, 2, RawBytes.Length - 2);
        if (RawBytes.Length >= 2 && RawBytes[0] == 0xFF && RawBytes[1] == 0xFE)
            return Encoding.Unicode.GetString(RawBytes, 2, RawBytes.Length - 2);
        if (RawBytes.Length >= 3 && RawBytes[0] == 0xEF && RawBytes[1] == 0xBB && RawBytes[2] == 0xBF)
            return Encoding.UTF8.GetString(RawBytes, 3, RawBytes.Length - 3);
        return DecodePdfDocEncoding(RawBytes);
    }

    internal static string DecodePdfDocEncoding(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty) return string.Empty;

        bool hasSpecial = false;
        for (int i = 0; i < bytes.Length; i++)
        {
            byte b = bytes[i];
            if (b is >= 0x80 and <= 0xA0)
            {
                hasSpecial = true;
                break;
            }
        }

        if (!hasSpecial)
            return Encoding.Latin1.GetString(bytes);

        Span<char> chars = bytes.Length <= 256 ? stackalloc char[bytes.Length] : new char[bytes.Length];
        for (int i = 0; i < bytes.Length; i++)
        {
            byte b = bytes[i];
            chars[i] = b switch
            {
                0x80 => '\u2022', 0x81 => '\u2020', 0x82 => '\u2021', 0x83 => '\u2026',
                0x84 => '\u2014', 0x85 => '\u2013', 0x86 => '\u0192', 0x87 => '\u2044',
                0x88 => '\u2039', 0x89 => '\u203A', 0x8A => '\u2212', 0x8B => '\u2030',
                0x8C => '\u201E', 0x8D => '\u201C', 0x8E => '\u201D', 0x8F => '\u2018',
                0x90 => '\u2019', 0x91 => '\u201A', 0x92 => '\u2122', 0x93 => '\uFB01',
                0x94 => '\uFB02', 0x95 => '\u0141', 0x96 => '\u0152', 0x97 => '\u0160',
                0x98 => '\u0178', 0x99 => '\u017D', 0x9A => '\u0131', 0x9B => '\u0142',
                0x9C => '\u0153', 0x9D => '\u0161', 0x9E => '\u017E', 0xA0 => '\u20AC',
                _ => (char)b
            };
        }
        return new string(chars);
    }
}

internal sealed record PdfArray(IReadOnlyList<PdfObject> Items) : PdfObject
{
    public int Count => Items.Count;
    public PdfObject this[int index] => Items[index];

    public bool TryToRect(out PdfRect rect)
    {
        if (Items.Count >= 4 &&
            Items[0] is PdfNumber n0 && Items[1] is PdfNumber n1 &&
            Items[2] is PdfNumber n2 && Items[3] is PdfNumber n3)
        {
            rect = new PdfRect(n0.Value, n1.Value, n2.Value, n3.Value).Normalized();
            return true;
        }
        rect = default;
        return false;
    }
}

internal sealed record PdfDict(IReadOnlyDictionary<string, PdfObject> Entries) : PdfObject
{
    public static readonly PdfDict Empty = new(new Dictionary<string, PdfObject>(StringComparer.Ordinal));

    public bool ContainsKey(string key) => Entries.ContainsKey(key);
    public bool TryGet(string key, out PdfObject? value) => Entries.TryGetValue(key, out value);
    public string? GetName(string key) => Entries.TryGetValue(key, out PdfObject? v) && v is PdfName n ? n.Name : null;
    public int? GetInt(string key) => Entries.TryGetValue(key, out PdfObject? v) && v is PdfNumber n ? n.AsInt : null;
    public long? GetLong(string key) => Entries.TryGetValue(key, out PdfObject? v) && v is PdfNumber n ? n.AsLong : null;
    public double? GetDouble(string key) => Entries.TryGetValue(key, out PdfObject? v) && v is PdfNumber n ? n.Value : null;
    public bool? GetBool(string key) => Entries.TryGetValue(key, out PdfObject? v) && v is PdfBool b ? b.Value : null;
    public PdfString? GetPdfString(string key) => Entries.TryGetValue(key, out PdfObject? v) && v is PdfString s ? s : null;
    public string? GetString(string key) => GetPdfString(key)?.ToDecodedText();
    public PdfArray? GetArray(string key) => Entries.TryGetValue(key, out PdfObject? v) && v is PdfArray a ? a : null;
    public PdfDict? GetDict(string key) => Entries.TryGetValue(key, out PdfObject? v) && v is PdfDict d ? d : null;
    public PdfIndirectRef? GetRef(string key) => Entries.TryGetValue(key, out PdfObject? v) && v is PdfIndirectRef r ? r : null;
}

internal sealed record PdfStream(
    PdfDict Dict,
    byte[] RawData,
    int ObjectNumber = 0,
    int GenerationNumber = 0) : PdfObject;

internal sealed record PdfIndirectRef(int ObjectNumber, int GenerationNumber = 0) : PdfObject;

internal readonly record struct PdfIndirectObject(int ObjectNumber, int GenerationNumber, PdfObject Value);

internal static class PdfVersionExtensions
{
    public static string ToHeaderVersion(this PdfVersion version) => version switch
    {
        PdfVersion.Pdf14 => "1.4",
        PdfVersion.Pdf20 => "2.0",
        _ => "1.7"
    };
}
