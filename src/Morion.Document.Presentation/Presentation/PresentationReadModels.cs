using System;
using System.Collections.Generic;
using System.Linq;
using Morion.Document.Charts;

namespace Morion.Document.Presentation;

/// <summary>
/// Core file metadata extracted from <c>docProps/core.xml</c> of a PresentationML package.
/// </summary>
public sealed record PresentationReadMetadata(
    string? Title,
    string? Author,
    string? Subject,
    string? Description,
    string? Keywords,
    string? Category,
    DateTime? CreatedUtc,
    DateTime? ModifiedUtc);

/// <summary>
/// Slide master definition read from <c>ppt/slideMasters/slideMaster*.xml</c>.
/// </summary>
public sealed record PresentationReadMaster(
    string PartPath,
    string? ThemePartPath,
    IReadOnlyList<string> LayoutPartPaths,
    string? BackgroundColorHex,
    PresentationReadHeaderFooter? HeaderFooter = null);

/// <summary>
/// Slide layout definition read from <c>ppt/slideLayouts/slideLayout*.xml</c>.
/// </summary>
public sealed record PresentationReadLayout(
    string PartPath,
    string? MasterPartPath,
    string? Type,
    string? Name,
    PresentationReadHeaderFooter? HeaderFooter = null);

/// <summary>
/// Presentation section read from <c>p14:sectionLst</c> in <c>ppt/presentation.xml</c>.
/// </summary>
public sealed record PresentationReadSection(
    string? Id,
    string Name,
    IReadOnlyList<int> SlideNumbers);

/// <summary>
/// Custom slide show read from <c>p:custShowLst</c> in <c>ppt/presentation.xml</c>.
/// </summary>
public sealed record PresentationReadCustomShow(
    int Id,
    string Name,
    IReadOnlyList<int> SlideNumbers);

/// <summary>
/// Slide show settings read from <c>p:showPr</c> in <c>ppt/presProps.xml</c>.
/// </summary>
public sealed record PresentationReadShowProperties(
    PresentationShowType ShowType,
    bool LoopContinuously,
    bool ShowNarration,
    bool ShowAnimation,
    bool UseTimings,
    int? SlideRangeStart,
    int? SlideRangeEnd,
    int? CustomShowId,
    string? PenColorHex);

/// <summary>
/// Resolved slide background read across <c>slide -&gt; slideLayout -&gt; slideMaster</c>.
/// </summary>
public sealed record PresentationReadBackground(
    string Kind,
    string? ColorHex,
    string? GradientEndColorHex,
    double? GradientAngleDegrees,
    string? ImageRelId,
    string? ImagePartPath);

/// <summary>
/// Formatted text run (<c>a:r</c>) or dynamic field (<c>a:fld</c>) inside a DrawingML paragraph.
/// </summary>
public sealed record PresentationReadRun(
    string Text,
    bool IsField,
    string? FieldType,
    double? FontSizePt,
    bool Bold,
    bool Italic,
    bool Underline,
    bool Strikethrough,
    int? BaselinePermille,
    string? ColorHex,
    string? FontFamily,
    string? HyperlinkTarget,
    string? ClickAction,
    string? Tooltip,
    string? HighlightColorHex = null,
    string? Capitalization = null,
    double? CharacterSpacingPt = null,
    string? UnderlineLineColorHex = null,
    double? UnderlineLineWidthPt = null,
    string? UnderlineFillColorHex = null,
    bool DoubleStrikethrough = false,
    string? HoverAction = null,
    string? HoverHyperlinkTarget = null);

/// <summary>
/// Formatted DrawingML paragraph (<c>a:p</c>) with alignment, outline level, bullets/auto-numbering, and runs.
/// </summary>
public sealed record PresentationReadParagraph(
    string Alignment,
    int Level,
    bool IsRightToLeft,
    bool IsBullet,
    string? BulletChar,
    string? AutoNumberType,
    int? AutoNumberStartAt,
    double? SpaceBeforePt,
    double? SpaceAfterPt,
    double? LineSpacingMultiple,
    IReadOnlyList<PresentationReadRun> Runs,
    IReadOnlyList<PresentationReadTabStop>? TabStops = null)
{
    /// <summary>Gets the concatenated plain text of all runs and fields in this paragraph.</summary>
    public string Text => string.Concat(Runs.Select(static r => r.Text));
}

