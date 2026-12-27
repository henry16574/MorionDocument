using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Morion.Document.Presentation;

namespace Morion.Document.Styling;

/// <summary>
/// Normalized 6-digit uppercase RGB hex color palette for an <see cref="OoxmlTheme"/>.
/// </summary>
public sealed record OoxmlThemeColors
{
    private readonly string _primary = DocumentFluentPalette.BrandPrimary;
    private readonly string _primaryDark = DocumentFluentPalette.BrandPrimaryDark;
    private readonly string _primaryTint = DocumentFluentPalette.BrandPrimaryTint;
    private readonly string _accent = DocumentFluentPalette.BrandAccent;
    private readonly string _canvas = DocumentFluentPalette.SurfaceCanvas;
    private readonly string _card = DocumentFluentPalette.SurfaceCard;
    private readonly string _subtle = DocumentFluentPalette.SurfaceSubtle;
    private readonly string _codeBackground = DocumentFluentPalette.SurfaceCode;
    private readonly string _strokeSubtle = DocumentFluentPalette.StrokeSubtle;
    private readonly string _strokeStrong = DocumentFluentPalette.StrokeStrong;
    private readonly string _textPrimary = DocumentFluentPalette.TextPrimary;
    private readonly string _textSecondary = DocumentFluentPalette.TextSecondary;
    private readonly string _textMuted = DocumentFluentPalette.TextMuted;
    private readonly string _textOnPrimary = DocumentFluentPalette.TextOnBrand;
    private readonly string _success = DocumentFluentPalette.SemanticSuccess;
    private readonly string _successTint = DocumentFluentPalette.SemanticSuccessTint;
    private readonly string _warning = DocumentFluentPalette.SemanticWarning;
    private readonly string _warningTint = DocumentFluentPalette.SemanticWarningTint;
    private readonly string _danger = DocumentFluentPalette.SemanticDanger;
    private readonly string _dangerTint = DocumentFluentPalette.SemanticDangerTint;
    private readonly string _hyperlink = DocumentFluentPalette.BrandPrimary;
    private readonly string _followedHyperlink = "7030A0";
    private readonly IReadOnlyList<string> _chartPalette = Array.AsReadOnly(new[]
    {
        DocumentFluentPalette.BrandPrimary,
        DocumentFluentPalette.BrandAccent,
        DocumentFluentPalette.SemanticSuccess,
        DocumentFluentPalette.SemanticWarning,
        DocumentFluentPalette.SemanticDanger,
        DocumentFluentPalette.BrandPrimaryDark
    });

