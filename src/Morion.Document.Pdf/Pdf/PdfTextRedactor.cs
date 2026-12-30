using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure-managed true content-stripping PDF 1.4–2.0 redaction engine. Physically removes occluded glyph payloads
/// from <c>Tj</c>, <c>TJ</c>, <c>'</c>, and <c>"</c> text-showing operators in page content streams and nested Form
/// XObjects while preserving unredacted text, vectors, images, <c>/Rotate</c>, <c>CropBox</c>, <c>/Type /XRef</c>,
/// <c>/Type /ObjStm</c>, and <c>/AcroForm</c> fields, then paints opaque redaction boxes and optional overlay text.
/// </summary>
internal static partial class PdfTextRedactor
{
    private const int MaxFormXObjectDepth = 8;

    private readonly record struct Matrix2D(double A, double B, double C, double D, double E, double F)
    {
        public static Matrix2D Identity => new(1, 0, 0, 1, 0, 0);

        public static Matrix2D Multiply(Matrix2D m1, Matrix2D m2) => new(
            m1.A * m2.A + m1.B * m2.C,
            m1.A * m2.B + m1.B * m2.D,
            m1.C * m2.A + m1.D * m2.C,
            m1.C * m2.B + m1.D * m2.D,
            m1.E * m2.A + m1.F * m2.C + m2.E,
            m1.E * m2.B + m1.F * m2.D + m2.F);

        public (double X, double Y) TransformPoint(double x, double y) =>
            (A * x + C * y + E, B * x + D * y + F);
    }

    private struct GraphicsState
    {
        public Matrix2D Ctm;
        public string FontKey;
        public double FontSize;
        public double CharSpacing;
        public double WordSpacing;
        public double HorizontalScale;
        public double Leading;
        public double TextRise;

        public static GraphicsState CreateDefault() => new()
        {
            Ctm = Matrix2D.Identity,
            FontKey = string.Empty,
            FontSize = 12.0,
            CharSpacing = 0.0,
            WordSpacing = 0.0,
            HorizontalScale = 1.0,
            Leading = 0.0,
            TextRise = 0.0
        };
    }

    private readonly record struct DisplayRect(double Left, double Top, double Right, double Bottom);

    private readonly record struct StreamSplice(int Start, int End, string Replacement);

    private readonly record struct TrackedOperand(PdfObject Obj, int Start, int End);

    public static byte[] Apply(
        byte[] pdfBytes,
        IReadOnlyList<PdfRedactionBox> redactions,
        PdfRedactionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(redactions);
        if (pdfBytes.Length == 0)
            throw new ArgumentException("Source PDF byte array cannot be empty.", nameof(pdfBytes));

        PdfRedactionOptions opts = options ?? new PdfRedactionOptions();
        ValidateOptions(opts);

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, opts.ReadOptions);
        if (doc.PageCount == 0)
            throw new InvalidDataException("Source PDF contains zero pages.");

        ValidateRedactions(redactions, doc.PageCount);

        if (redactions.Count == 0)
            return (byte[])pdfBytes.Clone();

        var boxesByPage = new SortedDictionary<int, List<PdfRedactionBox>>();
        foreach (PdfRedactionBox box in redactions)
        {
            if (!boxesByPage.TryGetValue(box.PageNumber, out List<PdfRedactionBox>? list))
            {
                list = [];
                boxesByPage[box.PageNumber] = list;
            }
            list.Add(box);
        }

        PdfFontFamilyRegistry fontRegistry = PdfOverlaySupport.CreateFontRegistry(
            opts.AutoDiscoverSystemCjkFont,
            opts.FallbackCjkFontBytes,
            opts.FallbackCjkFontPath,
            opts.FallbackCjkFontFaceIndex,
            opts.CustomFontFamily,
            opts.CustomFontBytes,
            opts.CustomFontPath,
            opts.CustomFontFaceIndex,
            out bool hasDefaultCustomFont);

        SortedDictionary<int, byte[]> objects = PdfOverlaySupport.CloneAllNonMetaObjects(doc, out int nextId);
        var renderedOverlays = new Dictionary<int, string>(boxesByPage.Count);
        bool usedF1 = false, usedF2 = false, usedF3 = false, usedF4 = false;

