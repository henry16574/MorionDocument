using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Presentation;

namespace Morion.Document.Templates;

/// <summary>
/// Non-destructive loader and editor for existing PresentationML (<c>.pptx</c>) templates.
/// Preserves masters, layouts, themes, charts, drawings, and untouched OPC parts.
/// </summary>
public sealed partial class PresentationTemplateEditor
{
    private static readonly XNamespace P = PresentationSupportXmlWriter.P;
    private static readonly XNamespace A = PresentationSupportXmlWriter.A;
    private static readonly XNamespace R = PresentationSupportXmlWriter.R;

    private const string MainPartPath = "ppt/presentation.xml";
    private const string RelSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide";
    private const string RelNotesSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesSlide";
    private const string RelNotesMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesMaster";
    private const string RelTheme = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";
    private const string SlideContentType = "application/vnd.openxmlformats-officedocument.presentationml.slide+xml";
    private const string NotesSlideContentType = "application/vnd.openxmlformats-officedocument.presentationml.notesSlide+xml";
    private const string NotesMasterContentType = "application/vnd.openxmlformats-officedocument.presentationml.notesMaster+xml";
    private const string ThemeContentType = "application/vnd.openxmlformats-officedocument.theme+xml";

    private readonly TemplatePackage _package;

    internal PresentationTemplateEditor(TemplatePackage package)
    {
        _package = package;
    }

    /// <summary>Gets or sets the slide count.</summary>
    public int SlideCount => GetSlideIdElements().Count;

