using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Core;
using Morion.Document.Equations;
using Morion.Document.Templates;

namespace Morion.Document.Presentation;

/// <summary>
/// Structured PresentationML (<c>.pptx</c> / <c>.potx</c> / <c>.ppsx</c> / <c>.sldx</c>) reader
/// returning a strongly typed <see cref="PresentationReadDocument"/> DOM with full
/// <c>slide -&gt; slideLayout -&gt; slideMaster</c> placeholder inheritance resolution.
/// </summary>
public static partial class PresentationReader
{
    private static readonly XNamespace P = PresentationSupportXmlWriter.P;
    private static readonly XNamespace A = PresentationSupportXmlWriter.A;
    private static readonly XNamespace R = PresentationSupportXmlWriter.R;
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private const double EmusPerInch = OoxmlUnits.EmusPerInch;
    private const double EmusPerPt = 12700.0;

    private readonly record struct GroupEmuTransform(
        double OffX,
        double OffY,
        double ScaleX,
        double ScaleY,
        double ChOffX,
        double ChOffY)
    {
        public static GroupEmuTransform Identity => new(0.0, 0.0, 1.0, 1.0, 0.0, 0.0);
        public double MapX(double rawX) => OffX + ((rawX - ChOffX) * ScaleX);
        public double MapY(double rawY) => OffY + ((rawY - ChOffY) * ScaleY);
        public double MapW(double rawW) => rawW * ScaleX;
        public double MapH(double rawH) => rawH * ScaleY;
    }

