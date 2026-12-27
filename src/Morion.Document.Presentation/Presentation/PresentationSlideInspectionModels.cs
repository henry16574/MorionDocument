using System;
using System.Collections.Generic;

namespace Morion.Document.Presentation;

/// <summary>
/// Bounding box and basic visual telemetry for a single element on a presentation slide.
/// </summary>
public sealed record SlideElementBoundsInfo(
    string Name,
    string Kind,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    string? TextPreview = null,
    double? MinFontSizePt = null);

/// <summary>
/// Structured per-slide inspection snapshot in true presentation order (<c>p:sldIdLst</c>).
/// </summary>
public sealed record PresentationSlideInfo(
    int SlideNumber,
    string SlidePartPath,
    string Title,
    int ShapeCount,
    int TableCount,
    int ChartCount,
    int ImageCount,
    int ConnectorCount,
    IReadOnlyList<string> TextLines,
    string? SpeakerNotes,
    IReadOnlyList<SlideElementBoundsInfo> ShapeBounds,
    bool IsHidden = false);

/// <summary>
/// Complete structured slide inventory for a PresentationML package (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, <c>.sldx</c>).
/// </summary>
public sealed record PresentationSlidesInspectionReport(
    double SlideWidthInches,
    double SlideHeightInches,
    int SlideCount,
    string? ThemeName,
    IReadOnlyList<PresentationSlideInfo> Slides);
