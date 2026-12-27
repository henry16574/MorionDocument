using System.Collections.Generic;
using Morion.Document.Charts;
using Morion.Document.Diagrams;

namespace Morion.Document.Presentation;

/// <summary>
/// Per-slide theme override (<c>a:themeOverride</c>) read from a slide's <c>ThemeOverridePart</c>.
/// </summary>
public sealed record PresentationReadThemeOverride(
    string PartPath,
    IReadOnlyDictionary<string, string> ColorOverrides,
    string? MajorFont,
    string? MinorFont);

/// <summary>
/// SmartArt diagram (<c>dgm:*</c>) read from a slide's <c>p:graphicFrame</c>.
/// </summary>
public sealed record PresentationReadSmartArt(
    uint ShapeId,
    string Name,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    string? DataPartPath,
    string? DrawingPartPath,
    IReadOnlyList<SmartArtNode> Nodes,
    SmartArtReadDiagram? Diagram = null);

/// <summary>
/// Office 2016+ extended chart (<c>cx:chartSpace</c>: Waterfall, Treemap, Sunburst, Histogram, BoxWhisker, Funnel) read from a slide.
/// </summary>
public sealed record PresentationReadExtendedChart(
    uint ShapeId,
    string Name,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    string? ChartPartPath,
    ExtendedChartReadData? Data);

/// <summary>
/// Embedded OLE object (<c>p:oleObj</c> / <c>EmbeddedObjectPart</c>) read from a slide.
/// </summary>
public sealed record PresentationReadOleObject(
    uint ShapeId,
    string Name,
    string? ProgId,
    bool ShowAsIcon,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    string? ObjectPartPath);

/// <summary>
/// Embedded font definition (<c>p:embeddedFont</c> / <c>FontPart</c>) read from <c>ppt/presentation.xml</c>.
/// </summary>
public sealed record PresentationReadEmbeddedFont(
    string Typeface,
    string? RegularPartPath,
    string? BoldPartPath,
    string? ItalicPartPath,
    string? BoldItalicPartPath);
