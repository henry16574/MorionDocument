using System;
using System.Collections.Generic;
using System.IO;
using Morion.Document.Styling;

namespace Morion.Document.Presentation;

/// <summary>
/// Fluent builder for PresentationML (<c>.pptx</c>) slide decks.
/// </summary>
public sealed partial class PresentationBuilder
{
    private const string PresentationTemplateMainContentType =
        "application/vnd.openxmlformats-officedocument.presentationml.template.main+xml";
    private const string PresentationSlideShowMainContentType =
        "application/vnd.openxmlformats-officedocument.presentationml.slideshow.main+xml";

    internal DocumentMetadata Metadata { get; } = new();
    internal PresentationThemeBuilder Theme { get; } = new();
    internal OoxmlTheme? AppliedTheme { get; private set; }
    internal double SlideWidthInches { get; private set; } = 13.333333;
    internal double SlideHeightInches { get; private set; } = 7.5;
    internal SlideSizePreset? SizePreset { get; private set; } = SlideSizePreset.Widescreen16x9;
    internal bool HasExplicitSlideSize { get; private set; }
    internal DocumentWatermarkOptions? DefaultWatermarkOptions { get; private set; }
    internal List<PresentationSlideBuilder> Slides { get; } = new();
    internal int? TotalSlidesOverride { get; set; }
    internal List<PresentationSectionModel>? Sections { get; private set; }
    internal List<PresentationCustomShowModel>? CustomShows { get; private set; }
    internal PresentationShowPropertiesBuilder? ShowProperties { get; private set; }
    internal PresentationHandoutMasterOptions? HandoutMaster { get; private set; }
    internal List<SlideTagModel>? PresentationTags { get; private set; }

