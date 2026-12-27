using System;
using System.Collections.Generic;

namespace Morion.Document.Equations;

/// <summary>Semantic role of a leaf math token in a <see cref="MathNode"/> syntax tree.</summary>
public enum MathTokenKind
{
    /// <summary>Represents the identifier member.</summary>
    Identifier = 0,
    /// <summary>Represents the number member.</summary>
    Number = 1,
    /// <summary>Represents the operator member.</summary>
    Operator = 2,
    /// <summary>Represents the text member.</summary>
    Text = 3,
    /// <summary>Represents the function name member.</summary>
    FunctionName = 4
}

/// <summary>Fraction visual layout style (<c>&lt;m:f&gt;/&lt;m:fPr&gt;/&lt;m:type&gt;</c>).</summary>
public enum MathFractionKind
{
    /// <summary>Represents the bar member.</summary>
    Bar = 0,
    /// <summary>Represents the skewed member.</summary>
    Skewed = 1,
    /// <summary>Represents the linear member.</summary>
    Linear = 2,
    /// <summary>Represents the no bar member.</summary>
    NoBar = 3
}

/// <summary>Matrix / array delimiter layout style.</summary>
public enum MathMatrixKind
{
    /// <summary>Represents the plain member.</summary>
    Plain = 0,
    /// <summary>Represents the parenthesized member.</summary>
    Parenthesized = 1,
    /// <summary>Represents the bracketed member.</summary>
    Bracketed = 2,
    /// <summary>Represents the braced member.</summary>
    Braced = 3,
    /// <summary>Represents the barred member.</summary>
    Barred = 4,
    /// <summary>Represents the double barred member.</summary>
    DoubleBarred = 5,
    /// <summary>Represents the cases member.</summary>
    Cases = 6,
    /// <summary>Represents the aligned member.</summary>
    Aligned = 7
}

/// <summary>Over/under accent or bar decorator kind.</summary>
public enum MathAccentKind
{
    /// <summary>Represents the hat member.</summary>
    Hat = 0,
    /// <summary>Represents the bar member.</summary>
    Bar = 1,
    /// <summary>Represents the vec member.</summary>
    Vec = 2,
    /// <summary>Represents the dot member.</summary>
    Dot = 3,
    /// <summary>Represents the double dot member.</summary>
    DoubleDot = 4,
    /// <summary>Represents the tilde member.</summary>
    Tilde = 5,
    /// <summary>Represents the overline member.</summary>
    Overline = 6,
    /// <summary>Represents the underline member.</summary>
    Underline = 7,
    /// <summary>Represents the overbrace member.</summary>
    Overbrace = 8,
    /// <summary>Represents the underbrace member.</summary>
    Underbrace = 9
}

/// <summary>Explicit spacing width kind inside an equation.</summary>
public enum MathSpaceKind
{
    /// <summary>Represents the thin member.</summary>
    Thin = 0,
    /// <summary>Represents the medium member.</summary>
    Medium = 1,
    /// <summary>Represents the thick member.</summary>
    Thick = 2,
    /// <summary>Represents the quad member.</summary>
    Quad = 3,
    /// <summary>Represents the double quad member.</summary>
    DoubleQuad = 4
}

/// <summary>Display vs. inline equation presentation mode.</summary>
public enum MathDisplayMode
{
    /// <summary>Represents the display member.</summary>
    Display = 0,
    /// <summary>Represents the inline member.</summary>
    Inline = 1
}

/// <summary>Abstract base record for a parsed NativeAOT mathematical expression AST node.</summary>
public abstract record MathNode;

/// <summary>Horizontal concatenation of child math expressions.</summary>
public sealed record MathRowNode(IReadOnlyList<MathNode> Children) : MathNode
{
    /// <summary>Empty math row sentinel.</summary>
    public static MathRowNode Empty { get; } = new(Array.Empty<MathNode>());
}

/// <summary>Atomic identifier, number, operator, upright text, or function name token.</summary>
public sealed record MathTokenNode(string Text, MathTokenKind Kind) : MathNode
{
    /// <summary>Gets whether the token is styled bold (<c>\mathbf</c> / <c>\boldsymbol</c>).</summary>
    public bool IsBold { get; init; }

    /// <summary>Gets whether the token is explicitly styled italic (<c>\mathit</c>).</summary>
    public bool IsItalic { get; init; }
}

/// <summary>Fraction or binomial stack (<c>&lt;m:f&gt;</c>).</summary>
public sealed record MathFractionNode(
    MathNode Numerator,
    MathNode Denominator,
    MathFractionKind Kind = MathFractionKind.Bar) : MathNode;

