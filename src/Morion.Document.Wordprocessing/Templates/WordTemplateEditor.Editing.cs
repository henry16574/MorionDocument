using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Equations;
using Morion.Document.Media;
using Morion.Document.Styling;
using Morion.Document.Word;

namespace Morion.Document.Templates;

public sealed partial class WordTemplateEditor
{
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private static readonly XNamespace V = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace O = "urn:schemas-microsoft-com:office:office";

    private const string RelHeader = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/header";
    private const string RelFooter = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/footer";
    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private const string RelSettings = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings";
    private const string HeaderContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml";
    private const string FooterContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.footer+xml";
    private const string SettingsContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml";

    private static readonly string[] SectPrChildOrder =
    {
        "headerReference", "footerReference", "footnotePr", "endnotePr", "type", "pgSz", "pgMar", "paperSrc",
        "pgBorders", "lnNumType", "pgNumType", "cols", "formProt", "vAlign", "noEndnote", "titlePg", "textDirection",
        "bidi", "rtlGutter", "docGrid", "printerSettings", "sectPrChange"
    };

    /// <summary>Performs the set metadata operation.</summary>
    public WordTemplateEditor SetMetadata(Action<DocumentMetadata> configure)
    {
        TemplateEditingHelpers.ApplyMetadata(_package, configure);
        return this;
    }

    /// <summary>Performs the insert paragraph before operation.</summary>
    public WordTemplateEditor InsertParagraphBefore(string markerText, string text) =>
        InsertParagraphBefore(markerText, p => p.SpacingAfterPt(6).LineSpacing(1.15).AddText(text ?? string.Empty));

    /// <summary>Performs the insert paragraph before operation.</summary>
    public WordTemplateEditor InsertParagraphBefore(string markerText, Action<WordParagraphBuilder> configure) =>
        InsertParagraphRelative(markerText, configure, before: true);

    /// <summary>Performs the insert paragraph after operation.</summary>
    public WordTemplateEditor InsertParagraphAfter(string markerText, string text) =>
        InsertParagraphAfter(markerText, p => p.SpacingAfterPt(6).LineSpacing(1.15).AddText(text ?? string.Empty));

    /// <summary>Performs the insert paragraph after operation.</summary>
    public WordTemplateEditor InsertParagraphAfter(string markerText, Action<WordParagraphBuilder> configure) =>
        InsertParagraphRelative(markerText, configure, before: false);

    /// <summary>Performs the append heading operation.</summary>
    public WordTemplateEditor AppendHeading(string text, int level = 1, string? bookmarkName = null)
    {
        int clamped = Math.Clamp(level, 1, 4);
        double size = clamped switch { 1 => 16, 2 => 13.5, 3 => 11.5, _ => 10.5 };
        string color = clamped == 1 ? DocumentFluentPalette.BrandPrimary : DocumentFluentPalette.TextPrimary;

        var p = new WordParagraphBuilder { StyleId = $"Heading{clamped.ToString(CultureInfo.InvariantCulture)}", OutlineLevel = clamped - 1 };
        p.SpacingBeforePt(clamped == 1 ? 14 : 10).SpacingAfterPt(4).KeepNext();
        p.AddRun(text ?? string.Empty, r => r.Bold().FontSize(size).Color(color));
        if (!string.IsNullOrWhiteSpace(bookmarkName)) p.WithBookmark(bookmarkName);

        WordBuildContext ctx = CreateTemplateBuildContext(MainPartPath);
        InsertBeforeTrailingSectPr(WordXmlWriter.BuildParagraphElement(p, ctx.Document, ctx: ctx));
        WordAdvancedXmlWriter.FlushToTemplatePackage(ctx);
        return this;
    }

    /// <summary>Performs the append page break operation.</summary>
    public WordTemplateEditor AppendPageBreak()
    {
        InsertBeforeTrailingSectPr(new XElement(W + "p", new XElement(W + "r", new XElement(W + "br", new XAttribute(W + "type", "page")))));
        return this;
    }

