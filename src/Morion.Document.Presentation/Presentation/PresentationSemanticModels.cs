using System;
using System.Collections.Generic;
using Morion.Document.Charts;
using Morion.Document.Media;

namespace Morion.Document.Presentation;

/// <summary>
/// Semantic accent color roles resolved cleanly against the active <see cref="Styling.OoxmlTheme"/>.
/// </summary>
public enum SlideAccentTone
{
    /// <summary>Represents the primary member.</summary>
    Primary = 0,
    /// <summary>Represents the accent member.</summary>
    Accent = 1,
    /// <summary>Represents the success member.</summary>
    Success = 2,
    /// <summary>Represents the warning member.</summary>
    Warning = 3,
    /// <summary>Represents the danger member.</summary>
    Danger = 4,
    /// <summary>Represents the neutral member.</summary>
    Neutral = 5
}

/// <summary>
/// Built-in high-level semantic slide archetypes rendered by <see cref="PresentationLayoutEngine"/>
/// without manual inch/EMU coordinate math.
/// </summary>
public enum SlideLayoutArchetype
{
    /// <summary>Represents the cover member.</summary>
    Cover = 0,
    /// <summary>Represents the section member.</summary>
    Section = 1,
    /// <summary>Represents the bullets member.</summary>
    Bullets = 2,
    /// <summary>Represents the two column member.</summary>
    TwoColumn = 3,
    /// <summary>Represents the bento cards member.</summary>
    BentoCards = 4,
    /// <summary>Represents the kpi callout member.</summary>
    KpiCallout = 5,
    /// <summary>Represents the timeline member.</summary>
    Timeline = 6,
    /// <summary>Represents the comparison table member.</summary>
    ComparisonTable = 7,
    /// <summary>Represents the chart sidebar member.</summary>
    ChartSidebar = 8,
    /// <summary>Represents the blank member.</summary>
    Blank = 9
}

/// <summary>
/// Common contract implemented by all 9 semantic slide specifications.
/// </summary>
public interface ISemanticSlideSpec
{
    /// <summary>Gets or sets the archetype.</summary>
    SlideLayoutArchetype Archetype { get; }
    /// <summary>Gets or sets the footer.</summary>
    string? Footer { get; }
    /// <summary>Gets or sets the show slide number.</summary>
    bool? ShowSlideNumber { get; }
    /// <summary>Gets or sets the speaker notes.</summary>
    string? SpeakerNotes { get; }
    /// <summary>Gets or sets the transition kind.</summary>
    SlideTransitionKind? TransitionKind { get; }
    /// <summary>Gets or sets the transition speed.</summary>
    SlideTransitionSpeed TransitionSpeed { get; }
}

/// <summary>
/// Highlight metric or feature entry rendered in the right-side hero card of a <see cref="CoverSlideSpec"/>.
/// </summary>
public sealed record CoverHighlightItem(
    string Label,
    string Value,
    string? Detail = null);

/// <summary>
/// Semantic specification for a balanced hero cover slide with native gradient background and right-side highlight panel.
/// </summary>
public sealed record CoverSlideSpec : ISemanticSlideSpec
{
    /// <summary>Gets or sets the archetype.</summary>
    public SlideLayoutArchetype Archetype => SlideLayoutArchetype.Cover;
    /// <summary>Gets or sets the title.</summary>
    public required string Title { get; init; }
    /// <summary>Gets or sets the subtitle.</summary>
    public string? Subtitle { get; init; }
    /// <summary>Gets or sets the eyebrow.</summary>
    public string? Eyebrow { get; init; }
    /// <summary>Gets or sets the meta text.</summary>
    public string? MetaText { get; init; }
    /// <summary>Gets or sets the highlights.</summary>
    public IReadOnlyList<CoverHighlightItem>? Highlights { get; init; }
    /// <summary>Gets or sets the background start hex.</summary>
    public string? BackgroundStartHex { get; init; }
    /// <summary>Gets or sets the background end hex.</summary>
    public string? BackgroundEndHex { get; init; }
    /// <summary>Gets or sets an optional hero image file path rendered in the cover panel.</summary>
    public string? ImagePath { get; init; }
    /// <summary>Gets or sets optional raw hero image bytes rendered in the cover panel.</summary>
    public byte[]? ImageBytes { get; init; }
    /// <summary>Gets or sets optional blending/masking effects applied to the cover image.</summary>
    public DocumentImageEffectOptions? ImageEffects { get; init; }
    /// <summary>Gets or sets the footer.</summary>
    public string? Footer { get; init; }
    /// <summary>Gets or sets the show slide number.</summary>
    public bool? ShowSlideNumber { get; init; }
    /// <summary>Gets or sets the speaker notes.</summary>
    public string? SpeakerNotes { get; init; }
    /// <summary>Gets or sets the transition kind.</summary>
    public SlideTransitionKind? TransitionKind { get; init; }
    /// <summary>Gets or sets the transition speed.</summary>
    public SlideTransitionSpeed TransitionSpeed { get; init; } = SlideTransitionSpeed.Medium;
}

