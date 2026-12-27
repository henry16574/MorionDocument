using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Word;

namespace Morion.Document.Templates;

public sealed partial class WordTemplateEditor
{
    private static readonly XNamespace W15 = "http://schemas.microsoft.com/office/word/2012/wordml";
    private static readonly XNamespace W16Cid = "http://schemas.microsoft.com/office/word/2016/wordml/cid";
    private static readonly XNamespace W16Cex = "http://schemas.microsoft.com/office/word/2018/wordml/cex";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    private const string CommentsPartPath = "word/comments.xml";
    private const string CommentsExPartPath = "word/commentsExtended.xml";
    private const string CommentsIdsPartPath = "word/commentsIds.xml";
    private const string CommentsExtPartPath = "word/commentsExtensible.xml";
    private const string PeoplePartPath = "word/people.xml";

    /// <summary>
    /// Appends a threaded reply to an existing comment (<paramref name="parentCommentId"/>), updating
    /// <c>word/comments.xml</c>, <c>word/commentsExtended.xml</c> (<c>w15:paraIdParent</c>),
    /// <c>word/commentsIds.xml</c>, <c>word/commentsExtensible.xml</c>, and <c>word/people.xml</c>.
    /// </summary>
    public WordTemplateEditor AddCommentReply(
        int parentCommentId,
        string author,
        string text,
        string? initials = null,
        string? userId = null,
        DateTime? dateUtc = null)
    {
        if (parentCommentId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parentCommentId), parentCommentId, "Parent comment ID must be positive.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (!_package.XmlParts.TryGetValue(CommentsPartPath, out XDocument? commentsDoc) || commentsDoc.Root is null)
        {
            throw new InvalidOperationException("Document does not contain a word/comments.xml part.");
        }

        string parentIdStr = parentCommentId.ToString(CultureInfo.InvariantCulture);
        XElement? parentComment = commentsDoc.Root.Elements(W + "comment")
            .FirstOrDefault(c => string.Equals((string?)c.Attribute(W + "id"), parentIdStr, StringComparison.Ordinal));
        if (parentComment is null)
        {
            throw new InvalidOperationException($"Comment with ID '{parentCommentId}' was not found.");
        }

        EnsureCommentsW14Namespaces(commentsDoc.Root);
        string parentParaId = EnsureCommentParaId(parentComment, commentsDoc.Root);

        int nextCommentId = FindNextCommentId(commentsDoc.Root);
        string newIdStr = nextCommentId.ToString(CultureInfo.InvariantCulture);
        string replyParaId = AllocateUniqueHexId(commentsDoc.Root, W14 + "paraId", 0x3A4B5C60u);
        DateTime timestamp = dateUtc.HasValue
            ? (dateUtc.Value.Kind == DateTimeKind.Utc ? dateUtc.Value : dateUtc.Value.ToUniversalTime())
            : DateTime.UtcNow;
        string cleanAuthor = string.IsNullOrWhiteSpace(author) ? "Morion" : OoxmlXmlSecurity.StripInvalidXmlChars(author.Trim());
        string cleanInitials = WordAdvancedHelper.ComputeInitials(cleanAuthor, initials);
        string cleanText = OoxmlXmlSecurity.StripInvalidXmlChars(text);

        var tElem = new XElement(W + "t", cleanText);
        if (cleanText.Length > 0 && (char.IsWhiteSpace(cleanText[0]) || char.IsWhiteSpace(cleanText[^1])))
        {
            tElem.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
        }

        var replyComment = new XElement(W + "comment",
            new XAttribute(W + "id", newIdStr),
            new XAttribute(W + "author", cleanAuthor),
            new XAttribute(W + "date", timestamp.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
            new XAttribute(W + "initials", cleanInitials),
            new XElement(W + "p",
                new XAttribute(W14 + "paraId", replyParaId),
                new XAttribute(W14 + "textId", "77777777"),
                new XElement(W + "pPr", new XElement(W + "pStyle", new XAttribute(W + "val", "CommentText"))),
                new XElement(W + "r",
                    new XElement(W + "rPr", new XElement(W + "rStyle", new XAttribute(W + "val", "CommentReference"))),
                    new XElement(W + "annotationRef")),
                new XElement(W + "r", tElem)));
        commentsDoc.Root.Add(replyComment);

        InsertReplyCommentReferenceInDocument(parentIdStr, newIdStr);

        XDocument exDoc = GetOrCreateCommentsExPart();
        UpsertCommentExEntry(exDoc.Root!, parentParaId, parentParaIdOverride: null, resolvedOverride: null);
        UpsertCommentExEntry(exDoc.Root!, replyParaId, parentParaIdOverride: parentParaId, resolvedOverride: false);

        XDocument idsDoc = GetOrCreateCommentsIdsPart();
        string durableId = AllocateUniqueHexId(idsDoc.Root!, W16Cid + "durableId", 0x51627380u);
        idsDoc.Root!.Add(new XElement(W16Cid + "commentId",
            new XAttribute(W16Cid + "paraId", replyParaId),
            new XAttribute(W16Cid + "durableId", durableId)));

        XDocument cexDoc = GetOrCreateCommentsExtensiblePart();
        cexDoc.Root!.Add(new XElement(W16Cex + "commentExtensible",
            new XAttribute(W16Cex + "durableId", durableId),
            new XAttribute(W16Cex + "dateUtc", timestamp.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))));

        UpsertPersonPartEntry(cleanAuthor, userId);
        return this;
    }

