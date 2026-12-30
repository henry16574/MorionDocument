using System;
using System.Collections.Generic;
using System.Text;

namespace Morion.Document.Pdf.Html;

internal sealed class HtmlCssStyleEngine
{
    private const int MaxAtRuleNestingDepth = 32;
    private readonly record struct CssSpecificity(int Ids, int Classes, int Tags, int Order) : IComparable<CssSpecificity>
    {
        public int CompareTo(CssSpecificity other)
        {
            int c = Ids.CompareTo(other.Ids);
            if (c != 0) return c;
            c = Classes.CompareTo(other.Classes);
            if (c != 0) return c;
            c = Tags.CompareTo(other.Tags);
            return c != 0 ? c : Order.CompareTo(other.Order);
        }
    }

    private sealed record SelectorSegment(
        string? Tag,
        string? Id,
        List<string> Classes,
        bool DirectChildOfPrevious,
        bool RequireFirstChild = false,
        bool RequireLastChild = false,
        SelectorSegment? Negated = null);

    private readonly record struct CssDeclaration(string Property, string Value, bool IsImportant);

    private sealed record CssRuleEntry(
        List<SelectorSegment> Chain,
        CssSpecificity Specificity,
        List<CssDeclaration> NormalDeclarations,
        List<CssDeclaration> ImportantDeclarations);

    private readonly List<CssRuleEntry> _rules = [];
    public HtmlPageConfig PageConfig { get; } = new();

    public static HtmlCssStyleEngine Build(HtmlElementNode root, string? baseCss)
    {
        var engine = new HtmlCssStyleEngine();
        int order = 0;
        if (!string.IsNullOrWhiteSpace(baseCss))
            engine.ParseStylesheet(baseCss, ref order);

        var styleText = new StringBuilder();
        CollectStyleElements(root, styleText);
        if (styleText.Length > 0)
            engine.ParseStylesheet(styleText.ToString(), ref order);

        return engine;
    }

    public HtmlCssComputedStyle ComputeStyle(
        HtmlElementNode el,
        IReadOnlyList<HtmlElementNode> ancestors,
        HtmlCssComputedStyle parentStyle,
        double rootFontPt,
        double contentWidthPt,
        string? defaultFontFamily)
    {
        HtmlCssComputedStyle style = parentStyle.CreateInheritedChild(rootFontPt, defaultFontFamily);
        ApplyUserAgentDefaults(el, style, rootFontPt);

        var matched = new List<CssRuleEntry>();
        foreach (CssRuleEntry rule in _rules)
        {
            if (MatchesSelectorChain(el, ancestors, rule.Chain))
                matched.Add(rule);
        }

        matched.Sort((a, b) => a.Specificity.CompareTo(b.Specificity));

        // 1. Author normal declarations (ordered by specificity)
        foreach (CssRuleEntry rule in matched)
        {
            foreach (CssDeclaration decl in rule.NormalDeclarations)
                style.ApplyDeclaration(decl.Property, decl.Value, parentStyle.FontSizePt, rootFontPt, contentWidthPt);
        }

        // 2. Inline normal declarations
        List<CssDeclaration>? inlineDecls = null;
        string? inlineStyle = el.StyleAttr;
        if (!string.IsNullOrWhiteSpace(inlineStyle))
        {
            inlineDecls = ParseDeclarations(inlineStyle);
            foreach (CssDeclaration decl in inlineDecls)
            {
                if (!decl.IsImportant)
                    style.ApplyDeclaration(decl.Property, decl.Value, parentStyle.FontSizePt, rootFontPt, contentWidthPt);
            }
        }

        // 3. Author !important declarations (ordered by specificity)
        foreach (CssRuleEntry rule in matched)
        {
            foreach (CssDeclaration decl in rule.ImportantDeclarations)
                style.ApplyDeclaration(decl.Property, decl.Value, parentStyle.FontSizePt, rootFontPt, contentWidthPt);
        }

        // 4. Inline !important declarations
        if (inlineDecls is not null)
        {
            foreach (CssDeclaration decl in inlineDecls)
            {
                if (decl.IsImportant)
                    style.ApplyDeclaration(decl.Property, decl.Value, parentStyle.FontSizePt, rootFontPt, contentWidthPt);
            }
        }

        return style;
    }

