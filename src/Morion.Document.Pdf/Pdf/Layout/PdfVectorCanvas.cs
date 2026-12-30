using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf.Layout;

/// <summary>
/// Fluent low-level top-down vector drawing canvas inside a composable PDF container, emitting
/// deterministic PDF paths, strokes, fills, dashed lines, clipping regions, and canvas text.
/// </summary>
public sealed class PdfVectorCanvas
{
    private readonly double _originX;
    private readonly double _originYTop;
    private readonly double _pageHeightPt;
    private readonly Func<double, string> _registerOpacity;
    private readonly PdfFontFamilyRegistry? _fontRegistry;
    private readonly StringBuilder _ops = new(512);
    private readonly StringBuilder _pathOps = new(128);
    private readonly Stack<CanvasState> _stateStack = new();
    private readonly Stack<(double FillAlpha, double StrokeAlpha)> _emittedAlphaStack = new();
    private double _emittedFillAlpha = 1.0;
    private double _emittedStrokeAlpha = 1.0;

    private CanvasState _state = new(
        StrokeColorHex: DocumentFluentPalette.TextPrimary,
        FillColorHex: DocumentFluentPalette.BrandPrimary,
        LineWidthPt: 1.0,
        FillAlpha: 1.0,
        StrokeAlpha: 1.0);

    private readonly record struct CanvasState(
        string StrokeColorHex,
        string FillColorHex,
        double LineWidthPt,
        double FillAlpha,
        double StrokeAlpha);

    internal PdfVectorCanvas(
        double originX,
        double originYTop,
        double widthPt,
        double heightPt,
        double pageHeightPt,
        Func<double, string> registerOpacity,
        PdfFontFamilyRegistry? fontRegistry = null)
    {
        _originX = originX;
        _originYTop = originYTop;
        WidthPt = widthPt;
        HeightPt = heightPt;
        _pageHeightPt = pageHeightPt;
        _registerOpacity = registerOpacity;
        _fontRegistry = fontRegistry;
        _ops.Append("q\n");
    }

    /// <summary>Available width of this drawing canvas in PDF points.</summary>
    public double WidthPt { get; }

    /// <summary>Available height of this drawing canvas in PDF points.</summary>
    public double HeightPt { get; }

    /// <summary>Saves the current graphics state onto the PDF graphics stack.</summary>
    public PdfVectorCanvas Save()
    {
        _stateStack.Push(_state);
        _emittedAlphaStack.Push((_emittedFillAlpha, _emittedStrokeAlpha));
        _ops.Append("q\n");
        return this;
    }

    /// <summary>Restores the most recently saved graphics state.</summary>
    public PdfVectorCanvas Restore()
    {
        if (_stateStack.Count == 0)
            return this;
        _state = _stateStack.Pop();
        if (_emittedAlphaStack.Count > 0)
            (_emittedFillAlpha, _emittedStrokeAlpha) = _emittedAlphaStack.Pop();
        _ops.Append("Q\n");
        return this;
    }

    /// <summary>Clips subsequent drawing operations to a top-down rectangle inside the canvas.</summary>
    public PdfVectorCanvas ClipRect(double x, double y, double width, double height)
    {
        PdfLayoutValidation.ThrowIfNotFinite(x);
        PdfLayoutValidation.ThrowIfNotFinite(y);
        PdfLayoutValidation.ThrowIfNegativeOrNonFinite(width);
        PdfLayoutValidation.ThrowIfNegativeOrNonFinite(height);
        double py = ToPdfY(y + height);
        _ops.Append(CultureInfo.InvariantCulture,
            $"{F(_originX + x)} {F(py)} {F(width)} {F(height)} re W n\n");
        return this;
    }

    /// <summary>Sets the stroke hex color for subsequent stroke operations.</summary>
    public PdfVectorCanvas StrokeColor(string hex, double opacity = 1.0)
    {
        double safeOpacity = double.IsFinite(opacity) ? Math.Clamp(opacity, 0.0, 1.0) : 1.0;
        _state = _state with
        {
            StrokeColorHex = DocumentColor.NormalizeHex(hex),
            StrokeAlpha = safeOpacity
        };
        return this;
    }

