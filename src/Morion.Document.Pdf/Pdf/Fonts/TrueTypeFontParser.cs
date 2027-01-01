using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Morion.Document.Pdf.Fonts;

internal readonly record struct TrueTypeTableRecord(uint Tag, uint CheckSum, uint Offset, uint Length);
internal readonly record struct CmapFormat4Segment(ushort StartCode, ushort EndCode, short IdDelta, ushort IdRangeOffset, int SegmentOffsetInSubtable);
internal readonly record struct CmapFormat12Group(int StartCharCode, int EndCharCode, int StartGlyphId);

/// <summary>
/// Immutable representation of a parsed TrueType (.ttf or .ttc face) font containing tables, glyph metrics, and Unicode cmap lookup.
/// </summary>
internal sealed class ParsedTrueTypeFont
{
    private readonly byte[] _sourceBytes;
    private readonly CmapFormat4Segment[]? _format4Segments;
    private readonly int _format4SubtableOffset;
    private readonly int _format4SubtableLength;
    private readonly CmapFormat12Group[]? _format12Groups;
    private readonly IReadOnlyDictionary<uint, short> _kerningPairs;
    private readonly OpenTypeFeatureTable _featureTable;

    internal ParsedTrueTypeFont(
        byte[] sourceBytes, int faceIndex, uint sfntVersion, IReadOnlyDictionary<string, TrueTypeTableRecord> tables,
        ushort unitsPerEm, short xMin, short yMin, short xMax, short yMax, short indexToLocFormat,
        short ascender, short descender, short lineGap, ushort numberOfHMetrics, ushort numGlyphs,
        short capHeight, double italicAngle, int stemV, uint flags, string postScriptName,
        int[] locaOffsets, ushort[] advanceWidths, short[] leftSideBearings,
        CmapFormat4Segment[]? format4Segments, int format4SubtableOffset, int format4SubtableLength,
        CmapFormat12Group[]? format12Groups, IReadOnlyDictionary<uint, short>? kerningPairs = null,
        OpenTypeFeatureTable? featureTable = null)
    {
        _sourceBytes = sourceBytes;
        FaceIndex = faceIndex;
        SfntVersion = sfntVersion;
        Tables = tables;
        UnitsPerEm = unitsPerEm;
        XMin = xMin; YMin = yMin; XMax = xMax; YMax = yMax;
        IndexToLocFormat = indexToLocFormat;
        Ascender = ascender; Descender = descender; LineGap = lineGap;
        NumberOfHMetrics = numberOfHMetrics;
        NumGlyphs = numGlyphs;
        CapHeight = capHeight;
        ItalicAngle = italicAngle;
        StemV = stemV;
        Flags = flags;
        PostScriptName = postScriptName;
        LocaOffsets = locaOffsets;
        AdvanceWidths = advanceWidths;
        LeftSideBearings = leftSideBearings;
        _format4Segments = format4Segments;
        _format4SubtableOffset = format4SubtableOffset;
        _format4SubtableLength = format4SubtableLength;
        _format12Groups = format12Groups;
        _kerningPairs = kerningPairs ?? new Dictionary<uint, short>(0);
        _featureTable = featureTable ?? OpenTypeFeatureTable.Empty;
    }

    public bool IsCffOpenType => SfntVersion == 0x4F54544Fu;
    public OpenTypeFeatureTable FeatureTable => _featureTable;

    public int FaceIndex { get; }
    public uint SfntVersion { get; }
    public IReadOnlyDictionary<string, TrueTypeTableRecord> Tables { get; }
    public ushort UnitsPerEm { get; }
    public short XMin { get; }
    public short YMin { get; }
    public short XMax { get; }
    public short YMax { get; }
    public short IndexToLocFormat { get; }
    public short Ascender { get; }
    public short Descender { get; }
    public short LineGap { get; }
    public ushort NumberOfHMetrics { get; }
    public ushort NumGlyphs { get; }
    public short CapHeight { get; }
    public double ItalicAngle { get; }
    public int StemV { get; }
    public uint Flags { get; }
    public string PostScriptName { get; }
    public int[] LocaOffsets { get; }
    public ushort[] AdvanceWidths { get; }
    public short[] LeftSideBearings { get; }

