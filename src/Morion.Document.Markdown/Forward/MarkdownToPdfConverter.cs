using System;
using System.Collections.Generic;
using System.Globalization;
using Morion.Document.Equations;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Workspace;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;
using Morion.Document.Markdown.Core;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Layout;
using Morion.Document.Markdown.Core.Mermaid.Parsing;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Forward;

/// <summary>將 Markdown AST 轉換為純託管向量 PDF（含 Mermaid SVG、LaTeX 公式、GFM 表格與 PDF/A／PDF/UA 支援）。</summary>
internal static class MarkdownToPdfConverter
{
    public static byte[] Convert(string markdown, MarkdownToPdfOptions? options = null)
    {
        options ??= MarkdownToPdfOptions.Default;
        if (!options.IsValidSemanticContract(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }

        MarkdownDocument ast = MorionMarkdown.Parse(markdown ?? string.Empty, MarkdownParseOptions.Default);
        PdfDocumentBuilder pdf = MorionDocument.CreatePdf()
            .WithPageSize(options.PagePreset)
            .WithMargins(options.MarginPt)
            .WithTheme(options.ThemePreset);

        Dictionary<string, string> yaml = MarkdownOutlineAndStatsHelper.ParseYamlKeyValues(ast.YamlFrontMatter);
        string? effectiveTitle = yaml.TryGetValue("title", out string? yamlTitle) && !string.IsNullOrWhiteSpace(yamlTitle)
            ? yamlTitle
            : null;
        if (string.IsNullOrWhiteSpace(effectiveTitle) && options.EnablePdfUa)
        {
            IReadOnlyList<MarkdownOutlineHeading> outline = MarkdownOutlineAndStatsHelper.ExtractOutline(markdown);
            effectiveTitle = outline.Count > 0 && !string.IsNullOrWhiteSpace(outline[0].Text)
                ? outline[0].Text
                : "Morion Markdown Document";
        }

        pdf.WithMetadata(m =>
        {
            if (!string.IsNullOrWhiteSpace(effectiveTitle)) m.Title(effectiveTitle);
            if (yaml.TryGetValue("author", out string? author)) m.Author(author);
            if (yaml.TryGetValue("subject", out string? subject)) m.Subject(subject);
            else if (yaml.TryGetValue("description", out string? desc)) m.Subject(desc);
            if (yaml.TryGetValue("keywords", out string? kw)) m.Keywords(kw);
        });

        if (options.PdfALevel is { } pdfA)
        {
            pdf.WithPdfAConformance(pdfA);
        }

        if (options.EnablePdfUa)
        {
            pdf.WithPdfUaConformance(options.LanguageTag, enable: true);
        }

        if (options.AutoBookmarksFromHeadings)
        {
            pdf.WithAutoBookmarksFromHeadings();
        }

        pdf.WithFooter(string.Empty, TextAlignment.Center, includePageNumbers: true);

        pdf.Compose(root => root.Column(col =>
        {
            EmitPdfBlocks(col, ast.Blocks, options);

            if (ast.FootnoteDefinitions.Count > 0)
            {
                col.Item().PaddingTop(10).LineHorizontal(0.75, "CBD5E1");
                col.Item().SemanticHeading(2).Text("Footnotes").Bold().FontSize(13).Color("0F6CBD");
                foreach (KeyValuePair<string, MarkdownFootnoteDefinition> pair in ast.FootnoteDefinitions)
                {
                    string body = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText(pair.Value.Blocks);
                    col.Item().SemanticParagraph().Text($"[^{pair.Key}]: {body}").FontSize(9.5).Color("475569");
                }
            }
        }, spacingPt: 8));

        return pdf.ToBytes();
    }

    private static void EmitPdfBlocks(PdfColumnBuilder col, IReadOnlyList<MarkdownBlock> blocks, MarkdownToPdfOptions options)
    {
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case MarkdownHeadingBlock heading:
                    int level = Math.Clamp(heading.Level, 1, 6);
                    double fontSize = level switch { 1 => 20.0, 2 => 16.0, 3 => 13.5, 4 => 11.5, _ => 10.5 };
                    string color = level == 1 ? "0F6CBD" : "0F172A";
                    string hText = MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(heading.Inlines);
                    col.Item().PaddingTop(level == 1 ? 6 : 4).SemanticHeading(Math.Min(level, 3)).Text(hText).Bold().FontSize(fontSize).Color(color);
                    break;

                case MarkdownParagraphBlock para:
                    EmitPdfParagraph(col, para.Inlines, options);
                    break;

                case MarkdownThematicBreakBlock:
                    col.Item().PaddingVertical(4).LineHorizontal(0.75, "CBD5E1");
                    break;

                case MarkdownFencedCodeBlock fenced:
                    EmitCodeCard(col, fenced.Code, fenced.Language);
                    break;

                case MarkdownIndentedCodeBlock indented:
                    EmitCodeCard(col, indented.Code, null);
                    break;

                case MarkdownDiagramBlock diagram:
                    EmitMermaidCard(col, diagram, options);
                    break;

                case MarkdownMathBlock math:
                    if (!string.IsNullOrWhiteSpace(math.Latex))
                    {
                        if (options.RenderMathEquations)
                        {
                            col.Item().KeepTogether(card => card
                                .Padding(8)
                                .Background("F8FAFC")
                                .Border(0.75, "E2E8F0")
                                .CornerRadius(4)
                                .Equation(math.Latex, eq => eq.FontSize(13.0).Align(TextAlignment.Center)));
                        }
                        else
                        {
                            EmitCodeCard(col, math.Latex, "latex");
                        }
                    }
                    break;

                case MarkdownQuoteBlock quote:
                    col.Item().KeepTogether(card => card
                        .Background("F8FAFC")
                        .BorderLeft(3.0, "94A3B8")
                        .PaddingLeft(10).PaddingVertical(6).PaddingRight(8)
                        .Column(qCol =>
                        {
                            bool emitted = false;
                            for (int qi = 0; qi < quote.Blocks.Count; qi++)
                            {
                                if (quote.Blocks[qi] is MarkdownParagraphBlock qp)
                                {
                                    qCol.Item().Text(rt => AppendPdfInlines(rt, qp.Inlines, bold: false, italic: true, strike: false, highlight: false, sub: false, sup: false, fontSizePt: 10.0, colorHex: "475569"));
                                    emitted = true;
                                }
                                else
                                {
                                    EmitPdfBlocks(qCol, [quote.Blocks[qi]], options);
                                    emitted = true;
                                }
                            }
                            if (!emitted)
                            {
                                string quoteText = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText(quote.Blocks);
                                qCol.Item().Text(quoteText).Italic().FontSize(10.0).Color("475569");
                            }
                        }, spacingPt: 3));
                    break;

                case MarkdownAlertBlock alert:
                    (string title, string accent, string bg) = alert.Kind switch
                    {
                        MarkdownAlertKind.Tip => ("TIP", "107C10", "F3FBF3"),
                        MarkdownAlertKind.Important => ("IMPORTANT", "8764B8", "F7F3FC"),
                        MarkdownAlertKind.Warning => ("WARNING", "9D5D00", "FFF9F0"),
                        MarkdownAlertKind.Caution => ("CAUTION", "C42B1C", "FDF3F2"),
                        _ => ("NOTE", "0F6CBD", "F0F6FC")
                    };
                    col.Item().KeepTogether(card => card
                        .Background(bg)
                        .BorderLeft(3.5, accent)
                        .Padding(10)
                        .Column(inner =>
                        {
                            inner.Item().Text(title).Bold().FontSize(10.0).Color(accent);
                            if (alert.Blocks.Count > 0)
                            {
                                EmitPdfBlocks(inner, alert.Blocks, options);
                            }
                        }, spacingPt: 3));
                    break;

                case MarkdownListBlock list:
                    EmitList(col, list, indentPt: 0, options);
                    break;

                case MarkdownTableBlock table:
                    EmitTable(col, table);
                    break;

                case MarkdownDefinitionListBlock defList:
                    foreach (MarkdownDefinitionItem item in defList.Items)
                    {
                        IReadOnlyList<MarkdownInline> termInlines = item.Term;
                        col.Item().Text(rt => AppendPdfInlines(rt, termInlines, bold: true, italic: false, strike: false, highlight: false, sub: false, sup: false, fontSizePt: 10.5, colorHex: "0F172A"));
                        foreach (IReadOnlyList<MarkdownBlock> def in item.Definitions)
                        {
                            IReadOnlyList<MarkdownBlock> defBlocks = def;
                            col.Item().PaddingLeft(14).Column(defCol => EmitPdfBlocks(defCol, defBlocks, options), spacingPt: 3);
                        }
                    }
                    break;
            }
        }
    }

    private static bool HasAnyImageInline(IReadOnlyList<MarkdownInline> inlines)
    {
        for (int i = 0; i < inlines.Count; i++)
        {
            if (inlines[i] is MarkdownImageInline)
            {
                return true;
            }
        }

        return false;
    }

    private static void EmitPdfParagraph(PdfColumnBuilder col, IReadOnlyList<MarkdownInline> inlines, MarkdownToPdfOptions options)
    {
        if (inlines.Count == 0)
        {
            return;
        }

        if (!HasAnyImageInline(inlines))
        {
            col.Item().SemanticParagraph().Text(rt => AppendPdfInlines(rt, inlines, bold: false, italic: false, strike: false, highlight: false, sub: false, sup: false));
            return;
        }

        if (inlines.Count == 1 && inlines[0] is MarkdownImageInline soleImg)
        {
            byte[]? bytes = MarkdownOutlineAndStatsHelper.TryResolveImageBytes(soleImg.Url, options.BaseDirectory);
            if (bytes is not null)
            {
                col.Item().SemanticFigure(MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(soleImg.AltInlines))
                   .Image(bytes, maxWidthPt: 380);
                return;
            }
        }

        var pending = new List<MarkdownInline>(inlines.Count);
        void FlushPending()
        {
            if (pending.Count == 0) return;
            List<MarkdownInline> slice = [.. pending];
            pending.Clear();
            col.Item().SemanticParagraph().Text(rt => AppendPdfInlines(rt, slice, bold: false, italic: false, strike: false, highlight: false, sub: false, sup: false));
        }

        for (int i = 0; i < inlines.Count; i++)
        {
            if (inlines[i] is MarkdownImageInline inlineImg)
            {
                byte[]? bytes = MarkdownOutlineAndStatsHelper.TryResolveImageBytes(inlineImg.Url, options.BaseDirectory);
                if (bytes is not null)
                {
                    FlushPending();
                    col.Item().SemanticFigure(MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(inlineImg.AltInlines))
                       .Image(bytes, maxWidthPt: 360);
                    continue;
                }
            }
            pending.Add(inlines[i]);
        }

        FlushPending();
    }

    private static void AppendPdfInlines(
        PdfRichTextBuilder rt,
        IReadOnlyList<MarkdownInline> inlines,
        bool bold,
        bool italic,
        bool strike,
        bool highlight,
        bool sub,
        bool sup,
        double fontSizePt = 10.5,
        string colorHex = "1E293B")
    {
        for (int i = 0; i < inlines.Count; i++)
        {
            switch (inlines[i])
            {
                case MarkdownTextInline t:
                    ApplySpanStyles(rt.Span(t.Text), bold, italic, strike, highlight, sub, sup, fontSizePt, colorHex);
                    break;

                case MarkdownCodeInline c:
                    PdfTextSpanBuilder codeSpan = rt.Span(c.Code).Monospace().FontSize(Math.Max(8.5, fontSizePt - 1.0)).Color("0F172A");
                    if (bold) codeSpan.Bold();
                    if (strike) codeSpan.Strikethrough();
                    if (highlight) codeSpan.BackgroundColor("FEF08A");
                    break;

                case MarkdownEmphasisInline em:
                    AppendPdfInlines(
                        rt,
                        em.Children,
                        bold || em.Kind == MarkdownEmphasisKind.Strong,
                        italic || em.Kind == MarkdownEmphasisKind.Emphasis,
                        strike || em.Kind == MarkdownEmphasisKind.Strikethrough,
                        highlight || em.Kind == MarkdownEmphasisKind.Highlight,
                        sub || em.Kind == MarkdownEmphasisKind.Subscript,
                        sup || em.Kind == MarkdownEmphasisKind.Superscript,
                        fontSizePt,
                        colorHex);
                    break;

                case MarkdownLinkInline link:
                    string label = MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(link.Children);
                    if (string.IsNullOrEmpty(label)) label = link.Url;
                    PdfTextSpanBuilder linkSpan = rt.Span(label);
                    ApplySpanStyles(linkSpan, bold, italic, strike, highlight, sub, sup, fontSizePt, "0F6CBD");
                    linkSpan.Underline();
                    if (link.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        link.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                        link.Url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                    {
                        linkSpan.Hyperlink(link.Url);
                    }
                    break;

                case MarkdownMathInline mathInline:
                    string display = MorionDocument.LatexToUnicodeLinear(mathInline.Latex);
                    rt.Span(string.IsNullOrWhiteSpace(display) ? mathInline.Latex : display).FontSize(fontSizePt).Italic().Color("0F172A");
                    break;

                case MarkdownImageInline img:
                    string alt = MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(img.AltInlines);
                    rt.Span($"[Image: {(string.IsNullOrWhiteSpace(alt) ? img.Url : alt)}]").FontSize(fontSizePt).Italic().Color("64748B");
                    break;

                case MarkdownLineBreakInline br:
                    ApplySpanStyles(rt.Span(br.IsHard ? "\n" : " "), bold, italic, strike, highlight, sub, sup, fontSizePt, colorHex);
                    break;

                case MarkdownFootnoteReferenceInline fn:
                    rt.Span(string.Create(CultureInfo.InvariantCulture, $"[{(fn.Index > 0 ? fn.Index : 1)}]")).Superscript().Color("0F6CBD");
                    break;
            }
        }
    }

    private static void ApplySpanStyles(PdfTextSpanBuilder span, bool bold, bool italic, bool strike, bool highlight, bool sub, bool sup, double fontSizePt, string colorHex)
    {
        span.FontSize(fontSizePt).Color(colorHex);
        if (bold) span.Bold();
        if (italic) span.Italic();
        if (strike) span.Strikethrough();
        if (highlight) span.BackgroundColor("FEF08A");
        if (sub) span.Subscript();
        if (sup) span.Superscript();
    }

    private static void EmitCodeCard(PdfColumnBuilder col, string code, string? language)
    {
        col.Item().KeepTogether(card => card
            .Background("F1F5F9")
            .Border(0.75, "CBD5E1")
            .CornerRadius(4)
            .Padding(8)
            .Column(inner =>
            {
                if (!string.IsNullOrWhiteSpace(language))
                {
                    inner.Item().Text(language).Bold().FontSize(8.5).Color("475569");
                }

                inner.Item().Text(code).Monospace().FontSize(9.0).Color("0F172A");
            }, spacingPt: 3));
    }

    private static void EmitMermaidCard(PdfColumnBuilder col, MarkdownDiagramBlock diagram, MarkdownToPdfOptions options)
    {
        MermaidDiagramDocument parsed = diagram.ParsedDiagram ?? MermaidParser.Parse(diagram.SourceCode);
        if (options.RenderMermaidAsVectorSvg && parsed.Kind != MermaidDiagramKind.Unknown)
        {
            try
            {
                MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(parsed, MermaidLayoutOptions.Default);
                string svg = MermaidDirectSvgWriter.RenderStaticSvgString(layout);
                PdfPageSize pageSize = PdfPageSize.FromPreset(options.PagePreset);
                double maxRenderWidth = Math.Max(40.0, pageSize.WidthPt - (options.MarginPt * 2.0) - 16.0);
                double scale = layout.Width > maxRenderWidth ? maxRenderWidth / layout.Width : 1.0;
                double drawW = Math.Min(maxRenderWidth, Math.Max(40.0, layout.Width * scale));
                double drawH = Math.Max(24.0, layout.Height * scale);
                col.Item().KeepTogether(card => card
                    .Border(0.75, "E2E8F0")
                    .Background("FFFFFF")
                    .CornerRadius(6)
                    .Padding(8)
                    .SemanticFigure($"Mermaid {parsed.Kind}")
                    .Svg(svg, drawW, drawH));
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                string kind = ex switch
                {
                    FormatException => "FormatException",
                    ArgumentException => "ArgumentException",
                    InvalidOperationException => "InvalidOperationException",
                    NotSupportedException => "NotSupportedException",
                    _ => "RenderError"
                };
                EmitCodeCard(col, diagram.SourceCode, $"{diagram.Language ?? "mermaid"} (fallback: {kind})");
                return;
            }
        }

        EmitCodeCard(col, diagram.SourceCode, diagram.Language);
    }

    private static void EmitList(PdfColumnBuilder col, MarkdownListBlock list, double indentPt, MarkdownToPdfOptions options)
    {
        for (int i = 0; i < list.Items.Count; i++)
        {
            MarkdownListItemBlock item = list.Items[i];
            string bullet = list.IsOrdered
                ? string.Create(CultureInfo.InvariantCulture, $"{list.StartNumber + i}.")
                : (item.IsTask ? (item.IsChecked == true ? "[x]" : "[ ]") : "-");

            if (item.Blocks.Count == 1 && item.Blocks[0] is MarkdownParagraphBlock singlePara)
            {
                IReadOnlyList<MarkdownInline> singleInlines = singlePara.Inlines;
                col.Item().PaddingLeft(indentPt).Row(r =>
                {
                    r.ConstantItem(24).Text(bullet).Bold().FontSize(10.0).Color("0F6CBD");
                    r.RelativeItem().Text(rt => AppendPdfInlines(rt, singleInlines,
                        bold: false, italic: false, strike: false, highlight: false, sub: false, sup: false, fontSizePt: 10.0, colorHex: "1E293B"));
                });
                continue;
            }

            var nonListBlocks = new List<MarkdownBlock>();
            var nestedLists = new List<MarkdownListBlock>();
            for (int b = 0; b < item.Blocks.Count; b++)
            {
                if (item.Blocks[b] is MarkdownListBlock nested)
                {
                    nestedLists.Add(nested);
                }
                else
                {
                    nonListBlocks.Add(item.Blocks[b]);
                }
            }

            bool allParagraphs = nonListBlocks.Count > 0 && nonListBlocks.TrueForAll(static b => b is MarkdownParagraphBlock);
            if (allParagraphs)
            {
                List<MarkdownBlock> captured = nonListBlocks;
                col.Item().PaddingLeft(indentPt).Row(r =>
                {
                    r.ConstantItem(24).Text(bullet).Bold().FontSize(10.0).Color("0F6CBD");
                    r.RelativeItem().Text(rt =>
                    {
                        for (int pb = 0; pb < captured.Count; pb++)
                        {
                            if (pb > 0) rt.Span("\n");
                            AppendPdfInlines(rt, ((MarkdownParagraphBlock)captured[pb]).Inlines,
                                bold: false, italic: false, strike: false, highlight: false, sub: false, sup: false, fontSizePt: 10.0, colorHex: "1E293B");
                        }
                    });
                });
            }
            else if (nonListBlocks.Count > 0)
            {
                List<MarkdownBlock> capturedBlocks = nonListBlocks;
                col.Item().PaddingLeft(indentPt).Row(r =>
                {
                    r.ConstantItem(24).Text(bullet).Bold().FontSize(10.0).Color("0F6CBD");
                    r.RelativeItem().Column(itemCol => EmitPdfBlocks(itemCol, capturedBlocks, options), spacingPt: 4);
                });
            }
            else if (nestedLists.Count == 0)
            {
                col.Item().PaddingLeft(indentPt).Row(r =>
                {
                    r.ConstantItem(24).Text(bullet).Bold().FontSize(10.0).Color("0F6CBD");
                    r.RelativeItem().Text(string.Empty).FontSize(10.0).Color("1E293B");
                });
            }

            for (int n = 0; n < nestedLists.Count; n++)
            {
                EmitList(col, nestedLists[n], indentPt + 18.0, options);
            }
        }
    }

    private static void EmitTable(PdfColumnBuilder col, MarkdownTableBlock table)
    {
        if (table.Headers.Count == 0)
        {
            return;
        }

        col.Item().SemanticTable().LayoutTable(lt =>
        {
            lt.ColumnsDefinition(cols =>
            {
                for (int c = 0; c < table.Headers.Count; c++)
                {
                    cols.RelativeColumn();
                }
            });

            lt.Header(h =>
            {
                for (int c = 0; c < table.Headers.Count; c++)
                {
                    IReadOnlyList<MarkdownInline> hdrInlines = table.Headers[c].Inlines;
                    PdfComposableTableCellBuilder cell = h.Cell().Background("EFF6FF").Border(0.5, "CBD5E1").Padding(5);
                    ApplyCellAlignment(cell, c < table.Alignments.Count ? table.Alignments[c] : MarkdownTableColumnAlignment.None)
                        .Text(rt => AppendPdfInlines(rt, hdrInlines, bold: true, italic: false, strike: false, highlight: false, sub: false, sup: false, fontSizePt: 9.5, colorHex: "0F172A"));
                }
            });

            for (int r = 0; r < table.Rows.Count; r++)
            {
                IReadOnlyList<MarkdownTableCell> srcRow = table.Rows[r];
                string bg = (r % 2 == 1) ? "F8FAFC" : "FFFFFF";
                for (int c = 0; c < table.Headers.Count; c++)
                {
                    PdfComposableTableCellBuilder cell = lt.Cell().Background(bg).Border(0.5, "E2E8F0").Padding(5);
                    PdfComposableTableCellBuilder aligned = ApplyCellAlignment(cell, c < table.Alignments.Count ? table.Alignments[c] : MarkdownTableColumnAlignment.None);
                    if (c < srcRow.Count && srcRow[c].Inlines.Count > 0)
                    {
                        IReadOnlyList<MarkdownInline> cellInlines = srcRow[c].Inlines;
                        aligned.Text(rt => AppendPdfInlines(rt, cellInlines, bold: false, italic: false, strike: false, highlight: false, sub: false, sup: false, fontSizePt: 9.5, colorHex: "1E293B"));
                    }
                    else
                    {
                        aligned.Text(string.Empty, t => t.FontSize(9.5).Color("1E293B"));
                    }
                }
            }
        });
    }

    private static PdfComposableTableCellBuilder ApplyCellAlignment(PdfComposableTableCellBuilder cell, MarkdownTableColumnAlignment alignment) =>
        alignment switch
        {
            MarkdownTableColumnAlignment.Center => cell.AlignCenter(),
            MarkdownTableColumnAlignment.Right => cell.AlignRight(),
            _ => cell.AlignLeft()
        };
}
