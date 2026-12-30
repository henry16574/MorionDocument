using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Presentation;

/// <summary>
/// Expanded catalog of commonly used ECMA-376 DrawingML preset shape geometries (<c>a:prstGeom/@prst</c>).
/// For any of the 187 ECMA-376 preset names not listed here, pass the exact preset name via
/// <see cref="SlideShapeBuilder.CustomPresetName(string)"/> or <see cref="PresentationSlideBuilder.AddShape(string, double, double, double, double, Action{SlideShapeBuilder}?)"/>.
/// </summary>
public enum DrawingShapePreset
{
    /// <summary>Rectangle (<c>rect</c>).</summary>
    Rectangle = 0,
    /// <summary>Rounded rectangle (<c>roundRect</c>).</summary>
    RoundedRectangle = 1,
    /// <summary>Ellipse / oval (<c>ellipse</c>).</summary>
    Ellipse = 2,
    /// <summary>Isosceles triangle (<c>triangle</c>).</summary>
    Triangle = 3,
    /// <summary>Right triangle (<c>rtTriangle</c>).</summary>
    RightTriangle = 4,
    /// <summary>Diamond (<c>diamond</c>).</summary>
    Diamond = 5,
    /// <summary>Parallelogram (<c>parallelogram</c>).</summary>
    Parallelogram = 6,
    /// <summary>Trapezoid (<c>trapezoid</c>).</summary>
    Trapezoid = 7,
    /// <summary>Pentagon (<c>pentagon</c>).</summary>
    Pentagon = 8,
    /// <summary>Hexagon (<c>hexagon</c>).</summary>
    Hexagon = 9,
    /// <summary>Heptagon (<c>heptagon</c>).</summary>
    Heptagon = 10,
    /// <summary>Octagon (<c>octagon</c>).</summary>
    Octagon = 11,
    /// <summary>Decagon (<c>decagon</c>).</summary>
    Decagon = 12,
    /// <summary>Dodecagon (<c>dodecagon</c>).</summary>
    Dodecagon = 13,
    /// <summary>4-point star (<c>star4</c>).</summary>
    Star4 = 14,
    /// <summary>5-point star (<c>star5</c>).</summary>
    Star5 = 15,
    /// <summary>6-point star (<c>star6</c>).</summary>
    Star6 = 16,
    /// <summary>8-point star (<c>star8</c>).</summary>
    Star8 = 17,
    /// <summary>12-point star (<c>star12</c>).</summary>
    Star12 = 18,
    /// <summary>Right block arrow (<c>rightArrow</c>).</summary>
    RightArrow = 19,
    /// <summary>Left block arrow (<c>leftArrow</c>).</summary>
    LeftArrow = 20,
    /// <summary>Up block arrow (<c>upArrow</c>).</summary>
    UpArrow = 21,
    /// <summary>Down block arrow (<c>downArrow</c>).</summary>
    DownArrow = 22,
    /// <summary>Left-right double arrow (<c>leftRightArrow</c>).</summary>
    LeftRightArrow = 23,
    /// <summary>Up-down double arrow (<c>upDownArrow</c>).</summary>
    UpDownArrow = 24,
    /// <summary>Chevron (<c>chevron</c>).</summary>
    Chevron = 25,
    /// <summary>Home plate / pentagon arrow (<c>homePlate</c>).</summary>
    HomePlate = 26,
    /// <summary>Curved right arrow (<c>curvedRightArrow</c>).</summary>
    CurvedRightArrow = 27,
    /// <summary>Plus / cross (<c>plus</c>).</summary>
    Plus = 28,
    /// <summary>Heart (<c>heart</c>).</summary>
    Heart = 29,
    /// <summary>Lightning bolt (<c>lightningBolt</c>).</summary>
    LightningBolt = 30,
    /// <summary>Cloud (<c>cloud</c>).</summary>
    Cloud = 31,
    /// <summary>Sun (<c>sun</c>).</summary>
    Sun = 32,
    /// <summary>Moon (<c>moon</c>).</summary>
    Moon = 33,
    /// <summary>Donut / ring (<c>donut</c>).</summary>
    Donut = 34,
    /// <summary>3D cube (<c>cube</c>).</summary>
    Cube = 35,
    /// <summary>Cylinder / can (<c>can</c>).</summary>
    Can = 36,
    /// <summary>Folded corner (<c>foldedCorner</c>).</summary>
    FoldedCorner = 37,
    /// <summary>Plaque (<c>plaque</c>).</summary>
    Plaque = 38,
    /// <summary>Snip single corner rectangle (<c>snip1Rect</c>).</summary>
    SnipSingleCornerRectangle = 39,
    /// <summary>Round single corner rectangle (<c>round1Rect</c>).</summary>
    RoundSingleCornerRectangle = 40,
    /// <summary>Flowchart process (<c>flowChartProcess</c>).</summary>
    FlowChartProcess = 41,
    /// <summary>Flowchart decision (<c>flowChartDecision</c>).</summary>
    FlowChartDecision = 42,
    /// <summary>Flowchart terminator (<c>flowChartTerminator</c>).</summary>
    FlowChartTerminator = 43,
    /// <summary>Flowchart document (<c>flowChartDocument</c>).</summary>
    FlowChartDocument = 44,
    /// <summary>Flowchart data / input-output (<c>flowChartInputOutput</c>).</summary>
    FlowChartInputOutput = 45,
    /// <summary>Flowchart magnetic disk / database (<c>flowChartMagneticDisk</c>).</summary>
    FlowChartDatabase = 46,
    /// <summary>Rectangular speech callout (<c>wedgeRectCallout</c>).</summary>
    WedgeRectCallout = 47,
    /// <summary>Rounded rectangular speech callout (<c>wedgeRoundRectCallout</c>).</summary>
    WedgeRoundRectCallout = 48,
    /// <summary>Oval speech callout (<c>wedgeEllipseCallout</c>).</summary>
    WedgeEllipseCallout = 49,
    /// <summary>Cloud thought callout (<c>cloudCallout</c>).</summary>
    CloudCallout = 50,
    /// <summary>Ribbon banner (<c>ribbon</c>).</summary>
    Ribbon = 51,
    /// <summary>Bracket pair (<c>bracketPair</c>).</summary>
    BracketPair = 52,
    /// <summary>Brace pair (<c>bracePair</c>).</summary>
    BracePair = 53,
    /// <summary>Gear with 6 teeth (<c>gear6</c>).</summary>
    Gear6 = 54,
    /// <summary>Funnel (<c>funnel</c>).</summary>
    Funnel = 55,
    /// <summary>Straight line (<c>line</c>).</summary>
    Line = 56
}

