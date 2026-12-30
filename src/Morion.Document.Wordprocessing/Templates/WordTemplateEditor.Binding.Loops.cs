using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Media;

namespace Morion.Document.Templates;

public sealed partial class WordTemplateEditor
{
    private static bool TryDetectMultiRowWordLoop(
        List<XElement> rows,
        int startRowIdx,
        out TemplateDataBinder.TagToken openTag,
        out int closeRowIdx,
        out bool markerRowsOnly)
    {
        openTag = default;
        closeRowIdx = -1;
        markerRowsOnly = false;

        string startText = TemplateDataBinder.ReadParagraphText(rows[startRowIdx], W + "t");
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
        if (!startIsStandalone)
        {
            foreach (TemplateDataBinder.TagToken tag in TemplateDataBinder.ScanTags(startText.AsSpan()))
            {
                if (tag.Start <= candidate.Start)
                {
                    continue;
                }

                if (tag.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen &&
                    string.Equals(tag.Expression, candidate.Expression, StringComparison.OrdinalIgnoreCase))
                {
                    depth++;
                }
                else if (tag.Kind == TemplateDataBinder.TokenKind.SectionClose &&
                         string.Equals(tag.Expression, candidate.Expression, StringComparison.OrdinalIgnoreCase))
                {
                    if (depth > 0)
                    {
                        depth--;
                    }
                }
            }
        }

        for (int r2 = startRowIdx + 1; r2 < rows.Count; r2++)
        {
            string r2Text = TemplateDataBinder.ReadParagraphText(rows[r2], W + "t");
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

    private static void StripWordRowSectionTags(
        XElement row,
        int openCellIdx,
        int closeCellIdx,
        TemplateDataBinder.TagToken openTag)
    {
        List<XElement> cells = row.Elements(W + "tc").ToList();
        if (openCellIdx == closeCellIdx)
        {
            StripTagFromCell(cells[openCellIdx], openTag.Kind, openTag.Expression, fromEnd: false);
            StripTagFromCell(cells[closeCellIdx], TemplateDataBinder.TokenKind.SectionClose, openTag.Expression, fromEnd: true);
            return;
        }

        int depth = StripUnclosedOpenTagFromCell(cells[openCellIdx], openTag.Kind, openTag.Expression);
        for (int mid = openCellIdx + 1; mid < closeCellIdx; mid++)
        {
            string midText = TemplateDataBinder.ReadParagraphText(cells[mid], W + "t");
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
                    if (depth > 0) depth--;
                }
            }
        }

        StripMatchingCloseTagFromCell(cells[closeCellIdx], openTag.Expression, depth);
    }

    private static int StripUnclosedOpenTagFromCell(
        XElement cell,
        TemplateDataBinder.TokenKind kind,
        string expression)
    {
        List<XElement> paragraphs = cell.Elements(W + "p").ToList();
        var stack = new Stack<(XElement Paragraph, TemplateDataBinder.TagToken Tag)>();
        foreach (XElement p in paragraphs)
        {
            string text = TemplateDataBinder.ReadParagraphText(p, W + "t");
            foreach (TemplateDataBinder.TagToken tag in TemplateDataBinder.ScanTags(text.AsSpan()))
            {
                if (tag.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen)
                {
                    stack.Push((p, tag));
                }
                else if (tag.Kind == TemplateDataBinder.TokenKind.SectionClose &&
                         stack.Count > 0 &&
                         string.Equals(stack.Peek().Tag.Expression, tag.Expression, StringComparison.OrdinalIgnoreCase))
                {
                    stack.Pop();
                }
            }
        }

        (XElement Paragraph, TemplateDataBinder.TagToken Tag)? target = null;
        int extraSameExprOpenCount = 0;
        while (stack.Count > 0)
        {
            (XElement Paragraph, TemplateDataBinder.TagToken Tag) item = stack.Pop();
            if (item.Tag.Kind == kind && string.Equals(item.Tag.Expression, expression, StringComparison.OrdinalIgnoreCase))
            {
                if (target.HasValue)
                {
                    extraSameExprOpenCount++;
                }

                target = item;
            }
        }

        if (target.HasValue)
        {
            TemplateDataBinder.StripTagRangeFromParagraph(
                target.Value.Paragraph, W + "r", W + "t", target.Value.Tag.Start, target.Value.Tag.Length);
            return extraSameExprOpenCount;
        }

        StripTagFromCell(cell, kind, expression, fromEnd: false);
        return 0;
    }