    private static void ApplyUserAgentDefaults(HtmlElementNode el, HtmlCssComputedStyle style, double rootFontPt)
    {
        switch (el.TagName)
        {
            case "head" or "title" or "meta" or "link" or "style" or "script":
                style.Display = HtmlDisplayKind.None;
                break;
            case "h1":
                style.Bold = true; style.FontSizePt = rootFontPt * 1.9; style.MarginTopPt = 4; style.MarginBottomPt = 6;
                break;
            case "h2":
                style.Bold = true; style.FontSizePt = rootFontPt * 1.5; style.MarginTopPt = 4; style.MarginBottomPt = 5;
                break;
            case "h3":
                style.Bold = true; style.FontSizePt = rootFontPt * 1.25; style.MarginTopPt = 3; style.MarginBottomPt = 4;
                break;
            case "h4":
                style.Bold = true; style.FontSizePt = rootFontPt * 1.1; style.MarginTopPt = 2; style.MarginBottomPt = 3;
                break;
            case "h5" or "h6":
                style.Bold = true; style.FontSizePt = rootFontPt; style.MarginTopPt = 2; style.MarginBottomPt = 2;
                break;
            case "p":
                style.MarginBottomPt = 6;
                break;
            case "b" or "strong":
                style.Display = HtmlDisplayKind.Inline; style.Bold = true;
                break;
            case "i" or "em":
                style.Display = HtmlDisplayKind.Inline; style.Italic = true;
                break;
            case "u":
                style.Display = HtmlDisplayKind.Inline; style.Underline = true;
                break;
            case "s" or "del" or "strike":
                style.Display = HtmlDisplayKind.Inline; style.Strikethrough = true;
                break;
            case "code" or "kbd" or "samp":
                style.Display = HtmlDisplayKind.Inline; style.Monospace = true;
                break;
            case "pre":
                style.Monospace = true; style.PreserveWhitespace = true; style.BackgroundHex = "F1F5F9"; style.PadTopPt = 6; style.PadBottomPt = 6; style.PadLeftPt = 8; style.PadRightPt = 8; style.MarginBottomPt = 6;
                break;
            case "blockquote":
                style.PadLeftPt = 10; style.BorderLeft = new HtmlBorderSide(2.5, "94A3B8", false); style.MarginBottomPt = 6;
                break;
            case "sup":
                style.Display = HtmlDisplayKind.Inline; style.Superscript = true;
                break;
            case "sub":
                style.Display = HtmlDisplayKind.Inline; style.Subscript = true;
                break;
            case "mark":
                style.Display = HtmlDisplayKind.Inline; style.BackgroundHex = "FEF08A"; style.InlineBackgroundHex = "FEF08A";
                break;
            case "a":
                style.Display = HtmlDisplayKind.Inline; style.ColorHex = "0F6CBD"; style.Underline = true;
                break;
            case "span" or "small" or "label":
                style.Display = HtmlDisplayKind.Inline;
                if (el.TagName == "small") style.FontSizePt = Math.Max(6.0, style.FontSizePt * 0.85);
                break;
            case "table":
                style.Display = HtmlDisplayKind.Table; style.MarginBottomPt = 8;
                break;
            case "th":
                style.Bold = true; style.BackgroundHex = "F1F5F9"; style.PadTopPt = 5; style.PadBottomPt = 5; style.PadLeftPt = 6; style.PadRightPt = 6;
                break;
            case "td":
                style.PadTopPt = 4; style.PadBottomPt = 4; style.PadLeftPt = 6; style.PadRightPt = 6;
                break;
            case "ul" or "ol":
                style.MarginBottomPt = 6; style.PadLeftPt = 12;
                break;
            case "li":
                style.Display = HtmlDisplayKind.ListItem; style.MarginBottomPt = 2;
                break;
        }
    }

