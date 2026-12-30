using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Morion.Document.Pdf.Fonts;

/// <summary>
/// Built PDF Type0 / CIDFontType2 / FontDescriptor / ToUnicode / FontFile2 artifacts for an embedded TrueType subset.
/// </summary>
internal sealed record PdfEmbeddedFontArtifacts(
    string SubsetFontName,
    string WidthsArray,
    byte[] ToUnicodeCMapBytes,
    byte[] SubsetTtfBytes,
    byte[] CompressedFontFile2Bytes,
    int Ascent1000,
    int Descent1000,
    int CapHeight1000,
    int StemV,
    double ItalicAngle,
    uint Flags,
    int BBoxXMin1000,
    int BBoxYMin1000,
    int BBoxXMax1000,
    int BBoxYMax1000,
    bool IsCffOpenType = false)
{
    public string BuildType0FontDict(int cidFontObjId, int toUnicodeObjId) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"<< /Type /Font /Subtype /Type0 /BaseFont /{SubsetFontName} /Encoding /Identity-H /DescendantFonts [ {cidFontObjId} 0 R ] /ToUnicode {toUnicodeObjId} 0 R >>");

    public string BuildCidFontDict(int fontDescriptorObjId) =>
        IsCffOpenType
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"<< /Type /Font /Subtype /CIDFontType0 /BaseFont /{SubsetFontName} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor {fontDescriptorObjId} 0 R /DW 1000 /W {WidthsArray} >>")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /{SubsetFontName} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor {fontDescriptorObjId} 0 R /CIDToGIDMap /Identity /DW 1000 /W {WidthsArray} >>");

    public string BuildFontDescriptorDict(int fontFileObjId) =>
        IsCffOpenType
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"<< /Type /FontDescriptor /FontName /{SubsetFontName} /Flags {Flags} /FontBBox [{BBoxXMin1000} {BBoxYMin1000} {BBoxXMax1000} {BBoxYMax1000}] /ItalicAngle {ItalicAngle.ToString("0.##", CultureInfo.InvariantCulture)} /Ascent {Ascent1000} /Descent {Descent1000} /CapHeight {CapHeight1000} /StemV {StemV} /FontFile3 {fontFileObjId} 0 R >>")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"<< /Type /FontDescriptor /FontName /{SubsetFontName} /Flags {Flags} /FontBBox [{BBoxXMin1000} {BBoxYMin1000} {BBoxXMax1000} {BBoxYMax1000}] /ItalicAngle {ItalicAngle.ToString("0.##", CultureInfo.InvariantCulture)} /Ascent {Ascent1000} /Descent {Descent1000} /CapHeight {CapHeight1000} /StemV {StemV} /FontFile2 {fontFileObjId} 0 R >>");

    public string BuildFontFile2StreamDict() =>
        IsCffOpenType
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"<< /Subtype /CIDFontType0C /Filter /FlateDecode /Length {CompressedFontFile2Bytes.Length} >>")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"<< /Filter /FlateDecode /Length {CompressedFontFile2Bytes.Length} /Length1 {SubsetTtfBytes.Length} >>");
}

/// <summary>
/// Manages embedded TrueType subset font discovery, incremental subset GID encoding for <c>/Identity-H</c>,
/// exact glyph width measurement, <c>/W</c> width array generation, <c>/ToUnicode</c> CMap building, and <c>/FontFile2</c> compression.
/// </summary>
internal sealed class PdfEmbeddedFontManager
{
    private static readonly Lazy<ParsedTrueTypeFont?> CachedSystemCjkFont = new(LoadSystemCjkFontCore, isThreadSafe: true);

    private readonly List<ushort> _orderedOldGids = [0];
    private readonly Dictionary<ushort, ushort> _oldGidToSubsetGid = new() { [0] = 0 };
    private readonly Dictionary<int, ushort> _codePointToSubsetGid = [];
    private readonly Dictionary<ushort, int[]> _subsetGidToCodePoints = [];

    private PdfEmbeddedFontManager(ParsedTrueTypeFont? font) => Font = font;

