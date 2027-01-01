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
public static partial class WordDocumentMerger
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

    private static readonly Dictionary<int, int> EmptyIntMap = new();
    private static readonly Dictionary<string, string> EmptyOrdinalStringMap = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> EmptyIgnoreCaseStringMap = new(StringComparer.OrdinalIgnoreCase);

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
        public HashSet<string> UsedBookmarkNames { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ExistingCustomXmlItemIds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> UsedParaIds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> UsedDurableIds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, XElement>? BaseStylesById;
        public Dictionary<string, string>? BaseStyleCanonicalKeys;
        public HashSet<string>? ExistingStyleNames;
        public HashSet<string>? DefaultStyleTypes;
        private uint _nextParaIdSeed = 0x2A3B4C50u;
        private uint _nextDurableIdSeed = 0x31425360u;

        public MergeState(TemplatePackage basePkg)
        {
            ScanBasePackageState(
                basePkg,
                out MaxDocPrId,
                out MaxBookmarkId,
                out MaxRevisionId,
                UsedBookmarkNames,
                ExistingCustomXmlItemIds,
                UsedParaIds,
                UsedDurableIds);
            MaxFootnoteId = FindMaxWordAnnotationId(basePkg, FootnotesPartPath, "footnote");
            MaxEndnoteId = FindMaxWordAnnotationId(basePkg, EndnotesPartPath, "endnote");
            MaxCommentId = FindMaxWordAnnotationId(basePkg, CommentsPartPath, "comment");
            NextHeaderNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "word/header", ".xml");
            NextFooterNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "word/footer", ".xml");
            NextCustomXmlNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "customXml/item", ".xml");
        }

        public void EnsureBaseStylesIndexed(XElement baseStylesRoot)
        {
            if (BaseStylesById is not null) return;
            BaseStylesById = new Dictionary<string, XElement>(StringComparer.Ordinal);
            BaseStyleCanonicalKeys = new Dictionary<string, string>(StringComparer.Ordinal);
            ExistingStyleNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DefaultStyleTypes = new HashSet<string>(StringComparer.Ordinal);
            foreach (XElement style in baseStylesRoot.Elements(W + "style"))
            {
                string? id = (string?)style.Attribute(W + "styleId");
                if (!string.IsNullOrEmpty(id)) BaseStylesById[id] = style;
                string? sName = (string?)style.Element(W + "name")?.Attribute(W + "val");
                if (!string.IsNullOrEmpty(sName)) ExistingStyleNames.Add(sName);
                if (string.Equals((string?)style.Attribute(W + "default"), "1", StringComparison.Ordinal))
                {
                    string? type = (string?)style.Attribute(W + "type");
                    if (!string.IsNullOrEmpty(type)) DefaultStyleTypes.Add(type);
                }
            }
        }

        public string GetOrComputeCanonicalStyleKey(string id, XElement styleEl)
        {
            if (!BaseStyleCanonicalKeys!.TryGetValue(id, out string? key))
            {
                key = CanonicalStyleKey(styleEl);
                BaseStyleCanonicalKeys[id] = key;
            }
            return key;
        }

        public string AllocateUniqueParaId()
        {
            while (true)
            {
                _nextParaIdSeed = (_nextParaIdSeed + 1u) & 0x7FFFFFFFu;
                if (_nextParaIdSeed == 0u)
                {
                    _nextParaIdSeed = 1u;
                }

                string candidate = _nextParaIdSeed.ToString("X8", CultureInfo.InvariantCulture);
                if (UsedParaIds.Add(candidate))
                {
                    return candidate;
                }
            }
        }

        public string AllocateUniqueDurableId()
        {
            while (true)
            {
                _nextDurableIdSeed = (_nextDurableIdSeed + 1u) & 0x7FFFFFFFu;
                if (_nextDurableIdSeed == 0u)
                {
                    _nextDurableIdSeed = 1u;
                }

                string candidate = _nextDurableIdSeed.ToString("X8", CultureInfo.InvariantCulture);
                if (UsedDurableIds.Add(candidate))
                {
                    return candidate;
                }
            }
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
        var bookmarkIdMap = new Dictionary<int, int>();
        var revisionIdMap = new Dictionary<int, int>();

        for (int docIdx = 1; docIdx < packages.Count; docIdx++)
        {
            TemplatePackage srcPkg = packages[docIdx];
            XDocument srcDoc = srcPkg.GetRequiredXml(MainPartPath);
            XElement srcBody = srcDoc.Root?.Element(W + "body")
                ?? throw new InvalidDataException($"Source document #{docIdx} is missing <w:body>.");

            PropagateRootNamespacesAndIgnorable(srcDoc.Root, baseDoc.Root);

            Dictionary<int, int> numIdMap = MergeNumbering(srcPkg, basePkg, docIdx, state);
            Dictionary<string, string> styleIdMap = MergeStyles(srcPkg, basePkg, numIdMap, docIdx, state);
            MergeSettings(srcPkg, basePkg);

            bookmarkIdMap.Clear();
            revisionIdMap.Clear();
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
            MergePeople(srcPkg, basePkg);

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

            XNode? curNode = srcBody.FirstNode;
            while (curNode is not null)
            {
                XNode? nextNode = curNode.NextNode;
                if (curNode is XElement child && child.Name != W + "sectPr")
                {
                    child.Remove();
                    RemapClonedElement(
                        child, ridMap, styleIdMap, numIdMap, footnoteIdMap, endnoteIdMap, commentIdMap,
                        bookmarkIdMap, bookmarkNameMap, revisionIdMap, state);
                    InsertBeforeTrailingSectPr(baseBody, trailingSectPr, child);
                }
                curNode = nextNode;
            }

            if (srcTrailingSectPr is not null)
            {
                srcTrailingSectPr.Remove();
                RemapClonedElement(
                    srcTrailingSectPr, ridMap, styleIdMap, numIdMap, EmptyIntMap, EmptyIntMap, EmptyIntMap,
                    bookmarkIdMap, bookmarkNameMap, revisionIdMap, state);

                if (!options.InsertPageBreakBetweenDocuments && srcTrailingSectPr.Element(W + "type") is null)
                {
                    TemplateXmlHelpers.InsertElementInSchemaOrder(
                        srcTrailingSectPr,
                        new XElement(W + "type", new XAttribute(W + "val", "continuous")),
                        SectPrChildOrder);
                }

                if (trailingSectPr is not null)
                {
                    trailingSectPr.ReplaceWith(srcTrailingSectPr);
                    trailingSectPr = srcTrailingSectPr;
                }
                else
                {
                    baseBody.Add(srcTrailingSectPr);
                    trailingSectPr = srcTrailingSectPr;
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
        TemplatePackage srcPkg, TemplatePackage basePkg, Dictionary<int, int> numIdMap, int docIdx, MergeState state)
    {
        if (!srcPkg.XmlParts.TryGetValue(StylesPartPath, out XDocument? srcStyles) || srcStyles.Root is null) return EmptyOrdinalStringMap;
        if (!basePkg.XmlParts.TryGetValue(StylesPartPath, out XDocument? baseStyles) || baseStyles.Root is null)
        {
            if (numIdMap.Count > 0) RemapStyleNumberingIds(srcStyles.Root, numIdMap);
            basePkg.XmlParts[StylesPartPath] = srcStyles;
            basePkg.SetOverrideContentType(StylesPartPath, StylesContentType);
            MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, RelStyles, "styles.xml");
            return EmptyOrdinalStringMap;
        }

        state.EnsureBaseStylesIndexed(baseStyles.Root);
        Dictionary<string, XElement> existingStylesById = state.BaseStylesById!;
        HashSet<string> existingStyleNames = state.ExistingStyleNames!;
        HashSet<string> defaultTypes = state.DefaultStyleTypes!;

        Dictionary<string, string>? styleIdMap = null;
        List<XElement>? addedStyles = null;
        XNode? curNode = srcStyles.Root.FirstNode;
        while (curNode is not null)
        {
            XNode? nextNode = curNode.NextNode;
            if (curNode is not XElement srcStyle || srcStyle.Name != W + "style")
            {
                curNode = nextNode;
                continue;
            }

            string? id = (string?)srcStyle.Attribute(W + "styleId");
            if (string.IsNullOrEmpty(id))
            {
                curNode = nextNode;
                continue;
            }

            if (numIdMap.Count == 0 &&
                existingStylesById.TryGetValue(id, out XElement? existingStyleEl) &&
                XNode.DeepEquals(existingStyleEl, srcStyle))
            {
                curNode = nextNode;
                continue;
            }

            srcStyle.Remove();
            if (numIdMap.Count > 0) RemapStyleNumberingIds(srcStyle, numIdMap);

            string? srcKey = null;
            if (existingStylesById.TryGetValue(id, out XElement? baseStyleForKey))
            {
                string existingKey = state.GetOrComputeCanonicalStyleKey(id, baseStyleForKey);
                srcKey = CanonicalStyleKey(srcStyle);
                if (string.Equals(existingKey, srcKey, StringComparison.Ordinal))
                {
                    curNode = nextNode;
                    continue;
                }

                string newId = AllocateUniqueStyleId(id, docIdx, existingStylesById);
                (styleIdMap ??= new Dictionary<string, string>(StringComparer.Ordinal))[id] = newId;
                srcStyle.SetAttributeValue(W + "styleId", newId);
                srcStyle.Attribute(W + "default")?.Remove();

                XElement? nameEl = srcStyle.Element(W + "name");
                string origName = (string?)nameEl?.Attribute(W + "val") ?? id;
                if (!existingStyleNames.Add(origName))
                {
                    string uniqueName = $"{origName} (m{docIdx})";
                    int k = 2;
                    while (!existingStyleNames.Add(uniqueName)) uniqueName = $"{origName} (m{docIdx}_{k++})";
                    nameEl?.SetAttributeValue(W + "val", uniqueName);
                }

                existingStylesById[newId] = srcStyle;
                state.BaseStyleCanonicalKeys![newId] = srcKey;
            }
            else
            {
                string? type = (string?)srcStyle.Attribute(W + "type");
                if (!string.IsNullOrEmpty(type) && defaultTypes.Contains(type)) srcStyle.Attribute(W + "default")?.Remove();
                existingStylesById[id] = srcStyle;
                string? sName = (string?)srcStyle.Element(W + "name")?.Attribute(W + "val");
                if (!string.IsNullOrEmpty(sName)) existingStyleNames.Add(sName);
            }

            (addedStyles ??= new List<XElement>()).Add(srcStyle);
            baseStyles.Root.Add(srcStyle);
            curNode = nextNode;
        }

        if (styleIdMap is { Count: > 0 } && addedStyles is not null)
        {
            foreach (XElement added in addedStyles)
            {
                RemapStyleRefElement(added.Element(W + "basedOn"), styleIdMap);
                RemapStyleRefElement(added.Element(W + "next"), styleIdMap);
                RemapStyleRefElement(added.Element(W + "link"), styleIdMap);
            }
        }

        return styleIdMap ?? EmptyOrdinalStringMap;
    }

    private static string CanonicalStyleKey(XElement styleEl)
    {
        var copy = new XElement(styleEl);
        copy.Attribute(W + "styleId")?.Remove();
        copy.Attribute(W + "default")?.Remove();
        copy.Elements(W + "rsid").Remove();
        return MergePackageHelpers.CanonicalXmlKey(copy);
    }

    private static string AllocateUniqueStyleId(string origId, int docIdx, Dictionary<string, XElement> existingStyles)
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

    private static void RemapClonedElement(
        XElement root, Dictionary<string, string> ridMap, Dictionary<string, string> styleIdMap,
        Dictionary<int, int> numIdMap, Dictionary<int, int> footnoteIdMap, Dictionary<int, int> endnoteIdMap,
        Dictionary<int, int> commentIdMap, Dictionary<int, int> bookmarkIdMap,
        Dictionary<string, string> bookmarkNameMap, Dictionary<int, int> revisionIdMap,
        MergeState state,
        bool remapParaIds = true)
    {
        MergePackageHelpers.RemapRelAttributes(root, ridMap, R);
        foreach (XElement el in root.DescendantsAndSelf())
        {
            if (remapParaIds && el.HasAttributes)
            {
                XAttribute? paraIdAttr = FindLocalAttr(el, "paraId");
                if (paraIdAttr is not null && !string.IsNullOrWhiteSpace(paraIdAttr.Value) &&
                    !state.UsedParaIds.Add(paraIdAttr.Value))
                {
                    paraIdAttr.Value = state.AllocateUniqueParaId();
                }
            }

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
            int cmdIdx = raw.IndexOf(tokens[0], StringComparison.OrdinalIgnoreCase);
            int searchStart = cmdIdx >= 0 ? cmdIdx + tokens[0].Length : 0;
            int idx = raw.IndexOf(tokens[1], searchStart, StringComparison.OrdinalIgnoreCase);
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
        HashSet<string> bookmarkNames,
        HashSet<string> customXmlItemIds,
        HashSet<string> paraIds,
        HashSet<string> durableIds)
    {
        maxDocPrId = 0;
        maxBookmarkId = 0;
        maxRevisionId = 0;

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

            if (!kvp.Key.StartsWith("word/", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kvp.Key, StylesPartPath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kvp.Key, "word/stylesWithEffects.xml", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kvp.Key, "word/fontTable.xml", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kvp.Key, SettingsPartPath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kvp.Key, "word/webSettings.xml", StringComparison.OrdinalIgnoreCase) ||
                kvp.Key.StartsWith("word/theme/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (XElement el in kvp.Value.Root.Descendants())
            {
                if (el.HasAttributes)
                {
                    foreach (XAttribute attr in el.Attributes())
                    {
                        string attrLocal = attr.Name.LocalName;
                        if (attrLocal is "paraId" or "paraIdParent")
                        {
                            if (!string.IsNullOrWhiteSpace(attr.Value)) paraIds.Add(attr.Value);
                        }
                        else if (attrLocal == "durableId")
                        {
                            if (!string.IsNullOrWhiteSpace(attr.Value)) durableIds.Add(attr.Value);
                        }
                    }
                }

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
        if (srcDoc.Root is null) return EmptyIgnoreCaseStringMap;
        Dictionary<string, string>? map = null;

        foreach (XElement bm in srcDoc.Root.Descendants(W + "bookmarkStart"))
        {
            string? name = (string?)bm.Attribute(W + "name");
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith('_') || (map is not null && map.ContainsKey(name))) continue;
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
                (map ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))[name] = candidate;
            }
        }

        return map ?? EmptyIgnoreCaseStringMap;
    }

    private static int FindMaxWordAnnotationId(TemplatePackage pkg, string partPath, string elemLocalName) =>
        pkg.XmlParts.TryGetValue(partPath, out XDocument? doc) && doc.Root is not null
            ? Math.Max(0, doc.Root.Elements(W + elemLocalName)
                .Select(el => int.TryParse((string?)el.Attribute(W + "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0)
                .DefaultIfEmpty(0).Max())
            : 0;
}
