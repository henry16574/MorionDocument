using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace Morion.Document.Pdf;

/// <summary>
/// Decodes PDF font character codes into Unicode text and computes glyph advance widths (in 1/1000 em units).
/// Supports /ToUnicode CMap (bfchar, bfrange, codespacerange), CJK UTF-16BE / Identity-H CMaps,
/// WinAnsiEncoding / MacRomanEncoding / PDFDocEncoding / StandardEncoding, and /Differences arrays.
/// </summary>
internal sealed class PdfFontDecoder
{
    private static readonly char[] WinAnsiExtra =
    [
        '\u20AC', '\u0081', '\u201A', '\u0192', '\u201E', '\u2026', '\u2020', '\u2021',
        '\u02C6', '\u2030', '\u0160', '\u2039', '\u0152', '\u008D', '\u017D', '\u008F',
        '\u0090', '\u2018', '\u2019', '\u201C', '\u201D', '\u2022', '\u2013', '\u2014',
        '\u02DC', '\u2122', '\u0161', '\u203A', '\u0153', '\u009D', '\u017E', '\u0178'
    ];

    private static readonly char[] MacRomanHigh =
    [
        '\u00C4','\u00C5','\u00C7','\u00C9','\u00D1','\u00D6','\u00DC','\u00E1','\u00E0','\u00E2','\u00E4','\u00E3','\u00E5','\u00E7','\u00E9','\u00E8',
        '\u00EA','\u00EB','\u00ED','\u00EC','\u00EE','\u00EF','\u00F1','\u00F3','\u00F2','\u00F4','\u00F6','\u00F5','\u00FA','\u00F9','\u00FB','\u00FC',
        '\u2020','\u00B0','\u00A2','\u00A3','\u00A7','\u2022','\u00B6','\u00DF','\u00AE','\u00A9','\u2122','\u00B4','\u00A8','\u2260','\u00C6','\u00D8',
        '\u221E','\u00B1','\u2264','\u2265','\u00A5','\u00B5','\u2202','\u2211','\u220F','\u03C0','\u222B','\u00AA','\u00BA','\u03A9','\u00E6','\u00F8',
        '\u00BF','\u00A1','\u00AC','\u221A','\u0192','\u2248','\u2206','\u00AB','\u00BB','\u2026','\u00A0','\u00C0','\u00C3','\u00D5','\u0152','\u0153',
        '\u2013','\u2014','\u201C','\u201D','\u2018','\u2019','\u00F7','\u25CA','\u00FF','\u0178','\u2044','\u20AC','\u2039','\u203A','\uFB01','\uFB02',
        '\u2021','\u00B7','\u201A','\u201E','\u2030','\u00C2','\u00CA','\u00C1','\u00CB','\u00C8','\u00CD','\u00CE','\u00CF','\u00CC','\u00D3','\u00D4',
        '\uF8FF','\u00D2','\u00DA','\u00DB','\u00D9','\u0131','\u02C6','\u02DC','\u00AF','\u02D8','\u02D9','\u02DA','\u00B8','\u02DD','\u02DB','\u02C7'
    ];

