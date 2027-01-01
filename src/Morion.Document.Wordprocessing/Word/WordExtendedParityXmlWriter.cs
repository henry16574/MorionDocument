using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Word;

internal static partial class WordExtendedParityXmlWriter
{
    private static readonly XNamespace W = WordStylesWriter.W;
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private static readonly XNamespace W15 = "http://schemas.microsoft.com/office/word/2012/wordml";
    private static readonly XNamespace W16Cid = "http://schemas.microsoft.com/office/word/2016/wordml/cid";
    private static readonly XNamespace W16Cex = "http://schemas.microsoft.com/office/word/2018/wordml/cex";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly XNamespace Bib = "http://schemas.openxmlformats.org/officeDocument/2006/bibliography";
    private static readonly XNamespace V = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace O = "urn:schemas-microsoft-com:office:office";

    internal const string RelCommentsExtended = "http://schemas.microsoft.com/office/2011/relationships/commentsExtended";
    internal const string CommentsExtendedContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.commentsExtended+xml";
    internal const string RelCommentsIds = "http://schemas.microsoft.com/office/2016/09/relationships/commentsIds";
    internal const string CommentsIdsContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.commentsIds+xml";
    internal const string RelCommentsExtensible = "http://schemas.microsoft.com/office/2018/08/relationships/commentsExtensible";
    internal const string CommentsExtensibleContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.commentsExtensible+xml";
    internal const string RelPeople = "http://schemas.microsoft.com/office/2011/relationships/people";
    internal const string PeopleContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.people+xml";
    internal const string RelFontTable = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/fontTable";
    internal const string FontTableContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.fontTable+xml";
    internal const string RelAltChunk = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/aFChunk";
    internal const string RelMailMergeSource = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/mailMergeSource";
    internal const string BibliographySchemaUri = "http://schemas.openxmlformats.org/officeDocument/2006/bibliography";
    private static readonly string[] BibliographySchemaUris = [BibliographySchemaUri];
    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";

