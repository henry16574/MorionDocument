using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Export;

internal static partial class WordCSharpConverter
{
    private static void EmitTable(StringBuilder sb, XElement tblEl, Dictionary<string, HtmlRelEntry> docRels)
    {
        List<XElement> rowEls = tblEl.Elements(W + "tr").ToList();
        if (rowEls.Count == 0) return;

        var parsedRows = new List<(bool IsHeader, List<ParsedWordCell> Cells)>(rowEls.Count);
        foreach (XElement tr in rowEls)
        {
            bool isHeader = tr.Element(W + "trPr")?.Element(W + "tblHeader") is { } hdr && IsToggleOn(hdr);
            var cells = new List<ParsedWordCell>();
            foreach (XElement tc in tr.Elements(W + "tc"))
            {
                cells.Add(ParseTableCell(tc, docRels));
            }
            parsedRows.Add((isHeader, cells));
        }

        ComputeRowSpans(parsedRows);

        sb.AppendLine("doc.AddTable(t =>");
        sb.AppendLine("{");
        foreach ((bool isHeader, List<ParsedWordCell> cells) in parsedRows)
        {
            string rowMethod = isHeader ? "AddHeaderRow" : "AddRow";
            sb.Append("    t.").Append(rowMethod).AppendLine("(r =>");
            sb.AppendLine("    {");
            foreach (ParsedWordCell cell in cells)
            {
                if (cell.IsVerticalContinue) continue;

                bool hasStyle = cell.ColSpan > 1 || cell.RowSpan > 1 || cell.ShadingHex is not null ||
                                cell.Alignment.HasValue || cell.IsBold || cell.ColorHex is not null;
                if (!hasStyle)
                {
                    sb.Append("        r.AddCell(").Append(CSharpCodeFormattingHelper.EscapeString(cell.Text)).AppendLine(");");
                }
                else
                {
                    sb.Append("        r.AddCell(").Append(CSharpCodeFormattingHelper.EscapeString(cell.Text)).Append(", c => c");
                    if (cell.ColSpan > 1) sb.Append(".ColSpan(").Append(CSharpCodeFormattingHelper.FormatInt(cell.ColSpan)).Append(')');
                    if (cell.RowSpan > 1) sb.Append(".RowSpan(").Append(CSharpCodeFormattingHelper.FormatInt(cell.RowSpan)).Append(')');
                    if (cell.ShadingHex is not null) sb.Append(".Shading(").Append(CSharpCodeFormattingHelper.EscapeString(cell.ShadingHex)).Append(')');
                    if (cell.Alignment.HasValue) sb.Append(CultureInfo.InvariantCulture, $".Align(TextAlignment.{cell.Alignment.Value})");
                    if (cell.IsBold) sb.Append(".Bold()");
                    if (cell.ColorHex is not null) sb.Append(".Color(").Append(CSharpCodeFormattingHelper.EscapeString(cell.ColorHex)).Append(')');
                    sb.AppendLine(");");
                }
            }
            sb.AppendLine("    });");
        }
        sb.AppendLine("});");
    }

    private sealed class ParsedWordCell
    {
        public string Text = string.Empty;
        public int ColSpan = 1;
        public int RowSpan = 1;
        public bool IsVerticalRestart;
        public bool IsVerticalContinue;
        public string? ShadingHex;
        public TextAlignment? Alignment;
        public bool IsBold;
        public string? ColorHex;
    }