    /// <summary>Sets the fill hex color and optional opacity for subsequent fill operations.</summary>
    public PdfVectorCanvas FillColor(string hex, double opacity = 1.0)
    {
        double safeOpacity = double.IsFinite(opacity) ? Math.Clamp(opacity, 0.0, 1.0) : 1.0;
        _state = _state with
        {
            FillColorHex = DocumentColor.NormalizeHex(hex),
            FillAlpha = safeOpacity
        };
        return this;
    }

    /// <summary>Sets the stroke line width in PDF points.</summary>
    public PdfVectorCanvas LineWidth(double widthPt)
    {
        if (!double.IsFinite(widthPt) || !(widthPt > 0.0))
            throw new ArgumentOutOfRangeException(nameof(widthPt), widthPt, "Line width must be finite and positive.");
        _state = _state with { LineWidthPt = widthPt };
        _ops.Append(CultureInfo.InvariantCulture, $"{F(widthPt)} w\n");
        return this;
    }

    /// <summary>Sets line cap style (0 = butt, 1 = round, 2 = projecting square).</summary>
    public PdfVectorCanvas LineCap(int capStyle)
    {
        _ops.Append(CultureInfo.InvariantCulture, $"{Math.Clamp(capStyle, 0, 2)} J\n");
        return this;
    }

    /// <summary>Sets dash pattern for subsequent strokes (pass empty values for a solid line).</summary>
    public PdfVectorCanvas DashPattern(params ReadOnlySpan<double> dashAndGapPt)
    {
        if (dashAndGapPt.IsEmpty)
        {
            _ops.Append("[] 0 d\n");
            return this;
        }

        for (int i = 0; i < dashAndGapPt.Length; i++)
            PdfLayoutValidation.ThrowIfNotFinite(dashAndGapPt[i], nameof(dashAndGapPt));

        _ops.Append('[');
        for (int i = 0; i < dashAndGapPt.Length; i++)
        {
            if (i > 0) _ops.Append(' ');
            _ops.Append(F(Math.Max(0.1, dashAndGapPt[i])));
        }
        _ops.Append("] 0 d\n");
        return this;
    }

    /// <summary>Begins a new subpath at top-down canvas coordinates (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public PdfVectorCanvas MoveTo(double x, double y)
    {
        PdfLayoutValidation.ThrowIfNotFinite(x);
        PdfLayoutValidation.ThrowIfNotFinite(y);
        _pathOps.Append(CultureInfo.InvariantCulture, $"{F(_originX + x)} {F(ToPdfY(y))} m\n");
        return this;
    }

    /// <summary>Appends a straight line segment to top-down canvas coordinates (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public PdfVectorCanvas LineTo(double x, double y)
    {
        PdfLayoutValidation.ThrowIfNotFinite(x);
        PdfLayoutValidation.ThrowIfNotFinite(y);
        _pathOps.Append(CultureInfo.InvariantCulture, $"{F(_originX + x)} {F(ToPdfY(y))} l\n");
        return this;
    }

    /// <summary>Appends a cubic Bezier curve with control points (x1,y1), (x2,y2) to (x3,y3).</summary>
    public PdfVectorCanvas CurveTo(double x1, double y1, double x2, double y2, double x3, double y3)
    {
        PdfLayoutValidation.ThrowIfNotFinite(x1);
        PdfLayoutValidation.ThrowIfNotFinite(y1);
        PdfLayoutValidation.ThrowIfNotFinite(x2);
        PdfLayoutValidation.ThrowIfNotFinite(y2);
        PdfLayoutValidation.ThrowIfNotFinite(x3);
        PdfLayoutValidation.ThrowIfNotFinite(y3);
        _pathOps.Append(CultureInfo.InvariantCulture,
            $"{F(_originX + x1)} {F(ToPdfY(y1))} {F(_originX + x2)} {F(ToPdfY(y2))} {F(_originX + x3)} {F(ToPdfY(y3))} c\n");
        return this;
    }