    /// <summary>Defines a PowerPoint slide section (<c>p14:sectionLst</c>) grouping 1-based slide numbers.</summary>
    public PresentationBuilder AddSection(string name, params int[] slideNumbers1Based)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(slideNumbers1Based);
        foreach (int s in slideNumbers1Based)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(s, 1);
        }

        (Sections ??= new List<PresentationSectionModel>()).Add(new PresentationSectionModel(name.Trim(), [.. slideNumbers1Based]));
        return this;
    }

    /// <summary>Defines a named custom slide show (<c>p:custShowLst</c>) selecting 1-based slide numbers.</summary>
    public PresentationBuilder AddCustomShow(string name, params int[] slideNumbers1Based)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(slideNumbers1Based);
        if (slideNumbers1Based.Length == 0)
        {
            throw new ArgumentException("A custom show must include at least one slide.", nameof(slideNumbers1Based));
        }

        foreach (int s in slideNumbers1Based)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(s, 1);
        }

        List<PresentationCustomShowModel> list = CustomShows ??= new List<PresentationCustomShowModel>();
        list.Add(new PresentationCustomShowModel(name.Trim(), list.Count, [.. slideNumbers1Based]));
        return this;
    }

    /// <summary>Configures presentation slide show settings emitted to <c>ppt/presProps.xml</c> (<c>p:showPr</c>).</summary>
    public PresentationBuilder WithShowProperties(Action<PresentationShowPropertiesBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ShowProperties ??= new PresentationShowPropertiesBuilder();
        configure(ShowProperties);
        return this;
    }

    /// <summary>Includes a <c>HandoutMasterPart</c> (<c>ppt/handoutMasters/handoutMaster1.xml</c>) with optional header/footer text.</summary>
    public PresentationBuilder WithHandoutMaster(bool include = true, string? headerText = null, string? footerText = null)
    {
        HandoutMaster = include ? new PresentationHandoutMasterOptions(headerText, footerText) : null;
        return this;
    }

    /// <summary>Adds a programmable presentation-level metadata tag (<c>UserDefinedTagsPart</c>).</summary>
    public PresentationBuilder AddTag(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        (PresentationTags ??= new List<SlideTagModel>()).Add(new SlideTagModel(name.Trim(), value ?? string.Empty));
        return this;
    }

    /// <summary>Performs the with metadata operation.</summary>
    public PresentationBuilder WithMetadata(Action<DocumentMetadata> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Metadata);
        return this;
    }

    /// <summary>Performs the with slide size operation.</summary>
    public PresentationBuilder WithSlideSize(SlideSizePreset preset)
    {
        HasExplicitSlideSize = true;
        ApplySlideSizeCore(preset);
        return this;
    }

    private void ApplySlideSizeCore(SlideSizePreset preset)
    {
        SizePreset = preset;
        if (preset == SlideSizePreset.Standard4x3)
        {
            SlideWidthInches = 10.0;
            SlideHeightInches = 7.5;
        }
        else
        {
            SlideWidthInches = 13.333333;
            SlideHeightInches = 7.5;
        }
    }

    /// <summary>Performs the with slide size inches operation.</summary>
    public PresentationBuilder WithSlideSizeInches(double widthInches, double heightInches)
    {
        if (!double.IsFinite(widthInches) || widthInches <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(widthInches));
        }

        if (!double.IsFinite(heightInches) || heightInches <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(heightInches));
        }

        HasExplicitSlideSize = true;
        SizePreset = null;
        SlideWidthInches = widthInches;
        SlideHeightInches = heightInches;
        return this;
    }

    /// <summary>Performs the with theme operation.</summary>
    public PresentationBuilder WithTheme(Action<PresentationThemeBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Theme);
        return this;
    }

    /// <summary>Performs the with theme operation.</summary>
    public PresentationBuilder WithTheme(OoxmlTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        AppliedTheme = theme;
        Theme.SourceTheme = theme;
        Theme.PrimaryColor(theme.Colors.Primary)
             .AccentColor(theme.Colors.Accent)
             .BackgroundColor(theme.Colors.Canvas)
             .HeadingFont(theme.Typography.HeadingFont)
             .BodyFont(theme.Typography.BodyFont)
             .EastAsiaFont(theme.Typography.EastAsiaFont);

        if (!HasExplicitSlideSize)
        {
            ApplySlideSizeCore(theme.Styles.PresentationSlideSize);
        }

        if (!string.IsNullOrWhiteSpace(theme.Styles.DefaultWatermarkText) && DefaultWatermarkOptions is null)
        {
            WithWatermark(theme.Styles.DefaultWatermarkText, w => w
                .Color(theme.Styles.DefaultWatermarkColorHex)
                .Font(theme.Typography.EastAsiaFont)
                .Opacity(theme.Styles.DefaultWatermarkOpacity)
                .Rotation(theme.Styles.DefaultWatermarkRotation));
        }

        foreach (PresentationSlideBuilder existing in Slides)
        {
            existing.AppliedTheme ??= theme;
        }

        return this;
    }

    /// <summary>Performs the with theme operation.</summary>
    public PresentationBuilder WithTheme(string presetNameOrFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetNameOrFilePath);
        OoxmlTheme theme = OoxmlThemePresets.TryGetByName(presetNameOrFilePath, out OoxmlTheme? preset)
            ? preset
            : File.Exists(presetNameOrFilePath)
                ? OoxmlTheme.Load(presetNameOrFilePath)
                : OoxmlTheme.FromPreset(presetNameOrFilePath);
        return WithTheme(theme);
    }

    /// <summary>Performs the with watermark operation.</summary>
    public PresentationBuilder WithWatermark(string text, Action<DocumentWatermarkOptions>? configure = null)
    {
        DefaultWatermarkOptions = DocumentWatermarkOptions.CreateText(text, configure);
        return this;
    }

    /// <summary>Performs the with image watermark operation.</summary>
    public PresentationBuilder WithImageWatermark(byte[] imageBytes, Action<DocumentWatermarkOptions>? configure = null)
    {
        DefaultWatermarkOptions = DocumentWatermarkOptions.CreateImage(imageBytes, configure);
        return this;
    }

    /// <summary>Performs the with image watermark operation.</summary>
    public PresentationBuilder WithImageWatermark(string imagePath, Action<DocumentWatermarkOptions>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return WithImageWatermark(File.ReadAllBytes(imagePath), configure);
    }

    /// <summary>Performs the add title slide operation.</summary>
    public PresentationBuilder AddTitleSlide(Action<PresentationTitleSlideBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var ts = new PresentationTitleSlideBuilder();
        configure(ts);

        bool isDarkCoverDefault = ts.BackgroundHex is null && ts.BackgroundOptions is null && AppliedTheme is { IsDark: true };
        bool isThemeGradientCover = ts.BackgroundHex is null && ts.BackgroundOptions is null && !isDarkCoverDefault &&
            !string.IsNullOrWhiteSpace(AppliedTheme?.Styles.DefaultSlideGradientEndHex);
        string bg = ts.BackgroundOptions?.ColorHex
            ?? ts.BackgroundHex
            ?? (isDarkCoverDefault
                ? "163554"
                : (isThemeGradientCover
                    ? (AppliedTheme!.Styles.DefaultPageBackgroundHex ?? Theme.PrimaryColorHex)
                    : Theme.PrimaryColorHex));
        string titleColor = ts.TitleColorHex ?? (isDarkCoverDefault ? AppliedTheme!.Colors.TextPrimary : (AppliedTheme?.Colors.TextOnPrimary ?? DocumentFluentPalette.TextOnBrand));
        if (DocumentColor.GetContrastRatio(bg, titleColor) < 4.5)
        {
            titleColor = DocumentColor.PickContrastingTextColor(bg);
        }

        string subColor = ts.SubtitleColorHex ?? (isDarkCoverDefault ? AppliedTheme!.Colors.TextSecondary : "DCE6F2");
        if (DocumentColor.GetContrastRatio(bg, subColor) < 4.5)
        {
            subColor = DocumentColor.PickContrastingTextColor(bg, "334155", "E2E8F0");
        }

        string accentBar = ts.AccentBarColorHex ?? Theme.AccentColorHex;

        var slide = new PresentationSlideBuilder { AppliedTheme = AppliedTheme };
        if (ts.BackgroundOptions is not null)
        {
            if (ts.BackgroundOptions.ImageBytes is not null)
            {
                slide.BackgroundImage(ts.BackgroundOptions.ImageBytes, ts.BackgroundOptions.Opacity);
            }
            else if (ts.BackgroundOptions.ColorHex is not null && ts.BackgroundOptions.GradientEndColorHex is not null)
            {
                slide.BackgroundGradient(
                    ts.BackgroundOptions.ColorHex,
                    ts.BackgroundOptions.GradientEndColorHex,
                    ts.BackgroundOptions.GradientAngleDegrees);
            }
        }
        else if (isDarkCoverDefault)
        {
            slide.BackgroundGradient("163554", AppliedTheme!.Colors.Canvas, 135.0);
        }
        else if (ts.BackgroundHex is null && AppliedTheme is not null && !string.IsNullOrWhiteSpace(AppliedTheme.Styles.DefaultSlideGradientEndHex))
        {
            slide.BackgroundGradient(
                AppliedTheme.Styles.DefaultPageBackgroundHex ?? Theme.PrimaryColorHex,
                AppliedTheme.Styles.DefaultSlideGradientEndHex,
                AppliedTheme.Styles.DefaultSlideGradientAngle);
        }
        else
        {
            slide.BackgroundColor(bg);
        }

        if (ts.WatermarkOptions is not null)
        {
            slide.WatermarkOptions = ts.WatermarkOptions;
        }

        var leftBarStyle = new SlideShapeBuilder().Fill(accentBar);
        if (AppliedTheme is not null)
        {
            leftBarStyle.ApplyThemeDefaults(AppliedTheme);
            leftBarStyle.Fill(accentBar);
        }
        slide.Elements.Add(new SlideShapeModel(ShapeKind.Rectangle, 0.0, 0.0, 0.22, SlideHeightInches, leftBarStyle));

        var topRuleStyle = new SlideShapeBuilder().Fill(accentBar);
        if (AppliedTheme is not null)
        {
            topRuleStyle.ApplyThemeDefaults(AppliedTheme);
            topRuleStyle.Fill(accentBar);
        }
        slide.Elements.Add(new SlideShapeModel(ShapeKind.Rectangle, 0.85, 2.25, 1.3, 0.08, topRuleStyle));

        var titleTbStyle = new SlideTextBoxBuilder();
        if (AppliedTheme is not null) titleTbStyle.ApplyThemeDefaults(AppliedTheme);
        titleTbStyle.FontFamily(Theme.HeadingFontName).FontSize(40).Bold().Color(titleColor);
        slide.Elements.Add(new SlideTextBoxModel(ts.TitleText, 0.85, 2.55, SlideWidthInches - 1.7, 1.5, titleTbStyle));

        if (!string.IsNullOrWhiteSpace(ts.SubtitleText))
        {
            var subTbStyle = new SlideTextBoxBuilder();
            if (AppliedTheme is not null) subTbStyle.ApplyThemeDefaults(AppliedTheme);
            subTbStyle.FontFamily(Theme.BodyFontName).FontSize(20).Color(subColor);
            slide.Elements.Add(new SlideTextBoxModel(ts.SubtitleText!, 0.85, 4.15, SlideWidthInches - 1.7, 1.0, subTbStyle));
        }

        string? footerText = !string.IsNullOrWhiteSpace(ts.FooterText)
            ? ts.FooterText
            : AppliedTheme?.Styles.PresentationFooterText;
        if (!string.IsNullOrWhiteSpace(footerText))
        {
            var footerTbStyle = new SlideTextBoxBuilder();
            if (AppliedTheme is not null) footerTbStyle.ApplyThemeDefaults(AppliedTheme);
            footerTbStyle.FontFamily(Theme.BodyFontName).FontSize(12).Color(subColor);
            slide.Elements.Add(new SlideTextBoxModel(footerText!, 0.85, SlideHeightInches - 0.80, SlideWidthInches - 1.7, 0.42, footerTbStyle));
        }

        if (!string.IsNullOrWhiteSpace(ts.SpeakerNotesText))
        {
            slide.WithSpeakerNotes(ts.SpeakerNotesText!);
        }

        if (ts.IsHidden)
        {
            slide.WithHidden(true);
        }

        if (ts.Transition is not null)
        {
            slide.WithTransition(
                ts.Transition.Kind,
                ts.Transition.Speed,
                ts.Transition.AdvanceAfterMs,
                ts.Transition.Direction,
                ts.Transition.AdvanceOnClick,
                ts.Transition.WheelSpokes);
        }
        else if (AppliedTheme is not null && AppliedTheme.Styles.PresentationTransitionKind != SlideTransitionKind.None)
        {
            slide.WithTransition(AppliedTheme.Styles.PresentationTransitionKind);
        }

        Slides.Add(slide);
        return this;
    }

    /// <summary>Performs the add slide operation.</summary>
    public PresentationBuilder AddSlide(Action<PresentationSlideBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var slide = new PresentationSlideBuilder { AppliedTheme = AppliedTheme };
        configure(slide);
        ApplyThemeSlideDefaults(slide);
        Slides.Add(slide);
        return this;
    }

    internal void ApplyThemeSlideDefaults(PresentationSlideBuilder slide)
    {
        if (AppliedTheme is null)
        {
            return;
        }

        if (slide.FooterText is null && !string.IsNullOrWhiteSpace(AppliedTheme.Styles.PresentationFooterText))
        {
            slide.WithFooter(AppliedTheme.Styles.PresentationFooterText);
        }

        if (!slide.HasExplicitShowSlideNumber && AppliedTheme.Styles.PresentationShowSlideNumber)
        {
            slide.WithSlideNumber(true);
        }

        if (slide.Transition is null && AppliedTheme.Styles.PresentationTransitionKind != SlideTransitionKind.None)
        {
            slide.WithTransition(AppliedTheme.Styles.PresentationTransitionKind);
        }

        if (slide.BackgroundOptions is null &&
            slide.BackgroundHex is null &&
            PresentationVisualsWriter.ResolveInheritedCustomBackgroundHex(slide, this) is null)
        {
            if (!string.IsNullOrWhiteSpace(AppliedTheme.Styles.DefaultSlideGradientEndHex))
            {
                slide.BackgroundGradient(
                    AppliedTheme.Styles.DefaultPageBackgroundHex ?? Theme.BackgroundColorHex,
                    AppliedTheme.Styles.DefaultSlideGradientEndHex,
                    AppliedTheme.Styles.DefaultSlideGradientAngle);
            }
            else if (!string.IsNullOrWhiteSpace(AppliedTheme.Styles.DefaultPageBackgroundHex))
            {
                slide.BackgroundColor(AppliedTheme.Styles.DefaultPageBackgroundHex);
            }
        }
    }

    /// <summary>Performs the to bytes operation.</summary>
    public byte[] ToBytes()
    {
        EnsureAtLeastOneSlide();
        return PresentationXmlWriter.BuildPackage(this);
    }

    /// <summary>Performs the to template bytes operation.</summary>
    public byte[] ToTemplateBytes()
    {
        EnsureAtLeastOneSlide();
        return PresentationXmlWriter.BuildPackage(this, PresentationTemplateMainContentType);
    }

    /// <summary>Performs the to slide show bytes operation.</summary>
    public byte[] ToSlideShowBytes()
    {
        EnsureAtLeastOneSlide();
        return PresentationXmlWriter.BuildPackage(this, PresentationSlideShowMainContentType);
    }

    /// <summary>Performs the to sldx bytes operation.</summary>
    public byte[] ToSldxBytes(int slide1Based = 1) =>
        SingleSlidePackageCodec.ExportSlide(ToBytes(), slide1Based);

    /// <summary>Performs the save as template operation.</summary>
    public void SaveAsTemplate(string path) => SavePackageBytesToPath(path, ToTemplateBytes());
    /// <summary>Performs the save as template operation.</summary>
    public void SaveAsTemplate(Stream stream) => WriteBytesToStream(stream, ToTemplateBytes());

    /// <summary>Performs the save as slide show operation.</summary>
    public void SaveAsSlideShow(string path) => SavePackageBytesToPath(path, ToSlideShowBytes());
    /// <summary>Performs the save as slide show operation.</summary>
    public void SaveAsSlideShow(Stream stream) => WriteBytesToStream(stream, ToSlideShowBytes());

    /// <summary>Performs the save slide as sldx operation.</summary>
    public void SaveSlideAsSldx(int slide1Based, string path) =>
        SavePackageBytesToPath(path, ToSldxBytes(slide1Based));

    /// <summary>Performs the save operation.</summary>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);

        string ext = Path.GetExtension(path);
        if (string.Equals(ext, ".potx", StringComparison.OrdinalIgnoreCase))
        {
            SaveAsTemplate(path);
            return;
        }

        if (string.Equals(ext, ".ppsx", StringComparison.OrdinalIgnoreCase))
        {
            SaveAsSlideShow(path);
            return;
        }

        if (string.Equals(ext, ".sldx", StringComparison.OrdinalIgnoreCase))
        {
            SaveSlideAsSldx(1, path);
            return;
        }

        SavePackageBytesToPath(path, ToBytes());
    }

    /// <summary>Performs the save operation.</summary>
    public void Save(Stream stream) => WriteBytesToStream(stream, ToBytes());

    private void EnsureAtLeastOneSlide()
    {
        if (Slides.Count == 0)
        {
            AddSlide(s => s.Title("Empty Slide"));
        }
    }

    private static void SavePackageBytesToPath(string path, byte[] bytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllBytes(path, bytes);
    }

    private static void WriteBytesToStream(Stream stream, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(stream);
        stream.Write(bytes, 0, bytes.Length);
    }
}
