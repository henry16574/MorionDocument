using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Pdf.Html;

internal static class HtmlToPdfLayoutCompiler
{
    public static byte[] CompileToPdfBytes(string html, HtmlToPdfOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(html);
        HtmlToPdfOptions opts = options ?? new HtmlToPdfOptions();
        HtmlElementNode root = HtmlDocumentParser.Parse(html);
        HtmlCssStyleEngine styleEngine = HtmlCssStyleEngine.Build(root, opts.BaseCss);

        PdfPageSize pageSize = ResolvePageSize(opts, styleEngine.PageConfig);
        PdfMargins margins = ResolveMargins(opts, styleEngine.PageConfig);
        double contentW = Math.Max(72.0, pageSize.WidthPt - margins.LeftPt - margins.RightPt);
        double rootFontPt = double.IsFinite(opts.DefaultFontSizePt) && opts.DefaultFontSizePt > 1.0
            ? opts.DefaultFontSizePt
            : 10.5;

        HtmlElementNode? htmlEl = FindElementByTag(root, "html");
        HtmlElementNode? bodyEl = htmlEl is not null ? FindElementByTag(htmlEl, "body") : FindElementByTag(root, "body");
        var baseStyle = new HtmlCssComputedStyle
        {
            FontSizePt = rootFontPt,
            FontFamily = opts.DefaultFontFamily
        };
        var ancestors = new List<HtmlElementNode>();
        HtmlCssComputedStyle parentForBody = baseStyle;
        bool rootHidden = false;

        if (htmlEl is not null)
        {
            HtmlCssComputedStyle htmlStyle = styleEngine.ComputeStyle(
                htmlEl, ancestors, baseStyle, rootFontPt, contentW, opts.DefaultFontFamily);
            if (double.IsFinite(htmlStyle.FontSizePt) && htmlStyle.FontSizePt > 1.0)
                rootFontPt = htmlStyle.FontSizePt;
            if (htmlStyle.Display == HtmlDisplayKind.None)
                rootHidden = true;
            parentForBody = htmlStyle;
            ancestors.Add(htmlEl);
        }

        HtmlElementNode contentRoot;
        HtmlCssComputedStyle rootStyle;
        if (bodyEl is not null)
        {
            contentRoot = bodyEl;
            rootStyle = styleEngine.ComputeStyle(
                bodyEl, ancestors, parentForBody, rootFontPt, contentW, opts.DefaultFontFamily);
            if (rootStyle.Display == HtmlDisplayKind.None)
                rootHidden = true;
            ancestors.Add(bodyEl);
        }
        else if (htmlEl is not null)
        {
            contentRoot = htmlEl;
            rootStyle = parentForBody;
        }
        else
        {
            contentRoot = root;
            rootStyle = styleEngine.ComputeStyle(
                root, ancestors, baseStyle, rootFontPt, contentW, opts.DefaultFontFamily);
        }

        string? htmlTitle = FindTitleText(root);
        string? effectiveTitle = !string.IsNullOrWhiteSpace(opts.Title) ? opts.Title : htmlTitle;
        if (opts.PdfUaConformance != PdfUaConformanceLevel.None && string.IsNullOrWhiteSpace(effectiveTitle))
            effectiveTitle = "HTML Document";

        PdfDocumentBuilder builder = new PdfDocumentBuilder()
            .WithPdfVersion(opts.PdfVersion)
            .WithPageSize(pageSize)
            .WithMargins(margins.TopPt, margins.RightPt, margins.BottomPt, margins.LeftPt)
            .WithAutoBookmarksFromHeadings(opts.AutoBookmarksFromHeadings)
            .WithLinearization(opts.Linearization)
            .WithMetadata(m =>
            {
                if (!string.IsNullOrWhiteSpace(effectiveTitle)) m.Title(effectiveTitle);
                if (!string.IsNullOrWhiteSpace(opts.Author)) m.Author(opts.Author);
                if (!string.IsNullOrWhiteSpace(opts.Subject)) m.Subject(opts.Subject);
            });

        if (opts.DefaultEmbeddedFontBytes is { Length: > 0 })
            builder.WithEmbeddedFont(opts.DefaultEmbeddedFontBytes);

        foreach ((string fam, byte[] bytes, bool bold, bool italic) in opts.RegisteredFonts)
            builder.RegisterFont(fam, bytes, bold, italic);

        if (opts.PdfAConformance != PdfAConformanceLevel.None)
            builder.WithPdfAConformance(opts.PdfAConformance);

        if (opts.PdfUaConformance != PdfUaConformanceLevel.None)
            builder.WithPdfUaConformance(opts.PdfUaConformance, opts.LanguageTag);

        var ctx = new HtmlCompileContext
        {
            StyleEngine = styleEngine,
            Options = opts,
            DocumentBuilder = builder,
            RootFontSizePt = rootFontPt,
            PageContentWidthPt = contentW
        };

        if (!string.IsNullOrWhiteSpace(opts.HeaderHtml))
        {
            HtmlElementNode hdrRoot = HtmlDocumentParser.Parse(opts.HeaderHtml);
            builder.WithHeader(h => CompileFragmentIntoContainer(h, hdrRoot, ctx, contentW));
        }

        if (!string.IsNullOrWhiteSpace(opts.FooterHtml))
        {
            HtmlElementNode ftrRoot = HtmlDocumentParser.Parse(opts.FooterHtml);
            builder.WithFooter(f => CompileFragmentIntoContainer(f, ftrRoot, ctx, contentW));
        }

        string? pageBg = !string.IsNullOrWhiteSpace(rootStyle.BackgroundHex)
            ? rootStyle.BackgroundHex
            : (htmlEl is not null && !string.IsNullOrWhiteSpace(parentForBody.BackgroundHex) ? parentForBody.BackgroundHex : null);
        if (!string.IsNullOrWhiteSpace(pageBg))
            builder.WithBackgroundColor(pageBg);

        builder.Compose(rootContainer =>
        {
            if (rootHidden)
                return;
            rootContainer.Column(col =>
            {
                CompileNodeListIntoColumn(col, contentRoot.Children, ancestors, rootStyle, ctx, contentW, listOrdered: false, listStart: 1);
            });
        });

        return builder.ToBytes();
    }