/// <summary>
/// Authoritative catalog of all 187 ECMA-376 <c>ST_ShapeType</c> preset geometry identifiers (<c>a:prstGeom/@prst</c>).
/// </summary>
public static class DrawingPresetGeometryCatalog
{
    private static readonly string[] AllPresetArray =
    [
        "line", "lineInv", "triangle", "rtTriangle", "rect", "diamond", "parallelogram", "trapezoid",
        "nonIsoscelesTrapezoid", "pentagon", "hexagon", "heptagon", "octagon", "decagon", "dodecagon",
        "star4", "star5", "star6", "star7", "star8", "star10", "star12", "star16", "star24", "star32",
        "roundRect", "round1Rect", "round2SameRect", "round2DiagRect", "snipRoundRect", "snip1Rect",
        "snip2SameRect", "snip2DiagRect", "plaque", "ellipse", "teardrop", "homePlate", "chevron",
        "pieWedge", "pie", "blockArc", "donut", "noSmoking", "rightArrow", "leftArrow", "upArrow",
        "downArrow", "stripedRightArrow", "notchedRightArrow", "bentUpArrow", "leftRightArrow",
        "upDownArrow", "leftUpArrow", "leftRightUpArrow", "quadArrow", "leftArrowCallout",
        "rightArrowCallout", "upArrowCallout", "downArrowCallout", "leftRightArrowCallout",
        "upDownArrowCallout", "quadArrowCallout", "bentArrow", "uturnArrow", "circularArrow",
        "leftCircularArrow", "leftRightCircularArrow", "curvedRightArrow", "curvedLeftArrow",
        "curvedUpArrow", "curvedDownArrow", "swooshArrow", "cube", "can", "lightningBolt", "heart",
        "sun", "moon", "smileyFace", "irregularSeal1", "irregularSeal2", "foldedCorner", "bevel",
        "frame", "halfFrame", "corner", "diagStripe", "chord", "arc", "leftBracket", "rightBracket",
        "leftBrace", "rightBrace", "bracketPair", "bracePair", "straightConnector1", "bentConnector2",
        "bentConnector3", "bentConnector4", "bentConnector5", "curvedConnector2", "curvedConnector3",
        "curvedConnector4", "curvedConnector5", "callout1", "callout2", "callout3", "accentCallout1",
        "accentCallout2", "accentCallout3", "borderCallout1", "borderCallout2", "borderCallout3",
        "accentBorderCallout1", "accentBorderCallout2", "accentBorderCallout3", "wedgeRectCallout",
        "wedgeRoundRectCallout", "wedgeEllipseCallout", "cloudCallout", "cloud", "ribbon", "ribbon2",
        "ellipseRibbon", "ellipseRibbon2", "leftRightRibbon", "verticalScroll", "horizontalScroll",
        "wave", "doubleWave", "plus", "flowChartProcess", "flowChartDecision", "flowChartInputOutput",
        "flowChartPredefinedProcess", "flowChartInternalStorage", "flowChartDocument",
        "flowChartMultidocument", "flowChartTerminator", "flowChartPreparation", "flowChartManualInput",
        "flowChartManualOperation", "flowChartConnector", "flowChartPunchedCard",
        "flowChartPunchedTape", "flowChartSummingJunction", "flowChartOr", "flowChartCollate",
        "flowChartSort", "flowChartExtract", "flowChartMerge", "flowChartOfflineStorage",
        "flowChartOnlineStorage", "flowChartMagneticTape", "flowChartMagneticDisk",
        "flowChartMagneticDrum", "flowChartDisplay", "flowChartDelay", "flowChartAlternateProcess",
        "flowChartOffpageConnector", "actionButtonBlank", "actionButtonHome", "actionButtonHelp",
        "actionButtonInformation", "actionButtonForwardNext", "actionButtonBackPrevious",
        "actionButtonEnd", "actionButtonBeginning", "actionButtonReturn", "actionButtonDocument",
        "actionButtonSound", "actionButtonMovie", "gear6", "gear9", "funnel", "mathPlus", "mathMinus",
        "mathMultiply", "mathDivide", "mathEqual", "mathNotEqual", "cornerTabs", "squareTabs",
        "plaqueTabs", "chartX", "chartStar", "chartPlus"
    ];

