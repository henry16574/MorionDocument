using System;
using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace Morion.Document.Media;

/// <summary>
/// Generates raster PNG fallbacks for embedded SVG graphics in Word and PowerPoint packages,
/// delegating to <see cref="DocumentGraphicsRegistry.SvgRasterizerProvider"/> when available and
/// falling back to a pure-managed basic SVG primitive rasterizer before using a clean placeholder card.
/// </summary>
internal static class OoxmlSvgFallbackRenderer
{
    public static byte[] BuildSvgFallbackPng(byte[]? svgBytes, int widthPx, int heightPx)
    {
        const int maxDim = 480;
        const int minDim = 32;
        int safeW = Math.Max(1, widthPx);
        int safeH = Math.Max(1, heightPx);
        double scale = Math.Min(1.0, (double)maxDim / Math.Max(safeW, safeH));
        int w = Math.Clamp((int)Math.Round(safeW * scale), minDim, maxDim);
        int h = Math.Clamp((int)Math.Round(safeH * scale), minDim, maxDim);
        if (safeW >= safeH)
        {
            h = Math.Clamp((int)Math.Round(w * ((double)safeH / safeW)), minDim, maxDim);
        }
        else
        {
            w = Math.Clamp((int)Math.Round(h * ((double)safeW / safeH)), minDim, maxDim);
        }

        if (svgBytes is { Length: > 0 })
        {
            if (DocumentGraphicsRegistry.SvgRasterizerProvider is { } provider &&
                provider.TryRasterizeToPng(svgBytes, w, h, out byte[]? rasterPng))
            {
                return rasterPng;
            }

            if (TryRasterizeBasicSvgToPng(svgBytes, w, h, out byte[]? basicPng))
            {
                return basicPng;
            }
        }

        return BuildPlaceholderCardPng(w, h);
    }

    private static byte[] BuildPlaceholderCardPng(int w, int h)
    {
        byte[] rgba = new byte[w * h * 4];
        int barH = Math.Max(3, Math.Min(10, h / 18));
        int border = Math.Max(1, Math.Min(2, Math.Min(w, h) / 48));
        int insetX = Math.Max(4, w / 10);
        int insetY = Math.Max(barH + 4, h / 5);
        int midY = h / 2;

        for (int y = 0; y < h; y++)
        {
            bool isBorderY = y < border || y >= h - border;
            bool isTopBar = y >= border && y < border + barH;
            bool isGuideRow = y >= insetY && y < h - insetY && (y == midY || (h >= 64 && y == midY - 1));
            int rowOff = y * w * 4;
            for (int x = 0; x < w; x++)
            {
                bool isBorderX = x < border || x >= w - border;
                int idx = rowOff + x * 4;
                if (isBorderX || isBorderY)
                {
                    rgba[idx] = 0xCB; rgba[idx + 1] = 0xD5; rgba[idx + 2] = 0xE1; rgba[idx + 3] = 0xFF;
                }
                else if (isTopBar)
                {
                    rgba[idx] = 0x0F; rgba[idx + 1] = 0x6C; rgba[idx + 2] = 0xBD; rgba[idx + 3] = 0xFF;
                }
                else if (isGuideRow && x >= insetX && x < w - insetX)
                {
                    rgba[idx] = 0x94; rgba[idx + 1] = 0xA3; rgba[idx + 2] = 0xB8; rgba[idx + 3] = 0xFF;
                }
                else
                {
                    rgba[idx] = 0xF8; rgba[idx + 1] = 0xFA; rgba[idx + 2] = 0xFC; rgba[idx + 3] = 0xFF;
                }
            }
        }

        return PureManagedImageCodec.EncodePngOrManagedFallback(new DecodedRgbaImage(w, h, rgba, HasNonOpaqueAlpha: false));
    }

