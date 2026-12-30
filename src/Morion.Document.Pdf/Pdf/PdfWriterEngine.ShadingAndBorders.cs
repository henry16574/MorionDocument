using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Pdf;

internal static partial class PdfWriterEngine
{
    private const double CornerKappa = 0.5522847498307936;

    internal static (double R, double G, double B) HexToRgbNormalized(string hex)
    {
        string n = DocumentColor.NormalizeHex(hex);
        double r = Convert.ToInt32(n[..2], 16) / 255.0;
        double g = Convert.ToInt32(n.Substring(2, 2), 16) / 255.0;
        double b = Convert.ToInt32(n.Substring(4, 2), 16) / 255.0;
        return (r, g, b);
    }

    internal static string BuildLinearGradientShadingDict(
        double x0,
        double y0,
        double x1,
        double y1,
        IReadOnlyList<(double Offset, string Hex)> stops)
    {
        string fn = BuildGradientFunctionDict(stops);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"<< /ShadingType 2 /ColorSpace /DeviceRGB /Coords [ {FormatNum(x0)} {FormatNum(y0)} {FormatNum(x1)} {FormatNum(y1)} ] /Extend [ true true ] /Function {fn} >>");
    }

    internal static string BuildRadialGradientShadingDict(
        double fx,
        double fy,
        double fr,
        double cx,
        double cy,
        double r,
        IReadOnlyList<(double Offset, string Hex)> stops)
    {
        string fn = BuildGradientFunctionDict(stops);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"<< /ShadingType 3 /ColorSpace /DeviceRGB /Coords [ {FormatNum(fx)} {FormatNum(fy)} {FormatNum(fr)} {FormatNum(cx)} {FormatNum(cy)} {FormatNum(r)} ] /Extend [ true true ] /Function {fn} >>");
    }

    private static string BuildGradientFunctionDict(IReadOnlyList<(double Offset, string Hex)> stops)
    {
        if (stops.Count == 0)
            return "<< /FunctionType 2 /Domain [ 0 1 ] /C0 [ 0 0 0 ] /C1 [ 1 1 1 ] /N 1 >>";

        if (stops.Count == 1)
        {
            (double r, double g, double b) = HexToRgbNormalized(stops[0].Hex);
            return string.Create(
                CultureInfo.InvariantCulture,
                $"<< /FunctionType 2 /Domain [ 0 1 ] /C0 [ {FormatNum(r)} {FormatNum(g)} {FormatNum(b)} ] /C1 [ {FormatNum(r)} {FormatNum(g)} {FormatNum(b)} ] /N 1 >>");
        }

        var ordered = new List<(double Offset, int Order, string Hex)>(stops.Count);
        for (int i = 0; i < stops.Count; i++)
        {
            double rawOff = stops[i].Offset;
            double safeOff = double.IsFinite(rawOff) ? Math.Clamp(rawOff, 0.0, 1.0) : 0.0;
            ordered.Add((safeOff, i, stops[i].Hex));
        }
        ordered.Sort(static (a, b) =>
        {
            int cmp = a.Offset.CompareTo(b.Offset);
            return cmp != 0 ? cmp : a.Order.CompareTo(b.Order);
        });
        var sorted = new List<(double Offset, string Hex)>(ordered.Count + 2);
        for (int i = 0; i < ordered.Count; i++)
            sorted.Add((ordered[i].Offset, ordered[i].Hex));

        // Pad non-0 / non-1 terminal stops so [0, firstOffset] and [lastOffset, 1] hold constant boundary colors
        if (sorted[0].Offset > 0.001)
            sorted.Insert(0, (0.0, sorted[0].Hex));
        if (sorted[^1].Offset < 0.999)
            sorted.Add((1.0, sorted[^1].Hex));

        if (sorted.Count == 2)
        {
            (double r0, double g0, double b0) = HexToRgbNormalized(sorted[0].Hex);
            (double r1, double g1, double b1) = HexToRgbNormalized(sorted[1].Hex);
            return string.Create(
                CultureInfo.InvariantCulture,
                $"<< /FunctionType 2 /Domain [ 0 1 ] /C0 [ {FormatNum(r0)} {FormatNum(g0)} {FormatNum(b0)} ] /C1 [ {FormatNum(r1)} {FormatNum(g1)} {FormatNum(b1)} ] /N 1 >>");
        }

        // ISO 32000-1 §7.10.4: /FunctionType 3 /Bounds must satisfy 0 < Bounds[0] < Bounds[1] < ... < 1 strictly.
        int subFuncCount = sorted.Count - 1;
        int boundCount = subFuncCount - 1;
        const double minStep = 0.001;
        Span<double> strictBounds = boundCount <= 32 ? stackalloc double[boundCount] : new double[boundCount];
        double prevBound = 0.0;
        for (int b = 0; b < boundCount; b++)
        {
            double maxAllowed = 1.0 - (boundCount - b) * minStep;
            double rawStopOff = double.IsFinite(sorted[b + 1].Offset) ? sorted[b + 1].Offset : prevBound + minStep;
            double clamped = Math.Clamp(rawStopOff, prevBound + minStep, Math.Max(prevBound + minStep, maxAllowed));
            strictBounds[b] = clamped;
            prevBound = clamped;
        }

        var funcs = new StringBuilder();
        var bounds = new StringBuilder();
        var encode = new StringBuilder();
        for (int i = 0; i < subFuncCount; i++)
        {
            (double r0, double g0, double b0) = HexToRgbNormalized(sorted[i].Hex);
            (double r1, double g1, double b1) = HexToRgbNormalized(sorted[i + 1].Hex);
            if (i > 0) funcs.Append(' ');
            funcs.Append(CultureInfo.InvariantCulture,
                $"<< /FunctionType 2 /Domain [ 0 1 ] /C0 [ {FormatNum(r0)} {FormatNum(g0)} {FormatNum(b0)} ] /C1 [ {FormatNum(r1)} {FormatNum(g1)} {FormatNum(b1)} ] /N 1 >>");
            if (i > 0)
            {
                if (bounds.Length > 0) bounds.Append(' ');
                bounds.Append(strictBounds[i - 1].ToString("0.####", CultureInfo.InvariantCulture));
            }
            if (encode.Length > 0) encode.Append(' ');
            encode.Append("0 1");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"<< /FunctionType 3 /Domain [ 0 1 ] /Functions [ {funcs} ] /Bounds [ {bounds} ] /Encode [ {encode} ] >>");
    }

    internal static void AppendRoundedRectPathTopDown(
        StringBuilder sb,
        double pageH,
        double x,
        double yTop,
        double w,
        double h,
        double tlPt,
        double trPt,
        double brPt,
        double blPt)
    {
        double y = pageH - yTop - h;
        double maxR = Math.Max(0.0, Math.Min(w, h) * 0.49);
        double tl = Math.Clamp(tlPt, 0.0, maxR);
        double tr = Math.Clamp(trPt, 0.0, maxR);
        double br = Math.Clamp(brPt, 0.0, maxR);
        double bl = Math.Clamp(blPt, 0.0, maxR);

        if (tl <= 0.1 && tr <= 0.1 && br <= 0.1 && bl <= 0.1)
        {
            AppendNum(sb, x); sb.Append(' ');
            AppendNum(sb, y); sb.Append(' ');
            AppendNum(sb, w); sb.Append(' ');
            AppendNum(sb, h); sb.Append(" re ");
            return;
        }

        // PDF coordinates are bottom-up: y is bottom, y+h is top.
        sb.Append(CultureInfo.InvariantCulture, $"{FormatNum(x + bl)} {FormatNum(y)} m {FormatNum(x + w - br)} {FormatNum(y)} l ");
        if (br > 0.1)
        {
            double k = br * CornerKappa;
            sb.Append(CultureInfo.InvariantCulture,
                $"{FormatNum(x + w - br + k)} {FormatNum(y)} {FormatNum(x + w)} {FormatNum(y + br - k)} {FormatNum(x + w)} {FormatNum(y + br)} c ");
        }

        sb.Append(CultureInfo.InvariantCulture, $"{FormatNum(x + w)} {FormatNum(y + h - tr)} l ");
        if (tr > 0.1)
        {
            double k = tr * CornerKappa;
            sb.Append(CultureInfo.InvariantCulture,
                $"{FormatNum(x + w)} {FormatNum(y + h - tr + k)} {FormatNum(x + w - tr + k)} {FormatNum(y + h)} {FormatNum(x + w - tr)} {FormatNum(y + h)} c ");
        }

        sb.Append(CultureInfo.InvariantCulture, $"{FormatNum(x + tl)} {FormatNum(y + h)} l ");
        if (tl > 0.1)
        {
            double k = tl * CornerKappa;
            sb.Append(CultureInfo.InvariantCulture,
                $"{FormatNum(x + tl - k)} {FormatNum(y + h)} {FormatNum(x)} {FormatNum(y + h - tl + k)} {FormatNum(x)} {FormatNum(y + h - tl)} c ");
        }

        sb.Append(CultureInfo.InvariantCulture, $"{FormatNum(x)} {FormatNum(y + bl)} l ");
        if (bl > 0.1)
        {
            double k = bl * CornerKappa;
            sb.Append(CultureInfo.InvariantCulture,
                $"{FormatNum(x)} {FormatNum(y + bl - k)} {FormatNum(x + bl - k)} {FormatNum(y)} {FormatNum(x + bl)} {FormatNum(y)} c ");
        }

        sb.Append("h ");
    }

    internal static void DrawBoxShadowTopDown(
        StringBuilder sb,
        double pageH,
        double x,
        double yTop,
        double w,
        double h,
        double tl,
        double tr,
        double br,
        double bl,
        double blurPt,
        double offsetXPt,
        double offsetYPt,
        string colorHex,
        double baseOpacity,
        Func<double, string> registerOpacity)
    {
        const int layers = 5;
        double safeBlur = Math.Max(0.5, blurPt);
        double clampedBase = Math.Clamp(baseOpacity, 0.02, 0.85);
        for (int i = layers - 1; i >= 0; i--)
        {
            double frac = (i + 1) / (double)layers;
            double spread = safeBlur * frac;
            double layerOp = clampedBase * (1.0 - frac * 0.72) / (layers * 0.48);
            string gs = registerOpacity(Math.Clamp(layerOp, 0.015, 0.55));
            sb.Append(CultureInfo.InvariantCulture, $"q {gs} gs {FormatColorOp(colorHex, false)} ");
            AppendRoundedRectPathTopDown(
                sb, pageH,
                x + offsetXPt - spread * 0.5,
                yTop + offsetYPt - spread * 0.5,
                w + spread,
                h + spread,
                tl + spread * 0.4, tr + spread * 0.4, br + spread * 0.4, bl + spread * 0.4);
            sb.Append("f /GS0 gs Q\n");
        }
    }

    internal static void DrawBorderSidesTopDown(
        StringBuilder sb,
        double pageH,
        double x,
        double yTop,
        double w,
        double h,
        double topW, string? topHex,
        double rightW, string? rightHex,
        double bottomW, string? bottomHex,
        double leftW, string? leftHex,
        double tl, double tr, double br, double bl,
        double? dashLenPt,
        double? gapLenPt)
    {
        string dashOp = dashLenPt is > 0.0
            ? string.Create(CultureInfo.InvariantCulture, $"[ {FormatNum(dashLenPt.Value)} {FormatNum(gapLenPt is > 0.0 ? gapLenPt.Value : dashLenPt.Value)} ] 0 d ")
            : string.Empty;

        // If all four sides are identical and positive, stroke a single closed path so corners join cleanly.
        bool allEqual = topHex is not null &&
                        string.Equals(topHex, rightHex, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(topHex, bottomHex, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(topHex, leftHex, StringComparison.OrdinalIgnoreCase) &&
                        Math.Abs(topW - rightW) < 0.01 &&
                        Math.Abs(topW - bottomW) < 0.01 &&
                        Math.Abs(topW - leftW) < 0.01 &&
                        topW > 0.0;
        if (allEqual)
        {
            sb.Append("q ").Append(dashOp);
            AppendNum(sb, Math.Max(0.25, topW));
            sb.Append(" w ");
            AppendColorOp(sb, topHex!, true);
            sb.Append(' ');
            AppendRoundedRectPathTopDown(sb, pageH, x, yTop, w, h, tl, tr, br, bl);
            sb.Append("S Q\n");
            return;
        }

        if (topW > 0.0 && topHex is not null)
            DrawSingleSideTopDown(sb, pageH, x + tl * 0.5, yTop, x + w - tr * 0.5, yTop, topHex, topW, dashOp);
        if (rightW > 0.0 && rightHex is not null)
            DrawSingleSideTopDown(sb, pageH, x + w, yTop + tr * 0.5, x + w, yTop + h - br * 0.5, rightHex, rightW, dashOp);
        if (bottomW > 0.0 && bottomHex is not null)
            DrawSingleSideTopDown(sb, pageH, x + bl * 0.5, yTop + h, x + w - br * 0.5, yTop + h, bottomHex, bottomW, dashOp);
        if (leftW > 0.0 && leftHex is not null)
            DrawSingleSideTopDown(sb, pageH, x, yTop + tl * 0.5, x, yTop + h - bl * 0.5, leftHex, leftW, dashOp);
    }

    private static void DrawSingleSideTopDown(
        StringBuilder sb, double pageH, double x1, double y1Top, double x2, double y2Top,
        string hex, double widthPt, string dashOp)
    {
        sb.Append("q ").Append(dashOp);
        AppendNum(sb, Math.Max(0.25, widthPt));
        sb.Append(" w ");
        AppendColorOp(sb, hex, true);
        sb.Append(' ');
        AppendNum(sb, x1);
        sb.Append(' ');
        AppendNum(sb, pageH - y1Top);
        sb.Append(" m ");
        AppendNum(sb, x2);
        sb.Append(' ');
        AppendNum(sb, pageH - y2Top);
        sb.Append(" l S Q\n");
    }

    internal static void DrawDashedLineTopDown(
        StringBuilder sb,
        double pageH,
        double x1,
        double y1Top,
        double x2,
        double y2Top,
        string hex,
        double widthPt,
        double? dashLenPt,
        double? gapLenPt)
    {
        string dashOp = dashLenPt is > 0.0
            ? string.Create(CultureInfo.InvariantCulture, $"[ {FormatNum(dashLenPt.Value)} {FormatNum(gapLenPt is > 0.0 ? gapLenPt.Value : dashLenPt.Value)} ] 0 d ")
            : string.Empty;
        sb.Append(CultureInfo.InvariantCulture,
            $"q {dashOp}{FormatNum(Math.Max(0.25, widthPt))} w {FormatColorOp(hex, true)} {FormatNum(x1)} {FormatNum(pageH - y1Top)} m {FormatNum(x2)} {FormatNum(pageH - y2Top)} l S Q\n");
    }
}
