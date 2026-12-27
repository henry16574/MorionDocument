using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Morion.Document.Markdown.Workspace;
using Morion.Document.Markdown.Core.ColorCodes;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Parsing;
using Morion.Document.Markdown.Core.Rendering;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Forward;

internal static partial class MarkdownToHtmlConverter
{
    private const string DefaultColorPillCopyLabel = "Copy color code";
    private const string DefaultColorPillCopiedLabel = "Color code copied";

    private const string FluentCopySvg =
        "<svg class=\"morion-color-pill-icon morion-color-pill-icon-copy\" viewBox=\"0 0 16 16\" aria-hidden=\"true\" focusable=\"false\">" +
        "<path fill=\"currentColor\" d=\"M4 4.09V10.5A2.5 2.5 0 0 0 6.5 13h4.41c-.2.58-.76 1-1.41 1h-3A3.5 3.5 0 0 1 3 10.5v-5c0-.65.42-1.2 1-1.41ZM6.5 2h5A1.5 1.5 0 0 1 13 3.5v7a1.5 1.5 0 0 1-1.5 1.5h-5A1.5 1.5 0 0 1 5 10.5v-7A1.5 1.5 0 0 1 6.5 2Zm0 1a.5.5 0 0 0-.5.5v7c0 .28.22.5.5.5h5a.5.5 0 0 0 .5-.5v-7a.5.5 0 0 0-.5-.5h-5Z\"/>" +
        "</svg>";

    private const string FluentCheckSvg =
        "<svg class=\"morion-color-pill-icon morion-color-pill-icon-check\" viewBox=\"0 0 16 16\" aria-hidden=\"true\" focusable=\"false\">" +
        "<path fill=\"currentColor\" d=\"M13.86 3.66a.5.5 0 0 1-.02.7l-7.93 7.48a.6.6 0 0 1-.84-.02L2.4 9.1a.5.5 0 0 1 .72-.7l2.38 2.44 7.65-7.2a.5.5 0 0 1 .7.02Z\"/>" +
        "</svg>";

    private static readonly SearchValues<char> ColorTriggerChars = SearchValues.Create("#(");
    private static readonly SearchValues<char> HtmlSpecialChars = SearchValues.Create("&<>\"'");

