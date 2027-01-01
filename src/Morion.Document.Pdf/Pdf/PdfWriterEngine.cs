using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Morion.Document.Media;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf;

internal sealed record PdfImageResource(string ResourceName, byte[] Bytes, OoxmlImageInfo Info);

internal sealed record RenderedPdfPage(
    double WidthPt,
    double HeightPt,
    string ContentStream,
    IReadOnlyList<PdfImageResource> Images,
    IReadOnlyList<(string Name, double Opacity)> ExtGStates,
    IReadOnlyList<PdfFormFieldDefinition> FormFields,
    IReadOnlyList<PdfLinkAnnotation> LinkAnnotations,
    IReadOnlyList<(string Name, string DictionaryBody)>? Shadings = null,
    StringBuilder? ContentStreamBuilder = null);

/// <summary>
/// Pure managed PDF 1.7 / 2.0 binary writer supporting Cross-Reference Streams (/Type /XRef),
/// Object Streams (/Type /ObjStm), XMP Metadata, PDF/A-2b conformance (/OutputIntents),
/// multi-font TrueType subset embedding (CIDFontType2 + /Identity-H), CJK fallback (/MSung-Light + /ToUnicode),
/// document outlines (/Outlines), clickable link annotations (/URI &amp; /GoTo), write-time AES encryption,
/// interactive AcroForms, JPEG/PNG/BMP images, and vector graphics.
/// </summary>
internal static partial class PdfWriterEngine
{
    private static readonly byte[] CachedF1ObjBytes = AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
    private static readonly byte[] CachedF2ObjBytes = AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
    private static readonly byte[] CachedF3ObjBytes = AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>");
    private static readonly byte[] CachedF4ObjBytes = AsciiBytes("<< /Type /Font /Subtype /Type0 /BaseFont /MSung-Light /Encoding /UniCNS-UTF16-H /DescendantFonts [ 9 0 R ] /ToUnicode 11 0 R >>");
    private static readonly byte[] CachedF4CidObjBytes = AsciiBytes("<< /Type /Font /Subtype /CIDFontType0 /BaseFont /MSung-Light /CIDSystemInfo << /Registry (Adobe) /Ordering (CNS1) /Supplement 0 >> /FontDescriptor 10 0 R /DW 1000 >>");
    private static readonly byte[] CachedF4DescObjBytes = AsciiBytes("<< /Type /FontDescriptor /FontName /MSung-Light /Flags 4 /FontBBox [-250 -250 1000 900] /ItalicAngle 0 /Ascent 880 /Descent -120 /CapHeight 700 /StemV 80 >>");
    private static readonly Lazy<byte[]> CachedF4ToUnicodeStreamObjBytes = new(static () =>
    {
        byte[] compressed = CompressZlib(PdfEmbeddedFontManager.BuildUniCnsToUnicodeCMap());
        return BuildStreamObject(
            string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {compressed.Length} >>"),
            compressed);
    }, isThreadSafe: true);

    [ThreadStatic]
    private static PdfEmbeddedFontManager? t_activeFontManager;
    [ThreadStatic]
    private static bool t_requireEmbeddedFonts;

    internal readonly ref struct FontManagerScope(PdfEmbeddedFontManager? previous, bool previousRequireEmbedded)
    {
        public void Dispose()
        {
            t_activeFontManager = previous;
            t_requireEmbeddedFonts = previousRequireEmbedded;
        }
    }

    internal static FontManagerScope UseActiveFontManager(PdfEmbeddedFontManager? manager, bool requireEmbeddedFonts = false)
    {
        PdfEmbeddedFontManager? prev = t_activeFontManager;
        bool prevReq = t_requireEmbeddedFonts;
        t_activeFontManager = manager;
        t_requireEmbeddedFonts = requireEmbeddedFonts;
        return new FontManagerScope(prev, prevReq);
    }

