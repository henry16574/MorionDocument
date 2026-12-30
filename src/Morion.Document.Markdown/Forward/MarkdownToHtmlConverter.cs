using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Workspace;
using Morion.Document.Markdown.Core;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Forward;

/// <summary>將 Markdown 轉換為獨立 XSS 安全的 Fluent HTML5 文件。</summary>
internal static partial class MarkdownToHtmlConverter
{
    private const string HtmlPrefixBeforeTitle =
        "<!DOCTYPE html>\n" +
        "<html lang=\"zh-Hant\">\n" +
        "<head>\n" +
        "<meta charset=\"utf-8\" />\n" +
        "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\" />\n" +
        "<title>";

    private const string HtmlCloseSuffix = "</body>\n</html>\n";

    private static readonly string LightStyleAndBodyOpen = BuildStyleAndBodyOpen(darkMode: false);
    private static readonly string DarkStyleAndBodyOpen = BuildStyleAndBodyOpen(darkMode: true);

    [ThreadStatic]
    private static HtmlRenderScratch? t_scratch;

    private sealed class HtmlRenderScratch
    {
        public readonly StringBuilder Builder = new(16 * 1024);
        public readonly List<(string Label, int Index)> ReferencedFootnotes = new(8);
        public readonly HashSet<string> SeenFootnotes = new(StringComparer.OrdinalIgnoreCase);
        public bool InUse;

        public void Prepare(int minCapacity)
        {
            Builder.Clear();
            if (Builder.Capacity < minCapacity)
            {
                Builder.EnsureCapacity(minCapacity);
            }

            ReferencedFootnotes.Clear();
            SeenFootnotes.Clear();
        }

        public void Release()
        {
            ReferencedFootnotes.Clear();
            SeenFootnotes.Clear();
            if (Builder.Capacity > 262_144)
            {
                Builder.Clear();
                Builder.Capacity = 32_768;
            }
            else
            {
                Builder.Clear();
            }

            InUse = false;
        }
    }

