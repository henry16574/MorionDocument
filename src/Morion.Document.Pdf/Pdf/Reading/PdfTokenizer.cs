using System;
using System.Buffers;
using System.Buffers.Text;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Pdf;

/// <summary>
/// Byte-level PDF lexical analyzer and recursive-descent object parser supporting ISO 32000-1/2 syntax,
/// indirect object parsing, stream extraction, and content stream tokenization.
/// </summary>
internal sealed partial class PdfTokenizer
{
    private const int MaxNestingDepth = 64;

    private static readonly FrozenDictionary<string, PdfName> CommonPdfNames = BuildCommonPdfNames();
    private static readonly FrozenDictionary<string, PdfName>.AlternateLookup<ReadOnlySpan<char>> CommonPdfNamesSpanLookup =
        CommonPdfNames.GetAlternateLookup<ReadOnlySpan<char>>();

    private readonly byte[] _data;
    private int _pos;

    private static FrozenDictionary<string, PdfName> BuildCommonPdfNames()
    {
        string[] names =
        [
            "F1", "F2", "F3", "F4", "F5", "F6", "F7", "FC1", "FC2", "FC3", "FC4",
            "GS0", "GS1", "GS2", "GS3", "Type", "Page", "Pages", "Catalog", "Font",
            "Subtype", "Type0", "Type1", "TrueType", "CIDFontType0", "CIDFontType2",
            "BaseFont", "Encoding", "WinAnsiEncoding", "MacRomanEncoding", "PDFDocEncoding",
            "Identity-H", "Identity-V", "UniCNS-UTF16-H", "ToUnicode", "FontDescriptor",
            "DescendantFonts", "Widths", "FirstChar", "LastChar", "W", "DW", "Flags",
            "FontWeight", "ItalicAngle", "Resources", "Contents", "Parent", "Kids", "Count",
            "MediaBox", "CropBox", "Rotate", "XObject", "ExtGState", "Properties", "Shading",
            "Annots", "Filter", "FlateDecode", "DCTDecode", "DecodeParms", "Length", "Length1",
            "Width", "Height", "ColorSpace", "DeviceRGB", "DeviceGray", "DeviceCMYK", "ICCBased",
            "BitsPerComponent", "SMask", "Matrix", "BBox", "Form", "Image", "OC", "MCID",
            "MorionPatchCover", "StructParents", "Metadata", "Info", "Root", "Size", "ID",
            "Prev", "XRefStm", "N", "First", "ObjStm", "XRef", "Index", "Annot", "Link",
            "Widget", "Rect", "Border", "A", "S", "URI", "D", "GoTo", "AcroForm", "Fields",
            "FT", "T", "V", "DV", "Ff", "DA", "AP", "AS", "P", "MK", "ca", "CA"
        ];
        var dict = new Dictionary<string, PdfName>(names.Length, StringComparer.Ordinal);
        foreach (string n in names) dict[n] = new PdfName(n);
        return dict.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public PdfTokenizer(byte[] data, int startOffset = 0)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _pos = Math.Clamp(startOffset, 0, data.Length);
    }

    public int Position
    {
        get => _pos;
        set => _pos = Math.Clamp(value, 0, _data.Length);
    }

    public int Length => _data.Length;
    public bool IsAtEnd => _pos >= _data.Length;

    public static bool IsWhitespace(byte b) =>
        b is 0x00 or 0x09 or 0x0A or 0x0C or 0x0D or 0x20;

    public static bool IsDelimiter(byte b) =>
        b is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']'
            or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

    public void SkipWhitespaceAndComments()
    {
        while (_pos < _data.Length)
        {
            byte b = _data[_pos];
            if (IsWhitespace(b))
            {
                _pos++;
                continue;
            }

            if (b == (byte)'%')
            {
                _pos++;
                while (_pos < _data.Length && _data[_pos] != (byte)'\n' && _data[_pos] != (byte)'\r')
                    _pos++;
                continue;
            }

            break;
        }
    }

    public string? ReadKeyword()
    {
        if (!TryReadTokenBytes(out ReadOnlySpan<byte> span))
            return null;
        return TryGetInternedKeyword(span) ?? Encoding.Latin1.GetString(span);
    }

