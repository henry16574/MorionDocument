using System;
using System.Buffers.Text;
using System.Collections.Generic;

namespace Morion.Document.Pdf;

internal sealed partial class PdfTokenizer
{
    private PdfObject? ReadPrimitiveOrRef()
    {
        int start = _pos;
        if (!TryReadTokenBytes(out ReadOnlySpan<byte> span))
            return null;

        if (span.Length == 4)
        {
            if (span.SequenceEqual("true"u8)) return PdfBool.True;
            if (span.SequenceEqual("null"u8)) return PdfNull.Instance;
        }
        else if (span.Length == 5 && span.SequenceEqual("false"u8))
        {
            return PdfBool.False;
        }

        if (TryParseNumberSpan(span, out double val, out long intVal, out bool isInt))
        {
            if (isInt && intVal >= 0 && intVal <= int.MaxValue)
            {
                int savedAfterFirst = _pos;
                if (TryReadInt(out int gen) && gen >= 0)
                {
                    int savedAfterGen = _pos;
                    if (TryReadTokenBytes(out ReadOnlySpan<byte> rSpan) && rSpan.Length == 1 && rSpan[0] == (byte)'R')
                        return new PdfIndirectRef((int)intVal, gen);
                    _pos = savedAfterGen;
                }
                _pos = savedAfterFirst;
            }
            return isInt ? PdfNumber.FromInt(intVal) : new PdfNumber(val, IsInteger: false);
        }

        _pos = start;
        return null;
    }

    private PdfNumber? ReadNumberOnly()
    {
        if (!TryReadTokenBytes(out ReadOnlySpan<byte> span) ||
            !TryParseNumberSpan(span, out double val, out long intVal, out bool isInt))
        {
            return null;
        }

        return isInt ? PdfNumber.FromInt(intVal) : new PdfNumber(val, IsInteger: false);
    }

    private bool TryReadInt(out int value)
    {
        int saved = _pos;
        if (TryReadTokenBytes(out ReadOnlySpan<byte> span) &&
            Utf8Parser.TryParse(span, out value, out int consumed) &&
            consumed == span.Length)
        {
            return true;
        }
        _pos = saved;
        value = 0;
        return false;
    }

    private bool MatchKeyword(string keyword)
    {
        if (_pos + keyword.Length > _data.Length) return false;
        for (int i = 0; i < keyword.Length; i++)
            if (_data[_pos + i] != (byte)keyword[i]) return false;
        int end = _pos + keyword.Length;
        if (end < _data.Length && !IsWhitespace(_data[end]) && !IsDelimiter(_data[end]))
            return false;
        _pos = end;
        return true;
    }

    private void SkipInlineImage()
    {
        var dictEntries = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
        while (_pos < _data.Length)
        {
            SkipWhitespaceAndComments();
            if (MatchKeyword("ID"))
            {
                // ISO 32000-1 §8.9.7: ID is followed by a single white-space byte (or CRLF for ASCII filters)
                if (_pos < _data.Length && IsWhitespace(_data[_pos]))
                {
                    byte ws = _data[_pos++];
                    if (ws == (byte)'\r' && _pos + 2 < _data.Length &&
                        _data[_pos] == (byte)'\n' && _data[_pos + 1] == (byte)'E' && _data[_pos + 2] == (byte)'I')
                    {
                        _pos++;
                    }
                }

                // Exact byte-count fast path for unfiltered inline images with known geometry
                if (TryComputeUnfilteredInlineImageByteLength(dictEntries, out int exactBytes))
                {
                    if (exactBytes == 0 && IsEiBoundaryAt(_pos))
                    {
                        _pos += 2;
                        return;
                    }

                    int afterData = _pos + exactBytes;
                    if (exactBytes > 0 && afterData < _data.Length)
                    {
                        int probe = afterData;
                        while (probe < _data.Length && IsWhitespace(_data[probe])) probe++;
                        if (IsEiBoundaryAt(probe))
                        {
                            _pos = probe + 2;
                            return;
                        }
                    }
                }

                // Immediate empty inline image: BI ... ID EI
                if (IsEiBoundaryAt(_pos) && IsPlausiblePostInlineImage(_pos + 2))
                {
                    _pos += 2;
                    return;
                }

                int firstFallbackEi = -1;
                while (_pos + 3 <= _data.Length)
                {
                    if (IsWhitespace(_data[_pos]) && IsEiBoundaryAt(_pos + 1))
                    {
                        if (firstFallbackEi < 0) firstFallbackEi = _pos + 3;
                        if (IsPlausiblePostInlineImage(_pos + 3))
                        {
                            _pos += 3;
                            return;
                        }
                    }
                    _pos++;
                }

                _pos = firstFallbackEi >= 0 ? firstFallbackEi : _data.Length;
                return;
            }

            if (_pos < _data.Length && _data[_pos] == (byte)'/')
            {
                PdfName key = ReadName();
                PdfObject? val = ReadObject(null, 0, 0, null, 0);
                if (val is not null) dictEntries[key.Name] = val;
            }
            else if (ReadObject(null, 0, 0, null, 0) is null)
            {
                _pos++;
            }
        }
    }

    private bool IsEiBoundaryAt(int eiPos) =>
        eiPos + 2 <= _data.Length &&
        _data[eiPos] == (byte)'E' &&
        _data[eiPos + 1] == (byte)'I' &&
        (eiPos + 2 >= _data.Length || IsWhitespace(_data[eiPos + 2]) || IsDelimiter(_data[eiPos + 2]));

