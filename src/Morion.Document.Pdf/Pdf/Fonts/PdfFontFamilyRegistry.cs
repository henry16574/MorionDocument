using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Pdf.Fonts;

/// <summary>
/// Raw registration entry describing a named TrueType font face registered on a <see cref="PdfDocumentBuilder"/>.
/// </summary>
internal sealed record PdfRegisteredFontFace(
    string FamilyName,
    byte[] TtfBytes,
    bool Bold,
    bool Italic,
    int FaceIndex = 0);

/// <summary>
/// Active TrueType font face registration backed by an independent <see cref="PdfEmbeddedFontManager"/>
/// so each custom family/style is subsetted independently into its own PDF Type0/CIDFontType2 resource.
/// </summary>
internal sealed class PdfFontFaceSlot
{
    public PdfFontFaceSlot(string resourceName, string familyName, bool bold, bool italic, PdfEmbeddedFontManager manager)
    {
        ResourceName = resourceName;
        FamilyName = familyName;
        Bold = bold;
        Italic = italic;
        Manager = manager;
    }

    public string ResourceName { get; }
    public string FamilyName { get; }
    public bool Bold { get; }
    public bool Italic { get; }
    public PdfEmbeddedFontManager Manager { get; }
}

/// <summary>
/// Multi-font family registry managing independent TrueType subsetting per registered font face
/// (<c>/FC1</c>, <c>/FC2</c>, ...) alongside standard built-in Type1 faces (<c>/F1</c>–<c>/F3</c>,
/// <c>/F6</c>–<c>/F7</c>) and automatic CJK fallback (<c>/F5</c> embedded / <c>/F4</c> <c>/MSung-Light</c>).
/// </summary>
internal sealed class PdfFontFamilyRegistry
{
    private readonly Dictionary<(string Family, bool Bold, bool Italic), PdfFontFaceSlot> _faces = [];
    private readonly List<PdfFontFaceSlot> _orderedFaces = [];

    private PdfFontFamilyRegistry(PdfEmbeddedFontManager fallbackCjkManager, bool requireEmbeddedFonts)
    {
        FallbackCjkManager = fallbackCjkManager;
        RequireEmbeddedFonts = requireEmbeddedFonts;
    }

    public PdfEmbeddedFontManager FallbackCjkManager { get; }
    public bool RequireEmbeddedFonts { get; }
    public bool UsedItalicType1 { get; private set; }
    public bool UsedBoldItalicType1 { get; private set; }
    public IReadOnlyList<PdfFontFaceSlot> RegisteredFaces => _orderedFaces;

    public static PdfFontFamilyRegistry Create(PdfEmbeddedFontManager fallbackCjkManager, bool requireEmbeddedFonts = false)
    {
        ArgumentNullException.ThrowIfNull(fallbackCjkManager);
        return new PdfFontFamilyRegistry(fallbackCjkManager, requireEmbeddedFonts);
    }

    public static PdfFontFamilyRegistry Create(
        byte[]? defaultEmbeddedFontBytes,
        bool autoSystemFontEmbedding,
        IReadOnlyList<PdfRegisteredFontFace> registeredFaces,
        bool requireEmbeddedFonts = false)
    {
        PdfEmbeddedFontManager fallback = PdfEmbeddedFontManager.Create(defaultEmbeddedFontBytes, autoSystemFontEmbedding);
        var registry = new PdfFontFamilyRegistry(fallback, requireEmbeddedFonts);
        for (int i = 0; i < registeredFaces.Count; i++)
        {
            PdfRegisteredFontFace entry = registeredFaces[i];
            registry.Register(entry.FamilyName, entry.TtfBytes, entry.Bold, entry.Italic, entry.FaceIndex);
        }
        return registry;
    }

    public bool Register(string familyName, byte[] ttfBytes, bool bold = false, bool italic = false, int faceIndex = 0)
    {
        if (string.IsNullOrWhiteSpace(familyName) || ttfBytes is not { Length: > 0 })
            return false;

        PdfEmbeddedFontManager manager = PdfEmbeddedFontManager.Create(ttfBytes, autoDiscoverSystemFont: false, faceIndex: faceIndex);
        if (!manager.HasEmbeddedFont)
            return false;

        string normalized = familyName.Trim().ToUpperInvariant();
        var key = (normalized, bold, italic);
        if (_faces.TryGetValue(key, out PdfFontFaceSlot? existing))
        {
            var replacement = new PdfFontFaceSlot(existing.ResourceName, familyName.Trim(), bold, italic, manager);
            _faces[key] = replacement;
            int idx = _orderedFaces.IndexOf(existing);
            if (idx >= 0) _orderedFaces[idx] = replacement;
            return true;
        }

        string resName = string.Create(CultureInfo.InvariantCulture, $"/FC{_orderedFaces.Count + 1}");
        var slot = new PdfFontFaceSlot(resName, familyName.Trim(), bold, italic, manager);
        _faces[key] = slot;
        _orderedFaces.Add(slot);
        return true;
    }