    public int Ascent1000 => ScaleTo1000(Ascender);
    public int Descent1000 => ScaleTo1000(Descender);
    public int CapHeight1000 => ScaleTo1000(CapHeight);
    public int BBoxXMin1000 => ScaleTo1000(XMin);
    public int BBoxYMin1000 => ScaleTo1000(YMin);
    public int BBoxXMax1000 => ScaleTo1000(XMax);
    public int BBoxYMax1000 => ScaleTo1000(YMax);

    public int ScaleTo1000(int designUnits) =>
        UnitsPerEm == 0 ? designUnits : (int)Math.Round(designUnits * 1000.0 / UnitsPerEm);

    public int GetAdvanceWidth1000(ushort glyphId)
    {
        ushort width = glyphId < AdvanceWidths.Length ? AdvanceWidths[glyphId] : (AdvanceWidths.Length > 0 ? AdvanceWidths[0] : (ushort)1000);
        return ScaleTo1000(width);
    }

    public int GetCodePointWidth1000(int codePoint) => GetAdvanceWidth1000(GetGlyphId(codePoint));

    public bool HasKerningPairs => _kerningPairs.Count > 0;

    /// <summary>Returns the signed kerning adjustment in 1000-unit EM space (negative tightens spacing).</summary>
    public int GetKerningAdjustment1000(ushort leftGlyphId, ushort rightGlyphId)
    {
        if (_kerningPairs.Count == 0) return 0;
        return _kerningPairs.TryGetValue(TrueTypeKerningParser.MakePairKey(leftGlyphId, rightGlyphId), out short funits)
            ? ScaleTo1000(funits)
            : 0;
    }

    public int GetKerningCodePointAdjustment1000(int leftCodePoint, int rightCodePoint) =>
        _kerningPairs.Count == 0
            ? 0
            : GetKerningAdjustment1000(GetGlyphId(leftCodePoint), GetGlyphId(rightCodePoint));

    public ushort GetGlyphId(int codePoint) => TryGetGlyphId(codePoint, out ushort gid) ? gid : (ushort)0;

    public bool TryGetGlyphId(int codePoint, out ushort glyphId)
    {
        glyphId = 0;
        if (codePoint < 0) return false;

        if (_format12Groups is not null)
        {
            int lo = 0, hi = _format12Groups.Length - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                CmapFormat12Group g = _format12Groups[mid];
                if (codePoint < g.StartCharCode) hi = mid - 1;
                else if (codePoint > g.EndCharCode) lo = mid + 1;
                else
                {
                    int mapped = g.StartGlyphId + (codePoint - g.StartCharCode);
                    if (mapped > 0 && mapped < NumGlyphs) { glyphId = (ushort)mapped; return true; }
                    return false;
                }
            }

            return false;
        }

        if (_format4Segments is not null && codePoint <= 0xFFFF)
        {
            ushort cp = (ushort)codePoint;
            int lo = 0, hi = _format4Segments.Length - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                CmapFormat4Segment seg = _format4Segments[mid];
                if (cp < seg.StartCode) hi = mid - 1;
                else if (cp > seg.EndCode) lo = mid + 1;
                else
                {
                    int mapped;
                    if (seg.IdRangeOffset == 0)
                    {
                        mapped = (cp + seg.IdDelta) & 0xFFFF;
                    }
                    else
                    {
                        int addr = seg.SegmentOffsetInSubtable + seg.IdRangeOffset + 2 * (cp - seg.StartCode);
                        if (addr < 0 || addr + 2 > _format4SubtableLength) return false;
                        ushort rawGid = BinaryPrimitives.ReadUInt16BigEndian(_sourceBytes.AsSpan(_format4SubtableOffset + addr, 2));
                        if (rawGid == 0) return false;
                        mapped = (rawGid + seg.IdDelta) & 0xFFFF;
                    }

                    if (mapped > 0 && mapped < NumGlyphs) { glyphId = (ushort)mapped; return true; }
                    return false;
                }
            }
        }

        return false;
    }

    public ReadOnlySpan<byte> GetTableSpan(string tag) =>
        TryGetTableSpan(tag, out ReadOnlySpan<byte> span)
            ? span
            : throw new InvalidDataException($"Required TrueType table '{tag}' is missing.");

    public bool TryGetTableSpan(string tag, out ReadOnlySpan<byte> span)
    {
        if (Tables.TryGetValue(tag, out TrueTypeTableRecord rec) && (long)rec.Offset + rec.Length <= _sourceBytes.Length)
        {
            span = _sourceBytes.AsSpan((int)rec.Offset, (int)rec.Length);
            return true;
        }

        span = default;
        return false;
    }
}

