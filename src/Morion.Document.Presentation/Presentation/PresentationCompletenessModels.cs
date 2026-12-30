using System;
using System.Collections.Generic;

namespace Morion.Document.Presentation;

/// <summary>
/// Photo album layout styles mapped to ECMA-376 <c>p:photoAlbum/@layout</c>.
/// </summary>
public enum PhotoAlbumLayout
{
    /// <summary>Fit one picture to the entire slide (<c>fitToSlide</c>).</summary>
    FitToSlide = 0,
    /// <summary>One picture per slide (<c>1pic</c>).</summary>
    OnePicture = 1,
    /// <summary>Two pictures per slide (<c>2pic</c>).</summary>
    TwoPictures = 2,
    /// <summary>Four pictures per slide (<c>4pic</c>).</summary>
    FourPictures = 3,
    /// <summary>One picture with title per slide (<c>1picTitle</c>).</summary>
    OnePictureWithTitle = 4,
    /// <summary>Two pictures with title per slide (<c>2picTitle</c>).</summary>
    TwoPicturesWithTitle = 5,
    /// <summary>Four pictures with title per slide (<c>4picTitle</c>).</summary>
    FourPicturesWithTitle = 6
}

/// <summary>
/// Photo album picture frame shape styles mapped to ECMA-376 <c>p:photoAlbum/@frame</c>.
/// </summary>
public enum PhotoAlbumFrameShape
{
    /// <summary>Rectangle frame (<c>frameStyle1</c>).</summary>
    Style1 = 0,
    /// <summary>Rounded rectangle frame (<c>frameStyle2</c>).</summary>
    Style2 = 1,
    /// <summary>Simple white frame (<c>frameStyle3</c>).</summary>
    Style3 = 2,
    /// <summary>Simple black frame (<c>frameStyle4</c>).</summary>
    Style4 = 3,
    /// <summary>Compound black frame (<c>frameStyle5</c>).</summary>
    Style5 = 4,
    /// <summary>Center shadow rectangle frame (<c>frameStyle6</c>).</summary>
    Style6 = 5,
    /// <summary>Soft edge rectangle frame (<c>frameStyle7</c>).</summary>
    Style7 = 6
}

/// <summary>
/// Fluent options for configuring a PresentationML photo album (<c>p:photoAlbum</c>).
/// </summary>
public sealed class PresentationPhotoAlbumOptions
{
    internal bool BlackWhiteValue { get; private set; }
    internal bool ShowCaptionsValue { get; private set; }
    internal PhotoAlbumLayout LayoutValue { get; private set; } = PhotoAlbumLayout.FitToSlide;
    internal PhotoAlbumFrameShape FrameValue { get; private set; } = PhotoAlbumFrameShape.Style1;

    /// <summary>Configures whether pictures render in black and white (<c>bw</c>).</summary>
    public PresentationPhotoAlbumOptions BlackWhite(bool enabled = true) { BlackWhiteValue = enabled; return this; }

    /// <summary>Configures whether captions appear below all pictures (<c>showCaptions</c>).</summary>
    public PresentationPhotoAlbumOptions ShowCaptions(bool enabled = true) { ShowCaptionsValue = enabled; return this; }

    /// <summary>Sets the photo album picture layout (<c>layout</c>).</summary>
    public PresentationPhotoAlbumOptions Layout(PhotoAlbumLayout layout)
    {
        if (!Enum.IsDefined(layout)) throw new ArgumentOutOfRangeException(nameof(layout), layout, "Unsupported photo album layout.");
        LayoutValue = layout;
        return this;
    }

    /// <summary>Sets the photo album picture frame shape (<c>frame</c>).</summary>
    public PresentationPhotoAlbumOptions Frame(PhotoAlbumFrameShape frame)
    {
        if (!Enum.IsDefined(frame)) throw new ArgumentOutOfRangeException(nameof(frame), frame, "Unsupported photo album frame shape.");
        FrameValue = frame;
        return this;
    }
}

/// <summary>
/// Programmable smart tag entry stored in PresentationML custom XML data (<c>p:custDataLst</c>/<c>p:custData</c>).
/// </summary>
public sealed record PresentationSmartTagEntry(string Name, string Value, string? NamespaceUri = null);

