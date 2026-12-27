using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Core;
using Morion.Document.Diagrams;
using Morion.Document.Presentation;

namespace Morion.Document.Templates;

public sealed partial class PresentationTemplateEditor
{
    /// <summary>
    /// Updates the text of the 0-based <paramref name="nodeIndex"/> node inside a SmartArt diagram on the
    /// specified 1-based slide, synchronizing both <c>dgm:dataModel</c> and <c>dsp:drawing</c> parts.
    /// </summary>
    public PresentationTemplateEditor UpdateSmartArtNodeText(
        int slideNumber1Based,
        int nodeIndex,
        string newText,
        int diagramIndex = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(nodeIndex);
        ArgumentOutOfRangeException.ThrowIfNegative(diagramIndex);
        ArgumentNullException.ThrowIfNull(newText);

        string slidePart = ResolveSlidePartByIndex(slideNumber1Based);
        XDocument slideDoc = _package.GetRequiredXml(slidePart);
        List<XElement> relIdsList = slideDoc.Descendants().Where(e => e.Name.LocalName == "relIds").ToList();
        if (diagramIndex >= relIdsList.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(diagramIndex),
                diagramIndex,
                $"Slide {slideNumber1Based} contains {relIdsList.Count} SmartArt diagram(s).");
        }

        string? dmRid = (string?)relIdsList[diagramIndex].Attribute(R + "dm");
        if (string.IsNullOrEmpty(dmRid))
        {
            throw new InvalidDataException("SmartArt <dgm:relIds> element is missing r:dm attribute.");
        }

        string relsPath = TemplatePackage.BuildRelsPath(slidePart);
        if (!_package.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null)
        {
            throw new InvalidDataException($"Missing relationship part '{relsPath}' for SmartArt diagram.");
        }

        string slideDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        string? dmTarget = (string?)relsDoc.Root.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Id"), dmRid, StringComparison.Ordinal))
            ?.Attribute("Target");
        if (string.IsNullOrEmpty(dmTarget))
        {
            throw new InvalidDataException($"SmartArt data relationship '{dmRid}' was not found on '{slidePart}'.");
        }

        string dataPart = OoxmlPackageValidator.ResolveTargetPath(slideDir, dmTarget);
        XDocument dataDoc = _package.GetRequiredXml(dataPart);

