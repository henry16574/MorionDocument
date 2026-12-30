using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Core;
using Morion.Document.Equations;
using Morion.Document.Media;

namespace Morion.Document.Presentation;

internal static class PresentationXmlWriter
{
    private static readonly XNamespace P = PresentationSupportXmlWriter.P;
    private static readonly XNamespace A = PresentationSupportXmlWriter.A;
    private static readonly XNamespace R = PresentationSupportXmlWriter.R;

    private const string RelOfficeDoc = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    private const string RelCoreProps = "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties";
    private const string RelExtProps = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties";
    private const string RelSlideMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster";
    private const string RelSlideLayout = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout";
    private const string RelTheme = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";
    private const string RelSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide";
    private const string RelNotesMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesMaster";
    private const string RelNotesSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesSlide";
    private const string RelPresProps = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/presProps";
    private const string RelViewProps = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/viewProps";
    private const string RelTableStyles = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/tableStyles";
    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";

    private static readonly (string PartPath, string SlashPartUri, string RelsPath, string PresRelTarget)[] CachedSlidePaths =
        BuildCachedSlidePaths();

    private static (string PartPath, string SlashPartUri, string RelsPath, string PresRelTarget)[] BuildCachedSlidePaths()
    {
        var arr = new (string, string, string, string)[65];
        for (int i = 1; i < arr.Length; i++)
        {
            string num = i.ToString(CultureInfo.InvariantCulture);
            arr[i] = (
                $"ppt/slides/slide{num}.xml",
                $"/ppt/slides/slide{num}.xml",
                $"ppt/slides/_rels/slide{num}.xml.rels",
                $"slides/slide{num}.xml");
        }

        return arr;
    }

    public static byte[] BuildPackage(PresentationBuilder pres) =>
        BuildPackage(pres, "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml");

