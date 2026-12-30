using System;
using System.Buffers;
using System.Buffers.Text;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document;

/// <summary>
/// High-throughput pooled UTF-8 XML buffer writer and multi-slice byte arena backed by <see cref="ArrayPool{T}.Shared"/>.
/// Eliminates intermediate <see cref="XDocument"/>/<see cref="XElement"/> DOM allocations, <see cref="XmlWriter"/> setup overhead,
/// and per-number <see cref="int.ToString()"/> heap allocations when building OOXML parts.
/// </summary>
internal struct PooledUtf8XmlWriter : IDisposable
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static readonly XmlWriterSettings FragmentXmlSettings = new()
    {
        Encoding = Utf8NoBom,
        Indent = false,
        OmitXmlDeclaration = true,
        CloseOutput = false
    };

    private byte[]? _buffer;
    private List<byte[]>? _retiredBuffers;
    private int _pos;
    private int _partStart;

    public PooledUtf8XmlWriter(int initialCapacity = 16384)
    {
        _buffer = ArrayPool<byte>.Shared.Rent(Math.Max(1024, initialCapacity));
        _retiredBuffers = null;
        _pos = 0;
        _partStart = 0;
    }

    public readonly int Position => _pos;

    public readonly int CurrentPartLength => _pos - _partStart;

    public void RewindTo(int position)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(position, _partStart);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(position, _pos);
        _pos = position;
    }

    public void RewindPartTo(int partLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(partLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(partLength, _pos - _partStart);
        _pos = _partStart + partLength;
    }

    public void ResetScratch()
    {
        _pos = 0;
        _partStart = 0;
    }

    public void BeginPart()
    {
        _partStart = _pos;
    }

    public ReadOnlyMemory<byte> EndPart()
    {
        ReadOnlyMemory<byte> slice = new(_buffer!, _partStart, _pos - _partStart);
        _partStart = _pos;
        return slice;
    }

    public readonly ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _pos);

    public readonly void CopyTo(Stream destination)
    {
        if (_pos > 0)
        {
            destination.Write(_buffer!, 0, _pos);
        }
    }

    public readonly byte[] ToByteArray()
    {
        if (_pos == 0)
        {
            return [];
        }

        byte[] copy = GC.AllocateUninitializedArray<byte>(_pos);
        _buffer.AsSpan(0, _pos).CopyTo(copy);
        return copy;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteByte(byte b)
    {
        if (_pos >= _buffer!.Length)
        {
            Grow(1);
        }

        _buffer![_pos++] = b;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteRaw(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length > _buffer!.Length - _pos)
        {
            Grow(utf8.Length);
        }

        utf8.CopyTo(_buffer.AsSpan(_pos));
        _pos += utf8.Length;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteInt(int value)
    {
        if (_buffer!.Length - _pos < 16)
        {
            Grow(16);
        }

        Utf8Formatter.TryFormat(value, _buffer.AsSpan(_pos), out int written);
        _pos += written;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteUInt(uint value)
    {
        if (_buffer!.Length - _pos < 16)
        {
            Grow(16);
        }

        Utf8Formatter.TryFormat(value, _buffer.AsSpan(_pos), out int written);
        _pos += written;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteLong(long value)
    {
        if (_buffer!.Length - _pos < 24)
        {
            Grow(24);
        }

        Utf8Formatter.TryFormat(value, _buffer.AsSpan(_pos), out int written);
        _pos += written;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteTrustedUtf8String(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        int maxBytes = text.Length * 3;
        if (maxBytes > _buffer!.Length - _pos)
        {
            Grow(maxBytes);
        }

        _pos += Utf8NoBom.GetBytes(text.AsSpan(), _buffer.AsSpan(_pos));
    }

    /// <summary>
    /// Writes sanitized XML 1.0 element text content (<c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c> escaped, invalid XML 1.0 control chars stripped),
    /// and reports whether the resulting sanitized text starts or ends with whitespace (requiring <c>xml:space="preserve"</c>).
    /// </summary>
    public void WriteXmlElementWithOptionalPreserve(
        ReadOnlySpan<byte> openTagWithoutCloseBracket,
        ReadOnlySpan<byte> closeTag,
        string? rawText)
    {
        if (string.IsNullOrEmpty(rawText))
        {
            WriteRaw(openTagWithoutCloseBracket);
            WriteRaw(">"u8);
            WriteRaw(closeTag);
            return;
        }

        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(rawText);
        if (clean.Length == 0)
        {
            WriteRaw(openTagWithoutCloseBracket);
            WriteRaw(">"u8);
            WriteRaw(closeTag);
            return;
        }

        bool preserve = char.IsWhiteSpace(clean[0]) || char.IsWhiteSpace(clean[^1]);
        WriteRaw(openTagWithoutCloseBracket);
        if (preserve)
        {
            WriteRaw(" xml:space=\"preserve\">"u8);
        }
        else
        {
            WriteByte((byte)'>');
        }

        WriteEscapedCleanText(clean.AsSpan());
        WriteRaw(closeTag);
    }

    public void WriteXmlTextSanitized(string? rawText)
    {
        if (string.IsNullOrEmpty(rawText))
        {
            return;
        }

        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(rawText);
        if (clean.Length > 0)
        {
            WriteEscapedCleanText(clean.AsSpan());
        }
    }

    public void WriteXmlTextSanitizedSpan(ReadOnlySpan<char> rawSpan)
    {
        if (rawSpan.IsEmpty)
        {
            return;
        }

        int segStart = 0;
        for (int i = 0; i < rawSpan.Length; i++)
        {
            char c = rawSpan[i];
            if (c is '&' or '<' or '>')
            {
                if (i > segStart)
                {
                    WriteCleanSpanRaw(rawSpan.Slice(segStart, i - segStart));
                }

                WriteRaw(c switch
                {
                    '&' => "&amp;"u8,
                    '<' => "&lt;"u8,
                    _ => "&gt;"u8
                });
                segStart = i + 1;
                continue;
            }

            if ((uint)(c - 0x20) <= (0xD7FF - 0x20) || c is '\n' or '\r' or '\t' || (c >= 0xE000 && c <= 0xFFFD))
            {
                continue;
            }

            if (char.IsHighSurrogate(c) && i + 1 < rawSpan.Length && char.IsLowSurrogate(rawSpan[i + 1]))
            {
                i++;
                continue;
            }

            if (i > segStart)
            {
                WriteCleanSpanRaw(rawSpan.Slice(segStart, i - segStart));
            }

            segStart = i + 1;
        }

        if (segStart < rawSpan.Length)
        {
            WriteCleanSpanRaw(rawSpan[segStart..]);
        }
    }

    public void WriteXmlAttrSanitized(string? rawValue)
    {
        if (string.IsNullOrEmpty(rawValue))
        {
            return;
        }

        ReadOnlySpan<char> span = rawValue.AsSpan();
        int segStart = 0;
        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (c is '&' or '<' or '>' or '"' or '\t' or '\n' or '\r')
            {
                if (i > segStart)
                {
                    WriteCleanSpanRaw(span.Slice(segStart, i - segStart));
                }

                WriteRaw(c switch
                {
                    '&' => "&amp;"u8,
                    '<' => "&lt;"u8,
                    '>' => "&gt;"u8,
                    '"' => "&quot;"u8,
                    '\t' => "&#x9;"u8,
                    '\n' => "&#xA;"u8,
                    _ => "&#xD;"u8
                });
                segStart = i + 1;
                continue;
            }

            if ((uint)(c - 0x20) <= (0xD7FF - 0x20) || (c >= 0xE000 && c <= 0xFFFD))
            {
                continue;
            }

            if (char.IsHighSurrogate(c) && i + 1 < span.Length && char.IsLowSurrogate(span[i + 1]))
            {
                i++;
                continue;
            }

            if (i > segStart)
            {
                WriteCleanSpanRaw(span.Slice(segStart, i - segStart));
            }

            segStart = i + 1;
        }

        if (segStart < span.Length)
        {
            WriteCleanSpanRaw(span[segStart..]);
        }
    }

    public void WriteXElementFragment(XElement element)
    {
        using var ms = new MemoryStream(512);
        using (var xw = XmlWriter.Create(ms, FragmentXmlSettings))
        {
            element.WriteTo(xw);
        }

        if (ms.TryGetBuffer(out ArraySegment<byte> seg) && seg.Count > 0)
        {
            WriteRaw(seg.AsSpan());
        }
    }

    private void WriteEscapedCleanText(ReadOnlySpan<char> clean)
    {
        int segStart = 0;
        for (int i = 0; i < clean.Length; i++)
        {
            char c = clean[i];
            if (c is '&' or '<' or '>')
            {
                if (i > segStart)
                {
                    WriteCleanSpanRaw(clean.Slice(segStart, i - segStart));
                }

                WriteRaw(c switch
                {
                    '&' => "&amp;"u8,
                    '<' => "&lt;"u8,
                    _ => "&gt;"u8
                });
                segStart = i + 1;
            }
        }

        if (segStart < clean.Length)
        {
            WriteCleanSpanRaw(clean[segStart..]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteCleanSpanRaw(ReadOnlySpan<char> span)
    {
        int maxBytes = span.Length * 3;
        if (maxBytes > _buffer!.Length - _pos)
        {
            Grow(maxBytes);
        }

        _pos += Utf8NoBom.GetBytes(span, _buffer.AsSpan(_pos));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Grow(int additionalNeeded)
    {
        byte[] old = _buffer!;
        int inProgressLen = _pos - _partStart;
        int minRequired = inProgressLen + additionalNeeded;
        int nextCap = Math.Max(old.Length * 2, minRequired + 4096);
        byte[] next = ArrayPool<byte>.Shared.Rent(nextCap);

        if (inProgressLen > 0)
        {
            old.AsSpan(_partStart, inProgressLen).CopyTo(next);
        }

        if (_partStart > 0)
        {
            (_retiredBuffers ??= new List<byte[]>(4)).Add(old);
        }
        else
        {
            ArrayPool<byte>.Shared.Return(old);
        }

        _buffer = next;
        _partStart = 0;
        _pos = inProgressLen;
    }

    public void Dispose()
    {
        if (_buffer is not null)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = null;
        }

        if (_retiredBuffers is not null)
        {
            for (int i = 0; i < _retiredBuffers.Count; i++)
            {
                ArrayPool<byte>.Shared.Return(_retiredBuffers[i]);
            }

            _retiredBuffers = null;
        }

        _pos = 0;
        _partStart = 0;
    }
}
