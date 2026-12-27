using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Morion.Document.Presentation;

namespace Morion.Document.Styling;

internal sealed class OoxmlThemeJsonDto
{
    public string? Name { get; set; }
    public string? Description { get; set; }
    public bool IsDark { get; set; }
    public string? Author { get; set; }
    public string? Version { get; set; }
    public OoxmlThemeColorsDto? Colors { get; set; }
    public OoxmlTypographyDto? Typography { get; set; }
    public OoxmlDocumentStyleDefaultsDto? Styles { get; set; }
}

internal sealed class OoxmlThemeColorsDto
{
    public string? Primary { get; set; }
    public string? PrimaryDark { get; set; }
    public string? PrimaryTint { get; set; }
    public string? Accent { get; set; }
    public string? Canvas { get; set; }
    public string? Card { get; set; }
    public string? Subtle { get; set; }
    public string? CodeBackground { get; set; }
    public string? StrokeSubtle { get; set; }
    public string? StrokeStrong { get; set; }
    public string? TextPrimary { get; set; }
    public string? TextSecondary { get; set; }
    public string? TextMuted { get; set; }
    public string? TextOnPrimary { get; set; }
    public string? Success { get; set; }
    public string? SuccessTint { get; set; }
    public string? Warning { get; set; }
    public string? WarningTint { get; set; }
    public string? Danger { get; set; }
    public string? DangerTint { get; set; }
    public string? Hyperlink { get; set; }
    public string? FollowedHyperlink { get; set; }
    public List<string>? ChartPalette { get; set; }
}

internal sealed class OoxmlTypographyDto
{
    public string? HeadingFont { get; set; }
    public string? BodyFont { get; set; }
    public string? EastAsiaFont { get; set; }
    public string? MonoFont { get; set; }
    public double? TitleSizePt { get; set; }
    public double? SubtitleSizePt { get; set; }
    public double? H1SizePt { get; set; }
    public double? H2SizePt { get; set; }
    public double? H3SizePt { get; set; }
    public double? H4SizePt { get; set; }
    public double? BodySizePt { get; set; }
    public double? ExcelFontSizePt { get; set; }
    public double? LineSpacing { get; set; }
}

internal sealed class OoxmlDocumentStyleDefaultsDto
{
    public string? WordTablePreset { get; set; }
    public string? WordHeaderText { get; set; }
    public string? WordFooterText { get; set; }
    public bool? WordIncludePageNumbers { get; set; }
    public double? WordMarginInches { get; set; }
    public string? ExcelTableStyle { get; set; }
    public string? ExcelPivotStyle { get; set; }
    public string? PresentationSlideSize { get; set; }
    public string? PresentationFooterText { get; set; }
    public bool? PresentationShowSlideNumber { get; set; }
    public string? PresentationTransitionKind { get; set; }
    public string? DefaultWatermarkText { get; set; }
    public string? DefaultWatermarkColorHex { get; set; }
    public double? DefaultWatermarkOpacity { get; set; }
    public double? DefaultWatermarkRotation { get; set; }
    public string? DefaultPageBackgroundHex { get; set; }
    public string? DefaultSlideGradientEndHex { get; set; }
    public double? DefaultSlideGradientAngle { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(OoxmlThemeJsonDto))]
internal sealed partial class OoxmlThemeJsonContext : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(OoxmlThemeJsonDto))]
internal sealed partial class OoxmlThemeIndentedJsonContext : JsonSerializerContext
{
}

internal static class OoxmlThemeJsonSerializer
{
    public static string Serialize(OoxmlTheme theme, bool indented)
    {
        ArgumentNullException.ThrowIfNull(theme);
        OoxmlThemeJsonDto dto = ToDto(theme);
        return indented
            ? JsonSerializer.Serialize(dto, OoxmlThemeIndentedJsonContext.Default.OoxmlThemeJsonDto)
            : JsonSerializer.Serialize(dto, OoxmlThemeJsonContext.Default.OoxmlThemeJsonDto);
    }

    public static OoxmlTheme Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        OoxmlThemeJsonDto? dto = JsonSerializer.Deserialize(json, OoxmlThemeJsonContext.Default.OoxmlThemeJsonDto);
        if (dto is null)
        {
            throw new InvalidDataException("Theme JSON deserialized to null.");
        }

