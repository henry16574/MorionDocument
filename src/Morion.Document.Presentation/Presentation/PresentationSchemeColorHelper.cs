using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Styling;

namespace Morion.Document.Presentation;

/// <summary>
/// Semantic usage hint guiding <c>a:schemeClr</c> slot selection when multiple theme slots share the same hex value.
/// </summary>
internal enum SchemeColorHint
{
    General = 0,
    Accent = 1,
    Text = 2,
    Surface = 3,
    Hyperlink = 4
}

/// <summary>
/// Composite group container serialized as a valid PresentationML <c>&lt;p:grpSp&gt;</c> element
/// so semantic cards, badges, and step blocks move as a single draggable unit in PowerPoint.
/// </summary>
internal sealed record SlideGroupModel(
    string Name,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    IReadOnlyList<SlideElementModel> Children,
    DrawingElementLocksOptions? Locks = null) : SlideElementModel(XInches, YInches, WInches, HInches);

/// <summary>
/// Bidirectional DrawingML theme color (<c>a:schemeClr</c>) and theme typeface
/// (<c>+mj-lt</c>/<c>+mj-ea</c>/<c>+mn-lt</c>/<c>+mn-ea</c>) resolver for PresentationML writing,
/// layout auditing, and HTML5 export.
/// </summary>
internal static class PresentationSchemeColorHelper
{
    private static readonly XNamespace A = PresentationSupportXmlWriter.A;
    private static readonly XName A_schemeClr = A + "schemeClr";
    private static readonly XName A_srgbClr = A + "srgbClr";

