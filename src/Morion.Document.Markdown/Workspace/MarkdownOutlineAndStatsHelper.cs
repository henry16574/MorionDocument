using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Core;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Workspace;

/// <summary>
/// 提供 Markdown AST 標題大綱抽取、字數統計、YAML Front Matter 解析與圖片／行內文字輔助功能。
/// </summary>
internal static class MarkdownOutlineAndStatsHelper
{
    public static IReadOnlyList<MarkdownOutlineHeading> ExtractOutline(string? markdown)
    {
        MarkdownDocument doc = MorionMarkdown.Parse(markdown ?? string.Empty, MarkdownParseOptions.Default);
        var headings = new List<MarkdownOutlineHeading>();
        var anchorCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        CollectHeadings(doc.Blocks, headings, anchorCounts);
        return headings;
    }

    public static MarkdownDocumentStats ComputeStatistics(string? markdown)
    {
        string text = markdown ?? string.Empty;
        MarkdownDocument doc = MorionMarkdown.Parse(text, MarkdownParseOptions.Default);

        int chars = text.Length;
        int lines = CountLinesNormalized(text);
        string plain = MorionMarkdown.ToPlainText(doc);
        int words = CountWords(plain);

        int headings = 0;
        int codeBlocks = 0;
        int mermaidDiagrams = 0;
        int mathExpressions = 0;
        int tables = 0;

        CountAstMetrics(doc.Blocks, ref headings, ref codeBlocks, ref mermaidDiagrams, ref mathExpressions, ref tables);
        foreach (MarkdownFootnoteDefinition fnDef in doc.FootnoteDefinitions.Values)
        {
            CountAstMetrics(fnDef.Blocks, ref headings, ref codeBlocks, ref mermaidDiagrams, ref mathExpressions, ref tables);
        }

        int minutes = words == 0 ? 0 : Math.Max(1, (int)Math.Ceiling(words / 220.0));

        return new MarkdownDocumentStats(
            Words: words,
            Characters: chars,
            Lines: lines,
            Headings: headings,
            CodeBlocks: codeBlocks,
            MermaidDiagrams: mermaidDiagrams,
            MathExpressions: mathExpressions,
            Tables: tables,
            EstimatedReadingMinutes: minutes);
    }

    [ThreadStatic]
    private static StringBuilder? t_plainScratch;

    [ThreadStatic]
    private static bool t_plainScratchInUse;

