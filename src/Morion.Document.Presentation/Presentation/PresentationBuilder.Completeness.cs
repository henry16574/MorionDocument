using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;

namespace Morion.Document.Presentation;

public sealed partial class PresentationBuilder
{
    internal PresentationPhotoAlbumOptions? PhotoAlbum { get; private set; }
    internal PresentationViewPropertiesBuilder? ViewProperties { get; private set; }
    internal PresentationFlagsBuilder? PresentationFlags { get; private set; }
    internal PresentationKinsokuOptions? Kinsoku { get; private set; }
    internal PresentationModifyVerifierOptions? ModifyVerifier { get; private set; }
    internal PresentationHeaderFooterOptions? HeaderFooterConfig { get; private set; }
    internal List<PresentationSmartTagEntry>? SmartTags { get; private set; }
    internal List<PresentationCustomDataPart>? CustomDataParts { get; private set; }
    internal byte[]? ThumbnailBytes { get; private set; }

    /// <summary>Configures presentation photo album settings emitted to <c>p:photoAlbum</c>.</summary>
    public PresentationBuilder WithPhotoAlbum(Action<PresentationPhotoAlbumOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        PhotoAlbum ??= new PresentationPhotoAlbumOptions();
        configure(PhotoAlbum);
        return this;
    }

    /// <summary>Configures presentation photo album settings (<c>p:photoAlbum</c>) with common options.</summary>
    public PresentationBuilder WithPhotoAlbum(
        PhotoAlbumLayout layout,
        PhotoAlbumFrameShape frame = PhotoAlbumFrameShape.Style1,
        bool blackWhite = false,
        bool showCaptions = false) =>
        WithPhotoAlbum(a => a.Layout(layout).Frame(frame).BlackWhite(blackWhite).ShowCaptions(showCaptions));

    /// <summary>Configures real <c>ppt/viewProps.xml</c> (<c>ViewPropertiesPart</c>) normal, slide, notes, sorter views, guides, and grid spacing.</summary>
    public PresentationBuilder WithViewProperties(Action<PresentationViewPropertiesBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ViewProperties ??= new PresentationViewPropertiesBuilder();
        configure(ViewProperties);
        return this;
    }

    /// <summary>Embeds a package thumbnail (<c>ThumbnailPart</c>, <c>docProps/thumbnail.png</c> or <c>.jpeg</c>) linked from <c>_rels/.rels</c>.</summary>
    public PresentationBuilder WithThumbnail(byte[] imageBytes)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        if (imageBytes.Length == 0) throw new ArgumentException("Thumbnail image payload cannot be empty.", nameof(imageBytes));
        ThumbnailBytes = imageBytes;
        return this;
    }

    /// <summary>Embeds a package thumbnail (<c>ThumbnailPart</c>) loaded from disk.</summary>
    public PresentationBuilder WithThumbnail(string imagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return WithThumbnail(File.ReadAllBytes(imagePath));
    }

    /// <summary>Configures presentation-level attributes on <c>p:presentation</c> (<c>firstSlideNum</c>, <c>rtl</c>, <c>showSpecialPlsOnTitleSld</c>, etc.).</summary>
    public PresentationBuilder WithPresentationFlags(Action<PresentationFlagsBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        PresentationFlags ??= new PresentationFlagsBuilder();
        configure(PresentationFlags);
        return this;
    }

    /// <summary>Sets East Asian kinsoku line-breaking rules (<c>p:kinsoku</c>) in <c>ppt/presentation.xml</c>.</summary>
    public PresentationBuilder WithKinsoku(string language, string invalidStartChars, string invalidEndChars)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(language);
        Kinsoku = new PresentationKinsokuOptions(
            language.Trim(),
            invalidStartChars ?? string.Empty,
            invalidEndChars ?? string.Empty);
        return this;
    }

    /// <summary>
    /// Attaches an ECMA-376 write-reservation password verifier (<c>p:modifyVerifier</c>) computed using
    /// <see cref="OoxmlProtectionCrypto.ComputePasswordHash"/> (SHA-512 by default).
    /// </summary>
    public PresentationBuilder WithWriteProtectionPassword(
        string password,
        int spinCount = OoxmlProtectionCrypto.DefaultSpinCount,
        string algorithmName = OoxmlProtectionCrypto.DefaultAlgorithmName)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        OoxmlProtectionHash hash = OoxmlProtectionCrypto.ComputePasswordHash(
            password,
            spinCount: spinCount,
            algorithmName: algorithmName);
        ModifyVerifier = new PresentationModifyVerifierOptions(hash);
        return this;
    }

    /// <summary>
    /// Configures master, layout, notes master, and handout master header/footer visibility (<c>p:hf</c>)
    /// and default footer/date-time text across the presentation.
    /// </summary>
    public PresentationBuilder WithHeaderFooter(Action<PresentationHeaderFooterOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        HeaderFooterConfig ??= new PresentationHeaderFooterOptions();
        configure(HeaderFooterConfig);
        return this;
    }

    /// <summary>
    /// Adds a presentation-level smart tag entry emitted via schema-valid <c>p:custDataLst</c>/<c>p:custData</c>
    /// backed by a <c>CustomXmlPart</c>.
    /// </summary>
    public PresentationBuilder AddSmartTag(string name, string value, string? namespaceUri = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        (SmartTags ??= []).Add(new PresentationSmartTagEntry(
            name.Trim(),
            value ?? string.Empty,
            string.IsNullOrWhiteSpace(namespaceUri) ? null : namespaceUri.Trim()));
        return this;
    }

    /// <summary>
    /// Adds a raw custom XML data part referenced from <c>p:presentation/p:custDataLst/p:custData</c>.
    /// </summary>
    public PresentationBuilder AddCustomDataXml(string xmlContent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xmlContent);
        _ = OoxmlXmlSecurity.ParseSecureXDocument(xmlContent);
        (CustomDataParts ??= []).Add(new PresentationCustomDataPart(xmlContent));
        return this;
    }

    /// <summary>Configures <c>a:objectDefaults</c> (<c>a:spDef</c>, <c>a:lnDef</c>, <c>a:txDef</c>) on <c>ThemePart</c>.</summary>
    public PresentationBuilder WithThemeObjectDefaults(Action<DrawingThemeObjectDefaultsOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        Theme.ObjectDefaults(configure);
        return this;
    }

    /// <summary>Adds an additional color scheme (<c>a:extraClrSchemeLst/a:extraClrScheme</c>) to <c>ThemePart</c>.</summary>
    public PresentationBuilder AddThemeExtraColorScheme(Action<DrawingThemeExtraColorScheme> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        Theme.AddExtraColorScheme(configure);
        return this;
    }
}