/// <summary>
/// Semantic specification for a section divider slide.
/// </summary>
public sealed record SectionSlideSpec : ISemanticSlideSpec
{
    /// <summary>Gets or sets the archetype.</summary>
    public SlideLayoutArchetype Archetype => SlideLayoutArchetype.Section;
    /// <summary>Gets or sets the title.</summary>
    public required string Title { get; init; }
    /// <summary>Gets or sets the subtitle.</summary>
    public string? Subtitle { get; init; }
    /// <summary>Gets or sets the section label.</summary>
    public string? SectionLabel { get; init; }
    /// <summary>Gets or sets an optional decorative image file path rendered on the section slide.</summary>
    public string? ImagePath { get; init; }
    /// <summary>Gets or sets optional raw decorative image bytes rendered on the section slide.</summary>
    public byte[]? ImageBytes { get; init; }
    /// <summary>Gets or sets optional blending/masking effects applied to the section image.</summary>
    public DocumentImageEffectOptions? ImageEffects { get; init; }
    /// <summary>Gets or sets the footer.</summary>
    public string? Footer { get; init; }
    /// <summary>Gets or sets the show slide number.</summary>
    public bool? ShowSlideNumber { get; init; }
    /// <summary>Gets or sets the speaker notes.</summary>
    public string? SpeakerNotes { get; init; }
    /// <summary>Gets or sets the transition kind.</summary>
    public SlideTransitionKind? TransitionKind { get; init; }
    /// <summary>Gets or sets the transition speed.</summary>
    public SlideTransitionSpeed TransitionSpeed { get; init; } = SlideTransitionSpeed.Medium;
}

/// <summary>
/// Semantic specification for a bullet-list slide with optional right-hand callout panel.
/// </summary>
public sealed record BulletsSlideSpec : ISemanticSlideSpec
{
    /// <summary>Gets or sets the archetype.</summary>
    public SlideLayoutArchetype Archetype => SlideLayoutArchetype.Bullets;
    /// <summary>Gets or sets the title.</summary>
    public required string Title { get; init; }
    /// <summary>Gets or sets the lead.</summary>
    public string? Lead { get; init; }
    /// <summary>Gets or sets the items.</summary>
    public IReadOnlyList<string> Items { get; init; } = [];
    /// <summary>Gets or sets the callout title.</summary>
    public string? CalloutTitle { get; init; }
    /// <summary>Gets or sets the callout body.</summary>
    public string? CalloutBody { get; init; }
    /// <summary>Gets or sets the callout badge.</summary>
    public string? CalloutBadge { get; init; }
    /// <summary>Gets or sets the callout tone.</summary>
    public SlideAccentTone CalloutTone { get; init; } = SlideAccentTone.Accent;
    /// <summary>Gets or sets an optional side image file path rendered alongside the bullet list.</summary>
    public string? ImagePath { get; init; }
    /// <summary>Gets or sets optional raw side image bytes rendered alongside the bullet list.</summary>
    public byte[]? ImageBytes { get; init; }
    /// <summary>Gets or sets optional blending/masking effects applied to the slide image.</summary>
    public DocumentImageEffectOptions? ImageEffects { get; init; }
    /// <summary>Gets or sets the footer.</summary>
    public string? Footer { get; init; }
    /// <summary>Gets or sets the show slide number.</summary>
    public bool? ShowSlideNumber { get; init; } = true;
    /// <summary>Gets or sets the speaker notes.</summary>
    public string? SpeakerNotes { get; init; }
    /// <summary>Gets or sets the transition kind.</summary>
    public SlideTransitionKind? TransitionKind { get; init; }
    /// <summary>Gets or sets the transition speed.</summary>
    public SlideTransitionSpeed TransitionSpeed { get; init; } = SlideTransitionSpeed.Medium;
}