    /// <summary>
    /// Marks a comment thread (<paramref name="commentId"/>) as resolved or reopened via <c>word/commentsExtended.xml</c> (<c>w15:done</c>).
    /// </summary>
    public WordTemplateEditor ResolveComment(int commentId, bool resolved = true)
    {
        if (commentId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(commentId), commentId, "Comment ID must be positive.");
        }

        if (!_package.XmlParts.TryGetValue(CommentsPartPath, out XDocument? commentsDoc) || commentsDoc.Root is null)
        {
            throw new InvalidOperationException("Document does not contain a word/comments.xml part.");
        }

        string idStr = commentId.ToString(CultureInfo.InvariantCulture);
        XElement? commentEl = commentsDoc.Root.Elements(W + "comment")
            .FirstOrDefault(c => string.Equals((string?)c.Attribute(W + "id"), idStr, StringComparison.Ordinal));
        if (commentEl is null)
        {
            throw new InvalidOperationException($"Comment with ID '{commentId}' was not found.");
        }

        EnsureCommentsW14Namespaces(commentsDoc.Root);
        string paraId = EnsureCommentParaId(commentEl, commentsDoc.Root);

        XDocument exDoc = GetOrCreateCommentsExPart();
        UpsertCommentExEntry(exDoc.Root!, paraId, parentParaIdOverride: null, resolvedOverride: resolved);
        return this;
    }

    /// <summary>Reads all typed custom file properties from <c>docProps/custom.xml</c>.</summary>
    public IReadOnlyList<DocumentCustomProperty> GetCustomProperties()
    {
        if (!_package.XmlParts.TryGetValue(OoxmlCustomPropertiesCodec.CustomPropertiesPartPath, out XDocument? customDoc))
        {
            return Array.Empty<DocumentCustomProperty>();
        }

        return OoxmlCustomPropertiesCodec.ReadCustomProperties(customDoc);
    }

    /// <summary>Sets or replaces a typed custom file property in <c>docProps/custom.xml</c>.</summary>
    public WordTemplateEditor SetCustomProperty(DocumentCustomProperty property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return SetCustomProperties([property]);
    }

    /// <summary>Sets or replaces a string custom file property in <c>docProps/custom.xml</c>.</summary>
    public WordTemplateEditor SetCustomProperty(string name, string value) =>
        SetCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Sets or replaces an integer custom file property in <c>docProps/custom.xml</c>.</summary>
    public WordTemplateEditor SetCustomProperty(string name, int value) =>
        SetCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Sets or replaces a double custom file property in <c>docProps/custom.xml</c>.</summary>
    public WordTemplateEditor SetCustomProperty(string name, double value) =>
        SetCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Sets or replaces a boolean custom file property in <c>docProps/custom.xml</c>.</summary>
    public WordTemplateEditor SetCustomProperty(string name, bool value) =>
        SetCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Sets or replaces a UTC timestamp custom file property in <c>docProps/custom.xml</c>.</summary>
    public WordTemplateEditor SetCustomProperty(string name, DateTime value) =>
        SetCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Merges and writes one or more typed custom file properties into <c>docProps/custom.xml</c>.</summary>
    public WordTemplateEditor SetCustomProperties(IEnumerable<DocumentCustomProperty> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        TemplateEditingHelpers.MergeCustomProperties(_package, properties);
        return this;
    }

    /// <summary>Reads extended application properties from <c>docProps/app.xml</c>.</summary>
    public DocumentExtendedProperties GetExtendedProperties()
    {
        if (!_package.XmlParts.TryGetValue(OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath, out XDocument? appDoc))
        {
            return new DocumentExtendedProperties();
        }

        return OoxmlCustomPropertiesCodec.ReadExtendedProperties(appDoc);
    }

    /// <summary>Updates extended application properties in <c>docProps/app.xml</c>.</summary>
    public WordTemplateEditor SetExtendedProperties(Action<DocumentMetadata> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var meta = new DocumentMetadata();
        DocumentExtendedProperties existing = GetExtendedProperties();
        meta.WithApplication(existing.Application)
            .WithAppVersion(existing.AppVersion)
            .WithCompany(existing.Company)
            .WithManager(existing.Manager)
            .WithTemplate(existing.Template)
            .WithHyperlinkBase(existing.HyperlinkBase)
            .WithDocSecurity(existing.DocSecurity);
        configure(meta);
        TemplateEditingHelpers.WriteExtendedProperties(_package, meta);
        return this;
    }

    private void InsertReplyCommentReferenceInDocument(string parentIdStr, string replyIdStr)
    {
        XElement body = GetBodyElement();
        XElement? parentRefRun = body.Descendants(W + "commentReference")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute(W + "id"), parentIdStr, StringComparison.Ordinal))
            ?.Parent;

        var replyRefRun = new XElement(W + "r",
            new XElement(W + "rPr", new XElement(W + "rStyle", new XAttribute(W + "val", "CommentReference"))),
            new XElement(W + "commentReference", new XAttribute(W + "id", replyIdStr)));

        if (parentRefRun is not null && parentRefRun.Parent is not null)
        {
            parentRefRun.AddAfterSelf(
                new XElement(W + "commentRangeStart", new XAttribute(W + "id", replyIdStr)),
                new XElement(W + "commentRangeEnd", new XAttribute(W + "id", replyIdStr)),
                replyRefRun);
        }
        else
        {
            XElement? lastP = body.Elements(W_p).LastOrDefault();
            if (lastP is null)
            {
                lastP = new XElement(W_p);
                body.AddFirst(lastP);
            }

            lastP.Add(
                new XElement(W + "commentRangeStart", new XAttribute(W + "id", replyIdStr)),
                new XElement(W + "commentRangeEnd", new XAttribute(W + "id", replyIdStr)),
                replyRefRun);
        }
    }

    private XDocument GetOrCreateCommentsExPart()
    {
        if (!_package.XmlParts.TryGetValue(CommentsExPartPath, out XDocument? doc) || doc.Root is null)
        {
            doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(W15 + "commentsEx", new XAttribute(XNamespace.Xmlns + "w15", W15.NamespaceName)));
            _package.XmlParts[CommentsExPartPath] = doc;
        }

        _package.SetOverrideContentType(CommentsExPartPath, WordExtendedParityXmlWriter.CommentsExtendedContentType);
        EnsureDocumentRelationship(WordExtendedParityXmlWriter.RelCommentsExtended, "commentsExtended.xml");
        return doc;
    }

    private XDocument GetOrCreateCommentsIdsPart()
    {
        if (!_package.XmlParts.TryGetValue(CommentsIdsPartPath, out XDocument? doc) || doc.Root is null)
        {
            doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(W16Cid + "commentsIds", new XAttribute(XNamespace.Xmlns + "w16cid", W16Cid.NamespaceName)));
            _package.XmlParts[CommentsIdsPartPath] = doc;
        }

        _package.SetOverrideContentType(CommentsIdsPartPath, WordExtendedParityXmlWriter.CommentsIdsContentType);
        EnsureDocumentRelationship(WordExtendedParityXmlWriter.RelCommentsIds, "commentsIds.xml");
        return doc;
    }

    private XDocument GetOrCreateCommentsExtensiblePart()
    {
        if (!_package.XmlParts.TryGetValue(CommentsExtPartPath, out XDocument? doc) || doc.Root is null)
        {
            doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(W16Cex + "commentsExtensible", new XAttribute(XNamespace.Xmlns + "w16cex", W16Cex.NamespaceName)));
            _package.XmlParts[CommentsExtPartPath] = doc;
        }

        _package.SetOverrideContentType(CommentsExtPartPath, WordExtendedParityXmlWriter.CommentsExtensibleContentType);
        EnsureDocumentRelationship(WordExtendedParityXmlWriter.RelCommentsExtensible, "commentsExtensible.xml");
        return doc;
    }

    private void UpsertPersonPartEntry(string author, string? userId)
    {
        if (!_package.XmlParts.TryGetValue(PeoplePartPath, out XDocument? doc) || doc.Root is null)
        {
            doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(W15 + "people", new XAttribute(XNamespace.Xmlns + "w15", W15.NamespaceName)));
            _package.XmlParts[PeoplePartPath] = doc;
        }

        _package.SetOverrideContentType(PeoplePartPath, WordExtendedParityXmlWriter.PeopleContentType);
        EnsureDocumentRelationship(WordExtendedParityXmlWriter.RelPeople, "people.xml");

        XElement root = doc.Root!;
        XElement? existing = root.Elements(W15 + "person")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute(W15 + "author"), author, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = new XElement(W15 + "person", new XAttribute(W15 + "author", author));
            root.Add(existing);
        }

        if (!string.IsNullOrWhiteSpace(userId))
        {
            XElement? presence = existing.Element(W15 + "presenceInfo");
            if (presence is null)
            {
                existing.Add(new XElement(W15 + "presenceInfo",
                    new XAttribute(W15 + "providerId", "None"),
                    new XAttribute(W15 + "userId", OoxmlXmlSecurity.StripInvalidXmlChars(userId))));
            }
            else
            {
                presence.SetAttributeValue(W15 + "userId", OoxmlXmlSecurity.StripInvalidXmlChars(userId));
            }
        }
    }

    private static void UpsertCommentExEntry(XElement exRoot, string paraId, string? parentParaIdOverride, bool? resolvedOverride)
    {
        XElement? existing = exRoot.Elements(W15 + "commentEx")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute(W15 + "paraId"), paraId, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = new XElement(W15 + "commentEx", new XAttribute(W15 + "paraId", paraId));
            if (!string.IsNullOrEmpty(parentParaIdOverride))
            {
                existing.SetAttributeValue(W15 + "paraIdParent", parentParaIdOverride);
            }

            existing.SetAttributeValue(W15 + "done", resolvedOverride == true ? "1" : "0");
            exRoot.Add(existing);
            return;
        }

        if (!string.IsNullOrEmpty(parentParaIdOverride))
        {
            existing.SetAttributeValue(W15 + "paraIdParent", parentParaIdOverride);
        }

        if (resolvedOverride.HasValue)
        {
            existing.SetAttributeValue(W15 + "done", resolvedOverride.Value ? "1" : "0");
        }
    }

    private static void EnsureCommentsW14Namespaces(XElement commentsRoot)
    {
        EnsureNamespaceAttr(commentsRoot, "w14", W14.NamespaceName);
        EnsureNamespaceAttr(commentsRoot, "mc", Mc.NamespaceName);
        XAttribute? ign = commentsRoot.Attribute(Mc + "Ignorable");
        if (ign is null)
        {
            commentsRoot.Add(new XAttribute(Mc + "Ignorable", "w14"));
        }
        else if (!ign.Value.Contains("w14", StringComparison.Ordinal))
        {
            ign.Value = (ign.Value + " w14").Trim();
        }
    }

    private static string EnsureCommentParaId(XElement commentEl, XElement commentsRoot)
    {
        XElement? lastP = commentEl.Elements(W + "p").LastOrDefault();
        if (lastP is null)
        {
            lastP = new XElement(W + "p");
            commentEl.Add(lastP);
        }

        string? existing = (string?)lastP.Attribute(W14 + "paraId");
        if (!string.IsNullOrEmpty(existing))
        {
            return existing;
        }

        string allocated = AllocateUniqueHexId(commentsRoot, W14 + "paraId", 0x2A3B4C50u);
        lastP.SetAttributeValue(W14 + "paraId", allocated);
        if (lastP.Attribute(W14 + "textId") is null)
        {
            lastP.SetAttributeValue(W14 + "textId", "77777777");
        }

        return allocated;
    }

    private static int FindNextCommentId(XElement commentsRoot)
    {
        int max = 0;
        foreach (XElement c in commentsRoot.Elements(W + "comment"))
        {
            if (int.TryParse((string?)c.Attribute(W + "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id > max)
            {
                max = id;
            }
        }

        return max + 1;
    }

    private static string AllocateUniqueHexId(XElement root, XName attrName, uint seed)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement el in root.DescendantsAndSelf())
        {
            string? val = (string?)el.Attribute(attrName);
            if (!string.IsNullOrEmpty(val)) used.Add(val);
        }

        uint cur = seed;
        while (true)
        {
            string candidate = (++cur).ToString("X8", CultureInfo.InvariantCulture);
            if (used.Add(candidate)) return candidate;
        }
    }
}