    private static readonly FrozenDictionary<string, string> StandardGlyphNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["space"] = " ", ["nbspace"] = "\u00A0", ["nonmarkingreturn"] = " ", ["exclam"] = "!", ["quotedbl"] = "\"",
        ["numbersign"] = "#", ["dollar"] = "$", ["percent"] = "%", ["ampersand"] = "&", ["quotesingle"] = "'",
        ["parenleft"] = "(", ["parenright"] = ")", ["asterisk"] = "*", ["plus"] = "+", ["comma"] = ",",
        ["hyphen"] = "-", ["softhyphen"] = "\u00AD", ["minus"] = "\u2212", ["period"] = ".", ["slash"] = "/",
        ["colon"] = ":", ["semicolon"] = ";", ["less"] = "<", ["equal"] = "=", ["greater"] = ">",
        ["question"] = "?", ["at"] = "@", ["bracketleft"] = "[", ["backslash"] = "\\", ["bracketright"] = "]",
        ["asciicircum"] = "^", ["underscore"] = "_", ["grave"] = "`", ["braceleft"] = "{", ["bar"] = "|",
        ["brokenbar"] = "\u00A6", ["braceright"] = "}", ["asciitilde"] = "~", ["exclamdown"] = "\u00A1",
        ["cent"] = "\u00A2", ["sterling"] = "\u00A3", ["currency"] = "\u00A4", ["yen"] = "\u00A5",
        ["section"] = "\u00A7", ["dieresis"] = "\u00A8", ["copyright"] = "\u00A9", ["ordfeminine"] = "\u00AA",
        ["guillemotleft"] = "\u00AB", ["logicalnot"] = "\u00AC", ["registered"] = "\u00AE", ["macron"] = "\u00AF",
        ["degree"] = "\u00B0", ["plusminus"] = "\u00B1", ["twosuperior"] = "\u00B2", ["threesuperior"] = "\u00B3",
        ["acute"] = "\u00B4", ["mu"] = "\u00B5", ["micro"] = "\u00B5", ["paragraph"] = "\u00B6",
        ["periodcentered"] = "\u00B7", ["cedilla"] = "\u00B8", ["onesuperior"] = "\u00B9", ["ordmasculine"] = "\u00BA",
        ["guillemotright"] = "\u00BB", ["onequarter"] = "\u00BC", ["onehalf"] = "\u00BD", ["threequarters"] = "\u00BE",
        ["questiondown"] = "\u00BF", ["multiply"] = "\u00D7", ["divide"] = "\u00F7",
        ["Agrave"] = "\u00C0", ["Aacute"] = "\u00C1", ["Acircumflex"] = "\u00C2", ["Atilde"] = "\u00C3",
        ["Adieresis"] = "\u00C4", ["Aring"] = "\u00C5", ["AE"] = "\u00C6", ["Ccedilla"] = "\u00C7",
        ["Egrave"] = "\u00C8", ["Eacute"] = "\u00C9", ["Ecircumflex"] = "\u00CA", ["Edieresis"] = "\u00CB",
        ["Igrave"] = "\u00CC", ["Iacute"] = "\u00CD", ["Icircumflex"] = "\u00CE", ["Idieresis"] = "\u00CF",
        ["Eth"] = "\u00D0", ["Ntilde"] = "\u00D1", ["Ograve"] = "\u00D2", ["Oacute"] = "\u00D3",
        ["Ocircumflex"] = "\u00D4", ["Otilde"] = "\u00D5", ["Odieresis"] = "\u00D6", ["Oslash"] = "\u00D8",
        ["Ugrave"] = "\u00D9", ["Uacute"] = "\u00DA", ["Ucircumflex"] = "\u00DB", ["Udieresis"] = "\u00DC",
        ["Yacute"] = "\u00DD", ["Thorn"] = "\u00DE", ["germandbls"] = "\u00DF",
        ["agrave"] = "\u00E0", ["aacute"] = "\u00E1", ["acircumflex"] = "\u00E2", ["atilde"] = "\u00E3",
        ["adieresis"] = "\u00E4", ["aring"] = "\u00E5", ["ae"] = "\u00E6", ["ccedil"] = "\u00E7", ["ccedilla"] = "\u00E7",
        ["egrave"] = "\u00E8", ["eacute"] = "\u00E9", ["ecircumflex"] = "\u00EA", ["edieresis"] = "\u00EB",
        ["igrave"] = "\u00EC", ["iacute"] = "\u00ED", ["icircumflex"] = "\u00EE", ["idieresis"] = "\u00EF",
        ["eth"] = "\u00F0", ["ntilde"] = "\u00F1", ["ograve"] = "\u00F2", ["oacute"] = "\u00F3",
        ["ocircumflex"] = "\u00F4", ["otilde"] = "\u00F5", ["odieresis"] = "\u00F6", ["oslash"] = "\u00F8",
        ["ugrave"] = "\u00F9", ["uacute"] = "\u00FA", ["ucircumflex"] = "\u00FB", ["udieresis"] = "\u00FC",
        ["yacute"] = "\u00FD", ["thorn"] = "\u00FE", ["ydieresis"] = "\u00FF",
        ["OE"] = "\u0152", ["oe"] = "\u0153", ["Scaron"] = "\u0160", ["scaron"] = "\u0161",
        ["Ydieresis"] = "\u0178", ["Zcaron"] = "\u017D", ["zcaron"] = "\u017E", ["florin"] = "\u0192",
        ["dotlessi"] = "\u0131", ["Lslash"] = "\u0141", ["lslash"] = "\u0142", ["circumflex"] = "\u02C6",
        ["caron"] = "\u02C7", ["breve"] = "\u02D8", ["dotaccent"] = "\u02D9", ["ring"] = "\u02DA",
        ["ogonek"] = "\u02DB", ["tilde"] = "\u02DC", ["hungarumlaut"] = "\u02DD",
        ["Alpha"] = "\u0391", ["Beta"] = "\u0392", ["Gamma"] = "\u0393", ["Delta"] = "\u0394", ["Omega"] = "\u03A9",
        ["alpha"] = "\u03B1", ["beta"] = "\u03B2", ["gamma"] = "\u03B3", ["delta"] = "\u03B4", ["pi"] = "\u03C0",
        ["sigma"] = "\u03C3", ["omega"] = "\u03C9",
        ["endash"] = "\u2013", ["emdash"] = "\u2014", ["quoteleft"] = "\u2018", ["quoteright"] = "\u2019",
        ["quotesinglbase"] = "\u201A", ["quotedblleft"] = "\u201C", ["quotedblright"] = "\u201D",
        ["quotedblbase"] = "\u201E", ["dagger"] = "\u2020", ["daggerdbl"] = "\u2021", ["bullet"] = "\u2022",
        ["ellipsis"] = "\u2026", ["perthousand"] = "\u2030", ["guilsinglleft"] = "\u2039", ["guilsinglright"] = "\u203A",
        ["fraction"] = "\u2044", ["Euro"] = "\u20AC", ["euro"] = "\u20AC", ["trademark"] = "\u2122",
        ["partialdiff"] = "\u2202", ["increment"] = "\u2206", ["product"] = "\u220F", ["summation"] = "\u2211",
        ["radical"] = "\u221A", ["infinity"] = "\u221E", ["integral"] = "\u222B", ["approxequal"] = "\u2248",
        ["notequal"] = "\u2260", ["lessequal"] = "\u2264", ["greaterequal"] = "\u2265", ["lozenge"] = "\u25CA",
        ["fi"] = "fi", ["fl"] = "fl", ["ff"] = "ff", ["ffi"] = "ffi", ["ffl"] = "ffl",
        ["zero"] = "0", ["one"] = "1", ["two"] = "2", ["three"] = "3", ["four"] = "4",
        ["five"] = "5", ["six"] = "6", ["seven"] = "7", ["eight"] = "8", ["nine"] = "9"
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private const char FastCharFallbackSentinel = '\uFFFF';