        foreach (KeyValuePair<int, List<PdfRedactionBox>> kvp in boxesByPage)
        {
            PdfReaderPage page = doc.GetPage(kvp.Key);
            string overlayOps = RenderRedactionOverlayContent(page, kvp.Value, opts, fontRegistry, hasDefaultCustomFont);
            renderedOverlays[kvp.Key] = overlayOps;

            if (!usedF1 && overlayOps.Contains("/F1 ", StringComparison.Ordinal)) usedF1 = true;
            if (!usedF2 && overlayOps.Contains("/F2 ", StringComparison.Ordinal)) usedF2 = true;
            if (!usedF3 && overlayOps.Contains("/F3 ", StringComparison.Ordinal)) usedF3 = true;
            if (!usedF4 && overlayOps.Contains("/F4 ", StringComparison.Ordinal)) usedF4 = true;
        }

        string? fontResDict = PdfOverlaySupport.EmitOverlayFontResources(
            fontRegistry, usedF1, usedF2, usedF3, usedF4, objects, ref nextId);

        var replacedObjectCandidates = new HashSet<int>();
        var finalPageDicts = new Dictionary<int, PdfDict>(doc.PageCount);
        var clearedFieldObjIds = new HashSet<int>();
        var redactedPatterns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var redactedMcidsByPageObjId = new Dictionary<int, HashSet<int>>();

        foreach (KeyValuePair<int, List<PdfRedactionBox>> kvp in boxesByPage)
        {
            PdfReaderPage page = doc.GetPage(kvp.Key);
            if (page.ObjectNumber <= 0)
                throw new InvalidDataException($"Page {kvp.Key} does not reference a valid indirect page object.");

            List<DisplayRect> displayRects = BuildDisplayRects(page, kvp.Value, opts.OverlapTolerancePt);
            var pageRedactedMcids = new HashSet<int>();
            PdfDict updatedPageDict = RedactPage(
                doc, page, displayRects, renderedOverlays[kvp.Key], fontResDict,
                objects, replacedObjectCandidates, clearedFieldObjIds, redactedPatterns, pageRedactedMcids, ref nextId);

            if (pageRedactedMcids.Count > 0)
                redactedMcidsByPageObjId[page.ObjectNumber] = pageRedactedMcids;

            finalPageDicts[page.PageNumber] = updatedPageDict;
            objects[page.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(updatedPageDict);
        }

        ScrubMetadataOutlinesAndStructTree(doc, objects, redactedPatterns, redactedMcidsByPageObjId);
        PruneUnreferencedReplacedStreams(doc, finalPageDicts, replacedObjectCandidates, objects);
        return PdfOverlaySupport.FinalizeFullRewrite(doc, objects, ref nextId, preserveClassicXref: true);
    }

    private static void ValidateOptions(PdfRedactionOptions opts)
    {
        if (!double.IsFinite(opts.OverlapTolerancePt) || opts.OverlapTolerancePt < 0.0)
            throw new ArgumentOutOfRangeException(nameof(opts), opts.OverlapTolerancePt, "OverlapTolerancePt must be finite and non-negative.");
        if (!double.IsFinite(opts.VisualPaddingPt) || opts.VisualPaddingPt < 0.0)
            throw new ArgumentOutOfRangeException(nameof(opts), opts.VisualPaddingPt, "VisualPaddingPt must be finite and non-negative.");
        if (opts.FallbackCjkFontFaceIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(opts), opts.FallbackCjkFontFaceIndex, "FallbackCjkFontFaceIndex cannot be negative.");
        if (opts.CustomFontFaceIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(opts), opts.CustomFontFaceIndex, "CustomFontFaceIndex cannot be negative.");
    }

