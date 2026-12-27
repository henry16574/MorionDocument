using System;
using System.Collections.Generic;
using System.Globalization;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Workspace;
using Morion.Document.Word;
using Morion.Document.Markdown.Core;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Layout;
using Morion.Document.Markdown.Core.Mermaid.Parsing;
using Morion.Document.Markdown.Core.Rendering;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Forward;

/// <summary>將 Markdown AST 轉換為真實 Word (<c>.docx</c>) 位元組。</summary>
internal static class MarkdownToWordConverter
{
    public static byte[] Convert(string markdown, MarkdownToWordOptions? options = null)
    {
        options ??= MarkdownToWordOptions.Default;
        if (!options.IsValidSemanticContract(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }

        MarkdownDocument docAst = MorionMarkdown.Parse(markdown ?? string.Empty, MarkdownParseOptions.Default);
        WordDocumentBuilder builder = MorionDocument.CreateWord().WithTheme(options.ThemePreset);

        if (options.IncludeYamlMetadata && !string.IsNullOrWhiteSpace(docAst.YamlFrontMatter))
        {
            string yaml = docAst.YamlFrontMatter;
            builder.WithMetadata(m => ApplyYamlMetadata(m, yaml.AsSpan()));
        }

        EmitBlocks(builder, docAst.Blocks, options.BaseDirectory);

        if (docAst.FootnoteDefinitions.Count > 0)
        {
            builder.AddHeading("Footnotes", level: 2);
            foreach (KeyValuePair<string, MarkdownFootnoteDefinition> pair in docAst.FootnoteDefinitions)
            {
                string body = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText(pair.Value.Blocks);
                builder.AddParagraph($"[^{pair.Key}]: {body}");
            }
        }

        return builder.ToBytes();
    }

    private static void ApplyYamlMetadata(DocumentMetadata metadata, ReadOnlySpan<char> remaining)
    {
        while (!remaining.IsEmpty)
        {
            int nl = remaining.IndexOf('\n');
            ReadOnlySpan<char> line = nl >= 0 ? remaining[..nl] : remaining;
            remaining = nl >= 0 ? remaining[(nl + 1)..] : ReadOnlySpan<char>.Empty;

            line = line.Trim();
            if (line.IsEmpty || line[0] == '#') continue;

            int colon = line.IndexOf(':');
            if (colon <= 0) continue;

            ReadOnlySpan<char> key = line[..colon].Trim();
            ReadOnlySpan<char> valSpan = line[(colon + 1)..].Trim();
            if (key.IsEmpty || valSpan.IsEmpty) continue;

            if (key.Equals("title", StringComparison.OrdinalIgnoreCase))
            {
                string val = MarkdownOutlineAndStatsHelper.UnescapeYamlScalarSpan(valSpan);
                if (!string.IsNullOrEmpty(val)) metadata.Title(val);
            }
            else if (key.Equals("author", StringComparison.OrdinalIgnoreCase))
            {
                string val = MarkdownOutlineAndStatsHelper.UnescapeYamlScalarSpan(valSpan);
                if (!string.IsNullOrEmpty(val)) metadata.Author(val);
            }
            else if (key.Equals("subject", StringComparison.OrdinalIgnoreCase))
            {
                string val = MarkdownOutlineAndStatsHelper.UnescapeYamlScalarSpan(valSpan);
                if (!string.IsNullOrEmpty(val)) metadata.Subject(val);
            }
            else if (key.Equals("keywords", StringComparison.OrdinalIgnoreCase))
            {
                string val = MarkdownOutlineAndStatsHelper.UnescapeYamlScalarSpan(valSpan);
                if (!string.IsNullOrEmpty(val)) metadata.Keywords(val);
            }
            else if (key.Equals("description", StringComparison.OrdinalIgnoreCase))
            {
                string val = MarkdownOutlineAndStatsHelper.UnescapeYamlScalarSpan(valSpan);
                if (!string.IsNullOrEmpty(val)) metadata.Description(val);
            }
        }
    }

    private static void EmitBlocks(WordDocumentBuilder builder, IReadOnlyList<MarkdownBlock> blocks, string? baseDirectory)
    {
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case MarkdownHeadingBlock heading:
                    string hText = MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(heading.Inlines);
                    if (heading.Level == 1 && i == 0)
                    {
                        builder.AddTitle(hText);
                    }
                    else
                    {
                        builder.AddHeading(hText, level: Math.Clamp(heading.Level, 1, 4));
                    }
                    break;

                case MarkdownParagraphBlock paragraph:
                    EmitParagraph(builder, paragraph.Inlines, baseDirectory);
                    break;

                case MarkdownThematicBreakBlock:
                    builder.AddParagraph(p => p.BottomBorder("#CBD5E1", 1.0).SpacingBeforePt(4).SpacingAfterPt(6));
                    break;

                case MarkdownFencedCodeBlock fenced:
                    builder.AddCodeBlock(fenced.Code, fenced.Language);
                    break;

                case MarkdownIndentedCodeBlock indented:
                    builder.AddCodeBlock(indented.Code);
                    break;

                case MarkdownDiagramBlock diagram:
                    EmitMermaidDiagram(builder, diagram);
                    break;

                case MarkdownMathBlock math:
                    if (!string.IsNullOrWhiteSpace(math.Latex))
                    {
                        builder.AddEquation(math.Latex);
                    }
                    break;

                case MarkdownQuoteBlock quote:
                    EmitQuote(builder, quote, depth: 1, baseDirectory);
                    break;

                case MarkdownAlertBlock alert:
                    (string title, string accent, string fill) = alert.Kind switch
                    {
                        MarkdownAlertKind.Tip => ("TIP", "#107C10", "#F3FBF3"),
                        MarkdownAlertKind.Important => ("IMPORTANT", "#8764B8", "#F7F3FC"),
                        MarkdownAlertKind.Warning => ("WARNING", "#9D5D00", "#FFF9F0"),
                        MarkdownAlertKind.Caution => ("CAUTION", "#C42B1C", "#FDF3F2"),
                        _ => ("NOTE", "#0F6CBD", "#F0F6FC")
                    };
                    string aBody = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText(alert.Blocks);
                    builder.AddCallout(title, aBody, accent, fill);
                    break;

                case MarkdownListBlock list:
                    EmitList(builder, list, 0);
                    break;

                case MarkdownTableBlock table:
                    EmitTable(builder, table);
                    break;

                case MarkdownDefinitionListBlock defList:
                    foreach (MarkdownDefinitionItem item in defList.Items)
                    {
                        IReadOnlyList<MarkdownInline> termInlines = item.Term;
                        builder.AddParagraph(p => AppendInlines(p, termInlines, bold: true, italic: false, strike: false, highlight: false, sub: false, sup: false));
                        foreach (IReadOnlyList<MarkdownBlock> defBlocks in item.Definitions)
                        {
                            bool emittedDef = false;
                            for (int db = 0; db < defBlocks.Count; db++)
                            {
                                if (defBlocks[db] is MarkdownParagraphBlock dp)
                                {
                                    IReadOnlyList<MarkdownInline> defInlines = dp.Inlines;
                                    builder.AddParagraph(p =>
                                    {
                                        p.IndentLeftPt(16);
                                        AppendInlines(p, defInlines, bold: false, italic: false, strike: false, highlight: false, sub: false, sup: false);
                                    });
                                    emittedDef = true;
                                }
                                else
                                {
                                    string defFallback = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText([defBlocks[db]]);
                                    if (!string.IsNullOrWhiteSpace(defFallback))
                                    {
                                        builder.AddParagraph(p => p.IndentLeftPt(16).AddText(defFallback));
                                        emittedDef = true;
                                    }
                                }
                            }

                            if (!emittedDef)
                            {
                                string defText = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText(defBlocks);
                                builder.AddParagraph(p => p.IndentLeftPt(16).AddText(defText));
                            }
                        }
                    }
                    break;
            }
        }
    }

    private static void EmitQuote(WordDocumentBuilder builder, MarkdownQuoteBlock quote, int depth, string? baseDirectory)
    {
        double indentPt = 16.0 * Math.Clamp(depth, 1, 6);
        bool emittedParagraph = false;
        for (int i = 0; i < quote.Blocks.Count; i++)
        {
            switch (quote.Blocks[i])
            {
                case MarkdownParagraphBlock qp:
                    builder.AddParagraph(p =>
                    {
                        p.IndentLeftPt(indentPt).LeftBorder("#94A3B8", 2.5).Shading("#F8FAFC");
                        AppendInlines(p, qp.Inlines, bold: false, italic: true, strike: false, highlight: false, sub: false, sup: false, defaultColorHex: "#475569");
                    });
                    emittedParagraph = true;
                    break;
                case MarkdownQuoteBlock nestedQuote:
                    EmitQuote(builder, nestedQuote, depth + 1, baseDirectory);
                    emittedParagraph = true;
                    break;
                case MarkdownTableBlock qt:
                    EmitTable(builder, qt);
                    emittedParagraph = true;
                    break;
                case MarkdownFencedCodeBlock qf:
                    builder.AddCodeBlock(qf.Code, qf.Language);
                    emittedParagraph = true;
                    break;
                default:
                {
                    string fallback = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText([quote.Blocks[i]]);
                    if (!string.IsNullOrWhiteSpace(fallback))
                    {
                        builder.AddParagraph(p => p.IndentLeftPt(indentPt).LeftBorder("#94A3B8", 2.5).Shading("#F8FAFC")
                            .AddRun(fallback, r => r.Italic().Color("#475569")));
                        emittedParagraph = true;
                    }
                    break;
                }
            }
        }

        if (!emittedParagraph)
        {
            string qText = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText(quote.Blocks);
            if (!string.IsNullOrWhiteSpace(qText))
            {
                builder.AddParagraph(p => p.IndentLeftPt(indentPt).LeftBorder("#94A3B8", 2.5).Shading("#F8FAFC")
                    .AddRun(qText, r => r.Italic().Color("#475569")));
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

    private static void EmitParagraph(WordDocumentBuilder builder, IReadOnlyList<MarkdownInline> inlines, string? baseDirectory)
    {
        if (inlines.Count == 0)
        {
            return;
        }

        if (!HasAnyImageInline(inlines))
        {
            builder.AddParagraph(p => AppendInlines(p, inlines, bold: false, italic: false, strike: false, highlight: false, sub: false, sup: false));
            return;
        }

        if (inlines.Count == 1 && inlines[0] is MarkdownImageInline soleImg)
        {
            byte[]? imgBytes = MarkdownOutlineAndStatsHelper.TryResolveImageBytes(soleImg.Url, baseDirectory);
            if (imgBytes is not null)
            {
                string alt = MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(soleImg.AltInlines);
                builder.AddImage(imgBytes, img =>
                {
                    img.WidthInches(4.5);
                    if (!string.IsNullOrWhiteSpace(alt)) img.AltText(alt);
                });
                return;
            }
        }

        // Split mixed paragraphs around resolvable local/data-URI images so inline images render as real embedded drawings.
        var pendingText = new List<MarkdownInline>(inlines.Count);
        void FlushPending()
        {
            if (pendingText.Count == 0) return;
            List<MarkdownInline> slice = [.. pendingText];
            pendingText.Clear();
            builder.AddParagraph(p => AppendInlines(p, slice, bold: false, italic: false, strike: false, highlight: false, sub: false, sup: false));
        }

        for (int i = 0; i < inlines.Count; i++)
        {
            if (inlines[i] is MarkdownImageInline inlineImg)
            {
                byte[]? imgBytes = MarkdownOutlineAndStatsHelper.TryResolveImageBytes(inlineImg.Url, baseDirectory);
                if (imgBytes is not null)
                {
                    FlushPending();
                    string alt = MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(inlineImg.AltInlines);
                    builder.AddImage(imgBytes, img =>
                    {
                        img.MaxWidthInches(4.5);
                        if (!string.IsNullOrWhiteSpace(alt)) img.AltText(alt);
                    });
                    continue;
                }
            }

            pendingText.Add(inlines[i]);
        }

        FlushPending();
    }

    private static void AppendInlines(
        WordParagraphBuilder p,
        IReadOnlyList<MarkdownInline> inlines,
        bool bold,
        bool italic,
        bool strike,
        bool highlight,
        bool sub,
        bool sup,
        string? defaultColorHex = null)
    {
        for (int i = 0; i < inlines.Count; i++)
        {
            switch (inlines[i])
            {
                case MarkdownTextInline text:
                    if (!bold && !italic && !strike && !highlight && !sub && !sup && defaultColorHex is null)
                    {
                        p.AddText(text.Text);
                    }
                    else
                    {
                        p.AddRun(text.Text, r => ApplyRunStyle(r, bold, italic, strike, highlight, sub, sup, isCode: false, defaultColorHex));
                    }
                    break;

                case MarkdownCodeInline code:
                    p.AddRun(code.Code, r => ApplyRunStyle(r, bold, italic, strike, highlight, sub, sup, isCode: true, defaultColorHex));
                    break;

                case MarkdownEmphasisInline em:
                    AppendInlines(
                        p,
                        em.Children,
                        bold || em.Kind == MarkdownEmphasisKind.Strong,
                        italic || em.Kind == MarkdownEmphasisKind.Emphasis,
                        strike || em.Kind == MarkdownEmphasisKind.Strikethrough,
                        highlight || em.Kind == MarkdownEmphasisKind.Highlight,
                        sub || em.Kind == MarkdownEmphasisKind.Subscript,
                        sup || em.Kind == MarkdownEmphasisKind.Superscript,
                        defaultColorHex);
                    break;

                case MarkdownLinkInline link:
                    string linkLabel = MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(link.Children);
                    if (string.IsNullOrEmpty(linkLabel)) linkLabel = link.Url;
                    if (link.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        link.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                        link.Url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                    {
                        p.AddHyperlink(linkLabel, link.Url, r => ApplyRunStyle(r, bold, italic, strike, highlight, sub, sup, isCode: false));
                    }
                    else if (MarkdownHtmlRenderer.IsDangerousUrl(link.Url))
                    {
                        p.AddRun(linkLabel, r => ApplyRunStyle(r, bold, italic, strike, highlight, sub, sup, isCode: false, defaultColorHex));
                    }
                    else
                    {
                        p.AddRun($"{linkLabel} ({link.Url})", r =>
                        {
                            ApplyRunStyle(r, bold, italic, strike, highlight, sub, sup, isCode: false, "#0F6CBD");
                            r.Underline();
                        });
                    }
                    break;

                case MarkdownImageInline img:
                    string alt = MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(img.AltInlines);
                    p.AddRun($"[Image: {(string.IsNullOrWhiteSpace(alt) ? img.Url : alt)}]", r => r.Italic().Color("#64748B"));
                    break;

                case MarkdownLineBreakInline br:
                    if (br.IsHard)
                    {
                        p.AddLineBreak();
                    }
                    else
                    {
                        p.AddRun(" ", r => ApplyRunStyle(r, bold, italic, strike, highlight, sub, sup, isCode: false, defaultColorHex));
                    }
                    break;

                case MarkdownMathInline math:
                    if (!string.IsNullOrWhiteSpace(math.Latex))
                    {
                        p.AddEquation(math.Latex);
                    }
                    break;

                case MarkdownFootnoteReferenceInline fn:
                    p.AddRun(string.Create(CultureInfo.InvariantCulture, $"[{(fn.Index > 0 ? fn.Index : 1)}]"), r => r.Superscript().Color("#0F6CBD"));
                    break;
            }
        }
    }

    private static void ApplyRunStyle(
        WordRunBuilder r,
        bool bold,
        bool italic,
        bool strike,
        bool highlight,
        bool sub,
        bool sup,
        bool isCode,
        string? defaultColorHex = null)
    {
        if (bold) r.Bold();
        if (italic) r.Italic();
        if (strike) r.Strikethrough();
        if (highlight) r.Highlight(WordHighlightColor.Yellow);
        if (sup) r.Superscript();
        else if (sub) r.Subscript();
        if (isCode) r.FontFamily("Consolas", "Consolas").Color("#0F172A");
        else if (!string.IsNullOrEmpty(defaultColorHex)) r.Color(defaultColorHex);
    }

    private static void EmitMermaidDiagram(WordDocumentBuilder builder, MarkdownDiagramBlock diagram)
    {
        MermaidDiagramDocument parsed = diagram.ParsedDiagram ?? MermaidParser.Parse(diagram.SourceCode);
        string title = string.IsNullOrWhiteSpace(parsed.Title) ? $"Mermaid Diagram ({parsed.Kind})" : parsed.Title;

        if (parsed.Kind != MermaidDiagramKind.Unknown)
        {
            try
            {
                MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(parsed, MermaidLayoutOptions.Default);
                byte[] svgBytes = MermaidDirectSvgWriter.RenderStaticSvgUtf8Bytes(layout);
                builder.AddImage(svgBytes, img => img.MaxWidthInches(6.0).AltText(title).Caption(title));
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
                builder.AddCallout($"{title} (Fallback: {kind})", diagram.SourceCode, "#9D5D00", "#FFF9F0");
                return;
            }
        }

        builder.AddCallout(title, diagram.SourceCode, "#0F6CBD", "#F8FAFC");
    }

    private static void EmitList(WordDocumentBuilder builder, MarkdownListBlock list, int level)
    {
        for (int i = 0; i < list.Items.Count; i++)
        {
            MarkdownListItemBlock item = list.Items[i];
            string prefix = item.IsTask ? (item.IsChecked == true ? "[x] " : "[ ] ") : string.Empty;

            if (item.Blocks.Count == 1 && item.Blocks[0] is MarkdownParagraphBlock singlePara)
            {
                IReadOnlyList<MarkdownInline> singleInlines = singlePara.Inlines;
                Action<WordParagraphBuilder> buildSingle = p =>
                {
                    if (!string.IsNullOrEmpty(prefix)) p.AddText(prefix);
                    AppendInlines(p, singleInlines, bold: false, italic: false, strike: false, highlight: false, sub: false, sup: false);
                };
                if (list.IsOrdered) builder.AddNumberedListItem(buildSingle, level);
                else builder.AddBulletListItem(buildSingle, level);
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

            bool hasParagraphInlines = nonListBlocks.Count > 0 && nonListBlocks.TrueForAll(static b => b is MarkdownParagraphBlock);
            if (hasParagraphInlines)
            {
                Action<WordParagraphBuilder> buildRichItem = p =>
                {
                    if (!string.IsNullOrEmpty(prefix)) p.AddText(prefix);
                    for (int pb = 0; pb < nonListBlocks.Count; pb++)
                    {
                        if (pb > 0) p.AddLineBreak();
                        AppendInlines(p, ((MarkdownParagraphBlock)nonListBlocks[pb]).Inlines,
                            bold: false, italic: false, strike: false, highlight: false, sub: false, sup: false);
                    }
                };
                if (list.IsOrdered) builder.AddNumberedListItem(buildRichItem, level);
                else builder.AddBulletListItem(buildRichItem, level);
            }
            else
            {
                string text = prefix + MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText(nonListBlocks);
                if (!string.IsNullOrWhiteSpace(text) || nestedLists.Count == 0)
                {
                    if (list.IsOrdered) builder.AddNumberedList([text], level);
                    else builder.AddBulletList([text], level);
                }
            }

            for (int n = 0; n < nestedLists.Count; n++)
            {
                EmitList(builder, nestedLists[n], level + 1);
            }
        }
    }

    private static void EmitTable(WordDocumentBuilder builder, MarkdownTableBlock table)
    {
        if (table.Headers.Count == 0)
        {
            return;
        }

        static TextAlignment MapAlign(IReadOnlyList<MarkdownTableColumnAlignment> alignments, int col) =>
            col < alignments.Count
                ? alignments[col] switch
                {
                    MarkdownTableColumnAlignment.Center => TextAlignment.Center,
                    MarkdownTableColumnAlignment.Right => TextAlignment.Right,
                    _ => TextAlignment.Left
                }
                : TextAlignment.Left;

        builder.AddTable(t =>
        {
            t.AddHeaderRow(row =>
            {
                for (int c = 0; c < table.Headers.Count; c++)
                {
                    int colIdx = c;
                    IReadOnlyList<MarkdownInline> hdrInlines = table.Headers[colIdx].Inlines;
                    TextAlignment colAlign = MapAlign(table.Alignments, colIdx);
                    row.AddCell(cb => cb.Align(colAlign).AddParagraph(p =>
                    {
                        if (colAlign != TextAlignment.Left) p.Align(colAlign);
                        AppendInlines(p, hdrInlines, bold: true, italic: false, strike: false, highlight: false, sub: false, sup: false);
                    }));
                }
            });

            for (int r = 0; r < table.Rows.Count; r++)
            {
                IReadOnlyList<MarkdownTableCell> srcRow = table.Rows[r];
                t.AddRow(row =>
                {
                    for (int c = 0; c < table.Headers.Count; c++)
                    {
                        int colIdx = c;
                        TextAlignment colAlign = MapAlign(table.Alignments, colIdx);
                        if (colIdx < srcRow.Count && srcRow[colIdx].Inlines.Count > 0)
                        {
                            IReadOnlyList<MarkdownInline> cellInlines = srcRow[colIdx].Inlines;
                            row.AddCell(cb => cb.Align(colAlign).AddParagraph(p =>
                            {
                                if (colAlign != TextAlignment.Left) p.Align(colAlign);
                                AppendInlines(p, cellInlines, bold: false, italic: false, strike: false, highlight: false, sub: false, sup: false);
                            }));
                        }
                        else
                        {
                            row.AddCell(string.Empty, cb => cb.Align(colAlign));
                        }
                    }
                });
            }
        });
    }
}
