using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Morion.Document.Pdf;

/// <summary>
/// Reorganizes an unencrypted PDF 1.4–2.0 document into ISO 32000-1 Annex F Linearized
/// (Fast Web View) byte ordering with a <c>/Linearized 1</c> parameter dictionary and a
/// compressed Primary Hint Stream (Page Offset Hint Table + Shared Object Hint Table).
/// </summary>
internal static class PdfLinearizer
{
    private readonly record struct PageSlice(int StartNewId, int EndNewId, int ContentNewId);

    private readonly record struct PageHintMetrics(
        int ObjectCount,
        int PageLengthBytes,
        int ContentOffsetBytes,
        int ContentLengthBytes);

    public static byte[] Linearize(byte[] pdfBytes, PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOptions);
        if (doc.IsEncrypted)
            throw new InvalidOperationException("Encrypted PDFs cannot be linearized. Disable encryption or linearize before encrypting.");
        if (doc.PageCount == 0 || doc.CatalogObjectNumber <= 0)
            throw new InvalidDataException("Cannot linearize a PDF without a valid Catalog or pages.");

        var activeIds = CollectActiveObjectIds(doc);

        // Assign Annex F object IDs:
        // 1 = Linearization dictionary
        // 2 = Catalog
        // 3 = Primary Hint Stream
        // 4 .. firstSectionMaxId = Page 1 + Page 1 dependencies
        // Remaining pages each get a contiguous slice so Table F.4 offsets/lengths are exact.
        var oldToNewId = new Dictionary<int, int>();
        var orderedOldIds = new List<int>(activeIds.Count);
        var pageSlices = new PageSlice[doc.PageCount];
        int nextId = 2;

        oldToNewId[doc.CatalogObjectNumber] = nextId++;
        orderedOldIds.Add(doc.CatalogObjectNumber);

        int hintNewId = nextId++; // ID 3 reserved for Primary Hint Stream

        for (int p = 0; p < doc.PageCount; p++)
        {
            int pageOldId = doc.PageObjectNumbers[p];
            int sliceStart = nextId;
            if (oldToNewId.TryAdd(pageOldId, nextId))
            {
                orderedOldIds.Add(pageOldId);
                nextId++;
            }

            var reachable = CollectReachableWithoutParent(doc, pageOldId, activeIds);
            foreach (int depId in reachable)
            {
                if (oldToNewId.TryAdd(depId, nextId))
                {
                    orderedOldIds.Add(depId);
                    nextId++;
                }
            }

            int sliceEnd = nextId - 1;
            int contentOldId = FindFirstContentStreamOldId(doc, pageOldId);
            int contentNewId = contentOldId > 0 && oldToNewId.TryGetValue(contentOldId, out int mappedContent)
                ? mappedContent
                : -1;
            pageSlices[p] = new PageSlice(sliceStart, sliceEnd, contentNewId);
        }

        int page1NewId = pageSlices[0].StartNewId;
        int firstSectionMaxId = pageSlices[0].EndNewId;

        foreach (int id in activeIds)
        {
            if (oldToNewId.TryAdd(id, nextId))
            {
                orderedOldIds.Add(id);
                nextId++;
            }
        }

        int totalObjects = nextId; // including object 0

        // Resolve & remap serialized bodies for all objects (except 1=Linearization dict and 3=Hint stream)
        var serializedByNewId = new Dictionary<int, byte[]>(orderedOldIds.Count);
        foreach (int oldId in orderedOldIds)
        {
            int newId = oldToNewId[oldId];
            PdfObject? obj = doc.ResolveObject(oldId);
            serializedByNewId[newId] = obj is null
                ? "null"u8.ToArray()
                : SerializeRemappedObject(obj, oldToNewId);
        }

        int? infoNewId = doc.Trailer.GetRef("Info") is { } infoRef && oldToNewId.TryGetValue(infoRef.ObjectNumber, out int mappedInfo)
            ? mappedInfo
            : null;
        int catalogNewId = oldToNewId[doc.CatalogObjectNumber];
        string trailerIdPart = PdfOverlaySupport.BuildTrailerIdPart(doc);
        string headerVersion = doc.PdfVersion is "1.4" or "1.5" or "1.6" or "1.7" or "2.0"
            ? doc.PdfVersion
            : "1.4";