    private bool TryReadTokenBytes(out ReadOnlySpan<byte> span)
    {
        SkipWhitespaceAndComments();
        int len = _data.Length;
        if (_pos >= len)
        {
            span = default;
            return false;
        }

        int start = _pos;
        while (_pos < len && !IsWhitespace(_data[_pos]) && !IsDelimiter(_data[_pos]))
            _pos++;

        if (_pos <= start)
        {
            span = default;
            return false;
        }

        span = _data.AsSpan(start, _pos - start);
        return true;
    }

    private static string? TryGetInternedKeyword(ReadOnlySpan<byte> span)
    {
        switch (span.Length)
        {
            case 1:
                return (char)span[0] switch
                {
                    'q' => "q", 'Q' => "Q", 'f' => "f", 'F' => "F", 'S' => "S", 's' => "s",
                    'B' => "B", 'b' => "b", 'n' => "n", 'W' => "W", 'm' => "m", 'l' => "l",
                    'c' => "c", 'v' => "v", 'y' => "y", 'h' => "h", 'w' => "w", 'g' => "g",
                    'G' => "G", 'k' => "k", 'K' => "K", 'i' => "i", 'j' => "j", 'J' => "J",
                    'M' => "M", 'd' => "d", 'R' => "R", '\'' => "'", '"' => "\"",
                    _ => null
                };
            case 2:
                return ((span[0] << 8) | span[1]) switch
                {
                    ('B' << 8) | 'T' => "BT",
                    ('E' << 8) | 'T' => "ET",
                    ('T' << 8) | 'f' => "Tf",
                    ('T' << 8) | 'j' => "Tj",
                    ('T' << 8) | 'J' => "TJ",
                    ('T' << 8) | 'm' => "Tm",
                    ('T' << 8) | 'd' => "Td",
                    ('T' << 8) | 'D' => "TD",
                    ('T' << 8) | '*' => "T*",
                    ('T' << 8) | 'c' => "Tc",
                    ('T' << 8) | 'w' => "Tw",
                    ('T' << 8) | 'z' => "Tz",
                    ('T' << 8) | 'L' => "TL",
                    ('T' << 8) | 's' => "Ts",
                    ('T' << 8) | 'r' => "Tr",
                    ('r' << 8) | 'g' => "rg",
                    ('R' << 8) | 'G' => "RG",
                    ('r' << 8) | 'e' => "re",
                    ('c' << 8) | 'm' => "cm",
                    ('g' << 8) | 's' => "gs",
                    ('D' << 8) | 'o' => "Do",
                    ('B' << 8) | 'I' => "BI",
                    ('I' << 8) | 'D' => "ID",
                    ('E' << 8) | 'I' => "EI",
                    ('s' << 8) | 'c' => "sc",
                    ('S' << 8) | 'C' => "SC",
                    ('f' << 8) | '*' => "f*",
                    ('B' << 8) | '*' => "B*",
                    ('b' << 8) | '*' => "b*",
                    ('W' << 8) | '*' => "W*",
                    ('s' << 8) | 'h' => "sh",
                    ('r' << 8) | 'i' => "ri",
                    ('C' << 8) | 'S' => "CS",
                    ('c' << 8) | 's' => "cs",
                    ('M' << 8) | 'P' => "MP",
                    ('D' << 8) | 'P' => "DP",
                    ('B' << 8) | 'X' => "BX",
                    ('E' << 8) | 'X' => "EX",
                    _ => null
                };
            case 3:
                if (span.SequenceEqual("obj"u8)) return "obj";
                if (span.SequenceEqual("BDC"u8)) return "BDC";
                if (span.SequenceEqual("BMC"u8)) return "BMC";
                if (span.SequenceEqual("EMC"u8)) return "EMC";
                if (span.SequenceEqual("scn"u8)) return "scn";
                if (span.SequenceEqual("SCN"u8)) return "SCN";
                return null;
            case 4:
                if (span.SequenceEqual("true"u8)) return "true";
                if (span.SequenceEqual("null"u8)) return "null";
                if (span.SequenceEqual("xref"u8)) return "xref";
                return null;
            case 5:
                if (span.SequenceEqual("false"u8)) return "false";
                return null;
            case 6:
                if (span.SequenceEqual("endobj"u8)) return "endobj";
                if (span.SequenceEqual("stream"u8)) return "stream";
                return null;
            case 7:
                if (span.SequenceEqual("trailer"u8)) return "trailer";
                return null;
            case 9:
                if (span.SequenceEqual("endbfchar"u8)) return "endbfchar";
                return null;
            case 10:
                if (span.SequenceEqual("endbfrange"u8)) return "endbfrange";
                return null;
            case 11:
                if (span.SequenceEqual("beginbfchar"u8)) return "beginbfchar";
                return null;
            case 12:
                if (span.SequenceEqual("beginbfrange"u8)) return "beginbfrange";
                return null;
            case 17:
                if (span.SequenceEqual("endcodespacerange"u8)) return "endcodespacerange";
                return null;
            case 19:
                if (span.SequenceEqual("begincodespacerange"u8)) return "begincodespacerange";
                return null;
            default:
                return null;
        }
    }