        XDocument? drawingDoc = null;
        List<string> drawingParts = relsDoc.Root.Elements()
            .Where(e => e.Name.LocalName == "Relationship" &&
                        string.Equals((string?)e.Attribute("Type"), SmartArtXmlCodec.DrawingRelType, StringComparison.Ordinal) &&
                        !string.Equals((string?)e.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            .Select(e => OoxmlPackageValidator.ResolveTargetPath(slideDir, (string?)e.Attribute("Target") ?? string.Empty))
            .ToList();
        if (diagramIndex < drawingParts.Count && _package.XmlParts.TryGetValue(drawingParts[diagramIndex], out XDocument? dDoc))
        {
            drawingDoc = dDoc;
        }

        bool updated = SmartArtXmlCodec.UpdateNodeText(dataDoc, drawingDoc, nodeIndex, newText);
        if (!updated)
        {
            throw new ArgumentOutOfRangeException(nameof(nodeIndex), nodeIndex, $"SmartArt node index {nodeIndex} was not found.");
        }

        _package.MarkDirty(dataPart);
        if (drawingDoc is not null && diagramIndex < drawingParts.Count)
        {
            _package.MarkDirty(drawingParts[diagramIndex]);
        }

        return this;
    }

    /// <summary>
    /// Attaches or replaces the per-slide <c>ThemeOverridePart</c> (<c>a:themeOverride</c>) on the specified 1-based slide.
    /// </summary>
    public PresentationTemplateEditor SetThemeOverride(int slideNumber1Based, Action<SlideThemeOverrideBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        string slidePart = ResolveSlidePartByIndex(slideNumber1Based);
        var ovr = new SlideThemeOverrideBuilder();
        configure(ovr);

        var baseTheme = new PresentationThemeBuilder();
        ApplyDeckThemeToBuilder(baseTheme);
        XDocument ovrDoc = PresentationExtendedXmlWriter.BuildThemeOverrideXml(ovr, baseTheme);

        string? existing = PresentationPlaceholderResolver.ResolveRelatedPart(_package.XmlParts, slidePart, PresentationExtendedXmlWriter.RelThemeOverride);
        if (!string.IsNullOrEmpty(existing))
        {
            _package.XmlParts[existing] = ovrDoc;
            _package.SetOverrideContentType(existing, PresentationExtendedXmlWriter.CtThemeOverride);
            _package.MarkDirty(existing);
            return this;
        }

        int num = FindNextUnusedPartNumber("ppt/theme/themeOverride", ".xml");
        string part = string.Create(CultureInfo.InvariantCulture, $"ppt/theme/themeOverride{num}.xml");
        _package.XmlParts[part] = ovrDoc;
        _package.SetOverrideContentType(part, PresentationExtendedXmlWriter.CtThemeOverride);
        _package.AddRelationship(slidePart, PresentationExtendedXmlWriter.RelThemeOverride, TemplatePackage.BuildRelativeTarget("ppt/slides", part));
        return this;
    }

    /// <summary>
    /// Upserts a typed custom file property in <c>docProps/custom.xml</c> using <see cref="OoxmlCustomPropertiesCodec"/>.
    /// </summary>
    public PresentationTemplateEditor SetCustomProperty(DocumentCustomProperty property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return SetCustomProperties([property]);
    }

    /// <summary>
    /// Upserts one or more typed custom file properties in <c>docProps/custom.xml</c> while preserving existing properties.
    /// </summary>
    public PresentationTemplateEditor SetCustomProperties(IEnumerable<DocumentCustomProperty> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        var existing = new List<DocumentCustomProperty>();
        if (_package.XmlParts.TryGetValue(OoxmlCustomPropertiesCodec.CustomPropertiesPartPath, out XDocument? existingDoc))
        {
            existing.AddRange(OoxmlCustomPropertiesCodec.ReadCustomProperties(existingDoc));
        }

        foreach (DocumentCustomProperty incoming in properties)
        {
            ArgumentNullException.ThrowIfNull(incoming);
            int idx = existing.FindIndex(p => string.Equals(p.Name, incoming.Name, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) existing[idx] = incoming;
            else existing.Add(incoming);
        }

        _package.XmlParts[OoxmlCustomPropertiesCodec.CustomPropertiesPartPath] =
            OoxmlCustomPropertiesCodec.WriteCustomPropertiesXml(existing);
        _package.SetOverrideContentType(
            OoxmlCustomPropertiesCodec.CustomPropertiesPartPath,
            OoxmlCustomPropertiesCodec.CustomPropertiesContentType);
        EnsureRootRelationship(
            OoxmlCustomPropertiesCodec.CustomPropertiesRelationshipType,
            OoxmlCustomPropertiesCodec.CustomPropertiesPartPath);
        _package.MarkDirty(OoxmlCustomPropertiesCodec.CustomPropertiesPartPath);
        return this;
    }

    /// <summary>
    /// Losslessly patches core properties (<c>docProps/core.xml</c>) and writes any configured extended
    /// (<c>docProps/app.xml</c>) and custom (<c>docProps/custom.xml</c>) metadata properties.
    /// </summary>
    public PresentationTemplateEditor UpdateMetadata(Action<DocumentMetadata> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var updates = new DocumentMetadata();
        configure(updates);

        if (_package.XmlParts.TryGetValue(OoxmlCustomPropertiesCodec.CorePropertiesPartPath, out XDocument? coreDoc))
        {
            OoxmlCustomPropertiesCodec.PatchCorePropertiesLosslessly(coreDoc, updates);
            _package.MarkDirty(OoxmlCustomPropertiesCodec.CorePropertiesPartPath);
        }
        else
        {
            var newCore = XDocument.Parse(System.Text.Encoding.UTF8.GetString(DocumentMetadata.DefaultCorePropertiesUtf8));
            OoxmlCustomPropertiesCodec.PatchCorePropertiesLosslessly(newCore, updates);
            _package.XmlParts[OoxmlCustomPropertiesCodec.CorePropertiesPartPath] = newCore;
            _package.SetOverrideContentType(
                OoxmlCustomPropertiesCodec.CorePropertiesPartPath,
                OoxmlCustomPropertiesCodec.CorePropertiesContentType);
            EnsureRootRelationship(
                OoxmlCustomPropertiesCodec.CorePropertiesRelationshipType,
                OoxmlCustomPropertiesCodec.CorePropertiesPartPath);
        }

        if (updates.HasExtendedAppProperties)
        {
            _package.XmlParts[OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath] =
                OoxmlCustomPropertiesCodec.WriteExtendedPropertiesXml(updates, SlideCount);
            _package.SetOverrideContentType(
                OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath,
                OoxmlCustomPropertiesCodec.ExtendedPropertiesContentType);
            EnsureRootRelationship(
                OoxmlCustomPropertiesCodec.ExtendedPropertiesRelationshipType,
                OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath);
            _package.MarkDirty(OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath);
        }

        if (updates.CustomProperties.Count > 0)
        {
            SetCustomProperties(updates.CustomProperties);
        }

        return this;
    }

    /// <summary>Sets or replaces the package thumbnail (<c>ThumbnailPart</c>) on this presentation.</summary>
    public PresentationTemplateEditor SetThumbnail(byte[] imageBytes)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        if (imageBytes.Length == 0) throw new ArgumentException("Thumbnail image payload cannot be empty.", nameof(imageBytes));

        string thumbPath = OoxmlThumbnailCodec.ResolveThumbnailPartPath(imageBytes, out string thumbCt);
        string ext = Path.GetExtension(thumbPath).TrimStart('.');
        _package.BinaryParts[thumbPath] = imageBytes;
        _package.EnsureDefaultContentType(ext, thumbCt);

        XDocument rootRels = _package.GetOrCreateRels(string.Empty);
        XElement? existingRel = rootRels.Descendants().FirstOrDefault(e =>
            e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), OoxmlThumbnailCodec.ThumbnailRelType, StringComparison.Ordinal));
        if (existingRel is not null)
        {
            string? oldTarget = (string?)existingRel.Attribute("Target");
            if (!string.IsNullOrEmpty(oldTarget) && !string.Equals(oldTarget, thumbPath, StringComparison.OrdinalIgnoreCase))
            {
                _package.BinaryParts.Remove(oldTarget.TrimStart('/'));
            }

            existingRel.SetAttributeValue("Target", thumbPath);
            _package.MarkDirty("_rels/.rels");
        }
        else
        {
            _package.AddRelationship(string.Empty, OoxmlThumbnailCodec.ThumbnailRelType, thumbPath);
        }