    private void ParseStylesheet(string css, ref int order)
    {
        string cleaned = StripComments(css);
        ParseStylesheetCleaned(cleaned, ref order, depth: 0);
    }

    private void ParseStylesheetCleaned(string cleaned, ref int order, int depth)
    {
        if (depth >= MaxAtRuleNestingDepth)
            return;

        int i = 0;
        while (i < cleaned.Length)
        {
            while (i < cleaned.Length && char.IsWhiteSpace(cleaned[i])) i++;
            if (i >= cleaned.Length) break;

            // Skip statement-form at-rules (@charset, @import, @namespace) terminated by ';' before any '{'
            if (cleaned[i] == '@')
            {
                int semi = FindTopLevelChar(cleaned, i, ';');
                int brace = FindTopLevelChar(cleaned, i, '{');
                if (semi >= 0 && (brace < 0 || semi < brace))
                {
                    i = semi + 1;
                    continue;
                }
            }

            int open = FindTopLevelChar(cleaned, i, '{');
            if (open < 0) break;
            int close = FindMatchingBrace(cleaned, open);
            if (close < 0) break;

            string prelude = cleaned[i..open].Trim();
            string body = cleaned[(open + 1)..close];
            i = close + 1;

            if (prelude.StartsWith("@page", StringComparison.OrdinalIgnoreCase))
            {
                ParseAtPageDeclarations(body);
                continue;
            }

            if (prelude.StartsWith("@media", StringComparison.OrdinalIgnoreCase))
            {
                string mediaQuery = prelude.Length > 6 ? prelude[6..].Trim() : string.Empty;
                if (AppliesToPrintMedia(mediaQuery))
                {
                    ParseStylesheetCleaned(body, ref order, depth + 1);
                }
                continue;
            }

            if (prelude.StartsWith('@'))
                continue;

            List<CssDeclaration> decls = ParseDeclarations(body);
            if (decls.Count == 0) continue;

            var normalDecls = new List<CssDeclaration>(decls.Count);
            var importantDecls = new List<CssDeclaration>();
            foreach (CssDeclaration d in decls)
            {
                if (d.IsImportant) importantDecls.Add(d);
                else normalDecls.Add(d);
            }

            foreach (string rawSel in SplitTopLevel(prelude, ','))
            {
                if (TryParseSelectorChain(rawSel, out List<SelectorSegment> chain, out int ids, out int classes, out int tags))
                {
                    _rules.Add(new CssRuleEntry(chain, new CssSpecificity(ids, classes, tags, order++), normalDecls, importantDecls));
                }
            }
        }
    }

    private static bool AppliesToPrintMedia(string mediaQuery)
    {
        if (string.IsNullOrWhiteSpace(mediaQuery)) return true;
        foreach (string rawQuery in mediaQuery.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string q = rawQuery.ToLowerInvariant();
            bool negated = q.StartsWith("not ", StringComparison.Ordinal);
            bool mentionsPrint = ContainsWord(q, "print");
            bool mentionsAll = ContainsWord(q, "all");
            bool mentionsScreen = ContainsWord(q, "screen") || ContainsWord(q, "speech");

            bool matches;
            if (mentionsPrint) matches = !negated;
            else if (mentionsAll) matches = !negated;
            else if (mentionsScreen) matches = negated;
            else matches = !negated; // Bare feature query e.g. "(min-width: 0)" applies to all media

            if (matches) return true;
        }
        return false;
    }

    private static bool ContainsWord(string text, string word)
    {
        int idx = 0;
        while ((idx = text.IndexOf(word, idx, StringComparison.Ordinal)) >= 0)
        {
            bool leftOk = idx == 0 || !char.IsLetterOrDigit(text[idx - 1]) && text[idx - 1] != '-';
            int end = idx + word.Length;
            bool rightOk = end >= text.Length || !char.IsLetterOrDigit(text[end]) && text[end] != '-';
            if (leftOk && rightOk) return true;
            idx = end;
        }
        return false;
    }

