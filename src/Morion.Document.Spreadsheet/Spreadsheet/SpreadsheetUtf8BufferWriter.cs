using System;
using System.Buffers;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;

namespace Morion.Document.Spreadsheet;

internal ref struct SpreadsheetUtf8BufferWriter
{
    private static readonly SearchValues<char> XmlTextEscapeChars = SearchValues.Create("&<>\r");
    private static readonly SearchValues<char> XmlAttrEscapeChars = SearchValues.Create("&<>\"\r\n\t");
    private static readonly byte[] ColUtf8Chars;
    private static readonly byte[] ColUtf8Lengths;

    static SpreadsheetUtf8BufferWriter()
    {
        ColUtf8Chars = BuildColUtf8Table(out ColUtf8Lengths);
    }

    private readonly Stream _stream;
    private byte[] _buffer;
    private int _pos;

    public SpreadsheetUtf8BufferWriter(Stream stream, int initialCapacity = 32768)
    {
        _stream = stream;
        _buffer = ArrayPool<byte>.Shared.Rent(Math.Max(64, initialCapacity));
        _pos = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteByte(byte b)
    {
        if (_pos >= _buffer.Length)
        {
            Flush();
        }
        _buffer[_pos++] = b;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteRaw(scoped ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length <= _buffer.Length - _pos)
        {
            utf8.CopyTo(_buffer.AsSpan(_pos));
            _pos += utf8.Length;
            return;
        }

        WriteRawSlow(utf8);
    }

    private void WriteRawSlow(scoped ReadOnlySpan<byte> utf8)
    {
        Flush();
        if (utf8.Length <= _buffer.Length)
        {
            utf8.CopyTo(_buffer);
            _pos = utf8.Length;
        }
        else
        {
            _stream.Write(utf8);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteInt32(int value)
    {
        EnsureSpace(16);
        _ = Utf8Formatter.TryFormat(value, _buffer.AsSpan(_pos), out int written);
        _pos += written;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteInt64(long value)
    {
        EnsureSpace(24);
        _ = Utf8Formatter.TryFormat(value, _buffer.AsSpan(_pos), out int written);
        _pos += written;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteDoubleG17(double value)
    {
        EnsureSpace(40);
        _ = value.TryFormat(_buffer.AsSpan(_pos), out int written, "G17", CultureInfo.InvariantCulture);
        _pos += written;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteDoubleGeneral(double value)
    {
        EnsureSpace(40);
        _ = value.TryFormat(_buffer.AsSpan(_pos), out int written, "G", CultureInfo.InvariantCulture);
        _pos += written;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteCellRef(int row1Based, int col1Based)
    {
        EnsureSpace(16);
        uint zeroBasedCol = (uint)(col1Based - 1);
        if (zeroBasedCol < 702u)
        {
            int pairOffset = (int)(zeroBasedCol << 1);
            int colLen = ColUtf8Lengths[zeroBasedCol];
            _buffer[_pos] = ColUtf8Chars[pairOffset];
            if (colLen == 2)
            {
                _buffer[_pos + 1] = ColUtf8Chars[pairOffset + 1];
            }
            _pos += colLen;
        }
        else
        {
            WriteWideColumnLetters(col1Based);
        }

        _ = Utf8Formatter.TryFormat(row1Based, _buffer.AsSpan(_pos), out int rowWritten);
        _pos += rowWritten;
    }

    private void WriteWideColumnLetters(int col1Based)
    {
        Span<char> colBuf = stackalloc char[4];
        _ = A1Notation.TryWriteColumnName(col1Based, colBuf, out int len);
        for (int i = 0; i < len; i++)
        {
            _buffer[_pos++] = (byte)colBuf[i];
        }
    }

    public void WriteRangeRef(int minR, int minC, int maxR, int maxC)
    {
        WriteCellRef(minR, minC);
        if (minR != maxR || minC != maxC)
        {
            WriteByte((byte)':');
            WriteCellRef(maxR, maxC);
        }
    }

    public void WriteXmlEscapedText(scoped ReadOnlySpan<char> text) =>
        WriteXmlEscapedCore(text, XmlTextEscapeChars, isAttribute: false);

    public void WriteXmlEscapedAttr(scoped ReadOnlySpan<char> text) =>
        WriteXmlEscapedCore(text, XmlAttrEscapeChars, isAttribute: true);

    private void WriteXmlEscapedCore(scoped ReadOnlySpan<char> text, SearchValues<char> specialChars, bool isAttribute)
    {
        if (text.IsEmpty)
        {
            return;
        }

        int idx = text.IndexOfAny(specialChars);
        if (idx < 0)
        {
            WriteUtf8CharsUnescaped(text);
            return;
        }

        while (!text.IsEmpty)
        {
            if (idx < 0)
            {
                WriteUtf8CharsUnescaped(text);
                break;
            }

            if (idx > 0)
            {
                WriteUtf8CharsUnescaped(text[..idx]);
            }

            char ch = text[idx];
            switch (ch)
            {
                case '&': WriteRaw("&amp;"u8); break;
                case '<': WriteRaw("&lt;"u8); break;
                case '>': WriteRaw("&gt;"u8); break;
                case '"' when isAttribute: WriteRaw("&quot;"u8); break;
                case '\r': WriteRaw("&#xD;"u8); break;
                case '\n' when isAttribute: WriteRaw("&#xA;"u8); break;
                case '\t' when isAttribute: WriteRaw("&#x9;"u8); break;
                default: WriteByte((byte)ch); break;
            }

            text = text[(idx + 1)..];
            idx = text.IndexOfAny(specialChars);
        }
    }

    private void WriteUtf8CharsUnescaped(scoped ReadOnlySpan<char> chars)
    {
        int maxChunkChars = Math.Min(4096, Math.Max(1, _buffer.Length / 3));
        while (!chars.IsEmpty)
        {
            int chunkChars = Math.Min(chars.Length, maxChunkChars);
            if (chunkChars < chars.Length && chunkChars > 1 && char.IsHighSurrogate(chars[chunkChars - 1]))
            {
                chunkChars--;
            }

            EnsureSpace(chunkChars * 3);
            _pos += Encoding.UTF8.GetBytes(chars[..chunkChars], _buffer.AsSpan(_pos));
            chars = chars[chunkChars..];
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void EnsureSpace(int needed)
    {
        if (_pos + needed > _buffer.Length)
        {
            Flush();
        }
    }

    public void Flush()
    {
        if (_pos > 0)
        {
            _stream.Write(_buffer, 0, _pos);
            _pos = 0;
        }
    }

    public void FlushAndReturn()
    {
        byte[] buf = _buffer;
        if (buf.Length > 0)
        {
            if (_pos > 0)
            {
                _stream.Write(buf, 0, _pos);
                _pos = 0;
            }
            _buffer = [];
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    private static byte[] BuildColUtf8Table(out byte[] lengths)
    {
        var bytes = new byte[702 * 2];
        lengths = new byte[702];
        for (int i = 0; i < 26; i++)
        {
            bytes[i << 1] = (byte)('A' + i);
            lengths[i] = 1;
        }

        int idx = 26;
        for (int hi = 0; hi < 26; hi++)
        {
            byte first = (byte)('A' + hi);
            for (int lo = 0; lo < 26; lo++)
            {
                int off = idx << 1;
                bytes[off] = first;
                bytes[off + 1] = (byte)('A' + lo);
                lengths[idx] = 2;
                idx++;
            }
        }

        return bytes;
    }
}

internal static partial class SpreadsheetXmlWriter
{
    private static readonly SearchValues<char> InvalidXmlControlChars = BuildInvalidXmlControlSearchValues();

    internal static string SanitizeXmlFast(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        ReadOnlySpan<char> span = input.AsSpan();
        return span.IndexOfAny(InvalidXmlControlChars) < 0 && span.IndexOfAnyInRange('\uD800', '\uDFFF') < 0
            ? input
            : OoxmlXmlSecurity.StripInvalidXmlChars(input);
    }

    private static byte[] BuildStylesUtf8Bytes(SpreadsheetStylesRegistry styles, string tableStyle, string pivotStyle)
    {
        using var ms = new MemoryStream(2048);
        var w = new SpreadsheetUtf8BufferWriter(ms, 4096);
        try
        {
            styles.WriteStylesXmlUtf8(ref w, tableStyle, pivotStyle);
        }
        finally
        {
            w.FlushAndReturn();
        }
        return ms.ToArray();
    }

    private static byte[] BuildSharedStringsUtf8Bytes(List<string> sharedStrings)
    {
        using var ms = new MemoryStream(Math.Max(256, sharedStrings.Count * 32));
        var w = new SpreadsheetUtf8BufferWriter(ms, 8192);
        try
        {
            WriteSharedStringsXmlUtf8(ref w, sharedStrings);
        }
        finally
        {
            w.FlushAndReturn();
        }
        return ms.ToArray();
    }

    private static void WriteContentTypesEntry(
        ZipArchive archive,
        DateTimeOffset timestamp,
        int sheetCount,
        bool hasTheme,
        string mainContentType)
    {
        ZipArchiveEntry entry = archive.CreateEntry("[Content_Types].xml", CompressionLevel.Fastest);
        entry.LastWriteTime = timestamp;
        using Stream s = entry.Open();
        var w = new SpreadsheetUtf8BufferWriter(s, 2048);
        try
        {
            w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/><Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\""u8);
            w.WriteXmlEscapedAttr(mainContentType.AsSpan());
            w.WriteRaw("\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/><Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml\"/>"u8);
            if (hasTheme)
            {
                w.WriteRaw("<Override PartName=\"/xl/theme/theme1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.theme+xml\"/>"u8);
            }
            for (int i = 1; i <= sheetCount; i++)
            {
                w.WriteRaw("<Override PartName=\"/xl/worksheets/sheet"u8);
                w.WriteInt32(i);
                w.WriteRaw(".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"u8);
            }
            w.WriteRaw("</Types>"u8);
        }
        finally
        {
            w.FlushAndReturn();
        }
    }

    private static void WriteRootRelsEntry(ZipArchive archive, DateTimeOffset timestamp)
    {
        ZipArchiveEntry entry = archive.CreateEntry("_rels/.rels", CompressionLevel.Fastest);
        entry.LastWriteTime = timestamp;
        using Stream s = entry.Open();
        s.Write("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/><Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/><Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties\" Target=\"docProps/app.xml\"/></Relationships>"u8);
    }

    private static void WriteAppPropsEntry(ZipArchive archive, DateTimeOffset timestamp)
    {
        ZipArchiveEntry entry = archive.CreateEntry("docProps/app.xml", CompressionLevel.Fastest);
        entry.LastWriteTime = timestamp;
        using Stream s = entry.Open();
        s.Write("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\" xmlns:vt=\"http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes\"><Application>Morion.Document</Application><AppVersion>1.1.0</AppVersion></Properties>"u8);
    }

    private static void WriteCorePropsEntry(ZipArchive archive, DateTimeOffset timestamp, DocumentMetadata meta)
    {
        ZipArchiveEntry entry = archive.CreateEntry("docProps/core.xml", CompressionLevel.Fastest);
        entry.LastWriteTime = timestamp;
        using Stream s = entry.Open();
        var w = new SpreadsheetUtf8BufferWriter(s, 1024);
        try
        {
            w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">"u8);
            WriteOptionalMetaElement(ref w, "<dc:title>"u8, "</dc:title>"u8, meta.TitleValue);
            WriteOptionalMetaElement(ref w, "<dc:subject>"u8, "</dc:subject>"u8, meta.SubjectValue);
            WriteOptionalMetaElement(ref w, "<dc:creator>"u8, "</dc:creator>"u8, meta.AuthorValue);
            WriteOptionalMetaElement(ref w, "<cp:keywords>"u8, "</cp:keywords>"u8, meta.KeywordsValue);
            WriteOptionalMetaElement(ref w, "<dc:description>"u8, "</dc:description>"u8, meta.DescriptionValue);
            WriteOptionalMetaElement(ref w, "<cp:lastModifiedBy>"u8, "</cp:lastModifiedBy>"u8, meta.AuthorValue);
            WriteOptionalMetaElement(ref w, "<cp:category>"u8, "</cp:category>"u8, meta.CategoryValue);

            Span<char> dateBuf = stackalloc char[24];
            w.WriteRaw("<dcterms:created xsi:type=\"dcterms:W3CDTF\">"u8);
            _ = meta.CreatedUtcValue.TryFormat(dateBuf, out int cLen, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            w.WriteXmlEscapedText(dateBuf[..cLen]);
            w.WriteRaw("</dcterms:created><dcterms:modified xsi:type=\"dcterms:W3CDTF\">"u8);
            _ = meta.ModifiedUtcValue.TryFormat(dateBuf, out int mLen, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            w.WriteXmlEscapedText(dateBuf[..mLen]);
            w.WriteRaw("</dcterms:modified></cp:coreProperties>"u8);
        }
        finally
        {
            w.FlushAndReturn();
        }
    }

    private static void WriteOptionalMetaElement(
        ref SpreadsheetUtf8BufferWriter w,
        scoped ReadOnlySpan<byte> openTag,
        scoped ReadOnlySpan<byte> closeTag,
        string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            w.WriteRaw(openTag);
            w.WriteXmlEscapedText(SanitizeXmlFast(value).AsSpan());
            w.WriteRaw(closeTag);
        }
    }

    private static void WriteWorkbookRelsEntry(
        ZipArchive archive,
        DateTimeOffset timestamp,
        int sheetCount,
        bool hasTheme)
    {
        ZipArchiveEntry entry = archive.CreateEntry("xl/_rels/workbook.xml.rels", CompressionLevel.Fastest);
        entry.LastWriteTime = timestamp;
        using Stream s = entry.Open();
        var w = new SpreadsheetUtf8BufferWriter(s, 1024);
        try
        {
            w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"u8);
            int nextRid = 1;
            for (int i = 1; i <= sheetCount; i++)
            {
                w.WriteRaw("<Relationship Id=\"rId"u8);
                w.WriteInt32(nextRid++);
                w.WriteRaw("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet"u8);
                w.WriteInt32(i);
                w.WriteRaw(".xml\"/>"u8);
            }
            if (hasTheme)
            {
                w.WriteRaw("<Relationship Id=\"rId"u8);
                w.WriteInt32(nextRid++);
                w.WriteRaw("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme\" Target=\"theme/theme1.xml\"/>"u8);
            }
            w.WriteRaw("<Relationship Id=\"rId"u8);
            w.WriteInt32(nextRid++);
            w.WriteRaw("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/><Relationship Id=\"rId"u8);
            w.WriteInt32(nextRid);
            w.WriteRaw("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings\" Target=\"sharedStrings.xml\"/></Relationships>"u8);
        }
        finally
        {
            w.FlushAndReturn();
        }
    }

    private static void WriteWorkbookXmlEntry(
        ZipArchive archive,
        DateTimeOffset timestamp,
        WorkbookBuilder workbook,
        int[]? namedRangeLocalIds)
    {
        ZipArchiveEntry entry = archive.CreateEntry("xl/workbook.xml", CompressionLevel.Fastest);
        entry.LastWriteTime = timestamp;
        using Stream s = entry.Open();
        var w = new SpreadsheetUtf8BufferWriter(s, 2048);
        try
        {
            w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><bookViews><workbookView xWindow=\"0\" yWindow=\"0\" windowWidth=\"19200\" windowHeight=\"10800\"/></bookViews><sheets>"u8);
            for (int i = 0; i < workbook.Sheets.Count; i++)
            {
                int sheetNum = i + 1;
                w.WriteRaw("<sheet name=\""u8);
                w.WriteXmlEscapedAttr(SanitizeXmlFast(workbook.Sheets[i].Name).AsSpan());
                w.WriteRaw("\" sheetId=\""u8);
                w.WriteInt32(sheetNum);
                w.WriteRaw("\" r:id=\"rId"u8);
                w.WriteInt32(sheetNum);
                w.WriteRaw("\"/>"u8);
            }
            w.WriteRaw("</sheets>"u8);

            if (workbook.NamedRanges.Count > 0 && namedRangeLocalIds is not null)
            {
                w.WriteRaw("<definedNames>"u8);
                for (int i = 0; i < workbook.NamedRanges.Count; i++)
                {
                    NamedRangeModel nr = workbook.NamedRanges[i];
                    w.WriteRaw("<definedName name=\""u8);
                    w.WriteXmlEscapedAttr(SanitizeXmlFast(nr.Name).AsSpan());
                    if (namedRangeLocalIds[i] >= 0)
                    {
                        w.WriteRaw("\" localSheetId=\""u8);
                        w.WriteInt32(namedRangeLocalIds[i]);
                    }
                    w.WriteRaw("\">"u8);
                    string xmlFormula = ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(nr.Formula);
                    w.WriteXmlEscapedText(SanitizeXmlFast(xmlFormula).AsSpan());
                    w.WriteRaw("</definedName>"u8);
                }
                w.WriteRaw("</definedNames>"u8);
            }

            w.WriteRaw("<calcPr calcId=\"191029\" fullCalcOnLoad=\"1\"/></workbook>"u8);
        }
        finally
        {
            w.FlushAndReturn();
        }
    }

    private static void WriteSharedStringsXmlUtf8(ref SpreadsheetUtf8BufferWriter w, List<string> strings)
    {
        w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" count=\""u8);
        w.WriteInt32(strings.Count);
        w.WriteRaw("\" uniqueCount=\""u8);
        w.WriteInt32(strings.Count);
        w.WriteRaw("\">"u8);

        for (int i = 0; i < strings.Count; i++)
        {
            string clean = strings[i];
            if (clean.Length == 0)
            {
                w.WriteRaw("<si><t/></si>"u8);
            }
            else if (char.IsWhiteSpace(clean[0]) || char.IsWhiteSpace(clean[^1]))
            {
                w.WriteRaw("<si><t xml:space=\"preserve\">"u8);
                w.WriteXmlEscapedText(clean.AsSpan());
                w.WriteRaw("</t></si>"u8);
            }
            else
            {
                w.WriteRaw("<si><t>"u8);
                w.WriteXmlEscapedText(clean.AsSpan());
                w.WriteRaw("</t></si>"u8);
            }
        }

        w.WriteRaw("</sst>"u8);
    }

    private static SearchValues<char> BuildInvalidXmlControlSearchValues()
    {
        var chars = new List<char>(32);
        for (int c = 0x00; c < 0x20; c++)
        {
            if (c is not (0x09 or 0x0A or 0x0D))
            {
                chars.Add((char)c);
            }
        }
        chars.Add('\uFFFE');
        chars.Add('\uFFFF');
        return SearchValues.Create(chars.ToArray());
    }
}
