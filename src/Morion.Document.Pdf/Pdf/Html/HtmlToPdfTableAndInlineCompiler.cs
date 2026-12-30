using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Pdf.Html;

internal sealed class HtmlCompileContext
{
    public required HtmlCssStyleEngine StyleEngine { get; init; }
    public required HtmlToPdfOptions Options { get; init; }
    public required PdfDocumentBuilder DocumentBuilder { get; init; }
    public required double RootFontSizePt { get; init; }
    public required double PageContentWidthPt { get; init; }
    public int SectionCounter { get; set; }
}

internal static class HtmlToPdfTableAndInlineCompiler
{
    private readonly record struct InlineSpanItem(
        string Text,
        HtmlCssComputedStyle Style,
        string? Href,
        HtmlElementNode? MediaElement = null);

    public static bool HasRenderableInlineContent(HtmlElementNode el)
    {
        if (el.TagName is "br" or "img" or "svg")
            return true;
        if (!string.IsNullOrWhiteSpace(el.CollectPlainText()))
            return true;
        foreach (HtmlNode child in el.Children)
        {
            if (child is HtmlElementNode ce && HasRenderableInlineContent(ce))
                return true;
        }
        return false;
    }

    public static bool HasOnlyInlineContent(HtmlElementNode el)
    {
        bool isInlineOrParagraphHost = IsInlineTag(el.TagName) ||
                                       el.TagName is "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "caption";
        foreach (HtmlNode child in el.Children)
        {
            if (child is HtmlElementNode ce)
            {
                if (ce.TagName is "img" or "svg")
                {
                    if (!isInlineOrParagraphHost)
                        return false;
                    continue;
                }
                if (!IsInlineTag(ce.TagName))
                    return false;
                if (!HasOnlyInlineContent(ce))
                    return false;
            }
        }
        return true;
    }

    public static bool IsInlineTag(string tagName) => tagName is
        "span" or "b" or "strong" or "i" or "em" or "u" or "s" or "del" or "strike" or
        "code" or "kbd" or "samp" or "sup" or "sub" or "mark" or "a" or "br" or "small" or "label";

    public static bool CompileInlineNodes(
        PdfLayoutContainer container,
        IReadOnlyList<HtmlNode> nodes,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle containerStyle,
        HtmlCompileContext ctx)
    {
        var spans = new List<InlineSpanItem>();
        CollectInlineSpans(nodes, ancestors, containerStyle, ctx, activeHref: null, spans);

        bool preserveWs = containerStyle.PreserveWhitespace;
        if (!preserveWs)
        {
            // Trim leading and trailing whitespace across the paragraph
            while (spans.Count > 0 && spans[0].MediaElement is null && string.IsNullOrWhiteSpace(spans[0].Text) && spans[0].Text != "\n")
                spans.RemoveAt(0);
            while (spans.Count > 0 && spans[^1].MediaElement is null && string.IsNullOrWhiteSpace(spans[^1].Text) && spans[^1].Text != "\n")
                spans.RemoveAt(spans.Count - 1);
        }

        if (spans.Count == 0)
            return false;

        container.Text(rich =>
        {
            rich.FontSize(containerStyle.FontSizePt)
                .Color(containerStyle.ColorHex)
                .LineHeight(containerStyle.LineHeightMultiplier)
                .Align(containerStyle.TextAlign)
                .Direction(containerStyle.Direction);

            if (!string.IsNullOrWhiteSpace(containerStyle.FontFamily))
                rich.FontFamily(containerStyle.FontFamily);

            for (int i = 0; i < spans.Count; i++)
            {
                InlineSpanItem item = spans[i];
                HtmlCssComputedStyle st = item.Style;
                string? href = item.Href;

                if (item.MediaElement is { } mediaEl)
                {
                    EmitInlineMediaSpan(rich, mediaEl, st, href, ctx);
                    continue;
                }

                string text = item.Text;
                if (!st.PreserveWhitespace)
                {
                    if (i == 0) text = text.TrimStart(' ');
                    if (i == spans.Count - 1) text = text.TrimEnd(' ');
                }
                if (text.Length == 0) continue;

                PdfTextSpanBuilder sb = rich.Span(text)
                    .FontSize(st.FontSizePt)
                    .Color(st.ColorHex)
                    .Bold(st.Bold)
                    .Italic(st.Italic)
                    .Monospace(st.Monospace)
                    .Strikethrough(st.Strikethrough)
                    .Overline(st.Overline)
                    .Superscript(st.Superscript)
                    .Subscript(st.Subscript)
                    .Direction(st.Direction);

                if (!string.IsNullOrWhiteSpace(st.FontFamily))
                    sb.FontFamily(st.FontFamily);
                if (!string.IsNullOrWhiteSpace(st.InlineBackgroundHex))
                    sb.BackgroundColor(st.InlineBackgroundHex);
                if (!string.IsNullOrWhiteSpace(href))
                    sb.Hyperlink(href);
                sb.Underline(st.Underline);
            }
        });

        return true;
    }