    [GeneratedRegex(
        @"(?<![A-Za-z0-9_&#])#(?:[0-9A-Fa-f]{8}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{3})(?![0-9A-Za-z_])|(?<![A-Za-z0-9_-])(?:rgba?|hsla?)\(\s*[^()]{3,64}\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ColorTokenCandidateRegex();

    private readonly struct FootnoteIndexComparer : IComparer<(string Label, int Index)>
    {
        public int Compare((string Label, int Index) x, (string Label, int Index) y) =>
            x.Index.CompareTo(y.Index);
    }

    private static void RenderDocumentBody(MarkdownDocument document, bool enableColorPills, HtmlRenderScratch scratch)
    {
        RenderBlocks(
            document.Blocks,
            enableColorPills,
            scratch.Builder,
            scratch.ReferencedFootnotes,
            scratch.SeenFootnotes,
            compactSingleParagraph: false);

        if (scratch.ReferencedFootnotes.Count > 0 && document.FootnoteDefinitions.Count > 0)
        {
            RenderFootnotesSection(document, enableColorPills, scratch);
        }
    }

    private static void RenderBlocks(
        IReadOnlyList<MarkdownBlock> blocks,
        bool enableColorPills,
        StringBuilder sb,
        List<(string Label, int Index)> referencedFootnotes,
        HashSet<string> seenFootnotes,
        bool compactSingleParagraph)
    {
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case MarkdownHeadingBlock heading:
                {
                    string tag = heading.Level switch
                    {
                        1 => "h1",
                        2 => "h2",
                        3 => "h3",
                        4 => "h4",
                        5 => "h5",
                        _ => "h6"
                    };
                    sb.Append('<').Append(tag).Append('>');
                    RenderInlines(heading.Inlines, enableColorPills, insideLink: false, sb, referencedFootnotes, seenFootnotes);
                    sb.Append("</").Append(tag).Append(">\n");
                    break;
                }

                case MarkdownParagraphBlock paragraph:
                    if (compactSingleParagraph)
                    {
                        RenderInlines(paragraph.Inlines, enableColorPills, insideLink: false, sb, referencedFootnotes, seenFootnotes);
                    }
                    else
                    {
                        sb.Append("<p>");
                        RenderInlines(paragraph.Inlines, enableColorPills, insideLink: false, sb, referencedFootnotes, seenFootnotes);
                        sb.Append("</p>\n");
                    }
                    break;

                case MarkdownThematicBreakBlock:
                    sb.Append("<hr />\n");
                    break;

                case MarkdownFencedCodeBlock fenced:
                    sb.Append("<pre");
                    if (fenced.StartLineNumber > 1)
                    {
                        sb.Append(" data-startline=\"");
                        AppendInt32(sb, fenced.StartLineNumber);
                        sb.Append('"');
                    }

                    sb.Append("><code");
                    if (!string.IsNullOrWhiteSpace(fenced.Language))
                    {
                        sb.Append(" class=\"language-");
                        AppendHtmlEncoded(sb, fenced.Language.AsSpan());
                        sb.Append('"');
                    }

                    sb.Append('>');
                    AppendHtmlEncoded(sb, fenced.Code.AsSpan());
                    sb.Append("</code></pre>\n");
                    break;

                case MarkdownIndentedCodeBlock indented:
                    sb.Append("<pre><code>");
                    AppendHtmlEncoded(sb, indented.Code.AsSpan());
                    sb.Append("</code></pre>\n");
                    break;

                case MarkdownDiagramBlock diagram:
                {
                    MermaidDiagramDocument parsed = diagram.ParsedDiagram ?? MermaidParser.Parse(diagram.SourceCode);
                    MermaidDirectSvgWriter.AppendCardHtml(sb, parsed);
                    sb.Append('\n');
                    break;
                }

                case MarkdownMathBlock math:
                    sb.Append("<div class=\"morion-math-block\" data-math-display=\"block\">");
                    AppendHtmlEncoded(sb, math.Latex.AsSpan());
                    sb.Append("</div>\n");
                    break;

                case MarkdownQuoteBlock quote:
                    sb.Append("<blockquote>\n");
                    RenderBlocks(quote.Blocks, enableColorPills, sb, referencedFootnotes, seenFootnotes, compactSingleParagraph: false);
                    sb.Append("</blockquote>\n");
                    break;

                case MarkdownAlertBlock alert:
                {
                    (string cssKind, string title) = alert.Kind switch
                    {
                        MarkdownAlertKind.Tip => ("tip", "Tip"),
                        MarkdownAlertKind.Important => ("important", "Important"),
                        MarkdownAlertKind.Warning => ("warning", "Warning"),
                        MarkdownAlertKind.Caution => ("caution", "Caution"),
                        _ => ("note", "Note")
                    };
                    sb.Append("<div class=\"markdown-alert markdown-alert-").Append(cssKind).Append("\">\n");
                    sb.Append("<p class=\"markdown-alert-title\">").Append(title).Append("</p>\n");
                    RenderBlocks(alert.Blocks, enableColorPills, sb, referencedFootnotes, seenFootnotes, compactSingleParagraph: false);
                    sb.Append("</div>\n");
                    break;
                }

                case MarkdownListBlock list:
                    RenderListBlock(list, enableColorPills, sb, referencedFootnotes, seenFootnotes);
                    break;

                case MarkdownTableBlock table:
                    RenderTableBlock(table, enableColorPills, sb, referencedFootnotes, seenFootnotes);
                    break;

                case MarkdownDefinitionListBlock defList:
                    RenderDefinitionListBlock(defList, enableColorPills, sb, referencedFootnotes, seenFootnotes);
                    break;

                case MarkdownHtmlBlock htmlBlock:
                    AppendHtmlEncoded(sb, htmlBlock.RawHtml.AsSpan());
                    sb.Append('\n');
                    break;
            }
        }
    }

