using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Templates;

namespace Morion.Document.Presentation;

/// <summary>
/// Codec for standalone single-slide PresentationML (<c>.sldx</c>) packages,
/// supporting extraction from <c>.pptx</c>/<c>.potx</c>/<c>.ppsx</c>, wrapping back into <c>.pptx</c>,
/// and non-destructive import into an open deck.
/// </summary>
public static partial class SingleSlidePackageCodec
{
    private static readonly XNamespace P = PresentationSupportXmlWriter.P;
    private static readonly XNamespace A = PresentationSupportXmlWriter.A;
    private static readonly XNamespace R = PresentationSupportXmlWriter.R;
    private static readonly XNamespace SldxExtNs = "http://schemas.morion.document/presentationml/2026/sldx";

    private const string SldxSlideSizeExtUri = "{7D2A9B64-3E51-4F8C-A412-90B1C2D3E4F5}";

    private const string MainPart = "ppt/presentation.xml";
    private const string RelSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide";
    private const string RelSlideLayout = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout";
    private const string RelSlideMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster";
    private const string RelTheme = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";
    private const string RelNotesSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesSlide";
    private const string RelNotesMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesMaster";
    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private const string RelChart = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart";
    private const string RelCoreProps = "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties";
    internal const string RelDiagramData = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramData";

    private const string CtSlide = "application/vnd.openxmlformats-officedocument.presentationml.slide+xml";
    private const string CtSlideLayout = "application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml";
    private const string CtSlideMaster = "application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml";
    private const string CtTheme = "application/vnd.openxmlformats-officedocument.theme+xml";
    private const string CtNotesSlide = "application/vnd.openxmlformats-officedocument.presentationml.notesSlide+xml";
    private const string CtNotesMaster = "application/vnd.openxmlformats-officedocument.presentationml.notesMaster+xml";
    private const string CtChart = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";

    internal static readonly string[] PresOrder =
    [
        "sldMasterIdLst", "notesMasterIdLst", "handoutMasterIdLst", "sldIdLst",
        "sldSz", "notesSz", "smartTags", "embeddedFontLst", "custShowLst",
        "photoAlbum", "custDataLst", "kinsoku", "defaultTextStyle",
        "modifyVerifier", "extLst"
    ];

    internal static readonly string[] SlideMasterOrder =
    [
        "cSld", "clrMap", "sldLayoutIdLst", "transition", "timing", "hf", "txStyles", "extLst"
    ];

