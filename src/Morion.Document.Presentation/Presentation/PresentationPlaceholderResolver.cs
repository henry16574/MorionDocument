using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Templates;

namespace Morion.Document.Presentation;

/// <summary>
/// Resolved DrawingML transform coordinates and orientation derived from a shape or its
/// <c>slide -&gt; slideLayout -&gt; slideMaster</c> placeholder inheritance chain.
/// </summary>
internal readonly record struct ResolvedPlaceholderTransform(
    bool Found,
    long X,
    long Y,
    long Cx,
    long Cy,
    double RotationDegrees,
    bool FlipH,
    bool FlipV,
    bool Inherited);

/// <summary>
/// Resolved text defaults inherited from placeholder <c>a:lstStyle</c>, master <c>p:txStyles</c>,
/// and <c>p:presentation/p:defaultTextStyle</c>.
/// </summary>
internal readonly record struct ResolvedPlaceholderTextStyle(
    double? FontSizePt,
    bool? Bold,
    bool? Italic,
    string? ColorHex,
    string? Alignment,
    string? FontFamily);

/// <summary>
/// Shared PresentationML inheritance resolver traversing <c>slide -&gt; slideLayout -&gt; slideMaster</c>
/// for <c>a:xfrm</c> bounds/rotation/flip, <c>p:bg</c> backgrounds, <c>p:style</c> fill/line/font references,
/// placeholder preset geometries, placeholder text defaults, and hidden slide (<c>show="0"</c>) state.
/// </summary>
internal static class PresentationPlaceholderResolver
{
    private static readonly XNamespace P = PresentationSupportXmlWriter.P;
    private static readonly XNamespace A = PresentationSupportXmlWriter.A;

    internal const string RelSlideLayout = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout";
    internal const string RelSlideMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster";
    internal const string RelTheme = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="slideRoot"/> declares <c>show="0"</c> or <c>show="false"</c>.
    /// </summary>
    public static bool IsSlideHidden(XElement? slideRoot)
    {
        string? show = (string?)slideRoot?.Attribute("show");
        return string.Equals(show, "0", StringComparison.Ordinal) ||
               string.Equals(show, "false", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolves the <c>slideLayout</c> and <c>slideMaster</c> part paths referenced by <paramref name="slidePart"/>.
    /// </summary>
    public static (string? LayoutPart, string? MasterPart) ResolveLayoutAndMasterPaths(
        IReadOnlyDictionary<string, XDocument> xmlDocs,
        string slidePart)
    {
        string? layoutPart = ResolveRelatedPart(xmlDocs, slidePart, RelSlideLayout);
        string? masterPart = !string.IsNullOrEmpty(layoutPart)
            ? ResolveRelatedPart(xmlDocs, layoutPart, RelSlideMaster)
            : null;

        if (string.IsNullOrEmpty(masterPart) &&
            xmlDocs.ContainsKey("ppt/slideMasters/slideMaster1.xml"))
        {
            masterPart = "ppt/slideMasters/slideMaster1.xml";
        }

        return (layoutPart, masterPart);
    }

    /// <summary>
    /// Resolves the theme color map for a specific slide, preferring the theme attached to its
    /// <c>slideMaster</c> and honoring that master's <c>p:clrMap</c> (and optional slide <c>p:clrMapOvr</c>).
    /// </summary>
    public static Dictionary<string, string> ResolveSlideColorMap(
        IReadOnlyDictionary<string, XDocument> xmlDocs,
        string slidePart)
    {
        (_, string? masterPart) = ResolveLayoutAndMasterPaths(xmlDocs, slidePart);
        string? themePart = !string.IsNullOrEmpty(masterPart)
            ? ResolveRelatedPart(xmlDocs, masterPart, RelTheme)
            : null;

        Dictionary<string, string> map = PresentationSchemeColorHelper.LoadThemeColorMap(
            xmlDocs,
            string.IsNullOrEmpty(themePart) ? "ppt/theme/theme1.xml" : themePart);

        if (!string.IsNullOrEmpty(masterPart) &&
            xmlDocs.TryGetValue(masterPart, out XDocument? masterDoc) &&
            masterDoc.Root is not null)
        {
            ApplyColorMapOverrides(map, masterDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "clrMap"));
        }

        if (xmlDocs.TryGetValue(slidePart, out XDocument? slideDoc) && slideDoc.Root is not null)
        {
            string? themeOvrPart = ResolveRelatedPart(xmlDocs, slidePart, PresentationExtendedXmlWriter.RelThemeOverride);
            if (!string.IsNullOrEmpty(themeOvrPart) &&
                xmlDocs.TryGetValue(themeOvrPart, out XDocument? ovrDoc) &&
                ovrDoc.Root is not null)
            {
                XElement? ovrClrScheme = ovrDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "clrScheme");
                if (ovrClrScheme is not null)
                {
                    foreach (XElement slot in ovrClrScheme.Elements())
                    {
                        string? hex = PresentationSchemeColorHelper.ResolveColorElementHex(slot, map);
                        if (!string.IsNullOrEmpty(hex))
                        {
                            map[slot.Name.LocalName] = hex;
                        }
                    }

                    if (map.TryGetValue("lt1", out string? lt1)) map["bg1"] = lt1;
                    if (map.TryGetValue("dk1", out string? dk1)) map["tx1"] = dk1;
                    if (map.TryGetValue("lt2", out string? lt2)) map["bg2"] = lt2;
                    if (map.TryGetValue("dk2", out string? dk2)) map["tx2"] = dk2;
                }
            }

            XElement? overrideClrMap = slideDoc.Root
                .Elements().FirstOrDefault(e => e.Name.LocalName == "clrMapOvr")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "overrideClrMapping");
            ApplyColorMapOverrides(map, overrideClrMap);
        }

