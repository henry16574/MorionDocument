using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Templates;

/// <summary>
/// Core NativeAOT-safe Mustache-style expression parser, scope resolver, and split-run expander
/// powering <c>WordTemplateEditor.BindData(TemplateDataModel, TemplateBindOptions?)</c>
/// and <c>PresentationTemplateEditor.BindData(TemplateDataModel, TemplateBindOptions?)</c>.
/// </summary>
public static class TemplateDataBinder
{
    internal enum TokenKind
    {
        Scalar = 0,
        Image = 1,
        SectionOpen = 2,
        InvertedSectionOpen = 3,
        SectionClose = 4
    }

    internal readonly record struct TagToken(
        TokenKind Kind,
        int Start,
        int Length,
        string Expression,
        double? ImageWidthInches = null,
        double? ImageHeightInches = null);

    internal sealed class BindingScope
    {
        public BindingScope(
            TemplateDataModel? objectScope,
            BindingScope? parent = null,
            TemplateDataValue? currentValue = null,
            int? loopIndex = null,
            int? loopCount = null)
        {
            ObjectScope = objectScope;
            Parent = parent;
            CurrentValue = currentValue;
            LoopIndex = loopIndex;
            LoopCount = loopCount;
        }

        public TemplateDataModel? ObjectScope { get; }
        public BindingScope? Parent { get; }
        public TemplateDataValue? CurrentValue { get; }
        public int? LoopIndex { get; }
        public int? LoopCount { get; }

        public bool TryResolve(ReadOnlySpan<char> path, out TemplateDataValue value)
        {
            ReadOnlySpan<char> trimmed = path.Trim();
            if (trimmed.IsEmpty)
            {
                value = TemplateDataValue.Null;
                return false;
            }

            if (trimmed.Length == 1 && trimmed[0] == '.')
            {
                if (CurrentValue is not null)
                {
                    value = CurrentValue;
                    return true;
                }

                if (ObjectScope is not null)
                {
                    value = TemplateDataValue.FromObject(ObjectScope);
                    return true;
                }

                value = TemplateDataValue.Null;
                return false;
            }

            if (trimmed[0] == '@')
            {
                if (TryResolveLoopMeta(trimmed, out value))
                {
                    return true;
                }
            }

            for (BindingScope? cur = this; cur is not null; cur = cur.Parent)
            {
                if (cur.ObjectScope is not null && cur.ObjectScope.TryResolve(trimmed, out value))
                {
                    return true;
                }
            }

            value = TemplateDataValue.Null;
            return false;
        }

        private bool TryResolveLoopMeta(ReadOnlySpan<char> key, out TemplateDataValue value)
        {
            for (BindingScope? cur = this; cur is not null; cur = cur.Parent)
            {
                if (!cur.LoopIndex.HasValue || !cur.LoopCount.HasValue)
                {
                    continue;
                }

                int idx = cur.LoopIndex.Value;
                int count = cur.LoopCount.Value;
                if (key.Equals("@index", StringComparison.OrdinalIgnoreCase))
                {
                    value = TemplateDataValue.FromNumber(idx, idx.ToString(CultureInfo.InvariantCulture));
                    return true;
                }

                if (key.Equals("@number", StringComparison.OrdinalIgnoreCase))
                {
                    int num = idx + 1;
                    value = TemplateDataValue.FromNumber(num, num.ToString(CultureInfo.InvariantCulture));
                    return true;
                }

                if (key.Equals("@first", StringComparison.OrdinalIgnoreCase))
                {
                    value = TemplateDataValue.FromBoolean(idx == 0);
                    return true;
                }

                if (key.Equals("@last", StringComparison.OrdinalIgnoreCase))
                {
                    value = TemplateDataValue.FromBoolean(idx == count - 1);
                    return true;
                }
            }

            value = TemplateDataValue.Null;
            return false;
        }
    }

    private readonly record struct InlineEdit(int Start, int Length, string Replacement);

