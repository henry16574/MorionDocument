using System;
using System.Collections.Generic;
using System.IO;
using Morion.Document.Charts;
using Morion.Document.Equations;
using Morion.Document.Media;
using Morion.Document.Styling;

namespace Morion.Document.Presentation;

internal abstract record SlideElementModel(double XInches, double YInches, double WInches, double HInches);

internal sealed record SlideEquationModel(
    string Latex,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    MathEquationOptions Options) : SlideElementModel(XInches, YInches, WInches, HInches);

internal sealed record SlideTextBoxModel(
    string Text,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    SlideTextBoxBuilder Style) : SlideElementModel(XInches, YInches, WInches, HInches);

internal sealed record SlideBulletsModel(
    IReadOnlyList<string> Items,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    SlideBulletsBuilder Style) : SlideElementModel(XInches, YInches, WInches, HInches);

internal sealed record SlideShapeModel(
    ShapeKind Kind,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    SlideShapeBuilder Style) : SlideElementModel(XInches, YInches, WInches, HInches);

internal sealed record SlideTableModel(
    SlideTableBuilder Table,
    double XInches,
    double YInches,
    double WInches,
    double HInches) : SlideElementModel(XInches, YInches, WInches, HInches);

internal sealed record SlideImageModel(
    byte[] Bytes,
    OoxmlImageInfo Info,
    double XInches,
    double YInches,
    double MaxWInches,
    double MaxHInches,
    DocumentImageEffectOptions? Effects = null,
    SlideImageOptions? Options = null) : SlideElementModel(XInches, YInches, MaxWInches, MaxHInches);

/// <summary>
/// Fluent builder for a cover / title slide.
/// </summary>
public sealed class PresentationTitleSlideBuilder
{
    internal string TitleText { get; private set; } = string.Empty;
    internal string? SubtitleText { get; private set; }
    internal string? FooterText { get; private set; }
    internal string? BackgroundHex { get; private set; }
    internal string? TitleColorHex { get; private set; }
    internal string? SubtitleColorHex { get; private set; }
    internal string? AccentBarColorHex { get; private set; }
    internal string? SpeakerNotesText { get; private set; }
    internal bool IsHidden { get; private set; }
    internal SlideTransitionModel? Transition { get; private set; }
    internal DocumentBackgroundOptions? BackgroundOptions { get; private set; }
    internal DocumentWatermarkOptions? WatermarkOptions { get; private set; }