    /// <summary>Closes the current subpath.</summary>
    public PdfVectorCanvas ClosePath()
    {
        _pathOps.Append("h\n");
        return this;
    }

    /// <summary>Appends a line segment between two canvas coordinates and strokes it immediately.</summary>
    public PdfVectorCanvas DrawLine(double x1, double y1, double x2, double y2) =>
        MoveTo(x1, y1).LineTo(x2, y2).Stroke();

    /// <summary>Appends a rectangle subpath using top-down canvas coordinates.</summary>
    public PdfVectorCanvas Rectangle(double x, double y, double width, double height)
    {
        PdfLayoutValidation.ThrowIfNotFinite(x);
        PdfLayoutValidation.ThrowIfNotFinite(y);
        PdfLayoutValidation.ThrowIfNotFinite(width);
        PdfLayoutValidation.ThrowIfNotFinite(height);
        _pathOps.Append(CultureInfo.InvariantCulture,
            $"{F(_originX + x)} {F(ToPdfY(y + height))} {F(width)} {F(height)} re\n");
        return this;
    }

    /// <summary>Appends a rounded rectangle subpath using top-down canvas coordinates.</summary>
    public PdfVectorCanvas RoundedRectangle(double x, double y, double width, double height, double radiusPt)
    {
        PdfLayoutValidation.ThrowIfNotFinite(x);
        PdfLayoutValidation.ThrowIfNotFinite(y);
        PdfLayoutValidation.ThrowIfNotFinite(width);
        PdfLayoutValidation.ThrowIfNotFinite(height);
        PdfLayoutValidation.ThrowIfNotFinite(radiusPt);
        PdfWriterEngine.AppendRoundedRectPathTopDown(
            _pathOps, _pageHeightPt, _originX + x, _originYTop + y, width, height, radiusPt, radiusPt, radiusPt, radiusPt);
        _pathOps.Append('\n');
        return this;
    }

    /// <summary>Appends a closed circle subpath centered at (<paramref name="cx"/>, <paramref name="cy"/>).</summary>
    public PdfVectorCanvas Circle(double cx, double cy, double radius) =>
        Ellipse(cx, cy, radius, radius);

    /// <summary>Appends a closed axis-aligned ellipse subpath using cubic Bezier kappa approximation.</summary>
    public PdfVectorCanvas Ellipse(double cx, double cy, double rx, double ry)
    {
        PdfLayoutValidation.ThrowIfNotFinite(cx);
        PdfLayoutValidation.ThrowIfNotFinite(cy);
        PdfLayoutValidation.ThrowIfNotFinite(rx);
        PdfLayoutValidation.ThrowIfNotFinite(ry);
        const double k = 0.5522847498307936;
        double kx = rx * k;
        double ky = ry * k;
        MoveTo(cx + rx, cy);
        CurveTo(cx + rx, cy + ky, cx + kx, cy + ry, cx, cy + ry);
        CurveTo(cx - kx, cy + ry, cx - rx, cy + ky, cx - rx, cy);
        CurveTo(cx - rx, cy - ky, cx - kx, cy - ry, cx, cy - ry);
        CurveTo(cx + kx, cy - ry, cx + rx, cy - ky, cx + rx, cy);
        ClosePath();
        return this;
    }

    /// <summary>Fills the current accumulated path using the active <see cref="FillColor"/>.</summary>
    public PdfVectorCanvas Fill()
    {
        if (_pathOps.Length == 0) return this;
        ApplyFillPaintState();
        _ops.Append(_pathOps);
        _pathOps.Clear();
        _ops.Append("f\n");
        return this;
    }

    /// <summary>Strokes the current accumulated path using the active <see cref="StrokeColor"/> and <see cref="LineWidth"/>.</summary>
    public PdfVectorCanvas Stroke()
    {
        if (_pathOps.Length == 0) return this;
        ApplyStrokePaintState();
        _ops.Append(_pathOps);
        _pathOps.Clear();
        _ops.Append("S\n");
        return this;
    }