    /// <summary>
    /// Expands Mustache-style scalar (<c>{{Key}}</c>), conditional (<c>{{#Flag}}...{{/Flag}}</c>),
    /// inverted (<c>{{^Empty}}...{{/Empty}}</c>), and inline list (<c>{{#Items}}...{{/Items}}</c>) expressions
    /// against <paramref name="data"/> without reflection.
    /// </summary>
    /// <param name="template">Input text containing Mustache tags.</param>
    /// <param name="data">Strongly-typed data model supplying binding values.</param>
    /// <param name="options">Optional binding options.</param>
    /// <returns>The expanded text string.</returns>
    public static string RenderText(string template, TemplateDataModel data, TemplateBindOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(data);
        if (!ContainsTag(template.AsSpan()))
        {
            return template;
        }

        var scope = new BindingScope(data);
        return ExpandTextCore(template, scope, options ?? new TemplateBindOptions(), preserveImageTags: false);
    }

    internal static bool ContainsTag(ReadOnlySpan<char> text) =>
        text.IndexOf("{{", StringComparison.Ordinal) >= 0;

    internal static List<TagToken> ScanTags(ReadOnlySpan<char> text)
    {
        var tokens = new List<TagToken>();
        int pos = 0;
        while (pos < text.Length)
        {
            int relOpen = text[pos..].IndexOf("{{", StringComparison.Ordinal);
            if (relOpen < 0)
            {
                break;
            }

            int open = pos + relOpen;
            int contentStart = open + 2;
            int relClose = contentStart < text.Length
                ? text[contentStart..].IndexOf("}}", StringComparison.Ordinal)
                : -1;
            if (relClose < 0)
            {
                break;
            }

            int close = contentStart + relClose;
            ReadOnlySpan<char> rawInner = text[contentStart..close].Trim();
            int totalLen = (close + 2) - open;
            if (!rawInner.IsEmpty)
            {
                tokens.Add(ParseTagToken(rawInner, open, totalLen));
            }

            pos = close + 2;
        }

        return tokens;
    }

    internal static bool TryParseStandaloneTag(ReadOnlySpan<char> text, out TagToken token)
    {
        ReadOnlySpan<char> trimmed = text.Trim();
        if (trimmed.Length >= 5 &&
            trimmed.StartsWith("{{", StringComparison.Ordinal) &&
            trimmed.EndsWith("}}", StringComparison.Ordinal))
        {
            ReadOnlySpan<char> inner = trimmed[2..^2];
            if (inner.IndexOf("{{", StringComparison.Ordinal) < 0 &&
                inner.IndexOf("}}", StringComparison.Ordinal) < 0)
            {
                ReadOnlySpan<char> expr = inner.Trim();
                if (!expr.IsEmpty)
                {
                    token = ParseTagToken(expr, 0, trimmed.Length);
                    return true;
                }
            }
        }

        token = default;
        return false;
    }

    internal static bool TryFindUnclosedSectionOpen(string text, out TagToken openToken)
    {
        if (!HasAnySectionOpenPrefix(text.AsSpan()))
        {
            openToken = default;
            return false;
        }

        List<TagToken> tags = ScanTags(text.AsSpan());
        var stack = new Stack<TagToken>();
        foreach (TagToken tag in tags)
        {
            if (tag.Kind is TokenKind.SectionOpen or TokenKind.InvertedSectionOpen)
            {
                stack.Push(tag);
            }
            else if (tag.Kind == TokenKind.SectionClose)
            {
                if (stack.Count > 0 && string.Equals(stack.Peek().Expression, tag.Expression, StringComparison.OrdinalIgnoreCase))
                {
                    stack.Pop();
                }
            }
        }

        if (stack.Count > 0)
        {
            // Return the outermost unclosed opening tag in reading order.
            TagToken outermost = default;
            while (stack.Count > 0)
            {
                outermost = stack.Pop();
            }

            openToken = outermost;
            return true;
        }

        openToken = default;
        return false;
    }