    /// <summary>Reads a PresentationML package from disk into a structured <see cref="PresentationReadDocument"/> DOM.</summary>
    public static PresentationReadDocument Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        return Read(File.ReadAllBytes(path));
    }

    /// <summary>Reads a PresentationML package from raw bytes into a structured <see cref="PresentationReadDocument"/> DOM.</summary>
    public static PresentationReadDocument Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        byte[] packageBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(bytes);

        var xmlDocs = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        var partNames = new List<string>();
        long totalUncompressed = 0;

        byte[]? thumbnailBytes = null;
        using (var ms = new MemoryStream(packageBytes, writable: false))
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
                if (string.IsNullOrEmpty(norm) || norm.EndsWith('/')) continue;
                partNames.Add(norm);
                if (norm.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                    norm.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
                {
                    using Stream s = entry.Open();
                    xmlDocs[norm] = OoxmlXmlSecurity.LoadSecureXDocumentBounded(s, ref totalUncompressed, norm);
                }
            }

            thumbnailBytes = OoxmlThumbnailCodec.ReadThumbnail(archive);
        }

        if (OoxmlFormatCatalog.HasMacroParts(partNames, xmlDocs.GetValueOrDefault("[Content_Types].xml")))
        {
            throw new NotSupportedException("Macro-enabled PresentationML packages are not supported.");
        }

        return ReadFromXmlParts(xmlDocs, thumbnailBytes);
    }

    /// <summary>Reads a PresentationML package from a stream into a structured <see cref="PresentationReadDocument"/> DOM.</summary>
    public static PresentationReadDocument Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Read(FlatOpcXmlConverter.ReadStreamBytes(stream));
    }

    internal static PresentationReadDocument ReadFromXmlParts(Dictionary<string, XDocument> xmlDocs, byte[]? thumbnailBytes = null)
    {
        bool hasPres = xmlDocs.TryGetValue("ppt/presentation.xml", out XDocument? presDoc) && presDoc.Root is not null;
        string? sldxPart = hasPres ? null : SingleSlidePackageCodec.FindSldxSlidePart(xmlDocs);
        if (!hasPres && (sldxPart is null || !xmlDocs.ContainsKey(sldxPart)))
        {
            throw new InvalidDataException("Package is missing required PresentationML part 'ppt/presentation.xml'.");
        }

        double slideW = 13.333333;
        double slideH = 7.5;
        string? slideSizeType = null;
        if (hasPres)
        {
            XElement? sldSz = presDoc!.Root!.Elements().FirstOrDefault(e => e.Name.LocalName == "sldSz");
            if (sldSz is not null)
            {
                if (long.TryParse((string?)sldSz.Attribute("cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cx) && cx > 0)
                {
                    slideW = Math.Round(cx / EmusPerInch, 6);
                }

                if (long.TryParse((string?)sldSz.Attribute("cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cy) && cy > 0)
                {
                    slideH = Math.Round(cy / EmusPerInch, 6);
                }

                slideSizeType = (string?)sldSz.Attribute("type");
            }
        }
        else if (sldxPart is not null &&
                 xmlDocs.TryGetValue(sldxPart, out XDocument? sldxDoc) &&
                 SingleSlidePackageCodec.TryReadSldxSlideSize(sldxDoc.Root, out long sldxCx, out long sldxCy, out string? sldxType))
        {
            slideW = Math.Round(sldxCx / EmusPerInch, 6);
            slideH = Math.Round(sldxCy / EmusPerInch, 6);
            slideSizeType = sldxType;
        }

        PresentationReadMetadata metadata = ReadCoreMetadata(xmlDocs);
        Dictionary<string, (string Type, string Target, bool IsExternal)> presRels =
            hasPres ? LoadPartRels(xmlDocs, "ppt/presentation.xml") : new(StringComparer.Ordinal);

        List<(uint SlideId, string RelId, string PartPath)> orderedSlides = ResolveOrderedSlides(xmlDocs, presDoc, presRels);
        var slideNumberById = new Dictionary<uint, int>();
        var slideNumberByRelId = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < orderedSlides.Count; i++)
        {
            slideNumberById[orderedSlides[i].SlideId] = i + 1;
            if (!string.IsNullOrEmpty(orderedSlides[i].RelId))
            {
                slideNumberByRelId[orderedSlides[i].RelId] = i + 1;
            }
        }

        List<PresentationReadMaster> masters = ReadMasters(xmlDocs);
        IReadOnlyList<PresentationReadLayout> layouts = ReadLayouts(xmlDocs);
        IReadOnlyList<PresentationReadSection> sections = hasPres ? ReadSections(presDoc!.Root!, slideNumberById) : [];
        IReadOnlyList<PresentationReadCustomShow> customShows = hasPres ? ReadCustomShows(presDoc!.Root!, slideNumberByRelId) : [];
        PresentationReadShowProperties? showProps = ReadShowProperties(xmlDocs);
        string? handoutMasterPart = hasPres
            ? presRels.Values.FirstOrDefault(r => !r.IsExternal && string.Equals(r.Type, PresentationEnterpriseXmlWriter.RelHandoutMaster, StringComparison.Ordinal)).Target
            : null;
        List<PresentationReadTag> presTags = hasPres ? ReadTagsFromContainer(xmlDocs, presDoc!.Root!, presRels) : [];
        DocumentExtendedProperties? extProps = xmlDocs.TryGetValue(OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath, out XDocument? appDoc)
            ? OoxmlCustomPropertiesCodec.ReadExtendedProperties(appDoc)
            : null;
        IReadOnlyList<DocumentCustomProperty>? customProps = xmlDocs.TryGetValue(OoxmlCustomPropertiesCodec.CustomPropertiesPartPath, out XDocument? customDoc)
            ? OoxmlCustomPropertiesCodec.ReadCustomProperties(customDoc)
            : null;
        List<PresentationReadEmbeddedFont> embeddedFonts = hasPres ? ReadEmbeddedFonts(presDoc!.Root!, presRels) : [];
        PresentationReadPhotoAlbum? photoAlbum = hasPres ? ReadPhotoAlbum(presDoc!.Root!) : null;
        PresentationReadViewProperties? viewProps = ReadViewProperties(xmlDocs);
        PresentationReadModifyVerifier? modifyVerifier = hasPres ? ReadModifyVerifier(presDoc!.Root!) : null;
        PresentationReadKinsoku? kinsoku = hasPres ? ReadKinsoku(presDoc!.Root!) : null;
        PresentationReadFlags? presFlags = hasPres ? ReadPresentationFlags(presDoc!.Root!) : null;
        (List<PresentationReadSmartTag> presSmartTags, List<PresentationReadCustomData> presCustomData) =
            hasPres ? ReadSmartTagsAndCustomData(xmlDocs, presDoc!.Root!, presRels) : ([], []);
        PresentationReadNotesMaster? notesMaster = hasPres ? ReadNotesMaster(xmlDocs, presRels) : null;
        PresentationReadHandoutMaster? handoutMaster = ReadHandoutMaster(xmlDocs, handoutMasterPart);
        List<PresentationReadTableStyle> tableStyles = ReadTableStyles(xmlDocs);
        PresentationReadThemeInfo? themeInfo = ReadThemeInfo(xmlDocs);
        PresentationReadHeaderFooter? masterHf = masters.Count > 0 ? masters[0].HeaderFooter : null;

        Dictionary<int, (string Name, string? Initials)> legacyAuthors = ReadLegacyCommentAuthors(xmlDocs, presRels);
        Dictionary<string, (string Name, string? Initials)> modernAuthors = ReadModernCommentAuthors(xmlDocs, presRels);

        var slides = new List<PresentationReadSlide>(orderedSlides.Count);
        for (int i = 0; i < orderedSlides.Count; i++)
        {
            (uint slideId, _, string slidePart) = orderedSlides[i];
            if (!xmlDocs.TryGetValue(slidePart, out XDocument? sldDoc) || sldDoc.Root is null)
            {
                continue;
            }

            slides.Add(ReadSingleSlide(
                i + 1, slideId, slidePart, sldDoc.Root, xmlDocs, legacyAuthors, modernAuthors));
        }

        return new PresentationReadDocument(
            slideW,
            slideH,
            slideSizeType,
            metadata,
            masters,
            layouts,
            sections,
            customShows,
            showProps,
            handoutMasterPart,
            presTags,
            slides,
            extProps,
            customProps,
            embeddedFonts,
            photoAlbum,
            viewProps,
            modifyVerifier,
            kinsoku,
            presFlags,
            thumbnailBytes,
            presSmartTags,
            presCustomData,
            notesMaster,
            handoutMaster,
            tableStyles,
            themeInfo,
            masterHf);
    }

    private static PresentationReadSlide ReadSingleSlide(
        int slideNumber,
        uint slideId,
        string slidePart,
        XElement slideRoot,
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<int, (string Name, string? Initials)> legacyAuthors,
        Dictionary<string, (string Name, string? Initials)> modernAuthors)
    {
        bool isHidden = PresentationPlaceholderResolver.IsSlideHidden(slideRoot);
        (string? layoutPart, string? masterPart) = PresentationPlaceholderResolver.ResolveLayoutAndMasterPaths(xmlDocs, slidePart);
        Dictionary<string, string> schemeColors = PresentationPlaceholderResolver.ResolveSlideColorMap(xmlDocs, slidePart);
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels = LoadPartRels(xmlDocs, slidePart);

        PresentationReadBackground background = ReadBackground(xmlDocs, slidePart, schemeColors);

        var shapes = new List<PresentationReadShape>();
        var tables = new List<PresentationReadTable>();
        var images = new List<PresentationReadImage>();
        var charts = new List<PresentationReadChart>();
        var connectors = new List<PresentationReadConnector>();
        var groups = new List<PresentationReadGroup>();
        var mediaItems = new List<PresentationReadMedia>();
        var smartArts = new List<PresentationReadSmartArt>();
        var extendedCharts = new List<PresentationReadExtendedChart>();
        var oleObjects = new List<PresentationReadOleObject>();
        var equations = new List<PresentationReadEquation>();

        XElement? cSld = slideRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "cSld");
        XElement? spTree = cSld?.Elements().FirstOrDefault(e => e.Name.LocalName == "spTree");
        if (spTree is not null)
        {
            ReadContainerElements(
                spTree, GroupEmuTransform.Identity, xmlDocs, slidePart, slideRels, schemeColors,
                shapes, tables, images, charts, connectors, groups, mediaItems, smartArts, extendedCharts, oleObjects, equations);
        }

        PresentationReadTransition? transition = PresentationTransitionsWriter.ReadTransition(slideRoot);
        string? notesText = PresentationSlideInspector.ResolveSlideSpeakerNotes(slidePart, xmlDocs);
        List<PresentationReadComment> comments = ReadSlideComments(xmlDocs, slideRels, legacyAuthors, modernAuthors);
        IReadOnlyList<PresentationReadTag> tags = cSld is not null ? ReadTagsFromContainer(xmlDocs, cSld, slideRels) : [];
        (List<PresentationReadSmartTag> slideSmartTags, List<PresentationReadCustomData> slideCustomData) =
            cSld is not null ? ReadSmartTagsAndCustomData(xmlDocs, cSld, slideRels) : ([], []);
        List<PresentationReadAnimation> animations = ReadExtendedAnimations(slideRoot);
        PresentationReadThemeOverride? themeOverride = ReadThemeOverride(xmlDocs, slideRels);
        PresentationReadSlideSyncData? syncData = ReadSlideSyncData(xmlDocs, slideRels);

        return new PresentationReadSlide(
            slideNumber,
            slideId,
            slidePart,
            isHidden,
            layoutPart,
            masterPart,
            background,
            shapes,
            tables,
            images,
            charts,
            connectors,
            groups,
            transition,
            notesText,
            comments,
            tags,
            animations,
            mediaItems,
            themeOverride,
            smartArts,
            extendedCharts,
            oleObjects,
            syncData,
            slideSmartTags,
            slideCustomData,
            equations);
    }

    private static void ReadContainerElements(
        XElement container,
        GroupEmuTransform transform,
        Dictionary<string, XDocument> xmlDocs,
        string slidePart,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels,
        IReadOnlyDictionary<string, string> schemeColors,
        List<PresentationReadShape> shapes,
        List<PresentationReadTable> tables,
        List<PresentationReadImage> images,
        List<PresentationReadChart> charts,
        List<PresentationReadConnector> connectors,
        List<PresentationReadGroup> groups,
        List<PresentationReadMedia> mediaItems,
        List<PresentationReadSmartArt> smartArts,
        List<PresentationReadExtendedChart> extendedCharts,
        List<PresentationReadOleObject> oleObjects,
        List<PresentationReadEquation> equations)
    {
        foreach (XElement el in container.Elements())
        {
            switch (el.Name.LocalName)
            {
                case "sp":
                    PresentationReadShape readShape = ReadShape(el, transform, xmlDocs, slidePart, slideRels, schemeColors);
                    shapes.Add(readShape);
                    if (TryReadEquationFromShape(el, readShape.ShapeId, readShape.Name, readShape.AltText, readShape.XInches, readShape.YInches, readShape.WInches, readShape.HInches) is { } eq)
                    {
                        equations.Add(eq);
                    }
                    break;
                case "pic":
                    if (TryReadMediaFromPic(el, transform, xmlDocs, slidePart, slideRels, out PresentationReadMedia? media))
                    {
                        mediaItems.Add(media!);
                    }
                    else
                    {
                        images.Add(ReadPicture(el, transform, xmlDocs, slidePart, slideRels, schemeColors));
                    }
                    break;
                case "graphicFrame":
                    ReadGraphicFrame(el, transform, xmlDocs, slidePart, slideRels, schemeColors, tables, charts, smartArts, extendedCharts, oleObjects);
                    break;
                case "cxnSp":
                    connectors.Add(ReadConnector(el, transform, xmlDocs, slidePart, schemeColors));
                    break;
                case "grpSp":
                    groups.Add(ReadGroup(el, transform, xmlDocs, slidePart, slideRels, schemeColors, mediaItems, smartArts, extendedCharts, oleObjects, equations));
                    break;
                case "AlternateContent":
                {
                    XElement? branch = SelectSupportedAlternateContentBranch(el);
                    if (branch is not null)
                    {
                        ReadContainerElements(
                            branch, transform, xmlDocs, slidePart, slideRels, schemeColors,
                            shapes, tables, images, charts, connectors, groups, mediaItems, smartArts, extendedCharts, oleObjects, equations);
                    }
                    break;
                }
            }
        }
    }

    private static XElement? SelectSupportedAlternateContentBranch(XElement altContent)
    {
        foreach (XElement choice in altContent.Elements().Where(e => e.Name.LocalName == "Choice"))
        {
            if (HasSupportedSlideChild(choice))
            {
                return choice;
            }
        }

        return altContent.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback");
    }

    private static bool HasSupportedSlideChild(XElement container)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name == P + "sp" || child.Name == P + "pic" || child.Name == P + "cxnSp" || child.Name == P + "grpSp")
            {
                return true;
            }

            if (child.Name == P + "graphicFrame")
            {
                if (child.Descendants().Any(e => e.Name.LocalName is "tbl" or "relIds" or "oleObj") ||
                    child.Descendants(Cx + "chart").Any() ||
                    child.Descendants(C + "chart").Any())
                {
                    return true;
                }

                continue;
            }

            if (child.Name.LocalName == "AlternateContent" && SelectSupportedAlternateContentBranch(child) is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static PresentationReadGroup ReadGroup(
        XElement grpSp,
        GroupEmuTransform parentTransform,
        Dictionary<string, XDocument> xmlDocs,
        string slidePart,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels,
        IReadOnlyDictionary<string, string> schemeColors,
        List<PresentationReadMedia> mediaItems,
        List<PresentationReadSmartArt> smartArts,
        List<PresentationReadExtendedChart> extendedCharts,
        List<PresentationReadOleObject> oleObjects,
        List<PresentationReadEquation> equations)
    {
        XElement? nvGrp = grpSp.Elements().FirstOrDefault(e => e.Name.LocalName == "nvGrpSpPr");
        XElement? cNvPr = nvGrp?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvPr");
        PresentationReadLocks? grpLocks = ReadLocks(nvGrp?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvGrpSpPr")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "grpSpLocks"));
        uint shapeId = ParseUInt((string?)cNvPr?.Attribute("id"));
        string name = (string?)cNvPr?.Attribute("name") ?? "Group";

        XElement? xfrm = grpSp.Elements().FirstOrDefault(e => e.Name.LocalName == "grpSpPr")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "xfrm");
        double offX = ParseDouble((string?)xfrm?.Elements().FirstOrDefault(e => e.Name.LocalName == "off")?.Attribute("x"));
        double offY = ParseDouble((string?)xfrm?.Elements().FirstOrDefault(e => e.Name.LocalName == "off")?.Attribute("y"));
        double extW = ParseDouble((string?)xfrm?.Elements().FirstOrDefault(e => e.Name.LocalName == "ext")?.Attribute("cx"));
        double extH = ParseDouble((string?)xfrm?.Elements().FirstOrDefault(e => e.Name.LocalName == "ext")?.Attribute("cy"));
        double chOffX = xfrm?.Elements().FirstOrDefault(e => e.Name.LocalName == "chOff") is { } co ? ParseDouble((string?)co.Attribute("x")) : offX;
        double chOffY = xfrm?.Elements().FirstOrDefault(e => e.Name.LocalName == "chOff") is { } co2 ? ParseDouble((string?)co2.Attribute("y")) : offY;
        double chExtW = xfrm?.Elements().FirstOrDefault(e => e.Name.LocalName == "chExt") is { } ce ? ParseDouble((string?)ce.Attribute("cx")) : extW;
        double chExtH = xfrm?.Elements().FirstOrDefault(e => e.Name.LocalName == "chExt") is { } ce2 ? ParseDouble((string?)ce2.Attribute("cy")) : extH;
        double rot = ParseDouble((string?)xfrm?.Attribute("rot")) / 60000.0;

        double absX = parentTransform.MapX(offX);
        double absY = parentTransform.MapY(offY);
        double absW = parentTransform.MapW(extW);
        double absH = parentTransform.MapH(extH);
        double childScaleX = chExtW > 1e-6 ? absW / chExtW : parentTransform.ScaleX;
        double childScaleY = chExtH > 1e-6 ? absH / chExtH : parentTransform.ScaleY;
        var childTransform = new GroupEmuTransform(absX, absY, childScaleX, childScaleY, chOffX, chOffY);

        var childShapes = new List<PresentationReadShape>();
        var childTables = new List<PresentationReadTable>();
        var childImages = new List<PresentationReadImage>();
        var childCharts = new List<PresentationReadChart>();
        var childConnectors = new List<PresentationReadConnector>();
        var childGroups = new List<PresentationReadGroup>();

        ReadContainerElements(
            grpSp, childTransform, xmlDocs, slidePart, slideRels, schemeColors,
            childShapes, childTables, childImages, childCharts, childConnectors, childGroups, mediaItems, smartArts, extendedCharts, oleObjects, equations);

        return new PresentationReadGroup(
            shapeId,
            name,
            Math.Round(absX / EmusPerInch, 4),
            Math.Round(absY / EmusPerInch, 4),
            Math.Round(absW / EmusPerInch, 4),
            Math.Round(absH / EmusPerInch, 4),
            Math.Round(rot, 2),
            childShapes,
            childTables,
            childImages,
            childCharts,
            childConnectors,
            childGroups,
            grpLocks);
    }

    private static PresentationReadShape ReadShape(
        XElement sp,
        GroupEmuTransform transform,
        Dictionary<string, XDocument> xmlDocs,
        string slidePart,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels,
        IReadOnlyDictionary<string, string> schemeColors)
    {
        XElement? nvSpPr = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "nvSpPr");
        XElement? cNvPr = nvSpPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvPr");
        uint shapeId = ParseUInt((string?)cNvPr?.Attribute("id"));
        string name = (string?)cNvPr?.Attribute("name") ?? string.Empty;
        string? altText = (string?)cNvPr?.Attribute("descr");

        XElement? ph = PresentationPlaceholderResolver.GetPlaceholderElement(sp);
        string? phType = (string?)ph?.Attribute("type");
        string? phIdx = (string?)ph?.Attribute("idx");

        ResolvedPlaceholderTransform xfrm = PresentationPlaceholderResolver.ResolveShapeTransform(xmlDocs, slidePart, sp, allowZeroExtent: true);
        double absX = xfrm.Found ? transform.MapX(xfrm.X) : 0.0;
        double absY = xfrm.Found ? transform.MapY(xfrm.Y) : 0.0;
        double absW = xfrm.Found ? transform.MapW(xfrm.Cx) : 0.0;
        double absH = xfrm.Found ? transform.MapH(xfrm.Cy) : 0.0;

        XElement? spPr = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr");
        bool hasCustGeom = spPr?.Elements().Any(e => e.Name.LocalName == "custGeom") == true;
        XElement? prstGeom = hasCustGeom ? null : PresentationPlaceholderResolver.ResolvePresetGeometry(xmlDocs, slidePart, sp);
        string? prst = (string?)prstGeom?.Attribute("prst");

        (string? resolvedFillHex, string? resolvedStrokeHex, _) =
            PresentationPlaceholderResolver.ResolveStyleFillAndLine(xmlDocs, slidePart, sp, schemeColors);

        string? fillKind = null;
        string? gradEndHex = null;
        double? gradAngle = null;
        if (spPr?.Elements().Any(e => e.Name.LocalName == "noFill") == true)
        {
            fillKind = "none";
        }
        else if (spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "gradFill") is { } gradFill)
        {
            fillKind = "gradient";
            List<string?> stops = gradFill.Elements().FirstOrDefault(e => e.Name.LocalName == "gsLst")
                ?.Elements().Where(e => e.Name.LocalName == "gs")
                .Select(gs => PresentationSchemeColorHelper.ResolveColorElementHex(gs, schemeColors))
                .Where(h => !string.IsNullOrEmpty(h))
                .ToList() ?? [];
            if (stops.Count >= 2)
            {
                resolvedFillHex = stops[0];
                gradEndHex = stops[^1];
            }

            if (double.TryParse((string?)gradFill.Elements().FirstOrDefault(e => e.Name.LocalName == "lin")?.Attribute("ang"),
                NumberStyles.Float, CultureInfo.InvariantCulture, out double ang) && double.IsFinite(ang))
            {
                gradAngle = Math.Round(ang / 60000.0, 2);
            }
        }
        else if (spPr?.Elements().Any(e => e.Name.LocalName == "blipFill") == true)
        {
            fillKind = "blip";
        }
        else if (spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "pattFill") is { } pattFill)
        {
            fillKind = "pattern";
            resolvedFillHex = PresentationSchemeColorHelper.ResolveColorElementHex(
                pattFill.Elements().FirstOrDefault(e => e.Name.LocalName == "fgClr"),
                schemeColors);
        }
        else if (spPr?.Elements().Any(e => e.Name.LocalName == "solidFill") == true)
        {
            fillKind = "solid";
        }
        else if (resolvedFillHex is not null)
        {
            fillKind = "style";
        }

        XElement? ln = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "ln");
        double? strokeWidthPt = double.TryParse((string?)ln?.Attribute("w"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lnW) && double.IsFinite(lnW) && lnW > 0
            ? Math.Round(lnW / EmusPerPt, 2)
            : null;
        string? strokeDash = (string?)ln?.Elements().FirstOrDefault(e => e.Name.LocalName == "prstDash")?.Attribute("val");

        (string? clickAction, string? clickTarget, string? clickTooltip) =
            ReadHyperlinkAction(cNvPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "hlinkClick"), slideRels);
        (string? hoverAction, string? hoverTarget, string? hoverTooltip) =
            ReadHyperlinkAction(cNvPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "hlinkHover"), slideRels);

        XElement? txBody = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "txBody");
        XElement? bodyPr = txBody?.Elements().FirstOrDefault(e => e.Name.LocalName == "bodyPr");
        string? vertText = (string?)bodyPr?.Attribute("vert");
        string? wordArtWarp = (string?)bodyPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "prstTxWarp")?.Attribute("prst");
        bool has3D = spPr?.Elements().Any(e => e.Name.LocalName is "scene3d" or "sp3d") == true;
        string? autoFit = bodyPr?.Elements().Any(e => e.Name.LocalName == "spAutoFit") == true ? "shape"
            : bodyPr?.Elements().Any(e => e.Name.LocalName == "noAutofit") == true ? "none"
            : bodyPr?.Elements().Any(e => e.Name.LocalName == "normAutofit") == true ? "normal"
            : null;

        XElement? shapeBlipFill = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "blipFill");
        PresentationReadPatternFill? patternFill = ReadPatternFill(spPr, schemeColors);
        PresentationReadPictureTile? blipTile = ReadPictureTile(shapeBlipFill);
        PresentationReadImageColorTransforms? blipColorTransforms = ReadImageColorTransforms(
            shapeBlipFill?.Elements().FirstOrDefault(e => e.Name.LocalName == "blip"), schemeColors);
        PresentationReadLineDetails? lineDetails = ReadLineDetails(ln);
        PresentationReadEffects? shapeEffects = ReadEffects(spPr, schemeColors);
        PresentationReadLocks? shapeLocks = ReadLocks(nvSpPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvSpPr")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "spLocks"));
        PresentationReadTextBodyLayout? bodyLayout = ReadTextBodyLayout(bodyPr);
        PresentationReadShape3D? shape3D = ReadShape3D(spPr, schemeColors);

        IReadOnlyList<PresentationReadParagraph> paragraphs =
            ReadParagraphs(txBody, xmlDocs, slidePart, sp, slideRels, schemeColors);

        return new PresentationReadShape(
            shapeId,
            name,
            altText,
            phType,
            phIdx,
            prst,
            hasCustGeom,
            Math.Round(absX / EmusPerInch, 4),
            Math.Round(absY / EmusPerInch, 4),
            Math.Round(absW / EmusPerInch, 4),
            Math.Round(absH / EmusPerInch, 4),
            Math.Round(xfrm.RotationDegrees, 2),
            xfrm.FlipH,
            xfrm.FlipV,
            fillKind,
            resolvedFillHex,
            gradEndHex,
            gradAngle,
            resolvedStrokeHex,
            strokeWidthPt,
            strokeDash,
            clickAction,
            clickTarget,
            hoverAction,
            hoverTarget,
            clickTooltip ?? hoverTooltip,
            vertText,
            autoFit,
            paragraphs,
            wordArtWarp,
            has3D,
            patternFill,
            blipTile,
            blipColorTransforms,
            lineDetails,
            shapeEffects,
            shapeLocks,
            bodyLayout,
            shape3D);
    }

    private static List<PresentationReadParagraph> ReadParagraphs(
        XElement? txBody,
        Dictionary<string, XDocument> xmlDocs,
        string slidePart,
        XElement? ownerShape,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels,
        IReadOnlyDictionary<string, string> schemeColors)
    {
        if (txBody is null) return [];

        var result = new List<PresentationReadParagraph>();
        foreach (XElement p in txBody.Elements().Where(e => e.Name.LocalName == "p"))
        {
            XElement? pPr = p.Elements().FirstOrDefault(e => e.Name.LocalName == "pPr");
            int level = int.TryParse((string?)pPr?.Attribute("lvl"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int lvl) ? Math.Clamp(lvl, 0, 8) : 0;
            ResolvedPlaceholderTextStyle inherited = ownerShape is not null
                ? PresentationPlaceholderResolver.ResolvePlaceholderTextDefaults(xmlDocs, slidePart, ownerShape, level, schemeColors)
                : default;

            string algn = (string?)pPr?.Attribute("algn") ?? inherited.Alignment ?? "l";
            bool isRtl = (string?)pPr?.Attribute("rtl") is "1" or "true";
            XElement? buChar = pPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "buChar");
            XElement? buAutoNum = pPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "buAutoNum");
            bool isBullet = buChar is not null || buAutoNum is not null;
            string? bulletChar = (string?)buChar?.Attribute("char");
            string? autoNumType = (string?)buAutoNum?.Attribute("type");
            int? autoNumStart = int.TryParse((string?)buAutoNum?.Attribute("startAt"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int st)
                ? st
                : (buAutoNum is not null ? 1 : null);

            double? spcBef = double.TryParse((string?)pPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "spcBef")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "spcPts")?.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sb) && double.IsFinite(sb)
                ? sb / 100.0 : null;
            double? spcAft = double.TryParse((string?)pPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "spcAft")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "spcPts")?.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sa) && double.IsFinite(sa)
                ? sa / 100.0 : null;
            double? lnSpc = double.TryParse((string?)pPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "lnSpc")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "spcPct")?.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ls) && double.IsFinite(ls)
                ? Math.Round(ls / 100000.0, 3) : null;

            var runs = new List<PresentationReadRun>();
            AppendParagraphContentRuns(p, inherited, slideRels, schemeColors, runs);

            result.Add(new PresentationReadParagraph(
                algn, level, isRtl, isBullet, bulletChar, autoNumType, autoNumStart, spcBef, spcAft, lnSpc, runs,
                ReadTabStops(pPr)));
        }

        return result;
    }

    private static void AppendParagraphContentRuns(
        XElement container,
        ResolvedPlaceholderTextStyle inherited,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels,
        IReadOnlyDictionary<string, string> schemeColors,
        List<PresentationReadRun> runs)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name.LocalName == "br")
            {
                runs.Add(new PresentationReadRun("\n", false, null, inherited.FontSizePt, inherited.Bold ?? false, inherited.Italic ?? false, false, false, null, inherited.ColorHex, inherited.FontFamily, null, null, null));
                continue;
            }

            if (child.Name.LocalName == "AlternateContent")
            {
                AppendAlternateContentParagraphRuns(child, inherited, slideRels, schemeColors, runs);
                continue;
            }

            if (child.Name.LocalName is not ("r" or "fld"))
            {
                continue;
            }

            runs.Add(ReadSingleParagraphRun(child, inherited, slideRels, schemeColors));
        }
    }

    private static void AppendAlternateContentParagraphRuns(
        XElement altContent,
        ResolvedPlaceholderTextStyle inherited,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels,
        IReadOnlyDictionary<string, string> schemeColors,
        List<PresentationReadRun> runs)
    {
        foreach (XElement choice in altContent.Elements().Where(e => e.Name.LocalName == "Choice"))
        {
            XElement? ommlEl = choice.Descendants().FirstOrDefault(e => e.Name.LocalName is "oMathPara" or "oMath");
            if (ommlEl is not null)
            {
                string eqText = OmmlXmlCodec.ExtractLinearText(ommlEl);
                if (eqText.Length > 0)
                {
                    runs.Add(new PresentationReadRun(
                        eqText, false, null, inherited.FontSizePt, inherited.Bold ?? false, inherited.Italic ?? false,
                        false, false, null, inherited.ColorHex, inherited.FontFamily, null, null, null));
                }

                return;
            }

            int before = runs.Count;
            AppendParagraphContentRuns(choice, inherited, slideRels, schemeColors, runs);
            if (runs.Count > before)
            {
                return;
            }
        }

        XElement? fallback = altContent.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback");
        if (fallback is not null)
        {
            XElement? ommlEl = fallback.Descendants().FirstOrDefault(e => e.Name.LocalName is "oMathPara" or "oMath");
            if (ommlEl is not null)
            {
                string eqText = OmmlXmlCodec.ExtractLinearText(ommlEl);
                if (eqText.Length > 0)
                {
                    runs.Add(new PresentationReadRun(
                        eqText, false, null, inherited.FontSizePt, inherited.Bold ?? false, inherited.Italic ?? false,
                        false, false, null, inherited.ColorHex, inherited.FontFamily, null, null, null));
                }

                return;
            }

            AppendParagraphContentRuns(fallback, inherited, slideRels, schemeColors, runs);
        }
    }

    private static PresentationReadRun ReadSingleParagraphRun(
        XElement child,
        ResolvedPlaceholderTextStyle inherited,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels,
        IReadOnlyDictionary<string, string> schemeColors)
    {
        bool isField = child.Name.LocalName == "fld";
        string? fieldType = isField ? (string?)child.Attribute("type") : null;
        string text = child.Elements().FirstOrDefault(e => e.Name.LocalName == "t")?.Value ?? string.Empty;
        XElement? rPr = child.Elements().FirstOrDefault(e => e.Name.LocalName == "rPr");

        double? fontSizePt = double.TryParse((string?)rPr?.Attribute("sz"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sz) && double.IsFinite(sz) && sz > 0
            ? sz / 100.0 : inherited.FontSizePt;
        bool bold = rPr?.Attribute("b") is { } bAttr ? bAttr.Value is "1" or "true" : (inherited.Bold ?? false);
        bool italic = rPr?.Attribute("i") is { } iAttr ? iAttr.Value is "1" or "true" : (inherited.Italic ?? false);
        string? uAttr = (string?)rPr?.Attribute("u");
        bool underline = !string.IsNullOrEmpty(uAttr) && !string.Equals(uAttr, "none", StringComparison.OrdinalIgnoreCase);
        string? strikeAttr = (string?)rPr?.Attribute("strike");
        bool strike = !string.IsNullOrEmpty(strikeAttr) && !string.Equals(strikeAttr, "noStrike", StringComparison.OrdinalIgnoreCase);
        bool dblStrike = string.Equals(strikeAttr, "dblStrike", StringComparison.OrdinalIgnoreCase);
        int? baseline = int.TryParse((string?)rPr?.Attribute("baseline"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int bl) ? bl : null;
        string? colorHex = PresentationSchemeColorHelper.ResolveColorElementHex(
            rPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"), schemeColors) ?? inherited.ColorHex;
        string? fontFamily = (string?)rPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "latin")?.Attribute("typeface") ?? inherited.FontFamily;
        (string? clickAction, string? clickTarget, string? tooltip) =
            ReadHyperlinkAction(rPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "hlinkClick"), slideRels);
        (string? hoverAction, string? hoverTarget, string? hoverTooltip) =
            ReadHyperlinkAction(rPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "hlinkMouseOver"), slideRels);

        string? highlightHex = PresentationSchemeColorHelper.ResolveColorElementHex(
            rPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "highlight"), schemeColors);
        string? cap = (string?)rPr?.Attribute("cap");
        double? spcPt = double.TryParse((string?)rPr?.Attribute("spc"), NumberStyles.Float, CultureInfo.InvariantCulture, out double spcVal) && double.IsFinite(spcVal)
            ? Math.Round(spcVal / 100.0, 2)
            : null;
        XElement? uLnEl = rPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "uLn");
        string? uLnColor = PresentationSchemeColorHelper.ResolveColorElementHex(
            uLnEl?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"), schemeColors);
        double? uLnWidthPt = ParseEmuToPt((string?)uLnEl?.Attribute("w"));
        string? uFillColor = PresentationSchemeColorHelper.ResolveColorElementHex(
            rPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "uFill")?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"), schemeColors);

        return new PresentationReadRun(
            text, isField, fieldType, fontSizePt, bold, italic, underline, strike,
            baseline, colorHex, fontFamily, clickTarget, clickAction, tooltip ?? hoverTooltip,
            highlightHex, cap, spcPt, uLnColor, uLnWidthPt, uFillColor, dblStrike, hoverAction, hoverTarget);
    }

    private static (string? Action, string? Target, string? Tooltip) ReadHyperlinkAction(
        XElement? hlink,
        Dictionary<string, (string Type, string Target, bool IsExternal)> rels)
    {
        if (hlink is null) return (null, null, null);
        string? action = (string?)hlink.Attribute("action");
        string? tooltip = (string?)hlink.Attribute("tooltip");
        string? rid = (string?)hlink.Attribute(R + "id")
            ?? (string?)hlink.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.Namespace == R);
        string? target = !string.IsNullOrEmpty(rid) && rels.TryGetValue(rid, out var rel) ? rel.Target : null;
        return (action, target, tooltip);
    }

    private static uint ParseUInt(string? raw) =>
        uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v) ? v : 0u;

    private static double ParseDouble(string? raw) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : 0.0;
}
