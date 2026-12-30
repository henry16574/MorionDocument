using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Word;

public static partial class WordDocumentReader
{
    private static List<WordReadComment> ParseComments(
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels)
    {
        string commentsPath = "word/comments.xml";
        foreach (RelEntry rel in docRels.Values)
        {
            if (!rel.IsExternal && rel.Type.EndsWith(RelCommentsSuffix, StringComparison.OrdinalIgnoreCase))
            {
                commentsPath = rel.ResolvedPath;
                break;
            }
        }

        XDocument? commentsDoc = LoadXmlPart(xmlMap, commentsPath);
        if (commentsDoc?.Root is null) return new List<WordReadComment>();

        Dictionary<string, RelEntry> commentRels = ParseRelationships(
            LoadXmlPart(xmlMap, BuildRelsPath(commentsPath)), Path.GetDirectoryName(commentsPath)?.Replace('\\', '/') ?? "word");
        var emptyStyles = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        var comments = new List<WordReadComment>();
        foreach (XElement cEl in commentsDoc.Root.Elements())
        {
            if (cEl.Name.LocalName != "comment") continue;
            string id = GetLocalAttr(cEl, "id") ?? string.Empty;
            string author = GetLocalAttr(cEl, "author") ?? string.Empty;
            string? initials = GetLocalAttr(cEl, "initials");
            DateTime? date = ParseOptionalUtc(GetLocalAttr(cEl, "date"));

            var sb = new StringBuilder();
            foreach (XElement pEl in cEl.Elements())
            {
                if (pEl.Name.LocalName != "p") continue;
                WordReadParagraph p = ParseParagraph(pEl, commentRels, emptyStyles, null, null);
                if (p.Text.Length == 0) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(p.Text);
            }

            comments.Add(new WordReadComment(id, author, date, sb.ToString(), initials));
        }

        return comments;
    }

    private static (List<WordReadHeaderFooter> Headers, List<WordReadHeaderFooter> Footers) ParseHeadersAndFooters(
        Dictionary<string, XDocument> xmlMap,
        XElement? body,
        Dictionary<string, RelEntry> docRels,
        Dictionary<string, int> styleHeadingLevels)
    {
        var headers = new List<WordReadHeaderFooter>();
        var footers = new List<WordReadHeaderFooter>();
        var seenHeaders = new HashSet<(WordHeaderFooterKind Kind, string Path)>();
        var seenFooters = new HashSet<(WordHeaderFooterKind Kind, string Path)>();

        if (body is not null)
        {
            foreach (XElement sectPr in EnumerateLiveSectionProperties(body))
            {
                foreach (XElement refEl in sectPr.Elements())
                {
                    bool isHeader = refEl.Name.LocalName == "headerReference";
                    bool isFooter = refEl.Name.LocalName == "footerReference";
                    if (!isHeader && !isFooter) continue;

                    string? rId = GetLocalAttr(refEl, "id");
                    if (string.IsNullOrEmpty(rId) || !docRels.TryGetValue(rId, out RelEntry rel) || rel.IsExternal) continue;

                    WordHeaderFooterKind kind = ParseHeaderFooterKind(GetLocalAttr(refEl, "type"));
                    if (isHeader && seenHeaders.Add((kind, rel.ResolvedPath)))
                    {
                        if (ParseHeaderFooterPart(xmlMap, rel.ResolvedPath, kind, styleHeadingLevels) is { } hf) headers.Add(hf);
                    }
                    else if (isFooter && seenFooters.Add((kind, rel.ResolvedPath)))
                    {
                        if (ParseHeaderFooterPart(xmlMap, rel.ResolvedPath, kind, styleHeadingLevels) is { } hf) footers.Add(hf);
                    }
                }
            }
        }

        foreach (RelEntry rel in docRels.Values)
        {
            if (rel.IsExternal) continue;
            if (rel.Type.EndsWith(RelHeaderSuffix, StringComparison.OrdinalIgnoreCase) &&
                headers.All(h => !string.Equals(h.PartPath, rel.ResolvedPath, StringComparison.OrdinalIgnoreCase)))
            {
                if (ParseHeaderFooterPart(xmlMap, rel.ResolvedPath, WordHeaderFooterKind.Default, styleHeadingLevels) is { } hf)
                {
                    headers.Add(hf);
                }
            }
            else if (rel.Type.EndsWith(RelFooterSuffix, StringComparison.OrdinalIgnoreCase) &&
                     footers.All(f => !string.Equals(f.PartPath, rel.ResolvedPath, StringComparison.OrdinalIgnoreCase)))
            {
                if (ParseHeaderFooterPart(xmlMap, rel.ResolvedPath, WordHeaderFooterKind.Default, styleHeadingLevels) is { } hf)
                {
                    footers.Add(hf);
                }
            }
        }

        return (headers, footers);
    }