    public static byte[] Write(PdfDocumentBuilder document)
    {
        ArgumentNullException.ThrowIfNull(document);
        ValidateConformanceDocumentConstraints(document);

        PdfFontFamilyRegistry fontRegistry = PdfFontFamilyRegistry.Create(
            document.EmbeddedFontBytes,
            document.AutoSystemFontEmbedding,
            document.RegisteredFonts,
            requireEmbeddedFonts: document.PdfAConformanceEnabled || document.PdfUaConformanceEnabled);
        PdfEmbeddedFontManager fontMgr = fontRegistry.FallbackCjkManager;

        List<RenderedPdfPage> pages;
        List<PdfBookmarkItem> autoBookmarks;
        PdfStructureTreeBuilder? structTree;
        using (UseActiveFontManager(fontMgr, document.PdfAConformanceEnabled || document.PdfUaConformanceEnabled))
        {
            pages = PdfCanvasRenderer.RenderDocument(document, fontRegistry, out autoBookmarks, out structTree);
        }

        if (pages.Count == 0)
        {
            pages.Add(new RenderedPdfPage(document.DefaultPageSize.WidthPt, document.DefaultPageSize.HeightPt, string.Empty, [], [], [], []));
        }

        var pageBuilders = new StringBuilder?[pages.Count];
        for (int p = 0; p < pages.Count; p++)
            pageBuilders[p] = pages[p].ContentStreamBuilder;

        const int catalogId = 1, pagesId = 2, infoId = 3, metadataId = 4;
        const int f1Id = 5, f2Id = 6, f3Id = 7, f4Id = 8, cidFontId = 9, fontDescId = 10, f4ToUnicodeId = 11;
        var objects = new SortedDictionary<int, byte[]>();
        int nextId = 12;

        bool isPdfA1 = document.PdfAConformanceLevel is PdfAConformanceLevel.PdfA1b or PdfAConformanceLevel.PdfA1a;
        bool isPdfA4 = document.PdfAConformanceLevel is PdfAConformanceLevel.PdfA4 or PdfAConformanceLevel.PdfA4f or PdfAConformanceLevel.PdfA4e;
        int effectiveInfoId = isPdfA4 ? 0 : infoId;
        List<int> pageObjectIds;
        int? ocPropertiesId;
        PdfAcroFormWriter.AcroFormEmitResult? acroResult;
        try
        {
        if (!isPdfA4)
            objects[infoId] = BuildInfoObjectBytes(document.Metadata);
        bool emitRichXmp = document.PdfAConformanceEnabled || document.PdfUaConformanceEnabled || document.FacturXMetadata is not null;
        objects[metadataId] = emitRichXmp
            ? PdfA2bConformanceHelper.BuildPdfA2bXmpMetadataStreamObject(
                document.Metadata,
                document.PdfAConformanceLevel,
                document.PdfUaConformanceEnabled,
                document.FacturXMetadata,
                document.PdfUaConformanceLevelValue)
            : BuildXmpMetadataStreamObject(document.Metadata);
        objects[f1Id] = CachedF1ObjBytes;
        objects[f2Id] = CachedF2ObjBytes;
        objects[f3Id] = CachedF3ObjBytes;
        objects[f4ToUnicodeId] = CachedF4ToUnicodeStreamObjBytes.Value;
        objects[f4Id] = CachedF4ObjBytes;
        objects[cidFontId] = CachedF4CidObjBytes;
        objects[fontDescId] = CachedF4DescObjBytes;

        var extraFonts = new List<(string ResourceName, int ObjId)>();
        if (fontRegistry.UsedItalicType1)
        {
            int f6Id = nextId++;
            objects[f6Id] = AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Oblique /Encoding /WinAnsiEncoding >>");
            extraFonts.Add(("/F6", f6Id));
        }
        if (fontRegistry.UsedBoldItalicType1)
        {
            int f7Id = nextId++;
            objects[f7Id] = AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-BoldOblique /Encoding /WinAnsiEncoding >>");
            extraFonts.Add(("/F7", f7Id));
        }

        bool requireEmbeddedFonts = document.PdfAConformanceEnabled || document.PdfUaConformanceEnabled;
        bool hasAnyFormFields = false;
        for (int p = 0; p < pages.Count; p++)
        {
            if (pages[p].FormFields.Count > 0)
            {
                hasAnyFormFields = true;
                break;
            }
        }

        bool willUseF5 = fontMgr.HasEmbeddedFont &&
                         (fontMgr.HasUsedGlyphs || AnyFormFieldNeedsEmbeddedFont(pages, fontMgr) ||
                          (requireEmbeddedFonts && (fontRegistry.GetUsedCustomFaces().Count == 0 || hasAnyFormFields)));
        if (willUseF5 && !fontMgr.HasUsedGlyphs)
            fontMgr.RegisterCodePoint(' ');
        int? f5Id = willUseF5 ? nextId++ : null;

        var customFaceIds = new List<(PdfFontFaceSlot Slot, int ObjId)>();
        foreach (PdfFontFaceSlot slot in fontRegistry.GetUsedCustomFaces())
        {
            int cId = nextId++;
            customFaceIds.Add((slot, cId));
            extraFonts.Add((slot.ResourceName, cId));
        }

        pageObjectIds = new List<int>(pages.Count);
        for (int i = 0; i < pages.Count; i++) pageObjectIds.Add(nextId++);

        Dictionary<string, (string ResourceName, int OcgObjId)> ocLayerResources;
        (ocPropertiesId, ocLayerResources) =
            PdfOptionalContentOperations.EmitOcProperties(document.OptionalLayers, objects, ref nextId);

        using (UseActiveFontManager(fontMgr, requireEmbeddedFonts: requireEmbeddedFonts))
        {
            acroResult = PdfAcroFormWriter.EmitAcroForm(pages, pageObjectIds, f1Id, f2Id, f3Id, f4Id, f5Id, objects, ref nextId, requireEmbeddedFonts);
        }

        if (f5Id.HasValue)
            EmitEmbeddedFontObjects(fontMgr, f5Id.Value, objects, ref nextId);

        foreach ((PdfFontFaceSlot slot, int objId) in customFaceIds)
            EmitEmbeddedFontObjects(slot.Manager, objId, objects, ref nextId);

        // Merge explicit document-level links into per-page link lists
        var linksByPage = new Dictionary<int, List<PdfLinkAnnotation>>();
        for (int pIdx = 0; pIdx < pages.Count; pIdx++)
        {
            if (pages[pIdx].LinkAnnotations.Count > 0)
                linksByPage[pIdx] = [.. pages[pIdx].LinkAnnotations];
        }
        foreach (PdfLinkAnnotationDefinition extLink in document.ExplicitLinks)
        {
            int pIdx = Math.Clamp(extLink.PageNumber1Based - 1, 0, pages.Count - 1);
            if (!linksByPage.TryGetValue(pIdx, out List<PdfLinkAnnotation>? list))
            {
                list = [];
                linksByPage[pIdx] = list;
            }
            list.Add(new PdfLinkAnnotation(pIdx, extLink.Rect, extLink.Uri, extLink.TargetPageNumber1Based));
        }

        var imageCache = new Dictionary<string, int>(StringComparer.Ordinal);
        bool pruneStdFonts = document.PdfAConformanceEnabled || document.PdfUaConformanceEnabled;
        for (int pageIdx = 0; pageIdx < pages.Count; pageIdx++)
        {
            RenderedPdfPage page = pages[pageIdx];
            var pageImages = new List<(string Name, int ObjId)>();
            foreach (PdfImageResource img in page.Images)
            {
                string hash = Convert.ToHexString(SHA256.HashData(img.Bytes));
                if (!imageCache.TryGetValue(hash, out int imgObjId))
                {
                    imgObjId = EmitImageXObjectsWithOptions(img.Bytes, img.Info, document.ImageCompressionOptions, objects, ref nextId, flattenAlphaToWhite: isPdfA1);
                    imageCache[hash] = imgObjId;
                }
                pageImages.Add((img.ResourceName, imgObjId));
            }

            byte[] contentCompressed;
            bool usedF1 = !pruneStdFonts, usedF2 = !pruneStdFonts, usedF3 = !pruneStdFonts, usedF4 = !pruneStdFonts;
            StringBuilder? contentSb = pageBuilders[pageIdx];
            if (contentSb is not null)
            {
                pageBuilders[pageIdx] = null;
                try
                {
                    contentCompressed = CompressLatin1BuilderZlib(
                        contentSb, pruneStdFonts,
                        ref usedF1, ref usedF2, ref usedF3, ref usedF4);
                }
                finally
                {
                    PdfStreamBuilderPool.Return(contentSb);
                }
            }
            else
            {
                if (pruneStdFonts && page.ContentStream.Length > 0)
                {
                    usedF1 = page.ContentStream.Contains("/F1 ", StringComparison.Ordinal);
                    usedF2 = page.ContentStream.Contains("/F2 ", StringComparison.Ordinal);
                    usedF3 = page.ContentStream.Contains("/F3 ", StringComparison.Ordinal);
                    usedF4 = page.ContentStream.Contains("/F4 ", StringComparison.Ordinal);
                }
                contentCompressed = CompressLatin1Zlib(page.ContentStream);
            }

            int contentId = nextId++;
            objects[contentId] = BuildStreamObject(
                string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {contentCompressed.Length} >>"),
                contentCompressed);

            List<int>? pageAnnots = null;
            if (acroResult is not null && acroResult.PageAnnotObjectIds.TryGetValue(pageIdx, out List<int>? formAnnots))
                pageAnnots = [.. formAnnots];

            if (linksByPage.TryGetValue(pageIdx, out List<PdfLinkAnnotation>? pageLinks) && pageLinks.Count > 0)
            {
                pageAnnots ??= [];
                foreach (PdfLinkAnnotation link in pageLinks)
                {
                    int linkObjId = EmitLinkAnnotationObject(link, pageObjectIds, objects, ref nextId);
                    if (linkObjId > 0) pageAnnots.Add(linkObjId);
                }
            }

            objects[pageObjectIds[pageIdx]] = BuildPageObjectBytes(
                pagesId, page.WidthPt, page.HeightPt, contentId,
                f1Id, f2Id, f3Id, f4Id, f5Id, extraFonts,
                page.ExtGStates, pageImages, pageAnnots, page.Shadings, objects, ref nextId,
                structParentsIndex: structTree is not null ? pageIdx : null,
                optionalLayerResources: ocLayerResources,
                pruneUnusedStandardFonts: pruneStdFonts,
                usedF1: usedF1, usedF2: usedF2, usedF3: usedF3, usedF4: usedF4,
                prohibitTransparency: isPdfA1);
        }
        }
        finally
        {
            for (int p = 0; p < pageBuilders.Length; p++)
            {
                StringBuilder? leftover = pageBuilders[p];
                if (leftover is not null)
                {
                    pageBuilders[p] = null;
                    PdfStreamBuilderPool.Return(leftover);
                }
            }
        }

        var kidsSb = new StringBuilder();
        for (int i = 0; i < pageObjectIds.Count; i++)
        {
            if (i > 0) kidsSb.Append(' ');
            kidsSb.Append(pageObjectIds[i].ToString(CultureInfo.InvariantCulture)).Append(" 0 R");
        }
        objects[pagesId] = AsciiBytes(string.Create(CultureInfo.InvariantCulture, $"<< /Type /Pages /Kids [ {kidsSb} ] /Count {pageObjectIds.Count} >>"));

        // Document Outlines / Bookmarks
        var allBookmarks = new List<PdfBookmarkItem>(autoBookmarks.Count + document.ExplicitBookmarks.Count);
        allBookmarks.AddRange(autoBookmarks);
        allBookmarks.AddRange(document.ExplicitBookmarks);
        int? outlinesId = allBookmarks.Count > 0
            ? EmitOutlinesTree(allBookmarks, pageObjectIds, objects, ref nextId)
            : null;

        int? outputIntentId = document.PdfAConformanceEnabled
            ? PdfA2bConformanceHelper.EmitSrgbOutputIntent(objects, ref nextId)
            : null;

        (int? namesId, List<int>? afIds) = PdfOverlayOperations.EmitAttachmentsObjects(document.Attachments, objects, ref nextId);
        bool usePdf20Ns = document.PdfUaConformanceLevelValue == PdfUaConformanceLevel.PdfUa2 ||
                          document.PdfVersionValue == PdfVersion.Pdf20;
        int? structTreeRootId = structTree?.EmitObjects(pageObjectIds, objects, ref nextId, usePdf20Ns);

        var catalogSb = new StringBuilder(224);
        catalogSb.Append(CultureInfo.InvariantCulture, $"<< /Type /Catalog /Pages {pagesId} 0 R /Metadata {metadataId} 0 R");
        if (structTreeRootId.HasValue)
        {
            catalogSb.Append(CultureInfo.InvariantCulture, $" /StructTreeRoot {structTreeRootId.Value} 0 R /MarkInfo << /Marked true >>");
            catalogSb.Append(" /Lang ").Append(FormatPdfLiteralString(document.DocumentLanguageTag ?? "en-US"));
            catalogSb.Append(" /ViewerPreferences << /DisplayDocTitle true >>");
        }
        if (acroResult is not null)
            catalogSb.Append(CultureInfo.InvariantCulture, $" /AcroForm {acroResult.AcroFormObjectId} 0 R");
        if (outlinesId.HasValue)
            catalogSb.Append(CultureInfo.InvariantCulture, $" /Outlines {outlinesId.Value} 0 R /PageMode /UseOutlines");
        if (outputIntentId.HasValue)
            catalogSb.Append(CultureInfo.InvariantCulture, $" /OutputIntents [ {outputIntentId.Value} 0 R ]");
        if (ocPropertiesId.HasValue)
            catalogSb.Append(CultureInfo.InvariantCulture, $" /OCProperties {ocPropertiesId.Value} 0 R");
        if (namesId.HasValue)
            catalogSb.Append(CultureInfo.InvariantCulture, $" /Names {namesId.Value} 0 R");
        if (afIds is { Count: > 0 })
        {
            catalogSb.Append(" /AF [");
            foreach (int fsId in afIds) catalogSb.Append(CultureInfo.InvariantCulture, $" {fsId} 0 R");
            catalogSb.Append(" ]");
        }
        catalogSb.Append(" >>");
        objects[catalogId] = AsciiBytes(catalogSb.ToString());

        bool useXrefStream = document.PdfVersionValue == PdfVersion.Pdf20 ||
                             (document.PdfVersionValue != PdfVersion.Pdf14 && document.UseXrefStreamValue);
        bool useObjStm = useXrefStream && document.UseObjectStreamsValue;
        byte[] rawPdf = AssemblePdfBinary(objects, catalogId, effectiveInfoId, document.PdfVersionValue, useXrefStream, useObjStm, ref nextId, document.EncryptionOptions);
        return document.LinearizationEnabled ? PdfLinearizer.Linearize(rawPdf) : rawPdf;
    }

