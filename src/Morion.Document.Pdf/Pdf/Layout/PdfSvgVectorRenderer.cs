using System;
using System.Buffers;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf.Layout;

internal static partial class PdfSvgVectorRenderer
{
    private const double Kappa = 0.5522847498307936;

    private static readonly FrozenDictionary<string, string> NamedColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["black"] = "000000",
        ["white"] = "FFFFFF",
        ["red"] = "FF0000",
        ["green"] = "008000",
        ["blue"] = "0000FF",
        ["yellow"] = "FFFF00",
        ["cyan"] = "00FFFF",
        ["aqua"] = "00FFFF",
        ["magenta"] = "FF00FF",
        ["orange"] = "FFA500",
        ["purple"] = "800080",
        ["gray"] = "808080",
        ["grey"] = "808080",
        ["silver"] = "C0C0C0",
        ["lightgray"] = "D3D3D3",
        ["lightgrey"] = "D3D3D3",
        ["darkgray"] = "A9A9A9",
        ["navy"] = "000080",
        ["teal"] = "008080",
        ["maroon"] = "800000",
        ["olive"] = "808000",
        ["lime"] = "00FF00",
        ["indigo"] = "4B0082",
        ["gold"] = "FFD700",
        ["coral"] = "FF7F50",
        ["crimson"] = "DC143C",
        ["steelblue"] = "4682B4",
        ["royalblue"] = "4169E1",
        ["slategray"] = "708090",
        ["transparent"] = string.Empty,
        ["none"] = string.Empty
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly SearchValues<char> NumberDelimiters = SearchValues.Create(" \t\r\n,");

    private readonly record struct SvgPaintState(
        string? FillHex,
        string? StrokeHex,
        double StrokeWidth,
        double Opacity,
        bool EvenOdd);

    public static void RenderSvg(
        StringBuilder stream,
        double pageHeightPt,
        double xPt,
        double yTopPt,
        double widthPt,
        double heightPt,
        string svgXml,
        Func<double, string>? registerOpacity = null,
        Func<string, string>? registerShading = null,
        PdfFontFamilyRegistry? fontRegistry = null)
    {
        if (string.IsNullOrWhiteSpace(svgXml) ||
            !double.IsFinite(pageHeightPt) ||
            !double.IsFinite(xPt) ||
            !double.IsFinite(yTopPt) ||
            !double.IsFinite(widthPt) || !(widthPt > 0.0) ||
            !double.IsFinite(heightPt) || !(heightPt > 0.0))
        {
            return;
        }

        XDocument doc;
        try
        {
            using var ms = new MemoryStream(Encoding.UTF8.GetBytes(svgXml), writable: false);
            doc = OoxmlXmlSecurity.LoadSecureXDocument(ms);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            return;
        }

        XElement? root = doc.Root;
        if (root is null) return;

        (double vbX, double vbY, double vbW, double vbH) = ReadViewBox(root, widthPt, heightPt);
        if (!double.IsFinite(vbX) || !double.IsFinite(vbY) ||
            !double.IsFinite(vbW) || !(vbW > 0.0) ||
            !double.IsFinite(vbH) || !(vbH > 0.0))
        {
            return;
        }

        double scaleX = widthPt / vbW;
        double scaleY = heightPt / vbH;
        double tx = xPt - vbX * scaleX;
        double ty = (pageHeightPt - yTopPt) + vbY * scaleY;
        double pdfBottomY = pageHeightPt - yTopPt - heightPt;

        stream.Append(CultureInfo.InvariantCulture,
            $"q {Fmt(xPt)} {Fmt(pdfBottomY)} {Fmt(widthPt)} {Fmt(heightPt)} re W n\n");
        stream.Append(CultureInfo.InvariantCulture,
            $"{Fmt(scaleX)} 0 0 {Fmt(-scaleY)} {Fmt(tx)} {Fmt(ty)} cm\n");

        SvgAdvancedContext? prevCtx = t_svgCtx;
        t_svgCtx = BuildAdvancedContext(root, registerOpacity, registerShading, fontRegistry);
        try
        {
            var initialPaint = new SvgPaintState("000000", null, 1.0, 1.0, EvenOdd: false);
            RenderElement(stream, root, initialPaint, registerOpacity);
        }
        finally
        {
            t_svgCtx = prevCtx;
        }

        stream.Append("Q\n");
    }