    /// <summary>Gets or sets the primary.</summary>
    public string Primary { get => _primary; init => _primary = NormalizeColor(value, DocumentFluentPalette.BrandPrimary); }
    /// <summary>Gets or sets the primary dark.</summary>
    public string PrimaryDark { get => _primaryDark; init => _primaryDark = NormalizeColor(value, DocumentFluentPalette.BrandPrimaryDark); }
    /// <summary>Gets or sets the primary tint.</summary>
    public string PrimaryTint { get => _primaryTint; init => _primaryTint = NormalizeColor(value, DocumentFluentPalette.BrandPrimaryTint); }
    /// <summary>Gets or sets the accent.</summary>
    public string Accent { get => _accent; init => _accent = NormalizeColor(value, DocumentFluentPalette.BrandAccent); }
    /// <summary>Gets or sets the canvas.</summary>
    public string Canvas { get => _canvas; init => _canvas = NormalizeColor(value, DocumentFluentPalette.SurfaceCanvas); }
    /// <summary>Gets or sets the card.</summary>
    public string Card { get => _card; init => _card = NormalizeColor(value, DocumentFluentPalette.SurfaceCard); }
    /// <summary>Gets or sets the subtle.</summary>
    public string Subtle { get => _subtle; init => _subtle = NormalizeColor(value, DocumentFluentPalette.SurfaceSubtle); }
    /// <summary>Gets or sets the code background.</summary>
    public string CodeBackground { get => _codeBackground; init => _codeBackground = NormalizeColor(value, DocumentFluentPalette.SurfaceCode); }
    /// <summary>Gets or sets the stroke subtle.</summary>
    public string StrokeSubtle { get => _strokeSubtle; init => _strokeSubtle = NormalizeColor(value, DocumentFluentPalette.StrokeSubtle); }
    /// <summary>Gets or sets the stroke strong.</summary>
    public string StrokeStrong { get => _strokeStrong; init => _strokeStrong = NormalizeColor(value, DocumentFluentPalette.StrokeStrong); }
    /// <summary>Gets or sets the text primary.</summary>
    public string TextPrimary { get => _textPrimary; init => _textPrimary = NormalizeColor(value, DocumentFluentPalette.TextPrimary); }
    /// <summary>Gets or sets the text secondary.</summary>
    public string TextSecondary { get => _textSecondary; init => _textSecondary = NormalizeColor(value, DocumentFluentPalette.TextSecondary); }
    /// <summary>Gets or sets the text muted.</summary>
    public string TextMuted { get => _textMuted; init => _textMuted = NormalizeColor(value, DocumentFluentPalette.TextMuted); }
    /// <summary>Gets or sets the text on primary.</summary>
    public string TextOnPrimary { get => _textOnPrimary; init => _textOnPrimary = NormalizeColor(value, DocumentFluentPalette.TextOnBrand); }
    /// <summary>Gets or sets the success.</summary>
    public string Success { get => _success; init => _success = NormalizeColor(value, DocumentFluentPalette.SemanticSuccess); }
    /// <summary>Gets or sets the success tint.</summary>
    public string SuccessTint { get => _successTint; init => _successTint = NormalizeColor(value, DocumentFluentPalette.SemanticSuccessTint); }
    /// <summary>Gets or sets the warning.</summary>
    public string Warning { get => _warning; init => _warning = NormalizeColor(value, DocumentFluentPalette.SemanticWarning); }
    /// <summary>Gets or sets the warning tint.</summary>
    public string WarningTint { get => _warningTint; init => _warningTint = NormalizeColor(value, DocumentFluentPalette.SemanticWarningTint); }
    /// <summary>Gets or sets the danger.</summary>
    public string Danger { get => _danger; init => _danger = NormalizeColor(value, DocumentFluentPalette.SemanticDanger); }
    /// <summary>Gets or sets the danger tint.</summary>
    public string DangerTint { get => _dangerTint; init => _dangerTint = NormalizeColor(value, DocumentFluentPalette.SemanticDangerTint); }
    /// <summary>Gets or sets the hyperlink.</summary>
    public string Hyperlink { get => _hyperlink; init => _hyperlink = NormalizeColor(value, DocumentFluentPalette.BrandPrimary); }
    /// <summary>Gets or sets the followed hyperlink.</summary>
    public string FollowedHyperlink { get => _followedHyperlink; init => _followedHyperlink = NormalizeColor(value, "7030A0"); }

    /// <summary>Gets or configures chart palette.</summary>
    public IReadOnlyList<string> ChartPalette
    {
        get => _chartPalette;
        init
        {
            if (value is null || value.Count == 0)
            {
                _chartPalette = Array.AsReadOnly(new[]
                {
                    _primary, _accent, _success, _warning, _danger, _primaryDark
                });
                return;
            }

            var normalized = new string[value.Count];
            for (int i = 0; i < value.Count; i++)
            {
                normalized[i] = DocumentColor.NormalizeHex(value[i], _primary);
            }
            _chartPalette = Array.AsReadOnly(normalized);
        }
    }