/// <summary>
/// Pure managed TrueType (.ttf / .ttc) parser using <see cref="BinaryPrimitives"/> with zero unsafe code.
/// </summary>
internal static class TrueTypeFontParser
{
    private const uint TtcTag = 0x74746366u;       // "ttcf"
    private const uint SfntTrueType = 0x00010000u;
    private const uint SfntAppleTrue = 0x74727565u; // "true"
    private const uint SfntOpenTypeCff = 0x4F54544Fu; // "OTTO"

    public static bool TryParse(byte[] fontBytes, int faceIndex, out ParsedTrueTypeFont? font)
    {
        try
        {
            font = Parse(fontBytes, faceIndex);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            font = null;
            return false;
        }
    }

    public static ParsedTrueTypeFont Parse(byte[] fontBytes, int faceIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(fontBytes);
        if (fontBytes.Length < 12) throw new InvalidDataException("TrueType font data is too short.");

        ReadOnlySpan<byte> data = fontBytes;
        int sfntOffset = ResolveSfntOffset(data, faceIndex);
        if (sfntOffset < 0 || sfntOffset + 12 > data.Length)
            throw new InvalidDataException("Invalid SFNT offset inside TrueType font.");

        uint sfntVersion = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(sfntOffset, 4));
        bool isCff = sfntVersion == SfntOpenTypeCff;
        if (sfntVersion != SfntTrueType && sfntVersion != SfntAppleTrue && !isCff)
            throw new InvalidDataException($"Unsupported SFNT sfntVersion 0x{sfntVersion:X8}; TrueType or OpenType CFF outlines required.");