    private static void EmitInlineMediaSpan(
        PdfRichTextBuilder rich,
        HtmlElementNode mediaEl,
        HtmlCssComputedStyle style,
        string? href,
        HtmlCompileContext ctx)
    {
        double availW = Math.Max(24.0, ctx.PageContentWidthPt);
        if (mediaEl.TagName == "img")
        {
            string? src = mediaEl.GetAttr("src");
            byte[]? imgBytes = !string.IsNullOrWhiteSpace(src)
                ? HtmlToPdfLayoutCompiler.TryResolveImageBytes(src.Trim(), ctx.Options)
                : null;
            if (imgBytes is null || imgBytes.Length == 0)
            {
                string? altFallback = mediaEl.GetAttr("alt");
                if (!string.IsNullOrWhiteSpace(altFallback))
                {
                    PdfTextSpanBuilder altSpan = rich.Span(altFallback).FontSize(style.FontSizePt).Color(style.ColorHex);
                    if (!string.IsNullOrWhiteSpace(href))
                        altSpan.Hyperlink(href);
                    altSpan.Underline(style.Underline);
                }
                return;
            }

            double? reqW = style.WidthPt ?? (HtmlToPdfLayoutCompiler.TryParseAttrLength(mediaEl.GetAttr("width"), availW, out double aw) ? aw : null);
            double? reqH = style.HeightPt ?? (HtmlToPdfLayoutCompiler.TryParseAttrLength(mediaEl.GetAttr("height"), availW, out double ah) ? ah : null);
            if (!reqW.HasValue && !reqH.HasValue && OoxmlImageHelper.TryInspect(imgBytes, out OoxmlImageInfo info) && info.WidthPx > 0 && info.HeightPx > 0)
            {
                reqW = Math.Min(availW, info.WidthPx * 0.75);
                reqH = Math.Min(240.0, info.HeightPx * 0.75);
            }

            PdfTextSpanBuilder imgSpan = rich.Element(c =>
            {
                string alt = mediaEl.GetAttr("alt") ?? "Image";
                PdfLayoutContainer target = string.IsNullOrWhiteSpace(alt) ? c : c.SemanticFigure(alt);
                target.Image(imgBytes, reqW ?? Math.Min(availW, 120.0), reqH);
            }, reqW, reqH);
            if (!string.IsNullOrWhiteSpace(href))
                imgSpan.Hyperlink(href);
            return;
        }

        if (mediaEl.TagName == "svg" && !string.IsNullOrWhiteSpace(mediaEl.RawInnerText))
        {
            double w = style.WidthPt ?? (HtmlToPdfLayoutCompiler.TryParseAttrLength(mediaEl.GetAttr("width"), availW, out double aw) ? aw : 48.0);
            double h = style.HeightPt ?? (HtmlToPdfLayoutCompiler.TryParseAttrLength(mediaEl.GetAttr("height"), availW, out double ah) ? ah : 24.0);
            w = Math.Clamp(w, 6.0, availW);
            h = Math.Clamp(h, 6.0, 600.0);
            PdfTextSpanBuilder svgSpan = rich.Element(c =>
            {
                string alt = mediaEl.GetAttr("aria-label") ?? "Vector SVG Illustration";
                c.SemanticFigure(alt).Svg(mediaEl.RawInnerText, w, h);
            }, w, h);
            if (!string.IsNullOrWhiteSpace(href))
                svgSpan.Hyperlink(href);
        }
    }

