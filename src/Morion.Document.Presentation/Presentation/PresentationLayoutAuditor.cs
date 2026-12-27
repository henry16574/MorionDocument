using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace Morion.Document.Presentation;

/// <summary>
/// Severity level reported by <see cref="PresentationLayoutAuditor"/>.
/// </summary>
public enum PresentationLayoutIssueSeverity
{
    /// <summary>Represents the info member.</summary>
    Info = 0,
    /// <summary>Represents the warning member.</summary>
    Warning = 1,
    /// <summary>Represents the error member.</summary>
    Error = 2
}

/// <summary>
/// Single deterministic layout audit finding on a presentation slide.
/// </summary>
public sealed record PresentationLayoutIssue(
    int SlideNumber,
    PresentationLayoutIssueSeverity Severity,
    string Code,
    string Message,
    string? ElementName = null);

/// <summary>
/// Complete deterministic layout &amp; accessibility audit report for a PresentationML package.
/// </summary>
public sealed record PresentationLayoutAuditReport(
    int SlideCount,
    double SlideWidthInches,
    double SlideHeightInches,
    IReadOnlyList<PresentationLayoutIssue> Issues)
{
    /// <summary>Gets or sets the has issues.</summary>
    public bool HasIssues => Issues.Count > 0;
    /// <summary>Gets or sets the error count.</summary>
    public int ErrorCount => Issues.Count(i => i.Severity == PresentationLayoutIssueSeverity.Error);
    /// <summary>Gets or sets the warning count.</summary>
    public int WarningCount => Issues.Count(i => i.Severity == PresentationLayoutIssueSeverity.Warning);
}

/// <summary>
/// Pure-managed deterministic PresentationML layout auditor checking out-of-bounds shapes, safe-margin breaches,
/// sibling content overlap, CJK-aware text overflow, sub-12pt fonts, and WCAG 2.1 luminance contrast.
/// </summary>
public static class PresentationLayoutAuditor
{
    /// <summary>Represents the code out of bounds constant or field.</summary>
    public const string CodeOutOfBounds = "SLIDE_OUT_OF_BOUNDS";
    /// <summary>Represents the code safe margin violation constant or field.</summary>
    public const string CodeSafeMarginViolation = "SLIDE_SAFE_MARGIN_VIOLATION";
    /// <summary>Represents the code element overlap constant or field.</summary>
    public const string CodeElementOverlap = "SLIDE_ELEMENT_OVERLAP";
    /// <summary>Represents the code text overflow constant or field.</summary>
    public const string CodeTextOverflow = "SLIDE_TEXT_OVERFLOW";
    /// <summary>Represents the code font too small constant or field.</summary>
    public const string CodeFontTooSmall = "SLIDE_FONT_TOO_SMALL";
    /// <summary>Represents the code low contrast constant or field.</summary>
    public const string CodeLowContrast = "SLIDE_LOW_CONTRAST";

    private readonly record struct AuditGroupTransform(
        double OffX,
        double OffY,
        double ScaleX,
        double ScaleY,
        double ChOffX,
        double ChOffY)
    {
        public static AuditGroupTransform Identity => new(0.0, 0.0, 1.0, 1.0, 0.0, 0.0);

        public double MapX(double rawX) => OffX + (rawX - ChOffX) * ScaleX;
        public double MapY(double rawY) => OffY + (rawY - ChOffY) * ScaleY;
        public double MapW(double rawW) => rawW * ScaleX;
        public double MapH(double rawH) => rawH * ScaleY;
    }

    private sealed record AuditedElement(
        int OrderIndex,
        string Name,
        string Kind,
        double X,
        double Y,
        double W,
        double H,
        bool HasText,
        bool IsForegroundContent,
        string? FillHex,
        XElement Element);

    /// <summary>Audits a presentation file (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, <c>.sldx</c>) for layout and contrast issues.</summary>
    public static PresentationLayoutAuditReport Audit(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        using FileStream fs = File.OpenRead(path);
        return Audit(fs);
    }

    /// <summary>Audits a presentation package from raw bytes.</summary>
    public static PresentationLayoutAuditReport Audit(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        using var ms = new MemoryStream(bytes, writable: false);
        return Audit(ms);
    }

    /// <summary>Audits a presentation package from a stream.</summary>
    public static PresentationLayoutAuditReport Audit(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        byte[] rawBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(FlatOpcXmlConverter.ReadStreamBytes(stream));
        using var ms = new MemoryStream(rawBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);

        var parts = new List<string>();
        var xmlDocs = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);

        long totalUncompressed = 0;
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
            if (string.IsNullOrEmpty(norm) || norm.EndsWith('/')) continue;

