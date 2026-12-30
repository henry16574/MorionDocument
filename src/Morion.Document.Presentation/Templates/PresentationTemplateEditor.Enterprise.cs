using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Presentation;

namespace Morion.Document.Templates;

public sealed partial class PresentationTemplateEditor
{
    private static readonly XNamespace P14 = PresentationEnterpriseXmlWriter.P14;
    private static readonly XNamespace P188 = PresentationEnterpriseXmlWriter.P188;
    private static readonly string[] CommonSlideDataOrder = ["bg", "spTree", "custDataLst", "controls", "extLst"];

    private const string RelThemeOverride = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/themeOverride";
    private const string RelDiagramData = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramData";
    private const string RelDiagramLayout = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramLayout";
    private const string RelDiagramQuickStyle = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramQuickStyle";
    private const string RelDiagramColors = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramColors";
    private const string RelDiagramDrawing = "http://schemas.microsoft.com/office/2007/relationships/diagramDrawing";
    private const string RelCustomXmlProps = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXmlProps";

    /// <summary>
    /// Marks or unmarks the specified 1-based slide as hidden (<c>&lt;p:sld show="0"&gt;</c>).
    /// </summary>
    public PresentationTemplateEditor SetSlideHidden(int slideNumber1Based, bool hidden = true)
    {
        string slidePart = ResolveSlidePartByIndex(slideNumber1Based);
        XDocument slideDoc = _package.GetRequiredXml(slidePart);
        XElement root = slideDoc.Root ?? throw new InvalidDataException($"Slide '{slidePart}' is missing root element.");
        if (hidden)
        {
            root.SetAttributeValue("show", "0");
        }
        else
        {
            root.Attribute("show")?.Remove();
        }

        return this;
    }

    /// <summary>
    /// Appends a legacy PowerPoint comment (<c>p:cmLst</c> / <c>p:cmAuthorLst</c>) onto the specified 1-based slide.
    /// </summary>
    public PresentationTemplateEditor AddComment(
        int slideNumber1Based,
        string author,
        string text,
        double xInches = 0.5,
        double yInches = 0.5,
        string? initials = null,
        DateTime? createdUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(author);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);

        string slidePart = ResolveSlidePartByIndex(slideNumber1Based);
        string resolvedInitials = string.IsNullOrWhiteSpace(initials)
            ? PresentationSlideBuilder.DeriveInitials(author)
            : initials.Trim();
        (int authorId, int commentIdx) = EnsureLegacyCommentAuthor(author.Trim(), resolvedInitials);

        XDocument cmDoc = GetOrCreateSlideLegacyCommentsPart(slidePart);
        long posX = (long)Math.Round(Math.Max(0.0, xInches) * 576.0);
        long posY = (long)Math.Round(Math.Max(0.0, yInches) * 576.0);
        DateTime dt = (createdUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).ToUniversalTime();

        cmDoc.Root!.Add(new XElement(P + "cm",
            new XAttribute("authorId", authorId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("dt", dt.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture)),
            new XAttribute("idx", commentIdx.ToString(CultureInfo.InvariantCulture)),
            new XElement(P + "pos",
                new XAttribute("x", posX.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("y", posY.ToString(CultureInfo.InvariantCulture))),
            new XElement(P + "text", OoxmlXmlSecurity.StripInvalidXmlChars(text))));

        return this;
    }

