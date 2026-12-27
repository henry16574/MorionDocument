using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Morion.Document.Pdf.Fonts;

/// <summary>
/// Pure-managed SFNT <c>GSUB</c> SingleSubst (LookupType 1 for <c>tnum</c>, <c>smcp</c>, <c>onum</c>, <c>zero</c>)
/// and <c>GPOS</c> Mark-to-Base attachment (LookupType 4 for <c>mark</c>) parser using <see cref="BinaryPrimitives"/>.
/// </summary>
internal static class OpenTypeGsubAndMarkParser
{
    private static readonly HashSet<string> SupportedGsubTags = new(StringComparer.Ordinal)
    {
        "tnum", "smcp", "onum", "zero"
    };

    public static OpenTypeFeatureTable Parse(
        ReadOnlySpan<byte> fontData,
        IReadOnlyDictionary<string, TrueTypeTableRecord> tables)
    {
        var gsubSingle = new Dictionary<string, Dictionary<ushort, ushort>>(StringComparer.OrdinalIgnoreCase);
        var gsubMultiple = new Dictionary<string, Dictionary<ushort, ushort[]>>(StringComparer.OrdinalIgnoreCase);
        var gsubLigatures = new Dictionary<string, Dictionary<ushort, List<(ushort[] Tail, ushort LigatureGid)>>>(StringComparer.OrdinalIgnoreCase);
        var markOffsets = new Dictionary<uint, (short Dx, short Dy)>();
        var markToMarkOffsets = new Dictionary<uint, (short Dx, short Dy)>();

        if (tables.TryGetValue("GSUB", out TrueTypeTableRecord gsubRec) &&
            (long)gsubRec.Offset + gsubRec.Length <= fontData.Length &&
            gsubRec.Length >= 10)
        {
            ParseGsubTable(fontData.Slice((int)gsubRec.Offset, (int)gsubRec.Length), gsubSingle, gsubMultiple, gsubLigatures);
        }

        if (tables.TryGetValue("GPOS", out TrueTypeTableRecord gposRec) &&
            (long)gposRec.Offset + gposRec.Length <= fontData.Length &&
            gposRec.Length >= 10)
        {
            ParseGposMarkTables(fontData.Slice((int)gposRec.Offset, (int)gposRec.Length), markOffsets, markToMarkOffsets);
        }

        return gsubSingle.Count == 0 && gsubMultiple.Count == 0 && gsubLigatures.Count == 0 &&
               markOffsets.Count == 0 && markToMarkOffsets.Count == 0
            ? OpenTypeFeatureTable.Empty
            : new OpenTypeFeatureTable(gsubSingle, gsubMultiple, gsubLigatures, markOffsets, markToMarkOffsets);
    }