/// <summary>
/// Content definition for one column of a <see cref="TwoColumnSlideSpec"/>.
/// </summary>
public sealed record TwoColumnBlock
{
    /// <summary>Gets or sets the heading.</summary>
    public required string Heading { get; init; }
    /// <summary>Gets or sets the body.</summary>
    public string? Body { get; init; }
    /// <summary>Gets or sets the bullets.</summary>
    public IReadOnlyList<string>? Bullets { get; init; }
    /// <summary>Gets or sets the badge.</summary>
    public string? Badge { get; init; }
    /// <summary>Gets or sets the accent tone.</summary>
    public SlideAccentTone AccentTone { get; init; } = SlideAccentTone.Primary;
    /// <summary>Gets or sets the accent hex.</summary>
    public string? AccentHex { get; init; }
    /// <summary>Gets or sets the image path.</summary>
    public string? ImagePath { get; init; }
    /// <summary>Gets or sets the image bytes.</summary>
    public byte[]? ImageBytes { get; init; }
    /// <summary>Gets or sets optional blending/masking effects applied to this column image.</summary>
    public DocumentImageEffectOptions? ImageEffects { get; init; }
}

/// <summary>
/// Semantic specification for a two-column split comparison or diagram+notes slide.
/// </summary>
public sealed record TwoColumnSlideSpec : ISemanticSlideSpec
{
    /// <summary>Gets or sets the archetype.</summary>
    public SlideLayoutArchetype Archetype => SlideLayoutArchetype.TwoColumn;
    /// <summary>Gets or sets the title.</summary>
    public required string Title { get; init; }
    /// <summary>Gets or sets the lead.</summary>
    public string? Lead { get; init; }
    /// <summary>Gets or sets the left.</summary>
    public required TwoColumnBlock Left { get; init; }
    /// <summary>Gets or sets the right.</summary>
    public required TwoColumnBlock Right { get; init; }
    /// <summary>Gets or sets the left ratio.</summary>
    public double LeftRatio { get; init; } = 0.5;
    /// <summary>Gets or sets the footer.</summary>
    public string? Footer { get; init; }
    /// <summary>Gets or sets the show slide number.</summary>
    public bool? ShowSlideNumber { get; init; } = true;
    /// <summary>Gets or sets the speaker notes.</summary>
    public string? SpeakerNotes { get; init; }
    /// <summary>Gets or sets the transition kind.</summary>
    public SlideTransitionKind? TransitionKind { get; init; }
    /// <summary>Gets or sets the transition speed.</summary>
    public SlideTransitionSpeed TransitionSpeed { get; init; } = SlideTransitionSpeed.Medium;
}

/// <summary>
/// Single card specification inside a <see cref="BentoCardsSlideSpec"/>.
/// </summary>
public sealed record BentoCardItem
{
    /// <summary>Gets or sets the title.</summary>
    public required string Title { get; init; }
    /// <summary>Gets or sets the body.</summary>
    public string? Body { get; init; }
    /// <summary>Gets or sets the bullets.</summary>
    public IReadOnlyList<string>? Bullets { get; init; }
    /// <summary>Gets or sets the badge.</summary>
    public string? Badge { get; init; }
    /// <summary>Gets or sets the accent tone.</summary>
    public SlideAccentTone AccentTone { get; init; } = SlideAccentTone.Primary;
    /// <summary>Gets or sets the accent hex.</summary>
    public string? AccentHex { get; init; }
    /// <summary>Gets or sets an optional card image file path.</summary>
    public string? ImagePath { get; init; }
    /// <summary>Gets or sets optional raw card image bytes.</summary>
    public byte[]? ImageBytes { get; init; }
    /// <summary>Gets or sets optional blending/masking effects applied to the card image.</summary>
    public DocumentImageEffectOptions? ImageEffects { get; init; }
}

