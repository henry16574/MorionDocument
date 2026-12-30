using System;
using System.Buffers;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure managed PDF content-stream layout analyzer that extracts top-down positioned text runs
/// (with font size, bold/italic/monospace metadata, and color), coalesced visual lines,
/// vector rectangles/rounded cards, divider lines/connectors, backgrounds, and embedded raster images.
/// </summary>
internal static partial class PdfPageLayoutExtractor
{
    private const int MaxFormXObjectDepth = 8;

    private static readonly SearchValues<string> BoldFontTokens = SearchValues.Create(
        ["Bold", "Black", "Heavy", "SemiBold", "DemiBold", "Demi", "-Bd", ",Bd"],
        StringComparison.OrdinalIgnoreCase);

    private static readonly SearchValues<string> ItalicFontTokens = SearchValues.Create(
        ["Italic", "Oblique", "-It", ",It"],
        StringComparison.OrdinalIgnoreCase);

    private static readonly SearchValues<string> MonoFontTokens = SearchValues.Create(
        ["Courier", "Consolas", "Mono", "Menlo", "Inconsolata"],
        StringComparison.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> FillPaintOps = FrozenSet.ToFrozenSet<string>(
        ["f", "F", "f*", "B", "B*", "b", "b*"],
        StringComparer.Ordinal);

    private static readonly FrozenSet<string> StrokePaintOps = FrozenSet.ToFrozenSet<string>(
        ["S", "s", "B", "B*", "b", "b*"],
        StringComparer.Ordinal);

    private readonly record struct Matrix2D(double A, double B, double C, double D, double E, double F)
    {
        public static Matrix2D Identity => new(1, 0, 0, 1, 0, 0);

        public static Matrix2D Multiply(Matrix2D m1, Matrix2D m2) => new(
            m1.A * m2.A + m1.B * m2.C,
            m1.A * m2.B + m1.B * m2.D,
            m1.C * m2.A + m1.D * m2.C,
            m1.C * m2.B + m1.D * m2.D,
            m1.E * m2.A + m1.F * m2.C + m2.E,
            m1.E * m2.B + m1.F * m2.D + m2.F);

        public (double X, double Y) TransformPoint(double x, double y) =>
            (A * x + C * y + E, B * x + D * y + F);
    }

    private sealed record FontMetadata(
        PdfFontDecoder Decoder,
        string BaseFontName,
        bool IsBold,
        bool IsItalic,
        bool IsMonospace)
    {
        public static FontMetadata Default { get; } = new(PdfFontDecoder.Default, "Helvetica", false, false, false);
    }

    private struct GraphicsState
    {
        public Matrix2D Ctm;
        public string FontKey;
        public double FontSize;
        public double CharSpacing;
        public double WordSpacing;
        public double HorizontalScale;
        public double Leading;
        public double TextRise;
        public int TextRenderMode;
        public string FillColorHex;
        public string StrokeColorHex;
        public double LineWidthPt;
        public double FillAlpha;
        public double StrokeAlpha;

        public static GraphicsState CreateDefault() => new()
        {
            Ctm = Matrix2D.Identity,
            FontKey = string.Empty,
            FontSize = 12.0,
            CharSpacing = 0.0,
            WordSpacing = 0.0,
            HorizontalScale = 1.0,
            Leading = 0.0,
            TextRise = 0.0,
            TextRenderMode = 0,
            FillColorHex = "000000",
            StrokeColorHex = "000000",
            LineWidthPt = 1.0,
            FillAlpha = 1.0,
            StrokeAlpha = 1.0
        };
    }

    private sealed class PathAccumulator
    {
        public readonly List<(double Left, double Top, double Width, double Height)> ExplicitRects = [];
        public readonly List<(double X, double Y, bool IsCurveEnd)> Points = [];
        public readonly List<PdfPathSegment> Segments = [];
        public double CurrentX;
        public double CurrentY;
        public double SubpathStartX;
        public double SubpathStartY;
        public bool HasCurrentPoint;
        public int MoveCount;
        public int LineCount;
        public int CurveCount;

        public void Clear()
        {
            ExplicitRects.Clear();
            Points.Clear();
            Segments.Clear();
            CurrentX = 0.0;
            CurrentY = 0.0;
            SubpathStartX = 0.0;
            SubpathStartY = 0.0;
            HasCurrentPoint = false;
            MoveCount = 0;
            LineCount = 0;
            CurveCount = 0;
        }
    }

    private sealed class ExtractionContext(PdfReaderDocument doc, PdfReaderPage page)
    {
        public PdfReaderDocument Doc { get; } = doc;
        public PdfReaderPage Page { get; } = page;
        public List<PdfLayoutTextRun> Runs { get; } = [];
        public List<PdfLayoutRect> Rects { get; } = [];
        public List<PdfLayoutRule> Rules { get; } = [];
        public List<PdfLayoutImage> Images { get; } = [];
        public List<PdfLayoutPath> Paths { get; } = [];
        public int DrawOrder;
        public bool InPatchCover;
        public int? ActiveOcgObjectNumber;
    }

    /// <summary>
    /// Extracts a full top-down visual layout snapshot (text runs, lines, rectangles, rules, backgrounds, and images)
    /// from the specified <see cref="PdfReaderPage"/>.
    /// </summary>
    public static PdfPageLayout Extract(PdfReaderDocument doc, PdfReaderPage page, bool includeVisualLines = true)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(page);

        var ctx = new ExtractionContext(doc, page);
        byte[] contentBytes = ReadPageContentBytes(doc, page.PageDict);
        if (contentBytes.Length > 0)
        {
            InterpretStream(ctx, contentBytes, page.EffectiveResources, GraphicsState.CreateDefault(), depth: 0);
        }

        if (ctx.Runs.Count == 0 && ctx.Images.Count == 0)
        {
            PopulateFromFallbackWordAndImageApi(ctx);
        }

        ExtractBackgroundElements(
            page.WidthPt,
            page.HeightPt,
            ctx.Rects,
            ctx.Images,
            ctx.Runs,
            out string? bgColorHex,
            out string? bgGradEndHex,
            out double bgGradAngle,
            out PdfLayoutImage? bgImage);

        IReadOnlyList<PdfLayoutLine> lines = includeVisualLines
            ? BuildVisualLines(ctx.Runs, ctx.Rects, page.WidthPt)
            : [];

        return new PdfPageLayout(
            page.PageNumber,
            page.WidthPt,
            page.HeightPt,
            bgColorHex,
            bgGradEndHex,
            bgGradAngle,
            bgImage,
            ctx.Runs,
            lines,
            ctx.Rects,
            ctx.Rules,
            ctx.Images,
            ctx.Paths);
    }

