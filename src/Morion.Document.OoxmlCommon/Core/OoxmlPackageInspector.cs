using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document;

/// <summary>
/// Inspects OOXML packages for metadata, structure statistics, and extracted plain text.
/// </summary>
public static partial class OoxmlPackageInspector
{
    private static readonly XNamespace RNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>Performs the inspect operation.</summary>
    public static OoxmlInspectionReport Inspect(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        using FileStream fs = File.OpenRead(path);
        return Inspect(fs);
    }

    /// <summary>Performs the inspect operation.</summary>
    public static OoxmlInspectionReport Inspect(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        byte[] rawBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(FlatOpcXmlConverter.ReadStreamBytes(stream));
        using var ms = new MemoryStream(rawBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        var parts = new List<string>();
        var xmlDocs = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);

        long totalUncompressed = 0;
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
            if (string.IsNullOrEmpty(norm) || norm.EndsWith('/'))
            {
                continue;
            }

            parts.Add(norm);
            if (norm.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                norm.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = entry.Open();
                xmlDocs[norm] = OoxmlXmlSecurity.LoadSecureXDocumentBounded(s, ref totalUncompressed, norm);
            }
        }

        if (OoxmlFormatCatalog.HasMacroParts(parts, xmlDocs.GetValueOrDefault("[Content_Types].xml")))
        {
            throw new NotSupportedException("Macro-enabled OOXML packages cannot be inspected.");
        }

        parts.Sort(StringComparer.OrdinalIgnoreCase);
        OoxmlDocumentKind kind = OoxmlPackageValidator.DetectDocumentKind(xmlDocs);

