using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Media;

namespace Morion.Document.Templates;

public sealed partial class PresentationTemplateEditor
{
    private readonly record struct SlideDirective(
        TemplateDataBinder.TokenKind Kind,
        string Expression,
        bool FoundInNotes,
        XElement? OpenParagraph);

    /// <summary>
    /// Evaluates Mustache-style declarative data bindings (<c>{{Key}}</c>, <c>{{Nested.Key}}</c>,
    /// <c>{{#Flag}}...{{/Flag}}</c>, <c>{{^Empty}}...{{/Empty}}</c>, slide-repeat loops via <c>{{#Slides}}</c>,
    /// table row loops inside <c>a:tbl</c>, and <c>{{image:Key}}</c> shape replacement) across all slides
    /// and speaker notes in exact <c>&lt;p:sldIdLst&gt;</c> order.
    /// </summary>
    /// <param name="data">Strongly-typed AOT-safe binding data model.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    /// <returns>This editor instance for fluent chaining.</returns>
    public PresentationTemplateEditor BindData(TemplateDataModel data, TemplateBindOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        TemplateBindOptions effectiveOptions = options ?? new TemplateBindOptions();
        var rootScope = new TemplateDataBinder.BindingScope(data);

        int slideIdx = 1;
        while (slideIdx <= SlideCount)
        {
            string slidePart = ResolveSlidePartByIndex(slideIdx);
            XDocument slideDoc = _package.GetRequiredXml(slidePart);
            XDocument? notesDoc = TryGetSlideNotesDocument(slidePart);

            if (TryDetectSlideDirective(slideDoc, notesDoc, rootScope, out SlideDirective directive))
            {
                StripSlideDirectiveTags(slideDoc, notesDoc, directive);
                List<TemplateDataBinder.BindingScope> itemScopes =
                    TemplateDataBinder.ExpandSectionScopes(directive.Kind, directive.Expression, rootScope);

                if (itemScopes.Count == 0)
                {
                    DeleteSlide(slideIdx);
                    continue;
                }

                for (int k = 1; k < itemScopes.Count; k++)
                {
                    DuplicateSlide(slideIdx, insertAt1Based: slideIdx + 1);
                }

                for (int k = 0; k < itemScopes.Count; k++)
                {
                    BindSingleSlide(slideIdx + k, itemScopes[k], effectiveOptions);
                }

                slideIdx += itemScopes.Count;
                continue;
            }

            BindSingleSlide(slideIdx, rootScope, effectiveOptions);
            slideIdx++;
        }

        return this;
    }

    /// <summary>
    /// Evaluates Mustache-style declarative data bindings configured via an inline <see cref="TemplateDataModel"/> callback.
    /// </summary>
    /// <param name="configure">Fluent callback populating the binding data model.</param>
    /// <param name="options">Optional binding behavior settings.</param>
    /// <returns>This editor instance for fluent chaining.</returns>
    public PresentationTemplateEditor BindData(Action<TemplateDataModel> configure, TemplateBindOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(configure);
        TemplateDataModel model = TemplateDataModel.Create();
        configure(model);
        return BindData(model, options);
    }

    private void BindSingleSlide(
        int slide1Based,
        TemplateDataBinder.BindingScope scope,
        TemplateBindOptions options)
    {
        string slidePart = ResolveSlidePartByIndex(slide1Based);
        XDocument slideDoc = _package.GetRequiredXml(slidePart);
        XDocument? notesDoc = TryGetSlideNotesDocument(slidePart);

        // 1. Bind PowerPoint table row loops inside <a:tbl> elements.
        foreach (XElement tbl in slideDoc.Descendants(A + "tbl").ToList())
        {
            BindPresentationTable(tbl, scope, options);
        }

        // 2. Replace standalone {{image:Key}} shapes with native <p:pic> elements preserving shape bounds.
        BindPresentationImageShapes(slideDoc, slidePart, scope, options);

        // 3. Bind paragraph block sections and inline expressions inside all non-table <p:txBody> containers.
        foreach (XElement txBody in slideDoc.Descendants(P + "txBody").ToList())
        {
            BindDrawingTextBody(txBody, scope, options);
        }

        if (notesDoc is not null)
        {
            foreach (XElement txBody in notesDoc.Descendants(P + "txBody").ToList())
            {
                BindDrawingTextBody(txBody, scope, options);
            }
        }
    }

