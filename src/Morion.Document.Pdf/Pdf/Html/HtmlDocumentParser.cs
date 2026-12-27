using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;

namespace Morion.Document.Pdf.Html;

/// <summary>
/// Lenient HTML5 tokenizer and tree builder supporting void tags, implicit auto-closing rules,
/// named/numeric HTML entities, raw <c>&lt;style&gt;</c> / case-preserved <c>&lt;svg&gt;</c> capture,
/// and safe omission of <c>&lt;script&gt;</c>/<c>&lt;iframe&gt;</c>/<c>&lt;object&gt;</c>.
/// </summary>
internal static class HtmlDocumentParser
{
    private const int MaxDepth = 128;

    private static readonly FrozenSet<string> VoidTags = FrozenSet.ToFrozenSet(
        ["area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> IgnoredSubtreeTags = FrozenSet.ToFrozenSet(
        ["script", "iframe", "object", "noscript", "template"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> NamedEntities = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["amp"] = "&",
        ["lt"] = "<",
        ["gt"] = ">",
        ["quot"] = "\"",
        ["apos"] = "'",
        ["nbsp"] = " ",
        ["ndash"] = "\u2013",
        ["mdash"] = "\u2014",
        ["lsquo"] = "\u2018",
        ["rsquo"] = "\u2019",
        ["ldquo"] = "\u201C",
        ["rdquo"] = "\u201D",
        ["bull"] = "\u2022",
        ["hellip"] = "\u2026",
        ["copy"] = "\u00A9",
        ["reg"] = "\u00AE",
        ["trade"] = "\u2122",
        ["euro"] = "\u20AC",
        ["times"] = "\u00D7",
        ["divide"] = "\u00F7",
        ["plusmn"] = "\u00B1"
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static HtmlElementNode Parse(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var root = new HtmlElementNode("document");
        var stack = new List<HtmlElementNode>(16) { root };

        int i = 0;
        int len = html.Length;
        while (i < len)
        {
            int lt = html.IndexOf('<', i);
            if (lt < 0)
            {
                AppendText(stack[^1], html[i..]);
                break;
            }

            if (lt > i)
                AppendText(stack[^1], html[i..lt]);

            if (lt + 1 >= len)
                break;

            // Comments <!-- ... -->
            if (html.AsSpan(lt).StartsWith("<!--", StringComparison.Ordinal))
            {
                int endComment = html.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                i = endComment >= 0 ? endComment + 3 : len;
                continue;
            }

            // DOCTYPE / processing instructions <!...> or <?...>
            if (html[lt + 1] is '!' or '?')
            {
                int gt = html.IndexOf('>', lt + 2);
                i = gt >= 0 ? gt + 1 : len;
                continue;
            }

            // Closing tag </...>
            if (html[lt + 1] == '/')
            {
                int gt = html.IndexOf('>', lt + 2);
                if (gt < 0) break;
                string closeName = html[(lt + 2)..gt].Trim().ToLowerInvariant();
                CloseMatchingTag(stack, closeName);
                i = gt + 1;
                continue;
            }

            // Opening tag
            if (!TryReadOpeningTag(html, lt, out string tagName, out Dictionary<string, string> attrs, out bool selfClosing, out int tagEnd))
            {
                AppendText(stack[^1], "<");
                i = lt + 1;
                continue;
            }

            if (IgnoredSubtreeTags.Contains(tagName))
            {
                if (!selfClosing)
                    i = SkipUntilClosingTag(html, tagEnd, tagName);
                else
                    i = tagEnd;
                continue;
            }

            if (tagName == "style")
            {
                var styleEl = new HtmlElementNode("style");
                CopyAttrs(attrs, styleEl);
                if (!selfClosing)
                {
                    int closeStart = FindClosingTagIndex(html, tagEnd, "style", out int afterClose);
                    styleEl.RawInnerText = closeStart >= 0 ? html[tagEnd..closeStart] : html[tagEnd..];
                    i = closeStart >= 0 ? afterClose : len;
                }
                else
                {
                    i = tagEnd;
                }
                AddChild(stack[^1], styleEl);
                continue;
            }

            if (tagName == "svg")
            {
                var svgEl = new HtmlElementNode("svg");
                CopyAttrs(attrs, svgEl);
                if (selfClosing)
                {
                    svgEl.RawInnerText = html[lt..tagEnd];
                    i = tagEnd;
                }
                else
                {
                    int svgEnd = FindBalancedSvgEnd(html, tagEnd);
                    svgEl.RawInnerText = html[lt..svgEnd];
                    i = svgEnd;
                }
                AddChild(stack[^1], svgEl);
                continue;
            }

            ApplyImplicitAutoClose(stack, tagName);

            var el = new HtmlElementNode(tagName);
            CopyAttrs(attrs, el);
            AddChild(stack[^1], el);

            if (!selfClosing && !VoidTags.Contains(tagName) && stack.Count < MaxDepth)
                stack.Add(el);

            i = tagEnd;
        }

        return root;
    }

    private static void AddChild(HtmlElementNode parent, HtmlNode child)
    {
        child.Parent = parent;
        parent.Children.Add(child);
    }

    private static void AppendText(HtmlElementNode parent, string raw)
    {
        string decoded = DecodeEntities(raw);
        if (decoded.Length > 0)
            AddChild(parent, new HtmlTextNode(decoded));
    }

    private static void CopyAttrs(Dictionary<string, string> src, HtmlElementNode dest)
    {
        foreach (KeyValuePair<string, string> kvp in src)
            dest.Attributes[kvp.Key] = kvp.Value;
    }

    private static void CloseMatchingTag(List<HtmlElementNode> stack, string closeName)
    {
        for (int idx = stack.Count - 1; idx >= 1; idx--)
        {
            if (string.Equals(stack[idx].TagName, closeName, StringComparison.Ordinal))
            {
                stack.RemoveRange(idx, stack.Count - idx);
                return;
            }
        }
    }

    private static void ApplyImplicitAutoClose(List<HtmlElementNode> stack, string newTag)
    {
        if (newTag is "p" or "div" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "table" or "ul" or "ol" or "blockquote" or "hr")
        {
            if (stack[^1].TagName == "p")
                stack.RemoveAt(stack.Count - 1);
        }
        else if (newTag == "li")
        {
            if (stack[^1].TagName == "li")
                stack.RemoveAt(stack.Count - 1);
        }
        else if (newTag is "td" or "th")
        {
            while (stack.Count > 1 && stack[^1].TagName is "td" or "th" or "p")
                stack.RemoveAt(stack.Count - 1);
        }
        else if (newTag == "tr")
        {
            while (stack.Count > 1 && stack[^1].TagName is "td" or "th" or "tr" or "p")
                stack.RemoveAt(stack.Count - 1);
        }
        else if (newTag is "thead" or "tbody" or "tfoot")
        {
            while (stack.Count > 1 && stack[^1].TagName is "td" or "th" or "tr" or "thead" or "tbody" or "tfoot")
                stack.RemoveAt(stack.Count - 1);
        }
    }

    private static bool TryReadOpeningTag(
        string html,
        int ltIndex,
        out string tagName,
        out Dictionary<string, string> attrs,
        out bool selfClosing,
        out int afterTagIndex)
    {
        tagName = string.Empty;
        attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        selfClosing = false;
        afterTagIndex = ltIndex + 1;

        int i = ltIndex + 1;
        int len = html.Length;
        if (i >= len || (!char.IsLetter(html[i]) && html[i] != '_'))
            return false;

        int nameStart = i;
        while (i < len && (char.IsLetterOrDigit(html[i]) || html[i] is '-' or '_' or ':'))
            i++;
        tagName = html[nameStart..i].ToLowerInvariant();

        while (i < len)
        {
            while (i < len && char.IsWhiteSpace(html[i])) i++;
            if (i >= len) break;

            if (html[i] == '>')
            {
                afterTagIndex = i + 1;
                return true;
            }
            if (html[i] == '/' && i + 1 < len && html[i + 1] == '>')
            {
                selfClosing = true;
                afterTagIndex = i + 2;
                return true;
            }

            int attrStart = i;
            while (i < len && !char.IsWhiteSpace(html[i]) && html[i] is not ('=' or '>' or '/'))
                i++;
            string attrName = html[attrStart..i];
            if (attrName.Length == 0) { i++; continue; }

            while (i < len && char.IsWhiteSpace(html[i])) i++;
            string attrVal = string.Empty;
            if (i < len && html[i] == '=')
            {
                i++;
                while (i < len && char.IsWhiteSpace(html[i])) i++;
                if (i < len && html[i] is '"' or '\'')
                {
                    char quote = html[i++];
                    int valStart = i;
                    while (i < len && html[i] != quote) i++;
                    attrVal = DecodeEntities(html[valStart..i]);
                    if (i < len) i++;
                }
                else
                {
                    int valStart = i;
                    while (i < len && !char.IsWhiteSpace(html[i]) && html[i] != '>')
                    {
                        if (html[i] == '/' && i + 1 < len && html[i + 1] == '>') break;
                        i++;
                    }
                    attrVal = DecodeEntities(html[valStart..i]);
                }
            }

            attrs[attrName] = attrVal;
        }

        afterTagIndex = len;
        return true;
    }

    private static int FindClosingTagIndex(string html, int start, string tagName, out int afterClose)
    {
        string needle = "</" + tagName;
        int idx = html.IndexOf(needle, start, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            afterClose = html.Length;
            return -1;
        }
        int gt = html.IndexOf('>', idx + needle.Length);
        afterClose = gt >= 0 ? gt + 1 : html.Length;
        return idx;
    }

    private static int SkipUntilClosingTag(string html, int start, string tagName)
    {
        _ = FindClosingTagIndex(html, start, tagName, out int afterClose);
        return afterClose;
    }

    private static int FindBalancedSvgEnd(string html, int start)
    {
        int depth = 1;
        int i = start;
        while (i < html.Length && depth > 0)
        {
            int nextLt = html.IndexOf('<', i);
            if (nextLt < 0) return html.Length;
            if (html.AsSpan(nextLt).StartsWith("</svg", StringComparison.OrdinalIgnoreCase))
            {
                int gt = html.IndexOf('>', nextLt + 5);
                depth--;
                i = gt >= 0 ? gt + 1 : html.Length;
            }
            else if (html.AsSpan(nextLt).StartsWith("<svg", StringComparison.OrdinalIgnoreCase) &&
                     nextLt + 4 < html.Length && (char.IsWhiteSpace(html[nextLt + 4]) || html[nextLt + 4] is '>' or '/'))
            {
                int gt = html.IndexOf('>', nextLt + 4);
                if (gt > 0 && html[gt - 1] != '/') depth++;
                i = gt >= 0 ? gt + 1 : html.Length;
            }
            else
            {
                i = nextLt + 1;
            }
        }
        return i;
    }

    internal static string DecodeEntities(string input)
    {
        if (string.IsNullOrEmpty(input) || !input.Contains('&', StringComparison.Ordinal))
            return input;

        var sb = new StringBuilder(input.Length);
        int i = 0;
        while (i < input.Length)
        {
            int amp = input.IndexOf('&', i);
            if (amp < 0)
            {
                sb.Append(input, i, input.Length - i);
                break;
            }
            sb.Append(input, i, amp - i);
            int semi = input.IndexOf(';', amp + 1);
            if (semi > amp + 1 && semi - amp <= 36)
            {
                string ent = input[(amp + 1)..semi];
                if (TryDecodeEntity(ent, out string decoded))
                {
                    sb.Append(decoded);
                    i = semi + 1;
                    continue;
                }
            }
            sb.Append('&');
            i = amp + 1;
        }
        return sb.ToString();
    }

    private static bool TryDecodeEntity(string ent, out string decoded)
    {
        if (ent.StartsWith("#x", StringComparison.OrdinalIgnoreCase))
        {
            if (int.TryParse(ent.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cp) &&
                cp is > 0 and <= 0x10FFFF &&
                cp is not (>= 0xD800 and <= 0xDFFF))
            {
                decoded = char.ConvertFromUtf32(cp);
                return true;
            }
        }
        else if (ent.StartsWith('#'))
        {
            if (int.TryParse(ent.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cp) &&
                cp is > 0 and <= 0x10FFFF &&
                cp is not (>= 0xD800 and <= 0xDFFF))
            {
                decoded = char.ConvertFromUtf32(cp);
                return true;
            }
        }
        else if (NamedEntities.TryGetValue(ent, out string? named))
        {
            decoded = named;
            return true;
        }
        else if (IsAsciiAlphanumeric(ent))
        {
            string probe = "&" + ent + ";";
            string htmlDecoded = WebUtility.HtmlDecode(probe);
            if (!string.Equals(htmlDecoded, probe, StringComparison.Ordinal))
            {
                decoded = htmlDecoded == "\u00A0" ? " " : htmlDecoded;
                return true;
            }
        }

        decoded = string.Empty;
        return false;
    }

    private static bool IsAsciiAlphanumeric(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (!char.IsAsciiLetterOrDigit(s[i]))
                return false;
        }
        return s.Length > 0;
    }
}
