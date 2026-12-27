using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace Morion.Document.Tests;

internal static class OoxmlTestFixtures
{
    public static readonly DateTime FixedUtc = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Builds a valid deterministic RGBA PNG image using fixed pixel colors and real zlib/CRC32.
    /// </summary>
    public static byte[] CreateDeterministicPng(int width = 16, int height = 12)
    {
        using var ms = new MemoryStream();
        ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 6;  // RGBA
        ihdr[10] = 0; // compression
        ihdr[11] = 0; // filter
        ihdr[12] = 0; // interlace
        WritePngChunk(ms, "IHDR", ihdr);

        byte[] raw = new byte[height * (1 + width * 4)];
        for (int y = 0; y < height; y++)
        {
            int rowStart = y * (1 + width * 4);
            raw[rowStart] = 0;
            for (int x = 0; x < width; x++)
            {
                int px = rowStart + 1 + x * 4;
                raw[px] = 15;
                raw[px + 1] = 108;
                raw[px + 2] = 189;
                raw[px + 3] = 255;
            }
        }

        byte[] idat;
        using (var zlibStream = new MemoryStream())
        {
            using (var z = new ZLibStream(zlibStream, CompressionLevel.Optimal, leaveOpen: true))
            {
                z.Write(raw, 0, raw.Length);
            }
            idat = zlibStream.ToArray();
        }

        WritePngChunk(ms, "IDAT", idat);
        WritePngChunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    public static byte[] CreateMinimalGif(int width = 32, int height = 24)
    {
        byte[] bytes = new byte[14];
        Encoding.ASCII.GetBytes("GIF89a", bytes.AsSpan(0, 6));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6, 2), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8, 2), (ushort)height);
        bytes[13] = 0x3B;
        return bytes;
    }

    public static byte[] CreateMinimalBmp(int width = 40, int height = 30)
    {
        byte[] bytes = new byte[54];
        bytes[0] = (byte)'B';
        bytes[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(14, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(18, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(22, 4), height);
        return bytes;
    }

    public static byte[] CreateMinimalJpegHeader(int width = 640, int height = 480)
    {
        return new byte[]
        {
            0xFF, 0xD8,
            0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00,
            0xFF, 0xC0, 0x00, 0x0B, 0x08,
            (byte)(height >> 8), (byte)(height & 0xFF),
            (byte)(width >> 8), (byte)(width & 0xFF),
            0x03, 0x01, 0x11, 0x00,
            0xFF, 0xD9
        };
    }

    public static List<string> ValidateWithOpenXmlSdk(byte[] packageBytes, OoxmlDocumentKind kind)
    {
        using var ms = new MemoryStream(packageBytes);
        OpenXmlPackage pkg = kind switch
        {
            OoxmlDocumentKind.Word => WordprocessingDocument.Open(ms, false),
            OoxmlDocumentKind.Presentation => PresentationDocument.Open(ms, false),
            OoxmlDocumentKind.Spreadsheet => SpreadsheetDocument.Open(ms, false),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        using (pkg)
        {
            var validator = new OpenXmlValidator(FileFormatVersions.Office2021);
            var errors = new List<string>();
            foreach (ValidationErrorInfo err in validator.Validate(pkg))
            {
                errors.Add($"{err.Part?.Uri}: {err.ErrorType} - {err.Description} (Path: {err.Path?.XPath})");
            }

            return errors;
        }
    }

    private static void WritePngChunk(Stream s, string type, byte[] data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
        s.Write(lenBytes);

        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes, 0, 4);
        if (data.Length > 0)
        {
            s.Write(data, 0, data.Length);
        }

        uint crc = ComputeCrc32(typeBytes, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        s.Write(crcBytes);
    }

    private static uint ComputeCrc32(byte[] typeBytes, byte[] data)
    {
        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, typeBytes);
        crc = UpdateCrc(crc, data);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint UpdateCrc(uint crc, byte[] buffer)
    {
        foreach (byte b in buffer)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : (crc >> 1);
            }
        }
        return crc;
    }
}
