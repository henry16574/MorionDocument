using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Equations;
using Morion.Document.Pdf.Layout;
using Morion.Document.Word;

namespace Morion.Document.Pdf;

public static partial class OoxmlPdfExporter
{
    private static void ExportWordParagraph(
        PdfDocumentBuilder pdf, XElement p, Dictionary<string, XDocument> xmlDocs, Dictionary<string, byte[]> binParts,
        Dictionary<string, (string Type, string Target)> docRels, OoxmlPdfExportOptions options, double printableWidthPt)
    {
        if (p.Descendants().Any(e => e.Name.LocalName == "br" && Attr(e, "type") == "page")) pdf.AddPageBreak();

        XElement? pPr = El(p, "pPr");
        bool hasExplicitAlign = El(pPr, "jc") is not null;
        XElement? pBidiEl = El(pPr, "bidi");
        bool paraRtl = pBidiEl is not null && !string.Equals(Attr(pBidiEl, "val"), "0", StringComparison.Ordinal) &&
                       !string.Equals(Attr(pBidiEl, "val"), "false", StringComparison.OrdinalIgnoreCase);
        TextAlignment paraAlign = ParseParagraphAlignment(pPr);

        var activeMathElements = new List<XElement>();
        CollectActiveWordMathElements(p, activeMathElements);
        foreach (XElement mathEl in activeMathElements)
        {
            string mathLatex = MathAstSerializer.ToLatex(OmmlXmlCodec.FromOmmlElement(mathEl));
            if (!string.IsNullOrWhiteSpace(mathLatex))
            {
                pdf.AddEquation(mathLatex, eq => eq.Align(paraAlign));
            }
        }

        var activeDrawings = new List<XElement>();
        CollectActiveWordDrawings(p, activeDrawings);
        foreach (XElement drawing in activeDrawings)
        {
            string? imgRid = Attr(Desc(drawing, "blip"), "embed");
            if (options.IncludeImages && !string.IsNullOrEmpty(imgRid) && docRels.TryGetValue(imgRid, out var imgRel) && binParts.TryGetValue(imgRel.Target, out byte[]? imgBytes))
            {
                double? maxW = null, maxH = null;
                XElement? extent = Desc(drawing, "extent");
                if (TryAttrDouble(extent, "cx", out double cx) && cx > 0) maxW = Math.Min(printableWidthPt, cx / 12700.0);
                if (TryAttrDouble(extent, "cy", out double cy) && cy > 0) maxH = cy / 12700.0;
                pdf.AddImage(imgBytes, maxWidthPt: maxW ?? Math.Min(460.0, printableWidthPt), maxHeightPt: maxH ?? 260.0, alignment: paraAlign);
            }

            string? chartRid = Attr(Desc(drawing, "chart"), "id");
            if (options.IncludeCharts && !string.IsNullOrEmpty(chartRid) && docRels.TryGetValue(chartRid, out var chRel) && xmlDocs.TryGetValue(chRel.Target, out XDocument? chDoc))
                pdf.AddChart(ParseChartSpace(chDoc), Math.Min(460.0, printableWidthPt), 220.0);
        }

        string text = ExtractWordParagraphText(p);
        if (string.IsNullOrWhiteSpace(text)) return;

        string? styleId = Attr(El(pPr, "pStyle"), "val");
        if (string.Equals(styleId, "Title", StringComparison.OrdinalIgnoreCase) || string.Equals(styleId, "Heading1", StringComparison.OrdinalIgnoreCase)) { pdf.AddHeading(text, 1, null, paraRtl); return; }
        if (string.Equals(styleId, "Heading2", StringComparison.OrdinalIgnoreCase)) { pdf.AddHeading(text, 2, null, paraRtl); return; }
        if (string.Equals(styleId, "Subtitle", StringComparison.OrdinalIgnoreCase))
        {
            XElement? subRPr = El(El(p, "r"), "rPr");
            double subSize = TryAttrDouble(El(subRPr, "sz"), "val", out double subHalfPt) && subHalfPt > 4 ? subHalfPt / 2.0 : 12.5;
            string? subClr = Attr(El(subRPr, "color"), "val");
            bool subBold = El(subRPr, "b") is not null && !string.Equals(Attr(El(subRPr, "b"), "val"), "0", StringComparison.Ordinal);
            string resolvedSubClr = !string.IsNullOrWhiteSpace(subClr) && !string.Equals(subClr, "auto", StringComparison.OrdinalIgnoreCase) && DocumentColor.TryNormalizeHex(subClr, out string normSub)
                ? normSub
                : DocumentFluentPalette.TextSecondary;
            pdf.AddParagraph(pb =>
            {
                pb.Text(text).FontSize(subSize).Bold(subBold).Color(resolvedSubClr).RightToLeft(paraRtl).SpaceAfter(10.0);
                if (hasExplicitAlign) pb.Align(paraAlign);
            });
            return;
        }
        if (string.Equals(styleId, "Heading3", StringComparison.OrdinalIgnoreCase)) { pdf.AddHeading(text, 3, null, paraRtl); return; }
        if (string.Equals(styleId, "Heading4", StringComparison.OrdinalIgnoreCase)) { pdf.AddHeading(text, 4, null, paraRtl); return; }
        if (string.Equals(styleId, "Heading5", StringComparison.OrdinalIgnoreCase)) { pdf.AddHeading(text, 5, null, paraRtl); return; }
        if (string.Equals(styleId, "Heading6", StringComparison.OrdinalIgnoreCase)) { pdf.AddHeading(text, 6, null, paraRtl); return; }
        if (TryAttrDouble(El(pPr, "outlineLvl"), "val", out double olVal) && olVal is >= 0 and <= 5) { pdf.AddHeading(text, (int)olVal + 1, null, paraRtl); return; }

        string? fillHex = Attr(El(pPr, "shd"), "fill");
        string? leftHex = Attr(El(El(pPr, "pBdr"), "left"), "color");
        if (!string.IsNullOrWhiteSpace(fillHex) && !string.Equals(fillHex, "auto", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(leftHex))
        {
            (string calloutTitle, string calloutBody) = SplitCalloutTitleAndBody(p, text);
            pdf.AddCallout(calloutTitle, calloutBody, leftHex, fillHex);
            return;
        }

        XElement? rPr = El(El(p, "r"), "rPr");
        bool bold = IsWordToggleEnabled(El(rPr, "b"));
        string? colorHex = Attr(El(rPr, "color"), "val");
        double fontSize = TryAttrDouble(El(rPr, "sz"), "val", out double halfPt) && halfPt > 4 ? halfPt / 2.0 : 10.5;
        string defaultParaColor = !string.IsNullOrWhiteSpace(colorHex) &&
                                  !string.Equals(colorHex, "auto", StringComparison.OrdinalIgnoreCase) &&
                                  DocumentColor.TryNormalizeHex(colorHex, out string normDefault)
            ? normDefault
            : DocumentFluentPalette.TextPrimary;
        TextAlignment align = ParseParagraphAlignment(pPr);

        // Honor w:spacing (before, after, line) and w:ind (left, right, firstLine, hanging) and w:keepNext/w:keepLines
        XElement? spacing = El(pPr, "spacing");
        double spaceBeforePt = TryAttrDouble(spacing, "before", out double sbTwip) && sbTwip > 0 ? sbTwip / 20.0 : 0.0;
        double spaceAfterPt = TryAttrDouble(spacing, "after", out double saTwip) && saTwip >= 0 ? saTwip / 20.0 : 6.0;
        double lineMult = 1.32;
        if (TryAttrDouble(spacing, "line", out double lineVal) && lineVal > 0)
        {
            string? lineRule = Attr(spacing, "lineRule");
            lineMult = string.Equals(lineRule, "exact", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(lineRule, "atLeast", StringComparison.OrdinalIgnoreCase)
                ? Math.Clamp((lineVal / 20.0) / fontSize, 1.0, 2.5)
                : Math.Clamp(lineVal / 240.0, 1.0, 2.5);
        }

        XElement? ind = El(pPr, "ind");
        double indLeft = TryAttrDouble(ind, "left", out double il) && il > 0 ? il / 20.0 : 0.0;
        double indRight = TryAttrDouble(ind, "right", out double ir) && ir > 0 ? ir / 20.0 : 0.0;
        double indFirst = TryAttrDouble(ind, "firstLine", out double ifl) && ifl > 0 ? ifl / 20.0
            : (TryAttrDouble(ind, "hanging", out double ih) && ih > 0 ? -(ih / 20.0) : 0.0);

        bool keepNext = El(pPr, "keepNext") is not null;
        bool keepLines = El(pPr, "keepLines") is not null;

        List<PdfParagraphRun> extractedRuns = ExtractWordParagraphRuns(p, fontSize, DocumentFluentPalette.TextPrimary, out bool hasMixedOrDecoratedRuns);

        pdf.AddParagraph(pb =>
        {
            pb.Text(text).FontSize(fontSize).Bold(bold).RightToLeft(paraRtl)
              .SpaceBefore(spaceBeforePt).SpaceAfter(spaceAfterPt).LineHeight(lineMult)
              .Indent(indLeft, indRight, indFirst).KeepNext(keepNext).KeepLines(keepLines);
            if (hasExplicitAlign) pb.Align(align);
            if (!string.IsNullOrWhiteSpace(colorHex) && !string.Equals(colorHex, "auto", StringComparison.OrdinalIgnoreCase) &&
                DocumentColor.TryNormalizeHex(colorHex, out string norm))
            {
                pb.Color(norm);
            }

            if (hasMixedOrDecoratedRuns && extractedRuns.Count > 0)
            {
                foreach (PdfParagraphRun run in extractedRuns)
                {
                    pb.AddRichRun(
                        run.Text,
                        run.FontSizePt,
                        run.IsBold,
                        run.IsItalic,
                        run.IsMonospace,
                        run.ColorHex,
                        run.IsUnderline,
                        run.IsStrikethrough);
                }
            }
        });
    }

    private static bool IsWordToggleEnabled(XElement? el)
    {
        if (el is null) return false;
        string? val = Attr(el, "val");
        return !string.Equals(val, "0", StringComparison.Ordinal) &&
               !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(val, "none", StringComparison.OrdinalIgnoreCase);
    }

    private static List<PdfParagraphRun> ExtractWordParagraphRuns(
        XElement p,
        double fallbackFontPt,
        string fallbackColorHex,
        out bool hasMixedOrDecorated)
    {
        var runs = new List<PdfParagraphRun>();
        hasMixedOrDecorated = false;

        void CollectFrom(XElement container, bool inHyperlink)
        {
            foreach (XElement child in container.Elements())
            {
                string local = child.Name.LocalName;
                if (local is "pPr" or "del" or "moveFrom" or "oMath" or "oMathPara")
                    continue;

                if (local == "hyperlink")
                {
                    CollectFrom(child, inHyperlink: true);
                    continue;
                }

                if (local is "ins" or "smartTag" or "sdt" or "sdtContent" or "fldSimple" or "moveTo")
                {
                    CollectFrom(child, inHyperlink);
                    continue;
                }

                if (local != "r")
                    continue;

                var sb = new StringBuilder();
                foreach (XElement part in child.Elements())
                {
                    if (part.Name.LocalName == "t") sb.Append(part.Value);
                    else if (part.Name.LocalName == "tab") sb.Append("    ");
                    else if (part.Name.LocalName == "br" && Attr(part, "type") != "page") sb.Append('\n');
                }

                if (sb.Length == 0) continue;

                XElement? runPr = El(child, "rPr");
                bool runBold = IsWordToggleEnabled(El(runPr, "b"));
                bool runItalic = IsWordToggleEnabled(El(runPr, "i"));
                bool runUnderline = IsWordToggleEnabled(El(runPr, "u")) || inHyperlink;
                bool runStrike = IsWordToggleEnabled(El(runPr, "strike")) || IsWordToggleEnabled(El(runPr, "dstrike"));
                double runFs = TryAttrDouble(El(runPr, "sz"), "val", out double hp) && hp > 4 ? hp / 2.0 : fallbackFontPt;

                string? rawClr = Attr(El(runPr, "color"), "val");
                string runClr = !string.IsNullOrWhiteSpace(rawClr) &&
                                !string.Equals(rawClr, "auto", StringComparison.OrdinalIgnoreCase) &&
                                DocumentColor.TryNormalizeHex(rawClr, out string normClr)
                    ? normClr
                    : (inHyperlink ? "0F6CBD" : fallbackColorHex);

                XElement? rFonts = El(runPr, "rFonts");
                string? fontName = Attr(rFonts, "ascii") ?? Attr(rFonts, "hAnsi") ?? Attr(rFonts, "cs");
                bool runMono = !string.IsNullOrEmpty(fontName) &&
                               (fontName.Contains("Courier", StringComparison.OrdinalIgnoreCase) ||
                                fontName.Contains("Consolas", StringComparison.OrdinalIgnoreCase) ||
                                fontName.Contains("Mono", StringComparison.OrdinalIgnoreCase));

                runs.Add(new PdfParagraphRun(sb.ToString(), runFs, runBold, runItalic, runMono, runClr, runUnderline, runStrike));
            }
        }

        CollectFrom(p, inHyperlink: false);
        if (runs.Count == 0) return runs;

        PdfParagraphRun first = runs[0];
        for (int i = 0; i < runs.Count; i++)
        {
            PdfParagraphRun r = runs[i];
            if (r.IsItalic || r.IsUnderline || r.IsStrikethrough || r.IsMonospace)
            {
                hasMixedOrDecorated = true;
                break;
            }
            if (i > 0 && (r.IsBold != first.IsBold ||
                          Math.Abs(r.FontSizePt - first.FontSizePt) > 0.1 ||
                          !string.Equals(r.ColorHex, first.ColorHex, StringComparison.OrdinalIgnoreCase)))
            {
                hasMixedOrDecorated = true;
                break;
            }
        }

        return runs;
    }

    private static readonly string[] WordCellBorderEdgeNames = ["top", "left", "bottom", "right"];

    private sealed class ParsedWordCell
    {
        public int LogicalCol { get; init; }
        public int GridSpan { get; init; } = 1;
        public int RowSpan { get; set; } = 1;
        public bool IsVMergeRestart { get; init; }
        public bool IsVMergeContinue { get; init; }
        public bool IsActiveVMergeContinuation { get; set; }
        public string Text { get; init; } = string.Empty;
        public string? ShadingHex { get; init; }
        public string? ColorHex { get; init; }
        public bool? Bold { get; init; }
        public double? FontSizePt { get; init; }
        public (double Top, double Right, double Bottom, double Left)? PaddingPt { get; init; }
        public string? BorderColorHex { get; init; }
        public double BorderWidthPt { get; init; } = 0.5;
        public TextAlignment? Alignment { get; init; }
        public VerticalAlignment? VAlignment { get; init; }
    }

    private static WordTableBuilder ParseWordTable(XElement tblEl, double printableWidthPt)
    {
        var tbl = new WordTableBuilder();

        // Respect w:tblW width hint when specified
        XElement? tblW = El(El(tblEl, "tblPr"), "tblW");
        if (TryAttrDouble(tblW, "w", out double rawW) && rawW > 0)
        {
            string? wType = Attr(tblW, "type");
            if (string.Equals(wType, "pct", StringComparison.OrdinalIgnoreCase))
                tbl.WidthPercent(Math.Clamp(rawW / 50.0, 15.0, 100.0));
            else if (string.Equals(wType, "dxa", StringComparison.OrdinalIgnoreCase) && printableWidthPt > 0)
                tbl.WidthPercent(Math.Clamp(((rawW / 20.0) / printableWidthPt) * 100.0, 15.0, 100.0));
        }

        // Respect exact proportional column widths from w:tblGrid/w:gridCol
        List<double> gridCols = Els(El(tblEl, "tblGrid"), "gridCol")
            .Select(gc => TryAttrDouble(gc, "w", out double w) && w > 0 ? w : 0.0)
            .Where(w => w > 0.0)
            .ToList();
        if (gridCols.Count > 0)
        {
            double sum = gridCols.Sum();
            if (sum > 0.0)
                tbl.ColumnWidthsPercent(gridCols.Select(w => (w / sum) * 100.0).ToArray());
        }

        // Pass 1: parse all rows & cells tracking logical column index, w:gridSpan, and w:vMerge (restart vs continue/absent-val)
        var rawRows = new List<(bool IsHeader, List<ParsedWordCell> Cells)>();
        foreach (XElement tr in Els(tblEl, "tr"))
        {
            bool isHeader = El(El(tr, "trPr"), "tblHeader") is not null;
            var cells = new List<ParsedWordCell>();
            int colCursor = 0;

            foreach (XElement tc in Els(tr, "tc"))
            {
                XElement? tcPr = El(tc, "tcPr");
                int maxGridSpan = gridCols.Count > 0 ? Math.Max(1, gridCols.Count - colCursor) : 1024;
                int span = TryAttrDouble(El(tcPr, "gridSpan"), "val", out double sp) && sp > 1.0
                    ? (int)Math.Min(Math.Truncate(sp), Math.Min(1024.0, (double)maxGridSpan))
                    : 1;
                XElement? vMergeEl = El(tcPr, "vMerge");
                bool isRestart = vMergeEl is not null && string.Equals(Attr(vMergeEl, "val"), "restart", StringComparison.OrdinalIgnoreCase);
                // Per ECMA-376 §17.4.84, <w:vMerge/> with omitted val OR val="continue" continues a vertical merge.
                bool isContinue = vMergeEl is not null && !isRestart;

                string text = string.Join("\n", Els(tc, "p").Select(ExtractWordParagraphText));
                string? shd = Attr(El(tcPr, "shd"), "fill");
                string? clr = Attr(Desc(tc, "color"), "val");
                XElement? firstP = El(tc, "p");
                XElement? firstRPr = El(El(firstP, "r"), "rPr");
                bool? bold = El(firstRPr, "b") is not null && !string.Equals(Attr(El(firstRPr, "b"), "val"), "0", StringComparison.Ordinal) ? true : null;
                double? fontSizePt = TryAttrDouble(El(firstRPr, "sz"), "val", out double szHalf) && szHalf > 0 ? Math.Round(szHalf / 2.0, 2) : null;

                XElement? tcMar = El(tcPr, "tcMar");
                (double Top, double Right, double Bottom, double Left)? cellPad = tcMar is not null
                    ? (
                        TryAttrDouble(El(tcMar, "top"), "w", out double mt) ? Math.Clamp(mt / 20.0, 0.0, 72.0) : 4.0,
                        TryAttrDouble(El(tcMar, "right"), "w", out double mr) ? Math.Clamp(mr / 20.0, 0.0, 72.0) : 5.0,
                        TryAttrDouble(El(tcMar, "bottom"), "w", out double mb) ? Math.Clamp(mb / 20.0, 0.0, 72.0) : 4.0,
                        TryAttrDouble(El(tcMar, "left"), "w", out double ml) ? Math.Clamp(ml / 20.0, 0.0, 72.0) : 5.0
                    )
                    : null;

                XElement? tcBorders = El(tcPr, "tcBorders");
                string? tcBorderColor = null;
                double tcBorderWidthPt = 0.5;
                if (tcBorders is not null)
                {
                    foreach (string side in WordCellBorderEdgeNames)
                    {
                        XElement? bEl = El(tcBorders, side);
                        string? bVal = Attr(bEl, "val");
                        if (bEl is null || string.IsNullOrEmpty(bVal) || string.Equals(bVal, "none", StringComparison.OrdinalIgnoreCase) || string.Equals(bVal, "nil", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string? bCol = Attr(bEl, "color");
                        if (!string.IsNullOrWhiteSpace(bCol) && DocumentColor.TryNormalizeHex(bCol, out string nb))
                        {
                            tcBorderColor = nb;
                        }

                        if (TryAttrDouble(bEl, "sz", out double bSz) && bSz > 0)
                        {
                            tcBorderWidthPt = Math.Clamp(bSz / 8.0, 0.25, 6.0);
                        }

                        break;
                    }
                }

                TextAlignment? align = Attr(El(El(firstP, "pPr"), "jc"), "val") switch
                {
                    "center" => TextAlignment.Center,
                    "right" => TextAlignment.Right,
                    "both" => TextAlignment.Justify,
                    "left" => TextAlignment.Left,
                    _ => null
                };
                VerticalAlignment? vAlign = Attr(El(tcPr, "vAlign"), "val") switch
                {
                    "top" => VerticalAlignment.Top,
                    "center" => VerticalAlignment.Middle,
                    "bottom" => VerticalAlignment.Bottom,
                    _ => null
                };

                cells.Add(new ParsedWordCell
                {
                    LogicalCol = colCursor,
                    GridSpan = span,
                    IsVMergeRestart = isRestart,
                    IsVMergeContinue = isContinue,
                    Text = text,
                    ShadingHex = !string.IsNullOrWhiteSpace(shd) && !string.Equals(shd, "auto", StringComparison.OrdinalIgnoreCase) && DocumentColor.TryNormalizeHex(shd, out string ns) ? ns : null,
                    ColorHex = !string.IsNullOrWhiteSpace(clr) && !string.Equals(clr, "auto", StringComparison.OrdinalIgnoreCase) && DocumentColor.TryNormalizeHex(clr, out string nc) ? nc : null,
                    Bold = bold,
                    FontSizePt = fontSizePt,
                    PaddingPt = cellPad,
                    BorderColorHex = tcBorderColor,
                    BorderWidthPt = tcBorderWidthPt,
                    Alignment = align,
                    VAlignment = vAlign
                });

                colCursor += span;
            }

            rawRows.Add((isHeader, cells));
        }

        // Pass 2: compute exact vertical RowSpan for every vMerge origin cell across all spanned gridSpan columns
        var activeMergeByCol = new Dictionary<int, ParsedWordCell>();
        for (int r = 0; r < rawRows.Count; r++)
        {
            var incrementedOriginsThisRow = new HashSet<ParsedWordCell>();
            foreach (ParsedWordCell cell in rawRows[r].Cells)
            {
                int colStart = cell.LogicalCol;
                int colEnd = cell.LogicalCol + Math.Max(1, cell.GridSpan);
                if (cell.IsVMergeContinue && activeMergeByCol.TryGetValue(colStart, out ParsedWordCell? origin))
                {
                    cell.IsActiveVMergeContinuation = true;
                    if (incrementedOriginsThisRow.Add(origin))
                    {
                        origin.RowSpan++;
                    }
                }
                else
                {
                    for (int col = colStart; col < colEnd; col++)
                    {
                        if (cell.IsVMergeRestart)
                            activeMergeByCol[col] = cell;
                        else
                            activeMergeByCol.Remove(col);
                    }
                }
            }
        }

        // Pass 3: emit rows into WordTableBuilder (omitting tracked vMerge continuation cells; orphan vMerge continuations render normally)
        foreach ((bool isHeader, List<ParsedWordCell> cells) in rawRows)
        {
            Action<WordTableRowBuilder> buildRow = row =>
            {
                if (isHeader) row.Header(true);
                foreach (ParsedWordCell pc in cells)
                {
                    if (pc.IsActiveVMergeContinuation) continue;
                    row.AddCell(pc.Text, c =>
                    {
                        if (pc.GridSpan > 1) c.ColSpan(pc.GridSpan);
                        if (pc.RowSpan > 1) c.RowSpan(pc.RowSpan);
                        if (pc.ShadingHex is not null) c.Shading(pc.ShadingHex);
                        if (pc.ColorHex is not null) c.Color(pc.ColorHex);
                        if (pc.Bold == true) c.Bold();
                        if (pc.FontSizePt.HasValue) c.FontSize(pc.FontSizePt.Value);
                        if (pc.PaddingPt is { } pad) c.PaddingPt(pad.Top, pad.Right, pad.Bottom, pad.Left);
                        if (pc.BorderColorHex is not null) c.Borders(pc.BorderColorHex, pc.BorderWidthPt);
                        if (pc.Alignment.HasValue) c.Align(pc.Alignment.Value);
                        if (pc.VAlignment.HasValue) c.VerticalAlign(pc.VAlignment.Value);
                    });
                }
            };

            if (isHeader) tbl.AddHeaderRow(buildRow);
            else tbl.AddRow(buildRow);
        }

        return tbl;
    }

    private static void AppendWordAnnotations(PdfDocumentBuilder pdf, Dictionary<string, XDocument> xmlDocs)
    {
        var notes = new List<string>();
        if (xmlDocs.TryGetValue("word/footnotes.xml", out XDocument? fnDoc) && fnDoc.Root is not null)
        {
            foreach (XElement fn in Els(fnDoc.Root, "footnote"))
            {
                if (Attr(fn, "type") is "separator" or "continuationSeparator" or "continuationNotice") continue;
                string txt = ExtractWordAnnotationText(fn);
                if (!string.IsNullOrEmpty(txt)) notes.Add($"[{Attr(fn, "id") ?? "*"}] {txt}");
            }
        }
        if (xmlDocs.TryGetValue("word/comments.xml", out XDocument? cmDoc) && cmDoc.Root is not null)
        {
            foreach (XElement cm in Els(cmDoc.Root, "comment"))
            {
                string txt = ExtractWordAnnotationText(cm);
                if (!string.IsNullOrEmpty(txt)) notes.Add($"{Attr(cm, "author") ?? "Reviewer"}: {txt}");
            }
        }
        if (notes.Count > 0) pdf.AddHorizontalRule().AddHeading("Notes & Comments", 3).AddBulletList(notes, 9.0);
    }

    private static string ExtractWordAnnotationText(XElement container)
    {
        var sb = new StringBuilder();
        bool anyPara = false;
        foreach (XElement p in Els(container, "p"))
        {
            anyPara = true;
            string paraText = ExtractWordParagraphText(p).Trim();
            if (paraText.Length == 0) continue;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(paraText);
        }

        if (!anyPara)
        {
            AppendWordParagraphText(container, sb);
        }

        return sb.ToString().Trim();
    }

    internal static ChartBuilder ParseChartSpace(XDocument chartSpaceDoc)
    {
        var builder = new ChartBuilder();
        XElement? chartEl = El(chartSpaceDoc.Root, "chart");
        if (chartEl is null) return builder;
        XElement? titleEl = El(chartEl, "title");
        if (titleEl is not null) { string t = ConcatLocalText(titleEl).Trim(); if (!string.IsNullOrEmpty(t)) builder.Title(t); }
        string? legendPos = (string?)El(El(chartEl, "legend"), "legendPos")?.Attribute("val");
        builder.Legend(legendPos switch { "t" => ChartLegendPosition.Top, "l" => ChartLegendPosition.Left, "r" => ChartLegendPosition.Right, "b" => ChartLegendPosition.Bottom, _ => El(chartEl, "legend") is not null ? ChartLegendPosition.Bottom : ChartLegendPosition.None });
        XElement? plotEl = El(chartEl, "plotArea")?.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith("Chart", StringComparison.Ordinal));
        if (plotEl is null) return builder;
        builder.Type(plotEl.Name.LocalName switch
        {
            "lineChart" => ChartType.Line, "areaChart" => ChartType.Area, "pieChart" => ChartType.Pie, "doughnutChart" => ChartType.Doughnut,
            "barChart" when (string?)El(plotEl, "barDir")?.Attribute("val") == "bar" => ChartType.Bar,
            "barChart" when (string?)El(plotEl, "grouping")?.Attribute("val") is "stacked" or "percentStacked" => ChartType.StackedColumn,
            _ => ChartType.Column
        });
        XElement? dLbls = El(plotEl, "dLbls") ?? Desc(plotEl, "dLbls");
        if (dLbls is not null)
        {
            bool showVal = string.Equals((string?)El(dLbls, "showVal")?.Attribute("val"), "1", StringComparison.Ordinal);
            bool showPct = string.Equals((string?)El(dLbls, "showPercent")?.Attribute("val"), "1", StringComparison.Ordinal);
            if (showVal || showPct) builder.ShowDataLabels(true, showPct);
        }
        bool catsLoaded = false;
        foreach (XElement ser in Els(plotEl, "ser"))
        {
            if (!catsLoaded)
            {
                List<string> cats = El(ser, "cat")?.Descendants().Where(e => e.Name.LocalName == "pt").Select(pt => El(pt, "v")?.Value ?? string.Empty).ToList() ?? [];
                if (cats.Count > 0) { builder.Categories(cats); catsLoaded = true; }
            }
            string serName = Desc(El(ser, "tx"), "v")?.Value ?? "Series";
            string? serColor = (string?)Desc(El(ser, "spPr"), "srgbClr")?.Attribute("val");
            List<double> vals = El(ser, "val")?.Descendants().Where(e => e.Name.LocalName == "pt")
                .Select(pt => double.TryParse(El(pt, "v")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d) ? d : 0.0).ToList() ?? [];
            builder.AddSeries(serName, vals, serColor);
        }
        return builder;
    }

    internal static Dictionary<string, (string Type, string Target)> LoadPartRels(Dictionary<string, XDocument> xmlDocs, string partPath)
    {
        var map = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        int slash = partPath.LastIndexOf('/');
        string relsPath = slash < 0 ? $"_rels/{partPath}.rels" : $"{partPath[..slash]}/_rels/{partPath[(slash + 1)..]}.rels";
        if (!xmlDocs.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null) return map;
        string dir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        foreach (XElement rel in Els(relsDoc.Root, "Relationship"))
        {
            string? id = (string?)rel.Attribute("Id"), type = (string?)rel.Attribute("Type"), target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(type) && !string.IsNullOrEmpty(target) &&
                !string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            {
                map[id] = (type, OoxmlPackageValidator.ResolveTargetPath(dir, target));
            }
        }
        return map;
    }

    private static string ExtractWordParagraphText(XElement p)
    {
        var sb = new StringBuilder();
        AppendWordParagraphText(p, sb);
        return sb.ToString();
    }

    private static void AppendWordParagraphText(XElement container, StringBuilder sb)
    {
        foreach (XElement el in container.Elements())
        {
            string local = el.Name.LocalName;
            if (local is "pPr" or "rPr" or "del" or "moveFrom" or "oMath" or "oMathPara" or "Fallback" or "instrText" or "fldChar")
            {
                continue;
            }

            if (local == "t")
            {
                sb.Append(el.Value);
            }
            else if (local == "tab" || local == "ptab")
            {
                sb.Append("    ");
            }
            else if (local == "br" && Attr(el, "type") != "page")
            {
                sb.Append('\n');
            }
            else if (local == "cr")
            {
                sb.Append('\n');
            }
            else if (el.HasElements)
            {
                AppendWordParagraphText(el, sb);
            }
        }
    }

    private static (string Title, string Body) SplitCalloutTitleAndBody(XElement p, string fullText)
    {
        int nl = fullText.IndexOf('\n');
        if (nl <= 0 || nl >= fullText.Length - 1)
            return (string.Empty, fullText);

        XElement? firstRun = Els(p, "r").FirstOrDefault(r => !string.IsNullOrWhiteSpace(ConcatLocalText(r)));
        XElement? firstRPr = El(firstRun, "rPr");
        bool firstRunIsBold = El(firstRPr, "b") is not null && !string.Equals(Attr(El(firstRPr, "b"), "val"), "0", StringComparison.Ordinal);
        if (!firstRunIsBold)
            return (string.Empty, fullText);

        return (fullText[..nl].Trim(), fullText[(nl + 1)..].Trim());
    }

    private static string ExtractWordParagraphTextWithFields(XElement p, bool preserveTabs = false)
    {
        var sb = new StringBuilder();
        var fieldStack = new Stack<bool>(); // true = field replaced by {PageNumber}/{TotalPages}, skip cached result text
        WalkParagraphWithFields(p, sb, fieldStack, preserveTabs);
        return sb.ToString();
    }

    private static void WalkParagraphWithFields(XElement container, StringBuilder sb, Stack<bool> fieldStack, bool preserveTabs)
    {
        foreach (XElement el in container.Elements())
        {
            string local = el.Name.LocalName;
            if (local is "pPr" or "rPr" or "del" or "moveFrom" or "Fallback")
            {
                continue;
            }

            if (local == "fldSimple")
            {
                string? instr = Attr(el, "instr")?.Trim();
                if (instr is not null && IsFieldKeyword(instr, "PAGE"))
                {
                    sb.Append("{PageNumber}");
                    continue; // skip cached display <w:r><w:t> inside w:fldSimple
                }
                if (instr is not null && IsFieldKeyword(instr, "NUMPAGES"))
                {
                    sb.Append("{TotalPages}");
                    continue; // skip cached display <w:r><w:t> inside w:fldSimple
                }
                WalkParagraphWithFields(el, sb, fieldStack, preserveTabs);
                continue;
            }

            if (local == "fldChar")
            {
                string? fldType = Attr(el, "fldCharType");
                if (string.Equals(fldType, "begin", StringComparison.OrdinalIgnoreCase))
                    fieldStack.Push(false);
                else if (string.Equals(fldType, "end", StringComparison.OrdinalIgnoreCase) && fieldStack.Count > 0)
                    fieldStack.Pop();
                continue;
            }

            if (local == "instrText")
            {
                string instr = el.Value.Trim();
                if (IsFieldKeyword(instr, "PAGE"))
                {
                    sb.Append("{PageNumber}");
                    if (fieldStack.Count > 0) { fieldStack.Pop(); fieldStack.Push(true); }
                }
                else if (IsFieldKeyword(instr, "NUMPAGES"))
                {
                    sb.Append("{TotalPages}");
                    if (fieldStack.Count > 0) { fieldStack.Pop(); fieldStack.Push(true); }
                }
                continue;
            }

            if (local == "t")
            {
                bool skipCachedResult = fieldStack.Count > 0 && fieldStack.Peek();
                if (!skipCachedResult) sb.Append(el.Value);
                continue;
            }

            if (local == "tab")
            {
                sb.Append(preserveTabs ? "\t" : "  ");
                continue;
            }

            if (el.HasElements)
                WalkParagraphWithFields(el, sb, fieldStack, preserveTabs);
        }
    }

    private static bool IsFieldKeyword(string instr, string keyword)
    {
        if (!instr.StartsWith(keyword, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (instr.Length == keyword.Length)
        {
            return true;
        }

        char next = instr[keyword.Length];
        return char.IsWhiteSpace(next) || next == '\\';
    }

    private static bool HasActiveWordListNumbering(XElement p)
    {
        XElement? numPr = El(El(p, "pPr"), "numPr");
        if (numPr is null)
        {
            return false;
        }

        string? numId = Attr(El(numPr, "numId"), "val");
        return !string.Equals(numId, "0", StringComparison.Ordinal);
    }

    private static void CollectActiveWordMathElements(XElement container, List<XElement> results)
    {
        foreach (XElement child in container.Elements())
        {
            string local = child.Name.LocalName;
            if (local is "pPr" or "rPr" or "del" or "moveFrom" or "Fallback")
            {
                continue;
            }

            if (local == "oMathPara")
            {
                List<XElement> directMaths = Els(child, "oMath").ToList();
                if (directMaths.Count > 1)
                {
                    results.AddRange(directMaths);
                }
                else
                {
                    results.Add(child);
                }
                continue;
            }

            if (local == "oMath")
            {
                results.Add(child);
                continue;
            }

            if (child.HasElements)
            {
                CollectActiveWordMathElements(child, results);
            }
        }
    }

    private static void CollectActiveWordDrawings(XElement container, List<XElement> results)
    {
        foreach (XElement child in container.Elements())
        {
            string local = child.Name.LocalName;
            if (local is "pPr" or "rPr" or "del" or "moveFrom" or "Fallback")
            {
                continue;
            }

            if (local == "drawing")
            {
                results.Add(child);
                continue;
            }

            if (child.HasElements)
            {
                CollectActiveWordDrawings(child, results);
            }
        }
    }

    private static TextAlignment ParseParagraphAlignment(XElement? pPr) => Attr(El(pPr, "jc"), "val") switch
    {
        "center" => TextAlignment.Center,
        "right" => TextAlignment.Right,
        "both" => TextAlignment.Justify,
        _ => TextAlignment.Left
    };

    private static void FlushBullets(PdfDocumentBuilder pdf, List<string> bullets) { if (bullets.Count > 0) { pdf.AddBulletList(bullets); bullets.Clear(); } }
    private static string ConcatLocalText(XElement root) => string.Concat(root.Descendants().Where(e => e.Name.LocalName == "t").Select(t => t.Value));
    private static XElement? El(XElement? parent, string localName) => parent?.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
    private static IEnumerable<XElement> Els(XElement? parent, string localName) => parent?.Elements().Where(e => e.Name.LocalName == localName) ?? [];
    private static XElement? Desc(XElement? parent, string localName) => parent?.Descendants().FirstOrDefault(e => e.Name.LocalName == localName);
    private static string? Attr(XElement? el, string localName) => (string?)el?.Attributes().FirstOrDefault(a => a.Name.LocalName == localName);
    private static bool TryAttrDouble(XElement? el, string localAttr, out double val)
    {
        val = 0;
        string? raw = Attr(el, localAttr);
        return !string.IsNullOrEmpty(raw) &&
               double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out val) &&
               double.IsFinite(val);
    }
}