    private static void CollectInlineSpans(
        IReadOnlyList<HtmlNode> nodes,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle parentStyle,
        HtmlCompileContext ctx,
        string? activeHref,
        List<InlineSpanItem> output)
    {
        foreach (HtmlNode node in nodes)
        {
            if (node is HtmlTextNode tn)
            {
                if (parentStyle.PreserveWhitespace)
                {
                    string preserved = tn.Text
                        .Replace("\r\n", "\n", StringComparison.Ordinal)
                        .Replace('\r', '\n')
                        .Replace("\t", "    ", StringComparison.Ordinal);
                    if (output.Count == 0 && preserved.StartsWith('\n'))
                        preserved = preserved[1..];
                    if (preserved.Length > 0)
                        output.Add(new InlineSpanItem(preserved, parentStyle, activeHref));
                    continue;
                }

                string collapsed = CollapseWhitespace(tn.Text);
                if (collapsed.Length == 0) continue;
                bool prevEndsWithSpaceOrBreak = output.Count == 0 ||
                    (output[^1].MediaElement is null && (output[^1].Text.EndsWith(' ') || output[^1].Text.EndsWith('\n')));
                if (prevEndsWithSpaceOrBreak && collapsed[0] == ' ')
                {
                    collapsed = collapsed.Length == 1 ? string.Empty : collapsed[1..];
                    if (collapsed.Length == 0) continue;
                }
                output.Add(new InlineSpanItem(collapsed, parentStyle, activeHref));
            }
            else if (node is HtmlElementNode ce)
            {
                if (ce.TagName == "br")
                {
                    output.Add(new InlineSpanItem("\n", parentStyle, null));
                    continue;
                }

                HtmlCssComputedStyle childStyle = ctx.StyleEngine.ComputeStyle(
                    ce, ancestors, parentStyle, ctx.RootFontSizePt, ctx.PageContentWidthPt, ctx.Options.DefaultFontFamily);
                if (childStyle.Display == HtmlDisplayKind.None)
                    continue;

                if (ce.TagName is "img" or "svg")
                {
                    output.Add(new InlineSpanItem(string.Empty, childStyle, activeHref, ce));
                    continue;
                }

                string? href = activeHref;
                if (ce.TagName == "a")
                {
                    href = TrySanitizeHyperlinkHref(ce.GetAttr("href"), out string safeHref) ? safeHref : null;
                }

                ancestors.Add(ce);
                CollectInlineSpans(ce.Children, ancestors, childStyle, ctx, href, output);
                ancestors.RemoveAt(ancestors.Count - 1);
            }
        }
    }

