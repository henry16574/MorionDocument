using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Equations;
using Morion.Document.Media;
using Morion.Document.Presentation;
using Morion.Document.Styling;

namespace Morion.Document.Templates;

public sealed partial class PresentationTemplateEditor
{
    private const string RelSlideLayout = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout";
    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private const string RelChart = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart";
    private const string ChartContentType = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";

    /// <summary>Performs the set metadata operation.</summary>
    public PresentationTemplateEditor SetMetadata(Action<DocumentMetadata> configure)
    {
        TemplateEditingHelpers.ApplyMetadata(_package, configure);
        return this;
    }

    /// <summary>Performs the add slide operation.</summary>
    public PresentationTemplateEditor AddSlide(Action<PresentationSlideBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        PresentationBuilder tempPres = CreateDeckStyledTempPresentation();
        tempPres.AddSlide(configure);
        return ImportGeneratedSlideFromBuilder(tempPres, insertAt1Based: null);
    }

    /// <summary>Appends a native OMML/DrawingML equation box onto an existing slide (<paramref name="slideNumber1Based"/>).</summary>
    public PresentationTemplateEditor InsertEquation(
        int slideNumber1Based,
        string latex,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        Action<MathEquationOptionsBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(latex);
        PresentationBuilder tempPres = CreateDeckStyledTempPresentation();
        tempPres.AddSlide(s => s.AddEquation(latex, xInches, yInches, wInches, hInches, configure));
        TemplatePackage tmp = TemplatePackage.Open(tempPres.ToBytes(), MainPartPath);
        XElement? eqSp = tmp.GetRequiredXml("ppt/slides/slide1.xml").Descendants(P + "sp").LastOrDefault();
        if (eqSp is not null)
        {
            string slidePart = ResolveSlidePartByIndex(slideNumber1Based);
            XDocument sldDoc = _package.GetRequiredXml(slidePart);
            XElement? spTree = sldDoc.Root?.Descendants(P + "spTree").FirstOrDefault();
            if (spTree is not null)
            {
                var clone = new XElement(eqSp);
                uint nextId = GetMaxShapeId(spTree) + 1;
                clone.Descendants(P + "cNvPr").FirstOrDefault()?.SetAttributeValue("id", nextId.ToString(CultureInfo.InvariantCulture));
                spTree.Add(clone);
            }
        }
        return this;
    }

    private PresentationBuilder CreateDeckStyledTempPresentation(int? totalSlidesOverride = null)
    {
        (double wIn, double hIn) = ReadSlideSizeInches();
        var tempPres = new PresentationBuilder().WithSlideSizeInches(wIn, hIn);
        tempPres.TotalSlidesOverride = Math.Max(totalSlidesOverride ?? (SlideCount + 1), 1);
        OoxmlTheme? deckTheme = TryExtractDeckTheme();
        if (deckTheme is not null)
        {
            tempPres.WithTheme(deckTheme);
        }
        else
        {
            ApplyDeckThemeToBuilder(tempPres.Theme);
        }

        return tempPres;
    }