    private static void CompileFragmentIntoContainer(
        PdfLayoutContainer container,
        HtmlElementNode fragmentRoot,
        HtmlCompileContext ctx,
        double availW)
    {
        var baseStyle = new HtmlCssComputedStyle { FontSizePt = Math.Max(8.0, ctx.RootFontSizePt - 1.0), FontFamily = ctx.Options.DefaultFontFamily };
        var ancestors = new List<HtmlElementNode>();
        container.Column(col =>
        {
            CompileNodeListIntoColumn(col, fragmentRoot.Children, ancestors, baseStyle, ctx, availW, listOrdered: false, listStart: 1);
        });
    }

    private static void CompileNodeListIntoColumn(
        PdfColumnBuilder col,
        List<HtmlNode> nodes,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle parentStyle,
        HtmlCompileContext ctx,
        double availWidthPt,
        bool listOrdered,
        int listStart)
    {
        int i = 0;
        int itemNumber = listStart;
        while (i < nodes.Count)
        {
            if (nodes[i] is HtmlTextNode ||
                (nodes[i] is HtmlElementNode inlineCandidate && HtmlToPdfTableAndInlineCompiler.IsInlineTag(inlineCandidate.TagName)))
            {
                var inlineGroup = new List<HtmlNode>();
                while (i < nodes.Count &&
                       (nodes[i] is HtmlTextNode ||
                        (nodes[i] is HtmlElementNode ic && HtmlToPdfTableAndInlineCompiler.IsInlineTag(ic.TagName))))
                {
                    inlineGroup.Add(nodes[i]);
                    i++;
                }

                bool hasNonEmpty = false;
                foreach (HtmlNode n in inlineGroup)
                {
                    if (n is HtmlTextNode t && !string.IsNullOrWhiteSpace(t.Text)) { hasNonEmpty = true; break; }
                    if (n is HtmlElementNode e && HtmlToPdfTableAndInlineCompiler.HasRenderableInlineContent(e)) { hasNonEmpty = true; break; }
                }
                if (hasNonEmpty)
                    HtmlToPdfTableAndInlineCompiler.CompileInlineNodes(col.Item(), inlineGroup, ancestors, parentStyle, ctx);
                continue;
            }

            if (nodes[i] is HtmlElementNode el)
            {
                i++;
                CompileBlockElementIntoColumn(col, el, ancestors, parentStyle, ctx, availWidthPt, listOrdered, ref itemNumber);
                continue;
            }

            i++;
        }
    }