    public static Dictionary<string, string> ParseYamlKeyValues(string? yamlFrontMatter)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(yamlFrontMatter))
        {
            return map;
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

            ReadOnlySpan<char> keySpan = line[..colon].Trim();
            ReadOnlySpan<char> valSpan = line[(colon + 1)..].Trim();
            if (keySpan.IsEmpty || valSpan.IsEmpty)
            {
                continue;
            }

            string val = UnescapeYamlScalarSpan(valSpan);
            if (!string.IsNullOrEmpty(val))
            {
                map[keySpan.ToString()] = val;
            }
        }

        return map;
    }

    internal static string UnescapeYamlScalarSpan(ReadOnlySpan<char> raw)
    {
        if (raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"')
        {
            ReadOnlySpan<char> inner = raw.Slice(1, raw.Length - 2);
            if (!inner.Contains('\\'))
            {
                return inner.ToString();
            }

            var sb = new StringBuilder(inner.Length);
            for (int i = 0; i < inner.Length; i++)
            {
                if (inner[i] == '\\' && i + 1 < inner.Length)
                {
                    i++;
                    switch (inner[i])
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        default: sb.Append(inner[i]); break;
                    }
                }
                else
                {
                    sb.Append(inner[i]);
                }
            }
            return sb.ToString();
        }

        if (raw.Length >= 2 && raw[0] == '\'' && raw[^1] == '\'')
        {
            ReadOnlySpan<char> singleInner = raw.Slice(1, raw.Length - 2);
            return singleInner.Contains("''", StringComparison.Ordinal)
                ? singleInner.ToString().Replace("''", "'", StringComparison.Ordinal)
                : singleInner.ToString();
        }

        int commentIdx = raw.IndexOf(" #", StringComparison.Ordinal);
        return (commentIdx >= 0 ? raw[..commentIdx].TrimEnd() : raw).ToString();
    }

    public static string FlattenInlinesToPlainText(IReadOnlyList<MarkdownInline> inlines)
    {
        if (inlines.Count == 0)
        {
            return string.Empty;
        }

        if (inlines.Count == 1)
        {
            switch (inlines[0])
            {
                case MarkdownTextInline singleText:
                    return singleText.Text;
                case MarkdownCodeInline singleCode:
                    return singleCode.Code;
                case MarkdownMathInline singleMath:
                    return singleMath.Latex;
            }
        }

        if (!t_plainScratchInUse)
        {
            t_plainScratchInUse = true;
            StringBuilder sb = t_plainScratch ??= new StringBuilder(128);
            sb.Clear();
            try
            {
                AppendInlinesPlain(inlines, sb);
                return sb.ToString();
            }
            finally
            {
                sb.Clear();
                if (sb.Capacity > 16_384)
                {
                    sb.Capacity = 512;
                }

                t_plainScratchInUse = false;
            }
        }

        var fallbackSb = new StringBuilder(128);
        AppendInlinesPlain(inlines, fallbackSb);
        return fallbackSb.ToString();
    }

    public static string FlattenBlocksToPlainText(IReadOnlyList<MarkdownBlock> blocks)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < blocks.Count; i++)
        {
            if (i > 0)
            {
                sb.AppendLine();
            }

            switch (blocks[i])
            {
                case MarkdownHeadingBlock h:
                    sb.Append(FlattenInlinesToPlainText(h.Inlines));
                    break;
                case MarkdownParagraphBlock p:
                    sb.Append(FlattenInlinesToPlainText(p.Inlines));
                    break;
                case MarkdownFencedCodeBlock f:
                    sb.Append(f.Code);
                    break;
                case MarkdownIndentedCodeBlock ic:
                    sb.Append(ic.Code);
                    break;
                case MarkdownQuoteBlock q:
                    sb.Append(FlattenBlocksToPlainText(q.Blocks));
                    break;
                case MarkdownAlertBlock a:
                    sb.Append(FlattenBlocksToPlainText(a.Blocks));
                    break;
                case MarkdownMathBlock m:
                    sb.Append(m.Latex);
                    break;
                case MarkdownDiagramBlock d:
                    sb.Append(d.SourceCode);
                    break;
                case MarkdownTableBlock t:
                    for (int c = 0; c < t.Headers.Count; c++)
                    {
                        if (c > 0) sb.Append(" | ");
                        sb.Append(FlattenInlinesToPlainText(t.Headers[c].Inlines));
                    }
                    for (int r = 0; r < t.Rows.Count; r++)
                    {
                        sb.AppendLine();
                        for (int c = 0; c < t.Rows[r].Count; c++)
                        {
                            if (c > 0) sb.Append(" | ");
                            sb.Append(FlattenInlinesToPlainText(t.Rows[r][c].Inlines));
                        }
                    }
                    break;
                case MarkdownDefinitionListBlock dl:
                    for (int j = 0; j < dl.Items.Count; j++)
                    {
                        if (j > 0) sb.AppendLine();
                        sb.Append(FlattenInlinesToPlainText(dl.Items[j].Term));
                        foreach (IReadOnlyList<MarkdownBlock> def in dl.Items[j].Definitions)
                        {
                            sb.Append(": ").Append(FlattenBlocksToPlainText(def));
                        }
                    }
                    break;
                case MarkdownListBlock list:
                    for (int j = 0; j < list.Items.Count; j++)
                    {
                        if (j > 0) sb.Append("; ");
                        sb.Append(FlattenBlocksToPlainText(list.Items[j].Blocks));
                    }
                    break;
            }
        }

        return sb.ToString().Trim();
    }

    public static byte[]? TryResolveImageBytes(string? url, string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        if (url.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            int comma = url.IndexOf(',', StringComparison.Ordinal);
            if (comma > 0 && url.AsSpan(0, comma).Contains(";base64", StringComparison.OrdinalIgnoreCase))
            {
                ReadOnlySpan<char> b64 = url.AsSpan(comma + 1).Trim();
                int maxBytes = ((b64.Length + 3) / 4) * 3;
                byte[] rented = System.Buffers.ArrayPool<byte>.Shared.Rent(Math.Max(1, maxBytes));
                try
                {
                    if (!Convert.TryFromBase64Chars(b64, rented, out int bytesWritten))
                    {
                        return null;
                    }

                    return rented.AsSpan(0, bytesWritten).ToArray();
                }
                finally
                {
                    System.Buffers.ArrayPool<byte>.Shared.Return(rented);
                }
            }

            return null;
        }

        if (url.Contains("://", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            string normalizedUrl = url.Replace('\\', '/');

            // Reject UNC paths, drive-rooted/absolute paths, NTFS ADS colons, or NUL bytes so untrusted Markdown cannot read arbitrary host files.
            if (normalizedUrl.Contains('\0') ||
                normalizedUrl.Contains(':') ||
                normalizedUrl.StartsWith("//", StringComparison.Ordinal) ||
                Path.IsPathRooted(url) ||
                Path.IsPathRooted(normalizedUrl))
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(baseDirectory))
            {
                foreach (string seg in normalizedUrl.Split('/', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (seg == "..")
                    {
                        return null;
                    }
                }
            }

            string effectiveBase = !string.IsNullOrWhiteSpace(baseDirectory)
                ? Path.GetFullPath(baseDirectory)
                : Path.GetFullPath(Environment.CurrentDirectory);
            string candidate = Path.GetFullPath(Path.Combine(effectiveBase, normalizedUrl.Replace('/', Path.DirectorySeparatorChar)));

            string baseWithSep = effectiveBase.EndsWith(Path.DirectorySeparatorChar)
                ? effectiveBase
                : effectiveBase + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(baseWithSep, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return File.Exists(candidate) ? File.ReadAllBytes(candidate) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>將可能包含換行或 YAML 特殊控制字元的標量值安全轉義，防止 Front Matter 注入。</summary>
    public static string FormatYamlScalar(string value)
    {
        string trimmed = value.Trim();
        bool isReservedYamlKeyword =
            string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "yes", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "no", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "on", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase) ||
            trimmed == "~";

        bool needsQuote = trimmed.Length == 0 ||
            isReservedYamlKeyword ||
            trimmed.Contains('\r') ||
            trimmed.Contains('\n') ||
            trimmed.Contains('\t') ||
            trimmed.Contains('\\') ||
            trimmed.Contains(':') ||
            trimmed.Contains('#') ||
            trimmed.Contains('"') ||
            trimmed.Contains('\'') ||
            trimmed.Contains('[') ||
            trimmed.Contains(']') ||
            trimmed.Contains('{') ||
            trimmed.Contains('}') ||
            trimmed.StartsWith('-') ||
            trimmed.StartsWith('?') ||
            trimmed.StartsWith('&') ||
            trimmed.StartsWith('*') ||
            trimmed.StartsWith('!') ||
            trimmed.StartsWith('|') ||
            trimmed.StartsWith('>') ||
            trimmed.StartsWith('%') ||
            trimmed.StartsWith('@') ||
            trimmed.StartsWith('`');
        if (!needsQuote)
        {
            return trimmed;
        }

        var sb = new StringBuilder(trimmed.Length + 8);
        sb.Append('"');
        foreach (char c in trimmed)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                default: sb.Append(c); break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    public static (string Extension, string ContentType) InferImageExtension(byte[] bytes, string? fallbackExt = null)
    {
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return (".png", "image/png");
        }

        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return (".jpg", "image/jpeg");
        }

        if (bytes.Length >= 4 && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46)
        {
            return (".gif", "image/gif");
        }

        if (bytes.Length >= 2 && bytes[0] == 0x42 && bytes[1] == 0x4D)
        {
            return (".bmp", "image/bmp");
        }

        if (bytes.Length >= 12 &&
            bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
            bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8))
        {
            return (".webp", "image/webp");
        }

        if (Morion.Document.Media.SvgMediaHelper.IsSvg(bytes))
        {
            return (".svg", "image/svg+xml");
        }

        string ext = string.IsNullOrWhiteSpace(fallbackExt) ? ".png" : fallbackExt.ToLowerInvariant();
        if (!ext.StartsWith('.')) ext = "." + ext;
        string mime = ext switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".bmp" => "image/bmp",
            ".webp" => "image/webp",
            ".svg" => "image/svg+xml",
            _ => "image/png"
        };
        return (ext, mime);
    }

    public static void EnsureNotMacroFile(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".docm" or ".dotm" or ".xlsm" or ".xltm" or ".xlam" or ".xlsb" or ".pptm" or ".potm" or ".ppsm")
        {
            throw new NotSupportedException($"Macro-enabled or legacy binary Office format '{ext}' is strictly rejected.");
        }
    }

    private static void CollectHeadings(
        IReadOnlyList<MarkdownBlock> blocks,
        List<MarkdownOutlineHeading> headings,
        Dictionary<string, int> anchorCounts)
    {
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case MarkdownHeadingBlock heading:
                    string title = FlattenInlinesToPlainText(heading.Inlines).Trim();
                    string baseAnchor = Slugify(title);
                    int count = anchorCounts.TryGetValue(baseAnchor, out int existing) ? existing + 1 : 0;
                    anchorCounts[baseAnchor] = count;
                    string anchor = count == 0 ? baseAnchor : string.Create(CultureInfo.InvariantCulture, $"{baseAnchor}-{count}");
                    headings.Add(new MarkdownOutlineHeading(heading.Level, title, heading.LineNumber, anchor));
                    break;
                case MarkdownQuoteBlock quote:
                    CollectHeadings(quote.Blocks, headings, anchorCounts);
                    break;
                case MarkdownAlertBlock alert:
                    CollectHeadings(alert.Blocks, headings, anchorCounts);
                    break;
                case MarkdownListBlock list:
                    for (int j = 0; j < list.Items.Count; j++)
                    {
                        CollectHeadings(list.Items[j].Blocks, headings, anchorCounts);
                    }
                    break;
                case MarkdownDefinitionListBlock defList:
                    for (int j = 0; j < defList.Items.Count; j++)
                    {
                        foreach (IReadOnlyList<MarkdownBlock> def in defList.Items[j].Definitions)
                        {
                            CollectHeadings(def, headings, anchorCounts);
                        }
                    }
                    break;
            }
        }
    }

    private static void CountAstMetrics(
        IReadOnlyList<MarkdownBlock> blocks,
        ref int headings,
        ref int codeBlocks,
        ref int mermaidDiagrams,
        ref int mathExpressions,
        ref int tables)
    {
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case MarkdownHeadingBlock h:
                    headings++;
                    CountInlineMath(h.Inlines, ref mathExpressions);
                    break;
                case MarkdownParagraphBlock p:
                    CountInlineMath(p.Inlines, ref mathExpressions);
                    break;
                case MarkdownFencedCodeBlock or MarkdownIndentedCodeBlock:
                    codeBlocks++;
                    break;
                case MarkdownDiagramBlock:
                    mermaidDiagrams++;
                    break;
                case MarkdownMathBlock:
                    mathExpressions++;
                    break;
                case MarkdownTableBlock table:
                    tables++;
                    for (int c = 0; c < table.Headers.Count; c++) CountInlineMath(table.Headers[c].Inlines, ref mathExpressions);
                    for (int r = 0; r < table.Rows.Count; r++)
                    {
                        for (int c = 0; c < table.Rows[r].Count; c++) CountInlineMath(table.Rows[r][c].Inlines, ref mathExpressions);
                    }
                    break;
                case MarkdownQuoteBlock q:
                    CountAstMetrics(q.Blocks, ref headings, ref codeBlocks, ref mermaidDiagrams, ref mathExpressions, ref tables);
                    break;
                case MarkdownAlertBlock a:
                    CountAstMetrics(a.Blocks, ref headings, ref codeBlocks, ref mermaidDiagrams, ref mathExpressions, ref tables);
                    break;
                case MarkdownListBlock list:
                    for (int j = 0; j < list.Items.Count; j++)
                    {
                        CountAstMetrics(list.Items[j].Blocks, ref headings, ref codeBlocks, ref mermaidDiagrams, ref mathExpressions, ref tables);
                    }
                    break;
                case MarkdownDefinitionListBlock defList:
                    for (int j = 0; j < defList.Items.Count; j++)
                    {
                        CountInlineMath(defList.Items[j].Term, ref mathExpressions);
                        foreach (IReadOnlyList<MarkdownBlock> def in defList.Items[j].Definitions)
                        {
                            CountAstMetrics(def, ref headings, ref codeBlocks, ref mermaidDiagrams, ref mathExpressions, ref tables);
                        }
                    }
                    break;
            }
        }
    }

    private static void CountInlineMath(IReadOnlyList<MarkdownInline> inlines, ref int mathExpressions)
    {
        for (int i = 0; i < inlines.Count; i++)
        {
            switch (inlines[i])
            {
                case MarkdownMathInline:
                    mathExpressions++;
                    break;
                case MarkdownEmphasisInline em:
                    CountInlineMath(em.Children, ref mathExpressions);
                    break;
                case MarkdownLinkInline link:
                    CountInlineMath(link.Children, ref mathExpressions);
                    break;
                case MarkdownImageInline img:
                    CountInlineMath(img.AltInlines, ref mathExpressions);
                    break;
            }
        }
    }

    private static void AppendInlinesPlain(IReadOnlyList<MarkdownInline> inlines, StringBuilder sb)
    {
        for (int i = 0; i < inlines.Count; i++)
        {
            switch (inlines[i])
            {
                case MarkdownTextInline t:
                    sb.Append(t.Text);
                    break;
                case MarkdownCodeInline c:
                    sb.Append(c.Code);
                    break;
                case MarkdownEmphasisInline em:
                    AppendInlinesPlain(em.Children, sb);
                    break;
                case MarkdownLinkInline link:
                    AppendInlinesPlain(link.Children, sb);
                    break;
                case MarkdownImageInline img:
                    AppendInlinesPlain(img.AltInlines, sb);
                    break;
                case MarkdownLineBreakInline br:
                    sb.Append(br.IsHard ? '\n' : ' ');
                    break;
                case MarkdownFootnoteReferenceInline fn:
                    sb.Append(CultureInfo.InvariantCulture, $"[{(fn.Index > 0 ? fn.Index : 1)}]");
                    break;
                case MarkdownMathInline math:
                    sb.Append(math.Latex);
                    break;
            }
        }
    }

    private static int CountLinesNormalized(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 1;
        }

        int lines = 1;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                lines++;
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }
            }
            else if (c == '\n')
            {
                lines++;
            }
        }

        return lines;
    }

    private static int CountWords(string plain)
    {
        if (string.IsNullOrWhiteSpace(plain))
        {
            return 0;
        }

        int count = 0;
        bool inAsciiWord = false;
        for (int i = 0; i < plain.Length; i++)
        {
            char ch = plain[i];
            if (IsCjkChar(ch))
            {
                if (inAsciiWord)
                {
                    count++;
                    inAsciiWord = false;
                }
                count++;
            }
            else if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-')
            {
                inAsciiWord = true;
            }
            else if (inAsciiWord)
            {
                count++;
                inAsciiWord = false;
            }
        }

        if (inAsciiWord) count++;
        return count;
    }

    private static bool IsCjkChar(char ch) =>
        ch is (>= '\u4E00' and <= '\u9FFF') or (>= '\u3400' and <= '\u4DBF') or (>= '\u3040' and <= '\u30FF') or (>= '\uAC00' and <= '\uD7AF');

    private static string Slugify(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "section";
        }

        var sb = new StringBuilder(text.Length);
        bool prevDash = false;
        foreach (char ch in text.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) || IsCjkChar(ch))
            {
                sb.Append(ch);
                prevDash = false;
            }
            else if ((ch is ' ' or '-' or '_') && !prevDash && sb.Length > 0)
            {
                sb.Append('-');
                prevDash = true;
            }
        }

        string res = sb.ToString().Trim('-');
        return string.IsNullOrEmpty(res) ? "section" : res;
    }
}
