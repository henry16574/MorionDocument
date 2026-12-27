using System;
using System.Collections.Generic;

namespace Morion.Document.Pdf;

/// <summary>
/// Represents a single normalized-coordinate redaction region applied to a PDF 1.4–2.0 page.
/// Coordinates use a 0..1 top-left origin matching <see cref="PdfReaderPage"/> display coordinates
/// (<see cref="PdfReaderPage.WidthPt"/> × <see cref="PdfReaderPage.HeightPt"/>).
/// </summary>
/// <param name="PageNumber">1-based target page number.</param>
/// <param name="NormalizedLeft">Normalized horizontal left edge in <c>[0, 1]</c> from the page's left edge.</param>
/// <param name="NormalizedTop">Normalized vertical top edge in <c>[0, 1]</c> from the page's top edge.</param>
/// <param name="NormalizedWidth">Normalized width in <c>(0, 1]</c> relative to the page width.</param>
/// <param name="NormalizedHeight">Normalized height in <c>(0, 1]</c> relative to the page height.</param>
/// <param name="FillColorHex">Opaque fill RGB hex color for the redaction box (defaults to <c>"#000000"</c>).</param>
/// <param name="OverlayText">Optional label drawn centered over the redaction box (e.g. <c>"REDACTED"</c>); omitted when <see langword="null"/> or empty.</param>
/// <param name="OverlayTextColorHex">Foreground RGB hex color for <paramref name="OverlayText"/> (defaults to <c>"#FFFFFF"</c>).</param>
/// <param name="OverlayFontSizePt">Font size in PDF points for <paramref name="OverlayText"/> (defaults to <c>9.0</c>).</param>
public sealed record PdfRedactionBox(
    int PageNumber,
    double NormalizedLeft,
    double NormalizedTop,
    double NormalizedWidth,
    double NormalizedHeight,
    string FillColorHex = "#000000",
    string? OverlayText = null,
    string OverlayTextColorHex = "#FFFFFF",
    double OverlayFontSizePt = 9.0);

/// <summary>
/// Options controlling true content-stripping PDF redaction geometry tolerance, opaque box rendering,
/// TrueType subset font embedding for redaction overlay text, and read-side decryption.
/// </summary>
public sealed class PdfRedactionOptions
{
    /// <summary>
    /// Additional tolerance in PDF points expanded around each redaction box when testing glyph overlap
    /// during content-stream stripping (defaults to <c>0.0</c> pt so adjacent unredacted words stay untouched).
    /// </summary>
    public double OverlapTolerancePt { get; set; }

    /// <summary>
    /// Outward padding in PDF points added to the painted opaque redaction rectangle (defaults to <c>0.5</c> pt).
    /// </summary>
    public double VisualPaddingPt { get; set; } = 0.5;

    /// <summary>
    /// When <see langword="true"/> (default), paints the opaque filled redaction box over each stripped region.
    /// </summary>
    public bool DrawOpaqueBox { get; set; } = true;

    /// <summary>
    /// When <see langword="true"/> (default) and no explicit <see cref="FallbackCjkFontBytes"/> or
    /// <see cref="FallbackCjkFontPath"/> is provided, automatically discovers a system TrueType CJK font
    /// for subset embedding of CJK redaction overlay text.
    /// </summary>
    public bool AutoDiscoverSystemCjkFont { get; set; } = true;

    /// <summary>Optional file path to a TrueType (<c>.ttf</c> / <c>.ttc</c>) fallback font for CJK overlay text.</summary>
    public string? FallbackCjkFontPath { get; set; }

    /// <summary>Optional raw TrueType (<c>.ttf</c> / <c>.ttc</c>) bytes for CJK overlay text.</summary>
    public byte[]? FallbackCjkFontBytes { get; set; }

    /// <summary>Zero-based face index inside a TrueType Collection (<c>.ttc</c>) for fallback CJK font (defaults to <c>0</c>).</summary>
    public int FallbackCjkFontFaceIndex { get; set; }

    /// <summary>Optional custom font family name for redaction overlay text.</summary>
    public string? CustomFontFamily { get; set; }

    /// <summary>Optional raw TrueType (<c>.ttf</c> / <c>.ttc</c>) bytes for custom overlay text font embedding.</summary>
    public byte[]? CustomFontBytes { get; set; }

    /// <summary>Optional file path to a custom TrueType (<c>.ttf</c> / <c>.ttc</c>) font for overlay text.</summary>
    public string? CustomFontPath { get; set; }

    /// <summary>Zero-based face index inside a TrueType Collection (<c>.ttc</c>) for custom font (defaults to <c>0</c>).</summary>
    public int CustomFontFaceIndex { get; set; }

    /// <summary>Optional read options (such as a decryption password) applied when opening the source PDF.</summary>
    public PdfReadOptions? ReadOptions { get; set; }
}

