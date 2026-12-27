using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Morion.Document.Pdf.Fonts;

/// <summary>
/// Pure-managed binary parsers for OpenType <c>GSUB</c> LookupType 2 (MultipleSubst),
/// <c>GSUB</c> LookupType 4 (LigatureSubst), and <c>GPOS</c> LookupType 6 (Mark-to-Mark, <c>mkmk</c>).
/// </summary>
internal static class OpenTypeComplexLookupParser
{
    private static readonly HashSet<string> SupportedMultipleTags = new(StringComparer.Ordinal)
    {
        "ccmp", "abvs", "blws"
    };

    private static readonly HashSet<string> SupportedLigatureTags = new(StringComparer.Ordinal)
    {
        "liga", "clig", "dlig", "rlig", "akhn", "half", "cjct"
    };

    public static bool IsSupportedMultipleTag(string tag) => SupportedMultipleTags.Contains(tag);
    public static bool IsSupportedLigatureTag(string tag) => SupportedLigatureTags.Contains(tag);

    public static void ParseMultipleSubstSubtable(
        ReadOnlySpan<byte> sub,
        string tag,
        Dictionary<string, Dictionary<ushort, ushort[]>> output)
    {
        if (sub.Length < 6 || BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(0, 2)) != 1)
            return;

        ushort covOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(2, 2));
        ushort seqCount = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(4, 2));
        if (covOff >= sub.Length) return;

        List<ushort> cov = OpenTypeGsubAndMarkParser.ReadCoverageGlyphs(sub[covOff..]);
        int n = Math.Min(cov.Count, (int)seqCount);
        if (n == 0) return;

        if (!output.TryGetValue(tag, out Dictionary<ushort, ushort[]>? targetMap))
        {
            targetMap = [];
            output[tag] = targetMap;
        }

        for (int i = 0; i < n && 6 + (i + 1) * 2 <= sub.Length; i++)
        {
            ushort seqOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(6 + i * 2, 2));
            if (seqOff + 2 > sub.Length) continue;
            ReadOnlySpan<byte> seqSpan = sub[seqOff..];
            ushort glyphCount = BinaryPrimitives.ReadUInt16BigEndian(seqSpan.Slice(0, 2));
            if (glyphCount == 0 || 2 + glyphCount * 2 > seqSpan.Length) continue;

            var rep = new ushort[glyphCount];
            for (int g = 0; g < glyphCount; g++)
                rep[g] = BinaryPrimitives.ReadUInt16BigEndian(seqSpan.Slice(2 + g * 2, 2));
            targetMap[cov[i]] = rep;
        }
    }

    public static void ParseLigatureSubstSubtable(
        ReadOnlySpan<byte> sub,
        string tag,
        Dictionary<string, Dictionary<ushort, List<(ushort[] Tail, ushort LigatureGid)>>> output)
    {
        if (sub.Length < 6 || BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(0, 2)) != 1)
            return;

        ushort covOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(2, 2));
        ushort ligSetCount = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(4, 2));
        if (covOff >= sub.Length) return;

        List<ushort> cov = OpenTypeGsubAndMarkParser.ReadCoverageGlyphs(sub[covOff..]);
        int n = Math.Min(cov.Count, (int)ligSetCount);
        if (n == 0) return;

        if (!output.TryGetValue(tag, out Dictionary<ushort, List<(ushort[] Tail, ushort LigatureGid)>>? byFirst))
        {
            byFirst = [];
            output[tag] = byFirst;
        }

        for (int i = 0; i < n && 6 + (i + 1) * 2 <= sub.Length; i++)
        {
            ushort ligSetOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(6 + i * 2, 2));
            if (ligSetOff + 2 > sub.Length) continue;
            ReadOnlySpan<byte> ligSet = sub[ligSetOff..];
            ushort ligCount = BinaryPrimitives.ReadUInt16BigEndian(ligSet.Slice(0, 2));

            if (!byFirst.TryGetValue(cov[i], out List<(ushort[] Tail, ushort LigatureGid)>? list))
            {
                list = [];
                byFirst[cov[i]] = list;
            }

            for (int l = 0; l < ligCount && 2 + (l + 1) * 2 <= ligSet.Length; l++)
            {
                ushort ligOff = BinaryPrimitives.ReadUInt16BigEndian(ligSet.Slice(2 + l * 2, 2));
                if (ligOff + 4 > ligSet.Length) continue;
                ReadOnlySpan<byte> lig = ligSet[ligOff..];
                ushort ligGlyph = BinaryPrimitives.ReadUInt16BigEndian(lig.Slice(0, 2));
                ushort compCount = BinaryPrimitives.ReadUInt16BigEndian(lig.Slice(2, 2));
                if (compCount < 2 || 4 + (compCount - 1) * 2 > lig.Length) continue;

                var tail = new ushort[compCount - 1];
                for (int c = 0; c < tail.Length; c++)
                    tail[c] = BinaryPrimitives.ReadUInt16BigEndian(lig.Slice(4 + c * 2, 2));
                list.Add((tail, ligGlyph));
            }

            // Longest match first
            list.Sort((a, b) => b.Tail.Length.CompareTo(a.Tail.Length));
        }
    }

    public static void ParseMarkMarkPosFormat1(ReadOnlySpan<byte> sub, Dictionary<uint, (short Dx, short Dy)> output)
    {
        if (sub.Length < 12 || BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(0, 2)) != 1)
            return;

        ushort mark1CovOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(2, 2));
        ushort mark2CovOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(4, 2));
        ushort markClassCount = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(6, 2));
        ushort mark1ArrayOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(8, 2));
        ushort mark2ArrayOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(10, 2));

        if (markClassCount == 0 || mark1CovOff >= sub.Length || mark2CovOff >= sub.Length ||
            mark1ArrayOff + 2 > sub.Length || mark2ArrayOff + 2 > sub.Length)
            return;

        List<ushort> mark1Gids = OpenTypeGsubAndMarkParser.ReadCoverageGlyphs(sub[mark1CovOff..]);
        List<ushort> mark2Gids = OpenTypeGsubAndMarkParser.ReadCoverageGlyphs(sub[mark2CovOff..]);

        ReadOnlySpan<byte> mark1Arr = sub[mark1ArrayOff..];
        ushort mark1Count = BinaryPrimitives.ReadUInt16BigEndian(mark1Arr.Slice(0, 2));
        ReadOnlySpan<byte> mark2Arr = sub[mark2ArrayOff..];
        ushort mark2Count = BinaryPrimitives.ReadUInt16BigEndian(mark2Arr.Slice(0, 2));

        int usableMark1 = Math.Min(mark1Gids.Count, (int)mark1Count);
        int usableMark2 = Math.Min(mark2Gids.Count, (int)mark2Count);

        for (int m1i = 0; m1i < usableMark1 && 2 + (m1i + 1) * 4 <= mark1Arr.Length; m1i++)
        {
            ushort markClass = BinaryPrimitives.ReadUInt16BigEndian(mark1Arr.Slice(2 + m1i * 4, 2));
            ushort m1AnchorOff = BinaryPrimitives.ReadUInt16BigEndian(mark1Arr.Slice(2 + m1i * 4 + 2, 2));
            if (markClass >= markClassCount || m1AnchorOff + 6 > mark1Arr.Length) continue;
            short m1X = BinaryPrimitives.ReadInt16BigEndian(mark1Arr.Slice(m1AnchorOff + 2, 2));
            short m1Y = BinaryPrimitives.ReadInt16BigEndian(mark1Arr.Slice(m1AnchorOff + 4, 2));
            ushort m1Gid = mark1Gids[m1i];

            for (int m2i = 0; m2i < usableMark2; m2i++)
            {
                int cellOff = 2 + (m2i * markClassCount + markClass) * 2;
                if (cellOff + 2 > mark2Arr.Length) break;
                ushort m2AnchorOff = BinaryPrimitives.ReadUInt16BigEndian(mark2Arr.Slice(cellOff, 2));
                if (m2AnchorOff == 0 || m2AnchorOff + 6 > mark2Arr.Length) continue;

                short m2X = BinaryPrimitives.ReadInt16BigEndian(mark2Arr.Slice(m2AnchorOff + 2, 2));
                short m2Y = BinaryPrimitives.ReadInt16BigEndian(mark2Arr.Slice(m2AnchorOff + 4, 2));
                uint key = ((uint)mark2Gids[m2i] << 16) | m1Gid;
                output[key] = ((short)(m2X - m1X), (short)(m2Y - m1Y));
            }
        }
    }
}