    internal static bool TrySanitizeHyperlinkHref(string? rawHref, out string safeHref)
    {
        safeHref = string.Empty;
        if (string.IsNullOrWhiteSpace(rawHref))
            return false;

        var cleanSb = new StringBuilder(rawHref.Length);
        var schemeProbeSb = new StringBuilder(rawHref.Length);
        foreach (char c in rawHref)
        {
            if (c < 0x20 || c == 0x7F)
                continue;
            cleanSb.Append(c);
            if (c > 0x20 && !char.IsWhiteSpace(c))
                schemeProbeSb.Append(c);
        }

        string trimmed = cleanSb.ToString().Trim();
        if (trimmed.Length == 0)
            return false;

        string probe = schemeProbeSb.ToString();
        if (probe.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
            probe.StartsWith("vbscript:", StringComparison.OrdinalIgnoreCase) ||
            probe.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        safeHref = trimmed;
        return true;
    }

    private sealed record PreparedTableCell(
        HtmlElementNode CellElement,
        HtmlCssComputedStyle CellStyle,
        uint ColSpan,
        uint RowSpan);

    private sealed record PreparedTableRow(
        HtmlElementNode RowElement,
        HtmlCssComputedStyle RowStyle,
        List<PreparedTableCell> Cells);

    private sealed record PreparedTableSection(
        HtmlElementNode? SectionElement,
        HtmlCssComputedStyle SectionStyle,
        List<PreparedTableRow> Rows);

    public static void CompileTable(
        PdfLayoutContainer container,
        HtmlElementNode tableEl,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle tableStyle,
        HtmlCompileContext ctx,
        double availWidthPt)
    {
        var headerSections = new List<PreparedTableSection>();
        var bodySections = new List<PreparedTableSection>();
        var footerSections = new List<PreparedTableSection>();
        HtmlElementNode? captionEl = FindDirectCaption(tableEl);

        ancestors.Add(tableEl);
        try
        {
            CollectAndPrepareTableSections(
                tableEl, ancestors, tableStyle, ctx, availWidthPt,
                headerSections, bodySections, footerSections);

            if (headerSections.Count == 0 && bodySections.Count > 0 &&
                bodySections[0].Rows.Count > 1 && IsAllHeaderCellsRow(bodySections[0].Rows[0]))
            {
                PreparedTableSection firstBody = bodySections[0];
                PreparedTableRow promotedRow = firstBody.Rows[0];
                firstBody.Rows.RemoveAt(0);
                headerSections.Add(new PreparedTableSection(firstBody.SectionElement, firstBody.SectionStyle, [promotedRow]));
            }

            if (headerSections.Count == 0 && bodySections.Count == 0 && footerSections.Count == 0)
                return;

            int colCount = 0;
            foreach (PreparedTableSection sec in headerSections)
                colCount = Math.Max(colCount, ComputeSectionColumnCount(sec.Rows));
            foreach (PreparedTableSection sec in bodySections)
                colCount = Math.Max(colCount, ComputeSectionColumnCount(sec.Rows));
            foreach (PreparedTableSection sec in footerSections)
                colCount = Math.Max(colCount, ComputeSectionColumnCount(sec.Rows));
            if (colCount <= 0)
                return;

            bool defaultCellBorder = tableEl.Attributes.TryGetValue("border", out string? bAttr) && bAttr != "0";
            PreparedTableRow? firstVisibleRow = FindFirstNonEmptyRow(headerSections)
                ?? FindFirstNonEmptyRow(bodySections)
                ?? FindFirstNonEmptyRow(footerSections);
            double?[] explicitColWidths = ExtractExplicitColumnWidths(tableEl, firstVisibleRow, colCount, ctx, availWidthPt);

            void EmitTableOnly(PdfLayoutContainer tblTarget)
            {
                tblTarget.LayoutTable(tbl =>
                {
                    tbl.ColumnsDefinition(cols =>
                    {
                        for (int c = 0; c < colCount; c++)
                        {
                            if (explicitColWidths[c] is { } cw && cw > 4.0)
                                cols.ConstantColumn(cw);
                            else
                                cols.RelativeColumn(1.0);
                        }
                    });

                    if (headerSections.Count > 0)
                    {
                        tbl.Header(sec =>
                        {
                            uint headerRowNum = 1;
                            foreach (PreparedTableSection hSec in headerSections)
                                PopulateTableSection(sec.Cell, hSec, ref headerRowNum, ancestors, ctx, availWidthPt, defaultCellBorder);
                        });
                    }

                    uint bodyRowNum = 1;
                    foreach (PreparedTableSection bSec in bodySections)
                        PopulateTableSection(tbl.Cell, bSec, ref bodyRowNum, ancestors, ctx, availWidthPt, defaultCellBorder);

                    if (footerSections.Count > 0)
                    {
                        tbl.Footer(sec =>
                        {
                            uint footerRowNum = 1;
                            foreach (PreparedTableSection fSec in footerSections)
                                PopulateTableSection(sec.Cell, fSec, ref footerRowNum, ancestors, ctx, availWidthPt, defaultCellBorder);
                        });
                    }
                });
            }

            if (captionEl is not null && HasRenderableInlineContent(captionEl))
            {
                HtmlCssComputedStyle capStyle = ctx.StyleEngine.ComputeStyle(
                    captionEl, ancestors, tableStyle, ctx.RootFontSizePt, availWidthPt, ctx.Options.DefaultFontFamily);
                if (capStyle.Display != HtmlDisplayKind.None)
                {
                    if (!captionEl.Attributes.ContainsKey("style") || !captionEl.StyleAttr!.Contains("text-align", StringComparison.OrdinalIgnoreCase))
                        capStyle.TextAlign = TextAlignment.Center;
                    capStyle.Bold = true;

                    container.Column(col =>
                    {
                        col.Spacing(4.0);
                        PdfLayoutContainer capSlot = col.Item().SemanticCaption();
                        ancestors.Add(captionEl);
                        try
                        {
                            HtmlToPdfLayoutCompiler.CompileElementChildrenOrInline(capSlot, captionEl, ancestors, capStyle, ctx, availWidthPt);
                        }
                        finally
                        {
                            ancestors.RemoveAt(ancestors.Count - 1);
                        }
                        EmitTableOnly(col.Item());
                    });
                    return;
                }
            }

            EmitTableOnly(container);
        }
        finally
        {
            ancestors.RemoveAt(ancestors.Count - 1);
        }
    }

    private static void CollectAndPrepareTableSections(
        HtmlElementNode tableEl,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle tableStyle,
        HtmlCompileContext ctx,
        double availWidthPt,
        List<PreparedTableSection> headerSections,
        List<PreparedTableSection> bodySections,
        List<PreparedTableSection> footerSections)
    {
        List<HtmlElementNode>? pendingDirectRows = null;

        void FlushDirectRows()
        {
            if (pendingDirectRows is null || pendingDirectRows.Count == 0)
                return;
            PreparedTableSection? prepared = PrepareTableSection(
                sectionEl: null, pendingDirectRows, ancestors, tableStyle, ctx, availWidthPt);
            if (prepared is not null)
                bodySections.Add(prepared);
            pendingDirectRows = null;
        }

        foreach (HtmlNode child in tableEl.Children)
        {
            if (child is not HtmlElementNode ce)
                continue;

            if (ce.TagName == "tr")
            {
                pendingDirectRows ??= [];
                pendingDirectRows.Add(ce);
                continue;
            }

            if (ce.TagName is "thead" or "tbody" or "tfoot")
            {
                FlushDirectRows();
                var rawRows = new List<HtmlElementNode>();
                CollectDirectTr(ce, rawRows);
                PreparedTableSection? prepared = PrepareTableSection(
                    ce, rawRows, ancestors, tableStyle, ctx, availWidthPt);
                if (prepared is null)
                    continue;

                if (ce.TagName == "thead")
                    headerSections.Add(prepared);
                else if (ce.TagName == "tfoot")
                    footerSections.Add(prepared);
                else
                    bodySections.Add(prepared);
            }
        }

        FlushDirectRows();
    }

    private static PreparedTableSection? PrepareTableSection(
        HtmlElementNode? sectionEl,
        List<HtmlElementNode> rawRows,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle tableStyle,
        HtmlCompileContext ctx,
        double availWidthPt)
    {
        if (rawRows.Count == 0)
            return null;

        HtmlCssComputedStyle sectionStyle = sectionEl is not null
            ? ctx.StyleEngine.ComputeStyle(sectionEl, ancestors, tableStyle, ctx.RootFontSizePt, availWidthPt, ctx.Options.DefaultFontFamily)
            : tableStyle;

        if (sectionEl is not null && sectionStyle.Display == HtmlDisplayKind.None)
            return null;

        if (sectionEl is not null)
            ancestors.Add(sectionEl);

        try
        {
            var visibleRows = new List<PreparedTableRow>(rawRows.Count);
            foreach (HtmlElementNode tr in rawRows)
            {
                HtmlCssComputedStyle trStyle = ctx.StyleEngine.ComputeStyle(
                    tr, ancestors, sectionStyle, ctx.RootFontSizePt, availWidthPt, ctx.Options.DefaultFontFamily);
                if (trStyle.Display == HtmlDisplayKind.None)
                    continue;

                var visibleCells = new List<PreparedTableCell>();
                ancestors.Add(tr);
                try
                {
                    foreach (HtmlNode child in tr.Children)
                    {
                        if (child is not HtmlElementNode cellEl || cellEl.TagName is not ("td" or "th"))
                            continue;

                        HtmlCssComputedStyle cellStyle = ctx.StyleEngine.ComputeStyle(
                            cellEl, ancestors, trStyle, ctx.RootFontSizePt, availWidthPt, ctx.Options.DefaultFontFamily);
                        if (cellStyle.Display == HtmlDisplayKind.None)
                            continue;

                        uint colSpan = ParsePositiveAttrUint(cellEl.GetAttr("colspan"), 1);
                        uint rowSpan = ParsePositiveAttrUint(cellEl.GetAttr("rowspan"), 1);
                        visibleCells.Add(new PreparedTableCell(cellEl, cellStyle, colSpan, rowSpan));
                    }
                }
                finally
                {
                    ancestors.RemoveAt(ancestors.Count - 1);
                }

                visibleRows.Add(new PreparedTableRow(tr, trStyle, visibleCells));
            }

            return visibleRows.Count > 0 ? new PreparedTableSection(sectionEl, sectionStyle, visibleRows) : null;
        }
        finally
        {
            if (sectionEl is not null)
                ancestors.RemoveAt(ancestors.Count - 1);
        }
    }

    private static void PopulateTableSection(
        Func<PdfComposableTableCellBuilder> createCell,
        PreparedTableSection section,
        ref uint row1Based,
        List<HtmlElementNode> ancestors,
        HtmlCompileContext ctx,
        double availWidthPt,
        bool defaultCellBorder)
    {
        string? sectionBgHex = section.SectionElement is not null ? section.SectionStyle.BackgroundHex : null;
        if (section.SectionElement is not null)
            ancestors.Add(section.SectionElement);

        try
        {
            int totalRowsInSection = section.Rows.Count;
            for (int rIdx = 0; rIdx < totalRowsInSection; rIdx++)
            {
                uint maxRowSpan = (uint)(totalRowsInSection - rIdx);
                PopulateTableRow(
                    createCell,
                    section.Rows[rIdx],
                    sectionBgHex,
                    row1Based++,
                    maxRowSpan,
                    ancestors,
                    ctx,
                    availWidthPt,
                    defaultCellBorder);
            }
        }
        finally
        {
            if (section.SectionElement is not null)
                ancestors.RemoveAt(ancestors.Count - 1);
        }
    }

    private static void PopulateTableRow(
        Func<PdfComposableTableCellBuilder> createCell,
        PreparedTableRow row,
        string? sectionBgHex,
        uint row1Based,
        uint maxRowSpan,
        List<HtmlElementNode> ancestors,
        HtmlCompileContext ctx,
        double availWidthPt,
        bool defaultCellBorder)
    {
        ancestors.Add(row.RowElement);
        try
        {
            foreach (PreparedTableCell preparedCell in row.Cells)
            {
                HtmlElementNode cellEl = preparedCell.CellElement;
                HtmlCssComputedStyle cellStyle = preparedCell.CellStyle;
                uint colSpan = preparedCell.ColSpan;
                uint rowSpan = Math.Min(preparedCell.RowSpan, maxRowSpan);

                PdfComposableTableCellBuilder cell = createCell()
                    .Row(row1Based)
                    .ColumnSpan(colSpan)
                    .RowSpan(rowSpan);

                PdfLayoutContainer inner = cell.Element();
                inner.Padding(cellStyle.PadTopPt, cellStyle.PadRightPt, cellStyle.PadBottomPt, cellStyle.PadLeftPt);

                string? effectiveBg = cellStyle.HasExplicitBackground
                    ? (cellStyle.BackgroundHex ?? row.RowStyle.BackgroundHex ?? sectionBgHex)
                    : (row.RowStyle.BackgroundHex ?? sectionBgHex ?? cellStyle.BackgroundHex);

                if (cellStyle.BackgroundGradient is { } cellGrad)
                {
                    if (cellGrad.IsRadial) inner.BackgroundRadialGradient(cellGrad.StartHex, cellGrad.EndHex, cellGrad.Stops);
                    else inner.BackgroundLinearGradient(cellGrad.StartHex, cellGrad.EndHex, cellGrad.AngleDegrees - 90.0, cellGrad.Stops);
                }
                else if (!string.IsNullOrWhiteSpace(effectiveBg))
                {
                    inner.Background(effectiveBg);
                }

                if (cellStyle.BorderTop.WidthPt > 0 || cellStyle.BorderBottom.WidthPt > 0 ||
                    cellStyle.BorderLeft.WidthPt > 0 || cellStyle.BorderRight.WidthPt > 0)
                {
                    HtmlToPdfLayoutCompiler.ApplyBorders(inner, cellStyle);
                }
                else if (defaultCellBorder)
                {
                    inner.Border(0.6, "CBD5E1");
                }

                ancestors.Add(cellEl);
                try
                {
                    HtmlToPdfLayoutCompiler.CompileElementChildrenOrInline(inner, cellEl, ancestors, cellStyle, ctx, availWidthPt);
                }
                finally
                {
                    ancestors.RemoveAt(ancestors.Count - 1);
                }
            }
        }
        finally
        {
            ancestors.RemoveAt(ancestors.Count - 1);
        }
    }

    private static void CollectDirectTr(HtmlElementNode sectionEl, List<HtmlElementNode> dest)
    {
        foreach (HtmlNode child in sectionEl.Children)
        {
            if (child is HtmlElementNode tr && tr.TagName == "tr")
                dest.Add(tr);
        }
    }

    private static bool IsAllHeaderCellsRow(PreparedTableRow row)
    {
        if (row.Cells.Count == 0)
            return false;
        foreach (PreparedTableCell cell in row.Cells)
        {
            if (cell.CellElement.TagName == "td")
                return false;
        }
        return true;
    }

    private static PreparedTableRow? FindFirstNonEmptyRow(List<PreparedTableSection> sections)
    {
        foreach (PreparedTableSection sec in sections)
        {
            foreach (PreparedTableRow row in sec.Rows)
            {
                if (row.Cells.Count > 0)
                    return row;
            }
        }
        return null;
    }

    private static int ComputeSectionColumnCount(List<PreparedTableRow> rows)
    {
        int maxCols = 0;
        var activeRowSpans = new Dictionary<int, int>();

        foreach (PreparedTableRow row in rows)
        {
            int colIdx = 0;
            foreach (PreparedTableCell cell in row.Cells)
            {
                while (activeRowSpans.TryGetValue(colIdx, out int rem) && rem > 0)
                    colIdx++;

                int cs = (int)cell.ColSpan;
                int rs = (int)cell.RowSpan;
                if (rs > 1)
                {
                    for (int k = 0; k < cs; k++)
                        activeRowSpans[colIdx + k] = rs;
                }
                colIdx += cs;
                if (colIdx > maxCols) maxCols = colIdx;
            }

            // Decrement active rowspans after row
            if (activeRowSpans.Count > 0)
            {
                var keys = new List<int>(activeRowSpans.Keys);
                foreach (int k in keys)
                {
                    if (activeRowSpans[k] <= 1) activeRowSpans.Remove(k);
                    else activeRowSpans[k]--;
                }
            }
        }
        return maxCols;
    }

    private static HtmlElementNode? FindDirectCaption(HtmlElementNode tableEl)
    {
        foreach (HtmlNode child in tableEl.Children)
        {
            if (child is HtmlElementNode ce && ce.TagName == "caption")
                return ce;
        }
        return null;
    }

    private static double?[] ExtractExplicitColumnWidths(
        HtmlElementNode tableEl,
        PreparedTableRow? firstRow,
        int colCount,
        HtmlCompileContext ctx,
        double availWidthPt)
    {
        var widths = new double?[colCount];

        // 1. Honor <colgroup>/<col> column widths first
        int cgColIdx = 0;
        foreach (HtmlNode tChild in tableEl.Children)
        {
            if (tChild is not HtmlElementNode ce) continue;
            if (ce.TagName == "col")
            {
                ApplyColElementWidth(ce, widths, ref cgColIdx, colCount, ctx, availWidthPt);
            }
            else if (ce.TagName == "colgroup")
            {
                bool hasInnerCols = false;
                foreach (HtmlNode cgChild in ce.Children)
                {
                    if (cgChild is HtmlElementNode innerCol && innerCol.TagName == "col")
                    {
                        hasInnerCols = true;
                        ApplyColElementWidth(innerCol, widths, ref cgColIdx, colCount, ctx, availWidthPt);
                    }
                }
                if (!hasInnerCols)
                    ApplyColElementWidth(ce, widths, ref cgColIdx, colCount, ctx, availWidthPt);
            }
        }

        // 2. Fill remaining columns from first row <th>/<td> explicit widths
        if (firstRow is not null)
        {
            int colIdx = 0;
            foreach (PreparedTableCell cell in firstRow.Cells)
            {
                int cs = (int)cell.ColSpan;
                if (cs == 1 && colIdx < colCount && !widths[colIdx].HasValue)
                {
                    widths[colIdx] = cell.CellStyle.WidthPt is > 4
                        ? cell.CellStyle.WidthPt
                        : TryReadElementExplicitWidth(cell.CellElement, ctx, availWidthPt);
                }
                colIdx += cs;
            }
        }
        return widths;
    }

    private static void ApplyColElementWidth(
        HtmlElementNode colEl,
        double?[] widths,
        ref int colCursor,
        int colCount,
        HtmlCompileContext ctx,
        double availWidthPt)
    {
        int span = (int)ParsePositiveAttrUint(colEl.GetAttr("span"), 1);
        double? parsedW = TryReadElementExplicitWidth(colEl, ctx, availWidthPt);
        for (int s = 0; s < span && colCursor < colCount; s++, colCursor++)
        {
            if (parsedW.HasValue)
                widths[colCursor] = parsedW.Value;
        }
    }

    private static double? TryReadElementExplicitWidth(HtmlElementNode el, HtmlCompileContext ctx, double availWidthPt)
    {
        string? rawW = el.GetAttr("width");
        if (!string.IsNullOrWhiteSpace(rawW) &&
            HtmlCssComputedStyle.TryParseLengthPt(rawW, ctx.RootFontSizePt, ctx.RootFontSizePt, availWidthPt, out double w) && w > 4)
        {
            return w;
        }
        if (!string.IsNullOrWhiteSpace(el.StyleAttr))
        {
            var st = new HtmlCssComputedStyle();
            st.ApplyDeclaration("width", ExtractInlineWidth(el.StyleAttr), ctx.RootFontSizePt, ctx.RootFontSizePt, availWidthPt);
            if (st.WidthPt is > 4) return st.WidthPt.Value;
        }
        return null;
    }

    private static string ExtractInlineWidth(string styleAttr)
    {
        foreach (string item in HtmlCssStyleEngine.SplitDeclarationItems(styleAttr))
        {
            int colon = item.IndexOf(':');
            if (colon > 0 && item[..colon].Trim().Equals("width", StringComparison.OrdinalIgnoreCase))
                return item[(colon + 1)..].Trim();
        }
        return string.Empty;
    }

    private static uint ParsePositiveAttrUint(string? raw, uint fallback) =>
        uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v) && v > 0 ? Math.Min(v, 32u) : fallback;

    internal static string CollapseWhitespace(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var sb = new StringBuilder(text.Length);
        bool prevSpace = false;
        foreach (char c in text)
        {
            if (c is ' ' or '\t' or '\r' or '\n')
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(c);
                prevSpace = false;
            }
        }
        return sb.ToString();
    }
}
