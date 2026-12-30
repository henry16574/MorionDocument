using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Presentation;

namespace Morion.Document.Templates;

public sealed partial class PresentationTemplateEditor
{
    /// <summary>
    /// Appends a new semantic auto-laid-out slide styled with this presentation's active theme and slide dimensions.
    /// </summary>
    public PresentationTemplateEditor AddSlide(ISemanticSlideSpec slideSpec)
    {
        ArgumentNullException.ThrowIfNull(slideSpec);
        PresentationBuilder tempPres = CreateDeckStyledTempPresentation();
        tempPres.AddSemanticSlide(slideSpec);
        return ImportGeneratedSlideFromBuilder(tempPres, insertAt1Based: null);
    }

    /// <summary>
    /// Inserts a newly configured slide at the specified 1-based position (<c>1..SlideCount + 1</c>),
    /// preserving the presentation's full theme, fonts, and dimensions.
    /// </summary>
    public PresentationTemplateEditor InsertSlide(int insertAt1Based, Action<PresentationSlideBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        PresentationBuilder tempPres = CreateDeckStyledTempPresentation();
        tempPres.AddSlide(configure);
        return ImportGeneratedSlideFromBuilder(tempPres, insertAt1Based);
    }

    /// <summary>
    /// Inserts a semantic auto-laid-out slide at the specified 1-based position (<c>1..SlideCount + 1</c>),
    /// preserving the presentation's full theme, fonts, and dimensions.
    /// </summary>
    public PresentationTemplateEditor InsertSlide(int insertAt1Based, ISemanticSlideSpec slideSpec)
    {
        ArgumentNullException.ThrowIfNull(slideSpec);
        PresentationBuilder tempPres = CreateDeckStyledTempPresentation();
        tempPres.AddSemanticSlide(slideSpec);
        return ImportGeneratedSlideFromBuilder(tempPres, insertAt1Based);
    }