/// <summary>Square root or nth-root radical (<c>&lt;m:rad&gt;</c>).</summary>
public sealed record MathRadicalNode(MathNode Radicand, MathNode? Degree = null) : MathNode;

/// <summary>Base expression with optional subscript and/or superscript (<c>&lt;m:sSub&gt;</c>/<c>&lt;m:sSup&gt;</c>/<c>&lt;m:sSubSup&gt;</c>).</summary>
public sealed record MathScriptNode(
    MathNode Base,
    MathNode? Subscript = null,
    MathNode? Superscript = null) : MathNode;

/// <summary>N-ary large operator (<c>∑ ∏ ∫ ∮ ⋃ ⋂ lim</c>) with optional lower/upper limits and operand body (<c>&lt;m:nary&gt;</c>).</summary>
public sealed record MathNaryNode(
    string OperatorSymbol,
    MathNode? LowerLimit,
    MathNode? UpperLimit,
    MathNode? Body,
    bool LimitsAboveBelow = true) : MathNode;

/// <summary>Auto-stretching delimiter group (<c>&lt;m:d&gt;</c>).</summary>
public sealed record MathDelimiterNode(
    string OpenSymbol,
    string CloseSymbol,
    IReadOnlyList<MathNode> Items,
    string? Separator = null) : MathNode;

/// <summary>Two-dimensional matrix, piecewise <c>cases</c>, or aligned equation block (<c>&lt;m:m&gt;</c>).</summary>
public sealed record MathMatrixNode(
    IReadOnlyList<IReadOnlyList<MathNode>> Rows,
    MathMatrixKind Kind = MathMatrixKind.Plain) : MathNode;

/// <summary>Accent or over/under bar decoration (<c>&lt;m:acc&gt;</c> / <c>&lt;m:bar&gt;</c>).</summary>
public sealed record MathAccentNode(MathNode Base, MathAccentKind Kind) : MathNode;

/// <summary>Explicit mathematical whitespace (<c>\,</c>, <c>\:</c>, <c>\;</c>, <c>\quad</c>, <c>\qquad</c>).</summary>
public sealed record MathSpaceNode(MathSpaceKind Kind) : MathNode;

/// <summary>
/// Interactive structural placeholder slot (<c>▯</c> / <c>\placeholder{}</c>) used by Word-style
/// box-by-box visual equation authoring before the user fills in content.
/// </summary>
public sealed record MathPlaceholderNode() : MathNode
{
    /// <summary>Shared singleton placeholder node instance.</summary>
    public static MathPlaceholderNode Instance { get; } = new();
}

/// <summary>High-level structural template kinds inserted by visual box-by-box equation toolbars.</summary>
public enum MathVisualStructureKind
{
    /// <summary>Represents the fraction member.</summary>
    Fraction,
    /// <summary>Represents the stacked fraction member.</summary>
    StackedFraction,
    /// <summary>Represents the skewed fraction member.</summary>
    SkewedFraction,
    /// <summary>Represents the superscript member.</summary>
    Superscript,
    /// <summary>Represents the subscript member.</summary>
    Subscript,
    /// <summary>Represents the sub superscript member.</summary>
    SubSuperscript,
    /// <summary>Represents the left sub superscript member.</summary>
    LeftSubSuperscript,
    /// <summary>Represents the square root member.</summary>
    SquareRoot,
    /// <summary>Represents the nth root member.</summary>
    NthRoot,
    /// <summary>Represents the integral member.</summary>
    Integral,
    /// <summary>Represents the definite integral member.</summary>
    DefiniteIntegral,
    /// <summary>Represents the double integral member.</summary>
    DoubleIntegral,
    /// <summary>Represents the contour integral member.</summary>
    ContourIntegral,
    /// <summary>Represents the summation member.</summary>
    Summation,
    /// <summary>Represents the product member.</summary>
    Product,
    /// <summary>Represents the union large member.</summary>
    UnionLarge,
    /// <summary>Represents the intersection large member.</summary>
    IntersectionLarge,
    /// <summary>Represents the limit member.</summary>
    Limit,
    /// <summary>Represents the parentheses member.</summary>
    Parentheses,
    /// <summary>Represents the square brackets member.</summary>
    SquareBrackets,
    /// <summary>Represents the curly braces member.</summary>
    CurlyBraces,
    /// <summary>Represents the absolute bars member.</summary>
    AbsoluteBars,
    /// <summary>Represents the floor brackets member.</summary>
    FloorBrackets,
    /// <summary>Represents the ceiling brackets member.</summary>
    CeilingBrackets,
    /// <summary>Represents the matrix2x2 member.</summary>
    Matrix2x2,
    /// <summary>Represents the matrix3x3 member.</summary>
    Matrix3x3,
    /// <summary>Represents the piecewise cases member.</summary>
    PiecewiseCases,
    /// <summary>Represents the hat accent member.</summary>
    HatAccent,
    /// <summary>Represents the vector accent member.</summary>
    VectorAccent,
    /// <summary>Represents the over bar accent member.</summary>
    OverBarAccent,
    /// <summary>Represents the tilde accent member.</summary>
    TildeAccent,
    /// <summary>Represents the dot accent member.</summary>
    DotAccent,
    /// <summary>Represents the function sin member.</summary>
    FunctionSin,
    /// <summary>Represents the function cos member.</summary>
    FunctionCos,
    /// <summary>Represents the function tan member.</summary>
    FunctionTan,
    /// <summary>Represents the function log member.</summary>
    FunctionLog,
    /// <summary>Represents the function ln member.</summary>
    FunctionLn,
    /// <summary>Represents the empty box member.</summary>
    EmptyBox
}