/// <summary>
/// Raw XML payload linked from PresentationML <c>p:custDataLst</c>/<c>p:custData</c> into a <c>CustomXmlPart</c>.
/// </summary>
public sealed record PresentationCustomDataPart(string XmlContent);

/// <summary>
/// Offline slide synchronization metadata emitted to <c>SlideSyncDataPart</c> (<c>ppt/slideSyncData/slideSyncDataN.xml</c> <c>p:sldSyncPr</c>).
/// </summary>
public sealed class SlideSyncDataOptions
{
    internal string ServerSlideIdValue { get; private set; } = string.Empty;
    internal DateTime ServerSlideModifiedTimeUtcValue { get; private set; } = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    internal DateTime ClientInsertedTimeUtcValue { get; private set; } = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Sets the slide library server identifier (<c>serverSldId</c>).</summary>
    public SlideSyncDataOptions ServerSlideId(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ServerSlideIdValue = OoxmlXmlSecurity.StripInvalidXmlChars(id.Trim());
        return this;
    }

    /// <summary>Sets the UTC timestamp when the slide was last modified on the server (<c>serverSldModifiedTime</c>).</summary>
    public SlideSyncDataOptions ServerSlideModifiedTimeUtc(DateTime utc)
    {
        ServerSlideModifiedTimeUtcValue = utc.Kind == DateTimeKind.Utc ? utc : utc.ToUniversalTime();
        return this;
    }

    /// <summary>Sets the UTC timestamp when the slide was inserted into the client deck (<c>clientInsertedTime</c>).</summary>
    public SlideSyncDataOptions ClientInsertedTimeUtc(DateTime utc)
    {
        ClientInsertedTimeUtcValue = utc.Kind == DateTimeKind.Utc ? utc : utc.ToUniversalTime();
        return this;
    }
}

/// <summary>
/// PowerPoint last-active view modes mapped to ECMA-376 <c>p:viewPr/@lastView</c>.
/// </summary>
public enum PresentationViewKind
{
    /// <summary>Normal slide editing view (<c>sldView</c>).</summary>
    SlideView = 0,
    /// <summary>Slide master view (<c>sldMasterView</c>).</summary>
    SlideMasterView = 1,
    /// <summary>Notes page view (<c>notesView</c>).</summary>
    NotesView = 2,
    /// <summary>Handout master view (<c>handoutView</c>).</summary>
    HandoutView = 3,
    /// <summary>Notes master view (<c>notesMasterView</c>).</summary>
    NotesMasterView = 4,
    /// <summary>Outline text view (<c>outlineView</c>).</summary>
    OutlineView = 5,
    /// <summary>Slide sorter view (<c>sldSorterView</c>).</summary>
    SlideSorterView = 6,
    /// <summary>Slide thumbnail view (<c>sldThumbnailView</c>).</summary>
    SlideThumbnailView = 7
}

/// <summary>
/// Splitter bar states for <c>p:normalViewPr</c>.
/// </summary>
public enum PresentationSplitterBarState
{
    /// <summary>Minimized splitter pane (<c>minimized</c>).</summary>
    Minimized = 0,
    /// <summary>Restored splitter pane (<c>restored</c>).</summary>
    Restored = 1,
    /// <summary>Maximized splitter pane (<c>maximized</c>).</summary>
    Maximized = 2
}

/// <summary>
/// Slide drawing guide (<c>p:guide</c>) emitted inside <c>p:guideLst</c> in <c>ppt/viewProps.xml</c>.
/// </summary>
public sealed record PresentationViewGuide(bool IsHorizontal, int PositionEighthPoints);

/// <summary>
/// Fluent builder for <c>ppt/viewProps.xml</c> (<c>ViewPropertiesPart</c> <c>p:viewPr</c>),
/// configuring normal view, slide view, notes view, sorter view, guides, zoom, and grid spacing.
/// </summary>
public sealed class PresentationViewPropertiesBuilder
{
    internal PresentationViewKind LastViewValue { get; private set; } = PresentationViewKind.SlideView;
    internal bool ShowCommentsValue { get; private set; } = true;