    private static bool TryDetectSlideDirective(
        XDocument slideDoc,
        XDocument? notesDoc,
        TemplateDataBinder.BindingScope rootScope,
        out SlideDirective directive)
    {
        // Priority 1: Speaker notes directive (e.g., "{{#Slides}}" or "{{#Slides}}{{/Slides}}" or standalone unclosed "{{#ShowSlide}}").
        if (notesDoc is not null)
        {
            foreach (XElement txBody in notesDoc.Descendants(P + "txBody"))
            {
                List<XElement> paragraphs = txBody.Elements(A + "p").ToList();
                for (int i = 0; i < paragraphs.Count; i++)
                {
                    string text = TemplateDataBinder.ReadParagraphText(paragraphs[i], A + "t");
                    if (TemplateDataBinder.TryParseStandaloneTag(text.AsSpan(), out TemplateDataBinder.TagToken standalone) &&
                        standalone.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen)
                    {
                        int closeIdx = FindMatchingDrawingBlockClose(paragraphs, i, standalone.Expression);
                        bool isEmptyListMarker = closeIdx == i + 1 &&
                            rootScope.TryResolve(standalone.Expression.AsSpan(), out TemplateDataValue markerVal) &&
                            markerVal.Kind == TemplateValueKind.List;
                        if (closeIdx >= 0 && !isEmptyListMarker)
                        {
                            continue;
                        }

                        directive = new SlideDirective(standalone.Kind, standalone.Expression, FoundInNotes: true, paragraphs[i]);
                        return true;
                    }

                    if (TryMatchSlideDirectiveInParagraph(text, paragraphs[i], isNotes: true, rootScope, out directive))
                    {
                        return true;
                    }
                }
            }
        }

        // Priority 2: Non-table shape paragraph containing a slide-level directive.
        foreach (XElement sp in slideDoc.Descendants(P + "sp"))
        {
            XElement? txBody = sp.Element(P + "txBody");
            if (txBody is null)
            {
                continue;
            }

            List<XElement> paragraphs = txBody.Elements(A + "p").ToList();
            for (int i = 0; i < paragraphs.Count; i++)
            {
                string text = TemplateDataBinder.ReadParagraphText(paragraphs[i], A + "t");
                if (!TemplateDataBinder.TryParseStandaloneTag(text.AsSpan(), out TemplateDataBinder.TagToken tag) ||
                    tag.Kind is not (TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen))
                {
                    continue;
                }

                // If closed inside the same txBody, treat as a shape paragraph block rather than a slide loop.
                if (FindMatchingDrawingBlockClose(paragraphs, i, tag.Expression) >= 0)
                {
                    continue;
                }

                directive = new SlideDirective(tag.Kind, tag.Expression, FoundInNotes: false, paragraphs[i]);
                return true;
            }
        }

        directive = default;
        return false;
    }