    private static ParsedWordCell ParseTableCell(XElement tcEl, Dictionary<string, HtmlRelEntry> docRels)
    {
        XElement? tcPr = tcEl.Element(W + "tcPr");
        int colSpan = int.TryParse((string?)tcPr?.Element(W + "gridSpan")?.Attribute(W + "val"),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out int gs) && gs > 1 ? gs : 1;

        XElement? vMerge = tcPr?.Element(W + "vMerge");
        bool isRestart = vMerge is not null && string.Equals((string?)vMerge.Attribute(W + "val"), "restart", StringComparison.OrdinalIgnoreCase);
        bool isContinue = vMerge is not null && !isRestart;

        string? shadingHex = NormalizeHex((string?)tcPr?.Element(W + "shd")?.Attribute(W + "fill"));
        XElement? firstPara = null;
        string? text = null;
        StringBuilder? multiParaSb = null;
        foreach (XElement p in tcEl.Elements(W + "p"))
        {
            firstPara ??= p;
            string pText = ExtractParagraphPlainText(p);
            if (text is null)
            {
                text = pText;
            }
            else
            {
                multiParaSb ??= new StringBuilder(text.Length + pText.Length + 8).Append(text);
                multiParaSb.Append('\n').Append(pText);
            }
        }

        string finalCellText = multiParaSb is not null ? multiParaSb.ToString() : (text ?? string.Empty);
        TextAlignment? align = firstPara is not null ? ParseAlignment((string?)firstPara.Element(W + "pPr")?.Element(W + "jc")?.Attribute(W + "val")) : null;
        List<WordRunSpec> firstRuns = firstPara is not null ? ExtractRuns(firstPara, docRels) : [];
        bool isBold = firstRuns.Count > 0;
        string? colorHex = null;
        for (int ri = 0; ri < firstRuns.Count; ri++)
        {
            if (!firstRuns[ri].IsBold) isBold = false;
            colorHex ??= firstRuns[ri].ColorHex;
        }
        text = finalCellText;

        return new ParsedWordCell
        {
            Text = text,
            ColSpan = colSpan,
            IsVerticalRestart = isRestart,
            IsVerticalContinue = isContinue,
            ShadingHex = shadingHex,
            Alignment = align,
            IsBold = isBold,
            ColorHex = colorHex
        };
    }

    private static void ComputeRowSpans(List<(bool IsHeader, List<ParsedWordCell> Cells)> rows)
    {
        var activeRestarts = new Dictionary<int, ParsedWordCell>();
        var incrementedOrigins = new HashSet<ParsedWordCell>(ReferenceEqualityComparer.Instance);
        for (int r = 0; r < rows.Count; r++)
        {
            incrementedOrigins.Clear();
            int col = 0;
            foreach (ParsedWordCell cell in rows[r].Cells)
            {
                if (cell.IsVerticalContinue && activeRestarts.TryGetValue(col, out ParsedWordCell? anchor))
                {
                    if (incrementedOrigins.Add(anchor))
                    {
                        anchor.RowSpan++;
                    }
                }
                else
                {
                    for (int k = 0; k < cell.ColSpan; k++)
                    {
                        activeRestarts.Remove(col + k);
                    }

                    if (cell.IsVerticalRestart)
                    {
                        for (int k = 0; k < cell.ColSpan; k++)
                        {
                            activeRestarts[col + k] = cell;
                        }
                    }
                }

                col += cell.ColSpan;
            }
        }
    }

    private readonly record struct WordRunSpec(
        string Text,
        bool IsBold,
        bool IsItalic,
        bool IsUnderline,
        bool IsStrike,
        double? FontSizePt,
        string? ColorHex,
        string? FontName,
        string? HyperlinkUri,
        bool IsLineBreak,
        string? InternalAnchor = null,
        string? EquationLatex = null,
        bool IsDisplayEquation = false)
    {
        public bool HasAnyFormatting =>
            IsBold || IsItalic || IsUnderline || IsStrike || FontSizePt.HasValue ||
            ColorHex is not null || FontName is not null || HyperlinkUri is not null ||
            InternalAnchor is not null || EquationLatex is not null || IsLineBreak;
    }

    private static string BuildRunStyleChain(string varName, WordRunSpec run)
    {
        bool isLink = run.HyperlinkUri is not null || run.InternalAnchor is not null;
        if (!run.IsBold && !run.IsItalic && !(run.IsUnderline && !isLink) && !run.IsStrike &&
            !run.FontSizePt.HasValue && !(run.ColorHex is not null && !isLink) && run.FontName is null)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(32);
        sb.Append(varName);
        if (run.IsBold) sb.Append(".Bold()");
        if (run.IsItalic) sb.Append(".Italic()");
        if (run.IsUnderline && !isLink) sb.Append(".Underline()");
        if (run.IsStrike) sb.Append(".Strikethrough()");
        if (run.FontSizePt.HasValue) sb.Append(CultureInfo.InvariantCulture, $".FontSize({CSharpCodeFormattingHelper.FormatDouble(run.FontSizePt.Value, 1)})");
        if (run.ColorHex is not null && !isLink) sb.Append(CultureInfo.InvariantCulture, $".Color({CSharpCodeFormattingHelper.EscapeString(run.ColorHex)})");
        if (run.FontName is not null) sb.Append(CultureInfo.InvariantCulture, $".FontFamily({CSharpCodeFormattingHelper.EscapeString(run.FontName)})");
        return sb.ToString();
    }