    internal static bool TryFindClosingTag(string text, string sectionName, out TagToken closeToken)
    {
        List<TagToken> tags = ScanTags(text.AsSpan());
        int depth = 0;
        foreach (TagToken tag in tags)
        {
            if (tag.Kind is TokenKind.SectionOpen or TokenKind.InvertedSectionOpen &&
                string.Equals(tag.Expression, sectionName, StringComparison.OrdinalIgnoreCase))
            {
                depth++;
            }
            else if (tag.Kind == TokenKind.SectionClose &&
                     string.Equals(tag.Expression, sectionName, StringComparison.OrdinalIgnoreCase))
            {
                if (depth == 0)
                {
                    closeToken = tag;
                    return true;
                }

                depth--;
            }
        }

        closeToken = default;
        return false;
    }

    internal static List<BindingScope> ExpandSectionScopes(
        TokenKind sectionKind,
        string expression,
        BindingScope parentScope)
    {
        bool found = parentScope.TryResolve(expression.AsSpan(), out TemplateDataValue resolved);
        if (sectionKind == TokenKind.InvertedSectionOpen)
        {
            bool isTruthy = found && resolved.IsTruthy;
            return isTruthy ? [] : [parentScope];
        }

        if (!found || !resolved.IsTruthy)
        {
            return [];
        }

        if (resolved.Kind == TemplateValueKind.List && resolved.ListValue is { Count: > 0 } list)
        {
            var scopes = new List<BindingScope>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                TemplateDataValue item = list[i];
                TemplateDataModel? itemObj = item.Kind == TemplateValueKind.Object ? item.ObjectValue : null;
                scopes.Add(new BindingScope(itemObj, parentScope, item, loopIndex: i, loopCount: list.Count));
            }

            return scopes;
        }

        if (resolved.Kind == TemplateValueKind.Object && resolved.ObjectValue is not null)
        {
            return [new BindingScope(resolved.ObjectValue, parentScope, resolved)];
        }