    private static bool TryMatchSlideDirectiveInParagraph(
        string text,
        XElement paragraph,
        bool isNotes,
        TemplateDataBinder.BindingScope rootScope,
        out SlideDirective directive)
    {
        if (TemplateDataBinder.TryParseStandaloneTag(text.AsSpan(), out TemplateDataBinder.TagToken standalone) &&
            standalone.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen)
        {
            directive = new SlideDirective(standalone.Kind, standalone.Expression, isNotes, paragraph);
            return true;
        }

        List<TemplateDataBinder.TagToken> tags = TemplateDataBinder.ScanTags(text.AsSpan());
        if (tags.Count > 0)
        {
            // Check for unclosed {{#Slides}} in notes (e.g., "{{#Slides}} Speaker notes for {{Title}}").
            if (TemplateDataBinder.TryFindUnclosedSectionOpen(text, out TemplateDataBinder.TagToken unclosed) &&
                rootScope.TryResolve(unclosed.Expression.AsSpan(), out TemplateDataValue resolvedUnclosed) &&
                resolvedUnclosed.Kind == TemplateValueKind.List)
            {
                directive = new SlideDirective(unclosed.Kind, unclosed.Expression, isNotes, paragraph);
                return true;
            }

            // Treat paired "{{#Slides}}{{/Slides}}" marker in notes (with empty body and no surrounding text)
            // as a slide directive; leave inline loops with body text (e.g., "Notes: {{#Items}}{{Name}}{{/Items}}")
            // to be bound inline inside the speaker notes paragraph.
            if (tags.Count == 2 &&
                tags[0].Kind == TemplateDataBinder.TokenKind.SectionOpen &&
                tags[1].Kind == TemplateDataBinder.TokenKind.SectionClose &&
                string.Equals(tags[0].Expression, tags[1].Expression, StringComparison.OrdinalIgnoreCase) &&
                text.AsSpan(0, tags[0].Start).IsWhiteSpace() &&
                text.AsSpan(tags[0].Start + tags[0].Length, tags[1].Start - (tags[0].Start + tags[0].Length)).IsWhiteSpace() &&
                text.AsSpan(tags[1].Start + tags[1].Length).IsWhiteSpace() &&
                rootScope.TryResolve(tags[0].Expression.AsSpan(), out TemplateDataValue resolvedList) &&
                resolvedList.Kind == TemplateValueKind.List)
            {
                directive = new SlideDirective(tags[0].Kind, tags[0].Expression, isNotes, paragraph);
                return true;
            }
        }

        directive = default;
        return false;
    }

    private static void StripSlideDirectiveTags(XDocument slideDoc, XDocument? notesDoc, SlideDirective directive)
    {
        if (directive.OpenParagraph is not null)
        {
            StripTagFromDrawingParagraph(directive.OpenParagraph, directive.Kind, directive.Expression);
        }

        // Also strip any matching closing {{/Expression}} marker in notes or slide shapes.
        if (notesDoc is not null)
        {
            foreach (XElement p in notesDoc.Descendants(A + "p").ToList())
            {
                StripTagFromDrawingParagraph(p, TemplateDataBinder.TokenKind.SectionClose, directive.Expression);
            }
        }

        foreach (XElement sp in slideDoc.Descendants(P + "sp").ToList())
        {
            XElement? txBody = sp.Element(P + "txBody");
            if (txBody is null)
            {
                continue;
            }

            foreach (XElement p in txBody.Elements(A + "p").ToList())
            {
                StripTagFromDrawingParagraph(p, TemplateDataBinder.TokenKind.SectionClose, directive.Expression);
            }

            EnsureAtLeastOneDrawingParagraph(txBody);
        }

        if (notesDoc is not null)
        {
            foreach (XElement txBody in notesDoc.Descendants(P + "txBody"))
            {
                EnsureAtLeastOneDrawingParagraph(txBody);
            }
        }
    }

    private static void StripTagFromDrawingParagraph(
        XElement paragraph,
        TemplateDataBinder.TokenKind kind,
        string expression)
    {
        string text = TemplateDataBinder.ReadParagraphText(paragraph, A + "t");
        if (!TemplateDataBinder.ContainsTag(text.AsSpan()))
        {
            return;
        }

        List<TemplateDataBinder.TagToken> tags = TemplateDataBinder.ScanTags(text.AsSpan());
        for (int i = tags.Count - 1; i >= 0; i--)
        {
            if (tags[i].Kind == kind && string.Equals(tags[i].Expression, expression, StringComparison.OrdinalIgnoreCase))
            {
                bool wasStandalone = TemplateDataBinder.TryParseStandaloneTag(text.AsSpan(), out _);
                TemplateDataBinder.StripTagRangeFromParagraph(paragraph, A + "r", A + "t", tags[i].Start, tags[i].Length);
                if (wasStandalone && paragraph.Parent is { } parent && parent.Elements(A + "p").Count() > 1)
                {
                    paragraph.Remove();
                }

                return;
            }
        }
    }

