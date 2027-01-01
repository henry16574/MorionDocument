using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Pdf.Layout;

internal static partial class PdfSvgVectorRenderer
{
    private const int MaxUseRecursionDepth = 8;
    private const int MaxPatternRecursionDepth = 4;
    private const int MaxPatternTilesPerAxis = 64;

    private static string StripCssComments(string css)
    {
        if (!css.Contains("/*", StringComparison.Ordinal))
            return css;

        var sb = new StringBuilder(css.Length);
        int i = 0;
        while (i < css.Length)
        {
            int start = css.IndexOf("/*", i, StringComparison.Ordinal);
            if (start < 0)
            {
                sb.Append(css, i, css.Length - i);
                break;
            }
            sb.Append(css, i, start - i);
            int end = css.IndexOf("*/", start + 2, StringComparison.Ordinal);
            if (end < 0) break;
            i = end + 2;
        }
        return sb.ToString();
    }

    private static string? LookupCssSelectorAttribute(XElement el, string name, SvgAdvancedContext ctx)
    {
        string? bestValue = null;
        int bestIds = -1, bestClasses = -1, bestTags = -1, bestOrder = -1;
        int order = 0;

        foreach (KeyValuePair<string, Dictionary<string, string>> kv in ctx.CssRules)
        {
            order++;
            if (!kv.Value.TryGetValue(name, out string? val))
                continue;

            if (!MatchesSvgCssSelector(el, kv.Key, out int ids, out int classes, out int tags))
                continue;

            bool higher =
                ids > bestIds ||
                (ids == bestIds && classes > bestClasses) ||
                (ids == bestIds && classes == bestClasses && tags > bestTags) ||
                (ids == bestIds && classes == bestClasses && tags == bestTags && order >= bestOrder);

            if (higher)
            {
                bestIds = ids;
                bestClasses = classes;
                bestTags = tags;
                bestOrder = order;
                bestValue = val;
            }
        }

        return bestValue;
    }

    private static bool MatchesSvgCssSelector(XElement el, string selector, out int ids, out int classes, out int tags)
    {
        ids = 0; classes = 0; tags = 0;
        string normalized = selector.Replace(">", " > ", StringComparison.Ordinal);
        string[] tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0) return false;

        var parts = new List<(string Compound, bool DirectChild)>(tokens.Length);
        bool nextDirect = false;
        foreach (string tok in tokens)
        {
            if (tok == ">") { nextDirect = true; continue; }
            if (tok is "+" or "~" || tok.Contains(':', StringComparison.Ordinal))
                return false;
            parts.Add((tok, nextDirect));
            nextDirect = false;
        }
        if (parts.Count == 0) return false;

        int idx = parts.Count - 1;
        if (!MatchesSvgCompound(el, parts[idx].Compound, out int i0, out int c0, out int t0))
            return false;
        ids += i0; classes += c0; tags += t0;

        XElement? ancestor = el.Parent;
        while (idx > 0)
        {
            bool direct = parts[idx].DirectChild;
            idx--;
            string target = parts[idx].Compound;

            if (direct)
            {
                if (ancestor is null || !MatchesSvgCompound(ancestor, target, out int ii, out int cc, out int tt))
                    return false;
                ids += ii; classes += cc; tags += tt;
                ancestor = ancestor.Parent;
            }
            else
            {
                bool matched = false;
                while (ancestor is not null)
                {
                    if (MatchesSvgCompound(ancestor, target, out int ii, out int cc, out int tt))
                    {
                        ids += ii; classes += cc; tags += tt;
                        ancestor = ancestor.Parent;
                        matched = true;
                        break;
                    }
                    ancestor = ancestor.Parent;
                }
                if (!matched) return false;
            }
        }