    private static readonly string[] AsciiCharStrings = CreateAsciiCharStrings();

    private static string[] CreateAsciiCharStrings()
    {
        var arr = new string[128];
        for (int i = 0; i < 128; i++) arr[i] = ((char)i).ToString();
        return arr;
    }

    private readonly record struct CodespaceRange(int ByteLength, byte[] Low, byte[] High)
    {
        public bool Matches(byte[] data, int offset)
        {
            if (offset + ByteLength > data.Length) return false;
            for (int i = 0; i < ByteLength; i++)
            {
                byte b = data[offset + i];
                if (b < Low[i] || b > High[i]) return false;
            }
            return true;
        }
    }

    private readonly record struct Bfrange2Mapping(int StartCode, int EndCode, int DstUtf16Start);

    private readonly Lock _initLock = new();
    private PdfStream? _pendingToUnicodeStream;
    private Func<PdfStream, byte[]>? _streamLoader;
    private bool _toUnicodeLoaded = true;
    private char[]? _fastSingleByteChars;
    private double[]? _fastSingleByteWidths;

    private readonly Dictionary<int, string> _toUnicode1 = [];
    private readonly Dictionary<int, string> _toUnicode2 = [];
    private readonly List<Bfrange2Mapping> _bfranges2 = [];
    private readonly Dictionary<long, string> _toUnicodeVar = [];
    private readonly List<CodespaceRange> _codespaceRanges = [];
    private bool _hasVariableCodespace;
    private readonly Dictionary<int, string> _differences = [];
    private readonly Dictionary<int, double> _widths = [];
    private readonly bool _isType0;
    private readonly bool _isUtf16BeEncoding;
    private readonly string _baseEncoding;
    private readonly double _defaultWidth;
    private readonly bool _isMonospace;

    private PdfFontDecoder(
        bool isType0,
        bool isUtf16BeEncoding,
        string baseEncoding,
        double defaultWidth,
        bool isMonospace)
    {
        _isType0 = isType0;
        _isUtf16BeEncoding = isUtf16BeEncoding;
        _baseEncoding = baseEncoding;
        _defaultWidth = defaultWidth;
        _isMonospace = isMonospace;
    }

    public static PdfFontDecoder Default { get; } = new(false, false, "WinAnsiEncoding", 520.0, false);

    public bool IsTwoByte
    {
        get
        {
            if (_isType0 || _isUtf16BeEncoding) return true;
            EnsureToUnicodeLoaded();
            return _toUnicode2.Count > 0 || _bfranges2.Count > 0;
        }
    }

    internal bool UsesTwoByteCodes
    {
        get
        {
            if (_isType0 || _isUtf16BeEncoding) return true;
            EnsureToUnicodeLoaded();
            return (_toUnicode2.Count > 0 || _bfranges2.Count > 0) && _toUnicode1.Count == 0;
        }
    }

    internal int MatchCodeLength(byte[] rawBytes, int offset)
    {
        if (offset >= rawBytes.Length) return 0;
        EnsureToUnicodeLoaded();
        if (_hasVariableCodespace && _codespaceRanges.Count > 0)
        {
            for (int r = 0; r < _codespaceRanges.Count; r++)
            {
                if (_codespaceRanges[r].Matches(rawBytes, offset))
                    return _codespaceRanges[r].ByteLength;
            }
            return 1;
        }

        if (UsesTwoByteCodes)
            return offset + 1 < rawBytes.Length ? 2 : 1;

        return 1;
    }