    private static readonly FrozenSet<string> ExactSet = AllPresetArray.ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenDictionary<string, string> CaseInsensitiveCanonical =
        BuildCanonicalMap();

    private static FrozenDictionary<string, string> BuildCanonicalMap()
    {
        var dict = new Dictionary<string, string>(AllPresetArray.Length, StringComparer.OrdinalIgnoreCase);
        foreach (string p in AllPresetArray)
        {
            dict[p] = p;
        }

        return dict.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Gets all 187 canonical ECMA-376 <c>ST_ShapeType</c> preset names.</summary>
    public static IReadOnlyList<string> AllPresets => AllPresetArray;

    /// <summary>Returns <see langword="true"/> when <paramref name="presetName"/> is one of the 187 valid ECMA-376 preset geometry names.</summary>
    public static bool IsValidPreset(string? presetName) =>
        !string.IsNullOrWhiteSpace(presetName) &&
        (ExactSet.Contains(presetName) || CaseInsensitiveCanonical.ContainsKey(presetName.Trim()));

    /// <summary>Normalizes a preset name to its exact ECMA-376 camelCase identifier or throws <see cref="ArgumentException"/>.</summary>
    public static string NormalizePreset(string presetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetName);
        string trimmed = presetName.Trim();
        if (ExactSet.Contains(trimmed))
        {
            return trimmed;
        }

        if (CaseInsensitiveCanonical.TryGetValue(trimmed, out string? canonical))
        {
            return canonical;
        }

        throw new ArgumentException($"'{presetName}' is not a valid ECMA-376 ST_ShapeType preset geometry name.", nameof(presetName));
    }