    public bool TryResolve(string? familyName, bool bold, bool italic, out PdfFontFaceSlot? face)
    {
        face = null;
        if (string.IsNullOrWhiteSpace(familyName) || _faces.Count == 0)
            return false;

        string key = familyName.Trim().ToUpperInvariant();
        if (_faces.TryGetValue((key, bold, italic), out face)) return true;
        if (bold && italic && _faces.TryGetValue((key, true, false), out face)) return true;
        if (bold && italic && _faces.TryGetValue((key, false, true), out face)) return true;
        if (_faces.TryGetValue((key, false, false), out face)) return true;
        if (_faces.TryGetValue((key, true, false), out face)) return true;
        if (_faces.TryGetValue((key, false, true), out face)) return true;
        return false;
    }

    public List<PdfFontFaceSlot> GetUsedCustomFaces()
    {
        var used = new List<PdfFontFaceSlot>();
        foreach (PdfFontFaceSlot slot in _orderedFaces)
        {
            if (slot.Manager.HasEmbeddedFont && slot.Manager.HasUsedGlyphs)
                used.Add(slot);
        }
        return used;
    }

    /// <summary>
    /// Appends PDF text-showing operators (<c>Tf</c> + <c>Tj</c>) for <paramref name="text"/> using the
    /// resolved custom TrueType face when available, seamlessly falling back per glyph to built-in Type1
    /// or the automatic CJK embedded/Type0 fallback font.
    /// </summary>
    public void AppendStyledTextOperators(
        StringBuilder sb,
        string text,
        double fontSizePt,
        string? fontFamily,
        bool bold,
        bool italic,
        bool monospace,
        bool enableKerning = true,
        bool enableLigatures = false,
        IReadOnlyList<string>? fallbackFamilies = null,
        PdfOpenTypeFeatures openTypeFeatures = PdfOpenTypeFeatures.None)
    {
        if (string.IsNullOrEmpty(text)) return;

        TryResolve(fontFamily, bold, italic, out PdfFontFaceSlot? customFace);
        if (openTypeFeatures.HasFlag(PdfOpenTypeFeatures.SmallCaps) &&
            !(customFace?.Manager.Font is { } f && f.FeatureTable.TrySubstituteGid("smcp", f.GetGlyphId('a'), out _)))
        {
            AppendSyntheticSmallCapsOperators(
                sb, text, fontSizePt, fontFamily, bold, italic, monospace, enableKerning, enableLigatures,
                fallbackFamilies, openTypeFeatures & ~PdfOpenTypeFeatures.SmallCaps);
            return;
        }

        PdfEmbeddedFontManager? fallbackCjk = FallbackCjkManager.HasEmbeddedFont ? FallbackCjkManager : null;

        text = ShapeTextForRendering(text, customFace?.Manager, fallbackFamilies, bold, italic, fallbackCjk, enableLigatures);

        string asciiFont = ResolveType1FontName(bold, italic, monospace);
        int i = 0;
        while (i < text.Length)
        {
            int cp = DecodeCodePoint(text, i, out int charLen);
            if (cp < 0x20 || cp == 0x7F)
            {
                i += charLen;
                continue;
            }

            if (customFace is not null && customFace.Manager.CanEncodeChar(cp))
            {
                int start = i;
                while (i < text.Length)
                {
                    int curCp = DecodeCodePoint(text, i, out int curLen);
                    if (curCp < 0x20 || curCp == 0x7F || !customFace.Manager.CanEncodeChar(curCp)) break;
                    i += curLen;
                }
                string seg = start == 0 && i == text.Length ? text : text[start..i];
                sb.Append(customFace.ResourceName).Append(' ');
                PdfWriterEngine.AppendNum(sb, fontSizePt);
                sb.Append(" Tf ");
                customFace.Manager.AppendPdfTextShowOperator(sb, seg, enableKerning, openTypeFeatures, enableLigatures, fontSizePt);
                sb.Append('\n');
                continue;
            }

            if (TryResolveFallbackFace(cp, fontFamily, bold, italic, fallbackFamilies, out PdfFontFaceSlot? fbFace) && fbFace is not null)
            {
                int start = i;
                while (i < text.Length)
                {
                    int curCp = DecodeCodePoint(text, i, out int curLen);
                    if (curCp < 0x20 || curCp == 0x7F ||
                        (customFace is not null && customFace.Manager.CanEncodeChar(curCp)) ||
                        !fbFace.Manager.CanEncodeChar(curCp))
                        break;
                    i += curLen;
                }
                string seg = start == 0 && i == text.Length ? text : text[start..i];
                sb.Append(fbFace.ResourceName).Append(' ');
                PdfWriterEngine.AppendNum(sb, fontSizePt);
                sb.Append(" Tf ");
                fbFace.Manager.AppendPdfTextShowOperator(sb, seg, enableKerning, openTypeFeatures, enableLigatures, fontSizePt);
                sb.Append('\n');
                continue;
            }

            bool preferEmbeddedAscii = RequireEmbeddedFonts && fallbackCjk is not null && fallbackCjk.CanEncodeChar(cp);
            if (cp <= 0x7E && !preferEmbeddedAscii)
            {
                int start = i;
                while (i < text.Length)
                {
                    int curCp = DecodeCodePoint(text, i, out int curLen);
                    if (curCp < 0x20 || curCp > 0x7E ||
                        (RequireEmbeddedFonts && fallbackCjk is not null && fallbackCjk.CanEncodeChar(curCp)) ||
                        (customFace is not null && customFace.Manager.CanEncodeChar(curCp)) ||
                        HasFallbackFaceFor(curCp, fontFamily, bold, italic, fallbackFamilies))
                        break;
                    i += curLen;
                }
                TrackType1ItalicUsage(bold, italic, monospace);
                sb.Append(asciiFont).Append(' ');
                PdfWriterEngine.AppendNum(sb, fontSizePt);
                sb.Append(" Tf (");
                PdfWriterEngine.AppendEscapedPdfLiteral(sb, text.AsSpan(start, i - start));
                sb.Append(") Tj\n");
                continue;
            }

            bool useFallbackEmbedded = fallbackCjk is not null && fallbackCjk.CanEncodeChar(cp);
            int uStart = i;
            while (i < text.Length)
            {
                int curCp = DecodeCodePoint(text, i, out int curLen);
                if (curCp < 0x20 || curCp == 0x7F || (!preferEmbeddedAscii && curCp < 0x80) ||
                    (customFace is not null && customFace.Manager.CanEncodeChar(curCp)) ||
                    HasFallbackFaceFor(curCp, fontFamily, bold, italic, fallbackFamilies))
                    break;
                bool canEmb = fallbackCjk is not null && fallbackCjk.CanEncodeChar(curCp);
                if (canEmb != useFallbackEmbedded) break;
                i += curLen;
            }

            if (i == uStart)
            {
                i += charLen;
                continue;
            }

            string uSeg = uStart == 0 && i == text.Length ? text : text[uStart..i];
            if (useFallbackEmbedded && fallbackCjk is not null)
            {
                sb.Append("/F5 ");
                PdfWriterEngine.AppendNum(sb, fontSizePt);
                sb.Append(" Tf ");
                fallbackCjk.AppendPdfTextShowOperator(sb, uSeg, enableKerning, openTypeFeatures, enableLigatures, fontSizePt);
                sb.Append('\n');
            }
            else
            {
                sb.Append("/F4 ");
                PdfWriterEngine.AppendNum(sb, fontSizePt);
                sb.Append(" Tf <")
                  .Append(Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(uSeg))).Append("> Tj\n");
            }
        }
    }

    public double MeasureStyledCharWidthPt(
        int codePoint,
        double fontSizePt,
        string? fontFamily,
        bool bold,
        bool italic,
        bool monospace,
        IReadOnlyList<string>? fallbackFamilies = null)
    {
        if (codePoint < 0x20 || codePoint == 0x7F) return 0.0;
        if (TryResolve(fontFamily, bold, italic, out PdfFontFaceSlot? custom) && custom is not null && custom.Manager.CanEncodeChar(codePoint))
            return custom.Manager.MeasureCharWidthPt(codePoint, fontSizePt);

        if (TryResolveFallbackFace(codePoint, fontFamily, bold, italic, fallbackFamilies, out PdfFontFaceSlot? fbFace) && fbFace is not null)
            return fbFace.Manager.MeasureCharWidthPt(codePoint, fontSizePt);

        if (codePoint >= 0x80 || (RequireEmbeddedFonts && FallbackCjkManager.HasEmbeddedFont && FallbackCjkManager.CanEncodeChar(codePoint)))
        {
            return FallbackCjkManager.HasEmbeddedFont && FallbackCjkManager.CanEncodeChar(codePoint)
                ? FallbackCjkManager.MeasureCharWidthPt(codePoint, fontSizePt)
                : fontSizePt;
        }

        PdfFontFamily role = monospace ? PdfFontFamily.Mono : (bold ? PdfFontFamily.Bold : PdfFontFamily.Sans);
        return PdfWriterEngine.MeasureCharWidth((char)codePoint, fontSizePt, role);
    }

    public double MeasureStyledTextWidthPt(
        string text,
        double fontSizePt,
        string? fontFamily,
        bool bold,
        bool italic,
        bool monospace,
        bool enableKerning = true,
        bool enableLigatures = false,
        IReadOnlyList<string>? fallbackFamilies = null,
        PdfOpenTypeFeatures openTypeFeatures = PdfOpenTypeFeatures.None)
    {
        if (string.IsNullOrEmpty(text)) return 0.0;
        TryResolve(fontFamily, bold, italic, out PdfFontFaceSlot? custom);
        PdfEmbeddedFontManager? fallbackCjk = FallbackCjkManager.HasEmbeddedFont ? FallbackCjkManager : null;
        text = ShapeTextForRendering(text, custom?.Manager, fallbackFamilies, bold, italic, fallbackCjk, enableLigatures);

        bool synthSmcp = openTypeFeatures.HasFlag(PdfOpenTypeFeatures.SmallCaps) &&
            !(custom?.Manager.Font is { } f && f.FeatureTable.TrySubstituteGid("smcp", f.GetGlyphId('a'), out _));

        double total = 0.0;
        int i = 0;
        int prevCp = -1;
        PdfEmbeddedFontManager? prevMgr = null;

        while (i < text.Length)
        {
            int cp = DecodeCodePoint(text, i, out int len);
            int effCp = cp;
            double effSize = fontSizePt;
            if (synthSmcp && Rune.IsValid(cp) && Rune.IsLower(new Rune(cp)))
            {
                effCp = Rune.ToUpperInvariant(new Rune(cp)).Value;
                effSize = Math.Max(5.0, fontSizePt * 0.78);
            }
            PdfEmbeddedFontManager? activeMgr = ResolveActiveManagerForChar(effCp, fontFamily, bold, italic, fallbackFamilies, custom, fallbackCjk);
            total += MeasureStyledCharWidthPt(effCp, effSize, fontFamily, bold, italic, monospace, fallbackFamilies);
            if (enableKerning && activeMgr?.Font is not null && ReferenceEquals(activeMgr, prevMgr) && prevCp >= 0x20 && effCp >= 0x20)
            {
                total += activeMgr.Font.GetKerningCodePointAdjustment1000(prevCp, effCp) * effSize / 1000.0;
            }
            prevCp = effCp;
            prevMgr = activeMgr;
            i += len;
        }
        return Math.Max(0.0, total);
    }

    private void AppendSyntheticSmallCapsOperators(
        StringBuilder sb,
        string text,
        double fontSizePt,
        string? fontFamily,
        bool bold,
        bool italic,
        bool monospace,
        bool enableKerning,
        bool enableLigatures,
        IReadOnlyList<string>? fallbackFamilies,
        PdfOpenTypeFeatures remainingFeatures)
    {
        double smallSize = Math.Max(5.0, fontSizePt * 0.78);
        int i = 0;
        while (i < text.Length)
        {
            bool isLower = char.IsLower(text[i]);
            int start = i;
            var chunk = new StringBuilder();
            while (i < text.Length && char.IsLower(text[i]) == isLower)
            {
                chunk.Append(isLower ? char.ToUpperInvariant(text[i]) : text[i]);
                i++;
            }
            AppendStyledTextOperators(
                sb, chunk.ToString(), isLower ? smallSize : fontSizePt,
                fontFamily, bold, italic, monospace, enableKerning, enableLigatures,
                fallbackFamilies, remainingFeatures);
        }
    }

    internal string ShapeTextForRendering(
        string text,
        PdfEmbeddedFontManager? primaryManager,
        IReadOnlyList<string>? fallbackFamilies,
        bool bold,
        bool italic,
        PdfEmbeddedFontManager? fallbackCjk,
        bool enableLigatures)
    {
        bool hasComplex = false;
        bool hasLigatureF = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if ((ch >= '\u0600' && ch <= '\u0E7F') || (ch >= '\uFB50' && ch <= '\uFEFF'))
            {
                hasComplex = true;
                break;
            }
            if (enableLigatures && ch == 'f' && i + 1 < text.Length)
                hasLigatureF = true;
        }

        if (!hasComplex && !hasLigatureF)
            return text;

        Func<int, bool> canEncode = cp =>
            (primaryManager is not null && primaryManager.CanEncodeChar(cp)) ||
            TryResolveFallbackFace(cp, null, bold, italic, fallbackFamilies, out _) ||
            (fallbackCjk is not null && fallbackCjk.CanEncodeChar(cp));

        string shaped = text;
        if (hasComplex)
        {
            shaped = PdfBiDiAndShapingEngine.ShapeArabic(shaped, canEncode);
            shaped = PdfComplexScriptShaper.ShapeThai(shaped, canEncode);
            shaped = PdfComplexScriptShaper.ShapeDevanagari(shaped);
        }
        if (enableLigatures)
            shaped = PdfBiDiAndShapingEngine.ApplyLatinLigatures(shaped, canEncode);
        return shaped;
    }

    private PdfEmbeddedFontManager? ResolveActiveManagerForChar(
        int cp,
        string? fontFamily,
        bool bold,
        bool italic,
        IReadOnlyList<string>? fallbackFamilies,
        PdfFontFaceSlot? primaryCustom,
        PdfEmbeddedFontManager? fallbackCjk)
    {
        if (primaryCustom is not null && primaryCustom.Manager.CanEncodeChar(cp))
            return primaryCustom.Manager;
        if (TryResolveFallbackFace(cp, fontFamily, bold, italic, fallbackFamilies, out PdfFontFaceSlot? fb) && fb is not null)
            return fb.Manager;
        if (fallbackCjk is not null && fallbackCjk.CanEncodeChar(cp) && (cp >= 0x80 || RequireEmbeddedFonts))
            return fallbackCjk;
        return null;
    }

    private bool HasFallbackFaceFor(int cp, string? primaryFamily, bool bold, bool italic, IReadOnlyList<string>? fallbackFamilies) =>
        TryResolveFallbackFace(cp, primaryFamily, bold, italic, fallbackFamilies, out _);

    private bool TryResolveFallbackFace(
        int cp,
        string? primaryFamily,
        bool bold,
        bool italic,
        IReadOnlyList<string>? fallbackFamilies,
        out PdfFontFaceSlot? slot)
    {
        slot = null;
        if (fallbackFamilies is not { Count: > 0 }) return false;
        foreach (string candidate in fallbackFamilies)
        {
            if (string.IsNullOrWhiteSpace(candidate) ||
                string.Equals(candidate, primaryFamily, StringComparison.OrdinalIgnoreCase))
                continue;

            if (TryResolve(candidate, bold, italic, out PdfFontFaceSlot? found) &&
                found is not null &&
                found.Manager.CanEncodeChar(cp))
            {
                slot = found;
                return true;
            }
        }
        return false;
    }

    private string ResolveType1FontName(bool bold, bool italic, bool monospace)
    {
        if (monospace) return "/F3";
        if (bold && italic) return "/F7";
        if (italic) return "/F6";
        if (bold) return "/F2";
        return "/F1";
    }

    private void TrackType1ItalicUsage(bool bold, bool italic, bool monospace)
    {
        if (monospace) return;
        if (bold && italic) UsedBoldItalicType1 = true;
        else if (italic) UsedItalicType1 = true;
    }

    private static int DecodeCodePoint(string text, int index, out int charLen)
    {
        char c = text[index];
        if (char.IsHighSurrogate(c) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
        {
            charLen = 2;
            return char.ConvertToUtf32(c, text[index + 1]);
        }
        charLen = 1;
        return c;
    }
}