    internal (string Text, double WidthEm) DecodeSingleCode(int code, int byteLen)
    {
        EnsureToUnicodeLoaded();
        if (byteLen > 2)
        {
            long varKey = ((long)byteLen << 32) | (uint)code;
            string varDecoded = _toUnicodeVar.TryGetValue(varKey, out string? mappedVar) ? mappedVar : string.Empty;
            char sampleVar = varDecoded.Length > 0 ? varDecoded[^1] : '\0';
            return (varDecoded, GetWidthEm(code, sampleVar));
        }

        if (byteLen == 2)
        {
            string decoded;
            if (_toUnicode2.TryGetValue(code, out string? mapped))
            {
                decoded = mapped;
            }
            else if (TryLookupBfrange2(code, out char bfChar))
            {
                decoded = bfChar < 128 ? AsciiCharStrings[bfChar] : bfChar.ToString();
            }
            else if (_isUtf16BeEncoding || _isType0)
            {
                char ch = (char)code;
                decoded = ch < 128 ? AsciiCharStrings[ch] : ch.ToString();
            }
            else
            {
                decoded = string.Empty;
            }

            char sample = decoded.Length > 0 ? decoded[^1] : '\0';
            return (decoded, GetWidthEm(code, sample));
        }

        string singleDecoded;
        if (_toUnicode1.TryGetValue(code, out string? mapped1))
            singleDecoded = mapped1;
        else if (_differences.TryGetValue(code, out string? diff))
            singleDecoded = diff;
        else
            singleDecoded = DecodeSingleByte(code);

        char sample1 = singleDecoded.Length > 0 ? singleDecoded[0] : (char)code;
        return (singleDecoded, GetWidthEm(code, sample1));
    }

    private void EnsureToUnicodeLoaded()
    {
        if (Volatile.Read(ref _toUnicodeLoaded)) return;
        lock (_initLock)
        {
            if (_toUnicodeLoaded) return;
            PdfStream? stm = _pendingToUnicodeStream;
            Func<PdfStream, byte[]>? loader = _streamLoader;
            _pendingToUnicodeStream = null;
            _streamLoader = null;
            if (stm is not null && loader is not null)
            {
                byte[] cmapBytes = loader(stm);
                ParseToUnicodeCMap(cmapBytes);
            }
            if (!_isType0 && !_isUtf16BeEncoding && !_hasVariableCodespace && _toUnicode2.Count == 0 && _bfranges2.Count == 0)
            {
                BuildFastSingleByteTables();
            }
            Volatile.Write(ref _toUnicodeLoaded, true);
        }
    }

    private void BuildFastSingleByteTables()
    {
        var chars = new char[256];
        var widths = new double[256];
        for (int code = 0; code < 256; code++)
        {
            string decoded;
            if (_toUnicode1.TryGetValue(code, out string? mapped))
                decoded = mapped;
            else if (_differences.TryGetValue(code, out string? diff))
                decoded = diff;
            else
                decoded = DecodeSingleByte(code);

            char sampleChar = decoded.Length > 0 ? decoded[0] : (char)code;
            widths[code] = GetWidthEm(code, sampleChar);
            chars[code] = decoded.Length == 1 && decoded[0] != FastCharFallbackSentinel
                ? decoded[0]
                : FastCharFallbackSentinel;
        }
        _fastSingleByteWidths = widths;
        _fastSingleByteChars = chars;
    }

    private bool TryLookupBfrange2(int code, out char mappedChar, bool preserveSurrogates = false)
    {
        for (int i = _bfranges2.Count - 1; i >= 0; i--)
        {
            Bfrange2Mapping r = _bfranges2[i];
            if (code >= r.StartCode && code <= r.EndCode)
            {
                int utf16 = r.DstUtf16Start + (code - r.StartCode);
                char ch = (char)utf16;
                mappedChar = (!preserveSurrogates && char.IsSurrogate(ch)) ? '\uFFFD' : ch;
                return true;
            }
        }
        mappedChar = '\0';
        return false;
    }

    private static void SanitizeUnpairedSurrogates(StringBuilder sb)
    {
        for (int i = 0; i < sb.Length; i++)
        {
            char c = sb[i];
            if (!char.IsSurrogate(c)) continue;
            if (char.IsHighSurrogate(c) && i + 1 < sb.Length && char.IsLowSurrogate(sb[i + 1]))
            {
                i++;
                continue;
            }
            sb[i] = '\uFFFD';
        }
    }

