using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf;

internal static partial class PdfTextRedactor
{
    private static bool TryRedactFormXObject(
        PdfReaderDocument doc,
        PdfReaderPage page,
        string xObjName,
        PdfDict xObjects,
        PdfDict parentResources,
        Matrix2D ctm,
        List<DisplayRect> displayRects,
        SortedDictionary<int, byte[]> objects,
        HashSet<int> replacedObjectCandidates,
        HashSet<string> redactedPatterns,
        HashSet<int> pageRedactedMcids,
        ref int nextId,
        int depth,
        bool stripTextOnly,
        out int newFormId)
    {
        newFormId = 0;
        if (!xObjects.TryGet(xObjName, out PdfObject? rawObj)) return false;
        if (doc.Resolve(rawObj) is not PdfStream xStream) return false;
        if (!string.Equals(xStream.Dict.GetName("Subtype"), "Form", StringComparison.Ordinal)) return false;

        Matrix2D formMat = Matrix2D.Identity;
        if (xStream.Dict.GetArray("Matrix") is { Count: >= 6 } ma)
        {
            formMat = new Matrix2D(
                Num(ma.Items, 0), Num(ma.Items, 1), Num(ma.Items, 2),
                Num(ma.Items, 3), Num(ma.Items, 4), Num(ma.Items, 5));
        }

        PdfDict formRes = doc.ResolveDict(xStream.Dict.TryGet("Resources", out PdfObject? fr) ? fr : null) ?? parentResources;
        byte[] formBytes = doc.GetStreamBytes(xStream);
        var childRemapped = new Dictionary<string, int>(StringComparer.Ordinal);
        var childRemovedXObjects = new HashSet<string>(StringComparer.Ordinal);
        var childRemappedProps = new Dictionary<string, int>(StringComparer.Ordinal);
        var childRemovedProps = new HashSet<string>(StringComparer.Ordinal);

        byte[] strippedFormBytes = StripContentStream(
            doc, page, formBytes, formRes, Matrix2D.Multiply(formMat, ctm),
            displayRects, objects, replacedObjectCandidates, childRemapped, childRemovedXObjects,
            childRemappedProps, childRemovedProps, redactedPatterns, pageRedactedMcids, ref nextId,
            depth + 1, stripTextOnly, out bool formModified);

        if (!formModified && childRemapped.Count == 0 && childRemovedXObjects.Count == 0 && childRemappedProps.Count == 0)
            return false;

        if (rawObj is PdfIndirectRef origRef && origRef.ObjectNumber > 0)
            replacedObjectCandidates.Add(origRef.ObjectNumber);

        var newDictEntries = new Dictionary<string, PdfObject>(xStream.Dict.Entries, StringComparer.Ordinal);
        if (childRemapped.Count > 0 || childRemovedXObjects.Count > 0 || childRemappedProps.Count > 0 || childRemovedProps.Count > 0)
        {
            var resEntries = new Dictionary<string, PdfObject>(formRes.Entries, StringComparer.Ordinal);
            if (childRemapped.Count > 0 || childRemovedXObjects.Count > 0)
            {
                var nestedXo = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
                if (resEntries.TryGetValue("XObject", out PdfObject? rawNested) && doc.ResolveDict(rawNested) is { } existNested)
                {
                    foreach (KeyValuePair<string, PdfObject> kvp in existNested.Entries)
                    {
                        if (childRemovedXObjects.Contains(kvp.Key) && !StreamReferencesXObject(strippedFormBytes, kvp.Key))
                        {
                            if (kvp.Value is PdfIndirectRef imgRef && imgRef.ObjectNumber > 0)
                                replacedObjectCandidates.Add(imgRef.ObjectNumber);
                            continue;
                        }
                        nestedXo[kvp.Key] = kvp.Value;
                    }
                }
                foreach (KeyValuePair<string, int> kvp in childRemapped)
                    nestedXo[kvp.Key] = new PdfIndirectRef(kvp.Value);

                if (nestedXo.Count == 0)
                    resEntries.Remove("XObject");
                else
                    resEntries["XObject"] = new PdfDict(nestedXo);
            }

            ApplyRemappedProperties(doc, resEntries, strippedFormBytes, childRemappedProps, childRemovedProps, replacedObjectCandidates);
            newDictEntries["Resources"] = new PdfDict(resEntries);
        }

        byte[] compressed = PdfWriterEngine.CompressZlib(strippedFormBytes);
        newDictEntries["Filter"] = new PdfName("FlateDecode");
        newDictEntries.Remove("DecodeParms");
        newDictEntries["Length"] = new PdfNumber(compressed.Length, IsInteger: true);

        newFormId = nextId++;
        objects[newFormId] = PdfObjectSerializer.SerializeStream(new PdfDict(newDictEntries), compressed);
        return true;
    }

