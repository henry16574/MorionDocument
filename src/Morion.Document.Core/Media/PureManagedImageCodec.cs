using System;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.Compression;

namespace Morion.Document.Media;

/// <summary>
/// Uncompressed 8-bit-per-channel RGBA image buffer in top-to-bottom row-major order.
/// </summary>
internal sealed record DecodedRgbaImage(
    int Width,
    int Height,
    byte[] RgbaPixels,
    bool HasNonOpaqueAlpha);

/// <summary>
/// Header inspection and metadata-stripping facade that delegates all pixel decoding, encoding,
/// and resizing to the registered <see cref="IDocumentImageCodecProvider"/> (<c>Morion.Document.Graphics</c>).
/// </summary>
internal static class PureManagedImageCodec
{
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    internal static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Returns <see langword="true"/> when <paramref name="data"/> starts with a valid <c>GIF87a</c> or <c>GIF89a</c> header.</summary>
    public static bool IsGif(ReadOnlySpan<byte> data) =>
        data.Length >= 10 &&
        data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F' &&
        data[3] == (byte)'8' && (data[4] == (byte)'7' || data[4] == (byte)'9') && data[5] == (byte)'a';

    /// <summary>Returns <see langword="true"/> when <paramref name="data"/> starts with a valid <c>RIFF....WEBP</c> container signature.</summary>
    public static bool IsWebP(ReadOnlySpan<byte> data) =>
        data.Length >= 12 &&
        data[..4].SequenceEqual("RIFF"u8) &&
        data.Slice(8, 4).SequenceEqual("WEBP"u8);

    /// <summary>Returns <see langword="true"/> when <paramref name="data"/> appears to contain an SVG XML document.</summary>
    public static bool IsSvg(ReadOnlySpan<byte> data) => SvgMediaHelper.IsSvg(data);

    /// <summary>Attempts to detect format and intrinsic pixel dimensions for PNG, JPEG, BMP, GIF, WebP, or SVG media without throwing.</summary>
    public static bool TryInspectDimensions(ReadOnlySpan<byte> data, out OoxmlImageInfo info) =>
        OoxmlImageHelper.TryInspect(data, out info);

    public static bool TryDecodePngOrBmp(ReadOnlySpan<byte> data, [NotNullWhen(true)] out DecodedRgbaImage? image)
    {
        IDocumentImageCodecProvider provider = DocumentGraphicsRegistry.RequireImageCodec();
        if (provider.TryDecode(data, out DocumentRgbaImage? decoded))
        {
            image = new DecodedRgbaImage(decoded.Width, decoded.Height, decoded.RgbaPixels, decoded.HasNonOpaqueAlpha);
            return true;
        }

        image = null;
        return false;
    }

    public static DecodedRgbaImage ResizeBilinear(DecodedRgbaImage src, int targetW, int targetH)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(targetW, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(targetH, 0);

        IDocumentImageCodecProvider provider = DocumentGraphicsRegistry.RequireImageCodec();
        DocumentRgbaImage resized = provider.Resize(
            new DocumentRgbaImage(src.Width, src.Height, src.RgbaPixels, src.HasNonOpaqueAlpha),
            targetW,
            targetH);
        return new DecodedRgbaImage(resized.Width, resized.Height, resized.RgbaPixels, resized.HasNonOpaqueAlpha);
    }

