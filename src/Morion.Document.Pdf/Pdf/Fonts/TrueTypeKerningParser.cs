using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace Morion.Document.Pdf.Fonts;

/// <summary>
/// Pure-managed TrueType <c>kern</c> (Format 0) and OpenType <c>GPOS</c> PairPos (LookupType 2, Format 1 &amp; Format 2)
/// kerning pair extractor yielding horizontal advance adjustments in FUnits.
/// </summary>
internal static class TrueTypeKerningParser
{
    public static Dictionary<uint, short> ParseKerningPairs(
        ReadOnlySpan<byte> fontData,
        IReadOnlyDictionary<string, TrueTypeTableRecord> tables)
    {
        var pairs = new Dictionary<uint, short>();

        if (tables.TryGetValue("kern", out TrueTypeTableRecord kernRec) &&
            (long)kernRec.Offset + kernRec.Length <= fontData.Length &&
            kernRec.Length >= 4)
        {
            ParseKernTable(fontData.Slice((int)kernRec.Offset, (int)kernRec.Length), pairs);
        }

        if (tables.TryGetValue("GPOS", out TrueTypeTableRecord gposRec) &&
            (long)gposRec.Offset + gposRec.Length <= fontData.Length &&
            gposRec.Length >= 10)
        {
            ParseGposPairPos(fontData.Slice((int)gposRec.Offset, (int)gposRec.Length), pairs);
        }

        return pairs;
    }

    public static uint MakePairKey(ushort leftGid, ushort rightGid) => ((uint)leftGid << 16) | rightGid;

    private static void ParseKernTable(ReadOnlySpan<byte> kern, Dictionary<uint, short> pairs)
    {
        ushort version = BinaryPrimitives.ReadUInt16BigEndian(kern.Slice(0, 2));
        if (version == 0)
        {
            // OpenType Microsoft version 0 kern header (uint16 version, uint16 nTables)
            ushort nTables = BinaryPrimitives.ReadUInt16BigEndian(kern.Slice(2, 2));
            int pos = 4;
            for (int t = 0; t < nTables && pos + 6 <= kern.Length; t++)
            {
                ushort length = BinaryPrimitives.ReadUInt16BigEndian(kern.Slice(pos + 2, 2));
                ushort coverage = BinaryPrimitives.ReadUInt16BigEndian(kern.Slice(pos + 4, 2));
                bool horizontal = (coverage & 0x0001) != 0;
                bool crossStream = (coverage & 0x0004) != 0;
                int format = coverage >> 8;
                int subEnd = Math.Min(kern.Length, pos + Math.Max(6, (int)length));
                if (horizontal && !crossStream && format == 0 && pos + 14 <= subEnd)
                {
                    ReadKernFormat0(kern.Slice(pos + 6, subEnd - (pos + 6)), pairs);
                }
                pos = subEnd;
            }
        }
        else if (version == 1 && kern.Length >= 8)
        {
            // Apple AAT version 1.0 kern header (fixed32 version, uint32 nTables)
            uint nTables = BinaryPrimitives.ReadUInt32BigEndian(kern.Slice(4, 4));
            int pos = 8;
            for (uint t = 0; t < nTables && pos + 8 <= kern.Length; t++)
            {
                uint length = BinaryPrimitives.ReadUInt32BigEndian(kern.Slice(pos, 4));
                ushort coverage = BinaryPrimitives.ReadUInt16BigEndian(kern.Slice(pos + 4, 2));
                int format = coverage & 0xFF;
                bool vertical = (coverage & 0x8000) != 0;
                bool crossStream = (coverage & 0x4000) != 0;
                int subEnd = (int)Math.Min((long)kern.Length, (long)pos + Math.Max(8u, length));
                if (!vertical && !crossStream && format == 0 && pos + 16 <= subEnd)
                {
                    ReadKernFormat0(kern.Slice(pos + 8, subEnd - (pos + 8)), pairs);
                }
                pos = subEnd;
            }
        }
    }

