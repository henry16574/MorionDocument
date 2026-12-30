using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Presentation;
using Morion.Document.Templates;

namespace Morion.Document.Merge;

/// <summary>
/// Merges multiple PresentationML (<c>.pptx</c>) presentations into a single valid package,
/// preserving slide assets, speaker notes, legacy and modern comment authors, sections,
/// and optional source <c>slideMaster</c>/<c>slideLayout</c> formatting.
/// </summary>
public static class PresentationMerger
{
    private static readonly XNamespace P = PresentationSupportXmlWriter.P;
    private static readonly XNamespace A = PresentationSupportXmlWriter.A;
    private static readonly XNamespace R = PresentationSupportXmlWriter.R;
    private static readonly XNamespace P14 = PresentationEnterpriseXmlWriter.P14;

    private const string MainPartPath = "ppt/presentation.xml";
    private const string RelSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide";
    private const string RelSlideLayout = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout";
    private const string RelSlideMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster";
    private const string RelNotesMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesMaster";
    private const string RelNotesSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesSlide";
    private const string RelTheme = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";

    private const string SlideContentType = "application/vnd.openxmlformats-officedocument.presentationml.slide+xml";
    private const string SlideLayoutContentType = "application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml";
    private const string SlideMasterContentType = "application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml";
    private const string NotesSlideContentType = "application/vnd.openxmlformats-officedocument.presentationml.notesSlide+xml";
    private const string NotesMasterContentType = "application/vnd.openxmlformats-officedocument.presentationml.notesMaster+xml";
    private const string ThemeContentType = "application/vnd.openxmlformats-officedocument.theme+xml";

    private static string[] PresentationChildOrder => SingleSlidePackageCodec.PresOrder;

    /// <summary>Merges presentation files on disk into a single <c>.pptx</c> byte array using the base presentation's theme and layouts.</summary>
    public static byte[] Merge(IEnumerable<string> paths, PresentationMergeOptions? options = null) =>
        Merge(paths, options, keepSourceFormatting: false);

    /// <summary>Merges presentation files on disk into a single <c>.pptx</c> byte array, optionally preserving each source deck's slide master, layout, and theme.</summary>
    public static byte[] Merge(IEnumerable<string> paths, PresentationMergeOptions? options, bool keepSourceFormatting)
    {
        List<TemplatePackage> packages = MergePackageHelpers.OpenPackages(paths, MainPartPath, nameof(paths));
        return MergePackages(packages, options ?? new PresentationMergeOptions(), keepSourceFormatting).ToBytes();
    }

    /// <summary>Merges in-memory presentation byte arrays into a single <c>.pptx</c> byte array using the base presentation's theme and layouts.</summary>
    public static byte[] Merge(IEnumerable<byte[]> presentations, PresentationMergeOptions? options = null) =>
        Merge(presentations, options, keepSourceFormatting: false);

    /// <summary>Merges in-memory presentation byte arrays into a single <c>.pptx</c> byte array, optionally preserving each source deck's slide master, layout, and theme.</summary>
    public static byte[] Merge(IEnumerable<byte[]> presentations, PresentationMergeOptions? options, bool keepSourceFormatting)
    {
        List<TemplatePackage> packages = MergePackageHelpers.OpenPackages(presentations, MainPartPath, nameof(presentations));
        return MergePackages(packages, options ?? new PresentationMergeOptions(), keepSourceFormatting).ToBytes();
    }

    /// <summary>Merges presentation streams into a single <c>.pptx</c> byte array using the base presentation's theme and layouts.</summary>
    public static byte[] Merge(IEnumerable<Stream> streams, PresentationMergeOptions? options = null) =>
        Merge(streams, options, keepSourceFormatting: false);

    /// <summary>Merges presentation streams into a single <c>.pptx</c> byte array, optionally preserving each source deck's slide master, layout, and theme.</summary>
    public static byte[] Merge(IEnumerable<Stream> streams, PresentationMergeOptions? options, bool keepSourceFormatting)
    {
        List<TemplatePackage> packages = MergePackageHelpers.OpenPackages(streams, MainPartPath, nameof(streams));
        return MergePackages(packages, options ?? new PresentationMergeOptions(), keepSourceFormatting).ToBytes();
    }

    /// <summary>Merges presentation files on disk and saves the combined <c>.pptx</c> to <paramref name="outputPath"/>.</summary>
    public static void MergeToFile(IEnumerable<string> inputPaths, string outputPath, PresentationMergeOptions? options = null) =>
        MergeToFile(inputPaths, outputPath, options, keepSourceFormatting: false);

