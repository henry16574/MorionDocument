using System;
using System.Collections.Generic;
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
    /// slide master, theme, and relationships.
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

        InsertSlide(slide1Based, configure);
        DeleteSlide(slide1Based + 1);
        return this;
    }

    /// <summary>
    /// Replaces an existing slide (1-based) in place with a semantic auto-laid-out slide while preserving all other slides,
    /// slide master, theme, and relationships.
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

        InsertSlide(slide1Based, slideSpec);
        DeleteSlide(slide1Based + 1);
        return this;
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
