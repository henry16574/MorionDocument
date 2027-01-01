using System;
using System.Buffers;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document;

/// <summary>
/// Secure XML and OPC ZIP reading and sanitization helpers preventing XXE, ZipSlip, ZipBomb,
/// and invalid XML 1.0 control characters.
/// </summary>
public static class OoxmlXmlSecurity
{
    /// <summary>Represents the default max characters in document constant or field.</summary>
    public const int DefaultMaxCharactersInDocument = 64 * 1024 * 1024;

    /// <summary>Maximum allowed uncompressed size for a single OPC ZIP entry (64 MiB).</summary>
    public const long DefaultMaxUncompressedEntryBytes = 64L * 1024 * 1024;

    /// <summary>Maximum allowed cumulative uncompressed size across all entries in an OPC archive (256 MiB).</summary>
    public const long DefaultMaxTotalUncompressedBytes = 256L * 1024 * 1024;

    /// <summary>Performs the create secure reader settings operation.</summary>
    public static XmlReaderSettings CreateSecureReaderSettings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        MaxCharactersFromEntities = 1024,
        MaxCharactersInDocument = DefaultMaxCharactersInDocument
    };

    /// <summary>
    /// Normalizes an OPC part path and rejects ZipSlip traversal segments (<c>..</c>), drive prefixes, or NUL bytes.
    /// </summary>
    public static string NormalizeAndValidatePartPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            throw new InvalidDataException("OPC part path cannot be null or empty.");
        }

        // Fast zero-allocation path for standard clean forward-slash OPC paths (e.g. "word/document.xml").
        if (rawPath[0] != '/' && IsCleanForwardSlashPath(rawPath))
        {
            return rawPath;
        }

        return NormalizeAndValidatePartPathSlow(rawPath);
    }

    private static bool IsCleanForwardSlashPath(string path)
    {
        int segStart = 0;
        for (int i = 0; i < path.Length; i++)
        {
            char c = path[i];
            if (c is '\\' or ':' or '\0')
            {
                return false;
            }

            if (c == '/')
            {
                int segLen = i - segStart;
                if ((segLen == 1 && path[segStart] == '.') ||
                    (segLen == 2 && path[segStart] == '.' && path[segStart + 1] == '.'))
                {
                    return false;
                }

                segStart = i + 1;
            }
        }

        int lastSegLen = path.Length - segStart;
        if ((lastSegLen == 1 && path[segStart] == '.') ||
            (lastSegLen == 2 && path[segStart] == '.' && path[segStart + 1] == '.'))
        {
            return false;
        }

        return true;
    }

    private static string NormalizeAndValidatePartPathSlow(string rawPath)
    {
        if (rawPath.Contains('\0'))
        {
            throw new InvalidDataException("OPC part path contains an invalid NUL character.");
        }

        string normalized = rawPath.Replace('\\', '/').TrimStart('/');
        if (normalized.Length == 0)
        {
            return normalized;
        }

        if (normalized.Contains(':'))
        {
            throw new InvalidDataException($"OPC part path '{rawPath}' contains an invalid drive or scheme separator.");
        }

        ReadOnlySpan<char> span = normalized.AsSpan();
        int segStart = 0;
        while (segStart <= span.Length)
        {
            int slash = span[segStart..].IndexOf('/');
            ReadOnlySpan<char> seg = slash < 0 ? span[segStart..] : span.Slice(segStart, slash);
            if (seg.SequenceEqual("..") || seg.SequenceEqual("."))
            {
                throw new InvalidDataException($"OPC part path '{rawPath}' contains a prohibited path traversal segment.");
            }

            if (slash < 0)
            {
                break;
            }

            segStart += slash + 1;
        }

        return normalized;
    }

    /// <summary>
    /// Reads all bytes from <paramref name="stream"/> while enforcing per-entry and cumulative archive decompression limits.
    /// </summary>
    public static byte[] ReadBoundedBytes(
        Stream stream,
        ref long totalReadBytes,
        string partName,
        long maxEntryBytes = DefaultMaxUncompressedEntryBytes,
        long maxTotalBytes = DefaultMaxTotalUncompressedBytes)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long entryBytes = 0;
            int filled = 0;
            int read;
            while (filled < buffer.Length &&
                   (read = stream.Read(buffer, filled, buffer.Length - filled)) > 0)
            {
                filled += read;
                entryBytes += read;
                totalReadBytes += read;
                if (entryBytes > maxEntryBytes)
                {
                    throw new InvalidDataException(
                        $"OPC part '{partName}' exceeds maximum uncompressed entry limit ({maxEntryBytes} bytes).");
                }

                if (totalReadBytes > maxTotalBytes)
                {
                    throw new InvalidDataException(
                        $"OPC archive exceeds maximum cumulative uncompressed size limit ({maxTotalBytes} bytes).");
                }
            }

            if (filled == 0)
            {
                return Array.Empty<byte>();
            }

            if (filled < buffer.Length)
            {
                byte[] exact = GC.AllocateUninitializedArray<byte>(filled);
                buffer.AsSpan(0, filled).CopyTo(exact);
                return exact;
            }

            byte[]? overflow = null;
            try
            {
                overflow = ArrayPool<byte>.Shared.Rent(81920);
                int nextRead = stream.Read(overflow, 0, overflow.Length);
                if (nextRead <= 0)
                {
                    byte[] exact = GC.AllocateUninitializedArray<byte>(filled);
                    buffer.AsSpan(0, filled).CopyTo(exact);
                    return exact;
                }

                entryBytes += nextRead;
                totalReadBytes += nextRead;
                if (entryBytes > maxEntryBytes)
                {
                    throw new InvalidDataException(
                        $"OPC part '{partName}' exceeds maximum uncompressed entry limit ({maxEntryBytes} bytes).");
                }

                if (totalReadBytes > maxTotalBytes)
                {
                    throw new InvalidDataException(
                        $"OPC archive exceeds maximum cumulative uncompressed size limit ({maxTotalBytes} bytes).");
                }

                using var ms = new MemoryStream(filled + overflow.Length);
                ms.Write(buffer, 0, filled);
                ms.Write(overflow, 0, nextRead);
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    entryBytes += read;
                    totalReadBytes += read;
                    if (entryBytes > maxEntryBytes)
                    {
                        throw new InvalidDataException(
                            $"OPC part '{partName}' exceeds maximum uncompressed entry limit ({maxEntryBytes} bytes).");
                    }

                    if (totalReadBytes > maxTotalBytes)
                    {
                        throw new InvalidDataException(
                            $"OPC archive exceeds maximum cumulative uncompressed size limit ({maxTotalBytes} bytes).");
                    }

                    ms.Write(buffer, 0, read);
                }

                return ms.ToArray();
            }
            finally
            {
                if (overflow is not null)
                {
                    ArrayPool<byte>.Shared.Return(overflow);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Loads an <see cref="XDocument"/> directly over a bounded streaming wrapper of <paramref name="stream"/>
    /// to defend against XML ZipBombs and XXE without double-buffering the entire part in memory.
    /// </summary>
    public static XDocument LoadSecureXDocumentBounded(
        Stream stream,
        ref long totalReadBytes,
        string partName,
        long maxEntryBytes = DefaultMaxUncompressedEntryBytes,
        long maxTotalBytes = DefaultMaxTotalUncompressedBytes)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var bounded = new BoundedReadStream(stream, totalReadBytes, partName, maxEntryBytes, maxTotalBytes);
        try
        {
            return LoadSecureXDocument(bounded);
        }
        finally
        {
            totalReadBytes = bounded.TotalReadBytes;
        }
    }

    private sealed class BoundedReadStream(
        Stream inner,
        long initialTotalBytes,
        string partName,
        long maxEntryBytes,
        long maxTotalBytes) : Stream
    {
        private long _entryBytes;
        private long _totalBytes = initialTotalBytes;

        public long TotalReadBytes => _totalBytes;
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = inner.Read(buffer, offset, count);
            Account(read);
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            int read = inner.Read(buffer);
            Account(read);
            return read;
        }

        private void Account(int read)
        {
            if (read <= 0)
            {
                return;
            }

            _entryBytes += read;
            _totalBytes += read;
            if (_entryBytes > maxEntryBytes)
            {
                throw new InvalidDataException(
                    $"OPC part '{partName}' exceeds maximum uncompressed entry limit ({maxEntryBytes} bytes).");
            }

            if (_totalBytes > maxTotalBytes)
            {
                throw new InvalidDataException(
                    $"OPC archive exceeds maximum cumulative uncompressed size limit ({maxTotalBytes} bytes).");
            }
        }
    }

    /// <summary>Performs the load secure x document operation.</summary>
    public static XDocument LoadSecureXDocument(Stream stream)
    {
        using var reader = XmlReader.Create(stream, CreateSecureReaderSettings());
        return XDocument.Load(reader, LoadOptions.None);
    }

    /// <summary>Performs the parse secure x document operation.</summary>
    public static XDocument ParseSecureXDocument(string xml)
    {
        using var sr = new StringReader(xml);
        using var reader = XmlReader.Create(sr, CreateSecureReaderSettings());
        return XDocument.Load(reader, LoadOptions.None);
    }

    /// <summary>
    /// Removes characters forbidden by XML 1.0 specification (control chars except TAB, LF, CR, and U+FFFE/U+FFFF).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string StripInvalidXmlChars(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if ((uint)(c - 0x20) <= (0xD7FF - 0x20) || c is '\n' or '\r' or '\t')
            {
                continue;
            }

            if (c >= 0xE000 && c <= 0xFFFD)
            {
                continue;
            }

            if (char.IsHighSurrogate(c) && i + 1 < input.Length && char.IsLowSurrogate(input[i + 1]))
            {
                i++;
                continue;
            }

            return StripInvalidXmlCharsSlow(input, i);
        }

        return input;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string StripInvalidXmlCharsSlow(string input, int firstInvalidIndex)
    {
        var sb = new StringBuilder(input.Length);
        sb.Append(input, 0, firstInvalidIndex);

        for (int i = firstInvalidIndex + 1; i < input.Length; i++)
        {
            char c = input[i];
            if ((uint)(c - 0x20) <= (0xD7FF - 0x20) || c is '\n' or '\r' or '\t' || (c >= 0xE000 && c <= 0xFFFD))
            {
                sb.Append(c);
                continue;
            }

            if (char.IsHighSurrogate(c) && i + 1 < input.Length && char.IsLowSurrogate(input[i + 1]))
            {
                sb.Append(c).Append(input[i + 1]);
                i++;
            }
        }

        return sb.ToString();
    }
}
