using System;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf.Layout;

public sealed partial class PdfLayoutContainer
{
    /// <summary>Tags the enclosed subtree with a semantic PDF structure role (<c>/H1..H6</c>, <c>/P</c>, <c>/Figure</c>, etc.).</summary>
    public PdfLayoutContainer SemanticTag(
        string role,
        string? altText = null,
        string? actualText = null,
        string? language = null) =>
        WrapChainNode(new PdfSemanticTagNode(new PdfSemanticTagSpec(
            Role: role,
            AltText: altText,
            ActualText: actualText,
            Language: language)));

    /// <summary>Tags the enclosed subtree as an accessible PDF heading (<c>/H1</c> through <c>/H6</c>).</summary>
    public PdfLayoutContainer SemanticHeading(int level = 1)
    {
        int clamped = Math.Clamp(level, 1, 6);
        return SemanticTag($"H{clamped}");
    }

    /// <summary>Tags the enclosed subtree as a semantic paragraph (<c>/P</c>).</summary>
    public PdfLayoutContainer SemanticParagraph() => SemanticTag("P");

    /// <summary>Tags the enclosed visual subtree as an accessible <c>/Figure</c> with required alternate description.</summary>
    public PdfLayoutContainer SemanticFigure(string altText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(altText);
        return SemanticTag("Figure", altText: altText);
    }

    /// <summary>Tags the enclosed subtree as a semantic <c>/Table</c>.</summary>
    public PdfLayoutContainer SemanticTable() => SemanticTag("Table");

    /// <summary>Tags the enclosed subtree as a semantic list (<c>/L</c>).</summary>
    public PdfLayoutContainer SemanticList() => SemanticTag("L");

    /// <summary>Tags the enclosed subtree as a semantic list item (<c>/LI</c>).</summary>
    public PdfLayoutContainer SemanticListItem() => SemanticTag("LI");

    /// <summary>Tags the enclosed subtree as a semantic block quote (<c>/BlockQuote</c>).</summary>
    public PdfLayoutContainer SemanticBlockQuote() => SemanticTag("BlockQuote");

    /// <summary>Tags the enclosed subtree as a caption (<c>/Caption</c>).</summary>
    public PdfLayoutContainer SemanticCaption() => SemanticTag("Caption");

    /// <summary>Tags the enclosed subtree as an inline semantic <c>/Span</c> with optional <c>/ActualText</c>.</summary>
    public PdfLayoutContainer SemanticSpan(string? actualText = null) =>
        SemanticTag("Span", actualText: actualText);

    /// <summary>Marks the enclosed subtree as a non-semantic PDF artifact (<c>/Artifact BMC ... EMC</c>).</summary>
    public PdfLayoutContainer SemanticArtifact(string? artifactType = null) =>
        WrapChainNode(new PdfSemanticTagNode(new PdfSemanticTagSpec(
            Role: "Artifact",
            IsArtifact: true,
            ArtifactType: artifactType)));

    /// <summary>Excludes the enclosed visual subtree from the Tagged PDF structure tree as pagination artifact.</summary>
    public PdfLayoutContainer SemanticIgnore() => SemanticArtifact("Pagination");

    /// <summary>Enables or disables Right-to-Left (RTL) layout mirroring and BiDi directionality for the enclosed subtree.</summary>
    public PdfLayoutContainer ContentFromRightToLeft(bool rtl = true) =>
        WrapChainNode(new PdfRtlScopeNode(rtl));

    /// <summary>Forces Left-to-Right (LTR) layout and BiDi directionality for the enclosed subtree.</summary>
    public PdfLayoutContainer ContentFromLeftToRight() =>
        WrapChainNode(new PdfRtlScopeNode(isRightToLeft: false));

    /// <summary>Aligns the child container toward the leading start edge (left in LTR, right in RTL).</summary>
    public PdfLayoutContainer AlignStart()
    {
        PdfDecorationNode d = GetOrCreateDecoration();
        d.AlignStartFlag = true;
        d.AlignEndFlag = false;
        return this;
    }