    public static PdfFontDecoder FromFontDict(
        PdfDict fontDict,
        Func<PdfObject?, PdfObject?> resolve,
        Func<PdfStream, byte[]> getStreamBytes)
    {
        string subtype = fontDict.GetName("Subtype") ?? "Type1";
        string baseFont = fontDict.GetName("BaseFont") ?? "Helvetica";
        bool isType0 = string.Equals(subtype, "Type0", StringComparison.Ordinal);
        bool isMono = baseFont.Contains("Courier", StringComparison.OrdinalIgnoreCase) ||
                      baseFont.Contains("Mono", StringComparison.OrdinalIgnoreCase);

        string baseEncoding = "WinAnsiEncoding";
        bool isUtf16Be = false;
        PdfArray? differencesArr = null;

        if (fontDict.TryGet("Encoding", out PdfObject? rawEnc))
        {
            PdfObject? encObj = resolve(rawEnc);
            if (encObj is PdfName encName)
            {
                baseEncoding = encName.Name;
                isUtf16Be = IsUtf16BeCMapName(encName.Name);
            }
            else if (encObj is PdfDict encDict)
            {
                baseEncoding = encDict.GetName("BaseEncoding") ?? "WinAnsiEncoding";
                differencesArr = resolve(encDict.TryGet("Differences", out PdfObject? d) ? d : null) as PdfArray;
            }
        }

        double defaultWidth = isType0 ? 1000.0 : (isMono ? 600.0 : 520.0);
        var decoder = new PdfFontDecoder(isType0, isUtf16Be, baseEncoding, defaultWidth, isMono);

        if (differencesArr is not null)
            decoder.ParseDifferences(differencesArr);

        decoder.LoadWidths(fontDict, resolve, isType0);

        if (fontDict.TryGet("ToUnicode", out PdfObject? rawTu) && resolve(rawTu) is PdfStream tuStream)
        {
            decoder._pendingToUnicodeStream = tuStream;
            decoder._streamLoader = getStreamBytes;
            decoder._toUnicodeLoaded = false;
        }
        else if (!isType0 && !isUtf16Be)
        {
            decoder.BuildFastSingleByteTables();
        }

        return decoder;
    }

    public (string Text, double WidthEm) DecodeString(byte[] rawBytes)
    {
        if (rawBytes.Length == 0) return (string.Empty, 0.0);
        EnsureToUnicodeLoaded();

        // Ultra-fast zero-StringBuilder single-byte lookup path (covers Type1 / TrueType WinAnsi / MacRoman / PDFDoc)
        char[]? fastChars = _fastSingleByteChars;
        double[]? fastWidths = _fastSingleByteWidths;
        if (fastChars is not null && fastWidths is not null)
        {
            Span<char> outChars = rawBytes.Length <= 512 ? stackalloc char[rawBytes.Length] : new char[rawBytes.Length];
            double fastEm = 0.0;
            bool allSingleChar = true;
            for (int i = 0; i < rawBytes.Length; i++)
            {
                byte b = rawBytes[i];
                char ch = fastChars[b];
                if (ch == FastCharFallbackSentinel)
                {
                    allSingleChar = false;
                    break;
                }
                outChars[i] = ch;
                fastEm += fastWidths[b];
            }

            if (allSingleChar)
                return (new string(outChars), fastEm);
        }

        var sb = new StringBuilder(rawBytes.Length);
        double totalEm = 0.0;

        if (_hasVariableCodespace && _codespaceRanges.Count > 0)
        {
            int pos = 0;
            while (pos < rawBytes.Length)
            {
                int matchedLen = 0;
                for (int r = 0; r < _codespaceRanges.Count; r++)
                {
                    if (_codespaceRanges[r].Matches(rawBytes, pos))
                    {
                        matchedLen = _codespaceRanges[r].ByteLength;
                        break;
                    }
                }

                if (matchedLen == 0)
                    matchedLen = 1;

                int code = 0;
                for (int b = 0; b < matchedLen; b++)
                    code = (code << 8) | rawBytes[pos + b];
                pos += matchedLen;

                (string decoded, double widthEm) = DecodeSingleCode(code, matchedLen);
                sb.Append(decoded);
                totalEm += widthEm;
            }
            return (sb.ToString(), totalEm);
        }

        bool use2Byte = _isType0 || _isUtf16BeEncoding || ((_toUnicode2.Count > 0 || _bfranges2.Count > 0) && _toUnicode1.Count == 0);
        if (use2Byte)
        {
            bool sawSurrogate = false;
            int i = 0;
            while (i + 1 < rawBytes.Length)
            {
                int code = (rawBytes[i] << 8) | rawBytes[i + 1];
                i += 2;
                if (_toUnicode2.TryGetValue(code, out string? mapped))
                {
                    sb.Append(mapped);
                }
                else if (TryLookupBfrange2(code, out char bfChar, preserveSurrogates: true))
                {
                    if (char.IsSurrogate(bfChar)) sawSurrogate = true;
                    sb.Append(bfChar);
                }
                else if (_isUtf16BeEncoding || _isType0)
                {
                    char rawCh = (char)code;
                    if (char.IsSurrogate(rawCh)) sawSurrogate = true;
                    sb.Append(rawCh);
                }
                totalEm += GetWidthEm(code, sb.Length > 0 ? sb[^1] : '\0');
            }
            if (i < rawBytes.Length)
            {
                int code = rawBytes[i];
                if (_toUnicode1.TryGetValue(code, out string? mapped)) sb.Append(mapped);
                totalEm += GetWidthEm(code, ' ');
            }
            if (sawSurrogate)
                SanitizeUnpairedSurrogates(sb);
            return (sb.ToString(), totalEm);
        }

        for (int i = 0; i < rawBytes.Length; i++)
        {
            int code = rawBytes[i];
            string decoded;
            if (_toUnicode1.TryGetValue(code, out string? mapped))
                decoded = mapped;
            else if (_differences.TryGetValue(code, out string? diff))
                decoded = diff;
            else
                decoded = DecodeSingleByte(code);

            sb.Append(decoded);
            char sampleChar = decoded.Length > 0 ? decoded[0] : (char)code;
            totalEm += GetWidthEm(code, sampleChar);
        }

        return (sb.ToString(), totalEm);
    }

