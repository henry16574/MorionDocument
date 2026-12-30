using System;
using Morion.Document.Media;

namespace Morion.Document.Word;

/// <summary>
/// Fluent builder for an inline Word image (<c>wp:inline</c>).
/// </summary>
public sealed class WordImageBuilder
{
    internal double? MaxWidthInchesValue { get; private set; }
    internal double? WidthInchesValue { get; private set; }
    internal double? HeightInchesValue { get; private set; }
    internal string? CaptionText { get; private set; }
    internal string? AltTextValue { get; private set; }
    internal TextAlignment Alignment { get; private set; } = TextAlignment.Center;
    internal WordImageCrop? CropValue { get; private set; }
    internal WordFloatingImageLayout? FloatingLayoutValue { get; private set; }

    /// <summary>Gets the optional image blending and visual effects configuration.</summary>
    public DocumentImageEffectOptions? Effects { get; private set; }

    /// <summary>Sets DrawingML image crop percentages (<c>a:srcRect</c>) from each edge (<c>0..100</c>).</summary>
    public WordImageBuilder Crop(double leftPercent, double topPercent, double rightPercent, double bottomPercent)
    {
        ValidateCropPercent(leftPercent, nameof(leftPercent));
        ValidateCropPercent(topPercent, nameof(topPercent));
        ValidateCropPercent(rightPercent, nameof(rightPercent));
        ValidateCropPercent(bottomPercent, nameof(bottomPercent));
        if (leftPercent + rightPercent >= 100.0)
        {
            throw new ArgumentOutOfRangeException(nameof(rightPercent), "Horizontal crop percentages must sum to less than 100.");
        }

        if (topPercent + bottomPercent >= 100.0)
        {
            throw new ArgumentOutOfRangeException(nameof(bottomPercent), "Vertical crop percentages must sum to less than 100.");
        }

        CropValue = new WordImageCrop(leftPercent, topPercent, rightPercent, bottomPercent);
        return this;
    }

    /// <summary>Configures floating text wrapping (<c>wp:anchor</c>) for this image.</summary>
    public WordImageBuilder Wrap(WordImageWrapStyle style, WordImageWrapSide side = WordImageWrapSide.BothSides)
    {
        if (!Enum.IsDefined(style))
        {
            throw new ArgumentOutOfRangeException(nameof(style), style, "Unsupported image wrap style.");
        }

        if (!Enum.IsDefined(side))
        {
            throw new ArgumentOutOfRangeException(nameof(side), side, "Unsupported image wrap side.");
        }

        if (style == WordImageWrapStyle.Inline)
        {
            FloatingLayoutValue = null;
            return this;
        }

        FloatingLayoutValue ??= new WordFloatingImageLayout();
        FloatingLayoutValue.WrapStyle = style;
        FloatingLayoutValue.WrapSide = side;
        return this;
    }

    /// <summary>Configures full floating anchor positioning and wrapping (<c>wp:anchor</c>) for this image.</summary>
    public WordImageBuilder Floating(Action<WordFloatingImageLayout> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        FloatingLayoutValue ??= new WordFloatingImageLayout();
        configure(FloatingLayoutValue);
        if (FloatingLayoutValue.WrapStyle == WordImageWrapStyle.Inline)
        {
            FloatingLayoutValue = null;
        }

        return this;
    }

    private static void ValidateCropPercent(double value, string paramName)
    {
        if (!double.IsFinite(value) || value < 0.0 || value >= 100.0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Crop percentage must be finite and in [0, 100).");
        }
    }

    private static void ValidatePositiveFinite(double value, string paramName)
    {
        if (!double.IsFinite(value) || !(value > 0.0))
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Dimension must be a positive finite number.");
        }
    }

    /// <summary>Sets the maximum image width in inches while preserving aspect ratio.</summary>
    public WordImageBuilder MaxWidthInches(double maxWidthInches)
    {
        ValidatePositiveFinite(maxWidthInches, nameof(maxWidthInches));
        MaxWidthInchesValue = maxWidthInches;
        return this;
    }

    /// <summary>Sets an explicit image width in inches.</summary>
    public WordImageBuilder WidthInches(double widthInches)
    {
        ValidatePositiveFinite(widthInches, nameof(widthInches));
        WidthInchesValue = widthInches;
        return this;
    }

    /// <summary>Sets an explicit image height in inches.</summary>
    public WordImageBuilder HeightInches(double heightInches)
    {
        ValidatePositiveFinite(heightInches, nameof(heightInches));
        HeightInchesValue = heightInches;
        return this;
    }

    /// <summary>Adds an italic caption paragraph beneath the image.</summary>
    public WordImageBuilder Caption(string caption)
    {
        CaptionText = caption;
        return this;
    }

    /// <summary>Sets the accessibility alternative text embedded in <c>wp:docPr/@descr</c>.</summary>
    public WordImageBuilder AltText(string altText)
    {
        AltTextValue = altText;
        return this;
    }

    /// <summary>Sets the horizontal paragraph alignment for the image.</summary>
    public WordImageBuilder Align(TextAlignment alignment)
    {
        Alignment = alignment;
        return this;
    }

    /// <summary>Applies custom pure-managed blending, masking, rough-edge, or DrawingML effects to the image.</summary>
    public WordImageBuilder WithEffects(DocumentImageEffectOptions? effects)
    {
        Effects = effects;
        return this;
    }

    /// <summary>Applies a curated <see cref="ImageBlendPreset"/> with optional halo-free background blend color.</summary>
    public WordImageBuilder WithBlendPreset(ImageBlendPreset preset, string? blendBackgroundHex = null)
    {
        Effects = DocumentImageEffectOptions.FromPreset(preset, blendBackgroundHex);
        return this;
    }
}