    private static void RenderListBlock(
        MarkdownListBlock list,
        bool enableColorPills,
        StringBuilder sb,
        List<(string Label, int Index)> referencedFootnotes,
        HashSet<string> seenFootnotes)
    {
        string listTag = list.IsOrdered ? "ol" : "ul";
        sb.Append('<').Append(listTag);
        if (list.IsOrdered && list.StartNumber != 1)
        {
            sb.Append(" start=\"");
            AppendInt32(sb, list.StartNumber);
            sb.Append('"');
        }

        sb.Append(">\n");

        for (int i = 0; i < list.Items.Count; i++)
        {
            MarkdownListItemBlock item = list.Items[i];
            sb.Append(item.IsTask ? "<li class=\"task-list-item\">" : "<li>");
            if (item.IsTask)
            {
                sb.Append(item.IsChecked == true
                    ? "<input type=\"checkbox\" disabled=\"disabled\" checked=\"checked\" /> "
                    : "<input type=\"checkbox\" disabled=\"disabled\" /> ");
            }

            bool compact = !list.IsLoose && item.Blocks.Count == 1 && item.Blocks[0] is MarkdownParagraphBlock;
            if (!compact && item.Blocks.Count > 0)
            {
                sb.Append('\n');
            }

            RenderBlocks(item.Blocks, enableColorPills, sb, referencedFootnotes, seenFootnotes, compact);
            sb.Append("</li>\n");
        }

        sb.Append("</").Append(listTag).Append(">\n");
    }

    private static void RenderTableBlock(
        MarkdownTableBlock table,
        bool enableColorPills,
        StringBuilder sb,
        List<(string Label, int Index)> referencedFootnotes,
        HashSet<string> seenFootnotes)
    {
        sb.Append("<table>\n<thead>\n<tr>\n");
        for (int c = 0; c < table.Headers.Count; c++)
        {
            MarkdownTableColumnAlignment align = c < table.Alignments.Count
                ? table.Alignments[c]
                : MarkdownTableColumnAlignment.None;

            sb.Append("<th").Append(GetAlignmentAttribute(align)).Append('>');
            RenderInlines(table.Headers[c].Inlines, enableColorPills, insideLink: false, sb, referencedFootnotes, seenFootnotes);
            sb.Append("</th>\n");
        }

        sb.Append("</tr>\n</thead>\n");

        if (table.Rows.Count > 0)
        {
            sb.Append("<tbody>\n");
            for (int r = 0; r < table.Rows.Count; r++)
            {
                sb.Append("<tr>\n");
                IReadOnlyList<MarkdownTableCell> row = table.Rows[r];
                for (int c = 0; c < table.Headers.Count; c++)
                {
                    MarkdownTableColumnAlignment align = c < table.Alignments.Count
                        ? table.Alignments[c]
                        : MarkdownTableColumnAlignment.None;

                    sb.Append("<td").Append(GetAlignmentAttribute(align)).Append('>');
                    if (c < row.Count)
                    {
                        RenderInlines(row[c].Inlines, enableColorPills, insideLink: false, sb, referencedFootnotes, seenFootnotes);
                    }

                    sb.Append("</td>\n");
                }

                sb.Append("</tr>\n");
            }

            sb.Append("</tbody>\n");
        }

        sb.Append("</table>\n");
    }

    private static string GetAlignmentAttribute(MarkdownTableColumnAlignment alignment) =>
        alignment switch
        {
            MarkdownTableColumnAlignment.Left => " style=\"text-align:left;\"",
            MarkdownTableColumnAlignment.Center => " style=\"text-align:center;\"",
            MarkdownTableColumnAlignment.Right => " style=\"text-align:right;\"",
            _ => string.Empty
        };