    private static bool TryRedactSingleString(
        PdfString pdfStr,
        PdfFontDecoder font,
        GraphicsState state,
        ref Matrix2D tm,
        PdfReaderPage page,
        List<DisplayRect> displayRects,
        HashSet<string> redactedPatterns,
        out string replacement)
    {
        var tjItems = new List<string>();
        var removedTextAcc = new StringBuilder();
        bool anyStripped = ProcessStringSegment(pdfStr, font, state, ref tm, page, displayRects, tjItems, removedTextAcc, redactedPatterns);
        FlushRedactedPattern(removedTextAcc, redactedPatterns);
        if (!anyStripped)
        {
            replacement = string.Empty;
            return false;
        }

        replacement = BuildTjReplacement(tjItems);
        return true;
    }

    private static bool TryRedactTjArray(
        PdfArray arr,
        PdfFontDecoder font,
        GraphicsState state,
        ref Matrix2D tm,
        PdfReaderPage page,
        List<DisplayRect> displayRects,
        HashSet<string> redactedPatterns,
        out string replacement)
    {
        var tjItems = new List<string>(arr.Count * 2);
        var removedTextAcc = new StringBuilder();
        bool anyStripped = false;

        foreach (PdfObject item in arr.Items)
        {
            if (item is PdfString str)
            {
                if (ProcessStringSegment(str, font, state, ref tm, page, displayRects, tjItems, removedTextAcc, redactedPatterns))
                    anyStripped = true;
            }
            else if (item is PdfNumber adj)
            {
                double dx = -(adj.Value / 1000.0) * state.FontSize * state.HorizontalScale;
                tm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, dx, 0), tm);
                tjItems.Add(PdfWriterEngine.FormatNum(adj.Value));
                if (removedTextAcc.Length > 0 && adj.Value <= -180.0 && removedTextAcc[^1] != ' ')
                    removedTextAcc.Append(' ');
            }
        }

        FlushRedactedPattern(removedTextAcc, redactedPatterns);

        if (!anyStripped)
        {
            replacement = string.Empty;
            return false;
        }

        replacement = BuildTjReplacement(tjItems);
        return true;
    }

    private static bool ProcessStringSegment(
        PdfString pdfStr,
        PdfFontDecoder font,
        GraphicsState state,
        ref Matrix2D tm,
        PdfReaderPage page,
        List<DisplayRect> displayRects,
        List<string> tjItems,
        StringBuilder removedTextAcc,
        HashSet<string> redactedPatterns)
    {
        byte[] raw = pdfStr.RawBytes;
        if (raw.Length == 0) return false;

        bool use2Byte = font.UsesTwoByteCodes;
        bool anyStripped = false;
        var keptBuffer = new List<byte>(raw.Length);
        var removedBuffer = new List<byte>();
        double pendingSkipPt = 0.0;
        double denom = Math.Max(0.0001, state.FontSize * state.HorizontalScale);

        int idx = 0;
        while (idx < raw.Length)
        {
            int byteLen = Math.Max(1, font.MatchCodeLength(raw, idx));
            if (idx + byteLen > raw.Length) byteLen = raw.Length - idx;
            int code = 0;
            for (int b = 0; b < byteLen; b++)
                code = (code << 8) | raw[idx + b];

            (string decoded, double widthEm) = font.DecodeSingleCode(code, byteLen);
            double charAdvPt = ((widthEm / 1000.0) * state.FontSize + state.CharSpacing) * state.HorizontalScale;
            if (decoded == " ")
                charAdvPt += state.WordSpacing * state.HorizontalScale;

            DisplayRect glyphBox = ComputeGlyphDisplayRect(page, tm, state, charAdvPt);
            bool occluded = IsOccludedByAnyRedaction(glyphBox, displayRects);

            if (occluded)
            {
                anyStripped = true;
                for (int b = 0; b < byteLen; b++) removedBuffer.Add(raw[idx + b]);
                if (keptBuffer.Count > 0)
                {
                    tjItems.Add(FormatPdfStringBytes(keptBuffer.ToArray(), pdfStr.IsHex || use2Byte || byteLen > 1));
                    keptBuffer.Clear();
                }
                pendingSkipPt += charAdvPt;
            }
            else
            {
                if (removedBuffer.Count > 0)
                {
                    AppendRedactedBytesSummary(removedBuffer, font, removedTextAcc);
                    removedBuffer.Clear();
                }
                FlushRedactedPattern(removedTextAcc, redactedPatterns);
                if (Math.Abs(pendingSkipPt) > 0.0005)
                {
                    double tjNum = -(pendingSkipPt / denom) * 1000.0;
                    tjItems.Add(PdfWriterEngine.FormatNum(tjNum));
                    pendingSkipPt = 0.0;
                }

                for (int b = 0; b < byteLen; b++) keptBuffer.Add(raw[idx + b]);
            }

            tm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, charAdvPt, 0), tm);
            idx += byteLen;
        }

        if (removedBuffer.Count > 0)
            AppendRedactedBytesSummary(removedBuffer, font, removedTextAcc);

        if (keptBuffer.Count > 0)
        {
            tjItems.Add(FormatPdfStringBytes(keptBuffer.ToArray(), pdfStr.IsHex || use2Byte));
        }

        if (Math.Abs(pendingSkipPt) > 0.0005)
        {
            double tjNum = -(pendingSkipPt / denom) * 1000.0;
            tjItems.Add(PdfWriterEngine.FormatNum(tjNum));
        }

        return anyStripped;
    }

    private static void FlushRedactedPattern(StringBuilder acc, HashSet<string> redactedPatterns)
    {
        if (acc.Length == 0) return;
        string text = acc.ToString().Trim();
        acc.Clear();
        if (text.Length >= 2)
            redactedPatterns.Add(text);
    }

    private static DisplayRect ComputeGlyphDisplayRect(PdfReaderPage page, Matrix2D tm, GraphicsState state, double charAdvPt)
    {
        Matrix2D trm = Matrix2D.Multiply(tm, state.Ctm);
        double scaleY = double.Hypot(trm.C, trm.D);
        double effFontSize = Math.Max(1.0, state.FontSize * (scaleY > 0.001 ? scaleY : 1.0));
        double w = Math.Max(0.5, charAdvPt);

        (double px0, double py0) = trm.TransformPoint(0.0, state.TextRise);
        (double px1, double py1) = trm.TransformPoint(w, state.TextRise + state.FontSize * 0.85);
        (double px2, double py2) = trm.TransformPoint(0.0, state.TextRise + state.FontSize * 0.85);
        (double px3, double py3) = trm.TransformPoint(w, state.TextRise);

        (double dx0, double dy0) = PdfOverlaySupport.PdfPointToDisplayTopDown(page, px0, py0);
        (double dx1, double dy1) = PdfOverlaySupport.PdfPointToDisplayTopDown(page, px1, py1);
        (double dx2, double dy2) = PdfOverlaySupport.PdfPointToDisplayTopDown(page, px2, py2);
        (double dx3, double dy3) = PdfOverlaySupport.PdfPointToDisplayTopDown(page, px3, py3);

        double left = Math.Min(Math.Min(dx0, dx1), Math.Min(dx2, dx3));
        double right = Math.Max(Math.Max(dx0, dx1), Math.Max(dx2, dx3));
        double top = Math.Min(Math.Min(dy0, dy1), Math.Min(dy2, dy3));
        double bottom = Math.Max(Math.Max(dy0, dy1), Math.Max(dy2, dy3));
        if (bottom - top < effFontSize * 0.4) top = bottom - effFontSize * 0.85;
        return new DisplayRect(left, top, right, bottom);
    }

    private static bool IsOccludedByAnyRedaction(DisplayRect glyph, List<DisplayRect> redactions)
    {
        double gw = Math.Max(0.5, glyph.Right - glyph.Left);
        double gh = Math.Max(0.5, glyph.Bottom - glyph.Top);
        double cx = (glyph.Left + glyph.Right) * 0.5;
        double cy = (glyph.Top + glyph.Bottom) * 0.5;

        for (int i = 0; i < redactions.Count; i++)
        {
            DisplayRect r = redactions[i];
            double il = Math.Max(glyph.Left, r.Left);
            double it = Math.Max(glyph.Top, r.Top);
            double ir = Math.Min(glyph.Right, r.Right);
            double ib = Math.Min(glyph.Bottom, r.Bottom);
            if (ir <= il || ib <= it) continue;

            if (cx >= r.Left && cx <= r.Right && cy >= r.Top && cy <= r.Bottom)
                return true;

            if ((ir - il) / gw >= 0.35 && (ib - it) / gh >= 0.35)
                return true;
        }

        return false;
    }

    private static string BuildTjReplacement(List<string> tjItems)
    {
        if (tjItems.Count == 0)
            return "[ 0 ] TJ";

        var sb = new StringBuilder(tjItems.Count * 12 + 8);
        sb.Append('[');
        for (int i = 0; i < tjItems.Count; i++)
        {
            sb.Append(' ').Append(tjItems[i]);
        }
        sb.Append(" ] TJ");
        return sb.ToString();
    }

    private static string FormatPdfStringBytes(byte[] bytes, bool preferHex)
    {
        if (preferHex || PdfObjectSerializer.NeedsHexEncoding(bytes))
            return "<" + Convert.ToHexString(bytes) + ">";
        return "(" + PdfWriterEngine.EscapePdfLiteral(Encoding.Latin1.GetString(bytes)) + ")";
    }

    private static byte[] ApplySplices(byte[] original, List<StreamSplice> splices)
    {
        if (splices.Count > 1)
        {
            splices.Sort(static (a, b) =>
            {
                int cmp = a.Start.CompareTo(b.Start);
                return cmp != 0 ? cmp : a.End.CompareTo(b.End);
            });
        }

        using var ms = new MemoryStream(original.Length + splices.Count * 32);
        int cursor = 0;
        for (int i = 0; i < splices.Count; i++)
        {
            StreamSplice s = splices[i];
            int start = Math.Clamp(s.Start, 0, original.Length);
            int end = Math.Clamp(s.End, start, original.Length);
            if (start < cursor)
            {
                // Skip fully overlapped or already-consumed spans so earlier splices (e.g. BDC /ActualText strip) stay intact.
                continue;
            }
            if (start > cursor)
                ms.Write(original, cursor, start - cursor);
            byte[] repBytes = Encoding.Latin1.GetBytes(s.Replacement);
            ms.Write(repBytes, 0, repBytes.Length);
            cursor = end;
        }

        if (cursor < original.Length)
            ms.Write(original, cursor, original.Length - cursor);

        return ms.ToArray();
    }

    private static string RenderRedactionOverlayContent(
        PdfReaderPage page,
        List<PdfRedactionBox> boxes,
        PdfRedactionOptions opts,
        PdfFontFamilyRegistry fontRegistry,
        bool hasDefaultCustomFont)
    {
        double pageW = Math.Max(1.0, page.WidthPt);
        double pageH = Math.Max(1.0, page.HeightPt);
        double pad = opts.VisualPaddingPt;
        var sb = new StringBuilder(boxes.Count * 160);

        foreach (PdfRedactionBox box in boxes)
        {
            double boxX = box.NormalizedLeft * pageW;
            double boxTop = box.NormalizedTop * pageH;
            double boxW = Math.Max(0.5, box.NormalizedWidth * pageW);
            double boxH = Math.Max(0.5, box.NormalizedHeight * pageH);
            double boxY = pageH - boxTop - boxH;

            double coverL = Math.Max(0.0, boxX - pad);
            double coverB = Math.Max(0.0, boxY - pad);
            double coverR = Math.Min(pageW, boxX + boxW + pad);
            double coverT = Math.Min(pageH, boxY + boxH + pad);
            double coverW = Math.Max(0.5, coverR - coverL);
            double coverH = Math.Max(0.5, coverT - coverB);

            if (opts.DrawOpaqueBox)
            {
                string fillHex = DocumentColor.NormalizeHex(box.FillColorHex, "000000");
                sb.Append(CultureInfo.InvariantCulture,
                    $"/MorionRedaction BMC\nq {PdfWriterEngine.FormatColorOp(fillHex, stroke: false)} {PdfWriterEngine.FormatNum(coverL)} {PdfWriterEngine.FormatNum(coverB)} {PdfWriterEngine.FormatNum(coverW)} {PdfWriterEngine.FormatNum(coverH)} re f Q\nEMC\n");
            }

            if (string.IsNullOrWhiteSpace(box.OverlayText))
                continue;

            string label = box.OverlayText.Trim();
            string? family = hasDefaultCustomFont ? PdfOverlaySupport.DefaultCustomFamilyKey : opts.CustomFontFamily;
            double fontSize = Math.Min(box.OverlayFontSizePt, Math.Max(4.0, coverH * 0.72));
            double textW = fontRegistry.MeasureStyledTextWidthPt(label, fontSize, family, bold: true, italic: false, monospace: false);
            if (textW > coverW * 0.92 && textW > 0.1)
            {
                fontSize = Math.Max(4.0, fontSize * ((coverW * 0.92) / textW));
                textW = fontRegistry.MeasureStyledTextWidthPt(label, fontSize, family, bold: true, italic: false, monospace: false);
            }

            double drawX = coverL + Math.Max(0.0, (coverW - textW) * 0.5);
            double baselineY = coverB + Math.Max(0.0, (coverH - fontSize * 0.72) * 0.5);
            string textHex = DocumentColor.NormalizeHex(box.OverlayTextColorHex, "FFFFFF");

            sb.Append(CultureInfo.InvariantCulture,
                $"q {PdfWriterEngine.FormatNum(coverL)} {PdfWriterEngine.FormatNum(coverB)} {PdfWriterEngine.FormatNum(coverW)} {PdfWriterEngine.FormatNum(coverH)} re W n {PdfWriterEngine.FormatColorOp(textHex, stroke: false)}\nBT 1 0 0 1 {PdfWriterEngine.FormatNum(drawX)} {PdfWriterEngine.FormatNum(baselineY)} Tm\n");
            fontRegistry.AppendStyledTextOperators(sb, label, fontSize, family, bold: true, italic: false, monospace: false);
            sb.Append("ET Q\n");
        }

        return sb.ToString();
    }

    private static void CollectPageContentObjectIds(PdfReaderDocument doc, PdfDict pageDict, HashSet<int> target)
    {
        if (!pageDict.TryGet("Contents", out PdfObject? rawContents)) return;
        if (rawContents is PdfIndirectRef contentRef && contentRef.ObjectNumber > 0)
        {
            target.Add(contentRef.ObjectNumber);
            if (doc.ResolveObject(contentRef.ObjectNumber) is PdfArray indirectArr)
            {
                foreach (PdfObject item in indirectArr.Items)
                    if (item is PdfIndirectRef itemRef && itemRef.ObjectNumber > 0) target.Add(itemRef.ObjectNumber);
            }
        }
        else if (rawContents is PdfArray inlineArr)
        {
            foreach (PdfObject item in inlineArr.Items)
                if (item is PdfIndirectRef itemRef && itemRef.ObjectNumber > 0) target.Add(itemRef.ObjectNumber);
        }
    }

    private static void PruneUnreferencedReplacedStreams(
        PdfReaderDocument doc,
        Dictionary<int, PdfDict> finalRedactedPageDicts,
        HashSet<int> replacedCandidates,
        SortedDictionary<int, byte[]> objects)
    {
        if (replacedCandidates.Count == 0) return;

        var stillReferenced = new HashSet<int>();
        for (int p = 1; p <= doc.PageCount; p++)
        {
            if (finalRedactedPageDicts.TryGetValue(p, out PdfDict? updated))
            {
                CollectDirectIndirectRefs(doc, updated, stillReferenced, depth: 0);
            }
            else
            {
                PdfReaderPage untouched = doc.GetPage(p);
                CollectDirectIndirectRefs(doc, untouched.PageDict, stillReferenced, depth: 0);
                CollectDirectIndirectRefs(doc, untouched.EffectiveResources, stillReferenced, depth: 0);
            }
        }

        foreach (int candidateId in replacedCandidates)
        {
            if (!stillReferenced.Contains(candidateId))
                objects.Remove(candidateId);
        }
    }

    private static void CollectDirectIndirectRefs(PdfReaderDocument doc, PdfObject obj, HashSet<int> refs, int depth)
    {
        if (depth > 12) return;
        switch (obj)
        {
            case PdfIndirectRef r when r.ObjectNumber > 0:
                if (refs.Add(r.ObjectNumber) && depth < 6)
                {
                    PdfObject? resolved = doc.ResolveObject(r.ObjectNumber);
                    if (resolved is PdfArray or PdfDict)
                        CollectDirectIndirectRefs(doc, resolved, refs, depth + 1);
                }
                break;
            case PdfArray arr:
                for (int i = 0; i < arr.Count; i++) CollectDirectIndirectRefs(doc, arr[i], refs, depth + 1);
                break;
            case PdfDict dict:
                foreach (KeyValuePair<string, PdfObject> kvp in dict.Entries)
                {
                    if (kvp.Key == "Parent") continue;
                    CollectDirectIndirectRefs(doc, kvp.Value, refs, depth + 1);
                }
                break;
        }
    }

    private static byte[] ReadMergedPageContentBytes(PdfReaderDocument doc, PdfDict pageDict)
    {
        if (!pageDict.TryGet("Contents", out PdfObject? rawContents)) return [];
        PdfObject? resolved = doc.Resolve(rawContents);
        if (resolved is PdfStream single) return doc.GetStreamBytes(single);

        if (resolved is PdfArray arr)
        {
            var chunks = new List<byte[]>(arr.Count);
            int total = 0;
            foreach (PdfObject item in arr.Items)
            {
                if (doc.Resolve(item) is PdfStream part)
                {
                    byte[] decoded = doc.GetStreamBytes(part);
                    if (decoded.Length > 0) { chunks.Add(decoded); total += decoded.Length + 1; }
                }
            }
            if (total == 0) return [];
            byte[] merged = new byte[total];
            int offset = 0;
            foreach (byte[] chunk in chunks)
            {
                Buffer.BlockCopy(chunk, 0, merged, offset, chunk.Length);
                offset += chunk.Length;
                merged[offset++] = (byte)'\n';
            }
            return merged;
        }

        return [];
    }

    private static Dictionary<string, PdfFontDecoder> LoadFonts(PdfReaderDocument doc, PdfDict resources) =>
        doc.GetResourceFonts(resources);

    private static PdfFontDecoder ResolveFont(Dictionary<string, PdfFontDecoder> fonts, string fontKey) =>
        fonts.TryGetValue(fontKey, out PdfFontDecoder? f) ? f : PdfFontDecoder.Default;

    private static double Num(List<TrackedOperand> list, int index) =>
        index >= 0 && index < list.Count && list[index].Obj is PdfNumber n ? n.Value : 0.0;

    private static double Num(IReadOnlyList<PdfObject> list, int index) =>
        index >= 0 && index < list.Count && list[index] is PdfNumber n ? n.Value : 0.0;
}