    private static void ValidateRedactions(IReadOnlyList<PdfRedactionBox> redactions, int pageCount)
    {
        for (int i = 0; i < redactions.Count; i++)
        {
            PdfRedactionBox? box = redactions[i];
            if (box is null)
                throw new ArgumentException($"Redaction box at index {i} cannot be null.", nameof(redactions));

            if (box.PageNumber < 1 || box.PageNumber > pageCount)
            {
                throw new ArgumentOutOfRangeException(nameof(redactions), box.PageNumber,
                    string.Create(CultureInfo.InvariantCulture, $"Redaction box at index {i} targets page {box.PageNumber}, outside valid range 1..{pageCount}."));
            }

            if (!double.IsFinite(box.NormalizedLeft) || box.NormalizedLeft < 0.0 || box.NormalizedLeft > 1.0)
                throw new ArgumentOutOfRangeException(nameof(redactions), box.NormalizedLeft, "NormalizedLeft must be in [0, 1].");
            if (!double.IsFinite(box.NormalizedTop) || box.NormalizedTop < 0.0 || box.NormalizedTop > 1.0)
                throw new ArgumentOutOfRangeException(nameof(redactions), box.NormalizedTop, "NormalizedTop must be in [0, 1].");
            if (!double.IsFinite(box.NormalizedWidth) || box.NormalizedWidth <= 0.0 || box.NormalizedWidth > 1.0)
                throw new ArgumentOutOfRangeException(nameof(redactions), box.NormalizedWidth, "NormalizedWidth must be in (0, 1].");
            if (!double.IsFinite(box.NormalizedHeight) || box.NormalizedHeight <= 0.0 || box.NormalizedHeight > 1.0)
                throw new ArgumentOutOfRangeException(nameof(redactions), box.NormalizedHeight, "NormalizedHeight must be in (0, 1].");
            if (!double.IsFinite(box.OverlayFontSizePt) || box.OverlayFontSizePt <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(redactions), box.OverlayFontSizePt, "OverlayFontSizePt must be finite and positive.");

            _ = DocumentColor.NormalizeHex(box.FillColorHex, "000000");
            _ = DocumentColor.NormalizeHex(box.OverlayTextColorHex, "FFFFFF");
        }
    }

    private static List<DisplayRect> BuildDisplayRects(PdfReaderPage page, List<PdfRedactionBox> boxes, double tolPt)
    {
        double pageW = Math.Max(1.0, page.WidthPt);
        double pageH = Math.Max(1.0, page.HeightPt);
        var rects = new List<DisplayRect>(boxes.Count);
        foreach (PdfRedactionBox box in boxes)
        {
            double l = box.NormalizedLeft * pageW - tolPt;
            double t = box.NormalizedTop * pageH - tolPt;
            double r = (box.NormalizedLeft + box.NormalizedWidth) * pageW + tolPt;
            double b = (box.NormalizedTop + box.NormalizedHeight) * pageH + tolPt;
            rects.Add(new DisplayRect(l, t, r, b));
        }
        return rects;
    }

    internal static bool TryStripPageTextForPatches(
        PdfReaderDocument doc,
        PdfReaderPage page,
        IReadOnlyList<PdfTextPatch> patches,
        SortedDictionary<int, byte[]> targetObjects,
        ref int nextId,
        out byte[]? strippedContentBytes,
        out Dictionary<string, int> remappedFormXObjects,
        out HashSet<string> removedXObjectNames,
        out Dictionary<string, int> remappedProperties,
        out HashSet<string> removedPropertyNames)
    {
        strippedContentBytes = null;
        remappedFormXObjects = new Dictionary<string, int>(StringComparer.Ordinal);
        removedXObjectNames = new HashSet<string>(StringComparer.Ordinal);
        remappedProperties = new Dictionary<string, int>(StringComparer.Ordinal);
        removedPropertyNames = new HashSet<string>(StringComparer.Ordinal);

        double pageW = Math.Max(1.0, page.WidthPt);
        double pageH = Math.Max(1.0, page.HeightPt);
        var displayRects = new List<DisplayRect>(patches.Count);
        for (int i = 0; i < patches.Count; i++)
        {
            PdfTextPatch p = patches[i];
            if (!p.DrawBackgroundCover) continue;
            double l = p.NormalizedLeft * pageW;
            double t = p.NormalizedTop * pageH;
            double r = (p.NormalizedLeft + p.NormalizedWidth) * pageW;
            double b = (p.NormalizedTop + p.NormalizedHeight) * pageH;
            displayRects.Add(new DisplayRect(l, t, r, b));
        }

        if (displayRects.Count == 0)
            return false;

        byte[] origContentBytes = ReadMergedPageContentBytes(doc, page.PageDict);
        if (origContentBytes.Length == 0)
            return false;

        var ignoredCandidates = new HashSet<int>();
        var ignoredPatterns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ignoredMcids = new HashSet<int>();

        byte[] rewritten = StripContentStream(
            doc, page, origContentBytes, page.EffectiveResources, Matrix2D.Identity,
            displayRects, targetObjects, ignoredCandidates, remappedFormXObjects, removedXObjectNames,
            remappedProperties, removedPropertyNames, ignoredPatterns, ignoredMcids, ref nextId, depth: 0,
            stripTextOnly: true, out bool modified);

        if (!modified && remappedFormXObjects.Count == 0 && remappedProperties.Count == 0)
            return false;

        strippedContentBytes = rewritten;
        return true;
    }

