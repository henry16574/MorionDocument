using System;
using System.Collections.Generic;

namespace Morion.Document.Pdf.Fonts;

/// <summary>
/// Typographic OpenType feature flags supported for glyph substitution (<c>GSUB</c>)
/// and combining mark attachment positioning (<c>GPOS</c>) in PDF text spans.
/// </summary>
[Flags]
public enum PdfOpenTypeFeatures
{
    /// <summary>No extra OpenType substitution or mark-positioning features requested.</summary>
    None = 0,
    /// <summary>Enables tabular (fixed-width) numerals via OpenType <c>tnum</c>.</summary>
    TabularNumbers = 1 << 0,
    /// <summary>Enables typographic small capitals via OpenType <c>smcp</c> (with deterministic 0.78× uppercase fallback).</summary>
    SmallCaps = 1 << 1,
    /// <summary>Enables oldstyle (text) figures via OpenType <c>onum</c>.</summary>
    OldstyleFigures = 1 << 2,
    /// <summary>Enables slashed zero glyphs via OpenType <c>zero</c>.</summary>
    SlashedZero = 1 << 3,
    /// <summary>Enables <c>GPOS</c> Mark-to-Base (<c>mark</c>) diacritic anchor positioning.</summary>
    MarkPositioning = 1 << 4,
    /// <summary>Enables discretionary <c>GSUB</c> ligatures (<c>dlig</c> / <c>clig</c>).</summary>
    DiscretionaryLigatures = 1 << 5,
    /// <summary>Enables <c>GPOS</c> Mark-to-Mark (<c>mkmk</c>) stacked diacritic/tone positioning.</summary>
    MarkToMark = 1 << 6,
    /// <summary>Enables complex-script <c>GSUB</c> contextual decomposition/conjunct ligatures (<c>ccmp</c>, <c>rlig</c>, <c>akhn</c>, <c>cjct</c>).</summary>
    ComplexScriptShaping = 1 << 7,
    /// <summary>Enables all supported OpenType typography features.</summary>
    All = TabularNumbers | SmallCaps | OldstyleFigures | SlashedZero | MarkPositioning |
          DiscretionaryLigatures | MarkToMark | ComplexScriptShaping
}

/// <summary>
/// Represents a glyph sequence entry produced after OpenType <c>GSUB</c> single, multiple, and ligature substitutions.
/// </summary>
internal readonly record struct SubstitutedGlyphEntry(ushort GlyphId, int SourceCodePoint, int[]? ExtraCodePoints = null);

/// <summary>
/// Immutable lookup table containing parsed OpenType <c>GSUB</c> rules
/// (LookupType 1 SingleSubst, LookupType 2 MultipleSubst, LookupType 4 LigatureSubst)
/// and <c>GPOS</c> Mark-to-Base (<c>mark</c>) / Mark-to-Mark (<c>mkmk</c>) offsets.
/// </summary>
internal sealed class OpenTypeFeatureTable
{
    public static readonly OpenTypeFeatureTable Empty = new(
        new Dictionary<string, Dictionary<ushort, ushort>>(StringComparer.OrdinalIgnoreCase),
        new Dictionary<uint, (short Dx, short Dy)>());

    private readonly IReadOnlyDictionary<string, Dictionary<ushort, ushort>> _gsubSingle;
    private readonly IReadOnlyDictionary<string, Dictionary<ushort, ushort[]>> _gsubMultiple;
    private readonly IReadOnlyDictionary<string, Dictionary<ushort, List<(ushort[] Tail, ushort LigatureGid)>>> _gsubLigatures;
    private readonly IReadOnlyDictionary<uint, (short Dx, short Dy)> _markToBaseOffsets;
    private readonly IReadOnlyDictionary<uint, (short Dx, short Dy)> _markToMarkOffsets;

    public OpenTypeFeatureTable(
        IReadOnlyDictionary<string, Dictionary<ushort, ushort>> gsubSingle,
        IReadOnlyDictionary<uint, (short Dx, short Dy)> markToBaseOffsets)
        : this(
            gsubSingle,
            new Dictionary<string, Dictionary<ushort, ushort[]>>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, Dictionary<ushort, List<(ushort[] Tail, ushort LigatureGid)>>>(StringComparer.OrdinalIgnoreCase),
            markToBaseOffsets,
            new Dictionary<uint, (short Dx, short Dy)>())
    {
    }

