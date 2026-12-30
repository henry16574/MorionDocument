using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Markdown.Reverse;

/// <summary><see cref="WordToMarkdownConverter"/> 之 OPC 套件／Flat OPC XML 安全載入、巨集攔截、關聯解析與註腳／尾註輸出輔助模組。</summary>
internal static partial class WordToMarkdownConverter
{
    internal static Dictionary<string, byte[]> LoadParts(byte[] bytes, out Dictionary<string, XDocument> xmlParts, List<string>? warnings = null)
    {
        var raw = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        xmlParts = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        long totalUncompressed = 0;

        int xmlStart = SkipBomAndLeadingAsciiWhitespace(bytes);
        if (bytes.Length - xmlStart >= 5 && bytes[xmlStart] == (byte)'<')
        {
            using var msXml = new MemoryStream(bytes, xmlStart, bytes.Length - xmlStart, writable: false);
            XDocument flat = LoadSecureXml(msXml);
            if (flat.Root?.Name == Pkg + "package")
            {
                foreach (XElement part in flat.Root.Elements(Pkg + "part"))
                {
                    string name = ((string?)part.Attribute(Pkg + "name") ?? string.Empty).TrimStart('/');
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    name = OoxmlXmlSecurity.NormalizeAndValidatePartPath(name);

                    XElement? xmlData = part.Element(Pkg + "xmlData")?.Elements().FirstOrDefault();
                    if (xmlData is not null)
                    {
                        var xd = new XDocument(xmlData);
                        xmlParts[name] = xd;
                        using var outMs = new MemoryStream();
                        xd.Save(outMs);
                        byte[] xmlBytes = outMs.ToArray();
                        EnforceUncompressedLimits(xmlBytes.LongLength, ref totalUncompressed, name);
                        raw[name] = xmlBytes;
                    }
                    else if (part.Element(Pkg + "binaryData") is { } binEl)
                    {
                        string base64 = binEl.Value;
                        long estimatedBytes = ((long)base64.Length * 3L) / 4L;
                        if (estimatedBytes > OoxmlXmlSecurity.DefaultMaxUncompressedEntryBytes ||
                            totalUncompressed + estimatedBytes > OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes + 1024L)
                        {
                            throw new InvalidDataException($"Flat OPC binary part '{name}' exceeds maximum uncompressed size limits.");
                        }

                        byte[] binBytes = System.Convert.FromBase64String(base64);
                        EnforceUncompressedLimits(binBytes.LongLength, ref totalUncompressed, name);
                        raw[name] = binBytes;
                    }
                }
                return raw;
            }
        }

        using var ms = new MemoryStream(bytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) && entry.Length == 0) continue;
            string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
            if (string.IsNullOrEmpty(norm) || norm.EndsWith('/')) continue;
            using Stream s = entry.Open();
            byte[] data = OoxmlXmlSecurity.ReadBoundedBytes(s, ref totalUncompressed, norm);
            raw[norm] = data;

