using System;

namespace Morion.Document;

/// <summary>
/// Configuration options for document, presentation, or worksheet watermarks.
/// </summary>
public sealed class DocumentWatermarkOptions
{
    /// <summary>Gets or sets the text.</summary>
    public string? Text { get; internal set; }
    /// <summary>Gets or sets the image bytes.</summary>
    public byte[]? ImageBytes { get; internal set; }
    /// <summary>Gets or sets the image info.</summary>
    public OoxmlImageInfo? ImageInfo { get; internal set; }
    /// <summary>Gets or sets the color hex.</summary>
    public string ColorHex { get; private set; } = "C8C8C8";
    /// <summary>Gets or sets the font name.</summary>
    public string FontName { get; private set; } = "Microsoft JhengHei";
    /// <summary>Gets or sets the font size pt.</summary>
    public double FontSizePt { get; private set; } = 54.0;
    /// <summary>Gets or sets the rotation degrees.</summary>
    public double RotationDegrees { get; private set; } = -45.0;
    /// <summary>Gets or sets the opacity value.</summary>
    public double OpacityValue { get; private set; } = 0.25;
    /// <summary>Gets or sets the scale percent.</summary>
    public double ScalePercent { get; private set; } = 100.0;

    /// <summary>Performs the color operation.</summary>
    public DocumentWatermarkOptions Color(string hex)
    {
        ColorHex = DocumentColor.NormalizeHex(hex);
        return this;
    }

    /// <summary>Performs the font operation.</summary>
    public DocumentWatermarkOptions Font(string fontName, double fontSizePt = 54.0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontName);
        DocumentNumericGuard.ThrowIfNegativeOrZero(fontSizePt);
        FontName = OoxmlXmlSecurity.StripInvalidXmlChars(fontName.Trim());
        FontSizePt = fontSizePt;
        return this;
    }

    /// <summary>Performs the font size operation.</summary>
    public DocumentWatermarkOptions FontSize(double pt)
    {
        DocumentNumericGuard.ThrowIfNegativeOrZero(pt);
        FontSizePt = pt;
        return this;
    }

    /// <summary>Performs the rotation operation.</summary>
    public DocumentWatermarkOptions Rotation(double degrees)
    {
        DocumentNumericGuard.ThrowIfNotFinite(degrees);
        RotationDegrees = degrees;
        return this;
    }

    /// <summary>Performs the opacity operation.</summary>
    public DocumentWatermarkOptions Opacity(double opacity)
    {
        DocumentNumericGuard.ThrowIfNotFinite(opacity);
        OpacityValue = Math.Clamp(opacity, 0.05, 1.0);
        return this;
    }

    /// <summary>Performs the scale operation.</summary>
    public DocumentWatermarkOptions Scale(double percent)
    {
        DocumentNumericGuard.ThrowIfNegativeOrZero(percent);
        ScalePercent = percent;
        return this;
    }

    internal static DocumentWatermarkOptions CreateText(string text, Action<DocumentWatermarkOptions>? configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var options = new DocumentWatermarkOptions
        {
            Text = OoxmlXmlSecurity.StripInvalidXmlChars(text)
        };
        configure?.Invoke(options);
        return options;
    }

    internal static DocumentWatermarkOptions CreateImage(byte[] imageBytes, Action<DocumentWatermarkOptions>? configure)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(imageBytes);
        var options = new DocumentWatermarkOptions
        {
            ImageBytes = imageBytes,
            ImageInfo = info
        };
        configure?.Invoke(options);
        return options;
    }
}

/// <summary>
/// Configuration options for page, slide, or worksheet background fills and images.
/// </summary>
public sealed class DocumentBackgroundOptions
{
    /// <summary>Gets or sets the color hex.</summary>
    public string? ColorHex { get; internal set; }
    /// <summary>Gets or sets the gradient end color hex.</summary>
    public string? GradientEndColorHex { get; internal set; }
    /// <summary>Gets or sets the gradient angle degrees.</summary>
    public double GradientAngleDegrees { get; internal set; } = 135.0;
    /// <summary>Gets or sets the image bytes.</summary>
    public byte[]? ImageBytes { get; internal set; }
    /// <summary>Gets or sets the image info.</summary>
    public OoxmlImageInfo? ImageInfo { get; internal set; }
    /// <summary>Gets or sets the opacity.</summary>
    public double Opacity { get; internal set; } = 1.0;

    internal static DocumentBackgroundOptions CreateGradient(string startHex, string endHex, double angleDegrees) =>
        new()
        {
            ColorHex = DocumentColor.NormalizeHex(startHex),
            GradientEndColorHex = DocumentColor.NormalizeHex(endHex),
            GradientAngleDegrees = angleDegrees
        };

    internal static DocumentBackgroundOptions CreateImage(byte[] imageBytes, double opacity = 1.0)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(imageBytes);
        return new DocumentBackgroundOptions
        {
            ImageBytes = imageBytes,
            ImageInfo = info,
            Opacity = Math.Clamp(opacity, 0.05, 1.0)
        };
    }
}
