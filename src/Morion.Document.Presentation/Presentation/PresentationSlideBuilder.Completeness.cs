using System;
using System.Collections.Generic;
using System.Xml.Linq;

namespace Morion.Document.Presentation;

public sealed partial class PresentationSlideBuilder
{
    internal SlideSyncDataOptions? SyncData { get; private set; }
    internal List<PresentationSmartTagEntry>? SmartTags { get; private set; }
    internal List<PresentationCustomDataPart>? CustomDataParts { get; private set; }
    internal PresentationHeaderFooterOptions? HeaderFooterConfig { get; private set; }

    /// <summary>
    /// Attaches offline <c>SlideSyncDataPart</c> metadata (<c>ppt/slideSyncData/slideSyncDataN.xml</c> <c>p:sldSyncPr</c>) to this slide.
    /// </summary>
    public PresentationSlideBuilder WithSlideSyncData(
        string serverSlideId,
        DateTime? serverModifiedUtc = null,
        DateTime? clientInsertedUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverSlideId);
        var opts = new SlideSyncDataOptions().ServerSlideId(serverSlideId);
        if (serverModifiedUtc.HasValue) opts.ServerSlideModifiedTimeUtc(serverModifiedUtc.Value);
        if (clientInsertedUtc.HasValue) opts.ClientInsertedTimeUtc(clientInsertedUtc.Value);
        SyncData = opts;
        return this;
    }

    /// <summary>
    /// Configures a slide transition (including Office 2010 <c>p14:*</c> and Office 2013 <c>p15:prstTrans</c> transitions)
    /// using <see cref="SlideTransitionOptionsBuilder"/>.
    /// </summary>
    public PresentationSlideBuilder WithTransition(
        SlideTransitionKind kind,
        Action<SlideTransitionOptionsBuilder> configure)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported transition kind.");
        }

        ArgumentNullException.ThrowIfNull(configure);
        var opts = new SlideTransitionOptionsBuilder();
        configure(opts);
        Transition = new SlideTransitionModel(
            kind,
            opts.SpeedValue,
            opts.AdvanceAfterMsValue,
            opts.DirectionValue,
            opts.AdvanceOnClickValue,
            opts.WheelSpokesValue,
            opts.DurationMsValue,
            opts.PatternValue,
            opts.IsContentValue,
            opts.IsInvertedValue,
            opts.HasBounceValue,
            opts.ThroughBlackValue,
            opts.InvertXValue,
            opts.InvertYValue);
        return this;
    }

    /// <summary>
    /// Adds a slide-level smart tag entry emitted via <c>p:cSld/p:custDataLst/p:custData</c> backed by a <c>CustomXmlPart</c>.
    /// </summary>
    public PresentationSlideBuilder AddSmartTag(string name, string value, string? namespaceUri = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        (SmartTags ??= []).Add(new PresentationSmartTagEntry(
            name.Trim(),
            value ?? string.Empty,
            string.IsNullOrWhiteSpace(namespaceUri) ? null : namespaceUri.Trim()));
        return this;
    }

    /// <summary>
    /// Adds a slide-level custom XML data part referenced from <c>p:cSld/p:custDataLst/p:custData</c>.
    /// </summary>
    public PresentationSlideBuilder AddCustomDataXml(string xmlContent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xmlContent);
        _ = OoxmlXmlSecurity.ParseSecureXDocument(xmlContent);
        (CustomDataParts ??= []).Add(new PresentationCustomDataPart(xmlContent));
        return this;
    }

    /// <summary>
    /// Configures native header/footer/date-time/slide-number placeholders (<c>p:ph type="ftr"|"dt"|"sldNum"</c>) on this slide.
    /// </summary>
    public PresentationSlideBuilder WithHeaderFooter(Action<PresentationHeaderFooterOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        HeaderFooterConfig ??= new PresentationHeaderFooterOptions();
        configure(HeaderFooterConfig);
        return this;
    }

    /// <summary>
    /// Adds a composite shape group (<c>p:grpSp</c>) with explicit bounding box and optional <c>a:grpSpLocks</c>.
    /// </summary>
    public PresentationSlideBuilder AddGroup(
        string name,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        Action<PresentationSlideBuilder> configureChildren,
        Action<DrawingElementLocksOptions>? configureLocks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configureChildren);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(wInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(hInches);

        var childBuilder = new PresentationSlideBuilder { AppliedTheme = AppliedTheme };
        configureChildren(childBuilder);
        DrawingElementLocksOptions? locks = null;
        if (configureLocks is not null)
        {
            locks = new DrawingElementLocksOptions();
            configureLocks(locks);
        }

        Elements.Add(new SlideGroupModel(name, xInches, yInches, wInches, hInches, childBuilder.Elements, locks));
        return this;
    }
}
