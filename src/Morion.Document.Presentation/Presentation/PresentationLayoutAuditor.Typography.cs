using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Presentation;

public static partial class PresentationLayoutAuditor
{
    private static void AuditShapeTypographyAndContrast(
        int slideNum,
        AuditedElement item,
        List<AuditedElement> allElements,
        IReadOnlyDictionary<string, XDocument> xmlDocs,
        string slidePart,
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
            double.IsFinite(fsVal) &&
            fsVal > 10000)
        {
            fontScale = Math.Clamp(fsVal / 100000.0, 0.40, 1.0);
        }

        for (int pi = 0; pi < paragraphs.Count; pi++)
        {
            XElement p = paragraphs[pi];
            List<string> pLines = ExtractParagraphLinesWithBreaks(p);

            XElement? pPr = p.Elements().FirstOrDefault(e => e.Name.LocalName == "pPr");
            int level = int.TryParse((string?)pPr?.Attribute("lvl"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int lvl)
                ? Math.Clamp(lvl, 0, 8)
                : 0;
            ResolvedPlaceholderTextStyle inherited = PresentationPlaceholderResolver.ResolvePlaceholderTextDefaults(
                xmlDocs, slidePart, item.Element, level, schemeColors);

            double marLIn = ReadAttrEmuInches(pPr, "marL", 0.0);
            double lineSpacing = 1.20;
            XElement? spcPct = pPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "lnSpc")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "spcPct");
            if (double.TryParse((string?)spcPct?.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct) &&
                double.IsFinite(pct) &&
                pct >= 80000)
            {
                lineSpacing = pct / 100000.0;
            }

            double spcAftPt = 0.0;
            XElement? spcPts = pPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "spcAft")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "spcPts");
            if (double.TryParse((string?)spcPts?.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double aft) &&
                double.IsFinite(aft) &&
                aft > 0)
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
                double? resolvedPt = double.TryParse((string?)rPr?.Attribute("sz"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sz) &&
                    double.IsFinite(sz) && sz > 0
                    ? sz / 100.0
                    : inherited.FontSizePt;
                double runPt = resolvedPt ?? 14.0;
                if (resolvedPt.HasValue)
                {
                    smallestFontPt = smallestFontPt.HasValue ? Math.Min(smallestFontPt.Value, resolvedPt.Value) : resolvedPt.Value;
                    paraMaxPt = hasRunPt ? Math.Max(paraMaxPt, resolvedPt.Value) : resolvedPt.Value;
                    hasRunPt = true;
                }

                bool isBold = rPr?.Attribute("b") is { } bAttr
                    ? (string.Equals(bAttr.Value, "1", StringComparison.Ordinal) ||
                       string.Equals(bAttr.Value, "true", StringComparison.OrdinalIgnoreCase))
                    : (inherited.Bold ?? false);
                if (isBold) paraBold = true;

                string? fgHex = PresentationSchemeColorHelper.ResolveColorElementHex(
                    rPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"),
                    schemeColors) ?? inherited.ColorHex;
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
                    if (double.TryParse((string?)rPr?.Attribute("sz"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sz) &&
                        double.IsFinite(sz) && sz > 0)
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
                            bool isBold = rPr?.Attribute("b") is { } bAttr &&
                                (string.Equals(bAttr.Value, "1", StringComparison.Ordinal) ||
                                 string.Equals(bAttr.Value, "true", StringComparison.OrdinalIgnoreCase));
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

    private static List<string> ExtractParagraphLinesWithBreaks(XElement p)
    {
        var lines = new List<string>();
        var current = new StringBuilder();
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