    private static void RenderDefinitionListBlock(
        MarkdownDefinitionListBlock defList,
        bool enableColorPills,
        StringBuilder sb,
        List<(string Label, int Index)> referencedFootnotes,
        HashSet<string> seenFootnotes)
    {
        sb.Append("<dl>\n");
        for (int i = 0; i < defList.Items.Count; i++)
        {
            MarkdownDefinitionItem item = defList.Items[i];
            sb.Append("<dt>");
            RenderInlines(item.Term, enableColorPills, insideLink: false, sb, referencedFootnotes, seenFootnotes);
            sb.Append("</dt>\n");

            for (int d = 0; d < item.Definitions.Count; d++)
            {
                IReadOnlyList<MarkdownBlock> defBlocks = item.Definitions[d];
                bool compact = defBlocks.Count == 1 && defBlocks[0] is MarkdownParagraphBlock;
                sb.Append("<dd>");
                if (!compact && defBlocks.Count > 0)
                {
                    sb.Append('\n');
                }

                RenderBlocks(defBlocks, enableColorPills, sb, referencedFootnotes, seenFootnotes, compact);
                sb.Append("</dd>\n");
            }
        }

        sb.Append("</dl>\n");
    }

    private static void RenderFootnotesSection(MarkdownDocument document, bool enableColorPills, HtmlRenderScratch scratch)
    {
        List<(string Label, int Index)> referencedFootnotes = scratch.ReferencedFootnotes;
        referencedFootnotes.Sort(default(FootnoteIndexComparer));

        StringBuilder sb = scratch.Builder;
        sb.Append("<section class=\"footnotes\">\n<hr />\n<ol>\n");

        for (int i = 0; i < referencedFootnotes.Count; i++)
        {
            string label = referencedFootnotes[i].Label;
            if (!document.FootnoteDefinitions.TryGetValue(label, out MarkdownFootnoteDefinition? def))
            {
                continue;
            }

            sb.Append("<li id=\"fn-");
            AppendHtmlEncoded(sb, label.AsSpan());
            sb.Append("\">\n");
            RenderBlocks(def.Blocks, enableColorPills, sb, referencedFootnotes, scratch.SeenFootnotes, compactSingleParagraph: false);
            sb.Append("<p><a href=\"#fnref-");
            AppendHtmlEncoded(sb, label.AsSpan());
            sb.Append("\" class=\"footnote-backref\">&#8617;</a></p>\n</li>\n");
        }

        sb.Append("</ol>\n</section>\n");
    }