        return [parentScope];
    }

    private static bool HasAnySectionOpenPrefix(ReadOnlySpan<char> span)
    {
        int pos = 0;
        while (pos < span.Length)
        {
            int rel = span[pos..].IndexOf("{{", StringComparison.Ordinal);
            if (rel < 0)
            {
                return false;
            }

            int i = pos + rel + 2;
            while (i < span.Length && char.IsWhiteSpace(span[i]))
            {
                i++;
            }

            if (i < span.Length && span[i] is '#' or '^')
            {
                return true;
            }

            pos += rel + 2;
        }

        return false;
    }

    private static bool TryGetSoleDirectTextElement(
        XElement paragraph,
        XName runName,
        XName textName,
        out XElement? soleText)
    {
        soleText = null;
        XElement? soleRun = null;
        foreach (XElement child in paragraph.Elements())
        {
            if (child.Name == runName)
            {
                if (soleRun is not null)
                {
                    return false;
                }

                soleRun = child;
            }
            else if (child.Name.LocalName is not ("pPr" or "endParaRPr"))
            {
                return false;
            }
        }

        if (soleRun is null)
        {
            return false;
        }

        foreach (XElement rc in soleRun.Elements())
        {
            if (rc.Name == textName)
            {
                if (soleText is not null)
                {
                    return false;
                }

                soleText = rc;
            }
            else if (rc.Name.LocalName != "rPr")
            {
                return false;
            }
        }

        return soleText is not null;
    }

    internal static void BindParagraphInline(
        XElement paragraph,
        XName runName,
        XName textName,
        BindingScope scope,
        TemplateBindOptions options,
        bool preserveImageTags)
    {
        if (!preserveImageTags &&
            TryGetSoleDirectTextElement(paragraph, runName, textName, out XElement? soleText) &&
            soleText is not null)
        {
            string raw = soleText.Value;
            if (raw.Length >= 5 &&
                raw[0] == '{' && raw[1] == '{' &&
                raw[^2] == '}' && raw[^1] == '}')
            {
                ReadOnlySpan<char> inner = raw.AsSpan(2, raw.Length - 4);
                if (inner.IndexOf("{{", StringComparison.Ordinal) < 0 &&
                    inner.IndexOf("}}", StringComparison.Ordinal) < 0)
                {
                    ReadOnlySpan<char> expr = inner.Trim();
                    if (!expr.IsEmpty &&
                        expr[0] is not ('#' or '^' or '/') &&
                        !expr.StartsWith("image:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (scope.TryResolve(expr, out TemplateDataValue resolved))
                        {
                            TemplateXmlHelpers.SetTextPreservingWhitespace(soleText, resolved.ToDisplayString());
                        }
                        else if (options.RemoveUnmatchedTags)
                        {
                            TemplateXmlHelpers.SetTextPreservingWhitespace(soleText, string.Empty);
                        }

                        return;
                    }
                }
            }
        }

        List<XElement> textElements = CollectDirectTextElements(paragraph, runName, textName);
        if (textElements.Count == 0)
        {
            return;
        }

        (string fullText, int[] starts, string[] values) = BuildTextMap(textElements);
        if (!ContainsTag(fullText.AsSpan()))
        {
            return;
        }

        List<TagToken> tags = ScanTags(fullText.AsSpan());
        if (tags.Count == 0)
        {
            return;
        }

        var edits = new List<InlineEdit>();
        CollectInlineEdits(fullText, tags, 0, tags.Count, scope, options, preserveImageTags, edits);
        if (edits.Count == 0)
        {
            return;
        }

        edits.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (int i = edits.Count - 1; i >= 0; i--)
        {
            ApplyEdit(starts, values, edits[i].Start, edits[i].Length, edits[i].Replacement);
        }

        for (int i = 0; i < textElements.Count; i++)
        {
            TemplateXmlHelpers.SetTextPreservingWhitespace(textElements[i], values[i]);
        }
    }

    internal static void StripTagRangeFromParagraph(
        XElement paragraph,
        XName runName,
        XName textName,
        int start,
        int length)
    {
        if (length <= 0)
        {
            return;
        }

        List<XElement> textElements = CollectDirectTextElements(paragraph, runName, textName);
        if (textElements.Count == 0)
        {
            return;
        }

        (_, int[] starts, string[] values) = BuildTextMap(textElements);
        ApplyEdit(starts, values, start, length, string.Empty);
        for (int i = 0; i < textElements.Count; i++)
        {
            TemplateXmlHelpers.SetTextPreservingWhitespace(textElements[i], values[i]);
        }
    }

    internal static string ReadParagraphText(XElement paragraph, XName textName)
    {
        string? first = null;
        StringBuilder? sb = null;
        foreach (XElement t in paragraph.Descendants(textName))
        {
            string val = t.Value;
            if (val.Length == 0)
            {
                continue;
            }

            if (first is null)
            {
                first = val;
            }
            else
            {
                sb ??= new StringBuilder(first.Length + val.Length + 16).Append(first);
                sb.Append(val);
            }
        }

        return sb is not null ? sb.ToString() : (first ?? string.Empty);
    }

    internal static List<XElement> CollectDirectTextElements(XElement container, XName runName, XName textName)
    {
        var result = new List<XElement>();
        CollectTextRecursive(container, container.Name, runName, textName, isRoot: true, result);
        return result;
    }

    private static void CollectTextRecursive(
        XElement current,
        XName containerName,
        XName runName,
        XName textName,
        bool isRoot,
        List<XElement> result)
    {
        foreach (XElement child in current.Elements())
        {
            if (!isRoot && child.Name == containerName)
            {
                continue;
            }

            if (child.Name == textName)
            {
                XName? parentName = child.Parent?.Name;
                if (parentName == runName || parentName?.LocalName == "fld")
                {
                    result.Add(child);
                }
            }
            else
            {
                CollectTextRecursive(child, containerName, runName, textName, isRoot: false, result);
            }
        }
    }

    private static void CollectInlineEdits(
        string fullText,
        List<TagToken> tags,
        int startIdx,
        int endIdx,
        BindingScope scope,
        TemplateBindOptions options,
        bool preserveImageTags,
        List<InlineEdit> edits)
    {
        int i = startIdx;
        while (i < endIdx)
        {
            TagToken tag = tags[i];
            if (tag.Kind == TokenKind.Scalar)
            {
                if (scope.TryResolve(tag.Expression.AsSpan(), out TemplateDataValue resolved))
                {
                    edits.Add(new InlineEdit(tag.Start, tag.Length, resolved.ToDisplayString()));
                }
                else if (options.RemoveUnmatchedTags)
                {
                    edits.Add(new InlineEdit(tag.Start, tag.Length, string.Empty));
                }

                i++;
                continue;
            }

            if (tag.Kind == TokenKind.Image)
            {
                if (!preserveImageTags && options.RemoveUnmatchedTags)
                {
                    edits.Add(new InlineEdit(tag.Start, tag.Length, string.Empty));
                }

                i++;
                continue;
            }

            if (tag.Kind is TokenKind.SectionOpen or TokenKind.InvertedSectionOpen)
            {
                int closeIdx = FindMatchingCloseIndex(tags, i, endIdx);
                if (closeIdx < 0)
                {
                    // Unmatched section open tag within this paragraph.
                    if (options.RemoveUnmatchedTags)
                    {
                        edits.Add(new InlineEdit(tag.Start, tag.Length, string.Empty));
                    }

                    i++;
                    continue;
                }

                TagToken closeTag = tags[closeIdx];
                List<BindingScope> childScopes = ExpandSectionScopes(tag.Kind, tag.Expression, scope);
                if (childScopes.Count == 0)
                {
                    int spanLen = (closeTag.Start + closeTag.Length) - tag.Start;
                    edits.Add(new InlineEdit(tag.Start, spanLen, string.Empty));
                }
                else if (childScopes.Count == 1)
                {
                    // Strip only the opening and closing tags so inner runs retain their individual formatting.
                    edits.Add(new InlineEdit(tag.Start, tag.Length, string.Empty));
                    CollectInlineEdits(fullText, tags, i + 1, closeIdx, childScopes[0], options, preserveImageTags, edits);
                    edits.Add(new InlineEdit(closeTag.Start, closeTag.Length, string.Empty));
                }
                else
                {
                    // Inline list repetition inside a single paragraph: expand the inner template N times.
                    int bodyStart = tag.Start + tag.Length;
                    string innerTemplate = fullText[bodyStart..closeTag.Start];
                    var expanded = new StringBuilder(innerTemplate.Length * childScopes.Count);
                    foreach (BindingScope itemScope in childScopes)
                    {
                        expanded.Append(ExpandTextCore(innerTemplate, itemScope, options, preserveImageTags));
                    }

                    int spanLen = (closeTag.Start + closeTag.Length) - tag.Start;
                    edits.Add(new InlineEdit(tag.Start, spanLen, expanded.ToString()));
                }

                i = closeIdx + 1;
                continue;
            }

            // Stray closing tag.
            if (options.RemoveUnmatchedTags)
            {
                edits.Add(new InlineEdit(tag.Start, tag.Length, string.Empty));
            }

            i++;
        }
    }

    private static string ExpandTextCore(
        string text,
        BindingScope scope,
        TemplateBindOptions options,
        bool preserveImageTags)
    {
        if (!ContainsTag(text.AsSpan()))
        {
            return text;
        }

        List<TagToken> tags = ScanTags(text.AsSpan());
        if (tags.Count == 0)
        {
            return text;
        }

        var sb = new StringBuilder(text.Length);
        ExpandRangeToBuilder(text, tags, 0, tags.Count, 0, text.Length, scope, options, preserveImageTags, sb);
        return sb.ToString();
    }

    private static void ExpandRangeToBuilder(
        string text,
        List<TagToken> tags,
        int tagStartIdx,
        int tagEndIdx,
        int charStart,
        int charEnd,
        BindingScope scope,
        TemplateBindOptions options,
        bool preserveImageTags,
        StringBuilder sb)
    {
        int cursor = charStart;
        int i = tagStartIdx;
        while (i < tagEndIdx)
        {
            TagToken tag = tags[i];
            if (tag.Start > cursor)
            {
                sb.Append(text, cursor, tag.Start - cursor);
            }

            if (tag.Kind == TokenKind.Scalar)
            {
                if (scope.TryResolve(tag.Expression.AsSpan(), out TemplateDataValue resolved))
                {
                    sb.Append(resolved.ToDisplayString());
                }
                else if (!options.RemoveUnmatchedTags)
                {
                    sb.Append(text, tag.Start, tag.Length);
                }

                cursor = tag.Start + tag.Length;
                i++;
                continue;
            }

            if (tag.Kind == TokenKind.Image)
            {
                if (preserveImageTags || !options.RemoveUnmatchedTags)
                {
                    sb.Append(text, tag.Start, tag.Length);
                }

                cursor = tag.Start + tag.Length;
                i++;
                continue;
            }

            if (tag.Kind is TokenKind.SectionOpen or TokenKind.InvertedSectionOpen)
            {
                int closeIdx = FindMatchingCloseIndex(tags, i, tagEndIdx);
                if (closeIdx < 0)
                {
                    if (!options.RemoveUnmatchedTags)
                    {
                        sb.Append(text, tag.Start, tag.Length);
                    }

                    cursor = tag.Start + tag.Length;
                    i++;
                    continue;
                }

                TagToken closeTag = tags[closeIdx];
                List<BindingScope> childScopes = ExpandSectionScopes(tag.Kind, tag.Expression, scope);
                int bodyCharStart = tag.Start + tag.Length;
                int bodyCharEnd = closeTag.Start;
                foreach (BindingScope childScope in childScopes)
                {
                    ExpandRangeToBuilder(
                        text, tags, i + 1, closeIdx, bodyCharStart, bodyCharEnd,
                        childScope, options, preserveImageTags, sb);
                }

                cursor = closeTag.Start + closeTag.Length;
                i = closeIdx + 1;
                continue;
            }

            if (!options.RemoveUnmatchedTags)
            {
                sb.Append(text, tag.Start, tag.Length);
            }

            cursor = tag.Start + tag.Length;
            i++;
        }

        if (charEnd > cursor)
        {
            sb.Append(text, cursor, charEnd - cursor);
        }
    }

    private static int FindMatchingCloseIndex(List<TagToken> tags, int openIdx, int endIdx)
    {
        string targetName = tags[openIdx].Expression;
        int depth = 0;
        for (int j = openIdx + 1; j < endIdx; j++)
        {
            TagToken candidate = tags[j];
            if (candidate.Kind is TokenKind.SectionOpen or TokenKind.InvertedSectionOpen &&
                string.Equals(candidate.Expression, targetName, StringComparison.OrdinalIgnoreCase))
            {
                depth++;
            }
            else if (candidate.Kind == TokenKind.SectionClose &&
                     string.Equals(candidate.Expression, targetName, StringComparison.OrdinalIgnoreCase))
            {
                if (depth == 0)
                {
                    return j;
                }

                depth--;
            }
        }

        return -1;
    }

    private static TagToken ParseTagToken(ReadOnlySpan<char> expr, int start, int length)
    {
        char first = expr[0];
        if (first == '#')
        {
            return new TagToken(TokenKind.SectionOpen, start, length, expr[1..].Trim().ToString());
        }

        if (first == '^')
        {
            return new TagToken(TokenKind.InvertedSectionOpen, start, length, expr[1..].Trim().ToString());
        }

        if (first == '/')
        {
            return new TagToken(TokenKind.SectionClose, start, length, expr[1..].Trim().ToString());
        }

        if (expr.StartsWith("image:", StringComparison.OrdinalIgnoreCase))
        {
            ReadOnlySpan<char> spec = expr[6..].Trim();
            double? widthIn = null;
            double? heightIn = null;
            int pipe = spec.IndexOf('|');
            if (pipe >= 0)
            {
                ParseImageDimensions(spec[(pipe + 1)..].Trim(), out widthIn, out heightIn);
                spec = spec[..pipe].Trim();
            }

            return new TagToken(TokenKind.Image, start, length, spec.ToString(), widthIn, heightIn);
        }

        return new TagToken(TokenKind.Scalar, start, length, expr.ToString());
    }

    private static void ParseImageDimensions(ReadOnlySpan<char> dimSpec, out double? widthIn, out double? heightIn)
    {
        widthIn = null;
        heightIn = null;
        if (dimSpec.IsEmpty)
        {
            return;
        }

        int xPos = dimSpec.IndexOfAny('x', 'X');
        if (xPos > 0)
        {
            if (double.TryParse(dimSpec[..xPos].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double w) && double.IsFinite(w) && w > 0)
            {
                widthIn = w;
            }

            if (double.TryParse(dimSpec[(xPos + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double h) && double.IsFinite(h) && h > 0)
            {
                heightIn = h;
            }
        }
        else if (double.TryParse(dimSpec, NumberStyles.Float, CultureInfo.InvariantCulture, out double wOnly) && double.IsFinite(wOnly) && wOnly > 0)
        {
            widthIn = wOnly;
        }
    }

    internal static (string FullText, int[] Starts, string[] Values) BuildTextMap(List<XElement> textElements)
    {
        int count = textElements.Count;
        if (count == 1)
        {
            string single = textElements[0].Value;
            return (single, [0], [single]);
        }

        var starts = new int[count];
        var values = new string[count];
        var sb = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            starts[i] = sb.Length;
            string val = textElements[i].Value;
            values[i] = val;
            sb.Append(val);
        }

        return (sb.ToString(), starts, values);
    }

    internal static void ApplyEdit(int[] starts, string[] values, int matchStart, int matchLength, string replacement)
    {
        int matchEnd = matchStart + matchLength;
        for (int i = 0; i < values.Length; i++)
        {
            int elemStart = starts[i];
            int elemLen = values[i].Length;
            int elemEnd = elemStart + elemLen;
            if (elemEnd <= matchStart || elemStart >= matchEnd)
            {
                continue;
            }

            int localStart = Math.Max(0, matchStart - elemStart);
            int localEnd = Math.Min(elemLen, matchEnd - elemStart);
            values[i] = elemStart <= matchStart
                ? string.Concat(values[i].AsSpan(0, localStart), replacement, values[i].AsSpan(localEnd))
                : values[i][localEnd..];
        }
    }

    internal static bool IsSingleOuterSectionSpan(string text, List<TagToken> tags)
    {
        if (tags.Count < 2 ||
            tags[0].Kind != TokenKind.SectionOpen ||
            tags[^1].Kind != TokenKind.SectionClose ||
            !string.Equals(tags[0].Expression, tags[^1].Expression, StringComparison.OrdinalIgnoreCase) ||
            !text.AsSpan(0, tags[0].Start).IsWhiteSpace() ||
            !text.AsSpan(tags[^1].Start + tags[^1].Length).IsWhiteSpace())
        {
            return false;
        }

        int depth = 0;
        for (int i = 1; i < tags.Count; i++)
        {
            if (tags[i].Kind is TokenKind.SectionOpen or TokenKind.InvertedSectionOpen &&
                string.Equals(tags[i].Expression, tags[0].Expression, StringComparison.OrdinalIgnoreCase))
            {
                depth++;
            }
            else if (tags[i].Kind == TokenKind.SectionClose &&
                     string.Equals(tags[i].Expression, tags[0].Expression, StringComparison.OrdinalIgnoreCase))
            {
                if (depth == 0)
                {
                    return i == tags.Count - 1;
                }

                depth--;
            }
        }

        return false;
    }
}