    private static WordReadHeaderFooter? ParseHeaderFooterPart(
        Dictionary<string, XDocument> xmlMap,
        string partPath,
        WordHeaderFooterKind kind,
        Dictionary<string, int> styleHeadingLevels)
    {
        XDocument? hfDoc = LoadXmlPart(xmlMap, partPath);
        if (hfDoc?.Root is null) return null;

        string dir = Path.GetDirectoryName(partPath)?.Replace('\\', '/') ?? "word";
        Dictionary<string, RelEntry> hfRels = ParseRelationships(LoadXmlPart(xmlMap, BuildRelsPath(partPath)), dir);

        var paragraphs = new List<WordReadParagraph>();
        var tables = new List<WordReadTable>();
        ParseContainerChildren(hfDoc.Root, hfRels, styleHeadingLevels, paragraphs, tables, null, null);

        var sb = new StringBuilder();
        for (int i = 0; i < paragraphs.Count; i++)
        {
            if (paragraphs[i].Text.Length == 0) continue;
            if (sb.Length > 0) sb.AppendLine();
            sb.Append(paragraphs[i].Text);
        }

        return new WordReadHeaderFooter(kind, partPath, sb.ToString(), paragraphs, tables);
    }

    private static string ExtractDeletionText(XElement delEl)
    {
        var sb = new StringBuilder();
        foreach (XElement el in delEl.Descendants())
        {
            switch (el.Name.LocalName)
            {
                case "delText":
                case "t": sb.Append(el.Value); break;
                case "tab":
                case "ptab": sb.Append('\t'); break;
                case "br":
                case "cr": sb.Append('\n'); break;
                case "noBreakHyphen": sb.Append('-'); break;
            }
        }
        return sb.ToString();
    }

    private static void CollectBookmark(XElement bmStart, List<WordReadBookmark>? bookmarks)
    {
        if (bookmarks is null) return;
        string? name = GetLocalAttr(bmStart, "name");
        if (string.IsNullOrWhiteSpace(name)) return;
        string id = GetLocalAttr(bmStart, "id") ?? string.Empty;
        bookmarks.Add(new WordReadBookmark(id, name));
    }

    private static string? ResolveHyperlinkUri(XElement hyperlinkEl, Dictionary<string, RelEntry> rels)
    {
        string? rId = GetLocalAttr(hyperlinkEl, "id");
        if (!string.IsNullOrEmpty(rId) && rels.TryGetValue(rId, out RelEntry rel))
        {
            return rel.RawTarget;
        }

        string? anchor = GetLocalAttr(hyperlinkEl, "anchor");
        return !string.IsNullOrEmpty(anchor) ? "#" + anchor : null;
    }

    private static WordReadMetadata ParseCoreMetadata(XDocument? coreDoc)
    {
        XElement? root = coreDoc?.Root;
        if (root is null) return WordReadMetadata.Empty;

        string? title = null, author = null, subject = null, keywords = null, description = null, category = null;
        string? lastModifiedBy = null, revision = null, contentStatus = null, version = null, language = null, identifier = null;
        DateTime? created = null, modified = null, lastPrinted = null;
        foreach (XElement el in root.Elements())
        {
            switch (el.Name.LocalName)
            {
                case "title": title = el.Value; break;
                case "creator": author = el.Value; break;
                case "subject": subject = el.Value; break;
                case "keywords": keywords = el.Value; break;
                case "description": description = el.Value; break;
                case "category": category = el.Value; break;
                case "created": created = ParseOptionalUtc(el.Value); break;
                case "modified": modified = ParseOptionalUtc(el.Value); break;
                case "lastModifiedBy": lastModifiedBy = el.Value; break;
                case "revision": revision = el.Value; break;
                case "contentStatus": contentStatus = el.Value; break;
                case "version": version = el.Value; break;
                case "language": language = el.Value; break;
                case "identifier": identifier = el.Value; break;
                case "lastPrinted": lastPrinted = ParseOptionalUtc(el.Value); break;
            }
        }

        return new WordReadMetadata(
            title, author, subject, keywords, description, category, created, modified,
            lastModifiedBy, revision, contentStatus, version, language, identifier, lastPrinted);
    }

    private static Dictionary<string, int> ParseStyleHeadingLevels(XDocument? stylesDoc)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (stylesDoc?.Root is null) return map;

        foreach (XElement styleEl in stylesDoc.Root.Elements())
        {
            if (styleEl.Name.LocalName != "style") continue;
            string? styleId = GetLocalAttr(styleEl, "styleId");
            if (string.IsNullOrWhiteSpace(styleId)) continue;

            XElement? outline = styleEl.Elements().FirstOrDefault(e => e.Name.LocalName == "pPr")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "outlineLvl");
            if (outline is not null &&
                int.TryParse(GetLocalAttr(outline, "val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int lvl) &&
                lvl is >= 0 and <= 8)
            {
                map[styleId] = lvl + 1;
                continue;
            }

            string? styleName = GetLocalAttr(styleEl.Elements().FirstOrDefault(e => e.Name.LocalName == "name"), "val");
            if (!string.IsNullOrEmpty(styleName) && TryParseHeadingStyleName(styleName, out int inferred))
            {
                map[styleId] = inferred;
            }
        }

        return map;
    }

