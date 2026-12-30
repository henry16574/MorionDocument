using System;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Morion.Document.Pdf.Layout;

/// <summary>
/// Deterministic, zero-randomness placeholder helpers for rapid composable PDF prototyping and testing.
/// </summary>
public static class PdfPlaceholders
{
    private static readonly string[] LoremWords =
    [
        "lorem", "ipsum", "dolor", "sit", "amet", "consectetur", "adipiscing", "elit",
        "sed", "do", "eiusmod", "tempor", "incididunt", "ut", "labore", "et",
        "dolore", "magna", "aliqua", "ut", "enim", "ad", "minim", "veniam",
        "quis", "nostrud", "exercitation", "ullamco", "laboris", "nisi", "ut", "aliquip",
        "ex", "ea", "commodo", "consequat", "duis", "aute", "irure", "dolor"
    ];

    private static readonly string[] SampleSentences =
    [
        "Enterprise architecture ensures deterministic rendering across all output channels.",
        "Pure managed pipelines avoid native runtime dependencies and guarantee NativeAOT safety.",
        "Composable layout constraints adapt gracefully to multi-page report pagination.",
        "Consistent typography and spacing establish clear visual hierarchy on every page."
    ];

    private static readonly string[] SampleColors =
    [
        "0F6CBD", "107C10", "D83B01", "8764B8", "038387", "C42B1C", "4F6BED", "5C2D91"
    ];

    /// <summary>Returns deterministic Lorem Ipsum prose containing <paramref name="wordCount"/> words.</summary>
    public static string LoremIpsum(int wordCount = 40)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(wordCount);
        var sb = new StringBuilder(wordCount * 7);
        for (int i = 0; i < wordCount; i++)
        {
            if (i > 0) sb.Append(' ');
            string w = LoremWords[i % LoremWords.Length];
            if (i == 0)
            {
                sb.Append(char.ToUpperInvariant(w[0])).Append(w.AsSpan(1));
            }
            else
            {
                sb.Append(w);
            }
        }

        sb.Append('.');
        return sb.ToString();
    }

    /// <summary>Returns a deterministic sample sentence selected by <paramref name="index"/>.</summary>
    public static string Sentence(int index = 0) =>
        SampleSentences[(int)(Math.Abs((long)index) % SampleSentences.Length)];

    /// <summary>Returns a short deterministic label string selected by <paramref name="index"/>.</summary>
    public static string Label(int index = 0) =>
        string.Create(CultureInfo.InvariantCulture, $"Placeholder Item {(Math.Abs((long)index) % 99) + 1}");

    /// <summary>Returns a deterministic 6-digit RGB hex accent color from the Fluent palette.</summary>
    public static string ColorHex(int index = 0) =>
        SampleColors[(int)(Math.Abs((long)index) % SampleColors.Length)];

    /// <summary>Generates a deterministic, valid RGBA PNG image placeholder without any external imaging library.</summary>
    public static byte[] ImagePng(
        int widthPx = 120,
        int heightPx = 80,
        string backgroundHex = "E1DFDD",
        string accentHex = "0F6CBD")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(widthPx);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heightPx);
        int w = Math.Min(widthPx, 1024);
        int h = Math.Min(heightPx, 1024);

        (double bgR, double bgG, double bgB) = PdfWriterEngine.HexToRgbNormalized(backgroundHex);
        (double acR, double acG, double acB) = PdfWriterEngine.HexToRgbNormalized(accentHex);
        byte bR = (byte)Math.Round(bgR * 255.0), bG = (byte)Math.Round(bgG * 255.0), bB = (byte)Math.Round(bgB * 255.0);
        byte aR = (byte)Math.Round(acR * 255.0), aG = (byte)Math.Round(acG * 255.0), aB = (byte)Math.Round(acB * 255.0);

        int stride = 1 + w * 4;
        byte[] raw = new byte[stride * h];
        for (int y = 0; y < h; y++)
        {
            int rowOff = y * stride;
            raw[rowOff] = 0; // filter None
            for (int x = 0; x < w; x++)
            {
                bool isBorder = x < 2 || y < 2 || x >= w - 2 || y >= h - 2;
                bool isDiag = Math.Abs((x * h) - (y * w)) < Math.Max(w, h) ||
                              Math.Abs(((w - 1 - x) * h) - (y * w)) < Math.Max(w, h);
                int px = rowOff + 1 + x * 4;
                if (isBorder || isDiag)
                {
                    raw[px] = aR; raw[px + 1] = aG; raw[px + 2] = aB; raw[px + 3] = 255;
                }
                else
                {
                    raw[px] = bR; raw[px + 1] = bG; raw[px + 2] = bB; raw[px + 3] = 255;
                }
            }
        }

        byte[] compressed;
        using (var zlibOut = new MemoryStream())
        {
            using (var zlib = new ZLibStream(zlibOut, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(raw, 0, raw.Length);
            compressed = zlibOut.ToArray();
        }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), w);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), h);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        WriteChunk(png, "IHDR"u8, ihdr);
        WriteChunk(png, "IDAT"u8, compressed);
        WriteChunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream dst, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBuf, data.Length);
        dst.Write(lenBuf);
        dst.Write(type);
        dst.Write(data);

        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc32(crc, type);
        crc = UpdateCrc32(crc, data);
        BinaryPrimitives.WriteUInt32BigEndian(lenBuf, crc ^ 0xFFFFFFFFu);
        dst.Write(lenBuf);
    }

    private static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : (crc >> 1);
        }
        return crc;
    }
}
