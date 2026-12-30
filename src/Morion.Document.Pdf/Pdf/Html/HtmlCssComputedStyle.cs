using System;
using System.Collections.Generic;
using System.Globalization;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Styling;

namespace Morion.Document.Pdf.Html;

internal enum HtmlDisplayKind
{
    Block = 0,
    Inline = 1,
    Flex = 2,
    Grid = 3,
    Table = 4,
    ListItem = 5,
    None = 6
}

internal readonly record struct HtmlBorderSide(double WidthPt, string ColorHex, bool IsDashed);

internal readonly record struct HtmlCssBoxShadow(double OffsetXPt, double OffsetYPt, double BlurPt, string ColorHex, double Opacity);

internal readonly record struct HtmlCssGradient(
    bool IsRadial,
    string StartHex,
    string EndHex,
    double AngleDegrees,
    IReadOnlyList<(double Offset, string Hex)>? Stops = null);

internal sealed class HtmlPageConfig
{
    public double? WidthPt { get; set; }
    public double? HeightPt { get; set; }
    public double? MarginTopPt { get; set; }
    public double? MarginRightPt { get; set; }
    public double? MarginBottomPt { get; set; }
    public double? MarginLeftPt { get; set; }
}

internal sealed partial class HtmlCssComputedStyle
{
    // Box & Layout
    public HtmlDisplayKind Display { get; set; } = HtmlDisplayKind.Block;
    public bool FlexColumn { get; set; }
    public double FlexGrow { get; set; }
    public double? FlexBasisPt { get; set; }
    public double GapPt { get; set; }
    public List<(bool IsRelative, double Value)> GridTracks { get; } = [];
    public double? WidthPt { get; set; }
    public double? HeightPt { get; set; }
    public double? MaxWidthPt { get; set; }
    public double? MinHeightPt { get; set; }

    public double MarginTopPt { get; set; }
    public double MarginRightPt { get; set; }
    public double MarginBottomPt { get; set; }
    public double MarginLeftPt { get; set; }
    public bool MarginLeftAuto { get; set; }
    public bool MarginRightAuto { get; set; }
    public bool MarginAutoHorizontal => MarginLeftAuto && MarginRightAuto;

    public double PadTopPt { get; set; }
    public double PadRightPt { get; set; }
    public double PadBottomPt { get; set; }
    public double PadLeftPt { get; set; }

    public HtmlBorderSide BorderTop { get; set; }
    public HtmlBorderSide BorderRight { get; set; }
    public HtmlBorderSide BorderBottom { get; set; }
    public HtmlBorderSide BorderLeft { get; set; }

    public double RadiusTopLeftPt { get; set; }
    public double RadiusTopRightPt { get; set; }
    public double RadiusBottomRightPt { get; set; }
    public double RadiusBottomLeftPt { get; set; }

    public string? BackgroundHex { get; set; }
    public string? InlineBackgroundHex { get; set; }
    public HtmlCssGradient? BackgroundGradient { get; set; }
    public bool HasExplicitBackground { get; private set; }
    public HtmlCssBoxShadow? BoxShadow { get; set; }
    public double Opacity { get; set; } = 1.0;

    // Typography (inherited)
    public string ColorHex { get; set; } = "0F172A";
    public string? FontFamily { get; set; }
    public double FontSizePt { get; set; } = 10.5;
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Monospace { get; set; }
    public TextAlignment TextAlign { get; set; } = TextAlignment.Left;
    public double LineHeightMultiplier { get; set; } = 1.35;
    public bool Underline { get; set; }
    public bool Strikethrough { get; set; }
    public bool Overline { get; set; }
    public bool Superscript { get; set; }
    public bool Subscript { get; set; }
    public bool PreserveWhitespace { get; set; }
    public PdfTextDirection Direction { get; set; } = PdfTextDirection.Auto;

    // Pagination
    public bool PageBreakBefore { get; set; }
    public bool BreakInsideAvoid { get; set; }

    public HtmlCssComputedStyle CreateInheritedChild(double rootFontPt, string? defaultFamily) => new()
    {
        ColorHex = ColorHex,
        FontFamily = FontFamily ?? defaultFamily,
        FontSizePt = double.IsFinite(FontSizePt) && FontSizePt > 0.0 ? FontSizePt : rootFontPt,
        Bold = Bold,
        Italic = Italic,
        Monospace = Monospace,
        TextAlign = TextAlign,
        LineHeightMultiplier = LineHeightMultiplier,
        Underline = Underline,
        Strikethrough = Strikethrough,
        Overline = Overline,
        PreserveWhitespace = PreserveWhitespace,
        Direction = Direction
    };