    private static void ParseGsubTable(
        ReadOnlySpan<byte> gsub,
        Dictionary<string, Dictionary<ushort, ushort>> singleOutput,
        Dictionary<string, Dictionary<ushort, ushort[]>> multipleOutput,
        Dictionary<string, Dictionary<ushort, List<(ushort[] Tail, ushort LigatureGid)>>> ligatureOutput)
    {
        if (gsub.Length < 10) return;
        ushort featureListOff = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(6, 2));
        ushort lookupListOff = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(8, 2));
        if (featureListOff + 2 > gsub.Length || lookupListOff + 2 > gsub.Length) return;

        ReadOnlySpan<byte> featList = gsub[featureListOff..];
        ReadOnlySpan<byte> lookupList = gsub[lookupListOff..];
        ushort featCount = BinaryPrimitives.ReadUInt16BigEndian(featList.Slice(0, 2));
        ushort lookupCount = BinaryPrimitives.ReadUInt16BigEndian(lookupList.Slice(0, 2));

        for (int f = 0; f < featCount && 2 + (f + 1) * 6 <= featList.Length; f++)
        {
            int recOff = 2 + f * 6;
            string tag = Encoding.ASCII.GetString(featList.Slice(recOff, 4));
            bool isSingleTag = SupportedGsubTags.Contains(tag);
            bool isMultipleTag = OpenTypeComplexLookupParser.IsSupportedMultipleTag(tag);
            bool isLigTag = OpenTypeComplexLookupParser.IsSupportedLigatureTag(tag);
            if (!isSingleTag && !isMultipleTag && !isLigTag) continue;

            ushort featOff = BinaryPrimitives.ReadUInt16BigEndian(featList.Slice(recOff + 4, 2));
            if (featOff + 4 > featList.Length) continue;
            ReadOnlySpan<byte> feat = featList[featOff..];
            ushort lCount = BinaryPrimitives.ReadUInt16BigEndian(feat.Slice(2, 2));

            for (int li = 0; li < lCount && 4 + (li + 1) * 2 <= feat.Length; li++)
            {
                ushort lookupIdx = BinaryPrimitives.ReadUInt16BigEndian(feat.Slice(4 + li * 2, 2));
                if (lookupIdx >= lookupCount || 2 + (lookupIdx + 1) * 2 > lookupList.Length) continue;

                ushort lookupOff = BinaryPrimitives.ReadUInt16BigEndian(lookupList.Slice(2 + lookupIdx * 2, 2));
                if (lookupOff + 6 > lookupList.Length) continue;
                ReadOnlySpan<byte> lookup = lookupList[lookupOff..];
                ushort lookupType = BinaryPrimitives.ReadUInt16BigEndian(lookup.Slice(0, 2));
                ushort subCount = BinaryPrimitives.ReadUInt16BigEndian(lookup.Slice(4, 2));

                for (int si = 0; si < subCount && 6 + (si + 1) * 2 <= lookup.Length; si++)
                {
                    ushort subOff = BinaryPrimitives.ReadUInt16BigEndian(lookup.Slice(6 + si * 2, 2));
                    if (subOff + 6 > lookup.Length) continue;
                    ReadOnlySpan<byte> sub = lookup[subOff..];
                    ushort effectiveType = lookupType;
                    if (lookupType == 7 && sub.Length >= 8)
                    {
                        effectiveType = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(2, 2));
                        uint extOff = BinaryPrimitives.ReadUInt32BigEndian(sub.Slice(4, 4));
                        if (extOff >= sub.Length) continue;
                        sub = sub[(int)extOff..];
                    }
                    if (effectiveType == 1 && isSingleTag)
                    {
                        if (!singleOutput.TryGetValue(tag, out Dictionary<ushort, ushort>? targetMap))
                        {
                            targetMap = [];
                            singleOutput[tag] = targetMap;
                        }
                        ParseSingleSubstSubtable(sub, targetMap);
                    }
                    else if (effectiveType == 2 && isMultipleTag)
                    {
                        OpenTypeComplexLookupParser.ParseMultipleSubstSubtable(sub, tag, multipleOutput);
                    }
                    else if (effectiveType == 4 && isLigTag)
                    {
                        OpenTypeComplexLookupParser.ParseLigatureSubstSubtable(sub, tag, ligatureOutput);
                    }
                }
            }
        }
    }

    private static void ParseSingleSubstSubtable(ReadOnlySpan<byte> sub, Dictionary<ushort, ushort> map)
    {
        if (sub.Length < 6) return;
        ushort format = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(0, 2));
        ushort covOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(2, 2));
        if (covOff >= sub.Length) return;
        List<ushort> cov = ReadCoverageGlyphs(sub[covOff..]);

        if (format == 1)
        {
            short delta = BinaryPrimitives.ReadInt16BigEndian(sub.Slice(4, 2));
            foreach (ushort gid in cov)
                map[gid] = (ushort)(gid + delta);
        }
        else if (format == 2)
        {
            ushort count = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(4, 2));
            int n = Math.Min(cov.Count, (int)count);
            for (int i = 0; i < n && 6 + (i + 1) * 2 <= sub.Length; i++)
                map[cov[i]] = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(6 + i * 2, 2));
        }
    }

    private static void ParseGposMarkTables(
        ReadOnlySpan<byte> gpos,
        Dictionary<uint, (short Dx, short Dy)> markBaseOutput,
        Dictionary<uint, (short Dx, short Dy)> markMarkOutput)
    {
        if (gpos.Length < 10) return;
        ushort featureListOff = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(6, 2));
        ushort lookupListOff = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(8, 2));
        if (featureListOff + 2 > gpos.Length || lookupListOff + 2 > gpos.Length) return;

        ReadOnlySpan<byte> featList = gpos[featureListOff..];
        ReadOnlySpan<byte> lookupList = gpos[lookupListOff..];
        ushort featCount = BinaryPrimitives.ReadUInt16BigEndian(featList.Slice(0, 2));
        ushort lookupCount = BinaryPrimitives.ReadUInt16BigEndian(lookupList.Slice(0, 2));

        var visitedLookups = new HashSet<ushort>();
        for (int f = 0; f < featCount && 2 + (f + 1) * 6 <= featList.Length; f++)
        {
            int recOff = 2 + f * 6;
            string tag = Encoding.ASCII.GetString(featList.Slice(recOff, 4));
            bool isMark = string.Equals(tag, "mark", StringComparison.Ordinal);
            bool isMkmk = string.Equals(tag, "mkmk", StringComparison.Ordinal);
            if (!isMark && !isMkmk) continue;

            ushort featOff = BinaryPrimitives.ReadUInt16BigEndian(featList.Slice(recOff + 4, 2));
            if (featOff + 4 > featList.Length) continue;
            ReadOnlySpan<byte> feat = featList[featOff..];
            ushort lCount = BinaryPrimitives.ReadUInt16BigEndian(feat.Slice(2, 2));

            for (int li = 0; li < lCount && 4 + (li + 1) * 2 <= feat.Length; li++)
            {
                ushort idx = BinaryPrimitives.ReadUInt16BigEndian(feat.Slice(4 + li * 2, 2));
                if (!visitedLookups.Add(idx) || idx >= lookupCount || 2 + (idx + 1) * 2 > lookupList.Length) continue;

                ushort lookupOff = BinaryPrimitives.ReadUInt16BigEndian(lookupList.Slice(2 + idx * 2, 2));
                if (lookupOff + 6 > lookupList.Length) continue;
                ReadOnlySpan<byte> lookup = lookupList[lookupOff..];
                ushort lookupType = BinaryPrimitives.ReadUInt16BigEndian(lookup.Slice(0, 2));
                ushort subCount = BinaryPrimitives.ReadUInt16BigEndian(lookup.Slice(4, 2));

                for (int si = 0; si < subCount && 6 + (si + 1) * 2 <= lookup.Length; si++)
                {
                    ushort subOff = BinaryPrimitives.ReadUInt16BigEndian(lookup.Slice(6 + si * 2, 2));
                    if (subOff + 8 > lookup.Length) continue;
                    ReadOnlySpan<byte> sub = lookup[subOff..];
                    ushort effType = lookupType;
                    if (lookupType == 9 && sub.Length >= 8)
                    {
                        effType = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(2, 2));
                        uint extOff = BinaryPrimitives.ReadUInt32BigEndian(sub.Slice(4, 4));
                        if (extOff >= sub.Length) continue;
                        sub = sub[(int)extOff..];
                    }
                    if (effType == 4 && isMark)
                        ParseMarkBasePosFormat1(sub, markBaseOutput);
                    else if (effType == 6 && isMkmk)
                        OpenTypeComplexLookupParser.ParseMarkMarkPosFormat1(sub, markMarkOutput);
                }
            }
        }
    }

    private static void ParseMarkBasePosFormat1(ReadOnlySpan<byte> sub, Dictionary<uint, (short Dx, short Dy)> output)
    {
        if (sub.Length < 12 || BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(0, 2)) != 1) return;

        ushort markCovOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(2, 2));
        ushort baseCovOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(4, 2));
        ushort markClassCount = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(6, 2));
        ushort markArrayOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(8, 2));
        ushort baseArrayOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(10, 2));

        if (markClassCount == 0 || markCovOff >= sub.Length || baseCovOff >= sub.Length ||
            markArrayOff + 2 > sub.Length || baseArrayOff + 2 > sub.Length)
            return;

        List<ushort> markGids = ReadCoverageGlyphs(sub[markCovOff..]);
        List<ushort> baseGids = ReadCoverageGlyphs(sub[baseCovOff..]);

        ReadOnlySpan<byte> markArr = sub[markArrayOff..];
        ushort markCount = BinaryPrimitives.ReadUInt16BigEndian(markArr.Slice(0, 2));
        ReadOnlySpan<byte> baseArr = sub[baseArrayOff..];
        ushort baseCount = BinaryPrimitives.ReadUInt16BigEndian(baseArr.Slice(0, 2));

        int usableMarks = Math.Min(markGids.Count, (int)markCount);
        int usableBases = Math.Min(baseGids.Count, (int)baseCount);

        for (int mi = 0; mi < usableMarks && 2 + (mi + 1) * 4 <= markArr.Length; mi++)
        {
            ushort markClass = BinaryPrimitives.ReadUInt16BigEndian(markArr.Slice(2 + mi * 4, 2));
            ushort mAnchorOff = BinaryPrimitives.ReadUInt16BigEndian(markArr.Slice(2 + mi * 4 + 2, 2));
            if (markClass >= markClassCount || mAnchorOff + 6 > markArr.Length) continue;
            short mX = BinaryPrimitives.ReadInt16BigEndian(markArr.Slice(mAnchorOff + 2, 2));
            short mY = BinaryPrimitives.ReadInt16BigEndian(markArr.Slice(mAnchorOff + 4, 2));
            ushort mGid = markGids[mi];

            for (int bi = 0; bi < usableBases; bi++)
            {
                int cellOff = 2 + (bi * markClassCount + markClass) * 2;
                if (cellOff + 2 > baseArr.Length) break;
                ushort bAnchorOff = BinaryPrimitives.ReadUInt16BigEndian(baseArr.Slice(cellOff, 2));
                if (bAnchorOff == 0 || bAnchorOff + 6 > baseArr.Length) continue;

                short bX = BinaryPrimitives.ReadInt16BigEndian(baseArr.Slice(bAnchorOff + 2, 2));
                short bY = BinaryPrimitives.ReadInt16BigEndian(baseArr.Slice(bAnchorOff + 4, 2));
                uint key = ((uint)baseGids[bi] << 16) | mGid;
                output[key] = ((short)(bX - mX), (short)(bY - mY));
            }
        }
    }

    internal static List<ushort> ReadCoverageGlyphs(ReadOnlySpan<byte> cov)
    {
        var gids = new List<ushort>();
        if (cov.Length < 4) return gids;
        ushort format = BinaryPrimitives.ReadUInt16BigEndian(cov.Slice(0, 2));
        if (format == 1)
        {
            ushort count = BinaryPrimitives.ReadUInt16BigEndian(cov.Slice(2, 2));
            for (int i = 0; i < count && 4 + (i + 1) * 2 <= cov.Length; i++)
                gids.Add(BinaryPrimitives.ReadUInt16BigEndian(cov.Slice(4 + i * 2, 2)));
        }
        else if (format == 2)
        {
            ushort rangeCount = BinaryPrimitives.ReadUInt16BigEndian(cov.Slice(2, 2));
            for (int i = 0; i < rangeCount && 4 + (i + 1) * 6 <= cov.Length; i++)
            {
                ushort start = BinaryPrimitives.ReadUInt16BigEndian(cov.Slice(4 + i * 6, 2));
                ushort end = BinaryPrimitives.ReadUInt16BigEndian(cov.Slice(4 + i * 6 + 2, 2));
                for (int g = start; g <= end && gids.Count < 4096; g++)
                    gids.Add((ushort)g);
            }
        }
        return gids;
    }
}