    private static int FindTopLevelChar(string s, int start, char target)
    {
        char quote = '\0';
        for (int i = start; i < s.Length; i++)
        {
            char c = s[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < s.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '"' or '\'') { quote = c; continue; }
            if (c == target) return i;
        }
        return -1;
    }

    private static int FindMatchingBrace(string s, int openIndex)
    {
        int depth = 0;
        char quote = '\0';
        for (int i = openIndex; i < s.Length; i++)
        {
            char c = s[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < s.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '"' or '\'') { quote = c; continue; }
            if (c == '{') depth++;
            else if (c == '}')
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    private static List<string> SplitTopLevel(string s, char separator)
    {
        var result = new List<string>();
        int parenDepth = 0;
        int start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '(') parenDepth++;
            else if (c == ')' && parenDepth > 0) parenDepth--;
            else if (c == separator && parenDepth == 0)
            {
                string part = s[start..i].Trim();
                if (part.Length > 0) result.Add(part);
                start = i + 1;
            }
        }
        string tail = s[start..].Trim();
        if (tail.Length > 0) result.Add(tail);
        return result;
    }

    private void ParseAtPageDeclarations(string body)
    {
        foreach (CssDeclaration decl in ParseDeclarations(body))
        {
            string p = decl.Property.ToLowerInvariant();
            string val = decl.Value;
            if (p == "size")
            {
                string[] parts = val.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                bool landscape = Array.Exists(parts, static t => t.Equals("landscape", StringComparison.OrdinalIgnoreCase));
                if (Array.Exists(parts, static t => t.Equals("letter", StringComparison.OrdinalIgnoreCase)))
                {
                    PageConfig.WidthPt = landscape ? 792.0 : 612.0;
                    PageConfig.HeightPt = landscape ? 612.0 : 792.0;
                }
                else if (Array.Exists(parts, static t => t.Equals("a4", StringComparison.OrdinalIgnoreCase)))
                {
                    PageConfig.WidthPt = landscape ? 841.89 : 595.28;
                    PageConfig.HeightPt = landscape ? 595.28 : 841.89;
                }
                else if (parts.Length >= 2 &&
                         HtmlCssComputedStyle.TryParseLengthPt(parts[0], 10.5, 10.5, 595.28, out double w) &&
                         HtmlCssComputedStyle.TryParseLengthPt(parts[1], 10.5, 10.5, 841.89, out double h) &&
                         double.IsFinite(w) && double.IsFinite(h) &&
                         w > 36 && h > 36)
                {
                    PageConfig.WidthPt = w;
                    PageConfig.HeightPt = h;
                }
            }
            else if (p == "margin")
            {
                var tmp = new HtmlCssComputedStyle
                {
                    MarginTopPt = double.NaN,
                    MarginRightPt = double.NaN,
                    MarginBottomPt = double.NaN,
                    MarginLeftPt = double.NaN
                };
                tmp.ApplyDeclaration("margin", val, 10.5, 10.5, 595.28);
                if (double.IsFinite(tmp.MarginTopPt) && double.IsFinite(tmp.MarginRightPt) &&
                    double.IsFinite(tmp.MarginBottomPt) && double.IsFinite(tmp.MarginLeftPt))
                {
                    PageConfig.MarginTopPt = tmp.MarginTopPt;
                    PageConfig.MarginRightPt = tmp.MarginRightPt;
                    PageConfig.MarginBottomPt = tmp.MarginBottomPt;
                    PageConfig.MarginLeftPt = tmp.MarginLeftPt;
                }
            }
            else if (p is "margin-top" or "margin-right" or "margin-bottom" or "margin-left" &&
                     HtmlCssComputedStyle.TryParseLengthPt(val, 10.5, 10.5, 595.28, out double m) &&
                     double.IsFinite(m))
            {
                if (p == "margin-top") PageConfig.MarginTopPt = Math.Max(0.0, m);
                else if (p == "margin-right") PageConfig.MarginRightPt = Math.Max(0.0, m);
                else if (p == "margin-bottom") PageConfig.MarginBottomPt = Math.Max(0.0, m);
                else PageConfig.MarginLeftPt = Math.Max(0.0, m);
            }
        }
    }

