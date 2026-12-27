using System;
using System.Collections.Generic;
using Morion.Document.Charts;

namespace Morion.Document.Presentation;

/// <summary>Photo album metadata read from <c>p:photoAlbum</c> in <c>ppt/presentation.xml</c>.</summary>
public sealed record PresentationReadPhotoAlbum(
    bool BlackWhite,
    bool ShowCaptions,
    PhotoAlbumLayout Layout,
    PhotoAlbumFrameShape Frame);

/// <summary>Presentation view properties read from <c>ppt/viewProps.xml</c> (<c>ViewPropertiesPart</c>).</summary>
public sealed record PresentationReadViewProperties(
    PresentationViewKind LastView,
    bool ShowComments,
    double? NormalRestoredLeftPercent,
    double? NormalRestoredTopPercent,
    PresentationSplitterBarState? NormalVerticalBarState,
    PresentationSplitterBarState? NormalHorizontalBarState,
    int? SlideZoomPercent,
    bool? SlideSnapToGrid,
    bool? SlideSnapToObjects,
    bool? SlideShowGuides,
    IReadOnlyList<PresentationViewGuide> SlideGuides,
    int? NotesZoomPercent,
    int? SorterZoomPercent,
    bool? SorterShowFormatting,
    long? GridSpacingCxEmu,
    long? GridSpacingCyEmu);

/// <summary>Write-reservation verifier read from <c>p:modifyVerifier</c> in <c>ppt/presentation.xml</c>.</summary>
public sealed record PresentationReadModifyVerifier(
    string AlgorithmName,
    string HashValue,
    string SaltValue,
    int SpinCount,
    string? CryptProviderType,
    int? CryptAlgorithmSid)
{
    /// <summary>Verifies a candidate write-protection password against this verifier in constant time.</summary>
    public bool VerifyPassword(string password) =>
        OoxmlProtectionCrypto.VerifyPasswordHash(password, HashValue, SaltValue, SpinCount, AlgorithmName);
}

/// <summary>East Asian kinsoku line-breaking settings read from <c>p:kinsoku</c>.</summary>
public sealed record PresentationReadKinsoku(
    string? Language,
    string? InvalidStartChars,
    string? InvalidEndChars);

/// <summary>Presentation-level flags read from attributes on <c>p:presentation</c>.</summary>
public sealed record PresentationReadFlags(
    int FirstSlideNumber,
    bool ShowSpecialPlaceholdersOnTitleSlide,
    bool RightToLeft,
    bool StrictFirstAndLastChars,
    bool SaveSubsetFonts,
    bool AutoCompressPictures,
    bool EmbedTrueTypeFonts,
    bool RemovePersonalInfoOnSave);

/// <summary>Smart tag entry read from <c>p:custDataLst</c>/<c>p:custData</c> (or legacy <c>p:smartTags</c>).</summary>
public sealed record PresentationReadSmartTag(
    string Name,
    string Value,
    string? NamespaceUri,
    string? PartPath);

/// <summary>Raw custom XML data part referenced by <c>p:custDataLst/p:custData</c>.</summary>
public sealed record PresentationReadCustomData(
    string PartPath,
    string XmlContent);

/// <summary>Slide synchronization metadata read from <c>SlideSyncDataPart</c> (<c>p:sldSyncPr</c>).</summary>
public sealed record PresentationReadSlideSyncData(
    string PartPath,
    string ServerSlideId,
    DateTime? ServerSlideModifiedTimeUtc,
    DateTime? ClientInsertedTimeUtc);

/// <summary>Header/footer/slide-number/date-time visibility flags read from <c>p:hf</c>.</summary>
public sealed record PresentationReadHeaderFooter(
    bool ShowHeader,
    bool ShowFooter,
    bool ShowSlideNumber,
    bool ShowDateTime);

/// <summary>Notes master metadata read from <c>ppt/notesMasters/notesMaster1.xml</c>.</summary>
public sealed record PresentationReadNotesMaster(
    string PartPath,
    string? ThemePartPath,
    PresentationReadHeaderFooter? HeaderFooter);

/// <summary>Handout master metadata read from <c>ppt/handoutMasters/handoutMaster1.xml</c>.</summary>
public sealed record PresentationReadHandoutMaster(
    string PartPath,
    string? ThemePartPath,
    PresentationReadHeaderFooter? HeaderFooter,
    string? HeaderText,
    string? FooterText);

/// <summary>Table style entry read from <c>ppt/tableStyles.xml</c> (<c>a:tblStyleLst</c>).</summary>
public sealed record PresentationReadTableStyle(
    string StyleId,
    string StyleName,
    bool IsDefault);

