using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

internal static class SpreadsheetCommentsXmlWriter
{
    internal const string RelComments = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/comments";
    internal const string RelVmlDrawing = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing";
    internal const string RelThreadedComments = "http://schemas.microsoft.com/office/2017/10/relationships/threadedComment";
    internal const string RelPersons = "http://schemas.microsoft.com/office/2017/10/relationships/person";

    internal const string CtComments = "application/vnd.openxmlformats-officedocument.spreadsheetml.comments+xml";
    internal const string CtVmlDrawing = "application/vnd.openxmlformats-officedocument.vmlDrawing";
    internal const string CtThreadedComments = "application/vnd.ms-excel.threadedcomments+xml";
    internal const string CtPersons = "application/vnd.ms-excel.person+xml";

    internal static readonly XNamespace Xltc = "http://schemas.microsoft.com/office/spreadsheetml/2018/threadedcomments";
    private static readonly XNamespace Vml = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace Office = "urn:schemas-microsoft-com:office:office";
    private static readonly XNamespace ExcelVml = "urn:schemas-microsoft-com:office:excel";

    internal static XDocument BuildLegacyCommentsXml(IReadOnlyList<ExcelLegacyCommentInfo> comments, XNamespace s)
    {
        var authorIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var authors = new List<string>();
        var commentList = new XElement(s + "commentList");

        for (int i = 0; i < comments.Count; i++)
        {
            ExcelLegacyCommentInfo cm = comments[i];
            string authorName = string.IsNullOrWhiteSpace(cm.Author)
                ? "Author"
                : OoxmlXmlSecurity.StripInvalidXmlChars(cm.Author.Trim());
            if (!authorIndex.TryGetValue(authorName, out int authorId))
            {
                authorId = authors.Count;
                authors.Add(authorName);
                authorIndex[authorName] = authorId;
            }

            var textEl = new XElement(s + "text");
            if (cm.RichTextRuns is { Count: > 0 } runs)
            {
                AppendRichTextRuns(textEl, runs, s);
            }
            else
            {
                var tEl = new XElement(s + "t");
                Templates.TemplateXmlHelpers.SetTextPreservingWhitespace(tEl, cm.Text ?? string.Empty);
                textEl.Add(tEl);
            }

            commentList.Add(new XElement(s + "comment",
                new XAttribute("ref", cm.CellRef),
                new XAttribute("authorId", authorId.ToString(CultureInfo.InvariantCulture)),
                textEl));
        }

        var authorsEl = new XElement(s + "authors");
        for (int i = 0; i < authors.Count; i++)
        {
            authorsEl.Add(new XElement(s + "author", authors[i]));
        }

        var root = new XElement(s + "comments", authorsEl, commentList);
        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XDocument BuildVmlDrawingXml(IReadOnlyList<ExcelLegacyCommentInfo> comments, int drawingSeed = 1)
    {
        var root = new XElement("xml",
            new XAttribute(XNamespace.Xmlns + "v", Vml.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "o", Office.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "x", ExcelVml.NamespaceName),
            new XElement(Office + "shapelayout",
                new XAttribute(Vml + "ext", "edit"),
                new XElement(Office + "idmap",
                    new XAttribute(Vml + "ext", "edit"),
                    new XAttribute("data", drawingSeed.ToString(CultureInfo.InvariantCulture)))),
            new XElement(Vml + "shapetype",
                new XAttribute("id", "_x0000_t202"),
                new XAttribute("coordsize", "21600,21600"),
                new XAttribute(Office + "spt", "202"),
                new XAttribute("path", "m,l,21600r21600,l21600,xe"),
                new XElement(Vml + "stroke", new XAttribute("joinstyle", "miter")),
                new XElement(Vml + "path",
                    new XAttribute("gradientshapeok", "t"),
                    new XAttribute(Office + "connecttype", "rect"))));

        int shapeId = 1025 + ((drawingSeed - 1) * 1024);
        for (int i = 0; i < comments.Count; i++)
        {
            ExcelLegacyCommentInfo cm = comments[i];
            (int row1, int col1) = SpreadsheetReferenceHelper.ParseCellRef(cm.CellRef);
            int row0 = Math.Max(0, row1 - 1);
            int col0 = Math.Max(0, col1 - 1);
            int fromCol = col0 + 1;
            int toCol = fromCol + 2;
            int fromRow = row0;
            int toRow = row0 + 4;
            string anchor = string.Create(
                CultureInfo.InvariantCulture,
                $"{fromCol}, 15, {fromRow}, 2, {toCol}, 31, {toRow}, 9");

            root.Add(new XElement(Vml + "shape",
                new XAttribute("id", string.Create(CultureInfo.InvariantCulture, $"_x0000_s{shapeId++}")),
                new XAttribute("type", "#_x0000_t202"),
                new XAttribute("style", string.Create(CultureInfo.InvariantCulture,
                    $"position:absolute;margin-left:59.25pt;margin-top:1.5pt;width:108pt;height:59.25pt;z-index:{i + 1};visibility:hidden")),
                new XAttribute("fillcolor", "#ffffe1"),
                new XAttribute(Office + "insetmode", "auto"),
                new XElement(Vml + "fill", new XAttribute("color2", "#ffffe1")),
                new XElement(Vml + "shadow",
                    new XAttribute("on", "t"),
                    new XAttribute("color", "black"),
                    new XAttribute("obscured", "t")),
                new XElement(Vml + "path", new XAttribute(Office + "connecttype", "none")),
                new XElement(Vml + "textbox",
                    new XAttribute("style", "mso-direction-alt:auto"),
                    new XElement("div", new XAttribute("style", "text-align:left"))),
                new XElement(ExcelVml + "ClientData",
                    new XAttribute("ObjectType", "Note"),
                    new XElement(ExcelVml + "MoveWithCells"),
                    new XElement(ExcelVml + "SizeWithCells"),
                    new XElement(ExcelVml + "Anchor", anchor),
                    new XElement(ExcelVml + "AutoFill", "False"),
                    new XElement(ExcelVml + "Row", row0.ToString(CultureInfo.InvariantCulture)),
                    new XElement(ExcelVml + "Column", col0.ToString(CultureInfo.InvariantCulture)))));
        }

        return new XDocument(root);
    }

    internal static byte[] SerializeVmlUtf8(XDocument vmlDoc)
    {
        string xml = vmlDoc.ToString(SaveOptions.DisableFormatting);
        return Encoding.UTF8.GetBytes(xml);
    }

    internal static XDocument BuildThreadedCommentsXml(IReadOnlyList<ExcelThreadedCommentInfo> comments)
    {
        var root = new XElement(Xltc + "ThreadedComments",
            new XAttribute(XNamespace.Xmlns + "xltc", Xltc.NamespaceName));

        for (int i = 0; i < comments.Count; i++)
        {
            ExcelThreadedCommentInfo tc = comments[i];
            DateTime dt = (tc.TimestampUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).ToUniversalTime();
            var el = new XElement(Xltc + "threadedComment",
                new XAttribute("ref", tc.CellRef),
                new XAttribute("dT", dt.ToString("yyyy-MM-ddTHH:mm:ss.ff", CultureInfo.InvariantCulture)),
                new XAttribute("personId", NormalizeBracedGuid(tc.PersonId)),
                new XAttribute("id", NormalizeBracedGuid(tc.Id)));

            if (!string.IsNullOrWhiteSpace(tc.ParentId))
            {
                el.Add(new XAttribute("parentId", NormalizeBracedGuid(tc.ParentId)));
            }

            if (tc.IsDone)
            {
                el.Add(new XAttribute("done", "1"));
            }

            el.Add(new XElement(Xltc + "text", OoxmlXmlSecurity.StripInvalidXmlChars(tc.Text ?? string.Empty)));
            root.Add(el);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XDocument BuildPersonsXml(IReadOnlyList<(string Id, string DisplayName, string UserId)> persons)
    {
        var root = new XElement(Xltc + "personList",
            new XAttribute(XNamespace.Xmlns + "xltc", Xltc.NamespaceName));

        for (int i = 0; i < persons.Count; i++)
        {
            (string id, string displayName, string userId) = persons[i];
            root.Add(new XElement(Xltc + "person",
                new XAttribute("displayName", OoxmlXmlSecurity.StripInvalidXmlChars(displayName)),
                new XAttribute("id", NormalizeBracedGuid(id)),
                new XAttribute("userId", OoxmlXmlSecurity.StripInvalidXmlChars(userId)),
                new XAttribute("providerId", "None")));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static void AppendRichTextRuns(XElement container, IReadOnlyList<ExcelRichTextRun> runs, XNamespace s)
    {
        for (int i = 0; i < runs.Count; i++)
        {
            ExcelRichTextRun run = runs[i];
            var rEl = new XElement(s + "r");
            XElement? rPr = BuildRunPropertiesElement(run, s);
            if (rPr is not null)
            {
                rEl.Add(rPr);
            }

            var tEl = new XElement(s + "t");
            Templates.TemplateXmlHelpers.SetTextPreservingWhitespace(tEl, run.Text ?? string.Empty);
            rEl.Add(tEl);
            container.Add(rEl);
        }
    }

    internal static XElement? BuildRunPropertiesElement(ExcelRichTextRun run, XNamespace s)
    {
        bool hasProps =
            !string.IsNullOrWhiteSpace(run.FontName) ||
            run.FontSizePt.HasValue ||
            run.Bold ||
            run.Italic ||
            run.Strike ||
            !string.IsNullOrWhiteSpace(run.Underline) ||
            !string.IsNullOrWhiteSpace(run.ColorHex) ||
            !string.IsNullOrWhiteSpace(run.VerticalAlign);

        if (!hasProps)
        {
            return null;
        }

        // Strict OpenXML CT_RPrElt child order: b, i, strike, u, vertAlign, sz, color, rFont.
        var rPr = new XElement(s + "rPr");
        if (run.Bold) rPr.Add(new XElement(s + "b"));
        if (run.Italic) rPr.Add(new XElement(s + "i"));
        if (run.Strike) rPr.Add(new XElement(s + "strike"));

        if (!string.IsNullOrWhiteSpace(run.Underline))
        {
            string uVal = run.Underline.Trim();
            if (string.Equals(uVal, "single", StringComparison.OrdinalIgnoreCase))
            {
                rPr.Add(new XElement(s + "u"));
            }
            else if (!string.Equals(uVal, "none", StringComparison.OrdinalIgnoreCase))
            {
                rPr.Add(new XElement(s + "u", new XAttribute("val", uVal)));
            }
        }

        if (!string.IsNullOrWhiteSpace(run.VerticalAlign))
        {
            string va = run.VerticalAlign.Trim().ToLowerInvariant();
            if (va is "baseline" or "superscript" or "subscript")
            {
                rPr.Add(new XElement(s + "vertAlign", new XAttribute("val", va)));
            }
        }

        if (run.FontSizePt.HasValue && double.IsFinite(run.FontSizePt.Value) && run.FontSizePt.Value > 0.0)
        {
            rPr.Add(new XElement(s + "sz", new XAttribute("val", run.FontSizePt.Value.ToString("G", CultureInfo.InvariantCulture))));
        }

        if (!string.IsNullOrWhiteSpace(run.ColorHex))
        {
            rPr.Add(new XElement(s + "color", new XAttribute("rgb", SpreadsheetCellBuilder.NormalizeArgbHexFast(run.ColorHex))));
        }

        if (!string.IsNullOrWhiteSpace(run.FontName))
        {
            rPr.Add(new XElement(s + "rFont", new XAttribute("val", OoxmlXmlSecurity.StripInvalidXmlChars(run.FontName.Trim()))));
        }

        return rPr;
    }

    internal static string CreateDeterministicBracedGuid(string seed)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(seed), hash);
        Span<byte> guidBytes = stackalloc byte[16];
        hash[..16].CopyTo(guidBytes);
        guidBytes[7] = (byte)((guidBytes[7] & 0x0F) | 0x40);
        guidBytes[8] = (byte)((guidBytes[8] & 0x3F) | 0x80);
        return new Guid(guidBytes).ToString("B").ToUpperInvariant();
    }

    internal static string NormalizeBracedGuid(string? rawGuid)
    {
        if (!string.IsNullOrWhiteSpace(rawGuid) && Guid.TryParse(rawGuid.Trim(), out Guid parsed))
        {
            return parsed.ToString("B").ToUpperInvariant();
        }

        return CreateDeterministicBracedGuid(rawGuid ?? "default");
    }
}
