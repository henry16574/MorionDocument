using System;
using System.Buffers;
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

    public int WrittenCount => _written;

    public ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _written);

    public void Reset()
    {
        _written = 0;
        if (_buffer.Length > MaxRetainedCapacity)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = ArrayPool<byte>.Shared.Rent(DefaultInitialCapacity);
        }
    }

    public void Advance(int count)
    {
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
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);
        int required = Math.Max(1, sizeHint);
        int available = _buffer.Length - _written;
        if (available >= required)
        {
            return;
        }

        long doubled = (long)_buffer.Length * 2L;
        long target = Math.Max(doubled, (long)_written + required);
        if (target > Array.MaxLength)
        {
            target = Math.Max((long)_written + required, Array.MaxLength);
        }

        byte[] next = ArrayPool<byte>.Shared.Rent((int)target);
        if (_written > 0)
        {
            _buffer.AsSpan(0, _written).CopyTo(next);
        }

        ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = next;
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
/// 封裝單一執行緒可跨頁重用的 <see cref="SoftwareGraphicsBackend"/>、<see cref="CommandBuffer"/> 與 PNG 輸出緩衝區。
/// </summary>
internal sealed class GraphicsRenderWorkspace : IDisposable
{
    public SoftwareGraphicsBackend Backend { get; }
    public CommandBuffer Buffer { get; }
    public PooledByteBufferWriter PngWriter { get; }
    public bool IsPooled { get; }
    public bool InUse { get; set; }

    public GraphicsRenderWorkspace(int widthPx, int heightPx, bool isPooled)
    {
        Backend = new SoftwareGraphicsBackend(widthPx, heightPx);
        Buffer = new CommandBuffer(256);
        PngWriter = new PooledByteBufferWriter();
        IsPooled = isPooled;
    }

    public void Prepare(int widthPx, int heightPx)
    {
        Backend.Resize(widthPx, heightPx);
        Buffer.Reset();
        PngWriter.Reset();
    }

    public void ReleaseAfterFrame()
    {
        Buffer.Reset();
        PngWriter.Reset();
        InUse = false;
    }

    public void Dispose()
    {
        PngWriter.Dispose();
        Buffer.Dispose();
        Backend.Dispose();
    }
}

/// <summary>
/// 零裝箱 RAII 租借視圖，確保繪圖工作區於作用域結束時自動重置並歸還。
/// </summary>
internal readonly ref struct WorkspaceLease
{
    private readonly GraphicsRenderWorkspace? _workspace;

    public WorkspaceLease(GraphicsRenderWorkspace workspace)
    {
        _workspace = workspace;
    }

    public SoftwareGraphicsBackend Backend => _workspace!.Backend;
    public CommandBuffer Buffer => _workspace!.Buffer;
    public PooledByteBufferWriter PngWriter => _workspace!.PngWriter;

    public void Dispose()
    {
        if (_workspace is null)
        {
            return;
        }

        if (_workspace.IsPooled)
        {
            _workspace.ReleaseAfterFrame();
        }
        else
        {
            _workspace.Dispose();
        }
    }
}

/// <summary>
/// 管理 PDF 與 SVG 光柵化的執行緒區域工作區快取（附容量上限與重入回退防護），消除每頁數十 MB 的 LOH 重複配置。
/// </summary>
internal static class GraphicsRenderWorkspacePool
{
    private const long MaxSafeCanvasBytes = 256L * 1024 * 1024;
    private const long MaxRetainedPdfCanvasBytes = 36L * 1024 * 1024;
    private const long MaxRetainedSvgCanvasBytes = 4L * 1024 * 1024;

    [ThreadStatic]
    private static GraphicsRenderWorkspace? t_pdfWorkspace;

    [ThreadStatic]
    private static GraphicsRenderWorkspace? t_svgWorkspace;

    public static int ValidateAndComputeByteLength(int widthPx, int heightPx)
    {
        long byteLen = (long)widthPx * heightPx * 4L;
        if (widthPx <= 0 || heightPx <= 0 || byteLen <= 0 || byteLen > MaxSafeCanvasBytes)
        {
            throw new InvalidOperationException($"Rasterized surface dimensions ({widthPx}x{heightPx}) exceed safe pixel buffer bounds.");
        }

        return (int)byteLen;
    }

    public static WorkspaceLease RentPdf(int widthPx, int heightPx)
    {
        int byteLen = ValidateAndComputeByteLength(widthPx, heightPx);
        if (byteLen <= MaxRetainedPdfCanvasBytes)
        {
            GraphicsRenderWorkspace? ws = t_pdfWorkspace;
            if (ws is null)
            {
                ws = new GraphicsRenderWorkspace(widthPx, heightPx, isPooled: true) { InUse = true };
                t_pdfWorkspace = ws;
                return new WorkspaceLease(ws);
            }

            if (!ws.InUse)
            {
                ws.InUse = true;
                try
                {
                    ws.Prepare(widthPx, heightPx);
                    return new WorkspaceLease(ws);
                }
                catch
                {
                    ws.InUse = false;
                    throw;
                }
            }
        }

        return new WorkspaceLease(new GraphicsRenderWorkspace(widthPx, heightPx, isPooled: false));
    }

    public static WorkspaceLease RentSvg(int widthPx, int heightPx)
    {
        int byteLen = ValidateAndComputeByteLength(widthPx, heightPx);
        if (byteLen <= MaxRetainedSvgCanvasBytes)
        {
            GraphicsRenderWorkspace? ws = t_svgWorkspace;
            if (ws is null)
            {
                ws = new GraphicsRenderWorkspace(widthPx, heightPx, isPooled: true) { InUse = true };
                t_svgWorkspace = ws;
                return new WorkspaceLease(ws);
            }

            if (!ws.InUse)
            {
                ws.InUse = true;
                try
                {
                    ws.Prepare(widthPx, heightPx);
                    return new WorkspaceLease(ws);
                }
                catch
                {
                    ws.InUse = false;
                    throw;
                }
            }
        }

        return new WorkspaceLease(new GraphicsRenderWorkspace(widthPx, heightPx, isPooled: false));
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