/// <summary>
/// Semantic specification for a 2-to-6 card bento grid slide (auto-arranges 2–3 in a row, 4 in 2×2, 5–6 in 3×2).
/// </summary>
public sealed record BentoCardsSlideSpec : ISemanticSlideSpec
{
    /// <summary>Gets or sets the archetype.</summary>
    public SlideLayoutArchetype Archetype => SlideLayoutArchetype.BentoCards;
    /// <summary>Gets or sets the title.</summary>
    public required string Title { get; init; }
    /// <summary>Gets or sets the lead.</summary>
    public string? Lead { get; init; }
    /// <summary>Gets or sets the cards.</summary>
    public IReadOnlyList<BentoCardItem> Cards { get; init; } = [];
    /// <summary>Gets or sets the footer.</summary>
    public string? Footer { get; init; }
    /// <summary>Gets or sets the show slide number.</summary>
    public bool? ShowSlideNumber { get; init; } = true;
    /// <summary>Gets or sets the speaker notes.</summary>
    public string? SpeakerNotes { get; init; }
    /// <summary>Gets or sets the transition kind.</summary>
    public SlideTransitionKind? TransitionKind { get; init; }
    /// <summary>Gets or sets the transition speed.</summary>
    public SlideTransitionSpeed TransitionSpeed { get; init; } = SlideTransitionSpeed.Medium;
}

/// <summary>
/// Single big-number KPI tile inside a <see cref="KpiSlideSpec"/>.
/// </summary>
public sealed record KpiItem
{
    /// <summary>Gets or sets the value.</summary>
    public required string Value { get; init; }
    /// <summary>Gets or sets the label.</summary>
    public required string Label { get; init; }
    /// <summary>Gets or sets the delta badge.</summary>
    public string? DeltaBadge { get; init; }
    /// <summary>Gets or sets the description.</summary>
    public string? Description { get; init; }
    /// <summary>Gets or sets the tone.</summary>
    public SlideAccentTone Tone { get; init; } = SlideAccentTone.Primary;
    /// <summary>Gets or sets the accent hex.</summary>
    public string? AccentHex { get; init; }
}

/// <summary>
/// Semantic specification for a KPI big-number callout slide with optional bottom takeaway band.
/// </summary>
public sealed record KpiSlideSpec : ISemanticSlideSpec
{
    /// <summary>Gets or sets the archetype.</summary>
    public SlideLayoutArchetype Archetype => SlideLayoutArchetype.KpiCallout;
    /// <summary>Gets or sets the title.</summary>
    public required string Title { get; init; }
    /// <summary>Gets or sets the lead.</summary>
    public string? Lead { get; init; }
    /// <summary>Gets or sets the kpis.</summary>
    public IReadOnlyList<KpiItem> Kpis { get; init; } = [];
    /// <summary>Gets or sets the takeaway heading.</summary>
    public string? TakeawayHeading { get; init; }
    /// <summary>Gets or sets the takeaways.</summary>
    public IReadOnlyList<string>? Takeaways { get; init; }
    /// <summary>Gets or sets the footer.</summary>
    public string? Footer { get; init; }
    /// <summary>Gets or sets the show slide number.</summary>
    public bool? ShowSlideNumber { get; init; } = true;
    /// <summary>Gets or sets the speaker notes.</summary>
    public string? SpeakerNotes { get; init; }
    /// <summary>Gets or sets the transition kind.</summary>
    public SlideTransitionKind? TransitionKind { get; init; }
    /// <summary>Gets or sets the transition speed.</summary>
    public SlideTransitionSpeed TransitionSpeed { get; init; } = SlideTransitionSpeed.Medium;
}