    public void ApplyDeclaration(string property, string value, double parentFontPt, double rootFontPt, double refWidthPt)
    {
        if (string.IsNullOrWhiteSpace(property) || string.IsNullOrWhiteSpace(value))
            return;

        string prop = property.Trim().ToLowerInvariant();
        string val = value.Trim();
        int impIdx = val.IndexOf("!important", StringComparison.OrdinalIgnoreCase);
        if (impIdx >= 0) val = val[..impIdx].Trim();
        if (val.Length == 0) return;

        switch (prop)
        {
            case "display":
                Display = val.ToLowerInvariant() switch
                {
                    "none" => HtmlDisplayKind.None,
                    "inline" or "inline-block" => HtmlDisplayKind.Inline,
                    "flex" or "inline-flex" => HtmlDisplayKind.Flex,
                    "grid" or "inline-grid" => HtmlDisplayKind.Grid,
                    "table" => HtmlDisplayKind.Table,
                    "list-item" => HtmlDisplayKind.ListItem,
                    _ => HtmlDisplayKind.Block
                };
                break;
            case "flex-direction":
                FlexColumn = val.StartsWith("column", StringComparison.OrdinalIgnoreCase);
                break;
            case "flex":
                ParseFlexShorthand(val, parentFontPt, rootFontPt, refWidthPt);
                break;
            case "flex-grow":
                if (TryParseFiniteDouble(val, out double fg))
                    FlexGrow = Math.Max(0.0, fg);
                break;
            case "flex-basis":
                if (val.Equals("auto", StringComparison.OrdinalIgnoreCase) || val.Equals("content", StringComparison.OrdinalIgnoreCase))
                    FlexBasisPt = null;
                else if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double fb) && fb > 0)
                    FlexBasisPt = fb;
                break;
            case "gap":
            case "grid-gap":
                if (TryParseLengthPt(FirstToken(val), parentFontPt, rootFontPt, refWidthPt, out double g))
                    GapPt = Math.Max(0.0, g);
                break;
            case "grid-template-columns":
                ParseGridTemplateColumns(val, parentFontPt, rootFontPt, refWidthPt);
                break;
            case "width":
                if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double w) && w > 0) WidthPt = w;
                break;
            case "height":
                if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double h) && h > 0) HeightPt = h;
                break;
            case "max-width":
                if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double mw) && mw > 0) MaxWidthPt = mw;
                break;
            case "min-height":
                if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double mh) && mh >= 0) MinHeightPt = mh;
                break;
            case "margin":
                ApplyMarginShorthand(val, parentFontPt, rootFontPt, refWidthPt);
                break;
            case "margin-top":
                if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double mt)) MarginTopPt = Math.Max(0.0, mt);
                break;
            case "margin-right":
                if (string.Equals(val, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    MarginRightAuto = true;
                    MarginRightPt = 0.0;
                }
                else if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double mr))
                {
                    MarginRightAuto = false;
                    MarginRightPt = Math.Max(0.0, mr);
                }
                break;
            case "margin-bottom":
                if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double mb)) MarginBottomPt = Math.Max(0.0, mb);
                break;
            case "margin-left":
                if (string.Equals(val, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    MarginLeftAuto = true;
                    MarginLeftPt = 0.0;
                }
                else if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double ml))
                {
                    MarginLeftAuto = false;
                    MarginLeftPt = Math.Max(0.0, ml);
                }
                break;
            case "padding":
                ApplyPaddingShorthand(val, parentFontPt, rootFontPt, refWidthPt);
                break;
            case "padding-top":
                if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double pt)) PadTopPt = Math.Max(0.0, pt);
                break;
            case "padding-right":
                if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double pr)) PadRightPt = Math.Max(0.0, pr);
                break;
            case "padding-bottom":
                if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double pb)) PadBottomPt = Math.Max(0.0, pb);
                break;
            case "padding-left":
                if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double pl)) PadLeftPt = Math.Max(0.0, pl);
                break;
            case "border":
                {
                    HtmlBorderSide side = ParseBorderSide(val, parentFontPt, rootFontPt, refWidthPt);
                    BorderTop = side; BorderRight = side; BorderBottom = side; BorderLeft = side;
                }
                break;
            case "border-top":
                BorderTop = ParseBorderSide(val, parentFontPt, rootFontPt, refWidthPt);
                break;
            case "border-right":
                BorderRight = ParseBorderSide(val, parentFontPt, rootFontPt, refWidthPt);
                break;
            case "border-bottom":
                BorderBottom = ParseBorderSide(val, parentFontPt, rootFontPt, refWidthPt);
                break;
            case "border-left":
                BorderLeft = ParseBorderSide(val, parentFontPt, rootFontPt, refWidthPt);
                break;
            case "border-radius":
                ApplyBorderRadiusShorthand(val, parentFontPt, rootFontPt, refWidthPt);
                break;
            case "background":
            case "background-color":
                ApplyBackground(val);
                break;
            case "box-shadow":
                ApplyBoxShadow(val, parentFontPt, rootFontPt, refWidthPt);
                break;
            case "opacity":
                if (TryParseFiniteDouble(val, out double op))
                    Opacity = Math.Clamp(op, 0.0, 1.0);
                break;
            case "color":
                if (TryParseColor(val, out string colHex)) ColorHex = colHex;
                break;
            case "font-family":
                ApplyFontFamily(val);
                break;
            case "font-size":
                if (TryParseFontSizePt(val, parentFontPt, rootFontPt, out double fs) && double.IsFinite(fs))
                    FontSizePt = Math.Clamp(fs, 5.0, 144.0);
                break;
            case "font-weight":
                Bold = val.Equals("bold", StringComparison.OrdinalIgnoreCase) ||
                       val.Equals("bolder", StringComparison.OrdinalIgnoreCase) ||
                       (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fw) && fw >= 600);
                break;
            case "font-style":
                Italic = val.Equals("italic", StringComparison.OrdinalIgnoreCase) ||
                         val.Equals("oblique", StringComparison.OrdinalIgnoreCase);
                break;
            case "text-align":
                TextAlign = val.ToLowerInvariant() switch
                {
                    "center" => TextAlignment.Center,
                    "right" or "end" => TextAlignment.Right,
                    "justify" => TextAlignment.Justify,
                    _ => TextAlignment.Left
                };
                break;
            case "line-height":
                if (TryParseFiniteDouble(val, out double lh) && lh > 0.5)
                {
                    LineHeightMultiplier = Math.Clamp(lh, 0.8, 3.0);
                }
                else if (TryParseLengthPt(val, FontSizePt, rootFontPt, FontSizePt, out double lhPt) && FontSizePt > 1.0)
                {
                    double ratio = lhPt / FontSizePt;
                    if (double.IsFinite(ratio))
                        LineHeightMultiplier = Math.Clamp(ratio, 0.8, 3.0);
                }
                break;
            case "text-decoration":
            case "text-decoration-line":
                string lowerDec = val.ToLowerInvariant();
                if (lowerDec.Contains("none", StringComparison.Ordinal))
                {
                    Underline = false; Strikethrough = false; Overline = false;
                }
                else
                {
                    if (lowerDec.Contains("underline", StringComparison.Ordinal)) Underline = true;
                    if (lowerDec.Contains("line-through", StringComparison.Ordinal)) Strikethrough = true;
                    if (lowerDec.Contains("overline", StringComparison.Ordinal)) Overline = true;
                }
                break;
            case "vertical-align":
                if (val.Equals("super", StringComparison.OrdinalIgnoreCase)) Superscript = true;
                else if (val.Equals("sub", StringComparison.OrdinalIgnoreCase)) Subscript = true;
                break;
            case "direction":
                Direction = val.Equals("rtl", StringComparison.OrdinalIgnoreCase)
                    ? PdfTextDirection.RightToLeft
                    : (val.Equals("ltr", StringComparison.OrdinalIgnoreCase) ? PdfTextDirection.LeftToRight : PdfTextDirection.Auto);
                break;
            case "white-space":
                PreserveWhitespace = val.Equals("pre", StringComparison.OrdinalIgnoreCase) ||
                                     val.Equals("pre-wrap", StringComparison.OrdinalIgnoreCase) ||
                                     val.Equals("pre-line", StringComparison.OrdinalIgnoreCase) ||
                                     val.Equals("break-spaces", StringComparison.OrdinalIgnoreCase);
                break;
            case "page-break-before":
            case "break-before":
                PageBreakBefore = val.Equals("always", StringComparison.OrdinalIgnoreCase) ||
                                  val.Equals("page", StringComparison.OrdinalIgnoreCase);
                break;
            case "page-break-inside":
            case "break-inside":
                BreakInsideAvoid = val.Equals("avoid", StringComparison.OrdinalIgnoreCase);
                break;
        }
    }

    private void ParseFlexShorthand(string val, double parentFontPt, double rootFontPt, double refWidthPt)
    {
        if (val.Equals("none", StringComparison.OrdinalIgnoreCase) || val.Equals("initial", StringComparison.OrdinalIgnoreCase))
        {
            FlexGrow = 0.0;
            FlexBasisPt = null;
            return;
        }
        if (val.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            FlexGrow = 1.0;
            FlexBasisPt = null;
            return;
        }

        string[] parts = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
        {
            if (TryParseFiniteDouble(parts[0], out double singleGrow))
                FlexGrow = Math.Max(0.0, singleGrow);
            else if (TryParseLengthPt(parts[0], parentFontPt, rootFontPt, refWidthPt, out double singleBasis) && singleBasis > 0)
                FlexBasisPt = singleBasis;
            return;
        }

        if (parts.Length >= 1 && TryParseFiniteDouble(parts[0], out double g))
            FlexGrow = Math.Max(0.0, g);

        string? basisToken = parts.Length >= 3
            ? parts[2]
            : (!TryParseFiniteDouble(parts[1], out _) ? parts[1] : null);
        if (basisToken is not null)
        {
            if (basisToken.Equals("auto", StringComparison.OrdinalIgnoreCase))
                FlexBasisPt = null;
            else if (TryParseLengthPt(basisToken, parentFontPt, rootFontPt, refWidthPt, out double basis) && basis > 0)
                FlexBasisPt = basis;
        }
    }

    private void ParseGridTemplateColumns(string val, double parentFontPt, double rootFontPt, double refWidthPt)
    {
        GridTracks.Clear();
        string trimmed = val.Trim();
        if (trimmed.StartsWith("repeat(", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(')'))
        {
            string inner = trimmed[7..^1];
            int comma = inner.IndexOf(',');
            if (comma > 0 && int.TryParse(inner[..comma].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
            {
                string trackVal = inner[(comma + 1)..].Trim();
                (bool isRel, double num) = ParseSingleTrack(trackVal, parentFontPt, rootFontPt, refWidthPt);
                for (int i = 0; i < Math.Clamp(count, 1, 24); i++)
                    GridTracks.Add((isRel, num));
                return;
            }
        }

        foreach (string tok in SplitTopLevelSpaces(trimmed))
            GridTracks.Add(ParseSingleTrack(tok, parentFontPt, rootFontPt, refWidthPt));
    }

    private static (bool IsRelative, double Value) ParseSingleTrack(string tok, double parentFontPt, double rootFontPt, double refWidthPt)
    {
        if (tok.EndsWith("fr", StringComparison.OrdinalIgnoreCase) &&
            TryParseFiniteDouble(tok.AsSpan(0, tok.Length - 2), out double fr))
        {
            return (true, Math.Max(0.1, fr));
        }
        if (TryParseLengthPt(tok, parentFontPt, rootFontPt, refWidthPt, out double pt) && pt > 0)
            return (false, pt);
        return (true, 1.0);
    }

    private void ApplyMarginShorthand(string val, double p, double r, double w)
    {
        string[] parts = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;

        int count = Math.Min(parts.Length, 4);
        Span<double> values = stackalloc double[4];
        Span<bool> autos = stackalloc bool[4];
        for (int i = 0; i < count; i++)
        {
            if (parts[i].Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                autos[i] = true;
                values[i] = 0.0;
            }
            else if (TryParseLengthPt(parts[i], p, r, w, out double parsed))
            {
                autos[i] = false;
                values[i] = Math.Max(0.0, parsed);
            }
            else
            {
                return;
            }
        }

        switch (count)
        {
            case 1:
                MarginTopPt = values[0];
                MarginRightPt = values[0];
                MarginBottomPt = values[0];
                MarginLeftPt = values[0];
                MarginLeftAuto = autos[0];
                MarginRightAuto = autos[0];
                break;
            case 2:
                MarginTopPt = values[0];
                MarginBottomPt = values[0];
                MarginRightPt = values[1];
                MarginLeftPt = values[1];
                MarginLeftAuto = autos[1];
                MarginRightAuto = autos[1];
                break;
            case 3:
                MarginTopPt = values[0];
                MarginRightPt = values[1];
                MarginLeftPt = values[1];
                MarginBottomPt = values[2];
                MarginLeftAuto = autos[1];
                MarginRightAuto = autos[1];
                break;
            default:
                MarginTopPt = values[0];
                MarginRightPt = values[1];
                MarginBottomPt = values[2];
                MarginLeftPt = values[3];
                MarginRightAuto = autos[1];
                MarginLeftAuto = autos[3];
                break;
        }
    }

    private void ApplyPaddingShorthand(string val, double p, double r, double w)
    {
        string[] parts = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;

        int count = Math.Min(parts.Length, 4);
        Span<double> values = stackalloc double[4];
        for (int i = 0; i < count; i++)
        {
            if (!TryParseLengthPt(parts[i], p, r, w, out double parsed))
                return;
            values[i] = Math.Max(0.0, parsed);
        }

        switch (count)
        {
            case 1:
                PadTopPt = values[0]; PadRightPt = values[0]; PadBottomPt = values[0]; PadLeftPt = values[0];
                break;
            case 2:
                PadTopPt = values[0]; PadBottomPt = values[0]; PadRightPt = values[1]; PadLeftPt = values[1];
                break;
            case 3:
                PadTopPt = values[0]; PadRightPt = values[1]; PadLeftPt = values[1]; PadBottomPt = values[2];
                break;
            default:
                PadTopPt = values[0]; PadRightPt = values[1]; PadBottomPt = values[2]; PadLeftPt = values[3];
                break;
        }
    }

    private void ApplyBorderRadiusShorthand(string val, double p, double r, double w)
    {
        int slash = val.IndexOf('/');
        string effective = slash > 0 ? val[..slash] : val;
        string[] parts = effective.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;

        int count = Math.Min(parts.Length, 4);
        Span<double> values = stackalloc double[4];
        for (int i = 0; i < count; i++)
        {
            if (!TryParseLengthPt(parts[i], p, r, w, out double parsed))
                return;
            values[i] = Math.Max(0.0, parsed);
        }

        switch (count)
        {
            case 1:
                RadiusTopLeftPt = values[0]; RadiusTopRightPt = values[0]; RadiusBottomRightPt = values[0]; RadiusBottomLeftPt = values[0];
                break;
            case 2:
                RadiusTopLeftPt = values[0]; RadiusBottomRightPt = values[0];
                RadiusTopRightPt = values[1]; RadiusBottomLeftPt = values[1];
                break;
            case 3:
                RadiusTopLeftPt = values[0];
                RadiusTopRightPt = values[1]; RadiusBottomLeftPt = values[1];
                RadiusBottomRightPt = values[2];
                break;
            default:
                RadiusTopLeftPt = values[0];
                RadiusTopRightPt = values[1];
                RadiusBottomRightPt = values[2];
                RadiusBottomLeftPt = values[3];
                break;
        }
    }

    private static HtmlBorderSide ParseBorderSide(string val, double p, double r, double w)
    {
        if (val.Equals("none", StringComparison.OrdinalIgnoreCase) ||
            val.Equals("hidden", StringComparison.OrdinalIgnoreCase) ||
            val == "0")
        {
            return default;
        }

        double thickness = 0.75;
        string color = "CBD5E1";
        bool dashed = false;
        foreach (string tok in SplitTopLevelSpaces(val))
        {
            if (tok.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                tok.Equals("hidden", StringComparison.OrdinalIgnoreCase))
            {
                return default;
            }
            if (tok.Equals("dashed", StringComparison.OrdinalIgnoreCase) ||
                tok.Equals("dotted", StringComparison.OrdinalIgnoreCase))
            {
                dashed = true;
            }
            else if (tok.Equals("thin", StringComparison.OrdinalIgnoreCase))
            {
                thickness = 0.75;
            }
            else if (tok.Equals("medium", StringComparison.OrdinalIgnoreCase))
            {
                thickness = 1.5;
            }
            else if (tok.Equals("thick", StringComparison.OrdinalIgnoreCase))
            {
                thickness = 2.25;
            }
            else if (TryParseLengthPt(tok, p, r, w, out double len))
            {
                if (len <= 0.0)
                    return default;
                thickness = len;
            }
            else if (TryParseColor(tok, out string hex))
            {
                color = hex;
            }
        }
        return new HtmlBorderSide(thickness, color, dashed);
    }

    private void ApplyBackground(string val)
    {
        if (val.Equals("none", StringComparison.OrdinalIgnoreCase) ||
            val.Equals("transparent", StringComparison.OrdinalIgnoreCase))
        {
            BackgroundHex = null;
            InlineBackgroundHex = null;
            BackgroundGradient = null;
            HasExplicitBackground = true;
            return;
        }

        if (val.Contains("linear-gradient(", StringComparison.OrdinalIgnoreCase) ||
            val.Contains("radial-gradient(", StringComparison.OrdinalIgnoreCase))
        {
            bool radial = val.Contains("radial-gradient(", StringComparison.OrdinalIgnoreCase);
            int open = val.IndexOf('(');
            int close = val.LastIndexOf(')');
            if (open > 0 && close > open && TryParseCssGradient(val[(open + 1)..close], radial, out HtmlCssGradient parsedGrad))
            {
                BackgroundGradient = parsedGrad;
                BackgroundHex = null;
                InlineBackgroundHex = null;
                HasExplicitBackground = true;
            }
            return;
        }

        bool sawClearToken = false;
        foreach (string tok in SplitTopLevelSpaces(val))
        {
            if (tok.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                tok.Equals("transparent", StringComparison.OrdinalIgnoreCase))
            {
                sawClearToken = true;
                continue;
            }

            if (TryParseColorWithAlpha(tok, out string hex, out double alpha))
            {
                BackgroundHex = hex;
                InlineBackgroundHex = hex;
                BackgroundGradient = null;
                HasExplicitBackground = true;
                return;
            }

            if (alpha <= 0.001)
                sawClearToken = true;
        }

        if (sawClearToken)
        {
            BackgroundHex = null;
            InlineBackgroundHex = null;
            BackgroundGradient = null;
            HasExplicitBackground = true;
        }
    }

    private void ApplyBoxShadow(string val, double p, double r, double w)
    {
        if (val.Equals("none", StringComparison.OrdinalIgnoreCase)) { BoxShadow = null; return; }
        double blur = 4.0;
        string color = "0F172A";
        double opacity = 0.20;
        var nums = new List<double>();
        foreach (string tok in SplitTopLevelSpaces(val))
        {
            if (tok.Equals("inset", StringComparison.OrdinalIgnoreCase))
                continue;
            if (TryParseColorWithAlpha(tok, out string hex, out double a))
            {
                color = hex;
                opacity = a;
            }
            else if (TryParseLengthPt(tok, p, r, w, out double len))
            {
                nums.Add(len);
            }
            else
            {
                return;
            }
        }
        if (nums.Count < 2)
            return;

        double ox = nums[0];
        double oy = nums[1];
        if (nums.Count >= 3) blur = Math.Max(0.0, nums[2]);
        BoxShadow = new HtmlCssBoxShadow(ox, oy, blur, color, opacity);
    }

    private void ApplyFontFamily(string val)
    {
        string? chosenFamily = null;
        bool isMono = false;
        bool anyToken = false;

        foreach (string raw in val.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string clean = raw.Trim('\'', '"', ' ');
            if (clean.Length == 0) continue;
            anyToken = true;

            if (clean.Equals("monospace", StringComparison.OrdinalIgnoreCase) ||
                clean.Contains("Courier", StringComparison.OrdinalIgnoreCase) ||
                clean.Contains("Consolas", StringComparison.OrdinalIgnoreCase))
            {
                isMono = true;
            }

            bool isGeneric = clean.Equals("sans-serif", StringComparison.OrdinalIgnoreCase) ||
                             clean.Equals("serif", StringComparison.OrdinalIgnoreCase) ||
                             clean.Equals("monospace", StringComparison.OrdinalIgnoreCase) ||
                             clean.Equals("system-ui", StringComparison.OrdinalIgnoreCase) ||
                             clean.Equals("ui-sans-serif", StringComparison.OrdinalIgnoreCase) ||
                             clean.Equals("ui-serif", StringComparison.OrdinalIgnoreCase) ||
                             clean.Equals("ui-monospace", StringComparison.OrdinalIgnoreCase);

            if (!isGeneric && chosenFamily is null)
            {
                chosenFamily = clean;
            }
        }

        if (!anyToken)
            return;

        FontFamily = chosenFamily;
        Monospace = isMono;
    }
}
