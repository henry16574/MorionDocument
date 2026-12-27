using System;
using System.Buffers.Binary;
using System.IO;
using Morion.Document.Media;

namespace Morion.Document;

/// <summary>
/// Metadata extracted from a raster or vector image header (PNG, JPEG, BMP, GIF, WebP, or SVG).
/// </summary>
/// <param name="Format">Detected image format.</param>
/// <param name="WidthPx">Intrinsic width in pixels.</param>
/// <param name="HeightPx">Intrinsic height in pixels.</param>
/// <param name="ContentType">MIME content type (for example, <c>image/png</c>, <c>image/webp</c>, or <c>image/svg+xml</c>).</param>
/// <param name="Extension">Canonical file extension without leading dot (for example, <c>png</c>, <c>webp</c>, or <c>svg</c>).</param>
public readonly record struct OoxmlImageInfo(
    OoxmlImageFormat Format,
    int WidthPx,
    int HeightPx,
    string ContentType,
    string Extension);

/// <summary>
/// Pure managed binary and XML header parser for PNG, JPEG, BMP, GIF, WebP (VP8/VP8L/VP8X),
/// and SVG images with zero native dependencies.
/// </summary>
public static class OoxmlImageHelper
{
    /// <summary>
    /// Inspects raw image bytes and returns format, pixel dimensions, MIME content type, and extension.
    /// Throws <see cref="InvalidDataException"/> if the image header is unsupported or malformed.
    /// </summary>
    public static OoxmlImageInfo Inspect(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 24 &&
            data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
            data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A &&
            data[12] == (byte)'I' && data[13] == (byte)'H' && data[14] == (byte)'D' && data[15] == (byte)'R')
        {
            int width = BinaryPrimitives.ReadInt32BigEndian(data.Slice(16, 4));
            int height = BinaryPrimitives.ReadInt32BigEndian(data.Slice(20, 4));
            if (width <= 0 || height <= 0)
            {
                throw new InvalidDataException("PNG header contains non-positive dimensions.");
            }

            return new OoxmlImageInfo(OoxmlImageFormat.Png, width, height, "image/png", "png");
        }