        return this;
    }

    /// <summary>Updates <c>ppt/viewProps.xml</c> (<c>ViewPropertiesPart</c>) using <see cref="PresentationViewPropertiesBuilder"/>.</summary>
    public PresentationTemplateEditor SetViewProperties(Action<PresentationViewPropertiesBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var vp = new PresentationViewPropertiesBuilder();
        configure(vp);
        const string viewPropsPath = "ppt/viewProps.xml";
        _package.XmlParts[viewPropsPath] = PresentationCompletenessXmlWriter.BuildViewPropertiesXml(vp);
        _package.SetOverrideContentType(viewPropsPath, "application/vnd.openxmlformats-officedocument.presentationml.viewProps+xml");
        _package.MarkDirty(viewPropsPath);
        return this;
    }

    /// <summary>Sets or replaces <c>SlideSyncDataPart</c> metadata (<c>p:sldSyncPr</c>) on the specified 1-based slide.</summary>
    public PresentationTemplateEditor SetSlideSyncData(
        int slideNumber1Based,
        string serverSlideId,
        DateTime? serverModifiedUtc = null,
        DateTime? clientInsertedUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverSlideId);
        string slidePart = ResolveSlidePartByIndex(slideNumber1Based);
        var opts = new SlideSyncDataOptions().ServerSlideId(serverSlideId);
        if (serverModifiedUtc.HasValue) opts.ServerSlideModifiedTimeUtc(serverModifiedUtc.Value);
        if (clientInsertedUtc.HasValue) opts.ClientInsertedTimeUtc(clientInsertedUtc.Value);
        XDocument syncDoc = PresentationCompletenessXmlWriter.BuildSlideSyncPropertiesXml(opts);

        string? existing = PresentationPlaceholderResolver.ResolveRelatedPart(_package.XmlParts, slidePart, PresentationCompletenessXmlWriter.RelSlideSyncData);
        if (!string.IsNullOrEmpty(existing))
        {
            _package.XmlParts[existing] = syncDoc;
            _package.SetOverrideContentType(existing, PresentationCompletenessXmlWriter.CtSlideSyncData);
            _package.MarkDirty(existing);
            return this;
        }

        int num = FindNextUnusedPartNumber("ppt/slideSyncData/slideSyncData", ".xml");
        string part = string.Create(CultureInfo.InvariantCulture, $"ppt/slideSyncData/slideSyncData{num}.xml");
        _package.XmlParts[part] = syncDoc;
        _package.SetOverrideContentType(part, PresentationCompletenessXmlWriter.CtSlideSyncData);
        _package.AddRelationship(slidePart, PresentationCompletenessXmlWriter.RelSlideSyncData, TemplatePackage.BuildRelativeTarget("ppt/slides", part));
        return this;
    }

    private void EnsureRootRelationship(string relType, string target)
    {
        XDocument rootRels = _package.GetOrCreateRels(string.Empty);
        if (!rootRels.Descendants().Any(e => e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), relType, StringComparison.Ordinal)))
        {
            _package.AddRelationship(string.Empty, relType, target);
        }
    }
}