    /// <summary>Performs the title operation.</summary>
    public PresentationTitleSlideBuilder Title(string title) { TitleText = title; return this; }
    /// <summary>Performs the subtitle operation.</summary>
    public PresentationTitleSlideBuilder Subtitle(string? subtitle) { SubtitleText = subtitle; return this; }
    /// <summary>Performs the footer operation.</summary>
    public PresentationTitleSlideBuilder Footer(string? footer) { FooterText = footer; return this; }
    /// <summary>Performs the background color operation.</summary>
    public PresentationTitleSlideBuilder BackgroundColor(string hex) { BackgroundHex = DocumentColor.NormalizeHex(hex); BackgroundOptions = null; return this; }
    /// <summary>Performs the background gradient operation.</summary>
    public PresentationTitleSlideBuilder BackgroundGradient(string startHex, string endHex, double angleDegrees = 135.0)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(angleDegrees);
        BackgroundOptions = DocumentBackgroundOptions.CreateGradient(startHex, endHex, angleDegrees);
        return this;
    }
    /// <summary>Performs the background image operation.</summary>
    public PresentationTitleSlideBuilder BackgroundImage(byte[] imageBytes, double opacity = 1.0) { BackgroundOptions = DocumentBackgroundOptions.CreateImage(imageBytes, opacity); return this; }
    /// <summary>Performs the background image operation.</summary>
    public PresentationTitleSlideBuilder BackgroundImage(string imagePath, double opacity = 1.0) { ArgumentException.ThrowIfNullOrWhiteSpace(imagePath); return BackgroundImage(File.ReadAllBytes(imagePath), opacity); }
    /// <summary>Performs the with watermark operation.</summary>
    public PresentationTitleSlideBuilder WithWatermark(string text, Action<DocumentWatermarkOptions>? configure = null) { WatermarkOptions = DocumentWatermarkOptions.CreateText(text, configure); return this; }
    /// <summary>Performs the with image watermark operation.</summary>
    public PresentationTitleSlideBuilder WithImageWatermark(byte[] imageBytes, Action<DocumentWatermarkOptions>? configure = null) { WatermarkOptions = DocumentWatermarkOptions.CreateImage(imageBytes, configure); return this; }
    /// <summary>Performs the with image watermark operation.</summary>
    public PresentationTitleSlideBuilder WithImageWatermark(string imagePath, Action<DocumentWatermarkOptions>? configure = null) { ArgumentException.ThrowIfNullOrWhiteSpace(imagePath); return WithImageWatermark(File.ReadAllBytes(imagePath), configure); }
    /// <summary>Performs the title color operation.</summary>
    public PresentationTitleSlideBuilder TitleColor(string hex) { TitleColorHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Performs the subtitle color operation.</summary>
    public PresentationTitleSlideBuilder SubtitleColor(string hex) { SubtitleColorHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Performs the accent bar color operation.</summary>
    public PresentationTitleSlideBuilder AccentBarColor(string hex) { AccentBarColorHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Performs the with speaker notes operation.</summary>
    public PresentationTitleSlideBuilder WithSpeakerNotes(string notes) { SpeakerNotesText = notes; return this; }
    /// <summary>Marks this title slide as hidden (<c>&lt;p:sld show="0"&gt;</c>) when <paramref name="hidden"/> is <see langword="true"/>.</summary>
    public PresentationTitleSlideBuilder WithHidden(bool hidden = true) { IsHidden = hidden; return this; }

    /// <summary>Performs the with transition operation.</summary>
    public PresentationTitleSlideBuilder WithTransition(
        SlideTransitionKind kind,
        SlideTransitionSpeed speed = SlideTransitionSpeed.Medium,
        int? advanceAfterMs = null) =>
        WithTransition(kind, speed, advanceAfterMs, SlideTransitionDirection.Default, advanceOnClick: null);

    /// <summary>Configures a slide transition with direction, click-advance, and optional wheel spokes.</summary>
    public PresentationTitleSlideBuilder WithTransition(
        SlideTransitionKind kind,
        SlideTransitionSpeed speed,
        int? advanceAfterMs,
        SlideTransitionDirection direction,
        bool? advanceOnClick = null,
        int? wheelSpokes = null)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported transition kind.");
        }

        if (!Enum.IsDefined(speed))
        {
            throw new ArgumentOutOfRangeException(nameof(speed), speed, "Unsupported transition speed.");
        }

        if (advanceAfterMs.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(advanceAfterMs.Value);
        }

        if (wheelSpokes.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(wheelSpokes.Value, 1);
        }

        Transition = new SlideTransitionModel(kind, speed, advanceAfterMs, direction, advanceOnClick, wheelSpokes);
        return this;
    }
}

/// <summary>
/// Fluent builder for a content slide.
/// </summary>
public sealed partial class PresentationSlideBuilder
{
    internal string? BackgroundHex { get; private set; }
    internal string? TitleText { get; private set; }
    internal string? TitleColorHex { get; private set; }
    internal double TitleFontSizePt { get; private set; } = 26.0;
    internal bool ShowSlideNumber { get; private set; }
    internal bool HasExplicitShowSlideNumber { get; private set; }
    internal bool IsHidden { get; private set; }
    internal OoxmlTheme? AppliedTheme { get; set; }
    internal int LayoutIndex1Based { get; set; } = 1;
    internal string? FooterText { get; private set; }
    internal string? SpeakerNotesText { get; private set; }
    internal SlideTransitionModel? Transition { get; private set; }
    internal DocumentBackgroundOptions? BackgroundOptions { get; private set; }
    internal DocumentWatermarkOptions? WatermarkOptions { get; set; }
    internal List<SlideElementModel> Elements { get; } = new();
    internal List<SlideCommentModel>? LegacyComments { get; private set; }
    internal List<SlideModernCommentModel>? ModernComments { get; private set; }
    internal List<SlideTagModel>? Tags { get; private set; }
    internal List<SlideAnimationModel>? Animations { get; private set; }

