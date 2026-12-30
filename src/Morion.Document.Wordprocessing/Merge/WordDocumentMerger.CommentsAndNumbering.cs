using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Merge;

public static partial class WordDocumentMerger
{
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private static readonly XNamespace W15 = "http://schemas.microsoft.com/office/word/2012/wordml";
    private static readonly XNamespace W16Cid = "http://schemas.microsoft.com/office/word/2016/wordml/cid";
    private static readonly XNamespace W16Cex = "http://schemas.microsoft.com/office/word/2018/wordml/cex";

    private const string CommentsExPartPath = "word/commentsExtended.xml";
    private const string CommentsIdsPartPath = "word/commentsIds.xml";
    private const string CommentsExtPartPath = "word/commentsExtensible.xml";
    private const string PeoplePartPath = "word/people.xml";

    private static Dictionary<int, int> MergeNumbering(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        int docIdx,
        MergeState state)
    {
        var numIdMap = new Dictionary<int, int>();
        if (!srcPkg.XmlParts.TryGetValue(NumberingPartPath, out XDocument? srcNumDoc) || srcNumDoc.Root is null) return numIdMap;

        Dictionary<string, string> numRidMap = CopySimplePartRelationships(
            srcPkg, basePkg, NumberingPartPath, NumberingPartPath, docIdx, state);

        if (!basePkg.XmlParts.TryGetValue(NumberingPartPath, out XDocument? baseNumDoc) || baseNumDoc.Root is null)
        {
            var clonedNumDoc = new XDocument(srcNumDoc);
            if (numRidMap.Count > 0 && clonedNumDoc.Root is not null)
            {
                MergePackageHelpers.RemapRelAttributes(clonedNumDoc.Root, numRidMap, R);
            }

            basePkg.XmlParts[NumberingPartPath] = clonedNumDoc;
            basePkg.SetOverrideContentType(NumberingPartPath, NumberingContentType);
            MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, RelNumbering, "numbering.xml");
            return numIdMap;
        }