    private static void BindPresentationTable(
        XElement tbl,
        TemplateDataBinder.BindingScope scope,
        TemplateBindOptions options)
    {
        List<XElement> rows = tbl.Elements(A + "tr").ToList();
        int r = 0;
        while (r < rows.Count)
        {
            XElement row = rows[r];
            if (TryDetectSingleRowPresentationLoop(row, scope, out TemplateDataBinder.TagToken rowOpen, out int openCellIdx, out int closeCellIdx))
            {
                XElement cleanTemplate = new(row);
                List<XElement> templateCells = cleanTemplate.Elements(A + "tc").ToList();
                StripTagFromDrawingCell(templateCells[openCellIdx], rowOpen.Kind, rowOpen.Expression, fromEnd: false);
                StripTagFromDrawingCell(templateCells[closeCellIdx], TemplateDataBinder.TokenKind.SectionClose, rowOpen.Expression, fromEnd: true);

                List<TemplateDataBinder.BindingScope> itemScopes =
                    TemplateDataBinder.ExpandSectionScopes(rowOpen.Kind, rowOpen.Expression, scope);

                foreach (TemplateDataBinder.BindingScope itemScope in itemScopes)
                {
                    var clonedRow = new XElement(cleanTemplate);
                    foreach (XElement tc in clonedRow.Elements(A + "tc"))
                    {
                        if (tc.Element(A + "txBody") is { } txBody)
                        {
                            BindDrawingTextBody(txBody, itemScope, options);
                        }
                    }

                    row.AddBeforeSelf(clonedRow);
                }

                row.Remove();
                r++;
                continue;
            }

            if (TryDetectMultiRowPresentationLoop(rows, r, out TemplateDataBinder.TagToken multiOpen, out int closeRowIdx, out bool markerRowsOnly))
            {
                List<TemplateDataBinder.BindingScope> itemScopes =
                    TemplateDataBinder.ExpandSectionScopes(multiOpen.Kind, multiOpen.Expression, scope);
                int startRow = markerRowsOnly ? r + 1 : r;
                int endRow = markerRowsOnly ? closeRowIdx : closeRowIdx + 1;

                foreach (TemplateDataBinder.BindingScope itemScope in itemScopes)
                {
                    for (int k = startRow; k < endRow; k++)
                    {
                        var clonedRow = new XElement(rows[k]);
                        if (!markerRowsOnly && k == r)
                        {
                            foreach (XElement tc in clonedRow.Elements(A + "tc"))
                            {
                                if (StripTagFromDrawingCell(tc, multiOpen.Kind, multiOpen.Expression, fromEnd: false))
                                {
                                    break;
                                }
                            }
                        }

                        if (!markerRowsOnly && k == closeRowIdx)
                        {
                            List<XElement> cList = clonedRow.Elements(A + "tc").ToList();
                            for (int ci = cList.Count - 1; ci >= 0; ci--)
                            {
                                if (StripTagFromDrawingCell(cList[ci], TemplateDataBinder.TokenKind.SectionClose, multiOpen.Expression, fromEnd: true))
                                {
                                    break;
                                }
                            }
                        }

                        foreach (XElement tc in clonedRow.Elements(A + "tc"))
                        {
                            if (tc.Element(A + "txBody") is { } txBody)
                            {
                                BindDrawingTextBody(txBody, itemScope, options);
                            }
                        }

                        row.AddBeforeSelf(clonedRow);
                    }
                }

                for (int k = r; k <= closeRowIdx; k++)
                {
                    rows[k].Remove();
                }

                r = closeRowIdx + 1;
                continue;
            }

            foreach (XElement tc in row.Elements(A + "tc"))
            {
                if (tc.Element(A + "txBody") is { } txBody)
                {
                    BindDrawingTextBody(txBody, scope, options);
                }
            }

            r++;
        }

        if (!tbl.Elements(A + "tr").Any())
        {
            XElement? graphicFrame = tbl.Ancestors(P + "graphicFrame").FirstOrDefault();
            if (graphicFrame is not null)
            {
                graphicFrame.Remove();
            }
            else
            {
                tbl.Remove();
            }
        }
    }