/// <summary>
/// Single sequential step inside a <see cref="TimelineSlideSpec"/>.
/// </summary>
public sealed record TimelineStepItem
{
    /// <summary>Gets or sets the step label.</summary>
    public required string StepLabel { get; init; }
    /// <summary>Gets or sets the title.</summary>
    public required string Title { get; init; }
    /// <summary>Gets or sets the description.</summary>
    public required string Description { get; init; }
    /// <summary>Gets or sets the tone.</summary>
    public SlideAccentTone Tone { get; init; } = SlideAccentTone.Primary;
    /// <summary>Gets or sets the accent hex.</summary>
    public string? AccentHex { get; init; }
}

/// <summary>
/// Semantic specification for a horizontal process/timeline slide with native <c>p:cxnSp</c> arrow connectors
/// and a balanced lower summary band.
/// </summary>
public sealed record TimelineSlideSpec : ISemanticSlideSpec
{
    /// <summary>Gets or sets the archetype.</summary>
    public SlideLayoutArchetype Archetype => SlideLayoutArchetype.Timeline;
    /// <summary>Gets or sets the title.</summary>
    public required string Title { get; init; }
    /// <summary>Gets or sets the lead.</summary>
    public string? Lead { get; init; }
    /// <summary>Gets or sets the steps.</summary>
    public IReadOnlyList<TimelineStepItem> Steps { get; init; } = [];
    /// <summary>Gets or sets the summary heading.</summary>
    public string? SummaryHeading { get; init; }
    /// <summary>Gets or sets the summary items.</summary>
    public IReadOnlyList<string>? SummaryItems { get; init; }
    /// <summary>Gets or sets the footer.</summary>
    public string? Footer { get; init; }
    /// <summary>Gets or sets the show slide number.</summary>
    public bool? ShowSlideNumber { get; init; } = true;
    /// <summary>Gets or sets the speaker notes.</summary>
    public string? SpeakerNotes { get; init; }
    /// <summary>Gets or sets the transition kind.</summary>
    public SlideTransitionKind? TransitionKind { get; init; }
    /// <summary>Gets or sets the transition speed.</summary>
    public SlideTransitionSpeed TransitionSpeed { get; init; } = SlideTransitionSpeed.Medium;
}

/// <summary>
/// Semantic specification for a structured comparison table slide with column width weights and optional highlight column.
/// </summary>
public sealed record ComparisonTableSlideSpec : ISemanticSlideSpec
{
    /// <summary>Gets or sets the archetype.</summary>
    public SlideLayoutArchetype Archetype => SlideLayoutArchetype.ComparisonTable;
    /// <summary>Gets or sets the title.</summary>
    public required string Title { get; init; }
    /// <summary>Gets or sets the lead.</summary>
    public string? Lead { get; init; }
    /// <summary>Gets or sets the headers.</summary>
    public IReadOnlyList<string> Headers { get; init; } = [];
    /// <summary>Gets or sets the rows.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } = [];
    /// <summary>Gets or sets the column widths percent.</summary>
    public IReadOnlyList<double>? ColumnWidthsPercent { get; init; }
    /// <summary>Gets or sets the highlight column index.</summary>
    public int? HighlightColumnIndex { get; init; }
    /// <summary>Gets or sets the takeaway.</summary>
    public string? Takeaway { get; init; }
    /// <summary>Gets or sets the footer.</summary>
    public string? Footer { get; init; }
    /// <summary>Gets or sets the show slide number.</summary>
    public bool? ShowSlideNumber { get; init; } = true;
    /// <summary>Gets or sets the speaker notes.</summary>
    public string? SpeakerNotes { get; init; }
    /// <summary>Gets or sets the transition kind.</summary>
    public SlideTransitionKind? TransitionKind { get; init; }
    /// <summary>Gets or sets the transition speed.</summary>
    public SlideTransitionSpeed TransitionSpeed { get; init; } = SlideTransitionSpeed.Medium;
}

