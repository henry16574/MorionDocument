using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace Morion.Document.Presentation;

/// <summary>
/// ECMA-376 and Office 2010–2021 PresentationML XML writers for enterprise parts:
/// <c>presProps.xml</c> (<c>p:showPr</c>), <c>handoutMaster1.xml</c>, <c>tableStyles.xml</c>,
/// <c>tags/tagN.xml</c>, legacy &amp; modern (<c>p188</c>) comments, <c>p14:sectionLst</c>,
/// <c>p:custShowLst</c>, <c>p:timing</c> animations, and audio/video media (<c>a:audioFile</c>/<c>a:videoFile</c>/<c>p14:media</c>).
/// </summary>
internal static class PresentationEnterpriseXmlWriter
{
    internal static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    internal static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    internal static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    internal static readonly XNamespace P14 = "http://schemas.microsoft.com/office/powerpoint/2010/main";
    internal static readonly XNamespace P159 = "http://schemas.microsoft.com/office/powerpoint/2015/09/main";
    internal static readonly XNamespace P188 = "http://schemas.microsoft.com/office/powerpoint/2018/8/main";
    internal static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    internal const string SectionListExtUri = "{521415D9-36F7-43E2-AB2F-B90AF26B5E84}";
    internal const string MediaExtUri = "{DAA4B4D4-6D71-4841-9C94-3DE7FCFB9230}";

    internal const string RelHandoutMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/handoutMaster";
    internal const string RelTags = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/tags";
    internal const string RelCommentAuthors = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/commentAuthors";
    internal const string RelComments = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/comments";
    internal const string RelModernAuthors = "http://schemas.microsoft.com/office/2018/10/relationships/authors";
    internal const string RelModernComments = "http://schemas.microsoft.com/office/2018/10/relationships/comments";
    internal const string RelAudio = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/audio";
    internal const string RelVideo = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/video";
    internal const string RelMedia = "http://schemas.microsoft.com/office/2007/relationships/media";
    internal const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";

    internal const string CtHandoutMaster = "application/vnd.openxmlformats-officedocument.presentationml.handoutMaster+xml";
    internal const string CtTags = "application/vnd.openxmlformats-officedocument.presentationml.tags+xml";
    internal const string CtCommentAuthors = "application/vnd.openxmlformats-officedocument.presentationml.commentAuthors+xml";
    internal const string CtComments = "application/vnd.openxmlformats-officedocument.presentationml.comments+xml";
    internal const string CtModernAuthors = "application/vnd.ms-powerpoint.authors+xml";
    internal const string CtModernComments = "application/vnd.ms-powerpoint.comments+xml";

    internal const string DefaultTableStyleMedium2Accent1 = "{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}";
    internal const string TableStyleLight1Accent1 = "{3B4B98B0-60AC-42C2-AFA5-B58CD77FA1E5}";
    internal const string TableStyleDark1Accent1 = "{793D81CF-94F2-401A-BA57-92F5A7B2D0C5}";