    public static byte[] BuildPackage(PresentationBuilder pres, string mainContentType)
    {
        int slideCount = pres.Slides.Count;
        var pkg = new OpcPackageWriter(pres.Metadata.ModifiedUtcValue);
        var arena = new PooledUtf8XmlWriter(Math.Max(16384, (slideCount + 2) * 3072));
        try
        {
            if (pres.Metadata.IsDefault)
            {
                pkg.AddTrustedUtf8XmlPart("docProps/core.xml", DocumentMetadata.DefaultCorePropertiesUtf8,
                    "/docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml");
            }
            else
            {
                arena.BeginPart();
                pres.Metadata.WriteCorePropertiesUtf8(ref arena);
                pkg.AddTrustedUtf8XmlPart("docProps/core.xml", arena.EndPart(),
                    "/docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml");
            }

            if (pres.Metadata.HasExtendedAppProperties)
            {
                pkg.AddXmlPart(
                    OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath,
                    OoxmlCustomPropertiesCodec.WriteExtendedPropertiesXml(pres.Metadata, slideCount),
                    OoxmlCustomPropertiesCodec.ExtendedPropertiesContentType);
            }
            else
            {
                arena.BeginPart();
                DocumentMetadataOoxmlCodec.WritePresentationAppPropertiesUtf8(ref arena, slideCount);
                pkg.AddTrustedUtf8XmlPart("docProps/app.xml", arena.EndPart(),
                    "/docProps/app.xml", "application/vnd.openxmlformats-officedocument.extended-properties+xml");
            }

            pkg.AddTrustedRelationship("_rels/.rels", RelOfficeDoc, "ppt/presentation.xml");
            pkg.AddTrustedRelationship("_rels/.rels", RelCoreProps, "docProps/core.xml");
            pkg.AddTrustedRelationship("_rels/.rels", RelExtProps, "docProps/app.xml");

            if (pres.Metadata.CustomProperties.Count > 0)
            {
                pkg.AddXmlPart(
                    OoxmlCustomPropertiesCodec.CustomPropertiesPartPath,
                    OoxmlCustomPropertiesCodec.WriteCustomPropertiesXml(pres.Metadata.CustomProperties),
                    OoxmlCustomPropertiesCodec.CustomPropertiesContentType);
                pkg.AddTrustedRelationship("_rels/.rels", OoxmlCustomPropertiesCodec.CustomPropertiesRelationshipType, OoxmlCustomPropertiesCodec.CustomPropertiesPartPath);
            }

            if (pres.ThumbnailBytes is { Length: > 0 } thumbBytes)
            {
                string thumbPath = OoxmlThumbnailCodec.ResolveThumbnailPartPath(thumbBytes, out string thumbCt);
                string thumbExt = Path.GetExtension(thumbPath).TrimStart('.');
                pkg.AddBinaryPart(thumbPath, thumbBytes, thumbExt, thumbCt);
                pkg.AddTrustedRelationship("_rels/.rels", OoxmlThumbnailCodec.ThumbnailRelType, thumbPath);
            }

            byte[]? cachedThemeUtf8 = PresentationSupportXmlWriter.TryGetCachedThemeUtf8(pres.Theme);
            if (cachedThemeUtf8 is not null)
            {
                pkg.AddTrustedUtf8XmlPart("ppt/theme/theme1.xml", cachedThemeUtf8,
                    "/ppt/theme/theme1.xml", "application/vnd.openxmlformats-officedocument.theme+xml");
            }
            else
            {
                pkg.AddXmlPart("ppt/theme/theme1.xml", PresentationSupportXmlWriter.BuildThemeXml(pres.Theme),
                    "application/vnd.openxmlformats-officedocument.theme+xml");
            }

            byte[][]? cachedLayoutsUtf8 = pres.HeaderFooterConfig is null
                ? PresentationSupportXmlWriter.TryGetCachedStandardLayoutsUtf8(pres.SlideWidthInches, pres.SlideHeightInches)
                : null;
            int standardLayoutCount = PresentationSupportXmlWriter.StandardLayoutCatalog.Count;
            int customLayoutCount = pres.CustomMaster?.CustomLayouts.Count ?? 0;
            int layoutCount = standardLayoutCount + customLayoutCount;
            var layoutRelIds = customLayoutCount > 0 || pres.CustomMaster is not null || pres.HeaderFooterConfig is not null
                ? new List<string>(layoutCount) : null;
            var layoutRelativeTargets = customLayoutCount > 0 ? new string[layoutCount] : null;

            for (int i = 0; i < standardLayoutCount; i++)
            {
                (string partPath, string typeCode, string displayName) = PresentationSupportXmlWriter.StandardLayoutCatalog[i];
                if (cachedLayoutsUtf8 is not null)
                {
                    pkg.AddTrustedUtf8XmlPart(
                        partPath,
                        cachedLayoutsUtf8[i],
                        PresentationSupportXmlWriter.StandardLayoutSlashPartUris[i],
                        "application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml");
                }
                else
                {
                    pkg.AddXmlPart(
                        partPath,
                        PresentationSupportXmlWriter.BuildStandardSlideLayoutXml(typeCode, displayName, pres.SlideWidthInches, pres.SlideHeightInches, pres.HeaderFooterConfig),
                        "application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml");
                }

                pkg.AddTrustedRelationship(
                    PresentationSupportXmlWriter.StandardLayoutRelsPaths[i],
                    RelSlideMaster,
                    "../slideMasters/slideMaster1.xml");
                string layoutRid = pkg.AddTrustedRelationship(
                    "ppt/slideMasters/_rels/slideMaster1.xml.rels",
                    RelSlideLayout,
                    PresentationSupportXmlWriter.StandardLayoutRelativeFromMaster[i]);
                layoutRelIds?.Add(layoutRid);
                if (layoutRelativeTargets is not null)
                {
                    layoutRelativeTargets[i] = PresentationSupportXmlWriter.StandardLayoutRelativeFromMaster[i];
                }
            }

            if (pres.CustomMaster is { CustomLayouts.Count: > 0 } customMaster)
            {
                for (int c = 0; c < customMaster.CustomLayouts.Count; c++)
                {
                    int idx1 = standardLayoutCount + c + 1;
                    string customPath = string.Create(CultureInfo.InvariantCulture, $"ppt/slideLayouts/slideLayout{idx1}.xml");
                    string customRelsPath = string.Create(CultureInfo.InvariantCulture, $"ppt/slideLayouts/_rels/slideLayout{idx1}.xml.rels");
                    string customRelTarget = string.Create(CultureInfo.InvariantCulture, $"../slideLayouts/slideLayout{idx1}.xml");

                    pkg.AddXmlPart(
                        customPath,
                        PresentationExtendedXmlWriter.BuildCustomSlideLayoutXml(customMaster.CustomLayouts[c], pres.HeaderFooterConfig),
                        "application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml");
                    pkg.AddTrustedRelationship(customRelsPath, RelSlideMaster, "../slideMasters/slideMaster1.xml");
                    string layoutRid = pkg.AddTrustedRelationship("ppt/slideMasters/_rels/slideMaster1.xml.rels", RelSlideLayout, customRelTarget);
                    layoutRelIds!.Add(layoutRid);
                    layoutRelativeTargets![standardLayoutCount + c] = customRelTarget;
                }
            }

            pkg.AddTrustedRelationship("ppt/slideMasters/_rels/slideMaster1.xml.rels", RelTheme, "../theme/theme1.xml");
            if (pres.CustomMaster is not null)
            {
                pkg.AddXmlPart(
                    "ppt/slideMasters/slideMaster1.xml",
                    PresentationExtendedXmlWriter.BuildCustomSlideMasterXml(layoutRelIds!, pres.CustomMaster, pres.HeaderFooterConfig),
                    "application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml");
            }
            else if (pres.HeaderFooterConfig is not null)
            {
                pkg.AddXmlPart(
                    "ppt/slideMasters/slideMaster1.xml",
                    PresentationSupportXmlWriter.BuildSlideMasterXml(layoutRelIds!, pres.HeaderFooterConfig),
                    "application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml");
            }
            else
            {
                pkg.AddTrustedUtf8XmlPart("ppt/slideMasters/slideMaster1.xml", PresentationSupportXmlWriter.DefaultSlideMasterUtf8,
                    "/ppt/slideMasters/slideMaster1.xml", "application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml");
            }

            if (pres.ShowProperties is not null)
            {
                pkg.AddXmlPart("ppt/presProps.xml",
                    PresentationEnterpriseXmlWriter.BuildPresPropsXml(pres.ShowProperties),
                    "application/vnd.openxmlformats-officedocument.presentationml.presProps+xml");
            }
            else
            {
                pkg.AddTrustedUtf8XmlPart("ppt/presProps.xml", PresentationSupportXmlWriter.PresPropsUtf8,
                    "/ppt/presProps.xml", "application/vnd.openxmlformats-officedocument.presentationml.presProps+xml");
            }

            if (pres.ViewProperties is not null)
            {
                pkg.AddXmlPart("ppt/viewProps.xml",
                    PresentationCompletenessXmlWriter.BuildViewPropertiesXml(pres.ViewProperties),
                    "application/vnd.openxmlformats-officedocument.presentationml.viewProps+xml");
            }
            else
            {
                pkg.AddTrustedUtf8XmlPart("ppt/viewProps.xml", PresentationSupportXmlWriter.ViewPropsUtf8,
                    "/ppt/viewProps.xml", "application/vnd.openxmlformats-officedocument.presentationml.viewProps+xml");
            }
            pkg.AddTrustedUtf8XmlPart("ppt/tableStyles.xml", PresentationSupportXmlWriter.TableStylesUtf8,
                "/ppt/tableStyles.xml", "application/vnd.openxmlformats-officedocument.presentationml.tableStyles+xml");

            string masterRid = pkg.AddTrustedRelationship("ppt/_rels/presentation.xml.rels", RelSlideMaster, "slideMasters/slideMaster1.xml");
            pkg.AddTrustedRelationship("ppt/_rels/presentation.xml.rels", RelTheme, "theme/theme1.xml");
            pkg.AddTrustedRelationship("ppt/_rels/presentation.xml.rels", RelPresProps, "presProps.xml");
            pkg.AddTrustedRelationship("ppt/_rels/presentation.xml.rels", RelViewProps, "viewProps.xml");
            pkg.AddTrustedRelationship("ppt/_rels/presentation.xml.rels", RelTableStyles, "tableStyles.xml");

            bool hasNotes = false;
            bool hasLegacyComments = false;
            bool hasModernComments = false;
            for (int i = 0; i < slideCount; i++)
            {
                PresentationSlideBuilder sb = pres.Slides[i];
                if (!string.IsNullOrWhiteSpace(sb.SpeakerNotesText)) hasNotes = true;
                if (sb.LegacyComments is { Count: > 0 }) hasLegacyComments = true;
                if (sb.ModernComments is { Count: > 0 }) hasModernComments = true;
            }

            int nextThemeNum = 2;
            string? notesMasterRid = null;
            if (hasNotes)
            {
                string notesThemePart = string.Create(CultureInfo.InvariantCulture, $"ppt/theme/theme{nextThemeNum}.xml");
                if (cachedThemeUtf8 is not null)
                {
                    pkg.AddTrustedUtf8XmlPart(notesThemePart, cachedThemeUtf8,
                        "/" + notesThemePart, "application/vnd.openxmlformats-officedocument.theme+xml");
                }
                else
                {
                    pkg.AddXmlPart(notesThemePart, PresentationSupportXmlWriter.BuildThemeXml(pres.Theme),
                        "application/vnd.openxmlformats-officedocument.theme+xml");
                }

                if (pres.HeaderFooterConfig is not null)
                {
                    pkg.AddXmlPart("ppt/notesMasters/notesMaster1.xml",
                        PresentationSupportXmlWriter.BuildNotesMasterXml(pres.HeaderFooterConfig),
                        "application/vnd.openxmlformats-officedocument.presentationml.notesMaster+xml");
                }
                else
                {
                    pkg.AddTrustedUtf8XmlPart("ppt/notesMasters/notesMaster1.xml", PresentationSupportXmlWriter.NotesMasterUtf8,
                        "/ppt/notesMasters/notesMaster1.xml", "application/vnd.openxmlformats-officedocument.presentationml.notesMaster+xml");
                }
                pkg.AddTrustedRelationship("ppt/notesMasters/_rels/notesMaster1.xml.rels", RelTheme,
                    string.Create(CultureInfo.InvariantCulture, $"../theme/theme{nextThemeNum}.xml"));
                notesMasterRid = pkg.AddTrustedRelationship("ppt/_rels/presentation.xml.rels", RelNotesMaster, "notesMasters/notesMaster1.xml");
                nextThemeNum++;
            }

            string? handoutMasterRid = null;
            if (pres.HandoutMaster is not null)
            {
                string handoutThemePart = string.Create(CultureInfo.InvariantCulture, $"ppt/theme/theme{nextThemeNum}.xml");
                if (cachedThemeUtf8 is not null)
                {
                    pkg.AddTrustedUtf8XmlPart(handoutThemePart, cachedThemeUtf8,
                        "/" + handoutThemePart, "application/vnd.openxmlformats-officedocument.theme+xml");
                }
                else
                {
                    pkg.AddXmlPart(handoutThemePart, PresentationSupportXmlWriter.BuildThemeXml(pres.Theme),
                        "application/vnd.openxmlformats-officedocument.theme+xml");
                }

                pkg.AddXmlPart("ppt/handoutMasters/handoutMaster1.xml",
                    PresentationEnterpriseXmlWriter.BuildHandoutMasterXml(pres.HandoutMaster, pres.HeaderFooterConfig),
                    PresentationEnterpriseXmlWriter.CtHandoutMaster);
                pkg.AddTrustedRelationship("ppt/handoutMasters/_rels/handoutMaster1.xml.rels", RelTheme,
                    string.Create(CultureInfo.InvariantCulture, $"../theme/theme{nextThemeNum}.xml"));
                handoutMasterRid = pkg.AddTrustedRelationship("ppt/_rels/presentation.xml.rels",
                    PresentationEnterpriseXmlWriter.RelHandoutMaster, "handoutMasters/handoutMaster1.xml");
                nextThemeNum++;
            }

            int tagCounter = 0;
            int customXmlCounter = 0;
            int slideSyncCounter = 0;
            string? presentationTagsRid = null;
            if (pres.PresentationTags is { Count: > 0 } presTags)
            {
                tagCounter++;
                string tagPart = string.Create(CultureInfo.InvariantCulture, $"ppt/tags/tag{tagCounter}.xml");
                pkg.AddXmlPart(tagPart, PresentationEnterpriseXmlWriter.BuildTagListXml(presTags), PresentationEnterpriseXmlWriter.CtTags);
                presentationTagsRid = pkg.AddTrustedRelationship("ppt/_rels/presentation.xml.rels",
                    PresentationEnterpriseXmlWriter.RelTags, string.Create(CultureInfo.InvariantCulture, $"tags/tag{tagCounter}.xml"));
            }

            List<string>? presCustDataRids = RegisterCustomDataAndSmartTags(
                pkg, "ppt/_rels/presentation.xml.rels", "../customXml/", pres.SmartTags, pres.CustomDataParts, ref customXmlCounter);

            var legacyAuthors = hasLegacyComments
                ? new Dictionary<string, (int Id, string Name, string Initials, int LastIdx, int ColorIdx)>(StringComparer.OrdinalIgnoreCase)
                : null;
            var modernAuthors = hasModernComments
                ? new Dictionary<string, (string Guid, string Name, string Initials, string UserId)>(StringComparer.OrdinalIgnoreCase)
                : null;
            var usedModernCommentIds = hasModernComments
                ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                : null;

            var slideIds = new (uint SlideId, string RelId)[slideCount];
            int mediaCounter = 0;
            int chartCounter = 0;
            int chartExCounter = 0;
            int diagramCounter = 0;
            int oleCounter = 0;
            int themeOverrideCounter = 0;
            int notesCounter = 0;
            int commentPartCounter = 0;
            int modernCommentPartCounter = 0;

            for (int i = 0; i < slideCount; i++)
            {
                int slideNum = i + 1;
                string slidePart;
                string slideSlashUri;
                string slideRelsPath;
                string presRelTarget;

                if ((uint)slideNum < (uint)CachedSlidePaths.Length)
                {
                    (slidePart, slideSlashUri, slideRelsPath, presRelTarget) = CachedSlidePaths[slideNum];
                }
                else
                {
                    string numStr = slideNum.ToString(CultureInfo.InvariantCulture);
                    slidePart = $"ppt/slides/slide{numStr}.xml";
                    slideSlashUri = "/" + slidePart;
                    slideRelsPath = $"ppt/slides/_rels/slide{numStr}.xml.rels";
                    presRelTarget = $"slides/slide{numStr}.xml";
                }

                PresentationSlideBuilder slide = pres.Slides[i];
                int layoutIdx = Math.Clamp(slide.LayoutIndex1Based, 1, layoutCount);
                string layoutRelTarget = layoutRelativeTargets is not null
                    ? layoutRelativeTargets[layoutIdx - 1]
                    : PresentationSupportXmlWriter.StandardLayoutRelativeFromMaster[layoutIdx - 1];
                pkg.AddTrustedRelationship(slideRelsPath, RelSlideLayout, layoutRelTarget);

                if (slide.ThemeOverride is { } themeOvr && (themeOvr.HasColorOverrides || themeOvr.HasFontOverrides))
                {
                    themeOverrideCounter++;
                    string ovrPart = string.Create(CultureInfo.InvariantCulture, $"ppt/theme/themeOverride{themeOverrideCounter}.xml");
                    pkg.AddXmlPart(
                        ovrPart,
                        PresentationExtendedXmlWriter.BuildThemeOverrideXml(themeOvr, pres.Theme),
                        PresentationExtendedXmlWriter.CtThemeOverride);
                    pkg.AddTrustedRelationship(
                        slideRelsPath,
                        PresentationExtendedXmlWriter.RelThemeOverride,
                        string.Create(CultureInfo.InvariantCulture, $"../theme/themeOverride{themeOverrideCounter}.xml"));
                }

                string? slideTagsRid = null;
                if (slide.Tags is { Count: > 0 } slideTags)
                {
                    tagCounter++;
                    string tagPart = string.Create(CultureInfo.InvariantCulture, $"ppt/tags/tag{tagCounter}.xml");
                    pkg.AddXmlPart(tagPart, PresentationEnterpriseXmlWriter.BuildTagListXml(slideTags), PresentationEnterpriseXmlWriter.CtTags);
                    slideTagsRid = pkg.AddTrustedRelationship(slideRelsPath,
                        PresentationEnterpriseXmlWriter.RelTags,
                        string.Create(CultureInfo.InvariantCulture, $"../tags/tag{tagCounter}.xml"));
                }

                List<string>? slideCustDataRids = RegisterCustomDataAndSmartTags(
                    pkg, slideRelsPath, "../../customXml/", slide.SmartTags, slide.CustomDataParts, ref customXmlCounter);

                if (slide.SyncData is { } syncData)
                {
                    slideSyncCounter++;
                    string syncPart = string.Create(CultureInfo.InvariantCulture, $"ppt/slideSyncData/slideSyncData{slideSyncCounter}.xml");
                    pkg.AddXmlPart(syncPart, PresentationCompletenessXmlWriter.BuildSlideSyncPropertiesXml(syncData), PresentationCompletenessXmlWriter.CtSlideSyncData);
                    pkg.AddTrustedRelationship(slideRelsPath, PresentationCompletenessXmlWriter.RelSlideSyncData,
                        string.Create(CultureInfo.InvariantCulture, $"../slideSyncData/slideSyncData{slideSyncCounter}.xml"));
                }

                if (slideTagsRid is null && slideCustDataRids is null && PresentationUtf8XmlWriter.CanStreamSlideDirectly(slide, pres))
                {
                    arena.BeginPart();
                    PresentationUtf8XmlWriter.WriteSlideXml(
                        ref arena, slide, slideNum, pres, pkg, slidePart, ref mediaCounter, ref chartCounter);
                    pkg.AddTrustedUtf8XmlPart(
                        slidePart, arena.EndPart(), slideSlashUri,
                        "application/vnd.openxmlformats-officedocument.presentationml.slide+xml");
                }
                else
                {
                    XDocument slideDoc = BuildSlideXml(
                        slide, slideNum, pres, pkg, slidePart, slideTagsRid, slideCustDataRids,
                        ref mediaCounter, ref chartCounter, ref chartExCounter, ref diagramCounter, ref oleCounter);
                    pkg.AddXmlPart(slidePart, slideDoc, "application/vnd.openxmlformats-officedocument.presentationml.slide+xml");
                }

                if (!string.IsNullOrWhiteSpace(slide.SpeakerNotesText))
                {
                    notesCounter++;
                    string notesPart = $"ppt/notesSlides/notesSlide{notesCounter}.xml";
                    pkg.AddRelationship(notesPart, RelNotesMaster, "../notesMasters/notesMaster1.xml");
                    pkg.AddRelationship(notesPart, RelSlide, $"../slides/slide{slideNum}.xml");
                    pkg.AddXmlPart(notesPart, BuildNotesSlideXml(slide.SpeakerNotesText!),
                        "application/vnd.openxmlformats-officedocument.presentationml.notesSlide+xml");
                    pkg.AddTrustedRelationship(slideRelsPath, RelNotesSlide, $"../notesSlides/notesSlide{notesCounter}.xml");
                }

                if (legacyAuthors is not null && slide.LegacyComments is { Count: > 0 } legacyCms)
                {
                    commentPartCounter++;
                    var slideCommentEntries = new List<(int AuthorId, int Index, SlideCommentModel Comment)>(legacyCms.Count);
                    foreach (SlideCommentModel cm in legacyCms)
                    {
                        string key = cm.Author + "|" + cm.Initials;
                        if (!legacyAuthors.TryGetValue(key, out var authorEntry))
                        {
                            authorEntry = (legacyAuthors.Count, cm.Author, cm.Initials, 0, legacyAuthors.Count % 8);
                        }

                        authorEntry.LastIdx++;
                        legacyAuthors[key] = authorEntry;
                        slideCommentEntries.Add((authorEntry.Id, authorEntry.LastIdx, cm));
                    }

                    string cmPart = string.Create(CultureInfo.InvariantCulture, $"ppt/comments/comment{commentPartCounter}.xml");
                    pkg.AddXmlPart(cmPart, PresentationEnterpriseXmlWriter.BuildLegacySlideCommentsXml(slideCommentEntries),
                        PresentationEnterpriseXmlWriter.CtComments);
                    pkg.AddTrustedRelationship(slideRelsPath, PresentationEnterpriseXmlWriter.RelComments,
                        string.Create(CultureInfo.InvariantCulture, $"../comments/comment{commentPartCounter}.xml"));
                }

                if (modernAuthors is not null && slide.ModernComments is { Count: > 0 } modernCms)
                {
                    modernCommentPartCounter++;
                    List<SlideModernCommentModel> deduplicatedCms =
                        PresentationEnterpriseXmlWriter.DeduplicateModernCommentsForSlide(modernCms, slideNum, usedModernCommentIds!);
                    var slideModernEntries = new List<(string AuthorGuid, SlideModernCommentModel Comment)>(deduplicatedCms.Count);
                    foreach (SlideModernCommentModel cm in deduplicatedCms)
                    {
                        string key = cm.Author + "|" + cm.Initials;
                        if (!modernAuthors.TryGetValue(key, out var authorEntry))
                        {
                            string guid = DrawingMlEnumMaps.CreateDeterministicGuid($"p188-author-{key}");
                            string userId = cm.Author.Replace(' ', '.').ToLowerInvariant() + "@morion.local";
                            authorEntry = (guid, cm.Author, cm.Initials, userId);
                            modernAuthors[key] = authorEntry;
                        }

                        slideModernEntries.Add((authorEntry.Guid, cm));
                    }

                    string cmPart = string.Create(CultureInfo.InvariantCulture, $"ppt/comments/modernComment{modernCommentPartCounter}.xml");
                    pkg.AddXmlPart(cmPart, PresentationEnterpriseXmlWriter.BuildModernSlideCommentsXml(slideModernEntries),
                        PresentationEnterpriseXmlWriter.CtModernComments);
                    pkg.AddTrustedRelationship(slideRelsPath, PresentationEnterpriseXmlWriter.RelModernComments,
                        string.Create(CultureInfo.InvariantCulture, $"../comments/modernComment{modernCommentPartCounter}.xml"));
                }

                string slideRid = pkg.AddTrustedRelationship("ppt/_rels/presentation.xml.rels", RelSlide, presRelTarget);
                slideIds[i] = ((uint)(256 + i), slideRid);
            }

            if (legacyAuthors is { Count: > 0 })
            {
                var orderedAuthors = new List<(int Id, string Name, string Initials, int LastIdx, int ColorIdx)>(legacyAuthors.Values);
                orderedAuthors.Sort(static (a, b) => a.Id.CompareTo(b.Id));
                pkg.AddXmlPart("ppt/commentAuthors.xml",
                    PresentationEnterpriseXmlWriter.BuildLegacyCommentAuthorsXml(orderedAuthors),
                    PresentationEnterpriseXmlWriter.CtCommentAuthors);
                pkg.AddTrustedRelationship("ppt/_rels/presentation.xml.rels",
                    PresentationEnterpriseXmlWriter.RelCommentAuthors, "commentAuthors.xml");
            }

            if (modernAuthors is { Count: > 0 })
            {
                var orderedModern = new List<(string Id, string Name, string Initials, string UserId)>(modernAuthors.Values);
                pkg.AddXmlPart("ppt/authors.xml",
                    PresentationEnterpriseXmlWriter.BuildModernAuthorsXml(orderedModern),
                    PresentationEnterpriseXmlWriter.CtModernAuthors);
                pkg.AddTrustedRelationship("ppt/_rels/presentation.xml.rels",
                    PresentationEnterpriseXmlWriter.RelModernAuthors, "authors.xml");
            }

            XElement? embeddedFontLst = pres.EmbeddedFonts is { Count: > 0 } embFonts
                ? PresentationExtendedXmlWriter.BuildEmbeddedFontListElement(embFonts, pkg)
                : null;

            arena.BeginPart();
            PresentationUtf8XmlWriter.WritePresentationXml(
                ref arena, pres, masterRid, notesMasterRid, handoutMasterRid, presentationTagsRid, slideIds, embeddedFontLst, presCustDataRids);
            pkg.AddTrustedUtf8XmlPart("ppt/presentation.xml", arena.EndPart(), "/ppt/presentation.xml", mainContentType);

            return pkg.ToBytes();
        }
        finally
        {
            arena.Dispose();
        }
    }