            parts.Add(norm);
            if (norm.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                norm.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = entry.Open();
                xmlDocs[norm] = OoxmlXmlSecurity.LoadSecureXDocumentBounded(s, ref totalUncompressed, norm);
            }
        }

        if (OoxmlFormatCatalog.HasMacroParts(parts, xmlDocs.GetValueOrDefault("[Content_Types].xml")))
        {
            throw new NotSupportedException("Macro-enabled OOXML packages cannot be audited.");
        }

        return AuditXmlParts(xmlDocs);
    }

    private static PresentationLayoutAuditReport AuditXmlParts(Dictionary<string, XDocument> xmlDocs)
    {
        double slideW = 13.333333;
        double slideH = 7.5;
        if (xmlDocs.TryGetValue("ppt/presentation.xml", out XDocument? presDoc) && presDoc.Root is not null)
        {
            XElement? sldSz = presDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "sldSz");
            if (long.TryParse((string?)sldSz?.Attribute("cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cx) &&
                long.TryParse((string?)sldSz?.Attribute("cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cy) &&
                cx > 0 && cy > 0)
            {
                slideW = cx / (double)OoxmlUnits.EmusPerInch;
                slideH = cy / (double)OoxmlUnits.EmusPerInch;
            }
        }

        Dictionary<string, string> schemeColors = PresentationSchemeColorHelper.LoadThemeColorMap(xmlDocs);
        string masterBgHex = ResolveMasterBackgroundHex(xmlDocs, schemeColors);
        List<string> orderedSlideParts = OoxmlPackageInspector.GetOrderedSlidePartPaths(xmlDocs);
        var issues = new List<PresentationLayoutIssue>();

        for (int i = 0; i < orderedSlideParts.Count; i++)
        {
            string slidePart = orderedSlideParts[i];
            if (!xmlDocs.TryGetValue(slidePart, out XDocument? sldDoc) || sldDoc.Root is null) continue;
            AuditSingleSlide(i + 1, slidePart, sldDoc.Root, xmlDocs, slideW, slideH, masterBgHex, schemeColors, issues);
        }

        return new PresentationLayoutAuditReport(
            orderedSlideParts.Count,
            Math.Round(slideW, 4),
            Math.Round(slideH, 4),
            issues);
    }

    private static void AuditSingleSlide(
        int slideNum,
        string slidePart,
        XElement slideRoot,
        Dictionary<string, XDocument> xmlDocs,
        double slideW,
        double slideH,
        string masterBgHex,
        IReadOnlyDictionary<string, string> schemeColors,
        List<PresentationLayoutIssue> issues)
    {
        string slideBgHex = ResolveElementBgHex(slideRoot, schemeColors) ?? masterBgHex;
        XElement? spTree = slideRoot.Descendants().FirstOrDefault(e => e.Name.LocalName == "spTree");
        if (spTree is null) return;

        Dictionary<string, (double X, double Y, double W, double H)> placeholderBounds =
            ResolveSlidePlaceholderBounds(xmlDocs, slidePart);
        var elements = new List<AuditedElement>();
        int order = 0;
        CollectAuditedElements(spTree, AuditGroupTransform.Identity, schemeColors, placeholderBounds, elements, ref order);

        // 1. Out of bounds & safe margin
        foreach (AuditedElement item in elements)
        {
            if (item.X < -0.02 || item.Y < -0.02 ||
                item.X + item.W > slideW + 0.02 ||
                item.Y + item.H > slideH + 0.02)
            {
                issues.Add(new PresentationLayoutIssue(
                    slideNum,
                    PresentationLayoutIssueSeverity.Error,
                    CodeOutOfBounds,
                    string.Create(CultureInfo.InvariantCulture,
                        $"Element '{item.Name}' ({item.X:0.##}, {item.Y:0.##}, {item.W:0.##}x{item.H:0.##} in) extends outside slide canvas ({slideW:0.##}x{slideH:0.##} in)."),
                    item.Name));
            }
            else if (item.HasText || item.Kind is "table" or "chart")
            {
                if (item.X < 0.40 || item.X + item.W > slideW - 0.40 ||
                    item.Y < 0.20 || item.Y + item.H > slideH - 0.10)
                {
                    issues.Add(new PresentationLayoutIssue(
                        slideNum,
                        PresentationLayoutIssueSeverity.Warning,
                        CodeSafeMarginViolation,
                        string.Create(CultureInfo.InvariantCulture,
                            $"Element '{item.Name}' ({item.X:0.##}, {item.Y:0.##}, right={item.X + item.W:0.##}, bottom={item.Y + item.H:0.##} in) breaches slide safe margins."),
                        item.Name));
                }
            }
        }

        // 2. Sibling foreground element overlap
        List<AuditedElement> fg = elements.Where(e => e.IsForegroundContent).ToList();
        for (int i = 0; i < fg.Count; i++)
        {
            AuditedElement a = fg[i];
            for (int j = i + 1; j < fg.Count; j++)
            {
                AuditedElement b = fg[j];
                double ovX = Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X);
                double ovY = Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y);
                if (ovX > 0.06 && ovY > 0.06 && (ovX * ovY) > 0.015)
                {
                    // Skip intentional container enclosing child text/badge
                    if (Encloses(a, b) || Encloses(b, a)) continue;

                    issues.Add(new PresentationLayoutIssue(
                        slideNum,
                        PresentationLayoutIssueSeverity.Warning,
                        CodeElementOverlap,
                        string.Create(CultureInfo.InvariantCulture,
                            $"Elements '{a.Name}' and '{b.Name}' overlap by {ovX:0.##}x{ovY:0.##} in."),
                        a.Name));
                }
            }
        }

        // 3. Text overflow, font size < 12pt, and WCAG luminance contrast
        foreach (AuditedElement item in elements)
        {
            if (item.Kind == "shape" && item.HasText)
            {
                AuditShapeTypographyAndContrast(slideNum, item, elements, slideBgHex, schemeColors, issues);
            }
            else if (item.Kind == "table")
            {
                AuditTableFontSizesAndContrast(slideNum, item, schemeColors, issues);
            }
        }
    }

    private static void CollectAuditedElements(
        XElement container,
        AuditGroupTransform transform,
        IReadOnlyDictionary<string, string> schemeColors,
        IReadOnlyDictionary<string, (double X, double Y, double W, double H)> placeholderBounds,
        List<AuditedElement> elements,
        ref int order)
    {
        foreach (XElement el in container.Elements())
        {
            string local = el.Name.LocalName;
            if (local is "nvGrpSpPr" or "grpSpPr")
            {
                continue;
            }

            if (local == "grpSp")
            {
                AuditGroupTransform childTransform = ComposeChildGroupTransform(el, transform);
                CollectAuditedElements(el, childTransform, schemeColors, placeholderBounds, elements, ref order);
                continue;
            }

            string name = (string?)el.Descendants().FirstOrDefault(e => e.Name.LocalName == "cNvPr")?.Attribute("name") ?? local;
            if (name.StartsWith("Watermark", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!TryReadBoundsInches(el, out double rawX, out double rawY, out double rawW, out double rawH) &&
                !TryResolveInheritedPlaceholderBounds(el, placeholderBounds, out rawX, out rawY, out rawW, out rawH))
            {
                continue;
            }

            double x = transform.MapX(rawX);
            double y = transform.MapY(rawY);
            double w = transform.MapW(rawW);
            double h = transform.MapH(rawH);

            string kind = local switch
            {
                "sp" => "shape",
                "cxnSp" => "connector",
                "pic" => "image",
                "graphicFrame" => el.Descendants().Any(d => d.Name.LocalName == "tbl") ? "table"
                    : (el.Descendants().Any(d => d.Name.LocalName == "chart") ? "chart" : "graphic"),
                _ => local
            };

            if (kind == "table")
            {
                long rowEmuSum = 0;
                foreach (XElement tr in el.Descendants().Where(d => d.Name.LocalName == "tr"))
                {
                    if (long.TryParse((string?)tr.Attribute("h"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long trH) && trH > 0)
                    {
                        rowEmuSum += trH;
                    }
                }

                if (rowEmuSum > 0)
                {
                    double actualRowsH = transform.MapH(rowEmuSum / (double)OoxmlUnits.EmusPerInch);
                    if (actualRowsH > h) h = actualRowsH;
                }
            }

            bool hasText = local == "sp" && el.Descendants().Any(t => t.Name.LocalName == "t" && !string.IsNullOrWhiteSpace(t.Value));
            bool isForeground = hasText || kind is "table" or "chart" or "image";
            string? fillHex = local == "sp" ? ResolveShapeFillHex(el, schemeColors) : null;

            elements.Add(new AuditedElement(order++, name, kind, x, y, w, h, hasText, isForeground, fillHex, el));
        }
    }

    private static AuditGroupTransform ComposeChildGroupTransform(XElement grpSp, AuditGroupTransform parent)
    {
        XElement? grpSpPr = grpSp.Elements().FirstOrDefault(e => e.Name.LocalName == "grpSpPr");
        XElement? xfrm = grpSpPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "xfrm");
        if (xfrm is null)
        {
            return parent;
        }

        XElement? off = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "off");
        XElement? ext = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "ext");
        XElement? chOff = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "chOff");
        XElement? chExt = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "chExt");

        if (!TryReadEmuPairInches(off, "x", "y", out double offX, out double offY) ||
            !TryReadEmuPairInches(ext, "cx", "cy", out double extW, out double extH))
        {
            return parent;
        }

        double chOffX = offX;
        double chOffY = offY;
        double chExtW = extW;
        double chExtH = extH;
        if (TryReadEmuPairInches(chOff, "x", "y", out double parsedChOffX, out double parsedChOffY))
        {
            chOffX = parsedChOffX;
            chOffY = parsedChOffY;
        }

        if (TryReadEmuPairInches(chExt, "cx", "cy", out double parsedChExtW, out double parsedChExtH))
        {
            chExtW = parsedChExtW;
            chExtH = parsedChExtH;
        }

        double mappedOffX = parent.MapX(offX);
        double mappedOffY = parent.MapY(offY);
        double mappedW = parent.MapW(extW);
        double mappedH = parent.MapH(extH);
        double scaleX = chExtW > 1e-6 ? mappedW / chExtW : parent.ScaleX;
        double scaleY = chExtH > 1e-6 ? mappedH / chExtH : parent.ScaleY;
        return new AuditGroupTransform(mappedOffX, mappedOffY, scaleX, scaleY, chOffX, chOffY);
    }

    private static bool TryReadEmuPairInches(
        XElement? el,
        string attrA,
        string attrB,
        out double aIn,
        out double bIn)
    {
        aIn = 0.0;
        bIn = 0.0;
        if (el is null)
        {
            return false;
        }

        if (!long.TryParse((string?)el.Attribute(attrA), NumberStyles.Integer, CultureInfo.InvariantCulture, out long rawA) ||
            !long.TryParse((string?)el.Attribute(attrB), NumberStyles.Integer, CultureInfo.InvariantCulture, out long rawB))
        {
            return false;
        }

        aIn = rawA / (double)OoxmlUnits.EmusPerInch;
        bIn = rawB / (double)OoxmlUnits.EmusPerInch;
        return true;
    }

    private static void AuditShapeTypographyAndContrast(
        int slideNum,
        AuditedElement item,
        List<AuditedElement> allElements,
        string slideBgHex,
        IReadOnlyDictionary<string, string> schemeColors,
        List<PresentationLayoutIssue> issues)
    {
        XElement? txBody = item.Element.Elements().FirstOrDefault(e => e.Name.LocalName == "txBody");
        if (txBody is null) return;

        // Font size & contrast audit across all visible runs
        string effectiveBg = ResolveEffectiveBackgroundHex(item, allElements, slideBgHex);
        double? smallestFontPt = null;
        double worstContrast = double.MaxValue;
        double worstRequired = 4.5;
        string? worstFgHex = null;

        List<XElement> paragraphs = txBody.Elements().Where(e => e.Name.LocalName == "p").ToList();
        var paraTexts = new List<string>(paragraphs.Count);
        double totalEstimatedH = 0.0;

        XElement? bodyPr = txBody.Elements().FirstOrDefault(e => e.Name.LocalName == "bodyPr");
        double lInsIn = ReadAttrEmuInches(bodyPr, "lIns", 0.10);
        double rInsIn = ReadAttrEmuInches(bodyPr, "rIns", 0.10);
        double tInsIn = ReadAttrEmuInches(bodyPr, "tIns", 0.05);
        double bInsIn = ReadAttrEmuInches(bodyPr, "bIns", 0.05);
        double usableW = Math.Max(0.25, item.W - lInsIn - rInsIn);

        XElement? normAutofit = bodyPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "normAutofit");
        bool hasAutofit = normAutofit is not null;
        double fontScale = 1.0;
        if (normAutofit is not null &&
            double.TryParse((string?)normAutofit.Attribute("fontScale"), NumberStyles.Float, CultureInfo.InvariantCulture, out double fsVal) &&
            fsVal > 10000)
        {
            fontScale = Math.Clamp(fsVal / 100000.0, 0.40, 1.0);
        }

        for (int pi = 0; pi < paragraphs.Count; pi++)
        {
            XElement p = paragraphs[pi];
            List<string> pLines = ExtractParagraphLinesWithBreaks(p);
            string pText = string.Join('\n', pLines);
            paraTexts.Add(pText);

            XElement? pPr = p.Elements().FirstOrDefault(e => e.Name.LocalName == "pPr");
            double marLIn = ReadAttrEmuInches(pPr, "marL", 0.0);
            double lineSpacing = 1.20;
            XElement? spcPct = pPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "lnSpc")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "spcPct");
            if (double.TryParse((string?)spcPct?.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct) && pct >= 80000)
            {
                lineSpacing = pct / 100000.0;
            }

            double spcAftPt = 0.0;
            XElement? spcPts = pPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "spcAft")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "spcPts");
            if (double.TryParse((string?)spcPts?.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double aft) && aft > 0)
            {
                spcAftPt = aft / 100.0;
            }

            double paraMaxPt = 14.0;
            bool paraBold = false;
            bool hasRunPt = false;

            foreach (XElement r in EnumerateParagraphTextRuns(p))
            {
                string runText = string.Concat(r.Elements().Where(e => e.Name.LocalName == "t").Select(t => t.Value));
                if (string.IsNullOrWhiteSpace(runText)) continue;

                XElement? rPr = r.Elements().FirstOrDefault(e => e.Name.LocalName == "rPr");
                double runPt = 14.0;
                if (double.TryParse((string?)rPr?.Attribute("sz"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sz) && sz > 0)
                {
                    runPt = sz / 100.0;
                    smallestFontPt = smallestFontPt.HasValue ? Math.Min(smallestFontPt.Value, runPt) : runPt;
                    paraMaxPt = hasRunPt ? Math.Max(paraMaxPt, runPt) : runPt;
                    hasRunPt = true;
                }

                bool isBold = string.Equals((string?)rPr?.Attribute("b"), "1", StringComparison.Ordinal);
                if (isBold) paraBold = true;

                string? fgHex = PresentationSchemeColorHelper.ResolveColorElementHex(
                    rPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"),
                    schemeColors);
                if (!string.IsNullOrEmpty(fgHex))
                {
                    double ratio = DocumentColor.GetContrastRatio(effectiveBg, fgHex);
                    bool large = runPt >= 18.0 || (isBold && runPt >= 14.0);
                    double required = large ? 3.0 : 4.5;
                    if (ratio < required - 0.05 && ratio < worstContrast)
                    {
                        worstContrast = ratio;
                        worstRequired = required;
                        worstFgHex = fgHex;
                    }
                }
            }

            double effectivePt = paraMaxPt * fontScale;
            double pUsableW = Math.Max(0.25, usableW - Math.Min(marLIn, usableW * 0.4));
            int lines = PresentationTypographyHelper.EstimateWrappedLineCount(pLines, pUsableW, effectivePt, paraBold);
            totalEstimatedH += lines * ((effectivePt * lineSpacing) / 72.0);
            if (pi < paragraphs.Count - 1) totalEstimatedH += spcAftPt / 72.0;
        }

        totalEstimatedH += tInsIn + bInsIn;

        if (smallestFontPt.HasValue && smallestFontPt.Value < 11.95)
        {
            issues.Add(new PresentationLayoutIssue(
                slideNum,
                PresentationLayoutIssueSeverity.Warning,
                CodeFontTooSmall,
                string.Create(CultureInfo.InvariantCulture,
                    $"Element '{item.Name}' uses font size {smallestFontPt.Value:0.#}pt (recommended minimum is 12pt)."),
                item.Name));
        }

        if (worstFgHex is not null)
        {
            issues.Add(new PresentationLayoutIssue(
                slideNum,
                PresentationLayoutIssueSeverity.Warning,
                CodeLowContrast,
                string.Create(CultureInfo.InvariantCulture,
                    $"Element '{item.Name}' has low WCAG contrast {worstContrast:0.00}:1 (text #{worstFgHex} on #{effectiveBg}; minimum {worstRequired:0.0}:1)."),
                item.Name));
        }

        double overflowRatio = hasAutofit && fontScale >= 0.99 ? 1.55 : 1.25;
        if (item.H > 0.15 && totalEstimatedH > item.H * overflowRatio && (totalEstimatedH - item.H) > 0.18)
        {
            issues.Add(new PresentationLayoutIssue(
                slideNum,
                PresentationLayoutIssueSeverity.Warning,
                CodeTextOverflow,
                string.Create(CultureInfo.InvariantCulture,
                    $"Element '{item.Name}' estimated text height ({totalEstimatedH:0.##} in) exceeds container height ({item.H:0.##} in)."),
                item.Name));
        }
    }

    private static void AuditTableFontSizesAndContrast(
        int slideNum,
        AuditedElement item,
        IReadOnlyDictionary<string, string> schemeColors,
        List<PresentationLayoutIssue> issues)
    {
        double? smallest = null;
        double worstContrast = double.MaxValue;
        double worstRequired = 4.5;
        string? worstFgHex = null;
        string? worstCellBgHex = null;

        foreach (XElement tc in item.Element.Descendants().Where(e => e.Name.LocalName == "tc"))
        {
            XElement? tcPr = tc.Elements().FirstOrDefault(e => e.Name.LocalName == "tcPr");
            string? cellBg = PresentationSchemeColorHelper.ResolveColorElementHex(
                tcPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"),
                schemeColors);

            foreach (XElement p in tc.Descendants().Where(e => e.Name.LocalName == "p"))
            {
                foreach (XElement r in EnumerateParagraphTextRuns(p))
                {
                    string text = string.Concat(r.Elements().Where(e => e.Name.LocalName == "t").Select(t => t.Value));
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    XElement? rPr = r.Elements().FirstOrDefault(e => e.Name.LocalName == "rPr");
                    double pt = 14.0;
                    if (double.TryParse((string?)rPr?.Attribute("sz"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sz) && sz > 0)
                    {
                        pt = sz / 100.0;
                        smallest = smallest.HasValue ? Math.Min(smallest.Value, pt) : pt;
                    }

                    if (!string.IsNullOrEmpty(cellBg))
                    {
                        string? fgHex = PresentationSchemeColorHelper.ResolveColorElementHex(
                            rPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"),
                            schemeColors);
                        if (!string.IsNullOrEmpty(fgHex))
                        {
                            bool isBold = string.Equals((string?)rPr?.Attribute("b"), "1", StringComparison.Ordinal);
                            double required = (pt >= 18.0 || (isBold && pt >= 14.0)) ? 3.0 : 4.5;
                            double ratio = DocumentColor.GetContrastRatio(cellBg, fgHex);
                            if (ratio < required - 0.05 && ratio < worstContrast)
                            {
                                worstContrast = ratio;
                                worstRequired = required;
                                worstFgHex = fgHex;
                                worstCellBgHex = cellBg;
                            }
                        }
                    }
                }
            }
        }

        if (smallest.HasValue && smallest.Value < 11.95)
        {
            issues.Add(new PresentationLayoutIssue(
                slideNum,
                PresentationLayoutIssueSeverity.Warning,
                CodeFontTooSmall,
                string.Create(CultureInfo.InvariantCulture,
                    $"Table '{item.Name}' uses font size {smallest.Value:0.#}pt (recommended minimum is 12pt)."),
                item.Name));
        }

        if (worstFgHex is not null && worstCellBgHex is not null)
        {
            issues.Add(new PresentationLayoutIssue(
                slideNum,
                PresentationLayoutIssueSeverity.Warning,
                CodeLowContrast,
                string.Create(CultureInfo.InvariantCulture,
                    $"Table '{item.Name}' has low WCAG contrast {worstContrast:0.00}:1 (text #{worstFgHex} on #{worstCellBgHex}; minimum {worstRequired:0.0}:1)."),
                item.Name));
        }
    }

    private static IEnumerable<XElement> EnumerateParagraphTextRuns(XElement p)
    {
        foreach (XElement child in p.Elements())
        {
            string local = child.Name.LocalName;
            if (local is "r" or "fld")
            {
                yield return child;
            }
            else if (local == "AlternateContent")
            {
                XElement? fallback = child.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback");
                if (fallback is not null)
                {
                    foreach (XElement fbRun in fallback.Elements().Where(e => e.Name.LocalName == "r"))
                    {
                        yield return fbRun;
                    }
                }
            }
        }
    }

    private static string ResolveEffectiveBackgroundHex(AuditedElement target, List<AuditedElement> allElements, string slideBgHex)
    {
        if (!string.IsNullOrEmpty(target.FillHex))
        {
            return target.FillHex!;
        }

        double cx = target.X + target.W * 0.5;
        double cy = target.Y + target.H * 0.5;
        for (int i = target.OrderIndex - 1; i >= 0; i--)
        {
            AuditedElement behind = allElements[i];
            if (string.IsNullOrEmpty(behind.FillHex)) continue;
            if (cx >= behind.X - 0.02 && cx <= behind.X + behind.W + 0.02 &&
                cy >= behind.Y - 0.02 && cy <= behind.Y + behind.H + 0.02)
            {
                return behind.FillHex!;
            }
        }

        return slideBgHex;
    }

    private static string ResolveMasterBackgroundHex(
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, string> schemeColors)
    {
        if (xmlDocs.TryGetValue("ppt/slideMasters/slideMaster1.xml", out XDocument? masterDoc) && masterDoc.Root is not null)
        {
            string? bg = ResolveElementBgHex(masterDoc.Root, schemeColors);
            if (!string.IsNullOrEmpty(bg)) return bg!;
        }

        if (schemeColors.TryGetValue("bg1", out string? bg1) && DocumentColor.TryNormalizeHex(bg1, out string normBg1))
        {
            return normBg1;
        }

        if (schemeColors.TryGetValue("lt1", out string? lt1) && DocumentColor.TryNormalizeHex(lt1, out string normLt1))
        {
            return normLt1;
        }

        return "FFFFFF";
    }

    private static string? ResolveElementBgHex(XElement root, IReadOnlyDictionary<string, string> schemeColors)
    {
        XElement? bgPr = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "bgPr");
        if (bgPr is null)
        {
            XElement? bgRef = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "bgRef");
            return PresentationSchemeColorHelper.ResolveColorElementHex(bgRef, schemeColors);
        }

        string? solid = PresentationSchemeColorHelper.ResolveColorElementHex(
            bgPr.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"),
            schemeColors);
        if (!string.IsNullOrEmpty(solid)) return solid;

        XElement? gradFill = bgPr.Elements().FirstOrDefault(e => e.Name.LocalName == "gradFill");
        if (gradFill is not null)
        {
            foreach (XElement gs in gradFill.Descendants().Where(e => e.Name.LocalName == "gs"))
            {
                string? stopHex = PresentationSchemeColorHelper.ResolveColorElementHex(gs, schemeColors);
                if (!string.IsNullOrEmpty(stopHex)) return stopHex;
            }
        }

        return null;
    }

    private static string? ResolveShapeFillHex(XElement sp, IReadOnlyDictionary<string, string> schemeColors)
    {
        XElement? spPr = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr");
        if (spPr is not null)
        {
            if (spPr.Elements().Any(e => e.Name.LocalName == "noFill"))
            {
                return null;
            }

            string? solid = PresentationSchemeColorHelper.ResolveColorElementHex(
                spPr.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"),
                schemeColors);
            if (!string.IsNullOrEmpty(solid))
            {
                return solid;
            }

            XElement? gradFill = spPr.Elements().FirstOrDefault(e => e.Name.LocalName == "gradFill");
            if (gradFill is not null)
            {
                foreach (XElement gs in gradFill.Descendants().Where(e => e.Name.LocalName == "gs"))
                {
                    string? stopHex = PresentationSchemeColorHelper.ResolveColorElementHex(gs, schemeColors);
                    if (!string.IsNullOrEmpty(stopHex))
                    {
                        return stopHex;
                    }
                }
            }
        }

        XElement? fillRef = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "style")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "fillRef");
        if (fillRef is not null && !string.Equals((string?)fillRef.Attribute("idx"), "0", StringComparison.Ordinal))
        {
            return PresentationSchemeColorHelper.ResolveColorElementHex(fillRef, schemeColors);
        }

        return null;
    }

    private static List<string> ExtractParagraphLinesWithBreaks(XElement p)
    {
        var lines = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (XElement child in p.Elements())
        {
            string local = child.Name.LocalName;
            if (local == "br")
            {
                lines.Add(current.ToString());
                current.Clear();
            }
            else if (local is "r" or "fld")
            {
                foreach (XElement t in child.Elements().Where(e => e.Name.LocalName == "t"))
                {
                    current.Append(t.Value);
                }
            }
            else if (local == "AlternateContent")
            {
                XElement? fallback = child.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback");
                if (fallback is not null)
                {
                    foreach (XElement t in fallback.Descendants().Where(e => e.Name.LocalName == "t"))
                    {
                        current.Append(t.Value);
                    }
                }
            }
        }

        lines.Add(current.ToString());
        return lines;
    }

    private static Dictionary<string, (double X, double Y, double W, double H)> ResolveSlidePlaceholderBounds(
        Dictionary<string, XDocument> xmlDocs,
        string slidePart)
    {
        var map = new Dictionary<string, (double X, double Y, double W, double H)>(StringComparer.OrdinalIgnoreCase);
        string? layoutPart = FindRelatedPartByTypeSuffix(xmlDocs, slidePart, "/slideLayout");
        string? masterPart = layoutPart is not null
            ? FindRelatedPartByTypeSuffix(xmlDocs, layoutPart, "/slideMaster")
            : null;
        masterPart ??= xmlDocs.ContainsKey("ppt/slideMasters/slideMaster1.xml")
            ? "ppt/slideMasters/slideMaster1.xml"
            : null;

        // Populate master first, then override with layout-specific bounds.
        if (masterPart is not null && xmlDocs.TryGetValue(masterPart, out XDocument? masterDoc) && masterDoc.Root is not null)
        {
            CollectPlaceholderBoundsFromDoc(masterDoc.Root, map);
        }

        if (layoutPart is not null && xmlDocs.TryGetValue(layoutPart, out XDocument? layoutDoc) && layoutDoc.Root is not null)
        {
            CollectPlaceholderBoundsFromDoc(layoutDoc.Root, map);
        }

        return map;
    }

    private static void CollectPlaceholderBoundsFromDoc(
        XElement root,
        Dictionary<string, (double X, double Y, double W, double H)> map)
    {
        foreach (XElement sp in root.Descendants().Where(e => e.Name.LocalName == "sp"))
        {
            XElement? ph = sp.Descendants().FirstOrDefault(e => e.Name.LocalName == "ph");
            if (ph is null || !TryReadBoundsInches(sp, out double x, out double y, out double w, out double h))
            {
                continue;
            }

            string type = (string?)ph.Attribute("type") ?? "body";
            string? idx = (string?)ph.Attribute("idx");
            if (!string.IsNullOrEmpty(idx))
            {
                map[$"idx:{idx}"] = (x, y, w, h);
                map[$"type:{type}|idx:{idx}"] = (x, y, w, h);
            }

            map[$"type:{type}"] = (x, y, w, h);
        }
    }

    private static bool TryResolveInheritedPlaceholderBounds(
        XElement el,
        IReadOnlyDictionary<string, (double X, double Y, double W, double H)> placeholderBounds,
        out double xIn,
        out double yIn,
        out double wIn,
        out double hIn)
    {
        xIn = yIn = wIn = hIn = 0.0;
        if (placeholderBounds.Count == 0) return false;

        XElement? ph = el.Descendants().FirstOrDefault(e => e.Name.LocalName == "ph");
        if (ph is null) return false;

        string type = (string?)ph.Attribute("type") ?? "body";
        string? idx = (string?)ph.Attribute("idx");

        if (!string.IsNullOrEmpty(idx) && placeholderBounds.TryGetValue($"type:{type}|idx:{idx}", out var exact))
        {
            (xIn, yIn, wIn, hIn) = exact;
            return true;
        }

        if (!string.IsNullOrEmpty(idx) && placeholderBounds.TryGetValue($"idx:{idx}", out var byIdx))
        {
            (xIn, yIn, wIn, hIn) = byIdx;
            return true;
        }

        if (placeholderBounds.TryGetValue($"type:{type}", out var byType))
        {
            (xIn, yIn, wIn, hIn) = byType;
            return true;
        }

        return false;
    }

    private static string? FindRelatedPartByTypeSuffix(
        Dictionary<string, XDocument> xmlDocs,
        string sourcePartPath,
        string relTypeSuffix)
    {
        string relsPath = Templates.TemplatePackage.BuildRelsPath(sourcePartPath);
        if (!xmlDocs.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null)
        {
            return null;
        }

        string? target = relsDoc.Root.Elements()
            .Where(e => e.Name.LocalName == "Relationship" &&
                        ((string?)e.Attribute("Type"))?.EndsWith(relTypeSuffix, StringComparison.OrdinalIgnoreCase) == true)
            .Select(e => (string?)e.Attribute("Target"))
            .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
        if (string.IsNullOrEmpty(target)) return null;

        string sourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        return OoxmlPackageValidator.ResolveTargetPath(sourceDir, target);
    }

    private static bool Encloses(AuditedElement outer, AuditedElement inner) =>
        outer.X <= inner.X + 0.04 &&
        outer.Y <= inner.Y + 0.04 &&
        outer.X + outer.W >= inner.X + inner.W - 0.04 &&
        outer.Y + outer.H >= inner.Y + inner.H - 0.04 &&
        (outer.W * outer.H) > (inner.W * inner.H * 1.15);

    private static bool TryReadBoundsInches(XElement element, out double xIn, out double yIn, out double wIn, out double hIn)
    {
        xIn = yIn = wIn = hIn = 0.0;
        XElement? xfrm = element.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "xfrm")
            ?? element.Elements().FirstOrDefault(e => e.Name.LocalName == "xfrm");
        XElement? off = xfrm?.Elements().FirstOrDefault(e => e.Name.LocalName == "off");
        XElement? ext = xfrm?.Elements().FirstOrDefault(e => e.Name.LocalName == "ext");
        if (!long.TryParse((string?)off?.Attribute("x"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long x) ||
            !long.TryParse((string?)off?.Attribute("y"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long y) ||
            !long.TryParse((string?)ext?.Attribute("cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cx) ||
            !long.TryParse((string?)ext?.Attribute("cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cy))
        {
            return false;
        }

        xIn = x / (double)OoxmlUnits.EmusPerInch;
        yIn = y / (double)OoxmlUnits.EmusPerInch;
        wIn = cx / (double)OoxmlUnits.EmusPerInch;
        hIn = cy / (double)OoxmlUnits.EmusPerInch;
        return true;
    }

    private static double ReadAttrEmuInches(XElement? el, string attrName, double defaultInches)
    {
        if (el is not null &&
            long.TryParse((string?)el.Attribute(attrName), NumberStyles.Integer, CultureInfo.InvariantCulture, out long emu) &&
            emu >= 0)
        {
            return emu / (double)OoxmlUnits.EmusPerInch;
        }

        return defaultInches;
    }
}
