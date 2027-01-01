using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document.Pdf;

internal static partial class PdfTextRedactor
{
    private sealed class BdcScope
    {
        public int DictStart { get; init; }
        public int DictEnd { get; init; }
        public PdfDict? PropsDict { get; init; }
        public string? PropName { get; init; }
        public bool HasActualText { get; init; }
        public int? Mcid { get; init; }
        public bool AnyRedactedInside { get; set; }
    }

    private static DisplayRect ComputeUnitSquareDisplayRect(PdfReaderPage page, Matrix2D ctm)
    {
        (double px0, double py0) = ctm.TransformPoint(0.0, 0.0);
        (double px1, double py1) = ctm.TransformPoint(1.0, 0.0);
        (double px2, double py2) = ctm.TransformPoint(0.0, 1.0);
        (double px3, double py3) = ctm.TransformPoint(1.0, 1.0);

        (double dx0, double dy0) = PdfOverlaySupport.PdfPointToDisplayTopDown(page, px0, py0);
        (double dx1, double dy1) = PdfOverlaySupport.PdfPointToDisplayTopDown(page, px1, py1);
        (double dx2, double dy2) = PdfOverlaySupport.PdfPointToDisplayTopDown(page, px2, py2);
        (double dx3, double dy3) = PdfOverlaySupport.PdfPointToDisplayTopDown(page, px3, py3);

        double left = Math.Min(Math.Min(dx0, dx1), Math.Min(dx2, dx3));
        double right = Math.Max(Math.Max(dx0, dx1), Math.Max(dx2, dx3));
        double top = Math.Min(Math.Min(dy0, dy1), Math.Min(dy2, dy3));
        double bottom = Math.Max(Math.Max(dy0, dy1), Math.Max(dy2, dy3));
        return new DisplayRect(left, top, right, bottom);
    }

    private static bool RectsIntersect(DisplayRect a, DisplayRect b) =>
        a.Right > b.Left && a.Left < b.Right && a.Bottom > b.Top && a.Top < b.Bottom;

    private static bool IntersectsAnyRedaction(DisplayRect rect, List<DisplayRect> displayRects)
    {
        for (int i = 0; i < displayRects.Count; i++)
        {
            if (RectsIntersect(rect, displayRects[i]))
                return true;
        }
        return false;
    }

    private static bool TryExtractAnnotDisplayRect(PdfReaderDocument doc, PdfReaderPage page, PdfDict annotDict, out DisplayRect rect)
    {
        rect = default;
        if (!annotDict.TryGet("Rect", out PdfObject? rawRect) || doc.ResolveArray(rawRect) is not { Count: >= 4 } arr)
            return false;

        double x1 = Num(arr.Items, 0);
        double y1 = Num(arr.Items, 1);
        double x2 = Num(arr.Items, 2);
        double y2 = Num(arr.Items, 3);
        (double dx1, double dy1) = PdfOverlaySupport.PdfPointToDisplayTopDown(page, x1, y1);
        (double dx2, double dy2) = PdfOverlaySupport.PdfPointToDisplayTopDown(page, x2, y2);
        rect = new DisplayRect(Math.Min(dx1, dx2), Math.Min(dy1, dy2), Math.Max(dx1, dx2), Math.Max(dy1, dy2));
        return true;
    }