/// <summary>
/// Resolved shape (<c>p:sp</c>) with inherited transform bounds, geometry, fill/stroke, actions, and rich text.
/// </summary>
public sealed record PresentationReadShape(
    uint ShapeId,
    string Name,
    string? AltText,
    string? PlaceholderType,
    string? PlaceholderIndex,
    string? PresetGeometry,
    bool HasCustomGeometry,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    double RotationDegrees,
    bool FlipHorizontal,
    bool FlipVertical,
    string? FillKind,
    string? FillColorHex,
    string? GradientEndColorHex,
    double? GradientAngleDegrees,
    string? StrokeColorHex,
    double? StrokeWidthPt,
    string? StrokeDashStyle,
    string? ClickAction,
    string? ClickHyperlinkTarget,
    string? HoverAction,
    string? HoverHyperlinkTarget,
    string? Tooltip,
    string? VerticalTextDirection,
    string? AutoFitMode,
    IReadOnlyList<PresentationReadParagraph> Paragraphs,
    string? WordArtWarpPreset = null,
    bool Has3D = false,
    PresentationReadPatternFill? PatternFill = null,
    PresentationReadPictureTile? BlipFillTile = null,
    PresentationReadImageColorTransforms? BlipColorTransforms = null,
    PresentationReadLineDetails? LineDetails = null,
    PresentationReadEffects? Effects = null,
    PresentationReadLocks? Locks = null,
    PresentationReadTextBodyLayout? TextBodyLayout = null,
    PresentationReadShape3D? ThreeD = null)
{
    /// <summary>Gets the newline-joined plain text across all paragraphs in this shape.</summary>
    public string Text => string.Join("\n", Paragraphs.Select(static p => p.Text));
}

/// <summary>
/// Single cell inside a PresentationML table (<c>a:tc</c>), including merge span metadata and borders.
/// </summary>
public sealed record PresentationReadTableCell(
    int RowIndex,
    int ColumnIndex,
    int GridSpan,
    int RowSpan,
    bool IsHorizontalMergeContinuation,
    bool IsVerticalMergeContinuation,
    string? FillColorHex,
    string? VerticalAlignment,
    string? BorderLeftColorHex,
    string? BorderRightColorHex,
    string? BorderTopColorHex,
    string? BorderBottomColorHex,
    IReadOnlyList<PresentationReadParagraph> Paragraphs,
    string? BorderDiagonalDownColorHex = null,
    string? BorderDiagonalUpColorHex = null)
{
    /// <summary>Gets the newline-joined plain text of this table cell.</summary>
    public string Text => string.Join("\n", Paragraphs.Select(static p => p.Text));
}

/// <summary>
/// Native PresentationML table (<c>a:tbl</c>) read from a slide <c>p:graphicFrame</c>.
/// </summary>
public sealed record PresentationReadTable(
    uint ShapeId,
    string Name,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    string? TableStyleId,
    IReadOnlyList<double> ColumnWidthsInches,
    IReadOnlyList<double> RowHeightsInches,
    IReadOnlyList<IReadOnlyList<PresentationReadTableCell>> Rows,
    PresentationReadLocks? Locks = null,
    bool FirstRow = false,
    bool LastRow = false,
    bool FirstColumn = false,
    bool LastColumn = false,
    bool BandRow = false,
    bool BandColumn = false);

/// <summary>
/// Picture element (<c>p:pic</c>) read from a slide, including cropping (<c>a:srcRect</c>) and SVG/PNG relationships.
/// </summary>
public sealed record PresentationReadImage(
    uint ShapeId,
    string Name,
    string? AltText,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    double RotationDegrees,
    bool FlipHorizontal,
    bool FlipVertical,
    string? ImageRelId,
    string? ImagePartPath,
    string? SvgRelId,
    string? SvgPartPath,
    double? CropLeftPercent,
    double? CropTopPercent,
    double? CropRightPercent,
    double? CropBottomPercent,
    string? BorderColorHex,
    double? BorderWidthPt,
    PresentationReadPictureTile? Tile = null,
    PresentationReadImageColorTransforms? ColorTransforms = null,
    PresentationReadEffects? Effects = null,
    PresentationReadLocks? Locks = null,
    PresentationReadLineDetails? BorderLineDetails = null);