    private static readonly string[] OrderGeneral =
        ["accent1", "accent2", "dk1", "lt1", "dk2", "lt2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];

    private static readonly string[] OrderAccent =
        ["accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "dk1", "lt1", "dk2", "lt2", "hlink", "folHlink"];

    private static readonly string[] OrderText =
        ["dk1", "dk2", "lt1", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];

    private static readonly string[] OrderSurface =
        ["lt1", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "dk1", "dk2", "hlink", "folHlink"];

    private static readonly string[] OrderHyperlink =
        ["hlink", "accent1", "accent2", "folHlink", "dk1", "dk2", "lt1", "lt2", "accent3", "accent4", "accent5", "accent6"];

    private static readonly FrozenDictionary<string, string> DefaultClrMapAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["bg1"] = "lt1",
            ["tx1"] = "dk1",
            ["bg2"] = "lt2",
            ["tx2"] = "dk2",
            ["accent1"] = "accent1",
            ["accent2"] = "accent2",
            ["accent3"] = "accent3",
            ["accent4"] = "accent4",
            ["accent5"] = "accent5",
            ["accent6"] = "accent6",
            ["hlink"] = "hlink",
            ["folHlink"] = "folHlink"
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] DirectThemeSlots =
        ["dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];

    /// <summary>
    /// Emits <c>&lt;a:schemeClr val="..."/&gt;</c> when <paramref name="colorHex"/> matches an active theme color slot
    /// in <paramref name="theme"/>, falling back to <c>&lt;a:srgbClr val="..."/&gt;</c> for non-theme custom colors.
    /// </summary>
    public static XElement BuildColorElement(
        string colorHex,
        PresentationThemeBuilder? theme,
        SchemeColorHint hint = SchemeColorHint.General)
    {
        string normalized = DocumentColor.NormalizeHex(colorHex);
        if (TryMapColorToSchemeSlot(normalized, theme, hint, out string schemeVal))
        {
            return new XElement(A_schemeClr, new XAttribute("val", schemeVal));
        }

        return new XElement(A_srgbClr, new XAttribute("val", normalized));
    }

    internal static void WriteColorElementUtf8(
        ref PooledUtf8XmlWriter w,
        string colorHex,
        PresentationThemeBuilder? theme,
        SchemeColorHint hint = SchemeColorHint.General)
    {
        string normalized = DocumentColor.NormalizeHex(colorHex);
        if (TryMapColorToSchemeSlot(normalized, theme, hint, out string schemeVal))
        {
            w.WriteRaw("<a:schemeClr val=\""u8);
            w.WriteTrustedUtf8String(schemeVal);
            w.WriteRaw("\"/>"u8);
            return;
        }

        w.WriteRaw("<a:srgbClr val=\""u8);
        w.WriteXmlAttrSanitized(normalized);
        w.WriteRaw("\"/>"u8);
    }

    /// <summary>
    /// Attempts to map a normalized 6-digit RGB hex color to the matching ECMA-376 <c>clrScheme</c> slot
    /// defined by <paramref name="theme"/>.
    /// </summary>
    public static bool TryMapColorToSchemeSlot(
        string normalizedHex,
        PresentationThemeBuilder? theme,
        SchemeColorHint hint,
        out string schemeVal)
    {
        if (theme is null || !DocumentColor.TryNormalizeHex(normalizedHex, out string hex))
        {
            schemeVal = string.Empty;
            return false;
        }

        string dk1;
        string lt1;
        string dk2;
        string lt2;
        string accent1 = theme.PrimaryColorHex;
        string accent2 = theme.AccentColorHex;
        string accent3;
        string accent4;
        string accent5;
        string accent6;
        string hlink;
        string folHlink;

        if (theme.SourceTheme is { } src)
        {
            OoxmlThemeColors c = src.Colors;
            dk1 = c.TextPrimary;
            lt1 = src.IsDark ? theme.BackgroundColorHex : c.Card;
            dk2 = c.TextSecondary;
            lt2 = src.IsDark ? c.Card : theme.BackgroundColorHex;
            accent3 = c.Success;
            accent4 = c.Warning;
            accent5 = c.Danger;
            accent6 = c.PrimaryDark;
            hlink = c.Hyperlink;
            folHlink = c.FollowedHyperlink;
        }
        else
        {
            dk1 = DocumentFluentPalette.TextPrimary;
            lt1 = "FFFFFF";
            dk2 = DocumentFluentPalette.TextSecondary;
            lt2 = theme.BackgroundColorHex;
            accent3 = DocumentFluentPalette.SemanticSuccess;
            accent4 = DocumentFluentPalette.SemanticWarning;
            accent5 = DocumentFluentPalette.SemanticDanger;
            accent6 = DocumentFluentPalette.BrandPrimaryDark;
            hlink = theme.PrimaryColorHex;
            folHlink = "7030A0";
        }

        string[] order = hint switch
        {
            SchemeColorHint.Accent => OrderAccent,
            SchemeColorHint.Text => OrderText,
            SchemeColorHint.Surface => OrderSurface,
            SchemeColorHint.Hyperlink => OrderHyperlink,
            _ => OrderGeneral
        };

        foreach (string slot in order)
        {
            string slotHex = slot switch
            {
                "dk1" => dk1,
                "lt1" => lt1,
                "dk2" => dk2,
                "lt2" => lt2,
                "accent1" => accent1,
                "accent2" => accent2,
                "accent3" => accent3,
                "accent4" => accent4,
                "accent5" => accent5,
                "accent6" => accent6,
                "hlink" => hlink,
                "folHlink" => folHlink,
                _ => string.Empty
            };

            if (string.Equals(slotHex, hex, StringComparison.OrdinalIgnoreCase))
            {
                schemeVal = slot;
                return true;
            }
        }

        schemeVal = string.Empty;
        return false;
    }

    /// <summary>
    /// Resolves Latin, East Asian, and Complex Script DrawingML <c>typeface</c> tokens, substituting
    /// <c>+mj-lt</c>/<c>+mj-ea</c>/<c>+mj-cs</c> (major heading font) and <c>+mn-lt</c>/<c>+mn-ea</c>/<c>+mn-cs</c>
    /// (minor body font) whenever the requested font matches the active theme's font scheme.
    /// </summary>
    public static (string Latin, string EastAsia, string ComplexScript) ResolveThemeTypefaces(
        string requestedLatin,
        string requestedEastAsia,
        PresentationThemeBuilder? theme,
        bool isHeading)
    {
        if (theme is null)
        {
            return (requestedLatin, requestedEastAsia, requestedLatin);
        }

        string latin;
        string cs;
        if (isHeading && string.Equals(requestedLatin, theme.HeadingFontName, StringComparison.OrdinalIgnoreCase))
        {
            latin = "+mj-lt";
            cs = "+mj-cs";
        }
        else if (!isHeading && string.Equals(requestedLatin, theme.BodyFontName, StringComparison.OrdinalIgnoreCase))
        {
            latin = "+mn-lt";
            cs = "+mn-cs";
        }
        else if (string.Equals(requestedLatin, theme.HeadingFontName, StringComparison.OrdinalIgnoreCase))
        {
            latin = "+mj-lt";
            cs = "+mj-cs";
        }
        else if (string.Equals(requestedLatin, theme.BodyFontName, StringComparison.OrdinalIgnoreCase))
        {
            latin = "+mn-lt";
            cs = "+mn-cs";
        }
        else
        {
            latin = requestedLatin;
            cs = requestedLatin;
        }

        string ea = string.Equals(requestedEastAsia, theme.EastAsiaFontName, StringComparison.OrdinalIgnoreCase)
            ? (isHeading ? "+mj-ea" : "+mn-ea")
            : requestedEastAsia;

        return (latin, ea, cs);
    }

    /// <summary>
    /// Builds a case-insensitive lookup dictionary from ECMA-376 scheme color names (<c>dk1</c>, <c>lt1</c>,
    /// <c>accent1..6</c>, <c>bg1</c>, <c>tx1</c>, etc.) to 6-digit uppercase RGB hex strings using the package's
    /// theme and slide master <c>p:clrMap</c>.
    /// </summary>
    public static Dictionary<string, string> LoadThemeColorMap(
        IReadOnlyDictionary<string, XDocument> xmlDocs,
        string preferredThemePart = "ppt/theme/theme1.xml",
        string preferredMasterPart = "ppt/slideMasters/slideMaster1.xml")
    {
        Dictionary<string, string> baseSlots = LoadRawThemeSchemeColors(xmlDocs, preferredThemePart);
        var map = new Dictionary<string, string>(baseSlots, StringComparer.OrdinalIgnoreCase);

        // Apply slideMaster clrMap aliases (bg1 -> lt1, tx1 -> dk1, etc.) against immutable base slots so swapped aliases don't clobber each other.
        string effectiveMaster = !string.IsNullOrEmpty(preferredMasterPart)
            ? preferredMasterPart
            : "ppt/slideMasters/slideMaster1.xml";
        if (xmlDocs.TryGetValue(effectiveMaster, out XDocument? masterDoc) &&
            masterDoc.Root is not null)
        {
            XElement? clrMap = masterDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "clrMap")
                ?? masterDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "clrMap");
            ApplyColorMapFromBase(map, baseSlots, clrMap);
        }

        EnsureDefaultColorAliases(map, baseSlots);
        return map;
    }