    private static bool TryDetectSingleRowPresentationLoop(
        XElement row,
        TemplateDataBinder.BindingScope scope,
        out TemplateDataBinder.TagToken openTag,
        out int openCellIdx,
        out int closeCellIdx)
    {
        openTag = default;
        openCellIdx = -1;
        closeCellIdx = -1;

        List<XElement> cells = row.Elements(A + "tc").ToList();
        if (cells.Count == 0)
        {
            return false;
        }

        for (int c = 0; c < cells.Count; c++)
        {
            string cellText = TemplateDataBinder.ReadParagraphText(cells[c], A + "t");
            if (!TemplateDataBinder.TryFindUnclosedSectionOpen(cellText, out TemplateDataBinder.TagToken candidate))
            {
                continue;
            }

            for (int c2 = cells.Count - 1; c2 > c; c2--)
            {
                string endText = TemplateDataBinder.ReadParagraphText(cells[c2], A + "t");
                if (TemplateDataBinder.TryFindClosingTag(endText, candidate.Expression, out _))
                {
                    openTag = candidate;
                    openCellIdx = c;
                    closeCellIdx = c2;
                    return true;
                }
            }
        }

        if (cells.Count == 1)
        {
            string onlyText = TemplateDataBinder.ReadParagraphText(cells[0], A + "t");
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

    private static bool TryDetectMultiRowPresentationLoop(
        List<XElement> rows,
        int startRowIdx,
        out TemplateDataBinder.TagToken openTag,
        out int closeRowIdx,
        out bool markerRowsOnly)
    {
        openTag = default;
        closeRowIdx = -1;
        markerRowsOnly = false;

        string startText = TemplateDataBinder.ReadParagraphText(rows[startRowIdx], A + "t");
        bool startIsStandalone = TemplateDataBinder.TryParseStandaloneTag(startText.AsSpan(), out TemplateDataBinder.TagToken standaloneOpen) &&
                                 standaloneOpen.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen;

        TemplateDataBinder.TagToken candidate;
        if (startIsStandalone)
        {
            candidate = standaloneOpen;
        }
        else if (!TemplateDataBinder.TryFindUnclosedSectionOpen(startText, out candidate))
        {
            return false;
        }

        int depth = 0;
        for (int r2 = startRowIdx + 1; r2 < rows.Count; r2++)
        {
            string r2Text = TemplateDataBinder.ReadParagraphText(rows[r2], A + "t");
            List<TemplateDataBinder.TagToken> tags = TemplateDataBinder.ScanTags(r2Text.AsSpan());
            foreach (TemplateDataBinder.TagToken tag in tags)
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
                        bool endIsStandalone = TemplateDataBinder.TryParseStandaloneTag(r2Text.AsSpan(), out TemplateDataBinder.TagToken standaloneClose) &&
                                               standaloneClose.Kind == TemplateDataBinder.TokenKind.SectionClose;
                        openTag = candidate;
                        closeRowIdx = r2;
                        markerRowsOnly = startIsStandalone && endIsStandalone;
                        return true;
                    }

                    depth--;
                }
            }
        }