    private static void InterpretStream(
        ExtractionContext ctx,
        byte[] streamBytes,
        PdfDict resources,
        GraphicsState initialState,
        int depth)
    {
        if (depth > MaxFormXObjectDepth || streamBytes.Length == 0) return;

        Dictionary<string, FontMetadata> fonts = LoadFonts(ctx.Doc, resources);
        Dictionary<string, (double? FillAlpha, double? StrokeAlpha)> extGStates = LoadExtGStates(ctx.Doc, resources);
        Dictionary<string, int> ocgProperties = LoadOcgProperties(ctx.Doc, resources);
        PdfDict xObjects = ctx.Doc.ResolveDict(resources.TryGet("XObject", out PdfObject? xo) ? xo : null) ?? PdfDict.Empty;

        var stateStack = new Stack<GraphicsState>();
        var markedContentStack = new Stack<(bool PrevPatchCover, int? PrevOcg)>();
        GraphicsState state = initialState;

        Matrix2D tm = Matrix2D.Identity;
        Matrix2D tlm = Matrix2D.Identity;
        var path = new PathAccumulator();
        var operands = new List<PdfObject>(16);
        var tok = new PdfTokenizer(streamBytes, 0);

        while (tok.ReadNextContentToken(out PdfObject? operand, out string? op))
        {
            if (operand is not null)
            {
                operands.Add(operand);
                continue;
            }

            if (op is null) continue;
            HandleOperator(ctx, op, operands, ref state, stateStack, markedContentStack, ref tm, ref tlm, path, resources, fonts, extGStates, ocgProperties, xObjects, depth);
            operands.Clear();
        }
    }