    public ParsedTrueTypeFont? Font { get; }
    public bool HasEmbeddedFont => Font is not null;
    public bool HasUsedGlyphs => _orderedOldGids.Count > 1;
    public int UsedGlyphCount => _orderedOldGids.Count;

    public static PdfEmbeddedFontManager CreateEmpty() => new(null);

    public static PdfEmbeddedFontManager Create(byte[]? explicitFontBytes = null, bool autoDiscoverSystemFont = true, int faceIndex = 0)
    {
        if (explicitFontBytes is { Length: > 0 })
            return new PdfEmbeddedFontManager(TrueTypeFontParser.TryParse(explicitFontBytes, faceIndex, out ParsedTrueTypeFont? parsed) ? parsed : null);
        return new PdfEmbeddedFontManager(autoDiscoverSystemFont ? CachedSystemCjkFont.Value : null);
    }

    public static PdfEmbeddedFontManager CreateFromFile(string fontPath, int faceIndex = 0) =>
        string.IsNullOrWhiteSpace(fontPath) || !File.Exists(fontPath)
            ? new PdfEmbeddedFontManager(null)
            : Create(File.ReadAllBytes(fontPath), autoDiscoverSystemFont: false, faceIndex: faceIndex);

    public static string? TryDiscoverSystemCjkFontPath()
    {
        foreach (string candidate in GetSystemFontCandidates())
            if (File.Exists(candidate)) return candidate;
        return null;
    }

    public static byte[]? TryDiscoverSystemCjkFontBytes()
    {
        string? path = TryDiscoverSystemCjkFontPath();
        return path is null ? null : File.ReadAllBytes(path);
    }

    public bool CanEncodeChar(int codePoint) => Font is not null && Font.TryGetGlyphId(codePoint, out _);

    public bool CanEncode(string text)
    {
        if (Font is null || string.IsNullOrEmpty(text)) return false;
        foreach (Rune rune in text.EnumerateRunes())
            if (rune.Value >= 0x20 && !Font.TryGetGlyphId(rune.Value, out _)) return false;
        return true;
    }

    public ushort RegisterCodePoint(int codePoint)
    {
        if (Font is null) return 0;
        if (_codePointToSubsetGid.TryGetValue(codePoint, out ushort existing)) return existing;

        ushort oldGid = Font.GetGlyphId(codePoint);
        ushort mappedGid = RegisterDirectGlyph(oldGid, codePoint);
        _codePointToSubsetGid[codePoint] = mappedGid;
        return mappedGid;
    }

    public ushort RegisterDirectGlyph(ushort oldGid, int sourceCodePoint, int[]? extraCodePoints = null)
    {
        if (Font is null) return 0;
        if (!_oldGidToSubsetGid.TryGetValue(oldGid, out ushort subsetGid))
        {
            subsetGid = Font.IsCffOpenType ? oldGid : (ushort)_orderedOldGids.Count;
            _orderedOldGids.Add(oldGid);
            _oldGidToSubsetGid[oldGid] = subsetGid;
        }

        if (subsetGid != 0 && sourceCodePoint > 0)
        {
            if (extraCodePoints is not { Length: > 0 } && oldGid == Font.GetGlyphId(sourceCodePoint))
            {
                _codePointToSubsetGid.TryAdd(sourceCodePoint, subsetGid);
            }
            if (!_subsetGidToCodePoints.ContainsKey(subsetGid))
            {
                if (extraCodePoints is { Length: > 0 })
                {
                    int[] combined = new int[1 + extraCodePoints.Length];
                    combined[0] = sourceCodePoint;
                    Array.Copy(extraCodePoints, 0, combined, 1, extraCodePoints.Length);
                    _subsetGidToCodePoints[subsetGid] = combined;
                }
                else
                {
                    _subsetGidToCodePoints[subsetGid] = [sourceCodePoint];
                }
            }
        }
        return subsetGid;
    }