    /// <summary>Maps a <see cref="DrawingShapePreset"/> enum member to its ECMA-376 <c>prst</c> attribute string.</summary>
    public static string ToEcmaPresetName(DrawingShapePreset preset) => preset switch
    {
        DrawingShapePreset.Rectangle => "rect",
        DrawingShapePreset.RoundedRectangle => "roundRect",
        DrawingShapePreset.Ellipse => "ellipse",
        DrawingShapePreset.Triangle => "triangle",
        DrawingShapePreset.RightTriangle => "rtTriangle",
        DrawingShapePreset.Diamond => "diamond",
        DrawingShapePreset.Parallelogram => "parallelogram",
        DrawingShapePreset.Trapezoid => "trapezoid",
        DrawingShapePreset.Pentagon => "pentagon",
        DrawingShapePreset.Hexagon => "hexagon",
        DrawingShapePreset.Heptagon => "heptagon",
        DrawingShapePreset.Octagon => "octagon",
        DrawingShapePreset.Decagon => "decagon",
        DrawingShapePreset.Dodecagon => "dodecagon",
        DrawingShapePreset.Star4 => "star4",
        DrawingShapePreset.Star5 => "star5",
        DrawingShapePreset.Star6 => "star6",
        DrawingShapePreset.Star8 => "star8",
        DrawingShapePreset.Star12 => "star12",
        DrawingShapePreset.RightArrow => "rightArrow",
        DrawingShapePreset.LeftArrow => "leftArrow",
        DrawingShapePreset.UpArrow => "upArrow",
        DrawingShapePreset.DownArrow => "downArrow",
        DrawingShapePreset.LeftRightArrow => "leftRightArrow",
        DrawingShapePreset.UpDownArrow => "upDownArrow",
        DrawingShapePreset.Chevron => "chevron",
        DrawingShapePreset.HomePlate => "homePlate",
        DrawingShapePreset.CurvedRightArrow => "curvedRightArrow",
        DrawingShapePreset.Plus => "plus",
        DrawingShapePreset.Heart => "heart",
        DrawingShapePreset.LightningBolt => "lightningBolt",
        DrawingShapePreset.Cloud => "cloud",
        DrawingShapePreset.Sun => "sun",
        DrawingShapePreset.Moon => "moon",
        DrawingShapePreset.Donut => "donut",
        DrawingShapePreset.Cube => "cube",
        DrawingShapePreset.Can => "can",
        DrawingShapePreset.FoldedCorner => "foldedCorner",
        DrawingShapePreset.Plaque => "plaque",
        DrawingShapePreset.SnipSingleCornerRectangle => "snip1Rect",
        DrawingShapePreset.RoundSingleCornerRectangle => "round1Rect",
        DrawingShapePreset.FlowChartProcess => "flowChartProcess",
        DrawingShapePreset.FlowChartDecision => "flowChartDecision",
        DrawingShapePreset.FlowChartTerminator => "flowChartTerminator",
        DrawingShapePreset.FlowChartDocument => "flowChartDocument",
        DrawingShapePreset.FlowChartInputOutput => "flowChartInputOutput",
        DrawingShapePreset.FlowChartDatabase => "flowChartMagneticDisk",
        DrawingShapePreset.WedgeRectCallout => "wedgeRectCallout",
        DrawingShapePreset.WedgeRoundRectCallout => "wedgeRoundRectCallout",
        DrawingShapePreset.WedgeEllipseCallout => "wedgeEllipseCallout",
        DrawingShapePreset.CloudCallout => "cloudCallout",
        DrawingShapePreset.Ribbon => "ribbon",
        DrawingShapePreset.BracketPair => "bracketPair",
        DrawingShapePreset.BracePair => "bracePair",
        DrawingShapePreset.Gear6 => "gear6",
        DrawingShapePreset.Funnel => "funnel",
        DrawingShapePreset.Line => "line",
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unsupported DrawingShapePreset value.")
    };
}