    /// <summary>Aligns the child container toward the trailing end edge (right in LTR, left in RTL).</summary>
    public PdfLayoutContainer AlignEnd()
    {
        PdfDecorationNode d = GetOrCreateDecoration();
        d.AlignEndFlag = true;
        d.AlignStartFlag = false;
        return this;
    }

    /// <summary>Applies a pure-vector PDF Type 3 radial gradient background fill centered inside this container.</summary>
    public PdfLayoutContainer BackgroundRadialGradient(string centerHex, string edgeHex) =>
        BackgroundRadialGradient(centerHex, edgeHex, stops: null);

    internal PdfLayoutContainer BackgroundRadialGradient(
        string centerHex,
        string edgeHex,
        IReadOnlyList<(double Offset, string Hex)>? stops)
    {
        string cHex = DocumentColor.NormalizeHex(centerHex);
        string eHex = DocumentColor.NormalizeHex(edgeHex);
        PdfDecorationNode d = GetOrCreateDecoration();
        d.BackgroundGradient = new PdfGradientSpec(cHex, eHex, 0.0, stops);
        d.BackgroundGradientIsRadial = true;
        return this;
    }

    /// <summary>Sets this container leaf to a horizontal gradient rule spanning the available width.</summary>
    public void LineHorizontalGradient(double thicknessPt, string startHex, string endHex)
    {
        PdfLayoutValidation.ThrowIfNegativeOrZeroOrNonFinite(thicknessPt);
        SetLeafOrContainer(new PdfGradientLineNode(
            isVertical: false,
            thicknessPt: thicknessPt,
            startHex: DocumentColor.NormalizeHex(startHex),
            endHex: DocumentColor.NormalizeHex(endHex)));
    }

    /// <summary>Sets this container leaf to a vertical gradient bar spanning the available container height.</summary>
    public void LineVerticalGradient(double thicknessPt, string startHex, string endHex)
    {
        PdfLayoutValidation.ThrowIfNegativeOrZeroOrNonFinite(thicknessPt);
        SetLeafOrContainer(new PdfGradientLineNode(
            isVertical: true,
            thicknessPt: thicknessPt,
            startHex: DocumentColor.NormalizeHex(startHex),
            endHex: DocumentColor.NormalizeHex(endHex)));
    }

    /// <summary>Draws a visible coordinate crosshair and anchor badge at the top-left origin of the enclosed element.</summary>
    public PdfLayoutContainer DebugPointer(string label = "PTR", string colorHex = "#2563EB")
    {
        string cleanLabel = string.IsNullOrWhiteSpace(label) ? "PTR" : label.Trim();
        string normHex = DocumentColor.NormalizeHex(colorHex);
        PdfDecorationNode d = GetOrCreateDecoration();
        d.DebugPointerLabel = cleanLabel;
        d.DebugPointerColorHex = normHex;
        return this;
    }

    /// <summary>Defers building a heavyweight subtree until layout measurement or rendering visits this node.</summary>
    public void Lazy(Action<PdfLayoutContainer> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        SetLeafOrContainer(new PdfLazyNode(factory));
    }

    /// <summary>Applies default rich text span settings to all descendant text elements inside the enclosed subtree.</summary>
    public PdfLayoutContainer DefaultTextStyle(Action<PdfTextSpanBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        return WrapChainNode(new PdfDefaultTextStyleNode(configure));
    }

    /// <summary>Draws custom low-level vector paths, curves, shapes, and text using a top-down <see cref="PdfVectorCanvas"/>.</summary>
    public void Canvas(double widthPt, double heightPt, Action<PdfVectorCanvas> draw)
    {
        PdfLayoutValidation.ThrowIfNegativeOrZeroOrNonFinite(widthPt);
        PdfLayoutValidation.ThrowIfNegativeOrZeroOrNonFinite(heightPt);
        ArgumentNullException.ThrowIfNull(draw);
        SetLeafOrContainer(new PdfVectorCanvasNode(widthPt, heightPt, draw));
    }
}