    internal int RestoredLeftPercentThousandths { get; private set; } = 15620;
    internal int RestoredTopPercentThousandths { get; private set; } = 94660;
    internal bool ShowOutlineIconsValue { get; private set; } = true;
    internal bool SnapVerticalSplitterValue { get; private set; }
    internal PresentationSplitterBarState? VertBarStateValue { get; private set; }
    internal PresentationSplitterBarState? HorzBarStateValue { get; private set; }
    internal bool PreferSingleViewValue { get; private set; }

    internal bool IncludeSlideView { get; private set; }
    internal int SlideZoomNumerator { get; private set; } = 100;
    internal int SlideZoomDenominator { get; private set; } = 100;
    internal long SlideOriginX { get; private set; }
    internal long SlideOriginY { get; private set; }
    internal bool SlideVariableScale { get; private set; } = true;
    internal bool SlideSnapToGrid { get; private set; } = true;
    internal bool SlideSnapToObjects { get; private set; } = true;
    internal bool SlideShowGuides { get; private set; }
    internal List<PresentationViewGuide>? SlideGuides { get; private set; }

    internal bool IncludeNotesView { get; private set; }
    internal int NotesZoomNumerator { get; private set; } = 100;
    internal int NotesZoomDenominator { get; private set; } = 100;
    internal bool NotesSnapToGrid { get; private set; } = true;
    internal bool NotesShowGuides { get; private set; }

    internal bool IncludeSorterView { get; private set; }
    internal int SorterZoomNumerator { get; private set; } = 66;
    internal int SorterZoomDenominator { get; private set; } = 100;
    internal bool SorterShowFormatting { get; private set; } = true;

    internal long? GridSpacingCxEmu { get; private set; }
    internal long? GridSpacingCyEmu { get; private set; }

    /// <summary>Sets the last-opened presentation view (<c>p:viewPr/@lastView</c>).</summary>
    public PresentationViewPropertiesBuilder LastView(PresentationViewKind kind)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported presentation view kind.");
        LastViewValue = kind;
        return this;
    }

    /// <summary>Configures whether slide comments are visible in the editor (<c>p:viewPr/@showComments</c>).</summary>
    public PresentationViewPropertiesBuilder ShowComments(bool show = true) { ShowCommentsValue = show; return this; }

    /// <summary>Configures <c>p:normalViewPr</c> splitter sizes (in percent 0..100) and optional bar states.</summary>
    public PresentationViewPropertiesBuilder NormalView(
        double restoredLeftPercent = 15.62,
        double restoredTopPercent = 94.66,
        bool showOutlineIcons = true,
        bool snapVerticalSplitter = false,
        PresentationSplitterBarState? verticalBarState = null,
        PresentationSplitterBarState? horizontalBarState = null,
        bool preferSingleView = false)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(restoredLeftPercent);
        PresentationTypographyHelper.ThrowIfNotFinite(restoredTopPercent);
        RestoredLeftPercentThousandths = Math.Clamp((int)Math.Round(restoredLeftPercent * 1000.0), 0, 100000);
        RestoredTopPercentThousandths = Math.Clamp((int)Math.Round(restoredTopPercent * 1000.0), 0, 100000);
        ShowOutlineIconsValue = showOutlineIcons;
        SnapVerticalSplitterValue = snapVerticalSplitter;
        VertBarStateValue = verticalBarState;
        HorzBarStateValue = horizontalBarState;
        PreferSingleViewValue = preferSingleView;
        return this;
    }

    /// <summary>Configures <c>p:slideViewPr</c> zoom percentage, grid snapping, and guide display.</summary>
    public PresentationViewPropertiesBuilder SlideView(
        int zoomPercent = 100,
        bool snapToGrid = true,
        bool snapToObjects = true,
        bool showGuides = false,
        bool variableScale = true,
        long originX = 0,
        long originY = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(zoomPercent, 10);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(zoomPercent, 400);
        IncludeSlideView = true;
        SlideZoomNumerator = zoomPercent;
        SlideZoomDenominator = 100;
        SlideSnapToGrid = snapToGrid;
        SlideSnapToObjects = snapToObjects;
        SlideShowGuides = showGuides;
        SlideVariableScale = variableScale;
        SlideOriginX = originX;
        SlideOriginY = originY;
        return this;
    }

    /// <summary>Adds a horizontal or vertical alignment guide (<c>p:guide</c>) to <c>p:slideViewPr</c>.</summary>
    public PresentationViewPropertiesBuilder AddSlideGuide(bool isHorizontal, int positionEighthPoints)
    {
        IncludeSlideView = true;
        SlideShowGuides = true;
        (SlideGuides ??= []).Add(new PresentationViewGuide(isHorizontal, positionEighthPoints));
        return this;
    }

    /// <summary>Configures <c>p:notesViewPr</c> zoom percentage and grid/guide options.</summary>
    public PresentationViewPropertiesBuilder NotesView(int zoomPercent = 100, bool snapToGrid = true, bool showGuides = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(zoomPercent, 10);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(zoomPercent, 400);
        IncludeNotesView = true;
        NotesZoomNumerator = zoomPercent;
        NotesZoomDenominator = 100;
        NotesSnapToGrid = snapToGrid;
        NotesShowGuides = showGuides;
        return this;
    }

    /// <summary>Configures <c>p:sorterViewPr</c> zoom percentage and slide formatting visibility.</summary>
    public PresentationViewPropertiesBuilder SorterView(int zoomPercent = 66, bool showFormatting = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(zoomPercent, 10);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(zoomPercent, 400);
        IncludeSorterView = true;
        SorterZoomNumerator = zoomPercent;
        SorterZoomDenominator = 100;
        SorterShowFormatting = showFormatting;
        return this;
    }

    /// <summary>Sets the slide editor grid spacing (<c>p:gridSpacing</c>) in EMUs.</summary>
    public PresentationViewPropertiesBuilder GridSpacingEmu(long cxEmu, long cyEmu)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cxEmu);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cyEmu);
        GridSpacingCxEmu = cxEmu;
        GridSpacingCyEmu = cyEmu;
        return this;
    }

    /// <summary>Sets the slide editor grid spacing (<c>p:gridSpacing</c>) in inches.</summary>
    public PresentationViewPropertiesBuilder GridSpacingInches(double xInches, double yInches)
    {
        PresentationTypographyHelper.ThrowIfNotFinitePositive(xInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(yInches);
        return GridSpacingEmu(OoxmlUnits.InchesToEmu(xInches), OoxmlUnits.InchesToEmu(yInches));
    }
}