    private static void ReadKernFormat0(ReadOnlySpan<byte> sub, Dictionary<uint, short> pairs)
    {
        if (sub.Length < 8) return;
        ushort nPairs = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(0, 2));
        int maxPairs = Math.Min(nPairs, (sub.Length - 8) / 6);
        for (int i = 0; i < maxPairs; i++)
        {
            int off = 8 + i * 6;
            ushort left = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(off, 2));
            ushort right = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(off + 2, 2));
            short val = BinaryPrimitives.ReadInt16BigEndian(sub.Slice(off + 4, 2));
            if (val != 0)
                pairs[MakePairKey(left, right)] = val;
        }
    }

    private static void ParseGposPairPos(ReadOnlySpan<byte> gpos, Dictionary<uint, short> pairs)
    {
        // GPOS header: majorVersion(2), minorVersion(2), scriptListOff(2), featureListOff(2), lookupListOff(2)
        ushort featureListOff = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(6, 2));
        ushort lookupListOff = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(8, 2));
        if (lookupListOff + 2 > gpos.Length) return;

        // Filter lookups strictly to 'kern' feature when a distinct, valid FeatureList is present
        // (avoids pulling in vkrn/cpsp/dist PairPos tables). Fall back to all LookupType 2 lookups
        // only for synthetic minimal GPOS tables where FeatureList is absent or aliased.
        HashSet<int>? kernLookupIndices = TryCollectKernLookupIndices(gpos, featureListOff, lookupListOff);

        ushort lookupCount = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(lookupListOff, 2));
        int maxLookups = Math.Min((int)lookupCount, (gpos.Length - lookupListOff - 2) / 2);
        for (int i = 0; i < maxLookups; i++)
        {
            if (kernLookupIndices is not null && !kernLookupIndices.Contains(i))
                continue;

            ushort relLookupOff = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(lookupListOff + 2 + i * 2, 2));
            int lookupOff = lookupListOff + relLookupOff;
            if (lookupOff + 6 > gpos.Length) continue;

            ushort lookupType = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(lookupOff, 2));
            if (lookupType is not (2 or 9)) continue; // 2 = PairPos, 9 = ExtensionPos

            ushort subTableCount = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(lookupOff + 4, 2));
            int maxSubs = Math.Min((int)subTableCount, (gpos.Length - lookupOff - 6) / 2);
            for (int s = 0; s < maxSubs; s++)
            {
                ushort relSub = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(lookupOff + 6 + s * 2, 2));
                int subOff = lookupOff + relSub;
                if (subOff + 8 > gpos.Length) continue;

                if (lookupType == 9)
                {
                    ushort extLookupType = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 2, 2));
                    if (extLookupType != 2) continue;
                    uint extOff = BinaryPrimitives.ReadUInt32BigEndian(gpos.Slice(subOff + 4, 4));
                    if (extOff > (uint)(gpos.Length - subOff - 8)) continue;
                    subOff += (int)extOff;
                }

                ushort posFormat = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff, 2));
                if (posFormat == 1)
                    ReadGposPairPosFormat1(gpos, subOff, pairs);
                else if (posFormat == 2)
                    ReadGposPairPosFormat2(gpos, subOff, pairs);
            }
        }
    }

    private static HashSet<int>? TryCollectKernLookupIndices(ReadOnlySpan<byte> gpos, ushort featureListOff, ushort lookupListOff)
    {
        if (featureListOff < 10 || featureListOff == lookupListOff || featureListOff + 2 > gpos.Length)
            return null;

        ReadOnlySpan<byte> featList = gpos[featureListOff..];
        ushort featCount = BinaryPrimitives.ReadUInt16BigEndian(featList.Slice(0, 2));
        if (featCount == 0 || 2 + featCount * 6 > featList.Length)
            return null;

        bool anyValidFeatureTag = false;
        var indices = new HashSet<int>();
        for (int f = 0; f < featCount; f++)
        {
            int recOff = 2 + f * 6;
            byte t0 = featList[recOff], t1 = featList[recOff + 1], t2 = featList[recOff + 2], t3 = featList[recOff + 3];
            if (t0 is >= 0x20 and <= 0x7E && t1 is >= 0x20 and <= 0x7E && t2 is >= 0x20 and <= 0x7E && t3 is >= 0x20 and <= 0x7E)
                anyValidFeatureTag = true;

            if (t0 != (byte)'k' || t1 != (byte)'e' || t2 != (byte)'r' || t3 != (byte)'n')
                continue;

            ushort featOff = BinaryPrimitives.ReadUInt16BigEndian(featList.Slice(recOff + 4, 2));
            if (featOff + 4 > featList.Length) continue;
            ReadOnlySpan<byte> feat = featList[featOff..];
            ushort lCount = BinaryPrimitives.ReadUInt16BigEndian(feat.Slice(2, 2));
            for (int li = 0; li < lCount && 4 + (li + 1) * 2 <= feat.Length; li++)
                indices.Add(BinaryPrimitives.ReadUInt16BigEndian(feat.Slice(4 + li * 2, 2)));
        }

        return anyValidFeatureTag ? indices : null;
    }

    private static void ReadGposPairPosFormat1(ReadOnlySpan<byte> gpos, int subOff, Dictionary<uint, short> pairs)
    {
        if (subOff + 10 > gpos.Length) return;
        ushort coverageRel = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 2, 2));
        ushort vf1 = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 4, 2));
        ushort vf2 = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 6, 2));
        ushort pairSetCount = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 8, 2));

        int vr1Size = GetValueRecordByteSize(vf1);
        int vr2Size = GetValueRecordByteSize(vf2);
        int vr1XAdvOff = GetXAdvanceOffsetInValueRecord(vf1);
        if (vr1XAdvOff < 0) return;

        ushort[] covered = ReadCoverageGlyphs(gpos, subOff + coverageRel);
        int count = Math.Min(covered.Length, (int)pairSetCount);
        int recSize = 2 + vr1Size + vr2Size;

        for (int i = 0; i < count && subOff + 10 + i * 2 + 2 <= gpos.Length; i++)
        {
            ushort pairSetRel = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 10 + i * 2, 2));
            int psOff = subOff + pairSetRel;
            if (psOff + 2 > gpos.Length) continue;

            ushort pairValueCount = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(psOff, 2));
            ushort firstGid = covered[i];
            int cursor = psOff + 2;
            for (int p = 0; p < pairValueCount && cursor + recSize <= gpos.Length; p++, cursor += recSize)
            {
                ushort secondGid = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(cursor, 2));
                short xAdv = BinaryPrimitives.ReadInt16BigEndian(gpos.Slice(cursor + 2 + vr1XAdvOff, 2));
                if (xAdv != 0)
                    pairs[MakePairKey(firstGid, secondGid)] = xAdv;
            }
        }
    }

    private static void ReadGposPairPosFormat2(ReadOnlySpan<byte> gpos, int subOff, Dictionary<uint, short> pairs)
    {
        if (subOff + 16 > gpos.Length) return;
        ushort coverageRel = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 2, 2));
        ushort vf1 = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 4, 2));
        ushort vf2 = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 6, 2));
        ushort cd1Rel = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 8, 2));
        ushort cd2Rel = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 10, 2));
        ushort c1Count = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 12, 2));
        ushort c2Count = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 14, 2));

        int vr1XAdvOff = GetXAdvanceOffsetInValueRecord(vf1);
        if (vr1XAdvOff < 0 || c1Count == 0 || c2Count == 0) return;

        int vr1Size = GetValueRecordByteSize(vf1);
        int vr2Size = GetValueRecordByteSize(vf2);
        int cellSize = vr1Size + vr2Size;
        int matrixBase = subOff + 16;
        if (matrixBase + (long)c1Count * c2Count * cellSize > gpos.Length) return;

        ushort[] covered = ReadCoverageGlyphs(gpos, subOff + coverageRel);
        if (covered.Length == 0) return;

        Dictionary<ushort, int> class1 = ReadClassDef(gpos, subOff + cd1Rel);
        Dictionary<ushort, List<ushort>> class2Glyphs = InvertClassDef(ReadClassDef(gpos, subOff + cd2Rel));

        foreach (ushort g1 in covered)
        {
            int c1 = class1.TryGetValue(g1, out int mapped1) ? mapped1 : 0;
            if ((uint)c1 >= c1Count) continue;

            for (int c2 = 0; c2 < c2Count; c2++)
            {
                if (!class2Glyphs.TryGetValue((ushort)c2, out List<ushort>? rightGlyphs)) continue;
                int cellOff = matrixBase + (c1 * c2Count + c2) * cellSize;
                short xAdv = BinaryPrimitives.ReadInt16BigEndian(gpos.Slice(cellOff + vr1XAdvOff, 2));
                if (xAdv == 0) continue;

                foreach (ushort g2 in rightGlyphs!)
                {
                    // Guard against huge class expansion in very large CJK fonts
                    if (pairs.Count >= 65536) return;
                    pairs.TryAdd(MakePairKey(g1, g2), xAdv);
                }
            }
        }
    }

    private static ushort[] ReadCoverageGlyphs(ReadOnlySpan<byte> gpos, int covOff)
    {
        if (covOff < 0 || covOff + 4 > gpos.Length) return [];
        ushort format = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(covOff, 2));
        ushort count = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(covOff + 2, 2));
        if (format == 1)
        {
            int max = Math.Min((int)count, (gpos.Length - covOff - 4) / 2);
            var list = new ushort[max];
            for (int i = 0; i < max; i++)
                list[i] = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(covOff + 4 + i * 2, 2));
            return list;
        }
        if (format == 2)
        {
            var glyphs = new List<ushort>();
            int maxRanges = Math.Min((int)count, (gpos.Length - covOff - 4) / 6);
            for (int i = 0; i < maxRanges; i++)
            {
                int off = covOff + 4 + i * 6;
                ushort start = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(off, 2));
                ushort end = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(off + 2, 2));
                for (int g = start; g <= end && glyphs.Count < 8192; g++)
                    glyphs.Add((ushort)g);
            }
            return [.. glyphs];
        }
        return [];
    }

    private static Dictionary<ushort, int> ReadClassDef(ReadOnlySpan<byte> gpos, int cdOff)
    {
        var map = new Dictionary<ushort, int>();
        if (cdOff < 0 || cdOff + 4 > gpos.Length) return map;
        ushort format = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(cdOff, 2));
        if (format == 1 && cdOff + 6 <= gpos.Length)
        {
            ushort startGid = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(cdOff + 2, 2));
            ushort count = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(cdOff + 4, 2));
            int max = Math.Min((int)count, (gpos.Length - cdOff - 6) / 2);
            for (int i = 0; i < max; i++)
            {
                int cls = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(cdOff + 6 + i * 2, 2));
                if (cls > 0) map[(ushort)(startGid + i)] = cls;
            }
        }
        else if (format == 2)
        {
            ushort rangeCount = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(cdOff + 2, 2));
            int max = Math.Min((int)rangeCount, (gpos.Length - cdOff - 4) / 6);
            for (int i = 0; i < max; i++)
            {
                int off = cdOff + 4 + i * 6;
                ushort start = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(off, 2));
                ushort end = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(off + 2, 2));
                ushort cls = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(off + 4, 2));
                if (cls > 0)
                {
                    for (int g = start; g <= end && map.Count < 8192; g++)
                        map[(ushort)g] = cls;
                }
            }
        }
        return map;
    }

    private static Dictionary<ushort, List<ushort>> InvertClassDef(Dictionary<ushort, int> map)
    {
        var inv = new Dictionary<ushort, List<ushort>>();
        foreach (KeyValuePair<ushort, int> kvp in map)
        {
            ushort c = (ushort)kvp.Value;
            if (!inv.TryGetValue(c, out List<ushort>? list))
            {
                list = [];
                inv[c] = list;
            }
            list.Add(kvp.Key);
        }
        return inv;
    }

    private static int GetValueRecordByteSize(ushort valueFormat) =>
        int.PopCount(valueFormat & 0x00FF) * 2;

    private static int GetXAdvanceOffsetInValueRecord(ushort valueFormat)
    {
        if ((valueFormat & 0x0004) == 0) return -1;
        return int.PopCount(valueFormat & 0x0003) * 2;
    }
}