    public static string Convert(string markdown, MarkdownToHtmlOptions? options = null)
    {
        options ??= MarkdownToHtmlOptions.Default;
        if (!options.IsValidSemanticContract(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }

        string source = markdown ?? string.Empty;
        MarkdownDocument ast = MorionMarkdown.Parse(source, MarkdownParseOptions.Default);

        int boundedLen = Math.Min(source.Length, MarkdownParseOptions.Default.MaxInputLength);
        int estimatedChars = (boundedLen * 3) + (options.WrapStandaloneHtmlDocument ? 4096 : 512);
        HtmlRenderScratch scratch = RentScratch(estimatedChars, out bool pooled);
        try
        {
            StringBuilder sb = scratch.Builder;

            if (options.WrapStandaloneHtmlDocument)
            {
                string title = !string.IsNullOrWhiteSpace(options.DocumentTitle)
                    ? options.DocumentTitle
                    : (TryExtractYamlTitle(ast.YamlFrontMatter, out string? yamlTitle) ? yamlTitle : "Morion Markdown Document");

                sb.Append(HtmlPrefixBeforeTitle);
                AppendHtmlEncoded(sb, title.AsSpan());
                sb.Append(options.DarkMode ? DarkStyleAndBodyOpen : LightStyleAndBodyOpen);
            }

            RenderDocumentBody(ast, options.EnableColorPills, scratch);

            if (options.WrapStandaloneHtmlDocument)
            {
                if (sb.Length == 0 || sb[^1] != '\n')
                {
                    sb.Append('\n');
                }

                sb.Append(HtmlCloseSuffix);
            }

            return sb.ToString();
        }
        finally
        {
            if (pooled)
            {
                scratch.Release();
            }
        }
    }

    private static HtmlRenderScratch RentScratch(int minCapacity, out bool pooled)
    {
        HtmlRenderScratch? scratch = t_scratch;
        if (scratch is null)
        {
            scratch = new HtmlRenderScratch { InUse = true };
            scratch.Prepare(minCapacity);
            t_scratch = scratch;
            pooled = true;
            return scratch;
        }

        if (!scratch.InUse)
        {
            scratch.InUse = true;
            scratch.Prepare(minCapacity);
            pooled = true;
            return scratch;
        }

        var temp = new HtmlRenderScratch();
        temp.Prepare(minCapacity);
        pooled = false;
        return temp;
    }

    private static bool TryExtractYamlTitle(string? yamlFrontMatter, [NotNullWhen(true)] out string? title)
    {
        title = null;
        if (string.IsNullOrWhiteSpace(yamlFrontMatter))
        {
            return false;
        }

        ReadOnlySpan<char> remaining = yamlFrontMatter.AsSpan();
        while (!remaining.IsEmpty)
        {
            int nl = remaining.IndexOf('\n');
            ReadOnlySpan<char> line = nl >= 0 ? remaining[..nl] : remaining;
            remaining = nl >= 0 ? remaining[(nl + 1)..] : ReadOnlySpan<char>.Empty;

            line = line.Trim();
            if (line.IsEmpty || line[0] == '#')
            {
                continue;
            }

            int colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            ReadOnlySpan<char> key = line[..colon].Trim();
            if (!key.Equals("title", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ReadOnlySpan<char> valSpan = line[(colon + 1)..].Trim();
            if (valSpan.IsEmpty)
            {
                continue;
            }

            string unescaped = MarkdownOutlineAndStatsHelper.UnescapeYamlScalarSpan(valSpan);
            if (!string.IsNullOrEmpty(unescaped))
            {
                title = unescaped;
                return true;
            }
        }

        return false;
    }

    private static string BuildStyleAndBodyOpen(bool darkMode)
    {
        string bg = darkMode ? "#1E1E1E" : "#FFFFFF";
        string fg = darkMode ? "#F3F4F6" : "#111827";
        string muted = darkMode ? "#9CA3AF" : "#475569";
        string cardBg = darkMode ? "#262626" : "#F8FAFC";
        string border = darkMode ? "#3A3A3A" : "#E2E8F0";
        string accent = darkMode ? "#4CC2FF" : "#0F6CBD";
        string codeBg = darkMode ? "#16181D" : "#F1F5F9";
        string markBg = darkMode ? "#854D0E" : "#FEF08A";
        string markFg = darkMode ? "#FEF9C3" : "#111827";
        string mermaidNodeBg = darkMode ? "#252B36" : "#EFF6FF";
        string mermaidGroupBg = darkMode ? "#1F242D" : "#F8FAFC";

        var sb = new StringBuilder(2600);
        sb.Append("</title>\n<style>\n");
        sb.Append(":root { --morion-mermaid-bg: ").Append(cardBg)
          .Append("; --morion-mermaid-fg: ").Append(fg)
          .Append("; --morion-mermaid-text: ").Append(fg)
          .Append("; --morion-mermaid-muted: ").Append(muted)
          .Append("; --morion-mermaid-node-bg: ").Append(mermaidNodeBg)
          .Append("; --morion-mermaid-node-fill: ").Append(mermaidNodeBg)
          .Append("; --morion-mermaid-node-border: ").Append(accent)
          .Append("; --morion-mermaid-node-stroke: ").Append(accent)
          .Append("; --morion-mermaid-group-bg: ").Append(mermaidGroupBg)
          .Append("; --morion-mermaid-group-border: ").Append(border)
          .Append("; --morion-mermaid-line: ").Append(muted)
          .Append("; --morion-mermaid-edge: ").Append(muted)
          .Append("; --morion-mermaid-accent: ").Append(accent)
          .Append("; }\n");
        sb.Append("body { margin: 0 auto; max-width: 920px; padding: 36px 28px; font-family: 'Segoe UI Variable Text', 'Noto Sans TC', sans-serif; line-height: 1.65; background: ")
          .Append(bg).Append("; color: ").Append(fg).Append("; }\n");
        sb.Append("h1, h2, h3, h4, h5, h6 { color: ").Append(accent).Append("; margin-top: 1.4em; margin-bottom: 0.5em; }\n");
        sb.Append("a { color: ").Append(accent).Append("; text-decoration: underline; }\n");
        sb.Append("img { max-width: 100%; height: auto; border-radius: 4px; }\n");
        sb.Append("hr { border: 0; border-top: 1px solid ").Append(border).Append("; margin: 20px 0; }\n");
        sb.Append("mark { background: ").Append(markBg).Append("; color: ").Append(markFg).Append("; padding: 1px 4px; border-radius: 3px; }\n");
        sb.Append("pre, code { font-family: 'Cascadia Mono', Consolas, monospace; background: ").Append(codeBg).Append("; border-radius: 4px; }\n");
        sb.Append("pre { padding: 12px 16px; overflow-x: auto; border: 1px solid ").Append(border).Append("; }\n");
        sb.Append("pre code { padding: 0; border: 0; background: transparent; }\n");
        sb.Append("code { padding: 2px 5px; }\n");
        sb.Append("table { width: 100%; border-collapse: collapse; margin: 16px 0; }\n");
        sb.Append("th, td { border: 1px solid ").Append(border).Append("; padding: 8px 12px; }\n");
        sb.Append("th { background: ").Append(cardBg).Append("; font-weight: 600; }\n");
        sb.Append("dl { margin: 12px 0; } dt { font-weight: 600; margin-top: 8px; } dd { margin-left: 20px; }\n");
        sb.Append("blockquote { border-left: 3px solid ").Append(accent).Append("; background: ").Append(cardBg).Append("; margin: 12px 0; padding: 8px 14px; border-radius: 4px; }\n");
        sb.Append(".markdown-alert { border-left: 4px solid ").Append(accent).Append("; background: ").Append(cardBg).Append("; padding: 10px 14px; margin: 12px 0; border-radius: 6px; }\n");
        sb.Append(".markdown-alert-tip { border-left-color: #107C10; }\n");
        sb.Append(".markdown-alert-important { border-left-color: #8764B8; }\n");
        sb.Append(".markdown-alert-warning { border-left-color: #D97706; }\n");
        sb.Append(".markdown-alert-caution { border-left-color: #DC2626; }\n");
        sb.Append(".markdown-alert-title { font-weight: 600; margin: 0 0 4px 0; }\n");
        sb.Append(".morion-math-block { margin: 12px 0; padding: 10px 14px; border: 1px solid ").Append(border).Append("; background: ").Append(cardBg).Append("; border-radius: 6px; font-family: 'Cambria Math', Consolas, monospace; text-align: center; }\n");
        sb.Append(".morion-math-inline { font-family: 'Cambria Math', Consolas, monospace; background: ").Append(codeBg).Append("; padding: 1px 4px; border-radius: 3px; }\n");
        sb.Append(".morion-mermaid-card svg { max-width: 100%; height: auto; }\n");
        sb.Append(".footnotes { margin-top: 24px; padding-top: 12px; border-top: 1px solid ").Append(border).Append("; font-size: 0.92em; color: ").Append(muted).Append("; }\n");
        sb.Append("</style>\n</head>\n<body>\n");
        return sb.ToString();
    }
}