    private static bool TryParseSelectorChain(
        string selector,
        out List<SelectorSegment> chain,
        out int idCount,
        out int classCount,
        out int tagCount)
    {
        chain = [];
        idCount = 0;
        classCount = 0;
        tagCount = 0;

        List<string> tokens = SplitSelectorTokens(selector);
        bool nextDirectChild = false;

        foreach (string tok in tokens)
        {
            if (tok == ">")
            {
                if (chain.Count == 0 || nextDirectChild)
                    return false;
                nextDirectChild = true;
                continue;
            }

            if (tok is "+" or "~")
                return false;

            if (!TryParseSingleCompoundSelector(tok, nextDirectChild, out SelectorSegment? seg, out int iCnt, out int cCnt, out int tCnt) || seg is null)
                return false;

            chain.Add(seg);
            idCount += iCnt;
            classCount += cCnt;
            tagCount += tCnt;
            nextDirectChild = false;
        }

        return chain.Count > 0 && !nextDirectChild;
    }

    private static List<string> SplitSelectorTokens(string selector)
    {
        var tokens = new List<string>();
        int parenDepth = 0;
        int start = -1;
        for (int i = 0; i < selector.Length; i++)
        {
            char c = selector[i];
            if (c == '(')
            {
                if (start < 0) start = i;
                parenDepth++;
            }
            else if (c == ')')
            {
                if (parenDepth > 0) parenDepth--;
                if (start < 0) start = i;
            }
            else if (parenDepth == 0 && (char.IsWhiteSpace(c) || c is '>' or '+' or '~'))
            {
                if (start >= 0)
                {
                    tokens.Add(selector[start..i]);
                    start = -1;
                }
                if (c is '>' or '+' or '~')
                    tokens.Add(c.ToString());
            }
            else
            {
                if (start < 0) start = i;
            }
        }
        if (start >= 0) tokens.Add(selector[start..]);
        return tokens;
    }

    private static bool TryParseSingleCompoundSelector(
        string token,
        bool directChild,
        out SelectorSegment? seg,
        out int idCount,
        out int classCount,
        out int tagCount,
        bool allowNegation = true)
    {
        string? tag = null;
        string? id = null;
        var classes = new List<string>();
        bool requireFirstChild = false;
        bool requireLastChild = false;
        SelectorSegment? negated = null;
        idCount = 0; classCount = 0; tagCount = 0;
        seg = null;

        if (string.IsNullOrEmpty(token)) return false;

        int colonIdx = token.IndexOf(':');
        string basePart = colonIdx >= 0 ? token[..colonIdx] : token;
        string pseudoPart = colonIdx >= 0 ? token[colonIdx..] : string.Empty;

        if (pseudoPart.Length > 0)
        {
            int p = 0;
            while (p < pseudoPart.Length)
            {
                if (pseudoPart[p] != ':') return false;
                if (p + 1 < pseudoPart.Length && pseudoPart[p + 1] == ':')
                    return false; // Reject pseudo-elements (::before, ::after, etc.)

                p++;
                int nameStart = p;
                while (p < pseudoPart.Length && pseudoPart[p] is not (':' or '(')) p++;
                string pseudoName = pseudoPart[nameStart..p].Trim().ToLowerInvariant();
                string? pseudoArg = null;

                if (p < pseudoPart.Length && pseudoPart[p] == '(')
                {
                    int depth = 1;
                    int argStart = ++p;
                    while (p < pseudoPart.Length && depth > 0)
                    {
                        if (pseudoPart[p] == '(') depth++;
                        else if (pseudoPart[p] == ')') depth--;
                        p++;
                    }
                    if (depth != 0) return false;
                    pseudoArg = pseudoPart[argStart..(p - 1)].Trim();
                }

                if (pseudoName == "first-child" && pseudoArg is null)
                {
                    requireFirstChild = true;
                    classCount++;
                }
                else if (pseudoName == "last-child" && pseudoArg is null)
                {
                    requireLastChild = true;
                    classCount++;
                }
                else if (pseudoName == "not" && allowNegation && !string.IsNullOrWhiteSpace(pseudoArg) && negated is null)
                {
                    if (!TryParseSingleCompoundSelector(pseudoArg, directChild: false, out SelectorSegment? negSeg, out int ni, out int nc, out int nt, allowNegation: false) || negSeg is null)
                        return false;
                    negated = negSeg;
                    idCount += ni;
                    classCount += nc;
                    tagCount += nt;
                }
                else
                {
                    // Reject dynamic/unsupported pseudo-classes (:hover, :active, :focus, :visited, etc.)
                    return false;
                }
            }
        }

        if (basePart.Length == 0 && !requireFirstChild && !requireLastChild && negated is null)
            return false;

        int i = 0;
        while (i < basePart.Length)
        {
            char prefix = basePart[i];
            if (prefix is '#' or '.')
            {
                i++;
                int start = i;
                while (i < basePart.Length && basePart[i] is not ('#' or '.')) i++;
                string name = basePart[start..i];
                if (name.Length == 0) return false;
                if (prefix == '#') { id = name; idCount++; }
                else { classes.Add(name); classCount++; }
            }
            else
            {
                int start = i;
                while (i < basePart.Length && basePart[i] is not ('#' or '.')) i++;
                string t = basePart[start..i];
                if (t != "*") { tag = t.ToLowerInvariant(); tagCount++; }
            }
        }

        seg = new SelectorSegment(tag, id, classes, directChild, requireFirstChild, requireLastChild, negated);
        return true;
    }