    public PdfIndirectObject? ReadIndirectObject(
        Func<int, PdfObject?>? resolveRef = null,
        Func<byte[], int, int, byte[]>? stringDecryptor = null)
    {
        SkipWhitespaceAndComments();
        int saved = _pos;
        if (!TryReadInt(out int objNum) || !TryReadInt(out int genNum))
        {
            _pos = saved;
            return null;
        }

        string? kw = ReadKeyword();
        if (!string.Equals(kw, "obj", StringComparison.Ordinal))
        {
            _pos = saved;
            return null;
        }

        PdfObject value = ReadObject(resolveRef, objNum, genNum, stringDecryptor, 0) ?? PdfNull.Instance;
        return new PdfIndirectObject(objNum, genNum, value);
    }

    public PdfObject? ReadObject(
        Func<int, PdfObject?>? resolveRef = null,
        int objectNumber = 0,
        int generationNumber = 0,
        Func<byte[], int, int, byte[]>? stringDecryptor = null,
        int depth = 0)
    {
        if (depth > MaxNestingDepth) return PdfNull.Instance;
        SkipWhitespaceAndComments();
        if (_pos >= _data.Length) return null;

        byte b = _data[_pos];
        return b switch
        {
            (byte)'/' => ReadName(),
            (byte)'(' => ReadLiteralString(objectNumber, generationNumber, stringDecryptor),
            (byte)'<' when _pos + 1 < _data.Length && _data[_pos + 1] == (byte)'<' =>
                ReadDictOrStream(resolveRef, objectNumber, generationNumber, stringDecryptor, depth + 1),
            (byte)'<' => ReadHexString(objectNumber, generationNumber, stringDecryptor),
            (byte)'[' => ReadArray(resolveRef, objectNumber, generationNumber, stringDecryptor, depth + 1),
            _ => ReadPrimitiveOrRef()
        };
    }

    /// <summary>
    /// Reads the next token in a PDF page/form content stream (either an operand object or an operator keyword).
    /// Handles inline images (<c>BI ... ID ... EI</c>) gracefully by skipping them.
    /// </summary>
    public bool ReadNextContentToken(out PdfObject? operand, out string? op)
    {
        operand = null;
        op = null;

        while (true)
        {
            SkipWhitespaceAndComments();
            if (_pos >= _data.Length) return false;

            byte b = _data[_pos];
            if (b is (byte)'/' or (byte)'(' or (byte)'[' or (byte)'<')
            {
                operand = ReadObject(null, 0, 0, null, 0);
                return operand is not null;
            }

            if (b is (byte)'+' or (byte)'-' or (byte)'.' or (>= (byte)'0' and <= (byte)'9'))
            {
                int saved = _pos;
                PdfObject? num = ReadNumberOnly();
                if (num is not null)
                {
                    operand = num;
                    return true;
                }
                _pos = saved;
            }

            string? token = ReadKeyword();
            if (token is null)
            {
                _pos++; // Skip stray delimiter such as unmatched ')' or '>'
                continue;
            }

            if (token is "true" or "false" or "null")
            {
                operand = token switch
                {
                    "true" => PdfBool.True,
                    "false" => PdfBool.False,
                    _ => PdfNull.Instance
                };
                return true;
            }

            if (string.Equals(token, "BI", StringComparison.Ordinal))
            {
                SkipInlineImage();
                continue;
            }

            op = token;
            return true;
        }
    }

