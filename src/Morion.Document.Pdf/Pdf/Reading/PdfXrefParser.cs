using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Pdf;

internal enum PdfXrefEntryKind { Free = 0, Uncompressed = 1, Compressed = 2 }

internal readonly record struct PdfXrefEntry(
    PdfXrefEntryKind Kind,
    long OffsetOrStreamObjNum,
    int GenOrIndex);

/// <summary>
/// Full ISO 32000-1/2 cross-reference and indirect object resolver supporting classic ASCII xref tables,
/// incremental /Prev chains, hybrid /XRefStm, PDF 1.5–2.0 /Type /XRef streams, /Type /ObjStm compressed
/// object streams, and brute-force recovery fallback for minimal/xref-less PDFs.
/// </summary>
internal sealed class PdfXrefParser
{
    private const int MaxCachedDecodedStreamBytes = 256 * 1024;
    private readonly byte[] _data;
    private readonly Dictionary<int, PdfXrefEntry> _entries = [];
    private readonly Dictionary<int, PdfObject> _objectCache = [];
    private readonly Dictionary<int, Dictionary<int, PdfObject>> _objStmCache = [];
    private readonly Dictionary<int, byte[]> _decodedStreamCache = [];
    private readonly HashSet<int> _resolving = [];

    private Func<byte[], int, int, byte[]>? _stringDecryptor;
    private Func<PdfStream, byte[]>? _streamDecryptor;
    private int _encryptObjNum = -1;