    public static XDocument BuildCombinedCommentsXml(WordBuildContext ctx)
    {
        bool modern = ctx.HasModernComments || ctx.RichComments.Count > 0;
        var root = new XElement(W + "comments",
            new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName));
        if (modern)
        {
            root.Add(
                new XAttribute(XNamespace.Xmlns + "w14", W14.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
                new XAttribute(Mc + "Ignorable", "w14"));
        }

        var ordered = new List<(int Id, XElement Element)>(ctx.Comments.Count + ctx.RichComments.Count);

        foreach ((int id, string author, string initials, DateTime dateUtc, string text) in ctx.Comments)
        {
            string clean = OoxmlXmlSecurity.StripInvalidXmlChars(text);
            var t = new XElement(W + "t", clean);
            if (clean.Length > 0 && (char.IsWhiteSpace(clean[0]) || char.IsWhiteSpace(clean[^1])))
            {
                t.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
            }

            var p = new XElement(W + "p",
                new XElement(W + "pPr", new XElement(W + "pStyle", new XAttribute(W + "val", "CommentText"))),
                new XElement(W + "r",
                    new XElement(W + "rPr", new XElement(W + "rStyle", new XAttribute(W + "val", "CommentReference"))),
                    new XElement(W + "annotationRef")),
                new XElement(W + "r", t));

            if (modern)
            {
                string paraId = ctx.CommentIdToParaId.TryGetValue(id, out string? existing) ? existing : ctx.AllocateParaId();
                p.Add(new XAttribute(W14 + "paraId", paraId), new XAttribute(W14 + "textId", "77777777"));
            }

            ordered.Add((id, new XElement(W + "comment",
                new XAttribute(W + "id", id.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "author", author),
                new XAttribute(W + "date", dateUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
                new XAttribute(W + "initials", initials),
                p)));
        }

        string prevPart = ctx.CurrentPartPath;
        ctx.CurrentPartPath = "word/comments.xml";
        try
        {
            foreach (WordRichCommentEntry entry in ctx.RichComments)
            {
                var commentEl = new XElement(W + "comment",
                    new XAttribute(W + "id", entry.Id.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute(W + "author", OoxmlXmlSecurity.StripInvalidXmlChars(entry.Author)),
                    new XAttribute(W + "date", entry.DateUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
                    new XAttribute(W + "initials", OoxmlXmlSecurity.StripInvalidXmlChars(entry.Initials)));

                for (int i = 0; i < entry.Paragraphs.Count; i++)
                {
                    XElement pElem = WordXmlWriter.BuildParagraphElement(entry.Paragraphs[i], ctx.Document, ctx: ctx);
                    string pId = i == entry.Paragraphs.Count - 1 ? entry.ParaId : ctx.AllocateParaId();
                    pElem.Add(new XAttribute(W14 + "paraId", pId), new XAttribute(W14 + "textId", "77777777"));
                    EnsureAnnotationStyleAndRef(pElem, i == 0, "CommentText", "CommentReference", "annotationRef");
                    commentEl.Add(pElem);
                }

                ordered.Add((entry.Id, commentEl));
            }
        }
        finally
        {
            ctx.CurrentPartPath = prevPart;
        }

        ordered.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < ordered.Count; i++)
        {
            root.Add(ordered[i].Element);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static void EmitModernCommentAndPeopleParts(WordBuildContext ctx)
    {
        if (ctx.RichComments.Count > 0)
        {
            var exRoot = new XElement(W15 + "commentsEx",
                new XAttribute(XNamespace.Xmlns + "w15", W15.NamespaceName));
            var idsRoot = new XElement(W16Cid + "commentsIds",
                new XAttribute(XNamespace.Xmlns + "w16cid", W16Cid.NamespaceName));
            var cexRoot = new XElement(W16Cex + "commentsExtensible",
                new XAttribute(XNamespace.Xmlns + "w16cex", W16Cex.NamespaceName));

            foreach (WordRichCommentEntry entry in ctx.RichComments)
            {
                var exEl = new XElement(W15 + "commentEx", new XAttribute(W15 + "paraId", entry.ParaId));
                if (!string.IsNullOrEmpty(entry.ParentParaId))
                {
                    exEl.Add(new XAttribute(W15 + "paraIdParent", entry.ParentParaId));
                }

                exEl.Add(new XAttribute(W15 + "done", entry.IsResolved ? "1" : "0"));
                exRoot.Add(exEl);

                idsRoot.Add(new XElement(W16Cid + "commentId",
                    new XAttribute(W16Cid + "paraId", entry.ParaId),
                    new XAttribute(W16Cid + "durableId", entry.DurableId)));

                cexRoot.Add(new XElement(W16Cex + "commentExtensible",
                    new XAttribute(W16Cex + "durableId", entry.DurableId),
                    new XAttribute(W16Cex + "dateUtc", entry.DateUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))));
            }

            ctx.Package.AddXmlPart("word/commentsExtended.xml", new XDocument(new XDeclaration("1.0", "utf-8", "yes"), exRoot), CommentsExtendedContentType);
            ctx.Package.AddRelationship("word/document.xml", RelCommentsExtended, "commentsExtended.xml");

            ctx.Package.AddXmlPart("word/commentsIds.xml", new XDocument(new XDeclaration("1.0", "utf-8", "yes"), idsRoot), CommentsIdsContentType);
            ctx.Package.AddRelationship("word/document.xml", RelCommentsIds, "commentsIds.xml");

            ctx.Package.AddXmlPart("word/commentsExtensible.xml", new XDocument(new XDeclaration("1.0", "utf-8", "yes"), cexRoot), CommentsExtensibleContentType);
            ctx.Package.AddRelationship("word/document.xml", RelCommentsExtensible, "commentsExtensible.xml");
        }

        if (ctx.Document.People.Count > 0 || ctx.RichComments.Count > 0)
        {
            var peopleMap = new Dictionary<string, WordPersonEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (WordPersonEntry p in ctx.Document.People)
            {
                peopleMap[p.Author] = p;
            }

            foreach (WordRichCommentEntry c in ctx.RichComments)
            {
                if (!peopleMap.ContainsKey(c.Author))
                {
                    peopleMap[c.Author] = new WordPersonEntry(c.Author, c.UserId, c.ProviderId);
                }
            }

            var peopleRoot = new XElement(W15 + "people",
                new XAttribute(XNamespace.Xmlns + "w15", W15.NamespaceName));
            foreach (WordPersonEntry person in peopleMap.Values)
            {
                var personEl = new XElement(W15 + "person",
                    new XAttribute(W15 + "author", OoxmlXmlSecurity.StripInvalidXmlChars(person.Author)));
                if (!string.IsNullOrWhiteSpace(person.UserId))
                {
                    personEl.Add(new XElement(W15 + "presenceInfo",
                        new XAttribute(W15 + "providerId", string.IsNullOrWhiteSpace(person.ProviderId) ? "None" : OoxmlXmlSecurity.StripInvalidXmlChars(person.ProviderId)),
                        new XAttribute(W15 + "userId", OoxmlXmlSecurity.StripInvalidXmlChars(person.UserId))));
                }

                peopleRoot.Add(personEl);
            }

            ctx.Package.AddXmlPart("word/people.xml", new XDocument(new XDeclaration("1.0", "utf-8", "yes"), peopleRoot), PeopleContentType);
            ctx.Package.AddRelationship("word/document.xml", RelPeople, "people.xml");
        }
    }

    public static void FlushModernCommentAndPeoplePartsToTemplatePackage(WordBuildContext ctx, Templates.TemplatePackage pkg)
    {
        if (ctx.RichComments.Count > 0)
        {
            XDocument exDoc = GetOrCreateTemplatePart(pkg, "word/commentsExtended.xml", W15 + "commentsEx", "w15", W15.NamespaceName, CommentsExtendedContentType, RelCommentsExtended, "commentsExtended.xml");
            XDocument idsDoc = GetOrCreateTemplatePart(pkg, "word/commentsIds.xml", W16Cid + "commentsIds", "w16cid", W16Cid.NamespaceName, CommentsIdsContentType, RelCommentsIds, "commentsIds.xml");
            XDocument cexDoc = GetOrCreateTemplatePart(pkg, "word/commentsExtensible.xml", W16Cex + "commentsExtensible", "w16cex", W16Cex.NamespaceName, CommentsExtensibleContentType, RelCommentsExtensible, "commentsExtensible.xml");

            foreach (WordRichCommentEntry entry in ctx.RichComments)
            {
                var exEl = new XElement(W15 + "commentEx", new XAttribute(W15 + "paraId", entry.ParaId));
                if (!string.IsNullOrEmpty(entry.ParentParaId))
                {
                    exEl.Add(new XAttribute(W15 + "paraIdParent", entry.ParentParaId));
                }

                exEl.Add(new XAttribute(W15 + "done", entry.IsResolved ? "1" : "0"));
                exDoc.Root!.Add(exEl);

                idsDoc.Root!.Add(new XElement(W16Cid + "commentId",
                    new XAttribute(W16Cid + "paraId", entry.ParaId),
                    new XAttribute(W16Cid + "durableId", entry.DurableId)));

                cexDoc.Root!.Add(new XElement(W16Cex + "commentExtensible",
                    new XAttribute(W16Cex + "durableId", entry.DurableId),
                    new XAttribute(W16Cex + "dateUtc", entry.DateUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))));
            }
        }

        if (ctx.Document.People.Count > 0 || ctx.RichComments.Count > 0)
        {
            XDocument peopleDoc = GetOrCreateTemplatePart(pkg, "word/people.xml", W15 + "people", "w15", W15.NamespaceName, PeopleContentType, RelPeople, "people.xml");
            var existingAuthors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (XElement existing in peopleDoc.Root!.Elements(W15 + "person"))
            {
                string? author = (string?)existing.Attribute(W15 + "author");
                if (!string.IsNullOrWhiteSpace(author))
                {
                    existingAuthors.Add(author);
                }
            }

            var peopleMap = new Dictionary<string, WordPersonEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (WordPersonEntry p in ctx.Document.People)
            {
                peopleMap[p.Author] = p;
            }

            foreach (WordRichCommentEntry c in ctx.RichComments)
            {
                if (!peopleMap.ContainsKey(c.Author))
                {
                    peopleMap[c.Author] = new WordPersonEntry(c.Author, c.UserId, c.ProviderId);
                }
            }

            foreach (WordPersonEntry person in peopleMap.Values)
            {
                string cleanAuthor = OoxmlXmlSecurity.StripInvalidXmlChars(person.Author);
                if (!existingAuthors.Add(cleanAuthor))
                {
                    continue;
                }

                var personEl = new XElement(W15 + "person", new XAttribute(W15 + "author", cleanAuthor));
                if (!string.IsNullOrWhiteSpace(person.UserId))
                {
                    personEl.Add(new XElement(W15 + "presenceInfo",
                        new XAttribute(W15 + "providerId", string.IsNullOrWhiteSpace(person.ProviderId) ? "None" : OoxmlXmlSecurity.StripInvalidXmlChars(person.ProviderId)),
                        new XAttribute(W15 + "userId", OoxmlXmlSecurity.StripInvalidXmlChars(person.UserId))));
                }

                peopleDoc.Root.Add(personEl);
            }
        }
    }

    private static XDocument GetOrCreateTemplatePart(
        Templates.TemplatePackage pkg,
        string partPath,
        XName rootName,
        string nsPrefix,
        string nsUri,
        string contentType,
        string relType,
        string relTarget)
    {
        if (!pkg.XmlParts.TryGetValue(partPath, out XDocument? doc) || doc.Root is null)
        {
            doc = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(rootName, new XAttribute(XNamespace.Xmlns + nsPrefix, nsUri)));
            pkg.XmlParts[partPath] = doc;
        }

        pkg.SetOverrideContentType(partPath, contentType);
        WordAdvancedXmlWriter.EnsureTemplateDocumentRelationship(pkg, relType, relTarget);
        return doc;
    }

    public static XDocument BuildCombinedNotesXml(
        WordBuildContext ctx,
        bool isEndnote)
    {
        string rootName = isEndnote ? "endnotes" : "footnotes";
        string itemName = isEndnote ? "endnote" : "footnote";
        string paraStyle = isEndnote ? "EndnoteText" : "FootnoteText";
        string refStyle = isEndnote ? "EndnoteReference" : "FootnoteReference";
        string refElem = isEndnote ? "endnoteRef" : "footnoteRef";

        var root = new XElement(W + rootName,
            new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
            BuildSeparatorNote(itemName, "separator", "-1", "separator"),
            BuildSeparatorNote(itemName, "continuationSeparator", "0", "continuationSeparator"));

        var ordered = new List<(int Id, XElement Element)>();
        List<(int Id, string Text)> simpleList = isEndnote ? ctx.Endnotes : ctx.Footnotes;
        List<WordRichNoteEntry> richList = isEndnote ? ctx.RichEndnotes : ctx.RichFootnotes;

        foreach ((int id, string text) in simpleList)
        {
            string clean = OoxmlXmlSecurity.StripInvalidXmlChars(text);
            ordered.Add((id, new XElement(W + itemName,
                new XAttribute(W + "id", id.ToString(CultureInfo.InvariantCulture)),
                new XElement(W + "p",
                    new XElement(W + "pPr", new XElement(W + "pStyle", new XAttribute(W + "val", paraStyle))),
                    new XElement(W + "r",
                        new XElement(W + "rPr", new XElement(W + "rStyle", new XAttribute(W + "val", refStyle))),
                        new XElement(W + refElem)),
                    new XElement(W + "r",
                        new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), " " + clean))))));
        }