        string? title = null;
        string? author = null;
        string? subject = null;
        if (xmlDocs.TryGetValue("docProps/core.xml", out XDocument? coreDoc))
        {
            title = coreDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "title")?.Value;
            author = coreDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "creator")?.Value;
            subject = coreDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "subject")?.Value;
        }

        var stats = new Dictionary<string, string>(StringComparer.Ordinal);
        string text = ExtractTextInternal(kind, xmlDocs, stats);
        return new OoxmlInspectionReport(kind, title, author, subject, parts.Count, parts, stats, text);
    }

    /// <summary>Performs the extract text operation.</summary>
    public static string ExtractText(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        using FileStream fs = File.OpenRead(path);
        return ExtractText(fs);
    }

    /// <summary>Performs the extract text operation.</summary>
    public static string ExtractText(Stream stream)
    {
        OoxmlInspectionReport report = Inspect(stream);
        return report.ExtractedTextPreview;
    }

    private static string ExtractTextInternal(
        OoxmlDocumentKind kind,
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, string> stats)
    {
        return kind switch
        {
            OoxmlDocumentKind.Word => ExtractWordText(xmlDocs, stats),
            OoxmlDocumentKind.Presentation or OoxmlDocumentKind.PresentationSlide => ExtractPresentationText(xmlDocs, stats),
            OoxmlDocumentKind.Spreadsheet => ExtractSpreadsheetText(xmlDocs, stats),
            OoxmlDocumentKind.Theme => ExtractThemeText(xmlDocs, stats),
            _ => string.Empty
        };
    }

    private static string ExtractThemeText(
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, string> stats)
    {
        XDocument? themeDoc = xmlDocs
            .Where(kvp => kvp.Key.StartsWith("theme/", StringComparison.OrdinalIgnoreCase) &&
                          kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                          kvp.Value.Root?.Name.LocalName == "theme")
            .OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kvp => kvp.Value)
            .FirstOrDefault();

        if (themeDoc?.Root is null)
        {
            return string.Empty;
        }

        string themeName = (string?)themeDoc.Root.Attribute("name") ?? "Theme";
        XElement? themeElements = themeDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "themeElements");
        XElement? clrScheme = themeElements?.Elements().FirstOrDefault(e => e.Name.LocalName == "clrScheme");
        XElement? fontScheme = themeElements?.Elements().FirstOrDefault(e => e.Name.LocalName == "fontScheme");

        int colorSlots = clrScheme?.Elements().Count() ?? 0;
        string? majorFont = (string?)fontScheme?.Elements().FirstOrDefault(e => e.Name.LocalName == "majorFont")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "latin")?.Attribute("typeface");
        string? minorFont = (string?)fontScheme?.Elements().FirstOrDefault(e => e.Name.LocalName == "minorFont")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "latin")?.Attribute("typeface");

        stats["ThemeName"] = themeName;
        stats["ColorSlots"] = colorSlots.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(majorFont)) stats["MajorFont"] = majorFont;
        if (!string.IsNullOrWhiteSpace(minorFont)) stats["MinorFont"] = minorFont;

        return string.Create(CultureInfo.InvariantCulture,
            $"Theme: {themeName} (Colors: {colorSlots}, Heading: {majorFont ?? "-"}, Body: {minorFont ?? "-"})");
    }

    private static string ExtractWordText(
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, string> stats)
    {
        if (!xmlDocs.TryGetValue("word/document.xml", out XDocument? doc))
        {
            return string.Empty;
        }

        List<XElement> paragraphs = doc.Descendants()
            .Where(e => e.Name.LocalName == "p" && !IsInsideMcFallback(e))
            .ToList();
        int tables = doc.Descendants().Count(e => e.Name.LocalName == "tbl" && !IsInsideMcFallback(e));
        int footnotes = xmlDocs.TryGetValue("word/footnotes.xml", out XDocument? fnDoc)
            ? fnDoc.Descendants().Count(e => e.Name.LocalName == "footnote" &&
                (string?)e.Attributes().FirstOrDefault(a => a.Name.LocalName == "type") is not ("separator" or "continuationSeparator"))
            : 0;
        int comments = xmlDocs.TryGetValue("word/comments.xml", out XDocument? cmDoc)
            ? cmDoc.Descendants().Count(e => e.Name.LocalName == "comment")
            : 0;
        int charts = CountXmlParts(xmlDocs, "word/charts/chart");

        stats["Paragraphs"] = paragraphs.Count.ToString(CultureInfo.InvariantCulture);
        stats["Tables"] = tables.ToString(CultureInfo.InvariantCulture);
        stats["Footnotes"] = footnotes.ToString(CultureInfo.InvariantCulture);
        stats["Comments"] = comments.ToString(CultureInfo.InvariantCulture);
        stats["Charts"] = charts.ToString(CultureInfo.InvariantCulture);

        var sb = new StringBuilder();
        foreach (XElement p in paragraphs)
        {
            string line = ExtractDirectParagraphText(p);
            if (line.Length > 0)
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.Append(line);
            }
        }

        return sb.ToString();
    }

    private static string ExtractPresentationText(
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, string> stats)
    {
        List<string> orderedSlidePaths = GetOrderedSlidePartPaths(xmlDocs);
        var slides = new List<KeyValuePair<string, XDocument>>(orderedSlidePaths.Count);
        foreach (string path in orderedSlidePaths)
        {
            if (xmlDocs.TryGetValue(path, out XDocument? sldDoc))
            {
                slides.Add(new KeyValuePair<string, XDocument>(path, sldDoc));
            }
        }

        int notesCount = xmlDocs.Keys.Count(k =>
            k.StartsWith("ppt/notesSlides/notesSlide", StringComparison.OrdinalIgnoreCase) &&
            k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));

        stats["Slides"] = slides.Count.ToString(CultureInfo.InvariantCulture);
        stats["NotesSlides"] = notesCount.ToString(CultureInfo.InvariantCulture);
        stats["Charts"] = CountXmlParts(xmlDocs, "ppt/charts/chart").ToString(CultureInfo.InvariantCulture);
        int pptComments = xmlDocs
            .Where(kvp => kvp.Key.StartsWith("ppt/comments/comment", StringComparison.OrdinalIgnoreCase) &&
                          kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .Sum(kvp => kvp.Value.Descendants().Count(e => e.Name.LocalName == "cm"));
        stats["Comments"] = pptComments.ToString(CultureInfo.InvariantCulture);

        var sb = new StringBuilder();
        for (int i = 0; i < slides.Count; i++)
        {
            if (sb.Length > 0) sb.AppendLine();
            sb.AppendLine(CultureInfo.InvariantCulture, $"--- Slide {i + 1} ---");
            foreach (XElement p in slides[i].Value.Descendants().Where(e => e.Name.LocalName == "p" && !IsInsideMcFallback(e)))
            {
                string line = ExtractDirectParagraphText(p);
                if (line.Length > 0)
                {
                    sb.AppendLine(line);
                }
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static string ExtractSpreadsheetText(
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, string> stats)
    {
        var sharedStrings = new List<string>();
        if (xmlDocs.TryGetValue("xl/sharedStrings.xml", out XDocument? sst))
        {
            foreach (XElement si in sst.Root?.Elements().Where(e => e.Name.LocalName == "si") ?? Enumerable.Empty<XElement>())
            {
                sharedStrings.Add(ExtractSharedStringItemText(si));
            }
        }

        List<(string Title, XDocument Doc)> sheets = ResolveOrderedWorksheets(xmlDocs);

        stats["Sheets"] = sheets.Count.ToString(CultureInfo.InvariantCulture);
        stats["SharedStrings"] = sharedStrings.Count.ToString(CultureInfo.InvariantCulture);
        stats["Charts"] = CountXmlParts(xmlDocs, "xl/charts/chart").ToString(CultureInfo.InvariantCulture);
        stats["PivotTables"] = CountXmlParts(xmlDocs, "xl/pivotTables/pivotTable").ToString(CultureInfo.InvariantCulture);
        stats["Tables"] = CountXmlParts(xmlDocs, "xl/tables/table").ToString(CultureInfo.InvariantCulture);
        int xlsxComments = xmlDocs
            .Where(kvp => kvp.Key.StartsWith("xl/comments", StringComparison.OrdinalIgnoreCase) &&
                          kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .Sum(kvp => kvp.Value.Descendants().Count(e => e.Name.LocalName == "comment"));
        stats["Comments"] = xlsxComments.ToString(CultureInfo.InvariantCulture);

        var sb = new StringBuilder();
        for (int i = 0; i < sheets.Count; i++)
        {
            string title = sheets[i].Title;
            if (sb.Length > 0) sb.AppendLine();
            sb.AppendLine(CultureInfo.InvariantCulture, $"--- {title} ---");

            foreach (XElement row in sheets[i].Doc.Descendants().Where(e => e.Name.LocalName == "row"))
            {
                var values = new List<string>();
                foreach (XElement c in row.Elements().Where(e => e.Name.LocalName == "c"))
                {
                    string? t = (string?)c.Attribute("t");
                    string? v = c.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value;
                    if (t == "s" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) &&
                        idx >= 0 && idx < sharedStrings.Count)
                    {
                        values.Add(sharedStrings[idx]);
                    }
                    else if (t == "inlineStr")
                    {
                        XElement isEl = c.Elements().FirstOrDefault(e => e.Name.LocalName == "is") ?? c;
                        values.Add(ExtractSharedStringItemText(isEl));
                    }
                    else if (!string.IsNullOrEmpty(v))
                    {
                        values.Add(v);
                    }
                }

                if (values.Count > 0)
                {
                    sb.AppendLine(string.Join(" | ", values));
                }
            }
        }

        return sb.ToString().TrimEnd();
    }

    internal static string ExtractDirectParagraphText(XElement paragraph)
    {
        var sb = new StringBuilder();
        AppendParagraphTextRecursive(paragraph, paragraph, isRoot: true, sb);
        return sb.ToString();
    }

    private static void AppendParagraphTextRecursive(XElement current, XElement rootParagraph, bool isRoot, StringBuilder sb)
    {
        foreach (XElement child in current.Elements())
        {
            string local = child.Name.LocalName;
            if (!isRoot && local == "p")
            {
                continue;
            }

            if (local is "Fallback" or "del" or "moveFrom" or "rt")
            {
                continue;
            }

            if (local == "t")
            {
                sb.Append(child.Value);
                continue;
            }

            AppendParagraphTextRecursive(child, rootParagraph, isRoot: false, sb);
        }
    }

    private static List<(string Title, XDocument Doc)> ResolveOrderedWorksheets(Dictionary<string, XDocument> xmlDocs)
    {
        var ordered = new List<(string Title, XDocument Doc)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var relMap = new Dictionary<string, string>(StringComparer.Ordinal);

        if (xmlDocs.TryGetValue("xl/_rels/workbook.xml.rels", out XDocument? wbRels) && wbRels.Root is not null)
        {
            foreach (XElement rel in wbRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? id = (string?)rel.Attribute("Id");
                string? target = (string?)rel.Attribute("Target");
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                {
                    relMap[id] = OoxmlPackageValidator.ResolveTargetPath("xl", target);
                }
            }
        }

        var fallbackNames = new List<string>();
        if (xmlDocs.TryGetValue("xl/workbook.xml", out XDocument? wb))
        {
            foreach (XElement sheet in wb.Descendants().Where(e => e.Name.LocalName == "sheet"))
            {
                string name = (string?)sheet.Attribute("name") ?? "Sheet";
                fallbackNames.Add(name);
                string? rid = (string?)sheet.Attribute(RNs + "id")
                    ?? (string?)sheet.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.Namespace == RNs);
                if (!string.IsNullOrEmpty(rid) &&
                    relMap.TryGetValue(rid, out string? partPath) &&
                    xmlDocs.TryGetValue(partPath, out XDocument? sheetDoc) &&
                    seen.Add(partPath))
                {
                    ordered.Add((name, sheetDoc));
                }
            }
        }

        List<KeyValuePair<string, XDocument>> remaining = xmlDocs
            .Where(kvp => kvp.Key.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) &&
                          kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                          !seen.Contains(kvp.Key))
            .OrderBy(kvp => ExtractWorksheetNumericOrder(kvp.Key))
            .ThenBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        for (int i = 0; i < remaining.Count; i++)
        {
            int idx = ordered.Count;
            string title = idx < fallbackNames.Count ? fallbackNames[idx] : $"Sheet{idx + 1}";
            ordered.Add((title, remaining[i].Value));
        }

        return ordered;
    }

    private static int ExtractWorksheetNumericOrder(string partPath)
    {
        string file = Path.GetFileNameWithoutExtension(partPath);
        return file.StartsWith("sheet", StringComparison.OrdinalIgnoreCase) &&
               int.TryParse(file.AsSpan(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out int num)
            ? num
            : int.MaxValue;
    }

    private static int CountXmlParts(Dictionary<string, XDocument> xmlDocs, string prefix) =>
        xmlDocs.Keys.Count(k =>
            k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Resolves slide part paths strictly in <c>ppt/presentation.xml</c> <c>&lt;p:sldIdLst&gt;</c> order,
    /// falling back to numeric slide ordering when <c>presentation.xml</c> is absent (such as <c>.sldx</c>).
    /// </summary>
    internal static List<string> GetOrderedSlidePartPaths(Dictionary<string, XDocument> xmlDocs)
    {
        var ordered = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (xmlDocs.TryGetValue("ppt/presentation.xml", out XDocument? presDoc) &&
            presDoc.Root is not null &&
            xmlDocs.TryGetValue("ppt/_rels/presentation.xml.rels", out XDocument? presRels) &&
            presRels.Root is not null)
        {
            var relMap = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (XElement rel in presRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? id = (string?)rel.Attribute("Id");
                string? target = (string?)rel.Attribute("Target");
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                {
                    relMap[id] = OoxmlPackageValidator.ResolveTargetPath("ppt", target);
                }
            }

            XElement? sldIdLst = presDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "sldIdLst");
            if (sldIdLst is not null)
            {
                foreach (XElement sldId in sldIdLst.Elements().Where(e => e.Name.LocalName == "sldId"))
                {
                    string? rid = (string?)sldId.Attribute(RNs + "id")
                        ?? (string?)sldId.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.Namespace == RNs);
                    if (!string.IsNullOrEmpty(rid) &&
                        relMap.TryGetValue(rid, out string? partPath) &&
                        xmlDocs.ContainsKey(partPath) &&
                        seen.Add(partPath))
                    {
                        ordered.Add(partPath);
                    }
                }
            }
        }

        if (ordered.Count > 0)
        {
            return ordered;
        }

        return xmlDocs.Keys
            .Where(k => k.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) &&
                        k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(ExtractSlidePartNumericOrder)
            .ThenBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static int ExtractSlidePartNumericOrder(string partPath)
    {
        string file = Path.GetFileNameWithoutExtension(partPath);
        if (file.StartsWith("slide", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(file.AsSpan(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out int num))
        {
            return num;
        }

        return int.MaxValue;
    }

    private static bool IsInsideMcFallback(XElement element)
    {
        for (XElement? cur = element.Parent; cur is not null; cur = cur.Parent)
        {
            if (cur.Name.LocalName == "Fallback")
            {
                return true;
            }
        }

        return false;
    }

    private static string ExtractSharedStringItemText(XElement si)
    {
        var sb = new StringBuilder();
        foreach (XElement child in si.Elements())
        {
            string local = child.Name.LocalName;
            if (local == "t")
            {
                sb.Append(child.Value);
            }
            else if (local == "r")
            {
                foreach (XElement sub in child.Elements())
                {
                    if (sub.Name.LocalName == "t")
                    {
                        sb.Append(sub.Value);
                    }
                }
            }
        }

        return sb.ToString();
    }
}
