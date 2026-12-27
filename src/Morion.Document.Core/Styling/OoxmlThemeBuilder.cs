using System;
using System.Collections.Generic;
using System.Globalization;
using Morion.Document.Presentation;

namespace Morion.Document.Styling;

/// <summary>
/// Fluent builder for constructing or deriving <see cref="OoxmlTheme"/> instances.
/// </summary>
public sealed class OoxmlThemeBuilder
{
    private string _name;
    private string? _description;
    private bool _isDark;
    private string? _author;
    private string _version;
    private OoxmlThemeColors _colors;
    private OoxmlTypographyStyle _typography;
    private OoxmlDocumentStyleDefaults _styles;
    private bool _hasExplicitChartPalette;

    /// <summary>Initializes a new instance of <see cref="OoxmlThemeBuilder"/>.</summary>
    public OoxmlThemeBuilder(string name = "Custom")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _name = OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim());
        _version = "1.0";
        _colors = new OoxmlThemeColors();
        _typography = new OoxmlTypographyStyle();
        _styles = new OoxmlDocumentStyleDefaults();
    }

    internal OoxmlThemeBuilder(OoxmlTheme source, string? newName = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        _name = string.IsNullOrWhiteSpace(newName)
            ? source.Name
            : OoxmlXmlSecurity.StripInvalidXmlChars(newName.Trim());
        _description = source.Description;
        _isDark = source.IsDark;
        _author = source.Author;
        _version = source.Version;
        _colors = source.Colors with { };
        _typography = source.Typography with { };
        _styles = source.Styles with { };
        _hasExplicitChartPalette = true;
    }

    /// <summary>Performs the description operation.</summary>
    public OoxmlThemeBuilder Description(string? description)
    {
        _description = SanitizeOptional(description);
        return this;
    }

    /// <summary>Performs the dark mode operation.</summary>
    public OoxmlThemeBuilder DarkMode(bool isDark = true) { _isDark = isDark; return this; }

    /// <summary>Performs the author operation.</summary>
    public OoxmlThemeBuilder Author(string? author)
    {
        _author = SanitizeOptional(author);
        return this;
    }

    /// <summary>Performs the version operation.</summary>
    public OoxmlThemeBuilder Version(string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        _version = OoxmlXmlSecurity.StripInvalidXmlChars(version.Trim());
        return this;
    }

    /// <summary>Performs the primary operation.</summary>
    public OoxmlThemeBuilder Primary(string hex) => UpdateColor(hex, static (c, h) => c with { Primary = h }, refreshPalette: true);
    /// <summary>Performs the primary dark operation.</summary>
    public OoxmlThemeBuilder PrimaryDark(string hex) => UpdateColor(hex, static (c, h) => c with { PrimaryDark = h }, refreshPalette: true);
    /// <summary>Performs the primary tint operation.</summary>
    public OoxmlThemeBuilder PrimaryTint(string hex) => UpdateColor(hex, static (c, h) => c with { PrimaryTint = h });
    /// <summary>Performs the accent operation.</summary>
    public OoxmlThemeBuilder Accent(string hex) => UpdateColor(hex, static (c, h) => c with { Accent = h }, refreshPalette: true);
    /// <summary>Performs the canvas operation.</summary>
    public OoxmlThemeBuilder Canvas(string hex) => UpdateColor(hex, static (c, h) => c with { Canvas = h });
    /// <summary>Performs the card operation.</summary>
    public OoxmlThemeBuilder Card(string hex) => UpdateColor(hex, static (c, h) => c with { Card = h });
    /// <summary>Performs the subtle operation.</summary>
    public OoxmlThemeBuilder Subtle(string hex) => UpdateColor(hex, static (c, h) => c with { Subtle = h });
    /// <summary>Performs the code background operation.</summary>
    public OoxmlThemeBuilder CodeBackground(string hex) => UpdateColor(hex, static (c, h) => c with { CodeBackground = h });

    private OoxmlThemeBuilder UpdateColor(string hex, Func<OoxmlThemeColors, string, OoxmlThemeColors> updater, bool refreshPalette = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hex);
        _colors = updater(_colors, DocumentColor.NormalizeHex(hex));
        return refreshPalette ? RefreshDefaultChartPalette() : this;
    }

    private static string? SanitizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(value.Trim());

    /// <summary>Performs the text colors operation.</summary>
    public OoxmlThemeBuilder TextColors(
        string primaryHex,
        string? secondaryHex = null,
        string? mutedHex = null,
        string? onPrimaryHex = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(primaryHex);
        _colors = _colors with
        {
            TextPrimary = DocumentColor.NormalizeHex(primaryHex),
            TextSecondary = string.IsNullOrWhiteSpace(secondaryHex) ? _colors.TextSecondary : DocumentColor.NormalizeHex(secondaryHex),
            TextMuted = string.IsNullOrWhiteSpace(mutedHex) ? _colors.TextMuted : DocumentColor.NormalizeHex(mutedHex),
            TextOnPrimary = string.IsNullOrWhiteSpace(onPrimaryHex) ? _colors.TextOnPrimary : DocumentColor.NormalizeHex(onPrimaryHex)
        };
        return this;
    }

    /// <summary>Performs the strokes operation.</summary>
    public OoxmlThemeBuilder Strokes(string subtleHex, string? strongHex = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subtleHex);
        _colors = _colors with
        {
            StrokeSubtle = DocumentColor.NormalizeHex(subtleHex),
            StrokeStrong = string.IsNullOrWhiteSpace(strongHex) ? _colors.StrokeStrong : DocumentColor.NormalizeHex(strongHex)
        };
        return this;
    }

    /// <summary>Performs the semantic colors operation.</summary>
    public OoxmlThemeBuilder SemanticColors(string successHex, string warningHex, string dangerHex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(successHex);
        ArgumentException.ThrowIfNullOrWhiteSpace(warningHex);
        ArgumentException.ThrowIfNullOrWhiteSpace(dangerHex);

        string s = DocumentColor.NormalizeHex(successHex);
        string w = DocumentColor.NormalizeHex(warningHex);
        string d = DocumentColor.NormalizeHex(dangerHex);
        _colors = _colors with
        {
            Success = s,
            SuccessTint = BlendHex(s, _colors.Canvas, 0.85),
            Warning = w,
            WarningTint = BlendHex(w, _colors.Canvas, 0.85),
            Danger = d,
            DangerTint = BlendHex(d, _colors.Canvas, 0.85)
        };
        return RefreshDefaultChartPalette();
    }

    /// <summary>Performs the links operation.</summary>
    public OoxmlThemeBuilder Links(string hyperlinkHex, string? followedHex = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hyperlinkHex);
        _colors = _colors with
        {
            Hyperlink = DocumentColor.NormalizeHex(hyperlinkHex),
            FollowedHyperlink = string.IsNullOrWhiteSpace(followedHex)
                ? _colors.FollowedHyperlink
                : DocumentColor.NormalizeHex(followedHex)
        };
        return this;
    }

    /// <summary>Performs the chart palette operation.</summary>
    public OoxmlThemeBuilder ChartPalette(params ReadOnlySpan<string> hexColors)
    {
        if (hexColors.IsEmpty)
        {
            throw new ArgumentException("Chart palette must contain at least one hex color.", nameof(hexColors));
        }

        var normalized = new string[hexColors.Length];
        for (int i = 0; i < hexColors.Length; i++)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(hexColors[i], nameof(hexColors));
            normalized[i] = DocumentColor.NormalizeHex(hexColors[i]);
        }

        _colors = _colors with { ChartPalette = normalized };
        _hasExplicitChartPalette = true;
        return this;
    }

    /// <summary>Performs the fonts operation.</summary>
    public OoxmlThemeBuilder Fonts(
        string headingFont,
        string bodyFont,
        string eastAsiaFont,
        string monoFont = "Consolas")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(headingFont);
        ArgumentException.ThrowIfNullOrWhiteSpace(bodyFont);
        ArgumentException.ThrowIfNullOrWhiteSpace(eastAsiaFont);
        ArgumentException.ThrowIfNullOrWhiteSpace(monoFont);

        _typography = _typography with
        {
            HeadingFont = OoxmlXmlSecurity.StripInvalidXmlChars(headingFont.Trim()),
            BodyFont = OoxmlXmlSecurity.StripInvalidXmlChars(bodyFont.Trim()),
            EastAsiaFont = OoxmlXmlSecurity.StripInvalidXmlChars(eastAsiaFont.Trim()),
            MonoFont = OoxmlXmlSecurity.StripInvalidXmlChars(monoFont.Trim())
        };
        return this;
    }

    /// <summary>Performs the font sizes operation.</summary>
    public OoxmlThemeBuilder FontSizes(
        double bodyPt = 10.5,
        double? h1Pt = null,
        double? titlePt = null,
        double? excelPt = null,
        double? lineSpacing = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bodyPt);
        if (h1Pt.HasValue) ArgumentOutOfRangeException.ThrowIfNegativeOrZero(h1Pt.Value);
        if (titlePt.HasValue) ArgumentOutOfRangeException.ThrowIfNegativeOrZero(titlePt.Value);
        if (excelPt.HasValue) ArgumentOutOfRangeException.ThrowIfNegativeOrZero(excelPt.Value);
        if (lineSpacing.HasValue) ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lineSpacing.Value);

        _typography = _typography with
        {
            BodySizePt = bodyPt,
            H1SizePt = h1Pt ?? _typography.H1SizePt,
            TitleSizePt = titlePt ?? _typography.TitleSizePt,
            ExcelFontSizePt = excelPt ?? _typography.ExcelFontSizePt,
            LineSpacing = lineSpacing ?? _typography.LineSpacing
        };
        return this;
    }

    /// <summary>Performs the word style operation.</summary>
    public OoxmlThemeBuilder WordStyle(
        WordTablePreset tablePreset,
        string? headerText = null,
        string? footerText = null,
        bool includePageNumbers = false,
        double marginInches = 0.85)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(marginInches);
        _styles = _styles with
        {
            WordTablePreset = tablePreset,
            WordHeaderText = string.IsNullOrWhiteSpace(headerText) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(headerText.Trim()),
            WordFooterText = string.IsNullOrWhiteSpace(footerText) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(footerText.Trim()),
            WordIncludePageNumbers = includePageNumbers,
            WordMarginInches = marginInches
        };
        return this;
    }

    /// <summary>Performs the excel style operation.</summary>
    public OoxmlThemeBuilder ExcelStyle(string? tableStyle = null, string? pivotStyle = null)
    {
        _styles = _styles with
        {
            ExcelTableStyle = string.IsNullOrWhiteSpace(tableStyle)
                ? _styles.ExcelTableStyle
                : OoxmlXmlSecurity.StripInvalidXmlChars(tableStyle.Trim()),
            ExcelPivotStyle = string.IsNullOrWhiteSpace(pivotStyle)
                ? _styles.ExcelPivotStyle
                : OoxmlXmlSecurity.StripInvalidXmlChars(pivotStyle.Trim())
        };
        return this;
    }

    /// <summary>Performs the presentation style operation.</summary>
    public OoxmlThemeBuilder PresentationStyle(
        SlideSizePreset? slideSize = null,
        string? footerText = null,
        bool showSlideNumber = false,
        SlideTransitionKind transition = SlideTransitionKind.None)
    {
        _styles = _styles with
        {
            PresentationSlideSize = slideSize ?? _styles.PresentationSlideSize,
            PresentationFooterText = string.IsNullOrWhiteSpace(footerText) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(footerText.Trim()),
            PresentationShowSlideNumber = showSlideNumber,
            PresentationTransitionKind = transition
        };
        return this;
    }

    /// <summary>Performs the watermark operation.</summary>
    public OoxmlThemeBuilder Watermark(
        string? text,
        string? colorHex = null,
        double opacity = 0.20,
        double rotationDegrees = -45.0)
    {
        _styles = _styles with
        {
            DefaultWatermarkText = string.IsNullOrWhiteSpace(text) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(text.Trim()),
            DefaultWatermarkColorHex = string.IsNullOrWhiteSpace(colorHex) ? _styles.DefaultWatermarkColorHex : DocumentColor.NormalizeHex(colorHex),
            DefaultWatermarkOpacity = Math.Clamp(opacity, 0.05, 1.0),
            DefaultWatermarkRotation = rotationDegrees
        };
        return this;
    }

    /// <summary>Performs the background operation.</summary>
    public OoxmlThemeBuilder Background(
        string? pageColorHex,
        string? slideGradientEndHex = null,
        double gradientAngleDegrees = 135.0)
    {
        _styles = _styles with
        {
            DefaultPageBackgroundHex = string.IsNullOrWhiteSpace(pageColorHex) ? null : DocumentColor.NormalizeHex(pageColorHex),
            DefaultSlideGradientEndHex = string.IsNullOrWhiteSpace(slideGradientEndHex) ? null : DocumentColor.NormalizeHex(slideGradientEndHex),
            DefaultSlideGradientAngle = gradientAngleDegrees
        };
        return this;
    }

    internal OoxmlThemeBuilder WithColors(OoxmlThemeColors colors)
    {
        _colors = colors;
        _hasExplicitChartPalette = true;
        return this;
    }

    internal OoxmlThemeBuilder WithTypography(OoxmlTypographyStyle typography)
    {
        _typography = typography;
        return this;
    }

    internal OoxmlThemeBuilder WithStyles(OoxmlDocumentStyleDefaults styles)
    {
        _styles = styles;
        return this;
    }

    /// <summary>Performs the build operation.</summary>
    public OoxmlTheme Build() =>
        new(_name, _description, _isDark, _author, _version, _colors, _typography, _styles);

    private OoxmlThemeBuilder RefreshDefaultChartPalette()
    {
        if (!_hasExplicitChartPalette)
        {
            _colors = _colors with
            {
                ChartPalette = new[]
                {
                    _colors.Primary,
                    _colors.Accent,
                    _colors.Success,
                    _colors.Warning,
                    _colors.Danger,
                    _colors.PrimaryDark
                }
            };
        }
        return this;
    }

    internal static string BlendHex(string fgHex, string bgHex, double bgWeight)
    {
        byte fr = byte.Parse(fgHex.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte fg = byte.Parse(fgHex.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte fb = byte.Parse(fgHex.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        byte br = byte.Parse(bgHex.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte bg = byte.Parse(bgHex.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte bb = byte.Parse(bgHex.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        double fgWeight = 1.0 - bgWeight;
        byte r = (byte)Math.Clamp((int)Math.Round(fr * fgWeight + br * bgWeight), 0, 255);
        byte g = (byte)Math.Clamp((int)Math.Round(fg * fgWeight + bg * bgWeight), 0, 255);
        byte b = (byte)Math.Clamp((int)Math.Round(fb * fgWeight + bb * bgWeight), 0, 255);
        return string.Create(6, (r, g, b), static (span, rgb) =>
        {
            rgb.r.TryFormat(span[..2], out _, "X2", CultureInfo.InvariantCulture);
            rgb.g.TryFormat(span.Slice(2, 2), out _, "X2", CultureInfo.InvariantCulture);
            rgb.b.TryFormat(span.Slice(4, 2), out _, "X2", CultureInfo.InvariantCulture);
        });
    }
}

/// <summary>
/// Curated built-in OOXML theme presets covering light, dark, corporate, editorial, and vibrant palettes.
/// </summary>
public static class OoxmlThemePresets
{
    /// <summary>Gets or sets the fluent light.</summary>
    public static OoxmlTheme FluentLight { get; } = CreatePreset(
        "FluentLight",
        "Fluent 2 light theme with crisp card surfaces and Microsoft blue brand accent.",
        isDark: false,
        BuildColors("0F6CBD", "115EA3", "EBF3FC", "038387", "F5F5F5", "FFFFFF", "FAFAFA", "F3F2F1",
            "E0E0E0", "D1D1D1", "242424", "616161", "8A8A8A", "FFFFFF",
            "107C10", "DFF6DD", "F7630C", "FFF4CE", "D13438", "FDE7E9", "0F6CBD", "7030A0"),
        new OoxmlTypographyStyle(),
        new OoxmlDocumentStyleDefaults
        {
            WordTablePreset = WordTablePreset.FluentCard,
            ExcelTableStyle = "TableStyleMedium2",
            ExcelPivotStyle = "PivotStyleMedium9"
        });

    /// <summary>Gets or sets the fluent dark.</summary>
    public static OoxmlTheme FluentDark { get; } = CreatePreset(
        "FluentDark",
        "Fluent 2 dark theme with elevated charcoal surfaces and luminous sky-blue accent.",
        isDark: true,
        BuildColors("4CC2FF", "0F6CBD", "163554", "4FD1C5", "1F1F1F", "292929", "242424", "161616",
            "3D3D3D", "525252", "FFFFFF", "C8C8C8", "9E9E9E", "000000",
            "6CCB5F", "1B3B1B", "FCE100", "433519", "FF99A4", "442726", "4CC2FF", "C084FC"),
        new OoxmlTypographyStyle(),
        new OoxmlDocumentStyleDefaults
        {
            WordTablePreset = WordTablePreset.FluentCard,
            ExcelTableStyle = "TableStyleDark1",
            ExcelPivotStyle = "PivotStyleDark2",
            DefaultPageBackgroundHex = "1F1F1F",
            DefaultWatermarkColorHex = "525252"
        });

    /// <summary>Gets or sets the corporate navy.</summary>
    public static OoxmlTheme CorporateNavy { get; } = CreatePreset(
        "CorporateNavy",
        "Executive navy and slate corporate report theme.",
        isDark: false,
        BuildColors("1B365D", "102340", "E8EEF5", "2B6CB0", "F7F9FC", "FFFFFF", "F0F4F8", "EDF2F7",
            "CBD5E1", "94A3B8", "1E293B", "475569", "64748B", "FFFFFF",
            "15803D", "DCFCE7", "D97706", "FEF3C7", "DC2626", "FEE2E2", "2B6CB0", "553C9A"),
        new OoxmlTypographyStyle(),
        new OoxmlDocumentStyleDefaults
        {
            WordTablePreset = WordTablePreset.HeaderAccent,
            ExcelTableStyle = "TableStyleMedium9",
            ExcelPivotStyle = "PivotStyleMedium9"
        });

    /// <summary>Gets or sets the executive emerald.</summary>
    public static OoxmlTheme ExecutiveEmerald { get; } = CreatePreset(
        "ExecutiveEmerald",
        "Financial and sustainability theme anchored in deep emerald green.",
        isDark: false,
        BuildColors("0F5132", "0A3622", "E6F4ED", "198754", "F4F9F6", "FFFFFF", "ECF5F0", "E8F0EB",
            "C7DDD1", "9BC2AD", "162B20", "3F5E4D", "6B8777", "FFFFFF",
            "198754", "D1E7DD", "CA8A04", "FEF9C3", "C81E1E", "FEE2E2", "0F5132", "5B21B6"),
        new OoxmlTypographyStyle(),
        new OoxmlDocumentStyleDefaults
        {
            WordTablePreset = WordTablePreset.Grid,
            ExcelTableStyle = "TableStyleMedium7",
            ExcelPivotStyle = "PivotStyleMedium7"
        });

    /// <summary>Gets or sets the minimal monochrome.</summary>
    public static OoxmlTheme MinimalMonochrome { get; } = CreatePreset(
        "MinimalMonochrome",
        "Clean neutral grayscale theme for technical documentation and specs.",
        isDark: false,
        BuildColors("18181B", "09090B", "F4F4F5", "52525B", "FAFAFA", "FFFFFF", "F4F4F5", "F4F4F5",
            "E4E4E7", "A1A1AA", "18181B", "52525B", "71717A", "FFFFFF",
            "166534", "DCFCE7", "B45309", "FEF3C7", "B91C1C", "FEE2E2", "27272A", "52525B"),
        new OoxmlTypographyStyle(),
        new OoxmlDocumentStyleDefaults
        {
            WordTablePreset = WordTablePreset.Plain,
            ExcelTableStyle = "TableStyleLight1",
            ExcelPivotStyle = "PivotStyleLight16"
        });

    /// <summary>Gets or sets the warm editorial.</summary>
    public static OoxmlTheme WarmEditorial { get; } = CreatePreset(
        "WarmEditorial",
        "Warm paper editorial theme with Georgia serif typography and terracotta accent.",
        isDark: false,
        BuildColors("9A3412", "7C2D12", "FFEDD5", "B45309", "FDF8F3", "FFFFFF", "F9EFE5", "F5EBE0",
            "E7D8C9", "D6BEA8", "292524", "57534E", "78716C", "FFFFFF",
            "15803D", "DCFCE7", "B45309", "FEF3C7", "B91C1C", "FEE2E2", "9A3412", "6B21A8"),
        new OoxmlTypographyStyle
        {
            HeadingFont = "Georgia",
            BodyFont = "Georgia",
            EastAsiaFont = "Microsoft JhengHei",
            MonoFont = "Consolas"
        },
        new OoxmlDocumentStyleDefaults
        {
            WordTablePreset = WordTablePreset.Striped,
            ExcelTableStyle = "TableStyleMedium3",
            ExcelPivotStyle = "PivotStyleMedium3"
        });

    /// <summary>Gets or sets the ocean teal.</summary>
    public static OoxmlTheme OceanTeal { get; } = CreatePreset(
        "OceanTeal",
        "Modern analytics theme combining deep cyan-teal with sky-blue highlights.",
        isDark: false,
        BuildColors("0E7490", "155E75", "E0F2FE", "0284C7", "F0F9FF", "FFFFFF", "E6F4FA", "E2F0F7",
            "BAE6FD", "7DD3FC", "0F172A", "334155", "64748B", "FFFFFF",
            "0D9488", "CCFBF1", "D97706", "FEF3C7", "E11D48", "FFE4E6", "0284C7", "6D28D9"),
        new OoxmlTypographyStyle(),
        new OoxmlDocumentStyleDefaults
        {
            WordTablePreset = WordTablePreset.FluentCard,
            ExcelTableStyle = "TableStyleMedium4",
            ExcelPivotStyle = "PivotStyleMedium4"
        });

    /// <summary>Gets or sets the royal plum.</summary>
    public static OoxmlTheme RoyalPlum { get; } = CreatePreset(
        "RoyalPlum",
        "Creative strategy deck theme featuring rich royal violet and lavender surfaces.",
        isDark: false,
        BuildColors("6D28D9", "5B21B6", "EDE9FE", "9333EA", "FAF5FF", "FFFFFF", "F3E8FF", "EFE6FA",
            "DDD6FE", "C4B5FD", "1E1B4B", "4C1D95", "7C3AED", "FFFFFF",
            "059669", "D1FAE5", "D97706", "FEF3C7", "DC2626", "FEE2E2", "6D28D9", "A21CAF"),
        new OoxmlTypographyStyle(),
        new OoxmlDocumentStyleDefaults
        {
            WordTablePreset = WordTablePreset.HeaderAccent,
            ExcelTableStyle = "TableStyleMedium6",
            ExcelPivotStyle = "PivotStyleMedium6"
        });

    /// <summary>Gets or sets the all.</summary>
    public static IReadOnlyList<OoxmlTheme> All { get; } = Array.AsReadOnly(new[]
    {
        FluentLight,
        FluentDark,
        CorporateNavy,
        ExecutiveEmerald,
        MinimalMonochrome,
        WarmEditorial,
        OceanTeal,
        RoyalPlum
    });

    /// <summary>Performs the list names operation.</summary>
    public static IReadOnlyList<string> ListNames()
    {
        var names = new string[All.Count];
        for (int i = 0; i < All.Count; i++) names[i] = All[i].Name;
        return Array.AsReadOnly(names);
    }

    /// <summary>Attempts to resolve a built-in preset theme by name without filesystem probing.</summary>
    internal static bool TryGetByName(string? name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out OoxmlTheme? theme)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            string normalized = NormalizePresetKey(name);
            foreach (OoxmlTheme preset in All)
            {
                if (string.Equals(NormalizePresetKey(preset.Name), normalized, StringComparison.OrdinalIgnoreCase))
                {
                    theme = preset;
                    return true;
                }
            }
        }

        theme = null;
        return false;
    }

    /// <summary>Performs the get by name operation.</summary>
    public static OoxmlTheme GetByName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (TryGetByName(name, out OoxmlTheme? preset))
        {
            return preset;
        }

        throw new KeyNotFoundException(
            $"Unknown OOXML theme preset '{name}'. Available presets: {string.Join(", ", ListNames())}.");
    }

    private static OoxmlThemeColors BuildColors(
        string primary, string primaryDark, string primaryTint, string accent,
        string canvas, string card, string subtle, string codeBg,
        string strokeSubtle, string strokeStrong,
        string textPrimary, string textSecondary, string textMuted, string textOnPrimary,
        string success, string successTint, string warning, string warningTint,
        string danger, string dangerTint, string hyperlink, string followed) => new()
        {
            Primary = primary, PrimaryDark = primaryDark, PrimaryTint = primaryTint, Accent = accent,
            Canvas = canvas, Card = card, Subtle = subtle, CodeBackground = codeBg,
            StrokeSubtle = strokeSubtle, StrokeStrong = strokeStrong,
            TextPrimary = textPrimary, TextSecondary = textSecondary, TextMuted = textMuted, TextOnPrimary = textOnPrimary,
            Success = success, SuccessTint = successTint, Warning = warning, WarningTint = warningTint,
            Danger = danger, DangerTint = dangerTint, Hyperlink = hyperlink, FollowedHyperlink = followed,
            ChartPalette = new[] { primary, accent, success, warning, danger, primaryDark }
        };

    private static OoxmlTheme CreatePreset(
        string name,
        string description,
        bool isDark,
        OoxmlThemeColors colors,
        OoxmlTypographyStyle typography,
        OoxmlDocumentStyleDefaults styles) =>
        new(name, description, isDark, "Morion AIVA", "1.0", colors, typography, styles);

    private static string NormalizePresetKey(string raw)
    {
        Span<char> buffer = raw.Length <= 256 ? stackalloc char[raw.Length] : new char[raw.Length];
        int len = 0;
        foreach (char c in raw)
        {
            if (c is not ('-' or '_' or ' ')) buffer[len++] = char.ToLowerInvariant(c);
        }
        return new string(buffer[..len]);
    }
}
