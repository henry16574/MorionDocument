using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure-managed PDF/A (ISO 19005-2/3) and PDF/UA-1 (ISO 14289-1) structural preflight conformance auditor.
/// Inspects encryption, XMP identification metadata, OutputIntent ICC profiles, font embedding &amp; ToUnicode CMaps,
/// attachment restrictions, and Tagged PDF structure requirements without native or external dependencies.
/// </summary>
public static partial class PdfConformanceAuditor
{
    /// <summary>Audits a PDF byte payload against the requested ISO <paramref name="profile"/>.</summary>
    public static PdfConformanceAuditReport Audit(byte[] pdfBytes, PdfConformanceProfile profile) =>
        Audit(pdfBytes, profile, readOptions: null);

    /// <summary>Audits a PDF byte payload against the requested ISO <paramref name="profile"/> using optional read/decryption settings.</summary>
    public static PdfConformanceAuditReport Audit(byte[] pdfBytes, PdfConformanceProfile profile, PdfReadOptions? readOptions)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);

        var findings = new List<PdfConformanceFinding>();

        bool isPdfA = profile is not (PdfConformanceProfile.PdfUa1 or PdfConformanceProfile.PdfUa2);
        bool isPdfA1 = profile is PdfConformanceProfile.PdfA1b or PdfConformanceProfile.PdfA1a;
        bool isPdfA2 = profile is PdfConformanceProfile.PdfA2b or PdfConformanceProfile.PdfA2u or PdfConformanceProfile.PdfA2a;
        bool isPdfA3 = profile is PdfConformanceProfile.PdfA3b or PdfConformanceProfile.PdfA3u or PdfConformanceProfile.PdfA3a;
        bool isPdfA4 = profile is PdfConformanceProfile.PdfA4 or PdfConformanceProfile.PdfA4f or PdfConformanceProfile.PdfA4e;
        bool requiresUnicode = profile is PdfConformanceProfile.PdfA1a
            or PdfConformanceProfile.PdfA2u or PdfConformanceProfile.PdfA2a
            or PdfConformanceProfile.PdfA3u or PdfConformanceProfile.PdfA3a
            or PdfConformanceProfile.PdfA4 or PdfConformanceProfile.PdfA4f or PdfConformanceProfile.PdfA4e
            or PdfConformanceProfile.PdfUa1 or PdfConformanceProfile.PdfUa2;
        bool requiresTagged = profile is PdfConformanceProfile.PdfA1a
            or PdfConformanceProfile.PdfA2a or PdfConformanceProfile.PdfA3a
            or PdfConformanceProfile.PdfUa1 or PdfConformanceProfile.PdfUa2;

        PdfReaderDocument doc;
        try
        {
            doc = PdfReaderDocument.Open(pdfBytes, readOptions);
        }
        catch (PdfEncryptionException)
        {
            findings.Add(new PdfConformanceFinding(
                isPdfA ? "PDFA-ENC-001" : "PDFUA-ENC-001",
                PdfConformanceSeverity.Error,
                "Security",
                isPdfA
                    ? "PDF/A archival standards prohibit document encryption (/Encrypt dictionary present)."
                    : "Encrypted PDF cannot be verified for PDF/UA accessibility compliance without decryption credentials."));
            return BuildReport(profile, 0, false, false, false, false, false, false, true, false, false, findings);
        }

        using PdfReaderDocument ownedDoc = doc;

        bool isEncrypted = doc.IsEncrypted;
        bool isLinearized = DetectLinearization(doc);

        if (isPdfA && isEncrypted)
        {
            findings.Add(new PdfConformanceFinding(
                "PDFA-ENC-001",
                PdfConformanceSeverity.Error,
                "Security",
                "PDF/A archival standards prohibit document encryption (/Encrypt dictionary present)."));
            return BuildReport(profile, doc.PageCount, false, false, false, false, false, false, true, false, isLinearized, findings);
        }

        if (isEncrypted && doc.Catalog is null)
        {
            findings.Add(new PdfConformanceFinding(
                "PDFUA-ENC-001",
                PdfConformanceSeverity.Error,
                "Security",
                "Encrypted PDF catalog is unreadable or unverified; cannot confirm PDF/UA compliance."));
            return BuildReport(profile, doc.PageCount, false, false, false, false, false, false, true, false, isLinearized, findings);
        }

        if (isEncrypted && profile is PdfConformanceProfile.PdfUa1 or PdfConformanceProfile.PdfUa2 &&
            (doc.EncryptionPermissions & 0x200) == 0)
        {
            findings.Add(new PdfConformanceFinding(
                "PDFUA-ENC-002",
                PdfConformanceSeverity.Error,
                "Security",
                $"{profile} (ISO 14289-1 §7.16) requires permission bit 10 (0x200) to allow text/graphics extraction for accessibility."));
        }

        PdfDict catalog = doc.Catalog ?? PdfDict.Empty;
        string? xmpXml = TryReadXmpXml(doc, catalog);
        bool hasXmp = !string.IsNullOrWhiteSpace(xmpXml);
        bool hasOutputIntent = CheckOutputIntent(doc, catalog);
        bool hasStructTreeRoot = catalog.TryGet("StructTreeRoot", out PdfObject? rawStruct) && doc.Resolve(rawStruct) is PdfDict;
        bool hasMarkInfoMarked = CheckMarkInfoMarked(doc, catalog);
        string? lang = TryGetStringOrName(doc, catalog, "Lang");
        bool hasLang = !string.IsNullOrWhiteSpace(lang);
        bool displayDocTitle = CheckDisplayDocTitle(doc, catalog);

        AuditMetadata(profile, isPdfA, isPdfA1, isPdfA2, isPdfA3, isPdfA4, hasXmp, xmpXml, doc, catalog, findings);
        if (isPdfA && !hasOutputIntent)
        {
            findings.Add(new PdfConformanceFinding(
                "PDFA-OI-001",
                PdfConformanceSeverity.Error,
                "Color",
                "PDF/A requires catalog /OutputIntents containing a valid /GTS_PDFA1 intent and embedded ICC /DestOutputProfile."));
        }

        bool hasNonEmbeddedFonts = AuditFonts(doc, requiresUnicode, findings);
        AuditAttachments(profile, doc, catalog, isPdfA1, isPdfA2, isPdfA3, isPdfA4, findings);

        if (requiresTagged)
        {
            AuditTaggedStructure(profile, doc, catalog, hasStructTreeRoot, hasMarkInfoMarked, hasLang, displayDocTitle, findings);
        }

        AuditExtendedConformanceRules(profile, doc, catalog, xmpXml, hasStructTreeRoot, findings);

        return BuildReport(
            profile, doc.PageCount, hasXmp, hasOutputIntent, hasStructTreeRoot,
            hasMarkInfoMarked, hasLang, displayDocTitle, isEncrypted, hasNonEmbeddedFonts, isLinearized, findings);
    }

    /// <summary>Reads a PDF file from disk and audits it against the requested ISO <paramref name="profile"/>.</summary>
    public static PdfConformanceAuditReport Audit(string pdfPath, PdfConformanceProfile profile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        return Audit(File.ReadAllBytes(pdfPath), profile);
    }

    /// <summary>Inspects flattened Tagged PDF logical structure nodes beneath catalog <c>/StructTreeRoot</c>.</summary>
    public static IReadOnlyList<PdfStructureElementInfo> ReadStructureTree(byte[] pdfBytes, int maxNodes = 64)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        var list = new List<PdfStructureElementInfo>();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        if (doc.Catalog is null) return list;

        string? rootLang = TryGetStringOrName(doc, doc.Catalog, "Lang");
        if (!doc.Catalog.TryGet("StructTreeRoot", out PdfObject? rawRoot) || doc.ResolveDict(rawRoot) is not { } rootDict)
            return list;

        list.Add(new PdfStructureElementInfo("StructTreeRoot", null, null, rootLang, 0));
        if (rootDict.TryGet("K", out PdfObject? rawKids))
        {
            var visited = new HashSet<int>();
            WalkStructureKids(doc, rawKids, depth: 1, list, Math.Max(1, maxNodes), visited);
        }
        return list;
    }

    private static void WalkStructureKids(
        PdfReaderDocument doc,
        PdfObject? raw,
        int depth,
        List<PdfStructureElementInfo> output,
        int maxNodes,
        HashSet<int> visited)
    {
        if (raw is null || depth > 32 || output.Count >= maxNodes) return;
        if (raw is PdfIndirectRef iref && iref.ObjectNumber > 0 && !visited.Add(iref.ObjectNumber))
            return;

        PdfObject? resolved = doc.Resolve(raw);
        if (resolved is PdfArray arr)
        {
            foreach (PdfObject item in arr.Items)
            {
                if (output.Count >= maxNodes) break;
                WalkStructureKids(doc, item, depth, output, maxNodes, visited);
            }
            return;
        }
        if (resolved is not PdfDict dict) return;

        string? role = dict.GetName("S");
        if (!string.IsNullOrWhiteSpace(role))
        {
            output.Add(new PdfStructureElementInfo(
                role,
                TryGetStringOrName(doc, dict, "Alt"),
                TryGetStringOrName(doc, dict, "ActualText"),
                TryGetStringOrName(doc, dict, "Lang"),
                depth));
        }

        if (dict.TryGet("K", out PdfObject? nextKids))
            WalkStructureKids(doc, nextKids, depth + 1, output, maxNodes, visited);
    }

    private static PdfConformanceAuditReport BuildReport(
        PdfConformanceProfile profile, int pageCount, bool hasXmp, bool hasOutputIntent,
        bool hasStructTreeRoot, bool hasMarkInfoMarked, bool hasLang, bool displayDocTitle,
        bool isEncrypted, bool hasNonEmbeddedFonts, bool isLinearized, List<PdfConformanceFinding> findings)
    {
        int errors = findings.Count(f => f.Severity == PdfConformanceSeverity.Error);
        int warnings = findings.Count(f => f.Severity == PdfConformanceSeverity.Warning);
        return new PdfConformanceAuditReport(
            profile, errors == 0, errors, warnings, pageCount,
            hasXmp, hasOutputIntent, hasStructTreeRoot, hasMarkInfoMarked,
            hasLang, displayDocTitle, isEncrypted, hasNonEmbeddedFonts, isLinearized, findings);
    }

    private static bool DetectLinearization(PdfReaderDocument doc)
    {
        int maxProbe = Math.Min(16, Math.Max(1, doc.MaxObjectId));
        for (int objId = 1; objId <= maxProbe; objId++)
        {
            if (doc.ResolveObject(objId) is PdfDict dict && dict.ContainsKey("Linearized"))
                return true;
        }
        return false;
    }

    private static string? TryReadXmpXml(PdfReaderDocument doc, PdfDict catalog)
    {
        if (!catalog.TryGet("Metadata", out PdfObject? rawMeta)) return null;
        if (doc.ResolveStream(rawMeta) is not { } stm) return null;
        byte[] bytes = doc.GetStreamBytes(stm);
        return bytes.Length == 0 ? null : Encoding.UTF8.GetString(bytes);
    }

    private static bool CheckOutputIntent(PdfReaderDocument doc, PdfDict catalog)
    {
        if (!catalog.TryGet("OutputIntents", out PdfObject? rawOi) || doc.ResolveArray(rawOi) is not { } arr)
            return false;

        foreach (PdfObject item in arr.Items)
        {
            if (doc.ResolveDict(item) is not { } oi) continue;
            if (string.Equals(oi.GetName("S"), "GTS_PDFA1", StringComparison.Ordinal) &&
                oi.TryGet("DestOutputProfile", out PdfObject? prof) &&
                doc.ResolveStream(prof) is { } iccStream)
            {
                byte[] iccBytes = doc.GetStreamBytes(iccStream);
                if (iccBytes.Length >= 128 &&
                    iccBytes[36] == (byte)'a' &&
                    iccBytes[37] == (byte)'c' &&
                    iccBytes[38] == (byte)'s' &&
                    iccBytes[39] == (byte)'p')
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool CheckMarkInfoMarked(PdfReaderDocument doc, PdfDict catalog)
    {
        if (!catalog.TryGet("MarkInfo", out PdfObject? raw) || doc.ResolveDict(raw) is not { } mi)
            return false;
        return mi.TryGet("Marked", out PdfObject? marked) && marked is PdfBool b && b.Value;
    }

    private static bool CheckDisplayDocTitle(PdfReaderDocument doc, PdfDict catalog)
    {
        if (!catalog.TryGet("ViewerPreferences", out PdfObject? raw) || doc.ResolveDict(raw) is not { } vp)
            return false;
        return vp.TryGet("DisplayDocTitle", out PdfObject? val) && val is PdfBool b && b.Value;
    }

    private static void AuditMetadata(
        PdfConformanceProfile profile, bool isPdfA, bool isPdfA1, bool isPdfA2, bool isPdfA3, bool isPdfA4,
        bool hasXmp, string? xmpXml, PdfReaderDocument doc, PdfDict catalog, List<PdfConformanceFinding> findings)
    {
        if (!hasXmp)
        {
            findings.Add(new PdfConformanceFinding(
                isPdfA ? "PDFA-XMP-001" : "PDFUA-XMP-001",
                PdfConformanceSeverity.Error,
                "Metadata",
                "Catalog /Metadata XMP stream is missing."));
            return;
        }

        if (isPdfA)
        {
            if (catalog.TryGet("Metadata", out PdfObject? rawMeta) && doc.ResolveStream(rawMeta) is { } metaStm &&
                metaStm.Dict.ContainsKey("Filter"))
            {
                findings.Add(new PdfConformanceFinding(
                    "PDFA-XMP-004",
                    PdfConformanceSeverity.Error,
                    "Metadata",
                    "PDF/A requires catalog /Metadata XMP stream to be uncompressed (no /Filter entry)."));
            }

            bool hasValidId = doc.Trailer.TryGet("ID", out PdfObject? rawId) &&
                              doc.ResolveArray(rawId) is { Count: >= 2 } idArr &&
                              doc.Resolve(idArr[0]) is PdfString id0 && id0.RawBytes.Length > 0 &&
                              doc.Resolve(idArr[1]) is PdfString id1 && id1.RawBytes.Length > 0;
            if (!hasValidId)
            {
                findings.Add(new PdfConformanceFinding(
                    "PDFA-ID-001",
                    PdfConformanceSeverity.Error,
                    "Structure",
                    "PDF/A requires a two-element trailer /ID file identifier array."));
            }
        }

        if (!ValidateXmpXmlAndSync(profile, isPdfA, xmpXml!, doc, out XDocument? xDoc, findings) || xDoc is null)
        {
            _ = catalog;
            return;
        }

        if (isPdfA1 || isPdfA2 || isPdfA3)
        {
            string expectedPart = isPdfA1 ? "1" : (isPdfA2 ? "2" : "3");
            string expectedConf = profile switch
            {
                PdfConformanceProfile.PdfA2u or PdfConformanceProfile.PdfA3u => "U",
                PdfConformanceProfile.PdfA1a or PdfConformanceProfile.PdfA2a or PdfConformanceProfile.PdfA3a => "A",
                _ => "B"
            };
            bool hasPart = HasXmpPropertyValue(xDoc, PdfAIdNs, "part", expectedPart);
            bool hasConf = HasXmpPropertyValue(xDoc, PdfAIdNs, "conformance", expectedConf);
            if (!hasPart || !hasConf)
            {
                findings.Add(new PdfConformanceFinding(
                    "PDFA-XMP-002",
                    PdfConformanceSeverity.Error,
                    "Metadata",
                    $"XMP /Metadata does not declare pdfaid:part={expectedPart} and pdfaid:conformance={expectedConf}."));
            }
        }
        else if (isPdfA4)
        {
            AuditPdfA4XmpMetadata(profile, xDoc, findings);
        }
        else if (profile == PdfConformanceProfile.PdfUa1)
        {
            if (!HasXmpPropertyValue(xDoc, PdfUaIdNs, "part", "1"))
            {
                findings.Add(new PdfConformanceFinding(
                    "PDFUA-XMP-002",
                    PdfConformanceSeverity.Error,
                    "Metadata",
                    "XMP /Metadata does not declare pdfuaid:part=1 for PDF/UA-1 conformance."));
            }
        }
        else if (profile == PdfConformanceProfile.PdfUa2)
        {
            AuditPdfUa2XmpMetadata(xDoc, findings);
        }

        if (profile is PdfConformanceProfile.PdfUa1 or PdfConformanceProfile.PdfUa2 && !HasDocumentTitle(doc, xDoc))
        {
            findings.Add(new PdfConformanceFinding(
                "PDFUA-TITLE-001",
                PdfConformanceSeverity.Error,
                "Metadata",
                $"{profile} requires a non-empty document Title in metadata."));
        }
        _ = catalog;
    }

    private static bool HasDocumentTitle(PdfReaderDocument doc, XDocument xDoc)
    {
        if (doc.Trailer.TryGet("Info", out PdfObject? rawInfo) && doc.ResolveDict(rawInfo) is { } info &&
            info.TryGet("Title", out PdfObject? titleObj) && doc.Resolve(titleObj) is PdfString s &&
            !string.IsNullOrWhiteSpace(s.ToDecodedText()))
        {
            return true;
        }
        XNamespace dcNs = "http://purl.org/dc/elements/1.1/";
        XNamespace rdfNs = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
        return xDoc.Descendants(dcNs + "title")
            .Descendants(rdfNs + "li")
            .Any(li => !string.IsNullOrWhiteSpace(li.Value));
    }

    private static bool AuditFonts(PdfReaderDocument doc, bool requiresUnicode, List<PdfConformanceFinding> findings)
    {
        bool anyNonEmbedded = false;
        var seenFontIds = new HashSet<int>();
        var seenFormIds = new HashSet<int>();

        for (int p = 1; p <= doc.PageCount; p++)
        {
            PdfReaderPage page = doc.GetPage(p);
            AuditFontsInResources(doc, page.EffectiveResources, p, requiresUnicode, seenFontIds, seenFormIds, 0, ref anyNonEmbedded, findings);

            if (page.PageDict.TryGet("Annots", out PdfObject? rawAnnots) && doc.ResolveArray(rawAnnots) is { } annotsArr)
            {
                foreach (PdfObject annotItem in annotsArr.Items)
                {
                    if (doc.ResolveDict(annotItem) is { } annotDict &&
                        annotDict.TryGet("AP", out PdfObject? rawAp) &&
                        doc.ResolveDict(rawAp) is { } apDict)
                    {
                        AuditFontsInAppearanceDict(doc, apDict, p, requiresUnicode, seenFontIds, seenFormIds, 0, ref anyNonEmbedded, findings);
                    }
                }
            }
        }

        if (doc.Catalog?.TryGet("AcroForm", out PdfObject? rawAf) == true && doc.ResolveDict(rawAf) is { } afDict)
        {
            if (afDict.TryGet("DR", out PdfObject? rawDr) && doc.ResolveDict(rawDr) is { } drDict)
            {
                AuditFontsInResources(doc, drDict, 0, requiresUnicode, seenFontIds, seenFormIds, 0, ref anyNonEmbedded, findings);
            }
        }

        return anyNonEmbedded;
    }

    private static void AuditFontsInAppearanceDict(
        PdfReaderDocument doc,
        PdfDict apDict,
        int pageNumber,
        bool requiresUnicode,
        HashSet<int> seenFontIds,
        HashSet<int> seenFormIds,
        int depth,
        ref bool anyNonEmbedded,
        List<PdfConformanceFinding> findings)
    {
        if (depth > 4) return;
        foreach (PdfObject entry in apDict.Entries.Values)
        {
            if (entry is PdfIndirectRef rf && !seenFormIds.Add(rf.ObjectNumber))
                continue;
            PdfObject? resolved = doc.Resolve(entry);
            if (resolved is PdfStream stm &&
                string.Equals(stm.Dict.GetName("Subtype"), "Form", StringComparison.Ordinal) &&
                stm.Dict.TryGet("Resources", out PdfObject? rawFormRes) &&
                doc.ResolveDict(rawFormRes) is { } formRes)
            {
                AuditFontsInResources(doc, formRes, pageNumber, requiresUnicode, seenFontIds, seenFormIds, depth + 1, ref anyNonEmbedded, findings);
            }
            else if (resolved is PdfDict subAp)
            {
                AuditFontsInAppearanceDict(doc, subAp, pageNumber, requiresUnicode, seenFontIds, seenFormIds, depth + 1, ref anyNonEmbedded, findings);
            }
        }
    }

    private static void AuditFontsInResources(
        PdfReaderDocument doc,
        PdfDict resources,
        int pageNumber,
        bool requiresUnicode,
        HashSet<int> seenFontIds,
        HashSet<int> seenFormIds,
        int depth,
        ref bool anyNonEmbedded,
        List<PdfConformanceFinding> findings)
    {
        if (depth > 8) return;

        if (resources.TryGet("Font", out PdfObject? rawFonts) && doc.ResolveDict(rawFonts) is { } fontDict)
        {
            foreach (KeyValuePair<string, PdfObject> kvp in fontDict.Entries)
            {
                if (kvp.Value is PdfIndirectRef rf && !seenFontIds.Add(rf.ObjectNumber))
                    continue;
                if (doc.ResolveDict(kvp.Value) is not { } fDict)
                    continue;

                string? subtype = fDict.GetName("Subtype");
                if (string.Equals(subtype, "Type3", StringComparison.Ordinal))
                    continue;

                bool embedded = IsFontEmbedded(doc, fDict, subtype);
                if (!embedded)
                {
                    anyNonEmbedded = true;
                    string baseFont = fDict.GetName("BaseFont") ?? kvp.Key;
                    findings.Add(new PdfConformanceFinding(
                        "PDFA-FONT-001",
                        PdfConformanceSeverity.Error,
                        "Fonts",
                        $"Font '{baseFont}' on page {pageNumber} is not embedded (/FontFile, /FontFile2, or /FontFile3 missing).",
                        pageNumber));
                }

                if (requiresUnicode && !fDict.ContainsKey("ToUnicode"))
                {
                    string baseFont = fDict.GetName("BaseFont") ?? kvp.Key;
                    findings.Add(new PdfConformanceFinding(
                        "PDFA-UNI-001",
                        PdfConformanceSeverity.Error,
                        "Fonts",
                        $"Font '{baseFont}' on page {pageNumber} lacks a /ToUnicode CMap required for Unicode/Accessible conformance.",
                        pageNumber));
                }
            }
        }

        if (resources.TryGet("XObject", out PdfObject? rawXo) && doc.ResolveDict(rawXo) is { } xoDict)
        {
            foreach (PdfObject xoRef in xoDict.Entries.Values)
            {
                if (xoRef is PdfIndirectRef rf && !seenFormIds.Add(rf.ObjectNumber))
                    continue;
                if (doc.ResolveStream(xoRef) is not { } stm)
                    continue;
                if (!string.Equals(stm.Dict.GetName("Subtype"), "Form", StringComparison.Ordinal))
                    continue;
                if (stm.Dict.TryGet("Resources", out PdfObject? rawFormRes) && doc.ResolveDict(rawFormRes) is { } formRes)
                {
                    AuditFontsInResources(doc, formRes, pageNumber, requiresUnicode, seenFontIds, seenFormIds, depth + 1, ref anyNonEmbedded, findings);
                }
            }
        }
    }

    private static bool IsFontEmbedded(PdfReaderDocument doc, PdfDict fontDict, string? subtype)
    {
        if (string.Equals(subtype, "Type0", StringComparison.Ordinal))
        {
            if (fontDict.TryGet("DescendantFonts", out PdfObject? rawDesc) && doc.ResolveArray(rawDesc) is { Count: > 0 } descArr &&
                doc.ResolveDict(descArr[0]) is { } cidFont)
            {
                return HasFontDescriptorStream(doc, cidFont);
            }
            return false;
        }
        return HasFontDescriptorStream(doc, fontDict);
    }

    private static bool HasFontDescriptorStream(PdfReaderDocument doc, PdfDict dict)
    {
        if (!dict.TryGet("FontDescriptor", out PdfObject? rawFd) || doc.ResolveDict(rawFd) is not { } fd)
            return false;

        foreach (string key in new[] { "FontFile", "FontFile2", "FontFile3" })
        {
            if (fd.TryGet(key, out PdfObject? rawFontStm) &&
                doc.ResolveStream(rawFontStm) is { } fontStm &&
                fontStm.RawData.Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static void AuditAttachments(
        PdfConformanceProfile profile, PdfReaderDocument doc, PdfDict catalog,
        bool isPdfA1, bool isPdfA2, bool isPdfA3, bool isPdfA4, List<PdfConformanceFinding> findings)
    {
        if (!catalog.TryGet("Names", out PdfObject? rawNames) || doc.ResolveDict(rawNames) is not { } names ||
            !names.TryGet("EmbeddedFiles", out PdfObject? rawEf) || doc.ResolveDict(rawEf) is not { } efDict)
        {
            return;
        }

        var files = new List<(string Name, PdfDict Spec)>();
        var visitedNodes = new HashSet<PdfDict>(ReferenceEqualityComparer.Instance);
        CollectEmbeddedFiles(doc, efDict, files, visitedNodes, depth: 0);
        if (files.Count == 0) return;

        if (isPdfA1)
        {
            findings.Add(new PdfConformanceFinding(
                "PDFA1-ATT-001",
                PdfConformanceSeverity.Error,
                "Attachments",
                $"PDF/A-1 (ISO 19005-1) prohibits embedded file attachments ({files.Count} found)."));
            return;
        }

        bool allowArbitraryAssociatedFiles = isPdfA3 || profile is PdfConformanceProfile.PdfA4f or PdfConformanceProfile.PdfA4e;
        bool pdfOnlyAttachments = isPdfA2 || profile == PdfConformanceProfile.PdfA4;

        foreach ((string name, PdfDict spec) in files)
        {
            string? subtype = null;
            if (spec.TryGet("EF", out PdfObject? rawEfMap) && doc.ResolveDict(rawEfMap) is { } efMap &&
                efMap.TryGet("F", out PdfObject? rawStream) && doc.ResolveStream(rawStream) is { } efStm)
            {
                subtype = efStm.Dict.GetName("Subtype");
            }

            if (pdfOnlyAttachments)
            {
                bool isPdf = name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(subtype, "application#2Fpdf", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(subtype, "application/pdf", StringComparison.OrdinalIgnoreCase);
                if (!isPdf)
                {
                    findings.Add(new PdfConformanceFinding(
                        isPdfA4 ? "PDFA4-ATT-001" : "PDFA2-ATT-001",
                        PdfConformanceSeverity.Error,
                        "Attachments",
                        $"{profile} restricts embedded files to PDF documents; '{name}' is not declared as application/pdf."));
                }
            }
            else if (allowArbitraryAssociatedFiles && !spec.ContainsKey("AFRelationship"))
            {
                findings.Add(new PdfConformanceFinding(
                    isPdfA4 ? "PDFA4-AF-001" : "PDFA3-AF-001",
                    PdfConformanceSeverity.Error,
                    "Attachments",
                    $"{profile} attachment '{name}' must declare /AFRelationship."));
            }
        }

        if (allowArbitraryAssociatedFiles && !catalog.ContainsKey("AF"))
        {
            findings.Add(new PdfConformanceFinding(
                isPdfA4 ? "PDFA4-AF-002" : "PDFA3-AF-002",
                PdfConformanceSeverity.Error,
                "Attachments",
                $"{profile} document with /EmbeddedFiles must declare catalog /AF associated-file references."));
        }
    }

    private static void CollectEmbeddedFiles(
        PdfReaderDocument doc,
        PdfDict treeNode,
        List<(string Name, PdfDict Spec)> output,
        HashSet<PdfDict> visitedNodes,
        int depth)
    {
        if (depth > 32 || !visitedNodes.Add(treeNode))
            return;
        if (treeNode.TryGet("Names", out PdfObject? rawNames) && doc.ResolveArray(rawNames) is { } namesArr)
        {
            for (int i = 0; i + 1 < namesArr.Count; i += 2)
            {
                string fileName = doc.Resolve(namesArr[i]) is PdfString ps ? ps.ToDecodedText() : $"Attachment{i / 2}";
                if (doc.ResolveDict(namesArr[i + 1]) is { } spec)
                    output.Add((fileName, spec));
            }
        }
        if (treeNode.TryGet("Kids", out PdfObject? rawKids) && doc.ResolveArray(rawKids) is { } kids)
        {
            foreach (PdfObject kid in kids.Items)
                if (doc.ResolveDict(kid) is { } kDict) CollectEmbeddedFiles(doc, kDict, output, visitedNodes, depth + 1);
        }
    }

    private static void AuditTaggedStructure(
        PdfConformanceProfile profile, PdfReaderDocument doc, PdfDict catalog,
        bool hasStructTreeRoot, bool hasMarkInfoMarked, bool hasLang, bool displayDocTitle,
        List<PdfConformanceFinding> findings)
    {
        if (!hasStructTreeRoot)
        {
            findings.Add(new PdfConformanceFinding(
                "PDFUA-STRUCT-001",
                PdfConformanceSeverity.Error,
                "Structure",
                $"{profile} requires Tagged PDF catalog /StructTreeRoot."));
        }
        else if (catalog.TryGet("StructTreeRoot", out PdfObject? rawStructRoot) &&
                 doc.ResolveDict(rawStructRoot) is { } structRootDict)
        {
            if (!HasSubstantiveStructureElements(doc, structRootDict))
            {
                findings.Add(new PdfConformanceFinding(
                    "PDFUA-STRUCT-002",
                    PdfConformanceSeverity.Error,
                    "Structure",
                    $"{profile} /StructTreeRoot is hollow and contains no content structure elements or marked-content references."));
            }

            if (!structRootDict.TryGet("ParentTree", out PdfObject? rawPt) || doc.ResolveDict(rawPt) is null)
            {
                findings.Add(new PdfConformanceFinding(
                    "PDFUA-STRUCT-003",
                    PdfConformanceSeverity.Error,
                    "Structure",
                    $"{profile} /StructTreeRoot requires a valid /ParentTree number tree dictionary."));
            }
        }
        if (!hasMarkInfoMarked)
        {
            findings.Add(new PdfConformanceFinding(
                "PDFUA-MARK-001",
                PdfConformanceSeverity.Error,
                "Structure",
                $"{profile} requires catalog /MarkInfo << /Marked true >>."));
        }
        if (!hasLang)
        {
            findings.Add(new PdfConformanceFinding(
                "PDFUA-LANG-001",
                PdfConformanceSeverity.Error,
                "Structure",
                $"{profile} requires catalog /Lang natural language tag."));
        }
        if (profile is PdfConformanceProfile.PdfUa1 or PdfConformanceProfile.PdfUa2 && !displayDocTitle)
        {
            findings.Add(new PdfConformanceFinding(
                "PDFUA-VPREF-001",
                PdfConformanceSeverity.Error,
                "Structure",
                $"{profile} requires catalog /ViewerPreferences << /DisplayDocTitle true >>."));
        }

        for (int p = 1; p <= doc.PageCount; p++)
        {
            PdfReaderPage page = doc.GetPage(p);
            if (!string.Equals(page.PageDict.GetName("Tabs"), "S", StringComparison.Ordinal))
            {
                findings.Add(new PdfConformanceFinding(
                    "PDFUA-TABS-001",
                    profile is PdfConformanceProfile.PdfUa1 or PdfConformanceProfile.PdfUa2
                        ? PdfConformanceSeverity.Warning
                        : PdfConformanceSeverity.Info,
                    "Structure",
                    $"Page {p} recommends /Tabs /S structure reading order.",
                    p));
            }
        }
    }

    private static string? TryGetStringOrName(PdfReaderDocument doc, PdfDict dict, string key)
    {
        if (!dict.TryGet(key, out PdfObject? raw)) return null;
        return doc.Resolve(raw) switch
        {
            PdfString ps => ps.ToDecodedText(),
            PdfName pn => pn.Name,
            _ => null
        };
    }
}