    private static Dictionary<string, RelEntry> ParseRelationships(XDocument? relsDoc, string sourceDir)
    {
        var map = new Dictionary<string, RelEntry>(StringComparer.Ordinal);
        if (relsDoc?.Root is null) return map;

        foreach (XElement rel in relsDoc.Root.Elements())
        {
            if (rel.Name.LocalName != "Relationship") continue;
            string? id = (string?)rel.Attribute("Id");
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(target)) continue;

            bool isExternal = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
            string resolved = isExternal ? target : OoxmlPackageValidator.ResolveTargetPath(sourceDir, target);
            map[id] = new RelEntry(type ?? string.Empty, target, resolved, isExternal);
        }

        return map;
    }

    private static XDocument? LoadXmlPart(Dictionary<string, XDocument> xmlMap, string partPath) =>
        xmlMap.GetValueOrDefault(partPath);

    private static string BuildRelsPath(string partPath)
    {
        int slash = partPath.LastIndexOf('/');
        return slash < 0 ? $"_rels/{partPath}.rels" : $"{partPath[..slash]}/_rels/{partPath[(slash + 1)..]}.rels";
    }

    private static string? GetLocalAttr(XElement? element, string localName)
    {
        if (element is null) return null;
        foreach (XAttribute attr in element.Attributes())
        {
            if (attr.Name.LocalName == localName) return attr.Value;
        }
        return null;
    }

    private static bool IsToggleEnabled(XElement toggleEl)
    {
        string? val = GetLocalAttr(toggleEl, "val");
        if (string.IsNullOrEmpty(val)) return true;
        return !string.Equals(val, "0", StringComparison.Ordinal) &&
               !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(val, "off", StringComparison.OrdinalIgnoreCase);
    }

    private static TextAlignment? ParseAlignment(string? jcVal)
    {
        if (string.IsNullOrEmpty(jcVal)) return null;
        if (string.Equals(jcVal, "left", StringComparison.OrdinalIgnoreCase) || string.Equals(jcVal, "start", StringComparison.OrdinalIgnoreCase)) return TextAlignment.Left;
        if (string.Equals(jcVal, "center", StringComparison.OrdinalIgnoreCase)) return TextAlignment.Center;
        if (string.Equals(jcVal, "right", StringComparison.OrdinalIgnoreCase) || string.Equals(jcVal, "end", StringComparison.OrdinalIgnoreCase)) return TextAlignment.Right;
        if (string.Equals(jcVal, "both", StringComparison.OrdinalIgnoreCase) || string.Equals(jcVal, "distribute", StringComparison.OrdinalIgnoreCase)) return TextAlignment.Justify;
        return null;
    }

    private static WordHeaderFooterKind ParseHeaderFooterKind(string? typeVal)
    {
        if (string.Equals(typeVal, "first", StringComparison.OrdinalIgnoreCase)) return WordHeaderFooterKind.First;
        if (string.Equals(typeVal, "even", StringComparison.OrdinalIgnoreCase)) return WordHeaderFooterKind.Even;
        return WordHeaderFooterKind.Default;
    }

    private static bool TryParseHeadingStyleName(string styleName, out int level)
    {
        ReadOnlySpan<char> span = styleName.AsSpan().Trim();
        if (span.StartsWith("Heading", StringComparison.OrdinalIgnoreCase))
        {
            ReadOnlySpan<char> rest = span[7..].Trim();
            if (int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n is >= 1 and <= 9)
            {
                level = n;
                return true;
            }
        }

        level = 0;
        return false;
    }

    private static IEnumerable<XElement> EnumerateLiveSectionProperties(XElement body)
    {
        foreach (XElement child in body.Elements())
        {
            if (child.Name.LocalName == "p")
            {
                XElement? sectPr = child.Elements().FirstOrDefault(e => e.Name.LocalName == "pPr")
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName == "sectPr");
                if (sectPr is not null)
                {
                    yield return sectPr;
                }
            }
            else if (child.Name.LocalName == "sectPr")
            {
                yield return child;
            }
        }
    }

    private static WordWritingDirection ParseSectionWritingDirection(XElement? body)
    {
        if (body is null)
        {
            return WordWritingDirection.HorizontalLeftToRight;
        }

        XElement? sectPr = EnumerateLiveSectionProperties(body).LastOrDefault();
        if (sectPr is null)
        {
            return WordWritingDirection.HorizontalLeftToRight;
        }

        XElement? textDirEl = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "textDirection");
        XElement? bidiEl = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "bidi");
        return WordWritingDirectionHelper.FromOoxml(
            GetLocalAttr(textDirEl, "val"),
            bidiEl is not null && IsToggleEnabled(bidiEl));
    }

    private static DateTime? ParseOptionalUtc(string? text)
    {
        if (!string.IsNullOrWhiteSpace(text) &&
            DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime dt))
        {
            return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        }
        return null;
    }

    private readonly record struct RelEntry(string Type, string RawTarget, string ResolvedPath, bool IsExternal);
}