/// <summary>
/// Fluent builder for presentation-level attributes on <c>p:presentation</c>.
/// </summary>
public sealed class PresentationFlagsBuilder
{
    internal int? FirstSlideNumberValue { get; private set; }
    internal bool? ShowSpecialPlaceholdersOnTitleSlideValue { get; private set; }
    internal bool? RightToLeftValue { get; private set; }
    internal bool? StrictFirstAndLastCharsValue { get; private set; }
    internal bool? SaveSubsetFontsValue { get; private set; }
    internal bool? AutoCompressPicturesValue { get; private set; }
    internal bool? EmbedTrueTypeFontsValue { get; private set; }
    internal bool? RemovePersonalInfoOnSaveValue { get; private set; }

    /// <summary>Sets the starting slide number (<c>firstSlideNum</c>, default <c>1</c>).</summary>
    public PresentationFlagsBuilder FirstSlideNumber(int firstSlideNum)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(firstSlideNum);
        FirstSlideNumberValue = firstSlideNum;
        return this;
    }

    /// <summary>Configures whether special placeholders show on title slides (<c>showSpecialPlsOnTitleSld</c>).</summary>
    public PresentationFlagsBuilder ShowSpecialPlaceholdersOnTitleSlide(bool show = true) { ShowSpecialPlaceholdersOnTitleSlideValue = show; return this; }

    /// <summary>Configures right-to-left presentation flow (<c>rtl</c>).</summary>
    public PresentationFlagsBuilder RightToLeft(bool rtl = true) { RightToLeftValue = rtl; return this; }

    /// <summary>Configures strict East Asian line-breaking rules (<c>strictFirstAndLastChars</c>).</summary>
    public PresentationFlagsBuilder StrictFirstAndLastChars(bool strict = true) { StrictFirstAndLastCharsValue = strict; return this; }

    /// <summary>Configures subset font embedding (<c>saveSubsetFonts</c>).</summary>
    public PresentationFlagsBuilder SaveSubsetFonts(bool saveSubset = true) { SaveSubsetFontsValue = saveSubset; return this; }

    /// <summary>Configures automatic picture compression (<c>autoCompressPictures</c>).</summary>
    public PresentationFlagsBuilder AutoCompressPictures(bool compress = true) { AutoCompressPicturesValue = compress; return this; }

    /// <summary>Configures TrueType font embedding flag (<c>embedTrueTypeFonts</c>).</summary>
    public PresentationFlagsBuilder EmbedTrueTypeFonts(bool embed = true) { EmbedTrueTypeFontsValue = embed; return this; }

    /// <summary>Configures removal of personal info on save (<c>removePersonalInfoOnSave</c>).</summary>
    public PresentationFlagsBuilder RemovePersonalInfoOnSave(bool remove = true) { RemovePersonalInfoOnSaveValue = remove; return this; }
}

