using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Morion.Document.Media;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure-managed enterprise PDF document manipulation engine supporting merging, splitting,
/// page extraction, and page rotation over both Morion-generated and standard external PDF 1.4–2.0 inputs.
/// </summary>
internal static class PdfDocumentOperations
{
    public static byte[] Merge(IEnumerable<byte[]> pdfDocuments, PdfMergeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfDocuments);
        List<byte[]> list = [.. pdfDocuments];
        if (list.Count == 0)
            throw new ArgumentException("At least one PDF document is required for merging.", nameof(pdfDocuments));

        PdfMergeOptions opts = options ?? new PdfMergeOptions();
        const int catalogId = 1, pagesId = 2, infoId = 3;
        var targetObjects = new SortedDictionary<int, byte[]>();
        int nextId = 4;
        var targetPageIds = new List<int>();

        string? firstTitle = null;
        string? firstAuthor = null;
        PdfVersion inferredVersion = opts.TargetVersion;

        foreach (byte[] raw in list)
        {
            ArgumentNullException.ThrowIfNull(raw);
            using PdfReaderDocument src = PdfReaderDocument.Open(raw, opts.ReadOptions);
            firstTitle ??= src.Metadata.Title;
            firstAuthor ??= src.Metadata.Author;
            if (src.PdfVersion == "2.0") inferredVersion = PdfVersion.Pdf20;

            int[] allPages = new int[src.PageCount];
            for (int i = 0; i < src.PageCount; i++) allPages[i] = i + 1;

            ImportPages(src, allPages, pagesId, targetObjects, targetPageIds, ref nextId, rotationDeltaByPageIndex: null);
        }

        if (targetPageIds.Count == 0)
            throw new InvalidDataException("No pages were found across the supplied PDF documents.");

