using System;
using System.Collections.Generic;
using System.IO;

namespace Morion.Document.Presentation;

public sealed partial class PresentationBuilder
{
    internal CustomSlideMasterBuilder? CustomMaster { get; private set; }
    internal List<SlideEmbeddedFontModel>? EmbeddedFonts { get; private set; }

    /// <summary>
    /// Customizes the presentation's primary <c>slideMaster</c> background, placeholders,
    /// 9-level <c>p:txStyles</c>, and custom <c>slideLayout</c> definitions.
    /// </summary>
    public PresentationBuilder WithCustomMaster(Action<CustomSlideMasterBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        CustomMaster ??= new CustomSlideMasterBuilder();
        configure(CustomMaster);
        return this;
    }

    /// <summary>
    /// Appends a custom <c>slideLayout</c> to the deck and returns the assigned 1-based layout index
    /// usable with <see cref="PresentationSlideBuilder.WithLayout(int)"/>.
    /// </summary>
    public PresentationBuilder AddCustomLayout(Action<CustomSlideLayoutBuilder> configure, out int layoutIndex1Based)
    {
        ArgumentNullException.ThrowIfNull(configure);
        CustomMaster ??= new CustomSlideMasterBuilder();
        var layout = new CustomSlideLayoutBuilder();
        configure(layout);
        CustomMaster.CustomLayouts.Add(layout);
        layoutIndex1Based = PresentationSupportXmlWriter.StandardLayoutCatalog.Count + CustomMaster.CustomLayouts.Count;
        return this;
    }

    /// <summary>
    /// Embeds a binary font resource (<c>FontPart</c>) into the presentation and registers it in <c>p:embeddedFontLst</c>.
    /// </summary>
    public PresentationBuilder AddEmbeddedFont(
        string typeface,
        byte[] fontBytes,
        SlideEmbeddedFontStyle style = SlideEmbeddedFontStyle.Regular,
        string? fileExtension = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeface);
        ArgumentNullException.ThrowIfNull(fontBytes);
        if (fontBytes.Length == 0) throw new ArgumentException("Embedded font payload cannot be empty.", nameof(fontBytes));
        if (!Enum.IsDefined(style)) throw new ArgumentOutOfRangeException(nameof(style), style, "Unsupported embedded font style.");

        string ext = string.IsNullOrWhiteSpace(fileExtension)
            ? "fntdata"
            : fileExtension.Trim().TrimStart('.').ToLowerInvariant();
        string ct = ext switch
        {
            "ttf" => PresentationExtendedXmlWriter.CtFontTtf,
            "odttf" => PresentationExtendedXmlWriter.CtFontOdttf,
            _ => PresentationExtendedXmlWriter.CtFontData
        };

        (EmbeddedFonts ??= []).Add(new SlideEmbeddedFontModel(
            OoxmlXmlSecurity.StripInvalidXmlChars(typeface.Trim()),
            fontBytes,
            style,
            ct,
            ext));
        return this;
    }

    /// <summary>
    /// Embeds a font file from disk into the presentation and registers it in <c>p:embeddedFontLst</c>.
    /// </summary>
    public PresentationBuilder AddEmbeddedFont(
        string typeface,
        string fontFilePath,
        SlideEmbeddedFontStyle style = SlideEmbeddedFontStyle.Regular)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontFilePath);
        return AddEmbeddedFont(typeface, File.ReadAllBytes(fontFilePath), style, Path.GetExtension(fontFilePath));
    }
}
