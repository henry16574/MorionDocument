using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Templates;

namespace Morion.Document.Word;

internal static partial class WordTrackChangesService
{
    private static readonly string[] TcPrChildOrder =
    [
        "cnfStyle", "tcW", "gridSpan", "hMerge", "vMerge", "tcBorders", "shd",
        "noWrap", "tcMar", "textDirection", "tcFitText", "vAlign", "hideMark",
        "headers", "cellIns", "cellDel", "cellMerge", "tcPrChange"
    ];

    private static void ApplyDecisionsToElement(XElement root, Func<string, bool?> resolveDecision)
    {
        // 1. Handle table-row revisions (<w:trPr><w:ins/> / <w:del/>) first so whole rows are accepted/rejected properly.
        List<XElement> rowRevMarkers = root.Descendants()
            .Where(IsTableRowTrackChangeElement)
            .ToList();

        foreach (XElement marker in rowRevMarkers)
        {
            XElement? trPr = marker.Parent;
            XElement? tr = trPr?.Parent;
            if (trPr is null || tr is null || tr.Parent is null) continue;

            string revId = GetLocalAttr(marker, "id") ?? string.Empty;
            bool? decision = resolveDecision(revId);
            if (!decision.HasValue) continue;

            bool isIns = marker.Name.LocalName == "ins";
            bool removeRow = (isIns && !decision.Value) || (!isIns && decision.Value);
            if (removeRow)
            {
                RemoveTableRowCleanly(tr);
            }
            else
            {
                marker.Remove();
                if (!isIns)
                {
                    ConvertDeletionToNormalContent(tr);
                }
            }
        }

        // 2. Handle table-cell revisions (<w:tcPr><w:cellIns/> / <w:cellDel/> / <w:cellMerge/>).
        List<XElement> cellRevMarkers = root.Descendants()
            .Where(IsTableCellTrackChangeElement)
            .ToList();

        foreach (XElement marker in cellRevMarkers)
        {
            XElement? tcPr = marker.Parent;
            XElement? tc = tcPr?.Parent;
            if (tcPr is null || tc is null || tc.Parent is null) continue;

            string revId = GetLocalAttr(marker, "id") ?? string.Empty;
            bool? decision = resolveDecision(revId);
            if (!decision.HasValue) continue;

            string local = marker.Name.LocalName;
            if (local == "cellMerge")
            {
                string? targetVal = decision.Value
                    ? GetLocalAttr(marker, "vMerge")
                    : GetLocalAttr(marker, "vMergeOrig");
                marker.Remove();
                ApplyVerticalMergeState(tcPr, targetVal);
                continue;
            }

            bool isCellIns = local == "cellIns";
            bool removeCell = (isCellIns && !decision.Value) || (!isCellIns && decision.Value);
            if (removeCell)
            {
                XElement? tr = tc.Parent;
                tc.Remove();
                if (tr is not null && tr.Name.LocalName == "tr" && !tr.Elements().Any(e => e.Name.LocalName == "tc"))
                {
                    RemoveTableRowCleanly(tr);
                }
            }
            else
            {
                marker.Remove();
                if (!isCellIns)
                {
                    ConvertDeletionToNormalContent(tc);
                }
            }
        }

        // 3. Handle inline insertions/deletions and moveFrom/moveTo elements deepest-first.
        var resolvedMoveIds = new HashSet<string>(StringComparer.Ordinal);
        List<XElement> candidates = root.Descendants()
            .Where(el => IsInlineTrackChangeElement(el) || IsMoveTrackChangeElement(el))
            .Reverse()
            .ToList();

        foreach (XElement revEl in candidates)
        {
            if (revEl.Parent is null) continue;
            string revId = GetLocalAttr(revEl, "id") ?? string.Empty;
            bool? decision = resolveDecision(revId);
            if (!decision.HasValue) continue;

            string local = revEl.Name.LocalName;
            bool isInsertion = local is "ins" or "moveTo";
            if (local is "moveFrom" or "moveTo" && !string.IsNullOrEmpty(revId))
            {
                resolvedMoveIds.Add(revId);
            }

            XElement? enclosingParent = revEl.Parent;
            if (isInsertion)
            {
                if (decision.Value)
                {
                    UnwrapElement(revEl);
                }
                else
                {
                    revEl.Remove();
                }
            }
            else
            {
                if (decision.Value)
                {
                    revEl.Remove();
                }
                else
                {
                    ConvertDeletionToNormalContent(revEl);
                    UnwrapElement(revEl);
                }
            }

            if (enclosingParent is not null &&
                enclosingParent.Name.LocalName == "hyperlink" &&
                !enclosingParent.Elements().Any())
            {
                enclosingParent.Remove();
            }
        }

        // 4. Clean up move range bookmark markers for resolved move revisions (or whenever no moveFrom/moveTo remains).
        bool anyRemainingMoveFrom = root.Descendants().Any(e => e.Name.LocalName == "moveFrom" && e.Name.Namespace == W);
        bool anyRemainingMoveTo = root.Descendants().Any(e => e.Name.LocalName == "moveTo" && e.Name.Namespace == W);
        foreach (XElement rangeMarker in root.Descendants()
            .Where(e => string.Equals(e.Name.NamespaceName, W.NamespaceName, StringComparison.Ordinal) &&
                        e.Name.LocalName is "moveFromRangeStart" or "moveFromRangeEnd" or "moveToRangeStart" or "moveToRangeEnd")
            .ToList())
        {
            string rangeId = GetLocalAttr(rangeMarker, "id") ?? string.Empty;
            bool isFromMarker = rangeMarker.Name.LocalName is "moveFromRangeStart" or "moveFromRangeEnd";
            bool noRemainingMoves = isFromMarker ? !anyRemainingMoveFrom : !anyRemainingMoveTo;
            if (noRemainingMoves || resolvedMoveIds.Contains(rangeId) || resolveDecision(rangeId).HasValue)
            {
                rangeMarker.Remove();
            }
        }

        // 5. Handle paragraph-mark revisions (<w:pPr><w:rPr><w:ins/> or <w:del/>).
        foreach (XElement pMarkRev in root.Descendants()
            .Where(e => string.Equals(e.Name.NamespaceName, W.NamespaceName, StringComparison.Ordinal) &&
                        e.Name.LocalName is "ins" or "del" &&
                        e.Parent?.Name.LocalName == "rPr" &&
                        e.Parent.Parent?.Name.LocalName == "pPr")
            .ToList())
        {
            string revId = GetLocalAttr(pMarkRev, "id") ?? string.Empty;
            bool? decision = resolveDecision(revId);
            if (!decision.HasValue) continue;

            bool isInsMark = pMarkRev.Name.LocalName == "ins";
            bool mergeParagraphWithNext = (isInsMark && !decision.Value) || (!isInsMark && decision.Value);
            XElement? pPr = pMarkRev.Parent?.Parent;
            XElement? paragraph = pPr?.Parent;
            pMarkRev.Remove();

            if (mergeParagraphWithNext &&
                paragraph is { Name.LocalName: "p" } &&
                pPr is not null &&
                pPr.Element(W + "sectPr") is null &&
                paragraph.ElementsAfterSelf().FirstOrDefault() is { } nextSibling &&
                nextSibling.Name == W + "p")
            {
                List<XNode> inlineNodes = paragraph.Nodes()
                    .Where(n => n is not XElement el || el.Name != W + "pPr")
                    .ToList();
                foreach (XNode node in inlineNodes)
                {
                    node.Remove();
                }

                XElement? nextPPr = nextSibling.Element(W + "pPr");
                if (nextPPr is not null)
                {
                    for (int i = inlineNodes.Count - 1; i >= 0; i--)
                    {
                        nextPPr.AddAfterSelf(inlineNodes[i]);
                    }
                }
                else
                {
                    for (int i = inlineNodes.Count - 1; i >= 0; i--)
                    {
                        nextSibling.AddFirst(inlineNodes[i]);
                    }
                }

                paragraph.Remove();
            }
        }

        // 6. Handle formatting / property revisions (*PrChange).
        foreach (XElement prChange in root.Descendants()
            .Where(e => string.Equals(e.Name.NamespaceName, W.NamespaceName, StringComparison.Ordinal) &&
                        e.Name.LocalName is "rPrChange" or "pPrChange" or "tblPrChange" or "trPrChange" or "tcPrChange" or "sectPrChange" or "tblGridChange")
            .Reverse()
            .ToList())
        {
            XElement? parentPr = prChange.Parent;
            if (parentPr is null) continue;

            string revId = GetLocalAttr(prChange, "id") ?? string.Empty;
            bool? decision = resolveDecision(revId);
            if (!decision.HasValue) continue;

            if (decision.Value)
            {
                prChange.Remove();
                continue;
            }

            XElement? oldPr = prChange.Elements().FirstOrDefault(e => e.Name == parentPr.Name);
            prChange.Remove();
            RestorePreviousProperties(parentPr, oldPr);
        }

        // 7. ECMA-376 CT_Tc requires every <w:tc> to end with a <w:p>.
        foreach (XElement tc in root.Descendants(W + "tc").ToList())
        {
            if (tc.Elements().LastOrDefault()?.Name != W + "p")
            {
                tc.Add(new XElement(W + "p"));
            }
        }
    }

