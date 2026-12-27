using System;
using Morion.Document.Styling;

namespace Morion.Document.Presentation;

public sealed partial class PresentationBuilder
{
    /// <summary>
    /// Adds a semantic auto-laid-out slide from any <see cref="ISemanticSlideSpec"/> archetype
    /// without manual coordinate math.
    /// </summary>
    public PresentationBuilder AddSemanticSlide(ISemanticSlideSpec spec)
    {
        PresentationLayoutEngine.ApplySemanticSlide(this, spec);
        return this;
    }

    /// <summary>Adds a balanced hero cover slide with native gradient background and right-side highlight panel.</summary>
    public PresentationBuilder AddCoverSlide(CoverSlideSpec spec) => AddSemanticSlide(spec);

    /// <summary>Adds a full-bleed section divider slide.</summary>
    public PresentationBuilder AddSectionSlide(SectionSlideSpec spec) => AddSemanticSlide(spec);

    /// <summary>Adds a structured bullet-list slide with optional right-hand callout panel.</summary>
    public PresentationBuilder AddBulletsSlide(BulletsSlideSpec spec) => AddSemanticSlide(spec);

    /// <summary>Adds a two-column split comparison or visual+notes slide.</summary>
    public PresentationBuilder AddTwoColumnSlide(TwoColumnSlideSpec spec) => AddSemanticSlide(spec);

    /// <summary>Adds a 2-to-6 card bento grid slide with automatic row/column arrangement.</summary>
    public PresentationBuilder AddBentoCardsSlide(BentoCardsSlideSpec spec) => AddSemanticSlide(spec);

    /// <summary>Adds a KPI big-number callout slide with optional bottom takeaway band.</summary>
    public PresentationBuilder AddKpiSlide(KpiSlideSpec spec) => AddSemanticSlide(spec);

    /// <summary>Adds a horizontal process/timeline slide with native <c>p:cxnSp</c> arrow connectors and lower summary band.</summary>
    public PresentationBuilder AddTimelineSlide(TimelineSlideSpec spec) => AddSemanticSlide(spec);

    /// <summary>Adds a comparison table slide with column width weights, optional highlight column, and takeaway banner.</summary>
    public PresentationBuilder AddComparisonTableSlide(ComparisonTableSlideSpec spec) => AddSemanticSlide(spec);

    /// <summary>Adds a native DrawingML chart slide paired with a structured takeaway sidebar.</summary>
    public PresentationBuilder AddChartSidebarSlide(ChartSidebarSlideSpec spec) => AddSemanticSlide(spec);

    /// <summary>
    /// Adds a clean blank slide linked to one of the 5 built-in master layouts
    /// (1=Blank, 2=Title Slide, 3=Title and Content, 4=Two Content, 5=Section Header).
    /// </summary>
    public PresentationBuilder AddBlankSlide(int layoutIndex1Based = 1)
    {
        int clamped = Math.Clamp(layoutIndex1Based, 1, PresentationSupportXmlWriter.StandardLayoutCatalog.Count);
        var slide = new PresentationSlideBuilder
        {
            AppliedTheme = AppliedTheme,
            LayoutIndex1Based = clamped
        };
        ApplyThemeSlideDefaults(slide);
        Slides.Add(slide);
        return this;
    }

    /// <summary>
    /// Creates a ready-to-use blank presentation template (<c>.potx</c> or <c>.pptx</c>) equipped with all
    /// 5 standard slide layouts (Blank, Title Slide, Title and Content, Two Content, Section Header),
    /// full theme palette/fonts, <c>p:txStyles</c>, and metadata.
    /// </summary>
    public static PresentationBuilder CreateBlankTemplate(
        string? themePresetOrPath = null,
        SlideSizePreset slideSize = SlideSizePreset.Widescreen16x9,
        string? title = null,
        string? author = null,
        bool includeStarterTitleSlide = false)
    {
        var pres = new PresentationBuilder()
            .WithSlideSize(slideSize)
            .WithMetadata(m =>
            {
                if (!string.IsNullOrWhiteSpace(title)) m.Title(title!);
                if (!string.IsNullOrWhiteSpace(author)) m.Author(author!);
            });

        if (!string.IsNullOrWhiteSpace(themePresetOrPath))
        {
            pres.WithTheme(themePresetOrPath!);
        }
        else
        {
            pres.WithTheme(OoxmlThemePresets.FluentLight);
        }

        if (includeStarterTitleSlide)
        {
            pres.AddBlankSlide(layoutIndex1Based: 2); // Title Slide layout
        }
        else
        {
            pres.AddBlankSlide(layoutIndex1Based: 1); // Clean Blank slide with full 5-layout master
        }

        return pres;
    }
}
