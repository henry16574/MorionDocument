using System;

namespace Morion.Document.Pdf.Layout;

public sealed partial class PdfLayoutContainer
{
    /// <summary>Adds a single-span text element configured via <paramref name="configure"/> and returns the span builder.</summary>
    public PdfTextSpanBuilder Text(string text, Action<PdfTextSpanBuilder>? configure)
    {
        PdfTextSpanBuilder span = Text(text);
        configure?.Invoke(span);
        return span;
    }

    // --- Sizing & Constraint Modifiers ---

    /// <summary>Fixes the container width in PDF points.</summary>
    public PdfLayoutContainer Width(double pt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pt);
        return WrapDecoration(d => d.FixedWidthPt = pt);
    }

    /// <summary>Fixes the container height in PDF points.</summary>
    public PdfLayoutContainer Height(double pt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pt);
        return WrapDecoration(d => d.FixedHeightPt = pt);
    }

    /// <summary>Sets minimum container width in PDF points.</summary>
    public PdfLayoutContainer MinWidth(double pt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pt);
        return WrapDecoration(d => d.MinWidthPt = pt);
    }

    /// <summary>Sets maximum container height in PDF points.</summary>
    public PdfLayoutContainer MaxHeight(double pt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pt);
        return WrapDecoration(d => d.MaxHeightPt = pt);
    }

    /// <summary>Locks the child box to a width/height ratio (e.g., <c>16.0 / 9.0</c>).</summary>
    public PdfLayoutContainer AspectRatio(double ratio)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ratio);
        return WrapDecoration(d => d.AspectRatioValue = ratio);
    }

    /// <summary>Expands the container to fill all available horizontal space.</summary>
    public PdfLayoutContainer ExtendHorizontal() => WrapDecoration(d => d.ExtendHorizontalFlag = true);

    /// <summary>Expands the container to fill remaining vertical page height.</summary>
    public PdfLayoutContainer ExtendVertical() => WrapDecoration(d => d.ExtendVerticalFlag = true);

    /// <summary>Expands the container horizontally and vertically.</summary>
    public PdfLayoutContainer Extend() => WrapDecoration(d =>
    {
        d.ExtendHorizontalFlag = true;
        d.ExtendVerticalFlag = true;
    });

    /// <summary>Shrinks the container to its child's minimal intrinsic width rather than stretching full width.</summary>
    public PdfLayoutContainer Shrink() => WrapDecoration(d => d.ShrinkFlag = true);

    /// <summary>Shrinks the container horizontally and vertically to its child's minimal box.</summary>
    public PdfLayoutContainer MinimalBox() => Shrink();

    /// <summary>Evaluates child layout without clipping/shrinking against parent height/width bounds.</summary>
    public PdfLayoutContainer Unconstrained() => WrapDecoration(d => d.UnconstrainedFlag = true);

    /// <summary>Applies PDF clipping paths around the container bounds.</summary>
    public PdfLayoutContainer Clip(bool enable = true) => WrapDecoration(d => d.ClipToBoundsFlag = enable);

    /// <summary>Sets container transparency multiplier in <c>[0.0, 1.0]</c>.</summary>
    public PdfLayoutContainer Opacity(double opacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(opacity, 0.0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(opacity, 1.0);
        return WrapDecoration(d => d.OpacityValue = opacity);
    }

    // --- Padding & Alignment Modifiers ---

    /// <summary>Adds top padding in PDF points.</summary>
    public PdfLayoutContainer PaddingTop(double pt) { ArgumentOutOfRangeException.ThrowIfNegative(pt); return WrapDecoration(d => d.PadTopPt += pt); }

    /// <summary>Adds right padding in PDF points.</summary>
    public PdfLayoutContainer PaddingRight(double pt) { ArgumentOutOfRangeException.ThrowIfNegative(pt); return WrapDecoration(d => d.PadRightPt += pt); }

    /// <summary>Adds bottom padding in PDF points.</summary>
    public PdfLayoutContainer PaddingBottom(double pt) { ArgumentOutOfRangeException.ThrowIfNegative(pt); return WrapDecoration(d => d.PadBottomPt += pt); }

    /// <summary>Adds left padding in PDF points.</summary>
    public PdfLayoutContainer PaddingLeft(double pt) { ArgumentOutOfRangeException.ThrowIfNegative(pt); return WrapDecoration(d => d.PadLeftPt += pt); }

    /// <summary>Adds symmetric left and right padding in PDF points.</summary>
    public PdfLayoutContainer PaddingHorizontal(double pt) { ArgumentOutOfRangeException.ThrowIfNegative(pt); return WrapDecoration(d => { d.PadLeftPt += pt; d.PadRightPt += pt; }); }

    /// <summary>Adds symmetric top and bottom padding in PDF points.</summary>
    public PdfLayoutContainer PaddingVertical(double pt) { ArgumentOutOfRangeException.ThrowIfNegative(pt); return WrapDecoration(d => { d.PadTopPt += pt; d.PadBottomPt += pt; }); }

    /// <summary>Aligns child content to the top edge of this container.</summary>
    public PdfLayoutContainer AlignTop() => WrapDecoration(d => d.VerticalAlign = PdfVerticalAlign.Top);

    /// <summary>Centers child content vertically inside this container.</summary>
    public PdfLayoutContainer AlignMiddle() => WrapDecoration(d => d.VerticalAlign = PdfVerticalAlign.Middle);

    /// <summary>Aligns child content to the bottom edge of this container.</summary>
    public PdfLayoutContainer AlignBottom() => WrapDecoration(d => d.VerticalAlign = PdfVerticalAlign.Bottom);

    // --- Per-Side / Dashed Borders, Independent Corner Radii, Gradients & Shadows ---

    /// <summary>Draws a top border edge.</summary>
    public PdfLayoutContainer BorderTop(double thicknessPt, string colorHex = "#CBD5E1")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(thicknessPt);
        string hex = DocumentColor.NormalizeHex(colorHex);
        return WrapDecoration(d => { d.BorderTopPt = thicknessPt; d.BorderTopHex = hex; });
    }

    /// <summary>Draws a right border edge.</summary>
    public PdfLayoutContainer BorderRight(double thicknessPt, string colorHex = "#CBD5E1")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(thicknessPt);
        string hex = DocumentColor.NormalizeHex(colorHex);
        return WrapDecoration(d => { d.BorderRightPt = thicknessPt; d.BorderRightHex = hex; });
    }

    /// <summary>Draws a bottom border edge.</summary>
    public PdfLayoutContainer BorderBottom(double thicknessPt, string colorHex = "#CBD5E1")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(thicknessPt);
        string hex = DocumentColor.NormalizeHex(colorHex);
        return WrapDecoration(d => { d.BorderBottomPt = thicknessPt; d.BorderBottomHex = hex; });
    }

    /// <summary>Draws a left border edge.</summary>
    public PdfLayoutContainer BorderLeft(double thicknessPt, string colorHex = "#CBD5E1")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(thicknessPt);
        string hex = DocumentColor.NormalizeHex(colorHex);
        return WrapDecoration(d => { d.BorderLeftPt = thicknessPt; d.BorderLeftHex = hex; });
    }

    /// <summary>Draws symmetric top and bottom borders.</summary>
    public PdfLayoutContainer BorderVertical(double thicknessPt, string colorHex = "#CBD5E1")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(thicknessPt);
        string hex = DocumentColor.NormalizeHex(colorHex);
        return WrapDecoration(d => { d.BorderTopPt = thicknessPt; d.BorderTopHex = hex; d.BorderBottomPt = thicknessPt; d.BorderBottomHex = hex; });
    }

    /// <summary>Draws symmetric left and right borders.</summary>
    public PdfLayoutContainer BorderHorizontal(double thicknessPt, string colorHex = "#CBD5E1")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(thicknessPt);
        string hex = DocumentColor.NormalizeHex(colorHex);
        return WrapDecoration(d => { d.BorderLeftPt = thicknessPt; d.BorderLeftHex = hex; d.BorderRightPt = thicknessPt; d.BorderRightHex = hex; });
    }

    /// <summary>Applies a dash/gap stroke pattern to borders on this container.</summary>
    public PdfLayoutContainer BorderDash(double dashLengthPt = 4.0, double? gapLengthPt = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dashLengthPt);
        double gap = gapLengthPt ?? dashLengthPt;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(gap);
        return WrapDecoration(d => { d.BorderDashLengthPt = dashLengthPt; d.BorderGapLengthPt = gap; });
    }

    /// <summary>Sets independent corner radius on the top-left corner.</summary>
    public PdfLayoutContainer CornerRadiusTopLeft(double radiusPt) { ArgumentOutOfRangeException.ThrowIfNegative(radiusPt); return WrapDecoration(d => d.CornerTopLeftPt = radiusPt); }

    /// <summary>Sets independent corner radius on the top-right corner.</summary>
    public PdfLayoutContainer CornerRadiusTopRight(double radiusPt) { ArgumentOutOfRangeException.ThrowIfNegative(radiusPt); return WrapDecoration(d => d.CornerTopRightPt = radiusPt); }

    /// <summary>Sets independent corner radius on the bottom-right corner.</summary>
    public PdfLayoutContainer CornerRadiusBottomRight(double radiusPt) { ArgumentOutOfRangeException.ThrowIfNegative(radiusPt); return WrapDecoration(d => d.CornerBottomRightPt = radiusPt); }

    /// <summary>Sets independent corner radius on the bottom-left corner.</summary>
    public PdfLayoutContainer CornerRadiusBottomLeft(double radiusPt) { ArgumentOutOfRangeException.ThrowIfNegative(radiusPt); return WrapDecoration(d => d.CornerBottomLeftPt = radiusPt); }

    /// <summary>Applies a native PDF Type 2 linear gradient background fill across this container.</summary>
    public PdfLayoutContainer BackgroundLinearGradient(string startHex, string endHex, double angleDegrees = 0.0) =>
        BackgroundLinearGradient(startHex, endHex, angleDegrees, stops: null);

    internal PdfLayoutContainer BackgroundLinearGradient(
        string startHex,
        string endHex,
        double angleDegrees,
        IReadOnlyList<(double Offset, string Hex)>? stops)
    {
        string s = DocumentColor.NormalizeHex(startHex);
        string e = DocumentColor.NormalizeHex(endHex);
        return WrapDecoration(d => d.BackgroundGradient = new PdfGradientSpec(s, e, angleDegrees, stops));
    }

    /// <summary>Draws a soft multi-layer drop shadow behind the container box.</summary>
    public PdfLayoutContainer Shadow(double blurPt = 6.0, double offsetXPt = 0.0, double offsetYPt = 2.0, string colorHex = "#0F172A", double opacity = 0.22)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(blurPt);
        ArgumentOutOfRangeException.ThrowIfLessThan(opacity, 0.0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(opacity, 1.0);
        string hex = DocumentColor.NormalizeHex(colorHex);
        return WrapDecoration(d => d.Shadow = new PdfBoxShadowSpec(blurPt, offsetXPt, offsetYPt, hex, opacity));
    }

    // --- Geometric Transforms & Visibility / Debug Modifiers ---

    /// <summary>Translates rendered child graphics horizontally and vertically in points without disturbing flow geometry.</summary>
    public PdfLayoutContainer Translate(double xPt, double yPt) =>
        WrapDecoration(d => { d.Transform ??= new PdfTransformSpec(); d.Transform.TranslateXPt += xPt; d.Transform.TranslateYPt += yPt; });

    /// <summary>Translates rendered child graphics horizontally in points.</summary>
    public PdfLayoutContainer TranslateX(double pt) => Translate(pt, 0.0);

    /// <summary>Translates rendered child graphics vertically in points.</summary>
    public PdfLayoutContainer TranslateY(double pt) => Translate(0.0, pt);

    /// <summary>Rotates child graphics around the container center in clockwise degrees.</summary>
    public PdfLayoutContainer Rotate(double degrees) =>
        WrapDecoration(d => { d.Transform ??= new PdfTransformSpec(); d.Transform.RotateDegrees += degrees; });

    /// <summary>Scales child graphics around the container center.</summary>
    public PdfLayoutContainer Scale(double factorX, double? factorY = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(factorX);
        double fy = factorY ?? factorX;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fy);
        return WrapDecoration(d => { d.Transform ??= new PdfTransformSpec(); d.Transform.ScaleX *= factorX; d.Transform.ScaleY *= fy; });
    }

    /// <summary>Mirrors child graphics horizontally across the container center.</summary>
    public PdfLayoutContainer FlipHorizontal() =>
        WrapDecoration(d => { d.Transform ??= new PdfTransformSpec(); d.Transform.FlipHorizontal = !d.Transform.FlipHorizontal; });

    /// <summary>Mirrors child graphics vertically across the container center.</summary>
    public PdfLayoutContainer FlipVertical() =>
        WrapDecoration(d => { d.Transform ??= new PdfTransformSpec(); d.Transform.FlipVertical = !d.Transform.FlipVertical; });

    /// <summary>Conditionally includes this container only when <paramref name="condition"/> is true.</summary>
    public PdfLayoutContainer ShowIf(bool condition) => WrapDecoration(d => d.ConditionalVisible = condition);

    /// <summary>Conditionally suppresses this container when <paramref name="condition"/> is true.</summary>
    public PdfLayoutContainer HideIf(bool condition) => WrapDecoration(d => d.ConditionalVisible = !condition);

    /// <summary>Renders a subtle dashed debug outline and label badge around the container bounds.</summary>
    public PdfLayoutContainer DebugArea(string label = "DEBUG", string colorHex = "#EF4444")
    {
        string resolvedHex = DocumentColor.NormalizeHex(colorHex);
        return WrapDecoration(d =>
        {
            d.DebugLabel = string.IsNullOrWhiteSpace(label) ? "DEBUG" : label.Trim();
            d.DebugColorHex = resolvedHex;
        });
    }

    // --- Flow Control Wrappers ---

    /// <summary>Skips rendering the child subtree on its very first page appearance, rendering from the second page onward.</summary>
    public PdfLayoutContainer SkipOnce() => WrapChainNode(new PdfSkipOnceNode(PdfEmptyNode.Instance));

    /// <summary>Skips rendering the configured child subtree on its very first page appearance.</summary>
    public void SkipOnce(Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(SkipOnce());
    }

    /// <summary>Stops pagination if child content overflows the current page rather than spilling to subsequent pages.</summary>
    public PdfLayoutContainer StopPaging() => WrapChainNode(new PdfStopPagingNode(PdfEmptyNode.Instance));

    /// <summary>Stops pagination if the configured child content overflows the current page.</summary>
    public void StopPaging(Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(StopPaging());
    }

    // --- Lines, Sections, Components & Advanced Flow Containers ---

    /// <summary>Draws a dashed horizontal rule spanning the container's available width.</summary>
    public void LineHorizontal(double thicknessPt, string? colorHex, double dashLengthPt, double? gapLengthPt = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(thicknessPt);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dashLengthPt);
        double gap = gapLengthPt ?? dashLengthPt;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(gap);
        string resolved = string.IsNullOrWhiteSpace(colorHex)
            ? DocumentFluentPalette.StrokeSubtle
            : DocumentColor.NormalizeHex(colorHex);
        SetLeafOrContainer(new PdfHorizontalLineNode(thicknessPt, resolved, dashLengthPt, gap));
    }

    /// <summary>Draws a vertical separator rule stretching across the container height.</summary>
    public void LineVertical(double thicknessPt = 0.75, string? colorHex = null, double? dashLengthPt = null, double? gapLengthPt = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(thicknessPt);
        if (dashLengthPt is <= 0) throw new ArgumentOutOfRangeException(nameof(dashLengthPt));
        if (gapLengthPt is <= 0) throw new ArgumentOutOfRangeException(nameof(gapLengthPt));
        string resolved = string.IsNullOrWhiteSpace(colorHex)
            ? DocumentFluentPalette.StrokeSubtle
            : DocumentColor.NormalizeHex(colorHex);
        SetLeafOrContainer(new PdfVerticalLineNode(thicknessPt, resolved, dashLengthPt, gapLengthPt));
    }

    /// <summary>Mounts a reusable <see cref="IPdfLayoutComponent"/> inside this container.</summary>
    public void Component(IPdfLayoutComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        var host = new PdfLayoutContainer();
        component.Compose(host);
        SetLeafOrContainer(host.BuildNode());
    }

    /// <summary>Mounts a reusable <typeparamref name="TComponent"/> inside this container.</summary>
    public void Component<TComponent>() where TComponent : IPdfLayoutComponent, new() => Component(new TComponent());

    /// <summary>Mounts a stateful dynamic component evaluated per page during layout.</summary>
    public void Dynamic(IPdfDynamicComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        SetLeafOrContainer(new PdfDynamicNode(component));
    }

    /// <summary>Marks a named section boundary tracking exact start/end pages and internal GoTo anchor.</summary>
    public PdfLayoutContainer Section(string sectionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);
        return WrapChainNode(new PdfSectionNode(sectionName.Trim(), PdfEmptyNode.Instance));
    }

    /// <summary>Marks a named section boundary and populates its child container.</summary>
    public void Section(string sectionName, Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Section(sectionName));
    }

    /// <summary>Wraps child content in an internal PDF hyperlink jumping to the start page of <paramref name="sectionName"/>.</summary>
    public PdfLayoutContainer SectionLink(string sectionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);
        return WrapChainNode(new PdfSectionLinkNode(sectionName.Trim(), PdfEmptyNode.Instance));
    }

    /// <summary>Wraps child content in an internal PDF hyperlink to <paramref name="sectionName"/>.</summary>
    public void SectionLink(string sectionName, Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(SectionLink(sectionName));
    }

    /// <summary>Configures repeating <c>Before</c>/<c>Content</c>/<c>After</c> block decoration around flowing content.</summary>
    public void Decoration(Action<PdfBlockDecorationBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new PdfBlockDecorationBuilder();
        configure(builder);
        SetLeafOrContainer(builder.Build());
    }

    /// <summary>Configures a composable QuestPDF-style multi-page table with mixed columns, spans, and headers/footers.</summary>
    public void LayoutTable(Action<PdfComposableTableBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new PdfComposableTableBuilder();
        configure(builder);
        SetLeafOrContainer(new PdfComposableTableNode(builder));
    }

    /// <summary>Configures flowing newspaper-style multi-column content.</summary>
    public void MultiColumn(Action<PdfMultiColumnBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new PdfMultiColumnBuilder();
        configure(builder);
        SetLeafOrContainer(builder.Build());
    }

    /// <summary>Configures horizontal flex-like wrapping item flow (<c>Inlined</c>).</summary>
    public void Inlined(Action<PdfInlinedBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new PdfInlinedBuilder();
        configure(builder);
        SetLeafOrContainer(builder.Build());
    }

    /// <summary>Renders a pure-managed ISO 18004 vector QR Code inside this container.</summary>
    public void QrCode(
        string payload,
        double sizePt = 96.0,
        PdfQrErrorCorrectionLevel errorCorrection = PdfQrErrorCorrectionLevel.Medium,
        string foregroundHex = "#0F172A",
        string? backgroundHex = null,
        int quietZoneModules = 2)
    {
        ArgumentException.ThrowIfNullOrEmpty(payload);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizePt);
        ArgumentOutOfRangeException.ThrowIfNegative(quietZoneModules);
        string fg = DocumentColor.NormalizeHex(foregroundHex);
        string? bg = string.IsNullOrWhiteSpace(backgroundHex) ? null : DocumentColor.NormalizeHex(backgroundHex);
        SetLeafOrContainer(new PdfQrCodeNode(payload, sizePt, errorCorrection, fg, bg, quietZoneModules));
    }

    /// <summary>Renders a pure-managed 1D vector barcode (<c>Code128</c>, <c>Code39</c>, <c>Ean13</c>).</summary>
    public void Barcode(
        string payload,
        PdfBarcodeSymbology symbology = PdfBarcodeSymbology.Code128,
        double widthPt = 180.0,
        double heightPt = 48.0,
        bool showLabel = true,
        string foregroundHex = "#0F172A",
        string? backgroundHex = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(payload);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(widthPt);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heightPt);
        string fg = DocumentColor.NormalizeHex(foregroundHex);
        string? bg = string.IsNullOrWhiteSpace(backgroundHex) ? null : DocumentColor.NormalizeHex(backgroundHex);
        SetLeafOrContainer(new PdfBarcodeNode(payload, symbology, widthPt, heightPt, showLabel, fg, bg));
    }
}