    public OpenTypeFeatureTable(
        IReadOnlyDictionary<string, Dictionary<ushort, ushort>> gsubSingle,
        IReadOnlyDictionary<string, Dictionary<ushort, ushort[]>> gsubMultiple,
        IReadOnlyDictionary<string, Dictionary<ushort, List<(ushort[] Tail, ushort LigatureGid)>>> gsubLigatures,
        IReadOnlyDictionary<uint, (short Dx, short Dy)> markToBaseOffsets,
        IReadOnlyDictionary<uint, (short Dx, short Dy)> markToMarkOffsets)
    {
        _gsubSingle = gsubSingle;
        _gsubMultiple = gsubMultiple;
        _gsubLigatures = gsubLigatures;
        _markToBaseOffsets = markToBaseOffsets;
        _markToMarkOffsets = markToMarkOffsets;
    }

    public bool HasAnyGsubSubstitutions => _gsubSingle.Count > 0 || _gsubMultiple.Count > 0 || _gsubLigatures.Count > 0;
    public bool HasAnyMultipleSubstitutions => _gsubMultiple.Count > 0;
    public bool HasAnyLigatureSubstitutions => _gsubLigatures.Count > 0;
    public bool HasAnyMarkOffsets => _markToBaseOffsets.Count > 0;
    public bool HasAnyMarkToMarkOffsets => _markToMarkOffsets.Count > 0;

    public bool TrySubstituteGid(string featureTag, ushort glyphId, out ushort substitutedGlyphId)
    {
        if (_gsubSingle.TryGetValue(featureTag, out Dictionary<ushort, ushort>? map) &&
            map.TryGetValue(glyphId, out substitutedGlyphId))
        {
            return true;
        }
        substitutedGlyphId = glyphId;
        return false;
    }

    public bool TryGetMultipleSubstitution(string featureTag, ushort glyphId, out ushort[]? replacementGids)
    {
        if (_gsubMultiple.TryGetValue(featureTag, out Dictionary<ushort, ushort[]>? map) &&
            map.TryGetValue(glyphId, out replacementGids) &&
            replacementGids.Length > 0)
        {
            return true;
        }
        replacementGids = null;
        return false;
    }

    public ushort ApplyFeatureChain(ushort glyphId, PdfOpenTypeFeatures features)
    {
        ushort cur = glyphId;
        if (features.HasFlag(PdfOpenTypeFeatures.TabularNumbers) && TrySubstituteGid("tnum", cur, out ushort tnum))
            cur = tnum;
        if (features.HasFlag(PdfOpenTypeFeatures.OldstyleFigures) && TrySubstituteGid("onum", cur, out ushort onum))
            cur = onum;
        if (features.HasFlag(PdfOpenTypeFeatures.SlashedZero) && TrySubstituteGid("zero", cur, out ushort zero))
            cur = zero;
        if (features.HasFlag(PdfOpenTypeFeatures.SmallCaps) && TrySubstituteGid("smcp", cur, out ushort smcp))
            cur = smcp;
        return cur;
    }