    private OoxmlTheme? TryExtractDeckTheme()
    {
        try
        {
            return ExtractTheme();
        }
        catch (InvalidDataException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private PresentationTemplateEditor ImportGeneratedSlideFromBuilder(PresentationBuilder tempPres, int? insertAt1Based) =>
        ImportGeneratedSlideFromBuilder(tempPres, insertAt1Based, isReplace: false, out _, out _, out _);

    private PresentationTemplateEditor ImportGeneratedSlideFromBuilder(
        PresentationBuilder tempPres,
        int? insertAt1Based,
        bool isReplace,
        out string newSlidePart,
        out string newSlideIdAttr,
        out string presRelId)
    {
        List<XElement> existingIds = GetSlideIdElements();
        int targetPos1Based = insertAt1Based ?? (existingIds.Count + 1);
        if (targetPos1Based < 1 || targetPos1Based > existingIds.Count + 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(insertAt1Based),
                $"Insert position {targetPos1Based} is out of range (1..{existingIds.Count + 1}).");
        }

        TemplatePackage tempPkg = TemplatePackage.Open(tempPres.ToBytes(), MainPartPath);
        int nextSlideNum = FindNextUnusedPartNumber("ppt/slides/slide", ".xml");
        newSlidePart = string.Create(CultureInfo.InvariantCulture, $"ppt/slides/slide{nextSlideNum}.xml");

        XDocument newSlideDoc = new(tempPkg.GetRequiredXml("ppt/slides/slide1.xml"));
        _package.XmlParts[newSlidePart] = newSlideDoc;
        _package.SetOverrideContentType(newSlidePart, SlideContentType);

        string matchedLayoutPart = ResolveMatchingSlideLayoutPart(tempPkg);
        _package.AddRelationship(newSlidePart, RelSlideLayout, TemplatePackage.BuildRelativeTarget("ppt/slides", matchedLayoutPart));

        if (tempPkg.XmlParts.TryGetValue("ppt/slides/_rels/slide1.xml.rels", out XDocument? tempRels) && tempRels.Root is not null)
        {
            var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
            var copiedPartMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var copiedMediaMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<int, int>? legacyAuthorMap = null;
            HashSet<string>? existingModernCommentIds = null;
            List<string>? copiedDiagramDataParts = null;
            foreach (XElement rel in tempRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                string type = (string?)rel.Attribute("Type") ?? string.Empty;
                string target = (string?)rel.Attribute("Target") ?? string.Empty;
                string oldRid = (string?)rel.Attribute("Id") ?? string.Empty;
                bool isExternal = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);

                if (string.Equals(type, RelSlideLayout, StringComparison.Ordinal))
                {
                    continue;
                }

                string newRid;
                if (isExternal)
                {
                    newRid = _package.AddRelationship(newSlidePart, type, target, isExternal: true);
                }
                else if (string.Equals(type, RelImage, StringComparison.Ordinal))
                {
                    string srcMedia = OoxmlPackageValidator.ResolveTargetPath("ppt/slides", target);
                    if (!copiedMediaMap.TryGetValue(srcMedia, out string? dstMedia))
                    {
                        byte[] imgBytes = tempPkg.BinaryParts[srcMedia];
                        OoxmlImageInfo info = OoxmlImageHelper.Inspect(imgBytes);
                        int mediaNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "ppt/media/");
                        dstMedia = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaNum}.{info.Extension}");
                        _package.BinaryParts[dstMedia] = imgBytes;
                        _package.EnsureDefaultContentType(info.Extension, info.ContentType);
                        copiedMediaMap[srcMedia] = dstMedia;
                    }

                    newRid = _package.AddRelationship(newSlidePart, RelImage, TemplatePackage.BuildRelativeTarget("ppt/slides", dstMedia));
                }
                else if (string.Equals(type, RelChart, StringComparison.Ordinal))
                {
                    string srcChart = OoxmlPackageValidator.ResolveTargetPath("ppt/slides", target);
                    string dstChart = SingleSlidePackageCodec.CopyChartToTemplatePackage(tempPkg, _package, srcChart);
                    newRid = _package.AddRelationship(newSlidePart, RelChart, TemplatePackage.BuildRelativeTarget("ppt/slides", dstChart));
                }
                else if (string.Equals(type, RelNotesSlide, StringComparison.Ordinal))
                {
                    string srcNotes = OoxmlPackageValidator.ResolveTargetPath("ppt/slides", target);
                    string notesMasterPart = EnsureNotesMasterExists();
                    int noteNum = FindNextUnusedPartNumber("ppt/notesSlides/notesSlide", ".xml");
                    string dstNotes = string.Create(CultureInfo.InvariantCulture, $"ppt/notesSlides/notesSlide{noteNum}.xml");
                    _package.XmlParts[dstNotes] = new XDocument(tempPkg.GetRequiredXml(srcNotes));
                    _package.SetOverrideContentType(dstNotes, NotesSlideContentType);
                    _package.AddRelationship(dstNotes, RelNotesMaster, TemplatePackage.BuildRelativeTarget("ppt/notesSlides", notesMasterPart));
                    _package.AddRelationship(dstNotes, RelSlide, TemplatePackage.BuildRelativeTarget("ppt/notesSlides", newSlidePart));
                    newRid = _package.AddRelationship(newSlidePart, RelNotesSlide, string.Create(CultureInfo.InvariantCulture, $"../notesSlides/notesSlide{noteNum}.xml"));
                }
                else if (string.Equals(type, RelSlide, StringComparison.Ordinal))
                {
                    string resolvedTargetSlideFile = ResolveImportedSlideJumpTarget(target, existingIds, targetPos1Based, newSlidePart, isReplace);
                    newRid = _package.AddRelationship(newSlidePart, RelSlide, resolvedTargetSlideFile);
                }
                else if (string.Equals(type, PresentationEnterpriseXmlWriter.RelTags, StringComparison.Ordinal))
                {
                    string srcTag = OoxmlPackageValidator.ResolveTargetPath("ppt/slides", target);
                    int tagNum = FindNextUnusedPartNumber("ppt/tags/tag", ".xml");
                    string dstTag = string.Create(CultureInfo.InvariantCulture, $"ppt/tags/tag{tagNum}.xml");
                    _package.XmlParts[dstTag] = new XDocument(tempPkg.GetRequiredXml(srcTag));
                    _package.SetOverrideContentType(dstTag, PresentationEnterpriseXmlWriter.CtTags);
                    newRid = _package.AddRelationship(newSlidePart, type, TemplatePackage.BuildRelativeTarget("ppt/slides", dstTag));
                }
                else if (string.Equals(type, PresentationEnterpriseXmlWriter.RelComments, StringComparison.Ordinal))
                {
                    string srcCm = OoxmlPackageValidator.ResolveTargetPath("ppt/slides", target);
                    int cmNum = FindNextUnusedPartNumber("ppt/comments/comment", ".xml");
                    string dstCm = string.Create(CultureInfo.InvariantCulture, $"ppt/comments/comment{cmNum}.xml");
                    XDocument cmDoc = new(tempPkg.GetRequiredXml(srcCm));
                    legacyAuthorMap ??= SingleSlidePackageCodec.MergeLegacyCommentAuthors(tempPkg, _package);
                    SingleSlidePackageCodec.RemapLegacyCommentAuthorIds(cmDoc, legacyAuthorMap, _package);
                    _package.XmlParts[dstCm] = cmDoc;
                    _package.SetOverrideContentType(dstCm, PresentationEnterpriseXmlWriter.CtComments);
                    newRid = _package.AddRelationship(newSlidePart, type, TemplatePackage.BuildRelativeTarget("ppt/slides", dstCm));
                }
                else if (string.Equals(type, PresentationEnterpriseXmlWriter.RelModernComments, StringComparison.Ordinal))
                {
                    string srcCm = OoxmlPackageValidator.ResolveTargetPath("ppt/slides", target);
                    int cmNum = FindNextUnusedPartNumber("ppt/comments/modernComment", ".xml");
                    string dstCm = string.Create(CultureInfo.InvariantCulture, $"ppt/comments/modernComment{cmNum}.xml");
                    XDocument cmDoc = new(tempPkg.GetRequiredXml(srcCm));
                    RemapTempModernCommentAuthors(tempPkg, cmDoc);
                    existingModernCommentIds ??= SingleSlidePackageCodec.CollectExistingModernCommentIds(_package);
                    SingleSlidePackageCodec.DeduplicateModernCommentIds(cmDoc, existingModernCommentIds);
                    _package.XmlParts[dstCm] = cmDoc;
                    _package.SetOverrideContentType(dstCm, PresentationEnterpriseXmlWriter.CtModernComments);
                    newRid = _package.AddRelationship(newSlidePart, type, TemplatePackage.BuildRelativeTarget("ppt/slides", dstCm));
                }
                else if (string.Equals(type, PresentationEnterpriseXmlWriter.RelAudio, StringComparison.Ordinal) ||
                         string.Equals(type, PresentationEnterpriseXmlWriter.RelVideo, StringComparison.Ordinal) ||
                         string.Equals(type, PresentationEnterpriseXmlWriter.RelMedia, StringComparison.Ordinal))
                {
                    string srcMedia = OoxmlPackageValidator.ResolveTargetPath("ppt/slides", target);
                    if (!tempPkg.BinaryParts.TryGetValue(srcMedia, out byte[]? mediaBytes))
                    {
                        continue;
                    }

                    if (!copiedMediaMap.TryGetValue(srcMedia, out string? dstMedia))
                    {
                        string ext = Path.GetExtension(srcMedia).TrimStart('.').ToLowerInvariant();
                        if (string.IsNullOrEmpty(ext)) ext = "bin";
                        dstMedia = AllocateUnusedMediaFilePath("media", ext);
                        _package.BinaryParts[dstMedia] = (byte[])mediaBytes.Clone();
                        string? srcDefaultCt = tempPkg.XmlParts.TryGetValue("[Content_Types].xml", out XDocument? tCt)
                            ? (string?)tCt.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "Default" && string.Equals((string?)e.Attribute("Extension"), ext, StringComparison.OrdinalIgnoreCase))?.Attribute("ContentType")
                            : null;
                        _package.EnsureDefaultContentType(ext, srcDefaultCt ?? "application/octet-stream");
                        copiedMediaMap[srcMedia] = dstMedia;
                    }

                    newRid = _package.AddRelationship(newSlidePart, type, TemplatePackage.BuildRelativeTarget("ppt/slides", dstMedia));
                }
                else
                {
                    string srcSub = OoxmlPackageValidator.ResolveTargetPath("ppt/slides", target);
                    if (OoxmlFormatCatalog.IsMacroPartName(srcSub) ||
                        (!tempPkg.XmlParts.ContainsKey(srcSub) && !tempPkg.BinaryParts.ContainsKey(srcSub)))
                    {
                        continue;
                    }

                    string dstSub = SingleSlidePackageCodec.CopyArbitraryPartRecursiveToTemplatePackage(
                        tempPkg, _package, srcSub, copiedPartMap, "ppt/slides/slide1.xml", newSlidePart);
                    if (string.Equals(type, RelDiagramData, StringComparison.Ordinal))
                    {
                        (copiedDiagramDataParts ??= new List<string>(2)).Add(dstSub);
                    }

                    newRid = _package.AddRelationship(newSlidePart, type, TemplatePackage.BuildRelativeTarget("ppt/slides", dstSub));
                }