    internal static void EmitEmbeddedFontObjects(
        PdfEmbeddedFontManager fontMgr, int type0ObjId, SortedDictionary<int, byte[]> objects, ref int nextId)
    {
        PdfEmbeddedFontArtifacts art = fontMgr.BuildEmbeddedFontArtifacts();
        int cidId = nextId++;
        int descId = nextId++;
        int toUnicodeId = nextId++;
        int fontFile2Id = nextId++;

        byte[] toUnicodeCompressed = CompressZlib(art.ToUnicodeCMapBytes);
        objects[toUnicodeId] = BuildStreamObject(
            string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {toUnicodeCompressed.Length} >>"),
            toUnicodeCompressed);
        objects[fontFile2Id] = BuildStreamObject(art.BuildFontFile2StreamDict(), art.CompressedFontFile2Bytes);
        objects[descId] = AsciiBytes(art.BuildFontDescriptorDict(fontFile2Id));
        objects[cidId] = AsciiBytes(art.BuildCidFontDict(descId));
        objects[type0ObjId] = AsciiBytes(art.BuildType0FontDict(cidId, toUnicodeId));
    }

    internal static byte[] AssemblePdfBinary(
        SortedDictionary<int, byte[]> objects, int catalogId, int infoId,
        PdfVersion version, bool useXrefStream, bool useObjectStreams, ref int nextId,
        PdfEncryptionOptions? encryptionOptions = null)
    {
        int estimatedBytes = 1024;
        foreach (byte[] val in objects.Values)
            estimatedBytes += val.Length + 24;
        using var ms = new PooledPdfByteStream(Math.Max(8192, estimatedBytes));
        WriteHeader(ms, version);

        string fileIdHex = ComputeDeterministicFileIdHex(objects, version);
        PdfWriteEncryptor? encryptor = null;
        int? encryptObjId = null;
        if (encryptionOptions is not null)
        {
            byte[] fileIdBytes = Convert.FromHexString(fileIdHex);
            encryptor = PdfWriteEncryptor.Create(encryptionOptions, fileIdBytes);
            encryptObjId = nextId++;
            objects[encryptObjId.Value] = encryptor.BuildEncryptDictionaryBytes();
        }

        string encRefPart = encryptObjId.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $" /Encrypt {encryptObjId.Value} 0 R")
            : string.Empty;