    private static List<WordRunSpec> ExtractRuns(
        XElement container,
        Dictionary<string, HtmlRelEntry> docRels,
        string? activeLink = null,
        string? activeAnchor = null)
    {
        var list = new List<WordRunSpec>();
        foreach (XElement child in container.Elements())
        {
            if (child.Name == W + "hyperlink")
            {
                string? rid = (string?)child.Attribute(R + "id");
                string? anchor = (string?)child.Attribute(W + "anchor");
                string? href = !string.IsNullOrEmpty(rid) && docRels.TryGetValue(rid, out HtmlRelEntry rel) && !string.IsNullOrWhiteSpace(rel.Target)
                    ? rel.Target
                    : activeLink;
                string? resolvedAnchor = href is null && !string.IsNullOrWhiteSpace(anchor)
                    ? anchor.Trim()
                    : activeAnchor;
                list.AddRange(ExtractRuns(child, docRels, href, resolvedAnchor));
                continue;
            }

            if (child.Name == W + "sdt")
            {
                if (child.Element(W + "sdtContent") is { } sdtContent)
                {
                    list.AddRange(ExtractRuns(sdtContent, docRels, activeLink, activeAnchor));
                }
                continue;
            }

            if (child.Name.LocalName == "AlternateContent")
            {
                XElement? choice = child.Elements().FirstOrDefault(e => e.Name.LocalName == "Choice");
                if (choice is not null)
                {
                    list.AddRange(ExtractRuns(choice, docRels, activeLink, activeAnchor));
                }
                continue;
            }

            if (child.Name == W + "ins" || child.Name == W + "moveTo" || child.Name == W + "fldSimple" ||
                child.Name == W + "smartTag" || child.Name == W + "customXml" || child.Name == W + "dir" || child.Name == W + "bdo")
            {
                list.AddRange(ExtractRuns(child, docRels, activeLink, activeAnchor));
                continue;
            }

            if (child.Name.LocalName is "oMathPara" or "oMath")
            {
                string eqLatex = Equations.MathAstSerializer.ToLatex(Equations.OmmlXmlCodec.FromOmmlElement(child));
                if (!string.IsNullOrWhiteSpace(eqLatex))
                {
                    list.Add(new WordRunSpec(
                        string.Empty, false, false, false, false, null, null, null, null, false,
                        EquationLatex: eqLatex,
                        IsDisplayEquation: child.Name.LocalName == "oMathPara"));
                }
                continue;
            }

            if (child.Name != W + "r") continue;

            XElement? rPr = child.Element(W + "rPr");
            bool bold = rPr?.Element(W + "b") is { } bEl && IsToggleOn(bEl);
            bool italic = rPr?.Element(W + "i") is { } iEl && IsToggleOn(iEl);
            bool strike = (rPr?.Element(W + "strike") is { } s1 && IsToggleOn(s1)) ||
                          (rPr?.Element(W + "dstrike") is { } s2 && IsToggleOn(s2));
            string? uVal = (string?)rPr?.Element(W + "u")?.Attribute(W + "val");
            bool underline = rPr?.Element(W + "u") is not null && !string.Equals(uVal, "none", StringComparison.OrdinalIgnoreCase);
            double? fontSizePt = double.TryParse((string?)rPr?.Element(W + "sz")?.Attribute(W + "val"),
                NumberStyles.Float, CultureInfo.InvariantCulture, out double hp) && double.IsFinite(hp) && hp > 0 ? hp / 2.0 : null;
            string? colorHex = NormalizeHex((string?)rPr?.Element(W + "color")?.Attribute(W + "val"));
            XElement? rFonts = rPr?.Element(W + "rFonts");
            string? fontName = (string?)rFonts?.Attribute(W + "ascii")
                ?? (string?)rFonts?.Attribute(W + "eastAsia");

            string? singleText = null;
            StringBuilder? textSb = null;
            foreach (XElement rc in child.Elements())
            {
                if (rc.Name == W + "t")
                {
                    string val = rc.Value;
                    if (val.Length == 0) continue;
                    if (textSb is not null) textSb.Append(val);
                    else if (singleText is null) singleText = val;
                    else textSb = new StringBuilder(singleText.Length + val.Length + 8).Append(singleText).Append(val);
                }
                else if (rc.Name == W + "tab")
                {
                    if (textSb is not null) textSb.Append('\t');
                    else if (singleText is null) singleText = "\t";
                    else textSb = new StringBuilder(singleText.Length + 8).Append(singleText).Append('\t');
                }
                else if (rc.Name == W + "cr" || (rc.Name == W + "br" && !string.Equals((string?)rc.Attribute(W + "type"), "page", StringComparison.OrdinalIgnoreCase)))
                {
                    string? pending = textSb is not null ? (textSb.Length > 0 ? textSb.ToString() : null) : singleText;
                    if (!string.IsNullOrEmpty(pending))
                    {
                        list.Add(new WordRunSpec(pending, bold, italic, underline, strike, fontSizePt, colorHex, fontName, activeLink, false, activeAnchor));
                    }
                    singleText = null;
                    textSb?.Clear();
                    list.Add(new WordRunSpec(string.Empty, false, false, false, false, null, null, null, null, true));
                }
            }

            string? finalRunText = textSb is not null ? (textSb.Length > 0 ? textSb.ToString() : null) : singleText;
            if (!string.IsNullOrEmpty(finalRunText))
            {
                list.Add(new WordRunSpec(finalRunText, bold, italic, underline, strike, fontSizePt, colorHex, fontName, activeLink, false, activeAnchor));
            }
        }
        return list;
    }