    private bool IsPlausiblePostInlineImage(int afterEiPos)
    {
        int p = afterEiPos;
        int checkedBytes = 0;
        while (p < _data.Length && checkedBytes < 16)
        {
            byte b = _data[p++];
            if (b is 0x09 or 0x0A or 0x0C or 0x0D or 0x20) continue;
            if (b == (byte)'%')
            {
                while (p < _data.Length && _data[p] is not ((byte)'\n' or (byte)'\r')) p++;
                continue;
            }
            // Binary NUL, control bytes, or high non-ASCII bytes right outside a string/comment indicate pixel data, not PDF operators
            if (b < 0x20 || b > 0x7E) return false;
            if (b == (byte)'(' || b == (byte)'<') return true;
            checkedBytes++;
        }
        return true;
    }

    private static bool TryComputeUnfilteredInlineImageByteLength(
        Dictionary<string, PdfObject> entries,
        out int exactBytes)
    {
        exactBytes = -1;
        if (entries.ContainsKey("F") || entries.ContainsKey("Filter"))
            return false;

        int w = (entries.TryGetValue("W", out PdfObject? wObj) ? wObj : entries.GetValueOrDefault("Width")) is PdfNumber wn ? wn.AsInt : -1;
        int h = (entries.TryGetValue("H", out PdfObject? hObj) ? hObj : entries.GetValueOrDefault("Height")) is PdfNumber hn ? hn.AsInt : -1;
        if (w < 0 || h < 0) return false;
        if (w == 0 || h == 0)
        {
            exactBytes = 0;
            return true;
        }

        bool isMask = (entries.TryGetValue("IM", out PdfObject? imObj) ? imObj : entries.GetValueOrDefault("ImageMask")) is PdfBool { Value: true };
        int bpc = isMask
            ? 1
            : ((entries.TryGetValue("BPC", out PdfObject? bObj) ? bObj : entries.GetValueOrDefault("BitsPerComponent")) is PdfNumber bn ? bn.AsInt : -1);
        if (bpc is not (1 or 2 or 4 or 8 or 16)) return false;

        int components;
        if (isMask)
        {
            components = 1;
        }
        else if ((entries.TryGetValue("CS", out PdfObject? csObj) ? csObj : entries.GetValueOrDefault("ColorSpace")) is PdfName csName)
        {
            components = csName.Name switch
            {
                "G" or "DeviceGray" or "CalGray" => 1,
                "RGB" or "DeviceRGB" or "CalRGB" => 3,
                "CMYK" or "DeviceCMYK" => 4,
                _ => -1
            };
            if (components < 0) return false;
        }
        else
        {
            return false;
        }

        long rowBytes = ((long)w * components * bpc + 7L) / 8L;
        long total = rowBytes * h;
        if (total < 0 || total > int.MaxValue - 16) return false;
        exactBytes = (int)total;
        return true;
    }

    private static bool TryParseNumberSpan(ReadOnlySpan<byte> span, out double val, out long intVal, out bool isInt)
    {
        val = 0;
        intVal = 0;
        isInt = false;
        if (span.IsEmpty) return false;

        int i = 0;
        bool neg = false;
        if (span[0] == (byte)'-') { neg = true; i = 1; }
        else if (span[0] == (byte)'+') { i = 1; }

        if (i >= span.Length) return false;

        long acc = 0;
        int digits = 0;
        int fracDigits = -1;
        while (i < span.Length)
        {
            byte b = span[i];
            if (b is >= (byte)'0' and <= (byte)'9')
            {
                if (digits >= 17)
                    goto FallbackUtf8Parser;
                acc = acc * 10 + (b - (byte)'0');
                digits++;
                if (fracDigits >= 0) fracDigits++;
                i++;
            }
            else if (b == (byte)'.' && fracDigits < 0)
            {
                fracDigits = 0;
                i++;
            }
            else
            {
                goto FallbackUtf8Parser;
            }
        }

        if (digits == 0) return false;

        if (fracDigits < 0)
        {
            intVal = neg ? -acc : acc;
            val = intVal;
            isInt = true;
            return true;
        }

        double d = acc;
        if (fracDigits > 0)
        {
            d /= fracDigits switch
            {
                1 => 10.0,
                2 => 100.0,
                3 => 1000.0,
                4 => 10000.0,
                5 => 100000.0,
                6 => 1000000.0,
                _ => Math.Pow(10.0, fracDigits)
            };
        }
        val = neg ? -d : d;
        return true;

    FallbackUtf8Parser:
        if (Utf8Parser.TryParse(span, out long parsedLong, out int consumedL) && consumedL == span.Length)
        {
            intVal = parsedLong;
            val = parsedLong;
            isInt = true;
            return true;
        }
        if (Utf8Parser.TryParse(span, out double parsedDouble, out int consumedD) &&
            consumedD == span.Length &&
            double.IsFinite(parsedDouble))
        {
            val = parsedDouble;
            isInt = false;
            return true;
        }
        return false;
    }

    private static bool TryHexNibble(byte b, out int val)
    {
        if (b is >= (byte)'0' and <= (byte)'9') { val = b - (byte)'0'; return true; }
        if (b is >= (byte)'A' and <= (byte)'F') { val = b - (byte)'A' + 10; return true; }
        if (b is >= (byte)'a' and <= (byte)'f') { val = b - (byte)'a' + 10; return true; }
        val = 0;
        return false;
    }

    internal static int IndexOfBytes(byte[] haystack, ReadOnlySpan<byte> needle, int startIndex)
    {
        if (startIndex < 0 || startIndex >= haystack.Length) return -1;
        int rel = haystack.AsSpan(startIndex).IndexOf(needle);
        return rel >= 0 ? startIndex + rel : -1;
    }
}