    /// <summary>Performs the background color operation.</summary>
    public PresentationSlideBuilder BackgroundColor(string hex) { BackgroundHex = DocumentColor.NormalizeHex(hex); BackgroundOptions = null; return this; }
    /// <summary>Performs the background gradient operation.</summary>
    public PresentationSlideBuilder BackgroundGradient(string startHex, string endHex, double angleDegrees = 135.0)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(angleDegrees);
        BackgroundOptions = DocumentBackgroundOptions.CreateGradient(startHex, endHex, angleDegrees);
        return this;
    }
    /// <summary>Performs the background image operation.</summary>
    public PresentationSlideBuilder BackgroundImage(byte[] imageBytes, double opacity = 1.0) { BackgroundOptions = DocumentBackgroundOptions.CreateImage(imageBytes, opacity); return this; }
    /// <summary>Performs the background image operation.</summary>
    public PresentationSlideBuilder BackgroundImage(string imagePath, double opacity = 1.0) { ArgumentException.ThrowIfNullOrWhiteSpace(imagePath); return BackgroundImage(File.ReadAllBytes(imagePath), opacity); }
    /// <summary>Performs the with watermark operation.</summary>
    public PresentationSlideBuilder WithWatermark(string text, Action<DocumentWatermarkOptions>? configure = null) { WatermarkOptions = DocumentWatermarkOptions.CreateText(text, configure); return this; }
    /// <summary>Performs the with image watermark operation.</summary>
    public PresentationSlideBuilder WithImageWatermark(byte[] imageBytes, Action<DocumentWatermarkOptions>? configure = null) { WatermarkOptions = DocumentWatermarkOptions.CreateImage(imageBytes, configure); return this; }
    /// <summary>Performs the with image watermark operation.</summary>
    public PresentationSlideBuilder WithImageWatermark(string imagePath, Action<DocumentWatermarkOptions>? configure = null) { ArgumentException.ThrowIfNullOrWhiteSpace(imagePath); return WithImageWatermark(File.ReadAllBytes(imagePath), configure); }

    /// <summary>Performs the title operation.</summary>
    public PresentationSlideBuilder Title(string title, string? colorHex = null, double fontSizePt = 26.0)
    {
        PresentationTypographyHelper.ThrowIfNotFinitePositive(fontSizePt);
        TitleText = title;
        TitleColorHex = string.IsNullOrEmpty(colorHex) ? null : DocumentColor.NormalizeHex(colorHex);
        TitleFontSizePt = fontSizePt;
        return this;
    }

    /// <summary>Performs the add text box operation.</summary>
    public PresentationSlideBuilder AddTextBox(
        string text,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        Action<SlideTextBoxBuilder>? configure = null)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinite(wInches);
        PresentationTypographyHelper.ThrowIfNotFinite(hInches);
        var style = new SlideTextBoxBuilder();
        if (AppliedTheme is not null) style.ApplyThemeDefaults(AppliedTheme);
        configure?.Invoke(style);
        Elements.Add(new SlideTextBoxModel(text, xInches, yInches, wInches, hInches, style));
        return this;
    }

    /// <summary>Performs the add bullets operation.</summary>
    public PresentationSlideBuilder AddBullets(
        IEnumerable<string> items,
        double xInches = 0.7,
        double yInches = 1.4,
        double wInches = 11.9,
        double hInches = 5.3,
        Action<SlideBulletsBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinite(wInches);
        PresentationTypographyHelper.ThrowIfNotFinite(hInches);
        var style = new SlideBulletsBuilder();
        if (AppliedTheme is not null) style.ApplyThemeDefaults(AppliedTheme);
        configure?.Invoke(style);
        Elements.Add(new SlideBulletsModel(new List<string>(items), xInches, yInches, wInches, hInches, style));
        return this;
    }

    /// <summary>Performs the add shape operation.</summary>
    public PresentationSlideBuilder AddShape(
        ShapeKind kind,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        Action<SlideShapeBuilder>? configure = null)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinite(wInches);
        PresentationTypographyHelper.ThrowIfNotFinite(hInches);
        var style = new SlideShapeBuilder();
        if (AppliedTheme is not null) style.ApplyThemeDefaults(AppliedTheme);
        configure?.Invoke(style);
        Elements.Add(new SlideShapeModel(kind, xInches, yInches, wInches, hInches, style));
        return this;
    }

    /// <summary>Performs the add card operation.</summary>
    public PresentationSlideBuilder AddCard(
        string title,
        string body,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        string? accentHex = null,
        string? fillHex = null)
    {
        return AddCard(title, body, xInches, yInches, wInches, hInches, accentHex, fillHex, titleFontSizePt: null, bodyFontSizePt: null, cornerRadiusPt: PresentationTypographyHelper.DefaultRoundRectCornerRadiusPt);
    }

    /// <summary>Performs the add card operation.</summary>
    public PresentationSlideBuilder AddCard(
        string title,
        string body,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        string? accentHex,
        string? fillHex,
        double? titleFontSizePt,
        double? bodyFontSizePt = null,
        double cornerRadiusPt = PresentationTypographyHelper.DefaultRoundRectCornerRadiusPt)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinite(wInches);
        PresentationTypographyHelper.ThrowIfNotFinite(hInches);
        PresentationTypographyHelper.ThrowIfNotFinite(cornerRadiusPt);
        if (titleFontSizePt.HasValue) PresentationTypographyHelper.ThrowIfNotFinitePositive(titleFontSizePt.Value);
        if (bodyFontSizePt.HasValue) PresentationTypographyHelper.ThrowIfNotFinitePositive(bodyFontSizePt.Value);

        string accent = DocumentColor.NormalizeHex(accentHex, AppliedTheme?.Colors.Primary ?? DocumentFluentPalette.BrandPrimary);
        string fill = DocumentColor.NormalizeHex(fillHex, AppliedTheme?.Colors.Card ?? DocumentFluentPalette.SurfaceCard);
        string border = AppliedTheme?.Colors.StrokeSubtle ?? DocumentFluentPalette.StrokeSubtle;
        string titleColor = DocumentColor.GetContrastRatio(fill, accent) >= 3.0
            ? accent
            : DocumentColor.PickContrastingTextColor(fill);
        string defaultBodyColor = AppliedTheme?.Colors.TextSecondary ?? DocumentFluentPalette.TextSecondary;
        string bodyText = DocumentColor.GetContrastRatio(fill, defaultBodyColor) >= 4.5
            ? defaultBodyColor
            : DocumentColor.PickContrastingTextColor(fill);

        double safeRadiusPt = Math.Max(0.0, cornerRadiusPt);
        double cornerInset = Math.Min(hInches * 0.25, Math.Max(0.10, (safeRadiusPt / 72.0) + 0.02));
        double stripeH = Math.Max(0.16, hInches - cornerInset * 2.0);

        Elements.Add(new SlideShapeModel(
            ShapeKind.RoundedRectangle,
            xInches, yInches, wInches, hInches,
            new SlideShapeBuilder().Fill(fill).Border(border, 1.0).CornerRadiusPt(safeRadiusPt)));

        Elements.Add(new SlideShapeModel(
            ShapeKind.RoundedRectangle,
            xInches + 0.07, yInches + cornerInset, 0.06, stripeH,
            new SlideShapeBuilder().Fill(accent).CornerRadiusPt(3.0)));

        double innerX = xInches + 0.24;
        double innerW = Math.Max(0.50, wInches - 0.36);
        double resolvedTitlePt = titleFontSizePt ?? (wInches < 3.4 || hInches < 2.0 ? 15.0 : 18.0);
        double estTitleH = PresentationTypographyHelper.EstimateTextHeightInches(
            title, innerW, resolvedTitlePt, lineSpacing: 1.18, isBold: true, horizontalPaddingInches: 0.12, verticalPaddingInches: 0.06);
        double titleH = Math.Clamp(estTitleH, 0.36, Math.Max(0.42, hInches * 0.42));

        Elements.Add(new SlideTextBoxModel(
            title,
            innerX, yInches + 0.14, innerW, titleH,
            new SlideTextBoxBuilder().Bold().FontSize(resolvedTitlePt).Color(titleColor).PaddingInches(0.04, 0.02)));

        double bodyY = yInches + 0.14 + titleH + 0.08;
        double bodyH = Math.Max(0.36, (yInches + hInches - 0.12) - bodyY);
        double resolvedBodyPt = bodyFontSizePt ?? (bodyH < 1.15 ? 14.0 : 15.0);

        Elements.Add(new SlideTextBoxModel(
            body,
            innerX, bodyY, innerW, bodyH,
            new SlideTextBoxBuilder().FontSize(resolvedBodyPt).Color(bodyText).LineSpacing(1.25).PaddingInches(0.04, 0.02)));

        return this;
    }

    /// <summary>Performs the add table operation.</summary>
    public PresentationSlideBuilder AddTable(
        Action<SlideTableBuilder> configure,
        double xInches = 0.7,
        double yInches = 1.5,
        double wInches = 11.9,
        double hInches = 4.6)
    {
        ArgumentNullException.ThrowIfNull(configure);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinite(wInches);
        PresentationTypographyHelper.ThrowIfNotFinite(hInches);
        var tbl = new SlideTableBuilder();
        if (AppliedTheme is not null) tbl.ApplyThemeDefaults(AppliedTheme);
        configure(tbl);
        Elements.Add(new SlideTableModel(tbl, xInches, yInches, wInches, hInches));
        return this;
    }

    /// <summary>Performs the add table operation.</summary>
    public PresentationSlideBuilder AddTable(
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        Action<SlideTableBuilder> configure) =>
        AddTable(configure, xInches, yInches, wInches, hInches);

    /// <summary>Adds an image loaded from disk positioned within the given bounds.</summary>
    public PresentationSlideBuilder AddImage(
        string path,
        double xInches,
        double yInches,
        double maxWInches,
        double maxHInches) =>
        AddImage(path, xInches, yInches, maxWInches, maxHInches, effects: null);

    /// <summary>Adds an image loaded from disk with optional blending and visual effects.</summary>
    public PresentationSlideBuilder AddImage(
        string path,
        double xInches,
        double yInches,
        double maxWInches,
        double maxHInches,
        DocumentImageEffectOptions? effects)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return AddImage(File.ReadAllBytes(path), xInches, yInches, maxWInches, maxHInches, effects);
    }

    /// <summary>Adds an image from raw bytes positioned within the given bounds.</summary>
    public PresentationSlideBuilder AddImage(
        byte[] bytes,
        double xInches,
        double yInches,
        double maxWInches,
        double maxHInches) =>
        AddImage(bytes, xInches, yInches, maxWInches, maxHInches, effects: null);

    /// <summary>Adds an image from raw bytes with optional blending and visual effects.</summary>
    public PresentationSlideBuilder AddImage(
        byte[] bytes,
        double xInches,
        double yInches,
        double maxWInches,
        double maxHInches,
        DocumentImageEffectOptions? effects)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(maxWInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(maxHInches);
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(bytes);
        Elements.Add(new SlideImageModel(bytes, info, xInches, yInches, maxWInches, maxHInches, effects));
        return this;
    }

    /// <summary>Performs the with slide number operation.</summary>
    public PresentationSlideBuilder WithSlideNumber(bool show = true) { ShowSlideNumber = show; HasExplicitShowSlideNumber = true; return this; }
    /// <summary>Performs the with footer operation.</summary>
    public PresentationSlideBuilder WithFooter(string text) { FooterText = text; return this; }
    /// <summary>Performs the with speaker notes operation.</summary>
    public PresentationSlideBuilder WithSpeakerNotes(string notes) { SpeakerNotesText = notes; return this; }

    /// <summary>Performs the with transition operation.</summary>
    public PresentationSlideBuilder WithTransition(
        SlideTransitionKind kind,
        SlideTransitionSpeed speed = SlideTransitionSpeed.Medium,
        int? advanceAfterMs = null)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported transition kind.");
        }

        if (!Enum.IsDefined(speed))
        {
            throw new ArgumentOutOfRangeException(nameof(speed), speed, "Unsupported transition speed.");
        }

        if (advanceAfterMs.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(advanceAfterMs.Value);
        }

        Transition = new SlideTransitionModel(kind, speed, advanceAfterMs);
        return this;
    }

    /// <summary>Performs the add chart operation.</summary>
    public PresentationSlideBuilder AddChart(
        Action<ChartBuilder> configure,
        double xInches = 0.8,
        double yInches = 1.6,
        double wInches = 11.7,
        double hInches = 4.8)
    {
        ArgumentNullException.ThrowIfNull(configure);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(wInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(hInches);

        var chart = new ChartBuilder();
        if (AppliedTheme is not null) chart.WithTheme(AppliedTheme);
        configure(chart);
        Elements.Add(new SlideChartModel(chart, xInches, yInches, wInches, hInches));
        return this;
    }

    /// <summary>Performs the add rich text box operation.</summary>
    public PresentationSlideBuilder AddRichTextBox(
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        Action<SlideRichTextBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinite(wInches);
        PresentationTypographyHelper.ThrowIfNotFinite(hInches);
        var richText = new SlideRichTextBuilder();
        if (AppliedTheme is not null) richText.DefaultColor(AppliedTheme.Colors.TextPrimary);
        configure(richText);
        Elements.Add(new SlideRichTextModel(richText, xInches, yInches, wInches, hInches));
        return this;
    }

    /// <summary>Performs the add badge operation.</summary>
    public PresentationSlideBuilder AddBadge(
        string text,
        double xInches,
        double yInches,
        double wInches = 0.0,
        double hInches = 0.36,
        string? fillHex = null,
        string? textColorHex = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(wInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(hInches);
        string fill = DocumentColor.NormalizeHex(fillHex, AppliedTheme?.Colors.PrimaryTint ?? DocumentFluentPalette.BrandPrimaryTint);
        string defaultFg = AppliedTheme?.Colors.Primary ?? DocumentFluentPalette.BrandPrimary;
        string fg = !string.IsNullOrWhiteSpace(textColorHex)
            ? DocumentColor.NormalizeHex(textColorHex)
            : (DocumentColor.GetContrastRatio(fill, defaultFg) >= 4.5
                ? defaultFg
                : DocumentColor.PickContrastingTextColor(fill));
        if (DocumentColor.GetContrastRatio(fill, fg) < 4.5)
        {
            fg = DocumentColor.PickContrastingTextColor(fill);
        }

        double effectiveW = wInches > 0.0
            ? wInches
            : PresentationTypographyHelper.EstimateBadgeWidthInches(text, fontSizePt: 12.0);
        double effectiveH = Math.Max(0.32, hInches);
        double pillRadiusPt = (effectiveH * 72.0) * 0.45;

        Elements.Add(new SlideShapeModel(
            ShapeKind.RoundedRectangle,
            xInches,
            yInches,
            effectiveW,
            effectiveH,
            new SlideShapeBuilder()
                .Fill(fill)
                .Border(fg, 0.75)
                .CornerRadiusPt(pillRadiusPt)
                .Text(text, fg, 12.0, bold: true)));
        return this;
    }

    /// <summary>Performs the add connector operation.</summary>
    public PresentationSlideBuilder AddConnector(
        double x1Inches,
        double y1Inches,
        double x2Inches,
        double y2Inches,
        string? colorHex = null,
        double widthPt = 1.5,
        bool endArrow = true)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(x1Inches);
        PresentationTypographyHelper.ThrowIfNotFinite(y1Inches);
        PresentationTypographyHelper.ThrowIfNotFinite(x2Inches);
        PresentationTypographyHelper.ThrowIfNotFinite(y2Inches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(widthPt);
        string color = DocumentColor.NormalizeHex(colorHex, AppliedTheme?.Colors.Primary ?? DocumentFluentPalette.BrandPrimary);
        Elements.Add(new SlideConnectorModel(x1Inches, y1Inches, x2Inches, y2Inches, color, widthPt, endArrow));
        return this;
    }

    /// <summary>Adds an editable native PowerPoint equation box (<c>&lt;mc:AlternateContent&gt;&lt;a14:m&gt;</c>) onto the slide.</summary>
    public PresentationSlideBuilder AddEquation(
        string latex,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        Action<MathEquationOptionsBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(latex);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinite(wInches);
        PresentationTypographyHelper.ThrowIfNotFinite(hInches);
        var builder = new MathEquationOptionsBuilder().FontSize(20.0);
        if (AppliedTheme is not null) builder.Color(AppliedTheme.Colors.TextPrimary);
        configure?.Invoke(builder);
        Elements.Add(new SlideEquationModel(latex.Trim(), xInches, yInches, wInches, hInches, builder.Build()));
        return this;
    }
}
