using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document;

/// <summary>
/// Validates OPC packaging, ContentTypes, relationships, XML well-formedness, and format-specific OOXML invariants.
/// </summary>
public static class OoxmlPackageValidator
{
    private const string OfficeDocumentRelType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    private const string StrictOfficeDocumentRelType =
        "http://purl.oclc.org/ooxml/officeDocument/relationships/officeDocument";
    private const string ThemeRelType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";
    private const string StrictThemeRelType =
        "http://purl.oclc.org/ooxml/officeDocument/relationships/theme";
    private const string SlideRelType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide";
    private const string StrictSlideRelType =
        "http://purl.oclc.org/ooxml/officeDocument/relationships/slide";

    /// <summary>Validates an OOXML or Flat OPC XML file on disk against OPC and ECMA-376 structural rules.</summary>
    public static OoxmlValidationReport Validate(string path, OoxmlDocumentKind? expectedKind = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using FileStream fs = File.OpenRead(path);
        OoxmlValidationReport report = Validate(fs, expectedKind);
        if (OoxmlFormatCatalog.IsMacroEnabledExtension(path) &&
            report.Issues.All(i => i.Code != "OPC_MACRO_NOT_SUPPORTED"))
        {
            var issues = new List<OoxmlValidationIssue>(report.Issues);
            AddError(issues, Path.GetFileName(path), "OPC_MACRO_NOT_SUPPORTED",
                $"Macro-enabled or legacy binary format '{Path.GetExtension(path)}' is strictly prohibited.");
            return new OoxmlValidationReport(report.DetectedKind, issues, report.PartNames);
        }

        return report;
    }

    /// <summary>Validates an OOXML or Flat OPC XML stream against OPC and ECMA-376 structural rules.</summary>
    public static OoxmlValidationReport Validate(Stream stream, OoxmlDocumentKind? expectedKind = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var issues = new List<OoxmlValidationIssue>();
        var partNames = new List<string>();
        var xmlDocs = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);

        byte[] rawBytes = FlatOpcXmlConverter.ReadStreamBytes(stream);
        if (FlatOpcXmlConverter.IsFlatOpcXml(rawBytes))
        {
            try
            {
                rawBytes = FlatOpcXmlConverter.FromFlatOpcXml(rawBytes);
            }
            catch (NotSupportedException ex)
            {
                AddError(issues, string.Empty, "OPC_MACRO_NOT_SUPPORTED", ex.Message);
                return new OoxmlValidationReport(OoxmlDocumentKind.Unknown, issues, partNames);
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException or FormatException)
            {
                AddError(issues, string.Empty, "OPC_INVALID_FLAT_XML", $"Invalid Flat OPC XML package: {ex.Message}");
                return new OoxmlValidationReport(OoxmlDocumentKind.Unknown, issues, partNames);
            }
        }

        ZipArchive archive;
        try
        {
            archive = new ZipArchive(new MemoryStream(rawBytes, writable: false), ZipArchiveMode.Read, leaveOpen: false);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            AddError(issues, string.Empty, "OPC_INVALID_ZIP", $"Package is not a valid ZIP archive: {ex.Message}");
            return new OoxmlValidationReport(OoxmlDocumentKind.Unknown, issues, partNames);
        }

        using (archive)
        {
            var entryMap = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string norm;
                try
                {
                    norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
                }
                catch (InvalidDataException ex)
                {
                    AddError(issues, entry.FullName, "OPC_PATH_TRAVERSAL", ex.Message);
                    continue;
                }

                if (string.IsNullOrEmpty(norm) || norm.EndsWith('/')) continue;
                partNames.Add(norm);
                entryMap[norm] = entry;
            }

            if (!entryMap.ContainsKey("[Content_Types].xml"))
                AddError(issues, "[Content_Types].xml", "OPC_MISSING_CONTENT_TYPES", "Missing required [Content_Types].xml part.");