    private static void CompileBlockElementIntoColumn(
        PdfColumnBuilder col,
        HtmlElementNode el,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle parentStyle,
        HtmlCompileContext ctx,
        double availWidthPt,
        bool listOrdered,
        ref int itemNumber)
    {
        HtmlCssComputedStyle style = ctx.StyleEngine.ComputeStyle(
            el, ancestors, parentStyle, ctx.RootFontSizePt, availWidthPt, ctx.Options.DefaultFontFamily);

        if (style.Display == HtmlDisplayKind.None || el.TagName is "head" or "title" or "meta" or "link" or "style")
            return;

        if (style.PageBreakBefore)
            col.Item().PageBreak();

        if (style.MarginTopPt > 0.1)
            col.Item().Spacer(style.MarginTopPt);

        int currentListNum = itemNumber;
        if (el.TagName == "li") itemNumber++;

        PdfLayoutContainer slot = col.Item();
        if (style.BreakInsideAvoid)
            slot.KeepTogether(inner => CompileElementBox(inner, el, ancestors, style, ctx, availWidthPt, listOrdered, currentListNum));
        else
            CompileElementBox(slot, el, ancestors, style, ctx, availWidthPt, listOrdered, currentListNum);

        if (style.MarginBottomPt > 0.1)
            col.Item().Spacer(style.MarginBottomPt);
    }

    private static void CompileElementBox(
        PdfLayoutContainer container,
        HtmlElementNode el,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle style,
        HtmlCompileContext ctx,
        double availWidthPt,
        bool listOrdered,
        int listNumber)
    {
        if (!style.MarginAutoHorizontal && (style.MarginLeftPt > 0.1 || style.MarginRightPt > 0.1))
        {
            double maxHorizontalMargin = Math.Max(0.0, availWidthPt - 24.0);
            double ml = Math.Min(Math.Max(0.0, style.MarginLeftPt), maxHorizontalMargin);
            double mr = Math.Min(Math.Max(0.0, style.MarginRightPt), Math.Max(0.0, maxHorizontalMargin - ml));
            if (ml > 0.1 || mr > 0.1)
            {
                double boxedAvailW = Math.Max(24.0, availWidthPt - ml - mr);
                container.Padding(0.0, mr, 0.0, ml).Column(marginWrap =>
                {
                    CompileElementBoxCore(marginWrap.Item(), el, ancestors, style, ctx, boxedAvailW, listOrdered, listNumber);
                });
                return;
            }
        }

        CompileElementBoxCore(container, el, ancestors, style, ctx, availWidthPt, listOrdered, listNumber);
    }

