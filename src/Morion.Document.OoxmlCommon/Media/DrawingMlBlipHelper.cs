using System;
using System.Xml.Linq;

namespace Morion.Document.Media;

/// <summary>
/// Shared DrawingML SVG blip extension and PNG fallback helpers for Word, PowerPoint, and Excel packages.
/// </summary>
internal static class DrawingMlBlipHelper
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Asvg = "http://schemas.microsoft.com/office/drawing/2016/SVG/main";
    private const string SvgBlipExtensionUri = "{96DAC541-7B7A-43D3-8B79-37D633B846F1}";

    internal static void AppendSvgBlipExtension(XElement blip, string? svgRelId)
    {
        if (string.IsNullOrEmpty(svgRelId))
        {
            return;
        }

        blip.Add(new XElement(A + "extLst",
            new XElement(A + "ext",
                new XAttribute("uri", SvgBlipExtensionUri),
                new XElement(Asvg + "svgBlip",
                    new XAttribute(XNamespace.Xmlns + "asvg", Asvg.NamespaceName),
                    new XAttribute(R + "embed", svgRelId)))));
    }

    internal static byte[] BuildSvgFallbackPng(int widthPx, int heightPx) =>
        OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(svgBytes: null, widthPx, heightPx);

    internal static byte[] BuildSvgFallbackPng(byte[]? svgBytes, int widthPx, int heightPx) =>
        OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(svgBytes, widthPx, heightPx);
}
