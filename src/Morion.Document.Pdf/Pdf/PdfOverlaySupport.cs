using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf;

/// <summary>
/// Shared internal helpers for interactive PDF overlay pipelines (true content-stripping redaction
/// and vector ink / rotated stamp annotations), including TrueType subset font embedding,
/// display-space coordinate mapping (<c>/Rotate</c> + <c>CropBox</c>), and incremental / full-rewrite writers.
/// </summary>
internal static class PdfOverlaySupport
{
    public const string DefaultCustomFamilyKey = "__MorionCustomFont";

    public static PdfFontFamilyRegistry CreateFontRegistry(
        bool autoDiscoverSystemCjkFont,
        byte[]? fallbackCjkFontBytes,
        string? fallbackCjkFontPath,
        int fallbackCjkFontFaceIndex,
        string? customFontFamily,
        byte[]? customFontBytes,
        string? customFontPath,
        int customFontFaceIndex,
        out bool hasDefaultCustomFont)
    {
        PdfEmbeddedFontManager fallbackMgr;
        if (fallbackCjkFontBytes is { Length: > 0 })
        {
            fallbackMgr = PdfEmbeddedFontManager.Create(
                fallbackCjkFontBytes,
                autoDiscoverSystemFont: false,
                faceIndex: fallbackCjkFontFaceIndex);
        }
        else if (!string.IsNullOrWhiteSpace(fallbackCjkFontPath))
        {
            fallbackMgr = PdfEmbeddedFontManager.Create(
                File.ReadAllBytes(fallbackCjkFontPath),
                autoDiscoverSystemFont: false,
                faceIndex: fallbackCjkFontFaceIndex);
        }
        else
        {
            fallbackMgr = PdfEmbeddedFontManager.Create(
                explicitFontBytes: null,
                autoDiscoverSystemFont: autoDiscoverSystemCjkFont);
        }

        PdfFontFamilyRegistry registry = PdfFontFamilyRegistry.Create(fallbackMgr);
        hasDefaultCustomFont = false;

        byte[]? resolvedCustom = customFontBytes is { Length: > 0 }
            ? customFontBytes
            : (!string.IsNullOrWhiteSpace(customFontPath) ? File.ReadAllBytes(customFontPath) : null);

        if (resolvedCustom is { Length: > 0 })
        {
            if (string.IsNullOrWhiteSpace(customFontFamily))
            {
                hasDefaultCustomFont = registry.Register(
                    DefaultCustomFamilyKey, resolvedCustom, bold: false, italic: false, faceIndex: customFontFaceIndex);
            }
            else
            {
                registry.Register(
                    customFontFamily.Trim(), resolvedCustom, bold: false, italic: false, faceIndex: customFontFaceIndex);
            }
        }

        return registry;
    }

    public static (double X, double Y) PdfPointToDisplayTopDown(PdfReaderPage page, double pdfX, double pdfY)
    {
        PdfRect crop = page.CropBox;
        return page.RotationDegrees switch
        {
            90 => (pdfY - crop.Bottom, pdfX - crop.Left),
            180 => (crop.Right - pdfX, pdfY - crop.Bottom),
            270 => (crop.Top - pdfY, crop.Right - pdfX),
            _ => (pdfX - crop.Left, crop.Top - pdfY)
        };
    }

    public static string BuildDisplayToPdfMatrixEntry(PdfReaderPage page)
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

    public static int EmitPageOverlayFormXObject(
        PdfReaderPage page,
        string contentOps,
        string? fontResourceDict,
        IReadOnlyList<(string Name, double Opacity)>? extGStates,
        SortedDictionary<int, byte[]> objects,
        ref int nextId)
    {
        double w = Math.Max(1.0, page.WidthPt);
        double h = Math.Max(1.0, page.HeightPt);
        string matrixEntry = BuildDisplayToPdfMatrixEntry(page);
        byte[] compressed = PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(contentOps));
        int objId = nextId++;

        var resSb = new StringBuilder(96);
        resSb.Append("<<");
        if (!string.IsNullOrEmpty(fontResourceDict))
        {
            resSb.Append(" /Font ").Append(fontResourceDict);
        }

        if (extGStates is { Count: > 0 })
        {
            resSb.Append(" /ExtGState <<");
            for (int i = 0; i < extGStates.Count; i++)
            {
                string opStr = extGStates[i].Opacity.ToString("0.###", CultureInfo.InvariantCulture);
                resSb.Append(CultureInfo.InvariantCulture, $" /{extGStates[i].Name} << /Type /ExtGState /ca {opStr} /CA {opStr} >>");
            }
            resSb.Append(" >>");
        }

        resSb.Append(" >>");