    private static PdfDict RedactPage(
        PdfReaderDocument doc,
        PdfReaderPage page,
        List<DisplayRect> displayRects,
        string overlayContentOps,
        string? fontResDict,
        SortedDictionary<int, byte[]> objects,
        HashSet<int> replacedObjectCandidates,
        HashSet<int> clearedFieldObjIds,
        HashSet<string> redactedPatterns,
        HashSet<int> pageRedactedMcids,
        ref int nextId)
    {
        CollectPageContentObjectIds(doc, page.PageDict, replacedObjectCandidates);
        byte[] origContentBytes = ReadMergedPageContentBytes(doc, page.PageDict);

        var remappedFormXObjects = new Dictionary<string, int>(StringComparer.Ordinal);
        var removedXObjectNames = new HashSet<string>(StringComparer.Ordinal);
        var remappedProperties = new Dictionary<string, int>(StringComparer.Ordinal);
        var removedPropertyNames = new HashSet<string>(StringComparer.Ordinal);
        byte[] strippedContentBytes = StripContentStream(
            doc, page, origContentBytes, page.EffectiveResources, Matrix2D.Identity,
            displayRects, objects, replacedObjectCandidates, remappedFormXObjects, removedXObjectNames,
            remappedProperties, removedPropertyNames, redactedPatterns, pageRedactedMcids, ref nextId, depth: 0,
            stripTextOnly: false, out _);

        var pageEntries = new Dictionary<string, PdfObject>(page.PageDict.Entries, StringComparer.Ordinal);
        if (pageEntries.TryGetValue("Thumb", out PdfObject? rawThumb))
        {
            if (rawThumb is not null)
                CollectIndirectObjectIds(doc, rawThumb, replacedObjectCandidates, depth: 0);
            pageEntries.Remove("Thumb");
        }
        SanitizePageAnnotationsAndFields(doc, page, displayRects, pageEntries, objects, clearedFieldObjIds, replacedObjectCandidates);

        var resEntries = new Dictionary<string, PdfObject>(page.EffectiveResources.Entries, StringComparer.Ordinal);
        var xObjEntries = new Dictionary<string, PdfObject>(StringComparer.Ordinal);

        if (resEntries.TryGetValue("XObject", out PdfObject? rawXo) && doc.ResolveDict(rawXo) is { } existingXo)
        {
            foreach (KeyValuePair<string, PdfObject> entry in existingXo.Entries)
            {
                if (removedXObjectNames.Contains(entry.Key) && !StreamReferencesXObject(strippedContentBytes, entry.Key))
                {
                    if (entry.Value is PdfIndirectRef imgRef && imgRef.ObjectNumber > 0)
                        replacedObjectCandidates.Add(imgRef.ObjectNumber);
                    continue;
                }
                xObjEntries[entry.Key] = entry.Value;
            }
        }

        foreach (KeyValuePair<string, int> remapped in remappedFormXObjects)
            xObjEntries[remapped.Key] = new PdfIndirectRef(remapped.Value);

        ApplyRemappedProperties(doc, resEntries, strippedContentBytes, remappedProperties, removedPropertyNames, replacedObjectCandidates);

        int overlayFormId = PdfOverlaySupport.EmitPageOverlayFormXObject(
            page, overlayContentOps, fontResDict, extGStates: null, objects, ref nextId);
        string overlayName = PdfOverlaySupport.PickUniqueKey(xObjEntries, "MorionRedact");
        xObjEntries[overlayName] = new PdfIndirectRef(overlayFormId);

        resEntries["XObject"] = new PdfDict(xObjEntries);
        pageEntries["Resources"] = new PdfDict(resEntries);

        byte[] finalStreamBytes = CombineStrippedStreamWithOverlayInvoke(strippedContentBytes, overlayName);
        byte[] compressed = PdfWriterEngine.CompressZlib(finalStreamBytes);
        int newContentId = nextId++;
        objects[newContentId] = PdfWriterEngine.BuildStreamObject(
            string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {compressed.Length} >>"),
            compressed);
        pageEntries["Contents"] = new PdfIndirectRef(newContentId);

        return new PdfDict(pageEntries);
    }