    private static bool TryRasterizeBasicSvgToPng(byte[] svgBytes, int w, int h, out byte[] pngBytes)
    {
        pngBytes = Array.Empty<byte>();
        try
        {
            XDocument doc = SvgMediaHelper.LoadSecureSvgXDocument(svgBytes);
            XElement? root = doc.Root;
            if (root is null || !string.Equals(root.Name.LocalName, "svg", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            double vbX = 0, vbY = 0, vbW = w, vbH = h;
            string? viewBox = (string?)root.Attribute("viewBox");
            if (!string.IsNullOrWhiteSpace(viewBox))
            {
                string[] parts = viewBox.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 4 &&
                    double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x0) &&
                    double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y0) &&
                    double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double vw) &&
                    double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double vh) &&
                    double.IsFinite(x0) && double.IsFinite(y0) && double.IsFinite(vw) && double.IsFinite(vh) &&
                    vw > 0 && vh > 0)
                {
                    vbX = x0; vbY = y0; vbW = vw; vbH = vh;
                }
            }
            else
            {
                if (TryParseSvgLength((string?)root.Attribute("width"), vbW, out double sw) && sw > 0) vbW = sw;
                if (TryParseSvgLength((string?)root.Attribute("height"), vbH, out double sh) && sh > 0) vbH = sh;
            }

            double sx = w / vbW;
            double sy = h / vbH;
            byte[] rgba = new byte[w * h * 4];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i] = 0xFF; rgba[i + 1] = 0xFF; rgba[i + 2] = 0xFF; rgba[i + 3] = 0xFF;
            }

            bool drewAny = false;
            var renderableElements = new List<XElement>();
            CollectRenderableSvgElements(root, renderableElements, depth: 0);
            foreach (XElement el in renderableElements)
            {
                string local = el.Name.LocalName.ToLowerInvariant();
                if (local is not ("rect" or "circle" or "ellipse" or "line" or "polygon" or "polyline"))
                {
                    continue;
                }

                byte fr = 0, fg = 0, fb = 0;
                bool hasFill = local != "line" && TryParseSvgRgb(el, "fill", out fr, out fg, out fb);
                bool hasStroke = TryParseSvgRgb(el, "stroke", out byte sr, out byte sg, out byte sb);
                if (!hasFill && !hasStroke) continue;

                if (local == "rect")
                {
                    _ = TryParseSvgLength((string?)el.Attribute("x"), vbW, out double rx);
                    _ = TryParseSvgLength((string?)el.Attribute("y"), vbH, out double ry);
                    if (!TryParseSvgLength((string?)el.Attribute("width"), vbW, out double rw) ||
                        !TryParseSvgLength((string?)el.Attribute("height"), vbH, out double rh) || rw <= 0 || rh <= 0)
                    {
                        continue;
                    }

                    int x0 = ClampDoubleToInt(Math.Floor((rx - vbX) * sx), 0, w);
                    int y0 = ClampDoubleToInt(Math.Floor((ry - vbY) * sy), 0, h);
                    int x1 = ClampDoubleToInt(Math.Ceiling((rx + rw - vbX) * sx), 0, w);
                    int y1 = ClampDoubleToInt(Math.Ceiling((ry + rh - vbY) * sy), 0, h);
                    if (x1 <= x0 || y1 <= y0) continue;

                    if (hasFill)
                    {
                        for (int py = y0; py < y1; py++)
                        {
                            int rowOff = py * w * 4;
                            for (int px = x0; px < x1; px++)
                            {
                                int idx = rowOff + px * 4;
                                rgba[idx] = fr; rgba[idx + 1] = fg; rgba[idx + 2] = fb; rgba[idx + 3] = 0xFF;
                            }
                        }
                        drewAny = true;
                    }

                    if (hasStroke)
                    {
                        for (int px = x0; px < x1; px++)
                        {
                            SetPixelSafe(rgba, w, h, px, y0, sr, sg, sb);
                            SetPixelSafe(rgba, w, h, px, y1 - 1, sr, sg, sb);
                        }
                        for (int py = y0; py < y1; py++)
                        {
                            SetPixelSafe(rgba, w, h, x0, py, sr, sg, sb);
                            SetPixelSafe(rgba, w, h, x1 - 1, py, sr, sg, sb);
                        }
                        drewAny = true;
                    }
                }
                else if (local is "circle" or "ellipse")
                {
                    _ = TryParseSvgLength((string?)el.Attribute("cx"), vbW, out double cx);
                    _ = TryParseSvgLength((string?)el.Attribute("cy"), vbH, out double cy);
                    double radX = 0, radY = 0;
                    if (local == "circle")
                    {
                        if (!TryParseSvgLength((string?)el.Attribute("r"), Math.Min(vbW, vbH), out double r) || r <= 0) continue;
                        radX = radY = r;
                    }
                    else
                    {
                        if (!TryParseSvgLength((string?)el.Attribute("rx"), vbW, out radX) ||
                            !TryParseSvgLength((string?)el.Attribute("ry"), vbH, out radY) || radX <= 0 || radY <= 0)
                        {
                            continue;
                        }
                    }

                    double pcx = (cx - vbX) * sx;
                    double pcy = (cy - vbY) * sy;
                    double prx = Math.Max(0.5, radX * sx);
                    double pry = Math.Max(0.5, radY * sy);
                    if (!double.IsFinite(pcx) || !double.IsFinite(pcy) || !double.IsFinite(prx) || !double.IsFinite(pry)) continue;
                    if (pcx + prx + 1 < 0 || pcx - prx - 1 > w || pcy + pry + 1 < 0 || pcy - pry - 1 > h) continue;
                    int x0 = ClampDoubleToInt(Math.Floor(pcx - prx - 1), 0, w - 1);
                    int y0 = ClampDoubleToInt(Math.Floor(pcy - pry - 1), 0, h - 1);
                    int x1 = ClampDoubleToInt(Math.Ceiling(pcx + prx + 1), 0, w - 1);
                    int y1 = ClampDoubleToInt(Math.Ceiling(pcy + pry + 1), 0, h - 1);
                    for (int py = y0; py <= y1; py++)
                    {
                        double dy = (py + 0.5 - pcy) / pry;
                        for (int px = x0; px <= x1; px++)
                        {
                            double dx = (px + 0.5 - pcx) / prx;
                            double d2 = dx * dx + dy * dy;
                            if (hasFill && d2 <= 1.0)
                            {
                                SetPixelSafe(rgba, w, h, px, py, fr, fg, fb);
                                drewAny = true;
                            }
                            else if (hasStroke && d2 >= 0.75 && d2 <= 1.15)
                            {
                                SetPixelSafe(rgba, w, h, px, py, sr, sg, sb);
                                drewAny = true;
                            }
                        }
                    }
                }
                else if (local == "line" && hasStroke)
                {
                    _ = TryParseSvgLength((string?)el.Attribute("x1"), vbW, out double lx1);
                    _ = TryParseSvgLength((string?)el.Attribute("y1"), vbH, out double ly1);
                    _ = TryParseSvgLength((string?)el.Attribute("x2"), vbW, out double lx2);
                    _ = TryParseSvgLength((string?)el.Attribute("y2"), vbH, out double ly2);
                    DrawLineSafe(rgba, w, h, (lx1 - vbX) * sx, (ly1 - vbY) * sy, (lx2 - vbX) * sx, (ly2 - vbY) * sy, sr, sg, sb);
                    drewAny = true;
                }
                else if (local is "polygon" or "polyline")
                {
                    string? ptsRaw = (string?)el.Attribute("points");
                    if (string.IsNullOrWhiteSpace(ptsRaw)) continue;
                    string[] nums = ptsRaw.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
                    if (nums.Length < 4) continue;
                    int ptCount = nums.Length / 2;
                    var pxPts = new (double X, double Y)[ptCount];
                    bool validPts = true;
                    for (int pi = 0; pi < ptCount; pi++)
                    {
                        if (!double.TryParse(nums[pi * 2], NumberStyles.Float, CultureInfo.InvariantCulture, out double vx) ||
                            !double.TryParse(nums[pi * 2 + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double vy) ||
                            !double.IsFinite(vx) || !double.IsFinite(vy))
                        {
                            validPts = false;
                            break;
                        }
                        pxPts[pi] = ((vx - vbX) * sx, (vy - vbY) * sy);
                    }
                    if (!validPts) continue;

                    if (local == "polygon" && hasFill && ptCount >= 3)
                    {
                        FillPolygon(rgba, w, h, pxPts, fr, fg, fb);
                        drewAny = true;
                    }

                    if (hasStroke || (local == "polyline" && hasFill))
                    {
                        byte lr = hasStroke ? sr : fr;
                        byte lg = hasStroke ? sg : fg;
                        byte lb = hasStroke ? sb : fb;
                        for (int pi = 0; pi < ptCount - 1; pi++)
                        {
                            DrawLineSafe(rgba, w, h, pxPts[pi].X, pxPts[pi].Y, pxPts[pi + 1].X, pxPts[pi + 1].Y, lr, lg, lb);
                        }
                        if (local == "polygon" && ptCount >= 3)
                        {
                            DrawLineSafe(rgba, w, h, pxPts[^1].X, pxPts[^1].Y, pxPts[0].X, pxPts[0].Y, lr, lg, lb);
                        }
                        drewAny = true;
                    }
                }
            }

            if (!drewAny) return false;
            pngBytes = PureManagedImageCodec.EncodePngOrManagedFallback(new DecodedRgbaImage(w, h, rgba, HasNonOpaqueAlpha: false));
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            return false;
        }
    }

    private static void DrawLineSafe(byte[] rgba, int w, int h, double x1, double y1, double x2, double y2, byte r, byte g, byte b)
    {
        if (!double.IsFinite(x1) || !double.IsFinite(y1) || !double.IsFinite(x2) || !double.IsFinite(y2)) return;
        long px1 = (long)Math.Clamp(Math.Round(x1), -w * 4.0, w * 5.0);
        long py1 = (long)Math.Clamp(Math.Round(y1), -h * 4.0, h * 5.0);
        long px2 = (long)Math.Clamp(Math.Round(x2), -w * 4.0, w * 5.0);
        long py2 = (long)Math.Clamp(Math.Round(y2), -h * 4.0, h * 5.0);
        long steps = Math.Clamp(Math.Max(Math.Abs(px2 - px1), Math.Abs(py2 - py1)), 1L, Math.Max(w, h) * 8L);
        for (long s = 0; s <= steps; s++)
        {
            int px = (int)(px1 + ((px2 - px1) * s / steps));
            int py = (int)(py1 + ((py2 - py1) * s / steps));
            SetPixelSafe(rgba, w, h, px, py, r, g, b);
        }
    }

    private static void FillPolygon(byte[] rgba, int w, int h, (double X, double Y)[] pts, byte r, byte g, byte b)
    {
        double minY = pts[0].Y, maxY = pts[0].Y;
        for (int i = 1; i < pts.Length; i++)
        {
            if (pts[i].Y < minY) minY = pts[i].Y;
            if (pts[i].Y > maxY) maxY = pts[i].Y;
        }

        if (!double.IsFinite(minY) || !double.IsFinite(maxY) || maxY < 0 || minY >= h) return;

        int y0 = ClampDoubleToInt(Math.Floor(minY), 0, h - 1);
        int y1 = ClampDoubleToInt(Math.Ceiling(maxY), 0, h - 1);
        var xHits = new double[pts.Length];
        for (int py = y0; py <= y1; py++)
        {
            double scanY = py + 0.5;
            int hitCount = 0;
            for (int i = 0, j = pts.Length - 1; i < pts.Length; j = i++)
            {
                if ((pts[i].Y <= scanY && pts[j].Y > scanY) || (pts[j].Y <= scanY && pts[i].Y > scanY))
                {
                    xHits[hitCount++] = pts[i].X + (scanY - pts[i].Y) / (pts[j].Y - pts[i].Y) * (pts[j].X - pts[i].X);
                }
            }

            Array.Sort(xHits, 0, hitCount);
            for (int k = 0; k + 1 < hitCount; k += 2)
            {
                int xStart = ClampDoubleToInt(Math.Ceiling(xHits[k] - 0.5), 0, w);
                int xEnd = ClampDoubleToInt(Math.Floor(xHits[k + 1] + 0.5), 0, w);
                for (int px = xStart; px < xEnd; px++)
                {
                    SetPixelSafe(rgba, w, h, px, py, r, g, b);
                }
            }
        }
    }

    private static void CollectRenderableSvgElements(XElement container, List<XElement> output, int depth)
    {
        if (depth >= 64) return;
        foreach (XElement child in container.Elements())
        {
            string local = child.Name.LocalName;
            if (IsNonRenderedSvgContainer(local) ||
                string.Equals(((string?)child.Attribute("display"))?.Trim(), "none", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            output.Add(child);
            if (child.HasElements)
            {
                CollectRenderableSvgElements(child, output, depth + 1);
            }
        }
    }

    private static bool IsNonRenderedSvgContainer(string localName) =>
        localName.Equals("defs", StringComparison.OrdinalIgnoreCase) ||
        localName.Equals("clipPath", StringComparison.OrdinalIgnoreCase) ||
        localName.Equals("mask", StringComparison.OrdinalIgnoreCase) ||
        localName.Equals("pattern", StringComparison.OrdinalIgnoreCase) ||
        localName.Equals("symbol", StringComparison.OrdinalIgnoreCase) ||
        localName.Equals("marker", StringComparison.OrdinalIgnoreCase) ||
        localName.Equals("style", StringComparison.OrdinalIgnoreCase) ||
        localName.Equals("title", StringComparison.OrdinalIgnoreCase) ||
        localName.Equals("desc", StringComparison.OrdinalIgnoreCase) ||
        localName.Equals("metadata", StringComparison.OrdinalIgnoreCase) ||
        localName.Equals("linearGradient", StringComparison.OrdinalIgnoreCase) ||
        localName.Equals("radialGradient", StringComparison.OrdinalIgnoreCase) ||
        localName.Equals("filter", StringComparison.OrdinalIgnoreCase);

    private static int ClampDoubleToInt(double value, int min, int max)
    {
        if (!double.IsFinite(value))
        {
            return double.IsPositiveInfinity(value) ? max : min;
        }

        if (value <= min) return min;
        if (value >= max) return max;
        return (int)value;
    }

    private static void SetPixelSafe(byte[] rgba, int w, int h, int x, int y, byte r, byte g, byte b)
    {
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) return;
        int idx = (y * w + x) * 4;
        rgba[idx] = r; rgba[idx + 1] = g; rgba[idx + 2] = b; rgba[idx + 3] = 0xFF;
    }

    private static bool TryParseSvgLength(string? raw, double percentageBasis, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        ReadOnlySpan<char> span = raw.AsSpan().Trim();
        int numEnd = SvgMediaHelper.ScanSvgNumberEnd(span);

        if (numEnd == 0 || !double.TryParse(span[..numEnd], NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) || !double.IsFinite(parsed))
        {
            return false;
        }

        ReadOnlySpan<char> unit = span[numEnd..].Trim();
        value = unit switch
        {
            "%" => percentageBasis * (parsed / 100.0),
            "pt" or "PT" => parsed * (96.0 / 72.0),
            "pc" or "PC" => parsed * 16.0,
            "in" or "IN" => parsed * 96.0,
            "cm" or "CM" => parsed * (96.0 / 2.54),
            "mm" or "MM" => parsed * (96.0 / 25.4),
            "em" or "EM" or "rem" or "REM" => parsed * 16.0,
            _ => parsed
        };
        return true;
    }

    private static bool TryParseSvgRgb(XElement el, string propName, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        string? raw = null;
        for (XElement? cur = el; cur is not null; cur = cur.Parent)
        {
            raw = ReadElementPaintProperty(cur, propName);
            if (!string.IsNullOrWhiteSpace(raw) && !raw.Trim().Equals("inherit", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
            raw = null;
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            if (propName == "fill") { r = 0; g = 0; b = 0; return true; }
            return false;
        }

        string v = raw.Trim();
        if (v.Equals("none", StringComparison.OrdinalIgnoreCase) || v.Equals("transparent", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (v.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && v.EndsWith(')'))
        {
            string[] channels = v[4..^1].Split(',', StringSplitOptions.TrimEntries);
            if (channels.Length >= 3 &&
                TryParseRgbChannel(channels[0], out r) &&
                TryParseRgbChannel(channels[1], out g) &&
                TryParseRgbChannel(channels[2], out b))
            {
                return true;
            }
            return false;
        }
        if (v.StartsWith('#') && v.Length == 4)
        {
            v = string.Concat("#", v[1], v[1], v[2], v[2], v[3], v[3]);
        }
        if (DocumentColor.TryNormalizeHex(v, out string hex) && hex.Length == 6)
        {
            r = Convert.ToByte(hex[0..2], 16);
            g = Convert.ToByte(hex[2..4], 16);
            b = Convert.ToByte(hex[4..6], 16);
            return true;
        }
        return v.ToLowerInvariant() switch
        {
            "black" => true,
            "white" => (r = 255, g = 255, b = 255) is { },
            "red" => (r = 255, g = 0, b = 0) is { },
            "green" => (r = 0, g = 128, b = 0) is { },
            "blue" => (r = 0, g = 0, b = 255) is { },
            "orange" => (r = 255, g = 165, b = 0) is { },
            "yellow" => (r = 255, g = 255, b = 0) is { },
            "gray" or "grey" => (r = 128, g = 128, b = 128) is { },
            _ => false
        };
    }

    private static string? ReadElementPaintProperty(XElement el, string propName)
    {
        string? style = (string?)el.Attribute("style");
        if (!string.IsNullOrWhiteSpace(style))
        {
            foreach (string decl in style.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = decl.IndexOf(':');
                if (colon > 0 && decl.AsSpan(0, colon).Trim().Equals(propName, StringComparison.OrdinalIgnoreCase))
                {
                    return decl[(colon + 1)..].Trim();
                }
            }
        }

        return (string?)el.Attribute(propName);
    }

    private static bool TryParseRgbChannel(string token, out byte channel)
    {
        channel = 0;
        if (token.EndsWith('%'))
        {
            if (!double.TryParse(token.AsSpan(0, token.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct) || !double.IsFinite(pct))
                return false;
            channel = (byte)Math.Round(Math.Clamp(pct, 0.0, 100.0) * 2.55);
            return true;
        }
        if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val))
            return false;
        channel = (byte)Math.Clamp(val, 0, 255);
        return true;
    }
}
