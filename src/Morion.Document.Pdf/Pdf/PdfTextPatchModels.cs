using System;

namespace Morion.Document.Pdf;

/// <summary>
/// Represents a single normalized-coordinate text override patch applied onto an existing PDF 1.4–2.0 page.
/// Coordinates use a 0..1 top-left origin matching <see cref="PdfReaderPage"/> display coordinates
/// (<see cref="PdfReaderPage.WidthPt"/> × <see cref="PdfReaderPage.HeightPt"/>).
/// </summary>
/// <param name="PageNumber">1-based target page number.</param>
/// <param name="NormalizedLeft">Normalized horizontal left edge in <c>[0, 1]</c> from the page's left edge.</param>
/// <param name="NormalizedTop">Normalized vertical top edge in <c>[0, 1]</c> from the page's top edge.</param>
/// <param name="NormalizedWidth">Normalized width in <c>(0, 1]</c> relative to the page width.</param>
/// <param name="NormalizedHeight">Normalized height in <c>(0, 1]</c> relative to the page height.</param>
/// <param name="ReplacementText">Replacement text to draw (supports Latin, CJK, and multi-line <c>\n</c> text; may be empty to whiteout only).</param>
/// <param name="FontSizePt">Font size in PDF points (defaults to <c>11</c>).</param>
/// <param name="TextColorHex">Foreground text RGB hex color (defaults to <c>"#111111"</c>).</param>
/// <param name="BackgroundColorHex">Background cover fill RGB hex color (defaults to <c>"#FFFFFF"</c>).</param>
/// <param name="DrawBackgroundCover">When <see langword="true"/>, paints an opaque cover rectangle before drawing replacement text.</param>
/// <param name="FontFamily">Optional font family name matching <see cref="PdfTextPatchOptions.CustomFontFamily"/> or standard PDF families (e.g. <c>Courier</c>, <c>Helvetica</c>).</param>
public sealed record PdfTextPatch(
    int PageNumber,
    double NormalizedLeft,
    double NormalizedTop,
    double NormalizedWidth,
    double NormalizedHeight,
    string ReplacementText,
    double FontSizePt = 11.0,
    string TextColorHex = "#111111",
    string BackgroundColorHex = "#FFFFFF",
    bool DrawBackgroundCover = true,
    string? FontFamily = null)
{
    /// <summary>Optional bold emphasis flag (defaults to <see langword="false"/>).</summary>
    public bool Bold { get; init; }

    /// <summary>Optional italic emphasis flag (defaults to <see langword="false"/>).</summary>
    public bool Italic { get; init; }

    /// <summary>Optional horizontal alignment within the patch rectangle (defaults to <see cref="TextAlignment.Left"/>).</summary>
    public TextAlignment Alignment { get; init; } = TextAlignment.Left;

    /// <summary>Optional underline decoration on the replacement text.</summary>
    public bool Underline { get; init; }

    /// <summary>Optional strikethrough decoration on the replacement text.</summary>
    public bool Strikethrough { get; init; }

    /// <summary>Optional overline decoration on the replacement text.</summary>
    public bool Overline { get; init; }

    /// <summary>Optional raised superscript rendering (<c>0.65x</c> size).</summary>
    public bool Superscript { get; init; }

    /// <summary>Optional lowered subscript rendering (<c>0.65x</c> size).</summary>
    public bool Subscript { get; init; }

    /// <summary>Stroke pattern style for text decorations (<see cref="Pdf.Layout.PdfTextDecorationStyle"/>).</summary>
    public Pdf.Layout.PdfTextDecorationStyle DecorationStyle { get; init; } = Pdf.Layout.PdfTextDecorationStyle.Solid;

    /// <summary>Optional override color hex for text decorations.</summary>
    public string? DecorationColorHex { get; init; }

    /// <summary>Optional extra character spacing (<c>Tc</c> in points).</summary>
    public double LetterSpacingPt { get; init; }

    /// <summary>Optional extra word spacing (<c>Tw</c> in points).</summary>
    public double WordSpacingPt { get; init; }

    /// <summary>Optional maximum rendered line count with ellipsis truncation.</summary>
    public int? ClampLinesMax { get; init; }
}

