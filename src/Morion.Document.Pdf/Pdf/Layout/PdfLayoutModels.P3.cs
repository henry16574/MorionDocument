using System;
using System.Collections.Generic;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf.Layout;

/// <summary>
/// Shared base class for single-child wrapper layout nodes introduced in v1.14.0+ so builder wrapping
/// works uniformly without expanding switch chains.
/// </summary>
internal abstract class PdfWrapperLayoutNode : PdfLayoutNode
{
    public PdfLayoutNode Child { get; set; } = PdfEmptyNode.Instance;
}

internal sealed class PdfSemanticTagNode(PdfSemanticTagSpec tagSpec) : PdfWrapperLayoutNode
{
    public PdfSemanticTagSpec TagSpec { get; } = tagSpec;
}

internal sealed class PdfRtlScopeNode(bool isRightToLeft) : PdfWrapperLayoutNode
{
    public bool IsRightToLeft { get; } = isRightToLeft;
}

internal sealed class PdfLazyNode(Action<PdfLayoutContainer> factory) : PdfLayoutNode
{
    public Action<PdfLayoutContainer> Factory { get; } = factory;
}

internal sealed class PdfDefaultTextStyleNode(Action<PdfTextSpanBuilder> configure) : PdfWrapperLayoutNode
{
    public Action<PdfTextSpanBuilder> Configure { get; } = configure;
}

internal sealed class PdfVectorCanvasNode(double widthPt, double heightPt, Action<PdfVectorCanvas> draw) : PdfLayoutNode
{
    public double WidthPt { get; } = widthPt;
    public double HeightPt { get; } = heightPt;
    public Action<PdfVectorCanvas> Draw { get; } = draw;
}

internal sealed class PdfGradientLineNode(
    bool isVertical,
    double thicknessPt,
    string startHex,
    string endHex) : PdfLayoutNode
{
    public bool IsVertical { get; } = isVertical;
    public double ThicknessPt { get; } = thicknessPt;
    public string StartHex { get; } = startHex;
    public string EndHex { get; } = endHex;
}

internal sealed class PdfOptionalLayerNode(string layerId) : PdfWrapperLayoutNode
{
    public string LayerId { get; } = layerId;
}