public sealed partial class PdfRowBuilder
{
    /// <summary>Adds an item sized automatically to its child's natural width before remaining relative items.</summary>
    public PdfLayoutContainer AutoItem()
    {
        var c = new PdfLayoutContainer();
        _items.Add((false, 0.0, c, true));
        return c;
    }

    /// <summary>Adds an auto-sized item configured by <paramref name="configure"/>.</summary>
    public PdfRowBuilder AutoItem(Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(AutoItem());
        return this;
    }
}

public sealed partial class PdfGridBuilder
{
    /// <summary>Sets horizontal column gutter spacing in points.</summary>
    public PdfGridBuilder HorizontalSpacing(double pt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pt);
        _horizontalSpacingPt = pt;
        return this;
    }

    /// <summary>Sets vertical row gutter spacing in points.</summary>
    public PdfGridBuilder VerticalSpacing(double pt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pt);
        _verticalSpacingPt = pt;
        return this;
    }

    /// <summary>Appends a grid item spanning <paramref name="columnSpan"/> columns.</summary>
    public PdfLayoutContainer Item(int columnSpan)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columnSpan);
        var c = new PdfLayoutContainer();
        _items.Add((columnSpan, c));
        return c;
    }

    /// <summary>Appends a grid item spanning <paramref name="columnSpan"/> columns and configures it via callback.</summary>
    public PdfGridBuilder Item(int columnSpan, Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Item(columnSpan));
        return this;
    }
}