        string dict = string.Create(
            CultureInfo.InvariantCulture,
            $"<< /Type /XObject /Subtype /Form /FormType 1 /BBox [ 0 0 {PdfWriterEngine.FormatNum(w)} {PdfWriterEngine.FormatNum(h)} ]{matrixEntry} /Resources {resSb} /Filter /FlateDecode /Length {compressed.Length} >>");
        objects[objId] = PdfWriterEngine.BuildStreamObject(dict, compressed);
        return objId;
    }

    public static string? EmitOverlayFontResources(
        PdfFontFamilyRegistry fontRegistry,
        bool usedF1,
        bool usedF2,
        bool usedF3,
        bool usedF4,
        SortedDictionary<int, byte[]> objects,
        ref int nextId)
    {
        var fontEntries = new List<(string ResourceName, int ObjId)>();

        if (usedF1)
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

        if (fontEntries.Count == 0)
            return null;

        var sb = new StringBuilder(fontEntries.Count * 16 + 8);
        sb.Append("<<");
        foreach ((string resName, int objId) in fontEntries)
            sb.Append(CultureInfo.InvariantCulture, $" {resName} {objId} 0 R");
        sb.Append(" >>");
        return sb.ToString();
    }

    public static byte[] AppendIncrementalSection(PdfReaderDocument doc, SortedDictionary<int, byte[]> updates, int nextId)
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

    public static SortedDictionary<int, byte[]> CloneAllNonMetaObjects(PdfReaderDocument doc, out int nextId)
    {
        int encryptObjNum = doc.Trailer.GetRef("Encrypt")?.ObjectNumber ?? -1;
        var objects = new SortedDictionary<int, byte[]>();
        nextId = Math.Max(1, Math.Max(doc.MaxObjectId + 1, doc.Trailer.GetInt("Size") ?? 0));

        foreach (int objId in doc.KnownObjectNumbers)
        {
            if (objId <= 0 || objId == encryptObjNum) continue;
            PdfObject? obj = doc.ResolveObject(objId);
            if (obj is null) continue;
            if (obj is PdfStream stm)
            {
                string? type = stm.Dict.GetName("Type");
                if (string.Equals(type, "XRef", StringComparison.Ordinal) ||
                    string.Equals(type, "ObjStm", StringComparison.Ordinal))
                {
                    continue;
                }
                objects[objId] = PdfObjectSerializer.SerializeStreamFromReader(doc, stm);
            }
            else
            {
                objects[objId] = PdfObjectSerializer.SerializeObjectBytes(obj);
            }
        }

        return objects;
    }

    public static byte[] FinalizeFullRewrite(
        PdfReaderDocument doc,
        SortedDictionary<int, byte[]> objects,
        ref int nextId,
        bool preserveClassicXref = false)
    {
        int catalogId = doc.CatalogObjectNumber > 0 ? doc.CatalogObjectNumber : (doc.Trailer.GetRef("Root")?.ObjectNumber ?? 1);
        int infoId = doc.Trailer.GetRef("Info")?.ObjectNumber ?? 0;
        if (infoId <= 0 || !objects.ContainsKey(infoId))
        {
            infoId = nextId++;
            objects[infoId] = PdfWriterEngine.AsciiBytes("<< /Producer (Morion.Document 1.6.0) /Creator (Morion.Document) >>");
        }

        PdfVersion version = doc.PdfVersion == "2.0" ? PdfVersion.Pdf20 : PdfVersion.Pdf17;
        bool useXrefStream = version == PdfVersion.Pdf20 || (!preserveClassicXref || doc.UsesXrefStream);
        return PdfWriterEngine.AssemblePdfBinary(objects, catalogId, infoId, version, useXrefStream, useObjectStreams: useXrefStream, ref nextId);
    }

    public static bool AllPagesHaveObjectNumbers(PdfReaderDocument doc, IEnumerable<int> pageNumbers)
    {
        foreach (int p in pageNumbers)
        {
            if (doc.GetPage(p).ObjectNumber <= 0) return false;
        }
        return true;
    }

    public static string PickUniqueKey(Dictionary<string, PdfObject> dict, string prefix)
    {
        int counter = 1;
        while (true)
        {
            string candidate = string.Create(CultureInfo.InvariantCulture, $"{prefix}{counter++}");
            if (!dict.ContainsKey(candidate))
                return candidate;
        }
    }

    public static string BuildTrailerIdPart(PdfReaderDocument doc)
    {
        if (doc.Trailer.TryGet("ID", out PdfObject? rawId) && doc.ResolveArray(rawId) is { Count: >= 2 } idArr &&
            doc.Resolve(idArr[0]) is PdfString id0 && doc.Resolve(idArr[1]) is PdfString id1)
        {
            return $" /ID [ <{Convert.ToHexString(id0.RawBytes)}> <{Convert.ToHexString(id1.RawBytes)}> ]";
        }
        return string.Empty;
    }
}