    public List<SubstitutedGlyphEntry> ApplySequenceSubstitutions(
        IReadOnlyList<int> codePoints,
        IReadOnlyList<ushort> rawGids,
        PdfOpenTypeFeatures features,
        bool enableStandardLigatures)
    {
        var seq = new List<SubstitutedGlyphEntry>(rawGids.Count);
        for (int i = 0; i < rawGids.Count; i++)
        {
            ushort gid = features != PdfOpenTypeFeatures.None
                ? ApplyFeatureChain(rawGids[i], features)
                : rawGids[i];

            if (features.HasFlag(PdfOpenTypeFeatures.ComplexScriptShaping) &&
                (TryGetMultipleSubstitution("ccmp", gid, out ushort[]? mult) ||
                 TryGetMultipleSubstitution("abvs", gid, out mult) ||
                 TryGetMultipleSubstitution("blws", gid, out mult)) &&
                mult is not null)
            {
                for (int m = 0; m < mult.Length; m++)
                    seq.Add(new SubstitutedGlyphEntry(mult[m], m == 0 ? codePoints[i] : 0));
            }
            else
            {
                seq.Add(new SubstitutedGlyphEntry(gid, codePoints[i]));
            }
        }

        if (_gsubLigatures.Count == 0 || seq.Count <= 1)
            return seq;

        if (features.HasFlag(PdfOpenTypeFeatures.ComplexScriptShaping))
        {
            ApplyLigatureTag(seq, "rlig");
            ApplyLigatureTag(seq, "akhn");
            ApplyLigatureTag(seq, "half");
            ApplyLigatureTag(seq, "cjct");
        }
        if (enableStandardLigatures)
        {
            ApplyLigatureTag(seq, "liga");
            ApplyLigatureTag(seq, "clig");
        }
        if (features.HasFlag(PdfOpenTypeFeatures.DiscretionaryLigatures))
        {
            ApplyLigatureTag(seq, "dlig");
        }

        return seq;
    }

    private void ApplyLigatureTag(List<SubstitutedGlyphEntry> seq, string tag)
    {
        if (!_gsubLigatures.TryGetValue(tag, out Dictionary<ushort, List<(ushort[] Tail, ushort LigatureGid)>>? byFirst))
            return;

        for (int i = 0; i < seq.Count - 1;)
        {
            if (!byFirst.TryGetValue(seq[i].GlyphId, out List<(ushort[] Tail, ushort LigatureGid)>? candidates))
            {
                i++;
                continue;
            }

            bool matched = false;
            foreach ((ushort[] tail, ushort ligGid) in candidates)
            {
                if (i + tail.Length >= seq.Count) continue;
                bool tailMatch = true;
                for (int t = 0; t < tail.Length; t++)
                {
                    if (seq[i + 1 + t].GlyphId != tail[t]) { tailMatch = false; break; }
                }
                if (tailMatch)
                {
                    var allCps = new List<int>(tail.Length + 2);
                    if (seq[i].SourceCodePoint > 0) allCps.Add(seq[i].SourceCodePoint);
                    if (seq[i].ExtraCodePoints is { Length: > 0 } headExtras) allCps.AddRange(headExtras);
                    for (int t = 0; t < tail.Length; t++)
                    {
                        SubstitutedGlyphEntry comp = seq[i + 1 + t];
                        if (comp.SourceCodePoint > 0) allCps.Add(comp.SourceCodePoint);
                        if (comp.ExtraCodePoints is { Length: > 0 } compExtras) allCps.AddRange(compExtras);
                    }

                    int primaryCp = allCps.Count > 0 ? allCps[0] : seq[i].SourceCodePoint;
                    int[]? extraCps = allCps.Count > 1 ? allCps.GetRange(1, allCps.Count - 1).ToArray() : null;
                    seq.RemoveRange(i + 1, tail.Length);
                    seq[i] = new SubstitutedGlyphEntry(ligGid, primaryCp, extraCps);
                    matched = true;
                    break;
                }
            }

            if (!matched) i++;
        }
    }

    public bool TryGetMarkOffset(ushort baseGlyphId, ushort markGlyphId, out short dxDesignUnits, out short dyDesignUnits)
    {
        uint key = ((uint)baseGlyphId << 16) | markGlyphId;
        if (_markToBaseOffsets.TryGetValue(key, out (short Dx, short Dy) delta))
        {
            dxDesignUnits = delta.Dx;
            dyDesignUnits = delta.Dy;
            return true;
        }
        dxDesignUnits = 0;
        dyDesignUnits = 0;
        return false;
    }

    public bool TryGetMarkToMarkOffset(ushort prevMarkGlyphId, ushort curMarkGlyphId, out short dxDesignUnits, out short dyDesignUnits)
    {
        uint key = ((uint)prevMarkGlyphId << 16) | curMarkGlyphId;
        if (_markToMarkOffsets.TryGetValue(key, out (short Dx, short Dy) delta))
        {
            dxDesignUnits = delta.Dx;
            dyDesignUnits = delta.Dy;
            return true;
        }
        dxDesignUnits = 0;
        dyDesignUnits = 0;
        return false;
    }
}
