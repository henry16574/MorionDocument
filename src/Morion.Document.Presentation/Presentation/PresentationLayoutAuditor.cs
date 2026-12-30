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
public static partial class PresentationLayoutAuditor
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

    private static readonly XNamespace P = PresentationSupportXmlWriter.P;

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
        else if (SingleSlidePackageCodec.FindSldxSlidePart(xmlDocs) is { } sldxPart &&
                 xmlDocs.TryGetValue(sldxPart, out XDocument? sldxDoc) &&
                 SingleSlidePackageCodec.TryReadSldxSlideSize(sldxDoc.Root, out long sldxCx, out long sldxCy, out _))
        {
            slideW = sldxCx / (double)OoxmlUnits.EmusPerInch;
            slideH = sldxCy / (double)OoxmlUnits.EmusPerInch;
        }

        List<string> orderedSlideParts = OoxmlPackageInspector.GetOrderedSlidePartPaths(xmlDocs);
        if (orderedSlideParts.Count == 0 &&
            SingleSlidePackageCodec.FindSldxSlidePart(xmlDocs) is { } sldxFallbackPart &&
            xmlDocs.ContainsKey(sldxFallbackPart))
        {
            orderedSlideParts.Add(sldxFallbackPart);
        }

        var issues = new List<PresentationLayoutIssue>();

        for (int i = 0; i < orderedSlideParts.Count; i++)
        {
            string slidePart = orderedSlideParts[i];
            if (!xmlDocs.TryGetValue(slidePart, out XDocument? sldDoc) || sldDoc.Root is null) continue;
            AuditSingleSlide(i + 1, slidePart, sldDoc.Root, xmlDocs, slideW, slideH, issues);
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
        List<PresentationLayoutIssue> issues)
    {
        Dictionary<string, string> schemeColors = PresentationPlaceholderResolver.ResolveSlideColorMap(xmlDocs, slidePart);
        string slideBgHex = ResolveSlideBackgroundHex(xmlDocs, slidePart, schemeColors);
        XElement? spTree = slideRoot.Descendants().FirstOrDefault(e => e.Name.LocalName == "spTree");
        if (spTree is null) return;

        var elements = new List<AuditedElement>();
        int order = 0;
        CollectAuditedElements(spTree, AuditGroupTransform.Identity, xmlDocs, slidePart, schemeColors, elements, ref order);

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
                AuditShapeTypographyAndContrast(slideNum, item, elements, xmlDocs, slidePart, slideBgHex, schemeColors, issues);
            }
            else if (item.Kind == "table")
            {
                AuditTableFontSizesAndContrast(slideNum, item, schemeColors, issues);
            }
        }
    }
}