/// <summary>
/// Chart element (<c>c:chart</c>) read from a slide <c>p:graphicFrame</c>.
/// </summary>
public sealed record PresentationReadChart(
    uint ShapeId,
    string Name,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    string? ChartRelId,
    string? ChartPartPath,
    string? ChartTitle,
    string? ChartType,
    OoxmlChartReadData? ChartData = null,
    string? EmbeddedWorkbookPartPath = null,
    PresentationReadChartStyleParts? StyleParts = null);

/// <summary>
/// Connector element (<c>p:cxnSp</c>) with geometry preset, styling, arrowheads, and glued anchor references.
/// </summary>
public sealed record PresentationReadConnector(
    uint ShapeId,
    string Name,
    string PresetGeometry,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    bool FlipHorizontal,
    bool FlipVertical,
    string? ColorHex,
    double? WidthPt,
    string? DashStyle,
    string? HeadArrowType,
    string? TailArrowType,
    uint? StartConnectedShapeId,
    int? StartConnectionSiteIndex,
    uint? EndConnectedShapeId,
    int? EndConnectionSiteIndex,
    PresentationReadLineDetails? LineDetails = null);

/// <summary>
/// Nested shape group (<c>p:grpSp</c>) read from a slide with its resolved bounds and child elements.
/// </summary>
public sealed record PresentationReadGroup(
    uint ShapeId,
    string Name,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    double RotationDegrees,
    IReadOnlyList<PresentationReadShape> Shapes,
    IReadOnlyList<PresentationReadTable> Tables,
    IReadOnlyList<PresentationReadImage> Images,
    IReadOnlyList<PresentationReadChart> Charts,
    IReadOnlyList<PresentationReadConnector> Connectors,
    IReadOnlyList<PresentationReadGroup> ChildGroups,
    PresentationReadLocks? Locks = null);

/// <summary>
/// Slide transition summary read from <c>p:transition</c> (including Office 2010 <c>p14:*</c>, Office 2013 <c>p15:prstTrans</c>, and Office 2019+ <c>p159:morph</c>).
/// </summary>
public sealed record PresentationReadTransition(
    SlideTransitionKind Kind,
    string? RawEffectName,
    SlideTransitionSpeed Speed,
    string? Direction,
    bool AdvanceOnClick,
    int? AdvanceAfterMs,
    bool IsMorph,
    int? DurationMs = null,
    int? WheelSpokes = null,
    string? Pattern = null,
    string? ExtensionPrefix = null,
    bool? ThroughBlack = null,
    string? Orientation = null);

/// <summary>
/// Slide comment read from either legacy <c>p:cmLst</c> or modern Office 2021+ <c>p188:cmLst</c>.
/// </summary>
public sealed record PresentationReadComment(
    string Id,
    string Author,
    string? AuthorInitials,
    string Text,
    DateTime? CreatedUtc,
    double? XInches,
    double? YInches,
    bool IsModern,
    string? ParentCommentId,
    string? Status);

/// <summary>
/// Programmable name/value tag read from <c>UserDefinedTagsPart</c> (<c>p:tagLst</c>).
/// </summary>
public sealed record PresentationReadTag(string Name, string Value);

/// <summary>
/// Summary of an animation effect node read from <c>p:timing</c>.
/// </summary>
public sealed record PresentationReadAnimation(
    uint? TargetShapeId,
    string Category,
    string? PresetClass,
    int? PresetId,
    int? PresetSubtype,
    int? DurationMs,
    string? Trigger,
    string? MotionPath = null,
    uint? InteractiveTriggerShapeId = null,
    string? RepeatCount = null,
    bool AutoReverse = false);

/// <summary>
/// Audio or video media item read from <c>a:audioFile</c>, <c>a:videoFile</c>, or <c>p14:media</c>.
/// </summary>
public sealed record PresentationReadMedia(
    string Kind,
    string Name,
    string? RelId,
    string? MediaPartPath,
    double XInches,
    double YInches,
    double WInches,
    double HInches);