/// <summary>
/// Semantic specification for a native DrawingML chart paired with a structured takeaway sidebar.
/// </summary>
public sealed record ChartSidebarSlideSpec : ISemanticSlideSpec
{
    /// <summary>Gets or sets the archetype.</summary>
    public SlideLayoutArchetype Archetype => SlideLayoutArchetype.ChartSidebar;
    /// <summary>Gets or sets the title.</summary>
    public required string Title { get; init; }
    /// <summary>Gets or sets the lead.</summary>
    public string? Lead { get; init; }
    /// <summary>Gets or sets the configure chart.</summary>
    public required Action<ChartBuilder> ConfigureChart { get; init; }
    /// <summary>Gets or sets the badge text.</summary>
    public string? BadgeText { get; init; }
    /// <summary>Gets or sets the badge tone.</summary>
    public SlideAccentTone BadgeTone { get; init; } = SlideAccentTone.Success;
    /// <summary>Gets or sets the sidebar heading.</summary>
    public string? SidebarHeading { get; init; }
    /// <summary>Gets or sets the takeaways.</summary>
    public IReadOnlyList<string> Takeaways { get; init; } = [];
    /// <summary>Gets or sets the footer.</summary>
    public string? Footer { get; init; }
    /// <summary>Gets or sets the show slide number.</summary>
    public bool? ShowSlideNumber { get; init; } = true;
    /// <summary>Gets or sets the speaker notes.</summary>
    public string? SpeakerNotes { get; init; }
    /// <summary>Gets or sets the transition kind.</summary>
    public SlideTransitionKind? TransitionKind { get; init; }
    /// <summary>Gets or sets the transition speed.</summary>
    public SlideTransitionSpeed TransitionSpeed { get; init; } = SlideTransitionSpeed.Medium;
}

/// <summary>
/// Semantic specification for a clean blank slide linked to one of the 5 standard master layouts
/// (1=Blank, 2=Title Slide, 3=Title and Content, 4=Two Content, 5=Section Header).
/// </summary>
public sealed record BlankSlideSpec : ISemanticSlideSpec
{
    /// <summary>Gets or sets the archetype.</summary>
    public SlideLayoutArchetype Archetype => SlideLayoutArchetype.Blank;
    /// <summary>Gets or sets the layout index1 based.</summary>
    public int LayoutIndex1Based { get; init; } = 1;
    /// <summary>Gets or sets the background color hex.</summary>
    public string? BackgroundColorHex { get; init; }
    /// <summary>Gets or sets an optional image file path placed on the blank slide.</summary>
    public string? ImagePath { get; init; }
    /// <summary>Gets or sets optional raw image bytes placed on the blank slide.</summary>
    public byte[]? ImageBytes { get; init; }
    /// <summary>Gets or sets optional blending/masking effects applied to the blank slide image.</summary>
    public DocumentImageEffectOptions? ImageEffects { get; init; }
    /// <summary>Gets or sets optional left position in inches for the blank slide image.</summary>
    public double? ImageXInches { get; init; }
    /// <summary>Gets or sets optional top position in inches for the blank slide image.</summary>
    public double? ImageYInches { get; init; }
    /// <summary>Gets or sets optional maximum width in inches for the blank slide image.</summary>
    public double? ImageWidthInches { get; init; }
    /// <summary>Gets or sets optional maximum height in inches for the blank slide image.</summary>
    public double? ImageHeightInches { get; init; }
    /// <summary>Gets or sets the footer.</summary>
    public string? Footer { get; init; }
    /// <summary>Gets or sets the show slide number.</summary>
    public bool? ShowSlideNumber { get; init; } = false;
    /// <summary>Gets or sets the speaker notes.</summary>
    public string? SpeakerNotes { get; init; }
    /// <summary>Gets or sets the transition kind.</summary>
    public SlideTransitionKind? TransitionKind { get; init; }
    /// <summary>Gets or sets the transition speed.</summary>
    public SlideTransitionSpeed TransitionSpeed { get; init; } = SlideTransitionSpeed.Medium;
}