    private static void RenderInlines(
        IReadOnlyList<MarkdownInline> inlines,
        bool enableColorPills,
        bool insideLink,
        StringBuilder sb,
        List<(string Label, int Index)> referencedFootnotes,
        HashSet<string> seenFootnotes)
    {
        for (int i = 0; i < inlines.Count; i++)
        {
            switch (inlines[i])
            {
                case MarkdownTextInline text:
                    if (enableColorPills && !insideLink && MayContainColorCandidate(text.Text.AsSpan()))
                    {
                        AppendTextWithColorPills(sb, text.Text.AsSpan());
                    }
                    else
                    {
                        AppendHtmlEncoded(sb, text.Text.AsSpan());
                    }
                    break;

                case MarkdownCodeInline code:
                {
                    ReadOnlySpan<char> codeSpan = code.Code.AsSpan();
                    if (enableColorPills && !insideLink &&
                        codeSpan.Length is >= 4 and <= 96 &&
                        MayContainColorCandidate(codeSpan))
                    {
                        ReadOnlySpan<char> trimmedCode = codeSpan.Trim();
                        if (MarkdownColorCodeEngine.TryParseExact(trimmedCode, out ColorCodeMatch parsedColor, allowExtendedHueUnits: false))
                        {
                            AppendColorPillHtml(sb, trimmedCode, in parsedColor);
                            break;
                        }
                    }

                    sb.Append("<code>");
                    AppendHtmlEncoded(sb, codeSpan);
                    sb.Append("</code>");
                    break;
                }

                case MarkdownEmphasisInline emphasis:
                {
                    string emTag = emphasis.Kind switch
                    {
                        MarkdownEmphasisKind.Strong => "strong",
                        MarkdownEmphasisKind.Strikethrough => "del",
                        MarkdownEmphasisKind.Subscript => "sub",
                        MarkdownEmphasisKind.Superscript => "sup",
                        MarkdownEmphasisKind.Highlight => "mark",
                        _ => "em"
                    };
                    sb.Append('<').Append(emTag).Append('>');
                    RenderInlines(emphasis.Children, enableColorPills, insideLink, sb, referencedFootnotes, seenFootnotes);
                    sb.Append("</").Append(emTag).Append('>');
                    break;
                }

                case MarkdownLinkInline link:
                    if (MarkdownHtmlRenderer.IsDangerousUrl(link.Url))
                    {
                        sb.Append("<span class=\"morion-blocked-link\">");
                        RenderInlines(link.Children, enableColorPills, insideLink: true, sb, referencedFootnotes, seenFootnotes);
                        sb.Append("</span>");
                    }
                    else
                    {
                        sb.Append("<a href=\"");
                        AppendHtmlEncoded(sb, link.Url.AsSpan());
                        sb.Append('"');
                        if (!string.IsNullOrEmpty(link.Title))
                        {
                            sb.Append(" title=\"");
                            AppendHtmlEncoded(sb, link.Title.AsSpan());
                            sb.Append('"');
                        }

                        sb.Append('>');
                        RenderInlines(link.Children, enableColorPills, insideLink: true, sb, referencedFootnotes, seenFootnotes);
                        sb.Append("</a>");
                    }
                    break;

                case MarkdownImageInline image:
                {
                    string altText = MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(image.AltInlines);
                    if (MarkdownHtmlRenderer.IsDangerousUrl(image.Url))
                    {
                        sb.Append("<span class=\"morion-blocked-image\">");
                        AppendHtmlEncoded(sb, altText.AsSpan());
                        sb.Append("</span>");
                    }
                    else
                    {
                        sb.Append("<img src=\"");
                        AppendHtmlEncoded(sb, image.Url.AsSpan());
                        sb.Append("\" alt=\"");
                        AppendHtmlEncoded(sb, altText.AsSpan());
                        sb.Append('"');
                        if (!string.IsNullOrEmpty(image.Title))
                        {
                            sb.Append(" title=\"");
                            AppendHtmlEncoded(sb, image.Title.AsSpan());
                            sb.Append('"');
                        }

                        sb.Append(" />");
                    }
                    break;
                }

                case MarkdownLineBreakInline lineBreak:
                    sb.Append(lineBreak.IsHard ? "<br />\n" : "\n");
                    break;

                case MarkdownHtmlInline htmlInline:
                    AppendHtmlEncoded(sb, htmlInline.RawHtml.AsSpan());
                    break;

                case MarkdownFootnoteReferenceInline footnoteRef:
                {
                    int displayIndex = footnoteRef.Index > 0 ? footnoteRef.Index : referencedFootnotes.Count + 1;
                    if (seenFootnotes.Add(footnoteRef.Label))
                    {
                        referencedFootnotes.Add((footnoteRef.Label, displayIndex));
                    }

                    sb.Append("<sup class=\"footnote-ref\"><a id=\"fnref-");
                    AppendHtmlEncoded(sb, footnoteRef.Label.AsSpan());
                    sb.Append("\" href=\"#fn-");
                    AppendHtmlEncoded(sb, footnoteRef.Label.AsSpan());
                    sb.Append("\">[");
                    AppendInt32(sb, displayIndex);
                    sb.Append("]</a></sup>");
                    break;
                }

                case MarkdownMathInline mathInline:
                    sb.Append("<span class=\"morion-math-inline\" data-math-display=\"inline\">");
                    AppendHtmlEncoded(sb, mathInline.Latex.AsSpan());
                    sb.Append("</span>");
                    break;
            }
        }
    }