    /// <summary>
    /// Reads the next token in a PDF page/form content stream along with its exact start and end byte offsets.
    /// Inline images (<c>BI ... ID ... EI</c>) are skipped without attributing their byte span to the following token.
    /// </summary>
    public bool ReadNextContentTokenWithSpan(out PdfObject? operand, out string? op, out int tokenStart, out int tokenEnd)
    {
        operand = null;
        op = null;
        tokenStart = _pos;
        tokenEnd = _pos;

        while (true)
        {
            SkipWhitespaceAndComments();
            if (_pos >= _data.Length)
            {
                tokenStart = _pos;
                tokenEnd = _pos;
                return false;
            }

            tokenStart = _pos;
            byte b = _data[_pos];
            if (b is (byte)'/' or (byte)'(' or (byte)'[' or (byte)'<')
            {
                operand = ReadObject(null, 0, 0, null, 0);
                tokenEnd = _pos;
                return operand is not null;
            }

            if (b is (byte)'+' or (byte)'-' or (byte)'.' or (>= (byte)'0' and <= (byte)'9'))
            {
                int saved = _pos;
                PdfObject? num = ReadNumberOnly();
                if (num is not null)
                {
                    operand = num;
                    tokenEnd = _pos;
                    return true;
                }
                _pos = saved;
            }

            string? token = ReadKeyword();
            if (token is null)
            {
                _pos++; // Skip stray delimiter such as unmatched ')' or '>'
                continue;
            }

            if (token is "true" or "false" or "null")
            {
                operand = token switch
                {
                    "true" => PdfBool.True,
                    "false" => PdfBool.False,
                    _ => PdfNull.Instance
                };
                tokenEnd = _pos;
                return true;
            }

            if (string.Equals(token, "BI", StringComparison.Ordinal))
            {
                SkipInlineImage();
                continue;
            }

            op = token;
            tokenEnd = _pos;
            return true;
        }
    }