    private static XElement? GetActiveNumPr(XElement pEl)
    {
        XElement? numPr = pEl.Element(W + "pPr")?.Element(W + "numPr");
        if (numPr is null) return null;
        string? rawNumId = (string?)numPr.Element(W + "numId")?.Attribute(W + "val");
        return string.Equals(rawNumId, "0", StringComparison.Ordinal) ? null : numPr;
    }

    private static IEnumerable<XElement> EnumerateLiveSectionProperties(XElement body)
    {
        foreach (XElement child in body.Elements())
        {
            if (child.Name == W + "p")
            {
                XElement? sectPr = child.Element(W + "pPr")?.Element(W + "sectPr");
                if (sectPr is not null) yield return sectPr;
            }
            else if (child.Name == W + "sectPr")
            {
                yield return child;
            }
        }
    }

    private static bool IsInsideMcFallback(XElement element, XElement scopeRoot)
    {
        for (XElement? cur = element.Parent; cur is not null && !ReferenceEquals(cur, scopeRoot); cur = cur.Parent)
        {
            if (cur.Name.LocalName == "Fallback")
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<XElement> EnumerateNonFallbackDrawings(XElement pEl)
    {
        foreach (XElement drawing in pEl.Descendants(W + "drawing"))
        {
            if (!IsInsideMcFallback(drawing, pEl))
            {
                yield return drawing;
            }
        }
    }

    private static bool HasExplicitPageBreak(XElement pEl) =>
        pEl.Descendants(W + "br").Any(b =>
            !IsInsideMcFallback(b, pEl) &&
            string.Equals((string?)b.Attribute(W + "type"), "page", StringComparison.OrdinalIgnoreCase));

    [ThreadStatic]
    private static StringBuilder? t_plainTextSb;

    private static string ExtractParagraphPlainText(XElement pEl)
    {
        StringBuilder sb = t_plainTextSb ?? new StringBuilder(128);
        t_plainTextSb = null;
        sb.Clear();
        try
        {
            AppendParagraphPlainText(pEl, sb);
            return sb.Length == 0 ? string.Empty : sb.ToString();
        }
        finally
        {
            if (sb.Capacity <= 32 * 1024)
            {
                sb.Clear();
                t_plainTextSb = sb;
            }
        }
    }

    private static void AppendParagraphPlainText(XElement container, StringBuilder sb)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name.LocalName == "Fallback") continue;
            if (child.Name == W + "t") sb.Append(child.Value);
            else if (child.Name == W + "tab") sb.Append('\t');
            else if (child.Name == W + "br" || child.Name == W + "cr") sb.Append('\n');
            else AppendParagraphPlainText(child, sb);
        }
    }

    private static string ExtractPlainPartText(XElement? root) =>
        root is null ? string.Empty : string.Join('\n', root.Elements(W + "p").Select(ExtractParagraphPlainText).Where(s => !string.IsNullOrEmpty(s)));

    private static string? ResolveHeaderFooterPart(
        XElement body,
        Dictionary<string, HtmlRelEntry> docRels,
        string refElementName,
        string defaultPart,
        TemplatePackage pkg)
    {
        XElement? sectPr = EnumerateLiveSectionProperties(body).LastOrDefault();
        foreach (XElement r in sectPr?.Elements(W + refElementName) ?? Enumerable.Empty<XElement>())
        {
            string? rid = (string?)r.Attribute(R + "id");
            if (!string.IsNullOrEmpty(rid) && docRels.TryGetValue(rid, out HtmlRelEntry entry))
            {
                return entry.Target;
            }
        }
        return pkg.XmlParts.ContainsKey(defaultPart) ? defaultPart : null;
    }

    private static Dictionary<string, int> LoadStyleHeadingLevels(TemplatePackage pkg)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (!pkg.XmlParts.TryGetValue("word/styles.xml", out XDocument? styles) || styles.Root is null) return map;

        foreach (XElement st in styles.Root.Elements(W + "style"))
        {
            string? styleId = (string?)st.Attribute(W + "styleId");
            if (string.IsNullOrWhiteSpace(styleId)) continue;
            string? outline = (string?)st.Element(W + "pPr")?.Element(W + "outlineLvl")?.Attribute(W + "val");
            if (int.TryParse(outline, NumberStyles.Integer, CultureInfo.InvariantCulture, out int lvl) && lvl is >= 0 and <= 8)
            {
                map[styleId] = lvl + 1;
            }
            else if (styleId.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) &&
                     int.TryParse(styleId.AsSpan(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) &&
                     h is >= 1 and <= 9)
            {
                map[styleId] = h;
            }
        }
        return map;
    }

    private static Dictionary<string, bool> LoadOrderedListMap(TemplatePackage pkg)
    {
        var map = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (!pkg.XmlParts.TryGetValue("word/numbering.xml", out XDocument? numDoc) || numDoc.Root is null) return map;

        var absOrdered = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (XElement abs in numDoc.Root.Elements(W + "abstractNum"))
        {
            string? id = (string?)abs.Attribute(W + "abstractNumId");
            if (string.IsNullOrEmpty(id)) continue;
            string? fmt = (string?)abs.Elements(W + "lvl").FirstOrDefault()?.Element(W + "numFmt")?.Attribute(W + "val");
            absOrdered[id] = !string.Equals(fmt, "bullet", StringComparison.OrdinalIgnoreCase);
        }

        foreach (XElement num in numDoc.Root.Elements(W + "num"))
        {
            string? id = (string?)num.Attribute(W + "numId");
            string? absId = (string?)num.Element(W + "abstractNumId")?.Attribute(W + "val");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(absId) && absOrdered.TryGetValue(absId, out bool ord))
            {
                map[id] = ord;
            }
        }
        return map;
    }

    private static bool IsToggleOn(XElement el)
    {
        string? v = (string?)el.Attribute(W + "val");
        return string.IsNullOrEmpty(v) ||
               (!string.Equals(v, "0", StringComparison.Ordinal) &&
                !string.Equals(v, "false", StringComparison.OrdinalIgnoreCase));
    }

    private static TextAlignment? ParseAlignment(string? jc) => jc?.ToLowerInvariant() switch
    {
        "center" => TextAlignment.Center,
        "right" or "end" => TextAlignment.Right,
        "both" or "distribute" => TextAlignment.Justify,
        "left" or "start" => TextAlignment.Left,
        _ => null
    };

    private static string? NormalizeHex(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw, "auto", StringComparison.OrdinalIgnoreCase)) return null;
        return DocumentColor.TryNormalizeHex(raw, out string norm) ? "#" + norm : null;
    }
}