        string infoRefPart = infoId > 0
            ? string.Create(CultureInfo.InvariantCulture, $" /Info {infoId} 0 R")
            : string.Empty;

        if (!useXrefStream)
        {
            int maxObjId = 0;
            foreach (int id in objects.Keys) if (id > maxObjId) maxObjId = id;
            var offsets = new long[maxObjId + 1];
            foreach (KeyValuePair<int, byte[]> kvp in objects)
            {
                byte[] body = (encryptor is not null && kvp.Key != encryptObjId)
                    ? encryptor.EncryptUncompressedObjectBytes(kvp.Key, kvp.Value)
                    : kvp.Value;
                offsets[kvp.Key] = ms.Position;
                WriteIndirectObject(ms, kvp.Key, body);
            }

            long xrefPos = ms.Position;
            WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"xref\n0 {maxObjId + 1}\n0000000000 65535 f \n"));
            for (int id = 1; id <= maxObjId; id++)
            {
                WriteAscii(ms, offsets[id] > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"{offsets[id]:D10} 00000 n \n")
                    : "0000000000 65535 f \n");
            }

            WriteAscii(ms, string.Create(CultureInfo.InvariantCulture,
                $"trailer\n<< /Size {maxObjId + 1} /Root {catalogId} 0 R{infoRefPart}{encRefPart} /ID [ <{fileIdHex}> <{fileIdHex}> ] >>\nstartxref\n{xrefPos}\n%%EOF\n"));
            return ms.ToArrayExact();
        }

        var xrefEntries = new Dictionary<int, (byte Type, uint Field2, ushort Field3)>();
        var packable = new List<(int Id, byte[] Body)>();

        foreach (KeyValuePair<int, byte[]> kvp in objects)
        {
            bool isStream = ContainsStreamMarker(kvp.Value);
            bool mustStayUncompressed = isStream || kvp.Key == catalogId || kvp.Key == infoId || kvp.Key == encryptObjId;
            if (useObjectStreams && !mustStayUncompressed)
            {
                packable.Add((kvp.Key, kvp.Value));
            }
            else
            {
                byte[] body = (encryptor is not null && kvp.Key != encryptObjId)
                    ? encryptor.EncryptUncompressedObjectBytes(kvp.Key, kvp.Value)
                    : kvp.Value;
                xrefEntries[kvp.Key] = (1, (uint)ms.Position, 0);
                WriteIndirectObject(ms, kvp.Key, body);
            }
        }

        const int chunkSize = 100;
        for (int start = 0; start < packable.Count; start += chunkSize)
        {
            int count = Math.Min(chunkSize, packable.Count - start);
            int objStmId = nextId++;
            var headerSb = new StringBuilder(count * 12);
            using var bodyMs = new PooledPdfByteStream(count * 64);

            for (int i = 0; i < count; i++)
            {
                (int id, byte[] body) = packable[start + i];
                if (i > 0) headerSb.Append(' ');
                headerSb.Append(CultureInfo.InvariantCulture, $"{id} {bodyMs.Position}");
                bodyMs.Write(body);
                bodyMs.WriteByte((byte)'\n');
                xrefEntries[id] = (2, (uint)objStmId, (ushort)i);
            }
            headerSb.Append('\n');

            int headerLen = headerSb.Length;
            int bodyLen = (int)bodyMs.Length;
            int rawStmLen = headerLen + bodyLen;
            byte[] rentedStm = ArrayPool<byte>.Shared.Rent(rawStmLen);
            byte[] compressedStm;
            try
            {
                int hdrOffset = 0;
                foreach (ReadOnlyMemory<char> chunk in headerSb.GetChunks())
                    hdrOffset += Encoding.ASCII.GetBytes(chunk.Span, rentedStm.AsSpan(hdrOffset));
                bodyMs.WrittenSpan.CopyTo(rentedStm.AsSpan(headerLen));
                compressedStm = CompressZlib(rentedStm.AsSpan(0, rawStmLen));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rentedStm);
            }
            byte[] finalStm = encryptor is not null
                ? encryptor.EncryptObjectStreamPayload(objStmId, compressedStm)
                : compressedStm;

            byte[] objStmBytes = BuildStreamObject(
                string.Create(CultureInfo.InvariantCulture,
                    $"<< /Type /ObjStm /N {count} /First {headerLen} /Filter /FlateDecode /Length {finalStm.Length} >>"),
                finalStm);
            xrefEntries[objStmId] = (1, (uint)ms.Position, 0);
            WriteIndirectObject(ms, objStmId, objStmBytes);
        }

        int xrefObjId = nextId++;
        int totalSize = xrefObjId + 1;
        long xrefStreamPos = ms.Position;
        xrefEntries[0] = (0, 0, 65535);
        xrefEntries[xrefObjId] = (1, (uint)xrefStreamPos, 0);

        int rawXrefLen = totalSize * 7;
        byte[] rentedXref = ArrayPool<byte>.Shared.Rent(rawXrefLen);
        byte[] compressedXref;
        try
        {
            Span<byte> rawXref = rentedXref.AsSpan(0, rawXrefLen);
            for (int id = 0; id < totalSize; id++)
            {
                int off = id * 7;
                if (xrefEntries.TryGetValue(id, out (byte Type, uint Field2, ushort Field3) entry))
                {
                    rawXref[off] = entry.Type;
                    BinaryPrimitives.WriteUInt32BigEndian(rawXref.Slice(off + 1, 4), entry.Field2);
                    BinaryPrimitives.WriteUInt16BigEndian(rawXref.Slice(off + 5, 2), entry.Field3);
                }
                else
                {
                    rawXref[off] = 0;
                    BinaryPrimitives.WriteUInt32BigEndian(rawXref.Slice(off + 1, 4), 0);
                    BinaryPrimitives.WriteUInt16BigEndian(rawXref.Slice(off + 5, 2), 65535);
                }
            }

            compressedXref = CompressZlib(rawXref);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rentedXref);
        }
        string xrefDict = string.Create(CultureInfo.InvariantCulture,
            $"<< /Type /XRef /Size {totalSize} /W [ 1 4 2 ] /Index [ 0 {totalSize} ] /Root {catalogId} 0 R{infoRefPart}{encRefPart} /ID [ <{fileIdHex}> <{fileIdHex}> ] /Filter /FlateDecode /Length {compressedXref.Length} >>");
        WriteIndirectObject(ms, xrefObjId, BuildStreamObject(xrefDict, compressedXref));
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"startxref\n{xrefStreamPos}\n%%EOF\n"));
        return ms.ToArrayExact();
    }

    private static int EmitLinkAnnotationObject(
        PdfLinkAnnotation link,
        List<int> pageObjectIds,
        SortedDictionary<int, byte[]> objects,
        ref int nextId)
    {
        if (!string.IsNullOrWhiteSpace(link.Uri))
        {
            int id = nextId++;
            objects[id] = AsciiBytes(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Annot /Subtype /Link /Rect {link.Rect.ToPdfArrayString()} /Border [ 0 0 0 ] /A << /Type /Action /S /URI /URI {FormatPdfMetadataString(link.Uri)} >> >>"));
            return id;
        }

        if (link.TargetPage1Based.HasValue && pageObjectIds.Count > 0)
        {
            int targetIdx = Math.Clamp(link.TargetPage1Based.Value - 1, 0, pageObjectIds.Count - 1);
            int targetPageObjId = pageObjectIds[targetIdx];
            int id = nextId++;
            objects[id] = AsciiBytes(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Annot /Subtype /Link /Rect {link.Rect.ToPdfArrayString()} /Border [ 0 0 0 ] /A << /Type /Action /S /GoTo /D [ {targetPageObjId} 0 R /Fit ] >> >>"));
            return id;
        }

        return -1;
    }

    private sealed class OutlineNode(int objId, string title, int pageObjId, int level)
    {
        public int ObjId { get; } = objId;
        public string Title { get; } = title;
        public int PageObjId { get; } = pageObjId;
        public int Level { get; } = level;
        public int ParentObjId { get; set; }
        public List<OutlineNode> Children { get; } = [];
    }

    private static int EmitOutlinesTree(
        List<PdfBookmarkItem> bookmarks,
        List<int> pageObjectIds,
        SortedDictionary<int, byte[]> objects,
        ref int nextId)
    {
        int rootId = nextId++;
        var rootChildren = new List<OutlineNode>();
        var stack = new Stack<OutlineNode>();

        foreach (PdfBookmarkItem bm in bookmarks)
        {
            int targetIdx = Math.Clamp(bm.PageNumber1Based - 1, 0, pageObjectIds.Count - 1);
            var node = new OutlineNode(nextId++, bm.Title, pageObjectIds[targetIdx], bm.Level);

            while (stack.Count > 0 && stack.Peek().Level >= node.Level)
                stack.Pop();

            if (stack.Count == 0)
            {
                node.ParentObjId = rootId;
                rootChildren.Add(node);
            }
            else
            {
                OutlineNode parent = stack.Peek();
                node.ParentObjId = parent.ObjId;
                parent.Children.Add(node);
            }

            stack.Push(node);
        }

        int totalCount = EmitOutlineSiblings(rootChildren, objects);
        objects[rootId] = AsciiBytes(string.Create(CultureInfo.InvariantCulture,
            $"<< /Type /Outlines /First {rootChildren[0].ObjId} 0 R /Last {rootChildren[^1].ObjId} 0 R /Count {totalCount} >>"));
        return rootId;
    }

    private static int EmitOutlineSiblings(List<OutlineNode> siblings, SortedDictionary<int, byte[]> objects)
    {
        int totalDescendants = 0;
        for (int i = 0; i < siblings.Count; i++)
        {
            OutlineNode node = siblings[i];
            int childCount = node.Children.Count > 0 ? EmitOutlineSiblings(node.Children, objects) : 0;
            totalDescendants += 1 + childCount;

            var sb = new StringBuilder(160);
            sb.Append(CultureInfo.InvariantCulture,
                $"<< /Title {FormatPdfMetadataString(node.Title)} /Parent {node.ParentObjId} 0 R");
            if (i > 0) sb.Append(CultureInfo.InvariantCulture, $" /Prev {siblings[i - 1].ObjId} 0 R");
            if (i + 1 < siblings.Count) sb.Append(CultureInfo.InvariantCulture, $" /Next {siblings[i + 1].ObjId} 0 R");
            if (node.Children.Count > 0)
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $" /First {node.Children[0].ObjId} 0 R /Last {node.Children[^1].ObjId} 0 R /Count {childCount}");
            }
            sb.Append(CultureInfo.InvariantCulture, $" /Dest [ {node.PageObjId} 0 R /Fit ] >>");
            objects[node.ObjId] = AsciiBytes(sb.ToString());
        }
        return totalDescendants;
    }

    private static bool AnyFormFieldNeedsEmbeddedFont(IReadOnlyList<RenderedPdfPage> pages, PdfEmbeddedFontManager fontMgr)
    {
        foreach (RenderedPdfPage page in pages)
        {
            foreach (PdfFormFieldDefinition f in page.FormFields)
            {
                if (HasEncodableNonAscii(f.Value, fontMgr) || HasEncodableNonAscii(f.Name, fontMgr)) return true;
                foreach (PdfFormOption opt in f.Options)
                    if (HasEncodableNonAscii(opt.DisplayLabel, fontMgr)) return true;
            }
        }
        return false;
    }

    private static bool HasEncodableNonAscii(string? text, PdfEmbeddedFontManager fontMgr)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (Rune r in text.EnumerateRunes())
            if (r.Value >= 0x80 && fontMgr.CanEncodeChar(r.Value)) return true;
        return false;
    }

    private static bool ContainsStreamMarker(byte[] objBytes) =>
        objBytes.AsSpan().IndexOf("\nstream\n"u8) >= 0;

    private static ReadOnlySpan<byte> BinaryHeaderComment => [(byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n'];

    private static void WriteHeader(Stream ms, PdfVersion version)
    {
        WriteAscii(ms, version switch
        {
            PdfVersion.Pdf14 => "%PDF-1.4\n",
            PdfVersion.Pdf20 => "%PDF-2.0\n",
            _ => "%PDF-1.7\n"
        });
        ms.Write(BinaryHeaderComment);
    }

    private static void WriteIndirectObject(Stream ms, int objId, byte[] body)
    {
        Span<byte> hdr = stackalloc byte[24];
        Utf8Formatter.TryFormat(objId, hdr, out int written);
        " 0 obj\n"u8.CopyTo(hdr[written..]);
        ms.Write(hdr[..(written + 7)]);
        ms.Write(body);
        ms.Write("\nendobj\n"u8);
    }

    private static string ComputeDeterministicFileIdHex(SortedDictionary<int, byte[]> objects, PdfVersion version)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hasher.AppendData(AsciiBytes(version.ToHeaderVersion()));
        Span<byte> idBuf = stackalloc byte[4];
        foreach (KeyValuePair<int, byte[]> kvp in objects)
        {
            BinaryPrimitives.WriteInt32BigEndian(idBuf, kvp.Key);
            hasher.AppendData(idBuf);
            hasher.AppendData(kvp.Value);
        }
        return Convert.ToHexString(hasher.GetHashAndReset().AsSpan(0, 16));
    }

    internal static int EmitImageXObjects(byte[] bytes, OoxmlImageInfo info, SortedDictionary<int, byte[]> objects, ref int nextId)
    {
        if (info.Format == OoxmlImageFormat.Jpeg)
        {
            int jpegId = nextId++;
            string dict = string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /XObject /Subtype /Image /Width {info.WidthPx} /Height {info.HeightPx} /ColorSpace /{DetectJpegColorSpace(bytes)} /BitsPerComponent 8 /Filter /DCTDecode /Length {bytes.Length} >>");
            objects[jpegId] = BuildStreamObject(dict, bytes);
            return jpegId;
        }

        if ((info.Format is OoxmlImageFormat.Png or OoxmlImageFormat.Bmp or OoxmlImageFormat.WebP) &&
            PureManagedImageCodec.TryDecodePngOrBmp(bytes, out DecodedRgbaImage? decoded) &&
            decoded.Width > 0 && decoded.Height > 0 &&
            (long)decoded.Width * decoded.Height * 4L <= decoded.RgbaPixels.Length)
        {
            int pixelCount = decoded.Width * decoded.Height;
            byte[] rgb = new byte[pixelCount * 3], rgba = decoded.RgbaPixels;
            for (int p = 0; p < pixelCount; p++)
            {
                int si = p * 4, di = p * 3;
                rgb[di] = rgba[si]; rgb[di + 1] = rgba[si + 1]; rgb[di + 2] = rgba[si + 2];
            }

            byte[] rgbZlib = CompressZlib(rgb);
            string smaskRef = string.Empty;
            if (decoded.HasNonOpaqueAlpha)
            {
                byte[] alpha = new byte[pixelCount];
                for (int p = 0; p < pixelCount; p++) alpha[p] = rgba[p * 4 + 3];
                byte[] alphaZlib = CompressZlib(alpha);
                int smaskId = nextId++;
                objects[smaskId] = BuildStreamObject(string.Create(CultureInfo.InvariantCulture,
                    $"<< /Type /XObject /Subtype /Image /Width {decoded.Width} /Height {decoded.Height} /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode /Length {alphaZlib.Length} >>"), alphaZlib);
                smaskRef = string.Create(CultureInfo.InvariantCulture, $" /SMask {smaskId} 0 R");
            }

            int imgId = nextId++;
            objects[imgId] = BuildStreamObject(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /XObject /Subtype /Image /Width {decoded.Width} /Height {decoded.Height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode{smaskRef} /Length {rgbZlib.Length} >>"), rgbZlib);
            return imgId;
        }

        byte[] fallbackZlib = CompressZlib([240, 240, 240]);
        int fallbackId = nextId++;
        objects[fallbackId] = BuildStreamObject(string.Create(CultureInfo.InvariantCulture,
            $"<< /Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {fallbackZlib.Length} >>"), fallbackZlib);
        return fallbackId;
    }

    private static string DetectJpegColorSpace(ReadOnlySpan<byte> data)
    {
        int offset = 2;
        while (offset < data.Length - 1)
        {
            while (offset < data.Length && data[offset] != 0xFF) offset++;
            while (offset < data.Length && data[offset] == 0xFF) offset++;
            if (offset >= data.Length) break;
            byte marker = data[offset++];
            if (marker == 0x00 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD8)) continue;
            if (marker == 0xD9 || marker == 0xDA || offset > data.Length - 2) break;
            int len = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
            if (len < 2 || len > data.Length - offset) break;
            bool isSof = (marker >= 0xC0 && marker <= 0xC3) || (marker >= 0xC5 && marker <= 0xC7) ||
                         (marker >= 0xC9 && marker <= 0xCB) || (marker >= 0xCD && marker <= 0xCF);
            if (isSof && len >= 8) return data[offset + 7] switch { 1 => "DeviceGray", 4 => "DeviceCMYK", _ => "DeviceRGB" };
            offset += len;
        }
        return "DeviceRGB";
    }

    private static byte[] BuildInfoObjectBytes(DocumentMetadata meta)
    {
        var sb = new StringBuilder("<< /Producer (Morion.Document 1.15.0) /Creator (Morion.Document) /CreationDate (D:20260101000000Z) /ModDate (D:20260101000000Z)");
        AppendInfoField(sb, "Title", meta.TitleValue);
        AppendInfoField(sb, "Author", meta.AuthorValue);
        AppendInfoField(sb, "Subject", meta.SubjectValue);
        AppendInfoField(sb, "Keywords", meta.KeywordsValue);
        sb.Append(" >>");
        return AsciiBytes(sb.ToString());
    }

    private static byte[] BuildXmpMetadataStreamObject(DocumentMetadata meta)
    {
        string Esc(string? s) => string.IsNullOrEmpty(s) ? string.Empty
            : s.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);
        string xmp =
            "<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n" +
            "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">" +
            "<rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\">" +
            $"<dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">{Esc(meta.TitleValue)}</rdf:li></rdf:Alt></dc:title>" +
            $"<dc:creator><rdf:Seq><rdf:li>{Esc(meta.AuthorValue)}</rdf:li></rdf:Seq></dc:creator>" +
            $"<dc:description><rdf:Alt><rdf:li xml:lang=\"x-default\">{Esc(meta.SubjectValue)}</rdf:li></rdf:Alt></dc:description>" +
            $"<pdf:Keywords>{Esc(meta.KeywordsValue)}</pdf:Keywords><pdf:Producer>Morion.Document 1.15.0</pdf:Producer>" +
            "<xmp:CreatorTool>Morion.Document</xmp:CreatorTool><xmp:CreateDate>2026-01-01T00:00:00Z</xmp:CreateDate><xmp:ModifyDate>2026-01-01T00:00:00Z</xmp:ModifyDate>" +
            "</rdf:Description></rdf:RDF></x:xmpmeta>\n<?xpacket end=\"w\"?>";
        byte[] xmpBytes = Encoding.UTF8.GetBytes(xmp);
        return BuildStreamObject(string.Create(CultureInfo.InvariantCulture,
            $"<< /Type /Metadata /Subtype /XML /Length {xmpBytes.Length} >>"), xmpBytes);
    }

    private static void AppendInfoField(StringBuilder sb, string key, string? value)
    {
        if (!string.IsNullOrEmpty(value)) sb.Append(" /").Append(key).Append(' ').Append(FormatPdfMetadataString(value));
    }

    private static byte[] BuildPageObjectBytes(
        int pagesId, double widthPt, double heightPt, int contentId,
        int f1Id, int f2Id, int f3Id, int f4Id, int? f5Id,
        List<(string ResourceName, int ObjId)> extraFonts,
        IReadOnlyList<(string Name, double Opacity)> extGStates,
        List<(string Name, int ObjId)> pageImages,
        List<int>? annotObjIds,
        IReadOnlyList<(string Name, string DictionaryBody)>? shadings,
        SortedDictionary<int, byte[]> objects,
        ref int nextId,
        int? structParentsIndex = null,
        IReadOnlyDictionary<string, (string ResourceName, int OcgObjId)>? optionalLayerResources = null,
        bool pruneUnusedStandardFonts = false,
        bool usedF1 = true,
        bool usedF2 = true,
        bool usedF3 = true,
        bool usedF4 = true,
        bool prohibitTransparency = false)
    {
        bool keepAllStd = !pruneUnusedStandardFonts;
        bool keepF1 = keepAllStd || usedF1;
        bool keepF2 = keepAllStd || usedF2;
        bool keepF3 = keepAllStd || usedF3;
        bool keepF4 = keepAllStd || usedF4;
        if (!keepF1 && !keepF2 && !keepF3 && !keepF4 && !f5Id.HasValue && extraFonts.Count == 0 && !pruneUnusedStandardFonts)
            keepF1 = true;

        var fontSb = new StringBuilder(96);
        fontSb.Append("<<");
        if (keepF1) fontSb.Append(CultureInfo.InvariantCulture, $" /F1 {f1Id} 0 R");
        if (keepF2) fontSb.Append(CultureInfo.InvariantCulture, $" /F2 {f2Id} 0 R");
        if (keepF3) fontSb.Append(CultureInfo.InvariantCulture, $" /F3 {f3Id} 0 R");
        if (keepF4) fontSb.Append(CultureInfo.InvariantCulture, $" /F4 {f4Id} 0 R");
        if (f5Id.HasValue) fontSb.Append(CultureInfo.InvariantCulture, $" /F5 {f5Id.Value} 0 R");
        for (int i = 0; i < extraFonts.Count; i++)
            fontSb.Append(CultureInfo.InvariantCulture, $" {extraFonts[i].ResourceName} {extraFonts[i].ObjId} 0 R");
        fontSb.Append(" >>");

        var sb = new StringBuilder(256);
        string gs1Def = prohibitTransparency
            ? string.Empty
            : " /GS1 << /Type /ExtGState /ca 0.20 /CA 0.20 >>";
        sb.Append(CultureInfo.InvariantCulture,
            $"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [ 0 0 {FormatNum(widthPt)} {FormatNum(heightPt)} ] /Resources << /Font {fontSb} /ExtGState << /GS0 << /Type /ExtGState /ca 1.0 /CA 1.0 >>{gs1Def}");
        foreach ((string name, double opacity) in extGStates)
        {
            if (name == "/GS0" || (name == "/GS1" && !prohibitTransparency)) continue;
            double effectiveOp = prohibitTransparency ? 1.0 : opacity;
            string opStr = effectiveOp.ToString("0.###", CultureInfo.InvariantCulture);
            sb.Append(CultureInfo.InvariantCulture, $" {name} << /Type /ExtGState /ca {opStr} /CA {opStr} >>");
        }
        sb.Append(" >>");
        if (pageImages.Count > 0)
        {
            sb.Append(" /XObject <<");
            foreach ((string name, int objId) in pageImages) sb.Append(CultureInfo.InvariantCulture, $" {name} {objId} 0 R");
            sb.Append(" >>");
        }
        if (shadings is { Count: > 0 })
        {
            sb.Append(" /Shading <<");
            foreach ((string name, string dictBody) in shadings)
            {
                int shId = nextId++;
                objects[shId] = AsciiBytes(dictBody);
                sb.Append(CultureInfo.InvariantCulture, $" {name} {shId} 0 R");
            }
            sb.Append(" >>");
        }
        if (optionalLayerResources is { Count: > 0 })
        {
            sb.Append(" /Properties <<");
            foreach ((string resName, int ocgId) in optionalLayerResources.Values)
                sb.Append(CultureInfo.InvariantCulture, $" {resName} {ocgId} 0 R");
            sb.Append(" >>");
        }
        sb.Append(CultureInfo.InvariantCulture, $" >> /Contents {contentId} 0 R");
        if (annotObjIds is { Count: > 0 })
        {
            sb.Append(" /Annots [");
            foreach (int aId in annotObjIds) sb.Append(CultureInfo.InvariantCulture, $" {aId} 0 R");
            sb.Append(" ]");
        }
        if (structParentsIndex.HasValue)
        {
            sb.Append(CultureInfo.InvariantCulture, $" /StructParents {structParentsIndex.Value} /Tabs /S");
        }
        sb.Append(" >>");
        return AsciiBytes(sb.ToString());
    }

    internal static byte[] BuildStreamObject(string dictionary, byte[] streamBytes)
    {
        ReadOnlySpan<byte> prefix = "\nstream\n"u8;
        ReadOnlySpan<byte> suffix = "\nendstream"u8;
        int dictLen = dictionary.Length;
        byte[] combined = GC.AllocateUninitializedArray<byte>(dictLen + prefix.Length + streamBytes.Length + suffix.Length);
        Encoding.ASCII.GetBytes(dictionary.AsSpan(), combined.AsSpan(0, dictLen));
        int offset = dictLen;
        prefix.CopyTo(combined.AsSpan(offset));
        offset += prefix.Length;
        Buffer.BlockCopy(streamBytes, 0, combined, offset, streamBytes.Length);
        offset += streamBytes.Length;
        suffix.CopyTo(combined.AsSpan(offset));
        return combined;
    }

    internal static byte[] CompressZlib(byte[] raw) => CompressZlib(raw.AsSpan());

    internal static byte[] CompressZlib(ReadOnlySpan<byte> raw)
    {
        using var outStream = new PooledPdfByteStream(Math.Max(256, raw.Length / 2));
        using (var zlib = new ZLibStream(outStream, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(raw);
        }
        return outStream.ToArrayExact();
    }

    private static byte[] CompressLatin1BuilderZlib(
        StringBuilder sb,
        bool scanFontUsage,
        ref bool usedF1,
        ref bool usedF2,
        ref bool usedF3,
        ref bool usedF4)
    {
        int totalChars = sb.Length;
        if (totalChars == 0)
            return CompressZlib(ReadOnlySpan<byte>.Empty);

        byte[] rented = ArrayPool<byte>.Shared.Rent(totalChars);
        try
        {
            int offset = 0;
            foreach (ReadOnlyMemory<char> chunk in sb.GetChunks())
            {
                offset += Encoding.Latin1.GetBytes(chunk.Span, rented.AsSpan(offset));
            }

            ReadOnlySpan<byte> written = rented.AsSpan(0, offset);
            if (scanFontUsage)
            {
                usedF1 = written.IndexOf("/F1 "u8) >= 0;
                usedF2 = written.IndexOf("/F2 "u8) >= 0;
                usedF3 = written.IndexOf("/F3 "u8) >= 0;
                usedF4 = written.IndexOf("/F4 "u8) >= 0;
            }

            return CompressZlib(written);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static byte[] CompressLatin1Zlib(string latin1Text)
    {
        if (latin1Text.Length == 0)
            return CompressZlib(ReadOnlySpan<byte>.Empty);

        byte[] rented = ArrayPool<byte>.Shared.Rent(latin1Text.Length);
        try
        {
            int count = Encoding.Latin1.GetBytes(latin1Text.AsSpan(), rented);
            return CompressZlib(rented.AsSpan(0, count));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }
}