    /// <summary>
    /// Extracts a single 1-based slide and all its referenced non-macro assets (layout, master, theme,
    /// notes, images, charts, audio/video, SmartArt diagrams, comments, tags, and theme overrides) into a <c>.sldx</c> package.
    /// </summary>
    public static byte[] ExportSlide(byte[] presentationBytes, int slide1Based)
    {
        ArgumentNullException.ThrowIfNull(presentationBytes);
        TemplatePackage srcPkg = TemplatePackage.Open(presentationBytes, MainPart);
        EnsureNoMacros(srcPkg);

        XDocument presDoc = srcPkg.GetRequiredXml(MainPart);
        List<XElement> slideIds = presDoc.Root?.Element(P + "sldIdLst")?.Elements(P + "sldId").ToList() ?? [];
        if (slide1Based < 1 || slide1Based > slideIds.Count)
            throw new ArgumentOutOfRangeException(nameof(slide1Based), $"Slide index {slide1Based} is out of range (1..{slideIds.Count}).");

        string presRelId = (string?)slideIds[slide1Based - 1].Attribute(R + "id")
            ?? throw new InvalidDataException("Slide entry is missing r:id attribute.");
        string srcSlidePart = FindRelTarget(srcPkg, MainPart, "Id", presRelId, StringComparison.Ordinal)
            ?? throw new InvalidDataException($"Presentation relationship '{presRelId}' was not found.");

        var dst = new OpcPackageWriter();
        const string dstSlidePart = "ppt/slides/slide1.xml";
        dst.AddRelationship(string.Empty, RelSlide, dstSlidePart);

        if (srcPkg.XmlParts.TryGetValue("docProps/core.xml", out XDocument? coreDoc))
        {
            dst.AddXmlPart("docProps/core.xml", new XDocument(coreDoc), "application/vnd.openxmlformats-package.core-properties+xml");
            dst.AddRelationship(string.Empty, RelCoreProps, "docProps/core.xml");
        }

        var slideDoc = new XDocument(srcPkg.GetRequiredXml(srcSlidePart));
        EmbedSlideSizeExtension(slideDoc.Root, presDoc.Root?.Element(P + "sldSz"));

        int mediaCounter = 0;
        int chartCounter = 0;
        int genericCounter = 0;
        var copiedPartMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string? srcLayoutPart = ExportLayoutMasterAndTheme(srcPkg, dst, srcSlidePart, copiedPartMap, ref mediaCounter, ref genericCounter);
        bool addedLayoutRel = false;
        bool hasLegacyComments = false;
        bool hasModernComments = false;

        string srcRelsPath = TemplatePackage.BuildRelsPath(srcSlidePart);
        string srcSlideDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcRelsPath);
        if (srcPkg.XmlParts.TryGetValue(srcRelsPath, out XDocument? srcRels) && srcRels.Root is not null)
        {
            foreach (XElement rel in srcRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                string id = (string?)rel.Attribute("Id") ?? string.Empty;
                string type = (string?)rel.Attribute("Type") ?? string.Empty;
                string target = (string?)rel.Attribute("Target") ?? string.Empty;
                bool isExt = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(type) || string.IsNullOrEmpty(target)) continue;

                if (isExt)
                {
                    dst.AddRelationshipWithId(dstSlidePart, id, type, target, isExternal: true);
                }
                else if (string.Equals(type, RelSlideLayout, StringComparison.Ordinal))
                {
                    dst.AddRelationshipWithId(dstSlidePart, id, RelSlideLayout, "../slideLayouts/slideLayout1.xml");
                    addedLayoutRel = true;
                }
                else if (string.Equals(type, RelImage, StringComparison.Ordinal))
                {
                    string srcMedia = OoxmlPackageValidator.ResolveTargetPath(srcSlideDir, target);
                    if (srcPkg.BinaryParts.TryGetValue(srcMedia, out byte[]? imgBytes))
                    {
                        string dstMedia = CopyMediaToWriterDedup(dst, imgBytes, srcMedia, copiedPartMap, ref mediaCounter);
                        dst.AddRelationshipWithId(dstSlidePart, id, RelImage, TemplatePackage.BuildRelativeTarget("ppt/slides", dstMedia));
                    }
                }
                else if (string.Equals(type, RelChart, StringComparison.Ordinal))
                {
                    string srcChart = OoxmlPackageValidator.ResolveTargetPath(srcSlideDir, target);
                    if (srcPkg.XmlParts.ContainsKey(srcChart))
                    {
                        string dstChart = CopyChartToWriter(srcPkg, dst, srcChart, copiedPartMap, ref chartCounter, ref mediaCounter, ref genericCounter);
                        dst.AddRelationshipWithId(dstSlidePart, id, RelChart, TemplatePackage.BuildRelativeTarget("ppt/slides", dstChart));
                    }
                }
                else if (string.Equals(type, RelNotesSlide, StringComparison.Ordinal))
                {
                    string srcNotes = OoxmlPackageValidator.ResolveTargetPath(srcSlideDir, target);
                    if (srcPkg.XmlParts.ContainsKey(srcNotes))
                    {
                        ExportNotesHierarchy(srcPkg, dst, srcNotes, copiedPartMap, ref mediaCounter, ref genericCounter);
                        dst.AddRelationshipWithId(dstSlidePart, id, RelNotesSlide, "../notesSlides/notesSlide1.xml");
                    }
                }
                else if (string.Equals(type, RelSlide, StringComparison.Ordinal))
                {
                    string resolvedTarget = OoxmlPackageValidator.ResolveTargetPath(srcSlideDir, target);
                    if (string.Equals(resolvedTarget, srcSlidePart, StringComparison.OrdinalIgnoreCase))
                        dst.AddRelationshipWithId(dstSlidePart, id, RelSlide, "slide1.xml");
                    else
                        RemoveHyperlinksByRelId(slideDoc.Root!, id);
                }
                else
                {
                    string resolvedTarget = OoxmlPackageValidator.ResolveTargetPath(srcSlideDir, target);
                    if (IsPresentationOrOtherSlidePart(resolvedTarget, srcSlidePart))
                    {
                        RemoveHyperlinksByRelId(slideDoc.Root!, id);
                        continue;
                    }

                    if (OoxmlFormatCatalog.IsMacroPartName(resolvedTarget))
                        throw new NotSupportedException($"Macro part '{resolvedTarget}' cannot be exported to .sldx.");

                    if (srcPkg.XmlParts.ContainsKey(resolvedTarget) || srcPkg.BinaryParts.ContainsKey(resolvedTarget))
                    {
                        string dstPart = CopyArbitraryPartRecursiveToWriter(
                            srcPkg, dst, resolvedTarget, srcSlidePart, copiedPartMap, ref mediaCounter, ref genericCounter);
                        dst.AddRelationshipWithId(dstSlidePart, id, type, TemplatePackage.BuildRelativeTarget("ppt/slides", dstPart));

                        if (string.Equals(type, PresentationEnterpriseXmlWriter.RelComments, StringComparison.Ordinal))
                            hasLegacyComments = true;
                        else if (string.Equals(type, PresentationEnterpriseXmlWriter.RelModernComments, StringComparison.Ordinal))
                            hasModernComments = true;
                    }
                    else
                    {
                        RemoveHyperlinksByRelId(slideDoc.Root!, id);
                    }
                }
            }
        }

        if (hasLegacyComments)
        {
            string? authorsPart = FindRelTarget(srcPkg, MainPart, "Type", PresentationEnterpriseXmlWriter.RelCommentAuthors, StringComparison.Ordinal)
                ?? (srcPkg.XmlParts.ContainsKey("ppt/commentAuthors.xml") ? "ppt/commentAuthors.xml" : null);
            if (!string.IsNullOrEmpty(authorsPart) && srcPkg.XmlParts.TryGetValue(authorsPart, out XDocument? authorsDoc))
            {
                dst.AddXmlPart("ppt/commentAuthors.xml", new XDocument(authorsDoc), PresentationEnterpriseXmlWriter.CtCommentAuthors);
            }
        }

        if (hasModernComments)
        {
            string? modernAuthorsPart = FindRelTarget(srcPkg, MainPart, "Type", PresentationEnterpriseXmlWriter.RelModernAuthors, StringComparison.Ordinal)
                ?? (srcPkg.XmlParts.ContainsKey("ppt/authors.xml") ? "ppt/authors.xml" : null);
            if (!string.IsNullOrEmpty(modernAuthorsPart) && srcPkg.XmlParts.TryGetValue(modernAuthorsPart, out XDocument? modernAuthorsDoc))
            {
                dst.AddXmlPart("ppt/authors.xml", new XDocument(modernAuthorsDoc), PresentationEnterpriseXmlWriter.CtModernAuthors);
            }
        }

        if (!addedLayoutRel && !string.IsNullOrEmpty(srcLayoutPart))
            dst.AddRelationship(dstSlidePart, RelSlideLayout, "../slideLayouts/slideLayout1.xml");

        dst.AddXmlPart(dstSlidePart, slideDoc, CtSlide);
        return dst.ToBytes();
    }

    /// <summary>Exports a single 1-based slide from a presentation file on disk to a standalone <c>.sldx</c> file.</summary>
    public static void ExportSlideToFile(string presentationPath, int slide1Based, string outputSldxPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presentationPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputSldxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(presentationPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputSldxPath);
        WriteBytesEnsureDir(outputSldxPath, ExportSlide(File.ReadAllBytes(presentationPath), slide1Based));
    }

    /// <summary>
    /// Converts a standalone <c>.sldx</c> package back into a valid <c>.pptx</c> presentation while preserving
    /// its original slide dimensions, custom <c>slideMaster</c>, <c>slideLayout</c>, <c>theme</c>, and all slide assets.
    /// </summary>
    public static byte[] ConvertSldxToPptx(byte[] sldxBytes)
    {
        ArgumentNullException.ThrowIfNull(sldxBytes);
        (TemplatePackage sldxPkg, string srcSlidePart) = OpenSldxPackage(sldxBytes);
        TemplatePackage deckPkg = TemplatePackage.Open(new PresentationBuilder().ToBytes(), MainPart);
        XElement presRoot = deckPkg.GetRequiredXml(MainPart).Root
            ?? throw new InvalidDataException("Bootstrap ppt/presentation.xml is missing root element.");
        List<XElement> bootstrapSlideIds = presRoot.Element(P + "sldIdLst")?.Elements(P + "sldId").ToList() ?? [];

        if (sldxPkg.XmlParts.TryGetValue("docProps/core.xml", out XDocument? sldxCore))
            deckPkg.XmlParts["docProps/core.xml"] = new XDocument(sldxCore);

        if (TryReadSldxSlideSize(sldxPkg.GetRequiredXml(srcSlidePart).Root, out long cx, out long cy, out string? sizeType))
        {
            XElement? sldSz = presRoot.Element(P + "sldSz");
            if (sldSz is null)
            {
                sldSz = new XElement(P + "sldSz");
                TemplateXmlHelpers.InsertElementInSchemaOrder(presRoot, sldSz, PresOrder);
            }

            sldSz.SetAttributeValue("cx", cx.ToString(CultureInfo.InvariantCulture));
            sldSz.SetAttributeValue("cy", cy.ToString(CultureInfo.InvariantCulture));
            sldSz.SetAttributeValue("type", string.IsNullOrWhiteSpace(sizeType) ? null : sizeType);
        }

        foreach (XElement syntheticSldId in bootstrapSlideIds)
        {
            RemoveSlideEntryAndPart(deckPkg, syntheticSldId);
        }

        RestoreSldxMasterLayoutAndTheme(sldxPkg, srcSlidePart, deckPkg);

        ImportSlideIntoPackage(deckPkg, sldxBytes, insertAt1Based: null, forcedLayoutPart: "ppt/slideLayouts/slideLayout1.xml");

        if (deckPkg.XmlParts.TryGetValue("docProps/app.xml", out XDocument? appDoc) && appDoc.Root is not null)
        {
            int remainingSlides = presRoot.Element(P + "sldIdLst")?.Elements(P + "sldId").Count() ?? 0;
            appDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "Slides")
                ?.SetValue(remainingSlides.ToString(CultureInfo.InvariantCulture));
        }

        return deckPkg.ToBytes();
    }

    /// <summary>Converts a standalone <c>.sldx</c> file on disk back into a valid <c>.pptx</c> file.</summary>
    public static void ConvertSldxToPptxFile(string sldxPath, string outputPptxPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sldxPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPptxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(sldxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPptxPath);
        WriteBytesEnsureDir(outputPptxPath, ConvertSldxToPptx(File.ReadAllBytes(sldxPath)));
    }

    internal static void ImportSlideIntoPackage(TemplatePackage targetDeckPkg, byte[] sldxBytes, int? insertAt1Based = null) =>
        ImportSlideIntoPackage(targetDeckPkg, sldxBytes, insertAt1Based, forcedLayoutPart: null);

    internal static void ImportSlideIntoPackage(
        TemplatePackage targetDeckPkg,
        byte[] sldxBytes,
        int? insertAt1Based,
        string? forcedLayoutPart)
    {
        ArgumentNullException.ThrowIfNull(targetDeckPkg);
        ArgumentNullException.ThrowIfNull(sldxBytes);

        (TemplatePackage sldxPkg, string srcSlidePart) = OpenSldxPackage(sldxBytes);
        XElement presRoot = targetDeckPkg.GetRequiredXml(MainPart).Root
            ?? throw new InvalidDataException("ppt/presentation.xml is missing root element.");
        XElement sldIdLst = GetOrCreateSlideIdList(presRoot);
        List<XElement> slideIds = sldIdLst.Elements(P + "sldId").ToList();

        int targetPos = insertAt1Based ?? (slideIds.Count + 1);
        if (targetPos < 1 || targetPos > slideIds.Count + 1)
            throw new ArgumentOutOfRangeException(nameof(insertAt1Based), $"Insert position {targetPos} is out of range (1..{slideIds.Count + 1}).");

        int nextSlideNum = FindNextUnusedPartNumber(targetDeckPkg, "ppt/slides/slide", ".xml");
        string newSlidePart = string.Create(CultureInfo.InvariantCulture, $"ppt/slides/slide{nextSlideNum}.xml");
        var slideDoc = new XDocument(sldxPkg.GetRequiredXml(srcSlidePart));
        StripSlideSizeExtension(slideDoc.Root);
        targetDeckPkg.XmlParts[newSlidePart] = slideDoc;
        targetDeckPkg.SetOverrideContentType(newSlidePart, CtSlide);

        string existingLayout = !string.IsNullOrEmpty(forcedLayoutPart) && targetDeckPkg.XmlParts.ContainsKey(forcedLayoutPart)
            ? forcedLayoutPart
            : ResolveMatchingSlideLayout(sldxPkg, srcSlidePart, targetDeckPkg);
        targetDeckPkg.AddRelationship(newSlidePart, RelSlideLayout, TemplatePackage.BuildRelativeTarget("ppt/slides", existingLayout));

        var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var unmappedOldRids = new HashSet<string>(StringComparer.Ordinal);
        var copiedPartMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<int, int>? legacyAuthorMap = null;
        Dictionary<string, string>? modernAuthorMap = null;
        HashSet<string>? existingModernCommentIds = null;
        List<string>? copiedDiagramDataParts = null;

        string srcRelsPath = TemplatePackage.BuildRelsPath(srcSlidePart);
        string srcSlideDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcRelsPath);
        if (sldxPkg.XmlParts.TryGetValue(srcRelsPath, out XDocument? srcRels) && srcRels.Root is not null)
        {
            foreach (XElement rel in srcRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                string oldRid = (string?)rel.Attribute("Id") ?? string.Empty;
                string type = (string?)rel.Attribute("Type") ?? string.Empty;
                string target = (string?)rel.Attribute("Target") ?? string.Empty;
                bool isExt = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
                if (string.IsNullOrEmpty(oldRid) || string.IsNullOrEmpty(type) || string.IsNullOrEmpty(target) ||
                    string.Equals(type, RelSlideLayout, StringComparison.Ordinal))
                    continue;

                string? newRid = null;
                if (isExt)
                {
                    newRid = targetDeckPkg.AddRelationship(newSlidePart, type, target, isExternal: true);
                }
                else if (string.Equals(type, RelImage, StringComparison.Ordinal))
                {
                    string srcMedia = OoxmlPackageValidator.ResolveTargetPath(srcSlideDir, target);
                    if (sldxPkg.BinaryParts.TryGetValue(srcMedia, out byte[]? imgBytes))
                    {
                        string dstMedia = CopyMediaToTemplatePackageDedup(targetDeckPkg, imgBytes, srcMedia, copiedPartMap);
                        newRid = targetDeckPkg.AddRelationship(newSlidePart, RelImage, TemplatePackage.BuildRelativeTarget("ppt/slides", dstMedia));
                    }
                }
                else if (string.Equals(type, RelChart, StringComparison.Ordinal))
                {
                    string srcChart = OoxmlPackageValidator.ResolveTargetPath(srcSlideDir, target);
                    if (sldxPkg.XmlParts.ContainsKey(srcChart))
                        newRid = targetDeckPkg.AddRelationship(newSlidePart, RelChart,
                            TemplatePackage.BuildRelativeTarget("ppt/slides", CopyChartToTemplatePackage(sldxPkg, targetDeckPkg, srcChart)));
                }
                else if (string.Equals(type, RelNotesSlide, StringComparison.Ordinal))
                {
                    string srcNotes = OoxmlPackageValidator.ResolveTargetPath(srcSlideDir, target);
                    if (sldxPkg.XmlParts.TryGetValue(srcNotes, out XDocument? notesDoc))
                    {
                        string notesMaster = EnsureNotesMasterExists(targetDeckPkg);
                        int noteNum = FindNextUnusedPartNumber(targetDeckPkg, "ppt/notesSlides/notesSlide", ".xml");
                        string dstNotes = string.Create(CultureInfo.InvariantCulture, $"ppt/notesSlides/notesSlide{noteNum}.xml");
                        var clonedNotesDoc = new XDocument(notesDoc);
                        targetDeckPkg.XmlParts[dstNotes] = clonedNotesDoc;
                        targetDeckPkg.SetOverrideContentType(dstNotes, CtNotesSlide);
                        targetDeckPkg.AddRelationship(dstNotes, RelNotesMaster, TemplatePackage.BuildRelativeTarget("ppt/notesSlides", notesMaster));
                        targetDeckPkg.AddRelationship(dstNotes, RelSlide, TemplatePackage.BuildRelativeTarget("ppt/notesSlides", newSlidePart));
                        CopyPartNonStructuralRelsToTemplatePackage(sldxPkg, targetDeckPkg, srcNotes, dstNotes, clonedNotesDoc, copiedPartMap, srcSlidePart, newSlidePart);
                        newRid = targetDeckPkg.AddRelationship(newSlidePart, RelNotesSlide, TemplatePackage.BuildRelativeTarget("ppt/slides", dstNotes));
                    }
                }
                else if (string.Equals(type, RelSlide, StringComparison.Ordinal))
                {
                    newRid = targetDeckPkg.AddRelationship(newSlidePart, RelSlide, $"slide{nextSlideNum}.xml");
                }
                else if (string.Equals(type, PresentationEnterpriseXmlWriter.RelComments, StringComparison.Ordinal))
                {
                    string srcComments = OoxmlPackageValidator.ResolveTargetPath(srcSlideDir, target);
                    if (sldxPkg.XmlParts.TryGetValue(srcComments, out XDocument? srcCommentDoc))
                    {
                        legacyAuthorMap ??= MergeLegacyCommentAuthors(sldxPkg, targetDeckPkg);
                        int commentNum = FindNextUnusedPartNumber(targetDeckPkg, "ppt/comments/comment", ".xml");
                        string dstComments = string.Create(CultureInfo.InvariantCulture, $"ppt/comments/comment{commentNum}.xml");
                        var clonedComments = new XDocument(srcCommentDoc);
                        RemapLegacyCommentAuthorIds(clonedComments, legacyAuthorMap, targetDeckPkg);
                        targetDeckPkg.XmlParts[dstComments] = clonedComments;
                        targetDeckPkg.SetOverrideContentType(dstComments, PresentationEnterpriseXmlWriter.CtComments);
                        newRid = targetDeckPkg.AddRelationship(newSlidePart, type, TemplatePackage.BuildRelativeTarget("ppt/slides", dstComments));
                    }
                }
                else if (string.Equals(type, PresentationEnterpriseXmlWriter.RelModernComments, StringComparison.Ordinal))
                {
                    string srcModern = OoxmlPackageValidator.ResolveTargetPath(srcSlideDir, target);
                    if (sldxPkg.XmlParts.TryGetValue(srcModern, out XDocument? srcModernDoc))
                    {
                        modernAuthorMap ??= MergeModernCommentAuthors(sldxPkg, targetDeckPkg);
                        int modernNum = FindNextUnusedPartNumber(targetDeckPkg, "ppt/comments/modernComment", ".xml");
                        string dstModern = string.Create(CultureInfo.InvariantCulture, $"ppt/comments/modernComment{modernNum}.xml");
                        var clonedModern = new XDocument(srcModernDoc);
                        RemapModernCommentAuthorIds(clonedModern, modernAuthorMap);
                        existingModernCommentIds ??= CollectExistingModernCommentIds(targetDeckPkg);
                        DeduplicateModernCommentIds(clonedModern, existingModernCommentIds);
                        targetDeckPkg.XmlParts[dstModern] = clonedModern;
                        targetDeckPkg.SetOverrideContentType(dstModern, PresentationEnterpriseXmlWriter.CtModernComments);
                        newRid = targetDeckPkg.AddRelationship(newSlidePart, type, TemplatePackage.BuildRelativeTarget("ppt/slides", dstModern));
                    }
                }
                else
                {
                    string resolved = OoxmlPackageValidator.ResolveTargetPath(srcSlideDir, target);
                    if (!IsPresentationOrOtherSlidePart(resolved, srcSlidePart) &&
                        !OoxmlFormatCatalog.IsMacroPartName(resolved) &&
                        (sldxPkg.XmlParts.ContainsKey(resolved) || sldxPkg.BinaryParts.ContainsKey(resolved)))
                    {
                        string dstPart = CopyArbitraryPartRecursiveToTemplatePackage(
                            sldxPkg, targetDeckPkg, resolved, copiedPartMap, srcSlidePart, newSlidePart);
                        if (string.Equals(type, RelDiagramData, StringComparison.Ordinal))
                        {
                            (copiedDiagramDataParts ??= new List<string>(2)).Add(dstPart);
                        }

                        newRid = targetDeckPkg.AddRelationship(newSlidePart, type, TemplatePackage.BuildRelativeTarget("ppt/slides", dstPart));
                    }
                    else
                    {
                        unmappedOldRids.Add(oldRid);
                    }
                }

                if (!string.IsNullOrEmpty(newRid)) ridMap[oldRid] = newRid;
            }
        }

        if (slideDoc.Root is not null)
        {
            foreach (string unmapped in unmappedOldRids)
            {
                RemoveHyperlinksByRelId(slideDoc.Root, unmapped);
            }

            if (ridMap.Count > 0)
            {
                RemapRelIdsSinglePass(slideDoc.Root, ridMap);
            }
        }

        if (ridMap.Count > 0 && copiedDiagramDataParts is not null)
        {
            RemapDiagramDataModelExtRelIds(targetDeckPkg, copiedDiagramDataParts, ridMap);
        }

        string presRelId = targetDeckPkg.AddRelationship(MainPart, RelSlide, string.Create(CultureInfo.InvariantCulture, $"slides/slide{nextSlideNum}.xml"));
        uint maxId = slideIds.Select(s => uint.TryParse((string?)s.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v) ? v : 255u)
                             .DefaultIfEmpty(255u).Max();
        var newSldId = new XElement(P + "sldId",
            new XAttribute("id", (maxId + 1).ToString(CultureInfo.InvariantCulture)),
            new XAttribute(R + "id", presRelId));

        if (targetPos - 1 >= slideIds.Count) sldIdLst.Add(newSldId);
        else slideIds[targetPos - 1].AddBeforeSelf(newSldId);

        if (targetDeckPkg.XmlParts.TryGetValue("docProps/app.xml", out XDocument? appDoc) && appDoc.Root is not null)
            appDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "Slides")?.SetValue((slideIds.Count + 1).ToString(CultureInfo.InvariantCulture));
    }

    internal static string? FindSldxSlidePart(Dictionary<string, XDocument> xmlDocs)
    {
        if (xmlDocs.TryGetValue("_rels/.rels", out XDocument? rootRels))
        {
            string? target = rootRels.Descendants().Where(e => e.Name.LocalName == "Relationship")
                .FirstOrDefault(e => string.Equals((string?)e.Attribute("Type"), RelSlide, StringComparison.Ordinal))
                ?.Attribute("Target")?.Value;
            if (!string.IsNullOrEmpty(target)) return OoxmlPackageValidator.ResolveTargetPath(string.Empty, target);
        }

        return xmlDocs.Keys
            .Where(k => k.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    private static (TemplatePackage Pkg, string SlidePart) OpenSldxPackage(byte[] sldxBytes)
    {
        TemplatePackage pkg = TemplatePackage.Open(sldxBytes, "[Content_Types].xml");
        EnsureNoMacros(pkg);
        string? slidePart = FindSldxSlidePart(pkg.XmlParts);
        if (string.IsNullOrEmpty(slidePart) || !pkg.XmlParts.ContainsKey(slidePart))
            throw new InvalidDataException("Package is not a valid single-slide (.sldx) package.");
        return (pkg, slidePart);
    }

    private static void EnsureNoMacros(TemplatePackage pkg)
    {
        pkg.XmlParts.TryGetValue("[Content_Types].xml", out XDocument? ctDoc);
        if (OoxmlFormatCatalog.HasMacroParts(pkg.XmlParts.Keys.Concat(pkg.BinaryParts.Keys), ctDoc))
            throw new NotSupportedException("Macro-enabled PresentationML packages are strictly prohibited.");
    }

    private static string ExportLayoutMasterAndTheme(
        TemplatePackage srcPkg,
        OpcPackageWriter dst,
        string srcSlidePart,
        Dictionary<string, string> copiedPartMap,
        ref int mediaCounter,
        ref int genericCounter)
    {
        string? srcLayoutPart = FindRelTarget(srcPkg, srcSlidePart, "Type", RelSlideLayout, StringComparison.Ordinal)
            ?? srcPkg.XmlParts.Keys.FirstOrDefault(k => k.StartsWith("ppt/slideLayouts/slideLayout", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));

        XDocument layoutDoc = srcLayoutPart is not null && srcPkg.XmlParts.TryGetValue(srcLayoutPart, out XDocument? ld)
            ? new XDocument(ld) : PresentationSupportXmlWriter.BuildSlideLayoutXml();
        dst.AddXmlPart("ppt/slideLayouts/slideLayout1.xml", layoutDoc, CtSlideLayout);
        dst.AddRelationship("ppt/slideLayouts/slideLayout1.xml", RelSlideMaster, "../slideMasters/slideMaster1.xml");

        if (srcLayoutPart is not null)
        {
            CopyPartNonStructuralRelsToWriter(srcPkg, dst, srcLayoutPart, "ppt/slideLayouts/slideLayout1.xml", layoutDoc, srcSlidePart, copiedPartMap, ref mediaCounter, ref genericCounter);
        }

        string? srcMasterPart = (srcLayoutPart is not null ? FindRelTarget(srcPkg, srcLayoutPart, "Type", RelSlideMaster, StringComparison.Ordinal) : null)
            ?? srcPkg.XmlParts.Keys.FirstOrDefault(k => k.StartsWith("ppt/slideMasters/slideMaster", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));

        XDocument masterDoc = srcMasterPart is not null && srcPkg.XmlParts.TryGetValue(srcMasterPart, out XDocument? md)
            ? new XDocument(md) : PresentationSupportXmlWriter.BuildSlideMasterXml("rId1");

        if (srcMasterPart is not null)
        {
            CopyPartNonStructuralRelsToWriter(srcPkg, dst, srcMasterPart, "ppt/slideMasters/slideMaster1.xml", masterDoc, srcSlidePart, copiedPartMap, ref mediaCounter, ref genericCounter);
        }

        string masterLayoutRid = dst.AddRelationship("ppt/slideMasters/slideMaster1.xml", RelSlideLayout, "../slideLayouts/slideLayout1.xml");
        dst.AddRelationship("ppt/slideMasters/slideMaster1.xml", RelTheme, "../theme/theme1.xml");

        if (masterDoc.Root?.Element(P + "sldLayoutIdLst") is { } layoutIdLst)
        {
            layoutIdLst.RemoveNodes();
            layoutIdLst.Add(new XElement(P + "sldLayoutId", new XAttribute("id", "2147483649"), new XAttribute(R + "id", masterLayoutRid)));
        }

        dst.AddXmlPart("ppt/slideMasters/slideMaster1.xml", masterDoc, CtSlideMaster);

        string? srcThemePart = (srcMasterPart is not null ? FindRelTarget(srcPkg, srcMasterPart, "Type", RelTheme, StringComparison.Ordinal) : null)
            ?? srcPkg.XmlParts.Keys.FirstOrDefault(k => k.StartsWith("ppt/theme/theme", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
        XDocument themeDoc = srcThemePart is not null && srcPkg.XmlParts.TryGetValue(srcThemePart, out XDocument? td)
            ? new XDocument(td) : PresentationSupportXmlWriter.BuildThemeXml(new PresentationThemeBuilder());
        if (srcThemePart is not null)
        {
            CopyPartNonStructuralRelsToWriter(srcPkg, dst, srcThemePart, "ppt/theme/theme1.xml", themeDoc, srcSlidePart, copiedPartMap, ref mediaCounter, ref genericCounter);
        }

        dst.AddXmlPart("ppt/theme/theme1.xml", themeDoc, CtTheme);
        return srcLayoutPart ?? "ppt/slideLayouts/slideLayout1.xml";
    }

    private static void ExportNotesHierarchy(
        TemplatePackage srcPkg,
        OpcPackageWriter dst,
        string srcNotesPart,
        Dictionary<string, string> copiedPartMap,
        ref int mediaCounter,
        ref int genericCounter)
    {
        var notesDoc = new XDocument(srcPkg.GetRequiredXml(srcNotesPart));
        dst.AddRelationship("ppt/notesSlides/notesSlide1.xml", RelNotesMaster, "../notesMasters/notesMaster1.xml");
        dst.AddRelationship("ppt/notesSlides/notesSlide1.xml", RelSlide, "../slides/slide1.xml");
        CopyPartNonStructuralRelsToWriter(srcPkg, dst, srcNotesPart, "ppt/notesSlides/notesSlide1.xml", notesDoc, string.Empty, copiedPartMap, ref mediaCounter, ref genericCounter);
        dst.AddXmlPart("ppt/notesSlides/notesSlide1.xml", notesDoc, CtNotesSlide);

        string? srcNotesMaster = FindRelTarget(srcPkg, srcNotesPart, "Type", RelNotesMaster, StringComparison.Ordinal);
        XDocument notesMasterDoc = srcNotesMaster is not null && srcPkg.XmlParts.TryGetValue(srcNotesMaster, out XDocument? nmd)
            ? new XDocument(nmd) : PresentationSupportXmlWriter.BuildNotesMasterXml();
        if (srcNotesMaster is not null)
        {
            CopyPartNonStructuralRelsToWriter(srcPkg, dst, srcNotesMaster, "ppt/notesMasters/notesMaster1.xml", notesMasterDoc, string.Empty, copiedPartMap, ref mediaCounter, ref genericCounter);
        }
        dst.AddXmlPart("ppt/notesMasters/notesMaster1.xml", notesMasterDoc, CtNotesMaster);

        string? srcNotesTheme = srcNotesMaster is not null ? FindRelTarget(srcPkg, srcNotesMaster, "Type", RelTheme, StringComparison.Ordinal) : null;
        XDocument notesThemeDoc = srcNotesTheme is not null && srcPkg.XmlParts.TryGetValue(srcNotesTheme, out XDocument? ntd)
            ? new XDocument(ntd) : PresentationSupportXmlWriter.BuildThemeXml(new PresentationThemeBuilder());
        if (srcNotesTheme is not null)
        {
            CopyPartNonStructuralRelsToWriter(srcPkg, dst, srcNotesTheme, "ppt/theme/theme2.xml", notesThemeDoc, string.Empty, copiedPartMap, ref mediaCounter, ref genericCounter);
        }

        dst.AddXmlPart("ppt/theme/theme2.xml", notesThemeDoc, CtTheme);
        dst.AddRelationship("ppt/notesMasters/notesMaster1.xml", RelTheme, "../theme/theme2.xml");
    }

    private static void RemoveSlideEntryAndPart(TemplatePackage pkg, XElement sldIdElement)
    {
        string? relId = (string?)sldIdElement.Attribute(R + "id");
        sldIdElement.Remove();
        if (string.IsNullOrEmpty(relId)) return;

        string presRelsPath = TemplatePackage.BuildRelsPath(MainPart);
        if (!pkg.XmlParts.TryGetValue(presRelsPath, out XDocument? presRels) || presRels.Root is null) return;

        XElement? relElem = presRels.Root.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Id"), relId, StringComparison.Ordinal));
        if (relElem is null) return;

        string? target = (string?)relElem.Attribute("Target");
        relElem.Remove();
        if (string.IsNullOrEmpty(target)) return;

        string slidePart = OoxmlPackageValidator.ResolveTargetPath(
            OoxmlPackageValidator.ResolveSourceDirectoryForRels(presRelsPath), target);
        pkg.XmlParts.Remove(slidePart);
        pkg.XmlParts.Remove(TemplatePackage.BuildRelsPath(slidePart));
        pkg.RemoveOverrideContentType(slidePart);
    }
}
