using System;
using System.Collections.Frozen;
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

internal sealed class HtmlCssComputedStyle
{
    private static readonly FrozenDictionary<string, string> NamedColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["black"] = "000000", ["white"] = "FFFFFF", ["red"] = "FF0000", ["green"] = "008000",
        ["blue"] = "0000FF", ["yellow"] = "FFFF00", ["cyan"] = "00FFFF", ["aqua"] = "00FFFF",
        ["magenta"] = "FF00FF", ["orange"] = "FFA500", ["purple"] = "800080", ["gray"] = "808080",
        ["grey"] = "808080", ["silver"] = "C0C0C0", ["lightgray"] = "D3D3D3", ["lightgrey"] = "D3D3D3",
        ["darkgray"] = "A9A9A9", ["navy"] = "000080", ["teal"] = "008080", ["maroon"] = "800000",
        ["olive"] = "808000", ["lime"] = "00FF00", ["indigo"] = "4B0082", ["gold"] = "FFD700",
        ["coral"] = "FF7F50", ["crimson"] = "DC143C", ["steelblue"] = "4682B4", ["royalblue"] = "4169E1",
        ["slategray"] = "708090", ["aliceblue"] = "F0F8FF", ["whitesmoke"] = "F5F5F5", ["beige"] = "F5F5DC",
        ["ivory"] = "FFFFF0", ["khaki"] = "F0E68C", ["lavender"] = "E6E6FA", ["pink"] = "FFC0CB",
        ["brown"] = "A52A2A", ["tan"] = "D2B48C", ["tomato"] = "FF6347", ["turquoise"] = "40E0D0"
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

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
    public bool MarginAutoHorizontal { get; set; }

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
        FontSizePt = FontSizePt > 0.0 ? FontSizePt : rootFontPt,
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
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double fg))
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
                if (string.Equals(val, "auto", StringComparison.OrdinalIgnoreCase)) MarginAutoHorizontal = true;
                else if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double mr)) MarginRightPt = Math.Max(0.0, mr);
                break;
            case "margin-bottom":
                if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double mb)) MarginBottomPt = Math.Max(0.0, mb);
                break;
            case "margin-left":
                if (string.Equals(val, "auto", StringComparison.OrdinalIgnoreCase)) MarginAutoHorizontal = true;
                else if (TryParseLengthPt(val, parentFontPt, rootFontPt, refWidthPt, out double ml)) MarginLeftPt = Math.Max(0.0, ml);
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
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double op))
                    Opacity = Math.Clamp(op, 0.0, 1.0);
                break;
            case "color":
                if (TryParseColor(val, out string? colHex)) ColorHex = colHex;
                break;
            case "font-family":
                ApplyFontFamily(val);
                break;
            case "font-size":
                if (TryParseFontSizePt(val, parentFontPt, rootFontPt, out double fs)) FontSizePt = Math.Clamp(fs, 5.0, 144.0);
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
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double lh) && lh > 0.5)
                    LineHeightMultiplier = Math.Clamp(lh, 0.8, 3.0);
                else if (TryParseLengthPt(val, FontSizePt, rootFontPt, FontSizePt, out double lhPt) && FontSizePt > 1.0)
                    LineHeightMultiplier = Math.Clamp(lhPt / FontSizePt, 0.8, 3.0);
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
            if (double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double singleGrow))
                FlexGrow = Math.Max(0.0, singleGrow);
            else if (TryParseLengthPt(parts[0], parentFontPt, rootFontPt, refWidthPt, out double singleBasis) && singleBasis > 0)
                FlexBasisPt = singleBasis;
            return;
        }

        if (parts.Length >= 1 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double g))
            FlexGrow = Math.Max(0.0, g);

        string? basisToken = parts.Length >= 3
            ? parts[2]
            : (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? parts[1] : null);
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
            double.TryParse(tok[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out double fr))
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
        double ParseOrZero(string s) => TryParseLengthPt(s, p, r, w, out double v) ? Math.Max(0.0, v) : 0.0;
        if (parts.Length >= 2 && parts[1].Equals("auto", StringComparison.OrdinalIgnoreCase))
            MarginAutoHorizontal = true;

        switch (parts.Length)
        {
            case 1:
                double a = ParseOrZero(parts[0]);
                MarginTopPt = a; MarginRightPt = a; MarginBottomPt = a; MarginLeftPt = a;
                break;
            case 2:
                double v2 = ParseOrZero(parts[0]), h2 = ParseOrZero(parts[1]);
                MarginTopPt = v2; MarginBottomPt = v2; MarginRightPt = h2; MarginLeftPt = h2;
                break;
            case 3:
                MarginTopPt = ParseOrZero(parts[0]);
                double h3 = ParseOrZero(parts[1]);
                MarginRightPt = h3; MarginLeftPt = h3;
                MarginBottomPt = ParseOrZero(parts[2]);
                break;
            default:
                MarginTopPt = ParseOrZero(parts[0]);
                MarginRightPt = ParseOrZero(parts[1]);
                MarginBottomPt = ParseOrZero(parts[2]);
                MarginLeftPt = ParseOrZero(parts[3]);
                break;
        }
    }

    private void ApplyPaddingShorthand(string val, double p, double r, double w)
    {
        string[] parts = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;
        double ParseOrZero(string s) => TryParseLengthPt(s, p, r, w, out double v) ? Math.Max(0.0, v) : 0.0;

        switch (parts.Length)
        {
            case 1:
                double a = ParseOrZero(parts[0]);
                PadTopPt = a; PadRightPt = a; PadBottomPt = a; PadLeftPt = a;
                break;
            case 2:
                double v2 = ParseOrZero(parts[0]), h2 = ParseOrZero(parts[1]);
                PadTopPt = v2; PadBottomPt = v2; PadRightPt = h2; PadLeftPt = h2;
                break;
            case 3:
                PadTopPt = ParseOrZero(parts[0]);
                double h3 = ParseOrZero(parts[1]);
                PadRightPt = h3; PadLeftPt = h3;
                PadBottomPt = ParseOrZero(parts[2]);
                break;
            default:
                PadTopPt = ParseOrZero(parts[0]);
                PadRightPt = ParseOrZero(parts[1]);
                PadBottomPt = ParseOrZero(parts[2]);
                PadLeftPt = ParseOrZero(parts[3]);
                break;
        }
    }

    private void ApplyBorderRadiusShorthand(string val, double p, double r, double w)
    {
        int slash = val.IndexOf('/');
        string effective = slash > 0 ? val[..slash] : val;
        string[] parts = effective.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;
        double ParseOrZero(string s) => TryParseLengthPt(s, p, r, w, out double v) ? Math.Max(0.0, v) : 0.0;

        switch (parts.Length)
        {
            case 1:
                double rad = ParseOrZero(parts[0]);
                RadiusTopLeftPt = rad; RadiusTopRightPt = rad; RadiusBottomRightPt = rad; RadiusBottomLeftPt = rad;
                break;
            case 2:
                double tlBr = ParseOrZero(parts[0]);
                double trBl = ParseOrZero(parts[1]);
                RadiusTopLeftPt = tlBr; RadiusBottomRightPt = tlBr;
                RadiusTopRightPt = trBl; RadiusBottomLeftPt = trBl;
                break;
            case 3:
                RadiusTopLeftPt = ParseOrZero(parts[0]);
                double diag = ParseOrZero(parts[1]);
                RadiusTopRightPt = diag; RadiusBottomLeftPt = diag;
                RadiusBottomRightPt = ParseOrZero(parts[2]);
                break;
            default:
                RadiusTopLeftPt = ParseOrZero(parts[0]);
                RadiusTopRightPt = ParseOrZero(parts[1]);
                RadiusBottomRightPt = ParseOrZero(parts[2]);
                RadiusBottomLeftPt = ParseOrZero(parts[3]);
                break;
        }
    }

    private static HtmlBorderSide ParseBorderSide(string val, double p, double r, double w)
    {
        if (val.Equals("none", StringComparison.OrdinalIgnoreCase) || val == "0")
            return default;

        double thickness = 0.75;
        string color = "CBD5E1";
        bool dashed = false;
        foreach (string tok in SplitTopLevelSpaces(val))
        {
            if (tok.Equals("none", StringComparison.OrdinalIgnoreCase)) return default;
            if (tok.Equals("dashed", StringComparison.OrdinalIgnoreCase) || tok.Equals("dotted", StringComparison.OrdinalIgnoreCase))
                dashed = true;
            else if (TryParseLengthPt(tok, p, r, w, out double len) && len > 0)
                thickness = len;
            else if (TryParseColor(tok, out string? hex))
                color = hex;
        }
        return new HtmlBorderSide(thickness, color, dashed);
    }

    private void ApplyBackground(string val)
    {
        if (val.Equals("none", StringComparison.OrdinalIgnoreCase) || val.Equals("transparent", StringComparison.OrdinalIgnoreCase))
        {
            BackgroundHex = null;
            BackgroundGradient = null;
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
                return;
            }
        }

        foreach (string tok in SplitTopLevelSpaces(val))
        {
            if (TryParseColor(tok, out string? hex))
            {
                BackgroundHex = hex;
                InlineBackgroundHex = hex;
                break;
            }
        }
    }

    private void ApplyBoxShadow(string val, double p, double r, double w)
    {
        if (val.Equals("none", StringComparison.OrdinalIgnoreCase)) { BoxShadow = null; return; }
        double ox = 0, oy = 2, blur = 4;
        string color = "0F172A";
        double opacity = 0.20;
        var nums = new List<double>();
        foreach (string tok in SplitTopLevelSpaces(val))
        {
            if (TryParseColorWithAlpha(tok, out string? hex, out double a))
            {
                color = hex;
                opacity = a;
            }
            else if (TryParseLengthPt(tok, p, r, w, out double len))
            {
                nums.Add(len);
            }
        }
        if (nums.Count >= 2) { ox = nums[0]; oy = nums[1]; }
        if (nums.Count >= 3) { blur = Math.Max(0.0, nums[2]); }
        BoxShadow = new HtmlCssBoxShadow(ox, oy, blur, color, opacity);
    }

    private void ApplyFontFamily(string val)
    {
        foreach (string raw in val.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string clean = raw.Trim('\'', '"', ' ');
            if (clean.Length == 0) continue;
            if (clean.Equals("monospace", StringComparison.OrdinalIgnoreCase) ||
                clean.Contains("Courier", StringComparison.OrdinalIgnoreCase) ||
                clean.Contains("Consolas", StringComparison.OrdinalIgnoreCase))
            {
                Monospace = true;
            }
            if (clean is not ("sans-serif" or "serif" or "monospace" or "system-ui"))
            {
                FontFamily ??= clean;
            }
        }
    }

    internal static bool TryParseFontSizePt(string val, double parentFontPt, double rootFontPt, out double pt)
    {
        string lower = val.Trim().ToLowerInvariant();
        switch (lower)
        {
            case "xx-small": pt = 6.75; return true;
            case "x-small": pt = 7.5; return true;
            case "small": pt = 9.75; return true;
            case "medium": pt = 10.5; return true;
            case "large": pt = 13.5; return true;
            case "x-large": pt = 18.0; return true;
            case "xx-large": pt = 24.0; return true;
        }
        return TryParseLengthPt(val, parentFontPt, rootFontPt, parentFontPt, out pt);
    }

    internal static bool TryParseLengthPt(string raw, double parentFontPt, double rootFontPt, double refPercentPt, out double pt)
    {
        pt = 0.0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim();
        if (s == "0") { pt = 0.0; return true; }

        if (s.EndsWith("pt", StringComparison.OrdinalIgnoreCase) && double.TryParse(s[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out pt)) return true;
        if (s.EndsWith("px", StringComparison.OrdinalIgnoreCase) && double.TryParse(s[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out double px)) { pt = px * 0.75; return true; }
        if (s.EndsWith("in", StringComparison.OrdinalIgnoreCase) && double.TryParse(s[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out double inch)) { pt = inch * 72.0; return true; }
        if (s.EndsWith("cm", StringComparison.OrdinalIgnoreCase) && double.TryParse(s[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out double cm)) { pt = cm * (72.0 / 2.54); return true; }
        if (s.EndsWith("mm", StringComparison.OrdinalIgnoreCase) && double.TryParse(s[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out double mm)) { pt = mm * (72.0 / 25.4); return true; }
        if (s.EndsWith("rem", StringComparison.OrdinalIgnoreCase) && double.TryParse(s[..^3], NumberStyles.Float, CultureInfo.InvariantCulture, out double rem)) { pt = rem * rootFontPt; return true; }
        if (s.EndsWith("em", StringComparison.OrdinalIgnoreCase) && double.TryParse(s[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out double em)) { pt = em * parentFontPt; return true; }
        if (s.EndsWith('%') && double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double pct)) { pt = refPercentPt * (pct / 100.0); return true; }
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double bare)) { pt = bare * 0.75; return true; }
        return false;
    }

    internal static bool TryParseColor(string raw, out string hex)
    {
        bool ok = TryParseColorWithAlpha(raw, out hex, out _);
        return ok;
    }

    internal static bool TryParseColorWithAlpha(string raw, out string hex, out double alpha)
    {
        hex = "000000";
        alpha = 1.0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim();
        if (s.Equals("transparent", StringComparison.OrdinalIgnoreCase)) { alpha = 0.0; return false; }

        if (NamedColors.TryGetValue(s, out string? named))
        {
            hex = named;
            return true;
        }

        if (s.StartsWith('#'))
        {
            string h = s[1..];
            if (h.Length == 3 && IsHexDigits(h))
            {
                hex = string.Create(6, h, static (dst, src) =>
                {
                    dst[0] = dst[1] = char.ToUpperInvariant(src[0]);
                    dst[2] = dst[3] = char.ToUpperInvariant(src[1]);
                    dst[4] = dst[5] = char.ToUpperInvariant(src[2]);
                });
                return true;
            }
            if (h.Length == 4 && IsHexDigits(h))
            {
                hex = string.Create(6, h, static (dst, src) =>
                {
                    dst[0] = dst[1] = char.ToUpperInvariant(src[0]);
                    dst[2] = dst[3] = char.ToUpperInvariant(src[1]);
                    dst[4] = dst[5] = char.ToUpperInvariant(src[2]);
                });
                char aNib = h[3];
                int nib = aNib <= '9' ? aNib - '0' : (char.ToUpperInvariant(aNib) - 'A' + 10);
                alpha = ((nib << 4) | nib) / 255.0;
                return alpha > 0.001;
            }
            if (h.Length == 6 && IsHexDigits(h))
            {
                hex = h.ToUpperInvariant();
                return true;
            }
            if (h.Length == 8 && IsHexDigits(h))
            {
                hex = h[..6].ToUpperInvariant();
                if (byte.TryParse(h.AsSpan(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte aByte))
                    alpha = aByte / 255.0;
                return alpha > 0.001;
            }
            return false;
        }

        if ((s.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) || s.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase)) &&
            s.EndsWith(')'))
        {
            int open = s.IndexOf('(');
            string[] parts = s[(open + 1)..^1].Split([',', ' ', '\t', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length >= 3 &&
                TryParseRgbChannel(parts[0], out int r) &&
                TryParseRgbChannel(parts[1], out int g) &&
                TryParseRgbChannel(parts[2], out int b))
            {
                if (parts.Length >= 4 && TryParseAlphaChannel(parts[3], out double a))
                    alpha = a;
                hex = string.Create(CultureInfo.InvariantCulture, $"{r:X2}{g:X2}{b:X2}");
                return alpha > 0.001;
            }
        }

        if ((s.StartsWith("hsl(", StringComparison.OrdinalIgnoreCase) || s.StartsWith("hsla(", StringComparison.OrdinalIgnoreCase)) &&
            s.EndsWith(')'))
        {
            int open = s.IndexOf('(');
            string[] parts = s[(open + 1)..^1].Split([',', ' ', '\t', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length >= 3 &&
                TryParseHueDegrees(parts[0], out double hueDeg) &&
                TryParsePercent01(parts[1], out double sat) &&
                TryParsePercent01(parts[2], out double light))
            {
                if (parts.Length >= 4 && TryParseAlphaChannel(parts[3], out double a))
                    alpha = a;
                HslToRgbBytes(hueDeg, sat, light, out int r, out int g, out int b);
                hex = string.Create(CultureInfo.InvariantCulture, $"{r:X2}{g:X2}{b:X2}");
                return alpha > 0.001;
            }
        }

        return false;
    }

    private static bool TryParseRgbChannel(string token, out int value)
    {
        value = 0;
        if (token.EndsWith('%') && double.TryParse(token[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
        {
            value = Math.Clamp((int)Math.Round(pct * 2.55), 0, 255);
            return true;
        }
        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
        {
            value = Math.Clamp((int)Math.Round(num), 0, 255);
            return true;
        }
        return false;
    }

    private static bool TryParseAlphaChannel(string token, out double alpha)
    {
        alpha = 1.0;
        if (token.EndsWith('%') && double.TryParse(token[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
        {
            alpha = Math.Clamp(pct / 100.0, 0.0, 1.0);
            return true;
        }
        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
        {
            alpha = Math.Clamp(num, 0.0, 1.0);
            return true;
        }
        return false;
    }

    private static bool TryParseHueDegrees(string token, out double deg)
    {
        deg = 0.0;
        string s = token;
        double mult = 1.0;
        if (s.EndsWith("deg", StringComparison.OrdinalIgnoreCase)) s = s[..^3];
        else if (s.EndsWith("turn", StringComparison.OrdinalIgnoreCase)) { s = s[..^4]; mult = 360.0; }
        else if (s.EndsWith("rad", StringComparison.OrdinalIgnoreCase)) { s = s[..^3]; mult = 180.0 / Math.PI; }
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            return false;
        deg = ((v * mult) % 360.0 + 360.0) % 360.0;
        return true;
    }

    private static bool TryParsePercent01(string token, out double ratio)
    {
        ratio = 0.0;
        string s = token.EndsWith('%') ? token[..^1] : token;
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            return false;
        ratio = Math.Clamp(token.EndsWith('%') ? v / 100.0 : v, 0.0, 1.0);
        return true;
    }

    private static void HslToRgbBytes(double hueDeg, double s, double l, out int r, out int g, out int b)
    {
        double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        double x = c * (1.0 - Math.Abs((hueDeg / 60.0) % 2.0 - 1.0));
        double m = l - c * 0.5;
        (double r1, double g1, double b1) = (hueDeg / 60.0) switch
        {
            < 1.0 => (c, x, 0.0),
            < 2.0 => (x, c, 0.0),
            < 3.0 => (0.0, c, x),
            < 4.0 => (0.0, x, c),
            < 5.0 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };
        r = Math.Clamp((int)Math.Round((r1 + m) * 255.0), 0, 255);
        g = Math.Clamp((int)Math.Round((g1 + m) * 255.0), 0, 255);
        b = Math.Clamp((int)Math.Round((b1 + m) * 255.0), 0, 255);
    }

    private static bool IsHexDigits(string s)
    {
        foreach (char c in s)
        {
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                return false;
        }
        return true;
    }

    private static string FirstToken(string s)
    {
        int sp = s.IndexOf(' ');
        return sp > 0 ? s[..sp] : s;
    }

    private static bool TryParseCssGradient(string inner, bool radial, out HtmlCssGradient gradient)
    {
        gradient = default;
        List<string> parts = SplitTopLevelCommas(inner);
        double angle = 180.0;
        var rawStops = new List<(double? Offset, string Hex)>();

        for (int idx = 0; idx < parts.Count; idx++)
        {
            string part = parts[idx];
            List<string> tokens = SplitTopLevelSpaces(part);
            if (tokens.Count == 0)
                continue;
            if (idx == 0)
            {
                if (!radial && TryParseGradientAngleOrDirection(part, out double parsedAngle))
                {
                    angle = parsedAngle;
                    continue;
                }
                if (radial && !TryParseColor(tokens[0], out _))
                    continue;
            }

            if (!TryParseColor(tokens[0], out string? hex))
                continue;

            int addedPositions = 0;
            for (int t = 1; t < tokens.Count && addedPositions < 2; t++)
            {
                string posTok = tokens[t];
                if (posTok.EndsWith('%') &&
                    double.TryParse(posTok[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
                {
                    rawStops.Add((Math.Clamp(pct / 100.0, 0.0, 1.0), hex));
                    addedPositions++;
                }
                else if (string.Equals(posTok, "0", StringComparison.Ordinal))
                {
                    rawStops.Add((0.0, hex));
                    addedPositions++;
                }
            }

            if (addedPositions == 0)
                rawStops.Add((null, hex));
        }

        if (rawStops.Count < 2)
            return false;

        var resolved = new (double Offset, string Hex)[rawStops.Count];
        bool[] hasExplicit = new bool[rawStops.Count];
        double maxExplicit = 0.0;
        for (int i = 0; i < rawStops.Count; i++)
        {
            if (rawStops[i].Offset.HasValue)
            {
                double clamped = Math.Max(maxExplicit, rawStops[i].Offset!.Value);
                maxExplicit = clamped;
                resolved[i] = (clamped, rawStops[i].Hex);
                hasExplicit[i] = true;
            }
            else
            {
                resolved[i] = (0.0, rawStops[i].Hex);
            }
        }

        if (!hasExplicit[0]) { resolved[0] = (0.0, rawStops[0].Hex); hasExplicit[0] = true; }
        if (!hasExplicit[^1]) { resolved[^1] = (Math.Max(maxExplicit, 1.0), rawStops[^1].Hex); hasExplicit[^1] = true; }

        int segStart = 0;
        while (segStart < resolved.Length - 1)
        {
            int segEnd = segStart + 1;
            while (segEnd < resolved.Length - 1 && !hasExplicit[segEnd])
                segEnd++;
            if (segEnd > segStart + 1)
            {
                double o0 = resolved[segStart].Offset;
                double o1 = resolved[segEnd].Offset;
                int span = segEnd - segStart;
                for (int k = 1; k < span; k++)
                    resolved[segStart + k] = (o0 + (o1 - o0) * k / span, resolved[segStart + k].Hex);
            }
            segStart = segEnd;
        }

        gradient = new HtmlCssGradient(radial, resolved[0].Hex, resolved[^1].Hex, angle, resolved);
        return true;
    }

    private static bool TryParseGradientAngleOrDirection(string token, out double angleDeg)
    {
        if (TryParseHueDegrees(token, out angleDeg))
            return true;
        angleDeg = token.ToUpperInvariant() switch
        {
            "TO TOP" => 0.0,
            "TO TOP RIGHT" or "TO RIGHT TOP" => 45.0,
            "TO RIGHT" => 90.0,
            "TO BOTTOM RIGHT" or "TO RIGHT BOTTOM" => 135.0,
            "TO BOTTOM" => 180.0,
            "TO BOTTOM LEFT" or "TO LEFT BOTTOM" => 225.0,
            "TO LEFT" => 270.0,
            "TO TOP LEFT" or "TO LEFT TOP" => 315.0,
            _ => -1.0
        };
        return angleDeg >= 0.0;
    }

    private static List<string> SplitTopLevelCommas(string s)
    {
        var list = new List<string>();
        int depth = 0, segStart = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;
            else if (c == ',' && depth == 0)
            {
                string trimmed = s[segStart..i].Trim();
                if (trimmed.Length > 0) list.Add(trimmed);
                segStart = i + 1;
            }
        }
        if (segStart < s.Length)
        {
            string tail = s[segStart..].Trim();
            if (tail.Length > 0) list.Add(tail);
        }
        return list;
    }

    private static List<string> SplitTopLevelSpaces(string s)
    {
        var list = new List<string>();
        int depth = 0, start = -1;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;
            else if (char.IsWhiteSpace(c) && depth == 0)
            {
                if (start >= 0) { list.Add(s[start..i]); start = -1; }
                continue;
            }
            if (start < 0) start = i;
        }
        if (start >= 0) list.Add(s[start..]);
        return list;
    }
}