    /// <summary>Fills and strokes the current accumulated path.</summary>
    public PdfVectorCanvas FillAndStroke()
    {
        if (_pathOps.Length == 0) return this;
        if (Math.Abs(_state.FillAlpha - _state.StrokeAlpha) > 0.001)
        {
            string pathStr = _pathOps.ToString();
            _pathOps.Clear();

            _ops.Append("q\n");
            AppendAlphaOp(_state.FillAlpha);
            _ops.Append(PdfWriterEngine.FormatColorOp(_state.FillColorHex, stroke: false)).Append('\n');
            _ops.Append(pathStr);
            _ops.Append("f\nQ\n");

            _ops.Append("q\n");
            AppendAlphaOp(_state.StrokeAlpha);
            _ops.Append(PdfWriterEngine.FormatColorOp(_state.StrokeColorHex, stroke: true)).Append('\n');
            _ops.Append(pathStr);
            _ops.Append("S\nQ\n");
            return this;
        }

        ApplyFillPaintState();
        ApplyStrokePaintState();
        _ops.Append(_pathOps);
        _pathOps.Clear();
        _ops.Append("B\n");
        return this;
    }

    /// <summary>Draws a single line of text at top-down canvas coordinates (<paramref name="x"/>, <paramref name="yBaseline"/>).</summary>
    public PdfVectorCanvas DrawText(string text, double x, double yBaseline, double fontSizePt = 10.5, string? fontFamily = null, bool bold = false, bool italic = false)
    {
        PdfLayoutValidation.ThrowIfNotFinite(x);
        PdfLayoutValidation.ThrowIfNotFinite(yBaseline);
        PdfLayoutValidation.ThrowIfNegativeOrZeroOrNonFinite(fontSizePt);
        if (string.IsNullOrEmpty(text)) return this;
        ApplyFillPaintState();
        _ops.Append("BT\n");
        _ops.Append(CultureInfo.InvariantCulture, $"1 0 0 1 {F(_originX + x)} {F(ToPdfY(yBaseline))} Tm\n");
        if (_fontRegistry is not null)
        {
            _fontRegistry.AppendStyledTextOperators(_ops, text, fontSizePt, fontFamily, bold, italic, monospace: false);
        }
        else
        {
            string fontRef = bold ? "/F2" : "/F1";
            _ops.Append(CultureInfo.InvariantCulture, $"{fontRef} {F(fontSizePt)} Tf ({PdfWriterEngine.EscapePdfLiteral(text)}) Tj\n");
        }
        _ops.Append("ET\n");
        return this;
    }

    internal string FinalizeStream()
    {
        while (_stateStack.Count > 0)
        {
            _stateStack.Pop();
            _ops.Append("Q\n");
        }
        _ops.Append("Q\n");
        return _ops.ToString();
    }

    private void ApplyFillPaintState()
    {
        if (Math.Abs(_state.FillAlpha - _emittedFillAlpha) > 0.001)
        {
            AppendAlphaOp(_state.FillAlpha);
            _emittedFillAlpha = _state.FillAlpha;
            _emittedStrokeAlpha = _state.FillAlpha;
        }
        _ops.Append(PdfWriterEngine.FormatColorOp(_state.FillColorHex, stroke: false)).Append('\n');
    }

    private void ApplyStrokePaintState()
    {
        if (Math.Abs(_state.StrokeAlpha - _emittedStrokeAlpha) > 0.001)
        {
            AppendAlphaOp(_state.StrokeAlpha);
            _emittedFillAlpha = _state.StrokeAlpha;
            _emittedStrokeAlpha = _state.StrokeAlpha;
        }
        _ops.Append(PdfWriterEngine.FormatColorOp(_state.StrokeColorHex, stroke: true)).Append('\n');
    }

    private void AppendAlphaOp(double alpha)
    {
        if (alpha >= 0.999)
        {
            _ops.Append("/GS0 gs\n");
        }
        else
        {
            string gs = _registerOpacity(alpha);
            if (!gs.StartsWith('/')) _ops.Append('/');
            _ops.Append(gs).Append(" gs\n");
        }
    }

    private double ToPdfY(double canvasTopDownY) => _pageHeightPt - (_originYTop + canvasTopDownY);

    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