        PropagateRootNamespacesAndIgnorable(srcNumDoc.Root, baseNumDoc.Root);
        XElement baseRoot = baseNumDoc.Root;
        int maxPicBulletId = baseRoot.Elements(W + "numPicBullet")
            .Select(e => int.TryParse((string?)e.Attribute(W + "numPicBulletId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : -1)
            .DefaultIfEmpty(-1).Max();
        int maxAbstractId = baseRoot.Elements(W + "abstractNum")
            .Select(e => int.TryParse((string?)e.Attribute(W + "abstractNumId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0)
            .DefaultIfEmpty(0).Max();
        int maxNumId = baseRoot.Elements(W + "num")
            .Select(e => int.TryParse((string?)e.Attribute(W + "numId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0)
            .DefaultIfEmpty(0).Max();

        var picBulletIdMap = new Dictionary<int, int>();
        var abstractIdMap = new Dictionary<int, int>();
        XElement? firstBaseAbstractNum = baseRoot.Elements(W + "abstractNum").FirstOrDefault();
        XElement? firstBaseNum = baseRoot.Elements(W + "num").FirstOrDefault();
        XElement? macAtCleanup = baseRoot.Element(W + "numIdMacAtCleanup");

        foreach (XElement srcPic in srcNumDoc.Root.Elements(W + "numPicBullet"))
        {
            if (!int.TryParse((string?)srcPic.Attribute(W + "numPicBulletId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldPicId))
                continue;

            int newPicId = ++maxPicBulletId;
            picBulletIdMap[oldPicId] = newPicId;
            var clonedPic = new XElement(srcPic);
            clonedPic.SetAttributeValue(W + "numPicBulletId", newPicId.ToString(CultureInfo.InvariantCulture));
            if (numRidMap.Count > 0)
            {
                MergePackageHelpers.RemapRelAttributes(clonedPic, numRidMap, R);
            }

            foreach (XElement el in clonedPic.Descendants())
            {
                if (el.Name == Wp + "docPr" || el.Name.LocalName == "cNvPr")
                {
                    el.SetAttributeValue("id", (++state.MaxDocPrId).ToString(CultureInfo.InvariantCulture));
                }
            }

            if (firstBaseAbstractNum is not null) firstBaseAbstractNum.AddBeforeSelf(clonedPic);
            else if (firstBaseNum is not null) firstBaseNum.AddBeforeSelf(clonedPic);
            else if (macAtCleanup is not null) macAtCleanup.AddBeforeSelf(clonedPic);
            else baseRoot.Add(clonedPic);
        }

        foreach (XElement srcAbs in srcNumDoc.Root.Elements(W + "abstractNum"))
        {
            if (!int.TryParse((string?)srcAbs.Attribute(W + "abstractNumId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldAbsId))
                continue;

            int newAbsId = ++maxAbstractId;
            abstractIdMap[oldAbsId] = newAbsId;
            var clonedAbs = new XElement(srcAbs);
            clonedAbs.SetAttributeValue(W + "abstractNumId", newAbsId.ToString(CultureInfo.InvariantCulture));
            if (clonedAbs.Element(W + "nsid") is { } nsid)
            {
                uint deterministicNsid = ((uint)(docIdx & 0xFF) << 24) | ((uint)newAbsId & 0x00FFFFFFu);
                nsid.SetAttributeValue(W + "val", deterministicNsid.ToString("X8", CultureInfo.InvariantCulture));
            }

            if (picBulletIdMap.Count > 0)
            {
                foreach (XElement lvlPic in clonedAbs.Descendants(W + "lvlPicBulletId"))
                {
                    MergePackageHelpers.RemapIntAttribute(lvlPic, W + "val", picBulletIdMap);
                }
            }

            if (firstBaseNum is not null) firstBaseNum.AddBeforeSelf(clonedAbs);
            else if (macAtCleanup is not null) macAtCleanup.AddBeforeSelf(clonedAbs);
            else baseRoot.Add(clonedAbs);
        }

        foreach (XElement srcNum in srcNumDoc.Root.Elements(W + "num"))
        {
            if (!int.TryParse((string?)srcNum.Attribute(W + "numId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldNumId))
                continue;

            int newNumId = ++maxNumId;
            numIdMap[oldNumId] = newNumId;
            var clonedNum = new XElement(srcNum);
            clonedNum.SetAttributeValue(W + "numId", newNumId.ToString(CultureInfo.InvariantCulture));
            XElement? absRef = clonedNum.Element(W + "abstractNumId");
            if (absRef is not null) MergePackageHelpers.RemapIntAttribute(absRef, W + "val", abstractIdMap);

            if (picBulletIdMap.Count > 0)
            {
                foreach (XElement lvlPic in clonedNum.Descendants(W + "lvlPicBulletId"))
                {
                    MergePackageHelpers.RemapIntAttribute(lvlPic, W + "val", picBulletIdMap);
                }
            }

            if (macAtCleanup is not null) macAtCleanup.AddBeforeSelf(clonedNum);
            else baseRoot.Add(clonedNum);
        }

        return numIdMap;
    }

    private static Dictionary<int, int> MergeNotes(
        TemplatePackage srcPkg, TemplatePackage basePkg,
        string partPath, string itemLocalName, string contentType, string relType, string relTarget,
        int docIdx, MergeState state,
        Dictionary<string, string> styleIdMap, Dictionary<int, int> numIdMap,
        Dictionary<int, int> bookmarkIdMap, Dictionary<string, string> bookmarkNameMap,
        Dictionary<int, int> revisionIdMap, ref int maxNoteId)
    {
        var map = new Dictionary<int, int>();
        if (!srcPkg.XmlParts.TryGetValue(partPath, out XDocument? srcDoc) || srcDoc.Root is null) return map;

        List<XElement> srcItems = srcDoc.Root.Elements(W + itemLocalName)
            .Where(n => (string?)n.Attribute(W + "type") is not ("separator" or "continuationSeparator" or "continuationNotice") &&
                        int.TryParse((string?)n.Attribute(W + "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            .ToList();
        if (srcItems.Count == 0) return map;

        XDocument baseNotes = EnsureNotesPart(basePkg, partPath, itemLocalName + "s", itemLocalName, contentType, relType, relTarget);
        PropagateRootNamespacesAndIgnorable(srcDoc.Root, baseNotes.Root);
        Dictionary<string, string> noteRidMap = CopySimplePartRelationships(srcPkg, basePkg, partPath, partPath, docIdx, state);
        var emptyMap = new Dictionary<int, int>();

        foreach (XElement item in srcItems)
        {
            int oldId = int.Parse((string)item.Attribute(W + "id")!, NumberStyles.Integer, CultureInfo.InvariantCulture);
            int newId = ++maxNoteId;
            map[oldId] = newId;
            var cloned = new XElement(item);
            cloned.SetAttributeValue(W + "id", newId.ToString(CultureInfo.InvariantCulture));
            RemapClonedElement(
                cloned, noteRidMap, styleIdMap, numIdMap, emptyMap, emptyMap, emptyMap,
                bookmarkIdMap, bookmarkNameMap, revisionIdMap, state);
            baseNotes.Root!.Add(cloned);
        }

        return map;
    }

    private static Dictionary<int, int> MergeComments(
        TemplatePackage srcPkg, TemplatePackage basePkg, int docIdx, MergeState state,
        Dictionary<string, string> styleIdMap, Dictionary<int, int> numIdMap,
        Dictionary<int, int> bookmarkIdMap, Dictionary<string, string> bookmarkNameMap,
        Dictionary<int, int> revisionIdMap)
    {
        var map = new Dictionary<int, int>();
        string srcCommentsPath = ResolveDocumentRelPartPath(srcPkg, "/comments", CommentsPartPath);
        if (!srcPkg.XmlParts.TryGetValue(srcCommentsPath, out XDocument? srcDoc) || srcDoc.Root is null) return map;

        List<XElement> srcItems = srcDoc.Root.Elements(W + "comment").ToList();
        if (srcItems.Count == 0) return map;

        XDocument baseComments = EnsureCommentsPart(basePkg);
        PropagateRootNamespacesAndIgnorable(srcDoc.Root, baseComments.Root);
        Dictionary<string, string> commentRidMap = CopySimplePartRelationships(srcPkg, basePkg, srcCommentsPath, CommentsPartPath, docIdx, state);
        var emptyMap = new Dictionary<int, int>();
        var paraIdMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (XElement comment in srcItems)
        {
            if (!int.TryParse((string?)comment.Attribute(W + "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldId))
                continue;

            int newId = ++state.MaxCommentId;
            map[oldId] = newId;
            var cloned = new XElement(comment);
            cloned.SetAttributeValue(W + "id", newId.ToString(CultureInfo.InvariantCulture));
            RemapClonedElement(
                cloned, commentRidMap, styleIdMap, numIdMap, emptyMap, emptyMap, emptyMap,
                bookmarkIdMap, bookmarkNameMap, revisionIdMap, state, remapParaIds: false);
            RemapCommentParaIds(cloned, paraIdMap, state);
            baseComments.Root!.Add(cloned);
        }

        MergeModernCommentCompanionParts(srcPkg, basePkg, paraIdMap, state);
        return map;
    }

    private static void RemapCommentParaIds(
        XElement commentEl,
        Dictionary<string, string> paraIdMap,
        MergeState state)
    {
        foreach (XElement el in commentEl.DescendantsAndSelf())
        {
            XAttribute? paraIdAttr = FindLocalAttr(el, "paraId");
            if (paraIdAttr is null || string.IsNullOrWhiteSpace(paraIdAttr.Value)) continue;

            string oldParaId = paraIdAttr.Value;
            if (!paraIdMap.TryGetValue(oldParaId, out string? mapped))
            {
                mapped = state.UsedParaIds.Add(oldParaId) ? oldParaId : state.AllocateUniqueParaId();
                paraIdMap[oldParaId] = mapped;
            }

            paraIdAttr.Value = mapped;
        }
    }

    private static void MergeModernCommentCompanionParts(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        Dictionary<string, string> paraIdMap,
        MergeState state)
    {
        MergeCommentsExtended(srcPkg, basePkg, paraIdMap, state);
        Dictionary<string, string> durableIdMap = MergeCommentsIds(srcPkg, basePkg, paraIdMap, state);
        MergeCommentsExtensible(srcPkg, basePkg, durableIdMap, state);
    }

    private static void MergeCommentsExtended(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        Dictionary<string, string> paraIdMap,
        MergeState state)
    {
        string srcPath = ResolveDocumentRelPartPath(srcPkg, "/commentsExtended", CommentsExPartPath);
        if (!srcPkg.XmlParts.TryGetValue(srcPath, out XDocument? srcDoc) || srcDoc.Root is null) return;

        List<XElement> entries = srcDoc.Root.Elements().Where(e => e.Name.LocalName == "commentEx").ToList();
        if (entries.Count == 0) return;

        XDocument baseDoc = EnsureModernCommentPart(
            basePkg,
            ResolveDocumentRelPartPath(basePkg, "/commentsExtended", CommentsExPartPath),
            W15 + "commentsEx",
            "w15",
            W15.NamespaceName,
            WordExtendedParityXmlWriter.CommentsExtendedContentType,
            WordExtendedParityXmlWriter.RelCommentsExtended,
            "commentsExtended.xml");
        PropagateRootNamespacesAndIgnorable(srcDoc.Root, baseDoc.Root);

        foreach (XElement entry in entries)
        {
            var cloned = new XElement(entry);
            XAttribute? paraAttr = FindLocalAttr(cloned, "paraId");
            if (paraAttr is not null && !string.IsNullOrWhiteSpace(paraAttr.Value))
            {
                string oldPid = paraAttr.Value;
                if (!paraIdMap.TryGetValue(oldPid, out string? mapped))
                {
                    mapped = state.UsedParaIds.Add(oldPid) ? oldPid : state.AllocateUniqueParaId();
                    paraIdMap[oldPid] = mapped;
                }

                paraAttr.Value = mapped;
            }

            XAttribute? parentAttr = FindLocalAttr(cloned, "paraIdParent");
            if (parentAttr is not null && !string.IsNullOrWhiteSpace(parentAttr.Value) &&
                paraIdMap.TryGetValue(parentAttr.Value, out string? mappedParent))
            {
                parentAttr.Value = mappedParent;
            }

            baseDoc.Root!.Add(cloned);
        }
    }

    private static Dictionary<string, string> MergeCommentsIds(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        Dictionary<string, string> paraIdMap,
        MergeState state)
    {
        var durableIdMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string srcPath = ResolveDocumentRelPartPath(srcPkg, "/commentsIds", CommentsIdsPartPath);
        if (!srcPkg.XmlParts.TryGetValue(srcPath, out XDocument? srcDoc) || srcDoc.Root is null) return durableIdMap;

        List<XElement> entries = srcDoc.Root.Elements().Where(e => e.Name.LocalName == "commentId").ToList();
        if (entries.Count == 0) return durableIdMap;

        XDocument baseDoc = EnsureModernCommentPart(
            basePkg,
            ResolveDocumentRelPartPath(basePkg, "/commentsIds", CommentsIdsPartPath),
            W16Cid + "commentsIds",
            "w16cid",
            W16Cid.NamespaceName,
            WordExtendedParityXmlWriter.CommentsIdsContentType,
            WordExtendedParityXmlWriter.RelCommentsIds,
            "commentsIds.xml");
        PropagateRootNamespacesAndIgnorable(srcDoc.Root, baseDoc.Root);

        foreach (XElement entry in entries)
        {
            var cloned = new XElement(entry);
            XAttribute? paraAttr = FindLocalAttr(cloned, "paraId");
            if (paraAttr is not null && !string.IsNullOrWhiteSpace(paraAttr.Value) &&
                paraIdMap.TryGetValue(paraAttr.Value, out string? mappedPara))
            {
                paraAttr.Value = mappedPara;
            }

            XAttribute? durableAttr = FindLocalAttr(cloned, "durableId");
            if (durableAttr is not null && !string.IsNullOrWhiteSpace(durableAttr.Value))
            {
                string oldDur = durableAttr.Value;
                if (!durableIdMap.TryGetValue(oldDur, out string? mappedDur))
                {
                    mappedDur = state.UsedDurableIds.Add(oldDur) ? oldDur : state.AllocateUniqueDurableId();
                    durableIdMap[oldDur] = mappedDur;
                }

                durableAttr.Value = mappedDur;
            }

            baseDoc.Root!.Add(cloned);
        }

        return durableIdMap;
    }

    private static void MergeCommentsExtensible(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        Dictionary<string, string> durableIdMap,
        MergeState state)
    {
        string srcPath = ResolveDocumentRelPartPath(srcPkg, "/commentsExtensible", CommentsExtPartPath);
        if (!srcPkg.XmlParts.TryGetValue(srcPath, out XDocument? srcDoc) || srcDoc.Root is null) return;

        List<XElement> entries = srcDoc.Root.Elements().Where(e => e.Name.LocalName == "commentExtensible").ToList();
        if (entries.Count == 0) return;

        XDocument baseDoc = EnsureModernCommentPart(
            basePkg,
            ResolveDocumentRelPartPath(basePkg, "/commentsExtensible", CommentsExtPartPath),
            W16Cex + "commentsExtensible",
            "w16cex",
            W16Cex.NamespaceName,
            WordExtendedParityXmlWriter.CommentsExtensibleContentType,
            WordExtendedParityXmlWriter.RelCommentsExtensible,
            "commentsExtensible.xml");
        PropagateRootNamespacesAndIgnorable(srcDoc.Root, baseDoc.Root);

        foreach (XElement entry in entries)
        {
            var cloned = new XElement(entry);
            XAttribute? durableAttr = FindLocalAttr(cloned, "durableId");
            if (durableAttr is not null && !string.IsNullOrWhiteSpace(durableAttr.Value))
            {
                string oldDur = durableAttr.Value;
                if (!durableIdMap.TryGetValue(oldDur, out string? mappedDur))
                {
                    mappedDur = state.UsedDurableIds.Add(oldDur) ? oldDur : state.AllocateUniqueDurableId();
                    durableIdMap[oldDur] = mappedDur;
                }

                durableAttr.Value = mappedDur;
            }

            baseDoc.Root!.Add(cloned);
        }
    }

    private static void MergePeople(TemplatePackage srcPkg, TemplatePackage basePkg)
    {
        string srcPath = ResolveDocumentRelPartPath(srcPkg, "/people", PeoplePartPath);
        if (!srcPkg.XmlParts.TryGetValue(srcPath, out XDocument? srcDoc) || srcDoc.Root is null) return;

        List<XElement> srcPersons = srcDoc.Root.Elements().Where(e => e.Name.LocalName == "person").ToList();
        if (srcPersons.Count == 0) return;

        string basePath = ResolveDocumentRelPartPath(basePkg, "/people", PeoplePartPath);
        if (!basePkg.XmlParts.TryGetValue(basePath, out XDocument? baseDoc) || baseDoc.Root is null)
        {
            basePkg.XmlParts[PeoplePartPath] = new XDocument(srcDoc);
            basePkg.SetOverrideContentType(PeoplePartPath, WordExtendedParityXmlWriter.PeopleContentType);
            MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, WordExtendedParityXmlWriter.RelPeople, "people.xml");
            return;
        }

        PropagateRootNamespacesAndIgnorable(srcDoc.Root, baseDoc.Root);
        var existingByAuthor = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement existing in baseDoc.Root.Elements().Where(e => e.Name.LocalName == "person"))
        {
            string? author = ReadLocalAttr(existing, "author");
            if (!string.IsNullOrWhiteSpace(author))
            {
                existingByAuthor.TryAdd(author, existing);
            }
        }

        foreach (XElement srcPerson in srcPersons)
        {
            string? author = ReadLocalAttr(srcPerson, "author");
            if (string.IsNullOrWhiteSpace(author)) continue;

            if (!existingByAuthor.TryGetValue(author, out XElement? existing))
            {
                var cloned = new XElement(srcPerson);
                baseDoc.Root.Add(cloned);
                existingByAuthor[author] = cloned;
            }
            else if (existing.Elements().All(e => e.Name.LocalName != "presenceInfo") &&
                     srcPerson.Elements().FirstOrDefault(e => e.Name.LocalName == "presenceInfo") is { } srcPresence)
            {
                existing.Add(new XElement(srcPresence));
            }
        }
    }

    private static XDocument EnsureModernCommentPart(
        TemplatePackage basePkg,
        string partPath,
        XName rootName,
        string nsPrefix,
        string nsUri,
        string contentType,
        string relType,
        string relTarget)
    {
        if (basePkg.XmlParts.TryGetValue(partPath, out XDocument? existing) && existing.Root is not null)
        {
            return existing;
        }

        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(rootName, new XAttribute(XNamespace.Xmlns + nsPrefix, nsUri)));
        basePkg.XmlParts[partPath] = doc;
        basePkg.SetOverrideContentType(partPath, contentType);
        MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, relType, relTarget);
        return doc;
    }

    private static string ResolveDocumentRelPartPath(TemplatePackage pkg, string relTypeSuffix, string defaultPath)
    {
        string relsPath = TemplatePackage.BuildRelsPath(MainPartPath);
        if (pkg.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) && relsDoc.Root is not null)
        {
            string srcDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
            foreach (XElement rel in relsDoc.Root.Elements())
            {
                if (rel.Name.LocalName != "Relationship") continue;
                if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase)) continue;
                string? type = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (!string.IsNullOrEmpty(type) && !string.IsNullOrEmpty(target) &&
                    type.EndsWith(relTypeSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    return OoxmlPackageValidator.ResolveTargetPath(srcDir, target);
                }
            }
        }

        return defaultPath;
    }

    private static XAttribute? FindLocalAttr(XElement el, string localName)
    {
        foreach (XAttribute attr in el.Attributes())
        {
            if (attr.Name.LocalName == localName) return attr;
        }

        return null;
    }

    private static XDocument EnsureNotesPart(
        TemplatePackage basePkg, string partPath, string rootLocalName, string itemLocalName,
        string contentType, string relType, string relTarget)
    {
        if (basePkg.XmlParts.TryGetValue(partPath, out XDocument? existing) && existing.Root is not null) return existing;

        static XElement MakeSep(string itemName, string type, string id, string elemName) =>
            new(W + itemName, new XAttribute(W + "type", type), new XAttribute(W + "id", id),
                new XElement(W + "p",
                    new XElement(W + "pPr", new XElement(W + "spacing",
                        new XAttribute(W + "after", "0"), new XAttribute(W + "line", "240"), new XAttribute(W + "lineRule", "auto"))),
                    new XElement(W + "r", new XElement(W + elemName))));

        var doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(W + rootLocalName, new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName), new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
                MakeSep(itemLocalName, "separator", "-1", "separator"),
                MakeSep(itemLocalName, "continuationSeparator", "0", "continuationSeparator")));

        basePkg.XmlParts[partPath] = doc;
        basePkg.SetOverrideContentType(partPath, contentType);
        MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, relType, relTarget);
        return doc;
    }

    private static XDocument EnsureCommentsPart(TemplatePackage basePkg)
    {
        if (basePkg.XmlParts.TryGetValue(CommentsPartPath, out XDocument? existing) && existing.Root is not null) return existing;

        var doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(W + "comments", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName), new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName)));
        basePkg.XmlParts[CommentsPartPath] = doc;
        basePkg.SetOverrideContentType(CommentsPartPath, CommentsContentType);
        MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, RelComments, "comments.xml");
        return doc;
    }
}
