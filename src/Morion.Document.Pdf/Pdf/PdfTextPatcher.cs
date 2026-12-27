using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure-managed lossless PDF 1.4–2.0 text-patch write-back engine that stamps opaque background cover
/// rectangles and selectable Latin/CJK replacement text (with embedded TrueType subset fonts and
/// <c>/ToUnicode</c> CMaps) via isolated Form XObject overlays and incremental updates, preserving
/// original vector graphics, images, <c>/Type /XRef</c>, <c>/Type /ObjStm</c>, and <c>/AcroForm</c> fields.
/// </summary>
internal static class PdfTextPatcher
{
    private const string DefaultCustomFamilyKey = "__MorionPatchCustom";

    private static readonly SearchValues<string> MonospaceTokens = SearchValues.Create(
        ["Courier", "Consolas", "Mono", "Menlo", "Inconsolata"],
        StringComparison.OrdinalIgnoreCase);

    private static readonly SearchValues<string> BoldTokens = SearchValues.Create(
        ["Bold", "Black", "Heavy", "SemiBold", "DemiBold"],
        StringComparison.OrdinalIgnoreCase);

    private static readonly SearchValues<string> ItalicTokens = SearchValues.Create(
        ["Italic", "Oblique"],
        StringComparison.OrdinalIgnoreCase);

    public static byte[] Apply(
        byte[] pdfBytes,
        IReadOnlyList<PdfTextPatch> patches,
        PdfTextPatchOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(patches);
        if (pdfBytes.Length == 0)
            throw new ArgumentException("Source PDF byte array cannot be empty.", nameof(pdfBytes));

        PdfTextPatchOptions opts = options ?? new PdfTextPatchOptions();
        ValidateOptions(opts);

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, opts.ReadOptions);
        if (doc.PageCount == 0)
            throw new InvalidDataException("Source PDF contains zero pages.");

        ValidatePatches(patches, doc.PageCount);

        if (patches.Count == 0)
            return (byte[])pdfBytes.Clone();

        var patchesByPage = new SortedDictionary<int, List<PdfTextPatch>>();
        foreach (PdfTextPatch patch in patches)
        {
            if (!patchesByPage.TryGetValue(patch.PageNumber, out List<PdfTextPatch>? list))
            {
                list = [];
                patchesByPage[patch.PageNumber] = list;
            }
            list.Add(patch);
        }

        PdfFontFamilyRegistry fontRegistry = CreateFontRegistry(opts, out bool hasDefaultCustomFont);
        var renderedOverlays = new Dictionary<int, string>(patchesByPage.Count);
        bool usedF1 = false, usedF2 = false, usedF3 = false, usedF4 = false;

        foreach (KeyValuePair<int, List<PdfTextPatch>> kvp in patchesByPage)
        {
            PdfReaderPage page = doc.GetPage(kvp.Key);
            string overlayContent = RenderPageOverlayContent(page, kvp.Value, opts, fontRegistry, hasDefaultCustomFont);
            renderedOverlays[kvp.Key] = overlayContent;

            if (!usedF1 && overlayContent.Contains("/F1 ", StringComparison.Ordinal)) usedF1 = true;
            if (!usedF2 && overlayContent.Contains("/F2 ", StringComparison.Ordinal)) usedF2 = true;
            if (!usedF3 && overlayContent.Contains("/F3 ", StringComparison.Ordinal)) usedF3 = true;
            if (!usedF4 && overlayContent.Contains("/F4 ", StringComparison.Ordinal)) usedF4 = true;
        }

        bool canUseIncremental = !doc.IsEncrypted &&
                                 doc.HasValidXref &&
                                 doc.LastXrefOffset > 0 &&
                                 AllPatchedPagesHaveObjectNumbers(doc, patchesByPage.Keys);

