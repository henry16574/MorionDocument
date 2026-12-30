using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace Morion.Document.Word;

internal static partial class WordTrackChangesService
{
    private sealed record InlineSegment(
        XElement TopElement,
        XElement ContentContainer,
        bool IsPreservedWrapper,
        int StartOffset,
        int EndOffset,
        List<XElement> ActiveRuns);

    private static bool TryRecordTrackedChangePreservingInlineWrappers(
        XElement targetP,
        string safeNewText,
        ref int nextId,
        string safeAuthor,
        string dateStr,
        out bool changed)
    {
        changed = false;
        bool hasInlineWrapper = targetP.Elements().Any(e => e.Name.LocalName is "hyperlink" or "sdt");
        if (!hasInlineWrapper)
        {
            return false;
        }

        List<InlineSegment> segments = BuildInlineSegments(targetP, out string oldText, out XElement? fallbackRPr);
        if (string.Equals(oldText, safeNewText, StringComparison.Ordinal))
        {
            return true;
        }

        changed = true;

        ComputeCommonPrefixAndSuffix(oldText, safeNewText, out int prefixLen, out int suffixLen);
        int editStart = prefixLen;
        int editEnd = oldText.Length - suffixLen;
        string insertedMiddle = safeNewText.Substring(prefixLen, safeNewText.Length - prefixLen - suffixLen);

        // Case 1: The edited span falls entirely inside a single preserved wrapper (<w:hyperlink> or inline <w:sdt>).
        for (int i = 0; i < segments.Count; i++)
        {
            InlineSegment seg = segments[i];
            if (!seg.IsPreservedWrapper)
            {
                continue;
            }

            bool isSingleContentSegment = segments.Count == 1;
            bool editInsideSegment = editStart >= seg.StartOffset && editEnd <= seg.EndOffset &&
                                     (editEnd > editStart || editStart > seg.StartOffset || editEnd < seg.EndOffset || isSingleContentSegment);
            if (isSingleContentSegment || editInsideSegment)
            {
                int localStart = Math.Clamp(editStart - seg.StartOffset, 0, seg.EndOffset - seg.StartOffset);
                int localEnd = Math.Clamp(editEnd - seg.StartOffset, localStart, seg.EndOffset - seg.StartOffset);
                string segOldText = oldText.Substring(seg.StartOffset, seg.EndOffset - seg.StartOffset);
                string segNewText = string.Concat(
                    segOldText.AsSpan(0, localStart),
                    insertedMiddle,
                    segOldText.AsSpan(localEnd));
                ReplaceInsideContainer(seg.ContentContainer, segNewText, ref nextId, safeAuthor, dateStr, fallbackRPr);
                return true;
            }
        }

        // Case 2 / 3: Edit touches plain runs outside wrappers, or spans across wrappers and runs.
        // Preserve EVERY <w:hyperlink> and <w:sdt> element in-place (never strip them).
        XElement? insertionAnchor = null;
        bool insertedEmitted = false;

        for (int i = 0; i < segments.Count; i++)
        {
            InlineSegment seg = segments[i];
            bool overlaps = seg.EndOffset > editStart && seg.StartOffset < editEnd;
            bool insertPointAtEmptyEdit = editStart == editEnd && editStart >= seg.StartOffset && editStart <= seg.EndOffset;
            if (!overlaps && !insertPointAtEmptyEdit)
            {
                continue;
            }

            if (seg.IsPreservedWrapper)
            {
                int localStart = Math.Clamp(editStart - seg.StartOffset, 0, seg.EndOffset - seg.StartOffset);
                int localEnd = Math.Clamp(editEnd - seg.StartOffset, localStart, seg.EndOffset - seg.StartOffset);
                string segOldText = oldText.Substring(seg.StartOffset, seg.EndOffset - seg.StartOffset);
                string remainingText = string.Concat(segOldText.AsSpan(0, localStart), segOldText.AsSpan(localEnd));
                ReplaceInsideContainer(seg.ContentContainer, remainingText, ref nextId, safeAuthor, dateStr, fallbackRPr);
                insertionAnchor ??= seg.TopElement;
                continue;
            }

            if (seg.TopElement.Name.LocalName is "ins" or "moveTo")
            {
                int localStart = Math.Clamp(editStart - seg.StartOffset, 0, seg.EndOffset - seg.StartOffset);
                int localEnd = Math.Clamp(editEnd - seg.StartOffset, localStart, seg.EndOffset - seg.StartOffset);
                string segOldText = oldText.Substring(seg.StartOffset, seg.EndOffset - seg.StartOffset);
                string keptBefore = segOldText[..localStart];
                string keptAfter = segOldText[localEnd..];

                WrapActiveRunsInsideInsertionAsDeletion(seg.TopElement, ref nextId, safeAuthor, dateStr);
                XElement? segRPr = seg.ActiveRuns.Select(r => r.Element(W + "rPr")).FirstOrDefault(x => x is not null) ?? fallbackRPr;
                string replacementForSeg = !insertedEmitted
                    ? string.Concat(keptBefore, insertedMiddle, keptAfter)
                    : string.Concat(keptBefore, keptAfter);
                insertedEmitted = true;

                if (replacementForSeg.Length > 0)
                {
                    var newIns = new XElement(W + "ins",
                        new XAttribute(W + "id", (nextId++).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute(W + "author", safeAuthor),
                        new XAttribute(W + "date", dateStr),
                        BuildTextRunElement(replacementForSeg, segRPr));
                    seg.TopElement.AddAfterSelf(newIns);
                }

                insertionAnchor ??= seg.TopElement;
                continue;
            }

            // Direct baseline run (<w:r>) or <w:fldSimple> overlapping the edited span.
            int runLocalStart = Math.Clamp(editStart - seg.StartOffset, 0, seg.EndOffset - seg.StartOffset);
            int runLocalEnd = Math.Clamp(editEnd - seg.StartOffset, runLocalStart, seg.EndOffset - seg.StartOffset);
            string runOldText = oldText.Substring(seg.StartOffset, seg.EndOffset - seg.StartOffset);
            XElement? runRPr = seg.ActiveRuns.Select(r => r.Element(W + "rPr")).FirstOrDefault(x => x is not null) ?? fallbackRPr;

            string beforeSlice = runOldText[..runLocalStart];
            string deletedSlice = runOldText.Substring(runLocalStart, runLocalEnd - runLocalStart);
            string afterSlice = runOldText[runLocalEnd..];

            var replacements = new List<XElement>(4);
            if (beforeSlice.Length > 0)
            {
                replacements.Add(BuildTextRunElement(beforeSlice, runRPr));
            }

            if (deletedSlice.Length > 0)
            {
                XElement delRun = ConvertRunToDeletionRun(BuildTextRunElement(deletedSlice, runRPr));
                replacements.Add(new XElement(W + "del",
                    new XAttribute(W + "id", (nextId++).ToString(CultureInfo.InvariantCulture)),
                    new XAttribute(W + "author", safeAuthor),
                    new XAttribute(W + "date", dateStr),
                    delRun));
            }

            if (!insertedEmitted && insertedMiddle.Length > 0)
            {
                replacements.Add(new XElement(W + "ins",
                    new XAttribute(W + "id", (nextId++).ToString(CultureInfo.InvariantCulture)),
                    new XAttribute(W + "author", safeAuthor),
                    new XAttribute(W + "date", dateStr),
                    BuildTextRunElement(insertedMiddle, runRPr)));
                insertedEmitted = true;
            }

            if (afterSlice.Length > 0)
            {
                replacements.Add(BuildTextRunElement(afterSlice, runRPr));
            }

            if (seg.TopElement.Name == W + "r" && RunHasPreservedNonTextContent(seg.TopElement))
            {
                XElement? preservedNonText = BuildPreservedNonTextRun(seg.TopElement);
                if (preservedNonText is not null)
                {
                    replacements.Add(preservedNonText);
                }
            }

            if (replacements.Count > 0)
            {
                foreach (XElement rep in replacements)
                {
                    seg.TopElement.AddBeforeSelf(rep);
                }

                insertionAnchor ??= replacements[^1];
            }

            seg.TopElement.Remove();
        }

        if (!insertedEmitted && insertedMiddle.Length > 0)
        {
            var insElem = new XElement(W + "ins",
                new XAttribute(W + "id", (nextId++).ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "author", safeAuthor),
                new XAttribute(W + "date", dateStr),
                BuildTextRunElement(insertedMiddle, fallbackRPr));

            if (insertionAnchor is not null && insertionAnchor.Parent == targetP)
            {
                insertionAnchor.AddAfterSelf(insElem);
            }
            else
            {
                targetP.Add(insElem);
            }
        }

        return true;
    }

    private static List<InlineSegment> BuildInlineSegments(
        XElement paragraph,
        out string fullText,
        out XElement? firstRPr)
    {
        var segments = new List<InlineSegment>();
        var sb = new System.Text.StringBuilder();
        firstRPr = null;

        foreach (XElement child in paragraph.Elements())
        {
            string local = child.Name.LocalName;
            if (local == "r")
            {
                string txt = ExtractVisibleText([child]);
                if (txt.Length == 0 && RunHasPreservedNonTextContent(child))
                {
                    continue;
                }

                int start = sb.Length;
                sb.Append(txt);
                firstRPr ??= child.Element(W + "rPr");
                segments.Add(new InlineSegment(child, child, IsPreservedWrapper: false, start, sb.Length, [child]));
            }
            else if (local == "hyperlink")
            {
                List<XElement> runs = EnumerateActiveRuns(child).ToList();
                int start = sb.Length;
                sb.Append(ExtractVisibleText(runs));
                firstRPr ??= runs.Select(r => r.Element(W + "rPr")).FirstOrDefault(x => x is not null);
                segments.Add(new InlineSegment(child, child, IsPreservedWrapper: true, start, sb.Length, runs));
            }
            else if (local == "sdt")
            {
                XElement? sdtContent = child.Elements().FirstOrDefault(e => e.Name.LocalName == "sdtContent");
                if (sdtContent is null) continue;
                List<XElement> runs = EnumerateActiveRuns(sdtContent).ToList();
                int start = sb.Length;
                sb.Append(ExtractVisibleText(runs));
                firstRPr ??= runs.Select(r => r.Element(W + "rPr")).FirstOrDefault(x => x is not null);
                segments.Add(new InlineSegment(child, sdtContent, IsPreservedWrapper: true, start, sb.Length, runs));
            }
            else if (local is "fldSimple" or "ins" or "moveTo")
            {
                List<XElement> runs = EnumerateActiveRuns(child).ToList();
                int start = sb.Length;
                sb.Append(ExtractVisibleText(runs));
                firstRPr ??= runs.Select(r => r.Element(W + "rPr")).FirstOrDefault(x => x is not null);
                segments.Add(new InlineSegment(child, child, IsPreservedWrapper: false, start, sb.Length, runs));
            }
        }

        fullText = sb.ToString();
        return segments;
    }

    private static void ReplaceInsideContainer(
        XElement container,
        string newText,
        ref int nextId,
        string safeAuthor,
        string dateStr,
        XElement? fallbackRPr)
    {
        List<XElement> directBaselineChildren = [];
        List<XElement> baselineRuns = [];
        List<XElement> existingInsertions = [];
        List<XElement> allVisibleRuns = [];

        foreach (XElement child in container.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "r":
                    if (ExtractVisibleText([child]).Length == 0 && RunHasPreservedNonTextContent(child))
                    {
                        break;
                    }

                    directBaselineChildren.Add(child);
                    baselineRuns.Add(child);
                    allVisibleRuns.Add(child);
                    break;
                case "hyperlink":
                case "fldSimple":
                    directBaselineChildren.Add(child);
                    foreach (XElement r in EnumerateActiveRuns(child))
                    {
                        baselineRuns.Add(r);
                        allVisibleRuns.Add(r);
                    }
                    break;
                case "ins":
                case "moveTo":
                    existingInsertions.Add(child);
                    foreach (XElement r in EnumerateActiveRuns(child))
                    {
                        allVisibleRuns.Add(r);
                    }
                    break;
            }
        }

        string oldText = ExtractVisibleText(allVisibleRuns);
        if (string.Equals(oldText, newText, StringComparison.Ordinal))
        {
            return;
        }

        XElement? templateRPr = allVisibleRuns.Select(r => r.Element(W + "rPr")).FirstOrDefault(x => x is not null) ?? fallbackRPr;

        foreach (XElement insContainer in existingInsertions)
        {
            WrapActiveRunsInsideInsertionAsDeletion(insContainer, ref nextId, safeAuthor, dateStr);
        }

        foreach (XElement child in directBaselineChildren)
        {
            child.Remove();
        }

        string baselineText = ExtractVisibleText(baselineRuns);
        if (baselineRuns.Count > 0 && (baselineText.Length > 0 || baselineRuns.Any(r => r.Elements().Any(e => e.Name.LocalName == "instrText"))))
        {
            var delElem = new XElement(W + "del",
                new XAttribute(W + "id", (nextId++).ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "author", safeAuthor),
                new XAttribute(W + "date", dateStr));

            foreach (XElement origRun in baselineRuns)
            {
                XElement delRun = ConvertRunToDeletionRun(origRun);
                if (delRun.Elements().Any(e => e.Name != W + "rPr"))
                {
                    delElem.Add(delRun);
                }
            }

            if (delElem.HasElements)
            {
                if (existingInsertions.Count > 0 && existingInsertions[0].Parent == container)
                {
                    existingInsertions[0].AddBeforeSelf(delElem);
                }
                else
                {
                    container.Add(delElem);
                }
            }
        }

        if (newText.Length > 0)
        {
            container.Add(new XElement(W + "ins",
                new XAttribute(W + "id", (nextId++).ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "author", safeAuthor),
                new XAttribute(W + "date", dateStr),
                BuildTextRunElement(newText, templateRPr)));
        }
    }

