using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Merge;

/// <summary>
/// Merges multiple WordprocessingML (<c>.docx</c>) documents into a single valid package,
/// preserving per-document sections, headers/footers, conflicting style definitions, numbering,
/// footnotes, endnotes, comments, custom XML parts, and deterministic unique IDs.
/// </summary>
public static class WordDocumentMerger
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    private const string MainPartPath = "word/document.xml";
    private const string StylesPartPath = "word/styles.xml";
    private const string NumberingPartPath = "word/numbering.xml";
    private const string FootnotesPartPath = "word/footnotes.xml";
    private const string EndnotesPartPath = "word/endnotes.xml";
    private const string CommentsPartPath = "word/comments.xml";
    private const string SettingsPartPath = "word/settings.xml";

    private const string RelStyles = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles";
    private const string RelNumbering = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering";
    private const string RelFootnotes = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/footnotes";
    private const string RelEndnotes = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/endnotes";
    private const string RelComments = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/comments";
    private const string RelSettings = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings";
    private const string RelCustomXmlProps = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXmlProps";

    private const string FootnotesContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml";
    private const string EndnotesContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.endnotes+xml";
    private const string CommentsContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.comments+xml";
    private const string StylesContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml";
    private const string NumberingContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml";
    private const string SettingsContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml";
    private const string HeaderContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml";
    private const string FooterContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.footer+xml";
    private const string CustomXmlPropsContentType = "application/vnd.openxmlformats-officedocument.customXmlProperties+xml";

    private static readonly string[] SectPrChildOrder =
    [
        "headerReference", "footerReference", "footnotePr", "endnotePr", "type", "pgSz", "pgMar", "paperSrc",
        "pgBorders", "lnNumType", "pgNumType", "cols", "formProt", "vAlign", "noEndnote", "titlePg",
        "textDirection", "bidi", "rtlGutter", "docGrid", "printerSettings", "sectPrChange"
    ];

    /// <summary>Merges multiple Word files from disk paths into a single <c>.docx</c> byte array.</summary>
    public static byte[] Merge(IEnumerable<string> paths, WordMergeOptions? options = null) =>
        MergePackages(MergePackageHelpers.OpenPackages(paths, MainPartPath, nameof(paths)), options ?? new WordMergeOptions()).ToBytes();

    /// <summary>Merges multiple in-memory Word documents into a single <c>.docx</c> byte array.</summary>
    public static byte[] Merge(IEnumerable<byte[]> documents, WordMergeOptions? options = null) =>
        MergePackages(MergePackageHelpers.OpenPackages(documents, MainPartPath, nameof(documents)), options ?? new WordMergeOptions()).ToBytes();

    /// <summary>Merges multiple Word document streams into a single <c>.docx</c> byte array.</summary>
    public static byte[] Merge(IEnumerable<Stream> streams, WordMergeOptions? options = null) =>
        MergePackages(MergePackageHelpers.OpenPackages(streams, MainPartPath, nameof(streams)), options ?? new WordMergeOptions()).ToBytes();

    /// <summary>Merges multiple Word files on disk and saves the merged document to <paramref name="outputPath"/>.</summary>
    public static void MergeToFile(IEnumerable<string> inputPaths, string outputPath, WordMergeOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        MergePackages(MergePackageHelpers.OpenPackages(inputPaths, MainPartPath, nameof(inputPaths)), options ?? new WordMergeOptions()).Save(outputPath);
    }

    private sealed class MergeState
    {
        public uint MaxDocPrId;
        public int MaxBookmarkId;
        public int MaxRevisionId;
        public int MaxFootnoteId;
        public int MaxEndnoteId;
        public int MaxCommentId;
        public int MediaCounter;
        public int ChartCounter;
        public int ExtraCounter;
        public int NextHeaderNum;
        public int NextFooterNum;
        public int NextCustomXmlNum;
        public HashSet<string> UsedBookmarkNames { get; }
        public HashSet<string> ExistingCustomXmlItemIds { get; }

        public MergeState(TemplatePackage basePkg)
        {
            ScanBasePackageState(basePkg, out MaxDocPrId, out MaxBookmarkId, out MaxRevisionId, out List<string> bookmarks, out List<string> itemIds);
            MaxFootnoteId = FindMaxWordAnnotationId(basePkg, FootnotesPartPath, "footnote");
            MaxEndnoteId = FindMaxWordAnnotationId(basePkg, EndnotesPartPath, "endnote");
            MaxCommentId = FindMaxWordAnnotationId(basePkg, CommentsPartPath, "comment");
            NextHeaderNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "word/header", ".xml");
            NextFooterNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "word/footer", ".xml");
            NextCustomXmlNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "customXml/item", ".xml");
            UsedBookmarkNames = new HashSet<string>(bookmarks, StringComparer.OrdinalIgnoreCase);
            ExistingCustomXmlItemIds = new HashSet<string>(itemIds, StringComparer.OrdinalIgnoreCase);
        }
    }

    private static TemplatePackage MergePackages(List<TemplatePackage> packages, WordMergeOptions options)
    {
        TemplatePackage basePkg = packages[0];
        basePkg.SetMainPartContentType(MainPartPath, OoxmlThemeApplierShared.DocxMainContentType);
        if (packages.Count == 1) return basePkg;

        XDocument baseDoc = basePkg.GetRequiredXml(MainPartPath);
        XElement baseBody = baseDoc.Root?.Element(W + "body")
            ?? throw new InvalidDataException("Base word/document.xml is missing <w:body>.");
        XElement? trailingSectPr = baseBody.Elements(W + "sectPr").LastOrDefault();
        var state = new MergeState(basePkg);
        var emptyIntMap = new Dictionary<int, int>();

        for (int docIdx = 1; docIdx < packages.Count; docIdx++)
        {
            TemplatePackage srcPkg = packages[docIdx];
            XDocument srcDoc = srcPkg.GetRequiredXml(MainPartPath);
            XElement srcBody = srcDoc.Root?.Element(W + "body")
                ?? throw new InvalidDataException($"Source document #{docIdx} is missing <w:body>.");

            PropagateRootNamespacesAndIgnorable(srcDoc.Root, baseDoc.Root);

            Dictionary<int, int> numIdMap = MergeNumbering(srcPkg, basePkg, docIdx);
            Dictionary<string, string> styleIdMap = MergeStyles(srcPkg, basePkg, numIdMap, docIdx);
            MergeSettings(srcPkg, basePkg);

            var bookmarkIdMap = new Dictionary<int, int>();
            var revisionIdMap = new Dictionary<int, int>();
            Dictionary<string, string> bookmarkNameMap = BuildBookmarkNameRemap(srcDoc, state.UsedBookmarkNames, docIdx);

            Dictionary<string, string> ridMap = CopyMainPartRelationships(
                srcPkg, basePkg, docIdx, state, styleIdMap, numIdMap, bookmarkIdMap, bookmarkNameMap, revisionIdMap);

            Dictionary<int, int> footnoteIdMap = MergeNotes(
                srcPkg, basePkg, FootnotesPartPath, "footnote", FootnotesContentType, RelFootnotes, "footnotes.xml",
                docIdx, state, styleIdMap, numIdMap, bookmarkIdMap, bookmarkNameMap, revisionIdMap, ref state.MaxFootnoteId);
            Dictionary<int, int> endnoteIdMap = MergeNotes(
                srcPkg, basePkg, EndnotesPartPath, "endnote", EndnotesContentType, RelEndnotes, "endnotes.xml",
                docIdx, state, styleIdMap, numIdMap, bookmarkIdMap, bookmarkNameMap, revisionIdMap, ref state.MaxEndnoteId);
            Dictionary<int, int> commentIdMap = MergeComments(
                srcPkg, basePkg, docIdx, state, styleIdMap, numIdMap, bookmarkIdMap, bookmarkNameMap, revisionIdMap);

            XElement? srcTrailingSectPr = srcBody.Elements(W + "sectPr").LastOrDefault();
            if (trailingSectPr is not null && srcTrailingSectPr is not null)
            {
                var sectionBreakP = new XElement(W + "p", new XElement(W + "pPr", new XElement(trailingSectPr)));
                if (options.InsertPageBreakBetweenDocuments)
                {
                    sectionBreakP.Add(new XElement(W + "r", new XElement(W + "br", new XAttribute(W + "type", "page"))));
                }

                trailingSectPr.AddBeforeSelf(sectionBreakP);
            }
            else if (options.InsertPageBreakBetweenDocuments)
            {
                var pageBreak = new XElement(W + "p", new XElement(W + "r", new XElement(W + "br", new XAttribute(W + "type", "page"))));
                InsertBeforeTrailingSectPr(baseBody, trailingSectPr, pageBreak);
            }

            foreach (XElement child in srcBody.Elements())
            {
                if (child.Name == W + "sectPr") continue;
                var cloned = new XElement(child);
                RemapClonedElement(
                    cloned, ridMap, styleIdMap, numIdMap, footnoteIdMap, endnoteIdMap, commentIdMap,
                    bookmarkIdMap, bookmarkNameMap, revisionIdMap, state);
                InsertBeforeTrailingSectPr(baseBody, trailingSectPr, cloned);
            }

            if (srcTrailingSectPr is not null)
            {
                var clonedSectPr = new XElement(srcTrailingSectPr);
                RemapClonedElement(
                    clonedSectPr, ridMap, styleIdMap, numIdMap, emptyIntMap, emptyIntMap, emptyIntMap,
                    bookmarkIdMap, bookmarkNameMap, revisionIdMap, state);

                if (!options.InsertPageBreakBetweenDocuments && clonedSectPr.Element(W + "type") is null)
                {
                    TemplateXmlHelpers.InsertElementInSchemaOrder(
                        clonedSectPr,
                        new XElement(W + "type", new XAttribute(W + "val", "continuous")),
                        SectPrChildOrder);
                }

                if (trailingSectPr is not null)
                {
                    trailingSectPr.ReplaceWith(clonedSectPr);
                    trailingSectPr = clonedSectPr;
                }
                else
                {
                    baseBody.Add(clonedSectPr);
                    trailingSectPr = clonedSectPr;
                }
            }
        }

        return basePkg;
    }

    private static void InsertBeforeTrailingSectPr(XElement body, XElement? trailingSectPr, XElement element)
    {
        if (trailingSectPr is not null) trailingSectPr.AddBeforeSelf(element);
        else body.Add(element);
    }

    private static Dictionary<string, string> CopyMainPartRelationships(
        TemplatePackage srcPkg, TemplatePackage basePkg, int docIdx, MergeState state,
        Dictionary<string, string> styleIdMap, Dictionary<int, int> numIdMap,
        Dictionary<int, int> bookmarkIdMap, Dictionary<string, string> bookmarkNameMap,
        Dictionary<int, int> revisionIdMap) =>
        CopyPartRelationshipsCore(
            srcPkg, basePkg, MainPartPath, MainPartPath, docIdx, state,
            isMainPart: true, styleIdMap, numIdMap, bookmarkIdMap, bookmarkNameMap, revisionIdMap);

    private static Dictionary<string, string> CopySimplePartRelationships(
        TemplatePackage srcPkg, TemplatePackage basePkg, string srcPartPath, string destPartPath, int docIdx, MergeState state) =>
        CopyPartRelationshipsCore(
            srcPkg, basePkg, srcPartPath, destPartPath, docIdx, state,
            isMainPart: false, null, null, null, null, null);

    private static Dictionary<string, string> CopyPartRelationshipsCore(
        TemplatePackage srcPkg, TemplatePackage basePkg, string srcPartPath, string destPartPath, int docIdx, MergeState state,
        bool isMainPart, Dictionary<string, string>? styleIdMap, Dictionary<int, int>? numIdMap,
        Dictionary<int, int>? bookmarkIdMap, Dictionary<string, string>? bookmarkNameMap, Dictionary<int, int>? revisionIdMap)
    {
        var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
        string srcRelsPath = TemplatePackage.BuildRelsPath(srcPartPath);
        if (!srcPkg.XmlParts.TryGetValue(srcRelsPath, out XDocument? srcRels)) return ridMap;

        string srcDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcRelsPath);
        string destDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(TemplatePackage.BuildRelsPath(destPartPath));
        string prefix = $"m{docIdx}";
        foreach (XElement rel in srcRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? oldRid = (string?)rel.Attribute("Id");
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            if (string.IsNullOrEmpty(oldRid) || string.IsNullOrEmpty(type) || string.IsNullOrEmpty(target)) continue;

            if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            {
                ridMap[oldRid] = basePkg.AddRelationship(destPartPath, type, target, isExternal: true);
                continue;
            }

            string resolved = OoxmlPackageValidator.ResolveTargetPath(srcDir, target);
            if (string.Equals(type, MergePackageHelpers.RelImage, StringComparison.Ordinal))
            {
                string destMedia = MergePackageHelpers.CopyMediaPart(srcPkg, basePkg, resolved, "word/media", prefix, ref state.MediaCounter);
                ridMap[oldRid] = basePkg.AddRelationship(destPartPath, type, TemplatePackage.BuildRelativeTarget(destDir, destMedia));
            }
            else if (string.Equals(type, MergePackageHelpers.RelChart, StringComparison.Ordinal))
            {
                string destChart = MergePackageHelpers.CopyChartPart(srcPkg, basePkg, resolved, "word/charts", prefix, ref state.ChartCounter, ref state.ExtraCounter);
                ridMap[oldRid] = basePkg.AddRelationship(destPartPath, type, TemplatePackage.BuildRelativeTarget(destDir, destChart));
            }
            else if (isMainPart && (type.EndsWith("/header", StringComparison.OrdinalIgnoreCase) || type.EndsWith("/footer", StringComparison.OrdinalIgnoreCase)))
            {
                if (srcPkg.XmlParts.ContainsKey(resolved))
                {
                    bool isHeader = type.EndsWith("/header", StringComparison.OrdinalIgnoreCase);
                    string destHf = CopyHeaderFooterPart(
                        srcPkg, basePkg, resolved, isHeader, docIdx, state,
                        styleIdMap!, numIdMap!, bookmarkIdMap!, bookmarkNameMap!, revisionIdMap!);
                    ridMap[oldRid] = basePkg.AddRelationship(destPartPath, type, TemplatePackage.BuildRelativeTarget(destDir, destHf));
                }
            }
            else if (isMainPart && type.EndsWith("/customXml", StringComparison.OrdinalIgnoreCase))
            {
                string? destCustomXml = CopyCustomXmlPart(srcPkg, basePkg, resolved, state);
                if (!string.IsNullOrEmpty(destCustomXml))
                {
                    ridMap[oldRid] = basePkg.AddRelationship(destPartPath, type, TemplatePackage.BuildRelativeTarget(destDir, destCustomXml));
                }
            }
            else if (!IsWordSingletonOrHandledRelationshipType(type) &&
                     (srcPkg.XmlParts.ContainsKey(resolved) || srcPkg.BinaryParts.ContainsKey(resolved)))
            {
                string destPart = MergePackageHelpers.CopyGenericPart(srcPkg, basePkg, resolved, prefix, ref state.ExtraCounter);
                ridMap[oldRid] = basePkg.AddRelationship(destPartPath, type, TemplatePackage.BuildRelativeTarget(destDir, destPart));
            }
        }

        return ridMap;
    }

    private static string CopyHeaderFooterPart(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        string srcPartPath,
        bool isHeader,
        int docIdx,
        MergeState state,
        Dictionary<string, string> styleIdMap,
        Dictionary<int, int> numIdMap,
        Dictionary<int, int> bookmarkIdMap,
        Dictionary<string, string> bookmarkNameMap,
        Dictionary<int, int> revisionIdMap)
    {
        int nextNum = isHeader ? ++state.NextHeaderNum : ++state.NextFooterNum;
        string destPath = isHeader
            ? string.Create(CultureInfo.InvariantCulture, $"word/header{nextNum}.xml")
            : string.Create(CultureInfo.InvariantCulture, $"word/footer{nextNum}.xml");

        var clonedDoc = new XDocument(srcPkg.GetRequiredXml(srcPartPath));
        basePkg.XmlParts[destPath] = clonedDoc;
        basePkg.SetOverrideContentType(destPath, isHeader ? HeaderContentType : FooterContentType);

        Dictionary<string, string> subRidMap = CopySimplePartRelationships(srcPkg, basePkg, srcPartPath, destPath, docIdx, state);
        if (clonedDoc.Root is not null)
        {
            var emptyInt = new Dictionary<int, int>();
            RemapClonedElement(
                clonedDoc.Root, subRidMap, styleIdMap, numIdMap, emptyInt, emptyInt, emptyInt,
                bookmarkIdMap, bookmarkNameMap, revisionIdMap, state);
        }

        return destPath;
    }

    private static string? CopyCustomXmlPart(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        string srcItemPath,
        MergeState state)
    {
        if (!srcPkg.XmlParts.TryGetValue(srcItemPath, out XDocument? srcItemDoc)) return null;

        string? srcPropsPath = null;
        string? itemId = null;
        string srcRelsPath = TemplatePackage.BuildRelsPath(srcItemPath);
        if (srcPkg.XmlParts.TryGetValue(srcRelsPath, out XDocument? srcItemRels) && srcItemRels.Root is not null)
        {
            string dir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcRelsPath);
            foreach (XElement rel in srcItemRels.Root.Elements())
            {
                if (rel.Name.LocalName != "Relationship") continue;
                string? relType = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (relType is not null && target is not null &&
                    relType.EndsWith("/customXmlProps", StringComparison.OrdinalIgnoreCase))
                {
                    srcPropsPath = OoxmlPackageValidator.ResolveTargetPath(dir, target);
                    if (srcPkg.XmlParts.TryGetValue(srcPropsPath, out XDocument? propsDoc) && propsDoc.Root is not null)
                    {
                        itemId = ReadLocalAttr(propsDoc.Root, "itemID");
                    }

                    break;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(itemId))
        {
            string normId = WordContentControlModel.NormalizeStoreItemId(itemId);
            if (!state.ExistingCustomXmlItemIds.Add(normId))
            {
                return null;
            }
        }

        int num = ++state.NextCustomXmlNum;
        string destItemPath = string.Create(CultureInfo.InvariantCulture, $"customXml/item{num}.xml");
        basePkg.XmlParts[destItemPath] = new XDocument(srcItemDoc);

        if (srcPropsPath is not null && srcPkg.XmlParts.TryGetValue(srcPropsPath, out XDocument? srcPropsDoc))
        {
            string destPropsPath = string.Create(CultureInfo.InvariantCulture, $"customXml/itemProps{num}.xml");
            basePkg.XmlParts[destPropsPath] = new XDocument(srcPropsDoc);
            basePkg.SetOverrideContentType(destPropsPath, CustomXmlPropsContentType);
            basePkg.AddRelationship(destItemPath, RelCustomXmlProps, string.Create(CultureInfo.InvariantCulture, $"itemProps{num}.xml"));
        }

        return destItemPath;
    }

    private static bool IsWordSingletonOrHandledRelationshipType(string relType) =>
        relType.EndsWith("/styles", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/stylesWithEffects", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/numbering", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/settings", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/webSettings", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/fontTable", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/theme", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/footnotes", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/endnotes", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/comments", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/commentsExtended", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/commentsExtensible", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/commentsIds", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/people", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/header", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/footer", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/glossaryDocument", StringComparison.OrdinalIgnoreCase) ||
        relType.EndsWith("/customXml", StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, string> MergeStyles(
        TemplatePackage srcPkg, TemplatePackage basePkg, Dictionary<int, int> numIdMap, int docIdx)
    {
        var styleIdMap = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!srcPkg.XmlParts.TryGetValue(StylesPartPath, out XDocument? srcStyles) || srcStyles.Root is null) return styleIdMap;
        if (!basePkg.XmlParts.TryGetValue(StylesPartPath, out XDocument? baseStyles) || baseStyles.Root is null)
        {
            var clonedStylesDoc = new XDocument(srcStyles);
            if (numIdMap.Count > 0 && clonedStylesDoc.Root is not null) RemapStyleNumberingIds(clonedStylesDoc.Root, numIdMap);
            basePkg.XmlParts[StylesPartPath] = clonedStylesDoc;
            basePkg.SetOverrideContentType(StylesPartPath, StylesContentType);
            MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, RelStyles, "styles.xml");
            return styleIdMap;
        }

        var existingStyles = new Dictionary<string, string>(StringComparer.Ordinal);
        var existingStyleNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var defaultTypes = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement style in baseStyles.Root.Elements(W + "style"))
        {
            string? id = (string?)style.Attribute(W + "styleId");
            if (!string.IsNullOrEmpty(id)) existingStyles[id] = CanonicalStyleKey(style);
            string? sName = (string?)style.Element(W + "name")?.Attribute(W + "val");
            if (!string.IsNullOrEmpty(sName)) existingStyleNames.Add(sName);
            if (string.Equals((string?)style.Attribute(W + "default"), "1", StringComparison.Ordinal))
            {
                string? type = (string?)style.Attribute(W + "type");
                if (!string.IsNullOrEmpty(type)) defaultTypes.Add(type);
            }
        }

        var addedStyles = new List<XElement>();
        foreach (XElement srcStyle in srcStyles.Root.Elements(W + "style"))
        {
            string? id = (string?)srcStyle.Attribute(W + "styleId");
            if (string.IsNullOrEmpty(id)) continue;

            var cloned = new XElement(srcStyle);
            if (numIdMap.Count > 0) RemapStyleNumberingIds(cloned, numIdMap);

            string srcKey = CanonicalStyleKey(cloned);
            if (existingStyles.TryGetValue(id, out string? existingKey))
            {
                if (string.Equals(existingKey, srcKey, StringComparison.Ordinal))
                {
                    continue;
                }

                string newId = AllocateUniqueStyleId(id, docIdx, existingStyles);
                styleIdMap[id] = newId;
                cloned.SetAttributeValue(W + "styleId", newId);
                cloned.Attribute(W + "default")?.Remove();

                XElement? nameEl = cloned.Element(W + "name");
                string origName = (string?)nameEl?.Attribute(W + "val") ?? id;
                if (!existingStyleNames.Add(origName))
                {
                    string uniqueName = $"{origName} (m{docIdx})";
                    int k = 2;
                    while (!existingStyleNames.Add(uniqueName)) uniqueName = $"{origName} (m{docIdx}_{k++})";
                    if (nameEl is not null) nameEl.SetAttributeValue(W + "val", uniqueName);
                }

                existingStyles[newId] = srcKey;
            }
            else
            {
                string? type = (string?)cloned.Attribute(W + "type");
                if (!string.IsNullOrEmpty(type) && defaultTypes.Contains(type)) cloned.Attribute(W + "default")?.Remove();
                existingStyles[id] = srcKey;
                string? sName = (string?)cloned.Element(W + "name")?.Attribute(W + "val");
                if (!string.IsNullOrEmpty(sName)) existingStyleNames.Add(sName);
            }

            addedStyles.Add(cloned);
            baseStyles.Root.Add(cloned);
        }

        if (styleIdMap.Count > 0)
        {
            foreach (XElement added in addedStyles)
            {
                RemapStyleRefElement(added.Element(W + "basedOn"), styleIdMap);
                RemapStyleRefElement(added.Element(W + "next"), styleIdMap);
                RemapStyleRefElement(added.Element(W + "link"), styleIdMap);
            }
        }

        return styleIdMap;
    }

    private static string CanonicalStyleKey(XElement styleEl)
    {
        var copy = new XElement(styleEl);
        copy.Attribute(W + "styleId")?.Remove();
        copy.Attribute(W + "default")?.Remove();
        copy.Elements(W + "rsid").Remove();
        return MergePackageHelpers.CanonicalXmlKey(copy);
    }

    private static string AllocateUniqueStyleId(string origId, int docIdx, Dictionary<string, string> existingStyles)
    {
        string candidate = string.Create(CultureInfo.InvariantCulture, $"{origId}_m{docIdx}");
        int suffix = 2;
        while (existingStyles.ContainsKey(candidate))
        {
            candidate = string.Create(CultureInfo.InvariantCulture, $"{origId}_m{docIdx}_{suffix++}");
        }

        return candidate;
    }

    private static void RemapStyleRefElement(XElement? refEl, Dictionary<string, string> styleIdMap)
    {
        if (refEl is null) return;
        XAttribute? val = refEl.Attribute(W + "val");
        if (val is not null && styleIdMap.TryGetValue(val.Value, out string? mapped))
        {
            val.Value = mapped;
        }
    }

    private static void RemapStyleNumberingIds(XElement root, Dictionary<int, int> numIdMap)
    {
        foreach (XElement numId in root.Descendants(W + "numId"))
        {
            if (numId.Parent?.Name == W + "numPr") MergePackageHelpers.RemapIntAttribute(numId, W + "val", numIdMap);
        }
    }

    private static Dictionary<int, int> MergeNumbering(TemplatePackage srcPkg, TemplatePackage basePkg, int docIdx)
    {
        var numIdMap = new Dictionary<int, int>();
        if (!srcPkg.XmlParts.TryGetValue(NumberingPartPath, out XDocument? srcNumDoc) || srcNumDoc.Root is null) return numIdMap;
        if (!basePkg.XmlParts.TryGetValue(NumberingPartPath, out XDocument? baseNumDoc) || baseNumDoc.Root is null)
        {
            basePkg.XmlParts[NumberingPartPath] = new XDocument(srcNumDoc);
            basePkg.SetOverrideContentType(NumberingPartPath, NumberingContentType);
            MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, RelNumbering, "numbering.xml");
            return numIdMap;
        }

        PropagateRootNamespacesAndIgnorable(srcNumDoc.Root, baseNumDoc.Root);
        XElement baseRoot = baseNumDoc.Root;
        int maxAbstractId = baseRoot.Elements(W + "abstractNum")
            .Select(e => int.TryParse((string?)e.Attribute(W + "abstractNumId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0)
            .DefaultIfEmpty(0).Max();
        int maxNumId = baseRoot.Elements(W + "num")
            .Select(e => int.TryParse((string?)e.Attribute(W + "numId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0)
            .DefaultIfEmpty(0).Max();

        var abstractIdMap = new Dictionary<int, int>();
        XElement? firstBaseNum = baseRoot.Elements(W + "num").FirstOrDefault();
        XElement? macAtCleanup = baseRoot.Element(W + "numIdMacAtCleanup");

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

            if (macAtCleanup is not null) macAtCleanup.AddBeforeSelf(clonedNum);
            else baseRoot.Add(clonedNum);
        }

        return numIdMap;
    }

    private static void MergeSettings(TemplatePackage srcPkg, TemplatePackage basePkg)
    {
        if (!srcPkg.XmlParts.TryGetValue(SettingsPartPath, out XDocument? srcSettings) || srcSettings.Root is null) return;
        if (!basePkg.XmlParts.TryGetValue(SettingsPartPath, out XDocument? baseSettings) || baseSettings.Root is null)
        {
            basePkg.XmlParts[SettingsPartPath] = new XDocument(srcSettings);
            basePkg.SetOverrideContentType(SettingsPartPath, SettingsContentType);
            MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, RelSettings, "settings.xml");
            return;
        }

        if (srcSettings.Root.Element(W + "evenAndOddHeaders") is not null &&
            baseSettings.Root.Element(W + "evenAndOddHeaders") is null)
        {
            TemplateXmlHelpers.InsertElementInSchemaOrder(
                baseSettings.Root,
                new XElement(W + "evenAndOddHeaders"),
                WordAdvancedXmlWriter.SettingsChildOrder);
        }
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
        if (!srcPkg.XmlParts.TryGetValue(CommentsPartPath, out XDocument? srcDoc) || srcDoc.Root is null) return map;

        List<XElement> srcItems = srcDoc.Root.Elements(W + "comment").ToList();
        if (srcItems.Count == 0) return map;

        XDocument baseComments = EnsureCommentsPart(basePkg);
        PropagateRootNamespacesAndIgnorable(srcDoc.Root, baseComments.Root);
        Dictionary<string, string> commentRidMap = CopySimplePartRelationships(srcPkg, basePkg, CommentsPartPath, CommentsPartPath, docIdx, state);
        var emptyMap = new Dictionary<int, int>();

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
                bookmarkIdMap, bookmarkNameMap, revisionIdMap, state);
            baseComments.Root!.Add(cloned);
        }

        return map;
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

    private static void RemapClonedElement(
        XElement root, Dictionary<string, string> ridMap, Dictionary<string, string> styleIdMap,
        Dictionary<int, int> numIdMap, Dictionary<int, int> footnoteIdMap, Dictionary<int, int> endnoteIdMap,
        Dictionary<int, int> commentIdMap, Dictionary<int, int> bookmarkIdMap,
        Dictionary<string, string> bookmarkNameMap, Dictionary<int, int> revisionIdMap,
        MergeState state)
    {
        MergePackageHelpers.RemapRelAttributes(root, ridMap, R);
        foreach (XElement el in root.DescendantsAndSelf())
        {
            string local = el.Name.LocalName;
            if (el.Name == Wp + "docPr" || local == "cNvPr")
            {
                el.SetAttributeValue("id", (++state.MaxDocPrId).ToString(CultureInfo.InvariantCulture));
            }
            else if (styleIdMap.Count > 0 && (el.Name == W + "pStyle" || el.Name == W + "rStyle" || el.Name == W + "tblStyle"))
            {
                RemapStyleRefElement(el, styleIdMap);
            }
            else if (el.Name == W + "bookmarkStart" || el.Name == W + "bookmarkEnd")
            {
                XAttribute? idAttr = el.Attribute(W + "id");
                if (idAttr is not null && int.TryParse(idAttr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldBmId))
                {
                    if (!bookmarkIdMap.TryGetValue(oldBmId, out int newBmId)) bookmarkIdMap[oldBmId] = newBmId = ++state.MaxBookmarkId;
                    idAttr.Value = newBmId.ToString(CultureInfo.InvariantCulture);
                }

                if (el.Name == W + "bookmarkStart" && bookmarkNameMap.Count > 0)
                {
                    XAttribute? nameAttr = el.Attribute(W + "name");
                    if (nameAttr is not null && bookmarkNameMap.TryGetValue(nameAttr.Value, out string? newName))
                    {
                        nameAttr.Value = newName;
                    }
                }
            }
            else if (el.Name == W + "hyperlink" && bookmarkNameMap.Count > 0)
            {
                XAttribute? anchorAttr = el.Attribute(W + "anchor");
                if (anchorAttr is not null && bookmarkNameMap.TryGetValue(anchorAttr.Value, out string? newAnchor))
                {
                    anchorAttr.Value = newAnchor;
                }
            }
            else if ((el.Name == W + "instrText" || el.Name == W + "delInstrText") && bookmarkNameMap.Count > 0)
            {
                RewriteFieldBookmarkReference(el, bookmarkNameMap);
            }
            else if (IsRevisionElementWithWordId(el))
            {
                XAttribute? revIdAttr = el.Attribute(W + "id");
                if (revIdAttr is not null && int.TryParse(revIdAttr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldRevId))
                {
                    if (!revisionIdMap.TryGetValue(oldRevId, out int newRevId)) revisionIdMap[oldRevId] = newRevId = ++state.MaxRevisionId;
                    revIdAttr.Value = newRevId.ToString(CultureInfo.InvariantCulture);
                }
            }
            else if (el.Name == W + "footnoteReference") MergePackageHelpers.RemapIntAttribute(el, W + "id", footnoteIdMap);
            else if (el.Name == W + "endnoteReference") MergePackageHelpers.RemapIntAttribute(el, W + "id", endnoteIdMap);
            else if (el.Name == W + "commentRangeStart" || el.Name == W + "commentRangeEnd" || el.Name == W + "commentReference")
                MergePackageHelpers.RemapIntAttribute(el, W + "id", commentIdMap);
            else if (el.Name == W + "numId" && el.Parent?.Name == W + "numPr")
                MergePackageHelpers.RemapIntAttribute(el, W + "val", numIdMap);
        }
    }

    private static bool IsRevisionElementWithWordId(XElement el) =>
        el.Name.Namespace == W &&
        el.Name.LocalName is "ins" or "del" or "moveFrom" or "moveTo" or
            "moveFromRangeStart" or "moveFromRangeEnd" or "moveToRangeStart" or "moveToRangeEnd" or
            "cellIns" or "cellDel" or "cellMerge" or
            "rPrChange" or "pPrChange" or "tblPrChange" or "trPrChange" or "tcPrChange" or "sectPrChange" or "tblGridChange";

    private static void RewriteFieldBookmarkReference(XElement instrEl, Dictionary<string, string> bookmarkNameMap)
    {
        string raw = instrEl.Value;
        string[] tokens = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length >= 2 &&
            (string.Equals(tokens[0], "REF", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(tokens[0], "PAGEREF", StringComparison.OrdinalIgnoreCase)) &&
            bookmarkNameMap.TryGetValue(tokens[1], out string? mapped))
        {
            int idx = raw.IndexOf(tokens[1], StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                TemplateXmlHelpers.SetTextPreservingWhitespace(
                    instrEl,
                    string.Concat(raw.AsSpan(0, idx), mapped, raw.AsSpan(idx + tokens[1].Length)));
            }
        }
    }

    private static void PropagateRootNamespacesAndIgnorable(XElement? srcRoot, XElement? dstRoot)
    {
        if (srcRoot is null || dstRoot is null) return;
        foreach (XAttribute attr in srcRoot.Attributes())
        {
            if (attr.IsNamespaceDeclaration && dstRoot.Attribute(attr.Name) is null)
            {
                dstRoot.Add(new XAttribute(attr.Name, attr.Value));
            }
        }

        string? srcIgnorable = (string?)srcRoot.Attribute(Mc + "Ignorable");
        if (string.IsNullOrWhiteSpace(srcIgnorable)) return;

        if (dstRoot.Attribute(XNamespace.Xmlns + "mc") is null) dstRoot.Add(new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName));
        var prefixes = new HashSet<string>(StringComparer.Ordinal);
        string? existing = (string?)dstRoot.Attribute(Mc + "Ignorable");
        if (!string.IsNullOrWhiteSpace(existing))
        {
            foreach (string p in existing.Split(' ', StringSplitOptions.RemoveEmptyEntries)) prefixes.Add(p);
        }

        foreach (string p in srcIgnorable.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (dstRoot.GetNamespaceOfPrefix(p) is not null) prefixes.Add(p);
        }

        if (prefixes.Count > 0) dstRoot.SetAttributeValue(Mc + "Ignorable", string.Join(' ', prefixes));
    }

    private static void ScanBasePackageState(
        TemplatePackage pkg,
        out uint maxDocPrId,
        out int maxBookmarkId,
        out int maxRevisionId,
        out List<string> bookmarkNames,
        out List<string> customXmlItemIds)
    {
        maxDocPrId = 0;
        maxBookmarkId = 0;
        maxRevisionId = 0;
        bookmarkNames = new List<string>();
        customXmlItemIds = new List<string>();

        foreach (KeyValuePair<string, XDocument> kvp in pkg.XmlParts)
        {
            if (kvp.Value.Root is null) continue;
            if (kvp.Key.StartsWith("customXml/", StringComparison.OrdinalIgnoreCase))
            {
                string? itemId = ReadLocalAttr(kvp.Value.Root, "itemID");
                if (!string.IsNullOrWhiteSpace(itemId))
                {
                    customXmlItemIds.Add(WordContentControlModel.NormalizeStoreItemId(itemId));
                }

                continue;
            }

            if (!kvp.Key.StartsWith("word/", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (XElement el in kvp.Value.Root.Descendants())
            {
                if (el.Name == Wp + "docPr" || el.Name.LocalName == "cNvPr")
                {
                    if (uint.TryParse((string?)el.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v) && v > maxDocPrId)
                        maxDocPrId = v;
                }
                else if (el.Name == W + "bookmarkStart" || el.Name == W + "bookmarkEnd")
                {
                    if (int.TryParse((string?)el.Attribute(W + "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v > maxBookmarkId)
                        maxBookmarkId = v;
                    if (el.Name == W + "bookmarkStart")
                    {
                        string? name = (string?)el.Attribute(W + "name");
                        if (!string.IsNullOrWhiteSpace(name)) bookmarkNames.Add(name);
                    }
                }
                else if (IsRevisionElementWithWordId(el))
                {
                    if (int.TryParse((string?)el.Attribute(W + "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v > maxRevisionId)
                        maxRevisionId = v;
                }
            }
        }
    }

    private static string? ReadLocalAttr(XElement el, string localName)
    {
        foreach (XAttribute attr in el.Attributes())
        {
            if (attr.Name.LocalName == localName) return attr.Value;
        }

        return null;
    }

    private static Dictionary<string, string> BuildBookmarkNameRemap(XDocument srcDoc, HashSet<string> usedNames, int docIdx)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (srcDoc.Root is null) return map;

        foreach (XElement bm in srcDoc.Root.Descendants(W + "bookmarkStart"))
        {
            string? name = (string?)bm.Attribute(W + "name");
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith('_') || map.ContainsKey(name)) continue;
            if (!usedNames.Add(name))
            {
                int suffix = docIdx + 1;
                string candidate;
                do
                {
                    string suf = "_" + suffix.ToString(CultureInfo.InvariantCulture);
                    int maxBase = Math.Max(1, 40 - suf.Length);
                    candidate = (name.Length > maxBase ? name[..maxBase] : name) + suf;
                    suffix++;
                } while (!usedNames.Add(candidate));
                map[name] = candidate;
            }
        }

        return map;
    }

    private static int FindMaxWordAnnotationId(TemplatePackage pkg, string partPath, string elemLocalName) =>
        pkg.XmlParts.TryGetValue(partPath, out XDocument? doc) && doc.Root is not null
            ? Math.Max(0, doc.Root.Elements(W + elemLocalName)
                .Select(el => int.TryParse((string?)el.Attribute(W + "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0)
                .DefaultIfEmpty(0).Max())
            : 0;
}