        // Build placeholder hint stream with exact final raw byte size (NoCompression zlib keeps byte length invariant).
        var dummyOffsets = new long[totalObjects];
        var dummyEndOffsets = new long[totalObjects];
        byte[] placeholderHint = BuildPrimaryHintStreamObject(pageSlices, page1NewId, firstSectionMaxId, hintNewId, hintByteLen: 0, dummyOffsets, dummyEndOffsets);

        // Pass 1: assemble with dummy offsets to capture exact file layout positions for every object.
        PassMetrics m1 = AssemblePass(
            headerVersion, totalObjects, firstSectionMaxId, catalogNewId, infoNewId, trailerIdPart, page1NewId,
            doc.PageCount, hintNewId, placeholderHint, serializedByNewId,
            length: 0, hintOffset: 0, hintLength: 0, endFirstPage: 0, mainXrefOffset: 0, mainXrefFirstEntryWhitespaceOffset: 0, writeOutput: false);

        // Build real ISO 32000-1 Annex F Hint Stream using actual Pass 1 object byte offsets & lengths.
        byte[] realHintStreamBody = BuildPrimaryHintStreamObject(pageSlices, page1NewId, firstSectionMaxId, hintNewId, m1.HintByteLength, m1.Offsets, m1.EndOffsets);

        // Pass 2: assemble with exact byte offsets and real hint stream payload.
        PassMetrics m2 = AssemblePass(
            headerVersion, totalObjects, firstSectionMaxId, catalogNewId, infoNewId, trailerIdPart, page1NewId,
            doc.PageCount, hintNewId, realHintStreamBody, serializedByNewId,
            length: m1.TotalLength,
            hintOffset: m1.HintStartOffset,
            hintLength: m1.HintByteLength,
            endFirstPage: m1.EndOfFirstPageOffset,
            mainXrefOffset: m1.MainXrefOffset,
            mainXrefFirstEntryWhitespaceOffset: m1.MainXrefFirstEntryWhitespaceOffset,
            writeOutput: true);

