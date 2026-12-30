using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure-managed PAdES LTV (B-LT / B-LTA) writer and inspector supporting <c>/Catalog /DSS</c>
/// (<c>/Certs</c>, <c>/OCSPs</c>, <c>/CRLs</c>, <c>/VRI</c>) and RFC 3161 <c>/DocTimeStamp</c> incremental updates.
/// </summary>
internal static class PdfLtvSignatureWriter
{
    public static byte[] AppendDss(byte[] pdfBytes, PdfLtvValidationData data)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(data);

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        if (doc.IsEncrypted)
            throw new NotSupportedException("Cannot append PAdES /DSS validation data to an encrypted PDF.");
        if (!doc.HasValidXref || doc.LastXrefOffset <= 0 || doc.PageCount == 0 || doc.Catalog is null)
            throw new InvalidDataException("Source PDF must have a valid cross-reference table and catalog.");

        int nextId = Math.Max(doc.MaxObjectId + 1, doc.Trailer.GetInt("Size") ?? 1);
        var updates = new SortedDictionary<int, byte[]>();

        var certIds = EmitDerStreamList(data.Certificates, updates, ref nextId);
        var ocspIds = EmitDerStreamList(data.OcspResponses, updates, ref nextId);
        var crlIds = EmitDerStreamList(data.Crls, updates, ref nextId);

        PdfDict catalogDict = doc.Catalog;
        var allCerts = new List<PdfObject>();
        var allOcsps = new List<PdfObject>();
        var allCrls = new List<PdfObject>();
        var vriEntries = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
        int dssObjId;

        if (catalogDict.TryGet("DSS", out PdfObject? rawDss) && doc.ResolveDict(rawDss) is { } existingDss)
        {
            CollectArrayItems(doc, existingDss, "Certs", allCerts);
            CollectArrayItems(doc, existingDss, "OCSPs", allOcsps);
            CollectArrayItems(doc, existingDss, "CRLs", allCrls);
            if (existingDss.TryGet("VRI", out PdfObject? rawVri) && doc.ResolveDict(rawVri) is { } existingVri)
            {
                foreach (KeyValuePair<string, PdfObject> kvp in existingVri.Entries)
                    vriEntries[kvp.Key] = kvp.Value;
            }
            dssObjId = rawDss is PdfIndirectRef dssRef ? dssRef.ObjectNumber : nextId++;
        }
        else
        {
            dssObjId = nextId++;
        }

        foreach (int id in certIds) allCerts.Add(new PdfIndirectRef(id));
        foreach (int id in ocspIds) allOcsps.Add(new PdfIndirectRef(id));
        foreach (int id in crlIds) allCrls.Add(new PdfIndirectRef(id));

        if (data.SignatureBytesForVri is { Length: > 0 })
        {
#pragma warning disable CA5350 // PAdES ISO 32000-2 /DSS /VRI dictionary keys are explicitly specified as uppercase SHA-1 hex digests of the CMS signature value.
            string vriKey = Convert.ToHexString(SHA1.HashData(data.SignatureBytesForVri));
#pragma warning restore CA5350
            var singleVri = new Dictionary<string, PdfObject>(StringComparer.Ordinal)
            {
                ["Type"] = new PdfName("VRI")
            };
            if (certIds.Count > 0) singleVri["Cert"] = ToRefArray(certIds);
            if (ocspIds.Count > 0) singleVri["OCSP"] = ToRefArray(ocspIds);
            if (crlIds.Count > 0) singleVri["CRL"] = ToRefArray(crlIds);
            vriEntries[vriKey] = new PdfDict(singleVri);
        }