        return canUseIncremental
            ? ApplyIncremental(doc, patchesByPage, renderedOverlays, fontRegistry, usedF1, usedF2, usedF3, usedF4)
            : ApplyFullLosslessRewrite(doc, patchesByPage, renderedOverlays, fontRegistry, usedF1, usedF2, usedF3, usedF4);
    }

    private static void ValidateOptions(PdfTextPatchOptions opts)
    {
        if (!double.IsFinite(opts.BackgroundPaddingPt) || opts.BackgroundPaddingPt < 0.0)
            throw new ArgumentOutOfRangeException(nameof(opts), opts.BackgroundPaddingPt, "BackgroundPaddingPt must be finite and non-negative.");
        if (!double.IsFinite(opts.TextPaddingPt) || opts.TextPaddingPt < 0.0)
            throw new ArgumentOutOfRangeException(nameof(opts), opts.TextPaddingPt, "TextPaddingPt must be finite and non-negative.");
        if (!double.IsFinite(opts.LineHeightMultiplier) || opts.LineHeightMultiplier <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(opts), opts.LineHeightMultiplier, "LineHeightMultiplier must be finite and positive.");
        if (opts.FallbackCjkFontFaceIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(opts), opts.FallbackCjkFontFaceIndex, "FallbackCjkFontFaceIndex cannot be negative.");
        if (opts.CustomFontFaceIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(opts), opts.CustomFontFaceIndex, "CustomFontFaceIndex cannot be negative.");
    }

    private static void ValidatePatches(IReadOnlyList<PdfTextPatch> patches, int pageCount)
    {
        for (int i = 0; i < patches.Count; i++)
        {
            PdfTextPatch? patch = patches[i];
            if (patch is null)
                throw new ArgumentException($"Patch at index {i} cannot be null.", nameof(patches));

            if (patch.PageNumber < 1 || patch.PageNumber > pageCount)
            {
                throw new ArgumentOutOfRangeException(nameof(patches), patch.PageNumber,
                    string.Create(CultureInfo.InvariantCulture, $"Patch at index {i} targets page {patch.PageNumber}, which is outside valid range 1..{pageCount}."));
            }

            if (!double.IsFinite(patch.NormalizedLeft) || patch.NormalizedLeft < 0.0 || patch.NormalizedLeft > 1.0)
            {
                throw new ArgumentOutOfRangeException(nameof(patches), patch.NormalizedLeft,
                    string.Create(CultureInfo.InvariantCulture, $"Patch at index {i} has NormalizedLeft {patch.NormalizedLeft} outside [0, 1]."));
            }

            if (!double.IsFinite(patch.NormalizedTop) || patch.NormalizedTop < 0.0 || patch.NormalizedTop > 1.0)
            {
                throw new ArgumentOutOfRangeException(nameof(patches), patch.NormalizedTop,
                    string.Create(CultureInfo.InvariantCulture, $"Patch at index {i} has NormalizedTop {patch.NormalizedTop} outside [0, 1]."));
            }

            if (!double.IsFinite(patch.NormalizedWidth) || patch.NormalizedWidth <= 0.0 || patch.NormalizedWidth > 1.0)
            {
                throw new ArgumentOutOfRangeException(nameof(patches), patch.NormalizedWidth,
                    string.Create(CultureInfo.InvariantCulture, $"Patch at index {i} has NormalizedWidth {patch.NormalizedWidth} outside (0, 1]."));
            }

            if (!double.IsFinite(patch.NormalizedHeight) || patch.NormalizedHeight <= 0.0 || patch.NormalizedHeight > 1.0)
            {
                throw new ArgumentOutOfRangeException(nameof(patches), patch.NormalizedHeight,
                    string.Create(CultureInfo.InvariantCulture, $"Patch at index {i} has NormalizedHeight {patch.NormalizedHeight} outside (0, 1]."));
            }

            if (!double.IsFinite(patch.FontSizePt) || patch.FontSizePt <= 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(patches), patch.FontSizePt,
                    string.Create(CultureInfo.InvariantCulture, $"Patch at index {i} has non-positive FontSizePt {patch.FontSizePt}."));
            }

            if (patch.ReplacementText is null)
                throw new ArgumentException($"Patch at index {i} has a null ReplacementText.", nameof(patches));

            _ = DocumentColor.NormalizeHex(patch.TextColorHex, "111111");
            _ = DocumentColor.NormalizeHex(patch.BackgroundColorHex, "FFFFFF");
        }
    }

    private static PdfFontFamilyRegistry CreateFontRegistry(PdfTextPatchOptions opts, out bool hasDefaultCustomFont)
    {
        PdfEmbeddedFontManager fallbackMgr;
        if (opts.FallbackCjkFontBytes is { Length: > 0 })
        {
            fallbackMgr = PdfEmbeddedFontManager.Create(
                opts.FallbackCjkFontBytes,
                autoDiscoverSystemFont: false,
                faceIndex: opts.FallbackCjkFontFaceIndex);
        }
        else if (!string.IsNullOrWhiteSpace(opts.FallbackCjkFontPath))
        {
            byte[] fileBytes = File.ReadAllBytes(opts.FallbackCjkFontPath);
            fallbackMgr = PdfEmbeddedFontManager.Create(
                fileBytes,
                autoDiscoverSystemFont: false,
                faceIndex: opts.FallbackCjkFontFaceIndex);
        }
        else
        {
            fallbackMgr = PdfEmbeddedFontManager.Create(
                explicitFontBytes: null,
                autoDiscoverSystemFont: opts.AutoDiscoverSystemCjkFont);
        }

        PdfFontFamilyRegistry registry = PdfFontFamilyRegistry.Create(fallbackMgr);
        hasDefaultCustomFont = false;

        byte[]? customBytes = null;
        if (opts.CustomFontBytes is { Length: > 0 })
        {
            customBytes = opts.CustomFontBytes;
        }
        else if (!string.IsNullOrWhiteSpace(opts.CustomFontPath))
        {
            customBytes = File.ReadAllBytes(opts.CustomFontPath);
        }

        if (customBytes is { Length: > 0 })
        {
            if (string.IsNullOrWhiteSpace(opts.CustomFontFamily))
            {
                hasDefaultCustomFont = registry.Register(
                    DefaultCustomFamilyKey, customBytes, bold: false, italic: false, faceIndex: opts.CustomFontFaceIndex);
            }
            else
            {
                registry.Register(
                    opts.CustomFontFamily.Trim(), customBytes, bold: false, italic: false, faceIndex: opts.CustomFontFaceIndex);
            }
        }

        return registry;
    }

    private static string RenderPageOverlayContent(
        PdfReaderPage page,
        List<PdfTextPatch> patches,
        PdfTextPatchOptions opts,
        PdfFontFamilyRegistry fontRegistry,
        bool hasDefaultCustomFont)
    {
        double pageW = Math.Max(1.0, page.WidthPt);
        double pageH = Math.Max(1.0, page.HeightPt);
        double bgPad = opts.BackgroundPaddingPt;

        var sb = new StringBuilder(patches.Count * 192);
        foreach (PdfTextPatch patch in patches)
        {
            double boxX = patch.NormalizedLeft * pageW;
            double boxTopDownY = patch.NormalizedTop * pageH;
            double boxW = Math.Max(0.5, patch.NormalizedWidth * pageW);
            double boxH = Math.Max(0.5, patch.NormalizedHeight * pageH);
            double boxY = pageH - boxTopDownY - boxH;

            double coverLeft = Math.Max(0.0, boxX - bgPad);
            double coverBottom = Math.Max(0.0, boxY - bgPad);
            double coverRight = Math.Min(pageW, boxX + boxW + bgPad);
            double coverTop = Math.Min(pageH, boxY + boxH + bgPad);
            double coverW = Math.Max(0.5, coverRight - coverLeft);
            double coverH = Math.Max(0.5, coverTop - coverBottom);

            if (patch.DrawBackgroundCover)
            {
                string bgHex = DocumentColor.NormalizeHex(patch.BackgroundColorHex, "FFFFFF");
                sb.Append(CultureInfo.InvariantCulture,
                    $"/MorionPatchCover BMC\nq {PdfWriterEngine.FormatColorOp(bgHex, stroke: false)} {PdfWriterEngine.FormatNum(coverLeft)} {PdfWriterEngine.FormatNum(coverBottom)} {PdfWriterEngine.FormatNum(coverW)} {PdfWriterEngine.FormatNum(coverH)} re f Q\nEMC\n");
            }

            if (string.IsNullOrEmpty(patch.ReplacementText))
                continue;

            string? resolvedFamily = !string.IsNullOrWhiteSpace(patch.FontFamily)
                ? patch.FontFamily.Trim()
                : (hasDefaultCustomFont ? DefaultCustomFamilyKey : null);

            bool hasCustomFace = fontRegistry.TryResolve(resolvedFamily, patch.Bold, patch.Italic, out _);
            bool isMono = !hasCustomFace && HasToken(patch.FontFamily, MonospaceTokens);
            bool isBold = patch.Bold || (!hasCustomFace && HasToken(patch.FontFamily, BoldTokens));
            bool isItalic = patch.Italic || (!hasCustomFace && HasToken(patch.FontFamily, ItalicTokens));

            double innerPadX = Math.Min(opts.TextPaddingPt, Math.Max(0.0, (boxW - 1.0) * 0.5));
            double innerPadY = Math.Min(opts.TextPaddingPt, Math.Max(0.0, (boxH - 1.0) * 0.5));
            double innerW = Math.Max(1.0, boxW - innerPadX * 2.0);
            double effectiveSizePt = (patch.Superscript || patch.Subscript)
                ? Math.Max(5.5, patch.FontSizePt * 0.65)
                : patch.FontSizePt;

            var richBuilder = new PdfRichTextBuilder()
                .FontSize(patch.FontSizePt)
                .Color(DocumentColor.NormalizeHex(patch.TextColorHex, "111111"))
                .LineHeight(opts.LineHeightMultiplier)
                .Align(patch.Alignment);
            if (resolvedFamily is not null) richBuilder.FontFamily(resolvedFamily);
            if (patch.ClampLinesMax is > 0) richBuilder.ClampLines(patch.ClampLinesMax.Value);

            PdfTextSpanBuilder spanBuilder = richBuilder.Span(patch.ReplacementText)
                .FontSize(patch.FontSizePt)
                .Bold(isBold)
                .Italic(isItalic)
                .Monospace(isMono)
                .Underline(patch.Underline)
                .Strikethrough(patch.Strikethrough)
                .Overline(patch.Overline)
                .Superscript(patch.Superscript)
                .Subscript(patch.Subscript)
                .DecorationStyle(patch.DecorationStyle)
                .LetterSpacing(patch.LetterSpacingPt)
                .WordSpacing(patch.WordSpacingPt);
            if (!string.IsNullOrWhiteSpace(patch.DecorationColorHex))
                spanBuilder.DecorationColor(patch.DecorationColorHex);

            double effectiveWrapW = (opts.WrapText && boxH >= effectiveSizePt * opts.LineHeightMultiplier * 1.45)
                ? innerW
                : 100000.0;

            List<PdfLayoutRichTextRenderer.WrappedRichLine> wrapped =
                PdfLayoutRichTextRenderer.WrapRichText(richBuilder, effectiveWrapW, fontRegistry);

            if (wrapped.Count == 0)
                continue;

            sb.Append("q ");
            if (opts.ClipToRect)
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(coverLeft)} {PdfWriterEngine.FormatNum(coverBottom)} {PdfWriterEngine.FormatNum(coverW)} {PdfWriterEngine.FormatNum(coverH)} re W n ");
            }

            double startYTop = (wrapped.Count == 1 && boxH <= effectiveSizePt * 1.65)
                ? page.HeightPt - boxY - boxH + Math.Max(0.0, (boxH - wrapped[0].LineHeightPt) * 0.5)
                : (page.HeightPt - (boxY + boxH)) + innerPadY;

            var dummyLinks = new List<PdfLinkAnnotation>();
            PdfLayoutRichTextRenderer.DrawLines(
                sb,
                page.HeightPt,
                Math.Max(0, patch.PageNumber - 1),
                boxX + innerPadX,
                innerW,
                startYTop,
                wrapped,
                0,
                wrapped.Count,
                patch.Alignment,
                fontRegistry,
                dummyLinks);

            sb.Append("Q\n");
        }

        return sb.ToString();
    }

    private static byte[] ApplyIncremental(
        PdfReaderDocument doc,
        SortedDictionary<int, List<PdfTextPatch>> patchesByPage,
        Dictionary<int, string> renderedOverlays,
        PdfFontFamilyRegistry fontRegistry,
        bool usedF1,
        bool usedF2,
        bool usedF3,
        bool usedF4)
    {
        var updates = new SortedDictionary<int, byte[]>();
        int nextId = Math.Max(1, Math.Max(doc.MaxObjectId + 1, doc.Trailer.GetInt("Size") ?? 0));

        string fontResDict = EmitOverlayFontResources(fontRegistry, usedF1, usedF2, usedF3, usedF4, updates, ref nextId);
        EmitPageOverlayUpdates(doc, patchesByPage, renderedOverlays, fontResDict, updates, ref nextId);
        return AppendIncrementalSection(doc, updates, nextId);
    }

    private static byte[] ApplyFullLosslessRewrite(
        PdfReaderDocument doc,
        SortedDictionary<int, List<PdfTextPatch>> patchesByPage,
        Dictionary<int, string> renderedOverlays,
        PdfFontFamilyRegistry fontRegistry,
        bool usedF1,
        bool usedF2,
        bool usedF3,
        bool usedF4)
    {
        int encryptObjNum = doc.Trailer.GetRef("Encrypt")?.ObjectNumber ?? -1;
        var objects = new SortedDictionary<int, byte[]>();
        int nextId = Math.Max(1, Math.Max(doc.MaxObjectId + 1, doc.Trailer.GetInt("Size") ?? 0));

        foreach (int objId in doc.KnownObjectNumbers)
        {
            if (objId <= 0 || objId == encryptObjNum) continue;
            PdfObject? obj = doc.ResolveObject(objId);
            if (obj is null) continue;
            if (obj is PdfStream stm)
            {
                string? type = stm.Dict.GetName("Type");
                if (string.Equals(type, "XRef", StringComparison.Ordinal) || string.Equals(type, "ObjStm", StringComparison.Ordinal))
                    continue;
                objects[objId] = PdfObjectSerializer.SerializeStreamFromReader(doc, stm);
            }
            else
            {
                objects[objId] = PdfObjectSerializer.SerializeObjectBytes(obj);
            }
        }

        string fontResDict = EmitOverlayFontResources(fontRegistry, usedF1, usedF2, usedF3, usedF4, objects, ref nextId);
        EmitPageOverlayUpdates(doc, patchesByPage, renderedOverlays, fontResDict, objects, ref nextId);

        int catalogId = doc.CatalogObjectNumber > 0 ? doc.CatalogObjectNumber : (doc.Trailer.GetRef("Root")?.ObjectNumber ?? 1);
        int infoId = doc.Trailer.GetRef("Info")?.ObjectNumber ?? 0;
        if (infoId <= 0 || !objects.ContainsKey(infoId))
        {
            infoId = nextId++;
            objects[infoId] = PdfWriterEngine.AsciiBytes("<< /Producer (Morion.Document 1.4.0) /Creator (Morion.Document) >>");
        }

        PdfVersion version = doc.PdfVersion == "2.0" ? PdfVersion.Pdf20 : PdfVersion.Pdf17;
        return PdfWriterEngine.AssemblePdfBinary(objects, catalogId, infoId, version, useXrefStream: true, useObjectStreams: true, ref nextId);
    }

    private static void EmitPageOverlayUpdates(
        PdfReaderDocument doc,
        SortedDictionary<int, List<PdfTextPatch>> patchesByPage,
        Dictionary<int, string> renderedOverlays,
        string fontResDict,
        SortedDictionary<int, byte[]> targetObjects,
        ref int nextId)
    {
        int? qPushStreamId = null;

        foreach (KeyValuePair<int, string> kvp in renderedOverlays)
        {
            PdfReaderPage page = doc.GetPage(kvp.Key);
            if (page.ObjectNumber <= 0)
                throw new InvalidDataException($"Page {kvp.Key} does not reference a valid indirect page object.");

            int formObjId = EmitPageOverlayFormXObject(page, kvp.Value, fontResDict, targetObjects, ref nextId);

            var pageEntries = new Dictionary<string, PdfObject>(page.PageDict.Entries, StringComparer.Ordinal);
            var resEntries = new Dictionary<string, PdfObject>(page.EffectiveResources.Entries, StringComparer.Ordinal);
            var xObjEntries = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
            if (resEntries.TryGetValue("XObject", out PdfObject? rawXo) && doc.ResolveDict(rawXo) is { } existingXo)
            {
                foreach (KeyValuePair<string, PdfObject> entry in existingXo.Entries)
                    xObjEntries[entry.Key] = entry.Value;
            }

            List<PdfTextPatch> pagePatches = patchesByPage[kvp.Key];
            bool strippedUnderlyingText = PdfTextRedactor.TryStripPageTextForPatches(
                doc, page, pagePatches, targetObjects, ref nextId,
                out byte[]? strippedContentBytes,
                out Dictionary<string, int> remappedForms,
                out _,
                out Dictionary<string, int> remappedProps,
                out HashSet<string> removedProps);

            if (strippedUnderlyingText && strippedContentBytes is not null)
            {
                foreach (KeyValuePair<string, int> remapped in remappedForms)
                    xObjEntries[remapped.Key] = new PdfIndirectRef(remapped.Value);

                var ignoredCandidates = new HashSet<int>();
                PdfTextRedactor.ApplyRemappedProperties(
                    doc, resEntries, strippedContentBytes, remappedProps, removedProps, ignoredCandidates);

                string overlayName = PickUniqueKey(xObjEntries, "MorionPatch");
                xObjEntries[overlayName] = new PdfIndirectRef(formObjId);
                resEntries["XObject"] = new PdfDict(xObjEntries);
                pageEntries["Resources"] = new PdfDict(resEntries);

                byte[] prefix = "q\n"u8.ToArray();
                byte[] suffix = Encoding.Latin1.GetBytes(string.Create(CultureInfo.InvariantCulture, $"\nQ\nq /{overlayName} Do Q\n"));
                byte[] combined = new byte[prefix.Length + strippedContentBytes.Length + suffix.Length];
                Buffer.BlockCopy(prefix, 0, combined, 0, prefix.Length);
                Buffer.BlockCopy(strippedContentBytes, 0, combined, prefix.Length, strippedContentBytes.Length);
                Buffer.BlockCopy(suffix, 0, combined, prefix.Length + strippedContentBytes.Length, suffix.Length);

                byte[] compressed = PdfWriterEngine.CompressZlib(combined);
                int newContentId = nextId++;
                targetObjects[newContentId] = PdfWriterEngine.BuildStreamObject(
                    string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {compressed.Length} >>"),
                    compressed);
                pageEntries["Contents"] = new PdfIndirectRef(newContentId);
                targetObjects[page.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(pageEntries));
                continue;
            }

            string appendOverlayName = PickUniqueKey(xObjEntries, "MorionPatch");
            xObjEntries[appendOverlayName] = new PdfIndirectRef(formObjId);
            resEntries["XObject"] = new PdfDict(xObjEntries);
            pageEntries["Resources"] = new PdfDict(resEntries);

            var existingContentRefs = new List<PdfObject>();
            if (pageEntries.TryGetValue("Contents", out PdfObject? origContents) && origContents is not PdfNull)
            {
                if (origContents is PdfArray inlineArr)
                {
                    existingContentRefs.AddRange(inlineArr.Items);
                }
                else if (origContents is PdfIndirectRef contentRef)
                {
                    if (doc.ResolveObject(contentRef.ObjectNumber) is PdfArray indirectArr)
                        existingContentRefs.AddRange(indirectArr.Items);
                    else
                        existingContentRefs.Add(contentRef);
                }
            }

            if (existingContentRefs.Count > 0)
            {
                if (!qPushStreamId.HasValue)
                {
                    byte[] qPushCompressed = PdfWriterEngine.CompressZlib("q\n"u8.ToArray());
                    qPushStreamId = nextId++;
                    targetObjects[qPushStreamId.Value] = PdfWriterEngine.BuildStreamObject(
                        string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {qPushCompressed.Length} >>"),
                        qPushCompressed);
                }

                string invokeOps = string.Create(CultureInfo.InvariantCulture, $"Q\nq /{appendOverlayName} Do Q\n");
                byte[] invokeCompressed = PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(invokeOps));
                int invokeStreamId = nextId++;
                targetObjects[invokeStreamId] = PdfWriterEngine.BuildStreamObject(
                    string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {invokeCompressed.Length} >>"),
                    invokeCompressed);

                var combined = new List<PdfObject>(existingContentRefs.Count + 2) { new PdfIndirectRef(qPushStreamId.Value) };
                combined.AddRange(existingContentRefs);
                combined.Add(new PdfIndirectRef(invokeStreamId));
                pageEntries["Contents"] = new PdfArray(combined);
            }
            else
            {
                string invokeOps = string.Create(CultureInfo.InvariantCulture, $"q /{appendOverlayName} Do Q\n");
                byte[] invokeCompressed = PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(invokeOps));
                int invokeStreamId = nextId++;
                targetObjects[invokeStreamId] = PdfWriterEngine.BuildStreamObject(
                    string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {invokeCompressed.Length} >>"),
                    invokeCompressed);
                pageEntries["Contents"] = new PdfIndirectRef(invokeStreamId);
            }

            targetObjects[page.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(pageEntries));
        }
    }

    private static int EmitPageOverlayFormXObject(
        PdfReaderPage page,
        string contentOps,
        string fontResourceDict,
        SortedDictionary<int, byte[]> objects,
        ref int nextId)
    {
        double w = Math.Max(1.0, page.WidthPt);
        double h = Math.Max(1.0, page.HeightPt);
        string matrixEntry = BuildDisplayToPdfMatrixEntry(page);
        byte[] compressed = PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(contentOps));
        int objId = nextId++;
        string dict = string.Create(
            CultureInfo.InvariantCulture,
            $"<< /Type /XObject /Subtype /Form /FormType 1 /BBox [ 0 0 {PdfWriterEngine.FormatNum(w)} {PdfWriterEngine.FormatNum(h)} ]{matrixEntry} /Resources << /Font {fontResourceDict} >> /Filter /FlateDecode /Length {compressed.Length} >>");
        objects[objId] = PdfWriterEngine.BuildStreamObject(dict, compressed);
        return objId;
    }

    private static string BuildDisplayToPdfMatrixEntry(PdfReaderPage page)
    {
        PdfRect crop = page.CropBox;
        (double a, double b, double c, double d, double e, double f) = page.RotationDegrees switch
        {
            90 => (0.0, 1.0, -1.0, 0.0, crop.Right, crop.Bottom),
            180 => (-1.0, 0.0, 0.0, -1.0, crop.Right, crop.Top),
            270 => (0.0, -1.0, 1.0, 0.0, crop.Left, crop.Top),
            _ => (1.0, 0.0, 0.0, 1.0, crop.Left, crop.Bottom)
        };

        if (a == 1.0 && b == 0.0 && c == 0.0 && d == 1.0 &&
            Math.Abs(e) < 0.0005 && Math.Abs(f) < 0.0005)
        {
            return string.Empty;
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $" /Matrix [ {PdfWriterEngine.FormatNum(a)} {PdfWriterEngine.FormatNum(b)} {PdfWriterEngine.FormatNum(c)} {PdfWriterEngine.FormatNum(d)} {PdfWriterEngine.FormatNum(e)} {PdfWriterEngine.FormatNum(f)} ]");
    }

    private static string EmitOverlayFontResources(
        PdfFontFamilyRegistry fontRegistry,
        bool usedF1,
        bool usedF2,
        bool usedF3,
        bool usedF4,
        SortedDictionary<int, byte[]> objects,
        ref int nextId)
    {
        var fontEntries = new List<(string ResourceName, int ObjId)>();

        if (usedF1 || (!usedF2 && !usedF3 && !usedF4 && !fontRegistry.FallbackCjkManager.HasUsedGlyphs && fontRegistry.GetUsedCustomFaces().Count == 0))
        {
            int f1Id = nextId++;
            objects[f1Id] = PdfWriterEngine.AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
            fontEntries.Add(("/F1", f1Id));
        }

        if (usedF2)
        {
            int f2Id = nextId++;
            objects[f2Id] = PdfWriterEngine.AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
            fontEntries.Add(("/F2", f2Id));
        }

        if (usedF3)
        {
            int f3Id = nextId++;
            objects[f3Id] = PdfWriterEngine.AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>");
            fontEntries.Add(("/F3", f3Id));
        }

        if (usedF4)
        {
            int f4Id = nextId++, f4CidId = nextId++, f4DescId = nextId++, f4ToUniId = nextId++;
            byte[] f4Cmap = PdfWriterEngine.CompressZlib(PdfEmbeddedFontManager.BuildUniCnsToUnicodeCMap());
            objects[f4ToUniId] = PdfWriterEngine.BuildStreamObject(
                string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {f4Cmap.Length} >>"),
                f4Cmap);
            objects[f4Id] = PdfWriterEngine.AsciiBytes(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Font /Subtype /Type0 /BaseFont /MSung-Light /Encoding /UniCNS-UTF16-H /DescendantFonts [ {f4CidId} 0 R ] /ToUnicode {f4ToUniId} 0 R >>"));
            objects[f4CidId] = PdfWriterEngine.AsciiBytes(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Font /Subtype /CIDFontType0 /BaseFont /MSung-Light /CIDSystemInfo << /Registry (Adobe) /Ordering (CNS1) /Supplement 0 >> /FontDescriptor {f4DescId} 0 R /DW 1000 >>"));
            objects[f4DescId] = PdfWriterEngine.AsciiBytes(
                "<< /Type /FontDescriptor /FontName /MSung-Light /Flags 4 /FontBBox [-250 -250 1000 900] /ItalicAngle 0 /Ascent 880 /Descent -120 /CapHeight 700 /StemV 80 >>");
            fontEntries.Add(("/F4", f4Id));
        }

        if (fontRegistry.FallbackCjkManager.HasEmbeddedFont && fontRegistry.FallbackCjkManager.HasUsedGlyphs)
        {
            int f5Id = nextId++;
            PdfWriterEngine.EmitEmbeddedFontObjects(fontRegistry.FallbackCjkManager, f5Id, objects, ref nextId);
            fontEntries.Add(("/F5", f5Id));
        }

        if (fontRegistry.UsedItalicType1)
        {
            int f6Id = nextId++;
            objects[f6Id] = PdfWriterEngine.AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Oblique /Encoding /WinAnsiEncoding >>");
            fontEntries.Add(("/F6", f6Id));
        }

        if (fontRegistry.UsedBoldItalicType1)
        {
            int f7Id = nextId++;
            objects[f7Id] = PdfWriterEngine.AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-BoldOblique /Encoding /WinAnsiEncoding >>");
            fontEntries.Add(("/F7", f7Id));
        }

        foreach (PdfFontFaceSlot slot in fontRegistry.GetUsedCustomFaces())
        {
            int slotId = nextId++;
            PdfWriterEngine.EmitEmbeddedFontObjects(slot.Manager, slotId, objects, ref nextId);
            fontEntries.Add((slot.ResourceName, slotId));
        }

        var sb = new StringBuilder(fontEntries.Count * 16 + 8);
        sb.Append("<<");
        foreach ((string resName, int objId) in fontEntries)
            sb.Append(CultureInfo.InvariantCulture, $" {resName} {objId} 0 R");
        sb.Append(" >>");
        return sb.ToString();
    }

    private static byte[] AppendIncrementalSection(PdfReaderDocument doc, SortedDictionary<int, byte[]> updates, int nextId)
    {
        using var ms = new MemoryStream(doc.SourceBytes.Length + updates.Count * 160 + 2048);
        ms.Write(doc.SourceBytes);
        if (doc.SourceBytes.Length > 0 && doc.SourceBytes[^1] != (byte)'\n')
            ms.WriteByte((byte)'\n');

        var offsets = new SortedDictionary<int, long>();
        foreach (KeyValuePair<int, byte[]> kvp in updates)
        {
            offsets[kvp.Key] = ms.Position;
            PdfWriterEngine.WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{kvp.Key} 0 obj\n"));
            ms.Write(kvp.Value);
            PdfWriterEngine.WriteAscii(ms, "\nendobj\n");
        }

        int rootObjNum = doc.CatalogObjectNumber > 0 ? doc.CatalogObjectNumber : (doc.Trailer.GetRef("Root")?.ObjectNumber ?? 1);
        int? infoObjNum = doc.Trailer.GetRef("Info")?.ObjectNumber;
        string infoPart = infoObjNum.HasValue ? string.Create(CultureInfo.InvariantCulture, $" /Info {infoObjNum.Value} 0 R") : string.Empty;
        string idPart = BuildTrailerIdPart(doc);

        if (!doc.UsesXrefStream)
        {
            long xrefPos = ms.Position;
            PdfWriterEngine.WriteAscii(ms, "xref\n");
            foreach ((int start, List<long> sectionOffsets) in PdfObjectSerializer.GroupContiguousOffsets(offsets))
            {
                PdfWriterEngine.WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{start} {sectionOffsets.Count}\n"));
                foreach (long off in sectionOffsets)
                    PdfWriterEngine.WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{off:D10} 00000 n \n"));
            }

            int totalSize = Math.Max(Math.Max(doc.MaxObjectId + 1, doc.Trailer.GetInt("Size") ?? 0), nextId);
            PdfWriterEngine.WriteAscii(ms, string.Create(
                CultureInfo.InvariantCulture,
                $"trailer\n<< /Size {totalSize} /Root {rootObjNum} 0 R{infoPart}{idPart} /Prev {doc.LastXrefOffset} >>\nstartxref\n{xrefPos}\n%%EOF\n"));
            return ms.ToArray();
        }

        int xrefObjId = nextId++;
        long xrefStreamPos = ms.Position;
        offsets[xrefObjId] = xrefStreamPos;

        List<(int Start, List<long> Offsets)> sections = PdfObjectSerializer.GroupContiguousOffsets(offsets);
        var indexSb = new StringBuilder();
        using var entryMs = new MemoryStream(offsets.Count * 7);
        Span<byte> row = stackalloc byte[7];
        foreach ((int start, List<long> secOffsets) in sections)
        {
            if (indexSb.Length > 0) indexSb.Append(' ');
            indexSb.Append(start.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(secOffsets.Count.ToString(CultureInfo.InvariantCulture));
            foreach (long off in secOffsets)
            {
                row[0] = 1;
                BinaryPrimitives.WriteUInt32BigEndian(row.Slice(1, 4), (uint)off);
                BinaryPrimitives.WriteUInt16BigEndian(row.Slice(5, 2), 0);
                entryMs.Write(row);
            }
        }

        byte[] compressed = PdfWriterEngine.CompressZlib(entryMs.ToArray());
        int streamSize = Math.Max(Math.Max(doc.MaxObjectId + 1, doc.Trailer.GetInt("Size") ?? 0), xrefObjId + 1);
        string dict = string.Create(
            CultureInfo.InvariantCulture,
            $"<< /Type /XRef /Size {streamSize} /W [ 1 4 2 ] /Index [ {indexSb} ] /Root {rootObjNum} 0 R{infoPart}{idPart} /Prev {doc.LastXrefOffset} /Filter /FlateDecode /Length {compressed.Length} >>");
        PdfWriterEngine.WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{xrefObjId} 0 obj\n"));
        ms.Write(PdfWriterEngine.BuildStreamObject(dict, compressed));
        PdfWriterEngine.WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"\nendobj\nstartxref\n{xrefStreamPos}\n%%EOF\n"));
        return ms.ToArray();
    }

    private static string BuildTrailerIdPart(PdfReaderDocument doc)
    {
        if (doc.Trailer.TryGet("ID", out PdfObject? rawId) && doc.ResolveArray(rawId) is { Count: >= 2 } idArr &&
            doc.Resolve(idArr[0]) is PdfString id0 && doc.Resolve(idArr[1]) is PdfString id1)
        {
            return $" /ID [ <{Convert.ToHexString(id0.RawBytes)}> <{Convert.ToHexString(id1.RawBytes)}> ]";
        }
        return string.Empty;
    }

    private static bool AllPatchedPagesHaveObjectNumbers(PdfReaderDocument doc, IEnumerable<int> pageNumbers)
    {
        foreach (int p in pageNumbers)
        {
            if (doc.GetPage(p).ObjectNumber <= 0) return false;
        }
        return true;
    }

    private static string PickUniqueKey(Dictionary<string, PdfObject> dict, string prefix)
    {
        int counter = 1;
        while (true)
        {
            string candidate = string.Create(CultureInfo.InvariantCulture, $"{prefix}{counter++}");
            if (!dict.ContainsKey(candidate))
                return candidate;
        }
    }

    private static bool HasToken(string? text, SearchValues<string> tokens) =>
        !string.IsNullOrWhiteSpace(text) && text.AsSpan().ContainsAny(tokens);
}