    private static List<string>? RegisterCustomDataAndSmartTags(
        OpcPackageWriter pkg,
        string relsPath,
        string relPrefix,
        List<PresentationSmartTagEntry>? smartTags,
        List<PresentationCustomDataPart>? customParts,
        ref int customXmlCounter)
    {
        List<string>? rids = null;
        if (smartTags is { Count: > 0 })
        {
            customXmlCounter++;
            string partPath = string.Create(CultureInfo.InvariantCulture, $"customXml/item{customXmlCounter}.xml");
            pkg.AddXmlPart(partPath, PresentationCompletenessXmlWriter.BuildSmartTagsCustomXml(smartTags), PresentationCompletenessXmlWriter.CtCustomXml);
            (rids ??= []).Add(pkg.AddTrustedRelationship(relsPath, PresentationCompletenessXmlWriter.RelCustomXml,
                string.Create(CultureInfo.InvariantCulture, $"{relPrefix}item{customXmlCounter}.xml")));
        }

        if (customParts is { Count: > 0 })
        {
            foreach (PresentationCustomDataPart custom in customParts)
            {
                customXmlCounter++;
                string partPath = string.Create(CultureInfo.InvariantCulture, $"customXml/item{customXmlCounter}.xml");
                pkg.AddXmlPart(partPath, OoxmlXmlSecurity.ParseSecureXDocument(custom.XmlContent), PresentationCompletenessXmlWriter.CtCustomXml);
                (rids ??= []).Add(pkg.AddTrustedRelationship(relsPath, PresentationCompletenessXmlWriter.RelCustomXml,
                    string.Create(CultureInfo.InvariantCulture, $"{relPrefix}item{customXmlCounter}.xml")));
            }
        }

        return rids;
    }

