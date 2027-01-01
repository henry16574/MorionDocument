using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document.Pdf;

public static partial class PdfConformanceAuditor
{
    private static readonly XNamespace PdfNs = "http://ns.adobe.com/pdf/1.3/";
    private static readonly XNamespace DcNs = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace XmpNs = "http://ns.adobe.com/xap/1.0/";
    private static readonly XNamespace PdfAIdNs = "http://www.aiim.org/pdfa/ns/id/";
    private static readonly XNamespace PdfUaIdNs = "http://www.aiim.org/pdfua/ns/id/";
    private static readonly XNamespace RdfNs = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";

    private static bool ValidateXmpXmlAndSync(
        PdfConformanceProfile profile,
        bool isPdfA,
        string xmpXml,
        PdfReaderDocument doc,
        out XDocument? parsedDoc,
        List<PdfConformanceFinding> findings)
    {
        parsedDoc = null;
        XDocument xDoc;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersFromEntities = 1024,
                MaxCharactersInDocument = OoxmlXmlSecurity.DefaultMaxCharactersInDocument
            };
            using var sr = new StringReader(xmpXml);
            using var xr = XmlReader.Create(sr, settings);
            xDoc = XDocument.Load(xr);
        }
        catch (XmlException ex)
        {
            findings.Add(new PdfConformanceFinding(
                isPdfA ? "PDFA-XMP-003" : "PDFUA-XMP-003",
                PdfConformanceSeverity.Error,
                "Metadata",
                $"Catalog /Metadata XMP stream is not well-formed XML: {ex.Message}"));
            return false;
        }

        parsedDoc = xDoc;

        if (doc.Trailer.TryGet("Info", out PdfObject? rawInfo) && doc.ResolveDict(rawInfo) is { } info)
        {
            string syncRuleId = isPdfA ? "PDFA-XMP-SYNC-001" : "PDFUA-XMP-SYNC-001";
            CheckInfoXmpSync(doc, info, "Producer", GetXmpPropertyValue(xDoc, PdfNs, "Producer"), "pdf:Producer", profile, syncRuleId, findings);
            CheckInfoXmpSync(doc, info, "Creator", GetXmpPropertyValue(xDoc, XmpNs, "CreatorTool"), "xmp:CreatorTool", profile, syncRuleId, findings);
            CheckInfoXmpSync(doc, info, "Keywords", GetXmpPropertyValue(xDoc, PdfNs, "Keywords"), "pdf:Keywords", profile, syncRuleId, findings);
            CheckInfoXmpSync(doc, info, "Title", GetXmpListOrPropertyValue(xDoc, DcNs, "title"), "dc:title", profile, syncRuleId, findings);
            CheckInfoXmpSync(doc, info, "Author", GetXmpListOrPropertyValue(xDoc, DcNs, "creator"), "dc:creator", profile, syncRuleId, findings);
            CheckInfoXmpSync(doc, info, "Subject", GetXmpListOrPropertyValue(xDoc, DcNs, "description"), "dc:description", profile, syncRuleId, findings);
        }

        return true;
    }

    private static void CheckInfoXmpSync(
        PdfReaderDocument doc,
        PdfDict info,
        string infoKey,
        string? xmpValue,
        string xmpLabel,
        PdfConformanceProfile profile,
        string ruleId,
        List<PdfConformanceFinding> findings)
    {
        if (!info.TryGet(infoKey, out PdfObject? rawVal) || doc.Resolve(rawVal) is not PdfString infoStr)
            return;

        string infoText = infoStr.ToDecodedText().Trim();
        if (!string.IsNullOrEmpty(infoText) && !string.IsNullOrEmpty(xmpValue) &&
            !string.Equals(infoText, xmpValue, StringComparison.Ordinal))
        {
            findings.Add(new PdfConformanceFinding(
                ruleId,
                PdfConformanceSeverity.Error,
                "Metadata",
                $"{profile} metadata mismatch: /Info /{infoKey} '{infoText}' does not match XMP <{xmpLabel}> '{xmpValue}'."));
        }
    }

    private static string? GetXmpListOrPropertyValue(XDocument xDoc, XNamespace ns, string localName)
    {
        XElement? container = xDoc.Descendants(ns + localName).FirstOrDefault();
        if (container is null)
            return GetXmpPropertyValue(xDoc, ns, localName);

        string? liVal = container.Descendants(RdfNs + "li").FirstOrDefault()?.Value?.Trim();
        if (!string.IsNullOrEmpty(liVal))
            return liVal;

        string directVal = container.Value.Trim();
        return string.IsNullOrEmpty(directVal) ? null : directVal;
    }

    private static bool HasSubstantiveStructureElements(PdfReaderDocument doc, PdfDict structRoot)
    {
        if (!structRoot.TryGet("K", out PdfObject? rawKids) || rawKids is null)
            return false;

        var visited = new HashSet<int>();
        return ContainsContentOrChildStructureElement(doc, rawKids, insideDocumentWrapper: false, visited, depth: 0);
    }

    private static bool ContainsContentOrChildStructureElement(
        PdfReaderDocument doc,
        PdfObject raw,
        bool insideDocumentWrapper,
        HashSet<int> visited,
        int depth)
    {
        if (depth > 16) return false;
        if (raw is PdfIndirectRef rf && (rf.ObjectNumber <= 0 || !visited.Add(rf.ObjectNumber)))
            return false;

        PdfObject? resolved = doc.Resolve(raw);
        if (resolved is PdfNumber)
            return true; // Direct MCID integer

        if (resolved is PdfArray arr)
        {
            foreach (PdfObject item in arr.Items)
            {
                if (ContainsContentOrChildStructureElement(doc, item, insideDocumentWrapper, visited, depth + 1))
                    return true;
            }
            return false;
        }

        if (resolved is not PdfDict dict)
            return false;

        string? typeName = dict.GetName("Type");
        if (string.Equals(typeName, "MCR", StringComparison.Ordinal) ||
            string.Equals(typeName, "OBJR", StringComparison.Ordinal))
        {
            return true;
        }

        string? role = dict.GetName("S");
        bool isDocWrapper = !insideDocumentWrapper &&
                            string.Equals(role, "Document", StringComparison.Ordinal);
        if (!string.IsNullOrWhiteSpace(role) && !isDocWrapper)
            return true;

        if (dict.TryGet("K", out PdfObject? childK) && childK is not null)
        {
            return ContainsContentOrChildStructureElement(
                doc, childK, insideDocumentWrapper || isDocWrapper, visited, depth + 1);
        }

        return false;
    }

    private static string? GetXmpPropertyValue(XDocument xDoc, XNamespace ns, string localName)
    {
        XName targetName = ns + localName;
        string? elemValue = xDoc.Descendants(targetName).FirstOrDefault()?.Value?.Trim();
        if (!string.IsNullOrEmpty(elemValue))
            return elemValue;

        foreach (XElement desc in xDoc.Descendants(RdfNs + "Description"))
        {
            string? attrVal = desc.Attribute(targetName)?.Value?.Trim();
            if (!string.IsNullOrEmpty(attrVal))
                return attrVal;
        }

        return null;
    }

    private static bool HasXmpPropertyValue(XDocument xDoc, XNamespace ns, string localName, string expectedValue)
    {
        XName targetName = ns + localName;
        if (xDoc.Descendants(targetName).Any(el => string.Equals(el.Value.Trim(), expectedValue, StringComparison.Ordinal)))
            return true;

        return xDoc.Descendants(RdfNs + "Description")
            .Any(desc => string.Equals(desc.Attribute(targetName)?.Value?.Trim(), expectedValue, StringComparison.Ordinal));
    }

    private static void AuditPdfA4XmpMetadata(
        PdfConformanceProfile profile,
        XDocument xDoc,
        List<PdfConformanceFinding> findings)
    {
        bool hasPart4 = HasXmpPropertyValue(xDoc, PdfAIdNs, "part", "4");
        bool hasRev2020 = HasXmpPropertyValue(xDoc, PdfAIdNs, "rev", "2020");
        if (!hasPart4 || !hasRev2020)
        {
            findings.Add(new PdfConformanceFinding(
                "PDFA4-XMP-001",
                PdfConformanceSeverity.Error,
                "Metadata",
                "PDF/A-4 XMP /Metadata must declare pdfaid:part=4 and pdfaid:rev=2020."));
        }

        if (profile == PdfConformanceProfile.PdfA4f && !HasXmpPropertyValue(xDoc, PdfAIdNs, "conformance", "F"))
        {
            findings.Add(new PdfConformanceFinding(
                "PDFA4-XMP-001",
                PdfConformanceSeverity.Error,
                "Metadata",
                "PDF/A-4f XMP /Metadata must declare pdfaid:conformance=F."));
        }
        else if (profile == PdfConformanceProfile.PdfA4e && !HasXmpPropertyValue(xDoc, PdfAIdNs, "conformance", "E"))
        {
            findings.Add(new PdfConformanceFinding(
                "PDFA4-XMP-001",
                PdfConformanceSeverity.Error,
                "Metadata",
                "PDF/A-4e XMP /Metadata must declare pdfaid:conformance=E."));
        }
    }

    private static void AuditPdfUa2XmpMetadata(XDocument xDoc, List<PdfConformanceFinding> findings)
    {
        bool hasPart2 = HasXmpPropertyValue(xDoc, PdfUaIdNs, "part", "2");
        bool hasRev2024 = HasXmpPropertyValue(xDoc, PdfUaIdNs, "rev", "2024");
        if (!hasPart2 || !hasRev2024)
        {
            findings.Add(new PdfConformanceFinding(
                "PDFUA2-XMP-001",
                PdfConformanceSeverity.Error,
                "Metadata",
                "PDF/UA-2 XMP /Metadata must declare pdfuaid:part=2 and pdfuaid:rev=2024."));
        }
    }

    private static void AuditExtendedConformanceRules(
        PdfConformanceProfile profile,
        PdfReaderDocument doc,
        PdfDict catalog,
        string? xmpXml,
        bool hasStructTreeRoot,
        List<PdfConformanceFinding> findings)
    {
        _ = xmpXml;

        if (profile is PdfConformanceProfile.PdfA1b or PdfConformanceProfile.PdfA1a)
        {
            AuditPdfA1Constraints(doc, catalog, findings);
            return;
        }

        if (profile is PdfConformanceProfile.PdfA4 or PdfConformanceProfile.PdfA4f or PdfConformanceProfile.PdfA4e)
        {
            if (!string.Equals(doc.PdfVersion, "2.0", StringComparison.Ordinal))
            {
                findings.Add(new PdfConformanceFinding(
                    "PDFA4-VER-001",
                    PdfConformanceSeverity.Error,
                    "Structure",
                    $"{profile} (ISO 19005-4) requires PDF 2.0 header/version; observed '{doc.PdfVersion}'."));
            }
            return;
        }

        if (profile == PdfConformanceProfile.PdfUa2)
        {
            if (!string.Equals(doc.PdfVersion, "2.0", StringComparison.Ordinal))
            {
                findings.Add(new PdfConformanceFinding(
                    "PDFUA2-VER-001",
                    PdfConformanceSeverity.Error,
                    "Structure",
                    $"PDF/UA-2 (ISO 14289-2) requires PDF 2.0; observed '{doc.PdfVersion}'."));
            }

            if (hasStructTreeRoot && !HasPdf20StandardNamespace(doc, catalog))
            {
                findings.Add(new PdfConformanceFinding(
                    "PDFUA2-NS-001",
                    PdfConformanceSeverity.Error,
                    "Structure",
                    "PDF/UA-2 requires /StructTreeRoot /Namespaces declaring ISO 32000-2 standard namespace (http://iso.org/pdf2/ssn)."));
            }
        }
    }

    private static void AuditPdfA1Constraints(PdfReaderDocument doc, PdfDict catalog, List<PdfConformanceFinding> findings)
    {
        if (!string.Equals(doc.PdfVersion, "1.4", StringComparison.Ordinal))
        {
            findings.Add(new PdfConformanceFinding(
                "PDFA1-VER-001",
                PdfConformanceSeverity.Error,
                "Structure",
                $"PDF/A-1 (ISO 19005-1) requires PDF 1.4; observed '{doc.PdfVersion}'."));
        }

        if (doc.UsesXrefStream)
        {
            findings.Add(new PdfConformanceFinding(
                "PDFA1-XREF-001",
                PdfConformanceSeverity.Error,
                "Structure",
                "PDF/A-1 (ISO 19005-1) prohibits PDF 1.5+ Cross-Reference Streams (/Type /XRef) and Object Streams."));
        }

        if (catalog.ContainsKey("OCProperties"))
        {
            findings.Add(new PdfConformanceFinding(
                "PDFA1-OCG-001",
                PdfConformanceSeverity.Error,
                "Structure",
                "PDF/A-1 (ISO 19005-1) prohibits Optional Content Groups (/OCProperties)."));
        }

        var visitedForms = new HashSet<int>();
        for (int p = 1; p <= doc.PageCount; p++)
        {
            PdfReaderPage page = doc.GetPage(p);
            if (page.PageDict.TryGet("Group", out PdfObject? rawPageGroup) &&
                doc.ResolveDict(rawPageGroup) is { } pageGroup &&
                string.Equals(pageGroup.GetName("S"), "Transparency", StringComparison.Ordinal))
            {
                findings.Add(new PdfConformanceFinding(
                    "PDFA1-TRANS-001",
                    PdfConformanceSeverity.Error,
                    "Color",
                    $"PDF/A-1 prohibits page transparency groups (/Group /S /Transparency) on page {p}.",
                    p));
            }

            AuditPdfA1ResourcesTransparency(doc, page.EffectiveResources, p, visitedForms, depth: 0, findings);
        }
    }

    private static void AuditPdfA1ResourcesTransparency(
        PdfReaderDocument doc,
        PdfDict res,
        int pageNumber,
        HashSet<int> visitedForms,
        int depth,
        List<PdfConformanceFinding> findings)
    {
        if (depth > 8) return;

        if (res.TryGet("ExtGState", out PdfObject? rawGs) && doc.ResolveDict(rawGs) is { } gsDict)
        {
            foreach (KeyValuePair<string, PdfObject> kvp in gsDict.Entries)
            {
                if (doc.ResolveDict(kvp.Value) is not { } gs) continue;
                double? ca = gs.GetDouble("ca");
                double? bigCa = gs.GetDouble("CA");
                if ((ca.HasValue && ca.Value < 0.999) || (bigCa.HasValue && bigCa.Value < 0.999))
                {
                    findings.Add(new PdfConformanceFinding(
                        "PDFA1-TRANS-001",
                        PdfConformanceSeverity.Error,
                        "Color",
                        $"PDF/A-1 prohibits transparency on page {pageNumber}: ExtGState '{kvp.Key}' has alpha < 1.0.",
                        pageNumber));
                    break;
                }
            }
        }

        if (res.TryGet("XObject", out PdfObject? rawXo) && doc.ResolveDict(rawXo) is { } xoDict)
        {
            foreach (KeyValuePair<string, PdfObject> kvp in xoDict.Entries)
            {
                if (kvp.Value is PdfIndirectRef rf && !visitedForms.Add(rf.ObjectNumber))
                    continue;
                if (doc.ResolveStream(kvp.Value) is not { } stm) continue;
                string? subtype = stm.Dict.GetName("Subtype");
                if (string.Equals(subtype, "Image", StringComparison.Ordinal) &&
                    stm.Dict.ContainsKey("SMask"))
                {
                    findings.Add(new PdfConformanceFinding(
                        "PDFA1-TRANS-001",
                        PdfConformanceSeverity.Error,
                        "Color",
                        $"PDF/A-1 prohibits image soft masks (/SMask) on page {pageNumber} (XObject '{kvp.Key}').",
                        pageNumber));
                    break;
                }

                if (string.Equals(subtype, "Form", StringComparison.Ordinal))
                {
                    if (stm.Dict.TryGet("Group", out PdfObject? rawGrp) &&
                        doc.ResolveDict(rawGrp) is { } grp &&
                        string.Equals(grp.GetName("S"), "Transparency", StringComparison.Ordinal))
                    {
                        findings.Add(new PdfConformanceFinding(
                            "PDFA1-TRANS-001",
                            PdfConformanceSeverity.Error,
                            "Color",
                            $"PDF/A-1 prohibits Form XObject transparency groups (/Group /S /Transparency) on page {pageNumber} (XObject '{kvp.Key}').",
                            pageNumber));
                    }

                    if (stm.Dict.TryGet("Resources", out PdfObject? rawFormRes) &&
                        doc.ResolveDict(rawFormRes) is { } formRes)
                    {
                        AuditPdfA1ResourcesTransparency(doc, formRes, pageNumber, visitedForms, depth + 1, findings);
                    }
                }
            }
        }
    }

    private static bool HasPdf20StandardNamespace(PdfReaderDocument doc, PdfDict catalog)
    {
        if (!catalog.TryGet("StructTreeRoot", out PdfObject? rawRoot) ||
            doc.ResolveDict(rawRoot) is not { } rootDict)
        {
            return false;
        }

        if (!rootDict.TryGet("Namespaces", out PdfObject? rawNs) ||
            doc.ResolveArray(rawNs) is not { } nsArr)
        {
            return false;
        }

        foreach (PdfObject item in nsArr.Items)
        {
            if (doc.ResolveDict(item) is not { } nsDict) continue;
            string? nsUri = TryGetStringOrName(doc, nsDict, "NS");
            if (string.Equals(nsUri, "http://iso.org/pdf2/ssn", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