    /// <summary>Performs the open operation.</summary>
    public static PresentationTemplateEditor Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        return Open(File.ReadAllBytes(path));
    }

    /// <summary>Performs the open operation.</summary>
    public static PresentationTemplateEditor Open(byte[] bytes)
    {
        TemplatePackage pkg = TemplatePackage.Open(bytes, string.Empty);
        if (pkg.XmlParts.ContainsKey(MainPartPath))
        {
            return new PresentationTemplateEditor(pkg);
        }

        if (SingleSlidePackageCodec.FindSldxSlidePart(pkg.XmlParts) is not null)
        {
            byte[] pptxBytes = SingleSlidePackageCodec.ConvertSldxToPptx(bytes);
            return new PresentationTemplateEditor(TemplatePackage.Open(pptxBytes, MainPartPath));
        }

        throw new InvalidDataException($"Package is missing required main part '{MainPartPath}'.");
    }

    /// <summary>Performs the open operation.</summary>
    public static PresentationTemplateEditor Open(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return Open(copy.ToArray());
    }

    /// <summary>Performs the replace text operation.</summary>
    public PresentationTemplateEditor ReplaceText(string placeholder, string replacement)
    {
        ArgumentException.ThrowIfNullOrEmpty(placeholder);
        foreach (XDocument doc in GetTextTargetDocuments())
        {
            foreach (XElement p in doc.Descendants(A + "p"))
            {
                TemplateXmlHelpers.ReplaceTextAcrossRuns(p, A + "r", A + "t", placeholder, replacement);
            }
        }

        return this;
    }

    /// <summary>Performs the replace all operation.</summary>
    public PresentationTemplateEditor ReplaceAll(IReadOnlyDictionary<string, string> replacements)
    {
        ArgumentNullException.ThrowIfNull(replacements);
        if (replacements.Count == 0)
        {
            return this;
        }

        foreach (XDocument doc in GetTextTargetDocuments())
        {
            foreach (XElement p in doc.Descendants(A + "p"))
            {
                TemplateXmlHelpers.ReplaceAllAcrossRuns(p, A + "r", A + "t", replacements);
            }
        }

        return this;
    }

    /// <summary>Performs the replace image operation.</summary>
    public PresentationTemplateEditor ReplaceImage(string mediaTargetOrFileName, string imagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return ReplaceImage(mediaTargetOrFileName, File.ReadAllBytes(imagePath));
    }

    /// <summary>Performs the replace image operation.</summary>
    public PresentationTemplateEditor ReplaceImage(string mediaTargetOrFileName, byte[] newBytes)
    {
        _package.ReplaceMedia("ppt/media/", mediaTargetOrFileName, newBytes);
        return this;
    }

    /// <summary>Performs the duplicate slide operation.</summary>
    public PresentationTemplateEditor DuplicateSlide(int sourceSlide1Based, int? insertAt1Based = null)
    {
        List<XElement> slideIds = GetSlideIdElements();
        if (sourceSlide1Based < 1 || sourceSlide1Based > slideIds.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sourceSlide1Based),
                $"Slide index {sourceSlide1Based} is out of range (1..{slideIds.Count}).");
        }

        int targetPos1Based = insertAt1Based ?? (sourceSlide1Based + 1);
        if (targetPos1Based < 1 || targetPos1Based > slideIds.Count + 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(insertAt1Based),
                $"Insert position {targetPos1Based} is out of range (1..{slideIds.Count + 1}).");
        }

        string sourceSlidePart = ResolveSlidePartPath(slideIds[sourceSlide1Based - 1]);
        string? sourceSlideIdAttr = (string?)slideIds[sourceSlide1Based - 1].Attribute("id");
        int nextSlideNum = FindNextUnusedPartNumber("ppt/slides/slide", ".xml");
        string newSlidePart = $"ppt/slides/slide{nextSlideNum}.xml";

        _package.XmlParts[newSlidePart] = new XDocument(_package.GetRequiredXml(sourceSlidePart));
        _package.SetOverrideContentType(newSlidePart, SlideContentType);

        string sourceSlideRelsPath = TemplatePackage.BuildRelsPath(sourceSlidePart);
        if (_package.XmlParts.TryGetValue(sourceSlideRelsPath, out XDocument? sourceSlideRels))
        {
            var clonedSlideRels = new XDocument(sourceSlideRels);
            CloneExclusiveSlideSubParts(clonedSlideRels, newSlidePart, nextSlideNum);
            _package.XmlParts[TemplatePackage.BuildRelsPath(newSlidePart)] = clonedSlideRels;
        }

        string newPresRelId = _package.AddRelationship(MainPartPath, RelSlide, $"slides/slide{nextSlideNum}.xml");
        uint maxId = 255;
        foreach (XElement sldId in slideIds)
        {
            if (uint.TryParse((string?)sldId.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint val) &&
                val > maxId)
            {
                maxId = val;
            }
        }

        uint newSlideIdVal = maxId + 1;
        var newSldIdElem = new XElement(P + "sldId",
            new XAttribute("id", newSlideIdVal.ToString(CultureInfo.InvariantCulture)),
            new XAttribute(R + "id", newPresRelId));

        XElement sldIdLst = GetOrCreateSlideIdList();
        int insertIndex0 = targetPos1Based - 1;
        if (insertIndex0 >= slideIds.Count)
        {
            sldIdLst.Add(newSldIdElem);
        }
        else
        {
            slideIds[insertIndex0].AddBeforeSelf(newSldIdElem);
        }

        SyncSectionsAfterDuplicate(sourceSlideIdAttr, newSlideIdVal);
        UpdateAppSlideCount();
        return this;
    }

    /// <summary>Performs the delete slide operation.</summary>
    public PresentationTemplateEditor DeleteSlide(int slide1Based)
    {
        List<XElement> slideIds = GetSlideIdElements();
        if (slide1Based < 1 || slide1Based > slideIds.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slide1Based),
                $"Slide index {slide1Based} is out of range (1..{slideIds.Count}).");
        }

        XElement targetSldId = slideIds[slide1Based - 1];
        string? deletedSlideIdAttr = (string?)targetSldId.Attribute("id");
        string relId = (string?)targetSldId.Attribute(R + "id")
            ?? throw new InvalidDataException("Slide entry is missing r:id attribute.");
        string slidePart = ResolveSlidePartPath(targetSldId);

        targetSldId.Remove();

        XDocument presRels = _package.GetOrCreateRels(MainPartPath);
        XElement? presRelElem = presRels.Root?.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Id"), relId, StringComparison.Ordinal));
        presRelElem?.Remove();

        PruneDeletedSlideFromSectionsAndCustomShows(deletedSlideIdAttr, relId);

        if (!IsPartReferencedByRels(MainPartPath, slidePart))
        {
            string slideRelsPath = TemplatePackage.BuildRelsPath(slidePart);
            HashSet<string> candidateOrphans = CollectSlideSubPartsForGc(slidePart);

            _package.XmlParts.Remove(slidePart);
            _package.XmlParts.Remove(slideRelsPath);
            _package.RemoveOverrideContentType(slidePart);
            CleanupSlideHyperlinkReferences(slidePart);
            GarbageCollectOrphanedSubParts(candidateOrphans);
        }

        UpdateAppSlideCount();
        return this;
    }

    /// <summary>Performs the reorder slides operation.</summary>
    public PresentationTemplateEditor ReorderSlides(params ReadOnlySpan<int> newOrder1Based)
    {
        List<XElement> slideIds = GetSlideIdElements();
        if (newOrder1Based.Length != slideIds.Count)
        {
            throw new ArgumentException(
                $"Expected {slideIds.Count} slide indices, but received {newOrder1Based.Length}.",
                nameof(newOrder1Based));
        }

        var seen = new HashSet<int>();
        var reordered = new List<XElement>(slideIds.Count);
        foreach (int idx1 in newOrder1Based)
        {
            if (idx1 < 1 || idx1 > slideIds.Count || !seen.Add(idx1))
            {
                throw new ArgumentException(
                    $"Invalid or duplicate slide index {idx1} in reorder sequence (expected permutation of 1..{slideIds.Count}).",
                    nameof(newOrder1Based));
            }

            reordered.Add(slideIds[idx1 - 1]);
        }

        XElement sldIdLst = GetOrCreateSlideIdList();
        sldIdLst.RemoveNodes();
        foreach (XElement elem in reordered)
        {
            sldIdLst.Add(elem);
        }

        SyncSectionsAfterReorder(reordered);
        return this;
    }

    /// <summary>Performs the update speaker notes operation.</summary>
    public PresentationTemplateEditor UpdateSpeakerNotes(int slide1Based, string newNotes)
    {
        List<XElement> slideIds = GetSlideIdElements();
        if (slide1Based < 1 || slide1Based > slideIds.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slide1Based),
                $"Slide index {slide1Based} is out of range (1..{slideIds.Count}).");
        }

        string notesText = newNotes ?? string.Empty;
        string slidePart = ResolveSlidePartPath(slideIds[slide1Based - 1]);
        XDocument slideRels = _package.GetOrCreateRels(slidePart);
        XElement? existingNotesRel = slideRels.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Type"), RelNotesSlide, StringComparison.Ordinal));

        if (existingNotesRel is not null)
        {
            string slideDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(TemplatePackage.BuildRelsPath(slidePart));
            string target = (string?)existingNotesRel.Attribute("Target") ?? string.Empty;
            string notesPart = OoxmlPackageValidator.ResolveTargetPath(slideDir, target);
            XDocument notesDoc = _package.GetRequiredXml(notesPart);
            UpdateNotesBodyText(notesDoc, notesText);
            return this;
        }

        string notesMasterPart = EnsureNotesMasterExists();
        int nextNoteNum = FindNextUnusedPartNumber("ppt/notesSlides/notesSlide", ".xml");
        string newNotesPart = $"ppt/notesSlides/notesSlide{nextNoteNum}.xml";

        _package.XmlParts[newNotesPart] = BuildNotesSlideXml(notesText);
        _package.SetOverrideContentType(newNotesPart, NotesSlideContentType);

        string notesMasterRelTarget = TemplatePackage.BuildRelativeTarget("ppt/notesSlides", notesMasterPart);
        string slideRelTarget = TemplatePackage.BuildRelativeTarget("ppt/notesSlides", slidePart);
        _package.AddRelationship(newNotesPart, RelNotesMaster, notesMasterRelTarget);
        _package.AddRelationship(newNotesPart, RelSlide, slideRelTarget);

        string relTargetFromSlide = TemplatePackage.BuildRelativeTarget("ppt/slides", newNotesPart);
        _package.AddRelationship(slidePart, RelNotesSlide, relTargetFromSlide);

        return this;
    }

    /// <summary>
    /// Serializes the edited presentation to bytes, preserving the opened package's original main content type
    /// (<c>.pptx</c>, <c>.potx</c>, or <c>.ppsx</c>).
    /// </summary>
    public byte[] ToBytes()
    {
        string? existingCt = _package.GetOverrideContentType(MainPartPath);
        string targetCt = string.Equals(existingCt, OoxmlThemeApplierShared.PotxMainContentType, StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(existingCt, OoxmlThemeApplierShared.PpsxMainContentType, StringComparison.OrdinalIgnoreCase)
            ? existingCt!
            : OoxmlThemeApplierShared.PptxMainContentType;
        return OoxmlThemeApplierShared.BuildBytesWithMainContentType(_package, MainPartPath, targetCt);
    }

    /// <summary>Performs the save operation.</summary>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        string ext = Path.GetExtension(path);
        if (string.Equals(ext, ".potx", StringComparison.OrdinalIgnoreCase))
        {
            OoxmlThemeApplierShared.WriteBinaryFile(path, ToTemplateBytes());
            return;
        }

        if (string.Equals(ext, ".ppsx", StringComparison.OrdinalIgnoreCase))
        {
            OoxmlThemeApplierShared.WriteBinaryFile(path, ToSlideShowBytes());
            return;
        }

        if (string.Equals(ext, ".pptx", StringComparison.OrdinalIgnoreCase))
        {
            OoxmlThemeApplierShared.WriteBinaryFile(
                path,
                OoxmlThemeApplierShared.BuildBytesWithMainContentType(_package, MainPartPath, OoxmlThemeApplierShared.PptxMainContentType));
            return;
        }

        if (string.Equals(ext, ".sldx", StringComparison.OrdinalIgnoreCase))
        {
            OoxmlThemeApplierShared.WriteBinaryFile(path, SingleSlidePackageCodec.ExportSlide(ToBytes(), 1));
            return;
        }

        if (string.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase))
        {
            OoxmlThemeApplierShared.WriteUtf8File(path, FlatOpcXmlConverter.ToFlatOpcXml(ToBytes(), OoxmlDocumentKind.Presentation));
            return;
        }

        OoxmlThemeApplierShared.WriteBinaryFile(path, ToBytes());
    }

    /// <summary>Performs the save operation.</summary>
    public void Save(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = ToBytes();
        stream.Write(bytes, 0, bytes.Length);
    }

    private IEnumerable<XDocument> GetTextTargetDocuments()
    {
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if ((kvp.Key.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) ||
                 kvp.Key.StartsWith("ppt/notesSlides/notesSlide", StringComparison.OrdinalIgnoreCase)) &&
                kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                yield return kvp.Value;
            }
        }
    }

    private List<XElement> GetSlideIdElements()
    {
        XDocument presDoc = _package.GetRequiredXml(MainPartPath);
        XElement? sldIdLst = presDoc.Root?.Element(P + "sldIdLst");
        return sldIdLst?.Elements(P + "sldId").ToList() ?? new List<XElement>();
    }

    private XElement GetOrCreateSlideIdList()
    {
        XDocument presDoc = _package.GetRequiredXml(MainPartPath);
        XElement root = presDoc.Root ?? throw new InvalidDataException("ppt/presentation.xml is missing root element.");
        XElement? sldIdLst = root.Element(P + "sldIdLst");
        if (sldIdLst is null)
        {
            sldIdLst = new XElement(P + "sldIdLst");
            TemplateXmlHelpers.InsertElementInSchemaOrder(root, sldIdLst, SingleSlidePackageCodec.PresOrder);
        }

        return sldIdLst;
    }

    private string ResolveSlidePartPath(XElement sldIdElem)
    {
        string relId = (string?)sldIdElem.Attribute(R + "id")
            ?? throw new InvalidDataException("Slide entry is missing r:id attribute.");
        XDocument presRels = _package.GetRequiredXml(TemplatePackage.BuildRelsPath(MainPartPath));
        XElement? rel = presRels.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Id"), relId, StringComparison.Ordinal));
        string? target = (string?)rel?.Attribute("Target");
        if (string.IsNullOrEmpty(target))
        {
            throw new InvalidDataException($"Presentation relationship '{relId}' was not found.");
        }

        return OoxmlPackageValidator.ResolveTargetPath("ppt", target);
    }

    private void CloneExclusiveSlideSubParts(XDocument clonedSlideRels, string newSlidePart, int newSlideNum)
    {
        string newSlideFileName = Path.GetFileName(newSlidePart);
        var clonedMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (XElement rel in clonedSlideRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? relType = (string?)rel.Attribute("Type");
            string? oldTarget = (string?)rel.Attribute("Target");
            if (string.IsNullOrEmpty(oldTarget) ||
                string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(relType, RelChart, StringComparison.Ordinal))
            {
                string sourceChartPart = OoxmlPackageValidator.ResolveTargetPath("ppt/slides", oldTarget);
                if (_package.XmlParts.ContainsKey(sourceChartPart))
                {
                    string newChartPart = SingleSlidePackageCodec.CopyChartToTemplatePackage(_package, _package, sourceChartPart);
                    rel.SetAttributeValue("Target", TemplatePackage.BuildRelativeTarget("ppt/slides", newChartPart));
                }

                continue;
            }

            if (IsExclusiveCloneableSubPartRelType(relType))
            {
                string sourceSubPart = OoxmlPackageValidator.ResolveTargetPath("ppt/slides", oldTarget);
                if (_package.XmlParts.ContainsKey(sourceSubPart) || _package.BinaryParts.ContainsKey(sourceSubPart))
                {
                    string clonedSubPart = CloneExclusivePartRecursive(sourceSubPart, clonedMap);
                    rel.SetAttributeValue("Target", TemplatePackage.BuildRelativeTarget("ppt/slides", clonedSubPart));
                }

                continue;
            }

            if (!string.Equals(relType, RelNotesSlide, StringComparison.Ordinal))
            {
                continue;
            }

            string sourceNotesPart = OoxmlPackageValidator.ResolveTargetPath("ppt/slides", oldTarget);
            if (!_package.XmlParts.TryGetValue(sourceNotesPart, out XDocument? sourceNotesDoc))
            {
                continue;
            }

            int nextNoteNum = FindNextUnusedPartNumber("ppt/notesSlides/notesSlide", ".xml");
            string newNotesPart = $"ppt/notesSlides/notesSlide{nextNoteNum}.xml";
            _package.XmlParts[newNotesPart] = new XDocument(sourceNotesDoc);
            _package.SetOverrideContentType(newNotesPart, NotesSlideContentType);

            string sourceNotesRelsPath = TemplatePackage.BuildRelsPath(sourceNotesPart);
            if (_package.XmlParts.TryGetValue(sourceNotesRelsPath, out XDocument? sourceNotesRels))
            {
                var clonedNotesRels = new XDocument(sourceNotesRels);
                bool updatedSlideRel = false;
                foreach (XElement nRel in clonedNotesRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
                {
                    if (string.Equals((string?)nRel.Attribute("Type"), RelSlide, StringComparison.Ordinal))
                    {
                        nRel.SetAttributeValue("Target", $"../slides/{newSlideFileName}");
                        updatedSlideRel = true;
                    }
                }

                if (!updatedSlideRel)
                {
                    clonedNotesRels.Root!.Add(new XElement(TemplatePackage.RelNs + "Relationship",
                        new XAttribute("Id", TemplatePackage.GetNextRelId(clonedNotesRels)),
                        new XAttribute("Type", RelSlide),
                        new XAttribute("Target", $"../slides/{newSlideFileName}")));
                }

                _package.XmlParts[TemplatePackage.BuildRelsPath(newNotesPart)] = clonedNotesRels;
            }
            else
            {
                string notesMasterPart = EnsureNotesMasterExists();
                _package.AddRelationship(newNotesPart, RelNotesMaster, TemplatePackage.BuildRelativeTarget("ppt/notesSlides", notesMasterPart));
                _package.AddRelationship(newNotesPart, RelSlide, $"../slides/slide{newSlideNum}.xml");
            }

            rel.SetAttributeValue("Target", $"../notesSlides/notesSlide{nextNoteNum}.xml");
        }
    }

    private void CleanupSlideHyperlinkReferences(string deletedSlidePart)
    {
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts.ToList())
        {
            if (!kvp.Key.StartsWith("ppt/slides/_rels/slide", StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(".xml.rels", StringComparison.OrdinalIgnoreCase) ||
                kvp.Value.Root is null)
            {
                continue;
            }

            string sourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(kvp.Key);
            var removedRelIds = new List<string>();
            foreach (XElement rel in kvp.Value.Root.Elements().Where(e => e.Name.LocalName == "Relationship").ToList())
            {
                if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? target = (string?)rel.Attribute("Target");
                if (!string.IsNullOrEmpty(target) &&
                    string.Equals(OoxmlPackageValidator.ResolveTargetPath(sourceDir, target), deletedSlidePart, StringComparison.OrdinalIgnoreCase))
                {
                    string? rid = (string?)rel.Attribute("Id");
                    if (!string.IsNullOrEmpty(rid))
                    {
                        removedRelIds.Add(rid);
                    }

                    rel.Remove();
                }
            }

            if (removedRelIds.Count > 0)
            {
                string ownerSlideFile = Path.GetFileNameWithoutExtension(kvp.Key); // slideN.xml
                string ownerSlidePart = $"ppt/slides/{ownerSlideFile}";
                if (_package.XmlParts.TryGetValue(ownerSlidePart, out XDocument? ownerDoc) && ownerDoc.Root is not null)
                {
                    foreach (string rid in removedRelIds)
                    {
                        SingleSlidePackageCodec.RemoveHyperlinksByRelId(ownerDoc.Root, rid);
                    }
                }
            }
        }
    }

    private string EnsureNotesMasterExists()
    {
        XDocument presRels = _package.GetOrCreateRels(MainPartPath);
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

        int themeNum = FindNextUnusedPartNumber("ppt/theme/theme", ".xml");
        string notesThemePart = $"ppt/theme/theme{themeNum}.xml";
        _package.XmlParts[notesThemePart] = PresentationSupportXmlWriter.BuildThemeXml(new PresentationThemeBuilder());
        _package.SetOverrideContentType(notesThemePart, ThemeContentType);

        int masterNum = FindNextUnusedPartNumber("ppt/notesMasters/notesMaster", ".xml");
        string notesMasterPart = $"ppt/notesMasters/notesMaster{masterNum}.xml";
        _package.XmlParts[notesMasterPart] = PresentationSupportXmlWriter.BuildNotesMasterXml();
        _package.SetOverrideContentType(notesMasterPart, NotesMasterContentType);

        _package.AddRelationship(notesMasterPart, RelTheme, $"../theme/theme{themeNum}.xml");
        string masterRelId = _package.AddRelationship(MainPartPath, RelNotesMaster, $"notesMasters/notesMaster{masterNum}.xml");

        XElement presRoot = _package.GetRequiredXml(MainPartPath).Root!;
        XElement? masterIdLst = presRoot.Element(P + "notesMasterIdLst");
        if (masterIdLst is null)
        {
            masterIdLst = new XElement(P + "notesMasterIdLst");
            TemplateXmlHelpers.InsertElementInSchemaOrder(presRoot, masterIdLst, SingleSlidePackageCodec.PresOrder);
        }

        masterIdLst.Add(new XElement(P + "notesMasterId", new XAttribute(R + "id", masterRelId)));
        return notesMasterPart;
    }

    private int FindNextUnusedPartNumber(string prefix, string suffix)
    {
        int num = 1;
        while (_package.XmlParts.ContainsKey($"{prefix}{num}{suffix}"))
        {
            num++;
        }

        return num;
    }

    private bool IsPartReferencedByRels(string sourcePartPath, string targetPartPath)
    {
        string relsPath = TemplatePackage.BuildRelsPath(sourcePartPath);
        if (!_package.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc))
        {
            return false;
        }

        string sourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        foreach (XElement rel in relsDoc.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(target) &&
                string.Equals(OoxmlPackageValidator.ResolveTargetPath(sourceDir, target), targetPartPath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void UpdateAppSlideCount()
    {
        if (!_package.XmlParts.TryGetValue("docProps/app.xml", out XDocument? appDoc) || appDoc.Root is null)
        {
            return;
        }

        XElement? slidesElem = appDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "Slides");
        slidesElem?.SetValue(SlideCount.ToString(CultureInfo.InvariantCulture));
    }
}