    // Minimal valid 1x1 transparent PNG used as poster frame for audio/video shapes when no custom poster is supplied.
    private static readonly byte[] MinimalPosterPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x60, 0x90, 0xC8, 0xF8,
        0x0F, 0x00, 0x02, 0x88, 0x01, 0x80, 0x71, 0x26,
        0x98, 0x4B, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45,
        0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82
    ];

    public static XDocument BuildPresPropsXml(PresentationShowPropertiesBuilder? showProps)
    {
        var root = new XElement(P + "presentationPr",
            new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName));

        if (showProps is not null)
        {
            var showPr = new XElement(P + "showPr");
            if (showProps.LoopContinuouslyValue) showPr.Add(new XAttribute("loop", "1"));
            if (showProps.ShowNarrationValue) showPr.Add(new XAttribute("showNarration", "1"));
            if (!showProps.ShowAnimationValue) showPr.Add(new XAttribute("showAnimation", "0"));
            if (!showProps.UseTimingsValue) showPr.Add(new XAttribute("useTimings", "0"));

            showPr.Add(showProps.ShowTypeValue switch
            {
                PresentationShowType.Browse => new XElement(P + "browse"),
                PresentationShowType.Kiosk => new XElement(P + "kiosk"),
                _ => new XElement(P + "present")
            });

            if (showProps.CustomShowIdValue.HasValue)
            {
                showPr.Add(new XElement(P + "custShow",
                    new XAttribute("id", showProps.CustomShowIdValue.Value.ToString(CultureInfo.InvariantCulture))));
            }
            else if (showProps.SlideRangeStart1Based.HasValue && showProps.SlideRangeEnd1Based.HasValue)
            {
                showPr.Add(new XElement(P + "sldRg",
                    new XAttribute("st", showProps.SlideRangeStart1Based.Value.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("end", showProps.SlideRangeEnd1Based.Value.ToString(CultureInfo.InvariantCulture))));
            }
            else
            {
                showPr.Add(new XElement(P + "sldAll"));
            }

            if (!string.IsNullOrEmpty(showProps.PenColorHexValue))
            {
                showPr.Add(new XElement(P + "penClr",
                    new XElement(A + "srgbClr", new XAttribute("val", showProps.PenColorHexValue))));
            }

            root.Add(showPr);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildHandoutMasterXml(PresentationHandoutMasterOptions options, PresentationHeaderFooterOptions? headerFooter = null)
    {
        XElement spTree = PresentationSupportXmlWriter.BuildEmptyShapeTree();
        uint id = 2;

        string? headerText = !string.IsNullOrWhiteSpace(options.HeaderText) ? options.HeaderText : headerFooter?.HeaderTextValue;
        string? footerText = !string.IsNullOrWhiteSpace(options.FooterText) ? options.FooterText : headerFooter?.FooterTextValue;

        if (!string.IsNullOrWhiteSpace(headerText))
        {
            spTree.Add(BuildHandoutPlaceholderShape(id++, "Header Placeholder", "hdr", "0", 0.5, 0.25, 3.0, 0.4, headerText!));
        }

        if (!string.IsNullOrWhiteSpace(footerText))
        {
            spTree.Add(BuildHandoutPlaceholderShape(id++, "Footer Placeholder", "ftr", "2", 0.5, 9.3, 3.0, 0.4, footerText!));
        }

        XElement hfEl = headerFooter is not null
            ? PresentationCompletenessXmlWriter.BuildHeaderFooterElement(headerFooter)
            : new XElement(P + "hf",
                new XAttribute("hdr", string.IsNullOrWhiteSpace(headerText) ? "0" : "1"),
                new XAttribute("ftr", string.IsNullOrWhiteSpace(footerText) ? "0" : "1"),
                new XAttribute("sldNum", "1"),
                new XAttribute("dt", "0"));

        var root = new XElement(P + "handoutMaster",
            new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
            new XElement(P + "cSld",
                new XElement(P + "bg",
                    new XElement(P + "bgRef",
                        new XAttribute("idx", "1001"),
                        new XElement(A + "schemeClr", new XAttribute("val", "bg1")))),
                spTree),
            PresentationSupportXmlWriter.BuildColorMap(),
            hfEl);

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildTableStylesXml()
    {
        var root = new XElement(A + "tblStyleLst",
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute("def", DefaultTableStyleMedium2Accent1),
            BuildTableStyleDefinition(
                DefaultTableStyleMedium2Accent1,
                "Medium Style 2 - Accent 1",
                headerFillScheme: "accent1",
                headerTextScheme: "lt1",
                bandFillScheme: "accent1",
                bandTint: 20000,
                bodyTextScheme: "dk1",
                borderScheme: "lt1"),
            BuildTableStyleDefinition(
                TableStyleLight1Accent1,
                "Light Style 1 - Accent 1",
                headerFillScheme: "lt2",
                headerTextScheme: "dk1",
                bandFillScheme: "lt2",
                bandTint: 50000,
                bodyTextScheme: "dk1",
                borderScheme: "accent1"),
            BuildTableStyleDefinition(
                TableStyleDark1Accent1,
                "Dark Style 1 - Accent 1",
                headerFillScheme: "dk1",
                headerTextScheme: "lt1",
                bandFillScheme: "dk2",
                bandTint: 40000,
                bodyTextScheme: "dk1",
                borderScheme: "lt1"));

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildTagListXml(IReadOnlyList<SlideTagModel> tags)
    {
        var root = new XElement(P + "tagLst",
            new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName));
        foreach (SlideTagModel tag in tags)
        {
            root.Add(new XElement(P + "tag",
                new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(tag.Name)),
                new XAttribute("val", OoxmlXmlSecurity.StripInvalidXmlChars(tag.Value))));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildLegacyCommentAuthorsXml(
        IReadOnlyList<(int Id, string Name, string Initials, int LastIdx, int ColorIdx)> authors)
    {
        var root = new XElement(P + "cmAuthorLst",
            new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName));
        foreach ((int id, string name, string initials, int lastIdx, int clrIdx) in authors)
        {
            root.Add(new XElement(P + "cmAuthor",
                new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(name)),
                new XAttribute("initials", OoxmlXmlSecurity.StripInvalidXmlChars(initials)),
                new XAttribute("lastIdx", lastIdx.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("clrIdx", clrIdx.ToString(CultureInfo.InvariantCulture))));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildLegacySlideCommentsXml(
        IReadOnlyList<(int AuthorId, int Index, SlideCommentModel Comment)> comments)
    {
        var root = new XElement(P + "cmLst",
            new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName));
        foreach ((int authorId, int idx, SlideCommentModel cm) in comments)
        {
            long posX = (long)Math.Round(cm.XInches * 576.0);
            long posY = (long)Math.Round(cm.YInches * 576.0);
            root.Add(new XElement(P + "cm",
                new XAttribute("authorId", authorId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("dt", cm.CreatedUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture)),
                new XAttribute("idx", idx.ToString(CultureInfo.InvariantCulture)),
                new XElement(P + "pos",
                    new XAttribute("x", posX.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("y", posY.ToString(CultureInfo.InvariantCulture))),
                new XElement(P + "text", OoxmlXmlSecurity.StripInvalidXmlChars(cm.Text))));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildModernAuthorsXml(
        IReadOnlyList<(string Id, string Name, string Initials, string UserId)> authors)
    {
        var root = new XElement(P188 + "authorLst",
            new XAttribute(XNamespace.Xmlns + "p188", P188.NamespaceName));
        foreach ((string id, string name, string initials, string userId) in authors)
        {
            root.Add(new XElement(P188 + "author",
                new XAttribute("id", id),
                new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(name)),
                new XAttribute("initials", OoxmlXmlSecurity.StripInvalidXmlChars(initials)),
                new XAttribute("userId", OoxmlXmlSecurity.StripInvalidXmlChars(userId)),
                new XAttribute("providerId", "None")));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static List<SlideModernCommentModel> DeduplicateModernCommentsForSlide(
        IReadOnlyList<SlideModernCommentModel> slideComments,
        int slideNum,
        HashSet<string> usedIds)
    {
        var resolvedIds = new string[slideComments.Count];
        var keptIdsOnSlide = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var remappedIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < slideComments.Count; i++)
        {
            string rawId = OoxmlXmlSecurity.StripInvalidXmlChars(slideComments[i].Id).Trim();
            if (!string.IsNullOrEmpty(rawId) && usedIds.Add(rawId))
            {
                resolvedIds[i] = rawId;
                keptIdsOnSlide.Add(rawId);
                continue;
            }

            string freshId;
            int attempt = 0;
            do
            {
                attempt++;
                freshId = DrawingMlEnumMaps.CreateDeterministicGuid(
                    $"modern-cm-s{slideNum}-{i}-{attempt}-{rawId}");
            }
            while (!usedIds.Add(freshId));

            resolvedIds[i] = freshId;
            if (!string.IsNullOrEmpty(rawId))
            {
                remappedIds.TryAdd(rawId, freshId);
            }
        }

        var result = new List<SlideModernCommentModel>(slideComments.Count);
        for (int i = 0; i < slideComments.Count; i++)
        {
            SlideModernCommentModel cm = slideComments[i];
            string finalId = resolvedIds[i];
            string? sanitizedParent = cm.ParentCommentId is null
                ? null
                : OoxmlXmlSecurity.StripInvalidXmlChars(cm.ParentCommentId).Trim();
            string? finalParent = string.IsNullOrEmpty(sanitizedParent) ? null : sanitizedParent;
            if (!string.IsNullOrEmpty(finalParent) &&
                !keptIdsOnSlide.Contains(finalParent) &&
                remappedIds.TryGetValue(finalParent, out string? mappedParent))
            {
                finalParent = mappedParent;
            }

            result.Add(string.Equals(finalId, cm.Id, StringComparison.Ordinal) &&
                       string.Equals(finalParent, cm.ParentCommentId, StringComparison.Ordinal)
                ? cm
                : cm with { Id = finalId, ParentCommentId = finalParent });
        }

        return result;
    }

    public static XDocument BuildModernSlideCommentsXml(
        IReadOnlyList<(string AuthorGuid, SlideModernCommentModel Comment)> comments)
    {
        var root = new XElement(P188 + "cmLst",
            new XAttribute(XNamespace.Xmlns + "p188", P188.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName));

        var repliesByParent = new Dictionary<string, List<(string AuthorGuid, SlideModernCommentModel Comment)>>(StringComparer.OrdinalIgnoreCase);
        var topLevel = new List<(string AuthorGuid, SlideModernCommentModel Comment)>();

        foreach (var item in comments)
        {
            string? parentId = item.Comment.ParentCommentId;
            if (string.IsNullOrEmpty(parentId) ||
                string.Equals(parentId, item.Comment.Id, StringComparison.OrdinalIgnoreCase))
            {
                topLevel.Add(item);
            }
            else
            {
                if (!repliesByParent.TryGetValue(parentId, out var list))
                {
                    list = new List<(string, SlideModernCommentModel)>();
                    repliesByParent[parentId] = list;
                }

                list.Add(item);
            }
        }

        var emittedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in topLevel)
        {
            EmitModernTopLevelComment(root, entry, repliesByParent, emittedIds);
        }

        // Promote remaining unconsumed replies (orphans / reply-to-reply / cycles) to top-level,
        // starting with orphan roots whose parent is not another unemitted reply so chains stay grouped.
        if (repliesByParent.Count > 0)
        {
            var pending = new List<(string AuthorGuid, SlideModernCommentModel Comment)>();
            var pendingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in repliesByParent)
            {
                foreach (var item in kvp.Value)
                {
                    if (!emittedIds.Contains(item.Comment.Id))
                    {
                        pending.Add(item);
                        pendingIds.Add(item.Comment.Id);
                    }
                }
            }

            foreach (var item in pending)
            {
                if (string.IsNullOrEmpty(item.Comment.ParentCommentId) ||
                    !pendingIds.Contains(item.Comment.ParentCommentId))
                {
                    EmitModernTopLevelComment(root, item, repliesByParent, emittedIds);
                }
            }

            foreach (var item in pending)
            {
                EmitModernTopLevelComment(root, item, repliesByParent, emittedIds);
            }
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static void EmitModernTopLevelComment(
        XElement root,
        (string AuthorGuid, SlideModernCommentModel Comment) entry,
        Dictionary<string, List<(string AuthorGuid, SlideModernCommentModel Comment)>> repliesByParent,
        HashSet<string> emittedIds)
    {
        (string authorGuid, SlideModernCommentModel cm) = entry;
        if (!emittedIds.Add(cm.Id))
        {
            return;
        }

        long posX = OoxmlUnits.InchesToEmu(cm.XInches);
        long posY = OoxmlUnits.InchesToEmu(cm.YInches);
        var cmEl = new XElement(P188 + "cm",
            new XAttribute("id", OoxmlXmlSecurity.StripInvalidXmlChars(cm.Id)),
            new XAttribute("authorId", authorGuid),
            new XAttribute("status", cm.Status),
            new XAttribute("created", cm.CreatedUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)),
            new XElement(P188 + "unknownAnchor"),
            new XElement(P188 + "pos",
                new XAttribute("x", posX.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("y", posY.ToString(CultureInfo.InvariantCulture))));

        if (repliesByParent.Remove(cm.Id, out var replies) && replies.Count > 0)
        {
            XElement? replyLst = null;
            foreach ((string rAuthorGuid, SlideModernCommentModel reply) in replies)
            {
                if (!emittedIds.Add(reply.Id))
                {
                    continue;
                }

                replyLst ??= new XElement(P188 + "replyLst");
                replyLst.Add(new XElement(P188 + "reply",
                    new XAttribute("id", OoxmlXmlSecurity.StripInvalidXmlChars(reply.Id)),
                    new XAttribute("authorId", rAuthorGuid),
                    new XAttribute("status", reply.Status),
                    new XAttribute("created", reply.CreatedUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)),
                    BuildModernCommentTxBody(reply.Text)));
            }

            if (replyLst is not null)
            {
                cmEl.Add(replyLst);
            }
        }

        cmEl.Add(BuildModernCommentTxBody(cm.Text));
        root.Add(cmEl);
    }

    public static XElement BuildTimingElement(IReadOnlyList<(uint ShapeId, SlideAnimationModel Model)> animations)
    {
        uint nextTnId = 3;
        var mainSeqChildren = new XElement(P + "childTnLst");
        Dictionary<uint, List<(uint ShapeId, SlideAnimationModel Model)>>? interactiveGroups = null;

        for (int i = 0; i < animations.Count; i++)
        {
            (uint targetSpid, SlideAnimationModel anim) = animations[i];
            if (anim.InteractiveTriggerShapeId is uint triggerSpid)
            {
                interactiveGroups ??= new Dictionary<uint, List<(uint, SlideAnimationModel)>>();
                if (!interactiveGroups.TryGetValue(triggerSpid, out var list))
                {
                    list = [];
                    interactiveGroups[triggerSpid] = list;
                }

                list.Add((targetSpid, anim));
                continue;
            }

            mainSeqChildren.Add(BuildAnimationParNode(ref nextTnId, targetSpid, anim, isInteractive: false));
        }

        var mainSeqCTn = new XElement(P + "cTn",
            new XAttribute("id", "2"),
            new XAttribute("dur", "indefinite"),
            new XAttribute("nodeType", "mainSeq"));
        if (mainSeqChildren.HasElements)
        {
            mainSeqCTn.Add(mainSeqChildren);
        }

        var tmRootChildren = new XElement(P + "childTnLst",
            new XElement(P + "seq",
                new XAttribute("concurrent", "1"),
                new XAttribute("nextAc", "seek"),
                mainSeqCTn,
                new XElement(P + "prevCondLst",
                    new XElement(P + "cond",
                        new XAttribute("evt", "onPrev"),
                        new XAttribute("delay", "0"),
                        new XElement(P + "tgtEl", new XElement(P + "sldTgt")))),
                new XElement(P + "nextCondLst",
                    new XElement(P + "cond",
                        new XAttribute("evt", "onNext"),
                        new XAttribute("delay", "0"),
                        new XElement(P + "tgtEl", new XElement(P + "sldTgt"))))));

        if (interactiveGroups is not null)
        {
            foreach (KeyValuePair<uint, List<(uint ShapeId, SlideAnimationModel Model)>> kvp in interactiveGroups)
            {
                uint seqTnId = nextTnId++;
                var interactiveChildren = new XElement(P + "childTnLst");
                foreach ((uint targetSpid, SlideAnimationModel anim) in kvp.Value)
                {
                    interactiveChildren.Add(BuildAnimationParNode(ref nextTnId, targetSpid, anim, isInteractive: true));
                }

                tmRootChildren.Add(new XElement(P + "seq",
                    new XAttribute("concurrent", "1"),
                    new XAttribute("nextAc", "seek"),
                    new XElement(P + "cTn",
                        new XAttribute("id", seqTnId.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("dur", "indefinite"),
                        new XAttribute("nodeType", "interactiveSeq"),
                        new XElement(P + "stCondLst",
                            new XElement(P + "cond",
                                new XAttribute("evt", "onClick"),
                                new XAttribute("delay", "0"),
                                new XElement(P + "tgtEl",
                                    new XElement(P + "spTgt", new XAttribute("spid", kvp.Key.ToString(CultureInfo.InvariantCulture)))))),
                        interactiveChildren)));
            }
        }

        return new XElement(P + "timing",
            new XElement(P + "tnLst",
                new XElement(P + "par",
                    new XElement(P + "cTn",
                        new XAttribute("id", "1"),
                        new XAttribute("dur", "indefinite"),
                        new XAttribute("restart", "never"),
                        new XAttribute("nodeType", "tmRoot"),
                        tmRootChildren))));
    }

    private static XElement BuildAnimationParNode(ref uint nextTnId, uint targetSpid, SlideAnimationModel anim, bool isInteractive)
    {
        bool isMotion = !string.IsNullOrWhiteSpace(anim.MotionPath);
        (string presetClass, int presetId, int presetSubtype, string filter, string transDir, bool isEntrance, bool isExit) = isMotion
            ? ("path", 0, 0, string.Empty, "none", false, false)
            : ResolveAnimationMetadata(anim.Effect);

        string nodeType = anim.Trigger switch
        {
            SlideAnimationTrigger.WithPrevious => "withEffect",
            SlideAnimationTrigger.AfterPrevious => "afterEffect",
            _ => "clickEffect"
        };
        string startDelay = anim.DelayMs.ToString(CultureInfo.InvariantCulture);
        string durStr = anim.DurationMs.ToString(CultureInfo.InvariantCulture);
        string spidStr = targetSpid.ToString(CultureInfo.InvariantCulture);
        string fillAttr = anim.Rewind ? "remove" : "hold";

        var effectChildList = new XElement(P + "childTnLst");
        bool appliedRepeatToInner = false;
        if (isMotion)
        {
            uint motionId = nextTnId++;
            var motionCTn = new XElement(P + "cTn",
                new XAttribute("id", motionId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("dur", durStr),
                new XAttribute("fill", fillAttr));
            ApplyRepeatAndReverseAttributes(motionCTn, anim);
            appliedRepeatToInner = true;
            effectChildList.Add(new XElement(P + "animMotion",
                new XAttribute("origin", "layout"),
                new XAttribute("path", anim.MotionPath!),
                new XAttribute("pathEditMode", "relative"),
                new XElement(P + "cBhvr",
                    motionCTn,
                    new XElement(P + "tgtEl", new XElement(P + "spTgt", new XAttribute("spid", spidStr))))));
        }
        else
        {
            if (isEntrance)
            {
                effectChildList.Add(BuildVisibilitySet(ref nextTnId, spidStr, "visible", "0"));
            }

            if (!string.IsNullOrEmpty(filter))
            {
                uint animId = nextTnId++;
                var effCTn = new XElement(P + "cTn",
                    new XAttribute("id", animId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("dur", durStr),
                    new XAttribute("fill", fillAttr));
                ApplyRepeatAndReverseAttributes(effCTn, anim);
                appliedRepeatToInner = true;
                effectChildList.Add(new XElement(P + "animEffect",
                    new XAttribute("transition", transDir),
                    new XAttribute("filter", filter),
                    new XElement(P + "cBhvr",
                        effCTn,
                        new XElement(P + "tgtEl",
                            new XElement(P + "spTgt", new XAttribute("spid", spidStr))))));
            }
            else if (!isEntrance && !isExit)
            {
                uint animId = nextTnId++;
                var effCTn = new XElement(P + "cTn",
                    new XAttribute("id", animId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("dur", durStr),
                    new XAttribute("fill", fillAttr));
                ApplyRepeatAndReverseAttributes(effCTn, anim);
                appliedRepeatToInner = true;
                if (anim.Effect == SlideAnimationEffect.Spin)
                {
                    effectChildList.Add(new XElement(P + "animRot",
                        new XAttribute("by", "21600000"),
                        new XElement(P + "cBhvr",
                            effCTn,
                            new XElement(P + "tgtEl",
                                new XElement(P + "spTgt", new XAttribute("spid", spidStr))))));
                }
                else
                {
                    effectChildList.Add(new XElement(P + "animScale",
                        new XElement(P + "cBhvr",
                            effCTn,
                            new XElement(P + "tgtEl",
                                new XElement(P + "spTgt", new XAttribute("spid", spidStr)))),
                        new XElement(P + "by", new XAttribute("x", "125000"), new XAttribute("y", "125000"))));
                }
            }

            if (isExit)
            {
                effectChildList.Add(BuildVisibilitySet(ref nextTnId, spidStr, "hidden", string.IsNullOrEmpty(filter) ? "0" : durStr));
            }
        }

        uint outerParId = nextTnId++;
        uint innerParId = nextTnId++;
        uint effectParId = nextTnId++;
        string outerDelay = (!isInteractive && anim.Trigger == SlideAnimationTrigger.OnClick) ? "indefinite" : "0";

        var effectCTn = new XElement(P + "cTn",
            new XAttribute("id", effectParId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("presetID", presetId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("presetClass", presetClass),
            new XAttribute("presetSubtype", presetSubtype.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("fill", fillAttr),
            new XAttribute("nodeType", nodeType));
        if (!appliedRepeatToInner)
        {
            ApplyRepeatAndReverseAttributes(effectCTn, anim);
        }
        effectCTn.Add(
            new XElement(P + "stCondLst", new XElement(P + "cond", new XAttribute("delay", startDelay))),
            effectChildList);

        return new XElement(P + "par",
            new XElement(P + "cTn",
                new XAttribute("id", outerParId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("fill", fillAttr),
                new XElement(P + "stCondLst", new XElement(P + "cond", new XAttribute("delay", outerDelay))),
                new XElement(P + "childTnLst",
                    new XElement(P + "par",
                        new XElement(P + "cTn",
                            new XAttribute("id", innerParId.ToString(CultureInfo.InvariantCulture)),
                            new XAttribute("fill", fillAttr),
                            new XElement(P + "stCondLst", new XElement(P + "cond", new XAttribute("delay", "0"))),
                            new XElement(P + "childTnLst",
                                new XElement(P + "par", effectCTn)))))));
    }

    private static void ApplyRepeatAndReverseAttributes(XElement cTn, SlideAnimationModel anim)
    {
        if (!string.IsNullOrEmpty(anim.RepeatCount))
        {
            cTn.Add(new XAttribute("repeatCount", anim.RepeatCount));
        }

        if (anim.AutoReverse)
        {
            cTn.Add(new XAttribute("autoRev", "1"));
        }
    }

    public static XElement BuildMediaPictureElement(
        SlideMediaModel model,
        uint shapeId,
        OpcPackageWriter pkg,
        string slidePart,
        ref int mediaCounter)
    {
        mediaCounter++;
        string ext = Path.GetExtension(model.FileName).TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(ext))
        {
            ext = model.IsVideo ? "mp4" : "mp3";
        }

        string mediaCt = ResolveMediaContentType(ext, model.IsVideo);
        string mediaPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/media{mediaCounter}.{ext}");
        pkg.AddBinaryPart(mediaPath, model.MediaBytes, ext, mediaCt);
        string mediaRelTarget = string.Create(CultureInfo.InvariantCulture, $"../media/media{mediaCounter}.{ext}");
        string avRelId = pkg.AddRelationship(slidePart, model.IsVideo ? RelVideo : RelAudio, mediaRelTarget);
        string p14MediaRelId = pkg.AddRelationship(slidePart, RelMedia, mediaRelTarget);

        byte[] posterBytes = model.PosterImageBytes ?? MinimalPosterPng;
        OoxmlImageInfo posterInfo = OoxmlImageHelper.Inspect(posterBytes);
        (string posterRelId, string? posterSvgRelId) = PresentationVisualsWriter.RegisterSlideImage(
            pkg, slidePart, posterBytes, posterInfo, ref mediaCounter);
        var posterBlip = new XElement(A + "blip", new XAttribute(R + "embed", posterRelId));
        Media.DrawingMlBlipHelper.AppendSvgBlipExtension(posterBlip, posterSvgRelId);

        long x = OoxmlUnits.InchesToEmu(model.XInches);
        long y = OoxmlUnits.InchesToEmu(model.YInches);
        long cx = Math.Max(91440L, OoxmlUnits.InchesToEmu(model.WInches));
        long cy = Math.Max(91440L, OoxmlUnits.InchesToEmu(model.HInches));
        string idStr = shapeId.ToString(CultureInfo.InvariantCulture);

        XElement avFileEl = model.IsVideo
            ? new XElement(A + "videoFile", new XAttribute(R + "link", avRelId))
            : new XElement(A + "audioFile", new XAttribute(R + "link", avRelId));

        return new XElement(P + "pic",
            new XElement(P + "nvPicPr",
                new XElement(P + "cNvPr",
                    new XAttribute("id", idStr),
                    new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(model.FileName))),
                new XElement(P + "cNvPicPr", new XElement(A + "picLocks", new XAttribute("noChangeAspect", "1"))),
                new XElement(P + "nvPr",
                    avFileEl,
                    new XElement(P + "extLst",
                        new XElement(P + "ext",
                            new XAttribute("uri", MediaExtUri),
                            new XElement(P14 + "media",
                                new XAttribute(XNamespace.Xmlns + "p14", P14.NamespaceName),
                                new XAttribute(R + "embed", p14MediaRelId)))))),
            new XElement(P + "blipFill",
                posterBlip,
                new XElement(A + "stretch", new XElement(A + "fillRect"))),
            new XElement(P + "spPr",
                new XElement(A + "xfrm",
                    new XElement(A + "off", new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)), new XAttribute("y", y.ToString(CultureInfo.InvariantCulture))),
                    new XElement(A + "ext", new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)), new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture)))),
                new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst"))));
    }

    public static XElement BuildSectionsExtension(
        IReadOnlyList<PresentationSectionModel> sections,
        ReadOnlySpan<(uint SlideId, string RelId)> slideIds)
    {
        var sectionLst = new XElement(P14 + "sectionLst",
            new XAttribute(XNamespace.Xmlns + "p14", P14.NamespaceName));

        for (int i = 0; i < sections.Count; i++)
        {
            PresentationSectionModel sec = sections[i];
            var secSldIdLst = new XElement(P14 + "sldIdLst");
            foreach (int slideNum1Based in sec.SlideNumbers1Based)
            {
                if (slideNum1Based >= 1 && slideNum1Based <= slideIds.Length)
                {
                    secSldIdLst.Add(new XElement(P14 + "sldId",
                        new XAttribute("id", slideIds[slideNum1Based - 1].SlideId.ToString(CultureInfo.InvariantCulture))));
                }
            }

            sectionLst.Add(new XElement(P14 + "section",
                new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(sec.Name)),
                new XAttribute("id", DrawingMlEnumMaps.CreateDeterministicGuid($"sec-{i}-{sec.Name}")),
                secSldIdLst));
        }

        return new XElement(P + "extLst",
            new XElement(P + "ext",
                new XAttribute("uri", SectionListExtUri),
                sectionLst));
    }

    public static XElement BuildCustomShowListElement(
        IReadOnlyList<PresentationCustomShowModel> customShows,
        ReadOnlySpan<(uint SlideId, string RelId)> slideIds)
    {
        var list = new XElement(P + "custShowLst");
        foreach (PresentationCustomShowModel show in customShows)
        {
            var sldLst = new XElement(P + "sldLst");
            foreach (int slideNum1Based in show.SlideNumbers1Based)
            {
                if (slideNum1Based >= 1 && slideNum1Based <= slideIds.Length)
                {
                    sldLst.Add(new XElement(P + "sld", new XAttribute(R + "id", slideIds[slideNum1Based - 1].RelId)));
                }
            }

            list.Add(new XElement(P + "custShow",
                new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(show.Name)),
                new XAttribute("id", show.Id.ToString(CultureInfo.InvariantCulture)),
                sldLst));
        }

        return list;
    }

    private static XElement BuildModernCommentTxBody(string text)
    {
        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(text);
        string lang = PresentationTypographyHelper.ResolveLanguageTag(clean);
        return new XElement(P188 + "txBody",
            new XElement(A + "bodyPr"),
            new XElement(A + "lstStyle"),
            new XElement(A + "p",
                new XElement(A + "r",
                    new XElement(A + "rPr", new XAttribute("lang", lang)),
                    PresentationElementsWriter.BuildTextElement(clean)),
                new XElement(A + "endParaRPr", new XAttribute("lang", lang))));
    }

    private static XElement BuildVisibilitySet(ref uint nextTnId, string spidStr, string visibilityValue, string delay)
    {
        uint id = nextTnId++;
        return new XElement(P + "set",
            new XElement(P + "cBhvr",
                new XElement(P + "cTn",
                    new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("dur", "1"),
                    new XAttribute("fill", "hold"),
                    new XElement(P + "stCondLst", new XElement(P + "cond", new XAttribute("delay", delay)))),
                new XElement(P + "tgtEl", new XElement(P + "spTgt", new XAttribute("spid", spidStr))),
                new XElement(P + "attrNameLst", new XElement(P + "attrName", "style.visibility"))),
            new XElement(P + "to", new XElement(P + "strVal", new XAttribute("val", visibilityValue))));
    }

    private static (string PresetClass, int PresetId, int PresetSubtype, string Filter, string TransitionDir, bool IsEntrance, bool IsExit)
        ResolveAnimationMetadata(SlideAnimationEffect effect) => effect switch
    {
        SlideAnimationEffect.Appear => ("entr", 1, 0, string.Empty, "in", true, false),
        SlideAnimationEffect.Fade => ("entr", 10, 0, "fade", "in", true, false),
        SlideAnimationEffect.FlyIn => ("entr", 2, 4, "slide(fromBottom)", "in", true, false),
        SlideAnimationEffect.Wipe => ("entr", 22, 4, "wipe(down)", "in", true, false),
        SlideAnimationEffect.Zoom => ("entr", 53, 16, "box(out)", "in", true, false),
        SlideAnimationEffect.Pulse => ("emph", 26, 0, "fade", "none", false, false),
        SlideAnimationEffect.Spin => ("emph", 8, 0, string.Empty, "none", false, false),
        SlideAnimationEffect.GrowShrink => ("emph", 6, 0, string.Empty, "none", false, false),
        SlideAnimationEffect.Disappear => ("exit", 1, 0, string.Empty, "out", false, true),
        SlideAnimationEffect.FadeOut => ("exit", 10, 0, "fade", "out", false, true),
        SlideAnimationEffect.FlyOut => ("exit", 2, 4, "slide(fromBottom)", "out", false, true),
        _ => ("entr", 10, 0, "fade", "in", true, false)
    };

    private static string ResolveMediaContentType(string ext, bool isVideo) => ext switch
    {
        "mp3" => "audio/mpeg",
        "wav" => "audio/wav",
        "m4a" => "audio/mp4",
        "ogg" => "audio/ogg",
        "wma" => "audio/x-ms-wma",
        "mp4" => "video/mp4",
        "webm" => "video/webm",
        "wmv" => "video/x-ms-wmv",
        "mov" => "video/quicktime",
        "avi" => "video/x-msvideo",
        _ => isVideo ? "video/mp4" : "audio/mpeg"
    };

    private static XElement BuildHandoutPlaceholderShape(
        uint id, string name, string phType, string idx, double xIn, double yIn, double wIn, double hIn, string text)
    {
        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(text);
        return new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr", new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)), new XAttribute("name", name)),
                new XElement(P + "cNvSpPr", new XElement(A + "spLocks", new XAttribute("noGrp", "1"))),
                new XElement(P + "nvPr", new XElement(P + "ph", new XAttribute("type", phType), new XAttribute("idx", idx)))),
            new XElement(P + "spPr",
                new XElement(A + "xfrm",
                    new XElement(A + "off",
                        new XAttribute("x", OoxmlUnits.InchesToEmu(xIn).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("y", OoxmlUnits.InchesToEmu(yIn).ToString(CultureInfo.InvariantCulture))),
                    new XElement(A + "ext",
                        new XAttribute("cx", OoxmlUnits.InchesToEmu(wIn).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("cy", OoxmlUnits.InchesToEmu(hIn).ToString(CultureInfo.InvariantCulture)))),
                new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst"))),
            new XElement(P + "txBody",
                new XElement(A + "bodyPr"),
                new XElement(A + "lstStyle"),
                new XElement(A + "p",
                    new XElement(A + "r",
                        new XElement(A + "rPr", new XAttribute("lang", "en-US"), new XAttribute("sz", "1200")),
                        PresentationElementsWriter.BuildTextElement(clean)),
                    new XElement(A + "endParaRPr", new XAttribute("lang", "en-US"), new XAttribute("sz", "1200")))));
    }

    private static XElement BuildTableStyleDefinition(
        string styleId,
        string styleName,
        string headerFillScheme,
        string headerTextScheme,
        string bandFillScheme,
        int bandTint,
        string bodyTextScheme,
        string borderScheme)
    {
        return new XElement(A + "tblStyle",
            new XAttribute("styleId", styleId),
            new XAttribute("styleName", styleName),
            new XElement(A + "wholeTbl",
                new XElement(A + "tcTxStyle",
                    new XElement(A + "fontRef", new XAttribute("idx", "minor"), new XElement(A + "schemeClr", new XAttribute("val", bodyTextScheme))),
                    new XElement(A + "schemeClr", new XAttribute("val", bodyTextScheme))),
                new XElement(A + "tcStyle",
                    new XElement(A + "tcBdr",
                        BuildStyleBorderEdge("left", borderScheme),
                        BuildStyleBorderEdge("right", borderScheme),
                        BuildStyleBorderEdge("top", borderScheme),
                        BuildStyleBorderEdge("bottom", borderScheme),
                        BuildStyleBorderEdge("insideH", borderScheme),
                        BuildStyleBorderEdge("insideV", borderScheme)),
                    new XElement(A + "fill",
                        new XElement(A + "solidFill",
                            new XElement(A + "schemeClr",
                                new XAttribute("val", bandFillScheme),
                                new XElement(A + "tint", new XAttribute("val", "10000"))))))),
            new XElement(A + "band1H",
                new XElement(A + "tcStyle",
                    new XElement(A + "fill",
                        new XElement(A + "solidFill",
                            new XElement(A + "schemeClr",
                                new XAttribute("val", bandFillScheme),
                                new XElement(A + "tint", new XAttribute("val", bandTint.ToString(CultureInfo.InvariantCulture)))))))),
            new XElement(A + "lastRow",
                new XElement(A + "tcTxStyle",
                    new XAttribute("b", "on"),
                    new XElement(A + "schemeClr", new XAttribute("val", bodyTextScheme))),
                new XElement(A + "tcStyle",
                    new XElement(A + "tcBdr",
                        BuildStyleBorderEdge("top", headerFillScheme, widthEmu: "25400")))),
            new XElement(A + "firstRow",
                new XElement(A + "tcTxStyle",
                    new XAttribute("b", "on"),
                    new XElement(A + "schemeClr", new XAttribute("val", headerTextScheme))),
                new XElement(A + "tcStyle",
                    new XElement(A + "tcBdr",
                        BuildStyleBorderEdge("bottom", borderScheme, widthEmu: "25400")),
                    new XElement(A + "fill",
                        new XElement(A + "solidFill",
                            new XElement(A + "schemeClr", new XAttribute("val", headerFillScheme)))))));
    }

    private static XElement BuildStyleBorderEdge(string edgeLocalName, string schemeVal, string widthEmu = "12700") =>
        new(A + edgeLocalName,
            new XElement(A + "ln",
                new XAttribute("w", widthEmu),
                new XAttribute("cap", "flat"),
                new XAttribute("cmpd", "sng"),
                new XAttribute("algn", "ctr"),
                new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", schemeVal))),
                new XElement(A + "prstDash", new XAttribute("val", "solid"))));
}