            if (!entryMap.ContainsKey("_rels/.rels"))
                AddError(issues, "_rels/.rels", "OPC_MISSING_ROOT_RELS", "Missing required _rels/.rels package relationships part.");

            long totalUncompressed = 0;
            foreach (KeyValuePair<string, ZipArchiveEntry> kvp in entryMap)
            {
                if (!kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                    !kvp.Key.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)) continue;

                try
                {
                    using Stream entryStream = kvp.Value.Open();
                    xmlDocs[kvp.Key] = OoxmlXmlSecurity.LoadSecureXDocumentBounded(entryStream, ref totalUncompressed, kvp.Key);
                }
                catch (InvalidDataException ex)
                {
                    AddError(issues, kvp.Key, "OPC_ARCHIVE_SIZE_LIMIT", ex.Message);
                }
                catch (XmlException ex)
                {
                    AddError(issues, kvp.Key, "XML_MALFORMED", $"Malformed XML: {ex.Message}");
                }
            }

            xmlDocs.TryGetValue("[Content_Types].xml", out XDocument? ctDoc);
            if (OoxmlFormatCatalog.HasMacroParts(partNames, ctDoc))
            {
                string macroPart = partNames.FirstOrDefault(OoxmlFormatCatalog.IsMacroPartName) ?? "[Content_Types].xml";
                AddError(issues, macroPart, "OPC_MACRO_NOT_SUPPORTED",
                    "Macro-enabled parts (vbaProject/vbaData/macroEnabled ContentTypes) are strictly prohibited.");
            }

            ValidateRelationships(entryMap, xmlDocs, issues);
            OoxmlDocumentKind detectedKind = DetectDocumentKind(xmlDocs);

            if (expectedKind.HasValue && expectedKind.Value != OoxmlDocumentKind.Unknown &&
                detectedKind != expectedKind.Value)
            {
                AddError(issues, string.Empty, "OPC_KIND_MISMATCH",
                    $"Expected {expectedKind.Value} package, but detected {detectedKind}.");
            }

            switch (detectedKind)
            {
                case OoxmlDocumentKind.Word when MorionDocumentFeatureSwitches.EnableWord:
                    ValidateWord(xmlDocs, issues);
                    break;
                case OoxmlDocumentKind.Presentation when MorionDocumentFeatureSwitches.EnablePresentation:
                    ValidatePresentation(xmlDocs, issues);
                    break;
                case OoxmlDocumentKind.Spreadsheet when MorionDocumentFeatureSwitches.EnableSpreadsheet:
                    ValidateSpreadsheet(xmlDocs, issues);
                    break;
                case OoxmlDocumentKind.Theme: ValidateTheme(xmlDocs, issues); break;
                case OoxmlDocumentKind.PresentationSlide when MorionDocumentFeatureSwitches.EnablePresentation:
                    ValidatePresentationSlide(xmlDocs, issues);
                    break;
                case OoxmlDocumentKind.Word or OoxmlDocumentKind.Presentation or OoxmlDocumentKind.Spreadsheet or OoxmlDocumentKind.PresentationSlide:
                    AddError(issues, string.Empty, "OPC_FORMAT_DISABLED",
                        $"Validation for OOXML document kind '{detectedKind}' is disabled in this build.");
                    break;
                default:
                    AddError(issues, "_rels/.rels", "OPC_UNKNOWN_DOCUMENT_KIND",
                        "Could not identify main Open XML part (word/document.xml, ppt/presentation.xml, xl/workbook.xml, slide, or theme).");
                    break;
            }

            return new OoxmlValidationReport(detectedKind, issues, partNames);
        }
    }

    private static void AddError(List<OoxmlValidationIssue> issues, string part, string code, string msg) =>
        issues.Add(new OoxmlValidationIssue(OoxmlValidationSeverity.Error, part, code, msg));

    private static void ValidateRelationships(
        Dictionary<string, ZipArchiveEntry> entryMap,
        Dictionary<string, XDocument> xmlDocs,
        List<OoxmlValidationIssue> issues)
    {
        foreach (KeyValuePair<string, XDocument> kvp in xmlDocs)
        {
            if (!kvp.Key.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string sourceDir = ResolveSourceDirectoryForRels(kvp.Key);
            foreach (XElement rel in kvp.Value.Descendants().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? targetMode = (string?)rel.Attribute("TargetMode");
                if (string.Equals(targetMode, "External", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? target = (string?)rel.Attribute("Target");
                if (string.IsNullOrWhiteSpace(target))
                {
                    issues.Add(new OoxmlValidationIssue(
                        OoxmlValidationSeverity.Error,
                        kvp.Key,
                        "REL_EMPTY_TARGET",
                        "Relationship element is missing a Target attribute."));
                    continue;
                }

                if (target.AsSpan().TrimStart().StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!TryResolveTargetPath(sourceDir, target, out string resolved))
                {
                    issues.Add(new OoxmlValidationIssue(
                        OoxmlValidationSeverity.Error,
                        kvp.Key,
                        "REL_PATH_TRAVERSAL",
                        $"Relationship target '{target}' escapes the package root."));
                    continue;
                }

                bool exists = entryMap.ContainsKey(resolved);
                if (!exists && resolved.Contains('%', StringComparison.Ordinal))
                {
                    string unescaped = Uri.UnescapeDataString(resolved);
                    exists = entryMap.ContainsKey(unescaped);
                }

                if (!exists)
                {
                    issues.Add(new OoxmlValidationIssue(
                        OoxmlValidationSeverity.Error,
                        kvp.Key,
                        "REL_MISSING_TARGET",
                        $"Relationship target '{target}' (resolved '{resolved}') does not exist in package."));
                }
            }
        }
    }

    internal static OoxmlDocumentKind DetectDocumentKind(Dictionary<string, XDocument> xmlDocs)
    {
        if (xmlDocs.TryGetValue("_rels/.rels", out XDocument? rootRels))
        {
            foreach (XElement rel in rootRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? type = (string?)rel.Attribute("Type");
                string target = ((string?)rel.Attribute("Target") ?? string.Empty).TrimStart('/');
                if (type == OfficeDocumentRelType || type == StrictOfficeDocumentRelType)
                {
                    if (target.StartsWith("word/", StringComparison.OrdinalIgnoreCase)) return OoxmlDocumentKind.Word;
                    if (target.StartsWith("ppt/", StringComparison.OrdinalIgnoreCase)) return OoxmlDocumentKind.Presentation;
                    if (target.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)) return OoxmlDocumentKind.Spreadsheet;
                    if (target.StartsWith("theme/", StringComparison.OrdinalIgnoreCase)) return OoxmlDocumentKind.Theme;
                }

                if (type == SlideRelType || type == StrictSlideRelType) return OoxmlDocumentKind.PresentationSlide;
                if (type == ThemeRelType || type == StrictThemeRelType) return OoxmlDocumentKind.Theme;
            }
        }

        if (xmlDocs.ContainsKey("word/document.xml")) return OoxmlDocumentKind.Word;
        if (xmlDocs.ContainsKey("ppt/presentation.xml")) return OoxmlDocumentKind.Presentation;
        if (xmlDocs.ContainsKey("xl/workbook.xml")) return OoxmlDocumentKind.Spreadsheet;
        if (xmlDocs.Keys.Any(k => k.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            return OoxmlDocumentKind.PresentationSlide;
        if (xmlDocs.Keys.Any(k => k.StartsWith("theme/", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            return OoxmlDocumentKind.Theme;
        return OoxmlDocumentKind.Unknown;
    }

    private static void ValidateWord(Dictionary<string, XDocument> xmlDocs, List<OoxmlValidationIssue> issues)
    {
        if (!xmlDocs.TryGetValue("word/document.xml", out XDocument? doc))
        {
            AddError(issues, "word/document.xml", "DOCX_MISSING_DOCUMENT", "Missing word/document.xml.");
            return;
        }

        XElement? body = doc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "body");
        if (body is null)
        {
            AddError(issues, "word/document.xml", "DOCX_MISSING_BODY", "word/document.xml is missing <w:body>.");
            return;
        }

        foreach (XElement tbl in body.Descendants().Where(e => e.Name.LocalName == "tbl"))
        {
            XElement? grid = tbl.Elements().FirstOrDefault(e => e.Name.LocalName == "tblGrid");
            if (grid is null || !grid.Elements().Any(e => e.Name.LocalName == "gridCol"))
                AddError(issues, "word/document.xml", "DOCX_TABLE_MISSING_GRID", "Word table is missing <w:tblGrid> with <w:gridCol> definitions.");
        }

        ValidateWordIdRefs(doc, xmlDocs, issues, "word/footnotes.xml", "footnote",
            "DOCX_MISSING_FOOTNOTES_PART", "DOCX_MISSING_FOOTNOTE_ID", "footnoteReference");
        ValidateWordIdRefs(doc, xmlDocs, issues, "word/endnotes.xml", "endnote",
            "DOCX_MISSING_ENDNOTES_PART", "DOCX_MISSING_ENDNOTE_ID", "endnoteReference");
        ValidateWordIdRefs(doc, xmlDocs, issues, "word/comments.xml", "comment",
            "DOCX_MISSING_COMMENTS_PART", "DOCX_MISSING_COMMENT_ID", "commentRangeStart", "commentReference");
        OoxmlSchemaRulesValidator.ValidateWord(xmlDocs, issues);
        ValidateChartReferences(xmlDocs, "word/document.xml", issues);
        ValidateChartParts(xmlDocs, "word/charts/", issues);
    }

    private static void ValidateWordIdRefs(
        XDocument doc, Dictionary<string, XDocument> xmlDocs, List<OoxmlValidationIssue> issues,
        string partPath, string itemTag, string missingPartCode, string missingIdCode, params string[] refTags)
    {
        List<string> ids = doc.Descendants().Where(e => refTags.Contains(e.Name.LocalName))
            .Select(e => (string?)e.Attributes().FirstOrDefault(a => a.Name.LocalName == "id"))
            .Where(id => !string.IsNullOrEmpty(id)).Distinct(StringComparer.Ordinal).Cast<string>().ToList();
        if (ids.Count == 0) return;

        if (!xmlDocs.TryGetValue(partPath, out XDocument? partDoc))
        {
            issues.Add(new OoxmlValidationIssue(OoxmlValidationSeverity.Error, "word/document.xml",
                missingPartCode, $"Document references {itemTag}s, but {partPath} is missing."));
            return;
        }

        HashSet<string> defined = partDoc.Descendants().Where(e => e.Name.LocalName == itemTag)
            .Select(e => (string?)e.Attributes().FirstOrDefault(a => a.Name.LocalName == "id"))
            .Where(id => !string.IsNullOrEmpty(id)).Cast<string>().ToHashSet(StringComparer.Ordinal);
        foreach (string id in ids.Where(id => !defined.Contains(id)))
        {
            issues.Add(new OoxmlValidationIssue(OoxmlValidationSeverity.Error, partPath,
                missingIdCode, $"{itemTag} reference id '{id}' is missing from {partPath}."));
        }
    }

    private static void ValidatePresentation(Dictionary<string, XDocument> xmlDocs, List<OoxmlValidationIssue> issues)
    {
        if (!xmlDocs.TryGetValue("ppt/presentation.xml", out XDocument? pres))
        {
            AddError(issues, "ppt/presentation.xml", "PPTX_MISSING_PRESENTATION", "Missing ppt/presentation.xml.");
            return;
        }

        foreach (XElement sldId in pres.Descendants().Where(e => e.Name.LocalName == "sldId"))
        {
            string? idStr = (string?)sldId.Attribute("id");
            if (!uint.TryParse(idStr, out uint idVal) || idVal < 256)
                AddError(issues, "ppt/presentation.xml", "PPTX_INVALID_SLIDE_ID", $"Slide id '{idStr}' must be >= 256.");
        }

        OoxmlSchemaRulesValidator.ValidatePresentation(xmlDocs, issues);
        ValidateSlidePartsAndCharts(xmlDocs, issues);
    }

    private static void ValidatePresentationSlide(Dictionary<string, XDocument> xmlDocs, List<OoxmlValidationIssue> issues)
    {
        bool hasSlide = xmlDocs.Keys.Any(k => k.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
        if (!hasSlide)
        {
            AddError(issues, "_rels/.rels", "SLDX_MISSING_SLIDE", "Single-slide (.sldx) package is missing ppt/slides/slide*.xml.");
            return;
        }

        OoxmlSchemaRulesValidator.ValidateSlideParts(xmlDocs, issues);
        ValidateSlidePartsAndCharts(xmlDocs, issues);
    }

    private static void ValidateSlidePartsAndCharts(Dictionary<string, XDocument> xmlDocs, List<OoxmlValidationIssue> issues)
    {
        foreach (KeyValuePair<string, XDocument> kvp in xmlDocs)
        {
            if (kvp.Key.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) &&
                kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                XElement? spTree = kvp.Value.Descendants().FirstOrDefault(e => e.Name.LocalName == "spTree");
                if (spTree is null || spTree.Elements().All(e => e.Name.LocalName != "nvGrpSpPr"))
                    AddError(issues, kvp.Key, "PPTX_SLIDE_MISSING_SPTREE_HEADER", "Slide <p:spTree> must include <p:nvGrpSpPr>.");

                ValidateChartReferences(xmlDocs, kvp.Key, issues);
            }
        }

        ValidateChartParts(xmlDocs, "ppt/charts/", issues);
    }

    private static void ValidateTheme(Dictionary<string, XDocument> xmlDocs, List<OoxmlValidationIssue> issues)
    {
        KeyValuePair<string, XDocument> themeEntry = xmlDocs.FirstOrDefault(kvp =>
            kvp.Key.StartsWith("theme/", StringComparison.OrdinalIgnoreCase) &&
            kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
            kvp.Value.Root?.Name.LocalName == "theme");
        if (themeEntry.Value is null)
        {
            AddError(issues, "theme/theme/theme1.xml", "THMX_MISSING_THEME", "Theme package (.thmx) is missing a DrawingML <a:theme> part.");
            return;
        }

        XElement? themeElements = themeEntry.Value.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "themeElements");
        if (themeElements is null ||
            themeElements.Elements().All(e => e.Name.LocalName != "clrScheme") ||
            themeElements.Elements().All(e => e.Name.LocalName != "fontScheme"))
        {
            AddError(issues, themeEntry.Key, "THMX_INVALID_THEME", "DrawingML <a:theme> must contain <a:themeElements> with <a:clrScheme> and <a:fontScheme>.");
        }
    }

    private static void ValidateSpreadsheet(Dictionary<string, XDocument> xmlDocs, List<OoxmlValidationIssue> issues)
    {
        if (!xmlDocs.TryGetValue("xl/workbook.xml", out XDocument? wb))
        {
            issues.Add(new OoxmlValidationIssue(
                OoxmlValidationSeverity.Error,
                "xl/workbook.xml",
                "XLSX_MISSING_WORKBOOK",
                "Missing xl/workbook.xml."));
            return;
        }

        if (!wb.Descendants().Any(e => e.Name.LocalName == "sheet"))
        {
            issues.Add(new OoxmlValidationIssue(
                OoxmlValidationSeverity.Error,
                "xl/workbook.xml",
                "XLSX_NO_SHEETS",
                "Workbook must contain at least one <sheet>."));
        }

        if (xmlDocs.TryGetValue("xl/styles.xml", out XDocument? styles))
        {
            int fillCount = styles.Descendants().FirstOrDefault(e => e.Name.LocalName == "fills")
                ?.Elements().Count(e => e.Name.LocalName == "fill") ?? 0;
            if (fillCount < 2)
            {
                issues.Add(new OoxmlValidationIssue(
                    OoxmlValidationSeverity.Error,
                    "xl/styles.xml",
                    "XLSX_STYLES_INSUFFICIENT_FILLS",
                    "xl/styles.xml must define at least 2 fills (fills[0]=none and fills[1]=gray125)."));
            }
        }

        Dictionary<string, string> wbRels = GetRelTargetsById(xmlDocs, "xl/workbook.xml");
        var worksheetParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement sheet in wb.Descendants().Where(e => e.Name.LocalName == "sheet"))
        {
            string? sheetName = (string?)sheet.Attribute("name");
            string? rid = (string?)sheet.Attributes().FirstOrDefault(a => a.Name.LocalName == "id");
            if (string.IsNullOrEmpty(rid) || !wbRels.TryGetValue(rid, out string? targetPart) ||
                !xmlDocs.TryGetValue(targetPart, out XDocument? sheetDoc))
            {
                issues.Add(new OoxmlValidationIssue(
                    OoxmlValidationSeverity.Error,
                    "xl/workbook.xml",
                    "XLSX_MISSING_WORKSHEET_PART",
                    $"Workbook <sheet name=\"{sheetName}\" r:id=\"{rid}\"> does not resolve to an existing sheet XML part."));
                continue;
            }

            if (sheetDoc.Root?.Name.LocalName == "worksheet")
            {
                worksheetParts.Add(targetPart);
            }
        }

        foreach (KeyValuePair<string, XDocument> kvp in xmlDocs)
        {
            if (kvp.Key.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase) &&
                kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                kvp.Value.Root?.Name.LocalName == "worksheet")
            {
                worksheetParts.Add(kvp.Key);
            }
        }

        foreach (string wsPart in worksheetParts)
        {
            XDocument wsDoc = xmlDocs[wsPart];
            foreach (XElement cols in wsDoc.Descendants().Where(e => e.Name.LocalName == "cols"))
            {
                if (!cols.HasElements)
                {
                    issues.Add(new OoxmlValidationIssue(
                        OoxmlValidationSeverity.Error,
                        wsPart,
                        "XLSX_EMPTY_COLS",
                        "Worksheet contains an empty <cols> element which violates ECMA-376 XSD."));
                }
            }

            foreach (XElement f in wsDoc.Descendants().Where(e => e.Name.LocalName == "f"))
            {
                if (f.Value.TrimStart().StartsWith('='))
                {
                    issues.Add(new OoxmlValidationIssue(
                        OoxmlValidationSeverity.Error,
                        wsPart,
                        "XLSX_FORMULA_LEADING_EQUALS",
                        $"Formula '{f.Value}' must not start with '=' in XML <f> element."));
                }
            }

            Dictionary<string, string> sheetRels = GetRelTargetsById(xmlDocs, wsPart);
            foreach (XElement tp in wsDoc.Descendants().Where(e => e.Name.LocalName == "tablePart"))
            {
                string? rid = (string?)tp.Attributes().FirstOrDefault(a => a.Name.LocalName == "id");
                if (string.IsNullOrEmpty(rid) || !sheetRels.TryGetValue(rid, out string? tablePart) ||
                    !xmlDocs.TryGetValue(tablePart, out XDocument? tableDoc) ||
                    tableDoc.Root?.Name.LocalName != "table")
                {
                    issues.Add(new OoxmlValidationIssue(OoxmlValidationSeverity.Error, wsPart,
                        "XLSX_INVALID_TABLE_PART", $"Worksheet <tablePart> reference '{rid}' does not point to a valid table XML part."));
                }
            }
        }

        OoxmlSchemaRulesValidator.ValidateSpreadsheet(xmlDocs, issues);
        ValidateSpreadsheetDrawingsAndPivots(wb, xmlDocs, issues);
        ValidateChartParts(xmlDocs, "xl/charts/", issues);
    }

    private static void ValidateSpreadsheetDrawingsAndPivots(
        XDocument wb,
        Dictionary<string, XDocument> xmlDocs,
        List<OoxmlValidationIssue> issues)
    {
        foreach (KeyValuePair<string, XDocument> kvp in xmlDocs)
        {
            if (kvp.Key.StartsWith("xl/drawings/drawing", StringComparison.OrdinalIgnoreCase) &&
                kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                ValidateChartReferences(xmlDocs, kvp.Key, issues);
            }
        }

        Dictionary<string, string> wbRels = GetRelTargetsById(xmlDocs, "xl/workbook.xml");
        var cacheIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement pc in wb.Descendants().Where(e => e.Name.LocalName == "pivotCache"))
        {
            string? cacheId = (string?)pc.Attribute("cacheId");
            string? rid = (string?)pc.Attributes().FirstOrDefault(a => a.Name.LocalName == "id");
            if (!string.IsNullOrEmpty(cacheId)) cacheIds.Add(cacheId);
            if (string.IsNullOrEmpty(rid) || !wbRels.TryGetValue(rid, out string? defPath) ||
                !xmlDocs.TryGetValue(defPath, out XDocument? defDoc) ||
                defDoc.Root?.Name.LocalName != "pivotCacheDefinition")
            {
                issues.Add(new OoxmlValidationIssue(OoxmlValidationSeverity.Error, "xl/workbook.xml",
                    "XLSX_INVALID_PIVOT_CACHE", $"Workbook <pivotCache cacheId=\"{cacheId}\"> target is missing or invalid."));
            }
        }

        foreach (KeyValuePair<string, XDocument> kvp in xmlDocs)
        {
            if (!kvp.Key.StartsWith("xl/pivotTables/pivotTable", StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? cacheId = (string?)kvp.Value.Root?.Attribute("cacheId");
            Dictionary<string, string> ptRels = GetRelTargetsById(xmlDocs, kvp.Key);
            if (string.IsNullOrEmpty(cacheId) || !cacheIds.Contains(cacheId) ||
                !ptRels.Values.Any(v => v.Contains("pivotCacheDefinition", StringComparison.OrdinalIgnoreCase) && xmlDocs.ContainsKey(v)))
            {
                issues.Add(new OoxmlValidationIssue(OoxmlValidationSeverity.Error, kvp.Key,
                    "XLSX_INVALID_PIVOT_TABLE", $"PivotTable cacheId '{cacheId}' or pivotCacheDefinition target is missing."));
            }
        }
    }

    private static void ValidateChartReferences(
        Dictionary<string, XDocument> xmlDocs,
        string sourcePartPath,
        List<OoxmlValidationIssue> issues)
    {
        if (!xmlDocs.TryGetValue(sourcePartPath, out XDocument? doc)) return;
        Dictionary<string, string> rels = GetRelTargetsById(xmlDocs, sourcePartPath);
        foreach (XElement chartRef in doc.Descendants().Where(e => e.Name.LocalName == "chart" && e.Name.NamespaceName.Contains("chart", StringComparison.OrdinalIgnoreCase)))
        {
            string? rid = (string?)chartRef.Attributes().FirstOrDefault(a => a.Name.LocalName == "id");
            if (string.IsNullOrEmpty(rid) || !rels.TryGetValue(rid, out string? target) || !xmlDocs.ContainsKey(target))
            {
                issues.Add(new OoxmlValidationIssue(OoxmlValidationSeverity.Error, sourcePartPath,
                    "CHART_MISSING_TARGET", $"Chart reference '{rid}' does not resolve to an existing chart part."));
            }
        }
    }

    private static void ValidateChartParts(
        Dictionary<string, XDocument> xmlDocs,
        string prefix,
        List<OoxmlValidationIssue> issues)
    {
        foreach (KeyValuePair<string, XDocument> kvp in xmlDocs)
        {
            if (!kvp.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            XElement? root = kvp.Value.Root;
            if (root is { Name.LocalName: "chartStyle" or "colorStyle", Name.NamespaceName: Morion.Document.Charts.ChartStyleXmlWriter.ChartStyleNamespace } ||
                root is { Name.LocalName: "userShapes", Name.NamespaceName: "http://schemas.openxmlformats.org/drawingml/2006/chart" })
            {
                continue;
            }

            if (root is null || root.Name.LocalName != "chartSpace" ||
                !root.Descendants().Any(e => e.Name.LocalName == "plotArea"))
            {
                issues.Add(new OoxmlValidationIssue(OoxmlValidationSeverity.Error, kvp.Key,
                    "CHART_INVALID_STRUCTURE", "Chart part must contain <c:chartSpace> with <c:plotArea>."));
            }
        }

        OoxmlSchemaRulesValidator.ValidateCharts(xmlDocs, prefix, issues);
    }

    private static Dictionary<string, string> GetRelTargetsById(Dictionary<string, XDocument> xmlDocs, string partPath)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        int lastSlash = partPath.LastIndexOf('/');
        string relsPath = lastSlash < 0 ? $"_rels/{partPath}.rels" : $"{partPath[..lastSlash]}/_rels/{partPath[(lastSlash + 1)..]}.rels";
        if (!xmlDocs.TryGetValue(relsPath, out XDocument? relsDoc)) return map;

        string sourceDir = ResolveSourceDirectoryForRels(relsPath);
        foreach (XElement rel in relsDoc.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? id = (string?)rel.Attribute("Id");
            string? target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target) &&
                !string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            {
                map[id] = ResolveTargetPath(sourceDir, target);
            }
        }
        return map;
    }

    internal static string ResolveSourceDirectoryForRels(string relsPath)
    {
        if (string.Equals(relsPath, "_rels/.rels", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        int idx = relsPath.IndexOf("/_rels/", StringComparison.OrdinalIgnoreCase);
        return idx <= 0 ? string.Empty : relsPath[..idx];
    }

    internal static string ResolveTargetPath(string sourceDir, string target)
    {
        TryResolveTargetPath(sourceDir, target, out string resolved);
        return resolved;
    }

    internal static bool TryResolveTargetPath(string sourceDir, string target, out string resolved)
    {
        string normalizedTarget = target.Replace('\\', '/');
        int hashIndex = normalizedTarget.IndexOf('#', StringComparison.Ordinal);
        if (hashIndex >= 0)
        {
            normalizedTarget = normalizedTarget[..hashIndex];
        }

        if (string.IsNullOrEmpty(normalizedTarget))
        {
            resolved = string.Empty;
            return true;
        }

        bool escapedRoot = false;
        string combined = normalizedTarget.StartsWith('/')
            ? normalizedTarget.TrimStart('/')
            : (string.IsNullOrEmpty(sourceDir) ? normalizedTarget : $"{sourceDir}/{normalizedTarget}");
        string[] segments = combined.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var stack = new List<string>(segments.Length);
        foreach (string seg in segments)
        {
            if (seg == ".") continue;
            if (seg == "..")
            {
                if (stack.Count > 0)
                {
                    stack.RemoveAt(stack.Count - 1);
                }
                else
                {
                    escapedRoot = true;
                }
                continue;
            }
            stack.Add(seg);
        }

        resolved = string.Join('/', stack);
        return !escapedRoot;
    }
}