    private static void RestorePreviousProperties(XElement parentPr, XElement? oldPr)
    {
        string local = parentPr.Name.LocalName;
        if (local == "pPr")
        {
            XElement? outerRPr = parentPr.Element(W + "rPr");
            XElement? outerSectPr = parentPr.Element(W + "sectPr");
            var restored = oldPr is not null ? new XElement(oldPr) : new XElement(W + "pPr");
            restored.Elements(W + "rPr").Remove();
            restored.Elements(W + "sectPr").Remove();
            if (outerRPr is not null)
            {
                outerRPr.Remove();
                restored.Add(outerRPr);
            }
            if (outerSectPr is not null)
            {
                outerSectPr.Remove();
                restored.Add(outerSectPr);
            }
            if (restored.HasElements || restored.HasAttributes)
            {
                parentPr.ReplaceWith(restored);
            }
            else
            {
                parentPr.Remove();
            }
            return;
        }

        if (local == "sectPr")
        {
            List<XElement> hfRefs = parentPr.Elements()
                .Where(e => e.Name.LocalName is "headerReference" or "footerReference")
                .Select(e => new XElement(e))
                .ToList();
            var restored = oldPr is not null ? new XElement(oldPr) : new XElement(W + "sectPr");
            foreach (XAttribute attr in parentPr.Attributes())
            {
                if (restored.Attribute(attr.Name) is null)
                {
                    restored.SetAttributeValue(attr.Name, attr.Value);
                }
            }
            restored.Elements().Where(e => e.Name.LocalName is "headerReference" or "footerReference").Remove();
            for (int i = hfRefs.Count - 1; i >= 0; i--)
            {
                restored.AddFirst(hfRefs[i]);
            }
            parentPr.ReplaceWith(restored);
            return;
        }

        if (oldPr is not null)
        {
            parentPr.ReplaceWith(new XElement(oldPr));
        }
        else
        {
            parentPr.Remove();
        }
    }