    private static XDocument BuildSlideXml(
        PresentationSlideBuilder slide,
        int slideNum,
        PresentationBuilder pres,
        OpcPackageWriter pkg,
        string slidePart,
        string? slideTagsRid,
        List<string>? slideCustDataRids,
        ref int mediaCounter,
        ref int chartCounter,
        ref int chartExCounter,
        ref int diagramCounter,
        ref int oleCounter)
    {
        XElement spTree = PresentationSupportXmlWriter.BuildEmptyShapeTree();
        uint shapeId = 2;
        int totalSlides = pres.TotalSlidesOverride ?? pres.Slides.Count;

        PresentationVisualsWriter.AppendWatermarkIfPresent(spTree, slide, pres, pkg, slidePart, ref shapeId, ref mediaCounter);

        string effectiveSlideBg = slide.BackgroundOptions?.ColorHex
            ?? slide.BackgroundHex
            ?? PresentationVisualsWriter.ResolveInheritedCustomBackgroundHex(slide, pres)
            ?? pres.Theme.BackgroundColorHex;
        if (!string.IsNullOrWhiteSpace(slide.TitleText))
        {
            string titleColor = slide.TitleColorHex ?? pres.AppliedTheme?.Colors.TextPrimary ?? DocumentFluentPalette.TextPrimary;
            if (DocumentColor.GetContrastRatio(effectiveSlideBg, titleColor) < 3.0)
            {
                titleColor = DocumentColor.PickContrastingTextColor(effectiveSlideBg);
            }

            double titleW = Math.Max(4.0, pres.SlideWidthInches - 1.4);
            double estTitleH = PresentationTypographyHelper.EstimateTextHeightInches(
                slide.TitleText!, titleW, slide.TitleFontSizePt, lineSpacing: 1.18, isBold: true, horizontalPaddingInches: 0.12, verticalPaddingInches: 0.06);
            double titleH = Math.Clamp(estTitleH, 0.60, 1.08);
            double dividerY = 0.40 + titleH + 0.05;

            var titleModel = new SlideTextBoxModel(
                slide.TitleText!,
                0.7, 0.40, titleW, titleH,
                new SlideTextBoxBuilder()
                    .FontFamily(pres.Theme.HeadingFontName)
                    .FontSize(slide.TitleFontSizePt)
                    .Bold()
                    .Color(titleColor)
                    .PaddingInches(0.04, 0.02));
            XElement titleShape = PresentationElementsWriter.BuildTextBox(titleModel, shapeId++, pres.Theme);
            titleShape.Descendants(P + "cNvPr").FirstOrDefault()?.SetAttributeValue("name", "Slide Title");
            spTree.Add(titleShape);

            var dividerModel = new SlideShapeModel(
                ShapeKind.Rectangle,
                0.7, dividerY, titleW, 0.03,
                new SlideShapeBuilder().Fill(pres.Theme.PrimaryColorHex));
            spTree.Add(PresentationElementsWriter.BuildShape(dividerModel, shapeId++, pres.Theme));
        }

        uint[]? elementShapeIds = slide.Animations is { Count: > 0 } ? new uint[slide.Elements.Count] : null;
        for (int elemIdx = 0; elemIdx < slide.Elements.Count; elemIdx++)
        {
            if (elementShapeIds is not null) elementShapeIds[elemIdx] = shapeId;
            AppendSlideElement(
                spTree, slide.Elements[elemIdx], ref shapeId, pres, pkg, slidePart, totalSlides,
                ref mediaCounter, ref chartCounter, ref chartExCounter, ref diagramCounter, ref oleCounter);
        }

        string mutedColor = pres.AppliedTheme?.Colors.TextSecondary ?? DocumentFluentPalette.TextSecondary;
        if (DocumentColor.GetContrastRatio(effectiveSlideBg, mutedColor) < 4.5)
        {
            mutedColor = DocumentColor.PickContrastingTextColor(effectiveSlideBg, "333333", "D6DFEA");
        }

        if (!string.IsNullOrWhiteSpace(slide.FooterText))
        {
            var footerModel = new SlideTextBoxModel(
                slide.FooterText!,
                0.7, pres.SlideHeightInches - 0.50, pres.SlideWidthInches - 2.2, 0.36,
                new SlideTextBoxBuilder().FontSize(12.0).Color(mutedColor).PaddingInches(0.02, 0.02));
            spTree.Add(PresentationElementsWriter.BuildTextBox(footerModel, shapeId++, pres.Theme));
        }

        if (slide.ShowSlideNumber)
        {
            var numModel = new SlideTextBoxModel(
                slideNum.ToString(CultureInfo.InvariantCulture),
                pres.SlideWidthInches - 1.4, pres.SlideHeightInches - 0.50, 0.7, 0.36,
                new SlideTextBoxBuilder().FontSize(12.0).Align(TextAlignment.Right).Color(mutedColor).PaddingInches(0.02, 0.02));
            spTree.Add(PresentationElementsWriter.BuildTextBox(numModel, shapeId++, pres.Theme));
        }

        if (slide.HeaderFooterConfig is { } slideHf)
        {
            PresentationCompletenessXmlWriter.AppendSlideHeaderFooterPlaceholders(
                spTree, slideHf, slideNum, pres.SlideWidthInches, pres.SlideHeightInches, ref shapeId);
        }

        XElement? bgElement = PresentationVisualsWriter.BuildBackgroundElement(slide, pres, pkg, slidePart, ref mediaCounter);
        var cSld = bgElement is not null
            ? new XElement(P + "cSld", bgElement, spTree)
            : new XElement(P + "cSld", spTree);
        XElement? custDataLst = PresentationCompletenessXmlWriter.BuildCustomerDataListElement(slideCustDataRids, slideTagsRid);
        if (custDataLst is not null)
        {
            cSld.Add(custDataLst);
        }

        var root = new XElement(P + "sld",
            new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName));
        if (slide.IsHidden)
        {
            root.Add(new XAttribute("show", "0"));
        }