/// <summary>DrawingML preset line dash styles (<c>a:prstDash/@val</c>).</summary>
public enum DrawingLineDashStyle
{
    /// <summary>Solid line (<c>solid</c>).</summary>
    Solid = 0,
    /// <summary>Dotted line (<c>dot</c>).</summary>
    Dot = 1,
    /// <summary>Dashed line (<c>dash</c>).</summary>
    Dash = 2,
    /// <summary>Long dashed line (<c>lgDash</c>).</summary>
    LargeDash = 3,
    /// <summary>Dash-dot line (<c>dashDot</c>).</summary>
    DashDot = 4,
    /// <summary>Long dash-dot line (<c>lgDashDot</c>).</summary>
    LargeDashDot = 5,
    /// <summary>Long dash-dot-dot line (<c>lgDashDotDot</c>).</summary>
    LargeDashDotDot = 6,
    /// <summary>System dash (<c>sysDash</c>).</summary>
    SystemDash = 7,
    /// <summary>System dot (<c>sysDot</c>).</summary>
    SystemDot = 8,
    /// <summary>System dash-dot (<c>sysDashDot</c>).</summary>
    SystemDashDot = 9,
    /// <summary>System dash-dot-dot (<c>sysDashDotDot</c>).</summary>
    SystemDashDotDot = 10
}

/// <summary>DrawingML line cap endings (<c>a:ln/@cap</c>).</summary>
public enum DrawingLineCapStyle
{
    /// <summary>Flat line cap (<c>flat</c>).</summary>
    Flat = 0,
    /// <summary>Round line cap (<c>rnd</c>).</summary>
    Round = 1,
    /// <summary>Square line cap (<c>sq</c>).</summary>
    Square = 2
}

/// <summary>DrawingML line join styles (<c>a:round</c>/<c>a:bevel</c>/<c>a:miter</c>).</summary>
public enum DrawingLineJoinStyle
{
    /// <summary>Round join (<c>a:round</c>).</summary>
    Round = 0,
    /// <summary>Bevel join (<c>a:bevel</c>).</summary>
    Bevel = 1,
    /// <summary>Miter join (<c>a:miter</c>).</summary>
    Miter = 2
}

/// <summary>DrawingML line arrowhead kinds (<c>a:headEnd/@type</c>, <c>a:tailEnd/@type</c>).</summary>
public enum DrawingArrowHeadKind
{
    /// <summary>No arrowhead (<c>none</c>).</summary>
    None = 0,
    /// <summary>Filled triangle arrowhead (<c>triangle</c>).</summary>
    Triangle = 1,
    /// <summary>Stealth arrowhead (<c>stealth</c>).</summary>
    Stealth = 2,
    /// <summary>Diamond arrowhead (<c>diamond</c>).</summary>
    Diamond = 3,
    /// <summary>Oval arrowhead (<c>oval</c>).</summary>
    Oval = 4,
    /// <summary>Open line arrow (<c>arrow</c>).</summary>
    Arrow = 5
}

/// <summary>DrawingML line arrowhead width or length sizing (<c>sm</c>/<c>med</c>/<c>lg</c>).</summary>
public enum DrawingArrowSize
{
    /// <summary>Small (<c>sm</c>).</summary>
    Small = 0,
    /// <summary>Medium (<c>med</c>).</summary>
    Medium = 1,
    /// <summary>Large (<c>lg</c>).</summary>
    Large = 2
}

/// <summary>Connector routing preset kinds for <c>p:cxnSp</c>.</summary>
public enum SlideConnectorPreset
{
    /// <summary>Straight connector (<c>straightConnector1</c>).</summary>
    Straight = 0,
    /// <summary>Elbow / bent connector (<c>bentConnector3</c>).</summary>
    Bent = 1,
    /// <summary>Curved connector (<c>curvedConnector3</c>).</summary>
    Curved = 2
}

/// <summary>DrawingML text body autofit mode (<c>a:normAutofit</c>, <c>a:spAutoFit</c>, <c>a:noAutofit</c>).</summary>
public enum SlideTextAutoFitMode
{
    /// <summary>Shrink text on overflow (<c>a:normAutofit</c>).</summary>
    Normal = 0,
    /// <summary>Resize shape to fit text (<c>a:spAutoFit</c>).</summary>
    Shape = 1,
    /// <summary>Do not autofit (<c>a:noAutofit</c>).</summary>
    None = 2
}

