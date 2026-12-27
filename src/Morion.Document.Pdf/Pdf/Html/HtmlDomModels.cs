using System;
using System.Collections.Generic;

namespace Morion.Document.Pdf.Html;

internal abstract class HtmlNode
{
    public HtmlElementNode? Parent { get; internal set; }
}

internal sealed class HtmlTextNode(string text) : HtmlNode
{
    public string Text { get; } = text;
}

internal sealed class HtmlElementNode(string tagName) : HtmlNode
{
    public string TagName { get; } = tagName;
    public Dictionary<string, string> Attributes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<HtmlNode> Children { get; } = [];
    public string? RawInnerText { get; set; }

    public string? Id => Attributes.TryGetValue("id", out string? v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
    public string? ClassAttr => Attributes.TryGetValue("class", out string? v) ? v : null;
    public string? StyleAttr => Attributes.TryGetValue("style", out string? v) ? v : null;

    public string? GetAttr(string name) => Attributes.TryGetValue(name, out string? v) ? v : null;

    public bool HasClass(string className)
    {
        if (!Attributes.TryGetValue("class", out string? cls) || string.IsNullOrWhiteSpace(cls))
            return false;

        foreach (string token in cls.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(token, className, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public string CollectPlainText()
    {
        if (RawInnerText is not null && TagName is "style" or "script" or "svg")
            return string.Empty;

        var parts = new List<string>();
        CollectTextRecursive(this, parts);
        return string.Join(string.Empty, parts).Trim();
    }

    private static void CollectTextRecursive(HtmlElementNode el, List<string> parts)
    {
        foreach (HtmlNode child in el.Children)
        {
            if (child is HtmlTextNode tn)
                parts.Add(tn.Text);
            else if (child is HtmlElementNode ce)
            {
                if (ce.TagName == "br")
                    parts.Add(" ");
                else if (ce.TagName is not ("style" or "script" or "svg"))
                    CollectTextRecursive(ce, parts);
            }
        }
    }
}