            if (norm.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || norm.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var xMs = new MemoryStream(data, writable: false);
                    xmlParts[norm] = LoadSecureXml(xMs);
                }
                catch (System.Xml.XmlException ex)
                {
                    warnings?.Add($"Skipped malformed XML part '{norm}': {ex.Message}");
                }
            }
        }

        return raw;
    }

    private static void EnforceUncompressedLimits(long entryBytes, ref long totalUncompressed, string partName)
    {
        if (entryBytes > OoxmlXmlSecurity.DefaultMaxUncompressedEntryBytes)
        {
            throw new InvalidDataException(
                $"OPC part '{partName}' exceeds maximum uncompressed entry limit ({OoxmlXmlSecurity.DefaultMaxUncompressedEntryBytes} bytes).");
        }

        totalUncompressed += entryBytes;
        if (totalUncompressed > OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes)
        {
            throw new InvalidDataException(
                $"OPC archive exceeds maximum cumulative uncompressed size limit ({OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes} bytes).");
        }
    }

    private static int SkipBomAndLeadingAsciiWhitespace(byte[] bytes)
    {
        int offset = 0;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            offset = 3;
        }

        while (offset < bytes.Length && bytes[offset] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            offset++;
        }

        return offset;
    }

    internal static void EnsureNoMacros(Dictionary<string, byte[]> rawParts, Dictionary<string, XDocument>? xmlParts = null)
    {
        XDocument? contentTypesDoc = xmlParts?.GetValueOrDefault("[Content_Types].xml");
        if (OoxmlFormatCatalog.HasMacroParts(rawParts.Keys, contentTypesDoc))
        {
            throw new NotSupportedException("Macro-enabled OOXML payload is strictly prohibited.");
        }
    }

    internal static Dictionary<string, (string Type, string Target)> ReadRelationships(Dictionary<string, XDocument> xmlParts, string partPath)
    {
        var map = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        string dir = Path.GetDirectoryName(partPath)?.Replace('\\', '/') ?? string.Empty;
        string fileName = Path.GetFileName(partPath);
        string relsPath = string.IsNullOrEmpty(dir) ? $"_rels/{fileName}.rels" : $"{dir}/_rels/{fileName}.rels";
        if (!xmlParts.TryGetValue(relsPath, out XDocument? relDoc) || relDoc.Root is null)
        {
            return map;
        }

        foreach (XElement rel in relDoc.Root.Elements())
        {
            string? id = (string?)rel.Attribute("Id");
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            string? mode = (string?)rel.Attribute("TargetMode");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(target)) continue;

            string resolved = string.Equals(mode, "External", StringComparison.OrdinalIgnoreCase)
                ? target
                : NormalizePartTarget(dir, target);
            map[id] = (type ?? string.Empty, resolved);
        }

        return map;
    }

    internal static XDocument LoadSecureXml(Stream stream) =>
        OoxmlXmlSecurity.LoadSecureXDocument(stream);

    private static string NormalizePartTarget(string baseDir, string target)
    {
        string normalizedTarget = target.Replace('\\', '/');
        string combined = normalizedTarget.StartsWith('/')
            ? normalizedTarget.TrimStart('/')
            : (string.IsNullOrEmpty(baseDir) ? normalizedTarget : $"{baseDir}/{normalizedTarget}");
        var segments = new Stack<string>();
        foreach (string seg in combined.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == "..")
            {
                if (segments.Count > 0) segments.Pop();
            }
            else if (seg != ".")
            {
                segments.Push(seg);
            }
        }
        return string.Join('/', segments.Reverse());
    }

    private static Dictionary<string, int> ReadStyleHeadingLevels(Dictionary<string, XDocument> xmlParts)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (!xmlParts.TryGetValue("word/styles.xml", out XDocument? stylesDoc) || stylesDoc.Root is null) return map;

        foreach (XElement style in stylesDoc.Root.Elements(W + "style"))
        {
            string? id = (string?)style.Attribute(W + "styleId");
            if (string.IsNullOrEmpty(id)) continue;
            if (int.TryParse((string?)style.Element(W + "pPr")?.Element(W + "outlineLvl")?.Attribute(W + "val"), CultureInfo.InvariantCulture, out int lvl))
            {
                map[id] = lvl + 1;
            }
        }
        return map;
    }

    private static Dictionary<(string NumId, int Level), bool> ReadOrderedLists(Dictionary<string, XDocument> xmlParts)
    {
        var map = new Dictionary<(string NumId, int Level), bool>();
        if (!xmlParts.TryGetValue("word/numbering.xml", out XDocument? numDoc) || numDoc.Root is null) return map;

        var abstractLevels = new Dictionary<string, Dictionary<int, bool>>(StringComparer.Ordinal);
        foreach (XElement abs in numDoc.Root.Elements(W + "abstractNum"))
        {
            string? absId = (string?)abs.Attribute(W + "abstractNumId");
            if (string.IsNullOrEmpty(absId)) continue;
            var levelMap = new Dictionary<int, bool>();
            foreach (XElement lvlEl in abs.Elements(W + "lvl"))
            {
                int ilvl = int.TryParse((string?)lvlEl.Attribute(W + "ilvl"), CultureInfo.InvariantCulture, out int parsedLvl) ? parsedLvl : 0;
                string? fmt = (string?)lvlEl.Element(W + "numFmt")?.Attribute(W + "val");
                levelMap[ilvl] = !string.Equals(fmt, "bullet", StringComparison.OrdinalIgnoreCase);
            }
            abstractLevels[absId] = levelMap;
        }

        foreach (XElement num in numDoc.Root.Elements(W + "num"))
        {
            string? numId = (string?)num.Attribute(W + "numId");
            string? absRef = (string?)num.Element(W + "abstractNumId")?.Attribute(W + "val");
            if (string.IsNullOrEmpty(numId) || string.IsNullOrEmpty(absRef) ||
                !abstractLevels.TryGetValue(absRef, out Dictionary<int, bool>? levelMap))
            {
                continue;
            }

            foreach (KeyValuePair<int, bool> kvp in levelMap)
            {
                map[(numId, kvp.Key)] = kvp.Value;
            }
        }

        return map;
    }

    private static void EmitFootnotes(Dictionary<string, XDocument> xmlParts, StringBuilder sb) =>
        EmitNotesPart(xmlParts, "word/footnotes.xml", "footnote", "Footnotes", idPrefix: string.Empty, sb);

    private static void EmitEndnotes(Dictionary<string, XDocument> xmlParts, StringBuilder sb) =>
        EmitNotesPart(xmlParts, "word/endnotes.xml", "endnote", "Endnotes", idPrefix: "en", sb);

    private static void EmitNotesPart(
        Dictionary<string, XDocument> xmlParts,
        string partName,
        string elementLocalName,
        string sectionHeading,
        string idPrefix,
        StringBuilder sb)
    {
        if (!xmlParts.TryGetValue(partName, out XDocument? noteDoc) || noteDoc.Root is null) return;
        var emitted = new List<(string Id, string Text)>();
        foreach (XElement note in noteDoc.Root.Elements(W + elementLocalName))
        {
            string? type = (string?)note.Attribute(W + "type");
            if (string.Equals(type, "separator", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(type, "continuationSeparator", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            string? id = (string?)note.Attribute(W + "id");
            if (string.IsNullOrEmpty(id) || id is "0" or "-1") continue;
            string body = string.Join(" ", note.Elements(W + "p")
                .Select(p => string.Concat(p.Descendants(W + "t").Select(t => t.Value)).Trim())
                .Where(static s => !string.IsNullOrEmpty(s)));
            if (!string.IsNullOrWhiteSpace(body))
            {
                emitted.Add((idPrefix + id, body));
            }
        }

        if (emitted.Count == 0) return;
        sb.Append("## ").AppendLine(sectionHeading).AppendLine();
        foreach ((string id, string text) in emitted)
        {
            sb.Append("[^").Append(id).Append("]: ").AppendLine(text);
        }
        sb.AppendLine();
    }

    private static int ResolveHeadingLevel(XElement? pPr, string? styleVal, Dictionary<string, int> styleHeadings)
    {
        if (string.Equals(styleVal, "Title", StringComparison.OrdinalIgnoreCase)) return 1;
        if (!string.IsNullOrEmpty(styleVal) && styleVal.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(styleVal.AsSpan(7), CultureInfo.InvariantCulture, out int hNum))
        {
            return hNum;
        }
        if (!string.IsNullOrEmpty(styleVal) && styleHeadings.TryGetValue(styleVal, out int styleLvl))
        {
            return styleLvl;
        }
        if (int.TryParse((string?)pPr?.Element(W + "outlineLvl")?.Attribute(W + "val"), CultureInfo.InvariantCulture, out int oLvl) && oLvl is >= 0 and <= 5)
        {
            return oLvl + 1;
        }
        return 0;
    }

    private static bool IsFlagEnabled(XElement? flagEl) =>
        flagEl is not null && !string.Equals((string?)flagEl.Attribute(W + "val"), "0", StringComparison.OrdinalIgnoreCase)
            && !string.Equals((string?)flagEl.Attribute(W + "val"), "false", StringComparison.OrdinalIgnoreCase);

    internal static string? ResolveBlipRelId(XElement? blip)
    {
        if (blip is null)
        {
            return null;
        }

        string? svgRelId = (string?)blip.Descendants(Asvg + "svgBlip").FirstOrDefault()?.Attribute(R + "embed");
        return !string.IsNullOrEmpty(svgRelId) ? svgRelId : (string?)blip.Attribute(R + "embed");
    }

    internal static void EmitCoreMetadataYaml(StringBuilder sb, XDocument coreXml)
    {
        XElement? root = coreXml.Root;
        if (root is null) return;
        string? title = (string?)root.Element(Dc + "title");
        string? author = (string?)root.Element(Dc + "creator");
        string? subject = (string?)root.Element(Dc + "subject");
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(author) && string.IsNullOrWhiteSpace(subject))
        {
            return;
        }

        sb.AppendLine("---");
        if (!string.IsNullOrWhiteSpace(title)) sb.Append("title: ").AppendLine(Workspace.MarkdownOutlineAndStatsHelper.FormatYamlScalar(title));
        if (!string.IsNullOrWhiteSpace(author)) sb.Append("author: ").AppendLine(Workspace.MarkdownOutlineAndStatsHelper.FormatYamlScalar(author));
        if (!string.IsNullOrWhiteSpace(subject)) sb.Append("subject: ").AppendLine(Workspace.MarkdownOutlineAndStatsHelper.FormatYamlScalar(subject));
        sb.AppendLine("---").AppendLine();
    }
}
