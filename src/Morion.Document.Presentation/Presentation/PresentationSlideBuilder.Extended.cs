using System;
using System.Collections.Generic;
using Morion.Document.Charts;
using Morion.Document.Diagrams;

namespace Morion.Document.Presentation;

public sealed partial class PresentationSlideBuilder
{
    internal SlideThemeOverrideBuilder? ThemeOverride { get; private set; }

    /// <summary>
    /// Selects the 1-based <c>slideLayout</c> index (standard layouts <c>1..5</c> or custom layouts registered via
    /// <see cref="PresentationBuilder.AddCustomLayout"/>) that this slide inherits placeholders and styling from.
    /// </summary>
    public PresentationSlideBuilder WithLayout(int layoutIndex1Based)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(layoutIndex1Based, 1);
        LayoutIndex1Based = layoutIndex1Based;
        return this;
    }

    /// <summary>
    /// Attaches a per-slide <c>ThemeOverridePart</c> (<c>ppt/theme/themeOverrideN.xml</c> <c>a:themeOverride</c>)
    /// overriding color scheme slots and/or fonts for this slide only.
    /// </summary>
    public PresentationSlideBuilder WithThemeOverride(Action<SlideThemeOverrideBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ThemeOverride ??= new SlideThemeOverrideBuilder();
        configure(ThemeOverride);
        return this;
    }

    /// <summary>
    /// Binds plain text content to a layout placeholder (<c>p:ph</c>) so transform bounds and default styling
    /// inherit automatically from the referenced <c>slideLayout</c> and <c>slideMaster</c>.
    /// </summary>
    public PresentationSlideBuilder AddPlaceholderContent(
        string placeholderType,
        string text,
        string? placeholderIndex = null,
        Action<SlideTextBoxBuilder>? configureStyle = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(placeholderType);
        ArgumentNullException.ThrowIfNull(text);

        SlideTextBoxBuilder? style = null;
        if (configureStyle is not null)
        {
            style = new SlideTextBoxBuilder();
            if (AppliedTheme is not null) style.ApplyThemeDefaults(AppliedTheme);
            configureStyle(style);
        }

        Elements.Add(new SlidePlaceholderContentModel(
            placeholderType.Trim(),
            string.IsNullOrWhiteSpace(placeholderIndex) ? null : placeholderIndex.Trim(),
            text,
            style,
            null));
        return this;
    }

    /// <summary>
    /// Binds multi-paragraph rich text content to a layout placeholder (<c>p:ph</c>).
    /// </summary>
    public PresentationSlideBuilder AddPlaceholderContent(
        string placeholderType,
        Action<SlideRichTextBuilder> configureRichText,
        string? placeholderIndex = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(placeholderType);
        ArgumentNullException.ThrowIfNull(configureRichText);

        var rt = new SlideRichTextBuilder();
        if (AppliedTheme is not null) rt.DefaultColor(AppliedTheme.Colors.TextPrimary);
        configureRichText(rt);
        Elements.Add(new SlidePlaceholderContentModel(
            placeholderType.Trim(),
            string.IsNullOrWhiteSpace(placeholderIndex) ? null : placeholderIndex.Trim(),
            null,
            null,
            rt));
        return this;
    }

    /// <summary>
    /// Adds a DrawingML chart with explicit control over embedding its backing <c>.xlsx</c> workbook (<c>c:externalData</c>).
    /// </summary>
    public PresentationSlideBuilder AddChart(
        Action<ChartBuilder> configure,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        bool embedWorkbook)
    {
        ArgumentNullException.ThrowIfNull(configure);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(wInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(hInches);
        var chart = new ChartBuilder();
        if (AppliedTheme is not null)
        {
            chart.WithTheme(AppliedTheme);
        }

        configure(chart);
        Elements.Add(new SlideChartModel(chart, xInches, yInches, wInches, hInches, embedWorkbook));
        return this;
    }

    /// <summary>
    /// Adds an Office 2016+ Extended Chart (<c>cx:chartSpace</c>: Waterfall, Treemap, Sunburst, Histogram, BoxWhisker, Funnel).
    /// </summary>
    public PresentationSlideBuilder AddExtendedChart(
        ExtendedChartModel model,
        double xInches,
        double yInches,
        double wInches,
        double hInches)
    {
        ArgumentNullException.ThrowIfNull(model);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(wInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(hInches);
        Elements.Add(new SlideExtendedChartModel(model, xInches, yInches, wInches, hInches));
        return this;
    }

    /// <summary>
    /// Adds an Office 2016+ Extended Chart (<c>cx:chartSpace</c>) configured via a callback.
    /// </summary>
    public PresentationSlideBuilder AddExtendedChart(
        ExtendedChartType chartType,
        Action<ExtendedChartModel> configure,
        double xInches,
        double yInches,
        double wInches,
        double hInches)
    {
        ArgumentNullException.ThrowIfNull(configure);
        if (!Enum.IsDefined(chartType)) throw new ArgumentOutOfRangeException(nameof(chartType), chartType, "Unsupported extended chart type.");
        var model = new ExtendedChartModel { ChartType = chartType };
        configure(model);
        return AddExtendedChart(model, xInches, yInches, wInches, hInches);
    }

    /// <summary>
    /// Adds a 5-part SmartArt diagram (<c>dgm:dataModel</c>, <c>layout</c>, <c>colors</c>, <c>quickStyle</c>, <c>dsp:drawing</c>) to this slide.
    /// </summary>
    public PresentationSlideBuilder AddSmartArt(
        SmartArtDiagramModel model,
        double xInches,
        double yInches,
        double wInches,
        double hInches)
    {
        ArgumentNullException.ThrowIfNull(model);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(wInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(hInches);
        Elements.Add(new SlideSmartArtModel(model, xInches, yInches, wInches, hInches));
        return this;
    }

    /// <summary>
    /// Adds a SmartArt diagram using the specified <see cref="SmartArtLayoutKind"/> and node configuration callback.
    /// </summary>
    public PresentationSlideBuilder AddSmartArt(
        SmartArtLayoutKind layout,
        Action<SmartArtDiagramModel> configure,
        double xInches,
        double yInches,
        double wInches,
        double hInches)
    {
        ArgumentNullException.ThrowIfNull(configure);
        if (!Enum.IsDefined(layout)) throw new ArgumentOutOfRangeException(nameof(layout), layout, "Unsupported SmartArt layout kind.");
        var model = new SmartArtDiagramModel { Layout = layout };
        if (AppliedTheme is not null) model.AccentColorHex = AppliedTheme.Colors.Primary;
        configure(model);
        return AddSmartArt(model, xInches, yInches, wInches, hInches);
    }

    /// <summary>
    /// Embeds an OLE object (<c>p:oleObj</c> + <c>EmbeddedObjectPart</c>) with preview image onto this slide.
    /// </summary>
    public PresentationSlideBuilder AddOleObject(
        string name,
        string progId,
        byte[] objectBytes,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        bool showAsIcon = true,
        byte[]? previewImageBytes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(progId);
        ArgumentNullException.ThrowIfNull(objectBytes);
        if (objectBytes.Length == 0) throw new ArgumentException("OLE object payload cannot be empty.", nameof(objectBytes));
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(wInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(hInches);

        Elements.Add(new SlideOleObjectModel(
            name.Trim(),
            progId.Trim(),
            objectBytes,
            xInches,
            yInches,
            wInches,
            hInches,
            showAsIcon,
            previewImageBytes));
        return this;
    }

    /// <summary>
    /// Adds an advanced animation (<c>p:timing</c>) with motion path, interactive trigger, repeat, auto-reverse, or rewind options.
    /// </summary>
    public PresentationSlideBuilder AddAnimation(
        uint targetShapeId,
        SlideAnimationEffect effect,
        Action<SlideAnimationOptionsBuilder> configure)
    {
        ArgumentOutOfRangeException.ThrowIfZero(targetShapeId);
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new SlideAnimationOptionsBuilder();
        configure(opts);
        (Animations ??= []).Add(new SlideAnimationModel(
            targetShapeId,
            null,
            effect,
            opts.TriggerValue,
            opts.DurationMsValue,
            opts.DelayMsValue,
            opts.MotionPathValue,
            opts.InteractiveTriggerShapeIdValue,
            opts.RepeatCountValue,
            opts.AutoReverseValue,
            opts.RewindValue));
        return this;
    }

    /// <summary>
    /// Adds an advanced animation targeting the most recently added slide element with motion path, trigger, repeat, or rewind options.
    /// </summary>
    public PresentationSlideBuilder AddAnimationForLastElement(
        SlideAnimationEffect effect,
        Action<SlideAnimationOptionsBuilder> configure)
    {
        if (Elements.Count == 0)
            throw new InvalidOperationException("Add at least one slide element before calling AddAnimationForLastElement.");
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new SlideAnimationOptionsBuilder();
        configure(opts);
        (Animations ??= []).Add(new SlideAnimationModel(
            null,
            Elements.Count - 1,
            effect,
            opts.TriggerValue,
            opts.DurationMsValue,
            opts.DelayMsValue,
            opts.MotionPathValue,
            opts.InteractiveTriggerShapeIdValue,
            opts.RepeatCountValue,
            opts.AutoReverseValue,
            opts.RewindValue));
        return this;
    }

    /// <summary>
    /// Adds a relative motion path animation (<c>p:animMotion</c>) targeting the most recently added slide element.
    /// </summary>
    public PresentationSlideBuilder AddMotionPathAnimation(
        string pathCommands,
        Action<SlideAnimationOptionsBuilder>? configure = null)
    {
        if (Elements.Count == 0)
            throw new InvalidOperationException("Add at least one slide element before calling AddMotionPathAnimation.");
        ArgumentException.ThrowIfNullOrWhiteSpace(pathCommands);
        var opts = new SlideAnimationOptionsBuilder().MotionPath(pathCommands);
        configure?.Invoke(opts);
        (Animations ??= []).Add(new SlideAnimationModel(
            null,
            Elements.Count - 1,
            SlideAnimationEffect.Appear,
            opts.TriggerValue,
            opts.DurationMsValue,
            opts.DelayMsValue,
            opts.MotionPathValue,
            opts.InteractiveTriggerShapeIdValue,
            opts.RepeatCountValue,
            opts.AutoReverseValue,
            opts.RewindValue));
        return this;
    }
}