    /// <summary>Performs the append table operation.</summary>
    public WordTemplateEditor AppendTable(Action<WordTableBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var table = new WordTableBuilder();
        configure(table);
        WordBuildContext ctx = CreateTemplateBuildContext(MainPartPath, CreatePageSetupSnapshot());
        InsertBeforeTrailingSectPr(WordTableXmlWriter.BuildTableElement(table, ctx.Document, ctx));
        WordAdvancedXmlWriter.FlushToTemplatePackage(ctx);
        return this;
    }

    /// <summary>Performs the append image operation.</summary>
    public WordTemplateEditor AppendImage(string imagePath, Action<WordImageBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return AppendImage(File.ReadAllBytes(imagePath), configure);
    }

    /// <summary>Performs the append image operation.</summary>
    public WordTemplateEditor AppendImage(byte[] bytes, Action<WordImageBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var options = new WordImageBuilder();
        configure?.Invoke(options);
        return AppendImageInternal(bytes, options);
    }

    /// <summary>Sets the document header text, optionally targeting a specific 0-based section and header variant (<c>Default</c>/<c>First</c>/<c>Even</c>).</summary>
    public WordTemplateEditor SetHeader(
        string text,
        TextAlignment align = TextAlignment.Right,
        int? sectionIndex = null,
        WordHeaderFooterType type = WordHeaderFooterType.Default) =>
        SetSectionBannerCore(
            isHeader: true,
            sectionIndex: sectionIndex,
            type: type,
            buildParagraph: () => new WordDocumentBuilder().WithHeader(text ?? string.Empty, align).HeaderParagraph!);

    /// <summary>Sets the document footer text, optionally targeting a specific 0-based section and footer variant (<c>Default</c>/<c>First</c>/<c>Even</c>).</summary>
    public WordTemplateEditor SetFooter(
        string text,
        TextAlignment align = TextAlignment.Center,
        bool includePageNumbers = false,
        int? sectionIndex = null,
        WordHeaderFooterType type = WordHeaderFooterType.Default) =>
        SetSectionBannerCore(
            isHeader: false,
            sectionIndex: sectionIndex,
            type: type,
            buildParagraph: () => new WordDocumentBuilder().WithFooter(text ?? string.Empty, align, includePageNumbers).FooterParagraph!);

    /// <summary>Performs the set watermark operation.</summary>
    public WordTemplateEditor SetWatermark(string text, Action<DocumentWatermarkOptions>? configure = null)
    {
        WordDocumentBuilder snapshot = CreatePageSetupSnapshot();
        snapshot.WatermarkOptions = DocumentWatermarkOptions.CreateText(text, configure);
        XDocument tempHdr = BuildHeaderFromSnapshot(snapshot, out _);

        (_, XDocument hdrDoc) = GetOrCreateHeaderPart();
        EnsureNamespaceAttr(hdrDoc.Root!, "v", V.NamespaceName);
        EnsureNamespaceAttr(hdrDoc.Root!, "o", O.NamespaceName);
        RemoveHeaderWatermarks(hdrDoc.Root!);
        hdrDoc.Root!.AddFirst(tempHdr.Root!.Elements(W + "p").First());
        return this;
    }

    /// <summary>Performs the set image watermark operation.</summary>
    public WordTemplateEditor SetImageWatermark(byte[] imageBytes, Action<DocumentWatermarkOptions>? configure = null)
    {
        WordDocumentBuilder snapshot = CreatePageSetupSnapshot();
        snapshot.WatermarkOptions = DocumentWatermarkOptions.CreateImage(imageBytes, configure);
        XDocument tempHdr = BuildHeaderFromSnapshot(snapshot, out var media);

        (string hdrPart, XDocument hdrDoc) = GetOrCreateHeaderPart();
        EnsureNamespaceAttr(hdrDoc.Root!, "wp", Wp.NamespaceName);
        EnsureNamespaceAttr(hdrDoc.Root!, "r", R.NamespaceName);
        RemoveHeaderWatermarks(hdrDoc.Root!);
        RemapAndInsertHeaderMediaParagraphs(tempHdr, hdrPart, hdrDoc, media);
        return this;
    }