    private static bool MayContainColorCandidate(ReadOnlySpan<char> span)
    {
        if (span.Length < 4)
        {
            return false;
        }

        int offset = 0;
        while (offset < span.Length)
        {
            int rel = span[offset..].IndexOfAny(ColorTriggerChars);
            if (rel < 0)
            {
                return false;
            }

            int idx = offset + rel;
            if (span[idx] == '#')
            {
                if (span.Length - idx >= 4)
                {
                    return true;
                }

                return false;
            }

            // '(' candidate: must be preceded by rgb/rgba/hsl/hsla (last char b, a, or l).
            if (idx >= 3 && (span[idx - 1] | 0x20) is 'b' or 'a' or 'l')
            {
                return true;
            }

            offset = idx + 1;
        }

        return false;
    }

    private static void AppendTextWithColorPills(StringBuilder sb, ReadOnlySpan<char> text)
    {
        int lastCopiedIndex = 0;

        foreach (ValueMatch match in ColorTokenCandidateRegex().EnumerateMatches(text))
        {
            ReadOnlySpan<char> candidate = text.Slice(match.Index, match.Length);
            if (candidate[0] == '#' && IsInsideUrlFragment(text, match.Index))
            {
                continue;
            }

            if (!MarkdownColorCodeEngine.TryParseExact(candidate, out ColorCodeMatch parsedColor, allowExtendedHueUnits: false))
            {
                continue;
            }

            if (match.Index > lastCopiedIndex)
            {
                AppendHtmlEncoded(sb, text.Slice(lastCopiedIndex, match.Index - lastCopiedIndex));
            }

            AppendColorPillHtml(sb, candidate, in parsedColor);
            lastCopiedIndex = match.Index + match.Length;
        }

        if (lastCopiedIndex < text.Length)
        {
            AppendHtmlEncoded(sb, text[lastCopiedIndex..]);
        }
    }

    private static void AppendColorPillHtml(StringBuilder sb, ReadOnlySpan<char> rawColorCode, in ColorCodeMatch parsedColor)
    {
        sb.Append("<span class=\"morion-color-pill\"><span class=\"morion-color-pill-swatch\" aria-hidden=\"true\"><span class=\"morion-color-pill-swatch-fill\" style=\"background-color:");
        AppendCssColorValue(sb, in parsedColor);
        sb.Append(";\"></span></span><span class=\"morion-color-pill-code\">");
        AppendHtmlEncoded(sb, rawColorCode);
        sb.Append("</span><button type=\"button\" class=\"morion-color-pill-copy\" data-color-copy=\"");
        AppendHtmlEncoded(sb, rawColorCode);
        sb.Append("\" data-label-copy=\"").Append(DefaultColorPillCopyLabel)
          .Append("\" data-label-copied=\"").Append(DefaultColorPillCopiedLabel)
          .Append("\" title=\"").Append(DefaultColorPillCopyLabel)
          .Append("\" aria-label=\"").Append(DefaultColorPillCopyLabel)
          .Append("\">")
          .Append(FluentCopySvg)
          .Append(FluentCheckSvg)
          .Append("</button></span>");
    }

    private static void AppendCssColorValue(StringBuilder sb, in ColorCodeMatch color)
    {
        if (color.A == byte.MaxValue)
        {
            sb.Append("rgb(");
            AppendInt32(sb, color.R);
            sb.Append(", ");
            AppendInt32(sb, color.G);
            sb.Append(", ");
            AppendInt32(sb, color.B);
            sb.Append(')');
            return;
        }

        double alpha = Math.Round(color.A / 255.0, 3, MidpointRounding.AwayFromZero);
        sb.Append("rgba(");
        AppendInt32(sb, color.R);
        sb.Append(", ");
        AppendInt32(sb, color.G);
        sb.Append(", ");
        AppendInt32(sb, color.B);
        sb.Append(", ");
        Span<char> buf = stackalloc char[16];
        if (alpha.TryFormat(buf, out int written, "0.###", CultureInfo.InvariantCulture))
        {
            sb.Append(buf[..written]);
        }
        else
        {
            sb.Append(alpha.ToString("0.###", CultureInfo.InvariantCulture));
        }

        sb.Append(')');
    }