    private static void ApplyVerticalMergeState(XElement tcPr, string? mergeVal)
    {
        tcPr.Elements(W + "vMerge").Remove();
        if (string.IsNullOrWhiteSpace(mergeVal))
        {
            return;
        }

        XElement vMerge = mergeVal.Equals("rest", StringComparison.OrdinalIgnoreCase) ||
                          mergeVal.Equals("restart", StringComparison.OrdinalIgnoreCase)
            ? new XElement(W + "vMerge", new XAttribute(W + "val", "restart"))
            : new XElement(W + "vMerge");
        TemplateXmlHelpers.InsertElementInSchemaOrder(tcPr, vMerge, TcPrChildOrder);
    }

    private static void RemoveTableRowCleanly(XElement tr)
    {
        XElement? tbl = tr.Parent;
        tr.Remove();
        if (tbl is not null && tbl.Name.LocalName == "tbl" && !tbl.Elements().Any(e => e.Name.LocalName == "tr"))
        {
            tbl.Remove();
        }
    }

    private static void UnwrapElement(XElement element)
    {
        List<XNode> children = element.Nodes().ToList();
        foreach (XNode child in children)
        {
            child.Remove();
            element.AddBeforeSelf(child);
        }
        element.Remove();
    }

    private static void ConvertDeletionToNormalContent(XElement delEl)
    {
        List<XElement> delTextElements = delEl.Descendants()
            .Where(e => e.Name.LocalName is "delText" or "delInstrText" &&
                        !HasNestedDeletionAncestor(e, delEl))
            .ToList();

        foreach (XElement dt in delTextElements)
        {
            string targetLocalName = dt.Name.LocalName == "delInstrText" ? "instrText" : "t";
            var replacement = new XElement(W + targetLocalName);
            foreach (XAttribute attr in dt.Attributes())
            {
                replacement.Add(new XAttribute(attr.Name, attr.Value));
            }
            TemplateXmlHelpers.SetTextPreservingWhitespace(replacement, dt.Value);
            dt.ReplaceWith(replacement);
        }
    }