    internal static Dictionary<string, string> LoadRawThemeSchemeColors(
        IReadOnlyDictionary<string, XDocument> xmlDocs,
        string preferredThemePart = "ppt/theme/theme1.xml")
    {
        var baseSlots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        XDocument? themeDoc = null;
        if (!xmlDocs.TryGetValue(preferredThemePart, out themeDoc))
        {
            foreach (KeyValuePair<string, XDocument> kvp in xmlDocs)
            {
                if (kvp.Key.Contains("/theme/theme", StringComparison.OrdinalIgnoreCase) &&
                    kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(kvp.Value.Root?.Name.LocalName, "theme", StringComparison.Ordinal))
                {
                    themeDoc = kvp.Value;
                    break;
                }
            }
        }

        if (themeDoc?.Root is not null)
        {
            XElement? clrScheme = themeDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "clrScheme");
            if (clrScheme is not null)
            {
                foreach (string slot in DirectThemeSlots)
                {
                    XElement? slotEl = clrScheme.Elements().FirstOrDefault(e => e.Name.LocalName == slot);
                    if (slotEl is null)
                    {
                        continue;
                    }

                    string? hex = ReadDirectColorNodeHex(slotEl);
                    if (!string.IsNullOrEmpty(hex))
                    {
                        baseSlots[slot] = hex;
                    }
                }
            }
        }