/// <summary>DrawingML vertical text flow options (<c>a:bodyPr/@vert</c>).</summary>
public enum SlideVerticalTextDirection
{
    /// <summary>Standard horizontal text (<c>horz</c>).</summary>
    Horizontal = 0,
    /// <summary>Vertical rotated 90 degrees (<c>vert</c>).</summary>
    Vertical = 1,
    /// <summary>Vertical rotated 270 degrees (<c>vert270</c>).</summary>
    Vertical270 = 2,
    /// <summary>East Asian vertical right-to-left columns (<c>eaVert</c>).</summary>
    EastAsianVertical = 3,
    /// <summary>Stacked WordArt vertical (<c>wordArtVert</c>).</summary>
    WordArtVertical = 4,
    /// <summary>Mongolian vertical left-to-right columns (<c>mongolianVert</c>).</summary>
    MongolianVertical = 5
}

/// <summary>Built-in slide show navigation actions (<c>ppaction://hlinkshowjump?jump=...</c>).</summary>
public enum SlideShowJumpAction
{
    /// <summary>Advance to the next slide (<c>nextslide</c>).</summary>
    NextSlide = 0,
    /// <summary>Return to the previous slide (<c>previousslide</c>).</summary>
    PreviousSlide = 1,
    /// <summary>Jump to the first slide (<c>firstslide</c>).</summary>
    FirstSlide = 2,
    /// <summary>Jump to the last slide (<c>lastslide</c>).</summary>
    LastSlide = 3,
    /// <summary>End the slide show (<c>endshow</c>).</summary>
    EndShow = 4
}

/// <summary>Optional transition direction/orientation modifiers for ECMA-376 slide transitions.</summary>
public enum SlideTransitionDirection
{
    /// <summary>Use the transition's default direction.</summary>
    Default = 0,
    /// <summary>Left (<c>l</c>).</summary>
    Left = 1,
    /// <summary>Right (<c>r</c>).</summary>
    Right = 2,
    /// <summary>Up (<c>u</c>).</summary>
    Up = 3,
    /// <summary>Down (<c>d</c>).</summary>
    Down = 4,
    /// <summary>Left-up corner (<c>lu</c>).</summary>
    LeftUp = 5,
    /// <summary>Right-up corner (<c>ru</c>).</summary>
    RightUp = 6,
    /// <summary>Left-down corner (<c>ld</c>).</summary>
    LeftDown = 7,
    /// <summary>Right-down corner (<c>rd</c>).</summary>
    RightDown = 8,
    /// <summary>Horizontal orientation (<c>horz</c>).</summary>
    Horizontal = 9,
    /// <summary>Vertical orientation (<c>vert</c>).</summary>
    Vertical = 10,
    /// <summary>Inward (<c>in</c>).</summary>
    In = 11,
    /// <summary>Outward (<c>out</c>).</summary>
    Out = 12
}

/// <summary>Presentation slide show display modes (<c>p:showPr</c>).</summary>
public enum PresentationShowType
{
    /// <summary>Full-screen presented by a speaker (<c>p:present</c>).</summary>
    Present = 0,
    /// <summary>Browsed by an individual in a window (<c>p:browse</c>).</summary>
    Browse = 1,
    /// <summary>Browsed at a full-screen kiosk (<c>p:kiosk</c>).</summary>
    Kiosk = 2
}

/// <summary>Animation category classification mapped to PresentationML <c>presetClass</c>.</summary>
public enum SlideAnimationCategory
{
    /// <summary>Entrance animation (<c>entr</c>).</summary>
    Entrance = 0,
    /// <summary>Emphasis animation (<c>emph</c>).</summary>
    Emphasis = 1,
    /// <summary>Exit animation (<c>exit</c>).</summary>
    Exit = 2
}