    public static byte[] EncodePng(DecodedRgbaImage img)
    {
        ArgumentNullException.ThrowIfNull(img);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(img.Width, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(img.Height, 0);

        IDocumentImageCodecProvider provider = DocumentGraphicsRegistry.RequireImageCodec();
        return provider.EncodePng(new DocumentRgbaImage(img.Width, img.Height, img.RgbaPixels, img.HasNonOpaqueAlpha));
    }

    public static byte[] EncodePngOrManagedFallback(DecodedRgbaImage img)
    {
        ArgumentNullException.ThrowIfNull(img);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(img.Width, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(img.Height, 0);

        if (DocumentGraphicsRegistry.ImageCodecProvider is { } provider)
        {
            return provider.EncodePng(new DocumentRgbaImage(img.Width, img.Height, img.RgbaPixels, img.HasNonOpaqueAlpha));
        }

        return EncodeUnfilteredRgbaPng(img.Width, img.Height, img.RgbaPixels);
    }

    private static byte[] EncodeUnfilteredRgbaPng(int width, int height, ReadOnlySpan<byte> rgba)
    {
        long strideLong = (long)width * 4L;
        long requiredBytes = strideLong * height;
        if (strideLong > int.MaxValue || requiredBytes > rgba.Length)
        {
            throw new ArgumentException("RGBA pixel buffer is smaller than width * height * 4.", nameof(rgba));
        }

        int stride = (int)strideLong;

        using var ms = new MemoryStream();
        ms.Write(PngSignature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.Slice(4, 4), height);
        ihdr[8] = 8;  // 8 bits per channel
        ihdr[9] = 6;  // Color type 6: Truecolor with alpha (RGBA)
        ihdr[10] = 0; // Compression: Deflate
        ihdr[11] = 0; // Filter: Adaptive
        ihdr[12] = 0; // Interlace: None
        WritePngChunk(ms, "IHDR"u8, ihdr);

        byte[] idatPayload;
        using (var zlibOut = new MemoryStream())
        {
            using (var zlib = new ZLibStream(zlibOut, CompressionLevel.Fastest, leaveOpen: true))
            {
                for (int y = 0; y < height; y++)
                {
                    zlib.WriteByte(0); // Filter type 0: None
                    zlib.Write(rgba.Slice(y * stride, stride));
                }
            }

            idatPayload = zlibOut.ToArray();
        }

        WritePngChunk(ms, "IDAT"u8, idatPayload);
        WritePngChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return ms.ToArray();
    }

    private static void WritePngChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> u32 = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(u32, (uint)data.Length);
        output.Write(u32);
        output.Write(type);
        if (!data.IsEmpty)
        {
            output.Write(data);
        }

        BinaryPrimitives.WriteUInt32BigEndian(u32, ComputeCrc32(type, data));
        output.Write(u32);
    }

    public static byte[] EncodeJpeg(DecodedRgbaImage img, int quality = 90)
    {
        ArgumentNullException.ThrowIfNull(img);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(img.Width, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(img.Height, 0);

        IDocumentImageCodecProvider provider = DocumentGraphicsRegistry.RequireImageCodec();
        return provider.EncodeJpeg(
            new DocumentRgbaImage(img.Width, img.Height, img.RgbaPixels, img.HasNonOpaqueAlpha),
            quality);
    }

    public static byte[] StripPngAncillaryChunks(ReadOnlySpan<byte> pngBytes)
    {
        if (pngBytes.Length < 8 || !pngBytes[..8].SequenceEqual(PngSignature))
            return pngBytes.ToArray();

        using var ms = new MemoryStream(pngBytes.Length);
        ms.Write(PngSignature);
        int offset = 8;
        bool seenIhdr = false, seenIend = false;

        while (offset + 12 <= pngBytes.Length)
        {
            uint lenU = BinaryPrimitives.ReadUInt32BigEndian(pngBytes.Slice(offset, 4));
            if (lenU > int.MaxValue || offset + 12L + lenU > pngBytes.Length)
                return pngBytes.ToArray();

            int len = (int)lenU;
            ReadOnlySpan<byte> type = pngBytes.Slice(offset + 4, 4);
            ReadOnlySpan<byte> data = pngBytes.Slice(offset + 8, len);
            if (BinaryPrimitives.ReadUInt32BigEndian(pngBytes.Slice(offset + 8 + len, 4)) != ComputeCrc32(type, data))
                return pngBytes.ToArray();

            bool keep = type.SequenceEqual("IHDR"u8) || type.SequenceEqual("PLTE"u8)
                || type.SequenceEqual("IDAT"u8) || type.SequenceEqual("IEND"u8) || type.SequenceEqual("tRNS"u8);
            if (keep)
            {
                ms.Write(pngBytes.Slice(offset, 12 + len));
                if (type.SequenceEqual("IHDR"u8)) seenIhdr = true;
                if (type.SequenceEqual("IEND"u8)) { seenIend = true; break; }
            }

            offset += 12 + len;
        }

        return seenIhdr && seenIend ? ms.ToArray() : pngBytes.ToArray();
    }

    public static byte[] StripJpegMetadata(ReadOnlySpan<byte> jpegBytes)
    {
        if (jpegBytes.Length < 4 || jpegBytes[0] != 0xFF || jpegBytes[1] != 0xD8)
            return jpegBytes.ToArray();

        using var output = new MemoryStream(jpegBytes.Length);
        output.WriteByte(0xFF);
        output.WriteByte(0xD8);

        int pos = 2;
        while (pos < jpegBytes.Length)
        {
            if (jpegBytes[pos] != 0xFF) { pos++; continue; }
            while (pos < jpegBytes.Length && jpegBytes[pos] == 0xFF) pos++;
            if (pos >= jpegBytes.Length) break;

            byte marker = jpegBytes[pos++];
            if (marker == 0x00 || marker == 0xD8) continue;
            if (marker == 0xD9) { output.WriteByte(0xFF); output.WriteByte(0xD9); break; }
            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
            {
                output.WriteByte(0xFF);
                output.WriteByte(marker);
                continue;
            }

            if (pos + 2 > jpegBytes.Length) break;
            int segmentLength = BinaryPrimitives.ReadUInt16BigEndian(jpegBytes.Slice(pos, 2));
            if (segmentLength < 2 || pos + segmentLength > jpegBytes.Length)
                return jpegBytes.ToArray();

            if (!((marker >= 0xE1 && marker <= 0xEF) || marker == 0xFE))
            {
                output.WriteByte(0xFF);
                output.WriteByte(marker);
                output.Write(jpegBytes.Slice(pos, segmentLength));
            }

            pos += segmentLength;
            if (marker == 0xDA)
                pos = CopyEntropyUntilNextMarker(jpegBytes, pos, output);
        }

        return output.ToArray();
    }

    internal static uint ComputeCrc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in type) crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        foreach (byte b in data) crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    private static int CopyEntropyUntilNextMarker(ReadOnlySpan<byte> jpegBytes, int pos, MemoryStream output)
    {
        int entropyStart = pos;
        while (pos < jpegBytes.Length)
        {
            if (jpegBytes[pos] != 0xFF) { pos++; continue; }
            int ffStart = pos;
            while (pos < jpegBytes.Length && jpegBytes[pos] == 0xFF) pos++;
            if (pos >= jpegBytes.Length) break;

            byte next = jpegBytes[pos];
            if (next == 0x00 || (next >= 0xD0 && next <= 0xD7)) { pos++; continue; }

            output.Write(jpegBytes.Slice(entropyStart, ffStart - entropyStart));
            return ffStart;
        }

        if (entropyStart < jpegBytes.Length)
            output.Write(jpegBytes.Slice(entropyStart));
        return jpegBytes.Length;
    }

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320u : c >> 1;
            table[i] = c;
        }
        return table;
    }
}