    private static void CompileElementBoxCore(
        PdfLayoutContainer container,
        HtmlElementNode el,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle style,
        HtmlCompileContext ctx,
        double availWidthPt,
        bool listOrdered,
        int listNumber)
    {
        if (style.WidthPt.HasValue)
            container.Width(Math.Min(availWidthPt, style.WidthPt.Value));
        if (style.MaxWidthPt.HasValue)
            container.MaxWidth(style.MaxWidthPt.Value);
        if (style.MinHeightPt.HasValue)
            container.MinHeight(style.MinHeightPt.Value);
        if (style.HeightPt.HasValue)
            container.Height(style.HeightPt.Value);

        if (style.MarginAutoHorizontal)
            container.AlignCenter();
        else if (style.MarginLeftAuto)
            container.AlignRight();

        bool allowAlpha = ctx.Options.PdfAConformance is not (PdfAConformanceLevel.PdfA1b or PdfAConformanceLevel.PdfA1a);
        if (allowAlpha && style.Opacity < 0.995)
            container.Opacity(style.Opacity);

        if (allowAlpha && style.BoxShadow is { } shadow)
            container.Shadow(shadow.BlurPt, shadow.OffsetXPt, shadow.OffsetYPt, shadow.ColorHex, shadow.Opacity);

        if (style.BackgroundGradient is { } grad)
        {
            if (grad.IsRadial) container.BackgroundRadialGradient(grad.StartHex, grad.EndHex, grad.Stops);
            else container.BackgroundLinearGradient(grad.StartHex, grad.EndHex, grad.AngleDegrees - 90.0, grad.Stops);
        }
        else if (!string.IsNullOrWhiteSpace(style.BackgroundHex))
        {
            container.Background(style.BackgroundHex);
        }

        ApplyBorders(container, style);
        ApplyCornerRadii(container, style);

        if (style.PadTopPt > 0 || style.PadRightPt > 0 || style.PadBottomPt > 0 || style.PadLeftPt > 0)
            container.Padding(style.PadTopPt, style.PadRightPt, style.PadBottomPt, style.PadLeftPt);

        double innerWidthPt = Math.Max(24.0, (style.WidthPt.HasValue ? Math.Min(availWidthPt, style.WidthPt.Value) : availWidthPt) - style.PadLeftPt - style.PadRightPt);

        switch (el.TagName)
        {
            case "hr":
                container.LineHorizontal(0.75, "CBD5E1");
                return;
            case "img":
                CompileImage(container, el, style, ctx, innerWidthPt);
                return;
            case "svg":
                CompileSvg(container, el, style, innerWidthPt);
                return;
            case "table":
                HtmlToPdfTableAndInlineCompiler.CompileTable(container, el, ancestors, style, ctx, innerWidthPt);
                return;
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                int level = el.TagName[1] - '0';
                string headingText = el.CollectPlainText();
                if (!string.IsNullOrWhiteSpace(headingText))
                {
                    string secKey = string.Create(CultureInfo.InvariantCulture, $"html-h-{++ctx.SectionCounter}");
                    if (ctx.Options.AutoBookmarksFromHeadings)
                        ctx.DocumentBuilder.ComposedSectionBookmarks.Add((secKey, headingText, level));
                    CompileHeadingIntoContainer(container, secKey, level, el, ancestors, style, ctx, innerWidthPt);
                    return;
                }
                break;
        }

        if (style.Display == HtmlDisplayKind.Table)
        {
            HtmlToPdfTableAndInlineCompiler.CompileTable(container, el, ancestors, style, ctx, innerWidthPt);
            return;
        }

        if (el.TagName == "p")
            container = container.SemanticParagraph();
        else if (el.TagName == "blockquote")
            container = container.SemanticBlockQuote();
        else if (el.TagName is "ul" or "ol")
            container = container.SemanticList();

        ancestors.Add(el);
        try
        {
            if (el.TagName == "li")
            {
                string marker = listOrdered ? string.Create(CultureInfo.InvariantCulture, $"{listNumber}.") : "\u2022";
                container.SemanticListItem().Row(row =>
                {
                    row.ConstantItem(16).Text(marker, t => t.FontSize(style.FontSizePt).Color(style.ColorHex).Bold(style.Bold));
                    PdfLayoutContainer bodySlot = row.RelativeItem(1);
                    CompileElementChildrenOrInline(bodySlot, el, ancestors, style, ctx, Math.Max(24.0, innerWidthPt - 18.0));
                }, spacingPt: 2.0);
                return;
            }

            if (style.Display == HtmlDisplayKind.Flex && !style.FlexColumn)
            {
                CompileFlexRow(container, el, ancestors, style, ctx, innerWidthPt);
                return;
            }

            if (style.Display == HtmlDisplayKind.Grid)
            {
                CompileCssGrid(container, el, ancestors, style, ctx, innerWidthPt);
                return;
            }

            if (el.TagName is "ul" or "ol")
            {
                bool ordered = el.TagName == "ol";
                int start = int.TryParse(el.GetAttr("start"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) ? s : 1;
                container.Column(col => CompileNodeListIntoColumn(col, el.Children, ancestors, style, ctx, innerWidthPt, ordered, start));
                return;
            }

            CompileElementChildrenOrInline(container, el, ancestors, style, ctx, innerWidthPt);
        }
        finally
        {
            ancestors.RemoveAt(ancestors.Count - 1);
        }
    }

    private static void CompileHeadingIntoContainer(
        PdfLayoutContainer container,
        string secKey,
        int level,
        HtmlElementNode el,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle style,
        HtmlCompileContext ctx,
        double innerWidthPt)
    {
        // Note: Resetting container leaf/wrapper cleanly by applying Section + SemanticHeading
        container.Section(secKey, sec =>
        {
            PdfLayoutContainer hContainer = sec.SemanticHeading(level);
            ancestors.Add(el);
            try
            {
                CompileElementChildrenOrInline(hContainer, el, ancestors, style, ctx, innerWidthPt);
            }
            finally
            {
                ancestors.RemoveAt(ancestors.Count - 1);
            }
        });
    }

    internal static void CompileElementChildrenOrInline(
        PdfLayoutContainer container,
        HtmlElementNode el,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle style,
        HtmlCompileContext ctx,
        double availWidthPt)
    {
        if (el.Children.Count == 0)
            return;

        if (HtmlToPdfTableAndInlineCompiler.HasOnlyInlineContent(el))
        {
            HtmlToPdfTableAndInlineCompiler.CompileInlineNodes(container, el.Children, ancestors, style, ctx);
            return;
        }

        container.Column(col =>
        {
            if (style.Display == HtmlDisplayKind.Flex && style.FlexColumn && style.GapPt > 0)
                col.Spacing(style.GapPt);
            CompileNodeListIntoColumn(col, el.Children, ancestors, style, ctx, availWidthPt, listOrdered: false, listStart: 1);
        });
    }

    private static void CompileFlexRow(
        PdfLayoutContainer container,
        HtmlElementNode el,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle flexStyle,
        HtmlCompileContext ctx,
        double availWidthPt)
    {
        var items = new List<(HtmlElementNode Element, HtmlCssComputedStyle Style, bool IsFixed, double FixedOrWeight)>();
        foreach (HtmlNode n in el.Children)
        {
            if (n is HtmlTextNode tn)
            {
                if (string.IsNullOrWhiteSpace(tn.Text)) continue;
                var syntheticSpan = new HtmlElementNode("span") { Parent = el };
                syntheticSpan.Children.Add(new HtmlTextNode(tn.Text) { Parent = syntheticSpan });
                HtmlCssComputedStyle spanStyle = flexStyle.CreateInheritedChild(ctx.RootFontSizePt, ctx.Options.DefaultFontFamily);
                items.Add((syntheticSpan, spanStyle, false, 1.0));
                continue;
            }

            if (n is not HtmlElementNode ce) continue;
            HtmlCssComputedStyle childStyle = ctx.StyleEngine.ComputeStyle(
                ce, ancestors, flexStyle, ctx.RootFontSizePt, availWidthPt, ctx.Options.DefaultFontFamily);
            if (childStyle.Display == HtmlDisplayKind.None) continue;

            double? fixedW = childStyle.FlexGrow <= 0.0 ? (childStyle.WidthPt ?? childStyle.FlexBasisPt) : null;
            if (fixedW is > 0.0)
                items.Add((ce, childStyle, true, Math.Min(availWidthPt, fixedW.Value)));
            else
                items.Add((ce, childStyle, false, childStyle.FlexGrow > 0.0 ? childStyle.FlexGrow : 1.0));
        }

        if (items.Count == 0) return;

        double gap = Math.Max(0.0, flexStyle.GapPt);
        double totalGap = gap * Math.Max(0, items.Count - 1);
        double fixedSum = 0.0;
        double weightSum = 0.0;
        foreach (var item in items)
        {
            if (item.IsFixed) fixedSum += item.FixedOrWeight;
            else weightSum += item.FixedOrWeight;
        }
        double remainingW = Math.Max(0.0, availWidthPt - totalGap - fixedSum);

        container.Row(row =>
        {
            if (gap > 0) row.Spacing(gap);
            foreach (var (ce, childStyle, isFixed, fixedOrWeight) in items)
            {
                PdfLayoutContainer slot = isFixed
                    ? row.ConstantItem(fixedOrWeight)
                    : row.RelativeItem(fixedOrWeight);
                double allocatedW = isFixed
                    ? fixedOrWeight
                    : Math.Max(16.0, weightSum > 0.0 ? remainingW * (fixedOrWeight / weightSum) : availWidthPt / items.Count);
                CompileElementBox(slot, ce, ancestors, childStyle, ctx, allocatedW, false, 1);
            }
        });
    }

    private static void CompileCssGrid(
        PdfLayoutContainer container,
        HtmlElementNode el,
        List<HtmlElementNode> ancestors,
        HtmlCssComputedStyle gridStyle,
        HtmlCompileContext ctx,
        double availWidthPt)
    {
        var visibleChildren = new List<(HtmlElementNode Node, HtmlCssComputedStyle Style)>();
        int cols = gridStyle.GridTracks.Count > 0 ? gridStyle.GridTracks.Count : 2;
        double gap = Math.Max(0.0, gridStyle.GapPt);
        double usableWidth = Math.Max(24.0, availWidthPt - gap * Math.Max(0, cols - 1));

        double[] trackWidths = ComputeGridTrackWidths(gridStyle.GridTracks, cols, usableWidth, out bool isUniformRelative);

        int childIdx = 0;
        foreach (HtmlNode n in el.Children)
        {
            if (n is not HtmlElementNode ce) continue;
            double estColW = trackWidths[childIdx % cols];
            HtmlCssComputedStyle childStyle = ctx.StyleEngine.ComputeStyle(
                ce, ancestors, gridStyle, ctx.RootFontSizePt, estColW, ctx.Options.DefaultFontFamily);
            if (childStyle.Display == HtmlDisplayKind.None) continue;
            visibleChildren.Add((ce, childStyle));
            childIdx++;
        }
        if (visibleChildren.Count == 0) return;

        if (isUniformRelative)
        {
            double cellW = trackWidths[0];
            container.Grid(cols, grid =>
            {
                grid.Spacing(gap);
                foreach ((HtmlElementNode ce, HtmlCssComputedStyle childStyle) in visibleChildren)
                {
                    PdfLayoutContainer slot = grid.Item();
                    CompileElementBox(slot, ce, ancestors, childStyle, ctx, cellW, false, 1);
                }
            });
            return;
        }

        // Honor explicit mixed/non-uniform grid-template-columns tracks (e.g. 200px 1fr, 1fr 2fr 1fr)
        container.Column(col =>
        {
            if (gap > 0.0) col.Spacing(gap);
            for (int rowStart = 0; rowStart < visibleChildren.Count; rowStart += cols)
            {
                int start = rowStart;
                col.Item().Row(row =>
                {
                    if (gap > 0.0) row.Spacing(gap);
                    for (int c = 0; c < cols; c++)
                    {
                        (bool isRel, double trackVal) = c < gridStyle.GridTracks.Count
                            ? gridStyle.GridTracks[c]
                            : (true, 1.0);
                        PdfLayoutContainer slot = isRel
                            ? row.RelativeItem(Math.Max(0.1, trackVal))
                            : row.ConstantItem(Math.Min(availWidthPt, Math.Max(1.0, trackVal)));

                        int itemIdx = start + c;
                        if (itemIdx < visibleChildren.Count)
                        {
                            (HtmlElementNode ce, HtmlCssComputedStyle childStyle) = visibleChildren[itemIdx];
                            CompileElementBox(slot, ce, ancestors, childStyle, ctx, trackWidths[c], false, 1);
                        }
                    }
                });
            }
        });
    }

    private static double[] ComputeGridTrackWidths(
        List<(bool IsRelative, double Value)> tracks,
        int cols,
        double usableWidth,
        out bool isUniformRelative)
    {
        double[] widths = new double[cols];
        if (tracks.Count == 0)
        {
            isUniformRelative = true;
            Array.Fill(widths, Math.Max(24.0, usableWidth / cols));
            return widths;
        }

        double fixedSum = 0.0;
        double frSum = 0.0;
        bool allRel = true;
        double firstFr = tracks[0].Value;
        bool sameFr = true;

        for (int c = 0; c < cols; c++)
        {
            (bool isRel, double val) = c < tracks.Count ? tracks[c] : (true, 1.0);
            if (isRel)
            {
                frSum += Math.Max(0.1, val);
                if (Math.Abs(val - firstFr) > 0.001) sameFr = false;
            }
            else
            {
                allRel = false;
                fixedSum += Math.Max(1.0, val);
            }
        }

        isUniformRelative = allRel && sameFr;
        double remWidth = Math.Max(0.0, usableWidth - fixedSum);
        for (int c = 0; c < cols; c++)
        {
            (bool isRel, double val) = c < tracks.Count ? tracks[c] : (true, 1.0);
            widths[c] = isRel
                ? Math.Max(24.0, frSum > 0.0 ? remWidth * (Math.Max(0.1, val) / frSum) : usableWidth / cols)
                : Math.Max(1.0, val);
        }
        return widths;
    }

    internal static void CompileImage(
        PdfLayoutContainer container,
        HtmlElementNode el,
        HtmlCssComputedStyle style,
        HtmlCompileContext ctx,
        double availWidthPt)
    {
        string? src = el.GetAttr("src");
        if (string.IsNullOrWhiteSpace(src)) return;

        byte[]? imgBytes = TryResolveImageBytes(src.Trim(), ctx.Options);
        if (imgBytes is null || imgBytes.Length == 0) return;

        double? maxW = style.WidthPt;
        if (!maxW.HasValue && TryParseAttrLength(el.GetAttr("width"), availWidthPt, out double aw))
            maxW = aw;

        double? maxH = style.HeightPt;
        if (!maxH.HasValue && TryParseAttrLength(el.GetAttr("height"), availWidthPt, out double ah))
            maxH = ah;

        string alt = el.GetAttr("alt") ?? "Image";
        PdfLayoutContainer target = string.IsNullOrWhiteSpace(alt) ? container : container.SemanticFigure(alt);
        target.Image(imgBytes, maxW ?? Math.Min(availWidthPt, 360.0), maxH);
    }

    internal static void CompileSvg(
        PdfLayoutContainer container,
        HtmlElementNode el,
        HtmlCssComputedStyle style,
        double availWidthPt)
    {
        if (string.IsNullOrWhiteSpace(el.RawInnerText)) return;

        double w = style.WidthPt ?? (TryParseAttrLength(el.GetAttr("width"), availWidthPt, out double aw) ? aw : 240.0);
        double h = style.HeightPt ?? (TryParseAttrLength(el.GetAttr("height"), availWidthPt, out double ah) ? ah : 140.0);
        w = Math.Clamp(w, 8.0, availWidthPt);
        h = Math.Clamp(h, 8.0, 1200.0);

        string alt = el.GetAttr("aria-label") ?? "Vector SVG Illustration";
        container.SemanticFigure(alt).Svg(el.RawInnerText, w, h);
    }

    internal static byte[]? TryResolveImageBytes(string src, HtmlToPdfOptions opts)
    {
        if (src.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            int b64Idx = src.IndexOf(";base64,", StringComparison.OrdinalIgnoreCase);
            if (b64Idx > 0)
            {
                try { return Convert.FromBase64String(src[(b64Idx + 8)..]); }
                catch (FormatException) { return null; }
            }

            int commaIdx = src.IndexOf(',');
            if (commaIdx > 0 && commaIdx + 1 < src.Length)
            {
                string payload = src[(commaIdx + 1)..];
                try
                {
                    string unescaped = Uri.UnescapeDataString(payload);
                    return Encoding.UTF8.GetBytes(unescaped);
                }
                catch (UriFormatException)
                {
                    return Encoding.UTF8.GetBytes(payload);
                }
            }
            return null;
        }

        if (!opts.AllowLocalFileImages || string.IsNullOrWhiteSpace(opts.BaseDirectory))
            return null;

        if (Uri.TryCreate(src, UriKind.Absolute, out Uri? absUri) && absUri.Scheme is "http" or "https")
            return null;

        string baseDir = Path.GetFullPath(opts.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string candidate = Path.GetFullPath(Path.Combine(baseDir, src));
        if (!candidate.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate))
            return null;

        return File.ReadAllBytes(candidate);
    }

    internal static void ApplyBorders(PdfLayoutContainer container, HtmlCssComputedStyle style)
    {
        bool allFourUniform =
            style.BorderTop.WidthPt > 0 && style.BorderRight.WidthPt > 0 &&
            style.BorderBottom.WidthPt > 0 && style.BorderLeft.WidthPt > 0 &&
            Math.Abs(style.BorderTop.WidthPt - style.BorderRight.WidthPt) < 0.01 &&
            Math.Abs(style.BorderTop.WidthPt - style.BorderBottom.WidthPt) < 0.01 &&
            Math.Abs(style.BorderTop.WidthPt - style.BorderLeft.WidthPt) < 0.01 &&
            string.Equals(style.BorderTop.ColorHex, style.BorderRight.ColorHex, StringComparison.Ordinal) &&
            string.Equals(style.BorderTop.ColorHex, style.BorderBottom.ColorHex, StringComparison.Ordinal) &&
            string.Equals(style.BorderTop.ColorHex, style.BorderLeft.ColorHex, StringComparison.Ordinal) &&
            style.BorderTop.IsDashed == style.BorderRight.IsDashed &&
            style.BorderTop.IsDashed == style.BorderBottom.IsDashed &&
            style.BorderTop.IsDashed == style.BorderLeft.IsDashed;

        if (allFourUniform)
        {
            container.Border(style.BorderTop.WidthPt, style.BorderTop.ColorHex);
            if (style.BorderTop.IsDashed) container.BorderDash(3.0, 2.0);
            return;
        }

        if (style.BorderTop.WidthPt > 0) container.BorderTop(style.BorderTop.WidthPt, style.BorderTop.ColorHex);
        if (style.BorderRight.WidthPt > 0) container.BorderRight(style.BorderRight.WidthPt, style.BorderRight.ColorHex);
        if (style.BorderBottom.WidthPt > 0) container.BorderBottom(style.BorderBottom.WidthPt, style.BorderBottom.ColorHex);
        if (style.BorderLeft.WidthPt > 0) container.BorderLeft(style.BorderLeft.WidthPt, style.BorderLeft.ColorHex);
        if (style.BorderTop.IsDashed || style.BorderRight.IsDashed || style.BorderBottom.IsDashed || style.BorderLeft.IsDashed)
            container.BorderDash(3.0, 2.0);
    }

    private static void ApplyCornerRadii(PdfLayoutContainer container, HtmlCssComputedStyle style)
    {
        if (style.RadiusTopLeftPt > 0) container.CornerRadiusTopLeft(style.RadiusTopLeftPt);
        if (style.RadiusTopRightPt > 0) container.CornerRadiusTopRight(style.RadiusTopRightPt);
        if (style.RadiusBottomRightPt > 0) container.CornerRadiusBottomRight(style.RadiusBottomRightPt);
        if (style.RadiusBottomLeftPt > 0) container.CornerRadiusBottomLeft(style.RadiusBottomLeftPt);
    }

    internal static bool TryParseAttrLength(string? raw, double refW, out double pt)
    {
        pt = 0.0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        return HtmlCssComputedStyle.TryParseLengthPt(raw, 10.5, 10.5, refW, out pt) && double.IsFinite(pt) && pt > 0;
    }

    private static PdfPageSize ResolvePageSize(HtmlToPdfOptions opts, HtmlPageConfig cssPage)
    {
        if (opts.PageSize is { } explicitSize)
            return explicitSize;
        if (cssPage.WidthPt is { } cw && cssPage.HeightPt is { } ch &&
            double.IsFinite(cw) && double.IsFinite(ch) && cw > 36 && ch > 36)
        {
            return new PdfPageSize(cw, ch);
        }
        return PdfPageSize.A4Portrait;
    }

    private static PdfMargins ResolveMargins(HtmlToPdfOptions opts, HtmlPageConfig cssPage)
    {
        if (opts.Margins is { } explicitMargins)
            return explicitMargins;

        static double FiniteOrDefault(double? value) =>
            value is { } v && double.IsFinite(v) && v >= 0.0 ? v : 48.0;

        var m = new PdfMargins();
        m.Set(
            FiniteOrDefault(cssPage.MarginTopPt),
            FiniteOrDefault(cssPage.MarginRightPt),
            FiniteOrDefault(cssPage.MarginBottomPt),
            FiniteOrDefault(cssPage.MarginLeftPt));
        return m;
    }

    private static string? FindTitleText(HtmlElementNode root)
    {
        HtmlElementNode? titleEl = FindElementByTag(root, "title");
        string? txt = titleEl?.CollectPlainText();
        return string.IsNullOrWhiteSpace(txt) ? null : txt;
    }

    private static HtmlElementNode? FindElementByTag(HtmlElementNode node, string tagName)
    {
        if (string.Equals(node.TagName, tagName, StringComparison.OrdinalIgnoreCase))
            return node;
        foreach (HtmlNode child in node.Children)
        {
            if (child is HtmlElementNode ce)
            {
                HtmlElementNode? found = FindElementByTag(ce, tagName);
                if (found is not null) return found;
            }
        }
        return null;
    }
}