/// <summary>Built-in PresentationML slide animation effects emitted into <c>p:timing</c>.</summary>
public enum SlideAnimationEffect
{
    /// <summary>Instant appear entrance.</summary>
    Appear = 0,
    /// <summary>Fade-in entrance.</summary>
    Fade = 1,
    /// <summary>Fly-in entrance.</summary>
    FlyIn = 2,
    /// <summary>Wipe entrance.</summary>
    Wipe = 3,
    /// <summary>Zoom entrance.</summary>
    Zoom = 4,
    /// <summary>Pulse emphasis.</summary>
    Pulse = 5,
    /// <summary>Spin emphasis.</summary>
    Spin = 6,
    /// <summary>Grow/shrink emphasis.</summary>
    GrowShrink = 7,
    /// <summary>Instant disappear exit.</summary>
    Disappear = 8,
    /// <summary>Fade-out exit.</summary>
    FadeOut = 9,
    /// <summary>Fly-out exit.</summary>
    FlyOut = 10
}

/// <summary>Trigger mode for a slide animation node.</summary>
public enum SlideAnimationTrigger
{
    /// <summary>Start on mouse click (<c>clickEffect</c>).</summary>
    OnClick = 0,
    /// <summary>Start simultaneously with previous animation (<c>withEffect</c>).</summary>
    WithPrevious = 1,
    /// <summary>Start immediately after previous animation completes (<c>afterEffect</c>).</summary>
    AfterPrevious = 2
}

internal abstract record CustomGeometryCommand;
internal sealed record CustomMoveToCommand(long X, long Y) : CustomGeometryCommand;
internal sealed record CustomLineToCommand(long X, long Y) : CustomGeometryCommand;
internal sealed record CustomCubicBezierCommand(long X1, long Y1, long X2, long Y2, long X3, long Y3) : CustomGeometryCommand;
internal sealed record CustomQuadBezierCommand(long X1, long Y1, long X2, long Y2) : CustomGeometryCommand;
internal sealed record CustomArcToCommand(long WidthRadius, long HeightRadius, int StartAngle60k, int SwingAngle60k) : CustomGeometryCommand;
internal sealed record CustomCloseCommand : CustomGeometryCommand;

/// <summary>
/// Fluent builder for custom DrawingML vector paths (<c>a:custGeom</c>) inside a presentation shape.
/// Coordinates operate within the path's logical <see cref="WidthUnits"/> by <see cref="HeightUnits"/> space.
/// </summary>
public sealed class SlideCustomGeometryBuilder
{
    internal long WidthUnits { get; private set; } = 100000;
    internal long HeightUnits { get; private set; } = 100000;
    internal List<CustomGeometryCommand> Commands { get; } = new();

    /// <summary>Sets the logical coordinate width and height of the custom geometry path.</summary>
    public SlideCustomGeometryBuilder CoordinateSpace(long width, long height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        WidthUnits = width;
        HeightUnits = height;
        return this;
    }

    /// <summary>Moves the current path point to (<paramref name="x"/>, <paramref name="y"/>) (<c>a:moveTo</c>).</summary>
    public SlideCustomGeometryBuilder MoveTo(long x, long y) { Commands.Add(new CustomMoveToCommand(x, y)); return this; }

    /// <summary>Draws a straight line segment to (<paramref name="x"/>, <paramref name="y"/>) (<c>a:lnTo</c>).</summary>
    public SlideCustomGeometryBuilder LineTo(long x, long y) { Commands.Add(new CustomLineToCommand(x, y)); return this; }

    /// <summary>Draws a cubic Bezier curve (<c>a:cubicBezTo</c>).</summary>
    public SlideCustomGeometryBuilder CubicBezierTo(long x1, long y1, long x2, long y2, long x3, long y3)
    {
        Commands.Add(new CustomCubicBezierCommand(x1, y1, x2, y2, x3, y3));
        return this;
    }

    /// <summary>Draws a quadratic Bezier curve (<c>a:quadBezTo</c>).</summary>
    public SlideCustomGeometryBuilder QuadBezierTo(long x1, long y1, long x2, long y2)
    {
        Commands.Add(new CustomQuadBezierCommand(x1, y1, x2, y2));
        return this;
    }