/// <summary>
/// Represents a single normalized-coordinate vertex on a PDF freehand vector ink stroke
/// (<c>0..1</c> top-left display origin).
/// </summary>
/// <param name="NormalizedX">Normalized horizontal position in <c>[0, 1]</c> from the page's left edge.</param>
/// <param name="NormalizedY">Normalized vertical position in <c>[0, 1]</c> from the page's top edge.</param>
public sealed record PdfInkPoint(double NormalizedX, double NormalizedY);

/// <summary>
/// Represents a vector freehand ink stroke rendered onto a PDF page via an isolated Form XObject overlay.
/// </summary>
/// <param name="PageNumber">1-based target page number.</param>
/// <param name="Points">Ordered sequence of normalized stroke vertices (at least one point).</param>
/// <param name="ColorHex">Stroke RGB hex color (defaults to <c>"#D13438"</c>).</param>
/// <param name="StrokeWidthPt">Stroke line width in PDF points (defaults to <c>2.0</c>).</param>
/// <param name="Opacity">Stroke opacity in <c>[0, 1]</c> (defaults to <c>1.0</c>).</param>
public sealed record PdfInkStroke(
    int PageNumber,
    IReadOnlyList<PdfInkPoint> Points,
    string ColorHex = "#D13438",
    double StrokeWidthPt = 2.0,
    double Opacity = 1.0);

/// <summary>
/// Represents a rotated translucent vector rubber stamp annotation rendered onto a PDF page via an isolated Form XObject overlay.
/// </summary>
/// <param name="PageNumber">1-based target page number.</param>
/// <param name="NormalizedLeft">Normalized horizontal left edge in <c>[0, 1]</c>.</param>
/// <param name="NormalizedTop">Normalized vertical top edge in <c>[0, 1]</c>.</param>
/// <param name="NormalizedWidth">Normalized width in <c>(0, 1]</c>.</param>
/// <param name="NormalizedHeight">Normalized height in <c>(0, 1]</c>.</param>
/// <param name="Text">Primary stamp text (supports Latin and CJK via TrueType subsetting + <c>/ToUnicode</c> CMap).</param>
/// <param name="ColorHex">Stamp border and text RGB hex color (defaults to <c>"#C42B1C"</c>).</param>
/// <param name="Opacity">Stamp opacity in <c>[0, 1]</c> (defaults to <c>0.78</c>).</param>
/// <param name="RotationDegrees">Clockwise rotation angle in top-down display degrees (defaults to <c>-18.0</c>).</param>
/// <param name="DrawBorder">When <see langword="true"/> (default), draws a rounded rubber-stamp border around the text.</param>
/// <param name="SubText">Optional secondary line drawn below <paramref name="Text"/> (e.g. approval date or reviewer name).</param>
public sealed record PdfStampAnnotation(
    int PageNumber,
    double NormalizedLeft,
    double NormalizedTop,
    double NormalizedWidth,
    double NormalizedHeight,
    string Text,
    string ColorHex = "#C42B1C",
    double Opacity = 0.78,
    double RotationDegrees = -18.0,
    bool DrawBorder = true,
    string? SubText = null);

/// <summary>
/// Options controlling vector ink and rotated stamp PDF annotation overlays, TrueType subset font embedding,
/// and read-side decryption.
/// </summary>
public sealed class PdfAnnotationOptions
{
    /// <summary>
    /// When <see langword="true"/> (default) and no explicit <see cref="FallbackCjkFontBytes"/> or
    /// <see cref="FallbackCjkFontPath"/> is provided, automatically discovers a system TrueType CJK font
    /// for subset embedding of CJK stamp text.
    /// </summary>
    public bool AutoDiscoverSystemCjkFont { get; set; } = true;

    /// <summary>Optional file path to a TrueType (<c>.ttf</c> / <c>.ttc</c>) fallback font for CJK stamp text.</summary>
    public string? FallbackCjkFontPath { get; set; }

    /// <summary>Optional raw TrueType (<c>.ttf</c> / <c>.ttc</c>) bytes for CJK stamp text.</summary>
    public byte[]? FallbackCjkFontBytes { get; set; }

    /// <summary>Zero-based face index inside a TrueType Collection (<c>.ttc</c>) for fallback CJK font (defaults to <c>0</c>).</summary>
    public int FallbackCjkFontFaceIndex { get; set; }

    /// <summary>Optional custom font family name for stamp text rendering.</summary>
    public string? CustomFontFamily { get; set; }

    /// <summary>Optional raw TrueType (<c>.ttf</c> / <c>.ttc</c>) bytes for custom stamp font embedding.</summary>
    public byte[]? CustomFontBytes { get; set; }

    /// <summary>Optional file path to a custom TrueType (<c>.ttf</c> / <c>.ttc</c>) font for stamp text.</summary>
    public string? CustomFontPath { get; set; }

    /// <summary>Zero-based face index inside a TrueType Collection (<c>.ttc</c>) for custom font (defaults to <c>0</c>).</summary>
    public int CustomFontFaceIndex { get; set; }

    /// <summary>Optional read options (such as a decryption password) applied when opening the source PDF.</summary>
    public PdfReadOptions? ReadOptions { get; set; }
}
