using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Presentation;
using Morion.Document.Templates;

namespace Morion.Document.Export;

internal static class PresentationCSharpConverter
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private const double EmuPerInch = 914400.0;
    private const double EmuPerPoint = 12700.0;

    private readonly record struct GroupEmuTransform(
        double OffX,
        double OffY,
        double ScaleX,
        double ScaleY,
        double ChOffX,
        double ChOffY)
    {
        public static GroupEmuTransform Identity => new(0.0, 0.0, 1.0, 1.0, 0.0, 0.0);
        public double MapX(double rawX) => OffX + (rawX - ChOffX) * ScaleX;
        public double MapY(double rawY) => OffY + (rawY - ChOffY) * ScaleY;
        public double MapW(double rawW) => rawW * ScaleX;
        public double MapH(double rawH) => rawH * ScaleY;
    }

    public static DocumentCSharpExportResult Convert(TemplatePackage pkg, DocumentCSharpExportOptions options)
    {
        XDocument presDoc = pkg.GetRequiredXml("ppt/presentation.xml");
        XElement presRoot = presDoc.Root ?? throw new InvalidDataException("ppt/presentation.xml has no root.");

        XElement? sldSz = presRoot.Element(P + "sldSz");
        double slideCx = double.TryParse((string?)sldSz?.Attribute("cx"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cx) && double.IsFinite(cx) && cx > 0 ? cx : 12192000.0;
        double slideCy = double.TryParse((string?)sldSz?.Attribute("cy"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cy) && double.IsFinite(cy) && cy > 0 ? cy : 6858000.0;
        double slideWIn = slideCx / EmuPerInch;
        double slideHIn = slideCy / EmuPerInch;

        OoxmlCSharpImageFormattingHelper.ExtractFullCoreMetadata(
            pkg, out string? title, out string? author, out string? subject,
            out string? keywords, out string? description, out string? category);

        Dictionary<string, HtmlRelEntry> presRels = HtmlExportShared.GetRelationships(pkg, "ppt/presentation.xml");

        var slideParts = new List<string>();
        foreach (XElement sldId in presRoot.Element(P + "sldIdLst")?.Elements(P + "sldId") ?? Enumerable.Empty<XElement>())
        {
            string? rid = (string?)sldId.Attribute(R + "id");
            if (!string.IsNullOrEmpty(rid) && presRels.TryGetValue(rid, out HtmlRelEntry rel))
            {
                slideParts.Add(rel.Target);
            }
        }

        var assets = new List<DocumentCSharpAsset>();
        var warnings = new List<string>();
        var extraUsings = new SortedSet<string>(StringComparer.Ordinal);
        bool usesFileIo = false;

        var sb = new StringBuilder(4096);
        sb.AppendLine("var pres = MorionDocument.CreatePresentation();");
        CSharpCodeFormattingHelper.EmitMetadataChain(sb, "pres", options, title, author, subject, keywords, description, category);

        if (Math.Abs(slideWIn - 13.3333) < 0.08 && Math.Abs(slideHIn - 7.5) < 0.08)
        {
            sb.AppendLine("pres.WithSlideSize(SlideSizePreset.Widescreen16x9);");
        }
        else if (Math.Abs(slideWIn - 10.0) < 0.08 && Math.Abs(slideHIn - 7.5) < 0.08)
        {
            sb.AppendLine("pres.WithSlideSize(SlideSizePreset.Standard4x3);");
        }
        else
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"pres.WithSlideSizeInches({CSharpCodeFormattingHelper.FormatDouble(slideWIn, 3)}, {CSharpCodeFormattingHelper.FormatDouble(slideHIn, 3)});");
        }

        int textBoxCount = 0;
        int shapeCount = 0;
        int tableCount = 0;
        int imageCount = 0;
        int chartCount = 0;
        int connectorCount = 0;

        for (int i = 0; i < slideParts.Count; i++)
        {
            EmitSlide(
                sb, pkg, slideParts[i], i + 1, options,
                assets, warnings, extraUsings, ref usesFileIo,
                ref textBoxCount, ref shapeCount, ref tableCount, ref imageCount, ref chartCount, ref connectorCount);
        }

        string code = CSharpCodeFormattingHelper.WrapDocumentCode(
            options,
            DocumentCSharpSourceKind.Presentation,
            extraUsings,
            usesFileIo,
            sb.ToString(),
            "pres",
            "generated_presentation.pptx");

        var stats = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["slides"] = CSharpCodeFormattingHelper.FormatInt(slideParts.Count),
            ["textBoxes"] = CSharpCodeFormattingHelper.FormatInt(textBoxCount),
            ["shapes"] = CSharpCodeFormattingHelper.FormatInt(shapeCount),
            ["tables"] = CSharpCodeFormattingHelper.FormatInt(tableCount),
            ["images"] = CSharpCodeFormattingHelper.FormatInt(imageCount),
            ["charts"] = CSharpCodeFormattingHelper.FormatInt(chartCount),
            ["connectors"] = CSharpCodeFormattingHelper.FormatInt(connectorCount)
        };

        return new DocumentCSharpExportResult(
            code,
            DocumentCSharpSourceKind.Presentation,
            options.CodeStyle,
            options.ImageMode,
            assets,
            stats,
            warnings);
    }

    private static void EmitSlide(
        StringBuilder sb,
        TemplatePackage pkg,
        string slidePart,
        int slideNum,
        DocumentCSharpExportOptions options,
        List<DocumentCSharpAsset> assets,
        List<string> warnings,
        SortedSet<string> extraUsings,
        ref bool usesFileIo,
        ref int textBoxCount,
        ref int shapeCount,
        ref int tableCount,
        ref int imageCount,
        ref int chartCount,
        ref int connectorCount)
    {
        string normSlidePart = TemplatePackage.NormalizePartPath(slidePart);
        if (!pkg.XmlParts.TryGetValue(normSlidePart, out XDocument? slideDoc) || slideDoc.Root is null)
        {
            return;
        }

        Dictionary<string, string> schemeColors = PresentationPlaceholderResolver.ResolveSlideColorMap(pkg.XmlParts, normSlidePart);
        Dictionary<string, HtmlRelEntry> slideRels = HtmlExportShared.GetRelationships(pkg, normSlidePart);
        XElement? cSld = slideDoc.Root.Element(P + "cSld");

        if (options.IncludeComments)
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"// Slide {slideNum}"));
        }
        sb.AppendLine("pres.AddSlide(slide =>");
        sb.AppendLine("{");

        if (PresentationPlaceholderResolver.IsSlideHidden(slideDoc.Root))
        {
            sb.AppendLine("    slide.WithHidden(true);");
        }

        EmitSlideTransition(sb, slideDoc.Root, extraUsings);
        (XElement? bgEl, _) = PresentationPlaceholderResolver.ResolveBackgroundElement(pkg.XmlParts, normSlidePart);
        EmitSlideBackground(sb, bgEl, schemeColors);

        XElement? spTree = cSld?.Element(P + "spTree");
        if (spTree is not null)
        {
            EmitShapeTree(
                sb, "slide", "    ", spTree, GroupEmuTransform.Identity, pkg, normSlidePart, slideRels, schemeColors,
                options, assets, warnings, extraUsings, ref usesFileIo,
                ref textBoxCount, ref shapeCount, ref tableCount, ref imageCount, ref chartCount, ref connectorCount);
        }

        if (options.IncludeSpeakerNotes)
        {
            string? notes = ExtractNotesText(pkg, normSlidePart);
            if (!string.IsNullOrWhiteSpace(notes))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    slide.WithSpeakerNotes({CSharpCodeFormattingHelper.EscapeString(notes)});");
            }
        }

        sb.AppendLine("});");
    }

    private static void EmitSlideTransition(StringBuilder sb, XElement slideRoot, SortedSet<string> extraUsings)
    {
        PresentationReadTransition? tr = PresentationTransitionsWriter.ReadTransition(slideRoot);
        if (tr is null || tr.Kind == SlideTransitionKind.None) return;

        extraUsings.Add("Morion.Document.Presentation");
        string advArg = tr.AdvanceAfterMs.HasValue
            ? tr.AdvanceAfterMs.Value.ToString(CultureInfo.InvariantCulture)
            : "null";
        sb.AppendLine(CultureInfo.InvariantCulture, $"    slide.WithTransition(SlideTransitionKind.{tr.Kind}, SlideTransitionSpeed.{tr.Speed}, {advArg});");
    }

    private static void EmitSlideBackground(
        StringBuilder sb,
        XElement? bgEl,
        IReadOnlyDictionary<string, string> schemeColors)
    {
        if (bgEl is null) return;
        XElement? bgPr = bgEl.Element(P + "bgPr");
        if (bgPr is null)
        {
            string? refHex = ResolveHex(bgEl.Element(P + "bgRef"), schemeColors);
            if (refHex is not null)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    slide.BackgroundColor({CSharpCodeFormattingHelper.EscapeString(refHex)});");
            }
            return;
        }

        if (bgPr.Element(A + "gradFill") is { } grad)
        {
            List<XElement> stops = grad.Element(A + "gsLst")?.Elements(A + "gs").ToList() ?? [];
            if (stops.Count >= 2)
            {
                string c1 = ResolveHex(stops[0], schemeColors) ?? "#0F6CBD";
                string c2 = ResolveHex(stops[^1], schemeColors) ?? "#115EA3";
                double ang = double.TryParse((string?)grad.Element(A + "lin")?.Attribute("ang"),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out double rawAng) && double.IsFinite(rawAng)
                    ? (rawAng / 60000.0) % 360.0
                    : 135.0;
                sb.AppendLine(CultureInfo.InvariantCulture, $"    slide.BackgroundGradient({CSharpCodeFormattingHelper.EscapeString(c1)}, {CSharpCodeFormattingHelper.EscapeString(c2)}, {CSharpCodeFormattingHelper.FormatDouble(ang, 1)});");
                return;
            }
        }

        string? solidHex = ResolveHex(bgPr.Element(A + "solidFill"), schemeColors);
        if (solidHex is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"    slide.BackgroundColor({CSharpCodeFormattingHelper.EscapeString(solidHex)});");
        }
    }

    private static void EmitShapeTree(
        StringBuilder sb,
        string targetVar,
        string indent,
        XElement container,
        GroupEmuTransform transform,
        TemplatePackage pkg,
        string slidePart,
        Dictionary<string, HtmlRelEntry> slideRels,
        IReadOnlyDictionary<string, string> schemeColors,
        DocumentCSharpExportOptions options,
        List<DocumentCSharpAsset> assets,
        List<string> warnings,
        SortedSet<string> extraUsings,
        ref bool usesFileIo,
        ref int textBoxCount,
        ref int shapeCount,
        ref int tableCount,
        ref int imageCount,
        ref int chartCount,
        ref int connectorCount)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name == P + "sp")
            {
                EmitShapeOrTextBox(sb, targetVar, indent, child, transform, pkg, slidePart, schemeColors, ref textBoxCount, ref shapeCount);
            }
            else if (child.Name == P + "grpSp")
            {
                XElement? grpXfrm = child.Element(P + "grpSpPr")?.Element(A + "xfrm");
                (double gx, double gy, double gw, double gh) = ReadBoxInches(grpXfrm, transform);
                GroupEmuTransform nextTransform = ComposeGroupTransform(child, transform);
                string? rawGrpName = (string?)child.Element(P + "nvGrpSpPr")?.Element(P + "cNvPr")?.Attribute("name");
                string grpName = string.IsNullOrWhiteSpace(rawGrpName) ? "Group" : rawGrpName;
                if (gw > 0.05 && gh > 0.05)
                {
                    string childVar = targetVar == "slide" ? "grp" : targetVar + "Child";
                    sb.AppendLine(CultureInfo.InvariantCulture,
                        $"{indent}{targetVar}.AddGroup({CSharpCodeFormattingHelper.EscapeString(grpName)}, {CSharpCodeFormattingHelper.FormatDouble(gx)}, {CSharpCodeFormattingHelper.FormatDouble(gy)}, {CSharpCodeFormattingHelper.FormatDouble(gw)}, {CSharpCodeFormattingHelper.FormatDouble(gh)}, {childVar} =>");
                    sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}{{");
                    EmitShapeTree(
                        sb, childVar, indent + "    ", child, nextTransform, pkg, slidePart, slideRels, schemeColors,
                        options, assets, warnings, extraUsings, ref usesFileIo,
                        ref textBoxCount, ref shapeCount, ref tableCount, ref imageCount, ref chartCount, ref connectorCount);
                    sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}}});");
                }
                else
                {
                    EmitShapeTree(
                        sb, targetVar, indent, child, nextTransform, pkg, slidePart, slideRels, schemeColors,
                        options, assets, warnings, extraUsings, ref usesFileIo,
                        ref textBoxCount, ref shapeCount, ref tableCount, ref imageCount, ref chartCount, ref connectorCount);
                }
            }
            else if (child.Name == P + "cxnSp")
            {
                EmitConnector(sb, targetVar, indent, child, transform, schemeColors, extraUsings, ref connectorCount);
            }
            else if (child.Name == P + "pic")
            {
                EmitPicture(sb, targetVar, indent, child, transform, pkg, slidePart, slideRels, options, assets, warnings, ref usesFileIo, ref imageCount);
            }
            else if (child.Name == P + "graphicFrame")
            {
                EmitGraphicFrame(sb, targetVar, indent, child, transform, pkg, slidePart, slideRels, schemeColors, extraUsings, ref tableCount, ref chartCount);
            }
            else if (child.Name.LocalName == "AlternateContent")
            {
                XElement? branch = SelectSupportedCSharpAlternateContentBranch(child);
                if (branch is not null)
                {
                    EmitShapeTree(
                        sb, targetVar, indent, branch, transform, pkg, slidePart, slideRels, schemeColors,
                        options, assets, warnings, extraUsings, ref usesFileIo,
                        ref textBoxCount, ref shapeCount, ref tableCount, ref imageCount, ref chartCount, ref connectorCount);
                }
            }
        }
    }

    private static XElement? SelectSupportedCSharpAlternateContentBranch(XElement altContent)
    {
        foreach (XElement choice in altContent.Elements().Where(e => e.Name.LocalName == "Choice"))
        {
            if (HasSupportedCSharpSlideChild(choice))
            {
                return choice;
            }
        }

        return altContent.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback");
    }

    private static bool HasSupportedCSharpSlideChild(XElement container)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name == P + "sp" || child.Name == P + "grpSp" || child.Name == P + "cxnSp" || child.Name == P + "pic")
            {
                return true;
            }

            if (child.Name == P + "graphicFrame")
            {
                if (child.Descendants(C + "chart").Any() || child.Descendants(A + "tbl").Any())
                {
                    return true;
                }

                continue;
            }

            if (child.Name.LocalName == "AlternateContent" && SelectSupportedCSharpAlternateContentBranch(child) is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static void EmitConnector(
        StringBuilder sb,
        string targetVar,
        string indent,
        XElement cxnSp,
        GroupEmuTransform transform,
        IReadOnlyDictionary<string, string> schemeColors,
        SortedSet<string> extraUsings,
        ref int connectorCount)
    {
        XElement? spPr = cxnSp.Element(P + "spPr");
        XElement? xfrm = spPr?.Element(A + "xfrm");
        (double x, double y, double w, double h) = ReadBoxInches(xfrm, transform);
        bool flipH = string.Equals((string?)xfrm?.Attribute("flipH"), "1", StringComparison.Ordinal);
        bool flipV = string.Equals((string?)xfrm?.Attribute("flipV"), "1", StringComparison.Ordinal);
        double x1 = flipH ? x + w : x;
        double y1 = flipV ? y + h : y;
        double x2 = flipH ? x : x + w;
        double y2 = flipV ? y : y + h;

        XElement? ln = spPr?.Element(A + "ln");
        string color = ResolveHex(ln?.Element(A + "solidFill"), schemeColors) ?? "#0F6CBD";
        double widthPt = double.TryParse((string?)ln?.Attribute("w"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lnEmu) && double.IsFinite(lnEmu) && lnEmu > 0
            ? Math.Clamp(lnEmu / EmuPerPoint, 0.5, 8.0) : 1.5;
        string prst = (string?)spPr?.Element(A + "prstGeom")?.Attribute("prst") ?? "straightConnector1";
        SlideConnectorPreset preset = prst.StartsWith("bent", StringComparison.OrdinalIgnoreCase) ? SlideConnectorPreset.Bent
            : prst.StartsWith("curved", StringComparison.OrdinalIgnoreCase) ? SlideConnectorPreset.Curved
            : SlideConnectorPreset.Straight;

        extraUsings.Add("Morion.Document.Presentation");
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"{indent}{targetVar}.AddConnector({CSharpCodeFormattingHelper.FormatDouble(x1)}, {CSharpCodeFormattingHelper.FormatDouble(y1)}, {CSharpCodeFormattingHelper.FormatDouble(x2)}, {CSharpCodeFormattingHelper.FormatDouble(y2)}, c => c.Preset(SlideConnectorPreset.{preset}).Color({CSharpCodeFormattingHelper.EscapeString(color)}).WidthPt({CSharpCodeFormattingHelper.FormatDouble(widthPt)}));");
        connectorCount++;
    }

    private static void EmitShapeOrTextBox(
        StringBuilder sb,
        string targetVar,
        string indent,
        XElement sp,
        GroupEmuTransform transform,
        TemplatePackage pkg,
        string slidePart,
        IReadOnlyDictionary<string, string> schemeColors,
        ref int textBoxCount,
        ref int shapeCount)
    {
        XElement? spPr = sp.Element(P + "spPr");
        (double xIn, double yIn, double wIn, double hIn) = ReadElementBoxInches(sp, spPr?.Element(A + "xfrm"), transform, pkg, slidePart);
        if (wIn <= 0.01 && hIn <= 0.01) return;

        XElement? cNvPr = sp.Element(P + "nvSpPr")?.Element(P + "cNvPr");
        string name = (string?)cNvPr?.Attribute("name") ?? string.Empty;
        if (name.StartsWith("Watermark", StringComparison.OrdinalIgnoreCase)) return;

        string? eqLatex = TryExtractEquationLatex(cNvPr, sp.Element(P + "txBody"));
        if (!string.IsNullOrWhiteSpace(eqLatex))
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{indent}{targetVar}.AddEquation({CSharpCodeFormattingHelper.EscapeString(eqLatex)}, {CSharpCodeFormattingHelper.FormatDouble(xIn)}, {CSharpCodeFormattingHelper.FormatDouble(yIn)}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(0.2, wIn))}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(0.2, hIn))});"));
            textBoxCount++;
            return;
        }

        string? prst = (string?)spPr?.Element(A + "prstGeom")?.Attribute("prst");
        string? fillHex = ResolveHex(spPr?.Element(A + "solidFill"), schemeColors);
        XElement? ln = spPr?.Element(A + "ln");
        string? borderHex = ResolveHex(ln?.Element(A + "solidFill"), schemeColors);
        double borderPt = double.TryParse((string?)ln?.Attribute("w"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lnEmu) && double.IsFinite(lnEmu) && lnEmu > 0
            ? Math.Clamp(lnEmu / EmuPerPoint, 0.5, 8.0)
            : 1.0;

        XElement? txBody = sp.Element(P + "txBody");
        string plainText = ExtractTxBodyText(txBody);
        bool hasText = !string.IsNullOrWhiteSpace(plainText);

        ShapeKind? shapeKind = MapShapeKind(prst);
        bool isExplicitShape = shapeKind.HasValue && shapeKind.Value != ShapeKind.Rectangle;
        if (!hasText || (isExplicitShape && fillHex is not null))
        {
            if (fillHex is null && borderHex is null && !hasText) return;

            ShapeKind effectiveKind = shapeKind ?? ShapeKind.Rectangle;
            var styleCalls = new List<string>();
            if (fillHex is not null) styleCalls.Add($".Fill({CSharpCodeFormattingHelper.EscapeString(fillHex)})");
            if (borderHex is not null) styleCalls.Add($".Border({CSharpCodeFormattingHelper.EscapeString(borderHex)}, {CSharpCodeFormattingHelper.FormatDouble(borderPt)})");
            if (hasText)
            {
                ExtractPrimaryRunStyle(txBody, schemeColors, out double fs, out bool bold, out _, out string? textColor, out _);
                string colorArg = textColor is not null ? CSharpCodeFormattingHelper.EscapeString(textColor) : "null";
                styleCalls.Add($".Text({CSharpCodeFormattingHelper.EscapeString(plainText)}, {colorArg}, {CSharpCodeFormattingHelper.FormatDouble(fs, 1)}, {(bold ? "true" : "false")})");
            }

            string cfg = styleCalls.Count > 0 ? $", sh => sh{string.Concat(styleCalls)}" : string.Empty;
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{indent}{targetVar}.AddShape(ShapeKind.{effectiveKind}, {CSharpCodeFormattingHelper.FormatDouble(xIn)}, {CSharpCodeFormattingHelper.FormatDouble(yIn)}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(0.05, wIn))}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(0.05, hIn))}{cfg});"));
            shapeCount++;
            return;
        }

        ExtractPrimaryRunStyle(txBody, schemeColors, out double fontSizePt, out bool isBold, out bool isItalic, out string? colorHex, out TextAlignment? align);
        var tbCalls = new List<string>();
        tbCalls.Add($".FontSize({CSharpCodeFormattingHelper.FormatDouble(fontSizePt, 1)})");
        if (isBold) tbCalls.Add(".Bold()");
        if (isItalic) tbCalls.Add(".Italic()");
        if (colorHex is not null) tbCalls.Add($".Color({CSharpCodeFormattingHelper.EscapeString(colorHex)})");
        if (fillHex is not null) tbCalls.Add($".Fill({CSharpCodeFormattingHelper.EscapeString(fillHex)})");
        if (borderHex is not null) tbCalls.Add($".Border({CSharpCodeFormattingHelper.EscapeString(borderHex)}, {CSharpCodeFormattingHelper.FormatDouble(borderPt)})");
        if (align.HasValue && align.Value != TextAlignment.Left) tbCalls.Add($".Align(TextAlignment.{align.Value})");

        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"{indent}{targetVar}.AddTextBox({CSharpCodeFormattingHelper.EscapeString(plainText)}, {CSharpCodeFormattingHelper.FormatDouble(xIn)}, {CSharpCodeFormattingHelper.FormatDouble(yIn)}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(0.1, wIn))}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(0.1, hIn))}, tb => tb{string.Concat(tbCalls)});"));
        textBoxCount++;
    }

    private static void EmitPicture(
        StringBuilder sb,
        string targetVar,
        string indent,
        XElement pic,
        GroupEmuTransform transform,
        TemplatePackage pkg,
        string slidePart,
        Dictionary<string, HtmlRelEntry> slideRels,
        DocumentCSharpExportOptions options,
        List<DocumentCSharpAsset> assets,
        List<string> warnings,
        ref bool usesFileIo,
        ref int imageCount)
    {
        XElement? blip = pic.Element(P + "blipFill")?.Element(A + "blip");
        string? svgRid = (string?)blip?.Descendants().FirstOrDefault(e => e.Name.LocalName == "svgBlip")?.Attribute(R + "embed");
        string? rid = !string.IsNullOrEmpty(svgRid) && slideRels.ContainsKey(svgRid)
            ? svgRid
            : (string?)blip?.Attribute(R + "embed");
        if (string.IsNullOrEmpty(rid) || !slideRels.TryGetValue(rid, out HtmlRelEntry rel)) return;

        string partPath = TemplatePackage.NormalizePartPath(rel.Target);
        if (!pkg.BinaryParts.TryGetValue(partPath, out byte[]? imgBytes) || imgBytes.Length == 0) return;

        (double xIn, double yIn, double wIn, double hIn) = ReadElementBoxInches(pic, pic.Element(P + "spPr")?.Element(A + "xfrm"), transform, pkg, slidePart);

        imageCount++;
        bool registered = CSharpCodeFormattingHelper.RegisterImageAsset(
            assets, imgBytes, options, out string? expr, out string? comment, out bool fileIo, warnings);
        if (fileIo) usesFileIo = true;

        if (!registered)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}{comment}");
            return;
        }

        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"{indent}{targetVar}.AddImage({expr}, {CSharpCodeFormattingHelper.FormatDouble(xIn)}, {CSharpCodeFormattingHelper.FormatDouble(yIn)}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(0.2, wIn))}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(0.2, hIn))});"));
    }

    private static void EmitGraphicFrame(
        StringBuilder sb,
        string targetVar,
        string indent,
        XElement frame,
        GroupEmuTransform transform,
        TemplatePackage pkg,
        string slidePart,
        Dictionary<string, HtmlRelEntry> slideRels,
        IReadOnlyDictionary<string, string> schemeColors,
        SortedSet<string> extraUsings,
        ref int tableCount,
        ref int chartCount)
    {
        (double xIn, double yIn, double wIn, double hIn) = ReadElementBoxInches(frame, frame.Element(P + "xfrm"), transform, pkg, slidePart);

        XElement? chartEl = frame.Descendants(C + "chart").FirstOrDefault();
        if (chartEl is not null)
        {
            string? rid = (string?)chartEl.Attribute(R + "id");
            if (!string.IsNullOrEmpty(rid) && slideRels.TryGetValue(rid, out HtmlRelEntry rel) &&
                pkg.XmlParts.TryGetValue(TemplatePackage.NormalizePartPath(rel.Target), out XDocument? chartDoc))
            {
                try
                {
                    OoxmlChartReadData data = OoxmlChartReader.Read(chartDoc);
                    extraUsings.Add("Morion.Document.Charts");
                    sb.AppendLine(CultureInfo.InvariantCulture,
                        $"{indent}{targetVar}.AddChart(c =>");
                    sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}{{");
                    sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}    c.Type(ChartType.{data.PrimaryChartType});");
                    if (!string.IsNullOrWhiteSpace(data.Title))
                        sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}    c.Title({CSharpCodeFormattingHelper.EscapeString(data.Title)});");
                    if (data.Categories.Count > 0)
                        sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}    c.Categories({string.Join(", ", data.Categories.Select(CSharpCodeFormattingHelper.EscapeString))});");
                    foreach (OoxmlChartReadSeries s in data.Series)
                    {
                        string vals = string.Join(", ", s.Values.Select(v => CSharpCodeFormattingHelper.FormatDouble(v, 4)));
                        sb.AppendLine(CultureInfo.InvariantCulture,
                            $"{indent}    c.AddSeries({CSharpCodeFormattingHelper.EscapeString(s.Name)}, new double[] {{ {vals} }});");
                    }

                    sb.AppendLine(CultureInfo.InvariantCulture,
                        $"{indent}}}, {CSharpCodeFormattingHelper.FormatDouble(xIn)}, {CSharpCodeFormattingHelper.FormatDouble(yIn)}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(1.0, wIn))}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(1.0, hIn))});");
                    chartCount++;
                }
                catch (System.IO.InvalidDataException)
                {
                }
            }
            return;
        }

        XElement? tbl = frame.Descendants(A + "tbl").FirstOrDefault();
        if (tbl is null) return;

        List<XElement> rows = tbl.Elements(A + "tr").ToList();
        if (rows.Count == 0) return;

        var merges = new List<(int R, int C, int RowSpan, int ColSpan)>();
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"{indent}{targetVar}.AddTable({CSharpCodeFormattingHelper.FormatDouble(xIn)}, {CSharpCodeFormattingHelper.FormatDouble(yIn)}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(0.5, wIn))}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(0.5, hIn))}, tbl =>"));
        sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}{{");
        for (int r = 0; r < rows.Count; r++)
        {
            List<XElement> rowTcs = rows[r].Elements(A + "tc").ToList();
            var cells = new List<string>(rowTcs.Count);
            for (int c = 0; c < rowTcs.Count; c++)
            {
                XElement tc = rowTcs[c];
                bool isMergedCont = (string?)tc.Attribute("hMerge") is "1" or "true" || (string?)tc.Attribute("vMerge") is "1" or "true";
                cells.Add(isMergedCont ? "\"\"" : CSharpCodeFormattingHelper.EscapeString(ExtractTxBodyText(tc.Element(A + "txBody"))));
                if (!isMergedCont)
                {
                    int gs = int.TryParse((string?)tc.Attribute("gridSpan"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int g) && g > 1 ? g : 1;
                    int rs = int.TryParse((string?)tc.Attribute("rowSpan"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rv) && rv > 1 ? rv : 1;
                    if (gs > 1 || rs > 1) merges.Add((r, c, rs, gs));
                }
            }

            string rowMethod = r == 0 ? "AddHeaderRow" : "AddRow";
            sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}    tbl.{rowMethod}({string.Join(", ", cells)});");
        }

        foreach ((int mr, int mc, int mrs, int mcs) in merges)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}    tbl.MergeCells({mr}, {mc}, {mrs}, {mcs});");
        }

        string? headerFill = ResolveHex(rows[0].Elements(A + "tc").FirstOrDefault()?.Element(A + "tcPr")?.Element(A + "solidFill"), schemeColors);
        if (headerFill is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}    tbl.HeaderFill({CSharpCodeFormattingHelper.EscapeString(headerFill)});");
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}}});");
        tableCount++;
    }

    private static GroupEmuTransform ComposeGroupTransform(XElement grpSp, GroupEmuTransform parent)
    {
        XElement? xfrm = grpSp.Element(P + "grpSpPr")?.Element(A + "xfrm");
        if (xfrm is null) return parent;
        XElement? off = xfrm.Element(A + "off");
        XElement? ext = xfrm.Element(A + "ext");
        XElement? chOff = xfrm.Element(A + "chOff");
        XElement? chExt = xfrm.Element(A + "chExt");

        if (!double.TryParse((string?)off?.Attribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out double offX) || !double.IsFinite(offX) ||
            !double.TryParse((string?)off?.Attribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out double offY) || !double.IsFinite(offY) ||
            !double.TryParse((string?)ext?.Attribute("cx"), NumberStyles.Float, CultureInfo.InvariantCulture, out double extW) || !double.IsFinite(extW) ||
            !double.TryParse((string?)ext?.Attribute("cy"), NumberStyles.Float, CultureInfo.InvariantCulture, out double extH) || !double.IsFinite(extH))
        {
            return parent;
        }

        double chOffX = double.TryParse((string?)chOff?.Attribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cox) && double.IsFinite(cox) ? cox : offX;
        double chOffY = double.TryParse((string?)chOff?.Attribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out double coy) && double.IsFinite(coy) ? coy : offY;
        double chExtW = double.TryParse((string?)chExt?.Attribute("cx"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cew) && double.IsFinite(cew) ? cew : extW;
        double chExtH = double.TryParse((string?)chExt?.Attribute("cy"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ceh) && double.IsFinite(ceh) ? ceh : extH;

        double absOffX = parent.MapX(offX);
        double absOffY = parent.MapY(offY);
        double absExtW = parent.MapW(extW);
        double absExtH = parent.MapH(extH);

        return new GroupEmuTransform(
            absOffX,
            absOffY,
            chExtW > 1e-6 ? absExtW / chExtW : parent.ScaleX,
            chExtH > 1e-6 ? absExtH / chExtH : parent.ScaleY,
            chOffX,
            chOffY);
    }

    private static (double XIn, double YIn, double WIn, double HIn) ReadElementBoxInches(
        XElement element,
        XElement? xfrm,
        GroupEmuTransform transform,
        TemplatePackage pkg,
        string slidePart)
    {
        if (xfrm is not null)
        {
            (double x, double y, double w, double h) = ReadBoxInches(xfrm, transform);
            if (w > 0.01 || h > 0.01)
            {
                return (x, y, w, h);
            }
        }

        ResolvedPlaceholderTransform resolved = PresentationPlaceholderResolver.ResolveShapeTransform(
            pkg.XmlParts, slidePart, element, allowZeroExtent: true);
        if (!resolved.Found)
        {
            return (0, 0, 0, 0);
        }

        return (
            Math.Max(0.0, transform.MapX(resolved.X) / EmuPerInch),
            Math.Max(0.0, transform.MapY(resolved.Y) / EmuPerInch),
            Math.Max(0.0, transform.MapW(resolved.Cx) / EmuPerInch),
            Math.Max(0.0, transform.MapH(resolved.Cy) / EmuPerInch));
    }

    private static (double XIn, double YIn, double WIn, double HIn) ReadBoxInches(XElement? xfrm, GroupEmuTransform transform)
    {
        if (xfrm is null) return (0, 0, 0, 0);
        XElement? off = xfrm.Element(A + "off");
        XElement? ext = xfrm.Element(A + "ext");
        double rawX = double.TryParse((string?)off?.Attribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ox) && double.IsFinite(ox) ? ox : 0.0;
        double rawY = double.TryParse((string?)off?.Attribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out double oy) && double.IsFinite(oy) ? oy : 0.0;
        double rawW = double.TryParse((string?)ext?.Attribute("cx"), NumberStyles.Float, CultureInfo.InvariantCulture, out double wx) && double.IsFinite(wx) ? wx : 0.0;
        double rawH = double.TryParse((string?)ext?.Attribute("cy"), NumberStyles.Float, CultureInfo.InvariantCulture, out double hy) && double.IsFinite(hy) ? hy : 0.0;

        return (
            Math.Max(0.0, transform.MapX(rawX) / EmuPerInch),
            Math.Max(0.0, transform.MapY(rawY) / EmuPerInch),
            Math.Max(0.0, transform.MapW(rawW) / EmuPerInch),
            Math.Max(0.0, transform.MapH(rawH) / EmuPerInch));
    }

    private static string? TryExtractEquationLatex(XElement? cNvPr, XElement? txBody)
    {
        string? descr = (string?)cNvPr?.Attribute("descr");
        const string marker = "morion-equation-latex:";
        if (!string.IsNullOrEmpty(descr) && descr.StartsWith(marker, StringComparison.Ordinal))
        {
            try
            {
                byte[] utf8 = System.Convert.FromBase64String(descr[marker.Length..]);
                return Encoding.UTF8.GetString(utf8);
            }
            catch (FormatException)
            {
            }
        }

        XElement? omml = txBody?.Descendants().FirstOrDefault(e => e.Name.LocalName is "oMathPara" or "oMath");
        if (omml is not null)
        {
            string latex = Equations.MathAstSerializer.ToLatex(Equations.OmmlXmlCodec.FromOmmlElement(omml));
            if (!string.IsNullOrWhiteSpace(latex)) return latex;
        }

        return null;
    }

    private static string ExtractTxBodyText(XElement? txBody)
    {
        if (txBody is null) return string.Empty;
        var lines = new List<string>();
        foreach (XElement p in txBody.Elements(A + "p"))
        {
            var sb = new StringBuilder();
            foreach (XElement child in p.Elements())
            {
                if (child.Name == A + "r" || child.Name == A + "fld")
                {
                    sb.Append(child.Element(A + "t")?.Value);
                }
                else if (child.Name == A + "br")
                {
                    sb.Append('\n');
                }
                else if (child.Name.LocalName == "AlternateContent")
                {
                    XElement? omml = child.Descendants().FirstOrDefault(e => e.Name.LocalName is "oMathPara" or "oMath");
                    if (omml is not null)
                    {
                        sb.Append(Equations.OmmlXmlCodec.ExtractLinearText(omml));
                    }
                    else
                    {
                        XElement? fb = child.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback");
                        if (fb is not null)
                        {
                            foreach (XElement t in fb.Descendants(A + "t")) sb.Append(t.Value);
                        }
                    }
                }
            }
            lines.Add(sb.ToString());
        }
        return string.Join('\n', lines);
    }

    private static void ExtractPrimaryRunStyle(
        XElement? txBody,
        IReadOnlyDictionary<string, string> schemeColors,
        out double fontSizePt,
        out bool isBold,
        out bool isItalic,
        out string? colorHex,
        out TextAlignment? alignment)
    {
        fontSizePt = 16.0;
        isBold = false;
        isItalic = false;
        colorHex = null;
        alignment = null;
        if (txBody is null) return;

        XElement? firstP = txBody.Elements(A + "p").FirstOrDefault();
        alignment = (string?)firstP?.Element(A + "pPr")?.Attribute("algn") switch
        {
            "ctr" => TextAlignment.Center,
            "r" => TextAlignment.Right,
            "just" => TextAlignment.Justify,
            "l" => TextAlignment.Left,
            _ => null
        };

        XElement? firstRPr = firstP?.Elements(A + "r").FirstOrDefault()?.Element(A + "rPr");
        if (firstRPr is null) return;

        if (double.TryParse((string?)firstRPr.Attribute("sz"), NumberStyles.Float, CultureInfo.InvariantCulture, out double szHun) && double.IsFinite(szHun) && szHun > 0)
        {
            fontSizePt = szHun / 100.0;
        }
        isBold = string.Equals((string?)firstRPr.Attribute("b"), "1", StringComparison.Ordinal);
        isItalic = string.Equals((string?)firstRPr.Attribute("i"), "1", StringComparison.Ordinal);
        colorHex = ResolveHex(firstRPr.Element(A + "solidFill"), schemeColors);
    }

    private static string? ExtractNotesText(TemplatePackage pkg, string slidePart)
    {
        Dictionary<string, HtmlRelEntry> rels = HtmlExportShared.GetRelationships(pkg, slidePart);
        foreach (HtmlRelEntry rel in rels.Values)
        {
            if (rel.IsExternal) continue;
            string norm = TemplatePackage.NormalizePartPath(rel.Target);
            if (!norm.Contains("notesSlide", StringComparison.OrdinalIgnoreCase)) continue;
            if (!pkg.XmlParts.TryGetValue(norm, out XDocument? notesDoc) || notesDoc.Root is null) continue;

            var parts = new List<string>();
            foreach (XElement sp in notesDoc.Descendants(P + "sp"))
            {
                string? phType = (string?)sp.Element(P + "nvSpPr")?.Element(P + "nvPr")?.Element(P + "ph")?.Attribute("type");
                if (phType is not null &&
                    (phType.Equals("sldImg", StringComparison.OrdinalIgnoreCase) ||
                     phType.Equals("sldNum", StringComparison.OrdinalIgnoreCase) ||
                     phType.Equals("hdr", StringComparison.OrdinalIgnoreCase) ||
                     phType.Equals("ftr", StringComparison.OrdinalIgnoreCase) ||
                     phType.Equals("dt", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                string txt = ExtractTxBodyText(sp.Element(P + "txBody"));
                if (!string.IsNullOrWhiteSpace(txt)) parts.Add(txt.Trim());
            }
            return string.Join('\n', parts);
        }
        return null;
    }

    private static ShapeKind? MapShapeKind(string? prst) => prst?.ToLowerInvariant() switch
    {
        "rect" => ShapeKind.Rectangle,
        "roundrect" => ShapeKind.RoundedRectangle,
        "ellipse" => ShapeKind.Ellipse,
        "triangle" or "isotriangle" => ShapeKind.Triangle,
        "rightarrow" => ShapeKind.RightArrow,
        "diamond" => ShapeKind.Diamond,
        "star5" => ShapeKind.Star5,
        "line" => ShapeKind.Line,
        _ => null
    };

    private static string? ResolveHex(XElement? element, IReadOnlyDictionary<string, string> schemeColors)
    {
        string? raw = PresentationSchemeColorHelper.ResolveColorElementHex(element, schemeColors);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return DocumentColor.TryNormalizeHex(raw, out string norm) ? "#" + norm : null;
    }
}
