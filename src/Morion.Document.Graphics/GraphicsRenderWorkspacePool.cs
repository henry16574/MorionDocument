using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading;
using Morion.Document.Media;
using Morion.Graphics.Drawing;
using Morion.Graphics.Surface;

namespace Morion.Document.Graphics;

/// <summary>
/// 基於 <see cref="ArrayPool{T}"/> 的可重用位元組緩衝寫入器，消除 PNG 編碼過程中 <see cref="ArrayBufferWriter{T}"/> 的重複堆積陣列配置。
/// </summary>
internal sealed class PooledByteBufferWriter : IBufferWriter<byte>, IDisposable
{
    private const int DefaultInitialCapacity = 64 * 1024;
    private const int MaxRetainedCapacity = 2 * 1024 * 1024;

    private byte[] _buffer;
    private int _written;
    private bool _disposed;

    public PooledByteBufferWriter(int initialCapacity = DefaultInitialCapacity)
    {
        _buffer = ArrayPool<byte>.Shared.Rent(Math.Max(4096, initialCapacity));
    }

    public int WrittenCount
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _written;
        }
    }

    public ReadOnlySpan<byte> WrittenSpan
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _buffer.AsSpan(0, _written);
        }
    }

    public void Reset()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _written = 0;
        if (_buffer.Length > MaxRetainedCapacity)
        {
            byte[] oversized = _buffer;
            _buffer = [];
            ArrayPool<byte>.Shared.Return(oversized);
            _buffer = ArrayPool<byte>.Shared.Rent(DefaultInitialCapacity);
        }
    }

    public void Advance(int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (_written > _buffer.Length - count)
        {
            throw new InvalidOperationException("Cannot advance past the end of the rented buffer.");
        }

        _written += count;
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        EnsureCapacity(sizeHint);
        return _buffer.AsMemory(_written);
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        EnsureCapacity(sizeHint);
        return _buffer.AsSpan(_written);
    }

    public byte[] ToArray()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_written == 0)
        {
            return [];
        }

        byte[] copy = GC.AllocateUninitializedArray<byte>(_written);
        _buffer.AsSpan(0, _written).CopyTo(copy);
        return copy;
    }

    private void EnsureCapacity(int sizeHint)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);
        int required = Math.Max(1, sizeHint);
        int available = _buffer.Length - _written;
        if (available >= required)
        {
            return;
        }

        long needed = (long)_written + required;
        if (needed > Array.MaxLength)
        {
            throw new InvalidOperationException($"Requested buffer size ({needed}) exceeds maximum array length ({Array.MaxLength}).");
        }

        long doubled = (long)_buffer.Length * 2L;
        int target = (int)Math.Min(Math.Max(doubled, needed), Array.MaxLength);
        byte[] next = ArrayPool<byte>.Shared.Rent(target);
        if (_written > 0)
        {
            _buffer.AsSpan(0, _written).CopyTo(next);
        }

        byte[] previous = _buffer;
        _buffer = next;
        if (previous.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(previous);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        byte[] toReturn = _buffer;
        _buffer = [];
        _written = 0;
        if (toReturn.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(toReturn);
        }
    }
}

/// <summary>
/// 封裝可跨頁重用的 <see cref="SoftwareGraphicsBackend"/>、<see cref="CommandBuffer"/> 與 PNG 輸出緩衝區。
/// </summary>
internal sealed class GraphicsRenderWorkspace : IDisposable
{
    private uint _nextLeaseVersion = 1;
    private uint _activeLeaseVersion = 1;
    private bool _disposed;

    public SoftwareGraphicsBackend Backend { get; }
    public CommandBuffer Buffer { get; }
    public PooledByteBufferWriter PngWriter { get; }
    public bool IsPooled { get; }
    public bool IsFaulted { get; set; }
    public long CanvasBytes { get; private set; }
    public int WidthPx => Backend.Width;
    public int HeightPx => Backend.Height;
    internal bool IsDisposed => Volatile.Read(ref _disposed);
    internal bool IsInPool { get; set; }
    internal uint ActiveLeaseVersion => Volatile.Read(ref _activeLeaseVersion);

    public GraphicsRenderWorkspace(int widthPx, int heightPx, bool isPooled)
    {
        int byteLen = GraphicsRenderWorkspacePool.ValidateAndComputeByteLength(widthPx, heightPx);
        SoftwareGraphicsBackend? backend = null;
        CommandBuffer? buffer = null;
        PooledByteBufferWriter? pngWriter = null;
        try
        {
            backend = new SoftwareGraphicsBackend(widthPx, heightPx);
            buffer = new CommandBuffer(256);
            pngWriter = new PooledByteBufferWriter();
        }
        catch
        {
            pngWriter?.Dispose();
            buffer?.Dispose();
            backend?.Dispose();
            throw;
        }

        Backend = backend;
        Buffer = buffer;
        PngWriter = pngWriter;
        IsPooled = isPooled;
        CanvasBytes = byteLen;
    }