    private static bool IsInsideUrlFragment(ReadOnlySpan<char> text, int hashIndex)
    {
        int tokenStart = hashIndex;
        while (tokenStart > 0)
        {
            char c = text[tokenStart - 1];
            if (char.IsWhiteSpace(c)
                || c is '(' or ')' or '[' or ']' or '{' or '}' or '<' or '>' or '"' or '\'' or ',' or ';' or '`'
                || c is '（' or '）' or '「' or '」' or '【' or '】' or '、' or '。' or '，' or '；')
            {
                break;
            }

            tokenStart--;
        }

        if (tokenStart == hashIndex)
        {
            return false;
        }

        ReadOnlySpan<char> prefix = text.Slice(tokenStart, hashIndex - tokenStart);
        if (prefix.Contains("://", StringComparison.Ordinal) ||
            prefix.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return prefix[^1] == '/' && (prefix[0] == '/' || prefix.Contains('.'));
    }

    private static void AppendInt32(StringBuilder sb, int value)
    {
        Span<char> buf = stackalloc char[16];
        if (value.TryFormat(buf, out int written, default, CultureInfo.InvariantCulture))
        {
            sb.Append(buf[..written]);
        }
        else
        {
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
        }
    }

    internal static void AppendHtmlEncoded(StringBuilder sb, ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return;
        }

        if (Ascii.IsValid(value))
        {
            int firstSpecial = value.IndexOfAny(HtmlSpecialChars);
            if (firstSpecial < 0)
            {
                sb.Append(value);
                return;
            }

            AppendHtmlEncodedAsciiSlow(sb, value, firstSpecial);
            return;
        }

        AppendHtmlEncodedUnicodeSlow(sb, value);
    }

    private static void AppendHtmlEncodedAsciiSlow(StringBuilder sb, ReadOnlySpan<char> value, int specialIdx)
    {
        int offset = 0;
        while (true)
        {
            if (specialIdx > 0)
            {
                sb.Append(value.Slice(offset, specialIdx));
            }

            int hitPos = offset + specialIdx;
            sb.Append(value[hitPos] switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                _ => "&#39;"
            });

            offset = hitPos + 1;
            if (offset >= value.Length)
            {
                return;
            }

            specialIdx = value[offset..].IndexOfAny(HtmlSpecialChars);
            if (specialIdx < 0)
            {
                sb.Append(value[offset..]);
                return;
            }
        }
    }

    private static void AppendHtmlEncodedUnicodeSlow(StringBuilder sb, ReadOnlySpan<char> value)
    {
        int segmentStart = 0;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            string? entity = c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&#39;",
                _ => null
            };

            if (entity is not null)
            {
                if (i > segmentStart)
                {
                    sb.Append(value.Slice(segmentStart, i - segmentStart));
                }

                sb.Append(entity);
                segmentStart = i + 1;
            }
            else if (c is >= '\u00A0' and <= '\u00FF')
            {
                if (i > segmentStart)
                {
                    sb.Append(value.Slice(segmentStart, i - segmentStart));
                }

                MermaidDirectSvgWriter.AppendNumericCharEntity(sb, c);
                segmentStart = i + 1;
            }
            else if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                if (i > segmentStart)
                {
                    sb.Append(value.Slice(segmentStart, i - segmentStart));
                }

                MermaidDirectSvgWriter.AppendNumericCharEntity(sb, char.ConvertToUtf32(c, value[i + 1]));
                i++;
                segmentStart = i + 1;
            }
        }

        if (segmentStart < value.Length)
        {
            sb.Append(value[segmentStart..]);
        }
    }
}
