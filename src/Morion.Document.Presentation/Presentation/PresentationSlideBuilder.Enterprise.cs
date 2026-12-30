using System;
using System.Collections.Generic;
using System.IO;
using Morion.Document.Media;

namespace Morion.Document.Presentation;

public sealed partial class PresentationSlideBuilder
{
    /// <summary>Marks this slide as hidden (<c>&lt;p:sld show="0"&gt;</c>) when <paramref name="hidden"/> is <see langword="true"/>.</summary>
    public PresentationSlideBuilder WithHidden(bool hidden = true)
    {
        IsHidden = hidden;
        return this;
    }

    /// <summary>Configures a slide transition with direction, click-advance, and optional wheel spokes.</summary>
    public PresentationSlideBuilder WithTransition(
        SlideTransitionKind kind,
        SlideTransitionSpeed speed,
        int? advanceAfterMs,
        SlideTransitionDirection direction,
        bool? advanceOnClick = null,
        int? wheelSpokes = null)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported transition kind.");
        }

        if (!Enum.IsDefined(speed))
        {
            throw new ArgumentOutOfRangeException(nameof(speed), speed, "Unsupported transition speed.");
        }

        if (advanceAfterMs.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(advanceAfterMs.Value);
        }

        if (wheelSpokes.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(wheelSpokes.Value, 1);
        }

        Transition = new SlideTransitionModel(kind, speed, advanceAfterMs, direction, advanceOnClick, wheelSpokes);
        return this;
    }

    /// <summary>Adds a geometric shape using any preset from the expanded <see cref="DrawingShapePreset"/> catalog.</summary>
    public PresentationSlideBuilder AddShape(
        DrawingShapePreset preset,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        Action<SlideShapeBuilder>? configure = null)
    {
        string ecmaName = DrawingPresetGeometryCatalog.ToEcmaPresetName(preset);
        return AddShape(ecmaName, xInches, yInches, wInches, hInches, configure);
    }

    /// <summary>Adds a geometric shape using any of the 187 ECMA-376 <c>ST_ShapeType</c> preset names.</summary>
    public PresentationSlideBuilder AddShape(
        string customPresetName,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        Action<SlideShapeBuilder>? configure = null)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinite(wInches);
        PresentationTypographyHelper.ThrowIfNotFinite(hInches);
        string canonical = DrawingPresetGeometryCatalog.NormalizePreset(customPresetName);
        var style = new SlideShapeBuilder();
        if (AppliedTheme is not null) style.ApplyThemeDefaults(AppliedTheme);
        style.CustomPresetName(canonical);
        configure?.Invoke(style);
        ShapeKind kind = string.Equals(canonical, "line", StringComparison.Ordinal) ||
                         string.Equals(canonical, "lineInv", StringComparison.Ordinal)
            ? ShapeKind.Line
            : ShapeKind.Rectangle;
        Elements.Add(new SlideShapeModel(kind, xInches, yInches, wInches, hInches, style));
        return this;
    }

    /// <summary>Adds a composite shape group (<c>p:grpSp</c>) with explicit bounding box containing child slide elements.</summary>
    public PresentationSlideBuilder AddGroup(
        string name,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        Action<PresentationSlideBuilder> configureChildren)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configureChildren);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(wInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(hInches);

        var childBuilder = new PresentationSlideBuilder { AppliedTheme = AppliedTheme };
        configureChildren(childBuilder);
        Elements.Add(new SlideGroupModel(name, xInches, yInches, wInches, hInches, childBuilder.Elements));
        return this;
    }

    /// <summary>Adds a composite shape group (<c>p:grpSp</c>) whose bounds are computed automatically from its child elements.</summary>
    public PresentationSlideBuilder AddGroup(
        string name,
        Action<PresentationSlideBuilder> configureChildren)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configureChildren);

        var childBuilder = new PresentationSlideBuilder { AppliedTheme = AppliedTheme };
        configureChildren(childBuilder);
        if (childBuilder.Elements.Count == 0)
        {
            Elements.Add(new SlideGroupModel(name, 0.0, 0.0, 1.0, 1.0, childBuilder.Elements));
            return this;
        }

        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;
        foreach (SlideElementModel elem in childBuilder.Elements)
        {
            minX = Math.Min(minX, elem.XInches);
            minY = Math.Min(minY, elem.YInches);
            maxX = Math.Max(maxX, elem.XInches + Math.Max(0.05, elem.WInches));
            maxY = Math.Max(maxY, elem.YInches + Math.Max(0.05, elem.HInches));
        }

        Elements.Add(new SlideGroupModel(
            name,
            minX,
            minY,
            Math.Max(0.1, maxX - minX),
            Math.Max(0.1, maxY - minY),
            childBuilder.Elements));
        return this;
    }

    /// <summary>Adds an image from raw bytes configured with cropping (<c>a:srcRect</c>), rotation/flip, border, alt-text, and visual effects.</summary>
    public PresentationSlideBuilder AddImage(
        byte[] bytes,
        double xInches,
        double yInches,
        double maxWInches,
        double maxHInches,
        Action<SlideImageOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentNullException.ThrowIfNull(configure);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(maxWInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(maxHInches);
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(bytes);
        var opts = new SlideImageOptions();
        configure(opts);
        Elements.Add(new SlideImageModel(bytes, info, xInches, yInches, maxWInches, maxHInches, opts.ImageEffects, opts));
        return this;
    }

    /// <summary>Adds an image loaded from disk configured with cropping (<c>a:srcRect</c>), rotation/flip, border, alt-text, and visual effects.</summary>
    public PresentationSlideBuilder AddImage(
        string path,
        double xInches,
        double yInches,
        double maxWInches,
        double maxHInches,
        Action<SlideImageOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return AddImage(File.ReadAllBytes(path), xInches, yInches, maxWInches, maxHInches, configure);
    }

    /// <summary>Adds a connector (<c>p:cxnSp</c>) with bent/curved presets, glued shape anchors, dash styles, and arrowheads.</summary>
    public PresentationSlideBuilder AddConnector(
        double x1Inches,
        double y1Inches,
        double x2Inches,
        double y2Inches,
        Action<SlideConnectorBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        PresentationTypographyHelper.ThrowIfNotFinite(x1Inches);
        PresentationTypographyHelper.ThrowIfNotFinite(y1Inches);
        PresentationTypographyHelper.ThrowIfNotFinite(x2Inches);
        PresentationTypographyHelper.ThrowIfNotFinite(y2Inches);
        var builder = new SlideConnectorBuilder();
        if (AppliedTheme is not null) builder.Color(AppliedTheme.Colors.Primary);
        configure(builder);
        Elements.Add(new SlideConnectorModel(
            x1Inches,
            y1Inches,
            x2Inches,
            y2Inches,
            builder.ColorHex,
            builder.WidthPtValue,
            builder.TailArrowKind != DrawingArrowHeadKind.None,
            builder));
        return this;
    }

    /// <summary>Adds a legacy PowerPoint slide comment (<c>p:cmLst</c> / <c>p:cmAuthorLst</c>).</summary>
    public PresentationSlideBuilder AddComment(
        string author,
        string text,
        double xInches = 0.5,
        double yInches = 0.5,
        string? initials = null,
        DateTime? createdUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(author);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        string resolvedInitials = string.IsNullOrWhiteSpace(initials)
            ? DeriveInitials(author)
            : initials.Trim();
        (LegacyComments ??= new List<SlideCommentModel>()).Add(new SlideCommentModel(
            author.Trim(),
            resolvedInitials,
            text,
            Math.Max(0.0, xInches),
            Math.Max(0.0, yInches),
            createdUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
        return this;
    }

    /// <summary>Adds a modern Office 2021+ PowerPoint threaded comment or reply (<c>p188:cmLst</c> / <c>p188:authorLst</c>).</summary>
    public PresentationSlideBuilder AddModernComment(
        string author,
        string text,
        string? initials = null,
        string? parentCommentId = null,
        string? commentId = null,
        string status = "active",
        DateTime? createdUtc = null,
        double xInches = 0.5,
        double yInches = 0.5)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(author);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        List<SlideModernCommentModel> list = ModernComments ??= new List<SlideModernCommentModel>();
        string resolvedInitials = string.IsNullOrWhiteSpace(initials) ? DeriveInitials(author) : initials.Trim();
        string? sanitizedCommentId = commentId is null ? null : OoxmlXmlSecurity.StripInvalidXmlChars(commentId).Trim();
        string resolvedId = !string.IsNullOrWhiteSpace(sanitizedCommentId)
            ? sanitizedCommentId
            : DrawingMlEnumMaps.CreateDeterministicGuid($"modern-cm-{author}-{list.Count}-{text}");
        string? sanitizedParentId = parentCommentId is null ? null : OoxmlXmlSecurity.StripInvalidXmlChars(parentCommentId).Trim();
        string? resolvedParentId = string.IsNullOrWhiteSpace(sanitizedParentId) ? null : sanitizedParentId;
        string normalizedStatus = status?.ToLowerInvariant() switch
        {
            "resolved" => "resolved",
            "closed" => "closed",
            _ => "active"
        };
        list.Add(new SlideModernCommentModel(
            resolvedId,
            author.Trim(),
            resolvedInitials,
            text,
            createdUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            resolvedParentId,
            normalizedStatus,
            Math.Max(0.0, xInches),
            Math.Max(0.0, yInches)));
        return this;
    }

    /// <summary>Adds a user-defined programmable metadata tag (<c>UserDefinedTagsPart</c> <c>p:tag</c>) to this slide.</summary>
    public PresentationSlideBuilder AddTag(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        (Tags ??= new List<SlideTagModel>()).Add(new SlideTagModel(name.Trim(), value ?? string.Empty));
        return this;
    }

    /// <summary>Adds a basic PresentationML animation (<c>p:timing</c>) targeting an explicit shape ID.</summary>
    public PresentationSlideBuilder AddAnimation(
        uint targetShapeId,
        SlideAnimationEffect effect,
        SlideAnimationTrigger trigger = SlideAnimationTrigger.OnClick,
        int durationMs = 500,
        int delayMs = 0)
    {
        ArgumentOutOfRangeException.ThrowIfZero(targetShapeId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationMs);
        ArgumentOutOfRangeException.ThrowIfNegative(delayMs);
        (Animations ??= new List<SlideAnimationModel>()).Add(
            new SlideAnimationModel(targetShapeId, null, effect, trigger, durationMs, delayMs));
        return this;
    }

    /// <summary>Adds a basic PresentationML animation (<c>p:timing</c>) targeting the most recently added slide element.</summary>
    public PresentationSlideBuilder AddAnimationForLastElement(
        SlideAnimationEffect effect,
        SlideAnimationTrigger trigger = SlideAnimationTrigger.OnClick,
        int durationMs = 500,
        int delayMs = 0)
    {
        if (Elements.Count == 0)
        {
            throw new InvalidOperationException("Add at least one slide element before calling AddAnimationForLastElement.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationMs);
        ArgumentOutOfRangeException.ThrowIfNegative(delayMs);
        (Animations ??= new List<SlideAnimationModel>()).Add(
            new SlideAnimationModel(null, Elements.Count - 1, effect, trigger, durationMs, delayMs));
        return this;
    }

    /// <summary>Embeds an audio clip (<c>a:audioFile</c> + <c>p14:media</c> + <c>ppt/media/*</c>) onto this slide.</summary>
    public PresentationSlideBuilder AddAudio(
        byte[] audioBytes,
        string fileName,
        double xInches,
        double yInches,
        double wInches = 0.8,
        double hInches = 0.8,
        byte[]? posterImageBytes = null)
    {
        ArgumentNullException.ThrowIfNull(audioBytes);
        if (audioBytes.Length == 0) throw new ArgumentException("Audio payload cannot be empty.", nameof(audioBytes));
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(wInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(hInches);
        Elements.Add(new SlideMediaModel(false, audioBytes, fileName.Trim(), xInches, yInches, wInches, hInches, posterImageBytes));
        return this;
    }

    /// <summary>Embeds a video clip (<c>a:videoFile</c> + <c>p14:media</c> + <c>ppt/media/*</c>) onto this slide.</summary>
    public PresentationSlideBuilder AddVideo(
        byte[] videoBytes,
        string fileName,
        double xInches,
        double yInches,
        double wInches = 4.0,
        double hInches = 2.5,
        byte[]? posterImageBytes = null)
    {
        ArgumentNullException.ThrowIfNull(videoBytes);
        if (videoBytes.Length == 0) throw new ArgumentException("Video payload cannot be empty.", nameof(videoBytes));
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(wInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(hInches);
        Elements.Add(new SlideMediaModel(true, videoBytes, fileName.Trim(), xInches, yInches, wInches, hInches, posterImageBytes));
        return this;
    }

    internal static string DeriveInitials(string author)
    {
        string[] parts = author.Split([' ', '\t', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "AU";
        if (parts.Length == 1) return parts[0].Length >= 2 ? parts[0][..2].ToUpperInvariant() : parts[0].ToUpperInvariant();
        return string.Concat(char.ToUpperInvariant(parts[0][0]), char.ToUpperInvariant(parts[^1][0]));
    }
}