        return FromDto(dto);
    }

    private static OoxmlThemeJsonDto ToDto(OoxmlTheme theme)
    {
        OoxmlThemeColors c = theme.Colors;
        OoxmlTypographyStyle t = theme.Typography;
        OoxmlDocumentStyleDefaults s = theme.Styles;

        return new OoxmlThemeJsonDto
        {
            Name = theme.Name,
            Description = theme.Description,
            IsDark = theme.IsDark,
            Author = theme.Author,
            Version = theme.Version,
            Colors = new OoxmlThemeColorsDto
            {
                Primary = c.Primary,
                PrimaryDark = c.PrimaryDark,
                PrimaryTint = c.PrimaryTint,
                Accent = c.Accent,
                Canvas = c.Canvas,
                Card = c.Card,
                Subtle = c.Subtle,
                CodeBackground = c.CodeBackground,
                StrokeSubtle = c.StrokeSubtle,
                StrokeStrong = c.StrokeStrong,
                TextPrimary = c.TextPrimary,
                TextSecondary = c.TextSecondary,
                TextMuted = c.TextMuted,
                TextOnPrimary = c.TextOnPrimary,
                Success = c.Success,
                SuccessTint = c.SuccessTint,
                Warning = c.Warning,
                WarningTint = c.WarningTint,
                Danger = c.Danger,
                DangerTint = c.DangerTint,
                Hyperlink = c.Hyperlink,
                FollowedHyperlink = c.FollowedHyperlink,
                ChartPalette = new List<string>(c.ChartPalette)
            },
            Typography = new OoxmlTypographyDto
            {
                HeadingFont = t.HeadingFont,
                BodyFont = t.BodyFont,
                EastAsiaFont = t.EastAsiaFont,
                MonoFont = t.MonoFont,
                TitleSizePt = t.TitleSizePt,
                SubtitleSizePt = t.SubtitleSizePt,
                H1SizePt = t.H1SizePt,
                H2SizePt = t.H2SizePt,
                H3SizePt = t.H3SizePt,
                H4SizePt = t.H4SizePt,
                BodySizePt = t.BodySizePt,
                ExcelFontSizePt = t.ExcelFontSizePt,
                LineSpacing = t.LineSpacing
            },
            Styles = new OoxmlDocumentStyleDefaultsDto
            {
                WordTablePreset = s.WordTablePreset.ToString(),
                WordHeaderText = s.WordHeaderText,
                WordFooterText = s.WordFooterText,
                WordIncludePageNumbers = s.WordIncludePageNumbers,
                WordMarginInches = s.WordMarginInches,
                ExcelTableStyle = s.ExcelTableStyle,
                ExcelPivotStyle = s.ExcelPivotStyle,
                PresentationSlideSize = s.PresentationSlideSize.ToString(),
                PresentationFooterText = s.PresentationFooterText,
                PresentationShowSlideNumber = s.PresentationShowSlideNumber,
                PresentationTransitionKind = s.PresentationTransitionKind.ToString(),
                DefaultWatermarkText = s.DefaultWatermarkText,
                DefaultWatermarkColorHex = s.DefaultWatermarkColorHex,
                DefaultWatermarkOpacity = s.DefaultWatermarkOpacity,
                DefaultWatermarkRotation = s.DefaultWatermarkRotation,
                DefaultPageBackgroundHex = s.DefaultPageBackgroundHex,
                DefaultSlideGradientEndHex = s.DefaultSlideGradientEndHex,
                DefaultSlideGradientAngle = s.DefaultSlideGradientAngle
            }
        };
    }

    private static OoxmlTheme FromDto(OoxmlThemeJsonDto dto)
    {
        var defColors = new OoxmlThemeColors();
        OoxmlThemeColorsDto? c = dto.Colors;
        var colors = c is null
            ? defColors
            : new OoxmlThemeColors
            {
                Primary = c.Primary ?? defColors.Primary,
                PrimaryDark = c.PrimaryDark ?? defColors.PrimaryDark,
                PrimaryTint = c.PrimaryTint ?? defColors.PrimaryTint,
                Accent = c.Accent ?? defColors.Accent,
                Canvas = c.Canvas ?? defColors.Canvas,
                Card = c.Card ?? defColors.Card,
                Subtle = c.Subtle ?? defColors.Subtle,
                CodeBackground = c.CodeBackground ?? defColors.CodeBackground,
                StrokeSubtle = c.StrokeSubtle ?? defColors.StrokeSubtle,
                StrokeStrong = c.StrokeStrong ?? defColors.StrokeStrong,
                TextPrimary = c.TextPrimary ?? defColors.TextPrimary,
                TextSecondary = c.TextSecondary ?? defColors.TextSecondary,
                TextMuted = c.TextMuted ?? defColors.TextMuted,
                TextOnPrimary = c.TextOnPrimary ?? defColors.TextOnPrimary,
                Success = c.Success ?? defColors.Success,
                SuccessTint = c.SuccessTint ?? defColors.SuccessTint,
                Warning = c.Warning ?? defColors.Warning,
                WarningTint = c.WarningTint ?? defColors.WarningTint,
                Danger = c.Danger ?? defColors.Danger,
                DangerTint = c.DangerTint ?? defColors.DangerTint,
                Hyperlink = c.Hyperlink ?? defColors.Hyperlink,
                FollowedHyperlink = c.FollowedHyperlink ?? defColors.FollowedHyperlink,
                ChartPalette = c.ChartPalette is { Count: > 0 }
                    ? c.ChartPalette.ToArray()
                    : defColors.ChartPalette
            };

        var defTypo = new OoxmlTypographyStyle();
        OoxmlTypographyDto? t = dto.Typography;
        var typography = t is null
            ? defTypo
            : new OoxmlTypographyStyle
            {
                HeadingFont = string.IsNullOrWhiteSpace(t.HeadingFont) ? defTypo.HeadingFont : t.HeadingFont,
                BodyFont = string.IsNullOrWhiteSpace(t.BodyFont) ? defTypo.BodyFont : t.BodyFont,
                EastAsiaFont = string.IsNullOrWhiteSpace(t.EastAsiaFont) ? defTypo.EastAsiaFont : t.EastAsiaFont,
                MonoFont = string.IsNullOrWhiteSpace(t.MonoFont) ? defTypo.MonoFont : t.MonoFont,
                TitleSizePt = t.TitleSizePt ?? defTypo.TitleSizePt,
                SubtitleSizePt = t.SubtitleSizePt ?? defTypo.SubtitleSizePt,
                H1SizePt = t.H1SizePt ?? defTypo.H1SizePt,
                H2SizePt = t.H2SizePt ?? defTypo.H2SizePt,
                H3SizePt = t.H3SizePt ?? defTypo.H3SizePt,
                H4SizePt = t.H4SizePt ?? defTypo.H4SizePt,
                BodySizePt = t.BodySizePt ?? defTypo.BodySizePt,
                ExcelFontSizePt = t.ExcelFontSizePt ?? defTypo.ExcelFontSizePt,
                LineSpacing = t.LineSpacing ?? defTypo.LineSpacing
            };

        var defStyles = new OoxmlDocumentStyleDefaults();
        OoxmlDocumentStyleDefaultsDto? s = dto.Styles;
        var styles = s is null
            ? defStyles
            : new OoxmlDocumentStyleDefaults
            {
                WordTablePreset = ParseEnum(s.WordTablePreset, defStyles.WordTablePreset),
                WordHeaderText = s.WordHeaderText,
                WordFooterText = s.WordFooterText,
                WordIncludePageNumbers = s.WordIncludePageNumbers ?? defStyles.WordIncludePageNumbers,
                WordMarginInches = s.WordMarginInches ?? defStyles.WordMarginInches,
                ExcelTableStyle = string.IsNullOrWhiteSpace(s.ExcelTableStyle) ? defStyles.ExcelTableStyle : s.ExcelTableStyle,
                ExcelPivotStyle = string.IsNullOrWhiteSpace(s.ExcelPivotStyle) ? defStyles.ExcelPivotStyle : s.ExcelPivotStyle,
                PresentationSlideSize = ParseEnum(s.PresentationSlideSize, defStyles.PresentationSlideSize),
                PresentationFooterText = s.PresentationFooterText,
                PresentationShowSlideNumber = s.PresentationShowSlideNumber ?? defStyles.PresentationShowSlideNumber,
                PresentationTransitionKind = ParseEnum(s.PresentationTransitionKind, defStyles.PresentationTransitionKind),
                DefaultWatermarkText = s.DefaultWatermarkText,
                DefaultWatermarkColorHex = s.DefaultWatermarkColorHex ?? defStyles.DefaultWatermarkColorHex,
                DefaultWatermarkOpacity = s.DefaultWatermarkOpacity ?? defStyles.DefaultWatermarkOpacity,
                DefaultWatermarkRotation = s.DefaultWatermarkRotation ?? defStyles.DefaultWatermarkRotation,
                DefaultPageBackgroundHex = s.DefaultPageBackgroundHex,
                DefaultSlideGradientEndHex = s.DefaultSlideGradientEndHex,
                DefaultSlideGradientAngle = s.DefaultSlideGradientAngle ?? defStyles.DefaultSlideGradientAngle
            };

        string name = string.IsNullOrWhiteSpace(dto.Name) ? "Custom" : dto.Name;
        string version = string.IsNullOrWhiteSpace(dto.Version) ? "1.0" : dto.Version;
        return new OoxmlTheme(name, dto.Description, dto.IsDark, dto.Author, version, colors, typography, styles);
    }

    private static TEnum ParseEnum<TEnum>(string? value, TEnum fallback) where TEnum : struct, Enum =>
        !string.IsNullOrWhiteSpace(value) && Enum.TryParse(value, ignoreCase: true, out TEnum parsed)
            ? parsed
            : fallback;
}
