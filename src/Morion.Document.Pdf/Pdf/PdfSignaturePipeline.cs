using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure-managed ISO 32000-1/2 Detached PKCS#7 / PAdES digital signature pipeline.
/// Appends a lossless incremental update containing a <c>/Type /Sig</c> dictionary
/// (<c>/Filter /Adobe.PPKLite</c>, <c>/SubFilter /adbe.pkcs7.detached</c>), computes the exact
/// <c>/ByteRange [0 a b c]</c>, invokes the caller's signer delegate with the signed byte sequence
/// (or SHA-256 digest), and hex-embeds the returned CMS bytes without external dependencies.
/// </summary>
internal static class PdfSignaturePipeline
{
    private const int ByteRangeSlotLength = 48; // "[0 0000000000 0000000000 0000000000            ]"

    public static byte[] PrepareAndSign(
        byte[] pdfBytes,
        PdfDigitalSignatureOptions options,
        Func<byte[], byte[]> signHashOrContentCallback) =>
        PrepareAndSignCore(pdfBytes, options, signHashOrContentCallback, sigDictType: "Sig");

    internal static byte[] PrepareAndSignCore(
        byte[] pdfBytes,
        PdfDigitalSignatureOptions options,
        Func<byte[], byte[]> signHashOrContentCallback,
        string sigDictType)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(signHashOrContentCallback);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.SignatureReserveBytes, 64);

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        if (doc.IsEncrypted)
            throw new NotSupportedException("Cannot append a digital signature to an encrypted PDF without decrypting first.");
        if (!doc.HasValidXref || doc.LastXrefOffset <= 0 || doc.PageCount == 0)
            throw new InvalidDataException("Source PDF must have a valid cross-reference table and at least one page.");
        if (options.PageNumber1Based < 1 || options.PageNumber1Based > doc.PageCount)
            throw new ArgumentOutOfRangeException(nameof(options), options.PageNumber1Based,
                string.Create(CultureInfo.InvariantCulture, $"Signature page {options.PageNumber1Based} is outside 1..{doc.PageCount}."));

        int nextId = doc.MaxObjectId + 1;
        int sigDictObjId = nextId++;
        int sigWidgetObjId = nextId++;
        var updates = new SortedDictionary<int, byte[]>();

        string fieldName = string.IsNullOrWhiteSpace(options.FieldName) ? "Signature1" : options.FieldName.Trim();
        string subFilter = string.IsNullOrWhiteSpace(options.SubFilter) ? "adbe.pkcs7.detached" : options.SubFilter.Trim().TrimStart('/');
        DateTime signTime = (options.SigningTimeUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).ToUniversalTime();
        string pdfDate = signTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

        string byteRangePlaceholder = "[" + new string('0', ByteRangeSlotLength - 2) + "]";
        string contentsHexPlaceholder = new('0', options.SignatureReserveBytes * 2);

        var sigSb = new StringBuilder(options.SignatureReserveBytes * 2 + 320);
        sigSb.Append("<< /Type ").Append(PdfAcroFormWriter.FormatPdfName(sigDictType))
             .Append(" /Filter /Adobe.PPKLite /SubFilter ")
             .Append(PdfAcroFormWriter.FormatPdfName(subFilter))
             .Append(" /ByteRange ");
        int relByteRangeOffset = sigSb.Length;
        sigSb.Append(byteRangePlaceholder).Append(" /Contents ");
        int relContentsOpenAngle = sigSb.Length;
        sigSb.Append('<').Append(contentsHexPlaceholder).Append('>');
        int relContentsCloseAngle = sigSb.Length - 1;
        bool isDocTimestamp = string.Equals(sigDictType, "DocTimeStamp", StringComparison.Ordinal);
        if (!isDocTimestamp)
            sigSb.Append(CultureInfo.InvariantCulture, $" /M (D:{pdfDate}Z)");

        if (!string.IsNullOrWhiteSpace(options.SignerName))
            sigSb.Append(" /Name ").Append(PdfWriterEngine.FormatPdfMetadataString(options.SignerName));
        if (!string.IsNullOrWhiteSpace(options.Reason))
            sigSb.Append(" /Reason ").Append(PdfWriterEngine.FormatPdfMetadataString(options.Reason));
        if (!string.IsNullOrWhiteSpace(options.Location))
            sigSb.Append(" /Location ").Append(PdfWriterEngine.FormatPdfMetadataString(options.Location));
        if (!string.IsNullOrWhiteSpace(options.ContactInfo))
            sigSb.Append(" /ContactInfo ").Append(PdfWriterEngine.FormatPdfMetadataString(options.ContactInfo));
        sigSb.Append(" >>");

        updates[sigDictObjId] = PdfWriterEngine.AsciiBytes(sigSb.ToString());

        PdfReaderPage targetPage = doc.GetPage(options.PageNumber1Based);
        PdfRect widgetRect = options.VisibleRect?.Normalized() ?? new PdfRect(0, 0, 0, 0);
        string apRef = string.Empty;
        if (widgetRect.Width > 0.5 && widgetRect.Height > 0.5)
        {
            int apObjId = EmitSignatureAppearanceStream(
                widgetRect.Width, widgetRect.Height,
                options.SignerName ?? fieldName, options.Reason, options.Location, signTime,
                updates, ref nextId);
            apRef = string.Create(CultureInfo.InvariantCulture, $" /AP << /N {apObjId} 0 R >>");
        }
        updates[sigWidgetObjId] = PdfWriterEngine.AsciiBytes(string.Create(
            CultureInfo.InvariantCulture,
            $"<< /Type /Annot /Subtype /Widget /FT /Sig /T {PdfWriterEngine.FormatPdfMetadataString(fieldName)} /V {sigDictObjId} 0 R /P {targetPage.ObjectNumber} 0 R /Rect {widgetRect.ToPdfArrayString()} /F 132{apRef} >>"));

        // Attach widget to target page /Annots
        if (targetPage.ObjectNumber > 0)
        {
            var pageEntries = new Dictionary<string, PdfObject>(targetPage.PageDict.Entries, StringComparer.Ordinal);
            var annots = new List<PdfObject>();
            if (pageEntries.TryGetValue("Annots", out PdfObject? rawAnnots) && doc.ResolveArray(rawAnnots) is { } existingAnnots)
                annots.AddRange(existingAnnots.Items);
            annots.Add(new PdfIndirectRef(sigWidgetObjId));
            pageEntries["Annots"] = new PdfArray(annots);
            updates[targetPage.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(pageEntries));
        }

        // Register signature field in /Catalog /AcroForm with /SigFlags 3
        int rootObjNum = doc.CatalogObjectNumber > 0 ? doc.CatalogObjectNumber : (doc.Trailer.GetRef("Root")?.ObjectNumber ?? 1);
        PdfDict catalogDict = doc.Catalog ?? PdfDict.Empty;
        if (catalogDict.GetRef("AcroForm") is { } existingAfRef && doc.ResolveObject(existingAfRef.ObjectNumber) is PdfDict existingAfDict)
        {
            var afEntries = new Dictionary<string, PdfObject>(existingAfDict.Entries, StringComparer.Ordinal);
            var fields = new List<PdfObject>();
            if (afEntries.TryGetValue("Fields", out PdfObject? rawFields) && doc.ResolveArray(rawFields) is { } fArr)
                fields.AddRange(fArr.Items);
            fields.Add(new PdfIndirectRef(sigWidgetObjId));
            afEntries["Fields"] = new PdfArray(fields);
            afEntries["SigFlags"] = new PdfNumber(3, IsInteger: true);
            updates[existingAfRef.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(afEntries));
        }
        else
        {
            int newAfObjId = nextId++;
            PdfDict? inlineAf = catalogDict.TryGet("AcroForm", out PdfObject? rawInlineAf)
                ? doc.ResolveDict(rawInlineAf)
                : null;
            var fields = new List<PdfObject>();
            if (inlineAf is not null &&
                inlineAf.TryGet("Fields", out PdfObject? rawInlineFields) && doc.ResolveArray(rawInlineFields) is { } inlineArr)
            {
                fields.AddRange(inlineArr.Items);
            }
            fields.Add(new PdfIndirectRef(sigWidgetObjId));

            var afEntries = inlineAf is not null
                ? new Dictionary<string, PdfObject>(inlineAf.Entries, StringComparer.Ordinal)
                : new Dictionary<string, PdfObject>(StringComparer.Ordinal);
            afEntries["Fields"] = new PdfArray(fields);
            afEntries["SigFlags"] = new PdfNumber(3, IsInteger: true);
            updates[newAfObjId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(afEntries));

            var catEntries = new Dictionary<string, PdfObject>(catalogDict.Entries, StringComparer.Ordinal)
            {
                ["AcroForm"] = new PdfIndirectRef(newAfObjId)
            };
            updates[rootObjNum] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(catEntries));
        }

        // Write incremental update capturing exact byte offsets of /ByteRange and /Contents
        using var ms = new MemoryStream(pdfBytes.Length + options.SignatureReserveBytes * 2 + 2048);
        ms.Write(pdfBytes);
        if (pdfBytes.Length > 0 && pdfBytes[^1] != (byte)'\n')
            ms.WriteByte((byte)'\n');

        var offsets = new SortedDictionary<int, long>();
        long sigBodyStartPos = -1;
        foreach (KeyValuePair<int, byte[]> kvp in updates)
        {
            offsets[kvp.Key] = ms.Position;
            PdfWriterEngine.WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{kvp.Key} 0 obj\n"));
            if (kvp.Key == sigDictObjId) sigBodyStartPos = ms.Position;
            ms.Write(kvp.Value);
            PdfWriterEngine.WriteAscii(ms, "\nendobj\n");
        }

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

            int totalSize = Math.Max(doc.MaxObjectId + 1, nextId);
            PdfWriterEngine.WriteAscii(ms, string.Create(
                CultureInfo.InvariantCulture,
                $"trailer\n<< /Size {totalSize} /Root {rootObjNum} 0 R{infoPart}{idPart} /Prev {doc.LastXrefOffset} >>\nstartxref\n{xrefPos}\n%%EOF\n"));
        }
        else
        {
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
            int streamSize = Math.Max(doc.MaxObjectId + 1, xrefObjId + 1);
            string xrefDict = string.Create(
                CultureInfo.InvariantCulture,
                $"<< /Type /XRef /Size {streamSize} /W [ 1 4 2 ] /Index [ {indexSb} ] /Root {rootObjNum} 0 R{infoPart}{idPart} /Prev {doc.LastXrefOffset} /Filter /FlateDecode /Length {compressed.Length} >>");
            PdfWriterEngine.WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{xrefObjId} 0 obj\n"));
            ms.Write(PdfWriterEngine.BuildStreamObject(xrefDict, compressed));
            PdfWriterEngine.WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"\nendobj\nstartxref\n{xrefStreamPos}\n%%EOF\n"));
        }

        byte[] finalPdf = ms.ToArray();
        long absByteRangePos = sigBodyStartPos + relByteRangeOffset;
        long absContentsOpenAngle = sigBodyStartPos + relContentsOpenAngle;
        long absContentsCloseAngle = sigBodyStartPos + relContentsCloseAngle;

        long part1Offset = 0;
        long part1Len = absContentsOpenAngle;
        long part2Offset = absContentsCloseAngle + 1;
        long part2Len = finalPdf.Length - part2Offset;

        string brInner = string.Create(CultureInfo.InvariantCulture, $"{part1Offset} {part1Len} {part2Offset} {part2Len}");
        if (brInner.Length > ByteRangeSlotLength - 2)
            throw new InvalidOperationException("Computed /ByteRange exceeds reserved placeholder capacity.");
        string patchedBr = "[" + brInner.PadRight(ByteRangeSlotLength - 2, ' ') + "]";
        Encoding.ASCII.GetBytes(patchedBr).CopyTo(finalPdf.AsSpan((int)absByteRangePos, ByteRangeSlotLength));

        byte[] signedData = new byte[part1Len + part2Len];
        Buffer.BlockCopy(finalPdf, 0, signedData, 0, (int)part1Len);
        Buffer.BlockCopy(finalPdf, (int)part2Offset, signedData, (int)part1Len, (int)part2Len);

        byte[] callbackPayload = options.PassSha256DigestToCallback ? SHA256.HashData(signedData) : signedData;
        byte[] cmsBytes = signHashOrContentCallback(callbackPayload)
            ?? throw new InvalidOperationException("Digital signature callback returned null.");

        if (cmsBytes.Length > options.SignatureReserveBytes)
        {
            throw new InvalidOperationException(string.Create(
                CultureInfo.InvariantCulture,
                $"Returned signature payload ({cmsBytes.Length} bytes) exceeds SignatureReserveBytes ({options.SignatureReserveBytes} bytes)."));
        }

        string cmsHex = Convert.ToHexString(cmsBytes);
        Encoding.ASCII.GetBytes(cmsHex).CopyTo(finalPdf.AsSpan((int)absContentsOpenAngle + 1, cmsHex.Length));
        return finalPdf;
    }

    internal sealed record PdfParsedSignatureEntry(
        string FieldName,
        bool IsDocumentTimestamp,
        string Filter,
        string SubFilter,
        string? SignerName,
        string? Reason,
        string? Location,
        IReadOnlyList<long> ByteRange,
        byte[] ContentsBytes,
        byte[] SignedRangeBytes);

    public static IReadOnlyList<PdfDigitalSignatureInfo> ReadSignatures(byte[] pdfBytes, PdfReadOptions? readOptions = null)
    {
        IReadOnlyList<PdfParsedSignatureEntry> all = ReadAllSignatureEntries(pdfBytes, readOptions);
        var results = new List<PdfDigitalSignatureInfo>(all.Count);
        foreach (PdfParsedSignatureEntry entry in all)
        {
            if (entry.IsDocumentTimestamp) continue;
            results.Add(new PdfDigitalSignatureInfo(
                entry.FieldName, entry.Filter, entry.SubFilter,
                entry.SignerName, entry.Reason, entry.Location,
                entry.ByteRange, entry.ContentsBytes, entry.SignedRangeBytes));
        }
        return results;
    }

    internal static IReadOnlyList<PdfParsedSignatureEntry> ReadAllSignatureEntries(
        byte[] pdfBytes, PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOptions);
        var results = new List<PdfParsedSignatureEntry>();
        var visitedSigObjs = new HashSet<int>();
        var visitedFieldObjs = new HashSet<int>();

        if (doc.Catalog?.TryGet("AcroForm", out PdfObject? rawAf) == true && doc.ResolveDict(rawAf) is { } afDict &&
            afDict.TryGet("Fields", out PdfObject? rawFields) && doc.ResolveArray(rawFields) is { } fieldsArr)
        {
            foreach (PdfObject fieldItem in fieldsArr.Items)
            {
                CollectSignatureEntriesFromField(pdfBytes, doc, fieldItem, parentName: null, inheritedFt: null, visitedFieldObjs, visitedSigObjs, results, depth: 0);
            }
        }

        for (int p = 1; p <= doc.PageCount; p++)
        {
            PdfReaderPage page = doc.GetPage(p);
            if (!page.PageDict.TryGet("Annots", out PdfObject? rawAnnots) || doc.ResolveArray(rawAnnots) is not { } annotsArr)
                continue;
            foreach (PdfObject annotItem in annotsArr.Items)
            {
                CollectSignatureEntriesFromField(pdfBytes, doc, annotItem, parentName: null, inheritedFt: null, visitedFieldObjs, visitedSigObjs, results, depth: 0);
            }
        }

        return results;
    }

    private static void CollectSignatureEntriesFromField(
        byte[] pdfBytes,
        PdfReaderDocument doc,
        PdfObject rawField,
        string? parentName,
        string? inheritedFt,
        HashSet<int> visitedFieldObjs,
        HashSet<int> visitedSigObjs,
        List<PdfParsedSignatureEntry> results,
        int depth)
    {
        if (depth > 8) return;
        if (rawField is PdfIndirectRef fr && fr.ObjectNumber > 0 && !visitedFieldObjs.Add(fr.ObjectNumber))
            return;
        if (doc.ResolveDict(rawField) is not { } fieldDict)
            return;

        string? ownName = fieldDict.GetString("T");
        string fullName = string.IsNullOrEmpty(parentName)
            ? (ownName ?? "Signature")
            : (string.IsNullOrEmpty(ownName) ? parentName : $"{parentName}.{ownName}");
        string? effectiveFt = fieldDict.GetName("FT") ?? inheritedFt;

        if (string.Equals(effectiveFt, "Sig", StringComparison.Ordinal) &&
            fieldDict.TryGet("V", out PdfObject? rawSig))
        {
            int sigObjId = rawSig is PdfIndirectRef sr ? sr.ObjectNumber : -1;
            if (doc.ResolveDict(rawSig) is { } sigDict && (sigObjId <= 0 || visitedSigObjs.Add(sigObjId)))
            {
                PdfParsedSignatureEntry? info = TryParseSignatureEntry(pdfBytes, doc, fullName, sigDict);
                if (info is not null) results.Add(info);
            }
        }

        if (fieldDict.TryGet("Kids", out PdfObject? rawKids) && doc.ResolveArray(rawKids) is { } kidsArr)
        {
            foreach (PdfObject kid in kidsArr.Items)
                CollectSignatureEntriesFromField(pdfBytes, doc, kid, fullName, effectiveFt, visitedFieldObjs, visitedSigObjs, results, depth + 1);
        }
    }

    private static int EmitSignatureAppearanceStream(
        double widthPt,
        double heightPt,
        string signerName,
        string? reason,
        string? location,
        DateTime signTimeUtc,
        SortedDictionary<int, byte[]> updates,
        ref int nextId)
    {
        int fontObjId = nextId++;
        updates[fontObjId] = PdfWriterEngine.AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");

        var lines = new List<string>(4) { $"Signed by: {signerName}" };
        if (!string.IsNullOrWhiteSpace(reason)) lines.Add($"Reason: {reason}");
        if (!string.IsNullOrWhiteSpace(location)) lines.Add($"Location: {location}");
        lines.Add(signTimeUtc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture));

        double fontSize = Math.Clamp((heightPt - 8.0) / Math.Max(1, lines.Count * 1.35), 6.0, 11.0);
        double lineHeight = fontSize * 1.25;
        using var streamMs = new MemoryStream(256);
        void WriteLatin1(string s)
        {
            byte[] bytes = Encoding.Latin1.GetBytes(s);
            streamMs.Write(bytes, 0, bytes.Length);
        }

        WriteLatin1(string.Create(CultureInfo.InvariantCulture,
            $"q 0.96 0.98 1 rg 0 0 {PdfWriterEngine.FormatNum(widthPt)} {PdfWriterEngine.FormatNum(heightPt)} re f "));
        WriteLatin1(string.Create(CultureInfo.InvariantCulture,
            $"0.18 0.42 0.72 RG 0.8 w 0.4 0.4 {PdfWriterEngine.FormatNum(Math.Max(0.2, widthPt - 0.8))} {PdfWriterEngine.FormatNum(Math.Max(0.2, heightPt - 0.8))} re S "));
        WriteLatin1("BT 0.1 0.16 0.25 rg ");
        double y = heightPt - fontSize - 4.0;
        for (int i = 0; i < lines.Count && y >= 2.0; i++)
        {
            WriteLatin1(string.Create(CultureInfo.InvariantCulture,
                $"/F1 {PdfWriterEngine.FormatNum(fontSize)} Tf 1 0 0 1 5 {PdfWriterEngine.FormatNum(y)} Tm ("));
            WriteWinAnsiEscapedLiteral(streamMs, lines[i]);
            WriteLatin1(") Tj ");
            y -= lineHeight;
        }
        WriteLatin1("ET Q\n");

        byte[] contentBytes = streamMs.ToArray();
        int apObjId = nextId++;
        string apDict = string.Create(CultureInfo.InvariantCulture,
            $"<< /Type /XObject /Subtype /Form /BBox [ 0 0 {PdfWriterEngine.FormatNum(widthPt)} {PdfWriterEngine.FormatNum(heightPt)} ] /Resources << /Font << /F1 {fontObjId} 0 R >> >> /Length {contentBytes.Length} >>");
        updates[apObjId] = PdfWriterEngine.BuildStreamObject(apDict, contentBytes);
        return apObjId;
    }

    private static void WriteWinAnsiEscapedLiteral(MemoryStream ms, string text)
    {
        foreach (char ch in text)
        {
            if (TryMapToWinAnsiByte(ch, out byte b))
            {
                WriteEscapedPdfLiteralByte(ms, b);
                continue;
            }

            // Preserve base Latin letters for extended diacritics (e.g. č, ł, ā) via NFD decomposition.
            string decomposed = ch.ToString().Normalize(NormalizationForm.FormD);
            bool emittedAny = false;
            foreach (char d in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(d) == UnicodeCategory.NonSpacingMark)
                    continue;
                if (TryMapToWinAnsiByte(d, out byte db))
                {
                    WriteEscapedPdfLiteralByte(ms, db);
                    emittedAny = true;
                }
            }

            if (!emittedAny)
            {
                // Avoid silent '???' corruption for non-WinAnsi scripts (e.g. CJK/Cyrillic).
                byte[] fallback = Encoding.ASCII.GetBytes($"U+{(int)ch:X4}");
                ms.Write(fallback, 0, fallback.Length);
            }
        }
    }

    private static void WriteEscapedPdfLiteralByte(MemoryStream ms, byte b)
    {
        switch (b)
        {
            case (byte)'\\': ms.Write("\\\\"u8); break;
            case (byte)'(': ms.Write("\\("u8); break;
            case (byte)')': ms.Write("\\)"u8); break;
            case (byte)'\r': ms.Write("\\r"u8); break;
            case (byte)'\n': ms.Write("\\n"u8); break;
            default: ms.WriteByte(b); break;
        }
    }

    private static bool TryMapToWinAnsiByte(char ch, out byte b)
    {
        if (ch is (>= '\u0020' and <= '\u007E') or (>= '\u00A0' and <= '\u00FF'))
        {
            b = (byte)ch;
            return true;
        }

        b = ch switch
        {
            '\u20AC' => 0x80, // €
            '\u201A' => 0x82, // ‚
            '\u0192' => 0x83, // ƒ
            '\u201E' => 0x84, // „
            '\u2026' => 0x85, // …
            '\u2020' => 0x86, // †
            '\u2021' => 0x87, // ‡
            '\u02C6' => 0x88, // ˆ
            '\u2030' => 0x89, // ‰
            '\u0160' => 0x8A, // Š
            '\u2039' => 0x8B, // ‹
            '\u0152' => 0x8C, // Œ
            '\u017D' => 0x8E, // Ž
            '\u2018' => 0x91, // ‘
            '\u2019' => 0x92, // ’
            '\u201C' => 0x93, // “
            '\u201D' => 0x94, // ”
            '\u2022' => 0x95, // •
            '\u2013' => 0x96, // –
            '\u2014' => 0x97, // —
            '\u02DC' => 0x98, // ˜
            '\u2122' => 0x99, // ™
            '\u0161' => 0x9A, // š
            '\u203A' => 0x9B, // ›
            '\u0153' => 0x9C, // œ
            '\u017E' => 0x9E, // ž
            '\u0178' => 0x9F, // Ÿ
            _ => 0
        };
        return b != 0;
    }

    private static PdfParsedSignatureEntry? TryParseSignatureEntry(
        byte[] pdfBytes, PdfReaderDocument doc, string fieldName, PdfDict sigDict)
    {
        string? sigType = sigDict.GetName("Type");
        string subFilter = sigDict.GetName("SubFilter") ?? string.Empty;
        bool isDocTimestamp = string.Equals(sigType, "DocTimeStamp", StringComparison.Ordinal) ||
                              string.Equals(subFilter, "ETSI.RFC3161", StringComparison.Ordinal);

        if (!isDocTimestamp && sigType is not null && !string.Equals(sigType, "Sig", StringComparison.Ordinal))
            return null;

        if (!isDocTimestamp && sigType is null && (!sigDict.ContainsKey("ByteRange") || !sigDict.ContainsKey("Contents")))
            return null;

        string filter = sigDict.GetName("Filter") ?? string.Empty;
        string? signerName = sigDict.GetString("Name");
        string? reason = sigDict.GetString("Reason");
        string? location = sigDict.GetString("Location");
        byte[] contentsBytes = sigDict.GetPdfString("Contents")?.RawBytes ?? [];

        var byteRange = new List<long>(4);
        if (sigDict.TryGet("ByteRange", out PdfObject? rawBr) && doc.ResolveArray(rawBr) is { Count: 4 } brArr)
        {
            bool allNumeric = true;
            for (int i = 0; i < 4; i++)
            {
                if (doc.Resolve(brArr[i]) is PdfNumber num)
                    byteRange.Add(num.AsLong);
                else
                {
                    allNumeric = false;
                    break;
                }
            }
            if (!allNumeric)
                byteRange.Clear();
        }

        byte[] signedRange = [];
        if (byteRange.Count == 4 &&
            byteRange[0] >= 0 && byteRange[1] >= 0 &&
            byteRange[2] >= 0 && byteRange[3] >= 0 &&
            byteRange[0] <= pdfBytes.Length - byteRange[1] &&
            byteRange[2] <= pdfBytes.Length - byteRange[3] &&
            byteRange[1] + byteRange[3] <= int.MaxValue)
        {
            signedRange = new byte[byteRange[1] + byteRange[3]];
            Buffer.BlockCopy(pdfBytes, (int)byteRange[0], signedRange, 0, (int)byteRange[1]);
            Buffer.BlockCopy(pdfBytes, (int)byteRange[2], signedRange, (int)byteRange[1], (int)byteRange[3]);
        }

        return new PdfParsedSignatureEntry(
            fieldName, isDocTimestamp, filter, subFilter, signerName, reason, location,
            byteRange, contentsBytes, signedRange);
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
}