    private static bool MatchesSelectorChain(
        HtmlElementNode el,
        IReadOnlyList<HtmlElementNode> ancestors,
        List<SelectorSegment> chain)
    {
        if (chain.Count == 0)
            return false;

        int segIdx = chain.Count - 1;
        HtmlElementNode? elParent = ancestors.Count > 0 ? ancestors[^1] : el.Parent;
        if (!MatchesSegment(el, elParent, chain[segIdx]))
            return false;

        int ancIdx = ancestors.Count - 1;
        while (segIdx > 0 && chain[segIdx].DirectChildOfPrevious)
        {
            segIdx--;
            if (ancIdx < 0)
                return false;
            HtmlElementNode? ancParent = ancIdx > 0 ? ancestors[ancIdx - 1] : ancestors[ancIdx].Parent;
            if (!MatchesSegment(ancestors[ancIdx], ancParent, chain[segIdx]))
                return false;
            ancIdx--;
        }

        return MatchesDescendantBlocks(ancestors, chain, segIdx, ancIdx);
    }

    private static bool MatchesDescendantBlocks(
        IReadOnlyList<HtmlElementNode> ancestors,
        List<SelectorSegment> chain,
        int matchedSegIdx,
        int ancIdx)
    {
        if (matchedSegIdx == 0)
            return true;

        // Backtrack across all candidate ancestors for the rigid '>' block preceding the descendant combinator.
        int blockEndSegIdx = matchedSegIdx - 1;
        int blockStartSegIdx = blockEndSegIdx;
        while (blockStartSegIdx > 0 && chain[blockStartSegIdx].DirectChildOfPrevious)
            blockStartSegIdx--;

        int blockLen = blockEndSegIdx - blockStartSegIdx + 1;
        for (int candidateIdx = ancIdx; candidateIdx >= blockLen - 1; candidateIdx--)
        {
            bool blockMatched = true;
            for (int offset = 0; offset < blockLen; offset++)
            {
                int sIdx = blockEndSegIdx - offset;
                int aIdx = candidateIdx - offset;
                HtmlElementNode? aParent = aIdx > 0 ? ancestors[aIdx - 1] : ancestors[aIdx].Parent;
                if (!MatchesSegment(ancestors[aIdx], aParent, chain[sIdx]))
                {
                    blockMatched = false;
                    break;
                }
            }

            if (blockMatched)
                return MatchesDescendantBlocks(ancestors, chain, blockStartSegIdx, candidateIdx - blockLen);
        }

        return false;
    }