    private static void HandleOperator(
        ExtractionContext ctx,
        string op,
        List<PdfObject> operands,
        ref GraphicsState state,
        Stack<GraphicsState> stateStack,
        Stack<(bool PrevPatchCover, int? PrevOcg)> markedContentStack,
        ref Matrix2D tm,
        ref Matrix2D tlm,
        PathAccumulator path,
        PdfDict resources,
        Dictionary<string, FontMetadata> fonts,
        Dictionary<string, (double? FillAlpha, double? StrokeAlpha)> extGStates,
        Dictionary<string, int> ocgProperties,
        PdfDict xObjects,
        int depth)
    {
        switch (op)
        {
            case "q":
                stateStack.Push(state);
                break;
            case "Q":
                if (stateStack.Count > 0) state = stateStack.Pop();
                break;
            case "cm":
                if (operands.Count >= 6)
                {
                    var m = new Matrix2D(Num(operands, 0), Num(operands, 1), Num(operands, 2), Num(operands, 3), Num(operands, 4), Num(operands, 5));
                    state.Ctm = Matrix2D.Multiply(m, state.Ctm);
                }
                break;
            case "w":
                if (operands.Count >= 1) state.LineWidthPt = Math.Max(0.1, Math.Abs(Num(operands, 0)));
                break;
            case "gs":
                if (operands.Count >= 1 && operands[^1] is PdfName gsName && extGStates.TryGetValue(gsName.Name, out var alphas))
                {
                    if (alphas.FillAlpha.HasValue) state.FillAlpha = alphas.FillAlpha.Value;
                    if (alphas.StrokeAlpha.HasValue) state.StrokeAlpha = alphas.StrokeAlpha.Value;
                }
                break;
            case "rg":
                if (operands.Count >= 3) state.FillColorHex = FormatRgbHex(Num(operands, 0), Num(operands, 1), Num(operands, 2));
                break;
            case "RG":
                if (operands.Count >= 3) state.StrokeColorHex = FormatRgbHex(Num(operands, 0), Num(operands, 1), Num(operands, 2));
                break;
            case "g":
                if (operands.Count >= 1) state.FillColorHex = FormatGrayHex(Num(operands, 0));
                break;
            case "G":
                if (operands.Count >= 1) state.StrokeColorHex = FormatGrayHex(Num(operands, 0));
                break;
            case "k":
                if (operands.Count >= 4) state.FillColorHex = FormatCmykHex(Num(operands, 0), Num(operands, 1), Num(operands, 2), Num(operands, 3));
                break;
            case "K":
                if (operands.Count >= 4) state.StrokeColorHex = FormatCmykHex(Num(operands, 0), Num(operands, 1), Num(operands, 2), Num(operands, 3));
                break;
            case "sc":
            case "scn":
                if (TryParseColorFromOperands(operands, out string fillHex)) state.FillColorHex = fillHex;
                break;
            case "SC":
            case "SCN":
                if (TryParseColorFromOperands(operands, out string strokeHex)) state.StrokeColorHex = strokeHex;
                break;
            case "re":
                if (operands.Count >= 4)
                {
                    (double left, double top, double width, double height) =
                        TransformPdfRectToTopDown(ctx.Page, state.Ctm, Num(operands, 0), Num(operands, 1), Num(operands, 2), Num(operands, 3));
                    if (width > 0.05 && height > 0.05) path.ExplicitRects.Add((left, top, width, height));
                }
                break;
            case "m":
                if (operands.Count >= 2)
                {
                    (double tx, double ty) = TransformPdfPointToTopDown(ctx.Page, state.Ctm, Num(operands, 0), Num(operands, 1));
                    path.MoveCount++;
                    path.Points.Add((tx, ty, false));
                    path.Segments.Add(new PdfPathSegment(PdfPathVerb.MoveTo, tx, ty));
                    path.CurrentX = tx;
                    path.CurrentY = ty;
                    path.SubpathStartX = tx;
                    path.SubpathStartY = ty;
                    path.HasCurrentPoint = true;
                }
                break;
            case "l":
                if (operands.Count >= 2)
                {
                    (double tx, double ty) = TransformPdfPointToTopDown(ctx.Page, state.Ctm, Num(operands, 0), Num(operands, 1));
                    path.LineCount++;
                    path.Points.Add((tx, ty, false));
                    path.Segments.Add(new PdfPathSegment(PdfPathVerb.LineTo, tx, ty));
                    path.CurrentX = tx;
                    path.CurrentY = ty;
                    path.HasCurrentPoint = true;
                }
                break;
            case "c":
                if (operands.Count >= 6)
                {
                    (double c1x, double c1y) = TransformPdfPointToTopDown(ctx.Page, state.Ctm, Num(operands, 0), Num(operands, 1));
                    (double c2x, double c2y) = TransformPdfPointToTopDown(ctx.Page, state.Ctm, Num(operands, 2), Num(operands, 3));
                    (double tx, double ty) = TransformPdfPointToTopDown(ctx.Page, state.Ctm, Num(operands, 4), Num(operands, 5));
                    path.CurveCount++;
                    path.Points.Add((tx, ty, true));
                    path.Segments.Add(new PdfPathSegment(PdfPathVerb.CubicTo, c1x, c1y, c2x, c2y, tx, ty));
                    path.CurrentX = tx;
                    path.CurrentY = ty;
                    path.HasCurrentPoint = true;
                }
                break;
            case "v":
                if (operands.Count >= 4)
                {
                    (double c2x, double c2y) = TransformPdfPointToTopDown(ctx.Page, state.Ctm, Num(operands, 0), Num(operands, 1));
                    (double tx, double ty) = TransformPdfPointToTopDown(ctx.Page, state.Ctm, Num(operands, 2), Num(operands, 3));
                    double c1x = path.HasCurrentPoint ? path.CurrentX : c2x;
                    double c1y = path.HasCurrentPoint ? path.CurrentY : c2y;
                    path.CurveCount++;
                    path.Points.Add((tx, ty, true));
                    path.Segments.Add(new PdfPathSegment(PdfPathVerb.CubicTo, c1x, c1y, c2x, c2y, tx, ty));
                    path.CurrentX = tx;
                    path.CurrentY = ty;
                    path.HasCurrentPoint = true;
                }
                break;
            case "y":
                if (operands.Count >= 4)
                {
                    (double c1x, double c1y) = TransformPdfPointToTopDown(ctx.Page, state.Ctm, Num(operands, 0), Num(operands, 1));
                    (double tx, double ty) = TransformPdfPointToTopDown(ctx.Page, state.Ctm, Num(operands, 2), Num(operands, 3));
                    path.CurveCount++;
                    path.Points.Add((tx, ty, true));
                    path.Segments.Add(new PdfPathSegment(PdfPathVerb.CubicTo, c1x, c1y, tx, ty, tx, ty));
                    path.CurrentX = tx;
                    path.CurrentY = ty;
                    path.HasCurrentPoint = true;
                }
                break;
            case "h":
                if (path.Segments.Count > 0)
                {
                    path.Segments.Add(new PdfPathSegment(PdfPathVerb.Close, 0.0, 0.0));
                    path.CurrentX = path.SubpathStartX;
                    path.CurrentY = path.SubpathStartY;
                }
                break;
            case "W":
            case "W*":
            case "ET":
                break;
            case "n":
                path.Clear();
                break;
            case "f":
            case "F":
            case "f*":
            case "S":
            case "s":
            case "B":
            case "B*":
            case "b":
            case "b*":
                if (op is "s" or "b" or "b*" && path.Segments.Count > 0 && path.Segments[^1].Verb != PdfPathVerb.Close)
                {
                    path.Segments.Add(new PdfPathSegment(PdfPathVerb.Close, 0.0, 0.0));
                }
                CommitPath(ctx, path, state, FillPaintOps.Contains(op), StrokePaintOps.Contains(op), op is "f*" or "B*" or "b*");
                path.Clear();
                break;
            case "BT":
                tm = Matrix2D.Identity;
                tlm = Matrix2D.Identity;
                break;
            case "Tf":
                if (operands.Count >= 2 && operands[0] is PdfName fn)
                {
                    state.FontKey = fn.Name;
                    state.FontSize = Math.Abs(Num(operands, 1));
                    if (state.FontSize <= 0.01) state.FontSize = 12.0;
                }
                break;
            case "Tc":
                if (operands.Count >= 1) state.CharSpacing = Num(operands, 0);
                break;
            case "Tw":
                if (operands.Count >= 1) state.WordSpacing = Num(operands, 0);
                break;
            case "Tz":
                if (operands.Count >= 1) state.HorizontalScale = Math.Max(0.01, Num(operands, 0) / 100.0);
                break;
            case "TL":
                if (operands.Count >= 1) state.Leading = Num(operands, 0);
                break;
            case "Ts":
                if (operands.Count >= 1) state.TextRise = Num(operands, 0);
                break;
            case "Tr":
                if (operands.Count >= 1) state.TextRenderMode = (int)Math.Round(Num(operands, 0));
                break;
            case "Tm":
                if (operands.Count >= 6)
                {
                    tm = new Matrix2D(Num(operands, 0), Num(operands, 1), Num(operands, 2), Num(operands, 3), Num(operands, 4), Num(operands, 5));
                    tlm = tm;
                }
                break;
            case "Td":
                if (operands.Count >= 2)
                {
                    tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, Num(operands, 0), Num(operands, 1)), tlm);
                    tm = tlm;
                }
                break;
            case "TD":
                if (operands.Count >= 2)
                {
                    double ty = Num(operands, 1);
                    state.Leading = -ty;
                    tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, Num(operands, 0), ty), tlm);
                    tm = tlm;
                }
                break;
            case "T*":
                tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, 0, -state.Leading), tlm);
                tm = tlm;
                break;
            case "Tj":
                if (operands.Count >= 1 && operands[^1] is PdfString sTj)
                    EmitTextRun(ctx, sTj.RawBytes, fonts, state, ref tm);
                break;
            case "'":
                tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, 0, -state.Leading), tlm);
                tm = tlm;
                if (operands.Count >= 1 && operands[^1] is PdfString sQuote)
                    EmitTextRun(ctx, sQuote.RawBytes, fonts, state, ref tm);
                break;
            case "\"":
                if (operands.Count >= 3 && operands[^1] is PdfString sDQuote)
                {
                    state.WordSpacing = Num(operands, 0);
                    state.CharSpacing = Num(operands, 1);
                    tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, 0, -state.Leading), tlm);
                    tm = tlm;
                    EmitTextRun(ctx, sDQuote.RawBytes, fonts, state, ref tm);
                }
                break;
            case "TJ":
                if (operands.Count >= 1 && operands[^1] is PdfArray arrTj)
                {
                    foreach (PdfObject item in arrTj.Items)
                    {
                        if (item is PdfString str)
                        {
                            EmitTextRun(ctx, str.RawBytes, fonts, state, ref tm);
                        }
                        else if (item is PdfNumber adj)
                        {
                            double dx = -(adj.Value / 1000.0) * state.FontSize * state.HorizontalScale;
                            tm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, dx, 0), tm);
                        }
                    }
                }
                break;
            case "BMC":
            case "BDC":
                markedContentStack.Push((ctx.InPatchCover, ctx.ActiveOcgObjectNumber));
                if (operands.Count >= 1 && operands[0] is PdfName mcTag)
                {
                    if (string.Equals(mcTag.Name, "MorionPatchCover", StringComparison.Ordinal))
                    {
                        ctx.InPatchCover = true;
                    }
                    else if (op == "BDC" &&
                             string.Equals(mcTag.Name, "OC", StringComparison.Ordinal) &&
                             operands.Count >= 2 &&
                             operands[1] is PdfName ocProp &&
                             ocgProperties.TryGetValue(ocProp.Name, out int ocgObjNum))
                    {
                        ctx.ActiveOcgObjectNumber = ocgObjNum;
                    }
                }
                break;
            case "EMC":
                if (markedContentStack.Count > 0)
                {
                    (bool prevCover, int? prevOcg) = markedContentStack.Pop();
                    ctx.InPatchCover = prevCover;
                    ctx.ActiveOcgObjectNumber = prevOcg;
                }
                else
                {
                    ctx.InPatchCover = false;
                    ctx.ActiveOcgObjectNumber = null;
                }
                break;
            case "Do":
                if (operands.Count >= 1 && operands[^1] is PdfName xName)
                    HandleDoOperator(ctx, xName.Name, xObjects, resources, state, depth);
                break;
        }
    }

    private static void CommitPath(ExtractionContext ctx, PathAccumulator path, GraphicsState state, bool fill, bool stroke, bool evenOddFill)
    {
        if (!fill && !stroke) return;
        double scale = Math.Max(0.1, (double.Hypot(state.Ctm.A, state.Ctm.B) + double.Hypot(state.Ctm.C, state.Ctm.D)) * 0.5);
        double effLineW = Math.Clamp(state.LineWidthPt * scale, 0.25, 12.0);
        string? fillHex = fill ? state.FillColorHex : null;
        string? strokeHex = stroke ? state.StrokeColorHex : null;
        double opacity = fill ? state.FillAlpha : state.StrokeAlpha;

        if (path.ExplicitRects.Count > 0)
        {
            foreach ((double l, double t, double w, double h) in path.ExplicitRects)
            {
                ctx.Rects.Add(new PdfLayoutRect(l, t, w, h, fillHex, strokeHex, effLineW, 0.0, opacity, ++ctx.DrawOrder, ctx.ActiveOcgObjectNumber));
                if (ctx.InPatchCover && fill)
                {
                    double coverRight = l + w;
                    double coverBottom = t + h;
                    for (int ri = ctx.Runs.Count - 1; ri >= 0; ri--)
                    {
                        PdfLayoutTextRun run = ctx.Runs[ri];
                        if (run.CenterXPt >= l && run.CenterXPt <= coverRight &&
                            run.CenterYPt >= t && run.CenterYPt <= coverBottom)
                        {
                            ctx.Runs.RemoveAt(ri);
                        }
                    }
                }
            }
            if (path.Segments.Count == 0) return;
        }

        if (path.MoveCount == 1 && path.LineCount == 1 && path.CurveCount == 0 && path.Points.Count >= 2 && stroke && !fill)
        {
            var p0 = path.Points[0];
            var p1 = path.Points[1];
            if (double.Hypot(p1.X - p0.X, p1.Y - p0.Y) >= 2.0)
            {
                ctx.Rules.Add(new PdfLayoutRule(p0.X, p0.Y, p1.X, p1.Y, state.StrokeColorHex, effLineW, HasArrowHead: false, ++ctx.DrawOrder, ctx.ActiveOcgObjectNumber));
            }
            return;
        }

        if (path.MoveCount == 1 && path.LineCount == 2 && path.CurveCount == 0 && path.Points.Count == 3 && fill && !stroke && ctx.Rules.Count > 0)
        {
            PdfLayoutRule prev = ctx.Rules[^1];
            if (ctx.DrawOrder - prev.DrawOrder <= 2 &&
                string.Equals(prev.ColorHex, state.FillColorHex, StringComparison.OrdinalIgnoreCase))
            {
                ComputePointsBounds(path.Points, out double minX, out double minY, out double maxX, out double maxY);
                if (maxX - minX <= 18.0 && maxY - minY <= 18.0 &&
                    double.Hypot((minX + maxX) * 0.5 - prev.X2Pt, (minY + maxY) * 0.5 - prev.Y2Pt) <= 14.0)
                {
                    (double tipX, double tipY) = FindFurthestPoint(path.Points, prev.X1Pt, prev.Y1Pt);
                    ctx.Rules[^1] = prev with { X2Pt = tipX, Y2Pt = tipY, HasArrowHead = true };
                    return;
                }
            }
        }

        if (path.Points.Count >= 4)
        {
            ComputePointsBounds(path.Points, out double bMinX, out double bMinY, out double bMaxX, out double bMaxY);
            double bw = bMaxX - bMinX;
            double bh = bMaxY - bMinY;
            if (bw >= 1.5 && bh >= 1.5)
            {
                if (path.CurveCount == 4 && path.LineCount is 4 or 5 && path.MoveCount == 1)
                {
                    double estRadius = EstimateCornerRadius(path.Points, bMinX, bMaxX, bw, bh);
                    if (estRadius > 0.5 && estRadius <= Math.Min(bw, bh) * 0.49)
                    {
                        ctx.Rects.Add(new PdfLayoutRect(bMinX, bMinY, bw, bh, fillHex, strokeHex, effLineW, estRadius, opacity, ++ctx.DrawOrder, ctx.ActiveOcgObjectNumber));
                        return;
                    }
                }

                if (path.CurveCount == 0 && path.MoveCount == 1 && path.LineCount is 3 or 4 &&
                    ArePointsAxisAlignedBox(path.Points, bMinX, bMinY, bMaxX, bMaxY))
                {
                    ctx.Rects.Add(new PdfLayoutRect(bMinX, bMinY, bw, bh, fillHex, strokeHex, effLineW, 0.0, opacity, ++ctx.DrawOrder, ctx.ActiveOcgObjectNumber));
                    return;
                }
            }
        }

        if (path.Segments.Count >= 2)
        {
            ctx.Paths.Add(new PdfLayoutPath(
                path.Segments.ToArray(),
                fillHex,
                strokeHex,
                effLineW,
                evenOddFill,
                state.FillAlpha,
                state.StrokeAlpha,
                ++ctx.DrawOrder,
                ctx.ActiveOcgObjectNumber));
        }
    }

    private static void EmitTextRun(
        ExtractionContext ctx,
        byte[] rawBytes,
        Dictionary<string, FontMetadata> fonts,
        GraphicsState state,
        ref Matrix2D tm)
    {
        FontMetadata fontMeta = fonts.TryGetValue(state.FontKey, out FontMetadata? f) ? f : FontMetadata.Default;
        (string decoded, double widthEm) = fontMeta.Decoder.DecodeString(rawBytes);

        int glyphCount = fontMeta.Decoder.IsTwoByte ? Math.Max(1, rawBytes.Length / 2) : rawBytes.Length;
        double advancePt = ((widthEm / 1000.0) * state.FontSize + state.CharSpacing * glyphCount) * state.HorizontalScale;
        if (!string.IsNullOrEmpty(decoded))
        {
            int spaces = 0;
            foreach (char c in decoded)
            {
                if (c == ' ') spaces++;
            }
            advancePt += spaces * state.WordSpacing * state.HorizontalScale;
        }

        if (!string.IsNullOrEmpty(decoded))
        {
            Matrix2D trm = Matrix2D.Multiply(tm, state.Ctm);
            double scaleY = double.Hypot(trm.C, trm.D);
            double effFontSize = Math.Max(1.0, state.FontSize * (scaleY > 0.001 ? scaleY : 1.0));

            (double origPdfX, double origPdfY) = trm.TransformPoint(0.0, 0.0);
            (double advPdfX, double advPdfY) = trm.TransformPoint(1.0, 0.0);
            (double dispOrigX, double dispOrigY) = PdfPointToDisplay(ctx.Page, origPdfX, origPdfY);
            (double dispAdvX, double dispAdvY) = PdfPointToDisplay(ctx.Page, advPdfX, advPdfY);
            double ddx = dispAdvX - dispOrigX;
            double ddy = dispAdvY - dispOrigY;
            double rotDeg = Math.Atan2(Math.Abs(ddy) < 1e-12 ? 0.0 : -ddy, ddx) * (180.0 / Math.PI);

            (double px0, double py0) = trm.TransformPoint(0.0, state.TextRise);
            (double px1, double py1) = trm.TransformPoint(Math.Max(0.5, advancePt), state.TextRise + state.FontSize * 0.85);
            (double px2, double py2) = trm.TransformPoint(0.0, state.TextRise + state.FontSize * 0.85);
            (double px3, double py3) = trm.TransformPoint(Math.Max(0.5, advancePt), state.TextRise - state.FontSize * 0.20);

            (double dx0, double dy0) = PdfPointToDisplay(ctx.Page, px0, py0);
            (double dx1, double dy1) = PdfPointToDisplay(ctx.Page, px1, py1);
            (double dx2, double dy2) = PdfPointToDisplay(ctx.Page, px2, py2);
            (double dx3, double dy3) = PdfPointToDisplay(ctx.Page, px3, py3);

            double left = Math.Min(Math.Min(dx0, dx1), Math.Min(dx2, dx3));
            double right = Math.Max(Math.Max(dx0, dx1), Math.Max(dx2, dx3));
            double top = Math.Min(Math.Min(dy0, dy1), Math.Min(dy2, dy3));
            double bottom = Math.Max(Math.Max(dy0, dy1), Math.Max(dy2, dy3));
            if (bottom - top < effFontSize * 0.45) bottom = top + effFontSize * 1.05;

            ctx.Runs.Add(new PdfLayoutTextRun(
                decoded,
                left,
                top,
                right,
                bottom,
                dy0,
                effFontSize,
                fontMeta.IsBold || state.TextRenderMode == 2,
                fontMeta.IsItalic,
                fontMeta.IsMonospace,
                state.FillColorHex,
                fontMeta.BaseFontName,
                state.FillAlpha,
                rotDeg,
                ++ctx.DrawOrder,
                state.TextRenderMode,
                ctx.ActiveOcgObjectNumber,
                OriginXPt: dx0));
        }

        tm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, advancePt, 0), tm);
    }

    private static void HandleDoOperator(
        ExtractionContext ctx,
        string xObjName,
        PdfDict xObjects,
        PdfDict enclosingResources,
        GraphicsState state,
        int depth)
    {
        if (!xObjects.TryGet(xObjName, out PdfObject? rawObj)) return;
        if (ctx.Doc.Resolve(rawObj) is not PdfStream xStream) return;

        string? subtype = xStream.Dict.GetName("Subtype");
        if (string.Equals(subtype, "Form", StringComparison.Ordinal))
        {
            Matrix2D formMat = Matrix2D.Identity;
            if (xStream.Dict.GetArray("Matrix") is { Count: >= 6 } ma)
            {
                formMat = new Matrix2D(
                    Num(ma.Items, 0), Num(ma.Items, 1), Num(ma.Items, 2),
                    Num(ma.Items, 3), Num(ma.Items, 4), Num(ma.Items, 5));
            }
            PdfDict formRes = xStream.Dict.TryGet("Resources", out PdfObject? fr) && ctx.Doc.ResolveDict(fr) is { } resolvedRes
                ? resolvedRes
                : enclosingResources;
            GraphicsState formState = state;
            formState.Ctm = Matrix2D.Multiply(formMat, state.Ctm);
            bool savedPatchCover = ctx.InPatchCover;
            int? savedOcg = ctx.ActiveOcgObjectNumber;
            try
            {
                InterpretStream(ctx, ctx.Doc.GetStreamBytes(xStream), formRes, formState, depth + 1);
            }
            finally
            {
                ctx.InPatchCover = savedPatchCover;
                ctx.ActiveOcgObjectNumber = savedOcg;
            }
            return;
        }

        if (string.Equals(subtype, "Image", StringComparison.Ordinal))
        {
            PdfLayoutImage? img = ExtractImageXObject(ctx, xStream, state);
            if (img is not null) ctx.Images.Add(img);
        }
    }

    private static PdfLayoutImage? ExtractImageXObject(ExtractionContext ctx, PdfStream xStream, GraphicsState state)
    {
        int w = xStream.Dict.GetInt("Width") ?? 0;
        int h = xStream.Dict.GetInt("Height") ?? 0;
        if (w <= 0 || h <= 0) return null;

        (double left, double top, double widthPt, double heightPt) =
            TransformPdfRectToTopDown(ctx.Page, state.Ctm, 0.0, 0.0, 1.0, 1.0);
        bool hasExplicit = widthPt > 1.0 && heightPt > 1.0;

        string colorSpace = ResolveColorSpaceName(ctx.Doc, xStream.Dict);
        int bpc = xStream.Dict.GetInt("BitsPerComponent") ?? 8;
        string? filter = ResolvePrimaryFilterName(ctx.Doc, xStream.Dict);
        byte[] rawBytes = ctx.Doc.GetStreamBytes(xStream);
        if (rawBytes.Length == 0) return null;

        byte[]? smaskBytes = null;
        int? smaskW = null, smaskH = null;
        if (xStream.Dict.TryGet("SMask", out PdfObject? rawSmask) && ctx.Doc.Resolve(rawSmask) is PdfStream smaskStream)
        {
            smaskW = smaskStream.Dict.GetInt("Width");
            smaskH = smaskStream.Dict.GetInt("Height");
            smaskBytes = ctx.Doc.GetStreamBytes(smaskStream);
        }

        var extracted = new PdfExtractedImage(
            ctx.Page.PageNumber, w, h, new PdfRect(0, 0, widthPt, heightPt),
            colorSpace, bpc, filter, rawBytes, smaskBytes, smaskW, smaskH);

        if (!TryEncodeImageForOoxml(extracted, out byte[] encoded, out OoxmlImageInfo info))
            return null;

        return new PdfLayoutImage(
            encoded,
            info,
            left,
            top,
            hasExplicit ? widthPt : Math.Min(ctx.Page.WidthPt * 0.8, info.WidthPx * 0.75),
            hasExplicit ? heightPt : Math.Min(ctx.Page.HeightPt * 0.6, info.HeightPx * 0.75),
            hasExplicit,
            state.FillAlpha,
            ++ctx.DrawOrder,
            ctx.ActiveOcgObjectNumber);
    }

    internal static bool TryEncodeImageForOoxml(PdfExtractedImage img, out byte[] encodedBytes, out OoxmlImageInfo info)
    {
        if (string.Equals(img.Filter, "DCTDecode", StringComparison.OrdinalIgnoreCase) &&
            OoxmlImageHelper.TryInspect(img.RawBytes, out info))
        {
            encodedBytes = img.RawBytes;
            return true;
        }

        if (img.TryGetPngBytes(out byte[] pngBytes) && OoxmlImageHelper.TryInspect(pngBytes, out info))
        {
            encodedBytes = pngBytes;
            return true;
        }

        encodedBytes = [];
        info = default;
        return false;
    }
}