    /// <summary>Draws an elliptical arc segment (<c>a:arcTo</c>) using degrees for start and sweep angles.</summary>
    public SlideCustomGeometryBuilder ArcTo(long widthRadius, long heightRadius, double startAngleDegrees, double swingAngleDegrees)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(widthRadius);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heightRadius);
        PresentationTypographyHelper.ThrowIfNotFinite(startAngleDegrees);
        PresentationTypographyHelper.ThrowIfNotFinite(swingAngleDegrees);
        int stAng = (int)Math.Round(startAngleDegrees * 60000.0);
        int swAng = (int)Math.Round(swingAngleDegrees * 60000.0);
        Commands.Add(new CustomArcToCommand(widthRadius, heightRadius, stAng, swAng));
        return this;
    }

    /// <summary>Closes the current subpath (<c>a:close</c>).</summary>
    public SlideCustomGeometryBuilder Close() { Commands.Add(new CustomCloseCommand()); return this; }
}

internal static class DrawingMlEnumMaps
{
    public static string ToDashString(DrawingLineDashStyle dash) => dash switch
    {
        DrawingLineDashStyle.Dot => "dot",
        DrawingLineDashStyle.Dash => "dash",
        DrawingLineDashStyle.LargeDash => "lgDash",
        DrawingLineDashStyle.DashDot => "dashDot",
        DrawingLineDashStyle.LargeDashDot => "lgDashDot",
        DrawingLineDashStyle.LargeDashDotDot => "lgDashDotDot",
        DrawingLineDashStyle.SystemDash => "sysDash",
        DrawingLineDashStyle.SystemDot => "sysDot",
        DrawingLineDashStyle.SystemDashDot => "sysDashDot",
        DrawingLineDashStyle.SystemDashDotDot => "sysDashDotDot",
        _ => "solid"
    };

    public static string ToCapString(DrawingLineCapStyle cap) => cap switch
    {
        DrawingLineCapStyle.Round => "rnd",
        DrawingLineCapStyle.Square => "sq",
        _ => "flat"
    };

    public static string ToArrowKindString(DrawingArrowHeadKind kind) => kind switch
    {
        DrawingArrowHeadKind.Triangle => "triangle",
        DrawingArrowHeadKind.Stealth => "stealth",
        DrawingArrowHeadKind.Diamond => "diamond",
        DrawingArrowHeadKind.Oval => "oval",
        DrawingArrowHeadKind.Arrow => "arrow",
        _ => "none"
    };

    public static string ToArrowSizeString(DrawingArrowSize size) => size switch
    {
        DrawingArrowSize.Small => "sm",
        DrawingArrowSize.Large => "lg",
        _ => "med"
    };

    public static string ToVerticalTextString(SlideVerticalTextDirection dir) => dir switch
    {
        SlideVerticalTextDirection.Vertical => "vert",
        SlideVerticalTextDirection.Vertical270 => "vert270",
        SlideVerticalTextDirection.EastAsianVertical => "eaVert",
        SlideVerticalTextDirection.WordArtVertical => "wordArtVert",
        SlideVerticalTextDirection.MongolianVertical => "mongolianVert",
        _ => "horz"
    };

    public static string ToShowJumpActionUri(SlideShowJumpAction action) => action switch
    {
        SlideShowJumpAction.NextSlide => "ppaction://hlinkshowjump?jump=nextslide",
        SlideShowJumpAction.PreviousSlide => "ppaction://hlinkshowjump?jump=previousslide",
        SlideShowJumpAction.FirstSlide => "ppaction://hlinkshowjump?jump=firstslide",
        SlideShowJumpAction.LastSlide => "ppaction://hlinkshowjump?jump=lastslide",
        SlideShowJumpAction.EndShow => "ppaction://hlinkshowjump?jump=endshow",
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unsupported slide show jump action.")
    };

    public static string CreateDeterministicGuid(string seed)
    {
        // Deterministic FNV-1a 128-bit hash formatted as uppercase braced ST_Guid without reflection/randomness.
        ulong h1 = 14695981039346656037UL;
        ulong h2 = 1099511628211UL ^ 0x9E3779B97F4A7C15UL;
        for (int i = 0; i < seed.Length; i++)
        {
            char c = seed[i];
            h1 ^= c;
            h1 *= 1099511628211UL;
            h2 ^= (ulong)c + ((ulong)i << 8);
            h2 *= 1099511628211UL;
        }

        Span<byte> bytes = stackalloc byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes[..8], h1);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], h2);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return "{" + new Guid(bytes).ToString("D").ToUpperInvariant() + "}";
    }
}