    private static void RenderElement(
        StringBuilder sb,
        XElement el,
        SvgPaintState inherited,
        Func<double, string>? registerOpacity)
    {
        string local = el.Name.LocalName;
        if (local is "defs" or "title" or "desc" or "metadata" or "style" or "clipPath" or "linearGradient" or "radialGradient" or "pattern" or "symbol" or "filter")
            return;

        string? savedGradId = t_svgCtx?.ActiveFillGradientId;
        string? savedPatId = t_svgCtx?.ActiveFillPatternId;
        string? savedDash = t_svgCtx?.ActiveDashArray;
        int? savedCap = t_svgCtx?.ActiveLineCap;
        int? savedJoin = t_svgCtx?.ActiveLineJoin;
        double savedFillOp = t_svgCtx?.ActiveFillOpacity ?? 1.0;
        double savedStrokeOp = t_svgCtx?.ActiveStrokeOpacity ?? 1.0;

        try
        {
            SvgPaintState paint = MergePaintAdvanced(el, inherited);
            string? transform = (string?)el.Attribute("transform");
            string? clipAttr = GetStyleOrAttrAdvanced(el, "clip-path");
            bool hasClip = TryExtractUrlId(clipAttr, out string? clipId) && t_svgCtx?.ClipPaths.ContainsKey(clipId!) == true;
            bool hasGroupState = hasClip || !string.IsNullOrWhiteSpace(transform) || (paint.Opacity < 0.995 && registerOpacity is not null);

            if (hasGroupState)
            {
                sb.Append("q ");
                if (paint.Opacity < 0.995 && registerOpacity is not null)
                    sb.Append(registerOpacity(paint.Opacity)).Append(" gs ");
                if (!string.IsNullOrWhiteSpace(transform))
                    AppendSvgTransformMatrix(sb, transform);
                if (hasClip && clipId is not null)
                    EmitClipPath(sb, clipId);
                sb.Append('\n');
            }

            if (registerOpacity is not null &&
                t_svgCtx is { SuppressFilters: false } &&
                TryResolveElementDropShadow(el, out SvgDropShadowDef shadow))
            {
                EmitDropShadowLayers(sb, el, paint, shadow, registerOpacity);
            }

            RenderElementCore(sb, el, paint, registerOpacity);

            if (hasGroupState)
                sb.Append("Q\n");
        }
        finally
        {
            if (t_svgCtx is not null)
            {
                t_svgCtx.ActiveFillGradientId = savedGradId;
                t_svgCtx.ActiveFillPatternId = savedPatId;
                t_svgCtx.ActiveDashArray = savedDash;
                t_svgCtx.ActiveLineCap = savedCap;
                t_svgCtx.ActiveLineJoin = savedJoin;
                t_svgCtx.ActiveFillOpacity = savedFillOp;
                t_svgCtx.ActiveStrokeOpacity = savedStrokeOp;
            }
        }
    }

    private static void RenderElementCore(
        StringBuilder sb,
        XElement el,
        SvgPaintState paint,
        Func<double, string>? registerOpacity)
    {
        switch (el.Name.LocalName)
        {
            case "svg":
            case "g":
            case "a":
                foreach (XElement child in el.Elements())
                    RenderElement(sb, child, paint with { Opacity = 1.0 }, registerOpacity);
                break;
            case "use":
                EmitUseElement(sb, el, paint, registerOpacity);
                break;
            case "text":
                EmitTextElement(sb, el, paint);
                break;
            case "rect":
                EmitAdvancedShapeWithGradient(sb, el, paint, static (s, e, p) => EmitRectPathOnly(s, e));
                break;
            case "circle":
                EmitCircle(sb, el, paint);
                break;
            case "ellipse":
                EmitEllipse(sb, el, paint);
                break;
            case "line":
                EmitLine(sb, el, paint);
                break;
            case "polyline":
                EmitPoly(sb, el, paint, closePath: false);
                break;
            case "polygon":
                EmitPoly(sb, el, paint, closePath: true);
                break;
            case "path":
                EmitPath(sb, el, paint);
                break;
        }
    }