/// <summary>
/// Complete structured DOM representation of a single PresentationML slide.
/// </summary>
public sealed record PresentationReadSlide(
    int SlideNumber,
    uint SlideId,
    string PartPath,
    bool IsHidden,
    string? LayoutPartPath,
    string? MasterPartPath,
    PresentationReadBackground Background,
    IReadOnlyList<PresentationReadShape> Shapes,
    IReadOnlyList<PresentationReadTable> Tables,
    IReadOnlyList<PresentationReadImage> Images,
    IReadOnlyList<PresentationReadChart> Charts,
    IReadOnlyList<PresentationReadConnector> Connectors,
    IReadOnlyList<PresentationReadGroup> Groups,
    PresentationReadTransition? Transition,
    string? NotesText,
    IReadOnlyList<PresentationReadComment> Comments,
    IReadOnlyList<PresentationReadTag> Tags,
    IReadOnlyList<PresentationReadAnimation> Animations,
    IReadOnlyList<PresentationReadMedia> MediaItems,
    PresentationReadThemeOverride? ThemeOverride = null,
    IReadOnlyList<PresentationReadSmartArt>? SmartArtDiagrams = null,
    IReadOnlyList<PresentationReadExtendedChart>? ExtendedCharts = null,
    IReadOnlyList<PresentationReadOleObject>? OleObjects = null,
    PresentationReadSlideSyncData? SlideSyncData = null,
    IReadOnlyList<PresentationReadSmartTag>? SmartTags = null,
    IReadOnlyList<PresentationReadCustomData>? CustomDataParts = null,
    IReadOnlyList<PresentationReadEquation>? Equations = null)
{
    /// <summary>Gets all non-empty text extracted from shapes, groups, and tables on this slide.</summary>
    public string PlainText
    {
        get
        {
            var lines = new List<string>();
            CollectSlideText(Shapes, Tables, Groups, lines);
            return string.Join("\n", lines);
        }
    }

    private static void CollectSlideText(
        IReadOnlyList<PresentationReadShape> shapes,
        IReadOnlyList<PresentationReadTable> tables,
        IReadOnlyList<PresentationReadGroup> groups,
        List<string> lines)
    {
        foreach (PresentationReadShape sh in shapes)
        {
            string t = sh.Text.Trim();
            if (t.Length > 0) lines.Add(t);
        }

        foreach (PresentationReadTable tbl in tables)
        {
            foreach (IReadOnlyList<PresentationReadTableCell> row in tbl.Rows)
            {
                foreach (PresentationReadTableCell cell in row)
                {
                    if (cell.IsHorizontalMergeContinuation || cell.IsVerticalMergeContinuation) continue;
                    string t = cell.Text.Trim();
                    if (t.Length > 0) lines.Add(t);
                }
            }
        }

        foreach (PresentationReadGroup grp in groups)
        {
            CollectSlideText(grp.Shapes, grp.Tables, grp.ChildGroups, lines);
        }
    }
}

/// <summary>
/// Complete structured PresentationML DOM returned by <c>MorionDocument.ReadPresentation(byte[])</c>.
/// </summary>
public sealed record PresentationReadDocument(
    double SlideWidthInches,
    double SlideHeightInches,
    string? SlideSizeType,
    PresentationReadMetadata Metadata,
    IReadOnlyList<PresentationReadMaster> Masters,
    IReadOnlyList<PresentationReadLayout> Layouts,
    IReadOnlyList<PresentationReadSection> Sections,
    IReadOnlyList<PresentationReadCustomShow> CustomShows,
    PresentationReadShowProperties? ShowProperties,
    string? HandoutMasterPartPath,
    IReadOnlyList<PresentationReadTag> PresentationTags,
    IReadOnlyList<PresentationReadSlide> Slides,
    DocumentExtendedProperties? ExtendedProperties = null,
    IReadOnlyList<DocumentCustomProperty>? CustomProperties = null,
    IReadOnlyList<PresentationReadEmbeddedFont>? EmbeddedFonts = null,
    PresentationReadPhotoAlbum? PhotoAlbum = null,
    PresentationReadViewProperties? ViewProperties = null,
    PresentationReadModifyVerifier? ModifyVerifier = null,
    PresentationReadKinsoku? Kinsoku = null,
    PresentationReadFlags? PresentationFlags = null,
    byte[]? ThumbnailBytes = null,
    IReadOnlyList<PresentationReadSmartTag>? SmartTags = null,
    IReadOnlyList<PresentationReadCustomData>? CustomDataParts = null,
    PresentationReadNotesMaster? NotesMaster = null,
    PresentationReadHandoutMaster? HandoutMaster = null,
    IReadOnlyList<PresentationReadTableStyle>? TableStyles = null,
    PresentationReadThemeInfo? ThemeInfo = null,
    PresentationReadHeaderFooter? HeaderFooterConfig = null);