        return false;
    }

    private static bool StripTagFromDrawingCell(
        XElement cell,
        TemplateDataBinder.TokenKind kind,
        string expression,
        bool fromEnd)
    {
        XElement? txBody = cell.Element(A + "txBody");
        if (txBody is null)
        {
            return false;
        }

        List<XElement> paragraphs = txBody.Elements(A + "p").ToList();
        if (fromEnd)
        {
            paragraphs.Reverse();
        }

        foreach (XElement p in paragraphs)
        {
            string text = TemplateDataBinder.ReadParagraphText(p, A + "t");
            List<TemplateDataBinder.TagToken> tags = TemplateDataBinder.ScanTags(text.AsSpan());
            if (fromEnd)
            {
                for (int i = tags.Count - 1; i >= 0; i--)
                {
                    if (tags[i].Kind == kind && string.Equals(tags[i].Expression, expression, StringComparison.OrdinalIgnoreCase))
                    {
                        TemplateDataBinder.StripTagRangeFromParagraph(p, A + "r", A + "t", tags[i].Start, tags[i].Length);
                        return true;
                    }
                }
            }
            else
            {
                for (int i = 0; i < tags.Count; i++)
                {
                    if (tags[i].Kind == kind && string.Equals(tags[i].Expression, expression, StringComparison.OrdinalIgnoreCase))
                    {
                        TemplateDataBinder.StripTagRangeFromParagraph(p, A + "r", A + "t", tags[i].Start, tags[i].Length);
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static void BindDrawingTextBody(
        XElement txBody,
        TemplateDataBinder.BindingScope scope,
        TemplateBindOptions options)
    {
        List<XElement> paragraphs = txBody.Elements(A + "p").ToList();
        int i = 0;
        while (i < paragraphs.Count)
        {
            XElement p = paragraphs[i];
            string text = TemplateDataBinder.ReadParagraphText(p, A + "t");

            if (TemplateDataBinder.TryParseStandaloneTag(text.AsSpan(), out TemplateDataBinder.TagToken openTag) &&
                openTag.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen)
            {
                int closeIdx = FindMatchingDrawingBlockClose(paragraphs, i, openTag.Expression);
                if (closeIdx > i)
                {
                    List<TemplateDataBinder.BindingScope> childScopes =
                        TemplateDataBinder.ExpandSectionScopes(openTag.Kind, openTag.Expression, scope);
                    foreach (TemplateDataBinder.BindingScope childScope in childScopes)
                    {
                        var tempBody = new XElement(txBody.Name);
                        for (int k = i + 1; k < closeIdx; k++)
                        {
                            tempBody.Add(new XElement(paragraphs[k]));
                        }

                        BindDrawingTextBody(tempBody, childScope, options);
                        foreach (XElement rendered in tempBody.Elements(A + "p").ToList())
                        {
                            rendered.Remove();
                            p.AddBeforeSelf(rendered);
                        }
                    }

                    for (int k = i; k <= closeIdx; k++)
                    {
                        paragraphs[k].Remove();
                    }

                    i = closeIdx + 1;
                    continue;
                }
            }

            TemplateDataBinder.BindParagraphInline(p, A + "r", A + "t", scope, options, preserveImageTags: false);
            i++;
        }

        EnsureAtLeastOneDrawingParagraph(txBody);
    }

    private static int FindMatchingDrawingBlockClose(List<XElement> paragraphs, int openIdx, string sectionName)
    {
        int depth = 0;
        for (int j = openIdx + 1; j < paragraphs.Count; j++)
        {
            string text = TemplateDataBinder.ReadParagraphText(paragraphs[j], A + "t");
            if (!TemplateDataBinder.TryParseStandaloneTag(text.AsSpan(), out TemplateDataBinder.TagToken tag))
            {
                continue;
            }

            if (tag.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen &&
                string.Equals(tag.Expression, sectionName, StringComparison.OrdinalIgnoreCase))
            {
                depth++;
            }
            else if (tag.Kind == TemplateDataBinder.TokenKind.SectionClose &&
                     string.Equals(tag.Expression, sectionName, StringComparison.OrdinalIgnoreCase))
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

    private static void EnsureAtLeastOneDrawingParagraph(XElement txBody)
    {
        if (!txBody.Elements(A + "p").Any())
        {
            txBody.Add(new XElement(A + "p", new XElement(A + "endParaRPr", new XAttribute("lang", "en-US"))));
        }
    }
}
