using System.Globalization;
using System.Net;
using System.Text;
using Morion.Document.Markdown.Core.ColorCodes;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Parsing;
using Morion.Document.Markdown.Core.Mermaid.Rendering;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Rendering;

/// <summary>
/// 純 .NET 10 BCL、無外部相依與具 XSS 防護之 Markdown AST 至 HTML5／純文字算繪器。
/// </summary>
public static class MarkdownHtmlRenderer
{
    /// <summary>
    /// 將已解析之 <see cref="MarkdownDocument"/> 算繪為安全 HTML5 字串。
    /// </summary>
    /// <param name="document">已解析之 Markdown AST 文件。</param>
    /// <param name="options">HTML 安全算繪組態；未指定時採用 <see cref="MarkdownHtmlRenderOptions.Default"/>。</param>
    /// <returns>算繪完成之 HTML5 字串。</returns>
    /// <exception cref="ArgumentNullException">當 <paramref name="document"/> 為 <see langword="null"/> 時擲出。</exception>
    /// <exception cref="ArgumentException">當 <paramref name="options"/> 未通過語義契約驗證時擲出。</exception>
    public static string RenderHtml(MarkdownDocument document, MarkdownHtmlRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        options ??= MarkdownHtmlRenderOptions.Default;
        if (!options.IsValidSemanticContract(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }

        var sb = new StringBuilder(512);
        var referencedFootnotes = new List<(string Label, int Index)>();
        var seenFootnotes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        RenderBlocks(document.Blocks, options, sb, referencedFootnotes, seenFootnotes, compactSingleParagraph: false);

        if (referencedFootnotes.Count > 0 && document.FootnoteDefinitions.Count > 0)
        {
            RenderFootnotesSection(document, referencedFootnotes, options, sb, seenFootnotes);
        }

        string html = sb.ToString();
        if (options.EnableColorPills)
        {
            html = MarkdownColorPillHtmlRenderer.Enhance(
                html,
                options.ColorPillCopyLabel,
                options.ColorPillCopiedLabel);
        }

        return html;
    }

    /// <summary>
    /// 從已解析之 <see cref="MarkdownDocument"/> 擷取可讀純文字內容（去除 Markdown 標記與不安全 HTML）。
    /// </summary>
    /// <param name="document">已解析之 Markdown AST 文件。</param>
    /// <returns>純文字內容字串。</returns>
    /// <exception cref="ArgumentNullException">當 <paramref name="document"/> 為 <see langword="null"/> 時擲出。</exception>
    public static string ToPlainText(MarkdownDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var sb = new StringBuilder(256);
        AppendPlainTextBlocks(document.Blocks, sb);
        return sb.ToString().Trim();
    }

    /// <summary>
    /// 判斷目標 URL 是否包含危險或混淆之不安全協定（如 <c>javascript:</c>、<c>vbscript:</c>、<c>data:text/html</c>、<c>data:image/svg+xml</c>）。
    /// </summary>
    /// <param name="url">待檢查之目標連結位址。</param>
    /// <returns>若屬於危險協定則回傳 <see langword="true"/>；否則回傳 <see langword="false"/>。</returns>
    public static bool IsDangerousUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        string decoded = DecodeUrlEntitiesForSecurityCheck(url);
        string normalized = NormalizeUrlForSchemeCheck(decoded);
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        if (normalized.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("vbscript:", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("livescript:", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("jscript:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (normalized.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return !IsSafeRasterDataUrl(normalized);
        }

        return false;
    }

    private static bool IsSafeRasterDataUrl(string normalized)
    {
        ReadOnlySpan<char> afterScheme = normalized.AsSpan(5);
        return HasSafeRasterMediaType(afterScheme, "image/png")
            || HasSafeRasterMediaType(afterScheme, "image/jpeg")
            || HasSafeRasterMediaType(afterScheme, "image/jpg")
            || HasSafeRasterMediaType(afterScheme, "image/gif")
            || HasSafeRasterMediaType(afterScheme, "image/webp")
            || HasSafeRasterMediaType(afterScheme, "image/bmp")
            || HasSafeRasterMediaType(afterScheme, "image/avif");
    }

    private static bool HasSafeRasterMediaType(ReadOnlySpan<char> span, ReadOnlySpan<char> mime) =>
        span.Length > mime.Length
        && span.StartsWith(mime, StringComparison.OrdinalIgnoreCase)
        && span[mime.Length] is ',' or ';';

    private static string DecodeUrlEntitiesForSecurityCheck(string url)
    {
        string current = url;
        for (int pass = 0; pass < 2 && current.Contains('&'); pass++)
        {
            string next = DecodeNumericEntitiesIncludingSemicolonless(WebUtility.HtmlDecode(current));
            if (string.Equals(next, current, StringComparison.Ordinal))
            {
                break;
            }

            current = next;
        }

        return current;
    }

    private static string DecodeNumericEntitiesIncludingSemicolonless(string input)
    {
        if (!input.Contains("&#", StringComparison.Ordinal))
        {
            return input;
        }

        var sb = new StringBuilder(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            if (input[i] == '&' && i + 2 < input.Length && input[i + 1] == '#')
            {
                int pos = i + 2;
                bool isHex = pos < input.Length && input[pos] is 'x' or 'X';
                if (isHex) pos++;

                int value = 0;
                int digits = 0;
                while (pos < input.Length)
                {
                    char ch = input[pos];
                    int d = isHex
                        ? (ch is >= '0' and <= '9' ? ch - '0' : ch is >= 'a' and <= 'f' ? ch - 'a' + 10 : ch is >= 'A' and <= 'F' ? ch - 'A' + 10 : -1)
                        : (ch is >= '0' and <= '9' ? ch - '0' : -1);
                    if (d < 0)
                    {
                        break;
                    }

                    if (value < 0x110000)
                    {
                        value = (value * (isHex ? 16 : 10)) + d;
                    }

                    digits++;
                    pos++;
                }

                if (digits > 0)
                {
                    if (pos < input.Length && input[pos] == ';')
                    {
                        pos++;
                    }

                    if (value > 0 && Rune.TryCreate(value, out Rune rune))
                    {
                        sb.Append(rune.ToString());
                    }

                    i = pos - 1;
                    continue;
                }
            }

            sb.Append(input[i]);
        }

        return sb.ToString();
    }

    private static string NormalizeUrlForSchemeCheck(string input)
    {
        var sb = new StringBuilder(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c <= 0x20 || c == 0x7F || char.IsControl(c) || char.IsWhiteSpace(c)
                || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format)
            {
                continue;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    private static void RenderBlocks(
        IReadOnlyList<MarkdownBlock> blocks,
        MarkdownHtmlRenderOptions options,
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
                    RenderInlines(heading.Inlines, options, sb, referencedFootnotes, seenFootnotes);
                    sb.Append("</").Append(tag).Append(">\n");
                    break;

                case MarkdownParagraphBlock paragraph:
                    if (compactSingleParagraph)
                    {
                        RenderInlines(paragraph.Inlines, options, sb, referencedFootnotes, seenFootnotes);
                    }
                    else
                    {
                        sb.Append("<p>");
                        RenderInlines(paragraph.Inlines, options, sb, referencedFootnotes, seenFootnotes);
                        sb.Append("</p>\n");
                    }

                    break;

                case MarkdownThematicBreakBlock:
                    sb.Append("<hr />\n");
                    break;

                case MarkdownFencedCodeBlock fenced:
                    RenderFencedCodeBlock(fenced, sb);
                    break;

                case MarkdownIndentedCodeBlock indented:
                    sb.Append("<pre><code>").Append(WebUtility.HtmlEncode(indented.Code)).Append("</code></pre>\n");
                    break;

                case MarkdownDiagramBlock diagram:
                    RenderDiagramBlock(diagram, options, sb);
                    break;

                case MarkdownMathBlock math:
                    sb.Append("<div class=\"morion-math-block\" data-math-display=\"block\">")
                      .Append(WebUtility.HtmlEncode(math.Latex))
                      .Append("</div>\n");
                    break;

                case MarkdownQuoteBlock quote:
                    sb.Append("<blockquote>\n");
                    RenderBlocks(quote.Blocks, options, sb, referencedFootnotes, seenFootnotes, compactSingleParagraph: false);
                    sb.Append("</blockquote>\n");
                    break;

                case MarkdownAlertBlock alert:
                    RenderAlertBlock(alert, options, sb, referencedFootnotes, seenFootnotes);
                    break;

                case MarkdownListBlock list:
                    RenderListBlock(list, options, sb, referencedFootnotes, seenFootnotes);
                    break;

                case MarkdownTableBlock table:
                    RenderTableBlock(table, options, sb, referencedFootnotes, seenFootnotes);
                    break;

                case MarkdownDefinitionListBlock defList:
                    RenderDefinitionListBlock(defList, options, sb, referencedFootnotes, seenFootnotes);
                    break;

                case MarkdownHtmlBlock htmlBlock:
                    if (options.DisableRawHtml)
                    {
                        sb.Append(WebUtility.HtmlEncode(htmlBlock.RawHtml)).Append('\n');
                    }
                    else
                    {
                        sb.Append(htmlBlock.RawHtml).Append('\n');
                    }

                    break;
            }
        }
    }

    private static void RenderFencedCodeBlock(MarkdownFencedCodeBlock fenced, StringBuilder sb)
    {
        sb.Append("<pre");
        if (fenced.StartLineNumber > 1)
        {
            sb.Append(CultureInfo.InvariantCulture, $" data-startline=\"{fenced.StartLineNumber}\"");
        }

        sb.Append("><code");
        if (!string.IsNullOrWhiteSpace(fenced.Language))
        {
            sb.Append(" class=\"language-").Append(WebUtility.HtmlEncode(fenced.Language)).Append('"');
        }

        sb.Append('>').Append(WebUtility.HtmlEncode(fenced.Code)).Append("</code></pre>\n");
    }

    private static void RenderDiagramBlock(
        MarkdownDiagramBlock diagram,
        MarkdownHtmlRenderOptions options,
        StringBuilder sb)
    {
        if (options.RenderMermaidAsSvg)
        {
            MermaidDiagramDocument parsed = diagram.ParsedDiagram ?? MermaidParser.Parse(diagram.SourceCode);
            string cardHtml = MermaidSvgRenderer.RenderCardHtml(parsed, options.MermaidLayout);
            sb.Append(cardHtml).Append('\n');
            return;
        }

        string lang = string.IsNullOrWhiteSpace(diagram.Language) ? "mermaid" : diagram.Language;
        sb.Append("<pre><code class=\"language-")
          .Append(WebUtility.HtmlEncode(lang))
          .Append("\">")
          .Append(WebUtility.HtmlEncode(diagram.SourceCode))
          .Append("</code></pre>\n");
    }

    private static void RenderAlertBlock(
        MarkdownAlertBlock alert,
        MarkdownHtmlRenderOptions options,
        StringBuilder sb,
        List<(string Label, int Index)> referencedFootnotes,
        HashSet<string> seenFootnotes)
    {
        (string cssKind, string title) = alert.Kind switch
        {
            MarkdownAlertKind.Note => ("note", "Note"),
            MarkdownAlertKind.Tip => ("tip", "Tip"),
            MarkdownAlertKind.Important => ("important", "Important"),
            MarkdownAlertKind.Warning => ("warning", "Warning"),
            MarkdownAlertKind.Caution => ("caution", "Caution"),
            _ => ("note", "Note")
        };

        sb.Append("<div class=\"markdown-alert markdown-alert-").Append(cssKind).Append("\">\n");
        sb.Append("<p class=\"markdown-alert-title\">").Append(title).Append("</p>\n");
        RenderBlocks(alert.Blocks, options, sb, referencedFootnotes, seenFootnotes, compactSingleParagraph: false);
        sb.Append("</div>\n");
    }

    private static void RenderListBlock(
        MarkdownListBlock list,
        MarkdownHtmlRenderOptions options,
        StringBuilder sb,
        List<(string Label, int Index)> referencedFootnotes,
        HashSet<string> seenFootnotes)
    {
        string listTag = list.IsOrdered ? "ol" : "ul";
        sb.Append('<').Append(listTag);
        if (list.IsOrdered && list.StartNumber != 1)
        {
            sb.Append(CultureInfo.InvariantCulture, $" start=\"{list.StartNumber}\"");
        }

        sb.Append(">\n");

        for (int i = 0; i < list.Items.Count; i++)
        {
            MarkdownListItemBlock item = list.Items[i];
            sb.Append(item.IsTask ? "<li class=\"task-list-item\">" : "<li>");
            if (item.IsTask)
            {
                sb.Append("<input type=\"checkbox\" disabled=\"disabled\"");
                if (item.IsChecked == true)
                {
                    sb.Append(" checked=\"checked\"");
                }

                sb.Append(" /> ");
            }

            bool compact = !list.IsLoose && item.Blocks.Count == 1 && item.Blocks[0] is MarkdownParagraphBlock;
            if (!compact && item.Blocks.Count > 0)
            {
                sb.Append('\n');
            }

            RenderBlocks(item.Blocks, options, sb, referencedFootnotes, seenFootnotes, compact);
            sb.Append("</li>\n");
        }

        sb.Append("</").Append(listTag).Append(">\n");
    }

    private static void RenderTableBlock(
        MarkdownTableBlock table,
        MarkdownHtmlRenderOptions options,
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
            RenderInlines(table.Headers[c].Inlines, options, sb, referencedFootnotes, seenFootnotes);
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
                        RenderInlines(row[c].Inlines, options, sb, referencedFootnotes, seenFootnotes);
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
        MarkdownHtmlRenderOptions options,
        StringBuilder sb,
        List<(string Label, int Index)> referencedFootnotes,
        HashSet<string> seenFootnotes)
    {
        sb.Append("<dl>\n");
        for (int i = 0; i < defList.Items.Count; i++)
        {
            MarkdownDefinitionItem item = defList.Items[i];
            sb.Append("<dt>");
            RenderInlines(item.Term, options, sb, referencedFootnotes, seenFootnotes);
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

                RenderBlocks(defBlocks, options, sb, referencedFootnotes, seenFootnotes, compact);
                sb.Append("</dd>\n");
            }
        }

        sb.Append("</dl>\n");
    }

    private static void RenderFootnotesSection(
        MarkdownDocument document,
        List<(string Label, int Index)> referencedFootnotes,
        MarkdownHtmlRenderOptions options,
        StringBuilder sb,
        HashSet<string> seenFootnotes)
    {
        referencedFootnotes.Sort((a, b) => a.Index.CompareTo(b.Index));
        sb.Append("<section class=\"footnotes\">\n<hr />\n<ol>\n");

        for (int i = 0; i < referencedFootnotes.Count; i++)
        {
            (string label, int _) = referencedFootnotes[i];
            if (!document.FootnoteDefinitions.TryGetValue(label, out MarkdownFootnoteDefinition? def))
            {
                continue;
            }

            string safeId = WebUtility.HtmlEncode(label);
            sb.Append("<li id=\"fn-").Append(safeId).Append("\">\n");
            RenderBlocks(def.Blocks, options, sb, referencedFootnotes, seenFootnotes, compactSingleParagraph: false);
            sb.Append("<p><a href=\"#fnref-").Append(safeId).Append("\" class=\"footnote-backref\">&#8617;</a></p>\n");
            sb.Append("</li>\n");
        }

        sb.Append("</ol>\n</section>\n");
    }

    private static void RenderInlines(
        IReadOnlyList<MarkdownInline> inlines,
        MarkdownHtmlRenderOptions options,
        StringBuilder sb,
        List<(string Label, int Index)> referencedFootnotes,
        HashSet<string> seenFootnotes)
    {
        for (int i = 0; i < inlines.Count; i++)
        {
            switch (inlines[i])
            {
                case MarkdownTextInline text:
                    sb.Append(WebUtility.HtmlEncode(text.Text));
                    break;

                case MarkdownCodeInline code:
                    sb.Append("<code>").Append(WebUtility.HtmlEncode(code.Code)).Append("</code>");
                    break;

                case MarkdownEmphasisInline emphasis:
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
                    RenderInlines(emphasis.Children, options, sb, referencedFootnotes, seenFootnotes);
                    sb.Append("</").Append(emTag).Append('>');
                    break;

                case MarkdownLinkInline link:
                    if (options.BlockDangerousUrls && IsDangerousUrl(link.Url))
                    {
                        sb.Append("<span class=\"morion-blocked-link\">");
                        RenderInlines(link.Children, options, sb, referencedFootnotes, seenFootnotes);
                        sb.Append("</span>");
                    }
                    else
                    {
                        sb.Append("<a href=\"").Append(WebUtility.HtmlEncode(link.Url)).Append('"');
                        if (!string.IsNullOrEmpty(link.Title))
                        {
                            sb.Append(" title=\"").Append(WebUtility.HtmlEncode(link.Title)).Append('"');
                        }

                        sb.Append('>');
                        RenderInlines(link.Children, options, sb, referencedFootnotes, seenFootnotes);
                        sb.Append("</a>");
                    }

                    break;

                case MarkdownImageInline image:
                    string altText = CollectInlinePlainText(image.AltInlines);
                    if (options.BlockDangerousUrls && IsDangerousUrl(image.Url))
                    {
                        sb.Append("<span class=\"morion-blocked-image\">")
                          .Append(WebUtility.HtmlEncode(altText))
                          .Append("</span>");
                    }
                    else
                    {
                        sb.Append("<img src=\"")
                          .Append(WebUtility.HtmlEncode(image.Url))
                          .Append("\" alt=\"")
                          .Append(WebUtility.HtmlEncode(altText))
                          .Append('"');
                        if (!string.IsNullOrEmpty(image.Title))
                        {
                            sb.Append(" title=\"").Append(WebUtility.HtmlEncode(image.Title)).Append('"');
                        }

                        sb.Append(" />");
                    }

                    break;

                case MarkdownLineBreakInline lineBreak:
                    sb.Append(lineBreak.IsHard || options.SoftBreakAsHardBreak ? "<br />\n" : "\n");
                    break;

                case MarkdownHtmlInline htmlInline:
                    sb.Append(options.DisableRawHtml ? WebUtility.HtmlEncode(htmlInline.RawHtml) : htmlInline.RawHtml);
                    break;

                case MarkdownFootnoteReferenceInline footnoteRef:
                    int displayIndex = footnoteRef.Index > 0 ? footnoteRef.Index : referencedFootnotes.Count + 1;
                    if (seenFootnotes.Add(footnoteRef.Label))
                    {
                        referencedFootnotes.Add((footnoteRef.Label, displayIndex));
                    }

                    string safeLabel = WebUtility.HtmlEncode(footnoteRef.Label);
                    sb.Append(CultureInfo.InvariantCulture, $"<sup class=\"footnote-ref\"><a id=\"fnref-{safeLabel}\" href=\"#fn-{safeLabel}\">[{displayIndex}]</a></sup>");
                    break;

                case MarkdownMathInline mathInline:
                    sb.Append("<span class=\"morion-math-inline\" data-math-display=\"inline\">")
                      .Append(WebUtility.HtmlEncode(mathInline.Latex))
                      .Append("</span>");
                    break;
            }
        }
    }

    private static void AppendPlainTextBlocks(IReadOnlyList<MarkdownBlock> blocks, StringBuilder sb)
    {
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case MarkdownHeadingBlock heading:
                    AppendPlainTextInlines(heading.Inlines, sb);
                    sb.AppendLine();
                    break;

                case MarkdownParagraphBlock paragraph:
                    AppendPlainTextInlines(paragraph.Inlines, sb);
                    sb.AppendLine();
                    break;

                case MarkdownFencedCodeBlock fenced:
                    sb.AppendLine(fenced.Code);
                    break;

                case MarkdownIndentedCodeBlock indented:
                    sb.AppendLine(indented.Code);
                    break;

                case MarkdownDiagramBlock diagram:
                    if (!string.IsNullOrWhiteSpace(diagram.ParsedDiagram?.Title))
                    {
                        sb.AppendLine(diagram.ParsedDiagram.Title);
                    }
                    else
                    {
                        sb.AppendLine(diagram.SourceCode);
                    }

                    break;

                case MarkdownMathBlock math:
                    sb.AppendLine(math.Latex);
                    break;

                case MarkdownQuoteBlock quote:
                    AppendPlainTextBlocks(quote.Blocks, sb);
                    break;

                case MarkdownAlertBlock alert:
                    sb.AppendLine(alert.Kind.ToString());
                    AppendPlainTextBlocks(alert.Blocks, sb);
                    break;

                case MarkdownListBlock list:
                    for (int j = 0; j < list.Items.Count; j++)
                    {
                        AppendPlainTextBlocks(list.Items[j].Blocks, sb);
                    }

                    break;

                case MarkdownTableBlock table:
                    for (int c = 0; c < table.Headers.Count; c++)
                    {
                        if (c > 0) sb.Append(" | ");
                        AppendPlainTextInlines(table.Headers[c].Inlines, sb);
                    }

                    sb.AppendLine();
                    for (int r = 0; r < table.Rows.Count; r++)
                    {
                        for (int c = 0; c < table.Rows[r].Count; c++)
                        {
                            if (c > 0) sb.Append(" | ");
                            AppendPlainTextInlines(table.Rows[r][c].Inlines, sb);
                        }

                        sb.AppendLine();
                    }

                    break;

                case MarkdownDefinitionListBlock defList:
                    for (int j = 0; j < defList.Items.Count; j++)
                    {
                        AppendPlainTextInlines(defList.Items[j].Term, sb);
                        sb.AppendLine();
                        for (int d = 0; d < defList.Items[j].Definitions.Count; d++)
                        {
                            AppendPlainTextBlocks(defList.Items[j].Definitions[d], sb);
                        }
                    }

                    break;
            }
        }
    }