    /// <summary>Performs the equals operation.</summary>
    public bool Equals(OoxmlThemeColors? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;
        return string.Equals(Primary, other.Primary, StringComparison.Ordinal)
            && string.Equals(PrimaryDark, other.PrimaryDark, StringComparison.Ordinal)
            && string.Equals(PrimaryTint, other.PrimaryTint, StringComparison.Ordinal)
            && string.Equals(Accent, other.Accent, StringComparison.Ordinal)
            && string.Equals(Canvas, other.Canvas, StringComparison.Ordinal)
            && string.Equals(Card, other.Card, StringComparison.Ordinal)
            && string.Equals(Subtle, other.Subtle, StringComparison.Ordinal)
            && string.Equals(CodeBackground, other.CodeBackground, StringComparison.Ordinal)
            && string.Equals(StrokeSubtle, other.StrokeSubtle, StringComparison.Ordinal)
            && string.Equals(StrokeStrong, other.StrokeStrong, StringComparison.Ordinal)
            && string.Equals(TextPrimary, other.TextPrimary, StringComparison.Ordinal)
            && string.Equals(TextSecondary, other.TextSecondary, StringComparison.Ordinal)
            && string.Equals(TextMuted, other.TextMuted, StringComparison.Ordinal)
            && string.Equals(TextOnPrimary, other.TextOnPrimary, StringComparison.Ordinal)
            && string.Equals(Success, other.Success, StringComparison.Ordinal)
            && string.Equals(SuccessTint, other.SuccessTint, StringComparison.Ordinal)
            && string.Equals(Warning, other.Warning, StringComparison.Ordinal)
            && string.Equals(WarningTint, other.WarningTint, StringComparison.Ordinal)
            && string.Equals(Danger, other.Danger, StringComparison.Ordinal)
            && string.Equals(DangerTint, other.DangerTint, StringComparison.Ordinal)
            && string.Equals(Hyperlink, other.Hyperlink, StringComparison.Ordinal)
            && string.Equals(FollowedHyperlink, other.FollowedHyperlink, StringComparison.Ordinal)
            && ChartPalette.SequenceEqual(other.ChartPalette, StringComparer.Ordinal);
    }

    /// <summary>Performs the get hash code operation.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Primary, StringComparer.Ordinal);
        hash.Add(PrimaryDark, StringComparer.Ordinal);
        hash.Add(PrimaryTint, StringComparer.Ordinal);
        hash.Add(Accent, StringComparer.Ordinal);
        hash.Add(Canvas, StringComparer.Ordinal);
        hash.Add(Card, StringComparer.Ordinal);
        hash.Add(Subtle, StringComparer.Ordinal);
        hash.Add(CodeBackground, StringComparer.Ordinal);
        hash.Add(StrokeSubtle, StringComparer.Ordinal);
        hash.Add(StrokeStrong, StringComparer.Ordinal);
        hash.Add(TextPrimary, StringComparer.Ordinal);
        hash.Add(TextSecondary, StringComparer.Ordinal);
        hash.Add(TextMuted, StringComparer.Ordinal);
        hash.Add(TextOnPrimary, StringComparer.Ordinal);
        hash.Add(Success, StringComparer.Ordinal);
        hash.Add(SuccessTint, StringComparer.Ordinal);
        hash.Add(Warning, StringComparer.Ordinal);
        hash.Add(WarningTint, StringComparer.Ordinal);
        hash.Add(Danger, StringComparer.Ordinal);
        hash.Add(DangerTint, StringComparer.Ordinal);
        hash.Add(Hyperlink, StringComparer.Ordinal);
        hash.Add(FollowedHyperlink, StringComparer.Ordinal);
        foreach (string item in ChartPalette)
        {
            hash.Add(item, StringComparer.Ordinal);
        }
        return hash.ToHashCode();
    }

    private static string NormalizeColor(string? hex, string fallback) =>
        string.IsNullOrWhiteSpace(hex) ? fallback : DocumentColor.NormalizeHex(hex, fallback);
}