    private static void SanitizePageAnnotationsAndFields(
        PdfReaderDocument doc,
        PdfReaderPage page,
        List<DisplayRect> displayRects,
        Dictionary<string, PdfObject> pageEntries,
        SortedDictionary<int, byte[]> objects,
        HashSet<int> clearedFieldObjIds,
        HashSet<int> replacedObjectCandidates)
    {
        if (!pageEntries.TryGetValue("Annots", out PdfObject? rawAnnots) || doc.ResolveArray(rawAnnots) is not { } annotsArr)
            return;

        var keptAnnots = new List<PdfObject>(annotsArr.Items.Count);
        bool changed = false;

        foreach (PdfObject item in annotsArr.Items)
        {
            if (doc.ResolveDict(item) is not { } annotDict)
            {
                keptAnnots.Add(item);
                continue;
            }

            if (TryExtractAnnotDisplayRect(doc, page, annotDict, out DisplayRect annotRect) &&
                IntersectsAnyRedaction(annotRect, displayRects))
            {
                changed = true;
                if (string.Equals(annotDict.GetName("Subtype"), "Widget", StringComparison.Ordinal))
                {
                    QueueSensitiveWidgetRefs(doc, annotDict, replacedObjectCandidates);
                    if (item is PdfIndirectRef widgetRef && widgetRef.ObjectNumber > 0)
                    {
                        clearedFieldObjIds.Add(widgetRef.ObjectNumber);
                        objects[widgetRef.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(StripWidgetSensitiveKeys(annotDict));
                    }

                    var visitedParents = new HashSet<int>();
                    PdfIndirectRef? parentRef = annotDict.GetRef("Parent");
                    int parentDepth = 0;
                    while (parentDepth++ < 16 &&
                           parentRef is { ObjectNumber: > 0 } pr &&
                           visitedParents.Add(pr.ObjectNumber) &&
                           doc.ResolveObject(pr.ObjectNumber) is PdfDict parentDict)
                    {
                        QueueSensitiveWidgetRefs(doc, parentDict, replacedObjectCandidates);
                        clearedFieldObjIds.Add(pr.ObjectNumber);
                        objects[pr.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(StripWidgetSensitiveKeys(parentDict));
                        parentRef = parentDict.GetRef("Parent");
                    }
                }
                else
                {
                    if (annotDict.TryGet("AP", out PdfObject? rawAp) && rawAp is not null)
                        CollectIndirectObjectIds(doc, rawAp, replacedObjectCandidates, depth: 0);
                    if (annotDict.TryGet("Popup", out PdfObject? rawPopup) && rawPopup is not null)
                        CollectIndirectObjectIds(doc, rawPopup, replacedObjectCandidates, depth: 0);
                    if (item is PdfIndirectRef annotRef && annotRef.ObjectNumber > 0)
                        replacedObjectCandidates.Add(annotRef.ObjectNumber);
                }
                continue;
            }

            keptAnnots.Add(item);
        }

        if (changed)
        {
            if (keptAnnots.Count == 0)
                pageEntries.Remove("Annots");
            else
                pageEntries["Annots"] = new PdfArray(keptAnnots);
        }
    }

    private static void QueueSensitiveWidgetRefs(PdfReaderDocument doc, PdfDict dict, HashSet<int> replacedObjectCandidates)
    {
        ReadOnlySpan<string> keys = ["AP", "V", "DV", "RV"];
        foreach (string key in keys)
        {
            if (dict.TryGet(key, out PdfObject? rawVal) && rawVal is not null)
                CollectIndirectObjectIds(doc, rawVal, replacedObjectCandidates, depth: 0);
        }
    }

    private static PdfDict StripWidgetSensitiveKeys(PdfDict dict)
    {
        var cleared = new Dictionary<string, PdfObject>(dict.Entries, StringComparer.Ordinal);
        cleared.Remove("V");
        cleared.Remove("DV");
        cleared.Remove("RV");
        cleared.Remove("AP");
        cleared.Remove("Contents");
        cleared.Remove("TU");
        return new PdfDict(cleared);
    }

    private static bool StreamReferencesXObject(byte[] streamBytes, string xObjName)
    {
        if (streamBytes.Length == 0 || string.IsNullOrEmpty(xObjName))
            return false;

        var tok = new PdfTokenizer(streamBytes, 0);
        string? prevName = null;
        while (tok.ReadNextContentTokenWithSpan(out PdfObject? operand, out string? op, out _, out _))
        {
            if (operand is PdfName pn)
            {
                prevName = pn.Name;
                continue;
            }
            if (op == "Do" && string.Equals(prevName, xObjName, StringComparison.Ordinal))
                return true;
            prevName = null;
        }
        return false;
    }

    private static void CollectIndirectObjectIds(PdfReaderDocument doc, PdfObject obj, HashSet<int> targets, int depth)
    {
        if (depth > 8) return;
        switch (obj)
        {
            case PdfIndirectRef rf when rf.ObjectNumber > 0:
                if (targets.Add(rf.ObjectNumber))
                {
                    PdfObject? resolved = doc.ResolveObject(rf.ObjectNumber);
                    if (resolved is PdfDict or PdfArray)
                        CollectIndirectObjectIds(doc, resolved, targets, depth + 1);
                }
                break;
            case PdfArray arr:
                foreach (PdfObject item in arr.Items)
                    CollectIndirectObjectIds(doc, item, targets, depth + 1);
                break;
            case PdfDict dict:
                foreach (KeyValuePair<string, PdfObject> kvp in dict.Entries)
                {
                    if (kvp.Key is "Parent" or "P") continue;
                    CollectIndirectObjectIds(doc, kvp.Value, targets, depth + 1);
                }
                break;
        }
    }

    private static bool StreamReferencesProperty(byte[] streamBytes, string propName)
    {
        if (streamBytes.Length == 0 || string.IsNullOrEmpty(propName))
            return false;

        var tok = new PdfTokenizer(streamBytes, 0);
        string? prevName = null;
        while (tok.ReadNextContentTokenWithSpan(out PdfObject? operand, out string? op, out _, out _))
        {
            if (operand is PdfName pn)
            {
                prevName = pn.Name;
                continue;
            }
            if (op is "BDC" or "DP" && string.Equals(prevName, propName, StringComparison.Ordinal))
                return true;
            prevName = null;
        }
        return false;
    }

    internal static void ApplyRemappedProperties(
        PdfReaderDocument doc,
        Dictionary<string, PdfObject> resEntries,
        byte[] strippedStreamBytes,
        Dictionary<string, int> remappedProperties,
        HashSet<string> removedPropertyNames,
        HashSet<int> replacedObjectCandidates)
    {
        if (remappedProperties.Count == 0 && removedPropertyNames.Count == 0)
            return;

        var propEntries = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
        if (resEntries.TryGetValue("Properties", out PdfObject? rawProps) && doc.ResolveDict(rawProps) is { } existingProps)
        {
            foreach (KeyValuePair<string, PdfObject> entry in existingProps.Entries)
            {
                if (removedPropertyNames.Contains(entry.Key) && !StreamReferencesProperty(strippedStreamBytes, entry.Key))
                {
                    if (entry.Value is PdfIndirectRef propRef && propRef.ObjectNumber > 0)
                        replacedObjectCandidates.Add(propRef.ObjectNumber);
                    continue;
                }
                propEntries[entry.Key] = entry.Value;
            }
        }

        foreach (KeyValuePair<string, int> kvp in remappedProperties)
            propEntries[kvp.Key] = new PdfIndirectRef(kvp.Value);

        if (propEntries.Count == 0)
            resEntries.Remove("Properties");
        else
            resEntries["Properties"] = new PdfDict(propEntries);
    }

    private static string PickUniqueResourceName(HashSet<string> usedNames, string prefix)
    {
        int counter = 1;
        while (true)
        {
            string candidate = string.Create(CultureInfo.InvariantCulture, $"{prefix}{counter++}");
            if (usedNames.Add(candidate))
                return candidate;
        }
    }

    private static void CheckAndStripInlineImagesInGap(
        byte[] streamBytes,
        int gapStart,
        int gapEnd,
        PdfReaderPage page,
        Matrix2D ctm,
        List<DisplayRect> displayRects,
        List<StreamSplice> splices,
        ref bool modified)
    {
        if (gapEnd - gapStart < 6) return;
        DisplayRect imgRect = ComputeUnitSquareDisplayRect(page, ctm);
        if (!IntersectsAnyRedaction(imgRect, displayRects)) return;

        int pos = gapStart;
        while (pos < gapEnd - 5)
        {
            // Look for standalone keyword BI followed by whitespace
            if (streamBytes[pos] == (byte)'B' && streamBytes[pos + 1] == (byte)'I' &&
                (pos == gapStart || IsPdfWsOrDelim(streamBytes[pos - 1])) &&
                IsPdfWsOrDelim(streamBytes[pos + 2]))
            {
                int biStart = pos;
                int idPos = FindInlineKeyword(streamBytes, pos + 2, gapEnd, (byte)'I', (byte)'D');
                if (idPos < 0) break;
                int dataStart = Math.Min(gapEnd, idPos + 3);
                // Scan backwards from gapEnd so binary 'EI' bytes inside image data cannot truncate the splice.
                int eiPos = FindLastInlineKeyword(streamBytes, dataStart, gapEnd, (byte)'E', (byte)'I');
                if (eiPos < 0) break;
                int eiEnd = eiPos + 2;
                splices.Add(new StreamSplice(biStart, eiEnd, string.Empty));
                modified = true;
                pos = eiEnd;
                continue;
            }
            pos++;
        }
    }

    private static int FindLastInlineKeyword(byte[] data, int start, int end, byte c0, byte c1)
    {
        for (int i = end - 2; i >= start; i--)
        {
            if (data[i] == c0 && data[i + 1] == c1 &&
                (i == start || IsPdfWsOrDelim(data[i - 1])) &&
                (i + 2 >= end || IsPdfWsOrDelim(data[i + 2])))
            {
                return i;
            }
        }
        return -1;
    }

    private static int FindInlineKeyword(byte[] data, int start, int end, byte c0, byte c1)
    {
        for (int i = start; i + 1 < end; i++)
        {
            if (data[i] == c0 && data[i + 1] == c1 &&
                (i == start || IsPdfWsOrDelim(data[i - 1])) &&
                (i + 2 >= end || IsPdfWsOrDelim(data[i + 2])))
            {
                return i;
            }
        }
        return -1;
    }

    private static bool IsPdfWsOrDelim(byte b) =>
        b is 0 or 9 or 10 or 12 or 13 or 32 or (byte)'/' or (byte)'<' or (byte)'>' or (byte)'(' or (byte)')' or (byte)'[' or (byte)']';

    private static void MarkOpenBdcScopesRedacted(Stack<BdcScope> bdcStack, HashSet<int> redactedMcids)
    {
        foreach (BdcScope scope in bdcStack)
        {
            scope.AnyRedactedInside = true;
            if (scope.Mcid.HasValue)
                redactedMcids.Add(scope.Mcid.Value);
        }
    }

    private static void StripActualTextFromBdc(
        BdcScope scope,
        List<StreamSplice> splices,
        SortedDictionary<int, byte[]> objects,
        Dictionary<string, int> remappedProperties,
        HashSet<string> removedPropertyNames,
        HashSet<string> usedPropertyNames,
        ref int nextId,
        ref bool modified)
    {
        if (!scope.AnyRedactedInside || !scope.HasActualText || scope.PropsDict is null)
            return;
        var entries = new Dictionary<string, PdfObject>(scope.PropsDict.Entries, StringComparer.Ordinal);
        entries.Remove("ActualText");
        entries.Remove("Alt");
        entries.Remove("E");
        byte[] serialized = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(entries));

        if (!string.IsNullOrEmpty(scope.PropName))
        {
            int newPropId = nextId++;
            objects[newPropId] = serialized;
            string uniquePropName = PickUniqueResourceName(usedPropertyNames, scope.PropName + "_R");
            remappedProperties[uniquePropName] = newPropId;
            removedPropertyNames.Add(scope.PropName);
            splices.Add(new StreamSplice(scope.DictStart, scope.DictEnd, PdfAcroFormWriter.FormatPdfName(uniquePropName)));
        }
        else
        {
            string replacement = Encoding.Latin1.GetString(serialized);
            splices.Add(new StreamSplice(scope.DictStart, scope.DictEnd, replacement));
        }

        modified = true;
    }

    private static void ScrubMetadataOutlinesAndStructTree(
        PdfReaderDocument doc,
        SortedDictionary<int, byte[]> objects,
        HashSet<string> redactedPatterns,
        Dictionary<int, HashSet<int>> redactedMcidsByPageObjId)
    {
        if (redactedPatterns.Count == 0 && redactedMcidsByPageObjId.Count == 0)
            return;

        // Scrub ALL string fields in /Info (standard + custom keys, skipping PDF date/trapped entries)
        if (redactedPatterns.Count > 0 &&
            doc.Trailer.GetRef("Info") is { ObjectNumber: > 0 } infoRef &&
            doc.ResolveObject(infoRef.ObjectNumber) is PdfDict infoDict)
        {
            var infoKeys = new List<string>(infoDict.Entries.Count);
            foreach (KeyValuePair<string, PdfObject> kvp in infoDict.Entries)
            {
                if (kvp.Key is "CreationDate" or "ModDate" or "Trapped") continue;
                if (kvp.Value is PdfString) infoKeys.Add(kvp.Key);
            }
            if (infoKeys.Count > 0 && TryScrubDictStrings(infoDict, redactedPatterns, infoKeys.ToArray(), out PdfDict scrubbedInfo))
                objects[infoRef.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(scrubbedInfo);
        }

        // Scrub Catalog XMP /Metadata XML stream while preserving valid UTF-8 XML structure
        if (redactedPatterns.Count > 0 &&
            doc.Catalog?.GetRef("Metadata") is { ObjectNumber: > 0 } metaRef &&
            doc.ResolveObject(metaRef.ObjectNumber) is PdfStream metaStream)
        {
            byte[] metaBytes = doc.GetStreamBytes(metaStream);
            if (metaBytes.Length > 0 && TryScrubXmpBytes(metaBytes, redactedPatterns, out byte[] scrubbedXmp))
            {
                var metaDict = new Dictionary<string, PdfObject>(metaStream.Dict.Entries, StringComparer.Ordinal)
                {
                    ["Type"] = new PdfName("Metadata"),
                    ["Subtype"] = new PdfName("XML"),
                    ["Length"] = new PdfNumber(scrubbedXmp.Length, IsInteger: true)
                };
                metaDict.Remove("Filter");
                metaDict.Remove("DecodeParms");
                objects[metaRef.ObjectNumber] = PdfObjectSerializer.SerializeStream(new PdfDict(metaDict), scrubbedXmp);
            }
        }

        // Scrub /Outlines titles
        if (redactedPatterns.Count > 0 &&
            doc.Catalog?.GetRef("Outlines") is { ObjectNumber: > 0 } outlinesRef)
        {
            var visited = new HashSet<int>();
            ScrubOutlineTree(doc, outlinesRef.ObjectNumber, redactedPatterns, objects, visited);
        }

        // Scrub /StructTreeRoot /ActualText and /Alt matching redacted patterns or redacted MCIDs
        if (doc.Catalog?.GetRef("StructTreeRoot") is { ObjectNumber: > 0 } structRef &&
            doc.ResolveObject(structRef.ObjectNumber) is PdfDict structRoot &&
            structRoot.TryGet("K", out PdfObject? rawKids) && rawKids is not null)
        {
            var visited = new HashSet<int>();
            ScrubStructElements(doc, rawKids, redactedPatterns, redactedMcidsByPageObjId, objects, visited, depth: 0);
        }
    }

    private static void ScrubOutlineTree(
        PdfReaderDocument doc,
        int objNum,
        HashSet<string> patterns,
        SortedDictionary<int, byte[]> objects,
        HashSet<int> visited)
    {
        if (objNum <= 0 || !visited.Add(objNum)) return;
        if (doc.ResolveObject(objNum) is not PdfDict dict) return;

        if (TryScrubDictStrings(dict, patterns, ["Title"], out PdfDict scrubbed))
            objects[objNum] = PdfObjectSerializer.SerializeObjectBytes(scrubbed);

        if (dict.GetRef("First") is { } firstRef) ScrubOutlineTree(doc, firstRef.ObjectNumber, patterns, objects, visited);
        if (dict.GetRef("Next") is { } nextRef) ScrubOutlineTree(doc, nextRef.ObjectNumber, patterns, objects, visited);
    }

    private static void ScrubStructElements(
        PdfReaderDocument doc,
        PdfObject raw,
        HashSet<string> patterns,
        Dictionary<int, HashSet<int>> redactedMcidsByPageObjId,
        SortedDictionary<int, byte[]> objects,
        HashSet<int> visited,
        int depth)
    {
        if (depth > 16) return;
        if (raw is PdfIndirectRef rf)
        {
            if (rf.ObjectNumber <= 0 || !visited.Add(rf.ObjectNumber)) return;
            if (doc.ResolveObject(rf.ObjectNumber) is not PdfDict elemDict) return;

            bool elemChanged = false;
            var entries = new Dictionary<string, PdfObject>(elemDict.Entries, StringComparer.Ordinal);
            int? elemPgObjId = elemDict.GetRef("Pg")?.ObjectNumber;
            if (elemDict.TryGet("K", out PdfObject? kVal) &&
                kVal is not null &&
                ReferencesRedactedMcid(doc, kVal, elemPgObjId, redactedMcidsByPageObjId))
            {
                if (entries.Remove("ActualText")) elemChanged = true;
                if (entries.Remove("Alt")) elemChanged = true;
                if (entries.Remove("E")) elemChanged = true;
            }

            if (patterns.Count > 0 && TryScrubDictStrings(new PdfDict(entries), patterns, ["ActualText", "Alt", "E"], out PdfDict scrubbed))
            {
                objects[rf.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(scrubbed);
            }
            else if (elemChanged)
            {
                objects[rf.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(entries));
            }

            if (elemDict.TryGet("K", out PdfObject? nextK) && nextK is not null)
                ScrubStructElements(doc, nextK, patterns, redactedMcidsByPageObjId, objects, visited, depth + 1);
            return;
        }

        if (raw is PdfArray arr)
        {
            foreach (PdfObject item in arr.Items)
                ScrubStructElements(doc, item, patterns, redactedMcidsByPageObjId, objects, visited, depth + 1);
        }
    }

    private static bool ReferencesRedactedMcid(
        PdfReaderDocument doc,
        PdfObject kVal,
        int? elemPgObjId,
        Dictionary<int, HashSet<int>> redactedMcidsByPageObjId,
        int depth = 0)
    {
        if (depth > 8 || redactedMcidsByPageObjId.Count == 0)
            return false;

        if (kVal is PdfNumber kNum && kNum.IsInteger)
        {
            return elemPgObjId.HasValue &&
                   redactedMcidsByPageObjId.TryGetValue(elemPgObjId.Value, out HashSet<int>? mcids) &&
                   mcids.Contains((int)kNum.AsLong);
        }

        if (kVal is PdfDict kDict && string.Equals(kDict.GetName("Type"), "MCR", StringComparison.Ordinal))
        {
            int? mcid = kDict.GetInt("MCID");
            int? pgObjId = kDict.GetRef("Pg")?.ObjectNumber ?? elemPgObjId;
            return mcid.HasValue && pgObjId.HasValue &&
                   redactedMcidsByPageObjId.TryGetValue(pgObjId.Value, out HashSet<int>? mcids) &&
                   mcids.Contains(mcid.Value);
        }

        if (kVal is PdfIndirectRef kRef && kRef.ObjectNumber > 0 &&
            doc.ResolveObject(kRef.ObjectNumber) is PdfDict resolvedDict &&
            string.Equals(resolvedDict.GetName("Type"), "MCR", StringComparison.Ordinal))
        {
            return ReferencesRedactedMcid(doc, resolvedDict, elemPgObjId, redactedMcidsByPageObjId, depth + 1);
        }

        if (kVal is PdfArray arr)
        {
            foreach (PdfObject item in arr.Items)
            {
                if (ReferencesRedactedMcid(doc, item, elemPgObjId, redactedMcidsByPageObjId, depth + 1))
                    return true;
            }
        }

        return false;
    }

    private static bool TryScrubXmpBytes(byte[] rawUtf8, HashSet<string> patterns, out byte[] scrubbedBytes)
    {
        scrubbedBytes = rawUtf8;
        if (patterns.Count == 0 || rawUtf8.Length == 0)
            return false;

        string xml = Encoding.UTF8.GetString(rawUtf8);

        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersFromEntities = 1024, MaxCharactersInDocument = OoxmlXmlSecurity.DefaultMaxCharactersInDocument };
            using var sr = new StringReader(xml);
            using var xr = XmlReader.Create(sr, settings);
            XDocument xDoc = XDocument.Load(xr, LoadOptions.PreserveWhitespace);

            bool changed = false;
            foreach (XText textNode in xDoc.DescendantNodes().OfType<XText>())
            {
                string updated = ScrubStringWithPatterns(textNode.Value, patterns);
                if (!string.Equals(updated, textNode.Value, StringComparison.Ordinal))
                {
                    textNode.Value = updated;
                    changed = true;
                }
            }
            foreach (XElement el in xDoc.Descendants())
            {
                foreach (XAttribute attr in el.Attributes())
                {
                    if (attr.IsNamespaceDeclaration) continue;
                    string updated = ScrubStringWithPatterns(attr.Value, patterns);
                    if (!string.Equals(updated, attr.Value, StringComparison.Ordinal))
                    {
                        attr.Value = updated;
                        changed = true;
                    }
                }
            }

            if (!changed)
                return false;

            using var ms = new MemoryStream(rawUtf8.Length);
            var writerSettings = new XmlWriterSettings { OmitXmlDeclaration = xDoc.Declaration is null, Encoding = new UTF8Encoding(false) };
            using (var xw = XmlWriter.Create(ms, writerSettings))
            {
                xDoc.Save(xw);
            }
            scrubbedBytes = ms.ToArray();
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static string ScrubStringWithPatterns(string value, HashSet<string> patterns)
    {
        string result = value;
        foreach (string pat in patterns)
        {
            if (pat.Length >= 2 && result.Contains(pat, StringComparison.OrdinalIgnoreCase))
                result = result.Replace(pat, string.Empty, StringComparison.OrdinalIgnoreCase);
        }
        return result;
    }

    private static bool TryScrubDictStrings(
        PdfDict dict,
        HashSet<string> patterns,
        string[] keys,
        out PdfDict updated)
    {
        bool changed = false;
        Dictionary<string, PdfObject>? entries = null;
        foreach (string key in keys)
        {
            if (!dict.TryGet(key, out PdfObject? raw) || raw is not PdfString ps) continue;
            string text = ps.ToDecodedText();
            string scrubbed = text;
            foreach (string pat in patterns)
            {
                if (pat.Length >= 2 && scrubbed.Contains(pat, StringComparison.OrdinalIgnoreCase))
                    scrubbed = scrubbed.Replace(pat, string.Empty, StringComparison.OrdinalIgnoreCase);
            }
            if (!string.Equals(scrubbed, text, StringComparison.Ordinal))
            {
                entries ??= new Dictionary<string, PdfObject>(dict.Entries, StringComparer.Ordinal);
                entries[key] = PdfObjectSerializer.CreatePdfTextString(scrubbed);
                changed = true;
            }
        }
        updated = entries is not null ? new PdfDict(entries) : dict;
        return changed;
    }

    private static void AppendRedactedBytesSummary(List<byte> removedBytes, PdfFontDecoder font, StringBuilder target)
    {
        if (removedBytes.Count == 0) return;
        byte[] raw = [.. removedBytes];
        int i = 0;
        while (i < raw.Length)
        {
            int len = Math.Max(1, font.MatchCodeLength(raw, i));
            if (i + len > raw.Length) len = raw.Length - i;
            int code = 0;
            for (int b = 0; b < len; b++)
                code = (code << 8) | raw[i + b];
            (string decoded, _) = font.DecodeSingleCode(code, len);
            target.Append(decoded);
            i += len;
        }
    }
}
