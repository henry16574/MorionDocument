using System;
using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// High-throughput pooled UTF-8 buffer writer for forward-only streaming worksheets,
/// eliminating <see cref="System.Xml.XmlWriter"/> overhead and per-cell address/row string allocations.
/// </summary>
internal sealed class StreamingSheetUtf8Writer : IDisposable
{
    private static readonly SearchValues<char> XmlTextSpecialChars = BuildXmlTextSpecialChars();
    private static readonly SearchValues<char> XmlAttrSpecialChars = BuildXmlAttrSpecialChars();
    private static readonly byte[] ColUtf8Chars = BuildColUtf8Table(out ColUtf8Lengths);
    private static readonly byte[] ColUtf8Lengths;

    private readonly Stream _stream;
    private byte[] _buffer;
    private int _pos;
    private bool _disposed;

    public StreamingSheetUtf8Writer(Stream stream, int initialCapacity = 32768)
    {
        _stream = stream;
        _buffer = ArrayPool<byte>.Shared.Rent(Math.Max(4096, initialCapacity));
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
    public void WriteRaw(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length <= _buffer.Length - _pos)
        {
            utf8.CopyTo(_buffer.AsSpan(_pos));
            _pos += utf8.Length;
            return;
        }

        WriteRawSlow(utf8);
    }

    private void WriteRawSlow(ReadOnlySpan<byte> utf8)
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
    public void WriteDouble(double value, ReadOnlySpan<char> format)
    {
        EnsureSpace(40);
        if (value.TryFormat(_buffer.AsSpan(_pos), out int written, format, CultureInfo.InvariantCulture))
        {
            _pos += written;
            return;
        }

        WriteRaw(Encoding.UTF8.GetBytes(value.ToString(format.IsEmpty ? null : format.ToString(), CultureInfo.InvariantCulture)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteDecimalG(decimal value)
    {
        EnsureSpace(48);
        if (value.TryFormat(_buffer.AsSpan(_pos), out int written, "G", CultureInfo.InvariantCulture))
        {
            _pos += written;
            return;
        }

        WriteRaw(Encoding.UTF8.GetBytes(value.ToString("G", CultureInfo.InvariantCulture)));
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

    public void WriteXmlTextSanitized(ReadOnlySpan<char> text) =>
        WriteXmlCore(text, XmlTextSpecialChars, isAttribute: false);

    public void WriteXmlAttrSanitized(ReadOnlySpan<char> text) =>
        WriteXmlCore(text, XmlAttrSpecialChars, isAttribute: true);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int FindNextXmlSpecialOrSurrogate(ReadOnlySpan<char> span, SearchValues<char> specialChars)
    {
        int idx = span.IndexOfAny(specialChars);
        int surIdx = span.IndexOfAnyInRange('\uD800', '\uDFFF');
        if (idx < 0) return surIdx;
        if (surIdx < 0) return idx;
        return Math.Min(idx, surIdx);
    }

    private void WriteXmlCore(ReadOnlySpan<char> text, SearchValues<char> specialChars, bool isAttribute)
    {
        if (text.IsEmpty)
        {
            return;
        }

        int idx = FindNextXmlSpecialOrSurrogate(text, specialChars);
        if (idx < 0)
        {
            WriteUtf8CharsUnescaped(text);
            return;
        }

        int pos = 0;
        while (pos < text.Length)
        {
            if (idx < 0)
            {
                WriteUtf8CharsUnescaped(text[pos..]);
                break;
            }

            if (idx > 0)
            {
                WriteUtf8CharsUnescaped(text.Slice(pos, idx));
            }

            int hit = pos + idx;
            char ch = text[hit];
            if (ch == '&')
            {
                WriteRaw("&amp;"u8);
            }
            else if (ch == '<')
            {
                WriteRaw("&lt;"u8);
            }
            else if (ch == '>')
            {
                WriteRaw("&gt;"u8);
            }
            else if (isAttribute && ch == '"')
            {
                WriteRaw("&quot;"u8);
            }
            else if (ch == '\r')
            {
                WriteRaw("&#xD;"u8);
            }
            else if (isAttribute && ch == '\n')
            {
                WriteRaw("&#xA;"u8);
            }
            else if (isAttribute && ch == '\t')
            {
                WriteRaw("&#x9;"u8);
            }
            else if (char.IsHighSurrogate(ch) && hit + 1 < text.Length && char.IsLowSurrogate(text[hit + 1]))
            {
                WriteUtf8CharsUnescaped(text.Slice(hit, 2));
                pos = hit + 2;
                if (pos >= text.Length) break;
                idx = FindNextXmlSpecialOrSurrogate(text[pos..], specialChars);
                continue;
            }

            pos = hit + 1;
            if (pos >= text.Length) break;
            idx = FindNextXmlSpecialOrSurrogate(text[pos..], specialChars);
        }
    }

    private void WriteUtf8CharsUnescaped(ReadOnlySpan<char> chars)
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        byte[] buf = _buffer;
        _buffer = [];
        try
        {
            if (_pos > 0 && buf.Length > 0)
            {
                _stream.Write(buf, 0, _pos);
                _pos = 0;
            }
        }
        finally
        {
            if (buf.Length > 0)
            {
                ArrayPool<byte>.Shared.Return(buf);
            }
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

    private static SearchValues<char> BuildXmlTextSpecialChars()
    {
        Span<char> chars = stackalloc char[36];
        int n = 0;
        for (int c = 0x00; c < 0x20; c++)
        {
            if (c is not (0x09 or 0x0A))
            {
                chars[n++] = (char)c;
            }
        }

        chars[n++] = '&';
        chars[n++] = '<';
        chars[n++] = '>';
        chars[n++] = '\uFFFE';
        chars[n++] = '\uFFFF';
        return SearchValues.Create(chars[..n]);
    }

    private static SearchValues<char> BuildXmlAttrSpecialChars()
    {
        Span<char> chars = stackalloc char[40];
        int n = 0;
        for (int c = 0x00; c < 0x20; c++)
        {
            chars[n++] = (char)c;
        }

        chars[n++] = '&';
        chars[n++] = '<';
        chars[n++] = '>';
        chars[n++] = '"';
        chars[n++] = '\uFFFE';
        chars[n++] = '\uFFFF';
        return SearchValues.Create(chars[..n]);
    }
}