        ushort numTables = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(sfntOffset + 4, 2));
        if (numTables == 0 || sfntOffset + 12L + numTables * 16L > data.Length)
            throw new InvalidDataException("Invalid TrueType table directory.");

        var tables = new Dictionary<string, TrueTypeTableRecord>(numTables, StringComparer.Ordinal);
        for (int i = 0, dirPos = sfntOffset + 12; i < numTables; i++, dirPos += 16)
        {
            uint tagVal = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(dirPos, 4));
            uint checkSum = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(dirPos + 4, 4));
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(dirPos + 8, 4));
            uint length = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(dirPos + 12, 4));
            if ((long)offset + length <= data.Length)
                tables[Encoding.ASCII.GetString(data.Slice(dirPos, 4))] = new TrueTypeTableRecord(tagVal, checkSum, offset, length);
        }

        ReadOnlySpan<byte> head = RequireTable(data, tables, "head", 54);
        ReadOnlySpan<byte> hhea = RequireTable(data, tables, "hhea", 36);
        ReadOnlySpan<byte> maxp = RequireTable(data, tables, "maxp", 6);
        ReadOnlySpan<byte> hmtx = RequireTable(data, tables, "hmtx", 4);
        ReadOnlySpan<byte> loca = isCff ? default : RequireTable(data, tables, "loca", 2);
        ReadOnlySpan<byte> glyf = isCff ? default : RequireTable(data, tables, "glyf", 0);
        if (isCff) _ = RequireTable(data, tables, "CFF ", 4);
        if (!tables.TryGetValue("cmap", out TrueTypeTableRecord cmapRec) || cmapRec.Length < 4)
            throw new InvalidDataException("Required TrueType table 'cmap' is missing.");

        ushort unitsPerEm = BinaryPrimitives.ReadUInt16BigEndian(head.Slice(18, 2));
        if (unitsPerEm == 0) throw new InvalidDataException("TrueType head.unitsPerEm cannot be zero.");
        short xMin = BinaryPrimitives.ReadInt16BigEndian(head.Slice(36, 2));
        short yMin = BinaryPrimitives.ReadInt16BigEndian(head.Slice(38, 2));
        short xMax = BinaryPrimitives.ReadInt16BigEndian(head.Slice(40, 2));
        short yMax = BinaryPrimitives.ReadInt16BigEndian(head.Slice(42, 2));
        short indexToLocFormat = BinaryPrimitives.ReadInt16BigEndian(head.Slice(50, 2));
        if (!isCff && indexToLocFormat is not (0 or 1))
            throw new InvalidDataException($"Unsupported head.indexToLocFormat value {indexToLocFormat}.");

        short ascender = BinaryPrimitives.ReadInt16BigEndian(hhea.Slice(4, 2));
        short descender = BinaryPrimitives.ReadInt16BigEndian(hhea.Slice(6, 2));
        short lineGap = BinaryPrimitives.ReadInt16BigEndian(hhea.Slice(8, 2));
        ushort numberOfHMetrics = BinaryPrimitives.ReadUInt16BigEndian(hhea.Slice(34, 2));
        ushort numGlyphs = BinaryPrimitives.ReadUInt16BigEndian(maxp.Slice(4, 2));
        if (numGlyphs == 0) throw new InvalidDataException("TrueType maxp.numGlyphs cannot be zero.");

        int[] locaOffsets = isCff ? [] : ParseLoca(loca, numGlyphs, indexToLocFormat, glyf.Length);
        (ushort[] advanceWidths, short[] leftSideBearings) = ParseHmtx(hmtx, numGlyphs, numberOfHMetrics);
        (CmapFormat4Segment[]? fmt4, int fmt4Off, int fmt4Len, CmapFormat12Group[]? fmt12) =
            ParseCmap(data, (int)cmapRec.Offset, (int)cmapRec.Length);

        short capHeight = (short)Math.Round(ascender * 0.72);
        int stemV = 80;
        if (tables.TryGetValue("OS/2", out TrueTypeTableRecord os2Rec) && os2Rec.Length >= 78)
        {
            ReadOnlySpan<byte> os2 = data.Slice((int)os2Rec.Offset, (int)os2Rec.Length);
            ushort os2Ver = BinaryPrimitives.ReadUInt16BigEndian(os2.Slice(0, 2));
            ushort weight = BinaryPrimitives.ReadUInt16BigEndian(os2.Slice(4, 2));
            stemV = Math.Clamp(50 + (weight - 400) / 5, 40, 200);
            if (os2Ver >= 2 && os2.Length >= 90)
            {
                short sCap = BinaryPrimitives.ReadInt16BigEndian(os2.Slice(88, 2));
                if (sCap > 0) capHeight = sCap;
            }
        }

        double italicAngle = 0.0;
        bool isFixedPitch = false;
        if (tables.TryGetValue("post", out TrueTypeTableRecord postRec) && postRec.Length >= 16)
        {
            ReadOnlySpan<byte> post = data.Slice((int)postRec.Offset, (int)postRec.Length);
            italicAngle = BinaryPrimitives.ReadInt32BigEndian(post.Slice(4, 4)) / 65536.0;
            isFixedPitch = BinaryPrimitives.ReadUInt32BigEndian(post.Slice(12, 4)) != 0;
        }

        uint flags = 32u | (isFixedPitch ? 1u : 0u) | (Math.Abs(italicAngle) > 0.01 ? 64u : 0u);
        string postScriptName = ParsePostScriptName(data, tables);
        Dictionary<uint, short> kerningPairs = TrueTypeKerningParser.ParseKerningPairs(data, tables);
        OpenTypeFeatureTable featureTable = OpenTypeGsubAndMarkParser.Parse(data, tables);

        return new ParsedTrueTypeFont(
            fontBytes, faceIndex, sfntVersion, tables, unitsPerEm, xMin, yMin, xMax, yMax, indexToLocFormat,
            ascender, descender, lineGap, numberOfHMetrics, numGlyphs, capHeight, italicAngle, stemV, flags,
            postScriptName, locaOffsets, advanceWidths, leftSideBearings, fmt4, fmt4Off, fmt4Len, fmt12, kerningPairs, featureTable);
    }

    private static int ResolveSfntOffset(ReadOnlySpan<byte> data, int faceIndex)
    {
        if (faceIndex < 0) throw new ArgumentOutOfRangeException(nameof(faceIndex), "Font face index cannot be negative.");
        if (BinaryPrimitives.ReadUInt32BigEndian(data.Slice(0, 4)) != TtcTag) return 0;

        uint numFonts = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(8, 4));
        if (numFonts == 0 || (uint)faceIndex >= numFonts || 12L + (faceIndex + 1L) * 4L > data.Length)
            throw new InvalidDataException($"TrueType Collection face index {faceIndex} out of range (numFonts={numFonts}).");
        return (int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(12 + faceIndex * 4, 4));
    }

    private static ReadOnlySpan<byte> RequireTable(ReadOnlySpan<byte> data, Dictionary<string, TrueTypeTableRecord> tables, string tag, int minLength) =>
        tables.TryGetValue(tag, out TrueTypeTableRecord rec) && rec.Length >= (uint)minLength
            ? data.Slice((int)rec.Offset, (int)rec.Length)
            : throw new InvalidDataException($"Required TrueType table '{tag}' is missing or truncated.");

    private static int[] ParseLoca(ReadOnlySpan<byte> loca, ushort numGlyphs, short indexToLocFormat, int glyfLength)
    {
        int count = numGlyphs + 1;
        int entrySize = indexToLocFormat == 0 ? 2 : 4;
        if (loca.Length < count * entrySize) throw new InvalidDataException("TrueType 'loca' table is truncated.");

        int[] offsets = new int[count];
        for (int i = 0; i < count; i++)
        {
            int raw = indexToLocFormat == 0
                ? BinaryPrimitives.ReadUInt16BigEndian(loca.Slice(i * 2, 2)) * 2
                : (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(loca.Slice(i * 4, 4)), (uint)glyfLength);
            offsets[i] = Math.Clamp(raw, 0, glyfLength);
            if (i > 0 && offsets[i] < offsets[i - 1]) offsets[i] = offsets[i - 1];
        }

        return offsets;
    }

    private static (ushort[] AdvanceWidths, short[] LeftSideBearings) ParseHmtx(ReadOnlySpan<byte> hmtx, ushort numGlyphs, ushort numberOfHMetrics)
    {
        ushort[] adv = new ushort[numGlyphs];
        short[] lsb = new short[numGlyphs];
        int metricCount = Math.Clamp(numberOfHMetrics, (ushort)1, numGlyphs);
        ushort lastAdv = 0;

        for (int i = 0; i < metricCount && i * 4 + 4 <= hmtx.Length; i++)
        {
            lastAdv = BinaryPrimitives.ReadUInt16BigEndian(hmtx.Slice(i * 4, 2));
            adv[i] = lastAdv;
            lsb[i] = BinaryPrimitives.ReadInt16BigEndian(hmtx.Slice(i * 4 + 2, 2));
        }

        int tailStart = metricCount * 4;
        for (int i = metricCount; i < numGlyphs; i++)
        {
            adv[i] = lastAdv;
            int lsbOff = tailStart + (i - metricCount) * 2;
            lsb[i] = lsbOff + 2 <= hmtx.Length ? BinaryPrimitives.ReadInt16BigEndian(hmtx.Slice(lsbOff, 2)) : (short)0;
        }

        return (adv, lsb);
    }

    private static (CmapFormat4Segment[]? Fmt4, int Fmt4Off, int Fmt4Len, CmapFormat12Group[]? Fmt12) ParseCmap(
        ReadOnlySpan<byte> data, int cmapOffset, int cmapLength)
    {
        ReadOnlySpan<byte> cmap = data.Slice(cmapOffset, cmapLength);
        ushort numTables = BinaryPrimitives.ReadUInt16BigEndian(cmap.Slice(2, 2));
        int bestPriority = -1, bestSubOff = -1;
        ushort bestFormat = 0;

        for (int i = 0; i < numTables && 4 + i * 8 + 8 <= cmap.Length; i++)
        {
            int recOff = 4 + i * 8;
            ushort platformId = BinaryPrimitives.ReadUInt16BigEndian(cmap.Slice(recOff, 2));
            ushort encodingId = BinaryPrimitives.ReadUInt16BigEndian(cmap.Slice(recOff + 2, 2));
            int subOff = (int)BinaryPrimitives.ReadUInt32BigEndian(cmap.Slice(recOff + 4, 4));
            if (subOff < 0 || subOff + 4 > cmap.Length) continue;

            ushort fmt = BinaryPrimitives.ReadUInt16BigEndian(cmap.Slice(subOff, 2));
            if (fmt is not (4 or 12)) continue;

            int priority = (platformId, encodingId, fmt) switch
            {
                (3, 10, 12) => 5,
                (0, 4, 12) => 4,
                (_, _, 12) => 3,
                (3, 1, 4) => 2,
                (0, 3, 4) => 1,
                _ => 0
            };

            if (priority > bestPriority) { bestPriority = priority; bestSubOff = subOff; bestFormat = fmt; }
        }

        if (bestSubOff < 0)
            throw new InvalidDataException("TrueType 'cmap' table contains no supported Format 4 or Format 12 Unicode subtable.");

        ReadOnlySpan<byte> sub = cmap.Slice(bestSubOff);
        if (bestFormat == 12)
        {
            if (sub.Length < 16) throw new InvalidDataException("Truncated cmap Format 12 subtable.");
            uint rawGroups = BinaryPrimitives.ReadUInt32BigEndian(sub.Slice(12, 4));
            int maxGroups = (int)Math.Min(rawGroups, (uint)((sub.Length - 16) / 12));
            var groups = new CmapFormat12Group[maxGroups];
            for (int i = 0; i < maxGroups; i++)
            {
                int gOff = 16 + i * 12;
                groups[i] = new CmapFormat12Group(
                    (int)BinaryPrimitives.ReadUInt32BigEndian(sub.Slice(gOff, 4)),
                    (int)BinaryPrimitives.ReadUInt32BigEndian(sub.Slice(gOff + 4, 4)),
                    (int)BinaryPrimitives.ReadUInt32BigEndian(sub.Slice(gOff + 8, 4)));
            }

            return (null, 0, 0, groups);
        }

        if (sub.Length < 16) throw new InvalidDataException("Truncated cmap Format 4 subtable.");
        int subLen = Math.Min(BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(2, 2)), sub.Length);
        int segCountX2 = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(6, 2));
        int segCount = segCountX2 / 2;
        int endBase = 14, startBase = endBase + segCountX2 + 2, deltaBase = startBase + segCountX2, rangeBase = deltaBase + segCountX2;
        if (rangeBase + segCountX2 > subLen) throw new InvalidDataException("Truncated cmap Format 4 segment arrays.");

        var segments = new CmapFormat4Segment[segCount];
        for (int i = 0; i < segCount; i++)
        {
            int off2 = i * 2;
            segments[i] = new CmapFormat4Segment(
                BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(startBase + off2, 2)),
                BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(endBase + off2, 2)),
                BinaryPrimitives.ReadInt16BigEndian(sub.Slice(deltaBase + off2, 2)),
                BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(rangeBase + off2, 2)),
                rangeBase + off2);
        }

        return (segments, cmapOffset + bestSubOff, subLen, null);
    }

    private static string ParsePostScriptName(ReadOnlySpan<byte> data, Dictionary<string, TrueTypeTableRecord> tables)
    {
        const string fallback = "MorionEmbeddedTTF";
        if (!tables.TryGetValue("name", out TrueTypeTableRecord rec) || rec.Length < 6) return fallback;

        ReadOnlySpan<byte> nameTbl = data.Slice((int)rec.Offset, (int)rec.Length);
        ushort count = BinaryPrimitives.ReadUInt16BigEndian(nameTbl.Slice(2, 2));
        ushort stringOffset = BinaryPrimitives.ReadUInt16BigEndian(nameTbl.Slice(4, 2));
        string? rawName = null;

        for (int i = 0; i < count && i <= (nameTbl.Length - 18) / 12; i++)
        {
            int off = 6 + i * 12;
            ushort platformId = BinaryPrimitives.ReadUInt16BigEndian(nameTbl.Slice(off, 2));
            if (BinaryPrimitives.ReadUInt16BigEndian(nameTbl.Slice(off + 6, 2)) != 6) continue;

            ushort len = BinaryPrimitives.ReadUInt16BigEndian(nameTbl.Slice(off + 8, 2));
            int start = stringOffset + BinaryPrimitives.ReadUInt16BigEndian(nameTbl.Slice(off + 10, 2));
            if ((uint)start > (uint)nameTbl.Length || len > nameTbl.Length - start) continue;

            ReadOnlySpan<byte> slice = nameTbl.Slice(start, len);
            if (platformId is 3 or 0) { rawName = Encoding.BigEndianUnicode.GetString(slice); break; }
            if (platformId == 1 && rawName is null) rawName = Encoding.Latin1.GetString(slice);
        }

        if (string.IsNullOrWhiteSpace(rawName)) return fallback;
        var sb = new StringBuilder(rawName.Length);
        foreach (char c in rawName)
            if (c is > (char)0x20 and <= (char)0x7E && c is not ('(' or ')' or '<' or '>' or '[' or ']' or '{' or '}' or '/' or '%' or '#'))
                sb.Append(c);
        return sb.Length > 0 ? sb.ToString() : fallback;
    }
}