/// <summary>
/// East Asian kinsoku line-breaking rules emitted to <c>p:kinsoku</c> in <c>ppt/presentation.xml</c>.
/// </summary>
public sealed record PresentationKinsokuOptions(
    string Language,
    string InvalidStartChars,
    string InvalidEndChars);

/// <summary>
/// Write-reservation modification verifier emitted to <c>p:modifyVerifier</c> in <c>ppt/presentation.xml</c>.
/// </summary>
public sealed record PresentationModifyVerifierOptions(
    OoxmlProtectionHash ProtectionHash,
    string CryptProviderType = "rsaAES");

/// <summary>
/// Fluent builder for header/footer/slide-number/date-time configuration (<c>p:hf</c>) on masters, layouts, and slides.
/// </summary>
public sealed class PresentationHeaderFooterOptions
{
    internal bool ShowHeaderValue { get; private set; }
    internal bool ShowFooterValue { get; private set; } = true;
    internal bool ShowSlideNumberValue { get; private set; } = true;
    internal bool ShowDateTimeValue { get; private set; } = true;
    internal string? HeaderTextValue { get; private set; }
    internal string? FooterTextValue { get; private set; }
    internal string? DateTimeTextValue { get; private set; }

    /// <summary>Configures whether the header placeholder is shown (<c>p:hf/@hdr</c>) with optional text.</summary>
    public PresentationHeaderFooterOptions Header(bool show = true, string? text = null)
    {
        ShowHeaderValue = show;
        if (text is not null) HeaderTextValue = OoxmlXmlSecurity.StripInvalidXmlChars(text);
        return this;
    }

    /// <summary>Configures whether the footer placeholder is shown (<c>p:hf/@ftr</c>) with optional text.</summary>
    public PresentationHeaderFooterOptions Footer(bool show = true, string? text = null)
    {
        ShowFooterValue = show;
        if (text is not null) FooterTextValue = OoxmlXmlSecurity.StripInvalidXmlChars(text);
        return this;
    }

    /// <summary>Configures whether the slide number placeholder is shown (<c>p:hf/@sldNum</c>).</summary>
    public PresentationHeaderFooterOptions SlideNumber(bool show = true) { ShowSlideNumberValue = show; return this; }

    /// <summary>Configures whether the date/time placeholder is shown (<c>p:hf/@dt</c>) with optional preview text.</summary>
    public PresentationHeaderFooterOptions DateTime(bool show = true, string? text = null)
    {
        ShowDateTimeValue = show;
        if (text is not null) DateTimeTextValue = OoxmlXmlSecurity.StripInvalidXmlChars(text);
        return this;
    }
}

