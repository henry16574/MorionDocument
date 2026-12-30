using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure managed PDF stream filter decoder supporting single and chained filters:
/// FlateDecode (with PNG 10..15 &amp; TIFF 2 predictors), ASCIIHexDecode, ASCII85Decode,
/// RunLengthDecode, LZWDecode (EarlyChange 0/1 + predictors), and pass-through DCTDecode/JPXDecode.
/// </summary>
internal static class PdfStreamFilters
{
    private const int MaxDecodedStreamBytes = 128 * 1024 * 1024;

    public static byte[] Decode(byte[] rawData, PdfDict streamDict, Func<PdfObject?, PdfObject?> resolve)
    {
        ArgumentNullException.ThrowIfNull(rawData);
        ArgumentNullException.ThrowIfNull(streamDict);
        ArgumentNullException.ThrowIfNull(resolve);

        if (rawData.Length == 0 || !streamDict.TryGet("Filter", out PdfObject? rawFilter))
            return rawData;

        PdfObject? filterObj = resolve(rawFilter);
        if (filterObj is PdfName singleName)
        {
            if (IsPassThroughImageFilter(singleName.Name))
                return rawData;

            PdfDict? singleParms = null;
            if (streamDict.TryGet("DecodeParms", out PdfObject? rawSingleParms))
            {
                PdfObject? parmsObj = resolve(rawSingleParms);
                if (parmsObj is PdfDict d)
                    singleParms = d;
                else if (parmsObj is PdfArray pa && pa.Count > 0)
                    singleParms = resolve(pa[0]) as PdfDict;
            }

            return ApplySingleFilter(rawData, singleName.Name, singleParms);
        }

        if (filterObj is not PdfArray filterArr || filterArr.Count == 0)
            return rawData;

        var filters = new List<string>(filterArr.Count);
        foreach (PdfObject item in filterArr.Items)
        {
            if (resolve(item) is PdfName fn) filters.Add(fn.Name);
        }

        if (filters.Count == 0) return rawData;

        List<PdfDict?>? parmsList = null;
        if (streamDict.TryGet("DecodeParms", out PdfObject? rawParms))
        {
            PdfObject? parmsObj = resolve(rawParms);
            if (parmsObj is PdfDict singleDict)
            {
                parmsList = [singleDict];
            }
            else if (parmsObj is PdfArray parmsArr)
            {
                parmsList = new List<PdfDict?>(parmsArr.Count);
                foreach (PdfObject item in parmsArr.Items)
                    parmsList.Add(resolve(item) as PdfDict);
            }
        }

        byte[] current = rawData;
        for (int i = 0; i < filters.Count; i++)
        {
            string filter = filters[i];
            PdfDict? parms = parmsList is not null && i < parmsList.Count ? parmsList[i] : null;
            if (IsPassThroughImageFilter(filter))
                return current;

            current = ApplySingleFilter(current, filter, parms);
        }

        return current;
    }

    internal static bool IsPassThroughImageFilter(string? filterName) =>
        filterName is "DCTDecode" or "DCT" or "JPXDecode" or "CCITTFaxDecode" or "CCF" or "JBIG2Decode";

    internal static byte[] ApplySingleFilter(byte[] input, string filterName, PdfDict? decodeParms) => filterName switch
    {
        "FlateDecode" or "Fl" => ApplyPredictorIfNeeded(DecodeFlate(input), decodeParms),
        "ASCIIHexDecode" or "AHx" => DecodeAsciiHex(input),
        "ASCII85Decode" or "A85" => DecodeAscii85(input),
        "RunLengthDecode" or "RL" => DecodeRunLength(input),
        "LZWDecode" or "LZW" => ApplyPredictorIfNeeded(DecodeLzw(input, decodeParms), decodeParms),
        "Crypt" => input,
        _ => input
    };