    private static void StripMatchingCloseTagFromCell(XElement cell, string expression, int depth)
    {
        foreach (XElement p in cell.Elements(W + "p"))
        {
            string text = TemplateDataBinder.ReadParagraphText(p, W + "t");
            foreach (TemplateDataBinder.TagToken tag in TemplateDataBinder.ScanTags(text.AsSpan()))
            {
                if (tag.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen &&
                    string.Equals(tag.Expression, expression, StringComparison.OrdinalIgnoreCase))
                {
                    depth++;
                }
                else if (tag.Kind == TemplateDataBinder.TokenKind.SectionClose &&
                         string.Equals(tag.Expression, expression, StringComparison.OrdinalIgnoreCase))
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

        StripTagFromCell(cell, TemplateDataBinder.TokenKind.SectionClose, expression, fromEnd: true);
    }

    private static bool StripTagFromCell(
        XElement cell,
        TemplateDataBinder.TokenKind kind,
        string expression,
        bool fromEnd)
    {
        List<XElement> paragraphs = cell.Elements(W + "p").ToList();
        if (fromEnd)
        {
            paragraphs.Reverse();
        }

        foreach (XElement p in paragraphs)
        {
            string text = TemplateDataBinder.ReadParagraphText(p, W + "t");
            List<TemplateDataBinder.TagToken> tags = TemplateDataBinder.ScanTags(text.AsSpan());
            if (fromEnd)
            {
                for (int i = tags.Count - 1; i >= 0; i--)
                {
                    if (tags[i].Kind == kind && string.Equals(tags[i].Expression, expression, StringComparison.OrdinalIgnoreCase))
                    {
                        TemplateDataBinder.StripTagRangeFromParagraph(p, W + "r", W + "t", tags[i].Start, tags[i].Length);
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
                        TemplateDataBinder.StripTagRangeFromParagraph(p, W + "r", W + "t", tags[i].Start, tags[i].Length);
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private readonly record struct ScopedInlineImage(
        TemplateImageValue Image,
        double? TagWidthInches,
        double? TagHeightInches);

    private void BindWordParagraphInlineAndImages(
        XElement paragraph,
        string partPath,
        TemplateDataBinder.BindingScope scope,
        TemplateBindOptions options,
        ref uint nextDocPrId) =>
        BindWordParagraphInlineAndImagesWithKnownText(
            paragraph,
            ReadDirectWordParagraphText(paragraph),
            partPath,
            scope,
            options,
            ref nextDocPrId);

    private void BindWordParagraphInlineAndImagesWithKnownText(
        XElement paragraph,
        string knownParagraphText,
        string partPath,
        TemplateDataBinder.BindingScope scope,
        TemplateBindOptions options,
        ref uint nextDocPrId)
    {
        if (!TemplateDataBinder.ContainsTag(knownParagraphText.AsSpan()))
        {
            return;
        }

        bool mayHaveImages = knownParagraphText.Contains("image:", StringComparison.OrdinalIgnoreCase);
        Dictionary<string, ScopedInlineImage>? scopedImages = null;
        if (mayHaveImages)
        {
            ExpandInlineSectionsContainingImages(paragraph, scope, options, ref scopedImages);
        }

        TemplateDataBinder.BindParagraphInline(paragraph, W_r, W_t, scope, options, preserveImageTags: mayHaveImages);

        if (mayHaveImages)
        {
            BindWordImagePlaceholders(paragraph, partPath, scope, options, ref nextDocPrId, scopedImages);
        }
    }

    private static void ExpandInlineSectionsContainingImages(
        XElement paragraph,
        TemplateDataBinder.BindingScope scope,
        TemplateBindOptions options,
        ref Dictionary<string, ScopedInlineImage>? scopedImages)
    {
        List<XElement> textElements = TemplateDataBinder.CollectDirectTextElements(paragraph, W + "r", W + "t");
        if (textElements.Count == 0) return;

        (string fullText, int[] starts, string[] values) = TemplateDataBinder.BuildTextMap(textElements);
        if (!TemplateDataBinder.ContainsTag(fullText.AsSpan())) return;

        List<TemplateDataBinder.TagToken> tags = TemplateDataBinder.ScanTags(fullText.AsSpan());
        if (tags.Count < 3) return;

        var edits = new List<(int Start, int Length, string Replacement)>();
        int t = 0;
        while (t < tags.Count)
        {
            TemplateDataBinder.TagToken openTok = tags[t];
            if (openTok.Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen)
            {
                int closeIdx = FindMatchingInlineTagClose(tags, t, openTok.Expression);
                if (closeIdx > t)
                {
                    bool containsImage = false;
                    for (int k = t + 1; k < closeIdx; k++)
                    {
                        if (tags[k].Kind == TemplateDataBinder.TokenKind.Image)
                        {
                            containsImage = true;
                            break;
                        }
                    }

                    if (containsImage)
                    {
                        scopedImages ??= new Dictionary<string, ScopedInlineImage>(StringComparer.Ordinal);
                        List<TemplateDataBinder.BindingScope> childScopes =
                            TemplateDataBinder.ExpandSectionScopes(openTok.Kind, openTok.Expression, scope);
                        int bodyStart = openTok.Start + openTok.Length;
                        string bodyTemplate = fullText.Substring(bodyStart, tags[closeIdx].Start - bodyStart);
                        var sb = new StringBuilder();
                        foreach (TemplateDataBinder.BindingScope childScope in childScopes)
                        {
                            sb.Append(RenderInlineSectionBodyWithImages(bodyTemplate, childScope, options, scopedImages));
                        }

                        int spanLen = (tags[closeIdx].Start + tags[closeIdx].Length) - openTok.Start;
                        edits.Add((openTok.Start, spanLen, sb.ToString()));
                    }

                    t = closeIdx + 1;
                    continue;
                }
            }

            t++;
        }

        if (edits.Count == 0) return;

        for (int e = edits.Count - 1; e >= 0; e--)
        {
            SpliceTextMapRange(starts, values, edits[e].Start, edits[e].Length, edits[e].Replacement);
        }

        for (int i = 0; i < textElements.Count; i++)
        {
            TemplateXmlHelpers.SetTextPreservingWhitespace(textElements[i], values[i]);
        }
    }

    private static string RenderInlineSectionBodyWithImages(
        string bodyTemplate,
        TemplateDataBinder.BindingScope itemScope,
        TemplateBindOptions options,
        Dictionary<string, ScopedInlineImage> scopedImages)
    {
        var tempP = new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", bodyTemplate)));
        Dictionary<string, ScopedInlineImage>? nestedMap = scopedImages;
        ExpandInlineSectionsContainingImages(tempP, itemScope, options, ref nestedMap);
        TemplateDataBinder.BindParagraphInline(tempP, W + "r", W + "t", itemScope, options, preserveImageTags: true);

        string rendered = ReadDirectWordParagraphText(tempP);
        List<TemplateDataBinder.TagToken> imgTags = TemplateDataBinder.ScanTags(rendered.AsSpan());
        for (int i = imgTags.Count - 1; i >= 0; i--)
        {
            TemplateDataBinder.TagToken tag = imgTags[i];
            if (tag.Kind != TemplateDataBinder.TokenKind.Image || scopedImages.ContainsKey(tag.Expression))
            {
                continue;
            }

            if (itemScope.TryResolve(tag.Expression.AsSpan(), out TemplateDataValue val) &&
                val.Kind == TemplateValueKind.Image &&
                val.ImageValue is not null)
            {
                string synKey = string.Create(CultureInfo.InvariantCulture, $"__morion_scoped_img_{scopedImages.Count}");
                scopedImages[synKey] = new ScopedInlineImage(val.ImageValue, tag.ImageWidthInches, tag.ImageHeightInches);
                string synTag = string.Create(CultureInfo.InvariantCulture, $"{{{{image:{synKey}}}}}");
                rendered = string.Concat(
                    rendered.AsSpan(0, tag.Start),
                    synTag.AsSpan(),
                    rendered.AsSpan(tag.Start + tag.Length));
            }
            else if (options.RemoveUnmatchedTags)
            {
                rendered = rendered.Remove(tag.Start, tag.Length);
            }
        }

        return rendered;
    }

    private static int FindMatchingInlineTagClose(List<TemplateDataBinder.TagToken> tags, int openIdx, string expression)
    {
        int depth = 0;
        for (int i = openIdx + 1; i < tags.Count; i++)
        {
            if (tags[i].Kind is TemplateDataBinder.TokenKind.SectionOpen or TemplateDataBinder.TokenKind.InvertedSectionOpen &&
                string.Equals(tags[i].Expression, expression, StringComparison.OrdinalIgnoreCase))
            {
                depth++;
            }
            else if (tags[i].Kind == TemplateDataBinder.TokenKind.SectionClose &&
                     string.Equals(tags[i].Expression, expression, StringComparison.OrdinalIgnoreCase))
            {
                if (depth == 0) return i;
                depth--;
            }
        }

        return -1;
    }

    private static void SpliceTextMapRange(int[] starts, string[] values, int editStart, int editLength, string replacement)
    {
        int editEnd = editStart + editLength;
        int firstIdx = -1;
        int lastIdx = -1;
        for (int i = 0; i < values.Length; i++)
        {
            int elemStart = starts[i];
            int elemEnd = elemStart + values[i].Length;
            if (elemEnd <= editStart || elemStart >= editEnd) continue;
            if (firstIdx < 0) firstIdx = i;
            lastIdx = i;
        }

        if (firstIdx < 0 || lastIdx < 0) return;

        int localStart = Math.Max(0, editStart - starts[firstIdx]);
        int localEnd = Math.Min(values[lastIdx].Length, editEnd - starts[lastIdx]);
        string prefix = values[firstIdx][..localStart];
        string suffix = values[lastIdx][localEnd..];

        if (firstIdx == lastIdx)
        {
            values[firstIdx] = string.Concat(prefix, replacement, suffix);
            return;
        }

        values[firstIdx] = string.Concat(prefix, replacement);
        for (int m = firstIdx + 1; m < lastIdx; m++)
        {
            values[m] = string.Empty;
        }
        values[lastIdx] = suffix;
    }

    private void BindWordImagePlaceholders(
        XElement paragraph,
        string partPath,
        TemplateDataBinder.BindingScope scope,
        TemplateBindOptions options,
        ref uint nextDocPrId,
        Dictionary<string, ScopedInlineImage>? scopedImages = null)
    {
        int safetyLimit = 64;
        while (safetyLimit-- > 0)
        {
            List<XElement> textElements = TemplateDataBinder.CollectDirectTextElements(paragraph, W + "r", W + "t");
            if (textElements.Count == 0)
            {
                return;
            }

            (string fullText, int[] starts, string[] values) = TemplateDataBinder.BuildTextMap(textElements);
            if (!TemplateDataBinder.ContainsTag(fullText.AsSpan()))
            {
                return;
            }

            List<TemplateDataBinder.TagToken> tags = TemplateDataBinder.ScanTags(fullText.AsSpan());
            TemplateDataBinder.TagToken? targetImageTag = null;
            TemplateImageValue? resolvedImage = null;
            double? overrideW = null;
            double? overrideH = null;

            foreach (TemplateDataBinder.TagToken tag in tags)
            {
                if (tag.Kind != TemplateDataBinder.TokenKind.Image)
                {
                    continue;
                }

                if (scopedImages is not null && scopedImages.TryGetValue(tag.Expression, out ScopedInlineImage scoped))
                {
                    targetImageTag = tag;
                    resolvedImage = scoped.Image;
                    overrideW = scoped.TagWidthInches;
                    overrideH = scoped.TagHeightInches;
                    break;
                }

                if (scope.TryResolve(tag.Expression.AsSpan(), out TemplateDataValue val) &&
                    val.Kind == TemplateValueKind.Image &&
                    val.ImageValue is not null)
                {
                    targetImageTag = tag;
                    resolvedImage = val.ImageValue;
                    overrideW = tag.ImageWidthInches;
                    overrideH = tag.ImageHeightInches;
                    break;
                }

                if (options.RemoveUnmatchedTags)
                {
                    targetImageTag = tag;
                    resolvedImage = null;
                    break;
                }
            }

            if (!targetImageTag.HasValue)
            {
                return;
            }

            TemplateDataBinder.TagToken imgTag = targetImageTag.Value;
            if (resolvedImage is null)
            {
                TemplateDataBinder.StripTagRangeFromParagraph(paragraph, W + "r", W + "t", imgTag.Start, imgTag.Length);
                continue;
            }

            XElement drawing = BuildInlineWordDrawing(partPath, resolvedImage, overrideW ?? imgTag.ImageWidthInches, overrideH ?? imgTag.ImageHeightInches, options, ref nextDocPrId);
            ReplaceTagWithWordDrawing(textElements, starts, values, imgTag.Start, imgTag.Length, drawing);
        }
    }

    private XElement BuildInlineWordDrawing(
        string partPath,
        TemplateImageValue image,
        double? tagWidthIn,
        double? tagHeightIn,
        TemplateBindOptions options,
        ref uint nextDocPrId)
    {
        byte[] finalBytes = image.Bytes;
        DocumentImageEffectOptions? eff = image.Effects is { HasAnyEffect: true } ? image.Effects.ResolveEffective() : null;
        bool rasterProcessed = eff is not null && DocumentImageEffectProcessor.IsRasterEffectProcessed(finalBytes, eff);
        if (rasterProcessed) finalBytes = DocumentImageEffectProcessor.Apply(finalBytes, eff);

        OoxmlImageInfo info = OoxmlImageHelper.Inspect(finalBytes);
        string sourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(TemplatePackage.BuildRelsPath(partPath));
        string imgRid;
        string? svgRid = null;
        if (info.Format == OoxmlImageFormat.Svg)
        {
            byte[] pngFallback = OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(finalBytes, info.WidthPx, info.HeightPx);
            int pngNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "word/media/");
            string pngPartPath = string.Create(CultureInfo.InvariantCulture, $"word/media/image{pngNum}.png");
            _package.BinaryParts[pngPartPath] = pngFallback;
            _package.EnsureDefaultContentType("png", "image/png");
            imgRid = _package.AddRelationship(partPath, RelImage, TemplatePackage.BuildRelativeTarget(sourceDir, pngPartPath));

            int svgNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "word/media/");
            string svgPartPath = string.Create(CultureInfo.InvariantCulture, $"word/media/image{svgNum}.svg");
            _package.BinaryParts[svgPartPath] = finalBytes;
            _package.EnsureDefaultContentType("svg", "image/svg+xml");
            svgRid = _package.AddRelationship(partPath, RelImage, TemplatePackage.BuildRelativeTarget(sourceDir, svgPartPath));
        }
        else
        {
            int imgNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "word/media/");
            string imgNumStr = imgNum.ToString(CultureInfo.InvariantCulture);
            string mediaPartPath = string.Create(CultureInfo.InvariantCulture, $"word/media/image{imgNumStr}.{info.Extension}");
            _package.BinaryParts[mediaPartPath] = finalBytes;
            _package.EnsureDefaultContentType(info.Extension, info.ContentType);
            imgRid = _package.AddRelationship(partPath, RelImage, TemplatePackage.BuildRelativeTarget(sourceDir, mediaPartPath));
        }

        XElement? partRoot = _package.GetRequiredXml(partPath).Root;
        if (partRoot is not null)
        {
            EnsureNamespaceAttr(partRoot, "r", R.NamespaceName);
            EnsureNamespaceAttr(partRoot, "wp", Wp.NamespaceName);
        }

        double aspect = (double)info.HeightPx / Math.Max(1, info.WidthPx);
        double? widthIn = tagWidthIn ?? image.WidthInches;
        double? heightIn = tagHeightIn ?? image.HeightInches;
        long cx;
        long cy;
        if (widthIn.HasValue && heightIn.HasValue)
        {
            cx = OoxmlUnits.InchesToEmu(widthIn.Value);
            cy = OoxmlUnits.InchesToEmu(heightIn.Value);
        }
        else if (widthIn.HasValue)
        {
            cx = OoxmlUnits.InchesToEmu(widthIn.Value);
            cy = (long)Math.Round(cx * aspect);
        }
        else if (heightIn.HasValue)
        {
            cy = OoxmlUnits.InchesToEmu(heightIn.Value);
            cx = (long)Math.Round(cy / aspect);
        }
        else
        {
            double defaultW = options.DefaultImageWidthInches > 0 ? options.DefaultImageWidthInches : 2.0;
            cx = OoxmlUnits.InchesToEmu(defaultW);
            cy = (long)Math.Round(cx * aspect);
        }

        string cxStr = Math.Max(91440L, cx).ToString(CultureInfo.InvariantCulture);
        string cyStr = Math.Max(91440L, cy).ToString(CultureInfo.InvariantCulture);
        string idStr = (nextDocPrId++).ToString(CultureInfo.InvariantCulture);
        string alt = OoxmlXmlSecurity.StripInvalidXmlChars(image.AltText ?? $"Bound Image {idStr}");

        var blip = new XElement(A + "blip", new XAttribute(R + "embed", imgRid));
        var spPr = new XElement(Pic + "spPr",
            new XElement(A + "xfrm",
                new XElement(A + "off", new XAttribute("x", "0"), new XAttribute("y", "0")),
                new XElement(A + "ext", new XAttribute("cx", cxStr), new XAttribute("cy", cyStr))),
            new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")));
        DrawingMlImageEffectWriter.ApplyToBlipAndShapePr(blip, spPr, eff, rasterProcessed);
        DrawingMlBlipHelper.AppendSvgBlipExtension(blip, svgRid);

        return new XElement(W + "drawing",
            new XElement(Wp + "inline",
                new XAttribute("distT", "0"),
                new XAttribute("distB", "0"),
                new XAttribute("distL", "0"),
                new XAttribute("distR", "0"),
                new XElement(Wp + "extent", new XAttribute("cx", cxStr), new XAttribute("cy", cyStr)),
                new XElement(Wp + "effectExtent", new XAttribute("l", "0"), new XAttribute("t", "0"), new XAttribute("r", "0"), new XAttribute("b", "0")),
                new XElement(Wp + "docPr", new XAttribute("id", idStr), new XAttribute("name", $"Picture {idStr}"), new XAttribute("descr", alt)),
                new XElement(Wp + "cNvGraphicFramePr",
                    new XElement(A + "graphicFrameLocks", new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName), new XAttribute("noChangeAspect", "1"))),
                new XElement(A + "graphic", new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
                    new XElement(A + "graphicData", new XAttribute("uri", "http://schemas.openxmlformats.org/drawingml/2006/picture"),
                        new XElement(Pic + "pic", new XAttribute(XNamespace.Xmlns + "pic", Pic.NamespaceName),
                            new XElement(Pic + "nvPicPr",
                                new XElement(Pic + "cNvPr", new XAttribute("id", idStr), new XAttribute("name", $"Picture {idStr}")),
                                new XElement(Pic + "cNvPicPr")),
                            new XElement(Pic + "blipFill", blip, new XElement(A + "stretch", new XElement(A + "fillRect"))),
                            spPr)))));
    }

    private static void ReplaceTagWithWordDrawing(
        List<XElement> textElements,
        int[] starts,
        string[] values,
        int tagStart,
        int tagLength,
        XElement drawing)
    {
        int tagEnd = tagStart + tagLength;
        int startIdx = -1;
        int endIdx = -1;

        for (int i = 0; i < textElements.Count; i++)
        {
            int elemStart = starts[i];
            int elemEnd = elemStart + values[i].Length;
            if (elemEnd <= tagStart || elemStart >= tagEnd)
            {
                continue;
            }

            if (startIdx < 0)
            {
                startIdx = i;
            }

            endIdx = i;
        }

        if (startIdx < 0 || endIdx < 0)
        {
            return;
        }

        XElement startTextElem = textElements[startIdx];
        XElement endTextElem = textElements[endIdx];
        XElement? startRun = startTextElem.Parent;
        XElement? endRun = endTextElem.Parent;
        if (startRun is null || endRun is null)
        {
            return;
        }

        int localStart = Math.Max(0, tagStart - starts[startIdx]);
        int localEnd = Math.Min(values[endIdx].Length, tagEnd - starts[endIdx]);
        string prefix = values[startIdx][..localStart];
        string suffix = values[endIdx][localEnd..];
        XElement? startRPr = startRun.Element(W + "rPr");

        // Clear intermediate runs strictly between startIdx and endIdx.
        for (int i = startIdx + 1; i < endIdx; i++)
        {
            TemplateXmlHelpers.SetTextPreservingWhitespace(textElements[i], string.Empty);
            XElement? midRun = textElements[i].Parent;
            if (midRun is not null && midRun != startRun && midRun != endRun &&
                !midRun.Elements().Any(e => e.Name != W + "rPr" && e.Name != W + "t"))
            {
                midRun.Remove();
            }
        }

        var drawingRun = new XElement(W + "r", drawing);
        startRun.AddAfterSelf(drawingRun);

        if (startIdx == endIdx)
        {
            if (suffix.Length > 0)
            {
                var suffixRun = new XElement(W + "r");
                if (startRPr is not null)
                {
                    suffixRun.Add(new XElement(startRPr));
                }

                var suffixT = new XElement(W + "t");
                TemplateXmlHelpers.SetTextPreservingWhitespace(suffixT, suffix);
                suffixRun.Add(suffixT);
                drawingRun.AddAfterSelf(suffixRun);
            }
        }
        else
        {
            TemplateXmlHelpers.SetTextPreservingWhitespace(endTextElem, suffix);
            if (suffix.Length == 0 && endRun != startRun &&
                !endRun.Elements().Any(e => e.Name != W + "rPr" && e.Name != W + "t"))
            {
                endRun.Remove();
            }
        }

        TemplateXmlHelpers.SetTextPreservingWhitespace(startTextElem, prefix);
        if (prefix.Length == 0 && !startRun.Elements().Any(e => e.Name != W + "rPr" && e.Name != W + "t"))
        {
            startRun.Remove();
        }
    }

    private static int FindMatchingStandaloneBlockClose(List<XElement> children, int openIdx, string sectionName)
    {
        int depth = 0;
        for (int j = openIdx + 1; j < children.Count; j++)
        {
            if (children[j].Name != W + "p")
            {
                continue;
            }

            string text = ReadDirectWordParagraphText(children[j]);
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

    private static int FindMatchingCrossParagraphClose(
        List<XElement> children,
        int openIdx,
        string sectionName,
        out TemplateDataBinder.TagToken closeTag)
    {
        int depth = 0;
        for (int j = openIdx + 1; j < children.Count; j++)
        {
            if (children[j].Name != W + "p")
            {
                continue;
            }

            string text = ReadDirectWordParagraphText(children[j]);
            List<TemplateDataBinder.TagToken> tags = TemplateDataBinder.ScanTags(text.AsSpan());
            foreach (TemplateDataBinder.TagToken tag in tags)
            {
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
                        closeTag = tag;
                        return j;
                    }

                    depth--;
                }
            }
        }

        closeTag = default;
        return -1;
    }

    private static void RemoveWordElementSafely(XElement elem)
    {
        if (elem.Name == W + "p" && elem.Descendants(W + "sectPr").Any())
        {
            foreach (XElement child in elem.Elements().Where(e => e.Name != W + "pPr").ToList())
            {
                child.Remove();
            }

            return;
        }

        elem.Remove();
    }

    private uint FindMaxWordBookmarkId()
    {
        uint max = 0;
        foreach (XDocument doc in _package.XmlParts.Values)
        {
            foreach (XElement bm in doc.Descendants(W + "bookmarkStart"))
            {
                if (uint.TryParse((string?)bm.Attribute(W + "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id) && id > max)
                {
                    max = id;
                }
            }
        }

        return max;
    }

    private static void RemapClonedWordIds(XElement clonedRoot, ref uint nextBookmarkId, ref uint nextDocPrId)
    {
        Dictionary<string, string>? bmMap = null;
        XName wpDocPr = Wp + "docPr";

        foreach (XElement el in clonedRoot.Descendants())
        {
            if (el.Name == W_bookmarkStart)
            {
                string? oldId = (string?)el.Attribute(W_id);
                if (!string.IsNullOrEmpty(oldId))
                {
                    string newId = (nextBookmarkId++).ToString(CultureInfo.InvariantCulture);
                    (bmMap ??= new Dictionary<string, string>(StringComparer.Ordinal))[oldId] = newId;
                    el.SetAttributeValue(W_id, newId);

                    string? name = (string?)el.Attribute(W_name);
                    if (!string.IsNullOrEmpty(name))
                    {
                        el.SetAttributeValue(W_name, string.Create(CultureInfo.InvariantCulture, $"{name}_{newId}"));
                    }
                }
            }
            else if (el.Name == wpDocPr || el.Name.LocalName == "cNvPr")
            {
                el.SetAttributeValue("id", (nextDocPrId++).ToString(CultureInfo.InvariantCulture));
            }
        }

        if (bmMap is not null)
        {
            foreach (XElement bmEnd in clonedRoot.Descendants(W_bookmarkEnd))
            {
                string? oldId = (string?)bmEnd.Attribute(W_id);
                if (!string.IsNullOrEmpty(oldId) && bmMap.TryGetValue(oldId, out string? newId))
                {
                    bmEnd.SetAttributeValue(W_id, newId);
                }
            }
        }
    }
}