    private static bool MatchesSegment(HtmlElementNode el, HtmlElementNode? parent, SelectorSegment seg)
    {
        if (seg.Tag is not null && !string.Equals(el.TagName, seg.Tag, StringComparison.OrdinalIgnoreCase))
            return false;
        if (seg.Id is not null && !string.Equals(el.Id, seg.Id, StringComparison.OrdinalIgnoreCase))
            return false;
        foreach (string cls in seg.Classes)
        {
            if (!el.HasClass(cls))
                return false;
        }
        if (seg.RequireFirstChild)
        {
            if (parent is null) return false;
            HtmlElementNode? firstEl = null;
            foreach (HtmlNode child in parent.Children)
            {
                if (child is HtmlElementNode ce) { firstEl = ce; break; }
            }
            if (!ReferenceEquals(firstEl, el)) return false;
        }
        if (seg.RequireLastChild)
        {
            if (parent is null) return false;
            HtmlElementNode? lastEl = null;
            for (int k = parent.Children.Count - 1; k >= 0; k--)
            {
                if (parent.Children[k] is HtmlElementNode ce) { lastEl = ce; break; }
            }
            if (!ReferenceEquals(lastEl, el)) return false;
        }
        if (seg.Negated is not null && MatchesSegment(el, parent, seg.Negated))
            return false;
        return true;
    }

    internal static List<string> SplitDeclarationItems(string body)
    {
        var items = new List<string>();
        int parenDepth = 0;
        char quote = '\0';
        int start = 0;

        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < body.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '"' or '\'') { quote = c; continue; }
            if (c == '(') { parenDepth++; continue; }
            if (c == ')' && parenDepth > 0) { parenDepth--; continue; }
            if (c == ';' && parenDepth == 0)
            {
                string part = body[start..i].Trim();
                if (part.Length > 0) items.Add(part);
                start = i + 1;
            }
        }

        string tail = body[start..].Trim();
        if (tail.Length > 0) items.Add(tail);
        return items;
    }

    private static List<CssDeclaration> ParseDeclarations(string body)
    {
        var list = new List<CssDeclaration>();
        foreach (string item in SplitDeclarationItems(body))
        {
            int colon = FindTopLevelChar(item, 0, ':');
            if (colon <= 0) continue;
            string prop = item[..colon].Trim();
            string rawVal = item[(colon + 1)..].Trim();
            if (prop.Length == 0 || rawVal.Length == 0) continue;

            bool isImportant = false;
            int impIdx = rawVal.IndexOf("!important", StringComparison.OrdinalIgnoreCase);
            if (impIdx >= 0)
            {
                isImportant = true;
                rawVal = rawVal[..impIdx].Trim();
            }

            if (rawVal.Length > 0)
                list.Add(new CssDeclaration(prop, rawVal, isImportant));
        }
        return list;
    }

    private static void CollectStyleElements(HtmlElementNode node, StringBuilder sb)
    {
        if (node.TagName == "style" && !string.IsNullOrWhiteSpace(node.RawInnerText))
        {
            sb.Append(node.RawInnerText).Append('\n');
            return;
        }
        foreach (HtmlNode child in node.Children)
        {
            if (child is HtmlElementNode ce)
                CollectStyleElements(ce, sb);
        }
    }

    private static string StripComments(string css)
    {
        if (!css.Contains("/*", StringComparison.Ordinal)) return css;
        var sb = new StringBuilder(css.Length);
        int i = 0;
        while (i < css.Length)
        {
            int start = css.IndexOf("/*", i, StringComparison.Ordinal);
            if (start < 0) { sb.Append(css, i, css.Length - i); break; }
            sb.Append(css, i, start - i);
            int end = css.IndexOf("*/", start + 2, StringComparison.Ordinal);
            if (end < 0) break;
            i = end + 2;
        }
        return sb.ToString();
    }
}