/// <summary>Formatting and layout options attached to an OOXML or PDF equation.</summary>
public sealed record MathEquationOptions(
    MathDisplayMode DisplayMode = MathDisplayMode.Display,
    TextAlignment Alignment = TextAlignment.Center,
    double FontSizePt = 14.0,
    string? ColorHex = null,
    string? BackgroundHex = null,
    string? EquationNumber = null);

/// <summary>Fluent builder for <see cref="MathEquationOptions"/>.</summary>
public sealed class MathEquationOptionsBuilder
{
    internal MathDisplayMode DisplayModeValue { get; private set; } = MathDisplayMode.Display;
    internal TextAlignment AlignmentValue { get; private set; } = TextAlignment.Center;
    internal double FontSizePtValue { get; private set; } = 14.0;
    internal string? ColorHexValue { get; private set; }
    internal string? BackgroundHexValue { get; private set; }
    internal string? EquationNumberValue { get; private set; }

    /// <summary>Performs the display mode operation.</summary>
    public MathEquationOptionsBuilder DisplayMode(MathDisplayMode mode) { DisplayModeValue = mode; return this; }
    /// <summary>Performs the align operation.</summary>
    public MathEquationOptionsBuilder Align(TextAlignment alignment) { AlignmentValue = alignment; return this; }
    /// <summary>Performs the font size operation.</summary>
    public MathEquationOptionsBuilder FontSize(double pt) { FontSizePtValue = pt > 0.0 ? pt : 14.0; return this; }
    /// <summary>Performs the color operation.</summary>
    public MathEquationOptionsBuilder Color(string hex) { ColorHexValue = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Performs the background operation.</summary>
    public MathEquationOptionsBuilder Background(string hex) { BackgroundHexValue = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Performs the number operation.</summary>
    public MathEquationOptionsBuilder Number(string? number) { EquationNumberValue = string.IsNullOrWhiteSpace(number) ? null : number.Trim(); return this; }

    internal MathEquationOptions Build() => new(
        DisplayMode: DisplayModeValue,
        Alignment: AlignmentValue,
        FontSizePt: FontSizePtValue,
        ColorHex: ColorHexValue,
        BackgroundHex: BackgroundHexValue,
        EquationNumber: EquationNumberValue);
}

/// <summary>Built-in classic Office equation preset entry.</summary>
public sealed record MathEquationPreset(
    string Id,
    string Category,
    string DisplayNameEn,
    string DisplayNameZhTw,
    string Latex,
    string UnicodePreview);

/// <summary>Office-style structural math snippet template (fractions, radicals, integrals, matrices, etc.).</summary>
public sealed record MathTemplateSnippet(
    string Id,
    string Category,
    string DisplayNameEn,
    string DisplayNameZhTw,
    string IconGlyphText,
    string LatexSnippet);

/// <summary>Quick math symbol palette entry (Greek, operators, relations, arrows, sets).</summary>
public sealed record MathSymbolEntry(
    string Category,
    string Glyph,
    string Latex,
    string DescriptionEn,
    string DescriptionZhTw);

/// <summary>Vector mathematical equation annotation overlay placed onto an existing PDF page via <c>MorionDocument.ApplyPdfEquations(byte[], IReadOnlyList{PdfEquationAnnotation}, Pdf.PdfAnnotationOptions?)</c>.</summary>
public sealed record PdfEquationAnnotation(
    int PageNumber,
    double NormalizedLeft,
    double NormalizedTop,
    double NormalizedWidth,
    double NormalizedHeight,
    string Latex,
    double FontSizePt = 14.0,
    string ColorHex = "#111111",
    string? BackgroundHex = null,
    bool DrawBackground = false,
    double Opacity = 1.0,
    string? EquationNumber = null);
