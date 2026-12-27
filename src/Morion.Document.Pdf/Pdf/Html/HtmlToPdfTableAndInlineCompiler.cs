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
                    .Underline(st.Underline)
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
                    if (!string.IsNullOrWhiteSpace(href)) altSpan.Hyperlink(href);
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
                if (collapsed == " " && (output.Count == 0 || (output[^1].MediaElement is null && (output[^1].Text.EndsWith(' ') || output[^1].Text.EndsWith('\n')))))
                    continue;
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
                    string? rawHref = ce.GetAttr("href");
                    if (!string.IsNullOrWhiteSpace(rawHref) && !rawHref.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
                        href = rawHref.Trim();
                }

                ancestors.Add(ce);
                CollectInlineSpans(ce.Children, ancestors, childStyle, ctx, href, output);
                ancestors.RemoveAt(ancestors.Count - 1);
            }
        }
    }

    public static void CompileTable(
        PdfLayoutContainer container,
        HtmlElementNode tableEl,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle tableStyle,
        HtmlCompileContext ctx,
        double availWidthPt)
    {
        var headerRows = new List<HtmlElementNode>();
        var bodyRows = new List<HtmlElementNode>();
        var footerRows = new List<HtmlElementNode>();
        HtmlElementNode? captionEl = FindDirectCaption(tableEl);

        CollectTableRows(tableEl, headerRows, bodyRows, footerRows);
        if (headerRows.Count == 0 && bodyRows.Count > 1 && IsAllHeaderCellsRow(bodyRows[0]))
        {
            headerRows.Add(bodyRows[0]);
            bodyRows.RemoveAt(0);
        }

        if (headerRows.Count == 0 && bodyRows.Count == 0 && footerRows.Count == 0)
            return;

        int colCount = ComputeColumnCount([.. headerRows, .. bodyRows, .. footerRows]);
        if (colCount <= 0) return;

        bool defaultCellBorder = tableEl.Attributes.TryGetValue("border", out string? bAttr) && bAttr != "0";
        double?[] explicitColWidths = ExtractExplicitColumnWidths(
            tableEl,
            headerRows.Count > 0 ? headerRows[0] : (bodyRows.Count > 0 ? bodyRows[0] : footerRows[0]),
            colCount, ctx, availWidthPt);

        ancestors.Add(tableEl);
        try
        {
            void EmitTableOnly(PdfLayoutContainer tblTarget)
            {
                tblTarget.SemanticTable().LayoutTable(tbl =>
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

                    if (headerRows.Count > 0)
                    {
                        tbl.Header(sec => PopulateTableSection(sec, headerRows, ancestors, tableStyle, ctx, availWidthPt, defaultCellBorder));
                    }

                    uint bodyRowNum = 1;
                    foreach (HtmlElementNode tr in bodyRows)
                    {
                        PopulateTableRow(tbl.Cell, tr, bodyRowNum++, ancestors, tableStyle, ctx, availWidthPt, defaultCellBorder);
                    }

                    if (footerRows.Count > 0)
                    {
                        tbl.Footer(sec => PopulateTableSection(sec, footerRows, ancestors, tableStyle, ctx, availWidthPt, defaultCellBorder));
                    }
                });
            }

            if (captionEl is not null && HasRenderableInlineContent(captionEl))
            {
                HtmlCssComputedStyle capStyle = ctx.StyleEngine.ComputeStyle(
                    captionEl, ancestors, tableStyle, ctx.RootFontSizePt, availWidthPt, ctx.Options.DefaultFontFamily);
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
            }
            else
            {
                EmitTableOnly(container);
            }
        }
        finally
        {
            ancestors.RemoveAt(ancestors.Count - 1);
        }
    }

    private static void PopulateTableSection(
        PdfTableSectionBuilder sec,
        List<HtmlElementNode> rows,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle tableStyle,
        HtmlCompileContext ctx,
        double availWidthPt,
        bool defaultCellBorder)
    {
        uint rowNum = 1;
        foreach (HtmlElementNode tr in rows)
            PopulateTableRow(() => sec.Cell(), tr, rowNum++, ancestors, tableStyle, ctx, availWidthPt, defaultCellBorder);
    }

    private static void PopulateTableRow(
        Func<PdfComposableTableCellBuilder> createCell,
        HtmlElementNode tr,
        uint row1Based,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle tableStyle,
        HtmlCompileContext ctx,
        double availWidthPt,
        bool defaultCellBorder)
    {
        HtmlCssComputedStyle trStyle = ctx.StyleEngine.ComputeStyle(
            tr, ancestors, tableStyle, ctx.RootFontSizePt, availWidthPt, ctx.Options.DefaultFontFamily);

        ancestors.Add(tr);
        try
        {
            foreach (HtmlNode child in tr.Children)
            {
                if (child is not HtmlElementNode cellEl || cellEl.TagName is not ("td" or "th"))
                    continue;

                HtmlCssComputedStyle cellStyle = ctx.StyleEngine.ComputeStyle(
                    cellEl, ancestors, trStyle, ctx.RootFontSizePt, availWidthPt, ctx.Options.DefaultFontFamily);

                uint colSpan = ParsePositiveAttrUint(cellEl.GetAttr("colspan"), 1);
                uint rowSpan = ParsePositiveAttrUint(cellEl.GetAttr("rowspan"), 1);

                PdfComposableTableCellBuilder cell = createCell()
                    .Row(row1Based)
                    .ColumnSpan(colSpan)
                    .RowSpan(rowSpan);

                PdfLayoutContainer inner = cell.Element();
                inner.Padding(cellStyle.PadTopPt, cellStyle.PadRightPt, cellStyle.PadBottomPt, cellStyle.PadLeftPt);

                if (!string.IsNullOrWhiteSpace(cellStyle.BackgroundHex))
                    inner.Background(cellStyle.BackgroundHex);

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

    private static void CollectTableRows(
        HtmlElementNode tableEl,
        List<HtmlElementNode> headerRows,
        List<HtmlElementNode> bodyRows,
        List<HtmlElementNode> footerRows)
    {
        foreach (HtmlNode child in tableEl.Children)
        {
            if (child is not HtmlElementNode ce) continue;
            if (ce.TagName == "thead")
                CollectDirectTr(ce, headerRows);
            else if (ce.TagName == "tfoot")
                CollectDirectTr(ce, footerRows);
            else if (ce.TagName == "tbody")
                CollectDirectTr(ce, bodyRows);
            else if (ce.TagName == "tr")
                bodyRows.Add(ce);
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

    private static bool IsAllHeaderCellsRow(HtmlElementNode tr)
    {
        bool anyTh = false;
        foreach (HtmlNode child in tr.Children)
        {
            if (child is HtmlElementNode ce && ce.TagName is "td" or "th")
            {
                if (ce.TagName == "td") return false;
                anyTh = true;
            }
        }
        return anyTh;
    }

    private static int ComputeColumnCount(List<HtmlElementNode> rows)
    {
        int maxCols = 0;
        var activeRowSpans = new Dictionary<int, int>();

        foreach (HtmlElementNode tr in rows)
        {
            int colIdx = 0;
            foreach (HtmlNode child in tr.Children)
            {
                if (child is not HtmlElementNode cell || cell.TagName is not ("td" or "th"))
                    continue;
                while (activeRowSpans.TryGetValue(colIdx, out int rem) && rem > 0)
                    colIdx++;

                int cs = (int)ParsePositiveAttrUint(cell.GetAttr("colspan"), 1);
                int rs = (int)ParsePositiveAttrUint(cell.GetAttr("rowspan"), 1);
                if (rs > 1)
                {
                    for (int k = 0; k < cs; k++)
                        activeRowSpans[colIdx + k] = rs;
                }
                colIdx += cs;
                if (colIdx > maxCols) maxCols = colIdx;
            }

            // Decrement active rowspans after row
            var keys = new List<int>(activeRowSpans.Keys);
            foreach (int k in keys)
            {
                if (activeRowSpans[k] <= 1) activeRowSpans.Remove(k);
                else activeRowSpans[k]--;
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
        HtmlElementNode firstRow,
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
        int colIdx = 0;
        foreach (HtmlNode child in firstRow.Children)
        {
            if (child is not HtmlElementNode cell || cell.TagName is not ("td" or "th"))
                continue;
            int cs = (int)ParsePositiveAttrUint(cell.GetAttr("colspan"), 1);
            if (cs == 1 && colIdx < colCount && !widths[colIdx].HasValue)
            {
                widths[colIdx] = TryReadElementExplicitWidth(cell, ctx, availWidthPt);
            }
            colIdx += cs;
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