    internal static byte[] DecodeFlate(byte[] input)
    {
        if (input.Length == 0) return [];

        // 1. Standard zlib stream (RFC 1950) at offset 0 BEFORE trimming whitespace
        if (LooksLikeZlibHeader(input, 0) && TryDecompressZlib(input, 0, out byte[] result))
            return result;

        // 2. Raw deflate at offset 0 BEFORE trimming whitespace (valid raw deflate can start with 0x0A/0x0D/0x20)
        if (input.Length > 2 && TryDecompressRawDeflate(input, 2, out result))
            return result;
        if (TryDecompressRawDeflate(input, 0, out result))
            return result;

        // 3. Fallback: trim leading whitespace occasionally inserted by non-compliant producers
        int offset = 0;
        while (offset < input.Length && input[offset] is (byte)'\r' or (byte)'\n' or (byte)' ')
            offset++;
        if (offset == 0 || offset >= input.Length) return input;

        if (LooksLikeZlibHeader(input, offset) && TryDecompressZlib(input, offset, out result))
            return result;
        if (offset + 2 < input.Length && TryDecompressRawDeflate(input, offset + 2, out result))
            return result;
        if (TryDecompressRawDeflate(input, offset, out result))
            return result;

        return input;
    }

    private static bool LooksLikeZlibHeader(byte[] data, int offset)
    {
        if (offset + 2 > data.Length) return false;
        int cmf = data[offset];
        int flg = data[offset + 1];
        return (cmf & 0x0F) == 8 && ((cmf >> 4) & 0x0F) <= 7 && (((cmf << 8) | flg) % 31) == 0;
    }

    private const string SizeLimitErrorMessage = "Decoded PDF stream exceeded safety size limit.";

    private static bool TryDecompressZlib(byte[] data, int offset, out byte[] output)
    {
        try
        {
            using var ms = new MemoryStream(data, offset, data.Length - offset, writable: false);
            using var z = new ZLibStream(ms, CompressionMode.Decompress);
            output = ReadBounded(z);
            return true;
        }
        catch (InvalidDataException ex) when (!string.Equals(ex.Message, SizeLimitErrorMessage, StringComparison.Ordinal))
        {
            output = [];
            return false;
        }
    }

    private static bool TryDecompressRawDeflate(byte[] data, int offset, out byte[] output)
    {
        try
        {
            using var ms = new MemoryStream(data, offset, data.Length - offset, writable: false);
            using var d = new DeflateStream(ms, CompressionMode.Decompress);
            output = ReadBounded(d);
            return true;
        }
        catch (InvalidDataException ex) when (!string.Equals(ex.Message, SizeLimitErrorMessage, StringComparison.Ordinal))
        {
            output = [];
            return false;
        }
    }