    public PdfXrefParser(byte[] data)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        Trailer = PdfDict.Empty;
        PdfVersion = ParseHeaderVersion(data);
        HasEofMarker = CheckEofMarker(data);
        ParseAllXrefSections();
    }

    public string PdfVersion { get; }
    public bool HasValidXref { get; private set; }
    public bool HasEofMarker { get; }
    public bool UsesXrefStream { get; private set; }
    public long LastXrefOffset { get; private set; } = -1;
    public PdfDict Trailer { get; private set; }
    public int MaxObjectId { get; private set; }
    public IReadOnlyCollection<int> KnownObjectNumbers => _entries.Keys;

    public long? GetObjectByteOffset(int objNum) => GetObjectByteOffset(objNum, depth: 0);

    private long? GetObjectByteOffset(int objNum, int depth)
    {
        if (depth > 8 || !_entries.TryGetValue(objNum, out PdfXrefEntry entry) || entry.Kind == PdfXrefEntryKind.Free)
            return null;
        return entry.Kind == PdfXrefEntryKind.Uncompressed
            ? entry.OffsetOrStreamObjNum
            : GetObjectByteOffset((int)entry.OffsetOrStreamObjNum, depth + 1);
    }

    public int ActiveObjectCount
    {
        get
        {
            int count = 0;
            foreach (PdfXrefEntry e in _entries.Values)
                if (e.Kind != PdfXrefEntryKind.Free) count++;
            return count;
        }
    }

    public void ConfigureDecryption(
        int encryptObjNum,
        Func<byte[], int, int, byte[]> stringDecryptor,
        Func<PdfStream, byte[]> streamDecryptor)
    {
        _encryptObjNum = encryptObjNum;
        _stringDecryptor = stringDecryptor;
        _streamDecryptor = streamDecryptor;
        // Clear cached objects parsed before decryption was configured (except /Encrypt itself)
        _objectCache.Clear();
        _objStmCache.Clear();
        _decodedStreamCache.Clear();
    }

    public PdfObject? ResolveObject(int objNum)
    {
        if (objNum <= 0) return null;
        if (_objectCache.TryGetValue(objNum, out PdfObject? cached))
            return cached;

        if (!_entries.TryGetValue(objNum, out PdfXrefEntry entry) || entry.Kind == PdfXrefEntryKind.Free)
            return null;

        if (!_resolving.Add(objNum))
            return null;

        try
        {
            PdfObject? parsed = entry.Kind == PdfXrefEntryKind.Uncompressed
                ? ParseUncompressedObject(objNum, entry.OffsetOrStreamObjNum)
                : ParseCompressedObject(objNum, (int)entry.OffsetOrStreamObjNum, entry.GenOrIndex);

            if (parsed is not null)
                _objectCache[objNum] = parsed;
            return parsed;
        }
        finally
        {
            _resolving.Remove(objNum);
        }
    }

    public PdfObject? Resolve(PdfObject? obj)
    {
        int guard = 0;
        while (obj is PdfIndirectRef iref && guard++ < 16)
            obj = ResolveObject(iref.ObjectNumber);
        return obj;
    }

    public byte[] GetStreamBytes(PdfStream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        int objNum = stream.ObjectNumber;
        if (objNum > 0 && _decodedStreamCache.TryGetValue(objNum, out byte[]? cached))
            return cached;

        byte[] raw = stream.RawData;
        if (_streamDecryptor is not null && objNum != _encryptObjNum)
        {
            string? typeName = stream.Dict.GetName("Type");
            if (!string.Equals(typeName, "XRef", StringComparison.Ordinal))
                raw = _streamDecryptor(stream);
        }

        byte[] decoded = PdfStreamFilters.Decode(raw, stream.Dict, Resolve);
        if (objNum > 0 &&
            decoded.Length <= MaxCachedDecodedStreamBytes &&
            !string.Equals(stream.Dict.GetName("Subtype"), "Image", StringComparison.Ordinal))
        {
            _decodedStreamCache[objNum] = decoded;
        }

        return decoded;
    }

    private PdfObject? ParseUncompressedObject(int expectedObjNum, long offset)
    {
        if (offset < 0 || offset >= _data.Length) return null;
        var tok = new PdfTokenizer(_data, (int)offset);
        Func<byte[], int, int, byte[]>? strDec = expectedObjNum == _encryptObjNum ? null : _stringDecryptor;
        PdfIndirectObject? ind = tok.ReadIndirectObject(ResolveObject, strDec);
        return ind?.Value;
    }

    private PdfObject? ParseCompressedObject(int targetObjNum, int objStmNum, int indexInStream)
    {
        if (!_objStmCache.TryGetValue(objStmNum, out Dictionary<int, PdfObject>? stmMap))
        {
            stmMap = LoadObjectStream(objStmNum);
            _objStmCache[objStmNum] = stmMap;
        }

        if (stmMap.TryGetValue(targetObjNum, out PdfObject? found))
            return found;

        // Fallback lookup by ordinal if object number mismatched
        if (stmMap.TryGetValue(-(indexInStream + 1), out PdfObject? byIdx))
            return byIdx;

        return null;
    }

    private Dictionary<int, PdfObject> LoadObjectStream(int objStmNum)
    {
        var result = new Dictionary<int, PdfObject>();
        if (ResolveObject(objStmNum) is not PdfStream stm) return result;

        int n = stm.Dict.GetInt("N") ?? 0;
        int first = stm.Dict.GetInt("First") ?? 0;
        if (n <= 0 || first < 0) return result;

        byte[] decoded = GetStreamBytes(stm);
        if (first > decoded.Length) return result;

        var headerTok = new PdfTokenizer(decoded, 0);
        int boundedCapacity = Math.Min(n, Math.Max(0, first / 4));
        var pairs = new List<(int ObjNum, int RelOffset)>(boundedCapacity);
        for (int i = 0; i < n && headerTok.Position < first; i++)
        {
            if (headerTok.ReadObject() is not PdfNumber numObj ||
                headerTok.Position >= first ||
                headerTok.ReadObject() is not PdfNumber offObj)
                break;
            pairs.Add((numObj.AsInt, offObj.AsInt));
        }

        for (int i = 0; i < pairs.Count; i++)
        {
            int pos = first + pairs[i].RelOffset;
            if (pos < 0 || pos >= decoded.Length) continue;
            var objTok = new PdfTokenizer(decoded, pos);
            PdfObject? val = objTok.ReadObject(ResolveObject, pairs[i].ObjNum, 0, stringDecryptor: null);
            if (val is not null)
            {
                result[pairs[i].ObjNum] = val;
                result[-(i + 1)] = val;
            }
        }

        return result;
    }

    private void ParseAllXrefSections()
    {
        long startXref = FindLastStartXrefOffset(_data);
        if (startXref >= 0 && startXref < _data.Length)
        {
            LastXrefOffset = startXref;
            var visited = new HashSet<long>();
            long currentOffset = startXref;
            bool isHead = true;

            while (currentOffset >= 0 && currentOffset < _data.Length && visited.Add(currentOffset))
            {
                PdfDict? sectionTrailer = ParseSingleXrefSection(currentOffset, isHead, out bool wasXrefStream);
                if (sectionTrailer is null) break;

                if (isHead)
                {
                    Trailer = sectionTrailer;
                    UsesXrefStream = wasXrefStream;
                    HasValidXref = true;
                    isHead = false;
                }
                else
                {
                    MergeMissingTrailerKeys(sectionTrailer);
                }

                // Hybrid-reference PDF 1.5+: classic table with /XRefStm pointing to compressed objects
                long? xrefStm = sectionTrailer.GetLong("XRefStm");
                if (xrefStm is >= 0 && xrefStm < _data.Length && visited.Add(xrefStm.Value))
                    ParseSingleXrefSection(xrefStm.Value, isHead: false, out _);

                long? prev = sectionTrailer.GetLong("Prev");
                currentOffset = prev ?? -1;
            }
        }

        if (!HasValidXref || _entries.Count == 0)
            ScanFallbackObjects();

        foreach (int id in _entries.Keys)
            if (id > MaxObjectId) MaxObjectId = id;
    }

    private PdfDict? ParseSingleXrefSection(long offset, bool isHead, out bool wasXrefStream)
    {
        wasXrefStream = false;
        var tok = new PdfTokenizer(_data, (int)offset);
        tok.SkipWhitespaceAndComments();
        if (tok.IsAtEnd) return null;

        int saved = tok.Position;
        string? kw = tok.ReadKeyword();
        if (string.Equals(kw, "xref", StringComparison.Ordinal))
            return ParseClassicXrefTable(tok);

        tok.Position = saved;
        PdfIndirectObject? ind = tok.ReadIndirectObject(resolveRef: null, stringDecryptor: null);
        if (ind?.Value is PdfStream stm && string.Equals(stm.Dict.GetName("Type"), "XRef", StringComparison.Ordinal))
        {
            if (!ParseXrefStreamEntries(stm))
                return null;
            wasXrefStream = true;
            if (!_entries.ContainsKey(ind.Value.ObjectNumber))
                _entries[ind.Value.ObjectNumber] = new PdfXrefEntry(PdfXrefEntryKind.Uncompressed, offset, ind.Value.GenerationNumber);
            return stm.Dict;
        }

        return null;
    }

    private PdfDict? ParseClassicXrefTable(PdfTokenizer tok)
    {
        while (!tok.IsAtEnd)
        {
            tok.SkipWhitespaceAndComments();
            int saved = tok.Position;
            string? token = tok.ReadKeyword();
            if (token is null) break;
            if (string.Equals(token, "trailer", StringComparison.Ordinal))
                return tok.ReadObject() as PdfDict;

            if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int firstObj))
            {
                tok.Position = saved;
                break;
            }

            string? countTok = tok.ReadKeyword();
            if (countTok is null || !int.TryParse(countTok, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
                break;

            for (int i = 0; i < count; i++)
            {
                string? offStr = tok.ReadKeyword();
                string? genStr = tok.ReadKeyword();
                string? flag = tok.ReadKeyword();
                if (offStr is null || genStr is null || flag is null) break;

                int objId = firstObj + i;
                if (_entries.ContainsKey(objId)) continue; // Newer incremental section wins

                if (flag == "f")
                {
                    _entries[objId] = new PdfXrefEntry(PdfXrefEntryKind.Free, 0, 65535);
                }
                else if (flag == "n" &&
                         long.TryParse(offStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out long off) &&
                         int.TryParse(genStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int gen))
                {
                    _entries[objId] = new PdfXrefEntry(PdfXrefEntryKind.Uncompressed, off, gen);
                }
            }
        }

        return null;
    }

    private bool ParseXrefStreamEntries(PdfStream xrefStream)
    {
        PdfArray? wArr = xrefStream.Dict.GetArray("W");
        if (wArr is null || wArr.Count < 3) return false;

        int w0 = (wArr[0] as PdfNumber)?.AsInt ?? 0;
        int w1 = (wArr[1] as PdfNumber)?.AsInt ?? 0;
        int w2 = (wArr[2] as PdfNumber)?.AsInt ?? 0;
        if (w0 < 0 || w1 < 0 || w2 < 0 || w0 > 8 || w1 > 8 || w2 > 8) return false;
        int entryWidth = w0 + w1 + w2;
        if (entryWidth <= 0) return false;

        int size = xrefStream.Dict.GetInt("Size") ?? 0;
        var ranges = new List<(int Start, int Count)>();
        PdfArray? idxArr = xrefStream.Dict.GetArray("Index");
        if (idxArr is not null && idxArr.Count >= 2)
        {
            for (int i = 0; i + 1 < idxArr.Count; i += 2)
            {
                int s = (idxArr[i] as PdfNumber)?.AsInt ?? 0;
                int c = (idxArr[i + 1] as PdfNumber)?.AsInt ?? 0;
                if (s >= 0 && c > 0) ranges.Add((s, c));
            }
        }
        else if (size > 0)
        {
            ranges.Add((0, size));
        }

        if (ranges.Count == 0) return false;

        byte[] decoded = PdfStreamFilters.Decode(xrefStream.RawData, xrefStream.Dict, Resolve);
        int pos = 0;
        int parsedCount = 0;
        foreach ((int start, int count) in ranges)
        {
            for (int i = 0; i < count && pos + entryWidth <= decoded.Length; i++)
            {
                long type = w0 == 0 ? 1 : ReadBigEndianField(decoded, pos, w0);
                long f1 = ReadBigEndianField(decoded, pos + w0, w1);
                long f2 = ReadBigEndianField(decoded, pos + w0 + w1, w2);
                pos += entryWidth;
                parsedCount++;

                int objId = start + i;
                if (_entries.ContainsKey(objId)) continue; // Newer incremental section wins

                _entries[objId] = type switch
                {
                    0 => new PdfXrefEntry(PdfXrefEntryKind.Free, f1, (int)f2),
                    1 => new PdfXrefEntry(PdfXrefEntryKind.Uncompressed, f1, (int)f2),
                    2 => new PdfXrefEntry(PdfXrefEntryKind.Compressed, f1, (int)f2),
                    _ => new PdfXrefEntry(PdfXrefEntryKind.Free, 0, 0)
                };
            }
        }

        return parsedCount > 0;
    }

    private void MergeMissingTrailerKeys(PdfDict olderTrailer)
    {
        var merged = new Dictionary<string, PdfObject>(Trailer.Entries, StringComparer.Ordinal);
        foreach (KeyValuePair<string, PdfObject> kvp in olderTrailer.Entries)
        {
            if (kvp.Key is "Prev" or "XRefStm") continue;
            merged.TryAdd(kvp.Key, kvp.Value);
        }
        Trailer = new PdfDict(merged);
    }

    private void ScanFallbackObjects()
    {
        int i = 0;
        while (i < _data.Length)
        {
            int objIdx = PdfTokenizer.IndexOfBytes(_data, " obj"u8, i);
            if (objIdx < 0) break;

            int lineStart = objIdx;
            while (lineStart > 0 && _data[lineStart - 1] is not (byte)'\n' and not (byte)'\r')
                lineStart--;

            string prefix = Encoding.Latin1.GetString(_data, lineStart, objIdx - lineStart).Trim();
            string[] parts = prefix.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 &&
                int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int objNum) &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int genNum) &&
                objNum > 0 && genNum >= 0)
            {
                int objStart = lineStart;
                while (objStart < objIdx && PdfTokenizer.IsWhitespace(_data[objStart])) objStart++;
                _entries[objNum] = new PdfXrefEntry(PdfXrefEntryKind.Uncompressed, objStart, genNum);
            }

            i = objIdx + 4;
        }

        // Also try to locate a trailer dictionary if present
        int trailerPos = LastIndexOfBytes(_data, "trailer"u8, _data.Length);
        if (trailerPos >= 0)
        {
            var tok = new PdfTokenizer(_data, trailerPos + 7);
            if (tok.ReadObject() is PdfDict td) Trailer = td;
        }
    }

    private static long ReadBigEndianField(byte[] data, int offset, int width)
    {
        long v = 0;
        for (int i = 0; i < width; i++) v = (v << 8) | data[offset + i];
        return v;
    }

    private static long FindLastStartXrefOffset(byte[] data)
    {
        int searchLimit = Math.Max(0, data.Length - 4096);
        int idx = LastIndexOfBytes(data, "startxref"u8, data.Length);
        if (idx < 0 || idx < searchLimit)
            idx = LastIndexOfBytes(data, "startxref"u8, data.Length);
        if (idx < 0) return -1;

        var tok = new PdfTokenizer(data, idx + 9);
        string? numStr = tok.ReadKeyword();
        return numStr is not null && long.TryParse(numStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out long off)
            ? off
            : -1;
    }

    private static string ParseHeaderVersion(byte[] data)
    {
        int limit = Math.Min(data.Length - 8, 1024);
        for (int i = 0; i <= limit; i++)
        {
            if (data[i] == (byte)'%' && data[i + 1] == (byte)'P' && data[i + 2] == (byte)'D' &&
                data[i + 3] == (byte)'F' && data[i + 4] == (byte)'-')
            {
                int start = i + 5;
                int end = start;
                while (end < data.Length && (data[end] is (>= (byte)'0' and <= (byte)'9') or (byte)'.'))
                    end++;
                return Encoding.ASCII.GetString(data, start, end - start);
            }
        }
        return string.Empty;
    }

    private static bool CheckEofMarker(byte[] data)
    {
        int tailStart = Math.Max(0, data.Length - 1024);
        return data.AsSpan(tailStart).IndexOf("%%EOF"u8) >= 0;
    }

    private static int LastIndexOfBytes(byte[] haystack, ReadOnlySpan<byte> needle, int endExclusive)
    {
        int len = Math.Min(haystack.Length, endExclusive);
        return haystack.AsSpan(0, len).LastIndexOf(needle);
    }
}