    /// <summary>Performs the set background color operation.</summary>
    public WordTemplateEditor SetBackgroundColor(string hex)
    {
        string normalized = DocumentColor.NormalizeHex(hex);
        XElement root = _package.GetRequiredXml(MainPartPath).Root ?? throw new InvalidDataException("word/document.xml is missing root.");
        if (root.Element(W + "background") is { } existingBg)
        {
            existingBg.SetAttributeValue(W + "color", normalized);
            existingBg.Attribute(W + "themeColor")?.Remove();
            existingBg.Attribute(W + "themeTint")?.Remove();
            existingBg.Attribute(W + "themeShade")?.Remove();
        }
        else
        {
            root.AddFirst(new XElement(W + "background", new XAttribute(W + "color", normalized)));
        }

        EnsureDisplayBackgroundShapeInSettings();
        return this;
    }

    /// <summary>Performs the set background image operation.</summary>
    public WordTemplateEditor SetBackgroundImage(byte[] imageBytes, double opacity = 1.0)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        WordDocumentBuilder snapshot = CreatePageSetupSnapshot();
        snapshot.WithBackgroundImage(imageBytes, opacity);
        XDocument tempHdr = BuildHeaderFromSnapshot(snapshot, out var media);

        (string hdrPart, XDocument hdrDoc) = GetOrCreateHeaderPart();
        EnsureNamespaceAttr(hdrDoc.Root!, "wp", Wp.NamespaceName);
        EnsureNamespaceAttr(hdrDoc.Root!, "r", R.NamespaceName);
        foreach (XElement p in hdrDoc.Root!.Elements(W + "p")
            .Where(p => string.Equals((string?)p.Descendants(Wp + "docPr").FirstOrDefault()?.Attribute("name"), "Background Image", StringComparison.Ordinal))
            .ToList()) p.Remove();