    internal uint MarkCheckedOut()
    {
        uint next = unchecked(++_nextLeaseVersion);
        if (next == 0)
        {
            next = 1;
            _nextLeaseVersion = 1;
        }

        Volatile.Write(ref _activeLeaseVersion, next);
        return next;
    }

    internal bool TryReleaseCheckout(uint leaseVersion) =>
        leaseVersion != 0 && Interlocked.CompareExchange(ref _activeLeaseVersion, 0u, leaseVersion) == leaseVersion;

    public void Prepare(int widthPx, int heightPx)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int byteLen = GraphicsRenderWorkspacePool.ValidateAndComputeByteLength(widthPx, heightPx);
        if (Backend.Width != widthPx || Backend.Height != heightPx)
        {
            Backend.Resize(widthPx, heightPx);
            CanvasBytes = byteLen;
        }

        Buffer.Reset();
        PngWriter.Reset();
    }

    public void ReleaseAfterFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Buffer.Reset();
        PngWriter.Reset();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Volatile.Write(ref _activeLeaseVersion, 0u);
        try
        {
            PngWriter.Dispose();
        }
        finally
        {
            try
            {
                Buffer.Dispose();
            }
            finally
            {
                Backend.Dispose();
            }
        }
    }
}

/// <summary>
/// 零裝箱 RAII 租借視圖，確保繪圖工作區於作用域結束時自動重置並歸還至有界共用池或釋放。
/// </summary>
internal readonly ref struct WorkspaceLease
{
    private readonly GraphicsRenderWorkspace? _workspace;
    private readonly BoundedWorkspacePool? _ownerPool;
    private readonly uint _leaseVersion;

    public WorkspaceLease(GraphicsRenderWorkspace workspace, BoundedWorkspacePool? ownerPool, uint leaseVersion)
    {
        _workspace = workspace;
        _ownerPool = ownerPool;
        _leaseVersion = leaseVersion;
    }

    public SoftwareGraphicsBackend Backend => _workspace!.Backend;
    public CommandBuffer Buffer => _workspace!.Buffer;
    public PooledByteBufferWriter PngWriter => _workspace!.PngWriter;
    internal GraphicsRenderWorkspace? Workspace => _workspace;

    public void MarkFaulted()
    {
        if (_workspace is not null)
        {
            _workspace.IsFaulted = true;
        }
    }

    public void Dispose()
    {
        if (_workspace is null || !_workspace.TryReleaseCheckout(_leaseVersion))
        {
            return;
        }

        if (_ownerPool is not null && !_workspace.IsFaulted && !_workspace.IsDisposed)
        {
            _ownerPool.Return(_workspace);
        }
        else
        {
            _workspace.Dispose();
        }
    }
}

/// <summary>
/// 具數量與總畫布位元組上限之執行緒安全工作區共用池（以 <see cref="Lock"/> 保護），
/// 取代無回收 <see cref="ThreadStaticAttribute"/> 快取以避免高併發伺服器長期常駐數百 MB。
/// </summary>
internal sealed class BoundedWorkspacePool
{
    private readonly Lock _lock = new();
    private readonly GraphicsRenderWorkspace?[] _slots;
    private readonly long _maxSingleCanvasBytes;
    private readonly long _maxTotalCanvasBytes;
    private int _count;
    private long _totalCanvasBytes;

    public BoundedWorkspacePool(int maxCount, long maxSingleCanvasBytes, long maxTotalCanvasBytes)
    {
        _slots = new GraphicsRenderWorkspace?[Math.Max(1, maxCount)];
        _maxSingleCanvasBytes = maxSingleCanvasBytes;
        _maxTotalCanvasBytes = maxTotalCanvasBytes;
    }

    public int MaxCount => _slots.Length;
    public long MaxTotalCanvasBytes => _maxTotalCanvasBytes;

    public int RetainedCount
    {
        get
        {
            lock (_lock)
            {
                return _count;
            }
        }
    }

    public long RetainedCanvasBytes
    {
        get
        {
            lock (_lock)
            {
                return _totalCanvasBytes;
            }
        }
    }