    /// <summary>
    /// Appends a modern Office 2021+ PowerPoint comment or reply (<c>p188:cmLst</c> / <c>p188:authorLst</c>) onto the specified 1-based slide.
    /// </summary>
    public PresentationTemplateEditor AddModernComment(
        int slideNumber1Based,
        string author,
        string text,
        string? initials = null,
        string? parentCommentId = null,
        string status = "active",
        DateTime? createdUtc = null,
        double xInches = 0.5,
        double yInches = 0.5)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(author);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);

        string slidePart = ResolveSlidePartByIndex(slideNumber1Based);
        string resolvedInitials = string.IsNullOrWhiteSpace(initials)
            ? PresentationSlideBuilder.DeriveInitials(author)
            : initials.Trim();
        string authorGuid = EnsureModernCommentAuthor(author.Trim(), resolvedInitials);

        XDocument cmDoc = GetOrCreateSlideModernCommentsPart(slidePart);
        DateTime dt = (createdUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).ToUniversalTime();
        string cleanText = OoxmlXmlSecurity.StripInvalidXmlChars(text);
        string lang = PresentationTypographyHelper.ResolveLanguageTag(cleanText);
        HashSet<string> existingIds = SingleSlidePackageCodec.CollectExistingModernCommentIds(_package);
        string cmGuid = DrawingMlEnumMaps.CreateDeterministicGuid($"edit-p188-{slidePart}-{author}-{cmDoc.Root!.Descendants().Count()}-{cleanText}");
        int dedupAttempt = 0;
        while (!existingIds.Add(cmGuid))
        {
            dedupAttempt++;
            cmGuid = DrawingMlEnumMaps.CreateDeterministicGuid($"edit-p188-{slidePart}-{author}-{cmDoc.Root!.Descendants().Count()}-{dedupAttempt}-{cleanText}");
        }
        string normalizedStatus = status?.ToLowerInvariant() switch
        {
            "resolved" => "resolved",
            "closed" => "closed",
            _ => "active"
        };

        var txBody = new XElement(P188 + "txBody",
            new XElement(A + "bodyPr"),
            new XElement(A + "lstStyle"),
            new XElement(A + "p",
                new XElement(A + "r",
                    new XElement(A + "rPr", new XAttribute("lang", lang)),
                    PresentationElementsWriter.BuildTextElement(cleanText)),
                new XElement(A + "endParaRPr", new XAttribute("lang", lang))));

        if (!string.IsNullOrWhiteSpace(parentCommentId))
        {
            XElement? parentCm = cmDoc.Root.Elements(P188 + "cm")
                .FirstOrDefault(c => string.Equals((string?)c.Attribute("id"), parentCommentId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (parentCm is not null)
            {
                XElement? replyLst = parentCm.Element(P188 + "replyLst");
                if (replyLst is null)
                {
                    replyLst = new XElement(P188 + "replyLst");
                    XElement? txBodySibling = parentCm.Element(P188 + "txBody");
                    if (txBodySibling is not null) txBodySibling.AddBeforeSelf(replyLst);
                    else parentCm.Add(replyLst);
                }

                replyLst.Add(new XElement(P188 + "reply",
                    new XAttribute("id", cmGuid),
                    new XAttribute("authorId", authorGuid),
                    new XAttribute("status", normalizedStatus),
                    new XAttribute("created", dt.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)),
                    txBody));
                return this;
            }
        }

        cmDoc.Root.Add(new XElement(P188 + "cm",
            new XAttribute("id", cmGuid),
            new XAttribute("authorId", authorGuid),
            new XAttribute("status", normalizedStatus),
            new XAttribute("created", dt.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)),
            new XElement(P188 + "unknownAnchor"),
            new XElement(P188 + "pos",
                new XAttribute("x", OoxmlUnits.InchesToEmu(Math.Max(0.0, xInches)).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("y", OoxmlUnits.InchesToEmu(Math.Max(0.0, yInches)).ToString(CultureInfo.InvariantCulture))),
            txBody));

        return this;
    }

    /// <summary>
    /// Adds a named PowerPoint section (<c>p14:sectionLst</c>) containing the specified 1-based slides.
    /// </summary>
    public PresentationTemplateEditor AddSection(string sectionName, params int[] slideNumbers1Based)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);
        ArgumentNullException.ThrowIfNull(slideNumbers1Based);
        List<XElement> slideIds = GetSlideIdElements();
        var sldIdLst = new XElement(P14 + "sldIdLst");
        foreach (int s in slideNumbers1Based)
        {
            if (s < 1 || s > slideIds.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(slideNumbers1Based), s, $"Slide index {s} is out of range (1..{slideIds.Count}).");
            }

            string? id = (string?)slideIds[s - 1].Attribute("id");
            if (!string.IsNullOrEmpty(id))
            {
                sldIdLst.Add(new XElement(P14 + "sldId", new XAttribute("id", id)));
            }
        }

        XElement sectionLst = GetOrCreateSectionList();
        sectionLst.Add(new XElement(P14 + "section",
            new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(sectionName.Trim())),
            new XAttribute("id", DrawingMlEnumMaps.CreateDeterministicGuid($"edit-sec-{sectionLst.Elements().Count()}-{sectionName}")),
            sldIdLst));
        return this;
    }

    /// <summary>Renames an existing PowerPoint section (<c>p14:section</c>) matching <paramref name="currentName"/>.</summary>
    public PresentationTemplateEditor RenameSection(string currentName, string newName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentName);
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        XElement? sectionLst = TryGetSectionList();
        XElement? match = sectionLst?.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "section" &&
                                 string.Equals((string?)e.Attribute("name"), currentName, StringComparison.Ordinal));
        match?.SetAttributeValue("name", OoxmlXmlSecurity.StripInvalidXmlChars(newName.Trim()));
        return this;
    }

    /// <summary>Removes an existing PowerPoint section (<c>p14:section</c>) matching <paramref name="sectionName"/>.</summary>
    public PresentationTemplateEditor RemoveSection(string sectionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);
        XElement? sectionLst = TryGetSectionList();
        if (sectionLst is null) return this;
        foreach (XElement sec in sectionLst.Elements()
            .Where(e => e.Name.LocalName == "section" &&
                        string.Equals((string?)e.Attribute("name"), sectionName, StringComparison.Ordinal))
            .ToList())
        {
            sec.Remove();
        }

        return this;
    }

    /// <summary>Adds a programmable name/value tag (<c>UserDefinedTagsPart</c>) onto the specified 1-based slide.</summary>
    public PresentationTemplateEditor AddSlideTag(int slideNumber1Based, string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        string slidePart = ResolveSlidePartByIndex(slideNumber1Based);
        XDocument slideDoc = _package.GetRequiredXml(slidePart);
        XElement cSld = slideDoc.Root?.Element(P + "cSld")
            ?? throw new InvalidDataException($"Slide '{slidePart}' is missing <p:cSld>.");

        XDocument tagDoc = GetOrCreateSlideTagsPart(slidePart, cSld);
        string cleanName = OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim());
        string cleanVal = OoxmlXmlSecurity.StripInvalidXmlChars(value ?? string.Empty);

        XElement? existing = tagDoc.Root!.Elements(P + "tag")
            .FirstOrDefault(t => string.Equals((string?)t.Attribute("name"), cleanName, StringComparison.Ordinal));
        if (existing is not null)
        {
            existing.SetAttributeValue("val", cleanVal);
        }
        else
        {
            tagDoc.Root.Add(new XElement(P + "tag", new XAttribute("name", cleanName), new XAttribute("val", cleanVal)));
        }

        return this;
    }

    private XElement? TryGetSectionList()
    {
        XDocument presDoc = _package.GetRequiredXml(MainPartPath);
        return presDoc.Root?.Descendants().FirstOrDefault(e => e.Name.LocalName == "sectionLst");
    }

    private XElement GetOrCreateSectionList()
    {
        XElement? existing = TryGetSectionList();
        if (existing is not null) return existing;

        XElement presRoot = _package.GetRequiredXml(MainPartPath).Root
            ?? throw new InvalidDataException("ppt/presentation.xml is missing root element.");
        XElement? extLst = presRoot.Element(P + "extLst");
        if (extLst is null)
        {
            extLst = new XElement(P + "extLst");
            TemplateXmlHelpers.InsertElementInSchemaOrder(presRoot, extLst, SingleSlidePackageCodec.PresOrder);
        }

        var sectionLst = new XElement(P14 + "sectionLst",
            new XAttribute(XNamespace.Xmlns + "p14", P14.NamespaceName));
        extLst.Add(new XElement(P + "ext",
            new XAttribute("uri", PresentationEnterpriseXmlWriter.SectionListExtUri),
            sectionLst));
        return sectionLst;
    }

    private void SyncSectionsAfterDuplicate(string? sourceSlideId, uint newSlideId)
    {
        if (string.IsNullOrEmpty(sourceSlideId)) return;
        XElement? sectionLst = TryGetSectionList();
        if (sectionLst is null) return;

        foreach (XElement sldId in sectionLst.Descendants().Where(e => e.Name.LocalName == "sldId").ToList())
        {
            if (string.Equals((string?)sldId.Attribute("id"), sourceSlideId, StringComparison.Ordinal))
            {
                sldId.AddAfterSelf(new XElement(sldId.Name, new XAttribute("id", newSlideId.ToString(CultureInfo.InvariantCulture))));
                return;
            }
        }
    }

    private void PruneDeletedSlideFromSectionsAndCustomShows(string? deletedSlideId, string deletedPresRelId)
    {
        XElement? presRoot = _package.GetRequiredXml(MainPartPath).Root;
        if (presRoot is null) return;

        if (!string.IsNullOrEmpty(deletedSlideId))
        {
            XElement? sectionLst = presRoot.Descendants().FirstOrDefault(e => e.Name.LocalName == "sectionLst");
            if (sectionLst is not null)
            {
                foreach (XElement sldId in sectionLst.Descendants()
                    .Where(e => e.Name.LocalName == "sldId" &&
                                string.Equals((string?)e.Attribute("id"), deletedSlideId, StringComparison.Ordinal))
                    .ToList())
                {
                    sldId.Remove();
                }
            }
        }

        XElement? custShowLst = presRoot.Element(P + "custShowLst");
        if (custShowLst is not null)
        {
            foreach (XElement sld in custShowLst.Descendants(P + "sld")
                .Where(e => string.Equals((string?)e.Attribute(R + "id"), deletedPresRelId, StringComparison.Ordinal))
                .ToList())
            {
                sld.Remove();
            }
        }
    }

    private void SyncSectionsAfterReorder(List<XElement> newOrderedSlideIds)
    {
        XElement? sectionLst = TryGetSectionList();
        if (sectionLst is null) return;

        var rankById = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < newOrderedSlideIds.Count; i++)
        {
            string? id = (string?)newOrderedSlideIds[i].Attribute("id");
            if (!string.IsNullOrEmpty(id)) rankById[id] = i;
        }

        List<XElement> sections = sectionLst.Elements().Where(e => e.Name.LocalName == "section").ToList();
        foreach (XElement sec in sections)
        {
            XElement? secSldIdLst = sec.Elements().FirstOrDefault(e => e.Name.LocalName == "sldIdLst");
            if (secSldIdLst is null) continue;

            List<XElement> sorted = secSldIdLst.Elements()
                .Where(e => e.Name.LocalName == "sldId")
                .OrderBy(e => rankById.TryGetValue((string?)e.Attribute("id") ?? string.Empty, out int r) ? r : int.MaxValue)
                .ToList();
            secSldIdLst.RemoveNodes();
            foreach (XElement s in sorted) secSldIdLst.Add(s);
        }

        List<XElement> sortedSections = sections
            .OrderBy(sec =>
            {
                string? firstId = (string?)sec.Descendants().FirstOrDefault(e => e.Name.LocalName == "sldId")?.Attribute("id");
                return !string.IsNullOrEmpty(firstId) && rankById.TryGetValue(firstId, out int r) ? r : int.MaxValue;
            })
            .ToList();

        sectionLst.RemoveNodes();
        foreach (XElement sec in sortedSections) sectionLst.Add(sec);
    }

    private static bool IsExclusiveCloneableSubPartRelType(string? relType) =>
        string.Equals(relType, PresentationEnterpriseXmlWriter.RelComments, StringComparison.Ordinal) ||
        string.Equals(relType, PresentationEnterpriseXmlWriter.RelModernComments, StringComparison.Ordinal) ||
        string.Equals(relType, PresentationEnterpriseXmlWriter.RelTags, StringComparison.Ordinal) ||
        string.Equals(relType, RelThemeOverride, StringComparison.Ordinal) ||
        string.Equals(relType, RelDiagramData, StringComparison.Ordinal) ||
        string.Equals(relType, RelDiagramLayout, StringComparison.Ordinal) ||
        string.Equals(relType, RelDiagramQuickStyle, StringComparison.Ordinal) ||
        string.Equals(relType, RelDiagramColors, StringComparison.Ordinal) ||
        string.Equals(relType, RelDiagramDrawing, StringComparison.Ordinal) ||
        string.Equals(relType, ExtendedChartXmlWriter.ChartExRelType, StringComparison.Ordinal) ||
        string.Equals(relType, PresentationExtendedXmlWriter.RelOleObject, StringComparison.Ordinal) ||
        string.Equals(relType, ChartEmbeddedWorkbookBuilder.EmbeddedPackageRelationshipType, StringComparison.Ordinal) ||
        string.Equals(relType, PresentationCompletenessXmlWriter.RelSlideSyncData, StringComparison.Ordinal) ||
        string.Equals(relType, PresentationCompletenessXmlWriter.RelCustomXml, StringComparison.Ordinal) ||
        string.Equals(relType, RelCustomXmlProps, StringComparison.Ordinal);

    private string CloneExclusivePartRecursive(string sourcePartPath, Dictionary<string, string> clonedMap)
    {
        string normSrc = TemplatePackage.NormalizePartPath(sourcePartPath);
        if (clonedMap.TryGetValue(normSrc, out string? alreadyCloned))
        {
            return alreadyCloned;
        }

        string destPart = AllocateUniqueClonedPartPath(normSrc);
        clonedMap[normSrc] = destPart;

        if (_package.XmlParts.TryGetValue(normSrc, out XDocument? xmlDoc))
        {
            var clonedDoc = new XDocument(xmlDoc);
            ReassignClonedCommentIdentifiersIfNeeded(clonedDoc);
            _package.XmlParts[destPart] = clonedDoc;
            string? overrideCt = _package.GetOverrideContentType(normSrc);
            if (!string.IsNullOrEmpty(overrideCt))
            {
                _package.SetOverrideContentType(destPart, overrideCt);
            }
        }
        else if (_package.BinaryParts.TryGetValue(normSrc, out byte[]? binBytes))
        {
            _package.BinaryParts[destPart] = (byte[])binBytes.Clone();
            string? overrideCt = _package.GetOverrideContentType(normSrc);
            if (!string.IsNullOrEmpty(overrideCt))
            {
                _package.SetOverrideContentType(destPart, overrideCt);
            }
        }
        else
        {
            return normSrc;
        }

        string srcRelsPath = TemplatePackage.BuildRelsPath(normSrc);
        if (_package.XmlParts.TryGetValue(srcRelsPath, out XDocument? srcRels) && srcRels.Root is not null)
        {
            var clonedRels = new XDocument(srcRels);
            string srcDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcRelsPath);
            string dstDir = Path.GetDirectoryName(destPart)?.Replace('\\', '/') ?? string.Empty;

            foreach (XElement subRel in clonedRels.Root!.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                if (string.Equals((string?)subRel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? subTarget = (string?)subRel.Attribute("Target");
                string? subType = (string?)subRel.Attribute("Type");
                if (string.IsNullOrEmpty(subTarget)) continue;

                string resolvedSub = OoxmlPackageValidator.ResolveTargetPath(srcDir, subTarget);
                if (IsExclusiveCloneableSubPartRelType(subType))
                {
                    string clonedSub = CloneExclusivePartRecursive(resolvedSub, clonedMap);
                    subRel.SetAttributeValue("Target", TemplatePackage.BuildRelativeTarget(dstDir, clonedSub));
                }
                else
                {
                    subRel.SetAttributeValue("Target", TemplatePackage.BuildRelativeTarget(dstDir, resolvedSub));
                }
            }

            _package.XmlParts[TemplatePackage.BuildRelsPath(destPart)] = clonedRels;
        }

        return destPart;
    }

    private void ReassignClonedCommentIdentifiersIfNeeded(XDocument clonedDoc)
    {
        if (clonedDoc.Root is null) return;
        if (clonedDoc.Root.Name == P + "cmLst")
        {
            SingleSlidePackageCodec.RemapLegacyCommentAuthorIds(clonedDoc, new Dictionary<int, int>(), _package);
            return;
        }

        if (clonedDoc.Root.Name == P188 + "cmLst")
        {
            foreach (XElement el in clonedDoc.Root.Descendants())
            {
                if (el.Name == P188 + "cm" || el.Name == P188 + "reply")
                {
                    el.SetAttributeValue("id", "{" + Guid.NewGuid().ToString("D").ToUpperInvariant() + "}");
                }
            }

            return;
        }

        if (string.Equals(clonedDoc.Root.Name.LocalName, "datastoreItem", StringComparison.Ordinal))
        {
            XAttribute? itemIdAttr = clonedDoc.Root.Attributes()
                .FirstOrDefault(a => string.Equals(a.Name.LocalName, "itemID", StringComparison.Ordinal));
            if (itemIdAttr is not null)
            {
                itemIdAttr.Value = "{" + Guid.NewGuid().ToString("D").ToUpperInvariant() + "}";
            }
        }
    }

    private string AllocateUniqueClonedPartPath(string sourcePartPath)
    {
        int slash = sourcePartPath.LastIndexOf('/');
        string dir = slash >= 0 ? sourcePartPath[..(slash + 1)] : string.Empty;
        string file = slash >= 0 ? sourcePartPath[(slash + 1)..] : sourcePartPath;
        int dot = file.LastIndexOf('.');
        string stem = dot >= 0 ? file[..dot] : file;
        string ext = dot >= 0 ? file[dot..] : string.Empty;

        int end = stem.Length;
        while (end > 0 && char.IsAsciiDigit(stem[end - 1])) end--;
        string baseStem = end > 0 ? stem[..end] : stem;

        int num = 1;
        while (true)
        {
            string candidate = string.Create(CultureInfo.InvariantCulture, $"{dir}{baseStem}{num}{ext}");
            if (!_package.XmlParts.ContainsKey(candidate) && !_package.BinaryParts.ContainsKey(candidate))
            {
                return candidate;
            }

            num++;
        }
    }

    private HashSet<string> CollectSlideSubPartsForGc(string slidePart)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        queue.Enqueue(slidePart);

        while (queue.Count > 0)
        {
            string current = queue.Dequeue();
            string relsPath = TemplatePackage.BuildRelsPath(current);
            if (!_package.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null)
            {
                continue;
            }

            string dir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
            foreach (XElement rel in relsDoc.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? type = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (string.IsNullOrEmpty(target) || IsSharedStructuralPartRelType(type))
                {
                    continue;
                }

                string resolved = OoxmlPackageValidator.ResolveTargetPath(dir, target);
                if (!string.Equals(resolved, slidePart, StringComparison.OrdinalIgnoreCase) &&
                    !resolved.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) &&
                    candidates.Add(resolved))
                {
                    queue.Enqueue(resolved);
                }
            }
        }

        return candidates;
    }

    private static bool IsSharedStructuralPartRelType(string? relType) =>
        string.Equals(relType, RelSlideLayout, StringComparison.Ordinal) ||
        string.Equals(relType, PresentationPlaceholderResolver.RelSlideMaster, StringComparison.Ordinal) ||
        string.Equals(relType, RelNotesMaster, StringComparison.Ordinal) ||
        string.Equals(relType, PresentationEnterpriseXmlWriter.RelHandoutMaster, StringComparison.Ordinal) ||
        string.Equals(relType, RelTheme, StringComparison.Ordinal) ||
        string.Equals(relType, PresentationEnterpriseXmlWriter.RelCommentAuthors, StringComparison.Ordinal) ||
        string.Equals(relType, PresentationEnterpriseXmlWriter.RelModernAuthors, StringComparison.Ordinal);

    private void GarbageCollectOrphanedSubParts(HashSet<string> candidates)
    {
        if (candidates.Count == 0) return;

        bool removedAny;
        do
        {
            removedAny = false;
            var referenced = CollectAllReferencedInternalParts();
            foreach (string candidate in candidates.ToList())
            {
                if (referenced.Contains(candidate)) continue;

                _package.XmlParts.Remove(candidate);
                _package.BinaryParts.Remove(candidate);
                _package.XmlParts.Remove(TemplatePackage.BuildRelsPath(candidate));
                _package.RemoveOverrideContentType(candidate);
                candidates.Remove(candidate);
                removedAny = true;
            }
        }
        while (removedAny && candidates.Count > 0);
    }

    private HashSet<string> CollectAllReferencedInternalParts()
    {
        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (!kvp.Key.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) || kvp.Value.Root is null) continue;
            string dir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(kvp.Key);
            foreach (XElement rel in kvp.Value.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase)) continue;
                string? target = (string?)rel.Attribute("Target");
                if (!string.IsNullOrEmpty(target))
                {
                    referenced.Add(OoxmlPackageValidator.ResolveTargetPath(dir, target));
                }
            }
        }

        return referenced;
    }

    private (int AuthorId, int NextCommentIdx) EnsureLegacyCommentAuthor(string authorName, string initials)
    {
        const string authorsPart = "ppt/commentAuthors.xml";
        if (!_package.XmlParts.TryGetValue(authorsPart, out XDocument? doc) || doc.Root is null)
        {
            doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(P + "cmAuthorLst", new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName)));
            _package.XmlParts[authorsPart] = doc;
            _package.SetOverrideContentType(authorsPart, PresentationEnterpriseXmlWriter.CtCommentAuthors);
            EnsurePresRelExists(PresentationEnterpriseXmlWriter.RelCommentAuthors, "commentAuthors.xml");
        }

        XElement root = doc.Root!;
        int maxId = -1;
        foreach (XElement a in root.Elements(P + "cmAuthor"))
        {
            int id = int.TryParse((string?)a.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
            if (id > maxId) maxId = id;
            if (string.Equals((string?)a.Attribute("name"), authorName, StringComparison.OrdinalIgnoreCase))
            {
                int lastIdx = int.TryParse((string?)a.Attribute("lastIdx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int li) ? li : 0;
                lastIdx++;
                a.SetAttributeValue("lastIdx", lastIdx.ToString(CultureInfo.InvariantCulture));
                return (id, lastIdx);
            }
        }

        int newId = maxId + 1;
        root.Add(new XElement(P + "cmAuthor",
            new XAttribute("id", newId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(authorName)),
            new XAttribute("initials", OoxmlXmlSecurity.StripInvalidXmlChars(initials)),
            new XAttribute("lastIdx", "1"),
            new XAttribute("clrIdx", (newId % 8).ToString(CultureInfo.InvariantCulture))));
        return (newId, 1);
    }

    private string EnsureModernCommentAuthor(string authorName, string initials)
    {
        const string authorsPart = "ppt/authors.xml";
        if (!_package.XmlParts.TryGetValue(authorsPart, out XDocument? doc) || doc.Root is null)
        {
            doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(P188 + "authorLst", new XAttribute(XNamespace.Xmlns + "p188", P188.NamespaceName)));
            _package.XmlParts[authorsPart] = doc;
            _package.SetOverrideContentType(authorsPart, PresentationEnterpriseXmlWriter.CtModernAuthors);
            EnsurePresRelExists(PresentationEnterpriseXmlWriter.RelModernAuthors, "authors.xml");
        }

        XElement root = doc.Root!;
        foreach (XElement a in root.Elements(P188 + "author"))
        {
            if (string.Equals((string?)a.Attribute("name"), authorName, StringComparison.OrdinalIgnoreCase) &&
                (string?)a.Attribute("id") is { Length: > 0 } existingId)
            {
                return existingId;
            }
        }

        string guid = DrawingMlEnumMaps.CreateDeterministicGuid($"edit-p188-author-{authorName}-{initials}");
        string userId = authorName.Replace(' ', '.').ToLowerInvariant() + "@morion.local";
        root.Add(new XElement(P188 + "author",
            new XAttribute("id", guid),
            new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(authorName)),
            new XAttribute("initials", OoxmlXmlSecurity.StripInvalidXmlChars(initials)),
            new XAttribute("userId", OoxmlXmlSecurity.StripInvalidXmlChars(userId)),
            new XAttribute("providerId", "None")));
        return guid;
    }

    private XDocument GetOrCreateSlideLegacyCommentsPart(string slidePart)
    {
        string? existing = PresentationPlaceholderResolver.ResolveRelatedPart(_package.XmlParts, slidePart, PresentationEnterpriseXmlWriter.RelComments);
        if (!string.IsNullOrEmpty(existing) && _package.XmlParts.TryGetValue(existing, out XDocument? existingDoc))
        {
            return existingDoc;
        }

        int num = FindNextUnusedPartNumber("ppt/comments/comment", ".xml");
        string part = string.Create(CultureInfo.InvariantCulture, $"ppt/comments/comment{num}.xml");
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(P + "cmLst", new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName)));
        _package.XmlParts[part] = doc;
        _package.SetOverrideContentType(part, PresentationEnterpriseXmlWriter.CtComments);
        _package.AddRelationship(slidePart, PresentationEnterpriseXmlWriter.RelComments, TemplatePackage.BuildRelativeTarget("ppt/slides", part));
        return doc;
    }

    private XDocument GetOrCreateSlideModernCommentsPart(string slidePart)
    {
        string? existing = PresentationPlaceholderResolver.ResolveRelatedPart(_package.XmlParts, slidePart, PresentationEnterpriseXmlWriter.RelModernComments);
        if (!string.IsNullOrEmpty(existing) && _package.XmlParts.TryGetValue(existing, out XDocument? existingDoc))
        {
            return existingDoc;
        }

        int num = FindNextUnusedPartNumber("ppt/comments/modernComment", ".xml");
        string part = string.Create(CultureInfo.InvariantCulture, $"ppt/comments/modernComment{num}.xml");
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(P188 + "cmLst",
                new XAttribute(XNamespace.Xmlns + "p188", P188.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName)));
        _package.XmlParts[part] = doc;
        _package.SetOverrideContentType(part, PresentationEnterpriseXmlWriter.CtModernComments);
        _package.AddRelationship(slidePart, PresentationEnterpriseXmlWriter.RelModernComments, TemplatePackage.BuildRelativeTarget("ppt/slides", part));
        return doc;
    }

    private XDocument GetOrCreateSlideTagsPart(string slidePart, XElement cSld)
    {
        string? existing = PresentationPlaceholderResolver.ResolveRelatedPart(_package.XmlParts, slidePart, PresentationEnterpriseXmlWriter.RelTags);
        if (!string.IsNullOrEmpty(existing) && _package.XmlParts.TryGetValue(existing, out XDocument? existingDoc))
        {
            return existingDoc;
        }

        int num = FindNextUnusedPartNumber("ppt/tags/tag", ".xml");
        string part = string.Create(CultureInfo.InvariantCulture, $"ppt/tags/tag{num}.xml");
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(P + "tagLst", new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName)));
        _package.XmlParts[part] = doc;
        _package.SetOverrideContentType(part, PresentationEnterpriseXmlWriter.CtTags);
        string rid = _package.AddRelationship(slidePart, PresentationEnterpriseXmlWriter.RelTags, TemplatePackage.BuildRelativeTarget("ppt/slides", part));

        XElement? custDataLst = cSld.Element(P + "custDataLst");
        if (custDataLst is null)
        {
            custDataLst = new XElement(P + "custDataLst");
            TemplateXmlHelpers.InsertElementInSchemaOrder(cSld, custDataLst, CommonSlideDataOrder);
        }

        custDataLst.Add(new XElement(P + "tags", new XAttribute(R + "id", rid)));
        return doc;
    }

    private void EnsurePresRelExists(string relType, string target)
    {
        XDocument rels = _package.GetOrCreateRels(MainPartPath);
        if (!rels.Descendants().Any(e => e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), relType, StringComparison.Ordinal)))
        {
            _package.AddRelationship(MainPartPath, relType, target);
        }
    }
}