    private static void EmitRect(StringBuilder sb, XElement el, SvgPaintState paint)
    {
        if (paint.FillHex is null && paint.StrokeHex is null) return;
        double x = AttrNum(el, "x", 0.0);
        double y = AttrNum(el, "y", 0.0);
        double w = AttrNum(el, "width", 0.0);
        double h = AttrNum(el, "height", 0.0);
        if (w <= 0.0 || h <= 0.0) return;

        double rx = AttrNum(el, "rx", -1.0);
        double ry = AttrNum(el, "ry", -1.0);
        if (rx < 0.0 && ry >= 0.0) rx = ry;
        if (ry < 0.0 && rx >= 0.0) ry = rx;
        rx = Math.Clamp(rx < 0.0 ? 0.0 : rx, 0.0, w * 0.5);
        ry = Math.Clamp(ry < 0.0 ? 0.0 : ry, 0.0, h * 0.5);

        sb.Append("q ");
        AppendPaintOps(sb, paint);
        if (rx <= 0.01 && ry <= 0.01)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{Fmt(x)} {Fmt(y)} {Fmt(w)} {Fmt(h)} re ");
        }
        else
        {
            double kx = rx * Kappa, ky = ry * Kappa;
            sb.Append(CultureInfo.InvariantCulture, $"{Fmt(x + rx)} {Fmt(y)} m {Fmt(x + w - rx)} {Fmt(y)} l ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x + w - rx + kx)} {Fmt(y)} {Fmt(x + w)} {Fmt(y + ry - ky)} {Fmt(x + w)} {Fmt(y + ry)} c ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x + w)} {Fmt(y + h - ry)} l ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x + w)} {Fmt(y + h - ry + ky)} {Fmt(x + w - rx + kx)} {Fmt(y + h)} {Fmt(x + w - rx)} {Fmt(y + h)} c ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x + rx)} {Fmt(y + h)} l ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x + rx - kx)} {Fmt(y + h)} {Fmt(x)} {Fmt(y + h - ry + ky)} {Fmt(x)} {Fmt(y + h - ry)} c ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x)} {Fmt(y + ry)} l ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x)} {Fmt(y + ry - ky)} {Fmt(x + rx - kx)} {Fmt(y)} {Fmt(x + rx)} {Fmt(y)} c h ");
        }
        AppendDrawFinishOp(sb, paint);
    }

    private static void EmitCircle(StringBuilder sb, XElement el, SvgPaintState paint)
    {
        double r = AttrNum(el, "r", 0.0);
        if (r <= 0.0 || !HasAnyPaint(paint)) return;
        double cx = AttrNum(el, "cx", 0.0), cy = AttrNum(el, "cy", 0.0);
        EmitEllipsePath(sb, cx, cy, r, r, paint);
    }

    private static void EmitEllipse(StringBuilder sb, XElement el, SvgPaintState paint)
    {
        double rx = AttrNum(el, "rx", 0.0), ry = AttrNum(el, "ry", 0.0);
        if (rx <= 0.0 || ry <= 0.0 || !HasAnyPaint(paint)) return;
        EmitEllipsePath(sb, AttrNum(el, "cx", 0.0), AttrNum(el, "cy", 0.0), rx, ry, paint);
    }

    private static void EmitEllipsePath(StringBuilder sb, double cx, double cy, double rx, double ry, SvgPaintState paint)
    {
        double kx = rx * Kappa, ky = ry * Kappa;
        var pathOps = new StringBuilder(256);
        pathOps.Append(CultureInfo.InvariantCulture, $"{Fmt(cx + rx)} {Fmt(cy)} m ")
               .Append(CultureInfo.InvariantCulture, $"{Fmt(cx + rx)} {Fmt(cy + ky)} {Fmt(cx + kx)} {Fmt(cy + ry)} {Fmt(cx)} {Fmt(cy + ry)} c ")
               .Append(CultureInfo.InvariantCulture, $"{Fmt(cx - kx)} {Fmt(cy + ry)} {Fmt(cx - rx)} {Fmt(cy + ky)} {Fmt(cx - rx)} {Fmt(cy)} c ")
               .Append(CultureInfo.InvariantCulture, $"{Fmt(cx - rx)} {Fmt(cy - ky)} {Fmt(cx - kx)} {Fmt(cy - ry)} {Fmt(cx)} {Fmt(cy - ry)} c ")
               .Append(CultureInfo.InvariantCulture, $"{Fmt(cx + kx)} {Fmt(cy - ry)} {Fmt(cx + rx)} {Fmt(cy - ky)} {Fmt(cx + rx)} {Fmt(cy)} c h ");
        EmitPathWithAdvancedFill(sb, paint, pathOps.ToString(), cx - rx, cy - ry, rx * 2.0, ry * 2.0);
    }

    private static void EmitLine(StringBuilder sb, XElement el, SvgPaintState paint)
    {
        string? stroke = paint.StrokeHex;
        if (stroke is null) return;
        double x1 = AttrNum(el, "x1", 0.0), y1 = AttrNum(el, "y1", 0.0);
        double x2 = AttrNum(el, "x2", 0.0), y2 = AttrNum(el, "y2", 0.0);
        string pathOps = string.Create(CultureInfo.InvariantCulture, $"{Fmt(x1)} {Fmt(y1)} m {Fmt(x2)} {Fmt(y2)} l ");
        EmitPathWithPaint(sb, pathOps, paint with { FillHex = null });
    }

    private static void EmitPoly(StringBuilder sb, XElement el, SvgPaintState paint, bool closePath)
    {
        string? ptsStr = (string?)el.Attribute("points");
        if (string.IsNullOrWhiteSpace(ptsStr)) return;
        List<double> nums = ParseNumberList(ptsStr);
        if (nums.Count < 4) return;
        if (!HasAnyPaint(paint)) return;

        double minX = nums[0], maxX = nums[0], minY = nums[1], maxY = nums[1];
        var pathOps = new StringBuilder(nums.Count * 10);
        pathOps.Append(CultureInfo.InvariantCulture, $"{Fmt(nums[0])} {Fmt(nums[1])} m ");
        for (int i = 2; i + 1 < nums.Count; i += 2)
        {
            double px = nums[i], py = nums[i + 1];
            if (px < minX) minX = px;
            if (px > maxX) maxX = px;
            if (py < minY) minY = py;
            if (py > maxY) maxY = py;
            pathOps.Append(CultureInfo.InvariantCulture, $"{Fmt(px)} {Fmt(py)} l ");
        }
        if (closePath)
        {
            pathOps.Append("h ");
            EmitPathWithAdvancedFill(sb, paint, pathOps.ToString(), minX, minY, Math.Max(1.0, maxX - minX), Math.Max(1.0, maxY - minY));
        }
        else
        {
            EmitPathWithPaint(sb, pathOps.ToString(), paint);
        }
    }

    private static bool HasAnyPaint(SvgPaintState paint) =>
        paint.FillHex is not null ||
        paint.StrokeHex is not null ||
        !string.IsNullOrEmpty(t_svgCtx?.ActiveFillPatternId) ||
        !string.IsNullOrEmpty(t_svgCtx?.ActiveFillGradientId);

    private static void EmitPath(StringBuilder sb, XElement el, SvgPaintState paint)
    {
        string? d = (string?)el.Attribute("d");
        if (string.IsNullOrWhiteSpace(d) ||
            (paint.FillHex is null && paint.StrokeHex is null &&
             string.IsNullOrEmpty(t_svgCtx?.ActiveFillPatternId) &&
             string.IsNullOrEmpty(t_svgCtx?.ActiveFillGradientId))) return;

        var pathOps = new StringBuilder(d.Length * 2);
        int pos = 0;
        char cmd = '\0', prevCmd = '\0';
        double curX = 0, curY = 0, startX = 0, startY = 0;
        double lastCubicX = 0, lastCubicY = 0, lastQuadX = 0, lastQuadY = 0;
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        bool hasOps = false;
        void TrackPt(double px, double py)
        {
            if (px < minX) minX = px;
            if (px > maxX) maxX = px;
            if (py < minY) minY = py;
            if (py > maxY) maxY = py;
        }

        bool abortPath = false;
        while (pos < d.Length && !abortPath)
        {
            SkipSvgSeparators(d, ref pos);
            if (pos >= d.Length) break;

            if (char.IsLetter(d[pos]))
            {
                cmd = d[pos++];
            }
            else if (cmd == '\0')
            {
                break;
            }
            else if (cmd == 'M') cmd = 'L';
            else if (cmd == 'm') cmd = 'l';

            switch (cmd)
            {
                case 'M':
                case 'm':
                {
                    if (!TryReadNumber(d, ref pos, out double x) || !TryReadNumber(d, ref pos, out double y)) { abortPath = true; break; }
                    if (cmd == 'm') { x += curX; y += curY; }
                    curX = startX = x; curY = startY = y;
                    TrackPt(curX, curY);
                    pathOps.Append(CultureInfo.InvariantCulture, $"{Fmt(curX)} {Fmt(curY)} m ");
                    hasOps = true;
                    break;
                }
                case 'L':
                case 'l':
                {
                    if (!TryReadNumber(d, ref pos, out double x) || !TryReadNumber(d, ref pos, out double y)) { abortPath = true; break; }
                    if (cmd == 'l') { x += curX; y += curY; }
                    curX = x; curY = y;
                    TrackPt(curX, curY);
                    pathOps.Append(CultureInfo.InvariantCulture, $"{Fmt(curX)} {Fmt(curY)} l ");
                    hasOps = true;
                    break;
                }
                case 'H':
                case 'h':
                {
                    if (!TryReadNumber(d, ref pos, out double x)) { abortPath = true; break; }
                    curX = cmd == 'h' ? curX + x : x;
                    TrackPt(curX, curY);
                    pathOps.Append(CultureInfo.InvariantCulture, $"{Fmt(curX)} {Fmt(curY)} l ");
                    hasOps = true;
                    break;
                }
                case 'V':
                case 'v':
                {
                    if (!TryReadNumber(d, ref pos, out double y)) { abortPath = true; break; }
                    curY = cmd == 'v' ? curY + y : y;
                    TrackPt(curX, curY);
                    pathOps.Append(CultureInfo.InvariantCulture, $"{Fmt(curX)} {Fmt(curY)} l ");
                    hasOps = true;
                    break;
                }
                case 'C':
                case 'c':
                {
                    if (!TryReadNumber(d, ref pos, out double x1) || !TryReadNumber(d, ref pos, out double y1) ||
                        !TryReadNumber(d, ref pos, out double x2) || !TryReadNumber(d, ref pos, out double y2) ||
                        !TryReadNumber(d, ref pos, out double x) || !TryReadNumber(d, ref pos, out double y)) { abortPath = true; break; }
                    if (cmd == 'c')
                    {
                        x1 += curX; y1 += curY; x2 += curX; y2 += curY; x += curX; y += curY;
                    }
                    pathOps.Append(CultureInfo.InvariantCulture, $"{Fmt(x1)} {Fmt(y1)} {Fmt(x2)} {Fmt(y2)} {Fmt(x)} {Fmt(y)} c ");
                    TrackPt(x1, y1); TrackPt(x2, y2); TrackPt(x, y);
                    lastCubicX = x2; lastCubicY = y2; curX = x; curY = y;
                    hasOps = true;
                    break;
                }
                case 'S':
                case 's':
                {
                    if (!TryReadNumber(d, ref pos, out double x2) || !TryReadNumber(d, ref pos, out double y2) ||
                        !TryReadNumber(d, ref pos, out double x) || !TryReadNumber(d, ref pos, out double y)) { abortPath = true; break; }
                    double x1 = prevCmd is 'C' or 'c' or 'S' or 's' ? 2.0 * curX - lastCubicX : curX;
                    double y1 = prevCmd is 'C' or 'c' or 'S' or 's' ? 2.0 * curY - lastCubicY : curY;
                    if (cmd == 's') { x2 += curX; y2 += curY; x += curX; y += curY; }
                    pathOps.Append(CultureInfo.InvariantCulture, $"{Fmt(x1)} {Fmt(y1)} {Fmt(x2)} {Fmt(y2)} {Fmt(x)} {Fmt(y)} c ");
                    TrackPt(x1, y1); TrackPt(x2, y2); TrackPt(x, y);
                    lastCubicX = x2; lastCubicY = y2; curX = x; curY = y;
                    hasOps = true;
                    break;
                }
                case 'Q':
                case 'q':
                {
                    if (!TryReadNumber(d, ref pos, out double qx) || !TryReadNumber(d, ref pos, out double qy) ||
                        !TryReadNumber(d, ref pos, out double x) || !TryReadNumber(d, ref pos, out double y)) { abortPath = true; break; }
                    if (cmd == 'q') { qx += curX; qy += curY; x += curX; y += curY; }
                    double c1x = curX + (2.0 / 3.0) * (qx - curX), c1y = curY + (2.0 / 3.0) * (qy - curY);
                    double c2x = x + (2.0 / 3.0) * (qx - x), c2y = y + (2.0 / 3.0) * (qy - y);
                    pathOps.Append(CultureInfo.InvariantCulture, $"{Fmt(c1x)} {Fmt(c1y)} {Fmt(c2x)} {Fmt(c2y)} {Fmt(x)} {Fmt(y)} c ");
                    TrackPt(c1x, c1y); TrackPt(c2x, c2y); TrackPt(x, y);
                    lastQuadX = qx; lastQuadY = qy; curX = x; curY = y;
                    hasOps = true;
                    break;
                }
                case 'T':
                case 't':
                {
                    if (!TryReadNumber(d, ref pos, out double x) || !TryReadNumber(d, ref pos, out double y)) { abortPath = true; break; }
                    double qx = prevCmd is 'Q' or 'q' or 'T' or 't' ? 2.0 * curX - lastQuadX : curX;
                    double qy = prevCmd is 'Q' or 'q' or 'T' or 't' ? 2.0 * curY - lastQuadY : curY;
                    if (cmd == 't') { x += curX; y += curY; }
                    double c1x = curX + (2.0 / 3.0) * (qx - curX), c1y = curY + (2.0 / 3.0) * (qy - curY);
                    double c2x = x + (2.0 / 3.0) * (qx - x), c2y = y + (2.0 / 3.0) * (qy - y);
                    pathOps.Append(CultureInfo.InvariantCulture, $"{Fmt(c1x)} {Fmt(c1y)} {Fmt(c2x)} {Fmt(c2y)} {Fmt(x)} {Fmt(y)} c ");
                    TrackPt(c1x, c1y); TrackPt(c2x, c2y); TrackPt(x, y);
                    lastQuadX = qx; lastQuadY = qy; curX = x; curY = y;
                    hasOps = true;
                    break;
                }
                case 'Z':
                case 'z':
                {
                    pathOps.Append("h ");
                    curX = startX; curY = startY;
                    hasOps = true;
                    cmd = '\0';
                    break;
                }
                case 'A':
                case 'a':
                {
                    if (!TryReadNumber(d, ref pos, out double rx) || !TryReadNumber(d, ref pos, out double ry) ||
                        !TryReadNumber(d, ref pos, out double rotDeg) || !TryReadSvgFlag(d, ref pos, out bool largeArc) ||
                        !TryReadSvgFlag(d, ref pos, out bool sweep) || !TryReadNumber(d, ref pos, out double x) ||
                        !TryReadNumber(d, ref pos, out double y)) { abortPath = true; break; }
                    if (cmd == 'a') { x += curX; y += curY; }
                    AppendSvgEllipticalArcCubics(pathOps, curX, curY, rx, ry, rotDeg, largeArc, sweep, x, y);
                    TrackPt(curX, curY); TrackPt(x, y);
                    curX = x; curY = y;
                    hasOps = true;
                    break;
                }
                default:
                    abortPath = true;
                    break;
            }

            prevCmd = cmd;
        }

        if (!hasOps) return;
        double bx = double.IsFinite(minX) ? minX : 0.0;
        double by = double.IsFinite(minY) ? minY : 0.0;
        double bw = double.IsFinite(maxX) && double.IsFinite(minX) ? Math.Max(1.0, maxX - minX) : 100.0;
        double bh = double.IsFinite(maxY) && double.IsFinite(minY) ? Math.Max(1.0, maxY - minY) : 100.0;
        EmitPathWithAdvancedFill(sb, paint, pathOps.ToString(), bx, by, bw, bh);
    }

    private static void EmitPathWithPaint(StringBuilder sb, string pathOps, SvgPaintState paint)
    {
        bool separateFillAndStroke =
            paint.FillHex is not null &&
            paint.StrokeHex is not null &&
            t_svgCtx is { RegisterOpacity: not null } &&
            Math.Abs(t_svgCtx.ActiveFillOpacity - t_svgCtx.ActiveStrokeOpacity) > 0.005;

        if (separateFillAndStroke)
        {
            SvgPaintState fillOnly = paint with { StrokeHex = null };
            sb.Append("q ");
            AppendPaintOps(sb, fillOnly);
            sb.Append(pathOps);
            AppendDrawFinishOp(sb, fillOnly);

            SvgPaintState strokeOnly = paint with { FillHex = null };
            sb.Append("q ");
            AppendPaintOps(sb, strokeOnly);
            sb.Append(pathOps);
            AppendDrawFinishOp(sb, strokeOnly);
            return;
        }

        sb.Append("q ");
        AppendPaintOps(sb, paint);
        sb.Append(pathOps);
        AppendDrawFinishOp(sb, paint);
    }

    private static void AppendPaintOps(StringBuilder sb, SvgPaintState paint)
    {
        if (paint.FillHex is not null)
        {
            if (t_svgCtx is { ActiveFillOpacity: < 0.995, RegisterOpacity: { } regFillOp })
                sb.Append(regFillOp(t_svgCtx.ActiveFillOpacity)).Append(" gs ");
            sb.Append(PdfWriterEngine.FormatColorOp(paint.FillHex, false)).Append(' ');
        }
        if (paint.StrokeHex is not null)
        {
            if (t_svgCtx is { ActiveStrokeOpacity: < 0.995, RegisterOpacity: { } regStrokeOp })
                sb.Append(regStrokeOp(t_svgCtx.ActiveStrokeOpacity)).Append(" gs ");
            sb.Append(Fmt(Math.Max(0.1, paint.StrokeWidth))).Append(" w ").Append(PdfWriterEngine.FormatColorOp(paint.StrokeHex, true)).Append(' ');
            if (t_svgCtx is not null)
                AppendStrokeExtras(sb);
        }
    }

    private static void AppendDrawFinishOp(StringBuilder sb, SvgPaintState paint)
    {
        string op = (paint.FillHex is not null, paint.StrokeHex is not null) switch
        {
            (true, true) => paint.EvenOdd ? "B*" : "B",
            (true, false) => paint.EvenOdd ? "f*" : "f",
            (false, true) => "S",
            _ => "n"
        };
        sb.Append(op).Append(" Q\n");
    }

    private static SvgPaintState MergePaint(XElement el, SvgPaintState parent)
    {
        string? fillAttr = GetStyleOrAttr(el, "fill");
        string? strokeAttr = GetStyleOrAttr(el, "stroke");
        string? strokeWAttr = GetStyleOrAttr(el, "stroke-width");
        string? opacityAttr = GetStyleOrAttr(el, "opacity");
        string? fillRuleAttr = GetStyleOrAttr(el, "fill-rule");

        string? fill = fillAttr is not null ? ParseSvgColor(fillAttr) : parent.FillHex;
        string? stroke = strokeAttr is not null ? ParseSvgColor(strokeAttr) : parent.StrokeHex;
        double strokeW = ParseDimension(strokeWAttr, parent.StrokeWidth);
        double opacity = parent.Opacity * Math.Clamp(ParseDimension(opacityAttr, 1.0), 0.0, 1.0);
        bool evenOdd = fillRuleAttr is not null
            ? string.Equals(fillRuleAttr.Trim(), "evenodd", StringComparison.OrdinalIgnoreCase)
            : parent.EvenOdd;
        return new SvgPaintState(fill, stroke, strokeW, opacity, evenOdd);
    }

    private static string? GetStyleOrAttr(XElement el, string name)
    {
        string? style = (string?)el.Attribute("style");
        if (!string.IsNullOrWhiteSpace(style))
        {
            foreach (string decl in style.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = decl.IndexOf(':');
                if (colon > 0 && decl.AsSpan(0, colon).Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
                    return decl.AsSpan(colon + 1).Trim().ToString();
            }
        }
        return (string?)el.Attribute(name);
    }

    private static string? ParseSvgColor(string raw) =>
        ParseSvgColorWithAlpha(raw, out _);

    private static string? ParseSvgColorWithAlpha(string raw, out double? parsedAlpha)
    {
        parsedAlpha = null;
        ReadOnlySpan<char> span = raw.AsSpan().Trim();
        if (span.IsEmpty || span.Equals("none", StringComparison.OrdinalIgnoreCase))
            return null;
        if (span.Equals("transparent", StringComparison.OrdinalIgnoreCase))
        {
            parsedAlpha = 0.0;
            return null;
        }
        if (span.Equals("currentColor", StringComparison.OrdinalIgnoreCase))
            return "000000";

        if ((span.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) ||
             span.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase)) &&
            span.Length > 5 && span[^1] == ')')
        {
            int open = span.IndexOf('(');
            if (TryParseSvgRgbChannels(span.Slice(open + 1, span.Length - open - 2), out int r, out int g, out int b, out double? alpha))
            {
                if (alpha.HasValue)
                {
                    parsedAlpha = alpha.Value;
                    if (parsedAlpha.Value <= 0.001) return null;
                }
                return string.Create(CultureInfo.InvariantCulture, $"{r:X2}{g:X2}{b:X2}");
            }
        }

        string str = span.ToString();
        if (NamedColors.TryGetValue(str, out string? named))
            return string.IsNullOrEmpty(named) ? null : named;

        return DocumentColor.TryNormalizeHex(str, out string norm) ? norm : null;
    }

    private static bool TryParseSvgRgbChannels(
        ReadOnlySpan<char> inner,
        out int r,
        out int g,
        out int b,
        out double? alpha)
    {
        r = 0; g = 0; b = 0; alpha = null;
        Span<double> vals = stackalloc double[4];
        Span<bool> pcts = stackalloc bool[4];
        int count = 0;
        int i = 0;
        while (i < inner.Length && count < 4)
        {
            while (i < inner.Length && (char.IsWhiteSpace(inner[i]) || inner[i] is ',' or '/'))
                i++;
            if (i >= inner.Length) break;
            int start = i;
            while (i < inner.Length && !char.IsWhiteSpace(inner[i]) && inner[i] is not (',' or '/'))
                i++;
            ReadOnlySpan<char> tok = inner.Slice(start, i - start);
            bool isPct = tok.EndsWith('%');
            ReadOnlySpan<char> numSpan = isPct ? tok[..^1] : tok;
            if (!double.TryParse(numSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v))
                return false;
            vals[count] = v;
            pcts[count] = isPct;
            count++;
        }

        if (count < 3) return false;
        r = Math.Clamp((int)Math.Round(pcts[0] ? vals[0] * 255.0 / 100.0 : vals[0]), 0, 255);
        g = Math.Clamp((int)Math.Round(pcts[1] ? vals[1] * 255.0 / 100.0 : vals[1]), 0, 255);
        b = Math.Clamp((int)Math.Round(pcts[2] ? vals[2] * 255.0 / 100.0 : vals[2]), 0, 255);
        if (count >= 4)
            alpha = Math.Clamp(pcts[3] ? vals[3] / 100.0 : vals[3], 0.0, 1.0);
        return true;
    }

    private static (double MinX, double MinY, double Width, double Height) ReadViewBox(XElement root, double fallbackW, double fallbackH)
    {
        string? vb = (string?)root.Attribute("viewBox");
        if (!string.IsNullOrWhiteSpace(vb))
        {
            List<double> nums = ParseNumberList(vb);
            if (nums.Count >= 4 && nums[2] > 0.0 && nums[3] > 0.0)
                return (nums[0], nums[1], nums[2], nums[3]);
        }

        double w = ParseDimension((string?)root.Attribute("width"), fallbackW);
        double h = ParseDimension((string?)root.Attribute("height"), fallbackH);
        return (0.0, 0.0, w > 0.0 ? w : fallbackW, h > 0.0 ? h : fallbackH);
    }

    private static void AppendSvgTransformMatrix(StringBuilder sb, string transform)
    {
        int i = 0;
        while (i < transform.Length)
        {
            while (i < transform.Length && (char.IsWhiteSpace(transform[i]) || transform[i] == ',')) i++;
            int open = transform.IndexOf('(', i);
            if (open < 0) break;
            int close = transform.IndexOf(')', open + 1);
            if (close < 0) break;

            string fn = transform[i..open].Trim();
            List<double> args = ParseNumberList(transform[(open + 1)..close]);
            if (fn.Equals("translate", StringComparison.OrdinalIgnoreCase) && args.Count >= 1)
            {
                double tx = args[0], ty = args.Count >= 2 ? args[1] : 0.0;
                sb.Append(CultureInfo.InvariantCulture, $"1 0 0 1 {Fmt(tx)} {Fmt(ty)} cm ");
            }
            else if (fn.Equals("scale", StringComparison.OrdinalIgnoreCase) && args.Count >= 1)
            {
                double sx = args[0], sy = args.Count >= 2 ? args[1] : sx;
                sb.Append(CultureInfo.InvariantCulture, $"{Fmt(sx)} 0 0 {Fmt(sy)} 0 0 cm ");
            }
            else if (fn.Equals("rotate", StringComparison.OrdinalIgnoreCase) && args.Count >= 1)
            {
                double rad = args[0] * Math.PI / 180.0;
                double cos = Math.Cos(rad), sin = Math.Sin(rad);
                if (args.Count >= 3)
                {
                    double cx = args[1], cy = args[2];
                    sb.Append(CultureInfo.InvariantCulture,
                        $"1 0 0 1 {Fmt(cx)} {Fmt(cy)} cm {Fmt(cos)} {Fmt(sin)} {Fmt(-sin)} {Fmt(cos)} 0 0 cm 1 0 0 1 {Fmt(-cx)} {Fmt(-cy)} cm ");
                }
                else
                {
                    sb.Append(CultureInfo.InvariantCulture, $"{Fmt(cos)} {Fmt(sin)} {Fmt(-sin)} {Fmt(cos)} 0 0 cm ");
                }
            }
            else if (fn.Equals("matrix", StringComparison.OrdinalIgnoreCase) && args.Count >= 6)
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $"{Fmt(args[0])} {Fmt(args[1])} {Fmt(args[2])} {Fmt(args[3])} {Fmt(args[4])} {Fmt(args[5])} cm ");
            }

            i = close + 1;
        }
    }

    private static double AttrNum(XElement el, string name, double fallback) =>
        ParseDimension((string?)el.Attribute(name), fallback);

    private static double ParseDimension(string? raw, double fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        ReadOnlySpan<char> span = raw.AsSpan().Trim();
        int end = span.Length;
        while (end > 0 && (char.IsLetter(span[end - 1]) || span[end - 1] == '%')) end--;
        return double.TryParse(span[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)
            ? v
            : fallback;
    }

    private static List<double> ParseNumberList(string s)
    {
        var list = new List<double>();
        int pos = 0;
        while (pos < s.Length)
        {
            if (TryReadNumber(s, ref pos, out double v)) list.Add(v);
            else pos++;
        }
        return list;
    }

    private static void SkipSvgSeparators(string s, ref int pos)
    {
        while (pos < s.Length && NumberDelimiters.Contains(s[pos])) pos++;
    }

    private static bool TryReadSvgFlag(string s, ref int pos, out bool flag)
    {
        SkipSvgSeparators(s, ref pos);
        flag = false;
        if (pos >= s.Length) return false;
        char c = s[pos];
        if (c == '0') { flag = false; pos++; return true; }
        if (c == '1') { flag = true; pos++; return true; }
        return false;
    }

    private static bool TryReadNumber(string s, ref int pos, out double value)
    {
        SkipSvgSeparators(s, ref pos);
        value = 0.0;
        if (pos >= s.Length) return false;

        int start = pos;
        if (s[pos] is '+' or '-') pos++;
        bool hasDigit = false, hasDot = false;
        while (pos < s.Length)
        {
            char c = s[pos];
            if (c is >= '0' and <= '9') { hasDigit = true; pos++; }
            else if (c == '.' && !hasDot) { hasDot = true; pos++; }
            else break;
        }

        if (hasDigit && pos < s.Length && s[pos] is 'e' or 'E')
        {
            int expPos = pos + 1;
            if (expPos < s.Length && s[expPos] is '+' or '-') expPos++;
            int expDigits = expPos;
            while (expPos < s.Length && s[expPos] is >= '0' and <= '9') expPos++;
            if (expPos > expDigits) pos = expPos;
        }

        return hasDigit &&
               double.TryParse(s.AsSpan(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
               double.IsFinite(value);
    }

    private static string Fmt(double v) => PdfWriterEngine.FormatNum(v);
}