    public WorkspaceLease Rent(int widthPx, int heightPx)
    {
        int byteLen = GraphicsRenderWorkspacePool.ValidateAndComputeByteLength(widthPx, heightPx);
        if (byteLen > _maxSingleCanvasBytes)
        {
            var unpooled = new GraphicsRenderWorkspace(widthPx, heightPx, isPooled: false);
            return new WorkspaceLease(unpooled, ownerPool: null, unpooled.ActiveLeaseVersion);
        }

        GraphicsRenderWorkspace? ws = null;
        uint leaseVersion = 0;
        lock (_lock)
        {
            if (_count > 0)
            {
                int matchIdx = -1;
                for (int i = _count - 1; i >= 0; i--)
                {
                    GraphicsRenderWorkspace candidate = _slots[i]!;
                    if (candidate.WidthPx == widthPx && candidate.HeightPx == heightPx)
                    {
                        matchIdx = i;
                        break;
                    }
                }

                if (matchIdx >= 0)
                {
                    ws = _slots[matchIdx]!;
                    int lastIdx = --_count;
                    _slots[matchIdx] = _slots[lastIdx];
                    _slots[lastIdx] = null;
                }
                else
                {
                    int lastIdx = --_count;
                    ws = _slots[lastIdx]!;
                    _slots[lastIdx] = null;
                }

                _totalCanvasBytes -= ws.CanvasBytes;
                ws.IsInPool = false;
                leaseVersion = ws.MarkCheckedOut();
            }
        }

        if (ws is null)
        {
            var created = new GraphicsRenderWorkspace(widthPx, heightPx, isPooled: true);
            return new WorkspaceLease(created, ownerPool: this, created.ActiveLeaseVersion);
        }

        try
        {
            ws.Prepare(widthPx, heightPx);
            return new WorkspaceLease(ws, ownerPool: this, leaseVersion);
        }
        catch
        {
            ws.IsFaulted = true;
            ws.Dispose();
            throw;
        }
    }

    public void Return(GraphicsRenderWorkspace ws)
    {
        if (ws.IsDisposed || ws.IsFaulted || !ws.IsPooled || ws.CanvasBytes > _maxSingleCanvasBytes)
        {
            ws.Dispose();
            return;
        }

        try
        {
            ws.ReleaseAfterFrame();
        }
        catch
        {
            ws.IsFaulted = true;
            ws.Dispose();
            throw;
        }

        bool retained = false;
        lock (_lock)
        {
            if (ws.IsInPool)
            {
                return;
            }

            if (_count < _slots.Length && _totalCanvasBytes + ws.CanvasBytes <= _maxTotalCanvasBytes)
            {
                ws.IsInPool = true;
                _slots[_count++] = ws;
                _totalCanvasBytes += ws.CanvasBytes;
                retained = true;
            }
        }

        if (!retained)
        {
            ws.Dispose();
        }
    }

    public void TrimAll()
    {
        List<GraphicsRenderWorkspace>? toDispose = null;
        lock (_lock)
        {
            if (_count == 0)
            {
                return;
            }

            toDispose = new List<GraphicsRenderWorkspace>(_count);
            for (int i = 0; i < _count; i++)
            {
                if (_slots[i] is { } ws)
                {
                    ws.IsInPool = false;
                    toDispose.Add(ws);
                    _slots[i] = null;
                }
            }

            _count = 0;
            _totalCanvasBytes = 0;
        }

        for (int i = 0; i < toDispose.Count; i++)
        {
            toDispose[i].Dispose();
        }
    }
}

/// <summary>
/// 管理 PDF 與 SVG 光柵化的有界共用工作區池（附單體／總量上限與即時回收 API），避免高併發常駐數百 MB LOH 緩衝區。
/// </summary>
internal static class GraphicsRenderWorkspacePool
{
    private const long MaxSafeCanvasBytes = 256L * 1024 * 1024;
    private const long MaxRetainedPdfCanvasBytes = 36L * 1024 * 1024;
    private const long MaxRetainedSvgCanvasBytes = 4L * 1024 * 1024;

    private static readonly int PoolMaxSlots = Math.Clamp(Environment.ProcessorCount, 2, 16);

    internal static readonly BoundedWorkspacePool PdfPool = new(
        maxCount: PoolMaxSlots,
        maxSingleCanvasBytes: MaxRetainedPdfCanvasBytes,
        maxTotalCanvasBytes: Math.Max(160L * 1024 * 1024, (long)PoolMaxSlots * 10L * 1024 * 1024));

    internal static readonly BoundedWorkspacePool SvgPool = new(
        maxCount: PoolMaxSlots,
        maxSingleCanvasBytes: MaxRetainedSvgCanvasBytes,
        maxTotalCanvasBytes: 32L * 1024 * 1024);

    public static int RetainedPdfCount => PdfPool.RetainedCount;
    public static long RetainedPdfCanvasBytes => PdfPool.RetainedCanvasBytes;
    public static int RetainedSvgCount => SvgPool.RetainedCount;
    public static long RetainedSvgCanvasBytes => SvgPool.RetainedCanvasBytes;