    private PdfName ReadName()
    {
        _pos++; // skip '/'
        int start = _pos;
        int dataLen = _data.Length;
        bool hasHash = false;
        bool hasNonAscii = false;

        while (_pos < dataLen)
        {
            byte b = _data[_pos];
            if (IsWhitespace(b) || IsDelimiter(b)) break;
            if (b == (byte)'#') hasHash = true;
            else if (b >= 0x80) hasNonAscii = true;
            _pos++;
        }

        int len = _pos - start;
        if (len == 0) return new PdfName(string.Empty);

        if (!hasHash)
        {
            ReadOnlySpan<byte> rawSpan = _data.AsSpan(start, len);
            if (!hasNonAscii && len <= 24)
            {
                Span<char> asciiChars = stackalloc char[24];
                for (int i = 0; i < len; i++) asciiChars[i] = (char)rawSpan[i];
                ReadOnlySpan<char> keySpan = asciiChars[..len];
                if (CommonPdfNamesSpanLookup.TryGetValue(keySpan, out PdfName? cached))
                    return cached;
                return new PdfName(new string(keySpan));
            }

            return new PdfName(Encoding.UTF8.GetString(rawSpan));
        }

        byte[]? rented = null;
        Span<byte> decoded = len <= 128 ? stackalloc byte[128] : (rented = ArrayPool<byte>.Shared.Rent(len));
        try
        {
            int written = 0;
            int p = start;
            while (p < _pos)
            {
                byte b = _data[p];
                if (b == (byte)'#' && p + 2 < _pos &&
                    TryHexNibble(_data[p + 1], out int hi) &&
                    TryHexNibble(_data[p + 2], out int lo))
                {
                    decoded[written++] = (byte)((hi << 4) | lo);
                    p += 3;
                }
                else
                {
                    decoded[written++] = b;
                    p++;
                }
            }
            return new PdfName(Encoding.UTF8.GetString(decoded[..written]));
        }
        finally
        {
            if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private PdfString ReadLiteralString(
        int objectNumber,
        int generationNumber,
        Func<byte[], int, int, byte[]>? stringDecryptor)
    {
        _pos++; // skip '('
        int start = _pos;
        int dataLen = _data.Length;

        // Fast scan for simple unescaped literal strings without CR normalization
        int probe = start;
        int fastDepth = 1;
        bool needsSlowDecode = false;
        while (probe < dataLen && fastDepth > 0)
        {
            byte b = _data[probe++];
            if (b is (byte)'\\' or (byte)'\r')
            {
                needsSlowDecode = true;
                break;
            }
            if (b == (byte)'(') fastDepth++;
            else if (b == (byte)')') fastDepth--;
        }

        if (!needsSlowDecode)
        {
            int contentEnd = fastDepth == 0 ? probe - 1 : probe;
            _pos = probe;
            int fastLen = contentEnd - start;
            byte[] fastRaw = fastLen > 0 ? _data.AsSpan(start, fastLen).ToArray() : [];
            if (stringDecryptor is not null && objectNumber > 0)
                fastRaw = stringDecryptor(fastRaw, objectNumber, generationNumber);
            return new PdfString(fastRaw, IsHex: false);
        }

        byte[]? rented = null;
        Span<byte> scratch = stackalloc byte[256];
        int written = 0;
        int parenDepth = 1;
        byte[] raw;

        try
        {
            while (_pos < dataLen && parenDepth > 0)
            {
                if (written >= scratch.Length)
                {
                    byte[] next = ArrayPool<byte>.Shared.Rent(scratch.Length * 2);
                    scratch[..written].CopyTo(next);
                    if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
                    rented = next;
                    scratch = rented;
                }

                byte b = _data[_pos++];
                if (b == (byte)'\\')
                {
                    if (_pos >= dataLen) break;
                    byte esc = _data[_pos++];
                    switch (esc)
                    {
                        case (byte)'n': scratch[written++] = (byte)'\n'; break;
                        case (byte)'r': scratch[written++] = (byte)'\r'; break;
                        case (byte)'t': scratch[written++] = (byte)'\t'; break;
                        case (byte)'b': scratch[written++] = (byte)'\b'; break;
                        case (byte)'f': scratch[written++] = (byte)'\f'; break;
                        case (byte)'(': scratch[written++] = (byte)'('; break;
                        case (byte)')': scratch[written++] = (byte)')'; break;
                        case (byte)'\\': scratch[written++] = (byte)'\\'; break;
                        case (byte)'\r':
                            if (_pos < dataLen && _data[_pos] == (byte)'\n') _pos++;
                            break;
                        case (byte)'\n':
                            break;
                        case >= (byte)'0' and <= (byte)'7':
                            int oct = esc - (byte)'0';
                            for (int k = 0; k < 2 && _pos < dataLen && _data[_pos] is >= (byte)'0' and <= (byte)'7'; k++)
                                oct = (oct << 3) | (_data[_pos++] - (byte)'0');
                            scratch[written++] = (byte)(oct & 0xFF);
                            break;
                        default:
                            scratch[written++] = esc;
                            break;
                    }
                    continue;
                }

                if (b == (byte)'(')
                {
                    parenDepth++;
                    scratch[written++] = b;
                }
                else if (b == (byte)')')
                {
                    parenDepth--;
                    if (parenDepth > 0) scratch[written++] = b;
                }
                else if (b == (byte)'\r')
                {
                    if (_pos < dataLen && _data[_pos] == (byte)'\n') _pos++;
                    scratch[written++] = (byte)'\n';
                }
                else
                {
                    scratch[written++] = b;
                }
            }

            raw = written > 0 ? scratch[..written].ToArray() : [];
        }
        finally
        {
            if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
        }

        if (stringDecryptor is not null && objectNumber > 0)
            raw = stringDecryptor(raw, objectNumber, generationNumber);
        return new PdfString(raw, IsHex: false);
    }

    private PdfString ReadHexString(
        int objectNumber,
        int generationNumber,
        Func<byte[], int, int, byte[]>? stringDecryptor)
    {
        _pos++; // skip '<'
        byte[]? rented = null;
        Span<byte> scratch = stackalloc byte[256];
        int written = 0;
        int high = -1;
        int dataLen = _data.Length;

        while (_pos < dataLen)
        {
            byte b = _data[_pos++];
            if (b == (byte)'>') break;
            if (IsWhitespace(b)) continue;
            if (!TryHexNibble(b, out int nibble)) continue;
            if (high < 0)
            {
                high = nibble;
            }
            else
            {
                if (written >= scratch.Length)
                {
                    byte[] next = ArrayPool<byte>.Shared.Rent(scratch.Length * 2);
                    scratch[..written].CopyTo(next);
                    if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
                    rented = next;
                    scratch = rented;
                }
                scratch[written++] = (byte)((high << 4) | nibble);
                high = -1;
            }
        }

        if (high >= 0)
        {
            if (written >= scratch.Length)
            {
                byte[] next = ArrayPool<byte>.Shared.Rent(scratch.Length * 2);
                scratch[..written].CopyTo(next);
                if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
                rented = next;
                scratch = rented;
            }
            scratch[written++] = (byte)(high << 4);
        }

        byte[] raw;
        try
        {
            raw = written > 0 ? scratch[..written].ToArray() : [];
        }
        finally
        {
            if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
        }

        if (stringDecryptor is not null && objectNumber > 0)
            raw = stringDecryptor(raw, objectNumber, generationNumber);
        return new PdfString(raw, IsHex: true);
    }

    private PdfArray ReadArray(
        Func<int, PdfObject?>? resolveRef,
        int objectNumber,
        int generationNumber,
        Func<byte[], int, int, byte[]>? stringDecryptor,
        int depth)
    {
        _pos++; // skip '['
        var items = new List<PdfObject>();
        while (true)
        {
            SkipWhitespaceAndComments();
            if (_pos >= _data.Length) break;
            if (_data[_pos] == (byte)']')
            {
                _pos++;
                break;
            }

            int before = _pos;
            PdfObject? item = ReadObject(resolveRef, objectNumber, generationNumber, stringDecryptor, depth);
            if (item is not null) items.Add(item);
            else if (_pos == before) _pos++;
        }
        return new PdfArray(items);
    }

    private PdfObject ReadDictOrStream(
        Func<int, PdfObject?>? resolveRef,
        int objectNumber,
        int generationNumber,
        Func<byte[], int, int, byte[]>? stringDecryptor,
        int depth)
    {
        _pos += 2; // skip '<<'
        var entries = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
        List<(string Key, int ValueOffset)>? sensitivePositions = null;

        while (true)
        {
            SkipWhitespaceAndComments();
            if (_pos >= _data.Length) break;
            if (_pos + 1 < _data.Length && _data[_pos] == (byte)'>' && _data[_pos + 1] == (byte)'>')
            {
                _pos += 2;
                break;
            }

            if (_data[_pos] != (byte)'/')
            {
                _pos++;
                continue;
            }

            PdfName key = ReadName();
            SkipWhitespaceAndComments();
            if (_pos + 1 < _data.Length && _data[_pos] == (byte)'>' && _data[_pos + 1] == (byte)'>')
                break;

            int valOffset = _pos;
            bool isDeferredSensitiveKey =
                stringDecryptor is not null &&
                key.Name is "U" or "O" or "UE" or "OE" or "Perms" or "Contents";
            // ISO 32000-1 §7.6.1: Never decrypt trailer/xref /ID or inline /Encrypt subtrees, and defer
            // potentially unencrypted /Encrypt or /Sig (/Contents) entries until after the dict closes.
            Func<byte[], int, int, byte[]>? valDecryptor =
                key.Name is "Encrypt" or "ID" || isDeferredSensitiveKey ? null : stringDecryptor;
            if (isDeferredSensitiveKey)
            {
                (sensitivePositions ??= []).Add((key.Name, valOffset));
            }

            PdfObject? val = ReadObject(resolveRef, objectNumber, generationNumber, valDecryptor, depth);
            if (val is not null && val is not PdfNull)
                entries[key.Name] = val;
        }

        if (sensitivePositions is not null && stringDecryptor is not null)
        {
            int savedAfterClose = _pos;
            bool isEncryptDict =
                entries.TryGetValue("Filter", out PdfObject? filterObj) &&
                filterObj is PdfName &&
                (entries.ContainsKey("U") || entries.ContainsKey("O"));
            bool isSigDict =
                (entries.TryGetValue("Type", out PdfObject? typeObj) &&
                 typeObj is PdfName tn &&
                 tn.Name is "Sig" or "DocTimeStamp") ||
                (entries.ContainsKey("ByteRange") && entries.ContainsKey("Contents"));

            foreach ((string sKey, int vOff) in sensitivePositions)
            {
                bool keepRaw = (isEncryptDict && sKey is "U" or "O" or "UE" or "OE" or "Perms") ||
                               (isSigDict && sKey == "Contents");
                if (keepRaw) continue;
                _pos = vOff;
                PdfObject? decryptedVal = ReadObject(resolveRef, objectNumber, generationNumber, stringDecryptor, depth);
                if (decryptedVal is not null && decryptedVal is not PdfNull)
                    entries[sKey] = decryptedVal;
            }
            _pos = savedAfterClose;
        }

        var dict = new PdfDict(entries);

        int afterDict = _pos;
        SkipWhitespaceAndComments();
        if (MatchKeyword("stream"))
        {
            // ISO 32000-1 7.3.8.1: stream keyword followed by CRLF or LF (not CR alone)
            if (_pos < _data.Length && _data[_pos] == (byte)'\r') _pos++;
            if (_pos < _data.Length && _data[_pos] == (byte)'\n') _pos++;

            int streamStart = _pos;
            int? declaredLen = ResolveStreamLength(dict, resolveRef);
            int streamEnd = FindStreamEnd(streamStart, declaredLen);
            byte[] rawData = streamEnd > streamStart
                ? _data.AsSpan(streamStart, streamEnd - streamStart).ToArray()
                : [];

            // Advance past endstream
            int esIdx = IndexOfBytes(_data, "endstream"u8, Math.Max(streamStart, streamEnd));
            _pos = esIdx >= 0 ? esIdx + 9 : streamEnd;
            return new PdfStream(dict, rawData, objectNumber, generationNumber);
        }

        _pos = afterDict;
        return dict;
    }

    private int? ResolveStreamLength(PdfDict dict, Func<int, PdfObject?>? resolveRef)
    {
        if (!dict.TryGet("Length", out PdfObject? lenObj)) return null;
        if (lenObj is PdfNumber num) return num.AsInt;
        if (lenObj is PdfIndirectRef iref && resolveRef is not null)
        {
            if (resolveRef(iref.ObjectNumber) is PdfNumber resolvedNum)
                return resolvedNum.AsInt;
        }
        return null;
    }

    private int FindStreamEnd(int streamStart, int? declaredLen)
    {
        if (declaredLen is >= 0 && streamStart + declaredLen.Value <= _data.Length)
        {
            int candidateEnd = streamStart + declaredLen.Value;
            int probe = candidateEnd;
            while (probe < _data.Length && _data[probe] is (byte)'\r' or (byte)'\n' or (byte)' ') probe++;
            if (probe + 9 <= _data.Length && _data.AsSpan(probe, 9).SequenceEqual("endstream"u8))
                return candidateEnd;
        }

        int endIdx = IndexOfBytes(_data, "endstream"u8, streamStart);
        if (endIdx < 0) return _data.Length;
        int trimmed = endIdx;
        if (trimmed > streamStart && _data[trimmed - 1] == (byte)'\n') trimmed--;
        if (trimmed > streamStart && _data[trimmed - 1] == (byte)'\r') trimmed--;
        return trimmed;
    }
}