        if (data.Length >= 10 &&
            data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F' &&
            data[3] == (byte)'8' && (data[4] == (byte)'7' || data[4] == (byte)'9') && data[5] == (byte)'a')
        {
            int width = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(6, 2));
            int height = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(8, 2));
            if (width <= 0 || height <= 0)
            {
                throw new InvalidDataException("GIF header contains non-positive dimensions.");
            }

            return new OoxmlImageInfo(OoxmlImageFormat.Gif, width, height, "image/gif", "gif");
        }

        if (data.Length >= 26 && data[0] == (byte)'B' && data[1] == (byte)'M')
        {
            uint pixelOffset = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(10, 4));
            int dibSize = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(14, 4));
            if (dibSize is not (12 or 16 or 40 or 52 or 56 or 64 or 108 or 124) ||
                data.Length < 14 + dibSize ||
                (pixelOffset != 0 && pixelOffset < 14u + (uint)dibSize))
            {
                throw new InvalidDataException("BMP header contains an unrecognized DIB header size or pixel offset.");
            }

            int width;
            int height;
            if (dibSize == 12)
            {
                width = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(18, 2));
                height = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(20, 2));
            }
            else
            {
                width = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(18, 4));
                int rawHeight = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(22, 4));
                if (rawHeight == int.MinValue)
                {
                    throw new InvalidDataException("BMP header contains an invalid height value.");
                }

                height = Math.Abs(rawHeight);
            }

            if (width <= 0 || height <= 0)
            {
                throw new InvalidDataException("BMP header contains non-positive dimensions.");
            }

            return new OoxmlImageInfo(OoxmlImageFormat.Bmp, width, height, "image/bmp", "bmp");
        }

        if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8)
        {
            return ParseJpeg(data);
        }

        if (data.Length >= 12 &&
            data[..4].SequenceEqual("RIFF"u8) &&
            data.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return ParseWebP(data);
        }

        if (SvgMediaHelper.IsSvg(data))
        {
            return SvgMediaHelper.Inspect(data);
        }

        throw new InvalidDataException("Unsupported or corrupted image format. Supported formats: PNG, JPEG, BMP, GIF, WebP, SVG.");
    }

    /// <summary>
    /// Attempts to inspect raw image bytes without throwing on unsupported or malformed input.
    /// </summary>
    public static bool TryInspect(ReadOnlySpan<byte> data, out OoxmlImageInfo info)
    {
        try
        {
            info = Inspect(data);
            return true;
        }
        catch (InvalidDataException)
        {
            info = default;
            return false;
        }
    }

    private static OoxmlImageInfo ParseWebP(ReadOnlySpan<byte> data)
    {
        int offset = 12;
        while (offset + 8 <= data.Length)
        {
            ReadOnlySpan<byte> fourCc = data.Slice(offset, 4);
            uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset + 4, 4));
            int payload = offset + 8;

            if (fourCc.SequenceEqual("VP8X"u8))
            {
                if (chunkSize < 10 || payload + 10 > data.Length)
                {
                    throw new InvalidDataException("Truncated WebP VP8X header.");
                }

                int width = 1 + (data[payload + 4] | (data[payload + 5] << 8) | (data[payload + 6] << 16));
                int height = 1 + (data[payload + 7] | (data[payload + 8] << 8) | (data[payload + 9] << 16));
                return new OoxmlImageInfo(OoxmlImageFormat.WebP, width, height, "image/webp", "webp");
            }

            if (fourCc.SequenceEqual("VP8L"u8))
            {
                if (chunkSize < 5 || payload + 5 > data.Length || data[payload] != 0x2F)
                {
                    throw new InvalidDataException("Invalid or truncated WebP VP8L lossless header.");
                }

                uint bits = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(payload + 1, 4));
                int width = (int)(bits & 0x3FFFu) + 1;
                int height = (int)((bits >> 14) & 0x3FFFu) + 1;
                return new OoxmlImageInfo(OoxmlImageFormat.WebP, width, height, "image/webp", "webp");
            }

            if (fourCc.SequenceEqual("VP8 "u8))
            {
                if (chunkSize < 10 || payload + 10 > data.Length)
                {
                    throw new InvalidDataException("Truncated WebP VP8 lossy header.");
                }

                if ((data[payload] & 0x01) != 0 ||
                    data[payload + 3] != 0x9D || data[payload + 4] != 0x01 || data[payload + 5] != 0x2A)
                {
                    throw new InvalidDataException("Invalid WebP VP8 keyframe start code.");
                }

                int width = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(payload + 6, 2)) & 0x3FFF;
                int height = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(payload + 8, 2)) & 0x3FFF;
                if (width <= 0 || height <= 0)
                {
                    throw new InvalidDataException("WebP VP8 header contains non-positive dimensions.");
                }

                return new OoxmlImageInfo(OoxmlImageFormat.WebP, width, height, "image/webp", "webp");
            }

            long paddedSize = (long)chunkSize + (chunkSize & 1u);
            long nextOffset = (long)payload + paddedSize;
            if (nextOffset <= offset || nextOffset > data.Length)
            {
                break;
            }

            offset = (int)nextOffset;
        }

        throw new InvalidDataException("WebP container does not contain a valid VP8, VP8L, or VP8X header.");
    }

    private static OoxmlImageInfo ParseJpeg(ReadOnlySpan<byte> data)
    {
        int offset = 2;
        while (offset + 1 < data.Length)
        {
            while (offset < data.Length && data[offset] != 0xFF)
            {
                offset++;
            }

            while (offset < data.Length && data[offset] == 0xFF)
            {
                offset++;
            }

            if (offset >= data.Length)
            {
                break;
            }

            byte marker = data[offset++];
            if (marker == 0x00 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7) || marker == 0xD8)
            {
                continue;
            }

            if (marker == 0xD9 || marker == 0xDA)
            {
                break;
            }

            if (offset + 2 > data.Length)
            {
                break;
            }

            int segmentLength = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
            if (segmentLength < 2 || offset + segmentLength > data.Length)
            {
                break;
            }

            bool isSof = (marker >= 0xC0 && marker <= 0xC3)
                || (marker >= 0xC5 && marker <= 0xC7)
                || (marker >= 0xC9 && marker <= 0xCB)
                || (marker >= 0xCD && marker <= 0xCF);

            if (isSof && segmentLength >= 7)
            {
                int height = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset + 3, 2));
                int width = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset + 5, 2));
                if (width <= 0 || height <= 0)
                {
                    throw new InvalidDataException("JPEG SOF segment contains non-positive dimensions.");
                }

                return new OoxmlImageInfo(OoxmlImageFormat.Jpeg, width, height, "image/jpeg", "jpg");
            }

            offset += segmentLength;
        }

        throw new InvalidDataException("JPEG image does not contain a valid Start-of-Frame (SOF) marker.");
    }
}