    public static int ValidateAndComputeByteLength(int widthPx, int heightPx)
    {
        long byteLen = (long)widthPx * heightPx * 4L;
        if (widthPx <= 0 || heightPx <= 0 || byteLen <= 0 || byteLen > MaxSafeCanvasBytes)
        {
            throw new InvalidOperationException($"Rasterized surface dimensions ({widthPx}x{heightPx}) exceed safe pixel buffer bounds.");
        }

        return (int)byteLen;
    }

    public static WorkspaceLease RentPdf(int widthPx, int heightPx) => PdfPool.Rent(widthPx, heightPx);

    public static WorkspaceLease RentSvg(int widthPx, int heightPx) => SvgPool.Rent(widthPx, heightPx);

    public static void TrimAll()
    {
        PdfPool.TrimAll();
        SvgPool.TrimAll();
    }
}

/// <summary>
/// 零配置 UTF-8 SVG 前置標記驗證與無實體 <c>&lt;!DOCTYPE svg ...&gt;</c> 剝離工具，兼顧 XXE 防禦與 W3C SVG 1.1 相容性。
/// </summary>
internal static class SvgSpanSanitizer
{
    private static readonly SearchValues<byte> AsciiWhitespace = SearchValues.Create(" \t\r\n"u8);

    public static bool TryExtractSafeSvgMarkupSpan(ReadOnlySpan<byte> svgBytes, out ReadOnlySpan<byte> cleanSvgUtf8)
    {
        cleanSvgUtf8 = default;
        if (svgBytes.IsEmpty || svgBytes.Length > 16 * 1024 * 1024)
        {
            return false;
        }

        if (!SvgMediaHelper.IsSvg(svgBytes) || ContainsDtdEntityDeclaration(svgBytes))
        {
            return false;
        }

        ReadOnlySpan<byte> span = svgBytes.Length >= 3 && svgBytes[0] == 0xEF && svgBytes[1] == 0xBB && svgBytes[2] == 0xBF
            ? svgBytes[3..]
            : svgBytes;

        int pos = 0;
        while (pos < span.Length)
        {
            int relNonWs = span[pos..].IndexOfAnyExcept(AsciiWhitespace);
            if (relNonWs < 0)
            {
                return false;
            }

            pos += relNonWs;
            if (span[pos] != (byte)'<')
            {
                return false;
            }

            if (pos + 1 < span.Length && span[pos + 1] == (byte)'?')
            {
                int endPi = span[pos..].IndexOf("?>"u8);
                if (endPi < 0)
                {
                    return false;
                }

                pos += endPi + 2;
                continue;
            }

            if (pos + 3 < span.Length && span.Slice(pos, 4).SequenceEqual("<!--"u8))
            {
                int endComment = span[pos..].IndexOf("-->"u8);
                if (endComment < 0)
                {
                    return false;
                }

                pos += endComment + 3;
                continue;
            }

            if (pos + 2 < span.Length && span[pos + 1] == (byte)'!')
            {
                int endDecl = FindDeclarationEnd(span[pos..]);
                if (endDecl < 0)
                {
                    return false;
                }

                pos += endDecl + 1;
                continue;
            }

            cleanSvgUtf8 = span[pos..];
            return true;
        }

        return false;
    }

    private static bool ContainsDtdEntityDeclaration(ReadOnlySpan<byte> data)
    {
        int offset = 0;
        while (offset + 8 <= data.Length)
        {
            int bangIdx = data[offset..].IndexOf("<!"u8);
            if (bangIdx < 0)
            {
                return false;
            }

            int i = offset + bangIdx;
            if (i + 8 <= data.Length &&
                (data[i + 2] is (byte)'E' or (byte)'e') &&
                (data[i + 3] is (byte)'N' or (byte)'n') &&
                (data[i + 4] is (byte)'T' or (byte)'t') &&
                (data[i + 5] is (byte)'I' or (byte)'i') &&
                (data[i + 6] is (byte)'T' or (byte)'t') &&
                (data[i + 7] is (byte)'Y' or (byte)'y'))
            {
                return true;
            }

            offset = i + 2;
        }

        return false;
    }

    private static int FindDeclarationEnd(ReadOnlySpan<byte> slice)
    {
        int bracketDepth = 0;
        byte quote = 0;
        for (int i = 2; i < slice.Length; i++)
        {
            byte b = slice[i];
            if (quote != 0)
            {
                if (b == quote)
                {
                    quote = 0;
                }

                continue;
            }

            if (b is (byte)'"' or (byte)'\'')
            {
                quote = b;
            }
            else if (b == (byte)'[')
            {
                bracketDepth++;
            }
            else if (b == (byte)']' && bracketDepth > 0)
            {
                bracketDepth--;
            }
            else if (b == (byte)'>' && bracketDepth == 0)
            {
                return i;
            }
        }

        return -1;
    }
}