    /// <summary>
    /// Replaces an existing slide (1-based) in place with a newly configured slide while preserving all other slides,
    /// slide master, theme, sections, custom shows, and relationships.
    /// </summary>
    public PresentationTemplateEditor ReplaceSlide(int slide1Based, Action<PresentationSlideBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        int count = SlideCount;
        if (slide1Based < 1 || slide1Based > count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slide1Based),
                $"Slide index {slide1Based} is out of range (1..{count}).");
        }

        PresentationBuilder tempPres = CreateDeckStyledTempPresentation(totalSlidesOverride: count);
        tempPres.AddSlide(configure);
        return ReplaceSlideCore(slide1Based, tempPres);
    }

    /// <summary>
    /// Replaces an existing slide (1-based) in place with a semantic auto-laid-out slide while preserving all other slides,
    /// slide master, theme, sections, custom shows, and relationships.
    /// </summary>
    public PresentationTemplateEditor ReplaceSlide(int slide1Based, ISemanticSlideSpec slideSpec)
    {
        ArgumentNullException.ThrowIfNull(slideSpec);
        int count = SlideCount;
        if (slide1Based < 1 || slide1Based > count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slide1Based),
                $"Slide index {slide1Based} is out of range (1..{count}).");
        }

        PresentationBuilder tempPres = CreateDeckStyledTempPresentation(totalSlidesOverride: count);
        tempPres.AddSemanticSlide(slideSpec);
        return ReplaceSlideCore(slide1Based, tempPres);
    }

    private PresentationTemplateEditor ReplaceSlideCore(int slide1Based, PresentationBuilder tempPres)
    {
        List<XElement> existingIds = GetSlideIdElements();
        XElement oldSldIdElem = existingIds[slide1Based - 1];
        string? oldSlideIdAttr = (string?)oldSldIdElem.Attribute("id");
        string? oldPresRelId = (string?)oldSldIdElem.Attribute(R + "id");
        string oldSlidePart = ResolveSlidePartPath(oldSldIdElem);

        ImportGeneratedSlideFromBuilder(
            tempPres,
            insertAt1Based: slide1Based,
            isReplace: true,
            out string newSlidePart,
            out string newSlideIdAttr,
            out string newPresRelId);

        SwapReplacedSlideReferences(oldSlideIdAttr, newSlideIdAttr, oldPresRelId, newPresRelId, oldSlidePart, newSlidePart);
        DeleteSlide(slide1Based + 1);
        return this;
    }

    private void SwapReplacedSlideReferences(
        string? oldSlideIdAttr,
        string newSlideIdAttr,
        string? oldPresRelId,
        string newPresRelId,
        string oldSlidePart,
        string newSlidePart)
    {
        XElement? presRoot = _package.GetRequiredXml(MainPartPath).Root;
        if (presRoot is not null)
        {
            if (!string.IsNullOrEmpty(oldSlideIdAttr))
            {
                XElement? sectionLst = presRoot.Descendants().FirstOrDefault(e => e.Name.LocalName == "sectionLst");
                if (sectionLst is not null)
                {
                    foreach (XElement sldId in sectionLst.Descendants()
                        .Where(e => e.Name.LocalName == "sldId" &&
                                    string.Equals((string?)e.Attribute("id"), oldSlideIdAttr, StringComparison.Ordinal)))
                    {
                        sldId.SetAttributeValue("id", newSlideIdAttr);
                    }
                }
            }

            if (!string.IsNullOrEmpty(oldPresRelId))
            {
                XElement? custShowLst = presRoot.Element(P + "custShowLst");
                if (custShowLst is not null)
                {
                    foreach (XElement sld in custShowLst.Descendants(P + "sld")
                        .Where(e => string.Equals((string?)e.Attribute(R + "id"), oldPresRelId, StringComparison.Ordinal)))
                    {
                        sld.SetAttributeValue(R + "id", newPresRelId);
                    }
                }
            }
        }

        string oldRelsPath = TemplatePackage.BuildRelsPath(oldSlidePart);
        string newSlideFileName = Path.GetFileName(newSlidePart);
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (string.Equals(kvp.Key, oldRelsPath, StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.StartsWith("ppt/slides/_rels/", StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(".xml.rels", StringComparison.OrdinalIgnoreCase) ||
                kvp.Value.Root is null)
            {
                continue;
            }

            string sourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(kvp.Key);
            foreach (XElement rel in kvp.Value.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                if (!string.Equals((string?)rel.Attribute("Type"), RelSlide, StringComparison.Ordinal) ||
                    string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? target = (string?)rel.Attribute("Target");
                if (!string.IsNullOrEmpty(target) &&
                    string.Equals(OoxmlPackageValidator.ResolveTargetPath(sourceDir, target), oldSlidePart, StringComparison.OrdinalIgnoreCase))
                {
                    rel.SetAttributeValue("Target", newSlideFileName);
                }
            }
        }
    }

    /// <summary>
    /// Replaces text strictly within the specified slide (1-based) and optionally its linked speaker notes,
    /// leaving all other slides in the presentation completely untouched.
    /// </summary>
    public PresentationTemplateEditor ReplaceTextOnSlide(
        int slide1Based,
        string find,
        string replace,
        bool includeSpeakerNotes = true)
    {
        ArgumentException.ThrowIfNullOrEmpty(find);
        foreach (XDocument doc in GetSlideScopedTargetDocuments(slide1Based, includeSpeakerNotes))
        {
            foreach (XElement p in doc.Descendants(A + "p"))
            {
                TemplateXmlHelpers.ReplaceTextAcrossRuns(p, A + "r", A + "t", find, replace);
            }
        }

        return this;
    }

    /// <summary>
    /// Applies multiple find-and-replace substitutions strictly within the specified slide (1-based)
    /// and optionally its linked speaker notes.
    /// </summary>
    public PresentationTemplateEditor ReplaceAllOnSlide(
        int slide1Based,
        IReadOnlyDictionary<string, string> replacements,
        bool includeSpeakerNotes = true)
    {
        ArgumentNullException.ThrowIfNull(replacements);
        if (replacements.Count == 0)
        {
            return this;
        }

        foreach (XDocument doc in GetSlideScopedTargetDocuments(slide1Based, includeSpeakerNotes))
        {
            foreach (XElement p in doc.Descendants(A + "p"))
            {
                TemplateXmlHelpers.ReplaceAllAcrossRuns(p, A + "r", A + "t", replacements);
            }
        }

        return this;
    }

    private IEnumerable<XDocument> GetSlideScopedTargetDocuments(int slide1Based, bool includeSpeakerNotes)
    {
        string slidePart = ResolveSlidePartByIndex(slide1Based);
        yield return _package.GetRequiredXml(slidePart);

        if (!includeSpeakerNotes)
        {
            yield break;
        }

        string slideRelsPath = TemplatePackage.BuildRelsPath(slidePart);
        if (!_package.XmlParts.TryGetValue(slideRelsPath, out XDocument? slideRels) || slideRels.Root is null)
        {
            yield break;
        }

        string slideDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(slideRelsPath);
        string? notesTarget = slideRels.Root.Elements()
            .Where(e => e.Name.LocalName == "Relationship" &&
                        string.Equals((string?)e.Attribute("Type"), RelNotesSlide, StringComparison.Ordinal))
            .Select(e => (string?)e.Attribute("Target"))
            .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));

        if (!string.IsNullOrWhiteSpace(notesTarget))
        {
            string notesPart = OoxmlPackageValidator.ResolveTargetPath(slideDir, notesTarget);
            if (_package.XmlParts.TryGetValue(notesPart, out XDocument? notesDoc))
            {
                yield return notesDoc;
            }
        }
    }
}