    /// <summary>
    /// Registers every Unicode scalar value in <paramref name="text"/> and returns an uppercase
    /// 16-bit big-endian subset GID hex sequence (without angle brackets) for <c>/Identity-H</c>.
    /// </summary>
    public string EncodeToSubsetGidHex(string text)
    {
        if (Font is null || string.IsNullOrEmpty(text)) return string.Empty;
        var sb = new StringBuilder(text.Length * 4);
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (rune.Value < 0x20) continue;
            AppendHex4(sb, RegisterCodePoint(rune.Value));
        }

        return sb.ToString();
    }

    private static void AppendHex4(StringBuilder sb, int val)
    {
        const string Hex = "0123456789ABCDEF";
        sb.Append(Hex[(val >> 12) & 0xF])
          .Append(Hex[(val >> 8) & 0xF])
          .Append(Hex[(val >> 4) & 0xF])
          .Append(Hex[val & 0xF]);
    }

    public string EncodeToPdfHexString(string text) => "<" + EncodeToSubsetGidHex(text) + ">";

    /// <summary>
    /// Formats a <c>Tj</c> or kerned <c>TJ</c> PDF text operator (without font selection prefix) for <paramref name="text"/>.
    /// In PDF <c>TJ</c>, negative numbers move subsequent glyphs right; positive numbers tighten kerning leftward.
    /// </summary>
    public string BuildPdfTextShowOperator(
        string text,
        bool enableKerning = true,
        PdfOpenTypeFeatures openTypeFeatures = PdfOpenTypeFeatures.None,
        bool enableLigatures = false,
        double fontSizePt = 12.0)
    {
        if (Font is null || string.IsNullOrEmpty(text)) return "<> Tj";
        var sb = new StringBuilder(text.Length * 4 + 8);
        AppendPdfTextShowOperator(sb, text, enableKerning, openTypeFeatures, enableLigatures, fontSizePt);
        return sb.ToString();
    }

    public void AppendPdfTextShowOperator(
        StringBuilder sb,
        string text,
        bool enableKerning = true,
        PdfOpenTypeFeatures openTypeFeatures = PdfOpenTypeFeatures.None,
        bool enableLigatures = false,
        double fontSizePt = 12.0)
    {
        if (Font is null || string.IsNullOrEmpty(text))
        {
            sb.Append("<> Tj");
            return;
        }

        bool useSeqSubst = Font.FeatureTable.HasAnyMultipleSubstitutions ||
            (Font.FeatureTable.HasAnyLigatureSubstitutions &&
             (enableLigatures ||
              openTypeFeatures.HasFlag(PdfOpenTypeFeatures.DiscretionaryLigatures) ||
              openTypeFeatures.HasFlag(PdfOpenTypeFeatures.ComplexScriptShaping)));

        bool useMarkPos = openTypeFeatures.HasFlag(PdfOpenTypeFeatures.MarkPositioning) ||
                          openTypeFeatures.HasFlag(PdfOpenTypeFeatures.MarkToMark);

        if (useSeqSubst || useMarkPos)
        {
            AppendPdfTextShowOperatorShaped(sb, text, enableKerning, openTypeFeatures, enableLigatures, fontSizePt, useSeqSubst, useMarkPos);
            return;
        }

        int maxRunes = text.Length;
        int[]? rentedRunes = maxRunes > 64 ? ArrayPool<int>.Shared.Rent(maxRunes) : null;
        ushort[]? rentedGids = maxRunes > 64 ? ArrayPool<ushort>.Shared.Rent(maxRunes) : null;
        try
        {
            Span<int> runes = rentedRunes is not null ? rentedRunes.AsSpan(0, maxRunes) : stackalloc int[maxRunes];
            Span<ushort> oldGids = rentedGids is not null ? rentedGids.AsSpan(0, maxRunes) : stackalloc ushort[maxRunes];
            int count = 0;
            foreach (Rune rune in text.EnumerateRunes())
            {
                if (rune.Value >= 0x20)
                {
                    runes[count] = rune.Value;
                    ushort rawGid = Font.GetGlyphId(rune.Value);
                    oldGids[count] = openTypeFeatures != PdfOpenTypeFeatures.None
                        ? Font.FeatureTable.ApplyFeatureChain(rawGid, openTypeFeatures)
                        : rawGid;
                    count++;
                }
            }

            if (count == 0)
            {
                sb.Append("<> Tj");
                return;
            }

            if (!enableKerning || !Font.HasKerningPairs || count <= 1)
            {
                sb.Append('<');
                for (int i = 0; i < count; i++)
                    AppendHex4(sb, RegisterDirectGlyph(oldGids[i], runes[i], extraCodePoints: null));
                sb.Append("> Tj");
                return;
            }

            int adjCount = count - 1;
            int[]? rentedAdj = adjCount > 64 ? ArrayPool<int>.Shared.Rent(adjCount) : null;
            try
            {
                Span<int> adjustments = rentedAdj is not null ? rentedAdj.AsSpan(0, adjCount) : stackalloc int[adjCount];
                bool anyKern = false;
                for (int i = 0; i < adjCount; i++)
                {
                    int adj = Font.GetKerningAdjustment1000(oldGids[i], oldGids[i + 1]);
                    adjustments[i] = adj;
                    if (adj != 0) anyKern = true;
                }

                if (!anyKern)
                {
                    sb.Append('<');
                    for (int i = 0; i < count; i++)
                        AppendHex4(sb, RegisterDirectGlyph(oldGids[i], runes[i], extraCodePoints: null));
                    sb.Append("> Tj");
                    return;
                }

                sb.Append("[ <");
                Span<char> numBuf = stackalloc char[16];
                for (int i = 0; i < count; i++)
                {
                    AppendHex4(sb, RegisterDirectGlyph(oldGids[i], runes[i], extraCodePoints: null));
                    if (i < adjCount && adjustments[i] != 0)
                    {
                        sb.Append("> ");
                        if ((-adjustments[i]).TryFormat(numBuf, out int nw, provider: CultureInfo.InvariantCulture))
                            sb.Append(numBuf[..nw]);
                        else
                            sb.Append((-adjustments[i]).ToString(CultureInfo.InvariantCulture));
                        sb.Append(" <");
                    }
                }
                sb.Append("> ] TJ");
            }
            finally
            {
                if (rentedAdj is not null)
                    ArrayPool<int>.Shared.Return(rentedAdj);
            }
        }
        finally
        {
            if (rentedRunes is not null)
                ArrayPool<int>.Shared.Return(rentedRunes);
            if (rentedGids is not null)
                ArrayPool<ushort>.Shared.Return(rentedGids);
        }
    }

    private void AppendPdfTextShowOperatorShaped(
        StringBuilder sb,
        string text,
        bool enableKerning,
        PdfOpenTypeFeatures openTypeFeatures,
        bool enableLigatures,
        double fontSizePt,
        bool useSeqSubst,
        bool useMarkPos)
    {
        var runes = new List<int>(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
            if (rune.Value >= 0x20) runes.Add(rune.Value);

        if (runes.Count == 0)
        {
            sb.Append("<> Tj");
            return;
        }

        var rawGids = new ushort[runes.Count];
        for (int i = 0; i < runes.Count; i++)
            rawGids[i] = Font!.GetGlyphId(runes[i]);

        ushort[] oldGids;
        int[]?[]? extraCodePoints = null;

        if (useSeqSubst)
        {
            List<SubstitutedGlyphEntry> seq = Font!.FeatureTable.ApplySequenceSubstitutions(
                runes, rawGids, openTypeFeatures, enableLigatures);
            runes = new List<int>(seq.Count);
            oldGids = new ushort[seq.Count];
            extraCodePoints = new int[]?[seq.Count];
            for (int i = 0; i < seq.Count; i++)
            {
                runes.Add(seq[i].SourceCodePoint);
                oldGids[i] = seq[i].GlyphId;
                extraCodePoints[i] = seq[i].ExtraCodePoints;
            }
        }
        else
        {
            oldGids = new ushort[runes.Count];
            for (int i = 0; i < runes.Count; i++)
            {
                oldGids[i] = openTypeFeatures != PdfOpenTypeFeatures.None
                    ? Font!.FeatureTable.ApplyFeatureChain(rawGids[i], openTypeFeatures)
                    : rawGids[i];
            }
        }

        if (useMarkPos)
        {
            sb.Append(BuildOpenTypeShapedShowOperators(runes, oldGids, extraCodePoints, enableKerning, openTypeFeatures, fontSizePt));
            return;
        }

        if (!enableKerning || !Font!.HasKerningPairs || runes.Count <= 1)
        {
            sb.Append('<');
            for (int i = 0; i < runes.Count; i++)
                AppendHex4(sb, RegisterDirectGlyph(oldGids[i], runes[i], extraCodePoints?[i]));
            sb.Append("> Tj");
            return;
        }

        var adjustments = new int[runes.Count - 1];
        bool anyKern = false;
        for (int i = 0; i < runes.Count - 1; i++)
        {
            int adj = Font.GetKerningAdjustment1000(oldGids[i], oldGids[i + 1]);
            adjustments[i] = adj;
            if (adj != 0) anyKern = true;
        }

        if (!anyKern)
        {
            sb.Append('<');
            for (int i = 0; i < runes.Count; i++)
                AppendHex4(sb, RegisterDirectGlyph(oldGids[i], runes[i], extraCodePoints?[i]));
            sb.Append("> Tj");
            return;
        }

        sb.Append("[ <");
        for (int i = 0; i < runes.Count; i++)
        {
            AppendHex4(sb, RegisterDirectGlyph(oldGids[i], runes[i], extraCodePoints?[i]));
            if (i < adjustments.Length && adjustments[i] != 0)
                sb.Append("> ").Append((-adjustments[i]).ToString(CultureInfo.InvariantCulture)).Append(" <");
        }
        sb.Append("> ] TJ");
    }

    private string BuildOpenTypeShapedShowOperators(
        List<int> runes,
        ushort[] oldGids,
        int[]?[]? extraCodePoints,
        bool enableKerning,
        PdfOpenTypeFeatures openTypeFeatures,
        double fontSizePt)
    {
        double effFontSizePt = Math.Max(0.1, fontSizePt);
        var sb = new StringBuilder(runes.Count * 16);
        ushort lastBaseGid = 0;
        int lastBaseAdv1000 = 0;
        ushort lastMarkGid = 0;
        int lastMarkCp = 0;
        int lastMarkDx1000 = 0;
        double lastMarkDyEm = 0.0;
        var batch = new StringBuilder();

        void FlushBatch()
        {
            if (batch.Length == 0) return;
            sb.Append('<').Append(batch).Append("> Tj ");
            batch.Clear();
        }

        for (int i = 0; i < runes.Count; i++)
        {
            int cp = runes[i];
            ushort gid = oldGids[i];
            int[]? extras = extraCodePoints?[i];
            bool isMark = (cp is >= 0x0300 and <= 0x036F) ||
                          PdfComplexScriptShaper.IsCombiningClusterMark(cp);

            if (isMark && lastBaseGid != 0 && Font is not null)
            {
                FlushBatch();
                int markAdv1000 = Font.GetAdvanceWidth1000(gid);
                int dx1000;
                double dyEm;

                if (lastMarkGid != 0 && openTypeFeatures.HasFlag(PdfOpenTypeFeatures.MarkToMark) &&
                    Font.FeatureTable.TryGetMarkToMarkOffset(lastMarkGid, gid, out short mkmkDx, out short mkmkDy))
                {
                    dx1000 = lastMarkDx1000 + Font.ScaleTo1000(mkmkDx);
                    dyEm = lastMarkDyEm + mkmkDy / Math.Max(1.0, Font.UnitsPerEm);
                }
                else if (lastMarkGid != 0 &&
                         PdfComplexScriptShaper.IsThaiAboveVowel(lastMarkCp) &&
                         PdfComplexScriptShaper.IsThaiToneMark(cp))
                {
                    // 無 GPOS mkmk 表時，對「泰語上位母音 + 聲調符號」提供確定性 +0.26 em 垂直疊加抬升
                    dx1000 = lastMarkDx1000;
                    dyEm = Math.Max(lastMarkDyEm + 0.26, 0.26);
                }
                else
                {
                    short dxDesign = 0, dyDesign = 0;
                    bool hasGpos = Font.FeatureTable.TryGetMarkOffset(lastBaseGid, gid, out dxDesign, out dyDesign);
                    dx1000 = hasGpos ? Font.ScaleTo1000(dxDesign) : (lastBaseAdv1000 / 2 - markAdv1000 / 2);
                    dyEm = dyDesign / Math.Max(1.0, Font.UnitsPerEm);
                }

                int tjShift = lastBaseAdv1000 - dx1000;
                // ISO 32000-1 §9.3.7: Ts takes unscaled text space units (points), not ems
                double dyPt = dyEm * effFontSizePt;

                if (Math.Abs(dyPt) > 0.001)
                    sb.Append(CultureInfo.InvariantCulture, $"{dyPt:0.###} Ts ");
                sb.Append("[ ").Append(tjShift.ToString(CultureInfo.InvariantCulture))
                  .Append(" <").Append(RegisterDirectGlyph(gid, cp, extras).ToString("X4", CultureInfo.InvariantCulture)).Append("> ");
                int restore = markAdv1000 - tjShift;
                if (restore != 0) sb.Append(restore.ToString(CultureInfo.InvariantCulture)).Append(' ');
                sb.Append("] TJ ");
                if (Math.Abs(dyPt) > 0.001)
                    sb.Append("0 Ts ");

                lastMarkGid = gid;
                lastMarkCp = cp;
                lastMarkDx1000 = dx1000;
                lastMarkDyEm = dyEm;
                continue;
            }

            if (enableKerning && Font is not null && Font.HasKerningPairs && i > 0)
            {
                int kern = Font.GetKerningAdjustment1000(oldGids[i - 1], gid);
                if (kern != 0)
                {
                    FlushBatch();
                    sb.Append(CultureInfo.InvariantCulture, $"[ {-kern} <{RegisterDirectGlyph(gid, cp, extras):X4}> ] TJ ");
                    lastBaseGid = gid;
                    lastBaseAdv1000 = Font.GetAdvanceWidth1000(gid);
                    lastMarkGid = 0;
                    lastMarkCp = 0;
                    lastMarkDx1000 = 0;
                    lastMarkDyEm = 0.0;
                    continue;
                }
            }

            batch.Append(RegisterDirectGlyph(gid, cp, extras).ToString("X4", CultureInfo.InvariantCulture));
            if (!isMark)
            {
                lastBaseGid = gid;
                lastBaseAdv1000 = Font?.GetAdvanceWidth1000(gid) ?? 500;
                lastMarkGid = 0;
                lastMarkCp = 0;
                lastMarkDx1000 = 0;
                lastMarkDyEm = 0.0;
            }
        }

        FlushBatch();
        return sb.Length > 0 ? sb.ToString().TrimEnd() : "<> Tj";
    }

    public double MeasureCharWidthPt(int codePoint, double fontSizePt)
    {
        if (codePoint < 0x20) return 0.0;
        if (Font is null) return codePoint >= 0x80 ? fontSizePt : fontSizePt * 0.55;
        return Font.GetCodePointWidth1000(codePoint) * fontSizePt / 1000.0;
    }

    public double MeasureTextWidthPt(string text, double fontSizePt, bool enableKerning = false)
    {
        if (string.IsNullOrEmpty(text)) return 0.0;
        double total = 0.0;
        int prevCp = -1;
        foreach (Rune rune in text.EnumerateRunes())
        {
            total += MeasureCharWidthPt(rune.Value, fontSizePt);
            if (enableKerning && Font is not null && prevCp >= 0x20 && rune.Value >= 0x20)
                total += Font.GetKerningCodePointAdjustment1000(prevCp, rune.Value) * fontSizePt / 1000.0;
            prevCp = rune.Value;
        }
        return Math.Max(0.0, total);
    }

    public PdfEmbeddedFontArtifacts BuildEmbeddedFontArtifacts()
    {
        if (Font is null) throw new InvalidOperationException("No embedded TrueType font is loaded.");

        if (Font.IsCffOpenType)
        {
            // Full unsubsetted CFF table is embedded — per ISO 32000-1 §9.6.4, do not prepend a subset tag prefix.
            byte[] cffBytes = Font.GetTableSpan("CFF ").ToArray();
            string fullFontName = Font.PostScriptName;
            return new PdfEmbeddedFontArtifacts(
                fullFontName,
                BuildCffWidthsArray(Font, _orderedOldGids),
                BuildSubsetToUnicodeCMap(_subsetGidToCodePoints),
                cffBytes,
                CompressZlib(cffBytes),
                Font.Ascent1000,
                Font.Descent1000,
                Font.CapHeight1000,
                Font.StemV,
                Font.ItalicAngle,
                Font.Flags,
                Font.BBoxXMin1000,
                Font.BBoxYMin1000,
                Font.BBoxXMax1000,
                Font.BBoxYMax1000,
                IsCffOpenType: true);
        }

        TrueTypeSubsetResult subset = TrueTypeFontSubsetter.CreateSubsetWithGlyphOrder(Font, _orderedOldGids, _codePointToSubsetGid);
        string subsetFontName = ComputeDeterministicSubsetTag(Font.PostScriptName, subset.NewGidToOldGid) + "+" + Font.PostScriptName;

        return new PdfEmbeddedFontArtifacts(
            subsetFontName,
            BuildWidthsArray(subset),
            BuildSubsetToUnicodeCMap(_subsetGidToCodePoints),
            subset.FontBytes,
            CompressZlib(subset.FontBytes),
            Font.Ascent1000,
            Font.Descent1000,
            Font.CapHeight1000,
            Font.StemV,
            Font.ItalicAngle,
            Font.Flags,
            Font.BBoxXMin1000,
            Font.BBoxYMin1000,
            Font.BBoxXMax1000,
            Font.BBoxYMax1000,
            IsCffOpenType: false);
    }

    private static string BuildCffWidthsArray(ParsedTrueTypeFont font, List<ushort> usedOldGids)
    {
        var sorted = new List<ushort>(usedOldGids.Count);
        var seen = new HashSet<ushort>();
        foreach (ushort gid in usedOldGids)
        {
            if (seen.Add(gid)) sorted.Add(gid);
        }
        sorted.Sort();

        var sb = new StringBuilder(sorted.Count * 10 + 8);
        sb.Append('[');
        foreach (ushort gid in sorted)
            sb.Append(CultureInfo.InvariantCulture, $" {gid} [ {font.GetAdvanceWidth1000(gid)} ]");
        sb.Append(" ]");
        return sb.ToString();
    }

    /// <summary>
    /// Builds a spec-compliant <c>/ToUnicode</c> CMap stream for fallback <c>/MSung-Light</c> (<c>/UniCNS-UTF16-H</c>).
    /// </summary>
    public static byte[] BuildUniCnsToUnicodeCMap()
    {
        var sb = new StringBuilder(4096);
        sb.Append(
            "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n" +
            "/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n" +
            "/CMapName /Morion-UniCNS-UCS def\n/CMapType 2 def\n" +
            "1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");

        for (int hi = 0; hi < 256;)
        {
            int count = Math.Min(100, 256 - hi);
            sb.Append(CultureInfo.InvariantCulture, $"{count} beginbfrange\n");
            for (int k = 0; k < count; k++, hi++)
                sb.Append(CultureInfo.InvariantCulture, $"<{hi:X2}00> <{hi:X2}FF> <{hi:X2}00>\n");
            sb.Append("endbfrange\n");
        }

        sb.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static string BuildWidthsArray(TrueTypeSubsetResult subset)
    {
        var sb = new StringBuilder(subset.NewGidToOldGid.Count * 6 + 16);
        sb.Append("[ 0 [");
        for (int newGid = 0; newGid < subset.NewGidToOldGid.Count; newGid++)
        {
            int w = subset.NewGidToAdvanceWidth1000.TryGetValue((ushort)newGid, out int width) ? width : 1000;
            sb.Append(' ').Append(w.ToString(CultureInfo.InvariantCulture));
        }

        sb.Append(" ] ]");
        return sb.ToString();
    }

    private static byte[] BuildSubsetToUnicodeCMap(Dictionary<ushort, int[]> subsetGidToCodePoints)
    {
        var entries = new List<(ushort Gid, int[] CodePoints)>(subsetGidToCodePoints.Count);
        foreach (KeyValuePair<ushort, int[]> kvp in subsetGidToCodePoints) entries.Add((kvp.Key, kvp.Value));
        entries.Sort(static (a, b) => a.Gid.CompareTo(b.Gid));

        var sb = new StringBuilder(entries.Count * 24 + 256);
        sb.Append(
            "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n" +
            "/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n" +
            "/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n" +
            "1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");

        for (int idx = 0; idx < entries.Count;)
        {
            int batch = Math.Min(100, entries.Count - idx);
            sb.Append(CultureInfo.InvariantCulture, $"{batch} beginbfchar\n");
            for (int k = 0; k < batch; k++, idx++)
            {
                (ushort gid, int[] cps) = entries[idx];
                sb.Append(CultureInfo.InvariantCulture, $"<{gid:X4}> <");
                for (int c = 0; c < cps.Length; c++)
                {
                    int cp = cps[c];
                    if (cp <= 0xFFFF)
                    {
                        sb.Append(cp.ToString("X4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        int adj = cp - 0x10000;
                        sb.Append(CultureInfo.InvariantCulture, $"{0xD800 + (adj >> 10):X4}{0xDC00 + (adj & 0x3FF):X4}");
                    }
                }

                sb.Append(">\n");
            }

            sb.Append("endbfchar\n");
        }

        sb.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static string ComputeDeterministicSubsetTag(string postScriptName, IReadOnlyList<ushort> newGidToOldGid)
    {
        var sb = new StringBuilder(postScriptName.Length + newGidToOldGid.Count * 5);
        sb.Append(postScriptName);
        foreach (ushort oldGid in newGidToOldGid) sb.Append(':').Append(oldGid.ToString(CultureInfo.InvariantCulture));
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        Span<char> tag = stackalloc char[6];
        for (int i = 0; i < 6; i++) tag[i] = (char)('A' + (hash[i] % 26));
        return new string(tag);
    }

    private static ParsedTrueTypeFont? LoadSystemCjkFontCore()
    {
        foreach (string candidate in GetSystemFontCandidates())
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                if (TrueTypeFontParser.TryParse(File.ReadAllBytes(candidate), 0, out ParsedTrueTypeFont? parsed) && parsed is not null)
                    return parsed;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        return null;
    }

    private static string[] GetSystemFontCandidates()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            string fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            return
            [
                Path.Combine(fontsDir, "msjh.ttc"), Path.Combine(fontsDir, "mingliu.ttc"),
                Path.Combine(fontsDir, "simsun.ttc"), Path.Combine(fontsDir, "msyh.ttc"),
                Path.Combine(fontsDir, "malgun.ttf"), Path.Combine(fontsDir, "msgothic.ttc"),
                Path.Combine(fontsDir, "arialuni.ttf")
            ];
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return ["/System/Library/Fonts/PingFang.ttc", "/System/Library/Fonts/STHeiti Light.ttc", "/System/Library/Fonts/Hiragino Sans GB.ttc", "/Library/Fonts/Arial Unicode.ttf"];

        return
        [
            "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc",
            "/usr/share/fonts/noto-cjk/NotoSansCJK-Regular.ttc",
            "/usr/share/fonts/truetype/noto/NotoSansCJK-Regular.ttc",
            "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc",
            "/usr/share/fonts/truetype/wqy/wqy-microhei.ttc",
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
        ];
    }

    private static byte[] CompressZlib(byte[] raw)
    {
        using var ms = new MemoryStream(Math.Max(256, raw.Length / 2));
        using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }
}