        return true;
    }

    private static bool MatchesSvgCompound(XElement el, string compound, out int ids, out int classes, out int tags)
    {
        ids = 0; classes = 0; tags = 0;
        if (string.IsNullOrEmpty(compound)) return false;

        string? elId = ((string?)el.Attribute("id"))?.Trim();
        string? elCls = (string?)el.Attribute("class");
        int i = 0;
        while (i < compound.Length)
        {
            char prefix = compound[i];
            if (prefix is '#' or '.')
            {
                i++;
                int start = i;
                while (i < compound.Length && compound[i] is not ('#' or '.')) i++;
                string ident = compound[start..i];
                if (ident.Length == 0) return false;

                if (prefix == '#')
                {
                    if (!string.Equals(elId, ident, StringComparison.OrdinalIgnoreCase))
                        return false;
                    ids++;
                }
                else
                {
                    if (!ElementHasClass(elCls, ident))
                        return false;
                    classes++;
                }
            }
            else
            {
                int start = i;
                while (i < compound.Length && compound[i] is not ('#' or '.')) i++;
                string tag = compound[start..i];
                if (tag != "*")
                {
                    if (!string.Equals(el.Name.LocalName, tag, StringComparison.OrdinalIgnoreCase))
                        return false;
                    tags++;
                }
            }
        }
        return true;
    }

    private static bool ElementHasClass(string? classAttr, string targetClass)
    {
        if (string.IsNullOrWhiteSpace(classAttr)) return false;
        foreach (string tok in classAttr.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(tok.Trim(), targetClass, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static void RegisterPatternElement(XElement el, string id, SvgAdvancedContext ctx)
    {
        (double w, bool wPct) = ParsePatternDimension((string?)el.Attribute("width"), 0.0);
        (double h, bool hPct) = ParsePatternDimension((string?)el.Attribute("height"), 0.0);
        if (!double.IsFinite(w) || !double.IsFinite(h) || !(w > 0.0) || !(h > 0.0)) return;

        (double x, bool xPct) = ParsePatternDimension((string?)el.Attribute("x"), 0.0);
        (double y, bool yPct) = ParsePatternDimension((string?)el.Attribute("y"), 0.0);
        if (!double.IsFinite(x)) x = 0.0;
        if (!double.IsFinite(y)) y = 0.0;

        bool userSpace = string.Equals(
            (string?)el.Attribute("patternUnits"),
            "userSpaceOnUse",
            StringComparison.OrdinalIgnoreCase);

        ctx.Patterns[id] = new SvgPatternDef(
            Element: el,
            X: x,
            Y: y,
            Width: w,
            Height: h,
            UserSpaceOnUse: userSpace,
            WidthIsPercent: wPct,
            HeightIsPercent: hPct,
            XIsPercent: xPct,
            YIsPercent: yPct);
    }

    private static (double Value, bool IsPercent) ParsePatternDimension(string? raw, double fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (fallback, false);
        string t = raw.Trim();
        if (t.EndsWith('%'))
        {
            return double.TryParse(t[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double pct) &&
                   double.IsFinite(pct)
                ? (pct / 100.0, true)
                : (fallback, false);
        }
        return (ParseDimension(t, fallback), false);
    }

    private static void EmitUseOrSymbolElement(
        StringBuilder sb,
        XElement useEl,
        SvgPaintState paint,
        Func<double, string>? registerOpacity)
    {
        if (t_svgCtx is null || t_svgCtx.UseRecursionDepth >= MaxUseRecursionDepth)
            return;

        string? href = (string?)useEl.Attribute("href")
            ?? (string?)useEl.Attribute(XName.Get("href", "http://www.w3.org/1999/xlink"));
        if (string.IsNullOrWhiteSpace(href) || !href.StartsWith('#'))
            return;

        string id = href[1..].Trim();
        if (!t_svgCtx.ElementsById.TryGetValue(id, out XElement? target))
            return;

        double ux = AttrNum(useEl, "x", 0.0);
        double uy = AttrNum(useEl, "y", 0.0);
        double uw = AttrNum(useEl, "width", 0.0);
        double uh = AttrNum(useEl, "height", 0.0);

        t_svgCtx.UseRecursionDepth++;
        sb.Append("q ");
        if (Math.Abs(ux) > 0.001 || Math.Abs(uy) > 0.001)
            sb.Append(CultureInfo.InvariantCulture, $"1 0 0 1 {Fmt(ux)} {Fmt(uy)} cm ");

        try
        {
            if (target.Name.LocalName == "symbol")
            {
                (double vbX, double vbY, double vbW, double vbH) = ReadViewBox(
                    target,
                    uw > 0.0 ? uw : 100.0,
                    uh > 0.0 ? uh : 100.0);
                if (vbW > 0.0 && vbH > 0.0 && uw > 0.0 && uh > 0.0)
                {
                    double sx = uw / vbW;
                    double sy = uh / vbH;
                    sb.Append(CultureInfo.InvariantCulture,
                        $"{Fmt(sx)} 0 0 {Fmt(sy)} {Fmt(-vbX * sx)} {Fmt(-vbY * sy)} cm\n");
                }
                else
                {
                    sb.Append('\n');
                }

                SvgPaintState symPaint = MergePaintAdvanced(target, paint);
                foreach (XElement child in target.Elements())
                    RenderElement(sb, child, symPaint with { Opacity = 1.0 }, registerOpacity);
            }
            else
            {
                sb.Append('\n');
                RenderElement(sb, target, paint, registerOpacity);
            }
        }
        finally
        {
            sb.Append("Q\n");
            t_svgCtx.UseRecursionDepth--;
        }
    }

    private static bool TryEmitPatternFill(
        StringBuilder sb,
        string pathOps,
        SvgPaintState paint,
        double bx,
        double by,
        double bw,
        double bh)
    {
        if (t_svgCtx?.ActiveFillPatternId is not string patId ||
            !t_svgCtx.Patterns.TryGetValue(patId, out SvgPatternDef? pat) ||
            bw <= 0.0 || bh <= 0.0)
        {
            return false;
        }

        double tileW = (pat.WidthIsPercent || (!pat.UserSpaceOnUse && pat.Width <= 1.0))
            ? Math.Max(1.0, pat.Width * bw)
            : pat.Width;
        double tileH = (pat.HeightIsPercent || (!pat.UserSpaceOnUse && pat.Height <= 1.0))
            ? Math.Max(1.0, pat.Height * bh)
            : pat.Height;
        double patOffX = (pat.XIsPercent || (!pat.UserSpaceOnUse && Math.Abs(pat.X) <= 1.0 && pat.X != 0.0))
            ? pat.X * bw
            : pat.X;
        double patOffY = (pat.YIsPercent || (!pat.UserSpaceOnUse && Math.Abs(pat.Y) <= 1.0 && pat.Y != 0.0))
            ? pat.Y * bh
            : pat.Y;

        if (tileW <= 0.1 || tileH <= 0.1) return false;

        if (t_svgCtx.ActivePatternIds.Count >= MaxPatternRecursionDepth ||
            !t_svgCtx.ActivePatternIds.Add(patId))
        {
            return false;
        }

        int cols = Math.Clamp((int)Math.Ceiling(bw / tileW), 1, MaxPatternTilesPerAxis);
        int rows = Math.Clamp((int)Math.Ceiling(bh / tileH), 1, MaxPatternTilesPerAxis);

        string? prevPat = t_svgCtx.ActiveFillPatternId;
        t_svgCtx.ActiveFillPatternId = null;

        sb.Append("q ").Append(pathOps).Append(paint.EvenOdd ? "W* n\n" : "W n\n");
        try
        {
            var tilePaint = new SvgPaintState("000000", null, 1.0, 1.0, EvenOdd: false);
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    double tx = bx + patOffX + c * tileW;
                    double ty = by + patOffY + r * tileH;
                    sb.Append(CultureInfo.InvariantCulture, $"q 1 0 0 1 {Fmt(tx)} {Fmt(ty)} cm\n");
                    foreach (XElement child in pat.Element.Elements())
                        RenderElement(sb, child, tilePaint, t_svgCtx.RegisterOpacity);
                    sb.Append("Q\n");
                }
            }
        }
        finally
        {
            t_svgCtx.ActiveFillPatternId = prevPat;
            t_svgCtx.ActivePatternIds.Remove(patId);
            sb.Append("Q\n");
        }

        if (paint.StrokeHex is not null)
        {
            sb.Append("q ");
            AppendPaintOps(sb, paint with { FillHex = null });
            sb.Append(pathOps).Append("S Q\n");
        }

        return true;
    }

    internal sealed record SvgPatternDef(
        XElement Element,
        double X,
        double Y,
        double Width,
        double Height,
        bool UserSpaceOnUse,
        bool WidthIsPercent = false,
        bool HeightIsPercent = false,
        bool XIsPercent = false,
        bool YIsPercent = false);
}