    private static bool RunHasPreservedNonTextContent(XElement run)
    {
        foreach (XElement child in run.Elements())
        {
            if (child.Name.LocalName is "drawing" or "pict" or "footnoteReference" or "endnoteReference" or "commentReference" or "fldChar" or "instrText" or "object")
            {
                return true;
            }
        }

        return false;
    }

    private static XElement? BuildPreservedNonTextRun(XElement originalRun)
    {
        XElement? rPr = originalRun.Element(W + "rPr");
        var preserved = new XElement(W + "r");
        if (rPr is not null)
        {
            preserved.Add(new XElement(rPr));
        }

        bool any = false;
        foreach (XElement child in originalRun.Elements())
        {
            if (child.Name.LocalName is "drawing" or "pict" or "footnoteReference" or "endnoteReference" or "commentReference" or "fldChar" or "instrText" or "object")
            {
                preserved.Add(new XElement(child));
                any = true;
            }
        }

        return any ? preserved : null;
    }

    private static void ComputeCommonPrefixAndSuffix(
        string oldText,
        string newText,
        out int prefixLen,
        out int suffixLen)
    {
        int minLen = Math.Min(oldText.Length, newText.Length);
        prefixLen = 0;
        while (prefixLen < minLen && oldText[prefixLen] == newText[prefixLen])
        {
            prefixLen++;
        }

        int maxSuffix = minLen - prefixLen;
        suffixLen = 0;
        while (suffixLen < maxSuffix &&
               oldText[oldText.Length - 1 - suffixLen] == newText[newText.Length - 1 - suffixLen])
        {
            suffixLen++;
        }
    }
}