        var dssDict = new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Type"] = new PdfName("DSS")
        };
        if (allCerts.Count > 0) dssDict["Certs"] = new PdfArray(allCerts);
        if (allOcsps.Count > 0) dssDict["OCSPs"] = new PdfArray(allOcsps);
        if (allCrls.Count > 0) dssDict["CRLs"] = new PdfArray(allCrls);
        if (vriEntries.Count > 0) dssDict["VRI"] = new PdfDict(vriEntries);

        updates[dssObjId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(dssDict));

        if (!catalogDict.TryGet("DSS", out PdfObject? rawOrigDss) || rawOrigDss is not PdfIndirectRef origRef || origRef.ObjectNumber != dssObjId)
        {
            int rootObjId = doc.CatalogObjectNumber > 0 ? doc.CatalogObjectNumber : (doc.Trailer.GetRef("Root")?.ObjectNumber ?? 1);
            var catEntries = new Dictionary<string, PdfObject>(catalogDict.Entries, StringComparer.Ordinal)
            {
                ["DSS"] = new PdfIndirectRef(dssObjId)
            };
            updates[rootObjId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(catEntries));
        }

        return PdfOverlaySupport.AppendIncrementalSection(doc, updates, nextId);
    }

    public static byte[] AppendDocumentTimestamp(
        byte[] pdfBytes,
        PdfDocumentTimestampOptions options,
        Func<byte[], byte[]> tsaSignCallback)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(tsaSignCallback);

        var sigOpts = new PdfDigitalSignatureOptions
        {
            FieldName = string.IsNullOrWhiteSpace(options.FieldName) ? "DocTimeStamp1" : options.FieldName.Trim(),
            SubFilter = "ETSI.RFC3161",
            SigningTimeUtc = options.TimestampUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            SignatureReserveBytes = Math.Max(64, options.ReserveBytes),
            PassSha256DigestToCallback = options.PassSha256DigestToCallback,
            PageNumber1Based = 1,
            VisibleRect = new PdfRect(0, 0, 0, 0)
        };

        return PdfSignaturePipeline.PrepareAndSignCore(pdfBytes, sigOpts, tsaSignCallback, sigDictType: "DocTimeStamp");
    }

    public static PdfLtvInspectionInfo InspectLtv(byte[] pdfBytes) =>
        InspectLtv(pdfBytes, readOptions: null);

    public static PdfLtvInspectionInfo InspectLtv(byte[] pdfBytes, PdfReadOptions? readOptions)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOptions);

        bool hasDss = false;
        int certCount = 0;
        int ocspCount = 0;
        int crlCount = 0;
        var vriHashes = new List<string>();

        if (doc.Catalog is not null &&
            doc.Catalog.TryGet("DSS", out PdfObject? rawDss) && doc.ResolveDict(rawDss) is { } dss)
        {
            hasDss = true;
            certCount = CountValidDerStreams(doc, dss, "Certs");
            ocspCount = CountValidDerStreams(doc, dss, "OCSPs");
            crlCount = CountValidDerStreams(doc, dss, "CRLs");
            if (dss.TryGet("VRI", out PdfObject? rawVri) && doc.ResolveDict(rawVri) is { } vri)
            {
                foreach (string key in vri.Entries.Keys)
                    vriHashes.Add(key);
            }
        }

        int docTimestampCount = 0;
        {
            IReadOnlyList<PdfSignaturePipeline.PdfParsedSignatureEntry> allEntries =
                PdfSignaturePipeline.ReadAllSignatureEntries(pdfBytes, readOptions);
            foreach (PdfSignaturePipeline.PdfParsedSignatureEntry sigEntry in allEntries)
            {
                if (sigEntry.IsDocumentTimestamp)
                    docTimestampCount++;
            }
        }

        bool isLtvEnabled = hasDss && (certCount > 0 || ocspCount > 0 || crlCount > 0) && docTimestampCount > 0;
        return new PdfLtvInspectionInfo(
            hasDss, certCount, ocspCount, crlCount, vriHashes.Count, vriHashes, docTimestampCount, isLtvEnabled);
    }

    internal static long? GetDssMaxObjectByteOffset(byte[] pdfBytes, PdfReadOptions? readOptions)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOptions);
        if (doc.Catalog is null) return null;
        if (!doc.Catalog.TryGet("DSS", out PdfObject? rawDss)) return null;

        long? maxOff = rawDss is PdfIndirectRef dssRef && dssRef.ObjectNumber > 0
            ? doc.GetObjectByteOffset(dssRef.ObjectNumber)
            : (doc.CatalogObjectNumber > 0 ? doc.GetObjectByteOffset(doc.CatalogObjectNumber) : null);

        if (doc.ResolveDict(rawDss) is { } dssDict)
        {
            UpdateMaxArrayOffset(doc, dssDict, "Certs", ref maxOff);
            UpdateMaxArrayOffset(doc, dssDict, "OCSPs", ref maxOff);
            UpdateMaxArrayOffset(doc, dssDict, "CRLs", ref maxOff);
            if (dssDict.TryGet("VRI", out PdfObject? rawVri))
            {
                UpdateMaxRefOffset(doc, rawVri, ref maxOff);
                if (doc.ResolveDict(rawVri) is { } vriDict)
                {
                    foreach (PdfObject vriVal in vriDict.Entries.Values)
                    {
                        UpdateMaxRefOffset(doc, vriVal, ref maxOff);
                        if (doc.ResolveDict(vriVal) is { } vriEntry)
                        {
                            // ISO 32000-2 Table 257: VRI dictionary uses singular keys /Cert, /OCSP, /CRL
                            UpdateMaxArrayOffset(doc, vriEntry, "Cert", ref maxOff);
                            UpdateMaxArrayOffset(doc, vriEntry, "OCSP", ref maxOff);
                            UpdateMaxArrayOffset(doc, vriEntry, "CRL", ref maxOff);
                            // Tolerance fallback for non-compliant producers using plural keys
                            UpdateMaxArrayOffset(doc, vriEntry, "Certs", ref maxOff);
                            UpdateMaxArrayOffset(doc, vriEntry, "OCSPs", ref maxOff);
                            UpdateMaxArrayOffset(doc, vriEntry, "CRLs", ref maxOff);
                            if (vriEntry.TryGet("TS", out PdfObject? rawTs))
                                UpdateMaxRefOffset(doc, rawTs, ref maxOff);
                        }
                    }
                }
            }
        }

        return maxOff;
    }

    private static void UpdateMaxRefOffset(PdfReaderDocument doc, PdfObject? obj, ref long? maxOff)
    {
        if (obj is PdfIndirectRef iref && iref.ObjectNumber > 0)
        {
            long? off = doc.GetObjectByteOffset(iref.ObjectNumber);
            if (off.HasValue && (!maxOff.HasValue || off.Value > maxOff.Value))
                maxOff = off.Value;
        }
    }

    private static void UpdateMaxArrayOffset(PdfReaderDocument doc, PdfDict dssDict, string key, ref long? maxOff)
    {
        if (!dssDict.TryGet(key, out PdfObject? rawArr) || doc.ResolveArray(rawArr) is not { } arr)
            return;
        foreach (PdfObject item in arr.Items)
        {
            if (item is PdfIndirectRef iref && iref.ObjectNumber > 0)
            {
                long? off = doc.GetObjectByteOffset(iref.ObjectNumber);
                if (off.HasValue && (!maxOff.HasValue || off.Value > maxOff.Value))
                    maxOff = off.Value;
            }
        }
    }

    private static List<int> EmitDerStreamList(IList<byte[]> blobs, SortedDictionary<int, byte[]> updates, ref int nextId)
    {
        var ids = new List<int>(blobs.Count);
        foreach (byte[] raw in blobs)
        {
            if (raw is not { Length: > 0 }) continue;
            int id = nextId++;
            byte[] compressed = PdfWriterEngine.CompressZlib(raw);
            updates[id] = PdfWriterEngine.BuildStreamObject(
                string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {compressed.Length} >>"),
                compressed);
            ids.Add(id);
        }
        return ids;
    }

    private static void CollectArrayItems(PdfReaderDocument doc, PdfDict dict, string key, List<PdfObject> dest)
    {
        if (dict.TryGet(key, out PdfObject? raw) && doc.ResolveArray(raw) is { } arr)
            dest.AddRange(arr.Items);
    }

    private static int CountValidDerStreams(PdfReaderDocument doc, PdfDict dict, string key)
    {
        if (!dict.TryGet(key, out PdfObject? raw) || doc.ResolveArray(raw) is not { } arr)
            return 0;
        int count = 0;
        foreach (PdfObject item in arr.Items)
        {
            if (doc.ResolveStream(item) is not { } stm) continue;
            byte[] der = doc.GetStreamBytes(stm);
            if (der.Length >= 2 && der[0] == 0x30)
                count++;
        }
        return count;
    }

    private static PdfArray ToRefArray(List<int> ids)
    {
        var refs = new List<PdfObject>(ids.Count);
        foreach (int id in ids) refs.Add(new PdfIndirectRef(id));
        return new PdfArray(refs);
    }
}