        return baseSlots;
    }

    internal static void ApplyColorMapFromBase(
        Dictionary<string, string> targetMap,
        IReadOnlyDictionary<string, string> baseSlots,
        XElement? clrMap)
    {
        if (clrMap is null) return;
        foreach (XAttribute attr in clrMap.Attributes())
        {
            if (attr.IsNamespaceDeclaration) continue;
            if (baseSlots.TryGetValue(attr.Value, out string? resolved))
            {
                targetMap[attr.Name.LocalName] = resolved;
            }
        }
    }

    internal static void EnsureDefaultColorAliases(
        Dictionary<string, string> targetMap,
        IReadOnlyDictionary<string, string> baseSlots)
    {
        foreach (KeyValuePair<string, string> alias in DefaultClrMapAliases)
        {
            if (baseSlots.TryGetValue(alias.Value, out string? resolved))
            {
                targetMap.TryAdd(alias.Key, resolved);
            }
        }
    }

    /// <summary>
    /// Resolves a DrawingML color container (e.g., <c>a:solidFill</c>, <c>a:gs</c>, <c>a:buClr</c>)
    /// supporting <c>a:srgbClr</c>, <c>a:schemeClr</c> (including <c>a:lumMod</c>/<c>a:lumOff</c>/<c>a:tint</c>/<c>a:shade</c>),
    /// and <c>a:sysClr</c> into a normalized 6-digit uppercase RGB hex string.
    /// </summary>
    public static string? ResolveColorElementHex(
        XElement? colorContainer,
        IReadOnlyDictionary<string, string>? schemeColors)
    {
        if (colorContainer is null)
        {
            return null;
        }

        XElement? srgb = colorContainer.Elements().FirstOrDefault(e => e.Name.LocalName == "srgbClr");
        if (srgb is not null && DocumentColor.TryNormalizeHex((string?)srgb.Attribute("val"), out string srgbHex))
        {
            return ApplyDrawingColorModifiers(srgbHex, srgb);
        }

        XElement? scheme = colorContainer.Elements().FirstOrDefault(e => e.Name.LocalName == "schemeClr");
        if (scheme is not null)
        {
            string? val = (string?)scheme.Attribute("val");
            if (!string.IsNullOrEmpty(val) &&
                schemeColors is not null &&
                schemeColors.TryGetValue(val, out string? mappedHex) &&
                DocumentColor.TryNormalizeHex(mappedHex, out string normMapped))
            {
                return ApplyDrawingColorModifiers(normMapped, scheme);
            }
        }

        XElement? sysClr = colorContainer.Elements().FirstOrDefault(e => e.Name.LocalName == "sysClr");
        if (sysClr is not null)
        {
            string? lastClr = (string?)sysClr.Attribute("lastClr");
            if (DocumentColor.TryNormalizeHex(lastClr, out string normSys))
            {
                return ApplyDrawingColorModifiers(normSys, sysClr);
            }

            return (string?)sysClr.Attribute("val") switch
            {
                "windowText" => "000000",
                "window" => "FFFFFF",
                _ => null
            };
        }

        return null;
    }

    private static string? ReadDirectColorNodeHex(XElement slotElement)
    {
        string? srgb = (string?)slotElement.Elements().FirstOrDefault(e => e.Name.LocalName == "srgbClr")?.Attribute("val");
        if (DocumentColor.TryNormalizeHex(srgb, out string normSrgb))
        {
            return normSrgb;
        }

        XElement? sysClr = slotElement.Elements().FirstOrDefault(e => e.Name.LocalName == "sysClr");
        if (sysClr is not null)
        {
            if (DocumentColor.TryNormalizeHex((string?)sysClr.Attribute("lastClr"), out string normLast))
            {
                return normLast;
            }

            return (string?)sysClr.Attribute("val") switch
            {
                "windowText" => "000000",
                "window" => "FFFFFF",
                _ => null
            };
        }

        return null;
    }

    private static string ApplyDrawingColorModifiers(string baseHex, XElement colorNode)
    {
        if (!colorNode.HasElements)
        {
            return baseHex;
        }

        double r = byte.Parse(baseHex.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
        double g = byte.Parse(baseHex.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
        double b = byte.Parse(baseHex.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
        bool modified = false;

        foreach (XElement mod in colorNode.Elements())
        {
            if (!double.TryParse((string?)mod.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double rawVal) ||
                !double.IsFinite(rawVal))
            {
                continue;
            }

            double factor = rawVal / 100000.0;
            switch (mod.Name.LocalName)
            {
                case "tint":
                    r = r * factor + (1.0 - factor);
                    g = g * factor + (1.0 - factor);
                    b = b * factor + (1.0 - factor);
                    modified = true;
                    break;
                case "shade":
                    r *= factor;
                    g *= factor;
                    b *= factor;
                    modified = true;
                    break;
                case "lumMod":
                {
                    (double h, double s, double l) = RgbToHsl(r, g, b);
                    (r, g, b) = HslToRgb(h, s, Math.Clamp(l * factor, 0.0, 1.0));
                    modified = true;
                    break;
                }
                case "lumOff":
                {
                    (double h, double s, double l) = RgbToHsl(r, g, b);
                    (r, g, b) = HslToRgb(h, s, Math.Clamp(l + factor, 0.0, 1.0));
                    modified = true;
                    break;
                }
                case "satMod":
                {
                    (double h, double s, double l) = RgbToHsl(r, g, b);
                    (r, g, b) = HslToRgb(h, Math.Clamp(s * factor, 0.0, 1.0), l);
                    modified = true;
                    break;
                }
                case "satOff":
                {
                    (double h, double s, double l) = RgbToHsl(r, g, b);
                    (r, g, b) = HslToRgb(h, Math.Clamp(s + factor, 0.0, 1.0), l);
                    modified = true;
                    break;
                }
            }
        }

        if (!modified)
        {
            return baseHex;
        }

        byte rb = (byte)Math.Clamp((int)Math.Round(r * 255.0), 0, 255);
        byte gb = (byte)Math.Clamp((int)Math.Round(g * 255.0), 0, 255);
        byte bb = (byte)Math.Clamp((int)Math.Round(b * 255.0), 0, 255);
        return string.Create(6, (rb, gb, bb), static (span, rgb) =>
        {
            rgb.rb.TryFormat(span[..2], out _, "X2", CultureInfo.InvariantCulture);
            rgb.gb.TryFormat(span.Slice(2, 2), out _, "X2", CultureInfo.InvariantCulture);
            rgb.bb.TryFormat(span.Slice(4, 2), out _, "X2", CultureInfo.InvariantCulture);
        });
    }

    private static (double H, double S, double L) RgbToHsl(double r, double g, double b)
    {
        r = Math.Clamp(r, 0.0, 1.0);
        g = Math.Clamp(g, 0.0, 1.0);
        b = Math.Clamp(b, 0.0, 1.0);
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) * 0.5;
        double d = max - min;
        if (d < 1e-9)
        {
            return (0.0, 0.0, l);
        }

        double s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
        double h;
        if (max == r)
        {
            h = ((g - b) / d) + (g < b ? 6.0 : 0.0);
        }
        else if (max == g)
        {
            h = ((b - r) / d) + 2.0;
        }
        else
        {
            h = ((r - g) / d) + 4.0;
        }

        return (h / 6.0, s, l);
    }

    private static (double R, double G, double B) HslToRgb(double h, double s, double l)
    {
        if (s < 1e-9)
        {
            return (l, l, l);
        }

        double q = l < 0.5 ? l * (1.0 + s) : l + s - (l * s);
        double p = (2.0 * l) - q;
        return (HueToRgb(p, q, h + (1.0 / 3.0)), HueToRgb(p, q, h), HueToRgb(p, q, h - (1.0 / 3.0)));
    }

    private static double HueToRgb(double p, double q, double t)
    {
        if (t < 0.0) t += 1.0;
        if (t > 1.0) t -= 1.0;
        if (t < 1.0 / 6.0) return p + ((q - p) * 6.0 * t);
        if (t < 0.5) return q;
        if (t < 2.0 / 3.0) return p + ((q - p) * ((2.0 / 3.0) - t) * 6.0);
        return p;
    }
}