        return m2.Bytes!;
    }

    private readonly record struct PassMetrics(
        long TotalLength,
        long HintStartOffset,
        long HintByteLength,
        long EndOfFirstPageOffset,
        long MainXrefOffset,
        long MainXrefFirstEntryWhitespaceOffset,
        long[] Offsets,
        long[] EndOffsets,
        byte[]? Bytes);

    private static PassMetrics AssemblePass(
        string headerVersion,
        int totalObjects,
        int firstSectionMaxId,
        int catalogNewId,
        int? infoNewId,
        string trailerIdPart,
        int page1NewId,
        int pageCount,
        int hintNewId,
        byte[] hintStreamBody,
        Dictionary<int, byte[]> serializedByNewId,
        long length,
        long hintOffset,
        long hintLength,
        long endFirstPage,
        long mainXrefOffset,
        long mainXrefFirstEntryWhitespaceOffset,
        bool writeOutput)
    {
        using var ms = writeOutput ? new MemoryStream((int)Math.Min(length + 64, int.MaxValue)) : new MemoryStream(4096);
        var offsets = new long[totalObjects];
        var endOffsets = new long[totalObjects];

        // Part 1: PDF header + raw binary comment marker (>127 bytes in second line per ISO 32000-1 §7.5.2)
        WriteAscii(ms, $"%PDF-{headerVersion}\n");
        ms.Write([0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A]);

        // Part 2: Linearization parameter dictionary (Object 1)
        offsets[1] = ms.Position;
        string linDict = string.Create(CultureInfo.InvariantCulture,
            $"1 0 obj\n<< /Linearized 1 /L {Pad10(length)} /H [ {Pad10(hintOffset)} {Pad10(hintLength)} ] /O {page1NewId} /E {Pad10(endFirstPage)} /N {pageCount} /T {Pad10(mainXrefFirstEntryWhitespaceOffset)} >>\nendobj\n");
        WriteAscii(ms, linDict);
        endOffsets[1] = ms.Position;

        // Compute exact byte positions of Catalog (2), Hint (3), and Page 1 section (4..firstSectionMaxId)
        string firstXrefPreview = BuildFirstPageXrefSection(offsets, firstSectionMaxId, totalObjects, catalogNewId, infoNewId, trailerIdPart, mainXrefOffset);
        long firstXrefOffset = ms.Position;
        long cursorAfterFirstXref = firstXrefOffset + Encoding.ASCII.GetByteCount(firstXrefPreview);

        long simPos = cursorAfterFirstXref;
        for (int id = 2; id <= firstSectionMaxId; id++)
        {
            offsets[id] = simPos;
            byte[] body = id == hintNewId ? hintStreamBody : serializedByNewId[id];
            string objHeader = string.Create(CultureInfo.InvariantCulture, $"{id} 0 obj\n");
            simPos += Encoding.ASCII.GetByteCount(objHeader) + body.Length + 8; // "\nendobj\n" = 8 bytes
            endOffsets[id] = simPos;
        }

        long hintStartOff = offsets[hintNewId];
        long hintByteLen = endOffsets[hintNewId] - offsets[hintNewId];
        long endOfFirstPageOff = simPos;

        // Write Part 3 (First-page Cross-Reference Table + Trailer — objects 1..firstSectionMaxId only per Annex F §F.3.4)
        string actualFirstXref = BuildFirstPageXrefSection(offsets, firstSectionMaxId, totalObjects, catalogNewId, infoNewId, trailerIdPart, mainXrefOffset);
        WriteAscii(ms, actualFirstXref);

        // Write Part 4, 5, 6 (Catalog, Primary Hint Stream, Page 1 subgraph)
        for (int id = 2; id <= firstSectionMaxId; id++)
        {
            byte[] body = id == hintNewId ? hintStreamBody : serializedByNewId[id];
            WriteIndirectObject(ms, id, body);
        }

        // Write Part 7..9 (Remaining pages, /Pages tree, Info, Metadata, Outlines, etc.)
        for (int id = firstSectionMaxId + 1; id < totalObjects; id++)
        {
            offsets[id] = ms.Position;
            WriteIndirectObject(ms, id, serializedByNewId[id]);
            endOffsets[id] = ms.Position;
        }

        // Part 11: Main Cross-Reference Table (object 0 + remaining objects) + Trailer pointing startxref -> firstXrefOffset
        long actualMainXrefOffset = ms.Position;
        // Per ISO 32000-1 Table F.1, /T is the byte offset of the whitespace character preceding the first entry in the main xref table.
        const string mainXrefHeader = "xref\n0 1\n";
        long actualMainXrefFirstEntryWsOffset = actualMainXrefOffset + mainXrefHeader.Length - 1;
        int remainingCount = totalObjects - (firstSectionMaxId + 1);
        var mainXref = new StringBuilder(96 + remainingCount * 22);
        mainXref.Append(mainXrefHeader);
        mainXref.Append("0000000000 65535 f \n");
        if (remainingCount > 0)
        {
            mainXref.Append(CultureInfo.InvariantCulture, $"{firstSectionMaxId + 1} {remainingCount}\n");
            for (int id = firstSectionMaxId + 1; id < totalObjects; id++)
            {
                mainXref.Append(CultureInfo.InvariantCulture, $"{offsets[id]:D10} 00000 n \n");
            }
        }

        mainXref.Append(CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {totalObjects} >>\nstartxref\n{firstXrefOffset}\n%%EOF\n");
        WriteAscii(ms, mainXref.ToString());

        return new PassMetrics(
            TotalLength: ms.Position,
            HintStartOffset: hintStartOff,
            HintByteLength: hintByteLen,
            EndOfFirstPageOffset: endOfFirstPageOff,
            MainXrefOffset: actualMainXrefOffset,
            MainXrefFirstEntryWhitespaceOffset: actualMainXrefFirstEntryWsOffset,
            Offsets: offsets,
            EndOffsets: endOffsets,
            Bytes: writeOutput ? ms.ToArray() : null);
    }

    private static string BuildFirstPageXrefSection(
        long[] offsets,
        int firstSectionMaxId,
        int totalObjects,
        int catalogNewId,
        int? infoNewId,
        string trailerIdPart,
        long mainXrefOffset)
    {
        var sb = new StringBuilder(160 + firstSectionMaxId * 22);
        // ISO 32000-1 Annex F §F.3.4: First-page xref table contains objects 1..firstSectionMaxId (object 0 lives in main xref).
        sb.Append(CultureInfo.InvariantCulture, $"xref\n1 {firstSectionMaxId}\n");
        for (int id = 1; id <= firstSectionMaxId; id++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{offsets[id]:D10} 00000 n \n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {totalObjects} /Root {catalogNewId} 0 R");
        if (infoNewId is int infoId)
            sb.Append(CultureInfo.InvariantCulture, $" /Info {infoId} 0 R");
        if (!string.IsNullOrEmpty(trailerIdPart))
            sb.Append(trailerIdPart);
        sb.Append(CultureInfo.InvariantCulture, $" /Prev {Pad10(mainXrefOffset)} >>\nstartxref\n0\n%%EOF\n");
        return sb.ToString();
    }

    private static byte[] BuildPrimaryHintStreamObject(
        PageSlice[] pageSlices,
        int page1NewId,
        int firstSectionMaxId,
        int hintNewId,
        long hintByteLen,
        long[] offsets,
        long[] endOffsets)
    {
        int pageCount = pageSlices.Length;
        var pageMetrics = new PageHintMetrics[pageCount];

        int minObjCount = int.MaxValue, maxObjCount = 0;
        int minPageLen = int.MaxValue, maxPageLen = 0;
        int minContentOff = int.MaxValue, maxContentOff = 0;
        int minContentLen = int.MaxValue, maxContentLen = 0;

        for (int i = 0; i < pageCount; i++)
        {
            PageSlice slice = pageSlices[i];
            int objCount = Math.Max(1, slice.EndNewId - slice.StartNewId + 1);
            long startOff = offsets[slice.StartNewId];
            long endOff = endOffsets[slice.EndNewId];
            int pageLen = (int)Math.Clamp(endOff - startOff, 0, int.MaxValue);

            int contentOff = 0;
            int contentLen = 0;
            if (slice.ContentNewId >= slice.StartNewId && slice.ContentNewId <= slice.EndNewId)
            {
                contentOff = (int)Math.Clamp(offsets[slice.ContentNewId] - startOff, 0, int.MaxValue);
                contentLen = (int)Math.Clamp(endOffsets[slice.ContentNewId] - offsets[slice.ContentNewId], 0, int.MaxValue);
            }

            pageMetrics[i] = new PageHintMetrics(objCount, pageLen, contentOff, contentLen);
            if (objCount < minObjCount) minObjCount = objCount;
            if (objCount > maxObjCount) maxObjCount = objCount;
            if (pageLen < minPageLen) minPageLen = pageLen;
            if (pageLen > maxPageLen) maxPageLen = pageLen;
            if (contentOff < minContentOff) minContentOff = contentOff;
            if (contentOff > maxContentOff) maxContentOff = contentOff;
            if (contentLen < minContentLen) minContentLen = contentLen;
            if (contentLen > maxContentLen) maxContentLen = contentLen;
        }

        if (minObjCount == int.MaxValue) minObjCount = 1;
        if (minPageLen == int.MaxValue) minPageLen = 0;
        if (minContentOff == int.MaxValue) minContentOff = 0;
        if (minContentLen == int.MaxValue) minContentLen = 0;

        // Reserve fixed bit-widths sufficient for real file sizes so Pass 1 and Pass 2 raw lengths match identically.
        int bitsObjCount = 16;
        int bitsPageLen = 32;
        int bitsSharedRefCount = 0;
        int bitsContentOff = 32;
        int bitsContentLen = 32;

        // ISO 32000-1 Annex F Table F.3 (36-byte Page Offset Hint Table Header)
        // Per §F.4.1, firstPageObjOffset subtracts the primary hint stream length when Page 1 follows the hint stream.
        long rawPage1Offset = offsets[page1NewId];
        long adjustedPage1Offset = (hintByteLen > 0 && rawPage1Offset > offsets[hintNewId])
            ? Math.Max(0, rawPage1Offset - hintByteLen)
            : rawPage1Offset;
        byte[] pageOffsetHeader = new byte[36];
        uint firstPageObjOffset = (uint)Math.Clamp(adjustedPage1Offset, 0, uint.MaxValue);
        BinaryPrimitives.WriteUInt32BigEndian(pageOffsetHeader.AsSpan(0, 4), (uint)minObjCount);
        BinaryPrimitives.WriteUInt32BigEndian(pageOffsetHeader.AsSpan(4, 4), firstPageObjOffset);
        BinaryPrimitives.WriteUInt16BigEndian(pageOffsetHeader.AsSpan(8, 2), (ushort)bitsObjCount);
        BinaryPrimitives.WriteUInt32BigEndian(pageOffsetHeader.AsSpan(10, 4), (uint)minPageLen);
        BinaryPrimitives.WriteUInt16BigEndian(pageOffsetHeader.AsSpan(14, 2), (ushort)bitsPageLen);
        BinaryPrimitives.WriteUInt32BigEndian(pageOffsetHeader.AsSpan(16, 4), (uint)minContentOff);
        BinaryPrimitives.WriteUInt16BigEndian(pageOffsetHeader.AsSpan(20, 2), (ushort)bitsContentOff);
        BinaryPrimitives.WriteUInt32BigEndian(pageOffsetHeader.AsSpan(22, 4), (uint)minContentLen);
        BinaryPrimitives.WriteUInt16BigEndian(pageOffsetHeader.AsSpan(26, 2), (ushort)bitsContentLen);
        BinaryPrimitives.WriteUInt16BigEndian(pageOffsetHeader.AsSpan(28, 2), (ushort)bitsSharedRefCount);
        BinaryPrimitives.WriteUInt16BigEndian(pageOffsetHeader.AsSpan(30, 2), 0); // shared obj id bits
        BinaryPrimitives.WriteUInt16BigEndian(pageOffsetHeader.AsSpan(32, 2), 0); // numerator bits
        BinaryPrimitives.WriteUInt16BigEndian(pageOffsetHeader.AsSpan(34, 2), 1); // denominator

        // Table F.4 bit-packed per-page entries
        var pageTableBits = new HintBitWriter(pageCount * 16 + 32);
        for (int i = 0; i < pageCount; i++) pageTableBits.WriteBits((uint)(pageMetrics[i].ObjectCount - minObjCount), bitsObjCount);
        pageTableBits.AlignToByte();
        for (int i = 0; i < pageCount; i++) pageTableBits.WriteBits((uint)(pageMetrics[i].PageLengthBytes - minPageLen), bitsPageLen);
        pageTableBits.AlignToByte();
        for (int i = 0; i < pageCount; i++) pageTableBits.WriteBits((uint)(pageMetrics[i].ContentOffsetBytes - minContentOff), bitsContentOff);
        pageTableBits.AlignToByte();
        for (int i = 0; i < pageCount; i++) pageTableBits.WriteBits((uint)(pageMetrics[i].ContentLengthBytes - minContentLen), bitsContentLen);
        byte[] pageOffsetEntries = pageTableBits.ToArray();

        // Table F.5 (24-byte Shared Object Hint Table Header) + Table F.6 per-object entries
        int sharedEntryCount = Math.Max(1, firstSectionMaxId - page1NewId + 1);
        var sharedLens = new uint[sharedEntryCount];
        uint minSharedLen = uint.MaxValue;
        for (int i = 0; i < sharedEntryCount; i++)
        {
            int objId = page1NewId + i;
            uint len = objId < endOffsets.Length
                ? (uint)Math.Clamp(endOffsets[objId] - offsets[objId], 0, uint.MaxValue)
                : 0u;
            sharedLens[i] = len;
            if (len < minSharedLen) minSharedLen = len;
        }
        if (minSharedLen == uint.MaxValue) minSharedLen = 0;

        const int bitsSharedLen = 32;
        byte[] sharedObjHeader = new byte[24];
        // Per Table F.5: when all shared entries reside in the first-page section (Item 3 == Item 4), Item 1/2 are 0.
        BinaryPrimitives.WriteUInt32BigEndian(sharedObjHeader.AsSpan(0, 4), 0u);
        BinaryPrimitives.WriteUInt32BigEndian(sharedObjHeader.AsSpan(4, 4), 0u);
        BinaryPrimitives.WriteUInt32BigEndian(sharedObjHeader.AsSpan(8, 4), (uint)sharedEntryCount);
        BinaryPrimitives.WriteUInt32BigEndian(sharedObjHeader.AsSpan(12, 4), (uint)sharedEntryCount);
        BinaryPrimitives.WriteUInt16BigEndian(sharedObjHeader.AsSpan(16, 2), 0); // bits for objects in group
        BinaryPrimitives.WriteUInt32BigEndian(sharedObjHeader.AsSpan(18, 4), minSharedLen);
        BinaryPrimitives.WriteUInt16BigEndian(sharedObjHeader.AsSpan(22, 2), (ushort)bitsSharedLen);

        var sharedTableBits = new HintBitWriter(sharedEntryCount * 5 + 8);
        // Table F.6 Item 1: group lengths (delta from minSharedLen)
        for (int i = 0; i < sharedEntryCount; i++) sharedTableBits.WriteBits(sharedLens[i] - minSharedLen, bitsSharedLen);
        // Table F.6 Item 2: mandatory 1-bit signature-present flag per shared object group entry
        for (int i = 0; i < sharedEntryCount; i++) sharedTableBits.WriteBits(0u, 1);
        byte[] sharedEntries = sharedTableBits.ToArray();

        int sharedTableOffset = pageOffsetHeader.Length + pageOffsetEntries.Length;
        byte[] raw = new byte[sharedTableOffset + sharedObjHeader.Length + sharedEntries.Length];
        Buffer.BlockCopy(pageOffsetHeader, 0, raw, 0, pageOffsetHeader.Length);
        Buffer.BlockCopy(pageOffsetEntries, 0, raw, pageOffsetHeader.Length, pageOffsetEntries.Length);
        Buffer.BlockCopy(sharedObjHeader, 0, raw, sharedTableOffset, sharedObjHeader.Length);
        Buffer.BlockCopy(sharedEntries, 0, raw, sharedTableOffset + sharedObjHeader.Length, sharedEntries.Length);

        // NoCompression ZLib guarantees identical compressed byte length across Pass 1 and Pass 2 while staying valid /FlateDecode.
        using var zMs = new MemoryStream(raw.Length + 32);
        using (var zlib = new ZLibStream(zMs, CompressionLevel.NoCompression, leaveOpen: true))
        {
            zlib.Write(raw, 0, raw.Length);
        }
        byte[] compressed = zMs.ToArray();
        string dict = string.Create(CultureInfo.InvariantCulture,
            $"<< /Filter /FlateDecode /S {sharedTableOffset} /Length {compressed.Length} >>");
        return PdfWriterEngine.BuildStreamObject(dict, compressed);
    }

    private sealed class HintBitWriter(int initialCapacity)
    {
        private readonly List<byte> _bytes = new(Math.Max(16, initialCapacity));
        private int _currentByte;
        private int _bitsUsed;

        public void WriteBits(uint value, int bitCount)
        {
            for (int i = bitCount - 1; i >= 0; i--)
            {
                _currentByte = (_currentByte << 1) | (int)((value >> i) & 1u);
                _bitsUsed++;
                if (_bitsUsed == 8)
                {
                    _bytes.Add((byte)_currentByte);
                    _currentByte = 0;
                    _bitsUsed = 0;
                }
            }
        }

        public void AlignToByte()
        {
            if (_bitsUsed > 0)
            {
                _bytes.Add((byte)(_currentByte << (8 - _bitsUsed)));
                _currentByte = 0;
                _bitsUsed = 0;
            }
        }

        public byte[] ToArray()
        {
            AlignToByte();
            return _bytes.ToArray();
        }
    }

    private static int FindFirstContentStreamOldId(PdfReaderDocument doc, int pageOldId)
    {
        if (doc.ResolveObject(pageOldId) is not PdfDict pageDict) return -1;
        if (!pageDict.TryGet("Contents", out PdfObject? rawContents)) return -1;
        if (rawContents is PdfIndirectRef cRef) return cRef.ObjectNumber;
        if (doc.ResolveArray(rawContents) is { Count: > 0 } arr && arr[0] is PdfIndirectRef firstRef)
            return firstRef.ObjectNumber;
        return -1;
    }

    private static List<int> CollectActiveObjectIds(PdfReaderDocument doc)
    {
        var ids = new List<int>(doc.KnownObjectNumbers.Count);
        foreach (int id in doc.KnownObjectNumbers)
        {
            if (id <= 0) continue;
            PdfObject? obj = doc.ResolveObject(id);
            if (obj is PdfDict dict && dict.ContainsKey("Linearized"))
                continue; // Drop prior linearization dict if re-linearizing
            if (obj is PdfStream stm)
            {
                string? stmType = stm.Dict.GetName("Type");
                if (string.Equals(stmType, "XRef", StringComparison.Ordinal) ||
                    string.Equals(stmType, "ObjStm", StringComparison.Ordinal))
                    continue; // Drop old XRef and Object Streams
            }
            ids.Add(id);
        }
        ids.Sort();
        return ids;
    }

    private static HashSet<int> CollectReachableWithoutParent(PdfReaderDocument doc, int rootId, List<int> activeIds)
    {
        var validSet = new HashSet<int>(activeIds);
        var pageObjectSet = new HashSet<int>(doc.PageObjectNumbers);
        var visited = new HashSet<int>();
        var queue = new Queue<int>();
        queue.Enqueue(rootId);

        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            if (!validSet.Contains(cur) || cur == doc.CatalogObjectNumber) continue;
            // Never pull other /Type /Page objects (e.g. via /GoTo link annotations) into this page's slice.
            if (cur != rootId && pageObjectSet.Contains(cur)) continue;
            if (cur != rootId && !visited.Add(cur)) continue;

            PdfObject? obj = doc.ResolveObject(cur);
            if (obj is null) continue;
            if (cur != rootId && obj is PdfDict maybePage && string.Equals(maybePage.GetName("Type"), "Page", StringComparison.Ordinal))
            {
                visited.Remove(cur);
                continue;
            }
            EnqueueChildRefs(obj, queue, skipParentKey: cur == rootId);
        }

        visited.Remove(rootId);
        return visited;
    }

    private static void EnqueueChildRefs(PdfObject obj, Queue<int> queue, bool skipParentKey)
    {
        switch (obj)
        {
            case PdfIndirectRef r:
                queue.Enqueue(r.ObjectNumber);
                break;
            case PdfArray a:
                foreach (PdfObject item in a.Items)
                    EnqueueChildRefs(item, queue, skipParentKey: false);
                break;
            case PdfDict d:
                foreach (KeyValuePair<string, PdfObject> kvp in d.Entries)
                {
                    if (skipParentKey && string.Equals(kvp.Key, "Parent", StringComparison.Ordinal))
                        continue;
                    EnqueueChildRefs(kvp.Value, queue, skipParentKey: false);
                }
                break;
            case PdfStream stm:
                EnqueueChildRefs(stm.Dict, queue, skipParentKey: false);
                break;
        }
    }

    private static byte[] SerializeRemappedObject(PdfObject obj, Dictionary<int, int> oldToNewId)
    {
        if (obj is PdfStream stm)
        {
            var remappedDict = (PdfDict)RemapRefs(stm.Dict, oldToNewId);
            return PdfObjectSerializer.SerializeStream(remappedDict, stm.RawData);
        }

        return PdfObjectSerializer.SerializeObjectBytes(RemapRefs(obj, oldToNewId));
    }

    private static PdfObject RemapRefs(PdfObject obj, Dictionary<int, int> oldToNewId) => obj switch
    {
        PdfIndirectRef r => oldToNewId.TryGetValue(r.ObjectNumber, out int mapped)
            ? new PdfIndirectRef(mapped, 0)
            : PdfNull.Instance,
        PdfArray a => RemapArray(a, oldToNewId),
        PdfDict d => RemapDict(d, oldToNewId),
        _ => obj
    };

    private static PdfArray RemapArray(PdfArray arr, Dictionary<int, int> oldToNewId)
    {
        var items = new List<PdfObject>(arr.Items.Count);
        foreach (PdfObject item in arr.Items)
            items.Add(RemapRefs(item, oldToNewId));
        return new PdfArray(items);
    }

    private static PdfDict RemapDict(PdfDict dict, Dictionary<int, int> oldToNewId)
    {
        var entries = new Dictionary<string, PdfObject>(dict.Entries.Count, StringComparer.Ordinal);
        foreach (KeyValuePair<string, PdfObject> kvp in dict.Entries)
            entries[kvp.Key] = RemapRefs(kvp.Value, oldToNewId);
        return new PdfDict(entries);
    }

    private static void WriteIndirectObject(Stream ms, int objId, byte[] body)
    {
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{objId} 0 obj\n"));
        ms.Write(body, 0, body.Length);
        WriteAscii(ms, "\nendobj\n");
    }

    private static void WriteAscii(Stream ms, string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        ms.Write(bytes, 0, bytes.Length);
    }

    private static string Pad10(long v) => Math.Max(0, v).ToString("D10", CultureInfo.InvariantCulture);
}
