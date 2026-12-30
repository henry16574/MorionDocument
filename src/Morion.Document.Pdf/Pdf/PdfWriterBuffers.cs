using System;
using System.Buffers;
using System.IO;
using System.Text;
using System.Threading;

namespace Morion.Document.Pdf;

/// <summary>
/// Bounded thread-safe pool of reusable <see cref="StringBuilder"/> instances for PDF page content streams.
/// Drops oversized builders above <see cref="MaxRetainedCapacity"/> so peak pages never bloat steady-state memory.
/// </summary>
internal static class PdfStreamBuilderPool
{
    private const int DefaultCapacity = 4096;
    private const int MaxRetainedCapacity = 131_072;

    private static readonly Lock PoolLock = new();
    private static readonly StringBuilder?[] Slots = new StringBuilder?[Math.Clamp(Environment.ProcessorCount * 2, 4, 32)];
    private static int s_count;

    public static StringBuilder Rent(int minCapacity = DefaultCapacity)
    {
        StringBuilder? sb = null;
        lock (PoolLock)
        {
            if (s_count > 0)
            {
                int idx = --s_count;
                sb = Slots[idx];
                Slots[idx] = null;
            }
        }

        if (sb is null)
        {
            return new StringBuilder(Math.Max(DefaultCapacity, minCapacity));
        }

        sb.Clear();
        if (minCapacity > sb.Capacity && minCapacity <= MaxRetainedCapacity)
        {
            sb.EnsureCapacity(minCapacity);
        }

        return sb;
    }

    public static void Return(StringBuilder? sb)
    {
        if (sb is null || sb.Capacity > MaxRetainedCapacity)
        {
            return;
        }

        sb.Clear();
        lock (PoolLock)
        {
            for (int i = 0; i < s_count; i++)
            {
                if (ReferenceEquals(Slots[i], sb))
                {
                    return;
                }
            }

            if (s_count < Slots.Length)
            {
                Slots[s_count++] = sb;
            }
        }
    }
}

/// <summary>
/// Pure-safe writable <see cref="Stream"/> backed by <see cref="ArrayPool{T}.Shared"/> to eliminate
/// intermediate doubling <see cref="MemoryStream"/> LOH allocations during zlib compression and PDF assembly.
/// </summary>
internal sealed class PooledPdfByteStream : Stream
{
    private byte[] _buffer;
    private int _length;
    private bool _disposed;

    public PooledPdfByteStream(int initialCapacity = 4096)
    {
        _buffer = ArrayPool<byte>.Shared.Rent(Math.Max(256, initialCapacity));
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => !_disposed;
    public override long Length => _length;

    public override long Position
    {
        get => _length;
        set => throw new NotSupportedException();
    }

    public ReadOnlySpan<byte> WrittenSpan
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _buffer.AsSpan(0, _length);
        }
    }

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        Write(buffer.AsSpan(offset, count));
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.IsEmpty)
        {
            return;
        }

        EnsureCapacity(buffer.Length);
        buffer.CopyTo(_buffer.AsSpan(_length));
        _length += buffer.Length;
    }

    public override void WriteByte(byte value)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureCapacity(1);
        _buffer[_length++] = value;
    }

    public byte[] ToArrayExact()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_length == 0)
        {
            return [];
        }

        byte[] result = GC.AllocateUninitializedArray<byte>(_length);
        _buffer.AsSpan(0, _length).CopyTo(result);
        return result;
    }

    private void EnsureCapacity(int additional)
    {
        if (additional <= _buffer.Length - _length)
        {
            return;
        }

        long required = (long)_length + additional;
        long doubled = (long)_buffer.Length * 2L;
        long nextSize = Math.Max(required, doubled);
        if (nextSize > Array.MaxLength)
        {
            if (required > Array.MaxLength)
            {
                throw new InvalidOperationException("PDF output buffer exceeds maximum supported array length.");
            }

            nextSize = required;
        }

        byte[] next = ArrayPool<byte>.Shared.Rent((int)nextSize);
        if (_length > 0)
        {
            _buffer.AsSpan(0, _length).CopyTo(next);
        }

        ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = next;
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            byte[] toReturn = _buffer;
            _buffer = [];
            _length = 0;
            if (toReturn.Length > 0)
            {
                ArrayPool<byte>.Shared.Return(toReturn);
            }
        }

        base.Dispose(disposing);
    }
}
