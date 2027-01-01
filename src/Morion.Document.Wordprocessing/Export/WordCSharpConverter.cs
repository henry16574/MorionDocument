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

        bool isTitle = string.Equals(styleId, "Title", StringComparison.OrdinalIgnoreCase);
        bool isSubtitle = !isTitle && string.Equals(styleId, "Subtitle", StringComparison.OrdinalIgnoreCase);
        if (isTitle || isSubtitle || headingLevel.HasValue)
        {
            string plainText = ExtractParagraphPlainText(pEl);
            if (!string.IsNullOrWhiteSpace(plainText))
            {
                if (isTitle)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"doc.AddTitle({CSharpCodeFormattingHelper.EscapeString(plainText)});");
                }
                else if (isSubtitle)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"doc.AddSubtitle({CSharpCodeFormattingHelper.EscapeString(plainText)});");
                }
                else
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"doc.AddHeading({CSharpCodeFormattingHelper.EscapeString(plainText)}, {CSharpCodeFormattingHelper.FormatInt(Math.Clamp(headingLevel!.Value, 1, 4))});");
                }

                paragraphCount++;
                return;
            }
        }

        List<WordRunSpec> runs = ExtractRuns(pEl, docRels);
        List<string>? bookmarks = null;
        foreach (XElement bmEl in pEl.Elements(W + "bookmarkStart"))
        {
            string? n = (string?)bmEl.Attribute(W + "name");
            if (!string.IsNullOrWhiteSpace(n) && !string.Equals(n, "_GoBack", StringComparison.OrdinalIgnoreCase))
            {
                (bookmarks ??= []).Add(n);
            }
        }

        int bookmarkCount = bookmarks?.Count ?? 0;
        TextAlignment? align = ParseAlignment((string?)pPr?.Element(W + "jc")?.Attribute(W + "val"));
        bool rtl = pPr?.Element(W + "bidi") is { } bidi && IsToggleOn(bidi);
        string? shadingHex = NormalizeHex((string?)pPr?.Element(W + "shd")?.Attribute(W + "fill"));

        if (runs.Count == 1 && runs[0].EquationLatex is not null && runs[0].IsDisplayEquation &&
            bookmarkCount == 0 && !align.HasValue && !rtl && shadingHex is null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"doc.AddEquation({CSharpCodeFormattingHelper.EscapeString(runs[0].EquationLatex)});");
            paragraphCount++;
            return;
        }

        if (runs.Count == 0 && bookmarkCount == 0 && !align.HasValue && !rtl && shadingHex is null)
        {
            if (emittedDrawing)
            {
                return;
            }
            sb.AppendLine("doc.AddParagraph(string.Empty);");
            paragraphCount++;
            return;
        }

        if (runs.Count == 1 && !runs[0].HasAnyFormatting && bookmarkCount == 0 && !align.HasValue && !rtl && shadingHex is null)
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
        if (bookmarks is not null)
        {
            foreach (string bm in bookmarks)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    p.WithBookmark({CSharpCodeFormattingHelper.EscapeString(bm)});");
            }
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

}