    /// <summary>Merges presentation files on disk and saves the combined <c>.pptx</c> to <paramref name="outputPath"/>, optionally preserving source formatting.</summary>
    public static void MergeToFile(IEnumerable<string> inputPaths, string outputPath, PresentationMergeOptions? options, bool keepSourceFormatting)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        List<TemplatePackage> packages = MergePackageHelpers.OpenPackages(inputPaths, MainPartPath, nameof(inputPaths));
        MergePackages(packages, options ?? new PresentationMergeOptions(), keepSourceFormatting).Save(outputPath);
    }

    private static void StripSlideTransitions(XElement? slideRoot)
    {
        if (slideRoot is null) return;
        slideRoot.Elements(P + "transition").Remove();
        foreach (XElement alt in slideRoot.Elements()
            .Where(e => e.Name.LocalName == "AlternateContent" &&
                        e.Descendants().Any(d => d.Name.LocalName == "transition"))
            .ToList())
        {
            alt.Remove();
        }
    }

    private static TemplatePackage MergePackages(List<TemplatePackage> packages, PresentationMergeOptions options, bool keepSourceFormatting)
    {
        TemplatePackage basePkg = packages[0];
        basePkg.SetMainPartContentType(MainPartPath, OoxmlThemeApplierShared.PptxMainContentType);

        if (!options.KeepSlideTransitions)
        {
            foreach ((string baseSlidePart, _) in GetOrderedSlideEntries(basePkg))
            {
                if (basePkg.XmlParts.TryGetValue(baseSlidePart, out XDocument? baseSlideDoc))
                {
                    StripSlideTransitions(baseSlideDoc.Root);
                }
            }
        }

        if (!options.IncludeSpeakerNotes)
        {
            StripSpeakerNotesFromBasePackage(basePkg);
        }

        if (packages.Count == 1)
        {
            return basePkg;
        }

        XDocument basePres = basePkg.GetRequiredXml(MainPartPath);
        XElement baseRoot = basePres.Root ?? throw new InvalidDataException("Base ppt/presentation.xml is missing root element.");
        XElement baseSldIdLst = GetOrCreateSlideIdList(baseRoot);

        string fallbackLayoutTarget = ResolveBaseFirstSlideLayoutTarget(basePkg, baseSldIdLst);
        int maxSlideNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "ppt/slides/slide", ".xml");
        uint maxSlideId = FindMaxSlideId(baseSldIdLst);
        int maxNotesNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "ppt/notesSlides/notesSlide", ".xml");
        int maxCommentNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "ppt/comments/comment", ".xml");
        int maxModernCommentNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "ppt/comments/modernComment", ".xml");
        int maxThemeNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "ppt/theme/theme", ".xml");
        int maxMasterNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "ppt/slideMasters/slideMaster", ".xml");
        int maxLayoutNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "ppt/slideLayouts/slideLayout", ".xml");
        uint maxMasterLayoutId = FindMaxMasterAndLayoutId(basePkg);
        int mediaCounter = 0;
        int chartCounter = 0;
        int extraCounter = 0;
        HashSet<string>? existingModernCommentIds = null;

        for (int deckIdx = 1; deckIdx < packages.Count; deckIdx++)
        {
            TemplatePackage srcPkg = packages[deckIdx];
            List<(string SlidePart, string SourceSlideId)> srcSlides = GetOrderedSlideEntries(srcPkg);
            if (srcSlides.Count == 0)
            {
                continue;
            }

            var slidePlan = new List<(string SrcSlidePart, string SrcSlideId, string DestSlidePart, int DestSlideNum)>(srcSlides.Count);
            var slidePartMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach ((string srcSlidePart, string srcSlideId) in srcSlides)
            {
                int destNum = ++maxSlideNum;
                string destPart = $"ppt/slides/slide{destNum}.xml";
                slidePlan.Add((srcSlidePart, srcSlideId, destPart, destNum));
                slidePartMap[srcSlidePart] = destPart;
            }

            Dictionary<int, int>? legacyAuthorMap = null;
            Dictionary<string, string>? modernAuthorMap = null;
            var clonedThemes = keepSourceFormatting ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : null;
            var clonedMasters = keepSourceFormatting ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : null;
            var clonedLayouts = keepSourceFormatting ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : null;
            var masterAssetMap = keepSourceFormatting ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : null;
            var srcToDestSlideIdMap = new Dictionary<string, string>(StringComparer.Ordinal);

            string prefix = $"m{deckIdx}";
            foreach ((string srcSlidePart, string srcSlideId, string destSlidePart, int destSlideNum) in slidePlan)
            {
                XDocument clonedSlide = new XDocument(srcPkg.GetRequiredXml(srcSlidePart));
                if (!options.KeepSlideTransitions)
                {
                    StripSlideTransitions(clonedSlide.Root);
                }

                string layoutTarget;
                if (keepSourceFormatting)
                {
                    string? preservedLayout = CloneSourceLayoutHierarchy(
                        srcPkg, basePkg, baseRoot, srcSlidePart,
                        clonedThemes!, clonedMasters!, clonedLayouts!, masterAssetMap!,
                        ref maxThemeNum, ref maxMasterNum, ref maxLayoutNum, ref maxMasterLayoutId);
                    layoutTarget = preservedLayout is not null
                        ? TemplatePackage.BuildRelativeTarget("ppt/slides", preservedLayout)
                        : fallbackLayoutTarget;
                }
                else
                {
                    string matchedLayoutPart = SingleSlidePackageCodec.ResolveMatchingSlideLayout(srcPkg, srcSlidePart, basePkg);
                    layoutTarget = basePkg.XmlParts.ContainsKey(matchedLayoutPart)
                        ? TemplatePackage.BuildRelativeTarget("ppt/slides", matchedLayoutPart)
                        : fallbackLayoutTarget;
                }

                Dictionary<string, string> ridMap = CopySlideRelationships(
                    srcPkg, basePkg, srcSlidePart, destSlidePart, layoutTarget, slidePartMap, prefix,
                    ref mediaCounter, ref chartCounter, ref extraCounter,
                    ref maxCommentNum, ref maxModernCommentNum,
                    ref legacyAuthorMap, ref modernAuthorMap, ref existingModernCommentIds,
                    out string? srcNotesPart, out HashSet<string>? droppedJumpRids);

                if (droppedJumpRids is { Count: > 0 } && clonedSlide.Root is not null)
                {
                    foreach (XElement hl in clonedSlide.Root.Descendants()
                        .Where(e => (e.Name == A + "hlinkClick" || e.Name == A + "hlinkHover" || e.Name == A + "hlinkMouseOver") &&
                                    (string?)e.Attribute(R + "id") is { Length: > 0 } id &&
                                    droppedJumpRids.Contains(id))
                        .ToList())
                    {
                        hl.Remove();
                    }
                }

                MergePackageHelpers.RemapRelAttributes(clonedSlide.Root!, ridMap, R);
                basePkg.XmlParts[destSlidePart] = clonedSlide;
                basePkg.SetOverrideContentType(destSlidePart, SlideContentType);

                if (options.IncludeSpeakerNotes && !string.IsNullOrEmpty(srcNotesPart) &&
                    srcPkg.XmlParts.TryGetValue(srcNotesPart, out XDocument? srcNotesDoc))
                {
                    CopyNotesSlide(
                        srcPkg, basePkg, srcNotesPart, srcNotesDoc, destSlidePart, destSlideNum,
                        prefix, ref maxNotesNum, ref mediaCounter, ref chartCounter, ref extraCounter);
                }

                string slideRid = basePkg.AddRelationship(MainPartPath, RelSlide, $"slides/slide{destSlideNum}.xml");
                uint assignedSlideId = ++maxSlideId;
                string assignedSlideIdStr = assignedSlideId.ToString(CultureInfo.InvariantCulture);
                baseSldIdLst.Add(new XElement(P + "sldId",
                    new XAttribute("id", assignedSlideIdStr),
                    new XAttribute(R + "id", slideRid)));

                if (!string.IsNullOrEmpty(srcSlideId))
                {
                    srcToDestSlideIdMap[srcSlideId] = assignedSlideIdStr;
                }
            }

            MergeSectionsFromSource(srcPkg, baseRoot, srcToDestSlideIdMap, deckIdx);
        }

        UpdateAppSlideCount(basePkg, baseSldIdLst.Elements(P + "sldId").Count());
        return basePkg;
    }

    private static string? CloneSourceLayoutHierarchy(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        XElement baseRoot,
        string srcSlidePart,
        Dictionary<string, string> clonedThemes,
        Dictionary<string, string> clonedMasters,
        Dictionary<string, string> clonedLayouts,
        Dictionary<string, string> assetMap,
        ref int maxThemeNum,
        ref int maxMasterNum,
        ref int maxLayoutNum,
        ref uint maxMasterLayoutId)
    {
        string? srcLayoutPart = FindRelTargetByType(srcPkg, srcSlidePart, RelSlideLayout);
        if (string.IsNullOrEmpty(srcLayoutPart) || !srcPkg.XmlParts.TryGetValue(srcLayoutPart, out XDocument? srcLayoutDoc))
        {
            return null;
        }

        if (clonedLayouts.TryGetValue(srcLayoutPart, out string? existingLayout))
        {
            return existingLayout;
        }

        string? srcMasterPart = FindRelTargetByType(srcPkg, srcLayoutPart, RelSlideMaster);
        if (string.IsNullOrEmpty(srcMasterPart) || !srcPkg.XmlParts.TryGetValue(srcMasterPart, out XDocument? srcMasterDoc))
        {
            return null;
        }

        if (!clonedMasters.TryGetValue(srcMasterPart, out string? destMasterPart))
        {
            string? srcThemePart = FindRelTargetByType(srcPkg, srcMasterPart, RelTheme);
            string destThemePart;
            if (!string.IsNullOrEmpty(srcThemePart) && srcPkg.XmlParts.TryGetValue(srcThemePart, out XDocument? srcThemeDoc))
            {
                if (!clonedThemes.TryGetValue(srcThemePart, out destThemePart!))
                {
                    destThemePart = AllocateNextPart(basePkg, "ppt/theme/theme", ".xml", ref maxThemeNum);
                    var clonedTheme = new XDocument(srcThemeDoc);
                    SingleSlidePackageCodec.CopyPartNonStructuralRelsToTemplatePackage(srcPkg, basePkg, srcThemePart, destThemePart, clonedTheme, assetMap);
                    basePkg.XmlParts[destThemePart] = clonedTheme;
                    basePkg.SetOverrideContentType(destThemePart, ThemeContentType);
                    clonedThemes[srcThemePart] = destThemePart;
                }
            }
            else
            {
                destThemePart = AllocateNextPart(basePkg, "ppt/theme/theme", ".xml", ref maxThemeNum);
                basePkg.XmlParts[destThemePart] = PresentationSupportXmlWriter.BuildThemeXml(new PresentationThemeBuilder());
                basePkg.SetOverrideContentType(destThemePart, ThemeContentType);
            }

            destMasterPart = AllocateNextPart(basePkg, "ppt/slideMasters/slideMaster", ".xml", ref maxMasterNum);
            var clonedMaster = new XDocument(srcMasterDoc);
            basePkg.GetOrCreateRels(destMasterPart);
            basePkg.AddRelationship(destMasterPart, RelTheme, TemplatePackage.BuildRelativeTarget("ppt/slideMasters", destThemePart));
            SingleSlidePackageCodec.CopyPartNonStructuralRelsToTemplatePackage(srcPkg, basePkg, srcMasterPart, destMasterPart, clonedMaster, assetMap);

            if (clonedMaster.Root is not null)
            {
                XElement? layoutIdLst = clonedMaster.Root.Element(P + "sldLayoutIdLst");
                if (layoutIdLst is null)
                {
                    layoutIdLst = new XElement(P + "sldLayoutIdLst");
                    TemplateXmlHelpers.InsertElementInSchemaOrder(clonedMaster.Root, layoutIdLst, SingleSlidePackageCodec.SlideMasterOrder);
                }

                layoutIdLst.RemoveNodes();
            }

            basePkg.XmlParts[destMasterPart] = clonedMaster;
            basePkg.SetOverrideContentType(destMasterPart, SlideMasterContentType);
            clonedMasters[srcMasterPart] = destMasterPart;

            string masterRid = basePkg.AddRelationship(MainPartPath, RelSlideMaster, TemplatePackage.BuildRelativeTarget("ppt", destMasterPart));
            XElement? masterIdLst = baseRoot.Element(P + "sldMasterIdLst");
            if (masterIdLst is null)
            {
                masterIdLst = new XElement(P + "sldMasterIdLst");
                TemplateXmlHelpers.InsertElementInSchemaOrder(baseRoot, masterIdLst, PresentationChildOrder);
            }

            masterIdLst.Add(new XElement(P + "sldMasterId",
                new XAttribute("id", (++maxMasterLayoutId).ToString(CultureInfo.InvariantCulture)),
                new XAttribute(R + "id", masterRid)));
        }

        string destLayoutPart = AllocateNextPart(basePkg, "ppt/slideLayouts/slideLayout", ".xml", ref maxLayoutNum);
        var clonedLayout = new XDocument(srcLayoutDoc);
        basePkg.GetOrCreateRels(destLayoutPart);
        basePkg.AddRelationship(destLayoutPart, RelSlideMaster, TemplatePackage.BuildRelativeTarget("ppt/slideLayouts", destMasterPart));
        SingleSlidePackageCodec.CopyPartNonStructuralRelsToTemplatePackage(srcPkg, basePkg, srcLayoutPart, destLayoutPart, clonedLayout, assetMap);
        basePkg.XmlParts[destLayoutPart] = clonedLayout;
        basePkg.SetOverrideContentType(destLayoutPart, SlideLayoutContentType);
        clonedLayouts[srcLayoutPart] = destLayoutPart;

        string layoutRid = basePkg.AddRelationship(destMasterPart, RelSlideLayout, TemplatePackage.BuildRelativeTarget("ppt/slideMasters", destLayoutPart));
        XElement destMasterRoot = basePkg.GetRequiredXml(destMasterPart).Root!;
        XElement? destMasterLayoutIdLst = destMasterRoot.Element(P + "sldLayoutIdLst");
        if (destMasterLayoutIdLst is null)
        {
            destMasterLayoutIdLst = new XElement(P + "sldLayoutIdLst");
            TemplateXmlHelpers.InsertElementInSchemaOrder(destMasterRoot, destMasterLayoutIdLst, SingleSlidePackageCodec.SlideMasterOrder);
        }

        destMasterLayoutIdLst.Add(new XElement(P + "sldLayoutId",
            new XAttribute("id", (++maxMasterLayoutId).ToString(CultureInfo.InvariantCulture)),
            new XAttribute(R + "id", layoutRid)));

        return destLayoutPart;
    }

    private static void MergeSectionsFromSource(
        TemplatePackage srcPkg,
        XElement baseRoot,
        Dictionary<string, string> srcToDestSlideIdMap,
        int deckIdx)
    {
        XElement? srcSectionLst = srcPkg.GetRequiredXml(MainPartPath).Root?
            .Descendants().FirstOrDefault(e => e.Name.LocalName == "sectionLst");
        if (srcSectionLst is null) return;

        List<XElement> srcSections = srcSectionLst.Elements().Where(e => e.Name.LocalName == "section").ToList();
        if (srcSections.Count == 0) return;

        XElement baseSectionLst = GetOrCreateSectionList(baseRoot);
        foreach (XElement srcSec in srcSections)
        {
            string secName = (string?)srcSec.Attribute("name") ?? $"Section {deckIdx}";
            var newSldIdLst = new XElement(P14 + "sldIdLst");
            int sourceCount = 0;
            foreach (XElement srcSldId in srcSec.Descendants().Where(e => e.Name.LocalName == "sldId"))
            {
                sourceCount++;
                string? oldId = (string?)srcSldId.Attribute("id");
                if (!string.IsNullOrEmpty(oldId) && srcToDestSlideIdMap.TryGetValue(oldId, out string? mappedId))
                {
                    newSldIdLst.Add(new XElement(P14 + "sldId", new XAttribute("id", mappedId)));
                }
            }

            if (sourceCount == 0 || newSldIdLst.HasElements)
            {
                string secGuid = DrawingMlEnumMaps.CreateDeterministicGuid(
                    $"merge-sec-{deckIdx}-{baseSectionLst.Elements().Count()}-{secName}");
                baseSectionLst.Add(new XElement(P14 + "section",
                    new XAttribute("name", secName),
                    new XAttribute("id", secGuid),
                    newSldIdLst));
            }
        }
    }

    private static XElement GetOrCreateSectionList(XElement presRoot)
    {
        XElement? existing = presRoot.Descendants().FirstOrDefault(e => e.Name.LocalName == "sectionLst");
        if (existing is not null) return existing;

        XElement? extLst = presRoot.Element(P + "extLst");
        if (extLst is null)
        {
            extLst = new XElement(P + "extLst");
            TemplateXmlHelpers.InsertElementInSchemaOrder(presRoot, extLst, PresentationChildOrder);
        }

        var sectionLst = new XElement(P14 + "sectionLst",
            new XAttribute(XNamespace.Xmlns + "p14", P14.NamespaceName));
        extLst.Add(new XElement(P + "ext",
            new XAttribute("uri", PresentationEnterpriseXmlWriter.SectionListExtUri),
            sectionLst));
        return sectionLst;
    }

    private static Dictionary<string, string> CopySlideRelationships(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        string srcSlidePart,
        string destSlidePart,
        string baseLayoutTarget,
        Dictionary<string, string> slidePartMap,
        string prefix,
        ref int mediaCounter,
        ref int chartCounter,
        ref int extraCounter,
        ref int maxCommentNum,
        ref int maxModernCommentNum,
        ref Dictionary<int, int>? legacyAuthorMap,
        ref Dictionary<string, string>? modernAuthorMap,
        ref HashSet<string>? existingModernCommentIds,
        out string? srcNotesPart,
        out HashSet<string>? droppedJumpRids)
    {
        srcNotesPart = null;
        droppedJumpRids = null;
        var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var slideSubPartMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<string>? copiedDiagramDataParts = null;

        basePkg.GetOrCreateRels(destSlidePart);
        basePkg.AddRelationship(destSlidePart, RelSlideLayout, baseLayoutTarget);

        string srcRelsPath = TemplatePackage.BuildRelsPath(srcSlidePart);
        if (!srcPkg.XmlParts.TryGetValue(srcRelsPath, out XDocument? srcRels))
        {
            return ridMap;
        }

        string srcSlideDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcRelsPath);
        foreach (XElement rel in srcRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? oldRid = (string?)rel.Attribute("Id");
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            if (string.IsNullOrEmpty(oldRid) || string.IsNullOrEmpty(type) || string.IsNullOrEmpty(target))
            {
                continue;
            }

            if (string.Equals(type, RelSlideLayout, StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(type, RelNotesSlide, StringComparison.Ordinal))
            {
                srcNotesPart = OoxmlPackageValidator.ResolveTargetPath(srcSlideDir, target);
                continue;
            }

            if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            {
                ridMap[oldRid] = basePkg.AddRelationship(destSlidePart, type, target, isExternal: true);
                continue;
            }

            string resolved = OoxmlPackageValidator.ResolveTargetPath(srcSlideDir, target);
            if (string.Equals(type, MergePackageHelpers.RelImage, StringComparison.Ordinal))
            {
                if (!slideSubPartMap.TryGetValue(resolved, out string? destMedia))
                {
                    destMedia = MergePackageHelpers.CopyMediaPart(
                        srcPkg, basePkg, resolved, "ppt/media", prefix, ref mediaCounter);
                    slideSubPartMap[resolved] = destMedia;
                }

                string relTarget = TemplatePackage.BuildRelativeTarget("ppt/slides", destMedia);
                ridMap[oldRid] = basePkg.AddRelationship(destSlidePart, type, relTarget);
            }
            else if (string.Equals(type, MergePackageHelpers.RelChart, StringComparison.Ordinal))
            {
                string destChart = MergePackageHelpers.CopyChartPart(
                    srcPkg, basePkg, resolved, "ppt/charts", prefix, ref chartCounter, ref extraCounter);
                string relTarget = TemplatePackage.BuildRelativeTarget("ppt/slides", destChart);
                ridMap[oldRid] = basePkg.AddRelationship(destSlidePart, type, relTarget);
            }
            else if (string.Equals(type, PresentationEnterpriseXmlWriter.RelComments, StringComparison.Ordinal))
            {
                if (srcPkg.XmlParts.TryGetValue(resolved, out XDocument? srcCommentDoc))
                {
                    legacyAuthorMap ??= SingleSlidePackageCodec.MergeLegacyCommentAuthors(srcPkg, basePkg);
                    string destComments = AllocateNextPart(basePkg, "ppt/comments/comment", ".xml", ref maxCommentNum);
                    var clonedComments = new XDocument(srcCommentDoc);
                    SingleSlidePackageCodec.RemapLegacyCommentAuthorIds(clonedComments, legacyAuthorMap, basePkg);
                    basePkg.XmlParts[destComments] = clonedComments;
                    basePkg.SetOverrideContentType(destComments, PresentationEnterpriseXmlWriter.CtComments);
                    ridMap[oldRid] = basePkg.AddRelationship(destSlidePart, type, TemplatePackage.BuildRelativeTarget("ppt/slides", destComments));
                }
            }
            else if (string.Equals(type, PresentationEnterpriseXmlWriter.RelModernComments, StringComparison.Ordinal))
            {
                if (srcPkg.XmlParts.TryGetValue(resolved, out XDocument? srcModernDoc))
                {
                    modernAuthorMap ??= SingleSlidePackageCodec.MergeModernCommentAuthors(srcPkg, basePkg);
                    string destModern = AllocateNextPart(basePkg, "ppt/comments/modernComment", ".xml", ref maxModernCommentNum);
                    var clonedModern = new XDocument(srcModernDoc);
                    SingleSlidePackageCodec.RemapModernCommentAuthorIds(clonedModern, modernAuthorMap);
                    existingModernCommentIds ??= SingleSlidePackageCodec.CollectExistingModernCommentIds(basePkg);
                    SingleSlidePackageCodec.DeduplicateModernCommentIds(clonedModern, existingModernCommentIds);
                    basePkg.XmlParts[destModern] = clonedModern;
                    basePkg.SetOverrideContentType(destModern, PresentationEnterpriseXmlWriter.CtModernComments);
                    ridMap[oldRid] = basePkg.AddRelationship(destSlidePart, type, TemplatePackage.BuildRelativeTarget("ppt/slides", destModern));
                }
            }
            else if (string.Equals(type, RelSlide, StringComparison.Ordinal))
            {
                if (slidePartMap.TryGetValue(resolved, out string? destJumpSlide))
                {
                    ridMap[oldRid] = basePkg.AddRelationship(destSlidePart, type, Path.GetFileName(destJumpSlide));
                }
                else
                {
                    droppedJumpRids ??= new HashSet<string>(StringComparer.Ordinal);
                    droppedJumpRids.Add(oldRid);
                }
            }
            else if (!string.Equals(resolved, MainPartPath, StringComparison.OrdinalIgnoreCase) &&
                     !(resolved.StartsWith("ppt/slides/", StringComparison.OrdinalIgnoreCase) &&
                       !resolved.StartsWith("ppt/slides/_rels/", StringComparison.OrdinalIgnoreCase) &&
                       resolved.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) &&
                     (srcPkg.XmlParts.ContainsKey(resolved) || srcPkg.BinaryParts.ContainsKey(resolved)))
            {
                if (!slideSubPartMap.TryGetValue(resolved, out string? destSub))
                {
                    destSub = MergePackageHelpers.CopyGenericPart(srcPkg, basePkg, resolved, prefix, ref extraCounter);
                    slideSubPartMap[resolved] = destSub;
                }

                if (string.Equals(type, SingleSlidePackageCodec.RelDiagramData, StringComparison.Ordinal))
                {
                    (copiedDiagramDataParts ??= new List<string>(2)).Add(destSub);
                }

                ridMap[oldRid] = basePkg.AddRelationship(destSlidePart, type, TemplatePackage.BuildRelativeTarget("ppt/slides", destSub));
            }
            else
            {
                droppedJumpRids ??= new HashSet<string>(StringComparer.Ordinal);
                droppedJumpRids.Add(oldRid);
            }
        }

        if (ridMap.Count > 0 && copiedDiagramDataParts is not null)
        {
            SingleSlidePackageCodec.RemapDiagramDataModelExtRelIds(basePkg, copiedDiagramDataParts, ridMap);
        }

        return ridMap;
    }

    private static void CopyNotesSlide(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        string srcNotesPart,
        XDocument srcNotesDoc,
        string destSlidePart,
        int destSlideNum,
        string prefix,
        ref int maxNotesNum,
        ref int mediaCounter,
        ref int chartCounter,
        ref int extraCounter)
    {
        string baseNotesMasterPart = EnsureNotesMasterExists(basePkg);
        string destNotesPart = $"ppt/notesSlides/notesSlide{++maxNotesNum}.xml";
        var clonedNotes = new XDocument(srcNotesDoc);

        basePkg.GetOrCreateRels(destNotesPart);
        basePkg.AddRelationship(destNotesPart, RelNotesMaster, TemplatePackage.BuildRelativeTarget("ppt/notesSlides", baseNotesMasterPart));
        basePkg.AddRelationship(destNotesPart, RelSlide, $"../slides/slide{destSlideNum}.xml");

        var notesRidMap = new Dictionary<string, string>(StringComparer.Ordinal);
        string srcNotesRelsPath = TemplatePackage.BuildRelsPath(srcNotesPart);
        if (srcPkg.XmlParts.TryGetValue(srcNotesRelsPath, out XDocument? srcNotesRels))
        {
            string srcNotesDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcNotesRelsPath);
            foreach (XElement rel in srcNotesRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? oldRid = (string?)rel.Attribute("Id");
                string? type = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (string.IsNullOrEmpty(oldRid) || string.IsNullOrEmpty(type) || string.IsNullOrEmpty(target))
                {
                    continue;
                }

                if (string.Equals(type, RelNotesMaster, StringComparison.Ordinal) ||
                    string.Equals(type, RelSlide, StringComparison.Ordinal))
                {
                    continue;
                }

                if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                {
                    notesRidMap[oldRid] = basePkg.AddRelationship(destNotesPart, type, target, isExternal: true);
                }
                else if (string.Equals(type, MergePackageHelpers.RelImage, StringComparison.Ordinal))
                {
                    string resolved = OoxmlPackageValidator.ResolveTargetPath(srcNotesDir, target);
                    string destMedia = MergePackageHelpers.CopyMediaPart(
                        srcPkg, basePkg, resolved, "ppt/media", prefix, ref mediaCounter);
                    notesRidMap[oldRid] = basePkg.AddRelationship(
                        destNotesPart, type, TemplatePackage.BuildRelativeTarget("ppt/notesSlides", destMedia));
                }
                else if (string.Equals(type, MergePackageHelpers.RelChart, StringComparison.Ordinal))
                {
                    string resolved = OoxmlPackageValidator.ResolveTargetPath(srcNotesDir, target);
                    string destChart = MergePackageHelpers.CopyChartPart(
                        srcPkg, basePkg, resolved, "ppt/charts", prefix, ref chartCounter, ref extraCounter);
                    notesRidMap[oldRid] = basePkg.AddRelationship(
                        destNotesPart, type, TemplatePackage.BuildRelativeTarget("ppt/notesSlides", destChart));
                }
                else
                {
                    string resolved = OoxmlPackageValidator.ResolveTargetPath(srcNotesDir, target);
                    if (srcPkg.XmlParts.ContainsKey(resolved) || srcPkg.BinaryParts.ContainsKey(resolved))
                    {
                        string destSub = MergePackageHelpers.CopyGenericPart(
                            srcPkg, basePkg, resolved, prefix, ref extraCounter);
                        notesRidMap[oldRid] = basePkg.AddRelationship(
                            destNotesPart, type, TemplatePackage.BuildRelativeTarget("ppt/notesSlides", destSub));
                    }
                }
            }
        }

        MergePackageHelpers.RemapRelAttributes(clonedNotes.Root!, notesRidMap, R);
        basePkg.XmlParts[destNotesPart] = clonedNotes;
        basePkg.SetOverrideContentType(destNotesPart, NotesSlideContentType);
        basePkg.AddRelationship(destSlidePart, RelNotesSlide, $"../notesSlides/notesSlide{maxNotesNum}.xml");
    }

    private static string EnsureNotesMasterExists(TemplatePackage basePkg)
    {
        XDocument presRels = basePkg.GetOrCreateRels(MainPartPath);
        XElement? existingMasterRel = presRels.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Type"), RelNotesMaster, StringComparison.Ordinal));
        if (existingMasterRel is not null)
        {
            string? existingTarget = (string?)existingMasterRel.Attribute("Target");
            if (!string.IsNullOrEmpty(existingTarget))
            {
                return OoxmlPackageValidator.ResolveTargetPath("ppt", existingTarget);
            }
        }

        int themeNum = Math.Max(2, MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "ppt/theme/theme", ".xml") + 1);
        while (basePkg.XmlParts.ContainsKey($"ppt/theme/theme{themeNum}.xml"))
        {
            themeNum++;
        }

        string notesThemePart = $"ppt/theme/theme{themeNum}.xml";
        basePkg.XmlParts[notesThemePart] = PresentationSupportXmlWriter.BuildThemeXml(new PresentationThemeBuilder());
        basePkg.SetOverrideContentType(notesThemePart, ThemeContentType);

        int masterNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "ppt/notesMasters/notesMaster", ".xml") + 1;
        while (basePkg.XmlParts.ContainsKey($"ppt/notesMasters/notesMaster{masterNum}.xml"))
        {
            masterNum++;
        }

        string notesMasterPart = $"ppt/notesMasters/notesMaster{masterNum}.xml";
        basePkg.XmlParts[notesMasterPart] = PresentationSupportXmlWriter.BuildNotesMasterXml();
        basePkg.SetOverrideContentType(notesMasterPart, NotesMasterContentType);

        basePkg.AddRelationship(notesMasterPart, RelTheme, $"../theme/theme{themeNum}.xml");
        string masterRelId = basePkg.AddRelationship(MainPartPath, RelNotesMaster, $"notesMasters/notesMaster{masterNum}.xml");

        XElement presRoot = basePkg.GetRequiredXml(MainPartPath).Root!;
        XElement? masterIdLst = presRoot.Element(P + "notesMasterIdLst");
        if (masterIdLst is null)
        {
            masterIdLst = new XElement(P + "notesMasterIdLst");
            TemplateXmlHelpers.InsertElementInSchemaOrder(presRoot, masterIdLst, PresentationChildOrder);
        }

        masterIdLst.Add(new XElement(P + "notesMasterId", new XAttribute(R + "id", masterRelId)));
        return notesMasterPart;
    }

    private static List<(string SlidePart, string SourceSlideId)> GetOrderedSlideEntries(TemplatePackage pkg)
    {
        XDocument presDoc = pkg.GetRequiredXml(MainPartPath);
        XElement? sldIdLst = presDoc.Root?.Element(P + "sldIdLst");
        if (sldIdLst is null)
        {
            return new List<(string, string)>();
        }

        string presRelsPath = TemplatePackage.BuildRelsPath(MainPartPath);
        if (!pkg.XmlParts.TryGetValue(presRelsPath, out XDocument? presRels))
        {
            return new List<(string, string)>();
        }

        var relTargets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (XElement rel in presRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? id = (string?)rel.Attribute("Id");
            string? target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
            {
                relTargets[id] = OoxmlPackageValidator.ResolveTargetPath("ppt", target);
            }
        }

        var result = new List<(string, string)>();
        foreach (XElement sldId in sldIdLst.Elements(P + "sldId"))
        {
            string? rid = (string?)sldId.Attribute(R + "id");
            if (!string.IsNullOrEmpty(rid) && relTargets.TryGetValue(rid, out string? partPath))
            {
                result.Add((partPath, (string?)sldId.Attribute("id") ?? string.Empty));
            }
        }

        return result;
    }

    private static string? FindRelTargetByType(TemplatePackage pkg, string sourcePart, string relType)
    {
        string relsPath = TemplatePackage.BuildRelsPath(sourcePart);
        if (!pkg.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null) return null;
        string? target = (string?)relsDoc.Root.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Type"), relType, StringComparison.Ordinal) &&
                                 !string.Equals((string?)e.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            ?.Attribute("Target");
        return string.IsNullOrEmpty(target)
            ? null
            : OoxmlPackageValidator.ResolveTargetPath(OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath), target);
    }

    private static string AllocateNextPart(TemplatePackage pkg, string prefix, string suffix, ref int counter)
    {
        while (true)
        {
            string candidate = string.Create(CultureInfo.InvariantCulture, $"{prefix}{++counter}{suffix}");
            if (!pkg.XmlParts.ContainsKey(candidate) && !pkg.BinaryParts.ContainsKey(candidate))
            {
                return candidate;
            }
        }
    }

    private static uint FindMaxMasterAndLayoutId(TemplatePackage pkg)
    {
        uint max = 2147483648u;
        XElement? presRoot = pkg.GetRequiredXml(MainPartPath).Root;
        if (presRoot is not null)
        {
            foreach (XElement m in presRoot.Descendants(P + "sldMasterId"))
            {
                if (uint.TryParse((string?)m.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v) && v > max)
                    max = v;
            }
        }

        foreach (KeyValuePair<string, XDocument> kvp in pkg.XmlParts)
        {
            if (!kvp.Key.StartsWith("ppt/slideMasters/", StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                kvp.Value.Root is null)
            {
                continue;
            }

            foreach (XElement l in kvp.Value.Root.Descendants(P + "sldLayoutId"))
            {
                if (uint.TryParse((string?)l.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v) && v > max)
                    max = v;
            }
        }

        return max;
    }

    private static string ResolveBaseFirstSlideLayoutTarget(TemplatePackage basePkg, XElement baseSldIdLst)
    {
        XElement? firstSldId = baseSldIdLst.Elements(P + "sldId").FirstOrDefault();
        string? firstSlideRid = (string?)firstSldId?.Attribute(R + "id");
        if (!string.IsNullOrEmpty(firstSlideRid) &&
            basePkg.XmlParts.TryGetValue(TemplatePackage.BuildRelsPath(MainPartPath), out XDocument? presRels))
        {
            string? slideTarget = (string?)presRels.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                     string.Equals((string?)e.Attribute("Id"), firstSlideRid, StringComparison.Ordinal))
                ?.Attribute("Target");
            if (!string.IsNullOrEmpty(slideTarget))
            {
                string firstSlidePart = OoxmlPackageValidator.ResolveTargetPath("ppt", slideTarget);
                string firstSlideRelsPath = TemplatePackage.BuildRelsPath(firstSlidePart);
                if (basePkg.XmlParts.TryGetValue(firstSlideRelsPath, out XDocument? slideRels))
                {
                    string? layoutTarget = (string?)slideRels.Descendants()
                        .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                             string.Equals((string?)e.Attribute("Type"), RelSlideLayout, StringComparison.Ordinal))
                        ?.Attribute("Target");
                    if (!string.IsNullOrEmpty(layoutTarget))
                    {
                        string slideDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(firstSlideRelsPath);
                        string absLayout = OoxmlPackageValidator.ResolveTargetPath(slideDir, layoutTarget);
                        return TemplatePackage.BuildRelativeTarget("ppt/slides", absLayout);
                    }
                }
            }
        }

        string? anyExistingLayout = basePkg.XmlParts.Keys
            .Where(k => k.StartsWith("ppt/slideLayouts/slideLayout", StringComparison.OrdinalIgnoreCase) &&
                        k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        return anyExistingLayout is not null
            ? TemplatePackage.BuildRelativeTarget("ppt/slides", anyExistingLayout)
            : "../slideLayouts/slideLayout1.xml";
    }

    private static void StripSpeakerNotesFromBasePackage(TemplatePackage basePkg)
    {
        foreach ((string slidePart, _) in GetOrderedSlideEntries(basePkg))
        {
            string relsPath = TemplatePackage.BuildRelsPath(slidePart);
            if (!basePkg.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null) continue;
            foreach (XElement rel in relsDoc.Root.Elements()
                .Where(e => e.Name.LocalName == "Relationship" &&
                            string.Equals((string?)e.Attribute("Type"), RelNotesSlide, StringComparison.Ordinal))
                .ToList())
            {
                rel.Remove();
            }
        }

        List<string> notesParts = basePkg.XmlParts.Keys
            .Where(k => k.StartsWith("ppt/notesSlides/notesSlide", StringComparison.OrdinalIgnoreCase) &&
                        k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (string notesPart in notesParts)
        {
            basePkg.XmlParts.Remove(notesPart);
            basePkg.XmlParts.Remove(TemplatePackage.BuildRelsPath(notesPart));
            basePkg.RemoveOverrideContentType(notesPart);
        }
    }

    private static XElement GetOrCreateSlideIdList(XElement presRoot)
    {
        XElement? sldIdLst = presRoot.Element(P + "sldIdLst");
        if (sldIdLst is null)
        {
            sldIdLst = new XElement(P + "sldIdLst");
            TemplateXmlHelpers.InsertElementInSchemaOrder(presRoot, sldIdLst, PresentationChildOrder);
        }

        return sldIdLst;
    }

    private static uint FindMaxSlideId(XElement sldIdLst)
    {
        uint max = 255;
        foreach (XElement sldId in sldIdLst.Elements(P + "sldId"))
        {
            if (uint.TryParse((string?)sldId.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint val) &&
                val > max)
            {
                max = val;
            }
        }

        return max;
    }

    private static void UpdateAppSlideCount(TemplatePackage basePkg, int slideCount)
    {
        if (!basePkg.XmlParts.TryGetValue("docProps/app.xml", out XDocument? appDoc) || appDoc.Root is null)
        {
            return;
        }

        XElement? slidesElem = appDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "Slides");
        slidesElem?.SetValue(slideCount.ToString(CultureInfo.InvariantCulture));
    }
}