/// <summary>Primary theme summary read from <c>ppt/theme/theme1.xml</c>, including <c>a:objectDefaults</c> and <c>a:extraClrSchemeLst</c>.</summary>
public sealed record PresentationReadThemeInfo(
    string PartPath,
    string? Name,
    bool HasObjectDefaults,
    bool HasShapeDefault,
    bool HasLineDefault,
    bool HasTextDefault,
    IReadOnlyList<string> ExtraColorSchemeNames);

/// <summary>Native PowerPoint OMML math equation (<c>a14:m</c>/<c>m:oMath</c>) read from a slide shape.</summary>
public sealed record PresentationReadEquation(
    uint ShapeId,
    string ShapeName,
    string? Latex,
    string LinearText,
    double XInches,
    double YInches,
    double WInches,
    double HInches);

/// <summary>DrawingML element lock flags read from <c>a:spLocks</c>, <c>a:picLocks</c>, <c>a:grpSpLocks</c>, or <c>a:graphicFrameLocks</c>.</summary>
public sealed record PresentationReadLocks(
    bool NoGroup,
    bool NoUngroup,
    bool NoSelect,
    bool NoRotate,
    bool NoChangeAspect,
    bool NoMove,
    bool NoResize,
    bool NoEditPoints,
    bool NoAdjustHandles,
    bool NoChangeArrowheads,
    bool NoChangeShapeType,
    bool NoTextEdit,
    bool NoCrop,
    bool NoDrilldown);

/// <summary>DrawingML image color transforms read from <c>a:blip</c>.</summary>
public sealed record PresentationReadImageColorTransforms(
    double? BiLevelThresholdPercent,
    bool Grayscale,
    double? BrightnessPercent,
    double? ContrastPercent,
    string? DuotoneColor1Hex,
    string? DuotoneColor2Hex,
    string? ColorChangeFromHex,
    string? ColorChangeToHex,
    bool? ColorChangeUseAlpha);

/// <summary>DrawingML picture tiling read from <c>a:tile</c>.</summary>
public sealed record PresentationReadPictureTile(
    long OffsetXEmu,
    long OffsetYEmu,
    double ScaleXPercent,
    double ScaleYPercent,
    string? Flip,
    string? Alignment);

/// <summary>DrawingML shape or picture visual effects read from <c>a:effectLst</c>.</summary>
public sealed record PresentationReadEffects(
    double? BlurRadiusPt,
    string? GlowColorHex,
    double? GlowRadiusPt,
    double? OuterShadowBlurPt,
    double? OuterShadowDistancePt,
    double? InnerShadowBlurPt,
    double? InnerShadowDistancePt,
    string? InnerShadowColorHex,
    string? PresetShadowName,
    string? PresetShadowColorHex,
    bool HasReflection,
    double? ReflectionBlurPt,
    double? SoftEdgePt);

/// <summary>DrawingML text body layout properties read from <c>a:bodyPr</c>.</summary>
public sealed record PresentationReadTextBodyLayout(
    int? ColumnCount,
    double? ColumnSpacingInches,
    double? TextRotationDegrees,
    bool? FromWordArt,
    bool? Upright);

/// <summary>DrawingML paragraph tab stop read from <c>a:tabLst/a:tab</c>.</summary>
public sealed record PresentationReadTabStop(
    double PositionInches,
    string Alignment);

/// <summary>Detailed DrawingML line properties read from <c>a:ln</c>.</summary>
public sealed record PresentationReadLineDetails(
    string? CompoundKind,
    string? CapStyle,
    string? JoinStyle,
    IReadOnlyList<DrawingCustomDashStop> CustomDashStops,
    string? HeadArrowType,
    string? TailArrowType);

/// <summary>DrawingML pattern fill details read from <c>a:pattFill</c>.</summary>
public sealed record PresentationReadPatternFill(
    string PresetPattern,
    string? ForegroundHex,
    string? BackgroundHex);

/// <summary>DrawingML 3D shape properties read from <c>a:scene3d</c> and <c>a:sp3d</c>.</summary>
public sealed record PresentationReadShape3D(
    string? CameraPreset,
    string? LightRigPreset,
    string? LightDirection,
    string? MaterialPreset,
    double? ExtrusionHeightPt,
    string? ExtrusionColorHex,
    double? ContourWidthPt,
    string? ContourColorHex,
    string? TopBevelPreset,
    string? BottomBevelPreset);

/// <summary>Chart style, color style, and user-shape drawing companion parts linked from a chart part.</summary>
public sealed record PresentationReadChartStyleParts(
    string? StylePartPath,
    string? ColorStylePartPath,
    string? DrawingPartPath,
    IReadOnlyList<ChartUserShapeModel> UserShapes);