/// <summary>
/// Font families, heading scale, and line spacing settings for an <see cref="OoxmlTheme"/>.
/// </summary>
public sealed record OoxmlTypographyStyle
{
    /// <summary>Gets or sets the heading font.</summary>
    public string HeadingFont { get; init; } = "Segoe UI";
    /// <summary>Gets or sets the body font.</summary>
    public string BodyFont { get; init; } = "Segoe UI";
    /// <summary>Gets or sets the east asia font.</summary>
    public string EastAsiaFont { get; init; } = "Microsoft JhengHei";
    /// <summary>Gets or sets the mono font.</summary>
    public string MonoFont { get; init; } = "Consolas";
    /// <summary>Gets or sets the title size pt.</summary>
    public double TitleSizePt { get; init; } = 22.0;
    /// <summary>Gets or sets the subtitle size pt.</summary>
    public double SubtitleSizePt { get; init; } = 12.5;
    /// <summary>Gets or sets the h1 size pt.</summary>
    public double H1SizePt { get; init; } = 16.0;
    /// <summary>Gets or sets the h2 size pt.</summary>
    public double H2SizePt { get; init; } = 13.5;
    /// <summary>Gets or sets the h3 size pt.</summary>
    public double H3SizePt { get; init; } = 11.5;
    /// <summary>Gets or sets the h4 size pt.</summary>
    public double H4SizePt { get; init; } = 10.5;
    /// <summary>Gets or sets the body size pt.</summary>
    public double BodySizePt { get; init; } = 10.5;
    /// <summary>Gets or sets the excel font size pt.</summary>
    public double ExcelFontSizePt { get; init; } = 11.0;
    /// <summary>Gets or sets the line spacing.</summary>
    public double LineSpacing { get; init; } = 1.15;
}

/// <summary>
/// Cross-format document style defaults (Word, Excel, PowerPoint, watermark, and background) for an <see cref="OoxmlTheme"/>.
/// </summary>
public sealed record OoxmlDocumentStyleDefaults
{
    private readonly string _defaultWatermarkColorHex = "C8C8C8";
    private readonly string? _defaultPageBackgroundHex;
    private readonly string? _defaultSlideGradientEndHex;

    /// <summary>Gets or sets the word table preset.</summary>
    public WordTablePreset WordTablePreset { get; init; } = WordTablePreset.FluentCard;
    /// <summary>Gets or sets the word header text.</summary>
    public string? WordHeaderText { get; init; }
    /// <summary>Gets or sets the word footer text.</summary>
    public string? WordFooterText { get; init; }
    /// <summary>Gets or sets the word include page numbers.</summary>
    public bool WordIncludePageNumbers { get; init; }
    /// <summary>Gets or sets the word margin inches.</summary>
    public double WordMarginInches { get; init; } = 0.85;
    /// <summary>Gets or sets the excel table style.</summary>
    public string ExcelTableStyle { get; init; } = "TableStyleMedium2";
    /// <summary>Gets or sets the excel pivot style.</summary>
    public string ExcelPivotStyle { get; init; } = "PivotStyleMedium9";
    /// <summary>Gets or sets the presentation slide size.</summary>
    public SlideSizePreset PresentationSlideSize { get; init; } = SlideSizePreset.Widescreen16x9;
    /// <summary>Gets or sets the presentation footer text.</summary>
    public string? PresentationFooterText { get; init; }
    /// <summary>Gets or sets the presentation show slide number.</summary>
    public bool PresentationShowSlideNumber { get; init; }
    /// <summary>Gets or sets the presentation transition kind.</summary>
    public SlideTransitionKind PresentationTransitionKind { get; init; } = SlideTransitionKind.None;
    /// <summary>Gets or sets the default watermark text.</summary>
    public string? DefaultWatermarkText { get; init; }

    /// <summary>Gets or configures default watermark color hex.</summary>
    public string DefaultWatermarkColorHex
    {
        get => _defaultWatermarkColorHex;
        init => _defaultWatermarkColorHex = string.IsNullOrWhiteSpace(value)
            ? "C8C8C8"
            : DocumentColor.NormalizeHex(value, "C8C8C8");
    }

    /// <summary>Gets or sets the default watermark opacity.</summary>
    public double DefaultWatermarkOpacity { get; init; } = 0.20;
    /// <summary>Gets or sets the default watermark rotation.</summary>
    public double DefaultWatermarkRotation { get; init; } = -45.0;

    /// <summary>Gets or configures default page background hex.</summary>
    public string? DefaultPageBackgroundHex
    {
        get => _defaultPageBackgroundHex;
        init => _defaultPageBackgroundHex = string.IsNullOrWhiteSpace(value)
            ? null
            : DocumentColor.NormalizeHex(value);
    }