    private static string CollectInlinePlainText(IReadOnlyList<MarkdownInline> inlines)
    {
        var sb = new StringBuilder();
        AppendPlainTextInlines(inlines, sb);
        return sb.ToString();
    }

    private static void AppendPlainTextInlines(IReadOnlyList<MarkdownInline> inlines, StringBuilder sb)
    {
        for (int i = 0; i < inlines.Count; i++)
        {
            switch (inlines[i])
            {
                case MarkdownTextInline text:
                    sb.Append(text.Text);
                    break;
                case MarkdownCodeInline code:
                    sb.Append(code.Code);
                    break;
                case MarkdownEmphasisInline emphasis:
                    AppendPlainTextInlines(emphasis.Children, sb);
                    break;
                case MarkdownLinkInline link:
                    AppendPlainTextInlines(link.Children, sb);
                    break;
                case MarkdownImageInline image:
                    AppendPlainTextInlines(image.AltInlines, sb);
                    break;
                case MarkdownLineBreakInline lineBreak:
                    sb.Append(lineBreak.IsHard ? '\n' : ' ');
                    break;
                case MarkdownFootnoteReferenceInline footnoteRef:
                    sb.Append(CultureInfo.InvariantCulture, $"[{(footnoteRef.Index > 0 ? footnoteRef.Index : 1)}]");
                    break;
                case MarkdownMathInline mathInline:
                    sb.Append(mathInline.Latex);
                    break;
            }
        }
    }
}