        return map;
    }

    /// <summary>
    /// Resolves the effective <c>a:xfrm</c> transform (position, size, rotation, flip) for a shape, picture,
    /// connector, or graphic frame, falling back through <c>slideLayout</c> and <c>slideMaster</c> placeholders.
    /// </summary>
    public static ResolvedPlaceholderTransform ResolveShapeTransform(
        IReadOnlyDictionary<string, XDocument> xmlDocs,
        string slidePart,
        XElement element,
        bool allowZeroExtent = false)
    {
        XElement? ownXfrm = GetOwnXfrm(element);
        if (TryReadXfrm(ownXfrm, allowZeroExtent, out long x, out long y, out long cx, out long cy, out double rot, out bool flipH, out bool flipV))
        {
            return new ResolvedPlaceholderTransform(true, x, y, cx, cy, rot, flipH, flipV, Inherited: false);
        }

        XElement? ph = GetPlaceholderElement(element);
        if (ph is null)
        {
            return default;
        }

        string? phType = (string?)ph.Attribute("type");
        string? phIdx = (string?)ph.Attribute("idx");

        (string? layoutPart, string? masterPart) = ResolveLayoutAndMasterPaths(xmlDocs, slidePart);
        if (!string.IsNullOrEmpty(layoutPart) &&
            xmlDocs.TryGetValue(layoutPart, out XDocument? layoutDoc) &&
            TryFindPlaceholderTransform(layoutDoc, phType, phIdx, allowZeroExtent, out x, out y, out cx, out cy, out rot, out flipH, out flipV))
        {
            ApplyOwnOrientationOverrides(ownXfrm, ref rot, ref flipH, ref flipV);
            return new ResolvedPlaceholderTransform(true, x, y, cx, cy, rot, flipH, flipV, Inherited: true);
        }

        if (!string.IsNullOrEmpty(masterPart) &&
            xmlDocs.TryGetValue(masterPart, out XDocument? masterDoc) &&
            TryFindPlaceholderTransform(masterDoc, phType, phIdx, allowZeroExtent, out x, out y, out cx, out cy, out rot, out flipH, out flipV))
        {
            ApplyOwnOrientationOverrides(ownXfrm, ref rot, ref flipH, ref flipV);
            return new ResolvedPlaceholderTransform(true, x, y, cx, cy, rot, flipH, flipV, Inherited: true);
        }

        return default;
    }

    /// <summary>
    /// Resolves the effective <c>&lt;p:bg&gt;</c> element along <c>slide -&gt; slideLayout -&gt; slideMaster</c>,
    /// returning both the XML element and the owning part path so background image relationships resolve accurately.
    /// </summary>
    public static (XElement? BgElement, string? OwnerPartPath) ResolveBackgroundElement(
        IReadOnlyDictionary<string, XDocument> xmlDocs,
        string slidePart)
    {
        if (xmlDocs.TryGetValue(slidePart, out XDocument? slideDoc))
        {
            XElement? slideBg = slideDoc.Root?.Element(P + "cSld")?.Element(P + "bg")
                ?? slideDoc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "cSld")
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName == "bg");
            if (slideBg is not null)
            {
                return (slideBg, slidePart);
            }
        }

        (string? layoutPart, string? masterPart) = ResolveLayoutAndMasterPaths(xmlDocs, slidePart);
        if (!string.IsNullOrEmpty(layoutPart) && xmlDocs.TryGetValue(layoutPart, out XDocument? layoutDoc))
        {
            XElement? layoutBg = layoutDoc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "cSld")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "bg");
            if (layoutBg is not null)
            {
                return (layoutBg, layoutPart);
            }
        }

        if (!string.IsNullOrEmpty(masterPart) && xmlDocs.TryGetValue(masterPart, out XDocument? masterDoc))
        {
            XElement? masterBg = masterDoc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "cSld")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "bg");
            if (masterBg is not null)
            {
                return (masterBg, masterPart);
            }
        }

        return (null, null);
    }

    /// <summary>
    /// Resolves effective fill, stroke, and font color references from <c>p:spPr</c>, <c>p:style</c>
    /// (<c>fillRef</c>/<c>lnRef</c>/<c>fontRef</c>), and inherited layout/master placeholder shapes.
    /// </summary>
    public static (string? FillHex, string? StrokeHex, string? FontColorHex) ResolveStyleFillAndLine(
        IReadOnlyDictionary<string, XDocument> xmlDocs,
        string slidePart,
        XElement sp,
        IReadOnlyDictionary<string, string> schemeColors)
    {
        (string? fillHex, bool explicitNoFill, string? strokeHex, bool explicitNoStroke, string? fontHex) =
            ReadDirectStyleColors(sp, schemeColors);

        if ((fillHex is null && !explicitNoFill) || (strokeHex is null && !explicitNoStroke) || fontHex is null)
        {
            XElement? ph = GetPlaceholderElement(sp);
            if (ph is not null)
            {
                string? phType = (string?)ph.Attribute("type");
                string? phIdx = (string?)ph.Attribute("idx");
                (string? layoutPart, string? masterPart) = ResolveLayoutAndMasterPaths(xmlDocs, slidePart);

                ReadOnlySpan<string?> ancestorParts = [layoutPart, masterPart];
                foreach (string? part in ancestorParts)
                {
                    if (string.IsNullOrEmpty(part) || !xmlDocs.TryGetValue(part, out XDocument? partDoc))
                    {
                        continue;
                    }

                    XElement? inheritedSp = FindMatchingPlaceholderShape(partDoc, phType, phIdx);
                    if (inheritedSp is null)
                    {
                        continue;
                    }

                    (string? iFill, bool iNoFill, string? iStroke, bool iNoStroke, string? iFont) =
                        ReadDirectStyleColors(inheritedSp, schemeColors);

                    if (fillHex is null && !explicitNoFill)
                    {
                        if (iNoFill) explicitNoFill = true;
                        else if (iFill is not null) fillHex = iFill;
                    }

                    if (strokeHex is null && !explicitNoStroke)
                    {
                        if (iNoStroke) explicitNoStroke = true;
                        else if (iStroke is not null) strokeHex = iStroke;
                    }

                    fontHex ??= iFont;
                }
            }
        }

        return (explicitNoFill ? null : fillHex, explicitNoStroke ? null : strokeHex, fontHex);
    }

    /// <summary>
    /// Resolves the effective <c>a:prstGeom</c> element for a shape, falling back to layout/master placeholder definitions.
    /// </summary>
    public static XElement? ResolvePresetGeometry(
        IReadOnlyDictionary<string, XDocument> xmlDocs,
        string slidePart,
        XElement sp)
    {
        XElement? spPr = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr");
        XElement? ownPrst = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "prstGeom");
        if (ownPrst is not null || spPr?.Elements().Any(e => e.Name.LocalName == "custGeom") == true)
        {
            return ownPrst;
        }

        XElement? ph = GetPlaceholderElement(sp);
        if (ph is null) return null;

        string? phType = (string?)ph.Attribute("type");
        string? phIdx = (string?)ph.Attribute("idx");
        (string? layoutPart, string? masterPart) = ResolveLayoutAndMasterPaths(xmlDocs, slidePart);

        ReadOnlySpan<string?> ancestorParts = [layoutPart, masterPart];
        foreach (string? part in ancestorParts)
        {
            if (string.IsNullOrEmpty(part) || !xmlDocs.TryGetValue(part, out XDocument? partDoc)) continue;
            XElement? matched = FindMatchingPlaceholderShape(partDoc, phType, phIdx);
            XElement? inherited = matched?.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "prstGeom");
            if (inherited is not null) return inherited;
        }

        return null;
    }

    /// <summary>
    /// Resolves inherited placeholder text defaults (font size, bold, italic, color, alignment, typeface)
    /// for a paragraph at outline level <paramref name="level"/> (0..8) by walking:
    /// shape <c>a:lstStyle</c> -&gt; layout placeholder <c>a:lstStyle</c> -&gt; master placeholder <c>a:lstStyle</c>
    /// -&gt; master <c>p:txStyles</c> -&gt; presentation <c>p:defaultTextStyle</c>.
    /// </summary>
    public static ResolvedPlaceholderTextStyle ResolvePlaceholderTextDefaults(
        IReadOnlyDictionary<string, XDocument> xmlDocs,
        string slidePart,
        XElement sp,
        int level,
        IReadOnlyDictionary<string, string> schemeColors)
    {
        int clampedLevel = Math.Clamp(level, 0, 8);
        string lvlName = string.Create(CultureInfo.InvariantCulture, $"lvl{clampedLevel + 1}pPr");

        double? fontSizePt = null;
        bool? bold = null;
        bool? italic = null;
        string? colorHex = null;
        string? alignment = null;
        string? fontFamily = null;

        // 1. Shape-level a:lstStyle
        MergeFromLevelStyle(
            sp.Elements().FirstOrDefault(e => e.Name.LocalName == "txBody")
              ?.Elements().FirstOrDefault(e => e.Name.LocalName == "lstStyle"),
            lvlName, schemeColors, ref fontSizePt, ref bold, ref italic, ref colorHex, ref alignment, ref fontFamily);

        XElement? ph = GetPlaceholderElement(sp);
        string? phType = (string?)ph?.Attribute("type");
        string? phIdx = (string?)ph?.Attribute("idx");
        (string? layoutPart, string? masterPart) = ResolveLayoutAndMasterPaths(xmlDocs, slidePart);

        // 2. Layout & Master matching placeholder a:lstStyle
        if (ph is not null)
        {
            ReadOnlySpan<string?> ancestorParts = [layoutPart, masterPart];
            foreach (string? part in ancestorParts)
            {
                if (string.IsNullOrEmpty(part) || !xmlDocs.TryGetValue(part, out XDocument? partDoc)) continue;
                XElement? matched = FindMatchingPlaceholderShape(partDoc, phType, phIdx);
                MergeFromLevelStyle(
                    matched?.Elements().FirstOrDefault(e => e.Name.LocalName == "txBody")
                           ?.Elements().FirstOrDefault(e => e.Name.LocalName == "lstStyle"),
                    lvlName, schemeColors, ref fontSizePt, ref bold, ref italic, ref colorHex, ref alignment, ref fontFamily);
            }
        }

        // 3. Master p:txStyles (titleStyle / bodyStyle / otherStyle)
        if (!string.IsNullOrEmpty(masterPart) &&
            xmlDocs.TryGetValue(masterPart, out XDocument? masterDoc) &&
            masterDoc.Root is not null)
        {
            XElement? txStyles = masterDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "txStyles");
            if (txStyles is not null)
            {
                string styleBucket = ResolveTxStyleBucketName(phType, ph is not null);
                MergeFromLevelStyle(
                    txStyles.Elements().FirstOrDefault(e => e.Name.LocalName == styleBucket),
                    lvlName, schemeColors, ref fontSizePt, ref bold, ref italic, ref colorHex, ref alignment, ref fontFamily);
            }
        }

        // 4. Presentation p:defaultTextStyle
        if (xmlDocs.TryGetValue("ppt/presentation.xml", out XDocument? presDoc) && presDoc.Root is not null)
        {
            MergeFromLevelStyle(
                presDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "defaultTextStyle"),
                lvlName, schemeColors, ref fontSizePt, ref bold, ref italic, ref colorHex, ref alignment, ref fontFamily);
        }

        // 5. Fallback to p:style/a:fontRef color if text color still unresolved
        if (colorHex is null)
        {
            XElement? fontRef = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "style")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "fontRef");
            colorHex = PresentationSchemeColorHelper.ResolveColorElementHex(fontRef, schemeColors);
        }

        return new ResolvedPlaceholderTextStyle(fontSizePt, bold, italic, colorHex, alignment, fontFamily);
    }

    internal static string? ResolveRelatedPart(
        IReadOnlyDictionary<string, XDocument> xmlDocs,
        string sourcePart,
        string relType)
    {
        string relsPath = TemplatePackage.BuildRelsPath(sourcePart);
        if (!xmlDocs.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null)
        {
            return null;
        }

        string? target = relsDoc.Root.Elements()
            .Where(e => e.Name.LocalName == "Relationship" &&
                        string.Equals((string?)e.Attribute("Type"), relType, StringComparison.Ordinal) &&
                        !string.Equals((string?)e.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            .Select(e => (string?)e.Attribute("Target"))
            .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));

        return string.IsNullOrEmpty(target)
            ? null
            : OoxmlPackageValidator.ResolveTargetPath(OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath), target);
    }

    internal static XElement? GetPlaceholderElement(XElement element)
    {
        foreach (XElement child in element.Elements())
        {
            if (child.Name.LocalName is "nvSpPr" or "nvPicPr" or "nvGraphicFramePr" or "nvCxnSpPr")
            {
                return child.Elements().FirstOrDefault(e => e.Name.LocalName == "nvPr")
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName == "ph");
            }
        }

        return null;
    }

    private static XElement? GetOwnXfrm(XElement element)
    {
        XElement? spPr = element.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr");
        if (spPr is not null)
        {
            return spPr.Elements().FirstOrDefault(e => e.Name.LocalName == "xfrm");
        }

        return element.Elements().FirstOrDefault(e => e.Name.LocalName == "xfrm");
    }

    private static bool TryFindPlaceholderTransform(
        XDocument partDoc,
        string? phType,
        string? phIdx,
        bool allowZeroExtent,
        out long x,
        out long y,
        out long cx,
        out long cy,
        out double rot,
        out bool flipH,
        out bool flipV)
    {
        XElement? matched = FindMatchingPlaceholderShape(partDoc, phType, phIdx);
        if (matched is not null &&
            TryReadXfrm(GetOwnXfrm(matched), allowZeroExtent, out x, out y, out cx, out cy, out rot, out flipH, out flipV))
        {
            return true;
        }

        x = y = cx = cy = 0;
        rot = 0.0;
        flipH = flipV = false;
        return false;
    }

    private static XElement? FindMatchingPlaceholderShape(XDocument partDoc, string? phType, string? phIdx)
    {
        XElement? matchByIdxOnly = null;
        XElement? matchByType = null;
        XElement? matchByNormalizedType = null;
        string normalizedTargetType = NormalizePlaceholderType(phType);

        foreach (XElement candidate in partDoc.Descendants())
        {
            if (candidate.Name.LocalName is not ("sp" or "pic" or "graphicFrame"))
            {
                continue;
            }

            XElement? candPh = GetPlaceholderElement(candidate);
            if (candPh is null)
            {
                continue;
            }

            string? candType = (string?)candPh.Attribute("type");
            string? candIdx = (string?)candPh.Attribute("idx");

            bool exactIdx = !string.IsNullOrEmpty(phIdx) && string.Equals(candIdx, phIdx, StringComparison.Ordinal);
            bool exactType = string.Equals(candType ?? "body", phType ?? "body", StringComparison.OrdinalIgnoreCase);

            if (exactIdx && (string.IsNullOrEmpty(phType) || exactType))
            {
                return candidate;
            }

            if (exactIdx && matchByIdxOnly is null)
            {
                matchByIdxOnly = candidate;
            }

            if (exactType && matchByType is null)
            {
                matchByType = candidate;
            }

            if (matchByNormalizedType is null &&
                string.Equals(NormalizePlaceholderType(candType), normalizedTargetType, StringComparison.OrdinalIgnoreCase))
            {
                matchByNormalizedType = candidate;
            }
        }

        return matchByIdxOnly ?? matchByType ?? matchByNormalizedType;
    }

    private static string NormalizePlaceholderType(string? phType) => phType?.ToLowerInvariant() switch
    {
        "ctrtitle" => "title",
        "subtitle" => "body",
        null or "" => "body",
        string other => other
    };

    private static bool TryReadXfrm(
        XElement? xfrm,
        bool allowZeroExtent,
        out long x,
        out long y,
        out long cx,
        out long cy,
        out double rot,
        out bool flipH,
        out bool flipV)
    {
        x = y = cx = cy = 0;
        rot = 0.0;
        flipH = flipV = false;
        if (xfrm is null)
        {
            return false;
        }

        XElement? off = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "off");
        XElement? ext = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "ext");
        if (!long.TryParse((string?)off?.Attribute("x"), NumberStyles.Integer, CultureInfo.InvariantCulture, out x) ||
            !long.TryParse((string?)off?.Attribute("y"), NumberStyles.Integer, CultureInfo.InvariantCulture, out y) ||
            !long.TryParse((string?)ext?.Attribute("cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out cx) ||
            !long.TryParse((string?)ext?.Attribute("cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out cy))
        {
            return false;
        }

        if (!(allowZeroExtent ? (cx >= 0 && cy >= 0 && (cx > 0 || cy > 0)) : (cx > 0 && cy > 0)))
        {
            return false;
        }

        if (double.TryParse((string?)xfrm.Attribute("rot"), NumberStyles.Float, CultureInfo.InvariantCulture, out double rawRot) &&
            double.IsFinite(rawRot))
        {
            rot = rawRot / 60000.0;
        }

        flipH = (string?)xfrm.Attribute("flipH") is "1" or "true";
        flipV = (string?)xfrm.Attribute("flipV") is "1" or "true";
        return true;
    }

    private static void ApplyOwnOrientationOverrides(XElement? ownXfrm, ref double rot, ref bool flipH, ref bool flipV)
    {
        if (ownXfrm is null) return;
        if (double.TryParse((string?)ownXfrm.Attribute("rot"), NumberStyles.Float, CultureInfo.InvariantCulture, out double rawRot) &&
            double.IsFinite(rawRot))
        {
            rot = rawRot / 60000.0;
        }

        if (ownXfrm.Attribute("flipH") is { } fh)
        {
            flipH = fh.Value is "1" or "true";
        }

        if (ownXfrm.Attribute("flipV") is { } fv)
        {
            flipV = fv.Value is "1" or "true";
        }
    }

    private static (string? FillHex, bool ExplicitNoFill, string? StrokeHex, bool ExplicitNoStroke, string? FontHex)
        ReadDirectStyleColors(XElement sp, IReadOnlyDictionary<string, string> schemeColors)
    {
        XElement? spPr = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr");
        XElement? style = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "style");

        bool explicitNoFill = spPr?.Elements().Any(e => e.Name.LocalName == "noFill") == true;
        string? fillHex = explicitNoFill
            ? null
            : PresentationSchemeColorHelper.ResolveColorElementHex(
                spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"), schemeColors);

        if (fillHex is null && !explicitNoFill &&
            spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "gradFill") is { } gradFill)
        {
            fillHex = gradFill.Elements().FirstOrDefault(e => e.Name.LocalName == "gsLst")
                ?.Elements().Where(e => e.Name.LocalName == "gs")
                .Select(gs => PresentationSchemeColorHelper.ResolveColorElementHex(gs, schemeColors))
                .FirstOrDefault(h => !string.IsNullOrEmpty(h));
        }

        if (fillHex is null && !explicitNoFill &&
            style?.Elements().FirstOrDefault(e => e.Name.LocalName == "fillRef") is { } fillRef &&
            !string.Equals((string?)fillRef.Attribute("idx"), "0", StringComparison.Ordinal))
        {
            fillHex = PresentationSchemeColorHelper.ResolveColorElementHex(fillRef, schemeColors);
        }

        XElement? ln = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "ln");
        bool explicitNoStroke = ln?.Elements().Any(e => e.Name.LocalName == "noFill") == true;
        string? strokeHex = explicitNoStroke
            ? null
            : PresentationSchemeColorHelper.ResolveColorElementHex(
                ln?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"), schemeColors);

        if (strokeHex is null && !explicitNoStroke &&
            style?.Elements().FirstOrDefault(e => e.Name.LocalName == "lnRef") is { } lnRef &&
            !string.Equals((string?)lnRef.Attribute("idx"), "0", StringComparison.Ordinal))
        {
            strokeHex = PresentationSchemeColorHelper.ResolveColorElementHex(lnRef, schemeColors);
        }

        string? fontHex = PresentationSchemeColorHelper.ResolveColorElementHex(
            style?.Elements().FirstOrDefault(e => e.Name.LocalName == "fontRef"), schemeColors);

        return (fillHex, explicitNoFill, strokeHex, explicitNoStroke, fontHex);
    }

    private static string ResolveTxStyleBucketName(string? phType, bool isPlaceholder)
    {
        if (!isPlaceholder) return "otherStyle";
        return phType?.ToLowerInvariant() switch
        {
            "title" or "ctrtitle" => "titleStyle",
            "body" or "subtitle" or "obj" or "chart" or "tbl" or "dgm" or "media" or "pic" or "clipart" => "bodyStyle",
            _ => "otherStyle"
        };
    }

    private static void MergeFromLevelStyle(
        XElement? styleContainer,
        string lvlName,
        IReadOnlyDictionary<string, string> schemeColors,
        ref double? fontSizePt,
        ref bool? bold,
        ref bool? italic,
        ref string? colorHex,
        ref string? alignment,
        ref string? fontFamily)
    {
        if (styleContainer is null) return;

        XElement? pPr = styleContainer.Elements().FirstOrDefault(e => e.Name.LocalName == lvlName)
            ?? styleContainer.Elements().FirstOrDefault(e => e.Name.LocalName == "defPPr");
        if (pPr is null) return;

        alignment ??= (string?)pPr.Attribute("algn");
        XElement? defRPr = pPr.Elements().FirstOrDefault(e => e.Name.LocalName == "defRPr");
        if (defRPr is null) return;

        if (!fontSizePt.HasValue &&
            double.TryParse((string?)defRPr.Attribute("sz"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sz) &&
            sz > 0)
        {
            fontSizePt = sz / 100.0;
        }

        if (!bold.HasValue && defRPr.Attribute("b") is { } bAttr)
        {
            bold = bAttr.Value is "1" or "true";
        }

        if (!italic.HasValue && defRPr.Attribute("i") is { } iAttr)
        {
            italic = iAttr.Value is "1" or "true";
        }

        if (colorHex is null)
        {
            colorHex = PresentationSchemeColorHelper.ResolveColorElementHex(
                defRPr.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"), schemeColors);
        }

        if (fontFamily is null)
        {
            fontFamily = (string?)defRPr.Elements().FirstOrDefault(e => e.Name.LocalName == "latin")?.Attribute("typeface");
        }
    }

    private static void ApplyColorMapOverrides(Dictionary<string, string> map, XElement? clrMap)
    {
        if (clrMap is null) return;
        foreach (XAttribute attr in clrMap.Attributes())
        {
            if (attr.IsNamespaceDeclaration) continue;
            if (map.TryGetValue(attr.Value, out string? resolved))
            {
                map[attr.Name.LocalName] = resolved;
            }
        }
    }
}