    /// <summary>Gets or configures default slide gradient end hex.</summary>
    public string? DefaultSlideGradientEndHex
    {
        get => _defaultSlideGradientEndHex;
        init => _defaultSlideGradientEndHex = string.IsNullOrWhiteSpace(value)
            ? null
            : DocumentColor.NormalizeHex(value);
    }

    /// <summary>Gets or sets the default slide gradient angle.</summary>
    public double DefaultSlideGradientAngle { get; init; } = 135.0;
}

/// <summary>
/// Optional package codec hook registered by OOXML layers so pure Core/PDF builders can load
/// <c>.thmx</c>, <c>.xml</c>, or Office package themes without referencing <c>OoxmlThemeXmlCodec</c>.
/// </summary>
internal interface IOoxmlThemePackageCodec
{
    /// <summary>Loads an <see cref="OoxmlTheme"/> from a non-JSON theme or Office package path.</summary>
    OoxmlTheme Load(string path);
}

/// <summary>
/// Unified OOXML theme definition spanning Word, PowerPoint, Excel, and Office <c>.thmx</c> / JSON codecs.
/// </summary>
public sealed class OoxmlTheme
{
    internal static IOoxmlThemePackageCodec? PackageCodec { get; set; }
    /// <summary>Initializes a new instance of <see cref="OoxmlTheme"/>.</summary>
    public OoxmlTheme(
        string name = "Custom",
        string? description = null,
        bool isDark = false,
        string? author = null,
        string version = "1.0",
        OoxmlThemeColors? colors = null,
        OoxmlTypographyStyle? typography = null,
        OoxmlDocumentStyleDefaults? styles = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim());
        Description = string.IsNullOrWhiteSpace(description) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(description.Trim());
        IsDark = isDark;
        Author = string.IsNullOrWhiteSpace(author) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(author.Trim());
        Version = string.IsNullOrWhiteSpace(version) ? "1.0" : OoxmlXmlSecurity.StripInvalidXmlChars(version.Trim());
        Colors = colors ?? new OoxmlThemeColors();
        Typography = typography ?? new OoxmlTypographyStyle();
        Styles = styles ?? new OoxmlDocumentStyleDefaults();
    }

    /// <summary>Gets or sets the name.</summary>
    public string Name { get; }
    /// <summary>Gets or sets the description.</summary>
    public string? Description { get; }
    /// <summary>Gets or sets the is dark.</summary>
    public bool IsDark { get; }
    /// <summary>Gets or sets the author.</summary>
    public string? Author { get; }
    /// <summary>Gets or sets the version.</summary>
    public string Version { get; }
    /// <summary>Gets or sets the colors.</summary>
    public OoxmlThemeColors Colors { get; }
    /// <summary>Gets or sets the typography.</summary>
    public OoxmlTypographyStyle Typography { get; }
    /// <summary>Gets or sets the styles.</summary>
    public OoxmlDocumentStyleDefaults Styles { get; }

    /// <summary>Performs the create operation.</summary>
    public static OoxmlThemeBuilder Create(string name = "Custom") => new(name);

    /// <summary>Performs the from preset operation.</summary>
    public static OoxmlTheme FromPreset(string presetName) => OoxmlThemePresets.GetByName(presetName);

    /// <summary>Performs the from json operation.</summary>
    public static OoxmlTheme FromJson(string json) => OoxmlThemeJsonSerializer.Deserialize(json);

    /// <summary>Performs the load json operation.</summary>
    public static OoxmlTheme LoadJson(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string json = File.ReadAllText(path);
        return FromJson(json);
    }

    /// <summary>Performs the to builder operation.</summary>
    public OoxmlThemeBuilder ToBuilder(string? newName = null) =>
        new(this, newName);

    /// <summary>Performs the to json operation.</summary>
    public string ToJson(bool indented = true) =>
        OoxmlThemeJsonSerializer.Serialize(this, indented);

    /// <summary>Performs the save json operation.</summary>
    public void SaveJson(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        EnsureParentDirectory(path);
        File.WriteAllText(path, ToJson(indented: true));
    }

    internal static void EnsureParentDirectory(string path)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }
}
