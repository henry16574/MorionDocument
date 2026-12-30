using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Media;

namespace Morion.Document.Templates;

public sealed partial class WordTemplateEditor
{
    /// <summary>
    /// Evaluates Mustache-style declarative data bindings (<c>{{Key}}</c>, <c>{{Nested.Key}}</c>,
    /// <c>{{#Section}}...{{/Section}}</c>, <c>{{^Empty}}...{{/Empty}}</c>, table row loops,
    /// paragraph block loops, and <c>{{image:Logo}}</c> inline drawings) across the document body,
    /// headers, footers, and footnotes while preserving existing OOXML formatting and styles.
    /// </summary>
    /// <param name="data">Strongly-typed AOT-safe binding data model.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    /// <returns>This editor instance for fluent chaining.</returns>
    public WordTemplateEditor BindData(TemplateDataModel data, TemplateBindOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        TemplateBindOptions effectiveOptions = options ?? new TemplateBindOptions();
        var rootScope = new TemplateDataBinder.BindingScope(data);
        uint nextBookmarkId = FindMaxWordBookmarkId() + 1;
        uint nextDocPrId = GetNextDocPrId();

        foreach ((string partPath, XDocument doc) in GetTextTargetPartEntries())
        {
            XElement? root = doc.Root;
            if (root is null)
            {
                continue;
            }

            bool mayHaveTextBoxes = root.Descendants(W_txbxContent).Any();
            if (string.Equals(partPath, MainPartPath, StringComparison.OrdinalIgnoreCase))
            {
                XElement? body = root.Element(W_body);
                if (body is not null)
                {
                    BindWordContainer(body, partPath, rootScope, effectiveOptions, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes);
                }
            }
            else if (string.Equals(partPath, "word/footnotes.xml", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(partPath, "word/endnotes.xml", StringComparison.OrdinalIgnoreCase))
            {
                XName noteElemName = partPath.EndsWith("endnotes.xml", StringComparison.OrdinalIgnoreCase) ? (W + "endnote") : (W + "footnote");
                foreach (XElement fn in root.Elements(noteElemName))
                {
                    string? fnType = (string?)fn.Attribute(W_type);
                    if (fnType is "separator" or "continuationSeparator" or "continuationNotice")
                    {
                        continue;
                    }

                    BindWordContainer(fn, partPath, rootScope, effectiveOptions, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes);
                    if (fn.Element(W_p) is null)
                    {
                        fn.Add(new XElement(W_p));
                    }
                }
            }
            else if (string.Equals(partPath, "word/comments.xml", StringComparison.OrdinalIgnoreCase))
            {
                XName commentName = W + "comment";
                foreach (XElement cm in root.Elements(commentName))
                {
                    BindWordContainer(cm, partPath, rootScope, effectiveOptions, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes);
                    if (cm.Element(W_p) is null)
                    {
                        cm.Add(new XElement(W_p));
                    }
                }
            }
            else
            {
                BindWordContainer(root, partPath, rootScope, effectiveOptions, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes);
            }
        }

        return this;
    }

    /// <summary>
    /// Evaluates Mustache-style declarative data bindings configured via an inline <see cref="TemplateDataModel"/> callback.
    /// </summary>
    /// <param name="configure">Fluent callback populating the binding data model.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    /// <returns>This editor instance for fluent chaining.</returns>
    public WordTemplateEditor BindData(Action<TemplateDataModel> configure, TemplateBindOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(configure);
        TemplateDataModel model = TemplateDataModel.Create();
        configure(model);
        return BindData(model, options);
    }

    private IEnumerable<(string PartPath, XDocument Document)> GetTextTargetPartEntries()
    {
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (string.Equals(kvp.Key, MainPartPath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kvp.Key, "word/footnotes.xml", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kvp.Key, "word/endnotes.xml", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kvp.Key, "word/comments.xml", StringComparison.OrdinalIgnoreCase) ||
                (kvp.Key.StartsWith("word/header", StringComparison.OrdinalIgnoreCase) && kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) ||
                (kvp.Key.StartsWith("word/footer", StringComparison.OrdinalIgnoreCase) && kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            {
                yield return (kvp.Key, kvp.Value);
            }
        }
    }

    private void BindWordContainer(
        XElement container,
        string partPath,
        TemplateDataBinder.BindingScope scope,
        TemplateBindOptions options,
        ref uint nextBookmarkId,
        ref uint nextDocPrId,
        bool mayHaveTextBoxes = true)
    {
        // Fast path for single-paragraph table cells (avoids List<XElement> allocation per cell).
        if (!mayHaveTextBoxes &&
            container.FirstNode is XElement soleElem &&
            ReferenceEquals(soleElem, container.LastNode) &&
            soleElem.Name == W_p)
        {
            string soleText = ReadDirectWordParagraphText(soleElem);
            if (soleText.Length > 0 && TemplateDataBinder.ContainsTag(soleText.AsSpan()))
            {
                if (!TemplateDataBinder.TryFindUnclosedSectionOpen(soleText, out _))
                {
                    BindWordParagraphInlineAndImagesWithKnownText(soleElem, soleText, partPath, scope, options, ref nextDocPrId);
                    return;
                }
            }
            else
            {
                return;
            }
        }

        List<XElement> children = container.Elements().ToList();
        int i = 0;
        while (i < children.Count)
        {
            XElement elem = children[i];
            if (elem.Name == W_tbl)
            {
                BindWordTable(elem, partPath, scope, options, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes);
                i++;
                continue;
            }

            if (elem.Name == W_sdt)
            {
                if (elem.Element(W_sdtContent) is { } sdtContent)
                {
                    BindWordContainer(sdtContent, partPath, scope, options, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes);
                }

                i++;
                continue;
            }

            if (elem.Name != W_p)
            {
                i++;
                continue;
            }

            string pText = ReadDirectWordParagraphText(elem);

            // 1. Standalone block tag paragraph: {{#Sections}} ... {{/Sections}} or {{^Flag}} ... {{/Flag}}
            if (TemplateDataBinder.TryParseStandaloneTag(pText.AsSpan(), out TemplateDataBinder.TagToken openTag) &&
                openTag.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen)
            {
                int closeIdx = FindMatchingStandaloneBlockClose(children, i, openTag.Expression);
                if (closeIdx > i)
                {
                    ExpandWordBlockSlice(children, i, closeIdx, openTag, stripOuterMarkers: true, partPath, scope, options, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes);
                    i = closeIdx + 1;
                    continue;
                }
            }

            // 2. Cross-paragraph unclosed section tag: e.g. "Intro {{#Flag}}Start" ... "End{{/Flag}} Outro"
            if (TemplateDataBinder.TryFindUnclosedSectionOpen(pText, out TemplateDataBinder.TagToken crossOpen))
            {
                int closeIdx = FindMatchingCrossParagraphClose(children, i, crossOpen.Expression, out TemplateDataBinder.TagToken crossClose);
                if (closeIdx > i)
                {
                    ExpandWordCrossParagraphSection(children, i, closeIdx, crossOpen, crossClose, partPath, scope, options, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes);
                    i = closeIdx + 1;
                    continue;
                }
            }

            // 3. Normal paragraph: expand inline conditionals/scalars, inline {{image:Key}} drawings, and nested shape textboxes.
            if (pText.Length > 0)
            {
                BindWordParagraphInlineAndImagesWithKnownText(elem, pText, partPath, scope, options, ref nextDocPrId);
            }

            if (mayHaveTextBoxes)
            {
                List<XElement>? txbxList = null;
                foreach (XElement txbx in elem.Descendants(W_txbxContent))
                {
                    (txbxList ??= new List<XElement>(2)).Add(txbx);
                }

                if (txbxList is not null)
                {
                    for (int txIdx = 0; txIdx < txbxList.Count; txIdx++)
                    {
                        XElement txbx = txbxList[txIdx];
                        BindWordContainer(txbx, partPath, scope, options, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes: true);
                        if (txbx.Element(W_p) is null)
                        {
                            txbx.Add(new XElement(W_p));
                        }
                    }
                }
            }

            i++;
        }

        // ECMA-376 requires every <w:tc> to end with a <w:p>.
        if (container.Name == W_tc && (container.LastNode is not XElement lastElem || lastElem.Name != W_p))
        {
            container.Add(new XElement(W_p));
        }
    }

    internal static string ReadDirectWordParagraphText(XElement paragraph)
    {
        string? first = null;
        System.Text.StringBuilder? sb = null;

        foreach (XElement child in paragraph.Elements())
        {
            if (child.Name == W_r)
            {
                foreach (XElement rc in child.Elements(W_t))
                {
                    string val = rc.Value;
                    if (val.Length == 0) continue;
                    if (first is null)
                    {
                        first = val;
                    }
                    else
                    {
                        sb ??= new System.Text.StringBuilder(first.Length + val.Length + 16).Append(first);
                        sb.Append(val);
                    }
                }
            }
            else if (child.Name.LocalName is "hyperlink" or "smartTag" or "fldSimple" or "ins" or "sdt" or "customXml" or "dir" or "bdo")
            {
                return string.Concat(TemplateDataBinder.CollectDirectTextElements(paragraph, W_r, W_t).Select(t => t.Value));
            }
        }

        return sb is not null ? sb.ToString() : (first ?? string.Empty);
    }

    private void ExpandWordBlockSlice(
        List<XElement> children,
        int openIdx,
        int closeIdx,
        TemplateDataBinder.TagToken openTag,
        bool stripOuterMarkers,
        string partPath,
        TemplateDataBinder.BindingScope scope,
        TemplateBindOptions options,
        ref uint nextBookmarkId,
        ref uint nextDocPrId,
        bool mayHaveTextBoxes = true)
    {
        XElement anchor = children[openIdx];
        int templateStart = stripOuterMarkers ? openIdx + 1 : openIdx;
        int templateEnd = stripOuterMarkers ? closeIdx : closeIdx + 1;

        List<TemplateDataBinder.BindingScope> childScopes =
            TemplateDataBinder.ExpandSectionScopes(openTag.Kind, openTag.Expression, scope);

        foreach (TemplateDataBinder.BindingScope childScope in childScopes)
        {
            var tempContainer = new XElement(W + "body");
            for (int k = templateStart; k < templateEnd; k++)
            {
                var cloned = new XElement(children[k]);
                RemapClonedWordIds(cloned, ref nextBookmarkId, ref nextDocPrId);
                tempContainer.Add(cloned);
            }

            BindWordContainer(tempContainer, partPath, childScope, options, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes);
            foreach (XElement rendered in tempContainer.Elements().ToList())
            {
                rendered.Remove();
                anchor.AddBeforeSelf(rendered);
            }
        }

        for (int k = openIdx; k <= closeIdx; k++)
        {
            RemoveWordElementSafely(children[k]);
        }
    }

    private void ExpandWordCrossParagraphSection(
        List<XElement> children,
        int openIdx,
        int closeIdx,
        TemplateDataBinder.TagToken openTag,
        TemplateDataBinder.TagToken closeTag,
        string partPath,
        TemplateDataBinder.BindingScope scope,
        TemplateBindOptions options,
        ref uint nextBookmarkId,
        ref uint nextDocPrId,
        bool mayHaveTextBoxes = true)
    {
        List<TemplateDataBinder.BindingScope> childScopes =
            TemplateDataBinder.ExpandSectionScopes(openTag.Kind, openTag.Expression, scope);

        if (childScopes.Count == 0)
        {
            string openText = ReadDirectWordParagraphText(children[openIdx]);
            int openTailLen = openText.Length - openTag.Start;
            TemplateDataBinder.StripTagRangeFromParagraph(children[openIdx], W + "r", W + "t", openTag.Start, openTailLen);
            TemplateDataBinder.StripTagRangeFromParagraph(children[closeIdx], W + "r", W + "t", 0, closeTag.Start + closeTag.Length);

            for (int k = openIdx + 1; k < closeIdx; k++)
            {
                RemoveWordElementSafely(children[k]);
            }

            if (string.IsNullOrEmpty(ReadDirectWordParagraphText(children[openIdx])) &&
                !children[openIdx].Descendants(W + "drawing").Any())
            {
                RemoveWordElementSafely(children[openIdx]);
            }
            else
            {
                BindWordParagraphInlineAndImages(children[openIdx], partPath, scope, options, ref nextDocPrId);
            }

            if (string.IsNullOrEmpty(ReadDirectWordParagraphText(children[closeIdx])) &&
                !children[closeIdx].Descendants(W + "drawing").Any())
            {
                RemoveWordElementSafely(children[closeIdx]);
            }
            else
            {
                BindWordParagraphInlineAndImages(children[closeIdx], partPath, scope, options, ref nextDocPrId);
            }

            return;
        }

        XElement anchor = children[openIdx];
        string openParaText = ReadDirectWordParagraphText(children[openIdx]);
        string closeParaText = ReadDirectWordParagraphText(children[closeIdx]);
        bool extractPrefix = childScopes.Count > 1 && openTag.Start > 0;
        bool extractSuffix = childScopes.Count > 1 && closeTag.Start + closeTag.Length < closeParaText.Length;

        if (extractPrefix)
        {
            var prefixPara = new XElement(children[openIdx]);
            RemapClonedWordIds(prefixPara, ref nextBookmarkId, ref nextDocPrId);
            TemplateDataBinder.StripTagRangeFromParagraph(prefixPara, W + "r", W + "t", openTag.Start, openParaText.Length - openTag.Start);
            BindWordParagraphInlineAndImages(prefixPara, partPath, scope, options, ref nextDocPrId);
            anchor.AddBeforeSelf(prefixPara);
        }

        foreach (TemplateDataBinder.BindingScope childScope in childScopes)
        {
            var tempContainer = new XElement(W + "body");
            for (int k = openIdx; k <= closeIdx; k++)
            {
                var cloned = new XElement(children[k]);
                RemapClonedWordIds(cloned, ref nextBookmarkId, ref nextDocPrId);
                if (k == openIdx)
                {
                    if (extractPrefix)
                    {
                        TemplateDataBinder.StripTagRangeFromParagraph(cloned, W + "r", W + "t", 0, openTag.Start + openTag.Length);
                        if (openIdx < closeIdx &&
                            string.IsNullOrEmpty(ReadDirectWordParagraphText(cloned)) &&
                            !cloned.Descendants(W + "drawing").Any())
                        {
                            continue;
                        }
                    }
                    else
                    {
                        TemplateDataBinder.StripTagRangeFromParagraph(cloned, W + "r", W + "t", openTag.Start, openTag.Length);
                    }
                }

                if (k == closeIdx)
                {
                    if (extractSuffix)
                    {
                        TemplateDataBinder.StripTagRangeFromParagraph(cloned, W + "r", W + "t", closeTag.Start, closeParaText.Length - closeTag.Start);
                        if (openIdx < closeIdx &&
                            string.IsNullOrEmpty(ReadDirectWordParagraphText(cloned)) &&
                            !cloned.Descendants(W + "drawing").Any())
                        {
                            continue;
                        }
                    }
                    else
                    {
                        TemplateDataBinder.StripTagRangeFromParagraph(cloned, W + "r", W + "t", closeTag.Start, closeTag.Length);
                    }
                }

                tempContainer.Add(cloned);
            }

            BindWordContainer(tempContainer, partPath, childScope, options, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes);
            foreach (XElement rendered in tempContainer.Elements().ToList())
            {
                rendered.Remove();
                anchor.AddBeforeSelf(rendered);
            }
        }

        if (extractSuffix)
        {
            var suffixPara = new XElement(children[closeIdx]);
            RemapClonedWordIds(suffixPara, ref nextBookmarkId, ref nextDocPrId);
            TemplateDataBinder.StripTagRangeFromParagraph(suffixPara, W + "r", W + "t", 0, closeTag.Start + closeTag.Length);
            BindWordParagraphInlineAndImages(suffixPara, partPath, scope, options, ref nextDocPrId);
            anchor.AddBeforeSelf(suffixPara);
        }

        for (int k = openIdx; k <= closeIdx; k++)
        {
            RemoveWordElementSafely(children[k]);
        }
    }

    private void BindWordTable(
        XElement tbl,
        string partPath,
        TemplateDataBinder.BindingScope scope,
        TemplateBindOptions options,
        ref uint nextBookmarkId,
        ref uint nextDocPrId,
        bool mayHaveTextBoxes = true)
    {
        List<XElement> rows = tbl.Elements(W_tr).ToList();
        int r = 0;
        while (r < rows.Count)
        {
            XElement row = rows[r];
            if (TryDetectSingleRowWordLoop(row, scope, out TemplateDataBinder.TagToken rowOpen, out int openCellIdx, out int closeCellIdx))
            {
                XElement cleanTemplate = new(row);
                StripWordRowSectionTags(cleanTemplate, openCellIdx, closeCellIdx, rowOpen);
                bool needsIdRemap = ElementHasRemappableWordIds(cleanTemplate);
                List<TemplateDataBinder.BindingScope> childScopes =
                    TemplateDataBinder.ExpandSectionScopes(rowOpen.Kind, rowOpen.Expression, scope);

                foreach (TemplateDataBinder.BindingScope itemScope in childScopes)
                {
                    var clonedRow = new XElement(cleanTemplate);
                    if (needsIdRemap)
                    {
                        RemapClonedWordIds(clonedRow, ref nextBookmarkId, ref nextDocPrId);
                    }

                    foreach (XElement tc in clonedRow.Elements(W_tc))
                    {
                        BindWordContainer(tc, partPath, itemScope, options, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes);
                    }

                    row.AddBeforeSelf(clonedRow);
                }

                row.Remove();
                r++;
                continue;
            }

            if (TryDetectMultiRowWordLoop(rows, r, out TemplateDataBinder.TagToken multiOpen, out int closeRowIdx, out bool markerRowsOnly))
            {
                List<TemplateDataBinder.BindingScope> childScopes =
                    TemplateDataBinder.ExpandSectionScopes(multiOpen.Kind, multiOpen.Expression, scope);
                int startRow = markerRowsOnly ? r + 1 : r;
                int endRow = markerRowsOnly ? closeRowIdx : closeRowIdx + 1;

                if (childScopes.Count > 0)
                {
                    var templateRows = new List<XElement>(endRow - startRow);
                    for (int k = startRow; k < endRow; k++)
                    {
                        templateRows.Add(new XElement(rows[k]));
                    }

                    if (!markerRowsOnly && templateRows.Count >= 2)
                    {
                        StripWordMultiRowSectionTags(templateRows, multiOpen);
                    }

                    foreach (TemplateDataBinder.BindingScope itemScope in childScopes)
                    {
                        var tempTbl = new XElement(W_tbl);
                        for (int k = 0; k < templateRows.Count; k++)
                        {
                            var clonedRow = new XElement(templateRows[k]);
                            RemapClonedWordIds(clonedRow, ref nextBookmarkId, ref nextDocPrId);
                            tempTbl.Add(clonedRow);
                        }

                        BindWordTable(tempTbl, partPath, itemScope, options, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes);
                        foreach (XElement renderedRow in tempTbl.Elements(W_tr).ToList())
                        {
                            renderedRow.Remove();
                            row.AddBeforeSelf(renderedRow);
                        }
                    }
                }

                for (int k = r; k <= closeRowIdx; k++)
                {
                    rows[k].Remove();
                }

                r = closeRowIdx + 1;
                continue;
            }

            foreach (XElement tc in row.Elements(W_tc))
            {
                BindWordContainer(tc, partPath, scope, options, ref nextBookmarkId, ref nextDocPrId, mayHaveTextBoxes);
            }

            r++;
        }

        if (tbl.Element(W_tr) is null && tbl.Parent is not null)
        {
            tbl.Remove();
        }
    }

    private static bool ElementHasRemappableWordIds(XElement element)
    {
        foreach (XElement d in element.Descendants())
        {
            string local = d.Name.LocalName;
            if (local is "bookmarkStart" or "bookmarkEnd" or "docPr" or "cNvPr")
            {
                return true;
            }
        }

        return false;
    }

    private bool TryDetectSingleRowWordLoop(
        XElement row,
        TemplateDataBinder.BindingScope scope,
        out TemplateDataBinder.TagToken openTag,
        out int openCellIdx,
        out int closeCellIdx)
    {
        openTag = default;
        openCellIdx = -1;
        closeCellIdx = -1;

        List<XElement> cells = row.Elements(W + "tc").ToList();
        if (cells.Count == 0)
        {
            return false;
        }

        // Case 1: Opening tag in an earlier cell and closing tag in a later cell (e.g., cell 0 {{#Items}} ... last cell {{/Items}}).
        for (int c = 0; c < cells.Count; c++)
        {
            string cellText = TemplateDataBinder.ReadParagraphText(cells[c], W + "t");
            if (!TemplateDataBinder.TryFindUnclosedSectionOpen(cellText, out TemplateDataBinder.TagToken candidate))
            {
                continue;
            }

            int depth = 0;
            List<TemplateDataBinder.TagToken> startTags = TemplateDataBinder.ScanTags(cellText.AsSpan());
            foreach (TemplateDataBinder.TagToken tag in startTags)
            {
                if (tag.Start <= candidate.Start) continue;
                if (tag.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen &&
                    string.Equals(tag.Expression, candidate.Expression, StringComparison.OrdinalIgnoreCase))
                {
                    depth++;
                }
                else if (tag.Kind == TemplateDataBinder.TokenKind.SectionClose &&
                         string.Equals(tag.Expression, candidate.Expression, StringComparison.OrdinalIgnoreCase))
                {
                    if (depth > 0) depth--;
                }
            }

            for (int c2 = c + 1; c2 < cells.Count; c2++)
            {
                string endText = TemplateDataBinder.ReadParagraphText(cells[c2], W + "t");
                List<TemplateDataBinder.TagToken> endTags = TemplateDataBinder.ScanTags(endText.AsSpan());
                foreach (TemplateDataBinder.TagToken tag in endTags)
                {
                    if (tag.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen &&
                        string.Equals(tag.Expression, candidate.Expression, StringComparison.OrdinalIgnoreCase))
                    {
                        depth++;
                    }
                    else if (tag.Kind == TemplateDataBinder.TokenKind.SectionClose &&
                             string.Equals(tag.Expression, candidate.Expression, StringComparison.OrdinalIgnoreCase))
                    {
                        if (depth == 0)
                        {
                            openTag = candidate;
                            openCellIdx = c;
                            closeCellIdx = c2;
                            return true;
                        }

                        depth--;
                    }
                }
            }
        }

        // Case 2: Single-cell row wrapping a list loop ({{#Items}}...{{/Items}}).
        if (cells.Count == 1)
        {
            string onlyText = TemplateDataBinder.ReadParagraphText(cells[0], W + "t");
            List<TemplateDataBinder.TagToken> tags = TemplateDataBinder.ScanTags(onlyText.AsSpan());
            if (TemplateDataBinder.IsSingleOuterSectionSpan(onlyText, tags) &&
                scope.TryResolve(tags[0].Expression.AsSpan(), out TemplateDataValue resolved) &&
                resolved.Kind == TemplateValueKind.List)
            {
                openTag = tags[0];
                openCellIdx = 0;
                closeCellIdx = 0;
                return true;
            }
        }

        return false;
    }

    private static void StripWordMultiRowSectionTags(
        List<XElement> loopRows,
        TemplateDataBinder.TagToken openTag)
    {
        XElement openRow = loopRows[0];
        var openRowTokens = new List<(XElement Paragraph, TemplateDataBinder.TagToken Tag)>();
        var stack = new Stack<int>();

        foreach (XElement tc in openRow.Elements(W + "tc"))
        {
            foreach (XElement p in tc.Elements(W + "p"))
            {
                string text = TemplateDataBinder.ReadParagraphText(p, W + "t");
                foreach (TemplateDataBinder.TagToken tag in TemplateDataBinder.ScanTags(text.AsSpan()))
                {
                    int tokenIdx = openRowTokens.Count;
                    openRowTokens.Add((p, tag));
                    if (tag.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen)
                    {
                        stack.Push(tokenIdx);
                    }
                    else if (tag.Kind == TemplateDataBinder.TokenKind.SectionClose &&
                             stack.Count > 0 &&
                             string.Equals(openRowTokens[stack.Peek()].Tag.Expression, tag.Expression, StringComparison.OrdinalIgnoreCase))
                    {
                        stack.Pop();
                    }
                }
            }
        }

        int targetOpenIdx = -1;
        while (stack.Count > 0)
        {
            int idx = stack.Pop();
            TemplateDataBinder.TagToken tok = openRowTokens[idx].Tag;
            if (tok.Kind == openTag.Kind &&
                string.Equals(tok.Expression, openTag.Expression, StringComparison.OrdinalIgnoreCase))
            {
                targetOpenIdx = idx;
            }
        }

        int depth = 0;
        if (targetOpenIdx >= 0)
        {
            (XElement targetP, TemplateDataBinder.TagToken targetTok) = openRowTokens[targetOpenIdx];
            TemplateDataBinder.StripTagRangeFromParagraph(targetP, W + "r", W + "t", targetTok.Start, targetTok.Length);

            for (int i = targetOpenIdx + 1; i < openRowTokens.Count; i++)
            {
                TemplateDataBinder.TagToken tag = openRowTokens[i].Tag;
                if (tag.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen &&
                    string.Equals(tag.Expression, openTag.Expression, StringComparison.OrdinalIgnoreCase))
                {
                    depth++;
                }
                else if (tag.Kind == TemplateDataBinder.TokenKind.SectionClose &&
                         string.Equals(tag.Expression, openTag.Expression, StringComparison.OrdinalIgnoreCase))
                {
                    if (depth > 0)
                    {
                        depth--;
                    }
                }
            }
        }
        else
        {
            foreach (XElement tc in openRow.Elements(W + "tc"))
            {
                if (StripTagFromCell(tc, openTag.Kind, openTag.Expression, fromEnd: false))
                {
                    break;
                }
            }
        }

        for (int mid = 1; mid < loopRows.Count - 1; mid++)
        {
            string midText = TemplateDataBinder.ReadParagraphText(loopRows[mid], W + "t");
            foreach (TemplateDataBinder.TagToken tag in TemplateDataBinder.ScanTags(midText.AsSpan()))
            {
                if (tag.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen &&
                    string.Equals(tag.Expression, openTag.Expression, StringComparison.OrdinalIgnoreCase))
                {
                    depth++;
                }
                else if (tag.Kind == TemplateDataBinder.TokenKind.SectionClose &&
                         string.Equals(tag.Expression, openTag.Expression, StringComparison.OrdinalIgnoreCase))
                {
                    if (depth > 0)
                    {
                        depth--;
                    }
                }
            }
        }

        XElement closeRow = loopRows[^1];
        foreach (XElement tc in closeRow.Elements(W + "tc"))
        {
            foreach (XElement p in tc.Elements(W + "p"))
            {
                string text = TemplateDataBinder.ReadParagraphText(p, W + "t");
                foreach (TemplateDataBinder.TagToken tag in TemplateDataBinder.ScanTags(text.AsSpan()))
                {
                    if (tag.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen &&
                        string.Equals(tag.Expression, openTag.Expression, StringComparison.OrdinalIgnoreCase))
                    {
                        depth++;
                    }
                    else if (tag.Kind == TemplateDataBinder.TokenKind.SectionClose &&
                             string.Equals(tag.Expression, openTag.Expression, StringComparison.OrdinalIgnoreCase))
                    {
                        if (depth == 0)
                        {
                            TemplateDataBinder.StripTagRangeFromParagraph(p, W + "r", W + "t", tag.Start, tag.Length);
                            return;
                        }

                        depth--;
                    }
                }
            }
        }

        List<XElement> closeCells = closeRow.Elements(W + "tc").ToList();
        for (int i = closeCells.Count - 1; i >= 0; i--)
        {
            if (StripTagFromCell(closeCells[i], TemplateDataBinder.TokenKind.SectionClose, openTag.Expression, fromEnd: true))
            {
                return;
            }
        }
    }
}