        RemapAndInsertHeaderMediaParagraphs(tempHdr, hdrPart, hdrDoc, media);
        EnsureDisplayBackgroundShapeInSettings();
        return this;
    }

    /// <summary>Appends a native OMML mathematical equation paragraph into the template body before final <c>w:sectPr</c>.</summary>
    public WordTemplateEditor InsertEquation(string latex, Action<MathEquationOptionsBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(latex);
        var tempDoc = new WordDocumentBuilder().AddEquation(latex, configure);
        XDocument tempXml = TemplatePackage.Open(tempDoc.ToBytes(), MainPartPath).GetRequiredXml(MainPartPath);
        XElement? eqPara = tempXml.Root?.Element(W + "body")?.Elements(W + "p").FirstOrDefault();
        if (eqPara is not null)
        {
            XElement body = GetBodyElement();
            XElement? sectPr = body.Elements(W + "sectPr").LastOrDefault();
            if (sectPr is not null) sectPr.AddBeforeSelf(new XElement(eqPara));
            else body.Add(new XElement(eqPara));
        }
        return this;
    }

    /// <summary>Performs the extract images operation.</summary>
    public IReadOnlyList<OoxmlExtractedImage> ExtractImages() => OoxmlImageExtractor.Extract(ToBytes());

    /// <summary>Performs the compress images operation.</summary>
    public OoxmlImageCompressionReport CompressImages(OoxmlImageCompressionOptions? options = null) =>
        OoxmlImageCompressor.CompressPackageInPlace(_package, options);

    /// <summary>Performs the apply theme operation.</summary>
    public WordTemplateEditor ApplyTheme(OoxmlTheme theme)
    {
        WordThemeApplier.ApplyToWord(_package, theme);
        return this;
    }

    /// <summary>Performs the apply theme operation.</summary>
    public WordTemplateEditor ApplyTheme(string presetNameOrPath) =>
        ApplyTheme(OoxmlThemeApplierShared.ResolveTheme(presetNameOrPath));

    /// <summary>Performs the extract theme operation.</summary>
    public OoxmlTheme ExtractTheme() =>
        OoxmlThemeXmlCodec.ExtractThemeFromPackage(ToBytes());

    private WordTemplateEditor InsertParagraphRelative(string markerText, Action<WordParagraphBuilder> configure, bool before)
    {
        ArgumentException.ThrowIfNullOrEmpty(markerText);
        ArgumentNullException.ThrowIfNull(configure);

        XElement? targetP = GetBodyElement().Descendants(W + "p").FirstOrDefault(p =>
            string.Concat(p.Descendants(W + "t").Select(t => t.Value)).Contains(markerText, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"No paragraph containing '{markerText}' was found.");

        var pb = new WordParagraphBuilder();
        configure(pb);
        WordBuildContext ctx = CreateTemplateBuildContext(MainPartPath);
        ctx.ReserveExplicitCommentIdsFromParagraph(pb);
        XElement newP = WordXmlWriter.BuildParagraphElement(pb, ctx.Document, ctx: ctx);
        WordAdvancedXmlWriter.FlushToTemplatePackage(ctx);
        if (before) targetP.AddBeforeSelf(newP);
        else targetP.AddAfterSelf(newP);
        return this;
    }

    private WordBuildContext CreateTemplateBuildContext(string partPath, WordDocumentBuilder? doc = null)
    {
        uint maxBm = FindMaxWordBookmarkId();
        var ctx = new WordBuildContext(_package, doc ?? new WordDocumentBuilder())
        {
            CurrentPartPath = partPath,
            NextBookmarkId = (int)Math.Min(int.MaxValue - 1000, maxBm + 1),
            NextFootnoteId = FindMaxPartElementId("word/footnotes.xml", W + "footnote", W + "id") + 1,
            NextEndnoteId = FindMaxPartElementId("word/endnotes.xml", W + "endnote", W + "id") + 1,
            NextCommentId = FindMaxPartElementId("word/comments.xml", W + "comment", W + "id") + 1,
            DocPrId = GetNextDocPrId()
        };
        if (ctx.NextFootnoteId < 1) ctx.NextFootnoteId = 1;
        if (ctx.NextEndnoteId < 1) ctx.NextEndnoteId = 1;
        if (ctx.NextCommentId < 1) ctx.NextCommentId = 1;
        return ctx;
    }

    private int FindMaxPartElementId(string partPath, XName elementName, XName idAttrName)
    {
        int max = 0;
        if (_package.XmlParts.TryGetValue(partPath, out XDocument? doc) && doc.Root is not null)
        {
            foreach (XElement el in doc.Root.Elements(elementName))
            {
                if (int.TryParse((string?)el.Attribute(idAttrName), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id > max)
                {
                    max = id;
                }
            }
        }
        return max;
    }

    private void InsertBeforeTrailingSectPr(XElement elem)
    {
        XElement body = GetBodyElement();
        if (body.Element(W + "sectPr") is { } sectPr) sectPr.AddBeforeSelf(elem);
        else body.Add(elem);
    }

    private WordDocumentBuilder CreatePageSetupSnapshot()
    {
        var doc = new WordDocumentBuilder();
        XElement? sectPr = GetAllSectionsInOrder().LastOrDefault();
        if (sectPr is null) return doc;

        XElement? pgSz = sectPr.Element(W + "pgSz");
        if (int.TryParse((string?)pgSz?.Attribute(W + "w"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int wTwips) &&
            int.TryParse((string?)pgSz?.Attribute(W + "h"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hTwips) &&
            wTwips > 0 && hTwips > 0)
        {
            bool landscape = string.Equals((string?)pgSz?.Attribute(W + "orient"), "landscape", StringComparison.OrdinalIgnoreCase);
            doc.WithPageSetup(p =>
            {
                p.SizeInches((landscape ? hTwips : wTwips) / 1440.0, (landscape ? wTwips : hTwips) / 1440.0);
                if (landscape) p.Landscape(); else p.Portrait();
            });
        }

        if (sectPr.Element(W + "pgMar") is { } pgMar)
        {
            doc.WithPageSetup(p => p.MarginsInches(
                ParseTwipsInches(pgMar.Attribute(W + "top"), 1.0), ParseTwipsInches(pgMar.Attribute(W + "right"), 1.0),
                ParseTwipsInches(pgMar.Attribute(W + "bottom"), 1.0), ParseTwipsInches(pgMar.Attribute(W + "left"), 1.0)));
        }

        string? textDirVal = (string?)sectPr.Element(W + "textDirection")?.Attribute(W + "val");
        XElement? bidiEl = sectPr.Element(W + "bidi");
        string? bidiVal = (string?)bidiEl?.Attribute(W + "val");
        bool sectionBidi = bidiEl is not null &&
                           !string.Equals(bidiVal, "0", StringComparison.Ordinal) &&
                           !string.Equals(bidiVal, "false", StringComparison.OrdinalIgnoreCase) &&
                           !string.Equals(bidiVal, "off", StringComparison.OrdinalIgnoreCase);
        WordWritingDirection dir = WordWritingDirectionHelper.FromOoxml(textDirVal, sectionBidi);
        doc.WithPageSetup(p => p.WithWritingDirection(dir));
        return doc;
    }

    private static double ParseTwipsInches(XAttribute? attr, double fallback) =>
        double.TryParse((string?)attr, NumberStyles.Float, CultureInfo.InvariantCulture, out double tw) && double.IsFinite(tw)
            ? Math.Abs(tw) / 1440.0
            : fallback;

    private void EnsureDocumentRootNamespaces()
    {
        XElement root = _package.GetRequiredXml(MainPartPath).Root!;
        EnsureNamespaceAttr(root, "r", R.NamespaceName);
        EnsureNamespaceAttr(root, "wp", Wp.NamespaceName);
    }

    private static void EnsureNamespaceAttr(XElement root, string prefix, string ns)
    {
        if (root.Attribute(XNamespace.Xmlns + prefix) is null) root.Add(new XAttribute(XNamespace.Xmlns + prefix, ns));
    }

    private uint GetNextDocPrId()
    {
        uint max = 0;
        foreach (XDocument doc in _package.XmlParts.Values)
        {
            foreach (XElement el in doc.Descendants())
            {
                if ((el.Name == Wp + "docPr" || el.Name.LocalName == "cNvPr") &&
                    uint.TryParse((string?)el.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id) &&
                    id > max)
                {
                    max = id;
                }
            }
        }

        return max + 1;
    }

    private (string PartPath, XDocument Doc) GetOrCreateHeaderPart() =>
        GetOrCreateSectionBannerPart("word/header1.xml", W + "hdr", HeaderContentType, RelHeader, W + "headerReference");

    private (string PartPath, XDocument Doc) GetOrCreateSectionBannerPart(
        string fallbackPartPath,
        XName rootName,
        string contentType,
        string relType,
        XName sectionRefName)
    {
        string targetPartPath = ResolveExistingDefaultBannerPart(sectionRefName) ?? fallbackPartPath;
        if (!_package.XmlParts.TryGetValue(targetPartPath, out XDocument? bannerDoc) || bannerDoc.Root is null)
        {
            bannerDoc = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(rootName,
                    new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName)));
            _package.XmlParts[targetPartPath] = bannerDoc;
        }

        _package.SetOverrideContentType(targetPartPath, contentType);
        string relTarget = TemplatePackage.BuildRelativeTarget("word", targetPartPath);
        EnsureSectionReference(sectionRefName, EnsureDocumentRelationship(relType, relTarget));
        return (targetPartPath, bannerDoc);
    }

    private string? ResolveExistingDefaultBannerPart(XName refName)
    {
        if (!_package.XmlParts.TryGetValue(TemplatePackage.BuildRelsPath(MainPartPath), out XDocument? rels) || rels.Root is null)
        {
            return null;
        }

        foreach (XElement sectPr in GetAllSectionsInOrder())
        {
            foreach (XElement refEl in sectPr.Elements(refName))
            {
                string? typeVal = (string?)refEl.Attribute(W + "type");
                if (!string.IsNullOrEmpty(typeVal) && !string.Equals(typeVal, "default", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? rid = (string?)refEl.Attribute(R + "id");
                if (string.IsNullOrEmpty(rid)) continue;
                string? target = (string?)rels.Root.Elements()
                    .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                         string.Equals((string?)e.Attribute("Id"), rid, StringComparison.Ordinal))
                    ?.Attribute("Target");
                if (!string.IsNullOrEmpty(target))
                {
                    return OoxmlPackageValidator.ResolveTargetPath("word", target);
                }
            }
        }

        return null;
    }

    private string EnsureDocumentRelationship(string relType, string target)
    {
        XDocument rels = _package.GetOrCreateRels(MainPartPath);
        XElement? existing = rels.Descendants().FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), relType, StringComparison.Ordinal) &&
            string.Equals((string?)e.Attribute("Target"), target, StringComparison.OrdinalIgnoreCase));
        return existing is not null ? (string)existing.Attribute("Id")! : _package.AddRelationship(MainPartPath, relType, target);
    }

    private void EnsureSectionReference(XName refName, string rid)
    {
        foreach (XElement sectPr in GetAllSectionsInOrder())
        {
            XElement? defaultRef = sectPr.Elements(refName).FirstOrDefault(e =>
            {
                string? t = (string?)e.Attribute(W + "type");
                return string.IsNullOrEmpty(t) || string.Equals(t, "default", StringComparison.OrdinalIgnoreCase);
            });

            if (defaultRef is not null)
            {
                defaultRef.SetAttributeValue(W + "type", "default");
                defaultRef.SetAttributeValue(R + "id", rid);
            }
            else
            {
                TemplateXmlHelpers.InsertElementInSchemaOrder(sectPr,
                    new XElement(refName, new XAttribute(W + "type", "default"), new XAttribute(R + "id", rid)), SectPrChildOrder);
            }
        }
    }

    private static bool IsHeaderVisualParagraph(XElement p) =>
        p.Descendants(V + "shape").Any() || p.Descendants(Wp + "anchor").Any();

    private static void RemoveHeaderWatermarks(XElement hdrRoot)
    {
        foreach (XElement p in hdrRoot.Elements(W + "p").ToList())
        {
            if (p.Descendants(V + "shape").Any() ||
                string.Equals((string?)p.Descendants(Wp + "docPr").FirstOrDefault()?.Attribute("name"), "Watermark Image", StringComparison.Ordinal))
                p.Remove();
        }
    }

    private static XDocument BuildHeaderFromSnapshot(WordDocumentBuilder snapshot, out List<(string Rid, byte[] Bytes, OoxmlImageInfo Info)> media)
    {
        var opc = new OpcPackageWriter();
        var ctx = new WordBuildContext(opc, snapshot);
        int imgIdx = 0;
        XDocument hdrDoc = WordVisualsXmlWriter.BuildHeaderXml(snapshot, ctx, ref imgIdx);
        media = new List<(string, byte[], OoxmlImageInfo)>();

        if (imgIdx > 0)
        {
            TemplatePackage tmp = TemplatePackage.Open(opc.ToBytes(), "[Content_Types].xml");
            if (tmp.XmlParts.TryGetValue("word/_rels/header1.xml.rels", out XDocument? rels))
            {
                foreach (XElement rel in rels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
                {
                    string? rid = (string?)rel.Attribute("Id");
                    string? target = (string?)rel.Attribute("Target");
                    if (!string.IsNullOrEmpty(rid) && !string.IsNullOrEmpty(target) &&
                        tmp.BinaryParts.TryGetValue(OoxmlPackageValidator.ResolveTargetPath("word", target), out byte[]? bytes))
                    {
                        media.Add((rid, bytes, OoxmlImageHelper.Inspect(bytes)));
                    }
                }
            }
        }
        return hdrDoc;
    }

    private void RemapAndInsertHeaderMediaParagraphs(
        XDocument tempHdr, string hdrPart, XDocument hdrDoc, List<(string Rid, byte[] Bytes, OoxmlImageInfo Info)> media)
    {
        var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string oldRid, byte[] bytes, OoxmlImageInfo info) in media)
        {
            int nextNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "word/media/");
            string nextNumStr = nextNum.ToString(CultureInfo.InvariantCulture);
            _package.BinaryParts[$"word/media/image{nextNumStr}.{info.Extension}"] = bytes;
            _package.EnsureDefaultContentType(info.Extension, info.ContentType);
            ridMap[oldRid] = _package.AddRelationship(hdrPart, RelImage, $"media/image{nextNumStr}.{info.Extension}");
        }

        foreach (XElement p in tempHdr.Root!.Elements(W + "p"))
        {
            var cloned = new XElement(p);
            foreach (XElement el in cloned.Descendants())
            {
                XAttribute? embedAttr = el.Attribute(R + "embed");
                if (embedAttr is not null && ridMap.TryGetValue(embedAttr.Value, out string? newRid))
                {
                    embedAttr.Value = newRid;
                }
            }
            hdrDoc.Root!.AddFirst(cloned);
        }
    }

    private static readonly string[] SettingsChildOrder =
    {
        "writeProtection", "view", "removePersonalInformation", "removeDateAndTime",
        "doNotDisplayPageBoundaries", "displayBackgroundShape", "printPostScriptOverText",
        "printFractionalCharacterWidth", "printFormsData", "embedTrueTypeFonts",
        "embedSystemFonts", "saveSubsetFonts", "saveFormsData", "mirrorMargins",
        "alignBordersAndEdges", "bordersDoNotSurroundHeader", "bordersDoNotSurroundFooter",
        "gutterAtTop", "hideSpellingErrors", "hideGrammaticalErrors", "activeWritingStyle",
        "proofState", "formsDesign", "attachedTemplate", "linkStyles", "stylePaneFormatFilter",
        "stylePaneSortMethod", "documentType", "mailMerge", "revisionView", "trackRevisions",
        "doNotTrackMoves", "doNotTrackFormatting", "documentProtection", "autoFormatOverride",
        "styleLockTheme", "styleLockStyles", "defaultTabStop", "autoHyphenation",
        "consecutiveHyphenLimit", "hyphenationZone", "doNotHyphenateCaps", "showEnvelope",
        "summaryLength", "clickAndTypeStyle", "defaultTableStyle", "evenAndOddHeaders",
        "bookFoldRevPrinting", "bookFoldPrinting", "bookFoldPrintingSheets",
        "drawingGridHorizontalSpacing", "drawingGridVerticalSpacing",
        "displayHorizontalDrawingGridEvery", "displayVerticalDrawingGridEvery",
        "doNotUseMarginsForDrawingGridOrigin", "drawingGridHorizontalOrigin",
        "drawingGridVerticalOrigin", "doNotShadeFormData", "noPunctuationKerning",
        "characterSpacingControl", "printTwoOnOne", "strictFirstAndLastChars",
        "noLineBreaksAfter", "noLineBreaksBefore", "savePreviewPicture", "doNotValidateAgainstSchema",
        "saveInvalidXml", "ignoreMixedContent", "alwaysShowPlaceholderText", "doNotDemarcateInvalidXml",
        "saveXmlDataOnly", "useXSLTWhenSaving", "saveThroughXslt", "showXMLTags",
        "alwaysMergeEmptyNamespace", "updateFields", "hdrShapeDefaults", "footnotePr",
        "endnotePr", "compat", "docVars", "rsids", "mathPr", "attachedSchema",
        "themeFontLang", "clrSchemeMapping", "doNotIncludeSubdocsInStats",
        "doNotAutoCompressPictures", "forceUpgrade", "captions", "readModeInkLockDown",
        "smartTagType", "schemaLibrary", "shapeDefaults", "doNotEmbedSmartTags",
        "decimalSymbol", "listSeparator"
    };

    private void EnsureDisplayBackgroundShapeInSettings()
    {
        const string settingsPart = "word/settings.xml";
        if (_package.XmlParts.TryGetValue(settingsPart, out XDocument? settingsDoc) && settingsDoc.Root is not null)
        {
            if (settingsDoc.Root.Element(W + "displayBackgroundShape") is null)
                TemplateXmlHelpers.InsertElementInSchemaOrder(settingsDoc.Root, new XElement(W + "displayBackgroundShape"), SettingsChildOrder);
        }
        else
        {
            _package.XmlParts[settingsPart] = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(W + "settings", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName), new XElement(W + "displayBackgroundShape")));
        }
        _package.SetOverrideContentType(settingsPart, SettingsContentType);
        EnsureDocumentRelationship(RelSettings, "settings.xml");
    }
}