/// <summary>
/// Fluent builder for extended transition parameters (Office 2010 <c>p14:*</c> and Office 2013 <c>p15:prstTrans</c>).
/// </summary>
public sealed class SlideTransitionOptionsBuilder
{
    internal SlideTransitionSpeed SpeedValue { get; private set; } = SlideTransitionSpeed.Medium;
    internal int? AdvanceAfterMsValue { get; private set; }
    internal SlideTransitionDirection DirectionValue { get; private set; } = SlideTransitionDirection.Default;
    internal bool? AdvanceOnClickValue { get; private set; }
    internal int? WheelSpokesValue { get; private set; }
    internal int? DurationMsValue { get; private set; }
    internal string? PatternValue { get; private set; }
    internal bool? IsContentValue { get; private set; }
    internal bool? IsInvertedValue { get; private set; }
    internal bool? HasBounceValue { get; private set; }
    internal bool? ThroughBlackValue { get; private set; }
    internal bool? InvertXValue { get; private set; }
    internal bool? InvertYValue { get; private set; }

    /// <summary>Sets the transition speed preset.</summary>
    public SlideTransitionOptionsBuilder Speed(SlideTransitionSpeed speed)
    {
        if (!Enum.IsDefined(speed)) throw new ArgumentOutOfRangeException(nameof(speed), speed, "Unsupported transition speed.");
        SpeedValue = speed;
        return this;
    }

    /// <summary>Sets automatic slide advance timing in milliseconds (<c>advTm</c>).</summary>
    public SlideTransitionOptionsBuilder AdvanceAfterMs(int ms)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ms);
        AdvanceAfterMsValue = ms;
        return this;
    }

    /// <summary>Sets the transition direction or orientation modifier.</summary>
    public SlideTransitionOptionsBuilder Direction(SlideTransitionDirection dir)
    {
        if (!Enum.IsDefined(dir)) throw new ArgumentOutOfRangeException(nameof(dir), dir, "Unsupported transition direction.");
        DirectionValue = dir;
        return this;
    }

    /// <summary>Configures whether mouse click advances the slide (<c>advClick</c>).</summary>
    public SlideTransitionOptionsBuilder AdvanceOnClick(bool enable = true) { AdvanceOnClickValue = enable; return this; }

    /// <summary>Sets spoke count (1..8) for <see cref="SlideTransitionKind.Wheel"/> or <see cref="SlideTransitionKind.WheelReverse"/>.</summary>
    public SlideTransitionOptionsBuilder WheelSpokes(int spokes)
    {
        if (spokes is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(spokes), spokes, "Wheel spokes must be between 1 and 8.");
        WheelSpokesValue = spokes;
        return this;
    }

    /// <summary>Sets Office 2010+ explicit transition duration in milliseconds (<c>p14:dur</c>).</summary>
    public SlideTransitionOptionsBuilder DurationMs(int ms)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ms);
        DurationMsValue = ms;
        return this;
    }

    /// <summary>Sets pattern modifier for <c>p14:glitter</c> (<c>diamond</c>/<c>hexagon</c>) or <c>p14:shred</c> (<c>strip</c>/<c>rectangle</c>).</summary>
    public SlideTransitionOptionsBuilder Pattern(string pattern)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        PatternValue = pattern.Trim();
        return this;
    }

    /// <summary>Sets <c>isContent</c> on <c>p14:prism</c> (content-only rotation).</summary>
    public SlideTransitionOptionsBuilder IsContent(bool enable = true) { IsContentValue = enable; return this; }

    /// <summary>Sets <c>isInverted</c> on <c>p14:prism</c>.</summary>
    public SlideTransitionOptionsBuilder IsInverted(bool enable = true) { IsInvertedValue = enable; return this; }

    /// <summary>Sets <c>hasBounce</c> on <c>p14:flythrough</c>.</summary>
    public SlideTransitionOptionsBuilder HasBounce(bool enable = true) { HasBounceValue = enable; return this; }

    /// <summary>Sets <c>thruBlk</c> on <c>p14:reveal</c>.</summary>
    public SlideTransitionOptionsBuilder ThroughBlack(bool enable = true) { ThroughBlackValue = enable; return this; }

    /// <summary>Sets <c>invX</c> horizontal inversion on Office 2013 <c>p15:prstTrans</c>.</summary>
    public SlideTransitionOptionsBuilder InvertX(bool enable = true) { InvertXValue = enable; return this; }

    /// <summary>Sets <c>invY</c> vertical inversion on Office 2013 <c>p15:prstTrans</c>.</summary>
    public SlideTransitionOptionsBuilder InvertY(bool enable = true) { InvertYValue = enable; return this; }
}