    private static byte[] CombineStrippedStreamWithOverlayInvoke(byte[] strippedContentBytes, string overlayName)
    {
        string invoke = string.Create(CultureInfo.InvariantCulture, $"\nQ\nq /{overlayName} Do Q\n");
        if (strippedContentBytes.Length == 0)
            return Encoding.Latin1.GetBytes(string.Create(CultureInfo.InvariantCulture, $"q /{overlayName} Do Q\n"));

        byte[] prefix = "q\n"u8.ToArray();
        byte[] suffix = Encoding.Latin1.GetBytes(invoke);
        byte[] combined = new byte[prefix.Length + strippedContentBytes.Length + suffix.Length];
        Buffer.BlockCopy(prefix, 0, combined, 0, prefix.Length);
        Buffer.BlockCopy(strippedContentBytes, 0, combined, prefix.Length, strippedContentBytes.Length);
        Buffer.BlockCopy(suffix, 0, combined, prefix.Length + strippedContentBytes.Length, suffix.Length);
        return combined;
    }

    private static byte[] StripContentStream(
        PdfReaderDocument doc,
        PdfReaderPage page,
        byte[] streamBytes,
        PdfDict resources,
        Matrix2D initialCtm,
        List<DisplayRect> displayRects,
        SortedDictionary<int, byte[]> objects,
        HashSet<int> replacedObjectCandidates,
        Dictionary<string, int> remappedFormXObjects,
        HashSet<string> removedXObjectNames,
        Dictionary<string, int> remappedProperties,
        HashSet<string> removedPropertyNames,
        HashSet<string> redactedPatterns,
        HashSet<int> pageRedactedMcids,
        ref int nextId,
        int depth,
        bool stripTextOnly,
        out bool modified)
    {
        modified = false;
        if (depth > MaxFormXObjectDepth || streamBytes.Length == 0)
            return streamBytes;

        Dictionary<string, PdfFontDecoder> fonts = LoadFonts(doc, resources);
        PdfDict xObjects = doc.ResolveDict(resources.TryGet("XObject", out PdfObject? xo) ? xo : null) ?? PdfDict.Empty;
        PdfDict properties = doc.ResolveDict(resources.TryGet("Properties", out PdfObject? pr) ? pr : null) ?? PdfDict.Empty;

        var usedXObjectNames = new HashSet<string>(xObjects.Entries.Keys, StringComparer.Ordinal);
        foreach (string k in remappedFormXObjects.Keys) usedXObjectNames.Add(k);
        var usedPropertyNames = new HashSet<string>(properties.Entries.Keys, StringComparer.Ordinal);
        foreach (string k in remappedProperties.Keys) usedPropertyNames.Add(k);

        var stateStack = new Stack<GraphicsState>();
        var bdcStack = new Stack<BdcScope>();
        GraphicsState state = GraphicsState.CreateDefault();
        state.Ctm = initialCtm;

        Matrix2D tm = Matrix2D.Identity;
        Matrix2D tlm = Matrix2D.Identity;

        var operands = new List<TrackedOperand>(16);
        var splices = new List<StreamSplice>();
        var tok = new PdfTokenizer(streamBytes, 0);
        int prevTokEnd = 0;

        while (tok.ReadNextContentTokenWithSpan(out PdfObject? operand, out string? op, out int tokStart, out int tokEnd))
        {
            if (!stripTextOnly && tokStart > prevTokEnd)
                CheckAndStripInlineImagesInGap(streamBytes, prevTokEnd, tokStart, page, state.Ctm, displayRects, splices, ref modified);
            prevTokEnd = tokEnd;

            if (operand is not null)
            {
                operands.Add(new TrackedOperand(operand, tokStart, tokEnd));
                continue;
            }

            if (op is null) continue;
            switch (op)
            {
                case "BMC":
                    bdcStack.Push(new BdcScope());
                    break;
                case "BDC":
                {
                    PdfDict? propsDict = null;
                    string? propName = null;
                    int dStart = 0, dEnd = 0;
                    if (operands.Count >= 2)
                    {
                        if (operands[^1].Obj is PdfDict d)
                        {
                            propsDict = d;
                            dStart = operands[^1].Start;
                            dEnd = operands[^1].End;
                        }
                        else if (operands[^1].Obj is PdfName pn &&
                                 properties.TryGet(pn.Name, out PdfObject? rawProp) &&
                                 doc.ResolveDict(rawProp) is { } resolvedProp)
                        {
                            propsDict = resolvedProp;
                            propName = pn.Name;
                            dStart = operands[^1].Start;
                            dEnd = operands[^1].End;
                        }
                    }
                    int? mcid = propsDict?.GetInt("MCID");
                    bdcStack.Push(new BdcScope
                    {
                        DictStart = dStart,
                        DictEnd = dEnd,
                        PropsDict = propsDict,
                        PropName = propName,
                        HasActualText = propsDict is not null &&
                                        (propsDict.ContainsKey("ActualText") ||
                                         propsDict.ContainsKey("Alt") ||
                                         propsDict.ContainsKey("E")),
                        Mcid = mcid
                    });
                    break;
                }
                case "EMC":
                    if (bdcStack.Count > 0)
                    {
                        StripActualTextFromBdc(
                            bdcStack.Pop(), splices, objects, remappedProperties, removedPropertyNames,
                            usedPropertyNames, ref nextId, ref modified);
                    }
                    break;
                case "q":
                    stateStack.Push(state);
                    break;
                case "Q":
                    if (stateStack.Count > 0) state = stateStack.Pop();
                    break;
                case "cm":
                    if (operands.Count >= 6)
                    {
                        var m = new Matrix2D(
                            Num(operands, 0), Num(operands, 1), Num(operands, 2),
                            Num(operands, 3), Num(operands, 4), Num(operands, 5));
                        state.Ctm = Matrix2D.Multiply(m, state.Ctm);
                    }
                    break;
                case "BT":
                    tm = Matrix2D.Identity;
                    tlm = Matrix2D.Identity;
                    break;
                case "Tf":
                    if (operands.Count >= 2 && operands[0].Obj is PdfName fn)
                    {
                        state.FontKey = fn.Name;
                        state.FontSize = Math.Abs(Num(operands, 1));
                        if (state.FontSize <= 0.01) state.FontSize = 12.0;
                    }
                    break;
                case "Tc":
                    if (operands.Count >= 1) state.CharSpacing = Num(operands, 0);
                    break;
                case "Tw":
                    if (operands.Count >= 1) state.WordSpacing = Num(operands, 0);
                    break;
                case "Tz":
                    if (operands.Count >= 1) state.HorizontalScale = Math.Max(0.01, Num(operands, 0) / 100.0);
                    break;
                case "TL":
                    if (operands.Count >= 1) state.Leading = Num(operands, 0);
                    break;
                case "Ts":
                    if (operands.Count >= 1) state.TextRise = Num(operands, 0);
                    break;
                case "Tm":
                    if (operands.Count >= 6)
                    {
                        tm = new Matrix2D(
                            Num(operands, 0), Num(operands, 1), Num(operands, 2),
                            Num(operands, 3), Num(operands, 4), Num(operands, 5));
                        tlm = tm;
                    }
                    break;
                case "Td":
                    if (operands.Count >= 2)
                    {
                        tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, Num(operands, 0), Num(operands, 1)), tlm);
                        tm = tlm;
                    }
                    break;
                case "TD":
                    if (operands.Count >= 2)
                    {
                        double ty = Num(operands, 1);
                        state.Leading = -ty;
                        tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, Num(operands, 0), ty), tlm);
                        tm = tlm;
                    }
                    break;
                case "T*":
                    tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, 0, -state.Leading), tlm);
                    tm = tlm;
                    break;
                case "Tj":
                    if (operands.Count >= 1 && operands[^1].Obj is PdfString sTj)
                    {
                        PdfFontDecoder font = ResolveFont(fonts, state.FontKey);
                        if (TryRedactSingleString(sTj, font, state, ref tm, page, displayRects, redactedPatterns, out string replacement))
                        {
                            splices.Add(new StreamSplice(operands[^1].Start, tokEnd, replacement));
                            MarkOpenBdcScopesRedacted(bdcStack, pageRedactedMcids);
                            modified = true;
                        }
                    }
                    break;
                case "'":
                    tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, 0, -state.Leading), tlm);
                    tm = tlm;
                    if (operands.Count >= 1 && operands[^1].Obj is PdfString sQuote)
                    {
                        PdfFontDecoder font = ResolveFont(fonts, state.FontKey);
                        if (TryRedactSingleString(sQuote, font, state, ref tm, page, displayRects, redactedPatterns, out string replacement))
                        {
                            splices.Add(new StreamSplice(operands[^1].Start, tokEnd, "T* " + replacement));
                            MarkOpenBdcScopesRedacted(bdcStack, pageRedactedMcids);
                            modified = true;
                        }
                    }
                    break;
                case "\"":
                    if (operands.Count >= 3 && operands[^1].Obj is PdfString sDQuote)
                    {
                        double aw = Num(operands, operands.Count - 3);
                        double ac = Num(operands, operands.Count - 2);
                        state.WordSpacing = aw;
                        state.CharSpacing = ac;
                        tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, 0, -state.Leading), tlm);
                        tm = tlm;
                        PdfFontDecoder font = ResolveFont(fonts, state.FontKey);
                        if (TryRedactSingleString(sDQuote, font, state, ref tm, page, displayRects, redactedPatterns, out string replacement))
                        {
                            string prefixOps = string.Create(CultureInfo.InvariantCulture,
                                $"{PdfWriterEngine.FormatNum(aw)} Tw {PdfWriterEngine.FormatNum(ac)} Tc T* ");
                            splices.Add(new StreamSplice(operands[^3].Start, tokEnd, prefixOps + replacement));
                            MarkOpenBdcScopesRedacted(bdcStack, pageRedactedMcids);
                            modified = true;
                        }
                    }
                    break;
                case "TJ":
                    if (operands.Count >= 1 && operands[^1].Obj is PdfArray arrTj)
                    {
                        PdfFontDecoder font = ResolveFont(fonts, state.FontKey);
                        if (TryRedactTjArray(arrTj, font, state, ref tm, page, displayRects, redactedPatterns, out string replacement))
                        {
                            splices.Add(new StreamSplice(operands[^1].Start, tokEnd, replacement));
                            MarkOpenBdcScopesRedacted(bdcStack, pageRedactedMcids);
                            modified = true;
                        }
                    }
                    break;
                case "Do":
                    if (operands.Count >= 1 && operands[^1].Obj is PdfName xName)
                    {
                        if (!stripTextOnly &&
                            xObjects.TryGet(xName.Name, out PdfObject? rawXoObj) &&
                            doc.Resolve(rawXoObj) is PdfStream xoStream &&
                            string.Equals(xoStream.Dict.GetName("Subtype"), "Image", StringComparison.Ordinal))
                        {
                            DisplayRect imgRect = ComputeUnitSquareDisplayRect(page, state.Ctm);
                            if (IntersectsAnyRedaction(imgRect, displayRects))
                            {
                                splices.Add(new StreamSplice(operands[^1].Start, tokEnd, string.Empty));
                                removedXObjectNames.Add(xName.Name);
                                MarkOpenBdcScopesRedacted(bdcStack, pageRedactedMcids);
                                modified = true;
                                break;
                            }
                        }

                        if (TryRedactFormXObject(
                                doc, page, xName.Name, xObjects, resources, state.Ctm,
                                displayRects, objects, replacedObjectCandidates, redactedPatterns, pageRedactedMcids,
                                ref nextId, depth, stripTextOnly, out int newFormId))
                        {
                            string uniqueName = PickUniqueResourceName(usedXObjectNames, xName.Name + "_R");
                            remappedFormXObjects[uniqueName] = newFormId;
                            removedXObjectNames.Add(xName.Name);
                            splices.Add(new StreamSplice(
                                operands[^1].Start, tokEnd,
                                PdfAcroFormWriter.FormatPdfName(uniqueName) + " Do"));
                            MarkOpenBdcScopesRedacted(bdcStack, pageRedactedMcids);
                            modified = true;
                        }
                    }
                    break;
            }

            operands.Clear();
        }

        if (!stripTextOnly && prevTokEnd < streamBytes.Length)
            CheckAndStripInlineImagesInGap(streamBytes, prevTokEnd, streamBytes.Length, page, state.Ctm, displayRects, splices, ref modified);

        while (bdcStack.Count > 0)
        {
            StripActualTextFromBdc(
                bdcStack.Pop(), splices, objects, remappedProperties, removedPropertyNames,
                usedPropertyNames, ref nextId, ref modified);
        }

        return splices.Count == 0 ? streamBytes : ApplySplices(streamBytes, splices);
    }

}