    private static byte[] ReadBounded(Stream stream)
    {
        const int FastBufferSize = 32768;
        byte[] scratch = ArrayPool<byte>.Shared.Rent(FastBufferSize);
        try
        {
            int firstTotal = 0;
            while (firstTotal < FastBufferSize)
            {
                int r = stream.Read(scratch, firstTotal, FastBufferSize - firstTotal);
                if (r <= 0)
                {
                    if (firstTotal == 0) return [];
                    byte[] exact = GC.AllocateUninitializedArray<byte>(firstTotal);
                    Buffer.BlockCopy(scratch, 0, exact, 0, firstTotal);
                    return exact;
                }
                firstTotal += r;
            }

            // Probe if stream ended right at FastBufferSize before allocating a MemoryStream
            int extraRead = stream.ReadByte();
            if (extraRead < 0)
            {
                byte[] exact = GC.AllocateUninitializedArray<byte>(firstTotal);
                Buffer.BlockCopy(scratch, 0, exact, 0, firstTotal);
                return exact;
            }

            using var outMs = new MemoryStream(FastBufferSize * 2);
            outMs.Write(scratch, 0, firstTotal);
            outMs.WriteByte((byte)extraRead);
            int total = firstTotal + 1;
            int read;
            while ((read = stream.Read(scratch, 0, FastBufferSize)) > 0)
            {
                total += read;
                if (total > MaxDecodedStreamBytes)
                    throw new InvalidDataException(SizeLimitErrorMessage);
                outMs.Write(scratch, 0, read);
            }
            return outMs.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }

    private static void EnsureDecodedSizeLimit(long length)
    {
        if (length > MaxDecodedStreamBytes)
            throw new InvalidDataException(SizeLimitErrorMessage);
    }

    internal static byte[] DecodeAsciiHex(byte[] input)
    {
        using var ms = new MemoryStream(Math.Min(input.Length / 2, 65536));
        int high = -1;
        foreach (byte b in input)
        {
            if (b == (byte)'>') break;
            if (PdfTokenizer.IsWhitespace(b)) continue;
            int nibble = b switch
            {
                >= (byte)'0' and <= (byte)'9' => b - (byte)'0',
                >= (byte)'A' and <= (byte)'F' => b - (byte)'A' + 10,
                >= (byte)'a' and <= (byte)'f' => b - (byte)'a' + 10,
                _ => -1
            };
            if (nibble < 0) continue;
            if (high < 0) high = nibble;
            else
            {
                EnsureDecodedSizeLimit(ms.Length + 1);
                ms.WriteByte((byte)((high << 4) | nibble));
                high = -1;
            }
        }
        if (high >= 0)
        {
            EnsureDecodedSizeLimit(ms.Length + 1);
            ms.WriteByte((byte)(high << 4));
        }
        return ms.ToArray();
    }

    internal static byte[] DecodeAscii85(byte[] input)
    {
        using var ms = new MemoryStream(Math.Min(input.Length, 65536));
        Span<ulong> tuple = stackalloc ulong[5];
        int count = 0;

        int start = 0;
        while (start < input.Length && PdfTokenizer.IsWhitespace(input[start]))
            start++;
        if (start + 1 < input.Length && input[start] == (byte)'<' && input[start + 1] == (byte)'~')
            start += 2;

        for (int i = start; i < input.Length; i++)
        {
            byte b = input[i];
            if (PdfTokenizer.IsWhitespace(b)) continue;
            if (b == (byte)'~') break; // ~> EOD
            if (b == (byte)'z')
            {
                if (count != 0) throw new InvalidDataException("Invalid 'z' inside ASCII85 group.");
                EnsureDecodedSizeLimit(ms.Length + 4);
                ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(0);
                continue;
            }

            if (b < (byte)'!' || b > (byte)'u') continue;
            tuple[count++] = (ulong)(b - (byte)'!');
            if (count == 5)
            {
                ulong val = ((((tuple[0] * 85UL + tuple[1]) * 85UL + tuple[2]) * 85UL + tuple[3]) * 85UL) + tuple[4];
                if (val > uint.MaxValue)
                    throw new InvalidDataException("ASCII85 5-tuple exceeds 32-bit unsigned integer range.");
                EnsureDecodedSizeLimit(ms.Length + 4);
                ms.WriteByte((byte)(val >> 24));
                ms.WriteByte((byte)(val >> 16));
                ms.WriteByte((byte)(val >> 8));
                ms.WriteByte((byte)val);
                count = 0;
            }
        }

        if (count == 1)
            throw new InvalidDataException("Invalid trailing single character in ASCII85 stream.");

        if (count > 1)
        {
            for (int k = count; k < 5; k++) tuple[k] = 84UL; // pad with 'u'
            ulong val = ((((tuple[0] * 85UL + tuple[1]) * 85UL + tuple[2]) * 85UL + tuple[3]) * 85UL) + tuple[4];
            if (val > uint.MaxValue)
                throw new InvalidDataException("ASCII85 partial tuple exceeds 32-bit unsigned integer range.");
            int emit = count - 1;
            EnsureDecodedSizeLimit(ms.Length + emit);
            if (emit >= 1) ms.WriteByte((byte)(val >> 24));
            if (emit >= 2) ms.WriteByte((byte)(val >> 16));
            if (emit >= 3) ms.WriteByte((byte)(val >> 8));
        }

        return ms.ToArray();
    }

    internal static byte[] DecodeRunLength(byte[] input)
    {
        using var ms = new MemoryStream((int)Math.Min(input.Length * 2L, 65536L));
        int i = 0;
        while (i < input.Length)
        {
            byte len = input[i++];
            if (len == 128) break; // EOD
            if (len < 128)
            {
                int copy = Math.Min(len + 1, input.Length - i);
                EnsureDecodedSizeLimit(ms.Length + copy);
                ms.Write(input, i, copy);
                i += copy;
            }
            else
            {
                if (i >= input.Length) break;
                byte val = input[i++];
                int repeat = 257 - len;
                EnsureDecodedSizeLimit(ms.Length + repeat);
                for (int k = 0; k < repeat; k++) ms.WriteByte(val);
            }
        }
        return ms.ToArray();
    }

    internal static byte[] DecodeLzw(byte[] input, PdfDict? decodeParms)
    {
        int earlyChange = decodeParms?.GetInt("EarlyChange") ?? 1;
        using var ms = new MemoryStream((int)Math.Min(input.Length * 2L, 65536L));
        var table = new List<byte[]>(4096);
        ResetLzwTable(table);

        long bitPos = 0;
        long totalBits = (long)input.Length * 8L;
        int codeSize = 9;
        byte[]? prev = null;

        while (bitPos + codeSize <= totalBits)
        {
            int code = ReadMsbBits(input, ref bitPos, codeSize);
            if (code == 257) break; // EOD
            if (code == 256)
            {
                ResetLzwTable(table);
                codeSize = 9;
                prev = null;
                continue;
            }

            byte[] entry;
            if (code < table.Count)
            {
                entry = table[code];
            }
            else if (code == table.Count && prev is not null)
            {
                entry = new byte[prev.Length + 1];
                Buffer.BlockCopy(prev, 0, entry, 0, prev.Length);
                entry[^1] = prev[0];
            }
            else
            {
                break;
            }

            EnsureDecodedSizeLimit(ms.Length + entry.Length);
            ms.Write(entry, 0, entry.Length);
            if (prev is not null && table.Count < 4096)
            {
                byte[] next = new byte[prev.Length + 1];
                Buffer.BlockCopy(prev, 0, next, 0, prev.Length);
                next[^1] = entry[0];
                table.Add(next);

                int threshold = (1 << codeSize) - (earlyChange != 0 ? 1 : 0);
                if (table.Count >= threshold && codeSize < 12)
                    codeSize++;
            }
            prev = entry;
        }

        return ms.ToArray();
    }

    private static void ResetLzwTable(List<byte[]> table)
    {
        table.Clear();
        for (int i = 0; i < 256; i++) table.Add([(byte)i]);
        table.Add([]); // 256: Clear
        table.Add([]); // 257: EOD
    }

    private static int ReadMsbBits(byte[] data, ref long bitPos, int count)
    {
        int result = 0;
        for (int i = 0; i < count; i++)
        {
            int byteIdx = (int)(bitPos >> 3);
            int bitOffset = 7 - (int)(bitPos & 7);
            result = (result << 1) | ((data[byteIdx] >> bitOffset) & 1);
            bitPos++;
        }
        return result;
    }

    internal static byte[] ApplyPredictorIfNeeded(byte[] decoded, PdfDict? decodeParms)
    {
        if (decodeParms is null || decoded.Length == 0) return decoded;
        int predictor = decodeParms.GetInt("Predictor") ?? 1;
        if (predictor <= 1) return decoded;

        int colors = Math.Max(1, decodeParms.GetInt("Colors") ?? 1);
        int bitsPerComponent = Math.Max(1, decodeParms.GetInt("BitsPerComponent") ?? 8);
        int columns = Math.Max(1, decodeParms.GetInt("Columns") ?? 1);

        if (predictor == 2)
            return UnfilterTiffPredictor2(decoded, colors, bitsPerComponent, columns);
        if (predictor >= 10 && predictor <= 15)
            return UnfilterPngPredictor(decoded, colors, bitsPerComponent, columns);

        return decoded;
    }

    private static byte[] UnfilterTiffPredictor2(byte[] data, int colors, int bpc, int columns)
    {
        long rowBytesLong = ((long)columns * colors * bpc + 7L) / 8L;
        if (rowBytesLong <= 0 || rowBytesLong > data.Length) return data;
        int rowBytes = (int)rowBytesLong;
        byte[] result = (byte[])data.Clone();

        if (bpc == 8)
        {
            for (int rowStart = 0; rowStart <= result.Length - rowBytes; rowStart += rowBytes)
            {
                for (int i = colors; i < rowBytes; i++)
                    result[rowStart + i] = (byte)(result[rowStart + i] + result[rowStart + i - colors]);
            }
        }
        else if (bpc is 1 or 2 or 4)
        {
            long totalSamples = (long)columns * colors;
            int mask = (1 << bpc) - 1;
            for (int rowStart = 0; rowStart <= result.Length - rowBytes; rowStart += rowBytes)
            {
                for (long s = colors; s < totalSamples; s++)
                {
                    long curBit = s * bpc;
                    int curByte = rowStart + (int)(curBit >> 3);
                    int curShift = 8 - bpc - (int)(curBit & 7);
                    long prevBit = (s - colors) * bpc;
                    int prevByte = rowStart + (int)(prevBit >> 3);
                    int prevShift = 8 - bpc - (int)(prevBit & 7);
                    int curVal = (result[curByte] >> curShift) & mask;
                    int prevVal = (result[prevByte] >> prevShift) & mask;
                    int recon = (curVal + prevVal) & mask;
                    result[curByte] = (byte)((result[curByte] & ~(mask << curShift)) | (recon << curShift));
                }
            }
        }
        else if (bpc == 16)
        {
            long strideLong = (long)colors * 2L;
            if (strideLong > rowBytes) return result;
            int stride = (int)strideLong;
            for (int rowStart = 0; rowStart <= result.Length - rowBytes; rowStart += rowBytes)
            {
                for (int i = stride; i + 1 < rowBytes; i += 2)
                {
                    int cur = (result[rowStart + i] << 8) | result[rowStart + i + 1];
                    int prev = (result[rowStart + i - stride] << 8) | result[rowStart + i - stride + 1];
                    int sum = (cur + prev) & 0xFFFF;
                    result[rowStart + i] = (byte)(sum >> 8);
                    result[rowStart + i + 1] = (byte)sum;
                }
            }
        }

        return result;
    }

    private static byte[] UnfilterPngPredictor(byte[] data, int colors, int bpc, int columns)
    {
        long bppLong = Math.Max(1L, ((long)colors * bpc + 7L) / 8L);
        long rowBytesLong = ((long)columns * colors * bpc + 7L) / 8L;
        long strideLong = rowBytesLong + 1L;
        if (rowBytesLong <= 0 || bppLong > int.MaxValue || strideLong > data.Length) return data;

        int bpp = (int)bppLong;
        int rowBytes = (int)rowBytesLong;
        int stride = (int)strideLong;
        int rowCount = data.Length / stride;
        EnsureDecodedSizeLimit((long)rowCount * rowBytes);
        byte[] output = new byte[rowCount * rowBytes];
        byte[] prevRow = ArrayPool<byte>.Shared.Rent(rowBytes);
        prevRow.AsSpan(0, rowBytes).Clear();
        try
        {
            for (int r = 0; r < rowCount; r++)
            {
                int srcOff = r * stride;
                byte filterType = data[srcOff];
                int dstOff = r * rowBytes;

                for (int i = 0; i < rowBytes; i++)
                {
                    byte raw = data[srcOff + 1 + i];
                    int a = i >= bpp ? output[dstOff + i - bpp] : 0;
                    int b = prevRow[i];
                    int c = i >= bpp ? prevRow[i - bpp] : 0;

                    byte recon = filterType switch
                    {
                        0 => raw,
                        1 => (byte)(raw + a),
                        2 => (byte)(raw + b),
                        3 => (byte)(raw + ((a + b) >> 1)),
                        4 => (byte)(raw + Paeth(a, b, c)),
                        _ => raw
                    };
                    output[dstOff + i] = recon;
                }

                Buffer.BlockCopy(output, dstOff, prevRow, 0, rowBytes);
            }

            return output;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(prevRow);
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : (pb <= pc ? b : c);
    }
}
