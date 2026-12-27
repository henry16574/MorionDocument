using System;
using Morion.Document.Media;

namespace Morion.Document.Word;

internal static partial class WordUtf8DocumentWriter
{
    private const string SvgBlipExtensionUri = "{96DAC541-7B7A-43D3-8B79-37D633B846F1}";

    private static void WriteInlineImageParagraphUtf8(
        ref PooledUtf8XmlWriter w,
        OoxmlImageInfo info,
        WordImageBuilder options,
        string imgRid,
        uint docPrId,
        WordDocumentBuilder doc,
        string? svgRid)
    {
        long maxContentCx = doc.PageSetup.ContentWidthEmu;
        double aspect = (double)info.HeightPx / Math.Max(1, info.WidthPx);
        long cx;
        long cy;

        if (options.WidthInchesValue.HasValue && options.HeightInchesValue.HasValue)
        {
            cx = OoxmlUnits.InchesToEmu(options.WidthInchesValue.Value);
            cy = OoxmlUnits.InchesToEmu(options.HeightInchesValue.Value);
        }
        else if (options.WidthInchesValue.HasValue)
        {
            cx = OoxmlUnits.InchesToEmu(options.WidthInchesValue.Value);
            cy = (long)Math.Round(cx * aspect);
        }
        else if (options.HeightInchesValue.HasValue)
        {
            cy = OoxmlUnits.InchesToEmu(options.HeightInchesValue.Value);
            cx = (long)Math.Round(cy / aspect);
        }
        else
        {
            long naturalCx = OoxmlUnits.PixelsToEmu(info.WidthPx);
            long capCx = options.MaxWidthInchesValue.HasValue
                ? Math.Min(maxContentCx, OoxmlUnits.InchesToEmu(options.MaxWidthInchesValue.Value))
                : maxContentCx;
            cx = Math.Min(naturalCx, capCx);
            cy = (long)Math.Round(cx * aspect);
        }

        long safeCx = Math.Max(91440L, cx);
        long safeCy = Math.Max(91440L, cy);
        ReadOnlySpan<byte> jc = options.Alignment switch
        {
            TextAlignment.Left => "left"u8,
            TextAlignment.Right => "right"u8,
            _ => "center"u8
        };

        w.WriteRaw("<w:p><w:pPr><w:spacing w:before=\"80\" w:after=\"80\"/><w:jc w:val=\""u8);
        w.WriteRaw(jc);
        w.WriteRaw("\"/></w:pPr><w:r><w:drawing><wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\"><wp:extent cx=\""u8);
        w.WriteLong(safeCx);
        w.WriteRaw("\" cy=\""u8);
        w.WriteLong(safeCy);
        w.WriteRaw("\"/><wp:effectExtent l=\"0\" t=\"0\" r=\"0\" b=\"0\"/><wp:docPr id=\""u8);
        w.WriteUInt(docPrId);
        w.WriteRaw("\" name=\"Picture "u8);
        w.WriteUInt(docPrId);
        w.WriteRaw("\" descr=\""u8);
        if (options.AltTextValue is not null)
        {
            w.WriteXmlAttrSanitized(options.AltTextValue);
        }
        else
        {
            w.WriteRaw("Image "u8);
            w.WriteUInt(docPrId);
        }

        w.WriteRaw("\"/><wp:cNvGraphicFramePr><a:graphicFrameLocks xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" noChangeAspect=\"1\"/></wp:cNvGraphicFramePr><a:graphic xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:pic xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:nvPicPr><pic:cNvPr id=\""u8);
        w.WriteUInt(docPrId);
        w.WriteRaw("\" name=\"Picture "u8);
        w.WriteUInt(docPrId);
        w.WriteRaw("\"/><pic:cNvPicPr/></pic:nvPicPr><pic:blipFill><a:blip r:embed=\""u8);
        w.WriteXmlAttrSanitized(imgRid);
        if (!string.IsNullOrEmpty(svgRid))
        {
            w.WriteRaw("\"><a:extLst><a:ext uri=\""u8);
            w.WriteRaw("{96DAC541-7B7A-43D3-8B79-37D633B846F1}"u8);
            w.WriteRaw("\"><asvg:svgBlip xmlns:asvg=\"http://schemas.microsoft.com/office/drawing/2016/SVG/main\" r:embed=\""u8);
            w.WriteXmlAttrSanitized(svgRid);
            w.WriteRaw("\"/></a:ext></a:extLst></a:blip>"u8);
        }
        else
        {
            w.WriteRaw("\"/>"u8);
        }

        w.WriteRaw("<a:stretch><a:fillRect/></a:stretch></pic:blipFill><pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\""u8);
        w.WriteLong(safeCx);
        w.WriteRaw("\" cy=\""u8);
        w.WriteLong(safeCy);
        w.WriteRaw("\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>"u8);
    }
}