        string prevPart = ctx.CurrentPartPath;
        ctx.CurrentPartPath = isEndnote ? "word/endnotes.xml" : "word/footnotes.xml";
        try
        {
            foreach (WordRichNoteEntry entry in richList)
            {
                var noteEl = new XElement(W + itemName,
                    new XAttribute(W + "id", entry.Id.ToString(CultureInfo.InvariantCulture)));
                for (int i = 0; i < entry.Paragraphs.Count; i++)
                {
                    XElement pElem = WordXmlWriter.BuildParagraphElement(entry.Paragraphs[i], ctx.Document, ctx: ctx);
                    EnsureAnnotationStyleAndRef(pElem, i == 0, paraStyle, refStyle, refElem, addLeadingSpace: true);
                    noteEl.Add(pElem);
                }

                ordered.Add((entry.Id, noteEl));
            }
        }
        finally
        {
            ctx.CurrentPartPath = prevPart;
        }

        ordered.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < ordered.Count; i++)
        {
            root.Add(ordered[i].Element);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XElement BuildNotePropertiesElement(WordNotePropertiesOptions opts, bool isEndnote, bool forSettings)
    {
        var el = new XElement(W + (isEndnote ? "endnotePr" : "footnotePr"));
        if (!isEndnote && opts.FootnotePosition.HasValue)
        {
            string posVal = opts.FootnotePosition.Value switch
            {
                WordFootnotePosition.BeneathText => "beneathText",
                WordFootnotePosition.SectionEnd => "sectEnd",
                WordFootnotePosition.DocumentEnd => "docEnd",
                _ => "pageBottom"
            };
            el.Add(new XElement(W + "pos", new XAttribute(W + "val", posVal)));
        }
        else if (isEndnote && opts.EndnotePosition.HasValue)
        {
            string posVal = opts.EndnotePosition.Value == WordEndnotePosition.SectionEnd ? "sectEnd" : "docEnd";
            el.Add(new XElement(W + "pos", new XAttribute(W + "val", posVal)));
        }

        el.Add(new XElement(W + "numFmt", new XAttribute(W + "val", WordOoxmlParityXmlWriter.FormatPageNumberFormat(opts.NumberFormat))));
        el.Add(new XElement(W + "numStart", new XAttribute(W + "val", Math.Max(0, opts.StartNumber).ToString(CultureInfo.InvariantCulture))));

        string restartVal = opts.RestartRule switch
        {
            WordNoteNumberRestart.EachSection => "eachSect",
            WordNoteNumberRestart.EachPage when !isEndnote => "eachPage",
            _ => "continuous"
        };
        el.Add(new XElement(W + "numRestart", new XAttribute(W + "val", restartVal)));

        if (forSettings)
        {
            string itemName = isEndnote ? "endnote" : "footnote";
            el.Add(
                new XElement(W + itemName, new XAttribute(W + "id", "-1")),
                new XElement(W + itemName, new XAttribute(W + "id", "0")));
        }

        return el;
    }

    public static void WriteSectionNotePropertiesUtf8(ref PooledUtf8XmlWriter w, WordPageSetup ps)
    {
        if (ps.FootnotePropertiesOptions is { } fnOpts)
        {
            XElement el = BuildNotePropertiesElement(fnOpts, isEndnote: false, forSettings: false);
            el.SetAttributeValue(XNamespace.Xmlns + "w", W.NamespaceName);
            w.WriteXElementFragment(el);
        }

        if (ps.EndnotePropertiesOptions is { } enOpts)
        {
            XElement el = BuildNotePropertiesElement(enOpts, isEndnote: true, forSettings: false);
            el.SetAttributeValue(XNamespace.Xmlns + "w", W.NamespaceName);
            w.WriteXElementFragment(el);
        }
    }

    public static void EmitFontTablePart(WordBuildContext ctx)
    {
        if (!ctx.Document.EmitFontTablePart && ctx.Document.EmbeddedFonts.Count == 0)
        {
            return;
        }

        var entries = new Dictionary<string, WordFontTableEntry>(StringComparer.OrdinalIgnoreCase);
        AddDefaultFontIfMissing(entries, ctx.Document.DefaultAsciiFont, "00", "swiss");
        AddDefaultFontIfMissing(entries, ctx.Document.DefaultEastAsiaFont, "88", "swiss");

        foreach (WordFontTableEntry explicitEntry in ctx.Document.FontTableEntries)
        {
            entries[explicitEntry.Name] = explicitEntry;
        }

        var root = new XElement(W + "fonts", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName));
        foreach (WordFontTableEntry entry in entries.Values)
        {
            var fontEl = new XElement(W + "font",
                new XAttribute(W + "name", OoxmlXmlSecurity.StripInvalidXmlChars(entry.Name)));
            if (!string.IsNullOrWhiteSpace(entry.Panose1Hex) && entry.Panose1Hex.Length == 20)
            {
                fontEl.Add(new XElement(W + "panose1", new XAttribute(W + "val", entry.Panose1Hex.ToUpperInvariant())));
            }

            fontEl.Add(
                new XElement(W + "charset", new XAttribute(W + "val", string.IsNullOrWhiteSpace(entry.CharsetHex) ? "00" : entry.CharsetHex.ToUpperInvariant())),
                new XElement(W + "family", new XAttribute(W + "val", string.IsNullOrWhiteSpace(entry.Family) ? "swiss" : entry.Family)),
                new XElement(W + "pitch", new XAttribute(W + "val", string.IsNullOrWhiteSpace(entry.Pitch) ? "variable" : entry.Pitch)));
            root.Add(fontEl);
        }

        WordCompanionPartsXmlWriter.EmitObfuscatedFontsIntoFontTable(root, ctx);

        ctx.Package.AddXmlPart("word/fontTable.xml", new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root), FontTableContentType);
        ctx.Package.AddRelationship("word/document.xml", RelFontTable, "fontTable.xml");
    }

    public static XElement BuildAltChunkElement(WordAltChunkBlock chunk, WordBuildContext ctx)
    {
        int n = ++ctx.AltChunkCounter;
        (string ext, string ct) = chunk.Format switch
        {
            WordAltChunkFormat.Rtf => ("rtf", "application/rtf"),
            WordAltChunkFormat.Docx => ("docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"),
            WordAltChunkFormat.PlainText => ("txt", "text/plain"),
            _ => ("html", "text/html")
        };

        string partPath = string.Create(CultureInfo.InvariantCulture, $"word/afchunk{n}.{ext}");
        ctx.Package.AddBinaryPart(partPath, chunk.ContentBytes);
        ctx.Package.AddOverrideContentType(partPath, ct);
        string rid = ctx.Package.AddRelationship("word/document.xml", RelAltChunk, string.Create(CultureInfo.InvariantCulture, $"afchunk{n}.{ext}"));
        return new XElement(W + "altChunk", new XAttribute(R + "id", rid));
    }

    public static XElement BuildMailMergeElement(WordMailMergeOptions opts, WordBuildContext ctx)
    {
        string docType = opts.MainDocumentType switch
        {
            WordMailMergeMainDocumentType.MailingLabels => "mailingLabels",
            WordMailMergeMainDocumentType.Envelopes => "envelopes",
            WordMailMergeMainDocumentType.Catalog => "catalog",
            WordMailMergeMainDocumentType.Email => "email",
            WordMailMergeMainDocumentType.Fax => "fax",
            _ => "formLetters"
        };

        string dataType = opts.DataType switch
        {
            WordMailMergeDataType.Odbc => "odbc",
            WordMailMergeDataType.Spreadsheet => "spreadsheet",
            WordMailMergeDataType.TextFile => "textFile",
            WordMailMergeDataType.Query => "query",
            WordMailMergeDataType.Database => "database",
            _ => "native"
        };

        var mm = new XElement(W + "mailMerge",
            new XElement(W + "mainDocumentType", new XAttribute(W + "val", docType)));

        if (opts.LinkToQuery)
        {
            mm.Add(new XElement(W + "linkToQuery"));
        }

        mm.Add(new XElement(W + "dataType", new XAttribute(W + "val", dataType)));

        if (!string.IsNullOrWhiteSpace(opts.ConnectString))
        {
            mm.Add(new XElement(W + "connectString", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(opts.ConnectString))));
        }

        if (!string.IsNullOrWhiteSpace(opts.Query))
        {
            mm.Add(new XElement(W + "query", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(opts.Query))));
        }

        if (!string.IsNullOrWhiteSpace(opts.DataSourceUri))
        {
            string rid = ctx.Package.AddRelationship(
                "word/settings.xml",
                RelMailMergeSource,
                OoxmlXmlSecurity.StripInvalidXmlChars(opts.DataSourceUri.Trim()),
                isExternal: true);
            mm.Add(new XElement(W + "dataSource", new XAttribute(R + "id", rid)));
        }

        if (opts.DoNotSuppressBlankLines)
        {
            mm.Add(new XElement(W + "doNotSuppressBlankLines"));
        }

        if (opts.ViewMergedData)
        {
            mm.Add(new XElement(W + "viewMergedData"));
        }

        return mm;
    }

    public static WordCustomXmlPartModel BuildBibliographyCustomXmlPart(WordDocumentBuilder doc)
    {
        var sourcesRoot = new XElement(Bib + "Sources",
            new XAttribute(XNamespace.Xmlns + "b", Bib.NamespaceName),
            new XAttribute("SelectedStyle", OoxmlXmlSecurity.StripInvalidXmlChars(doc.BibliographySelectedStyle)),
            new XAttribute("StyleName", OoxmlXmlSecurity.StripInvalidXmlChars(doc.BibliographyStyleName)));

        foreach (WordBibliographySource src in doc.BibliographySources)
        {
            var srcEl = new XElement(Bib + "Source",
                new XElement(Bib + "Tag", OoxmlXmlSecurity.StripInvalidXmlChars(src.Tag)),
                new XElement(Bib + "SourceType", src.SourceType.ToString()),
                new XElement(Bib + "Title", OoxmlXmlSecurity.StripInvalidXmlChars(src.Title)));

            if (!string.IsNullOrWhiteSpace(src.Year)) srcEl.Add(new XElement(Bib + "Year", OoxmlXmlSecurity.StripInvalidXmlChars(src.Year)));
            if (!string.IsNullOrWhiteSpace(src.City)) srcEl.Add(new XElement(Bib + "City", OoxmlXmlSecurity.StripInvalidXmlChars(src.City)));
            if (!string.IsNullOrWhiteSpace(src.Publisher)) srcEl.Add(new XElement(Bib + "Publisher", OoxmlXmlSecurity.StripInvalidXmlChars(src.Publisher)));
            if (!string.IsNullOrWhiteSpace(src.JournalName)) srcEl.Add(new XElement(Bib + "JournalName", OoxmlXmlSecurity.StripInvalidXmlChars(src.JournalName)));
            if (!string.IsNullOrWhiteSpace(src.Volume)) srcEl.Add(new XElement(Bib + "Volume", OoxmlXmlSecurity.StripInvalidXmlChars(src.Volume)));
            if (!string.IsNullOrWhiteSpace(src.Issue)) srcEl.Add(new XElement(Bib + "Issue", OoxmlXmlSecurity.StripInvalidXmlChars(src.Issue)));
            if (!string.IsNullOrWhiteSpace(src.Pages)) srcEl.Add(new XElement(Bib + "Pages", OoxmlXmlSecurity.StripInvalidXmlChars(src.Pages)));
            if (!string.IsNullOrWhiteSpace(src.Url)) srcEl.Add(new XElement(Bib + "URL", OoxmlXmlSecurity.StripInvalidXmlChars(src.Url)));

            if (src.Authors.Count > 0)
            {
                var nameList = new XElement(Bib + "NameList");
                for (int i = 0; i < src.Authors.Count; i++)
                {
                    WordBibliographyAuthor a = src.Authors[i];
                    var person = new XElement(Bib + "Person",
                        new XElement(Bib + "Last", OoxmlXmlSecurity.StripInvalidXmlChars(a.Last)),
                        new XElement(Bib + "First", OoxmlXmlSecurity.StripInvalidXmlChars(a.First)));
                    if (!string.IsNullOrWhiteSpace(a.Middle))
                    {
                        person.Add(new XElement(Bib + "Middle", OoxmlXmlSecurity.StripInvalidXmlChars(a.Middle)));
                    }

                    nameList.Add(person);
                }

                srcEl.Add(new XElement(Bib + "Author", new XElement(Bib + "Author", nameList)));
            }

            sourcesRoot.Add(srcEl);
        }

        string xmlText = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), sourcesRoot)
            .ToString(SaveOptions.DisableFormatting);
        return new WordCustomXmlPartModel(
            "{B4D9C7E0-82A1-4F3B-9C12-7E5A8B3D1F01}",
            xmlText,
            BibliographySchemaUris);
    }

    public static void AppendCustomNumberingElements(XElement numberingRoot, WordDocumentBuilder doc, OpcPackageWriter? pkg)
    {
        if (doc.CustomNumberings.Count == 0)
        {
            return;
        }

        var picBulletElems = new List<XElement>();
        var abstractElems = new List<XElement>();
        var numElems = new List<XElement>();
        int nextPicBulletId = 0;

        for (int i = 0; i < doc.CustomNumberings.Count; i++)
        {
            WordResolvedCustomNumbering resolved = doc.CustomNumberings[i];
            WordCustomNumberingDefinition def = resolved.Definition;
            int? picBulletId = null;

            if (def.PictureBulletBytes is { Length: > 0 } imgBytes && pkg is not null)
            {
                OoxmlImageInfo imgInfo = OoxmlImageHelper.Inspect(imgBytes);
                int pbId = nextPicBulletId++;
                picBulletId = pbId;
                string mediaPath = string.Create(CultureInfo.InvariantCulture, $"word/media/picBullet{pbId}.{imgInfo.Extension}");
                pkg.AddBinaryPart(mediaPath, imgBytes, imgInfo.Extension, imgInfo.ContentType);
                string imgRid = pkg.AddRelationship("word/numbering.xml", RelImage, string.Create(CultureInfo.InvariantCulture, $"media/picBullet{pbId}.{imgInfo.Extension}"));

                double safeBulletPt = double.IsFinite(def.PictureBulletSizePt) ? Math.Clamp(def.PictureBulletSizePt, 4.0, 10_000.0) : 10.0;
                string ptStr = safeBulletPt.ToString("0.##", CultureInfo.InvariantCulture);
                picBulletElems.Add(new XElement(W + "numPicBullet",
                    new XAttribute(W + "numPicBulletId", pbId.ToString(CultureInfo.InvariantCulture)),
                    new XElement(W + "pict",
                        new XElement(V + "shape",
                            new XAttribute("id", string.Create(CultureInfo.InvariantCulture, $"_x0000_i{1025 + pbId}")),
                            new XAttribute("type", "#_x0000_t75"),
                            new XAttribute("style", $"width:{ptStr}pt;height:{ptStr}pt"),
                            new XElement(V + "imagedata",
                                new XAttribute(R + "id", imgRid),
                                new XAttribute(O + "title", string.Empty))))));
            }

            var numFmtEl = new XElement(W + "numFmt",
                new XAttribute(W + "val", string.IsNullOrWhiteSpace(def.NumberFormat) ? "decimal" : def.NumberFormat));
            if (string.Equals(def.NumberFormat, "custom", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(def.CustomFormatPattern))
            {
                numFmtEl.Add(new XAttribute(W + "format", OoxmlXmlSecurity.StripInvalidXmlChars(def.CustomFormatPattern)));
            }

            double safeIndentPt = double.IsFinite(def.IndentLeftPt) ? Math.Clamp(def.IndentLeftPt, 18.0, 100_000_000.0) : 36.0;
            int indentTwips = OoxmlUnits.PointsToTwips(safeIndentPt);
            var lvlEl = new XElement(W + "lvl",
                new XAttribute(W + "ilvl", "0"),
                new XElement(W + "start", new XAttribute(W + "val", Math.Max(0, def.StartAt).ToString(CultureInfo.InvariantCulture))),
                numFmtEl,
                new XElement(W + "lvlText", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(def.LevelText))));

            if (picBulletId.HasValue)
            {
                lvlEl.Add(new XElement(W + "lvlPicBulletId", new XAttribute(W + "val", picBulletId.Value.ToString(CultureInfo.InvariantCulture))));
            }

            lvlEl.Add(
                new XElement(W + "lvlJc", new XAttribute(W + "val", "left")),
                new XElement(W + "pPr",
                    new XElement(W + "ind",
                        new XAttribute(W + "left", indentTwips.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute(W + "hanging", "360"))));

            abstractElems.Add(new XElement(W + "abstractNum",
                new XAttribute(W + "abstractNumId", resolved.AbstractNumId.ToString(CultureInfo.InvariantCulture)),
                new XElement(W + "multiLevelType", new XAttribute(W + "val", "singleLevel")),
                lvlEl));

            numElems.Add(new XElement(W + "num",
                new XAttribute(W + "numId", resolved.NumId.ToString(CultureInfo.InvariantCulture)),
                new XElement(W + "abstractNumId", new XAttribute(W + "val", resolved.AbstractNumId.ToString(CultureInfo.InvariantCulture)))));
        }

        if (picBulletElems.Count > 0)
        {
            EnsureXmlns(numberingRoot, "r", R.NamespaceName);
            EnsureXmlns(numberingRoot, "v", V.NamespaceName);
            EnsureXmlns(numberingRoot, "o", O.NamespaceName);
            for (int i = picBulletElems.Count - 1; i >= 0; i--)
            {
                numberingRoot.AddFirst(picBulletElems[i]);
            }
        }

        // Insert custom abstractNum elements before existing w:num elements to preserve schema order.
        XElement? firstNum = numberingRoot.Element(W + "num");
        for (int i = 0; i < abstractElems.Count; i++)
        {
            if (firstNum is not null)
            {
                firstNum.AddBeforeSelf(abstractElems[i]);
            }
            else
            {
                numberingRoot.Add(abstractElems[i]);
            }
        }

        for (int i = 0; i < numElems.Count; i++)
        {
            numberingRoot.Add(numElems[i]);
        }
    }

    public static void AppendLegacyFormFieldRuns(XElement pElem, WordLegacyFormFieldDefinition field)
    {
        var ffData = new XElement(W + "ffData",
            new XElement(W + "name", new XAttribute(W + "val", WordAdvancedHelper.SanitizeBookmarkName(field.Name))));
        ffData.Add(field.Enabled
            ? new XElement(W + "enabled")
            : new XElement(W + "enabled", new XAttribute(W + "val", "0")));
        ffData.Add(new XElement(W + "calcOnExit", new XAttribute(W + "val", field.CalculateOnExit ? "1" : "0")));

        if (!string.IsNullOrEmpty(field.HelpText))
        {
            ffData.Add(new XElement(W + "helpText",
                new XAttribute(W + "type", "text"),
                new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(field.HelpText))));
        }

        if (!string.IsNullOrEmpty(field.StatusText))
        {
            ffData.Add(new XElement(W + "statusText",
                new XAttribute(W + "type", "text"),
                new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(field.StatusText))));
        }

        string instr;
        string? cachedText = null;
        switch (field.Kind)
        {
            case WordLegacyFormFieldKind.CheckBox:
            {
                var cb = new XElement(W + "checkBox");
                if (field.CheckBoxSizePt is { } cbSizePt && double.IsFinite(cbSizePt) && cbSizePt > 0.0)
                {
                    int halfPoints = OoxmlUnits.PointsToHalfPoints(Math.Min(cbSizePt, 100_000_000.0));
                    cb.Add(new XElement(W + "size", new XAttribute(W + "val", halfPoints.ToString(CultureInfo.InvariantCulture))));
                }
                else
                {
                    cb.Add(new XElement(W + "sizeAuto"));
                }

                cb.Add(
                    new XElement(W + "default", new XAttribute(W + "val", field.Checked ? "1" : "0")),
                    new XElement(W + "checked", new XAttribute(W + "val", field.Checked ? "1" : "0")));
                ffData.Add(cb);
                instr = " FORMCHECKBOX ";
                break;
            }

            case WordLegacyFormFieldKind.DropDownList:
            {
                int selected = field.ListEntries.Count > 0 ? Math.Clamp(field.SelectedIndex, 0, field.ListEntries.Count - 1) : 0;
                var dd = new XElement(W + "ddList",
                    new XElement(W + "result", new XAttribute(W + "val", selected.ToString(CultureInfo.InvariantCulture))),
                    new XElement(W + "default", new XAttribute(W + "val", "0")));
                for (int i = 0; i < field.ListEntries.Count; i++)
                {
                    dd.Add(new XElement(W + "listEntry", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(field.ListEntries[i]))));
                }

                ffData.Add(dd);
                instr = " FORMDROPDOWN ";
                break;
            }

            default:
            {
                var ti = new XElement(W + "textInput", new XElement(W + "type", new XAttribute(W + "val", "regular")));
                if (!string.IsNullOrEmpty(field.DefaultText))
                {
                    ti.Add(new XElement(W + "default", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(field.DefaultText))));
                }

                if (field.MaxLength.HasValue && field.MaxLength.Value > 0)
                {
                    ti.Add(new XElement(W + "maxLength", new XAttribute(W + "val", field.MaxLength.Value.ToString(CultureInfo.InvariantCulture))));
                }

                if (!string.IsNullOrEmpty(field.TextFormat))
                {
                    ti.Add(new XElement(W + "format", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(field.TextFormat))));
                }

                ffData.Add(ti);
                instr = " FORMTEXT ";
                cachedText = field.TextValue ?? field.DefaultText ?? string.Empty;
                break;
            }
        }

        pElem.Add(new XElement(W + "r",
            new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "begin"), ffData)));
        pElem.Add(new XElement(W + "r",
            new XElement(W + "instrText", new XAttribute(XNamespace.Xml + "space", "preserve"), instr)));

        if (cachedText is not null)
        {
            pElem.Add(new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "separate"))));
            string cleanVal = OoxmlXmlSecurity.StripInvalidXmlChars(cachedText);
            var t = new XElement(W + "t", cleanVal);
            if (cleanVal.Length > 0 && (char.IsWhiteSpace(cleanVal[0]) || char.IsWhiteSpace(cleanVal[^1])))
            {
                t.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
            }

            pElem.Add(new XElement(W + "r", t));
        }

        pElem.Add(new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "end"))));
    }

    private static XElement BuildSeparatorNote(string itemName, string typeVal, string idVal, string sepElem) =>
        new(W + itemName,
            new XAttribute(W + "type", typeVal),
            new XAttribute(W + "id", idVal),
            new XElement(W + "p",
                new XElement(W + "pPr",
                    new XElement(W + "spacing",
                        new XAttribute(W + "after", "0"),
                        new XAttribute(W + "line", "240"),
                        new XAttribute(W + "lineRule", "auto"))),
                new XElement(W + "r", new XElement(W + sepElem))));

    private static void EnsureAnnotationStyleAndRef(
        XElement pElem,
        bool insertReferenceRun,
        string paraStyle,
        string refStyle,
        string refElemName,
        bool addLeadingSpace = false)
    {
        XElement? pPr = pElem.Element(W + "pPr");
        if (pPr is null)
        {
            pPr = new XElement(W + "pPr", new XElement(W + "pStyle", new XAttribute(W + "val", paraStyle)));
            pElem.AddFirst(pPr);
        }
        else if (pPr.Element(W + "pStyle") is null)
        {
            pPr.AddFirst(new XElement(W + "pStyle", new XAttribute(W + "val", paraStyle)));
        }

        if (!insertReferenceRun)
        {
            return;
        }

        var refRun = new XElement(W + "r",
            new XElement(W + "rPr", new XElement(W + "rStyle", new XAttribute(W + "val", refStyle))),
            new XElement(W + refElemName));
        pPr.AddAfterSelf(refRun);
        if (addLeadingSpace)
        {
            refRun.AddAfterSelf(new XElement(W + "r",
                new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), " ")));
        }
    }

    private static void AddDefaultFontIfMissing(Dictionary<string, WordFontTableEntry> map, string name, string charsetHex, string family)
    {
        if (!string.IsNullOrWhiteSpace(name) && !map.ContainsKey(name))
        {
            map[name] = new WordFontTableEntry(name, charsetHex, family);
        }
    }

    private static void EnsureXmlns(XElement root, string prefix, string nsUri)
    {
        if (root.Attribute(XNamespace.Xmlns + prefix) is null)
        {
            root.Add(new XAttribute(XNamespace.Xmlns + prefix, nsUri));
        }
    }
}