    private static bool HasNestedDeletionAncestor(XElement element, XElement scopeRoot)
    {
        for (XElement? cur = element.Parent; cur is not null && !ReferenceEquals(cur, scopeRoot); cur = cur.Parent)
        {
            if (cur.Name.Namespace == W && cur.Name.LocalName is "del" or "moveFrom")
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsInlineTrackChangeElement(XElement el) =>
        el.Name.LocalName is "ins" or "del" &&
        string.Equals(el.Name.NamespaceName, W.NamespaceName, StringComparison.Ordinal) &&
        el.Parent?.Name.LocalName is not ("rPr" or "trPr");

    private static bool IsTableRowTrackChangeElement(XElement el) =>
        el.Name.LocalName is "ins" or "del" &&
        string.Equals(el.Name.NamespaceName, W.NamespaceName, StringComparison.Ordinal) &&
        el.Parent?.Name.LocalName == "trPr";

    private static bool IsTableCellTrackChangeElement(XElement el) =>
        el.Name.LocalName is "cellIns" or "cellDel" or "cellMerge" &&
        string.Equals(el.Name.NamespaceName, W.NamespaceName, StringComparison.Ordinal) &&
        el.Parent?.Name.LocalName == "tcPr";

    private static bool IsMoveTrackChangeElement(XElement el) =>
        el.Name.LocalName is "moveFrom" or "moveTo" &&
        string.Equals(el.Name.NamespaceName, W.NamespaceName, StringComparison.Ordinal);

    private static string ExtractVisibleText(List<XElement> runs)
    {
        var sb = new StringBuilder();
        foreach (XElement r in runs)
        {
            foreach (XElement child in r.Elements())
            {
                switch (child.Name.LocalName)
                {
                    case "t": sb.Append(child.Value); break;
                    case "tab":
                    case "ptab": sb.Append('\t'); break;
                    case "br":
                    case "cr": sb.Append('\n'); break;
                    case "noBreakHyphen": sb.Append('-'); break;
                }
            }
        }
        return sb.ToString();
    }

    private static string ExtractInsertionText(XElement insEl)
    {
        var sb = new StringBuilder();
        foreach (XElement el in insEl.Descendants())
        {
            if (el.Ancestors().Any(a => a != insEl && a.Name.LocalName is "del" or "moveFrom"))
            {
                continue;
            }

            switch (el.Name.LocalName)
            {
                case "t": sb.Append(el.Value); break;
                case "tab":
                case "ptab": sb.Append('\t'); break;
                case "br":
                case "cr": sb.Append('\n'); break;
                case "noBreakHyphen": sb.Append('-'); break;
            }
        }
        return sb.ToString();
    }

    private static string ExtractDirectInsertionText(XElement insEl) =>
        ExtractInsertionText(insEl);

    private static string ExtractDeletionText(XElement delEl)
    {
        var sb = new StringBuilder();
        foreach (XElement el in delEl.Descendants())
        {
            switch (el.Name.LocalName)
            {
                case "delText":
                case "t": sb.Append(el.Value); break;
                case "tab":
                case "ptab": sb.Append('\t'); break;
                case "br":
                case "cr": sb.Append('\n'); break;
                case "noBreakHyphen": sb.Append('-'); break;
            }
        }
        return sb.ToString();
    }

    private static string? GetLocalAttr(XElement element, string localName)
    {
        foreach (XAttribute attr in element.Attributes())
        {
            if (attr.Name.LocalName == localName) return attr.Value;
        }
        return null;
    }

    private static DateTimeOffset ParseUtcDateOffset(string? raw)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            DateTimeOffset.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset dto))
        {
            return dto;
        }
        return DateTimeOffset.MinValue;
    }
}