/// <summary>
/// Options controlling PDF text-patch geometry padding, clipping, text wrapping,
/// TrueType subset font embedding / CJK fallback resolution, and read-side decryption.
/// </summary>
public sealed class PdfTextPatchOptions
{
    /// <summary>
    /// Outward padding in PDF points added around each background cover rectangle to cleanly conceal
    /// residual strokes or anti-aliased edges of original page text (defaults to <c>1.0</c> pt).
    /// </summary>
    public double BackgroundPaddingPt { get; set; } = 1.0;

    /// <summary>
    /// Inner padding in PDF points inset inside each patch rectangle before drawing replacement text
    /// (defaults to <c>1.0</c> pt).
    /// </summary>
    public double TextPaddingPt { get; set; } = 1.0;

    /// <summary>
    /// When <see langword="true"/> (default), applies a PDF clipping path (<c>re W n</c>) to the patch rectangle
    /// (expanded by <see cref="BackgroundPaddingPt"/>) so replacement text never bleeds outside the target box.
    /// </summary>
    public bool ClipToRect { get; set; } = true;

    /// <summary>
    /// When <see langword="true"/> (default), wraps long replacement text lines to fit the patch rectangle width.
    /// Explicit newline characters (<c>\n</c>) are always honored regardless of this flag.
    /// </summary>
    public bool WrapText { get; set; } = true;

    /// <summary>
    /// Line height multiplier applied when rendering wrapped or multi-line replacement text (defaults to <c>1.2</c>).
    /// </summary>
    public double LineHeightMultiplier { get; set; } = 1.2;

    /// <summary>
    /// When <see langword="true"/> (default) and no explicit <see cref="FallbackCjkFontBytes"/> or
    /// <see cref="FallbackCjkFontPath"/> is provided, automatically discovers a system TrueType CJK font
    /// for subset embedding with a <c>/ToUnicode</c> CMap.
    /// </summary>
    public bool AutoDiscoverSystemCjkFont { get; set; } = true;

    /// <summary>
    /// Optional file path to a TrueType (<c>.ttf</c> / <c>.ttc</c>) fallback font used for CJK and non-ASCII glyphs.
    /// Takes precedence over automatic system discovery when <see cref="FallbackCjkFontBytes"/> is not set.
    /// </summary>
    public string? FallbackCjkFontPath { get; set; }

    /// <summary>
    /// Optional raw TrueType (<c>.ttf</c> / <c>.ttc</c>) bytes used as the CJK and non-ASCII fallback font.
    /// Takes precedence over <see cref="FallbackCjkFontPath"/> and system font discovery.
    /// </summary>
    public byte[]? FallbackCjkFontBytes { get; set; }

    /// <summary>
    /// Zero-based face index inside a TrueType Collection (<c>.ttc</c>) for <see cref="FallbackCjkFontBytes"/> or
    /// <see cref="FallbackCjkFontPath"/> (defaults to <c>0</c>).
    /// </summary>
    public int FallbackCjkFontFaceIndex { get; set; }

    /// <summary>
    /// Optional font family name associated with <see cref="CustomFontBytes"/> or <see cref="CustomFontPath"/>.
    /// When set, patches whose <see cref="PdfTextPatch.FontFamily"/> matches this name (case-insensitively)
    /// render using the custom TrueType subset font. When <see langword="null"/> or empty and custom font bytes/path
    /// are supplied, the custom font is applied to patches with no explicit <see cref="PdfTextPatch.FontFamily"/>.
    /// </summary>
    public string? CustomFontFamily { get; set; }

    /// <summary>
    /// Optional raw TrueType (<c>.ttf</c> / <c>.ttc</c>) bytes for a custom embedded subset font
    /// (embedded with <c>/CIDFontType2</c>, <c>/Identity-H</c>, <c>/FontFile2</c>, and <c>/ToUnicode</c> CMap).
    /// </summary>
    public byte[]? CustomFontBytes { get; set; }

    /// <summary>
    /// Optional file path to a custom TrueType (<c>.ttf</c> / <c>.ttc</c>) font used when
    /// <see cref="CustomFontBytes"/> is not set.
    /// </summary>
    public string? CustomFontPath { get; set; }

    /// <summary>
    /// Zero-based face index inside a TrueType Collection (<c>.ttc</c>) for <see cref="CustomFontBytes"/> or
    /// <see cref="CustomFontPath"/> (defaults to <c>0</c>).
    /// </summary>
    public int CustomFontFaceIndex { get; set; }

    /// <summary>
    /// Optional read options (such as a decryption password) applied when opening the source PDF.
    /// </summary>
    public PdfReadOptions? ReadOptions { get; set; }
}