        return FinalizeAssembledPdf(
            targetObjects, catalogId, pagesId, infoId, targetPageIds,
            opts.Title ?? firstTitle, opts.Author ?? firstAuthor,
            inferredVersion, opts.UseXrefStream, ref nextId);
    }

    public static IReadOnlyList<byte[]> Split(byte[] pdfBytes, int pagesPerChunk = 1, PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pagesPerChunk);

        using PdfReaderDocument src = PdfReaderDocument.Open(pdfBytes, readOptions);
        if (src.PageCount == 0)
            return [];

        PdfVersion version = src.PdfVersion == "2.0" ? PdfVersion.Pdf20 : PdfVersion.Pdf17;
        var outputs = new List<byte[]>((src.PageCount + pagesPerChunk - 1) / pagesPerChunk);

        for (int start = 1; start <= src.PageCount; start += pagesPerChunk)
        {
            int count = Math.Min(pagesPerChunk, src.PageCount - start + 1);
            int[] slice = new int[count];
            for (int i = 0; i < count; i++) slice[i] = start + i;

            outputs.Add(BuildFromSelectedPages(src, slice, version, rotationDeltaByPageIndex: null));
        }

        return outputs;
    }

    public static byte[] ExtractPages(byte[] pdfBytes, IReadOnlyList<int> pageNumbers1Based, PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(pageNumbers1Based);
        if (pageNumbers1Based.Count == 0)
            throw new ArgumentException("At least one 1-based page number must be specified.", nameof(pageNumbers1Based));

        using PdfReaderDocument src = PdfReaderDocument.Open(pdfBytes, readOptions);
        foreach (int p in pageNumbers1Based)
        {
            if (p < 1 || p > src.PageCount)
                throw new ArgumentOutOfRangeException(nameof(pageNumbers1Based), p,
                    string.Create(CultureInfo.InvariantCulture, $"Page {p} is outside valid range 1..{src.PageCount}."));
        }

        PdfVersion version = src.PdfVersion == "2.0" ? PdfVersion.Pdf20 : PdfVersion.Pdf17;
        return BuildFromSelectedPages(src, pageNumbers1Based, version, rotationDeltaByPageIndex: null);
    }

    public static byte[] RotatePages(
        byte[] pdfBytes,
        int rotationDegrees,
        IReadOnlyCollection<int>? pageNumbers1Based = null,
        PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        if (rotationDegrees % 90 != 0)
            throw new ArgumentException("Rotation angle must be a multiple of 90 degrees (e.g. 90, 180, 270, -90).", nameof(rotationDegrees));

        using PdfReaderDocument src = PdfReaderDocument.Open(pdfBytes, readOptions);
        if (src.PageCount == 0)
            throw new InvalidDataException("Cannot rotate pages of a PDF containing zero pages.");

        var rotationDeltas = new Dictionary<int, int>();
        if (pageNumbers1Based is null || pageNumbers1Based.Count == 0)
        {
            for (int i = 0; i < src.PageCount; i++) rotationDeltas[i] = rotationDegrees;
        }
        else
        {
            foreach (int p in pageNumbers1Based)
            {
                if (p < 1 || p > src.PageCount)
                    throw new ArgumentOutOfRangeException(nameof(pageNumbers1Based), p,
                        string.Create(CultureInfo.InvariantCulture, $"Page {p} is outside valid range 1..{src.PageCount}."));
                rotationDeltas[p - 1] = rotationDegrees;
            }
        }

        int[] allPages = new int[src.PageCount];
        for (int i = 0; i < src.PageCount; i++) allPages[i] = i + 1;

        PdfVersion version = src.PdfVersion == "2.0" ? PdfVersion.Pdf20 : PdfVersion.Pdf17;
        return BuildFromSelectedPages(src, allPages, version, rotationDeltas);
    }

    private sealed record StampImageSpec(
        int Page1Based,
        double XPt,
        double YPt,
        double DrawW,
        double DrawH,
        byte[] ImageBytes,
        OoxmlImageInfo Info,
        double Opacity,
        double RotationDegrees = 0.0,
        bool FlipHorizontal = false,
        bool FlipVertical = false);

    public static byte[] StampImage(
        byte[] pdfBytes,
        byte[] imageBytes,
        int page1Based,
        double xPt,
        double yPt,
        double maxWidthPt,
        double maxHeightPt,
        DocumentImageEffectOptions? effects = null) =>
        StampImage(pdfBytes, imageBytes, page1Based, xPt, yPt, maxWidthPt, maxHeightPt, effects, readOptions: null);

    public static byte[] StampImage(
        byte[] pdfBytes,
        byte[] imageBytes,
        int page1Based,
        double xPt,
        double yPt,
        double maxWidthPt,
        double maxHeightPt,
        DocumentImageEffectOptions? effects,
        PdfReadOptions? readOptions,
        double rotationDegrees = 0.0,
        bool flipHorizontal = false,
        bool flipVertical = false)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(imageBytes);
        if (!double.IsFinite(xPt))
            throw new ArgumentOutOfRangeException(nameof(xPt), xPt, "xPt must be finite.");
        if (!double.IsFinite(yPt))
            throw new ArgumentOutOfRangeException(nameof(yPt), yPt, "yPt must be finite.");
        if (!double.IsFinite(maxWidthPt) || maxWidthPt <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(maxWidthPt), maxWidthPt, "maxWidthPt must be finite and positive.");
        if (!double.IsFinite(maxHeightPt) || maxHeightPt <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(maxHeightPt), maxHeightPt, "maxHeightPt must be finite and positive.");
        if (!double.IsFinite(rotationDegrees))
            throw new ArgumentOutOfRangeException(nameof(rotationDegrees), rotationDegrees, "rotationDegrees must be finite.");

        using PdfReaderDocument src = PdfReaderDocument.Open(pdfBytes, readOptions);
        if (page1Based < 1 || page1Based > src.PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(page1Based), page1Based,
                string.Create(CultureInfo.InvariantCulture, $"Page {page1Based} is outside valid range 1..{src.PageCount}."));
        }

        (byte[] finalBytes, OoxmlImageInfo info, double effOpacity) = PdfPageBuilder.PreparePdfImagePayload(imageBytes, effects);
        double ratio = Math.Min(maxWidthPt / Math.Max(1, info.WidthPx), maxHeightPt / Math.Max(1, info.HeightPx));
        double dw = Math.Max(1.0, info.WidthPx * ratio);
        double dh = Math.Max(1.0, info.HeightPx * ratio);

        int[] allPages = new int[src.PageCount];
        for (int i = 0; i < src.PageCount; i++) allPages[i] = i + 1;

        var stamp = new StampImageSpec(page1Based, xPt, yPt, dw, dh, finalBytes, info, effOpacity, rotationDegrees, flipHorizontal, flipVertical);
        PdfVersion version = src.PdfVersion == "2.0" ? PdfVersion.Pdf20 : PdfVersion.Pdf17;

        const int catalogId = 1, pagesId = 2, infoId = 3;
        var targetObjects = new SortedDictionary<int, byte[]>();
        int nextId = 4;
        var targetPageIds = new List<int>(src.PageCount);

        SubgraphCloner cloner = ImportPages(src, allPages, pagesId, targetObjects, targetPageIds, ref nextId, rotationDeltaByPageIndex: null, stamp);
        Dictionary<string, PdfObject>? extraCatalog = CloneSingleDocCatalogEntries(src, cloner, targetPageIds, includeFullDocumentEntries: true, ref nextId);
        return FinalizeAssembledPdf(
            targetObjects, catalogId, pagesId, infoId, targetPageIds,
            src.Metadata.Title, src.Metadata.Author,
            version, useXrefStream: true, ref nextId,
            subject: src.Metadata.Subject, keywords: src.Metadata.Keywords, extraCatalogEntries: extraCatalog);
    }

    private static byte[] BuildFromSelectedPages(
        PdfReaderDocument src,
        IReadOnlyList<int> pageNumbers1Based,
        PdfVersion version,
        Dictionary<int, int>? rotationDeltaByPageIndex)
    {
        const int catalogId = 1, pagesId = 2, infoId = 3;
        var targetObjects = new SortedDictionary<int, byte[]>();
        int nextId = 4;
        var targetPageIds = new List<int>(pageNumbers1Based.Count);

        bool allPagesPreserved = pageNumbers1Based.Count == src.PageCount;
        SubgraphCloner cloner = ImportPages(src, pageNumbers1Based, pagesId, targetObjects, targetPageIds, ref nextId, rotationDeltaByPageIndex);
        Dictionary<string, PdfObject>? extraCatalog = CloneSingleDocCatalogEntries(src, cloner, targetPageIds, includeFullDocumentEntries: allPagesPreserved, ref nextId);
        return FinalizeAssembledPdf(
            targetObjects, catalogId, pagesId, infoId, targetPageIds,
            src.Metadata.Title, src.Metadata.Author,
            version, useXrefStream: true, ref nextId,
            subject: src.Metadata.Subject, keywords: src.Metadata.Keywords, extraCatalogEntries: extraCatalog);
    }

    private static Dictionary<string, PdfObject>? CloneSingleDocCatalogEntries(
        PdfReaderDocument src,
        SubgraphCloner cloner,
        List<int> targetPageIds,
        bool includeFullDocumentEntries,
        ref int nextId)
    {
        if (src.Catalog is null || targetPageIds.Count == 0) return null;

        int fallbackPageId = targetPageIds[0];
        var extra = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
        ReadOnlySpan<string> safeKeys = ["Metadata", "Lang", "PageLayout", "PageMode", "ViewerPreferences", "OutputIntents", "OCProperties", "MarkInfo"];
        foreach (string key in safeKeys)
        {
            if (src.Catalog.TryGet(key, out PdfObject? val) && val is not null)
            {
                PdfObject cloned = cloner.CloneValue(val, fallbackPageId, ref nextId);
                if (cloned is not PdfNull) extra[key] = cloned;
            }
        }

        if (includeFullDocumentEntries)
        {
            ReadOnlySpan<string> fullDocKeys = ["Outlines", "Names", "AcroForm", "OpenAction"];
            foreach (string key in fullDocKeys)
            {
                if (src.Catalog.TryGet(key, out PdfObject? val) && val is not null)
                {
                    PdfObject cloned = cloner.CloneValue(val, fallbackPageId, ref nextId);
                    if (cloned is not PdfNull) extra[key] = cloned;
                }
            }
        }

        return extra.Count > 0 ? extra : null;
    }

    private static SubgraphCloner ImportPages(
        PdfReaderDocument src,
        IReadOnlyList<int> pageNumbers1Based,
        int targetPagesId,
        SortedDictionary<int, byte[]> targetObjects,
        List<int> targetPageIds,
        ref int nextId,
        Dictionary<int, int>? rotationDeltaByPageIndex,
        StampImageSpec? stamp = null)
    {
        var sourcePageObjNums = new HashSet<int>();
        foreach (int pObj in src.PageObjectNumbers)
            if (pObj > 0) sourcePageObjNums.Add(pObj);

        var sourcePagesTreeObjNums = CollectPagesTreeObjectNumbers(src);

        // Pre-allocate target page IDs so internal page links between imported pages can be remapped accurately
        var sourceToTargetPageId = new Dictionary<int, int>();
        var allocatedPageIds = new int[pageNumbers1Based.Count];
        for (int i = 0; i < pageNumbers1Based.Count; i++)
        {
            int newPageId = nextId++;
            allocatedPageIds[i] = newPageId;
            PdfReaderPage srcPage = src.GetPage(pageNumbers1Based[i]);
            if (srcPage.ObjectNumber > 0)
                sourceToTargetPageId.TryAdd(srcPage.ObjectNumber, newPageId);
        }

        // Per-document object remap cache so shared fonts/images within the same source PDF are emitted once
        var sharedObjectIdMap = new Dictionary<int, int>();
        var cloner = new SubgraphCloner(src, targetObjects, sharedObjectIdMap, sourcePageObjNums, sourcePagesTreeObjNums, sourceToTargetPageId);

        for (int i = 0; i < pageNumbers1Based.Count; i++)
        {
            int pageNum = pageNumbers1Based[i];
            PdfReaderPage srcPage = src.GetPage(pageNum);
            int targetPageId = allocatedPageIds[i];
            targetPageIds.Add(targetPageId);

            int delta = 0;
            if (rotationDeltaByPageIndex is not null && rotationDeltaByPageIndex.TryGetValue(pageNum - 1, out int d))
                delta = d;
            int effRot = NormalizeRotation(srcPage.RotationDegrees + delta);

            var pageEntries = new Dictionary<string, PdfObject>(StringComparer.Ordinal)
            {
                ["Type"] = new PdfName("Page"),
                ["Parent"] = new PdfIndirectRef(targetPagesId),
                ["MediaBox"] = RectToPdfArray(srcPage.MediaBox)
            };

            if (srcPage.CropBox != srcPage.MediaBox)
                pageEntries["CropBox"] = RectToPdfArray(srcPage.CropBox);
            if (effRot != 0)
                pageEntries["Rotate"] = new PdfNumber(effRot, IsInteger: true);

            // Preserve optional geometry boxes & transparency group
            CopyOptionalPageKey(srcPage.PageDict, pageEntries, "BleedBox", cloner, targetPageId, ref nextId);
            CopyOptionalPageKey(srcPage.PageDict, pageEntries, "TrimBox", cloner, targetPageId, ref nextId);
            CopyOptionalPageKey(srcPage.PageDict, pageEntries, "ArtBox", cloner, targetPageId, ref nextId);
            CopyOptionalPageKey(srcPage.PageDict, pageEntries, "Group", cloner, targetPageId, ref nextId);
            CopyOptionalPageKey(srcPage.PageDict, pageEntries, "UserUnit", cloner, targetPageId, ref nextId);

            // Clone effective (merged inherited + local) resources
            pageEntries["Resources"] = cloner.CloneValue(srcPage.EffectiveResources, targetPageId, ref nextId);

            // Clone content stream(s)
            if (srcPage.PageDict.TryGet("Contents", out PdfObject? rawContents) && rawContents is not null)
            {
                pageEntries["Contents"] = cloner.CloneValue(rawContents, targetPageId, ref nextId);
            }

            // Clone annotations (preserving Link /URI, /GoTo, and valid non-orphan widgets)
            if (srcPage.PageDict.TryGet("Annots", out PdfObject? rawAnnots) &&
                src.ResolveArray(rawAnnots) is { Count: > 0 } annotsArr)
            {
                var clonedAnnots = new List<PdfObject>(annotsArr.Count);
                foreach (PdfObject annotItem in annotsArr.Items)
                {
                    PdfObject cloned = cloner.CloneValue(annotItem, targetPageId, ref nextId);
                    if (cloned is not PdfNull) clonedAnnots.Add(cloned);
                }
                if (clonedAnnots.Count > 0)
                    pageEntries["Annots"] = new PdfArray(clonedAnnots);
            }

            if (stamp is not null && pageNum == stamp.Page1Based)
            {
                ApplyStampToClonedPage(src, srcPage, pageEntries, cloner, targetObjects, targetPageId, ref nextId, stamp);
            }

            targetObjects[targetPageId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(pageEntries));
        }

        return cloner;
    }

    private static void ApplyStampToClonedPage(
        PdfReaderDocument src,
        PdfReaderPage srcPage,
        Dictionary<string, PdfObject> pageEntries,
        SubgraphCloner cloner,
        SortedDictionary<int, byte[]> targetObjects,
        int targetPageId,
        ref int nextId,
        StampImageSpec stamp)
    {
        var resEntries = pageEntries.TryGetValue("Resources", out PdfObject? clonedResObj) && clonedResObj is PdfDict clonedRes
            ? new Dictionary<string, PdfObject>(clonedRes.Entries, StringComparer.Ordinal)
            : new Dictionary<string, PdfObject>(StringComparer.Ordinal);

        var gsEntries = CloneSubDictEntries(src, srcPage.EffectiveResources, "ExtGState", cloner, targetPageId, ref nextId);
        var stampSb = new StringBuilder(128);
        bool hasExistingContents = pageEntries.TryGetValue("Contents", out PdfObject? existingContents) && existingContents is not PdfNull;
        if (hasExistingContents)
        {
            stampSb.Append("\nQ\n");
        }

        double boxLeft = srcPage.CropBox.Left;
        double boxBottom = srcPage.CropBox.Bottom;
        double boxH = srcPage.CropBox.Height > 0 ? srcPage.CropBox.Height : srcPage.MediaBox.Height;
        double drawX = boxLeft + stamp.XPt;
        double drawY = boxBottom + boxH - stamp.YPt - stamp.DrawH;
        bool hasTransform = Math.Abs(stamp.RotationDegrees) > 0.01 || stamp.FlipHorizontal || stamp.FlipVertical;
        if (hasTransform)
        {
            double cx = drawX + (stamp.DrawW * 0.5);
            double cy = drawY + (stamp.DrawH * 0.5);
            double rad = -stamp.RotationDegrees * (Math.PI / 180.0);
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            double fx = stamp.FlipHorizontal ? -1.0 : 1.0;
            double fy = stamp.FlipVertical ? -1.0 : 1.0;
            stampSb.Append(CultureInfo.InvariantCulture,
                $"q {PdfWriterEngine.FormatNum(cos)} {PdfWriterEngine.FormatNum(sin)} {PdfWriterEngine.FormatNum(-sin)} {PdfWriterEngine.FormatNum(cos)} {PdfWriterEngine.FormatNum(cx)} {PdfWriterEngine.FormatNum(cy)} cm {PdfWriterEngine.FormatNum(fx)} 0 0 {PdfWriterEngine.FormatNum(fy)} {PdfWriterEngine.FormatNum(-fx * cx)} {PdfWriterEngine.FormatNum(-fy * cy)} cm\n");
        }

        if (stamp.Info.Format == OoxmlImageFormat.Svg)
        {
            var localGs = new Dictionary<int, string>();
            int gsCounter = 1;
            string RegisterSvgOpacity(double opacity)
            {
                double clamped = Math.Clamp(opacity, 0.01, 1.0);
                if (clamped >= 0.999) return "/GS0";
                int key = (int)Math.Round(clamped * 1000.0);
                if (localGs.TryGetValue(key, out string? existingName)) return existingName;
                string candidate = PickUniqueKey(gsEntries, "GSStamp", ref gsCounter);
                gsEntries[candidate] = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
                {
                    ["Type"] = new PdfName("ExtGState"),
                    ["ca"] = new PdfNumber(clamped),
                    ["CA"] = new PdfNumber(clamped)
                });
                string fullName = "/" + candidate;
                localGs[key] = fullName;
                return fullName;
            }

            if (!gsEntries.ContainsKey("GS0"))
            {
                gsEntries["GS0"] = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
                {
                    ["Type"] = new PdfName("ExtGState"),
                    ["ca"] = new PdfNumber(1.0),
                    ["CA"] = new PdfNumber(1.0)
                });
            }

            PdfSvgVectorRenderer.RenderSvg(
                stampSb,
                boxBottom + boxH,
                drawX,
                stamp.YPt,
                stamp.DrawW,
                stamp.DrawH,
                Encoding.UTF8.GetString(stamp.ImageBytes),
                RegisterSvgOpacity);
            resEntries["ExtGState"] = new PdfDict(gsEntries);
        }
        else
        {
            var xoEntries = CloneSubDictEntries(src, srcPage.EffectiveResources, "XObject", cloner, targetPageId, ref nextId);
            int xoIdx = 1;
            string imgKey = PickUniqueKey(xoEntries, "ImStamp", ref xoIdx);
            int imgObjId = PdfWriterEngine.EmitImageXObjects(stamp.ImageBytes, stamp.Info, targetObjects, ref nextId);
            xoEntries[imgKey] = new PdfIndirectRef(imgObjId);
            resEntries["XObject"] = new PdfDict(xoEntries);

            string gsPrefix = string.Empty;
            string gsSuffix = string.Empty;
            if (stamp.Opacity < 0.9999)
            {
                int gsIdx = 1;
                string gsKey = PickUniqueKey(gsEntries, "GSStamp", ref gsIdx);
                gsEntries[gsKey] = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
                {
                    ["Type"] = new PdfName("ExtGState"),
                    ["ca"] = new PdfNumber(stamp.Opacity),
                    ["CA"] = new PdfNumber(stamp.Opacity)
                });
                resEntries["ExtGState"] = new PdfDict(gsEntries);
                gsPrefix = $"/{gsKey} gs ";
                gsSuffix = " ";
            }

            stampSb.Append(CultureInfo.InvariantCulture,
                $"q {gsPrefix}{PdfWriterEngine.FormatNum(stamp.DrawW)} 0 0 {PdfWriterEngine.FormatNum(stamp.DrawH)} {PdfWriterEngine.FormatNum(drawX)} {PdfWriterEngine.FormatNum(drawY)} cm /{imgKey} Do{gsSuffix}Q\n");
        }

        if (hasTransform)
        {
            stampSb.Append("Q\n");
        }

        pageEntries["Resources"] = new PdfDict(resEntries);

        byte[] stampCompressed = PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(stampSb.ToString()));
        int stampStreamId = nextId++;
        targetObjects[stampStreamId] = PdfWriterEngine.BuildStreamObject(
            string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {stampCompressed.Length} >>"),
            stampCompressed);

        if (hasExistingContents)
        {
            byte[] qOpenCompressed = PdfWriterEngine.CompressZlib("q\n"u8.ToArray());
            int qOpenId = nextId++;
            targetObjects[qOpenId] = PdfWriterEngine.BuildStreamObject(
                string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {qOpenCompressed.Length} >>"),
                qOpenCompressed);

            var combined = new List<PdfObject> { new PdfIndirectRef(qOpenId) };
            if (existingContents is PdfArray arr)
            {
                combined.AddRange(arr.Items);
            }
            else if (srcPage.PageDict.TryGet("Contents", out PdfObject? origSrcContents) &&
                     origSrcContents is PdfIndirectRef &&
                     src.ResolveArray(origSrcContents) is { } srcContentsArr)
            {
                for (int ci = 0; ci < srcContentsArr.Count; ci++)
                {
                    PdfObject clonedItem = cloner.CloneValue(srcContentsArr[ci], targetPageId, ref nextId);
                    if (clonedItem is not PdfNull)
                        combined.Add(clonedItem);
                }
            }
            else if (existingContents is not null)
            {
                combined.Add(existingContents);
            }
            combined.Add(new PdfIndirectRef(stampStreamId));
            pageEntries["Contents"] = new PdfArray(combined);
        }
        else
        {
            pageEntries["Contents"] = new PdfIndirectRef(stampStreamId);
        }
    }

    private static Dictionary<string, PdfObject> CloneSubDictEntries(
        PdfReaderDocument src,
        PdfDict srcResources,
        string subDictKey,
        SubgraphCloner cloner,
        int targetPageId,
        ref int nextId)
    {
        var result = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
        if (srcResources.TryGet(subDictKey, out PdfObject? rawSub) && src.ResolveDict(rawSub) is { } subDict)
        {
            foreach (KeyValuePair<string, PdfObject> kvp in subDict.Entries)
            {
                PdfObject cloned = cloner.CloneValue(kvp.Value, targetPageId, ref nextId);
                if (cloned is not PdfNull)
                {
                    result[kvp.Key] = cloned;
                }
            }
        }
        return result;
    }

    private static string PickUniqueKey(Dictionary<string, PdfObject> dict, string prefix, ref int counter)
    {
        while (true)
        {
            string candidate = string.Create(CultureInfo.InvariantCulture, $"{prefix}{counter++}");
            if (!dict.ContainsKey(candidate))
            {
                return candidate;
            }
        }
    }

    private static void CopyOptionalPageKey(
        PdfDict srcDict, Dictionary<string, PdfObject> destEntries, string key,
        SubgraphCloner cloner, int targetPageId, ref int nextId)
    {
        if (srcDict.TryGet(key, out PdfObject? val) && val is not null)
            destEntries[key] = cloner.CloneValue(val, targetPageId, ref nextId);
    }

    private static byte[] FinalizeAssembledPdf(
        SortedDictionary<int, byte[]> objects,
        int catalogId,
        int pagesId,
        int infoId,
        List<int> pageIds,
        string? title,
        string? author,
        PdfVersion version,
        bool useXrefStream,
        ref int nextId,
        string? subject = null,
        string? keywords = null,
        Dictionary<string, PdfObject>? extraCatalogEntries = null)
    {
        var kids = new List<PdfObject>(pageIds.Count);
        foreach (int pid in pageIds) kids.Add(new PdfIndirectRef(pid));

        objects[pagesId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Type"] = new PdfName("Pages"),
            ["Kids"] = new PdfArray(kids),
            ["Count"] = new PdfNumber(pageIds.Count, IsInteger: true)
        }));

        var catalogEntries = new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Type"] = new PdfName("Catalog"),
            ["Pages"] = new PdfIndirectRef(pagesId)
        };
        if (extraCatalogEntries is not null)
        {
            foreach (KeyValuePair<string, PdfObject> kvp in extraCatalogEntries)
            {
                if (kvp.Key is not ("Type" or "Pages"))
                    catalogEntries[kvp.Key] = kvp.Value;
            }
        }
        objects[catalogId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(catalogEntries));

        var infoEntries = new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Producer"] = PdfObjectSerializer.CreatePdfTextString("Morion.Document 1.4.0"),
            ["Creator"] = PdfObjectSerializer.CreatePdfTextString("Morion.Document"),
            ["CreationDate"] = PdfObjectSerializer.CreatePdfTextString("D:20260101000000Z"),
            ["ModDate"] = PdfObjectSerializer.CreatePdfTextString("D:20260101000000Z")
        };
        if (!string.IsNullOrWhiteSpace(title)) infoEntries["Title"] = PdfObjectSerializer.CreatePdfTextString(title);
        if (!string.IsNullOrWhiteSpace(author)) infoEntries["Author"] = PdfObjectSerializer.CreatePdfTextString(author);
        if (!string.IsNullOrWhiteSpace(subject)) infoEntries["Subject"] = PdfObjectSerializer.CreatePdfTextString(subject);
        if (!string.IsNullOrWhiteSpace(keywords)) infoEntries["Keywords"] = PdfObjectSerializer.CreatePdfTextString(keywords);
        objects[infoId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(infoEntries));

        bool actualXrefStream = version == PdfVersion.Pdf20 || useXrefStream;
        return PdfWriterEngine.AssemblePdfBinary(objects, catalogId, infoId, version, actualXrefStream, useObjectStreams: actualXrefStream, ref nextId);
    }

    internal static HashSet<int> CollectPagesTreeObjectNumbers(PdfReaderDocument src)
    {
        var set = new HashSet<int>();
        if (src.Catalog?.GetRef("Pages") is { } rootPagesRef)
            WalkPagesIds(src, rootPagesRef.ObjectNumber, set);
        return set;
    }

    private static void WalkPagesIds(PdfReaderDocument src, int objId, HashSet<int> set)
    {
        if (objId <= 0 || !set.Add(objId)) return;
        if (src.ResolveObject(objId) is not PdfDict dict) return;
        if (!string.Equals(dict.GetName("Type"), "Pages", StringComparison.Ordinal))
        {
            set.Remove(objId);
            return;
        }
        if (dict.TryGet("Kids", out PdfObject? rawKids) && src.ResolveArray(rawKids) is { } kids)
        {
            foreach (PdfObject kid in kids.Items)
            {
                if (kid is PdfIndirectRef kr) WalkPagesIds(src, kr.ObjectNumber, set);
            }
        }
    }

    internal static PdfArray RectToPdfArray(PdfRect rect) => new(
    [
        new PdfNumber(rect.Left),
        new PdfNumber(rect.Bottom),
        new PdfNumber(rect.Right),
        new PdfNumber(rect.Top)
    ]);

    private static int NormalizeRotation(int deg) => ((deg % 360) + 360) % 360;

    internal sealed class SubgraphCloner(
        PdfReaderDocument src,
        SortedDictionary<int, byte[]> targetObjects,
        Dictionary<int, int> idMap,
        HashSet<int> sourcePageObjNums,
        HashSet<int> sourcePagesTreeObjNums,
        Dictionary<int, int> sourceToTargetPageId)
    {
        private const int MaxDepth = 48;

        public PdfObject CloneValue(PdfObject obj, int currentTargetPageId, ref int nextId, int depth = 0)
        {
            if (depth > MaxDepth) return PdfNull.Instance;
            switch (obj)
            {
                case PdfIndirectRef iref:
                    return CloneIndirectRef(iref.ObjectNumber, currentTargetPageId, ref nextId, depth);
                case PdfArray arr:
                {
                    var items = new List<PdfObject>(arr.Count);
                    for (int i = 0; i < arr.Count; i++)
                        items.Add(CloneValue(arr[i], currentTargetPageId, ref nextId, depth + 1));
                    return new PdfArray(items);
                }
                case PdfDict dict:
                    return CloneDict(dict, currentTargetPageId, ref nextId, depth + 1);
                default:
                    return obj;
            }
        }

        private PdfObject CloneIndirectRef(int origId, int currentTargetPageId, ref int nextId, int depth)
        {
            if (origId <= 0 || sourcePagesTreeObjNums.Contains(origId))
                return PdfNull.Instance;

            if (sourcePageObjNums.Contains(origId))
            {
                return sourceToTargetPageId.TryGetValue(origId, out int mappedPageId)
                    ? new PdfIndirectRef(mappedPageId)
                    : PdfNull.Instance;
            }

            if (idMap.TryGetValue(origId, out int existingId))
                return new PdfIndirectRef(existingId);

            PdfObject? resolved = src.ResolveObject(origId);
            if (resolved is null) return PdfNull.Instance;

            int newId = nextId++;
            idMap[origId] = newId;

            if (resolved is PdfStream stm)
            {
                int localNextId = nextId;
                targetObjects[newId] = PdfObjectSerializer.SerializeStreamFromReader(
                    src,
                    stm,
                    val => CloneValue(val, currentTargetPageId, ref localNextId, depth + 1));
                nextId = localNextId;
            }
            else
            {
                PdfObject clonedObj = CloneValue(resolved, currentTargetPageId, ref nextId, depth + 1);
                targetObjects[newId] = PdfObjectSerializer.SerializeObjectBytes(clonedObj);
            }

            return new PdfIndirectRef(newId);
        }

        private PdfDict CloneDict(PdfDict dict, int currentTargetPageId, ref int nextId, int depth)
        {
            var entries = new Dictionary<string, PdfObject>(dict.Entries.Count, StringComparer.Ordinal);
            bool isAnnot = string.Equals(dict.GetName("Type"), "Annot", StringComparison.Ordinal);

            foreach (KeyValuePair<string, PdfObject> kvp in dict.Entries)
            {
                if (isAnnot && kvp.Key == "P")
                {
                    entries["P"] = new PdfIndirectRef(currentTargetPageId);
                    continue;
                }

                PdfObject cloned = CloneValue(kvp.Value, currentTargetPageId, ref nextId, depth);
                if (cloned is not PdfNull)
                    entries[kvp.Key] = cloned;
            }

            return new PdfDict(entries);
        }
    }
}