                if (!string.IsNullOrEmpty(oldRid))
                {
                    ridMap[oldRid] = newRid;
                }
            }

            if (ridMap.Count > 0 && newSlideDoc.Root is not null)
            {
                RemapRelIdsSinglePass(newSlideDoc.Root, ridMap);
            }

            if (ridMap.Count > 0 && copiedDiagramDataParts is not null)
            {
                SingleSlidePackageCodec.RemapDiagramDataModelExtRelIds(_package, copiedDiagramDataParts, ridMap);
            }
        }

        presRelId = _package.AddRelationship(MainPartPath, RelSlide, string.Create(CultureInfo.InvariantCulture, $"slides/slide{nextSlideNum}.xml"));
        uint maxId = 255;
        foreach (XElement sldId in existingIds)
        {
            if (uint.TryParse((string?)sldId.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint val) && val > maxId)
            {
                maxId = val;
            }
        }

        newSlideIdAttr = (maxId + 1).ToString(CultureInfo.InvariantCulture);
        var newSldIdElem = new XElement(P + "sldId",
            new XAttribute("id", newSlideIdAttr),
            new XAttribute(R + "id", presRelId));

        XElement sldIdLst = GetOrCreateSlideIdList();
        int insertIndex0 = targetPos1Based - 1;
        if (insertIndex0 >= existingIds.Count)
        {
            sldIdLst.Add(newSldIdElem);
        }
        else
        {
            existingIds[insertIndex0].AddBeforeSelf(newSldIdElem);
        }

        UpdateAppSlideCount();
        return this;
    }

    private string AllocateUnusedMediaFilePath(string prefix, string ext)
    {
        int n = 1;
        while (true)
        {
            string stemPrefix = string.Create(CultureInfo.InvariantCulture, $"ppt/media/{prefix}{n}.");
            bool collision = false;
            foreach (string key in _package.BinaryParts.Keys)
            {
                if (key.StartsWith(stemPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    collision = true;
                    break;
                }
            }

            if (!collision)
            {
                return string.Concat(stemPrefix, ext);
            }

            n++;
        }
    }

    private string ResolveImportedSlideJumpTarget(
        string rawTarget,
        List<XElement> existingIds,
        int insertAt1Based,
        string newSlidePart,
        bool isReplace = false)
    {
        string file = Path.GetFileNameWithoutExtension(rawTarget);
        if (file.StartsWith("slide", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(file.AsSpan(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out int targetSlide1Based) &&
            targetSlide1Based >= 1)
        {
            if (targetSlide1Based == insertAt1Based)
            {
                return Path.GetFileName(newSlidePart);
            }

            if (isReplace)
            {
                int replaceIndex0 = targetSlide1Based - 1;
                if (replaceIndex0 >= 0 && replaceIndex0 < existingIds.Count)
                {
                    return Path.GetFileName(ResolveSlidePartPath(existingIds[replaceIndex0]));
                }

                return Path.GetFileName(newSlidePart);
            }

            int existingIndex0 = targetSlide1Based < insertAt1Based ? targetSlide1Based - 1 : targetSlide1Based - 2;
            if (existingIndex0 >= 0 && existingIndex0 < existingIds.Count)
            {
                return Path.GetFileName(ResolveSlidePartPath(existingIds[existingIndex0]));
            }

            if (targetSlide1Based - 1 < existingIds.Count)
            {
                return Path.GetFileName(ResolveSlidePartPath(existingIds[targetSlide1Based - 1]));
            }
        }

        return Path.GetFileName(newSlidePart);
    }

    private void RemapTempLegacyCommentAuthors(TemplatePackage tempPkg, XDocument cmDoc)
    {
        if (!tempPkg.XmlParts.TryGetValue("ppt/commentAuthors.xml", out XDocument? tempAuthors) || tempAuthors.Root is null || cmDoc.Root is null)
        {
            return;
        }

        var idMap = new Dictionary<int, int>();
        foreach (XElement a in tempAuthors.Root.Elements(P + "cmAuthor"))
        {
            if (!int.TryParse((string?)a.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldId)) continue;
            string name = (string?)a.Attribute("name") ?? "Author";
            string initials = (string?)a.Attribute("initials") ?? PresentationSlideBuilder.DeriveInitials(name);
            (int newId, _) = EnsureLegacyCommentAuthor(name, initials);
            idMap[oldId] = newId;
        }

        foreach (XElement cm in cmDoc.Root.Elements(P + "cm"))
        {
            if (int.TryParse((string?)cm.Attribute("authorId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldId) &&
                idMap.TryGetValue(oldId, out int mappedId))
            {
                cm.SetAttributeValue("authorId", mappedId.ToString(CultureInfo.InvariantCulture));
            }
        }
    }

    private void RemapTempModernCommentAuthors(TemplatePackage tempPkg, XDocument cmDoc)
    {
        if (!tempPkg.XmlParts.TryGetValue("ppt/authors.xml", out XDocument? tempAuthors) || tempAuthors.Root is null || cmDoc.Root is null)
        {
            return;
        }

        var idMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement a in tempAuthors.Root.Elements(P188 + "author"))
        {
            string? oldId = (string?)a.Attribute("id");
            if (string.IsNullOrEmpty(oldId)) continue;
            string name = (string?)a.Attribute("name") ?? "Author";
            string initials = (string?)a.Attribute("initials") ?? PresentationSlideBuilder.DeriveInitials(name);
            idMap[oldId] = EnsureModernCommentAuthor(name, initials);
        }

        foreach (XElement el in cmDoc.Root.Descendants())
        {
            if (el.Name.LocalName is "cm" or "reply" &&
                el.Attribute("authorId") is { } attr &&
                idMap.TryGetValue(attr.Value, out string? mapped))
            {
                attr.Value = mapped;
            }
        }
    }

    private string ResolveMatchingSlideLayoutPart(TemplatePackage tempPkg)
    {
        if (tempPkg.XmlParts.TryGetValue("ppt/slides/_rels/slide1.xml.rels", out XDocument? tempRels) && tempRels.Root is not null)
        {
            string? target = tempRels.Root.Elements()
                .Where(e => e.Name.LocalName == "Relationship" &&
                            string.Equals((string?)e.Attribute("Type"), RelSlideLayout, StringComparison.Ordinal))
                .Select(e => (string?)e.Attribute("Target"))
                .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
            if (!string.IsNullOrEmpty(target))
            {
                string candidate = OoxmlPackageValidator.ResolveTargetPath("ppt/slides", target);
                if (_package.XmlParts.ContainsKey(candidate))
                {
                    return candidate;
                }
            }
        }

        return ResolveExistingSlideLayoutPart();
    }

    /// <summary>Performs the set slide background color operation.</summary>
    public PresentationTemplateEditor SetSlideBackgroundColor(int slide1Based, string hex)
    {
        var slide = new PresentationSlideBuilder().BackgroundColor(hex);
        return ApplySlideBackground(slide1Based, slide);
    }

    /// <summary>Performs the set slide background gradient operation.</summary>
    public PresentationTemplateEditor SetSlideBackgroundGradient(int slide1Based, string startHex, string endHex, double angleDegrees = 135.0)
    {
        var slide = new PresentationSlideBuilder().BackgroundGradient(startHex, endHex, angleDegrees);
        return ApplySlideBackground(slide1Based, slide);
    }

    /// <summary>Performs the set slide background image operation.</summary>
    public PresentationTemplateEditor SetSlideBackgroundImage(int slide1Based, byte[] imageBytes, double opacity = 1.0)
    {
        var slide = new PresentationSlideBuilder().BackgroundImage(imageBytes, opacity);
        return ApplySlideBackground(slide1Based, slide);
    }

    /// <summary>Performs the set watermark operation.</summary>
    public PresentationTemplateEditor SetWatermark(string text, Action<DocumentWatermarkOptions>? configure = null)
    {
        DocumentWatermarkOptions wm = DocumentWatermarkOptions.CreateText(text, configure);
        return ApplyDeckWatermark(wm);
    }

    /// <summary>Performs the set image watermark operation.</summary>
    public PresentationTemplateEditor SetImageWatermark(byte[] imageBytes, Action<DocumentWatermarkOptions>? configure = null)
    {
        DocumentWatermarkOptions wm = DocumentWatermarkOptions.CreateImage(imageBytes, configure);
        return ApplyDeckWatermark(wm);
    }

    /// <summary>Performs the extract images operation.</summary>
    public IReadOnlyList<OoxmlExtractedImage> ExtractImages() =>
        OoxmlImageExtractor.Extract(ToBytes());

    /// <summary>Performs the compress images operation.</summary>
    public OoxmlImageCompressionReport CompressImages(OoxmlImageCompressionOptions? options = null) =>
        OoxmlImageCompressor.CompressPackageInPlace(_package, options);

    /// <summary>Performs the to template bytes operation.</summary>
    public byte[] ToTemplateBytes() =>
        OoxmlThemeApplierShared.BuildBytesWithMainContentType(_package, MainPartPath, OoxmlThemeApplierShared.PotxMainContentType);

    /// <summary>Performs the save as template operation.</summary>
    public void SaveAsTemplate(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        OoxmlThemeApplierShared.WriteBinaryFile(path, ToTemplateBytes());
    }

    /// <summary>Performs the save as template operation.</summary>
    public void SaveAsTemplate(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = ToTemplateBytes();
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>Performs the to slide show bytes operation.</summary>
    public byte[] ToSlideShowBytes() =>
        OoxmlThemeApplierShared.BuildBytesWithMainContentType(_package, MainPartPath, OoxmlThemeApplierShared.PpsxMainContentType);

    /// <summary>Performs the save as slide show operation.</summary>
    public void SaveAsSlideShow(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        OoxmlThemeApplierShared.WriteBinaryFile(path, ToSlideShowBytes());
    }

    /// <summary>Performs the save as slide show operation.</summary>
    public void SaveAsSlideShow(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = ToSlideShowBytes();
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>Performs the export slide to sldx operation.</summary>
    public void ExportSlideToSldx(int slide1Based, string outputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);
        byte[] sldxBytes = SingleSlidePackageCodec.ExportSlide(ToBytes(), slide1Based);
        OoxmlThemeApplierShared.WriteBinaryFile(outputPath, sldxBytes);
    }

    /// <summary>Performs the import slide from sldx operation.</summary>
    public PresentationTemplateEditor ImportSlideFromSldx(string sldxPath, int? insertAt1Based = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sldxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(sldxPath);
        return ImportSlideFromSldx(File.ReadAllBytes(sldxPath), insertAt1Based);
    }

    /// <summary>Performs the import slide from sldx operation.</summary>
    public PresentationTemplateEditor ImportSlideFromSldx(byte[] sldxBytes, int? insertAt1Based = null)
    {
        ArgumentNullException.ThrowIfNull(sldxBytes);
        SingleSlidePackageCodec.ImportSlideIntoPackage(_package, sldxBytes, insertAt1Based);
        UpdateAppSlideCount();
        return this;
    }

    /// <summary>Performs the apply theme operation.</summary>
    public PresentationTemplateEditor ApplyTheme(OoxmlTheme theme)
    {
        PresentationThemeApplier.ApplyToPresentation(_package, theme);
        return this;
    }

    /// <summary>Performs the apply theme operation.</summary>
    public PresentationTemplateEditor ApplyTheme(string presetNameOrPath) =>
        ApplyTheme(OoxmlThemeApplierShared.ResolveTheme(presetNameOrPath));

    /// <summary>Performs the extract theme operation.</summary>
    public OoxmlTheme ExtractTheme() =>
        OoxmlThemeXmlCodec.ExtractThemeFromPackage(ToBytes());

    private PresentationTemplateEditor ApplySlideBackground(int slide1Based, PresentationSlideBuilder slideModel)
    {
        string slidePart = ResolveSlidePartByIndex(slide1Based);
        XDocument slideDoc = _package.GetRequiredXml(slidePart);
        XElement cSld = slideDoc.Root?.Element(P + "cSld")
            ?? throw new InvalidDataException($"Slide '{slidePart}' is missing <p:cSld>.");

        var opc = new OpcPackageWriter();
        int mediaCounter = 0;
        XElement? bgElem = PresentationVisualsWriter.BuildBackgroundElement(slideModel, new PresentationBuilder(), opc, slidePart, ref mediaCounter);

        cSld.Element(P + "bg")?.Remove();
        if (bgElem is not null)
        {
            if (mediaCounter > 0)
            {
                RemapVisualMedia(opc, slidePart, bgElem);
            }

            cSld.AddFirst(bgElem);
        }
        return this;
    }

    private PresentationTemplateEditor ApplyDeckWatermark(DocumentWatermarkOptions wm)
    {
        (double wIn, double hIn) = ReadSlideSizeInches();
        var presModel = new PresentationBuilder().WithSlideSizeInches(wIn, hIn);
        var slideModel = new PresentationSlideBuilder { WatermarkOptions = wm };

        string? sharedImgMediaPath = null;
        string? sharedSvgMediaPath = null;
        if (wm.ImageBytes is { } imgBytes && wm.ImageInfo is { } imgInfo)
        {
            if (imgInfo.Format == OoxmlImageFormat.Svg)
            {
                byte[] pngFallback = OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(imgBytes, imgInfo.WidthPx, imgInfo.HeightPx);
                int pngNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "ppt/media/");
                sharedImgMediaPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{pngNum}.png");
                _package.BinaryParts[sharedImgMediaPath] = pngFallback;
                _package.EnsureDefaultContentType("png", "image/png");

                int svgNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "ppt/media/");
                sharedSvgMediaPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{svgNum}.svg");
                _package.BinaryParts[sharedSvgMediaPath] = imgBytes;
                _package.EnsureDefaultContentType("svg", "image/svg+xml");
            }
            else
            {
                int mediaNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "ppt/media/");
                sharedImgMediaPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaNum}.{imgInfo.Extension}");
                _package.BinaryParts[sharedImgMediaPath] = imgBytes;
                _package.EnsureDefaultContentType(imgInfo.Extension, imgInfo.ContentType);
            }
        }

        foreach (XElement sldId in GetSlideIdElements())
        {
            string slidePart = ResolveSlidePartPath(sldId);
            XDocument slideDoc = _package.GetRequiredXml(slidePart);
            XElement? spTree = slideDoc.Root?.Element(P + "cSld")?.Element(P + "spTree");
            if (spTree is null) continue;

            RemoveExistingSlideWatermarks(spTree);
            uint nextId = GetMaxShapeId(spTree) + 1;

            var opc = new OpcPackageWriter();
            int mediaCounter = 0;
            PresentationVisualsWriter.AppendWatermarkIfPresent(spTree, slideModel, presModel, opc, slidePart, ref nextId, ref mediaCounter);

            if (sharedImgMediaPath is not null)
            {
                XElement? inserted = spTree.Elements().LastOrDefault();
                if (inserted is not null)
                {
                    string relTarget = TemplatePackage.BuildRelativeTarget("ppt/slides", sharedImgMediaPath);
                    string newRid = _package.AddRelationship(slidePart, RelImage, relTarget);
                    foreach (XElement blip in inserted.Descendants(A + "blip"))
                    {
                        blip.SetAttributeValue(R + "embed", newRid);
                    }

                    if (sharedSvgMediaPath is not null)
                    {
                        string svgTarget = TemplatePackage.BuildRelativeTarget("ppt/slides", sharedSvgMediaPath);
                        string svgRid = _package.AddRelationship(slidePart, RelImage, svgTarget);
                        foreach (XElement svgBlip in inserted.Descendants().Where(e => e.Name.LocalName == "svgBlip"))
                        {
                            svgBlip.SetAttributeValue(R + "embed", svgRid);
                        }
                    }

                    inserted.Remove();
                    InsertWatermarkBehindShapes(spTree, inserted);
                }
            }
            else
            {
                XElement? inserted = spTree.Elements().LastOrDefault();
                if (inserted is not null)
                {
                    inserted.Remove();
                    InsertWatermarkBehindShapes(spTree, inserted);
                }
            }
        }

        return this;
    }

    private string ResolveSlidePartByIndex(int slide1Based)
    {
        List<XElement> slideIds = GetSlideIdElements();
        if (slide1Based < 1 || slide1Based > slideIds.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slide1Based),
                $"Slide index {slide1Based} is out of range (1..{slideIds.Count}).");
        }

        return ResolveSlidePartPath(slideIds[slide1Based - 1]);
    }

    private (double WidthIn, double HeightIn) ReadSlideSizeInches()
    {
        XElement? sldSz = _package.GetRequiredXml(MainPartPath).Root?.Element(P + "sldSz");
        if (long.TryParse((string?)sldSz?.Attribute("cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cx) &&
            long.TryParse((string?)sldSz?.Attribute("cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cy) &&
            cx > 0 && cy > 0)
        {
            return (cx / (double)OoxmlUnits.EmusPerInch, cy / (double)OoxmlUnits.EmusPerInch);
        }
        return (13.333333, 7.5);
    }

    private void ApplyDeckThemeToBuilder(PresentationThemeBuilder theme)
    {
        if (!_package.XmlParts.TryGetValue("ppt/theme/theme1.xml", out XDocument? themeDoc) || themeDoc.Root is null)
        {
            return;
        }

        XElement? clrScheme = themeDoc.Descendants(A + "clrScheme").FirstOrDefault();
        if (clrScheme is not null)
        {
            string? accent1 = (string?)clrScheme.Element(A + "accent1")?.Element(A + "srgbClr")?.Attribute("val");
            string? accent2 = (string?)clrScheme.Element(A + "accent2")?.Element(A + "srgbClr")?.Attribute("val");
            string? bg = (string?)clrScheme.Element(A + "lt2")?.Element(A + "srgbClr")?.Attribute("val");
            if (!string.IsNullOrEmpty(accent1)) theme.PrimaryColor(accent1);
            if (!string.IsNullOrEmpty(accent2)) theme.AccentColor(accent2);
            if (!string.IsNullOrEmpty(bg)) theme.BackgroundColor(bg);
        }
    }

    private string ResolveExistingSlideLayoutPart()
    {
        foreach (XElement sldId in GetSlideIdElements())
        {
            string slidePart = ResolveSlidePartPath(sldId);
            string relsPath = TemplatePackage.BuildRelsPath(slidePart);
            if (_package.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc))
            {
                string? target = relsDoc.Descendants().Where(e => e.Name.LocalName == "Relationship")
                    .FirstOrDefault(e => string.Equals((string?)e.Attribute("Type"), RelSlideLayout, StringComparison.Ordinal))
                    ?.Attribute("Target")?.Value;
                if (!string.IsNullOrEmpty(target))
                {
                    return OoxmlPackageValidator.ResolveTargetPath("ppt/slides", target);
                }
            }
        }

        return _package.XmlParts.Keys
            .FirstOrDefault(k => k.StartsWith("ppt/slideLayouts/", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            ?? "ppt/slideLayouts/slideLayout1.xml";
    }

    private void RemapVisualMedia(OpcPackageWriter opc, string slidePart, XElement targetElement)
    {
        TemplatePackage tmp = TemplatePackage.Open(opc.ToBytes(), "[Content_Types].xml");
        string tmpRelsPath = TemplatePackage.BuildRelsPath(slidePart);
        if (tmp.XmlParts.TryGetValue(tmpRelsPath, out XDocument? tmpRels) && tmpRels.Root is not null)
        {
            string slideDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(tmpRelsPath);
            var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (XElement rel in tmpRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? oldRid = (string?)rel.Attribute("Id");
                string? type = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (string.IsNullOrEmpty(oldRid) ||
                    !string.Equals(type, RelImage, StringComparison.Ordinal) ||
                    string.IsNullOrEmpty(target))
                {
                    continue;
                }

                string srcMedia = OoxmlPackageValidator.ResolveTargetPath(slideDir, target);
                if (!tmp.BinaryParts.TryGetValue(srcMedia, out byte[]? mediaBytes))
                {
                    continue;
                }

                OoxmlImageInfo info = OoxmlImageHelper.Inspect(mediaBytes);
                int mediaNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "ppt/media/");
                string dstMedia = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaNum}.{info.Extension}");
                _package.BinaryParts[dstMedia] = mediaBytes;
                _package.EnsureDefaultContentType(info.Extension, info.ContentType);
                ridMap[oldRid] = _package.AddRelationship(slidePart, RelImage, TemplatePackage.BuildRelativeTarget("ppt/slides", dstMedia));
            }

            if (ridMap.Count > 0)
            {
                RemapRelIdsSinglePass(targetElement, ridMap);
            }
        }
    }

    private static void RemapRelIdsSinglePass(XElement root, Dictionary<string, string> ridMap)
    {
        foreach (XElement el in root.DescendantsAndSelf())
        {
            foreach (XAttribute attr in el.Attributes())
            {
                if (attr.Name.Namespace == R && ridMap.TryGetValue(attr.Value, out string? mapped))
                {
                    attr.Value = mapped;
                }
            }
        }
    }

    private static void RemoveExistingSlideWatermarks(XElement spTree)
    {
        foreach (XElement el in spTree.Elements().ToList())
        {
            if (el.Name == P + "nvGrpSpPr" || el.Name == P + "grpSpPr") continue;
            string? name = (string?)el.Descendants(P + "cNvPr").FirstOrDefault()?.Attribute("name");
            if (!string.IsNullOrEmpty(name) && name.StartsWith("Watermark", StringComparison.OrdinalIgnoreCase))
            {
                el.Remove();
            }
        }
    }

    private static void InsertWatermarkBehindShapes(XElement spTree, XElement watermark)
    {
        XElement? grpSpPr = spTree.Element(P + "grpSpPr");
        if (grpSpPr is not null)
        {
            grpSpPr.AddAfterSelf(watermark);
        }
        else
        {
            spTree.Add(watermark);
        }
    }

    private static uint GetMaxShapeId(XElement spTree)
    {
        uint max = 1;
        foreach (XElement cNvPr in spTree.Descendants(P + "cNvPr"))
        {
            if (uint.TryParse((string?)cNvPr.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id) && id > max)
            {
                max = id;
            }
        }
        return max;
    }

    private static void UpdateNotesBodyText(XDocument notesDoc, string notesText)
    {
        XElement? bodyShape = notesDoc.Descendants(P + "sp")
            .FirstOrDefault(sp => sp.Descendants(P + "ph")
                .Any(ph => string.Equals((string?)ph.Attribute("type"), "body", StringComparison.OrdinalIgnoreCase)))
            ?? notesDoc.Descendants(P + "sp").FirstOrDefault(sp => sp.Element(P + "txBody") is not null);

        XElement? txBody = bodyShape?.Element(P + "txBody");
        if (txBody is null)
        {
            throw new InvalidDataException("Notes slide does not contain a text body placeholder.");
        }

        foreach (XElement p in txBody.Elements(A + "p").ToList()) p.Remove();
        if (txBody.Element(A + "bodyPr") is null) txBody.AddFirst(new XElement(A + "bodyPr"));
        if (txBody.Element(A + "lstStyle") is null) txBody.Element(A + "bodyPr")!.AddAfterSelf(new XElement(A + "lstStyle"));
        foreach (XElement p in BuildNotesParagraphs(notesText)) txBody.Add(p);
    }

    private static XDocument BuildNotesSlideXml(string notesText)
    {
        XElement spTree = PresentationSupportXmlWriter.BuildEmptyShapeTree();
        var txBody = new XElement(P + "txBody", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"));
        foreach (XElement p in BuildNotesParagraphs(notesText)) txBody.Add(p);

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

    private static IEnumerable<XElement> BuildNotesParagraphs(string notesText)
    {
        string[] lines = OoxmlXmlSecurity.StripInvalidXmlChars(notesText)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        foreach (string line in lines)
        {
            string lang = PresentationTypographyHelper.ResolveLanguageTag(line);
            var t = new XElement(A + "t");
            TemplateXmlHelpers.SetTextPreservingWhitespace(t, line);
            yield return new XElement(A + "p",
                new XElement(A + "r", new XElement(A + "rPr", new XAttribute("lang", lang)), t),
                new XElement(A + "endParaRPr", new XAttribute("lang", lang)));
        }
    }
}