    public double GetSpaceWidthEm()
    {
        if (_widths.TryGetValue(32, out double w) && w > 0) return w;
        return _isMonospace ? 600.0 : 278.0;
    }

    private double GetWidthEm(int code, char sampleChar)
    {
        if (_widths.TryGetValue(code, out double w) && w > 0) return w;
        if (_isType0) return sampleChar < 0x80 ? 500.0 : _defaultWidth;
        if (_isMonospace) return 600.0;
        return sampleChar switch
        {
            ' ' => 278.0,
            'i' or 'l' or 'I' or '!' or '.' or ',' or ':' or ';' or '\'' or '|' or 'j' => 278.0,
            'f' or 't' or 'r' or '(' or ')' or '[' or ']' or '-' or '/' => 333.0,
            'm' or 'w' or 'M' or 'W' or '@' or '%' => 833.0,
            >= 'A' and <= 'Z' => 667.0,
            >= (char)0x80 => 1000.0,
            _ => 520.0
        };
    }

    private string DecodeSingleByte(int code)
    {
        if (code < 0x80) return AsciiCharStrings[code];
        if (string.Equals(_baseEncoding, "MacRomanEncoding", StringComparison.Ordinal))
            return MacRomanHigh[code - 0x80].ToString();
        if (string.Equals(_baseEncoding, "PDFDocEncoding", StringComparison.Ordinal))
            return PdfString.DecodePdfDocEncoding([(byte)code]);
        if (code >= 0x80 && code <= 0x9F)
            return WinAnsiExtra[code - 0x80].ToString();
        return ((char)code).ToString();
    }

    private void ParseDifferences(PdfArray arr)
    {
        int currentCode = 0;
        foreach (PdfObject item in arr.Items)
        {
            if (item is PdfNumber num)
                currentCode = num.AsInt;
            else if (item is PdfName glyphName)
            {
                _differences[currentCode] = ResolveGlyphName(glyphName.Name);
                currentCode++;
            }
        }
    }

