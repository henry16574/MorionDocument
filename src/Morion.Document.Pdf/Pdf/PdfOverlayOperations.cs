using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure-managed PDF composition operations for file attachments (<c>/EmbeddedFiles</c> &amp; <c>/AF</c>),
/// multi-page <c>Overlay</c>/<c>Underlay</c> Form XObject layering, and <c>StampContainer</c>.
/// </summary>
internal static class PdfOverlayOperations
{
    internal static (int? NamesObjId, List<int>? AfIds) EmitAttachmentsObjects(
        IReadOnlyList<PdfFileAttachment> attachments,
        SortedDictionary<int, byte[]> objects,
        ref int nextId,
        List<(string FileName, int FileSpecId)>? mergeExisting = null)
    {
        (int? namesId, _, List<int>? afIds) = EmitAttachmentsObjectsWithTree(attachments, objects, ref nextId, mergeExisting);
        return (namesId, afIds);
    }

    private static (int? NamesObjId, int? EfTreeObjId, List<int>? AfIds) EmitAttachmentsObjectsWithTree(
        IReadOnlyList<PdfFileAttachment> attachments,
        SortedDictionary<int, byte[]> objects,
        ref int nextId,
        List<(string FileName, int FileSpecId)>? mergeExisting = null)
    {
        if (attachments.Count == 0 && (mergeExisting is null || mergeExisting.Count == 0))
            return (null, null, null);

        var fileSpecs = new List<(string FileName, int FileSpecId)>();
        if (mergeExisting is not null)
            fileSpecs.AddRange(mergeExisting);

        var afIds = new List<int>(attachments.Count + (mergeExisting?.Count ?? 0));
        if (mergeExisting is not null)
            foreach (var ex in mergeExisting) afIds.Add(ex.FileSpecId);

        foreach (PdfFileAttachment att in attachments)
        {
            byte[] compressed = PdfWriterEngine.CompressZlib(att.Data);
            string formattedMime = PdfAcroFormWriter.FormatPdfName(string.IsNullOrWhiteSpace(att.MimeType) ? "application/octet-stream" : att.MimeType.Trim());
            string dateStr = (att.CreationDate ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
                .ToUniversalTime()
                .ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

            int efStreamId = nextId++;
            objects[efStreamId] = PdfWriterEngine.BuildStreamObject(
                string.Create(CultureInfo.InvariantCulture,
                    $"<< /Type /EmbeddedFile /Subtype {formattedMime} /Filter /FlateDecode /Length {compressed.Length} /Params << /Size {att.Data.Length} /CreationDate (D:{dateStr}Z) /ModDate (D:{dateStr}Z) >> >>"),
                compressed);

            int fsId = nextId++;
            var fsEntries = new Dictionary<string, PdfObject>(StringComparer.Ordinal)
            {
                ["Type"] = new PdfName("Filespec"),
                ["F"] = PdfObjectSerializer.CreatePdfTextString(att.FileName),
                ["UF"] = PdfObjectSerializer.CreatePdfTextString(att.FileName),
                ["EF"] = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
                {
                    ["F"] = new PdfIndirectRef(efStreamId),
                    ["UF"] = new PdfIndirectRef(efStreamId)
                }),
                ["AFRelationship"] = new PdfName(att.Relationship.ToString())
            };
            if (!string.IsNullOrWhiteSpace(att.Description))
                fsEntries["Desc"] = PdfObjectSerializer.CreatePdfTextString(att.Description);

            objects[fsId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(fsEntries));
            fileSpecs.Add((att.FileName, fsId));
            afIds.Add(fsId);
        }

        // Lexicographic order required by PDF Name Tree spec
        fileSpecs.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.FileName, b.FileName));

        var treeNames = new List<PdfObject>(fileSpecs.Count * 2);
        foreach (var (name, id) in fileSpecs)
        {
            treeNames.Add(PdfObjectSerializer.CreatePdfTextString(name));
            treeNames.Add(new PdfIndirectRef(id));
        }

        int efTreeId = nextId++;
        objects[efTreeId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Names"] = new PdfArray(treeNames)
        }));

        int namesId = nextId++;
        objects[namesId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["EmbeddedFiles"] = new PdfIndirectRef(efTreeId)
        }));

        return (namesId, efTreeId, afIds);
    }

    public static byte[] AddAttachments(
        byte[] pdfBytes,
        IReadOnlyList<PdfFileAttachment> attachments,
        PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(attachments);
        if (attachments.Count == 0) return (byte[])pdfBytes.Clone();

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOptions);
        SortedDictionary<int, byte[]> objects = PdfOverlaySupport.CloneAllNonMetaObjects(doc, out int nextId);
        int catalogId = doc.CatalogObjectNumber > 0 ? doc.CatalogObjectNumber : (doc.Trailer.GetRef("Root")?.ObjectNumber ?? 1);
        PdfDict? catalog = doc.Catalog;
        if (catalog is null)
            throw new InvalidDataException("Source PDF does not contain a valid Catalog dictionary.");

        // Collect existing attachments if present
        var existingSpecs = new List<(string FileName, int FileSpecId)>();
        if (catalog.TryGet("Names", out PdfObject? rawNames) &&
            doc.ResolveDict(rawNames) is { } namesDict &&
            namesDict.TryGet("EmbeddedFiles", out PdfObject? rawEf) &&
            doc.ResolveDict(rawEf) is { } efTree)
        {
            CollectNameTreeEntries(doc, efTree, existingSpecs);
        }

        (int? newNamesId, int? efTreeObjId, List<int>? afIds) = EmitAttachmentsObjectsWithTree(attachments, objects, ref nextId, existingSpecs);

        var catEntries = new Dictionary<string, PdfObject>(catalog.Entries, StringComparer.Ordinal);
        if (newNamesId.HasValue)
        {
            if (efTreeObjId.HasValue &&
                catEntries.TryGetValue("Names", out PdfObject? oldNamesRaw) &&
                doc.ResolveDict(oldNamesRaw) is { } oldNames)
            {
                var mergedNames = new Dictionary<string, PdfObject>(oldNames.Entries, StringComparer.Ordinal)
                {
                    ["EmbeddedFiles"] = new PdfIndirectRef(efTreeObjId.Value)
                };
                int mergedNamesId = nextId++;
                objects[mergedNamesId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(mergedNames));
                catEntries["Names"] = new PdfIndirectRef(mergedNamesId);
            }
            else
            {
                catEntries["Names"] = new PdfIndirectRef(newNamesId.Value);
            }
        }

        if (afIds is { Count: > 0 })
        {
            var afItems = new List<PdfObject>(afIds.Count);
            foreach (int id in afIds) afItems.Add(new PdfIndirectRef(id));
            catEntries["AF"] = new PdfArray(afItems);
        }

        objects[catalogId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(catEntries));
        return PdfOverlaySupport.FinalizeFullRewrite(doc, objects, ref nextId);
    }

    public static IReadOnlyList<PdfFileAttachment> ReadAttachments(byte[] pdfBytes, PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOptions);
        var list = new List<PdfFileAttachment>();
        PdfDict? catalog = doc.Catalog;
        if (catalog is null) return list;

        var seenIds = new HashSet<int>();
        if (catalog.TryGet("Names", out PdfObject? rawNames) &&
            doc.ResolveDict(rawNames) is { } namesDict &&
            namesDict.TryGet("EmbeddedFiles", out PdfObject? rawEf) &&
            doc.ResolveDict(rawEf) is { } efTree)
        {
            var refs = new List<(string FileName, int FileSpecId)>();
            CollectNameTreeEntries(doc, efTree, refs);
            foreach (var (name, fsId) in refs)
            {
                if (!seenIds.Add(fsId)) continue;
                if (doc.ResolveObject(fsId) is PdfDict fsDict)
                    ReadSingleAttachment(doc, fsDict, name, list);
            }
        }

        if (catalog.TryGet("AF", out PdfObject? rawAf) && doc.ResolveArray(rawAf) is { } afArr)
        {
            foreach (PdfObject item in afArr.Items)
            {
                if (item is PdfIndirectRef iref && seenIds.Add(iref.ObjectNumber) && doc.ResolveObject(iref.ObjectNumber) is PdfDict fsDict)
                {
                    string fname = fsDict.GetString("UF") ?? fsDict.GetString("F") ?? $"attachment_{iref.ObjectNumber}";
                    ReadSingleAttachment(doc, fsDict, fname, list);
                }
            }
        }

        return list;
    }

    private static void ReadSingleAttachment(PdfReaderDocument doc, PdfDict fsDict, string fallbackName, List<PdfFileAttachment> output)
    {
        string fileName = fsDict.GetString("UF") ?? fsDict.GetString("F") ?? fallbackName;
        string? desc = fsDict.GetString("Desc");
        string? relName = fsDict.GetName("AFRelationship");
        PdfAttachmentRelationship rel = Enum.TryParse<PdfAttachmentRelationship>(relName, ignoreCase: true, out var parsed)
            ? parsed : PdfAttachmentRelationship.Unspecified;

        if (!fsDict.TryGet("EF", out PdfObject? rawEf) || doc.ResolveDict(rawEf) is not { } efDict)
            return;

        PdfObject? streamObj = efDict.TryGet("UF", out PdfObject? ufStm) ? ufStm : (efDict.TryGet("F", out PdfObject? fStm) ? fStm : null);
        if (streamObj is PdfIndirectRef efRef && doc.ResolveObject(efRef.ObjectNumber) is PdfStream stm)
        {
            byte[] data = doc.GetStreamBytes(stm);
            string mime = stm.Dict.GetName("Subtype")?.Replace("#2F", "/", StringComparison.OrdinalIgnoreCase) ?? "application/octet-stream";
            output.Add(new PdfFileAttachment(fileName, data, mime, desc, rel));
        }
    }

    private static void CollectNameTreeEntries(
        PdfReaderDocument doc,
        PdfDict node,
        List<(string FileName, int FileSpecId)> output,
        HashSet<int>? visitedObjIds = null,
        int depth = 0)
    {
        if (depth > 32)
            return;
        if (node.TryGet("Names", out PdfObject? rawNames) && doc.ResolveArray(rawNames) is { } arr)
        {
            for (int i = 0; i + 1 < arr.Count; i += 2)
            {
                string? name = (arr[i] as PdfString)?.ToDecodedText();
                if (name is not null && arr[i + 1] is PdfIndirectRef iref)
                    output.Add((name, iref.ObjectNumber));
            }
        }
        if (node.TryGet("Kids", out PdfObject? rawKids) && doc.ResolveArray(rawKids) is { } kids)
        {
            visitedObjIds ??= [];
            foreach (PdfObject kid in kids.Items)
            {
                if (kid is PdfIndirectRef kr && visitedObjIds.Add(kr.ObjectNumber) &&
                    doc.ResolveObject(kr.ObjectNumber) is PdfDict kidDict)
                {
                    CollectNameTreeEntries(doc, kidDict, output, visitedObjIds, depth + 1);
                }
            }
        }
    }

    public static byte[] ApplyPageLayer(
        byte[] targetPdfBytes,
        byte[] layerPdfBytes,
        bool asOverlay,
        PdfPageLayerOptions? options = null,
        PdfReadOptions? targetReadOptions = null,
        PdfReadOptions? layerReadOptions = null)
    {
        ArgumentNullException.ThrowIfNull(targetPdfBytes);
        ArgumentNullException.ThrowIfNull(layerPdfBytes);

        PdfPageLayerOptions opts = options ?? new PdfPageLayerOptions();
        using PdfReaderDocument targetDoc = PdfReaderDocument.Open(targetPdfBytes, targetReadOptions);
        using PdfReaderDocument layerDoc = PdfReaderDocument.Open(layerPdfBytes, layerReadOptions);
        if (targetDoc.PageCount == 0 || layerDoc.PageCount == 0)
            return (byte[])targetPdfBytes.Clone();

        SortedDictionary<int, byte[]> objects = PdfOverlaySupport.CloneAllNonMetaObjects(targetDoc, out int nextId);
        HashSet<int> layerPageObjs = [.. layerDoc.PageObjectNumbers.Where(id => id > 0)];
        HashSet<int> layerPagesTreeObjs = PdfDocumentOperations.CollectPagesTreeObjectNumbers(layerDoc);
        var cloner = new PdfDocumentOperations.SubgraphCloner(layerDoc, objects, new Dictionary<int, int>(), layerPageObjs, layerPagesTreeObjs, new Dictionary<int, int>());

        HashSet<int>? targetIndexSet = opts.TargetPageIndices is { Length: > 0 } ? [.. opts.TargetPageIndices] : null;
        double clampedOpacity = Math.Clamp(opts.Opacity, 0.01, 1.0);

        for (int pIdx = 0; pIdx < targetDoc.PageCount; pIdx++)
        {
            if (targetIndexSet is not null && !targetIndexSet.Contains(pIdx)) continue;
            int layerIdx = ResolveLayerPageIndex(pIdx, layerDoc.PageCount, opts.RepeatMode);
            if (layerIdx < 0) continue;

            PdfReaderPage targetPage = targetDoc.GetPage(pIdx + 1);
            PdfReaderPage layerPage = layerDoc.GetPage(layerIdx + 1);
            int targetPageId = targetPage.ObjectNumber > 0
                ? targetPage.ObjectNumber
                : throw new InvalidDataException("Target PDF page missing object reference.");

            byte[] layerRawStream = DecodeCombinedPageContents(layerDoc, layerPage);
            PdfObject clonedLayerResources = cloner.CloneValue(layerPage.EffectiveResources, targetPageId, ref nextId);

            int formId = nextId++;
            PdfRect box = layerPage.CropBox;
            byte[] compressedForm = PdfWriterEngine.CompressZlib(layerRawStream);
            var formDict = new Dictionary<string, PdfObject>(StringComparer.Ordinal)
            {
                ["Type"] = new PdfName("XObject"),
                ["Subtype"] = new PdfName("Form"),
                ["BBox"] = PdfDocumentOperations.RectToPdfArray(box),
                ["Resources"] = clonedLayerResources,
                ["Filter"] = new PdfName("FlateDecode"),
                ["Length"] = new PdfNumber(compressedForm.Length, IsInteger: true)
            };
            objects[formId] = PdfWriterEngine.BuildStreamObject(
                Encoding.Latin1.GetString(PdfObjectSerializer.SerializeObjectBytes(new PdfDict(formDict))),
                compressedForm);

            double sx = targetPage.CropBox.Width / Math.Max(1.0, box.Width);
            double sy = targetPage.CropBox.Height / Math.Max(1.0, box.Height);
            double tx = targetPage.CropBox.Left - box.Left * sx;
            double ty = targetPage.CropBox.Bottom - box.Bottom * sy;

            var pageEntries = new Dictionary<string, PdfObject>(targetPage.PageDict.Entries, StringComparer.Ordinal);
            var resEntries = new Dictionary<string, PdfObject>(targetPage.EffectiveResources.Entries, StringComparer.Ordinal);
            var xobjEntries = (resEntries.TryGetValue("XObject", out PdfObject? rx) && targetDoc.ResolveDict(rx) is { } xd)
                ? new Dictionary<string, PdfObject>(xd.Entries, StringComparer.Ordinal)
                : new Dictionary<string, PdfObject>(StringComparer.Ordinal);
            string formKey = PickUniqueName(xobjEntries, "MLayer");
            xobjEntries[formKey] = new PdfIndirectRef(formId);
            resEntries["XObject"] = new PdfDict(xobjEntries);

            string gsPrefix = string.Empty;
            if (clampedOpacity < 0.999)
            {
                var gsEntries = (resEntries.TryGetValue("ExtGState", out PdfObject? rgs) && targetDoc.ResolveDict(rgs) is { } gd)
                    ? new Dictionary<string, PdfObject>(gd.Entries, StringComparer.Ordinal)
                    : new Dictionary<string, PdfObject>(StringComparer.Ordinal);
                string gsKey = PickUniqueName(gsEntries, "GSLayer");
                gsEntries[gsKey] = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
                {
                    ["Type"] = new PdfName("ExtGState"),
                    ["ca"] = new PdfNumber(clampedOpacity),
                    ["CA"] = new PdfNumber(clampedOpacity)
                });
                resEntries["ExtGState"] = new PdfDict(gsEntries);
                gsPrefix = $"/{gsKey} gs ";
            }
            pageEntries["Resources"] = new PdfDict(resEntries);

            string drawLayer = string.Create(CultureInfo.InvariantCulture,
                $"q {gsPrefix}{PdfWriterEngine.FormatNum(sx)} 0 0 {PdfWriterEngine.FormatNum(sy)} {PdfWriterEngine.FormatNum(tx)} {PdfWriterEngine.FormatNum(ty)} cm /{formKey} Do Q\n");
            int layerInvokeId = EmitCompressedContentStream(drawLayer, objects, ref nextId);

            WrapPageContentsWithLayer(targetDoc, targetPage, pageEntries, layerInvokeId, asOverlay, objects, ref nextId);
            objects[targetPageId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(pageEntries));
        }

        return PdfOverlaySupport.FinalizeFullRewrite(targetDoc, objects, ref nextId);
    }

    public static byte[] StampContainer(
        byte[] pdfBytes,
        int pageNumber1Based,
        PdfRect rectTopDownPt,
        Action<PdfLayoutContainer> configure,
        PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(configure);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageNumber1Based);

        var normalizedRect = rectTopDownPt.Normalized();
        double stampW = Math.Max(8.0, normalizedRect.Width);
        double stampH = Math.Max(8.0, normalizedRect.Height);

        byte[] syntheticPdf = new PdfDocumentBuilder()
            .WithPageSize(new PdfPageSize(stampW, stampH))
            .WithMargins(0.0)
            .WithFooter(string.Empty, includePageNumbers: false)
            .Compose(configure)
            .ToBytes();

        using PdfReaderDocument targetDoc = PdfReaderDocument.Open(pdfBytes, readOptions);
        if (pageNumber1Based > targetDoc.PageCount)
            throw new ArgumentOutOfRangeException(nameof(pageNumber1Based), pageNumber1Based, "Page number out of range.");

        using PdfReaderDocument stampDoc = PdfReaderDocument.Open(syntheticPdf);
        SortedDictionary<int, byte[]> objects = PdfOverlaySupport.CloneAllNonMetaObjects(targetDoc, out int nextId);
        PdfReaderPage targetPage = targetDoc.GetPage(pageNumber1Based);
        PdfReaderPage stampPage = stampDoc.GetPage(1);
        int targetPageId = targetPage.ObjectNumber;

        var cloner = new PdfDocumentOperations.SubgraphCloner(
            stampDoc, objects, new Dictionary<int, int>(),
            [.. stampDoc.PageObjectNumbers.Where(id => id > 0)],
            PdfDocumentOperations.CollectPagesTreeObjectNumbers(stampDoc),
            new Dictionary<int, int>());

        byte[] stampBytes = DecodeCombinedPageContents(stampDoc, stampPage);
        PdfObject clonedRes = cloner.CloneValue(stampPage.EffectiveResources, targetPageId, ref nextId);

        int formId = nextId++;
        byte[] compressedForm = PdfWriterEngine.CompressZlib(stampBytes);
        var formDict = new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Type"] = new PdfName("XObject"),
            ["Subtype"] = new PdfName("Form"),
            ["BBox"] = new PdfArray([new PdfNumber(0), new PdfNumber(0), new PdfNumber(stampW), new PdfNumber(stampH)]),
            ["Resources"] = clonedRes,
            ["Filter"] = new PdfName("FlateDecode"),
            ["Length"] = new PdfNumber(compressedForm.Length, IsInteger: true)
        };
        objects[formId] = PdfWriterEngine.BuildStreamObject(
            Encoding.Latin1.GetString(PdfObjectSerializer.SerializeObjectBytes(new PdfDict(formDict))),
            compressedForm);

        var pageEntries = new Dictionary<string, PdfObject>(targetPage.PageDict.Entries, StringComparer.Ordinal);
        var resEntries = new Dictionary<string, PdfObject>(targetPage.EffectiveResources.Entries, StringComparer.Ordinal);
        var xobjEntries = (resEntries.TryGetValue("XObject", out PdfObject? rx) && targetDoc.ResolveDict(rx) is { } xd)
            ? new Dictionary<string, PdfObject>(xd.Entries, StringComparer.Ordinal)
            : new Dictionary<string, PdfObject>(StringComparer.Ordinal);
        string formKey = PickUniqueName(xobjEntries, "MStampC");
        xobjEntries[formKey] = new PdfIndirectRef(formId);
        resEntries["XObject"] = new PdfDict(xobjEntries);
        pageEntries["Resources"] = new PdfDict(resEntries);

        double pdfX = targetPage.CropBox.Left + normalizedRect.Left;
        double pdfY = targetPage.CropBox.Top - normalizedRect.Top;
        string drawStamp = string.Create(CultureInfo.InvariantCulture,
            $"q 1 0 0 1 {PdfWriterEngine.FormatNum(pdfX)} {PdfWriterEngine.FormatNum(pdfY)} cm /{formKey} Do Q\n");
        int drawId = EmitCompressedContentStream(drawStamp, objects, ref nextId);

        WrapPageContentsWithLayer(targetDoc, targetPage, pageEntries, drawId, asOverlay: true, objects, ref nextId);
        objects[targetPageId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(pageEntries));

        return PdfOverlaySupport.FinalizeFullRewrite(targetDoc, objects, ref nextId);
    }

    private static int ResolveLayerPageIndex(int targetIndex, int layerCount, PdfLayerRepeatMode mode) => mode switch
    {
        PdfLayerRepeatMode.ExactPagesOnly => targetIndex < layerCount ? targetIndex : -1,
        PdfLayerRepeatMode.RepeatLast => Math.Min(targetIndex, layerCount - 1),
        _ => targetIndex % layerCount
    };

    private static byte[] DecodeCombinedPageContents(PdfReaderDocument doc, PdfReaderPage page)
    {
        if (!page.PageDict.TryGet("Contents", out PdfObject? raw) || raw is null)
            return [];
        if (raw is PdfIndirectRef iref && doc.ResolveObject(iref.ObjectNumber) is PdfStream single)
            return doc.GetStreamBytes(single);
        if (doc.ResolveArray(raw) is { } arr)
        {
            using var ms = new MemoryStream();
            foreach (PdfObject item in arr.Items)
            {
                if (item is PdfIndirectRef sr && doc.ResolveObject(sr.ObjectNumber) is PdfStream part)
                {
                    byte[] bytes = doc.GetStreamBytes(part);
                    ms.Write(bytes);
                    ms.WriteByte((byte)'\n');
                }
            }
            return ms.ToArray();
        }
        return [];
    }

    private static void WrapPageContentsWithLayer(
        PdfReaderDocument doc, PdfReaderPage page, Dictionary<string, PdfObject> pageEntries,
        int layerStreamId, bool asOverlay, SortedDictionary<int, byte[]> objects, ref int nextId)
    {
        var list = new List<PdfObject>();
        int qOpenId = EmitCompressedContentStream("q\n", objects, ref nextId);
        int qCloseId = EmitCompressedContentStream("\nQ\n", objects, ref nextId);

        if (!asOverlay) list.Add(new PdfIndirectRef(layerStreamId));
        list.Add(new PdfIndirectRef(qOpenId));
        if (pageEntries.TryGetValue("Contents", out PdfObject? existing) && existing is not null)
        {
            if (doc.ResolveArray(existing) is { } arr) list.AddRange(arr.Items);
            else list.Add(existing);
        }
        list.Add(new PdfIndirectRef(qCloseId));
        if (asOverlay) list.Add(new PdfIndirectRef(layerStreamId));

        pageEntries["Contents"] = new PdfArray(list);
    }

    private static int EmitCompressedContentStream(string opText, SortedDictionary<int, byte[]> objects, ref int nextId)
    {
        byte[] compressed = PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(opText));
        int id = nextId++;
        objects[id] = PdfWriterEngine.BuildStreamObject(
            string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {compressed.Length} >>"),
            compressed);
        return id;
    }

    private static string PickUniqueName(Dictionary<string, PdfObject> dict, string prefix)
    {
        int i = 1;
        while (dict.ContainsKey(string.Create(CultureInfo.InvariantCulture, $"{prefix}{i}"))) i++;
        return string.Create(CultureInfo.InvariantCulture, $"{prefix}{i}");
    }
}
