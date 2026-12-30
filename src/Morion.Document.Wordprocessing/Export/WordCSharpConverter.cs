using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Export;

internal static class WordCSharpConverter
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

    public static DocumentCSharpExportResult Convert(TemplatePackage pkg, DocumentCSharpExportOptions options)
    {
        XDocument docXml = pkg.GetRequiredXml("word/document.xml");
        XElement docRoot = docXml.Root ?? throw new InvalidDataException("word/document.xml has no root.");
        XElement body = docRoot.Element(W + "body") ?? throw new InvalidDataException("word/document.xml has no <w:body>.");

        OoxmlCSharpImageFormattingHelper.ExtractFullCoreMetadata(
            pkg, out string? title, out string? author, out string? subject,
            out string? keywords, out string? description, out string? category);

        Dictionary<string, HtmlRelEntry> docRels = HtmlExportShared.GetRelationships(pkg, "word/document.xml");
        Dictionary<string, int> styleHeadingLevels = LoadStyleHeadingLevels(pkg);
        Dictionary<string, bool> orderedListMap = LoadOrderedListMap(pkg);

        var assets = new List<DocumentCSharpAsset>();
        var warnings = new List<string>();
        var extraUsings = new SortedSet<string>(StringComparer.Ordinal);
        bool usesFileIo = false;

        var sb = new StringBuilder(4096);
        sb.AppendLine("var doc = MorionDocument.CreateWord();");
        CSharpCodeFormattingHelper.EmitMetadataChain(sb, "doc", options, title, author, subject, keywords, description, category);

        EmitPageSetup(sb, body, extraUsings);
        (int headerCount, int footerCount) = EmitHeadersAndFooters(sb, pkg, body, docRels);

        string? bgColor = (string?)docRoot.Element(W + "background")?.Attribute(W + "color");
        if (!string.IsNullOrWhiteSpace(bgColor) && DocumentColor.TryNormalizeHex(bgColor, out string normBg))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"doc.WithBackgroundColor({CSharpCodeFormattingHelper.EscapeString("#" + normBg)});");
        }

        int paragraphCount = 0;
        int tableCount = 0;
        int imageCount = 0;
        int listCount = 0;

        EmitContainerBlocks(
            sb, body, pkg, docRels, styleHeadingLevels, orderedListMap,
            options, assets, warnings, extraUsings, ref usesFileIo,
            ref paragraphCount, ref tableCount, ref imageCount, ref listCount);

        string code = CSharpCodeFormattingHelper.WrapDocumentCode(
            options,
            DocumentCSharpSourceKind.Word,
            extraUsings,
            usesFileIo,
            sb.ToString(),
            "doc",
            "generated_document.docx");

        var stats = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["paragraphs"] = CSharpCodeFormattingHelper.FormatInt(paragraphCount),
            ["tables"] = CSharpCodeFormattingHelper.FormatInt(tableCount),
            ["images"] = CSharpCodeFormattingHelper.FormatInt(imageCount),
            ["lists"] = CSharpCodeFormattingHelper.FormatInt(listCount),
            ["headers"] = CSharpCodeFormattingHelper.FormatInt(headerCount),
            ["footers"] = CSharpCodeFormattingHelper.FormatInt(footerCount)
        };

        return new DocumentCSharpExportResult(
            code,
            DocumentCSharpSourceKind.Word,
            options.CodeStyle,
            options.ImageMode,
            assets,
            stats,
            warnings);
    }

    private static void EmitPageSetup(StringBuilder sb, XElement body, SortedSet<string> extraUsings)
    {
        XElement? sectPr = EnumerateLiveSectionProperties(body).LastOrDefault();
        if (sectPr is null) return;

        var calls = new List<string>();
        XElement? pgSz = sectPr.Element(W + "pgSz");
        if (pgSz is not null &&
            double.TryParse((string?)pgSz.Attribute(W + "w"), NumberStyles.Float, CultureInfo.InvariantCulture, out double wTwips) &&
            double.TryParse((string?)pgSz.Attribute(W + "h"), NumberStyles.Float, CultureInfo.InvariantCulture, out double hTwips) &&
            double.IsFinite(wTwips) && double.IsFinite(hTwips) &&
            wTwips > 0 && hTwips > 0)
        {
            double wIn = wTwips / 1440.0;
            double hIn = hTwips / 1440.0;
            bool isLandscape = string.Equals((string?)pgSz.Attribute(W + "orient"), "landscape", StringComparison.OrdinalIgnoreCase) || wIn > hIn;
            double minIn = Math.Min(wIn, hIn);
            double maxIn = Math.Max(wIn, hIn);
            calls.Add($".SizeInches({CSharpCodeFormattingHelper.FormatDouble(minIn)}, {CSharpCodeFormattingHelper.FormatDouble(maxIn)})");
            if (isLandscape) calls.Add(".Landscape()");
        }

        XElement? pgMar = sectPr.Element(W + "pgMar");
        if (pgMar is not null &&
            double.TryParse((string?)pgMar.Attribute(W + "top"), NumberStyles.Float, CultureInfo.InvariantCulture, out double top) &&
            double.TryParse((string?)pgMar.Attribute(W + "right"), NumberStyles.Float, CultureInfo.InvariantCulture, out double right) &&
            double.TryParse((string?)pgMar.Attribute(W + "bottom"), NumberStyles.Float, CultureInfo.InvariantCulture, out double bottom) &&
            double.TryParse((string?)pgMar.Attribute(W + "left"), NumberStyles.Float, CultureInfo.InvariantCulture, out double left) &&
            double.IsFinite(top) && double.IsFinite(right) && double.IsFinite(bottom) && double.IsFinite(left))
        {
            calls.Add(string.Create(CultureInfo.InvariantCulture,
                $".MarginsInches({CSharpCodeFormattingHelper.FormatDouble(Math.Abs(top) / 1440.0)}, {CSharpCodeFormattingHelper.FormatDouble(Math.Abs(right) / 1440.0)}, {CSharpCodeFormattingHelper.FormatDouble(Math.Abs(bottom) / 1440.0)}, {CSharpCodeFormattingHelper.FormatDouble(Math.Abs(left) / 1440.0)})"));
        }

        string? textDirVal = (string?)sectPr.Element(W + "textDirection")?.Attribute(W + "val");
        bool isBidi = sectPr.Element(W + "bidi") is { } bidiEl && IsToggleOn(bidiEl);
        WordWritingDirection dir = WordWritingDirectionHelper.FromOoxml(textDirVal, isBidi);
        if (dir != WordWritingDirection.HorizontalLeftToRight)
        {
            extraUsings.Add("Morion.Document.Word");
            calls.Add($".WithWritingDirection(WordWritingDirection.{dir})");
        }

        if (calls.Count > 0)
        {
            sb.Append("doc.WithPageSetup(ps => ps").Append(string.Concat(calls)).AppendLine(");");
        }
    }

    private static (int Headers, int Footers) EmitHeadersAndFooters(
        StringBuilder sb,
        TemplatePackage pkg,
        XElement body,
        Dictionary<string, HtmlRelEntry> docRels)
    {
        int headerCount = 0;
        int footerCount = 0;

        string? headerPart = ResolveHeaderFooterPart(body, docRels, "headerReference", "word/header1.xml", pkg);
        if (!string.IsNullOrEmpty(headerPart) && pkg.XmlParts.TryGetValue(headerPart, out XDocument? headerDoc))
        {
            string text = ExtractPlainPartText(headerDoc.Root);
            if (!string.IsNullOrWhiteSpace(text))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"doc.WithHeader({CSharpCodeFormattingHelper.EscapeString(text)});");
                headerCount++;
            }
        }

        string? footerPart = ResolveHeaderFooterPart(body, docRels, "footerReference", "word/footer1.xml", pkg);
        if (!string.IsNullOrEmpty(footerPart) && pkg.XmlParts.TryGetValue(footerPart, out XDocument? footerDoc))
        {
            string text = ExtractPlainPartText(footerDoc.Root);
            bool hasPageField = footerDoc.Descendants(W + "instrText")
                .Any(e => e.Value.Contains("PAGE", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(text) || hasPageField)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"doc.WithFooter({CSharpCodeFormattingHelper.EscapeString(text)}, includePageNumbers: {(hasPageField ? "true" : "false")});");
                footerCount++;
            }
        }

        return (headerCount, footerCount);
    }

    private static void EmitContainerBlocks(
        StringBuilder sb,
        XElement container,
        TemplatePackage pkg,
        Dictionary<string, HtmlRelEntry> docRels,
        Dictionary<string, int> styleHeadingLevels,
        Dictionary<string, bool> orderedListMap,
        DocumentCSharpExportOptions options,
        List<DocumentCSharpAsset> assets,
        List<string> warnings,
        SortedSet<string> extraUsings,
        ref bool usesFileIo,
        ref int paragraphCount,
        ref int tableCount,
        ref int imageCount,
        ref int listCount)
    {
        List<XElement> children = container.Elements().ToList();
        int i = 0;
        while (i < children.Count)
        {
            XElement el = children[i];
            if (el.Name == W + "sdt")
            {
                XElement? content = el.Element(W + "sdtContent");
                if (content is not null)
                {
                    EmitContainerBlocks(
                        sb, content, pkg, docRels, styleHeadingLevels, orderedListMap,
                        options, assets, warnings, extraUsings, ref usesFileIo,
                        ref paragraphCount, ref tableCount, ref imageCount, ref listCount);
                }
                i++;
                continue;
            }

            if (el.Name == W + "tbl")
            {
                EmitTable(sb, el, docRels);
                tableCount++;
                i++;
                continue;
            }

            if (el.Name.LocalName is "oMathPara" or "oMath")
            {
                string eqLatex = Equations.MathAstSerializer.ToLatex(Equations.OmmlXmlCodec.FromOmmlElement(el));
                if (!string.IsNullOrWhiteSpace(eqLatex))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"doc.AddEquation({CSharpCodeFormattingHelper.EscapeString(eqLatex)});");
                    paragraphCount++;
                }
                i++;
                continue;
            }

            if (el.Name != W + "p")
            {
                i++;
                continue;
            }

            XElement? numPr = GetActiveNumPr(el);
            if (numPr is not null)
            {
                string numId = (string?)numPr.Element(W + "numId")?.Attribute(W + "val") ?? "1";
                bool isOrdered = orderedListMap.TryGetValue(numId, out bool ord) && ord;
                var items = new List<(string Text, int Level)>();

                while (i < children.Count && children[i].Name == W + "p")
                {
                    XElement? nextNumPr = GetActiveNumPr(children[i]);
                    if (nextNumPr is null) break;
                    string nextNumId = (string?)nextNumPr.Element(W + "numId")?.Attribute(W + "val") ?? "1";
                    bool nextOrd = orderedListMap.TryGetValue(nextNumId, out bool nord) && nord;
                    if (nextOrd != isOrdered) break;

                    int ilvl = int.TryParse((string?)nextNumPr.Element(W + "ilvl")?.Attribute(W + "val"),
                        NumberStyles.Integer, CultureInfo.InvariantCulture, out int lvl) ? lvl : 0;
                    items.Add((ExtractParagraphPlainText(children[i]), Math.Clamp(ilvl, 0, 8)));
                    i++;
                }

                EmitList(sb, items, isOrdered);
                listCount++;
                continue;
            }

            EmitParagraph(
                sb, el, pkg, docRels, styleHeadingLevels,
                options, assets, warnings, ref usesFileIo,
                ref paragraphCount, ref imageCount);
            i++;
        }
    }

    private static void EmitList(StringBuilder sb, List<(string Text, int Level)> items, bool isOrdered)
    {
        if (items.Count == 0) return;
        string method = isOrdered ? "AddNumberedList" : "AddBulletList";
        sb.Append("doc.").Append(method).AppendLine("(list =>");
        sb.AppendLine("{");
        foreach ((string text, int level) in items)
        {
            string lvlArg = level > 0 ? $", {CSharpCodeFormattingHelper.FormatInt(level)}" : string.Empty;
            sb.Append("    list.AddItem(").Append(CSharpCodeFormattingHelper.EscapeString(text)).Append(lvlArg).AppendLine(");");
        }
        sb.AppendLine("});");
    }

    private static void EmitParagraph(
        StringBuilder sb,
        XElement pEl,
        TemplatePackage pkg,
        Dictionary<string, HtmlRelEntry> docRels,
        Dictionary<string, int> styleHeadingLevels,
        DocumentCSharpExportOptions options,
        List<DocumentCSharpAsset> assets,
        List<string> warnings,
        ref bool usesFileIo,
        ref int paragraphCount,
        ref int imageCount)
    {
        if (HasExplicitPageBreak(pEl) && string.IsNullOrWhiteSpace(ExtractParagraphPlainText(pEl)) && !EnumerateNonFallbackDrawings(pEl).Any())
        {
            sb.AppendLine("doc.AddPageBreak();");
            return;
        }

        bool emittedDrawing = false;
        foreach (XElement drawing in EnumerateNonFallbackDrawings(pEl))
        {
            emittedDrawing = true;
            EmitInlineDrawing(sb, drawing, pkg, docRels, options, assets, warnings, ref usesFileIo, ref imageCount);
        }

        XElement? pPr = pEl.Element(W + "pPr");
        string? styleId = (string?)pPr?.Element(W + "pStyle")?.Attribute(W + "val");
        int? headingLevel = null;
        bool suppressHeading = false;
        if (int.TryParse((string?)pPr?.Element(W + "outlineLvl")?.Attribute(W + "val"),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out int ol))
        {
            if (ol is >= 0 and <= 8)
            {
                headingLevel = ol + 1;
            }
            else if (ol == 9)
            {
                suppressHeading = true;
            }
        }

        if (!suppressHeading && !headingLevel.HasValue && !string.IsNullOrEmpty(styleId) && styleHeadingLevels.TryGetValue(styleId, out int mapped))
        {
            headingLevel = mapped;
        }

        string plainText = ExtractParagraphPlainText(pEl);
        if (string.Equals(styleId, "Title", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(plainText))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"doc.AddTitle({CSharpCodeFormattingHelper.EscapeString(plainText)});");
            paragraphCount++;
            return;
        }

        if (string.Equals(styleId, "Subtitle", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(plainText))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"doc.AddSubtitle({CSharpCodeFormattingHelper.EscapeString(plainText)});");
            paragraphCount++;
            return;
        }

        if (headingLevel.HasValue && !string.IsNullOrWhiteSpace(plainText))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"doc.AddHeading({CSharpCodeFormattingHelper.EscapeString(plainText)}, {CSharpCodeFormattingHelper.FormatInt(Math.Clamp(headingLevel.Value, 1, 4))});");
            paragraphCount++;
            return;
        }

        List<WordRunSpec> runs = ExtractRuns(pEl, docRels);
        List<string> bookmarks = pEl.Elements(W + "bookmarkStart")
            .Select(bm => (string?)bm.Attribute(W + "name"))
            .Where(n => !string.IsNullOrWhiteSpace(n) && !string.Equals(n, "_GoBack", StringComparison.OrdinalIgnoreCase))
            .Cast<string>()
            .ToList();
        TextAlignment? align = ParseAlignment((string?)pPr?.Element(W + "jc")?.Attribute(W + "val"));
        bool rtl = pPr?.Element(W + "bidi") is { } bidi && IsToggleOn(bidi);
        string? shadingHex = NormalizeHex((string?)pPr?.Element(W + "shd")?.Attribute(W + "fill"));

        if (runs.Count == 1 && runs[0].EquationLatex is not null && runs[0].IsDisplayEquation &&
            bookmarks.Count == 0 && !align.HasValue && !rtl && shadingHex is null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"doc.AddEquation({CSharpCodeFormattingHelper.EscapeString(runs[0].EquationLatex)});");
            paragraphCount++;
            return;
        }

        if (runs.Count == 0 && bookmarks.Count == 0 && !align.HasValue && !rtl && shadingHex is null)
        {
            if (emittedDrawing)
            {
                return;
            }
            sb.AppendLine("doc.AddParagraph(string.Empty);");
            paragraphCount++;
            return;
        }

        if (runs.Count == 1 && !runs[0].HasAnyFormatting && bookmarks.Count == 0 && !align.HasValue && !rtl && shadingHex is null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"doc.AddParagraph({CSharpCodeFormattingHelper.EscapeString(runs[0].Text)});");
            paragraphCount++;
            return;
        }

        sb.AppendLine("doc.AddParagraph(p =>");
        sb.AppendLine("{");
        if (align.HasValue) sb.AppendLine(CultureInfo.InvariantCulture, $"    p.Align(TextAlignment.{align.Value});");
        if (rtl) sb.AppendLine("    p.RightToLeft();");
        if (shadingHex is not null) sb.AppendLine(CultureInfo.InvariantCulture, $"    p.Shading({CSharpCodeFormattingHelper.EscapeString(shadingHex)});");
        foreach (string bm in bookmarks)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"    p.WithBookmark({CSharpCodeFormattingHelper.EscapeString(bm)});");
        }

        foreach (WordRunSpec run in runs)
        {
            if (run.EquationLatex is not null)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    p.AddEquation({CSharpCodeFormattingHelper.EscapeString(run.EquationLatex)});");
                continue;
            }

            if (!string.IsNullOrWhiteSpace(run.InternalAnchor))
            {
                string styleChain = BuildRunStyleChain("r", run);
                if (string.IsNullOrEmpty(styleChain))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"    p.AddInternalLink({CSharpCodeFormattingHelper.EscapeString(run.Text)}, {CSharpCodeFormattingHelper.EscapeString(run.InternalAnchor)});");
                }
                else
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"    p.AddInternalLink({CSharpCodeFormattingHelper.EscapeString(run.Text)}, {CSharpCodeFormattingHelper.EscapeString(run.InternalAnchor)}, r => {styleChain});");
                }
                continue;
            }

            if (!string.IsNullOrWhiteSpace(run.HyperlinkUri))
            {
                string styleChain = BuildRunStyleChain("r", run);
                if (string.IsNullOrEmpty(styleChain))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"    p.AddHyperlink({CSharpCodeFormattingHelper.EscapeString(run.Text)}, {CSharpCodeFormattingHelper.EscapeString(run.HyperlinkUri)});");
                }
                else
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"    p.AddHyperlink({CSharpCodeFormattingHelper.EscapeString(run.Text)}, {CSharpCodeFormattingHelper.EscapeString(run.HyperlinkUri)}, r => {styleChain});");
                }
                continue;
            }

            if (run.IsLineBreak)
            {
                sb.AppendLine("    p.AddLineBreak();");
                continue;
            }

            string rChain = BuildRunStyleChain("r", run);
            if (string.IsNullOrEmpty(rChain))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    p.AddText({CSharpCodeFormattingHelper.EscapeString(run.Text)});");
            }
            else
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    p.AddRun({CSharpCodeFormattingHelper.EscapeString(run.Text)}, r => {rChain});");
            }
        }

        sb.AppendLine("});");
        paragraphCount++;

        if (HasExplicitPageBreak(pEl))
        {
            sb.AppendLine("doc.AddPageBreak();");
        }
    }

    private static void EmitInlineDrawing(
        StringBuilder sb,
        XElement drawing,
        TemplatePackage pkg,
        Dictionary<string, HtmlRelEntry> docRels,
        DocumentCSharpExportOptions options,
        List<DocumentCSharpAsset> assets,
        List<string> warnings,
        ref bool usesFileIo,
        ref int imageCount)
    {
        XElement? blip = drawing.Descendants(A + "blip").FirstOrDefault();
        string? svgRid = (string?)blip?.Descendants().FirstOrDefault(e => e.Name.LocalName == "svgBlip")?.Attribute(R + "embed");
        string? rid = !string.IsNullOrEmpty(svgRid) && docRels.ContainsKey(svgRid)
            ? svgRid
            : (string?)blip?.Attribute(R + "embed");
        if (string.IsNullOrEmpty(rid) || !docRels.TryGetValue(rid, out HtmlRelEntry rel)) return;

        string partPath = TemplatePackage.NormalizePartPath(rel.Target);
        if (!pkg.BinaryParts.TryGetValue(partPath, out byte[]? imgBytes) || imgBytes.Length == 0) return;

        imageCount++;
        bool registered = CSharpCodeFormattingHelper.RegisterImageAsset(
            assets, imgBytes, options, out string? expr, out string? comment, out bool fileIo, warnings);
        if (fileIo) usesFileIo = true;

        if (!registered)
        {
            sb.AppendLine(comment!);
            return;
        }

        XElement? extent = drawing.Descendants(Wp + "extent").FirstOrDefault();
        double? widthIn = double.TryParse((string?)extent?.Attribute("cx"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cx) && double.IsFinite(cx) && cx > 0
            ? Math.Max(0.05, cx / 914400.0)
            : null;
        double? heightIn = double.TryParse((string?)extent?.Attribute("cy"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cy) && double.IsFinite(cy) && cy > 0
            ? Math.Max(0.05, cy / 914400.0)
            : null;

        if (widthIn.HasValue && heightIn.HasValue)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"doc.AddImage({expr}, img => img.WidthInches({CSharpCodeFormattingHelper.FormatDouble(widthIn.Value)}).HeightInches({CSharpCodeFormattingHelper.FormatDouble(heightIn.Value)}));");
        }
        else if (widthIn.HasValue)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"doc.AddImage({expr}, img => img.MaxWidthInches({CSharpCodeFormattingHelper.FormatDouble(widthIn.Value)}));");
        }
        else
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"doc.AddImage({expr});");
        }
    }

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

                var styleCalls = new List<string>();
                if (cell.ColSpan > 1) styleCalls.Add($".ColSpan({CSharpCodeFormattingHelper.FormatInt(cell.ColSpan)})");
                if (cell.RowSpan > 1) styleCalls.Add($".RowSpan({CSharpCodeFormattingHelper.FormatInt(cell.RowSpan)})");
                if (cell.ShadingHex is not null) styleCalls.Add($".Shading({CSharpCodeFormattingHelper.EscapeString(cell.ShadingHex)})");
                if (cell.Alignment.HasValue) styleCalls.Add($".Align(TextAlignment.{cell.Alignment.Value})");
                if (cell.IsBold) styleCalls.Add(".Bold()");
                if (cell.ColorHex is not null) styleCalls.Add($".Color({CSharpCodeFormattingHelper.EscapeString(cell.ColorHex)})");

                if (styleCalls.Count == 0)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"        r.AddCell({CSharpCodeFormattingHelper.EscapeString(cell.Text)});");
                }
                else
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"        r.AddCell({CSharpCodeFormattingHelper.EscapeString(cell.Text)}, c => c{string.Concat(styleCalls)});");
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
        var paras = tcEl.Elements(W + "p").ToList();
        string text = string.Join('\n', paras.Select(ExtractParagraphPlainText));

        TextAlignment? align = paras.Count > 0 ? ParseAlignment((string?)paras[0].Element(W + "pPr")?.Element(W + "jc")?.Attribute(W + "val")) : null;
        List<WordRunSpec> firstRuns = paras.Count > 0 ? ExtractRuns(paras[0], docRels) : [];
        bool isBold = firstRuns.Count > 0 && firstRuns.All(r => r.IsBold);
        string? colorHex = firstRuns.FirstOrDefault(r => r.ColorHex is not null).ColorHex;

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
        var sb = new StringBuilder();
        bool isLink = run.HyperlinkUri is not null || run.InternalAnchor is not null;
        if (run.IsBold) sb.Append(".Bold()");
        if (run.IsItalic) sb.Append(".Italic()");
        if (run.IsUnderline && !isLink) sb.Append(".Underline()");
        if (run.IsStrike) sb.Append(".Strikethrough()");
        if (run.FontSizePt.HasValue) sb.Append(CultureInfo.InvariantCulture, $".FontSize({CSharpCodeFormattingHelper.FormatDouble(run.FontSizePt.Value, 1)})");
        if (run.ColorHex is not null && !isLink) sb.Append(CultureInfo.InvariantCulture, $".Color({CSharpCodeFormattingHelper.EscapeString(run.ColorHex)})");
        if (run.FontName is not null) sb.Append(CultureInfo.InvariantCulture, $".FontFamily({CSharpCodeFormattingHelper.EscapeString(run.FontName)})");
        return sb.Length == 0 ? string.Empty : varName + sb;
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

            var textSb = new StringBuilder();
            foreach (XElement rc in child.Elements())
            {
                if (rc.Name == W + "t") textSb.Append(rc.Value);
                else if (rc.Name == W + "tab") textSb.Append('\t');
                else if (rc.Name == W + "cr" || (rc.Name == W + "br" && !string.Equals((string?)rc.Attribute(W + "type"), "page", StringComparison.OrdinalIgnoreCase)))
                {
                    if (textSb.Length > 0)
                    {
                        list.Add(new WordRunSpec(textSb.ToString(), bold, italic, underline, strike, fontSizePt, colorHex, fontName, activeLink, false, activeAnchor));
                        textSb.Clear();
                    }
                    list.Add(new WordRunSpec(string.Empty, false, false, false, false, null, null, null, null, true));
                }
            }

            if (textSb.Length > 0)
            {
                list.Add(new WordRunSpec(textSb.ToString(), bold, italic, underline, strike, fontSizePt, colorHex, fontName, activeLink, false, activeAnchor));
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

    private static string ExtractParagraphPlainText(XElement pEl)
    {
        var sb = new StringBuilder();
        AppendParagraphPlainText(pEl, sb);
        return sb.ToString();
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