    private static string ResolveGlyphName(string glyphName)
    {
        if (string.IsNullOrEmpty(glyphName) ||
            string.Equals(glyphName, ".notdef", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(glyphName, "notdef", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(glyphName, ".null", StringComparison.OrdinalIgnoreCase) ||
            glyphName[0] == '.')
        {
            return string.Empty;
        }

        if (glyphName.Length == 1) return glyphName;

        // Adobe Glyph List §2: strip variant suffix after first '.'
        int dotIdx = glyphName.IndexOf('.');
        string core = dotIdx > 0 ? glyphName[..dotIdx] : glyphName;
        if (core.Length == 1) return core;

        // Split ligature/composite components separated by '_'
        if (core.Contains('_', StringComparison.Ordinal))
        {
            var sb = new StringBuilder(core.Length);
            foreach (Range partRange in core.AsSpan().Split('_'))
            {
                ReadOnlySpan<char> part = core.AsSpan()[partRange];
                if (!part.IsEmpty)
                    sb.Append(ResolveSingleGlyphComponent(part.ToString()));
            }
            return sb.ToString();
        }

        return ResolveSingleGlyphComponent(core);
    }

    private static string ResolveSingleGlyphComponent(string comp)
    {
        if (comp.Length == 1) return comp;
        if (StandardGlyphNames.TryGetValue(comp, out string? mapped)) return mapped;

        // Adobe Glyph List §2: "uni" followed by 4*k hex digits (UTF-16BE code units)
        if (comp.StartsWith("uni", StringComparison.Ordinal) &&
            comp.Length >= 7 &&
            (comp.Length - 3) % 4 == 0)
        {
            int unitCount = (comp.Length - 3) / 4;
            Span<char> utf16 = unitCount <= 16 ? stackalloc char[unitCount] : new char[unitCount];
            bool allHex = true;
            for (int i = 0; i < unitCount; i++)
            {
                if (!ushort.TryParse(comp.AsSpan(3 + i * 4, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort cu))
                {
                    allHex = false;
                    break;
                }
                utf16[i] = (char)cu;
            }
            if (allHex)
                return new string(utf16);
        }

        // "u" followed by 4..6 hex digits (Unicode scalar value)
        if (comp.StartsWith('u') && comp.Length is >= 5 and <= 7 &&
            int.TryParse(comp.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int u32) &&
            u32 > 0 && u32 <= 0x10FFFF && (u32 < 0xD800 || u32 > 0xDFFF))
        {
            return char.ConvertFromUtf32(u32);
        }

        return string.Empty;
    }

    private void ParseToUnicodeCMap(byte[] cmapBytes)
    {
        if (cmapBytes.Length == 0) return;
        var tok = new PdfTokenizer(cmapBytes, 0);
        var tokens = new List<(PdfObject? Obj, string? Kw)>();
        while (tok.ReadNextContentToken(out PdfObject? obj, out string? kw))
            tokens.Add((obj, kw));

        for (int i = 0; i < tokens.Count; i++)
        {
            string? kw = tokens[i].Kw;
            if (string.Equals(kw, "begincodespacerange", StringComparison.Ordinal))
            {
                i++;
                while (i + 1 < tokens.Count && !string.Equals(tokens[i].Kw, "endcodespacerange", StringComparison.Ordinal))
                {
                    if (tokens[i].Obj is PdfString lowStr && tokens[i + 1].Obj is PdfString highStr &&
                        lowStr.RawBytes.Length > 0 && lowStr.RawBytes.Length == highStr.RawBytes.Length &&
                        lowStr.RawBytes.Length <= 4)
                    {
                        _codespaceRanges.Add(new CodespaceRange(lowStr.RawBytes.Length, lowStr.RawBytes, highStr.RawBytes));
                        i += 2;
                    }
                    else i++;
                }
            }
            else if (string.Equals(kw, "beginbfchar", StringComparison.Ordinal))
            {
                i++;
                while (i + 1 < tokens.Count && !string.Equals(tokens[i].Kw, "endbfchar", StringComparison.Ordinal))
                {
                    if (tokens[i].Obj is PdfString src && tokens[i + 1].Obj is PdfString dst)
                    {
                        AddCMapEntry(src.RawBytes, DecodeUtf16BeBytes(dst.RawBytes));
                        i += 2;
                    }
                    else i++;
                }
            }
            else if (string.Equals(kw, "beginbfrange", StringComparison.Ordinal))
            {
                i++;
                while (i + 2 < tokens.Count && !string.Equals(tokens[i].Kw, "endbfrange", StringComparison.Ordinal))
                {
                    if (tokens[i].Obj is PdfString startStr && tokens[i + 1].Obj is PdfString endStr)
                    {
                        int byteLen = startStr.RawBytes.Length;
                        int startCode = BytesToInt(startStr.RawBytes);
                        int endCode = BytesToInt(endStr.RawBytes);
                        long rawSpan = (long)(uint)endCode - (long)(uint)startCode + 1L;
                        int span = rawSpan <= 0 ? 0 : (int)Math.Min(rawSpan, 65536L);

                        if (tokens[i + 2].Obj is PdfString dstStart)
                        {
                            if (byteLen == 2 && dstStart.RawBytes.Length == 2 && span > 0)
                            {
                                int dstStartUtf16 = (dstStart.RawBytes[0] << 8) | dstStart.RawBytes[1];
                                if (dstStartUtf16 + span - 1 <= 0xFFFF)
                                {
                                    // Remove any earlier individual bfchar overrides inside [startCode..endCode] so later bfrange wins per CMap order
                                    if (_toUnicode2.Count > 0)
                                    {
                                        int maxCode = startCode + span - 1;
                                        for (int code = startCode; code <= maxCode; code++)
                                            _toUnicode2.Remove(code);
                                    }
                                    _bfranges2.Add(new Bfrange2Mapping(startCode, startCode + span - 1, dstStartUtf16));
                                    i += 3;
                                    continue;
                                }
                            }

                            byte[] dstBuf = (byte[])dstStart.RawBytes.Clone();
                            for (int step = 0; step < span; step++)
                            {
                                AddCMapCode(startCode + step, byteLen, DecodeUtf16BeBytes(dstBuf));
                                IncrementBigEndian(dstBuf);
                            }
                            i += 3;
                        }
                        else if (tokens[i + 2].Obj is PdfArray dstArr)
                        {
                            for (int step = 0; step < span && step < dstArr.Count; step++)
                            {
                                if (dstArr[step] is PdfString itemStr)
                                    AddCMapCode(startCode + step, byteLen, DecodeUtf16BeBytes(itemStr.RawBytes));
                            }
                            i += 3;
                        }
                        else i++;
                    }
                    else i++;
                }
            }
        }

        if (_codespaceRanges.Count > 0)
        {
            // ISO 32000-1 §9.7.6.2: sort codespace ranges shortest-first so 1-byte ranges match before 2..4-byte ranges.
            _codespaceRanges.Sort(static (a, b) => a.ByteLength.CompareTo(b.ByteLength));
            int firstLen = _codespaceRanges[0].ByteLength;
            bool mixedOrWide = firstLen > 2;
            for (int r = 1; r < _codespaceRanges.Count && !mixedOrWide; r++)
            {
                if (_codespaceRanges[r].ByteLength != firstLen || _codespaceRanges[r].ByteLength > 2)
                    mixedOrWide = true;
            }
            _hasVariableCodespace = mixedOrWide;
        }
    }

    private void AddCMapEntry(byte[] srcBytes, string unicode)
    {
        if (srcBytes.Length == 0 || string.IsNullOrEmpty(unicode)) return;
        AddCMapCode(BytesToInt(srcBytes), srcBytes.Length, unicode);
    }

    private void AddCMapCode(int code, int byteLen, string unicode)
    {
        if (string.IsNullOrEmpty(unicode)) return;
        if (byteLen <= 1) _toUnicode1[code] = unicode;
        else if (byteLen == 2) _toUnicode2[code] = unicode;
        else _toUnicodeVar[((long)byteLen << 32) | (uint)code] = unicode;
    }

    private void LoadWidths(PdfDict fontDict, Func<PdfObject?, PdfObject?> resolve, bool isType0)
    {
        if (!isType0)
        {
            int firstChar = fontDict.GetInt("FirstChar") ?? 0;
            if (fontDict.TryGet("Widths", out PdfObject? rawW) && resolve(rawW) is PdfArray wArr)
            {
                for (int i = 0; i < wArr.Count; i++)
                    if (wArr[i] is PdfNumber num) _widths[firstChar + i] = num.Value;
            }
            return;
        }

        if (fontDict.TryGet("DescendantFonts", out PdfObject? rawDesc) &&
            resolve(rawDesc) is PdfArray descArr && descArr.Count > 0 &&
            resolve(descArr[0]) is PdfDict cidFont)
        {
            if (cidFont.TryGet("W", out PdfObject? rawCidW) && resolve(rawCidW) is PdfArray cwArr)
            {
                int i = 0;
                while (i + 1 < cwArr.Count)
                {
                    if (cwArr[i] is not PdfNumber startNum) { i++; continue; }
                    int c = startNum.AsInt;
                    PdfObject? next = resolve(cwArr[i + 1]);
                    if (next is PdfArray vals)
                    {
                        for (int k = 0; k < vals.Count; k++)
                            if (vals[k] is PdfNumber wn) _widths[c + k] = wn.Value;
                        i += 2;
                    }
                    else if (next is PdfNumber endNum && i + 2 < cwArr.Count && cwArr[i + 2] is PdfNumber wVal)
                    {
                        int endC = Math.Min(endNum.AsInt, c + 4096);
                        for (int code = c; code <= endC; code++) _widths[code] = wVal.Value;
                        i += 3;
                    }
                    else i++;
                }
            }
        }
    }

    private static bool IsUtf16BeCMapName(string name) =>
        name.Contains("UTF16", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("UCS2", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "Identity-H", StringComparison.Ordinal) ||
        string.Equals(name, "Identity-V", StringComparison.Ordinal);

    private static int BytesToInt(byte[] b)
    {
        int v = 0;
        for (int i = 0; i < b.Length; i++) v = (v << 8) | b[i];
        return v;
    }

    private static string DecodeUtf16BeBytes(byte[] bytes)
    {
        if (bytes.Length == 0) return string.Empty;
        if (bytes.Length == 1) return ((char)bytes[0]).ToString();
        if (bytes.Length % 2 == 1)
        {
            byte[] padded = new byte[bytes.Length + 1];
            Buffer.BlockCopy(bytes, 0, padded, 1, bytes.Length);
            return Encoding.BigEndianUnicode.GetString(padded);
        }
        return Encoding.BigEndianUnicode.GetString(bytes);
    }

    private static void IncrementBigEndian(byte[] buf)
    {
        for (int i = buf.Length - 1; i >= 0; i--)
        {
            if (buf[i] < 0xFF) { buf[i]++; return; }
            buf[i] = 0;
        }
    }
}