        root.Add(cSld, new XElement(P + "clrMapOvr", new XElement(A + "masterClrMapping")));

        XElement? transitionEl = PresentationAdvancedWriter.BuildTransitionElement(slide.Transition);
        if (transitionEl is not null)
        {
            root.Add(transitionEl);
        }

        if (slide.Animations is { Count: > 0 } anims)
        {
            var resolvedAnims = new List<(uint ShapeId, SlideAnimationModel Model)>(anims.Count);
            foreach (SlideAnimationModel anim in anims)
            {
                uint targetId = anim.ExplicitTargetShapeId ??
                    (anim.TargetElementIndex.HasValue && elementShapeIds is not null &&
                     anim.TargetElementIndex.Value >= 0 && anim.TargetElementIndex.Value < elementShapeIds.Length
                        ? elementShapeIds[anim.TargetElementIndex.Value]
                        : 2u);
                resolvedAnims.Add((targetId, anim));
            }

            root.Add(PresentationEnterpriseXmlWriter.BuildTimingElement(resolvedAnims));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static void AppendSlideElement(
        XElement container,
        SlideElementModel elem,
        ref uint shapeId,
        PresentationBuilder pres,
        OpcPackageWriter pkg,
        string slidePart,
        int totalSlides,
        ref int mediaCounter,
        ref int chartCounter,
        ref int chartExCounter,
        ref int diagramCounter,
        ref int oleCounter)
    {
        switch (elem)
        {
            case SlideGroupModel grp:
                container.Add(BuildGroupElement(
                    grp, ref shapeId, pres, pkg, slidePart, totalSlides,
                    ref mediaCounter, ref chartCounter, ref chartExCounter, ref diagramCounter, ref oleCounter));
                break;
            case SlideTextBoxModel tb:
                container.Add(PresentationElementsWriter.BuildTextBox(tb, shapeId++, pres.Theme, pkg, slidePart, totalSlides));
                break;
            case SlideBulletsModel bl:
                container.Add(PresentationElementsWriter.BuildBullets(bl, shapeId++, pres.Theme));
                break;
            case SlideShapeModel sh:
                container.Add(PresentationElementsWriter.BuildShape(sh, shapeId++, pres.Theme, pkg, slidePart, totalSlides, ref mediaCounter));
                break;
            case SlideTableModel tbl:
                container.Add(PresentationElementsWriter.BuildTable(tbl, shapeId++, pres.Theme, pkg, slidePart, totalSlides));
                break;
            case SlideImageModel img:
                mediaCounter++;
                byte[] imgBytes = img.Bytes;
                OoxmlImageInfo imgInfo = img.Info;
                string? svgRid = null;
                string imgRid;
                DocumentImageEffectOptions? eff = img.Effects is { HasAnyEffect: true } rawEff ? rawEff.ResolveEffective() : null;
                bool rasterProcessed = eff is not null && DocumentImageEffectProcessor.IsRasterEffectProcessed(imgBytes, eff);
                if (rasterProcessed)
                {
                    imgBytes = DocumentImageEffectProcessor.Apply(imgBytes, eff);
                    imgInfo = OoxmlImageHelper.Inspect(imgBytes);
                }
                if (imgInfo.Format == OoxmlImageFormat.Svg)
                {
                    byte[] pngFallback = DrawingMlBlipHelper.BuildSvgFallbackPng(imgBytes, imgInfo.WidthPx, imgInfo.HeightPx);
                    string pngPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaCounter}.png");
                    pkg.AddBinaryPart(pngPath, pngFallback, "png", "image/png");
                    imgRid = pkg.AddRelationship(slidePart, RelImage, string.Create(CultureInfo.InvariantCulture, $"../media/image{mediaCounter}.png"));

                    string svgPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaCounter}.svg");
                    pkg.AddBinaryPart(svgPath, imgBytes, imgInfo.Extension, imgInfo.ContentType);
                    svgRid = pkg.AddRelationship(slidePart, RelImage, string.Create(CultureInfo.InvariantCulture, $"../media/image{mediaCounter}.svg"));
                }
                else
                {
                    string mediaPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaCounter}.{imgInfo.Extension}");
                    pkg.AddBinaryPart(mediaPath, imgBytes, imgInfo.Extension, imgInfo.ContentType);
                    imgRid = pkg.AddRelationship(slidePart, RelImage, string.Create(CultureInfo.InvariantCulture, $"../media/image{mediaCounter}.{imgInfo.Extension}"));
                }
                SlideImageModel resolvedModel = rasterProcessed ? img with { Bytes = imgBytes, Info = imgInfo } : img;
                container.Add(PresentationElementsWriter.BuildPicture(resolvedModel, imgRid, shapeId++, eff, rasterProcessed, svgRid));
                break;
            case SlideChartModel ch:
                container.Add(PresentationAdvancedWriter.BuildChartGraphicFrame(ch, shapeId++, pkg, slidePart, ref chartCounter));
                break;
            case SlideRichTextModel rt:
                container.Add(PresentationAdvancedWriter.BuildRichTextBox(rt, shapeId++, pres.Theme, pkg, slidePart, totalSlides));
                break;
            case SlideConnectorModel cxn:
                container.Add(PresentationAdvancedWriter.BuildConnector(cxn, shapeId++));
                break;
            case SlideEquationModel eq:
                container.Add(BuildEquationShape(eq, shapeId++, pres.Theme));
                break;
            case SlideMediaModel media:
                container.Add(PresentationEnterpriseXmlWriter.BuildMediaPictureElement(media, shapeId++, pkg, slidePart, ref mediaCounter));
                break;
            case SlidePlaceholderContentModel phContent:
                container.Add(PresentationExtendedXmlWriter.BuildPlaceholderContentShape(phContent, shapeId++, pres.Theme, pkg, slidePart, totalSlides));
                break;
            case SlideSmartArtModel smartArt:
                container.Add(PresentationExtendedXmlWriter.BuildSmartArtGraphicFrame(smartArt, shapeId++, pkg, slidePart, ref diagramCounter));
                break;
            case SlideExtendedChartModel extChart:
                container.Add(PresentationExtendedXmlWriter.BuildExtendedChartGraphicFrame(extChart, shapeId++, pkg, slidePart, ref chartExCounter));
                break;
            case SlideOleObjectModel oleObj:
                uint oleFrameId = shapeId++;
                uint olePreviewId = shapeId++;
                container.Add(PresentationExtendedXmlWriter.BuildOleObjectGraphicFrame(oleObj, oleFrameId, olePreviewId, pkg, slidePart, ref oleCounter, ref mediaCounter));
                break;
        }
    }

    private static XElement BuildEquationShape(SlideEquationModel eq, uint shapeId, PresentationThemeBuilder theme)
    {
        MathRowNode ast = MathLatexParser.Parse(eq.Latex);
        string color = eq.Options.ColorHex ?? theme.SourceTheme?.Colors.TextPrimary ?? DocumentFluentPalette.TextPrimary;
        XElement altContent = OmmlXmlCodec.ToPresentationAlternateContent(ast, eq.Options.FontSizePt, color);
        XElement spPr = PresentationElementsWriter.BuildShapePr(
            eq.XInches, eq.YInches, eq.WInches, eq.HInches,
            "rect", eq.Options.BackgroundHex, null, 0.0, cornerRadiusPt: null, theme);
        string descr = "morion-equation-latex:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(eq.Latex));
        string idStr = shapeId.ToString(CultureInfo.InvariantCulture);

        return new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr",
                    new XAttribute("id", idStr),
                    new XAttribute("name", $"Equation {idStr}"),
                    new XAttribute("descr", descr)),
                new XElement(P + "cNvSpPr", new XAttribute("txBox", "1")),
                new XElement(P + "nvPr")),
            spPr,
            new XElement(P + "txBody",
                new XElement(A + "bodyPr",
                    new XAttribute("wrap", "square"),
                    new XAttribute("anchor", "ctr")),
                new XElement(A + "lstStyle"),
                new XElement(A + "p",
                    new XElement(A + "pPr", new XAttribute("algn", "ctr")),
                    altContent,
                    new XElement(A + "endParaRPr", new XAttribute("lang", "en-US")))));
    }

    private static XElement BuildGroupElement(
        SlideGroupModel grp,
        ref uint shapeId,
        PresentationBuilder pres,
        OpcPackageWriter pkg,
        string slidePart,
        int totalSlides,
        ref int mediaCounter,
        ref int chartCounter,
        ref int chartExCounter,
        ref int diagramCounter,
        ref int oleCounter)
    {
        uint groupId = shapeId++;
        long x = OoxmlUnits.InchesToEmu(grp.XInches);
        long y = OoxmlUnits.InchesToEmu(grp.YInches);
        long cx = Math.Max(12700L, OoxmlUnits.InchesToEmu(grp.WInches));
        long cy = Math.Max(12700L, OoxmlUnits.InchesToEmu(grp.HInches));
        string xStr = x.ToString(CultureInfo.InvariantCulture);
        string yStr = y.ToString(CultureInfo.InvariantCulture);
        string cxStr = cx.ToString(CultureInfo.InvariantCulture);
        string cyStr = cy.ToString(CultureInfo.InvariantCulture);

        var cNvGrpSpPr = new XElement(P + "cNvGrpSpPr");
        if (grp.Locks is { HasAny: true } grpLocks)
        {
            cNvGrpSpPr.Add(PresentationCompletenessXmlWriter.BuildLocksElement("grpSpLocks", grpLocks));
        }

        var grpSp = new XElement(P + "grpSp",
            new XElement(P + "nvGrpSpPr",
                new XElement(P + "cNvPr",
                    new XAttribute("id", groupId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(grp.Name))),
                cNvGrpSpPr,
                new XElement(P + "nvPr")),
            new XElement(P + "grpSpPr",
                new XElement(A + "xfrm",
                    new XElement(A + "off", new XAttribute("x", xStr), new XAttribute("y", yStr)),
                    new XElement(A + "ext", new XAttribute("cx", cxStr), new XAttribute("cy", cyStr)),
                    new XElement(A + "chOff", new XAttribute("x", xStr), new XAttribute("y", yStr)),
                    new XElement(A + "chExt", new XAttribute("cx", cxStr), new XAttribute("cy", cyStr)))));

        foreach (SlideElementModel child in grp.Children)
        {
            AppendSlideElement(
                grpSp, child, ref shapeId, pres, pkg, slidePart, totalSlides,
                ref mediaCounter, ref chartCounter, ref chartExCounter, ref diagramCounter, ref oleCounter);
        }

        return grpSp;
    }

    private static XDocument BuildNotesSlideXml(string notesText)
    {
        XElement spTree = PresentationSupportXmlWriter.BuildEmptyShapeTree();
        var txBody = new XElement(P + "txBody",
            new XElement(A + "bodyPr"),
            new XElement(A + "lstStyle"));

        string[] lines = OoxmlXmlSecurity.StripInvalidXmlChars(notesText)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');
        foreach (string line in lines)
        {
            string lang = PresentationTypographyHelper.ResolveLanguageTag(line);
            txBody.Add(new XElement(A + "p",
                new XElement(A + "r",
                    new XElement(A + "rPr", new XAttribute("lang", lang)),
                    PresentationElementsWriter.BuildTextElement(line)),
                new XElement(A + "endParaRPr", new XAttribute("lang", lang))));
        }

        spTree.Add(new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr", new XAttribute("id", "2"), new XAttribute("name", "Notes Placeholder")),
                new XElement(P + "cNvSpPr", new XElement(A + "spLocks", new XAttribute("noGrp", "1"))),
                new XElement(P + "nvPr", new XElement(P + "ph", new XAttribute("type", "body"), new XAttribute("idx", "1")))),
            new XElement(P + "spPr"),
            txBody));

        var root = new XElement(P + "notes",
            new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
            new XElement(P + "cSld", spTree),
            new XElement(P + "clrMapOvr", new XElement(A + "masterClrMapping")));

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }
}
